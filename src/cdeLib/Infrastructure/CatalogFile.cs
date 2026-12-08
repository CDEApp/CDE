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
    /// Moves <paramref name="staged"/> over <paramref name="target"/>. Throws what <see cref="File.Move(string, string, bool)"/>
    /// throws when the target cannot be replaced, and then leaves both files as they were.
    /// </summary>
    public static void Replace(string staged, string target) => Replace(staged, target, TryPosixRename);

    internal static void Replace(string staged, string target, Func<string, string, bool> tryPosixRename)
    {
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
    internal static unsafe bool TryPosixRename(string staged, string target)
    {
        using var handle = CreateFileW(staged, DeleteAccess, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return false;

        var nameOffset = (int)Marshal.OffsetOf<FileRenameInfo>(nameof(FileRenameInfo.FileName));
        var nameBytes = Encoding.Unicode.GetByteCount(target);
        var buffer = new byte[nameOffset + nameBytes + sizeof(char)];
        fixed (byte* p = buffer)
        {
            var info = (FileRenameInfo*)p;
            info->Flags = ReplaceIfExists | PosixSemantics;
            info->FileNameLength = (uint)nameBytes;
            Encoding.Unicode.GetBytes(target, new Span<byte>(p + nameOffset, nameBytes));
            return SetFileInformationByHandle(handle, FileRenameInfoEx, p, (uint)buffer.Length);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle file, int fileInformationClass,
        void* fileInformation, uint bufferSize);
}
