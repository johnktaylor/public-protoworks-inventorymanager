namespace InventoryManager.Server;

/// <summary>
/// Drops every live web session belonging to one user. The desktop user manager
/// calls this after a delete or a password reset so an open browser cannot keep
/// using credentials that no longer exist. It is a no-op while the server is
/// stopped.
/// </summary>
public interface IWebSessionInvalidator
{
    void InvalidateUser(Guid userId);
}
