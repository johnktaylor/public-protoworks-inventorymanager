namespace InventoryManager.Core.Domain;

/// <summary>
/// Controls whether identical ordinary items inside a container are grouped
/// visually in tree and web views.
/// </summary>
public enum VirtualGroupingMode
{
    /// <summary>Follow the database-wide <see cref="DatabaseSettings.VirtualGroupingEnabled"/> setting.</summary>
    Inherit = 0,

    /// <summary>Always group matching items in this container.</summary>
    Enabled = 1,

    /// <summary>Never group items in this container.</summary>
    Disabled = 2,
}
