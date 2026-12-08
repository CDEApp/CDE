using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using cde.CommandLine;
using cde.ScanProgress;
using cdeLib;
using cdeLib.Catalog;
using cdeLib.Duplicates;
using cdeLib.Entities.Columnar;
using cdeLib.Hashing;
using cdeLib.Output;
using cdeLib.Upgrade;
using Mono.Terminal;
using Serilog;
using SlimMessageBus;

namespace cde;

/// <summary>
/// Hosts the cde command implementations with their dependencies injected, keeping the logic free of
/// service-locator lookups and unit-testable in isolation. <see cref="Program"/> resolves a single
/// instance and dispatches parsed CLI verbs to it. The commands that work on catalogs return the process
/// exit code. None of them opens a legacy <c>.cde</c> catalog (issue #234); they count those by file name
/// and point at <c>cde-migrate</c> (see <see cref="LegacyNotice"/>).
/// </summary>
public sealed class CdeApp(
    IFindService findService,
    IMessageBus messageBus,
    OperationCancellation cancellation)
{
    private const int ExitOk = 0;
    private const int ExitNothingToProcess = 1;

    // ---- catalog commands (routed through the message bus) ----

    public Task CreateCacheAsync(ScanOptions opts) =>
        messageBus.Send(new CreateCacheCommand(opts.Path)
        { Description = opts.Description, FollowJunctions = opts.FollowJunctions, ExcludePaths = opts.Exclude?.ToList(), Verbose = opts.Verbose }, cancellationToken: cancellation.Token);

    /// <param name="catalogPath">The one .cdex catalog to hash, or null for every catalog found.</param>
    /// <param name="output">Receives a record per file hashed (<c>--json</c> / <c>--csv</c>), or null.</param>
    /// <param name="selection">Which files to hash; null hashes every file with a repeated size.</param>
    public async Task<int> HashCatalogAsync(string catalogPath = null, IRecordWriter output = null, HashSelection selection = null)
    {
        if (string.IsNullOrWhiteSpace(catalogPath))
        {
            if (!AnyCdexAfterNotice()) return ExitNothingToProcess;
        }
        else if (CatalogFiles.IsLegacy(catalogPath))
        {
            return RefuseLegacy(catalogPath);
        }

        await messageBus.Send(new HashCatalogCommand
        {
            CatalogPath = catalogPath,
            Output = output,
            Selection = selection ?? HashSelection.All,
        }, cancellationToken: cancellation.Token).ConfigureAwait(false);
        return ExitOk;
    }

    /// <param name="output">Receives a record per duplicate file (<c>--json</c> / <c>--csv</c>); null prints their paths.</param>
    public async Task<int> FindDupesAsync(IRecordWriter output = null)
    {
        if (!AnyCdexAfterNotice()) return ExitNothingToProcess;

        await messageBus.Send(new FindDuplicatesCommand { Output = output }, cancellationToken: cancellation.Token).ConfigureAwait(false);
        return ExitOk;
    }

    public async Task<int> UpdateAsync(UpdateOptions opts)
    {
        if (CatalogFiles.IsLegacy(opts.FileName)) return RefuseLegacy(opts.FileName);

        try
        {
            await messageBus.Send(new UpdateCommand { FileName = opts.FileName, Description = opts.Description }, cancellationToken: cancellation.Token)
                .ConfigureAwait(false);
            return ExitOk;
        }
        catch (Exception ex) when (ex is IOException and not FileNotFoundException or UnauthorizedAccessException)
        {
            throw CatalogSaveFailedException.For(opts.FileName, ex);
        }
    }

    // ---- find ----

    /// <summary>
    /// Run a find over the <c>.cdex</c> catalogs in the current dir (or one level down), searched over their memory
    /// maps with no managed catalog load. Returns 1 when there are only legacy <c>.cde</c> catalogs, else 0. A
    /// <paramref name="template"/> (see <see cref="MatchTemplate"/>) and any <paramref name="filters"/> (see
    /// <see cref="MatchFilter"/>) are parsed first, so a bad one fails before any catalog is opened. With
    /// <paramref name="everything"/> the <paramref name="value"/> is an Everything-style query (see
    /// <see cref="EverythingQuery"/>), parsed first too. With an <paramref name="output"/> each match goes to it as a
    /// record (<c>--json</c> / <c>--csv</c>) instead of a console line.
    /// </summary>
    public int RunFind(string value, string param, string template = null, IEnumerable<string> filters = null,
        bool everything = false, IRecordWriter output = null)
    {
        findService.Output = output;
        var filterList = filters?.ToList();
        findService.Template = template == null ? null : MatchTemplate.Parse(template);
        findService.Filter = filterList is { Count: > 0 } ? MatchFilter.Parse(filterList) : null;
        findService.EverythingMode = everything;
        if (everything) EverythingQuery.Parse(value);

        var cdex = CatalogsWithNotice(out var legacy);
        if (cdex.Count == 0 && legacy > 0) return ExitNothingToProcess;

        var readers = OpenReaders(cdex);
        try
        {
            findService.FindColumnar(value, param, readers);
            return ExitOk;
        }
        finally
        {
            DisposeAll(readers);
        }
    }

    // repl = read-eval-print-loop
    public int FindRepl(string paramString, string firstPattern)
    {
        var cdex = CatalogsWithNotice(out var legacy);
        if (cdex.Count == 0 && legacy > 0) return ExitNothingToProcess;

        var readers = OpenReaders(cdex);
        try
        {
            if (!string.IsNullOrEmpty(firstPattern))
                findService.FindColumnar(firstPattern, paramString, readers);

            Console.WriteLine("Issue --help for available params");

            while (true)
            {
                cancellation.Reset(); // fresh token each prompt so a break during the previous search doesn't carry over.
                Console.Write("Enter string to search <nothing exits>: ");
                var pattern = Console.ReadLine();
                if (string.IsNullOrEmpty(pattern))
                {
                    Console.WriteLine("Exiting...");
                    break;
                }

                if (pattern.StartsWith("--", StringComparison.CurrentCulture))
                {
                    HandleReplCommand(pattern[2..]);
                }
                else
                {
                    findService.FindColumnar(pattern, paramString, readers);
                }
            }

            return ExitOk;
        }
        finally
        {
            DisposeAll(readers);
        }
    }

    private static List<ColumnarCatalogReader> OpenReaders(IList<string> files)
    {
        var readers = new List<ColumnarCatalogReader>(files.Count);
        foreach (var file in files)
        {
            try
            {
                readers.Add(new ColumnarCatalogReader(file));
            }
            catch (Exception ex)
            {
                Log.Logger.Warning(ex, "Skipping unreadable .cdex {File}", file);
            }
        }

        return readers;
    }

    private static void DisposeAll(List<ColumnarCatalogReader> readers)
    {
        foreach (var reader in readers) reader.Dispose();
    }

    private void HandleReplCommand(string command)
    {
        switch (command.ToLower(CultureInfo.CurrentCulture))
        {
            case "includefiles":
                findService.IncludeFiles = !findService.IncludeFiles;
                Console.WriteLine($"IncludeFiles:{findService.IncludeFiles}");
                break;
            case "includefolders":
                findService.IncludeFolders = !findService.IncludeFolders;
                Console.WriteLine($"IncludeFolders:{findService.IncludeFolders}");
                break;
            case "help":
                Console.WriteLine("Valid options are");
                Console.WriteLine("--includefiles");
                Console.WriteLine("--includefolders");
                break;
            case "clear":
                Console.Clear();
                break;
            default:
                Console.WriteLine($"unknown command {command}");
                break;
        }
    }

    // ---- legacy .cde catalogs ----

    /// <summary>The one line printed when legacy <c>.cde</c> catalogs are found, by file name only.</summary>
    public static string LegacyNotice(int count) => string.Create(CultureInfo.InvariantCulture,
        $"{count} legacy .cde {(count == 1 ? "catalog" : "catalogs")} found; run cde-migrate to convert them");

    /// <summary>The .cdex catalogs here, after a <see cref="LegacyNotice"/> on stderr when any legacy .cde is here too.</summary>
    private static IList<string> CatalogsWithNotice(out int legacy)
    {
        legacy = CatalogFiles.FindLegacy(["./"]).Count;
        if (legacy > 0) Console.Error.WriteLine(LegacyNotice(legacy));
        return CatalogFiles.FindCdex(["./"]);
    }

    /// <summary>False, after the notice, when only legacy catalogs are here. With none at all the command runs and says so itself.</summary>
    private static bool AnyCdexAfterNotice()
    {
        var cdex = CatalogsWithNotice(out var legacy);
        return cdex.Count > 0 || legacy == 0;
    }

    private static int RefuseLegacy(string path)
    {
        Console.Error.WriteLine($"{path} is a legacy .cde catalog; run cde-migrate to convert it first");
        return ExitNothingToProcess;
    }

    // ---- migrate ----

    /// <summary>
    /// <c>cde migrate</c> hands over to the frozen <c>cde-migrate</c> tool that sits beside this executable, so no
    /// legacy reader is loaded in <c>cde</c>. Returns the tool's exit code.
    /// </summary>
    public static int Migrate(MigrateOptions opts) =>
        MigrateLauncher.Run(MigrateLauncher.ToolPath(AppContext.BaseDirectory), MigrateLauncher.ArgumentsFor(opts), Console.Error);

    // ---- repl / inspection ----

    public static void InvokeRepl()
    {
        var le = new LineEditor(name: null);
        var running = true;

        while (running && le.Edit("shell> ", string.Empty) is { } s)
        {
            Console.WriteLine($"----> [{s}]");
            switch (s)
            {
                case "quit":
                    running = false;
                    break;
                case "history":
                case "!":
                    le.CmdHistoryDump();
                    break;
                case "help":
                case "?":
                    PrintReplHelp();
                    break;
            }
        }
    }

    private static void PrintReplHelp()
    {
        Console.WriteLine("Builtin Commands:");
        Console.WriteLine("  quit - quit,");
        Console.WriteLine("  help - show help, ? - show help");
        Console.WriteLine("  history - show history, ! - show history");
        Console.WriteLine("Keystrokes:");
        Console.WriteLine("  Home, End, Left, Right,  Up, Down, Back, Del, Tab");
        Console.WriteLine("  C-a,  C-e,  C-b,   C-f, C-p,  C-n,       C-d");
        Console.WriteLine("  C-l - clear console to top");
        Console.WriteLine("  C-r - reverse search history");
        Console.WriteLine("  A-b - move backward word");
        Console.WriteLine("  A-f - move forward word");
        Console.WriteLine("  A-d - delete word forward");
        Console.WriteLine("  A-Backspace - delete word backward");
    }
}
