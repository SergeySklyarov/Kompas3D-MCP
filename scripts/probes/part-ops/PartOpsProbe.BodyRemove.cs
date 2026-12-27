using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Body removal measurements through typed TLB slot twins, before tool code.</summary>
/// <remarks>INVARIANT: every call to the remover interfaces goes by vtable slot, not IDispatch. The probe
/// measures the installed KOMPAS; it references nothing from src. History:
/// docs/decisions/part-ops.md#remove-body</remarks>
internal sealed partial class PartOpsProbe
{
    private const int RemoveBodyTreeCollection = 110;

    private sealed record BodyInfo(int Index, int? Faces, double? Volume, string Place);

    private sealed record RemoverAttempt(
        IBodySurfaceRemoverTwin? Remover, bool? Updated, string? Error);

    private IBodySurfaceRemoversTwin TwinRemovers()
    {
        var top = _doc7?.TopPart as ISurfaceContainerTwin;
        return top?.get_BodySurfaceRemovers()
            ?? throw new InvalidOperationException("ISurfaceContainer.BodySurfaceRemovers → null");
    }

    private IBody7? ModelBody(ksBody? body)
    {
        if (body is null)
        {
            return null;
        }

        try
        {
            return Transfer<IBody7>(body);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private RemoverAttempt TryRemoveModels(IBodySurfaceRemoverTwin remover, params ksBody?[] bodies)
    {
        var models = new List<object>(bodies.Length);
        foreach (var body in bodies)
        {
            var model = ModelBody(body);
            if (model is null)
            {
                return new RemoverAttempt(remover, null, "тело не перенесено в IBody7");
            }

            models.Add(model);
        }

        return TryRemove(remover, models.ToArray());
    }

    private RemoverAttempt TryRemove(IBodySurfaceRemoverTwin remover, object deleting)
    {
        try
        {
            remover.set_DeletingObjects(deleting);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or ArgumentException or InvalidOperationException)
        {
            return new RemoverAttempt(remover, null, "set_DeletingObjects: " + Describe(ex));
        }

        try
        {
            return new RemoverAttempt(remover, remover.Update(), null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or InvalidOperationException)
        {
            return new RemoverAttempt(remover, null, "Update: " + Describe(ex));
        }
    }

    private string BodyRows()
    {
        try
        {
            var args = _doc5?.GetPart(-1) as ksPart;
            var bodies = args?.BodyCollection() as ksBodyCollection;
            if (bodies is null)
            {
                return "тела не читаются";
            }

            var rows = new List<string>();
            for (var index = 0; index < bodies.GetCount(); index++)
            {
                if (bodies.GetByIndex(index) is ksBody body)
                {
                    rows.Add(BodyText(body, index));
                }
            }

            return "bodies=" + bodies.GetCount() + " [" + string.Join("; ", rows) + "]";
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка чтения тел: " + Describe(ex);
        }
    }

    private static string BodyText(ksBody body, int index)
    {
        double? volume = null;
        int? faces = null;
        string place = "?";
        try
        {
            if (body.CalcMassInertiaProperties(17) is ksMassInertiaParam properties)
            {
                volume = properties.v;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or MissingMethodException)
        {
            volume = null;
        }

        try
        {
            if (body.FaceCollection() is ksFaceCollection collection)
            {
                faces = collection.GetCount();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            faces = null;
        }

        try
        {
            if (body.GetGabarit(out var x1, out var y1, out var z1, out var x2, out var y2, out var z2))
            {
                place = $"[{x1:0.###}..{x2:0.###},{y1:0.###}..{y2:0.###},{z1:0.###}..{z2:0.###}]";
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            place = "?";
        }

        var volumeText = volume?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?";
        var facesText = faces?.ToString(CultureInfo.InvariantCulture) ?? "?";
        return $"#{index}:V={volumeText},F={facesText},{place}";
    }

    private static string DeletingText(object? raw)
    {
        if (raw is null)
        {
            return "null";
        }

        if (raw is Array array)
        {
            var parts = new List<string>();
            foreach (var item in array)
            {
                parts.Add(DeletingItemText(item));
            }

            return $"массив[{array.Length}]: [{string.Join("; ", parts)}]";
        }

        return DeletingItemText(raw);
    }

    private static string DeletingItemText(object? item)
    {
        if (item is null)
        {
            return "null";
        }

        if (item is IBody7 body7)
        {
            return "IBody7(ref=" + SafeInt(() => body7.Reference)?.ToString(CultureInfo.InvariantCulture) + ")";
        }

        if (item is ksBody body)
        {
            try
            {
                var properties = body.CalcMassInertiaProperties(17) as ksMassInertiaParam;
                var volume = properties?.v.ToString("0.###", CultureInfo.InvariantCulture) ?? "?";
                var faces = (body.FaceCollection() as ksFaceCollection)?.GetCount();
                return $"ksBody(V={volume},F={faces})";
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                return "ksBody(чтение отказало)";
            }
        }

        return item.GetType().FullName ?? "object";
    }

    private string TreeHealth()
    {
        try
        {
            var part = _doc5?.GetPart(-1) as ksPart;
            if (part?.EntityCollection(RemoveBodyTreeCollection) is not ksEntityCollection entities)
            {
                return "дерево не прочитано";
            }

            var rows = new List<string>();
            for (var index = 0; index < entities.GetCount(); index++)
            {
                if (entities.GetByIndex(index) is not ksEntity entity)
                {
                    continue;
                }

                var state = "?";
                try
                {
                    var feature = entity.GetFeature() as ksFeature;
                    if (feature is not null)
                    {
                        state = $"valid={feature.IsValid()},error={feature.objectError},"
                            + $"excluded={feature.excluded}";
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    state = "состояние не прочитано";
                }

                rows.Add($"{entity.type}:{entity.name}[{state}]");
            }

            return rows.Count == 0 ? "операций нет" : string.Join("; ", rows);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка дерева: " + Describe(ex);
        }
    }

    private ksEntity? FindTreeEntityByName(string name)
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        var entities = part?.EntityCollection(RemoveBodyTreeCollection) as ksEntityCollection;
        if (entities is null)
        {
            return null;
        }

        for (var index = 0; index < entities.GetCount(); index++)
        {
            if (entities.GetByIndex(index) is ksEntity entity
                && string.Equals(entity.name, name, StringComparison.Ordinal))
            {
                return entity;
            }
        }

        return null;
    }

    private string FeatureLinkRows()
    {
        try
        {
            var part = _doc5?.GetPart(-1) as ksPart;
            var entities = part?.EntityCollection(RemoveBodyTreeCollection) as ksEntityCollection;
            if (entities is null)
            {
                return "дерево не прочитано";
            }

            var rows = new List<string>();
            for (var index = 0; index < entities.GetCount(); index++)
            {
                if (entities.GetByIndex(index) is not ksEntity entity)
                {
                    continue;
                }

                var model = Transfer<IModelObject>(entity);
                string? ownerName = null;
                var bodies = new List<string>();
                var featureBodies = new List<string>();
                try
                {
                    var feature = entity.GetFeature() as ksFeature;
                    if (feature?.BodyCollection() is ksBodyCollection own)
                    {
                        for (var ownIndex = 0; ownIndex < own.GetCount(); ownIndex++)
                        {
                            if (own.GetByIndex(ownIndex) is ksBody ownBody)
                            {
                                featureBodies.Add(BodyText(ownBody, ownIndex));
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    featureBodies.Add("ошибка:" + Describe(ex));
                }

                try
                {
                    var owner = model?.Owner;
                    ownerName = owner?.Name;
                    foreach (var item in ArrayItems(owner?.ResultBodies))
                    {
                        bodies.Add(DeletingItemText(item));
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    bodies.Add("ошибка:" + Describe(ex));
                }

                rows.Add($"{entity.type}:{entity.name} model={(model is null ? "null" : "IModelObject")} "
                    + $"owner={ownerName ?? "?"} results=[{string.Join(",", bodies)}] "
                    + $"bodycollection=[{string.Join(";", featureBodies)}]");
            }

            return string.Join("; ", rows);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка связей: " + Describe(ex);
        }
    }

    private string BodyRefRows()
    {
        try
        {
            var part = _doc5?.GetPart(-1) as ksPart;
            var bodies = part?.BodyCollection() as ksBodyCollection;
            if (bodies is null)
            {
                return "тела не коллекция";
            }

            var rows = new List<string>();
            for (var index = 0; index < bodies.GetCount(); index++)
            {
                var body = bodies.GetByIndex(index) as ksBody;
                var reference = body is null ? null : SafeInt(() => ModelBody(body)?.Reference);
                rows.Add($"#{index}:ref={reference?.ToString(CultureInfo.InvariantCulture) ?? "?"}:"
                    + (body is null ? "?" : BodyText(body, index)));
            }

            return "bodies=" + bodies.GetCount() + " [" + string.Join("; ", rows) + "]";
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return "ошибка чтения тел: " + Describe(ex);
        }
    }

    private void AddBaseBoxAt(ksPart part, double x, double y, double length, double depth, double height)
    {
        var sketch = MakeSketch(part, editor => Rectangle(editor, x, y, x + length, y + depth));
        var feature = part.NewEntity(24) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_baseExtrusion) → null");
        var definition = feature.GetDefinition() as ksBaseExtrusionDefinition
            ?? throw new InvalidOperationException("ksBaseExtrusionDefinition не получен");
        definition.SetSketch(sketch);
        if (!definition.SetSideParam(true, 0, height, 0, false))
        {
            throw new InvalidOperationException("SetSideParam базового бруска вернул false");
        }

        feature.Create();
        part.Update();
        _doc5!.RebuildDocument();
    }

    private void RemoveBodyFusedReferencesScenario()
    {
        var id = "remove_body.fused_refs";
        foreach (var operation in new[] { "union", "difference", "intersect" })
        {
            NewDocument(true, false);
            var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
            AddBaseBoxAt(part, 0, 0, 40, 30, 10);
            AddBaseBoxAt(part, 20, 0, 40, 30, 10);
            _doc5!.RebuildDocument();
            RefreshApi7();
            var before = BodyRefRows();
            var collection = (part.BodyCollection() as ksBodyCollection)!;
            var left = collection.GetCount() > 0 ? collection.GetByIndex(0) as ksBody : null;
            var right = collection.GetCount() > 1 ? collection.GetByIndex(1) as ksBody : null;
            var leftRef = left is null ? null : SafeInt(() => ModelBody(left)?.Reference);
            var rightRef = right is null ? null : SafeInt(() => ModelBody(right)?.Reference);
            var container = _doc7?.TopPart as IModelContainer;
            var rawBoolean = container?.Booleans.Add();
            var boolean = rawBoolean as IBoolean;
            var kind = operation switch
            {
                "union" => ksBooleanType.ksUnion,
                "difference" => ksBooleanType.ksDifference,
                _ => ksBooleanType.ksIntersect,
            };
            var created = "не создана";
            if (boolean is not null && left is not null && right is not null
                && Transfer<IKompasAPIObject>(left) is { } leftModel
                && Transfer<IKompasAPIObject>(right) is { } rightModel)
            {
                boolean.BaseObject = leftModel;
                boolean.ModifyObjects = new object[] { rightModel };
                boolean.BooleanType = kind;
                boolean.SaveCopyBaseObject = false;
                boolean.SaveCopyModifyObjects = false;
                created = "Update=" + SafeBool(() => boolean.Update());
            }

            _doc5.RebuildDocument();
            var afterBoolean = BodyRefRows();
            var partC = _doc5.GetPart(-1) as ksPart
                ?? throw new InvalidOperationException("GetPart → null");
            AddBaseBoxAt(partC, 100, 0, 40, 30, 10);
            var beforeRemove = BodyRefRows();
            RefreshApi7();
            var current = (partC.BodyCollection() as ksBodyCollection)!;
            ksBody? resultBody = null;
            ksBody? otherBody = null;
            var resultBounds = "?";
            for (var index = 0; index < current.GetCount(); index++)
            {
                if (current.GetByIndex(index) is not ksBody body
                    || !body.GetGabarit(out var x1, out var y1, out var z1,
                        out var x2, out var y2, out var z2))
                {
                    continue;
                }

                if (x1 < 50)
                {
                    resultBody = body;
                    resultBounds = $"[{x1:0.###}..{x2:0.###},{y1:0.###}..{y2:0.###},{z1:0.###}..{z2:0.###}]";
                }
                else
                {
                    otherBody = body;
                }
            }

            var resultRef = resultBody is null ? null : SafeInt(() => ModelBody(resultBody)?.Reference);
            var otherRef = otherBody is null ? null : SafeInt(() => ModelBody(otherBody)?.Reference);
            var remover = TwinRemovers().Add();
            var setBefore = DeletingText(remover.get_DeletingObjects());
            var attempt = resultBody is null
                ? new RemoverAttempt(remover, null, "тело-результат не найдено")
                : TryRemoveModels(remover, resultBody);
            _doc5.RebuildDocument();
            var afterRemove = BodyRefRows();
            var setAfter = DeletingText(remover.get_DeletingObjects());
            Record(id + "." + operation + ".remove",
                "какую ссылку отдаёт DeletingObjects после удаления тела булевой операции",
                $"A={leftRef}, B={rightRef}, before={before}; boolean={created}; afterBoolean={afterBoolean}; "
                + $"result={resultRef}{resultBounds}, other={otherRef}; beforeRemove={beforeRemove}; "
                + $"setBefore={setBefore}; Update={attempt.Updated}/{attempt.Error ?? "ok"}; "
                + $"afterRemove={afterRemove}; setAfter={setAfter}",
                attempt.Updated == true ? "PASS" : "FAIL",
                "после перестроения ссылка DeletingObjects сверяется с A, B и результатом");

            var edit = otherBody is null
                ? new RemoverAttempt(remover, null, "тело C не найдено")
                : TryRemoveModels(remover, otherBody);
            _doc5.RebuildDocument();
            var afterEdit = BodyRefRows();
            var setAfterEdit = DeletingText(remover.get_DeletingObjects());
            Record(id + "." + operation + ".edit",
                "замена набора: тело-результат булевой операции возвращается, C удаляется",
                $"setBeforeEdit={setAfter}; Update={edit.Updated}/{edit.Error ?? "ok"}; "
                + $"afterEdit={afterEdit}; setAfterEdit={setAfterEdit}",
                edit.Updated == true ? "PASS" : "FAIL",
                "возвращённое тело сверяется по ссылке с A, B и результатом");
        }
    }

    private void RemoveBodyTwoBodiesScenario()
    {
        const string id = "remove_body.two";

        foreach (var target in new[] { 1, 0 })
        {
            NewDocument(true, false);
            var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
            AddBoxAt(part, 0, 0, 40, 30, 10);
            AddBoxAt(part, 100, 0, 40, 30, 10);
            _doc5!.RebuildDocument();
            var before = BodyRows();
            RefreshApi7();
            var bodies = (part.BodyCollection() as ksBodyCollection)!;
            var targetBody = bodies.GetByIndex(target) as ksBody
                ?? throw new InvalidOperationException("тело не получено");
            var remover = TwinRemovers().Add();
            var attempt = TryRemoveModels(remover, targetBody);
            var afterUpdate = BodyRows();

            var top = _doc7?.TopPart as IPart7;
            var rebuiltModel = SafeBool(() => top?.RebuildModel(true) ?? false);
            var afterRebuildModel = BodyRows();
            _doc5.RebuildDocument();
            var afterRebuildDocument = BodyRows();

            Record(id + ".target" + target, $"два тела, удалить тело #{target}",
                $"before={before}; attempt={attempt.Updated}/{attempt.Error ?? "ok"}; "
                + $"Update={afterUpdate}; RebuildModel={afterRebuildModel} ({rebuiltModel}); "
                + $"RebuildDocument={afterRebuildDocument}; tree={TreeHealth()}",
                attempt.Updated == true ? "PASS" : "FAIL",
                $"тело #{target} исчезло, другое с тем же объёмом и гранями");
        }
    }

    private void RemoveBodySeveralScenario()
    {
        const string id = "remove_body.several";

        // Array of ksBody in reverse order.
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part, 0, 0, 40, 30, 10);
        AddBoxAt(part, 100, 0, 40, 30, 10);
        AddBoxAt(part, 200, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var all = new[] { bodies.GetByIndex(0) as ksBody, bodies.GetByIndex(1) as ksBody,
            bodies.GetByIndex(2) as ksBody };
        var before = BodyRows();
        var remover = TwinRemovers().Add();
        var attempt = TryRemove(remover, new object[] { all[2]!, all[0]! });
        _doc5.RebuildDocument();
        Record(id + ".array_ksbody", "три тела, одним вызовом удалить #2 и #0 (обратный порядок), массив ksBody",
            $"before={before}; Update={attempt.Updated}/{attempt.Error ?? "ok"}; after={BodyRows()}; "
            + $"read={DeletingText(remover.get_DeletingObjects())}",
            attempt.Updated == true ? "PASS" : "FAIL",
            "остаётся ровно тело #1");

        // Array of IBody7.
        NewDocument(true, false);
        var part7 = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part7, 0, 0, 40, 30, 10);
        AddBoxAt(part7, 100, 0, 40, 30, 10);
        AddBoxAt(part7, 200, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        var top7 = RefreshApi7();
        var bodies7 = (part7.BodyCollection() as ksBodyCollection)!;
        var modelObjects = new List<IBody7>();
        for (var index = 0; index < bodies7.GetCount(); index++)
        {
            if (bodies7.GetByIndex(index) is ksBody body
                && Transfer<IBody7>(body) is { } body7)
            {
                modelObjects.Add(body7);
            }
        }

        Record(id + ".transfer", "тела приводятся к IBody7",
            $"{modelObjects.Count} из {bodies7.GetCount()}", modelObjects.Count == bodies7.GetCount() ? "PASS" : "MEASURED");
        if (modelObjects.Count == bodies7.GetCount() && modelObjects.Count == 3)
        {
            var remover7 = TwinRemovers().Add();
            var attempt7 = TryRemove(remover7, new object[] { modelObjects[2], modelObjects[0] });
            _doc5.RebuildDocument();
            Record(id + ".array_ibody7", "три тела, одним вызовом удалить #2 и #0, массив IBody7",
                $"Update={attempt7.Updated}/{attempt7.Error ?? "ok"}; after={BodyRows()}; "
                + $"read={DeletingText(remover7.get_DeletingObjects())}",
                attempt7.Updated == true ? "PASS" : "FAIL", "остаётся ровно тело #1");
        }
        else
        {
            Record(id + ".array_ibody7", "массив IBody7 не составлен",
                "перенос тел в IBody7 не дал трёх элементов", "FAIL");
        }

        // One object without an array.
        NewDocument(true, false);
        var partOne = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partOne, 0, 0, 40, 30, 10);
        AddBoxAt(partOne, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var oneBodies = (partOne.BodyCollection() as ksBodyCollection)!;
        var oneBody = oneBodies.GetByIndex(1) as ksBody;
        var removerOne = TwinRemovers().Add();
        var attemptOne = oneBody is null
            ? new RemoverAttempt(removerOne, null, "тело не получено")
            : ModelBody(oneBody) is { } oneModel
                ? TryRemove(removerOne, oneModel)
                : new RemoverAttempt(removerOne, null, "тело не перенесено в IBody7");
        _doc5.RebuildDocument();
        Record(id + ".single_object", "одно тело передано одним объектом, без массива",
            $"Update={attemptOne.Updated}/{attemptOne.Error ?? "ok"}; after={BodyRows()}; "
            + $"read={DeletingText(removerOne.get_DeletingObjects())}",
            attemptOne.Updated == true ? "PASS" : "FAIL", "удалено одно тело");
    }

    private void RemoveBodyReadScenario()
    {
        const string id = "remove_body.read";
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part, 0, 0, 40, 30, 10);
        AddBoxAt(part, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var target = bodies.GetByIndex(1) as ksBody;
        var remover = TwinRemovers().Add();
        var attempt = TryRemoveModels(remover, target);
        Record(id + ".delete", "удаление второго тела для чтения результата",
            $"Update={attempt.Updated}/{attempt.Error ?? "ok"}; after={BodyRows()}", attempt.Updated == true ? "PASS" : "FAIL");

        var name = SafeString(() => remover.get_Name());
        Record(id + ".name", "имя операции удаления", name ?? "не прочитано", name is null ? "FAIL" : "MEASURED");

        var afterUpdate = DeletingText(remover.get_DeletingObjects());
        var top = _doc7?.TopPart as IPart7;
        var rebuilt = SafeBool(() => top?.RebuildModel(true) ?? false);
        var afterRebuildModel = DeletingText(remover.get_DeletingObjects());
        _doc5.RebuildDocument();
        var afterRebuildDocument = DeletingText(remover.get_DeletingObjects());
        Record(id + ".deleting_objects", "DeletingObjects после Update, RebuildModel и RebuildDocument",
            $"Update={afterUpdate}; RebuildModel={afterRebuildModel} ({rebuilt}); "
            + $"RebuildDocument={afterRebuildDocument}; tree={TreeHealth()}",
            "MEASURED", "тела уже нет в модели: что возвращает свойство");

        var path = Path.Combine(_work, "remove-body-two.m3d");
        var saved = _doc5.SaveAs(path);
        CloseCurrent();
        var reopened = Reopen(path);
        var reopenedText = "не открылась";
        var reopenedCount = -1;
        var reopenedRead = "?";
        if (reopened)
        {
            try
            {
                var collection = TwinRemovers();
                reopenedCount = collection.get_Count();
                var item = reopenedCount > 0 ? collection.get_BodySurfaceRemover(0) : null;
                reopenedRead = item is null ? "элемент не получен" : DeletingText(item.get_DeletingObjects());
                Record(id + ".reopen_item", "операция удаления читается после сохранения и открытия",
                    $"count={reopenedCount}; deleting={reopenedRead}; bodies={BodyRows()}; tree={TreeHealth()}",
                    reopenedCount == 1 ? "PASS" : "FAIL");
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
            {
                reopenedText = Describe(ex);
            }
        }

        Record(id + ".reopen", "сохранение и открытие детали с операцией удаления тела",
            $"save={saved}; reopened={reopened}; count={reopenedCount}; deleting={reopenedRead}; "
            + $"bodies={BodyRows()}; error={reopenedText}",
            saved && reopened ? "PASS" : "FAIL");
    }

    private void RemoveBodyEditScenario()
    {
        const string id = "remove_body.edit";
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part, 0, 0, 40, 30, 10);
        AddBoxAt(part, 100, 0, 40, 30, 10);
        AddBoxAt(part, 200, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var names = Enumerable.Range(0, bodies.GetCount()).Select(index => "b" + index).ToList();
        var remover = TwinRemovers().Add();
        var first = TryRemoveModels(remover, bodies.GetByIndex(1) as ksBody);
        _doc5.RebuildDocument();
        var afterFirst = BodyRows();
        var second = TryRemoveModels(remover,
            (part.BodyCollection() as ksBodyCollection)!.GetByIndex(0) as ksBody);
        _doc5.RebuildDocument();
        Record(id + ".replace", "готовая операция: набор заменён с тела #1 на тело #0",
            $"names={string.Join(",", names)}; first={first.Updated}/{first.Error ?? "ok"}; afterFirst={afterFirst}; "
            + $"second={second.Updated}/{second.Error ?? "ok"}; afterSecond={BodyRows()}; "
            + $"read={DeletingText(remover.get_DeletingObjects())}",
            second.Updated == true ? "PASS" : "FAIL", "чем задаётся замена набора");
    }

    private void RemoveBodyUndoScenario()
    {
        const string id = "remove_body.undo";
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part, 0, 0, 40, 30, 10);
        AddBoxAt(part, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        var before = BodyRows();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var remover = TwinRemovers().Add();
        var attempt = TryRemoveModels(remover, bodies.GetByIndex(1) as ksBody);
        _doc5.RebuildDocument();
        var afterDelete = BodyRows();
        var name = SafeString(() => remover.get_Name());
        var entity = name is null ? null : FindTreeEntityByName(name);
        var deleted = false;
        string? deleteError = null;
        if (entity is not null)
        {
            try
            {
                deleted = _doc5.DeleteObject(entity);
                part.Update();
                _doc5.RebuildDocument();
                System.Threading.Thread.Sleep(200);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                deleteError = Describe(ex);
            }
        }

        Record(id + ".delete_operation", "удаление самой операции возвращает тело",
            $"name={name ?? "?"}; Update={attempt.Updated}/{attempt.Error ?? "ok"}; before={before}; "
            + $"afterRemove={afterDelete}; tree_entity={(entity is null ? "нет" : "есть")}; "
            + $"DeleteObject={deleted}; error={deleteError}; afterDelete={BodyRows()}; tree={TreeHealth()}",
            deleted ? "PASS" : "FAIL", "тело возвращается с прежним объёмом");
    }

    private void RemoveBodyDependencyScenario()
    {
        const string id = "remove_body.dep";

        // Sub-case A: fillet and a cut hole on the removed body.
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part, 0, 0, 40, 30, 10);
        var edge = FindStraightEdge(10);
        string filletText = "ребро не найдено";
        if (edge is not null)
        {
            RefreshApi7();
            var fillet = (_doc7?.TopPart as IModelContainer)?.Fillets?.Add();
            var edgeModel = ToModelObject(edge.GetEntity());
            if (fillet is not null && edgeModel is not null)
            {
                fillet.BaseObjects = new object[] { edgeModel };
                fillet.Radius1 = 2;
                filletText = "Update=" + SafeBool(fillet.Update);
            }
        }

        var holeSketch = MakeSketch(part, editor => editor.ksCircle(20, 15, 5, 1));
        var cut = part.NewEntity(CutExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_cutExtrusion) → null");
        var cutDefinition = cut.GetDefinition() as ksCutExtrusionDefinition
            ?? throw new InvalidOperationException("ksCutExtrusionDefinition не получен");
        cutDefinition.SetSketch(holeSketch);
        cutDefinition.SetSideParam(true, 0, 10, 0, false);
        var cutCreated = cut.Create();
        part.Update();
        AddBoxAt(part, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        var before = BodyRows();
        var treeBefore = TreeHealth();
        var links = FeatureLinkRows();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var target = bodies.GetByIndex(0) as ksBody;
        var remover = TwinRemovers().Add();
        var attempt = TryRemoveModels(remover, target);
        _doc5.RebuildDocument();
        Record(id + ".fillet_hole", "на удаляемом теле скругление и вырез, рядом второе тело",
            $"fillet={filletText}; cut={cutCreated}; before={before}; treeBefore={treeBefore}; "
            + $"links={links}; Update={attempt.Updated}/{attempt.Error ?? "ok"}; "
            + $"after={BodyRows()}; treeAfter={TreeHealth()}",
            attempt.Updated == true ? "MEASURED" : "FAIL",
            "что становится с зависимыми признаками и их ошибками");

        // Sub-case B: a sketch on the removed body's face carries another body's feature.
        NewDocument(true, false);
        var partB = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partB, 0, 0, 40, 30, 10);
        var bodiesB = (partB.BodyCollection() as ksBodyCollection)!;
        var firstBody = bodiesB.GetByIndex(0) as ksBody;
        var faces = firstBody?.FaceCollection() as ksFaceCollection;
        ksFaceDefinition? planarFace = null;
        if (faces is not null)
        {
            for (var index = 0; index < faces.GetCount(); index++)
            {
                if (faces.GetByIndex(index) is ksFaceDefinition face && SafeBool(face.IsPlanar))
                {
                    planarFace = face;
                    break;
                }
            }
        }

        string sketchText;
        string featureText = "не создан";
        if (planarFace is not null)
        {
            var faceEntity = planarFace.GetEntity() as ksEntity;
            var sketch = partB.NewEntity(SketchType) as ksEntity;
            var definition = sketch?.GetDefinition() as ksSketchDefinition;
            var planeSet = definition is not null && faceEntity is not null && SafeBool(() => definition.SetPlane(faceEntity!));
            if (sketch is not null && definition is not null && planeSet)
            {
                sketch.Create();
                if (definition.BeginEdit() is ksDocument2D editor)
                {
                    Rectangle(editor, 500, 500, 540, 530);
                    definition.EndEdit();
                }

                partB.Update();
                var extrusion = partB.NewEntity(BossExtrusionType) as ksEntity;
                var extrusionDefinition = extrusion?.GetDefinition() as ksBossExtrusionDefinition;
                if (extrusion is not null && extrusionDefinition is not null)
                {
                    extrusionDefinition.SetSketch(sketch);
                    extrusionDefinition.SetSideParam(true, 0, 10, 0, false);
                    featureText = "Create=" + extrusion.Create();
                    partB.Update();
                }

                sketchText = "SetPlane=" + planeSet;
            }
            else
            {
                sketchText = $"SetPlane не выполнен: planeSet={planeSet}, face={(faceEntity is null ? "null" : "ksEntity")}";
            }
        }
        else
        {
            sketchText = "плоская грань не найдена";
        }

        _doc5!.RebuildDocument();
        var beforeB = BodyRows();
        var treeBeforeB = TreeHealth();
        RefreshApi7();
        var targetsB = (partB.BodyCollection() as ksBodyCollection)!;
        var targetB = targetsB.GetByIndex(0) as ksBody;
        var removerB = TwinRemovers().Add();
        var attemptB = TryRemoveModels(removerB, targetB);
        _doc5.RebuildDocument();
        Record(id + ".sketch_on_face", "эскиз на грани удаляемого тела несёт признак другого тела",
            $"sketch={sketchText}; boss={featureText}; before={beforeB}; treeBefore={treeBeforeB}; "
            + $"Update={attemptB.Updated}/{attemptB.Error ?? "ok"}; after={BodyRows()}; treeAfter={TreeHealth()}",
            attemptB.Updated == true ? "MEASURED" : "FAIL");

        // Sub-case C: the removed body is the result of a boolean operation.
        NewDocument(true, false);
        var partC = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partC, 0, 0, 40, 30, 10);
        AddBoxAt(partC, 20, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        var beforeC = BodyRows();
        var treeBeforeC = TreeHealth();
        RefreshApi7();
        var targetsC = (partC.BodyCollection() as ksBodyCollection)!;
        var removerC = TwinRemovers().Add();
        var attemptC = TryRemoveModels(removerC, targetsC.GetByIndex(0) as ksBody);
        _doc5.RebuildDocument();
        Record(id + ".boolean_result", "удаляемое тело — результат булевой операции (объединения)",
            $"before={beforeC}; treeBefore={treeBeforeC}; Update={attemptC.Updated}/{attemptC.Error ?? "ok"}; "
            + $"after={BodyRows()}; treeAfter={TreeHealth()}",
            attemptC.Updated == true ? "MEASURED" : "FAIL");

        // Sub-case D: the body is produced by an operation that participates in an array.
        NewDocument(true, false);
        var partD = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partD, 0, 0, 40, 30, 10);
        var otherSketch = MakeSketch(partD, editor => Rectangle(editor, 100, 0, 140, 30));
        var otherFeature = partD.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var otherDefinition = otherFeature.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        otherDefinition.SetSketch(otherSketch);
        otherDefinition.SetSideParam(true, 0, 10, 0, false);
        otherFeature.Create();
        partD.Update();
        var patternSketch = MakeSketch(partD, editor =>
        {
            editor.ksPoint(100, 100, 0);
            editor.ksPoint(150, 100, 0);
        });
        _doc5!.RebuildDocument();
        RefreshApi7();
        var containerD = _doc7?.TopPart as IModelContainer;
        var patternsD = containerD?.FeaturePatterns;
        var rawPattern = patternsD?.Add(ksObj3dTypeEnum.o3d_PointDrivenPattern);
        var patternD = rawPattern as IPointDrivenPattern;
        var sourceD = ToModelObject(otherFeature);
        var sketchModel = Transfer<ISketch>(patternSketch);
        string patternText = "не создан";
        if (patternD is not null && rawPattern is not null && sourceD is not null && sketchModel is not null)
        {
            var initial = SafeBool(() => rawPattern.AddInitialObjects(sourceD));
            patternD.DrivenObjects = new object[] { sketchModel };
            patternD.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
            patternD.SaveInitialOrientation = true;
            var updated = SafeBool(patternD.Update);
            _doc5.RebuildDocument();
            patternText = $"initial={initial}; Update={updated}; counts={patternD.GetExemplarsCounts(out var c1, out var c2)} {c1}x{c2}";
        }

        var beforeD = BodyRows();
        var treeBeforeD = TreeHealth();
        RefreshApi7();
        var targetsD = (partD.BodyCollection() as ksBodyCollection)!;
        var patternTarget = targetsD.GetCount() > 1 ? targetsD.GetByIndex(1) as ksBody : null;
        var removerD = TwinRemovers().Add();
        var attemptD = patternTarget is null
            ? new RemoverAttempt(removerD, null, "целевое тело не найдено")
            : TryRemoveModels(removerD, patternTarget);
        _doc5.RebuildDocument();
        Record(id + ".pattern_body", "тело получено признаком, входящим в массив",
            $"pattern={patternText}; before={beforeD}; treeBefore={treeBeforeD}; "
            + $"Update={attemptD.Updated}/{attemptD.Error ?? "ok"}; after={BodyRows()}; treeAfter={TreeHealth()}",
            attemptD.Updated == true ? "MEASURED" : "FAIL");
    }

    private void RemoveBodyBoundaryScenario()
    {
        const string id = "remove_body.bound";

        // The only body of the part.
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(part, 0, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var remover = TwinRemovers().Add();
        var attempt = TryRemoveModels(remover, bodies.GetByIndex(0) as ksBody);
        _doc5.RebuildDocument();
        Record(id + ".single_body", "единственное тело детали",
            $"Update={attempt.Updated}/{attempt.Error ?? "ok"}; after={BodyRows()}; tree={TreeHealth()}",
            "MEASURED", "годный ли результат и что остаётся");

        // Empty set.
        NewDocument(true, false);
        var partEmpty = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partEmpty, 0, 0, 40, 30, 10);
        AddBoxAt(partEmpty, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var removerEmpty = TwinRemovers().Add();
        var attemptEmpty = TryRemove(removerEmpty, Array.Empty<object>());
        _doc5.RebuildDocument();
        Record(id + ".empty", "пустой набор удаляемых тел",
            $"Update={attemptEmpty.Updated}/{attemptEmpty.Error ?? "ok"}; after={BodyRows()}; tree={TreeHealth()}",
            "MEASURED");

        // Duplicate of one body.
        NewDocument(true, false);
        var partDup = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partDup, 0, 0, 40, 30, 10);
        AddBoxAt(partDup, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var dupBodies = (partDup.BodyCollection() as ksBodyCollection)!;
        var dupBody = dupBodies.GetByIndex(1) as ksBody;
        var dupModel = ModelBody(dupBody);
        var removerDup = TwinRemovers().Add();
        var attemptDup = dupModel is null
            ? new RemoverAttempt(removerDup, null, "тело не перенесено в IBody7")
            : TryRemove(removerDup, new object[] { dupModel, dupModel });
        _doc5.RebuildDocument();
        Record(id + ".duplicate", "одно и то же тело передано дважды",
            $"Update={attemptDup.Updated}/{attemptDup.Error ?? "ok"}; after={BodyRows()}; "
            + $"read={DeletingText(removerDup.get_DeletingObjects())}", "MEASURED");

        // Already deleted body.
        var first = dupModel is null
            ? new RemoverAttempt(removerDup, null, "тело не перенесено в IBody7")
            : TryRemove(removerDup, new object[] { dupModel });
        _doc5.RebuildDocument();
        var again = dupModel is null
            ? new RemoverAttempt(removerDup, null, "тело не перенесено в IBody7")
            : TryRemove(removerDup, new object[] { dupModel });
        _doc5.RebuildDocument();
        Record(id + ".already_deleted", "повтор того же уже удалённого тела",
            $"first={first.Updated}/{first.Error ?? "ok"}; again={again.Updated}/{again.Error ?? "ok"}; "
            + $"after={BodyRows()}", "MEASURED");

        // Body of another document (the reference was taken before the document was closed).
        NewDocument(true, false);
        var partForeign = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partForeign, 0, 0, 40, 30, 10);
        var foreignBody = (partForeign.BodyCollection() as ksBodyCollection)!.GetByIndex(0) as ksBody;
        NewDocument(true, false);
        var partCurrent = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        AddBoxAt(partCurrent, 0, 0, 40, 30, 10);
        AddBoxAt(partCurrent, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        RefreshApi7();
        var removerForeign = TwinRemovers().Add();
        var foreignModel = ModelBody(foreignBody);
        var attemptForeign = foreignModel is null
            ? new RemoverAttempt(removerForeign, null, "тело чужого документа не перенесено в IBody7")
            : TryRemove(removerForeign, new object[] { foreignModel });
        _doc5.RebuildDocument();
        Record(id + ".foreign_body", "тело чужого (закрытого) документа",
            $"Update={attemptForeign.Updated}/{attemptForeign.Error ?? "ok"}; after={BodyRows()}; "
            + $"tree={TreeHealth()}", "MEASURED");
    }

    private void RemoveBodySupportEditScenario()
    {
        const string id = "remove_body.support_edit";
        NewDocument(true, false);
        var part = _doc5?.GetPart(-1) as ksPart ?? throw new InvalidOperationException("GetPart → null");
        var sketchA = MakeSketch(part, editor => Rectangle(editor, 0, 0, 40, 30));
        var featureA = part.NewEntity(BossExtrusionType) as ksEntity
            ?? throw new InvalidOperationException("NewEntity(o3d_bossExtrusion) → null");
        var definitionA = featureA.GetDefinition() as ksBossExtrusionDefinition
            ?? throw new InvalidOperationException("ksBossExtrusionDefinition не получен");
        definitionA.SetSketch(sketchA);
        definitionA.SetSideParam(true, 0, 10, 0, false);
        featureA.Create();
        part.Update();
        AddBoxAt(part, 100, 0, 40, 30, 10);
        _doc5!.RebuildDocument();
        var before = BodyRows();
        RefreshApi7();
        var bodies = (part.BodyCollection() as ksBodyCollection)!;
        var target = bodies.GetByIndex(0) as ksBody;
        var remover = TwinRemovers().Add();
        var attempt = TryRemoveModels(remover, target);
        _doc5.RebuildDocument();
        var afterDelete = BodyRows();

        var deleted = DeleteSketchDrawingObjects(sketchA);
        var sketchDefinition = sketchA.GetDefinition() as ksSketchDefinition;
        var editText = "правка не выполнена";
        if (sketchDefinition?.BeginEdit() is ksDocument2D editor)
        {
            Rectangle(editor, 0, 0, 60, 30);
            editText = "EndEdit=" + sketchDefinition.EndEdit();
        }

        part.Update();
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        Record(id + ".edit", "изменён эскиз удалённого тела и перестроено",
            $"Update={attempt.Updated}/{attempt.Error ?? "ok"}; before={before}; afterDelete={afterDelete}; "
            + $"sketchDeleted={deleted}; edit={editText}; afterEdit={BodyRows()}; tree={TreeHealth()}",
            attempt.Updated == true ? "MEASURED" : "FAIL",
            "удалённым остаётся то же тело, а не соседнее");
    }
}
