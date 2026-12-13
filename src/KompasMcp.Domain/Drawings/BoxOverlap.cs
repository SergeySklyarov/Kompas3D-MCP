namespace KompasMcp.Domain.Drawings;

/// <summary>Whether two sheet boxes share AREA (touching along an edge is not an overlap).</summary>
/// <remarks>INVARIANT: a box is four numbers — two corner pairs, order irrelevant — so a reading taken from
/// the kernel and a request written by the client compare in the same form. TEST: <c>BoxOverlapTests</c>.
/// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
public static class BoxOverlap
{
    /// <summary>The smallest shared depth that still counts, mm: below it the rectangles only touch.</summary>
    public const double ToleranceMm = 0.05d;

    public static bool Intersects(IReadOnlyList<double>? first, IReadOnlyList<double>? second)
    {
        if (first is not { Count: 4 } || second is not { Count: 4 })
        {
            return false;
        }

        var (aLeft, aRight) = Span(first[0], first[2]);
        var (aBottom, aTop) = Span(first[1], first[3]);
        var (bLeft, bRight) = Span(second[0], second[2]);
        var (bBottom, bTop) = Span(second[1], second[3]);

        var width = Math.Min(aRight, bRight) - Math.Max(aLeft, bLeft);
        var height = Math.Min(aTop, bTop) - Math.Max(aBottom, bBottom);
        return width > ToleranceMm && height > ToleranceMm;
    }

    private static (double Low, double High) Span(double first, double second) =>
        first <= second ? (first, second) : (second, first);
}
