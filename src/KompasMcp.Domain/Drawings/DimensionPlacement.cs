using System.Globalization;

namespace KompasMcp.Domain.Drawings;

/// <summary>A geometry object of a drawing view, reduced to the shapes a caption can cover.</summary>
/// <remarks>INVARIANT: the box is the object's own gabarit in SHEET millimetres; the optional segment or
/// circle is read through the object's API7 interface and is in SHEET millimetres too. A shape without it
/// is compared by its box only and is named as such. History: docs/decisions/drawings.md#dim-placement</remarks>
public sealed record ViewGeometryShape
{
    /// <summary><c>line</c>, <c>circle</c>, <c>arc</c> or <c>box</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The object's gabarit as <c>{left, bottom, right, top}</c>, sheet mm.</summary>
    public required IReadOnlyList<double> Bounds { get; init; }

    /// <summary>Segment ends <c>{x1, y1, x2, y2}</c>, sheet mm; null for other shapes.</summary>
    public IReadOnlyList<double>? Segment { get; init; }

    /// <summary>Circle or arc centre, sheet mm.</summary>
    public double? CenterX { get; init; }

    /// <summary>See <see cref="CenterX"/>.</summary>
    public double? CenterY { get; init; }

    /// <summary>Circle or arc radius, sheet mm.</summary>
    public double? Radius { get; init; }
}

/// <summary>What one view published about its geometry.</summary>
/// <param name="Complete">Every geometry object's gabarit was read.</param>
/// <param name="Contour">Union of the geometry objects' gabarits as <c>{left, bottom, right, top}</c>, sheet
/// mm; null when the union was not read completely.</param>
/// <param name="Shapes">The readable geometry objects, complete or not.</param>
/// <remarks>INVARIANT: an incomplete contour is null and the caller names the gap; a partial union would look
/// like a smaller part. History: docs/decisions/drawings.md#dim-placement</remarks>
public sealed record ViewGeometryRead(
    bool Complete,
    IReadOnlyList<double>? Contour,
    IReadOnlyList<ViewGeometryShape> Shapes);

/// <summary>A recommended dimension line position in sheet and view millimetres.</summary>
/// <param name="PositionViewMm">The position to write (<c>X3/Y3</c> or the radial shelf), view mm.</param>
/// <param name="PositionSheetMm">The same point on the sheet, sheet mm.</param>
/// <param name="Side">The side of the contour the point lies beyond: «сверху», «слева», …</param>
/// <param name="DistanceFromContourMm">Distance of the line from the contour's outer edge, sheet mm.</param>
public sealed record DimensionPlacementPoint(
    IReadOnlyList<double> PositionViewMm,
    IReadOnlyList<double> PositionSheetMm,
    string Side,
    double DistanceFromContourMm);

/// <summary>A dimension caption that covers view geometry, or a dimension line that lies inside the contour.</summary>
/// <param name="Kind"><c>caption_on_geometry</c> or <c>dimension_line_inside_contour</c>.</param>
/// <param name="Caption">The dimension's caption, or null when it was not read.</param>
/// <param name="DimensionKind"><c>linear</c>, <c>radial</c> or <c>diametral</c>.</param>
/// <param name="GeometryKind"><c>line</c>, <c>circle</c>, <c>arc</c>, <c>box</c> or <c>contour</c>.</param>
/// <param name="CaptionBounds">The caption's or dimension line's box, sheet mm.</param>
/// <param name="GeometryBounds">The covered geometry's box, sheet mm.</param>
/// <param name="Advice">What the client can do, in the words of the dimension's own documented handles.</param>
public sealed record DimensionViewOverlap(
    string Kind,
    string? Caption,
    string DimensionKind,
    int? ViewNumber,
    string GeometryKind,
    IReadOnlyList<double> CaptionBounds,
    IReadOnlyList<double> GeometryBounds,
    double DepthMm,
    string? Advice);

/// <summary>Where a dimension may sit around a view's contour, and what a client's dimension covers.</summary>
/// <remarks>DOC: <c>idrawingcontainer.html</c> and <c>ksapi_idrawingcontainer_getobjects.html</c> — the
/// view's geometry objects; <c>drawingobjecttypeenum.html</c> — which object types are geometry. The
/// diagram's contour is the union of those objects' <c>ksGetObjGabaritRect</c> boxes, so dimensions and
/// inscriptions do not extend it. MEASURED: <c>ILineSegment.X1/Y1/X2/Y2</c>, <c>ICircle.Xc/Yc/Radius</c>,
/// <c>IArc.Xc/Yc/Radius</c> are in view millimetres and scale to the sheet by the view's factor.
/// History: docs/decisions/drawings.md#dim-placement</remarks>
public static class DimensionPlacementRule
{
    /// <summary>Distance of the first dimension line from the contour, sheet mm.</summary>
    /// <remarks>ASSUMPTION: GOST 2.307 requires at least 10 mm between a dimension line and the contour; the
    /// v24 help publishes no such number, so the value is accepted and named. History:
    /// docs/decisions/drawings.md#dim-placement</remarks>
    public const double FirstLineOffsetMm = 10.0d;

    /// <summary>Distance between parallel dimension lines, sheet mm.</summary>
    /// <remarks>ASSUMPTION: GOST 2.307 requires at least 7 mm between parallel dimension lines; the v24
    /// help publishes no such number, so the value is accepted and named. History:
    /// docs/decisions/drawings.md#dim-placement</remarks>
    public const double LevelStepMm = 7.0d;

    /// <summary>A new level stays this far from an existing one, sheet mm.</summary>
    /// <remarks>INVARIANT: a closer level would draw its caption across the neighbour's line; the half-millimetre
    /// margin below the standard step absorbs kernel rounding. History:
    /// docs/decisions/drawings.md#dim-placement</remarks>
    public const double LevelClearanceMm = LevelStepMm - 0.5d;

    /// <summary>A sub-micrometre difference between the two sides is rounding, not a side, sheet mm.</summary>
    /// <remarks>INVARIANT: the same contour can read as 50.8 on one side and 50.80000000000001 on the other;
    /// without this tolerance the tie would pick the bottom and hide the top on every run.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    private const double SideTieEpsilonMm = 1e-6d;

    /// <summary>A line is inside the contour only when every point is at least this far inside, sheet mm.</summary>
    /// <remarks>INVARIANT: a line on the contour edge is measuring it, not covering it; the same tolerance as
    /// the text overlap rule keeps a tangent line from being reported. History:
    /// docs/decisions/drawings.md#dim-placement</remarks>
    public const double ContourToleranceMm = TextOverlapRule.TouchToleranceMm;

    /// <summary>The first free level beyond the contour on the nearest side, for a linear dimension.</summary>
    /// <remarks>INVARIANT: the width of the caption is not included in the offset: the caption lies between
    /// the line and the contour and the 10 mm gap is enough for it. A point that cannot be computed returns
    /// null and the caller names the gap instead of writing a guessed position.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    public static DimensionPlacementPoint? LinearPosition(
        IReadOnlyList<double> contour,
        IReadOnlyList<double> point1Sheet,
        IReadOnlyList<double> point2Sheet,
        IReadOnlyList<IReadOnlyList<double>> existingLinePointsSheet,
        double viewX,
        double viewY,
        double scale)
    {
        if (contour.Count != 4 || point1Sheet.Count < 2 || point2Sheet.Count < 2
            || scale <= 0 || !double.IsFinite(scale))
        {
            return null;
        }

        var dx = point2Sheet[0] - point1Sheet[0];
        var dy = point2Sheet[1] - point1Sheet[1];
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length <= 1e-9)
        {
            return null;
        }

        var alongX = dx / length;
        var alongY = dy / length;
        var normalX = -alongY;
        var normalY = alongX;
        var midX = (point1Sheet[0] + point2Sheet[0]) / 2d;
        var midY = (point1Sheet[1] + point2Sheet[1]) / 2d;
        var midProjection = (midX * normalX) + (midY * normalY);
        var (minProjection, maxProjection) = Project(contour, normalX, normalY);
        var plus = Math.Max(0d, maxProjection - midProjection);
        var minus = Math.Max(0d, midProjection - minProjection);
        var side = minus < plus - SideTieEpsilonMm ? -1d : 1d;
        var outer = side > 0 ? maxProjection : minProjection;
        var levels = new List<double>();
        foreach (var point in existingLinePointsSheet)
        {
            if (point.Count < 2)
            {
                continue;
            }

            var projection = (point[0] * normalX) + (point[1] * normalY);
            var offset = side > 0 ? projection - maxProjection : minProjection - projection;
            if (offset > 0)
            {
                levels.Add(offset);
            }
        }

        double distance = FirstLineOffsetMm;
        while (levels.Any(offset => Math.Abs(offset - distance) < LevelClearanceMm)
               && distance < FirstLineOffsetMm + (200 * LevelStepMm))
        {
            distance += LevelStepMm;
        }

        var candidate = side > 0 ? outer + distance : outer - distance;
        var sheetX = midX + (normalX * (candidate - midProjection));
        var sheetY = midY + (normalY * (candidate - midProjection));
        var outwardX = normalX * side;
        var outwardY = normalY * side;
        return new DimensionPlacementPoint(
            new[] { (sheetX - viewX) / scale, (sheetY - viewY) / scale },
            new[] { sheetX, sheetY },
            SideName(outwardX, outwardY),
            distance);
    }

    /// <summary>The first free shelf beyond the contour, for a radial dimension.</summary>
    /// <remarks>INVARIANT: <paramref name="towardsSheet"/> is the direction of the measured arc point when
    /// the client gave one; otherwise the nearest contour side is used. With no readable direction the
    /// caller gets null rather than a guess. History: docs/decisions/drawings.md#dim-placement</remarks>
    public static DimensionPlacementPoint? RadialPosition(
        IReadOnlyList<double> contour,
        IReadOnlyList<double> centreSheet,
        IReadOnlyList<double>? towardsSheet,
        IReadOnlyList<IReadOnlyList<double>> existingShelvesSheet,
        double viewX,
        double viewY,
        double scale,
        double extraOffsetMm = 0)
    {
        if (contour.Count != 4 || centreSheet.Count < 2 || scale <= 0 || !double.IsFinite(scale))
        {
            return null;
        }

        var (left, bottom, right, top) = Box(contour);
        double dirX;
        double dirY;
        if (towardsSheet is { Count: >= 2 })
        {
            dirX = towardsSheet[0] - centreSheet[0];
            dirY = towardsSheet[1] - centreSheet[1];
        }
        else
        {
            var candidates = new[]
            {
                (X: 1d, Y: 0d, Distance: right - centreSheet[0]),
                (X: -1d, Y: 0d, Distance: centreSheet[0] - left),
                (X: 0d, Y: 1d, Distance: top - centreSheet[1]),
                (X: 0d, Y: -1d, Distance: centreSheet[1] - bottom),
            };
            var nearest = candidates.Where(candidate => candidate.Distance > 0)
                .OrderBy(candidate => candidate.Distance)
                .FirstOrDefault();
            if (nearest == default)
            {
                dirX = ((left + right) / 2d) - centreSheet[0];
                dirY = ((bottom + top) / 2d) - centreSheet[1];
                if (Math.Abs(dirX) <= 1e-9 && Math.Abs(dirY) <= 1e-9)
                {
                    dirX = 1d;
                }
            }
            else
            {
                dirX = nearest.X;
                dirY = nearest.Y;
            }
        }

        var length = Math.Sqrt((dirX * dirX) + (dirY * dirY));
        if (length <= 1e-9)
        {
            return null;
        }

        dirX /= length;
        dirY /= length;
        var centreProjection = (centreSheet[0] * dirX) + (centreSheet[1] * dirY);
        var (_, outer) = Project(contour, dirX, dirY);
        var start = Math.Max(outer, centreProjection);
        var levels = new List<double>();
        foreach (var shelf in existingShelvesSheet)
        {
            if (shelf.Count < 2)
            {
                continue;
            }

            var projection = (shelf[0] * dirX) + (shelf[1] * dirY);
            var offset = projection - outer;
            if (offset > 0)
            {
                levels.Add(offset);
            }
        }

        double distance = FirstLineOffsetMm + Math.Max(0d, extraOffsetMm);
        while (levels.Any(offset => Math.Abs(offset - distance) < LevelClearanceMm)
               && distance < FirstLineOffsetMm + extraOffsetMm + (200 * LevelStepMm))
        {
            distance += LevelStepMm;
        }

        var target = start + distance;
        var sheetX = centreSheet[0] + (dirX * (target - centreProjection));
        var sheetY = centreSheet[1] + (dirY * (target - centreProjection));
        return new DimensionPlacementPoint(
            new[] { (sheetX - viewX) / scale, (sheetY - viewY) / scale },
            new[] { sheetX, sheetY },
            SideName(dirX, dirY),
            distance);
    }

    /// <summary>Every geometry object a dimension caption covers, deepest box first.</summary>
    /// <remarks>INVARIANT: a segment, circle or arc is tested against the caption's OWN oriented box; other
    /// objects are tested by their gabarit and named <c>box</c>. An arc is tested as its full circle (a
    /// named limit); a caption wholly inside a circle does not touch the circle's line.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    public static IReadOnlyList<DimensionViewOverlap> CaptionOnGeometry(
        SheetText caption, IReadOnlyList<ViewGeometryShape> shapes)
    {
        var hits = new List<DimensionViewOverlap>();
        foreach (var shape in shapes)
        {
            if (!Hits(caption, shape))
            {
                continue;
            }

            var box = SheetText.FromGabarit("geometry", "geometry", caption.ViewNumber, shape.Bounds);
            var depth = TextOverlapRule.Depth(caption, box) ?? 0d;
            hits.Add(new DimensionViewOverlap(
                "caption_on_geometry",
                caption.Label,
                caption.Kind,
                caption.ViewNumber,
                shape.Kind,
                caption.Bounds(),
                Normalized(shape.Bounds),
                Math.Round(Math.Max(0d, depth), 3),
                DimensionCaptionAdvice.For(caption.Kind)));
        }

        return hits.OrderByDescending(hit => hit.DepthMm).ToList();
    }

    /// <summary>The dimension line as a box when it lies inside the contour, else null.</summary>
    /// <remarks>INVARIANT: only a line with a documented writable position (<c>linear</c> through X3/Y3,
    /// <c>radial</c> through the shelf) is reported; a diametral dimension has no such member and is left to
    /// the caption check. A line on the contour edge measures it and is not reported.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    public static DimensionViewOverlap? LineInsideContour(
        SheetText caption, IReadOnlyList<double> contour)
    {
        if (caption.Kind != DimensionTextKind.Linear && caption.Kind != "radial")
        {
            return null;
        }

        if (caption.ViewX is not { } viewX || caption.ViewY is not { } viewY
            || caption.ViewScale is not { } scale || scale <= 0
            || caption.LinePointViewMm is not { Count: >= 2 } linePoint
            || caption.Point1ViewMm is not { Count: >= 2 } first)
        {
            return null;
        }

        var (left, bottom, right, top) = Box(contour);
        var lineX = position(linePoint[0], viewX, scale);
        var lineY = position(linePoint[1], viewY, scale);
        var firstX = position(first[0], viewX, scale);
        var firstY = position(first[1], viewY, scale);
        bool Inside(double x, double y) => x > left + ContourToleranceMm && x < right - ContourToleranceMm
            && y > bottom + ContourToleranceMm && y < top - ContourToleranceMm;

        double endX;
        double endY;
        double startX;
        double startY;
        if (caption.Kind == DimensionTextKind.Linear)
        {
            if (caption.Point2ViewMm is not { Count: >= 2 } second)
            {
                return null;
            }

            var secondX = position(second[0], viewX, scale);
            var secondY = position(second[1], viewY, scale);
            var dx = secondX - firstX;
            var dy = secondY - firstY;
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length <= 1e-9)
            {
                return null;
            }

            dx /= length;
            dy /= length;
            var t1 = ((firstX - lineX) * dx) + ((firstY - lineY) * dy);
            var t2 = ((secondX - lineX) * dx) + ((secondY - lineY) * dy);
            startX = lineX + (t1 * dx);
            startY = lineY + (t1 * dy);
            endX = lineX + (t2 * dx);
            endY = lineY + (t2 * dy);
            if (!Inside(startX, startY) || !Inside(endX, endY))
            {
                return null;
            }
        }
        else
        {
            if (!Inside(lineX, lineY))
            {
                return null;
            }

            startX = firstX;
            startY = firstY;
            endX = lineX;
            endY = lineY;
        }

        var segment = new[] { startX, startY, endX, endY };
        var bounds = BoundsOf(segment);
        var contourBox = SheetText.FromGabarit("контур вида", "contour", caption.ViewNumber, contour);
        var lineBox = SheetText.FromGabarit(caption.Label, "dimension_line", caption.ViewNumber, bounds);
        var depth = TextOverlapRule.Depth(lineBox, contourBox) ?? 0d;
        return new DimensionViewOverlap(
            "dimension_line_inside_contour",
            caption.Label,
            caption.Kind,
            caption.ViewNumber,
            "contour",
            bounds,
            Normalized(contour),
            Math.Round(Math.Max(0d, depth), 3),
            DimensionCaptionAdvice.For(caption.Kind));
    }

    /// <summary>The side and a concrete position a caption or line can be moved to, or the type's own advice.</summary>
    /// <remarks>INVARIANT: only the documented handle is named: <c>position</c> for linear and radial;
    /// <c>diametral</c> has no position and gets its LIMIT advice instead of an invented angle.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    public static string AdviceFor(SheetText caption, IReadOnlyList<double>? contour)
    {
        if (contour is null || caption.ViewX is not { } viewX || caption.ViewY is not { } viewY
            || caption.ViewScale is not { } scale || scale <= 0)
        {
            return DimensionCaptionAdvice.For(caption.Kind);
        }

        if (caption.Kind == DimensionTextKind.Linear
            && caption.Point1ViewMm is { Count: >= 2 } p1 && caption.Point2ViewMm is { Count: >= 2 } p2)
        {
            var point = LinearPosition(
                contour, Sheet(p1, viewX, viewY, scale), Sheet(p2, viewX, viewY, scale),
                Array.Empty<IReadOnlyList<double>>(), viewX, viewY, scale);
            return point is null
                ? DimensionCaptionAdvice.For(caption.Kind)
                : Describe(point, "position (X3/Y3)");
        }

        if (caption.Kind == "radial" && caption.Point1ViewMm is { Count: >= 2 } centre
            && caption.LinePointViewMm is { Count: >= 2 } shelf)
        {
            var point = RadialPosition(
                contour, Sheet(centre, viewX, viewY, scale), Sheet(shelf, viewX, viewY, scale),
                Array.Empty<IReadOnlyList<double>>(), viewX, viewY, scale);
            return point is null
                ? DimensionCaptionAdvice.For(caption.Kind)
                : Describe(point, "position (полка ShelfX/ShelfY)");
        }

        return DimensionCaptionAdvice.For(caption.Kind);
    }

    private static string Describe(DimensionPlacementPoint point, string field) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "Сторона: {0}; расстояние от контура: {1:F1} мм листа; вынесите {2} на [{3:F3}, {4:F3}] мм вида.",
            point.Side,
            point.DistanceFromContourMm,
            field,
            point.PositionViewMm[0],
            point.PositionViewMm[1]);

    private static IReadOnlyList<double> Sheet(
        IReadOnlyList<double> point, double viewX, double viewY, double scale) =>
        new[] { viewX + (point[0] * scale), viewY + (point[1] * scale) };

    /// <summary>The side word for an outward direction, combining two cardinal words when both matter.</summary>
    public static string SideName(double outwardX, double outwardY)
    {
        var vertical = Math.Abs(outwardY) > 0.3 ? (outwardY > 0 ? "сверху" : "снизу") : null;
        var horizontal = Math.Abs(outwardX) > 0.3 ? (outwardX > 0 ? "справа" : "слева") : null;
        if (vertical is not null && horizontal is not null)
        {
            return vertical + "-" + horizontal;
        }

        return vertical ?? horizontal ?? "снаружи";
    }

    private static double position(double view, double anchor, double scale) => anchor + (view * scale);

    private static bool Hits(SheetText caption, ViewGeometryShape shape)
    {
        if (shape.Kind == "line" && shape.Segment is { Count: 4 } segment)
        {
            return SegmentHits(caption, segment[0], segment[1], segment[2], segment[3]);
        }

        if (shape.Kind is "circle" or "arc" && shape.CenterX is { } cx && shape.CenterY is { } cy
            && shape.Radius is > 0 and { } radius)
        {
            return CircleHits(caption, cx, cy, radius);
        }

        var box = SheetText.FromGabarit("geometry", "geometry", caption.ViewNumber, shape.Bounds);
        return TextOverlapRule.Depth(caption, box) is not null;
    }

    private static bool SegmentHits(SheetText caption, double x1, double y1, double x2, double y2)
    {
        var (startX, startY) = Local(caption, x1, y1);
        var (endX, endY) = Local(caption, x2, y2);
        var alongMin = caption.AlongStartMm;
        var alongMax = caption.AlongStartMm + caption.LengthMm;
        var acrossMin = caption.AcrossNearMm;
        var acrossMax = caption.AcrossNearMm + caption.HeightMm;
        var t0 = 0d;
        var t1 = 1d;
        var dx = endX - startX;
        var dy = endY - startY;
        return Clip(-dx, startX - alongMin, ref t0, ref t1)
            && Clip(dx, alongMax - startX, ref t0, ref t1)
            && Clip(-dy, startY - acrossMin, ref t0, ref t1)
            && Clip(dy, acrossMax - startY, ref t0, ref t1);
    }

    private static bool Clip(double p, double q, ref double t0, ref double t1)
    {
        if (Math.Abs(p) <= 1e-12)
        {
            return q >= 0;
        }

        var r = q / p;
        if (p < 0)
        {
            if (r > t1)
            {
                return false;
            }

            if (r > t0)
            {
                t0 = r;
            }
        }
        else
        {
            if (r < t0)
            {
                return false;
            }

            if (r < t1)
            {
                t1 = r;
            }
        }

        return true;
    }

    private static bool CircleHits(SheetText caption, double cx, double cy, double radius)
    {
        var (localX, localY) = Local(caption, cx, cy);
        var alongMin = caption.AlongStartMm;
        var alongMax = caption.AlongStartMm + caption.LengthMm;
        var acrossMin = caption.AcrossNearMm;
        var acrossMax = caption.AcrossNearMm + caption.HeightMm;
        var dx = Math.Max(Math.Max(alongMin - localX, 0d), localX - alongMax);
        var dy = Math.Max(Math.Max(acrossMin - localY, 0d), localY - acrossMax);
        var nearest = Math.Sqrt((dx * dx) + (dy * dy));
        var farX = Math.Max(Math.Abs(localX - alongMin), Math.Abs(localX - alongMax));
        var farY = Math.Max(Math.Abs(localY - acrossMin), Math.Abs(localY - acrossMax));
        var farthest = Math.Sqrt((farX * farX) + (farY * farY));
        return nearest <= radius && radius <= farthest;
    }

    private static (double X, double Y) Local(SheetText caption, double x, double y) =>
        ((x * caption.AlongX) + (y * caption.AlongY),
            (x * -caption.AlongY) + (y * caption.AlongX));

    private static (double Left, double Bottom, double Right, double Top) Box(IReadOnlyList<double> bounds) =>
        (Math.Min(bounds[0], bounds[2]), Math.Min(bounds[1], bounds[3]),
            Math.Max(bounds[0], bounds[2]), Math.Max(bounds[1], bounds[3]));

    private static (double Min, double Max) Project(IReadOnlyList<double> bounds, double x, double y)
    {
        var (left, bottom, right, top) = Box(bounds);
        var values = new[]
        {
            (left * x) + (bottom * y),
            (left * x) + (top * y),
            (right * x) + (bottom * y),
            (right * x) + (top * y),
        };
        return (values.Min(), values.Max());
    }

    private static IReadOnlyList<double> Normalized(IReadOnlyList<double> bounds)
    {
        var (left, bottom, right, top) = Box(bounds);
        return new[] { left, bottom, right, top };
    }

    private static IReadOnlyList<double> BoundsOf(IReadOnlyList<double> segment)
    {
        var left = Math.Min(segment[0], segment[2]);
        var bottom = Math.Min(segment[1], segment[3]);
        var right = Math.Max(segment[0], segment[2]);
        var top = Math.Max(segment[1], segment[3]);
        return new[] { left, bottom, right, top };
    }
}
