using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Schema;

namespace KompasMcp.Api5Adapter;

/// <summary>Edit the parameters of an EXISTING pattern feature (queue B4, action <c>edit</c>).</summary>
/// <remarks>
/// INVARIANT: identified NOT by number but by the read's instrument
/// (<see cref="Api5Session.PatternRead"/>): matching an <c>IModelContainer.FeaturePatterns</c> element
/// by tree-wrapper name and update stamp. <c>Update()=true</c> is "accepted", not "applied" — READ BACK
/// (<c>Api7Pattern.ReadPattern</c>) with a <c>read_back_&lt;member&gt;</c> check; support change refused.
/// History: docs/decisions/adapter-features.md#pattern-edit</remarks>
public partial class Api5Session
{
    /// <summary>Edit-family name for pattern features.</summary>
    private const string PatternFamily = "pattern";

    /// <summary>Edit a pattern feature: overwrite the requested members on the LIVE collection object,
    /// then <c>Update()</c>, rebuild and read the model back.</summary>
    private UpdateFeatureResult UpdatePattern(
        DocumentEntry document,
        ksEntity entity,
        UpdateFeatureCommand command,
        double? volumeBefore,
        int featuresBefore,
        FeatureState stateBefore)
    {
        var edit = command.Pattern
            ?? throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Ветка правки массива выбрана без поля pattern: это внутреннее противоречие вызова.",
                RetryPolicy.Never);

        // Family mixing is refused BEFORE the mutation: "one of the two applied" is afterwards
        // indistinguishable from "both applied". A pattern has neither depth, radius, sketch nor
        // plane, so any such field in a call together with pattern is a caller error.
        var foreign = ForeignFamilyFields(command);
        if (foreign.Count > 0)
        {
            var details = new Dictionary<string, object?>
            {
                ["family"] = PatternFamily,
                ["foreign_fields"] = foreign,
                ["allowed_fields"] = new[] { "pattern" },
            };
            ArgumentSuggestion.AddHints(details, foreign, new[] { "pattern" });
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Поле pattern не сочетается с полями других семейств: в вызове заданы " +
                string.Join(", ", foreign) + ". Массив правится только через pattern, и признак не " +
                "изменён.",
                RetryPolicy.Never,
                details: details);
        }

        ValidatePatternEdit(edit);

        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        var (index, before) = MatchPatternForEdit(container, entity, command.FeatureRef);

        // The family is taken from the LIVE object (a QI answer), not from the caller's memory: "what
        // it was created as" is not a fact about what the object answers now.
        ValidatePatternEditForFamily(edit, before.Family);

        var written = Api7Pattern.TryEdit(PatternAt(container, index), edit);
        if (!written.Applied)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Правка массива не подтверждена: " + (written.Failure ?? "причина не сообщена") +
                ". Признак не изменён.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?> { ["api7_failure"] = written.Failure });
        }

        // The order "write → Update() → Rebuild" is part of the route contract: without the rebuild
        // the API7 write stays a representation (the same lesson as with rotation and fillet).
        RebuildApi7AndSettle(container, document);
        BumpRevision(document, "pattern.update");

        var after = Api7Pattern.ReadPattern(PatternAt(container, index), PatternFilePolicy);
        var volumeAfter = ReadVolume(document);
        var bodiesAfter = CountBodies(document);
        var featuresAfter = CountFeatures(document);
        var stateAfter = ReadFeatureState(entity);

        // The feature's OWN state decides, not "Update() answered true": a refused edit can leave
        // the feature in the tree carrying a kernel error. The reference is the caller's own.
        // History: docs/decisions/adapter-features.md#feature-error-refusal
        RequireNoFeatureError(document, entity, command.FeatureRef, "Массив (правка)");

        var checks = new List<NamedCheck>(written.Writes);
        checks.AddRange(ReadBackChecks(edit, after));

        var sameFeature = featuresBefore == featuresAfter && stateBefore.Name == stateAfter.Name;
        checks.Add(new NamedCheck(
            "same_feature",
            sameFeature,
            Observed: $"признаков {featuresBefore}→{featuresAfter}, имя «{stateAfter.Name}», " +
                      $"updateStamp {stateBefore.UpdateStamp}→{stateAfter.UpdateStamp}",
            Expected: $"признаков {featuresBefore}, имя «{stateBefore.Name}»"));

        // The declared expectation is the geometry check of this tool: a mismatch is a REFUSAL, an
        // unreadable volume is a NAMED gap (docs/decisions/adapter-core.md#declared-expectation-rule).
        var declared = DeclaredExpectation.Evaluate(
            command.Pattern.ExpectedVolumeMm3, volumeAfter, () => ReadVolume(document));
        DeclaredExpectation.AddIfDeclared(checks, "volume_after_update", declared);

        var volumeMatched = declared.IsConfirmed;

        var bodyCountMatched = true;
        if (command.Pattern.ExpectedBodyCount is int expectedBodies)
        {
            bodyCountMatched = bodiesAfter == expectedBodies;
            checks.Add(new NamedCheck(
                "body_count_after_update",
                bodyCountMatched,
                Observed: bodiesAfter.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Expected: expectedBodies.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        var readBackOk = checks
            .Where(c => c.Name.StartsWith("read_back_", StringComparison.Ordinal))
            .All(c => c.Passed);

        var unverified = new List<string>
        {
            "dependent_features_not_enumerated — сохранность зависимых признаков здесь не проверяется",
            "support_not_edited — ось массива и плоскость зеркала этим вызовом не меняются: " +
            "ILinearPattern.Axis1/Axis2, ICircularPattern.Axis и IMirrorPattern.Plane принимают " +
            "IModelObject, а смена опоры существующего массива не измерялась",
        };
        if (command.Pattern.ExpectedVolumeMm3 is null)
        {
            unverified.Add(
                "expected_volume_not_supplied — без аналитического ожидания объёма применение правки " +
                "подтверждается только чтением параметров");
        }

        if (!readBackOk)
        {
            unverified.Insert(0, PatternReadBackMarks.ParameterNotReadBack);
        }

        if (declared.IsUnverifiable)
        {
            unverified.Insert(0, DeclaredExpectation.UnverifiableReason("объём после правки", declared));
        }
        else if (declared.IsNotConfirmed)
        {
            unverified.Insert(0, DeclaredExpectation.NotConfirmedReason("объём после правки", declared));
        }

        var geometryConfirmed = readBackOk && sameFeature && volumeMatched && bodyCountMatched;

        return new UpdateFeatureResult(
            ToDto(References.Require(command.FeatureRef, document.Id, document.Revision), stateAfter.Name),
            PatternFamily,
            sameFeature,
            featuresAfter,
            volumeBefore,
            volumeAfter,
            // A pattern has no depth or end condition: those fields belong to extrusion.
            DepthReadBackMm: null,
            EndConditionReadBack: null,
            new VerificationDto(
                geometryConfirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            Warnings: DeclaredExpectation.Warnings(declared));
    }

    /// <summary>The live pattern object by collection index.</summary>
    /// <remarks>The object is NOT cached between calls: a COM object address does not survive a rebuild,
    /// and a saved object would edit the wrong feature. The index comes from the match made in this same
    /// call, before the write.</remarks>
    private static IFeaturePattern PatternAt(IModelContainer container, int index) =>
        container.FeaturePatterns?.FeaturePattern[index]
        ?? throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            $"Элемент FeaturePatterns[{index}] не читается как признак массива.",
            RetryPolicy.ReacquireContext);

    /// <summary>Match a tree feature with a pattern-collection element — the same instrument as the read.</summary>
    /// <remarks>A non-match is NOT "feature not found" but a refusal with a named cause: the reference may
    /// point to a feature the collection does not show (e.g. it was rolled back, or issued for another
    /// document). A silent write "into the first one found" would change a foreign feature.</remarks>
    private (int Index, PatternReadout Readout) MatchPatternForEdit(
        IModelContainer container,
        ksEntity entity,
        string featureRef)
    {
        var count = Api7Pattern.Count(container) ?? 0;
        for (var i = 0; i < count; i++)
        {
            if (!MatchesEntity(container, i, entity))
            {
                continue;
            }

            var readout = Api7Pattern.Read(container, i, PatternFilePolicy);
            if (readout is null)
            {
                continue;
            }

            return (i, readout);
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"Признак '{featureRef}' не сопоставлен ни с одним элементом IModelContainer.FeaturePatterns " +
            $"(элементов {count}). Правка массива адресуется признаком дерева, и записывать параметры " +
            "«в первый попавшийся» означало бы изменить чужой признак. Признак не изменён.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["pattern_count"] = count });
    }

    /// <summary>Read-back checks: each REQUESTED member gets its own check, not one common one.</summary>
    /// <remarks>A common "parameters matched" check would not tell which member failed to apply. Only
    /// requested members are compared: an unset member stays as it was.</remarks>
    private static IEnumerable<NamedCheck> ReadBackChecks(PatternEditDto edit, PatternReadout? after)
    {
        // Local functions are NOT overloaded by parameter type (error CS0128, caught by the build):
        // so the three value kinds have three different names, not one.
        static string SD(double? v) => v?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)
            ?? "не читается";

        static string SI(int? v) => v?.ToString(System.Globalization.CultureInfo.InvariantCulture)
            ?? "не читается";

        static string SB(bool? v) => v?.ToString() ?? "не читается";

        static bool Same(double? got, double? want) =>
            got is double g && want is double w && Math.Abs(g - w) <= 1e-9;

        static bool SameInt(int? got, int? want) => got is int g && want is int w && g == w;

        static bool SameBool(bool? got, bool? want) => got is bool g && want is bool w && g == w;

        if (edit.Count1 is int c1)
        {
            yield return new NamedCheck("read_back_count1", SameInt(after?.Count1, c1),
                Observed: SI(after?.Count1), Expected: SI(c1));
        }

        if (edit.Count2 is int c2)
        {
            yield return new NamedCheck("read_back_count2", SameInt(after?.Count2, c2),
                Observed: SI(after?.Count2), Expected: SI(c2));
        }

        if (edit.Step1Mm is double s1)
        {
            yield return new NamedCheck("read_back_step1", Same(after?.Step1, s1),
                Observed: SD(after?.Step1), Expected: SD(s1));
        }

        if (edit.Step2Mm is double s2)
        {
            yield return new NamedCheck("read_back_step2", Same(after?.Step2, s2),
                Observed: SD(after?.Step2), Expected: SD(s2));
        }

        if (edit.Step2Deg is double s2d)
        {
            yield return new NamedCheck("read_back_step2", Same(after?.Step2, s2d),
                Observed: SD(after?.Step2), Expected: SD(s2d));
        }

        if (edit.Angle1Deg is double a1)
        {
            yield return new NamedCheck("read_back_angle1", Same(after?.Angle1Deg, a1),
                Observed: SD(after?.Angle1Deg), Expected: SD(a1));
        }

        if (edit.Angle2Deg is double a2)
        {
            yield return new NamedCheck("read_back_angle2", Same(after?.Angle2Deg, a2),
                Observed: SD(after?.Angle2Deg), Expected: SD(a2));
        }

        if (edit.Direction1 is bool d1)
        {
            yield return new NamedCheck("read_back_direction1", SameBool(after?.Direction1, d1),
                Observed: SB(after?.Direction1), Expected: SB(d1));
        }

        if (edit.Direction2 is bool d2)
        {
            yield return new NamedCheck("read_back_direction2", SameBool(after?.Direction2, d2),
                Observed: SB(after?.Direction2), Expected: SB(d2));
        }

        if (edit.BuildingType is string bt)
        {
            yield return new NamedCheck("read_back_building_type",
                string.Equals(after?.BuildingType, bt, StringComparison.OrdinalIgnoreCase),
                Observed: after?.BuildingType ?? "не читается", Expected: bt);
        }

        if (edit.StepByAxisMm is double sba)
        {
            yield return new NamedCheck("read_back_step_by_axis", Same(after?.StepByAxis, sba),
                Observed: SD(after?.StepByAxis), Expected: SD(sba));
        }

        if (edit.ReverseDirection is bool rd)
        {
            yield return new NamedCheck("read_back_reverse_direction",
                SameBool(after?.ReverseDirection, rd),
                Observed: SB(after?.ReverseDirection), Expected: SB(rd));
        }

        if (edit.SaveInitialOrientation is bool sOrientation)
        {
            yield return new NamedCheck("read_back_save_initial_orientation",
                SameBool(after?.SaveInitialOrientation, sOrientation),
                Observed: SB(after?.SaveInitialOrientation), Expected: SB(sOrientation));
        }

        if (edit.SaveInitialObjects is bool sObjects)
        {
            yield return new NamedCheck("read_back_save_initial_objects",
                SameBool(after?.SaveInitialObjects, sObjects),
                Observed: SB(after?.SaveInitialObjects), Expected: SB(sObjects));
        }
    }

    /// <summary>Fields of other families set in the same call as <c>pattern</c>.</summary>
    private static List<string> ForeignFamilyFields(UpdateFeatureCommand command)
    {
        var names = new List<string>();
        if (command.DepthMm is not null)
        {
            names.Add("depth_mm");
        }

        if (command.EndCondition is not null)
        {
            names.Add("end_condition");
        }

        if (command.SketchRef is not null)
        {
            names.Add("sketch_ref");
        }

        if (command.Distance1Mm is not null)
        {
            names.Add("distance1_mm");
        }

        if (command.Distance2Mm is not null)
        {
            names.Add("distance2_mm");
        }

        if (command.AngleDeg is not null)
        {
            names.Add("angle_deg");
        }

        if (command.Direction is not null)
        {
            names.Add("direction");
        }

        if (command.RotationAngleDeg is not null)
        {
            names.Add("rotation_angle_deg");
        }

        if (command.RotationDirection is not null)
        {
            names.Add("rotation_direction");
        }

        if (command.RepositionKind is not null)
        {
            names.Add("reposition_kind");
        }

        if (command.RepositionVectorMm is not null)
        {
            names.Add("reposition_vector_mm");
        }

        if (command.RepositionAxisPointMm is not null)
        {
            names.Add("reposition_axis_point_mm");
        }

        if (command.RepositionAxisDirectionMm is not null)
        {
            names.Add("reposition_axis_direction_mm");
        }

        if (command.RepositionAxisPoint2Mm is not null)
        {
            names.Add("reposition_axis_point2_mm");
        }

        if (command.RepositionAngleDeg is not null)
        {
            names.Add("reposition_angle_deg");
        }

        if (command.Plane is not null)
        {
            names.Add("plane");
        }

        if (command.KeepSide is not null)
        {
            names.Add("keep_side");
        }

        if (command.Operation is not null)
        {
            names.Add("operation");
        }

        if (command.RadiusMm is not null)
        {
            names.Add("radius_mm");
        }

        if (command.EdgeRefs is not null)
        {
            names.Add("edge_refs");
        }

        if (command.BaseObjectRefs is not null)
        {
            names.Add("base_object_refs");
        }

        if (command.ExpectedPartVolumesMm3 is not null)
        {
            names.Add("expected_part_volumes_mm3");
        }

        if (command.TargetBodyRef is not null)
        {
            names.Add("target_body_ref");
        }

        // Fields of the latest queue B5. Without them a call "pattern + shift_mode" would be ACCEPTED
        // with shift_mode swallowed: the pattern branch comes first and diverts the call. `couplings` was
        // added the same way: the B5 field list was one short, so the sixth field passed silently.
        if (command.ShiftMode is not null)
        {
            names.Add("shift_mode");
        }

        if (command.SectionRefs is not null)
        {
            names.Add("section_refs");
        }

        if (command.Couplings is not null)
        {
            names.Add("couplings");
        }

        if (command.ThicknessMm is not null)
        {
            names.Add("thickness_mm");
        }

        if (command.ThinInward is not null)
        {
            names.Add("thin_inward");
        }

        if (command.FaceRefs is not null)
        {
            names.Add("face_refs");
        }

        // HOLE-family fields (work order SM07 §3.2), listed here for the same reason as the B5 fields:
        // the pattern branch comes BEFORE the hole branch, so "pattern + diameter_mm" would be diverted
        // into the pattern and the diameter swallowed — an accepted and unapplied number.
        if (command.DiameterMm is not null)
        {
            names.Add("diameter_mm");
        }

        if (command.CounterboreDiameterMm is not null)
        {
            names.Add("counterbore_diameter_mm");
        }

        if (command.CounterboreDepthMm is not null)
        {
            names.Add("counterbore_depth_mm");
        }

        if (command.CountersinkDiameterMm is not null)
        {
            names.Add("countersink_diameter_mm");
        }

        if (command.CountersinkAngleDeg is not null)
        {
            names.Add("countersink_angle_deg");
        }

        if (command.ConicAngleDeg is not null)
        {
            names.Add("conic_angle_deg");
        }

        if (command.ExpectedVolumeDeltaMm3 is not null)
        {
            names.Add("expected_volume_delta_mm3");
        }

        return names;
    }

    /// <summary>Edit values independent of family: counts and step signs.</summary>
    internal static void ValidatePatternEdit(PatternEditDto edit)
    {
        var any = edit.Count1 is not null || edit.Count2 is not null || edit.Step1Mm is not null
                  || edit.Step2Mm is not null || edit.Step2Deg is not null || edit.Angle1Deg is not null
                  || edit.Angle2Deg is not null || edit.Direction1 is not null || edit.Direction2 is not null
                  || edit.BuildingType is not null || edit.StepByAxisMm is not null
                  || edit.ReverseDirection is not null || edit.SaveInitialOrientation is not null
                  || edit.SaveInitialObjects is not null || edit.InstanceDeletedIndexes is not null;
        if (!any)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "В pattern не задано ни одного параметра: правка не выполнялась, признак не изменён. " +
                "Ожидается хотя бы один из count1, count2, step1_mm, step2_mm, step2_deg, angle1_deg, " +
                "angle2_deg, direction1, direction2, building_type, step_by_axis_mm, reverse_direction, " +
                "save_initial_orientation, save_initial_objects.",
                RetryPolicy.Never);
        }

        if (edit.Count1 is int c1 && c1 < 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "count1 меньше 1: массив без экземпляров не существует, признак не изменён.",
                RetryPolicy.Never);
        }

        if (edit.Count2 is int c2 && c2 < 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "count2 меньше 1: массив без экземпляров не существует, признак не изменён.",
                RetryPolicy.Never);
        }

        if (edit.Step1Mm is double s1 && s1 < 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "step1_mm отрицателен: направление задаётся полем direction, а не знаком шага.",
                RetryPolicy.Never);
        }

        if (edit.Step2Mm is double s2 && s2 < 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "step2_mm отрицателен: направление задаётся полем direction2, а не знаком шага.",
                RetryPolicy.Never);
        }

        if (edit.Step2Deg is double s2d && s2d <= 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "step2_deg не положителен: нулевой угловой шаг кладёт все экземпляры кольца друг на " +
                "друга, и это не массив, а одна позиция. Признак не изменён.",
                RetryPolicy.Never);
        }

        if (edit.StepByAxisMm is double sba && sba < 0d)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "step_by_axis_mm отрицателен: знак шага вдоль оси задаётся полем reverse_direction.",
                RetryPolicy.Never);
        }

        // THE SET OF EXCLUDED INSTANCES IS DOCUMENTED AS WRITABLE AND MEASURED NOWHERE. Writing it would put
        // an unmeasured set of I4 indices into a feature, and for a component array it would also change the
        // component count that the whole mode is proven by.
        // DOC: ifeaturepattern_instancedeletedindexes.html («управления составом удалённых копий»).
        // History: docs/decisions/assembly-ext.md#component-arrays
        if (edit.InstanceDeletedIndexes is not null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "instance_deleted_indexes не записывается: справка объявляет набор удалённых экземпляров "
                + "записываемым (ifeaturepattern_instancedeletedindexes.html), но запись этого набора не "
                + "измерена ни для одного семейства массивов, а для массива КОМПОНЕНТОВ удаление экземпляра "
                + "не измерено отдельно. Свойство читается (deleted_instance_count в kompas_get_pattern), "
                + "признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["field"] = "instance_deleted_indexes",
                    ["documented_but_unmeasured"] = "ifeaturepattern_instancedeletedindexes.html",
                });
        }
    }

    /// <summary>Members this family does NOT have are refused before the mutation.</summary>
    /// <remarks>Different pattern families are different API7 interfaces, and some names coincide only in
    /// appearance. Handing <c>step2_deg</c> to <c>ILinearPattern.Step2</c> (where it is MILLIMETRES) would
    /// change geometry by a different quantity — so the check names the specific inapplicable member.</remarks>
    private static void ValidatePatternEditForFamily(PatternEditDto edit, string family)
    {
        var bad = new List<string>();
        switch (family)
        {
            case "linear":
                if (edit.Step2Deg is not null)
                {
                    bad.Add("step2_deg");
                }

                if (edit.StepByAxisMm is not null)
                {
                    bad.Add("step_by_axis_mm");
                }

                if (edit.ReverseDirection is not null)
                {
                    bad.Add("reverse_direction");
                }

                if (edit.SaveInitialOrientation is not null)
                {
                    bad.Add("save_initial_orientation");
                }

                if (edit.SaveInitialObjects is not null)
                {
                    bad.Add("save_initial_objects");
                }

                break;

            case "circular":
                if (edit.Step2Mm is not null)
                {
                    bad.Add("step2_mm");
                }

                if (edit.Angle1Deg is not null)
                {
                    bad.Add("angle1_deg");
                }

                if (edit.Angle2Deg is not null)
                {
                    bad.Add("angle2_deg");
                }

                if (edit.Direction1 is not null)
                {
                    bad.Add("direction1");
                }

                if (edit.Direction2 is not null)
                {
                    bad.Add("direction2");
                }

                if (edit.SaveInitialObjects is not null)
                {
                    bad.Add("save_initial_objects");
                }

                break;

            case "mirror":
                if (edit.Count1 is not null)
                {
                    bad.Add("count1");
                }

                if (edit.Count2 is not null)
                {
                    bad.Add("count2");
                }

                if (edit.Step1Mm is not null)
                {
                    bad.Add("step1_mm");
                }

                if (edit.Step2Mm is not null)
                {
                    bad.Add("step2_mm");
                }

                if (edit.Step2Deg is not null)
                {
                    bad.Add("step2_deg");
                }

                if (edit.Angle1Deg is not null)
                {
                    bad.Add("angle1_deg");
                }

                if (edit.Angle2Deg is not null)
                {
                    bad.Add("angle2_deg");
                }

                if (edit.Direction1 is not null)
                {
                    bad.Add("direction1");
                }

                if (edit.Direction2 is not null)
                {
                    bad.Add("direction2");
                }

                if (edit.BuildingType is not null)
                {
                    bad.Add("building_type");
                }

                if (edit.StepByAxisMm is not null)
                {
                    bad.Add("step_by_axis_mm");
                }

                if (edit.ReverseDirection is not null)
                {
                    bad.Add("reverse_direction");
                }

                if (edit.SaveInitialOrientation is not null)
                {
                    bad.Add("save_initial_orientation");
                }

                break;

            case "points":
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Массив по точкам: правка набора управляющих точек в инструмент не входит. " +
                    "Точка — отдельный объект модели; её координаты через kompas_update_feature не " +
                    "меняются, и признак не изменён. Чтобы изменить массив, удалите признак и создайте " +
                    "его заново с нужными точками.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["family"] = "points",
                        ["editable_members"] = Array.Empty<string>(),
                    });

            case "table":
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Массив по таблице: правка через kompas_update_feature не входит. Координаты читаются " +
                    "из файла таблицы; измените файл и перестройте документ (или пересоздайте признак " +
                    "с новым файлом). Признак не изменён.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["family"] = "table",
                        ["editable_members"] = Array.Empty<string>(),
                    });

            case "derived":
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Массив по образцу: правка через kompas_update_feature не входит. Он следует за " +
                    "мастер-массивом: измените мастер существующей правкой массива (шаг, количество и " +
                    "т.п.) и перестройте документ; производный массив перестроится сам. Признак не изменён.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["family"] = "derived",
                        ["editable_members"] = Array.Empty<string>(),
                        ["edit_master_hint"] = "kompas_update_feature на мастер-массив, затем kompas_rebuild",
                    });

            default:
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"Признак массива опознан как '{family}': правимых параметров у этого вида не " +
                    "объявлено, признак не изменён.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["family"] = family });
        }

        if (bad.Count > 0)
        {
            var known = family switch
            {
                "linear" => "count1, count2, step1_mm, step2_mm, angle1_deg, angle2_deg, direction1, " +
                            "direction2, building_type",
                "circular" => "count1, count2, step1_mm, step2_deg, building_type, step_by_axis_mm, " +
                              "reverse_direction, save_initial_orientation",
                _ => "save_initial_objects",
            };
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Поля " + string.Join(", ", bad) + " к массиву семейства " + family +
                " не применяются: у него нет таких членов. Меняемые параметры этого семейства — " +
                known + ". Признак не изменён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["family"] = family,
                    ["inapplicable_fields"] = bad,
                });
        }
    }
}
