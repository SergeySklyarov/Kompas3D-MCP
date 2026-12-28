using System.Reflection;
using System.Runtime.InteropServices;
using Kompas6API5;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Documents;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.References;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Api5Adapter;

/// <summary>Geometry: sketches, features, measurement, final topology.</summary>
/// <remarks>Signatures come from <c>docs/compatibility/kompas-api5-metadata.json</c> (P0.2), not memory.
/// MEASURED: unit selector 0 = centimetres (P0.7); only <see cref="KompasUnits.LengthMm"/> is passed here.
/// Volume/area come from <c>CalcMassInertiaProperties</c> (<c>.v()</c>, <c>.F()</c>). Edges come through
/// <c>GetMainBody() → FaceCollection → EdgeCollection</c>, never <c>EntityCollection(o3d_edge)</c> (P0.8).
/// History: docs/decisions/adapter-core.md#geometry-signatures</remarks>
public sealed partial class Api5Session
{
    // ---------------------------------------------------------------------------------------------
    // Sketches
    // ---------------------------------------------------------------------------------------------

    public CreateSketchResult CreateSketch(CreateSketchCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var diagnostics = new List<string>();

        // ONE support rule for both tools. This call used to resolve the reference on its own, take it
        // while IGNORING `base`, and remember `base` as the sketch's frame — an accepted-and-ignored
        // field that reached acceptance looking like a sketch on the wrong plane. The shared rule is
        // ResolveSupportPlane (Api5Session.SketchPlane.cs).
        // History: docs/decisions/adapter-sketch.md#sketch-plane-reference
        // INVARIANT: one support — a plane OR a face. Both at once is refused, as base+reference is:
        // the server does not pick a field for the caller.
        var hasFace = command.FaceRef is { Length: > 0 };
        if (hasFace == (command.Plane is not null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                hasFace
                    ? "Заданы одновременно plane и face_ref: опора одна. Сервер не выбирает поле за вызывающего."
                    : "Опора не задана: нужен либо plane, либо face_ref.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["plane"] = command.Plane is null ? null : "задана",
                    ["face_ref"] = command.FaceRef,
                });
        }

        var support = hasFace
            ? ResolveFaceSupport(document, command.FaceRef!, diagnostics)
            : ResolveSupportPlane(document, command.Plane!, diagnostics);

        var sketch = (ksEntity)document.PartNow().NewEntity(KompasObjectTypes.Of(KompasObjectTypes.Sketch));
        sketch.name = command.Name ?? $"sketch_{document.Revision}";
        var definition = (ksSketchDefinition)sketch.GetDefinition();
        if (!definition.SetPlane(support.Entity))
        {
            ComApartment.Release(sketch);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "SetPlane для эскиза не принят.",
                RetryPolicy.SameOperationId,
                partialEffects: true);
        }

        if (!sketch.Create())
        {
            ComApartment.Release(sketch);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Эскиз не создан: Entity.Create() вернул false.",
                RetryPolicy.SameOperationId,
                partialEffects: true);
        }

        // INVARIANT: a face support is read BACK as the same face — the sketch exists from here on, so a
        // support that did not take is a verification failure naming the partial effect, not a pass.
        if (hasFace)
        {
            var readBack = SafeObject(() => definition.GetPlane());
            var sameFace = ComIdentity.Of(readBack) is { } read
                && string.Equals(read, ComIdentity.Of(support.Entity), StringComparison.Ordinal);
            if (!sameFace)
            {
                throw new KompasContractException(
                    ErrorCodes.VerificationFailed,
                    "Эскиз создан, но опора читается назад не той гранью, что запрошена: SetPlane принят, "
                    + "привязка к грани не подтверждена. Эскиз остался в модели.",
                    RetryPolicy.Never,
                    partialEffects: true,
                    details: new Dictionary<string, object?>
                    {
                        ["face_ref"] = command.FaceRef,
                        ["support_type"] = readBack is ksEntity readEntity ? readEntity.type : null,
                    });
            }
        }

        var reference = ReferenceForObject("sketch", document, sketch);

        // A sketch created here is empty by construction, so replace and delete_entities are meaningful
        // from the start; a sketch this server never drew is refused instead of quietly appending.
        // MEASURED: an empty profile must be RECORDED, not dropped - a dropped entry reads as "this
        // session never drew it", and a body built from such a sketch would escape the empty-profile check.
        _sketchProfileBox.Remove(reference.Id);
        _sketchProfiles[reference.Id] = new SketchProfile();

        // ONLY a named base plane is remembered. A reference support must NOT be: the frame of an offset
        // or tilted plane is not one of the three standard frames, so a remembered XY would name the
        // wrong axis to the material-direction rule (BoxDirection). For a reference the frame is read
        // back from the model instead (ResolveSketchPlaneBase).
        if (support.BasePlane is PlaneBase basePlane)
        {
            _sketchPlaneBase[reference.Id] = basePlane;
        }

        // The plane as it was DECLARED is kept for one purpose: a refused extrusion has to say where the
        // profile lay. It is the same string the create answer carries, so the two records cannot drift.
        _sketchPlaneHint[reference.Id] = hasFace
            ? $"sketch on {command.FaceRef} (грань)"
            : PlaneHint(command.Plane!, support.Entity);

        // INVARIANT: creating a sketch IS a mutation — an entity enters the document tree — so the
        // revision is bumped and the document turns dirty here, exactly as when the sketch is drawn
        // into. MEASURED: without this the create answer carried revision_before == revision_after and
        // the document read back not dirty, so the two edits that follow looked like the first change.
        BumpRevision(document, "sketch.create");

        return new CreateSketchResult
        {
            Id = reference.Id,
            Kind = reference.Kind,
            DocumentId = reference.DocumentId,
            Revision = reference.Revision,
            SemanticHint = _sketchPlaneHint[reference.Id],
            Support = hasFace ? "face" : "plane",
            FaceRef = hasFace ? command.FaceRef : null,
        };
    }

    /// <summary>The live reference for a model object, or a newly minted one.</summary>
    /// <remarks>INVARIANT: one live reference per object per revision — <see cref="ReferenceRegistry.RegisterLive"/>
    /// is the one place that states it, so component, sketch and topology cannot drift apart.
    /// MEASURED: a face or edge wrapper of an unchanged body keeps its IUnknown across reads; identity is
    /// the COM object's own (<see cref="ComIdentity"/>), and an unstated identity gets a new reference.
    /// History: docs/decisions/adapter-sketch.md#one-live-reference,
    /// docs/decisions/adapter-sketch.md#topology-reference-identity</remarks>
    private StoredReference ReferenceForObject(string kind, DocumentEntry document, object payload)
    {
        var identity = ComIdentity.Of(payload);
        return References.RegisterLive(kind, document.Id, document.Revision, payload, identity);
    }

    /// <summary>The EXISTING offset plane at the requested base and offset — the only support a re-anchor uses.</summary>
    /// <remarks>MEASURED: <c>NewEntity(o3d_planeOffset).Create()</c> appends the plane to the END of the tree,
    /// and an earlier sketch cannot depend on a later plane: KOMPAS keeps answering success while the sketch
    /// and the part get the "lost base plane" state. Documented remedy for a new offset: change an EARLY
    /// plane (<c>kompas_update_plane</c>) and re-anchor by <c>plane.reference</c> — the refusal points there.
    /// INVARIANT: match by base plane, offset AND direction; zero matches is a named refusal before any
    /// mutation, several are refused rather than guessed. DOC: <c>ksplaneoffsetdefinition_props.html</c>.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-order</remarks>
    private ksEntity RequireExistingOffsetPlane(DocumentEntry document, PlaneRefDto plane, List<string> diagnostics)
    {
        var baseType = plane.Base switch
        {
            PlaneBase.Xy => KompasObjectTypes.PlaneXoy,
            PlaneBase.Xz => KompasObjectTypes.PlaneXoz,
            PlaneBase.Yz => KompasObjectTypes.PlaneYoz,
            _ => throw new KompasContractException(ErrorCodes.InvalidArgument, "Не указана базовая плоскость эскиза."),
        };

        // A zero offset needs no plane of its own: the standard plane is a model object already, and it
        // stands in the tree from the start.
        if (Math.Abs(plane.OffsetMm) < 1e-9)
        {
            return (ksEntity)document.PartNow().GetDefaultEntity(KompasObjectTypes.Of(baseType));
        }

        var wanted = Math.Abs(plane.OffsetMm);
        var wantedDirection = plane.OffsetMm >= 0;
        var matches = new List<ksEntity>();
        try
        {
            if (document.PartNow().EntityCollection(
                    KompasObjectTypes.Of(KompasObjectTypes.PlaneOffset)) is ksEntityCollection collection)
            {
                for (var i = 0; i < collection.GetCount(); i++)
                {
                    if (collection.GetByIndex(i) is not ksEntity candidate
                        || candidate.type != KompasObjectTypes.PlaneOffset
                        || candidate.GetDefinition() is not ksPlaneOffsetDefinition definition)
                    {
                        continue;
                    }

                    if (definition.GetPlane() is not ksEntity support
                        || support.type != baseType
                        || Math.Abs(definition.offset - wanted) > 1e-6
                        || definition.direction != wantedDirection)
                    {
                        continue;
                    }

                    matches.Add(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Перечисление смещённых плоскостей недоступно ({ex.GetType().Name}), поэтому существующая " +
                "опора с таким смещением не найдена. Новая плоскость не создаётся: она встала бы ниже эскиза.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["base"] = plane.Base?.ToString(), ["offset_mm"] = plane.OffsetMm });
        }

        if (matches.Count == 1)
        {
            diagnostics.Add($"Опора: существующая смещённая плоскость «{SafeName(matches[0])}» с базой "
                + $"«{plane.Base}» и смещением {plane.OffsetMm.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} мм "
                + "переиспользована — новая плоскость НЕ создавалась, положение её в дереве не менялось.");
            return matches[0];
        }

        if (matches.Count > 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"В модели {matches.Count} смещённых плоскости с базой «{plane.Base}» и смещением "
                + $"{plane.OffsetMm.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)} мм: "
                + "по нескольким совпадениям сервер не выбирает опору за вызывающего. Назовите нужную " +
                "плоскость ссылкой (plane.reference).",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["base"] = plane.Base?.ToString(),
                    ["offset_mm"] = plane.OffsetMm,
                    ["matches"] = matches.Count,
                });
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            "Существующей плоскости с базой «" + plane.Base + "» и смещением "
            + plane.OffsetMm.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)
            + " мм в модели нет, а создавать новую при перепривязке эскиза нельзя: КОМПАС добавляет её В " +
            "КОНЕЦ дерева, ниже эскиза и операций, которые от неё зависят, — эскиз теряет базовую " +
            "плоскость, хотя перестроение отвечает успехом. Модель не изменена. Маршрут, который " +
            "документирован: kompas_update_plane существующей РАННЕЙ плоскости (нужное смещение и " +
            "направление), затем kompas_set_sketch_plane с plane.reference на эту плоскость.",
            RetryPolicy.Never,
            partialEffects: false,
            details: new Dictionary<string, object?>
            {
                ["code"] = "plane_would_stand_after_sketch",
                ["base"] = plane.Base?.ToString(),
                ["offset_mm"] = plane.OffsetMm,
                ["hint"] = "kompas_update_plane ранней плоскости + kompas_set_sketch_plane с plane.reference",
                ["history"] = "docs/decisions/adapter-sketch.md#sketch-plane-order",
            });
    }

    private static string? SafeName(ksEntity entity)
    {
        try
        {
            return entity.name;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private ksEntity ResolvePlaneEntity(DocumentEntry document, PlaneRefDto plane)
    {
        if (plane.Reference is not null)
        {
            var stored = References.Require(plane.Reference, document.Id, document.Revision);
            if (stored.Payload is ksEntity entity)
            {
                return entity;
            }

            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{plane.Reference}' не указывает на объект, годный как носитель эскиза.",
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        var baseType = plane.Base switch
        {
            PlaneBase.Xy => KompasObjectTypes.PlaneXoy,
            PlaneBase.Xz => KompasObjectTypes.PlaneXoz,
            PlaneBase.Yz => KompasObjectTypes.PlaneYoz,
            _ => throw new KompasContractException(ErrorCodes.InvalidArgument, "Не указана базовая плоскость эскиза."),
        };

        if (Math.Abs(plane.OffsetMm) < 1e-9)
        {
            return (ksEntity)document.PartNow().GetDefaultEntity(KompasObjectTypes.Of(baseType));
        }

        var offsetPlane = (ksEntity)document.PartNow().NewEntity(KompasObjectTypes.Of(KompasObjectTypes.PlaneOffset));
        var definition = (ksPlaneOffsetDefinition)offsetPlane.GetDefinition();
        definition.SetPlane((ksEntity)document.PartNow().GetDefaultEntity(KompasObjectTypes.Of(baseType)));

        // DOC: <c>ksplaneoffsetdefinition_props.html</c>, «смещение вдоль нормали базовой плоскости».
        // MEASURED: `direction=true` means offset along the plane's own normal for XY, XZ and YZ alike.
        // History: docs/decisions/adapter-core.md#plane-offset-sign
        definition.offset = Math.Abs(plane.OffsetMm);
        definition.direction = plane.OffsetMm >= 0;

        if (!offsetPlane.Create())
        {
            ComApartment.Release(offsetPlane);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Смещённая плоскость на {plane.OffsetMm} мм не создана.",
                RetryPolicy.SameOperationId,
                partialEffects: true);
        }

        References.Register("plane", document.Id, document.Revision, offsetPlane);
        return offsetPlane;
    }

    /// <summary>What the client is told about the support it got: for a reference, the KIND and the model
    /// TYPE of the object the reference resolved to, read from the model rather than retold from the
    /// request.</summary>
    /// <remarks>MEASURED: the hint used to read «sketch on <c>reference</c>» and nothing else — it named
    /// neither what the reference became nor whether a plane was behind it at all.
    /// History: docs/decisions/adapter-sketch.md#sketch-plane-reference</remarks>
    private static string PlaneHint(PlaneRefDto plane, ksEntity entity) =>
        plane.Reference is not null
            ? $"sketch on {plane.Reference} (вид «plane», тип {entity.type} («{entity.name}») — прочитано из модели)"
            : SketchPlaneLabel.Describe(plane.Base?.ToString(), plane.OffsetMm);

    /// <summary>The contours this server drew into each sketch, in mm — the expected volume target read by
    /// <see cref="Extrude"/>, without which the extrusion could only report "KOMPAS said yes" (spec 1.11).</summary>
    /// <remarks>The contour list is kept rather than the area, because a profile's area is not the sum of its
    /// primitives — a contour inside another is a hole, and one number cannot carry nesting.
    /// History: docs/decisions/adapter-core.md#sketch-profiles-contour-list</remarks>
    private readonly Dictionary<string, SketchProfile> _sketchProfiles = new(StringComparer.Ordinal);

    /// <summary>Extent of everything this server drew into each sketch, in sketch coordinates. It lets a
    /// declared target body be checked against the contour before anything is mutated
    /// (<see cref="TargetBodyGuard.ProfileMayAffectBody"/>) — KOMPAS offers no way to ask a sketch where
    /// its profile lies.</summary>
    /// <remarks>Kept alongside <see cref="_sketchProfiles"/> with the same rule: an unknown shape or an
    /// incompletely cleared sketch drops the entry rather than leaving a stale extent behind, because a
    /// wrong box is worse than no box.</remarks>
    private readonly Dictionary<string, ProfileBox> _sketchProfileBox = new(StringComparer.Ordinal);

    /// <summary>Which base plane each sketch sits on, when the server was the one that chose it. A sketch
    /// built on a referenced plane has no entry: the mapping from sketch axes to model axes for
    /// that case is not measured, so the target check reports "not checked" instead of assuming it.</summary>
    private readonly Dictionary<string, PlaneBase> _sketchPlaneBase = new(StringComparer.Ordinal);

    /// <summary>The support plane as it was DECLARED when the sketch was created, in the same wording the
    /// create answer carries. Kept for one purpose: a refused extrusion has to say where the profile lay,
    /// and the declared offset is not readable back from the model.</summary>
    private readonly Dictionary<string, string> _sketchPlaneHint = new(StringComparer.Ordinal);

    /// <summary>How many objects the composition check reads even when it expects almost none: a clear
    /// expects ZERO, and a floor keeps the refusal able to NAME what survived instead of reporting one
    /// leftover of many.</summary>
    private const int CompositionReadFloor = 64;

    public EditSketchResult EditSketch(EditSketchCommand command)
    {
        var target = RequireSketch(command.SketchRef);
        var document = target.Document;

        // Per-body volumes before anything is touched, for the same reason Extrude takes them: the
        // vanishing-body case (probe G.9) is invisible in the return codes of every call involved.
        var bodiesBefore = ReadBodySnapshots(document.PartNow());

        // Validation of the whole batch happens before BeginEdit: entering edit mode and failing
        // halfway would leave the sketch in edit state with a partially applied profile.
        foreach (var entity in command.Entities)
        {
            SketchValidation.Validate(entity);
        }

        // BeginEdit is declared to return object. A hard cast would throw InvalidCastException, escaping as
        // an unclassified failure; naming the runtime type turns "it broke" into "the API handed back X".
        // BeginEdit is called exactly once — a second call would re-enter edit mode.
        var editing = target.Definition.BeginEdit();
        if (editing is not ksDocument2D editor)
        {
            SafeEndSketchEdit(target.Definition);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"BeginEdit вернул {editing?.GetType().Name ?? "null"} вместо ksDocument2D: редактирование эскиза невозможно.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        // INVARIANT: what is deleted is the composition the sketch ACTUALLY holds, read through the same
        // documented route kompas_list_sketch_entities reads — never coordinates remembered from drawing.
        // MEASURED: a coordinate hits the object found FIRST, so an arc sharing its ends with a chord was
        // never found: it stayed in the sketch while the call answered succeeded, and the next extrusion
        // failed with KOMPAS code 54.
        // History: docs/decisions/adapter-sketch.md#sketch-replace
        var cleared = 0;
        var present = 0;
        var sessionNotes = new List<string>();
        if (command.Mode != SketchEditMode.Append)
        {
            var (objects, enumerationFailure) = SketchObjectsInSession(document, editing, sessionNotes);
            if (enumerationFailure is not null)
            {
                SafeEndSketchEdit(target.Definition);
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"{command.Mode} невозможен: состав эскиза не перечислен — {enumerationFailure}. "
                    + "Удалять «примерно то» вместо фактического состава нельзя: остаток был бы выдан "
                    + "за очищенный эскиз.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?>
                    {
                        ["mode"] = command.Mode.ToString().ToLowerInvariant(),
                        ["failure"] = enumerationFailure,
                        ["notes"] = sessionNotes,
                    });
            }

            foreach (var item in objects)
            {
                // Only geometry is the edit's business. A dimension or a symbol is not a primitive, and
                // removing it would silently take away something the caller never asked to replace.
                if (item.Kind is null || !SketchComposition.GeometryKinds.Contains(item.Kind))
                {
                    sessionNotes.Add($"объект {item.Index} вида «{item.Kind ?? "не прочитан"}» — не геометрия "
                        + "эскиза, оставлен на месте");
                    continue;
                }

                present++;
                try
                {
                    // DOC: <c>idrawingobject_delete.html</c> — IDrawingObject.Delete() removes THIS object.
                    // The return is not the verdict: the composition is re-read after the edit.
                    item.Drawing.Delete();
                    cleared++;
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    sessionNotes.Add($"объект {item.Index} не удалён: {ex.GetType().Name}");
                }
            }
        }

        if (command.Mode == SketchEditMode.DeleteEntities)
        {
            // Nothing to draw: close the session and report what actually disappeared.
            var endedDelete = SafeEndSketchEdit(target.Definition);
            if (!endedDelete)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "EndEdit не подтверждён после удаления: эскиз может остаться в режиме правки.",
                    RetryPolicy.AfterReconciliation,
                    partialEffects: true);
            }

            BumpRevision(document, "sketch.delete");
            _sketchProfiles.Remove(command.SketchRef);
            SettleAfterMutation(document);

            // Emptying a sketch removes the profile the dependent feature was built on, so the same
            // vanishing-body question applies here as on replace.
            GuardDependentBodySurvived(document, command, bodiesBefore);

            // Whatever survived a partial clear has an extent the server cannot state, so the entry
            // goes away either way: an empty sketch has no profile to check, and a dirty one has an
            // unknown one.
            _sketchProfileBox.Remove(command.SketchRef);

            // A clear leaves NO geometry; anything else is a leftover, not a success.
            VerifySketchComposition(target, command, Array.Empty<SketchEntityKind>(), sessionNotes);

            return new EditSketchResult(0, Array.Empty<string>(),
                EditClosedOut: true, ProfileAreaMm2: null,
                DeletedEntities: cleared, ExpectedDeleted: present);
        }

        var kinds = new List<string>();
        // The native polyline and the spline are built from PARAMETER BLOCKS, and the factory for those
        // is the application object, not the sketch editor: the block is fetched here once per call.
        var application5 = RequireApplication(document.ApplicationId).Application;
        Exception? drawn = null;
        foreach (var entity in command.Entities)
        {
            try
            {
                kinds.Add(DrawSketchEntity(editor, application5, entity));
            }
            catch (Exception ex) when (ex is COMException or KompasContractException)
            {
                drawn = ex;
                break;
            }
        }

        var ended = SafeEndSketchEdit(target.Definition);
        if (drawn is not null)
        {
            BumpRevision(document, "sketch.edit.failed");
            throw drawn;
        }

        if (!ended)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "EndEdit не подтверждён: изменения эскиза могли остаться недоприменёнными.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true);
        }

        BumpRevision(document, "sketch.edit");
        // The guard below reads the dependent body: it must read a model that finished building, and
        // the state the NEXT command starts from is the state this one leaves.
        SettleAfterMutation(document);

        // INVARIANT: the calls' answers are not evidence — probe G.9 saw every one succeed while the
        // dependent body vanished entirely. Losing the body is a refusal, not a geometry_checked result.
        // History: docs/decisions/adapter-core.md#guard-dependent-body-survived
        // DeleteEntities RETURNED above, so only Replace reaches this guard.
        if (command.Mode == SketchEditMode.Replace)
        {
            GuardDependentBodySurvived(document, command, bodiesBefore);
        }

        // The remembered profile is the LIST of contours drawn so far; its area is derived from them, not a
        // running sum, which cannot express that one contour is a hole in another. Only a PARTIALLY cleared
        // shape drops the entry: there the stored list no longer describes the model. An entry whose area is
        // merely not computable is KEPT, because the contour list is what lets the extrusion name WHY the
        // expectation is missing — dropping it made a drawn profile report "never recorded".
        // History: docs/decisions/adapter-core.md#sketch-profiles-contour-list
        var partialClear = command.Mode == SketchEditMode.Replace && cleared != present;
        if (partialClear)
        {
            _sketchProfiles.Remove(command.SketchRef);
        }
        else
        {
            if (!_sketchProfiles.TryGetValue(command.SketchRef, out var profile))
            {
                profile = new SketchProfile();
                _sketchProfiles[command.SketchRef] = profile;
            }

            if (command.Mode == SketchEditMode.Replace)
            {
                profile.Replace(command.Entities);
            }
            else
            {
                profile.Append(command.Entities);
            }
        }

        // What the caller is told is the area of the PROFILE, not of this call's batch: it is the
        // figure the extrusion will use as its expectation, and for a second append the two differ.
        // The reason travels WITH the missing figure: a bare null sends the caller back to guessing,
        // and the server has already computed why (see ProfileArea).
        double? profileAreaMm2 = null;
        string? profileAreaUnavailable = null;
        if (!partialClear && _sketchProfiles.TryGetValue(command.SketchRef, out var drawnProfile))
        {
            var outcome = drawnProfile.Outcome;
            profileAreaMm2 = outcome.AreaMm2;
            profileAreaUnavailable = outcome.UnavailableReason;
        }

        // The same bookkeeping for the profile's extent, with the same rule about a partial clear: an extent
        // is only useful for refusing a contradictory target when the contour inside it is the whole
        // contour. An unknown figure is reported as unknown, costing only the pre-check.
        var footprint = ProfileBox.Of(command.Entities);
        if (footprint is null || partialClear)
        {
            _sketchProfileBox.Remove(command.SketchRef);
        }
        else if (command.Mode == SketchEditMode.Replace)
        {
            _sketchProfileBox[command.SketchRef] = footprint.Value;
        }
        else
        {
            // Union ignores a null side, and the footprint is non-null here, so the merge exists.
            var merged = ProfileBox.Union(
                _sketchProfileBox.TryGetValue(command.SketchRef, out var previousBox) ? previousBox : null,
                footprint);
            _sketchProfileBox[command.SketchRef] = merged!.Value;
        }

        // The composition is re-read from the model BEFORE the profile is remembered: a sketch that does
        // not hold what was asked for must not be described to the next call as if it did.
        if (command.Mode == SketchEditMode.Replace)
        {
            VerifySketchComposition(
                target, command, command.Entities.Select(entity => entity.Kind).ToList(), sessionNotes);
        }

        return new EditSketchResult(kinds.Count, kinds,
            EditClosedOut: ended,
            ProfileAreaMm2: profileAreaMm2,
            DeletedEntities: cleared,
            ExpectedDeleted: present,
            ProfileAreaUnavailable: profileAreaUnavailable);
    }

    /// <summary>The drawing objects the sketch actually holds, enumerated inside the open edit session.</summary>
    /// <remarks>INVARIANT: the session is the caller's — a nested <c>BeginEdit</c> answers <c>null</c>
    /// (MEASURED), so the objects come from the session already open rather than from one opened here.
    /// MEASURED: the object <c>ksSketchDefinition.BeginEdit()</c> hands back does NOT answer
    /// <c>QI(IFragmentDocument)</c>; the documented <c>KompasObject.TransferInterface</c> with
    /// <c>ksAPI7Dual</c> turns it into the fragment document the enumeration route needs.
    /// DOC: <c>kssketchdefinition_beginedit.html</c>, <c>kompasobject_transferinterface.html</c>.
    /// History: docs/decisions/adapter-sketch.md#sketch-replace</remarks>
    private (IReadOnlyList<Api7SketchEntities.SketchDrawingObject> Objects, string? Failure)
        SketchObjectsInSession(DocumentEntry document, object session, List<string> notes)
    {
        if (BridgeFor(document).TransferTo7(session) is not IFragmentDocument fragment)
        {
            return (Array.Empty<Api7SketchEntities.SketchDrawingObject>(),
                $"сеанс правки (тип {session.GetType().Name}) не переносится в API7 как IFragmentDocument: "
                + "состав эскиза перечислить нечем");
        }

        return Api7SketchEntities.ObjectsInSession(fragment, notes);
    }

    /// <summary>Refuses an edit whose result is not the composition that was asked for.</summary>
    /// <remarks>INVARIANT: the composition is READ BACK out of the model, never taken from the answers of
    /// the delete and draw calls. MEASURED: those answers said <c>succeeded</c> while two old arcs stayed
    /// in the sketch and the next extrusion failed with KOMPAS code 54.
    /// History: docs/decisions/adapter-sketch.md#sketch-replace</remarks>
    private void VerifySketchComposition(
        SketchTarget target,
        EditSketchCommand command,
        IReadOnlyList<SketchEntityKind> requested,
        List<string> notes)
    {
        var expected = SketchComposition.ExpectedReadBackKinds(requested);
        var (observed, readFailure) = ReadSketchComposition(target, expected.Count, notes);
        var mode = command.Mode.ToString().ToLowerInvariant();

        if (observed is null)
        {
            DropRememberedProfile(command.SketchRef);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Состав эскиза после {mode} не прочитан — {readFailure}. Перечитать его нечем, а "
                + "непроверенная правка успехом не объявляется.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["mode"] = mode,
                    ["failure"] = readFailure,
                    ["notes"] = notes,
                });
        }

        var verdict = SketchComposition.Verify(expected, observed);
        if (verdict.Matches)
        {
            return;
        }

        DropRememberedProfile(command.SketchRef);
        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            $"Состав эскиза после {mode} не совпал с запрошенным: {DescribeMismatch(verdict)}. Вызовы "
            + "удаления и рисования отвечали успехом, поэтому успех не выдаётся: расхождение измерено "
            + "перечитыванием эскиза.",
            RetryPolicy.AfterReconciliation,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["mode"] = mode,
                ["mismatch"] = verdict.ReasonCode,
                ["expected_kinds"] = expected,
                ["leftover_kinds"] = verdict.Leftover,
                ["missing_kinds"] = verdict.Missing,
                ["ignored_non_geometry"] = verdict.IgnoredNonGeometry,
                ["unreadable_kinds"] = verdict.UnreadableKinds,
                ["notes"] = notes,
            });
    }

    /// <summary>Kinds of every object the sketch holds after an edit, read back from the model.</summary>
    /// <remarks>The read stops once the sketch holds more than was asked for: one extra object is already
    /// a mismatch, and reading a whole five-thousand-object sketch to name it would cost more than the
    /// answer is worth.</remarks>
    private (IReadOnlyList<string?>? Kinds, string? Failure) ReadSketchComposition(
        SketchTarget target, int expectedCount, List<string> notes)
    {
        var bridge = BridgeFor(target.Document);
        var limit = Math.Max(CompositionReadFloor, expectedCount + 1);
        var (read, failure) = Api7SketchEntities.Read(bridge, target.Sketch, limit);
        if (read is null)
        {
            return (null, failure);
        }

        notes.Add($"состав после правки прочитан: объектов {read.Rows.Count}, предел перечисления {limit}");
        return (read.Rows.Select(row => row.Kind).ToList(), null);
    }

    /// <summary>A sketch whose model is not what was asked for has no profile worth remembering.</summary>
    private void DropRememberedProfile(string sketchRef)
    {
        _sketchProfiles.Remove(sketchRef);
        _sketchProfileBox.Remove(sketchRef);
    }

    private static string DescribeMismatch(SketchCompositionVerdict verdict) => verdict.ReasonCode switch
    {
        "kind_unreadable" => $"вид {verdict.UnreadableKinds} объектов прочитать не удалось, а «не "
            + "прочитано» — не «объекта нет»",
        "missing_objects" => $"в эскизе нет запрошенного: {string.Join(", ", verdict.Missing)}",
        _ => $"в эскизе осталось лишнее: {string.Join(", ", verdict.Leftover)}",
    };

    /// <summary>Which base plane a sketch sits on: from memory when the server chose it, otherwise read back
    /// out of the model.</summary>
    /// <remarks>A reopened document's sketch has no memory entry, so the read-back is the only source
    /// exactly where the memory was lost. An axis has no sign: this establishes "parallel to XY", not
    /// "faces +Z" (probe G left the sign unmeasured). The caller is the material-direction rule.
    /// History: docs/decisions/adapter-core.md#resolve-sketch-plane-base</remarks>
    private PlaneBase? ResolveSketchPlaneBase(string sketchRef, SketchTarget target)
    {
        if (_sketchPlaneBase.TryGetValue(sketchRef, out var remembered))
        {
            return remembered;
        }

        try
        {
            if (target.Definition.GetPlane() is not ksEntity plane)
            {
                return null;
            }

            return PlaneNormalAxis(plane) switch
            {
                2 => PlaneBase.Xy,
                1 => PlaneBase.Xz,
                0 => PlaneBase.Yz,
                _ => null,
            };
        }
        catch (COMException)
        {
            // An unreadable plane stays unknown, and the caller refuses with that reason rather
            // than assuming the most convenient one.
            return null;
        }
    }

    /// <summary>Refuses a sketch edit that destroyed a dependent body, instead of reporting it as applied.</summary>
    /// <remarks>Closes probe G's question Q-SKETCH-EDIT-ZERO. Measured in G.9: the vendor's return codes
    /// verify nothing — KOMPAS answers success to every call while the body disappears. Reported as
    /// <see cref="ErrorCodes.GeometryFailed"/> with <c>partialEffects: true</c>: the model really changed,
    /// and a general rollback is not claimed.
    /// History: docs/decisions/adapter-core.md#guard-dependent-body-survived</remarks>
    private void GuardDependentBodySurvived(DocumentEntry document, EditSketchCommand command, List<BodySnapshot> bodiesBefore)
    {
        var bodiesAfter = ReadBodySnapshots(document.PartNow());
        var volumeBefore = bodiesBefore.Sum(body => body.Volume ?? 0d);
        var volumeAfter = bodiesAfter.Sum(body => body.Volume ?? 0d);
        var presentBefore = bodiesBefore.Count(body => body.Volume is > 0d);

        // Only a body that existed and was measurable before can be "lost". A part with no solid
        // body yet (a sketch awaiting its first extrusion) has nothing to lose and is not refused.
        if (presentBefore == 0)
        {
            return;
        }

        var solidAfter = bodiesAfter.Count(body => body.Volume is > 0d);
        if (solidAfter > 0 && volumeAfter > 0d)
        {
            return;
        }

        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            $"Правка эскиза уничтожила зависимое тело: объём {volumeBefore:0.####} → {volumeAfter:0.####} мм³, " +
            $"тел с объёмом {presentBefore} → {solidAfter}. Профиль, вероятно, стал больше сечения, и КОМПАС " +
            "принял это без единого отказа — измерено пробой G.9. Ответы вызовов правки доказательством не " +
            "являются, поэтому успех не выдаётся: изменение на модели уже произошло, вернуть прежнее тело " +
            "адаптер не может.",
            RetryPolicy.AfterReconciliation,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["mode"] = command.Mode.ToString().ToLowerInvariant(),
                ["volume_before_mm3"] = volumeBefore,
                ["volume_after_mm3"] = volumeAfter,
                ["bodies_with_volume_before"] = presentBefore,
                ["bodies_with_volume_after"] = solidAfter,
                ["code"] = "dependent_body_destroyed",
            });
    }

    /// <summary>Whether two COM wrappers point at the same object. Used instead of a name comparison because
    /// probe F measured that names do not survive the API5↔API7 transition (a feature named "f-ch2" answers
    /// "Chamfer:1" through API7), so any identity built on a name is a latent defect.</summary>
    private static bool SameComObject(object left, object right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        var leftPointer = IntPtr.Zero;
        var rightPointer = IntPtr.Zero;
        try
        {
            leftPointer = Marshal.GetIUnknownForObject(left);
            rightPointer = Marshal.GetIUnknownForObject(right);
            return leftPointer == rightPointer;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
        finally
        {
            if (leftPointer != IntPtr.Zero)
            {
                Marshal.Release(leftPointer);
            }

            if (rightPointer != IntPtr.Zero)
            {
                Marshal.Release(rightPointer);
            }
        }
    }

    private static bool SafeEndSketchEdit(ksSketchDefinition definition)
    {
        try
        {
            return definition.EndEdit();
        }
        catch (COMException)
        {
            return false;
        }
    }

    private static string DrawSketchEntity(ksDocument2D editor, KompasObject application, SketchEntityDto entity)
    {
        switch (entity.Kind)
        {
            case SketchEntityKind.Line:
                editor.ksLineSeg(Point(entity.StartMm, 0), Point(entity.StartMm, 1), Point(entity.EndMm, 0), Point(entity.EndMm, 1), LineStyle);
                return "line";

            case SketchEntityKind.Point:
                // DOC: ksdocument2d_kspoint.html and pstyles.html (style 0 is the point symbol).
                if (editor.ksPoint(Point(entity.StartMm, 0), Point(entity.StartMm, 1), 0) == 0)
                {
                    throw new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        "ksDocument2D.ksPoint вернул 0: точка эскиза не создана.",
                        RetryPolicy.Never);
                }

                return "point";

            case SketchEntityKind.Circle:
                editor.ksCircle(Point(entity.CenterMm, 0), Point(entity.CenterMm, 1), Required(entity.RadiusMm, "radius_mm"), LineStyle);
                return "circle";

            case SketchEntityKind.Arc:
                // DOC: <c>ksdocument2d_ksarcbypoint.html</c> — a second route takes the centre, the radius
                // and the two end POINTS with an explicit direction (1 CCW, −1 CW). It is offered so a
                // caller holding two points of a real contour need not convert them to angles.
                if (entity.StartPointMm is { Count: 2 } arcStart && entity.EndPointMm is { Count: 2 } arcEnd)
                {
                    editor.ksArcByPoint(
                        Point(entity.CenterMm, 0),
                        Point(entity.CenterMm, 1),
                        Required(entity.RadiusMm, "radius_mm"),
                        arcStart[0],
                        arcStart[1],
                        arcEnd[0],
                        arcEnd[1],
                        entity.Clockwise == true ? (short)-1 : (short)1,
                        LineStyle);
                    return "arc";
                }

                // INVARIANT: the end angle is start_deg + sweep_deg WITH its sign, so a NEGATIVE sweep goes
                // to the other side of start_deg. History: docs/decisions/adapter-core.md#arc-sign
                var sweep = Required(entity.SweepDeg, "sweep_deg");
                var start = Required(entity.StartDeg, "start_deg");
                // INVARIANT: the kernel takes TWO angles and REFUSES when the end leaves [−360°, 360°],
                // though the schema allows [−720, 720]; angles are shifted by whole turns, order kept.
                // History: docs/decisions/adapter-core.md#arc-sign
                var (first, second) = ArcEndpoints(start, sweep);
                // DOC: <c>ksdocument2d_ksarcbyangle.html</c> — f1/f2 are the START and END angle, and
                // `direction` is 1 (counter-clockwise) or -1 (clockwise). The sign of the sweep picks the
                // direction; the kernel is never handed the undocumented 0.
                // History: docs/decisions/adapter-core.md#arc-direction-documented
                editor.ksArcByAngle(
                    Point(entity.CenterMm, 0),
                    Point(entity.CenterMm, 1),
                    Required(entity.RadiusMm, "radius_mm"),
                    first,
                    second,
                    sweep >= 0 ? (short)1 : (short)-1,
                    LineStyle);
                return "arc";

            case SketchEntityKind.Rectangle:
                return DrawRectangle(editor, entity);

            case SketchEntityKind.Polyline:
                return DrawPolyline(editor, application, entity);

            case SketchEntityKind.Spline:
                return DrawSpline(editor, application, entity);

            default:
                throw new KompasContractException(ErrorCodes.InvalidArgument, $"Примитив {entity.Kind} не поддерживается.");
        }
    }

    private const int LineStyle = 1;

    private static string DrawRectangle(ksDocument2D editor, SketchEntityDto entity)
    {
        // INVARIANT: start_mm is the lower-left corner and center_mm is the rectangle's centre.
        // History: docs/decisions/adapter-sketch.md#rectangle-center
        var corner = SketchRectangle.Corner(entity)
            ?? throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Прямоугольник требует ровно один из start_mm и center_mm.");
        var x0 = corner.X;
        var y0 = corner.Y;
        var x1 = x0 + Required(entity.WidthMm, "width_mm");
        var y1 = y0 + Required(entity.HeightMm, "height_mm");
        editor.ksLineSeg(x0, y0, x1, y0, LineStyle);
        editor.ksLineSeg(x1, y0, x1, y1, LineStyle);
        editor.ksLineSeg(x1, y1, x0, y1, LineStyle);
        editor.ksLineSeg(x0, y1, x0, y0, LineStyle);
        return "rectangle";
    }

    /// <summary>One native polyline object, not N segments.</summary>
    /// <remarks>
    /// DOC: <c>ksdocument2d_kspolylinebyparam.html</c> — <c>ksPolylineByParam(ksPolylineParam)</c>
    /// returns a pointer to the polyline, 0 on failure; <c>kspolylineparam_props.html</c> declares
    /// <c>closed</c> and <c>style</c>, and <c>kspolylineparam_methods.html</c> takes the vertices as a
    /// <c>POINT_ARR</c> dynamic array of <c>ksMathPointParam</c> («Типы динамических массивов»,
    /// <c>ksdmtypes.html</c>). The closure is therefore the block's own <c>closed</c> flag, NOT a
    /// repeated vertex: <c>ksdocument2d_kspolyline.html</c> has no closure parameter at all, and no page
    /// declares a repeated vertex to mean closure.
    /// INVARIANT: a kernel answer of 0 is a NAMED refusal, never a quiet fall back to segments — a
    /// fallback would make "drawn natively" indistinguishable from "drawn as before".
    /// History: docs/decisions/adapter-sketch.md#native-polyline
    /// </remarks>
    private static string DrawPolyline(ksDocument2D editor, KompasObject application, SketchEntityDto entity)
    {
        if (entity.PointsMm is not { Count: >= 2 } points)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "points_mm должен содержать минимум две точки.");
        }

        var param = application.GetParamStruct(KompasStructTypes.PolylineParam) as ksPolylineParam
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "KompasObject.GetParamStruct(ko_PolylineParam) не вернул ksPolylineParam: нативную "
                + "ломаную этим маршрутом построить нельзя, а раскладка на отрезки под её видом "
                + "запрещена.",
                RetryPolicy.Never);

        param.Init();

        var array = application.GetDynamicArray(KompasDynamicArrayTypes.PointArr) as ksDynamicArray
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "KompasObject.GetDynamicArray(POINT_ARR) не вернул ksDynamicArray: вершины ломаной "
                + "передать нечем.",
                RetryPolicy.Never);

        foreach (var vertex in points)
        {
            var node = application.GetParamStruct(KompasStructTypes.MathPointParam) as ksMathPointParam
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "KompasObject.GetParamStruct(ko_MathPointParam) не вернул ksMathPointParam: "
                    + "вершину ломаной задать нечем.",
                    RetryPolicy.Never);
            node.Init();
            node.x = vertex[0];
            node.y = vertex[1];
            // index -1 appends (ksdynamicarray_ksaddarrayitem.html).
            array.ksAddArrayItem(-1, node);
        }

        param.SetpMathPoint(array);
        param.closed = entity.Closed == true;
        param.style = LineStyle;

        var handle = editor.ksPolylineByParam(param);
        if (handle == 0)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"ksPolylineByParam вернул 0: ломаная из {points.Count} вершин "
                + $"(замкнутость {entity.Closed == true}) не создана. Раскладки на отрезки под видом "
                + "нативной ломаной не делается: это был бы молчаливый откат.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["vertices"] = points.Count,
                    ["closed"] = entity.Closed == true,
                    ["route"] = "ksPolylineByParam(ksPolylineParam.closed)",
                });
        }

        return NativePolylineKind;
    }

    /// <summary>One native Bezier curve through the given vertices.</summary>
    /// <remarks>
    /// DOC: <c>ksdocument2d_ksbezier.html</c> — <c>ksBezier(closed, style)</c>, «Кривая Безье -
    /// составной объект»; nodes come from <c>ksBezierPoint</c> (<c>ksdocument2d_ksbezierpoint.html</c>,
    /// block <c>ksBezierPointParam</c>), and <c>ksEndObj</c> returns the pointer. The node block is
    /// initialised by its own documented <c>Init()</c> and only <c>x</c>, <c>y</c> are written, so the
    /// tangents are the kernel's own.
    /// WHY BEZIER AND NOT NURBS: the contract names the points «вершины» — the points the curve passes
    /// through — and MEASURED, only the Bezier route does that: <c>ksNurbs</c> treats the same nodes as
    /// POLES, so its closed curve lies inside them and misses the analytic circle by percent, not by
    /// the fraction of a percent the acceptance allows. The figures are in the decision note.
    /// INVARIANT: a 0 from either call is a NAMED refusal, never a silent substitution of the other route.
    /// History: docs/decisions/adapter-sketch.md#sketch-spline
    /// </remarks>
    private static string DrawSpline(ksDocument2D editor, KompasObject application, SketchEntityDto entity)
    {
        if (entity.PointsMm is not { Count: >= 2 } points)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "points_mm должен содержать минимум две вершины сплайна.");
        }

        var started = editor.ksBezier(entity.Closed == true ? (short)1 : (short)0, LineStyle);
        if (started == 0)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"ksBezier(closed={entity.Closed == true}) вернул 0: описание кривой не начато.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["route"] = "ksBezier" });
        }

        foreach (var vertex in points)
        {
            var node = application.GetParamStruct(KompasStructTypes.BezierPointParam) as ksBezierPointParam
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "KompasObject.GetParamStruct(ko_BezierPointParam) не вернул ksBezierPointParam: "
                    + "узел кривой задать нечем.",
                    RetryPolicy.Never);
            node.Init();
            node.x = vertex[0];
            node.y = vertex[1];
            if (editor.ksBezierPoint(node) == 0)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    $"ksBezierPoint отказал на вершине ({vertex[0]}, {vertex[1]}): описание кривой "
                    + "неполно.",
                    RetryPolicy.AfterReconciliation,
                    partialEffects: true);
            }
        }

        var handle = editor.ksEndObj();
        if (handle == 0)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"ksEndObj вернул 0 после {points.Count} узлов: сплайн не создан.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["vertices"] = points.Count,
                    ["route"] = "ksBezier → ksBezierPoint → ksEndObj",
                });
        }

        return "spline";
    }

    /// <summary>The kind string the edit answer uses for a polyline drawn as ONE native object.</summary>
    private const string NativePolylineKind = "polyline_native";

    public FinishSketchResult FinishSketch(FinishSketchCommand command)
    {
        var target = RequireSketch(command.SketchRef);
        BumpRevision(target.Document, "sketch.finish");

        // INVARIANT: what the server read about the input is published AS the server's reading, never as
        // the kernel's confirmation — `profile_closed_confirmed` stays false, because ksSketchDefinition
        // exposes no profile or loop count in this interop version. A failed check is NOT a refusal: the
        // server does not reject the caller's contour, the extrusion does (the kernel is the judge).
        // History: docs/decisions/adapter-sketch.md#finish-sketch-input-check
        var (check, reason) = DescribeProfileInput(command.SketchRef);
        var warnings = new List<string>();
        if (check == SketchInputCheck.Failed && command.RequireClosedProfile)
        {
            // FIRST line, deliberately: a caller that reads one warning must read this one.
            warnings.Add(
                "Требование замкнутости не подтверждено анализом сервера: " + reason
                + " Это анализ ВХОДА сервером, а не ответ ядра — замкнутость ядром не подтверждалась, "
                + "и выдавливание всё равно покажет настоящий отказ.");
        }

        return new FinishSketchResult(
            ProfileClosedConfirmed: false,
            new[]
            {
                "profile_closedness_not_verified — замкнутость профиля проверяется только выдавливанием",
            },
            ProfileInputCheck: check,
            ProfileInputReason: reason,
            Warnings: warnings);
    }

    /// <summary>What the server's own reading of the sketch's accumulated profile says about the INPUT, and
    /// the reason in words when it is not consistent. INVARIANT: an unrecorded profile is
    /// <see cref="SketchInputCheck.NotAvailable"/> with the reason said out loud — the server never guesses
    /// about a contour it did not draw.
    /// History: docs/decisions/adapter-sketch.md#finish-sketch-input-check</summary>
    private (SketchInputCheck Check, string? Reason) DescribeProfileInput(string sketchRef)
    {
        if (!_sketchProfiles.TryGetValue(sketchRef, out var profile))
        {
            return (SketchInputCheck.NotAvailable,
                "профиль эскиза этим сеансом не записан — анализировать нечего: эскиз нарисован другим "
                + "клиентом или документ переоткрыт, а перечислять объекты эскиза API5 не умеет");
        }

        var outcome = profile.Outcome;
        return outcome.State switch
        {
            ProfileInputState.Consistent => (SketchInputCheck.Passed, null),
            ProfileInputState.Defect => (SketchInputCheck.Failed, outcome.UnavailableReason),
            _ => (SketchInputCheck.NotAvailable, outcome.UnavailableReason),
        };
    }

    private SketchTarget RequireSketch(string sketchRef)
    {
        if (!References.TryGet(sketchRef, out var stored) || stored is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Эскиз '{sketchRef}' не найден в реестре ссылок.",
                RetryPolicy.ReacquireContext);
        }

        var document = RequireDocument(stored.DocumentId);
        if (stored.Revision != document.Revision)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Эскиз выпущен для ревизии {stored.Revision}, у документа уже {document.Revision}.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["reference_revision"] = stored.Revision,
                    ["current_revision"] = document.Revision,
                });
        }

        if (stored.Payload is not ksEntity sketch)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{sketchRef}' указывает не на эскиз (kind={stored.Kind}).",
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (sketch.GetDefinition() is not ksSketchDefinition definition)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "GetDefinition эскиза не вернул ksSketchDefinition.",
                RetryPolicy.ReacquireContext);
        }

        return new SketchTarget(document, sketch, definition);
    }

    private sealed record SketchTarget(DocumentEntry Document, ksEntity Sketch, ksSketchDefinition Definition);

    // ---------------------------------------------------------------------------------------------
    // Features
    // ---------------------------------------------------------------------------------------------

    public ExtrudeResult Extrude(ExtrudeCommand command)
    {
        var target = RequireSketch(command.SketchRef);
        var document = target.Document;
        var operationName = command.Operation.ToString().ToLowerInvariant();

        // The ordinal of this extrusion inside the session, taken before anything is touched: it is one of
        // the two numbers that tell a refusal early in a fresh session from one deep into a long run, and
        // it has to be the ordinal of the ATTEMPT, not of the successes.
        // History: docs/decisions/adapter-features.md#create-false-snapshot
        var ordinal = ++_extrudeOrdinal;

        // <c>base</c> creates the first body, so a target sent with it names nothing. The Host refuses the
        // pair before COM; repeated here because a hand-built IPC frame bypasses the Host's rule table, and
        // accepting the field only to ignore it would claim a target had been honoured.
        if (TargetBodyGuard.TargetBodyRefusedForOperation(operationName, command.TargetBodyRef is not null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Операция {operationName} не может указывать target_body_ref: базовое выдавливание создаёт первое тело, цели для выбора у него нет.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["operation"] = operationName,
                    ["target_body_ref"] = command.TargetBodyRef,
                });
        }

        if (command.Operation != ExtrudeOperation.Base && command.TargetBodyRef is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Операция {command.Operation} обязана указывать target_body_ref — иначе неизвестно, к какому телу добавлять или из какого вырезать.",
                details: new Dictionary<string, object?> { ["operation"] = command.Operation.ToString() });
        }

        var entityType = command.Operation switch
        {
            ExtrudeOperation.Base => KompasObjectTypes.BaseExtrusion,
            ExtrudeOperation.Boss => KompasObjectTypes.BossExtrusion,
            ExtrudeOperation.Cut => KompasObjectTypes.CutExtrusion,
            _ => throw new KompasContractException(ErrorCodes.InvalidArgument, "Неизвестная операция выдавливания."),
        };

        // Per-body state is captured BEFORE anything is touched and again after the rebuild: probe P2.6
        // measured that a declaration contradicting the profile leaves SetSketch, Create and RebuildDocument
        // all answering true while no body changes volume. A return code proves nothing; only the snapshots do.
        var part = document.PartNow();
        var bodiesBefore = ReadBodySnapshots(part);

        var bodyTarget = command.TargetBodyRef is null
            ? null
            : ResolveBodyTarget(document, part, command.TargetBodyRef, bodiesBefore);

        // Necessary-not-sufficient: agreement of two bounding boxes is not geometric containment. A
        // disagreement is still worth refusing on, because it is exactly the configuration KOMPAS swallows.
        var agreement = TargetBodyGuard.ProfileMayAffectBody(
            _sketchProfileBox.TryGetValue(command.SketchRef, out var profileBox) ? profileBox : null,
            _sketchPlaneBase.TryGetValue(command.SketchRef, out var planeBase) ? planeBase : null,
            bodyTarget?.Snapshot.Min,
            bodyTarget?.Snapshot.Max);

        if (agreement == false && bodyTarget is not null)
        {
            var drawnBox = _sketchProfileBox.TryGetValue(command.SketchRef, out var drawn)
                ? drawn.ToString()
                : "<нет>";
            var targetBox = $"[{Range(bodyTarget.Snapshot.Min)}|{Range(bodyTarget.Snapshot.Max)}]";
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Заявленное тело не может быть тем, под которым лежит контур: габарит тела {bodyTarget.Index} " +
                $"{targetBox} не пересекается с областью нарисованного профиля {drawnBox} по осям плоскости эскиза. " +
                "Контур вне заявленного тела — это тот случай, когда КОМПАС возвращает Create=true и не меняет ни одного тела, " +
                "поэтому отказ сделан до мутации.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target_body_ref"] = command.TargetBodyRef,
                    ["target_body_index"] = bodyTarget.Index,
                    ["target_body_gabarit"] = targetBox,
                    ["profile_box_sketch_mm"] = drawnBox,
                    ["code"] = "target_body_contradicts_profile",
                    ["check"] = "bbox_in_plane_axes_only — сверка габаритов по двум осям плоскости, а не вхождение контура в материал",
                });
        }

        // The side may be asked for in PART coordinates instead of KOMPAS's own word, because the two families
        // point opposite ways and a caller who does not know the rule would cut the wrong way without the
        // kernel complaining. Resolved BEFORE the feature exists, so a refusal moves no revision.
        var resolved = ResolveDirection(command, target.Definition);

        var feature = (ksEntity)document.PartNow().NewEntity(KompasObjectTypes.Of(entityType));
        var definition = feature.GetDefinition();

        // SetSideParam(side1, type, depth, draftValue, draftOutward): second arg is the end-condition type,
        // third is depth; directionType selects along/against/both. MEASURED: directionType 0 dtNormal -> +z,
        // 1 dtReverse -> -z, 2 dtBoth -> both sides. A direction away from the body is NOT an error — KOMPAS
        // creates the feature and changes nothing (Host: NO_GEOMETRY_CHANGE).
        // History: docs/decisions/adapter-core.md#extrude-direction-semantics
        var direction = DirectionCode(resolved.Direction);

        var selector = new List<string>();
        var configured = definition switch
        {
            ksBaseExtrusionDefinition baseExtrusion => ConfigureBase(baseExtrusion, target.Sketch, direction, command, document),
            ksBossExtrusionDefinition boss => ConfigureBoss(boss, target.Sketch, direction, command, bodyTarget, selector, document),
            ksCutExtrusionDefinition cut => ConfigureCut(cut, target.Sketch, direction, command, bodyTarget, selector, document),
            _ => throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Определение выдавливания вернуло неожиданный интерфейс: {definition?.GetType().Name ?? "null"}.",
                RetryPolicy.ReacquireContext,
                partialEffects: true),
        };

        if (!configured)
        {
            ComApartment.Release(feature);
            throw Refused("configuration", command);
        }

        // A base extrusion is created under the factory number 24 but appears in the tree as type 25;
        // its factory object is not the tree object (probe feature-ref-identity). Keep the tree before
        // the creation so the new tree element can be found by identity, never by name or ordinal.
        var beforeBaseTree = command.Operation == ExtrudeOperation.Base
            ? TreeFeatureIdentities(document, KompasObjectTypes.BossExtrusion)
            : null;

        // The documented reason route is cleared BEFORE the call, so the code read after a refusal is this
        // call's own and not a stale one from an earlier operation.
        ClearKompasResult(document);
        if (!feature.Create())
        {
            var failure = ReadKompasFailure(document);
            var snapshot = ObserveRefusedCreate(
                document, command, operationName, direction, ordinal,
                failure.ResultCode, failure.ResultText, failure.ResultUnavailable);
            ComApartment.Release(feature);
            var details = new Dictionary<string, object?>
            {
                [FeatureCreateFailure.DetailKey] = FeatureCreateFailure.Snapshot(snapshot),
            };
            AddKompasErrorFields(details, failure);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Entity.Create() выдавливания вернул false: признак не появился. "
                + RefusalReason(failure.ResultCode, failure.ResultText, failure.ResultUnavailable)
                + " Состояние документа, эскиза и сеанса на момент отказа — в details."
                + FeatureCreateFailure.DetailKey + ".",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: details);
        }

        SettleAfterMutation(document);
        BumpRevision(document, "extrude");

        var bodiesAfter = ReadBodySnapshots(document.PartNow());
        var bodyCount = bodiesAfter.Count;

        // The declaration survives only if a freshly obtained definition object reports it: reading it back
        // through the same RCW cannot distinguish "the document stored it" from "the wrapper kept my value".
        int? chooseTypeReadBack = null;
        if (bodyTarget is not null)
        {
            try
            {
                chooseTypeReadBack = definition switch
                {
                    ksCutExtrusionDefinition => (feature.GetDefinition() as ksCutExtrusionDefinition)?.chooseType,
                    ksBossExtrusionDefinition => (feature.GetDefinition() as ksBossExtrusionDefinition)?.chooseType,
                    _ => null,
                };
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                chooseTypeReadBack = null;
            }
        }

        var changes = CompareBodySnapshots(bodiesBefore, bodiesAfter);

        // The feature is in the tree from here on, so a failure below can still NAME it: "the feature was
        // created but changed nothing" is only actionable if the caller can delete it in one call.
        var featurePayload = feature;
        if (beforeBaseTree is not null
            && FindNewTreeFeature(document, KompasObjectTypes.BossExtrusion, beforeBaseTree) is { } baseTree)
        {
            featurePayload = baseTree;
        }

        var featureReference = ReferenceForObject("feature", document, featurePayload);

        // The feature's OWN state decides, not the fact that Create() answered true: KOMPAS can leave the
        // feature in the tree carrying a kernel error. The reference is registered above, so the refusal
        // hands the client the feature that stayed in the tree. The error as READ travels on: a refusal
        // that rests on a measured no-change names it too, and 0 says the kernel set none.
        // History: docs/decisions/adapter-features.md#feature-error-refusal
        var featureError = RequireNoFeatureError(document, feature, featureReference.Id, "Выдавливание");

        // THREE DIFFERENT QUANTITIES that used to be one number (defect EXTRUDE-VOLUME-DELTA-ON-MULTIBODY):
        // (a) the SUM of all document bodies; (b) the volume of the body the operation concerns; (c) the
        // MATERIAL ADDED by this feature — the only quantity comparable with `profile_area × depth`. The sum
        // is also not the union.
        // History: docs/decisions/adapter-core.md#extrude-three-quantities
        var documentVolumeBefore = SumVolumesOrNull(bodiesBefore);
        var documentVolumeAfter = SumVolumesOrNull(bodiesAfter);

        // Which body the numbers are about: the declared target when there is one. For a base
        // extrusion there is no target — the feature is expected to bring a NEW body — so the delta
        // is that body's own volume, a reading rather than a subtraction from an assumed zero.
        var affectedAfter = bodyTarget is null ? null : changes.MatchedOf(bodyTarget.Index);
        var attribution = new List<NamedCheck>();

        // ONE rule for "how much material did this feature move", used for the answer AND for the re-read
        // of a declared expectation: were they separate, the re-read would judge a different quantity than
        // the first read. `sink` receives the attribution check; a re-read passes null, because that check
        // belongs to the answer and not to a repeat measurement.
        (double? Delta, string Basis) MeasureDelta(BodyComparison snapshotChanges, List<NamedCheck>? sink)
        {
            if (bodyTarget is not null)
            {
                var volumeBefore = bodyTarget.Snapshot.Volume;
                var volumeAfter = snapshotChanges.MatchedOf(bodyTarget.Index)?.Volume;
                double? delta = volumeBefore is double low && volumeAfter is double high
                    ? (command.Operation == ExtrudeOperation.Cut ? low - high : high - low)
                    : null;
                return (delta, $"target_body_{bodyTarget.Index}");
            }

            // The "before" and "after" of the delta are measured document sums; no number here is invented.
            // Where the material went: into exactly one body, and that body must be named — one correct sum
            // is not enough, since an error in one body can be balanced by an error in another. Both a new
            // body and a changed existing one are accepted.
            var created = snapshotChanges.NewBodies;
            var priorMoved = bodiesBefore
                .Where(s => VolumeMoved(snapshotChanges.DeltaOf(s.Index), s.Volume))
                .Select(s => s.Index)
                .ToArray();

            if (created.Count == 1 && priorMoved.Length == 0)
            {
                sink?.Add(new NamedCheck(
                    "body_change_attribution",
                    created[0].Volume is not null,
                    Observed: $"новое тело {created[0].Index}: V={Range(created[0].Volume)}; "
                              + $"прежних тел {bodiesBefore.Count}, изменилось 0",
                    Expected: "изменилось ровно одно тело — новое"));
                return (created[0].Volume, "new_body_volume");
            }

            if (created.Count == 0 && priorMoved.Length == 1)
            {
                var index = priorMoved[0];
                var delta = snapshotChanges.DeltaOf(index);
                sink?.Add(new NamedCheck(
                    "body_change_attribution",
                    delta is not null,
                    Observed: $"новых тел 0; тело {index} изменилось на {Range(delta)}",
                    Expected: "изменилось ровно одно тело — новое"));
                return (delta, $"existing_body_{index}_delta");
            }

            sink?.Add(new NamedCheck(
                "body_change_attribution",
                false,
                Observed: $"новых тел {created.Count}"
                          + (created.Count == 0
                              ? string.Empty
                              : $" [{string.Join("; ", created.Select(b => $"тел{b.Index} V={Range(b.Volume)}"))}]")
                          + $"; прежних тел изменилось {priorMoved.Length}"
                          + (priorMoved.Length == 0
                              ? string.Empty
                              : $" [{string.Join(", ", priorMoved.Select(i => $"тел{i}"))}]"),
                Expected: "изменилось ровно одно тело — новое"));
            return (null, "not_attributable");
        }

        var (measuredDelta, measuredBasis) = MeasureDelta(changes, attribution);

        // The analytic figure = the area of the region the drawn profile encloses (a contour inside another
        // is a hole) × depth. It is an UPPER BOUND of the material the feature can move, not its exact
        // value: an overlapping boss adds less, a cut through a cavity removes less.
        // INVARIANT: an expectation that CANNOT be computed yields NO expected_basis / volume_delta check
        // with passed=false; its reason goes to unverified_aspects. "Not confirmed" and "checked and did not
        // match" are different states.
        // History: docs/decisions/adapter-core.md#extrude-self-check
        // History: docs/decisions/adapter-core.md#volume-bound
        double? upperBound = null;
        string? boundBasis = null;
        string? expectedUnavailable = null;
        var profileOutcome = _sketchProfiles.TryGetValue(command.SketchRef, out var profile)
            ? profile.Outcome
            : null;
        if (profileOutcome is null)
        {
            expectedUnavailable = "expected_volume_not_computable — профиль эскиза не записан этим "
                + "сеансом (ссылки нет в реестре профилей), поэтому ожидаемый объём посчитать не из чего";
        }
        else if (profileOutcome.AreaMm2 is not double profileAreaMm2 || profileAreaMm2 <= 0d)
        {
            // The reason the region is unknown travels with it: "not computable" alone told the caller
            // nothing about which primitive or which relation defeated the analytic area.
            expectedUnavailable = "expected_volume_not_computable — площадь нарисованного профиля "
                + "аналитически не вычислена: "
                + (profileOutcome.UnavailableReason ?? "причина не названа");
        }
        else if (command.EndCondition == ExtrudeEndCondition.Through)
        {
            // Through mode has no caller-supplied depth, so the traversed material is taken from the body
            // itself: its extent along the sketch normal. That is a property of the model, not a guess,
            // and it fails loudly when the profile is not centred in the material. "The body itself" means
            // the resolved target body, not whatever GetMainBody returns in a multi-body part.
            if (ThroughExtentMm(document, target.Sketch, bodyTarget?.Body) is double extentMm)
            {
                upperBound = profileAreaMm2 * extentMm;
                boundBasis = $"profile_area_x_body_extent_{extentMm:0.####}mm";
            }
            else
            {
                expectedUnavailable = "expected_volume_not_computable — протяжённость тела вдоль "
                    + "нормали эскиза не прочитана, поэтому проходимый материал не посчитан";
            }
        }
        else
        {
            // INVARIANT: direction=symmetric lays the same depth on BOTH sides (two SetSideParam calls in
            // ConfigureBase/Boss/Cut), so the swept prism is area × depth × 2. A one-sided figure judged a
            // correct symmetric cut as material from nowhere (measured: 9,5448 removed against 4,8099).
            upperBound = VolumeBound.PrismMm3(profileAreaMm2, DepthOf(command), resolved.Direction);
            boundBasis = resolved.Direction == ExtrudeDirection.Symmetric
                ? "profile_area_x_depth_x2_symmetric"
                : "profile_area_x_depth";
        }

        var checks = new List<NamedCheck>
        {
            new("feature_created", true, Expected: "признак создан"),
            new("body_present", bodyCount >= 1, Observed: bodyCount.ToString(System.Globalization.CultureInfo.InvariantCulture), Expected: "тело в модели присутствует"),
        };

        if (boundBasis is not null)
        {
            // Emitted ONLY when the analytic figure exists: a check with passed=false here said "the basis
            // is wrong" where the truth was "there is no basis to state". The basis names where the figure
            // comes from; in the equality case that figure IS the exact expectation.
            checks.Add(new NamedCheck("expected_basis", boundBasis is not null, Observed: boundBasis, Expected: "основание ожидаемого объёма названо"));
        }

        // Reported always, gated only for a boss. A cut may divide one body into two (a through slot
        // across a plate does exactly that), so counting bodies is evidence to show there, not a
        // condition. A boss has no such excuse: the caller named the body to grow, and an extra body
        // means material went elsewhere (probe P2.6, choose type left at ksNewBody).
        checks.Add(new NamedCheck(
            "body_count",
            command.Operation switch
            {
                ExtrudeOperation.Boss => bodiesBefore.Count == bodyCount,
                _ => bodyCount >= 1,
            },
            Observed: $"{bodiesBefore.Count}→{bodyCount}", Expected: command.Operation == ExtrudeOperation.Boss ? "число тел не изменилось" : "в модели есть хотя бы одно тело"));

        checks.AddRange(attribution);

        // INVARIANT: the prism is an UPPER BOUND of the material this feature moved, so a gain inside it is
        // NOT a failed check — an overlapping boss adds less than the prism and a cut through a cavity
        // removes less, and neither is a defect. INVARIANT: the bound still judges what it can — a gain
        // above the prism, a zero gain and a gain of the wrong sign stay failures, so extra material and a
        // no-op are still caught.
        // History: docs/decisions/adapter-core.md#volume-bound
        var geometryConfirmed = false;
        string? expectedNotComputed = null;
        var volumeDeltaFailed = false;
        var bound = VolumeBound.Evaluate(measuredDelta, upperBound,
            VolumeBound.PrismWords(resolved.Direction));
        switch (bound.Verdict)
        {
            case VolumeBoundVerdict.Confirmed:
                geometryConfirmed = true;
                // `passed` is the rule's verdict — the comparison of the measured delta with the bound.
                checks.Add(new NamedCheck("volume_delta",
                    bound.Verdict == VolumeBoundVerdict.Confirmed,
                    Observed: Mm3(bound.MeasuredMm3), Expected: Mm3(bound.BoundMm3)));
                break;

            case VolumeBoundVerdict.WithinBound:
                // The bound check is the only claim the measurement supports; the exact figure is unknown.
                checks.Add(new NamedCheck("volume_upper_bound",
                    bound.Verdict == VolumeBoundVerdict.WithinBound,
                    Observed: Mm3(bound.MeasuredMm3), Expected: "≤ " + Mm3(bound.BoundMm3)));
                expectedNotComputed = bound.Reason;
                break;

            case VolumeBoundVerdict.OutsideBound:
                volumeDeltaFailed = true;
                checks.Add(new NamedCheck("volume_delta", false,
                    Observed: Mm3(bound.MeasuredMm3), Expected: Mm3(bound.BoundMm3)));
                break;

            case VolumeBoundVerdict.Unread:
                // An unread delta is "not confirmed", not zero: zero would pass off the unverified as measured.
                volumeDeltaFailed = true;
                checks.Add(new NamedCheck("volume_delta", false,
                    Observed: measuredBasis == "not_attributable" ? "no_single_body_changed" : "no_delta_reading",
                    Expected: Mm3(bound.BoundMm3)));
                break;
        }

        // Attribution is required exactly where it was computed: base has no target, and without it "a delta
        // of 1000" could come from any body in the document. For boss/cut the addressing is carried by
        // selector_choose_type / target_body_affected / nontarget_bodies_unchanged below.
        geometryConfirmed &= attribution.All(c => c.Passed);

        // The client's OWN expectation is judged separately from the prism, and the bound rule does NOT
        // weaken it: a declared expectation is the exact figure the caller holds the feature to. INVARIANT:
        // a declared expectation that did not hold is a FAILED CHECK, a warning and a lowered level — never
        // a refusal, because the model may read one operation behind.
        // History: docs/decisions/adapter-core.md#declared-expectation-rule
        // History: docs/decisions/adapter-core.md#volume-bound
        var declared = DeclaredExpectation.Evaluate(
            command.ExpectedVolumeDeltaMm3, measuredDelta, ReReadMeasuredDelta);
        if (declared.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "expected_volume_delta", declared);
            geometryConfirmed |= declared.IsConfirmed;
        }

        // The re-read repeats the MEASUREMENT by the same rule as the first read — the "before" side is a
        // pre-operation number and is not re-read — so a stale read does not become a false mismatch.
        double? ReReadMeasuredDelta() =>
            MeasureDelta(CompareBodySnapshots(bodiesBefore, ReadBodySnapshots(document.PartNow())), null).Delta;

        var unverified = new List<string>();
        if (expectedUnavailable is not null)
        {
            // Named BEFORE the other aspects: this is why the feature is not geometry_checked, and it is
            // a statement about the expectation, not about the geometry that was built.
            unverified.Add(expectedUnavailable);
        }

        if (expectedNotComputed is not null && !declared.IsDeclared)
        {
            // The prism is only an upper bound here, so the exact figure is unknown — named, not hidden.
            // With a client-declared expectation the exact figure IS known and that check judges it instead.
            unverified.Add(expectedNotComputed);
        }

        if (declared.IsNotConfirmed || declared.IsUnverifiable)
        {
            // FIRST among the gaps, as at every other call site: this is the expectation the CALLER asked
            // for, and the reason the level was capped. "We could not compare" is a gap, never a mismatch.
            unverified.Insert(0, declared.IsNotConfirmed
                ? DeclaredExpectation.NotConfirmedReason("приращение объёма выдавливания", declared)
                : DeclaredExpectation.UnverifiableReason("приращение объёма выдавливания", declared));
        }

        if (bodyTarget is not null)
        {
            // The declaration is worth anything only if the kernel consults the body list it was offered:
            // chooseType=2 consults parts only and changed nothing in P2.6 even though Create returned true.
            // So the read-back is a check, and a failed one rules out geometry_checked.
            var selectorDeclared = chooseTypeReadBack == KompasChoose.Bodies;
            checks.Add(new NamedCheck(
                "selector_choose_type",
                selectorDeclared,
                Observed: $"{Range(chooseTypeReadBack)} (Add: {string.Join("; ", selector)})".Trim(),
                Expected: KompasChoose.Bodies.ToString()));
            geometryConfirmed &= selectorDeclared;

            var targetDelta = changes.DeltaOf(bodyTarget.Index);
            var targetBoxMoved = changes.BoxChangedOf(bodyTarget.Index);
            var targetTopologyMoved = changes.TopologyChangedOf(bodyTarget.Index);
            // "The body was affected" is a statement about the KERNEL, not about a coarse threshold: a
            // feature may add 9e-4 mm³, far below any "meaningful" floor, and the body HAS changed. Volume
            // beyond the measured noise, a moved gabarit or a changed face count all count — a body can shift
            // without its volume changing (a boolean `intersect`), and topology can change with both intact.
            var movedAsExpected = BodyChangePolicy.Changed(
                targetDelta, bodyTarget.Snapshot.Volume, targetBoxMoved, targetTopologyMoved);
            checks.Add(new NamedCheck(
                "target_body_affected",
                movedAsExpected,
                Observed: $"тело {bodyTarget.Index}: {Range(bodyTarget.Snapshot.Volume)} → {Range(affectedAfter?.Volume)}, "
                          + $"ΔV(после−до)={Range(targetDelta)}, габарит изменился={targetBoxMoved}, "
                          + $"граней {Range(bodyTarget.Snapshot.FaceCount)} → {Range(affectedAfter?.FaceCount)}, "
                          + $"порог шума={BodyChangePolicy.VolumeNoiseMm3:0.#####e+0} мм³",
                Expected: "|ΔV| > шума измерения ИЛИ сдвинулся габарит ИЛИ изменилась топология"));
            geometryConfirmed &= movedAsExpected;

            var others = changes.UnchangedViolations(exceptIndex: bodyTarget.Index);
            checks.Add(new NamedCheck(
                "nontarget_bodies_unchanged",
                others.Count == 0,
                Observed: others.Count == 0
                    ? $"остальные {Math.Max(0, changes.Rows.Count - 1)} тел не изменились"
                    : string.Join("; ", others),
                Expected: "ΔV = 0 вне заявленного тела"));
            geometryConfirmed &= others.Count == 0;

            // INVARIANT: a no-op is not a result: KOMPAS reports no error when a declaration
            // contradicts where the profile lies, so Create/RebuildDocument say true while no body
            // changes; only an explicit failure keeps that from being read as success, and an
            // unreadable volume is not a measured no-op.
            // INVARIANT: "no change" means volume, gabarit AND face count stayed within their noise -
            // a small but real feature (9e-4 mm³) is NOT a no-op, and the feature's OWN error is
            // decided BEFORE this measurement, so a no-op and a broken feature differ in code.
            // History: docs/decisions/adapter-features.md#feature-error-refusal
            if (!movedAsExpected)
            {
                // For a one-sided extrusion that changed nothing, name WHERE the operation went and whether
                // the body lies wholly on the other side of the sketch plane — a checkable fact about the
                // gabarit. The operation is NOT repeated with the other direction automatically: that is a
                // behaviour change and no customer decision covers it.
                var noChange = BuildNoChangeHint(command, target, bodyTarget, resolved.Direction);
                var sideLine = noChange.BodyLiesOpposite == true
                    ? $" Операция ушла в сторону, где у тела нет материала: запрошенное направление "
                        + $"{noChange.RequestedDirection} снимает/добавляет материал в сторону "
                        + $"{noChange.AttemptedToward}, а габарит тела лежит целиком в стороне {noChange.BodySide}. "
                        + $"Для работы по телу задайте direction: {noChange.OppositeDirection}."
                    : noChange.AttemptedToward is not null
                        ? $" Операция идёт в сторону {noChange.AttemptedToward} (по правилу нормали эскиза); "
                            + "лежит ли тело целиком по другую сторону плоскости — не проверено."
                        : string.Empty;
                var noChangeDetails = new Dictionary<string, object?>
                {
                    ["target_body_ref"] = command.TargetBodyRef,
                    ["target_body_index"] = bodyTarget.Index,
                    // The feature the caller must delete: the operation created it and it did nothing.
                    ["feature_ref"] = ToDto(featureReference, $"{command.Operation} {FormatDepth(command)}").Id,
                    // AFTER minus BEFORE, the same convention as every other delta in this response:
                    // positive = material added, negative = material removed.
                    ["target_delta_mm3"] = targetDelta,
                    ["target_delta_meaning"] = "объём целевого тела: после − до (положительное — материал добавлен, отрицательное — снят)",
                    ["volume_noise_mm3"] = BodyChangePolicy.VolumeNoiseMm3,
                    ["target_box_changed"] = targetBoxMoved,
                    ["target_face_count"] = bodyTarget.Snapshot.FaceCount,
                    ["target_face_count_after"] = affectedAfter?.FaceCount,
                    ["changed_body_indexes"] = changes.Changed.ToArray(),
                    ["moved_body_indexes"] = changes.Moved.ToArray(),
                    ["touched_body_indexes"] = changes.Touched.ToArray(),
                    ["per_body"] = changes.Rows.ToArray(),
                    ["profile_target_agreement"] = AgreementName(agreement),
                    // Where the operation went and what to try instead: the side is named by the documented
                    // sketch-normal rule when the normal is readable, and the body's side is a measured
                    // fact from its box and the plane origin. Nothing here is a guess; unreadable parts are
                    // left null rather than asserted.
                    ["requested_direction"] = noChange.RequestedDirection,
                    ["attempted_material_toward"] = noChange.AttemptedToward,
                    ["opposite_direction"] = noChange.OppositeDirection,
                    ["body_side"] = noChange.BodySide,
                    ["body_lies_opposite"] = noChange.BodyLiesOpposite,
                    // The side of the material is NAMED as not determined, rather than left absent:
                    // an absent field is indistinguishable from a forgotten write, and here the reason
                    // is substantive — nothing was removed or added, so no side exists to name.
                    ["material_removed_toward"] = null,
                    ["material_added_toward"] = null,
                    ["material_toward_unavailable"] =
                        "признак не изменил ни объём, ни габарит, ни число граней: материала не снято и не "
                        + "добавлено, поэтому сторона в координатах детали не определяется",
                    // The kernel's own number is NAMED even though it is 0 here: an absent field cannot be
                    // told from "not reported", and the client is entitled to know which version left the
                    // refusal to the measurement. History: docs/decisions/adapter-features.md#feature-error-refusal
                    ["object_error"] = featureError,
                    ["code"] = "target_body_not_affected",
                };

                // The requested side and the word it resolved to are named ONLY when the caller asked in
                // part coordinates: for a call that used `direction` the answer must stay what it was, and
                // a new null-valued key would still be a change of the payload.
                if (resolved.RequestedToward is not null)
                {
                    noChangeDetails["material_toward_requested"] = resolved.RequestedToward;
                    noChangeDetails["direction_resolved"] = DirectionWord(resolved.Direction);
                }

                throw new KompasContractException(
                    ErrorCodes.NoGeometryChange,
                    $"Признак создан (Create=true), но заявленное тело {bodyTarget.Index} не изменилось ни объёмом, ни габаритом, ни числом граней: " +
                    $"ΔV(после−до)={Range(targetDelta)} мм³ при пороге шума {BodyChangePolicy.VolumeNoiseMm3:0.#####e+0} мм³, габарит изменился={targetBoxMoved}, " +
                    $"граней {Range(bodyTarget.Snapshot.FaceCount)} → {Range(affectedAfter?.FaceCount)}. " +
                    "Так КОМПАС ведёт себя, когда заявленное тело противоречит расположению контура: сам вызов ошибку не возвращает, " +
                    "не меняется ни одно тело. Успехом это быть не может. Признак ОСТАЛСЯ в дереве — удалите его вызовом " +
                    "kompas_delete_feature по feature_ref." + sideLine,
                    RetryPolicy.ReacquireContext,
                    partialEffects: true,
                    details: noChangeDetails);
            }

            if (targetDelta is null)
            {
                unverified.Add("target_body_volume_unreadable — объём заявленного тела после операции не прочитан, поэтому доказать его изменение нечем");
            }
        }
        else if (FeatureErrorRule.IsRefusal(featureError, AnyBodyChanged(
                     changes, bodiesBefore.Count, bodyCount, documentVolumeBefore, documentVolumeAfter)))
        {
            // The same rule where no target body is named: a base extrusion claims to build material, so
            // "nothing in the document changed" is a refusal here too. Without this branch the only
            // observable left on a version that sets no kernel error is a lowered level and a false
            // "succeeded". History: docs/decisions/adapter-features.md#feature-error-refusal
            throw new KompasContractException(
                ErrorCodes.NoGeometryChange,
                $"Признак создан (Create=true), но в документе не изменилось ни одно тело: тел "
                + $"{bodiesBefore.Count} → {bodyCount}, сумма объёмов {Range(documentVolumeBefore)} → "
                + $"{Range(documentVolumeAfter)} мм³ при пороге шума "
                + $"{BodyChangePolicy.VolumeNoiseMm3:0.#####e+0} мм³, object_error={Range(featureError)}. "
                + "Выдавливание без заявленного тела, не изменившее ни одного тела, не построено. Признак "
                + "ОСТАЛСЯ в дереве — удалите его вызовом kompas_delete_feature по feature_ref.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["feature_ref"] = featureReference.Id,
                    ["object_error"] = featureError,
                    // AFTER minus BEFORE over the whole document, positive = material added.
                    ["document_volume_before_mm3"] = documentVolumeBefore,
                    ["document_volume_after_mm3"] = documentVolumeAfter,
                    ["volume_noise_mm3"] = BodyChangePolicy.VolumeNoiseMm3,
                    ["body_count_before"] = bodiesBefore.Count,
                    ["body_count_after"] = bodyCount,
                    ["changed_body_indexes"] = changes.Changed.ToArray(),
                    ["moved_body_indexes"] = changes.Moved.ToArray(),
                    ["touched_body_indexes"] = changes.Touched.ToArray(),
                    ["per_body"] = changes.Rows.ToArray(),
                    ["code"] = "no_body_changed",
                });
        }

        if (agreement is null && bodyTarget is not null)
        {
            unverified.Add("profile_target_agreement_not_checked — нет сохранённых координат нарисованного профиля или плоскость эскиза не сведена к одной из трёх базовых");
        }
        else if (agreement == true && bodyTarget is not null)
        {
            unverified.Add("profile_inside_target_not_proven — сверены габариты профиля и тела по двум осям плоскости, вхождение контура в материал не проверялось");
        }

        if (volumeDeltaFailed)
        {
            // The reason travels with the failure: "outside the bound" and "the delta could not be read" are
            // different facts, and one generic line would name neither.
            unverified.Add(bound.Reason
                ?? "volume_delta_not_confirmed — КОМПАС сообщает только об успехе вызова; пока измерение не совпало, признак считается недоказанным");
        }

        if (bodyTarget is null && attribution.Any(c => !c.Passed))
        {
            // The delta is not attributed to any body, so there is nothing to compare with the analytic
            // figure: "changed by 1000 somewhere in the document" is not proof of the feature.
            unverified.Add(
                "body_change_attribution_failed — приращение материала не приписано ровно одному телу "
                + "(новому или прежнему): одна правильная сумма не заменяет адресности, потому что "
                + "ошибка в одном теле может быть уравновешена ошибкой в другом");
        }

        var reference = featureReference;
        var material = DescribeMaterialDirection(command, target, bodyTarget, changes, resolved.Direction);
        if (material.Reason is not null)
        {
            unverified.Add(material.Reason);
        }

        if (material.Divergence is not null)
        {
            // The two independent sources name opposite sides: not a silent pick — the caller is told, and
            // the acceptance row that exercises it is a FAIL.
            unverified.Add(material.Divergence);
        }

        // The requested side is checked against the side the answer names. A mismatch after a SUCCESSFUL
        // operation is the one case the caller cannot see for itself, so it is named in BOTH the declared
        // expectation channel and warnings, never resolved silently.
        // History: docs/decisions/adapter-core.md#material-toward-input
        string? towardMismatch = null;
        if (resolved.RequestedToward is not null)
        {
            var actual = material.RemovedToward ?? material.AddedToward;
            var actualAxis = ExtrusionSide.Parse(actual);
            if (actualAxis is null)
            {
                unverified.Add("material_toward_not_verified — запрошенная сторона "
                    + resolved.RequestedToward + " не сверена с фактической: фактическая сторона не названа ("
                    + (material.Reason ?? "причина не названа") + ")");
            }
            else if (!MaterialDirectionRule.SameSide(actualAxis, resolved.RequestedAxis!))
            {
                towardMismatch = "material_toward_mismatch — запрошена сторона "
                    + resolved.RequestedToward + ", а признак снял/добавил материал в сторону " + actual
                    + "; расхождение запрошенного и фактического не выбирается молча";
                unverified.Add(towardMismatch);
            }
        }

        // A declared expectation that did not hold caps the level: a mismatch never reads as geometry_checked.
        // History: docs/decisions/adapter-core.md#declared-expectation-rule
        var level = geometryConfirmed
            ? VerificationLevel.GeometryChecked
            : VerificationLevel.CallReturned;
        var verification = new VerificationDto(
            DeclaredExpectation.CapLevel(level, declared),
            checks,
            unverified);

        // Warnings of three different origins, one list: a declared expectation that did not hold is read
        // first among the geometry-related ones, and a name is never dropped because another one exists.
        var warnings = new List<string>();
        if (DeclaredExpectation.Warnings(declared) is { } declaredWarnings)
        {
            warnings.AddRange(declaredWarnings);
        }

        if (material.Divergence is not null)
        {
            warnings.Add(material.Divergence);
        }

        if (towardMismatch is not null)
        {
            warnings.Add(towardMismatch);
        }

        var hint = command.EndCondition == ExtrudeEndCondition.Through
            ? $"{command.Operation} насквозь"
            : $"{command.Operation} {FormatDepth(command)}";
        return new ExtrudeResult(
            ToDto(reference, hint),
            bodyCount,
            // volume_mm3 — the SUM of all document bodies' volumes after the operation. The field used to
            // carry different quantities (base — the document sum, boss/cut — the target's volume); now one
            // quantity, named in volume_note, and the feature's delta travels separately.
            documentVolumeAfter,
            verification,
            bodyTarget?.Index,
            changes.Rows,
            documentVolumeBefore,
            documentVolumeAfter,
            measuredDelta,
            measuredBasis,
            "volume_mm3 — сумма объёмов ВСЕХ тел документа после операции (не объём целевого тела и не "
            + "объём пространственного объединения: у перекрывающихся тел сумма и объединение "
            + "различаются). Приращение материала этим признаком — volume_delta_mm3, его основание "
            + "(тело цели, новое тело или изменившееся прежнее) — volume_delta_basis; объёмы до и "
            + "после по документу — document_volume_before_mm3 / document_volume_after_mm3.",
            material.RemovedToward,
            material.AddedToward,
            material.Reason,
            material.Source,
            material.SketchNormal,
            Warnings: warnings.Count == 0 ? null : warnings.ToArray(),
            MaterialTowardRequested: resolved.RequestedToward,
            DirectionResolved: resolved.RequestedToward is null ? null : DirectionWord(resolved.Direction),
            MaterialTowardRequestedAxis: resolved.RequestedAxis);
    }

    /// <summary>The side of the extrusion as KOMPAS's directionType code: 0 normal, 1 reverse, 2 both.</summary>
    private static short DirectionCode(ExtrudeDirection direction) => direction switch
    {
        ExtrudeDirection.Negative => (short)1,
        ExtrudeDirection.Symmetric => (short)2,
        _ => (short)0,
    };

    /// <summary>The side word as it is published in the answer.</summary>
    private static string DirectionWord(ExtrudeDirection direction) => direction switch
    {
        ExtrudeDirection.Negative => "negative",
        ExtrudeDirection.Symmetric => "symmetric",
        _ => "positive",
    };

    /// <summary>The side the extrusion acts on, from whichever of <c>direction</c> and <c>material_toward</c>
    /// the caller used, together with the requested word and axis for the answer and its verification.</summary>
    private sealed record ResolvedExtrudeDirection(
        ExtrudeDirection Direction,
        string? RequestedToward,
        double[]? RequestedAxis,
        double[]? SketchNormal);

    /// <summary>Resolves <c>material_toward</c> into KOMPAS's positive/negative against the sketch normal, by
    /// the INVERSE of the documented rule the answer publishes the side with.</summary>
    /// <remarks>WHY it runs before the feature exists: a refusal here must move no revision, and "the feature
    /// was created and went nowhere" is indistinguishable from a real no-op for the caller. A requested axis
    /// that is NOT the normal is refused rather than rounded to the nearest one — on a tilted support the side
    /// is a vector, and either KOMPAS word would name a different direction.
    /// DOC for the normal: kssketchdefinition_getsurface.html → … → ksplacement_getvector.html.
    /// History: docs/decisions/adapter-core.md#material-toward-input</remarks>
    private ResolvedExtrudeDirection ResolveDirection(ExtrudeCommand command, ksSketchDefinition definition)
    {
        var hasDirection = command.Direction is not null;
        var towardWord = command.MaterialToward;

        // The Host refuses "both" and "neither" before COM; repeated here because a hand-built IPC frame
        // bypasses the Host's rule table, and picking a side for the caller is the defect this input fixes.
        if (hasDirection == (towardWord is not null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Сторону выдавливания задаёт РОВНО ОДНО из полей direction и material_toward: "
                + (hasDirection
                    ? "заданы оба — сервер не выбирает между словом КОМПАС и координатой детали."
                    : "не задано ни одно — сторона осталась бы на догадку."),
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["direction"] = hasDirection ? DirectionWord(command.Direction!.Value) : null,
                    ["material_toward"] = towardWord,
                    ["code"] = hasDirection ? "direction_and_material_toward" : "direction_not_given",
                });
        }

        if (towardWord is null)
        {
            return new ResolvedExtrudeDirection(command.Direction!.Value, null, null, null);
        }

        var axis = ExtrusionSide.Parse(towardWord);
        if (axis is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"material_toward='{towardWord}' вне набора: сторона задаётся одной из "
                + string.Join(", ", ExtrusionSide.Words) + " в координатах детали.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["material_toward"] = towardWord,
                    ["allowed"] = ExtrusionSide.Words.ToArray(),
                    ["code"] = "material_toward_not_in_set",
                });
        }

        var frame = ReadSketchPlaneFrame(definition);
        if (frame.Normal is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "material_toward не переводится в сторону КОМПАС: нормаль плоскости эскиза не прочитана ("
                + (frame.Reason ?? "причина не названа") + "). Задайте direction.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["material_toward"] = towardWord,
                    ["material_toward_axis_mm"] = axis,
                    ["sketch_normal"] = null,
                    ["sketch_normal_unavailable"] = frame.Reason ?? "причина не названа",
                    ["code"] = "sketch_normal_unavailable",
                });
        }

        var word = ExtrusionSide.DirectionFor(
            command.Operation == ExtrudeOperation.Cut, frame.Normal, axis, out var angleDeg);
        if (word is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"material_toward='{towardWord}' не совпадает с нормалью плоскости эскиза: угол между ними "
                + $"{angleDeg.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}°, "
                + "а допуск "
                + $"{ExtrusionSide.AngleToleranceDeg.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}°. "
                + "Ось стороны обязана быть нормалью (или её обратной), иначе слово называло бы другое "
                + "направление. Для наклонной опоры задайте direction.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["material_toward"] = towardWord,
                    ["material_toward_axis_mm"] = axis,
                    ["sketch_normal"] = frame.Normal,
                    ["angle_deg"] = angleDeg,
                    ["angle_tolerance_deg"] = ExtrusionSide.AngleToleranceDeg,
                    ["code"] = "material_toward_not_along_sketch_normal",
                });
        }

        return new ResolvedExtrudeDirection(
            word == "negative" ? ExtrudeDirection.Negative : ExtrudeDirection.Positive,
            towardWord.Trim().Replace('\u2212', '-'),
            axis,
            frame.Normal);
    }

    /// <summary>Which way, in PART coordinates, this operation moved material: the documented sketch-normal
    /// rule, cross-checked against the MEASURED shift of the target body's gabarit.</summary>
    /// <remarks>WHY the rule, not the box alone: the box names a side only when a bound moves, so a hole cut
    /// INSIDE a body — the commonest cut — left the field silent. The normal is readable for every planar
    /// support, so the rule names the side there too. The box is kept as an INDEPENDENT check: when both are
    /// available and disagree the answer says so and the acceptance row is a FAIL, never a silent pick.
    /// DOC: kssketchdefinition_getsurface.html → … → ksplacement_getvector.html.
    /// History: docs/decisions/adapter-core.md#material-direction-toward</remarks>
    private MaterialDirection DescribeMaterialDirection(
        ExtrudeCommand command, SketchTarget target, BodyTarget? bodyTarget, BodyComparison changes,
        ExtrudeDirection direction)
    {
        var removing = command.Operation == ExtrudeOperation.Cut;
        var negative = direction == ExtrudeDirection.Negative;
        var symmetric = direction == ExtrudeDirection.Symmetric;

        var frame = ReadSketchPlaneFrame(target.Definition);
        double[]? ruleDirection = frame.Normal is null
            ? null
            : MaterialDirectionRule.Toward(frame.Normal, removing, negative, symmetric);

        var boxDirection = BoxDirection(command, target, bodyTarget, changes, frame, out var boxReason);

        // Name the side and its source. The measured box is preferred when it exists (it is the observed
        // fact); the rule fills in where the box is silent.
        string? source;
        string? toward;
        if (boxDirection is not null)
        {
            source = "measured_box_shift";
            toward = MaterialDirectionRule.Describe(boxDirection, symmetric);
        }
        else if (ruleDirection is not null || symmetric && frame.Normal is not null)
        {
            source = "sketch_normal_rule";
            toward = symmetric ? MaterialDirectionRule.DescribeSymmetric(frame.Normal!) : MaterialDirectionRule.Describe(ruleDirection!, false);
        }
        else
        {
            source = null;
            toward = null;
        }

        // Divergence between the two INDEPENDENT sources is not a silent pick: it is named, and the row that
        // exercises it is a FAIL. Only comparable when both are single-sided directions.
        string? divergence = null;
        if (boxDirection is not null && ruleDirection is not null && !MaterialDirectionRule.SameSide(boxDirection, ruleDirection))
        {
            divergence = "material_toward_divergence — сторона по измеренному сдвигу габарита ("
                + MaterialDirectionRule.Describe(boxDirection, false) + ") расходится со стороной по правилу "
                + "нормали эскиза (" + MaterialDirectionRule.Describe(ruleDirection, false)
                + "); расхождение двух независимых источников не выбирается молча";
        }

        string? reason = null;
        if (toward is null)
        {
            reason = "material_toward_unavailable — сторона в координатах детали не определена: "
                + "источник measured_box_shift недоступен (" + (boxReason ?? "нет целевого тела")
                + "), а документированное чтение нормали эскиза не удалось ("
                + (frame.Reason ?? "причина не названа") + ")";
        }

        return new MaterialDirection(
            removing ? toward : null,
            removing ? null : toward,
            reason,
            source,
            frame.Normal,
            divergence);
    }

    /// <summary>The direction material moved, from the MEASURED shift of the target body's gabarit, read
    /// AGAINST THE SKETCH PLANE: the moved bound's own side of the plane names the side.</summary>
    /// <remarks>Null when no target body, no axis-aligned support, no bound moved, or the plane's origin is
    /// unread. The axis comes from the sketch normal when it is axis-aligned (covering a flat face), else
    /// from the base plane. The side rule itself is pure (<see cref="MaterialDirectionRule.BoxToward"/>).
    /// History: docs/decisions/adapter-core.md#material-direction-toward</remarks>
    private double[]? BoxDirection(
        ExtrudeCommand command, SketchTarget target, BodyTarget? bodyTarget, BodyComparison changes,
        (double[]? Normal, double[]? Origin, string? Reason) frame, out string? reason)
    {
        reason = null;
        if (bodyTarget is null)
        {
            reason = "нет целевого тела, габарит которого назвал бы сторону";
            return null;
        }

        var index = MaterialDirectionRule.AxisIndex(frame.Normal)
            ?? ResolveSketchPlaneBase(command.SketchRef, target) switch
            {
                PlaneBase.Xy => 2,
                PlaneBase.Xz => 1,
                PlaneBase.Yz => 0,
                _ => (int?)null,
            };
        if (index is not int axisIndex)
        {
            reason = "плоскость эскиза не сведена к одной из трёх базовых осей (наклонная плоскость или нормаль не прочитана), поэтому сдвиг габарита сторону не называет";
            return null;
        }

        var after = changes.MatchedOf(bodyTarget.Index);
        double? Plane(double[]? triple) => triple is null ? null : triple[axisIndex];
        var (direction, boxReason) = MaterialDirectionRule.BoxToward(
            axisIndex,
            Plane(frame.Origin),
            Plane(bodyTarget.Snapshot.Min),
            Plane(bodyTarget.Snapshot.Max),
            Plane(after?.Min),
            Plane(after?.Max),
            BoxChangeFloorMm);
        reason = boxReason;
        return direction;
    }

    /// <summary>The sketch plane's normal and origin in PART coordinates, read by the documented v24 route
    /// from the support's SURFACE, so a base plane, an offset plane and a flat face are all covered. A failure
    /// is NAMED, never replaced by a guessed axis.</summary>
    /// <remarks>DOC: <c>kssketchdefinition_getsurface.html</c> (<c>GetSurface → ksSurface</c>),
    /// <c>kssurface_isplane.html</c>, <c>kssurface_getsurfaceparam.html</c> (<c>→ ksPlaneParam</c>),
    /// <c>ksplaneparam_getplacement.html</c> (<c>→ ksPlacement</c>; «Оси X и Y системы координат лежат в
    /// плоскости», so the OZ axis is the plane's normal), <c>ksplacement_getvector.html</c> (type: 0=OX,
    /// 1=OY, &gt;1=OZ; the answer is the axis DIRECTION), <c>ksplacement_getorigin.html</c>. The sign of that
    /// OZ axis is MEASURED against the box shift, not assumed.
    /// History: docs/decisions/adapter-core.md#material-direction-toward</remarks>
    private static (double[]? Normal, double[]? Origin, string? Reason) ReadSketchPlaneFrame(ksSketchDefinition definition)
    {
        try
        {
            if (definition.GetSurface() is not ksSurface surface)
            {
                return (null, null, "GetSurface() не дал ksSurface");
            }

            if (!surface.IsPlane())
            {
                return (null, null, "поверхность опоры эскиза не плоская");
            }

            if (surface.GetSurfaceParam() is not ksPlaneParam plane)
            {
                return (null, null, "GetSurfaceParam() не дал ksPlaneParam");
            }

            if (plane.GetPlacement() is not ksPlacement placement)
            {
                return (null, null, "ksPlaneParam.GetPlacement() не дал ksPlacement");
            }

            // INVARIANT: the plane's normal is the OZ axis DIRECTION of its placement, so it is read with
            // GetVector — the help gives that member as «X, Y, Z — компоненты вектора направления оси».
            // GetAxis is NOT used: its triple is not a direction on a placement that is not at the origin.
            // LIMIT: the help does not promise a UNIT vector, so the direction is normalised before any
            // axis-alignment test. MEASURED: GetVector(OZ) answered a unit vector on every support tried
            // (base planes at 0 and ±5, top/bottom/side faces), so the normalisation is a no-op there.
            if (!placement.GetVector(2, out var nx, out var ny, out var nz))
            {
                return (null, null, "ksPlacement.GetVector(OZ) вернул false");
            }

            var magnitude = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (magnitude <= MaterialDirectionRule.AxisTolerance)
            {
                return (null, null, "нормаль плоскости эскиза вырождена (нулевой вектор)");
            }

            double[] normal = [nx / magnitude, ny / magnitude, nz / magnitude];

            double[]? origin = placement.GetOrigin(out var ox, out var oy, out var oz)
                ? [ox, oy, oz]
                : null;
            return (normal, origin, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (null, null, "чтение поверхности опоры эскиза бросило " + ex.GetType().Name);
        }
    }

    /// <summary>Where the material went, in part coordinates, with the reason it could not be named and the
    /// source that named it.</summary>
    private sealed record MaterialDirection(
        string? RemovedToward,
        string? AddedToward,
        string? Reason,
        string? Source,
        double[]? SketchNormal,
        string? Divergence);

    /// <summary>Where a one-sided extrusion that changed nothing went, and whether the target body lies wholly
    /// on the other side of the sketch plane. Every field is measured or read; an unreadable part stays null.</summary>
    private sealed record NoChangeHint(
        string RequestedDirection,
        string? AttemptedToward,
        string? OppositeDirection,
        string? BodySide,
        bool? BodyLiesOpposite);

    /// <summary>Builds the no-change hint from the documented sketch-normal rule (the side the operation went
    /// to) and the target body's box against the plane origin (which side the body is on). The operation is
    /// NOT re-run with the opposite direction — that would be a behaviour change with no customer decision.</summary>
    /// <remarks>DOC for the normal: kssketchdefinition_getsurface.html → … → ksplacement_getvector.html.
    /// History: docs/decisions/adapter-core.md#material-direction-toward</remarks>
    private NoChangeHint BuildNoChangeHint(
        ExtrudeCommand command, SketchTarget target, BodyTarget? bodyTarget, ExtrudeDirection direction)
    {
        var requested = DirectionWord(direction);
        var opposite = direction == ExtrudeDirection.Positive ? "negative"
            : direction == ExtrudeDirection.Negative ? "positive"
            : null;

        var frame = ReadSketchPlaneFrame(target.Definition);
        if (frame.Normal is null)
        {
            return new NoChangeHint(requested, null, opposite, null, null);
        }

        var removing = command.Operation == ExtrudeOperation.Cut;
        var negative = direction == ExtrudeDirection.Negative;
        var symmetric = direction == ExtrudeDirection.Symmetric;
        var attempted = MaterialDirectionRule.Toward(frame.Normal, removing, negative, symmetric);
        if (attempted is null)
        {
            // symmetric acts on both sides, so no single side "went nowhere" and there is no opposite to offer.
            return new NoChangeHint(requested, null, null, null, null);
        }

        string? bodySide = null;
        bool? liesOpposite = null;
        if (bodyTarget?.Snapshot.Min is double[] lo && bodyTarget.Snapshot.Max is double[] hi
            && frame.Origin is double[] origin)
        {
            // Project every box corner onto the attempted direction, measured from the plane origin. All
            // corners on the negative side means the body is wholly where the operation did not go.
            var minProjection = double.PositiveInfinity;
            var maxProjection = double.NegativeInfinity;
            for (var mask = 0; mask < 8; mask++)
            {
                var projection = 0d;
                for (var a = 0; a < 3; a++)
                {
                    var corner = ((mask >> a) & 1) == 0 ? lo[a] : hi[a];
                    projection += (corner - origin[a]) * attempted[a];
                }

                minProjection = Math.Min(minProjection, projection);
                maxProjection = Math.Max(maxProjection, projection);
            }

            liesOpposite = maxProjection <= BoxChangeFloorMm;
            if (liesOpposite == true)
            {
                bodySide = MaterialDirectionRule.Describe([-attempted[0], -attempted[1], -attempted[2]], false);
            }
        }

        return new NoChangeHint(requested, MaterialDirectionRule.Describe(attempted, false), opposite, bodySide, liesOpposite);
    }

    /// <summary>How the pre-mutation agreement test resolved, in words for the details block.</summary>
    private static string AgreementName(bool? agreement) => agreement switch
    {
        true => "boxes_agree",
        false => "boxes_disagree",
        null => "not_checked",
    };

    /// <summary>Short invariant rendering of a number or a triple of coordinates: round-trip format so
    /// a measured volume is not dressed up as a match the kernel did not produce.</summary>
    private static string Range(double? value) =>
        value?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "нет";

    /// <summary>A volume as a check reads it: invariant culture and a fixed scale, so the same figure reads
    /// the same way in every locale; an unread volume is the word, never 0.</summary>
    private static string Mm3(double? value) => value is double number
        ? number.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)
        : "не читается";

    /// <summary>An integer reading for a report row: "нет" is "not read", never 0.</summary>
    private static string Range(int? value) =>
        value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "нет";

    private static string Range(double[]? values) =>
        values is null
            ? "нет"
            : string.Join(", ", values.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Whether a volume delta is larger than the measured noise. The rule itself lives in the
    /// Domain (<see cref="BodyChangePolicy"/>) so it can be tested without COM; this is the call site's name
    /// for it. <paramref name="volume"/> is the body's own volume, so the relative part scales with it.</summary>
    private static bool VolumeMoved(double? delta, double? volume) => BodyChangePolicy.VolumeMoved(delta, volume);

    /// <summary>The body an extrusion was told to act on: where it sits in <c>BodyCollection</c> right now,
    /// the raw collection element <c>ksBodyCollection.Add</c> accepts, and its state before the
    /// mutation.</summary>
    /// <remarks>The index is resolved at mutation time by pointer rather than taken from the reference,
    /// because nothing here proves the collection keeps its order across a rebuild; the raw element
    /// comes from that same enumeration so index and element cannot disagree.</remarks>
    private sealed record BodyTarget(int Index, object RawElement, ksBody Body, BodySnapshot Snapshot);

    /// <summary>One body as a snapshot reader saw it: volume in mm³, its gabarit, and its face count.</summary>
    private sealed class BodySnapshot
    {
        public required int Index { get; init; }

        public double? Volume { get; init; }

        public double[]? Min { get; init; }

        public double[]? Max { get; init; }

        /// <summary>Faces of the body, or null when the collection did not answer. A TOPOLOGY signal:
        /// a feature can add or remove faces while leaving the volume and the box unchanged (measured:
        /// the wheel's edge count changed with volume and gabarit intact), so volume and box alone would
        /// call such a change a no-op.</summary>
        public int? FaceCount { get; init; }

        public double[]? Center => Min is null || Max is null
            ? null
            : new[] { (Min[0] + Max[0]) / 2d, (Min[1] + Max[1]) / 2d, (Min[2] + Max[2]) / 2d };
    }

    /// <summary>Per-body volumes and boxes, read the way every measurement here is —
    /// <c>CalcMassInertiaProperties(ST_MIX_MM|ST_MIX_KG).v()</c> and <c>ksBody.GetGabarit</c>.</summary>
    /// <remarks><c>refresh()</c> before counting is not decoration: without it a collection read right
    /// after a rebuild can report the previous membership (the <c>ListBodies</c> defect).
    /// <c>GetMainBody()</c> is deliberately not used — in a multi-body part it answers one body only.
    /// History: docs/decisions/adapter-core.md#read-body-snapshots</remarks>
    private static List<BodySnapshot> ReadBodySnapshots(ksPart part)
    {
        var rows = new List<BodySnapshot>();
        try
        {
            var bodies = (ksBodyCollection)part.BodyCollection();
            bodies.refresh();
            var count = bodies.GetCount();
            for (var i = 0; i < count; i++)
            {
                var element = bodies.GetByIndex(i);
                var body = AsInterface<ksBody>(element);
                double? volume = null;
                double[]? min = null;
                double[]? max = null;
                int? faceCount = null;
                if (body is not null)
                {
                    volume = SafeDouble(() => MassProperties(body, (uint)KompasUnits.MassMmKg)?.v
                        ?? throw new InvalidCastException("объём недоступен"));
                    try
                    {
                        if (body.GetGabarit(out var x1, out var y1, out var z1, out var x2, out var y2, out var z2))
                        {
                            min = new[] { x1, y1, z1 };
                            max = new[] { x2, y2, z2 };
                        }
                    }
                    catch (Exception ex) when (ex is COMException)
                    {
                        // No box: the snapshot keeps its volume, and the comparison degrades to
                        // volume alone rather than dropping the body from the report.
                    }

                    faceCount = SafeInt(() =>
                    {
                        var faces = (ksFaceCollection)body.FaceCollection();
                        faces.refresh();
                        return faces.GetCount();
                    });
                }

                rows.Add(new BodySnapshot { Index = i, Volume = volume, Min = min, Max = max, FaceCount = faceCount });
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // Whatever was read before the failure stands. An empty list is the honest answer to
            // "which bodies and at what volumes" when the collection cannot be walked at all.
        }

        return rows;
    }

    /// <summary>Resolves <c>target_body_ref</c> into the body the selector call needs: the reference holds a
    /// <c>ksBody</c>, but <c>ksBodyCollection.Add</c> wants the raw element of the part's body collection
    /// (measured in P2.6: the cast to <c>ksEntity</c> and the unpacked <c>GetDefinition()</c> are both
    /// refused). The only shared identity is the object's IUnknown, so the index is found by pointer and the
    /// element taken from that same walk.
    /// History: docs/decisions/adapter-core.md#resolve-body-target-identity</summary>
    private BodyTarget ResolveBodyTarget(DocumentEntry document, ksPart part, string targetBodyRef, List<BodySnapshot> bodiesBefore)
    {
        var stored = References.Require(targetBodyRef, document.Id, document.Revision);
        if (!stored.Kind.StartsWith("body", StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"target_body_ref '{targetBodyRef}' указывает на '{stored.Kind}', а не на тело.",
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (stored.Payload is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{targetBodyRef}' не несёт объекта тела.",
                RetryPolicy.ReacquireContext);
        }

        var index = MatchBodyIndexByPointer(part, stored.Payload, out var rawElement);
        if (index is null || rawElement is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Заявленное тело '{targetBodyRef}' не найдено среди элементов BodyCollection по IUnknown. " +
                "Подставлять вместо совпадения позицию нельзя: признак уйдёт в другое тело, а КОМПАС на это не ошибается.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target_body_ref"] = targetBodyRef,
                    ["reference_kind"] = stored.Kind,
                    ["bodies_in_collection"] = bodiesBefore.Count,
                    ["code"] = "target_body_not_in_collection",
                });
        }

        var body = stored.Payload as ksBody ?? AsInterface<ksBody>(rawElement);
        if (body is null)
        {
            throw new KompasContractException(
                ErrorCodes.NoBody,
                "Элемент BodyCollection не отвечает как ksBody: протяжённость материала для ожидания не читается.",
                RetryPolicy.ReacquireContext);
        }

        // LIMIT: a body reference is NOT checked against the gabarit it was issued at. That check was
        // built and MEASURED to refuse legitimate work: a client that moves a body and then addresses the
        // SAME body again with the same reference (rows B3.56, B3.59) gets STALE_REFERENCE, because the
        // gabarit legitimately changed. Without a documented stable body identifier, a changed gabarit
        // cannot be told apart from a re-used pointer, so the check is left out rather than shipped
        // refusing correct calls. History: docs/decisions/adapter-features.md#body-ref-lifetime
        if (index.Value >= bodiesBefore.Count)
        {
            throw new KompasContractException(
                ErrorCodes.NoBody,
                $"Тело найдено по индексу {index.Value}, но снимок тел его не содержит: доказать результат операции нечем.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["target_body_index"] = index.Value });
        }

        return new BodyTarget(index.Value, rawElement, body, bodiesBefore[index.Value]);
    }

    /// <summary>Position of <paramref name="wanted"/> inside <c>part.BodyCollection()</c>, compared by
    /// IUnknown. Every pointer acquired here is released at once: <c>GetIUnknownForObject</c> adds a
    /// reference, and one leaked pointer per call is a slow leak of the whole model.</summary>
    private static int? MatchBodyIndexByPointer(ksPart part, object wanted, out object? rawElement)
    {
        rawElement = null;
        try
        {
            var collection = (ksBodyCollection)part.BodyCollection();
            collection.refresh();
            var count = collection.GetCount();
            var wantedPointer = Marshal.GetIUnknownForObject(wanted);
            try
            {
                for (var i = 0; i < count; i++)
                {
                    var element = collection.GetByIndex(i);
                    if (element is null)
                    {
                        continue;
                    }

                    var pointer = Marshal.GetIUnknownForObject(element);
                    Marshal.Release(pointer);
                    if (pointer == wantedPointer)
                    {
                        rawElement = element;
                        return i;
                    }
                }
            }
            finally
            {
                Marshal.Release(wantedPointer);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        return null;
    }

    /// <summary>Per-body before/after comparison. Bodies are matched by the position of their box centre
    /// rather than by collection order, which is not measured across a rebuild — matching by position is
    /// what turns "the plate lost nothing" into a number instead of an assumption.</summary>
    private static BodyComparison CompareBodySnapshots(List<BodySnapshot> before, List<BodySnapshot> after)
    {
        var report = new BodyComparison();
        var taken = new HashSet<int>();
        foreach (var reference in before)
        {
            var match = NearestUnused(after, reference, taken);
            if (match is not null)
            {
                taken.Add(match.Index);
            }

            // A body with no counterpart after the rebuild is "unknown", not "unchanged": 0 would read as a
            // no-op, and conflating the two is the kind of laundering this file exists to avoid.
            // SIGN: the delta is AFTER minus BEFORE — positive means material was ADDED to the body. One
            // convention everywhere in this report, so a reader never has to know which operation ran.
            double? delta = reference.Volume is double low && match?.Volume is double high
                ? high - low
                : null;
            report.Record(reference, match, delta);
        }

        // Bodies present AFTER the operation that no "before" row was matched to: the ones the
        // operation brought into existence. They are what a base extrusion is judged by — the
        // document sum alone cannot tell "a new body of 1000" from "an existing body grew by 1000".
        report.RecordNewBodies(after.Where(row => !taken.Contains(row.Index)));

        return report;
    }

    private static BodySnapshot? NearestUnused(List<BodySnapshot> rows, BodySnapshot reference, HashSet<int> taken)
    {
        var free = rows.Where(r => !taken.Contains(r.Index)).ToArray();
        if (free.Length == 0)
        {
            return null;
        }

        if (reference.Center is null)
        {
            // Without a box there is nothing to match on. Position is the last thing to fall back to
            // and it is said so in the row rather than passed off as a match.
            return free[0];
        }

        return free
            .Select(r => (Row: r, Distance: CenterDistance(r.Center, reference.Center)))
            .OrderBy(pair => pair.Distance ?? double.MaxValue)
            .First().Row;
    }

    private static double? CenterDistance(double[]? a, double[]? b)
    {
        if (a is null || b is null || a.Length < 3 || b.Length < 3)
        {
            return null;
        }

        return Math.Sqrt(
            (a[0] - b[0]) * (a[0] - b[0])
            + (a[1] - b[1]) * (a[1] - b[1])
            + (a[2] - b[2]) * (a[2] - b[2]));
    }

    /// <summary>How far a body's bounding box must move to count as a position change, in mm.</summary>
    /// <remarks>"The body changed" is NOT the same as "its volume changed": a boolean edit of kind
    /// `intersect` can leave the volume equal while the box position differs, so volume alone would reject a
    /// correct `intersect` (order §4.1). The threshold is 1 nm — the box is exact B-Rep coordinates.
    /// History: docs/decisions/adapter-core.md#box-change-floor</remarks>
    private const double BoxChangeFloorMm = 1e-6d;

    /// <summary>Whether the operation changed ANY body: <c>true</c> or <c>false</c> when the comparison
    /// was read at every body, <c>null</c> when a volume was not — an unread number is never "unchanged".</summary>
    /// <remarks>INVARIANT: a vanished or a new body is a change, and so is a moved box or a changed face
    /// count, which a volume alone would miss.
    /// History: docs/decisions/adapter-features.md#feature-error-refusal</remarks>
    private static bool? AnyBodyChanged(
        BodyComparison changes, int bodiesBefore, int bodiesAfter,
        double? volumeBefore, double? volumeAfter) =>
        changes.Touched.Count > 0 || changes.NewBodies.Count > 0 || bodiesBefore != bodiesAfter
            ? true
            : volumeBefore is double && volumeAfter is double ? false : (bool?)null;

    /// <summary>The comparison itself: what moved, what did not, and the rows that say so.</summary>
    private sealed class BodyComparison
    {
        private readonly Dictionary<int, double?> _delta = new();

        private readonly Dictionary<int, BodySnapshot?> _matched = new();

        private readonly Dictionary<int, bool> _boxChanged = new();

        private readonly Dictionary<int, double?> _boxShift = new();

        private readonly Dictionary<int, bool> _topologyChanged = new();

        public List<string> Rows { get; } = new();

        /// <summary>Bodies whose VOLUME changed — the "material worked here" signal, kept separate from
        /// position: a boolean edit of kind `intersect` does not change volume at all.</summary>
        public List<int> Changed { get; } = new();

        /// <summary>Bodies whose box changed but volume stayed the same. Separate from <see cref="Changed"/>
        /// because "the body moved" and "the body lost material" are different observations.</summary>
        public List<int> Moved { get; } = new();

        /// <summary>Bodies whose volume OR box OR face count changed — the correct predicate for "the result
        /// of this operation", not fitted to an expectation and not dependent on the operation kind. The face
        /// count is in the predicate because a feature can change topology while leaving volume and box equal.</summary>
        public List<int> Touched { get; } = new();

        /// <summary>Bodies that appeared AFTER the operation and were matched to no "before". An empty list is
        /// the measured fact "there are no new bodies", not "we did not count".</summary>
        public List<BodySnapshot> NewBodies { get; } = new();

        public void RecordNewBodies(IEnumerable<BodySnapshot> rows) => NewBodies.AddRange(rows);

        public double? DeltaOf(int index) => _delta.TryGetValue(index, out var delta) ? delta : null;

        public BodySnapshot? MatchedOf(int index) => _matched.TryGetValue(index, out var match) ? match : null;

        public bool BoxChangedOf(int index) => _boxChanged.TryGetValue(index, out var changed) && changed;

        /// <summary>Whether this body's face count changed. Null on either side is "unknown", never "changed":
        /// an unreadable count must not be reported as a topology change.</summary>
        public bool TopologyChangedOf(int index) =>
            _topologyChanged.TryGetValue(index, out var changed) && changed;

        /// <summary>Largest difference in this body's box coordinates, in mm.</summary>
        public double? BoxShiftOf(int index) => _boxShift.TryGetValue(index, out var shift) ? shift : null;

        public void Record(BodySnapshot before, BodySnapshot? after, double? delta)
        {
            _delta[before.Index] = delta;
            _matched[before.Index] = after;
            var shift = BoxShift(before, after);
            var volumeMoved = VolumeMoved(delta, before.Volume);
            var boxMoved = shift is double movedMm && movedMm > BoxChangeFloorMm;
            var topologyMoved = before.FaceCount is int facesBefore
                && after?.FaceCount is int facesAfter
                && facesBefore != facesAfter;
            _boxChanged[before.Index] = boxMoved;
            _boxShift[before.Index] = shift;
            _topologyChanged[before.Index] = topologyMoved;
            Rows.Add($"тел{before.Index}: V {Range(before.Volume)} → {Range(after?.Volume)}, ΔV(после−до)={Range(delta)}, " +
                     $"габарит [{Range(before.Min)}|{Range(before.Max)}] → [{Range(after?.Min)}|{Range(after?.Max)}], " +
                     $"граней {Range(before.FaceCount)} → {Range(after?.FaceCount)}" +
                     (boxMoved ? $", сдвиг {Range(shift)} мм" : string.Empty));
            if (volumeMoved)
            {
                Changed.Add(before.Index);
            }

            if (!volumeMoved && (boxMoved || topologyMoved))
            {
                Moved.Add(before.Index);
            }

            if (volumeMoved || boxMoved || topologyMoved)
            {
                Touched.Add(before.Index);
            }
        }

        /// <summary>Largest difference across the six box coordinates, or <c>null</c> if there is no box.</summary>
        public static double? BoxShift(BodySnapshot before, BodySnapshot? after)
        {
            if (after is null
                || before.Min is null || before.Max is null
                || after.Min is null || after.Max is null)
            {
                return null;
            }

            var worst = 0d;
            for (var axis = 0; axis < 3; axis++)
            {
                worst = Math.Max(worst, Math.Abs(before.Min[axis] - after.Min[axis]));
                worst = Math.Max(worst, Math.Abs(before.Max[axis] - after.Max[axis]));
            }

            return worst;
        }

        /// <summary>Foreign bodies whose state changed. The "foreign bodies untouched" check must also see a
        /// move: a body that shifted aside with the same volume violates the declared addressing just as one
        /// that lost material does.</summary>
        public List<string> UnchangedViolations(int exceptIndex)
        {
            var offenders = new List<string>();
            foreach (var index in _delta.Keys.Where(k => k != exceptIndex).OrderBy(k => k))
            {
                var parts = new List<string>();
                if (_delta[index] is double moved && VolumeMoved(moved, MatchedOf(index)?.Volume))
                {
                    parts.Add("ΔV(после−до)=" + moved.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + " мм³");
                }

                if (BoxChangedOf(index))
                {
                    parts.Add("сдвиг габарита");
                }

                if (parts.Count > 0)
                {
                    offenders.Add($"тел{index}: " + string.Join(", ", parts));
                }
            }

            return offenders;
        }
    }

    /// <summary>Order follows the sequence proven against v24 in P0.7: attach the sketch, then set
    /// directionType, then the side parameters. Reporting which of the three refused matters:
    /// "SetSketch returned false" and "SetSideParam returned false" are different defects.</summary>
    private bool ConfigureBase(
        ksBaseExtrusionDefinition definition,
        ksEntity sketch,
        short direction,
        ExtrudeCommand command,
        DocumentEntry document)
    {
        AttachSketch(() => definition.SetSketch(sketch), document, command);

        // dtNormal=0, dtReverse=1, dtBoth=2, dtMiddlePlane=3 (kAPI5.tlb, ksDirectionTypeEnum).
        // directionType IS the direction; it is not a "which side to draw" selector. Negative must therefore
        // stay 1 — an unsupported combination does not fail loudly, it silently ignores SetSideParam
        // (measured in P2.1 for cut: at directionType=0 sixteen measurements returned ONE distinct ΔV).
        definition.directionType = direction;
        var depth = DepthOf(command);

        // forward=true means "extrude to the side the sketch normal points at". dtReverse=1 already says
        // "the other side", so forward=true unconditionally is a contradiction: measured on v24 before the
        // fix, direction=negative answered Create()=false and the feature never appeared (GEOMETRY_FAILED).
        // The same guard was needed on ConfigureBoss and is harmless-but-not-required on ConfigureCut.
        // History: docs/decisions/adapter-core.md#extrude-forward-side
        var forward = direction != 1;
        if (!definition.SetSideParam(forward, EndConditionBlind, depth, 0, false))
        {
            throw Refused(forward ? "SetSideParam" : "SetSideParam(reverse)", command);
        }

        if (direction == 2 && !definition.SetSideParam(false, EndConditionBlind, depth, 0, false))
        {
            throw Refused("SetSideParam(back)", command);
        }

        return true;
    }

    private bool ConfigureBoss(
        ksBossExtrusionDefinition definition,
        ksEntity sketch,
        short direction,
        ExtrudeCommand command,
        BodyTarget? bodyTarget,
        List<string> selectorEvidence,
        DocumentEntry document)
    {
        // The choice is made before SetSketch: that is the order probe P2.6 recorded as the minimal working
        // sequence, and the opposite order produced the same ΔV, so this is documented, not a superstition.
        ApplyBodyChoice(command, bodyTarget, selectorEvidence, type => definition.chooseType = type,
            () => definition.chooseType, () => definition.ChooseBodies());

        AttachSketch(() => definition.SetSketch(sketch), document, command);

        definition.directionType = direction;
        var depth = DepthOf(command);

        // Same contradiction as ConfigureBase: a reverse direction (1) must not be combined with
        // forward=true, or Create() answers false and the feature never appears. Kept in step with
        // ConfigureBase deliberately — diverging them is how the base defect survived in the first place.
        var forward = direction != 1;
        if (!definition.SetSideParam(forward, EndConditionBlind, depth, 0, false))
        {
            throw Refused(forward ? "SetSideParam" : "SetSideParam(reverse)", command);
        }

        if (direction == 2 && !definition.SetSideParam(false, EndConditionBlind, depth, 0, false))
        {
            throw Refused("SetSideParam(back)", command);
        }

        return true;
    }

    private bool ConfigureCut(
        ksCutExtrusionDefinition definition,
        ksEntity sketch,
        short direction,
        ExtrudeCommand command,
        BodyTarget? bodyTarget,
        List<string> selectorEvidence,
        DocumentEntry document)
    {
        ApplyBodyChoice(command, bodyTarget, selectorEvidence, type => definition.chooseType = type,
            () => definition.chooseType, () => definition.ChooseBodies());

        AttachSketch(() => definition.SetSketch(sketch), document, command);

        definition.directionType = direction;

        // Measured on v24 (probe P2.1): etThroughAll is honoured only with directionType=symmetric, and the
        // depth is discarded by the solver in that mode (1 mm and 1000 mm cut identically), so 0 is passed.
        // The Host refuses through-mode with any other direction or operation.
        var through = command.EndCondition == ExtrudeEndCondition.Through;
        var endType = through ? EndConditionThrough : EndConditionBlind;
        var depth = through ? 0d : DepthOf(command);

        // The forward call is skipped for dtReverse=1 for the same reason as ConfigureBase and ConfigureBoss.
        // Measured, and stated honestly: unlike boss, cut did NOT need this change — it already answered
        // correctly for direction=negative, because the unconditional second SetSideParam(false, ...) below
        // supplied the reverse side on its own. The guard is kept so the three operations read the same way
        // and the reason cut works is a stated rule, not an accident of call order.
        var forward = direction != 1;
        if (!definition.SetSideParam(forward, endType, depth, 0, false))
        {
            throw Refused(forward ? "SetSideParam" : "SetSideParam(reverse)", command);
        }

        if (!definition.SetSideParam(false, endType, depth, 0, false))
        {
            throw Refused("SetSideParam(back)", command);
        }

        return true;
    }

    /// <summary>Tells the kernel which body the operation must act on, by the route measured in probe P2.6:
    /// <c>def.chooseType = ksChBodies(3)</c>; <c>cb = def.ChooseBodies()</c> (<c>ksChooseBodies</c> has only
    /// <c>BodyCollection()</c> and <c>ChooseBodiesType</c> — no <c>Add</c>); <c>cb.ChooseBodiesType =
    /// ksManualEditing(2)</c>;
    /// <c>((ksBodyCollection)cb.BodyCollection()).Add(&lt;raw element of part.BodyCollection()&gt;)</c>. If
    /// <c>Add</c> rejects the body the operation is refused before <c>Create</c>.
    /// History: docs/decisions/adapter-core.md#apply-body-choice
    /// </summary>
    private static void ApplyBodyChoice(
        ExtrudeCommand command,
        BodyTarget? bodyTarget,
        List<string> evidence,
        Action<int> setChooseType,
        Func<int> readChooseType,
        Func<object?> getChooseBodies)
    {
        if (bodyTarget is null)
        {
            // Nothing was declared. For boss and cut the adapter refuses that earlier, so this is the
            // base-extrusion path — and ksBaseExtrusionDefinition exposes no selector at all.
            return;
        }

        setChooseType(KompasChoose.Bodies);
        var afterSet = readChooseType();
        evidence.Add($"chooseType := {KompasChoose.Bodies} прочитано {afterSet}");

        var chosen = getChooseBodies();
        if (chosen is not ksChooseBodies chooseBodies)
        {
            throw SelectorUnavailable(command, bodyTarget, $"ChooseBodies() вернул {chosen?.GetType().Name ?? "null"} вместо ksChooseBodies", evidence);
        }

        chooseBodies.ChooseBodiesType = KompasChoose.ManualEditing;
        evidence.Add($"ChooseBodiesType := {KompasChoose.ManualEditing} прочитано {chooseBodies.ChooseBodiesType}");

        if (chooseBodies.BodyCollection() is not ksBodyCollection collection)
        {
            throw SelectorUnavailable(command, bodyTarget, "ChooseBodies().BodyCollection() вернул null или не ksBodyCollection", evidence);
        }

        var added = collection.Add(bodyTarget.RawElement);
        evidence.Add($"Add(элемент BodyCollection[{bodyTarget.Index}]) → {(added ? "true" : "false")}, счётчик {collection.GetCount()}");
        if (!added || collection.GetCount() < 1)
        {
            throw SelectorUnavailable(command, bodyTarget, $"ksBodyCollection.Add отверг тело {bodyTarget.Index} (ответ {added})", evidence);
        }
    }

    private static KompasContractException SelectorUnavailable(
        ExtrudeCommand command,
        BodyTarget bodyTarget,
        string reason,
        List<string> evidence) => new(
        ErrorCodes.GeometryFailed,
        $"Целевое тело не принято КОМПАС: {reason}; {string.Join("; ", evidence)}. " +
        "Признак с незапрошенным целевым телом не создаётся: он вырезал бы не то тело, а КОМПАС об этом не сообщил бы.",
        RetryPolicy.ReacquireContext,
        partialEffects: true,
        details: new Dictionary<string, object?>
        {
            ["target_body_ref"] = command.TargetBodyRef,
            ["target_body_index"] = bodyTarget.Index,
            ["reason"] = reason,
            ["selector_evidence"] = evidence.ToArray(),
            ["code"] = "target_body_selector_refused",
        });

    /// <summary>Depth for the blind condition. The Host enforces the mode rule before COM; this guard keeps
    /// a hand-built IPC frame from silently extruding by zero.</summary>
    private static double DepthOf(ExtrudeCommand command) =>
        command.DepthMm ?? throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            "Для end_condition=blind поле depth_mm обязательно.");

    /// <summary>A refusal of one step of the extrusion's configuration, as the client reads it.
    /// <para>INVARIANT: a refusal that can name the profile's defect names it FIRST, and calls it what it
    /// is — the server's analysis of the INPUT. It is never presented as the kernel's reason: the kernel
    /// answers a bare false here and names nothing (the code below is the library-program result, read
    /// only where the caller actually read it).</para>
    /// History: docs/decisions/adapter-sketch.md#set-sketch-refusal</summary>
    private KompasContractException Refused(
        string step,
        ExtrudeCommand command,
        DocumentEntry? document = null,
        KompasFailure? failure = null)
    {
        var reads = ReadSketchAndProfile(command.SketchRef);
        var details = new Dictionary<string, object?>
        {
            ["step"] = step,
            ["depth_mm"] = command.DepthMm,
            ["end_condition"] = command.EndCondition.ToString().ToLowerInvariant(),
            // The same reads the Create()=false snapshot carries, in the part that applies BEFORE a feature
            // exists: what the model says about the sketch and what the server knows about the profile it
            // drew. A route that could not answer is NAMED, never dropped.
            ["sketch_state"] = reads.State
                ?? (reads.StateUnavailable ?? "не прочитано: причина не названа"),
            ["sketch_profile_entities"] = reads.ProfileEntities
                ?? (object)"не прочитано: адаптер не рисовал этот эскиз",
            ["sketch_profile_area_mm2"] = reads.ProfileArea
                ?? (object)(reads.ProfileAreaUnavailable ?? "не прочитано: причина не названа"),
            ["sketch_profile_area_unavailable"] = reads.ProfileAreaUnavailable
                ?? (object)"причина не названа: площадь вычислена либо профиль не записан",
        };

        if (document is not null)
        {
            var read = failure ?? default;
            details["kompas_result_code"] = read.ResultCode.HasValue
                ? read.ResultCode.Value
                : read.ResultUnavailable ?? "не прочитано: причина не названа";
            details["kompas_result_text"] = ResultTextOf(read.ResultCode, read.ResultText);
            AddKompasErrorFields(details, read);
        }

        var profile = reads.ProfileAreaUnavailable is null
            ? "Анализ входа сервером: профиль эскиза записан этим сеансом, площадь вычислена — "
                + "самопересечения и разрывов в нём нет."
            : "Анализ входа сервером: " + reads.ProfileAreaUnavailable.TrimEnd('.', ' ') + ".";
        if (reads.ProfileEntities is null)
        {
            profile = "Профиль эскиза этим сеансом не записан — сервер о нём ничего не знает и "
                + "догадываться не будет.";
        }

        var kernel = document is null
            ? string.Empty
            : " " + RefusalReason(
                (failure ?? default).ResultCode,
                (failure ?? default).ResultText,
                (failure ?? default).ResultUnavailable);

        return new KompasContractException(
            ErrorCodes.GeometryFailed,
            $"Выдавливание не настроено: {step} вернул false (operation={command.Operation}, "
            + $"end_condition={command.EndCondition.ToString().ToLowerInvariant()}, "
            + $"depth={FormatDepth(command)}, direction={command.Direction?.ToString() ?? "не задано"}, "
            + $"material_toward={command.MaterialToward ?? "не задано"}). "
            + profile + kernel
            + " Частая причина — профиль эскиза пуст или не замкнут."
            + " Состояние эскиза и профиля на момент отказа — в details.",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: details);
    }

    /// <summary>Attaches the sketch to an extrusion definition, reading the kernel's own library-program
    /// result code around the call so a refusal can say whether the kernel named anything at all.
    /// DOC: KompasObject::ksReturnResult — «Код ошибки … при выполнении библиотечной программы»
    /// (kompasobject_ksreturnresult.html). The help does not tie the code to one method, so the same
    /// documented route is used here as for a refused Create(); the code is cleared first so what is read
    /// belongs to THIS call, and a zero is reported as "no code returned", never as a cause.
    /// History: docs/decisions/adapter-sketch.md#set-sketch-refusal</summary>
    private void AttachSketch(Func<bool> setSketch, DocumentEntry document, ExtrudeCommand command)
    {
        ClearKompasResult(document);
        if (setSketch())
        {
            return;
        }

        throw Refused("SetSketch", command, document, ReadKompasFailure(document));
    }

    private static string FormatDepth(ExtrudeCommand command) =>
        command.DepthMm is double depth ? $"{depth:0.###} мм" : "не задана (насквозь)";

    /// <summary>What is read about the document, the sketch and the session at a refused
    /// <c>Create()</c>.</summary>
    /// <remarks>INVARIANT: every route here is a READ; the only state this method changes is its own
    /// counters. A route that cannot answer is NAMED inside the snapshot rather than dropped, so the same
    /// keys appear on every refusal. The reason itself comes from the KOMPAS result code, read by the
    /// caller right after the refused call (see <see cref="ReadKompasResult"/>).
    /// History: docs/decisions/adapter-features.md#create-false-snapshot</remarks>
    private FeatureCreateFailure.Observation ObserveRefusedCreate(
        DocumentEntry document,
        ExtrudeCommand command,
        string operationName,
        short directionType,
        int ordinal,
        int? kompasResultCode,
        string? kompasResultText,
        string? kompasResultUnavailable)
    {
        _extrudeCreateFalseCount++;

        var through = command.EndCondition == ExtrudeEndCondition.Through;
        var endCondition = (through ? "through" : "blind")
            + $" ({(through ? EndConditionThrough : EndConditionBlind)})";

        var reads = ReadSketchAndProfile(command.SketchRef);

        return new FeatureCreateFailure.Observation(
            Operation: operationName,
            DirectionType: directionType,
            EndCondition: endCondition,
            DepthMm: through ? null : command.DepthMm,
            DraftMm: null,
            TargetBodyRef: command.TargetBodyRef,
            SketchPlane: _sketchPlaneHint.TryGetValue(command.SketchRef, out var hint) ? hint : null,
            FeatureCount: TryCountFeatures(document),
            BodyCount: TryCountBodies(document),
            SketchState: reads.State,
            SketchStateUnavailable: reads.StateUnavailable,
            SketchProfileEntities: reads.ProfileEntities,
            SketchProfileAreaMm2: reads.ProfileArea,
            SketchProfileAreaUnavailable: reads.ProfileAreaUnavailable,
            KompasResultCode: kompasResultCode,
            KompasResultText: kompasResultText,
            KompasResultUnavailable: kompasResultUnavailable,
            SessionSeconds: _sessionClock.Elapsed.TotalSeconds,
            OperationOrdinal: ordinal,
            CreateFalseCount: _extrudeCreateFalseCount);
    }

    /// <summary>What a refusal can say about the sketch and the profile the server drew into it.
    /// <paramref name="State"/> is the state read out of the model, <paramref name="StateUnavailable"/> the
    /// reason when that read failed; the profile numbers come from session memory, and their absence means
    /// this session did not draw the sketch — which is said out loud, not guessed around.
    /// INVARIANT: every route here is a READ; nothing here changes the model.
    /// History: docs/decisions/adapter-sketch.md#set-sketch-refusal</summary>
    private (
        string? State,
        string? StateUnavailable,
        int? ProfileEntities,
        double? ProfileArea,
        string? ProfileAreaUnavailable) ReadSketchAndProfile(string sketchRef)
    {
        string? sketchState = null;
        string? sketchStateUnavailable = null;
        try
        {
            var status = GetSketchStatus(new GetSketchStatusCommand { SketchRef = sketchRef });
            sketchState = $"{status.DefinitionStatus} ({status.NativeStateName ?? "имя не объявлено"}, "
                + $"raw={status.RawState?.ToString() ?? "null"})";
        }
        catch (KompasContractException ex)
        {
            sketchStateUnavailable = "не прочитано: " + ex.Message;
        }

        int? profileEntities = null;
        double? profileArea = null;
        string? profileAreaUnavailable = null;
        if (_sketchProfiles.TryGetValue(sketchRef, out var profile))
        {
            profileEntities = profile.Entities.Count;
            var outcome = profile.Outcome;
            profileArea = outcome.AreaMm2;
            profileAreaUnavailable = outcome.UnavailableReason;
        }

        return (sketchState, sketchStateUnavailable, profileEntities, profileArea, profileAreaUnavailable);
    }

    /// <summary>Feature count that keeps "could not be read" apart from "zero features".</summary>
    /// <remarks>Why not <see cref="CountFeatures"/>: it answers 0 when the collection refuses, and in this
    /// snapshot 0 is a legitimate reading — merging the two would make an unread count look measured.
    /// The route is the same one <c>kompas_get_context</c> uses, including the refresh.
    /// Also read by the dispatcher around a mutation: a REFUSAL that left the feature count HIGHER than
    /// before created a feature and left it in the tree, which the refusal then names.
    /// A document without a 3D model (a drawing, a fragment) has no tree at all: this answers null for it
    /// WITHOUT throwing, so the auxiliary read never cancels the mutation it was only meant to describe.</remarks>
    public int? TryCountFeatures(DocumentEntry document)
    {
        // INVARIANT: the kind is checked BEFORE PartNow(). PartNow() -> Require3D() refuses a drawing with
        // WRONG_DOCUMENT_KIND, and that contract exception is not in the catch below, so it would escape and
        // cancel a mutation that only asked for an answer. A document with no 3D model has no feature tree
        // by construction: null (not applicable), never a throw.
        if (!ModelFeatureTree.Applies(document.Kind))
        {
            return null;
        }

        try
        {
            var collection = (ksEntityCollection)document.PartNow()
                .EntityCollection(KompasObjectTypes.Of(KompasObjectTypes.OperationElement));
            collection.refresh();
            return collection.GetCount();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Body count that keeps "could not be read" apart from "no bodies".</summary>
    /// <remarks><see cref="CountBodies"/> already answers -1 on failure; that value is turned into null
    /// here so the snapshot does not publish a number that only means "not read".</remarks>
    private int? TryCountBodies(DocumentEntry document)
    {
        var count = CountBodies(document);
        return count < 0 ? null : count;
    }

    /// <summary>Extent of the material a through operation traverses, in mm, along the axis the sketch is
    /// normal to. Null when the plane resolves to none of the three model axes: the expectation then stays
    /// "not_computable" rather than comparing a measurement with an invented number.</summary>
    /// <remarks><paramref name="material"/> is the caller-declared body; falling back to <c>GetMainBody()</c>
    /// is kept for operations that name no target, and is why a through cut aimed at a second body was
    /// unverifiable.
    /// History: docs/decisions/adapter-core.md#through-extent-mm</remarks>
    private static double? ThroughExtentMm(DocumentEntry document, ksEntity sketch, ksBody? material)
    {
        try
        {
            var body = material
                ?? (document.PartNow().GetMainBody() is ksBody mainBody ? mainBody : null);
            if (sketch.GetDefinition() is not ksSketchDefinition definition
                || definition.GetPlane() is not ksEntity plane
                || PlaneNormalAxis(plane) is not int axis
                || body is null
                || !body.GetGabarit(out double x1, out double y1, out double z1,
                                    out double x2, out double y2, out double z2))
            {
                return null;
            }

            return axis switch
            {
                0 => Math.Abs(x2 - x1),
                1 => Math.Abs(y2 - y1),
                _ => Math.Abs(z2 - z1),
            };
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>Model axis a plane entity is normal to: o3d_planeXOY→z, o3d_planeXOZ→y, o3d_planeYOZ→x; an
    /// offset plane is resolved through its base plane. A constructed plane or a face carrier deliberately
    /// returns null — guessing its axis would silently redefine what "through" means.</summary>
    private static int? PlaneNormalAxis(ksEntity plane)
    {
        var entity = plane;

        // Two hops cover a plain offset plane; anything deeper is not a case this server creates.
        for (var hop = 0; hop < 2 && entity is not null; hop++)
        {
            switch (entity.type)
            {
                case KompasObjectTypes.PlaneXoy:
                    return 2;
                case KompasObjectTypes.PlaneXoz:
                    return 1;
                case KompasObjectTypes.PlaneYoz:
                    return 0;
                case KompasObjectTypes.PlaneOffset
                    when entity.GetDefinition() is ksPlaneOffsetDefinition offset:
                    entity = offset.GetPlane() as ksEntity;
                    continue;
                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>End-condition <c>etBlind</c> — extrusion "by a given amount".</summary>
    private const short EndConditionBlind = 0;

    /// <summary>End-condition <c>ksEndTypeEnum.etThroughAll</c> — cut through all material.</summary>
    private const short EndConditionThrough = 1;

    /// <summary>Unwraps an edge into a <c>ksEntity</c> for the fillet collection; which of the three routes
    /// works is MEASURED (probe P2.2), returned so the answer names the route. Fillet route:
    /// <c>NewEntity(o3d_fillet=34)</c> → <c>ksFilletDefinition</c> → radius/tangent → <c>array()</c> as
    /// <c>ksEntityCollection</c> → <c>Add(edgeEntity)</c> → <c>Create()</c>; success is not the HRESULT — the
    /// radius is re-read from a fresh definition and the face count must grow by the number of edges.
    /// History: docs/decisions/adapter-core.md#fillet-route-and-unwrap-edge</summary>
    private static (ksEntity Entity, string Route) UnwrapEdgeToEntity(ksEdgeDefinition edge, string reference)
    {
        if (edge is ksEntity asEntity)
        {
            return (asEntity, "уже ksEntity");
        }

        if (edge.GetEntity() is ksEntity owned)
        {
            return (owned, "edge.GetEntity()");
        }

        if (edge.GetOwnerEntity() is ksEntity parent)
        {
            return (parent, "edge.GetOwnerEntity()");
        }

        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            $"Ребро '{reference}' не развернулось в ksEntity ни одним из трёх маршрутов.",
            RetryPolicy.ReacquireContext,
            partialEffects: true);
    }

    public FilletResult Fillet(FilletCommand command)
    {
        if (RequiresVariableRadius(command))
        {
            return FilletVariableRadiusWithRetry(command);
        }

        return EdgeOperationWithRetry(
            command,
            FilletOnce,
            AppendFilletWarning,
            (original, edgeRefs, revision) => original with
            {
                EdgeRefs = edgeRefs,
                ExpectedRevision = revision,
            },
            command.EdgeRefs.Count,
            new[] { FeatureErrorRule.DetailCode, "fillet_on_other_edge" },
            "Скругление",
            "fillet_retry",
            "fillet_retry_not_restored");
    }

    private FilletResult FilletOnce(FilletCommand command)
    {
        var radiusMm = command.RadiusMm!.Value;
        if (command.EdgeRefs is not { Count: > 0 } edgeRefs)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "edge_refs пуст — скруглению нужно сказать, какие рёбра брать.");
        }

        if (!References.TryGet(edgeRefs[0], out var anchor) || anchor is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{edgeRefs[0]}' не найдена в реестре.",
                RetryPolicy.ReacquireContext);
        }

        var document = RequireDocument(anchor.DocumentId);
        var revisionBefore = document.Revision;
        var volumeBefore = ReadVolume(document);
        var facesBefore = CountFaces(document);
        var bodiesBefore = CountBodies(document);
        // INVARIANT: with several bodies the pre-call state is every body's own volume and face count;
        // one body keeps the attempt-1 reads unchanged.
        var bodyStatesBefore = bodiesBefore > 1 ? ReadEdgeBodyStates(document) : null;

        var entities = new List<ksEntity>();
        var unwrapRoutes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in edgeRefs)
        {
            var stored = References.Require(reference, document.Id, document.Revision);
            if (stored.Payload is not ksEdgeDefinition edge)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Ссылка '{reference}' указывает не на ребро (kind={stored.Kind}).",
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            // The fillet collection takes entities, not definition interfaces, and which of the three
            // unwrappings yields one was measured (probe P2.2). Each route is tried once and named.
            var unwrapped = UnwrapEdgeToEntity(edge, reference);
            entities.Add(unwrapped.Entity);
            unwrapRoutes.Add(unwrapped.Route);
        }

        var feature = (ksEntity)document.PartNow().NewEntity(KompasObjectTypes.Of(KompasObjectTypes.Fillet));
        if (feature.GetDefinition() is not ksFilletDefinition definition)
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Определение скругления вернуло {feature.GetDefinition()?.GetType().Name ?? "null"} вместо ksFilletDefinition.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        // The edge LINES are taken before the mutation: after the fillet the edge itself is gone, and the
        // line is what the new cylinder must lie along. Taken here so that a later refusal can compare the
        // surface against the very edge that was presented.
        var requestedLines = EdgeLines(entities, edgeRefs);
        var before = new EdgeOperationSnapshot(
            revisionBefore, volumeBefore, (int?)facesBefore, bodiesBefore, requestedLines,
            bodyStatesBefore);

        definition.radius = radiusMm;
        definition.tangent = false;

        if (definition.array() is not ksEntityCollection array)
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "ksFilletDefinition.array() вернул не ksEntityCollection: рёбра подать некуда.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        var added = 0;
        foreach (var entity in entities)
        {
            if (array.Add(entity))
            {
                added++;
            }
        }

        if (added != entities.Count)
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Скругление не настроено: array().Add принял {added} рёбер из {entities.Count}.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["added"] = added, ["requested"] = entities.Count });
        }

        ClearKompasResult(document);
        if (!feature.Create())
        {
            var refusalDetails = new Dictionary<string, object?>();
            AddKompasFailure(refusalDetails, ReadKompasFailure(document));
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Entity.Create() скругления вернул false: признак не появился.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: refusalDetails);
        }

        SettleAfterMutation(document);
        BumpRevision(document, "fillet");

        // The feature reference is minted BEFORE any refusal, not after it: a refused call must still be
        // able to NAME the feature it left in the tree, so the client can delete it. The same order as
        // kompas_extrude, whose refusal carries the feature the caller must remove.
        var featureReference = ReferenceForObject("feature", document, feature);

        // The feature's OWN state decides, not Create()=true: a fillet can stay in the tree carrying a
        // kernel error. The reference is registered above, so the refusal names the feature to remove.
        // History: docs/decisions/adapter-features.md#feature-error-refusal
        RequireNoFeatureError(document, feature, featureReference.Id, "Скругление",
            extraDetails: () => new Dictionary<string, object?>
            {
                ["failure_snapshot"] = EdgeFailureSnapshot(FeatureErrorRule.DetailCode, featureReference.Id,
                    SafeString(() => feature.name), before, document),
            });

        var volumeAfter = ReadVolume(document);
        var facesAfter = CountFaces(document);
        var bodiesAfter = CountBodies(document);

        // Read the radius back through a NEW definition object: the one held during configuration
        // could be a cached RCW, and "we set it" is not evidence that the model stored it.
        var radiusReadBack = (feature.GetDefinition() as ksFilletDefinition)?.radius;

        var checks = new List<NamedCheck>
        {
            new("edges_applied", added == entities.Count,
                Observed: added.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Expected: entities.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("radius_read_back", radiusReadBack is double read && Math.Abs(read - radiusMm) <= 1e-6,
                Observed: radiusReadBack?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) ?? "не читается",
                Expected: radiusMm.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)),
            new("face_count_grew", FaceCountGrowth.Grew(facesBefore, facesAfter),
                Observed: FaceCountGrowth.Observed(facesBefore, facesAfter),
                Expected: FaceCountGrowth.Expected(facesBefore)),
            new("body_count_unchanged", bodiesAfter == bodiesBefore,
                Observed: bodiesAfter.ToString(System.Globalization.CultureInfo.InvariantCulture), Expected: "число тел не изменилось"),
        };

        // INVARIANT: a measured no-op is not a result, and this refusal comes BEFORE the declared-expectation
        // comparison - that comparison is the geometry check of an operation that HAPPENED, so a declared
        // mismatch must not mask "the route did not take". MEASURED: Create() returned true and the feature
        // stayed in the tree while the volume did not move, so the fillet the caller asked for is NOT in the
        // body and no level of success may be reported. The VOLUME decides it, not the face count: a fillet
        // always moves material, so an unchanged volume means it never reached the body, and a moved face
        // count is the mark the kernel leaves behind.
        // History: docs/decisions/adapter-features.md#fillet-no-geometry-change
        var volumeDelta = volumeBefore is double volumeWas && volumeAfter is double volumeNow
            ? volumeNow - volumeWas
            : (double?)null;
        if (BodyChangePolicy.MaterialUnchanged(volumeDelta, volumeBefore))
        {
            throw new KompasContractException(
                ErrorCodes.NoGeometryChange,
                "Скругление создано (Create=true), но тело не изменилось объёмом: "
                + "объём " + Num(volumeBefore) + " → " + Num(volumeAfter) + " при пороге шума "
                + BodyChangePolicy.VolumeNoiseMm3.ToString("0.#####e+0",
                    System.Globalization.CultureInfo.InvariantCulture)
                + " мм³, граней " + Num(facesBefore) + " → " + Num(facesAfter)
                + ", тел " + Num(bodiesBefore) + " → " + Num(bodiesAfter) + ". Признак ОСТАЛСЯ в дереве, "
                + "а тело его не удерживает: так КОМПАС ведёт себя, когда признак не применяется к телу. "
                + "Успехом это быть не может. Удалите признак вызовом kompas_delete_feature по feature_ref "
                + "и повторите скругление.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["code"] = "fillet_not_applied",
                    ["feature_ref"] = ToDto(featureReference, FilletSemantic(radiusMm, entities.Count)).Id,
                    ["radius_mm"] = radiusMm,
                    ["edge_count"] = entities.Count,
                    ["volume_before_mm3"] = volumeBefore,
                    ["volume_after_mm3"] = volumeAfter,
                    ["volume_noise_mm3"] = BodyChangePolicy.VolumeNoiseMm3,
                    ["face_count_before"] = facesBefore,
                    ["face_count_after"] = facesAfter,
                    ["body_count_before"] = bodiesBefore,
                    ["body_count_after"] = bodiesAfter,
                    ["edge_unwrap_routes"] = string.Join(", ", unwrapRoutes),
                    ["failure_snapshot"] = EdgeFailureSnapshot("fillet_not_applied", featureReference.Id,
                        SafeString(() => feature.name), before, document),
                });
        }

        // The surface must lie along the edge that was ASKED FOR, and this is checked by PLACEMENT, not by
        // volume: on a body whose corners are equivalent a fillet moved to another corner keeps the volume
        // within the declared expectation, and the client would receive `succeeded` for geometry it never
        // asked for. The check stands BEFORE the declared-expectation comparison for the same reason the
        // no-op refusal does: that comparison is the geometry check of an operation that HAPPENED.
        // History: docs/decisions/adapter-features.md#fillet-on-other-edge
        var placement = CheckFilletPlacement(document, requestedLines, radiusMm, featureReference.Id);
        if (placement.Refused)
        {
            var placementDetails = new Dictionary<string, object?>(placement.Details)
            {
                ["failure_snapshot"] = EdgeFailureSnapshot(
                    placement.Code ?? "fillet_on_other_edge", featureReference.Id,
                    SafeString(() => feature.name), before, document),
            };
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                placement.Message!,
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: placementDetails);
        }

        // The SIGN of the change is NOT asserted: a fillet REMOVES material on a convex edge and ADDS it on
        // a reflex one (the material-side note in the API notes), so "the volume went down" is not a
        // property of a correct fillet. What is asserted is that the volume MOVED at all, and the placement
        // check above says WHERE the surface went.
        // History: docs/decisions/adapter-features.md#fillet-on-other-edge
        var volumeMoved = BodyChangePolicy.VolumeMoved(volumeDelta, volumeBefore);
        var volumePairRead = volumeBefore is double && volumeAfter is double;
        // The declared delta is the geometry check of this tool: a mismatch is a REFUSAL, an unreadable
        // pair is a NAMED gap (docs/decisions/adapter-core.md#declared-expectation-rule).
        var measuredDelta = volumeBefore is double vBefore && volumeAfter is double vAfter
            ? vBefore - vAfter
            : (double?)null;
        var declared = DeclaredExpectation.Evaluate(
            command.ExpectedVolumeDeltaMm3, measuredDelta, () => ReReadDelta(volumeBefore, document));
        if (declared.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "volume_delta", declared);
        }
        else if (volumePairRead)
        {
            // Direction only, and only when BOTH volumes were read: an unread pair is not a failed
            // check, it is an unperformed one (the reason travels in unverified_aspects).
            checks.Add(new NamedCheck(
                "volume_delta",
                volumeMoved,
                Observed: (volumeBefore!.Value - volumeAfter!.Value)
                    .ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                Expected: "не задано — проверено только изменение объёма"));
        }

        // Geometry is confirmed when the stored parameter reads back, the topology GREW, the material
        // moved, and — if the caller supplied one — the analytic volume matched. Anything less stays
        // "call_returned" with the FAILED check named. A growth, not "+N faces": a fillet that meets at
        // a vertex leaves a corner surface, so the count of new faces is not the count of edges.
        // History: docs/decisions/adapter-features.md#face-count-growth-rule
        var numericMatch = declared.IsDeclared ? declared.IsConfirmed : (bool?)null;
        var geometryConfirmed = radiusReadBack is double confirmed
            && Math.Abs(confirmed - radiusMm) <= 1e-6
            && checks.Exists(c => c.Name == "face_count_grew" && c.Passed)
            && volumeMoved
            && numericMatch is not false;

        var unverified = new List<string>();
        unverified.AddRange(placement.Unverified);
        if (declared.IsUnverifiable)
        {
            unverified.Add(DeclaredExpectation.UnverifiableReason("уменьшение объёма", declared));
        }
        else if (declared.IsNotConfirmed)
        {
            unverified.Add(DeclaredExpectation.NotConfirmedReason("уменьшение объёма", declared));
        }
        else if (!volumePairRead)
        {
            unverified.Add(
                "volume_delta_not_computable — объём до или после операции не прочитан: ни аналитическое "
                + "ожидание, ни направление изменения материала проверить нечем");
        }
        else if (!geometryConfirmed)
        {
            // The reason NAMES the check that lowered the level; a PASSED volume_delta is never one.
            unverified.AddRange(UnconfirmedChecks.Of(checks, "radius_read_back", "face_count_grew", "volume_delta"));
        }
        if (!declared.IsDeclared)
        {
            unverified.Add("expected_volume_delta_not_supplied — аналитическое ожидание дельты не задавал вызывающий, численного доказательства нет");
        }

        return new FilletResult(
            ToDto(featureReference, FilletSemantic(radiusMm, entities.Count)),
            entities.Count,
            radiusReadBack,
            bodiesAfter,
            volumeAfter,
            new VerificationDto(
                geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            string.Join(", ", unwrapRoutes),
            Warnings: DeclaredExpectation.Warnings(declared));
    }

    /// <summary>The one human-readable name of a created fillet, shared by the result and the refusal so
    /// both name the SAME feature.</summary>
    private static string FilletSemantic(double radiusMm, int edgeCount) =>
        $"fillet r{radiusMm:0.###} × {edgeCount}";

    /// <summary>Chamfer over the explicitly referenced edges of the final body (docs/05 SM-11).</summary>
    /// <remarks>Route MEASURED on v24: <c>NewEntity(o3d_chamfer=33)</c> → <c>ksChamferDefinition</c> →
    /// <c>SetChamferParam(transfer, d1, d2)</c> → <c>array()</c> as <c>ksEntityCollection</c> →
    /// <c>Add(edge)</c> → <c>Create()</c> → <c>RebuildDocument()</c>. Success is not <c>Create()</c>:
    /// parameter, face count and volume are re-read; a zero leg is refused before COM (F.12).
    /// History: docs/decisions/adapter-core.md#chamfer-route</remarks>
    public ChamferResult Chamfer(ChamferCommand command)
    {
        return EdgeOperationWithRetry(
            command,
            ChamferOnce,
            AppendChamferWarning,
            (original, edgeRefs, revision) => original with
            {
                EdgeRefs = edgeRefs,
                ExpectedRevision = revision,
            },
            command.EdgeRefs.Count,
            new[] { FeatureErrorRule.DetailCode, "chamfer_on_other_edge" },
            "Фаска",
            "chamfer_retry",
            "chamfer_retry_not_restored");
    }

    private ChamferResult ChamferOnce(ChamferCommand command)
    {
        if (command.EdgeRefs is not { Count: > 0 } edgeRefs)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "edge_refs пуст — фаске нужно сказать, какие рёбра брать.");
        }

        ValidateChamferMode(command);

        if (!References.TryGet(edgeRefs[0], out var anchor) || anchor is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{edgeRefs[0]}' не найдена в реестре.",
                RetryPolicy.ReacquireContext);
        }

        var document = RequireDocument(anchor.DocumentId);
        var volumeBefore = ReadVolume(document);
        var facesBefore = CountFaces(document);
        var bodiesBefore = CountBodies(document);
        // INVARIANT: with several bodies the pre-call state is every body's own volume and face count;
        // one body keeps the attempt-1 reads unchanged.
        var bodyStatesBefore = bodiesBefore > 1 ? ReadEdgeBodyStates(document) : null;

        // The state the mutation starts from, read BEFORE the feature exists: a refusal must name the
        // revision and the edge count it began with, and neither is recoverable after the mutation.
        var revisionBefore = document.Revision;
        var planesBefore = ReadSurfaceShapes(document);
        var edgesBefore = BodyEdgeCount(document);

        var entities = new List<ksEntity>();
        var unwrapRoutes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in edgeRefs)
        {
            var stored = References.Require(reference, document.Id, document.Revision);
            if (stored.Payload is not ksEdgeDefinition edge)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Ссылка '{reference}' указывает не на ребро (kind={stored.Kind}).",
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            // As with the fillet: the feature collection accepts an entity, not a definition interface, and
            // which of the three unwrappings yields one is MEASURED (P2.2), not assumed. Each route is named
            // in the answer.
            var unwrapped = UnwrapEdgeToEntity(edge, reference);
            entities.Add(unwrapped.Entity);
            unwrapRoutes.Add(unwrapped.Route);
        }

        if (command.Mode == ChamferMode.DistanceAngle)
        {
            // ksChamferDefinition has no angle at all (MEASURED by probe F), so this mode goes by the only
            // known route — IChamfer.Angle in API7 of the same session.
            return ChamferByAngle(
                document, entities, command, volumeBefore, facesBefore, bodiesBefore, unwrapRoutes,
                bodyStatesBefore);
        }

        var feature = (ksEntity)document.PartNow().NewEntity(KompasObjectTypes.Of(KompasObjectTypes.Chamfer));
        if (feature.GetDefinition() is not ksChamferDefinition definition)
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Определение фаски вернуло {feature.GetDefinition()?.GetType().Name ?? "null"} вместо ksChamferDefinition.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        var distance2 = command.Distance2Mm ?? command.Distance1Mm;
        if (!definition.SetChamferParam(command.Direction, command.Distance1Mm, distance2))
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "SetChamferParam вернул false: катеты не приняты, признак не создавался.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        if (definition.array() is not ksEntityCollection array)
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "ksChamferDefinition.array() вернул не ksEntityCollection: рёбра подать некуда.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        var added = 0;
        foreach (var entity in entities)
        {
            if (array.Add(entity))
            {
                added++;
            }
        }

        if (added != entities.Count)
        {
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Фаска не настроена: array().Add принял {added} рёбер из {entities.Count}.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["added"] = added, ["requested"] = entities.Count });
        }

        // The edge LINES, taken before the mutation: after the chamfer the edge itself is gone, and the line
        // is what the new plane must lie along. Same capture as on the fillet.
        var requestedLines = EdgeLines(entities, edgeRefs);
        var before = new EdgeOperationSnapshot(
            revisionBefore, volumeBefore, (int?)facesBefore, bodiesBefore, requestedLines,
            bodyStatesBefore);

        ClearKompasResult(document);
        if (!feature.Create())
        {
            // The feature's error number is what KOMPAS reports for the reason this very creation failed
            // (objectError was MEASURED by probe L as a readable feature-state field); returning
            // "Create()=false" silently without it would leave the caller guessing.
            var objectError = (feature.GetFeature() as ksFeature)?.objectError;
            var refusalDetails = new Dictionary<string, object?> { ["object_error"] = objectError };
            AddKompasFailure(refusalDetails, ReadKompasFailure(document));
            ComApartment.Release(feature);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Entity.Create() фаски вернул false: признак не появился." +
                (objectError is int code && code != 0 ? $" objectError={code}." : string.Empty),
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: refusalDetails);
        }

        SettleAfterMutation(document);
        BumpRevision(document, "chamfer");

        // Registered BEFORE the placement check, not after it: a refusal must be able to NAME the feature it
        // left in the tree, so the client can delete it — the same order as kompas_fillet and kompas_extrude.
        var reference2 = ReferenceForObject("feature", document, feature);

        // The feature's OWN state decides, not Create()=true: a chamfer can stay in the tree carrying a
        // kernel error. The reference is registered above, so the refusal names the feature to remove.
        // History: docs/decisions/adapter-features.md#feature-error-refusal
        RequireNoFeatureError(document, feature, reference2.Id, "Фаска",
            extraDetails: () => new Dictionary<string, object?>
            {
                ["failure_snapshot"] = EdgeFailureSnapshot(FeatureErrorRule.DetailCode, reference2.Id,
                    SafeString(() => feature.name), before, document),
            });

        var volumeAfter = ReadVolume(document);
        var facesAfter = CountFaces(document);
        var bodiesAfter = CountBodies(document);

        // Re-read from a NEW definition object: the one written through may be a cached view, and "we called
        // SetChamferParam" is not evidence that the model stored it (the same standard as G03 and the support
        // edit in L11).
        var readBack = (feature.GetDefinition() as ksChamferDefinition) is var fresh && fresh is not null
            ? ReadChamferParam(fresh)
            : null;

        var checks = new List<NamedCheck>
        {
            new("edges_applied", added == entities.Count,
                Observed: added.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Expected: entities.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("parameters_read_back", readBack is not null
                && Math.Abs(readBack.Distance1Mm - command.Distance1Mm) <= 1e-6
                && Math.Abs(readBack.Distance2Mm - distance2) <= 1e-6
                && readBack.Transfer == command.Direction,
                Observed: readBack is null
                    ? "GetChamferParam не читается"
                    : $"transfer={readBack.Transfer} d1={readBack.Distance1Mm:0.####} d2={readBack.Distance2Mm:0.####}",
                Expected: $"transfer={command.Direction} d1={command.Distance1Mm:0.####} d2={distance2:0.####}"),
            new("face_count_grew", FaceCountGrowth.Grew(facesBefore, facesAfter),
                Observed: FaceCountGrowth.Observed(facesBefore, facesAfter),
                Expected: FaceCountGrowth.Expected(facesBefore)),
            new("body_count_unchanged", bodiesAfter == bodiesBefore,
                Observed: bodiesAfter.ToString(System.Globalization.CultureInfo.InvariantCulture), Expected: "число тел не изменилось"),
        };

        // The SIGN of the change is NOT asserted here either: a chamfer REMOVES material on a convex edge
        // and ADDS it on a reflex one, so "the volume went down" is not a property of a correct chamfer.
        var volumeMoved = BodyChangePolicy.VolumeMoved(
            volumeBefore is double cb && volumeAfter is double ca ? ca - cb : null, volumeBefore);
        var volumePairRead = volumeBefore is double && volumeAfter is double;

        // INVARIANT: a measured no-op is not a result, and it is refused BEFORE the placement check so that
        // the client gets the PRECISE reason - "the feature is in the tree and the body does not hold it" is
        // a different finding from "the surface is on another edge", and they must not share a code.
        // MEASURED: a chamfer on a reflex edge stays in the tree while the volume does not move, so the
        // chamfer the caller asked for is NOT in the body. The VOLUME decides it, not the face count: a
        // chamfer always moves material, so an unchanged volume means it never reached the body, and a moved
        // face count is the mark left behind, not the chamfer.
        // History: docs/decisions/adapter-features.md#chamfer-not-applied
        var chamferDelta = volumeBefore is double chamferWas && volumeAfter is double chamferNow
            ? chamferNow - chamferWas
            : (double?)null;
        if (BodyChangePolicy.MaterialUnchanged(chamferDelta, volumeBefore))
        {
            throw new KompasContractException(
                ErrorCodes.NoGeometryChange,
                "Фаска создана (Create=true), но тело не изменилось объёмом: "
                + "объём " + Num(volumeBefore) + " → " + Num(volumeAfter) + " при пороге шума "
                + BodyChangePolicy.VolumeNoiseMm3.ToString("0.#####e+0",
                    System.Globalization.CultureInfo.InvariantCulture)
                + " мм³, граней " + Num(facesBefore) + " → " + Num(facesAfter)
                + ", тел " + Num(bodiesBefore) + " → " + Num(bodiesAfter) + ". Признак ОСТАЛСЯ в дереве, "
                + "а тело его не удерживает: так КОМПАС ведёт себя, когда признак не применяется к телу. "
                + "Успехом это быть не может. Удалите признак вызовом kompas_delete_feature по feature_ref "
                + "и повторите фаску.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["code"] = "chamfer_not_applied",
                    ["feature_ref"] = reference2.Id,
                    ["distance1_mm"] = command.Distance1Mm,
                    ["distance2_mm"] = distance2,
                    ["edge_count"] = entities.Count,
                    ["volume_before_mm3"] = volumeBefore,
                    ["volume_after_mm3"] = volumeAfter,
                    ["volume_noise_mm3"] = BodyChangePolicy.VolumeNoiseMm3,
                    ["face_count_before"] = facesBefore,
                    ["face_count_after"] = facesAfter,
                    ["body_count_before"] = bodiesBefore,
                    ["body_count_after"] = bodiesAfter,
                    ["failure_snapshot"] = EdgeFailureSnapshot("chamfer_not_applied", reference2.Id,
                        SafeString(() => feature.name), before, document),
                });
        }

        // The plane must cut the two faces that meet at the edge that was ASKED FOR. Placement, not volume:
        // on a body whose corners are equivalent a chamfer moved to another corner keeps the volume inside
        // the declared expectation, and the client would receive `succeeded` for geometry it never asked for.
        // It stands BEFORE the declared-expectation comparison — that comparison is the geometry check of an
        // operation that HAPPENED.
        // History: docs/decisions/adapter-features.md#fillet-on-other-edge
        var placement = CheckChamferPlacement(
            document, requestedLines, command.Distance1Mm, distance2, reference2.Id,
            new FeatureCallSnapshot(revisionBefore, planesBefore, edgesBefore,
                SafeString(() => feature.name)));
        if (placement.Refused)
        {
            var placementDetails = new Dictionary<string, object?>(placement.Details)
            {
                ["failure_snapshot"] = EdgeFailureSnapshot(
                    placement.Code ?? "chamfer_on_other_edge", reference2.Id,
                    SafeString(() => feature.name), before, document),
            };
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                placement.Message!,
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: placementDetails);
        }
        // The declared delta is the geometry check of this tool: a mismatch is a REFUSAL, an unreadable
        // pair is a NAMED gap (docs/decisions/adapter-core.md#declared-expectation-rule).
        var measuredDelta = volumeBefore is double vBefore && volumeAfter is double vAfter
            ? vBefore - vAfter
            : (double?)null;
        var declared = DeclaredExpectation.Evaluate(
            command.ExpectedVolumeDeltaMm3, measuredDelta, () => ReReadDelta(volumeBefore, document));
        if (declared.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "volume_delta", declared);
        }
        else if (volumePairRead)
        {
            // Direction only, and only when BOTH volumes were read: an unread pair is an unperformed
            // check, not a failed one.
            checks.Add(new NamedCheck(
                "volume_delta",
                volumeMoved,
                Observed: (volumeBefore!.Value - volumeAfter!.Value)
                    .ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                Expected: "не задано — проверено только изменение объёма"));
        }

        // Geometry is confirmed when the legs read back, the topology GREW, the material moved and — if
        // the caller supplied one — the analytic volume matched. A growth, not "+N faces": a chamfer that
        // meets at a vertex leaves a corner face, so the count of new faces is not the count of edges.
        // History: docs/decisions/adapter-features.md#face-count-growth-rule
        var numericMatch = declared.IsDeclared ? declared.IsConfirmed : (bool?)null;
        var parametersStored = readBack is not null
            && Math.Abs(readBack.Distance1Mm - command.Distance1Mm) <= 1e-6
            && Math.Abs(readBack.Distance2Mm - distance2) <= 1e-6;
        var geometryConfirmed = parametersStored
            && checks.Exists(c => c.Name == "face_count_grew" && c.Passed)
            && volumeMoved
            && numericMatch is not false;

        var unverified = new List<string>();
        unverified.AddRange(placement.Unverified);
        if (declared.IsUnverifiable)
        {
            unverified.Add(DeclaredExpectation.UnverifiableReason("уменьшение объёма", declared));
        }
        else if (declared.IsNotConfirmed)
        {
            unverified.Add(DeclaredExpectation.NotConfirmedReason("уменьшение объёма", declared));
        }
        else if (!volumePairRead)
        {
            unverified.Add(
                "volume_delta_not_computable — объём до или после операции не прочитан: ни аналитическое "
                + "ожидание, ни направление изменения материала проверить нечем");
        }
        else if (!geometryConfirmed)
        {
            // The reason NAMES the check that lowered the level; a PASSED volume_delta is never one.
            unverified.AddRange(UnconfirmedChecks.Of(checks, "parameters_read_back", "face_count_grew", "volume_delta"));
        }

        if (!declared.IsDeclared)
        {
            unverified.Add("expected_volume_delta_not_supplied — аналитическое ожидание дельты не задавал вызывающий, численного доказательства нет");
        }

            return new ChamferResult(
            ToDto(reference2, $"chamfer {command.Distance1Mm:0.###}×{distance2:0.###} × {entities.Count}"),
            entities.Count,
            readBack?.Distance1Mm,
            readBack?.Distance2Mm,
            readBack?.Transfer,
            bodiesAfter,
            volumeAfter,
            new VerificationDto(
                geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            string.Join(", ", unwrapRoutes),
            Warnings: DeclaredExpectation.Warnings(declared));
    }

    /// <summary>"Field ↔ mode" rules. Rejected before COM: KOMPAS accepts a zero leg and creates a feature
    /// with zero faces at unchanged volume (probe F.12), so an "invalid parameter" must reach us rather than
    /// become silently applied geometry.</summary>
    private static void ValidateChamferMode(ChamferCommand command)
    {
        if (command.Distance1Mm <= 0d || command.Distance2Mm is <= 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Катеты фаски обязаны быть положительными: КОМПАС принимает ноль и создаёт признак " +
                "с нулевыми гранями при неизменном объёме (измерено пробой F.12), а это не фаска.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["distance1_mm"] = command.Distance1Mm,
                    ["distance2_mm"] = command.Distance2Mm,
                });
        }

        switch (command.Mode)
        {
            case ChamferMode.TwoDistances when command.AngleDeg is not null:
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "angle_mm здесь негде быть: при mode=two_distances угол не задаётся. " +
                    "Способ «расстояние и угол» — mode=distance_angle.",
                    RetryPolicy.Never);
            case ChamferMode.DistanceAngle when command.AngleDeg is not double angle
                                               || angle <= 0d || angle >= 90d:
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "При mode=distance_angle нужен angle_deg в интервале (0; 90): вне его фаска " +
                    "либо вырождается в грань, либо не строится вовсе.",
                    RetryPolicy.Never);
            case ChamferMode.DistanceAngle when command.Distance2Mm is not null:
                // The second leg cannot be expressed in this mode: API7 takes Distance1 and Angle. Accepting a
                // number and ignoring it would pass off as applied a parameter that was requested and not
                // obtained.
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "При mode=distance_angle поле distance2_mm запрещено: сторону задаёт angle_deg " +
                    "(второй катет = distance1·tg угла, измерено пробой F.10).",
                    RetryPolicy.Never);
        }
    }

    /// <summary>Legs and side flag re-read from the definition. A record, not a tuple: "did not read" must
    /// differ from "read as zero", and a nullable tuple cannot express that.</summary>
    private sealed record ChamferParam(bool Transfer, double Distance1Mm, double Distance2Mm);

    private static ChamferParam? ReadChamferParam(ksChamferDefinition definition)
    {
        try
        {
            if (!definition.GetChamferParam(out var transfer, out var distance1, out var distance2))
            {
                return null;
            }

            return new ChamferParam(transfer, distance1, distance2);
        }
        catch (Exception ex) when (ex is COMException)
        {
            return null;
        }
    }

    /// <summary>Face count of the final main body; null when the body cannot be read.</summary>
    private static double? CountFaces(DocumentEntry document)
    {
        try
        {
            return document.PartNow().GetMainBody() is ksBody body
                && body.FaceCollection() is ksFaceCollection faces
                    ? faces.GetCount()
                    : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    public sealed record FilletResult(
        ReferenceDto FeatureRef,
        int EdgeCount,
        double? RadiusReadBackMm,
        int BodyCount,
        double? VolumeMm3,
        VerificationDto Verification,
        string EdgeUnwrapRoute,
        IReadOnlyList<string>? Warnings = null,
        bool? VariableRadiusOn = null,
        string? VariableRadiusBuildingType = null,
        int? VariableRadiusCount = null,
        IReadOnlyList<FilletVariablePointDto>? VariableRadiusPoints = null,
        IReadOnlyList<string>? CreatedPointRefs = null);

    /// <summary>Full-fillet creation result (SM-10): groups, measured radius and the proof of the new face.</summary>
    public sealed record FullFilletResult(
        ReferenceDto FeatureRef,
        int? Side1FaceCount,
        int? Side2FaceCount,
        int? CenterFaceCount,
        bool? TangentReadBack,
        double? RadiusMm,
        int BodyCount,
        double? VolumeMm3,
        VerificationDto Verification,
        IReadOnlyList<string>? Warnings = null);

    /// <summary>Chamfer result. The legs are returned re-read from the model, not as passed: "we called
    /// SetChamferParam" is not a geometric fact. <c>feature_ref</c> is empty when the feature was created but
    /// is not visible in the API5 tree.</summary>
    public sealed record ChamferResult(
        ReferenceDto? FeatureRef,
        int EdgeCount,
        double? Distance1ReadBackMm,
        double? Distance2ReadBackMm,
        bool? TransferReadBack,
        int BodyCount,
        double? VolumeMm3,
        VerificationDto Verification,
        string EdgeUnwrapRoute,
        IReadOnlyList<string>? Warnings = null);

    /// <summary>How many times one rebuild request may be repeated before stability is declared
    /// unestablished. A rebuild recomputes what is already built, so the FIRST attempt is expected to
    /// leave the volume alone; the bound exists only so that a model that never settles is reported
    /// instead of looping. History: docs/decisions/adapter-core.md#rebuild-verify</summary>
    private const int RebuildAttemptLimit = 3;

    /// <summary>Rebuild until the state is settled; returns the start state, the last state and attempts.</summary>
    /// <remarks>INVARIANT: a settle stops on EITHER of two facts: the reading returned to the value the
    /// settle started from, or two CONSECUTIVE readings agree. Both are needed - MEASURED: comparing only
    /// against the starting value never settles when that value is itself unstable, and a fixed point
    /// alone can be the state a control rebuild took the operation's effect away on.
    /// <paramref name="build"/> repeats the route's own build call, and <c>Ok</c> is the answer of the
    /// LAST documented call. DOC: ipart7_rebuildmodel.html, ksdocument3d_rebuilddocument.html
    /// History: docs/decisions/adapter-core.md#rebuild-verify, docs/decisions/adapter-features.md#hole-settle</remarks>
    private (RebuildSettlementOutcome Outcome, bool Ok) SettleRebuild(
        DocumentEntry document,
        Action? build = null,
        SettleDirection direction = SettleDirection.Any)
    {
        var baseline = ReadVolume(document);
        var previous = baseline;
        var lowest = baseline;
        var attempts = 0;
        double? observed = baseline;
        var stable = false;
        var ok = false;
        var readings = new List<double?>();
        while (attempts < RebuildAttemptLimit)
        {
            // The route's own build call FIRST: a pending API7 feature is applied by RebuildModel, and a
            // document rebuild alone left the model on a state its own next build moved.
            build?.Invoke();
            ok = document.Document3D.RebuildDocument();
            if (!ok)
            {
                break;
            }

            document.Document3D.UpdateDocumentParam();
            attempts++;
            observed = ReadVolume(document);
            readings.Add(observed);
            lowest = RebuildSettlement.Lowest(lowest, observed);
            // An unreadable side stops the loop: repeating cannot compare what was never read.
            if (previous is null || observed is null)
            {
                break;
            }

            if (RebuildSettlement.Reached(baseline, previous, observed)
                && RebuildSettlement.Acceptable(direction, lowest, observed))
            {
                stable = true;
                break;
            }

            previous = observed;
        }

        return (new RebuildSettlementOutcome(attempts, baseline, observed, stable, readings), ok);
    }

    /// <summary>Rebuild the model from its feature tree.</summary>
    /// <remarks>INVARIANT: a rebuild recomputes the model that is already built, so the document volume
    /// must not move. MEASURED: one RebuildDocument() can leave a feature unapplied - the document then
    /// answers a volume larger by exactly the wall of one hole - and the NEXT rebuild restores it. The
    /// call is therefore repeated until two readings in a row agree, and what that took is published in
    /// the context's unverified_aspects rather than hidden.
    /// History: docs/decisions/adapter-core.md#rebuild-verify</remarks>
    public RebuildResult Rebuild(RebuildCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var unverified = new List<string>();
        var (settle, ok) = SettleRebuild(document);
        var attempts = settle.Attempts;
        if (!ok)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "RebuildDocument() вернул false.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["rebuild_attempts"] = attempts + 1 });
        }

        var note = settle.Note;
        if (note is not null)
        {
            unverified.Add(note);
        }

        // A rebuild is exactly the case where handles from the previous revision must stop
        // resolving: the solver may have produced different faces and edges.
        BumpRevision(document, "rebuild", invalidateAll: true);
        return new RebuildResult(document.Revision,
            Context(document, includeTopology: false, extraUnverified: unverified));
    }

    // ---------------------------------------------------------------------------------------------
    // Reading structure and geometry
    // ---------------------------------------------------------------------------------------------

    public IReadOnlyList<FeatureRowDto> ListFeatures(ListFeaturesCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var rows = new List<FeatureRowDto>();

        var collection = (ksEntityCollection)document.PartNow().EntityCollection(KompasObjectTypes.Of(KompasObjectTypes.OperationElement));
        for (var i = 0; i < collection.GetCount(); i++)
        {
            if (collection.GetByIndex(i) is not ksEntity entity)
            {
                continue;
            }

            rows.Add(new FeatureRowDto
            {
                FeatureRef = ReferenceForObject("feature", document, entity).Id,
                Type = entity.type.ToString(),
                Name = entity.name ?? string.Empty,
                State = SafeIsCreated(entity),
                SketchRef = SketchRefOfFeature(document, entity),
            });
        }

        // MEASURED: a thread designation (SM-08) does NOT appear in the operation collection (110) — after
        // it is created the collection still holds only the extrusion — so its own tree collection (58) is
        // listed too. Without this row a reopened document offers no way to reach the designation at all.
        if (document.PartNow().EntityCollection(KompasObjectTypes.Of(KompasObjectTypes.Thread))
            is ksEntityCollection threads)
        {
            for (var i = 0; i < threads.GetCount(); i++)
            {
                if (threads.GetByIndex(i) is not ksEntity thread)
                {
                    continue;
                }

                rows.Add(new FeatureRowDto
                {
                    FeatureRef = ReferenceForObject("feature", document, thread).Id,
                    Type = thread.type.ToString(),
                    Name = thread.name ?? string.Empty,
                    State = SafeIsCreated(thread),
                    Family = ThreadRules.Family,
                });
            }
        }

        return rows;
    }

    /// <summary>Reference to the sketch an extrusion is built on, or null when the feature has none or the
    /// read-back fails.</summary>
    /// <remarks>The reference is the session's own live one for that sketch when it has one, and a
    /// freshly minted one otherwise: a handle stored before a rebuild is dropped by the registry, and
    /// minting on demand is what makes the row usable on a reopened document. A failure to read the
    /// sketch is reported as null, not an error — <c>kompas_list_features</c>
    /// must keep listing a document whose features it cannot fully describe.</remarks>
    private string? SketchRefOfFeature(DocumentEntry document, ksEntity entity)
    {
        try
        {
            var sketch = entity.GetDefinition() switch
            {
                ksBaseExtrusionDefinition b => b.GetSketch() as ksEntity,
                ksBossExtrusionDefinition s => s.GetSketch() as ksEntity,
                ksCutExtrusionDefinition c => c.GetSketch() as ksEntity,
                _ => null,
            };

            return sketch is null
                ? null
                : ReferenceForObject("sketch", document, sketch).Id;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>The live references of the bodies of a PART as the model stands NOW — what a mutation
    /// answer publishes so the client need not re-list the bodies before its next operation.</summary>
    /// <remarks>INVARIANT: a kind with no addressable body collection answers <c>null</c> (NOT APPLICABLE:
    /// an assembly addresses components, a drawing has no model), and a read that failed answers
    /// <c>null</c> with the reason in <paramref name="unverified"/> — an empty list would read as "the part
    /// has no bodies". The counts of faces and edges are deliberately NOT read here: they cost a walk of
    /// the whole topology and the answer only needs the address.
    /// History: docs/decisions/contracts.md#body-refs-after-mutation</remarks>
    public IReadOnlyList<string>? TryReadBodyRefs(DocumentEntry document, List<string> unverified)
    {
        if (document.Kind != DocumentKind.Part)
        {
            return null;
        }

        try
        {
            var bodies = (ksBodyCollection)document.PartNow().BodyCollection();
            bodies.refresh();
            var count = bodies.GetCount();
            var refs = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                // The same fallback ListBodies uses: indexing BodyCollection is not a proven v24 route,
                // so the first entry falls back to GetMainBody() rather than dropping the body.
                var body = AsInterface<ksBody>(bodies.GetByIndex(i))
                    ?? (i == 0 ? AsInterface<ksBody>(document.PartNow().GetMainBody()) : null);
                if (body is null)
                {
                    unverified.Add($"body_ref_unresolved — тело №{i} не ответило как ksBody: его body_ref "
                        + "не выдан, соседняя ссылка не подставлена");
                    continue;
                }

                refs.Add(BodyReference(document, body));
            }

            if (count == 0 && document.PartNow().GetMainBody() is ksBody main)
            {
                // Same discrepancy ListBodies surfaces: the collection says empty while the part still
                // hands back a main body.
                refs.Add(BodyReference(document, main));
            }

            return refs;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            unverified.Add("body_refs_unread — коллекция тел КОМПАС не ответила: body_refs НЕ ПРОЧИТАНЫ, "
                + "а не пусты");
            return null;
        }
    }

    public IReadOnlyList<BodyRowDto> ListBodies(ListBodiesCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var rows = new List<BodyRowDto>();
        // ksBodyCollection carries its own refresh(): a collection obtained before the last
        // rebuild can still report the old membership, so counting it without refreshing produced
        // an empty list for a document that measurably had one body.
        var bodies = (ksBodyCollection)document.PartNow().BodyCollection();
        bodies.refresh();
        var count = bodies.GetCount();

        if (count == 0 && document.PartNow().GetMainBody() is ksBody mainBody)
        {
            // BodyCollection says empty while the part still hands back a main body. An empty list here would
            // contradict what kompas_get_context reports, so the discrepancy is surfaced as a row.
            var edgeCount = CountUniqueEdges(mainBody, out var mainFaceCount);
            rows.Add(new BodyRowDto
            {
                BodyRef = BodyReference(document, mainBody),
                Kind = SafeIsSolid(mainBody) ? "solid" : "sheet",
                Bbox = ReadBodyBox(mainBody),
                FaceCount = mainFaceCount,
                EdgeCount = edgeCount,
                Hidden = BodyHidden(document, mainBody),
            });
            return rows;
        }

        for (var i = 0; i < count; i++)
        {
            // Indexing BodyCollection is not a proven route on v24 — GetMainBody() is. So the first entry
            // falls back to it; if neither works the row is reported as unresolved rather than skipped.
            var element = AsInterface<ksBody>(bodies.GetByIndex(i))
                ?? (i == 0 ? AsInterface<ksBody>(document.PartNow().GetMainBody()) : null);

            if (element is null)
            {
                rows.Add(new BodyRowDto
                {
                    BodyRef = References.Register("body_unresolved", document.Id, document.Revision, bodies.GetByIndex(i)).Id,
                    Kind = "unresolved",
                    Bbox = BoundingBoxDto.Empty,
                    FaceCount = -1,
                    EdgeCount = -1,
                });
                continue;
            }

            var edgeCount = CountUniqueEdges(element, out var faceCount);
            rows.Add(new BodyRowDto
            {
                BodyRef = BodyReference(document, element),
                Kind = SafeIsSolid(element) ? "solid" : "sheet",
                Bbox = ReadBodyBox(element),
                FaceCount = faceCount,
                EdgeCount = edgeCount,
                Hidden = BodyHidden(document, element),
            });
        }

        return rows;
    }

    /// <summary>A body's visibility flag through the documented API7 member <c>IBody7.Hidden</c>.</summary>
    /// <remarks>WHY API7: the API5 <c>ksBody</c> declares no visibility member at all, while
    /// <c>ibody7_hidden.html</c> does — the object is transferred by the same bridge the boolean route
    /// already uses. Null means NOT READ (no bridge, the transfer did not answer <c>IBody7</c>, or the
    /// read refused), never "shown". History: docs/decisions/adapter-core.md#object-visibility</remarks>
    private bool? BodyHidden(DocumentEntry document, object element)
    {
        try
        {
            var bridge = BridgeFor(document);
            if (bridge.Application() is null)
            {
                return null;
            }

            return bridge.TransferTo7(element) is IBody7 body7 ? Bool(() => body7.Hidden) : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>The reference to hand out for a body.</summary>
    /// <remarks>INVARIANT: the SAME reference for the same body on one revision. A read tool that minted a
    /// fresh id on every call gave the client two strings for one body, and state remembered under one looked
    /// absent from the other - the same rule that already holds for sketches.
    /// History: docs/decisions/adapter-features.md#body-ref-lifetime</remarks>
    private string BodyReference(DocumentEntry document, ksBody body) =>
        ReferenceForObject("body", document, body).Id;

    public TopologyReadResult ReadTopology(ReadTopologyCommand command)
    {
        var target = SemanticSelection.ReadTarget(command.DocumentId, command.BodyRef, command.ComponentRef);
        var document = target.DocumentId is { } named
            ? RequireDocument(named)
            : RequireReferenceDocument(target.BodyRef!);
        var filter = TopologyFilter.From(command);
        var (body, bodySource, notes) = TopologyBody(document, command.BodyRef, command.ComponentRef);

        var faces = new List<FaceRowDto>();
        var edges = new List<EdgeRowDto>();
        var includeFaces = command.Include is "faces" or "both";
        var includeEdges = command.Include is "edges" or "both";
        var faceCount = 0;
        var rawEdgeRefs = 0;
        var matchedFaces = 0;
        var matchedEdges = 0;
        var facesUnread = 0;
        var facesBySurfaceType = 0;
        var facesWithoutRadius = 0;
        var facesRadiusOutOfRange = 0;
        var edgesByCurveType = 0;
        var edgesWithoutRadius = 0;
        var edgesRadiusOutOfRange = 0;
        var edgesOutsideRegion = 0;
        var edgesWithoutPoints = 0;
        var edgeLimit = filter.Limit ?? int.MaxValue;
        var faceLimit = filter.Limit ?? int.MaxValue;

        var faceCollection = (ksFaceCollection)body.FaceCollection();
        faceCount = faceCollection.GetCount();
        var seenEdges = new HashSet<IntPtr>();

        for (var f = 0; f < faceCollection.GetCount(); f++)
        {
            if (AsInterface<ksFaceDefinition>(faceCollection.GetByIndex(f)) is not ksFaceDefinition face)
            {
                if (includeFaces)
                {
                    facesUnread++;
                }

                continue;
            }

            var surfaceType = SurfaceTypeName(face);
            if (includeFaces && !filter.KeepsSurfaceType(surfaceType))
            {
                facesBySurfaceType++;
            }
            else if (includeFaces)
            {
                // MEASURED: the radius of a cylindrical face is one COM call, and it is the quantity a
                // narrowing query picks a cylinder by. It is read only when the row or the filter needs it.
                var faceRadius = filter.RadiusMinMm is null ? null : CylinderRadius(face);
                if (filter.KeepsRadius(faceRadius))
                {
                    matchedFaces++;
                    if (faces.Count < faceLimit)
                    {
                        faces.Add(DescribeFace(document, face, surfaceType, filter.Brief));
                    }
                }
                else if (faceRadius is null)
                {
                    facesWithoutRadius++;
                }
                else
                {
                    facesRadiusOutOfRange++;
                }
            }

            if (!includeEdges)
            {
                continue;
            }

            var edgeCollection = (ksEdgeCollection)face.EdgeCollection();
            for (var e = 0; e < edgeCollection.GetCount(); e++)
            {
                if (AsInterface<ksEdgeDefinition>(edgeCollection.GetByIndex(e)) is not ksEdgeDefinition edge)
                {
                    continue;
                }

                rawEdgeRefs++;
                var pointer = Marshal.GetIUnknownForObject(edge);
                var alreadySeen = !seenEdges.Add(pointer);
                Marshal.Release(pointer);
                if (alreadySeen)
                {
                    continue;
                }

                var curveType = CurveTypeName(edge);
                if (!filter.KeepsCurveType(curveType))
                {
                    edgesByCurveType++;
                    continue;
                }

                // The endpoints are the identity of a line or an arc edge and the only point a region
                // filter can test, so they are read for a full row and for any region query.
                var vertices = filter.Brief && !filter.HasRegion ? null : EdgeVertices(edge);
                if (!filter.KeepsRegion(vertices))
                {
                    if (vertices is null)
                    {
                        edgesWithoutPoints++;
                    }
                    else
                    {
                        edgesOutsideRegion++;
                    }

                    continue;
                }

                double? radius = null;
                double[]? center = null;
                if (!filter.Brief || filter.RadiusMinMm is not null)
                {
                    (radius, center) = CircleEdgeParams(edge);
                }

                if (!filter.KeepsRadius(radius))
                {
                    if (radius is null)
                    {
                        edgesWithoutRadius++;
                    }
                    else
                    {
                        edgesRadiusOutOfRange++;
                    }

                    continue;
                }

                matchedEdges++;
                if (edges.Count < edgeLimit)
                {
                    edges.Add(DescribeEdge(document, edge, curveType, vertices, radius, center, filter.Brief));
                }
            }
        }

        // INVARIANT: a narrowed answer is ACCOUNTED FOR - the counters say how many elements matched and
        // how many were left out, so "there is no such edge" and "it is outside the area" never read the
        // same. History: docs/decisions/adapter-core.md#topology-filter
        var truncated = (includeFaces && matchedFaces > faces.Count)
            || (includeEdges && matchedEdges > edges.Count);
        var counts = new TopologyReadCounts
        {
            FacesRequested = includeFaces,
            EdgesRequested = includeEdges,
            FaceCount = faceCount,
            UniqueEdgeCount = seenEdges.Count,
            MatchedFaces = matchedFaces,
            FaceRows = faces.Count,
            MatchedEdges = matchedEdges,
            EdgeRows = edges.Count,
            FacesUnread = facesUnread,
            FacesBySurfaceType = facesBySurfaceType,
            FacesWithoutRadius = facesWithoutRadius,
            FacesRadiusOutOfRange = facesRadiusOutOfRange,
            EdgesByCurveType = edgesByCurveType,
            EdgesOutsideRegion = edgesOutsideRegion,
            EdgesWithoutPoints = edgesWithoutPoints,
            EdgesWithoutRadius = edgesWithoutRadius,
            EdgesRadiusOutOfRange = edgesRadiusOutOfRange,
        };
        TopologyNotes.Append(notes, filter, counts);

        return new TopologyReadResult(faceCount, rawEdgeRefs, seenEdges.Count, faces, edges, notes)
        {
            MatchedFaceCount = includeFaces ? matchedFaces : null,
            MatchedEdgeCount = includeEdges ? matchedEdges : null,
            Truncated = truncated,
            Detail = filter.Brief ? "brief" : "full",
            BodySource = bodySource,
            Counts = counts,
            // INVARIANT: the body was obtained (the read refuses otherwise), so the level says what the
            // collection answered; every face or edge the read could not describe is named in the notes.
            // History: docs/decisions/contracts.md#read-verification
            Verification = ReadVerification.Build(
                "topology_read",
                true,
                $"граней {faceCount}, рёбер {seenEdges.Count} (ссылок {rawEdgeRefs}), "
                + $"строк граней {faces.Count}, строк рёбер {edges.Count}"
                + (filter.Narrows ? $", по фильтру граней {matchedFaces}, рёбер {matchedEdges}" : string.Empty),
                notes),
        };
    }

    /// <summary>The body whose topology is read: a <c>body:</c>, a component's FIRST body, or the document's only
    /// body when neither reference is given.</summary>
    /// <remarks>INVARIANT: both references at once is the caller's error and is named; with neither, exactly one
    /// body is taken and "none"/"many" are refused with their own codes — the first body is never chosen for the
    /// caller. The component branch exists because a component edge is the only trajectory
    /// <c>kompas_pattern_path</c> accepts and a component body has no <c>body:</c> reference.
    /// DOC: <c>kspart_bodycollection.html</c>, <c>ksbody_facecollection.html</c>, <c>ksface_edgecollection.html</c>.
    /// History: docs/decisions/assembly-ext.md#path-pattern, docs/decisions/adapter-core.md#semantic-selection</remarks>
    private (ksBody Body, string BodySource, List<string> Notes) TopologyBody(
        DocumentEntry document, string? bodyRef, string? componentRef)
    {
        var notes = new List<string>();
        var byBody = !string.IsNullOrEmpty(bodyRef);
        var byComponent = !string.IsNullOrEmpty(componentRef);
        if (byBody && byComponent)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Топология читается либо по body_ref (тело этого документа), либо по component_ref "
                + "(первое тело компонента сборки) — заданы оба. Ровно одно из двух.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["has_body_ref"] = true,
                    ["has_component_ref"] = true,
                });
        }

        if (!byBody && !byComponent)
        {
            return OnlyBody(document, notes);
        }

        if (byBody)
        {
            var stored = References.Require(bodyRef!, document.Id, document.Revision);
            return stored.Payload is ksBody body
                ? (body, "body_ref", notes)
                : throw new KompasContractException(
                    ErrorCodes.InvalidArgument, "body_ref указывает не на тело.");
        }

        var storedComponent = References.Require(componentRef!, document.Id, document.Revision);
        if (storedComponent.Payload is not ComponentPayload component)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"component_ref указывает не на компонент (kind={storedComponent.Kind}).",
                RetryPolicy.Never);
        }

        if (component.Ordinal == NestedComponentOrdinal)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Компонент вложен в подсборку: тела и рёбра читаются по плоскому PartCollection, который "
                + "вложенных не перечисляет. Адресация вложенного — отдельный наряд; топология не читалась.",
                RetryPolicy.Never);
        }

        if (ComponentPart5At(document, component.Ordinal) is not { } part
            || part.BodyCollection() is not ksBodyCollection bodies || bodies.GetCount() == 0
            || bodies.GetByIndex(0) is not ksBody componentBody)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Тело компонента не прочитано (ksPart.BodyCollection): топология не читалась.",
                RetryPolicy.ReacquireContext);
        }

        notes.Add("component_frame — строки описывают тело КОМПОНЕНТА в его собственных координатах: "
            + "размещение компонента к ним не применено");
        return (componentBody, "component_ref", notes);
    }

    /// <summary>The document's only body, taken by the one-body rule; none and many are refused by name.</summary>
    /// <remarks>INVARIANT: the body list is the SAME one <c>kompas_list_bodies</c> answers with, so the refusal
    /// candidates and the accepted body cannot disagree. A body whose list row carries no payload cannot be
    /// read, and that is named instead of silently reading a neighbour.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    private (ksBody Body, string BodySource, List<string> Notes) OnlyBody(
        DocumentEntry document, List<string> notes)
    {
        var rows = ListBodies(new ListBodiesCommand { DocumentId = document.Id });
        switch (SemanticSelection.ChooseBody(rows.Count))
        {
            case BodyChoice.None:
                throw new KompasContractException(
                    ErrorCodes.NoBody,
                    "В документе нет ни одного тела: читать нечего. Тело появляется с первым признаком, "
                    + "создающим материал (выдавливание, вращение и т. п.).",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["body_count"] = 0,
                    });

            case BodyChoice.Ambiguous:
                throw new KompasContractException(
                    ErrorCodes.AmbiguousBody,
                    $"В документе {rows.Count} тел, и ни одно не названо: правило одного тела не может "
                    + "выбрать, а угадывать запрещено. Передайте body_ref одного из тел из candidates.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["body_count"] = rows.Count,
                        ["candidates"] = rows,
                    });
        }

        var only = rows[0];
        var stored = References.Require(only.BodyRef, document.Id, document.Revision);
        if (stored.Payload is not ksBody body)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Единственное тело документа не ответило как ksBody (kind={stored.Kind}): топология не "
                + "прочитана. Адреса остальных тел не подставлены.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = only.BodyRef });
        }

        notes.Add("body_source=only_body — тело не названо: документ содержит ровно одно, и взято оно");
        return (body, "only_body", notes);
    }

    /// <summary>One face row. <paramref name="brief"/> publishes ONLY the address and the surface kind:
    /// the area, the normal and the cylinder parameters are not read at all, so an unread number can never
    /// be mistaken for a measured one.</summary>
    /// <remarks>INVARIANT: a value the kernel did not give is <c>null</c> ("not read"), never NaN — NaN is
    /// not JSON, so a row carrying it would fail to serialize instead of naming the gap.
    /// History: docs/decisions/adapter-core.md#topology-filter,
    /// docs/decisions/adapter-sketch.md#topology-reference-identity</remarks>
    private FaceRowDto DescribeFace(DocumentEntry document, ksFaceDefinition face, string surfaceType, bool brief)
    {
        if (brief)
        {
            return new FaceRowDto
            {
                FaceRef = ReferenceForObject("face", document, face).Id,
                SurfaceType = surfaceType,
                AreaMm2 = null,
                NormalAmbiguous = null,
            };
        }

        var area = SafeDouble(() => face.GetArea((uint)KompasUnits.LengthMm));
        double[]? normal = null;
        var normalAmbiguous = true;

        try
        {
            if (face.IsPlanar())
            {
                // normalOrientation tells which way the surface normal points relative to the face; without
                // resolving it the sign of the normal would be a guess. A failed normal read also means
                // "ambiguous": returning null with normalAmbiguous=false would declare a failed read reliable.
                normal = SurfaceNormalAtMiddle(face);
                normalAmbiguous = normal is null;
            }
        }
        catch (Exception ex) when (ex is COMException)
        {
            normalAmbiguous = true;
        }

        var (radiusMm, heightMm, centerMm, axisMm) = CylinderGeometry(face);

        return new FaceRowDto
        {
            FaceRef = ReferenceForObject("face", document, face).Id,
            SurfaceType = surfaceType,
            AreaMm2 = area,
            CenterMm = centerMm,
            NormalAtCenter = normal,
            RadiusMm = radiusMm,
            HeightMm = heightMm,
            AxisMm = axisMm,
            NormalAmbiguous = normalAmbiguous,
        };
    }

    /// <summary>Radius of a cylindrical face alone — the quantity a <c>radius_range_mm</c> query picks a
    /// cylinder by, without the placement read a published row also needs.</summary>
    private static double? CylinderRadius(ksFaceDefinition face)
    {
        try
        {
            return face.GetSurface() is ksSurface surface && surface.IsCylinder()
                && surface.GetSurfaceParam() is ksCylinderParam cylinder
                ? cylinder.radius
                : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>Radius, extent, axis origin and direction of a cylindrical face. Route measured by probe P2.5:
    /// <c>face.GetSurface()</c> → <c>ksSurface.GetSurfaceParam()</c> → <c>ksCylinderParam { radius, height,
    /// GetPlacement() }</c>, direction from <c>ksPlacement.GetVector(2)</c>.</summary>
    /// <remarks>Two traps: <c>GetAxis</c> returns a POINT (origin + vector), not a direction, and the numbers
    /// are millimetres. Radius and height do not distinguish position; only the placement does, which is why
    /// all four are published.
    /// History: docs/decisions/adapter-core.md#cylinder-geometry</remarks>
    private static (double? RadiusMm, double? HeightMm, double[]? CenterMm, double[]? AxisMm) CylinderGeometry(
        ksFaceDefinition face)
    {
        try
        {
            if (face.GetSurface() is not ksSurface surface || !surface.IsCylinder()
                || surface.GetSurfaceParam() is not ksCylinderParam cylinder)
            {
                return (null, null, null, null);
            }

            double[]? center = null;
            double[]? axis = null;
            if (cylinder.GetPlacement() is ksPlacement placement)
            {
                if (placement.GetOrigin(out double ox, out double oy, out double oz))
                {
                    center = new[] { ox, oy, oz };
                }

                if (placement.GetVector(2, out double ax, out double ay, out double az))
                {
                    axis = new[] { ax, ay, az };
                }
            }

            return (cylinder.radius, cylinder.height, center, axis);
        }
        catch (COMException)
        {
            // Parameters KOMPAS did not give stay absent; the face remains a usable reference.
            return (null, null, null, null);
        }
    }

    /// <summary>Normal of a planar face through the typed <c>ksSurface</c> path: <c>GetNormal(u, v)</c> at
    /// the middle of the parameter range, sign from <c>normalOrientation</c>.</summary>
    /// <remarks>MEASURED: true means "coincides", false "reversed". Returns null when the normal cannot be
    /// read. DOC: <c>kssurface_getnormal.html</c>.
    /// History: docs/decisions/adapter-core.md#surface-normal-at-middle</remarks>
    private static double[]? SurfaceNormalAtMiddle(ksFaceDefinition face)
    {
        try
        {
            if (face.GetSurface() is not ksSurface surface)
            {
                return null;
            }

            var u = (surface.GetParamUMin() + surface.GetParamUMax()) / 2d;
            var v = (surface.GetParamVMin() + surface.GetParamVMax()) / 2d;
            if (!surface.GetNormal(u, v, out var x, out var y, out var z))
            {
                return null;
            }

            return face.normalOrientation
                ? new[] { x, y, z }
                : new[] { -x, -y, -z };
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static string SurfaceTypeName(ksFaceDefinition face)
    {
        try
        {
            if (face.IsPlanar())
            {
                return "plane";
            }

            if (face.IsCylinder())
            {
                return "cylinder";
            }

            if (face.IsCone())
            {
                return "cone";
            }

            if (face.IsSphere())
            {
                return "sphere";
            }

            if (face.IsTorus())
            {
                return "torus";
            }

            return "other";
        }
        catch (Exception ex) when (ex is COMException)
        {
            return "unknown";
        }
    }

    /// <summary>One edge row from the parts already read. <paramref name="brief"/> publishes ONLY the
    /// address and the curve kind — the length is not read at all.</summary>
    /// <remarks>INVARIANT: the edge reference is the live one for this edge in this revision.
    /// History: docs/decisions/adapter-sketch.md#topology-reference-identity</remarks>
    private EdgeRowDto DescribeEdge(
        DocumentEntry document, ksEdgeDefinition edge, string curveType,
        IReadOnlyList<IReadOnlyList<double>>? vertices, double? radius, double[]? center, bool brief)
    {
        return new EdgeRowDto
        {
            EdgeRef = ReferenceForObject("edge", document, edge).Id,
            CurveType = curveType,
            LengthMm = brief ? null : SafeDouble(() => edge.GetLength((uint)KompasUnits.LengthMm)),
            VerticesMm = brief ? null : vertices,
            RadiusMm = brief ? null : radius,
            CenterMm = brief ? null : center,
        };
    }

    /// <summary>The curve kind a row publishes, read once per edge: a filter and the row must agree on the
    /// same word, and reading it twice could answer differently.</summary>
    private static string CurveTypeName(ksEdgeDefinition edge)
    {
        try
        {
            return edge.IsStraight() ? "line" : edge.IsCircle() ? "circle" : edge.IsArc() ? "arc" : "other";
        }
        catch (Exception ex) when (ex is COMException)
        {
            // An unclassified curve is still a usable reference and still counts as "other".
            return "other";
        }
    }

    /// <summary>Radius of a circle or arc edge, read from the documented <c>ksCurve3D.GetCurveParam()</c>.
    /// DOC: <c>kscurve3d_isarc.html</c>, <c>kscurve3d_getcurveparam.html</c>,
    /// <c>ksarc3dparam_radius.html</c> (API5 ksArc3dParam.radius; page in the v25 mirror only). LIMIT: an arc
    /// centre is not read. Never L/2π: a straight 100 mm edge would report
    /// a plausible 15.915 mm, so a non-circular curve has no radius.</summary>
    /// <remarks>History: docs/decisions/adapter-core.md#circle-edge-params</remarks>
    private static (double? RadiusMm, double[]? CenterMm) CircleEdgeParams(ksEdgeDefinition edge)
    {
        try
        {
            if (edge.GetCurve3D() is not ksCurve3D curve)
            {
                return (null, null);
            }

            if (curve.IsCircle() && curve.GetCurveParam() is ksCircle3dParam circle)
            {
                double[]? center = null;
                if (circle.GetPlacement() is ksPlacement placement
                    && placement.GetOrigin(out double x, out double y, out double z))
                {
                    center = new[] { x, y, z };
                }

                return (circle.radius, center);
            }

            if (curve.IsArc() && curve.GetCurveParam() is ksArc3dParam arc)
            {
                return (arc.radius, null);
            }

            return (null, null);
        }
        catch (COMException)
        {
            return (null, null);
        }
    }

    private static bool SafeIsSolid(ksBody body)
    {
        try
        {
            return body.IsSolid();
        }
        catch (Exception ex) when (ex is COMException)
        {
            return false;
        }
    }

    private static IReadOnlyList<IReadOnlyList<double>>? EdgeVertices(ksEdgeDefinition edge)
    {
        // ksVertexDefinition exposes the coordinate only through GetPoint(out x, out y, out z);
        // there is no `position` property in this interop version.
        try
        {
            var points = new List<IReadOnlyList<double>>();
            foreach (var flag in new[] { true, false })
            {
                if (edge.GetVertex(flag) is not ksVertexDefinition vertex)
                {
                    continue;
                }

                if (vertex.GetPoint(out var x, out var y, out var z))
                {
                    points.Add(new[] { x, y, z });
                }
            }

            return points.Count > 0 ? points : null;
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException)
        {
            return null;
        }
    }

    public MeasurementDto Measure(MeasureCommand command)
    {
        if (!References.TryGet(command.TargetRef, out var stored) || stored is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{command.TargetRef}' не найдена.",
                RetryPolicy.ReacquireContext);
        }

        var document = RequireDocument(stored.DocumentId);
        if (stored.Revision != document.Revision)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка относится к ревизии {stored.Revision}, текущая {document.Revision}.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["reference_revision"] = stored.Revision, ["current_revision"] = document.Revision });
        }

        var unverified = new List<string>();
        BoundingBoxDto? bbox = null;
        double? volume = null;
        double? area = null;
        double? mass = null;
        IReadOnlyList<double>? centroid = null;
        InertiaDto? inertia = null;

        if (stored.Payload is ksBody body)
        {
            if (command.Properties.Contains(MeasurableProperty.Bbox))
            {
                bbox = ReadBodyBox(body);
                // The same rule as kompas_get_context: the box comes from GetGabarit, which is CONSERVATIVE
                // for trimmed analytic surfaces, so the number must not pass for the exact envelope.
                // MEASURED: a body reported 23,0000 mm against a 22,98238 mm mesh. The fact belongs to the
                // answer, not to a comment. History: docs/decisions/geometry.md#measure-bbox-conservative
                unverified.Add(
                    "bbox_conservative — габарит читается ksBody.GetGabarit, который у обрезанных "
                    + "аналитических поверхностей может быть больше точной оболочки (измерено: тело "
                    + "23,0000 мм против сетки 22,98238 мм); поле зовётся габаритом метода, а не "
                    + "оболочкой модели");
            }

            if (command.Properties.Contains(MeasurableProperty.Volume))
            {
                volume = MeasureVolume(body, unverified);
            }

            if (command.Properties.Contains(MeasurableProperty.SurfaceArea))
            {
                area = MeasureArea(body, unverified);
            }

            if (command.Properties.Contains(MeasurableProperty.Centroid))
            {
                centroid = ReadCentroid(body, unverified);
            }

            if (command.Properties.Contains(MeasurableProperty.Inertia))
            {
                inertia = ReadInertia(body, command.InertiaUnits, ReadMaterialDensity(document), unverified);
                // The moments come from the MATERIAL density, mass_kg from the caller's argument. When the
                // two differ the caller must learn it here, or the moments pass for the ones they expected.
                var densityMismatch = InertiaDensity.MismatchAspect(
                    inertia.DensityKgPerM3, command.DensityKgPerM3);
                if (densityMismatch is not null)
                {
                    unverified.Add(densityMismatch);
                }
            }

            if (command.Properties.Contains(MeasurableProperty.Mass))
            {
                if (command.DensityKgPerM3 is null)
                {
                    unverified.Add("mass_requires_density — плотность не передана, масса не вычисляется");
                }
                else
                {
                    // INVARIANT: the mass is computed from the volume read FOR it, even when `volume`
                    // was not requested; the `volume` field is still published only on request.
                    // DOC: ksmassinertiaparam_props.html — `v` («Объём») through
                    // ksBody::CalcMassInertiaProperties, the same route a requested volume takes.
                    // History: docs/decisions/geometry.md#measure-mass-without-volume
                    var volumeForMass = command.Properties.Contains(MeasurableProperty.Volume)
                        ? volume
                        : MeasureVolume(body, new List<string>());
                    if (volumeForMass is double volumeMm3)
                    {
                        // mm³ → m³ is 1e-9; the density comes from the caller and is never guessed.
                        mass = volumeMm3 * 1e-9d * command.DensityKgPerM3.Value;
                    }
                    else
                    {
                        unverified.Add("mass_volume_not_read — объём для расчёта массы не прочитан "
                            + "(CalcMassInertiaProperties), mass_kg остаётся null");
                    }
                }
            }
        }
        else if (stored.Payload is ksFaceDefinition face)
        {
            // A FACE. INVARIANT: every requested property that is NOT read is NAMED with its own reason —
            // a bare null is indistinguishable from "forgotten", and a request WITHOUT surface_area must
            // not fall through to "not measurable" wholesale.
            // DOC: the v24 mirror carries no route that publishes a FACE's bounding box
            // (ksFaceDefinition answers GetArea/GetSurface, not a gabarit); the box is taken from the BODY
            // (kompas_list_bodies). LIMIT: that is why bbox is named, not read.
            // History: docs/decisions/contracts.md#face-properties
            if (command.Properties.Contains(MeasurableProperty.SurfaceArea))
            {
                area = SafeDouble(() => face.GetArea((uint)KompasUnits.LengthMm));
            }

            foreach (var requested in command.Properties)
            {
                unverified.Add(requested switch
                {
                    MeasurableProperty.SurfaceArea => string.Empty,
                    MeasurableProperty.Bbox =>
                        "bbox_not_read_for_face — габарит ГРАНИ документированным маршрутом API5 не "
                        + "читается (у ksFaceDefinition его нет); габарит берите у ТЕЛА "
                        + "(kompas_list_bodies)",
                    MeasurableProperty.Volume =>
                        "volume_not_applicable_to_face — объём есть у тела, а не у грани",
                    MeasurableProperty.Mass =>
                        "mass_not_applicable_to_face — масса есть у тела, а не у грани",
                    MeasurableProperty.Centroid =>
                        "centroid_not_read_for_face — центр масс грани документированным маршрутом API5 "
                        + "не читается",
                    MeasurableProperty.Inertia =>
                        "inertia_not_applicable_to_face — моменты инерции есть у тела, а не у грани",
                    _ => $"property_{requested}_not_read_for_face",
                });
            }
        }
        else if (stored.Payload is ksEdgeDefinition edge)
        {
            // An EDGE: no property of an edge is readable on the documented route, and each requested one
            // is named separately instead of one blanket "not measurable".
            foreach (var requested in command.Properties)
            {
                unverified.Add(requested switch
                {
                    MeasurableProperty.Bbox =>
                        "bbox_not_available_for_edge — у ребра нет собственного габарита в API5",
                    MeasurableProperty.Volume =>
                        "volume_not_applicable_to_edge — объём есть у тела, а не у ребра",
                    MeasurableProperty.Mass =>
                        "mass_not_applicable_to_edge — масса есть у тела, а не у ребра",
                    MeasurableProperty.SurfaceArea =>
                        "surface_area_not_read_for_edge — площадь ребра документированным маршрутом "
                        + "API5 не читается",
                    MeasurableProperty.Centroid =>
                        "centroid_not_read_for_edge — центр масс ребра документированным маршрутом API5 "
                        + "не читается",
                    MeasurableProperty.Inertia =>
                        "inertia_not_applicable_to_edge — моменты инерции есть у тела, а не у ребра",
                    _ => $"property_{requested}_not_read_for_edge",
                });
            }

            _ = edge;
        }
        else
        {
            unverified.Add($"target_kind_{stored.Kind}_not_measurable");
        }

        // An empty string from the face branch means "this property WAS read": drop the placeholders so the
        // list carries reasons only.
        unverified.RemoveAll(string.IsNullOrEmpty);

        // INVARIANT: the level describes the VALUES, not the call: a requested property that came back null
        // withheld it, and the reason is already in `unverified`. A caveat about precision (a conservative
        // box) names an aspect but does not deny the level - the value WAS read.
        // History: docs/decisions/contracts.md#read-verification
        var wanted = command.Properties;
        var read = stored.Payload switch
        {
            ksBody => (bbox is not null || !wanted.Contains(MeasurableProperty.Bbox))
                && (volume is not null || !wanted.Contains(MeasurableProperty.Volume))
                && (area is not null || !wanted.Contains(MeasurableProperty.SurfaceArea))
                && (mass is not null || !wanted.Contains(MeasurableProperty.Mass))
                && (centroid is not null || !wanted.Contains(MeasurableProperty.Centroid))
                && (inertia is not null || !wanted.Contains(MeasurableProperty.Inertia)),
            ksFaceDefinition => area is not null || !wanted.Contains(MeasurableProperty.SurfaceArea),
            _ => false,
        };        var measured = new List<string>(6);
        if (bbox is not null)
        {
            measured.Add("bbox");
        }

        if (volume is not null)
        {
            measured.Add("volume_mm3");
        }

        if (area is not null)
        {
            measured.Add("surface_area_mm2");
        }

        if (mass is not null)
        {
            measured.Add("mass_kg");
        }

        if (centroid is not null)
        {
            measured.Add("centroid_mm");
        }

        if (inertia is not null)
        {
            measured.Add("inertia");
        }

        return new MeasurementDto
        {
            Bbox = bbox,
            VolumeMm3 = volume,
            SurfaceAreaMm2 = area,
            MassKg = mass,
            CentroidMm = centroid,
            Inertia = inertia,
            UnverifiedAspects = unverified,
            Verification = ReadVerification.Build(
                "measurement_read",
                read,
                measured.Count == 0 ? "ни одного запрошенного значения" : string.Join(", ", measured),
                unverified),
        };
    }

    /// <summary>Resolve ONE face or edge of a body by meaning: a structural predicate for a face, the
    /// topology read's dictionary for an edge.</summary>
    /// <remarks>INVARIANT: the answer is exactly ONE reference — the chosen element. Several matches are
    /// REFUSED (AMBIGUOUS_SELECTION with the read rows as candidates), none is REFUSED (NO_MATCH with what was
    /// read): the first match is never chosen, and an empty list never stands in for "there is nothing".
    /// LIMIT: the answer stays a LIST (the shape already published), so existing clients and the mutating
    /// consumers keep working; the rows of the read travel in the refusals.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    public IReadOnlyList<ReferenceDto> ResolveSelection(ResolveSelectionCommand command)
    {
        var element = SemanticSelection.ParseElement(command.Element);
        RefuseForeignVocabulary(element, command);

        var target = SemanticSelection.ReadTarget(command.DocumentId, command.BodyRef, null);
        var document = target.DocumentId is { } named
            ? RequireDocument(named)
            : RequireReferenceDocument(target.BodyRef!);
        var (body, _, notes) = TopologyBody(document, command.BodyRef, null);

        return element == SelectionElement.Face
            ? ResolveFaces(command, document, body, notes)
            : ResolveEdges(command, document, BodyReference(document, body), notes);
    }

    /// <summary>Faces of the body by the structural predicate.</summary>
    /// <remarks>INVARIANT: an area or a normal that was NOT read cannot satisfy the field that asks for it —
    /// "not measured" is not a match, and it is not a quiet pass either. The normal at the middle is read for
    /// every face (the row publishes it for a plane only), so a predicate on a cylinder keeps the meaning it
    /// had before the selection learned to read edges.
    /// History: docs/decisions/adapter-core.md#semantic-selection,
    /// docs/decisions/adapter-sketch.md#topology-reference-identity</remarks>
    private IReadOnlyList<ReferenceDto> ResolveFaces(
        ResolveSelectionCommand command,
        DocumentEntry document,
        ksBody body,
        List<string> notes)
    {
        var predicate = command.Predicate ?? throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            "element=face требует predicate: грань выбирается структурным предикатом. Для ребра задайте "
            + "element=edge и словарь ребра.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["element"] = "face",
                ["allowed_fields"] = SemanticSelection.AllowedFields(SelectionElement.Face),
            });

        var collection = (ksFaceCollection)body.FaceCollection();
        var rows = new List<FaceRowDto>(collection.GetCount());
        var matchedRows = new List<FaceRowDto>();
        var matched = new List<ReferenceDto>();
        var unread = 0;
        for (var f = 0; f < collection.GetCount(); f++)
        {
            if (AsInterface<ksFaceDefinition>(collection.GetByIndex(f)) is not ksFaceDefinition face)
            {
                unread++;
                continue;
            }

            var row = DescribeFace(document, face, SurfaceTypeName(face), brief: false);
            var normal = row.NormalAtCenter ?? SurfaceNormalAtMiddle(face);
            rows.Add(row);
            if (!FaceMatches(row, normal, predicate))
            {
                continue;
            }

            matchedRows.Add(row);
            var stored = References.Require(row.FaceRef, document.Id, document.Revision);
            matched.Add(ToDto(stored, FaceHint(row)));
        }

        var counts = new TopologyReadCounts
        {
            FacesRequested = true,
            FaceCount = collection.GetCount(),
            MatchedFaces = matched.Count,
            FaceRows = matched.Count,
            FacesUnread = unread,
        };
        var narrowing = new List<string>(notes);

        return SelectionAnswer(
            SelectionElement.Face, matched, matchedRows, command,
            SemanticSelection.Present(counts, rows, Array.Empty<EdgeRowDto>(), narrowing));
    }

    /// <summary>Edges of the body by the topology read's dictionary.</summary>
    /// <remarks>INVARIANT: the rows come from the SAME read the client could have made
    /// (<c>kompas_read_topology</c>, full detail), and the vocabulary is applied by that read's own predicates:
    /// one dictionary, one meaning. The read itself runs UNFILTERED so the answer can name what the body holds
    /// when nothing matched; the drops are counted here with the read's predicates and worded by the read's
    /// own <see cref="TopologyNotes"/>.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    private IReadOnlyList<ReferenceDto> ResolveEdges(
        ResolveSelectionCommand command,
        DocumentEntry document,
        string bodyRef,
        List<string> notes)
    {
        var filter = SemanticSelection.EdgeFilter(command);
        var read = ReadTopology(new ReadTopologyCommand
        {
            DocumentId = document.Id,
            BodyRef = bodyRef,
            Include = "edges",
            Detail = "full",
        });

        var narrowed = SemanticSelection.NarrowEdges(read.Edges, filter);
        var counts = narrowed.Counts with { FaceCount = read.FaceCount, UniqueEdgeCount = read.Edges.Count };
        var narrowing = new List<string>(notes);
        narrowing.AddRange(read.Notes ?? Array.Empty<string>());
        TopologyNotes.Append(narrowing, filter, counts);

        var matched = narrowed.Matched
            .Select(row => ToDto(
                References.Require(row.EdgeRef, document.Id, document.Revision), EdgeHint(row)))
            .ToArray();

        return SelectionAnswer(
            SelectionElement.Edge, matched, narrowed.Matched, command,
            SemanticSelection.Present(counts, read.Faces, read.Edges, narrowing));
    }

    /// <summary>The one-row answer, or the refusal that says why it is not one row.</summary>
    /// <remarks>INVARIANT: the refusal carries the ROWS (candidates) or the read (present), never only a
    /// count — the client decides from the numbers, the server does not rank by an invented metric.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    private static IReadOnlyList<ReferenceDto> SelectionAnswer<T>(
        SelectionElement element,
        IReadOnlyList<ReferenceDto> matched,
        IReadOnlyList<T> rows,
        ResolveSelectionCommand command,
        SelectionPresentDto present)
        where T : class
    {
        var limit = command.Limit < 1 ? 1 : command.Limit;
        if (matched.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.NoMatch,
                $"element={SemanticSelection.Name(element)}: ни один элемент не подошёл под словарь. "
                + $"Прочитано {present.FaceCount} граней и {present.EdgeCount} рёбер; что именно и что "
                + "выброшено - в present.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["element"] = SemanticSelection.Name(element),
                    ["present"] = present,
                });
        }

        if (command.RequireUnique && matched.Count > 1)
        {
            throw new KompasContractException(
                ErrorCodes.AmbiguousSelection,
                $"element={SemanticSelection.Name(element)}: подходят {matched.Count} элементов — однозначный "
                + "выбор не выполнен. Кандидаты с их числами в candidates: выбор делает клиент, сервер не "
                + "ранжирует по выдуманной метрике.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["element"] = SemanticSelection.Name(element),
                    ["candidate_count"] = matched.Count,
                    ["candidates"] = rows.Take(limit).Select(row => KompJson.ToNode(row)).ToArray(),
                });
        }

        return matched.Take(limit).ToArray();
    }

    /// <summary>The hint a face reference carries: the area it was chosen by, or that it was not read.</summary>
    private static string FaceHint(FaceRowDto row) => row.AreaMm2 is double area
        ? $"area {area:0.####} mm2"
        : "area не прочитана";

    /// <summary>The hint an edge reference carries: the kind it was chosen by and its radius when read.</summary>
    private static string EdgeHint(EdgeRowDto row) => row.RadiusMm is double radius
        ? $"{row.CurveType} edge, R{radius:0.####}"
        : $"{row.CurveType} edge";

    /// <summary>Refuse a request field that the chosen element's vocabulary does not carry.</summary>
    /// <remarks>INVARIANT: the refusal lists the allowed fields, because the published schema declares both
    /// vocabularies and a client cannot tell from it which half applies to its <c>element</c>.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    private static void RefuseForeignVocabulary(SelectionElement element, ResolveSelectionCommand command)
    {
        var foreign = new List<string>();
        if (element == SelectionElement.Edge)
        {
            if (command.Predicate is not null)
            {
                foreign.Add("predicate");
            }
        }
        else
        {
            if (command.CurveTypes is not null)
            {
                foreign.Add("curve_types");
            }

            if (command.RegionMm is not null)
            {
                foreign.Add("region_mm");
            }

            if (command.RadiusRangeMm is not null)
            {
                foreign.Add("radius_range_mm");
            }
        }

        if (foreign.Count == 0)
        {
            return;
        }

        throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            $"Поле(-я) {string.Join(", ", foreign)} не входят в словарь element="
            + SemanticSelection.Name(element) + ": допустимо "
            + string.Join(", ", SemanticSelection.AllowedFields(element)) + ". Принятое и проигнорированное "
            + "поле выглядело бы как выполненная работа.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["element"] = SemanticSelection.Name(element),
                ["foreign_fields"] = foreign,
                ["allowed_fields"] = SemanticSelection.AllowedFields(element),
            });
    }

    private static bool FaceMatches(FaceRowDto row, IReadOnlyList<double>? normal, SelectionPredicateDto predicate)
    {
        if (predicate.SurfaceType is { Length: > 0 } wanted
            && !string.Equals(wanted, row.SurfaceType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (predicate.AreaRangeMm2 is { Count: 2 } range)
        {
            // An area that was not read cannot be proven inside the range: "not measured" is not a match.
            if (row.AreaMm2 is not double area || area < range[0] || area > range[1])
            {
                return false;
            }
        }

        if (predicate.NormalDirection is { Count: 3 } direction)
        {
            if (normal is null)
            {
                // A normal-based selection neither confirms nor refutes the face: the normal was not read. An
                // invented vector would give "did not match", a refusal indistinguishable from a measurement.
                return false;
            }

            var tolerance = predicate.NormalAngleToleranceDeg ?? 0.5;
            var angle = Math.Acos(Math.Clamp(RigidFrame.Dot(Normalize(normal), Normalize(direction)), -1d, 1d)) * (180d / Math.PI);
            if (angle > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static double[] Normalize(IReadOnlyList<double> vector)
    {
        var asArray = vector as double[] ?? vector.ToArray();
        var norm = RigidFrame.Norm(asArray);
        return norm <= double.Epsilon
            ? new double[] { 0, 0, 0 }
            : new[] { asArray[0] / norm, asArray[1] / norm, asArray[2] / norm };
    }

    // ---------------------------------------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------------------------------------

    private static double Point(IReadOnlyList<double>? values, int index) =>
        values is null || values.Count <= index
            ? throw new KompasContractException(ErrorCodes.InvalidArgument, $"Ожидается координата [{index}] из двух значений.")
            : values[index];

    /// <summary>Arc end angles for <c>ksArcByAngle</c>, brought into the range the kernel accepts.</summary>
    /// <remarks>MEASURED: the call fails iff <c>start_deg + sweep_deg</c> leaves [−360°, 360°] (exactly
    /// 360° start/end are accepted). Angles are shifted by whole turns, just enough for the end to enter the
    /// range; the sweep does NOT change, and already-inside values are returned AS IS. LIMIT: NOT MEASURED,
    /// NOT touched — <c>|sweep_deg| &gt; 360</c> with the end inside.
    /// History: docs/decisions/adapter-core.md#arc-endpoints-range</remarks>
    private static (double First, double Second) ArcEndpoints(double startDeg, double sweepDeg)
    {
        var end = startDeg + sweepDeg;
        if (end > 360.0)
        {
            var turns = Math.Ceiling((end - 360.0) / 360.0);
            return (startDeg - 360.0 * turns, end - 360.0 * turns);
        }

        if (end < -360.0)
        {
            var turns = Math.Ceiling((-end - 360.0) / 360.0);
            return (startDeg + 360.0 * turns, end + 360.0 * turns);
        }

        return (startDeg, end);
    }

    private static double Required(double? value, string field) =>
        value ?? throw new KompasContractException(ErrorCodes.InvalidArgument, $"Поле '{field}' обязательно.");

    /// <summary>A collection element is exposed as <c>object</c>; it is either the definition interface
    /// directly or an <c>ksEntity</c> that has to be unwrapped (both shapes occur — spec 4.5).</summary>
    private static TInterface? AsInterface<TInterface>(object? element)
        where TInterface : class
    {
        if (element is TInterface direct)
        {
            return direct;
        }

        try
        {
            return element is ksEntity entity ? entity.GetDefinition() as TInterface : null;
        }
        catch (Exception ex) when (ex is COMException)
        {
            return null;
        }
    }

    private static double? SafeDouble(Func<double> reader)
    {
        try
        {
            var value = reader();
            return double.IsFinite(value) ? value : null;
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException or TargetInvocationException)
        {
            return null;
        }
    }

    private static int CountUniqueEdges(ksBody body, out int faceCount)
    {
        var seen = new HashSet<IntPtr>();
        var faces = (ksFaceCollection)body.FaceCollection();
        faceCount = faces.GetCount();
        for (var f = 0; f < faces.GetCount(); f++)
        {
            if (AsInterface<ksFaceDefinition>(faces.GetByIndex(f)) is not ksFaceDefinition face)
            {
                continue;
            }

            var edges = (ksEdgeCollection)face.EdgeCollection();
            for (var e = 0; e < edges.GetCount(); e++)
            {
                if (AsInterface<ksEdgeDefinition>(edges.GetByIndex(e)) is not ksEdgeDefinition edge)
                {
                    continue;
                }

                var pointer = Marshal.GetIUnknownForObject(edge);
                seen.Add(pointer);
                Marshal.Release(pointer);
            }
        }

        return seen.Count;
    }

    private BoundingBoxDto ReadBodyBox(ksBody body)
    {
        try
        {
            return body.GetGabarit(out var x1, out var y1, out var z1, out var x2, out var y2, out var z2)
                ? new BoundingBoxDto(new[] { x1, y1, z1 }, new[] { x2, y2, z2 })
                : BoundingBoxDto.Empty;
        }
        catch (Exception ex) when (ex is COMException)
        {
            return BoundingBoxDto.Empty;
        }
    }

    private double? MeasureVolume(ksBody body, List<string> unverified)
    {
        var volume = SafeDouble(() => MassProperties(body, (uint)KompasUnits.MassMmKg)?.v
            ?? throw new InvalidCastException("объём недоступен"));

        if (volume is null)
        {
            unverified.Add("volume_units_or_availability — CalcMassInertiaProperties не вернул объём");
        }

        return volume;
    }

    private double? MeasureArea(ksBody body, List<string> unverified)
    {
        var area = SafeDouble(() => MassProperties(body, (uint)KompasUnits.MassMmKg)?.F
            ?? throw new InvalidCastException("площадь недоступна"));

        if (area is null)
        {
            unverified.Add("area_units_or_availability — CalcMassInertiaProperties не вернул площадь");
        }

        return area;
    }

    /// <summary>Centre of mass of a BODY, mm, from the same mass-centre interface the volume comes from.</summary>
    /// <remarks>DOC: <c>ksmassinertiaparam_props.html</c> — <c>xc, yc, zc</c> are «Координаты центра масс в
    /// глобальной (исходной) системе координат»; <c>ksmassinertiaparam.html</c> note 2 gives the pointer
    /// through <c>ksBody::CalcMassInertiaProperties</c> and note 3 sets the length unit by <c>bitVector</c>,
    /// so at <c>ST_MIX_MM</c> the three values are millimetres.
    /// INVARIANT: a REQUESTED centroid that did not read is NAMED in <c>unverified_aspects</c>. MEASURED
    /// defect: the body branch had no <c>centroid</c> arm at all, so the field came back null with an empty
    /// list of unverified aspects — indistinguishable from "not requested".
    /// History: docs/decisions/geometry.md#measure-centroid</remarks>
    private static IReadOnlyList<double>? ReadCentroid(ksBody body, List<string> unverified)
    {
        var properties = MassProperties(body, (uint)KompasUnits.MassMmKg);
        if (properties is null)
        {
            unverified.Add("centroid_not_read — CalcMassInertiaProperties не вернул ksMassInertiaParam");
            return null;
        }

        try
        {
            double x = properties.xc, y = properties.yc, z = properties.zc;
            if (double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z))
            {
                return new[] { x, y, z };
            }

            unverified.Add("centroid_not_read — координаты центра масс не конечны");
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException
            or TargetInvocationException or InvalidCastException)
        {
            unverified.Add("centroid_not_read — координаты центра масс не читаются: " + ex.GetType().Name);
        }

        return null;
    }

    /// <summary>Mass-centre properties with an explicit unit selector: millimetres for length, kilograms
    /// for mass, so <c>v</c> is mm³, <c>F</c> mm² and <c>m</c> kg.</summary>
    private static ksMassInertiaParam? MassProperties(ksBody body, uint unitBits)
    {
        try
        {
            return body.CalcMassInertiaProperties(unitBits) as ksMassInertiaParam;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Density of the part's MATERIAL in kg/m3, read by the SAME documented MCI route the material
    /// block publishes — <c>ksPart.CalcMassInertiaProperties(ST_MIX_M|ST_MIX_KG).r</c>, whose unit is set by
    /// <c>bitVector</c>. This is the density the inertia integral used, NOT the caller's argument.</summary>
    /// <remarks>DOC: <c>ksmassinertiaparam_r.html</c> — <c>r</c> is «Плотность материала»;
    /// <c>ksmassinertiaparam.html</c> note 3 — the dimensions of everything the interface returns are set by
    /// <c>bitVector</c> in <c>[ST_MIX_MM..ST_MIX_KG]</c>, so at <c>ST_MIX_M|ST_MIX_KG</c> it is kg/m3.
    /// INVARIANT: a density that did not read is a NAMED failure carried into the block's notes — it is
    /// never assumed to equal the caller's density.
    /// History: docs/decisions/geometry.md#measure-density</remarks>
    private static InertiaReading ReadMaterialDensity(DocumentEntry document)
    {
        if (document.Part is not ksPart part)
        {
            return InertiaReading.Failed(
                "material_density_not_read — верхний компонент документа не доступен как ksPart");
        }

        // Reuse the material block's own route so the two densities are read the same way and in the same
        // unit; its reason is carried through rather than re-worded here.
        var notes = new List<string>();
        var (density, read) = ReadPhysicalDensity(part, notes);
        return read && density is double value
            ? InertiaReading.Ok(value)
            : InertiaReading.Failed("material_density_not_read — "
                + (notes.Count > 0 ? notes[0] : "причина не установлена"));
    }

    /// <summary>Mass-centre inertia of a BODY: axial, centrifugal, plane and principal central moments
    /// plus the principal axis directions.</summary>
    /// <remarks>DOC: <c>ksmassinertiaparam.html</c> — «МЦХ тела вращения или выдавливания»; the pointer is
    /// obtained by <c>ksPart::CalcMassInertiaProperties</c> or <c>ksBody::MassInertiaParam</c>, and the
    /// length/mass dimensions of everything it returns are set by <c>bitVector</c> in
    /// <c>[ST_MIX_MM..ST_MIX_KG]</c>. DOC: <c>ksmassinertiaparam_jx0.html</c> and
    /// <c>ksmassinertiaparam_getaxisx.html</c> — the principal values and the axis directions are
    /// «применимо только для трехмерных объектов».
    /// INVARIANT: a missing interface is a REFUSAL (<c>INERTIA_NOT_AVAILABLE</c>), never a block of zeros;
    /// a value that does not read stays null with its reason named (the assembly rule lives in
    /// <see cref="InertiaBlock"/> and is unit-tested).
    /// History: docs/decisions/geometry.md#inertia</remarks>
    private InertiaDto ReadInertia(
        ksBody body, InertiaUnits units, InertiaReading materialDensity, List<string> unverified)
    {
        var bitVector = units == InertiaUnits.MKg ? KompasUnits.MassMKg : KompasUnits.MassMmKg;
        var properties = MassProperties(body, (uint)bitVector);
        if (properties is null)
        {
            // The interface did not come back: the kernel does not offer mass-centre characteristics on
            // this body. A zero block would be indistinguishable from a measured zero moment.
            throw new KompasContractException(
                ErrorCodes.InertiaNotAvailable,
                "CalcMassInertiaProperties не вернул ksMassInertiaParam: моменты инерции на этой "
                + "геометрии недоступны. Ноль вместо непрочитанного момента не публикуется.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["unit_selector"] = bitVector });
        }

        var block = InertiaBlock.Build(
            units == InertiaUnits.MKg ? "m|kg" : "mm|kg",
            InertiaBlock.CentralSystem,
            materialDensity,
            Scalar(() => properties.jx, "jx"),
            Scalar(() => properties.jy, "jy"),
            Scalar(() => properties.jz, "jz"),
            Scalar(() => properties.jxy, "jxjy"),
            Scalar(() => properties.jxz, "jxz"),
            Scalar(() => properties.jyz, "jyz"),
            Scalar(() => properties.jx0z, "jx0z"),
            Scalar(() => properties.jy0z, "jy0z"),
            Scalar(() => properties.jx0y, "jx0y"),
            Scalar(() => properties.jx0, "jx0"),
            Scalar(() => properties.jy0, "jy0"),
            Scalar(() => properties.jz0, "jz0"),
            Axis(properties, 0),
            Axis(properties, 1),
            Axis(properties, 2));

        if (block.Notes.Count > 0)
        {
            // The measurement level names the fact; the block carries the per-value reasons. Both, because
            // a client reading only unverified_aspects must still learn that the block is partial.
            unverified.Add(
                $"inertia_partial — {block.Notes.Count} значений блока inertia не прочитано; причины в inertia.notes");
        }

        return block;
    }

    /// <summary>One mass-centre scalar; a value that is not finite, or does not read, is a NAMED failure —
    /// never a zero.</summary>
    private static InertiaReading Scalar(Func<double> reader, string field)
    {
        try
        {
            return InertiaReading.From(reader(), field);
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException or TargetInvocationException or InvalidCastException)
        {
            return InertiaReading.Failed($"{field}_not_read — свойство {field} не читается: {ex.GetType().Name}");
        }
    }

    /// <summary>Direction of one principal central axis (<c>GetAxisX/Y/Z</c>); an axis that did not read
    /// stays null, never an invented (0,0,0).</summary>
    private static InertiaAxisReading Axis(ksMassInertiaParam properties, int axis)
    {
        var name = axis switch { 0 => "x", 1 => "y", _ => "z" };
        try
        {
            double x = 0, y = 0, z = 0;
            var ok = axis switch
            {
                0 => properties.GetAxisX(out x, out y, out z),
                1 => properties.GetAxisY(out x, out y, out z),
                _ => properties.GetAxisZ(out x, out y, out z),
            };

            if (ok && double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z))
            {
                return InertiaAxisReading.Ok(new[] { x, y, z });
            }

            return InertiaAxisReading.Failed(
                $"principal_axis_{name}_not_read — GetAxis{name.ToUpperInvariant()} вернул "
                + (ok ? "нечисловой вектор" : "false"));
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException or TargetInvocationException or InvalidCastException)
        {
            return InertiaAxisReading.Failed(
                $"principal_axis_{name}_not_read — GetAxis{name.ToUpperInvariant()} прервался: {ex.GetType().Name}");
        }
    }

    private double? ReadVolume(DocumentEntry document)
    {
        try
        {
            if (document.PartNow().GetMainBody() is not ksBody body)
            {
                return null;
            }

            return MassProperties(body, (uint)KompasUnits.MassMmKg)?.v;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Re-read a volume DELTA by the same route as the first read: the "before" volume is a
    /// pre-operation number and is NOT re-read, only the volume after the operation is. Used as the
    /// second measurement of the declared-expectation rule when the first read did not confirm.
    /// History: docs/decisions/adapter-core.md#declared-expectation-rule</summary>
    private double? ReReadDelta(double? volumeBefore, DocumentEntry document) =>
        volumeBefore is double before && ReadVolume(document) is double after ? before - after : (double?)null;

    private static bool SafeIsCreated(ksEntity entity)
    {
        try
        {
            return entity.IsCreated();
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException)
        {
            return false;
        }
    }

    private void RequirePart(DocumentEntry document)
    {
        if (document.Kind == DocumentKind.Drawing)
        {
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                "Геометрические операции недоступны для чертежа.",
                details: new Dictionary<string, object?> { ["kind"] = document.Kind.ToString() });
        }
    }

    private DocumentEntry RequireReferenceDocument(string referenceId)
    {
        if (!References.TryGet(referenceId, out var stored) || stored is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{referenceId}' не найдена в реестре.",
                RetryPolicy.ReacquireContext);
        }

        return RequireDocument(stored.DocumentId);
    }

    private ReferenceDto ToDto(StoredReference reference, string? semanticHint) => new()
    {
        Id = reference.Id,
        Kind = reference.Kind,
        DocumentId = reference.DocumentId,
        Revision = reference.Revision,
        PersistentFeatureId = reference.PersistentFeatureId,
        SemanticHint = semanticHint,
    };
}

/// <summary>Result of a sketch edit. <see cref="DeletedEntities"/> counts the objects the clear issued
/// <c>IDrawingObject.Delete()</c> on and <see cref="ExpectedDeleted"/> how many the sketch held — the
/// difference is not smoothed away: a partial cleanup means a dirty profile. Neither is the verdict: the
/// composition is re-read after the edit and a mismatch is a refusal, not a success.
/// <see cref="ProfileAreaUnavailable"/> is why <see cref="ProfileAreaMm2"/> is null: the SERVER's reading of
/// the input, with the PLACE (the caller's primitive numbers and where they meet), never the kernel's
/// verdict.
/// History: docs/decisions/adapter-sketch.md#sketch-replace, adapter-sketch.md#profile-input-diagnosis</summary>
public sealed record EditSketchResult(
    int EntityCount,
    IReadOnlyList<string> Kinds,
    bool EditClosedOut,
    double? ProfileAreaMm2,
    int DeletedEntities = 0,
    int ExpectedDeleted = 0,
    string? ProfileAreaUnavailable = null);

/// <summary>What the server's own analysis of the sketch INPUT says. It is deliberately NOT a confirmation
/// of the kernel: <c>passed</c> means "the server's reading is consistent", not "КОМПАС accepted it".</summary>
public enum SketchInputCheck
{
    /// <summary>The chain is assembled, closed, unbranched and free of self-intersections.</summary>
    Passed,

    /// <summary>A structural defect of the caller's contour, named with its place.</summary>
    Failed,

    /// <summary>The server cannot analyse this input — an empty profile, a spline, or a profile this
    /// session did not draw.</summary>
    NotAvailable,
}

/// <summary>Result of closing a sketch edit. <see cref="ProfileClosedConfirmed"/> stays false: closedness is
/// not readable from <c>ksSketchDefinition</c>, so the kernel's confirmation is never claimed.
/// <see cref="ProfileInputCheck"/> is the SERVER's reading of the input, with its reason in
/// <see cref="ProfileInputReason"/>; <see cref="Warnings"/> carries the non-fatal note when the caller
/// required a closed profile and the server's reading disagrees.
/// History: docs/decisions/adapter-sketch.md#finish-sketch-input-check</summary>
public sealed record FinishSketchResult(
    bool ProfileClosedConfirmed,
    IReadOnlyList<string> UnverifiedAspects,
    SketchInputCheck ProfileInputCheck,
    string? ProfileInputReason = null,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Result of an extrusion. <see cref="TargetBodyIndex"/> is the index of the body the caller
/// declared as the target, and <see cref="BodyChanges"/> is what the before/after measurements for each body
/// actually ended up being. Both exist because <c>Create() == true</c> proves nothing: probe P2.6 measured
/// that when the declared target and the contour contradict each other, KOMPAS answers true and changes no
/// body.</summary>
public sealed record ExtrudeResult(
    ReferenceDto FeatureRef,
    int BodyCount,
    double? VolumeMm3,
    VerificationDto Verification,
    int? TargetBodyIndex = null,
    IReadOnlyList<string>? BodyChanges = null,
    /// <summary>Sum of the volumes of all bodies in the document BEFORE the operation. null — not read.</summary>
    double? DocumentVolumeBeforeMm3 = null,
    /// <summary>Sum of the volumes of all bodies AFTER the operation — same as <see cref="VolumeMm3"/>.</summary>
    double? DocumentVolumeAfterMm3 = null,
    /// <summary>Material increment by THIS feature (for cut — removed). null — not measured, not zero.</summary>
    double? VolumeDeltaMm3 = null,
    /// <summary>Basis of the increment: <c>target_body_N</c>, <c>new_body_volume</c>,
    /// <c>existing_body_N_delta</c> or <c>not_attributable</c>.</summary>
    string? VolumeDeltaBasis = null,
    /// <summary>What <see cref="VolumeMm3"/> means.</summary>
    string? VolumeNote = null,
    /// <summary>Where the material this feature REMOVED lay, in part coordinates — <c>+z</c>/<c>−z</c> and so
    /// on. Cut only; null for base/boss and when the gabarit did not name a side. MEASURED from the target
    /// body's box, not mapped from <c>direction</c>: for a cut, <c>positive</c> removes material AGAINST the
    /// sketch normal (v24 help), so the request alone would mislead.</summary>
    string? MaterialRemovedToward = null,
    /// <summary>Where the material this feature ADDED lies, in part coordinates. Base/boss only.</summary>
    string? MaterialAddedToward = null,
    /// <summary>Why <see cref="MaterialRemovedToward"/>/<see cref="MaterialAddedToward"/> is not named, when
    /// it is not. Named rather than left empty, so "not determined" is not read as "no direction".</summary>
    string? MaterialTowardUnavailable = null,
    /// <summary>Which source named the side: <c>measured_box_shift</c> (the measured shift of the target
    /// body's gabarit) or <c>sketch_normal_rule</c> (the documented sketch-normal rule, which also works when
    /// the gabarit does not move). Null when neither source was available.</summary>
    string? MaterialTowardSource = null,
    /// <summary>The sketch normal read in part coordinates by the documented route, or null when unreadable.
    /// The basis of <c>sketch_normal_rule</c>, published so the side can be audited rather than trusted.</summary>
    double[]? MaterialTowardSketchNormal = null,
    /// <summary>Non-fatal findings that the caller must not miss — e.g. the two side sources disagreeing.</summary>
    IReadOnlyList<string>? Warnings = null,
    /// <summary>The side the caller asked for in part coordinates, echoed back, or null when the caller used
    /// <c>direction</c>. Trailing so as not to shift the positional arguments.
    /// History: docs/decisions/adapter-core.md#material-toward-input</summary>
    string? MaterialTowardRequested = null,
    /// <summary>The KOMPAS word the requested side resolved to: <c>positive</c> or <c>negative</c>. Published
    /// whenever <see cref="MaterialTowardRequested"/> is set, including in the refusal that names a resolved
    /// side (a one-sided cut that changed nothing).</summary>
    string? DirectionResolved = null,
    /// <summary>The requested side as a unit axis in part coordinates, or null when <c>direction</c> was
    /// used. Published so the translation can be audited against <see cref="MaterialTowardSketchNormal"/>.</summary>
    double[]? MaterialTowardRequestedAxis = null);

public sealed record RebuildResult(long NewRevision, DocumentContextDto Context);

/// <param name="Notes">Named facts about the read — e.g. that the rows of a component are in the component's
/// own frame.</param>
public sealed record TopologyReadResult(
    int FaceCount,
    int RawEdgeReferences,
    int UniqueEdgeCount,
    IReadOnlyList<FaceRowDto> Faces,
    IReadOnlyList<EdgeRowDto> Edges,
    IReadOnlyList<string>? Notes = null)
{
    /// <summary>What the answer read: the named topology check, its level, and every face or edge the
    /// read could not describe. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }

    /// <summary>Faces that passed the filter, before the row limit and before any kind that was not
    /// requested. <c>null</c> when faces were not asked for.</summary>
    public int? MatchedFaceCount { get; init; }

    /// <summary>Edges that passed the filter, before the row limit. <c>null</c> when edges were not
    /// asked for.</summary>
    public int? MatchedEdgeCount { get; init; }

    /// <summary>Whether the row limit cut the answer: the rows sent are FEWER than the matched
    /// elements, and <c>row_limit</c> in the notes names both numbers.</summary>
    public bool Truncated { get; init; }

    /// <summary>The detail the answer was read with: <c>full</c> or <c>brief</c>.</summary>
    public string? Detail { get; init; }

    /// <summary>Where the body came from: <c>body_ref</c>, <c>component_ref</c> or <c>only_body</c> (the
    /// document holds exactly one body and none was named).</summary>
    public string? BodySource { get; init; }

    /// <summary>What the read counted and dropped, cause by cause — the numbers the notes are worded from, so a
    /// selection that matched nothing can publish them without re-reading.
    /// History: docs/decisions/adapter-core.md#semantic-selection</summary>
    public TopologyReadCounts? Counts { get; init; }
}
