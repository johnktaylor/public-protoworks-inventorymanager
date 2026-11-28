using System.Globalization;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>A formatted configurable field value for the details pane.</summary>
public sealed record FieldValueDisplayViewModel(string Name, string Value, bool IsRequired)
{
    public static FieldValueDisplayViewModel From(FieldValueView value)
    {
        string display = value.FieldType == FieldType.Number
            ? value.NumberValue?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty
            : value.TextValue ?? string.Empty;

        return new FieldValueDisplayViewModel(value.Name, display, value.IsRequired);
    }
}
