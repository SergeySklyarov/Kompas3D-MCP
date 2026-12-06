using KompasMcp.Contracts;

namespace KompasMcp.Domain.Geometry;

/// <summary>What the change of ONE body's box after material was added proves about where that material went.</summary>
/// <remarks>DOC: <c>ksbody_getgabarit.html</c> — «GetGabarit - Получить габарит тела», the documented per-body
/// route: two corners of the body's box, in millimetres. <c>kspart_getgabarit.html</c> is the DOCUMENT box and
/// is answered by whichever body spans the most. MEASURED: a rib added INSIDE a loft body left the document box
/// still (another body already spanned z 0..120) while the correct operation added 2400 mm3.
/// INVARIANT: a still box is a FAILURE only where the material could not lie inside the body, i.e. in a part
/// with ONE body; with several bodies the check is inapplicable, and an inapplicable check is never passed.
/// LIMIT: the box is conservative for trimmed analytic surfaces, so "grew" names the extent, not the surface.
/// History: docs/decisions/ribs.md#bounds-body</remarks>
public static class BodyBoxGrowth
{
    /// <summary>The corner movement below which two reads are the same reading, in mm.</summary>
    private const double ToleranceMm = 1e-6;

    private static readonly string[] AxisNames = { "x", "y", "z" };

    /// <summary>How the compared box changed between the two reads.</summary>
    public enum Verdict
    {
        /// <summary>Grew on at least one axis and shrank on none — the material went outside the body.</summary>
        Grew,

        /// <summary>The same box on every axis: says nothing about material placed INSIDE the body.</summary>
        Still,

        /// <summary>At least one axis moved inward — the material is not where the caller asked for it.</summary>
        Shrank,

        /// <summary>A box was not read, or was the kernel's "no box" service value: nothing is claimed.</summary>
        NotRead,
    }

    /// <summary>The verdict, with the axes that grew and that shrank named for <c>observed</c>.</summary>
    public static Verdict Compare(
        BoundingBoxDto? before,
        BoundingBoxDto? after,
        out List<string> grown,
        out List<string> shrunk)
    {
        grown = new List<string>();
        shrunk = new List<string>();
        if (!TryCorners(before, out var minBefore, out var maxBefore)
            || !TryCorners(after, out var minAfter, out var maxAfter))
        {
            return Verdict.NotRead;
        }

        for (var axis = 0; axis < 3; axis++)
        {
            var inward = minBefore[axis] - minAfter[axis];
            var outward = maxAfter[axis] - maxBefore[axis];
            var grewLow = inward > ToleranceMm;
            var grewHigh = outward > ToleranceMm;
            if (grewLow || grewHigh)
            {
                grown.Add(AxisNames[axis] + (grewLow ? " min" : string.Empty)
                    + (grewHigh ? " max" : string.Empty));
            }

            if (inward < -ToleranceMm || outward < -ToleranceMm)
            {
                shrunk.Add(AxisNames[axis]);
            }
        }

        if (shrunk.Count > 0)
        {
            return Verdict.Shrank;
        }

        return grown.Count > 0 ? Verdict.Grew : Verdict.Still;
    }

    /// <summary>Whether a box that did not move is a FAILURE of the operation.</summary>
    /// <remarks>INVARIANT: with one body the material is attached to it, so a still box means the material
    /// stayed inside the old box; with several bodies the kernel may have put it inside the addressed body,
    /// where no box witnesses it — the honest answer there is "inapplicable", not "failed" and not "passed".</remarks>
    public static bool StillBoxIsFailure(int bodiesBefore) => bodiesBefore <= 1;

    private static bool TryCorners(BoundingBoxDto? box, out double[] min, out double[] max)
    {
        min = Array.Empty<double>();
        max = Array.Empty<double>();
        return box?.MinMm is { Count: >= 3 } low
            && box.MaxMm is { Count: >= 3 } high
            && ModelBox.TryNormalise(low[0], low[1], low[2], high[0], high[1], high[2], out min, out max);
    }
}
