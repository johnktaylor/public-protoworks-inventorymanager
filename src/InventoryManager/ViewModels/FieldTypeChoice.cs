using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>Display choice for a configurable field's value type.</summary>
public sealed record FieldTypeChoice(FieldType Value, string Name)
{
    public static IReadOnlyList<FieldTypeChoice> All { get; } =
    [
        new(FieldType.Number, "Number"),
        new(FieldType.String, "String"),
        new(FieldType.Text, "Text"),
    ];

    public static FieldTypeChoice For(FieldType value) => All.First(choice => choice.Value == value);
}
