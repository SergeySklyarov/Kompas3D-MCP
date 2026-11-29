using KompasMcp.Domain.Operations;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Whether a kept answer still describes the document as it is now.</summary>
/// <remarks>INVARIANT: fresh requires a MATCH of two known revisions; "not compared" is its own answer.
/// History: docs/decisions/host.md#late-answer</remarks>
public sealed class LateAnswerFreshnessTests
{
    [Fact]
    public void EqualRevisionsAreFresh()
    {
        Assert.Equal(LateAnswerFreshness.Fresh, LateAnswerFreshnessRule.Decide(7, 7, out _));
    }

    [Theory]
    [InlineData(7L, 8L)]   // a mutation ran after the answer was computed
    [InlineData(8L, 7L)]   // the document was replaced by an older one
    public void ADifferentRevisionIsStale(long answerRevision, long currentRevision)
    {
        var verdict = LateAnswerFreshnessRule.Decide(answerRevision, currentRevision, out var reason);

        Assert.Equal(LateAnswerFreshness.Stale, verdict);
        Assert.Contains(answerRevision.ToString(), reason, StringComparison.Ordinal);
        Assert.Contains(currentRevision.ToString(), reason, StringComparison.Ordinal);
    }

    /// <summary>INVARIANT: an answer that names no revision is never called fresh — "not compared" must not
    /// read as "unchanged".</summary>
    [Fact]
    public void AnAnswerWithoutARevisionIsUnknownNotFresh()
    {
        Assert.Equal(LateAnswerFreshness.Unknown, LateAnswerFreshnessRule.Decide(null, 7, out var reason));
        Assert.Contains("нечем", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ADocumentTheHostNeverReadIsUnknownNotFresh()
    {
        Assert.Equal(LateAnswerFreshness.Unknown, LateAnswerFreshnessRule.Decide(7, null, out var reason));
        Assert.Contains("не наблюдал", reason, StringComparison.Ordinal);
    }
}
