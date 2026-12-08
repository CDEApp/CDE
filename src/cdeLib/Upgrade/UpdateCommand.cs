using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using cdeLib.Catalog;
using cdeLib.Entities.Columnar;
using CatalogFile = cdeLib.Infrastructure.CatalogFile;
using JetBrains.Annotations;
using SlimMessageBus;
using Serilog;

namespace cdeLib.Upgrade;

public class UpdateCommand : IRequest
{
    public string FileName { get; set; }
    public string Description { get; set; }
}

[UsedImplicitly]
public class UpdateCommandHandler : IRequestHandler<UpdateCommand>
{
    private readonly ICatalogRepository _catalogRepository;
    private readonly ILogger _logger;

    public UpdateCommandHandler(ICatalogRepository catalogRepository, ILogger logger)
    {
        _catalogRepository = catalogRepository;
        _logger = logger;
    }

    public async Task OnHandle(UpdateCommand request, CancellationToken cancellationToken)
    {
        if (request.FileName?.EndsWith(".cdex", StringComparison.OrdinalIgnoreCase) == true)
        {
            SetCdexDescription(request);
            return;
        }

        var rootEntry = _catalogRepository.LoadDirCache(request.FileName);
        var isDirty = false;

        if (!string.IsNullOrEmpty(request.Description))
        {
            _logger.Information("updating catalog {FileName} with description {Description}", request.FileName,
                request.Description);
            rootEntry.Description = request.Description;
            isDirty = true;
        }

        if (isDirty)
            await _catalogRepository.Save(rootEntry);
    }

    private void SetCdexDescription(UpdateCommand request)
    {
        if (string.IsNullOrEmpty(request.Description)) return;

        var target = CatalogFile.SavePath(request.FileName);
        var staged = CatalogFile.StagingPath(target);
        try
        {
            using (var reader = new ColumnarCatalogReader(target))
            {
                if (string.Equals(reader.Description ?? "", request.Description, StringComparison.Ordinal)) return;
                _logger.Information("updating catalog {FileName} with description {Description}", request.FileName,
                    request.Description);
                ColumnarFormat.WriteWithDescription(reader, request.Description, staged);
            }

            CatalogFile.Replace(staged, target);
        }
        finally
        {
            try { File.Delete(staged); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the save error is the one to report */ }
        }
    }
}
