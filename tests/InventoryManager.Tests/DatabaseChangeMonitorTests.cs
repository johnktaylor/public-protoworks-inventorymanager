using InventoryManager.Core.Domain;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The real file-system watcher over ordinary temporary files. These tests use
/// generous timeouts for the positive case and never inspect a real database.
/// View-model tests use the fake monitor instead.
/// </summary>
[Collection("Real file tests")]
public sealed class DatabaseChangeMonitorTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "inventorymanager-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExternalWrite_RaisesAChangeAfterTheDebounce()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Changed += (_, _) => raised.TrySetResult();

        monitor.Start(databasePath);
        await File.AppendAllTextAsync(databasePath, "external");

        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(raised.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task LocalWrite_IsIgnored_ButALaterExternalWriteIsReported()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int changes = 0;
        monitor.Changed += (_, _) =>
        {
            Interlocked.Increment(ref changes);
            raised.TrySetResult();
        };

        monitor.Start(databasePath);

        // The event for this write is expected to be debounced and then matched
        // against the stamp captured after the write.
        monitor.BeginLocalWrite();
        await File.AppendAllTextAsync(databasePath, "local");
        monitor.EndLocalWrite();

        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.Equal(0, changes);

        await File.AppendAllTextAsync(databasePath, "external");
        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(changes > 0);
    }

    [Fact]
    public async Task BeginAndEndWithoutAWrite_DoesNotSuppressALaterExternalWrite()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Changed += (_, _) => raised.TrySetResult();

        monitor.Start(databasePath);

        // A cancelled editor brackets nothing: the files never changed, so the
        // monitor must not record a suppression stamp.
        monitor.BeginLocalWrite();
        monitor.EndLocalWrite();

        await File.AppendAllTextAsync(databasePath, "external");
        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(raised.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Stop_BeforeTheDebounceElapses_DoesNotRaiseAChange()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        int changes = 0;
        monitor.Changed += (_, _) => Interlocked.Increment(ref changes);

        monitor.Start(databasePath);
        await File.AppendAllTextAsync(databasePath, "external");
        monitor.Stop();

        await Task.Delay(TimeSpan.FromSeconds(1.5));

        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task StartAfterStop_WatchesTheFileAgain()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Changed += (_, _) => raised.TrySetResult();

        monitor.Start(databasePath);
        monitor.Stop();
        monitor.Start(databasePath);

        await File.AppendAllTextAsync(databasePath, "external");

        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(raised.Task.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task AStaleTimerFromAPreviousStart_DoesNotRaiseAChange()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        int changes = 0;
        monitor.Changed += (_, _) => Interlocked.Increment(ref changes);

        monitor.Start(databasePath);
        await File.AppendAllTextAsync(databasePath, "first");

        // Replacing the watcher must invalidate the timer that the first start
        // armed, even if its callback is already queued.
        monitor.Start(databasePath);

        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task AnExternalWriteInsideTheDebounceWindow_IsReportedExactlyOnce()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int changes = 0;
        monitor.Changed += (_, _) =>
        {
            Interlocked.Increment(ref changes);
            raised.TrySetResult();
        };

        monitor.Start(databasePath);

        monitor.BeginLocalWrite();
        await File.AppendAllTextAsync(databasePath, "local");
        monitor.EndLocalWrite();

        // The external write lands before the debounce timer fires. The stamp no
        // longer matches the one captured after our write, so it must be reported
        // once rather than swallowed by a fixed suppression window.
        await File.AppendAllTextAsync(databasePath, "external");

        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task ALaterCheckpointAfterTheDebounce_IsReportedExactlyOnce()
    {
        string databasePath = await CreateDatabaseFileAsync();
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int changes = 0;
        monitor.Changed += (_, _) =>
        {
            Interlocked.Increment(ref changes);
            raised.TrySetResult();
        };

        monitor.Start(databasePath);

        monitor.BeginLocalWrite();
        await File.AppendAllTextAsync(databasePath, "local");
        monitor.EndLocalWrite();

        await Task.Delay(TimeSpan.FromSeconds(1.2));
        Assert.Equal(0, changes);

        // A checkpoint can land long after the debounce. Its stamp differs from
        // the expectation, so it is reported once and then adopted, never repeated.
        await File.AppendAllTextAsync(databasePath, "checkpoint");

        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task TwoStartCalls_OnlyReportWritesToTheNewestDatabase()
    {
        string firstPath = Path.Combine(_directory, "first.db");
        string secondPath = Path.Combine(_directory, "second.db");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(firstPath, "initial");
        await File.WriteAllTextAsync(secondPath, "initial");

        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int changes = 0;
        monitor.Changed += (_, _) =>
        {
            Interlocked.Increment(ref changes);
            raised.TrySetResult();
        };

        monitor.Start(firstPath);
        monitor.Start(secondPath);

        await File.AppendAllTextAsync(firstPath, "old");
        await Task.Delay(TimeSpan.FromSeconds(1.2));
        Assert.Equal(0, changes);

        await File.AppendAllTextAsync(secondPath, "new");
        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(changes > 0);
    }

    public void Dispose()
    {
        TryDeleteDirectory();
    }

    private async Task<string> CreateDatabaseFileAsync()
    {
        Directory.CreateDirectory(_directory);
        string databasePath = Path.Combine(_directory, "inventory.db");
        await File.WriteAllTextAsync(databasePath, "initial");
        return databasePath;
    }

    private void TryDeleteDirectory()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp directory is not a test failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: the files are only test data.
        }
    }
}

/// <summary>
/// The watcher over a real SQLite database. The write-ahead log means the main
/// file does not change on every write, so these tests cover the WAL path and a
/// pool-clear checkpoint as well.
/// </summary>
[Collection("Real file tests")]
public sealed class SqliteDatabaseChangeMonitorTests : DatabaseTest
{
    [Fact]
    public async Task LocalDatabaseWrite_IsSuppressed_AndALaterExternalWriteIsReported()
    {
        using FileSystemDatabaseChangeMonitor monitor = new(new SynchronousUserInterfaceDispatcher());
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int changes = 0;
        monitor.Changed += (_, _) =>
        {
            Interlocked.Increment(ref changes);
            raised.TrySetResult();
        };

        monitor.Start(Db.DatabasePath);

        monitor.BeginLocalWrite();

        try
        {
            await Db.AddItemAsync("Beans", ReservedContainers.MainId);
        }
        finally
        {
            monitor.EndLocalWrite();
        }

        // Wait long enough for the debounce timer and the WAL checkpoint to
        // settle. A completion source with a timeout proves the negative without
        // racing the timer on a loaded machine.
        Task completed = await Task.WhenAny(raised.Task, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.NotSame(raised.Task, completed);
        Assert.Equal(0, changes);

        // Closing the pooled connections checkpoints the WAL, which is one of the
        // file changes a quit or another process can cause.
        SqliteTestPools.ClearPool(Db.DatabasePath);

        await Db.AddItemAsync("Rice", ReservedContainers.MainId);

        await raised.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(changes > 0);
    }
}
