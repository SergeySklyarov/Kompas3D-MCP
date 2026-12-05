using System.Runtime.InteropServices;
using Kompas6API5;
using KompasMcp.Domain.Imaging;

namespace KompasMcp.Api5Adapter;

/// <summary>State of the auxiliary-geometry swap around a snapshot. Every field is a MEASUREMENT of the
/// documented flag, never a retelling of the request.</summary>
internal sealed class AuxVisibilityState
{
    /// <summary>The caller did not ask: the picture keeps every auxiliary object the window shows.</summary>
    public static AuxVisibilityState NotRequested => new()
    {
        Note = "вспомогательная геометрия не скрывалась: hide_auxiliary не задан",
    };

    /// <summary>The flag as read BEFORE the snapshot; null — not read, and then nothing was written.</summary>
    public bool? HiddenBefore { get; init; }

    /// <summary>The flag read back while the snapshot is taken.</summary>
    public bool? HiddenDuring { get; set; }

    /// <summary>What the flag acts on, read from <c>hideInComponentsMode</c>; null — not read.</summary>
    public string? Scope { get; init; }

    /// <summary>The setter was called: the flag may already differ from <see cref="HiddenBefore"/> even
    /// when the read-back did not confirm it, so the restore must still run.</summary>
    public bool Attempted { get; init; }

    /// <summary>The hide is CONFIRMED: the kernel answered TRUE to the read-back.</summary>
    public bool Applied => HiddenDuring == true;

    public bool? Restored { get; set; }

    public string? RestoreNote { get; set; }

    /// <summary>What was done, in one sentence — never empty.</summary>
    public required string Note { get; init; }
}

/// <summary>Hiding the document's auxiliary geometry for a snapshot and putting the previous value back.</summary>
/// <remarks>DOC: <c>ksdocument3d_hideallauxiliarygeom.html</c> — a BOOL read AND written
/// («Получить свойство», «Установить свойство»), so the previous state is measured, not guessed;
/// <c>ksdocument3d_hideincomponentsmode.html</c> — with that toggle on, the same flag works «во
/// вставках», so the scope is read and published with the answer.
/// INVARIANT: the restore runs from the caller's `finally` and NEVER throws — an exception there would
/// replace a finished snapshot's result with a refusal, losing the picture because a display flag could
/// not be put back. History: docs/decisions/adapter-core.md#aux-visibility</remarks>
internal static class AuxiliaryVisibilitySwap
{
    /// <summary>The flag as the kernel reports it; null — the read refused (named by the caller, never
    /// read as FALSE).</summary>
    public static bool? Read(DocumentEntry document)
    {
        try
        {
            return document.Document3D.hideAllAuxiliaryGeom;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>What the flag acts on: the document's own auxiliary geometry, or that of the insertions
    /// when <c>hideInComponentsMode</c> is on. Null — not read.</summary>
    public static string? ReadScope(DocumentEntry document)
    {
        try
        {
            return document.Document3D.hideInComponentsMode ? "insertions" : "document";
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>The state of a pending hide, created BEFORE the setter runs: a setter that throws may
    /// already have moved the flag, and a state lost with that exception would leave the caller's
    /// <c>finally</c> with nothing to put back.</summary>
    public static AuxVisibilityState Prepare(bool? previous, string? scope) => new()
    {
        HiddenBefore = previous,
        Scope = scope,
        Attempted = true,
        Note = "вспомогательная геометрия скрыта на время снимка",
    };

    /// <summary>Hide the auxiliary geometry and read the flag back: "the setter returned" is not "it is
    /// hidden". A setter that throws leaves the restore note behind and still rethrows — the caller gates
    /// the restore on <see cref="AuxVisibilityState.Attempted"/>, so an unconfirmed write is put back.</summary>
    public static void Hide(DocumentEntry document, AuxVisibilityState state)
    {
        try
        {
            document.Document3D.hideAllAuxiliaryGeom = true;
            state.HiddenDuring = Read(document);
        }
        catch (COMException ex)
        {
            // The flag may or may not have moved; Attempted is already true, so the caller's `finally`
            // restores it and NAMES the outcome instead of leaving a hidden geometry behind.
            state.RestoreNote = $"hide_auxiliary_not_applied — установка флага бросила {ex.GetType().Name}: {ex.Message}";
            throw;
        }
    }

    /// <summary>Put the previous value back and read it back. NEVER throws: see the type's remarks.</summary>
    public static void Restore(DocumentEntry document, AuxVisibilityState state, out bool? restored, out string? note)
    {
        restored = null;
        note = null;
        if (!state.Attempted)
        {
            return;
        }

        if (state.HiddenBefore is not bool previous)
        {
            // Cannot happen through Apply (it runs only after a successful read), but a restore by an
            // unread value would be a guess: say so instead of writing FALSE and calling it restored.
            restored = false;
            note = "auxiliary_geometry_not_restored — прежнее значение флага не было прочитано: "
                + "вернуть нечем, документ остался на скрытой вспомогательной геометрии";
            return;
        }

        try
        {
            document.Document3D.hideAllAuxiliaryGeom = previous;
            var readBack = Read(document);
            restored = AuxiliaryVisibilityPlan.Restored(previous, readBack);
            if (restored != true)
            {
                note = "auxiliary_geometry_not_restored — обратное чтение после возврата не подтвердило "
                    + $"прежнее значение {previous} (прочитано {readBack?.ToString() ?? "null"})";
            }
        }
        catch (Exception ex)
        {
            // Deliberately every exception, not only COMException: this runs inside the caller's
            // `finally`, where an escaping exception would destroy the snapshot result it protects.
            restored = false;
            note = $"auxiliary_geometry_not_restored — возврат флага бросил {ex.GetType().Name}: {ex.Message}";
        }
    }
}
