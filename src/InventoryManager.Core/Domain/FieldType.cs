namespace InventoryManager.Core.Domain;

/// <summary>
/// The value shape of a configurable field. String and Text share text storage;
/// they differ only in presentation and length expectations.
/// </summary>
public enum FieldType
{
    Number,
    String,
    Text,
}
