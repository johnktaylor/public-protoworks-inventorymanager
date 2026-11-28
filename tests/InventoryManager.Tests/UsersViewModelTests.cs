using System.Reflection;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The desktop user manager: loading, adding, renaming, resetting, deleting,
/// validation, the last-user guard, and session invalidation. The store is the
/// real SQLite user service; dialogs and the invalidator are recording fakes.
/// </summary>
public sealed class UsersViewModelTests : DatabaseTest
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task Load_ShowsTheStoredUsers_AndSelectsTheFirst()
    {
        await Db.AppUsers.CreateAsync("zoe", Password);
        await Db.AppUsers.CreateAsync("Alice", Password);

        UsersViewModel viewModel = await CreateViewModelAsync();

        Assert.Equal(["Alice", "zoe"], viewModel.Users.Select(row => row.UserName));
        Assert.True(viewModel.HasUsers);
        Assert.Equal("Alice", viewModel.SelectedUser?.UserName);
        Assert.Equal("Alice", viewModel.RenameUserName);
        Assert.True(viewModel.CanDelete);
    }

    [Fact]
    public async Task Load_WithNoUsers_ShowsTheEmptyState()
    {
        UsersViewModel viewModel = await CreateViewModelAsync();

        Assert.Empty(viewModel.Users);
        Assert.False(viewModel.HasUsers);
        Assert.True(viewModel.IsEmpty);
        Assert.Equal("No users yet. Add one before enabling the web server.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task Add_SavesTheUser_SelectsIt_AndClearsTheInputs()
    {
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.NewUserName = "  Alice  ";
        viewModel.NewPassword = Password;

        await viewModel.AddUserCommand.ExecuteAsync(null);

        AppUserSummary stored = Assert.Single(await Db.AppUsers.ListAsync());
        Assert.Equal("Alice", stored.UserName);
        Assert.Equal(stored.Id, viewModel.SelectedUser?.Id);
        Assert.Null(viewModel.NewUserName);
        Assert.Null(viewModel.NewPassword);
        Assert.Equal("Added Alice.", viewModel.StatusMessage);
        Assert.False(viewModel.HasError);
    }

    [Fact]
    public async Task Add_WithNoName_ShowsAValidationMessage_AndWritesNothing()
    {
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.NewUserName = "   ";
        viewModel.NewPassword = Password;

        await viewModel.AddUserCommand.ExecuteAsync(null);

        Assert.Equal("Enter a user name.", viewModel.ErrorMessage);
        Assert.Empty(await Db.AppUsers.ListAsync());
    }

    [Fact]
    public async Task Add_WithNoPassword_ShowsAValidationMessage_AndWritesNothing()
    {
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.NewUserName = "Alice";

        await viewModel.AddUserCommand.ExecuteAsync(null);

        Assert.Equal("Enter a password.", viewModel.ErrorMessage);
        Assert.Empty(await Db.AppUsers.ListAsync());
    }

    [Fact]
    public async Task Add_WithADuplicateName_ShowsTheStoreError()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.NewUserName = "alice";
        viewModel.NewPassword = Password;

        await viewModel.AddUserCommand.ExecuteAsync(null);

        Assert.Equal("A user with that name already exists.", viewModel.ErrorMessage);
        Assert.Single(await Db.AppUsers.ListAsync());
    }

    [Fact]
    public async Task Add_WithAPasswordBelowThePolicy_ShowsTheStoreError()
    {
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.NewUserName = "Alice";
        viewModel.NewPassword = "short";

        await viewModel.AddUserCommand.ExecuteAsync(null);

        Assert.Contains("at least 12", viewModel.ErrorMessage);
        Assert.Empty(await Db.AppUsers.ListAsync());
    }

    [Fact]
    public async Task Rename_ChangesTheSelectedUsersName()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.RenameUserName = "Alicia";

        await viewModel.RenameUserCommand.ExecuteAsync(null);

        Assert.Equal("Alicia", (await Db.AppUsers.ListAsync()).Single().UserName);
        Assert.Equal("Alicia", viewModel.SelectedUser?.UserName);
        Assert.Equal("Renamed Alice to Alicia.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task Rename_WithNoName_ShowsAValidationMessage()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        UsersViewModel viewModel = await CreateViewModelAsync();
        viewModel.RenameUserName = "  ";

        await viewModel.RenameUserCommand.ExecuteAsync(null);

        Assert.Equal("Enter a user name.", viewModel.ErrorMessage);
        Assert.Equal("Alice", (await Db.AppUsers.ListAsync()).Single().UserName);
    }

    [Fact]
    public async Task ResetPassword_ChangesThePassword_AndInvalidatesThatUsersSessions()
    {
        AppUserSummary user = await Db.AppUsers.CreateAsync("Alice", Password);
        FakeWebSessionInvalidator invalidator = new();
        UsersViewModel viewModel = await CreateViewModelAsync(invalidator);
        viewModel.ResetPassword = "another good password";

        await viewModel.ResetPasswordCommand.ExecuteAsync(null);

        Assert.Null(await Db.AppUsers.AuthenticateAsync("Alice", Password));
        Assert.NotNull(await Db.AppUsers.AuthenticateAsync("Alice", "another good password"));
        Assert.Equal([user.Id], invalidator.InvalidatedUsers);
        Assert.Null(viewModel.ResetPassword);
        Assert.Equal("Password reset for Alice.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task ResetPassword_WithNoPassword_ShowsAValidationMessage()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        FakeWebSessionInvalidator invalidator = new();
        UsersViewModel viewModel = await CreateViewModelAsync(invalidator);

        await viewModel.ResetPasswordCommand.ExecuteAsync(null);

        Assert.Equal("Enter a new password.", viewModel.ErrorMessage);
        Assert.Empty(invalidator.InvalidatedUsers);
    }

    [Fact]
    public async Task Delete_RequiresConfirmation_AndDoesNothingWhenDeclined()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        await Db.AppUsers.CreateAsync("Bob", Password);
        FakeConfirmationService confirmations = new();
        confirmations.Answers.Enqueue(false);
        UsersViewModel viewModel = await CreateViewModelAsync(confirmations: confirmations);
        viewModel.SelectedUser = viewModel.Users.Single(row => row.UserName == "Bob");

        await viewModel.DeleteUserCommand.ExecuteAsync(null);

        Assert.Equal(2, (await Db.AppUsers.ListAsync()).Count);
        Assert.Single(confirmations.Confirmations);
        Assert.Contains("Delete the user Bob", confirmations.Confirmations[0].Message);
    }

    [Fact]
    public async Task Delete_AfterConfirmation_RemovesTheUser_AndInvalidatesTheirSessions()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        AppUserSummary bob = await Db.AppUsers.CreateAsync("Bob", Password);
        FakeWebSessionInvalidator invalidator = new();
        UsersViewModel viewModel = await CreateViewModelAsync(invalidator);
        viewModel.SelectedUser = viewModel.Users.Single(row => row.UserName == "Bob");

        await viewModel.DeleteUserCommand.ExecuteAsync(null);

        Assert.Equal(["Alice"], (await Db.AppUsers.ListAsync()).Select(user => user.UserName));
        Assert.Equal([bob.Id], invalidator.InvalidatedUsers);
        Assert.Equal("Deleted Bob.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task Delete_WhenOnlyOneUserRemains_IsDisabled_AndTheServiceRefuses()
    {
        await Db.AppUsers.CreateAsync("Alice", Password);
        UsersViewModel viewModel = await CreateViewModelAsync();

        Assert.False(viewModel.CanDelete);
        Assert.False(viewModel.DeleteUserCommand.CanExecute(null));

        await viewModel.DeleteUserCommand.ExecuteAsync(null);

        Assert.Contains("last user", viewModel.ErrorMessage);
        Assert.Single(await Db.AppUsers.ListAsync());
    }

    [Fact]
    public async Task AnUnexpectedStoreFailure_IsShownAsAGenericMessage()
    {
        ThrowingAppUserService users = new();
        UsersViewModel viewModel = new(users, new FakeConfirmationService());
        await WaitUntilIdleAsync(viewModel);
        viewModel.NewUserName = "Alice";
        viewModel.NewPassword = Password;

        await viewModel.AddUserCommand.ExecuteAsync(null);

        Assert.Equal("The operation could not be completed.", viewModel.ErrorMessage);
    }

    [Fact]
    public async Task WhileAUserOperationIsRunning_TheCommandsAreBusy()
    {
        GatedAppUserService users = new(Db.AppUsers);
        UsersViewModel viewModel = new(users, new FakeConfirmationService());
        await users.Started.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.AddUserCommand.CanExecute(null));

        users.Release();
        await WaitUntilIdleAsync(viewModel);

        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.AddUserCommand.CanExecute(null));
    }

    [Fact]
    public void TheSummaryAndRowTypes_ExposeNoPasswordOrHash()
    {
        foreach (Type type in new[] { typeof(AppUserSummary), typeof(AppUserRowViewModel) })
        {
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.DoesNotContain("password", property.Name, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("hash", property.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private Task<UsersViewModel> CreateViewModelAsync(
        FakeWebSessionInvalidator? invalidator = null,
        FakeConfirmationService? confirmations = null) =>
        CreateAndWaitAsync(
            new UsersViewModel(
                Db.AppUsers,
                confirmations ?? new FakeConfirmationService(),
                invalidator));

    private static async Task<UsersViewModel> CreateAndWaitAsync(UsersViewModel viewModel)
    {
        await WaitUntilIdleAsync(viewModel);
        return viewModel;
    }

    private static Task WaitUntilIdleAsync(UsersViewModel viewModel) =>
        TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(viewModel.IsBusy),
            () => !viewModel.IsBusy);
}
