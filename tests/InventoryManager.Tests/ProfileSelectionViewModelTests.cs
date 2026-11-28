using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Profile selection dialog state: initialization, default fallback, choosing a
/// profile, and cancellation. No Avalonia control is instantiated.
/// </summary>
public sealed class ProfileSelectionViewModelTests
{
    [Fact]
    public void InitializesWithRequestedProfileSelected_OrFallsBackToDefault()
    {
        IReadOnlyList<InventoryProfileSummary> profiles = InventoryProfileCatalog.BuiltIn.Profiles;

        ProfileSelectionViewModel explicitDialog = new(profiles, initialProfileKey: "electronics-workshop");
        Assert.Equal("electronics-workshop", explicitDialog.SelectedProfile?.Key);
        Assert.True(explicitDialog.CanConfirm);
        Assert.Null(explicitDialog.Result);

        ProfileSelectionViewModel defaultDialog = new(profiles, initialProfileKey: null);
        Assert.Equal(BuiltInTypes.DefaultProfileKey, defaultDialog.SelectedProfile?.Key);

        ProfileSelectionViewModel unknownDialog = new(profiles, initialProfileKey: "nonexistent-profile");
        Assert.Equal(BuiltInTypes.DefaultProfileKey, unknownDialog.SelectedProfile?.Key);
    }

    [Fact]
    public void Confirm_SetsChosenProfileKeyAndRequestsClose()
    {
        IReadOnlyList<InventoryProfileSummary> profiles = InventoryProfileCatalog.BuiltIn.Profiles;
        ProfileSelectionViewModel dialog = new(profiles, initialProfileKey: BuiltInTypes.DefaultProfileKey);
        bool closed = false;
        dialog.CloseRequested += () => closed = true;

        dialog.SelectedProfile = profiles.Single(profile => profile.Key == "woodworking-carpentry");
        dialog.ConfirmCommand.Execute(null);

        Assert.Equal("woodworking-carpentry", dialog.Result);
        Assert.True(closed);
    }

    [Fact]
    public void Cancel_ClearsResultAndRequestsClose()
    {
        IReadOnlyList<InventoryProfileSummary> profiles = InventoryProfileCatalog.BuiltIn.Profiles;
        ProfileSelectionViewModel dialog = new(profiles, initialProfileKey: "plumbers-storeroom");
        bool closed = false;
        dialog.CloseRequested += () => closed = true;

        dialog.CancelCommand.Execute(null);

        Assert.Null(dialog.Result);
        Assert.True(closed);
    }

    [Fact]
    public void ConfirmCommand_CannotExecuteWhenNoProfileIsSelected()
    {
        IReadOnlyList<InventoryProfileSummary> profiles = InventoryProfileCatalog.BuiltIn.Profiles;
        ProfileSelectionViewModel dialog = new(profiles, initialProfileKey: BuiltInTypes.DefaultProfileKey);

        dialog.SelectedProfile = null;

        Assert.False(dialog.CanConfirm);
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
    }
}
