using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;

namespace KompasMcp.Api5Adapter;

/// <summary>Array of assembly components by sample (profile <c>part-ops-v1</c>, SM-22).</summary>
/// <remarks>ROUTE: <c>IModelContainer.FeaturePatterns.Add(o3d_derivPartArray=41)</c> →
/// <c>IDerivedPattern.MasterPattern</c> (a measured master: grid, circular or path component array) →
/// <c>AddInitialObjects</c> → <c>Update()</c>. MEASURED: the source component stays; each other master
/// exemplar gives one copy, while the base exemplar is the source itself; deleting the master removes
/// the derived array too. LIMIT: assembly only; nested components, a non-measured master and a source
/// that is itself a master instance are refused before model mutation.
/// History: docs/decisions/part-ops.md#derived-implemented</remarks>
public partial class Api5Session
{
    /// <summary>What one top-level component carries for the derived comparison.</summary>
    private sealed record DerivedComponent(IPart7 Part, double[]? Matrix, string? FileName);

    /// <summary>Top-level components of the assembly with their total matrices.</summary>
    private sealed record DerivedView(int? Count, List<DerivedComponent> Items, string? Unread);

    /// <summary>Array of assembly components by sample (SM-22).</summary>
    public PatternResult PatternDerived(PatternDerivedCommand command)
    {
        ValidatePatternDerived(command);
        var document = RequireComponentAssembly(command.DocumentId);
        var bridge = BridgeFor(document);
        var container = RequirePatternContainer(bridge, document);
        var top = RequireComponentPatternTop(document);

        var masterEntity = RequireDerivedMasterEntity(document, command.MasterPatternRef);
        var (masterIndex, masterReadout) = MatchPatternForEdit(container, masterEntity, command.MasterPatternRef);
        var liveMaster = PatternAt(container, masterIndex);
        RequireMeasuredDerivedMaster(masterReadout);

        var before = ReadDerivedComponents(top);
        var beforeView = ReadComponents(top);
        var (sources, _, sourcePlacements) = ResolveComponentSources(
            document, top, command.SourceRefs);
        var identityWarnings = new List<string>();
        var identityUnverified = RejectMasterInstanceSources(
            document, liveMaster, command.SourceRefs, before, identityWarnings);

        var (masterCount1, masterCount2) = Api7Pattern.ExemplarCounts(liveMaster);
        int? masterTotal = masterCount1 is int c1 && masterCount2 is int c2 ? c1 * c2 : null;
        var masterName = masterReadout.OwnerName;
        var masterStamp = masterReadout.UpdateStamp;
        var (expectedCopies, copyGap) = BuildDerivedExpectation(before, liveMaster, sourcePlacements, masterTotal);
        var patternsBefore = Api7Pattern.Count(container);

        ClearKompasResult(document);
        var (pattern, failure) = Api7Pattern.TryCreateDerived(
            container, (IModelObject)liveMaster, sources, command.OrientBySample);
        if (pattern is null || failure is not null)
        {
            throw DerivedPatternCreationFailure(
                document, container, top, pattern, failure, command, masterName,
                patternsBefore, beforeView.Count);
        }

        RebuildApi7AndSettle(container, document);
        BumpRevision(document, "pattern.derived");

        var readout = Api7Pattern.ReadPattern(pattern, PatternFilePolicy);
        var masterEntityAfter = string.IsNullOrEmpty(masterName)
            ? null
            : FindUniqueTreeEntity(document, masterName);
        readout = WithDerivedMasterReference(document, readout, masterEntityAfter);

        var afterView = ReadComponents(top);
        var after = ReadDerivedComponents(top);
        var patternName = SafeModelName(pattern);
        var patternEntity = FindUniqueTreeEntity(document, patternName);
        var reference = References.Register("feature", document.Id, document.Revision,
            patternEntity ?? (object?)pattern);
        RequireNoApi7FeatureError(document, pattern, reference.Id, "Массив по образцу");

        var masterBack = DerivedSafeObject(() => pattern.MasterPattern);
        var sameMaster = masterBack is not null
            && (ComIdentity.Of(masterBack) == ComIdentity.Of(liveMaster)
                || (masterBack is IFeaturePattern backPattern
                    && DerivedSafeString(() => backPattern.Owner?.Name) == masterName
                    && DerivedSafeInt(() => backPattern.Owner?.UpdateStamp) == masterStamp));
        var exemplars = Api7Pattern.ExemplarCounts(pattern);

        var checks = new List<NamedCheck>
        {
            new("derived_type",
                readout.Family == "derived" && readout.TypeName == nameof(ksObj3dTypeEnum.o3d_derivPartArray),
                Observed: $"семейство {readout.Family}, тип {readout.TypeName ?? "не прочитан"}",
                Expected: "o3d_derivPartArray (41), семейство derived"),
            new("copy_kind_read_back", readout.CopyKind == "components",
                Observed: readout.CopyKind ?? "не прочитано",
                Expected: "components (массив копирует компоненты сборки)"),
            new("derived_master_bound", sameMaster,
                Observed: masterBack is null
                    ? "MasterPattern = null"
                    : $"«{masterName ?? "?"}» (updateStamp {masterStamp?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан"})",
                Expected: $"тот же признак-мастер «{masterName ?? "?"}»"),
            new("initial_objects_bound", readout.InitialObjectCount is int bound && bound > 0,
                Observed: $"исходных объектов {readout.InitialObjectCount?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано"}",
                Expected: $"исходные компоненты привязаны (запрошено {command.SourceRefs.Count})"),
            new("exemplar_counts_read",
                exemplars.Item1 is not null && exemplars.Item2 is not null,
                Observed: $"экземпляров {DerivedNum(exemplars.Item1)}×{DerivedNum(exemplars.Item2)}",
                Expected: "GetExemplarsCounts отдал число экземпляров"),
        };
        if (readout.InitialObjectCount is int boundCount)
        {
            checks.Add(new NamedCheck(
                "initial_object_count",
                boundCount == command.SourceRefs.Count,
                Observed: boundCount.ToString(CultureInfo.InvariantCulture),
                Expected: command.SourceRefs.Count.ToString(CultureInfo.InvariantCulture)));
        }

        var requestedOrient = command.OrientBySample ?? false;
        checks.Add(new NamedCheck(
            "orient_by_sample_read_back",
            readout.OrientBySample == requestedOrient,
            Observed: readout.OrientBySample?.ToString() ?? "не прочитано",
            Expected: requestedOrient.ToString()));

        var unverified = new List<string>();
        if (readout.OrientBySample is null)
        {
            unverified.Add("orient_by_sample_not_read — запрошенное значение не прочитано с "
                + "IDerivedPattern.OrientBySample; равенство запросу не проверено");
        }
        if (identityUnverified)
        {
            unverified.Add("master_instance_identity_unverified — принадлежность исходника к экземплярам "
                + "мастера не проверена: владелец компонента (IFeature7.OwnerFeature) не прочитан или не "
                + "сопоставлен с IFeaturePattern.Exemplar, поэтому сверка мест копий не проводится");
        }

        if (masterTotal is not null && masterCount1 is not null && masterCount2 is not null)
        {
            checks.Add(new NamedCheck(
                "exemplar_counts",
                exemplars.Item1 == masterCount1 && exemplars.Item2 == masterCount2,
                Observed: $"{DerivedNum(exemplars.Item1)}×{DerivedNum(exemplars.Item2)}",
                Expected: $"{masterCount1}×{masterCount2} (как у мастера)"));
        }
        else
        {
            unverified.Add("master_exemplar_counts_not_read — счётчики мастера не прочитаны: "
                + "совпадение экземпляров производного с мастером не сверялось");
        }

        var growth = beforeView.Count is int beforeCount && afterView.Count is int afterCount
            ? afterCount - beforeCount
            : (int?)null;
        if (growth is int grown && masterTotal is int totalInstances)
        {
            var expectedGrowth = command.SourceRefs.Count * (totalInstances - 1);
            checks.Add(new NamedCheck(
                "component_count_growth",
                grown == expectedGrowth,
                Observed: $"компонентов {beforeView.Count}→{afterView.Count} (прирост {grown})",
                Expected: $"прирост ровно {expectedGrowth} = источников {command.SourceRefs.Count} × "
                    + $"(экземпляров мастера {totalInstances} - 1)"));
        }
        else
        {
            unverified.Add("component_count_growth_not_checked — число компонентов или экземпляров "
                + "мастера не прочитано");
        }

        IReadOnlyList<double[]> copyOrigins = expectedCopies.Count == 0
            ? Array.Empty<double[]>()
            : expectedCopies.Select(DerivedPatternProof.Origin).ToArray();
        if (!identityUnverified && copyGap is null && expectedCopies.Count > 0
            && beforeView.Unread is null && afterView.Unread is null)
        {
            var expectedOrigins = beforeView.Origins.Concat(copyOrigins).ToArray();
            var (matched, detail) = ComponentPatternProof.Match(afterView.Origins, expectedOrigins);
            checks.Add(new NamedCheck(
                "instance_origins", matched, Observed: detail,
                Expected: "начала всех компонентов совпадают с исходным составом и копиями по правилу "
                    + "мастера; ожидалось: " + string.Join(", ", expectedOrigins.Select(DerivedPatternProof.PointText))));
        }
        else
        {
            unverified.Add("instance_positions_not_compared — "
                + (copyGap ?? (beforeView.Unread ?? afterView.Unread)
                    ?? "ожидаемый набор начал не выведен"));
        }

        if (!identityUnverified && copyGap is null && expectedCopies.Count > 0
            && before.Items.All(item => item.Matrix is not null)
            && after.Items.All(item => item.Matrix is not null))
        {
            var expectedPoses = before.Items.Select(item => item.Matrix!).Concat(expectedCopies).ToArray();
            var measuredPoses = after.Items.Select(item => item.Matrix!).ToArray();
            var (posesMatched, posesDetail) = DerivedPatternProof.MatchPoses(measuredPoses, expectedPoses);
            checks.Add(new NamedCheck(
                "instance_orientations", posesMatched, Observed: posesDetail,
                Expected: "начала и оси всех компонентов совпадают с исходным составом и копиями по "
                    + "правилу мастера (оси сверяются в обоих режимах orient_by_sample)"));
        }
        else
        {
            unverified.Add("instance_orientations_not_compared — "
                + (copyGap ?? "матрицы компонентов не прочитаны полностью"));
        }

        var warnings = identityWarnings;
        if (copyGap is null && copyOrigins.Count > 0 && beforeView.Unread is null)
        {
            var coincidences = DerivedPatternProof.CountCoincidences(copyOrigins, beforeView.Origins);
            if (coincidences > 0)
            {
                warnings.Add("Копии массива по образцу совпали по положению с уже стоявшими компонентами: "
                    + coincidences.ToString(CultureInfo.InvariantCulture)
                    + ". Проверьте сборку на дубли: массив мог лечь поверх существующих компонентов.");
            }
        }

        unverified.Add("document_volume_not_compared — у массива КОМПОНЕНТОВ объём документа не "
            + "является проверкой: копии повторяют один и тот же объём");

        var instanceOrigins = copyGap is null && expectedCopies.Count > 0
            ? ComponentPatternProof.OrderedMatches(afterView.Origins, copyOrigins)
            : Array.Empty<double[]>();

        return new PatternResult(
            FeatureRef: ToDto(reference, "derived component pattern"),
            Family: "derived",
            Readout: readout,
            BodyCount: CountBodies(document),
            VolumeMm3: ReadVolume(document),
            BoundsMm: SafeBounds(document.PartNow()),
            HoleAxes: Array.Empty<PatternHoleDto>(),
            Checks: checks,
            RouteNotes: Array.Empty<string>(),
            UnverifiedAspects: unverified)
        {
            ComponentsBefore = beforeView.Count,
            ComponentsAfter = afterView.Count,
            InstanceOriginsMm = instanceOrigins,
            Warnings = warnings.Count > 0 ? warnings : null,
        };
    }

    /// <summary>Shape checks of the derived command that need no CAD call.</summary>
    internal static void ValidatePatternDerived(PatternDerivedCommand command)
    {
        if (command.SourceRefs.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Массив по образцу без исходных компонентов не собирается: список source_refs пуст. "
                + "Признак не создавался.",
                RetryPolicy.Never);
        }

        if (command.SourceRefs.Distinct(StringComparer.Ordinal).Count() != command.SourceRefs.Count)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "source_refs содержит повтор ссылки: один компонент нельзя копировать дважды в одном "
                + "вызове, иначе копии легли бы друг на друга. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["source_refs"] = command.SourceRefs.ToArray(),
                });
        }

        if (string.IsNullOrWhiteSpace(command.MasterPatternRef))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Не задана ссылка на мастер-массив (master_pattern_ref): массив по образцу без мастера "
                + "не строится. Признак не создавался.",
                RetryPolicy.Never);
        }
    }

    private ksEntity RequireDerivedMasterEntity(DocumentEntry document, string reference)
    {
        var stored = References.Require(reference, document.Id, document.Revision);
        var entity = stored.Payload as ksEntity
            ?? (stored.Payload as ksFeature)?.GetObject() as ksEntity;
        if (entity is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"master_pattern_ref «{reference}» указывает на {stored.Kind}, а не на признак: мастер "
                + "задаётся ссылкой feature: на массив компонентов. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        return entity;
    }

    private static void RequireMeasuredDerivedMaster(PatternReadout master)
    {
        if (!string.Equals(master.CopyKind, "components", StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Мастер «{master.OwnerName ?? "?"}» копирует {master.CopyKind ?? "неизвестно"}, а не "
                + "компоненты: массив по образцу копирует только компоненты сборки и принимает мастером "
                + "массив компонентов. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["master_owner"] = master.OwnerName,
                    ["copy_kind"] = master.CopyKind,
                });
        }

        var allowed = master.TypeName is nameof(ksObj3dTypeEnum.o3d_meshPartArray)
            or nameof(ksObj3dTypeEnum.o3d_circPartArray)
            or nameof(ksObj3dTypeEnum.o3d_curvePartArray);
        if (!allowed)
        {
            var code = master.TypeName == nameof(ksObj3dTypeEnum.o3d_derivPartArray)
                ? ErrorCodes.CapabilityUnavailable
                : ErrorCodes.InvalidArgument;
            throw new KompasContractException(
                code,
                $"Мастер «{master.OwnerName ?? "?"}» имеет тип {master.TypeName ?? "не прочитан"}: "
                + "принимаются только измеренные мастера — сетка компонентов (39), круговой (38) и "
                + "вдоль кривой (40). Другой производный массив мастером не подтвердился (Update=false), "
                + "а неизмеренный тип не входит в инструмент. Признак не создавался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["master_owner"] = master.OwnerName,
                    ["master_type"] = master.TypeName,
                    ["measured_master_types"] = new[] { "o3d_meshPartArray", "o3d_circPartArray", "o3d_curvePartArray" },
                });
        }
    }

    private List<DerivedComponent> DerivedTopComponents(IPart7 top, out int? count, out string? unread)
    {
        var items = new List<DerivedComponent>();
        count = null;
        unread = null;
        try
        {
            var parts = top.Parts;
            if (parts is null)
            {
                unread = "IPart7.Parts вернул null";
                return items;
            }

            count = parts.Count;
            var bad = 0;
            for (var index = 0; index < parts.Count; index++)
            {
                if (parts.get_Part(index) is not IPart7 child)
                {
                    bad++;
                    continue;
                }

                var matrix = SummMatrix7(top, child);
                if (matrix is null)
                {
                    bad++;
                }

                items.Add(new DerivedComponent(child, matrix, DerivedSafeString(() => child.FileName)));
            }

            if (bad > 0)
            {
                unread = $"у {bad} из {parts.Count} компонентов матрица или имя файла не прочитаны";
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            unread = "IPart7.Parts прервался: " + ex.GetType().Name + ": " + ex.Message;
        }

        return items;
    }

    private DerivedView ReadDerivedComponents(IPart7 top)
    {
        var items = DerivedTopComponents(top, out var count, out var unread);
        return new DerivedView(count, items, unread);
    }

    /// <summary>Reject a source that is a master exemplar or a proven instance of the master's source part.</summary>
    /// <remarks>INVARIANT: a same-file component is not refused by file name alone. Proven evidence: the
    /// initial object (<c>IsInitialObject</c>), file count equal to the master's instance count, or the
    /// component owner's <c>OwnerFeature</c> matching one of <c>IFeaturePattern.Exemplar</c>. If the owner
    /// cannot be matched, the component is accepted with a warning and placement comparison is marked
    /// unperformed. MEASURED: the kernel accepts a proven instance as a source and duplicates it.
    /// History: docs/decisions/part-ops.md#derived-implemented</remarks>
    private bool RejectMasterInstanceSources(
        DocumentEntry document, IFeaturePattern master, IReadOnlyList<string> sourceRefs,
        DerivedView before, List<string> warnings)
    {
        var initial = new List<DerivedComponent>();
        foreach (var item in before.Items)
        {
            if (item.Part is not IModelObject model)
            {
                continue;
            }

            if (DerivedSafeBool(() => master.IsInitialObject(model)))
            {
                initial.Add(item);
            }
        }

        if (initial.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Исходные объекты мастера не прочитаны через IFeaturePattern.IsInitialObject: нельзя "
                + "проверить, не является ли исходник экземпляром мастера. Признак не создавался.",
                RetryPolicy.Never);
        }

        var initialFiles = initial
            .Select(item => DerivedNormalisePath(item.FileName))
            .Where(file => !string.IsNullOrEmpty(file))
            .ToArray();
        var (exemplarIds, exemplarNames, masterTotal, exemplarsComplete) =
            ReadMasterExemplarIdentities(master);
        var identityUnverified = false;
        foreach (var reference in sourceRefs)
        {
            var stored = References.Require(reference, document.Id, document.Revision);
            if (stored.Payload is not ComponentPayload payload || payload.Part7 is not { } part)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Источник массива по образцу — ссылка КОМПОНЕНТА, а «{reference}» адресует "
                    + $"{stored.Kind}. Признак не создавался.",
                    RetryPolicy.Never);
            }

            var model = part as IModelObject;
            if (model is not null && DerivedSafeBool(() => master.IsInitialObject(model)))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Исходник «{reference}» сам является исходным объектом мастера: копии легли бы "
                    + "поверх его экземпляров. Выберите другой компонент; признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["master_owner"] = SafeModelName(master) });
            }

            var sourceFile = DerivedNormalisePath(DerivedSafeString(() => part.FileName));
            if (string.IsNullOrEmpty(sourceFile)
                || !initialFiles.Any(file => string.Equals(file, sourceFile, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var sameFileCount = before.Items.Count(item =>
                string.Equals(DerivedNormalisePath(item.FileName), sourceFile, StringComparison.OrdinalIgnoreCase));
            var ownerFeature = DerivedSafeFeature(() => part.Owner?.OwnerFeature);
            var ownerId = ownerFeature is null ? null : ComIdentity.Of(ownerFeature);
            var ownerName = DerivedSafeString(() => ownerFeature?.Name);
            var ownerKnown = ownerFeature is not null;
            var member = (ownerId is not null && exemplarIds.Contains(ownerId))
                         || (ownerName is not null && exemplarNames.Contains(ownerName));
            var decision = DecideDerivedSource(
                isInitial: false, sameFile: true, sameFileCount, masterTotal,
                ownerKnown, member, exemplarsComplete);
            if (decision == DerivedSourceDecision.AllSameFile && masterTotal is int totalInstances)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Исходник «{reference}» — компонент той же модели, что у исходника мастера "
                    + $"({sourceFile}): компонентов этой модели {sameFileCount}, а экземпляров мастера "
                    + $"{totalInstances} — все они экземпляры мастера, копии легли бы поверх уже стоящих. "
                    + "Выберите другой компонент; признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["master_owner"] = SafeModelName(master),
                        ["source_file"] = sourceFile,
                        ["same_file_components"] = sameFileCount,
                        ["master_instances"] = totalInstances,
                    });
            }

            if (decision == DerivedSourceDecision.MasterInstance)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Исходник «{reference}» — экземпляр мастера: владелец компонента "
                    + $"(IFeature7.OwnerFeature «{ownerName ?? "?"}») совпал с IFeaturePattern.Exemplar. "
                    + "Копии легли бы поверх уже стоящих экземпляров. Выберите другой компонент; "
                    + "признак не создавался.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["master_owner"] = SafeModelName(master),
                        ["source_file"] = sourceFile,
                        ["owner_feature"] = ownerName,
                    });
            }

            if (decision == DerivedSourceDecision.Unverified)
            {
                identityUnverified = true;
                warnings.Add("Исходник из той же модели, что мастер, но принадлежность к экземплярам "
                    + "мастера не проверена: владелец компонента не прочитан или не сопоставлен с "
                    + "IFeaturePattern.Exemplar. Копии могли лечь поверх уже стоящих экземпляров; "
                    + "проверьте сборку на дубли.");
            }
        }

        return identityUnverified;
    }

    /// <summary>Identity and names of the master's exemplars, plus its total instance count.</summary>
    private (HashSet<string> Ids, HashSet<string> Names, int? Total, bool Complete)
        ReadMasterExemplarIdentities(IFeaturePattern master)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!DerivedSafeCounts(master, out var count1, out var count2))
        {
            return (ids, names, null, false);
        }

        var total = count1 * count2;
        if (total <= 0)
        {
            return (ids, names, null, false);
        }

        if (total > 4096)
        {
            return (ids, names, total, false);
        }

        var complete = true;
        for (var first = 1; first <= count1; first++)
        {
            for (var second = 1; second <= count2; second++)
            {
                var exemplar = DerivedSafeObject(() => master.Exemplar[first, second]);
                if (exemplar is null)
                {
                    complete = false;
                    continue;
                }

                if (ComIdentity.Of(exemplar) is { } id)
                {
                    ids.Add(id);
                }
                else
                {
                    complete = false;
                }

                if (DerivedSafeString(() => exemplar.Name) is { } name)
                {
                    names.Add(name);
                }
            }
        }

        return (ids, names, total, complete);
    }

    private static bool DerivedSafeCounts(IFeaturePattern pattern, out int count1, out int count2)
    {
        count1 = 0;
        count2 = 0;
        try
        {
            return pattern.GetExemplarsCounts(out count1, out count2);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    /// <summary>Expected copy poses from the master's measured placement rule, or the named gap.</summary>
    private (IReadOnlyList<double[]> Copies, string? Gap) BuildDerivedExpectation(
        DerivedView before, IFeaturePattern master, IReadOnlyList<double[]?> sourcePlacements, int? masterTotal)
    {
        if (masterTotal is not int total)
        {
            return (Array.Empty<double[]>(), "счётчики мастера не прочитаны");
        }

        var initial = new List<DerivedComponent>();
        foreach (var item in before.Items)
        {
            if (item.Part is IModelObject model && DerivedSafeBool(() => master.IsInitialObject(model)))
            {
                initial.Add(item);
            }
        }

        if (initial.Count != 1)
        {
            return (Array.Empty<double[]>(),
                $"у мастера {initial.Count} исходных объектов: правило размещения измерено для одного");
        }

        var baseItem = initial[0];
        if (baseItem.Matrix is null)
        {
            return (Array.Empty<double[]>(), "матрица базового экземпляра мастера не прочитана");
        }

        var baseFile = DerivedNormalisePath(baseItem.FileName);
        if (string.IsNullOrEmpty(baseFile))
        {
            return (Array.Empty<double[]>(), "имя файла исходной детали мастера не прочитано");
        }

        var (exemplarIds, exemplarNames, _, exemplarsComplete) = ReadMasterExemplarIdentities(master);
        var masterPoses = before.Items
            .Where(item => string.Equals(DerivedNormalisePath(item.FileName), baseFile, StringComparison.OrdinalIgnoreCase))
            .Where(item => !exemplarsComplete || ReferenceEquals(item, baseItem)
                           || HasMasterInstanceOwner(item, exemplarIds, exemplarNames))
            .Select(item => item.Matrix)
            .ToList();
        if (masterPoses.Any(pose => pose is null))
        {
            return (Array.Empty<double[]>(), "матрица одного из экземпляров мастера не прочитана");
        }

        if (sourcePlacements.Any(pose => pose is null))
        {
            return (Array.Empty<double[]>(), "матрица одного из исходных компонентов не прочитана");
        }

        return DerivedPatternProof.Copies(
            sourcePlacements.Select(pose => pose!).ToArray(),
            baseItem.Matrix,
            masterPoses.Select(pose => pose!).ToArray(),
            total);
    }

    /// <summary>Refusal after the derived feature was created, with everything it left named.</summary>
    private KompasContractException DerivedPatternCreationFailure(
        DocumentEntry document,
        IModelContainer container,
        IPart7 top,
        IDerivedPattern? pattern,
        string? failure,
        PatternDerivedCommand command,
        string? masterName,
        int? patternsBefore,
        int? componentsBefore)
    {
        var patternName = SafeModelName(pattern);
        var patternCountAfter = pattern is null ? null : Api7Pattern.Count(container);
        bool? patternLeft = pattern is null ? false : null;
        string? featureRef = null;
        if (pattern is not null)
        {
            SettleAfterMutation(document);
            BumpRevision(document, "pattern.derived.failure");
            var entity = FindUniqueTreeEntity(document, patternName);
            if (patternsBefore is int before && patternCountAfter is int afterCount)
            {
                patternLeft = afterCount > before;
            }
            else if (entity is not null)
            {
                patternLeft = true;
            }

            if (patternLeft != false)
            {
                var reference = References.Register("feature", document.Id, document.Revision,
                    entity ?? (object)pattern);
                featureRef = reference.Id;
            }
        }

        var componentsAfter = ReadComponents(top);
        var partialEffects = patternLeft != false;
        var snapshot = new Dictionary<string, object?>
        {
            ["code"] = "derived_pattern_not_built",
            ["api7_failure"] = failure,
            ["master_pattern_owner"] = masterName,
            ["source_refs"] = command.SourceRefs.Count,
            ["pattern_owner"] = patternName,
            ["pattern_count_before"] = patternsBefore,
            ["pattern_count_after"] = patternCountAfter,
            ["pattern_left_in_tree"] = patternLeft,
            ["components_before"] = componentsBefore,
            ["components_after"] = componentsAfter.Count,
            ["partial_effects"] = partialEffects,
        };
        if (featureRef is not null)
        {
            snapshot["feature_ref"] = featureRef;
        }

        AddKompasFailure(snapshot, ReadKompasFailure(document));
        var stateText = pattern is null
            ? ". Признак не создавался."
            : patternLeft == true
                ? ". Признак остался в дереве: feature_ref " + featureRef
                  + "; удалите его и повторите вызов."
                : patternLeft == false
                    ? ". Признак в дереве не остался: число признаков до/после "
                      + (patternsBefore?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано")
                      + "→" + (patternCountAfter?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано") + "."
                    : ". Число признаков в дереве не прочитано (до/после "
                      + (patternsBefore?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано")
                      + "→" + (patternCountAfter?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано")
                      + "): признак мог остаться; сверьте дерево"
                      + (featureRef is not null ? " — feature_ref " + featureRef + " зарегистрирована." : ".");
        return new KompasContractException(
            ErrorCodes.GeometryFailed,
            "Массив компонентов по образцу не построен: " + (failure ?? "фабрика не отдала объект") + stateText,
            RetryPolicy.ReacquireContext,
            partialEffects: partialEffects,
            details: new Dictionary<string, object?> { ["failure_snapshot"] = snapshot });
    }

    private PatternReadout WithDerivedMasterReference(
        DocumentEntry document, PatternReadout readout, ksEntity? knownEntity)
    {
        if (readout.Family != "derived" || string.IsNullOrEmpty(readout.DerivedMasterName))
        {
            return readout;
        }

        var entity = knownEntity ?? FindUniqueTreeEntity(document, readout.DerivedMasterName);
        if (entity is null)
        {
            return readout;
        }

        var reference = References.RegisterLive("feature", document.Id, document.Revision, entity,
            ComIdentity.Of(entity));
        return readout with { DerivedMasterFeatureRef = reference.Id };
    }

    private static string? DerivedNormalisePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.PathTooLongException)
        {
            return path;
        }
    }

    private static string? DerivedSafeString(Func<string?> read)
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

    private static int? DerivedSafeInt(Func<int?> read)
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

    private static bool DerivedSafeBool(Func<bool> read)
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

    /// <summary>Boolean read that keeps "not read" apart from false.</summary>
    /// <remarks>INVARIANT: an unread flag is null, never false — a check that compared false would pass
    /// on an unreadable member. History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
    internal static bool? DerivedSafeNullableBool(Func<bool> read)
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

    private static IModelObject? DerivedSafeObject(Func<IModelObject?> read)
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

    private static IFeature7? DerivedSafeFeature(Func<IFeature7?> read)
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

    /// <summary>The source-component decision for the derived pattern, pure for tests.</summary>
    internal enum DerivedSourceDecision
    {
        Accept,
        InitialObject,
        AllSameFile,
        MasterInstance,
        Unverified,
    }

    /// <summary>Decide whether a candidate source is proven a master instance or accepted with a warning.</summary>
    /// <remarks>INVARIANT: same file alone is not proof. Proof is the initial object, the exact same-file count,
    /// or the owner feature matching an exemplar; an unread owner accepts with a warning.
    /// History: docs/decisions/part-ops.md#derived-implemented</remarks>
    internal static DerivedSourceDecision DecideDerivedSource(
        bool isInitial, bool sameFile, int sameFileCount, int? masterTotal,
        bool ownerKnown, bool ownerMatches, bool exemplarsComplete)
    {
        if (isInitial)
        {
            return DerivedSourceDecision.InitialObject;
        }

        if (!sameFile)
        {
            return DerivedSourceDecision.Accept;
        }

        if (masterTotal is int total && sameFileCount == total)
        {
            return DerivedSourceDecision.AllSameFile;
        }

        if (ownerMatches)
        {
            return DerivedSourceDecision.MasterInstance;
        }

        return !ownerKnown || !exemplarsComplete
            ? DerivedSourceDecision.Unverified
            : DerivedSourceDecision.Accept;
    }

    /// <summary>Whether the component's owner feature is one of the master's own exemplars.</summary>
    private static bool HasMasterInstanceOwner(
        DerivedComponent item, IReadOnlySet<string> exemplarIds, IReadOnlySet<string> exemplarNames)
    {
        if (item.Part is not IPart7 part)
        {
            return false;
        }

        var ownerFeature = DerivedSafeFeature(() => part.Owner?.OwnerFeature);
        var ownerId = ownerFeature is null ? null : ComIdentity.Of(ownerFeature);
        var ownerName = DerivedSafeString(() => ownerFeature?.Name);
        return (ownerId is not null && exemplarIds.Contains(ownerId))
               || (ownerName is not null && exemplarNames.Contains(ownerName));
    }

    private static string DerivedNum(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано";
}
