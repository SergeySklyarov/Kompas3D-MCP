using System.Runtime.InteropServices;
using Kompas6API5;
using KompasAPI7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.References;

namespace KompasMcp.Api5Adapter;

/// <summary>Change the SUPPORT plane of an existing sketch (<c>kompas_set_sketch_plane</c>) — the second
/// half of the <c>edit</c> action of the row <c>AUX-SKETCH.plane_and_profile_lifecycle</c>.</summary>
/// <remarks>
/// DOC: <c>ksSketchDefinition.SetPlane(LPENTITY plane)</c> — «Изменить базовую плоскость эскиза»
/// (<c>kssketchdefinition_setplane.html</c>); read back via <c>LPENTITY GetPlane()</c>
/// (<c>kssketchdefinition_getplane.html</c>). Both members are API5; the API7 route
/// (<c>ISketch.Plane</c>) does NOT answer on the shipped build: MEASURED "the sketch does not cast to
/// <c>ISketch</c>" (probe <c>--sketch-plane</c>, step SP.3), so the edit goes through the API5 member
/// rather than an API7 cast.
/// MEASURED: <c>sketch.Update()</c> is mandatory after the write, and this is measured, not chosen.
/// The first probe run gave <c>SetPlane(xz) = True</c> with an unchanged bounding box — i.e. "accepted
/// but not applied". This is exactly the case where a probe defect and a product limit look alike, so
/// the question was asked with a ladder of steps, reading the box AFTER EACH:
/// <c>definition.EndEdit()</c> — does not apply; <c>sketch.Update()</c> — applies;
/// <c>part.RebuildModel()</c> and <c>document.RebuildDocument()</c> add nothing after it
/// (<c>moved_by_this_route = false</c> for both). The ladder lives in the probe; here the
/// measured-sufficient step is called, and its name is returned in the response field
/// <c>apply_route</c> rather than implied.
/// INVARIANT: a non-plane support is refused BEFORE COM, by the reference kind in the registry.
/// MEASURED (steps SP.8/SP.9): the kernel ACCEPTS a planar FACE as support (<c>SetPlane = True</c>, and
/// all six faces of a box re-anchor the dependent body) and REJECTS an edge and a body
/// (<c>SetPlane = False</c>). The product does not inherit that answer in either direction: a
/// <c>reference</c> not leading to a plane is refused by its KIND from the registry, with no COM call
/// at all. Otherwise a "face" would become a plane by the mere fact that the kernel accepted it.
/// </remarks>
public sealed partial class Api5Session
{
    /// <summary>Registry kinds that carry a plane as a MODEL OBJECT.</summary>
    /// <remarks>Selection is by the kind recorded in the registry when the reference was issued, not by
    /// the type number read from COM — that is what makes a refusal BEFORE COM possible. The type
    /// numbers are named alongside for diagnostics only: <c>o3d_planeXOY/XOZ/YOZ</c> = 1/2/3,
    /// <c>o3d_planeOffset</c> = 14.</remarks>
    private static readonly string[] PlaneKinds = ["plane"];

    /// <summary>Registry kinds for which the sketch support is NOT changed — named for the refusal.</summary>
    /// <remarks>A face and an edge are listed here because the kernel accepts a face: without this list
    /// a face refusal would look like "kind not recognised" rather than "a face is not a plane".</remarks>
    private static readonly string[] NonPlaneKinds = ["face", "edge", "body", "body_unresolved", "axis", "point"];

    /// <summary>The support a request resolved to: the MODEL OBJECT handed to <c>SetPlane</c> plus, for a
    /// named base plane only, which of the three it was.</summary>
    /// <remarks>INVARIANT: <see cref="BasePlane"/> is filled ONLY for a named base plane. A reference
    /// support must NOT be remembered as a base: the memory names the AXES to
    /// <c>TargetBodyGuard.ProfileMayAffectBody</c> and to <c>BoxDirection</c>, and an offset or tilted
    /// plane is not one of the three standard frames — a remembered XY would name the wrong ones. The
    /// frame is read back from the model instead (<see cref="ResolveSketchPlaneBase"/>).
    /// TEST: TargetBodyGuardTests. History: docs/decisions/adapter-sketch.md#sketch-plane-reference</remarks>
    private readonly record struct SketchSupport(ksEntity Entity, PlaneBase? BasePlane);

    public SetSketchPlaneResult SetSketchPlane(SetSketchPlaneCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var diagnostics = new List<string>();

        var sketch = ResolveSketchForPlaneChange(document, command.SketchRef, diagnostics);
        var support = ResolveSupportPlane(document, command.Plane, diagnostics, reanchor: true);
        var planeEntity = support.Entity;

        if (sketch.GetDefinition() is not ksSketchDefinition definition)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Определение эскиза '{command.SketchRef}' не получено: менять опору не у чего.",
                RetryPolicy.ReacquireContext);
        }

        var supportBefore = TryGetPlaneType(definition);
        var before = DescribeBody(document);
        // HEALTH BEFORE: the refusal below rests on a NEW breakage, so a document that already carries a
        // kernel-marked feature is not blamed for it.
        // History: docs/decisions/adapter-sketch.md#sketch-plane-order
        var healthBefore = ReadModelHealth(document, sketch);
        diagnostics.Add("Опора до правки: " + supportBefore);

        if (!definition.SetPlane(planeEntity))
        {
            // The kernel's refusal is NAMED, not softened: it is a fact about the call, and it is
            // passed off neither as success nor as a product limit — the limit was checked BEFORE COM
            // (the reference kind).
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "SetPlane не принят ядром: смена опоры не выполнена.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["support_before"] = supportBefore });
        }

        // INVARIANT: an ACCEPTED support change IS a mutation, and it is bumped here, BEFORE the apply
        // step and INDEPENDENTLY of whether the body moved. The change is not conditional on the
        // geometry: a support can move while the bounding box and volume stay put (a re-anchor that
        // shifts the profile by less than the reading tolerance), and reading geometry to decide
        // "was this a mutation" made the client's own re-anchor come back dirty=false with an
        // unchanged revision. Bumped before the apply step so that a later throw still reports the
        // revision the model is actually on.
        BumpRevision(document, "sketch.set_plane");

        // The remembered support is refreshed HERE, with the SAME rule as at creation: a named base
        // plane is remembered, a reference support is NOT — its frame is not one of the three standard
        // frames, and the memory names the axes to the target-body guard and to BoxDirection. The
        // declared hint is refreshed for the same reason it exists — a refused extrusion has to say
        // where the profile lay.
        if (support.BasePlane is PlaneBase basePlane)
        {
            _sketchPlaneBase[command.SketchRef] = basePlane;
        }
        else
        {
            _sketchPlaneBase.Remove(command.SketchRef);
        }

        _sketchPlaneHint[command.SketchRef] = PlaneHint(command.Plane, support.Entity);

        // The measured-sufficient apply step. Its name is returned in the response because "which
        // route applied the edit" is a measured quantity, not an implementation detail.
        var applyRoute = "sketch.Update()";
        var updated = TryUpdate(sketch, diagnostics);
        // The edit reaches the dependent body through sketch.Update(), so the body read below must be a
        // read of a model that finished building.
        SettleAfterMutation(document);

        var supportAfter = TryGetPlaneType(definition);
        var after = DescribeBody(document);
        var geometryChanged = !string.Equals(before.Gabarit, after.Gabarit, StringComparison.Ordinal)
            || !SameVolume(before.Volume, after.Volume);

        // INVARIANT: a re-anchor is not a success until the sketch AND every feature it rebuilt are read
        // back WITHOUT a kernel error — the same rule the feature-creating mutations follow, because the
        // kernel answers "accepted" for a support change that leaves the sketch without its base plane.
        // A new breakage is a refusal with the state named, and the control copy restores the file.
        // History: docs/decisions/adapter-sketch.md#sketch-plane-order
        var healthAfter = ReadModelHealth(document, sketch);
        var broken = FeatureHealthChange.BrokenBy(healthBefore, healthAfter);
        if (broken.Count > 0)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Опора записана, но перестроение оставило признаки с ошибкой ядра: "
                + string.Join(", ", broken) + ". Опора после правки — " + supportAfter + ". Проверьте, что "
                + "опора стоит РАНЬШЕ эскиза: опора, созданная ниже эскиза, теряется при перестроении. "
                + "Что именно откачено (файл по контрольной копии, а не память КОМПАСа) — поле "
                + "rollback_scope в details.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["code"] = "support_change_broke_features",
                    ["broken"] = broken.ToArray(),
                    ["sketch_ref"] = command.SketchRef,
                    ["support_after"] = supportAfter,
                    ["revision_after"] = document.Revision,
                });
        }

        diagnostics.Add("Опора после правки: " + supportAfter);
        diagnostics.Add("Зависимое тело: " + before.Gabarit + " V=" + DescribeVolume(before.Volume)
            + " → " + after.Gabarit + " V=" + DescribeVolume(after.Volume));

        return new SetSketchPlaneResult(
            command.SketchRef,
            supportBefore,
            supportAfter,
            TryGetPlaneName(definition),
            before.Gabarit,
            after.Gabarit,
            before.Volume,
            after.Volume,
            geometryChanged,
            applyRoute + (updated ? "" : " (вызов не подтверждён)"),
            diagnostics);
    }

    /// <summary>Sketch by reference: the kind is checked against the registry, the type number against
    /// the object itself.</summary>
    private ksEntity ResolveSketchForPlaneChange(
        DocumentEntry document, string sketchRef, List<string> diagnostics)
    {
        var stored = References.Require(sketchRef, document.Id, document.Revision);
        if (stored.Payload is not ksEntity entity)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{sketchRef}' (вид «{stored.Kind}») не несёт объекта модели: опору меняют у эскиза.",
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (entity.type != KompasObjectTypes.Sketch)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{sketchRef}' ведёт на объект типа {entity.type}, а не на эскиз " +
                $"({KompasObjectTypes.Sketch}): опору меняют у эскиза.",
                details: new Dictionary<string, object?>
                {
                    ["kind"] = stored.Kind,
                    ["entity_type"] = entity.type,
                    ["expected_type"] = KompasObjectTypes.Sketch,
                });
        }

        diagnostics.Add($"Эскиз по ссылке '{sketchRef}': вид «{stored.Kind}», тип {entity.type}.");
        return entity;
    }

    /// <summary>Request support: a ready reference OR a base plane with an offset — ONE rule for both
    /// <c>kompas_create_sketch</c> and <c>kompas_set_sketch_plane</c>.</summary>
    /// <remarks>INVARIANT: both tools answer every form below the SAME way. A second, laxer check in
    /// <c>create_sketch</c> used to accept <c>base</c> and <c>reference</c> together, take the reference
    /// and remember <c>base</c> — an accepted-and-ignored field surviving to acceptance as a completed
    /// sketch on the wrong frame. There is one check because there is one question.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-reference</remarks>
    private SketchSupport ResolveSupportPlane(
        DocumentEntry document, PlaneRefDto plane, List<string> diagnostics, bool reanchor = false)
    {
        var hasReference = plane.Reference is { Length: > 0 };
        var hasBase = plane.Base is not null;

        // "Both at once" is refused rather than giving one field priority over the other: an accepted
        // and ignored field survives to acceptance looking like a completed edit.
        if (hasReference && hasBase)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Заданы одновременно base и reference: опора одна. Сервер не выбирает поле за " +
                "вызывающего — приоритет одного над другим был бы молчаливым выбором опоры.",
                details: new Dictionary<string, object?>
                {
                    ["base"] = plane.Base?.ToString(),
                    ["reference"] = plane.Reference,
                });
        }

        if (!hasReference && !hasBase)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Опора не задана: нужен либо base, либо reference.");
        }

        if (!hasReference)
        {
            if (Math.Abs(plane.OffsetMm) > 1e-9)
            {
                diagnostics.Add("Опора: базовая плоскость «" + plane.Base + "» со смещением "
                    + plane.OffsetMm.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)
                    + " мм");
            }
            else
            {
                diagnostics.Add("Опора: стандартная плоскость «" + plane.Base + "».");
            }

            // A RE-ANCHOR must not create the plane it moves onto: the new plane would be appended after
            // the sketch that now depends on it (MEASURED, the "lost base plane" state). The other tool
            // creates the sketch itself, so its plane is earlier by construction — the rule differs
            // because the QUESTION differs, not because the argument is judged twice.
            // History: docs/decisions/adapter-sketch.md#sketch-plane-order
            return reanchor
                ? new SketchSupport(RequireExistingOffsetPlane(document, plane, diagnostics), plane.Base)
                : new SketchSupport(ResolvePlaneEntity(document, plane), plane.Base);
        }

        // The offset belongs to the BASE plane, not to a ready reference. When a sketch is created such
        // a field is silently ignored; here it is refused, and the difference is stated plainly: an
        // accepted-and-ignored offset would read as a completed re-anchor to a different distance.
        if (Math.Abs(plane.OffsetMm) > 1e-9)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "offset_mm задан вместе с reference: смещение относится к базовой плоскости, а не к " +
                "готовой ссылке. Сервер не игнорирует поле молча.",
                details: new Dictionary<string, object?>
                {
                    ["offset_mm"] = plane.OffsetMm,
                    ["reference"] = plane.Reference,
                });
        }

        var stored = References.Require(plane.Reference!, document.Id, document.Revision);

        // REFUSAL BEFORE COM. The reference kind is known from the registry, so a non-plane is refused
        // here rather than by the kernel's answer: MEASURED that the kernel accepts a planar FACE
        // (SP.9), and that answer must not be inherited — a face is not a plane.
        if (!PlaneKinds.Contains(stored.Kind, StringComparer.Ordinal))
        {
            var known = NonPlaneKinds.Contains(stored.Kind, StringComparer.Ordinal)
                ? $"Вид «{stored.Kind}» — не плоскость: опорой эскиза может быть только плоскость " +
                  "(базовая или смещённая)."
                : $"Вид «{stored.Kind}» в перечне опор не значится.";
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                known + " Отказ выдан по виду ссылки ДО обращения к COM: ответ ядра на не-плоскость " +
                "продуктом не наследуется.",
                details: new Dictionary<string, object?>
                {
                    ["kind"] = stored.Kind,
                    ["allowed_kinds"] = PlaneKinds,
                    ["reference"] = plane.Reference,
                });
        }

        var entity = ResolvePlaneSupportObject(document, stored, plane.Reference!, diagnostics);
        return new SketchSupport(entity, null);
    }

    /// <summary>A flat FACE of the model as the sketch support (<c>face_ref</c> of
    /// <c>kompas_create_sketch</c>).</summary>
    /// <remarks>DOC: <c>ksFaceDefinition.GetEntity()</c> — «Получить указатель на интерфейс грани ksEntity
    /// или IEntity» (<c>ksfacedefinition_getentity.html</c>); <c>ksSketchDefinition.SetPlane</c> takes that
    /// entity (<c>kssketchdefinition_setplane.html</c>). MEASURED: the collection element itself is NOT a
    /// <c>ksEntity</c>, which is why the documented conversion is called rather than the element cast.
    /// INVARIANT: the kind is checked in the registry BEFORE COM, and a non-flat face is refused — a cut
    /// built on a curved support is not measured.
    /// History: docs/decisions/sheet-metal.md#cut-probe</remarks>
    private SketchSupport ResolveFaceSupport(
        DocumentEntry document, string faceRef, List<string> diagnostics)
    {
        var stored = References.Require(faceRef, document.Id, document.Revision);
        if (!string.Equals(stored.Kind, "face", StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{faceRef}' несёт объект вида «{stored.Kind}», а поле face_ref требует «face». "
                + "Обращение к КОМПАС не выполнялось.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["field"] = "face_ref",
                    ["kind"] = stored.Kind,
                    ["expected_kind"] = "face",
                });
        }

        if (AsInterface<ksFaceDefinition>(stored.Payload) is not { } face)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{faceRef}' не несёт грани: опору эскиза взять не из чего.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (SafeBool(() => face.IsPlanar()) is not true)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Опорная грань не плоская: эскиз на криволинейной грани и вырез по нему не измерены, "
                + "поэтому такой опоры продукт не принимает. Обращение к КОМПАС не выполнялось.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "face_ref" });
        }

        if (SafeObject(() => face.GetEntity()) is not ksEntity entity)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"ksFaceDefinition.GetEntity() не отдал объект модели для ссылки '{faceRef}': "
                + "документированное приведение грани в ksEntity не выполнено, эскиз не создавался.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["field"] = "face_ref" });
        }

        diagnostics.Add($"Опора: грань по ссылке '{faceRef}' (ksFaceDefinition.GetEntity → ksEntity).");
        return new SketchSupport(entity, null);
    }

    /// <summary>The MODEL object behind a reference of kind <c>plane</c> — the one handed to
    /// <c>SetPlane</c>. Two payload shapes are NOT interchangeable: the server's own offset-plane route
    /// carries an API5 <c>ksEntity</c>; <c>kompas_create_aux_geometry</c> carries an API7 <c>IPlane3D</c>.
    /// MEASURED: the kernel refuses that API7 object in <c>SetPlane</c>, and the documented reverse
    /// transfer (<c>TransferInterface(…, ksAPI5Auto, o3d_planeOffset)</c>) yields no <c>ksEntity</c>; the
    /// SAME plane IS visible to API5 in the part's enumeration, and that enumeration is the route taken.
    /// INVARIANT: the entity is addressed BY ITS OWN NAME AND TYPE; zero or several matches are refused.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-reference</summary>
    private ksEntity ResolvePlaneSupportObject(
        DocumentEntry document, StoredReference stored, string referenceId, List<string> diagnostics)
    {
        if (stored.Payload is ksEntity direct)
        {
            diagnostics.Add($"Опора: готовая ссылка '{referenceId}' (вид «{stored.Kind}», тип {direct.type}).");
            return direct;
        }

        if (stored.Payload is not IPlane3D plane3d)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{referenceId}' вида «{stored.Kind}» не несёт ни объекта модели, ни " +
                "плоскости: опору взять не из чего.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        var (name, type, readFailure) = ReadPlaneIdentity(plane3d);
        if (readFailure is not null || string.IsNullOrEmpty(name) || type is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"У плоскости ссылки '{referenceId}' не прочитаны имя и тип модели" +
                (readFailure is null ? " (пустое имя или тип)" : $": {readFailure}") +
                ". Опора ищется по этим двум признакам, и без них подставить другую плоскость значило бы " +
                "выбрать опору за вызывающего.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["reference"] = referenceId,
                    ["plane_name"] = name,
                    ["plane_type"] = type,
                });
        }

        // ASSUMPTION: an API5 entity of the same name and type is the same model object. The name is
        // given by the caller, so two same-named planes in one document are addressed indistinguishably —
        // a limit of this route, named in the refusal below rather than hidden.
        var matches = new List<ksEntity>();
        try
        {
            if (document.PartNow().EntityCollection(KompasObjectTypes.Of(type.Value)) is ksEntityCollection collection)
            {
                for (var i = 0; i < collection.GetCount(); i++)
                {
                    if (collection.GetByIndex(i) is ksEntity candidate
                        && candidate.type == type.Value
                        && string.Equals(candidate.name, name, StringComparison.Ordinal))
                    {
                        matches.Add(candidate);
                    }
                }
            }
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Перечисление объектов типа {type} недоступно ({ex.GetType().Name}), поэтому объект " +
                $"плоскости ссылки '{referenceId}' не найден. Другая плоскость не подставляется.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["plane_type"] = type, ["plane_name"] = name });
        }

        if (matches.Count != 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Плоскость ссылки '{referenceId}' («{name}», тип {type}) отыскана в модели " +
                $"{matches.Count} раз(а), а опора обязана быть одна: по нулю или нескольким совпадениям " +
                "сервер не выбирает объект за вызывающего. Назовите плоскость отдельным именем.",
                details: new Dictionary<string, object?>
                {
                    ["reference"] = referenceId,
                    ["plane_name"] = name,
                    ["plane_type"] = type,
                    ["matches"] = matches.Count,
                });
        }

        diagnostics.Add($"Опора: ссылка '{referenceId}' (вид «{stored.Kind}») разрешена в объект модели " +
            $"типа {type} («{name}») по имени и типу из перечисления: объект API7 ядром в опору не " +
            "принимается (измерено), а объект модели того же имени и типа из перечисления API5 — "
            + "принимается.");
        return matches[0];
    }

    /// <summary>Name and model type of a plane read from the model, with the read failure named instead
    /// of swallowed.</summary>
    private static (string? Name, int? Type, string? Failure) ReadPlaneIdentity(IPlane3D plane)
    {
        try
        {
            return (plane.Name, (int)plane.ModelObjectType, null);
        }
        catch (Exception ex)
        {
            return (null, null, ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>Call <c>sketch.Update()</c> — the measured-sufficient step that applies the edit.</summary>
    private static bool TryUpdate(ksEntity sketch, List<string> diagnostics)
    {
        try
        {
            var updated = sketch.Update();
            diagnostics.Add("Ступень применения «sketch.Update()»: " + updated + ".");
            return updated;
        }
        catch (Exception ex)
        {
            // An exception at the step is NOT declared an application: the write is already done while
            // the rebuild is unconfirmed — these are different claims and are named separately.
            diagnostics.Add("Ступень «sketch.Update()» бросила " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
    }

    private static string TryGetPlaneType(ksSketchDefinition definition)
    {
        try
        {
            return definition.GetPlane() is ksEntity entity
                ? $"тип {entity.type} («{entity.name}»)"
                : "не прочитана";
        }
        catch (Exception ex)
        {
            return "чтение опоры бросило " + ex.GetType().Name;
        }
    }

    private static string? TryGetPlaneName(ksSketchDefinition definition)
    {
        try
        {
            return definition.GetPlane() is ksEntity entity ? entity.name : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool SameVolume(double? before, double? after) =>
        before is null || after is null
            ? before is null && after is null
            : Math.Abs(before.Value - after.Value) < 1e-6;

    private static string DescribeVolume(double? volume) =>
        volume is null ? "не прочитан" : volume.Value.ToString("0.####",
            System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Kernel health of the sketch and of every operation in the tree, keyed by NAME so the
    /// before/after comparison survives a rebuild that moves positions.</summary>
    /// <remarks>LIMIT: a tree whose collection refuses leaves the sketch as the only witness; the note is
    /// not invented as health, and the refusal that rests on the comparison names only what was read.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-order</remarks>
    private static List<FeatureHealth> ReadModelHealth(DocumentEntry document, ksEntity sketch)
    {
        var sketchState = ReadFeatureState(sketch);
        var rows = new List<FeatureHealth>
        {
            new("sketch", sketchState.ObjectError, sketchState.IsValid),
        };
        try
        {
            if (document.PartNow().EntityCollection(
                    KompasObjectTypes.Of(KompasObjectTypes.OperationElement)) is ksEntityCollection collection)
            {
                for (var i = 0; i < collection.GetCount(); i++)
                {
                    if (collection.GetByIndex(i) is not ksEntity entity)
                    {
                        continue;
                    }

                    var state = ReadFeatureState(entity);
                    // An unnamed feature is keyed by its position, and the LAST name wins for a repeated
                    // one: the list is a diagnosis, and two entries with one name are one entry there.
                    var key = string.IsNullOrEmpty(state.Name)
                        ? "feature:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : state.Name;
                    rows.RemoveAll(row => string.Equals(row.Key, key, StringComparison.Ordinal));
                    rows.Add(new FeatureHealth(key, state.ObjectError, state.IsValid));
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // The tree did not answer: the sketch stays the only witness of this edit.
        }

        return rows;
    }

    /// <summary>Bounding box and volume of the main body — what distinguishes "accepted" from
    /// "applied".</summary>
    private (string Gabarit, double? Volume) DescribeBody(DocumentEntry document)
    {
        var rows = ReadBodySnapshots(document.PartNow());
        if (rows.Count == 0)
        {
            return ("тел не найдено", null);
        }

        var first = rows[0];
        if (first.Min is null || first.Max is null)
        {
            return ("габарит не прочитан", first.Volume);
        }

        return (string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "x[{0:0.####}…{1:0.####}] y[{2:0.####}…{3:0.####}] z[{4:0.####}…{5:0.####}]",
            first.Min[0], first.Max[0], first.Min[1], first.Max[1], first.Min[2], first.Max[2]),
            first.Volume);
    }
}
