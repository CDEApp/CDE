// FROZEN (issue #234). This file only reads the old MessagePack .cde format. Do not add features here.
// Delete the whole cdeMigrate project when .cde support ends.
using MessagePack;

namespace CdeMigrate;

// A copy of the serialization layout of cdeLib's RootEntry, DirEntry and Hash16 as the last build that wrote
// .cde files saved them. The keys are the on-disk contract; never renumber them. MessagePack skips a key a type
// does not declare, which is how these fields are left out:
//   RootEntry key 3 (PathsWithUnauthorisedExceptions): not carried into a .cdex.
//   RootEntry key 13 and DirEntry key 2 (Hash16): hashes are dropped on migrate (#222), so they are never read.
// The root and each directory hold their entries in Children; a file has a nil Children.

[MessagePackObject]
public sealed class LegacyRootEntry
{
    [Key(2)] public string? Description { get; set; }
    [Key(4)] public string? DefaultFileName { get; set; }
    [Key(5)] public string? DriveLetterHint { get; set; }
    [Key(6)] public long AvailSpace { get; set; }
    [Key(7)] public long TotalSpace { get; set; }
    [Key(8)] public long ScanStartUtcTicks { get; set; }
    [Key(9)] public long ScanEndUtcTicks { get; set; }
    [Key(11)] public int Version { get; set; } = 3;
    [Key(12)] public byte BitFields { get; set; }
    [Key(14)] public long ModifiedTicks { get; set; }
    [Key(15)] public IList<LegacyDirEntry>? Children { get; set; }
    [Key(16)] public long Size { get; set; }
    [Key(17)] public string? Path { get; set; }
    [Key(18)] public string? VolumeName { get; set; }
}

[MessagePackObject]
public sealed class LegacyDirEntry
{
    [Key(1)] public long ModifiedTicks { get; set; }
    [Key(3)] public IList<LegacyDirEntry>? Children { get; set; }
    [Key(4)] public long Size { get; set; }
    [Key(5)] public string? Path { get; set; }
    [Key(6)] public byte BitFields { get; set; }
}
