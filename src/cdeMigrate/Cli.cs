// FROZEN (issue #234). This file only reads the old MessagePack .cde format. Do not add features here.
// Delete the whole cdeMigrate project when .cde support ends.
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CdeMigrate;

/// <summary>The command line of <c>cde-migrate</c>. <see cref="Run"/> takes its writers so tests can read the output.</summary>
public static class Cli
{
    public const int ExitOk = 0;
    public const int ExitFailed = 1;
    public const int ExitUsage = 2;
    public const int ExitCancelled = 130;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private const string Usage = """
        cde-migrate: convert legacy MessagePack .cde catalogs to the columnar .cdex format (one-way).

        Usage: cde-migrate [path] [--dry-run] [--json]

          path       a .cde file to convert, or a folder to search. With no path, every .cde in the
                     current folder and one level down is converted.
          --dry-run  load and check each catalog but write and rename nothing
          --json     print one JSON line per catalog, then one summary line, instead of text
          --help     show this text
          --version  show the version

        Each catalog is written as <name>.cdex beside the source, then the source is renamed to
        <name>.cde.migrated. A .cde that already has a .cdex is skipped. Hashes in a .cde are not
        carried over; run 'cde hash' on the new catalog.

        Exit code: 0 when no catalog failed, 1 when any failed, 2 for a bad command line or a missing path,
        130 when cancelled.
        """;

    private sealed record Options(string? Path, bool DryRun, bool Json, bool Help, bool Version, string? Error);

    private sealed record CatalogLine(string Type, string Source, string Target, string Outcome, int Entries,
        long? SourceBytes, long? TargetBytes, string? Message);

    private sealed record SummaryLine(string Type, bool DryRun, int Total, int Migrated, int MigratedNotRenamed,
        int WouldMigrate, int Skipped, int Failed);

    private sealed record ErrorLine(string Type, string Message);

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, CancellationToken cancellationToken = default)
    {
        var options = Parse(args);
        if (options.Help)
        {
            stdout.WriteLine(Usage);
            return ExitOk;
        }

        if (options.Version)
        {
            stdout.WriteLine(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown");
            return ExitOk;
        }

        if (options.Error != null) return Fail(options, options.Error, stdout, stderr, withUsage: true);

        List<string> files;
        if (options.Path != null && File.Exists(options.Path))
        {
            files = [options.Path];
        }
        else if (options.Path != null && !Directory.Exists(options.Path))
        {
            return Fail(options, $"Not found: {options.Path}", stdout, stderr, withUsage: false);
        }
        else
        {
            files = Discover(options.Path ?? "./", stderr);
        }

        if (files.Count == 0 && !options.Json) stdout.WriteLine("No .cde catalogs found to migrate.");

        var counts = new Dictionary<MigrationOutcome, int>();
        try
        {
            foreach (var file in files)
            {
                var (result, sourceBytes) = MigrateOne(file, options.DryRun, cancellationToken);
                counts[result.Outcome] = counts.GetValueOrDefault(result.Outcome) + 1;
                if (options.Json) WriteJson(stdout, CatalogLineFor(result, sourceBytes));
                else WriteText(stdout, result, sourceBytes);
            }
        }
        catch (OperationCanceledException)
        {
            return Fail(options, "Cancelled. No partial catalog was left behind.", stdout, stderr, withUsage: false, ExitCancelled);
        }

        int Count(MigrationOutcome outcome) => counts.GetValueOrDefault(outcome);
        var failed = Count(MigrationOutcome.Failed);
        if (options.Json)
        {
            WriteJson(stdout, new SummaryLine("summary", options.DryRun, files.Count, Count(MigrationOutcome.Migrated),
                Count(MigrationOutcome.MigratedNotRenamed), Count(MigrationOutcome.WouldMigrate),
                Count(MigrationOutcome.Skipped), failed));
        }
        else if (files.Count > 0)
        {
            stdout.WriteLine(options.DryRun
                ? string.Create(CultureInfo.InvariantCulture,
                    $"Dry run: {Count(MigrationOutcome.WouldMigrate)} of {files.Count} catalog(s) would be migrated to .cdex. Nothing was written.")
                : string.Create(CultureInfo.InvariantCulture,
                    $"Migrated {Count(MigrationOutcome.Migrated) + Count(MigrationOutcome.MigratedNotRenamed)} of {files.Count} catalog(s) to .cdex."));
        }

        return failed > 0 ? ExitFailed : ExitOk;
    }

    private static Options Parse(string[] args)
    {
        string? path = null;
        bool dryRun = false, json = false, help = false, version = false;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--dry-run": dryRun = true; break;
                case "--json": json = true; break;
                case "--help" or "-h" or "-?": help = true; break;
                case "--version": version = true; break;
                case var _ when arg.StartsWith('-') && arg.Length > 1:
                    return new Options(null, dryRun, json, false, false, $"Unknown option: {arg}");
                case var _ when path != null:
                    return new Options(null, dryRun, json, false, false, "Only one path may be given.");
                default: path = arg; break;
            }
        }

        return new Options(path, dryRun, json, help, version, null);
    }

    private static int Fail(Options options, string message, TextWriter stdout, TextWriter stderr, bool withUsage, int exitCode = ExitUsage)
    {
        if (options.Json)
        {
            WriteJson(stdout, new ErrorLine("error", message));
            return exitCode;
        }

        stderr.WriteLine(message);
        if (withUsage) stderr.WriteLine(Usage);
        return exitCode;
    }

    /// <summary>The .cde files in <paramref name="folder"/> and one folder down, largest first within each folder.</summary>
    private static List<string> Discover(string folder, TextWriter stderr)
    {
        var files = new List<string>(CdeFilesIn(folder));
        foreach (var child in Directory.GetDirectories(folder))
        {
            try
            {
                files.AddRange(CdeFilesIn(child));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stderr.WriteLine($"Cannot list {child} for .cde files, any catalogs there are skipped: {ex.Message}");
            }
        }

        return files;
    }

    private static IEnumerable<string> CdeFilesIn(string folder) =>
        new DirectoryInfo(folder).GetFiles("*.cde", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.Length)
            .Select(f => f.FullName);

    private static (MigrationResult Result, long? SourceBytes) MigrateOne(string file, bool dryRun, CancellationToken cancellationToken)
    {
        long? sourceBytes = null;
        try
        {
            sourceBytes = new FileInfo(file).Length;
        }
        catch (IOException)
        {
            // reported by Migrate as a failure to load
        }

        return (CatalogMigrator.Migrate(file, dryRun, cancellationToken), sourceBytes);
    }

    private static void WriteText(TextWriter stdout, MigrationResult result, long? sourceBytes)
    {
        var inv = CultureInfo.InvariantCulture;
        var source = Path.GetFileName(result.SourcePath);
        switch (result.Outcome)
        {
            case MigrationOutcome.Skipped:
                stdout.WriteLine($"  skip ({result.Message}): {result.SourcePath}");
                break;
            case MigrationOutcome.Failed:
                stdout.WriteLine($"  error migrating {result.SourcePath}: {result.Message}");
                break;
            case MigrationOutcome.WouldMigrate:
                stdout.WriteLine(string.Create(inv,
                    $"  would migrate {source} ({sourceBytes:N0} B, {result.Entries:N0} entries) -> {Path.GetFileName(result.TargetPath)}"));
                break;
            default:
                stdout.WriteLine(string.Create(inv,
                    $"  {source} ({sourceBytes:N0} B) -> {Path.GetFileName(result.TargetPath)} " +
                    $"({new FileInfo(result.TargetPath).Length:N0} B, {result.Entries:N0} entries)"));
                if (result.Outcome == MigrationOutcome.MigratedNotRenamed)
                    stdout.WriteLine($"  warning: {source} {result.Message}");
                break;
        }
    }

    private static CatalogLine CatalogLineFor(MigrationResult result, long? sourceBytes)
    {
        var written = result.Outcome is MigrationOutcome.Migrated or MigrationOutcome.MigratedNotRenamed;
        return new CatalogLine("catalog", result.SourcePath, result.TargetPath, OutcomeName(result.Outcome), result.Entries,
            sourceBytes, written ? new FileInfo(result.TargetPath).Length : null, result.Message);
    }

    private static string OutcomeName(MigrationOutcome outcome) => outcome switch
    {
        MigrationOutcome.Migrated => "migrated",
        MigrationOutcome.MigratedNotRenamed => "migrated-not-renamed",
        MigrationOutcome.Skipped => "skipped",
        MigrationOutcome.Failed => "failed",
        MigrationOutcome.WouldMigrate => "would-migrate",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };

    private static void WriteJson<T>(TextWriter stdout, T line) => stdout.WriteLine(JsonSerializer.Serialize(line, JsonOptions));
}
