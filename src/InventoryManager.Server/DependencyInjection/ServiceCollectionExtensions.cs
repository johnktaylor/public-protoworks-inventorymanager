using Microsoft.Extensions.DependencyInjection;

namespace InventoryManager.Server.DependencyInjection;

/// <summary>Composition-root registration for the embedded web server.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the one server instance and the session invalidator the desktop
    /// user manager calls. The server's own dependencies are resolved from the
    /// same container, so it shares the desktop's active database and services.
    /// </summary>
    public static IServiceCollection AddInventoryWebServer(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<InventoryWebServer>();
        services.AddSingleton<IWebSessionInvalidator>(
            provider => provider.GetRequiredService<InventoryWebServer>());

        return services;
    }
}
