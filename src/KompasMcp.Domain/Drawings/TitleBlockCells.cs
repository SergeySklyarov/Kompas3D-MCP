using System.Globalization;

namespace KompasMcp.Domain.Drawings;

/// <summary>One title-block cell whose value the document changed on its own.</summary>
public sealed record TitleBlockCellChange(int CellId, string? Before, string? After);

/// <summary>What a title-block write did, from the cells read back after <c>Update()</c>.</summary>
/// <remarks>INVARIANT: the two refusals where NOTHING moved differ in what the answer may claim: when
/// no requested value was accepted the cells are dictated by the document, and when some already held
/// it the document was simply not changed. Neither is a partial effect, and neither may raise the
/// revision. History: docs/decisions/drawings.md#stamp-mixed-cells</remarks>
public enum TitleBlockWriteOutcome
{
    /// <summary>Every requested cell reads back the requested value.</summary>
    Written,

    /// <summary>No cell moved and no cell already held the requested value.</summary>
    NoneAccepted,

    /// <summary>No cell moved, but some cells already held the requested value.</summary>
    UnchangedMixed,

    /// <summary>At least one cell moved while another did not.</summary>
    Partial,
}

/// <summary>Which title-block cells an operation refilled, and which cell ids follow a MODEL property.</summary>
/// <remarks>DOC: <c>istamp_text.html</c> — <c>IStamp.Text(Id)</c> is a read-only property returning the
/// cell's <c>IText</c>, so reading a cell changes nothing; <c>istamp_getnextcolumnid.html</c> —
/// <c>GetNextColumnId(Id)</c> «идентификатор следующей непустой ячейки штампа», the documented way to walk
/// the non-empty cells. MEASURED: on the GOST layout a drawing with an associative view refills cell 1 from
/// <c>ksPart.name</c> and cell 2 (<c>ksPart.marking</c>) is cleared when the model has no marking; the help
/// does NOT document the numeric ids. LIMIT: the mapping below is measured on that layout and is named as
/// measured, never as documented. History: docs/decisions/drawings.md#stamp-rebuild-changes</remarks>
public static class TitleBlockCells
{
    /// <summary>Cell id from a caller-supplied map key, or <c>null</c> when the key is not a decimal
    /// integer. DOC: <c>istamp_text.html</c> — <c>IStamp.Text(Id)</c> takes an <c>Int32</c>. MEASURED: a
    /// client sent the key with its own quotes (<c>"\"1\""</c>) or a column name (<c>"DB_3"</c>) and the
    /// refusal came from the kernel after the call; the same check here refuses BEFORE any COM call.
    /// INVARIANT: digits only — a sign, a space inside the key or a fraction is not a cell id.
    /// TEST: <c>TitleBlockCellsTests.ParseId_*</c>. History: docs/decisions/drawings.md#stamp-cells</summary>
    public static int? ParseId(string? key)
    {
        var text = key?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>Model property the cell id follows, or null when no link is measured for it.</summary>
    public static string? ModelPropertyOf(int cellId) => cellId switch
    {
        1 => "ksPart.name",
        2 => "ksPart.marking",
        _ => null,
    };

    /// <summary>The write outcome from the read-back: requested cells, cells reading the requested value,
    /// cells whose value moved. INVARIANT: "nothing moved" is decided by the READINGS, so a refusal at
    /// that point says the document was not changed and must not raise the revision. TEST:
    /// <c>TitleBlockCellsTests.Classify_*</c>. History: docs/decisions/drawings.md#stamp-mixed-cells</summary>
    public static TitleBlockWriteOutcome Classify(int requested, int matched, int moved)
    {
        if (matched == requested)
        {
            return TitleBlockWriteOutcome.Written;
        }

        if (moved > 0)
        {
            return TitleBlockWriteOutcome.Partial;
        }

        return matched == 0
            ? TitleBlockWriteOutcome.NoneAccepted
            : TitleBlockWriteOutcome.UnchangedMixed;
    }

    /// <summary>Cells whose value differs between two reads, ordered by id; a cell present in one read
    /// only is a change too (an empty value is an empty string, not "absent").</summary>
    public static IReadOnlyList<TitleBlockCellChange> Changed(
        IReadOnlyDictionary<int, string?> before, IReadOnlyDictionary<int, string?> after)
    {
        var ids = before.Keys.Union(after.Keys).OrderBy(id => id);
        var changes = new List<TitleBlockCellChange>();
        foreach (var id in ids)
        {
            before.TryGetValue(id, out var was);
            after.TryGetValue(id, out var now);
            if (!string.Equals(was, now, StringComparison.Ordinal))
            {
                changes.Add(new TitleBlockCellChange(id, was, now));
            }
        }

        return changes;
    }
}
