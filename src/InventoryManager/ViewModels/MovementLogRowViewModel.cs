using System.Globalization;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// One rendered movement-log row. Every value is formatted here, so the window
/// only lays out text. The time is shown in local time with its UTC offset, so a
/// wall-clock minute repeated during a daylight-saving fold stays unambiguous;
/// the hash is shortened on screen and the full value stays available for the
/// tooltip.
/// </summary>
public sealed record MovementLogRowViewModel(
    string SequenceText,
    string WhenText,
    string KindText,
    string NodeName,
    string NodeId,
    string FromContainerName,
    string FromContainerId,
    string ToContainerName,
    string ToContainerId,
    string ShortHash,
    string FullHash,
    bool IsAlternate)
{
    private const int ShortHashLength = 12;

    public static MovementLogRowViewModel From(MovementLogEntryView entry, bool isAlternate)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return new MovementLogRowViewModel(
            entry.Sequence.ToString("N0", CultureInfo.InvariantCulture),
            entry.MovedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            entry.NodeKind.ToString(),
            entry.NodeName,
            entry.NodeId.ToString("D"),
            entry.FromContainerName,
            entry.FromContainerId.ToString("D"),
            entry.ToContainerName,
            entry.ToContainerId.ToString("D"),
            ShortenHash(entry.Hash),
            entry.Hash,
            isAlternate);
    }

    private static string ShortenHash(string hash) =>
        hash.Length <= ShortHashLength ? hash : $"{hash[..ShortHashLength]}…";
}
