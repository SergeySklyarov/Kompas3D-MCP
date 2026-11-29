using System.Globalization;

namespace KompasMcp.Domain.Geometry;

/// <summary>Where the visibility-unconstrained box lies outside the published one.</summary>
/// <remarks>WHY. A component hidden or excluded from the calculation keeps its body in the component list
/// while the box leaves it out, and a client reads that as a contradiction. DOC:
/// <c>kspart_getgabarit.html</c> — «customizable — TRUE — с учетом настроек видимости, FALSE — без учета»
/// gives the unconstrained box by the same documented route, so the difference is measured, not guessed.
/// INVARIANT: a box that extends by less than the tolerance proves nothing; the tolerance is the one the
/// project uses for a matrix comparison.
/// History: docs/decisions/assembly.md#gabarit-visible-scope</remarks>
public static class GabaritExclusions
{
    /// <summary>Extent below which two boxes are the same box, in millimetres.</summary>
    public const double ToleranceMm = 0.01;

    private static readonly string[] Axes = ["X", "Y", "Z"];

    /// <summary>Per-axis description of every side where the unconstrained box is wider than the
    /// published one, or an empty list when the two boxes are the same.</summary>
    public static IReadOnlyList<string> Outside(
        IReadOnlyList<double>? publishedMin, IReadOnlyList<double>? publishedMax,
        IReadOnlyList<double>? rawMin, IReadOnlyList<double>? rawMax)
    {
        if (publishedMin is not { Count: 3 } || publishedMax is not { Count: 3 }
            || rawMin is not { Count: 3 } || rawMax is not { Count: 3 })
        {
            return Array.Empty<string>();
        }

        var outside = new List<string>();
        for (var axis = 0; axis < 3; axis++)
        {
            if (rawMin[axis] < publishedMin[axis] - ToleranceMm
                || rawMax[axis] > publishedMax[axis] + ToleranceMm)
            {
                outside.Add($"{Axes[axis]}: {Number(rawMin[axis])}..{Number(rawMax[axis])} против "
                            + $"{Number(publishedMin[axis])}..{Number(publishedMax[axis])}");
            }
        }

        return outside;
    }

    /// <summary>A corner as the client reads it: three decimals, and a kernel that answers a corner as
    /// -3e-30 is published as 0, not as "-0".</summary>
    private static string Number(double value) => (Math.Abs(value) < 1e-9 ? 0d : value)
        .ToString("0.###", CultureInfo.InvariantCulture);
}
