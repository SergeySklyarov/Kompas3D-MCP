using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace FeatureRefIdentityProbe;

/// <summary>Does a tree feature keep one COM identity, and can a new feature reuse a removed one?</summary>
/// <remarks>WHY A PROBE: the product can hand out one live reference per feature only when two reads of
/// the same feature answer with one COM identity. The probe also asks whether that identity survives an
/// ordinary mutation and a rebuild, and whether deleting a feature frees its identity for a new one.
/// DOC: <c>ksdocument3d_entitycollection.html</c>, <c>ksentitycollection_getbyindex.html</c>,
/// <c>ksedgedefinition_getentity.html</c>, <c>ksedgedefinition_iscircle.html</c>, <c>kscircle3dparam.html</c>,
/// <c>ithread_propers.html</c>, <c>ifeaturepatterns_add.html</c>, <c>ifillet_update.html</c>.
/// History: docs/status/TECH_DEBT.md line 170.</remarks>
internal sealed class FeatureRefIdentityProbe : IDisposable
{
    private const short OperationElement = 110;
    private const short ThreadElement = 58;
    private const short SketchElement = 5;
    private const short BaseExtrusion = 24;
    private const short CutExtrusion = 26;
    private const short Fillet = 34;
    private const short PlaneXoy = 1;
    private const short EndConditionBlind = 0;
    private const double PlateLength = 100;
    private const double PlateDepth = 60;
    private const double PlateThickness = 10;
    private const double HoleRadius = 5;
    private const double FilletRadius = 2;
    private const double ThreadPitch = 1.5;

    private readonly string _outPath;
    private readonly string _fixturePath;
    private readonly JsonArray _rows = new();
    private readonly JsonObject _facts = new();
    private readonly JsonArray _featuresInitial = new();
    private readonly JsonObject _states = new();
    private KompasObject? _app5;
    private IApplication? _app7;
    private ksDocument3D? _doc5;
    private IKompasDocument3D? _doc7;
    private ksPart? _part;
    private ksEntity? _extrusion;
    private ksEntity? _cutA;
    private ksEntity? _cutB;
    private ksEntity? _fillet;
    private ksEntity? _patternEntity;
    private ksEntity? _threadEntity;
    private string? _patternName;
    private string? _threadName;

    public FeatureRefIdentityProbe(string outPath, string fixturePath)
    {
        _outPath = outPath;
        _fixturePath = fixturePath;
    }

    public int Run()
    {
        try
        {
            Launch();
            NewDocument();
            BuildFixture();
            Measure();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException
                                       or NotSupportedException or IOException)
        {
            Row("probe", "проба дошла до конца", Describe(ex), "FAIL");
        }
        finally
        {
            Close();
            Write();
        }

        return _rows.Any(row => row?["verdict"]?.GetValue<string>() == "FAIL") ? 1 : 0;
    }

    // ── environment ─────────────────────────────────────────────────────────────────────────────

    private void Launch()
    {
        var type = Type.GetTypeFromProgID("KOMPAS.Application.5", throwOnError: false)
                   ?? throw new InvalidOperationException("ProgID KOMPAS.Application.5 не зарегистрирован");
        _app5 = Activator.CreateInstance(type) as KompasObject
                ?? throw new InvalidOperationException("KompasObject недостижим");
        _app5.Visible = false;
        _app7 = _app5.ksGetApplication7() as IApplication
                ?? throw new InvalidOperationException("ksGetApplication7 не дал IApplication");
        Fact("kompas", Safe(() => _app7.ApplicationName[true]) as string ?? "unknown");
    }

    private void NewDocument()
    {
        _doc5 = _app5!.Document3D() as ksDocument3D
                ?? throw new InvalidOperationException("Document3D не дал ksDocument3D");
        if (!_doc5.Create(true, true))
        {
            throw new InvalidOperationException("ksDocument3D.Create(true, part=true) вернул false");
        }

        _doc7 = null;
        for (var attempt = 0; attempt < 20 && _doc7 is null; attempt++)
        {
            _doc7 = _app5.TransferInterface(_doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument3D;
            if (_doc7 is null)
            {
                System.Threading.Thread.Sleep(100);
            }
        }

        if (_doc7 is null)
        {
            throw new InvalidOperationException("TransferInterface(документ → API7) не дал IKompasDocument3D");
        }

        _part = _doc5.GetPart(-1) as ksPart
                ?? throw new InvalidOperationException("ksDocument3D.GetPart(-1) не дал ksPart");
    }

    // ── fixture ─────────────────────────────────────────────────────────────────────────────────

    private void BuildFixture()
    {
        var beforeExtrusionTree = ReadFeatures();
        _extrusion = CreateExtrusion("base", -PlateLength / 2, -PlateDepth / 2,
            PlateLength / 2, PlateDepth / 2, PlateThickness);
        var afterExtrusionTree = ReadFeatures();
        var extrusionTree = NewTreeElement(beforeExtrusionTree, afterExtrusionTree);
        if (extrusionTree is not null)
        {
            RecordCreation("extrusion_tree", extrusionTree.Entity, extrusionTree.Name);
        }

        RecordCreation("extrusion_factory", _extrusion, _extrusion.name, expectedMatch: false);

        // Two features of the SAME type and size are required by the measurement: two cuts of one
        // radius and depth. The second also owns a point pattern, so its deletion has a dependent.
        _cutA = CreateCut("cutA", 0, 0);
        RecordCreation("cutA", _cutA, _cutA.name);
        _cutB = CreateCut("cutB", 30, 0);
        RecordCreation("cutB", _cutB, _cutB.name);

        var edge = FindStraightEdge(PlateThickness)
                   ?? throw new InvalidOperationException("прямое ребро плиты не найдено");
        _fillet = CreateFillet("fillet", edge);
        RecordCreation("fillet", _fillet, _fillet.name);

        var container = _doc7!.TopPart as IModelContainer
                        ?? throw new InvalidOperationException("TopPart не отвечает IModelContainer");
        var patterns = container.FeaturePatterns
                       ?? throw new InvalidOperationException("IModelContainer.FeaturePatterns не доступен");
        var raw = patterns.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern)
                  ?? throw new InvalidOperationException("FeaturePatterns.Add(PointDrivenPattern) вернул null");
        var pointPattern = raw as IPointDrivenPattern
                           ?? throw new InvalidOperationException("FeaturePatterns.Add вернул не IPointDrivenPattern");
        var source = ToModelObject(_cutB)
                     ?? throw new InvalidOperationException("cutB не перенесён в IModelObject");
        if (!raw.AddInitialObjects(source))
        {
            throw new InvalidOperationException("AddInitialObjects(cutB) вернул false");
        }

        var points = CreateDrivenPoints(container, [-30, -20, 0], [-30, 20, 0]);
        if (points.Count != 2)
        {
            throw new InvalidOperationException("точки для массива не созданы: " + points.Count);
        }

        pointPattern.DrivenObjects = points.Cast<object>().ToArray();
        pointPattern.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        pointPattern.SaveInitialOrientation = true;
        if (!SafeBool(pointPattern.Update))
        {
            throw new InvalidOperationException("IPointDrivenPattern.Update() вернул false");
        }

        _doc5!.RebuildDocument();
        _doc5.UpdateDocumentParam();
        _patternName = SafeModelName(pointPattern);
        _patternEntity = FindTreeEntity(_patternName, OperationElement);
        if (_patternEntity is null)
        {
            var after = ReadFeatures();
            Row("pattern.tree", "признак массива найден в дереве по имени",
                "name=" + (_patternName ?? "?") + "; дерево=[" + TreeText(after) + "]",
                after.Any(row => string.Equals(row.Name, _patternName, StringComparison.Ordinal)) ? "INFO" : "FAIL");
            _patternEntity = after.FirstOrDefault(row => string.Equals(row.Name, _patternName,
                StringComparison.Ordinal))?.Entity;
        }

        if (_patternEntity is null)
        {
            throw new InvalidOperationException("признак массива не найден в дереве");
        }

        RecordApi7Creation("pattern", pointPattern, _patternEntity, _patternName);

        var container7 = _doc7.TopPart as IModelContainer
                         ?? throw new InvalidOperationException("TopPart не отвечает IModelContainer после массива");
        var symbols = container7 as ISymbols3DContainer;
        var thread = symbols?.Threads?.Add() as IThread
                     ?? throw new InvalidOperationException("IThreads.Add() не дал IThread");
        var parameters = thread as IThreadsParameters
                         ?? throw new InvalidOperationException("IThread не отвечает IThreadsParameters");
        var circle = FindCircularEdge()
                     ?? throw new InvalidOperationException("круговое ребро отверстия не найдено");
        var circle7 = TransferTo7(circle) as IModelObject
                      ?? throw new InvalidOperationException("круговое ребро не перенесено в IModelObject");
        thread.BaseObject = circle7;
        thread.LeftThread = false;
        thread.AutoDiameter = false;
        parameters.Diameter = 2 * HoleRadius;
        parameters.Pitch = ThreadPitch;
        thread.AutoLenght = false;
        thread.Lenght = PlateThickness;
        if (!SafeBool(() => ((IModelObject)thread).Update()))
        {
            throw new InvalidOperationException("IThread.Update() вернул false");
        }

        _doc5.RebuildDocument();
        _doc5.UpdateDocumentParam();
        _threadName = SafeModelName(thread);
        _threadEntity = FindTreeEntity(_threadName, ThreadElement, ThreadElement);
        if (_threadEntity is null)
        {
            var after = ReadFeatures();
            Row("thread.tree", "элемент резьбы найден в дереве по имени",
                "name=" + (_threadName ?? "?") + "; дерево=[" + TreeText(after) + "]",
                after.Any(row => string.Equals(row.Name, _threadName, StringComparison.Ordinal)) ? "INFO" : "FAIL");
            _threadEntity = after.FirstOrDefault(row => string.Equals(row.Name, _threadName,
                StringComparison.Ordinal))?.Entity;
        }

        if (_threadEntity is null)
        {
            throw new InvalidOperationException("элемент резьбы не найден в дереве");
        }

        RecordApi7Creation("thread", thread, _threadEntity, _threadName);

        Directory.CreateDirectory(Path.GetDirectoryName(_fixturePath)!);
        var saved = _doc5.SaveAs(_fixturePath);
        Row("fixture.save", "деталь с шестью признаками сохранена для повторного прогона",
            $"saved={saved}, path={_fixturePath}", saved ? "PASS" : "FAIL");
        Fact("fixture", _fixturePath);
    }

    private ksEntity CreateExtrusion(string sketchName, double x1, double y1, double x2, double y2, double depth)
    {
        var part = PartNow();
        var sketch = MakeSketch(part, sketchName, editor => Rectangle(editor, x1, y1, x2, y2));
        var feature = part.NewEntity(BaseExtrusion)
                      as ksEntity ?? throw new InvalidOperationException("NewEntity(o3d_baseExtrusion) → null");
        var definition = feature.GetDefinition() as ksBaseExtrusionDefinition
                         ?? throw new InvalidOperationException("ksBaseExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, EndConditionBlind, depth, 0, false))
        {
            throw new InvalidOperationException("SetSideParam выдавливания вернул false");
        }

        if (!feature.Create())
        {
            throw new InvalidOperationException("Create() выдавливания вернул false");
        }

        _doc5!.RebuildDocument();
        _doc5.UpdateDocumentParam();
        return feature;
    }

    private ksEntity CreateCut(string sketchName, double x, double y)
    {
        var part = PartNow();
        var sketch = MakeSketch(part, sketchName, editor => editor.ksCircle(x, y, HoleRadius, 1));
        var feature = part.NewEntity(CutExtrusion)
                      as ksEntity ?? throw new InvalidOperationException("NewEntity(o3d_cutExtrusion) → null");
        var definition = feature.GetDefinition() as ksCutExtrusionDefinition
                         ?? throw new InvalidOperationException("ksCutExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, EndConditionBlind, PlateThickness, 0, false))
        {
            throw new InvalidOperationException("SetSideParam выреза вернул false");
        }

        if (!feature.Create())
        {
            throw new InvalidOperationException("Create() выреза вернул false");
        }

        _doc5!.RebuildDocument();
        _doc5.UpdateDocumentParam();
        return feature;
    }

    private ksEntity CreateFillet(string sketchName, ksEdgeDefinition edge)
    {
        var edgeEntity = edge as ksEntity ?? edge.GetEntity() as ksEntity
                         ?? throw new InvalidOperationException("ребро не развернулось в ksEntity");
        var feature = PartNow().NewEntity(Fillet) as ksEntity
                      ?? throw new InvalidOperationException("NewEntity(o3d_fillet) → null");
        var definition = feature.GetDefinition() as ksFilletDefinition
                         ?? throw new InvalidOperationException("ksFilletDefinition не получен");
        definition.radius = FilletRadius;
        definition.tangent = false;
        var array = definition.array() as ksEntityCollection
                    ?? throw new InvalidOperationException("ksFilletDefinition.array() не дал коллекцию");
        if (!array.Add(edgeEntity) || !feature.Create())
        {
            throw new InvalidOperationException("скругление " + sketchName + " не создано");
        }

        _doc5!.RebuildDocument();
        _doc5.UpdateDocumentParam();
        return feature;
    }

    private ksEntity MakeSketch(ksPart part, string name, Action<ksDocument2D> draw)
    {
        var plane = part.GetDefaultEntity(PlaneXoy) as ksEntity
                    ?? throw new InvalidOperationException("плоскость XOY не получена");
        var sketch = part.NewEntity(SketchElement) as ksEntity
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

    private ksEdgeDefinition? FindStraightEdge(double length)
    {
        var body = PartNow().GetMainBody() as ksBody
                   ?? throw new InvalidOperationException("GetMainBody() не дал ksBody");
        var faces = body.FaceCollection() as ksFaceCollection
                    ?? throw new InvalidOperationException("FaceCollection не дал ksFaceCollection");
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
                    && Math.Abs(edge.GetLength(1) - length) < 1e-6)
                {
                    return edge;
                }
            }
        }

        return null;
    }

    private ksEdgeDefinition? FindCircularEdge()
    {
        var body = PartNow().GetMainBody() as ksBody
                   ?? throw new InvalidOperationException("GetMainBody() не дал ksBody");
        var faces = body.FaceCollection() as ksFaceCollection
                    ?? throw new InvalidOperationException("FaceCollection не дал ksFaceCollection");
        for (var faceIndex = 0; faceIndex < faces.GetCount(); faceIndex++)
        {
            if (faces.GetByIndex(faceIndex) is not ksFaceDefinition face
                || face.EdgeCollection() is not ksEdgeCollection edges)
            {
                continue;
            }

            for (var edgeIndex = 0; edgeIndex < edges.GetCount(); edgeIndex++)
            {
                if (edges.GetByIndex(edgeIndex) is ksEdgeDefinition edge && edge.IsCircle())
                {
                    return edge;
                }
            }
        }

        return null;
    }

    private static List<IPoint3D> CreateDrivenPoints(IModelContainer container, params double[][] coordinates)
    {
        var points = new List<IPoint3D>();
        if (container.Points3D is not { } collection)
        {
            return points;
        }

        foreach (var coordinate in coordinates)
        {
            if (collection.Add() is not { } point)
            {
                continue;
            }

            point.X = coordinate[0];
            point.Y = coordinate[1];
            point.Z = coordinate[2];
            if (point.Update())
            {
                points.Add(point);
            }
        }

        return points;
    }

    // ── reads ───────────────────────────────────────────────────────────────────────────────────

    private List<FeatureOccurrence> ReadFeatures()
    {
        var rows = new List<FeatureOccurrence>();
        ReadCollection(OperationElement, "operation", rows);
        ReadCollection(ThreadElement, "thread", rows);
        return rows;
    }

    private void ReadCollection(short type, string source, List<FeatureOccurrence> rows)
    {
        var collection = PartNow().EntityCollection(type) as ksEntityCollection
                         ?? throw new InvalidOperationException($"EntityCollection({type}) не дал коллекцию");
        for (var index = 0; index < collection.GetCount(); index++)
        {
            if (collection.GetByIndex(index) is ksEntity entity)
            {
                rows.Add(new FeatureOccurrence(source, index, entity.type,
                    entity.name ?? string.Empty, entity, Identity(entity)));
            }
        }
    }

    private ksPart PartNow() =>
        _doc5?.GetPart(-1) as ksPart
        ?? throw new InvalidOperationException("ksDocument3D.GetPart(-1) не дал ksPart");

    private ksEntity? FindTreeEntity(string? name, short collectionType, short? entityType = null)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var collection = PartNow().EntityCollection(collectionType) as ksEntityCollection;
        if (collection is null)
        {
            return null;
        }

        for (var index = 0; index < collection.GetCount(); index++)
        {
            if (collection.GetByIndex(index) is ksEntity entity
                && (entityType is null || entity.type == entityType)
                && string.Equals(entity.name, name, StringComparison.Ordinal))
            {
                return entity;
            }
        }

        return null;
    }

    private static string TreeText(IReadOnlyList<FeatureOccurrence> rows) =>
        string.Join("; ", rows.Select(row =>
            $"{row.Source}[{row.Index}] type={row.Type} name='{row.Name}'"));

    private FeatureOccurrence? FindOccurrence(IReadOnlyList<FeatureOccurrence> rows, string? name, short type) =>
        rows.FirstOrDefault(row => row.Type == type
                                   && string.Equals(row.Name, name, StringComparison.Ordinal));

    private void RecordCreation(string label, object created, string? name, bool expectedMatch = true)
    {
        var createdId = Identity(created);
        var rows = ReadFeatures();
        var occurrence = rows.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.Ordinal));
        var matches = createdId is not null && occurrence is not null
                      && string.Equals(createdId, occurrence.Identity, StringComparison.Ordinal);
        Row("creation." + label,
            "тождество объекта, возвращённого построением, совпадает с EntityCollection",
            $"created={Short(createdId)}, collection={Short(occurrence?.Identity)}, "
            + $"name={name ?? "?"}, type={occurrence?.Type.ToString(CultureInfo.InvariantCulture) ?? "?"}, "
            + $"features={rows.Count}",
            matches ? "PASS" : expectedMatch ? "FAIL" : "MEASURED");
    }

    private static FeatureOccurrence? NewTreeElement(IReadOnlyList<FeatureOccurrence> before,
        IReadOnlyList<FeatureOccurrence> after) =>
        after.FirstOrDefault(row => before.All(existing =>
            !string.Equals(existing.Identity, row.Identity, StringComparison.Ordinal)));

    private void RecordApi7Creation(string label, object api7Object, ksEntity treeEntity, string? name)
    {
        var api7Id = Identity(api7Object);
        var treeId = Identity(treeEntity);
        var rows = ReadFeatures();
        var occurrence = rows.FirstOrDefault(row => string.Equals(row.Name, name, StringComparison.Ordinal));
        Row("creation." + label,
            "объект API7 и элемент дерева имеют разные тождества, а элемент дерева совпадает с EntityCollection",
            $"api7={Short(api7Id)}, tree={Short(treeId)}, collection={Short(occurrence?.Identity)}, "
            + $"name={name ?? "?"}, features={rows.Count}",
            treeId is not null && occurrence is not null
            && string.Equals(treeId, occurrence.Identity, StringComparison.Ordinal) ? "PASS" : "FAIL");
    }

    // ── measurement ─────────────────────────────────────────────────────────────────────────────

    private void Measure()
    {
        var first = ReadFeatures();
        var second = ReadFeatures();
        _states["initial"] = StateJson(first);
        foreach (var row in first)
        {
            _featuresInitial.Add(new JsonObject
            {
                ["source"] = row.Source,
                ["index"] = row.Index,
                ["type"] = row.Type,
                ["name"] = row.Name,
                ["identity"] = row.Identity,
            });
        }

        Row("reads.two",
            "два чтения EntityCollection дают у одного признака одно тождество (110 и 58)",
            $"{first.Zip(second).Count(pair => string.Equals(pair.First.Identity, pair.Second.Identity, StringComparison.Ordinal))}"
            + $" из {first.Count}; длины {first.Count}/{second.Count}",
            first.Count > 0 && first.Count == second.Count
            && first.Zip(second).All(pair => string.Equals(pair.First.Identity, pair.Second.Identity,
                StringComparison.Ordinal)) ? "PASS" : "FAIL");

        Row("features.distinct",
            "разные признаки имеют разные тождества",
            $"различных {first.Where(row => row.Identity is not null).Select(row => row.Identity).Distinct().Count()}"
            + $" из {first.Count}",
            first.Count > 0 && first.All(row => row.Identity is not null)
            && first.Select(row => row.Identity).Distinct().Count() == first.Count ? "PASS" : "FAIL");

        var logicalTypes = first.Select(row => row.Type).Distinct().ToList();
        var cutCount = first.Count(row => row.Type == CutExtrusion);
        Row("features.types",
            "деталь несёт не меньше пяти типов признаков и два признака одного типа и размера",
            $"типов={logicalTypes.Count} [{string.Join(", ", logicalTypes)}], вырезов типа {CutExtrusion}={cutCount}",
            logicalTypes.Count >= 5 && cutCount >= 2 ? "PASS" : "FAIL");

        MeasureMutation(first);
        MeasureRebuild();
        MeasureDeletion();
    }

    private void MeasureMutation(IReadOnlyList<FeatureOccurrence> before)
    {
        var definition = _extrusion!.GetDefinition() as ksBaseExtrusionDefinition
                         ?? throw new InvalidOperationException("определение выдавливания не прочитано для правки");
        var wrote = definition.SetSideParam(true, EndConditionBlind, PlateThickness + 2, 0, false);
        var updated = SafeBool(_extrusion.Update);
        _doc5!.RebuildDocument();
        _doc5.UpdateDocumentParam();
        var after = ReadFeatures();
        _states["mutation"] = StateJson(after);
        var same = SameByIdentity(before, after, out var compared, out var changed);
        Row("identity.ordinary_mutation",
            "обычная правка другого признака не меняет тождество остальных признаков",
            $"SetSideParam={wrote}, Update={updated}, сравнено={compared}, без_изменений={same}, "
            + $"изменились=[{string.Join("; ", changed)}]",
            "MEASURED");
        Fact("mutation_changed", string.Join("; ", changed));
    }

    private void MeasureRebuild()
    {
        var before = ReadFeatures();
        _doc5!.RebuildDocument();
        _doc5.UpdateDocumentParam();
        var after = ReadFeatures();
        _states["rebuild"] = StateJson(after);
        var same = SameByIdentity(before, after, out var compared, out var changed);
        Row("identity.rebuild",
            "RebuildDocument без правки параметров сохраняет тождество признаков (наблюдение)",
            $"сравнено={compared}, совпало={same}, изменились=[{string.Join("; ", changed)}]",
            "MEASURED");
        Fact("rebuild_changed", string.Join("; ", changed));
    }

    private void MeasureDeletion()
    {
        var before = ReadFeatures();
        var oldFilletCount = before.Count(row => row.Type == Fillet);
        var currentFillet = before.FirstOrDefault(row => row.Type == Fillet)?.Entity
                            ?? throw new InvalidOperationException("скругление не найдено перед удалением");
        var oldFillet = Identity(currentFillet);
        if (!_doc5!.DeleteObject(currentFillet))
        {
            Row("deletion.fillet", "удаление признака скругления", "DeleteObject вернул false", "FAIL");
            return;
        }

        _doc5.RebuildDocument();
        var afterDelete = ReadFeatures();
        _states["delete_fillet"] = StateJson(afterDelete);
        var oldFilletAbsent = afterDelete.All(row => !string.Equals(row.Identity, oldFillet, StringComparison.Ordinal));
        Row("deletion.fillet_removed", "удалённый признак не читается после DeleteObject и перестроения",
            $"старое={Short(oldFillet)}, было={oldFilletCount}, после={afterDelete.Count(row => row.Type == Fillet)}, "
            + $"тождество отсутствует={oldFilletAbsent}",
            oldFilletAbsent ? "PASS" : "FAIL");
        Row("deletion.fillet_is_created",
            "что отвечает IsCreated() старой обёртки удалённого признака (наблюдение)",
            $"old={Short(oldFillet)}, IsCreated={SafeBool(currentFillet.IsCreated)}",
            "MEASURED");

        var edge = FindStraightEdge(PlateThickness + 2)
                   ?? throw new InvalidOperationException("ребро для нового скругления не найдено");
        _fillet = CreateFillet("fillet-new", edge);
        var newFillet = Identity(_fillet);
        var afterNew = ReadFeatures();
        _states["new_fillet"] = StateJson(afterNew);
        Row("deletion.fillet_new_identity",
            "новое скругление не получает тождество удалённого (повторное использование IUnknown)",
            $"old={Short(oldFillet)}, new={Short(newFillet)}, reuse={string.Equals(oldFillet, newFillet, StringComparison.Ordinal)}",
            oldFillet is not null && newFillet is not null
            && !string.Equals(oldFillet, newFillet, StringComparison.Ordinal) ? "PASS" : "FAIL");
        RecordCreation("fillet_after_delete", _fillet, _fillet.name);

        // Cascade: cutB owns the point pattern. Delete cutB and read what left the tree.
        var beforeCascade = ReadFeatures();
        var cutB = FindOccurrence(beforeCascade, _cutB!.name, CutExtrusion)
                   ?? throw new InvalidOperationException("исходный вырез массива не найден перед удалением");
        var oldCutB = Identity(cutB.Entity);
        var oldPattern = beforeCascade.FirstOrDefault(row => string.Equals(row.Name, _patternName,
            StringComparison.Ordinal))?.Identity;
        if (!_doc5.DeleteObject(cutB.Entity))
        {
            Row("deletion.cascade", "удаление выреза с зависимым массивом", "DeleteObject вернул false", "FAIL");
            return;
        }

        _doc5.RebuildDocument();
        var afterCascade = ReadFeatures();
        _states["delete_cut_cascade"] = StateJson(afterCascade);
        var patternGone = afterCascade.All(row => !string.Equals(row.Name, _patternName, StringComparison.Ordinal));
        Row("deletion.cascade_removed",
            "удаление выреза сносит зависимый массив, а не оставляет его в дереве",
            $"pattern='{_patternName}' отсутствует={patternGone}; признаков {beforeCascade.Count}→{afterCascade.Count}",
            patternGone ? "PASS" : "FAIL");
        var patternEntity = beforeCascade.FirstOrDefault(row => string.Equals(row.Name, _patternName,
            StringComparison.Ordinal))?.Entity;
        Row("deletion.cascade_is_created",
            "что отвечает IsCreated() старых обёрток удалённого выреза и снесённого массива (наблюдение)",
            $"cutB={SafeBool(cutB.Entity.IsCreated)}, pattern={(patternEntity is null ? "нет обёртки" : SafeBool(patternEntity.IsCreated).ToString())}",
            "MEASURED");

        var newCut = CreateCut("cutC", -30, 0);
        var newCutId = Identity(newCut);
        _states["new_cut"] = StateJson(ReadFeatures());
        Row("deletion.cut_new_identity",
            "новый вырез после удаления не получает тождество удалённого выреза или снесённого массива",
            $"old_cut={Short(oldCutB)}, old_pattern={Short(oldPattern)}, new_cut={Short(newCutId)}",
            oldCutB is not null && oldPattern is not null && newCutId is not null
            && !string.Equals(oldCutB, newCutId, StringComparison.Ordinal)
            && !string.Equals(oldPattern, newCutId, StringComparison.Ordinal) ? "PASS" : "FAIL");
    }

    private static bool SameByIdentity(IReadOnlyList<FeatureOccurrence> before,
        IReadOnlyList<FeatureOccurrence> after, out int compared, out List<string> changed)
    {
        compared = 0;
        changed = new List<string>();
        foreach (var row in before)
        {
            var match = after.FirstOrDefault(candidate => candidate.Type == row.Type
                                                          && string.Equals(candidate.Name, row.Name,
                                                              StringComparison.Ordinal));
            if (match is null)
            {
                changed.Add(row.Name + ":gone");
                continue;
            }

            compared++;
            if (!string.Equals(row.Identity, match.Identity, StringComparison.Ordinal))
            {
                changed.Add(row.Name + ":" + Short(row.Identity) + "->" + Short(match.Identity));
            }
        }

        return changed.Count == 0;
    }

    private static JsonArray StateJson(IReadOnlyList<FeatureOccurrence> rows)
    {
        var array = new JsonArray();
        foreach (var row in rows)
        {
            array.Add(new JsonObject
            {
                ["source"] = row.Source,
                ["index"] = row.Index,
                ["type"] = row.Type,
                ["name"] = row.Name,
                ["identity"] = row.Identity,
            });
        }

        return array;
    }

    // ── identity and report helpers ─────────────────────────────────────────────────────────────

    private static string? Identity(object? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            var unknown = Marshal.GetIUnknownForObject(payload);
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

    private static string? Short(string? identity) =>
        identity is null ? "—" : "0x" + identity.TrimStart('0');

    private IModelObject? ToModelObject(object? raw) => TransferTo7(raw) as IModelObject;

    private object? TransferTo7(object? raw)
    {
        if (raw is null)
        {
            return null;
        }

        try
        {
            return _app5?.TransferInterface(raw, (int)ksAPITypeEnum.ksAPI7Dual, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static string? SafeModelName(IModelObject? modelObject)
    {
        try
        {
            return modelObject?.Name;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static bool SafeBool(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static string? Safe(Func<object?> read)
    {
        try
        {
            return read() as string;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private void Row(string probe, string what, string observed, string verdict)
    {
        _rows.Add(new JsonObject
        {
            ["probe"] = probe,
            ["what"] = what,
            ["observed"] = observed,
            ["verdict"] = verdict,
        });
        Console.WriteLine("{0,-30} {1} | {2}", probe, observed, verdict);
    }

    private void Fact(string name, object? value)
    {
        _facts[name] = value is null ? null : JsonValue.Create(value);
    }

    private static string Describe(Exception ex) => ex.GetType().Name + ": " + ex.Message;

    // ── teardown ───────────────────────────────────────────────────────────────────────────────

    private void Close()
    {
        try
        {
            _doc7?.Close(DocumentCloseOptions.kdDoNotSaveChanges);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // The fixture was saved before the destructive part: nothing to lose if close did not take.
        }

        try
        {
            _app5?.Quit();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // A probe that cannot quit KOMPAS still has its measurements.
        }

        if (_app5 is not null)
        {
            Marshal.FinalReleaseComObject(_app5);
        }
    }

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_outPath)!);
        var document = new JsonObject
        {
            ["probe"] = "feature-ref-identity",
            ["measured_at"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            ["kompas"] = _facts["kompas"]?.GetValue<string>(),
            ["fixture"] = _fixturePath,
            ["facts"] = _facts,
            ["rows"] = _rows,
            ["features"] = _featuresInitial,
            ["states"] = _states,
        };
        File.WriteAllText(_outPath, document.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            }),
            new System.Text.UTF8Encoding(false));
        Console.WriteLine();
        Console.WriteLine("отчёт: " + _outPath);
    }

    public void Dispose()
    {
        // Close() is called from Run's finally; the object owns no unmanaged handle of its own.
    }

    private sealed record FeatureOccurrence(
        string Source, int Index, short Type, string Name, ksEntity Entity, string? Identity);
}
