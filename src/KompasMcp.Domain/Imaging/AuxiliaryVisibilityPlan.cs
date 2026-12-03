namespace KompasMcp.Domain.Imaging;

/// <summary>What a snapshot does with the document's auxiliary geometry: nothing, hide it for the
/// picture, or refuse because the state it would have to put back was not read.</summary>
public enum AuxiliaryHideDecision
{
    /// <summary>The caller did not ask: the picture keeps every plane, axis and sketch the document shows.</summary>
    Skip,

    /// <summary>The previous value was read: hide, take the picture, put the value back.</summary>
    Apply,

    /// <summary>The previous value could not be read, so hiding would leave a state nobody can restore.</summary>
    RefuseUnreadable,
}

/// <summary>The auxiliary-geometry swap around a snapshot as a PURE decision.</summary>
/// <remarks>WHY IT IS PURE: the two cases an instrument cannot reach through COM without КОМПАС — "the
/// caller did not ask" and "the state to restore was not read" — must be decided before the flag is
/// touched, and a decide-then-touch order is what keeps a refused call from changing the document.
/// DOC: <c>ksdocument3d_hideallauxiliarygeom.html</c> — the property is read AND written («Получить
/// свойство», «Установить свойство»), so no case here rests on a guess.
/// History: docs/decisions/adapter-core.md#aux-visibility</remarks>
public static class AuxiliaryVisibilityPlan
{
    /// <param name="requested"><c>hide_auxiliary</c> was asked for.</param>
    /// <param name="previousState">The flag as the kernel reported it before the snapshot; null when the
    /// read refused.</param>
    public static AuxiliaryHideDecision Decide(bool requested, bool? previousState) => requested
        ? previousState is null ? AuxiliaryHideDecision.RefuseUnreadable : AuxiliaryHideDecision.Apply
        : AuxiliaryHideDecision.Skip;

    /// <summary>Whether the restore's read-back confirms the state the call found. An unread previous
    /// value cannot be confirmed by anything, so it never counts as restored.</summary>
    public static bool Restored(bool? previousState, bool? readBack) =>
        previousState is bool previous && readBack == previous;
}
