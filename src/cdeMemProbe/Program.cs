using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Entities.Soa;

namespace cdeMemProbe;

/// <summary>
/// Standalone footprint probe for cde catalogs. Measures the RETAINED managed heap and process
/// working set after a catalog is fully loaded — the headline metric for the memory-reduction
/// effort. BenchmarkDotNet's MemoryDiagnoser measures allocations during a run, not steady-state
/// retained size, so this lives in its own minimal process.
///
/// Usage:
///   cdeMemProbe --generate &lt;N&gt; [--hashes] [--out &lt;path.cdex&gt;] [--seed N]
///       Generate a synthetic catalog of ~N entries and save it. Prints the path. No measurement.
///
///   cdeMemProbe --report &lt;N&gt; [--out perf.json] [--cde path/to/cde] [--work dir] [--seed N] [--direct]
///       Release performance report (perf.json); see src/cdeBenchmarks/README.md.
///   cdeMemProbe --rescan-phases &lt;dir&gt; [--runs N] [--threads N] [--work dir]
///       Time each rescan phase (enumerate, carry hashes, sort, write, swap) over a real tree; CSV out.
///   cdeMemProbe --compare --current perf.json [--baseline old.json] [--markdown out.md]
///       Show deltas vs the baseline; exit 3 only when the .cdex size grew more than 2%.
///   cdeMemProbe --readme --current perf.json --file Readme.md
///       Regenerate the performance table between the perf-table markers.
///
///   cdeMemProbe --flat &lt;file.cdex&gt; [--pattern X] [--path]
///       Open the catalog over its memory map, search it, and emit one CSV row of footprint metrics.
///
/// Typical flow (clean measurement = generate and measure in separate processes):
///   cdeMemProbe --generate 1000000 --out fixture-1m.cdex
///   cdeMemProbe --flat fixture-1m.cdex
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            await Console.Error.WriteLineAsync(
                "usage: cdeMemProbe --generate <N> [--hashes] [--out <path.cdex>] [--seed N]\n" +
                "       cdeMemProbe --flat <file.cdex> [--pattern X] [--path]");
            return 1;
        }

        if (HasFlag(args, "--search-child", out var childFile) && !string.IsNullOrEmpty(childFile))
        {
            return ReportRunner.RunSearchChildMode(childFile);
        }

        if (HasFlag(args, "--report", out var reportSize))
        {
            if (!long.TryParse(reportSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) || size <= 0)
            {
                await Console.Error.WriteLineAsync("--report requires a positive entry count, e.g. --report 1000000");
                return 1;
            }
            return ReportRunner.Run(args, size, name => HasFlag(args, name, out var v) ? v : null);
        }

        if (HasFlag(args, "--rescan-phases", out var rescanRoot) && !string.IsNullOrEmpty(rescanRoot))
        {
            return RescanPhases.Run(rescanRoot, name => HasFlag(args, name, out var v) ? v : null);
        }

        if (HasFlag(args, "--dir-stat", out var statCdex) && !string.IsNullOrEmpty(statCdex))
        {
            return DirStatProbe.Run(statCdex, name => HasFlag(args, name, out var v) ? v : null);
        }

        if (HasFlag(args, "--compare", out _))
        {
            return PerfCommands.Compare(name => HasFlag(args, name, out var v) ? v : null);
        }

        if (HasFlag(args, "--readme", out _))
        {
            return PerfCommands.Readme(name => HasFlag(args, name, out var v) ? v : null);
        }

        if (HasFlag(args, "--soa", out _))
        {
            return MeasureSoa(args);
        }

        if (HasFlag(args, "--flat", out var flatFile))
        {
            return MeasureFlat(args, flatFile);
        }

        if (HasFlag(args, "--generate", out var genValue))
        {
            return await GenerateAsync(args, genValue);
        }

        await Console.Error.WriteLineAsync($"unknown arguments: {string.Join(' ', args)}");
        return 1;
    }

    private static async Task<int> GenerateAsync(string[] args, string? countArg)
    {
        if (!int.TryParse(countArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
        {
            await Console.Error.WriteLineAsync("--generate requires a positive entry count, e.g. --generate 1000000");
            return 1;
        }

        var withHashes = HasFlag(args, "--hashes", out _);
        var sharedNames = HasFlag(args, "--shared-names", out _);
        var seed = HasFlag(args, "--seed", out var seedArg) && int.TryParse(seedArg, out var s) ? s : 42;
        var outPath = HasFlag(args, "--out", out var outArg) && !string.IsNullOrWhiteSpace(outArg)
            ? outArg!
            : Path.Combine(Path.GetTempPath(), $"cde-synthetic-{count}{(withHashes ? "-hashed" : "")}.cdex");

        await Console.Error.WriteLineAsync($"Generating ~{count:N0} entries (hashes={withHashes}, seed={seed}) ...");
        var sw = Stopwatch.StartNew();
        var root = SyntheticCatalog.Generate(count, withHashes, seed, sharedNames: sharedNames);
        root.ActualFileName = outPath;
        ColumnarFormat.Write(EntryStore.Build(root), outPath);
        sw.Stop();

        var actual = root.FileEntryCount + root.DirEntryCount;
        var fileInfo = new FileInfo(outPath);
        await Console.Error.WriteLineAsync(
            $"Wrote {actual:N0} entries to {outPath} ({fileInfo.Length:N0} bytes on disk) in {sw.ElapsedMilliseconds:N0} ms");
        await Console.Out.WriteLineAsync(outPath);
        return 0;
    }

    /// <summary>
    /// Measure the retained footprint of the PROTOTYPE struct-of-arrays EntryStore, for comparison
    /// with the pointer-tree model. Usage: cdeMemProbe --soa --generate N [--shared-names] [--hashes]
    /// </summary>
    private static int MeasureSoa(string[] args)
    {
        if (!HasFlag(args, "--generate", out var countArg)
            || !int.TryParse(countArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            || count <= 0)
        {
            Console.Error.WriteLine("--soa requires --generate <N>, e.g. --soa --generate 1000000");
            return 1;
        }

        var withHashes = HasFlag(args, "--hashes", out _);
        var sharedNames = HasFlag(args, "--shared-names", out _);

        Console.Error.WriteLine(
            $"Building SoA EntryStore for ~{count:N0} entries (hashes={withHashes}, sharedNames={sharedNames}) ...");

        var store = BuildStoreReleasingTree(count, withHashes, sharedNames);

        // Settle so only the live EntryStore (not the now-dead source tree) is counted.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var managed = GC.GetTotalMemory(true);
        GC.KeepAlive(store);
        var bytesPerEntry = store.Count > 0 ? (double)managed / store.Count : 0;

        // Sanity-check the SoA actually works as a searchable structure.
        var matches = 0;
        EntryStoreSearch.Find(store, sharedNames ? "x" : ".txt",
            regexMode: false, includePath: false, includeFiles: true, includeFolders: true, _ => matches++);

        Console.WriteLine("model,entries,managedBytes,bytesPerEntry");
        Console.WriteLine(string.Join(',', "soa",
            store.Count.ToString(CultureInfo.InvariantCulture),
            managed.ToString(CultureInfo.InvariantCulture),
            bytesPerEntry.ToString("F2", CultureInfo.InvariantCulture)));
        Console.Error.WriteLine($"sanity: {matches:N0} name matches; full path[1] = {store.FullPath(1)}");
        return 0;
    }

    // Separate non-inlined method so the source tree local is out of scope (collectable) before we
    // measure the store in the caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static EntryStore BuildStoreReleasingTree(int count, bool withHashes, bool sharedNames)
    {
        var tree = SyntheticCatalog.Generate(count, withHashes, seed: 42, sharedNames: sharedNames);
        return EntryStore.Build(tree);
    }

    /// <summary>
    /// Measure the zero-copy mmap path: open the columnar file (no managed load), run a search, and
    /// report retained heap, allocations DURING the search, working set, and timing.
    /// Usage: cdeMemProbe --flat &lt;file.cdex&gt; [--pattern X] [--path]
    /// </summary>
    private static int MeasureFlat(string[] args, string? flatFile)
    {
        if (string.IsNullOrWhiteSpace(flatFile) || !File.Exists(flatFile))
        {
            Console.Error.WriteLine("--flat requires an existing <file.cdex>");
            return 1;
        }

        var pattern = HasFlag(args, "--pattern", out var p) && !string.IsNullOrEmpty(p) ? p! : ".txt";
        var pathMode = HasFlag(args, "--path", out _);

        // Settle, then snapshot allocation + heap baselines so we can isolate the search's own cost.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapBefore = GC.GetTotalMemory(true);

        var openSw = Stopwatch.StartNew();
        using var reader = new ColumnarCatalogReader(flatFile);
        openSw.Stop();

        var allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        var searchSw = Stopwatch.StartNew();
        var matches = pathMode
            ? reader.FindPath(pattern, includeFiles: true, includeFolders: true)
            : reader.FindName(pattern, includeFiles: true, includeFolders: true);
        searchSw.Stop();
        var allocDuringSearch = GC.GetTotalAllocatedBytes(precise: true) - allocBefore;

        var heapAfter = GC.GetTotalMemory(false); // no forced collect: show what the search left live
        using var proc = Process.GetCurrentProcess();
        var workingSet = proc.WorkingSet64;
        var fileBytes = new FileInfo(flatFile).Length;
        GC.KeepAlive(reader);

        var heapPerEntry = reader.Count > 0 ? (double)heapAfter / reader.Count : 0;

        Console.WriteLine(
            "file,entries,mode,openMs,searchMs,matches,allocDuringSearch,heapBytes,heapPerEntry,workingSet,fileBytes");
        Console.WriteLine(string.Join(',',
            Path.GetFileName(flatFile),
            reader.Count.ToString(CultureInfo.InvariantCulture),
            pathMode ? "path" : "name",
            openSw.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture),
            searchSw.Elapsed.TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture),
            matches.ToString(CultureInfo.InvariantCulture),
            allocDuringSearch.ToString(CultureInfo.InvariantCulture),
            heapAfter.ToString(CultureInfo.InvariantCulture),
            heapPerEntry.ToString("F2", CultureInfo.InvariantCulture),
            workingSet.ToString(CultureInfo.InvariantCulture),
            fileBytes.ToString(CultureInfo.InvariantCulture)));
        Console.Error.WriteLine(
            $"baseline heap before open: {heapBefore:N0} B; sample path[1] = {reader.FullPath(1)}");
        return 0;
    }

    /// <summary>
    /// Returns true if <paramref name="name"/> is present. If the next token is not another flag it
    /// is returned as <paramref name="value"/> (so both <c>--generate 100</c> and bare flags work).
    /// </summary>
    private static bool HasFlag(string[] args, string name, out string? value)
    {
        value = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) continue;
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[i + 1];
            }
            return true;
        }
        return false;
    }
}
