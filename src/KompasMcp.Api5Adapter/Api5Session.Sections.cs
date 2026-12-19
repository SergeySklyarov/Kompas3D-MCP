using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Contracts;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Api5Adapter;

/// <summary>Dynamic cross-sections of a model — block G11 (order <c>OMEGA_G11_SECTIONS</c>).</summary>
/// <remarks>DOC: <c>idynamiccrosssectionsmanager.html</c> — «Интерфейс является дополнительным к интерфейсу
/// документа IKompasDocument3D. Данный интерфейс можно получить с помощью метода IUnknown::QueryInterface»,
/// «Версия Компас v18.1»; <c>idynamiccrosssection_addstep.html</c>;
/// <c>idynamiccrosssectionstepparametersbyoffsetplane_offsetplane.html</c>.
/// INVARIANT: a section is confirmed by reading it back after <c>Update()</c>, never by the object the add
/// call returned. History: docs/decisions/sections.md#probe</remarks>
public sealed partial class Api5Session
{
    private const string SectionsRoute =
        "api7:QI(IKompasDocument3D → IDynamicCrossSectionsManager) → AddDynamicCrossSection → " +
        "AddStep(ksDCSTByOffsetPlane) → Parameters → QI(IDynamicCrossSectionStepParametersByOffsetPlane) → " +
        "OffsetPlane → QI(IPlane3DByOffset) → BasePlane/Offset → section.Update(); чтение — " +
        "DynamicCrossSectionsCount/DynamicCrossSection[i]/Step[j]/Parameters/OffsetPlane";

    /// <summary>Read the section mode and the sections of the document.</summary>
    public ListSectionsResult ListSections(ListSectionsCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var notes = new List<string>();
        var (_, manager) = RequireSections(document, notes);

        // INVARIANT: the manager was obtained (the read refuses otherwise), so the sections came out of
        // the live model; every section this read could not describe is named in the notes.
        // History: docs/decisions/contracts.md#read-verification
        var sections = ReadSections(manager, notes);
        return new ListSectionsResult(
            Bool(() => manager.DynamicCrossSectionModeOn),
            Int(() => manager.DynamicCrossSectionsCount) ?? 0,
            sections,
            SectionsRoute,
            notes)
        {
            Verification = ReadVerification.Build(
                "section_rows_read", true, $"секций {sections.Count}", notes),
        };
    }

    /// <summary>Create the first section of the document and write its steps.</summary>
    /// <remarks>MEASURED: <c>AddDynamicCrossSection()</c> answered null once a section already existed and
    /// after one was deleted, so this release creates the FIRST section only and names the limit.
    /// MEASURED: <c>IPlane3DByOffset.Update()</c> answered false while the written values were applied by
    /// <c>IDynamicCrossSection.Update()</c>, so confirmation is a re-read after the section update.
    /// History: docs/decisions/sections.md#probe</remarks>
    public CreateSectionResult CreateSection(CreateSectionCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        RequireRevision(document, command.ExpectedRevision);
        var notes = new List<string>();
        var (document7, manager) = RequireSections(document, notes);
        RefuseDismantledAssembly(document7, notes);
        var checks = new List<NamedCheck>();
        var unverified = new List<string>();
        var stepsWritten = new List<SectionStepWriteDto>();

        var before = Int(() => manager.DynamicCrossSectionsCount);
        checks.Add(new NamedCheck("sections_count_read_before", before is not null, before?.ToString(), Expected: "число сечений до записи прочитано"));

        IDynamicCrossSection? section;
        try
        {
            section = Ref(() => manager.AddDynamicCrossSection());
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "AddDynamicCrossSection() прервался: " + ex.Message,
                RetryPolicy.Never);
        }

        if (section is null)
        {
            // MEASURED: on a part with a written step the call answers null (also after the first section
            // was deleted); on an assembly a second section IS created. A section is never substituted.
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "AddDynamicCrossSection() не вернул IDynamicCrossSection. Измерено: на детали с уже " +
                "записанным шагом ядро отвечает пусто (и после удаления первого сечения тоже), на " +
                "сборке второе сечение создаётся. Причину отказа ядро не называет, поэтому сечение не " +
                "подставляется и не пересоздаётся молча.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["sections_count"] = before,
                    ["interface"] = "IDynamicCrossSectionsManager",
                });
        }

        if (command.FillCutPlanes is bool fill)
        {
            try
            {
                section.FillCutPlanes = fill;
            }
            catch (COMException ex)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Запись IDynamicCrossSection.FillCutPlanes прервалась: " + ex.Message,
                    RetryPolicy.AfterReconciliation,
                    partialEffects: true);
            }
        }

        foreach (var step in command.Steps ?? Array.Empty<SectionStepDto>())
        {
            WriteStep(document, section, step, checks, unverified, notes, stepsWritten);
        }

        var updated = Bool(() => section.Update());
        checks.Add(new NamedCheck("section_update_returned", updated == true, updated?.ToString(), Expected: "Update() вернул true"));
        if (updated != true)
        {
            unverified.Add("section_update_unconfirmed — section.Update() не подтвердил запись: " +
                           "сечение могло остаться без шага");
        }

        if (command.Mode is bool mode)
        {
            try
            {
                manager.DynamicCrossSectionModeOn = mode;
                checks.Add(new NamedCheck("mode_written", Bool(() => manager.DynamicCrossSectionModeOn) == mode, Expected: "режим динамических сечений прочитан обратно равным записанному"));
            }
            catch (COMException ex)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Запись IDynamicCrossSectionsManager.DynamicCrossSectionModeOn прервалась: " +
                    ex.Message + ". Сечение могло быть записано, режим — нет.",
                    RetryPolicy.AfterReconciliation,
                    partialEffects: true);
            }
        }

        document.Document3D.RebuildDocument();

        var after = Int(() => manager.DynamicCrossSectionsCount);
        var expectedCount = before is null ? (int?)null : before + 1;
        checks.Add(new NamedCheck("sections_count_after", SectionCreationRule.GrewByOne(before, after),
            after?.ToString(), expectedCount?.ToString(CultureInfo.InvariantCulture)));

        var rows = ReadSections(manager, notes);
        var expectedSteps = command.Steps?.Count ?? 0;
        var added = before is not null && before < rows.Count ? rows[before.Value] : null;
        var reason = SectionCreationRule.RefusalReason(before, after, WrittenOffsets(command.Steps),
            added?.Steps.Select(step => step.OffsetMm).ToArray() ?? Array.Empty<double?>());
        checks.Add(new NamedCheck("written_step_read_back",
            added is not null && added.StepsCount == expectedSteps && reason is null,
            added is null ? null : added.StepsCount.ToString(CultureInfo.InvariantCulture),
            expectedSteps.ToString(CultureInfo.InvariantCulture)));

        // INVARIANT: the model changed under the caller's revision, so the revision moves even when the
        // call is refused below; a refusal with a stale revision would send the caller into a loop.
        if (before is not null && after is not null && after != before)
        {
            BumpRevision(document, "model.create_section");
        }

        if (reason is not null)
        {
            throw SectionNotCreated(command, before, after, updated, rows, reason);
        }

        // LIMIT: a snapshot is a raster and the section is display only, so "the section is visible" is
        // measured by the acceptance group, not by this call.
        unverified.Add("section_visible_not_checked — видимость сечения на снимке проверяет приёмка " +
                       "(группа --sections-only), а не этот вызов");

        // INVARIANT: the answer never claims to know the CUT SIDE. The kernel publishes the offset
        // direction only, and both sides read back the same, so the side is named as unreadable and the
        // caller is pointed at the raster instead of being handed a value that looks like the side.
        // History: docs/decisions/sections.md#cut-side-not-published
        unverified.Add("section_cut_side_unread — сторона отсечения ответом НЕ читается: справка v24 " +
                       "публикует у шага только направление смещения плоскости " +
                       "(IPlane3DByOffset.Direction), а сторону меняет метод ReverseDirection(), у " +
                       "которого нет обратного чтения. Что сделал вызов, названо в steps_written; " +
                       "саму сторону различайте растром или геометрией");

        return new CreateSectionResult(
            Bool(() => manager.DynamicCrossSectionModeOn),
            before ?? 0,
            after ?? 0,
            rows,
            stepsWritten,
            new VerificationDto(VerificationLevel.StructureChecked, checks, unverified),
            notes);
    }

    /// <summary>Refuse BEFORE the write when the assembly is shown dismantled.</summary>
    /// <remarks>MEASURED: with the dismantle mode on, <c>AddDynamicCrossSection</c> returns an object and
    /// <c>Update()</c> answers FALSE while the counter stays 0, so the section never reaches the model;
    /// with the mode off the same call creates it. Number of parts, plane, offset, <c>mode</c>, fill and a
    /// snapshot before changed nothing, so the mode is the condition. DOC: the v24 pages
    /// <c>IDynamicCrossSectionsManager</c>, <c>IDynamicCrossSection</c> and <c>IDismantleParameters</c>
    /// state no such condition. LIMIT: a section of a dismantled assembly, and the mode is not switched
    /// off for the caller. History: docs/decisions/sections.md#assembly-section</remarks>
    private static void RefuseDismantledAssembly(IKompasDocument3D document7, List<string> notes)
    {
        if (document7 is not IAssemblyDocument assembly || Bool(() => assembly.DismantleMode) != true)
        {
            return;
        }

        notes.Add("assembly_dismantled — сечение сборки с включённым разнесённым видом не создаётся");
        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            "Сечение сборки с включённым разнесённым видом не создаётся: ядро отдаёт объект сечения, " +
            "но в модели его нет (счётчик сечений 0, section.Update() = FALSE). Измерено: при " +
            "выключенном режиме то же самое создаётся. Выключите разнесённый вид " +
            "(kompas_set_dismantle с mode=false) и повторите: сервер не выключает режим за вызывающего.",
            RetryPolicy.ReacquireContext,
            details: new Dictionary<string, object?>
            {
                ["reason"] = "assembly_section_with_dismantle_mode",
                ["dismantle_mode"] = true,
                ["measured_sections_count_after"] = 0,
            });
    }

    /// <summary>The offsets the call wrote, in step order: what the added row must read back.</summary>
    private static double[] WrittenOffsets(IReadOnlyList<SectionStepDto>? steps) =>
        (steps ?? Array.Empty<SectionStepDto>()).Select(step => step.Plane.OffsetMm).ToArray();

    /// <summary>Named refusal of a section the model did not keep. DOC: nothing in the v24 help states a
    /// condition under which <c>AddDynamicCrossSection</c> leaves the counter unchanged, so the refusal
    /// carries the measurement instead of a guessed cause.</summary>
    private static KompasContractException SectionNotCreated(
        CreateSectionCommand command,
        int? before,
        int? after,
        bool? updated,
        IReadOnlyList<SectionRowDto> rows,
        string reason)
    {
        var changed = before is not null && after is not null && after != before;
        var message = changed
            ? $"Сечение добавлено не полностью: счётчик сечений {before} → {after}, " +
              "записанный шаг обратно не читается. В модели могло остаться сечение без шага; удалить его " +
              "молча нельзя (Delete() не подтверждает себя), поэтому сверьте модель перед повтором."
            : $"Сечение НЕ создано: счётчик сечений до записи {before?.ToString() ?? "null"}, после записи " +
              $"{after?.ToString() ?? "null"}, section.Update() вернул {updated?.ToString() ?? "null"}. " +
              "Модель не изменилась.";

        return new KompasContractException(
            ErrorCodes.VerificationFailed,
            message,
            RetryPolicy.ReacquireContext,
            partialEffects: changed,
            details: new Dictionary<string, object?>
            {
                ["reason"] = SectionCreationRule.Detail(reason, before, after),
                ["sections_count_before"] = before,
                ["sections_count_after"] = after,
                ["section_update_returned"] = updated,
                ["step_kind"] = command.Steps is { Count: > 0 } ? "ksDCSTByOffsetPlane" : null,
                ["step_support"] = StepSupports(command),
                ["sections"] = rows,
            });
    }

    /// <summary>The support of each written step as text: the standard plane with its offset, or the
    /// reference. A refusal must say WHICH cut the model did not keep.</summary>
    private static string[] StepSupports(CreateSectionCommand command) =>
        (command.Steps ?? Array.Empty<SectionStepDto>())
        .Select(step => step.Plane.Base is { } standard
            ? "base:" + standard.ToString().ToLowerInvariant() + " offset " +
              step.Plane.OffsetMm.ToString("0.###", CultureInfo.InvariantCulture) + " mm"
            : "reference:" + step.Plane.Reference)
        .ToArray();

    /// <summary>Turn the section display mode on or off.</summary>
    public SetSectionModeResult SetSectionMode(SetSectionModeCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        RequireRevision(document, command.ExpectedRevision);
        var notes = new List<string>();
        var (_, manager) = RequireSections(document, notes);
        var checks = new List<NamedCheck>();

        try
        {
            manager.DynamicCrossSectionModeOn = command.Mode;
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Запись DynamicCrossSectionModeOn прервалась: " + ex.Message,
                RetryPolicy.Never);
        }

        var read = Bool(() => manager.DynamicCrossSectionModeOn);
        checks.Add(new NamedCheck("mode_read_back", read == command.Mode, read?.ToString(),
            command.Mode.ToString()));
        if (read != command.Mode)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Режим сечения записан как {command.Mode}, а читается обратно {read?.ToString() ?? "null"}: " +
                "запись не подтверждена.",
                RetryPolicy.Never);
        }

        BumpRevision(document, "model.set_section_mode");
        return new SetSectionModeResult(read.Value,
            new VerificationDto(VerificationLevel.StructureChecked, checks, Array.Empty<string>()),
            notes);
    }

    /// <summary>One step: the documented kind, then the plane handed out by the parameters, configured
    /// through <c>IPlane3DByOffset</c>. DOC: <c>idynamiccrosssectionstep_parameters.html</c> — the member
    /// is read only and typed <c>IKompasAPIObject</c>, so the concrete kind is reached by a cast.
    /// History: docs/decisions/sections.md#probe</summary>
    private void WriteStep(
        DocumentEntry document,
        IDynamicCrossSection section,
        SectionStepDto step,
        List<NamedCheck> checks,
        List<string> unverified,
        List<string> notes,
        List<SectionStepWriteDto> stepsWritten)
    {
        var created = Ref(() => section.AddStep(ksDynamicCrossSectionStepBuildingTypeEnum.ksDCSTByOffsetPlane));
        if (created is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "AddStep(ksDCSTByOffsetPlane) не вернул IDynamicCrossSectionStep: шаг не создан.",
                RetryPolicy.Never);
        }

        var parameters = Ref(() => created.Parameters);
        if (parameters is not IDynamicCrossSectionStepParametersByOffsetPlane byOffset)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Параметры шага не отвечают QI(IDynamicCrossSectionStepParametersByOffsetPlane): " +
                "маршрут шага смещённой плоскостью недоступен.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["interface"] = "IDynamicCrossSectionStepParametersByOffsetPlane",
                });
        }

        var plane = Ref(() => byOffset.OffsetPlane);
        if (plane is not IPlane3DByOffset planeByOffset)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "OffsetPlane шага не отвечает QI(IPlane3DByOffset): плоскость задать нечем.",
                RetryPolicy.Never);
        }

        var basePlane = RequireSectionPlane(document, step.Plane, notes);
        try
        {
            planeByOffset.BasePlane = basePlane;
            planeByOffset.Offset = step.Plane.OffsetMm;
            planeByOffset.Direction = true;
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Запись входов плоскости сечения прервалась: " + ex.Message +
                ". Сечение могло остаться без шага; удалите сечение перед повтором.",
                RetryPolicy.AfterReconciliation,
                partialEffects: true);
        }

        // INVARIANT: the written offset is compared with the one read back, not merely read. MEASURED
        // defect: the check passed on any value, so a step written at 25 mm and reading 0 mm was
        // reported as written.
        var offset = Double(() => planeByOffset.Offset);
        var offsetWritten = offset is not null && Math.Abs(offset.Value - step.Plane.OffsetMm) <= 1e-6;
        checks.Add(new NamedCheck("plane_offset_written", offsetWritten,
            offset?.ToString("0.###", CultureInfo.InvariantCulture),
            step.Plane.OffsetMm.ToString("0.###", CultureInfo.InvariantCulture)));
        if (!offsetWritten)
        {
            unverified.Add("plane_offset_unconfirmed — прочитанное смещение плоскости не совпало с " +
                           "записанным: шаг мог встать на другую плоскость");
        }

        // The side of the cut is changed by ReverseDirection() and NOTHING reads it back (see the
        // record's docs), so what this call did is recorded here, per step.
        bool? reversed = null;
        if (step.ReverseDirection == true)
        {
            reversed = Bool(() => byOffset.ReverseDirection());
            checks.Add(new NamedCheck("reverse_direction_returned", reversed == true, reversed?.ToString(), Expected: "ReverseDirection вернул true"));
            if (reversed != true)
            {
                unverified.Add("reverse_direction_unconfirmed — ReverseDirection() не подтвердил " +
                               "смену направления");
            }
        }

        stepsWritten.Add(new SectionStepWriteDto(stepsWritten.Count,
            step.ReverseDirection == true, reversed));

        notes.Add("step_written — вид шага ksDCSTByOffsetPlane, опора «" +
                  (step.Plane.Base?.ToString() ?? step.Plane.Reference ?? "?") + "», смещение " +
                  step.Plane.OffsetMm.ToString("0.###", CultureInfo.InvariantCulture) + " мм");
    }

    /// <summary>The plane of a step as an API7 object: a standard plane with an offset, or a reference to
    /// an existing plane — the same address a sketch support takes.</summary>
    /// <remarks>INVARIANT: <c>base</c> and <c>reference</c> together, or neither, are refused: an
    /// accepted-and-ignored field would read as a section on the wrong plane.
    /// History: docs/decisions/sections.md#contract</remarks>
    private IModelObject RequireSectionPlane(
        DocumentEntry document, PlaneRefDto plane, List<string> notes)
    {
        var hasReference = plane.Reference is { Length: > 0 };
        if (hasReference && plane.Base is not null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Заданы одновременно base и reference: опора сечения одна. Сервер не выбирает поле за " +
                "вызывающего.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["base"] = plane.Base?.ToString(),
                    ["reference"] = plane.Reference,
                });
        }

        if (!hasReference && plane.Base is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Опора сечения не задана: нужен либо base, либо reference.",
                RetryPolicy.Never);
        }

        if (hasReference)
        {
            if (Math.Abs(plane.OffsetMm) > 1e-9)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "offset_mm задан вместе с reference: смещение относится к базовой плоскости, а не к " +
                    "готовой ссылке. Сервер не игнорирует поле молча.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["reference"] = plane.Reference });
            }

            var stored = References.Require(plane.Reference!, document.Id, document.Revision);
            if (stored.Payload is not IModelObject model)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Ссылка «{plane.Reference}» не адресует плоскость: это {stored.Kind}.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["supported_kinds"] = new[] { "plane" } });
            }

            notes.Add("Опора сечения: плоскость по ссылке «" + plane.Reference + "»");
            return model;
        }

        var type = plane.Base switch
        {
            PlaneBase.Xz => ksObj3dTypeEnum.o3d_planeXOZ,
            PlaneBase.Yz => ksObj3dTypeEnum.o3d_planeYOZ,
            _ => ksObj3dTypeEnum.o3d_planeXOY,
        };

        // DOC: ksPart.GetDefaultEntity by o3d_planeXOY/XOZ/YOZ — MEASURED that IPlanes3D holds no
        // standard planes, so the support is taken by TYPE and never by searching the collection.
        var entity = Ref(() => document.PartNow().GetDefaultEntity((short)type));
        if (entity is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Стандартная плоскость «{plane.Base}» не получена: ksPart.GetDefaultEntity вернул пусто " +
                "для своего же типа — другая опора вместо неё не подставляется.",
                RetryPolicy.ReacquireContext);
        }

        var application = RequireApplication(document.ApplicationId).Application;
        if (Ref(() => application.TransferInterface(entity, 2, 0)) is not IModelObject transferred)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Стандартная плоскость «{plane.Base}» получена, но в API7 не переносится: опора не найдена.",
                RetryPolicy.ReacquireContext);
        }

        notes.Add("Опора сечения: стандартная плоскость «" + plane.Base + "» взята у ksPart.GetDefaultEntity " +
                  "по типу и перенесена в API7");
        return transferred;
    }

    /// <summary>The documented QI of the order: <c>IDynamicCrossSectionsManager</c> is an additional
    /// interface of <c>IKompasDocument3D</c> and is reached by a cast, nothing else. The same route serves
    /// a part and an assembly — measured on both.</summary>
    private (IKompasDocument3D Document7, IDynamicCrossSectionsManager Manager) RequireSections(
        DocumentEntry document, List<string> notes)
    {
        var application = RequireApplication(document.ApplicationId).Application;
        var document7 = Ref(() => application.TransferInterface(document.Document3D, 2, 0))
            as IKompasDocument3D;
        if (document7 is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Документ не перенесён в API7 как IKompasDocument3D: динамическое сечение недоступно.",
                RetryPolicy.Never);
        }

        if (document7 as IDynamicCrossSectionsManager is not { } manager)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Документ не отвечает QI(IDynamicCrossSectionsManager): динамическое сечение этим " +
                "выпуском КОМПАС не поддерживается.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["interface"] = "IDynamicCrossSectionsManager",
                    ["document_kind"] = document.Kind.ToString(),
                });
        }

        notes.Add("sections_interface_acquired — QI(IKompasDocument3D → IDynamicCrossSectionsManager) " +
                  "отвечает");
        return (document7, manager);
    }

    private List<SectionRowDto> ReadSections(IDynamicCrossSectionsManager manager, List<string> notes)
    {
        var rows = new List<SectionRowDto>();
        var count = Int(() => manager.DynamicCrossSectionsCount);
        if (count is null)
        {
            notes.Add("sections_count_unread — DynamicCrossSectionsCount не прочитан: сечения не перечислены");
            return rows;
        }

        for (var index = 0; index < count; index++)
        {
            var position = index;
            var section = Ref(() => manager.DynamicCrossSection[position]);
            if (section is null)
            {
                notes.Add($"section_unread — сечение {position} не прочитано");
                continue;
            }

            rows.Add(new SectionRowDto(
                position,
                Int(() => section.StepsCount) ?? 0,
                Bool(() => section.FillCutPlanes),
                ReadSteps(section, position, notes)));
        }

        return rows;
    }

    private List<SectionStepRowDto> ReadSteps(
        IDynamicCrossSection section, int sectionIndex, List<string> notes)
    {
        var rows = new List<SectionStepRowDto>();
        var count = Int(() => section.StepsCount) ?? 0;
        for (var index = 0; index < count; index++)
        {
            var position = index;
            var step = Ref(() => section.Step[position]);
            if (step is null)
            {
                notes.Add($"step_unread — шаг {position} сечения {sectionIndex} не прочитан");
                continue;
            }

            var kind = Text(() => step.BuildingType.ToString());
            var parameters = Ref(() => step.Parameters);
            var byOffset = parameters as IDynamicCrossSectionStepParametersByOffsetPlane;
            var plane = byOffset is null ? null : Ref(() => byOffset.OffsetPlane) as IPlane3DByOffset;
            rows.Add(new SectionStepRowDto(
                position,
                kind,
                byOffset is null ? null : Text(() => byOffset.PlaneBuildingType.ToString()),
                plane is null ? null : Text(() => plane.BasePlane?.Name),
                plane is null ? null : Double(() => plane.Offset),
                plane is null ? null : Bool(() => plane.Direction)));
        }

        return rows;
    }
}
