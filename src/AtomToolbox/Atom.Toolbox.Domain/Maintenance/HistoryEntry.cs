namespace Atom.Toolbox.Domain.Maintenance;

/// <summary>
/// An audited change. <see cref="Category"/> decides how it is reverted: a tweak page id uses
/// the catalog, <c>startup</c> uses the startup item <see cref="Id"/>, <c>contextmenu</c> uses the
/// context-menu entry <see cref="Id"/>. Entries never carry a command to run.
/// </summary>
public sealed record HistoryEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }

    /// <summary>Tweaks and context menu: true = turned on. Startup: true = disabled.</summary>
    public required bool Applied { get; init; }
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Catalog page id for tweak entries; null for non-tweak entries.</summary>
    public string? PageId { get; init; }

    public string ActionLabel => Category switch
    {
        "startup" => Applied ? "DISABLED" : "ENABLED",
        _ => Applied ? "APPLIED" : "REVERTED"
    };
}
