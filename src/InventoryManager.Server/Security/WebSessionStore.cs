using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace InventoryManager.Server.Security;

/// <summary>
/// In-memory sessions for one running server. Sessions are deliberately lost
/// when the server stops, because a token issued for one database must never be
/// accepted by another. Idle and absolute expiry are checked on every request,
/// expired entries are pruned on each login, and the map is capped so a long
/// run cannot grow without limit.
/// </summary>
internal sealed class WebSessionStore
{
    private const int MaxSessions = 10_000;
    private static readonly TimeSpan _idleTimeout = TimeSpan.FromHours(8);
    private static readonly TimeSpan _absoluteTimeout = TimeSpan.FromDays(7);

    private readonly ConcurrentDictionary<string, WebSession> _sessions =
        new(StringComparer.Ordinal);

    private readonly TimeProvider _timeProvider;

    public WebSessionStore(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    /// <summary>Creates a session and returns the raw cookie token.</summary>
    public string Create(Guid userId)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        PruneExpired(now);

        if (_sessions.Count >= MaxSessions)
        {
            EvictLeastRecentlyUsed();
        }

        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        string token = Convert.ToHexStringLower(bytes);

        _sessions[WebSession.HashToken(token)] = new WebSession(userId, now);
        return token;
    }

    /// <summary>
    /// Returns the live session for a token, or null when it is unknown, idle,
    /// or past its absolute lifetime. A live session's idle clock is slid forward.
    /// </summary>
    public WebSession? Validate(string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        string key = WebSession.HashToken(token);

        if (!_sessions.TryGetValue(key, out WebSession? session))
        {
            return null;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (IsExpired(session, now))
        {
            _sessions.TryRemove(key, out _);
            return null;
        }

        session.LastSeenAt = now;
        return session;
    }

    public void Remove(string token)
    {
        if (!string.IsNullOrEmpty(token))
        {
            _sessions.TryRemove(WebSession.HashToken(token), out _);
        }
    }

    /// <summary>
    /// Removes every session for a user except, optionally, the one that issued
    /// the request. Used when a password changes and when a user is deleted.
    /// </summary>
    public void RemoveForUser(Guid userId, string? exceptToken = null)
    {
        string? exceptKey = string.IsNullOrEmpty(exceptToken)
            ? null
            : WebSession.HashToken(exceptToken);

        foreach ((string key, WebSession session) in _sessions)
        {
            if (session.UserId == userId && !string.Equals(key, exceptKey, StringComparison.Ordinal))
            {
                _sessions.TryRemove(key, out _);
            }
        }
    }

    private static bool IsExpired(WebSession session, DateTimeOffset now) =>
        now - session.CreatedAt >= _absoluteTimeout ||
        now - session.LastSeenAt >= _idleTimeout;

    private void PruneExpired(DateTimeOffset now)
    {
        foreach ((string key, WebSession session) in _sessions)
        {
            if (IsExpired(session, now))
            {
                _sessions.TryRemove(key, out _);
            }
        }
    }

    private void EvictLeastRecentlyUsed()
    {
        string? oldestKey = null;
        DateTimeOffset oldestSeen = DateTimeOffset.MaxValue;

        foreach ((string key, WebSession session) in _sessions)
        {
            if (session.LastSeenAt < oldestSeen)
            {
                oldestSeen = session.LastSeenAt;
                oldestKey = key;
            }
        }

        if (oldestKey is not null)
        {
            _sessions.TryRemove(oldestKey, out _);
        }
    }
}
