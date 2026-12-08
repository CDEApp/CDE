using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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
    private readonly ILogger _logger;

    public UpdateCommandHandler(ILogger logger)
    {
        _logger = logger;
    }

    public Task OnHandle(UpdateCommand request, CancellationToken cancellationToken)
    {
        if (request.FileName?.EndsWith(".cdex", StringComparison.OrdinalIgnoreCase) != true)
            throw new ArgumentException($"{request.FileName} is not a .cdex catalog.", nameof(request));

        SetCdexDescription(request);
        return Task.CompletedTask;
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
