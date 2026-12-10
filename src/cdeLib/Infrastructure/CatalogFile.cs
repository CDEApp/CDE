using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace cdeLib.Infrastructure;

/// <summary>
/// Puts a staged catalog in place of the catalog file, also while another program (cde-tauri, cdeWin) keeps the old
/// one mapped: that program keeps reading the catalog it opened until it reloads.
/// </summary>
public static partial class CatalogFile
{
    /// <summary>
    /// The file a save to <paramref name="path"/> replaces: the final target when the path is a symbolic link, so the
    /// link stays a link and every path to the catalog sees the save.
    /// </summary>
    public static string SavePath(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return path; // a new catalog; a missing folder fails later where the save reports it
        }
    }

    /// <summary>Where a save to <paramref name="path"/> writes the new catalog before it replaces the old one.</summary>
    public static string StagingPath(string path) => SavePath(path) + ".tmp";

    /// <summary>
    /// Moves <paramref name="staged"/> over <paramref name="target"/>, or over the file it links to. Throws what <see cref="File.Move(string, string, bool)"/>
    /// throws when the target cannot be replaced, and then leaves both files as they were.
    /// </summary>
    public static void Replace(string staged, string target) => Replace(staged, target, TryPosixRename);

    internal static void Replace(string staged, string target, Func<string, string, bool> tryPosixRename)
    {
        target = SavePath(target);
        if (OperatingSystem.IsWindows() && tryPosixRename(Path.GetFullPath(staged), Path.GetFullPath(target))) return;
        File.Move(staged, target, overwrite: true);
    }

    private const uint DeleteAccess = 0x00010000;
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const int FileRenameInfoEx = 22;
    private const uint ReplaceIfExists = 0x1;
    private const uint PosixSemantics = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileRenameInfo
    {
        public uint Flags;
        public IntPtr RootDirectory;
        public uint FileNameLength;
        public char FileName;
    }

    // Windows refuses File.Move over a file that is open or mapped; a POSIX-semantics rename unlinks it instead, which
    // works when every holder shares delete. SMB shares answer ERROR_INVALID_PARAMETER, so any failure falls back.
    internal static bool TryPosixRename(string staged, string target)
    {
        using var handle = CreateFileW(staged, DeleteAccess, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return false;

        var nameOffset = (int)Marshal.OffsetOf<FileRenameInfo>(nameof(FileRenameInfo.FileName));
        var nameBytes = Encoding.Unicode.GetByteCount(target);
        // The name runs on past the struct's one-char FileName; the zeroed array supplies its terminator.
        var buffer = new byte[Math.Max(nameOffset + nameBytes + sizeof(char), Marshal.SizeOf<FileRenameInfo>())];
        var info = new FileRenameInfo { Flags = ReplaceIfExists | PosixSemantics, FileNameLength = (uint)nameBytes };
        MemoryMarshal.Write(buffer, in info);
        Encoding.Unicode.GetBytes(target, buffer.AsSpan(nameOffset));
        return SetFileInformationByHandle(handle, FileRenameInfoEx, buffer, (uint)buffer.Length);
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int fileInformationClass,
        [In] byte[] fileInformation, uint bufferSize);
}
