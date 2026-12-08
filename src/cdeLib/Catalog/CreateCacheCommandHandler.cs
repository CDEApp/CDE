using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Infrastructure.Config;
using JetBrains.Annotations;
using SlimMessageBus;

namespace cdeLib.Catalog;

[UsedImplicitly]
public class CreateCacheCommandHandler : IRequestHandler<CreateCacheCommand>
{
    private readonly IConfiguration _configuration;
    private readonly IMessageBus _messageBus;
    private readonly OperationCancellation _cancellation;

    public CreateCacheCommandHandler(IConfiguration configuration, IMessageBus messageBus, OperationCancellation cancellation)
    {
        _configuration = configuration;
        _messageBus = messageBus;
        _cancellation = cancellation;
    }

    public async Task OnHandle(CreateCacheCommand request, CancellationToken cancellationToken)
    {
        var re = new RootEntry(_configuration);
        try
        {
            re.SimpleScanCountEvent = (count, currentFile) =>
                _messageBus.Publish(new ScanProgressEvent(count, currentFile), cancellationToken: cancellationToken);
            re.SimpleScanEndEvent = ScanEndOfEntries;
            re.ExceptionEvent = PrintExceptions;

            re.PopulateRoot(request.Path, request.FollowJunctions,
                ScanExcludeMatcher.ForScanConfig(_configuration.Config?.Scan, request.ExcludePaths),
                (_configuration.Config?.Scan ?? new ScanSection()).Threads, _cancellation.Token);
            if (_cancellation.IsCancellationRequested)
            {
                Console.WriteLine(" * Break key detected incomplete scan will not be saved.");
                return;
            }

            // Catalogs are stored in the zero-copy columnar .cdex format. Reuse the hashes and the description
            // of an existing .cdex for this scan path; a description given to this scan replaces it below.
            var cdexName = re.ScanCatalogFileName();
            if (File.Exists(cdexName))
            {
                Console.WriteLine($"Found cache \"{cdexName}\"");
                Console.WriteLine("Updating hashes on new scan from found cache file.");
                try
                {
                    using var reader = new ColumnarCatalogReader(cdexName);
                    ColumnarHashReuse.CopyHashes(reader, re);
                    re.Description = reader.Description;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                {
                    // Reuse only saves rehashing: an unreadable old catalog is replaced by this scan.
                    Console.WriteLine($"Could not read \"{cdexName}\" ({ex.Message}); it is replaced without reusing its hashes or description.");
                }
            }

            re.SortAllChildrenByPath();
            re.SetSummaryFields();
            if (!string.IsNullOrEmpty(request.Description))
            {
                re.Description = request.Description;
            }

            re.ActualFileName = cdexName;
            await Task.Run(() => ColumnarFormat.Write(re, cdexName), cancellationToken);
            var scanTimeSpan = re.ScanEndUtc - re.ScanStartUtc;
            Console.WriteLine($"Scanned path {re.Path}");
            Console.WriteLine($"Scan time {scanTimeSpan.TotalMilliseconds:0.00} msecs");
            Console.WriteLine($"Saved scanned path {cdexName}");
            Console.WriteLine(
                $"Files {re.FileEntryCount:0,0} Dirs {re.DirEntryCount:0,0} Total Size of Files {re.Size:0,0} bytes");
        }
        catch (ArgumentException aex)
        {
            Console.WriteLine($"Error: {aex.Message}");
        }
    }

    private void PrintExceptions(string path, Exception ex)
    {
        Console.WriteLine($"Exception {ex.GetType()}, Path \"{path}\"");
    }

    private void ScanEndOfEntries()
    {
        Console.WriteLine();
    }
}