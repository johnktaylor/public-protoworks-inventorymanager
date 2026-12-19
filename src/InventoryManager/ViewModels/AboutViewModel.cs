using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// Content of the About dialog. The product identity is injected rather than
/// read from the assembly here, so the view model can be created and tested
/// anywhere.
/// </summary>
public sealed partial class AboutViewModel : ObservableObject
{
    private readonly ApplicationInfo _applicationInfo;

    public AboutViewModel(ApplicationInfo applicationInfo)
    {
        _applicationInfo = applicationInfo;
    }

    public string ApplicationName => _applicationInfo.Name;

    public string Publisher => _applicationInfo.Publisher;

    public string Copyright => $"© 2026 {Publisher}. Licensed under the Apache License, Version 2.0.";

    public string AppVersion => _applicationInfo.Version;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound as a DataContext instance property in Avalonia compiled XAML.")]
    public string Description =>
        "A local inventory manager for workshops, trade storerooms, creative gear, "
        + "and emergency supplies. Keep track of what you have, where it is stored, "
        + "and when items run low, expire, or need maintenance.";

    public event Action? CloseRequested;

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}
