using InventoryManager.Core.Errors;
using InventoryManager.Data.Infrastructure;
using Xunit;

namespace InventoryManager.Tests;

public sealed class DatabaseInitializationLockTests
{
    [Fact]
    public async Task Acquire_TimesOutWhileAnotherHolderKeepsTheLock()
    {
        string path = TempPath();

        using DatabaseInitializationLock first = await DatabaseInitializationLock.AcquireAsync(path);

        InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(() =>
            DatabaseInitializationLock.AcquireAsync(path, TimeSpan.FromMilliseconds(150)));

        Assert.Contains("Another process", exception.Message);
        Assert.DoesNotContain(path, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Acquire_WhenTheLockPathIsADirectory_IsRefusedWithAFriendlyError()
    {
        string path = TempPath();
        string lockPath = DatabaseInitializationLock.CreateLockPath(path);
        Directory.CreateDirectory(lockPath);

        try
        {
            InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(() =>
                DatabaseInitializationLock.AcquireAsync(path, TimeSpan.FromMilliseconds(250)));

            Assert.Contains("lock location is not safe", exception.Message);
            Assert.DoesNotContain(Path.GetTempPath(), exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(lockPath);
        }
    }

    [Fact]
    public async Task Acquire_WhenTheLockPathIsASymbolicLink_IsRefusedWithoutFollowingIt()
    {
        string path = TempPath();
        string lockPath = DatabaseInitializationLock.CreateLockPath(path);
        string? directory = Path.GetDirectoryName(lockPath);
        Assert.NotNull(directory);
        Directory.CreateDirectory(directory);
        string target = Path.Combine(directory, "target.lock");

        try
        {
            File.CreateSymbolicLink(lockPath, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Creating a symbolic link needs a privilege on some Windows setups.
            return;
        }

        try
        {
            InventoryFileException exception = await Assert.ThrowsAsync<InventoryFileException>(() =>
                DatabaseInitializationLock.AcquireAsync(path, TimeSpan.FromMilliseconds(250)));

            Assert.Contains("lock location is not safe", exception.Message);
        }
        finally
        {
            File.Delete(lockPath);
        }
    }

    [Fact]
    public async Task Acquire_SucceedsAfterTheHolderReleases()
    {
        string path = TempPath();

        using (await DatabaseInitializationLock.AcquireAsync(path))
        {
            // Held for the duration of the using block.
        }

        using DatabaseInitializationLock second =
            await DatabaseInitializationLock.AcquireAsync(path, TimeSpan.FromMilliseconds(500));

        Assert.NotNull(second);
    }

    [Fact]
    public async Task Acquire_ForDifferentFiles_DoesNotBlock()
    {
        string firstPath = TempPath();
        string secondPath = TempPath();

        using DatabaseInitializationLock first = await DatabaseInitializationLock.AcquireAsync(firstPath);
        using DatabaseInitializationLock second =
            await DatabaseInitializationLock.AcquireAsync(secondPath, TimeSpan.FromMilliseconds(500));

        Assert.NotNull(second);
    }

    [Fact]
    public async Task Acquire_IsCaseInsensitiveOnWindowsForTheSameFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string path = TempPath();

        using DatabaseInitializationLock first = await DatabaseInitializationLock.AcquireAsync(path);

        await Assert.ThrowsAsync<InventoryFileException>(() =>
            DatabaseInitializationLock.AcquireAsync(
                path.ToUpperInvariant(),
                TimeSpan.FromMilliseconds(150)));
    }

    private static string TempPath() =>
        Path.Combine(
            Path.GetTempPath(),
            "inventorymanager-tests",
            Guid.NewGuid().ToString("N"),
            "inventory.db");
}
