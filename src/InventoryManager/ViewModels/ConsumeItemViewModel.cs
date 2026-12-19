using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Domain;

namespace InventoryManager.ViewModels;

/// <summary>
/// The consume prompt: how much of the selected item was used. Validation stays
/// here so the shell only ever writes a quantity the service will accept: greater
/// than zero and no more than the item currently holds. The result is the amount
/// to consume, or null when the dialog is cancelled.
/// </summary>
public sealed partial class ConsumeItemViewModel : ObservableObject
{
    private readonly double _availableQuantity;

    public ConsumeItemViewModel(string itemName, double availableQuantity)
    {
        ItemName = itemName;
        _availableQuantity = availableQuantity;
        AvailableQuantityText = FormatQuantity(availableQuantity);

        // Start at one unit, or at the whole remainder when less than one is
        // left, so the default is never an amount the item cannot satisfy.
        Quantity = NumericRules.ToEditableDecimal(Math.Min(1d, availableQuantity));
    }

    public string ItemName { get; }

    /// <summary>The item's current quantity, formatted for display.</summary>
    public string AvailableQuantityText { get; }

    /// <summary>The labelled availability line shown under the item name.</summary>
    public string AvailableText => $"Available: {AvailableQuantityText}";

    public double? Result { get; private set; }

    public event Action? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    public partial string? ValidationMessage { get; set; }

    [ObservableProperty]
    public partial decimal? Quantity { get; set; }

    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);

    [RelayCommand]
    private void Consume()
    {
        if (Quantity is not decimal quantity)
        {
            ValidationMessage = "Enter a quantity.";
            return;
        }

        if (quantity <= 0)
        {
            ValidationMessage = "Quantity must be greater than zero.";
            return;
        }

        if ((double)quantity > _availableQuantity)
        {
            ValidationMessage = $"You can consume at most {AvailableQuantityText}.";
            return;
        }

        ValidationMessage = null;
        Result = (double)quantity;
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void Cancel()
    {
        Result = null;
        CloseRequested?.Invoke();
    }

    private static string FormatQuantity(double value) =>
        value.ToString("0.#########", CultureInfo.CurrentCulture);
}
