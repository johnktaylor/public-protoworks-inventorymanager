using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Services;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Window-level coverage for the About dialog: the injected identity resolves
/// through the real XAML bindings, and the production close contract really
/// hides the window.
/// </summary>
[Collection("Headless UI tests")]
public sealed class AboutWindowHeadlessTests
{
    // Deliberately not the product name the old hard-coded title used, so an
    // assertion that passes proves the title really binds to the view model.
    private const string TestApplicationName = "Inventory Manager Test";

    private const string ExpectedCopyright = "© 2026 Protoworks. Licensed under the Apache License, Version 2.0.";

    [AvaloniaFact]
    public void CloseCommand_ClosesTheWindow_AndTheWindowShowsTheInjectedIdentity()
    {
        AboutViewModel viewModel = new(
            new ApplicationInfo(TestApplicationName, "9.8.7-test", "Protoworks"));
        AboutWindow window = new() { DataContext = viewModel };

        // The same contract DialogService installs: the view model asks, the
        // window closes itself.
        viewModel.CloseRequested += () =>
        {
            if (window.IsVisible)
            {
                window.Close(null);
            }
        };

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal($"About {viewModel.ApplicationName}", window.Title);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsVisible && text.Text == TestApplicationName);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == ExpectedCopyright);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "Version 9.8.7-test");

            viewModel.CloseCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(window.IsVisible);
        }
        finally
        {
            // A failed assertion must not leave a visible window behind in the
            // shared headless collection.
            if (window.IsVisible)
            {
                window.Close(null);
            }
        }
    }

    [AvaloniaFact]
    public void ApplicationIcon_IsVisibleSizedAndAboveTheApplicationName()
    {
        AboutViewModel viewModel = new(
            new ApplicationInfo(TestApplicationName, "9.8.7-test", "Protoworks"));
        AboutWindow window = new() { DataContext = viewModel };

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Image? icon = window.FindControl<Image>("ApplicationIcon");
            Assert.NotNull(icon);
            Assert.True(icon.IsVisible);
            Assert.NotNull(icon.Source);
            Assert.Equal(88d, icon.Width);
            Assert.Equal(88d, icon.Height);
            Assert.Equal(
                "Inventory Manager application icon",
                AutomationProperties.GetName(icon));

            TextBlock applicationName = window.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(text => text.Text == TestApplicationName);

            // The publisher lockup is the Border around the publisher wordmark;
            // it is the only Border ancestor of the publisher TextBlock.
            TextBlock publisher = window.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(text => text.Text == "Protoworks");
            Border publisherLockup = publisher.GetVisualAncestors()
                .OfType<Border>()
                .First();

            const double placementTolerance = 0.5;

            Point iconTop = icon.TranslatePoint(default, window)
                ?? throw new InvalidOperationException(
                    "The application icon is not in the About window.");
            Point iconBottom = icon.TranslatePoint(new Point(0, icon.Bounds.Height), window)
                ?? throw new InvalidOperationException(
                    "The application icon is not in the About window.");
            Point nameTop = applicationName.TranslatePoint(default, window)
                ?? throw new InvalidOperationException(
                    "The application name is not in the About window.");
            Point lockupBottom = publisherLockup.TranslatePoint(
                    new Point(0, publisherLockup.Bounds.Height),
                    window)
                ?? throw new InvalidOperationException(
                    "The publisher lockup is not in the About window.");

            Assert.True(
                iconTop.Y >= lockupBottom.Y - placementTolerance,
                $"The application icon's top ({iconTop.Y:0.##}) must be at or below " +
                $"the publisher lockup's bottom ({lockupBottom.Y:0.##}).");
            Assert.True(
                iconTop.Y < nameTop.Y,
                "The application icon must be above the application name.");
            Assert.True(
                iconBottom.Y <= nameTop.Y + placementTolerance,
                $"The application icon's bottom ({iconBottom.Y:0.##}) must be at or above " +
                $"the application name's top ({nameTop.Y:0.##}).");
        }
        finally
        {
            // A failed assertion must not leave a visible window behind in the
            // shared headless collection.
            if (window.IsVisible)
            {
                window.Close(null);
            }
        }
    }
}
