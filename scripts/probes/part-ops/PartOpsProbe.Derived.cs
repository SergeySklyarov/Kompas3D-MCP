using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Measurements of the component array by sample (SM-22, PART_PATTERN_DERIVED).</summary>
/// <remarks>LIMIT: rows are measurements, not pass/fail checks: each verdict is decided after reading
/// the observed origins, axes and counts. History: docs/decisions/part-ops.md#derived-implemented</remarks>
internal sealed partial class PartOpsProbe
{
    private const short PatternTreeElement = 110;

    private static double[] DPlacement(double x, double y, double z) =>
    [
        1, 0, 0, 0,
        0, 1, 0, 0,
        0, 0, 1, 0,
        x, y, z, 1,
    ];

    private static object DVariant(double[] matrix)
    {
        var copy = new double[matrix.Length];
        Array.Copy(matrix, copy, matrix.Length);
        return copy;
    }

    private static double[]? DMatrix(object? variant)
    {
        if (variant is null or string)
        {
            return null;
        }

        if (variant is Array array && array.Length >= 16)
        {
            var result = new double[16];
            for (var index = 0; index < 16; index++)
            {
                result[index] = Convert.ToDouble(array.GetValue(index), CultureInfo.InvariantCulture);
            }

            return result;
        }

        return null;
    }

    private static string DNumber(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string DPoint(double[] point) =>
        "(" + DNumber(point[0]) + ", " + DNumber(point[1]) + ", " + DNumber(point[2]) + ")";

    private static string DMatrixText(double[]? matrix) =>
        matrix is null
            ? "не читается"
            : DPoint([matrix[12], matrix[13], matrix[14]])
              + " R=["
              + DNumber(matrix[0]) + "," + DNumber(matrix[1]) + "," + DNumber(matrix[2]) + ";"
              + DNumber(matrix[4]) + "," + DNumber(matrix[5]) + "," + DNumber(matrix[6]) + ";"
              + DNumber(matrix[8]) + "," + DNumber(matrix[9]) + "," + DNumber(matrix[10]) + "]";

    private static double[]? DOrigin(double[]? matrix) =>
        matrix is null ? null : [matrix[12], matrix[13], matrix[14]];

    private double[]? DSummMatrix(IPart7 top, IPart7 child) =>
        child is Part7 part7 ? DMatrix(top.GetSummMatrix(part7)) : null;

    private string DComponentDetails(IPart7 top)
    {
        var rows = new List<string>();
        try
        {
            var parts = top.Parts;
            var count = parts?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                if (parts?.get_Part(index) is not IPart7 child)
                {
                    rows.Add("#" + index + ":не IPart7");
                    continue;
                }

                var name = SafeString(() => child.Name) ?? "?";
                rows.Add("#" + index + " " + name
                    + " ref=" + (SafeInt(() => child.Reference)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                    + " owner=" + (SafeString(() => child.Owner?.Name) ?? "?")
                    + " file=" + (SafeString(() => child.FileName) ?? "?")
                    + " " + DMatrixText(DSummMatrix(top, child)));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            rows.Add("ERROR: " + Describe(ex));
        }

        return string.Join("; ", rows);
    }

    private static string DParamString(IDerivedPattern derived)
    {
        var master = DSafeObject(() => derived.MasterPattern);
        var sample = DSafeObject(() => derived.SampleExemplar);
        return "type=" + SafeInt(() => (int)derived.ModelObjectType)
            + " master=" + (master is null ? "null" : "«" + (SafeString(() => master.Name) ?? "?") + "»")
            + " orient=" + SafeBool(() => derived.OrientBySample)
            + " nesting=" + SafeBool(() => derived.AllowNesting)
            + " deleted=" + SafeBool(() => derived.AllowDeleted)
            + " sample=" + (sample is null ? "null" : "«" + (SafeString(() => sample.Name) ?? "?") + "»")
            + " counts=" + DCounts(derived);
    }

    private static string DCounts(IFeaturePattern pattern)
    {
        try
        {
            return pattern.GetExemplarsCounts(out var count1, out var count2)
                ? count1.ToString(CultureInfo.InvariantCulture) + "x" + count2.ToString(CultureInfo.InvariantCulture)
                : "не прочитано";
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка: " + Describe(ex);
        }
    }

    private static string DExemplars(IFeaturePattern pattern)
    {
        var rows = new List<string>();
        try
        {
            for (var first = 1; first <= 4; first++)
            {
                for (var second = 1; second <= 4; second++)
                {
                    try
                    {
                        var exemplar = pattern.Exemplar[first, second];
                        if (exemplar is not null)
                        {
                            rows.Add("[" + first + "," + second + "]="
                                + (SafeString(() => exemplar.Name) ?? "?")
                                + "(" + (SafeInt(() => (int)exemplar.ModelObjectType)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                                + ")");
                        }
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException or IndexOutOfRangeException)
                    {
                        // An index beyond the pattern's shape is not an exemplar, not a failure.
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка: " + Describe(ex);
        }

        return rows.Count == 0 ? "пусто" : string.Join(", ", rows);
    }

    private static IModelObject? DSafeObject(Func<IModelObject?> read)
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

    private IPart7 DInsert(IPart7 top, string path, double[]? placement)
    {
        var parts = top.Parts ?? throw new InvalidOperationException("IPart7.Parts → null");
        var inserted = parts.AddFromFile(path, true, true)
            ?? throw new InvalidOperationException($"AddFromFile({Path.GetFileName(path)}) → null");
        if (placement is not null)
        {
            if (inserted.Placement is not { } placement3d || !placement3d.InitByMatrix3D(DVariant(placement)))
            {
                throw new InvalidOperationException($"InitByMatrix3D({Path.GetFileName(path)}) → false");
            }

            inserted.UpdatePlacement(false);
        }

        return inserted;
    }

    private string DMakePart(string fileName, double width, double depth, double height)
    {
        var path = Path.Combine(_work, fileName);
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart
            ?? throw new InvalidOperationException("GetPart(-1) → null");
        var sketch = MakeSketch(part, editor => Rectangle(editor, 0, 0, width, depth));
        var feature = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definition = feature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam компонента вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
        if (!_doc5.SaveAs(path))
        {
            throw new InvalidOperationException("SaveAs компонента вернул false");
        }

        return path;
    }

    private static string? SafeString(Func<string?> read)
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

    private static int? SafeInt(Func<int?> read)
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

    private static double[]? DEdgeVertex(ksEdgeDefinition edge, bool start)
    {
        try
        {
            return edge.GetVertex(start) is ksVertexDefinition vertex
                && vertex.GetPoint(out var x, out var y, out var z)
                    ? [x, y, z]
                    : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or MissingMethodException)
        {
            return null;
        }
    }

    private static double? DEdgeLength(ksEdgeDefinition edge)
    {
        var start = DEdgeVertex(edge, true);
        var end = DEdgeVertex(edge, false);
        if (start is null || end is null)
        {
            return null;
        }

        var dx = end[0] - start[0];
        var dy = end[1] - start[1];
        var dz = end[2] - start[2];
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private object? DComponentEdge(double wantedLength)
    {
        var component = (_doc5?.PartCollection(true) as ksPartCollection)?.GetByIndex(0) as ksPart;
        if (component?.BodyCollection() is not ksBodyCollection bodies || bodies.GetCount() == 0
            || bodies.GetByIndex(0) is not ksBody body
            || body.FaceCollection() is not ksFaceCollection faces)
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
                    && DEdgeLength(edge) is double length
                    && Math.Abs(length - wantedLength) <= 1e-6)
                {
                    return _app5?.TransferInterface(edge, (int)ksAPITypeEnum.ksAPI7Dual, 0) ?? edge;
                }
            }
        }

        return null;
    }

    private IAxis3DBy2Points? DBuildAxis(IPart7 top, IModelContainer container, double[] from, double[] to)
    {
        try
        {
            if (top is not IAuxiliaryGeomContainer auxiliary || auxiliary.Axes3D is not { } axes)
            {
                return null;
            }

            var point1 = DPoint3D(container, from);
            var point2 = DPoint3D(container, to);
            if (point1 is null || point2 is null || axes.Add(ksObj3dTypeEnum.o3d_axis2Points) is not IAxis3DBy2Points axis)
            {
                return null;
            }

            axis.Point1 = point1;
            axis.Point2 = point2;
            return axis.Update() && axis.Valid ? axis : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static IPoint3D? DPoint3D(IModelContainer container, double[] coordinates)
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

    private ILinearPattern? DGridMaster(IPart7 top, IModelContainer container, IPart7 source,
        int count, double step)
    {
        var axis = DBuildAxis(top, container, [0, 0, 0], [1, 0, 0]);
        if (axis is null || container.FeaturePatterns is not { } patterns)
        {
            return null;
        }

        var raw = patterns.Add(ksObj3dTypeEnum.o3d_meshPartArray);
        if (raw is not ILinearPattern linear)
        {
            return null;
        }

        linear.Axis1 = axis;
        linear.Count1 = count;
        linear.Step1 = step;
        linear.Direction1 = true;
        linear.AddInitialObjects(source as IModelObject);
        linear.Update();
        _doc5!.RebuildDocument();
        return linear;
    }

    private ICircularPattern? DCircularMaster(IPart7 top, IModelContainer container, IPart7 source,
        int count, double stepDeg, bool saveInitialOrientation)
    {
        var axis = DBuildAxis(top, container, [0, 0, 0], [0, 0, 1]);
        if (axis is null || container.FeaturePatterns is not { } patterns)
        {
            return null;
        }

        var raw = patterns.Add(ksObj3dTypeEnum.o3d_circPartArray);
        if (raw is not ICircularPattern circular)
        {
            return null;
        }

        circular.Axis = axis;
        circular.Count1 = 1;
        circular.Step1 = 0;
        circular.Count2 = count;
        circular.Step2 = stepDeg;
        circular.StepByAxis = 0;
        circular.ReverseDirection = false;
        circular.SaveInitialOrientation = saveInitialOrientation;
        circular.BuildingType = ksCircularPatternBuildingTypeEnum.ksCPSaveAll;
        circular.GeometryPattern = false;
        circular.AddInitialObjects(source as IModelObject);
        circular.Update();
        _doc5!.RebuildDocument();
        return circular;
    }

    private IPathPattern? DPathMaster(IPart7 top, IModelContainer container, IPart7 source,
        object curve, int count, double step)
    {
        if (container.FeaturePatterns is not { } patterns)
        {
            return null;
        }

        var raw = patterns.Add(ksObj3dTypeEnum.o3d_curvePartArray);
        if (raw is not IPathPattern path)
        {
            return null;
        }

        path.Curves = curve;
        path.AddInitialObjects(source as IModelObject);
        path.Count = count;
        path.ByStep = true;
        path.Step = step;
        path.ReverseDirection = false;
        path.SaveInitialOrientation = true;
        path.Update();
        _doc5!.RebuildDocument();
        return path;
    }

    private (IDerivedPattern? Pattern, bool Suitable, bool Added, bool Updated, string? Error) DDerived(
        IFeaturePatterns patterns, IModelObject? master, IModelObject source, bool orientBySample,
        IModelObject? sampleExemplar = null, List<string>? log = null)
    {
        IDerivedPattern? derived = null;
        try
        {
            var raw = patterns.Add(ksObj3dTypeEnum.o3d_derivPartArray);
            derived = raw as IDerivedPattern;
            if (derived is null)
            {
                return (null, false, false, false, "Add(41) не дал IDerivedPattern");
            }

            if (master is not null)
            {
                derived.MasterPattern = master;
            }

            derived.OrientBySample = orientBySample;
            if (sampleExemplar is not null)
            {
                derived.SampleExemplar = sampleExemplar;
                log?.Add("sample after set=" + DSampleText(derived));
            }

            log?.Add("before update=" + DSampleText(derived));
            var suitable = derived.IsSuitableObject(source);
            var added = derived.AddInitialObjects(source);
            var updated = derived.Update();
            log?.Add("after update=" + DSampleText(derived));
            _doc5!.RebuildDocument();
            return (derived, suitable, added, updated, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (derived, false, false, false, Describe(ex));
        }
    }

    private static string DSampleText(IDerivedPattern derived)
    {
        var sample = DSafeObject(() => derived.SampleExemplar);
        return sample is null
            ? "null"
            : "type=" + (SafeInt(() => (int)sample.ModelObjectType)?.ToString(CultureInfo.InvariantCulture) ?? "?")
              + " name=" + (SafeString(() => sample.Name) ?? "?");
    }

    private IPart7? DPartAtOrigin(IPart7 top, double[] origin, double tolerance = 0.01)
    {
        try
        {
            var parts = top.Parts;
            var count = parts?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                if (parts?.get_Part(index) is IPart7 child
                    && DOrigin(DSummMatrix(top, child)) is { } got
                    && Math.Abs(got[0] - origin[0]) <= tolerance
                    && Math.Abs(got[1] - origin[1]) <= tolerance
                    && Math.Abs(got[2] - origin[2]) <= tolerance)
                {
                    return child;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        return null;
    }

    private IDerivedPattern? DFirstDerived(IPart7 top)
    {
        try
        {
            var container = top as IModelContainer;
            var count = container?.FeaturePatterns?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                if (container?.FeaturePatterns?.get_FeaturePattern(index) is IDerivedPattern derived)
                {
                    return derived;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        return null;
    }

    private static ksEntity? DTreeEntityByName(ksPart part, string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        try
        {
            if (part.EntityCollection(PatternTreeElement) is not ksEntityCollection collection)
            {
                return null;
            }

            for (var index = 0; index < collection.GetCount(); index++)
            {
                if (collection.GetByIndex(index) is ksEntity entity
                    && string.Equals(entity.name, name, StringComparison.Ordinal))
                {
                    return entity;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        return null;
    }

    private (IPart7 Top, IPart7 ComponentA, IPart7 ComponentB) DAssemblyWithTwoComponents(
        string aPath, string bPath, double[]? placementA = null, double[]? placementB = null)
    {
        var top = NewDocument(false, true);
        _doc5!.RebuildDocument();
        var a = DInsert(top, aPath, placementA ?? DPlacement(0, 0, 0));
        var b = DInsert(top, bPath, placementB ?? DPlacement(5, 30, 0));
        _doc5.RebuildDocument();
        return (top, a, b);
    }

    private void DerivedMeasurementsScenario()
    {
        var aPath = DMakePart("derived-a.m3d", 20, 10, 5);
        var bPath = DMakePart("derived-b.m3d", 10, 8, 5);

        DerivedPlacementScenario(aPath, bPath);
        DerivedOrientScenario(aPath, bPath, orientBySample: false);
        DerivedOrientScenario(aPath, bPath, orientBySample: true);
        DerivedSampleScenario(aPath, bPath);
        DerivedAssociativityScenario(aPath, bPath);
        DerivedMasterTypesScenario(aPath, bPath);
        DerivedInvalidScenario(aPath, bPath);
    }

    private void DerivedSameFileScenario()
    {
        const string id = "derived.same_file";
        var path = DMakePart("derived-same.m3d", 20, 10, 5);
        var top = NewDocument(false, true);
        _doc5!.RebuildDocument();
        var source = DInsert(top, path, DPlacement(0, 0, 0));
        var master = DGridMaster(top, (IModelContainer)top, source, count: 3, step: 20);
        var separate = DInsert(top, path, DPlacement(5, 30, 0));
        _doc5.RebuildDocument();
        if (master is null || separate is null)
        {
            Record(id + ".fixture", "мастер A 3 x 20 и отдельная вставка A в (5,30,0)",
                "не подготовлено", "FAIL");
            return;
        }

        Record(id + ".fixture", "мастер A 3 x 20 и отдельная вставка A в (5,30,0)",
            DComponentSignals(top, master) + "; exemplars=" + DExemplarDetails(top, master),
            "MEASURED", "чем экземпляр мастера отличается от отдельной вставки того же файла");
    }

    private string DComponentSignals(IPart7 top, IFeaturePattern? pattern = null)
    {
        var rows = new List<string>();
        try
        {
            var allIds = DPartsEx(top, ksPart7CollectionTypeEnum.ksAllParts)
                .Select(DIdentity).Where(id => id is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var uniqueIds = DPartsEx(top, ksPart7CollectionTypeEnum.ksUniqueParts)
                .Select(DIdentity).Where(id => id is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var exemplarIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var exemplarNames = new HashSet<string>(StringComparer.Ordinal);
            if (pattern is not null && pattern.GetExemplarsCounts(out var c1, out var c2))
            {
                for (var first = 1; first <= Math.Min(c1, 4); first++)
                {
                    for (var second = 1; second <= Math.Min(c2, 4); second++)
                    {
                        var exemplar = DSafeExemplar(pattern, first, second);
                        if (exemplar is null)
                        {
                            continue;
                        }

                        if (DIdentity(exemplar) is { } id)
                        {
                            exemplarIds.Add(id);
                        }

                        if (SafeString(() => exemplar.Name) is { } name)
                        {
                            exemplarNames.Add(name);
                        }
                    }
                }
            }
            var parts = top.Parts;
            var count = parts?.Count ?? 0;
            for (var index = 0; index < count; index++)
            {
                if (parts?.get_Part(index) is not IPart7 child)
                {
                    rows.Add("#" + index + ":не IPart7");
                    continue;
                }

                var owner = child.Owner;
                var identity = DIdentity(child);
                var ownerParent = owner?.OwnerFeature;
                var ownerParentId = DIdentity(ownerParent);
                var ownerParentName = SafeString(() => ownerParent?.Name) ?? "?";
                rows.Add("#" + index + " " + (SafeString(() => child.Name) ?? "?")
                    + " ref=" + (SafeInt(() => child.Reference)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                    + " group=" + (SafeInt(() => child.PartsGroupNumber)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                    + " owner=" + (SafeString(() => owner?.Name) ?? "?")
                    + " owner_type=" + (SafeInt(() => (int?)owner?.FeatureType)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                    + " owner_parent=" + ownerParentName
                    + " owner_parent_is_exemplar="
                    + (ownerParentId is not null && exemplarIds.Contains(ownerParentId) ? "да"
                        : exemplarNames.Contains(ownerParentName) ? "по имени" : "нет")
                    + " owner_label=" + (SafeString(() => owner?.Label) ?? "?")
                    + " parent=" + (SafeString(() => (child.Parent as IModelObject)?.Name) ?? "?")
                    + " in_all=" + (identity is not null && allIds.Contains(identity) ? "да" : "нет")
                    + " in_unique=" + (identity is not null && uniqueIds.Contains(identity) ? "да" : "нет")
                    + " origin=" + DPoint(DOrigin(DSummMatrix(top, child)) ?? [-1e9, -1e9, -1e9]));
            }

            rows.Add("PartsEx(all)=" + allIds.Count + ", PartsEx(unique)=" + uniqueIds.Count
                + ", Parts=" + count);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            rows.Add("ERROR: " + Describe(ex));
        }

        return string.Join("; ", rows);
    }

    private static List<IPart7> DPartsEx(IPart7 top, ksPart7CollectionTypeEnum kind)
    {
        var result = new List<IPart7>();
        try
        {
            foreach (var raw in ArrayItems(top.get_PartsEx(kind)))
            {
                if (raw is IPart7 part)
                {
                    result.Add(part);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // An unread collection is reported by the caller as an empty set.
        }

        return result;
    }

    private void DerivedPlacementScenario(string aPath, string bPath)
    {
        var id = "derived.placement";
        var (top, componentA, componentB) = DAssemblyWithTwoComponents(aPath, bPath);
        var container = (IModelContainer)top;
        var patterns = container.FeaturePatterns;
        var master = DGridMaster(top, container, componentA, count: 3, step: 20);
        if (master is null || patterns is null)
        {
            Record(id + ".fixture", "мастер-сетка и сборка подготовлены", "не подготовлено", "FAIL");
            return;
        }

        Record(id + ".master", "мастер: сетка A 3 x шаг 20; B стоит в (5,30,0)",
            "counts=" + DCounts(master) + ", exemplars=" + DExemplars(master)
            + ", details=" + DExemplarDetails(top, master)
            + "; " + DComponentDetails(top), "MEASURED",
            "A в (0,0,0),(20,0,0),(40,0,0); B в (5,30,0)");

        var (derived, suitable, added, updated, error) = DDerived(
            patterns, master as IModelObject, componentB as IModelObject, orientBySample: false);
        if (derived is null)
        {
            Record(id + ".create", "производный массив копирует ДРУГОЙ компонент B",
                error ?? "не создан", "MEASURED", "правило размещения копий");
            return;
        }

        Record(id + ".create",
            "производный массив B от сетки A 3 x шаг 20, OrientBySample=false",
            "suitable=" + suitable + ", added=" + added + ", Update=" + updated
            + ", error=" + (error ?? "нет") + "; " + DParamString(derived)
            + "; " + DComponentDetails(top),
            "MEASURED",
            "ожидание: копии B при своих источниках или в положениях экземпляров мастера");
        Record(id + ".read_back", "параметры IDerivedPattern читаются обратно",
            DParamString(derived), "MEASURED");
    }

    private void DerivedOrientScenario(string aPath, string bPath, bool orientBySample)
    {
        var id = orientBySample ? "derived.orient.true" : "derived.orient.false";
        var (top, componentA, componentB) = DAssemblyWithTwoComponents(
            aPath, bPath, DPlacement(20, 0, 0), DPlacement(5, 30, 0));
        var container = (IModelContainer)top;
        var patterns = container.FeaturePatterns;
        var master = DCircularMaster(top, container, componentA, count: 3, stepDeg: 90,
            saveInitialOrientation: false);
        if (master is null || patterns is null)
        {
            Record(id + ".fixture", "круговой мастер подготовлен", "не подготовлено", "FAIL");
            return;
        }

        Record(id + ".master", "круговой мастер A: 3 экземпляра, шаг 90, ось Z, OrientBySample=" +
            orientBySample,
            "counts=" + DCounts(master) + ", exemplars=" + DExemplars(master)
            + ", details=" + DExemplarDetails(top, master)
            + ", SaveInitialOrientation=" + SafeBool(() => master.SaveInitialOrientation)
            + "; " + DComponentDetails(top),
            "MEASURED",
            "начала и оси экземпляров кругового мастера");

        var (derived, suitable, added, updated, error) = DDerived(
            patterns, master as IModelObject, componentB as IModelObject, orientBySample);
        Record(id + ".create",
            "производный массив B от кругового мастера, OrientBySample=" + orientBySample,
            (derived is null ? "признак не создан" : DParamString(derived))
            + "; suitable=" + suitable + ", added=" + added + ", Update=" + updated
            + ", error=" + (error ?? "нет") + "; " + DComponentDetails(top),
            "MEASURED",
            "сравнить начала и оси копий B в двух режимах");
    }

    private void DerivedSampleScenario(string aPath, string bPath)
    {
        var id = "derived.sample";
        var (top, componentA, componentB) = DAssemblyWithTwoComponents(
            aPath, bPath, DPlacement(20, 0, 0), DPlacement(5, 30, 0));
        var container = (IModelContainer)top;
        var patterns = container.FeaturePatterns;
        var master = DCircularMaster(top, container, componentA, count: 3, stepDeg: 90,
            saveInitialOrientation: false);
        if (master is null || patterns is null)
        {
            Record(id + ".fixture", "круговой мастер подготовлен", "не подготовлено", "FAIL");
            return;
        }

        var farExemplar = DSafeExemplar(master, 1, 3);
        Record(id + ".part", "экземпляр мастера (1,3) прочитан из IFeaturePattern.Exemplar",
            farExemplar is null ? "null" : "type="
            + (SafeInt(() => (int)farExemplar.ModelObjectType)?.ToString(CultureInfo.InvariantCulture) ?? "?"),
            farExemplar is null ? "MEASURED" : "PASS");

        var sampleLog = new List<string>();
        var (derived, suitable, added, updated, error) = DDerived(
            patterns, master as IModelObject, componentB as IModelObject, orientBySample: true,
            sampleExemplar: farExemplar, log: sampleLog);
        Record(id + ".far",
            "SampleExemplar задан Exemplar[1,3] мастера",
            (derived is null ? "признак не создан" : DParamString(derived))
            + "; suitable=" + suitable + ", added=" + added + ", Update=" + updated
            + ", error=" + (error ?? "нет") + ", log=[" + string.Join("; ", sampleLog) + "]"
            + "; " + DComponentDetails(top),
            "MEASURED", "что принимается и меняется ли размещение");

        // The property is also set AFTER the pattern has already been built.
        var (topLate, componentALate, componentBLate) = DAssemblyWithTwoComponents(
            aPath, bPath, DPlacement(20, 0, 0), DPlacement(5, 30, 0));
        var containerLate = (IModelContainer)topLate;
        var patternsLate = containerLate.FeaturePatterns;
        var masterLate = DCircularMaster(topLate, containerLate, componentALate, count: 3, stepDeg: 90,
            saveInitialOrientation: false);
        if (masterLate is not null && patternsLate is not null)
        {
            var baseLate = DDerived(patternsLate, masterLate as IModelObject,
                componentBLate as IModelObject, orientBySample: true);
            if (baseLate.Pattern is not null)
            {
                var lateExemplar = DSafeExemplar(masterLate, 1, 3);
                baseLate.Pattern.SampleExemplar = lateExemplar;
                var readLate = DSampleText(baseLate.Pattern);
                var updatedLate = SafeBool(baseLate.Pattern.Update);
                _doc5!.RebuildDocument();
                Record(id + ".late",
                    "SampleExemplar задан ПОСЛЕ первого построения и Update",
                    "after set=" + readLate + ", Update=" + updatedLate
                    + ", params=" + DParamString(baseLate.Pattern)
                    + "; " + DComponentDetails(topLate),
                    "MEASURED", "принимается ли свойство после построения");
            }
        }

        // A second document: the property receives an unrelated component, not a master exemplar.
        var (top2, componentA2, componentB2) = DAssemblyWithTwoComponents(
            aPath, bPath, DPlacement(20, 0, 0), DPlacement(5, 30, 0));
        var container2 = (IModelContainer)top2;
        var patterns2 = container2.FeaturePatterns;
        var master2 = DCircularMaster(top2, container2, componentA2, count: 3, stepDeg: 90,
            saveInitialOrientation: false);
        if (master2 is not null && patterns2 is not null)
        {
            var unrelated = DPartAtOrigin(top2, [5, 30, 0]);
            var (derived2, suitable2, added2, updated2, error2) = DDerived(
                patterns2, master2 as IModelObject, componentB2 as IModelObject, orientBySample: true,
                sampleExemplar: unrelated as IModelObject);
            Record(id + ".unrelated",
                "SampleExemplar задан компонентом, не входящим в мастер",
                (derived2 is null ? "признак не создан" : DParamString(derived2))
                + "; suitable=" + suitable2 + ", added=" + added2 + ", Update=" + updated2
                + ", error=" + (error2 ?? "нет") + "; " + DComponentDetails(top2),
                "MEASURED", "что принимается и меняется ли размещение");
        }
    }

    private void DerivedAssociativityScenario(string aPath, string bPath)
    {
        var id = "derived.assoc";
        var (top, componentA, componentB) = DAssemblyWithTwoComponents(aPath, bPath);
        var container = (IModelContainer)top;
        var patterns = container.FeaturePatterns;
        var master = DGridMaster(top, container, componentA, count: 3, step: 20);
        if (master is null || patterns is null)
        {
            Record(id + ".fixture", "мастер-сетка подготовлена", "не подготовлено", "FAIL");
            return;
        }

        var masterName = SafeString(() => master.Owner?.Name);
        var (derived, _suitable, _added, updated, error) = DDerived(
            patterns, master as IModelObject, componentB as IModelObject, orientBySample: false);
        Record(id + ".base", "производный от сетки 3 x шаг 20",
            (derived is null ? "не создан" : DParamString(derived)) + "; Update=" + updated
            + ", error=" + (error ?? "нет") + "; " + DComponentDetails(top),
            "MEASURED");

        master.Count1 = 2;
        master.Step1 = 30;
        var masterUpdated = SafeBool(master.Update);
        _doc5!.RebuildDocument();
        Record(id + ".master_edit", "правка мастера: Count1=2, Step1=30, Update и перестроение",
            "Update=" + masterUpdated + ", master counts=" + DCounts(master)
            + "; " + DComponentDetails(top),
            "MEASURED", "производный должен перестроиться вслед за мастером");

        var assemblyPath = Path.Combine(_work, "derived-assoc.m3d");
        var saved = _doc5.SaveAs(assemblyPath);
        CloseCurrent();
        var reopened = Reopen(assemblyPath);
        var top2 = _doc7?.TopPart as IPart7;
        var derived2 = top2 is null ? null : DFirstDerived(top2);
        Record(id + ".save_reopen", "сохранение и повторное открытие",
            "saved=" + saved + ", opened=" + reopened
            + ", derived=" + (derived2 is null ? "не прочитан" : DParamString(derived2))
            + "; " + (top2 is null ? "top=null" : DComponentDetails(top2)),
            "MEASURED", "признак, мастер и начала сохраняются");

        // Deleting the master: a fresh document, master entity found through its owner name.
        var (top3, componentA3, componentB3) = DAssemblyWithTwoComponents(aPath, bPath);
        var container3 = (IModelContainer)top3;
        var patterns3 = container3.FeaturePatterns;
        var master3 = DGridMaster(top3, container3, componentA3, count: 3, step: 20);
        if (master3 is null || patterns3 is null)
        {
            Record(id + ".delete_master.fixture", "мастер для удаления подготовлен", "не подготовлено", "FAIL");
            return;
        }

        var masterName3 = SafeString(() => master3.Owner?.Name);
        var (derived3, _s, _a, updated3, error3) = DDerived(
            patterns3, master3 as IModelObject, componentB3 as IModelObject, orientBySample: false);
        var part3 = _doc5?.GetPart(-1) as ksPart;
        var entity = part3 is null ? null : DTreeEntityByName(part3, masterName3);
        Record(id + ".delete_master.find", "признак мастера найден в дереве по имени владельца",
            "name=" + (masterName3 ?? "не прочитано") + ", entity=" + (entity is null ? "null" : "найден"),
            entity is null ? "MEASURED" : "PASS");
        var deleted = false;
        if (entity is not null)
        {
            deleted = _doc5!.DeleteObject(entity);
            _doc5.RebuildDocument();
        }

        Record(id + ".delete_master", "удаление мастера DeleteObject и перестроение",
            "deleted=" + deleted + ", base derived=" + (derived3 is null ? "не создан" : DParamString(derived3))
            + ", Update=" + updated3 + ", error=" + (error3 ?? "нет")
            + ", patterns=" + DPatternList(top3) + "; " + DComponentDetails(top3),
            "MEASURED", "по справке производный массив разрушается вместе с мастером");
    }

    private void DerivedMasterTypesScenario(string aPath, string bPath)
    {
        // Path master: the trajectory is an edge of the component, as in the measured path array.
        var pathComponent = DMakePart("derived-path-part.m3d", 100, 10, 5);
        var pathTop = NewDocument(false, true);
        _doc5!.RebuildDocument();
        var pathSource = DInsert(pathTop, pathComponent, DPlacement(0, 0, 0));
        var pathSourceB = DInsert(pathTop, bPath, DPlacement(5, 30, 0));
        _doc5.RebuildDocument();
        var curve = DComponentEdge(100);
        var pathContainer = (IModelContainer)pathTop;
        var pathPatterns = pathContainer.FeaturePatterns;
        IPathPattern? pathMaster = null;
        if (curve is not null && pathPatterns is not null)
        {
            pathMaster = DPathMaster(pathTop, pathContainer, pathSource, curve, count: 3, step: 30);
        }

        Record("derived.master.path.build", "мастер вдоль кривой построен",
            "curve=" + (curve is null ? "null" : curve.GetType().Name)
            + ", master=" + (pathMaster is null ? "null" : DCounts(pathMaster))
            + ", exemplars=" + (pathMaster is null ? "нет" : DExemplars(pathMaster))
            + "; " + DComponentDetails(pathTop),
            pathMaster is null ? "MEASURED" : "PASS");
        if (pathMaster is not null && pathPatterns is not null)
        {
            var derivedPath = DDerived(pathPatterns, pathMaster as IModelObject,
                pathSourceB as IModelObject, orientBySample: false);
            Record("derived.master.path", "производный B от мастера вдоль кривой",
                (derivedPath.Pattern is null ? "не создан" : DParamString(derivedPath.Pattern))
                + "; suitable=" + derivedPath.Suitable + ", added=" + derivedPath.Added
                + ", Update=" + derivedPath.Updated + ", error=" + (derivedPath.Error ?? "нет")
                + "; " + DComponentDetails(pathTop),
                "MEASURED", "пригоден ли путь как мастер");
        }

        // Another derived pattern as the master.
        var (top, componentA, componentB) = DAssemblyWithTwoComponents(aPath, bPath);
        var componentC = DInsert(top, aPath, DPlacement(60, 60, 0));
        _doc5.RebuildDocument();
        var container = (IModelContainer)top;
        var patterns = container.FeaturePatterns;
        var grid = DGridMaster(top, container, componentA, count: 3, step: 20);
        if (grid is not null && patterns is not null)
        {
            var first = DDerived(patterns, grid as IModelObject, componentB as IModelObject, false);
            if (first.Pattern is not null)
            {
                var second = DDerived(patterns, first.Pattern as IModelObject, componentC as IModelObject, false);
                Record("derived.master.derived", "производный от другого производного массива",
                    (second.Pattern is null ? "не создан" : DParamString(second.Pattern))
                    + "; suitable=" + second.Suitable + ", added=" + second.Added
                    + ", Update=" + second.Updated + ", error=" + (second.Error ?? "нет")
                    + "; " + DComponentDetails(top),
                    "MEASURED", "пригоден ли другой производный массив как мастер");
            }
        }
    }

    private void DerivedInvalidScenario(string aPath, string bPath)
    {
        var (top, componentA, componentB) = DAssemblyWithTwoComponents(aPath, bPath);
        var container = (IModelContainer)top;
        var patterns = container.FeaturePatterns;
        if (patterns is null)
        {
            Record("derived.invalid.no_master", "производный без мастера", "контейнер недоступен", "FAIL");
            return;
        }

        var (noMaster, _s1, _a1, updated1, error1) = DDerived(
            patterns, null, componentB as IModelObject, orientBySample: false);
        Record("derived.invalid.no_master", "производный без MasterPattern",
            "Update=" + updated1 + ", error=" + (error1 ?? "нет") + ", params="
            + (noMaster is null ? "не создан" : DParamString(noMaster)) + "; " + DComponentDetails(top),
            "MEASURED", "Update=false, состав не изменился");

        var (top2, componentA2, componentB2) = DAssemblyWithTwoComponents(aPath, bPath);
        var container2 = (IModelContainer)top2;
        var patterns2 = container2.FeaturePatterns;
        var master2 = DGridMaster(top2, container2, componentA2, count: 3, step: 20);
        if (master2 is not null && patterns2 is not null)
        {
            var (notPattern, _s2, _a2, updated2, error2) = DDerived(
                patterns2, componentB2 as IModelObject, componentA2 as IModelObject, orientBySample: false);
            Record("derived.invalid.not_pattern", "MasterPattern задан компонентом, а не массивом",
                "Update=" + updated2 + ", error=" + (error2 ?? "нет") + ", params="
                + (notPattern is null ? "не создан" : DParamString(notPattern)) + "; " + DComponentDetails(top2),
                "MEASURED", "Update=false или отказ, состав не изменился");
        }

        // Source is an instance of the master (a copy and the master's own source).
        var (top3, componentA3, componentB3) = DAssemblyWithTwoComponents(aPath, bPath);
        var container3 = (IModelContainer)top3;
        var patterns3 = container3.FeaturePatterns;
        var master3 = DGridMaster(top3, container3, componentA3, count: 3, step: 20);
        if (master3 is not null && patterns3 is not null)
        {
            var copy = DPartAtOrigin(top3, [20, 0, 0]);
            var sourceModel = componentA3 as IModelObject;
            var initialOfMaster = copy is not null && sourceModel is not null
                && SafeBool(() => master3.IsInitialObject(copy as IModelObject));
            var (fromCopy, suitable3, added3, updated3, error3) = DDerived(
                patterns3, master3 as IModelObject, (copy ?? componentA3) as IModelObject, orientBySample: false);
            Record("derived.invalid.master_instance", "исходник — экземпляр мастера (копия в (20,0,0))",
                "found=" + (copy is not null) + ", initialOfMaster=" + initialOfMaster
                + ", suitable=" + suitable3 + ", added=" + added3 + ", Update=" + updated3
                + ", error=" + (error3 ?? "нет") + ", params="
                + (fromCopy is null ? "не создан" : DParamString(fromCopy)) + "; " + DComponentDetails(top3),
                "MEASURED", "что делает ядро с исходником-экземпляром мастера");

            var (top4, componentA4, componentB4) = DAssemblyWithTwoComponents(aPath, bPath);
            var container4 = (IModelContainer)top4;
            var patterns4 = container4.FeaturePatterns;
            var master4 = DGridMaster(top4, container4, componentA4, count: 3, step: 20);
            if (master4 is not null && patterns4 is not null)
            {
                var initialSource = componentA4 as IModelObject;
                var initialOfMaster4 = initialSource is not null
                    && SafeBool(() => master4.IsInitialObject(initialSource));
                var baseResult = DDerived(patterns4, master4 as IModelObject, initialSource!, orientBySample: false);
                Record("derived.invalid.master_source", "исходник — исходный объект мастера",
                    "initialOfMaster=" + initialOfMaster4 + ", suitable=" + baseResult.Suitable
                    + ", added=" + baseResult.Added + ", Update=" + baseResult.Updated
                    + ", error=" + (baseResult.Error ?? "нет") + ", params="
                    + (baseResult.Pattern is null ? "не создан" : DParamString(baseResult.Pattern))
                    + "; " + DComponentDetails(top4),
                    "MEASURED", "что делает ядро с исходным компонентом мастера");
            }
        }

        // Nested component as the source.
        var partPath = DMakePart("derived-nested-part.m3d", 10, 10, 5);
        var nestedTop = NewDocument(false, true);
        _doc5!.RebuildDocument();
        var nestedChild = DInsert(nestedTop, partPath, DPlacement(0, 0, 0));
        _doc5.RebuildDocument();
        var subPath = Path.Combine(_work, "derived-nested-sub.m3d");
        _doc5.SaveAs(subPath);
        var (top5, componentA5, _componentB5) = DAssemblyWithTwoComponents(aPath, bPath);
        var sub = DInsert(top5, subPath, DPlacement(80, 0, 0));
        _doc5.RebuildDocument();
        var nested = SafePart(sub);
        var container5 = (IModelContainer)top5;
        var patterns5 = container5.FeaturePatterns;
        var master5 = DGridMaster(top5, container5, componentA5, count: 3, step: 20);
        Record("derived.invalid.nested.fixture", "вложенный компонент получен",
            "nested=" + (nested is null ? "null" : "IPart7") + ", child=" + (nestedChild is null ? "null" : "IPart7"),
            nested is null ? "MEASURED" : "PASS");
        if (master5 is not null && patterns5 is not null && nested is not null)
        {
            var nestedResult = DDerived(patterns5, master5 as IModelObject, nested as IModelObject,
                orientBySample: false);
            Record("derived.invalid.nested", "исходник — вложенный компонент подсборки",
                "suitable=" + nestedResult.Suitable + ", added=" + nestedResult.Added
                + ", Update=" + nestedResult.Updated + ", error=" + (nestedResult.Error ?? "нет")
                + ", params=" + (nestedResult.Pattern is null ? "не создан" : DParamString(nestedResult.Pattern))
                + "; " + DComponentDetails(top5),
                "MEASURED", "что делает ядро с вложенным компонентом");
        }
    }

    private static string? DIdentity(object? value)
    {
        if (value is null)
        {
            return null;
        }

        try
        {
            var unknown = Marshal.GetIUnknownForObject(value);
            if (unknown == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return unknown.ToInt64().ToString("x16", CultureInfo.InvariantCulture);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidCastException or COMException
                                       or NotSupportedException)
        {
            return null;
        }
    }

    private static IPart7? DSafePartOf(IModelObject exemplar)
    {
        try
        {
            return exemplar.Part as IPart7;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static IModelObject? DSafeExemplar(IFeaturePattern pattern, int first, int second)
    {
        try
        {
            return pattern.Exemplar[first, second];
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private string DExemplarDetails(IPart7 top, IFeaturePattern pattern)
    {
        var rows = new List<string>();
        try
        {
            var count1 = 1;
            var count2 = 1;
            try
            {
                if (!pattern.GetExemplarsCounts(out count1, out count2))
                {
                    count1 = 1;
                    count2 = 1;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // Unreadable counts leave the single probe at (1,1).
            }

            for (var first = 1; first <= Math.Min(count1, 4); first++)
            {
                for (var second = 1; second <= Math.Min(count2, 4); second++)
                {
                    var exemplar = DSafeExemplar(pattern, first, second);
                    if (exemplar is null)
                    {
                        continue;
                    }

                    var asPart = exemplar as IPart7;
                    var origin = asPart is null ? null : DOrigin(DSummMatrix(top, asPart));
                    var exemplarPart = DSafePartOf(exemplar);
                    var exemplarOrigin = exemplarPart is null ? null : DOrigin(DSummMatrix(top, exemplarPart));
                    var matched = new List<string>();
                    try
                    {
                        var parts = top.Parts;
                        var partCount = parts?.Count ?? 0;
                        for (var index = 0; index < partCount; index++)
                        {
                            if (parts?.get_Part(index) is IPart7 child
                                && DIdentity(child) is { } childId
                                && DIdentity(exemplar) is { } exemplarId
                                && string.Equals(childId, exemplarId, StringComparison.OrdinalIgnoreCase))
                            {
                                matched.Add("#" + index);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException)
                    {
                        matched.Add("ошибка сравнения: " + Describe(ex));
                    }

                    rows.Add("[" + first + "," + second + "] type="
                        + (SafeInt(() => (int)exemplar.ModelObjectType)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                        + " class=" + exemplar.GetType().Name
                        + " part7=" + (asPart is null ? "нет" : "да")
                        + " origin=" + (origin is null ? "нет" : DPoint(origin))
                        + " owner=" + (SafeString(() => exemplar.Owner?.Name) ?? "?")
                        + " parent=" + (SafeString(() => (exemplar.Parent as IModelObject)?.Name) ?? "?")
                        + " reference=" + (SafeInt(() => exemplar.Reference)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                        + " part=" + (exemplarPart is null ? "нет" : DPoint(exemplarOrigin ?? [-1e9, -1e9, -1e9]))
                        + " matches=" + (matched.Count == 0 ? "нет" : string.Join(",", matched)));
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            rows.Add("ошибка: " + Describe(ex));
        }

        return rows.Count == 0 ? "пусто" : string.Join("; ", rows);
    }

    private static string DPatternList(IPart7 top)
    {
        try
        {
            var container = top as IModelContainer;
            var count = container?.FeaturePatterns?.Count ?? -1;
            var rows = new List<string>();
            for (var index = 0; index < count; index++)
            {
                if (container?.FeaturePatterns?.get_FeaturePattern(index) is { } pattern)
                {
                    rows.Add((SafeInt(() => (int)pattern.ModelObjectType)?.ToString(CultureInfo.InvariantCulture) ?? "?")
                        + ":" + (SafeString(() => pattern.Owner?.Name) ?? "?"));
                }
            }

            return "count=" + count + (rows.Count == 0 ? "" : " [" + string.Join("; ", rows) + "]");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка: " + Describe(ex);
        }
    }

    private static IPart7? SafePart(IPart7 component)
    {
        try
        {
            return component.Parts?.get_Part(0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }
}
