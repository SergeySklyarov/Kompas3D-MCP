using System.Collections.Concurrent;

namespace KompasMcp.Contracts.Ipc;

/// <summary>One answer that arrived after its caller's budget ran out, kept so the caller can still take it.</summary>
/// <param name="Tag">The opaque tag the caller passed with the request (the Host puts the document id there).</param>
/// <param name="Frame"><c>null</c> while the command runs; <paramref name="Failure"/> then says why not.</param>
public sealed record RetainedAnswer(
    string RequestId,
    string Command,
    string? Tag,
    DateTimeOffset RequestedUtc,
    DateTimeOffset? AnsweredUtc,
    DateTimeOffset ExpiresUtc,
    IpcFrame? Frame,
    string? Failure);

/// <summary>Bounded memory store of late answers, keyed by the request id the caller was given.</summary>
/// <remarks>INVARIANT: an entry leaves the store only by its own expiry, by the entry limit, or because the
/// caller took it — never because the caller stopped waiting, which is the whole point of the store.
/// INVARIANT: the store is memory only and dies with its owner: a Worker or Host restart drops every
/// retained answer, and the caller is told so instead of being handed a stale one.
/// LIMIT: 8 answers is the number the Host can serve without the question "which one do I drop"; the
/// oldest by request time goes first. History: docs/decisions/host.md#late-answer</remarks>
public sealed class RetainedAnswers
{
    /// <summary>How many answers are kept at once.</summary>
    public const int DefaultLimit = 8;

    /// <summary>How long an answer is kept, counted from its arrival (or from the request while it runs).</summary>
    /// <remarks>MEASURED: the slowest read of the product is the gap measurement, 175 s in the kernel on the
    /// chassis pair and 8-9 minutes for a component that is itself an assembly; ten minutes cover the second
    /// and leave a minute after the first. History: docs/decisions/assembly.md#gap-assembly</remarks>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly int _limit;
    private readonly TimeSpan _lifetime;
    private readonly Func<DateTimeOffset> _clock;

    public RetainedAnswers(int limit = DefaultLimit, TimeSpan? lifetime = null, Func<DateTimeOffset>? clock = null)
    {
        if (limit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        _limit = limit;
        _lifetime = lifetime ?? DefaultLifetime;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    public int Count => _entries.Count;

    /// <summary>Reserve a place for one request BEFORE it is written, so the answer cannot arrive into nothing.</summary>
    public void Admit(string requestId, string command, string? tag)
    {
        Sweep();
        while (_entries.Count >= _limit && Oldest() is { } oldest)
        {
            _entries.TryRemove(oldest, out _);
        }

        _entries[requestId] = new Entry(requestId, command, tag, _clock());
    }

    /// <summary>Keep the answer; a request nobody admitted is ignored.</summary>
    public void Answer(string requestId, IpcFrame frame)
    {
        if (_entries.TryGetValue(requestId, out var entry))
        {
            entry.Fill(frame, _clock());
        }
    }

    /// <summary>Name why the answer will never come — the channel broke before it did.</summary>
    public void Fail(string requestId, string reason)
    {
        if (_entries.TryGetValue(requestId, out var entry))
        {
            entry.Fail(reason, _clock());
        }
    }

    /// <summary>The same for every entry: the channel that could have answered them is gone.</summary>
    public void FailAll(string reason)
    {
        var now = _clock();
        foreach (var entry in _entries.Values)
        {
            entry.Fail(reason, now);
        }
    }

    /// <summary>Drop the entry: either the caller got its answer on time, or it expired.</summary>
    public void Forget(string requestId) => _entries.TryRemove(requestId, out _);

    /// <summary>Read one kept answer. The entry stays: a caller may ask twice.</summary>
    public bool TryGet(string requestId, out RetainedAnswer answer)
    {
        Sweep();
        answer = null!;
        if (!_entries.TryGetValue(requestId, out var entry))
        {
            return false;
        }

        lock (entry.Gate)
        {
            answer = new RetainedAnswer(
                entry.RequestId,
                entry.Command,
                entry.Tag,
                entry.RequestedUtc,
                entry.AnsweredUtc,
                entry.ExpiresAt(_lifetime),
                entry.Frame,
                entry.Failure);
        }

        return true;
    }

    private string? Oldest()
    {
        string? oldest = null;
        var oldestAt = DateTimeOffset.MaxValue;
        foreach (var (key, entry) in _entries)
        {
            if (entry.RequestedUtc < oldestAt)
            {
                oldestAt = entry.RequestedUtc;
                oldest = key;
            }
        }

        return oldest;
    }

    private void Sweep()
    {
        var now = _clock();
        foreach (var (key, entry) in _entries)
        {
            if (entry.ExpiresAt(_lifetime) <= now)
            {
                _entries.TryRemove(key, out _);
            }
        }
    }

    private sealed class Entry
    {
        private readonly object _gate = new();

        public Entry(string requestId, string command, string? tag, DateTimeOffset requestedUtc)
        {
            RequestId = requestId;
            Command = command;
            Tag = tag;
            RequestedUtc = requestedUtc;
        }

        public string RequestId { get; }

        public string Command { get; }

        public string? Tag { get; }

        public DateTimeOffset RequestedUtc { get; }

        public DateTimeOffset? AnsweredUtc { get; private set; }

        public IpcFrame? Frame { get; private set; }

        public string? Failure { get; private set; }

        /// <summary>The gate that guards the fields filled AFTER the entry was admitted.</summary>
        public object Gate => _gate;

        /// <summary>The lifetime counts from ARRIVAL: a command that runs nine minutes still gets its ten.</summary>
        public DateTimeOffset ExpiresAt(TimeSpan lifetime) => (AnsweredUtc ?? RequestedUtc) + lifetime;

        public void Fill(IpcFrame frame, DateTimeOffset now)
        {
            lock (_gate)
            {
                if (Frame is not null)
                {
                    return;
                }

                Frame = frame;
                AnsweredUtc = now;
                Failure = null;
            }
        }

        public void Fail(string reason, DateTimeOffset now)
        {
            lock (_gate)
            {
                if (Frame is not null || Failure is not null)
                {
                    return;
                }

                Failure = reason;
                AnsweredUtc = now;
            }
        }
    }
}
