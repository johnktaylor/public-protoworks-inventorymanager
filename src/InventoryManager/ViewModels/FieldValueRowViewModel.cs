using CommunityToolkit.Mvvm.ComponentModel;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// One dynamic field in an add/edit form. Number fields expose a decimal value
/// for the numeric input; String and Text fields share the text value.
/// </summary>
public sealed partial class FieldValueRowViewModel : ObservableObject
{
    public FieldValueRowViewModel(FieldDefinitionDetails definition)
    {
        FieldDefinitionId = definition.Id;
        Name = definition.Name;
        Type = definition.FieldType;
        IsRequired = definition.IsRequired;
        HelpText = definition.HelpText;
    }

    public Guid FieldDefinitionId { get; }

    public string Name { get; }

    public FieldType Type { get; }

    public bool IsRequired { get; }

    public string? HelpText { get; }

    public bool IsNumber => Type == FieldType.Number;

    public bool IsString => Type == FieldType.String;

    public bool IsMultiline => Type == FieldType.Text;

    public bool HasHelpText => !string.IsNullOrWhiteSpace(HelpText);

    public int MaxTextLength => IsString
        ? FieldValueRules.MaxStringValueLength
        : FieldValueRules.MaxTextValueLength;

    [ObservableProperty]
    private decimal? _numberValue;

    [ObservableProperty]
    private string? _textValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    private string? _validationError;

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);

    public bool HasValue => IsNumber
        ? NumberValue is not null
        : !string.IsNullOrWhiteSpace(TextValue);

    public bool HasUnrepresentableValue { get; private set; }

    public void ApplyValue(decimal? numberValue, string? textValue)
    {
        NumberValue = numberValue;
        TextValue = textValue;
    }

    public void ApplyValue(FieldValueView value)
    {
        NumberValue = NumericRules.ToEditableDecimal(value.NumberValue);
        TextValue = value.TextValue;

        if (value.NumberValue is not null && NumberValue is null)
        {
            MarkUnrepresentableValue();
        }
    }

    public void MarkUnrepresentableValue()
    {
        HasUnrepresentableValue = true;
        ValidationError = "The stored value is outside the editable range; enter a new value.";
    }

    partial void OnNumberValueChanged(decimal? value)
    {
        if (value is not null && HasUnrepresentableValue)
        {
            HasUnrepresentableValue = false;
            ValidationError = null;
        }
    }

    public bool Validate()
    {
        ValidationError = null;

        if (HasUnrepresentableValue)
        {
            ValidationError = "The stored value is outside the editable range; enter a new value.";
            return false;
        }

        if (IsRequired && !HasValue)
        {
            ValidationError = $"{Name} is required.";
            return false;
        }

        return true;
    }

    public FieldValueInput ToInput() => new(
        FieldDefinitionId,
        IsNumber && NumberValue is decimal number ? (double)number : null,
        IsNumber ? null : TextValue);
}
