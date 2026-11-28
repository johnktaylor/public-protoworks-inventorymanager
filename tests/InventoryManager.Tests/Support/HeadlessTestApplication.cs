using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

[assembly: AvaloniaTestApplication(typeof(InventoryManager.Tests.Support.HeadlessTestAppBuilder))]

namespace InventoryManager.Tests.Support;

/// <summary>
/// A minimal Avalonia application for headless UI tests. It loads the Fluent
/// theme the production views rely on, but deliberately does not run the real
/// <c>App</c> composition root or open a database on startup.
/// </summary>
public sealed class HeadlessTestApplication : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Default;
        Styles.Add(new FluentTheme());

        Uri iconsUri = new("avares://InventoryManager/Assets/Icons.axaml");
        Resources.MergedDictionaries.Add(
            new ResourceInclude(iconsUri) { Source = iconsUri });
    }
}

public static class HeadlessTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessTestApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
