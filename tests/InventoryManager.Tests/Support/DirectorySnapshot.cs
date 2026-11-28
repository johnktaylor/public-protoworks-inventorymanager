using System.Security.Cryptography;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Captures the names, sizes, and hashes of every file in a directory. Used to
/// prove that importing from a database never creates sidecars or otherwise
/// touches the source directory.
/// </summary>
public static class DirectorySnapshot
{
    public static async Task<string> CaptureAsync(string directory)
    {
        List<string> entries = [];

        foreach (string path in Directory.EnumerateFiles(directory).OrderBy(path => path, StringComparer.Ordinal))
        {
            await using FileStream stream = new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096,
                useAsync: true);

            byte[] hash = await SHA256.HashDataAsync(stream);
            entries.Add($"{Path.GetFileName(path)}:{stream.Length}:{Convert.ToHexString(hash)}");
        }

        return string.Join('\n', entries);
    }
}
