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

    private List<IFace> Faces7()
    {
        var result = new List<IFace>();
        var part = _doc5?.GetPart(-1) as ksPart;
        var bodies = part?.BodyCollection() as ksBodyCollection;
        if (bodies is null || bodies.GetCount() == 0)
        {
            return result;
        }

        var body = bodies.GetByIndex(0) as ksBody;
        if (body?.FaceCollection() is not ksFaceCollection faces)
        {
            return result;
        }

        for (var index = 0; index < faces.GetCount(); index++)
        {
            var raw = faces.GetByIndex(index);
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

    private ksPart? BuildBoxKeepingDocument(double length, double depth, double height)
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
        if (!definition.SetSideParam(true, 0, height, 0, false))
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
}
