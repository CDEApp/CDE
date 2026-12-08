using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using cdeLib;
using cdeLib.Catalog;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Infrastructure.Config;
using Humanizer;
using JetBrains.Annotations;
using SlimMessageBus;
using Serilog;

namespace cde.ScanProgress;

[UsedImplicitly]
public class CreateCacheCommandHandler : IRequestHandler<CreateCacheCommand>
{
    private readonly IConfiguration _configuration;
    private readonly IMessageBus _messageBus;
    private readonly OperationCancellation _cancellation;

    public CreateCacheCommandHandler(IConfiguration configuration, IMessageBus messageBus,
        OperationCancellation cancellation)
    {
        _configuration = configuration;
        _messageBus = messageBus;
        _cancellation = cancellation;
    }

    public async Task OnHandle(CreateCacheCommand request, CancellationToken cancellationToken)
    {
        var mainLoopTask = Task.Run(() => MainLoop(request, cancellationToken), cancellationToken);
        var console = new ScanProgressConsole();
        console.Start(mainLoopTask, cancellationToken);
        await mainLoopTask.ConfigureAwait(false);
    }

    private async Task MainLoop(CreateCacheCommand request, CancellationToken cancellationToken)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var re = new RootEntry(_configuration);
        try
        {
            re.SimpleScanCountEvent = (count, currentFile) =>
                FireAndForget.Observe(_messageBus.Publish(new ScanProgressEvent(count, currentFile), cancellationToken: cancellationToken), nameof(ScanProgressEvent));
            re.SimpleScanEndEvent = () =>
                FireAndForget.Observe(_messageBus.Publish(new ScanCompletedEvent(), cancellationToken: cancellationToken), nameof(ScanCompletedEvent));
            re.ExceptionEvent = PrintException;

            foreach (var warning in ScanExcludeWarnings.Lines(request.ExcludePaths, OperatingSystem.IsWindows()))
            {
                ScanProgressConsole.EnqueueMessage(warning);
            }

            re.PopulateRoot(request.Path, request.FollowJunctions,
                ScanExcludeMatcher.ForScanConfig(_configuration.Config?.Scan, request.ExcludePaths),
                (_configuration.Config?.Scan ?? new ScanSection()).Threads, _cancellation.Token);
            if (_cancellation.IsCancellationRequested)
            {
                Console.WriteLine(" * Break key detected incomplete scan will not be saved.");
                return;
            }

            var cdexName = re.ScanCatalogFileName();
            ReuseHashesFromExistingCatalog(re, cdexName);

            re.SortAllChildrenByPath();
            re.SetSummaryFields();
            if (!string.IsNullOrEmpty(request.Description))
            {
                re.Description = request.Description;
            }

            ScanProgressConsole.EnqueueMessage("Saving catalog...");
            re.ActualFileName = cdexName;
            await Task.Run(() => Save(re, cdexName), cancellationToken)
                .ConfigureAwait(false);
            ScanProgressConsole.EnqueueMessage($"Saved to {cdexName}");

            ReportScanSummary(re, cdexName, sw);
            foreach (var line in ScanSkipSummary.Lines(re.ExcludedFolderCount, re.AccessDeniedFolderCount,
                         re.UnreadableFolderCount,
                         re.PathsWithUnauthorisedExceptions, request.Verbose))
            {
                ScanProgressConsole.EnqueueMessage(line);
            }
        }
        catch (ArgumentException ex)
        {
            Log.Error(ex, "Error: {ErrorMessage}", ex.Message);
        }
    }

    private static void Save(RootEntry re, string cdexName)
    {
        try
        {
            ColumnarFormat.Write(re, cdexName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CatalogSaveFailedException(
                $"Could not save {cdexName}: {ex.Message} If another program, such as cde-tauri or cdeWin, has this " +
                "catalog loaded, close it there, or rescan the catalog from the app.", ex);
        }
    }

    /// <summary>
    /// Catalogs are stored in the zero-copy columnar .cdex format. Reuse hashes from an existing
    /// .cdex (reconstructed into a tree) for this scan path when one is found.
    /// </summary>
    private static void ReuseHashesFromExistingCatalog(RootEntry re, string cdexName)
    {
        if (!File.Exists(cdexName))
        {
            return;
        }

        Log.Information("Found cache \"{FileName}\", Updating hashes for new scan from cache file", cdexName);
        using var reader = new ColumnarCatalogReader(cdexName);
        ColumnarHashReuse.CopyHashes(reader, re);
    }

    private static void ReportScanSummary(RootEntry re, string cdexName, System.Diagnostics.Stopwatch sw)
    {
        sw.Stop();
        var elapsedSec = sw.ElapsedMilliseconds / 1000.0;
        if (elapsedSec < 1) elapsedSec = 1;
        var totalCount = re.FileEntryCount + re.DirEntryCount;
        var scansPerSec = (long)(totalCount / elapsedSec);
        var defaultNumberFormat = new NumberFormatInfo();
        var scanCountText = totalCount.ToString("N0", defaultNumberFormat);
        var scansPerSecText = scansPerSec.ToString("N0", defaultNumberFormat);
        ScanProgressConsole.EnqueueMessage($"Total files scanned: {scanCountText}, Average: {scansPerSecText}/sec");

        Log.Information("Scanned path {Path}, Saved to {SavePath}", re.Path, cdexName);
        Log.Information(
            "Scanned Files {FileCount:0,0}, Dirs {DirCount:0,0}, Total size {Size:0,0}", re.FileEntryCount,
            re.DirEntryCount, re.Size.Bytes().Humanize(CultureInfo.CurrentCulture));
    }

    private static void PrintException(string path, Exception ex)
    {
        Console.WriteLine($"Exception {ex.GetType()}, Path \"{path}\"");
    }
}