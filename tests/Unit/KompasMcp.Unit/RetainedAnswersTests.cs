using KompasMcp.Contracts.Ipc;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The bounded store of answers that arrived after their caller's budget expired.</summary>
/// <remarks>INVARIANT: an entry leaves only by its own expiry, by the entry limit, or because someone took it —
/// never because the caller stopped waiting, which is what the store exists for.
/// History: docs/decisions/host.md#late-answer</remarks>
public sealed class RetainedAnswersTests
{
    private static IpcFrame Frame(string requestId, string command) => new()
    {
        ProtocolVersion = IpcFrame.CurrentProtocolVersion,
        RequestId = requestId,
        Kind = IpcFrameKind.Response,
        Command = command,
    };

    [Fact]
    public void AnAnswerKeptAfterATimeout_IsTakenWithItsTag()
    {
        var clock = new Clock();
        var store = new RetainedAnswers(clock: clock.Now);
        store.Admit("r1", "asm.measure_gap", "doc-1");
        store.Answer("r1", Frame("r1", "asm.measure_gap"));

        Assert.True(store.TryGet("r1", out var kept));
        Assert.Equal("asm.measure_gap", kept.Command);
        Assert.Equal("doc-1", kept.Tag);
        Assert.NotNull(kept.Frame);
        Assert.Null(kept.Failure);
    }

    [Fact]
    public void ARunningAnswerIsNamedRunningNotMissing()
    {
        var store = new RetainedAnswers();
        store.Admit("r2", "asm.check_interference", "doc-2");

        Assert.True(store.TryGet("r2", out var kept));
        Assert.Null(kept.Frame);
        Assert.Null(kept.Failure);
    }

    /// <summary>INVARIANT: the lifetime counts from ARRIVAL, so a command that computes for minutes still
    /// gets its full window after it answers.</summary>
    [Fact]
    public void TheLifetimeCountsFromArrival()
    {
        var clock = new Clock();
        var store = new RetainedAnswers(lifetime: TimeSpan.FromMinutes(1), clock: clock.Now);
        store.Admit("r3", "asm.measure_gap", null);
        clock.Advance(TimeSpan.FromMinutes(5));
        store.Answer("r3", Frame("r3", "asm.measure_gap"));

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(store.TryGet("r3", out _), "ответ пришёл 5 минут спустя: срок должен считаться от прихода");

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(store.TryGet("r3", out _), "истёкший срок обязан убрать запись");
    }

    [Fact]
    public void ExpiredEntryIsNotServed()
    {
        var clock = new Clock();
        var store = new RetainedAnswers(lifetime: TimeSpan.FromSeconds(10), clock: clock.Now);
        store.Admit("r4", "asm.measure_gap", null);
        clock.Advance(TimeSpan.FromSeconds(11));

        Assert.False(store.TryGet("r4", out _));
        Assert.Equal(0, store.Count);
    }

    /// <summary>INVARIANT: the store is bounded — the OLDEST request goes first, so a burst of short calls
    /// cannot push out the long one the client is still polling.</summary>
    [Fact]
    public void TheEntryLimitDropsTheOldestRequest()
    {
        var clock = new Clock();
        var store = new RetainedAnswers(limit: 2, clock: clock.Now);

        store.Admit("old", "asm.measure_gap", null);
        clock.Advance(TimeSpan.FromSeconds(1));
        store.Admit("middle", "asm.measure_gap", null);
        clock.Advance(TimeSpan.FromSeconds(1));
        store.Admit("new", "asm.measure_gap", null);

        Assert.Equal(2, store.Count);
        Assert.False(store.TryGet("old", out _));
        Assert.True(store.TryGet("middle", out _));
        Assert.True(store.TryGet("new", out _));
    }

    [Fact]
    public void ABrokenChannelNamesTheAnswerLostInsteadOfRunningForever()
    {
        var store = new RetainedAnswers();
        store.Admit("r5", "asm.measure_gap", null);
        store.FailAll("канал к Worker оборвался");

        Assert.True(store.TryGet("r5", out var kept));
        Assert.Null(kept.Frame);
        Assert.False(string.IsNullOrEmpty(kept.Failure));
    }

    [Fact]
    public void AnAnswerTakenOnTimeIsNotKept()
    {
        var store = new RetainedAnswers();
        store.Admit("r6", "asm.measure_gap", null);

        // The channel's own path: the caller got the frame, so the entry is dropped rather than served later.
        store.Answer("r6", Frame("r6", "asm.measure_gap"));
        store.Forget("r6");

        Assert.False(store.TryGet("r6", out _));
    }

    private sealed class Clock
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        public DateTimeOffset Now() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
