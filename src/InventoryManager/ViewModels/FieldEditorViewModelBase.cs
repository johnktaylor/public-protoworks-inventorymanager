using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// Shared dynamic-field behaviour for the item and container editors. Values
/// are cached by field-definition id, so switching type keeps values for fields
/// that still exist and can restore them if the user switches back. Values for
/// fields the new type does not have are reported and only discarded after
/// confirmation on save.
/// </summary>
public abstract partial class FieldEditorViewModelBase : ObservableObject
{
    protected const string OverwriteConflictNotice =
        "Your edits are still here; saving again will overwrite the newer version.";

    private readonly Dictionary<Guid, CachedFieldValue> _valueCache = [];
    private bool _initialized;

    public ObservableCollection<FieldValueRowViewModel> FieldRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiscardWarning))]
    public partial string? DiscardWarning { get; set; }

    public bool HasDiscardWarning => !string.IsNullOrWhiteSpace(DiscardWarning);

    protected void InitializeValues(IEnumerable<FieldValueView> values)
    {
        foreach (FieldValueView value in values)
        {
            decimal? editable = NumericRules.ToEditableDecimal(value.NumberValue);

            _valueCache[value.FieldDefinitionId] = new CachedFieldValue(
                value.Name,
                editable,
                value.TextValue,
                UnrepresentableNumber: value.NumberValue is not null && editable is null);
        }

        _initialized = true;
    }

    protected void RebuildFieldRows(IReadOnlyList<FieldDefinitionDetails>? definitions)
    {
        CaptureValues();
        FieldRows.Clear();

        if (definitions is not null)
        {
            foreach (FieldDefinitionDetails definition in definitions
                         .OrderBy(field => field.DisplayOrder)
                         .ThenBy(field => field.Name, StringComparer.OrdinalIgnoreCase))
            {
                FieldValueRowViewModel row = new(definition);

                if (_valueCache.TryGetValue(definition.Id, out CachedFieldValue? cached))
                {
                    row.ApplyValue(cached.Number, cached.Text);

                    if (cached.UnrepresentableNumber)
                    {
                        row.MarkUnrepresentableValue();
                    }
                }

                FieldRows.Add(row);
            }
        }

        UpdateDiscardWarning(definitions);
    }

    protected bool ValidateFieldRows()
    {
        bool valid = true;

        foreach (FieldValueRowViewModel row in FieldRows)
        {
            if (!row.Validate())
            {
                valid = false;
            }
        }

        return valid;
    }

    protected IReadOnlyList<FieldValueInput> BuildFieldInputs()
    {
        CaptureValues();
        return FieldRows.Select(row => row.ToInput()).ToList();
    }

    protected async Task<bool> ConfirmDiscardAsync(IConfirmationService confirmations)
    {
        if (!HasDiscardWarning)
        {
            return true;
        }

        try
        {
            return await confirmations.ConfirmAsync(
                "Discard field values?",
                $"{DiscardWarning} This cannot be undone.",
                "Discard values");
        }
        catch (Exception)
        {
            // A failed prompt must not close the editor or lose the user's work.
            return false;
        }
    }

    protected static async Task<string> ResolveSaveFailureAsync(
        InventoryRuleException exception,
        ITreeQueryService? tree,
        Guid? existingNodeId,
        NodeKind expectedKind,
        Action<DateTimeOffset> rebase)
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(rebase);

        if (!exception.IsConflict || tree is null || existingNodeId is not Guid nodeId)
        {
            return exception.Message;
        }

        try
        {
            NodeDetails? current = await tree.GetNodeAsync(nodeId, CancellationToken.None);

            if (current is not null && current.Kind == expectedKind)
            {
                rebase(current.UpdatedAt);
                return $"{exception.Message} {OverwriteConflictNotice}";
            }

            return expectedKind == NodeKind.Container
                ? "The container was not found."
                : "The item was not found.";
        }
        catch (InventoryRuleException reloadRule)
        {
            return reloadRule.Message;
        }
        catch (Exception)
        {
            return expectedKind == NodeKind.Container
                ? "The container could not be reloaded. Close this dialog and try again."
                : "The item could not be reloaded. Close this dialog and try again.";
        }
    }

    private void CaptureValues()
    {
        foreach (FieldValueRowViewModel row in FieldRows)
        {
            _valueCache[row.FieldDefinitionId] = new CachedFieldValue(
                row.Name,
                row.NumberValue,
                row.TextValue,
                row.HasUnrepresentableValue);
        }
    }

    private void UpdateDiscardWarning(IReadOnlyList<FieldDefinitionDetails>? definitions)
    {
        if (!_initialized)
        {
            return;
        }

        HashSet<Guid> currentIds = definitions?.Select(field => field.Id).ToHashSet() ?? [];

        List<string> droppedNames = _valueCache
            .Where(pair => HasValue(pair.Value) && !currentIds.Contains(pair.Key))
            .Select(pair => pair.Value.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        DiscardWarning = droppedNames.Count == 0
            ? null
            : $"Changing the type will discard values for: {string.Join(", ", droppedNames)}.";
    }

    private static bool HasValue(CachedFieldValue value) =>
        value.Number is not null ||
        !string.IsNullOrWhiteSpace(value.Text) ||
        value.UnrepresentableNumber;

    private sealed record CachedFieldValue(
        string Name,
        decimal? Number,
        string? Text,
        bool UnrepresentableNumber);
}
