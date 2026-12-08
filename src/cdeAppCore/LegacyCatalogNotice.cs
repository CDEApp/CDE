using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace cdeAppCore;

/// <summary>
/// The notice a frontend shows when a catalog folder holds legacy <c>.cde</c> files. The apps no longer read that
/// format; <c>cde-migrate</c> converts it. Text only: the file names come from <see cref="Session.ICatalogSession.LegacyCatalogs"/>.
/// </summary>
public static class LegacyCatalogNotice
{
    /// <summary>The Readme section that describes the migration.</summary>
    public const string DocsUrl = "https://github.com/CDEApp/CDE#cde-migrate";

    /// <summary>The command that converts every <c>.cde</c> in <paramref name="folder"/> and one folder below it.</summary>
    public static string Command(string folder) => $"cde-migrate \"{folder}\"";

    /// <summary>One <see cref="Command"/> for each folder that holds one of <paramref name="legacyPaths"/>, in order.</summary>
    public static IReadOnlyList<string> Commands(IEnumerable<string> legacyPaths) =>
        legacyPaths.Select(Path.GetDirectoryName)
            .Where(dir => !string.IsNullOrEmpty(dir))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Command)
            .ToList();

    /// <summary>The whole notice, or null when there are no legacy files.</summary>
    public static string Message(IReadOnlyCollection<string> legacyPaths)
    {
        if (legacyPaths.Count == 0) return null;
        var noun = legacyPaths.Count == 1 ? "catalog" : "catalogs";
        var commands = string.Join(Environment.NewLine, Commands(legacyPaths));
        return $"{legacyPaths.Count} legacy .cde {noun} not loaded. This version no longer reads the old .cde format. " +
               $"Convert {(legacyPaths.Count == 1 ? "it" : "them")} to .cdex with cde-migrate, then reload:" +
               $"{Environment.NewLine}{Environment.NewLine}{commands}{Environment.NewLine}{Environment.NewLine}" +
               $"More: {DocsUrl}";
    }
}
