using CommunityToolkit.Mvvm.Input;

namespace InventoryManager.ViewModels;

/// <summary>One entry in the File / Open recent menu.</summary>
public sealed class RecentDatabaseViewModel
{
    public RecentDatabaseViewModel(string path, Func<string, Task> openAsync)
    {
        Path = path;
        DisplayName = path;
        OpenCommand = new AsyncRelayCommand(() => openAsync(path));
    }

    public string Path { get; }

    public string DisplayName { get; }

    public IAsyncRelayCommand OpenCommand { get; }
}
