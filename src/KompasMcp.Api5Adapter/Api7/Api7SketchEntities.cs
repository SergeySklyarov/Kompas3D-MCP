using System.Runtime.InteropServices;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Com;

namespace KompasMcp.Api5Adapter.Api7;

/// <summary>A sketch entity as an OBJECT with an ADDRESS. An empty field means "not read", not zero;
/// the reason is named in <see cref="Notes"/>.</summary>
/// <remarks>INVARIANT: <see cref="Address"/> is neither "the N-th drawn by the server" nor a
/// coordinate — it is the string that <c>IKompasDocument1.GetObjectId</c> issues and
/// <c>IKompasDocument1.FindObjectById</c> accepts back. That is why the address is usable as an edit
/// input and a saved coordinate is not (acceptance requirement <c>dep.sketch.entities</c>).</remarks>
internal sealed record SketchEntityRow(
    int Index,
    string? Address,
    string? Kind,
    string? Name,
    int? TypeCode,
    IReadOnlyList<string> Notes,
    int? PointsCount = null,
    bool? Closed = null,
    string? EntityKind = null,
    double? LengthMm = null,
    /// <summary>Radius of an arc or a circle, mm. <c>null</c> for other kinds and when the member did not
    /// answer — "not read", never zero. It is the quantity a diametral or a radial driving dimension
    /// moves, so a client must be able to read it back instead of trusting the answer of the write.</summary>
    double? RadiusMm = null,
    /// <summary>Inclination of a line segment to the X axis of the sketch, degrees
    /// (<c>ILineSegment::Angle</c>). MEASURED: 0 for a segment along X and 30 for one at 30°, so the
    /// angle BETWEEN two segments is the difference of their readings — the quantity an angular driving
    /// dimension moves. <c>null</c> for other kinds and when unread.</summary>
    double? AngleDeg = null,
    /// <summary>Coordinates of a POINT entity, mm (<c>IPoint.X/Y</c>).</summary>
    double? XMm = null,
    double? YMm = null,
    /// <summary>End points of a segment or an arc, mm.</summary>
    double? X1Mm = null,
    double? Y1Mm = null,
    double? X2Mm = null,
    double? Y2Mm = null,
    /// <summary>Centre of a circle or an arc, mm.</summary>
    double? CenterXMm = null,
    double? CenterYMm = null,
    /// <summary>The point in the middle of an arc, mm (<c>IArc.X3/Y3</c>).</summary>
    double? MidXMm = null,
    double? MidYMm = null,
    /// <summary>Vertices of a polyline or through points of a spline, mm (<see cref="PointsKind"/> names
    /// which). <c>null</c> when not asked for or not read; <see cref="PointsComplete"/> tells the two
    /// apart.</summary>
    IReadOnlyList<IReadOnlyList<double>>? PointsMm = null,
    /// <summary>What <see cref="PointsMm"/> holds: <c>vertices</c> | <c>through_points</c> |
    /// <c>control_points</c>.</summary>
    string? PointsKind = null,
    /// <summary>First point of an OPEN curve, mm; <c>null</c> for a closed curve and other kinds.</summary>
    IReadOnlyList<double>? StartMm = null,
    /// <summary>Last point of an OPEN curve, mm; the same rules as <see cref="StartMm"/>.</summary>
    IReadOnlyList<double>? EndMm = null,
    /// <summary><c>true</c> when <see cref="PointsMm"/> holds all points; <c>false</c> when absent;
    /// <c>null</c> when the field does not apply to the kind.</summary>
    bool? PointsComplete = null);

/// <summary>Result of enumerating sketch entities: rows, route and per-collection counts.</summary>
internal sealed record SketchEntitiesRead(
    IReadOnlyList<SketchEntityRow> Rows,
    IReadOnlyDictionary<string, int?> CollectionCounts,
    string Route,
    IReadOnlyList<string> Notes);

/// <summary>Sketch entities as OBJECTS with a stable address (<c>dep.sketch.entities</c>).</summary>
/// <remarks>DOC: the route is from the official v24 help, not a guess
/// (<c>DEPENDENCIES_PRODUCT_ROUTES_STEP0_REPORT_20260921.md</c> §6.4): <c>ISketch.BeginEdit</c> →
/// <c>IKompasDocument2D</c> → <c>IViewsAndLayersManager.Views</c> → <c>IView</c> →
/// <c>IDrawingContainer.GetObjects</c>; the address is <c>IKompasDocument1.GetObjectId</c>; the exit
/// is <c>ISketch.EndEdit</c>. MEASURED (InteropScan): the help and the shipped interop diverge on
/// four points; a name is resolved by ENUMERATING the collection and comparing <c>Name</c> (<c>ByName</c> absent).
/// History: docs/decisions/adapter-api7.md#sketch-entities</remarks>
internal static class Api7SketchEntities
{
    /// <summary>Enumeration route. The string goes to the client response and to the acceptance
    /// evidence, so it is one for both: a divergence would make the records incomparable.</summary>
    public const string Route =
        "ISketch.BeginEditEx(true) → IKompasDocument2D.ViewsAndLayersManager.Views → " +
        "IView(QI IDrawingContainer).GetObjects(ksAllObj) → IKompasDocument1.GetObjectId → " +
        "ISketch.EndEdit()";

    /// <summary>The document the object belongs to: walking up <c>Parent</c> to <c>IKompasDocument</c>.</summary>
    /// <remarks>Why not <c>IApplication.ActiveDocument</c>: "the active document" is window state, not
    /// a property of the object. A sketch in an inactive document would be read with a FOREIGN
    /// document's address — a silently wrong answer, not a refusal. The <c>Parent</c> walk starts from
    /// the object itself and so does not depend on window activity.</remarks>
    private static IKompasDocument? DocumentOf(IKompasAPIObject? start)
    {
        var node = start;
        for (var depth = 0; depth < 32 && node is not null; depth++)
        {
            if (node is IKompasDocument document)
            {
                return document;
            }

            node = SafeParent(node);
        }

        return null;
    }

    private static IKompasAPIObject? SafeParent(IKompasAPIObject node)
    {
        try
        {
            return node.Parent;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Enumerate the sketch entities with addresses. Returns either the rows or a NAMED reason
    /// why enumeration did not happen: an empty list and "not read" are different states.</summary>
    /// <param name="includePoints">Ask for the full vertex list of a polyline/spline; <c>false</c> reads
    /// only the free ends of an open curve, which is what finding a gap needs.</param>
    public static (SketchEntitiesRead? Read, string? Failure) Read(
        Api7Bridge bridge, object sketch5, int limit, bool includePoints = false)
    {
        if (bridge.TransferTo7(sketch5) is not ISketch sketch)
        {
            return (null, "эскиз не переносится в API7 как ISketch");
        }

        // The DOCUMENT issues the address, so it is needed before entering edit mode.
        var document = DocumentOf(sketch as IKompasAPIObject);
        if (document is null)
        {
            return (null, "документ эскиза не найден подъёмом по IKompasAPIObject.Parent");
        }

        if (document is not IKompasDocument1 withIds)
        {
            return (null,
                "документ не отвечает QI(IKompasDocument1): GetObjectId объявлен именно на нём " +
                "(IID {58890FE8-E671-4561-994A-600DD29032E4}), у IKompasDocument его нет");
        }

        FragmentDocument? fragment;
        try
        {
            // BeginEditEx(true) is READ-ONLY. BeginEdit() would open the sketch for writing, giving a
            // read the right to change the model: these are different members, not overloads with a
            // default.
            fragment = sketch.BeginEditEx(true);
        }
        catch (COMException ex)
        {
            return (null, $"ISketch.BeginEditEx(true) отказал: HRESULT 0x{ex.HResult:X8}");
        }

        if (fragment is null)
        {
            return (null, "ISketch.BeginEditEx(true) → null: вход в эскиз не состоялся");
        }

        try
        {
            var fragmentDoc = fragment as IFragmentDocument;
            if (fragmentDoc is null)
            {
                return (null,
                    "BeginEditEx вернул объект, не отвечающий QI(IFragmentDocument): " +
                    "co-class FragmentDocument несёт ноль членов, члены живут на IFragmentDocument");
            }

            var views = Api7Views.Of(fragmentDoc);
            if (views is null)
            {
                return (null, "IKompasDocument2D.ViewsAndLayersManager.Views → null");
            }

            var counts = new Dictionary<string, int?>(StringComparer.Ordinal);
            var rows = new List<SketchEntityRow>();
            var notes = new List<string>();

            // THE FRAGMENT DOCUMENT ISSUES THE ADDRESS, NOT THE PART DOCUMENT. DOC: the help declares
            // parent as «родительский документ объекта (nullptr — текущий документ)», and under
            // BeginEditEx the current document is the sketch fragment, where the entity lives.
            // History: docs/decisions/adapter-api7.md#sketch-address
            var fragmentAsDocument = fragment as IKompasDocument1;
            notes.Add(fragmentAsDocument is not null
                ? "Адрес выдаёт документ фрагмента эскиза: он отвечает QI(IKompasDocument1), и " +
                  "сущность принадлежит именно ему."
                : "Документ фрагмента НЕ отвечает QI(IKompasDocument1): адрес взять негде, " +
                  "перечисление пойдёт без адресов.");

            var viewCount = SafeI(() => views.Count) ?? 0;
            notes.Add($"видов во фрагменте: {viewCount}");

            for (var v = 0; v < viewCount && rows.Count < limit; v++)
            {
                IView? view;
                try
                {
                    view = views.get_View(v);
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    notes.Add($"вид {v}: не получен ({ex.GetType().Name})");
                    continue;
                }

                if (view is null)
                {
                    notes.Add($"вид {v}: null");
                    continue;
                }

                // Per-type counts are read from the VIEW itself, because it is the container of
                // graphic objects; IView does not itself carry Objects — a QI is needed.
                var container = view as IDrawingContainer;
                if (container is null)
                {
                    notes.Add($"вид {v}: не отвечает QI(IDrawingContainer)");
                    continue;
                }

                counts[$"view{v}.object_count"] = SafeI(() => view.ObjectCount);
                counts[$"view{v}.line_segments"] = SafeI(() => container.LineSegments?.Count);
                counts[$"view{v}.circles"] = SafeI(() => container.Circles?.Count);
                counts[$"view{v}.arcs"] = SafeI(() => container.Arcs?.Count);
                counts[$"view{v}.poly_lines"] = SafeI(() => container.PolyLines2D?.Count);
                counts[$"view{v}.nurbses"] = SafeI(() => container.Nurbses?.Count);
                counts[$"view{v}.beziers"] = SafeI(() => container.Beziers?.Count);
                counts[$"view{v}.rectangles"] = SafeI(() => container.Rectangles?.Count);
                counts[$"view{v}.points"] = SafeI(() => container.Points?.Count);

                // DOC: ksAllObj = 0 means "all types" in the official DrawingObjectTypeEnum
                // (Interop.Kompas6Constants). It is passed AS AN ARRAY: in the interop the parameter
                // is declared Object (SAFEARRAY), not a single number.
                var objects = ReadObjects(container, notes, v);
                foreach (var item in objects)
                {
                    if (rows.Count >= limit)
                    {
                        notes.Add($"предел перечисления {limit} достигнут — список усечён");
                        break;
                    }

                    rows.Add(Describe(item, withIds, fragmentAsDocument, rows.Count, notes, includePoints));
                }
            }

            return (new SketchEntitiesRead(rows, counts, Route, notes), null);
        }
        finally
        {
            // Leaving edit mode is mandatory on the failure path too: a fragment left open for
            // reading would keep the sketch in edit mode, and the next call would find the model busy.
            try
            {
                sketch.EndEdit();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // A failed exit is no reason to return a false success, nor to lose what was read:
                // the reason stays in the call journal.
            }
        }
    }

    /// <summary>Points of a sketch in MODEL coordinates, read through the documented entity route and
    /// <c>ISketch.GetPoint3D</c>.</summary>
    /// <remarks>DOC: <c>isketch_getpoint3d.html</c> («получить пространственную точку по точке на плоскости XY»),
    /// <c>ksapi_idrawingcontainer_getobjects.html</c>. LIMIT: only entities typed <c>IPoint</c> are returned;
    /// other sketch entities are not point sources.
    /// History: docs/decisions/part-ops.md#points-implemented</remarks>
    public static (IReadOnlyList<IReadOnlyList<double>>? Points, string? Failure) ReadPoints3D(
        ISketch sketch, int limit)
    {
        FragmentDocument? fragment;
        try
        {
            fragment = sketch.BeginEditEx(true);
        }
        catch (COMException ex)
        {
            return (null, $"ISketch.BeginEditEx(true) отказал: HRESULT 0x{ex.HResult:X8}");
        }

        if (fragment is null)
        {
            return (null, "ISketch.BeginEditEx(true) → null: вход в эскиз не состоялся");
        }

        try
        {
            var fragmentDoc = fragment as IFragmentDocument;
            if (fragmentDoc is null)
            {
                return (null,
                    "BeginEditEx вернул объект, не отвечающий QI(IFragmentDocument)");
            }

            var notes = new List<string>();
            var (objects, failure) = ObjectsInSession(fragmentDoc, notes);
            if (failure is not null)
            {
                return (null, failure);
            }

            var points = new List<IReadOnlyList<double>>();
            var entityIndex = 0;
            foreach (var item in objects)
            {
                if (item.Drawing is not IPoint point)
                {
                    continue;
                }

                if (points.Count >= limit)
                {
                    return (points, $"предел числа точек {limit} достигнут — список усечён");
                }

                double x;
                double y;
                try
                {
                    x = point.X;
                    y = point.Y;
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    return (points, $"координаты точки {entityIndex} не прочитаны: {ex.GetType().Name}");
                }

                try
                {
                    if (!sketch.GetPoint3D(x, y, out var modelX, out var modelY, out var modelZ))
                    {
                        return (points, $"ISketch.GetPoint3D отказал для точки {entityIndex}");
                    }

                    points.Add(new[] { modelX, modelY, modelZ });
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    return (points, $"ISketch.GetPoint3D бросил для точки {entityIndex}: {ex.GetType().Name}");
                }

                entityIndex++;
            }

            return points.Count > 0
                ? (points, null)
                : (points, "в эскизе не найдено сущностей-точек");
        }
        finally
        {
            try
            {
                sketch.EndEdit();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // A failed exit is no reason to lose what was read; the caller sees the points.
            }
        }
    }

    /// <summary>One drawing object of a sketch, with the address and the read-back kind of its type.</summary>
    internal sealed record SketchDrawingObject(int Index, string? Address, string? Kind, IDrawingObject Drawing);

    /// <summary>The drawing objects of a sketch, enumerated INSIDE a session the caller already owns.</summary>
    /// <remarks>INVARIANT: an object and its address are alive only between <c>BeginEdit</c> and
    /// <c>EndEdit</c>, so the session is the caller's — this method never opens one, and a nested
    /// <c>BeginEdit</c> answers <c>null</c> (MEASURED). The route is the one <see cref="Read"/> uses.
    /// DOC: <c>ikompasdocument2d_viewsandlayersmanager.html</c> (the views manager),
    /// <c>ksapi_idrawingcontainer_getobjects.html</c> (the object array),
    /// <c>ksapi_ikompasdocument_getobjectid.html</c> (the address).
    /// History: docs/decisions/adapter-api7.md#sketch-entities</remarks>
    public static (IReadOnlyList<SketchDrawingObject> Objects, string? Failure) ObjectsInSession(
        IFragmentDocument fragment, List<string> notes)
    {
        var rows = new List<SketchDrawingObject>();

        IViews? views;
        try
        {
            views = Api7Views.Of(fragment);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (rows, "IKompasDocument2D.ViewsAndLayersManager.Views: " + ex.GetType().Name);
        }

        if (views is null)
        {
            return (rows, "IKompasDocument2D.ViewsAndLayersManager.Views → null");
        }

        // The fragment document issues the address: under BeginEdit the current document IS the sketch
        // fragment, and the entity belongs to it.
        var addressDocument = fragment as IKompasDocument1;
        if (addressDocument is null)
        {
            notes.Add("документ фрагмента не отвечает QI(IKompasDocument1): адреса не выдаются");
        }

        var viewCount = SafeI(() => views.Count) ?? 0;
        for (var v = 0; v < viewCount; v++)
        {
            IView? view;
            try
            {
                view = views.get_View(v);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                notes.Add($"вид {v}: не получен ({ex.GetType().Name})");
                continue;
            }

            if (view is not IDrawingContainer container)
            {
                notes.Add($"вид {v}: не отвечает QI(IDrawingContainer)");
                continue;
            }

            foreach (var item in ReadObjects(container, notes, v))
            {
                if (item is not IDrawingObject drawing)
                {
                    notes.Add($"элемент {rows.Count}: не отвечает IDrawingObject");
                    continue;
                }

                rows.Add(new SketchDrawingObject(
                    rows.Count, AddressOf(drawing, addressDocument, notes, rows.Count), KindOf(drawing), drawing));
            }
        }

        return (rows, null);
    }

    private static string? AddressOf(
        IDrawingObject drawing, IKompasDocument1? document, List<string> notes, int index)
    {
        if (document is null || drawing is not IKompasAPIObject apiObject)
        {
            return null;
        }

        try
        {
            // DOC (ksapi_ikompasdocument_getobjectid.html): GetObjectId(object, parent), «parent —
            // родительский документ объекта (nullptr — текущий документ)». Under BeginEdit the current
            // document is the sketch fragment, where the entity lives; a fragment receiver yields a
            // non-empty address, a part receiver yields "" WITHOUT an exception.
            return document.GetObjectId(apiObject, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"объект {index}: адрес не выдан ({ex.GetType().Name})");
            return null;
        }
    }

    private static string? KindOf(IDrawingObject drawing)
    {
        try
        {
            return drawing.DrawingObjectType.ToString();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static IReadOnlyList<object> ReadObjects(
        IDrawingContainer container, List<string> notes, int viewIndex)
    {
        try
        {
            var raw = container.get_Objects(new int[] { (int)DrawingObjectTypeEnum.ksAllObj });
            if (raw is Array array)
            {
                return array.Cast<object>().Where(o => o is not null).ToList();
            }

            if (raw is null)
            {
                notes.Add($"вид {viewIndex}: IDrawingContainer.GetObjects(ksAllObj) → null");
                return Array.Empty<object>();
            }

            notes.Add($"вид {viewIndex}: GetObjects вернул {raw.GetType().Name}, а не массив");
            return Array.Empty<object>();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"вид {viewIndex}: GetObjects бросил {ex.GetType().Name}");
            return Array.Empty<object>();
        }
    }

    private static SketchEntityRow Describe(
        object item, IKompasDocument1 document, IKompasDocument1? fragmentDocument, int index,
        List<string> notes, bool includePoints)
    {
        var local = new List<string>();
        string? address = null;
        string? name = null;
        int? typeCode = null;
        string? kind = null;
        int? pointsCount = null;
        bool? closed = null;
        string? entityKind = null;
        double? lengthMm = null;
        double? radiusMm = null;
        double? angleDeg = null;
        double? xMm = null;
        double? yMm = null;
        double? x1Mm = null;
        double? y1Mm = null;
        double? x2Mm = null;
        double? y2Mm = null;
        double? centerXMm = null;
        double? centerYMm = null;
        double? midXMm = null;
        double? midYMm = null;
        IReadOnlyList<IReadOnlyList<double>>? pointsMm = null;
        string? pointsKind = null;
        IReadOnlyList<double>? startMm = null;
        IReadOnlyList<double>? endMm = null;
        bool? pointsComplete = null;

        if (item is IKompasAPIObject apiObject)
        {
            try
            {
                // THE ADDRESS RECEIVER IS THE FRAGMENT DOCUMENT, NOT THE PART DOCUMENT — MEASURED.
                // DOC (ksapi_ikompasdocument_getobjectid.html): GetObjectId(object, parent), «parent —
                // родительский документ объекта (nullptr - текущий документ)». Under BeginEditEx(true)
                // the current document is the sketch fragment, and the entity belongs to it. A fragment
                // receiver yields a non-empty address, a part receiver yields "" (a SILENT refusal, no
                // exception). The second parameter is `null`, the ONLY expressible form: in the shipped
                // interop `IKompasDocument1` is NOT an `IKompasAPIObject`, so "the current document" is
                // expressed by the absence of a parent while the receiver document is named explicitly.
                // History: docs/decisions/adapter-api7.md#sketch-address
                var addressDocument = fragmentDocument ?? document;
                address = addressDocument.GetObjectId(apiObject, null);
                if (fragmentDocument is null)
                {
                    local.Add(
                        "адрес запрошен у документа ДЕТАЛИ: документ фрагмента не отвечает " +
                        "QI(IKompasDocument1), и адрес, скорее всего, будет пуст");
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                local.Add($"адрес не выдан: {ex.GetType().Name}");
            }

            // The model-object type is read from IKompasAPIObject — the only enumeration member EVERY
            // API7 object carries (IKompasAPIObject has just four: Application, Parent, Reference,
            // Type).
            typeCode = ReadInt(() => (int)apiObject.Type, local, "тип объекта модели");
            kind = ReadString(() => apiObject.Type.ToString(), local, "вид объекта модели");
        }
        else
        {
            local.Add("объект не отвечает IKompasAPIObject — адрес и тип недостижимы");
        }

        if (item is IDrawingObject drawing)
        {
            // The primitive kind comes from IDrawingObject.DrawingObjectType — the "segment / circle /
            // arc / polyline" of the acceptance type list. The type number is published AS A NUMBER
            // and is not replaced by a name if the value falls outside the declared enumeration.
            var drawingKind = ReadString(
                () => drawing.DrawingObjectType.ToString(), local, "вид графического объекта");
            var drawingCode = ReadInt(
                () => (int)drawing.DrawingObjectType, local, "номер типа графического объекта");
            if (drawingKind is not null)
            {
                kind = drawingKind;
            }

            if (drawingCode is not null)
            {
                typeCode = drawingCode;
            }
        }

        // MEASURED: a graphic object has NO NAME in the API — IDrawingObject's members are
        // Application, Delete, DrawingObjectParamType, DrawingObjectType, LayerNumber, Parent,
        // Reference, Temp, Type, Update, Valid, with no name member. An empty name here therefore
        // means "not published by the route", not "an object without a name": identity is carried by
        // the address.
        if (item is IModelObject model)
        {
            name = ReadString(() => model.Name, local, "имя объекта модели");
        }

        // A polyline, a spline and a NURBS publish VERTEX COUNT and CLOSURE on their own 2D interface
        // (DOC: <c>ipolyline2d_props.html</c>, <c>inurbs</c>); an unread member leaves the field NULL
        // with the reason in Notes — "not read", never zero. `spline` is the INPUT name of the curve
        // built with <c>ksBezier</c>; the read-back kind stays the measured <c>DrawingObjectType</c>
        // name, and the normalised name is published next to it. A segment's length, angle and end
        // points are read for the same reason: a client verifies the geometry a dimension or a
        // constraint claims to have moved instead of trusting the answer of the write.
        // History: docs/decisions/adapter-sketch.md#sketch-entity-kind
        if (item is ILineSegment lineSegment)
        {
            try
            {
                lengthMm = lineSegment.Length;
                angleDeg = lineSegment.Angle;
                x1Mm = lineSegment.X1;
                y1Mm = lineSegment.Y1;
                x2Mm = lineSegment.X2;
                y2Mm = lineSegment.Y2;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                local.Add("длина, угол или концы отрезка не прочитаны: " + ex.GetType().Name);
            }
        }

        // The radius of an arc or a circle: the same argument as the segment's length, for the two
        // kinds of driving dimension whose value IS a radius or a diameter. The centre and the arc's own
        // points are read for the same reason: a client verifies a constraint's relation on them.
        if (item is IArc arc)
        {
            radiusMm = ReadDouble(() => arc.Radius, local, "радиус дуги");
            centerXMm = ReadDouble(() => arc.Xc, local, "координата X центра дуги");
            centerYMm = ReadDouble(() => arc.Yc, local, "координата Y центра дуги");
            x1Mm = ReadDouble(() => arc.X1, local, "координата X1 дуги");
            y1Mm = ReadDouble(() => arc.Y1, local, "координата Y1 дуги");
            x2Mm = ReadDouble(() => arc.X2, local, "координата X2 дуги");
            y2Mm = ReadDouble(() => arc.Y2, local, "координата Y2 дуги");
            midXMm = ReadDouble(() => arc.X3, local, "координата X3 дуги");
            midYMm = ReadDouble(() => arc.Y3, local, "координата Y3 дуги");
        }
        else if (item is ICircle circle)
        {
            radiusMm = ReadDouble(() => circle.Radius, local, "радиус окружности");
            centerXMm = ReadDouble(() => circle.Xc, local, "координата X центра окружности");
            centerYMm = ReadDouble(() => circle.Yc, local, "координата Y центра окружности");
        }
        else if (item is IPoint point)
        {
            xMm = ReadDouble(() => point.X, local, "координата X точки");
            yMm = ReadDouble(() => point.Y, local, "координата Y точки");
        }

        if (item is IPolyLine2D polyLine)
        {
            pointsCount = ReadInt(() => polyLine.PointsCount, local, "число вершин полилинии");
            closed = ReadBool(() => polyLine.Closed, local, "замкнутость полилинии");
            entityKind = "polyline";
            pointsKind = "vertices";
            (pointsMm, startMm, endMm, pointsComplete) = ReadCurvePoints(
                "полилиния", pointsCount, closed, includePoints, local,
                i => PointAt(polyLine, i));
        }
        else if (item is IBezier bezier)
        {
            pointsCount = ReadInt(() => bezier.PointsCount, local, "число вершин сплайна");
            closed = ReadBool(() => bezier.Closed, local, "замкнутость сплайна");
            entityKind = "spline";
            // The node's LEFT/RIGHT points are tangent handles; only the BASE point is the point the
            // curve passes through, and mixing the two would publish a curve through its handles.
            // History: docs/decisions/adapter-sketch.md#sketch-vertex-read
            pointsKind = "through_points";
            (pointsMm, startMm, endMm, pointsComplete) = ReadCurvePoints(
                "сплайн", pointsCount, closed, includePoints, local,
                i => BasePointAt(bezier, i));
        }
        else if (item is INurbs nurbs)
        {
            pointsCount = ReadInt(() => nurbs.PointsCount, local, "число вершин сплайна NURBS");
            closed = ReadBool(() => nurbs.Closed, local, "замкнутость сплайна NURBS");
            entityKind = "spline";
            // MEASURED (a closed 16-gon: the volume matched a B-spline of R·cos(π/n), i.e. the curve runs
            // INSIDE its nodes), so the NURBS points are POLES, not through points — named as such.
            // History: docs/decisions/adapter-sketch.md#sketch-vertex-read
            pointsKind = "control_points";
            (pointsMm, startMm, endMm, pointsComplete) = ReadCurvePoints(
                "сплайн NURBS", pointsCount, closed, includePoints, local,
                i => PoleAt(nurbs, i));
        }

        notes.AddRange(local.Select(n => $"объект {index}: {n}"));
        return new SketchEntityRow(index, address, kind, name, typeCode, local, pointsCount, closed,
            entityKind, lengthMm, radiusMm, angleDeg, xMm, yMm, x1Mm, y1Mm, x2Mm, y2Mm,
            centerXMm, centerYMm, midXMm, midYMm, pointsMm, pointsKind, startMm, endMm, pointsComplete);
    }

    /// <summary>Read a curve's points through its documented per-point accessor, name WHAT they are and
    /// — for an OPEN curve — read its two free ends. Returns the full list only when asked for; the free
    /// ends are read either way, because finding a gap is the reason this exists.</summary>
    /// <remarks>INVARIANT: an absent list and a short list are told apart by <c>Complete</c>, and the
    /// reason is always in <paramref name="notes"/> — nothing is shortened silently.
    /// DOC: the help names the index only as «индекс точки» and does NOT state its base; the base is
    /// therefore DETECTED per object (index 0, then 1) and a member that answers neither is a NAMED
    /// refusal, not a shifted list. Figures: docs/decisions/adapter-sketch.md#sketch-vertex-read</remarks>
    private static (IReadOnlyList<IReadOnlyList<double>>? Points, IReadOnlyList<double>? Start,
        IReadOnlyList<double>? End, bool? Complete) ReadCurvePoints(
            string what, int? count, bool? closed, bool includePoints, List<string> notes,
            Func<int, (bool Ok, double X, double Y)> at)
    {
        if (count is not int total || total <= 0)
        {
            notes.Add($"{what}: число точек не прочитано — точки не читаются " +
                "(«не прочитано» — не то же, что ноль точек)");
            return (null, null, null, null);
        }

        var indexBase = at(0).Ok ? 0 : at(1).Ok ? 1 : -1;
        if (indexBase < 0)
        {
            notes.Add($"{what}: GetPoint не ответил ни по индексу 0, ни по индексу 1 — " +
                "база индекса не определена, точки не читаются");
            return (null, null, null, null);
        }

        List<IReadOnlyList<double>>? points = null;
        bool? complete = null;
        if (includePoints)
        {
            points = new List<IReadOnlyList<double>>(total);
            for (var i = 0; i < total; i++)
            {
                var (ok, x, y) = at(indexBase + i);
                if (!ok)
                {
                    notes.Add($"{what}: точка {i} из {total} не прочитана — список оборван " +
                        $"на {points.Count} из {total}");
                    break;
                }

                points.Add(new[] { x, y });
            }

            complete = points.Count == total;
        }
        else
        {
            complete = false;
            notes.Add($"{what}: полный список точек не запрошен (include_points=false) — " +
                "start_mm/end_mm прочитаны, остальные вершины по запросу");
        }

        if (closed is null)
        {
            notes.Add($"{what}: замкнутость не прочитана — свободные концы не названы");
            return (points, null, null, complete);
        }

        if (closed == true)
        {
            notes.Add($"{what}: кривая замкнута — свободных концов нет, start_mm/end_mm = null");
            return (points, null, null, complete);
        }

        if (points is { Count: > 0 } list && list.Count == total)
        {
            return (points, list[0], list[^1], complete);
        }

        var (okFirst, xFirst, yFirst) = at(indexBase);
        var (okLast, xLast, yLast) = at(indexBase + total - 1);
        if (!okFirst || !okLast)
        {
            notes.Add($"{what}: концы не прочитаны (первый={okFirst}, последний={okLast})");
            return (points, null, null, complete);
        }

        return (points, new[] { xFirst, yFirst }, new[] { xLast, yLast }, complete);
    }

    /// <summary>One vertex of a polyline (<c>IPolyLine2D.GetPoint</c>); <c>false</c> when the member threw
    /// or refused. The help names the index only as «индекс точки»; the base is detected by the caller.</summary>
    private static (bool Ok, double X, double Y) PointAt(IPolyLine2D line, int index)
    {
        try
        {
            return line.GetPoint(index, out var x, out var y) ? (true, x, y) : (false, 0, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (false, 0, 0);
        }
    }

    /// <summary>One BASE point of a Bezier node; the left/right handles are dropped on purpose — they are
    /// tangents, not points the curve passes through.</summary>
    private static (bool Ok, double X, double Y) BasePointAt(IBezier bezier, int index)
    {
        try
        {
            return bezier.GetPoint(index, out var x, out var y, out _, out _, out _, out _)
                ? (true, x, y) : (false, 0, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (false, 0, 0);
        }
    }

    /// <summary>One pole of a NURBS curve; the weight is dropped — it is not a coordinate.</summary>
    private static (bool Ok, double X, double Y) PoleAt(INurbs nurbs, int index)
    {
        try
        {
            return nurbs.GetPoint(index, out var x, out var y, out _) ? (true, x, y) : (false, 0, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (false, 0, 0);
        }
    }

    private static string? ReadString(Func<string?> read, List<string> notes, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"{what} не прочитано: {ex.GetType().Name}");
            return null;
        }
    }

    private static int? ReadInt(Func<int> read, List<string> notes, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"{what} не прочитан: {ex.GetType().Name}");
            return null;
        }
    }

    private static double? ReadDouble(Func<double> read, List<string> notes, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"{what} не прочитан: {ex.GetType().Name}");
            return null;
        }
    }

    private static int? SafeI(Func<int?> read)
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

    private static bool? ReadBool(Func<bool> read, List<string> notes, string what)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"{what} не прочитана: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>The datum plane of an EXISTING sketch: <c>ISketch.Plane</c>.</summary>
    /// <remarks>The route of actions <c>DEP.DPL.03.read</c> and <c>DEP.DPL.04.edit</c> (step-0 report
    /// §6.1 item 7): reading and changing the datum of an existing sketch.
    /// MEASURED: the help names members <c>GetPlane</c>/<c>SetPlane</c>, but the interop declares ONE
    /// property — <c>IModelObject get_Plane()</c> and <c>Void set_Plane(IModelObject)</c>; a C#
    /// assignment is exactly the call the page describes.
    /// History: docs/decisions/adapter-api7.md#sketch-plane</remarks>
    public static (string? Kind, string? Name, string? Failure) ReadPlane(ISketch sketch)
    {
        try
        {
            var plane = sketch.Plane;
            if (plane is null)
            {
                return (null, null, "ISketch.Plane → null: у эскиза нет опорной плоскости");
            }

            // The datum kind comes from the MODEL OBJECT TYPE (o3d_planeXOY=11 etc. from
            // obj3dtype.html), not from the name: a user can rename a plane, but not its type.
            var kind = SafeS(() => plane.ModelObjectType.ToString());
            var name = SafeS(() => plane.Name);
            return (kind, name, null);
        }
        catch (COMException ex)
        {
            return (null, null, $"ISketch.Plane отказал на чтении: HRESULT 0x{ex.HResult:X8}");
        }
        catch (InvalidCastException ex)
        {
            return (null, null, $"ISketch.Plane вернул неприводимое значение: {ex.GetType().Name}");
        }
    }

    /// <summary>Change the datum plane of an existing sketch: <c>ISketch.Plane = object</c>, then
    /// <c>Update()</c>. Returns <c>null</c> on success or a named reason for refusal.</summary>
    /// <remarks>INVARIANT: a successful return is not an applied edit — without <c>Update()</c> the
    /// assignment is accepted and the model does not change (MEASURED on neighbouring routes: no hole
    /// mode changes without <c>Update()</c>, <c>docs/acceptance/api7/hole-modes.md</c>). Confirmation
    /// is therefore taken SEPARATELY at the caller, by re-reading the bounding box and volume.
    /// History: docs/decisions/adapter-api7.md#sketch-plane</remarks>
    public static string? SetPlane(ISketch sketch, IModelObject plane)
    {
        try
        {
            sketch.Plane = plane;
            return SafeB(() => sketch.Update()) == true
                ? null
                : "ISketch.Update() не подтвердил смену опорной плоскости";
        }
        catch (COMException ex)
        {
            return $"ISketch.Plane отказал на записи: HRESULT 0x{ex.HResult:X8}";
        }
        catch (InvalidCastException ex)
        {
            return $"присваивание ISketch.Plane бросило {ex.GetType().Name}";
        }
    }

    private static string? SafeS(Func<string?> read)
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

    private static bool? SafeB(Func<bool> read)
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

    /// <summary>Resolve an address back to a model object. Returns the object or a named reason:
    /// "address not found" and "address not parsed" are different states.</summary>
    public static (IKompasAPIObject? Object, string? Failure) ResolveAddress(
        IKompasDocument1 document, string address)
    {
        try
        {
            var found = document.FindObjectById(address, null);
            return found is null
                ? (null, $"FindObjectById({address}) → null: адрес не разрешился")
                : (found, null);
        }
        catch (COMException ex)
        {
            return (null, $"FindObjectById отказал: HRESULT 0x{ex.HResult:X8}");
        }
        catch (InvalidCastException ex)
        {
            return (null, $"FindObjectById бросил {ex.GetType().Name}");
        }
    }
}
