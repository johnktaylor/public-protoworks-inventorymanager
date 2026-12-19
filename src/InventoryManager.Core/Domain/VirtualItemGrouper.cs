using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using InventoryManager.Core.Models;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Input item record for <see cref="VirtualItemGrouper"/>.
/// </summary>
public sealed record VirtualGroupingItemInput(
    NodeSummary Summary,
    DateTimeOffset CreatedAt,
    IReadOnlyList<FieldValueView> FieldValues);

/// <summary>
/// Partitioned ordinary-item output for one container.
/// </summary>
public sealed record VirtualGroupingResult(
    IReadOnlyList<NodeSummary> UngroupedItems,
    IReadOnlyList<VirtualItemGroup> VirtualGroups);

/// <summary>
/// Pure domain engine that partitions ordinary items within a single container
/// into virtual groups when two or more items share an identical title, item
/// type, minimum quantity, expiry date, maintenance date, and custom field values.
/// </summary>
public static class VirtualItemGrouper
{
    private const long NegativeZeroBits = unchecked((long)0x8000_0000_0000_0000);

    public static bool IsValidGroupKey(string? groupKey)
    {
        if (groupKey is null || groupKey.Length != 64)
        {
            return false;
        }

        foreach (char ch in groupKey)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsEffectiveEnabled(
        bool globalEnabled,
        VirtualGroupingMode containerMode) =>
        containerMode switch
        {
            VirtualGroupingMode.Enabled => true,
            VirtualGroupingMode.Disabled => false,
            _ => globalEnabled,
        };

    public static string ComputeGroupKey(
        Guid containerId,
        string name,
        Guid itemTypeId,
        DateOnly? expiryDate,
        DateOnly? maintenanceDate,
        double minimumQuantity,
        IReadOnlyList<FieldValueView> fieldValues)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(fieldValues);

        using MemoryStream stream = new();
        WriteGuid(stream, containerId);
        WriteLengthPrefixedUtf8(stream, name);
        WriteGuid(stream, itemTypeId);
        WriteNullableDate(stream, expiryDate);
        WriteNullableDate(stream, maintenanceDate);
        WriteInt64(stream, NormalizeDoubleBits(minimumQuantity));

        List<FieldValueView> sortedFields = [.. fieldValues];
        sortedFields.Sort(static (left, right) =>
            left.FieldDefinitionId.CompareTo(right.FieldDefinitionId));

        WriteInt32(stream, sortedFields.Count);

        foreach (FieldValueView field in sortedFields)
        {
            WriteGuid(stream, field.FieldDefinitionId);

            if (field.NumberValue is double numberValue)
            {
                stream.WriteByte(1);
                WriteInt64(stream, NormalizeDoubleBits(numberValue));
            }
            else
            {
                stream.WriteByte(0);
            }

            if (field.TextValue is not null)
            {
                stream.WriteByte(1);
                WriteLengthPrefixedUtf8(stream, field.TextValue);
            }
            else
            {
                stream.WriteByte(0);
            }
        }

        byte[] hash = SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length));
        return Convert.ToHexStringLower(hash);
    }

    public static VirtualGroupingResult Group(
        Guid containerId,
        IReadOnlyList<VirtualGroupingItemInput> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        List<NodeSummary> ungrouped = [];
        Dictionary<string, List<(VirtualGroupingItemInput Entry, ItemKind Kind)>> buckets = new(StringComparer.Ordinal);

        foreach (VirtualGroupingItemInput item in items)
        {
            if (item.Summary.Kind != NodeKind.Item ||
                item.Summary.ItemKind is not ItemKind itemKind ||
                ItemKindRules.IsContent(itemKind))
            {
                ungrouped.Add(item.Summary);
                continue;
            }

            string key = ComputeGroupKey(
                containerId,
                item.Summary.Name,
                item.Summary.TypeId,
                item.Summary.ExpiryDate,
                item.Summary.MaintenanceDate,
                item.Summary.MinimumQuantity ?? 0.0,
                item.FieldValues);

            if (!buckets.TryGetValue(key, out List<(VirtualGroupingItemInput Entry, ItemKind Kind)>? bucket))
            {
                bucket = [];
                buckets[key] = bucket;
            }

            bucket.Add((item, itemKind));
        }

        List<VirtualItemGroup> groups = [];

        foreach ((string key, List<(VirtualGroupingItemInput Entry, ItemKind Kind)> bucket) in buckets)
        {
            if (bucket.Count < 2)
            {
                ungrouped.Add(bucket[0].Entry.Summary);
                continue;
            }

            bucket.Sort(static (left, right) =>
            {
                int createdComparison = left.Entry.CreatedAt.CompareTo(right.Entry.CreatedAt);
                return createdComparison != 0
                    ? createdComparison
                    : left.Entry.Summary.Id.CompareTo(right.Entry.Summary.Id);
            });

            (VirtualGroupingItemInput representative, ItemKind representativeKind) = bucket[0];
            List<NodeSummary> members = new(bucket.Count);
            double totalQuantity = 0;

            foreach ((VirtualGroupingItemInput entry, _) in bucket)
            {
                members.Add(entry.Summary);
                totalQuantity += entry.Summary.Quantity ?? 0;
            }

            groups.Add(new VirtualItemGroup(
                key,
                containerId,
                representative.Summary.Name,
                representative.Summary.TypeId,
                representative.Summary.TypeName,
                representative.Summary.TypeIconKey,
                representativeKind,
                totalQuantity,
                representative.Summary.MinimumQuantity ?? 0.0,
                representative.Summary.ExpiryDate,
                representative.Summary.MaintenanceDate,
                representative.FieldValues,
                members));
        }

        ungrouped.Sort(static (left, right) =>
        {
            int nameComparison = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            if (nameComparison != 0)
            {
                return nameComparison;
            }

            int typeComparison = StringComparer.OrdinalIgnoreCase.Compare(left.TypeName, right.TypeName);
            return typeComparison != 0
                ? typeComparison
                : left.Id.CompareTo(right.Id);
        });

        groups.Sort(static (left, right) =>
        {
            int nameComparison = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            if (nameComparison != 0)
            {
                return nameComparison;
            }

            int typeComparison = StringComparer.OrdinalIgnoreCase.Compare(left.TypeName, right.TypeName);
            return typeComparison != 0
                ? typeComparison
                : StringComparer.Ordinal.Compare(left.GroupKey, right.GroupKey);
        });

        return new VirtualGroupingResult(ungrouped, groups);
    }

    private static long NormalizeDoubleBits(double value)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        return bits == NegativeZeroBits ? 0L : bits;
    }

    private static void WriteGuid(MemoryStream stream, Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        value.TryWriteBytes(buffer);
        stream.Write(buffer);
    }

    private static void WriteNullableDate(MemoryStream stream, DateOnly? date)
    {
        if (date is DateOnly value)
        {
            stream.WriteByte(1);
            WriteInt32(stream, value.DayNumber);
        }
        else
        {
            stream.WriteByte(0);
        }
    }

    private static void WriteInt32(MemoryStream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteInt64(MemoryStream stream, long value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    private static void WriteLengthPrefixedUtf8(MemoryStream stream, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        WriteInt32(stream, bytes.Length);
        stream.Write(bytes);
    }
}
