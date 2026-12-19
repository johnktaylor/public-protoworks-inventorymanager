using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Services;
using InventoryManager.Server.Endpoints;
using InventoryManager.Server.Http;
using InventoryManager.Server.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace InventoryManager.Server.Hosting;

/// <summary>
/// One running Kestrel instance. A fresh application, session store, and rate
/// limiter are built for each start, and every data service is constructed over
/// a context factory fixed to the database path captured at start. A request
/// that outlives a stop therefore can never reach the next database.
/// </summary>
internal sealed class RunningServer
{
    /// <summary>Largest accepted request body, in bytes.</summary>
    private const long MaxRequestBodyBytes = 64 * 1024;

    private static readonly TimeSpan _stopTimeout = TimeSpan.FromSeconds(5);

    private readonly WebApplication _app;

    private RunningServer(
        WebApplication app,
        RunningServerConfig config,
        string databasePath,
        WebSessionStore sessions,
        IReadOnlyList<string> urls)
    {
        _app = app;
        Config = config;
        DatabasePath = databasePath;
        Sessions = sessions;
        Urls = urls;
    }

    public RunningServerConfig Config { get; }

    public ServerSettings? Settings => Config.SourceSettings;

    public string DatabasePath { get; }

    public WebSessionStore Sessions { get; }

    public IReadOnlyList<string> Urls { get; }

    public static async Task<RunningServer> StartAsync(
        TimeProvider clock,
        RunningServerConfig config,
        string databasePath,
        string? certificatePassword,
        IInventoryProfileCatalog profileCatalog,
        CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(RunningServer).Assembly.GetName().Name,
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
        });

        // No console logger: stdout belongs to the host app, and a silent
        // logger keeps Kestrel from writing to a hidden or piped console.
        builder.Logging.ClearProviders();
        ConfigureKestrel(builder, config, certificatePassword);

        // One immutable factory for this server's whole lifetime. The data
        // services below are built from it, not from the desktop's mutable
        // locator.
        ServerDbContextFactory contextFactory = new(databasePath);

        IInventoryService inventory = new InventoryService(contextFactory, clock);
        ITreeQueryService tree = new TreeQueryService(contextFactory);
        IInventoryTypeService types = new InventoryTypeService(contextFactory, profileCatalog);
        IDatabaseProfileService profiles = new DatabaseProfileService(contextFactory, clock, profileCatalog);
        IVirtualGroupingService virtualGrouping = new VirtualGroupingService(contextFactory, clock);
        IItemSortService itemSort = new ItemSortService(contextFactory, clock);
        IAppUserService users = new AppUserService(contextFactory, clock);
        IItemAttachmentService attachments = new ItemAttachmentService(contextFactory, clock);

        WebSessionStore sessions = new(clock);
        LoginRateLimiter limiter = new(clock);
        SpaContent spa = new(AppContext.BaseDirectory);

        ConfigureServices(
            builder.Services,
            contextFactory,
            inventory,
            tree,
            types,
            profiles,
            virtualGrouping,
            itemSort,
            profileCatalog,
            users,
            attachments,
            sessions,
            limiter,
            spa,
            clock);

        WebApplication app = builder.Build();

        try
        {
            ConfigurePipeline(app, spa, config.ProxyTrust);
            await app.StartAsync(cancellationToken);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return new RunningServer(app, config, databasePath, sessions, ReadUrls(app));
    }

    /// <summary>True when a start with these values would produce the same server.</summary>
    public bool Matches(ServerSettings settings, string databasePath) =>
        Settings == settings &&
        Config.ProxyTrust is null &&
        string.Equals(DatabasePath, databasePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Stops Kestrel gracefully with a short timeout. Returns null on success or a
    /// user-facing reason on failure. This never throws: the caller decides
    /// how to handle a stop failure.
    /// </summary>
    public async Task<string?> StopAsync(CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(_stopTimeout);

        try
        {
            await _app.StopAsync(linked.Token);
            return null;
        }
        catch (OperationCanceledException)
        {
            Trace.TraceWarning("The web server did not stop within its timeout.");
            return "The web server did not stop within its timeout.";
        }
        catch (Exception exception)
        {
            Trace.TraceError($"The web server failed to stop cleanly: {exception}");
            return "The web server could not be stopped cleanly.";
        }
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private static void ConfigureKestrel(
        WebApplicationBuilder builder,
        RunningServerConfig config,
        string? certificatePassword)
    {
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;

            if (config.UseHttps)
            {
                string certificatePath = config.CertificatePath
                    ?? throw new InvalidOperationException("HTTPS requires a certificate path.");

                options.Listen(
                    config.BindAddress,
                    config.Port,
                    listen => listen.UseHttps(certificatePath, certificatePassword));
            }
            else
            {
                options.Listen(config.BindAddress, config.Port);
            }
        });
    }

    private static void ConfigureServices(
        IServiceCollection services,
        ServerDbContextFactory contextFactory,
        IInventoryService inventory,
        ITreeQueryService tree,
        IInventoryTypeService types,
        IDatabaseProfileService profiles,
        IVirtualGroupingService virtualGrouping,
        IItemSortService itemSort,
        IInventoryProfileCatalog profileCatalog,
        IAppUserService users,
        IItemAttachmentService attachments,
        WebSessionStore sessions,
        LoginRateLimiter limiter,
        SpaContent spa,
        TimeProvider clock)
    {
        services.AddProblemDetails();

        services.ConfigureHttpJsonOptions(options =>
        {
            JsonSerializerOptions serializer = options.SerializerOptions;

            // Unknown members are a mistake, not something to ignore: a client
            // that misspells a field must find out instead of losing the value.
            serializer.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            serializer.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
            serializer.Converters.Add(new UtcDateTimeOffsetJsonConverter());
        });

        // The context factory is fixed to the snapshot path, and every data
        // service is built over it. No endpoint resolves a service from the
        // desktop's mutable locator.
        services.AddSingleton<IDbContextFactory<InventoryDbContext>>(contextFactory);
        services.AddSingleton(inventory);
        services.AddSingleton(tree);
        services.AddSingleton(types);
        services.AddSingleton(profiles);
        services.AddSingleton(virtualGrouping);
        services.AddSingleton(itemSort);
        services.AddSingleton(profileCatalog);
        services.AddSingleton(users);
        services.AddSingleton(attachments);
        services.AddSingleton(clock);

        services.AddSingleton(sessions);
        services.AddSingleton(limiter);
        services.AddSingleton(spa);
    }

    private static void ConfigurePipeline(
        WebApplication app,
        SpaContent spa,
        ProxyTrustOptions? proxyTrust)
    {
        if (proxyTrust is not null)
        {
            // Run before security headers, auth cookies, and rate limiting so
            // trusted X-Forwarded-Proto and X-Forwarded-For values apply to
            // HSTS, __Host- cookies, and per-client login throttling.
            app.UseForwardedHeaders(proxyTrust.ToForwardedHeadersOptions());
        }

        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseMiddleware<ApiExceptionMiddleware>();
        app.UseMiddleware<JsonContentTypeMiddleware>();
        app.UseMiddleware<SessionAuthenticationMiddleware>();

        if (Directory.Exists(spa.WebRootPath))
        {
            FileExtensionContentTypeProvider contentTypeProvider = new();
            contentTypeProvider.Mappings[".webmanifest"] = "application/manifest+json";

            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(spa.WebRootPath),
                ContentTypeProvider = contentTypeProvider,
                OnPrepareResponse = context =>
                {
                    string? path = context.Context.Request.Path.Value;
                    if (string.IsNullOrEmpty(path))
                    {
                        return;
                    }

                    if (string.Equals(path, "/sw.js", StringComparison.OrdinalIgnoreCase))
                    {
                        context.Context.Response.Headers.CacheControl = "no-cache";
                        context.Context.Response.Headers["Service-Worker-Allowed"] = "/";
                    }
                    else if (string.Equals(path, "/manifest.webmanifest", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(path, "/index.html", StringComparison.OrdinalIgnoreCase))
                    {
                        context.Context.Response.Headers.CacheControl = "no-cache";
                    }
                    else if (path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase))
                    {
                        context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                    }
                },
            });
        }

        app.MapAuthEndpoints();
        app.MapTypeEndpoints();
        app.MapContainerEndpoints();
        app.MapNodeEndpoints();
        app.MapItemEndpoints();
        app.MapFallback(spa.HandleFallbackAsync);
    }

    private static List<string> ReadUrls(WebApplication app)
    {
        IServer? server = app.Services.GetService<IServer>();
        IServerAddressesFeature? addresses = server?.Features.Get<IServerAddressesFeature>();

        return addresses?.Addresses?.ToList() ?? [];
    }
}
