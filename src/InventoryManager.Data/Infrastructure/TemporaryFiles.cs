using System.Text.RegularExpressions;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Removes transfer files left behind by a crash: export temporary files beside
/// known database directories and private external-import copies under the
/// system temp folder. Cleanup is best effort and never throws into startup.
/// </summary>
public static partial class TemporaryFiles
{
    // Matches exactly what the exporter writes: "<destination>.tmp-<32 hex>".
    // Anything else in the directory belongs to the user.
    [GeneratedRegex(@"\.tmp-[0-9a-f]{32}\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ExportTempPattern();

    [GeneratedRegex(@"\.bak-\d{17}(?:-\d+)?\.partial(?:-[0-9a-fA-F]{32})?\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BackupPartialPattern();

    public static void CleanStaleTransferFiles(
        IEnumerable<string> databasePaths,
        TimeProvider timeProvider) =>
        CleanStaleTransferFiles(databasePaths, timeProvider, ImportStaging.GetRoot());

    internal static void CleanStaleTransferFiles(
        IEnumerable<string> databasePaths,
        TimeProvider timeProvider,
        string importRoot)
    {
        // Group the exact exporter prefixes by directory. A temp file is only
        // removed when it is one of the names this application writes for a known
        // database, so an unrelated user file that happens to look like a temp
        // file survives.
        Dictionary<string, HashSet<string>> prefixesByDirectory =
            new(PathComparison.Comparer);

        foreach (string databasePath in databasePaths)
        {
            string? directory = Path.GetDirectoryName(databasePath);

            if (string.IsNullOrEmpty(directory) || !IsLocalPath(directory))
            {
                continue;
            }

            if (!prefixesByDirectory.TryGetValue(directory, out HashSet<string>? prefixes))
            {
                prefixes = new HashSet<string>(PathComparison.Comparer);
                prefixesByDirectory.Add(directory, prefixes);
            }

            // Backups: "<database>.bak-<stamp>.partial".
            prefixes.Add(Path.GetFileName(databasePath) + ".bak-");

            // Exports from this database's directory: "<base>.jsonl.tmp-<hex>".
            prefixes.Add(Path.GetFileNameWithoutExtension(databasePath) + ".jsonl.tmp-");
        }

        DateTime cutoffUtc = timeProvider.GetUtcNow().AddHours(-1).UtcDateTime;

        foreach (KeyValuePair<string, HashSet<string>> entry in prefixesByDirectory)
        {
            TryCleanTransferTemps(entry.Key, entry.Value, cutoffUtc);
        }

        if (IsLocalPath(importRoot))
        {
            TryCleanImportRoot(importRoot, cutoffUtc);
        }
    }

    /// <summary>
    /// A UNC path names a share on another machine; deleting through one could
    /// remove another user's data, so cleanup only runs on local paths.
    /// </summary>
    private static bool IsLocalPath(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            return new Uri(path).IsFile && !new Uri(path).IsUnc;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    private static void TryCleanTransferTemps(
        string directory,
        HashSet<string> exactPrefixes,
        DateTime cutoffUtc)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (string file in Directory.EnumerateFiles(directory))
            {
                string fileName = Path.GetFileName(file);

                if (!ExportTempPattern().IsMatch(fileName) &&
                    !BackupPartialPattern().IsMatch(fileName))
                {
                    continue;
                }

                // Only the exact exporter names for a known database are ours.
                if (!exactPrefixes.Any(prefix =>
                        fileName.StartsWith(prefix, PathComparison.Comparison)))
                {
                    continue;
                }

                // An in-progress transfer from another instance is recent; only
                // remove files older than the cutoff.
                if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                {
                    TryDeleteFile(file);
                }
            }
        }
        catch (Exception)
        {
            // A directory that vanished or is in use is not ours to fail over.
        }
    }

    private static void TryCleanImportRoot(string importRoot, DateTime cutoffUtc)
    {
        try
        {
            // Refuse a pre-planted link/junction or a root owned by someone else.
            if (!ImportStaging.TryValidateRoot(importRoot) ||
                !Directory.Exists(importRoot))
            {
                return;
            }

            foreach (string directory in Directory.EnumerateDirectories(importRoot))
            {
                string name = Path.GetFileName(directory);

                // Only the GUID directories created by this app are candidates.
                if (!ImportStaging.IsValidChildName(name) ||
                    !ImportStaging.IsSafeChildDirectory(directory))
                {
                    continue;
                }

                // Leave a recent private copy alone: it may belong to an import
                // that is still running. A crash older than an hour is stale.
                if (Directory.GetLastWriteTimeUtc(directory) < cutoffUtc)
                {
                    TryDeleteDirectory(directory);
                }
            }
        }
        catch (Exception)
        {
            // Best effort; the app must still start.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A file in use is not ours to remove; startup continues.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            // Re-validate immediately before deleting: the earlier check and this
            // call are not atomic, and a child swapped for a link must not be
            // followed.
            if (!ImportStaging.IsValidChildName(Path.GetFileName(path)) ||
                !ImportStaging.IsSafeChildDirectory(path) ||
                !ImportStaging.TryValidateRoot(Path.GetDirectoryName(path) ?? string.Empty))
            {
                return;
            }

            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // Same.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }
}
