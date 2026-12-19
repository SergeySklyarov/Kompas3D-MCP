using System.Globalization;
using KompasMcp.Contracts;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Domain.Drawings;

/// <summary>The completeness checks of the view list, decided from the rows that came back.</summary>
/// <remarks>TEST: DrawingViewReadChecksTests.
/// History: docs/decisions/contracts.md#read-check-expectation</remarks>
public sealed record DrawingViewReadEvaluation(
    VerificationLevel Level,
    IReadOnlyList<NamedCheck> Checks,
    IReadOnlyList<string> Unread);

/// <summary>Builds the two view-list checks and the unread aspects from the rows and the notes.</summary>
/// <remarks>INVARIANT: drawing_view_rows_read judges the ROWS only - every view of the collection
/// produced a row. An unread field of a read row is NAMED in Unread and judged by its own check, never
/// by the row check. LIMIT: the level still drops for every named gap, so a read row with an unread
/// field is call_returned.
/// History: docs/decisions/contracts.md#read-check-expectation</remarks>
public static class DrawingViewReadChecks
{
    public const string RowsName = "drawing_view_rows_read";
    public const string RowsExpected = "строки всех видов чертежа прочитаны";
    public const string ContoursName = "view_contours_read";
    public const string ContoursExpected = "контуры всех видов чертежа прочитаны";
    public const string RowNotReadPrefix = "view_row_not_read";

    private static readonly string[] UnreadPrefixes =
    {
        "view_gabarit_not_read",
        "views_within_sheet_not_measured",
        "view_contour_not_read",
        "view_geometry_not_read",
        "view_contour_view_not_read",
        RowNotReadPrefix,
    };

    /// <summary>A row of the view collection that could not be read is named, never silently dropped.</summary>
    public static bool IsUnread(string note) =>
        UnreadPrefixes.Any(prefix => note.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>The two checks over the rows read out of a collection of <paramref name="views"/>.</summary>
    public static DrawingViewReadEvaluation Evaluate(
        int views, int rows, int rowsWithContour, IReadOnlyList<string> notes)
    {
        var unread = notes.Where(IsUnread).ToList();
        var checks = new[]
        {
            ReadVerification.Check(
                RowsName,
                rows == views,
                string.Format(CultureInfo.InvariantCulture, "видов {0}", rows),
                RowsExpected),
            ReadVerification.Check(
                ContoursName,
                !unread.Any(note => note.StartsWith("view_contour", StringComparison.Ordinal)
                    || note.StartsWith("view_geometry", StringComparison.Ordinal)),
                string.Format(CultureInfo.InvariantCulture, "контуров {0} из {1}",
                    rowsWithContour, rows),
                ContoursExpected),
        };

        return new DrawingViewReadEvaluation(
            unread.Count == 0 ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            checks,
            unread);
    }
}
