using System.Globalization;

namespace KompasMcp.Domain.Geometry;

/// <summary>The support an offset sketch was built on, as one line for the client.</summary>
/// <remarks>INVARIANT: the offset carries ONE sign in front of the number, and a zero offset is not
/// shown at all: the hint used to print a literal `+` before a signed value («XZ +-123.2 mm»), which
/// reads as a different number. TEST: SketchPlaneLabelTests.
/// History: docs/decisions/adapter-sketch.md#sketch-plane-label</remarks>
public static class SketchPlaneLabel
{
    /// <summary>Offset as the marker of a signed number: `+5`, `-123.2`, and `0` for a zero offset.</summary>
    public static string Offset(double offsetMm) =>
        offsetMm.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    /// <summary>The plane name and, for a non-zero offset, its signed distance in mm.</summary>
    public static string Describe(string? baseName, double offsetMm)
    {
        var name = (baseName ?? "plane").ToUpperInvariant();
        return Math.Abs(offsetMm) > 1e-9 ? name + " " + Offset(offsetMm) + " mm" : name;
    }
}
