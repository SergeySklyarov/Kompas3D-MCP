using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Api5Adapter;

/// <summary>Grid and concentric-grid patterns, mirror pattern (docs/05 SM-18 / SM-19 / SM-23).</summary>
/// <remarks>
/// ROUTE — single and published: <c>IModelContainer.FeaturePatterns.Add(ksObj3dTypeEnum)</c> →
/// <c>QI(ILinearPattern | ICircularPattern | IMirrorPattern)</c> → write parameters → <c>Update()</c> →
/// <c>Rebuild</c>; the "type → interface" correspondence is from SDK page <c>copytype.html</c>.
/// INVARIANT: the axis is built in the SAME part from two model points — patterns take an
/// <c>IModelObject</c>, not a reference; route <c>IAuxiliaryGeomContainer.Axes3D.Add(o3d_axis2Points)</c>
/// is MEASURED (SM-03). INVARIANT: <c>Update()=true</c> is "accepted", not "applied", so the model is
/// READ BACK after the rebuild: parameters, counts (<c>GetExemplarsCounts</c>), volume, body count and a
/// NAMED set of cylindrical-face axes for hole patterns.
/// DOC: <c>icircularpattern_props.html</c>: <c>Count1</c>/<c>Step1</c> RADIAL, <c>Count2</c>/<c>Step2</c>
/// ANNULAR, <c>Step2</c> = «Угловой шаг (градусы)».
/// History: docs/decisions/adapter-core.md#pattern-route
/// </remarks>
public partial class Api5Session
{
    /// <summary>Tolerance for matching a cylindrical face to the expected hole radius, mm.</summary>
    private const double PatternHoleRadiusToleranceMm = 0.01d;

    /// <summary>Tolerance for matching the cylinder height to the plate thickness, mm.</summary>
    private const double PatternHoleHeightToleranceMm = 0.01d;

    /// <summary>Grid pattern (SM-18).</summary>
    public PatternResult PatternGrid(PatternGridCommand command)
    {
        // THE COMPONENT MODE IS A DIFFERENT DOCUMENT AND A DIFFERENT PROOF, not another flag on the same
        // route: sources are components, the count that grows is the component count, and the instance
        // positions are compared instead of the volume.
        // History: docs/decisions/assembly-ext.md#component-arrays
        if (command.CopyKind == PatternCopyKind.Components)
        {
            return PatternComponentGrid(command);
        }

        ValidatePatternGridCommand(command);

        var document = RequireDocument(command.DocumentId);
        var part = document.PartNow();
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        var bodiesBefore = CountBodies(document);
        var holesBefore = ReadHoleAxes(part, command.ExpectedHoleRadiusMm, command.ExpectedHoleHeightMm);

        var sources7 = ResolvePatternSources(bridge, document, part, command.SourceRefs, command.CopyKind);

        var axis1 = Api7Rotated.TryBuildAxisBy2Points(
            bridge, part, command.Axis1Point1Mm.ToArray(), command.Axis1Point2Mm.ToArray());
        if (axis1 is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Первая ось массива не построена в собственной детали — признак не создавался. " +
                "Массив без оси не собирается вовсе, поэтому ось здесь не улучшение, а условие постановки.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        IModelObject? axis2 = null;
        var axisNotes = new List<string>(axis1.Notes);
        if (command.Axis2Point1Mm is not null && command.Axis2Point2Mm is not null && command.Count2 is > 1)
        {
            var second = Api7Rotated.TryBuildAxisBy2Points(
                bridge, part, command.Axis2Point1Mm.ToArray(), command.Axis2Point2Mm.ToArray());
            if (second is null)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Вторая ось сетки объявлена, но не построена — признак не создавался: " +
                    "сетка по второму направлению без второй оси не собирается.",
                    RetryPolicy.ReacquireContext,
                    partialEffects: true);
            }

            axis2 = second.Axis;
            axisNotes.AddRange(second.Notes);
        }

        ClearKompasResult(document);
        var (pattern, failure) = Api7Pattern.TryCreateLinear(
            container,
            command.CopyKind,
            sources7,
            axis1.Axis,
            command.Step1Mm,
            command.Count1,
            command.Angle1Deg,
            command.Direction1,
            command.BoundaryInstancesStepFactor1,
            axis2,
            command.Step2Mm ?? 0d,
            command.Count2 ?? 1,
            command.Angle2Deg,
            command.Direction2,
            command.BoundaryInstancesStepFactor2,
            command.BuildingType,
            command.GeometryPattern);

        return FinishPattern(
            document,
            part,
            container,
            pattern,
            failure,
            "linear",
            bodiesBefore,
            holesBefore,
            command.ExpectedVolumeMm3,
            command.ExpectedBodyCount,
            command.ExpectedHoleCount,
            command.ExpectedHoleRadiusMm,
            command.ExpectedHoleHeightMm,
            command.ExpectedHoleCentersMm,
            axisNotes);
    }

    /// <summary>Concentric-grid pattern (SM-19).</summary>
    public PatternResult PatternCircular(PatternCircularCommand command)
    {
        if (command.CopyKind == PatternCopyKind.Components)
        {
            return PatternComponentCircular(command);
        }

        ValidatePatternCircularCommand(command);

        var document = RequireDocument(command.DocumentId);
        var part = document.PartNow();
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        var bodiesBefore = CountBodies(document);
        var holesBefore = ReadHoleAxes(part, command.ExpectedHoleRadiusMm, command.ExpectedHoleHeightMm);

        var sources7 = ResolvePatternSources(bridge, document, part, command.SourceRefs, command.CopyKind);

        var axis = Api7Rotated.TryBuildAxisBy2Points(
            bridge, part, command.AxisPoint1Mm.ToArray(), command.AxisPoint2Mm.ToArray());
        if (axis is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Ось кругового массива не построена в собственной детали — признак не создавался.",
                RetryPolicy.ReacquireContext,
                partialEffects: true);
        }

        ClearKompasResult(document);
        var (pattern, failure) = Api7Pattern.TryCreateCircular(
            container,
            command.CopyKind,
            sources7,
            axis.Axis,
            command.Count1,
            command.Step1Mm,
            command.Count2,
            command.Step2Deg,
            command.StepByAxisMm,
            command.BoundaryInstancesStepFactor1,
            command.BoundaryInstancesStepFactor2,
            command.ReverseDirection,
            command.EffectiveSaveInitialOrientation,
            command.BuildingType,
            command.GeometryPattern);

        return FinishPattern(
            document,
            part,
            container,
            pattern,
            failure,
            "circular",
            bodiesBefore,
            holesBefore,
            command.ExpectedVolumeMm3,
            command.ExpectedBodyCount,
            command.ExpectedHoleCount,
            command.ExpectedHoleRadiusMm,
            command.ExpectedHoleHeightMm,
            command.ExpectedHoleCentersMm,
            axis.Notes,
            orientationWritten: command.EffectiveSaveInitialOrientation,
            orientationDefaulted: command.SaveInitialOrientationDefaulted);
    }

    /// <summary>Mirror pattern (SM-23).</summary>
    public PatternResult PatternMirror(PatternMirrorCommand command)
    {
        ValidatePatternMirrorCommand(command);

        var document = RequireDocument(command.DocumentId);
        var part = document.PartNow();
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        var bodiesBefore = CountBodies(document);
        var bodiesBeforeSnapshot = ReadBodySnapshots(part);
        var holesBefore = ReadHoleAxes(part, command.ExpectedHoleRadiusMm, command.ExpectedHoleHeightMm);

        // WHAT IS THE SOURCE DEPENDS ON THE MODE (MEASURED, row B4M.10): selected_operations reflects
        // OPERATIONS, all_bodies reflects BODIES.
        // History: docs/decisions/adapter-core.md#mirror-all-bodies
        var sources7 = ResolvePatternSources(
            bridge, document, part, command.SourceRefs,
            command.Mode == PatternMirrorMode.AllBodies
                ? PatternCopyKind.Bodies
                : PatternCopyKind.Operations,
            allowEmpty: command.Mode == PatternMirrorMode.AllBodies);

        var planeNotes = new List<string>();
        var plane7 = ResolveMirrorPlane(
            document, bridge, container, command.Plane, planeNotes, out var createdPlaneReference);

        ClearKompasResult(document);
        var (pattern, failure, creationNotes) = Api7Pattern.TryCreateMirror(
            container,
            command.Mode,
            sources7,
            plane7,
            command.SaveInitialObjects,
            command.ChooseBodiesType);
        var notes = new List<string>(planeNotes);
        notes.AddRange(creationNotes);

        var result = FinishPattern(
            document,
            part,
            container,
            pattern,
            failure,
            "mirror",
            bodiesBefore,
            holesBefore,
            command.ExpectedVolumeMm3,
            command.ExpectedBodyCount,
            command.ExpectedHoleCount,
            command.ExpectedHoleRadiusMm,
            command.ExpectedHoleHeightMm,
            command.ExpectedHoleCentersMm,
            notes,
            auxiliaryPlaneReference: createdPlaneReference);

        // Preservation of a bystander body: a body chosen neither as a source nor as a mirror must
        // stay unchanged in volume and bounding box. "Total volume doubled" does not prove this — it
        // does not tell doubling the bodies from doubling one body (work order §9.3).
        var bodiesAfterSnapshot = ReadBodySnapshots(part);
        var comparison = CompareBodySnapshots(bodiesBeforeSnapshot, bodiesAfterSnapshot);
        var touched = comparison.Touched.ToHashSet();
        var untouched = bodiesBeforeSnapshot
            .Select(b => b.Index)
            .Where(i => !touched.Contains(i))
            .OrderBy(i => i)
            .ToArray();
        return result with
        {
            BodyRows = comparison.Rows,
            UntouchedBodyIndexes = untouched,
        };
    }

    /// <summary>Re-read the parameters of a pattern or mirror by a feature reference.</summary>
    public PatternReadResult PatternRead(PatternReadCommand command)
    {
        var (document, entity) = RequireFeatureEntity(command.FeatureRef);
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);

        var count = Api7Pattern.Count(container);
        PatternReadout? readout = null;
        var matched = -1;
        IFeaturePattern? live = null;
        if (count is int n)
        {
            for (var i = 0; i < n; i++)
            {
                var candidate = Api7Pattern.Read(container, i, PatternFilePolicy);
                if (candidate is null)
                {
                    continue;
                }

                if (MatchesEntity(container, i, entity))
                {
                    readout = candidate;
                    matched = i;
                    live = container.FeaturePatterns?.FeaturePattern[i];
                    break;
                }
            }
        }

        // A COMPONENT ARRAY ANSWERS THE SAME DIRECTION INTERFACE AS AN OPERATION ARRAY (MEASURED), so the
        // family the client asked about is decided by ModelObjectType, and the source objects are read as
        // component references — the only shape that can be fed back into the tool.
        // History: docs/decisions/assembly-ext.md#component-arrays
        var notes = new List<string>();
        var componentArray = readout?.CopyKind == "components";
        var components = componentArray && readout?.Family != "derived";
        var initialObjects = componentArray && live is not null
            ? ReadInitialComponentRefs(live, document, notes)
            : null;
        if (readout is null)
        {
            notes.Add("Признак не сопоставлен ни с одним элементом IModelContainer.FeaturePatterns: " +
                "ссылка указывает на признак, который коллекция массивов не показывает.");
        }

        if (readout?.PointReadFailure is { Length: > 0 } pointFailure)
        {
            notes.Add("driven_points_not_read — " + pointFailure);
        }

        if (readout?.TableFileReadFailure is { Length: > 0 } tableFailure)
        {
            notes.Add("table_file_points_not_read — " + tableFailure);
        }

        if (readout?.Family == "derived")
        {
            readout = WithDerivedMasterReference(document, readout, null);
            if (string.IsNullOrEmpty(readout.DerivedMasterName))
            {
                notes.Add("derived_master_not_read — мастер производного массива не прочитан");
            }
        }

        return new PatternReadResult(
            Family: readout?.Family == "derived"
                ? "derived"
                : components ? "components" : readout?.Family ?? "not_matched",
            PatternIndex: matched >= 0 ? matched : null,
            PatternCount: count,
            Readout: readout,
            DeletedInstancesApplicable: readout is not null
                && readout.Family is not ("mirror" or "derived") && !components,
            Notes: notes,
            InitialObjects: initialObjects)
        {
            // INVARIANT: the level describes the READOUT, not the call: a feature the pattern collection
            // does not show is not read, and the level drops rather than claims the parameters.
            // History: docs/decisions/contracts.md#read-verification
            Verification = ReadVerification.Build(
                "pattern_parameters_read",
                readout is not null,
                $"family={(components ? "components" : readout?.Family ?? "not_matched")}; "
                + $"индекс={matched}; массивов в документе={count?.ToString() ?? "не прочитано"}",
                notes),
        };
    }

    /// <summary>The component sources of a component array, read by the documented question, not by memory.</summary>
    /// <remarks>DOC: <c>ifeaturepattern_isinitialobject.html</c> — «TRUE - если объект есть в списке
    /// копируемых объектов». Asking the kernel is the only route that does not depend on the shape of
    /// <c>InitialObjects</c> (VT_DISPATCH versus VT_ARRAY|VT_DISPATCH) or on object identity across API7 and
    /// the registry.
    /// INVARIANT: each answer is registered as a component reference with a CONFIRMED address, so the client
    /// can feed it straight back into a call.
    /// INVARIANT: the answer is the LIVE reference of that instance (<c>RegisterLive</c>), so the array row
    /// and the structure read name one instance the same way.
    /// History: docs/decisions/assembly.md#one-live-reference</remarks>
    private IReadOnlyList<ReferenceDto> ReadInitialComponentRefs(
        IFeaturePattern pattern, DocumentEntry document, List<string> notes)
    {
        var result = new List<ReferenceDto>();
        var top = TopPart7(document, notes);
        if (top is null)
        {
            notes.Add("initial_objects_not_read — верхний компонент сборки не получен как IPart7: исходные "
                + "компоненты не перечислены");
            return result;
        }

        foreach (var child in ChildrenOf(top, notes))
        {
            if (child is not IModelObject model)
            {
                continue;
            }

            bool isSource;
            try
            {
                isSource = pattern.IsInitialObject(model);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                notes.Add("initial_object_query_failed — IsInitialObject прервался: " + ex.Message);
                return result;
            }

            if (!isSource)
            {
                continue;
            }

            var matrix7 = SummMatrix7(top, child);
            var ordinal = AddressOf(document, child, matrix7, ranks: null, notes);
            var stored = References.RegisterLive(
                ComponentRefKind, document.Id, document.Revision,
                new ComponentPayload(child, top, Int(() => child.Reference), ordinal),
                ComIdentity.Of(child));
            result.Add(ToDto(stored, "component"));
        }

        return result;
    }

    /// <summary>Match a tree feature with a pattern-collection element by <c>Owner.Name</c> and
    /// <c>UpdateStamp</c>: the collection index is not an address (KOMPAS reorders elements).</summary>
    private bool MatchesEntity(IModelContainer container, int index, ksEntity entity)
    {
        try
        {
            if (container.FeaturePatterns?.FeaturePattern[index] is not { } pattern)
            {
                return false;
            }

            var name = pattern.Owner?.Name;
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            // The feature name is read from the tree WRAPPER: ksFeature.Name does not exist (a compile
            // error caught by the build); the name lives at ksEntity.name.
            var treeName = entity.name ?? (entity.GetFeature() as ksFeature)?.name;
            return !string.IsNullOrEmpty(treeName)
                && string.Equals(name, treeName, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>Common tail of pattern creation: rebuild, read-back, checks and response assembly.</summary>
    /// <remarks>Factored out because the three families differ ONLY in setup; the proof is common.
    /// History: docs/decisions/adapter-core.md#pattern-compaction</remarks>
    private PatternResult FinishPattern(
        DocumentEntry document,
        ksPart part,
        IModelContainer container,
        IFeaturePattern? pattern,
        string? failure,
        string family,
        int bodiesBefore,
        IReadOnlyList<HoleAxis> holesBefore,
        double? expectedVolume,
        int? expectedBodies,
        int? expectedHoles,
        double? holeRadius,
        double? holeHeight,
        IReadOnlyList<IReadOnlyList<double>>? expectedCenters,
        IReadOnlyList<string> routeNotes,
        bool? orientationWritten = null,
        bool orientationDefaulted = false,
        string? auxiliaryPlaneReference = null,
        IReadOnlyList<ReferenceDto>? drivenPointRefs = null,
        IReadOnlyList<IReadOnlyList<double>>? expectedDrivenPoints = null,
        int? expectedDrivenObjectCount = null,
        string? expectedTableFileName = null,
        IReadOnlyList<IReadOnlyList<double>>? expectedTablePoints = null)
    {
        if (pattern is null)
        {
            // The mirror may have created an auxiliary plane before the factory. That plane is already
            // in the model, so a refusal must NAME it instead of leaving the change silent.
            var (message, refusalDetails) = PatternCreationRefusal(
                family, failure, routeNotes, auxiliaryPlaneReference);
            if (auxiliaryPlaneReference is not null)
            {
                BumpRevision(document, "pattern.mirror.aux_plane");
            }

            AddKompasFailure(refusalDetails, ReadKompasFailure(document));
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                message,
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: refusalDetails);
        }

        // Without the rebuild the API7 write stays a representation.
        RebuildApi7AndSettle(container, document);
        BumpRevision(document, "pattern." + family);

        var volumeAfter = ReadVolume(document);
        var bodiesAfter = CountBodies(document);
        var readout = Api7Pattern.ReadPattern(pattern, PatternFilePolicy);
        var holesAfter = ReadHoleAxes(part, holeRadius, holeHeight);
        var bounds = SafeBounds(part);

        // INVARIANT: the reference points at the TREE element when the tree carries exactly one with the
        // feature's name — an API7 IFeaturePattern does not resolve back into a feature. LIMIT: the tree
        // number of a pattern is NOT measured, so an unfound element keeps the previous payload instead of
        // refusing a body that was built; such a reference is unusable by the feature tools.
        // History: docs/decisions/adapter-features.md#feature-reference-points-at-the-tree
        var patternEntity = FindUniqueTreeEntity(document, SafeModelName(pattern));
        var reference = References.Register("feature", document.Id, document.Revision,
            patternEntity ?? (object?)pattern);

        // The feature's OWN state decides, not "the factory returned an object": a pattern can stay in the
        // tree carrying a kernel error. The reference is registered above, so the refusal names it.
        // History: docs/decisions/adapter-features.md#feature-error-refusal
        RequireNoApi7FeatureError(
            document, pattern, reference.Id, "Массив",
            extraDetails: MirrorPlaneLeftDetails(auxiliaryPlaneReference),
            messageSuffix: MirrorPlaneLeftMessage(auxiliaryPlaneReference));

        var checks = new List<NamedCheck>
        {
            new("pattern_created", true,
                Observed: $"семейство {readout.Family}, тип {readout.TypeName ?? "не прочитан"}",
                Expected: "признак создан фабрикой FeaturePatterns и перестроен"),
            new("initial_objects_bound", readout.InitialObjectCount is > 0,
                Observed: $"исходных объектов {Num(readout.InitialObjectCount)}",
                Expected: "исходные объекты привязаны к признаку"),
            new("exemplar_counts_read", readout.Count1 is not null && readout.Count2 is not null,
                Observed: $"экземпляров {Num(readout.Count1)}×{Num(readout.Count2)}",
                Expected: "GetExemplarsCounts отдал число экземпляров"),
        };

        if (family == "points" && expectedDrivenObjectCount is int drivenObjectsWanted)
        {
            checks.Add(new NamedCheck(
                "driven_objects_bound",
                readout.DrivenObjectCount == drivenObjectsWanted,
                Observed: readout.DrivenObjectCount?.ToString() ?? "не прочитано",
                Expected: $"{drivenObjectsWanted} объектов в DrivenObjects"));
        }

        if (family == "points" && expectedDrivenPoints is { Count: > 0 })
        {
            checks.Add(new NamedCheck(
                "driven_point_count",
                readout.DrivenPointCount == expectedDrivenPoints.Count,
                Observed: readout.DrivenPointCount?.ToString() ?? "не прочитано",
                Expected: $"{expectedDrivenPoints.Count} управляющих точек"));
            checks.Add(new NamedCheck(
                "exemplar_counts",
                readout.Count1 == expectedDrivenPoints.Count && readout.Count2 == 1,
                Observed: $"{Num(readout.Count1)}×{Num(readout.Count2)}",
                Expected: $"{expectedDrivenPoints.Count}×1"));
            if (readout.DrivenPointsMm is { } drivenReadBack)
            {
                var (matched, missing, extra) = MatchPointSets(drivenReadBack, expectedDrivenPoints);
                checks.Add(new NamedCheck(
                    "driven_points_read_back",
                    missing.Count == 0 && extra.Count == 0,
                    Observed: $"совпало {matched} из {expectedDrivenPoints.Count}; не найдено {missing.Count}, лишних {extra.Count}",
                    Expected: "координаты управляющих точек совпадают с заданными"));
            }
        }

        if (family == "points" && holeRadius is not null && holeHeight is not null
            && readout.DrivenPointsMm is { Count: > 0 } pointsForHoles)
        {
            var (_, missingHoles, _) = MatchCenters(holesAfter, pointsForHoles);
            checks.Add(new NamedCheck(
                "driven_points_changed_geometry",
                missingHoles.Count == 0,
                Observed: missingHoles.Count == 0
                    ? $"в каждой из {pointsForHoles.Count} управляющих точек есть ось отверстия"
                    : $"нет оси отверстия в {missingHoles.Count} из {pointsForHoles.Count} точек: " +
                      string.Join("; ", missingHoles),
                Expected: "каждая управляющая точка дала отверстие в своей позиции"));
        }

        if (family == "table")
        {
            checks.Add(new NamedCheck(
                "table_type",
                readout.TypeName == nameof(ksObj3dTypeEnum.o3d_TablePattern),
                Observed: readout.TypeName ?? "не прочитан",
                Expected: "o3d_TablePattern (522)"));
            if (expectedTableFileName is string wantedFile)
            {
                var actualFile = readout.TableFileName;
                var sameFile = !string.IsNullOrEmpty(actualFile)
                    && string.Equals(Path.GetFullPath(actualFile), Path.GetFullPath(wantedFile),
                        StringComparison.OrdinalIgnoreCase);
                checks.Add(new NamedCheck(
                    "table_file_bound",
                    sameFile,
                    Observed: actualFile ?? "не прочитано",
                    Expected: wantedFile));
            }

            checks.Add(new NamedCheck(
                "table_points_type",
                readout.PointsType == nameof(ksPoint3DTypeEnum.ksPParamCoord),
                Observed: readout.PointsType ?? "не прочитано",
                Expected: "ksPParamCoord"));
            checks.Add(new NamedCheck(
                "table_orientation",
                readout.OrientationType == "save" && readout.SaveInitialOrientation is true,
                Observed: $"{readout.OrientationType ?? "не прочитано"}, " +
                    $"SaveInitialOrientation={readout.SaveInitialOrientation?.ToString() ?? "не прочитано"}",
                Expected: "save, SaveInitialOrientation=true"));
            if (expectedTablePoints is { Count: > 0 })
            {
                checks.Add(new NamedCheck(
                    "exemplar_counts",
                    readout.Count1 == expectedTablePoints.Count && readout.Count2 == 1,
                    Observed: $"{Num(readout.Count1)}×{Num(readout.Count2)}",
                    Expected: $"{expectedTablePoints.Count}×1 (строка файла — экземпляр)"));
                if (holeRadius is not null && holeHeight is not null)
                {
                    var (_, missingRows, _) = MatchCenters(holesAfter, expectedTablePoints);
                    checks.Add(new NamedCheck(
                        "table_points_changed_geometry",
                        missingRows.Count == 0,
                        Observed: missingRows.Count == 0
                            ? $"в каждой из {expectedTablePoints.Count} строк файла есть ось отверстия"
                            : $"нет оси отверстия в {missingRows.Count} из {expectedTablePoints.Count} строк: " +
                              string.Join("; ", missingRows),
                        Expected: "каждая строка таблицы дала отверстие в своей позиции"));
                }
            }
        }

        // Body count: a pattern of OPERATIONS creates no new bodies (help
        // 48_2_osobennoiti_postroeniy_massiviv_v_mnogotelnoy_detali), a pattern of BODIES does.
        if (expectedBodies is int wanted)
        {
            checks.Add(new NamedCheck(
                "body_count",
                bodiesAfter == wanted,
                Observed: $"{bodiesBefore}→{bodiesAfter}",
                Expected: $"после операции тел ровно {wanted} (счётная величина, допуск не применяется)"));
        }

        // Document volume. The declared expectation is the geometry check of this tool: a mismatch is a
        // REFUSAL, an unreadable volume is a NAMED gap. This REPLACES the earlier pattern rule
        // (docs/decisions/adapter-core.md#pattern-declared-volume), where a failed declaration only
        // MARKED the result — replaced by the customer decision recorded in the decision doc.
        // History: docs/decisions/adapter-core.md#declared-expectation-rule
        var declared = DeclaredExpectation.Evaluate(
            expectedVolume, volumeAfter, () => ReadVolume(document));
        if (declared.IsDeclared)
        {
            DeclaredExpectation.AddIfDeclared(checks, "document_volume", declared);
        }

        // NAMED per-instance check: the set of cylindrical-face axes. Volume does not tell four holes
        // from three plus one overlapping, while this set does.
        if (expectedHoles is int holesWanted)
        {
            checks.Add(new NamedCheck(
                "hole_count_per_instance",
                holesAfter.Count == holesWanted,
                Observed: $"{holesBefore.Count}→{holesAfter.Count} цилиндрических граней Ø{Num(holeRadius is double r ? r * 2 : null)}",
                Expected: $"ровно {holesWanted} (точное совпадение, допуск к счёту не применяется)"));
        }

        if (expectedCenters is not null)
        {
            var (matched, missing, extra) = MatchCenters(holesAfter, expectedCenters);
            checks.Add(new NamedCheck(
                "hole_centers_per_instance",
                missing.Count == 0 && extra.Count == 0,
                Observed: matched == 0
                    ? "оси цилиндрических граней не прочитаны"
                    : $"совпало {matched} из {expectedCenters.Count}; не найдено {missing.Count}, лишних {extra.Count}",
                Expected: "координаты осей каждого экземпляра совпадают с аналитическим набором"));
        }

        // Read-back of the instance orientation: the value WRITTEN to the feature must be the value READ
        // back, the same rule the edit path applies. Without it a silent substitution would look like a
        // success. Only the circular family carries the member.
        if (readout.Family == "circular" && orientationWritten is bool orientationWanted)
        {
            checks.Add(new NamedCheck(
                "read_back_save_initial_orientation",
                readout.SaveInitialOrientation is bool orientationGot && orientationGot == orientationWanted,
                Observed: readout.SaveInitialOrientation is bool o ? o.ToString() : "не читается",
                Expected: orientationWanted.ToString()
                    + (orientationDefaulted ? " (умолчание: поле не передано)" : " (задано клиентом)")));
        }

        var unverified = new List<string>();
        if (family == "points" && readout.PointReadFailure is not null)
        {
            unverified.Add("driven_points_not_read — " + readout.PointReadFailure);
        }
        if (family == "points")
        {
            var pointsRead = readout.DrivenPointsMm is { Count: > 0 };
            if (holeRadius is null || holeHeight is null || !pointsRead)
            {
                unverified.Add(DrivenPointsGeometryGap(holeRadius, holeHeight, pointsRead));
            }
        }
        if (family == "table")
        {
            var rowsRead = expectedTablePoints is { Count: > 0 };
            if (holeRadius is null || holeHeight is null || !rowsRead)
            {
                unverified.Add(DrivenPointsGeometryGap(holeRadius, holeHeight, rowsRead));
            }

            if (readout.TableFileReadFailure is { Length: > 0 } tableFailure)
            {
                unverified.Add("table_file_points_not_read — " + tableFailure);
            }
        }
        if (declared.IsUnverifiable)
        {
            unverified.Add(DeclaredExpectation.UnverifiableReason("объём документа после операции", declared));
        }
        else if (declared.IsNotConfirmed)
        {
            unverified.Add(DeclaredExpectation.NotConfirmedReason("объём документа после операции", declared));
        }
        else if (!declared.IsDeclared)
        {
            unverified.Add("analytical_volume_not_declared");
        }

        if (expectedCenters is null && expectedHoles is not null)
        {
            unverified.Add("per_instance_coordinates_not_declared");
        }

        if (readout.Family == "mirror")
        {
            unverified.Add("mirror_has_no_skipped_instances");
        }

        // Creation answers the edit path's rule: a failed read-back of any written parameter is MARKED,
        // not left as a lone failed check. Same string, same position, so the two paths cannot drift.
        PatternReadBackMarks.MarkUnreadBack(unverified, checks);

        return new PatternResult(
            FeatureRef: ToDto(reference, $"{family} pattern"),
            Family: family,
            Readout: readout,
            BodyCount: bodiesAfter,
            VolumeMm3: volumeAfter,
            BoundsMm: bounds,
            HoleAxes: holesAfter.Select(h => new PatternHoleDto(h.CenterMm, h.Radius, h.Height)).ToArray(),
            Checks: checks,
            RouteNotes: routeNotes,
            UnverifiedAspects: unverified)
        {
            // The applied orientation is the value READ BACK from the feature, not the requested one: the
            // caller must be able to see what the model actually holds. The flag says whether the client
            // omitted the field, so a defaulted value is distinguishable from a deliberate one.
            SaveInitialOrientation = readout.Family == "circular" ? readout.SaveInitialOrientation : null,
            SaveInitialOrientationDefaulted = readout.Family == "circular" ? orientationDefaulted : null,
            DrivenPointCount = family == "points" ? readout.DrivenPointCount : null,
            DrivenPointRefs = family == "points" ? drivenPointRefs : null,
            Warnings = DeclaredExpectation.Warnings(declared),
        };
    }

    /// <summary>The named gap when the per-instance effect of a point pattern was not checked.</summary>
    /// <remarks>INVARIANT: without both hole fields, or without read control points, the answer must not
    /// leave "each instance changed the model" implied; the text tells which fields to pass. History:
    /// docs/decisions/part-ops.md#points-implemented</remarks>
    internal static string DrivenPointsGeometryGap(
        double? holeRadius, double? holeHeight, bool pointsRead)
    {
        var missing = new List<string>();
        if (holeRadius is null)
        {
            missing.Add("expected_hole_radius_mm");
        }

        if (holeHeight is null)
        {
            missing.Add("expected_hole_height_mm");
        }

        var why = missing.Count switch
        {
            1 => "не задано поле " + missing[0],
            > 1 => "не заданы поля " + string.Join(" и ", missing),
            _ => "координаты управляющих точек не прочитаны",
        };
        return "driven_points_geometry_not_checked — действие каждого экземпляра на модель не проверено: "
            + why + ". Чтобы проверить оси отверстий в местах экземпляров, передайте "
            + "expected_hole_radius_mm и expected_hole_height_mm.";
    }

    /// <summary>Common volume tolerance from the profile's <c>tolerance_classes</c>: 0.01 mm³ absolute
    /// and 1e-6 relative, the LARGER of the two.</summary>
    private static double VolumeToleranceMm3(double target) =>
        Math.Max(0.01d, Math.Abs(target) * 1e-6);

    /// <summary>Match the measured hole axes with the analytic set: matched, missing and extra —
    /// "matched" without "extra" does not tell a correct grid from an added instance.</summary>
    private static (int Matched, List<string> Missing, List<string> Extra) MatchCenters(
        IReadOnlyList<HoleAxis> measured,
        IReadOnlyList<IReadOnlyList<double>> expected) =>
        MatchPointSets(measured.Select(hole => (IReadOnlyList<double>)hole.CenterMm).ToList(), expected);

    private static (int Matched, List<string> Missing, List<string> Extra) MatchPointSets(
        IReadOnlyList<IReadOnlyList<double>> measured,
        IReadOnlyList<IReadOnlyList<double>> expected)
    {
        var used = new bool[measured.Count];
        var matched = 0;
        var missing = new List<string>();
        foreach (var want in expected)
        {
            var hit = -1;
            for (var i = 0; i < measured.Count; i++)
            {
                if (used[i])
                {
                    continue;
                }

                var c = measured[i];
                if (Math.Abs(c[0] - want[0]) <= 0.01d
                    && Math.Abs(c[1] - want[1]) <= 0.01d
                    && Math.Abs(c[2] - want[2]) <= 0.01d)
                {
                    hit = i;
                    break;
                }
            }

            if (hit >= 0)
            {
                used[hit] = true;
                matched++;
            }
            else
            {
                missing.Add($"({Num(want[0])}, {Num(want[1])}, {Num(want[2])})");
            }
        }

        var extra = new List<string>();
        for (var i = 0; i < measured.Count; i++)
        {
            if (!used[i])
            {
                var c = measured[i];
                extra.Add($"({Num(c[0])}, {Num(c[1])}, {Num(c[2])})");
            }
        }

        return (matched, missing, extra);
    }

    /// <summary>Resolve the pattern's source objects: <c>feature:</c> references for operations,
    /// <c>body:</c> for bodies. Kinds must not be mixed in one call.</summary>
    private object[] ResolvePatternSources(
        Api7Bridge bridge,
        DocumentEntry document,
        ksPart part,
        IReadOnlyList<string> sourceRefs,
        PatternCopyKind kind,
        bool allowEmpty = false)
    {
        if (sourceRefs.Count == 0)
        {
            if (allowEmpty)
            {
                // An empty list here is NOT a missing input but the mode itself: "mirror all" reflects
                // every body of the part, and they need not be chosen by name. This is written in the
                // contract (PatternMirrorCommand.SourceRefs), not inferred from emptiness.
                return Array.Empty<object>();
            }

            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Массив без исходных объектов не собирается: список source_refs пуст.",
                RetryPolicy.Never);
        }

        var bodiesBefore = ReadBodySnapshots(part);
        var result = new List<object>(sourceRefs.Count);
        foreach (var reference in sourceRefs)
        {
            object? transferred;
            if (kind == PatternCopyKind.Bodies)
            {
                var target = ResolveBodyTarget(document, part, reference, bodiesBefore);
                transferred = bridge.TransferTo7(target.Body);
            }
            else
            {
                var (owner, entity) = RequireFeatureEntity(reference);
                if (!string.Equals(owner.Id, document.Id, StringComparison.Ordinal))
                {
                    throw new KompasContractException(
                        ErrorCodes.StaleReference,
                        $"Ссылка '{reference}' принадлежит другому документу — исходные объекты массива " +
                        "берутся только из той детали, в которой строится признак.",
                        RetryPolicy.ReacquireContext);
                }

                transferred = bridge.TransferTo7(entity);
            }

            if (transferred is null)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    $"Исходный объект '{reference}' не перенесён в API7 (" +
                    (bridge.BridgeFailure ?? "TransferInterface вернул null") + ").",
                    RetryPolicy.ReacquireContext,
                    partialEffects: false);
            }

            result.Add(transferred);
        }

        return result.ToArray();
    }

    private IModelContainer RequirePatternContainer(Api7Bridge bridge, DocumentEntry document)
    {
        var container = bridge.ContainerFor(document.Document3D, document.Id, document.Revision);
        if (container is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Маршрут API7 не построился: " + (bridge.BridgeFailure ?? "причина не известна") +
                ". Массивы создаются фабрикой IModelContainer.FeaturePatterns, и подмены ей нет: " +
                "оболочка API5 (NewEntity + Create) на объектах фабрики API7 не строит ничего — " +
                "это измерено на вращении. Признак не создавался.",
                RetryPolicy.ReacquireContext);
        }

        return container;
    }

    /// <summary>Axes of the main body's cylindrical faces with the expected radius and height.</summary>
    /// <remarks>The "per instance" check; radius and height are FILTERED, not "all cylinders" taken.
    /// History: docs/decisions/adapter-core.md#pattern-compaction</remarks>
    private static List<HoleAxis> ReadHoleAxes(ksPart part, double? radius, double? height)
    {
        var found = new List<HoleAxis>();
        if (radius is not double wantRadius || height is not double wantHeight)
        {
            return found;
        }

        try
        {
            if (part.GetMainBody() is not ksBody body || body.FaceCollection() is not ksFaceCollection faces)
            {
                return found;
            }

            for (var f = 0; f < faces.GetCount(); f++)
            {
                if (faces.GetByIndex(f) is not ksFaceDefinition face)
                {
                    continue;
                }

                try
                {
                    if (face.GetSurface() is not ksSurface surface || !surface.IsCylinder()
                        || surface.GetSurfaceParam() is not ksCylinderParam cylinder)
                    {
                        continue;
                    }

                    if (Math.Abs(cylinder.radius - wantRadius) > PatternHoleRadiusToleranceMm
                        || Math.Abs(cylinder.height - wantHeight) > PatternHoleHeightToleranceMm)
                    {
                        continue;
                    }

                    if (cylinder.GetPlacement() is not ksPlacement placement
                        || !placement.GetOrigin(out var x, out var y, out var z))
                    {
                        continue;
                    }

                    found.Add(new HoleAxis(new[] { x, y, z }, cylinder.radius, cylinder.height));
                }
                catch (Exception ex) when (ex is COMException)
                {
                    // A face whose parameters KOMPAS did not give is no reason to abandon the rest.
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // An empty list is the honest answer "could not read"; the check compares it with zero.
        }

        return found;
    }

    private static void ValidatePatternGridCommand(PatternGridCommand command)
    {
        if (command.Count1 < 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Число экземпляров по первой оси должно быть не меньше 1, получено {command.Count1}.",
                RetryPolicy.Never);
        }

        if (command.Count1 > 1 && !(command.Step1Mm > 0))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Шаг по первой оси должен быть положительным, когда экземпляров больше одного.",
                RetryPolicy.Never);
        }

        if (command.Count2 is int c2 && c2 > 1 && !(command.Step2Mm is > 0))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Число экземпляров по второй оси больше одного, а шаг не задан или не положителен.",
                RetryPolicy.Never);
        }

        if (command.Count2 is > 1 && (command.Axis2Point1Mm is null || command.Axis2Point2Mm is null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Сетка по двум направлениям требует второй оси: задайте axis2_point1_mm и axis2_point2_mm.",
                RetryPolicy.Never);
        }

        RejectUnmeasuredGeometryPattern(command.GeometryPattern, "сетка");
        RequireDistinctPoints(command.Axis1Point1Mm, command.Axis1Point2Mm, "первой оси");
        if (command.Axis2Point1Mm is not null && command.Axis2Point2Mm is not null)
        {
            RequireDistinctPoints(command.Axis2Point1Mm, command.Axis2Point2Mm, "второй оси");
        }

        if (!PatternBuildingTypes.Linear.Contains(command.BuildingType))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Способ построения '{command.BuildingType}' не описан для массива по сетке. " +
                "Допустимо: " + string.Join(", ", PatternBuildingTypes.Linear) + ".",
                RetryPolicy.Never);
        }
    }

    private static void ValidatePatternCircularCommand(PatternCircularCommand command)
    {
        if (command.Count2 < 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Число экземпляров в кольцевом направлении должно быть не меньше 1, получено {command.Count2}.",
                RetryPolicy.Never);
        }

        if (command.Count1 < 1)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Число экземпляров в радиальном направлении должно быть не меньше 1, получено {command.Count1}.",
                RetryPolicy.Never);
        }

        if (command.Count1 > 1 && !(command.Step1Mm > 0))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Шаг в радиальном направлении должен быть положительным, когда экземпляров больше одного.",
                RetryPolicy.Never);
        }

        if (!(command.Step2Deg > 0))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Угловой шаг в кольцевом направлении должен быть положительным: он задаётся в ГРАДУСАХ " +
                "(страница icircularpattern_props.html: «Step2 — Угловой шаг (градусы)»).",
                RetryPolicy.Never);
        }

        RejectUnmeasuredGeometryPattern(command.GeometryPattern, "круговой массив");
        RequireDistinctPoints(command.AxisPoint1Mm, command.AxisPoint2Mm, "оси");

        if (!PatternBuildingTypes.Circular.Contains(command.BuildingType))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Способ построения '{command.BuildingType}' не описан для кругового массива. " +
                "Допустимо: " + string.Join(", ", PatternBuildingTypes.Circular) + ".",
                RetryPolicy.Never);
        }
    }

    private static void ValidatePatternMirrorCommand(PatternMirrorCommand command)
    {
        var planeVerdict = PatternMirrorPlaneForm.Validate(command.Plane);
        if (planeVerdict != PatternMirrorPlaneFormVerdict.Ok)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                MirrorPlaneRefusalText(planeVerdict),
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["allowed_forms"] = PatternMirrorPlaneForm.AllowedForms,
                    ["form_verdict"] = planeVerdict.ToString(),
                });
        }

        if (command.Plane.PointMm is not null && command.Plane.NormalMm is not null)
        {
            try
            {
                _ = PlaneBasis.ThreePoints(command.Plane.PointMm, command.Plane.NormalMm);
            }
            catch (ArgumentException ex)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Точка и нормаль плоскости зеркала невыразимы: " + ex.Message +
                    " Допустимо: " + PatternMirrorPlaneForm.AllowedForms + ".",
                    RetryPolicy.Never);
            }
        }

        if (command.Mode == PatternMirrorMode.SelectedOperations && command.SourceRefs.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Отражение выбранных операций требует непустого списка source_refs: «зеркальный массив» " +
                "отражает выбранное, а не всё подряд.",
                RetryPolicy.Never);
        }

        if (!PatternBuildingTypes.ChooseBodies.Contains(command.ChooseBodiesType))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Тип действия над телами '{command.ChooseBodiesType}' не описан. Допустимо: " +
                string.Join(", ", PatternBuildingTypes.ChooseBodies) + ".",
                RetryPolicy.Never);
        }
    }

    /// <summary>The refusal when the API7 pattern factory fails after the plane was resolved.</summary>
    /// <remarks>INVARIANT: an auxiliary plane already built for the mirror is named by its live reference,
    /// and its creation moves the revision, so the client sees the model change in both the message and
    /// <c>details</c>. History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
    internal static (string Message, Dictionary<string, object?> Details) PatternCreationRefusal(
        string family,
        string? failure,
        IReadOnlyList<string> routeNotes,
        string? auxiliaryPlaneReference)
    {
        var details = new Dictionary<string, object?> { ["api7_failure"] = failure };
        if (routeNotes.Count > 0)
        {
            details["route_notes"] = routeNotes.ToArray();
        }

        var message = $"Массив не создан фабрикой API7 (семейство {family}): "
            + (failure ?? "причина не сообщена");
        if (auxiliaryPlaneReference is null)
        {
            return (message, details);
        }

        foreach (var pair in MirrorPlaneLeftDetails(auxiliaryPlaneReference)!)
        {
            details[pair.Key] = pair.Value;
        }

        message += MirrorPlaneLeftMessage(auxiliaryPlaneReference);
        return (message, details);
    }

    /// <summary>The message suffix that names an auxiliary plane left by a refused mirror.</summary>
    /// <remarks>History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
    private static string? MirrorPlaneLeftMessage(string? auxiliaryPlaneReference) =>
        auxiliaryPlaneReference is null
            ? null
            : " В модели осталась вспомогательная плоскость, построенная для зеркала: "
                + auxiliaryPlaneReference + " (ссылка пригодна для удаления или повторного использования).";

    /// <summary>The extra refusal fields for an auxiliary plane the mirror already built.</summary>
    /// <remarks>INVARIANT: a plane built for the mirror must be named on every refusal that follows it,
    /// not only when the factory returned null. History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
    private static Dictionary<string, object?>? MirrorPlaneLeftDetails(string? auxiliaryPlaneReference)
    {
        if (auxiliaryPlaneReference is null)
        {
            return null;
        }

        return new Dictionary<string, object?>
        {
            ["aux_plane_left_in_tree"] = true,
            ["aux_plane_ref"] = auxiliaryPlaneReference,
            ["aux_plane_note"] = "Вспомогательная плоскость симметрии построена до отказа зеркала и "
                + "не удалена: её можно удалить или использовать по этой ссылке.",
        };
    }

    /// <summary>The clear refusal for every inadmissible mirror-plane form.</summary>
    /// <remarks>Every message names the accepted forms, so "plane is missing" cannot be mistaken for an
    /// adapter limitation. History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
    private static string MirrorPlaneRefusalText(PatternMirrorPlaneFormVerdict verdict)
    {
        var allowed = " Допустимо ровно одно: " + PatternMirrorPlaneForm.AllowedForms + ".";
        return verdict switch
        {
            PatternMirrorPlaneFormVerdict.EmptyReference =>
                "plane_ref пуст: пустая строка не задаёт плоскость.",
            PatternMirrorPlaneFormVerdict.OffsetWithoutBase =>
                "offset_mm задан без base: смещение не задаёт плоскость само по себе.",
            PatternMirrorPlaneFormVerdict.PointWithoutNormal =>
                "point_mm задан без normal_mm: точка без нормали плоскость не задаёт.",
            PatternMirrorPlaneFormVerdict.NormalWithoutPoint =>
                "normal_mm задан без point_mm: нормаль без точки плоскость не задаёт.",
            PatternMirrorPlaneFormVerdict.NoForm =>
                "Плоскость зеркала не задана.",
            PatternMirrorPlaneFormVerdict.MoreThanOneForm =>
                "Плоскость зеркала задана несколькими способами: нужна ровно одна форма.",
            _ => "Форма плоскости зеркала не принята.",
        } + allowed;
    }

    /// <summary>Turn a mirror-plane form into the explicit API7 object <c>IMirrorPattern.Plane</c> takes.</summary>
    /// <remarks>DOC: <c>imirrorpattern_plane.html</c> types Plane as IModelObject and
    /// <c>ksmirrorcopydefinition_setplane.html</c> as a plane; a flat face becomes an auxiliary plane
    /// through the documented <c>IPlane3DByOffset.BasePlane</c> route (see <see cref="Api7AuxGeometry"/>).
    /// Point + normal uses the product's measured three-point plane route. History:
    /// docs/decisions/contracts.md#pattern-mirror-plane</remarks>
    private IModelObject ResolveMirrorPlane(
        DocumentEntry document,
        Api7Bridge bridge,
        IModelContainer container,
        PatternMirrorPlaneDto plane,
        List<string> notes,
        out string? createdPlaneReference)
    {
        createdPlaneReference = null;
        if (plane.PlaneRef is { Length: > 0 } reference)
        {
            return ResolveMirrorPlaneReference(
                document, bridge, container, reference, notes, out createdPlaneReference);
        }

        if (plane.Base is { } basePlane)
        {
            var entity = ResolvePlaneEntity(document, new PlaneRefDto
            {
                Base = basePlane,
                OffsetMm = plane.OffsetMm ?? 0d,
            });
            if (bridge.TransferTo7(entity) is not IModelObject model)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Плоскость симметрии не перенесена в API7 (" +
                    (bridge.BridgeFailure ?? "TransferInterface вернул null") +
                    ") — зеркальный массив не создавался.",
                    RetryPolicy.ReacquireContext,
                    partialEffects: true);
            }

            notes.Add($"Плоскость симметрии: base={basePlane.ToString().ToLowerInvariant()}, " +
                $"offset_mm={plane.OffsetMm ?? 0d}.");
            return model;
        }

        var created = Api7SolidPlane.TryCreateByPointNormal(
            container, plane.PointMm!, plane.NormalMm!, name: null);
        if (created.Plane is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Вспомогательная плоскость симметрии по точке и нормали не построена: " +
                (created.Failure ?? "причина не названа") + ". Зеркальный массив не создавался.",
                RetryPolicy.SameOperationId,
                partialEffects: true);
        }

        createdPlaneReference = References.RegisterLive(
            "plane", document.Id, document.Revision, created.Plane, ComIdentity.Of(created.Plane)).Id;
        notes.Add("Плоскость симметрии построена по точке и нормали как вспомогательная " +
            "(Planes3D.Add(o3d_plane3Points)).");
        return created.Plane;
    }

    /// <summary>A published <c>plane_ref</c>: an auxiliary plane as is, or a planar face turned into one.</summary>
    private IModelObject ResolveMirrorPlaneReference(
        DocumentEntry document,
        Api7Bridge bridge,
        IModelContainer container,
        string reference,
        List<string> notes,
        out string? createdPlaneReference)
    {
        createdPlaneReference = null;
        var stored = References.Require(reference, document.Id, document.Revision);
        if (stored.Payload is not { } payload)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{reference}' не несёт объекта: плоскость зеркала не из чего получить.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (stored.Kind == "plane")
        {
            if (ToModelObject7(bridge, payload) is not { } planeObject)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"Плоскость по ссылке '{reference}' не перенесена в API7 (" +
                    (bridge.BridgeFailure ?? "TransferInterface вернул null") +
                    "). Зеркальный массив не создавался.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            notes.Add($"Плоскость симметрии: вспомогательная плоскость по ссылке '{reference}'.");
            return planeObject;
        }

        if (stored.Kind == "face")
        {
            if (AsInterface<ksFaceDefinition>(payload) is not { } face)
            {
                throw new KompasContractException(
                    ErrorCodes.StaleReference,
                    $"Ссылка '{reference}' не несёт плоской грани: плоскость зеркала не из чего построить.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            if (SafeBool(() => face.IsPlanar()) is not true)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Грань '{reference}' не плоская: плоскость симметрии строится только по плоской "
                    + "грани. Допустимо: " + PatternMirrorPlaneForm.AllowedForms + ".",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["plane_ref"] = reference });
            }

            if (ToModelObject7(bridge, payload) is not { } faceModel)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"Грань по ссылке '{reference}' не перенесена в API7; плоскость зеркала не создавалась.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            if (container is not IAuxiliaryGeomContainer auxiliary || auxiliary.Planes3D is null)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "IAuxiliaryGeomContainer.Planes3D недостижима: плоскость по плоской грани не создавалась.",
                    RetryPolicy.ReacquireContext);
            }

            var (planeObject, failure) = Api7AuxGeometry.CreatePlaneByOffset(
                auxiliary.Planes3D, faceModel, 0d, direction: true, name: null);
            if (planeObject is null)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    "Вспомогательная плоскость симметрии по плоской грани не построена: " +
                    (failure ?? "причина не названа") + ". Зеркальный массив не создавался.",
                    RetryPolicy.SameOperationId,
                    partialEffects: true);
            }

            createdPlaneReference = References.RegisterLive(
                "plane", document.Id, document.Revision, planeObject, ComIdentity.Of(planeObject)).Id;
            notes.Add($"Плоскость симметрии: плоская грань '{reference}' преобразована во вспомогательную " +
                "плоскость (offset_mm=0).");
            return planeObject;
        }

        throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            $"plane_ref '{reference}' имеет вид '{stored.Kind}', а плоскость зеркала принимает только "
            + "plane: (вспомогательная плоскость) или face: (плоская грань). Допустимо ровно одно: "
            + PatternMirrorPlaneForm.AllowedForms + ".",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["plane_ref"] = reference,
                ["kind"] = stored.Kind,
                ["allowed_forms"] = PatternMirrorPlaneForm.AllowedForms,
            });
    }

    /// <summary>An already-API7 object is kept; an API5 object is transferred through the bridge.</summary>
    private static IModelObject? ToModelObject7(Api7Bridge bridge, object payload) =>
        payload as IModelObject ?? bridge.TransferTo7(payload) as IModelObject;

    /// <summary>Geometric copy is refused before COM.</summary>
    /// <remarks>Route B4 is measured at <c>GeometryPattern = false</c>. Documented by SDK page
    /// <c>ifeaturepattern_geometrypattern.html</c> and user help <c>48_3_3_geometricheskiy_massiv</c>,
    /// but its mode <c>SM-18.grid.operations.geometry</c> is NOT in the mandatory B4 scope, so <c>true</c>
    /// is a <c>CAPABILITY_UNAVAILABLE</c> refusal, not a silent write of an unmeasured number.</remarks>
    private static void RejectUnmeasuredGeometryPattern(bool geometryPattern, string what)
    {
        if (!geometryPattern)
        {
            return;
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"Геометрическое копирование ({what}) документировано, но в обязательный объём B4 не входит: " +
            "режим SM-18.grid.operations.geometry лежит вне очереди этапа. Признак не создавался — " +
            "вместо записи незмеренного числа вызов отвергнут до COM.",
            RetryPolicy.Never);
    }

    private static void RequireDistinctPoints(IReadOnlyList<double> p1, IReadOnlyList<double> p2, string what)
    {
        if (p1.Count != 3 || p2.Count != 3)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Точки {what} задаются тремя координатами каждая.",
                RetryPolicy.Never);
        }

        var same = Math.Abs(p1[0] - p2[0]) < 1e-9
            && Math.Abs(p1[1] - p2[1]) < 1e-9
            && Math.Abs(p1[2] - p2[2]) < 1e-9;
        if (same)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Точки {what} совпадают — ось вырождена. Отказ на вырожденной оси не был бы фактом " +
                "о массиве, поэтому он отсекается до COM.",
                RetryPolicy.Never);
        }
    }

    /// <summary>A number, or the "not read" wording instead of zero.</summary>
    private static string Num(int? value) =>
        value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "не прочитано";

    /// <summary>Allowed build-method words — from the enum pages, not by guess.</summary>
    private static class PatternBuildingTypes
    {
        /// <summary>ksLinearPatternBuildingTypeEnum, read from the interop constants assembly.</summary>
        public static readonly string[] Linear =
        {
            "save_all", "save_along_perimeter", "save_along_axially",
            "chess_order_by_axis1", "chess_order_by_axis2",
        };

        /// <summary>ksCircularPatternBuildingTypeEnum.</summary>
        public static readonly string[] Circular =
        {
            "save_all", "chess_order_by_axis1", "chess_order_by_axis2",
        };

        /// <summary>ksChooseBodiesType.</summary>
        public static readonly string[] ChooseBodies =
        {
            "new_body", "automatic", "manual", "all_bodies",
        };
    }
}

/// <summary>Cylindrical-face axis: the axis point in model coordinates, radius and height.</summary>
internal sealed record HoleAxis(double[] CenterMm, double Radius, double Height);

/// <summary>Hole-instance axis as the server returns it.</summary>
public sealed record PatternHoleDto(
    IReadOnlyList<double> CenterMm,
    double RadiusMm,
    double HeightMm);

/// <summary>Result of creating a pattern or mirror.</summary>
/// <param name="FeatureRef">Reference to the feature for later edit and read.</param>
/// <param name="Readout">Parameters READ from the model, not written ones.</param>
/// <param name="HoleAxes">Cylindrical-face axes — the named "per instance" proof.</param>
/// <param name="UnverifiedAspects">What exactly this run did NOT check, named.</param>
public sealed record PatternResult(
    ReferenceDto FeatureRef,
    string Family,
    PatternReadout Readout,
    int BodyCount,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    IReadOnlyList<PatternHoleDto> HoleAxes,
    IReadOnlyList<NamedCheck> Checks,
    IReadOnlyList<string> RouteNotes,
    IReadOnlyList<string> UnverifiedAspects)
{
    /// <summary>Body snapshots before/after: filled by the mirror, where "which body was touched" matters.</summary>
    public IReadOnlyList<string>? BodyRows { get; init; }

    /// <summary>Indexes of bodies touched neither by a source nor by the mirror.</summary>
    public IReadOnlyList<int>? UntouchedBodyIndexes { get; init; }

    /// <summary>Instance orientation READ BACK from the feature (circular only, null otherwise).</summary>
    public bool? SaveInitialOrientation { get; init; }

    /// <summary>True when the client omitted <c>save_initial_orientation</c> and the default was applied;
    /// null for families that have no such member.</summary>
    public bool? SaveInitialOrientationDefaulted { get; init; }

    /// <summary>Non-fatal findings the caller must not miss — a declared expectation that did not
    /// hold is the one this release publishes.</summary>
    public IReadOnlyList<string>? Warnings { get; init; }

    /// <summary>Top-level components of the assembly BEFORE a component pattern; null for every other
    /// family, where the number has no meaning.</summary>
    public int? ComponentsBefore { get; init; }

    /// <summary>Top-level components AFTER the pattern was built — the counted side of the proof
    /// «выросло ровно на count1*count2-1».</summary>
    public int? ComponentsAfter { get; init; }

    /// <summary>Instance origins READ from the model (<c>IPart7.Parts</c> + <c>GetSummMatrix</c>), in the
    /// order of the expected nodes. Null for families that have no component instances.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? InstanceOriginsMm { get; init; }

    /// <summary>Control points of a point-driven pattern, read back. Null for every other family.</summary>
    public int? DrivenPointCount { get; init; }

    /// <summary>References to the model points the tool created and left in the tree; null when
    /// no points were created (a sketch source) and for every other family.</summary>
    public IReadOnlyList<ReferenceDto>? DrivenPointRefs { get; init; }
}

/// <summary>Result of reading pattern parameters by a feature reference.</summary>
/// <param name="DeletedInstancesApplicable"><c>false</c> for a mirror pattern — a domain
/// inapplicability with a source, not an unclosed action. Also <c>false</c> for a component array, whose
/// instance gaps were never measured.</param>
/// <param name="InitialObjects">Sources of a COMPONENT array as component references; empty for every other
/// family.</param>
public sealed record PatternReadResult(
    string Family,
    int? PatternIndex,
    int? PatternCount,
    PatternReadout? Readout,
    bool DeletedInstancesApplicable,
    IReadOnlyList<string> Notes,
    IReadOnlyList<ReferenceDto>? InitialObjects = null)
{
    /// <summary>What the answer read: the named parameters check, its level, and whatever the read could
    /// not match. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}
