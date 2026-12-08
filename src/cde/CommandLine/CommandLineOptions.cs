using CommandLine;
using JetBrains.Annotations;

// ReSharper disable ClassNeverInstantiated.Global

namespace cde.CommandLine;

[Verb("scan", HelpText = "Scans path and creates a cache file.")]
public class ScanOptions
{
    [Value(0, Required = true, HelpText = "Path to scan")]
    public string Path { get; [UsedImplicitly] set; }

    [Option("desc", HelpText = "Description to set")]
    public string Description { get; [UsedImplicitly] set; }

    [Option("follow-junctions",
        Default = false,
        HelpText = "[DANGER NOT EXTENSIVELY TESTED] Descend into directory junctions / symbolic links. Off by default to avoid cycles and duplicate content.")]
    public bool FollowJunctions { get; [UsedImplicitly] set; }

    [Option("exclude",
        HelpText = "Folder path to skip for this scan only; repeat for several. Adds to the config and default excludes. A trailing /* skips the contents but keeps the folder.")]
    public System.Collections.Generic.IEnumerable<string> Exclude { get; [UsedImplicitly] set; }

    [Option('v', "verbose",
        Default = false,
        HelpText = "List the folders that could not be read (access denied or an IO error) after the scan.")]
    public bool Verbose { get; [UsedImplicitly] set; }
}

[Verb("find",
    HelpText = "Uses all cache files available searches for <string>. See also: cde everything, for Everything-style queries.")]
public class FindOptions : MatchOptions
{
    [Value(0, Required = true, HelpText = "Value to search for")]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("grep", HelpText = "uses all cache files available searches for <regex> as regex match on file name.")]
public class GrepOptions : MatchOptions
{
    [Value(0, Required = true, HelpText = "string to search for")]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("greppath",
    HelpText = "uses all cache files available searches for <regex> as regex match on full path to file name.")]
public class GrepPathOptions : MatchOptions
{
    [Value(0, Required = true, HelpText = "string to search for")]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("findpath",
    HelpText = "uses all cache files available searches for <string> as regex match on full path to file name.")]
public class FindPathOptions : MatchOptions
{
    [Value(0, Required = true, HelpText = "string to search for")]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("replgreppath", HelpText = "<regex>")]
public class ReplGrepPathOptions
{
    [Value(0)]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("replgrep", HelpText = "<regex>")]
public class ReplGrepOptions
{
    [Value(0)]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("replfind", HelpText = "<string>")]
public class ReplFindOptions
{
    [Value(0, HelpText = "Value to search for")]
    public string Value { get; [UsedImplicitly] set; }
}

[Verb("migrate",
    HelpText = "Convert MessagePack .cde catalogs to the zero-copy columnar .cdex format (one-way).")]
public class MigrateOptions
{
    [Value(0, Required = false,
        HelpText = "Specific .cde file to convert. If omitted, converts every catalog in the current " +
                   "directory and one level down, writing a .cdex beside each.")]
    public string Path { get; [UsedImplicitly] set; }

    [Option("dry-run", HelpText = "Check each catalog but write and rename nothing.")]
    public bool DryRun { get; [UsedImplicitly] set; }

    [Option("json", HelpText = "Print one JSON line per catalog, then a summary line.")]
    public bool Json { get; [UsedImplicitly] set; }
}

[Verb("hash",HelpText = "Hash all catalogs in current directory, or one catalog")]
public class HashOptions : MachineOutputOptions
{
    [Value(0, Required = false,
        HelpText = "Specific .cdex catalog to hash. If omitted, hashes every catalog in the current directory " +
                   "and one level down. Only files that share a size with another file in the same catalog are hashed.")]
    public string Path { get; [UsedImplicitly] set; }

    [Option("filter",
        HelpText = "Hash only the files that match this Everything-style query, for example \"size:>2gb\" or " +
                   "\"ext:iso;mkv\". It uses the syntax of cde everything. The files must still share a size with " +
                   "another file, unless you add --include-unique-sizes. The filter is not saved.")]
    public string Filter { get; [UsedImplicitly] set; }

    [Option("include-unique-sizes",
        HelpText = "Also hash files whose size no other file has, and give each selected file a full hash.")]
    public bool IncludeUniqueSizes { get; [UsedImplicitly] set; }
}

[Verb("dupes", HelpText = "List all duplicate files (that already have hash computed")]
public class DupesOptions : MachineOutputOptions;

[Verb("treedump1")]
public class TreeDumpOptions;

[Verb("repl", HelpText = "Start repl console. Enter readline mode")]
public class ReplOptions;
