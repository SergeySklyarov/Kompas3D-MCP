using KompasMcp.Contracts;

namespace KompasMcp.Domain.Geometry;

/// <summary>The lower-left corner of a rectangle primitive, shared by the sketch writer and the analytic
/// profile so they cannot take different points as the rectangle's origin.</summary>
/// <remarks>INVARIANT: exactly one of <c>start_mm</c> and <c>center_mm</c> defines the corner; both or
/// neither is no corner. <c>center_mm</c> is the centre and the sides are parallel to the sketch axes.
/// History: docs/decisions/adapter-sketch.md#rectangle-center</remarks>
public static class SketchRectangle
{
    /// <summary>The corner in sketch millimetres, or null when the input states no unambiguous corner.</summary>
    public static (double X, double Y)? Corner(SketchEntityDto entity)
    {
        if (entity.StartMm is { Count: >= 2 } start && entity.CenterMm is null)
        {
            return (start[0], start[1]);
        }

        if (entity.StartMm is null
            && entity.CenterMm is { Count: >= 2 } center
            && entity.WidthMm is double width
            && entity.HeightMm is double height)
        {
            return (center[0] - (width / 2d), center[1] - (height / 2d));
        }

        return null;
    }
}
