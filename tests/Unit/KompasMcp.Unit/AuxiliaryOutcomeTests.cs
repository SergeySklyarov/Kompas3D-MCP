using KompasMcp.Domain.Imaging;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The auxiliary flag's story inside a REFUSED snapshot: the values are read after the restore that
/// runs in the caller's `finally`, and the shape is decided by a pure builder so it can be checked here.</summary>
/// <remarks>INVARIANT: a restore that failed or was never proven is a partial effect and is NAMED by
/// `auxiliary_geometry_not_restored`; a refusal taken before the flag was touched adds nothing.
/// History: docs/decisions/adapter-core.md#aux-visibility</remarks>
public sealed class AuxiliaryOutcomeTests
{
    private static readonly string[] ExpectedKeys =
    {
        "auxiliary_note",
        "auxiliary_hidden_before",
        "auxiliary_hidden_during",
        "auxiliary_scope",
        "auxiliary_restored",
        "auxiliary_restore_cause",
        "auxiliary_restore_note",
        "auxiliary_state_limit",
        "document_changed_before",
        "document_changed_after",
    };

    [Fact]
    public void A_refusal_before_the_flag_is_touched_adds_nothing()
    {
        var details = AuxiliaryOutcome.Details(
            attempted: false, note: "hide_auxiliary не задан", hiddenBefore: null, hiddenDuring: null,
            scope: null, restored: null, restoreNote: null, documentChangedBefore: null,
            documentChangedAfter: null);

        Assert.Empty(details);
        Assert.False(AuxiliaryOutcome.IsPartialEffect(attempted: false, restored: null));
    }

    [Fact]
    public void A_proven_restore_is_not_a_partial_effect_and_has_no_cause()
    {
        var details = AuxiliaryOutcome.Details(
            attempted: true, note: "скрыта на время снимка", hiddenBefore: false, hiddenDuring: true,
            scope: "document", restored: true, restoreNote: null, documentChangedBefore: true,
            documentChangedAfter: true);

        Assert.Equal(ExpectedKeys.Length, details.Count);
        foreach (var key in ExpectedKeys)
        {
            Assert.Contains(key, details.Keys);
        }
        Assert.True(details["auxiliary_restored"] is true);
        Assert.Null(details["auxiliary_restore_cause"]);
        Assert.Equal(AuxiliaryOutcome.ObjectStateNotCaptured, details["auxiliary_state_limit"]);
        Assert.True(details["auxiliary_hidden_before"] is false);
        Assert.True(details["auxiliary_hidden_during"] is true);
        Assert.Equal("document", details["auxiliary_scope"]);
        Assert.False(AuxiliaryOutcome.IsPartialEffect(attempted: true, restored: true));
    }

    [Fact]
    public void A_failed_restore_is_a_partial_effect_and_names_the_cause()
    {
        const string Note = "auxiliary_geometry_not_restored — обратное чтение не подтвердило false";
        var details = AuxiliaryOutcome.Details(
            attempted: true, note: "скрыта на время снимка", hiddenBefore: false, hiddenDuring: true,
            scope: "document", restored: false, restoreNote: Note, documentChangedBefore: false,
            documentChangedAfter: true);

        Assert.True(details["auxiliary_restored"] is false);
        Assert.Equal(AuxiliaryOutcome.NotRestored, details["auxiliary_restore_cause"]);
        Assert.Equal(Note, details["auxiliary_restore_note"]);
        Assert.True(AuxiliaryOutcome.IsPartialEffect(attempted: true, restored: false));
        Assert.Contains(Note, AuxiliaryOutcome.FailureSentence(Note), StringComparison.Ordinal);
    }

    [Fact]
    public void An_unproven_restore_is_still_a_partial_effect()
    {
        var details = AuxiliaryOutcome.Details(
            attempted: true, note: "скрыта на время снимка", hiddenBefore: false, hiddenDuring: true,
            scope: "document", restored: null, restoreNote: null, documentChangedBefore: null,
            documentChangedAfter: null);

        Assert.Null(details["auxiliary_restored"]);
        Assert.Equal(AuxiliaryOutcome.NotRestored, details["auxiliary_restore_cause"]);
        Assert.True(AuxiliaryOutcome.IsPartialEffect(attempted: true, restored: null));
    }

    [Fact]
    public void An_unconfirmed_hide_carries_no_object_state_limit()
    {
        var details = AuxiliaryOutcome.Details(
            attempted: true, note: "скрыта на время снимка", hiddenBefore: false, hiddenDuring: null,
            scope: "document", restored: false, restoreNote: null, documentChangedBefore: null,
            documentChangedAfter: null);

        Assert.Null(details["auxiliary_state_limit"]);
    }

    [Fact]
    public void A_missing_restore_note_does_not_leave_an_empty_cause_behind()
    {
        var sentence = AuxiliaryOutcome.FailureSentence(null);

        Assert.Contains("причина не названа", sentence, StringComparison.Ordinal);
    }
}
