using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Domain.Drawings;

namespace KompasMcp.Api5Adapter;

/// <summary>Reads a view's geometry contour and checks a dimension against it.</summary>
/// <remarks>DOC: <c>ksapi_idrawingcontainer_getobjects.html</c> — the view's objects;
/// <c>drawingobjecttypeenum.html</c> — the object type numbers; <c>ksdocument2d_ksgetobjgabaritrect.html</c> —
/// an object's sheet gabarit; <c>ilinesegment_props.html</c>, <c>icircle_props.html</c>,
/// <c>iarc_props.html</c> — the exact curves in view millimetres.
/// History: docs/decisions/drawings.md#dim-placement</remarks>
public sealed partial class Api5Session
{
    /// <summary>Object types that draw the view's picture, not an annotation.</summary>
    /// <remarks>DOC: <c>drawingobjecttypeenum.html</c>: lines, circles, arcs, hatching, splines, contours,
    /// polylines, ellipses, rectangles, polygons, fills and slots. Dimensions (9, 10, 13, 14, 15, 38, 39,
    /// 40, 43), texts (4) and symbols are deliberately absent, so they never widen the contour.
    /// History: docs/decisions/drawings.md#dim-placement</remarks>
    private static readonly int[] ContourGeometryTypes =
    {
        1, 2, 3, 7, 8, 26, 28, 31, 32, 33, 34, 35, 36, 37, 41, 72, 80, 81, 82, 83, 87, 88,
    };

    /// <summary>The geometry of every numbered view whose objects could be enumerated.</summary>
    private (Dictionary<int, ViewGeometryRead> Views, List<string> Notes) ReadSheetGeometry(
        DocumentEntry document)
    {
        var geometries = new Dictionary<int, ViewGeometryRead>();
        var notes = new List<string>();
        IViews? views;
        try
        {
            views = Api7Views.Of(RequireDrawing7(document));
        }
        catch (Exception ex) when (ex is COMException or KompasContractException or InvalidCastException)
        {
            notes.Add("view_geometry_not_read — коллекция видов недоступна: " + ex.GetType().Name);
            return (geometries, notes);
        }

        if (views is null)
        {
            notes.Add("view_geometry_not_read — чертёж не отдал коллекцию видов");
            return (geometries, notes);
        }

        for (var index = 0; index < views.Count; index++)
        {
            IView? view = null;
            try
            {
                view = views.get_View(index);
                if (view is null || SafeInt(() => view.Number) is not > 0)
                {
                    continue;
                }

                var number = SafeInt(() => view.Number)!.Value;
                geometries[number] = ReadViewGeometry(document, view, notes);
            }
            catch (COMException ex)
            {
                notes.Add($"view_geometry_not_read[{index}] — {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(view);
            }
        }

        return (geometries, notes);
    }

    /// <summary>One view's contour and its readable geometry objects.</summary>
    /// <remarks>INVARIANT: a missing or partially read object leaves the contour null and names the gap; a
    /// partial union would look like a smaller part. History: docs/decisions/drawings.md#dim-placement</remarks>
    private ViewGeometryRead ReadViewGeometry(DocumentEntry document, IView view, List<string> notes)
    {
        var number = SafeInt(() => view.Number) ?? 0;
        var viewX = SafeDouble(() => view.X);
        var viewY = SafeDouble(() => view.Y);
        var scale = SafeDouble(() => view.Scale);
        var angle = SafeDouble(() => view.Angle);
        if (viewX is null || viewY is null || scale is not > 0)
        {
            notes.Add($"view_contour_not_read[view {number}] — точка привязки или масштаб вида не прочитаны");
            return new ViewGeometryRead(false, null, Array.Empty<ViewGeometryShape>());
        }

        if (view is not IDrawingContainer container)
        {
            notes.Add($"view_contour_not_read[view {number}] — вид не отвечает QI(IDrawingContainer)");
            return new ViewGeometryRead(false, null, Array.Empty<ViewGeometryShape>());
        }

        if (!TryReadViewObjects(container, number, notes, out var objects))
        {
            return new ViewGeometryRead(false, null, Array.Empty<ViewGeometryShape>());
        }

        var editor = RequireDrawing5(document);
        var application = RequireApplication(document.ApplicationId).Application;
        if (angle is null)
        {
            notes.Add($"view_contour_not_read[view {number}] — угол поворота вида не прочитан");
            return new ViewGeometryRead(false, null, Array.Empty<ViewGeometryShape>());
        }

        var angleDeg = angle.Value;
        var boxes = new List<IReadOnlyList<double>>();
        var shapes = new List<ViewGeometryShape>();
        var complete = true;
        var geometryCount = 0;
        foreach (var item in objects)
        {
            if (item is not IDrawingObject drawing)
            {
                continue;
            }

            int type;
            try
            {
                type = (int)drawing.DrawingObjectType;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                notes.Add($"view_geometry_not_read[view {number}] — тип объекта не прочитан: "
                    + ex.GetType().Name);
                complete = false;
                continue;
            }

            if (!ContourGeometryTypes.Contains(type))
            {
                continue;
            }

            geometryCount++;
            if (drawing is not IKompasAPIObject apiObject)
            {
                complete = false;
                notes.Add($"view_geometry_not_read[view {number}] — объект не отвечает IKompasAPIObject");
                continue;
            }

            var pointer = SafeInt(() => apiObject.Reference);
            if (pointer is not > 0
                || !TryObjectGabarit(editor, application, pointer.Value, out var box))
            {
                complete = false;
                notes.Add($"view_geometry_not_read[view {number}] — габарит объекта типа {type} не прочитан");
                continue;
            }

            // MEASURED: after reopen ksGetObjGabaritRect returns 0,0,0,0 for a NURBS. Its documented
            // control points (INurbs.GetPoint) still describe the curve; their hull is a conservative box.
            // History: docs/decisions/drawings.md#dimension-geometry-nurbs
            if (type == 33 && Math.Abs(box[2] - box[0]) <= 1e-6 && Math.Abs(box[3] - box[1]) <= 1e-6)
            {
                if (!TryNurbsControlBox(drawing, viewX.Value, viewY.Value, scale.Value, angleDeg,
                        out box))
                {
                    complete = false;
                    notes.Add($"view_geometry_not_read[view {number}] — габарит NURBS (33) нулевой, "
                        + "контрольные точки не прочитаны");
                    continue;
                }

                notes.Add($"view_geometry_nurbs_control_box[view {number}] — контур NURBS (33) взят по "
                    + "контрольным точкам (огибающая, не точная кривая)");
            }

            boxes.Add(box);
            shapes.Add(BuildGeometryShape(drawing, type, box, viewX.Value, viewY.Value, scale.Value,
                angleDeg));
        }

        if (geometryCount == 0)
        {
            notes.Add($"view_contour_not_read[view {number}] — в контейнере вида нет геометрических объектов");
            return new ViewGeometryRead(false, null, shapes);
        }

        if (!complete)
        {
            notes.Add($"view_contour_not_read[view {number}] — габарит геометрии прочитан не полностью");
            return new ViewGeometryRead(false, null, shapes);
        }

        return new ViewGeometryRead(true, UnionOfBoxes(boxes), shapes);
    }

    private static bool TryReadViewObjects(
        IDrawingContainer container, int number, List<string> notes, out IReadOnlyList<object> objects)
    {
        objects = Array.Empty<object>();
        try
        {
            var raw = container.get_Objects(new int[] { 0 });
            if (raw is Array array)
            {
                objects = array.Cast<object>().Where(item => item is not null).ToList();
                return true;
            }

            notes.Add(raw is null
                ? $"view_geometry_not_read[view {number}] — IDrawingContainer.GetObjects вернул null"
                : $"view_geometry_not_read[view {number}] — GetObjects вернул {raw.GetType().Name}, а не массив");
            return false;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"view_geometry_not_read[view {number}] — GetObjects бросил {ex.GetType().Name}");
            return false;
        }
    }

    /// <summary>An object's gabarit in SHEET mm, normalised to <c>{left, bottom, right, top}</c>.</summary>
    private static bool TryObjectGabarit(
        ksDocument2D editor, KompasObject application, int pointer, out IReadOnlyList<double> box)
    {
        box = Array.Empty<double>();
        try
        {
            if (application.GetParamStruct(KompasStructTypes.RectParam) is not ksRectParam rect)
            {
                return false;
            }

            try
            {
                if (editor.ksGetObjGabaritRect(pointer, rect) == 0)
                {
                    return false;
                }

                var bottom = rect.GetpBot() as ksMathPointParam;
                var top = rect.GetpTop() as ksMathPointParam;
                try
                {
                    if (bottom is null || top is null)
                    {
                        return false;
                    }

                    box = NormalizeBox(new[] { bottom.x, bottom.y, top.x, top.y });
                    return true;
                }
                finally
                {
                    ComApartment.Release(bottom);
                    ComApartment.Release(top);
                }
            }
            finally
            {
                ComApartment.Release(rect);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static ViewGeometryShape BuildGeometryShape(
        IDrawingObject drawing, int type, IReadOnlyList<double> box,
        double viewX, double viewY, double scale, double angleDeg)
    {
        if (type == 1 && drawing is ILineSegment line)
        {
            try
            {
                var segment = ToSheet(segment: new[]
                {
                    line.X1, line.Y1, line.X2, line.Y2,
                }, viewX, viewY, scale, angleDeg);
                if (segment.All(double.IsFinite))
                {
                    return new ViewGeometryShape { Kind = "line", Bounds = box, Segment = segment };
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // The gabarit remains the readable fallback; the caller names it as a box.
            }
        }

        if (type == 2 && drawing is ICircle circle)
        {
            try
            {
                var cx = circle.Xc;
                var cy = circle.Yc;
                var radius = circle.Radius;
                if (double.IsFinite(cx) && double.IsFinite(cy) && double.IsFinite(radius) && radius > 0)
                {
                    var centre = ToSheetPoint(cx, cy, viewX, viewY, scale, angleDeg);
                    return new ViewGeometryShape
                    {
                        Kind = "circle",
                        Bounds = box,
                        CenterX = centre.X,
                        CenterY = centre.Y,
                        Radius = radius * scale,
                    };
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // Fall through to the gabarit.
            }
        }

        if (type == 3 && drawing is IArc arc)
        {
            try
            {
                var cx = arc.Xc;
                var cy = arc.Yc;
                var radius = arc.Radius;
                if (double.IsFinite(cx) && double.IsFinite(cy) && double.IsFinite(radius) && radius > 0)
                {
                    var centre = ToSheetPoint(cx, cy, viewX, viewY, scale, angleDeg);
                    return new ViewGeometryShape
                    {
                        Kind = "arc",
                        Bounds = box,
                        CenterX = centre.X,
                        CenterY = centre.Y,
                        Radius = radius * scale,
                    };
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // Fall through to the gabarit.
            }
        }

        return new ViewGeometryShape { Kind = "box", Bounds = box };
    }

    /// <summary>Convert a view point to sheet mm with the view's scale and rotation.</summary>
    /// <remarks>MEASURED: <c>IView.Angle</c> is degrees and turns the view counter-clockwise in sheet
    /// coordinates (the same sign as the right-hand rotation used here).
    /// History: docs/decisions/drawings.md#view-angle</remarks>
    private static (double X, double Y) ToSheetPoint(
        double x, double y, double viewX, double viewY, double scale, double angleDeg)
    {
        var radians = angleDeg * Math.PI / 180d;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        return (viewX + (scale * ((x * cos) - (y * sin))),
            viewY + (scale * ((x * sin) + (y * cos))));
    }

    /// <summary>Inverse of <see cref="ToSheetPoint"/>: sheet mm back to the view system.</summary>
    private static (double X, double Y) ToViewPoint(
        double x, double y, double viewX, double viewY, double scale, double angleDeg)
    {
        var radians = -angleDeg * Math.PI / 180d;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var dx = (x - viewX) / scale;
        var dy = (y - viewY) / scale;
        return ((dx * cos) - (dy * sin), (dx * sin) + (dy * cos));
    }

    private static IReadOnlyList<double> ToSheet(
        double[] segment, double viewX, double viewY, double scale, double angleDeg)
    {
        var first = ToSheetPoint(segment[0], segment[1], viewX, viewY, scale, angleDeg);
        var second = ToSheetPoint(segment[2], segment[3], viewX, viewY, scale, angleDeg);
        return new[] { first.X, first.Y, second.X, second.Y };
    }

    /// <summary>A conservative box of a NURBS from its documented control points, sheet mm.</summary>
    /// <remarks>DOC: <c>inurbs_getpoint.html</c> — <c>GetPoint</c> returns the point coordinates;
    /// <c>inurbs_pointscount.html</c> — its count. The control polygon encloses the curve (convex-hull
    /// property), so the box may be larger than the exact curve.
    /// History: docs/decisions/drawings.md#dimension-geometry-nurbs</remarks>
    private static bool TryNurbsControlBox(
        IDrawingObject drawing, double viewX, double viewY, double scale, double angleDeg,
        out IReadOnlyList<double> box)
    {
        box = Array.Empty<double>();
        if (drawing is not INurbs nurbs)
        {
            return false;
        }

        try
        {
            var count = nurbs.PointsCount;
            if (count <= 0)
            {
                return false;
            }

            double left = double.MaxValue, bottom = double.MaxValue;
            double right = double.MinValue, top = double.MinValue;
            for (var index = 0; index < count; index++)
            {
                if (!nurbs.GetPoint(index, out var x, out var y, out _)
                    || !double.IsFinite(x) || !double.IsFinite(y))
                {
                    return false;
                }

                var sheet = ToSheetPoint(x, y, viewX, viewY, scale, angleDeg);
                left = Math.Min(left, sheet.X);
                bottom = Math.Min(bottom, sheet.Y);
                right = Math.Max(right, sheet.X);
                top = Math.Max(top, sheet.Y);
            }

            if (right - left <= 1e-6 && top - bottom <= 1e-6)
            {
                return false;
            }

            box = new[] { left, bottom, right, top };
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>The server's default position for a linear or radial dimension, outside the view contour.</summary>
    /// <remarks>INVARIANT: an explicit client position is never passed here and never changed. A contour that
    /// cannot be read, a rotated view or a degenerate measuring line is NAMED in the notes, and the kernel's
    /// own default is left in place instead of a guessed position. History:
    /// docs/decisions/drawings.md#dim-placement</remarks>
    private (IReadOnlyList<double>? Position, IReadOnlyList<string> Notes) AutoPosition(
        DocumentEntry document, IView view, ISymbols2DContainer container, string kind,
        IReadOnlyList<double> point1, IReadOnlyList<double>? point2, double extraOffsetMm = 0)
    {
        var notes = new List<string>();
        var geometry = ReadViewGeometry(document, view, notes);
        var viewX = SafeDouble(() => view.X);
        var viewY = SafeDouble(() => view.Y);
        var scale = SafeDouble(() => view.Scale);
        var angle = SafeDouble(() => view.Angle);
        if (viewX is null || viewY is null || scale is not > 0)
        {
            notes.Add("dimension_position_not_computed — точка привязки или масштаб вида не прочитаны; "
                + "размер оставлен на умолчании ядра");
            return (null, notes);
        }

        if (angle is null)
        {
            notes.Add("dimension_position_not_computed — угол поворота вида (IView.Angle) не прочитан; "
                + "размер оставлен на умолчании ядра");
            return (null, notes);
        }

        var angleDeg = angle.Value;
        if (!geometry.Complete || geometry.Contour is not { } contour)
        {
            notes.Add("dimension_position_not_computed — контур вида не прочитан; "
                + "размер оставлен на умолчании ядра");
            return (null, notes);
        }

        var firstPoint = ToSheetPoint(point1[0], point1[1], viewX.Value, viewY.Value, scale.Value, angleDeg);
        var first = new[] { firstPoint.X, firstPoint.Y };
        DimensionPlacementPoint? placement;
        if (kind == "linear")
        {
            if (point2 is not { Count: >= 2 })
            {
                notes.Add("dimension_position_not_computed — вторая точка линейного размера не задана");
                return (null, notes);
            }

            var secondPoint = ToSheetPoint(
                point2[0], point2[1], viewX.Value, viewY.Value, scale.Value, angleDeg);
            var second = new[] { secondPoint.X, secondPoint.Y };
            placement = DimensionPlacementRule.LinearPosition(
                contour, first, second,
                ExistingLinePointsSheet(container, viewX.Value, viewY.Value, scale.Value, angleDeg),
                viewX.Value, viewY.Value, scale.Value);
        }
        else
        {
            IReadOnlyList<double>? towards = null;
            if (point2 is { Count: >= 2 })
            {
                var towardsPoint = ToSheetPoint(
                    point2[0], point2[1], viewX.Value, viewY.Value, scale.Value, angleDeg);
                towards = new[] { towardsPoint.X, towardsPoint.Y };
            }

            placement = DimensionPlacementRule.RadialPosition(
                contour, first, towards,
                ExistingShelfPointsSheet(container, viewX.Value, viewY.Value, scale.Value, angleDeg),
                viewX.Value, viewY.Value, scale.Value, extraOffsetMm);
        }

        if (placement is null)
        {
            notes.Add("dimension_position_not_computed — положение не вычислено; "
                + "размер оставлен на умолчании ядра");
            return (null, notes);
        }

        // The rule converts sheet back to view millimetres assuming an unrotated view, so a rotated
        // view needs the inverse rotation on the sheet point it computed.
        var sheet = placement.PositionSheetMm;
        var viewPoint = ToViewPoint(sheet[0], sheet[1], viewX.Value, viewY.Value, scale.Value, angleDeg);
        return (new[] { viewPoint.X, viewPoint.Y }, notes);
    }

    private static IReadOnlyList<double> NormalizeBox(IReadOnlyList<double> box) => new[]
    {
        Math.Min(box[0], box[2]),
        Math.Min(box[1], box[3]),
        Math.Max(box[0], box[2]),
        Math.Max(box[1], box[3]),
    };

    private static IReadOnlyList<double> UnionOfBoxes(IReadOnlyList<IReadOnlyList<double>> boxes)
    {
        double left = double.MaxValue, bottom = double.MaxValue;
        double right = double.MinValue, top = double.MinValue;
        foreach (var box in boxes)
        {
            var normalized = NormalizeBox(box);
            left = Math.Min(left, normalized[0]);
            bottom = Math.Min(bottom, normalized[1]);
            right = Math.Max(right, normalized[2]);
            top = Math.Max(top, normalized[3]);
        }

        return new[] { left, bottom, right, top };
    }

    /// <summary>Existing linear dimension line positions in sheet mm, for a free level.</summary>
    private static IReadOnlyList<double[]> ExistingLinePointsSheet(
        ISymbols2DContainer container, double viewX, double viewY, double scale, double angleDeg)
    {
        var points = new List<double[]>();
        if (container.LineDimensions is not ILineDimensions lines)
        {
            return points;
        }

        var count = SafeInt(() => lines.Count) ?? 0;
        for (var index = 0; index < count; index++)
        {
            ILineDimension? line = null;
            try
            {
                line = lines.get_LineDimension((object)index) as ILineDimension;
                if (line is null)
                {
                    continue;
                }

                var x3 = SafeDouble(() => line.X3);
                var y3 = SafeDouble(() => line.Y3);
                if (x3 is { } x && y3 is { } y)
                {
                    var sheet = ToSheetPoint(x, y, viewX, viewY, scale, angleDeg);
                    points.Add(new[] { sheet.X, sheet.Y });
                }
            }
            catch (COMException)
            {
                // An unreadable dimension cannot block the level search; the new level stays free.
            }
            finally
            {
                ComApartment.Release(line);
            }
        }

        return points;
    }

    /// <summary>Existing radial shelf points in sheet mm, for a free shelf level.</summary>
    private static IReadOnlyList<double[]> ExistingShelfPointsSheet(
        ISymbols2DContainer container, double viewX, double viewY, double scale, double angleDeg)
    {
        var points = new List<double[]>();
        if (container.RadialDimensions is not IRadialDimensions radial)
        {
            return points;
        }

        var count = SafeInt(() => radial.Count) ?? 0;
        for (var index = 0; index < count; index++)
        {
            IRadialDimension? dimension = null;
            try
            {
                dimension = radial.get_RadialDimension((object)index) as IRadialDimension;
                if (dimension is not IDimensionParams parameters
                    || SafeInt(() => (int)parameters.TextType) != (int)ksDimensionTextTypeEnum.ksDTPOnShelf)
                {
                    continue;
                }

                var sx = SafeDouble(() => dimension.ShelfX);
                var sy = SafeDouble(() => dimension.ShelfY);
                if (sx is { } x && sy is { } y)
                {
                    var sheet = ToSheetPoint(x, y, viewX, viewY, scale, angleDeg);
                    points.Add(new[] { sheet.X, sheet.Y });
                }
            }
            catch (COMException)
            {
                // See the linear collection: the free level is chosen from the readable points.
            }
            finally
            {
                ComApartment.Release(dimension);
            }
        }

        return points;
    }

    /// <summary>The geometry overlaps of one caption, with the concrete side and distance in the advice.</summary>
    private static List<GeometryOverlapDto> GeometryOverlapsOf(
        SheetText caption, ViewGeometryRead geometry, List<string> notes)
    {
        var rows = new List<GeometryOverlapDto>();
        foreach (var hit in DimensionPlacementRule.CaptionOnGeometry(caption, geometry.Shapes))
        {
            rows.Add(ToGeometryOverlapDto(hit, geometry.Contour, caption));
        }

        if (geometry.Contour is { } contour
            && DimensionPlacementRule.LineInsideContour(caption, contour) is { } lineHit)
        {
            rows.Add(ToGeometryOverlapDto(lineHit, contour, caption));
        }

        if (!geometry.Complete && caption.ViewNumber is { } number)
        {
            notes.Add($"dimension_geometry_not_read[view {number}] — геометрия вида не прочитана; "
                + "наложение на неё не проверено");
        }

        return rows;
    }

    private static GeometryOverlapDto ToGeometryOverlapDto(
        DimensionViewOverlap overlap, IReadOnlyList<double>? contour, SheetText caption)
    {
        var advice = DimensionPlacementRule.AdviceFor(caption, contour);
        return new GeometryOverlapDto(
            overlap.Kind,
            overlap.Caption,
            overlap.DimensionKind,
            overlap.ViewNumber,
            overlap.GeometryKind,
            Corner(overlap.CaptionBounds, 0),
            Corner(overlap.CaptionBounds, 2),
            Corner(overlap.GeometryBounds, 0),
            Corner(overlap.GeometryBounds, 2),
            overlap.DepthMm,
            advice);
    }
}
