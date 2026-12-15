using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Domain.Drawings;
using KompasMcp.Domain.References;

namespace KompasMcp.Api5Adapter;

/// <summary>Associative sections of a model on a drawing: a cut line on a base view plus a
/// <c>vt_Section</c> view built from it.</summary>
/// <remarks>MEASURED: <c>Section = false</c> is the CUT and <c>true</c> the plain section, honoured only
/// when the view is first built. INVARIANT: every call here is TYPED — through <c>IDispatch</c> the same
/// members accept the write and do not apply it. <c>IHatchParam</c> is an ADDITIONAL interface of
/// <c>IAssociationView</c>, not a property.
/// History: docs/decisions/drawings.md#section-route</remarks>
public sealed partial class Api5Session
{
    public CreateSectionViewResult CreateSectionView(CreateSectionViewCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);

        if (!SectionKinds.Published(command.Kind))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Вид изображения '{command.Kind}' не документирован: опубликованы cut (разрез) и "
                + "section (сечение).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = command.Kind,
                    ["supported_kinds"] = new[] { SectionKinds.CutWord, SectionKinds.SectionWord },
                });
        }

        var sectionValue = SectionKinds.IsSection(command.Kind)!.Value;

        if (command.Letter is not null)
        {
            // icutline_text.html publishes Text as READ-ONLY («только чтение»), so a caller's letter
            // cannot be written through the documented member. Refused by name rather than ignored.
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Задать букву разреза нельзя: справка v24 (icutline_text.html) объявляет ICutLine.Text "
                + "свойством только для чтения. Оставьте letter пустым - КОМПАС присвоит букву сам "
                + "(icutline_autosorted.html).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["letter"] = command.Letter });
        }

        var mode = ParseMode(command.Mode);
        var hasModel = command.TraceModel is { Count: > 0 };
        var hasView = command.TraceView is { Count: > 0 };
        if (hasModel == hasView)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Трасса задаётся РОВНО в одной системе координат: либо trace_model (мм модели), либо "
                + "trace_view (мм вида). Получены обе или ни одной.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["trace_model_points"] = command.TraceModel?.Count,
                    ["trace_view_points"] = command.TraceView?.Count,
                });
        }

        if (command.Look is not null && command.LookVector is not null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Сторона стрелок задаётся либо словом look (left/right), либо вектором look_vector: "
                + "не оба сразу.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["look"] = command.Look });
        }

        var drawing7 = RequireDrawing7(document);
        var views = Api7Views.Of(drawing7)
            ?? throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» не отдал коллекцию видов (Views = null).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });

        var baseView = ResolveView(document, command.BaseViewRef);
        try
        {
            return CreateSectionViewCore(document, command, mode, sectionValue, views, baseView);
        }
        finally
        {
            // The RCW came from ResolveView's own collection read; the registry holds only its address.
            ComApartment.Release(baseView);
        }
    }

    private CreateSectionViewResult CreateSectionViewCore(
        DocumentEntry document,
        CreateSectionViewCommand command,
        SectionMode mode,
        bool sectionValue,
        IViews views,
        IView baseView)
    {
        var baseType = SafeViewType(() => baseView.ViewType);
        if (baseType == "vt_Section")
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Опорным видом назван сам вид-разрез: линия разреза строится на ассоциативном виде "
                + "модели, а не на разрезе.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["base_view_ref"] = command.BaseViewRef });
        }

        if (baseView is not IAssociationView association)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Вид «{command.BaseViewRef}» имеет тип {baseType ?? "не прочитан"} и не является "
                + "ассоциативным: разрезу нужен вид, связанный с моделью-источником.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["base_view_ref"] = command.BaseViewRef,
                    ["view_type"] = baseType,
                });
        }

        if (baseView is not ISymbols2DContainer symbols)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Опорный вид не отдал ISymbols2DContainer: документированного контейнера линий "
                + "разреза у него нет.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["base_view_ref"] = command.BaseViewRef });
        }

        var points = TracePoints(association, command);

        // INVARIANT: a trace that breaks the rule is refused BEFORE the document is touched, so a wrong
        // request cannot leave a half-built view behind.
        var problems = SectionTrace.Problems(mode, points);
        if (problems.Count > 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Трасса разреза недопустима: " + string.Join("; ", problems) + ".",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["mode"] = command.Mode,
                    ["trace_points"] = points.Count / 2,
                    ["problems"] = problems,
                    ["partial_effects"] = false,
                });
        }

        var lookLeft = ResolveLook(command, points, out var lookNote);

        ICutLine line;
        try
        {
            line = symbols.CutLines.Add();
            line.Points = points.ToArray();
            line.ArrowPos = SectionTrace.ArrowPos(lookLeft);
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Линия разреза не создана: {ex.Message}. В документе ничего не изменено.",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult,
                details: new Dictionary<string, object?> { ["stage"] = "cut_line" });
        }

        var lineUpdated = ((IDrawingObject)line).Update();
        if (!lineUpdated)
        {
            // The measured failure mode of a trace the kernel will not take: the write is accepted, the
            // read-back is empty and Update answers false. Nothing else has been created yet.
            TryDelete(line);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Ключевое перестроение линии разреза (IDrawingObject.Update) вернуло false: линия не "
                + "построена, вид-разрез не создавался. Документ не изменён.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["stage"] = "cut_line_update",
                    ["trace_points"] = points.Count / 2,
                    ["partial_effects"] = false,
                });
        }

        IView view;
        try
        {
            view = views.Add(LtViewType.vt_Section);
            var added = (IAssociationView)view;
            added.BaseObject = line;
            // INVARIANT: the kind goes in BEFORE the first Update — after it the kernel ignores the write.
            added.Section = sectionValue;
            if (command.ProjectionLink is bool linked)
            {
                added.ProjectionLink = linked;
            }

            if (command.Scale is double scale)
            {
                view.Scale = scale;
            }

            view.X = command.X;
            view.Y = command.Y;
        }
        catch (COMException ex)
        {
            TryDelete(line);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Вид-разрез не создан: {ex.Message}. Линия разреза удалена, документ не изменён.",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult,
                details: new Dictionary<string, object?> { ["stage"] = "section_view" });
        }

        var viewUpdated = ((IDrawingObject)view).Update();
        var section = ReadSection(document, view, line, mode);
        if (!SectionTrace.Built(section.ObjectCount))
        {
            // The kernel drew nothing: the trace missed the body. Rolled back, and the client is told
            // exactly what was removed, because a silent empty view looks like a success.
            var rolledBack = TryDelete(view) && TryDelete(line);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                (sectionValue ? "Сечение" : "Разрез")
                + " построен пустым (ObjectCount = 0): трасса не пересекает тело либо опорный вид не связан с моделью. "
                + (rolledBack
                    ? "Созданные объекты удалены, документ не изменён."
                    : "Удалить созданные объекты не удалось - проверьте вид и линию в чертеже вручную."),
                RetryPolicy.SameOperationId,
                partialEffects: !rolledBack,
                details: new Dictionary<string, object?>
                {
                    ["stage"] = "section_view_update",
                    ["update_returned"] = viewUpdated,
                    ["object_count"] = section.ObjectCount,
                    ["rolled_back"] = rolledBack,
                    ["view_ref"] = rolledBack ? null : section.ViewRef,
                    ["cut_line_ref"] = rolledBack ? null : section.CutLineRef,
                    ["revision_after"] = document.Revision,
                });
        }

        BumpRevision(document, "drawing.create_section_view");

        var checks = new List<NamedCheck>
        {
            new("cut_line_updated", lineUpdated, lineUpdated.ToString(), "true"),
            new("view_updated", true,
                Observed: $"неприменима: IDrawingObject.Update() вернул {viewUpdated}; разрез "
                          + "подтверждается числом объектов и перечитанной трассой",
                Expected: "—"),
            new("objects_drawn", SectionTrace.Built(section.ObjectCount),
                section.ObjectCount?.ToString(CultureInfo.InvariantCulture), "> 0"),
            new("trace_re_read", section.TraceView is { Count: > 0 },
                (section.TraceView?.Count ?? 0).ToString(CultureInfo.InvariantCulture), "> 0"),
            new("section_value", section.Section == sectionValue,
                section.Section?.ToString(), sectionValue.ToString()),
        };

        var unverified = new List<string>
        {
            "section_geometry_not_checked — разрез подтверждён числом объектов, обозначением и "
            + "штриховкой; контур по выгрузке не сверялся",
        };
        if (lookNote is not null)
        {
            unverified.Add(lookNote);
        }

        if (section.HatchStep is null)
        {
            unverified.Add("hatch_not_read — параметры штриховки не прочитаны (IHatchParam)");
        }

        var placement = CheckViewsWithinSheet(
            document,
            new[] { (ViewLabel(SafeString(() => view.Name), SafeInt(() => view.Number)),
                ReadViewGabarit(document, view)) });
        if (placement.Check is not null)
        {
            checks.Add(placement.Check);
        }

        unverified.AddRange(placement.Notes);

        var verification = new VerificationDto(
            VerificationLevel.StructureChecked,
            checks,
            unverified);

        return new CreateSectionViewResult(section, verification);
    }

    public GetSectionViewResult GetSectionView(GetSectionViewCommand command)
    {
        var document = RequireDrawingKind(command.DocumentId);
        var view = ResolveView(document, command.ViewRef);
        try
        {
            var type = SafeViewType(() => view.ViewType);
            if (type != "vt_Section")
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Вид «{command.ViewRef}» имеет тип {type ?? "не прочитан"}: это не вид-разрез. "
                    + "Разрез читается по ссылке на вид, построенный kompas_create_section_view.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view_ref"] = command.ViewRef,
                        ["view_type"] = type,
                    });
            }

            var section = ReadSection(document, view, line: null, mode: null);
            var checks = new List<NamedCheck>
            {
                new("view_is_section", true, "vt_Section", "vt_Section"),
                new("trace_re_read", section.TraceView is { Count: > 0 },
                    (section.TraceView?.Count ?? 0).ToString(CultureInfo.InvariantCulture), "> 0"),
                new("objects_drawn", SectionTrace.Built(section.ObjectCount),
                    section.ObjectCount?.ToString(CultureInfo.InvariantCulture), "> 0"),
            };
            var placement = CheckViewsWithinSheet(
                document,
                new[] { (ViewLabel(SafeString(() => view.Name), SafeInt(() => view.Number)),
                    ReadViewGabarit(document, view)) });
            if (placement.Check is not null)
            {
                checks.Add(placement.Check);
            }

            var unverified = new List<string>
            {
                "section_geometry_not_checked — контур разреза по выгрузке не сверяется",
            };
            unverified.AddRange(placement.Notes);

            var verification = new VerificationDto(
                section.TraceView is { Count: > 0 }
                    ? VerificationLevel.StructureChecked
                    : VerificationLevel.CallReturned,
                checks,
                unverified);
            return new GetSectionViewResult(section, verification);
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    public DeleteSectionViewResult DeleteSectionView(DeleteSectionViewCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        var drawing7 = RequireDrawing7(document);
        var views = Api7Views.Of(drawing7)
            ?? throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» не отдал коллекцию видов (Views = null).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });

        var view = ResolveView(document, command.ViewRef);
        try
        {
            var type = SafeViewType(() => view.ViewType);
            if (type != "vt_Section")
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Вид «{command.ViewRef}» имеет тип {type ?? "не прочитан"}: удаление разреза к нему "
                    + "не применимо. Другие виды удаляются своими средствами.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view_ref"] = command.ViewRef,
                        ["view_type"] = type,
                    });
            }

            var line = SafeObject(() => (view as IAssociationView)?.BaseObject) as ICutLine;
            var viewsBefore = SafeInt(() => views.Count) ?? 0;
            var viewDeleted = TryDelete(view);

            // MEASURED: Delete() of the view leaves its cut line in the document, so the line goes
            // separately and the client is told which of the two is gone.
            var keepLine = command.KeepCutLine is true;
            var cutLineDeleted = false;
            if (!keepLine && line is not null)
            {
                cutLineDeleted = TryDelete(line);
            }

            var remaining = SafeInt(() => views.Count) ?? 0;
            BumpRevision(document, "drawing.delete_section_view");

            var checks = new List<NamedCheck>
            {
                new("view_deleted", viewDeleted, viewDeleted.ToString(), "true"),
                new("views_decreased", remaining < viewsBefore, $"{viewsBefore} -> {remaining}", "<"),
                new("cut_line_handled", keepLine || line is null || cutLineDeleted,
                    cutLineDeleted.ToString(), keepLine ? "kept" : "true"),
            };
            var verification = new VerificationDto(
                viewDeleted && remaining < viewsBefore
                    ? VerificationLevel.StructureChecked
                    : VerificationLevel.CallReturned,
                checks,
                new List<string>
                {
                    "cut_line_count_not_read — линия удаляется своим Delete(); число линий в контейнере "
                    + "не перечитывается",
                });
            return new DeleteSectionViewResult(viewDeleted, cutLineDeleted, remaining, verification);
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    /// <summary>Create a local view (broken-out view) bounded by a circle in an existing view.</summary>
    /// <remarks>DOC: <c>iassociationview_createlocalview.html</c>, <c>icircles_add.html</c>,
    /// <c>iassociationview_local.html</c>. MEASURED: CreateLocalView marks the EXISTING view as local
    /// (no new view appears) and <c>Local</c> switches the truncated display on. INVARIANT: the contour
    /// circle is created in the view in VIEW mm; a failed local view removes the circle it created.
    /// History: docs/decisions/drawings.md#local-view</remarks>
    public CreateLocalViewResult CreateLocalView(CreateLocalViewCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        if (command.ContourCenter is not { Count: >= 2 } || command.ContourRadiusMm <= 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Контур задаётся центром из двух чисел (мм вида) и положительным радиусом.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["contour_center"] = command.ContourCenter,
                    ["contour_radius_mm"] = command.ContourRadiusMm,
                });
        }

        var view = ResolveView(document, command.ViewRef);
        try
        {
            if (view is not IAssociationView association)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Вид «{command.ViewRef}» не является ассоциативным: местному виду нужен вид, "
                    + "связанный с моделью-источником.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });
            }

            if (view is not IDrawingContainer container)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Вид не отдал IDrawingContainer: создать замкнутый контур негде.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });
            }

            var views = Api7Views.Of(RequireDrawing7(document))
                ?? throw new KompasContractException(
                    ErrorCodes.WrongDocumentKind,
                    $"Документ «{document.Id}» не отдал коллекцию видов.",
                    RetryPolicy.Never);
            var circle = container.Circles?.Add()
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Коллекция окружностей вида недоступна: контур местного вида не создать.",
                    RetryPolicy.Never);
            try
            {
                circle.Xc = command.ContourCenter[0];
                circle.Yc = command.ContourCenter[1];
                circle.Radius = command.ContourRadiusMm;
                if (!circle.Update())
                {
                    throw new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        "Окружность контура не построена (ICircle.Update вернул false).",
                        RetryPolicy.SameOperationId);
                }

                if (!association.CreateLocalView(circle))
                {
                    throw new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        "IAssociationView.CreateLocalView вернул false: местный вид не построен. "
                        + "Контур удалён, документ не изменён.",
                        RetryPolicy.SameOperationId);
                }

                association.Local = true;
                var viewUpdated = ((IDrawingObject)view).Update();
                var localRead = SafeBool(() => association.Local);
                BumpRevision(document, "drawing.create_local_view");
                var address = SafeInt(() => view.Reference);
                var viewRef = address is null
                    ? null
                    : References.Register("view", document.Id, document.Revision, address.Value).Id;
                var verification = new VerificationDto(
                    localRead == true ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                    new List<NamedCheck>
                    {
                        new("local_display_enabled", localRead == true,
                            localRead?.ToString() ?? "не прочитан", "true"),
                        new("view_updated", true,
                            Observed: $"неприменима: IDrawingObject.Update() вернул {viewUpdated}; "
                                      + "местный вид подтверждается перечитанным IAssociationView.Local",
                            Expected: "—"),
                    },
                    new List<string>
                    {
                        "local_view_geometry_not_checked — местный вид подтверждён CreateLocalView и "
                        + "перечитанным IAssociationView.Local; геометрия проекции не сверялась",
                    });
                return new CreateLocalViewResult(viewRef, true, localRead, views.Count, verification);
            }
            catch
            {
                TryDelete(circle);
                throw;
            }
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    public UpdateSectionViewResult UpdateSectionView(UpdateSectionViewCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        if (command.TraceView is null && command.Look is null && command.Scale is null
            && command.X is null && command.Y is null && command.Kind is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Не задано ни одно изменяемое свойство разреза: укажите trace_view, look, scale, x, y "
                + "или kind.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });
        }

        if (!SectionKinds.Published(command.Kind))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Вид изображения '{command.Kind}' не документирован: опубликованы cut (разрез) и "
                + "section (сечение).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = command.Kind,
                    ["supported_kinds"] = new[] { SectionKinds.CutWord, SectionKinds.SectionWord },
                });
        }

        if (command.Scale is double scale && scale <= 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Масштаб разреза должен быть положительным, получено {scale}.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["scale"] = scale });
        }

        var view = ResolveView(document, command.ViewRef);
        try
        {
            var type = SafeViewType(() => view.ViewType);
            if (type != "vt_Section")
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Вид «{command.ViewRef}» имеет тип {type ?? "не прочитан"}: правка разреза к нему "
                    + "не применима.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view_ref"] = command.ViewRef,
                        ["view_type"] = type,
                    });
            }

            if (view is not IAssociationView association)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Вид-разрез не отдал IAssociationView: линию разреза взять неоткуда.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });
            }

            var line = SafeObject(() => association.BaseObject) as ICutLine
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "У вида-разреза нет опорной линии разреза (BaseObject = null): правка трассы "
                    + "невозможна, остальные свойства вида правятся kompas_edit_view.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });

            var before = ReadSection(document, view, line, mode: null);

            // MEASURED: a built view keeps its picture — Section is honoured only at build time, and on a
            // built view Update() answers false. Refused BEFORE any write, with the way out named.
            if (!SectionKinds.SameKind(before.Section, command.Kind))
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"Вид «{command.ViewRef}» построен как {before.Kind}, а запрошен {command.Kind}: смена "
                    + "вида изображения у построенного вида не поддерживается (измерено: Update отвечает "
                    + "false, картинка не меняется). Удалите вид kompas_delete_section_view и постройте "
                    + "заново kompas_create_section_view с нужным kind.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view_ref"] = command.ViewRef,
                        ["built_kind"] = before.Kind,
                        ["requested_kind"] = command.Kind,
                        ["partial_effects"] = false,
                    });
            }

            // INVARIANT: the new trace is checked by the same rule as the creation, BEFORE the write.
            if (command.TraceView is { Count: > 0 } trace)
            {
                var mode = SectionTrace.Classify(trace);
                var problems = SectionTrace.Problems(mode, trace);
                if (problems.Count > 0)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Новая трасса разреза недопустима: " + string.Join("; ", problems) + ".",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["trace_points"] = trace.Count / 2,
                            ["problems"] = problems,
                            ["partial_effects"] = false,
                        });
                }

                try
                {
                    line.Points = trace.ToArray();
                }
                catch (COMException ex)
                {
                    throw new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        $"Запись трассы бросила исключение: {ex.Message}. Разрез не изменён.",
                        RetryPolicy.SameOperationId,
                        hresult: ex.HResult,
                        details: new Dictionary<string, object?> { ["stage"] = "trace" });
                }
            }

            if (command.Look is { Length: > 0 } look)
            {
                var lookLeft = look.ToLowerInvariant() switch
                {
                    "left" => true,
                    "right" => false,
                    _ => throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        $"Сторона стрелок '{look}' не документирована: опубликованы left и right.",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?> { ["look"] = look }),
                };
                line.ArrowPos = SectionTrace.ArrowPos(lookLeft);
            }

            var lineUpdated = ((IDrawingObject)line).Update();
            if (command.Scale is double newScale)
            {
                view.Scale = newScale;
            }

            if (command.X is double newX)
            {
                view.X = newX;
            }

            if (command.Y is double newY)
            {
                view.Y = newY;
            }

            var viewUpdated = ((IDrawingObject)view).Update();
            BumpRevision(document, "drawing.update_section_view");

            var after = ReadSection(document, view, line, mode: null);
            var wantedTrace = command.TraceView is { Count: > 0 } traceWanted ? traceWanted : null;
            var checks = new List<NamedCheck>
            {
                new("cut_line_updated", lineUpdated, lineUpdated.ToString(), "true"),
                // INVARIANT: view_updated is REQUIRED where the view's own picture must follow the write:
                // a trace edit rebuilds the section, so Update() answering false means the contour was not
                // rebuilt (MEASURED: it stayed stale until kompas_rebuild_drawing_views). A look-only edit
                // rebuilds no picture, and for scale/x/y the written property is verified below by
                // RE-READING it, which is what kompas_edit_view does with the same unreliable boolean.
                // History: docs/decisions/drawings.md#section-view-look-only
                wantedTrace is not null
                    ? new NamedCheck("view_updated", viewUpdated, viewUpdated.ToString(), "true")
                    : new NamedCheck("view_updated", true,
                        Observed: ChangesViewGeometry(command)
                            ? $"неприменима: IView.Update() вернул {viewUpdated}; правка подтверждается "
                              + "перечитыванием записанного свойства"
                            : "неприменима: правка меняет только свойства линии разреза (look), "
                              + $"геометрию вида не трогает; IView.Update() вернул {viewUpdated}",
                        Expected: "—"),
                new("trace_matches_request", wantedTrace is null || TraceMatches(after.TraceView, wantedTrace),
                    after.TraceView is null ? "не прочитана" : string.Join(",", after.TraceView),
                    wantedTrace is null ? "—" : string.Join(",", wantedTrace)),
                new("objects_still_drawn", SectionTrace.Built(after.ObjectCount),
                    after.ObjectCount?.ToString(CultureInfo.InvariantCulture), "> 0"),
                new("kind_kept", after.Kind == before.Kind, after.Kind, before.Kind ?? "не прочитан"),
            };

            // The view's own properties are the proof for scale/x/y: the boolean of Update() is not a
            // verdict across view types (MEASURED on kompas_edit_view), a re-read value is.
            if (command.Scale is double requestedScale)
            {
                checks.Add(new NamedCheck("scale_changed", Reads(after.Scale, requestedScale),
                    after.Scale?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан",
                    requestedScale.ToString(CultureInfo.InvariantCulture)));
            }

            if (command.X is double requestedX)
            {
                checks.Add(new NamedCheck("x_changed", Reads(after.X, requestedX),
                    after.X?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан",
                    requestedX.ToString(CultureInfo.InvariantCulture)));
            }

            if (command.Y is double requestedY)
            {
                checks.Add(new NamedCheck("y_changed", Reads(after.Y, requestedY),
                    after.Y?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан",
                    requestedY.ToString(CultureInfo.InvariantCulture)));
            }

            // INVARIANT: a geometry edit whose evidence did not arrive is a FAILED operation, not a
            // success with a false check: the client reads `status`, and "succeeded" over a stale
            // contour is exactly the false success this row exists for.
            // History: docs/decisions/drawings.md#section-view-update-truth
            var failures = new List<string>();
            if (wantedTrace is not null && !viewUpdated)
            {
                failures.Add("вид не обновил изображение разреза: IView.Update() вернул false");
            }

            if (checks.Any(check => check.Name is "scale_changed" or "x_changed" or "y_changed" && !check.Passed))
            {
                failures.Add("перечитанное свойство вида расходится с заданным");
            }

            // A moved or rescaled section can leave the sheet, so the same rule runs after the edit.
            var placement = CheckViewsWithinSheet(
                document,
                new[] { (ViewLabel(SafeString(() => view.Name), SafeInt(() => view.Number)),
                    ReadViewGabarit(document, view)) });
            if (placement.Check is not null)
            {
                checks.Add(placement.Check);
            }

            var unverified = new List<string>
            {
                "section_geometry_not_checked — правка подтверждена перечитыванием трассы и числа "
                + "объектов, а не сверкой контура",
            };
            unverified.AddRange(placement.Notes);

            if (failures.Count > 0)
            {
                throw new KompasContractException(
                    ErrorCodes.VerificationFailed,
                    "Правка разреза записана, но её результат не подтверждён: " + string.Join("; ", failures)
                    + ". Что делать: перестройте чертёж kompas_rebuild_drawing_views (он перестроит "
                    + "изображение вида и, возможно, сдвинет точки привязки видов) и перечитайте разрез "
                    + "kompas_get_section_view. Трасса линии разреза и ревизия уже изменены (частичный "
                    + "эффект).",
                    RetryPolicy.ReacquireContext,
                    partialEffects: true,
                    details: new Dictionary<string, object?>
                    {
                        ["view_ref"] = command.ViewRef,
                        ["view_updated"] = viewUpdated,
                        ["cut_line_updated"] = lineUpdated,
                        ["checks"] = checks.Select(check => new Dictionary<string, object?>
                        {
                            ["name"] = check.Name,
                            ["passed"] = check.Passed,
                            ["observed"] = check.Observed,
                            ["expected"] = check.Expected,
                        }).ToArray(),
                        ["remedy"] = "kompas_rebuild_drawing_views, затем kompas_get_section_view",
                        ["partial_effects"] = true,
                    });
            }

            var verification = new VerificationDto(
                SectionTrace.Built(after.ObjectCount)
                    ? VerificationLevel.StructureChecked
                    : VerificationLevel.CallReturned,
                checks,
                unverified);
            return new UpdateSectionViewResult(before, after, verification);
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    /// <summary>Request fields whose write changes the view's geometry — the only edits the
    /// <c>view_updated</c> check applies to. <c>look</c> writes the cut line's arrow side alone, and
    /// <c>kind</c> is refused before any write.</summary>
    private static bool ChangesViewGeometry(UpdateSectionViewCommand command) =>
        command.TraceView is { Count: > 0 } || command.Scale is not null
        || command.X is not null || command.Y is not null;

    /// <summary>Whether the re-read trace is the requested one. INVARIANT: the coordinates are compared,
    /// not only their count: a trace of the same length at another place is a DIFFERENT cut line, and the
    /// count alone would call it a match (the old check did).</summary>
    private static bool TraceMatches(IReadOnlyList<double>? read, IReadOnlyList<double> wanted)
    {
        if (read is null || read.Count != wanted.Count)
        {
            return false;
        }

        for (var index = 0; index < read.Count; index++)
        {
            if (Math.Abs(read[index] - wanted[index]) > 1e-6)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a re-read view coordinate is the requested one, within the kernel's own step.</summary>
    private static bool Reads(double? read, double wanted) =>
        read is not null && Math.Abs(read.Value - wanted) <= 1e-6;

    private static SectionMode ParseMode(string mode) => mode switch
    {
        "simple" => SectionMode.Simple,
        "stepped" => SectionMode.Stepped,
        "broken" => SectionMode.Broken,
        _ => throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"Режим разреза '{mode}' не поддерживается. Опубликованы: simple, stepped, broken. "
            + "Местный (local) идёт другим маршрутом и в этот инструмент не входит.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["mode"] = mode,
                ["supported_modes"] = new[] { "simple", "stepped", "broken" },
            }),
    };

    /// <summary>The trace in VIEW mm: either given directly, or projected from the model through the base
    /// view's own <c>GetProjectionPoint</c>.</summary>
    private static List<double> TracePoints(IAssociationView association, CreateSectionViewCommand command)
    {
        if (command.TraceView is { Count: > 0 } view)
        {
            return view.ToList();
        }

        var model = command.TraceModel!;
        if (model.Count % 2 != 0)
        {
            return model.ToList();
        }

        var points = new List<double>(model.Count);
        for (var index = 0; index + 1 < model.Count; index += 2)
        {
            association.GetProjectionPoint(model[index], model[index + 1], 0d, out var xv, out var yv);
            points.Add(xv);
            points.Add(yv);
        }

        return points;
    }

    private static bool ResolveLook(
        CreateSectionViewCommand command,
        IReadOnlyList<double> points,
        out string? note)
    {
        note = null;
        if (command.Look is { Length: > 0 } look)
        {
            return look.ToLowerInvariant() switch
            {
                "left" => true,
                "right" => false,
                _ => throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Сторона стрелок '{look}' не документирована: опубликованы left и right.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["look"] = look }),
            };
        }

        if (command.LookVector is { Count: > 0 } vector)
        {
            if (!SectionTrace.TryLookSide(vector, points, out var left, out var problem))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "Вектор взгляда не пригоден для этой трассы: " + problem + ".",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["look_vector"] = vector });
            }

            return left;
        }

        note = "look_not_given — сторона стрелок не задана: принята левая, как у КОМПАС по умолчанию "
            + "(icutline_arrowpos.html)";
        return true;
    }

    /// <summary>The section view re-read from the document, plus the trace and the arrows of its line.</summary>
    private SectionViewDto ReadSection(
        DocumentEntry document,
        IView view,
        ICutLine? line,
        SectionMode? mode)
    {
        var association = view as IAssociationView;
        var designation = view as IViewDesignation;
        var hatch = view as IHatchParam;
        var address = SafeInt(() => view.Reference);
        var sectionValue = association is null ? (bool?)null : SafeBool(() => association.Section);

        // The line is the view's OWN base object when the caller did not create it in this call, so a
        // read of a section reopened from disk finds the same trace the creation wrote.
        var cutLine = line ?? SafeObject(() => association?.BaseObject) as ICutLine;
        var trace = cutLine is null
            ? null
            : SafeObject(() => cutLine.Points) is Array array
                ? array.Cast<object?>().Select(value => Convert.ToDouble(value, CultureInfo.InvariantCulture)).ToList()
                : null;
        var modeText = mode is null
            ? trace is null ? null : SectionTrace.Classify(trace) switch
            {
                SectionMode.Simple => "simple",
                SectionMode.Stepped => "stepped",
                _ => "broken",
            }
            : mode switch
            {
                SectionMode.Simple => "simple",
                SectionMode.Stepped => "stepped",
                _ => "broken",
            };

        return new SectionViewDto
        {
            ViewRef = References.Register("view", document.Id, document.Revision, address).Id,
            CutLineRef = cutLine is null
                ? null
                : References.Register("cutline", document.Id, document.Revision,
                    SafeInt(() => cutLine.Reference)).Id,
            ViewType = SafeViewType(() => view.ViewType),
            Mode = modeText,
            Section = sectionValue,
            Kind = SectionKinds.Name(sectionValue),
            Scale = SafeDouble(() => view.Scale),
            X = SafeDouble(() => view.X),
            Y = SafeDouble(() => view.Y),
            TraceView = trace,
            LookLeft = cutLine is null ? null : SafeBool(() => cutLine.ArrowPos),
            Letter = ReadLetter(designation),
            Designation = designation is null ? null : SafeString(() => designation.Designation),
            SourcePath = association is null ? null : SafeString(() => association.SourceFileName),
            ProjectionLink = association is null ? null : SafeBool(() => association.ProjectionLink),
            ObjectCount = SafeInt(() => view.ObjectCount),
            HatchStep = hatch is null ? null : SafeDouble(() => hatch.Step),
            HatchAngle = hatch is null ? null : SafeDouble(() => hatch.HatchAngle),
            HatchStyle = hatch is null ? null : SafeInt(() => hatch.Style),
        };
    }

    /// <summary>The letter the kernel assigned, taken from the designation's first group
    /// (<c>Б-Б(1:1)</c> gives <c>Б</c>); null when the designation is not in that form.</summary>
    private static string? ReadLetter(IViewDesignation? designation)
    {
        var text = designation is null ? null : SafeString(() => designation.Designation);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var separator = text.IndexOf('-', StringComparison.Ordinal);
        return separator > 0 ? text[..separator] : null;
    }

    /// <summary>Deletes a drawing object and reports whether it is gone; a failure is not an exception,
    /// because the caller is already describing a refusal.</summary>
    private static bool TryDelete(object? drawingObject)
    {
        if (drawingObject is not IDrawingObject target)
        {
            return false;
        }

        try
        {
            return target.Delete();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static object? SafeObject(Func<object?> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
