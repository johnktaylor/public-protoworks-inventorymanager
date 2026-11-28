namespace InventoryManager.ViewModels;

/// <summary>Read-only checklist row for the details pane.</summary>
public sealed class ChecklistItemDisplayViewModel
{
    public ChecklistItemDisplayViewModel(string text, bool isChecked)
    {
        Text = text;
        IsChecked = isChecked;
        Glyph = isChecked ? "\u2611" : "\u2610";
        TextOpacity = isChecked ? 0.55 : 1.0;
    }

    public string Text { get; }

    public bool IsChecked { get; }

    public string Glyph { get; }

    /// <summary>Done entries fade, without hard-coded colours that break dark mode.</summary>
    public double TextOpacity { get; }
}
