using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace InventoryManager.Server.Security;

/// <summary>
/// A sliding-window cap on login attempts per client address. Ten attempts are
/// allowed in five minutes; a successful login clears that client's window so a
/// person who mistyped a password is not locked out after signing in. Stale
/// client queues are swept on every attempt and the map is capped, so an unusual
/// client mix cannot grow it without limit.
/// </summary>
internal sealed class LoginRateLimiter
{
    private const int MaxAttempts = 10;
    private const int MaxClients = 10_000;
    private static readonly TimeSpan _window = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _attempts =
        new(StringComparer.Ordinal);

    private readonly TimeProvider _timeProvider;

    public LoginRateLimiter(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Canonicalizes a remote IP address into a stable rate-limit bucket key:
    /// IPv4-mapped IPv6 addresses collapse to IPv4, IPv6 scope IDs are cleared,
    /// and non-loopback IPv6 addresses share one <c>/64</c> prefix bucket so
    /// rotating interface identifiers cannot bypass throttling.
    /// </summary>
    public static string ClientKeyFor(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] bytes = address.GetAddressBytes();
            IPAddress clean = new(bytes);

            if (IPAddress.IsLoopback(clean))
            {
                return clean.ToString();
            }

            Array.Clear(bytes, 8, 8);
            return $"{new IPAddress(bytes)}/64";
        }

        return address.ToString();
    }

    /// <summary>Records an attempt and reports whether it is within the limit.</summary>
    public bool TryAcquire(string clientKey)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        PruneStale(now);

        Queue<DateTimeOffset> attempts = _attempts.GetOrAdd(
            clientKey,
            _ => new Queue<DateTimeOffset>());

        lock (attempts)
        {
            while (attempts.Count > 0 && now - attempts.Peek() > _window)
            {
                attempts.Dequeue();
            }

            if (attempts.Count >= MaxAttempts)
            {
                return false;
            }

            attempts.Enqueue(now);
            return true;
        }
    }

    public void Reset(string clientKey) => _attempts.TryRemove(clientKey, out _);

    private void PruneStale(DateTimeOffset now)
    {
        foreach ((string key, Queue<DateTimeOffset> attempts) in _attempts)
        {
            lock (attempts)
            {
                while (attempts.Count > 0 && now - attempts.Peek() > _window)
                {
                    attempts.Dequeue();
                }

                if (attempts.Count == 0)
                {
                    _attempts.TryRemove(key, out _);
                }
            }
        }

        while (_attempts.Count > MaxClients)
        {
            EvictOldest();
        }
    }

    private void EvictOldest()
    {
        string? oldestKey = null;
        DateTimeOffset oldestAttempt = DateTimeOffset.MaxValue;

        foreach ((string key, Queue<DateTimeOffset> attempts) in _attempts)
        {
            DateTimeOffset last;
            lock (attempts)
            {
                last = attempts.Count == 0 ? DateTimeOffset.MinValue : attempts.Last();
            }

            if (last < oldestAttempt)
            {
                oldestAttempt = last;
                oldestKey = key;
            }
        }

        if (oldestKey is null)
        {
            return;
        }

        _attempts.TryRemove(oldestKey, out _);
    }
}
