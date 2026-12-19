using KompasMcp.Contracts;
using KompasMcp.Domain.Drawings;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: the row completeness check judges the ROWS, while an unread field of a read
/// row stays named in the aspects and fails its own check.</summary>
/// <remarks>MEASURED defect (debt row 157): a drawing with six rows read and the angle of view 0 unread
/// answered <c>drawing_view_rows_read passed=false</c> with the expectation "строки всех видов чертежа
/// прочитаны". TEST: holds the rule without COM. History: docs/decisions/contracts.md#read-check-expectation</remarks>
public sealed class DrawingViewReadChecksTests
{
    [Fact]
    public void AnUnreadFieldOfAReadRow_PassesTheRowsCheck_AndNamesTheField()
    {
        var notes = new[]
        {
            "view_contour_view_not_read[view 0] — угол поворота вида не прочитан",
        };

        var read = DrawingViewReadChecks.Evaluate(6, 6, 5, notes);
        var rows = read.Checks.Single(check => check.Name == DrawingViewReadChecks.RowsName);
        var contours = read.Checks.Single(check => check.Name == DrawingViewReadChecks.ContoursName);

        Assert.True(rows.Passed);
        Assert.Equal(DrawingViewReadChecks.RowsExpected, rows.Expected);
        Assert.Equal("видов 6", rows.Observed);
        Assert.False(contours.Passed);
        Assert.Contains(read.Unread, note =>
            note.StartsWith("view_contour_view_not_read", StringComparison.Ordinal));
        Assert.Equal(VerificationLevel.CallReturned, read.Level);
    }

    [Fact]
    public void AnUnreadRow_FailsTheRowsCheck_WithItsExpectationNamed()
    {
        var notes = new[]
        {
            DrawingViewReadChecks.RowNotReadPrefix + "[3] — коллекция видов не отдала вид",
        };

        var read = DrawingViewReadChecks.Evaluate(6, 5, 5, notes);
        var rows = read.Checks.Single(check => check.Name == DrawingViewReadChecks.RowsName);

        Assert.False(rows.Passed);
        Assert.Equal(DrawingViewReadChecks.RowsExpected, rows.Expected);
        Assert.Equal("видов 5", rows.Observed);
        Assert.Contains(read.Unread, note =>
            note.StartsWith(DrawingViewReadChecks.RowNotReadPrefix, StringComparison.Ordinal));
        Assert.Equal(VerificationLevel.CallReturned, read.Level);
    }

    [Fact]
    public void ACompleteRead_IsStructureChecked_AndAnAnswerNoteIsNotAGap()
    {
        var notes = new[]
        {
            "view_geometry_nurbs_control_box[view 1] — контур взят по контрольным точкам",
        };

        var read = DrawingViewReadChecks.Evaluate(3, 3, 3, notes);

        Assert.All(read.Checks, check => Assert.True(check.Passed));
        Assert.Empty(read.Unread);
        Assert.Equal(VerificationLevel.StructureChecked, read.Level);
    }
}
