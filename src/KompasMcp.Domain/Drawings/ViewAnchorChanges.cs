namespace KompasMcp.Domain.Drawings;

/// <summary>One view's identity and anchor, as read on one side of a rebuild.</summary>
public readonly record struct ViewAnchor(int? Number, string? SourcePath, double? X, double? Y);

/// <summary>A view whose anchor moved, with both readings.</summary>
public sealed record ViewAnchorMove(int? Number, string? SourcePath, double? XBefore, double? XAfter,
    double? YBefore, double? YAfter);

/// <summary>Which views a rebuild moved, decided from two collections of anchors.</summary>
/// <remarks>MEASURED: a rebuild moved А-А from y 255 to 199.88 and Б-Б from x 300 to 260.04 — the picture
/// was redrawn and the layout changed, which the description did not say. INVARIANT: a view missing on one
/// side is not "moved" (it may have been re-minted), so it is reported as UNREAD instead of being given a
/// made-up delta; the key is the number plus the source file, never the collection position.
/// TEST: <c>ViewAnchorMoveTests</c>. History: docs/decisions/drawings.md#rebuild-moves-views</remarks>
public static class ViewAnchorChanges
{
    /// <summary>A millionth of a millimetre: the kernel writes anchors as doubles, and a difference below
    /// that is floating-point noise, not a moved view.</summary>
    public const double ToleranceMm = 1e-6;

    public static (IReadOnlyList<ViewAnchorMove> Moved, IReadOnlyList<int> Unread) Compare(
        IReadOnlyList<ViewAnchor> before, IReadOnlyList<ViewAnchor> after)
    {
        var moved = new List<ViewAnchorMove>();
        var unread = new List<int>();
        foreach (var was in before)
        {
            var found = false;
            ViewAnchor now = default;
            foreach (var candidate in after)
            {
                if (SameView(was, candidate))
                {
                    now = candidate;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                if (was.Number is { } missing)
                {
                    unread.Add(missing);
                }

                continue;
            }

            if (was.X is null || was.Y is null || now.X is null || now.Y is null)
            {
                if (was.Number is { } unknown)
                {
                    unread.Add(unknown);
                }

                continue;
            }

            if (Math.Abs(was.X.Value - now.X.Value) > ToleranceMm
                || Math.Abs(was.Y.Value - now.Y.Value) > ToleranceMm)
            {
                moved.Add(new ViewAnchorMove(was.Number, was.SourcePath, was.X, now.X, was.Y, now.Y));
            }
        }

        return (moved, unread);
    }

    private static bool SameView(ViewAnchor left, ViewAnchor right) =>
        left.Number == right.Number
        && string.Equals(left.SourcePath, right.SourcePath, StringComparison.OrdinalIgnoreCase);
}
