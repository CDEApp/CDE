using System.Collections.Generic;
using cdeAppCore.Dtos;

namespace cdeApi;

/// <summary>Catalog list + status-bar figures (catalogs loaded, total entries, process memory).</summary>
public sealed class CatalogsResponse
{
    public IReadOnlyList<CatalogInfoDto> Catalogs { get; set; }
    /// <summary>The working folder (where catalogs were last loaded from, and new ones are written); null before any load.</summary>
    public string CatalogDir { get; set; }
    public int CatalogsLoaded { get; set; }
    public long TotalEntries { get; set; }
    public long MemoryBytes { get; set; }
    /// <summary>Full paths of the legacy .cde files the last load found (by name only, never opened); the UI tells the user to run cde-migrate.</summary>
    public IReadOnlyList<string> LegacyCatalogs { get; set; } = [];
    /// <summary>AppConfig:Scan:StaleAfterDays as of this request (appsettings reloads apply); 0 means no stale marker.</summary>
    public int StaleAfterDays { get; set; }
    /// <summary>AppConfig:Scan:RescanStaleOnStartup as of this request.</summary>
    public bool RescanStaleOnStartup { get; set; }
}

/// <summary>
/// A shell-action request. <see cref="Ref"/> is a session entry reference (catalog id + entry
/// index) — never a client-supplied path; the server resolves and existence-checks it (D11).
/// <see cref="Action"/> is one of <c>open</c>/<c>explore</c>/<c>properties</c>/<c>custom</c>;
/// for <c>custom</c>, <see cref="CommandId"/> indexes the configured custom-command list.
/// </summary>
public sealed class ShellRequest
{
    public string Ref { get; set; }
    public string Action { get; set; }
    public int? CommandId { get; set; }
}

/// <summary>A configured custom command as a menu item; <see cref="Id"/> is the <see cref="ShellRequest.CommandId"/> that runs it.</summary>
public sealed class ShellCommandInfo
{
    public int Id { get; set; }
    public string Label { get; set; }
}
