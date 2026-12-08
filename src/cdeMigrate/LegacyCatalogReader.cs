// FROZEN (issue #234). This file only reads the old MessagePack .cde format. Do not add features here.
// Delete the whole cdeMigrate project when .cde support ends.
using cdeLib.Entities;
using MessagePack;

namespace CdeMigrate;

/// <summary>
/// Reads a legacy <c>.cde</c> and hands back the tree cdeLib writes a <c>.cdex</c> from. The .cde carries no header
/// saying which algorithm made its hashes, so every hash is dropped (#222): the hash bits are cleared and the hash
/// values are never read.
/// </summary>
public static class LegacyCatalogReader
{
    // Flags.HashDone | Flags.PartialHash | Flags.PartialHashV2 as the last .cde writer defined them.
    private const byte HashBits = 0x10 | 0x20 | 0x80;

    /// <summary>The deserialized catalog, or null when the file is missing or holds a nil root. Throws for a damaged file.</summary>
    public static RootEntry? Read(string file)
    {
        if (!File.Exists(file)) return null;
        LegacyRootEntry? legacy;
        using (var input = File.OpenRead(file))
        {
            legacy = MessagePackSerializer.Deserialize<LegacyRootEntry?>(input);
        }

        return legacy == null ? null : ToRootEntry(legacy, file);
    }

    /// <summary><paramref name="file"/> becomes the root's <see cref="RootEntry.ActualFileName"/>, as the path was given.</summary>
    public static RootEntry ToRootEntry(LegacyRootEntry legacy, string file)
    {
        var root = new RootEntry
        {
            Description = legacy.Description,
            DefaultFileName = legacy.DefaultFileName,
            DriveLetterHint = legacy.DriveLetterHint,
            AvailSpace = legacy.AvailSpace,
            TotalSpace = legacy.TotalSpace,
            ScanStartUtcTicks = legacy.ScanStartUtcTicks,
            ScanEndUtcTicks = legacy.ScanEndUtcTicks,
            Version = legacy.Version,
            BitFields = WithoutHashBits(legacy.BitFields),
            ModifiedTicks = legacy.ModifiedTicks,
            Size = legacy.Size,
            Path = legacy.Path,
            VolumeName = legacy.VolumeName,
            Children = legacy.Children == null ? null : new List<DirEntry>(legacy.Children.Count),
        };

        // Explicit stack: a very deep tree cannot overflow it.
        var stack = new Stack<(IList<LegacyDirEntry> From, IList<DirEntry> To)>();
        if (legacy.Children != null) stack.Push((legacy.Children, root.Children!));
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            foreach (var entry in from)
            {
                var dir = new DirEntry
                {
                    Path = entry.Path,
                    Size = entry.Size,
                    ModifiedTicks = entry.ModifiedTicks,
                    BitFields = WithoutHashBits(entry.BitFields),
                };
                if (entry.Children != null)
                {
                    dir.Children = new List<DirEntry>(entry.Children.Count);
                    stack.Push((entry.Children, dir.Children));
                }

                to.Add(dir);
            }
        }

        root.ActualFileName = file;
        root.SetInMemoryFields();
        return root;
    }

    private static Flags WithoutHashBits(byte bits) => (Flags)(byte)(bits & ~HashBits);
}
