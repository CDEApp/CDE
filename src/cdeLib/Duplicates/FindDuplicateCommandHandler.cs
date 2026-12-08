using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using cdeLib.Catalog;
using cdeLib.Entities.Columnar;
using JetBrains.Annotations;
using Serilog;
using SlimMessageBus;

namespace cdeLib.Duplicates;

[UsedImplicitly]
public class FindDuplicateCommandHandler : IRequestHandler<FindDuplicatesCommand>
{
    private readonly Duplication _duplication;
    private readonly Func<IList<string>> _findCatalogs;
    private readonly ILogger _logger;

    public FindDuplicateCommandHandler(Duplication duplication, ILogger logger)
        : this(duplication, logger, () => CatalogFiles.FindCdex(["./"]))
    {
    }

    internal FindDuplicateCommandHandler(Duplication duplication, ILogger logger, Func<IList<string>> findCatalogs)
    {
        _duplication = duplication;
        _logger = logger;
        _findCatalogs = findCatalogs;
    }

    public Task OnHandle(FindDuplicatesCommand request, CancellationToken cancellationToken)
    {
        // Dupes is read-only: work directly over the memory-mapped .cdex readers, no pointer tree.
        var cdexFiles = _findCatalogs();
        if (cdexFiles.Count == 0)
        {
            _logger.Warning("No .cdex catalogs found. Run cde-migrate to convert legacy .cde catalogs, or cde scan to create new ones.");
            return Task.CompletedTask;
        }

        var readers = new List<ColumnarCatalogReader>(cdexFiles.Count);
        try
        {
            foreach (var file in cdexFiles)
            {
                try
                {
                    readers.Add(new ColumnarCatalogReader(file));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                               or ArgumentException)
                {
                    // One corrupt or locked catalog must not abort the whole command.
                    _logger.Warning("Skipping unreadable catalog {File}: {Message}", file, ex.Message);
                }
            }

            if (readers.Count == 0)
            {
                _logger.Warning("No readable .cdex catalogs found.");
                return Task.CompletedTask;
            }

            foreach (var reader in readers)
            {
                if (reader.Hashes == CatalogHashes.Legacy)
                    _logger.Warning("{File} has hashes from an older cde version; they are ignored. Run cde hash to recompute them.", reader.FilePath);
            }

            _duplication.FindDuplicates(readers, request.Output);
        }
        finally
        {
            foreach (var reader in readers)
                reader.Dispose();
        }

        return Task.CompletedTask;
    }
}