using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Server;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// The desktop-only user manager. Web users live in the active database, and
/// every change is written through <see cref="IAppUserService"/>; the window
/// never sees a password hash. Deleting a user or resetting a password also
/// drops that user's live web sessions.
/// </summary>
public sealed partial class UsersViewModel : ObservableObject
{
    private readonly IAppUserService _users;
    private readonly IConfirmationService _confirmations;
    private readonly IWebSessionInvalidator? _sessions;

    public UsersViewModel(
        IAppUserService users,
        IConfirmationService confirmations,
        IWebSessionInvalidator? sessions = null)
    {
        _users = users;
        _confirmations = confirmations;
        _sessions = sessions;

        _ = ReloadAsync();
    }

    public ObservableCollection<AppUserRowViewModel> Users { get; } = [];

    public event Action? CloseRequested;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool HasSelection => SelectedUser is not null;

    public bool CanDelete => SelectedUser is not null && Users.Count > 1;

    public bool IsEmpty => !IsBusy && !HasUsers;

    [ObservableProperty]
    public partial AppUserRowViewModel? SelectedUser { get; set; }

    [ObservableProperty]
    public partial string? NewUserName { get; set; }

    [ObservableProperty]
    public partial string? NewPassword { get; set; }

    [ObservableProperty]
    public partial string? RenameUserName { get; set; }

    [ObservableProperty]
    public partial string? ResetPassword { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasUsers { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    partial void OnSelectedUserChanged(AppUserRowViewModel? value)
    {
        RenameUserName = value?.UserName;
        ResetPassword = null;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanDelete));
        NotifyCommandStates();
    }

    partial void OnIsBusyChanged(bool value) => NotifyCommandStates();

    [RelayCommand]
    private Task RefreshAsync() => ReloadAsync();

    [RelayCommand(CanExecute = nameof(CanRunUserOperation))]
    private Task AddUserAsync() => RunAsync(async () =>
    {
        string userName = NewUserName?.Trim() ?? string.Empty;
        string password = NewPassword ?? string.Empty;

        if (userName.Length == 0)
        {
            ErrorMessage = "Enter a user name.";
            return;
        }

        if (password.Length == 0)
        {
            ErrorMessage = "Enter a password.";
            return;
        }

        AppUserSummary created = await _users.CreateAsync(userName, password);
        NewUserName = null;
        NewPassword = null;
        StatusMessage = $"Added {created.UserName}.";
        await LoadUsersAsync(created.Id);
    });

    [RelayCommand(CanExecute = nameof(HasSelectedUserAndNotBusy))]
    private Task RenameUserAsync() => RunAsync(async () =>
    {
        AppUserRowViewModel selected = SelectedUser
            ?? throw new InventoryRuleException("Select a user first.");

        string name = RenameUserName?.Trim() ?? string.Empty;

        if (name.Length == 0)
        {
            ErrorMessage = "Enter a user name.";
            return;
        }

        AppUserSummary renamed = await _users.RenameAsync(selected.Id, name);
        StatusMessage = $"Renamed {selected.UserName} to {renamed.UserName}.";
        await LoadUsersAsync(renamed.Id);
    });

    [RelayCommand(CanExecute = nameof(HasSelectedUserAndNotBusy))]
    private Task ResetPasswordAsync() => RunAsync(async () =>
    {
        AppUserRowViewModel selected = SelectedUser
            ?? throw new InventoryRuleException("Select a user first.");

        string password = ResetPassword ?? string.Empty;

        if (password.Length == 0)
        {
            ErrorMessage = "Enter a new password.";
            return;
        }

        await _users.ResetPasswordAsync(selected.Id, password);
        _sessions?.InvalidateUser(selected.Id);
        ResetPassword = null;
        StatusMessage = $"Password reset for {selected.UserName}.";

        // Reload so the row's "updated" timestamp reflects the reset.
        await LoadUsersAsync(selected.Id);
    });

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedUser))]
    private Task DeleteUserAsync() => RunAsync(async () =>
    {
        AppUserRowViewModel selected = SelectedUser
            ?? throw new InventoryRuleException("Select a user first.");

        bool confirmed = await _confirmations.ConfirmAsync(
            "Delete user",
            $"Delete the user {selected.UserName}? Their browser sessions will be signed out.",
            "Delete user");

        if (!confirmed)
        {
            return;
        }

        await _users.DeleteAsync(selected.Id);
        _sessions?.InvalidateUser(selected.Id);
        StatusMessage = $"Deleted {selected.UserName}.";
        await LoadUsersAsync(selectId: null);
    });

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();

    private bool CanRunUserOperation() => !IsBusy;

    private bool HasSelectedUserAndNotBusy() => !IsBusy && SelectedUser is not null;

    private bool CanDeleteSelectedUser() => !IsBusy && CanDelete;

    private Task ReloadAsync() => RunAsync(async () => await LoadUsersAsync(SelectedUser?.Id));

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        IsBusy = true;

        try
        {
            await action();
        }
        catch (InventoryRuleException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (AuthenticationFailedException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (Exception)
        {
            ErrorMessage = "The operation could not be completed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadUsersAsync(Guid? selectId)
    {
        IReadOnlyList<AppUserSummary> users = await _users.ListAsync();

        Users.Clear();

        foreach (AppUserSummary user in users)
        {
            Users.Add(AppUserRowViewModel.FromSummary(user));
        }

        HasUsers = Users.Count > 0;

        SelectedUser = selectId is Guid id
            ? Users.FirstOrDefault(user => user.Id == id)
            : Users.FirstOrDefault();

        if (!HasUsers)
        {
            StatusMessage = "No users yet. Add one before enabling the web server.";
        }

        NotifyCommandStates();
    }

    private void NotifyCommandStates()
    {
        AddUserCommand.NotifyCanExecuteChanged();
        RenameUserCommand.NotifyCanExecuteChanged();
        ResetPasswordCommand.NotifyCanExecuteChanged();
        DeleteUserCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanDelete));
    }
}
