using System.Runtime.InteropServices;
using Kompas6API5;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.References;

namespace KompasMcp.Api5Adapter;

/// <summary>Kinematic operation — "Element along a path" (docs/05 SM-04, queue B5).</summary>
/// <remarks>
/// DOC: route is documented API5 — <c>ksbaseevolutiondefinition.html</c>: the interface is obtained via
/// <c>ksEntity::GetDefinition</c>, with the members used here: <c>sketchShiftType</c>, <c>SetSketch</c>,
/// <c>PathPartArray</c>, <c>GetPathLength(bitVector)</c>. Object type <c>o3d_baseEvolution = 45</c>
/// (<c>obj3dtype.html</c>); <c>ievolutions_add.html</c> lists only <c>o3d_bossEvolution</c> (46) and
/// <c>o3d_cutEvolution</c> (47) for <c>IEvolutions::Add</c>, so creation goes <c>ksPart.NewEntity(45)</c>
/// + <c>ksBaseEvolutionDefinition</c>, not the API7 factory.
/// DOC: <c>ksbaseevolutiondefinition_sketchshifttype.html</c> — 0 «образующая переносится параллельно
/// самой себе», 1 «сохраняет исходный угол с направляющей», 2 «плоскость образующей выставляется и
/// сохраняется ортогональной направляющей». MEASURED: the shift mode discriminates on a curved path.
/// MEASURED: <c>PathPartArray()</c> returns <c>System.__ComObject</c> that casts to
/// <c>ksEntityCollection</c> and <c>Add(sketch)</c> returns <c>True</c>; reflection over
/// <c>__ComObject</c> yields no members.
/// INVARIANT: <c>Create()/Update()=true</c> is "accepted", not "applied" — volume is read back and
/// compared with the caller's analytic expectation; with no expectation the level stays
/// <c>call_returned</c>.
/// LIMIT: thin wall (<c>SetThinParam</c>) is not set; cutting by a body (<c>SM-04.cut</c>, OQ-A2) is out
/// of scope.
/// History: docs/decisions/adapter-features.md#sweep-route
/// </remarks>
public partial class Api5Session
{
    /// <summary>Base body of the kinematic operation — <c>o3d_baseEvolution</c>.</summary>
    private const short BaseEvolution = 45;

    /// <summary>Length unit for <c>GetPathLength</c>: <c>ST_MIX_LENGTH_MM</c>.</summary>
    private const uint PathLengthMillimetres = 1u;

    /// <summary>Kinematic operation: a profile along a path (SM-04).</summary>
    public SweepResult Sweep(SweepCommand command)
    {
        ValidateSweepCommand(command);

        var target = RequireSketch(command.SketchRef);
        var document = target.Document;
        var part = document.PartNow();

        // INVARIANT: the path must lie in the SAME part — different documents would give either a
        // kernel refusal or, worse, silently substituted foreign geometry.
        var path = RequireSketch(command.PathRef);
        if (!string.Equals(path.Document.Id, document.Id, StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Профиль и траектория принадлежат разным документам: кинематическая операция строится " +
                "в одной детали, и переносить траекторию из чужой нельзя.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["sketch_document_id"] = document.Id,
                    ["path_document_id"] = path.Document.Id,
                });
        }

        var volumeBefore = ReadVolume(document);
        var bodiesBefore = CountBodies(document);
        // The bodies as they stand BEFORE the operation: the position check below has to know which body
        // the operation added, and a count cannot say that.
        var snapshotsBefore = ReadBodySnapshots(part);

        if (part.NewEntity(BaseEvolution) is not ksEntity entity
            || entity.GetDefinition() is not ksBaseEvolutionDefinition definition)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Определение кинематической операции не получено: NewEntity(45) вернул объект, у " +
                "которого нет ksBaseEvolutionDefinition. Операция не создавалась.",
                RetryPolicy.ReacquireContext);
        }

        // MEASURED: Create() via MCP answered false while the same route builds a body outside MCP,
        // so input-call answers are COLLECTED, not discarded — without them the refusal is
        // indistinguishable from "the kernel disliked the geometry".
        var sketchAccepted = SafeBool(() => definition.SetSketch(target.Sketch));
        definition.sketchShiftType = ShiftValue(command.ShiftMode);
        var sketchReadBack = SafeBool(() => definition.GetSketch() is not null);

        var pathParts = AttachPath(definition, path.Sketch);
        if (pathParts == 0)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Траектория не присоединена: PathPartArray() не привёлcя к ksEntityCollection. " +
                "Операция не создавалась.",
                RetryPolicy.ReacquireContext);
        }

        var pathPartsReadBack = PathPartCount(() => definition.PathPartArray());

        // NewEntity(o3d_baseEvolution=45) is a different object from the tree element (46); the new
        // tree element is found by identity, never by name or ordinal.
        var beforeTree = TreeFeatureIdentities(document, KompasObjectTypes.BossEvolution);
        ClearKompasResult(document);
        var created = SafeBool(entity.Create);

        if (created != true)
        {
            var refusalDetails = new Dictionary<string, object?>
            {
                ["named_code"] = "GEOMETRY_FAILED",
                ["set_sketch_accepted"] = sketchAccepted,
                ["sketch_read_back_present"] = sketchReadBack,
                ["path_parts_attached"] = pathParts,
                ["path_parts_read_back"] = pathPartsReadBack,
                ["profile_sketch_name"] = target.Sketch.name,
                ["path_sketch_name"] = path.Sketch.name,
                ["entity_type_after_new"] = entity.type,
                ["definition_runtime"] = definition.GetType().Name,
                ["definition_answers_boss"] = definition is ksBossEvolutionDefinition,
            };
            AddKompasFailure(refusalDetails, ReadKompasFailure(document));
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Create() кинематической операции вернул " + (created is null ? "ошибку вызова" : "false") +
                ": тело не построено. Траектория с разрывом или профиль, не пересекающий её, дают " +
                "именно этот исход, и он отказ, а не частичный результат.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: refusalDetails);
        }

        SafeBool(entity.Update);
        part.RebuildModel();
        SettleAfterMutation(document);

        // Path length is read AFTER the build: the pre-build read was an instrument defect, not a
        // product fact.
        var pathLength = SafeDouble(() => definition.GetPathLength(PathLengthMillimetres));

        // INVARIANT: the reference carries the revision AFTER creation - minted before the bump, the
        // published revision is one behind the result.
        // History: docs/decisions/adapter-features.md#feature-reference-points-at-the-tree
        BumpRevision(document, "sweep.create");
        var treeEntity = FindNewTreeFeature(document, KompasObjectTypes.BossEvolution, beforeTree)
                         ?? entity;
        var reference = ReferenceForObject("feature", document, treeEntity);

        // The feature's OWN state decides, not Create()=true: a sweep can stay in the tree carrying a
        // kernel error. The reference is registered above, so the refusal names the feature to remove.
        // History: docs/decisions/adapter-features.md#feature-error-refusal
        RequireNoFeatureError(document, treeEntity, reference.Id, "Кинематическая операция");

        var volumeAfter = ReadVolume(document);
        var bodiesAfter = CountBodies(document);

        // INVARIANT: a body that does not reach the PROFILE'S OWN PLANE was not swept from this profile,
        // whatever Create() answered. MEASURED: with the profile 36 mm off the trajectory the kernel built
        // a tube of the right volume and length 5.05 mm away from the profile's plane, and the answer said
        // "succeeded". The plane's position is readable, the trajectory's is not (see ProfileReachCheck).
        // History: docs/decisions/adapter-features.md#sweep-position-check
        var reach = ProfileReachCheck(part, snapshotsBefore, target,
            _sketchProfileBox.TryGetValue(command.SketchRef, out var profileBox) ? profileBox : null);

        // The body set is CLASSIFIED, not compared with a count: this route glues to an existing body, so
        // one body before and after is the normal result and a FUSION lowers the count while material is
        // added. MEASURED (MCP-03): the old count test read such a fusion as a failure.
        // History: docs/decisions/adapter-features.md#body-set-outcome
        var sweepBodySet = BodySetRule.Classify(bodiesBefore, bodiesAfter, volumeBefore, volumeAfter);

        var checks = new List<NamedCheck>
        {
            new("operation_created", created == true, "Create() вернул true", Expected: "Create() вернул true"),
            new("path_attached", pathParts > 0, "элементов траектории: " + pathParts, Expected: "траектория присоединена (есть элементы)"),
            new("body_set_outcome", BodySetRule.Confirmed(sweepBodySet),
                Observed: "тел " + bodiesBefore + " → " + bodiesAfter + ", объём " + Num(volumeBefore)
                          + " → " + Num(volumeAfter) + " мм³ — " + BodySetRule.Describe(sweepBodySet),
                Expected: BodySetRule.Expected),
            new("path_length_read", pathLength is not null, "длина траектории: " + Num(pathLength) + " мм", Expected: "длина траектории прочитана"),
        };
        if (reach is { Measured: true, Check: { } reachCheck })
        {
            checks.Add(reachCheck);
        }

        var unverified = new List<string>();
        if (reach.UnmeasuredReason is { } unmeasured)
        {
            unverified.Add(unmeasured);
        }

        // INVARIANT: "material added" is separated from a numeric match — a base-type kinematic
        // operation must INCREASE volume, checked with no analytic expectation. States differ by WHAT
        // WAS MEASURED: 0 bodies means no material existed before; bodies > 0 with an unread volume
        // means the value is NOT READ, and the check is named unread, not false.
        // History: docs/decisions/adapter-features.md#sweep-first-body
        if (volumeAfter is not double volumeAfterValue)
        {
            unverified.Add("material_added_not_measured — объём после операции не прочитан, поэтому " +
                           "«объём вырос» не проверено, а не опровергнуто");
        }
        else if (volumeBefore is double volumeBeforeValue)
        {
            checks.Add(new NamedCheck("material_added", volumeAfterValue > volumeBeforeValue,
                Observed: Num(volumeBefore) + " → " + Num(volumeAfter) + " мм³",
                Expected: "объём вырос"));
        }
        else if (bodiesBefore == 0)
        {
            checks.Add(new NamedCheck("material_added", volumeAfterValue > 0,
                Observed: "тел до операции не было (объёма до не существует) → " +
                          Num(volumeAfter) + " мм³",
                Expected: "объём вырос (материала не было — стало больше нуля)"));
        }
        else
        {
            unverified.Add("material_added_not_measured — объём до операции не прочитан при непустой " +
                           "модели (тел " + bodiesBefore + "), поэтому «объём вырос» не проверено, " +
                           "а не опровергнуто");
        }
        // The declared expectation is the geometry check of this tool: a mismatch is a REFUSAL, an
        // unreadable volume is a NAMED gap (docs/decisions/adapter-core.md#declared-expectation-rule).
        var geometryConfirmed = false;
        var declared = DeclaredExpectation.Evaluate(
            command.ExpectedVolumeMm3, volumeAfter, () => ReadVolume(document));
        if (declared.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "expected_volume", declared);

            if (declared.IsUnverifiable)
            {
                unverified.Add(DeclaredExpectation.UnverifiableReason("объём после операции", declared));
            }
            else if (declared.IsNotConfirmed)
            {
                unverified.Add(DeclaredExpectation.NotConfirmedReason("объём после операции", declared));
            }

            geometryConfirmed = declared.IsConfirmed;
        }
        else
        {
            unverified.Add("expected_volume_not_supplied — без аналитического ожидания объёма " +
                           "геометрия кинематической операции не подтверждена числом");
        }

        unverified.Add("dependent_features_not_enumerated — сохранность зависимых признаков здесь не " +
                       "проверяется; для этого существует отдельная приёмочная строка");
        if (command.ShiftMode == SweepShiftMode.Orthogonal)
        {
            unverified.Add("orthogonal_mode_not_distinguishable_on_straight_path — на ПРЯМОЙ " +
                           "траектории параллельный и ортогональный режимы дают одно тело (измерено " +
                           "20.09.2026: на дуге R50/90° они различаются на 8966.047734774369 мм³). " +
                           "Проверять этот режим следует на дуге.");
        }

        return new SweepResult(
            ToDto(reference, entity.name),
            command.ShiftMode.ToString(),
            1,
            pathParts,
            pathLength,
            bodiesAfter,
            volumeAfter,
            part.GetMainBody() is ksBody mainBody ? ReadBodyBox(mainBody) : null,
            new VerificationDto(
                geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            new List<string>(),
            Warnings: DeclaredExpectation.Warnings(declared));
    }

    /// <summary>Where the profile's support plane sits along its normal: the model axis the plane is
    /// normal to and the plane's distance from the origin on that axis.</summary>
    /// <remarks>DOC: <c>kssketchdefinition_getplane.html</c> — <c>GetPlane()</c> is the sketch's support,
    /// <c>ksplaneoffsetdefinition_props.html</c> — an offset plane carries base, offset and direction.
    /// MEASURED: <c>offset_mm=-42</c> on YOZ puts the plane at world <c>x=+42</c>, so the offset's SIGN is
    /// not what the request says and the check below accepts either side without claiming which one.
    /// LIMIT: a face or a constructed plane has no readable position, and the check is withheld.
    /// History: docs/decisions/adapter-features.md#sweep-position-check</remarks>
    private static (int Axis, double Distance)? ProfilePlanePosition(ksSketchDefinition definition)
    {
        object? support;
        try
        {
            support = definition.GetPlane();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        if (support is not ksEntity plane || PlaneNormalAxis(plane) is not int axis)
        {
            return null;
        }

        try
        {
            if (plane.type == KompasObjectTypes.PlaneOffset
                && plane.GetDefinition() is ksPlaneOffsetDefinition offset)
            {
                var distance = Math.Abs(offset.offset);
                return double.IsFinite(distance) ? (axis, distance) : null;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }

        // A standard base plane stands at the origin of its axis.
        return (axis, 0d);
    }

    /// <summary>Whether the material of the new body reaches the plane the profile lies in.</summary>
    /// <remarks>INVARIANT: a kinematic operation starts its material IN the profile's plane. MEASURED: with
    /// the profile 36 mm off the trajectory the kernel built a correctly-shaped body 5.05 mm away from that
    /// plane and answered "succeeded", with volume and path length both matching. The trajectory's own world
    /// place is NOT readable, so the plane is compared, with the profile's own extent as tolerance.
    /// History: docs/decisions/adapter-features.md#sweep-position-check</remarks>
    private SweepReach ProfileReachCheck(
        ksPart part, List<BodySnapshot> before, SketchTarget target, ProfileBox? profile)
    {
        if (ProfilePlanePosition(target.Definition) is not { } plane)
        {
            return SweepReach.Unmeasured(
                "body_starts_in_profile_plane_not_checked — опора профиля не базовая плоскость и не "
                + "смещённая плоскость на ней: её положение в мировых координатах не читается, поэтому "
                + "«тело началось в плоскости профиля» не проверено, а не подтверждено");
        }

        var (axis, distance) = plane;

        if (profile is not { } box)
        {
            return SweepReach.Unmeasured(
                "body_starts_in_profile_plane_not_checked — габарит профиля в эскизе этим сеансом не "
                + "записан, поэтому допуск на выход сечения из своей плоскости неизвестен и положение "
                + "тела не проверено");
        }

        var known = before.Where(row => row.Min is not null && row.Max is not null)
            .Select(row => BoxKey(row.Min!, row.Max!))
            .ToHashSet(StringComparer.Ordinal);
        var fresh = ReadBodySnapshots(part)
            .Where(row => row.Min is not null && row.Max is not null && !known.Contains(BoxKey(row.Min, row.Max)))
            .ToList();
        if (fresh.Count == 0)
        {
            return SweepReach.Unmeasured(
                "body_starts_in_profile_plane_not_checked — нового тела нет (материал слился с "
                + "существующим), поэтому положение добавленного материала отдельно не читается");
        }

        var tolerance = Math.Max(
            Math.Sqrt(Math.Pow(box.MaxU - box.MinU, 2) + Math.Pow(box.MaxV - box.MinV, 2)),
            1e-3) + 1e-3;
        var worst = 0d;
        foreach (var row in fresh)
        {
            var low = row.Min![axis];
            var high = row.Max![axis];
            var reach = Math.Min(DistanceToPlane(low, high, distance), DistanceToPlane(low, high, -distance));
            worst = Math.Max(worst, reach);
        }

        var axisName = axis switch { 0 => "x", 1 => "y", _ => "z" };
        var observed = "плоскость профиля " + axisName + " = ±" + Num(distance) + " мм; новое тело по "
            + axisName + ": " + BoxRangeText(fresh, axis) + " мм; ближайшая граница "
            + Num(worst) + " мм от плоскости при допуске " + Num(tolerance) + " мм";
        // INVARIANT: the check carries the COMPARISON, not "it passed because we only build it when it
        // does": a check that cannot fail proves nothing (CheckedTruthGuardTests).
        var check = new NamedCheck("body_starts_in_profile_plane", worst <= tolerance,
            Observed: observed, Expected: "тело начинается в плоскости профиля, допуск — габарит профиля");
        if (check.Passed)
        {
            return SweepReach.Ok(check);
        }

        var details = new Dictionary<string, object?>
        {
            ["code"] = "body_not_in_profile_plane",
            ["plane_axis"] = axisName,
            ["plane_distance_from_origin_mm"] = distance,
            ["new_body_axis_range_mm"] = BoxRange(fresh, axis),
            ["distance_to_plane_mm"] = worst,
            ["tolerance_mm"] = tolerance,
            ["profile_box"] = new Dictionary<string, object?>
            {
                ["min_u_mm"] = box.MinU,
                ["min_v_mm"] = box.MinV,
                ["max_u_mm"] = box.MaxU,
                ["max_v_mm"] = box.MaxV,
            },
            ["revision_after"] = target.Document.Revision,
        };
        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            "Кинематическая операция: ядро построило тело НЕ в плоскости профиля, то есть повело сечение "
            + "не по траектории. " + observed + ". Объём и длина траектории при этом сходятся, поэтому "
            + "признак в дереве остался: удалите его вызовом kompas_delete_feature и повторите с "
            + "профилем, который пересекает траекторию (сечение должно стоять в начале пути).",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: details);
    }

    /// <summary>How far a box stands from a plane: zero when the plane cuts the box.</summary>
    private static double DistanceToPlane(double low, double high, double plane) =>
        low <= plane && plane <= high ? 0d : Math.Min(Math.Abs(low - plane), Math.Abs(high - plane));

    /// <summary>Identity of a body by its box, for "which body appeared" — a count cannot answer that.</summary>
    private static string BoxKey(double[] min, double[] max) =>
        string.Join(";", min.Concat(max).Select(value =>
            value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)));

    private static string BoxRangeText(IReadOnlyList<BodySnapshot> rows, int axis) =>
        Num(rows.Min(row => row.Min![axis])) + "…" + Num(rows.Max(row => row.Max![axis]));

    private static double[] BoxRange(IReadOnlyList<BodySnapshot> rows, int axis) =>
        new[] { rows.Min(row => row.Min![axis]), rows.Max(row => row.Max![axis]) };

    /// <summary>The position check's outcome: measured (with its check) or withheld with the reason.</summary>
    private readonly record struct SweepReach(bool Measured, NamedCheck? Check, string? UnmeasuredReason)
    {
        public static SweepReach Ok(NamedCheck check) => new(true, check, null);

        public static SweepReach Unmeasured(string reason) => new(false, null, reason);
    }

    /// <summary>Invoke a boolean COM member without failing the read. <c>null</c> means "the call did
    /// not happen" and differs from <c>false</c> ("the call happened and returned false"): mixing them
    /// passes a call failure off as a product refusal.</summary>
    private static bool? SafeBool(Func<bool> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Attach the path sketch to the definition. Returns the attached count: zero means the
    /// route did not build, and that is a refusal, not "an empty path".</summary>
    private static int AttachPath(ksBaseEvolutionDefinition definition, ksEntity pathSketch)
    {
        object? holder;
        try
        {
            holder = definition.PathPartArray();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return 0;
        }

        if (holder is not ksEntityCollection collection)
        {
            return 0;
        }

        return SafeBool(() => collection.Add(pathSketch)) == true ? 1 : 0;
    }

    /// <summary>Numeric value of the section-motion type — <c>ksEvolutionShiftSketchTypeEnum</c>, read
    /// from the official v24 help page <c>ksevolutionshiftsketchtypeenum.html</c>.</summary>
    private static short ShiftValue(SweepShiftMode mode) => mode switch
    {
        SweepShiftMode.Parallel => 0,   // ksEvShiftParallel
        SweepShiftMode.KeepAngle => 1,  // ksEvShiftKeepAngle
        SweepShiftMode.Orthogonal => 2, // ksEvShiftOrtogonal
        _ => throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            "Неизвестный тип движения сечения: " + mode,
            RetryPolicy.Never),
    };

    /// <summary>"Field ↔ capability" rules that reject the call BEFORE COM. The cost of a mistake is
    /// asymmetric: a spurious refusal is seen at once, while an accepted-and-ignored number survives
    /// to acceptance looking like a completed operation.</summary>
    private static void ValidateSweepCommand(SweepCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.SketchRef))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Профиль не задан: кинематическая операция строится по замкнутому профилю.",
                RetryPolicy.Never);
        }

        if (string.IsNullOrWhiteSpace(command.PathRef))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Траектория не задана: без неё кинематическая операция не строится.",
                RetryPolicy.Never);
        }

        if (string.Equals(command.SketchRef, command.PathRef, StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Профиль и траектория — один и тот же объект: тело развёртки не может быть своим же " +
                "направляющим, и такой вызов ядро отвергнет, но лучше отвергнуть его до COM.",
                RetryPolicy.Never);
        }
    }
}
