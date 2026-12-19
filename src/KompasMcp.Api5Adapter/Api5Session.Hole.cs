using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Schema;

namespace KompasMcp.Api5Adapter;

/// <summary>Native hole (docs/05 SM-07): three measured modes and a position away from the origin.</summary>
/// <remarks>
/// Basis — probe M (<c>docs/acceptance/api7/hole-modes.md</c>). TEST: M.2 counterbore, M.3 countersink
/// (an 11-row table), M.4 blind with a flat bottom (<c>ksDTBlind</c> does not exist — blind is
/// <c>ksDTValue</c>), M.5 position away (<c>Point3DParamSurface</c> + <c>ksOffsetByCoords</c>). ROUTE —
/// API7: an API5 hole (<c>NewEntity(o3d_hole=52)</c>) has no mode parameters. INVARIANT: volume on the MAIN body.
/// History: docs/decisions/adapter-features.md#hole-route
/// </remarks>
public partial class Api5Session
{
    /// <summary>Hole family name in server responses.</summary>
    private const string HoleFamily = "hole";

    /// <summary>Tolerance for matching a body to a hole by the cylindrical-face radius, mm.</summary>
    private const double HoleRadiusToleranceMm = 0.01d;

    /// <summary>Tolerance for comparing the WRITTEN number with the read-back one on edit, mm.</summary>
    /// <remarks><c>1e-6</c> is the same tolerance used on CREATION (<c>HoleParametersMatch</c>), and it
    /// is not "by eye": the probe read the written values back with no divergence, while a derived
    /// countersink depth returned with the kernel's own noise — which is far beyond this tolerance and
    /// does not mask "not applied".</remarks>
    private const double HoleEditToleranceMm = 1e-6d;

    /// <summary>The read text of a spherical bottom, as <c>IHole3D.EndFaceType</c> spells it.</summary>
    private const string SphereEndFace = "ksEFSphere";

    /// <summary>Create a native hole of a measured mode. A bridge refusal is returned as
    /// <c>CAPABILITY_UNAVAILABLE</c> with a cause, not a silent null: the caller must tell "API7
    /// unavailable" from "KOMPAS rejected the parameter".</summary>
    /// <remarks>The base face is taken by an explicit <c>face:</c> reference, not "the top face of the
    /// body". Probe M chose the largest face by area, but that was a probe technique: <c>BaseSurface</c>
    /// is the client's decision where to drill, and the server may not substitute a guess for
    /// it.</remarks>
    public HoleResult Hole(HoleCommand command)
    {
        if (!References.TryGet(command.FaceRef, out var anchor) || anchor is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{command.FaceRef}' не найдена в реестре.",
                RetryPolicy.ReacquireContext);
        }

        var document = RequireDocument(anchor.DocumentId);
        if (anchor.Payload is not ksFaceDefinition face)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Ссылка '{command.FaceRef}' указывает не на грань (kind={anchor.Kind}).",
                details: new Dictionary<string, object?> { ["kind"] = anchor.Kind });
        }

        ValidateHoleMode(command);

        var ordinal = ++_holeOrdinal;

        // The base face reduced to its PLANE before the mutation: the axis is read from the body after it,
        // and the two together are what tells "drilled into the face that was asked for" from "into
        // another one" (the volume cannot tell them apart on a body with equivalent faces).
        var baseFacePlane = PlanarPlacementOf(face);

        var volumeBefore = ReadVolume(document);
        var facesBefore = CountFaces(document);
        var bodiesBefore = CountBodies(document);

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "причина не известна") +
                ". Параметры режима родного отверстия живут только в HoleParameters API7; " +
                "признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        // IChamfer.BaseObjects and IHoleDisposal.BaseSurface take an API7 object, so the face must
        // cross the bridge: an untransferred face is a value API7 will not accept.
        var baseSurface = bridge.TransferTo7(face) as IModelObject;
        if (baseSurface is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Опорная грань не перенесена в API7 (" +
                (bridge.BridgeFailure ?? "TransferInterface вернул null") + ") — отверстие не создавалось.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    [FeatureCreateFailure.DetailKey] = HoleCreateFailureSnapshot(
                        command, holeTypeRead: null, objectError: null, ordinal: ordinal, failure: null,
                        kompasUnread: "не читалось: отказ до вызова КОМПАС — грань не перенесена в API7"),
                });
        }

        var placementNotes = new List<string>();
        // The documented reason route is cleared BEFORE the call, so the code read after a refusal is this
        // call's own and not a stale one from an earlier operation.
        ClearKompasResult(document);
        var (created, failure, reportedCountersinkDepth) =
            CreateHoleMode(container, command, baseSurface, placementNotes);

        if (!created)
        {
            var details = new Dictionary<string, object?>
            {
                ["api7_failure"] = failure,
            };
            // The routes are read FIRST: every text read clears the same error store, so a later COM read
            // would leave the snapshot with a stale or missing code.
            details[FeatureCreateFailure.DetailKey] = HoleCreateFailureSnapshot(
                command, holeTypeRead: null, objectError: null, ordinal: ordinal,
                failure: ReadKompasFailure(document));
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Отверстие через IHole3D не создано: " + (failure ?? "причина не сообщена"),
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: details);
        }

        // Without RebuildModel the API7 write stays a representation: MEASURED by probe E on
        // IExtrusion.Sketch and repeated on the chamfer F.10 and the fillet. The call order is part of
        // the contract, not style. The settle is told the mutation's direction: a hole only removes
        // material, so a control rebuild that brings the volume BACK UP dropped the hole instead of
        // building it, and the verdict below must not be taken on that state.
        // History: docs/decisions/adapter-features.md#hole-settle
        RebuildApi7AndSettle(container, document, SettleDirection.RemovesMaterial);
        BumpRevision(document, "hole." + command.Mode.ToString().ToLowerInvariant());

        var volumeAfter = ReadVolume(document);
        var facesAfter = CountFaces(document);
        var bodiesAfter = CountBodies(document);

        var count = Api7Hole.Count(container);
        var readBack = count is int n and > 0 ? Api7Hole.Read(container, n - 1) : null;
        // ALL axes of the matching radius are read, not the first: with several holes of one diameter
        // "the first match" is a neighbour's axis, and the created feature's coordinate would be
        // attributed to it. Below, the requested position is compared against the list separately.
        // The entrance of through_conic is the cone itself, so its axis comes from the conical face.
        var entranceAxes = EntranceAxes(document, command.DiameterMm / 2d, IsConicEntrance(command.Mode));
        var axisOrigins = entranceAxes.Select(axis => axis.Point).ToList();
        var center = axisOrigins.Count > 0 ? axisOrigins[0] : null;

        // The feature's own state is read BEFORE the checks and the reference is registered FIRST: a
        // refusal must hand the client the feature that stayed in the tree, so the order is the one
        // kompas_fillet/kompas_chamfer use. "Update() returned true" is not application.
        // History: docs/decisions/adapter-features.md#hole-false-success
        var reference = FindHoleEntity(document);
        var referenceDto = reference is null
            ? null
            : References.Register("feature", document.Id, document.Revision, reference);
        var objectError = reference is null ? (int?)null : ReadFeatureState(reference).ObjectError;

        var checks = new List<NamedCheck>
        {
            new("hole_created", reference is not null && objectError == 0,
                Observed: objectError is int readError
                    ? command.Mode.ToString() + ", object_error="
                        + readError.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : command.Mode.ToString() + ", признак не найден в дереве",
                Expected: "признак найден в дереве, object_error = 0"),
            new("parameters_read_back", HoleParametersMatch(readBack, command),
                Observed: DescribeHole(readBack),
                Expected: DescribeHoleCommand(command)),
            new("face_count_grew", facesAfter is double after && facesBefore is double before && after > before,
                Observed: $"{facesBefore}→{facesAfter}",
                Expected: "цилиндрическая грань отверстия добавилась"),
            new("body_count_unchanged", bodiesAfter == bodiesBefore,
                Observed: bodiesAfter.ToString(System.Globalization.CultureInfo.InvariantCulture), Expected: "число тел не изменилось"),
        };

        var positionComparable = OffsetsCompareInPartFrame(face);
        var unverified = new List<string>();
        if (command.OffsetXMm is not null || command.OffsetYMm is not null)
        {
            var wantedX = command.OffsetXMm ?? 0d;
            var wantedY = command.OffsetYMm ?? 0d;
            if (!positionComparable)
            {
                // MEASURED: the offsets are given along the SUPPORT FACE's own axes (M.5), while
                // EntranceAxes answers in PART coordinates. The two agree only when the face
                // frame coincides with the part frame, which the documented API publishes for a face
                // perpendicular to the part Z axis and for no other orientation. Comparing anyway
                // reported position_applied=false on a CORRECT hole on a +Y face - a false check is
                // worse than a named gap.
                // History: docs/decisions/adapter-core.md#hole-position-frame
                unverified.Add(
                    "position_check_frame_unavailable — опорная грань не перпендикулярна оси Z детали, "
                    + "поэтому запрошенные offset_x_mm/offset_y_mm заданы в кадре ГРАНИ, а прочитанная "
                    + "ось — в координатах ДЕТАЛИ: сверить их нечем, и проверка положения не "
                    + "выполнялась. "
                    + (center is not null
                        ? "Центр оси прочитан и опубликован в center_mm"
                        : "Ось диаметра Ø" + command.DiameterMm.ToString("0.###",
                            System.Globalization.CultureInfo.InvariantCulture)
                            + " мм на теле не найдена: center_mm пуст, прочитанного центра нет"));
            }
            else
            {
                // It is searched AMONG ALL axes, not at the first: the request "shift to (25, 15)" is
                // satisfied if an axis with those coordinates exists on the body, and not satisfied if it
                // does not, even when a foreign axis of the matching radius stands nearby.
                var matching = axisOrigins.FirstOrDefault(o =>
                    FacePlacementMatch.AxisOriginAt(o, wantedX, wantedY));
                checks.Add(new NamedCheck(
                    "position_applied",
                    matching is not null,
                    Observed: axisOrigins.Count == 0
                        ? "осей отверстия на теле нет"
                        : string.Join("; ", axisOrigins.Select(o => $"({o[0]:0.###}, {o[1]:0.###})")),
                    Expected: $"({wantedX:0.###}, {wantedY:0.###})"));
            }
        }

        var materialRemoved = volumeBefore is double b && volumeAfter is double a && a < b;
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
            // Direction only, and only when BOTH volumes were read: an unread pair is an unperformed
            // check, not a failed one.
            checks.Add(new NamedCheck(
                "volume_delta",
                materialRemoved,
                Observed: (volumeBefore!.Value - volumeAfter!.Value)
                    .ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                Expected: "не задано — проверено только направление"));
        }

        // A feature error and a measured no-op are REFUSALS, and both stand BEFORE the declared-expectation
        // comparison: that comparison is the geometry check of an operation that HAPPENED. A hole always
        // removes material, so an unmoved volume means the feature never reached the body - but only on a
        // state the model had stopped changing. The settle's own verdict decides which of the two it is.
        // History: docs/decisions/adapter-features.md#hole-false-success, #hole-settle
        var settle = LastRebuildSettlement;
        var stateStable = settle is { Settled: true };
        var effect = HoleEffectPolicy.Evaluate(
            objectError, volumeBefore, volumeAfter, facesBefore, facesAfter, declared.IsNotConfirmed,
            stateStable);
        var featureNote = referenceDto is null
            ? " Признак в дереве API5 не найден: удалять нечего."
            : " Признак ОСТАЛСЯ в дереве: удалите его вызовом kompas_delete_feature по feature_ref и "
                + "повторите вызов.";
        // WHAT THE SETTLE MEASURED, in the answer: the readings a later investigation cannot take again.
        // History: docs/decisions/adapter-features.md#hole-settle
        var snapshot = new Dictionary<string, object?>
        {
            ["api7_update_returned"] = true,
            ["feature_in_tree"] = reference is not null,
            ["volume_before_mm3"] = volumeBefore,
            ["volume_after_mm3"] = volumeAfter,
            ["volume_noise_mm3"] = BodyChangePolicy.VolumeNoiseMm3,
            ["face_count_before"] = facesBefore,
            ["face_count_after"] = facesAfter,
            ["rebuild_attempts"] = settle?.Attempts,
            ["rebuild_baseline_volume_mm3"] = settle?.BaselineMm3,
            ["rebuild_readings_mm3"] = settle?.ReadingsMm3,
            ["rebuild_stable"] = settle is { Settled: true },
        };
        if (effect.Verdict == HoleEffectVerdict.FeatureError)
        {
            var details = new Dictionary<string, object?>
            {
                ["code"] = HoleEffectPolicy.FeatureErrorDetailCode,
                ["object_error"] = effect.ObjectError,
                ["feature_ref"] = referenceDto?.Id,
                ["revision_after"] = document.Revision,
            };
            // The creation itself SUCCEEDED, so the error routes belong to no refused call: the snapshot
            // names that instead of attaching the last error of the session to this refusal.
            details[FeatureCreateFailure.DetailKey] = HoleCreateFailureSnapshot(
                command, holeTypeRead: null, objectError: effect.ObjectError, ordinal: ordinal,
                failure: null,
                kompasUnread: "не читалось: признак создан, отказ — по object_error признака");
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Отверстие создано (IHole3D.Update() вернул true), но признак сообщает об ошибке ядра "
                + "КОМПАС: object_error="
                + effect.ObjectError!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "." + featureNote,
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: details);
        }

        if (effect.Verdict is HoleEffectVerdict.NoGeometryChange or HoleEffectVerdict.EffectUnsettled)
        {
            var unsettled = effect.Verdict == HoleEffectVerdict.EffectUnsettled;
            var details = new Dictionary<string, object?>(snapshot)
            {
                ["code"] = effect.RefusalDetailCode,
                ["object_error"] = effect.ObjectError,
                ["feature_ref"] = referenceDto?.Id,
                ["revision_after"] = document.Revision,
            };
            details[FeatureCreateFailure.DetailKey] = HoleCreateFailureSnapshot(
                command, holeTypeRead: null, objectError: effect.ObjectError, ordinal: ordinal,
                failure: null,
                kompasUnread: "не читалось: признак создан, отказ — по измеренному нулевому эффекту");
            throw new KompasContractException(
                effect.RefusalErrorCode!,
                unsettled
                    // NOT "the body did not change": the model had not stopped changing, so the pair below
                    // is a reading of a state that is not established as built. Named as such, with what
                    // the settle saw and with what stayed in the model.
                    ? "Отверстие создано (IHole3D.Update() вернул true, object_error=0), но модель не "
                        + "пришла к устойчивому состоянию, поэтому «тело не изменилось» не утверждается: "
                        + "после собственного перестроения операции объём был " + Num(settle?.BaselineMm3)
                        + ", контрольные перестроения дали "
                        + Numbers(settle?.ReadingsMm3) + ", объём " + Num(volumeBefore) + " → "
                        + Num(volumeAfter) + ", граней " + Num(facesBefore) + " → " + Num(facesAfter)
                        + ". Признак мог примениться позже: перечитайте объём вызовом kompas_get_context "
                        + "или повторите перестроение, прежде чем вывод." + featureNote
                    : "Отверстие создано (IHole3D.Update() вернул true, object_error=0), но тело не "
                        + "изменилось: объём " + Num(volumeBefore) + " → " + Num(volumeAfter) + ", граней "
                        + Num(facesBefore) + " → " + Num(facesAfter) + " при пороге шума "
                        + BodyChangePolicy.VolumeNoiseMm3.ToString("0.#####e+0",
                            System.Globalization.CultureInfo.InvariantCulture)
                        + " мм³. Отверстие всегда снимает материал, поэтому неизменный объём означает, что "
                        + "признак не применён к телу, и модель на этом состоянии остановилась." + featureNote,
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: details);
        }

        // The base face is a REFERENCE too, so the hole may land on a different face. The axis is read
        // from the body, and the check stands after the two refusals above and before the declared
        // expectation: an axis on the wrong face is a more precise finding than a mismatched delta.
        // History: docs/decisions/adapter-features.md#edge-placement-other-ops
        CheckHolePlacement(document, command, objectError, ordinal, baseFacePlane,
            command.Mode == HoleMode.BlindFlat, IsConicEntrance(command.Mode), referenceDto?.Id,
            checks, unverified);

        var geometryConfirmed = effect.Verdict == HoleEffectVerdict.Confirmed
            && readBack is not null
            && checks.Exists(c => c.Name == "parameters_read_back" && c.Passed)
            && checks.TrueForAll(c => c.Name != "position_applied" || c.Passed);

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
            unverified.Add(
                "geometry_not_confirmed — КОМПАС принял запись, но измерение не подтвердило ожидаемую геометрию");
        }

        if (command.ExpectedVolumeDeltaMm3 is null)
        {
            unverified.Add(
                "expected_volume_delta_not_supplied — аналитическое ожидание дельты не задавал " +
                "вызывающий, численного доказательства нет");
        }

        if (command.Mode == HoleMode.ThroughCountersink)
        {
            // The derived depth is a MEASURED feature, not a caveat: with the "diameter + angle" method
            // writing to CountersinkDepth has no effect and the object returns its own number. The
            // returned value is therefore published, and it is stated here why it may differ from the
            // requested one.
            unverified.Add(
                "countersink_depth_derived — при способе «диаметр + угол» глубина зенковки " +
                "производна от угла (измерено M.3: запись 2/4/6 не меняет ничего, объект " +
                "возвращает (rM − rP)/tan(угол/2), где rM — радиус устья, rP — радиус пилота). " +
                "Сверяйте countersink_depth_mm, а не запрошенное число");
        }

        unverified.Add(
            "single_face_only — измерялся только один базовый случай на режим (M.2/M.3/M.4); " +
            "на наклонных гранях и в многотельных деталях режимы не проверялись");

        // The published depth is what the READ-BACK gives: on the countersink mode the object returns its
        // own derived number, and on the counterdrill mode the same formula is applied to the two diameters
        // that mode exposes (see Api7Hole.Read). The write path's own report is not used: it exists only
        // for the countersink branch and would leave the counterdrill answer empty.
        var countersinkDepth = readBack?.CountersinkDepthMm ?? reportedCountersinkDepth;

        if (referenceDto is null)
        {
            // A reference to a feature the API5 tree does not show must not be issued: an edit through
            // it would fail anyway, and the caller would learn of it later.
            unverified.Add("feature_ref_withheld — признак не найден в дереве API5, ссылка не выдана");
            return new HoleResult(
                null,
                KompJson.EnumName(command.Mode),
                readBack?.DiameterMm,
                readBack?.DepthMm,
                countersinkDepth,
                center,
                bodiesAfter,
                volumeAfter,
                new VerificationDto(VerificationLevel.CallReturned, checks, unverified),
                string.Join(", ", placementNotes),
                Warnings: DeclaredExpectation.Warnings(declared));
        }

        return new HoleResult(
            ToDto(referenceDto, $"hole Ø{command.DiameterMm:0.###} {command.Mode}"),
            KompJson.EnumName(command.Mode),
            readBack?.DiameterMm,
            readBack?.DepthMm,
            countersinkDepth,
            center,
            bodiesAfter,
            volumeAfter,
            new VerificationDto(
                geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            string.Join(", ", placementNotes),
            Warnings: DeclaredExpectation.Warnings(declared));
    }

    /// <summary>Whether the requested offsets may be compared with a PART-frame axis origin.</summary>
    /// <remarks>MEASURED: the offsets are given along the SUPPORT FACE's own axes (M.5), while
    /// the axis readers answer in PART coordinates. The documented API publishes a face frame that
    /// coincides with the part frame only for a face perpendicular to the part Z axis; for any other
    /// orientation the two pairs are different quantities, and comparing them reported a failed check on
    /// a CORRECT hole on a +Y face. An unreadable normal is NOT comparable either: a comparison that
    /// could not be framed is an unperformed check, not a passed one.
    /// History: docs/decisions/adapter-core.md#hole-position-frame</remarks>
    private static bool OffsetsCompareInPartFrame(ksFaceDefinition face)
    {
        try
        {
            var normal = SurfaceNormalAtMiddle(face);
            return normal is { Length: >= 3 } && Math.Abs(Math.Abs(normal[2]) - 1d) <= 1e-6;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>Whether the mode's entrance is the cone itself (no cylinder of the entrance diameter).
    /// </summary>
    /// <remarks>MEASURED: <c>through_conic</c> builds only <c>ksHTConic</c>; the counterbore, countersink
    /// and counterdrill modes leave a pilot cylinder of <c>diameter_mm</c> (rows HO.1–HO.3), so their
    /// axis is read from that cylinder as before.
    /// History: docs/decisions/adapter-features.md#hole-conic-position</remarks>
    private static bool IsConicEntrance(HoleMode mode) => mode == HoleMode.ThroughConic;

    /// <summary>One mode — one branch. Returns (created, failure cause, reported countersink depth): a
    /// triple, not a pair, because the countersink has a field the object computes itself, and losing
    /// it would pass a written number off as the effective one.</summary>
    private static (bool Created, string? Failure, double? ReportedDepth) CreateHoleMode(
        IModelContainer container,
        HoleCommand command,
        IModelObject baseSurface,
        List<string> placementNotes)
    {
        // The position is a COMMON step for all three modes, not a blind-specific one. An earlier
        // revision supported the offset only in the blind_flat branch: acceptance HO.6 showed that a
        // through counterbore with offset_x_mm=-20 SILENTLY stayed at the origin and returned err=None,
        // passing a wrong position off as done. The offset is therefore an injected step each mode runs
        // between Add() and Update() on ITS OWN object: a separate Add() would create a second feature
        // and leave the first unfinished.
        // History: docs/decisions/adapter-features.md#hole-offset-common
        var wantsOffset = command.OffsetXMm is not null || command.OffsetYMm is not null;
        Func<IHoleDisposal, PlacementOutcome>? place = wantsOffset
            ? disposal =>
            {
                var outcome = Api7Hole.TryPlaceByCoordinates(
                    disposal, command.OffsetXMm ?? 0d, command.OffsetYMm ?? 0d);
                placementNotes.AddRange(outcome.Notes);
                if (!outcome.Applied)
                {
                    placementNotes.Add(
                        "позиционирование не применено: " + (outcome.Failure ?? "причина не сообщена"));
                }

                return outcome;
            }
            : null;

        switch (command.Mode)
        {
            case HoleMode.BlindFlat:
                var blind = Api7Hole.TryCreateBlindFlat(
                    container, baseSurface, command.DiameterMm, command.DepthMm!.Value, place);
                return (blind.Created, blind.Failure, null);

            case HoleMode.BlindSphere:
                // The same route as the flat blind, one member apart: the bottom is part of the mode.
                var sphere = Api7Hole.TryCreateBlindFlat(
                    container, baseSurface, command.DiameterMm, command.DepthMm!.Value, place,
                    sphericalBottom: true);
                return (sphere.Created, sphere.Failure, null);

            case HoleMode.ThroughConic:
                var conic = Api7Hole.TryCreateConic(
                    container, baseSurface, command.DiameterMm, command.ConicAngleDeg!.Value, place);
                return (conic.Created, conic.Failure, null);

            case HoleMode.ThroughCounterbore:
                var counterbore = Api7Hole.TryCreateCounterbore(
                    container,
                    baseSurface,
                    command.DiameterMm,
                    command.CounterboreDiameterMm!.Value,
                    command.CounterboreDepthMm!.Value,
                    place);
                return (counterbore.Created, counterbore.Failure, null);

            case HoleMode.ThroughCountersink:
                var countersink = Api7Hole.TryCreateCountersink(
                    container,
                    baseSurface,
                    command.DiameterMm,
                    command.CountersinkDiameterMm!.Value,
                    command.CountersinkAngleDeg!.Value,
                    // The depth is written as zero and does not pretend to be meaningful: with the
                    // "diameter + angle" method it is derived and writing to it has no effect (M.3).
                    depthMm: 0d,
                    place);
                return (countersink.Created, countersink.Failure, countersink.ReportedDepthMm);

            case HoleMode.ThroughCounterdrill:
                var counterdrill = Api7Hole.TryCreateCounterdrill(
                    container,
                    baseSurface,
                    command.DiameterMm,
                    command.CounterboreDiameterMm!.Value,
                    command.CounterboreDepthMm!.Value,
                    command.CountersinkAngleDeg!.Value,
                    place);
                return (counterdrill.Created, counterdrill.Failure, null);

            default:
                return (false, $"режим '{command.Mode}' не реализован", null);
        }
    }

    /// <summary>"Field ↔ mode" rules. Refused before COM: mode numbers of different modes live in
    /// different interfaces, and "applied what we could, ignored the rest" would be silently wrong
    /// geometry here. The check is paid for by measurement — the cost of a mistake here is asymmetric:
    /// a spurious refusal is seen at once, while an accepted-and-ignored number survives to
    /// acceptance.</summary>
    private static void ValidateHoleMode(HoleCommand command)
    {
        if (command.DiameterMm <= 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Диаметр отверстия обязан быть положительным: КОМПАС принимает ноль и строит " +
                "признак без материала при неизменном объёме (тот же дефект, что у нулевого катета " +
                "фаски, F.12). Это не отверстие.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["diameter_mm"] = command.DiameterMm });
        }

        switch (command.Mode)
        {
            case HoleMode.BlindFlat:
            case HoleMode.BlindSphere:
                if (command.DepthMm is not double depth || depth <= 0d)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "При mode=blind_flat и blind_sphere нужна положительная depth_mm: глухое отверстие " +
                        "без глубины выразить нечем.",
                        RetryPolicy.Never);
                }

                RejectPresent("counterbore_diameter_mm", command.CounterboreDiameterMm, "blind_flat");
                RejectPresent("counterbore_depth_mm", command.CounterboreDepthMm, "blind_flat");
                RejectPresent("countersink_diameter_mm", command.CountersinkDiameterMm, "blind_flat");
                RejectPresent("countersink_angle_deg", command.CountersinkAngleDeg, "blind_flat");
                RejectPresent("conic_angle_deg", command.ConicAngleDeg, "blind_flat");
                break;

            case HoleMode.ThroughConic:
                RejectPresent("depth_mm", command.DepthMm, "through_conic");
                RejectPresent("counterbore_diameter_mm", command.CounterboreDiameterMm, "through_conic");
                RejectPresent("counterbore_depth_mm", command.CounterboreDepthMm, "through_conic");
                RejectPresent("countersink_diameter_mm", command.CountersinkDiameterMm, "through_conic");
                RejectPresent("countersink_angle_deg", command.CountersinkAngleDeg, "through_conic");
                RequireConeAngle(command.ConicAngleDeg, "through_conic");
                break;

            case HoleMode.ThroughCounterbore:
                RejectPresent("depth_mm", command.DepthMm, "through_counterbore");
                if (command.CounterboreDiameterMm is not double bore || bore <= 0d)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "При mode=through_counterbore нужен положительный counterbore_diameter_mm: " +
                        "без диаметра выточки режим отличается от сквозного отверстия только именем.",
                        RetryPolicy.Never);
                }

                if (command.CounterboreDepthMm is not double boreDepth || boreDepth <= 0d)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "При mode=through_counterbore нужна положительная counterbore_depth_mm.",
                        RetryPolicy.Never);
                }

                if (bore <= command.DiameterMm)
                {
                    // A recess narrower than the pilot removes nothing: the MEASURED formula M.2 gives
                    // zero or a negative ring, so the feature would build "successfully" with no
                    // geometry.
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Диаметр выточки обязан быть больше диаметра пилота: выточка уже пилота не " +
                        "снимает материал (измеренная формула M.2 — кольцо π/4·(D²−d²)·h).",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["counterbore_diameter_mm"] = bore,
                            ["diameter_mm"] = command.DiameterMm,
                        });
                }

                RejectPresent("countersink_diameter_mm", command.CountersinkDiameterMm, "through_counterbore");
                RejectPresent("countersink_angle_deg", command.CountersinkAngleDeg, "through_counterbore");
                RejectPresent("conic_angle_deg", command.ConicAngleDeg, "through_counterbore");
                break;

            case HoleMode.ThroughCountersink:
                RejectPresent("depth_mm", command.DepthMm, "through_countersink");
                if (command.CountersinkDiameterMm is not double mouth || mouth <= 0d)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "При mode=through_countersink нужен положительный countersink_diameter_mm — " +
                        "диаметр устья, а не пилота.",
                        RetryPolicy.Never);
                }

                if (command.CountersinkAngleDeg is not double angle || angle <= 0d || angle >= 180d)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "При mode=through_countersink нужен countersink_angle_deg в интервале (0; 180): " +
                        "вне его конус зенковки не строится. Измерялись 60, 90 и 120 (M.3).",
                        RetryPolicy.Never);
                }

                if (mouth <= command.DiameterMm)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Диаметр устья зенковки обязан быть больше диаметра пилота: устье уже пилота " +
                        "не снимает материал.",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["countersink_diameter_mm"] = mouth,
                            ["diameter_mm"] = command.DiameterMm,
                        });
                }

                RejectPresent("counterbore_diameter_mm", command.CounterboreDiameterMm, "through_countersink");
                RejectPresent("counterbore_depth_mm", command.CounterboreDepthMm, "through_countersink");
                RejectPresent("conic_angle_deg", command.ConicAngleDeg, "through_countersink");
                break;

            case HoleMode.ThroughCounterdrill:
                // Three numbers of THIS mode: the spotfacing diameter and depth, and the cone angle.
                // Reused field names, because the meaning is the same: the spotfacing IS the
                // cylindrical recess, and the angle is the cone's apex angle.
                RejectPresent("depth_mm", command.DepthMm, "through_counterdrill");
                RejectPresent("conic_angle_deg", command.ConicAngleDeg, "through_counterdrill");
                RequireSpotfacing(command, "through_counterdrill");
                RequireConeAngle(command.CountersinkAngleDeg, "through_counterdrill");
                if (command.CountersinkDiameterMm is not null)
                {
                    var allowed = HoleOwnFieldsList("through_counterdrill");
                    var details = new Dictionary<string, object?>
                    {
                        ["family"] = HoleFamily,
                        ["hole_mode"] = "through_counterdrill",
                        ["foreign_fields"] = new[] { "countersink_diameter_mm" },
                        ["allowed_fields"] = allowed,
                    };
                    ArgumentSuggestion.AddHints(details, new[] { "countersink_diameter_mm" }, allowed);
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "При mode=through_counterdrill countersink_diameter_mm не принимается: у этого " +
                        "режима ОДИН диаметр — counterbore_diameter_mm, он же диаметр зенковки. " +
                        "Принять второе число значило бы выдать за применённый параметр, которого " +
                        "ядро не читает.",
                        RetryPolicy.Never,
                        details: details);
                }

                break;

            default:
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Режим '{command.Mode}' не реализован: измерены blind_flat, blind_sphere, " +
                    "through_counterbore, through_countersink, through_conic и through_counterdrill.",
                    RetryPolicy.Never);
        }

        // The offset is given as a pair or not at all: one number of the two would leave the other
        // coordinate to the server's discretion, so the response would carry a different position than
        // requested.
        if ((command.OffsetXMm is null) != (command.OffsetYMm is null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Смещение задаётся парой offset_x_mm и offset_y_mm: одна координата без второй " +
                "оставляет другую на догадку сервера.",
                RetryPolicy.Never);
        }
    }

    /// <summary>The spotfacing pair, mandatory and positive, with the diameter above the pilot: a
    /// spotfacing no wider than the pilot removes nothing, and the kernel answers true anyway.</summary>
    private static void RequireSpotfacing(HoleCommand command, string mode)
    {
        if (command.CounterboreDiameterMm is not double diameter || diameter <= 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"При mode={mode} нужен положительный counterbore_diameter_mm — диаметр выточки, он же " +
                "диаметр зенковки.",
                RetryPolicy.Never);
        }

        if (command.CounterboreDepthMm is not double depth || depth <= 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"При mode={mode} нужна положительная counterbore_depth_mm — глубина выточки.",
                RetryPolicy.Never);
        }

        if (diameter <= command.DiameterMm)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Диаметр выточки обязан быть больше диаметра пилота: выточка уже пилота не снимает " +
                $"материал, а конус вырождается в ноль. Режим {mode}.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["counterbore_diameter_mm"] = diameter,
                    ["diameter_mm"] = command.DiameterMm,
                });
        }
    }

    /// <summary>The cone apex angle, mandatory and strictly inside (0; 180) — the same interval the
    /// countersink angle was measured in: outside it no cone is built.</summary>
    private static void RequireConeAngle(double? angleDeg, string mode)
    {
        if (angleDeg is double angle && angle > 0d && angle < 180d)
        {
            return;
        }

        throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            $"При mode={mode} нужен conic_angle_deg в интервале (0; 180) — это ПОЛНЫЙ угол при вершине, " +
            "а не половина: вне интервала конус не строится.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["conic_angle_deg"] = angleDeg });
    }

    private static void RejectPresent(string field, double? value, string mode)
    {
        if (value is not null)
        {
            var allowed = HoleOwnFieldsList(mode);
            var details = new Dictionary<string, object?>
            {
                ["family"] = HoleFamily,
                ["hole_mode"] = mode,
                ["foreign_fields"] = new[] { field },
                ["allowed_fields"] = allowed,
            };
            ArgumentSuggestion.AddHints(details, new[] { field }, allowed);
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"При mode={mode} поле {field} запрещено: оно принадлежит другому режиму, и принять " +
                "его значило бы выдать за применённый параметр, которого этот режим не читает. Свои поля: "
                + HoleOwnFields(mode) + ".",
                RetryPolicy.Never,
                details: details);
        }
    }

    /// <summary>The last operation element, which is the hole feature. The search is by
    /// <see cref="KompasObjectTypes.Hole3D"/> (583, <c>o3d_Hole3D</c>), NOT by
    /// <see cref="KompasObjectTypes.HoleOperation"/> (52).</summary>
    /// <remarks>MEASURED: the number the feature is CREATED with (<c>NewEntity(52)</c>) never appears in
    /// the tree — the live hole reads as <c>583</c> (<c>o3d_Hole3D</c>) — so a search by 52 never found it
    /// and <c>feature_ref</c> was wrongly withheld. Both tree collections are scanned deliberately.
    /// History: docs/decisions/adapter-features.md#hole-tree-type
    /// </remarks>
    private static ksEntity? FindHoleEntity(DocumentEntry document)
    {
        try
        {
            ksEntity? found = null;
            foreach (var kind in new[]
                     {
                         KompasObjectTypes.Of(KompasObjectTypes.OperationElement),
                         (short)-1,
                     })
            {
                if (document.PartNow().EntityCollection(kind) is not ksEntityCollection collection)
                {
                    continue;
                }

                for (var i = 0; i < collection.GetCount(); i++)
                {
                    if (collection.GetByIndex(i) is ksEntity entity
                        && entity.type == KompasObjectTypes.Hole3D)
                    {
                        found = entity;
                    }
                }
            }

            return found;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Compare the written with the read-back. Only the fields the mode actually reads are
    /// compared: for the countersink the depth is NOT compared with the requested one because it is
    /// derived, and demanding a match would give acceptance a knowingly false claim.</summary>
    private static bool HoleParametersMatch(HoleReadDto? read, HoleCommand command)
    {
        if (read is null)
        {
            return false;
        }

        var diameterOk = read.DiameterMm is double d && Math.Abs(d - command.DiameterMm) <= 1e-6;
        return command.Mode switch
        {
            HoleMode.BlindFlat => diameterOk
                && read.DepthMm is double depth && Math.Abs(depth - command.DepthMm!.Value) <= 1e-6,
            HoleMode.BlindSphere => diameterOk
                && read.DepthMm is double sphereDepth && Math.Abs(sphereDepth - command.DepthMm!.Value) <= 1e-6
                && read.EndFaceType == SphereEndFace,
            HoleMode.ThroughConic => diameterOk
                && read.ConicAngleDeg is double coneAngle
                && Math.Abs(coneAngle - command.ConicAngleDeg!.Value) <= 1e-6,
            HoleMode.ThroughCounterbore => diameterOk
                && read.SpotfacingDiameterMm is double bore
                && Math.Abs(bore - command.CounterboreDiameterMm!.Value) <= 1e-6
                && read.SpotfacingDepthMm is double boreDepth
                && Math.Abs(boreDepth - command.CounterboreDepthMm!.Value) <= 1e-6,
            HoleMode.ThroughCountersink => diameterOk
                && read.CountersinkDiameterMm is double mouth
                && Math.Abs(mouth - command.CountersinkDiameterMm!.Value) <= 1e-6
                && read.CountersinkAngleDeg is double angle
                && Math.Abs(angle - command.CountersinkAngleDeg!.Value) <= 1e-6,
            // The countersink diameter is NOT compared: this mode has one diameter, and demanding the
            // mouth the caller did not give would invent a field.
            HoleMode.ThroughCounterdrill => diameterOk
                && read.SpotfacingDiameterMm is double spotfacingDiameter
                && Math.Abs(spotfacingDiameter - command.CounterboreDiameterMm!.Value) <= 1e-6
                && read.SpotfacingDepthMm is double spotfacingDepth
                && Math.Abs(spotfacingDepth - command.CounterboreDepthMm!.Value) <= 1e-6
                && read.CountersinkAngleDeg is double counterdrillAngle
                && Math.Abs(counterdrillAngle - command.CountersinkAngleDeg!.Value) <= 1e-6,
            _ => false,
        };
    }

    /// <summary>The settle's readings as one text: a refusal that says the model never settled must show
    /// what each control rebuild answered, not only the endpoints.</summary>
    private static string Numbers(IReadOnlyList<double?>? readings) =>
        readings is { Count: > 0 }
            ? string.Join(" → ", readings.Select(Num))
            : "перестроений не было";

    private static string DescribeHole(HoleReadDto? read) =>
        read is null
            ? "IHole3D не читается"
            : $"тип={read.HoleType} D={Fmt(read.DiameterMm)} глубина={Fmt(read.DepthMm)} " +
              $"({read.DepthType}) дно={read.EndFaceType} выточка={Fmt(read.SpotfacingDiameterMm)}×" +
              $"{Fmt(read.SpotfacingDepthMm)} зенковка={Fmt(read.CountersinkDiameterMm)}@ " +
              $"{Fmt(read.CountersinkAngleDeg)}° h={Fmt(read.CountersinkDepthMm)}";

    private static string DescribeHoleCommand(HoleCommand command) => command.Mode switch
    {
        HoleMode.BlindFlat => $"тип=ksHTBase D={Fmt(command.DiameterMm)} глубина={Fmt(command.DepthMm)}",
        HoleMode.BlindSphere =>
            $"тип=ksHTBase дно=ksEFSphere D={Fmt(command.DiameterMm)} глубина={Fmt(command.DepthMm)}",
        HoleMode.ThroughCounterbore =>
            $"тип=ksHTCounterbore D={Fmt(command.DiameterMm)} выточка={Fmt(command.CounterboreDiameterMm)}×" +
            $"{Fmt(command.CounterboreDepthMm)}",
        HoleMode.ThroughCountersink =>
            $"тип=ksHTCountersinking D={Fmt(command.DiameterMm)} устье=" +
            $"{Fmt(command.CountersinkDiameterMm)}@ {Fmt(command.CountersinkAngleDeg)}°",
        HoleMode.ThroughConic =>
            $"тип=ksHTConic D={Fmt(command.DiameterMm)} угол={Fmt(command.ConicAngleDeg)}°",
        HoleMode.ThroughCounterdrill =>
            $"тип=ksHTCounterdrill D={Fmt(command.DiameterMm)} выточка={Fmt(command.CounterboreDiameterMm)}×" +
            $"{Fmt(command.CounterboreDepthMm)}@ {Fmt(command.CountersinkAngleDeg)}°",
        _ => command.Mode.ToString(),
    };

    private static string Fmt(double? value) =>
        value?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) ?? "не читается";

    /// <summary>What the server sees of a hole: type, diameter, depth and mode parameters.</summary>
    /// <remarks>Read ONLY from API7 — MEASURED, not a choice: in <c>Interop.Kompas6API5</c> the type
    /// <c>ksHoleDefinition</c> does NOT EXIST (among 67 declared definitions, <c>ksChamferDefinition</c>
    /// and <c>ksFilletDefinition</c> are there, the hole is not). A hole is a feature with <c>type = 52</c>
    /// (<c>o3d_hole</c>) with no API5 definition, which is why SM-07 took the API7 route (ADR-004 §3).
    /// The feature is addressed by INDEX in <c>IModelContainer.Holes3D</c>; on ambiguity null is returned
    /// and the confirmation level drops. An empty field means "not read", not "zero".</remarks>
    private HoleDto? ReadHole(DocumentEntry document, int index)
    {
        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null || Api7Hole.Count(container) is not int count || index < 0 || index >= count)
        {
            return null;
        }

        var read = Api7Hole.Read(container, index);
        if (read is null)
        {
            return null;
        }

        return new HoleDto(
            HoleType: read.HoleType,
            DiameterMm: read.DiameterMm,
            DepthType: read.DepthType,
            DepthMm: read.DepthMm,
            EndFaceType: read.EndFaceType,
            CounterboreDiameterMm: read.SpotfacingDiameterMm,
            CounterboreDepthMm: read.SpotfacingDepthMm,
            CountersinkDiameterMm: read.CountersinkDiameterMm,
            CountersinkAngleDeg: read.CountersinkAngleDeg,
            CountersinkDepthMm: read.CountersinkDepthMm,
            CenterMm: read.DiameterMm is double d
                ? Api7Hole.FindCylinderOrigin(document.PartNow(), d / 2d, HoleRadiusToleranceMm)
                : null,
            // The end face is published in a stable lowercase form as well as in the vendor spelling: the
            // mode of a blind hole is told by its bottom, and a client must not parse "ksEF…" for that.
            EndFace: read.EndFaceType switch
            {
                "ksEFFlat" => "flat",
                "ksEFSphere" => "sphere",
                "ksEFCone" => "cone",
                _ => null,
            },
            ConicAngleDeg: read.ConicAngleDeg,
            ConicDiameterMm: read.ConicDiameterMm);
    }

    /// <summary>Hole parameters for an EXISTING tree feature — as <see cref="ReadHole"/> but without a
    /// caller-supplied index: the caller named the feature, and the match must be unambiguous.</summary>
    /// <remarks>The match is by the NUMBER of holes in the API7 container: one hole, one link. With
    /// several, the "tree feature ↔ Holes3D entry" correspondence is unproven (the feature name does not
    /// survive the API5↔API7 transition — MEASURED by probe F) and null is returned; <c>family</c> stays
    /// recognised but the level drops to <c>call_returned</c>. Index 0 is not enough: <c>Holes3D[0]</c>
    /// is "the document's first hole", not the asked-about feature's. On a one-hole document they are the
    /// same, which is why acceptance row HD.25 first creates EXACTLY one hole.</remarks>
    private HoleDto? ReadHoleFeature(DocumentEntry document)
    {
        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null || Api7Hole.Count(container) != 1)
        {
            return null;
        }

        return ReadHole(document, 0);
    }

    /// <summary>Edit the parameters of an EXISTING native hole via <c>kompas_update_feature</c>.</summary>
    /// <remarks>ROUTE — MEASURED (probe <c>scratch/_hole_edit_probe.py</c>; report
    /// <c>docs/acceptance/api7/hole-modes.md</c>, M.6): the feature is taken by <c>IHoles3D.Hole3D[index]</c>,
    /// the members of ITS OWN mode are written, <c>IModelObject.Update()</c> applied, then rebuild. INVARIANT:
    /// the address is the same as for the read — the correspondence is proven by the hole being unique
    /// (<c>count != 1</c> refuses <c>CAPABILITY_UNAVAILABLE</c> before COM). LIMIT: the mode is NOT changed.
    /// History: docs/decisions/adapter-features.md#hole-edit-route
    /// </remarks>
    private UpdateFeatureResult UpdateHole(
        DocumentEntry document,
        ksEntity entity,
        UpdateFeatureCommand command,
        double? volumeBefore,
        int featuresBefore,
        FeatureState stateBefore)
    {
        // Fields of FOREIGN families — before COM, and this is not caution but a MEASURED defect class:
        // an accepted and unapplied number survives to acceptance looking like a completed edit. The
        // list is built from the common family-field table plus an explicit list of fields inapplicable
        // to features (see RejectForeignSolidFields), so a new contract field must get a role —
        // otherwise SolidFeatureClassificationTests drops it, not acceptance.
        RejectForeignSolidFields(
            command,
            HoleFamily,
            new[]
            {
                "diameter_mm", "depth_mm", "counterbore_diameter_mm", "counterbore_depth_mm",
                "countersink_diameter_mm", "countersink_angle_deg", "conic_angle_deg",
                "expected_volume_delta_mm3",
            },
            // depth_mm is this family's OWN field, although the role table gives it to extrusion: a
            // blind hole's depth is set by it. Whether it is foreign FOR THE MODE (for counterbore and
            // countersink the depth is derived or set by the recess) is decided by ValidateHoleEdit from
            // the read mode — that is where it is MEASURED. Without this line editing a blind hole was
            // refused before COM (rows F08.15/16/19/20.edit).
            ownFields: new[] { "depth_mm" });

        var bridge = BridgeFor(document);
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "причина не известна") +
                ". Параметры режима родного отверстия живут только в HoleParameters API7; признак " +
                "не изменён.",
                RetryPolicy.ReacquireContext);
        }

        // Address: the INDEX in IHoles3D — the same route as the read (ReadHoleFeature). The hole's
        // uniqueness is the proof of correspondence; with several holes the "zeroth" collection element
        // is a foreign hole, and writing to it would change the wrong feature.
        var count = Api7Hole.Count(container);
        if (count != 1)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Признак отверстия не сопоставлен с записью коллекции API7: отверстий в документе " +
                $"{count?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "не прочитано"}, " +
                "а адрес существующего признака — индекс в IHoles3D, и при нескольких отверстиях " +
                "соответствие «признак дерева ↔ запись Holes3D» ничем не доказано. Правка не " +
                "выполняется: запись в чужое отверстие изменила бы не тот объект.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["holes_count"] = count });
        }

        var readBefore = Api7Hole.Read(container, 0);
        var mode = HoleModeOfRead(readBefore);
        if (mode is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Режим существующего отверстия не опознан: IHole3D.HoleType прочитан как " +
                $"'{readBefore?.HoleType ?? "не читается"}', а правка выполняется только в СВОЁМ " +
                "режиме. Измерены четыре: ksHTBase, ksHTCounterbore, ksHTCountersinking, ksHTCounterdrill.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["hole_type"] = readBefore?.HoleType });
        }

        ValidateHoleEdit(command, mode.Value);

        var ordinal = ++_holeOrdinal;

        bool written;
        string? failure;
        double? reportedCountersinkDepth = null;
        // The documented reason route is cleared BEFORE the write, so the code read after a refusal is this
        // call's own and not a stale one from an earlier operation.
        ClearKompasResult(document);
        switch (mode.Value)
        {
            case HoleMode.BlindFlat:
            {
                var outcome = Api7Hole.TryWriteBlindFlat(container, 0, command.DiameterMm, command.DepthMm);
                written = outcome.Written;
                failure = outcome.Failure;
                break;
            }

            case HoleMode.BlindSphere:
            {
                var outcome = Api7Hole.TryWriteBlindFlat(
                    container, 0, command.DiameterMm, command.DepthMm, sphericalBottom: true);
                written = outcome.Written;
                failure = outcome.Failure;
                break;
            }

            case HoleMode.ThroughConic:
            {
                var outcome = Api7Hole.TryWriteConic(container, 0, command.DiameterMm, command.ConicAngleDeg);
                written = outcome.Written;
                failure = outcome.Failure;
                break;
            }

            case HoleMode.ThroughCounterbore:
            {
                var outcome = Api7Hole.TryWriteCounterbore(
                    container, 0, command.DiameterMm,
                    command.CounterboreDiameterMm, command.CounterboreDepthMm);
                written = outcome.Written;
                failure = outcome.Failure;
                break;
            }

            case HoleMode.ThroughCountersink:
            {
                var outcome = Api7Hole.TryWriteCountersink(
                    container, 0, command.DiameterMm,
                    command.CountersinkDiameterMm, command.CountersinkAngleDeg);
                written = outcome.Written;
                failure = outcome.Failure;
                reportedCountersinkDepth = outcome.ReportedDepthMm;
                break;
            }

            case HoleMode.ThroughCounterdrill:
            {
                var outcome = Api7Hole.TryWriteCounterdrill(
                    container, 0, command.DiameterMm,
                    command.CounterboreDiameterMm, command.CounterboreDepthMm, command.CountersinkAngleDeg);
                written = outcome.Written;
                failure = outcome.Failure;
                break;
            }

            default:
                // No catch-all write: a mode without its own branch must not be written as a neighbour.
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"Правка режима '{mode.Value}' не реализована: запись по чужому режиму изменила бы " +
                    "не тот признак.",
                    RetryPolicy.Never);
        }

        if (!written)
        {
            var details = new Dictionary<string, object?>
            {
                ["api7_failure"] = failure,
                ["hole_mode"] = mode.Value.ToString(),
            };
            details[FeatureCreateFailure.DetailKey] = HoleEditFailureSnapshot(
                command, mode.Value, readBefore?.HoleType, objectError: null, ordinal: ordinal,
                failure: ReadKompasFailure(document));
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Параметры отверстия не записаны: " + (failure ?? "причина не сообщена"),
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: details);
        }

        // The order "write → Update() → rebuild" is part of the contract, not style: without
        // RebuildModel the API7 write stays a representation (MEASURED by probe E and repeated on the
        // chamfer and fillet).
        RebuildApi7AndSettle(container, document);
        BumpRevision(document, "hole.update");

        var volumeAfter = ReadVolume(document);
        var featuresAfter = CountFeatures(document);
        var readBack = Api7Hole.Read(container, 0);
        var stateAfter = ReadFeatureState(entity);

        // The same rule as on creation: a feature that reports a kernel error has not been applied, and
        // "Update() returned true" does not override its own state. The ZERO-EFFECT rule is deliberately
        // NOT applied here: writing the values a hole already has is a legitimate no-op edit.
        // History: docs/decisions/adapter-features.md#hole-false-success
        if (stateAfter.ObjectError != 0)
        {
            var details = new Dictionary<string, object?>
            {
                ["code"] = HoleEffectPolicy.FeatureErrorDetailCode,
                ["object_error"] = stateAfter.ObjectError,
                ["feature_ref"] = command.FeatureRef,
                ["revision_after"] = document.Revision,
                ["hole_mode"] = mode.Value.ToString(),
            };
            // The write and the rebuild themselves succeeded: the routes belong to no refused call, and the
            // snapshot says so instead of attaching the session's last error to this refusal.
            details[FeatureCreateFailure.DetailKey] = HoleEditFailureSnapshot(
                command, mode.Value, readBack?.HoleType, objectError: stateAfter.ObjectError,
                ordinal: ordinal, failure: null,
                kompasUnread: "не читалось: признак перестроен, отказ — по object_error признака");
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Параметры отверстия записаны и признак перестроен, но признак сообщает об ошибке ядра "
                + "КОМПАС: object_error="
                + stateAfter.ObjectError.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ". КОМПАС не применил изменение к телу. Перечитайте признак вызовом "
                + "kompas_get_feature и повторите правку.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: details);
        }

        var checks = new List<NamedCheck>
        {
            new("feature_identity_preserved",
                string.Equals(stateBefore.Name, stateAfter.Name, StringComparison.Ordinal),
                Observed: stateAfter.Name, Expected: stateBefore.Name),
            // INVARIANT: an EDIT rewrites the addressed feature's own parameters and adds nothing to the tree.
            // A raised count means the write created a feature instead of changing one, which a client reading
            // only the edited parameters would not notice.
            new("feature_count_unchanged", featuresAfter == featuresBefore,
                Observed: Fmt(featuresAfter), Expected: Fmt(featuresBefore)),
            new("hole_mode_preserved",
                string.Equals(readBefore?.HoleType, readBack?.HoleType, StringComparison.Ordinal),
                Observed: readBack?.HoleType ?? "не читается",
                Expected: readBefore?.HoleType ?? "не читается"),
        };

        // Each REQUESTED number gets its own read-back check: "Update() returned true" is not
        // application, and a common "parameters matched" check would not tell an applied field from an
        // unapplied one.
        if (command.DiameterMm is double wantedDiameter)
        {
            checks.Add(new NamedCheck(
                "diameter_read_back",
                readBack?.DiameterMm is double got && Math.Abs(got - wantedDiameter) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.DiameterMm), Expected: Fmt(wantedDiameter)));
        }

        if (command.DepthMm is double wantedDepth)
        {
            checks.Add(new NamedCheck(
                "depth_read_back",
                readBack?.DepthMm is double got && Math.Abs(got - wantedDepth) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.DepthMm), Expected: Fmt(wantedDepth)));
        }

        if (command.CounterboreDiameterMm is double wantedBore)
        {
            checks.Add(new NamedCheck(
                "counterbore_diameter_read_back",
                readBack?.SpotfacingDiameterMm is double got && Math.Abs(got - wantedBore) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.SpotfacingDiameterMm), Expected: Fmt(wantedBore)));
        }

        if (command.CounterboreDepthMm is double wantedBoreDepth)
        {
            checks.Add(new NamedCheck(
                "counterbore_depth_read_back",
                readBack?.SpotfacingDepthMm is double got && Math.Abs(got - wantedBoreDepth) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.SpotfacingDepthMm), Expected: Fmt(wantedBoreDepth)));
        }

        if (command.CountersinkDiameterMm is double wantedMouth)
        {
            checks.Add(new NamedCheck(
                "countersink_diameter_read_back",
                readBack?.CountersinkDiameterMm is double got && Math.Abs(got - wantedMouth) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.CountersinkDiameterMm), Expected: Fmt(wantedMouth)));
        }

        if (command.CountersinkAngleDeg is double wantedAngle)
        {
            checks.Add(new NamedCheck(
                "countersink_angle_read_back",
                readBack?.CountersinkAngleDeg is double got && Math.Abs(got - wantedAngle) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.CountersinkAngleDeg), Expected: Fmt(wantedAngle)));
        }

        if (command.ConicAngleDeg is double wantedConeAngle)
        {
            checks.Add(new NamedCheck(
                "conic_angle_read_back",
                readBack?.ConicAngleDeg is double got && Math.Abs(got - wantedConeAngle) <= HoleEditToleranceMm,
                Observed: Fmt(readBack?.ConicAngleDeg), Expected: Fmt(wantedConeAngle)));
        }

        if (mode.Value == HoleMode.ThroughCountersink)
        {
            // The derived number is PUBLISHED but not asserted as written: with the "diameter + angle"
            // method writing to CountersinkDepth has no effect (M.3), and comparing it with the
            // requested number would demand a knowingly false match from acceptance.
            checks.Add(new NamedCheck(
                "countersink_depth_derived",
                reportedCountersinkDepth is not null,
                Observed: Fmt(reportedCountersinkDepth),
                Expected: "производна от угла и устья; записанное число не утверждается"));
        }

        // The delta sign is part of the quantity's definition: volume decreases when the edit removes
        // material and GROWS when the depth decreases. So "removed" = before − after is compared, not
        // the absolute value: a first draft of the probe compared numbers of opposite sign and gave a
        // false "did not match" on correct geometry (an instrument defect, not a fact about the
        // product).
        var removedDelta = volumeBefore is double beforeVolume && volumeAfter is double afterVolume
            ? beforeVolume - afterVolume
            : (double?)null;

        // Each declared expectation is the geometry check of this tool: a mismatch is a FAILED CHECK with
        // a warning, an unreadable value is a NAMED gap — neither is a refusal.
        // History: docs/decisions/adapter-core.md#declared-expectation-rule
        var declaredDelta = DeclaredExpectation.Evaluate(
            command.ExpectedVolumeDeltaMm3, removedDelta, () => ReReadDelta(volumeBefore, document));
        if (declaredDelta.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "volume_delta", declaredDelta);
        }

        var declaredVolume = DeclaredExpectation.Evaluate(
            command.ExpectedVolumeMm3, volumeAfter, () => ReadVolume(document));
        if (declaredVolume.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "volume_expected", declaredVolume);
        }

        // INVARIANT: a declared expectation that did not hold is NOT a refusal — the call succeeded, and
        // the mismatch is published as a failed check, a warning and a lowered level. MEASURED: the model
        // sometimes reads one operation behind, so refusing here rejected a correct model.
        var deltaMatched = declaredDelta.IsDeclared ? declaredDelta.IsConfirmed : (bool?)null;
        var volumeMatched = declaredVolume.IsDeclared ? declaredVolume.IsConfirmed : (bool?)null;

        var declared = command.ExpectedVolumeDeltaMm3 is not null || command.ExpectedVolumeMm3 is not null;
        var unverified = new List<string>();
        if (declaredDelta.IsUnverifiable)
        {
            unverified.Add(DeclaredExpectation.UnverifiableReason("уменьшение объёма", declaredDelta));
        }
        else if (declaredDelta.IsNotConfirmed)
        {
            unverified.Add(DeclaredExpectation.NotConfirmedReason("уменьшение объёма", declaredDelta));
        }

        if (declaredVolume.IsUnverifiable)
        {
            unverified.Add(DeclaredExpectation.UnverifiableReason("объём после правки", declaredVolume));
        }
        else if (declaredVolume.IsNotConfirmed)
        {
            unverified.Add(DeclaredExpectation.NotConfirmedReason("объём после правки", declaredVolume));
        }

        if (!declared)
        {
            unverified.Add(
                "expected_volume_delta_not_supplied — аналитическое ожидание дельты объёма не задавал " +
                "вызывающий, численного доказательства правки нет: подтверждено только чтение " +
                "параметров обратно");
        }

        if (mode.Value == HoleMode.ThroughCountersink)
        {
            unverified.Add(
                "countersink_depth_derived — при способе «диаметр + угол» глубина зенковки производна " +
                "от угла (измерено M.3: запись 2/4/6 не меняет ничего, объект возвращает " +
                "(rM − rP)/tan(угол/2)). Записанное число не проверяется");
        }

        unverified.Add(
            "hole_identity_by_single_hole — соответствие признака дерева и записи IHoles3D доказано " +
            "единственностью отверстия в документе; при нескольких отверстиях вызов отвергается, а " +
            "сопоставление по имени или по порядку в дереве не измерялось");

        unverified.Add(
            "dependent_features_not_enumerated — сохранность признаков, построенных ПОСЛЕ отверстия, " +
            "здесь не проверяется");

        var readBacksOk = checks.TrueForAll(c =>
            (!c.Name.EndsWith("_read_back", StringComparison.Ordinal) || c.Passed)
            && (c.Name != "hole_mode_preserved" || c.Passed)
            && (c.Name != "feature_identity_preserved" || c.Passed));
        var expectationsOk = (command.ExpectedVolumeDeltaMm3 is null || deltaMatched is true)
                             && (command.ExpectedVolumeMm3 is null || volumeMatched is true);
        var geometryConfirmed = declared && expectationsOk && readBacksOk && readBack is not null;

        return new UpdateFeatureResult(
            ToDto(References.Require(command.FeatureRef, document.Id, document.Revision), stateAfter.Name),
            HoleFamily,
            string.Equals(stateBefore.Name, stateAfter.Name, StringComparison.Ordinal),
            featuresAfter,
            volumeBefore,
            volumeAfter,
            readBack?.DepthMm,
            null,
            new VerificationDto(
                DeclaredExpectation.CapLevel(
                    DeclaredExpectation.CapLevel(
                        geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                        declaredDelta),
                    declaredVolume),
                checks,
                unverified),
            Warnings: DeclaredExpectation.Warnings(declaredDelta, declaredVolume));
    }

    /// <summary>The mode of an existing hole by the read <c>IHole3D.HoleType</c>.</summary>
    /// <remarks>An unknown value returns <c>null</c>, not a "similar" mode: an edit in a foreign mode
    /// would write numbers into an interface the object does not read and the volume would not change —
    /// i.e. the refusal would look like a completed edit.</remarks>
    private static HoleMode? HoleModeOfRead(HoleReadDto? read) => read?.HoleType switch
    {
        // The bottom is the mode of a blind hole: ksHTBase is shared by the flat and the spherical one, and
        // editing the sphere as a flat would silently flatten it.
        "ksHTBase" => read.EndFaceType == SphereEndFace ? HoleMode.BlindSphere : HoleMode.BlindFlat,
        "ksHTConic" => HoleMode.ThroughConic,
        "ksHTCounterbore" => HoleMode.ThroughCounterbore,
        "ksHTCountersinking" => HoleMode.ThroughCountersink,
        "ksHTCounterdrill" => HoleMode.ThroughCounterdrill,
        _ => null,
    };

    /// <summary>"Fields ↔ mode" on EDIT: each mode has its own set, and a foreign field is refused by
    /// name before COM.</summary>
    /// <remarks>The same rule as on creation (<see cref="ValidateHoleMode"/>) and for the same reason:
    /// mode numbers of different modes live in DIFFERENT parameter interfaces, so "accepted what we
    /// could, ignored the rest" is silently wrong geometry. Positivity is checked on a MEASURED basis:
    /// KOMPAS accepts a zero diameter and builds a feature with no material at unchanged volume (the
    /// same defect as a zero chamfer leg, F.12).</remarks>
    private static void ValidateHoleEdit(UpdateFeatureCommand command, HoleMode mode)
    {
        switch (mode)
        {
            case HoleMode.BlindFlat:
            case HoleMode.BlindSphere:
            {
                var modeName = mode == HoleMode.BlindSphere ? "blind_sphere" : "blind_flat";
                RejectForeignHoleEditField(modeName, "counterbore_diameter_mm",
                    command.CounterboreDiameterMm);
                RejectForeignHoleEditField(modeName, "counterbore_depth_mm",
                    command.CounterboreDepthMm);
                RejectForeignHoleEditField(modeName, "countersink_diameter_mm",
                    command.CountersinkDiameterMm);
                RejectForeignHoleEditField(modeName, "countersink_angle_deg",
                    command.CountersinkAngleDeg);
                RejectForeignHoleEditField(modeName, "conic_angle_deg", command.ConicAngleDeg);
                PositiveHoleEditValue("diameter_mm", command.DiameterMm, modeName);
                PositiveHoleEditValue("depth_mm", command.DepthMm, modeName);
                break;
            }

            case HoleMode.ThroughConic:
                RejectForeignHoleEditField("through_conic", "depth_mm", command.DepthMm);
                RejectForeignHoleEditField("through_conic", "counterbore_diameter_mm",
                    command.CounterboreDiameterMm);
                RejectForeignHoleEditField("through_conic", "counterbore_depth_mm",
                    command.CounterboreDepthMm);
                RejectForeignHoleEditField("through_conic", "countersink_diameter_mm",
                    command.CountersinkDiameterMm);
                RejectForeignHoleEditField("through_conic", "countersink_angle_deg",
                    command.CountersinkAngleDeg);
                PositiveHoleEditValue("diameter_mm", command.DiameterMm, "through_conic");
                PositiveHoleEditValue("conic_angle_deg", command.ConicAngleDeg, "through_conic");
                break;

            case HoleMode.ThroughCounterbore:
                RejectForeignHoleEditField("through_counterbore", "depth_mm", command.DepthMm);
                RejectForeignHoleEditField("through_counterbore", "countersink_diameter_mm",
                    command.CountersinkDiameterMm);
                RejectForeignHoleEditField("through_counterbore", "countersink_angle_deg",
                    command.CountersinkAngleDeg);
                RejectForeignHoleEditField("through_counterbore", "conic_angle_deg",
                    command.ConicAngleDeg);
                PositiveHoleEditValue("diameter_mm", command.DiameterMm, "through_counterbore");
                PositiveHoleEditValue("counterbore_diameter_mm", command.CounterboreDiameterMm,
                    "through_counterbore");
                PositiveHoleEditValue("counterbore_depth_mm", command.CounterboreDepthMm,
                    "through_counterbore");
                break;

            case HoleMode.ThroughCountersink:
                RejectForeignHoleEditField("through_countersink", "depth_mm", command.DepthMm);
                RejectForeignHoleEditField("through_countersink", "counterbore_diameter_mm",
                    command.CounterboreDiameterMm);
                RejectForeignHoleEditField("through_countersink", "counterbore_depth_mm",
                    command.CounterboreDepthMm);
                RejectForeignHoleEditField("through_countersink", "conic_angle_deg",
                    command.ConicAngleDeg);
                PositiveHoleEditValue("diameter_mm", command.DiameterMm, "through_countersink");
                PositiveHoleEditValue("countersink_diameter_mm", command.CountersinkDiameterMm,
                    "through_countersink");
                PositiveHoleEditValue("countersink_angle_deg", command.CountersinkAngleDeg,
                    "through_countersink");
                break;

            case HoleMode.ThroughCounterdrill:
                RejectForeignHoleEditField("through_counterdrill", "depth_mm", command.DepthMm);
                RejectForeignHoleEditField("through_counterdrill", "countersink_diameter_mm",
                    command.CountersinkDiameterMm);
                RejectForeignHoleEditField("through_counterdrill", "conic_angle_deg",
                    command.ConicAngleDeg);
                PositiveHoleEditValue("diameter_mm", command.DiameterMm, "through_counterdrill");
                PositiveHoleEditValue("counterbore_diameter_mm", command.CounterboreDiameterMm,
                    "through_counterdrill");
                PositiveHoleEditValue("counterbore_depth_mm", command.CounterboreDepthMm,
                    "through_counterdrill");
                PositiveHoleEditValue("countersink_angle_deg", command.CountersinkAngleDeg,
                    "through_counterdrill");
                break;

            default:
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Режим '{mode}' не реализован: измерены blind_flat, blind_sphere, " +
                    "through_counterbore, through_countersink, through_conic и through_counterdrill.",
                    RetryPolicy.Never);
        }
    }

    internal static void RejectForeignHoleEditField(
        string mode,
        string field,
        double? value)
    {
        if (value is not null)
        {
            var allowed = HoleOwnFieldsList(mode);
            var details = new Dictionary<string, object?>
            {
                ["family"] = HoleFamily,
                ["hole_mode"] = mode,
                ["foreign_fields"] = new[] { field },
                ["allowed_fields"] = allowed,
            };
            ArgumentSuggestion.AddHints(details, new[] { field }, allowed);
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Признак — отверстие режима {mode}: поле {field} принадлежит ДРУГОМУ режиму, и " +
                "принять его значило бы выдать за применённый параметр, которого этот режим не " +
                "читает. Свои поля: " + HoleOwnFields(mode) + ". Смена режима существующего " +
                "отверстия правкой не выполняется: этот маршрут не измерялся.",
                RetryPolicy.Never,
                details: details);
        }
    }

    private static string[] HoleOwnFieldsList(string mode) => mode switch
    {
        "blind_flat" or "blind_sphere" => new[] { "diameter_mm", "depth_mm" },
        "through_counterbore" => new[] { "diameter_mm", "counterbore_diameter_mm", "counterbore_depth_mm" },
        "through_countersink" => new[] { "diameter_mm", "countersink_diameter_mm", "countersink_angle_deg" },
        "through_conic" => new[] { "diameter_mm", "conic_angle_deg" },
        "through_counterdrill" => new[]
        {
            "diameter_mm", "counterbore_diameter_mm", "counterbore_depth_mm", "countersink_angle_deg",
        },
        _ => Array.Empty<string>(),
    };

    private static string HoleOwnFields(string mode) =>
        HoleOwnFieldsList(mode) is { Length: > 0 } fields ? string.Join(", ", fields) : "нет";

    private static void PositiveHoleEditValue(string field, double? value, string mode)
    {
        if (value is double number && (number <= 0d || double.IsNaN(number) || double.IsInfinity(number)))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Признак — отверстие режима {mode}: поле {field} обязано быть положительным конечным " +
                "числом. Нулевой диаметр КОМПАС принимает и строит признак без материала при " +
                "неизменном объёме (измерено на создании, тот же класс, что нулевой катет фаски F.12), " +
                "то есть «принято» здесь не означает «применено».",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = field, ["value"] = value });
        }
    }

    /// <summary>The snapshot a refused hole CREATION carries: the call as sent, the error routes when they
    /// were read, the session age and the ordinal of this operation.</summary>
    /// <remarks>INVARIANT: creation and editing are assembled by one builder pair for the same reason, so
    /// the key set of the two answers cannot drift; <paramref name="kompasUnread"/> names why the routes
    /// were not read on a refusal that is not a refused COM call.
    /// History: docs/decisions/adapter-features.md#hole-failure-snapshot</remarks>
    private Dictionary<string, object?> HoleCreateFailureSnapshot(
        HoleCommand command,
        string? holeTypeRead,
        int? objectError,
        int ordinal,
        KompasFailure? failure,
        string? kompasUnread = null) =>
        FeatureCreateFailure.HoleSnapshot(new FeatureCreateFailure.HoleObservation(
            Operation: "create",
            Mode: KompJson.EnumName(command.Mode),
            DiameterMm: command.DiameterMm,
            DepthMm: command.DepthMm,
            CounterboreDiameterMm: command.CounterboreDiameterMm,
            CounterboreDepthMm: command.CounterboreDepthMm,
            CountersinkDiameterMm: command.CountersinkDiameterMm,
            CountersinkAngleDeg: command.CountersinkAngleDeg,
            ConicAngleDeg: command.ConicAngleDeg,
            OffsetXMm: command.OffsetXMm,
            OffsetYMm: command.OffsetYMm,
            BaseFaceRef: command.FaceRef,
            HoleTypeRead: holeTypeRead,
            ObjectError: objectError,
            Kompas: ReadsOf(failure),
            KompasUnread: kompasUnread,
            SessionSeconds: _sessionClock.Elapsed.TotalSeconds,
            OperationOrdinal: ordinal));

    /// <summary>The snapshot a refused hole PARAMETER EDIT carries. The offsets and the support face do not
    /// exist on an edit, so they travel as "not specified" rather than as unread values.</summary>
    /// <remarks>History: docs/decisions/adapter-features.md#hole-failure-snapshot</remarks>
    private Dictionary<string, object?> HoleEditFailureSnapshot(
        UpdateFeatureCommand command,
        HoleMode mode,
        string? holeTypeRead,
        int? objectError,
        int ordinal,
        KompasFailure? failure,
        string? kompasUnread = null) =>
        FeatureCreateFailure.HoleSnapshot(new FeatureCreateFailure.HoleObservation(
            Operation: "update",
            Mode: KompJson.EnumName(mode),
            DiameterMm: command.DiameterMm,
            DepthMm: command.DepthMm,
            CounterboreDiameterMm: command.CounterboreDiameterMm,
            CounterboreDepthMm: command.CounterboreDepthMm,
            CountersinkDiameterMm: command.CountersinkDiameterMm,
            CountersinkAngleDeg: command.CountersinkAngleDeg,
            ConicAngleDeg: command.ConicAngleDeg,
            OffsetXMm: null,
            OffsetYMm: null,
            BaseFaceRef: null,
            HoleTypeRead: holeTypeRead,
            ObjectError: objectError,
            Kompas: ReadsOf(failure),
            KompasUnread: kompasUnread,
            SessionSeconds: _sessionClock.Elapsed.TotalSeconds,
            OperationOrdinal: ordinal));

    /// <summary>The adapter's failure reading as the snapshot's shape; <c>null</c> means "not read".</summary>
    private static FeatureCreateFailure.KompasReads? ReadsOf(KompasFailure? failure) =>
        failure is { } read
            ? new FeatureCreateFailure.KompasReads(
                read.ResultCode,
                read.ResultText,
                read.ResultUnavailable,
                read.ErrorCode,
                read.ErrorDescription,
                read.ErrorIs3D,
                read.ErrorUnavailable)
            : null;
}

/// <summary>Result of a native hole. Diameter and depth are returned read back from the model, not
/// passed in: "we called Update()" is not a geometric fact. <c>feature_ref</c> is empty when the
/// feature is created but not visible in the API5 tree: a reference an edit would fail through anyway
/// is more honest than a warning. <c>countersink_depth_mm</c> is what the object returned, not what was
/// written: with the "diameter + angle" method this property is derived (M.3).</summary>
public sealed record HoleResult(
    ReferenceDto? FeatureRef,
    string Mode,
    double? DiameterReadBackMm,
    double? DepthReadBackMm,
    double? CountersinkDepthReadBackMm,
    double[]? CenterMm,
    int BodyCount,
    double? VolumeMm3,
    VerificationDto Verification,
    string PlacementRoute,
    IReadOnlyList<string>? Warnings = null);
