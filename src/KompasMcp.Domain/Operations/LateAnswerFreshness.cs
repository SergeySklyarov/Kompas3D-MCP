namespace KompasMcp.Domain.Operations;

/// <summary>Whether a kept answer still describes the document as it is now.</summary>
public enum LateAnswerFreshness
{
    /// <summary>The answer's revision and the document's agree.</summary>
    Fresh,

    /// <summary>The document moved after the answer was computed: the number describes a past state.</summary>
    Stale,

    /// <summary>The comparison was not possible; <c>reason</c> says which side was missing.</summary>
    Unknown,
}

/// <summary>The staleness rule for an answer taken after its caller's budget expired.</summary>
/// <remarks>INVARIANT: an answer is called fresh only on a MATCH of two known revisions. A missing revision is
/// <see cref="LateAnswerFreshness.Unknown"/>, never fresh: "not compared" and "compared and equal" must not
/// read alike, else a stale measurement would be served as current.
/// LIMIT: the current revision is the one this HOST has observed in its own answers; a change made by another
/// Host or another client is not seen until a call here reads the document again.
/// History: docs/decisions/host.md#late-answer</remarks>
public static class LateAnswerFreshnessRule
{
    public static LateAnswerFreshness Decide(long? answerRevision, long? currentRevision, out string reason)
    {
        if (answerRevision is not { } answered)
        {
            reason = "ответ не называет ревизию документа: сверять нечем";
            return LateAnswerFreshness.Unknown;
        }

        if (currentRevision is not { } current)
        {
            reason = "Хост не наблюдал ревизию этого документа: сверить ответ не с чем";
            return LateAnswerFreshness.Unknown;
        }

        if (answered == current)
        {
            reason = $"ревизия ответа совпала с наблюдённой Хостом ({current})";
            return LateAnswerFreshness.Fresh;
        }

        reason = $"документ изменился после ответа: ответ посчитан на ревизии {answered}, "
                 + $"наблюдённая Хостом ревизия сейчас {current}";
        return LateAnswerFreshness.Stale;
    }
}
