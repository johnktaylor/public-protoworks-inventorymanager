using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Data.DependencyInjection;
using InventoryManager.Server;
using InventoryManager.Server.DependencyInjection;
using InventoryManager.Services;
using InventoryManager.ViewModels;
using InventoryManager.Views;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryManager;

public partial class App : Application
{
    private ServiceProvider? _services;
    private bool _shutdownInProgress;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            ServiceCollection services = new();
            string appVersion = AppVersionReader.GetVersion(typeof(App).Assembly);
            services.AddInventoryManagerData(appVersion);
            services.AddInventoryWebServer();
            services.AddSingleton<ProfileIconGeometryCache>();
            services.AddSingleton<WindowOwner>();
            services.AddSingleton<DialogService>();
            services.AddSingleton<IDialogService>(provider => provider.GetRequiredService<DialogService>());
            services.AddSingleton<IConfirmationService>(provider => provider.GetRequiredService<DialogService>());
            services.AddSingleton<IFilePickerService, AvaloniaFilePickerService>();
            services.AddSingleton<IReportPdfExporter, SkiaReportPdfExporter>();
            services.AddSingleton<IThemeService, ThemeService>();
            services.AddSingleton<IUserInterfaceDispatcher, AvaloniaUserInterfaceDispatcher>();
            services.AddSingleton<IDatabaseChangeMonitor, FileSystemDatabaseChangeMonitor>();
            services.AddSingleton(new ApplicationInfo("Inventory Manager", appVersion, "Protoworks"));
            services.AddSingleton<MainWindowViewModel>();

            _services = services.BuildServiceProvider();

            MainWindow window = new();
            window.AttachIconGeometryCache(_services.GetRequiredService<ProfileIconGeometryCache>());
            _services.GetRequiredService<WindowOwner>().Window = window;
            window.DataContext = _services.GetRequiredService<MainWindowViewModel>();

            desktop.MainWindow = window;

            // The embedded server must stop before the process exits. Cancel the
            // first request, stop asynchronously so the UI thread is never
            // blocked, then ask to shut down again; the guard lets that second
            // request through.
            desktop.ShutdownRequested += (_, args) =>
            {
                if (_shutdownInProgress || _services is null)
                {
                    return;
                }

                InventoryWebServer server = _services.GetRequiredService<InventoryWebServer>();

                if (!server.Status.IsRunning)
                {
                    return;
                }

                args.Cancel = true;
                _shutdownInProgress = true;
                _ = ShutdownAsync(desktop, server);
            };

            desktop.Exit += (_, _) => _services?.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task ShutdownAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        InventoryWebServer server)
    {
        try
        {
            // Stops Kestrel and releases the lifecycle gate. It records its own
            // failures; the finally still guarantees the desktop exits.
            await server.DisposeAsync();
        }
        finally
        {
            desktop.Shutdown();
        }
    }
}
