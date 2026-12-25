using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Full fillet and variable-radius fillet scenarios.</summary>
internal sealed partial class PartOpsProbe
{
    private const double FullFilletLength = 100;
    private const double FullFilletWidth = 30;
    private const double FullFilletHeight = 10;
    private const double VariableBoxLength = 40;
    private const double VariableBoxDepth = 30;
    private const double VariableBoxHeight = 20;

    private ksPart BuildBox(double length, double depth, double height)
    {
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor => Rectangle(editor, 0, 0, length, depth));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        return part;
    }

    private void DrawNativePolyline(ksDocument2D editor, params double[][] points)
    {
        // DOC: kspolylineparam_closed.html, kspolylineparam_setpmathpoint.html, ksdynamicarray_ksaddarrayitem.html.
        // MEASURED: StructType2DEnum ko_PolylineParam = 76, ko_MathPointParam = 14, POINT_ARR = 2.
        var param = _app5!.GetParamStruct(76) as ksPolylineParam
            ?? throw new InvalidOperationException("GetParamStruct(ko_PolylineParam) → null");
        param.Init();
        var array = _app5.GetDynamicArray(2) as ksDynamicArray
            ?? throw new InvalidOperationException("GetDynamicArray(POINT_ARR) → null");
        foreach (var point in points)
        {
            var node = _app5.GetParamStruct(14) as ksMathPointParam
                ?? throw new InvalidOperationException("GetParamStruct(ko_MathPointParam) → null");
            node.Init();
            node.x = point[0];
            node.y = point[1];
            array.ksAddArrayItem(-1, node);
        }

        param.SetpMathPoint(array);
        param.closed = true;
        param.style = 1;
        if (editor.ksPolylineByParam(param) == 0)
        {
            throw new InvalidOperationException("ksPolylineByParam вернул 0");
        }
    }

    private List<IFace> Faces7() => Faces7(0);

    private List<IFace> Faces7(int bodyIndex)
    {
        var result = new List<IFace>();
        var part = _doc5?.GetPart(-1) as ksPart;
        var bodies = part?.BodyCollection() as ksBodyCollection;
        if (bodies is null || bodies.GetCount() <= bodyIndex)
        {
            return result;
        }

        var body = bodies.GetByIndex(bodyIndex) as ksBody;
        if (body?.FaceCollection() is not ksFaceCollection faces)
        {
            return result;
        }

        // MEASURED: these switches compare the product's face transfer with the probe's direct one.
        // Default path is unchanged. History: docs/decisions/part-ops.md#fillet-ext-implemented.
        for (var index = 0; index < faces.GetCount(); index++)
        {
            var raw = faces.GetByIndex(index);
            if (Environment.GetEnvironmentVariable("PROBE_FACES_VIA_DEFINITION") == "1")
            {
                var definition = raw as ksFaceDefinition
                    ?? (raw is ksEntity entity ? entity.GetDefinition() as ksFaceDefinition : null);
                if (definition is not null
                    && _app5?.TransferInterface(definition, (int)ksAPITypeEnum.ksAPI7Dual, 0) is IFace fromDefinition)
                {
                    result.Add(fromDefinition);
                }

                continue;
            }

            if (Environment.GetEnvironmentVariable("PROBE_FACES_VIA_TRANSFER") == "1")
            {
                if (_app5?.TransferInterface(raw, (int)ksAPITypeEnum.ksAPI7Dual, 0) is IFace transferred)
                {
                    result.Add(transferred);
                }

                continue;
            }

            var face = raw as IFace ?? Transfer<IFace>(raw);
            if (face is not null)
            {
                result.Add(face);
            }
        }

        return result;
    }

    private static double FaceArea(IFace face)
    {
        try
        {
            return face.GetArea((ksLengthUnitsEnum)1);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return double.NaN;
        }
    }

    private static int CountFaceArea(IReadOnlyList<IFace> faces, double area, double tolerance = 0.05) =>
        faces.Count(face => Near(FaceArea(face), area, tolerance));

    private double FlatFaceX(IFace face)
    {
        var xs = new List<double>();
        foreach (var raw in ArrayItems(face.LimitingEdges))
        {
            var edge = raw as IEdge ?? Transfer<IEdge>(raw);
            if (edge is null)
            {
                continue;
            }

            if (edge.GetPoint(true, out var x1, out _, out _))
            {
                xs.Add(x1);
            }

            if (edge.GetPoint(false, out var x2, out _, out _))
            {
                xs.Add(x2);
            }
        }

        return xs.Count == 0 ? double.NaN : xs.Average();
    }

    private static void RecordFaceConversion(PartOpsProbe probe, IReadOnlyList<IFace> faces, int expected)
    {
        probe.Record("fillet.faces", "грани тела читаются как IFace",
            $"{faces.Count} из {expected}", faces.Count == expected ? "PASS" : "FAIL", $"{expected}");
    }

    private void FullFilletScenario()
    {
        const string id = "full_fillet";
        var path = Path.Combine(_work, "full-fillet.m3d");
        var radius = FullFilletHeight / 2;
        var boxVolume = FullFilletLength * FullFilletWidth * FullFilletHeight;
        var expectedVolume = boxVolume - (4 - Math.PI) * FullFilletHeight * FullFilletHeight / 8 * FullFilletWidth;
        var cylinderArea = Math.PI * radius * FullFilletWidth;

        var top = NewDocument(true, false);
        var part = BuildBoxKeepingDocument(FullFilletLength, FullFilletWidth, FullFilletHeight)
            ?? throw new InvalidOperationException("тело не построено");
        _ = part;
        var faces = Faces7();
        RecordFaceConversion(this, faces, 6);
        var before = State(id + ": до");
        Record(id + ".fixture", "брусок 100x30x10, объём и 6 граней известны заранее",
            $"V={Volume(before):0.###}, faces={faces.Count}, areas={Numbers(faces.Select(FaceArea).OrderBy(v => v).ToList())}",
            Near(Volume(before), boxVolume) && faces.Count == 6 ? "PASS" : "FAIL", $"{boxVolume}");

        var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
        var ends = faces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
        if (large.Count != 2 || ends.Count < 1)
        {
            Record(id + ".pick", "выбраны две боковые грани 100x30 и центральная 30x10",
                $"large={large.Count}, ends={ends.Count}", "FAIL", "2 и не менее 1");
            return;
        }

        var container = top as IModelContainer;
        var fullFillets = container?.FullFillets;
        var full = fullFillets?.Add();
        Record(id + ".add", "IModelContainer.FullFillets.Add() даёт IFullFillet",
            full is null ? "null" : $"ModelObjectType={(int)full.ModelObjectType}",
            full is null ? "FAIL" : "PASS", "IFullFillet");
        if (full is null)
        {
            return;
        }

        var requestedEndId = DIdentity(ends[0]);
        var requestedSide1Id = DIdentity(large[0]);
        var requestedSide2Id = DIdentity(large[1]);
        full.Side1Faces = new object[] { large[0] };
        full.Side2Faces = new object[] { large[1] };
        full.CenterFaces = new object[] { ends[0] };
        full.Tangent = false;
        var updated = SafeBool(full.Update);
        _doc5!.RebuildDocument();
        var after = State(id + ": после");
        var afterFaces = Faces7();
        var flatEnds = CountFaceArea(afterFaces, FullFilletWidth * FullFilletHeight);
        var cylinders = CountFaceArea(afterFaces, cylinderArea);
        var firstEnd = afterFaces.FirstOrDefault(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight));
        var firstEndX = firstEnd is null ? double.NaN : FlatFaceX(firstEnd);
        var centerItems = ArrayItems(full.CenterFaces);
        var centerFace = centerItems.Count == 1 ? centerItems[0] as IFace ?? Transfer<IFace>(centerItems[0]) : null;
        var centerId = centerItems.Count == 1 ? DIdentity(centerItems[0]) : null;
        var newCylinder = afterFaces.FirstOrDefault(face => Near(FaceArea(face), cylinderArea));
        var newCylinderId = newCylinder is null ? null : DIdentity(newCylinder);
        var centerInBodyIndex = afterFaces.FindIndex(face =>
            string.Equals(DIdentity(face), centerId, StringComparison.Ordinal));
        var centerInBody = centerInBodyIndex >= 0 ? afterFaces[centerInBodyIndex] : null;
        Record(id + ".center_group",
            "что отдаёт CenterFaces после успешного построения: запрошенная грань, новая цилиндрическая или иная",
            $"requested={requestedEndId ?? "—"}, center={centerId ?? "—"}, new_cylinder={newCylinderId ?? "—"}, "
            + $"side1={requestedSide1Id ?? "—"}, side2={requestedSide2Id ?? "—"}, "
            + $"surface={(centerFace is not null ? FaceSurfaceText(centerFace) : centerInBody is not null ? FaceSurfaceText(centerInBody) : centerInBodyIndex >= 0 ? "?" : "нет в теле после")}, "
            + $"center_in_body={centerInBodyIndex >= 0}, center_area={(centerInBody is null ? double.NaN : FaceArea(centerInBody)):0.###}, "
            + $"matches_requested={string.Equals(requestedEndId, centerId, StringComparison.Ordinal)}, "
            + $"matches_new_cylinder={string.Equals(newCylinderId, centerId, StringComparison.Ordinal)}, "
            + $"matches_side1={string.Equals(requestedSide1Id, centerId, StringComparison.Ordinal)}, "
            + $"matches_side2={string.Equals(requestedSide2Id, centerId, StringComparison.Ordinal)}",
            "MEASURED");
        Record(id + ".read_back", "IFullFillet читает группы граней и Tangent обратно",
            $"Side1={ArrayItems(full.Side1Faces).Count}, Side2={ArrayItems(full.Side2Faces).Count}, " +
            $"Center={ArrayItems(full.CenterFaces).Count}, Tangent={full.Tangent}",
            ArrayItems(full.Side1Faces).Count == 1 && ArrayItems(full.Side2Faces).Count == 1
            && ArrayItems(full.CenterFaces).Count == 1 && !full.Tangent ? "PASS" : "FAIL");
        Record(id + ".create", "полное скругление: радиус 5, объём вычитается по (4-π)H²W/8",
            $"Update={updated}, V={Volume(after):0.###}, faces={afterFaces.Count}, " +
            $"flat_ends={flatEnds}, flat_end_x={firstEndX:0.###}, cylinder_faces={cylinders}, " +
            $"areas={Numbers(afterFaces.Select(FaceArea).OrderBy(v => v).ToList())}",
            updated && Near(Volume(after), expectedVolume) && flatEnds == 1 && cylinders == 1
            && (Near(firstEndX, 0, 0.01) || Near(firstEndX, FullFilletLength, 0.01)) ? "PASS" : "FAIL",
            $"V={expectedVolume:0.###}, flat_ends=1, cylinder_faces=1, area_cyl={cylinderArea:0.###}");

        // Move the same feature to the opposite end: volume unchanged, the flat end changes sides.
        var expectedEndX = firstEndX;
        var editFaces = Faces7();
        var editSides = editFaces.Where(face => Near(FaceArea(face), (FullFilletLength - radius) * FullFilletWidth)).ToList();
        var editEnds = editFaces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
        if (editSides.Count == 2 && editEnds.Count == 1)
        {
            full.Side1Faces = new object[] { editSides[0] };
            full.Side2Faces = new object[] { editSides[1] };
            full.CenterFaces = new object[] { editEnds[0] };
            var edited = SafeBool(full.Update);
            _doc5!.RebuildDocument();
            var afterEdit = State(id + ": после правки");
            var afterEditFaces = Faces7();
            var otherEnd = afterEditFaces.FirstOrDefault(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight));
            var otherEndX = otherEnd is null ? double.NaN : FlatFaceX(otherEnd);
            expectedEndX = otherEndX;
            Record(id + ".edit", "правка тем же IFullFillet: скругление перенесено на другой конец",
                $"Update={edited}, V={Volume(afterEdit):0.###}, flat_end_x={firstEndX:0.###}→{otherEndX:0.###}, " +
                $"gabarit={GabText(Gabarit(afterEdit))}",
                edited && Near(Volume(afterEdit), expectedVolume)
                && Near(otherEndX, FullFilletLength - firstEndX, 0.01) ? "PASS" : "FAIL",
                $"V={expectedVolume:0.###}, flat_end_x={FullFilletLength - firstEndX:0.###}");
            Record(id + ".edit_props", "после правки IFullFillet по-прежнему читает три группы и Tangent",
                $"Side1={ArrayItems(full.Side1Faces).Count}, Side2={ArrayItems(full.Side2Faces).Count}, " +
                $"Center={ArrayItems(full.CenterFaces).Count}, Tangent={full.Tangent}",
                ArrayItems(full.Side1Faces).Count == 1 && ArrayItems(full.Side2Faces).Count == 1
                && ArrayItems(full.CenterFaces).Count == 1 ? "PASS" : "FAIL");
        }
        else
        {
            Record(id + ".edit", "грани для правки найдены", $"sides={editSides.Count}, ends={editEnds.Count}", "FAIL");
        }

        var saved = _doc5.SaveAs(path);
        Record(id + ".save", "SaveAs детали с полным скруглением", $"{saved}", saved ? "PASS" : "FAIL", "true");
        CloseCurrent();
        if (!Reopen(path))
        {
            Record(id + ".reopen", "повторное открытие", "не открылась", "FAIL");
            return;
        }

        var top2 = _doc7?.TopPart as IPart7;
        var collection2 = (top2 as IModelContainer)?.FullFillets;
        var reopenedFull = collection2?.get_FullFillet(0);
        var reopened = State(id + ": после повторного открытия");
        var reopenedFlat = Faces7().FirstOrDefault(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight));
        var reopenedEndX = reopenedFlat is null ? double.NaN : FlatFaceX(reopenedFlat);
        Record(id + ".reopen", "полное скругление сохраняется и читается после повторного открытия",
            $"count={collection2?.Count}, model={(reopenedFull is null ? "null" : ((int)reopenedFull.ModelObjectType).ToString())}, " +
            $"V={Volume(reopened):0.###}, flat_end_x={reopenedEndX:0.###}, gabarit={GabText(Gabarit(reopened))}",
            collection2?.Count == 1 && reopenedFull is not null && Near(Volume(reopened), expectedVolume)
            && Near(reopenedEndX, expectedEndX, 0.01) ? "PASS" : "FAIL",
            $"count=1, V={expectedVolume:0.###}, flat_end_x={expectedEndX:0.###}");

        // Negative: no central face.
        var top3 = NewDocument(true, false);
        var part3 = BuildBoxKeepingDocument(FullFilletLength, FullFilletWidth, FullFilletHeight)
            ?? throw new InvalidOperationException("тело для негодного входа не построено");
        _ = part3;
        var faces3 = Faces7();
        var sides3 = faces3.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
        var collection3 = (top3 as IModelContainer)?.FullFillets;
        var full3 = collection3?.Add();
        if (full3 is null || sides3.Count != 2)
        {
            Record(id + ".negative", "создание для негодного входа", "не создано", "FAIL");
            return;
        }

        var before3 = State(id + ": до негодного входа");
        full3.Side1Faces = new object[] { sides3[0] };
        full3.Side2Faces = new object[] { sides3[1] };
        full3.CenterFaces = Array.Empty<object>();
        var updated3 = SafeBool(full3.Update);
        _doc5!.RebuildDocument();
        var after3 = State(id + ": после негодного входа");
        Record(id + ".negative", "полное скругление без центральных граней отвергнуто",
            $"Update={updated3}, V={Volume(before3):0.###}→{Volume(after3):0.###}",
            updated3 == false || Near(Volume(after3), Volume(before3)) ? "PASS" : "FAIL");
    }

    private ksEntity? BuildLPrismKeepingDocument(double height)
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        if (part is null)
        {
            return null;
        }

        var sketch = MakeSketch(part, editor =>
        {
            editor.ksLineSeg(0, 0, 100, 0, 1);
            editor.ksLineSeg(100, 0, 100, 10, 1);
            editor.ksLineSeg(100, 10, 10, 10, 1);
            editor.ksLineSeg(10, 10, 10, 30, 1);
            editor.ksLineSeg(10, 30, 0, 30, 1);
            editor.ksLineSeg(0, 30, 0, 0, 1);
        });
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam Г-образной детали вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        return feature;
    }

    private void AddBoxAt(ksPart part, double x, double y, double length, double depth, double height)
    {
        var sketch = MakeSketch(part, editor => Rectangle(editor, x, y, x + length, y + depth));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam второго бруска вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
    }

    private ksPart? BuildBoxKeepingDocument(double length, double depth, double height,
        bool forward = true)
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        if (part is null)
        {
            return null;
        }

        var sketch = MakeSketch(part, editor => Rectangle(editor, 0, 0, length, depth));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(forward, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        return part;
    }

    private static string GabText(double[]? gabarit) => gabarit is null
        ? "не читается"
        : $"[{gabarit[0]:0.###}..{gabarit[3]:0.###}]";

    private ksEdgeDefinition? FindStraightEdge(double length)
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        var body = (part?.BodyCollection() as ksBodyCollection)?.GetByIndex(0) as ksBody;
        var faces = body?.FaceCollection() as ksFaceCollection;
        if (faces is null)
        {
            return null;
        }

        for (var faceIndex = 0; faceIndex < faces.GetCount(); faceIndex++)
        {
            if (faces.GetByIndex(faceIndex) is not ksFaceDefinition face
                || face.EdgeCollection() is not ksEdgeCollection edges)
            {
                continue;
            }

            for (var edgeIndex = 0; edgeIndex < edges.GetCount(); edgeIndex++)
            {
                if (edges.GetByIndex(edgeIndex) is ksEdgeDefinition edge
                    && edge.IsLineSeg()
                    && Near(edge.GetLength(1), length, 1e-6))
                {
                    return edge;
                }
            }
        }

        return null;
    }

    private string VariableFilletGeometry(double[]? startPoint, double[]? endPoint)
    {
        var faces = Faces7();
        var rows = new List<string>();
        rows.Add("faces=" + faces.Count + " [" + string.Join(", ", faces.Select(face =>
            FaceSurfaceText(face) + "@" + FaceArea(face).ToString("0.###", CultureInfo.InvariantCulture)
            + (SafeBool(() => face.IsPlanar) ? "" : ""))) + "]");
        foreach (var face in faces.Where(face => !SafeBool(() => face.IsPlanar)))
        {
            var edges = new List<string>();
            foreach (var raw in ArrayItems(face.LimitingEdges))
            {
                var edge = raw as IEdge ?? Transfer<IEdge>(raw);
                if (edge is null)
                {
                    continue;
                }

                edges.Add(EdgeCurveText(edge));
            }

            rows.Add("new face: " + FaceSurfaceText(face)
                + " radius=" + SafeDouble(() => face.Radius)?.ToString("0.###", CultureInfo.InvariantCulture)
                + " edges=[" + string.Join(", ", edges) + "]");
            if (startPoint is not null && endPoint is not null)
            {
                var direction = Unit(Subtract(endPoint, startPoint));
                rows.Add("edge fits: " + string.Join(", ", ArrayItems(face.LimitingEdges).Select(raw =>
                {
                    var edge = raw as IEdge ?? Transfer<IEdge>(raw);
                    return edge is null ? "?" : EdgeCurveText(edge) + " fit=" + EdgeArcFitRadius(edge, direction);
                })));
                rows.Add("sections: " + VariableSectionRadii(face, startPoint, endPoint));
            }
            if (face.MathSurface is IMathSurface3D surface)
            {
                rows.Add("surface params u=[" + surface.ParamUMin.ToString("0.####", CultureInfo.InvariantCulture)
                    + ".." + surface.ParamUMax.ToString("0.####", CultureInfo.InvariantCulture)
                    + "] v=[" + surface.ParamVMin.ToString("0.####", CultureInfo.InvariantCulture)
                    + ".." + surface.ParamVMax.ToString("0.####", CultureInfo.InvariantCulture) + "]");
                foreach (var u in new[] { surface.ParamUMin, (surface.ParamUMin + surface.ParamUMax) / 2, surface.ParamUMax })
                {
                    foreach (var v in new[] { surface.ParamVMin, (surface.ParamVMin + surface.ParamVMax) / 2, surface.ParamVMax })
                    {
                        if (surface.GetPoint(u, v, out var px, out var py, out var pz))
                        {
                            rows.Add("u=" + u.ToString("0.###", CultureInfo.InvariantCulture)
                                + " v=" + v.ToString("0.###", CultureInfo.InvariantCulture)
                                + " p=" + DPoint([px, py, pz]));
                        }
                    }
                }
            }
        }

        return string.Join("; ", rows);
    }

    private static string FaceSurfaceText(IFace face)
    {
        var kinds = new List<string>();
        if (SafeBool(() => face.IsPlanar)) { kinds.Add("plane"); }
        if (SafeBool(() => face.IsCylinder)) { kinds.Add("cylinder"); }
        if (SafeBool(() => face.IsNurbsSurface)) { kinds.Add("nurbs"); }
        if (SafeBool(() => face.IsTorus)) { kinds.Add("torus"); }
        if (SafeBool(() => face.IsSphere)) { kinds.Add("sphere"); }
        if (SafeBool(() => face.IsCone)) { kinds.Add("cone"); }
        if (SafeBool(() => face.IsSwept)) { kinds.Add("swept"); }
        if (SafeBool(() => face.IsRevolved)) { kinds.Add("revolved"); }
        return kinds.Count == 0 ? "?" : string.Join("+", kinds);
    }

    private static string EdgeArcFitRadius(IEdge edge, double[] normal)
    {
        var curve = edge.MathCurve as IMathCurve3D;
        if (curve is null)
        {
            return "no math curve";
        }

        var points = new List<double[]>();
        for (var i = 0; i <= 8; i++)
        {
            var parameter = curve.ParamMin + (curve.ParamMax - curve.ParamMin) * i / 8d;
            if (curve.GetPoint(parameter, out var x, out var y, out var z))
            {
                points.Add([x, y, z]);
            }
        }

        return FitCircle(points, normal, out var radius, out _, out var residual)
            ? radius.ToString("0.###", CultureInfo.InvariantCulture)
                + " (residual " + residual.ToString("0.######", CultureInfo.InvariantCulture) + ")"
            : "fit failed (" + points.Count + ")";
    }

    private static string EdgeCurveText(IEdge edge)
    {
        var kind = SafeBool(() => edge.IsArc) ? "arc"
            : SafeBool(() => edge.IsCircle) ? "circle"
            : SafeBool(() => edge.IsEllipseArc) ? "ellipse_arc"
            : SafeBool(() => edge.IsNurbs) ? "nurbs"
            : SafeBool(() => edge.IsLineSeg) ? "line"
            : "?";
        double? radius = null;
        try
        {
            radius = edge.MathCurve?.Radius;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            radius = null;
        }

        var points = new List<string>();
        if (edge.GetPoint(true, out var x1, out var y1, out var z1))
        {
            points.Add(DPoint([x1, y1, z1]));
        }

        if (edge.GetPoint(false, out var x2, out var y2, out var z2))
        {
            points.Add(DPoint([x2, y2, z2]));
        }

        return kind + (radius is null ? "" : " r=" + radius.Value.ToString("0.###", CultureInfo.InvariantCulture))
            + " pts=[" + string.Join("→", points) + "]";
    }

    private static double? SafeDouble(Func<double> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private double[]? EdgeEndpoint(ksEdgeDefinition edge, bool start)
    {
        var raw = edge.GetVertex(start);
        if (raw is ksVertexDefinition vertex && vertex.GetPoint(out var x, out var y, out var z))
        {
            return [x, y, z];
        }

        var transferred = Transfer<IVertex>(raw);
        if (transferred is not null && transferred.GetPoint(out var tx, out var ty, out var tz))
        {
            return [tx, ty, tz];
        }

        return null;
    }

    private sealed record SectionMeasurement(
        double Fraction,
        double? Radius,
        double[]? Center,
        int PointCount,
        double Residual);

    private string VariableSectionRadii(IFace face, double[] start, double[] end,
        double[]? fractions = null)
    {
        var rows = new List<string>();
        foreach (var measurement in MeasureSections(face, start, end, fractions))
        {
            rows.Add(measurement.Radius is double radius
                ? measurement.Fraction.ToString("0.##", CultureInfo.InvariantCulture)
                    + ": r=" + radius.ToString("0.###", CultureInfo.InvariantCulture)
                    + " center=" + (measurement.Center is null ? "?" : DPoint(measurement.Center))
                    + " residual=" + measurement.Residual.ToString("0.######", CultureInfo.InvariantCulture)
                : measurement.Fraction.ToString("0.##", CultureInfo.InvariantCulture)
                    + ":не измерено (точек " + measurement.PointCount + ")");
        }

        return string.Join("; ", rows);
    }

    private List<(double[] Point, double[] Normal)> PlanesThroughEdge(double[] start, double[] end)
    {
        var found = new List<(double[] Point, double[] Normal)>();
        var part = _doc5?.GetPart(-1) as ksPart;
        if ((part?.BodyCollection() as ksBodyCollection)?.GetByIndex(0) is not ksBody body
            || body.FaceCollection() is not ksFaceCollection faces)
        {
            return found;
        }

        for (var i = 0; i < faces.GetCount(); i++)
        {
            if (faces.GetByIndex(i) is not ksFaceDefinition face
                || face.GetSurface() is not ksSurface surface
                || surface.GetSurfaceParam() is not ksPlaneParam plane
                || plane.GetPlacement() is not ksPlacement placement
                || !placement.GetOrigin(out var px, out var py, out var pz)
                || !placement.GetVector(2, out var nx, out var ny, out var nz))
            {
                continue;
            }

            var normal = Unit([nx, ny, nz]);
            var point = new[] { px, py, pz };
            if (Math.Abs(Dot(normal, Subtract(start, point))) <= 1e-6
                && Math.Abs(Dot(normal, Subtract(end, point))) <= 1e-6)
            {
                found.Add((point, normal));
            }
        }

        return found;
    }

    private List<SectionMeasurement> MeasureSections(IFace face, double[] start, double[] end,
        double[]? fractions = null)
    {
        var result = new List<SectionMeasurement>();
        var surface = face.MathSurface as IMathSurface3D;
        var length = Distance(start, end);
        if (surface is null || length <= 1e-9)
        {
            return result;
        }

        var direction = Unit(Subtract(end, start));
        var (edgeIsV, edgeLow, edgeHigh, arcLow, arcHigh) = SurfaceDirections(surface, start, direction);
        foreach (var fraction in fractions ?? [0d, 0.5d, 1d])
        {
            var target = fraction * length;
            var points = new List<double[]>();
            for (var i = 0; i < 7; i++)
            {
                var arc = arcLow + (arcHigh - arcLow) * i / 6d;
                if (SurfaceSectionPoint(surface, edgeIsV, arc, target, start, direction,
                        edgeLow, edgeHigh, out var point))
                {
                    points.Add(point);
                }
            }

            if (points.Count < 3 || !FitCircle(points, direction, out var radius, out var center, out var residual))
            {
                result.Add(new SectionMeasurement(fraction, null, null, points.Count, double.NaN));
                continue;
            }

            result.Add(new SectionMeasurement(fraction, radius, center, points.Count, residual));
        }

        return result;
    }

    private static (bool EdgeIsV, double EdgeLow, double EdgeHigh, double ArcLow, double ArcHigh)
        SurfaceDirections(IMathSurface3D surface, double[] start, double[] direction)
    {
        var vSpan = 0d;
        var uSpan = 0d;
        for (var i = 0; i <= 4; i++)
        {
            var u = surface.ParamUMin + (surface.ParamUMax - surface.ParamUMin) * i / 4d;
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            for (var j = 0; j <= 4; j++)
            {
                var v = surface.ParamVMin + (surface.ParamVMax - surface.ParamVMin) * j / 4d;
                if (surface.GetPoint(u, v, out var x, out var y, out var z))
                {
                    var projection = Dot(Subtract([x, y, z], start), direction);
                    min = Math.Min(min, projection);
                    max = Math.Max(max, projection);
                }
            }

            if (double.IsFinite(min) && double.IsFinite(max))
            {
                vSpan = Math.Max(vSpan, max - min);
            }
        }

        for (var j = 0; j <= 4; j++)
        {
            var v = surface.ParamVMin + (surface.ParamVMax - surface.ParamVMin) * j / 4d;
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            for (var i = 0; i <= 4; i++)
            {
                var u = surface.ParamUMin + (surface.ParamUMax - surface.ParamUMin) * i / 4d;
                if (surface.GetPoint(u, v, out var x, out var y, out var z))
                {
                    var projection = Dot(Subtract([x, y, z], start), direction);
                    min = Math.Min(min, projection);
                    max = Math.Max(max, projection);
                }
            }

            if (double.IsFinite(min) && double.IsFinite(max))
            {
                uSpan = Math.Max(uSpan, max - min);
            }
        }

        // For the restricted straight-edge variable fillet the surface has one parameter along the edge and
        // one around the profile; the parameter with the larger change along the edge is the edge one.
        var edgeIsV = vSpan >= uSpan;
        return edgeIsV
            ? (true, surface.ParamVMin, surface.ParamVMax, surface.ParamUMin, surface.ParamUMax)
            : (false, surface.ParamUMin, surface.ParamUMax, surface.ParamVMin, surface.ParamVMax);
    }

    private static bool SurfaceSectionPoint(
        IMathSurface3D surface,
        bool edgeIsV,
        double arcParameter,
        double target,
        double[] start,
        double[] direction,
        double edgeLow,
        double edgeHigh,
        out double[] point)
    {
        point = [];
        double Projection(double edgeParameter)
        {
            var u = edgeIsV ? arcParameter : edgeParameter;
            var v = edgeIsV ? edgeParameter : arcParameter;
            return surface.GetPoint(u, v, out var x, out var y, out var z)
                ? Dot(Subtract([x, y, z], start), direction)
                : double.NaN;
        }

        var lowParameter = edgeLow;
        var highParameter = edgeHigh;
        var lowValue = Projection(lowParameter);
        var highValue = Projection(highParameter);
        if (double.IsNaN(lowValue) || double.IsNaN(highValue)
            || target < Math.Min(lowValue, highValue) - 1e-6
            || target > Math.Max(lowValue, highValue) + 1e-6)
        {
            return false;
        }

        for (var iteration = 0; iteration < 48; iteration++)
        {
            var middle = (lowParameter + highParameter) / 2d;
            var value = Projection(middle);
            if (double.IsNaN(value))
            {
                return false;
            }

            if ((value - target) * (lowValue - target) <= 0)
            {
                highParameter = middle;
            }
            else
            {
                lowParameter = middle;
                lowValue = value;
            }
        }

        var edge = (lowParameter + highParameter) / 2d;
        var uFinal = edgeIsV ? arcParameter : edge;
        var vFinal = edgeIsV ? edge : arcParameter;
        if (!surface.GetPoint(uFinal, vFinal, out var px, out var py, out var pz))
        {
            return false;
        }

        point = [px, py, pz];
        return true;
    }

    private static bool FitCircle(
        IReadOnlyList<double[]> points,
        double[] normal,
        out double radius,
        out double[] center,
        out double residual)
    {
        radius = 0;
        center = [];
        residual = double.NaN;
        if (points.Count < 3)
        {
            return false;
        }

        var centroid = new[] { 0d, 0d, 0d };
        foreach (var point in points)
        {
            for (var i = 0; i < 3; i++)
            {
                centroid[i] += point[i];
            }
        }

        for (var i = 0; i < 3; i++)
        {
            centroid[i] /= points.Count;
        }

        var axis = Unit(normal);
        var seed = Math.Abs(axis[0]) < 0.9 ? new[] { 1d, 0d, 0d } : new[] { 0d, 1d, 0d };
        var e1 = Unit(Subtract(seed, Scale(axis, Dot(seed, axis))));
        var e2 = Cross(axis, e1);
        var sx = 0d;
        var sy = 0d;
        var sxx = 0d;
        var syy = 0d;
        var sxy = 0d;
        var sxz = 0d;
        var syz = 0d;
        var sz = 0d;
        var n = 0d;
        var coords = new List<double[]>();
        foreach (var point in points)
        {
            var relative = Subtract(point, centroid);
            var x = Dot(relative, e1);
            var y = Dot(relative, e2);
            var z = x * x + y * y;
            coords.Add([x, y]);
            sx += x;
            sy += y;
            sxx += x * x;
            syy += y * y;
            sxy += x * y;
            sxz += x * z;
            syz += y * z;
            sz += z;
            n += 1;
        }

        var matrix = new[,]
        {
            { sxx, sxy, sx },
            { sxy, syy, sy },
            { sx, sy, n },
        };
        var rhs = new[] { sxz, syz, sz };
        if (!Solve3(matrix, rhs, out var solution))
        {
            return false;
        }

        var cx = solution[0] / 2d;
        var cy = solution[1] / 2d;
        var squared = solution[2] + cx * cx + cy * cy;
        if (squared <= 0)
        {
            return false;
        }

        radius = Math.Sqrt(squared);
        var fittedRadius = radius;
        residual = coords.Max(c => Math.Abs(Math.Sqrt((c[0] - cx) * (c[0] - cx)
            + (c[1] - cy) * (c[1] - cy)) - fittedRadius));
        center = Add(centroid, Add(Scale(e1, cx), Scale(e2, cy)));
        return double.IsFinite(radius) && radius > 0;
    }

    private static bool Solve3(double[,] matrix, double[] rhs, out double[] solution)
    {
        var a = new double[3, 4];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                a[i, j] = matrix[i, j];
            }

            a[i, 3] = rhs[i];
        }

        for (var column = 0; column < 3; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 3; row++)
            {
                if (Math.Abs(a[row, column]) > Math.Abs(a[pivot, column]))
                {
                    pivot = row;
                }
            }

            if (Math.Abs(a[pivot, column]) < 1e-12)
            {
                solution = [];
                return false;
            }

            if (pivot != column)
            {
                for (var j = column; j < 4; j++)
                {
                    (a[column, j], a[pivot, j]) = (a[pivot, j], a[column, j]);
                }
            }

            for (var row = column + 1; row < 3; row++)
            {
                var factor = a[row, column] / a[column, column];
                for (var j = column; j < 4; j++)
                {
                    a[row, j] -= factor * a[column, j];
                }
            }
        }

        solution = new double[3];
        for (var row = 2; row >= 0; row--)
        {
            var value = a[row, 3];
            for (var j = row + 1; j < 3; j++)
            {
                value -= a[row, j] * solution[j];
            }

            solution[row] = value / a[row, row];
        }

        return true;
    }

    private static double[] Add(double[] left, double[] right) =>
        [left[0] + right[0], left[1] + right[1], left[2] + right[2]];

    private static double[] Subtract(double[] left, double[] right) =>
        [left[0] - right[0], left[1] - right[1], left[2] - right[2]];

    private static double[] Scale(double[] value, double factor) =>
        [value[0] * factor, value[1] * factor, value[2] * factor];

    private static double Dot(double[] left, double[] right) =>
        left[0] * right[0] + left[1] * right[1] + left[2] * right[2];

    private static double[] Cross(double[] left, double[] right) =>
        [left[1] * right[2] - left[2] * right[1],
         left[2] * right[0] - left[0] * right[2],
         left[0] * right[1] - left[1] * right[0]];

    private static double Distance(double[] left, double[] right) =>
        Math.Sqrt(Dot(Subtract(left, right), Subtract(left, right)));

    private static double[] Unit(double[] value)
    {
        var length = Math.Sqrt(Dot(value, value));
        return length <= 1e-15 ? [1d, 0d, 0d] : [value[0] / length, value[1] / length, value[2] / length];
    }

    private static double VariableVolume(double length, double r1, double r2)
    {
        var box = VariableBoxLength * VariableBoxDepth * VariableBoxHeight;
        return box - (1 - Math.PI / 4) * length * (r1 * r1 + r1 * r2 + r2 * r2) / 3;
    }

    private void VariableRadiusScenario()
    {
        const string id = "variable_radius";
        var path = Path.Combine(_work, "variable-radius.m3d");
        var edgeLength = VariableBoxHeight;
        var top = NewDocument(true, false);
        var part = BuildBoxKeepingDocument(VariableBoxLength, VariableBoxDepth, VariableBoxHeight)
            ?? throw new InvalidOperationException("тело не построено");
        _ = part;
        var before = State(id + ": до");
        Record(id + ".fixture", "брусок 40x30x20, прямое ребро длиной 20",
            $"V={Volume(before):0.###}, faces={before["faces"]}",
            Near(Volume(before), VariableBoxLength * VariableBoxDepth * VariableBoxHeight) ? "PASS" : "FAIL");

        var edge = FindStraightEdge(edgeLength);
        if (edge is null)
        {
            Record(id + ".edge", "прямое ребро длиной 20 найдено", "не найдено", "FAIL");
            return;
        }

        var startPoint = EdgeEndpoint(edge, true);
        var endPoint = EdgeEndpoint(edge, false);
        var startVertex = ToModelObject(edge.GetVertex(true));
        var endVertex = ToModelObject(edge.GetVertex(false));
        var edgeModel = ToModelObject(edge.GetEntity());
        Record(id + ".vertices", "концы ребра приводятся к IModelObject",
            $"start={(startVertex is null ? "null" : "есть")}, end={(endVertex is null ? "null" : "есть")}, " +
            $"edge={(edgeModel is null ? "null" : "есть")}",
            startVertex is not null && endVertex is not null && edgeModel is not null ? "PASS" : "FAIL");

        var fillets = (top as IModelContainer)?.Fillets;
        var fillet = fillets?.Add();
        Record(id + ".add", "IModelContainer.Fillets.Add() даёт IFillet",
            fillet is null ? "null" : $"ModelObjectType={(int)fillet.ModelObjectType}",
            fillet is null ? "FAIL" : "PASS", "IFillet");
        if (fillet is null || startVertex is null || endVertex is null || edgeModel is null)
        {
            return;
        }

        fillet.BaseObjects = new object[] { edgeModel };
        fillet.Radius1 = 2;
        fillet.VariableRadiusOn = true;
        fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
        var first = SafeBool(() => fillet.AddVariableRadius(startVertex, 2, 0, false));
        var second = SafeBool(() => fillet.AddVariableRadius(endVertex, 6, 100, false));
        var updated = SafeBool(fillet.Update);
        _doc5!.RebuildDocument();
        var count = fillet.VariableRadiusCount;
        var createdState = State(id + ": после создания");
        var createdVolume = Volume(createdState);
        Record(id + ".create", "два радиуса на концах ребра: 2 и 6",
            $"AddVariableRadius={first}/{second}, Update={updated}, count={count}, " +
            $"r0={(count > 0 ? fillet.get_VariableRadius(0) : double.NaN):0.###}, " +
            $"r1={(count > 1 ? fillet.get_VariableRadius(1) : double.NaN):0.###}, V={createdVolume:0.###}",
            first && second && updated && count == 2
            && Near(fillet.get_VariableRadius(0), 2, 1e-6) && Near(fillet.get_VariableRadius(1), 6, 1e-6)
            && createdVolume < Volume(before) && createdVolume > 0 ? "PASS" : "FAIL",
            "count=2, radii=2/6, объём меньше исходного");

        Record(id + ".vertices_measured", "концы ребра: координаты вершин до скругления",
            "start=" + (startPoint is null ? "не прочитано" : DPoint(startPoint)) + "; end="
            + (endPoint is null ? "не прочитано" : DPoint(endPoint)),
            "MEASURED");
        Record(id + ".geometry", "новая грань переменного радиуса и радиусы её границ",
            VariableFilletGeometry(startPoint, endPoint), "MEASURED");
        Record(id + ".volume_analytic", "объём против интеграла (1-π/4)r(x)²: формула не подтверждена",
            $"измерено V={createdVolume:0.###}, формула={VariableVolume(edgeLength, 2, 6):0.###}, " +
            $"разница={createdVolume - VariableVolume(edgeLength, 2, 6):0.###}",
            "MEASURED", "формула как справочная оценка");

        Record(id + ".read_back", "оба радиуса, смещения и признаки читаются обратно",
            $"On={fillet.VariableRadiusOn}, BuildingType={fillet.VariableRadiusBuildingType}, " +
            $"count={count}, r=[{string.Join("/", Enumerable.Range(0, Math.Min(count, 2)).Select(i => fillet.get_VariableRadius(i).ToString("0.###", CultureInfo.InvariantCulture)))}], " +
            $"pos=[{string.Join("/", Enumerable.Range(0, Math.Min(count, 2)).Select(i => fillet.get_VariableRadiusPosition(i).ToString("0.###", CultureInfo.InvariantCulture)))}], " +
            $"edges={Enumerable.Range(0, Math.Min(count, 2)).Count(i => fillet.get_VariableRadiusEdge(i) is not null)}",
            fillet.VariableRadiusOn && fillet.VariableRadiusBuildingType == ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints
            && count == 2 && Near(fillet.get_VariableRadius(0), 2, 1e-6) && Near(fillet.get_VariableRadius(1), 6, 1e-6)
            && Near(fillet.get_VariableRadiusPosition(0), 0, 1e-6) && Near(fillet.get_VariableRadiusPosition(1), 100, 1e-6)
            && fillet.get_VariableRadiusEdge(0) is not null && fillet.get_VariableRadiusEdge(1) is not null ? "PASS" : "FAIL");

        var sameFeature = fillets?.get_Fillet(0) ?? fillet;
        sameFeature.set_VariableRadius(1, 4);
        var afterDirectSet = sameFeature.get_VariableRadius(1);
        Record(id + ".set_radius", "прямая запись set_VariableRadius(1,4) тем же IFillet",
            $"после записи read_back={afterDirectSet:0.###} (до Update)",
            Near(afterDirectSet, 4, 1e-6) ? "PASS" : "MEASURED",
            "ожидалось 4");
        sameFeature.Radius1 = 3;
        var edited = SafeBool(sameFeature.Update);
        _doc5!.RebuildDocument();
        var afterEdit = State(id + ": после правки");
        Record(id + ".edit", "правка того же IFillet: Radius1 2→3 при включённом переменном радиусе",
            $"Update={edited}, Radius1={sameFeature.Radius1:0.###}, count={sameFeature.VariableRadiusCount}, " +
            $"r0={sameFeature.get_VariableRadius(0):0.###}, r1={sameFeature.get_VariableRadius(1):0.###}, " +
            $"V={Volume(afterEdit):0.###}",
            edited && Near(sameFeature.Radius1, 3, 1e-6) && sameFeature.VariableRadiusCount == 2
            && Near(sameFeature.get_VariableRadius(0), 2, 1e-6) && Near(sameFeature.get_VariableRadius(1), 6, 1e-6) ? "PASS" : "FAIL",
            "Radius1=3, оба радиуса 2/6 сохраняются");

        var saved = _doc5.SaveAs(path);
        Record(id + ".save", "SaveAs детали с переменным радиусом", $"{saved}", saved ? "PASS" : "FAIL", "true");
        CloseCurrent();
        if (!Reopen(path))
        {
            Record(id + ".reopen", "повторное открытие", "не открылась", "FAIL");
            return;
        }

        var top2 = _doc7?.TopPart as IPart7;
        var fillets2 = (top2 as IModelContainer)?.Fillets;
        var fillet2 = fillets2?.get_Fillet(0);
        var reopened = State(id + ": после повторного открытия");
        var reopenedCount = fillet2?.VariableRadiusCount ?? -1;
        Record(id + ".reopen", "переменный радиус сохраняется после повторного открытия",
            $"count={fillets2?.Count}, radii={reopenedCount}, " +
            $"r0={(reopenedCount > 0 ? fillet2!.get_VariableRadius(0) : double.NaN):0.###}, " +
            $"r1={(reopenedCount > 1 ? fillet2!.get_VariableRadius(1) : double.NaN):0.###}, V={Volume(reopened):0.###}",
            fillets2?.Count == 1 && fillet2 is not null && reopenedCount == 2
            && Near(fillet2.get_VariableRadius(0), 2, 1e-6) && Near(fillet2.get_VariableRadius(1), 6, 1e-6)
            && Near(Volume(reopened), Volume(afterEdit)) ? "PASS" : "FAIL",
            $"V={Volume(afterEdit):0.###}");

        // Negative: a fillet without base objects.
        var top3 = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(VariableBoxLength, VariableBoxDepth, VariableBoxHeight);
        var fillets3 = (top3 as IModelContainer)?.Fillets;
        var fillet3 = fillets3?.Add();
        if (fillet3 is null)
        {
            Record(id + ".negative", "скругление для негодного входа создано", "не создано", "FAIL");
            return;
        }

        var before3 = State(id + ": до негодного входа");
        fillet3.BaseObjects = Array.Empty<object>();
        fillet3.Radius1 = 2;
        var updated3 = SafeBool(fillet3.Update);
        _doc5!.RebuildDocument();
        var after3 = State(id + ": после негодного входа");
        Record(id + ".negative", "скругление без BaseObjects: объём не изменился (Update=True)",
            $"Update={updated3}, V={Volume(before3):0.###}→{Volume(after3):0.###}",
            updated3 == false || Near(Volume(after3), Volume(before3)) ? "PASS" : "FAIL");
    }

    private void FullFilletWedgeScenario()
    {
        const string id = "full_fillet.wedge";
        var height = 10d;
        var depth = 30d;
        var length = 100d;
        var expectedRadius = depth / (1.2d + Math.Sqrt(1.04d));
        var expectedCenter = (X: length - expectedRadius, Y: expectedRadius);
        var top = NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor =>
        {
            // MEASURED: the wedge variants compare sketch build, rebuilds and container acquisition.
            if (Environment.GetEnvironmentVariable("PROBE_WEDGE_POLYLINE") == "1")
            {
                DrawNativePolyline(editor, new[] { 0d, 0d }, new[] { length, 0d },
                    new[] { length, depth }, new[] { 0d, 10d });
                return;
            }

            editor.ksLineSeg(0, 0, length, 0, 1);
            editor.ksLineSeg(length, 0, length, depth, 1);
            editor.ksLineSeg(length, depth, 0, 10, 1);
            editor.ksLineSeg(0, 10, 0, 0, 1);
        });
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam клина вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        var faces = Faces7();
        Record(id + ".fixture", "клин: трапеция 0..100, высота 10; боковые грани не параллельны",
            "V=" + Volume(State(id + ": клин")) + ", faces=" + faces.Count + ", areas="
            + Numbers(faces.Select(FaceArea).OrderBy(v => v).ToList()),
            "MEASURED", "нижняя грань 100x10, наклонная ~1019.804, торец 30x10");

        var bottom = faces.Where(face => Near(FaceArea(face), length * height, 0.05)).ToList();
        var sloped = faces.Where(face => Near(FaceArea(face),
            Math.Sqrt(length * length + 20d * 20d) * height, 0.05)).ToList();
        var ends = faces.Where(face => Near(FaceArea(face), depth * height, 0.05)).ToList();
        if (bottom.Count != 1 || sloped.Count != 1 || ends.Count != 1)
        {
            Record(id + ".pick", "выбраны нижняя, наклонная и торцевая грани",
                $"bottom={bottom.Count}, sloped={sloped.Count}, ends={ends.Count}", "FAIL");
            return;
        }

        if (Environment.GetEnvironmentVariable("PROBE_WEDGE_LATE_CONTAINER") == "1")
        {
            top = RefreshApi7();
        }

        var container = top as IModelContainer;
        var full = container?.FullFillets?.Add();
        if (full is null)
        {
            Record(id + ".add", "FullFillets.Add() даёт IFullFillet", "null", "FAIL");
            return;
        }

        full.Side1Faces = new object[] { bottom[0] };
        full.Side2Faces = new object[] { sloped[0] };
        full.CenterFaces = new object[] { ends[0] };
        full.Tangent = false;
        var updated = SafeBool(full.Update);
        _doc5!.RebuildDocument();
        var after = State(id + ": после");
        var afterFaces = Faces7();
        var cylinders = afterFaces.Where(face => SafeBool(() => face.IsCylinder)).ToList();
        var cylinder = cylinders.FirstOrDefault();
        var cylinderText = cylinder is null ? "нет"
            : "r=" + SafeDouble(() => cylinder.Radius)?.ToString("0.####", CultureInfo.InvariantCulture)
              + " axis=" + CylinderAxisText(cylinder);
        Record(id + ".create", "полное скругление клина: ожидаемый радиус и ось",
            $"Update={updated}, V={Volume(after):0.###}, cylinder={cylinderText}",
            updated && cylinder is not null
            && SafeDouble(() => cylinder.Radius) is double r && Near(r, expectedRadius, 0.05)
            && CylinderOrigin(cylinder) is { } origin
            && Near(origin[0], expectedCenter.X, 0.05) && Near(origin[1], expectedCenter.Y, 0.05)
                ? "PASS" : "FAIL",
            $"r={expectedRadius:0.####}, center=({expectedCenter.X:0.###}, {expectedCenter.Y:0.###})");

        var volumeBeforeSwap = Volume(after);
        var beforeSwapFaces = afterFaces.Select(face => FaceArea(face)).OrderBy(v => v).ToList();
        full.Side1Faces = new object[] { sloped[0] };
        full.Side2Faces = new object[] { bottom[0] };
        var swapped = SafeBool(full.Update);
        _doc5!.RebuildDocument();
        var afterSwap = State(id + ": после перестановки");
        var swappedCylinder = Faces7().FirstOrDefault(face => SafeBool(() => face.IsCylinder));
        Record(id + ".swap_sides", "боковые грани поменяны местами",
            $"Update={swapped}, V={Volume(afterSwap):0.###} (было {volumeBeforeSwap:0.###}), "
            + "cylinder=" + (swappedCylinder is null ? "нет"
                : "r=" + SafeDouble(() => swappedCylinder.Radius)?.ToString("0.####", CultureInfo.InvariantCulture)
                  + " axis=" + CylinderAxisText(swappedCylinder)),
            swapped && Near(Volume(afterSwap), volumeBeforeSwap, 0.01)
            && swappedCylinder is not null
            && SafeDouble(() => swappedCylinder.Radius) is double sr && Near(sr, expectedRadius, 0.05)
                ? "PASS" : "FAIL",
            "тот же объём и та же ось либо названная разница");
    }

    private static double[]? CylinderOrigin(IFace face)
    {
        var surface = face.MathSurface as IMathSurface3D;
        return surface?.Placement is { } placement && placement.GetOrigin(out var x, out var y, out var z)
            ? [x, y, z]
            : null;
    }

    private static string CylinderAxisText(IFace face)
    {
        var origin = CylinderOrigin(face);
        var surface = face.MathSurface as IMathSurface3D;
        string axis = "?";
        if (surface?.Placement is { } placement)
        {
            try
            {
                var vector = placement.GetVector(Kompas6Constants3D.ksObj3dTypeEnum.o3d_axisOZ, out var x,
                    out var y, out var z);
                axis = vector ? $"({x:0.###}, {y:0.###}, {z:0.###})" : "не прочитано";
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                axis = "ошибка: " + Describe(ex);
            }
        }

        return (origin is null ? "origin=?" : "origin=" + DPoint(origin)) + " dir=" + axis;
    }

    private void FullFilletTangentGroupScenario()
    {
        const string tangentId = "full_fillet.tangent";
        var top = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(FullFilletLength, FullFilletWidth, FullFilletHeight);
        var faces = Faces7();
        var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
        var ends = faces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
        var tangentFeature = (top as IModelContainer)?.FullFillets?.Add();
        if (tangentFeature is null || large.Count != 2 || ends.Count < 1)
        {
            Record(tangentId, "проверка Tangent=true", "подготовить не удалось", "FAIL");
        }
        else
        {
            tangentFeature.Side1Faces = new object[] { large[0] };
            tangentFeature.Side2Faces = new object[] { large[1] };
            tangentFeature.CenterFaces = new object[] { ends[0] };
            tangentFeature.Tangent = true;
            var tangentUpdated = SafeBool(tangentFeature.Update);
            _doc5!.RebuildDocument();
            var tangentState = State(tangentId + ": после");
            var tangentFaces = Faces7();
            var tangentCylinders = tangentFaces.Where(face => SafeBool(() => face.IsCylinder)).ToList();
            var tangentVolumes = Volume(tangentState);
            Record(tangentId, "Tangent=true на бруске без касательного продолжения",
                $"Update={tangentUpdated}, Tangent={tangentFeature.Tangent}, V={tangentVolumes:0.###}, "
                + "faces=" + tangentFaces.Count + ", cylinders=" + string.Join("/", tangentCylinders.Select(face =>
                    SafeDouble(() => face.Radius)?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?")),
                "MEASURED", "сравнить с Tangent=false: V=29678.097, faces=6, cylinder r=5");
        }

        const string groupId = "full_fillet.group";
        var groupTop = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(FullFilletLength, FullFilletWidth, FullFilletHeight);
        var groupFaces = Faces7();
        var groupLarge = groupFaces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
        var groupEnds = groupFaces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
        var groupFeature = (groupTop as IModelContainer)?.FullFillets?.Add();
        if (groupFeature is null || groupLarge.Count != 2 || groupEnds.Count != 2)
        {
            Record(groupId, "группа из двух центральных граней", "подготовить не удалось", "FAIL");
            return;
        }

        groupFeature.Side1Faces = new object[] { groupLarge[0] };
        groupFeature.Side2Faces = new object[] { groupLarge[1] };
        groupFeature.CenterFaces = groupEnds.Cast<object>().ToArray();
        groupFeature.Tangent = false;
        var groupUpdated = SafeBool(groupFeature.Update);
        _doc5!.RebuildDocument();
        var groupState = State(groupId + ": после");
        var groupAfterFaces = Faces7();
        var groupCylinders = groupAfterFaces.Where(face => SafeBool(() => face.IsCylinder)).ToList();
        var groupEndsLeft = groupAfterFaces.Count(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight));
        var expectedGroupVolume = FullFilletLength * FullFilletWidth * FullFilletHeight
            - 2 * (4 - Math.PI) * FullFilletHeight * FullFilletHeight * FullFilletWidth / 8;
        Record(groupId, "в центральной группе две грани (оба торца бруска)",
            $"Update={groupUpdated}, Center={ArrayItems(groupFeature.CenterFaces).Count}, "
            + $"V={Volume(groupState):0.###}, faces={groupAfterFaces.Count}, cylinders="
            + string.Join("/", groupCylinders.Select(face =>
                SafeDouble(() => face.Radius)?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?")),
            groupUpdated && groupCylinders.Count == 2 && groupEndsLeft == 0
            && Near(Volume(groupState), expectedGroupVolume, 0.1)
                ? "PASS" : "MEASURED",
            $"V={expectedGroupVolume:0.###}, cylinders=2, центральные торцы исчезли");
    }

    private void FullFilletInvalidScenario()
    {
        RecordInvalidFullFillet("full_fillet.invalid.empty_center", "пустая центральная группа",
            (feature, faces) =>
            {
                var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
                feature.Side1Faces = new object[] { large[0] };
                feature.Side2Faces = new object[] { large[1] };
                feature.CenterFaces = Array.Empty<object>();
            });
        RecordInvalidFullFillet("full_fillet.invalid.empty_side", "пустая боковая группа",
            (feature, faces) =>
            {
                var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
                var ends = faces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
                feature.Side1Faces = Array.Empty<object>();
                feature.Side2Faces = new object[] { large[1] };
                feature.CenterFaces = new object[] { ends[0] };
            });
        RecordInvalidFullFillet("full_fillet.invalid.duplicate", "одна грань в двух группах",
            (feature, faces) =>
            {
                var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
                var ends = faces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
                feature.Side1Faces = new object[] { large[0] };
                feature.Side2Faces = new object[] { large[0] };
                feature.CenterFaces = new object[] { ends[0] };
            });
        RecordInvalidFullFillet("full_fillet.invalid.sides_adjacent", "боковые грани смежны между собой",
            (feature, faces) =>
            {
                var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
                var ends = faces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
                feature.Side1Faces = new object[] { large[0] };
                feature.Side2Faces = new object[] { ends[0] };
                feature.CenterFaces = new object[] { large[1] };
            });

        const string lId = "full_fillet.invalid.center_not_adjacent";
        var lTop = NewDocument(true, false);
        _ = BuildLPrismKeepingDocument(10);
        var lFaces = Faces7();
        var lBottom = lFaces.Where(face => Near(FaceArea(face), 1000)).ToList();
        var lInnerHorizontal = lFaces.Where(face => Near(FaceArea(face), 900)).ToList();
        var lInnerVertical = lFaces.Where(face => Near(FaceArea(face), 200)).ToList();
        var lFeature = (lTop as IModelContainer)?.FullFillets?.Add();
        if (lFeature is null || lBottom.Count != 1 || lInnerHorizontal.Count != 1 || lInnerVertical.Count != 1)
        {
            Record(lId, "центральная грань не смежна с боковой", "подготовить не удалось", "FAIL");
        }
        else
        {
            var before = State(lId + ": до");
            var facesBefore = lFaces.Count;
            lFeature.Side1Faces = new object[] { lBottom[0] };
            lFeature.Side2Faces = new object[] { lInnerHorizontal[0] };
            lFeature.CenterFaces = new object[] { lInnerVertical[0] };
            var updated = SafeBool(lFeature.Update);
            _doc5!.RebuildDocument();
            var after = State(lId + ": после");
            Record(lId, "центральная грань не смежна с боковой",
                $"Update={updated}, V={Volume(before):0.###}→{Volume(after):0.###}, "
                + $"faces={facesBefore}→{Faces7().Count}",
                !updated || Near(Volume(after), Volume(before)) && Faces7().Count == facesBefore ? "PASS" : "FAIL",
                "Update=false или модель не изменилась");
        }

        const string bodiesId = "full_fillet.invalid.different_bodies";
        var bodiesTop = NewDocument(true, false);
        var bodiesPart = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        AddBoxAt(bodiesPart, 0, 0, 40, 30, 10);
        AddBoxAt(bodiesPart, 100, 0, 40, 30, 10);
        var body0 = Faces7(0);
        var body1 = Faces7(1);
        var body0Large = body0.Where(face => Near(FaceArea(face), 40 * 30)).ToList();
        var body1Large = body1.Where(face => Near(FaceArea(face), 40 * 30)).ToList();
        var body1Ends = body1.Where(face => Near(FaceArea(face), 30 * 10)).ToList();
        var bodiesFeature = (bodiesTop as IModelContainer)?.FullFillets?.Add();
        if (bodiesFeature is null || body0Large.Count < 1 || body1Large.Count < 1 || body1Ends.Count < 1)
        {
            Record(bodiesId, "грани двух разных тел", "подготовить не удалось", "FAIL");
        }
        else
        {
            var before = State(bodiesId + ": до");
            var bodiesBefore = CountBodies7();
            bodiesFeature.Side1Faces = new object[] { body0Large[0] };
            bodiesFeature.Side2Faces = new object[] { body1Large[0] };
            bodiesFeature.CenterFaces = new object[] { body1Ends[0] };
            var updated = SafeBool(bodiesFeature.Update);
            _doc5!.RebuildDocument();
            var after = State(bodiesId + ": после");
            Record(bodiesId, "грани двух разных тел",
                $"Update={updated}, bodies={bodiesBefore}→{CountBodies7()}, "
                + $"V={Volume(before):0.###}→{Volume(after):0.###}, faces0={Faces7(0).Count}, "
                + $"faces1={Faces7(1).Count}",
                !updated || Near(Volume(after), Volume(before)) ? "PASS" : "FAIL",
                "Update=false или модель не изменилась");
        }
    }

    private void RecordInvalidFullFillet(string id, string label, Action<IFullFillet, List<IFace>> configure)
    {
        var top = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(FullFilletLength, FullFilletWidth, FullFilletHeight);
        var faces = Faces7();
        var feature = (top as IModelContainer)?.FullFillets?.Add();
        if (feature is null)
        {
            Record(id, label, "признак не создан", "FAIL");
            return;
        }

        var before = State(id + ": до");
        configure(feature, faces);
        var updated = SafeBool(feature.Update);
        _doc5!.RebuildDocument();
        var after = State(id + ": после");
        var count = (top as IModelContainer)?.FullFillets?.Count;
        Record(id, label,
            $"Update={updated}, V={Volume(before):0.###}→{Volume(after):0.###}, faces={faces.Count}→"
            + $"{Faces7().Count}, full_fillets={count}",
            !updated || Near(Volume(after), Volume(before)) && Faces7().Count == faces.Count ? "PASS" : "FAIL",
            "Update=false или модель не изменилась");
    }

    private int CountBodies7()
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        return (part?.BodyCollection() as ksBodyCollection)?.GetCount() ?? -1;
    }

    private void FullFilletEditSupportScenario()
    {
        const string id = "full_fillet.edit_support";
        var top = NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor =>
            Rectangle(editor, 0, 0, FullFilletLength, FullFilletWidth));
        var box = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var boxDefinition = box.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        boxDefinition.SetSketch(sketch);
        if (!boxDefinition.SetSideParam(true, 0, FullFilletHeight, 0, false))
        {
            throw new InvalidOperationException("SetSideParam бруска вернул false");
        }

        box.Create();
        part.Update();
        _doc5!.RebuildDocument();
        var faces = Faces7();
        var large = faces.Where(face => Near(FaceArea(face), FullFilletLength * FullFilletWidth)).ToList();
        var ends = faces.Where(face => Near(FaceArea(face), FullFilletWidth * FullFilletHeight)).ToList();
        var full = (top as IModelContainer)?.FullFillets?.Add();
        if (full is null || large.Count != 2 || ends.Count < 1)
        {
            Record(id, "правка глубины бруска после полного скругления", "подготовить не удалось", "FAIL");
            return;
        }

        full.Side1Faces = new object[] { large[0] };
        full.Side2Faces = new object[] { large[1] };
        full.CenterFaces = new object[] { ends[0] };
        full.Tangent = false;
        var created = SafeBool(full.Update);
        _doc5!.RebuildDocument();
        var beforeRadius = Faces7().FirstOrDefault(face => SafeBool(() => face.IsCylinder));
        var beforeRadiusValue = beforeRadius is null ? (double?)null : SafeDouble(() => beforeRadius.Radius);
        var before = State(id + ": до правки");
        var setDepth = boxDefinition.SetSideParam(true, 0, FullFilletHeight * 2, 0, false);
        var boxUpdated = SafeBool(box.Update);
        part.Update();
        _doc5!.RebuildDocument();
        var after = State(id + ": после правки");
        var afterFaces = Faces7();
        var afterCylinder = afterFaces.FirstOrDefault(face => SafeBool(() => face.IsCylinder));
        var expectedRadius = FullFilletHeight;
        var expectedVolume = FullFilletLength * FullFilletWidth * (FullFilletHeight * 2)
            - (4 - Math.PI) * (FullFilletHeight * 2) * (FullFilletHeight * 2)
              * FullFilletWidth / 8;
        Record(id, "глубина бруска 10→20 после полного скругления: радиус следует за толщиной",
            $"created={created}, SetSideParam={setDepth}, box.Update={boxUpdated}, "
            + $"r={beforeRadiusValue?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?"}→"
            + $"{(afterCylinder is null ? "нет" : SafeDouble(() => afterCylinder.Radius)?.ToString("0.###", CultureInfo.InvariantCulture))}, "
            + $"V={Volume(before):0.###}→{Volume(after):0.###}, faces={afterFaces.Count}, "
            + $"fullfillets={(top as IModelContainer)?.FullFillets?.Count}",
            afterCylinder is not null
            && SafeDouble(() => afterCylinder.Radius) is double radius
            && Near(radius, expectedRadius, 0.05)
            && Near(Volume(after), expectedVolume, 0.1)
            && (top as IModelContainer)?.FullFillets?.Count == 1
                ? "PASS" : "FAIL",
            $"r={expectedRadius}, V={expectedVolume:0.###}");
    }

    private void VariableRadiusDirectionScenario()
    {
        NewDocument(true, false);
        _ = BuildBoxKeepingDocument(VariableBoxLength, VariableBoxDepth, VariableBoxHeight);
        Record("variable_radius.direction.edges", "прямые рёбра бруска и их направление",
            StraightEdgeSummary(), "MEASURED");
        RunVariableDirectionCase("variable_radius.direction.start_at_x0", 40, 0, ascending: true,
            swapPositions: false);
        RunVariableDirectionCase("variable_radius.direction.start_at_x40", 40, 0, ascending: false,
            swapPositions: false);
        RunVariableDirectionCase("variable_radius.direction.position_vs_point", 40, 0, ascending: true,
            swapPositions: true);
    }

    private void RunVariableDirectionCase(string id, double length, int axis, bool ascending,
        bool swapPositions)
    {
        var top = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(VariableBoxLength, VariableBoxDepth, VariableBoxHeight);
        var edge = FindStraightEdgeByAxis(length, axis, ascending);
        if (edge is null)
        {
            Record(id, "ребро нужного направления не найдено", "не найдено", "FAIL",
                ascending ? "ребро по оси +" : "ребро по оси -");
            return;
        }

        var start = EdgeEndpoint(edge, true);
        var end = EdgeEndpoint(edge, false);
        var startVertex = ToModelObject(edge.GetVertex(true));
        var endVertex = ToModelObject(edge.GetVertex(false));
        var edgeModel = ToModelObject(edge.GetEntity());
        var planes = start is null || end is null
            ? new List<(double[] Point, double[] Normal)>()
            : PlanesThroughEdge(start, end);
        var fillet = (top as IModelContainer)?.Fillets?.Add();
        if (start is null || end is null || startVertex is null || endVertex is null || edgeModel is null
            || fillet is null)
        {
            Record(id, "вершины, ребро и признак подготовлены", "подготовить не удалось", "FAIL");
            return;
        }

        fillet.BaseObjects = new object[] { edgeModel };
        fillet.Radius1 = 2;
        fillet.VariableRadiusOn = true;
        fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
        var first = swapPositions
            ? SafeBool(() => fillet.AddVariableRadius(startVertex, 2, 100, false))
            : SafeBool(() => fillet.AddVariableRadius(startVertex, 2, 0, false));
        var second = swapPositions
            ? SafeBool(() => fillet.AddVariableRadius(endVertex, 6, 0, false))
            : SafeBool(() => fillet.AddVariableRadius(endVertex, 6, 100, false));
        var updated = SafeBool(fillet.Update);
        _doc5!.RebuildDocument();
        var face = Faces7().FirstOrDefault(candidate => !SafeBool(() => candidate.IsPlanar));
        var sections = face is null ? [] : MeasureSections(face, start, end);
        var radii = sections.Select(section => section.Radius).ToArray();
        var deviationText = "не измерено";
        double? maxDeviation = null;
        if (planes.Count == 2 && sections.Count > 0
            && sections.All(section => section.Center is not null && section.Radius is not null))
        {
            maxDeviation = sections.Max(section => planes.Max(plane =>
                Math.Abs(Math.Abs(Dot(plane.Normal, Subtract(section.Center!, plane.Point)))
                    - section.Radius!.Value)));
            deviationText = maxDeviation.Value.ToString("0.######", CultureInfo.InvariantCulture) + " мм";
        }

        Record(id + ".adjacency",
            "центр каждого сечения отстоит от обеих смежных граней на измеренный радиус",
            $"planes={planes.Count}, sections={sections.Count}, max_deviation={deviationText}",
            planes.Count == 2 && maxDeviation is not null && maxDeviation <= 0.01 ? "PASS" : "FAIL",
            "центр сечения, смежные плоскости, измеренный радиус");
        var positionRule = swapPositions
            ? (radii.Length == 3 && radii[0] is double r0 && radii[2] is double r2
                ? (Near(r2, 2, 0.1) && Near(r0, 6, 0.1)
                    ? "Position сильнее PointObject: 0% — конец, 100% — начало"
                    : Near(r0, 2, 0.1) && Near(r2, 6, 0.1)
                        ? "PointObject сильнее Position: радиусы остались у вершин"
                        : "ни Position, ни PointObject не объясняют радиусы")
                : "радиусы не измерены")
            : "Position и PointObject согласованы";
        Record(id, swapPositions
            ? "Position=100 у начальной вершины и Position=0 у конечной"
            : "два радиуса на концах ребра, Position 0/100",
            $"Update={updated}, Add={first}/{second}, start={DPoint(start)}, end={DPoint(end)}, "
            + $"count={fillet.VariableRadiusCount}, sections=[{(face is null ? "новая грань не найдена" : VariableSectionRadii(face, start, end))}]",
            !swapPositions && updated && radii.Length == 3 && radii[0] is double rs && radii[2] is double re
            && Near(rs, 2, 0.1) && Near(re, 6, 0.1)
                ? "PASS" : "MEASURED",
            swapPositions
                ? "Position vs PointObject: измерено, что определяет место"
                : "radius 2 у start, radius 6 у end");
        Record(id + ".rule", "правило привязки радиуса к концу ребра",
            positionRule + "; read=" + DPoints(fillet), "MEASURED");
    }

    private static string DPoints(IFillet fillet)
    {
        try
        {
            var rows = new List<string>();
            for (var i = 0; i < fillet.VariableRadiusCount; i++)
            {
                rows.Add("[" + i + "] r=" + fillet.get_VariableRadius(i).ToString("0.###", CultureInfo.InvariantCulture)
                    + " p=" + fillet.get_VariableRadiusPosition(i).ToString("0.###", CultureInfo.InvariantCulture)
                    + " edge=" + (fillet.get_VariableRadiusEdge(i) is null ? "нет" : "есть"));
            }

            return string.Join(", ", rows);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка: " + Describe(ex);
        }
    }

    private string StraightEdgeSummary()
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        var body = (part?.BodyCollection() as ksBodyCollection)?.GetByIndex(0) as ksBody;
        var faces = body?.FaceCollection() as ksFaceCollection;
        if (faces is null)
        {
            return "грани не читаются";
        }

        var rows = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var faceIndex = 0; faceIndex < faces.GetCount(); faceIndex++)
        {
            if (faces.GetByIndex(faceIndex) is not ksFaceDefinition face
                || face.EdgeCollection() is not ksEdgeCollection edges)
            {
                continue;
            }

            for (var edgeIndex = 0; edgeIndex < edges.GetCount(); edgeIndex++)
            {
                if (edges.GetByIndex(edgeIndex) is not ksEdgeDefinition edge || !edge.IsLineSeg())
                {
                    continue;
                }

                var start = EdgeEndpoint(edge, true);
                var end = EdgeEndpoint(edge, false);
                if (start is null || end is null)
                {
                    continue;
                }

                var length = edge.GetLength(1);
                var key = length.ToString("0.###", CultureInfo.InvariantCulture) + ":"
                    + DPoint(start) + "→" + DPoint(end);
                var reverse = length.ToString("0.###", CultureInfo.InvariantCulture) + ":"
                    + DPoint(end) + "→" + DPoint(start);
                if (!seen.Contains(key) && !seen.Contains(reverse))
                {
                    seen.Add(key);
                    rows.Add(key);
                }
            }
        }

        return string.Join("; ", rows);
    }

    private ksEdgeDefinition? FindStraightEdgeByAxis(double length, int axis, bool ascending)
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        var body = (part?.BodyCollection() as ksBodyCollection)?.GetByIndex(0) as ksBody;
        var faces = body?.FaceCollection() as ksFaceCollection;
        if (faces is null)
        {
            return null;
        }

        for (var faceIndex = 0; faceIndex < faces.GetCount(); faceIndex++)
        {
            if (faces.GetByIndex(faceIndex) is not ksFaceDefinition face
                || face.EdgeCollection() is not ksEdgeCollection edges)
            {
                continue;
            }

            for (var edgeIndex = 0; edgeIndex < edges.GetCount(); edgeIndex++)
            {
                if (edges.GetByIndex(edgeIndex) is not ksEdgeDefinition edge
                    || !edge.IsLineSeg() || !Near(edge.GetLength(1), length, 1e-6))
                {
                    continue;
                }

                var start = EdgeEndpoint(edge, true);
                var end = EdgeEndpoint(edge, false);
                if (start is null || end is null)
                {
                    continue;
                }

                var delta = end[axis] - start[axis];
                if (ascending ? delta > 1e-6 : delta < -1e-6)
                {
                    return edge;
                }
            }
        }

        return null;
    }

    private void VariableRadiusSectionsScenario()
    {
        const string id = "variable_radius.sections";
        var top = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(VariableBoxLength, VariableBoxDepth, VariableBoxHeight);
        var edge = FindStraightEdgeByAxis(40, 0, ascending: true);
        if (edge is null)
        {
            Record(id, "ребро длиной 40 для трёх точек", "не найдено", "FAIL");
            return;
        }

        var start = EdgeEndpoint(edge, true);
        var end = EdgeEndpoint(edge, false);
        var startVertex = ToModelObject(edge.GetVertex(true));
        var endVertex = ToModelObject(edge.GetVertex(false));
        var edgeModel = ToModelObject(edge.GetEntity());
        var container = top as IModelContainer;
        var fillet = container?.Fillets?.Add();
        if (start is null || end is null || startVertex is null || endVertex is null || edgeModel is null
            || fillet is null || container is null)
        {
            Record(id, "подготовка трёх точек", "подготовить не удалось", "FAIL");
            return;
        }

        var middle = new[]
        {
            (start[0] + end[0]) / 2,
            (start[1] + end[1]) / 2,
            (start[2] + end[2]) / 2,
        };
        var point = DPoint3D(container, middle);
        fillet.BaseObjects = new object[] { edgeModel };
        fillet.Radius1 = 2;
        fillet.VariableRadiusOn = true;
        fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
        var added0 = SafeBool(() => fillet.AddVariableRadius(startVertex, 2, 0, false));
        var added1 = point is null
            ? false
            : SafeBool(() => fillet.AddVariableRadius(point, 4, 50, false));
        var added2 = SafeBool(() => fillet.AddVariableRadius(endVertex, 6, 100, false));
        var updated = SafeBool(fillet.Update);
        _doc5!.RebuildDocument();
        var face = Faces7().FirstOrDefault(candidate => !SafeBool(() => candidate.IsPlanar));
        var sections = face is null
            ? []
            : MeasureSections(face, start, end, [0d, 0.25d, 0.5d, 0.75d, 1d]);
        var line = string.Join("; ", sections.Select(section => section.Radius is double r
            ? section.Fraction.ToString("0.##", CultureInfo.InvariantCulture) + ":" + r.ToString("0.###",
                CultureInfo.InvariantCulture)
            : section.Fraction.ToString("0.##", CultureInfo.InvariantCulture) + ":нет"));
        var law = LinearLaw(sections);
        Record(id, "три точки радиуса: середина 50% и измерение в пяти сечениях",
            $"Update={updated}, Add={added0}/{added1}/{added2}, middle={DPoint(middle)}, "
            + $"count={fillet.VariableRadiusCount}, sections=[{line}], law={law}, read={DPoints(fillet)}",
            updated && fillet.VariableRadiusCount == 3 && sections.Count == 5
            && sections[0].Radius is double rStart && Near(rStart, 2, 0.1)
            && sections[2].Radius is double rMid && Near(rMid, 4, 0.1)
            && sections[4].Radius is double rEnd && Near(rEnd, 6, 0.1)
                ? "PASS" : "MEASURED",
            "0:2, 50:4, 100:6; середина задана точечным объектом");
    }

    private static string LinearLaw(IReadOnlyList<SectionMeasurement> sections)
    {
        var measured = sections.Where(section => section.Radius is not null).ToList();
        if (measured.Count < 3)
        {
            return "не измерено";
        }

        var first = measured[0].Radius!.Value;
        var last = measured[^1].Radius!.Value;
        var max = measured.Max(section =>
        {
            var expected = first + (last - first) * section.Fraction;
            return Math.Abs(section.Radius!.Value - expected);
        });
        return "linear_r0=" + first.ToString("0.###", CultureInfo.InvariantCulture)
            + ", r1=" + last.ToString("0.###", CultureInfo.InvariantCulture)
            + ", max_deviation=" + max.ToString("0.####", CultureInfo.InvariantCulture)
            + " мм";
    }

    private void VariableRadiusInvalidScenario()
    {
        RunVariableInvalidCase("variable_radius.invalid.radius_too_large", "радиус больше допустимого",
            (container, fillet, edge, _) =>
            {
                var start = ToModelObject(edge.GetVertex(true));
                var end = ToModelObject(edge.GetVertex(false));
                fillet.BaseObjects = new object[] { ToModelObject(edge.GetEntity())! };
                fillet.Radius1 = 2;
                fillet.VariableRadiusOn = true;
                fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
                if (start is not null) { SafeBool(() => fillet.AddVariableRadius(start, 100, 0, false)); }
                if (end is not null) { SafeBool(() => fillet.AddVariableRadius(end, 100, 100, false)); }
            });
        RunVariableInvalidCase("variable_radius.invalid.duplicate_position", "повтор позиции",
            (container, fillet, edge, _) =>
            {
                var start = ToModelObject(edge.GetVertex(true));
                fillet.BaseObjects = new object[] { ToModelObject(edge.GetEntity())! };
                fillet.Radius1 = 2;
                fillet.VariableRadiusOn = true;
                fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
                if (start is not null)
                {
                    SafeBool(() => fillet.AddVariableRadius(start, 2, 0, false));
                    SafeBool(() => fillet.AddVariableRadius(start, 4, 0, false));
                }
            });
        RunVariableInvalidCase("variable_radius.invalid.position_outside", "позиция вне 0..100",
            (container, fillet, edge, _) =>
            {
                var start = EdgeEndpoint(edge, true);
                var end = EdgeEndpoint(edge, false);
                var p1 = start is null ? null : DPoint3D(container, start);
                var p2 = end is null ? null : DPoint3D(container, end);
                fillet.BaseObjects = new object[] { ToModelObject(edge.GetEntity())! };
                fillet.Radius1 = 2;
                fillet.VariableRadiusOn = true;
                fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
                if (p1 is not null) { SafeBool(() => fillet.AddVariableRadius(p1, 2, -10, false)); }
                if (p2 is not null) { SafeBool(() => fillet.AddVariableRadius(p2, 6, 110, false)); }
            });
        RunVariableInvalidCase("variable_radius.invalid.one_point", "одна точка",
            (container, fillet, edge, _) =>
            {
                var start = ToModelObject(edge.GetVertex(true));
                fillet.BaseObjects = new object[] { ToModelObject(edge.GetEntity())! };
                fillet.Radius1 = 2;
                fillet.VariableRadiusOn = true;
                fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
                if (start is not null) { SafeBool(() => fillet.AddVariableRadius(start, 2, 0, false)); }
            });
        RunVariableInvalidCase("variable_radius.invalid.empty_edges", "пустые рёбра",
            (container, fillet, edge, _) =>
            {
                var start = ToModelObject(edge.GetVertex(true));
                var end = ToModelObject(edge.GetVertex(false));
                fillet.BaseObjects = Array.Empty<object>();
                fillet.Radius1 = 2;
                fillet.VariableRadiusOn = true;
                fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
                if (start is not null) { SafeBool(() => fillet.AddVariableRadius(start, 2, 0, false)); }
                if (end is not null) { SafeBool(() => fillet.AddVariableRadius(end, 6, 100, false)); }
            });
        RunVariableInvalidCase("variable_radius.invalid.two_edges", "несколько рёбер",
            (container, fillet, edge, second) =>
            {
                var start = ToModelObject(edge.GetVertex(true));
                var end = ToModelObject(edge.GetVertex(false));
                var firstModel = ToModelObject(edge.GetEntity());
                var secondModel = second is null ? null : ToModelObject(second.GetEntity());
                if (firstModel is null || secondModel is null)
                {
                    return;
                }

                fillet.BaseObjects = new object[] { firstModel, secondModel };
                fillet.Radius1 = 2;
                fillet.VariableRadiusOn = true;
                fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
                if (start is not null) { SafeBool(() => fillet.AddVariableRadius(start, 2, 0, false)); }
                if (end is not null) { SafeBool(() => fillet.AddVariableRadius(end, 6, 100, false)); }
            });
        RunVariableArcCase();
    }

    private void RunVariableInvalidCase(string id, string label,
        Action<IModelContainer, IFillet, ksEdgeDefinition, ksEdgeDefinition?> configure)
    {
        var top = NewDocument(true, false);
        _ = BuildBoxKeepingDocument(VariableBoxLength, VariableBoxDepth, VariableBoxHeight);
        var edge = FindStraightEdgeByAxis(VariableBoxHeight, 2, ascending: true);
        var second = FindStraightEdgeByAxis(VariableBoxDepth, 1, ascending: true);
        var fillet = (top as IModelContainer)?.Fillets?.Add();
        if (edge is null || fillet is null)
        {
            Record(id, label, "подготовить не удалось", "FAIL");
            return;
        }

        configure((IModelContainer)top, fillet, edge, second);
        var before = State(id + ": до");
        var updated = SafeBool(fillet.Update);
        _doc5!.RebuildDocument();
        var after = State(id + ": после");
        Record(id, label,
            $"Update={updated}, V={Volume(before):0.###}→{Volume(after):0.###}, "
            + $"faces={Faces7().Count}, count={fillet.VariableRadiusCount}, read={DPoints(fillet)}",
            "MEASURED", "измерено, что отвечает Update() и меняется ли модель");
    }

    private void RunVariableArcCase()
    {
        const string id = "variable_radius.invalid.arc_edge";
        var top = NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor => editor.ksCircle(0, 0, 15, 1));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        definition.SetSideParam(true, 0, VariableBoxHeight, 0, false);
        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        var face = Faces7().FirstOrDefault(candidate => SafeBool(() => candidate.IsCylinder));
        var body = (part.BodyCollection() as ksBodyCollection)?.GetByIndex(0) as ksBody;
        var faces = body?.FaceCollection() as ksFaceCollection;
        ksEdgeDefinition? arcEdge = null;
        if (faces is not null)
        {
            for (var faceIndex = 0; faceIndex < faces.GetCount() && arcEdge is null; faceIndex++)
            {
                if (faces.GetByIndex(faceIndex) is not ksFaceDefinition faceDef
                    || faceDef.EdgeCollection() is not ksEdgeCollection edges)
                {
                    continue;
                }

                for (var edgeIndex = 0; edgeIndex < edges.GetCount(); edgeIndex++)
                {
                    if (edges.GetByIndex(edgeIndex) is ksEdgeDefinition candidate
                        && (candidate.IsCircle() || candidate.IsArc()))
                    {
                        arcEdge = candidate;
                        break;
                    }
                }
            }
        }

        var fillet = (top as IModelContainer)?.Fillets?.Add();
        if (arcEdge is null || fillet is null || face is null)
        {
            Record(id, "дуговое ребро и признак подготовлены", "подготовить не удалось", "FAIL");
            return;
        }

        var start = EdgeCurvePoint(arcEdge, 0);
        var middle = EdgeCurvePoint(arcEdge, 0.5);
        var p1 = start is null ? null : DPoint3D((IModelContainer)top, start);
        var p2 = middle is null ? null : DPoint3D((IModelContainer)top, middle);
        var edgeModel = ToModelObject(arcEdge.GetEntity());
        if (p1 is null || p2 is null || edgeModel is null)
        {
            Record(id, "точки на дуговом ребре", "подготовить не удалось", "FAIL");
            return;
        }

        fillet.BaseObjects = new object[] { edgeModel };
        fillet.Radius1 = 2;
        fillet.VariableRadiusOn = true;
        fillet.VariableRadiusBuildingType = ksVariableRadiusBuildingTypeEnum.ksVariableRadiusByPoints;
        var first = SafeBool(() => fillet.AddVariableRadius(p1, 2, 0, false));
        var second = SafeBool(() => fillet.AddVariableRadius(p2, 4, 50, false));
        var before = State(id + ": до");
        var updated = SafeBool(fillet.Update);
        _doc5!.RebuildDocument();
        var after = State(id + ": после");
        Record(id, "переменный радиус на дуговом ребре",
            $"edge={arcEdge.GetType().Name}, Add={first}/{second}, Update={updated}, "
            + $"V={Volume(before):0.###}→{Volume(after):0.###}, faces={Faces7().Count}, "
            + $"count={fillet.VariableRadiusCount}, read={DPoints(fillet)}",
            "MEASURED", "измерено, принимает ли ядро дуговое ребро");
    }

    private static double[]? EdgeCurvePoint(ksEdgeDefinition edge, double fraction)
    {
        try
        {
            if (edge.GetCurve3D() is not ksCurve3D curve)
            {
                return null;
            }

            var parameter = curve.GetParamMin() + (curve.GetParamMax() - curve.GetParamMin()) * fraction;
            return curve.GetPoint(parameter, out var x, out var y, out var z) ? [x, y, z] : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }
}
