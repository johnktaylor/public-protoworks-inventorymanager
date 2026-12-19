using InventoryManager.Services;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The About dialog view model: the injected identity and version, and close
/// handling. No database and no view.
/// </summary>
public sealed class AboutViewModelTests
{
    private static readonly ApplicationInfo Identity =
        new("Inventory Manager", "1.2.3", "Protoworks");

    [Fact]
    public void Constructor_StoresTheInjectedVersion_AndUsesTheApplicationIdentity()
    {
        AboutViewModel about = new(Identity);

        Assert.Equal("Inventory Manager", about.ApplicationName);
        Assert.Equal("Protoworks", about.Publisher);
        Assert.Equal("1.2.3", about.AppVersion);
        Assert.Equal("© 2026 Protoworks. Licensed under the Apache License, Version 2.0.", about.Copyright);
        Assert.NotNull(about.Description);
        Assert.NotEmpty(about.Description);
    }

    [Fact]
    public void CloseCommand_RaisesCloseRequested()
    {
        AboutViewModel about = new(Identity);
        bool closeRequested = false;
        about.CloseRequested += () => closeRequested = true;

        about.CloseCommand.Execute(null);

        Assert.True(closeRequested);
    }

    [Fact]
    public void CloseCommand_WithoutASubscriber_DoesNotThrow()
    {
        AboutViewModel about = new(Identity);

        Exception? exception = Record.Exception(() => about.CloseCommand.Execute(null));

        Assert.Null(exception);
    }
}

/// <summary>
/// The shell's About command: available without a database, using the injected
/// app version, without the busy/status handling of the other commands.
/// </summary>
public sealed class MainWindowViewModelShowAboutTests : ViewModelTest
{
    [Fact]
    public async Task ShowAboutCommand_WithoutADatabase_ShowsTheInjectedApplicationAndVersion()
    {
        Assert.False(App.ViewModel.HasDatabase);

        await App.ViewModel.ShowAboutCommand.ExecuteAsync(null);

        AboutViewModel about = Assert.Single(App.Dialogs.Abouts);
        Assert.Equal("9.8.7-test", about.AppVersion);
        Assert.Equal("Inventory Manager", about.ApplicationName);
        Assert.Equal("Protoworks", about.Publisher);
    }

    [Fact]
    public async Task ShowAboutCommand_DoesNotEnterTheBusyState_OrOverwriteStatus()
    {
        string statusBefore = App.ViewModel.StatusMessage;

        await App.ViewModel.ShowAboutCommand.ExecuteAsync(null);

        Assert.False(App.ViewModel.IsBusy);
        Assert.Equal(statusBefore, App.ViewModel.StatusMessage);
        Assert.Null(App.ViewModel.ErrorMessage);
        Assert.Single(App.Dialogs.Abouts);
    }

    [Fact]
    public async Task ShowAboutCommand_WhileBusy_DoesNotOpenAnotherDialog()
    {
        await App.ViewModel.ShowAboutCommand.ExecuteAsync(null);
        Assert.Single(App.Dialogs.Abouts);

        // Simulate another command holding the shell busy (RunAsync sets this
        // for the duration of a write). The About command must yield.
        App.ViewModel.IsBusy = true;
        await App.ViewModel.ShowAboutCommand.ExecuteAsync(null);

        Assert.Single(App.Dialogs.Abouts);

        App.ViewModel.IsBusy = false;
        await App.ViewModel.ShowAboutCommand.ExecuteAsync(null);

        Assert.Equal(2, App.Dialogs.Abouts.Count);
    }
}
