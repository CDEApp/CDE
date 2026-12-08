using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Serilog;

namespace cdeAppCore;

public interface ILoadCatalogService
{
    /// <summary>
    /// Discover columnar <c>.cdex</c> catalogs (config path, and the current dir unless excluded; one level down).
    /// </summary>
    IList<string> GetColumnarFiles(string configPath);

    /// <summary>
    /// Discover legacy <c>.cde</c> catalogs in the same folders as <see cref="GetColumnarFiles"/>, by file name only:
    /// the files are never opened. Includes ones that already have a <c>.cdex</c> beside them.
    /// </summary>
    IList<string> GetLegacyFiles(string configPath) => [];
}

/// <summary>
/// Frontend-agnostic catalog discovery. Searches the supplied <c>configPath</c> and, unless constructed with
/// <c>includeCurrentDirectory: false</c>, the current directory (each one level down). It lists files only; opening
/// a <c>.cdex</c> is the session's job, and a legacy <c>.cde</c> is never read here (only <c>cde-migrate</c> reads it).
/// </summary>
public class LoadCatalogService : ILoadCatalogService
{
    private readonly ILogger _logger;
    private readonly bool _includeCurrentDirectory;

    /// <param name="logger">Logger for folders that cannot be listed.</param>
    /// <param name="includeCurrentDirectory">
    /// Also search the current directory. cdeWin does; the cdeApi sidecar searches only the requested folder,
    /// because its current directory is just wherever the app was launched.
    /// </param>
    public LoadCatalogService(ILogger logger, bool includeCurrentDirectory = true)
    {
        _logger = logger;
        _includeCurrentDirectory = includeCurrentDirectory;
    }

    private string[] CachePaths(string configPath) =>
        _includeCurrentDirectory ? [".", configPath] : [configPath];

    public IList<string> GetColumnarFiles(string configPath) => FindFiles(CachePaths(configPath), "cdex");

    public IList<string> GetLegacyFiles(string configPath) => FindFiles(CachePaths(configPath), "cde");

    // The search folders can overlap ("." and configPath are the same folder when the app runs in its
    // catalog folder), so drop repeats by full path, keeping the first spelling.
    private List<string> FindFiles(IEnumerable<string> folders, string extension)
    {
        var files = new List<string>();
        foreach (var folder in folders)
        {
            files.AddRange(FilesWithExtension(folder, extension));
            foreach (var child in Directory.GetDirectories(folder))
            {
                try
                {
                    files.AddRange(FilesWithExtension(child, extension));
                }
                catch (Exception ex)
                {
                    // A folder that cannot be listed hides its catalogs, so leave a trace of why.
                    _logger?.Warning("Cannot list {Folder} for .{Extension} files, any catalogs there are not found: {Message}",
                        child, extension, ex.Message);
                }
            }
        }

        return files.DistinctBy(Path.GetFullPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Largest first, as the catalogs have always been listed. The extension check is exact: a wildcard of three
    // letters can also match a longer extension (a .cdex found as .cde) where Windows matches short file names.
    private static IEnumerable<string> FilesWithExtension(string folder, string extension) =>
        new DirectoryInfo(folder).GetFiles($"*.{extension}", SearchOption.TopDirectoryOnly)
            .Where(f => f.Extension.Equals($".{extension}", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Length)
            .Select(f => f.FullName);
}
