namespace KompasMcp.Domain.Drawings;

/// <summary>A drawing inscription placed on the sheet: its own oriented box in sheet millimetres.</summary>
/// <remarks>INVARIANT: the box is the TEXT's border, not the whole object — a dimension's extension and
/// dimension lines are NOT part of it, because nested dimensions cross those lines lawfully.
/// History: docs/decisions/drawings.md#text-overlap</remarks>
public sealed record SheetText
{
    /// <summary>The inscription as the client knows it: the number a dimension shows, or the text.</summary>
    public required string Label { get; init; }

    /// <summary>linear | radial | diametral | designation | text | technical_demand.</summary>
    public required string Kind { get; init; }

    /// <summary>Number of the view the inscription belongs to; null for a sheet-wide block.</summary>
    public int? ViewNumber { get; init; }

    /// <summary>The reading direction of the text: a unit vector in sheet coordinates.</summary>
    public required double AlongX { get; init; }

    /// <summary>See <see cref="AlongX"/>.</summary>
    public required double AlongY { get; init; }

    /// <summary>Coordinate of the box edge the text starts at, along the reading direction.</summary>
    public required double AlongStartMm { get; init; }

    /// <summary>Coordinate of the box edge nearest the dimension line, across the reading direction.</summary>
    public required double AcrossNearMm { get; init; }

    /// <summary>Extent along the reading direction.</summary>
    public required double LengthMm { get; init; }

    /// <summary>Extent across the reading direction.</summary>
    public required double HeightMm { get; init; }

    /// <summary>Anchor X of the view when the box was placed from view millimetres.</summary>
    public double? ViewX { get; init; }

    /// <summary>See <see cref="ViewX"/>.</summary>
    public double? ViewY { get; init; }

    /// <summary>The view scale; a dimension keeps its points in view millimetres.</summary>
    public double? ViewScale { get; init; }

    /// <summary>The dimension line's handle in VIEW mm: X3/Y3 or the radial shelf; null when not readable.</summary>
    public IReadOnlyList<double>? LinePointViewMm { get; init; }

    /// <summary>First attachment point in VIEW mm (linear) or the centre (radial/diametral).</summary>
    public IReadOnlyList<double>? Point1ViewMm { get; init; }

    /// <summary>Second attachment point in VIEW mm (linear only).</summary>
    public IReadOnlyList<double>? Point2ViewMm { get; init; }

    /// <summary>The four corners in sheet millimetres, walking around the box.</summary>
    public IReadOnlyList<double> Corners()
    {
        var normalX = -AlongY;
        var normalY = AlongX;
        var alongEnd = AlongStartMm + LengthMm;
        var acrossFar = AcrossNearMm + HeightMm;
        return
        [
            (AlongStartMm * AlongX) + (AcrossNearMm * normalX),
            (AlongStartMm * AlongY) + (AcrossNearMm * normalY),
            (alongEnd * AlongX) + (AcrossNearMm * normalX),
            (alongEnd * AlongY) + (AcrossNearMm * normalY),
            (alongEnd * AlongX) + (acrossFar * normalX),
            (alongEnd * AlongY) + (acrossFar * normalY),
            (AlongStartMm * AlongX) + (acrossFar * normalX),
            (AlongStartMm * AlongY) + (acrossFar * normalY),
        ];
    }

    /// <summary>The axis-aligned bounds <c>{left, bottom, right, top}</c> for a client-facing answer.</summary>
    public IReadOnlyList<double> Bounds()
    {
        var corners = Corners();
        double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
        for (var index = 0; index + 1 < corners.Count; index += 2)
        {
            left = Math.Min(left, corners[index]);
            right = Math.Max(right, corners[index]);
            bottom = Math.Min(bottom, corners[index + 1]);
            top = Math.Max(top, corners[index + 1]);
        }

        return [left, bottom, right, top];
    }

    /// <summary>A horizontal box from the four numbers a gabarit is published as
    /// (<c>{x0, y0, x1, y1}</c> in either corner order).</summary>
    /// <remarks>INVARIANT: the pair order is decided by comparison, because a kernel that swaps the corners
    /// must still produce the same box. History: docs/decisions/drawings.md#text-overlap</remarks>
    public static SheetText FromGabarit(string label, string kind, int? viewNumber, IReadOnlyList<double> gabarit)
    {
        var left = Math.Min(gabarit[0], gabarit[2]);
        var right = Math.Max(gabarit[0], gabarit[2]);
        var bottom = Math.Min(gabarit[1], gabarit[3]);
        var top = Math.Max(gabarit[1], gabarit[3]);
        return new SheetText
        {
            Label = label,
            Kind = kind,
            ViewNumber = viewNumber,
            AlongX = 1d,
            AlongY = 0d,
            AlongStartMm = left,
            AcrossNearMm = bottom,
            LengthMm = right - left,
            HeightMm = top - bottom,
        };
    }
}

/// <summary>Two inscriptions whose boxes intersect, with the depth of the intersection.</summary>
public sealed record TextOverlap(SheetText First, SheetText Second, double DepthMm);

/// <summary>Where a dimension's caption sits, from the members the help publishes, and which boxes collide.</summary>
/// <remarks>DOC: <c>idimensiontext_width.html</c>/<c>_height.html</c> — «Ширина/Высота размерной
/// надписи, мм», read-only; <c>ilinedimension_props.html</c> — <c>X1…Y3</c>, X3/Y3 being «положение
/// размерной линии»; <c>iradialdimension_props.html</c>/<c>idiametraldimension_props.html</c> — centre and
/// radius. MEASURED: no documented member returns the caption's RECTANGLE, so the box is placed from those
/// members and named <c>estimated</c>; the offsets are measured. History:
/// docs/decisions/drawings.md#text-overlap</remarks>
public static class TextOverlapRule
{
    /// <summary>Gap between the dimension line and the caption's line box, sheet mm.</summary>
    /// <remarks>MEASURED: on every linear dimension of the acceptance drawing the object's gabarit ends
    /// exactly <c>1.0 + height</c> from the dimension line, measured in the text's own up direction.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public const double TextGapMm = 1.0d;

    /// <summary>Half of the empty margin a line box carries above and below the drawn glyphs, mm.</summary>
    /// <remarks>MEASURED: the published caption height is 7.3819 mm while the DXF the same kernel writes puts
    /// the glyphs at 5.0 mm — 1.19 mm of lead above and below. Comparing line boxes instead of glyphs
    /// reports two captions 6 mm apart as overlapping when they visibly are not.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public const double LineBoxPaddingMm = 1.19d;

    /// <summary>Near edge of a caption without a shelf from its measured centre, sheet mm.</summary>
    /// <remarks>MEASURED (DXF): for radii 2.38, 10, 44.45 and 50.8 the 5 mm glyphs' lower edge is
    /// 2.5875 mm from the centre and their top is 7.5875 mm; the offset does not depend on the radius.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    public const double NoShelfLeadMm = 2.5875d;

    /// <summary>Inset from the far end of a shelf to the caption's line box, sheet mm.</summary>
    /// <remarks>MEASURED: a caption that sits on a shelf starts 2.0 mm short of the shelf's far end.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public const double ShelfInsetMm = 2.0d;

    /// <summary>An intersection shallower than this counts as touching, not as a collision, sheet mm.</summary>
    /// <remarks>INVARIANT: the estimate cannot be finer than this — a caption's position across the dimension
    /// line is known to within half of <see cref="LineBoxPaddingMm"/>, because the published height is the
    /// line box and the glyphs sit inside it. A threshold below that would report float noise as a defect.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public const double TouchToleranceMm = 0.5d;

    /// <summary>The box a dimension caption occupies, or <c>null</c> when the read carried no usable size.</summary>
    /// <remarks>INVARIANT: a caption without a published size is NOT placed — a guessed size would invent
    /// overlaps. INVARIANT: the reading direction is snapped to the text's own frame (to the right, else
    /// upwards), the two ways a drawing writes; an upside-down caption does not exist, so that sign is
    /// decided, not measured. TEST: TextOverlapRuleTests.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public static SheetText? PlaceCaption(DimensionTextInput input)
    {
        if (input.WidthMm is not > 0 || input.HeightMm is not > 0)
        {
            return null;
        }

        var drawnHeight = Math.Max(input.HeightMm - (2 * LineBoxPaddingMm), input.HeightMm * 0.5d);
        var near = TextGapMm + (input.HeightMm > drawnHeight ? LineBoxPaddingMm : 0);

        if (input.Kind == DimensionTextKind.Linear)
        {
            if (input.X1 is not { } x1 || input.Y1 is not { } y1
                || input.X2 is not { } x2 || input.Y2 is not { } y2
                || input.X3 is not { } x3 || input.Y3 is not { } y3)
            {
                return null;
            }

            var (ux, uy) = Reading(x2 - x1, y2 - y1);
            var startX = input.ViewX + (x3 * input.ViewScale);
            var startY = input.ViewY + (y3 * input.ViewScale);
            return new SheetText
            {
                Label = input.Label,
                Kind = input.Kind,
                ViewNumber = input.ViewNumber,
                AlongX = ux,
                AlongY = uy,
                AlongStartMm = (startX * ux) + (startY * uy),
                AcrossNearMm = (startX * -uy) + (startY * ux) + near,
                LengthMm = input.WidthMm,
                HeightMm = drawnHeight,
                ViewX = input.ViewX,
                ViewY = input.ViewY,
                ViewScale = input.ViewScale,
                LinePointViewMm = new[] { x3, y3 },
                Point1ViewMm = new[] { x1, y1 },
                Point2ViewMm = new[] { x2, y2 },
            };
        }

        if (input.Shelf0 is { Count: 2 } far && input.Shelf1 is { Count: 2 } nearShelf)
        {
            // The caption lies ON the shelf, so the shelf's own direction is the reading direction and the
            // caption starts at its far end, inset by the measured margin.
            var (ux, uy) = Reading(far[0] - nearShelf[0], far[1] - nearShelf[1]);
            var towardsFar = ((far[0] - nearShelf[0]) * ux) + ((far[1] - nearShelf[1]) * uy);
            var along = (far[0] * ux) + (far[1] * uy);
            return new SheetText
            {
                Label = input.Label,
                Kind = input.Kind,
                ViewNumber = input.ViewNumber,
                AlongX = ux,
                AlongY = uy,
                AlongStartMm = towardsFar > 0 ? along - ShelfInsetMm - input.WidthMm : along + ShelfInsetMm,
                AcrossNearMm = (far[0] * -uy) + (far[1] * ux) + near,
                LengthMm = input.WidthMm,
                HeightMm = drawnHeight,
                ViewX = input.ViewX,
                ViewY = input.ViewY,
                ViewScale = input.ViewScale,
                LinePointViewMm = input.PositionViewMm,
                Point1ViewMm = input.Xc is { } shelfCx && input.Yc is { } shelfCy
                    ? new[] { shelfCx, shelfCy }
                    : null,
            };
        }

        // No shelf: the caption sits at the measured centre, centred along the dimension line.
        // MEASURED: a diametral caption turns with IDiametralDimension.Angle and follows its line;
        // an unread angle keeps the horizontal placement. History: docs/decisions/drawings.md#dim-placement
        var captionUx = 1d;
        var captionUy = 0d;
        if (input.AngleDeg is { } angle)
        {
            var radians = angle * Math.PI / 180d;
            (captionUx, captionUy) = Reading(Math.Cos(radians), Math.Sin(radians));
        }

        var centreX = input.ViewX + ((input.Xc ?? 0) * input.ViewScale);
        var centreY = input.ViewY + ((input.Yc ?? 0) * input.ViewScale);
        var alongCentre = (centreX * captionUx) + (centreY * captionUy);
        var acrossCentre = (centreX * -captionUy) + (centreY * captionUx);
        return new SheetText
        {
            Label = input.Label,
            Kind = input.Kind,
            ViewNumber = input.ViewNumber,
            AlongX = captionUx,
            AlongY = captionUy,
            AlongStartMm = alongCentre - (input.WidthMm / 2),
            AcrossNearMm = acrossCentre + NoShelfLeadMm,
            LengthMm = input.WidthMm,
            HeightMm = drawnHeight,
            ViewX = input.ViewX,
            ViewY = input.ViewY,
            ViewScale = input.ViewScale,
            Point1ViewMm = input.Xc is { } baseCx && input.Yc is { } baseCy
                ? new[] { baseCx, baseCy }
                : null,
        };
    }

    /// <summary>Every pair of boxes that intersects, deepest first.</summary>
    /// <remarks>INVARIANT: boxes that only TOUCH are not an overlap — their glyphs then have
    /// 2 × <see cref="LineBoxPaddingMm"/> of clear space between them, and two captions on one shelf would
    /// otherwise be reported. TEST: TextOverlapRuleTests.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public static IReadOnlyList<TextOverlap> Find(IReadOnlyList<SheetText> texts)
    {
        var overlaps = new List<TextOverlap>();
        for (var i = 0; i < texts.Count; i++)
        {
            for (var j = i + 1; j < texts.Count; j++)
            {
                if (Depth(texts[i], texts[j]) is { } depth)
                {
                    overlaps.Add(new TextOverlap(texts[i], texts[j], depth));
                }
            }
        }

        return overlaps.OrderByDescending(overlap => overlap.DepthMm).ToList();
    }

    /// <summary>Smallest penetration over the four separating axes; <c>null</c> when the boxes do not
    /// intersect.</summary>
    /// <remarks>INVARIANT: two oriented boxes are separated exactly when one of THEIR OWN axes separates
    /// them (the separating-axis theorem), so four projections decide it for rotated captions too — an
    /// axis-aligned comparison would report the two labels of the 30° view as overlapping.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    public static double? Depth(SheetText first, SheetText second)
    {
        var depth = double.MaxValue;
        foreach (var (ax, ay) in new[]
                 {
                     (first.AlongX, first.AlongY), (-first.AlongY, first.AlongX),
                     (second.AlongX, second.AlongY), (-second.AlongY, second.AlongX),
                 })
        {
            var (firstLow, firstHigh) = Project(first, ax, ay);
            var (secondLow, secondHigh) = Project(second, ax, ay);
            var overlap = Math.Min(firstHigh, secondHigh) - Math.Max(firstLow, secondLow);
            if (overlap <= TouchToleranceMm)
            {
                return null;
            }

            depth = Math.Min(depth, overlap);
        }

        return depth;
    }

    private static (double Low, double High) Project(SheetText text, double ax, double ay)
    {
        var corners = text.Corners();
        double low = double.MaxValue, high = double.MinValue;
        for (var index = 0; index + 1 < corners.Count; index += 2)
        {
            var value = (corners[index] * ax) + (corners[index + 1] * ay);
            low = Math.Min(low, value);
            high = Math.Max(high, value);
        }

        return (low, high);
    }

    /// <summary>The text's reading direction: to the right, else upwards.</summary>
    private static (double X, double Y) Reading(double dx, double dy)
    {
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length <= 1e-9)
        {
            return (1d, 0d);
        }

        var ux = dx / length;
        var uy = dy / length;
        var flip = Math.Abs(ux) > 1e-6 ? ux < 0 : uy < 0;
        return flip ? (-ux, -uy) : (ux, uy);
    }
}

/// <summary>The dimension kind a caption's placement depends on.</summary>
public static class DimensionTextKind
{
    /// <summary>A linear dimension: the reading direction comes from the two attachment points.</summary>
    public const string Linear = "linear";

    /// <summary>A drawing inscription that is not a dimension (a view designation, any other text).</summary>
    public const string Text = "text";

    /// <summary>The technical-requirements block.</summary>
    public const string TechnicalDemand = "technical_demand";

    /// <summary>The «основная надпись» — the title block.</summary>
    public const string TitleBlock = "title_block";
}

/// <summary>What a dimension published about itself, in the units each member is published in.</summary>
public sealed record DimensionTextInput
{
    /// <summary>The number the dimension shows; becomes the box's label.</summary>
    public required string Label { get; init; }

    /// <summary>linear | radial | diametral.</summary>
    public required string Kind { get; init; }

    /// <summary>Number of the owning view.</summary>
    public required int ViewNumber { get; init; }

    /// <summary>Published caption width, mm.</summary>
    public required double WidthMm { get; init; }

    /// <summary>Published caption height, mm.</summary>
    public required double HeightMm { get; init; }

    /// <summary>Sheet X of the view's anchor point (<c>IView.X</c>).</summary>
    public required double ViewX { get; init; }

    /// <summary>Sheet Y of the view's anchor point (<c>IView.Y</c>).</summary>
    public required double ViewY { get; init; }

    /// <summary>The view's scale; a dimension keeps its points in VIEW millimetres.</summary>
    public required double ViewScale { get; init; }

    /// <summary>First attachment point (linear), view mm.</summary>
    public double? X1 { get; init; }

    /// <summary>See <see cref="X1"/>.</summary>
    public double? Y1 { get; init; }

    /// <summary>Second attachment point (linear), view mm.</summary>
    public double? X2 { get; init; }

    /// <summary>See <see cref="X2"/>.</summary>
    public double? Y2 { get; init; }

    /// <summary>Dimension-line position (linear), view mm.</summary>
    public double? X3 { get; init; }

    /// <summary>See <see cref="X3"/>.</summary>
    public double? Y3 { get; init; }

    /// <summary>Centre of the measured arc (radial/diametral), view mm.</summary>
    public double? Xc { get; init; }

    /// <summary>See <see cref="Xc"/>.</summary>
    public double? Yc { get; init; }

    /// <summary>Far end of the caption's shelf, sheet mm — read from the kernel when it reports one.</summary>
    public IReadOnlyList<double>? Shelf0 { get; init; }

    /// <summary>Start of the caption's shelf, sheet mm.</summary>
    public IReadOnlyList<double>? Shelf1 { get; init; }

    /// <summary>The dimension line's position in VIEW mm: X3/Y3 for a linear dimension, the shelf for a radial
    /// one; null when the object published no such position.</summary>
    public IReadOnlyList<double>? PositionViewMm { get; init; }

    /// <summary>Diametral dimension line angle in degrees (<c>IDiametralDimension.Angle</c>); null when not
    /// published or not applicable. The caption turns with it (MEASURED).
    /// History: docs/decisions/drawings.md#dim-placement</summary>
    public double? AngleDeg { get; init; }
}
