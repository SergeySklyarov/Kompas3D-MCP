namespace KompasMcp.Domain.Imaging;

/// <summary>What a REFUSED snapshot says about the document's auxiliary flag: the same names and the same
/// meaning the success answer carries, read after the restore.</summary>
/// <remarks>WHY PURE: the values describe a restore that runs in the caller's <c>finally</c>, which the
/// deterministic lane cannot reach through КОМПАС, so the shape of the refusal is decided here and covered by
/// tests. INVARIANT: a restore that failed or was never proven is a partial effect and is NAMED by
/// <see cref="NotRestored"/>; a refusal never claims "no consequences" on its own.
/// History: docs/decisions/adapter-core.md#aux-visibility</remarks>
public static class AuxiliaryOutcome
{
    /// <summary>Name-cause of a restore that ran (or should have run) and did not put the value back.</summary>
    public const string NotRestored = "auxiliary_geometry_not_restored";

    /// <summary>The limit the success answer publishes in <c>unverified_aspects</c>: the document-wide flag
    /// is restored, the per-object state of planes and axes is not readable.</summary>
    public const string ObjectStateNotCaptured = "auxiliary_object_state_not_captured";

    /// <summary>The refusal's details, or an EMPTY set when the flag was never touched: a refusal taken
    /// before the hide owes the caller nothing new.</summary>
    public static IReadOnlyDictionary<string, object?> Details(
        bool attempted, string note, bool? hiddenBefore, bool? hiddenDuring, string? scope,
        bool? restored, string? restoreNote, bool? documentChangedBefore, bool? documentChangedAfter)
    {
        if (!attempted)
        {
            return new Dictionary<string, object?>();
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["auxiliary_note"] = note,
            ["auxiliary_hidden_before"] = hiddenBefore,
            ["auxiliary_hidden_during"] = hiddenDuring,
            ["auxiliary_scope"] = scope,
            ["auxiliary_restored"] = restored,
            // The cause is a NAME, never prose: null means "no restore failure to report", and an absent
            // confirmation (`restored` null after an attempt) is still a failure to report.
            ["auxiliary_restore_cause"] = restored != true ? NotRestored : null,
            ["auxiliary_restore_note"] = restoreNote,
            ["auxiliary_state_limit"] = hiddenDuring == true ? ObjectStateNotCaptured : null,
            ["document_changed_before"] = documentChangedBefore,
            ["document_changed_after"] = documentChangedAfter,
        };
    }

    /// <summary>Whether a refusal left the document changed: the flag was touched and its value is not
    /// proven back.</summary>
    public static bool IsPartialEffect(bool attempted, bool? restored) => attempted && restored != true;

    /// <summary>The sentence a refusal adds to its message when the flag did not come back.</summary>
    public static string FailureSentence(string? restoreNote) => restoreNote is { Length: > 0 }
        ? "Флаг hideAllAuxiliaryGeom вернуть не удалось: " + restoreNote
        : "Флаг hideAllAuxiliaryGeom вернуть не удалось: причина не названа";
}
