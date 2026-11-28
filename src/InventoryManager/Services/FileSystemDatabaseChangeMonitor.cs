using System.Globalization;

namespace InventoryManager.Services;

/// <summary>
/// Watches a SQLite database file and its write-ahead log with a debounce. SQLite
/// writes to the WAL while the database is open, so the main file alone is not
/// enough. Every file event resets the debounce timer; only a quiet period raises
/// one <see cref="Changed"/> event.
/// </summary>
/// <remarks>
/// The application's own writes are bracketed with
/// <see cref="BeginLocalWrite"/> and <see cref="EndLocalWrite"/>. The stamp taken
/// after the write is the only state that suppresses events; a later external
/// write changes the stamp again and is still reported. A write that changed
/// nothing records no suppression, which keeps a cancelled editor from hiding an
/// external change.
/// </remarks>
public sealed class FileSystemDatabaseChangeMonitor : IDatabaseChangeMonitor
{
    private static readonly TimeSpan DebounceInterval = TimeSpan.FromMilliseconds(500);

    // Watcher error events can arrive in a tight loop while the file system
    // churns. At most one forced refresh per interval is scheduled.
    private const long ForcedRaiseIntervalMilliseconds = 5000;
    private const int WatcherBufferSize = 64 * 1024;

    private readonly IUserInterfaceDispatcher _dispatcher;
    private readonly object _gate = new();

    private FileSystemWatcher? _watcher;
    private Timer? _timer;
    private string? _databasePath;
    private string? _walPath;
    private string? _localWriteBaseline;
    private string? _expectedLocalStamp;
    private bool _localWriteInProgress;
    private bool _changeScheduled;
    private bool _raiseForced;
    private bool _disposed;
    private int _generation;
    private long _lastForcedRaiseTick;

    public FileSystemDatabaseChangeMonitor(IUserInterfaceDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public event EventHandler? Changed;

    public void Start(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        string fullPath = Path.GetFullPath(databasePath);
        string? directory = Path.GetDirectoryName(fullPath);

        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException(
                "The database path must include a directory.",
                nameof(databasePath));
        }

        Stop();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _databasePath = fullPath;
            _walPath = fullPath + "-wal";
            int generation = ++_generation;

            // The callback owns its generation, so a callback left over from a
            // previous Start can never act on the current watcher state.
            Timer timer = new(
                _ => OnDebounceElapsed(generation),
                state: null,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);

            FileSystemWatcher watcher = new(directory)
            {
                NotifyFilter =
                    NotifyFilters.LastWrite |
                    NotifyFilters.Size |
                    NotifyFilters.FileName |
                    NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                // Only the database and its sidecars matter. IsWatchedFile still
                // checks the exact paths, but a narrow filter keeps unrelated
                // writes from waking the debounce timer at all.
                Filter = Path.GetFileName(fullPath) + "*",
                InternalBufferSize = WatcherBufferSize,
            };

            watcher.Changed += OnFileChanged;
            watcher.Created += OnFileChanged;
            watcher.Deleted += OnFileChanged;
            watcher.Renamed += OnFileRenamed;
            watcher.Error += OnWatcherError;

            _timer = timer;
            _watcher = watcher;
            watcher.EnableRaisingEvents = true;
        }
    }

    public void Stop()
    {
        FileSystemWatcher? watcher;
        Timer? timer;

        lock (_gate)
        {
            watcher = _watcher;
            timer = _timer;

            _watcher = null;
            _timer = null;
            _databasePath = null;
            _walPath = null;
            _localWriteBaseline = null;
            _expectedLocalStamp = null;
            _localWriteInProgress = false;
            _changeScheduled = false;
            _raiseForced = false;
            _lastForcedRaiseTick = 0;

            // Invalidate any callback that was scheduled before this stop.
            _generation++;
        }

        // Disposal happens outside the lock: a watcher may be waiting for an
        // event handler that needs the lock before it can observe the stop.
        if (watcher is not null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Changed -= OnFileChanged;
            watcher.Created -= OnFileChanged;
            watcher.Deleted -= OnFileChanged;
            watcher.Renamed -= OnFileRenamed;
            watcher.Error -= OnWatcherError;
            watcher.Dispose();
        }

        timer?.Dispose();
    }

    public void BeginLocalWrite()
    {
        lock (_gate)
        {
            if (_databasePath is null || _localWriteInProgress)
            {
                return;
            }

            _localWriteInProgress = true;
            string stamp = CaptureStamp(_databasePath);
            _localWriteBaseline = stamp;

            // A change already waiting in the debounce window may be external. If
            // the previous local write does not explain the current state, force
            // it through so this write cannot swallow it.
            if (_changeScheduled &&
                (_expectedLocalStamp is null ||
                 !string.Equals(stamp, _expectedLocalStamp, StringComparison.Ordinal)))
            {
                _raiseForced = true;
            }
        }
    }

    public void EndLocalWrite()
    {
        lock (_gate)
        {
            if (!_localWriteInProgress)
            {
                return;
            }

            _localWriteInProgress = false;
            string? baseline = _localWriteBaseline;
            _localWriteBaseline = null;

            if (_databasePath is null || baseline is null)
            {
                return;
            }

            string stamp = CaptureStamp(_databasePath);

            // Only a write that changed the files records an expectation. The
            // stamp captured after the write is the only suppressor: a debounced
            // stamp that matches it is our own write, and any other stamp is a
            // real change (including a WAL checkpoint or an external write).
            if (!string.Equals(baseline, stamp, StringComparison.Ordinal))
            {
                _expectedLocalStamp = stamp;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (IsWatchedFile(e.FullPath))
        {
            ScheduleChange(force: false);
        }
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        if (IsWatchedFile(e.FullPath) || IsWatchedFile(e.OldFullPath))
        {
            ScheduleChange(force: false);
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // A buffer overflow or a transient watcher failure means a change may
        // have been missed. Ask the view to refresh even if no path is known,
        // but rate-limit repeats so a churning file system cannot spin.
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            long now = Environment.TickCount64;
            if (now - _lastForcedRaiseTick < ForcedRaiseIntervalMilliseconds)
            {
                return;
            }

            _lastForcedRaiseTick = now;
        }

        ScheduleChange(force: true);
    }

    private bool IsWatchedFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            lock (_gate)
            {
                return _databasePath is not null &&
                       (PathsEqual(path, _databasePath) || PathsEqual(path, _walPath!));
            }
        }
        catch (ArgumentException)
        {
            // Path.GetFullPath rejects some malformed paths. A watcher callback
            // must never throw, so an unrecognised path is simply not ours.
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }
    }

    private void ScheduleChange(bool force)
    {
        lock (_gate)
        {
            if (_disposed || _timer is null)
            {
                return;
            }

            _raiseForced |= force;
            _changeScheduled = true;
            _timer.Change(DebounceInterval, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnDebounceElapsed(int generation)
    {
        lock (_gate)
        {
            if (_disposed || generation != _generation || _databasePath is null)
            {
                return;
            }

            _changeScheduled = false;

            if (_localWriteInProgress)
            {
                // Our own write is still running; decide once it has finished
                // rather than suppressing or reporting a half-written file.
                _changeScheduled = true;
                _timer?.Change(DebounceInterval, Timeout.InfiniteTimeSpan);
                return;
            }

            bool force = _raiseForced;
            _raiseForced = false;

            string stamp = CaptureStamp(_databasePath);
            string? expected = _expectedLocalStamp;

            if (!force && expected is not null)
            {
                if (string.Equals(stamp, expected, StringComparison.Ordinal))
                {
                    // The quiet period ended on the exact state our own write
                    // left behind, so there is nothing external to report.
                    _expectedLocalStamp = null;
                    return;
                }

                // The files moved again after our write finished (a WAL
                // checkpoint, or an external write inside the debounce window).
                // Adopt the new stamp so this state is reported exactly once,
                // then fall through and raise.
                _expectedLocalStamp = stamp;
            }
        }

        try
        {
            _dispatcher.Post(() => RaiseChanged(generation));
        }
        catch (Exception)
        {
            // The dispatcher is gone (window closing or application shutdown).
            // Dropping the notification is the only safe option; a failed post
            // from a timer thread must never take the process down.
        }
    }

    private void RaiseChanged(int generation)
    {
        EventHandler? handler;

        lock (_gate)
        {
            if (_disposed || generation != _generation || _databasePath is null)
            {
                return;
            }

            handler = Changed;
        }

        handler?.Invoke(this, EventArgs.Empty);
    }

    private static string CaptureStamp(string databasePath) =>
        Describe(databasePath) + "|" + Describe(databasePath + "-wal");

    private static string Describe(string path)
    {
        try
        {
            FileInfo file = new(path);

            return file.Exists
                ? file.Length.ToString(CultureInfo.InvariantCulture) + ":" +
                  file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                : "absent";
        }
        catch (IOException)
        {
            return "unreadable";
        }
        catch (UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }

    private static bool PathsEqual(string first, string second) =>
        string.Equals(
            Path.GetFullPath(first),
            Path.GetFullPath(second),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
