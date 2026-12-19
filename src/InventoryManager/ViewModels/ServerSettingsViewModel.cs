using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Server;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// The web server settings window. Saving persists the configuration in
/// application settings and applies it immediately; a start failure is shown
/// inline and never closes the window or crashes the app.
/// </summary>
public sealed partial class ServerSettingsViewModel : ObservableObject
{
    private readonly IInventoryWorkspace _workspace;
    private readonly InventoryWebServer _server;
    private readonly IAppUserService _users;
    private readonly IFilePickerService _files;

    public ServerSettingsViewModel(
        IInventoryWorkspace workspace,
        InventoryWebServer server,
        IAppUserService users,
        IFilePickerService files)
    {
        _workspace = workspace;
        _server = server;
        _users = users;
        _files = files;

        // Block Apply/Save until the saved settings have loaded, so a quick click
        // cannot overwrite them with the control defaults.
        IsBusy = true;

        // Load after construction so the window opens immediately and the
        // controls fill in when the settings read completes.
        _ = LoadAsync();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public IReadOnlyList<ServerBindChoice> BindChoices => ServerBindCatalog.All;

    public event Action? CloseRequested;

    public string DatabaseText => _workspace.CurrentDatabasePath is string path
        ? $"Database: {Path.GetFileName(path)}"
        : "No database is open. Open one before enabling the server.";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasUrls => !string.IsNullOrWhiteSpace(UrlsText);

    /// <summary>
    /// True when the server is enabled on every interface over plain HTTP, where
    /// the password and session cookie travel in clear text.
    /// </summary>
    public bool ShowCleartextWarning =>
        EnableServer &&
        string.Equals(SelectedBind?.Address, ServerSettings.AnyAddress, StringComparison.Ordinal) &&
        !UseHttps;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCleartextWarning))]
    public partial bool EnableServer { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCleartextWarning))]
    public partial ServerBindChoice SelectedBind { get; set; } = ServerBindCatalog.Loopback;

    /// <summary>Editable as a decimal because the numeric input binds to one.</summary>
    [ObservableProperty]
    public partial decimal? Port { get; set; } = ServerSettings.DefaultPort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCleartextWarning))]
    public partial bool UseHttps { get; set; }

    [ObservableProperty]
    public partial string? CertificatePath { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Stopped";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUrls))]
    public partial string UrlsText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [RelayCommand]
    private async Task BrowseCertificateAsync()
    {
        string? path = await _files.PickCertificateAsync();

        if (path is not null)
        {
            CertificatePath = path;
        }
    }

    [RelayCommand]
    private void ClearCertificate() => CertificatePath = null;

    /// <summary>Persists and applies without closing the window.</summary>
    [RelayCommand]
    private Task ApplyAsync() => ApplyCoreAsync(close: false);

    /// <summary>Persists, applies, and closes the window.</summary>
    [RelayCommand]
    private Task SaveAsync() => ApplyCoreAsync(close: true);

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();

    private async Task LoadAsync()
    {
        try
        {
            WorkspaceSettings settings = await _workspace.GetSettingsAsync();
            ApplySettings(settings.Server);
            UpdateStatus(_server.Status);
        }
        catch (WorkspaceSettingsException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (Exception)
        {
            ErrorMessage = "The server settings could not be loaded.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ApplyCoreAsync(bool close)
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;

        if (!TryBuildSettings(out ServerSettings settings))
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (settings.Enabled)
            {
                if (_workspace.CurrentDatabasePath is null)
                {
                    ErrorMessage = "Open an inventory database before enabling the web server.";
                    return;
                }

                IReadOnlyList<AppUserSummary> users;

                try
                {
                    users = await _users.ListAsync();
                }
                catch (Exception)
                {
                    ErrorMessage =
                        "The web users could not be read, so the server was not started.";
                    return;
                }

                if (users.Count == 0)
                {
                    ErrorMessage =
                        "Add at least one user before enabling the web server. Use Server > Users.";
                    return;
                }
            }

            // Apply first. Only a state that matches the request is persisted, so a
            // failed start cannot leave Enabled=true on disk.
            ServerStatus status;

            try
            {
                status = await _server.ApplyAsync(settings);
            }
            catch (Exception)
            {
                ErrorMessage = settings.Enabled
                    ? "The web server could not be started."
                    : "The web server could not be stopped.";
                return;
            }

            UpdateStatus(status);

            bool reachedRequestedState =
                status.LastError is null &&
                (settings.Enabled
                    ? status.IsRunning && status.Settings == settings
                    : !status.IsRunning);

            if (!reachedRequestedState)
            {
                ErrorMessage = status.LastError
                    ?? (settings.Enabled
                        ? "The web server did not start with the requested settings."
                        : "The web server did not stop.");
                return;
            }

            try
            {
                await _workspace.SaveServerAsync(settings);
            }
            catch (WorkspaceSettingsException exception)
            {
                ErrorMessage = exception.Message;
                return;
            }
            catch (Exception)
            {
                ErrorMessage =
                    "The server was applied, but the settings could not be saved.";
                return;
            }

            if (close)
            {
                CloseRequested?.Invoke();
            }
        }
        catch (Exception)
        {
            ErrorMessage = "The server settings could not be applied.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool TryBuildSettings(out ServerSettings settings)
    {
        settings = ServerSettings.Default;

        if (Port is not decimal portValue ||
            portValue != decimal.Truncate(portValue) ||
            portValue is < 1 or > 65535)
        {
            ErrorMessage = "The port must be a whole number between 1 and 65535.";
            return false;
        }

        string? certificatePath = string.IsNullOrWhiteSpace(CertificatePath)
            ? null
            : CertificatePath.Trim();

        if (EnableServer && UseHttps && certificatePath is null)
        {
            ErrorMessage = "Choose a PFX certificate file before enabling HTTPS.";
            return false;
        }

        settings = new ServerSettings(
            EnableServer,
            SelectedBind?.Address ?? ServerSettings.LoopbackAddress,
            (int)portValue,
            UseHttps,
            certificatePath);

        return true;
    }

    private void ApplySettings(ServerSettings settings)
    {
        EnableServer = settings.Enabled;
        SelectedBind = ServerBindCatalog.For(settings.BindAddress);
        Port = settings.Port;
        UseHttps = settings.UseHttps;
        CertificatePath = settings.CertificatePath;
    }

    private void UpdateStatus(ServerStatus status)
    {
        StatusText = status switch
        {
            { IsRunning: true } => "Running",
            { LastError: not null } => "Stopped — start failed",
            _ => "Stopped",
        };

        UrlsText = status.IsRunning ? string.Join(Environment.NewLine, status.Urls) : string.Empty;

        if (status.LastError is not null)
        {
            ErrorMessage = status.LastError;
        }
    }
}
