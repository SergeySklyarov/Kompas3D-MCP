using System.Globalization;

namespace KompasMcp.Domain.Drawings;

/// <summary>Where the technical-requirements block sits on its sheet, from the four numbers the kernel
/// reports for the block and for the sheet's free area.</summary>
/// <remarks>DOC: <c>itechnicaldemand_blocksgabarits.html</c> — <c>BlocksGabarits</c> is the block's
/// gabarits; <c>ilayoutsheet_getplaceinsideframes.html</c> — <c>GetPlaceInsideFrames(Left, Top, Right,
/// Bottom)</c> is «свободное место внутри рамок», Left/Top being the upper-left point. MEASURED: the
/// four numbers are two corner pairs — {0,2} is X and {1,3} is Y. INVARIANT: only numbers go in, so a
/// substituted reading exercises every branch.
/// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
public static class DemandBlockPlacement
{
    /// <summary>Half a tenth of a millimetre: a block touching the frame is not "outside the sheet".
    /// The kernel returns gabarits and frames as doubles, so an exact comparison would refuse a block
    /// that sits exactly on the frame because of floating-point noise.</summary>
    public const double ToleranceMm = 0.05d;

    /// <summary>The ONE box of every block: four numbers per block, low/high corner pairs merged.</summary>
    /// <remarks>MEASURED: a technical-requirements text long enough to fill the free area is laid out as
    /// SEVERAL blocks (the read-only <c>BlocksStartLineNumbers</c> counts them) and
    /// <c>ITechnicalDemand.BlocksGabarits</c> then returns FOUR numbers per block: a six-line text and an
    /// eighteen-line text both answered eight doubles for two blocks. INVARIANT: the union is not a
    /// replacement for the block list in `observed` — a box outside the union is named, never assumed.
    /// A count that is not a whole number of four-number boxes is <c>null</c>, not a guess.
    /// TEST: DemandBlockPlacementTests. History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    public static double[]? Union(IReadOnlyList<double>? gabarits)
    {
        if (gabarits is not { Count: > 0 } || gabarits.Count % 4 != 0)
        {
            return null;
        }

        var left = double.MaxValue;
        var right = double.MinValue;
        var bottom = double.MaxValue;
        var top = double.MinValue;
        for (var index = 0; index + 3 < gabarits.Count; index += 4)
        {
            var (blockLeft, blockRight) = Span(gabarits[index], gabarits[index + 2]);
            var (blockBottom, blockTop) = Span(gabarits[index + 1], gabarits[index + 3]);
            left = Math.Min(left, blockLeft);
            right = Math.Max(right, blockRight);
            bottom = Math.Min(bottom, blockBottom);
            top = Math.Max(top, blockTop);
        }

        return [left, bottom, right, top];
    }

    /// <summary>How many four-number boxes the array carries; <c>null</c> for a partial box.</summary>
    public static int? BlockCount(IReadOnlyList<double>? gabarits) =>
        gabarits is { Count: > 0 } && gabarits.Count % 4 == 0 ? gabarits.Count / 4 : null;

    /// <summary>Every block's own box on one line, so a union never hides which block left the sheet.</summary>
    public static string DescribeBlocks(IReadOnlyList<double> gabarits)
    {
        var parts = new List<string>();
        for (var index = 0; index + 3 < gabarits.Count; index += 4)
        {
            var (left, right) = Span(gabarits[index], gabarits[index + 2]);
            var (bottom, top) = Span(gabarits[index + 1], gabarits[index + 3]);
            parts.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: x[{1:F1}..{2:F1}] y[{3:F1}..{4:F1}]", parts.Count + 1, left, right, bottom, top));
        }

        return string.Join("; ", parts);
    }

    /// <summary>Whether the block lies inside the sheet's free area. <c>null</c> means one of the two
    /// readings did not carry four numbers — a NAMED gap, never "outside the sheet".</summary>
    public static bool? WithinSheet(IReadOnlyList<double>? gabarits, IReadOnlyList<double>? frames)
    {
        if (gabarits is not { Count: 4 } || frames is not { Count: 4 })
        {
            return null;
        }

        var (blockLeft, blockRight) = Span(gabarits[0], gabarits[2]);
        var (blockBottom, blockTop) = Span(gabarits[1], gabarits[3]);
        var (frameLeft, frameRight) = Span(frames[0], frames[2]);
        var (frameBottom, frameTop) = Span(frames[1], frames[3]);

        return blockLeft >= frameLeft - ToleranceMm
            && blockRight <= frameRight + ToleranceMm
            && blockBottom >= frameBottom - ToleranceMm
            && blockTop <= frameTop + ToleranceMm;
    }

    /// <summary>The bounds as one line for the client, in sheet mm; <paramref name="what"/> names what
    /// was measured («блок» for the technical-requirements block, «вид» for a drawing view).</summary>
    public static string Describe(
        IReadOnlyList<double> gabarits, IReadOnlyList<double> frames, string what = "блок")
    {
        var (blockLeft, blockRight) = Span(gabarits[0], gabarits[2]);
        var (blockBottom, blockTop) = Span(gabarits[1], gabarits[3]);
        var (frameLeft, frameRight) = Span(frames[0], frames[2]);
        var (frameBottom, frameTop) = Span(frames[1], frames[3]);

        return string.Format(
            CultureInfo.InvariantCulture,
            "{8} x[{0:F1}..{1:F1}] y[{2:F1}..{3:F1}], лист x[{4:F1}..{5:F1}] y[{6:F1}..{7:F1}]",
            blockLeft, blockRight, blockBottom, blockTop,
            frameLeft, frameRight, frameBottom, frameTop, what);
    }

    /// <summary>The block's gabarits for the client, naming what the four numbers are NOT: the drawn
    /// text's bounds.</summary>
    /// <remarks>MEASURED: the kernel can report an auto-placed block with the FULL height of the free
    /// area while the text is drawn at the block's bottom edge, so the numbers were read as the text's
    /// bounds. DOC: <c>itext_str.html</c> is the text's only published member, so the text's own bounds
    /// are named as not read, never guessed. History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    public static string DescribeDemand(IReadOnlyList<double> gabarits, IReadOnlyList<double> frames) =>
        Describe(gabarits, frames)
        + "; это габарит блока (BlocksGabarits), а не границы нарисованного текста: ядро может отдать его "
        + "равным всему свободному месту листа, тогда как текст стоит у нижней границы блока; границы "
        + "самого текста не читаются документированным маршрутом";

    /// <summary>The four numbers that put the block ABOVE the title block: the free area's bottom-left
    /// corner, with the block's own size clamped to the free area (the text is drawn at the block's
    /// bottom, so the bottom edge is what must sit above the stamp).</summary>
    /// <remarks>MEASURED: the kernel's auto-placed block can be reported with the FULL height of the frame
    /// (y[21..278] on free y[60..278]) while its two lines are drawn at its bottom edge — that is the
    /// customer's block lying over the stamp. Clamping the height to the free area puts the text back inside.
    /// History: docs/decisions/drawings.md#technical-demand-refusal</remarks>
    public static double[] FitAboveStamp(IReadOnlyList<double> gabarits, IReadOnlyList<double> frames)
    {
        var (blockLeft, blockRight) = Span(gabarits[0], gabarits[2]);
        var (blockBottom, blockTop) = Span(gabarits[1], gabarits[3]);
        var (frameLeft, frameRight) = Span(frames[0], frames[2]);
        var (frameBottom, frameTop) = Span(frames[1], frames[3]);

        var width = Math.Min(blockRight - blockLeft, frameRight - frameLeft);
        var height = Math.Min(blockTop - blockBottom, frameTop - frameBottom);
        return new[] { frameLeft, frameBottom, frameLeft + width, frameBottom + height };
    }

    private static (double Low, double High) Span(double first, double second) =>
        first <= second ? (first, second) : (second, first);
}
