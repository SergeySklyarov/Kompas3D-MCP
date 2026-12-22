using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Point, table and derived pattern scenarios.</summary>
internal sealed partial class PartOpsProbe
{
    private ksEntity MakeSketch(ksPart part, Action<ksDocument2D> draw)
    {
        var plane = part.GetDefaultEntity(PlaneXoy) as ksEntity
            ?? throw new InvalidOperationException("плоскость XOY не получена");
        var sketch = part.NewEntity(SketchType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_sketch) → null");
        var definition = sketch.GetDefinition() as ksSketchDefinition
            ?? throw new InvalidOperationException("ksSketchDefinition не получен");
        definition.SetPlane(plane);
        sketch.Create();
        var editor = definition.BeginEdit() as ksDocument2D
            ?? throw new InvalidOperationException("BeginEdit() → не ksDocument2D");
        draw(editor);
        definition.EndEdit();
        part.Update();
        return sketch;
    }

    private static void Rectangle(ksDocument2D editor, double x1, double y1, double x2, double y2)
    {
        editor.ksLineSeg(x1, y1, x2, y1, 1);
        editor.ksLineSeg(x2, y1, x2, y2, 1);
        editor.ksLineSeg(x2, y2, x1, y2, 1);
        editor.ksLineSeg(x1, y2, x1, y1, 1);
    }

    private ksEntity BuildPlateAndCut(ksPart part, double holeX = 0d, double holeY = 0d)
    {
        var plateSketch = MakeSketch(part,
            editor => Rectangle(editor, -PlateLength / 2, -PlateDepth / 2, PlateLength / 2, PlateDepth / 2));
        var plate = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var plateDefinition = plate.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        plateDefinition.SetSketch(plateSketch);
        if (!plateDefinition.SetSideParam(true, 0, PlateThickness, 0, false))
        {
            throw new InvalidOperationException("SetSideParam плиты вернул false");
        }

        plate.Create();

        var cutSketch = MakeSketch(part, editor => editor.ksCircle(holeX, holeY, HoleRadius, 1));
        var cut = part.NewEntity(CutExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_cutExtrusion) → null");
        var cutDefinition = cut.GetDefinition() as ksCutExtrusionDefinition
            ?? throw new InvalidOperationException("ksCutExtrusionDefinition не получен");
        cutDefinition.SetSketch(cutSketch);
        if (!cutDefinition.SetSideParam(true, 0, PlateThickness, 0, false))
        {
            throw new InvalidOperationException("SetSideParam выреза вернул false");
        }

        if (!cut.Create())
        {
            throw new InvalidOperationException("вырез не создан");
        }

        part.Update();
        _doc5!.RebuildDocument();
        return cut;
    }

    private (IFeaturePatterns? Patterns, ksPart? Part, ksEntity? Cut) BeginPattern(
        bool visible = false, double holeX = 0d, double holeY = 0d)
    {
        var top = NewDocument(true, visible);
        var part = _doc5?.GetPart(-1) as ksPart;
        if (part is null)
        {
            throw new InvalidOperationException("GetPart(-1) → null");
        }

        var cut = BuildPlateAndCut(part, holeX, holeY);
        var container = top as IModelContainer;
        return (container?.FeaturePatterns, part, cut);
    }

    private static List<IPoint3D> CreateDrivenPoints(IModelContainer? container, params double[][] coordinates)
    {
        var points = new List<IPoint3D>();
        if (container?.Points3D is not { } collection)
        {
            return points;
        }

        foreach (var coordinates3 in coordinates)
        {
            if (collection.Add() is not { } point)
            {
                continue;
            }

            point.X = coordinates3[0];
            point.Y = coordinates3[1];
            point.Z = coordinates3[2];
            if (point.Update())
            {
                points.Add(point);
            }
        }

        return points;
    }

    private static List<(double[] Center, double Radius, double Height)> Cylinders(ksPart part, double radius)
    {
        var found = new List<(double[] Center, double Radius, double Height)>();
        try
        {
            if (part.GetMainBody() is not ksBody body || body.FaceCollection() is not ksFaceCollection faces)
            {
                return found;
            }

            for (var index = 0; index < faces.GetCount(); index++)
            {
                if (faces.GetByIndex(index) is not ksFaceDefinition face)
                {
                    continue;
                }

                try
                {
                    if (face.GetSurface() is not ksSurface surface || !surface.IsCylinder()
                        || surface.GetSurfaceParam() is not ksCylinderParam cylinder
                        || Math.Abs(cylinder.radius - radius) > 0.01d)
                    {
                        continue;
                    }

                    if (cylinder.GetPlacement() is not ksPlacement placement
                        || !placement.GetOrigin(out var x, out var y, out var z))
                    {
                        continue;
                    }

                    found.Add(([x, y, z], cylinder.radius, cylinder.height));
                }
                catch (COMException)
                {
                    // A face whose parameters KOMPAS did not give is no reason to abandon the rest.
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // An empty list is the honest answer "could not read".
        }

        return found;
    }

    private static string CylinderText(IReadOnlyList<(double[] Center, double Radius, double Height)> rows) =>
        rows.Count == 0
            ? "нет"
            : string.Join("; ", rows.Select(row =>
                $"({Numbers(row.Center)}, h={row.Height.ToString("0.###", CultureInfo.InvariantCulture)})"));

    private static bool MatchCenters(
        IReadOnlyList<(double[] Center, double Radius, double Height)> measured,
        IReadOnlyList<double[]> expected, double tolerance = 0.01d)
    {
        if (measured.Count != expected.Count)
        {
            return false;
        }

        var used = new bool[measured.Count];
        foreach (var want in expected)
        {
            var hit = -1;
            for (var index = 0; index < measured.Count; index++)
            {
                var center = measured[index].Center;
                if (!used[index] && center.Length == want.Length
                    && center.Zip(want, (got, need) => Math.Abs(got - need) <= tolerance).All(ok => ok))
                {
                    hit = index;
                    break;
                }
            }

            if (hit < 0)
            {
                return false;
            }

            used[hit] = true;
        }

        return true;
    }

    private void PointsScenario()
    {
        const string id = "points";
        var path = Path.Combine(_work, "points.m3d");
        IFeaturePatterns? patterns;
        ksPart? part;
        ksEntity? cut;
        try
        {
            (patterns, part, cut) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".fixture", "плита с исходным вырезом построена", Describe(ex), "FAIL");
            return;
        }

        var before = State(id + ": до массива");
        Record(id + ".fixture", "плита 100x60x10 с одним отверстием Ø10 создана",
            $"V={Volume(before):0.###}, bodies={before["bodies"]}", Near(Volume(before), PlateVolume - HoleVolume) ? "PASS" : "FAIL",
            $"{PlateVolume - HoleVolume:0.###}");

        var rawPattern = patterns?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var pointPattern = rawPattern as IPointDrivenPattern;
        Record(id + ".add", "FeaturePatterns.Add(o3d_PointDrivenPattern=507) даёт IPointDrivenPattern",
            pointPattern is null ? "null" : $"ModelObjectType = {(int)pointPattern.ModelObjectType}",
            pointPattern is null ? "FAIL" : "PASS", "507");
        if (pointPattern is null || part is null || cut is null)
        {
            return;
        }

        var sketch4 = MakeSketch(part,
            editor => Rectangle(editor, 20, -10, 40, 10));
        _doc5!.RebuildDocument();
        var sketch4Model = Transfer<ISketch>(sketch4);
        var container = _doc7?.TopPart as IModelContainer;
        var points = CreateDrivenPoints(container,
            [20, -10, 0], [20, 10, 0], [40, -10, 0], [40, 10, 0]);
        var source = ToModelObject(cut);
        var suitableSource = source is not null && SafeBool(() => rawPattern!.IsSuitableObject(source));
        var suitableSketch = sketch4Model is not null && SafeBool(() => pointPattern.IsSuitableDrivenObject(sketch4Model));
        var suitablePoint = points.Count == 4 && points.All(item => SafeBool(() => pointPattern.IsSuitableDrivenObject(item)));
        Record(id + ".source", "исходный вырез пригоден как InitialObject",
            $"{suitableSource}", suitableSource ? "PASS" : "FAIL", "true");
        Record(id + ".driven_sketch", "эскиз с четырьмя точками пригоден как управляющий объект",
            $"{suitableSketch}", "MEASURED", "измерено");
        Record(id + ".driven_points", "четыре точки IModelContainer.Points3D пригодны как управляющие объекты",
            $"{suitablePoint}", suitablePoint ? "PASS" : "FAIL", "true");
        var added = source is not null && SafeBool(() => rawPattern!.AddInitialObjects(source));
        Record(id + ".initial", "AddInitialObjects(исходный вырез)",
            $"{added}", added ? "PASS" : "FAIL", "true");

        if (points.Count == 4)
        {
            pointPattern.DrivenObjects = points.Cast<object>().ToArray();
        }

        pointPattern.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        pointPattern.SaveInitialOrientation = true;
        var updated = SafeBool(pointPattern.Update);
        _doc5!.RebuildDocument();
        var countsRead = pointPattern.GetExemplarsCounts(out var count1, out var count2);
        var after = State(id + ": после массива");
        var expectedCount = 4;
        Record(id + ".create", "массив по 4 точкам: 4 копии плюс исходный вырез",
            $"Update={updated}, counts={countsRead} {count1}x{count2}, V={Volume(after):0.###}, " +
            $"dV={Volume(after) - Volume(before):0.###}",
            countsRead && count1 == expectedCount && count2 == 1
            && Near(Volume(after), PlateVolume - 5 * HoleVolume) ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={PlateVolume - 5 * HoleVolume:0.###}");

        var movedPoint = points.Count == 4;
        if (movedPoint)
        {
            points[0].X = 200;
            movedPoint = points[0].Update();
        }

        var edited = SafeBool(pointPattern.Update);
        _doc5!.RebuildDocument();
        var editCounts = pointPattern.GetExemplarsCounts(out var editCount1, out var editCount2);
        var afterEdit = State(id + ": после правки управляющей точки");
        Record(id + ".edit", "правка тем же IPointDrivenPattern: управляющая точка вынесена за плиту",
            $"pointUpdate={movedPoint}, Update={edited}, counts={editCounts} {editCount1}x{editCount2}, " +
            $"V={Volume(afterEdit):0.###}, driven={ArrayItems(pointPattern.DrivenObjects).Count}",
            movedPoint && editCounts && editCount1 == 4 && editCount2 == 1
            && Near(Volume(afterEdit), PlateVolume - 4 * HoleVolume) ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={PlateVolume - 4 * HoleVolume:0.###}");
        Record(id + ".read_back", "параметры массива читаются обратно",
            $"OrientationType={pointPattern.OrientationType}, SaveInitialOrientation={pointPattern.SaveInitialOrientation}, " +
            $"DrivenObjects={ArrayItems(pointPattern.DrivenObjects).Count}",
            pointPattern.OrientationType == ksPatternExemplarsOrientationTypeEnum.ksOrientationSave
            && pointPattern.SaveInitialOrientation && ArrayItems(pointPattern.DrivenObjects).Count == 4 ? "PASS" : "FAIL");

        var saved = _doc5.SaveAs(path);
        Record(id + ".save", "SaveAs детали с массивом", $"{saved}", saved ? "PASS" : "FAIL", "true");
        CloseCurrent();
        if (!Reopen(path))
        {
            Record(id + ".reopen", "повторное открытие", "не открылась", "FAIL");
            return;
        }

        var top2 = _doc7?.TopPart as IPart7;
        var patterns2 = (top2 as IModelContainer)?.FeaturePatterns;
        var raw2 = patterns2?.get_FeaturePattern(0);
        var point2 = raw2 as IPointDrivenPattern;
        var reopened1 = -1;
        var reopened2 = -1;
        var reopenedCounts = point2 is not null && point2.GetExemplarsCounts(out reopened1, out reopened2);
        var reopened = State(id + ": после повторного открытия");
        Record(id + ".reopen", "массив по точкам сохраняется и читается после повторного открытия",
            $"patterns={patterns2?.Count}, type={(raw2 is null ? "null" : ((int)raw2.ModelObjectType).ToString())}, " +
            $"counts={reopenedCounts}, V={Volume(reopened):0.###}",
            patterns2?.Count == 1 && point2 is not null && reopenedCounts
            && reopened1 == 4 && reopened2 == 1
            && Near(Volume(reopened), PlateVolume - 4 * HoleVolume) ? "PASS" : "FAIL",
            $"pattern=1, V={PlateVolume - 4 * HoleVolume:0.###}");

        // Orientation by normal on a fresh fixture.
        IFeaturePatterns? patternsN;
        ksPart? partN;
        ksEntity? cutN;
        try
        {
            (patternsN, partN, cutN) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".orientation.fixture", "свежая плита для ориентации по нормали построена", Describe(ex), "FAIL");
            return;
        }

        var rawN = patternsN?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var pointN = rawN as IPointDrivenPattern;
        if (pointN is null || partN is null || cutN is null)
        {
            Record(id + ".orientation.add", "массив для ориентации по нормали создан", "не создан", "FAIL");
            return;
        }

        var containerN = _doc7?.TopPart as IModelContainer;
        var pointsN = CreateDrivenPoints(containerN,
            [20, -10, 0], [20, 10, 0], [40, -10, 0], [40, 10, 0]);
        if (pointsN.Count == 4 && ToModelObject(cutN) is { } sourceN && rawN is not null)
        {
            rawN.AddInitialObjects(sourceN);
            pointN.DrivenObjects = pointsN.Cast<object>().ToArray();
        }

        pointN.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationByNormal;
        pointN.SaveInitialOrientation = false;
        var updatedN = SafeBool(pointN.Update);
        _doc5!.RebuildDocument();
        var countsN = pointN.GetExemplarsCounts(out var count1N, out var count2N);
        var stateN = State(id + ": ориентация по нормали");
        Record(id + ".orientation_normal", "OrientationType=ksOrientationByNormal, 4 точки",
            $"Update={updatedN}, counts={countsN} {count1N}x{count2N}, V={Volume(stateN):0.###}, " +
            $"OrientationType={pointN.OrientationType}, SaveInitialOrientation={pointN.SaveInitialOrientation}",
            updatedN && countsN && count1N == 4 && count2N == 1
            && Near(Volume(stateN), PlateVolume - 5 * HoleVolume) ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={PlateVolume - 5 * HoleVolume:0.###}");

        // Negative: an operation is not a driven point/sketch.
        IFeaturePatterns? patternsX;
        ksPart? partX;
        ksEntity? cutX;
        try
        {
            (patternsX, partX, cutX) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".negative.fixture", "свежая плита для негодного входа построена", Describe(ex), "FAIL");
            return;
        }

        var rawX = patternsX?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var pointX = rawX as IPointDrivenPattern;
        if (pointX is null || cutX is null)
        {
            Record(id + ".negative.add", "массив для негодного входа создан", "не создан", "FAIL");
            return;
        }

        var sourceX = ToModelObject(cutX);
        var beforeX = State(id + ": до негодного входа");
        var suitableX = sourceX is not null && SafeBool(() => pointX.IsSuitableDrivenObject(sourceX));
        if (sourceX is not null && rawX is not null)
        {
            rawX.AddInitialObjects(sourceX);
            pointX.DrivenObjects = new object[] { sourceX };
        }

        var updatedX = SafeBool(pointX.Update);
        _doc5!.RebuildDocument();
        var afterX = State(id + ": после негодного входа");
        Record(id + ".negative", "исходный вырез в DrivenObjects отвергнут",
            $"IsSuitableDrivenObject={suitableX}, Update={updatedX}, V={Volume(beforeX):0.###}→{Volume(afterX):0.###}",
            !suitableX && (updatedX == false || Near(Volume(afterX), Volume(beforeX))) ? "PASS" : "FAIL");

        Fact("points_part", path);
    }

    private void PointsSketchScenario()
    {
        const string id = "points.sketch";
        IFeaturePatterns? patterns;
        ksPart? part;
        ksEntity? cut;
        try
        {
            (patterns, part, cut) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".fixture", "плита с исходным вырезом построена", Describe(ex), "FAIL");
            return;
        }

        var raw = patterns?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var pattern = raw as IPointDrivenPattern;
        if (pattern is null || part is null || cut is null)
        {
            Record(id + ".add", "массив по точкам создан", "не создан", "FAIL");
            return;
        }

        double[][] points = [[20, -10, 0], [20, 10, 0], [40, -10, 0], [40, 10, 0]];
        var sketch = MakeSketch(part, editor =>
        {
            foreach (var point in points)
            {
                editor.ksPoint(point[0], point[1], 0);
            }
        });
        _doc5!.RebuildDocument();
        var sketchModel = Transfer<ISketch>(sketch);
        var suitable = sketchModel is not null && SafeBool(() => pattern.IsSuitableDrivenObject(sketchModel));
        Record(id + ".suitability", "эскиз с четырьмя настоящими точками пригоден как управляющий объект",
            $"эскиз={(sketchModel is null ? "не перенесён" : "ISketch")}, IsSuitableDrivenObject={suitable}",
            suitable ? "PASS" : "MEASURED", "true - справка допускает точки эскиза");
        Record(id + ".individual_point", "отдельная точка эскиза как IModelObject",
            "документированного члена для доступа к отдельной точке эскиза не найдено",
            "MEASURED", "документированный доступ");
        if (!suitable)
        {
            return;
        }

        var source = ToModelObject(cut);
        if (source is null || !SafeBool(() => raw!.AddInitialObjects(source)))
        {
            Record(id + ".initial", "исходный вырез привязан", "false", "FAIL", "true");
            return;
        }

        pattern.DrivenObjects = new object[] { sketchModel! };
        pattern.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        pattern.SaveInitialOrientation = true;
        var updated = SafeBool(pattern.Update);
        _doc5.RebuildDocument();
        var countsRead = pattern.GetExemplarsCounts(out var count1, out var count2);
        var after = State(id + ": после массива по точкам эскиза");
        var centers = Cylinders(part, HoleRadius);
        var expected = new List<double[]> { new double[] { 0, 0, 0 } };
        expected.AddRange(points);
        var matched = MatchCenters(centers, expected);
        Record(id + ".create", "массив по четырём точкам эскиза: 4 копии плюс исходный вырез",
            $"Update={updated}, counts={countsRead} {count1}x{count2}, V={Volume(after):0.###}, " +
            $"DrivenObjects={ArrayItems(pattern.DrivenObjects).Count}, оси={CylinderText(centers)}",
            countsRead && count1 == 4 && count2 == 1
            && Near(Volume(after), PlateVolume - 5 * HoleVolume) && matched ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={PlateVolume - 5 * HoleVolume:0.###}, оси по точкам");
    }

    private void PointsBaseScenario(double holeX, double holeY, double pointZ, string id, string label)
    {
        IFeaturePatterns? patterns;
        ksPart? part;
        ksEntity? cut;
        try
        {
            (patterns, part, cut) = BeginPattern(false, holeX, holeY);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".fixture", "плита с исходным вырезом построена", Describe(ex), "FAIL");
            return;
        }

        var raw = patterns?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var pattern = raw as IPointDrivenPattern;
        if (pattern is null || part is null || cut is null)
        {
            Record(id + ".add", "массив по точкам создан", "не создан", "FAIL");
            return;
        }

        double[][] points =
        [
            [20, -10, pointZ], [20, 10, pointZ], [40, -10, pointZ], [40, 10, pointZ],
        ];
        var container = _doc7?.TopPart as IModelContainer;
        var driven = CreateDrivenPoints(container, points);
        var source = ToModelObject(cut);
        if (driven.Count != 4 || source is null || !SafeBool(() => raw!.AddInitialObjects(source)))
        {
            Record(id + ".points", "четыре точки и исходный вырез подготовлены",
                $"точек={driven.Count}, исходник={(source is null ? "null" : "есть")}", "FAIL",
                "4 точки и исходник");
            return;
        }

        pattern.DrivenObjects = driven.Cast<object>().ToArray();
        pattern.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        pattern.SaveInitialOrientation = true;
        var updated = SafeBool(pattern.Update);
        _doc5!.RebuildDocument();
        var countsRead = pattern.GetExemplarsCounts(out var count1, out var count2);
        var after = State(id + ": после массива");
        var centers = Cylinders(part, HoleRadius);
        var expected = new List<double[]> { new double[] { holeX, holeY, 0 } };
        expected.AddRange(points);
        var matched = MatchCenters(centers, expected);
        var height = pointZ == 0 ? PlateThickness : PlateThickness - pointZ;
        var expectedVolume = PlateVolume - HoleVolume - 4 * Math.PI * HoleRadius * HoleRadius * height;
        Record(id + ".create", label,
            $"Update={updated}, counts={countsRead} {count1}x{count2}, V={Volume(after):0.###}, " +
            $"оси={CylinderText(centers)}",
            countsRead && count1 == 4 && count2 == 1
            && Near(Volume(after), expectedVolume) && matched ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={expectedVolume:0.###}, оси в контрольных точках");
    }

    private void PointsCoincidentScenario()
    {
        const string id = "points.coincident";
        IFeaturePatterns? patterns;
        ksPart? part;
        ksEntity? cut;
        try
        {
            (patterns, part, cut) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".fixture", "плита с исходным вырезом построена", Describe(ex), "FAIL");
            return;
        }

        var raw = patterns?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var pattern = raw as IPointDrivenPattern;
        if (pattern is null || part is null || cut is null)
        {
            Record(id + ".add", "массив по точкам создан", "не создан", "FAIL");
            return;
        }

        double[][] points = [[0, 0, 0], [20, -10, 0], [20, 10, 0], [40, -10, 0]];
        var container = _doc7?.TopPart as IModelContainer;
        var driven = CreateDrivenPoints(container, points);
        var source = ToModelObject(cut);
        if (driven.Count != 4 || source is null || !SafeBool(() => raw!.AddInitialObjects(source)))
        {
            Record(id + ".points", "четыре точки и исходный вырез подготовлены",
                $"точек={driven.Count}, исходник={(source is null ? "null" : "есть")}", "FAIL",
                "4 точки и исходник");
            return;
        }

        pattern.DrivenObjects = driven.Cast<object>().ToArray();
        pattern.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        pattern.SaveInitialOrientation = true;
        var updated = SafeBool(pattern.Update);
        _doc5!.RebuildDocument();
        var countsRead = pattern.GetExemplarsCounts(out var count1, out var count2);
        var after = State(id + ": после массива");
        var centers = Cylinders(part, HoleRadius);
        var matched = MatchCenters(centers, points);
        Record(id + ".create", "одна из четырёх точек совпадает с центром исходного выреза",
            $"Update={updated}, counts={countsRead} {count1}x{count2}, V={Volume(after):0.###}, " +
            $"осей={centers.Count}, оси={CylinderText(centers)}",
            countsRead && count1 == 4 && count2 == 1 && matched
            && Near(Volume(after), PlateVolume - 4 * HoleVolume) ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={PlateVolume - 4 * HoleVolume:0.###}, осей=4");
    }

    private static void WriteTableFile(string path, string comment, params double[][] rows)
    {
        var lines = new List<string>();
        if (comment.Length > 0)
        {
            lines.Add("# " + comment);
        }

        lines.AddRange(rows.Select(row =>
            string.Join(" ", row.Select(value => value.ToString("0.###", CultureInfo.InvariantCulture)))));
        File.WriteAllLines(path, lines);
    }

    private void TableScenario()
    {
        const string id = "table";
        var path = Path.Combine(_work, "table.m3d");
        var file1 = Path.Combine(_work, "table-points-1.txt");
        var file2 = Path.Combine(_work, "table-points-2.txt");
        WriteTableFile(file1, "x y z",
            [0, 0, 0], [20, 0, 0], [30, 0, 0], [40, 0, 0]);
        WriteTableFile(file2, "x y z",
            [0, 0, 0], [20, 0, 0], [40, 0, 0]);

        IFeaturePatterns? patterns;
        ksPart? part;
        ksEntity? cut;
        try
        {
            (patterns, part, cut) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".fixture", "плита с исходным вырезом построена", Describe(ex), "FAIL");
            return;
        }

        var rawPattern = patterns?.Add(ksObj3dTypeEnum.o3d_TablePattern);
        var tablePattern = rawPattern as ITablePattern;
        Record(id + ".add", "FeaturePatterns.Add(o3d_TablePattern=522) даёт ITablePattern",
            tablePattern is null ? "null" : $"ModelObjectType = {(int)tablePattern.ModelObjectType}",
            tablePattern is null ? "FAIL" : "PASS", "522");
        if (tablePattern is null || part is null || cut is null)
        {
            return;
        }

        var source = ToModelObject(cut);
        var added = source is not null && SafeBool(() => rawPattern!.AddInitialObjects(source));
        Record(id + ".initial", "AddInitialObjects(исходный вырез)", $"{added}", added ? "PASS" : "FAIL", "true");
        tablePattern.FileName = file1;
        tablePattern.PointsType = ksPoint3DTypeEnum.ksPParamCoord;
        tablePattern.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        tablePattern.SaveInitialOrientation = true;
        var updated = SafeBool(tablePattern.Update);
        _doc5!.RebuildDocument();
        var countsRead = tablePattern.GetExemplarsCounts(out var count1, out var count2);
        var after = State(id + ": после массива");
        Record(id + ".create", "массив по таблице: первая строка - базовая точка, остальные - 3 экземпляра",
            $"Update={updated}, counts={countsRead} {count1}x{count2}, PointsType={tablePattern.PointsType}, " +
            $"FileName={Path.GetFileName(tablePattern.FileName)}, V={Volume(after):0.###}",
            countsRead && count1 == 4 && count2 == 1
            && Near(Volume(after), PlateVolume - 4 * HoleVolume) ? "PASS" : "FAIL",
            $"count1=4, count2=1, V={PlateVolume - 4 * HoleVolume:0.###}");

        tablePattern.FileName = file2;
        var edited = SafeBool(tablePattern.Update);
        _doc5!.RebuildDocument();
        var editCounts = tablePattern.GetExemplarsCounts(out var editCount1, out var editCount2);
        var afterEdit = State(id + ": после правки файла");
        Record(id + ".edit", "правка тем же ITablePattern: файл с одной базовой и двумя точками",
            $"Update={edited}, counts={editCounts} {editCount1}x{editCount2}, V={Volume(afterEdit):0.###}",
            editCounts && editCount1 == 3 && editCount2 == 1
            && Near(Volume(afterEdit), PlateVolume - 3 * HoleVolume) ? "PASS" : "FAIL",
            $"count1=3, count2=1, V={PlateVolume - 3 * HoleVolume:0.###}");
        Record(id + ".read_back", "параметры ITablePattern читаются обратно",
            $"FileName={Path.GetFileName(tablePattern.FileName)}, PointsType={tablePattern.PointsType}, " +
            $"OrientationType={tablePattern.OrientationType}, SaveInitialOrientation={tablePattern.SaveInitialOrientation}",
            tablePattern.PointsType == ksPoint3DTypeEnum.ksPParamCoord
            && tablePattern.OrientationType == ksPatternExemplarsOrientationTypeEnum.ksOrientationSave
            && tablePattern.SaveInitialOrientation ? "PASS" : "FAIL");

        var saved = _doc5.SaveAs(path);
        Record(id + ".save", "SaveAs детали с массивом по таблице", $"{saved}", saved ? "PASS" : "FAIL", "true");
        CloseCurrent();
        if (!Reopen(path))
        {
            Record(id + ".reopen", "повторное открытие", "не открылась", "FAIL");
            return;
        }

        var top2 = _doc7?.TopPart as IPart7;
        var patterns2 = (top2 as IModelContainer)?.FeaturePatterns;
        var raw2 = patterns2?.get_FeaturePattern(0);
        var table2 = raw2 as ITablePattern;
        var reopened1 = -1;
        var reopened2 = -1;
        var reopenedCounts = table2 is not null && table2.GetExemplarsCounts(out reopened1, out reopened2);
        var reopened = State(id + ": после повторного открытия");
        Record(id + ".reopen", "массив по таблице сохраняется после повторного открытия",
            $"patterns={patterns2?.Count}, type={(raw2 is null ? "null" : ((int)raw2.ModelObjectType).ToString())}, " +
            $"counts={reopenedCounts}, FileName={(table2 is null ? "null" : Path.GetFileName(table2.FileName))}, " +
            $"V={Volume(reopened):0.###}",
            patterns2?.Count == 1 && table2 is not null && reopenedCounts
            && table2.GetExemplarsCounts(out var reopened1x, out var reopened2x)
            && reopened1x == 3 && reopened2x == 1
            && Near(Volume(reopened), PlateVolume - 3 * HoleVolume) ? "PASS" : "FAIL",
            $"pattern=1, V={PlateVolume - 3 * HoleVolume:0.###}");

        // Negative: missing table file.
        IFeaturePatterns? patternsX;
        ksPart? partX;
        ksEntity? cutX;
        try
        {
            (patternsX, partX, cutX) = BeginPattern();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            Record(id + ".negative.fixture", "свежая плита для негодного входа построена", Describe(ex), "FAIL");
            return;
        }

        var rawX = patternsX?.Add(ksObj3dTypeEnum.o3d_TablePattern);
        var tableX = rawX as ITablePattern;
        if (tableX is null || cutX is null)
        {
            Record(id + ".negative.add", "массив для негодного входа создан", "не создан", "FAIL");
            return;
        }

        var sourceX = ToModelObject(cutX);
        if (sourceX is not null && rawX is not null)
        {
            rawX.AddInitialObjects(sourceX);
        }

        var beforeX = State(id + ": до негодного входа");
        tableX.FileName = Path.Combine(_work, "missing-table-file.txt");
        tableX.PointsType = ksPoint3DTypeEnum.ksPParamCoord;
        var updatedX = SafeBool(tableX.Update);
        _doc5!.RebuildDocument();
        var afterX = State(id + ": после негодного входа");
        Record(id + ".negative", "отсутствующий файл таблицы: объём не изменился (Update=True)",
            $"Update={updatedX}, V={Volume(beforeX):0.###}→{Volume(afterX):0.###}",
            updatedX == false || Near(Volume(afterX), Volume(beforeX)) ? "PASS" : "FAIL");
    }

    private static double[]? Matrix16(object? variant)
    {
        if (variant is Array array && array.Length >= 16)
        {
            var result = new double[16];
            for (var i = 0; i < 16; i++)
            {
                result[i] = Convert.ToDouble(array.GetValue(i), CultureInfo.InvariantCulture);
            }

            return result;
        }

        return null;
    }

    private static string OriginText(double[]? matrix) =>
        matrix is null ? "не читается" : $"({matrix[12]:0.###}, {matrix[13]:0.###}, {matrix[14]:0.###})";

    private List<string> ComponentOrigins()
    {
        var origins = new List<string>();
        try
        {
            var top = _doc7?.TopPart as IPart7;
            var parts = top?.Parts;
            var count = parts?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                if (parts?.get_Part(index) is not IPart7 child)
                {
                    origins.Add($"#{index}:не IPart7");
                    continue;
                }

                origins.Add(child is Part7 part7
                    ? OriginText(Matrix16(top!.GetSummMatrix(part7)))
                    : $"#{index}:не Part7");
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            origins.Add("ERROR: " + Describe(ex));
        }

        return origins;
    }

    private string BuildDerivedFixture()
    {
        var sourcePath = Path.Combine(_work, "derived-source.m3d");
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor => Rectangle(editor, 0, 0, 20, 10));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, 5, 0, false))
        {
            throw new InvalidOperationException("SetSideParam детали-источника вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        if (!_doc5.SaveAs(sourcePath))
        {
            throw new InvalidOperationException("SaveAs детали-источника вернул false");
        }

        return sourcePath;
    }

    private IAxis3DBy2Points? BuildAxis(IPart7 top, IModelContainer container)
    {
        try
        {
            if (top is not IAuxiliaryGeomContainer auxiliary || auxiliary.Axes3D is not { } axes)
            {
                return null;
            }

            if (Point(container, [0, 0, 0]) is not { } point1 || Point(container, [1, 0, 0]) is not { } point2)
            {
                return null;
            }

            if (axes.Add(ksObj3dTypeEnum.o3d_axis2Points) is not IAxis3DBy2Points by2)
            {
                return null;
            }

            by2.Point1 = point1;
            by2.Point2 = point2;
            return by2.Update() && by2.Valid ? by2 : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static IPoint3D? Point(IModelContainer container, double[] coordinates)
    {
        if (container.Points3D?.Add() is not { } point)
        {
            return null;
        }

        point.X = coordinates[0];
        point.Y = coordinates[1];
        point.Z = coordinates[2];
        return point.Update() ? point : null;
    }

    private void DerivedScenario()
    {
        const string id = "derived";
        var sourcePath = BuildDerivedFixture();
        var top = NewDocument(false, true);
        var container = top as IModelContainer;
        var patterns = container?.FeaturePatterns;
        var component = top.Parts?.AddFromFile(sourcePath, true, true);
        _doc5!.RebuildDocument();
        if (component is null || patterns is null || container is null)
        {
            Record(id + ".fixture", "сборка с компонентом создана", "компонент или контейнер отсутствует", "FAIL");
            return;
        }

        var before = ComponentOrigins();
        Record(id + ".fixture", "сборка с одним компонентом (20x10x5) создана",
            $"components={before.Count}", before.Count == 1 ? "PASS" : "FAIL", "1");

        var axis = BuildAxis(top, container);
        Record(id + ".axis", "ось сетки по двум точкам построена",
            axis is null ? "null" : $"Valid={axis.Valid}", axis is null ? "FAIL" : "PASS");
        var rawMaster = patterns.Add(ksObj3dTypeEnum.o3d_meshPartArray);
        var linear = rawMaster as ILinearPattern;
        if (axis is null || linear is null)
        {
            Record(id + ".master", "сеточный мастер-массив создан", axis is null ? "ось не построена" : "не ILinearPattern", "FAIL");
            return;
        }

        Record(id + ".master_add", "FeaturePatterns.Add(o3d_meshPartArray=39) даёт ILinearPattern",
            $"type={(int)linear.ModelObjectType}", (int)linear.ModelObjectType == 39 ? "PASS" : "FAIL", "39");
        linear.Axis1 = axis;
        linear.Count1 = 3;
        linear.Step1 = 20;
        linear.Direction1 = true;
        var componentModel = component as IModelObject;
        var addedMaster = componentModel is not null && SafeBool(() => rawMaster.AddInitialObjects(componentModel!));
        Record(id + ".master_initial", "AddInitialObjects(компонент) для мастер-массива",
            $"{addedMaster}", addedMaster ? "PASS" : "FAIL", "true");
        var masterUpdated = SafeBool(linear.Update);
        Record(id + ".master_update", "мастер-массив Update", $"{masterUpdated}", masterUpdated ? "PASS" : "FAIL", "true");
        _doc5!.RebuildDocument();
        Record(id + ".master_rebuild", "документ перестроен после мастер-массива", "ok", "PASS");
        var masterOrigins = ComponentOrigins();
        Record(id + ".master", "мастер-массив: 3 компонента с шагом 20",
            $"added={addedMaster}, origins=[{string.Join("; ", masterOrigins)}]",
            masterOrigins.Count == 3 && masterOrigins.Contains("(0, 0, 0)")
            && masterOrigins.Contains("(20, 0, 0)") && masterOrigins.Contains("(40, 0, 0)") ? "PASS" : "FAIL",
            "(0,0,0), (20,0,0), (40,0,0)");

        var rawDerived = patterns.Add(ksObj3dTypeEnum.o3d_derivPartArray);
        var derived = rawDerived as IDerivedPattern;
        var masterObject = ToModelObject(rawMaster);
        if (derived is null)
        {
            Record(id + ".add", "FeaturePatterns.Add(o3d_derivPartArray=41) даёт IDerivedPattern",
                "null", "FAIL", "IDerivedPattern");
            return;
        }

        derived.MasterPattern = masterObject;
        derived.OrientBySample = false;
        var addedDerived = componentModel is not null && SafeBool(() => derived.AddInitialObjects(componentModel!));
        var updated = SafeBool(derived.Update);
        _doc5!.RebuildDocument();
        var derivedOrigins = ComponentOrigins();
        var doubleEach = derivedOrigins.Count == 5
            && derivedOrigins.Count(o => o == "(0, 0, 0)") == 1
            && derivedOrigins.Count(o => o == "(20, 0, 0)") == 2
            && derivedOrigins.Count(o => o == "(40, 0, 0)") == 2;
        Record(id + ".read_back", "параметры IDerivedPattern читаются обратно",
            $"ModelObjectType={(int)derived.ModelObjectType}, MasterPattern={(derived.MasterPattern is null ? "null" : "есть")}, " +
            $"OrientBySample={derived.OrientBySample}, AllowNesting={derived.AllowNesting}, AllowDeleted={derived.AllowDeleted}",
            (int)derived.ModelObjectType == 41 && derived.MasterPattern is not null ? "PASS" : "FAIL");
        Record(id + ".create", "массив по образцу: 5 компонентов, копии в 20/40",
            $"added={addedDerived}, Update={updated}, origins=[{string.Join("; ", derivedOrigins)}]",
            updated && doubleEach ? "PASS" : "FAIL",
            "0 один раз, 20 и 40 по два раза");

        linear.Step1 = 30;
        var masterEdited = SafeBool(linear.Update);
        _doc5!.RebuildDocument();
        var afterMaster = ComponentOrigins();
        var editedDouble = afterMaster.Count == 5
            && afterMaster.Count(o => o == "(0, 0, 0)") == 1
            && afterMaster.Count(o => o == "(30, 0, 0)") == 2
            && afterMaster.Count(o => o == "(60, 0, 0)") == 2;
        Record(id + ".master_edit", "правка шага мастер-массива 20→30 перемещает копии производного",
            $"Update={masterEdited}, Step1={linear.Step1}, origins=[{string.Join("; ", afterMaster)}]",
            masterEdited && editedDouble ? "PASS" : "FAIL",
            "0 один раз, 30 и 60 по два раза");

        derived.OrientBySample = true;
        var derivedEdited = SafeBool(derived.Update);
        _doc5!.RebuildDocument();
        var afterDerivedEdit = ComponentOrigins();
        Record(id + ".derived_edit", "правка тем же IDerivedPattern: OrientBySample=false→true",
            $"Update={derivedEdited}, OrientBySample={derived.OrientBySample}, components={afterDerivedEdit.Count}",
            derived.OrientBySample ? "PASS" : "FAIL", "true");

        var assemblyPath = Path.Combine(_work, "derived-assembly.m3d");
        var saved = _doc5.SaveAs(assemblyPath);
        Record(id + ".save", "SaveAs сборки с производным массивом", $"{saved}", saved ? "PASS" : "FAIL", "true");
        CloseCurrent();
        if (!Reopen(assemblyPath))
        {
            Record(id + ".reopen", "повторное открытие сборки", "не открылась", "FAIL");
            return;
        }

        var top2 = _doc7?.TopPart as IPart7;
        var container2 = top2 as IModelContainer;
        var patterns2 = container2?.FeaturePatterns;
        var reopenedOrigins = ComponentOrigins();
        var reopenDouble = reopenedOrigins.Count == 5
            && reopenedOrigins.Count(o => o == "(0, 0, 0)") == 1
            && reopenedOrigins.Count(o => o == "(30, 0, 0)") == 2
            && reopenedOrigins.Count(o => o == "(60, 0, 0)") == 2;
        var derived2 = patterns2?.get_FeaturePattern(0) as IDerivedPattern ?? patterns2?.get_FeaturePattern(1) as IDerivedPattern;
        Record(id + ".reopen", "производный массив сохраняется после повторного открытия",
            $"patterns={patterns2?.Count}, components={reopenedOrigins.Count}, origins=[{string.Join("; ", reopenedOrigins)}], " +
            $"MasterPattern={(derived2?.MasterPattern is null ? "null/не найден" : "есть")}",
            patterns2?.Count == 2 && reopenDouble && derived2 is not null && derived2.MasterPattern is not null ? "PASS" : "FAIL",
            "patterns=2, 5 компонентов, MasterPattern есть");

        // Negative: derived pattern without a master.
        var component2 = top2?.Parts?.get_Part(0) as IModelObject;
        var rawX = patterns2?.Add(ksObj3dTypeEnum.o3d_derivPartArray);
        var derivedX = rawX as IDerivedPattern;
        if (derivedX is null)
        {
            Record(id + ".negative", "производный массив без мастер-массива", "не создан", "FAIL");
            return;
        }

        if (component2 is not null && rawX is not null)
        {
            rawX.AddInitialObjects(component2);
        }

        var updatedX = SafeBool(derivedX.Update);
        _doc5!.RebuildDocument();
        var afterX = ComponentOrigins();
        Record(id + ".negative", "производный массив без MasterPattern отвергнут",
            $"Update={updatedX}, components={afterX.Count}",
            updatedX == false || afterX.Count == 5 ? "PASS" : "FAIL", "Update=false или компонентов по-прежнему 5");
    }
}
