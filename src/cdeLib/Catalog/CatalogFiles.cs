using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Serilog;

namespace cdeLib.Catalog;

/// <summary>
/// Finds catalog files by name alone, in a folder and the folders one level down. It never opens a file, so a
/// legacy <c>.cde</c> is counted without being read (issue #234).
/// </summary>
public static class CatalogFiles
{
    public static IList<string> FindCdex(IEnumerable<string> paths) => Find(paths, ".cdex");

    public static IList<string> FindLegacy(IEnumerable<string> paths) => Find(paths, ".cde");

    public static bool IsLegacy(string path) =>
        string.Equals(Path.GetExtension(path), ".cde", StringComparison.OrdinalIgnoreCase);

    // Windows matches "*.cde" against 8.3 short names too, so ".cdex" files come back; keep the exact extension.
    private static List<string> Find(IEnumerable<string> paths, string extension)
    {
        var result = new List<string>();
        foreach (var path in paths)
        {
            result.AddRange(InFolder(path, extension));

            foreach (var childPath in Directory.GetDirectories(path))
            {
                try
                {
                    result.AddRange(InFolder(childPath, extension));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Logger.Warning("Cannot list {Folder} for {Extension} files, any catalogs there are not found: {Message}",
                        childPath, extension, ex.Message);
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> InFolder(string folder, string extension) =>
        new DirectoryInfo(folder).GetFiles("*" + extension, SearchOption.TopDirectoryOnly)
            .Where(f => string.Equals(f.Extension, extension, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Length)
            .Select(f => f.FullName);
}
