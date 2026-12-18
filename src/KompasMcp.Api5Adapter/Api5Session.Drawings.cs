using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Domain.Applications;
using KompasMcp.Domain.Drawings;
using KompasMcp.Domain.Files;
using KompasMcp.Domain.References;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Api5Adapter;

/// <summary>Drawing-domain operations — block DRW. Read-back, not echo: every response field is taken
/// from the document AFTER the write, and every refusal is named rather than substituted.
/// History: docs/decisions/drawings.md#adapter</remarks>
public sealed partial class Api5Session
{
    /// <summary>Wire names for the documented <c>ProjectionType</c> enum (<c>projectiontype.html</c>).</summary>
    /// <remarks>DOC: <c>ProjectionType</c> — <c>vp_Front=1, vp_Rear=2, vp_Up=3, vp_Down=4, vp_Left=5,
    /// vp_Right=6, vp_IsoXYZ=7, vp_IsoYZX=8, vp_IsoZXY=9, vp_Dio=10</c>. Only the members a caller can
    /// mean are published; an unknown name is refused here, not silently dropped from the array.</remarks>
    private static readonly Dictionary<string, int> ProjectionTypeByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["front"] = 1,
        ["rear"] = 2,
        ["top"] = 3,
        ["bottom"] = 4,
        ["left"] = 5,
        ["right"] = 6,
        ["isometric"] = 7,
        ["iso_yzx"] = 8,
        ["iso_zxy"] = 9,
        ["dimetric"] = 10,
    };

    /// <summary>Refuse a view build from a part WITH BENDS in a VISIBLE instance, before the call that hangs.</summary>
    /// <remarks>MEASURED: a view built from a bent sheet-metal part does not return in a visible instance and
    /// leaves the session unable to answer; an unbent part and every invisible instance return at once. The
    /// refusal is NAMED, not attempted, because no documented parameter chooses where the rebuild happens.
    /// LIMIT: a closed source file cannot be read for bends, so its description names that hole.
    /// DOC: <c>iviews_addstandartviews.html</c>, <c>idocuments_add.html</c>.
    /// History: docs/decisions/sheet-metal.md#flat-dxf-visible-refusal</remarks>
    private void RefuseBentPartViewInVisibleInstance(DocumentEntry document, int? bends, string limit)
    {
        if (bends is not > 0)
        {
            return;
        }

        var owner = TargetApplication(document.ApplicationId, document.Id);
        var observed = owner?.Observe();
        if (owner is null || (!owner.DocumentsVisible && observed?.Visible != true))
        {
            return;
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            "Вид по файлу листовой детали СО СГИБАМИ не строится в ВИДИМОМ экземпляре КОМПАС: построение "
            + "стандартного вида не возвращает управление, и сеанс перестаёт отвечать даже на чтение "
            + "контекста. Файл не создавался, модель не менялась. Подключитесь с make_visible=false: в "
            + "невидимом экземпляре та же операция на том же файле проходит.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["field"] = "make_visible",
                ["documents_visible"] = owner.DocumentsVisible,
                ["window_visible"] = observed?.Visible,
                ["bends"] = bends,
                ["remedy"] = "kompas_disconnect, затем kompas_connect с make_visible=false",
                ["limit"] = limit,
            });
    }

    /// <summary>The bend count of an open sheet-metal part, or <c>null</c> when the document is not one.</summary>
    /// <remarks>LIMIT: this reads the OPEN document; a file that is not open in this session is not opened
    /// just to count its bends. History: docs/decisions/sheet-metal.md#flat-dxf-visible-refusal</remarks>
    private int? SheetMetalBendsOf(DocumentEntry document)
    {
        if (document.Kind != DocumentKind.Part)
        {
            return null;
        }

        try
        {
            var bridge = BridgeFor(document);
            return bridge.ContainerFor(document.Document3D, document.Id, document.Revision)
                is ISheetMetalContainer sheet
                ? ReadCountOf(() => sheet.SheetMetalBends.Count)
                : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>Create standard associative views of a saved model file.</summary>
    /// <remarks>DOC: <c>iviews_addstandartviews.html</c> —
    /// <c>AddStandartViews(FileName, ProjectionName, ProjectionsTypes, X, Y, Scale, DX, DY)</c>;
    /// reached through <c>IKompasDocument2D.ViewsAndLayersManager.Views</c>
    /// (<c>ikompasdocument2d_viewsandlayersmanager.html</c>, <c>ikompasdocument2d.html</c>).
    /// MEASURED: the returned <c>bool</c> only says the call was accepted — the views are re-read from
    /// <c>IViews</c> afterwards, and the count of NEW views is what is reported.
    /// History: docs/decisions/drawings.md#create-views</remarks>
    public CreateDrawingViewsResult CreateDrawingViews(CreateDrawingViewsCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);

        if (!File.Exists(command.SourcePath))
        {
            // A standard view is a projection OF A FILE (help: «FileName - полное имя файла-источника»).
            // An unsaved model has no file, so this is a named refusal, not an attempt that fails deeper.
            throw new KompasContractException(
                ErrorCodes.DocumentNotFound,
                $"Файл-источник вида не найден: '{command.SourcePath}'. Сохраните модель и повторите.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["source_path"] = command.SourcePath });
        }

        // LIMIT: a bent source is known only while it is OPEN — the file is not read for bends, so a closed
        // bent part would reach the call that hangs in a visible instance. The description names that hole.
        var source = TryFindDocumentByPath(command.SourcePath);
        if (source is not null)
        {
            RefuseBentPartViewInVisibleInstance(
                source, SheetMetalBendsOf(source), "drawing_views_from_bent_part_in_visible_instance");
        }

        var projectionName = string.IsNullOrWhiteSpace(command.ProjectionName)
            ? DefaultProjectionName
            : command.ProjectionName;

        var projectionTypes = ResolveProjectionTypes(command.Projections);

        var drawing7 = RequireDrawing7(document);
        var views = Api7Views.Of(drawing7)
            ?? throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» не отдал коллекцию видов (Views = null): это не чертёж либо "
                + "коллекция недоступна в этой сборке.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });

        var before = ReadViewRefs(views);

        // The stamp is read BEFORE the call: building an associative view refills the cells that follow the
        // model, and an unannounced change of the title block is the defect this snapshot exists for.
        var stampBefore = TryReadStampCells(document, null, out var stampNoteBefore);

        var scale = command.Scale ?? DefaultScale;
        var dx = command.DX ?? DefaultViewGapMm;
        var dy = command.DY ?? DefaultViewGapMm;

        bool accepted;
        try
        {
            accepted = views.AddStandartViews(
                command.SourcePath, projectionName, projectionTypes, command.X, command.Y, scale, dx, dy);
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"AddStandartViews бросил исключение: {ex.Message}. Виды не созданы.",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult,
                details: new Dictionary<string, object?>
                {
                    ["source_path"] = command.SourcePath,
                    ["projection_name"] = projectionName,
                });
        }

        if (!accepted)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "AddStandartViews вернул false: ядро отказало в построении стандартных видов.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["source_path"] = command.SourcePath,
                    ["projection_name"] = projectionName,
                    ["projections"] = command.Projections,
                });
        }

        var after = ReadViewRefs(views);
        var created = after.Where(id => !before.Contains(id)).ToList();

        BumpRevision(document, "drawing.create_views");

        var contourNotes = new List<string>();
        var createdProjections = ProjectionMapping(views, before, projectionName, command.Projections);
        var rows = ReadViewRows(document, views, contourNotes, createdProjections);
        var checks = new List<NamedCheck>
        {
            new("views_created", created.Count > 0, created.Count.ToString(CultureInfo.InvariantCulture), "> 0"),
            new("views_re_read", rows.Count > 0, rows.Count.ToString(CultureInfo.InvariantCulture), "> 0"),
        };

        var unverified = new List<string>();
        unverified.AddRange(contourNotes);
        if (created.Count == 0)
        {
            // Accepted but nothing new appeared: named, not passed off as success.
            unverified.Add("views_not_increased — вызов принят, но новых видов в коллекции не прибавилось");
        }

        unverified.Add(
            "view_geometry_not_checked — сервер не сверяет проекцию с исходной моделью: вид подтверждён "
            + "фактом присутствия, не совпадением геометрии");
        // The system view («0») is the sheet's own frame, not a view the client asked for: it is left out
        // of the measurement rather than reported as an unread gabarit on every call.
        var placement = CheckViewsWithinSheet(
            document,
            rows.Where(row => row.Number != 0)
                .Select(row => (ViewLabel(row.Name, row.Number), RowGabarit(row)))
                .ToList());
        if (placement.Check is not null)
        {
            checks.Add(placement.Check);
        }

        unverified.AddRange(placement.Notes);

        var stampAfter = TryReadStampCells(document, stampBefore?.Keys, out var stampNoteAfter);
        var stampChanges = StampChanges(stampBefore, stampAfter, stampNoteBefore ?? stampNoteAfter, unverified);

        var verification = new VerificationDto(
            created.Count > 0 ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            checks,
            unverified);

        return new CreateDrawingViewsResult(rows, created.Count, verification,
            stampChanges is null ? null : ToStampChangeDtos(stampChanges));
    }

    /// <summary>Name the created views by the projection they were requested as.</summary>
    /// <remarks>MEASURED: <c>AddStandartViews</c> builds the orientation view from <c>ProjectionName</c>
    /// plus the requested projections in the array's order; the kernel names the derived views only
    /// «Проекционный вид N». INVARIANT: the mapping is applied to NEW views only, in view-number order;
    /// a requested word already represented by the base view is not assigned twice.
    /// History: docs/decisions/drawings.md#projection-names</remarks>
    private static IReadOnlyDictionary<int, string> ProjectionMapping(
        IViews views, IReadOnlyList<string> before, string projectionName,
        IReadOnlyList<string> requested)
    {
        var known = before.ToHashSet(StringComparer.Ordinal);
        var newViews = new List<(int Address, int Number)>();
        for (var index = 0; index < views.Count; index++)
        {
            IView? view = null;
            try
            {
                view = views.get_View(index);
                var address = view is null ? null : SafeInt(() => view.Reference);
                var number = view is null ? null : SafeInt(() => view.Number);
                if (address is { } value && number is { } viewNumber
                    && !known.Contains(value.ToString(CultureInfo.InvariantCulture)))
                {
                    newViews.Add((value, viewNumber));
                }
            }
            catch (COMException)
            {
                // An unreadable view gets no invented projection.
            }
            finally
            {
                ComApartment.Release(view);
            }
        }

        var result = new Dictionary<int, string>();
        var ordered = newViews.OrderBy(entry => entry.Number).ToList();
        if (ordered.Count == 0)
        {
            return result;
        }

        var baseWord = ProjectionWord(projectionName) ?? projectionName.Trim();
        var words = requested
            .Select(word => ProjectionWord(word) ?? word.Trim().ToLowerInvariant())
            .ToList();
        var duplicate = words.IndexOf(baseWord);
        if (duplicate >= 0)
        {
            words.RemoveAt(duplicate);
        }

        result[ordered[0].Address] = baseWord;
        for (var index = 1; index < ordered.Count && index - 1 < words.Count; index++)
        {
            result[ordered[index].Address] = words[index - 1];
        }

        return result;
    }

    /// <summary>Change an EXISTING view's scale and/or anchor through the documented writable properties.</summary>
    /// <remarks>DOC: <c>iview_scale.html</c> — <c>Scale</c> is read/write and takes effect after
    /// <c>IDrawingObject::Update</c>; <c>iview_x.html</c>/<c>iview_y.html</c> — anchor follows the same
    /// route; <c>idrawingobject_update.html</c> — <c>Update()</c> returns TRUE on success.
    /// INVARIANT: the view is edited in place and re-read afterwards; the verification compares the SAME
    /// view before and after, so adding another view cannot pass as an edit.
    /// History: docs/decisions/drawings.md#view-edit</remarks>
    public EditViewResult EditView(EditViewCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        if (command.Scale is null && command.X is null && command.Y is null && command.AngleDeg is null
            && command.ProjectionLink is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Не задано ни одно изменяемое свойство вида: укажите scale, x, y, angle_deg "
                + "или projection_link.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });
        }

        if (command.Scale is double scale && scale <= 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Масштаб вида должен быть положительным, получено {scale}.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["scale"] = scale });
        }

        var view = ResolveView(document, command.ViewRef);
        try
        {
            return EditViewCore(document, command, view);
        }
        finally
        {
            // The RCW came from ResolveView's own collection read; the registry holds only its address.
            ComApartment.Release(view);
        }
    }

    private EditViewResult EditViewCore(DocumentEntry document, EditViewCommand command, IView view)
    {
        if (command.ProjectionLink is not null && view is not IAssociationView)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "projection_link применим только к ассоциативному виду.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });
        }

        var before = ReadViewRow(document, view);

        // INVARIANT: a scale change over a view that already holds dimensions is REFUSED before any
        // property is written, because the kernel keeps a dimension's Radius in SHEET mm while its
        // anchor points follow the view scale: the edit would leave those dimensions on the OLD sheet
        // radius with no way to rescale them (#drawing-dimensions-scale).
        // History: docs/decisions/drawings.md#view-scale-refused-with-dimensions
        if (command.Scale is not null)
        {
            var dimensionCount = view is ISymbols2DContainer container ? CountViewDimensions(container) : 0;
            if (dimensionCount > 0)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    $"В виде «{before.Name}» уже {dimensionCount} размер(ов): смена масштаба отвергнута до "
                    + "изменения документа, потому что листовой радиус существующих размеров ядром не "
                    + "пересчитывается и их геометрия разошлась бы с масштабированной проекцией. Обход: "
                    + "удалите размеры этого вида, смените масштаб и проставьте размеры заново.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view_ref"] = command.ViewRef,
                        ["view_name"] = before.Name,
                        ["dimension_count"] = dimensionCount,
                        ["requested_scale"] = command.Scale,
                        ["remedy"] = "удалить размеры вида, сменить масштаб, проставить размеры заново",
                    });
            }
        }

        var drawingObject = view as IDrawingObject
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вид не приводится к IDrawingObject: документированного маршрута изменения нет.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });

        var linkClearedForAngle = false;
        try
        {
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

            if (command.ProjectionLink is bool projectionLink
                && view is IAssociationView associationView)
            {
                associationView.ProjectionLink = projectionLink;
            }

            if (command.AngleDeg is not null && command.ProjectionLink is null
                && view is IAssociationView linkedView
                && SafeBool(() => linkedView.ProjectionLink) == true)
            {
                // MEASURED: a linked projection ignores IView.Angle; the documented ProjectionLink
                // must be cleared before the rotation, otherwise the write is not applied.
                linkedView.ProjectionLink = false;
                linkClearedForAngle = true;
            }

            if (command.AngleDeg is double newAngle)
            {
                view.Angle = newAngle;
            }
        }
        catch (COMException ex)
        {
            // Some earlier property in this same edit may already have been written; the revision
            // must move and the refusal must not claim the view is unchanged.
            BumpRevision(document, "drawing.edit_view");
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Запись свойства вида бросила исключение: {ex.Message}. Свойства могли быть записаны "
                + "до отказа; перечитайте вид (kompas_list_drawing_views).",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                hresult: ex.HResult,
                details: new Dictionary<string, object?>
                {
                    ["view_ref"] = command.ViewRef,
                    ["partial_effects"] = true,
                });
        }

        // Update() is called because the help REQUIRES it for the written properties to take effect.
        // MEASURED: its boolean is NOT a reliable verdict across view types — writing the scale of the
        // system view a new drawing already carries returns FALSE while the property is not applied,
        // whereas the same write on the view built by AddStandartViews returns TRUE and lands. The
        // DECISION is taken from re-reading the view (below), never from Update(); the boolean is named
        // as not applicable instead of as a failed check.
        // History: docs/decisions/drawings.md#view-edit
        var updated = drawingObject.Update();

        BumpRevision(document, "drawing.edit_view");

        // Re-read the SAME view: the positive proof is a changed, re-read value on the existing object.
        var after = ReadViewRow(document, view);
        var checks = new List<NamedCheck>
        {
            new("view_updated", true,
                Observed: $"неприменима: IDrawingObject.Update() вернул {updated}; правка подтверждается "
                          + "перечитыванием записанного свойства",
                Expected: "—"),
        };
        if (command.Scale is double wantScale)
        {
            checks.Add(new NamedCheck(
                "scale_changed", after.Scale is not null && Math.Abs(after.Scale.Value - wantScale) <= 1e-9,
                after.Scale?.ToString(CultureInfo.InvariantCulture), wantScale.ToString(CultureInfo.InvariantCulture)));
        }

        if (command.X is double wantX)
        {
            checks.Add(new NamedCheck(
                "x_changed", after.X is not null && Math.Abs(after.X.Value - wantX) <= 1e-6,
                after.X?.ToString(CultureInfo.InvariantCulture), wantX.ToString(CultureInfo.InvariantCulture)));
        }

        if (command.Y is double wantY)
        {
            checks.Add(new NamedCheck(
                "y_changed", after.Y is not null && Math.Abs(after.Y.Value - wantY) <= 1e-6,
                after.Y?.ToString(CultureInfo.InvariantCulture), wantY.ToString(CultureInfo.InvariantCulture)));
        }

        if (command.AngleDeg is double wantAngle)
        {
            checks.Add(new NamedCheck(
                "angle_changed",
                after.AngleDeg is { } angleRead && ViewDimensionScale.NearAngle(angleRead, wantAngle),
                after.AngleDeg?.ToString(CultureInfo.InvariantCulture),
                wantAngle.ToString(CultureInfo.InvariantCulture)));
        }

        if (linkClearedForAngle)
        {
            checks.Add(new NamedCheck(
                "projection_link_cleared_for_angle", after.ProjectionLink == false,
                after.ProjectionLink?.ToString() ?? "не прочитан", "false"));
        }

        if (command.ProjectionLink is bool wantProjectionLink)
        {
            checks.Add(new NamedCheck(
                "projection_link_changed", after.ProjectionLink == wantProjectionLink,
                after.ProjectionLink?.ToString() ?? "не прочитан", wantProjectionLink.ToString()));
        }

        var propertyChecks = checks.Where(c => c.Name != "view_updated").ToList();
        var allMatched = propertyChecks.Count > 0 && propertyChecks.All(c => c.Passed);
        var unverified = new List<string>
        {
            "view_geometry_not_revalidated — изменение масштаба/точки привязки подтверждено перечитыванием "
            + "полей вида, а не сверкой геометрии проекции с моделью",
        };
        if (!allMatched)
        {
            unverified.Add("view_edit_not_confirmed — перечитанное свойство расходится с заданным");
        }

        // A moved or rescaled view can leave the sheet: the same rule as the creation runs after the edit.
        var placement = CheckViewsWithinSheet(
            document,
            new[] { (ViewLabel(after.Name, after.Number), RowGabarit(after)) });
        if (placement.Check is not null)
        {
            checks.Add(placement.Check);
        }

        unverified.AddRange(placement.Notes);

        var verification = new VerificationDto(
            allMatched ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            checks,
            unverified);
        return new EditViewResult(before, after, verification);
    }

    /// <summary>Rebuild the drawing after a model change so its associative view re-derives its geometry.</summary>
    /// <remarks>DOC: <c>ikompasdocument2d1_rebuilddocument.html</c> — <c>IKompasDocument2D1.RebuildDocument()</c>
    /// returns TRUE on success; reached from the API7 drawing document. MEASURED: the shipped interop
    /// declares <c>IKompasDocument2D1.RebuildDocument()</c>; <c>IDrawingDocument.RebuildViews</c> (named by
    /// the SDK reference) is declared by NO type of the assembly, so the documented-but-absent member is
    /// reported rather than guessed. INVARIANT: the returned boolean is a CHECK; the verdict is the view
    /// RE-READ after the rebuild, because the help's TRUE says "the call completed", not "the projection
    /// changed".</remarks>
    public RebuildDrawingViewsResult RebuildDrawingViews(RebuildDrawingViewsCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        var drawing7 = RequireDrawing7(document);

        // The route is resolved BEFORE the call so its availability is a named fact: IView is reached
        // through the drawing, and the view is re-read from the SAME collection after the rebuild.
        var view = ResolveView(document, command.ViewRef);
        try
        {
            var before = ReadViewRow(document, view);
            var stampBefore = TryReadStampCells(document, null, out var stampNoteBefore);

            // EVERY view's anchor is read before the rebuild: MEASURED, a rebuild can MOVE the anchors of
            // other views (the picture is redrawn, the layout changes), and the client must be told which.
            // History: docs/decisions/drawings.md#rebuild-moves-views
            var viewsBefore = TryReadAllViewRows(document);

            if (drawing7 is not IKompasDocument2D1 document2d)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Чертёж не приводится к IKompasDocument2D1: документированного маршрута перестроения "
                    + "(RebuildDocument) нет. IDrawingDocument.RebuildViews справкой назван, но в "
                    + "поставляемом interop не объявлен НИ ОДНИМ типом (измерено отражением).",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = command.DocumentId,
                        ["stage"] = "cast_to_ikompasdocument2d1",
                    });
            }

            bool rebuilt;
            try
            {
                rebuilt = document2d.RebuildDocument();
            }
            catch (COMException ex)
            {
                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    $"RebuildDocument бросил исключение: {ex.Message}. Перестроение не выполнено.",
                    RetryPolicy.SameOperationId,
                    hresult: ex.HResult,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = command.DocumentId,
                        ["stage"] = "rebuild_document_call",
                    });
            }

            BumpRevision(document, "drawing.rebuild_views");

            // The SAME view is re-read from a FRESH collection read: the object handle is not reused
            // across the rebuild, so the comparison is on the reopened collection, not a stale RCW.
            var (after, rereadNote) = ReadViewAgain(document, command.ViewRef, before);

            // The anchors are compared against the SAME fresh read: a view that moved is named with both
            // numbers, and a view whose anchor could not be read on either side is named as unread.
            var viewsAfter = TryReadAllViewRows(document);
            var (moved, anchorUnread) = viewsBefore is not null && viewsAfter is not null
                ? ViewAnchorChanges.Compare(viewsBefore.Select(ToAnchor).ToArray(),
                    viewsAfter.Select(ToAnchor).ToArray())
                : ((IReadOnlyList<ViewAnchorMove>)Array.Empty<ViewAnchorMove>(), Array.Empty<int>());

            var checks = new List<NamedCheck>
            {
                new("rebuild_document_returned_true", rebuilt, rebuilt.ToString(), "true"),
                new("view_reread_after_rebuild", after is not null,
                    after is null ? "не перечитан" : "перечитан", "перечитан"),
            };
            var unverified = new List<string>
            {
                "view_geometry_not_compared — перестроение подтверждено вызовом и перечитыванием вида, "
                + "а не сверкой геометрии проекции с изменённой моделью (IView габарит не публикует)",
            };
            if (!rebuilt)
            {
                unverified.Add("rebuild_returned_false — документированный маршрут вернул FALSE");
            }

            if (viewsBefore is null || viewsAfter is null)
            {
                unverified.Add("view_anchors_not_compared — коллекция видов не прочитана до или после "
                    + "перестроения, поэтому переехавшие виды не названы");
            }
            else if (moved.Count > 0)
            {
                unverified.Add("rebuild_moved_views — перестроение сдвинуло точки привязки "
                    + moved.Count + " вид(ов); каждый назван в views_moved с прежней и новой точкой, "
                    + "прежнее расположение сервер НЕ восстанавливает");
            }

            // The stamp is re-read from a FRESH sheet read: the rebuild may refill the cells that follow the
            // model, and a silent change of the title block is exactly what the client lost before.
            var stampAfter = TryReadStampCells(document, stampBefore?.Keys, out var stampNoteAfter);
            var stampChanges = StampChanges(stampBefore, stampAfter, stampNoteBefore ?? stampNoteAfter, unverified);

            var verification = new VerificationDto(
                rebuilt && after is not null ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                unverified);

            var route = "IDrawingDocument(QI IKompasDocument2D1).RebuildDocument() → IViews re-read "
                        + "(IDrawingDocument.RebuildViews НЕ объявлен в interop — измерено)";
            return new RebuildDrawingViewsResult(
                rebuilt, before, after ?? before, route + (rereadNote is null ? "" : "; " + rereadNote),
                verification,
                stampChanges is null ? null : ToStampChangeDtos(stampChanges))
            {
                ViewsMoved = moved.Count == 0
                    ? null
                    : moved.Select(move => new MovedViewDto(
                        viewsBefore!.FirstOrDefault(row => row.Number == move.Number)?.Name,
                        move.Number, move.XBefore, move.XAfter, move.YBefore, move.YAfter)).ToArray(),
                ViewsAnchorUnread = anchorUnread.Count == 0 ? null : anchorUnread,
            };
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    /// <summary>Re-read a view from a FRESH collection read after a rebuild, keyed by reference then by
    /// the stable (number + source) key — a rebuild may re-mint references, so the address is not reused.</summary>
    private (DrawingViewRowDto? Row, string? Note) ReadViewAgain(
        DocumentEntry document, string viewRef, DrawingViewRowDto before)
    {
        var drawing7 = RequireDrawing7(document);
        var views = Api7Views.Of(drawing7);
        if (views is null)
        {
            return (null, "views_collection_unavailable_after_rebuild");
        }

        var rows = ReadViewRows(document, views);
        var byRef = rows.FirstOrDefault(r => r.ViewRef == viewRef);
        if (byRef is not null)
        {
            return (byRef, null);
        }

        var byKey = rows.FirstOrDefault(r => r.Number == before.Number
                                             && string.Equals(r.SourcePath, before.SourcePath,
                                                 StringComparison.OrdinalIgnoreCase));
        return byKey is not null
            ? (byKey, "view_ref_изменился_после_перестроения_вид_найден_по_номеру_и_источнику")
            : (null, "вид_не_перечитан_после_перестроения");
    }

    /// <summary>All view rows of the drawing, or <c>null</c> when the collection cannot be read.</summary>
    /// <remarks>INVARIANT: a collection that cannot be read yields null, never an empty list — "no views" and
    /// "could not look" must not be the same answer when anchors are being compared.
    /// History: docs/decisions/drawings.md#rebuild-moves-views</remarks>
    private IReadOnlyList<DrawingViewRowDto>? TryReadAllViewRows(DocumentEntry document)
    {
        try
        {
            var views = Api7Views.Of(RequireDrawing7(document));
            return views is null ? null : ReadViewRows(document, views);
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            return null;
        }
    }

    private static ViewAnchor ToAnchor(DrawingViewRowDto row) =>
        new(row.Number, row.SourcePath, row.X, row.Y);

    /// <summary>Enumerate the views of a drawing as rows re-read from the document.</summary>
    public ListDrawingViewsResult ListDrawingViews(ListDrawingViewsCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        if (document.Kind != DocumentKind.Drawing)
        {
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» имеет тип {document.Kind}: перечень видов применим только к чертежу.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = document.Kind.ToString() });
        }

        var drawing7 = RequireDrawing7(document);
        var views = Api7Views.Of(drawing7);
        if (views is null)
        {
            // INVARIANT: no view collection means the views were NOT read - an empty list with a success
            // level would read as "the drawing has no views".
            // History: docs/decisions/contracts.md#read-verification
            const string unavailable = "views_collection_unavailable — чертёж не отдал коллекцию видов";
            return new ListDrawingViewsResult(
                Array.Empty<DrawingViewRowDto>(),
                "IKompasDocument2D.ViewsAndLayersManager.Views",
                new[] { unavailable })
            {
                Verification = ReadVerification.Build(
                    "drawing_view_rows_read", false, "коллекция видов недоступна", new[] { unavailable }),
            };
        }

        var notes = new List<string>();
        var rows = ReadViewRows(document, views, notes);
        // The placement check is PUBLISHED, not only turned into a note: a client that changed the sheet
        // format needs the same named answer the view creation gives, otherwise «помещается» rests on the
        // absence of a warning and a silent empty list would pass for it.
        // History: docs/decisions/drawings.md#sheet-format
        var placement = CheckViewsWithinSheet(
            document,
            rows.Where(row => row.Number != 0)
                .Select(row => (ViewLabel(row.Name, row.Number), RowGabarit(row)))
                .ToList());
        notes.AddRange(placement.Notes);

        // INVARIANT: only a note naming what was NOT read becomes an unverified aspect. "view_outside_sheet"
        // is an ANSWER about the model (the view really lies outside the frame), not a gap in the read.
        // History: docs/decisions/contracts.md#read-verification
        var unread = notes
            .Where(note => note.StartsWith("view_gabarit_not_read", StringComparison.Ordinal)
                || note.StartsWith("views_within_sheet_not_measured", StringComparison.Ordinal)
                || note.StartsWith("view_contour_not_read", StringComparison.Ordinal)
                || note.StartsWith("view_geometry_not_read", StringComparison.Ordinal)
                || note.StartsWith("view_contour_view_not_read", StringComparison.Ordinal))
            .ToList();

        // INVARIANT: a completeness check names its expectation and observation, passed or not.
        // History: docs/decisions/contracts.md#read-check-expectation
        var checks = new List<NamedCheck>
        {
            ReadVerification.Check(
                "drawing_view_rows_read", unread.Count == 0, $"видов {rows.Count}",
                "строки всех видов чертежа прочитаны"),
            ReadVerification.Check(
                "view_contours_read",
                !unread.Any(note => note.StartsWith("view_contour", StringComparison.Ordinal)
                    || note.StartsWith("view_geometry", StringComparison.Ordinal)),
                string.Format(CultureInfo.InvariantCulture, "контуров {0} из {1}",
                    rows.Count(row => row.ContourMin is not null), rows.Count),
                "контуры всех видов чертежа прочитаны"),
        };
        if (placement.Check is { } sheetCheck)
        {
            checks.Add(sheetCheck);
        }

        return new ListDrawingViewsResult(rows, "IKompasDocument2D.ViewsAndLayersManager.Views", notes)
        {
            Verification = new VerificationDto(
                unread.Count == 0 ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                unread),
        };
    }

    /// <summary>Read the dimensions of a view WITHOUT creating any object.</summary>
    /// <remarks>INVARIANT: a pure read, and no RCW is held across a close-reopen cycle — the caller
    /// re-resolves the view on the TARGET document, so persistence is judged on the reopened file's
    /// dimension objects rather than a view-wide counter. DOC: <c>isymbols2dcontainer.html</c> —
    /// <c>IView</c> yields <c>LineDimensions</c>/<c>RadialDimensions</c>/<c>DiametralDimensions</c>;
    /// <c>ilinedimensions.html</c>; <c>idrawingobject_props.html</c>. LIMIT: the linear nominal is
    /// derived from the anchor points; radial and diametral read <c>Radius</c>.
    /// History: docs/decisions/drawings.md#dimensions-read</remarks>
    public ListDimensionsResult ListDimensions(ListDimensionsCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        if (document.Kind != DocumentKind.Drawing)
        {
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» имеет тип {document.Kind}: перечень размеров применим только к чертежу.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = document.Kind.ToString() });
        }

        var view = ResolveView(document, command.ViewRef);
        try
        {
            return ReadDimensions(view, command.Limit, ApplicationVersion(document));
        }
        finally
        {
            ComApartment.Release(view);
        }
    }

    /// <summary>Count the dimensions a view holds through the same container the read route uses.</summary>
    /// <remarks>INVARIANT: a collection that fails to read contributes zero instead of aborting the
    /// caller, so an unreadable collection can only lower the count. LIMIT: a view that does not answer
    /// QI(ISymbols2DContainer) counts as zero, so a scale change over such a view is not refused; the
    /// read route names the same unavailability.
    /// History: docs/decisions/drawings.md#view-scale-refused-with-dimensions</remarks>
    private static int CountViewDimensions(ISymbols2DContainer container) =>
        (SafeInt(() => (container.LineDimensions as ILineDimensions)?.Count ?? 0) ?? 0)
        + (SafeInt(() => (container.RadialDimensions as IRadialDimensions)?.Count ?? 0) ?? 0)
        + (SafeInt(() => (container.DiametralDimensions as IDiametralDimensions)?.Count ?? 0) ?? 0);

    private ListDimensionsResult ReadDimensions(IView view, int limit, string applicationVersion)
    {
        const string route =
            "IView(QI ISymbols2DContainer).LineDimensions/RadialDimensions/DiametralDimensions "
            + "→ IDrawingObjects.Count/Item → ILineDimension/IRadialDimension/IDiametralDimension";

        const string containerUnavailable =
            "dimension_container_unavailable — вид не отвечает QI(ISymbols2DContainer)";
        var container = view as ISymbols2DContainer;
        if (container is null)
        {
            return new ListDimensionsResult(
                Array.Empty<DimensionReadingDto>(), route, new[] { containerUnavailable })
            {
                Verification = ReadVerification.Build(
                    "view_dimensions_read", false, "коллекции размеров недоступны",
                    new[] { containerUnavailable }),
            };
        }

        var rows = new List<DimensionReadingDto>();
        var notes = new List<string>();
        var v25 = ApplicationVersionGate.V25Members(applicationVersion);
        var unavailable = new List<string>();
        if (!v25)
        {
            unavailable.Add(ApplicationVersionGate.V25MembersUnavailable(
                new[] { "sign_text" }, applicationVersion));
        }

        var lines = container.LineDimensions as ILineDimensions;
        var radial = container.RadialDimensions as IRadialDimensions;
        var diametral = container.DiametralDimensions as IDiametralDimensions;
        var angular = container.AngleDimensions as IAngleDimensions;
        var expected = (lines is null ? 0 : SafeInt(() => lines.Count) ?? 0)
            + (radial is null ? 0 : SafeInt(() => radial.Count) ?? 0)
            + (diametral is null ? 0 : SafeInt(() => diametral.Count) ?? 0)
            + (angular is null ? 0 : SafeInt(() => angular.Count) ?? 0);
        ReadLinearDimensions(lines, rows, notes, limit, v25);
        ReadRadialDimensions(radial, rows, notes, limit, v25);
        ReadDiametralDimensions(diametral, rows, notes, limit, v25);
        ReadAngularDimensions(angular, rows, notes, limit, v25);

        if (rows.Count == 0)
        {
            notes.Add(DimensionsEmptyNote + " — в виде нет ни одного размера (пустая коллекция)");
        }

        // INVARIANT: the level describes the ROWS, not the call: a collection that did not answer or a row
        // that did not read leaves the answer shorter than the collection, and the level drops. `limit`
        // truncation is what the client ASKED for, so it is counted as read.
        // History: docs/decisions/contracts.md#read-verification
        var read = lines is not null && radial is not null && diametral is not null && angular is not null
            && rows.Count == Math.Min(expected, limit);
        var aspects = notes
            .Where(note => !note.StartsWith(DimensionsEmptyNote, StringComparison.Ordinal))
            .Concat(unavailable)
            .ToList();
        return new ListDimensionsResult(rows, route, notes, unavailable.Count == 0 ? null : unavailable)
        {
            Verification = ReadVerification.Build(
                "view_dimensions_read",
                read,
                $"размеров {rows.Count} из {Math.Min(expected, limit)} ожидаемых; "
                + $"коллекции: линейных {(lines is null ? "нет" : "есть")}, "
                + $"радиальных {(radial is null ? "нет" : "есть")}, "
                + $"диаметральных {(diametral is null ? "нет" : "есть")}, "
                + $"угловых {(angular is null ? "нет" : "есть")}",
                aspects),
        };
    }

    /// <summary>The note that says the view holds no dimension: an ANSWER, not a gap, so it never becomes
    /// an unverified aspect.</summary>
    private const string DimensionsEmptyNote = "dimensions_empty";

    private void ReadLinearDimensions(
        ILineDimensions? collection, List<DimensionReadingDto> rows, List<string> notes, int limit, bool v25)
    {
        if (collection is null)
        {
            notes.Add("linear_dimensions_collection_unavailable");
            return;
        }

        var count = SafeInt(() => collection.Count) ?? 0;
        for (var i = 0; i < count && rows.Count < limit; i++)
        {
            ILineDimension? dim = null;
            try
            {
                dim = collection.get_LineDimension((object)i) as ILineDimension;
                if (dim is null)
                {
                    notes.Add($"linear[{i}]: Item вернул null");
                    continue;
                }

                var x1 = SafeDouble(() => dim.X1);
                var y1 = SafeDouble(() => dim.Y1);
                var x2 = SafeDouble(() => dim.X2);
                var y2 = SafeDouble(() => dim.Y2);
                var value = (x1 is { } a && y1 is { } b && x2 is { } c && y2 is { } d)
                    ? (double?)Math.Sqrt(((c - a) * (c - a)) + ((d - b) * (d - b)))
                    : null;
                var x3 = SafeDouble(() => dim.X3);
                var y3 = SafeDouble(() => dim.Y3);
                var (nominal, caption, overridden, signText) = ReadDimensionText(dim, v25);
                var textFields = ReadDimensionTextFields(dim);
                var (textType, shelfAngle, shelfLength) = ReadDimensionParams(dim);
                rows.Add(new DimensionReadingDto
                {
                    Kind = "linear",
                    DrawingObjectType = SafeInt(() => (int)dim.DrawingObjectType),
                    Valid = SafeBool(() => dim.Valid),
                    ValueMm = value,
                    NominalMm = nominal,
                    Caption = caption,
                    CaptionOverridden = overridden,
                    SignText = signText,
                    Point1 = (x1 is { } p && y1 is { } q) ? new[] { p, q } : null,
                    Point2 = (x2 is { } p2 && y2 is { } q2) ? new[] { p2, q2 } : null,
                    PositionMm = (x3 is { } px && y3 is { } py) ? new[] { px, py } : null,
                    Prefix = textFields.Prefix,
                    Suffix = textFields.Suffix,
                    Sign = textFields.Sign,
                    Tolerance = textFields.Tolerance,
                    ToleranceOn = textFields.ToleranceOn,
                    DeviationOn = textFields.DeviationOn,
                    HighDeviationMm = textFields.HighDeviationMm,
                    LowDeviationMm = textFields.LowDeviationMm,
                    DeviationType = textFields.DeviationType,
                    Accuracy = textFields.Accuracy,
                    TextType = textType,
                    ShelfAngleDeg = shelfAngle,
                    ShelfLengthMm = shelfLength,
                });
            }
            catch (COMException ex)
            {
                notes.Add($"linear[{i}]: {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(dim);
            }
        }
    }

    private void ReadRadialDimensions(
        IRadialDimensions? collection, List<DimensionReadingDto> rows, List<string> notes, int limit, bool v25)
    {
        if (collection is null)
        {
            notes.Add("radial_dimensions_collection_unavailable");
            return;
        }

        var count = SafeInt(() => collection.Count) ?? 0;
        for (var i = 0; i < count && rows.Count < limit; i++)
        {
            IRadialDimension? dim = null;
            try
            {
                dim = collection.get_RadialDimension((object)i) as IRadialDimension;
                if (dim is null)
                {
                    notes.Add($"radial[{i}]: Item вернул null");
                    continue;
                }

                var xc = SafeDouble(() => dim.Xc);
                var yc = SafeDouble(() => dim.Yc);
                var (nominal, caption, overridden, signText) = ReadDimensionText(dim, v25);
                // Point2 is a shelf point only while the caption is on a shelf; TextType is the
                // documented switch (idimensionparams_texttype.html).
                // History: docs/decisions/drawings.md#dimension-position-radial
                var onShelf = dim is IDimensionParams parameters
                    && SafeInt(() => (int)parameters.TextType) == (int)ksDimensionTextTypeEnum.ksDTPOnShelf;
                var shelfX = onShelf ? SafeDouble(() => dim.ShelfX) : null;
                var shelfY = onShelf ? SafeDouble(() => dim.ShelfY) : null;
                var textFields = ReadDimensionTextFields(dim);
                var (textType, shelfAngle, shelfLength) = ReadDimensionParams(dim);
                rows.Add(new DimensionReadingDto
                {
                    Kind = "radial",
                    DrawingObjectType = SafeInt(() => (int)dim.DrawingObjectType),
                    Valid = SafeBool(() => dim.Valid),
                    ValueMm = SafeDouble(() => dim.Radius),
                    NominalMm = nominal,
                    Caption = caption,
                    CaptionOverridden = overridden,
                    SignText = signText,
                    Point1 = (xc is { } p && yc is { } q) ? new[] { p, q } : null,
                    Point2 = (shelfX is { } sx && shelfY is { } sy) ? new[] { sx, sy } : null,
                    PositionMm = onShelf && shelfX is { } px && shelfY is { } py
                        ? new[] { px, py }
                        : null,
                    Prefix = textFields.Prefix,
                    Suffix = textFields.Suffix,
                    Sign = textFields.Sign,
                    Tolerance = textFields.Tolerance,
                    ToleranceOn = textFields.ToleranceOn,
                    DeviationOn = textFields.DeviationOn,
                    HighDeviationMm = textFields.HighDeviationMm,
                    LowDeviationMm = textFields.LowDeviationMm,
                    DeviationType = textFields.DeviationType,
                    Accuracy = textFields.Accuracy,
                    TextType = textType,
                    ShelfAngleDeg = shelfAngle,
                    ShelfLengthMm = shelfLength,
                });
            }
            catch (COMException ex)
            {
                notes.Add($"radial[{i}]: {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(dim);
            }
        }
    }

    private void ReadDiametralDimensions(
        IDiametralDimensions? collection, List<DimensionReadingDto> rows, List<string> notes, int limit, bool v25)
    {
        if (collection is null)
        {
            notes.Add("diametral_dimensions_collection_unavailable");
            return;
        }

        var count = SafeInt(() => collection.Count) ?? 0;
        for (var i = 0; i < count && rows.Count < limit; i++)
        {
            IDiametralDimension? dim = null;
            try
            {
                dim = collection.get_DiametralDimension((object)i) as IDiametralDimension;
                if (dim is null)
                {
                    notes.Add($"diametral[{i}]: Item вернул null");
                    continue;
                }

                var xc = SafeDouble(() => dim.Xc);
                var yc = SafeDouble(() => dim.Yc);
                var (nominal, caption, overridden, signText) = ReadDimensionText(dim, v25);
                var textFields = ReadDimensionTextFields(dim);
                var (textType, shelfAngle, shelfLength) = ReadDimensionParams(dim);
                rows.Add(new DimensionReadingDto
                {
                    Kind = "diametral",
                    DrawingObjectType = SafeInt(() => (int)dim.DrawingObjectType),
                    Valid = SafeBool(() => dim.Valid),
                    ValueMm = SafeDouble(() => dim.Radius),
                    NominalMm = nominal,
                    Caption = caption,
                    CaptionOverridden = overridden,
                    SignText = signText,
                    Point1 = (xc is { } p && yc is { } q) ? new[] { p, q } : null,
                    Point2 = null,
                    Prefix = textFields.Prefix,
                    Suffix = textFields.Suffix,
                    Sign = textFields.Sign,
                    Tolerance = textFields.Tolerance,
                    ToleranceOn = textFields.ToleranceOn,
                    DeviationOn = textFields.DeviationOn,
                    HighDeviationMm = textFields.HighDeviationMm,
                    LowDeviationMm = textFields.LowDeviationMm,
                    DeviationType = textFields.DeviationType,
                    Accuracy = textFields.Accuracy,
                    TextType = textType,
                    ShelfAngleDeg = shelfAngle,
                    ShelfLengthMm = shelfLength,
                });
            }
            catch (COMException ex)
            {
                notes.Add($"diametral[{i}]: {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(dim);
            }
        }
    }

    private void ReadAngularDimensions(
        IAngleDimensions? collection, List<DimensionReadingDto> rows, List<string> notes, int limit, bool v25)
    {
        if (collection is null)
        {
            notes.Add("angular_dimensions_collection_unavailable");
            return;
        }

        var count = SafeInt(() => collection.Count) ?? 0;
        for (var i = 0; i < count && rows.Count < limit; i++)
        {
            IAngleDimension? dim = null;
            try
            {
                dim = collection.get_AngleDimension((object)i);
                if (dim is null)
                {
                    notes.Add($"angular[{i}]: Item вернул null");
                    continue;
                }

                var (nominal, caption, overridden, signText) = ReadDimensionText(dim, v25);
                var textFields = ReadDimensionTextFields(dim);
                var (textType, shelfAngle, shelfLength) = ReadDimensionParams(dim);
                var xc = SafeDouble(() => dim.Xc);
                var yc = SafeDouble(() => dim.Yc);
                var x3 = SafeDouble(() => dim.X3);
                var y3 = SafeDouble(() => dim.Y3);
                var valueDeg = dim is KompasAPI7.IDimensionText angleText
                    ? SafeDouble(() => angleText.NominalValue)
                    : null;
                rows.Add(new DimensionReadingDto
                {
                    Kind = "angular",
                    DrawingObjectType = SafeInt(() => (int)dim.DrawingObjectType),
                    Valid = SafeBool(() => dim.Valid),
                    ValueDeg = valueDeg ?? nominal,
                    Caption = caption,
                    CaptionOverridden = overridden,
                    SignText = signText,
                    Point1 = (xc is { } p && yc is { } q) ? new[] { p, q } : null,
                    Point2 = SafePair(() => dim.X1, () => dim.Y1),
                    PositionMm = (x3 is { } px && y3 is { } py) ? new[] { px, py } : null,
                    Prefix = textFields.Prefix,
                    Suffix = textFields.Suffix,
                    Sign = textFields.Sign,
                    Tolerance = textFields.Tolerance,
                    ToleranceOn = textFields.ToleranceOn,
                    DeviationOn = textFields.DeviationOn,
                    HighDeviationMm = textFields.HighDeviationMm,
                    LowDeviationMm = textFields.LowDeviationMm,
                    DeviationType = textFields.DeviationType,
                    Accuracy = textFields.Accuracy,
                    TextType = textType,
                    ShelfAngleDeg = shelfAngle,
                    ShelfLengthMm = shelfLength,
                });
            }
            catch (COMException ex)
            {
                notes.Add($"angular[{i}]: {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(dim);
            }
        }
    }

    /// <summary>Add a dimension to a view and re-read it from the dimension object.</summary>
    /// <remarks>DOC: <c>isymbols2dcontainer.html</c> (the container is obtained from an <c>IView</c>),
    /// <c>ilinedimensions_add.html</c>, <c>iradialdimensions_add.html</c>,
    /// <c>idiametraldimensions_add.html</c>. Each <c>Add()</c> takes no arguments and returns an object
    /// whose coordinates are then set. LIMIT: the dimension attaches to view POINTS, not to model
    /// topology — associativity of the dimension to the model is NOT claimed (help documents view
    /// points, not a topological binding).
    /// History: docs/decisions/drawings.md#dimensions</remarks>
    public AddDimensionResult AddDimension(AddDimensionCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        var view = ResolveView(document, command.ViewRef);
        try
        {
            return AddDimensionCore(document, command, view);
        }
        finally
        {
            // The RCW came from ResolveView's own collection read; the registry holds only its address.
            ComApartment.Release(view);
        }
    }

    private AddDimensionResult AddDimensionCore(DocumentEntry document, AddDimensionCommand command, IView view)
    {
        var kind = command.DimensionType.Trim().ToLowerInvariant();
        var container = view as ISymbols2DContainer
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Вид не приводится к ISymbols2DContainer: контейнер размеров для него недостижим.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["view_ref"] = command.ViewRef });

        EnsurePoints(command.Point1, "point1");
        var p1 = command.Point1;
        var p2 = command.Point2;
        var position = command.Position;

        // The server places a linear/radial dimension outside the read contour only when the client gave
        // no position: an explicit position is the client's layout and is never shifted.
        // History: docs/decisions/drawings.md#dim-placement
        var placementNotes = new List<string>();
        IReadOnlyList<double>? computedPosition = null;
        if (position is null && kind is "linear" or "radial")
        {
            (computedPosition, var placementReadNotes) = AutoPosition(document, view, container, kind, p1, p2);
            placementNotes.AddRange(placementReadNotes);
        }

        // The caption boxes are taken BEFORE the write: the one the sheet gains is the new caption, and the
        // warning compares that box with everything else. A sheet that cannot be read costs the warning.
        // History: docs/decisions/drawings.md#text-overlap
        var captionsBefore = CaptionsBeforePlacement(document);

        switch (kind)
        {
            case "linear":
            {
                if (p2 is not { Count: >= 2 })
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Линейный размер требует point2: без второй точки расстояние не определено.",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?> { ["dimension_type"] = kind });
                }

                var dims = container.LineDimensions
                    ?? throw NoCollection(kind);
                var dim = dims.Add()
                    ?? throw AddReturnedNull(kind);
                try
                {
                    dim.X1 = p1[0];
                    dim.Y1 = p1[1];
                    dim.X2 = p2[0];
                    dim.Y2 = p2[1];
                    var linePosition = position ?? computedPosition;
                    if (linePosition is { Count: >= 2 })
                    {
                        dim.X3 = linePosition[0];
                        dim.Y3 = linePosition[1];
                    }

                    ApplyDimensionText(dim, command);
                    ConfirmUpdate(dim.Update(), kind);
                    var valueMm = Distance(p1, p2);
                    var row = ReadLineDimension(document, dim, "linear", valueMm);
                    RefusePointMismatch(document, p1, p2, row);
                    BumpRevision(document, "drawing.add_dimension");
                    return FinishDimension(row, valueMm, document, captionsBefore,
                        placementNotes: placementNotes, request: command);
                }
                finally
                {
                    ComApartment.Release(dim);
                }
            }

            case "radial":
            case "diametral":
            {
                // INVARIANT: a view dimension's anchor points are in VIEW mm and the kernel scales them,
                // but Radius is taken AS IS in SHEET mm (MEASURED — see
                // docs/decisions/drawings.md#drawing-dimensions-scale). The arithmetic lives in
                // ViewDimensionScale, so it is exercised without КОМПАС.
                var isRadial = kind == "radial";
                var shelfPosition = isRadial ? position ?? computedPosition : null;
                var scale = ReadViewScale(view);
                var modelRadius = command.ValueMm ?? DeriveRadius(command);
                var sheetRadius = ViewDimensionScale.SheetRadius(modelRadius, scale);
                var nominal = ViewDimensionScale.Nominal(modelRadius, isRadial);
                var writeNominal = ViewDimensionScale.NominalMustBeWritten(scale);

                // MEASURED: writing ShelfAngle also changes IDiametralDimension.Angle to that angle, so
                // position and angle_deg are two descriptions of one quantity; asking for both is refused.
                if (!isRadial && position is { Count: >= 2 } && command.AngleDeg is not null)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Диаметральному нельзя одновременно задать position и angle_deg: измерено, что "
                        + "полка пишет ShelfAngle и ядро отражает его в Angle размерной линии. Задайте "
                        + "position (полка) либо angle_deg (поворот без полки).",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["dimension_type"] = kind,
                            ["position"] = new[] { position[0], position[1] },
                            ["angle_deg"] = command.AngleDeg,
                        });
                }

                // DOC: IDimensionParams (extra interface of IDiametralDimension) publishes
                // TextType/ShelfAngle/ShelfLength; the diametral type has no ShelfX/ShelfY.
                // History: docs/decisions/drawings.md#dimension-position-diametral
                if (!isRadial && position is { Count: >= 2 }
                    && Math.Sqrt(((position[0] - p1[0]) * (position[0] - p1[0]))
                        + ((position[1] - p1[1]) * (position[1] - p1[1]))) <= 1e-6)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "position диаметрального размера совпадает с его центром: полке нужен ненулевой "
                        + "вынос, иначе надпись останется в центре.",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["dimension_type"] = kind,
                            ["position"] = new[] { position[0], position[1] },
                        });
                }

                // DOC: idiametraldimension_angle.html — Angle is the documented way to turn a diametral
                // dimension's line; no other type publishes it, so a request on another type is refused
                // BEFORE the collection is touched.
                if (command.AngleDeg is not null && isRadial)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "angle_deg опубликован только для diametral: справка v24 документирует Angle у "
                        + "IDiametralDimension; у IRadialDimension угол размерной линии не документирован, а "
                        + "положение задаётся полкой position (ShelfX/ShelfY).",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?>
                        {
                            ["dimension_type"] = kind,
                            ["supported_for"] = new[] { "diametral" },
                        });
                }

                double centreX = p1[0];
                double centreY = p1[1];

                bool updated;
                double? readRadius;
                double? readNumber = null;
                double? readXc;
                double? readYc;
                double? readShelfX = null;
                double? readShelfY = null;
                double? readAngle = null;
                double? readShelfAngle = null;
                double? readShelfLength = null;
                string? readTextType = null;
                DimensionTextFields readTextFields = default;
                if (isRadial)
                {
                    var collection = container.RadialDimensions;
                    if (collection is null)
                    {
                        throw NoCollection(kind);
                    }

                    var radial = collection.Add() ?? throw AddReturnedNull(kind);
                    try
                    {
                        radial.Xc = centreX;
                        radial.Yc = centreY;
                        radial.Radius = sheetRadius;
                        if (writeNominal)
                        {
                            SetDimensionNominal(radial, nominal);
                        }

                        if (isRadial && position is null && computedPosition is not null)
                        {
                            // MEASURED: a radial caption runs from the shelf's far end TOWARDS the
                            // contour; the default shelf must clear the caption's own width, which is
                            // published only by the created dimension after its first Update.
                            // History: docs/decisions/drawings.md#dim-placement
                            radial.Update();
                            var captionWidth = radial is KompasAPI7.IDimensionText
                                && radial is IDimensionTextTwin widthTwin
                                ? SafeDouble(() => widthTwin.get_Width())
                                : null;
                            if (captionWidth is > 0)
                            {
                                (var adjusted, var adjustedNotes) = AutoPosition(
                                    document, view, container, "radial", p1, p2,
                                    captionWidth.Value + TextOverlapRule.ShelfInsetMm);
                                placementNotes.AddRange(adjustedNotes);
                                if (adjusted is not null)
                                {
                                    shelfPosition = adjusted;
                                }
                            }
                        }

                        if (shelfPosition is { Count: >= 2 })
                        {
                            if (radial is IDimensionParams dimensionParams)
                            {
                                dimensionParams.TextType = ksDimensionTextTypeEnum.ksDTPOnShelf;
                            }

                            radial.ShelfX = shelfPosition[0];
                            radial.ShelfY = shelfPosition[1];
                        }

                        ApplyDimensionText(radial, command);
                        updated = radial.Update();
                        readNumber = writeNominal ? ReadDimensionNumber(radial) : null;
                        readRadius = SafeDouble(() => radial.Radius);
                        readXc = SafeDouble(() => radial.Xc);
                        readYc = SafeDouble(() => radial.Yc);
                        readShelfX = SafeDouble(() => radial.ShelfX);
                        readShelfY = SafeDouble(() => radial.ShelfY);
                        (readTextType, readShelfAngle, readShelfLength) =
                            ReadDimensionParams(radial);
                        readTextFields = ReadDimensionTextFields(radial);
                    }
                    finally
                    {
                        ComApartment.Release(radial);
                    }
                }
                else
                {
                    var collection = container.DiametralDimensions;
                    if (collection is null)
                    {
                        throw NoCollection(kind);
                    }

                    var diametral = collection.Add() ?? throw AddReturnedNull(kind);
                    try
                    {
                        diametral.Xc = centreX;
                        diametral.Yc = centreY;
                        diametral.Radius = sheetRadius;
                        if (command.AngleDeg is double wantedAngle)
                        {
                            // DOC: idiametraldimension_angle.html — the property is read/write and takes
                            // effect after Update(); the value is re-read below, never assumed.
                            ((IDiametralDimension)diametral).Angle = wantedAngle;
                        }

                        if (writeNominal)
                        {
                            SetDimensionNominal(diametral, nominal);
                        }

                        // DOC: IDimensionParams.TextType = ksDTPOnShelf plus ShelfAngle/ShelfLength is
                        // the documented caption position route for a diametral dimension.
                        // History: docs/decisions/drawings.md#dimension-position-diametral
                        if (position is { Count: >= 2 } && diametral is IDimensionParams diametralParams)
                        {
                            var dx = position[0] - centreX;
                            var dy = position[1] - centreY;
                            var lengthView = Math.Sqrt((dx * dx) + (dy * dy));
                            var shelfAngle = Math.Atan2(dy, dx) * 180d / Math.PI;
                            var lengthSheet = lengthView * scale;
                            diametralParams.TextType = ksDimensionTextTypeEnum.ksDTPOnShelf;
                            diametralParams.ShelfAngle = shelfAngle;
                            // MEASURED: ShelfLength is in SHEET millimetres, like Radius, while the
                            // requested position is in view millimetres.
                            diametralParams.ShelfLength = lengthSheet;
                            readShelfAngle = shelfAngle;
                            readShelfLength = lengthSheet;
                        }

                        ApplyDimensionText(diametral, command);
                        updated = diametral.Update();
                        if (command.AngleDeg is double requestedAngle)
                        {
                            // INVARIANT: compare by turn: the kernel normalises the angle to [0, 360),
                            // so -65 and 295 are one angle. MEASURED: -65 reads back 294.99999999994.
                            // History: docs/decisions/drawings.md#dimension-angle
                            readAngle = SafeDouble(() => ((IDiametralDimension)diametral).Angle);
                            if (readAngle is null || !ViewDimensionScale.NearAngle(readAngle.Value, requestedAngle))
                            {
                                // The dimension IS placed; the angle is not what was asked, and the revision
                                // must follow the change before the refusal names it.
                                BumpRevision(document, "drawing.add_dimension");
                                throw new KompasContractException(
                                    ErrorCodes.VerificationFailed,
                                    "Диаметральный размер поставлен, но угол его размерной линии не совпал с "
                                    + $"заданным: прочитано {(readAngle is null ? "ничего" : readAngle.Value.ToString(CultureInfo.InvariantCulture))}, "
                                    + $"задано {requestedAngle.ToString(CultureInfo.InvariantCulture)}. Размер "
                                    + "остался на листе (частичный эффект).",
                                    RetryPolicy.SameOperationId,
                                    partialEffects: true,
                                    details: new Dictionary<string, object?>
                                    {
                                        ["dimension_type"] = kind,
                                        ["requested_angle_deg"] = requestedAngle,
                                        ["read_angle_deg"] = readAngle,
                                    });
                            }
                        }
                        readNumber = writeNominal ? ReadDimensionNumber(diametral) : null;
                        readRadius = SafeDouble(() => diametral.Radius);
                        readXc = SafeDouble(() => diametral.Xc);
                        readYc = SafeDouble(() => diametral.Yc);
                        readAngle = SafeDouble(() => ((IDiametralDimension)diametral).Angle);
                        (readTextType, readShelfAngle, readShelfLength) =
                            ReadDimensionParams(diametral);
                        readTextFields = ReadDimensionTextFields(diametral);
                    }
                    finally
                    {
                        ComApartment.Release(diametral);
                    }
                }

                ConfirmUpdate(updated, kind);
                if (!isRadial && position is { Count: >= 2 })
                {
                    var wantedDx = position[0] - centreX;
                    var wantedDy = position[1] - centreY;
                    var wantedLength = Math.Sqrt((wantedDx * wantedDx) + (wantedDy * wantedDy));
                    var wantedLengthSheet = wantedLength * scale;
                    // MEASURED: writing ShelfAngle sets IDiametralDimension.Angle; the caption lands at
                    // the requested vector. ShelfAngle read back can differ on an off-origin centre, so
                    // verification uses Angle; the shelf field is still reported as read.
                    var wantedLineAngle = Math.Atan2(wantedDy, wantedDx) * 180d / Math.PI;
                    if (readAngle is null
                        || Math.Abs(ViewDimensionScale.TurnDifference(readAngle.Value, wantedLineAngle)) > 1e-4
                        || readShelfLength is null || Math.Abs(readShelfLength.Value - wantedLengthSheet) > 1e-6)
                    {
                        BumpRevision(document, "drawing.add_dimension");
                        throw new KompasContractException(
                            ErrorCodes.VerificationFailed,
                            "Диаметральный размер поставлен, но перечитанные угол размерной линии/длина полки "
                            + "расходятся с заданной position. Размер оставлен в документе (частичный эффект).",
                            RetryPolicy.SameOperationId,
                            partialEffects: true,
                            details: new Dictionary<string, object?>
                            {
                                ["dimension_type"] = kind,
                                ["requested_line_angle_deg"] = wantedLineAngle,
                                ["read_line_angle_deg"] = readAngle,
                                ["read_shelf_angle_deg"] = readShelfAngle,
                                ["requested_shelf_length_view_mm"] = wantedLength,
                                ["requested_shelf_length_sheet_mm"] = wantedLengthSheet,
                                ["read_shelf_length_sheet_mm"] = readShelfLength,
                            });
                    }
                }

                var requestedShelf = isRadial && shelfPosition is { Count: >= 2 } ? shelfPosition : null;
                var readShelf = isRadial && readShelfX is { } shelfX && readShelfY is { } shelfY
                    ? new[] { shelfX, shelfY }
                    : null;
                RefuseDimensionMismatch(kind, document, centreX, centreY, sheetRadius, nominal, writeNominal,
                    readXc, readYc, readRadius, readNumber, requestedShelf, readShelf);
                var value = readRadius is { } read ? ViewDimensionScale.ModelRadius(read, scale) : readRadius;
                var label = isRadial ? "radial" : "diametral";
                var row = new DimensionRowDto
                {
                    DimensionRef = References.Register(
                        "dimension", document.Id, document.Revision,
                        payload: null, persistentFeatureId: null).Id,
                    Kind = label,
                    ValueMm = value,
                    // The number the drawing SHOWS: read from the caption when the server wrote it, and the
                    // documented 2×radius / radius otherwise. ValueMm stays the measured GEOMETRY (a radius).
                    NominalMm = readNumber ?? nominal,
                    Point1 = new[] { centreX, centreY },
                    // The shelf point READ BACK from the dimension object; a diametral has no ShelfX/Y and
                    // reports the shelf angle/length fields instead.
                    Point2 = isRadial && shelfPosition is { Count: >= 2 }
                        && readShelfX is { } sx && readShelfY is { } sy
                        ? new[] { sx, sy }
                        : null,
                    PositionMm = isRadial && shelfPosition is { Count: >= 2 }
                        && readShelfX is { } px && readShelfY is { } py
                        ? new[] { px, py }
                        : null,
                    Valid = updated,
                    Prefix = readTextFields.Prefix,
                    Suffix = readTextFields.Suffix,
                    Sign = readTextFields.Sign,
                    Tolerance = readTextFields.Tolerance,
                    ToleranceOn = readTextFields.ToleranceOn,
                    DeviationOn = readTextFields.DeviationOn,
                    HighDeviationMm = readTextFields.HighDeviationMm,
                    LowDeviationMm = readTextFields.LowDeviationMm,
                    DeviationType = readTextFields.DeviationType,
                    Accuracy = readTextFields.Accuracy,
                    TextType = readTextType,
                    ShelfAngleDeg = readShelfAngle,
                    ShelfLengthMm = readShelfLength,
                };
                BumpRevision(document, "drawing.add_dimension");
                return FinishDimension(row, value, document, captionsBefore, command.AngleDeg,
                    command.AngleDeg is null ? null : readAngle, placementNotes, command);
            }

            case "angular":
            {
                if (p2 is not { Count: >= 2 } || command.Point3 is not { Count: >= 2 } third)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Угловой размер требует point1 (вершину угла), point2 и point3 (по точке на "
                        + "каждой из его сторон).",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?> { ["dimension_type"] = kind });
                }

                var radius = Distance(p1, p2);
                if (radius <= 0)
                {
                    throw new KompasContractException(
                        ErrorCodes.InvalidArgument,
                        "Точка point2 совпала с вершиной point1: сторона угла не определена.",
                        RetryPolicy.Never,
                        details: new Dictionary<string, object?> { ["dimension_type"] = kind });
                }

                var angle1 = Math.Atan2(p2[1] - p1[1], p2[0] - p1[0]) * 180d / Math.PI;
                var angle2 = Math.Atan2(third[1] - p1[1], third[0] - p1[0]) * 180d / Math.PI;
                // Direction=false is counter-clockwise; choose the first ray so the smaller arc is drawn.
                var delta = ((angle2 - angle1) % 360d + 360d) % 360d;
                if (delta > 180d)
                {
                    (angle1, angle2) = (angle2, angle1);
                }

                var collection = container.AngleDimensions ?? throw NoCollection(kind);
                var dim = collection.Add(DrawingObjectTypeEnum.ksDrADimension)
                    ?? throw AddReturnedNull(kind);
                try
                {
                    var scale = ReadViewScale(view);
                    dim.Xc = p1[0];
                    dim.Yc = p1[1];
                    // DOC: IAngleDimension.Radius is in sheet mm like the radial/diametral Radius
                    // (the anchor points Xc/Yc are in view mm, as for the other view dimensions).
                    dim.Radius = radius * scale;
                    dim.Angle1 = angle1;
                    dim.Angle2 = angle2;
                    dim.Direction = false;
                    dim.X1 = p1[0] + (radius * Math.Cos(angle1 * Math.PI / 180d));
                    dim.Y1 = p1[1] + (radius * Math.Sin(angle1 * Math.PI / 180d));
                    dim.X2 = p1[0] + (radius * Math.Cos(angle2 * Math.PI / 180d));
                    dim.Y2 = p1[1] + (radius * Math.Sin(angle2 * Math.PI / 180d));
                    if (position is { Count: >= 2 })
                    {
                        dim.X3 = position[0];
                        dim.Y3 = position[1];
                    }

                    ApplyDimensionText(dim, command);
                    ConfirmUpdate(dim.Update(), kind);

                    var readAngle = SafeDouble(() => dim.Angle1);
                    var readValue = dim is KompasAPI7.IDimensionText text
                        ? SafeDouble(() => text.NominalValue)
                        : null;
                    var row = new DimensionRowDto
                    {
                        DimensionRef = References.Register(
                            "dimension", document.Id, document.Revision, payload: null).Id,
                        Kind = kind,
                        ValueDeg = readValue,
                        NominalMm = null,
                        Point1 = SafePair(() => dim.Xc, () => dim.Yc),
                        Point2 = SafePair(() => dim.X1, () => dim.Y1),
                        Point3 = SafePair(() => dim.X2, () => dim.Y2),
                        PositionMm = SafePair(() => dim.X3, () => dim.Y3),
                        Valid = SafeBool(() => dim.Valid),
                    };
                    if (readAngle is null)
                    {
                        throw new KompasContractException(
                            ErrorCodes.VerificationFailed,
                            "Угловой размер поставлен, но угол его первой размерной линии не прочитан.",
                            RetryPolicy.SameOperationId,
                            partialEffects: true,
                            details: new Dictionary<string, object?>
                            {
                                ["dimension_type"] = kind,
                                ["requested_angle1_deg"] = angle1,
                                ["requested_angle2_deg"] = angle2,
                            });
                    }

                    BumpRevision(document, "drawing.add_dimension");
                    return FinishDimension(row, radius * scale, document, captionsBefore,
                        placementNotes: placementNotes, request: command);
                }
                finally
                {
                    ComApartment.Release(dim);
                }
            }

            default:
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Тип размера '{command.DimensionType}' не входит в опубликованный перечень: "
                    + "linear, radial, diametral, angular.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["dimension_type"] = command.DimensionType,
                        ["published_types"] = new[] { "linear", "radial", "diametral", "angular" },
                    });
        }
    }

    private AddDimensionResult FinishDimension(
        DimensionRowDto row, double? readValue, DocumentEntry document,
        IReadOnlyList<SheetText>? captionsBefore, double? requestedAngle = null, double? readAngle = null,
        IReadOnlyList<string>? placementNotes = null, AddDimensionCommand? request = null)
    {
        var checks = new List<NamedCheck>
        {
            new("dimension_read_back", readValue is not null,
                readValue?.ToString(CultureInfo.InvariantCulture), "число"),
        };
        if (request is not null)
        {
            AddDimensionTextChecks(checks, request, row);
        }
        if (requestedAngle is { } wantedAngle)
        {
            checks.Add(new("dimension_angle_read_back",
                readAngle is { } observedAngle && ViewDimensionScale.NearAngle(observedAngle, wantedAngle),
                readAngle?.ToString(CultureInfo.InvariantCulture),
                wantedAngle.ToString(CultureInfo.InvariantCulture)));
        }
        var unverified = new List<string>
        {
            "dimension_associativity_not_claimed — размер привязан к ТОЧКАМ вида, а не к топологии модели; "
            + "справка не документирует привязку размера к геометрии",
        };
        if (readValue is null)
        {
            unverified.Add("dimension_value_not_read — значение из объекта размера не прочитано");
        }

        if (placementNotes is not null)
        {
            unverified.AddRange(placementNotes);
        }

        // A caption that landed on another inscription WARNS: the dimension is placed, and moving it
        // is the client's decision. History: docs/decisions/drawings.md#text-overlap
        var (overlaps, warnings, geometryOverlaps, geometryNotes) = captionsBefore is null
            ? (Array.Empty<TextOverlapDto>(), (IReadOnlyList<string>?)null,
                Array.Empty<GeometryOverlapDto>(), (IReadOnlyList<string>)Array.Empty<string>())
            : OverlapsOfNewCaptions(document, captionsBefore, row.Kind);
        unverified.AddRange(geometryNotes);

        var verification = new VerificationDto(
            readValue is not null ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            checks,
            unverified);
        return new AddDimensionResult(row, verification,
            overlaps.Count > 0 ? overlaps : null, warnings, requestedAngle, readAngle,
            geometryOverlaps);
    }

    /// <summary>Checks that compare the requested caption fields with what the dimension read back.</summary>
    /// <remarks>DOC: <c>idimensiontext_props.html</c>, <c>idimensiontext_initdeviations.html</c> — a
    /// manually entered deviation clears the qualitet, so a qualitet check is skipped when deviations
    /// were also requested. History: docs/decisions/drawings.md#dimension-text</remarks>
    private static void AddDimensionTextChecks(
        List<NamedCheck> checks, AddDimensionCommand request, DimensionRowDto row)
    {
        if (request.Prefix is not null)
        {
            checks.Add(new NamedCheck("prefix_read_back", row.Prefix == request.Prefix,
                row.Prefix ?? "не прочитан", request.Prefix));
        }

        if (request.Suffix is not null)
        {
            checks.Add(new NamedCheck("suffix_read_back", row.Suffix == request.Suffix,
                row.Suffix ?? "не прочитан", request.Suffix));
        }

        if (request.Sign is int sign)
        {
            checks.Add(new NamedCheck("sign_read_back", row.Sign == sign,
                row.Sign?.ToString(CultureInfo.InvariantCulture) ?? "не прочитан",
                sign.ToString(CultureInfo.InvariantCulture)));
        }

        if (request.Tolerance is not null && request.HighDeviationMm is null
            && request.LowDeviationMm is null)
        {
            checks.Add(new NamedCheck("tolerance_read_back", row.Tolerance == request.Tolerance,
                row.Tolerance ?? "не прочитан", request.Tolerance));
        }

        if (request.ToleranceOn is bool toleranceOn)
        {
            checks.Add(new NamedCheck("tolerance_on_read_back", row.ToleranceOn == toleranceOn,
                row.ToleranceOn?.ToString() ?? "не прочитан", toleranceOn.ToString()));
        }

        if (request.HighDeviationMm is double high)
        {
            checks.Add(new NamedCheck("high_deviation_read_back",
                row.HighDeviationMm is { } readHigh && Math.Abs(readHigh - high) <= 1e-6,
                row.HighDeviationMm?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано",
                high.ToString(CultureInfo.InvariantCulture)));
        }

        if (request.LowDeviationMm is double low)
        {
            checks.Add(new NamedCheck("low_deviation_read_back",
                row.LowDeviationMm is { } readLow && Math.Abs(readLow - low) <= 1e-6,
                row.LowDeviationMm?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано",
                low.ToString(CultureInfo.InvariantCulture)));
        }

        if (request.DeviationOn is bool deviationOn)
        {
            checks.Add(new NamedCheck("deviation_on_read_back", row.DeviationOn == deviationOn,
                row.DeviationOn?.ToString() ?? "не прочитан", deviationOn.ToString()));
        }

        if (request.DeviationType is string deviationType)
        {
            checks.Add(new NamedCheck("deviation_type_read_back", row.DeviationType == deviationType,
                row.DeviationType ?? "не прочитан", deviationType));
        }

        if (request.Accuracy is int accuracy)
        {
            checks.Add(new NamedCheck("accuracy_read_back", row.Accuracy == accuracy,
                row.Accuracy?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано",
                accuracy.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Fill title-block cells and re-read them after <c>IStamp.Update()</c>.</summary>
    /// <remarks>DOC: <c>istamp_text.html</c> (read-only <c>Text(Id)</c>), <c>istamp_update.html</c>
    /// (<c>Update()</c> applies the parameters), <c>ikompasdocument_changed.html</c> (<c>Changed</c> is
    /// the kernel's modified-since-save flag), <c>itextitem_itemtype.html</c> (<c>ksTItHyperText</c>).
    /// LIMIT: the SDK reference does NOT document the numeric cell ids, and the documented
    /// <c>IStamp.IsCellPresent</c> is absent from the shipped interop — the caller supplies ids from the
    /// drawing's layout, and the tool re-reads each cell instead of pretending the write landed.
    /// History: docs/decisions/drawings.md#stamp-cells, #stamp-linked-cell</remarks>
    public SetTitleBlockResult SetTitleBlock(SetTitleBlockCommand command)
    {
        try
        {
            return SetTitleBlockCore(command);
        }
        catch (KompasContractException error) when (!CarriesDocumentChange(error))
        {
            // INVARIANT: EVERY answer of this tool says whether the document changed, so a refusal cannot
            // be read as "unknown, possibly written". No cell was written by this call; the kernel flag
            // was not read on this path, and an unknown flag is null, not false.
            throw WithDocumentChange(error, documentChanged: false, kompasBefore: null, kompasAfter: null);
        }
    }

    private SetTitleBlockResult SetTitleBlockCore(SetTitleBlockCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);

        // The kernel's own flag is read BEFORE the write, so the answer can show whether Update() alone
        // moved it while no cell changed — that must be named, not hidden.
        var kompasBefore = KompasDocumentChanged(document);

        if (command.Cells.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Список ячеек пуст: заполнять нечего.",
                RetryPolicy.Never);
        }

        var stamp = RequireStamp(document);
        var results = new List<TitleBlockCellDto>();

        // The identifier is a NUMBER in the vendor API (Text(Int32 Id)); a key that is not a bare decimal is
        // a contract violation, named with the offending key, and it is refused BEFORE the stamp is touched.
        // The parse itself lives in the domain, where the same rule is unit-tested without COM.
        // History: docs/decisions/drawings.md#stamp-cells
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (cellIdText, _) in command.Cells)
        {
            if (TitleBlockCells.ParseId(cellIdText) is not { } parsed)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Идентификатор ячейки '{cellIdText}' не число: IStamp.Text(Id) принимает Int32. Ключ — "
                    + "десятичный номер без кавычек и без имени графы; перечень годных номеров даёт "
                    + "kompas_get_title_block с пустым cell_ids.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["cell_id"] = cellIdText,
                        ["expected_form"] = "десятичный номер Int32 без кавычек и имени графы",
                    });
            }

            ids[cellIdText] = parsed;
        }

        // INVARIANT: what each cell READ BEFORE the write is kept, because "the literal did not land" and
        // "the literal landed as something else" are different outcomes and only the pre-write value tells
        // them apart. MEASURED: a cell filled from the model reads back its OLD value after the write and
        // after Update(); the document stays as it was, yet the revision and the dirty flag used to rise.
        // History: docs/decisions/drawings.md#stamp-linked-cell
        var before = new Dictionary<string, string?>(StringComparer.Ordinal);
        // The KIND of reference each cell held before the write: writing a literal over it replaces the
        // reference, and the client must learn that together with the old value.
        var links = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (cellIdText, _) in command.Cells)
        {
            var reading = ReadStampCell(stamp, ids[cellIdText]);
            before[cellIdText] = reading.Value;
            if (reading.Link is { } link)
            {
                links[cellIdText] = link;
            }
        }

        foreach (var (cellIdText, value) in command.Cells)
        {
            var cellId = ids[cellIdText];

            IText? cell = null;
            try
            {
                cell = stamp.get_Text(cellId) as IText;
                if (cell is null)
                {
                    results.Add(new TitleBlockCellDto(cellIdText, value, null, false));
                    continue;
                }

                cell.Str = value;
            }
            catch (COMException ex)
            {
                // A refusal in the middle of the write leaves an unknown model: the cells are read again
                // and the answer says what they now hold instead of claiming "nothing changed".
                var wroteSomething = AnyCellMoved(stamp, ids, before);
                throw WithDocumentChange(
                    new KompasContractException(
                        ErrorCodes.GeometryFailed,
                        $"Запись ячейки {cellId} в основную надпись бросила исключение: {ex.Message}",
                        RetryPolicy.SameOperationId,
                        hresult: ex.HResult,
                        details: new Dictionary<string, object?>
                        {
                            ["cell_id"] = cellId,
                            ["read_before"] = before,
                            ["cells_read_back"] = ReadCellsNow(stamp, ids),
                        }),
                    documentChanged: wroteSomething,
                    kompasBefore: kompasBefore,
                    kompasAfter: KompasDocumentChanged(document));
            }
            finally
            {
                ComApartment.Release(cell);
            }
        }

        // Update() is called because the help requires it for the written parameters to take effect.
        // MEASURED: its boolean is reported as a CHECK, not as the verdict — the same lesson as the view
        // scale above: across objects the boolean does not track whether the value actually landed.
        var updated = stamp.Update();

        // Read every cell back from the stamp: the write is confirmed by the document, not by the setter.
        var readBack = new List<TitleBlockCellDto>();
        foreach (var (cellIdText, value) in command.Cells)
        {
            var observed = ReadStampCellText(stamp, ids[cellIdText]);
            readBack.Add(new TitleBlockCellDto(cellIdText, value, observed, observed == value));
        }

        var matched = readBack.Count(r => r.Matched);
        // Which requested cells the document actually moved: a cell that reads back its PRE-WRITE value
        // was not written at all, and that is not a partial effect.
        var moved = readBack
            .Where(row => !string.Equals(row.ReadBack, before[row.CellId], StringComparison.Ordinal))
            .Select(row => row.CellId)
            .ToList();

        var kompasAfter = KompasDocumentChanged(document);

        // INVARIANT: "the document changed" is the comparison of the readings, never the setter's
        // success or Update()'s boolean. A repeated value leaves every cell as it was.
        var documentChanged = moved.Count > 0;

        var warnings = new List<string>();
        foreach (var (cellIdText, link) in links)
        {
            var row = readBack.First(r => string.Equals(r.CellId, cellIdText, StringComparison.Ordinal));
            if (!row.Matched || string.Equals(row.ReadBack, before[cellIdText], StringComparison.Ordinal))
            {
                continue;
            }

            // MEASURED: the scale cell of an associative drawing reads as `^(#3~1:1)…type=view…~`; writing
            // a literal over it replaced the expression, and the old response said nothing about it.
            warnings.Add(
                (string.Equals(link, StampCellLinkHyperText, StringComparison.Ordinal)
                    ? $"stamp_cell_{cellIdText}_link_replaced — ячейка {cellIdText} содержала ССЫЛКУ "
                    : $"stamp_cell_{cellIdText}_expression_replaced — ячейка {cellIdText} читалась ВЫРАЖЕНИЕМ ")
                + $"«{before[cellIdText] ?? "не прочитано"}» и записана литералом «{row.Requested}»: "
                + "ссылка (элемент текста ksTItHyperText) литералом не восстанавливается — вернуть её "
                + "можно только пересозданием вида или выражения, а значение в МОДЕЛИ от этой записи "
                + "не меняется");
        }

        // The layout is not readable before the write: the documented IStamp.IsCellPresent is absent from
        // the shipped interop, and the kernel accepts any id (measured: 9999 read back). A number outside
        // the measured range is NAMED as unchecked instead of being refused by a guess or passed silently.
        var outsideLayout = command.Cells.Keys
            .Where(key => ids[key] < 0 || ids[key] >= StampCellScanLimit)
            .ToList();
        if (outsideLayout.Count > 0)
        {
            warnings.Add(
                "cell_id_outside_layout_not_checked — номер(а) " + string.Join(", ", outsideLayout)
                + $" вне измеренного диапазона 0…{StampCellScanLimit - 1}: принадлежность раскладке до "
                + "записи НЕ проверена (документированный IStamp.IsCellPresent в поставляемом interop "
                + "отсутствует — LIMIT), а ядро принимает произвольный номер и читает его обратно "
                + "(измерено: id 9999). Проверьте номер по kompas_get_title_block.");
        }

        var checks = new List<NamedCheck>
        {
            new("update_returned_true", updated, updated.ToString(), "true"),
            new("cells_written", matched == readBack.Count,
                matched.ToString(CultureInfo.InvariantCulture),
                readBack.Count.ToString(CultureInfo.InvariantCulture)),
        };
        var unverified = new List<string>();
        var outcome = TitleBlockCells.Classify(readBack.Count, matched, moved.Count);
        if (outcome != TitleBlockWriteOutcome.Written)
        {
            // MEASURED: the write round-trips on a drawing created through the API7 route (IDocuments.Add)
            // and does NOT on one created through API5 ksCreateDocument — a property of the ROUTE, cause
            // not established. INVARIANT: a cell that did not read back is a FAILED operation.
            // INVARIANT: "the literal did not land anywhere" is answered WITHOUT a revision bump and
            // WITHOUT a dirty flag — the document is exactly what it was.
            // History: docs/decisions/drawings.md#stamp-cells, #stamp-linked-cell
            var mismatchedIds = readBack
                .Where(row => !row.Matched)
                .Select(row => row.CellId)
                .ToList();
            var mismatched = readBack
                .Where(row => !row.Matched)
                .Select(row => $"ячейка {row.CellId}: записано «{row.Requested}», прочитано "
                               + $"«{row.ReadBack ?? "не прочитано"}»")
                .ToList();
            if (outcome == TitleBlockWriteOutcome.NoneAccepted)
            {
                throw new KompasContractException(
                    ErrorCodes.VerificationFailed,
                    "Ни одна ячейка не приняла литерал: " + string.Join("; ", mismatched)
                    + ". Ячейка (ячейки) читается тем же значением, что и ДО записи, значит её текст "
                    + "задаёт документ, а не клиент: в ассоциативном чертеже такие ячейки заполняются из "
                    + "модели, и литерал в них не держится. ДОКУМЕНТ НЕ ИЗМЕНЁН: ревизия "
                    + document.Revision.ToString(CultureInfo.InvariantCulture)
                    + ", признак изменения как до вызова. Выход: задавать значение в МОДЕЛИ "
                    + "(kompas_create_document name/marking, kompas_set_variable_value) либо заполнять "
                    + "ячейки, которые документ принимает (проверьте раскладку kompas_get_title_block).",
                    RetryPolicy.Never,
                    partialEffects: false,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["cells_requested"] = readBack.Count,
                        ["cells_matched"] = 0,
                        ["cells_moved"] = Array.Empty<string>(),
                        ["mismatched"] = mismatched,
                        ["read_before"] = before.ToDictionary(pair => pair.Key, pair => pair.Value),
                        ["revision_after"] = document.Revision,
                        ["document_changed"] = false,
                        ["kompas_document_changed_before"] = kompasBefore,
                        ["kompas_document_changed_after"] = kompasAfter,
                    });
            }

            if (outcome == TitleBlockWriteOutcome.UnchangedMixed)
            {
                // INVARIANT: a cell that already read the requested value did not change, so a call with
                // such cells and cells the document refuses moved NOTHING: no partial effect, no revision.
                var alreadyMatched = readBack
                    .Where(row => row.Matched)
                    .Select(row => row.CellId)
                    .ToList();
                // INVARIANT: "the document is unchanged" may only be said when the kernel flag did not
                // move either; a flag that Update() raised is named, never covered by the cell readings.
                var changeStatement = kompasBefore == false && kompasAfter == true
                    ? "ядро при этом пометило документ изменённым (IKompasDocument.Changed: false → true), "
                      + "хотя ни одна ячейка не изменилась: признак назван, ревизия Хоста не двигается"
                    : "ДОКУМЕНТ НЕ ИЗМЕНЁН: ревизия "
                      + document.Revision.ToString(CultureInfo.InvariantCulture)
                      + ", признак изменения как до вызова";
                throw new KompasContractException(
                    ErrorCodes.VerificationFailed,
                    "Ни одна ячейка не изменилась: ячейка(и) " + string.Join(", ", alreadyMatched)
                    + " уже имела(и) запрошенное значение, а ячейка(и) "
                    + string.Join(", ", mismatchedIds)
                    + " его не приняла(и): " + string.Join("; ", mismatched)
                    + ". " + changeStatement + ". Выход: задавать значение в МОДЕЛИ "
                    + "(kompas_create_document name/marking, kompas_set_variable_value) либо заполнять "
                    + "ячейки, которые документ принимает (проверьте раскладку kompas_get_title_block).",
                    RetryPolicy.Never,
                    partialEffects: false,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["cells_requested"] = readBack.Count,
                        ["cells_matched"] = matched,
                        ["cells_already_matched"] = alreadyMatched,
                        ["cells_moved"] = Array.Empty<string>(),
                        ["mismatched"] = mismatched,
                        ["read_before"] = before.ToDictionary(pair => pair.Key, pair => pair.Value),
                        ["revision_after"] = document.Revision,
                        ["document_changed"] = false,
                        ["kompas_document_changed_before"] = kompasBefore,
                        ["kompas_document_changed_after"] = kompasAfter,
                    });
            }

            BumpRevision(document, "drawing.set_title_block");
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                "Основная надпись записана не полностью: " + string.Join("; ", mismatched)
                + ". Записавшиеся ячейки остались в документе (частичный эффект): изменились "
                + string.Join(", ", moved) + ". Выход: прочитайте раскладку kompas_get_title_block — у "
                + "части ячеек текст задаётся выражением-параметром (например, масштаб ссылкой на вид), и "
                + "литерал его не заменяет; заполняйте ячейки, которые документ принимает.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["cells_requested"] = readBack.Count,
                    ["cells_matched"] = matched,
                    ["cells_moved"] = moved,
                    ["mismatched"] = mismatched,
                    ["read_before"] = before.ToDictionary(pair => pair.Key, pair => pair.Value),
                    ["revision_after"] = document.Revision,
                    ["document_changed"] = documentChanged,
                    ["kompas_document_changed_before"] = kompasBefore,
                    ["kompas_document_changed_after"] = kompasAfter,
                    ["warnings"] = warnings,
                });
        }

        unverified.Add(
            "stamp_cell_ids_not_documented — соответствие «наименование/обозначение/материал» номерам "
            + "ячеек справка не документирует; документированный IStamp.IsCellPresent в поставляемом "
            + "interop отсутствует (LIMIT), поэтому номер, которого нет в раскладке, до записи не "
            + "отвергается: ядро принимает произвольный номер и читает его обратно (измерено: id 9999). "
            + "Проверяйте номер по kompas_get_title_block.");

        // INVARIANT: on a drawing with an associative view the cells that follow the MODEL are refilled by a
        // rebuild (MEASURED: cell 1 read the part name and cell 2 was cleared), so a re-read straight after
        // Update() cannot promise durability. The link is named PER CELL, with the way out.
        // History: docs/decisions/drawings.md#stamp-cells-name
        if (HasAssociationViews(document))
        {
            var named = new List<string>();
            foreach (var row in readBack)
            {
                if (!int.TryParse(row.CellId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                {
                    continue;
                }

                var property = TitleBlockCells.ModelPropertyOf(id);
                if (property is null)
                {
                    continue;
                }

                named.Add(row.CellId);
                unverified.Add(
                    $"stamp_cell_{row.CellId}_follows_model — ячейка {row.CellId} на измеренной раскладке "
                    + $"основной надписи связана со СВОЙСТВОМ МОДЕЛИ {property}: при перестроении видов "
                    + "ядро перезаписывает её из модели (обозначение при пустом свойстве модели "
                    + "обнуляется), и записанный литерал в ней не держится. Справка v24 этого "
                    + "соответствия номеров не документирует. Выход: задать свойство модели при её "
                    + "создании (kompas_create_document, kind=part, name и marking) либо заполнить ячейку "
                    + "заново после перестроения");
            }

            if (named.Count == 0)
            {
                unverified.Add(
                    "stamp_cell_follows_model — у чертежа с ассоциативными видами ячейки основной надписи "
                    + "заполняются из свойств МОДЕЛИ (на измеренной раскладке: 1 - ksPart.name, 2 - "
                    + "ksPart.marking) и перезаписываются при перестроении; перечитывание сразу после "
                    + "Update() этого не обнаруживает. Выход: задать свойства модели при её создании либо "
                    + "заполнить ячейки заново после перестроения");
            }
        }

        var verification = new VerificationDto(
            matched == readBack.Count && matched > 0
                ? VerificationLevel.StructureChecked
                : VerificationLevel.CallReturned,
            checks,
            unverified);

        // INVARIANT: a write after which NO cell moved is not a change. The revision stays where it was
        // and the answer says document_changed=false — the client saw the opposite (a repeated value
        // answering succeeded with revision 3→4 and dirty=true) as a false "the document changed".
        // History: docs/decisions/drawings.md#stamp-linked-cell
        if (!documentChanged)
        {
            warnings.Add(
                "title_block_unchanged — ни одна запрошенная ячейка не изменилась: значения уже были "
                + "такими. Ревизия Хоста не поднимается, и этим вызовом документ не изменён "
                + "(document_changed=false)");
            if (kompasBefore == false && kompasAfter == true)
            {
                warnings.Add(
                    "kompas_document_changed_by_update — ядро пометило документ изменённым "
                    + "(IKompasDocument.Changed: false → true), хотя ни одна ячейка не изменилась: признак "
                    + "ядра назван, а не скрыт. Ревизия Хоста и его собственный признак изменения при этом "
                    + "не двигаются");
            }

            return new SetTitleBlockResult(readBack, verification, false, kompasBefore, kompasAfter,
                warnings.Count > 0 ? warnings : null);
        }

        BumpRevision(document, "drawing.set_title_block");
        return new SetTitleBlockResult(readBack, verification, true, kompasBefore, kompasAfter,
            warnings.Count > 0 ? warnings : null);
    }

    /// <summary>Write the drawing's technical requirements and apply them.</summary>
    /// <remarks>DOC: <c>idrawingdocument_technicaldemand.html</c> — <c>IDrawingDocument.TechnicalDemand</c>
    /// yields the <c>ITechnicalDemand</c> block; <c>itechnicaldemand_text.html</c> — <c>Text</c> is a
    /// read-only PROPERTY returning the block's <c>IText</c> (the text itself is written via
    /// <c>IText.Str</c>); <c>itechnicaldemand_update.html</c> — <c>Update()</c> applies the parameters;
    /// <c>itechnicaldemand_iscreated.html</c> — <c>IsCreated</c> reports whether the block is displayed.
    /// History: docs/decisions/drawings.md#technical-demand</remarks>
    public SetTechnicalDemandResult SetTechnicalDemand(SetTechnicalDemandCommand command)
    {
        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);

        var demand = RequireTechnicalDemand(document);
        IText? text = null;
        try
        {
            text = demand.Text as IText
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "ITechnicalDemand не отдал интерфейс текста (Text = null): блок недоступен.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["document_id"] = document.Id });

            text.Str = command.Text;
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Запись технических требований бросила исключение: {ex.Message}",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });
        }
        finally
        {
            ComApartment.Release(text);
        }

        // DOC: itechnicaldemand_autoplacement.html — AutoPlacement is a WRITABLE parameter applied by
        // Update(). It is set BEFORE Update() runs, so the kernel places the block itself while the
        // parameters are being applied, instead of the server guessing coordinates. A refused flag
        // write is not fatal here: the read below names the state it actually found. An EXPLICIT position
        // is the documented alternative and turns the flag off (MEASURED: the two are exclusive).
        // History: docs/decisions/drawings.md#technical-demand-placement
        var requestedPosition = command.Position is { Count: 4 } wanted ? wanted.ToArray() : null;
        try
        {
            if (requestedPosition is null)
            {
                demand.AutoPlacement = true;
            }
            else
            {
                demand.AutoPlacement = false;
                demand.BlocksGabarits = requestedPosition;
            }
        }
        catch (COMException)
        {
            // Named by the placement read; the flag is a parameter, not the verdict.
        }

        ConfirmUpdate(demand.Update(), "technical_demand");
        BumpRevision(document, "drawing.set_technical_demand");

        // INVARIANT: placement is never assumed from the flag write returning true — the block's
        // bounds and the sheet's free area are READ back and compared. MEASURED: the flag alone does
        // not relocate a block that already sits outside, so the documented WRITABLE BlocksGabarits is
        // used for that case and the outcome is read back again.
        var placement = ReadDemandPlacement(document, demand);
        var movedExplicitly = requestedPosition is not null;
        if (placement is { WithinSheet: false, Gabarits: { Count: 4 } gabarits, Frames: { Count: 4 } frames })
        {
            movedExplicitly = TryMoveDemandInsideSheet(demand, gabarits, frames) || movedExplicitly;
            placement = ReadDemandPlacement(document, demand);
        }

        // The requested box is the requirement: the read must show THAT box, not merely "inside".
        var positionApplied = requestedPosition is null
            || (placement.Gabarits is { Count: 4 } readBox && SameBox(readBox, requestedPosition));

        // A block that lies over a VIEW is the reported customer case: it is a warning with the view
        // names, not a refusal — only the client knows which layout it wants.
        var overlappedViews = OverlappedViews(document, placement.Gabarits);

        // Read the block back: the display flag and the text are the evidence, not the setter or Update().
        string? readBack = null;
        bool? isCreated = SafeBool(() => demand.IsCreated);
        IText? verifyText = null;
        try
        {
            verifyText = demand.Text as IText;
            readBack = verifyText?.Str;
        }
        catch (COMException)
        {
            readBack = null;
        }
        finally
        {
            ComApartment.Release(verifyText);
        }

        var expectCreated = DemandText.ExpectCreated(command.Text);
        var textMatched = DemandText.Matches(command.Text, readBack);
        var wrapOnly = DemandText.FormattingOnly(command.Text, readBack);
        var checks = new List<NamedCheck>
        {
            // INVARIANT: the wrap the kernel adds is a LAYOUT difference, not a lost text: the comparison
            // normalises whitespace and the wrap is named in the observed value.
            // History: docs/decisions/drawings.md#technical-demand-text
            new("text_read_back", textMatched,
                wrapOnly ? "совпало (ядро перенесло строку)"
                    : textMatched ? "совпало" : (readBack is null ? "не прочитано" : "расхождение"),
                "совпало"),
            // An empty text asks for a hidden block: IsCreated=false is then the state it requested.
            new("is_created", isCreated == expectCreated,
                isCreated?.ToString() ?? "null", expectCreated ? "true" : "false"),
        };
        // INVARIANT: placement is a requirement only for a block that is supposed to BE displayed. An empty
        // text hides the block, and a hidden block cannot cover the title block: MEASURED, a hidden block
        // reports no four numbers at all, so demanding a placement there would refuse a correct call.
        if (expectCreated && placement.AutoPlacement is not null && !movedExplicitly)
        {
            checks.Add(new("demand_auto_placement", placement.AutoPlacement == true,
                placement.AutoPlacement.ToString(), "true"));
        }
        if (expectCreated && placement.WithinSheet is not null)
        {
            checks.Add(new("demand_within_sheet", placement.WithinSheet == true,
                placement.Observed ?? "не прочитано", "в пределах листа"));
        }
        if (expectCreated && requestedPosition is not null)
        {
            checks.Add(new("demand_position_applied", positionApplied,
                placement.Gabarits is { Count: 4 } appliedBox ? DemandBlockPlacement.Describe(appliedBox,
                    placement.Frames ?? appliedBox) : placement.Observed ?? "не прочитано",
                DemandBlockPlacement.Describe(requestedPosition, placement.Frames ?? requestedPosition)));
        }

        var unverified = new List<string>();
        if (expectCreated && placement.WithinSheet is null)
        {
            unverified.Add(
                "demand_placement_not_checked — размещение блока не подтверждено чтением границ: "
                + (placement.Reason ?? "члены размещения не отдали значений"));
        }
        else if (expectCreated && placement.WithinSheet == false)
        {
            unverified.Add("demand_outside_sheet — блок технических требований выходит за пределы "
                + "листа: " + placement.Observed);
        }
        if (!textMatched)
        {
            unverified.Add("demand_text_not_matched — перечитанный текст расходится с записанным");
        }
        if (overlappedViews.Count > 0)
        {
            unverified.Add("demand_overlaps_view — блок технических требований накрывает вид(ы): "
                + string.Join(", ", overlappedViews)
                + "; размещение задаётся полем position, наложение проверяйте "
                + "kompas_check_text_overlap");
        }

        // INVARIANT: a MEASURED block outside the sheet's free area is a FAILED operation: it is drawn over
        // the title block, and `succeeded` would call that a delivered drawing. An UNREAD placement is not
        // that failure - what the read could not give is named in `unverified_aspects`, and the text and
        // the block stay confirmed by the reads above. A TEXT that came back different is not this refusal
        // either: MEASURED, the kernel substitutes its own markup (`;`, `$`, `&`) and wraps long lines.
        // History: docs/decisions/drawings.md#technical-demand-refusal
        var failures = new List<string>();
        if (isCreated != expectCreated)
        {
            failures.Add(expectCreated
                ? "блок технических требований не отображается (IsCreated не true)"
                : "пустой текст не скрыл блок (IsCreated не false)");
        }

        if (expectCreated && placement.WithinSheet == false)
        {
            failures.Add("блок выходит за пределы свободного места листа: " + placement.Observed);
        }

        if (expectCreated && !positionApplied)
        {
            failures.Add("блок не встал в заданные границы position: "
                + (placement.Gabarits is { Count: 4 } failedBox ? DemandBlockPlacement.Describe(
                    failedBox, placement.Frames ?? failedBox) : placement.Observed ?? "габарит не прочитан"));
        }

        if (failures.Count > 0)
        {
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                "Технические требования записаны, но результат не подтверждён: "
                + string.Join("; ", failures) + ". Текст и блок остались в документе (частичный эффект). "
                + "Выход: сократите текст до высоты свободного места листа либо разбейте его на несколько "
                + "блоков; размещение блока проверяйте kompas_get_technical_demand.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["text_written"] = true,
                    ["text_read_back"] = readBack,
                    ["is_created"] = isCreated,
                    ["expected_is_created"] = expectCreated,
                    ["demand_within_sheet"] = placement.WithinSheet,
                    ["block"] = placement.Observed,
                    ["blocks_gabarits"] = placement.RawShape,
                    ["blocks_count"] = placement.Blocks,
                    ["auto_placement"] = placement.AutoPlacement,
                    ["explicit_placement_written"] = movedExplicitly,
                    ["requested_position"] = requestedPosition,
                    ["position_applied"] = positionApplied,
                    ["overlapped_views"] = overlappedViews,
                    ["failures"] = failures,
                });
        }

        var verification = new VerificationDto(
            textMatched && isCreated == expectCreated
                ? VerificationLevel.StructureChecked
                : VerificationLevel.CallReturned,
            checks,
            unverified);
        return new SetTechnicalDemandResult(readBack, isCreated, verification);
    }

    /// <summary>Read title-block cells without writing them.</summary>
    /// <remarks>INVARIANT: no write to <c>IText.Str</c> and no <c>Update()</c> — reading only. A setter
    /// cannot witness persistence: it carries the expected value, so a lost value could be re-written
    /// before the reading is taken. MEASURED: re-reading after a write does not even reflect the write
    /// (the cell returns its own default), so the setter path proves nothing about persistence either way;
    /// only a route that carries no expected value can witness it. DOC: <c>istamp_text.html</c> —
    /// <c>IStamp.Text(Id)</c> is read-only and returns the cell's <c>IText</c>; <c>itext_str.html</c> —
    /// reading <c>Str</c> changes nothing. History: docs/decisions/drawings.md#stamp-read</remarks>
    public GetTitleBlockResult GetTitleBlock(GetTitleBlockCommand command)
    {
        var document = RequireDrawingKind(command.DocumentId);
        var stamp = RequireStamp(document);

        // INVARIANT: the ids come from the caller, and an empty list means "show me the layout" — the
        // documented api has no list of cell numbers, so the list IS the ids that answer IText.
        // History: docs/decisions/drawings.md#stamp-cells
        var requested = new List<int>();
        foreach (var cellIdText in command.CellIds)
        {
            if (TitleBlockCells.ParseId(cellIdText) is not { } cellId)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Идентификатор ячейки '{cellIdText}' не число: IStamp.Text(Id) принимает Int32. Ключ — "
                    + "десятичный номер без кавычек и без имени графы; перечень годных номеров даёт пустой "
                    + "cell_ids этого же инструмента.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["cell_id"] = cellIdText,
                        ["expected_form"] = "десятичный номер Int32 без кавычек и имени графы",
                    });
            }

            requested.Add(cellId);
        }

        var layout = requested.Count == 0;
        var ids = layout ? Enumerable.Range(0, StampCellScanLimit).ToList() : requested;
        var readings = new List<TitleBlockCellReadingDto>();
        foreach (var cellId in ids)
        {
            var reading = ReadStampCell(stamp, cellId);

            // A layout scan names only cells the document actually answered; a requested id is reported
            // even when it does not answer, because the caller asked about that number.
            if (layout && !reading.Exists)
            {
                continue;
            }

            readings.Add(new TitleBlockCellReadingDto(
                cellId.ToString(CultureInfo.InvariantCulture), reading.Value, reading.Exists,
                reading.Link is not null));
        }

        var checks = new List<NamedCheck>
        {
            new("cells_read", readings.Count > 0, readings.Count.ToString(CultureInfo.InvariantCulture), ">0"),
        };
        var unverified = new List<string>
        {
            "stamp_cell_ids_not_documented — соответствие «наименование/обозначение/материал» номерам "
            + "ячеек справка не документирует; сервер только читает переданные номера",
        };
        if (layout)
        {
            // The scan is the ONLY way to learn which numbers exist: the numeric ids are not documented
            // and IStamp.GetNextColumnId(0) did not walk a populated stamp (MEASURED).
            unverified.Add(
                "layout_scanned — cell_ids пуст: возвращены ВСЕ ячейки, ответившие IText в диапазоне "
                + $"0…{StampCellScanLimit - 1}; это и есть перечень годных номеров раскладки");
        }

        var verification = new VerificationDto(
            readings.Count > 0 ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            checks,
            unverified);
        var (tablesGabarits, stampNotes) = ReadStampTablesGabarits(stamp, document);
        return new GetTitleBlockResult(readings, verification, tablesGabarits, stampNotes);
    }

    /// <summary>The bounds of the stamp's tables, or null with the reason the answer cannot carry them.</summary>
    /// <remarks>DOC: <c>istamp_tablesgabarits.html</c> — «Габариты таблиц штампа», type <c>VARIANT</c>,
    /// read-only, «KOMPAS v25»; the KsAPI twin returns <c>std::vector&lt;double&gt;</c>, so the variant is read
    /// as a one-dimensional array of doubles. MEASURED: the shipped interop declares no such member, so it is
    /// read through the typed twin of the installed type library (ADR-004 §4, <see cref="IStampTwin"/>).
    /// INVARIANT: below v25 nothing is called and the answer NAMES the version.
    /// LIMIT: the help publishes no layout for the numbers, so they go out in the kernel's order and are not
    /// interpreted. History: docs/decisions/kompas-v25.md#new-members</remarks>
    private (IReadOnlyList<double>? TablesGabarits, IReadOnlyList<string>? Notes) ReadStampTablesGabarits(
        IStamp stamp, DocumentEntry document)
    {
        if (!V25MembersAvailable(document))
        {
            return (null, new[]
            {
                ApplicationVersionGate.V25MembersUnavailable(new[] { "tables_gabarits" },
                    ApplicationVersion(document)),
            });
        }

        if (stamp is not IStampTwin twin)
        {
            return (null, new[]
            {
                "tables_gabarits_unread — основная надпись не отвечает на типизированный двойник IStamp v25",
            });
        }

        object? value;
        try
        {
            value = twin.get_TablesGabarits();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (null, new[]
            {
                "tables_gabarits_unread — IStamp.TablesGabarits прервался: " + ex.GetType().Name
                + " 0x" + ex.HResult.ToString("X8", CultureInfo.InvariantCulture),
            });
        }

        if (value is not Array array)
        {
            return (null, new[]
            {
                "tables_gabarits_unread — IStamp.TablesGabarits вернул "
                + (value is null ? "null" : value.GetType().Name) + " вместо массива чисел",
            });
        }

        var numbers = new List<double>(array.Length);
        foreach (var element in array)
        {
            if (element is null)
            {
                continue;
            }

            numbers.Add(Convert.ToDouble(element, CultureInfo.InvariantCulture));
        }

        return (numbers, null);
    }

    /// <summary>Read the drawing's technical requirements without writing them.</summary>
    /// <remarks>INVARIANT: no assignment to <c>IText.Str</c> and no <c>Update()</c>. DOC:
    /// <c>itechnicaldemand_text.html</c> — <c>Text</c> is read-only and returns the block's <c>IText</c>;
    /// <c>itechnicaldemand_iscreated.html</c> — <c>IsCreated</c> reports the block's display state.
    /// History: docs/decisions/drawings.md#technical-demand-read</remarks>
    public GetTechnicalDemandResult GetTechnicalDemand(GetTechnicalDemandCommand command)
    {
        var document = RequireDrawingKind(command.DocumentId);
        var demand = RequireTechnicalDemand(document);

        string? text = null;
        IText? blockText = null;
        try
        {
            blockText = demand.Text as IText;
            text = blockText?.Str;
        }
        catch (COMException)
        {
            text = null;
        }
        finally
        {
            ComApartment.Release(blockText);
        }

        var isCreated = SafeBool(() => demand.IsCreated);
        var placement = ReadDemandPlacement(document, demand);
        var checks = new List<NamedCheck>
        {
            new("is_created", isCreated == true, isCreated?.ToString() ?? "null", "true"),
        };
        if (placement.WithinSheet is not null)
        {
            checks.Add(new("demand_within_sheet", placement.WithinSheet == true,
                placement.Observed ?? "не прочитано", "в пределах листа"));
        }

        var unverified = new List<string>();
        if (placement.WithinSheet is null)
        {
            unverified.Add(
                "demand_placement_not_checked — размещение блока не подтверждено чтением границ: "
                + (placement.Reason ?? "члены размещения не отдали значений"));
        }
        else if (placement.WithinSheet == false)
        {
            unverified.Add("demand_outside_sheet — блок технических требований выходит за пределы "
                + "листа: " + placement.Observed);
        }

        var verification = new VerificationDto(
            isCreated == true ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
            checks,
            unverified);
        return new GetTechnicalDemandResult(text, isCreated, verification);
    }

    /// <summary>Export a drawing through the documented converter route.</summary>
    /// <remarks>DOC: <c>iapplication_converter.html</c> — <c>IApplication.Converter</c> takes the library
    /// as its argument and the help says it is a FULL PATH; <c>iconverter_getfilter.html</c> —
    /// <c>GetFilter(docType, saveAs, out command)</c> returns the library's own command id for the document
    /// type produced at export; <c>iconverter_convert.html</c> — <c>Convert(InputFile, Outfile, Command,
    /// ShowParam)</c> returns 1 on success. PDF is NOT a documented programmatic route and is refused by
    /// name (<c>FORMAT_UNAVAILABLE</c>), not attempted.
    /// History: docs/decisions/drawings.md#export-formats</remarks>
    public ExportDrawingResult ExportDrawing(ExportDrawingCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        if (document.Kind != DocumentKind.Drawing)
        {
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» имеет тип {document.Kind}: экспорт чертежа к нему не применим.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = document.Kind.ToString() });
        }

        if (document.Path is null)
        {
            throw new KompasContractException(
                ErrorCodes.SaveFailed,
                "Чертёж не имеет файла на диске: конвертер берёт входной файл по пути. Сохраните чертёж.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });
        }

        if (!TryResolveExportFormat(command.Format, out var format, out var formatCode))
        {
            throw new KompasContractException(
                ErrorCodes.FormatUnavailable,
                $"Формат '{command.Format}' не документирован как программный маршрут экспорта. "
                + "Опубликованы: dxf, dwg (iconverter_getfilter.html: FORMAT_DXF=1, FORMAT_DWG=2). "
                + "PDF в справке SDK не описан и не поддерживается.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["format"] = command.Format,
                    ["published_formats"] = new[] { "dxf", "dwg" },
                });
        }

        // INVARIANT: the overwrite rule is one call, not a copy — a second edition drifts in the
        // `details` key the client sees. History: docs/decisions/drawings.md#export-formats
        AtomicPublish.RequireWritableTarget(command.OutputPath, command.Overwrite);

        var directory = Path.GetDirectoryName(command.OutputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var application7 = RequireApplication7(document);

        // INVARIANT: the converter is chosen BY FULL PATH, and the format is chosen by that library's OWN
        // command id — never by a literal that another call can overwrite.
        // DOC: iapplication_converter.html — «Library - полный путь к библиотеке» (VARIANT). Passing
        // Type.Missing asks for the BUILT-IN converter, which has no DXF/DWG commands at all.
        // MEASURED: with Type.Missing, GetFilter(docType=1..5) returns command=0 and an empty filter for
        // every document type; with the dwgdxfExp.rtw path, GetFilter(FORMAT_DXF=1) returns command=1 and
        // « AutoCAD DXF (*.dxf)», GetFilter(FORMAT_DWG=2) returns command=2 and «AutoCAD DWG (*.dwg)».
        // The library is resolved from the located installation, so a missing library is a named refusal.
        var libraryPath = KompasInteropResolver.ExportLibraryPath(format);
        if (libraryPath is null)
        {
            throw new KompasContractException(
                ErrorCodes.FormatUnavailable,
                $"Библиотека выгрузки для формата '{format}' не найдена в установке КОМПАС "
                + "(ожидается Libs\\ImpExp\\dwgdxfExp.rtw). Формат не выгружается угаданной библиотекой: "
                + "выбор библиотеки — полный путь, и её отсутствие названо, а не обойдено.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["format"] = format,
                    ["expected_library"] = "Libs\\ImpExp\\dwgdxfExp.rtw",
                    ["install_root"] = KompasInteropResolver.InstallRoot,
                });
        }

        IConverter converter;
        try
        {
            converter = application7.get_Converter(libraryPath) as IConverter
                ?? throw new KompasContractException(
                    ErrorCodes.FormatUnavailable,
                    $"Конвертер по пути '{libraryPath}' не получен (Converter = null): выгрузка невозможна.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["library"] = libraryPath });
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.FormatUnavailable,
                $"Получение конвертера '{libraryPath}' бросило исключение: {ex.Message}",
                RetryPolicy.Never,
                hresult: ex.HResult,
                details: new Dictionary<string, object?> { ["library"] = libraryPath });
        }

        int commandId;
        string filter;
        try
        {
            // GetFilter is asked for THIS library's command id for the document type the export produces
            // (FORMAT_DXF=1 / FORMAT_DWG=2 per iconverter_getfilter.html). The returned id is the library's
            // own; the filter string is the library's declared filter, reported as evidence.
            filter = converter.GetFilter(formatCode, true, out commandId) ?? string.Empty;
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.FormatUnavailable,
                $"GetFilter(docType={formatCode}) бросил исключение: {ex.Message}",
                RetryPolicy.Never,
                hresult: ex.HResult,
                details: new Dictionary<string, object?>
                {
                    ["format"] = format,
                    ["library"] = libraryPath,
                    ["doc_type"] = formatCode,
                });
        }

        if (commandId <= 0)
        {
            // A library that publishes no command for this document type cannot produce this format. That
            // is a property of the installation, not a transient failure: refused by name with both the
            // library and the requested type shown.
            throw new KompasContractException(
                ErrorCodes.FormatUnavailable,
                $"Библиотека '{Path.GetFileName(libraryPath)}' не публикует команду для типа документа "
                + $"{formatCode} (формат '{format}'): GetFilter вернул command={commandId}. Выгрузка не начата.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["format"] = format,
                    ["library"] = libraryPath,
                    ["doc_type"] = formatCode,
                    ["filter"] = filter,
                });
        }

        int converted;
        try
        {
            converted = converter.Convert(document.Path, command.OutputPath, commandId, false);
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Convert бросил исключение: {ex.Message}. Файл не создан.",
                RetryPolicy.SameOperationId,
                partialEffects: File.Exists(command.OutputPath),
                hresult: ex.HResult,
                details: new Dictionary<string, object?>
                {
                    ["input_path"] = document.Path,
                    ["output_path"] = command.OutputPath,
                    ["format"] = format,
                });
        }

        // INVARIANT: the documented return of Convert is 1 on success and 0 on failure
        // (iconverter_convert.html: «Возвращаемое значение: 1 - в случае успешного завершения,
        // 0 - в случае неудачи»). Rejecting 0-as-success is a defect the reference settles, not a
        // question for a live run.
        // MEASURED: the kernel may still report 0 after producing the file; the file check below is
        // what confirms the result, so a documented success is never refused on the code alone.
        // History: docs/decisions/drawings.md#export-formats
        if (converted != 1)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Convert вернул {converted}: справка v24 (iconverter_convert.html) задаёт 1 как успех, "
                + "0 как неудачу. Файл не подтверждён.",
                RetryPolicy.SameOperationId,
                partialEffects: File.Exists(command.OutputPath),
                details: new Dictionary<string, object?>
                {
                    ["input_path"] = document.Path,
                    ["output_path"] = command.OutputPath,
                    ["convert_result"] = converted,
                });
        }

        var file = ConfirmExportedFile(command.OutputPath, format, out var signature);
        var shapeOk = IsExpectedShape(signature, format);

        return new ExportDrawingResult(
            command.OutputPath,
            format,
            file.ByteLength,
            signature,
            converted,
            new VerificationDto(
                shapeOk && file.ByteLength > 0
                    ? VerificationLevel.StructureChecked
                    : VerificationLevel.CallReturned,
                new List<NamedCheck>
                {
                    new("file_exists", File.Exists(command.OutputPath), "true", "true"),
                    new("file_non_empty", file.ByteLength > 0,
                        file.ByteLength.ToString(CultureInfo.InvariantCulture), "> 0"),
                    new("format_signature", shapeOk, signature,
                        format == "dxf" ? "dxf_section_header" : "dwg_ac10xx"),
                    new("library_command", commandId > 0, commandId.ToString(CultureInfo.InvariantCulture), "> 0"),
                    new("convert_returned", converted == 1, converted.ToString(CultureInfo.InvariantCulture), "1"),
                },
                BuildExportUnverified(shapeOk, signature, format)));
    }

    /// <summary>Whether a detected signature is the expected shape for the requested format.</summary>
    /// <remarks>INVARIANT: the extension is never the evidence; the rule itself lives in the PURE
    /// <see cref="KompasMcp.Domain.Files.ExportFormatShape"/> so it is testable without KOMPAS. MEASURED:
    /// a native KOMPAS drawing is a ZIP container, which is expected shape for NO published format.</remarks>
    private static bool IsExpectedShape(string signature, string format) =>
        ExportFormatShape.Matches(signature, format);

    /// <summary>Unverified aspects for an export — the named limits of what the file check proves.</summary>
    private static List<string> BuildExportUnverified(bool shapeOk, string signature, string format)
    {
        var unverified = new List<string>
        {
            "drawing_content_not_checked — сервер не разбирает содержимое выгрузки построчно",
        };
        if (!shapeOk)
        {
            unverified.Add(
                $"export_shape_unexpected — файл не имеет ожидаемой формы '{format}' "
                + $"(найдено: {signature}); контейнер нативной модели под чужим расширением за успех "
                + "не принимается");
        }

        return unverified;
    }

    // ------------------------------------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------------------------------------

    /// <summary>The documented KOMPAS default projection name; supplied because an empty name is not a
    /// documented request (help: the name comes from the source document's projection list).</summary>
    private const string DefaultProjectionName = "Спереди";

    /// <summary>The documented default scale (1:1) when the caller gives none.</summary>
    private const double DefaultScale = 1.0;

    /// <summary>Default gap between views, in drawing mm, when the caller gives none.</summary>
    private const double DefaultViewGapMm = 10.0;

    private DocumentEntry RequireDrawing(string documentId, long expectedRevision)
    {
        var document = RequireDrawingKind(documentId);
        if (document.Revision != expectedRevision)
        {
            throw new KompasContractException(
                ErrorCodes.RevisionConflict,
                $"Операция запрошена для ревизии {expectedRevision}, у документа {document.Revision}.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["requested_revision"] = expectedRevision,
                    ["current_revision"] = document.Revision,
                });
        }

        return document;
    }

    /// <summary>Resolve a drawing WITHOUT a revision check, for READ-ONLY routes.</summary>
    /// <remarks>INVARIANT: a non-mutating read carries no expected revision, so a stale revision must not
    /// refuse it — the caller is not about to write. The kind check stays: a read of a drawing's stamp
    /// against a 3D part is still a named refusal. History: docs/decisions/drawings.md#stamp-read</remarks>
    private DocumentEntry RequireDrawingKind(string documentId)
    {
        var document = RequireDocument(documentId);
        if (document.Kind != DocumentKind.Drawing)
        {
            // A named refusal, not a COM exception: the kind is known server-side before any call.
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» имеет тип {document.Kind}: операция чертежа к нему не применима.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = document.Kind.ToString(),
                    ["required_kind"] = "drawing",
                });
        }

        return document;
    }

    /// <summary>The API5 2D handle of a drawing, resolving it for a drawing created through API7.</summary>
    /// <remarks>DOC: <c>kompasobject_transferinterface.html</c> — an API7 object converts to the named
    /// API; with <c>objNewType = 0</c> the base object of the required type is returned. This is the
    /// SAME documented transfer the session already uses for API7 → API5 (<c>TransferTo5</c>), not a new
    /// route. INVARIANT: a DRAWING never falls into the 3D branch — a missing handle is a named drawing
    /// refusal here. LIMIT: the transferred handle is not cached, so each call transfers again; a
    /// degraded transfer is then visible as a refusal rather than as a stale handle.
    /// History: docs/decisions/adapter-core.md#image-export</remarks>
    private ksDocument2D RequireDrawing5(DocumentEntry document)
    {
        if (document.Drawing is { } cached)
        {
            return cached;
        }

        if (document.Drawing7 is { } drawing7
            && BridgeFor(document).TransferTo5(drawing7) is ksDocument2D transferred)
        {
            return transferred;
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"Чертёж «{document.Id}» создан через API7 и не отдал 2D-дескриптор (API5): ни прямого "
            + "ksDocument2D, ни переноса API7 → API5. Маршрут листа к нему недоступен; "
            + "трёхмерный маршрут к чертежу не применялся.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["kind"] = document.Kind.ToString(),
                ["drawing7_resolution"] = document.Drawing7Resolution ?? "never_resolved",
            });
    }

    private IDrawingDocument RequireDrawing7(DocumentEntry document)
    {
        // STAGE 0 — an API7 handle already held for this document: the NATIVE one captured at creation
        // through the documented API7 IDocuments.Add route, or one stored here by the FIRST successful
        // resolution (see below). This stage is tried first because it is the strongest available and it
        // never depends on a fresh bridge transfer.
        if (document.Drawing7 is { } native7)
        {
            return native7;
        }

        var bridge = BridgeFor(document);

        // The API5 2D handle transfers to the API7 document directly. If the transfer does not yield an
        // IDrawingDocument the kind signal is confirmed ABSENT — a named refusal, not a null deref.
        if (document.Drawing is not { } drawing5)
        {
            // No native API7 handle AND no API5 2D handle: neither route can name this as a drawing.
            // The earlier failure said "нет 2D-дескриптора" while an API7-created drawing legitimately
            // has none — the missing piece was the native handle, now checked at stage 0.
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» не имеет ни 2D-дескриптора (API5), ни собственного "
                + "IDrawingDocument (API7): маршрут чертежа недоступен.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["stage"] = "no_drawing_handle" });
        }

        // STAGE 1 — direct transfer of the live API5 2D handle through the CACHED bridge. This path is a
        // FALLBACK for a document that has no native API7 handle (an API5-created drawing, or one whose
        // native handle was not captured). MEASURED: for a drawing REOPENED through the documented
        // `ksOpenDocument` route the native handle from <see cref="OpenDrawingDocument"/> is present, so
        // resolution normally stops at STAGE 0 and this transfer is not reached.
        var transferred1 = bridge.TransferTo7(drawing5);
        if (transferred1 is IDrawingDocument transferred)
        {
            // CACHE A SUCCESSFUL RESOLUTION so later calls do not depend on a repeat transfer. Only a
            // SUCCESS is cached: a refusal is never stored, so a genuine absence stays a refusal.
            document.Drawing7 = transferred;
            document.Drawing7Resolution = "stage1_cached_bridge_transfer";
            return transferred;
        }

        var stage1Outcome = transferred1 is null
            ? "transfer_returned_null"
            : "transfer_returned_" + transferred1.GetType().FullName;
        var application5 = RequireApplication(document.ApplicationId);

        // STAGE 1b — the CACHED bridge returned nothing. The resolution is retried on a FRESHLY obtained
        // application before refusing, so a stale cached IApplication does not turn a resolvable drawing
        // into a refusal. LIMIT: whether the native handle can go stale after further mutation is not
        // established; the stages below exist to NAME the real cause when none of them resolves, not to
        // promise that the cached one always does.
        var freshBridge = new Api7Bridge(application5.Application);
        var freshApplication = freshBridge.Application();
        string? freshStage = null;
        if (freshApplication is not null)
        {
            if (freshBridge.TransferTo7(drawing5) is IDrawingDocument freshTransferred)
            {
                document.Drawing7 = freshTransferred;
                document.Drawing7Resolution = "stage1b_fresh_bridge_transfer";
                return freshTransferred;
            }

            if (ResolveInCollection(document, freshApplication, out var freshResolved, out freshStage)
                && freshResolved is not null)
            {
                document.Drawing7 = freshResolved;
                document.Drawing7Resolution = "stage1b_fresh_collection_scan";
                return freshResolved;
            }
            else if (freshStage is null)
            {
                freshStage = "resolved_non_drawing";
            }
        }
        else
        {
            freshStage = "fresh_application_null";
        }

        // STAGE 2 — the same scan on the CACHED bridge, so the refusal can report BOTH views (cached and
        // fresh) rather than one number that hides which application answered.
        if (bridge.Application() is { } application)
        {
            if (ResolveInCollection(document, application, out var cachedResolved, out var cachedStage)
                && cachedResolved is not null)
            {
                document.Drawing7 = cachedResolved;
                document.Drawing7Resolution = "stage2_cached_collection_scan";
                return cachedResolved;
            }

            var (count, candidates) = SnapshotCollection(application);
            throw RefuseDrawing7(document, "document_not_found_in_api7_collection", bridge.BridgeFailure,
                                 document.Path, count, candidates,
                                 (cachedStage ?? "no_match") + "; fresh=" + freshStage,
                                 stage1Outcome, ProbeApi5Side(document, application5));
        }

        throw RefuseDrawing7(document, "application7_unavailable", bridge.BridgeFailure, null, 0, null,
                             freshStage, stage1Outcome, ProbeApi5Side(document, application5));
    }

    /// <summary>What the API5 side still knows about a document whose API7 resolution failed: whether its
    /// 2D handle is still alive, which document KOMPAS reports as ACTIVE, and how many 3D documents the
    /// API5 enumeration sees. MEASURED: this is what tells apart "the document is gone" from "the API7
    /// collection dropped it while API5 still holds it" — the two need different fixes and a bare
    /// <c>Count = 0</c> cannot distinguish them. Each read is guarded: a dead handle answers with the
    /// exception type, not with a fabricated value.
    /// History: docs/decisions/drawings.md#open-drawing</summary>
    private static string ProbeApi5Side(DocumentEntry document, ApplicationEntry? application)
    {
        var parts = new List<string>();

        if (document.Drawing is { } drawing5)
        {
            // Liveness by RE-TRANSFER on the raw API5 object: if the RCW's document behind it is gone,
            // TransferInterface answers null (or throws) — so this single read both proves the handle is
            // still backed by a live document AND says whether the API5→API7 transfer still yields a
            // drawing. That is exactly the fact the resolution depends on, so no separate probe is run.
            parts.Add("api5_retransfer=" + ProbeAlive(() =>
                application is null ? "no_application"
                : application.Application.TransferInterface(
                        drawing5, (int)ksAPITypeEnum.ksAPI7Dual, 0) is IDrawingDocument
                    ? "drawing"
                    : "not_drawing"));
        }
        else
        {
            parts.Add("api5_2d_handle=absent");
        }

        if (application is not null)
        {
            parts.Add("api5_active_3d=" + ProbeAlive(() =>
                application.Application.ActiveDocument3D() is ksDocument3D ? "present" : "none"));
            parts.Add("api5_visible=" + (application.DocumentsVisible ? "true" : "false"));
            parts.Add("api5_window_titles=" + ProbeAlive(() =>
            {
                var observed = ObserveApplicationWindow(application.Application);
                return observed is null ? "none" : observed.VisibleChildTitles.Count.ToString();
            }));
            // Does a SECOND, freshly obtained 2D interface transfer? MEASURED separately from the cached
            // handle, because the two can disagree: the cached one can go stale while Document2D() hands
            // back a different object — or the reverse. Recording both is what names which handle is dead.
            parts.Add("api5_fresh_document2d=" + ProbeAlive(() =>
            {
                if (application.Application.Document2D() is not ksDocument2D fresh)
                {
                    return "no_document2d";
                }

                return application.Application.TransferInterface(
                    fresh, (int)ksAPITypeEnum.ksAPI7Dual, 0) is IDrawingDocument ? "drawing" : "not_drawing";
            }));
        }
        else
        {
            parts.Add("api5_application=absent");
        }

        return string.Join(" ", parts);
    }

    /// <summary>Run a liveness probe for the resolution diagnostic; on failure return the exception type
    /// instead of a value, so the refusal stays a diagnosis rather than becoming a crash of the diagnostic
    /// itself.</summary>
    private static string ProbeAlive(Func<string> probe)
    {
        try
        {
            return probe();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            return "dead:" + ex.GetType().Name;
        }
    }

    /// <summary>Resolve the reopened drawing among an API7 application's documents. Identification does
    /// NOT go through a blind cast: each candidate is classified by <c>IKompasDocument.DocumentType</c>
    /// (<c>documenttypeenum.html</c>: <c>ksDocumentDrawing = 1</c>) and by <c>PathName</c>; the file NAME
    /// is a tie-breaker NOTE among typed drawings, and the winner is still re-checked by cast.</summary>
    private static bool ResolveInCollection(
        DocumentEntry document, IApplication application, out IDrawingDocument? resolved, out string? note)
    {
        resolved = null;
        note = null;
        if (application.Documents is not { } documents)
        {
            note = "documents_collection_null";
            return false;
        }

        var count = documents.Count;
        IKompasDocument? byPath = null;
        IKompasDocument? byTypeAndName = null;
        for (var i = 0; i < count; i++)
        {
            if (documents[(object)i] is not { } candidate)
            {
                continue;
            }

            var pathName = SafeString(() => candidate.PathName);
            if (PathsMatch(pathName, document.Path))
            {
                byPath = candidate;
                break;
            }

            var kind = SafeDocumentType(candidate);
            if (byTypeAndName is null && kind == DrawingDocumentType
                && FileNamesMatch(SafeString(() => candidate.Name), document.Path))
            {
                byTypeAndName = candidate;
            }
        }

        resolved = (byPath ?? byTypeAndName) as IDrawingDocument;
        note = resolved is not null ? null
            : byTypeAndName is null ? "no_type_and_name_match" : "matched_non_drawing";
        return resolved is not null;
    }

    /// <summary>The collection size and a per-candidate line, for the refusal details.</summary>
    private static (int Count, List<string> Candidates) SnapshotCollection(IApplication application)
    {
        if (application.Documents is not { } documents)
        {
            return (0, new List<string>());
        }

        var count = documents.Count;
        var candidates = new List<string>();
        for (var i = 0; i < count; i++)
        {
            if (documents[(object)i] is not { } candidate)
            {
                continue;
            }

            candidates.Add($"[{i}] type={SafeDocumentType(candidate)} "
                + $"path={SafeString(() => candidate.PathName)} name={SafeString(() => candidate.Name)}");
        }

        return (count, candidates);
    }

    /// <summary><c>DocumentTypeEnum.ksDocumentDrawing</c> — the API7 type of a drawing sheet
    /// (<c>documenttypeenum.html</c>). Used to CLASSIFY a candidate, never to mint a drawing from an
    /// untyped object.</summary>
    private const int DrawingDocumentType = 1;

    private static int? SafeDocumentType(IKompasDocument candidate)
    {
        try
        {
            return (int)candidate.DocumentType;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>A named API7-drawing resolution refusal that CARRIES the stage, the collection size and
    /// the candidates seen — the diagnosis the review demanded instead of a bare "причина не названа".</summary>
    private static KompasContractException RefuseDrawing7(
        DocumentEntry document, string stage, string? bridgeFailure, string? wantedPath, int count,
        IReadOnlyList<string>? candidates, string? extraNote = null, string? stage1Outcome = null,
        string? api5Side = null)
    {
        var details = new Dictionary<string, object?>
        {
            ["document_id"] = document.Id,
            ["stage"] = stage,
            ["bridge_failure"] = bridgeFailure ?? "none",
            ["wanted_path"] = wantedPath,
            ["api7_documents_count"] = count,
            ["stage1_transfer"] = stage1Outcome ?? "not_run_no_api5_handle",
            ["api5_side"] = api5Side ?? "not_probed",
            ["drawing7_resolution"] = document.Drawing7Resolution ?? "never_resolved",
        };
        if (candidates is not null)
        {
            details["candidates"] = candidates.ToArray();
        }

        if (extraNote is not null)
        {
            details["note"] = extraNote;
        }

        return new KompasContractException(
            ErrorCodes.WrongDocumentKind,
            $"Чертёж «{document.Id}» не разрешён в API7 как IDrawingDocument на стадии {stage} "
            + $"(документов в API7: {count}, мост: {bridgeFailure ?? "в порядке"}).",
            RetryPolicy.ReacquireContext,
            details: details);
    }

    private IApplication RequireApplication7(DocumentEntry document)
    {
        var bridge = BridgeFor(document);
        return bridge.Application()
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "API7 недоступен: " + (bridge.BridgeFailure ?? "причина не названа"),
                RetryPolicy.ReacquireContext);
    }

    private static bool PathsMatch(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Whether a KOMPAS document name equals the file name of a path. Used only as a tie-break
    /// among documents already classified as drawings by <c>DocumentType</c> — the name is a note, the
    /// type is the decision. History: docs/decisions/drawings.md#open-drawing</summary>
    private static bool FileNamesMatch(string? documentName, string? path)
    {
        if (string.IsNullOrWhiteSpace(documentName) || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return string.Equals(documentName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <remarks>DOC: <c>iviews_addstandartviews.html</c> - <c>ProjectionsTypes</c> is «массив SAFEARRAY
    /// VT | VT_I4 типов проекций», and the KsAPI page of the same method lists the seven types
    /// (0x1…0x40); a default set for an EMPTY array is documented nowhere.
    /// MEASURED: an empty array reached the call and the kernel answered FALSE («AddStandartViews вернул
    /// false»), so the refusal is made before COM and names the published list instead.
    /// History: docs/decisions/drawings.md#create-views</remarks>
    private static object[] ResolveProjectionTypes(IReadOnlyList<string> requested)
    {
        if (requested.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Поле projections пустое: справка v24 описывает ProjectionsTypes как массив типов "
                + "проекций и НЕ документирует набора по умолчанию для пустого массива. Назовите хотя бы "
                + "один тип из перечня: " + string.Join(", ", ProjectionTypeByName.Keys) + ".",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["field"] = "projections",
                    ["published_projections"] = ProjectionTypeByName.Keys.ToArray(),
                });
        }

        var resolved = new object[requested.Count];
        for (var i = 0; i < requested.Count; i++)
        {
            if (!ProjectionTypeByName.TryGetValue(requested[i].Trim(), out var code))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Проекция '{requested[i]}' не входит в опубликованный перечень: "
                    + string.Join(", ", ProjectionTypeByName.Keys) + ".",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["projection"] = requested[i],
                        ["published_projections"] = ProjectionTypeByName.Keys.ToArray(),
                    });
            }

            resolved[i] = code;
        }

        return resolved;
    }

    /// <summary>Read the views as rows, minting a reference per view against the current revision.</summary>
    private IReadOnlyList<DrawingViewRowDto> ReadViewRows(
        DocumentEntry document, IViews views, List<string>? notes = null,
        IReadOnlyDictionary<int, string>? projections = null)
    {
        var rows = new List<DrawingViewRowDto>();
        for (var i = 0; i < views.Count; i++)
        {
            IView? view = null;
            try
            {
                view = views.get_View(i);
                if (view is null)
                {
                    continue;
                }

                var address = SafeInt(() => view.Reference);
                rows.Add(ReadViewRow(document, view, notes,
                    address is { } known && projections is not null && projections.TryGetValue(known, out var projection)
                        ? projection
                        : null));
            }
            catch (COMException ex)
            {
                throw new KompasContractException(
                    ErrorCodes.ViewUnavailable,
                    $"Чтение вида {i} бросило исключение: {ex.Message}",
                    RetryPolicy.SameOperationId,
                    hresult: ex.HResult);
            }
            finally
            {
                ComApartment.Release(view);
            }
        }

        return rows;
    }

    /// <summary>Map the kernel's projection/orientation word to the published ProjectionType word.</summary>
    /// <remarks>DOC: <c>projectiontype.html</c> and <c>iassociationview_projectionname.html</c>. The
    /// source orientation («Спереди», «Изометрия») is the only per-view projection label the kernel
    /// publishes; a generic «Проекционный вид N» is not guessed here.
    /// History: docs/decisions/drawings.md#projection-names</remarks>
    private static string? InferProjection(string? name, string? projectionName)
    {
        var fromProjection = ProjectionWord(projectionName);
        if (fromProjection is not null)
        {
            return fromProjection;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        var withoutNumber = trimmed.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' ');
        return ProjectionWord(trimmed) ?? ProjectionWord(withoutNumber);
    }

    private static string? ProjectionWord(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return text.Trim().TrimStart('#').ToLowerInvariant() switch
        {
            "спереди" or "front" => "front",
            "сзади" or "rear" => "rear",
            "сверху" or "top" => "top",
            "снизу" or "bottom" => "bottom",
            "слева" or "left" => "left",
            "справа" or "right" => "right",
            "изометрия" or "isometric" => "isometric",
            "диметрия" or "dimetric" => "dimetric",
            _ => null,
        };
    }

    /// <summary>Read one view as a row. The caller owns the COM reference and releases it.</summary>
    /// <remarks>INVARIANT: the reference payload is the view's OWN address (<c>IView.Reference</c>), never
    /// the RCW. The collection hands out a throwaway RCW that this method releases before returning; a
    /// stored RCW would be separated from its underlying object and the next command would die with
    /// «COM object that has been separated from its underlying RCW». Resolving re-reads the collection by
    /// that address — the object is looked up fresh each time, exactly as a feature reference is.</remarks>
    private DrawingViewRowDto ReadViewRow(
        DocumentEntry document, IView view, List<string>? notes = null, string? knownProjection = null)
    {
        var association = view as IAssociationView;
        var address = SafeInt(() => view.Reference);
        var gabarit = ReadViewGabarit(document, view);
        var number = SafeInt(() => view.Number);
        var viewType = SafeViewType(() => view.ViewType);
        var geometry = number is > 0
            ? ReadViewGeometry(document, view, notes ?? new List<string>())
            : new ViewGeometryRead(false, null, Array.Empty<ViewGeometryShape>());
        var contour = geometry.Complete ? geometry.Contour : null;
        var viewX = SafeDouble(() => view.X);
        var viewY = SafeDouble(() => view.Y);
        var scale = SafeDouble(() => view.Scale);
        var angle = SafeDouble(() => view.Angle);
        var designationText = (view as IViewDesignation) is { } designationView
            ? SafeObject(() => designationView.DrawingText) as IDrawingText
            : null;
        IReadOnlyList<double>? contourViewMin = null;
        IReadOnlyList<double>? contourViewMax = null;
        if (contour is { Count: 4 } && viewX is { } ax && viewY is { } ay && scale is > 0
            && angle is { } readAngle)
        {
            var corners = new[]
            {
                ToViewPoint(contour[0], contour[1], ax, ay, scale.Value, readAngle),
                ToViewPoint(contour[2], contour[1], ax, ay, scale.Value, readAngle),
                ToViewPoint(contour[0], contour[3], ax, ay, scale.Value, readAngle),
                ToViewPoint(contour[2], contour[3], ax, ay, scale.Value, readAngle),
            };
            contourViewMin = new[] { corners.Min(point => point.X), corners.Min(point => point.Y) };
            contourViewMax = new[] { corners.Max(point => point.X), corners.Max(point => point.Y) };
        }
        else if (notes is not null && number is { } unreadAngle)
        {
            notes.Add($"view_contour_view_not_read[view {unreadAngle}] — угол поворота вида (IView.Angle) "
                + "не прочитан; контур в мм вида не пересчитан");
        }

        return new DrawingViewRowDto
        {
            ViewRef = References.Register("view", document.Id, document.Revision, address).Id,
            Number = number,
            Name = SafeString(() => view.Name),
            ViewType = viewType,
            Scale = SafeDouble(() => view.Scale),
            X = SafeDouble(() => view.X),
            Y = SafeDouble(() => view.Y),
            AngleDeg = SafeDouble(() => view.Angle),
            SourcePath = association is null ? null : SafeString(() => association.SourceFileName),
            ProjectionName = association is null ? null : SafeString(() => association.ProjectionName),
            Projection = knownProjection ?? InferProjection(
                SafeString(() => view.Name),
                association is null ? null : SafeString(() => association.ProjectionName)),
            HiddenLinesVisible = association is null ? null : SafeBool(() => association.HiddenLinesVisible),
            CenterLinesVisible = association is null ? null : SafeBool(() => association.CenterLinesVisible),
            ProjectionLink = association is null ? null : SafeBool(() => association.ProjectionLink),
            ObjectCount = SafeInt(() => view.ObjectCount),
            // A section view is named by the value the document holds, not by what the server remembers.
            Kind = viewType == "vt_Section" && association is not null
                ? SectionKinds.Name(SafeBool(() => association.Section))
                : null,
            GabaritMin = gabarit is { Count: 4 } ? new[] { gabarit[0], gabarit[1] } : null,
            GabaritMax = gabarit is { Count: 4 } ? new[] { gabarit[2], gabarit[3] } : null,
            ContourMin = contour is { Count: 4 } ? new[] { contour[0], contour[1] } : null,
            ContourMax = contour is { Count: 4 } ? new[] { contour[2], contour[3] } : null,
            ContourViewMin = contourViewMin,
            ContourViewMax = contourViewMax,
            DesignationX = designationText is null ? null : SafeDouble(() => designationText.X),
            DesignationY = designationText is null ? null : SafeDouble(() => designationText.Y),
        };
    }

    /// <summary>Read one view's gabarit rectangle in SHEET mm through the documented API5 chain.</summary>
    /// <remarks>DOC: <c>iview_number.html</c> — <c>IView.Number</c> is «Номер вида», «0» reserved for the
    /// system view; <c>ksdocument2d_ksgetviewreference.html</c> — <c>ksGetViewReference(number)</c> gives
    /// «указатель на вид», 0 on failure; <c>ksdocument2d_ksgetobjgabaritrect.html</c> —
    /// <c>ksGetObjGabaritRect(p, param)</c> fills <c>ksRectParam</c> «в координатах листа»;
    /// <c>ksrectparam.html</c> — that block comes from <c>KompasObject.GetParamStruct</c>;
    /// <c>ksrectparam_getpbot.html</c>/<c>_getptop.html</c> — its two corners are <c>ksMathPointParam</c>.
    /// MEASURED: the rectangle covers a view's dimensions and the section designation (a dimension 60 mm
    /// aside widened it), so one reading per view is enough — no second measurement of the inscriptions.
    /// INVARIANT: <c>null</c> means «не прочитан» and the caller names it; it is never «внутри листа».
    /// History: docs/decisions/drawings.md#view-sheet-placement</remarks>
    private IReadOnlyList<double>? ReadViewGabarit(DocumentEntry document, IView view)
    {
        var number = SafeInt(() => view.Number);
        if (number is null or <= 0)
        {
            // «0» is the system view, and a view the kernel has not numbered has no documented pointer.
            return null;
        }

        try
        {
            var editor = RequireDrawing5(document);
            var pointer = editor.ksGetViewReference(number.Value);
            if (pointer == 0)
            {
                return null;
            }

            if (RequireApplication(document.ApplicationId).Application
                    .GetParamStruct(KompasStructTypes.RectParam) is not ksRectParam rect)
            {
                return null;
            }

            if (editor.ksGetObjGabaritRect(pointer, rect) == 0)
            {
                return null;
            }

            var bottom = rect.GetpBot() as ksMathPointParam;
            var top = rect.GetpTop() as ksMathPointParam;
            try
            {
                // The pair is returned as {x0, y0, x1, y1}: DemandBlockPlacement reads the pairs in
                // either order, so a kernel that swaps the corners still compares correctly.
                return bottom is null || top is null
                    ? null
                    : new[] { bottom.x, bottom.y, top.x, top.y };
            }
            finally
            {
                ComApartment.Release(bottom);
                ComApartment.Release(top);
            }
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            return null;
        }
    }

    /// <summary>Named check «views inside the sheet's frames» over already-read view gabarits.</summary>
    /// <remarks>DOC: <c>ilayoutsheet_getplaceinsideframes.html</c> — <c>GetPlaceInsideFrames</c> is
    /// «свободное место внутри рамок». INVARIANT: the comparison is the SAME rule as the
    /// technical-requirements block (<c>DemandBlockPlacement</c>), not a second copy of it. A gabarit that
    /// was not read is a named gap, never «outside» and never a silent success. A view outside the frames
    /// is a WARNING: the view exists and the client decides where to move it.
    /// History: docs/decisions/drawings.md#view-sheet-placement</remarks>
    private (NamedCheck? Check, List<string> Notes) CheckViewsWithinSheet(
        DocumentEntry document, IReadOnlyList<(string Label, IReadOnlyList<double>? Gabarit)> views)
    {
        var notes = new List<string>();
        var sheet = SafeSheet(document);
        var frames = Frames(sheet) ?? ReadSheetFrames(document);
        if (frames is not { Count: 4 })
        {
            notes.Add("views_within_sheet_not_measured — свободное место листа (GetPlaceInsideFrames) "
                + "не прочитано");
            return (null, notes);
        }

        var measured = 0;
        var outside = new List<string>();
        var observed = new List<string>();
        var unread = new List<string>();
        foreach (var (label, gabarit) in views)
        {
            if (gabarit is not { Count: 4 })
            {
                unread.Add(label);
                continue;
            }

            measured++;
            observed.Add(label + " " + DemandBlockPlacement.Describe(gabarit, frames, "вид"));
            if (DemandBlockPlacement.WithinSheet(gabarit, frames) == false)
            {
                outside.Add(label);
            }
        }

        if (measured == 0)
        {
            notes.Add("views_within_sheet_not_measured — габарит видов не прочитан "
                + "(ksGetObjGabaritRect): " + string.Join(", ", unread));
            return (null, notes);
        }

        if (unread.Count > 0)
        {
            notes.Add("view_gabarit_not_read — габарит не прочитан для вида: " + string.Join(", ", unread));
        }

        if (outside.Count > 0)
        {
            notes.Add("view_outside_sheet — вид за рамкой листа: " + string.Join(", ", outside)
                + ". Вид создан; куда его сдвинуть, решает клиент." + SheetAdvice(sheet, views));
        }

        return (new NamedCheck(
            "views_within_sheet",
            outside.Count == 0,
            string.Join("; ", observed),
            "все виды внутри рамок листа"), notes);
    }

    /// <summary>What a view outside the frames can do about it: move, or take a bigger sheet — and which one.</summary>
    /// <remarks>INVARIANT: the comparison is the picture's OWN SIZE, not its position: a view placed far outside
    /// is moved, not given a bigger sheet, and saying otherwise would send the client to change the format for
    /// nothing. The candidate sizes are the standard's (see <see cref="SheetFormatRule"/>), and the insets are the
    /// document's own — the sheet minus its free place inside the frames — so an unusual layout style narrows
    /// every candidate by what it actually takes. History: docs/decisions/drawings.md#sheet-format</remarks>
    private static string SheetAdvice(
        SheetDto? sheet, IReadOnlyList<(string Label, IReadOnlyList<double>? Gabarit)> views)
    {
        var union = UnionOf(views);
        if (sheet is null || union is null || Frames(sheet) is not { } frames
            || sheet.WidthMm is not { } sheetWidth || sheet.HeightMm is not { } sheetHeight)
        {
            return " Габарит видов или лист прочитан не полностью — формат по габариту не подсказан.";
        }

        var size = SheetFormatRule.DescribeSize(union);
        if (SheetFormatRule.FitsUsableArea(union, frames) == true)
        {
            return $" По размеру изображение ({size}) помещается в свободное место ТЕКУЩЕГО листа "
                + $"({SheetFormatRule.Describe(sheet.Format, sheet.Orientation)}): сдвиньте вид внутрь рамок, "
                + "формат менять не нужно.";
        }

        if (SheetFormatRule.SmallestFitting(union, frames, sheetWidth, sheetHeight, sheet.Orientation)
            is { } fit)
        {
            return $" Наименьший стандартный формат, в который этот габарит ({size}) помещается при текущем "
                + $"масштабе: {SheetFormatRule.Describe(fit.Format, fit.Orientation)}. Лист сервер сам не "
                + "меняет: формат задаётся kompas_set_sheet_format или при создании чертежа.";
        }

        return $" Габарит видов ({size}) не помещается ни в один стандартный формат A4…A0 при текущем "
            + "масштабе: уменьшите масштаб видов либо задайте произвольный формат листа.";
    }

    /// <summary>The bounding box of every view whose gabarit was read, as <c>{left, top, right, bottom}</c>.</summary>
    private static IReadOnlyList<double>? UnionOf(
        IReadOnlyList<(string Label, IReadOnlyList<double>? Gabarit)> views)
    {
        double left = double.MaxValue, right = double.MinValue, top = double.MinValue, bottom = double.MaxValue;
        var measured = 0;
        foreach (var (_, gabarit) in views)
        {
            if (gabarit is not { Count: 4 })
            {
                continue;
            }

            left = Math.Min(left, Math.Min(gabarit[0], gabarit[2]));
            right = Math.Max(right, Math.Max(gabarit[0], gabarit[2]));
            bottom = Math.Min(bottom, Math.Min(gabarit[1], gabarit[3]));
            top = Math.Max(top, Math.Max(gabarit[1], gabarit[3]));
            measured++;
        }

        return measured == 0 ? null : new[] { left, top, right, bottom };
    }

    /// <summary>The sheet's frames as four numbers, or <c>null</c> when any of them was not read.</summary>
    private static IReadOnlyList<double>? Frames(SheetDto? sheet) =>
        sheet is { FrameLeftMm: { } left, FrameTopMm: { } top, FrameRightMm: { } right, FrameBottomMm: { } bottom }
            ? new[] { left, top, right, bottom }
            : null;

    /// <summary>The sheet of a drawing, or <c>null</c> without a note: callers that name their own gaps use it.</summary>
    private SheetDto? SafeSheet(DocumentEntry document)
    {
        try
        {
            return SheetOf(RequireSheet(document));
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            return null;
        }
    }

    /// <summary>Name of a view for a client-facing message: the kernel's name, else its number.</summary>
    private static string ViewLabel(string? name, int? number) =>
        string.IsNullOrWhiteSpace(name)
            ? "вид №" + (number?.ToString(CultureInfo.InvariantCulture) ?? "?")
            : "вид «" + name + "»";

    /// <summary>The row's four gabarit numbers as corner pairs, or <c>null</c> when it was not read.</summary>
    private static IReadOnlyList<double>? RowGabarit(DrawingViewRowDto row) =>
        row.GabaritMin is { Count: 2 } min && row.GabaritMax is { Count: 2 } max
            ? new[] { min[0], min[1], max[0], max[1] }
            : null;

    /// <summary>Identifiers of the views currently in the collection, for a before/after comparison.</summary>
    private static List<string> ReadViewRefs(IViews views)
    {
        var ids = new List<string>();
        for (var i = 0; i < views.Count; i++)
        {
            IView? view = null;
            try
            {
                view = views.get_View(i);
                if (view is not null)
                {
                    ids.Add(view.Reference.ToString(CultureInfo.InvariantCulture));
                }
            }
            catch (COMException)
            {
                // An unreadable view contributes no identifier; the comparison then conservatively sees
                // it as "new", which surfaces as an extra row rather than a silent miss.
            }
            finally
            {
                ComApartment.Release(view);
            }
        }

        return ids;
    }

    /// <summary>Resolve a view reference to a FRESH <c>IView</c>, re-read from the drawing collection.</summary>
    /// <remarks>INVARIANT: the reference carries the view's own address (<c>IView.Reference</c>), not an RCW
    /// — the collection's RCW is released as soon as a read finishes, so a stored one would be separated
    /// from its object. The lookup re-reads the collection and matches by address; a view that is gone gives
    /// STALE_REFERENCE, not a null dereference. The CALLER owns the returned RCW and must release it.
    /// History: docs/decisions/drawings.md#view-address</remarks>
    private IView ResolveView(DocumentEntry document, string viewRef)
    {
        var stored = References.Require(viewRef, document.Id, document.Revision);
        if (stored.Payload is not int address)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка на вид '{viewRef}' не содержит адреса вида.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["view_ref"] = viewRef });
        }

        var drawing7 = RequireDrawing7(document);
        var views = Api7Views.Of(drawing7)
            ?? throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{document.Id}» не отдал коллекцию видов: адрес вида '{viewRef}' разрешить нечем.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["view_ref"] = viewRef });

        for (var i = 0; i < views.Count; i++)
        {
            IView? candidate = null;
            try
            {
                candidate = views.get_View(i);
            }
            catch (COMException)
            {
                continue;
            }

            if (candidate is not null && SafeInt(() => candidate.Reference) == address
                && SafeBool(() => candidate.Valid) != false)
            {
                return candidate;
            }

            ComApartment.Release(candidate);
        }

        throw new KompasContractException(
            ErrorCodes.StaleReference,
            $"Вид с адресом {address} не найден в коллекции чертежа: ссылка '{viewRef}' устарела.",
            RetryPolicy.ReacquireContext,
            details: new Dictionary<string, object?>
            {
                ["view_ref"] = viewRef,
                ["view_address"] = address,
                ["views_present"] = views.Count,
            });
    }

    private IStamp RequireStamp(DocumentEntry document)
    {
        var drawing7 = RequireDrawing7(document);
        var sheets = drawing7.LayoutSheets as ILayoutSheets
            ?? throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Чертёж «{document.Id}» не отдал листы (LayoutSheets = null).",
                RetryPolicy.Never);
        if (sheets.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"У чертежа «{document.Id}» нет ни одного листа: основную надпись заполнять негде.",
                RetryPolicy.Never);
        }

        var sheet = sheets[(object)0] as ILayoutSheet
            ?? throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Первый лист чертежа не приводится к ILayoutSheet.",
                RetryPolicy.Never);

        return sheet.Stamp as IStamp
            ?? throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Лист не отдал основную надпись (IStamp = null).",
                RetryPolicy.Never);
    }

    /// <summary>The stamp of the drawing's first sheet, or null when the sheet does not expose one.</summary>
    private IStamp? TryStamp(DocumentEntry document)
    {
        try
        {
            return RequireStamp(document);
        }
        catch (KompasContractException)
        {
            // A drawing without a readable stamp is not a failed operation here: the caller reads the stamp
            // only to report what changed, and its absence is named instead of raised.
            return null;
        }
    }

    /// <summary>Every non-empty title-block cell of the drawing, read WITHOUT writing anything.</summary>
    /// <remarks>DOC: <c>istamp_text.html</c> — <c>IStamp.Text(Id)</c> is a read-only property returning the
    /// cell's <c>IText</c>; nothing here writes or calls <c>Update()</c>. LIMIT: the help does NOT document the
    /// numeric cell ids, so cells are read over a bounded id range plus the ids that were non-empty BEFORE the
    /// operation — a cell the operation CLEARED keeps its value only through that second list. MEASURED:
    /// <c>IStamp.GetNextColumnId(0)</c> did not walk a populated stamp, so the ids come from the range.
    /// History: docs/decisions/drawings.md#stamp-rebuild-changes</remarks>
    private IReadOnlyDictionary<int, string?>? TryReadStampCells(
        DocumentEntry document, IEnumerable<int>? alsoRead, out string? note)
    {
        note = null;
        IStamp? stamp = null;
        try
        {
            stamp = TryStamp(document);
            if (stamp is null)
            {
                note = "stamp_not_read — лист не отдал основную надпись, ячейки не прочитаны";
                return null;
            }

            return ReadStampCells(stamp, alsoRead);
        }
        catch (COMException)
        {
            note = "stamp_not_read — чтение основной надписи прервалось исключением COM";
            return null;
        }
    }

    private static IReadOnlyDictionary<int, string?> ReadStampCells(
        IStamp stamp, IEnumerable<int>? alsoRead)
    {
        var values = new Dictionary<int, string?>();
        for (var id = 0; id < StampCellScanLimit; id++)
        {
            var text = ReadStampCellText(stamp, id);
            if (text is not null)
            {
                values[id] = text;
            }
        }

        if (alsoRead is not null)
        {
            foreach (var extra in alsoRead)
            {
                if (!values.ContainsKey(extra))
                {
                    values[extra] = ReadStampCellText(stamp, extra);
                }
            }
        }

        return values;
    }

    /// <summary>Upper bound of the id scan. DOC: the numeric ids are not documented; MEASURED on the GOST
    /// layout the filled cells sit far below this bound (name, designation and scale are within 0..12), and
    /// a stamp with more cells than the bound would report only the cells inside it.</summary>
    private const int StampCellScanLimit = 64;

    private static string? ReadStampCellText(IStamp stamp, int id) =>
        ReadStampCell(stamp, id).Value;

    /// <summary>What one stamp cell holds: whether it answered, its text, and whether that text is a
    /// reference rather than a literal.</summary>
    private readonly record struct StampCellReading(bool Exists, string? Value, string? Link);

    private const string StampCellLinkHyperText = "hypertext";
    private const string StampCellLinkExpression = "expression";

    /// <summary>Read one stamp cell, its value and whether it carries a reference.</summary>
    /// <remarks>DOC: <c>istamp_text.html</c> — <c>IStamp.Text(Id)</c> is read-only and yields the cell's
    /// <c>IText</c>; <c>itextitem_itemtype.html</c> and <c>kstextitemenum.html</c> — a text item's type,
    /// where <c>ksTItHyperText</c> is a reference to text or to an object position. MEASURED: the scale
    /// cell of an associative drawing reads as <c>^(#3~1:1)…type=view…~</c>; that form is named as a
    /// reference too, because writing a literal destroys the link either way.
    /// History: docs/decisions/drawings.md#stamp-linked-cell</remarks>
    private static StampCellReading ReadStampCell(IStamp stamp, int id)
    {
        IText? cell = null;
        try
        {
            cell = stamp.get_Text(id) as IText;
            if (cell is null)
            {
                return default;
            }

            var value = cell.Str;
            var link = CellHasHyperText(cell)
                ? StampCellLinkHyperText
                : LooksLikeExpression(value) ? StampCellLinkExpression : null;
            return new StampCellReading(true, value, link);
        }
        catch (COMException)
        {
            // A COM refusal on read is "not read", never an empty string: the absence of a value and the
            // absence of a readable cell are different states.
            return default;
        }
        finally
        {
            ComApartment.Release(cell);
        }
    }

    /// <summary>Whether the cell's text carries a <c>ksTItHyperText</c> item — a documented reference.</summary>
    private static bool CellHasHyperText(IText cell)
    {
        try
        {
            for (var lineIndex = 0; lineIndex < cell.Count; lineIndex++)
            {
                ITextLine? line = null;
                try
                {
                    line = cell.get_TextLine(lineIndex) as ITextLine;
                    if (line is null)
                    {
                        continue;
                    }

                    for (var itemIndex = 0; itemIndex < line.Count; itemIndex++)
                    {
                        ITextItem? item = null;
                        try
                        {
                            item = line.get_TextItem(itemIndex) as ITextItem;
                            if (item is not null && item.ItemType == ksTextItemEnum.ksTItHyperText)
                            {
                                return true;
                            }
                        }
                        catch (COMException)
                        {
                            return false;
                        }
                        finally
                        {
                            ComApartment.Release(item);
                        }
                    }
                }
                catch (COMException)
                {
                    return false;
                }
                finally
                {
                    ComApartment.Release(line);
                }
            }
        }
        catch (COMException)
        {
            return false;
        }

        return false;
    }

    /// <summary>The MEASURED text form of a reference-parameter cell (<c>^(#3~1:1)…~</c>).</summary>
    private static bool LooksLikeExpression(string? value) =>
        value is not null && value.StartsWith("^(#", StringComparison.Ordinal);

    /// <summary>Whether any requested cell now reads differently from before the call.</summary>
    private static bool AnyCellMoved(
        IStamp stamp, IReadOnlyDictionary<string, int> ids, IReadOnlyDictionary<string, string?> before)
    {
        foreach (var (cellIdText, cellId) in ids)
        {
            if (!string.Equals(ReadStampCellText(stamp, cellId), before[cellIdText], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The requested cells as they read NOW: the answer to "what did a mid-write refusal leave".
    /// </summary>
    private static Dictionary<string, string?> ReadCellsNow(IStamp stamp, IReadOnlyDictionary<string, int> ids)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (cellIdText, cellId) in ids)
        {
            values[cellIdText] = ReadStampCellText(stamp, cellId);
        }

        return values;
    }

    /// <summary>The kernel's own changed-since-save flag, read through the documented route.</summary>
    /// <remarks>DOC: <c>ikompasdocument_changed.html</c> — <c>Changed</c> is read-only, TRUE when the
    /// document changed since the last save. <c>null</c> means "not read" (no API7 document or a COM
    /// refusal) and is never reported as <c>false</c>. History: docs/decisions/drawings.md#stamp-linked-cell
    /// </remarks>
    private bool? KompasDocumentChanged(DocumentEntry document)
    {
        try
        {
            return DocumentAsApi7(document)?.Changed;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static bool CarriesDocumentChange(KompasContractException error) =>
        error.Details is { } details && details.ContainsKey("document_changed");

    /// <summary>Adds the change answer to a refusal, keeping its code, policy and every existing detail.</summary>
    private static KompasContractException WithDocumentChange(
        KompasContractException error, bool? documentChanged, bool? kompasBefore, bool? kompasAfter)
    {
        if (CarriesDocumentChange(error))
        {
            return error;
        }

        var details = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["document_changed"] = documentChanged,
            ["kompas_document_changed_before"] = kompasBefore,
            ["kompas_document_changed_after"] = kompasAfter,
        };
        if (error.Details is { } existing)
        {
            foreach (var (key, value) in existing)
            {
                details[key] = value;
            }
        }

        return new KompasContractException(
            error.Code, error.Message, error.RetryPolicy, error.PartialEffects, error.Hresult, details);
    }

    /// <summary>The cells an operation changed, or null when the stamp could not be read around it.</summary>
    private static IReadOnlyList<TitleBlockCellChange>? StampChanges(
        IReadOnlyDictionary<int, string?>? before, IReadOnlyDictionary<int, string?>? after,
        string? readNote, List<string> unverified)
    {
        if (before is null || after is null)
        {
            if (readNote is not null)
            {
                unverified.Add(readNote);
            }

            return null;
        }

        var changes = TitleBlockCells.Changed(before, after);
        if (changes.Count > 0)
        {
            // Named, not refused: the refill is the kernel's own associative behaviour, and the caller needs
            // the old values to restore what it wrote — a silent change here is the defect.
            unverified.Add(
                "title_block_cells_changed — операция перезаписала основную надпись: "
                + string.Join("; ", changes.Select(c =>
                    $"ячейка {c.CellId} «{c.Before ?? "не прочитана"}» → «{c.After ?? "не прочитана"}»"))
                + ". Связанные ячейки ядро заполняет из СВОЙСТВ МОДЕЛИ (на измеренной раскладке: 1 - "
                + "ksPart.name, 2 - ksPart.marking), поэтому записанный литерал в них не держится. "
                + "Выход: задать свойства модели при её создании (kompas_create_document, kind=part, "
                + "name/marking) либо заполнить ячейки заново после перестроения (kompas_set_title_block)");
        }

        return changes;
    }

    private static IReadOnlyList<TitleBlockCellChangeDto> ToStampChangeDtos(
        IReadOnlyList<TitleBlockCellChange> changes) =>
        changes
            .Select(c => new TitleBlockCellChangeDto(
                c.CellId.ToString(CultureInfo.InvariantCulture), c.Before, c.After))
            .ToList();

    /// <summary>Whether the drawing carries at least one ASSOCIATIVE view (a projection of a model file);
    /// such a drawing may refill the stamp's name cell from the model, which an immediate re-read cannot
    /// show. Unreadable views count as "yes": the conservative answer names the limit.</summary>
    private bool HasAssociationViews(DocumentEntry document)
    {
        var views = Api7Views.Of(RequireDrawing7(document));
        if (views is null)
        {
            return true;
        }

        for (var i = 0; i < views.Count; i++)
        {
            IView? view = null;
            try
            {
                view = views.get_View(i);
                if (view is IAssociationView)
                {
                    return true;
                }
            }
            catch (COMException)
            {
                return true;
            }
            finally
            {
                ComApartment.Release(view);
            }
        }

        return false;
    }

    /// <summary>Obtain the drawing's technical-requirements block
    /// (<c>idrawingdocument_technicaldemand.html</c>).</summary>
    private ITechnicalDemand RequireTechnicalDemand(DocumentEntry document)
    {
        var drawing7 = RequireDrawing7(document);
        return drawing7.TechnicalDemand as ITechnicalDemand
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Чертёж «{document.Id}» не отдал блок технических требований (TechnicalDemand = null).",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });
    }

    /// <summary>Where the technical-requirements block sits on its sheet, as READ from the document.</summary>
    /// <remarks>Every member is nullable on purpose: <c>null</c> means "the call did not happen" and
    /// differs from <c>false</c> ("the call happened and said no") — mixing them would pass a failed read
    /// off as a product refusal. History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    private sealed record DemandPlacement(
        bool? AutoPlacement,
        bool? WithinSheet,
        string? Observed,
        string? Reason,
        IReadOnlyList<double>? Gabarits = null,
        IReadOnlyList<double>? Frames = null,
        string? RawShape = null,
        int? Blocks = null);

    /// <summary>Read the block's bounds and the sheet's free area; never writes.</summary>
    /// <remarks>DOC: <c>itechnicaldemand_blocksgabarits.html</c> — <c>BlocksGabarits</c> is a
    /// <c>VT_ARRAY|VT_R8</c> of «габариты технических требований»; <c>itechnicaldemand_props.html</c> also
    /// lists the read-only <c>BlocksStartLineNumbers</c> (VT_ARRAY|VT_I4), one entry per block;
    /// <c>ikompasdocument_layoutsheets.html</c> and <c>ilayoutsheet_getplaceinsideframes.html</c> — the
    /// sheet; <c>GetPlaceInsideFrames(Left, Top, Right, Bottom)</c> gives «свободное место внутри рамок».
    /// INVARIANT: what the property returned is NAMED (type and element count) even when it is not the four
    /// numbers, so a gap is reported as measured, never as a failure of the request.
    /// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    private DemandPlacement ReadDemandPlacement(DocumentEntry document, ITechnicalDemand demand)
    {
        var autoPlacement = SafeBool(() => demand.AutoPlacement);
        var (raw, rawFailure) = ReadRaw(() => demand.BlocksGabarits);
        var gabarits = AsDoubles(raw);
        var shape = DescribeRaw(raw, rawFailure);
        var blocks = SafeLength(() => demand.BlocksStartLineNumbers);
        var frames = SafeDoubles(() => ReadSheetFrames(document));

        if (gabarits is not { Count: > 0 } || DemandBlockPlacement.Union(gabarits) is not { Length: 4 } union)
        {
            return new DemandPlacement(autoPlacement, null, null,
                "BlocksGabarits вернул " + shape + ", блоков " + Number(blocks)
                + ": габарит не сводится к четвёркам чисел", RawShape: shape, Blocks: blocks);
        }
        if (blocks is int declaredBlocks && DemandBlockPlacement.BlockCount(gabarits) != declaredBlocks)
        {
            // The line numbers and the box array disagree: neither is used to overrule the other.
            return new DemandPlacement(autoPlacement, null, null,
                "BlocksGabarits вернул " + shape + ", а BlocksStartLineNumbers называет блоков "
                + Number(blocks) + ": числа расходятся, габарит не выбран", RawShape: shape, Blocks: blocks);
        }
        if (frames is not { Count: 4 })
        {
            return new DemandPlacement(autoPlacement, null, null,
                "свободное место листа не прочитано", Gabarits: union, RawShape: shape, Blocks: blocks);
        }

        var within = DemandBlockPlacement.WithinSheet(union, frames);
        var blockCount = DemandBlockPlacement.BlockCount(gabarits) ?? 1;
        // What the property returned is NAMED in the answer: the read is the evidence, and a client
        // comparing blocks needs to see how many the kernel laid out and where each one sits.
        var observed = DemandBlockPlacement.DescribeDemand(union, frames)
            + "; BlocksGabarits: " + shape + ", блоков " + Number(blockCount)
            + (blockCount > 1 ? " (" + DemandBlockPlacement.DescribeBlocks(gabarits) + ")" : string.Empty);

        return new DemandPlacement(autoPlacement, within, observed, null, union, frames, shape, blocks);
    }

    /// <summary>The property's value with the reason a call failed, so "null" and "threw" differ.</summary>
    private static (object? Value, string? Failure) ReadRaw(Func<object?> call)
    {
        try
        {
            return (call(), null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (null, ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>What a VARIANT property returned, in words: its type and, for an array, its length.</summary>
    private static string DescribeRaw(object? value, string? failure) => failure is not null
        ? "ошибку вызова (" + failure + ")"
        : value switch
        {
            null => "null",
            Array array => array.GetType().Name + " из " + Number(array.Length) + " элементов",
            _ => value.GetType().FullName ?? value.GetType().Name,
        };

    /// <summary>Number of elements of a VARIANT array, or <c>null</c> when the property did not answer.</summary>
    private static int? SafeLength(Func<object?> call)
    {
        try
        {
            return call() is Array array ? array.Length : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static string Number(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано";

    /// <summary>Move the block ABOVE the stamp through the WRITABLE <c>BlocksGabarits</c>, keeping the
    /// block's size clamped to the free area; true when the write was not refused.</summary>
    /// <remarks>MEASURED: the auto-placement flag alone does NOT relocate a block that already sits
    /// outside the sheet, so the documented write of <c>BlocksGabarits</c> is what actually sets the
    /// placement; its four numbers are the two corner pairs in sheet mm ({0,2} = X, {1,3} = Y, measured
    /// on a fresh drawing). MEASURED: an explicit gabarits write turns <c>AutoPlacement</c> off — the two
    /// are mutually exclusive, so the flag is not a verdict after this call.
    /// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    private bool TryMoveDemandInsideSheet(
        ITechnicalDemand demand, IReadOnlyList<double> gabarits, IReadOnlyList<double> frames)
    {
        try
        {
            demand.BlocksGabarits = DemandBlockPlacement.FitAboveStamp(gabarits, frames);
            demand.Update();
            return true;
        }
        catch (COMException)
        {
            // Named by the re-read in the caller: the write is a parameter, not the verdict.
            return false;
        }
    }

    /// <summary>Whether a re-read box is the requested one, corner by corner.</summary>
    /// <remarks>INVARIANT: the comparison normalises the corner order and allows the kernel's own
    /// rounding step, so a written box that arrived is not called "not applied" over float noise.
    /// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    private static bool SameBox(IReadOnlyList<double> read, IReadOnlyList<double> wanted)
    {
        static (double Left, double Right) X(IReadOnlyList<double> box) =>
            box[0] <= box[2] ? (box[0], box[2]) : (box[2], box[0]);
        static (double Bottom, double Top) Y(IReadOnlyList<double> box) =>
            box[1] <= box[3] ? (box[1], box[3]) : (box[3], box[1]);

        var (readLeft, readRight) = X(read);
        var (readBottom, readTop) = Y(read);
        var (wantLeft, wantRight) = X(wanted);
        var (wantBottom, wantTop) = Y(wanted);
        return Math.Abs(readLeft - wantLeft) <= DemandBlockPlacement.ToleranceMm
            && Math.Abs(readRight - wantRight) <= DemandBlockPlacement.ToleranceMm
            && Math.Abs(readBottom - wantBottom) <= DemandBlockPlacement.ToleranceMm
            && Math.Abs(readTop - wantTop) <= DemandBlockPlacement.ToleranceMm;
    }

    /// <summary>Names of the views whose box shares area with the block, empty when none or unreadable.</summary>
    /// <remarks>MEASURED: an auto-placed block can lie over the drawing's main view, and the answer used to
    /// say nothing about it. INVARIANT: this is a WARNING — only the client knows the layout it wants, so the
    /// block is not moved on its behalf; a view collection that cannot be read yields no names, not a claim
    /// that nothing overlaps. History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    private IReadOnlyList<string> OverlappedViews(DocumentEntry document, IReadOnlyList<double>? block)
    {
        if (block is not { Count: 4 })
        {
            return Array.Empty<string>();
        }

        var rows = TryReadAllViewRows(document);
        if (rows is null)
        {
            return Array.Empty<string>();
        }

        var names = new List<string>();
        foreach (var row in rows)
        {
            if (BoxOverlap.Intersects(block, RowGabarit(row)))
            {
                names.Add(ViewLabel(row.Name, row.Number));
            }
        }

        return names;
    }

    /// <summary>The sheet's free area inside the frames, in sheet mm; <c>null</c> when unreadable.</summary>
    private IReadOnlyList<double>? ReadSheetFrames(DocumentEntry document)
    {
        if (RequireDrawing7(document).LayoutSheets is not ILayoutSheets sheets || sheets.Count == 0)
        {
            return null;
        }

        if (sheets[(object)0] is not ILayoutSheet sheet)
        {
            return null;
        }

        return sheet.GetPlaceInsideFrames(out var left, out var top, out var right, out var bottom)
            ? new[] { left, top, right, bottom }
            : null;
    }

    // ── sheet format (ILayoutSheet.Format → ISheetFormat + Update) ─────────────────────────────────────

    /// <summary>Check the sheet fields of a request and return them, or <c>null</c> when none was given.</summary>
    /// <remarks>INVARIANT: the vocabulary is decided by <see cref="SheetFormatRule.Validate"/> BEFORE any COM
    /// call, and its refusal is passed through with the field and the allowed values it named — a typo must not
    /// create a document or leave a half-changed sheet. History: docs/decisions/drawings.md#sheet-format</remarks>
    private static SheetFormatRule.Request? ValidateSheetRequest(
        string? format, string? orientation, int? multiplicity, double? widthMm, double? heightMm,
        bool formatRequired)
    {
        var verdict = SheetFormatRule.Validate(
            format, orientation, multiplicity, widthMm, heightMm, formatRequired);
        if (verdict.Refusal is null)
        {
            return verdict.Request;
        }

        throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            verdict.Refusal,
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["field"] = verdict.Field,
                ["value"] = verdict.Value,
                ["allowed"] = verdict.Allowed,
            });
    }

    /// <summary>The drawing's layout sheet, or a named refusal when the document does not give one.</summary>
    /// <remarks>DOC: <c>ikompasdocument_layoutsheets.html</c> — <c>LayoutSheets</c> is the collection of the
    /// drawing's sheets; <c>ilayoutsheet_format.html</c> — its <c>Format</c> is a read-only pointer to the
    /// writable <c>ISheetFormat</c>. History: docs/decisions/drawings.md#sheet-format</remarks>
    private ILayoutSheet RequireSheet(DocumentEntry document)
    {
        try
        {
            if (RequireDrawing7(document).LayoutSheets is ILayoutSheets sheets && sheets.Count > 0
                && sheets[(object)0] is ILayoutSheet sheet)
            {
                return sheet;
            }
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Чертёж «{document.Id}» не отдал лист: ILayoutSheet недоступен ({ex.Message}).",
                RetryPolicy.Never,
                hresult: ex.HResult,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"Чертёж «{document.Id}» не отдал лист (LayoutSheets пуст): формат листа недоступен.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["document_id"] = document.Id });
    }

    /// <summary>The sheet as the DOCUMENT reads it: every member null means «не прочитано».</summary>
    /// <remarks>INVARIANT: the sides are read from the document (<c>FormatWidth</c>/<c>FormatHeight</c>)
    /// rather than derived from the format word — MEASURED: A5 reads 148.5 there, and multiplicity is already
    /// applied to those two numbers. History: docs/decisions/drawings.md#sheet-format</remarks>
    private static SheetDto SheetOf(ILayoutSheet sheet)
    {
        var format = sheet.Format as ISheetFormat;
        var frames = frameOf(sheet);
        return new SheetDto
        {
            Format = format is null ? null : WordOf(EnumOrNull<ksDocumentFormatEnum>(() => format.Format)),
            Orientation = format is null ? null : OrientationOf(Bool(() => format.VerticalOrientation)),
            Multiplicity = format is null ? null : Int(() => format.FormatMultiplicity),
            WidthMm = format is null ? null : Double(() => format.FormatWidth),
            HeightMm = format is null ? null : Double(() => format.FormatHeight),
            FrameLeftMm = frames?[0],
            FrameTopMm = frames?[1],
            FrameRightMm = frames?[2],
            FrameBottomMm = frames?[3],
        };

        static IReadOnlyList<double>? frameOf(ILayoutSheet sheet)
        {
            try
            {
                return sheet.GetPlaceInsideFrames(out var left, out var top, out var right, out var bottom)
                    ? new[] { left, top, right, bottom }
                    : null;
            }
            catch (COMException)
            {
                return null;
            }
        }
    }

    /// <summary>The sheet of a drawing, or <c>null</c> with the reason NAMED in <paramref name="unverified"/>.</summary>
    private SheetDto? TryReadSheet(DocumentEntry document, List<string> unverified)
    {
        try
        {
            return SheetOf(RequireSheet(document));
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            unverified.Add("sheet_not_read — лист чертежа не прочитан: " + ex.Message);
            return null;
        }
    }

    /// <summary>Wire word of the documented format enum; null for a value the enum does not publish.</summary>
    /// <remarks>DOC: <c>ksdocumentformatenum.html</c> — <c>ksFormatA0=0 … ksFormatA5=5, ksFormatUser=6</c>.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    private static string? WordOf(ksDocumentFormatEnum? code) => code switch
    {
        ksDocumentFormatEnum.ksFormatA0 => "a0",
        ksDocumentFormatEnum.ksFormatA1 => "a1",
        ksDocumentFormatEnum.ksFormatA2 => "a2",
        ksDocumentFormatEnum.ksFormatA3 => "a3",
        ksDocumentFormatEnum.ksFormatA4 => "a4",
        ksDocumentFormatEnum.ksFormatA5 => "a5",
        ksDocumentFormatEnum.ksFormatUser => SheetFormatRule.UserFormat,
        _ => null,
    };

    private static ksDocumentFormatEnum SheetCode(string word) => SheetFormatRule.Normalize(word) switch
    {
        "a0" => ksDocumentFormatEnum.ksFormatA0,
        "a1" => ksDocumentFormatEnum.ksFormatA1,
        "a2" => ksDocumentFormatEnum.ksFormatA2,
        "a3" => ksDocumentFormatEnum.ksFormatA3,
        "a4" => ksDocumentFormatEnum.ksFormatA4,
        "a5" => ksDocumentFormatEnum.ksFormatA5,
        _ => ksDocumentFormatEnum.ksFormatUser,
    };

    private static string? OrientationOf(bool? vertical) => vertical is null ? null : vertical.Value ? "portrait" : "landscape";

    /// <summary>Write the request into the format object and commit it with the documented <c>Update()</c>.</summary>
    /// <remarks>DOC: <c>ilayoutsheet_format.html</c> — «После изменения значений свойств формата листа, для
    /// того чтобы изменения вступили в силу, надо вызвать метод Update»; <c>ilayoutsheet_update.html</c> — every
    /// change of the sheet and of its format applies only after that call. MEASURED: the free place inside the
    /// frames stays at the old size until <c>Update()</c> runs, so the call is not cosmetic.
    /// INVARIANT: the boolean Update returns is reported, never used as the verdict: the sheet is re-read.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    private static bool ApplySheetFormat(ILayoutSheet sheet, SheetFormatRule.Request request)
    {
        var format = sheet.Format as ISheetFormat
            ?? throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "ILayoutSheet.Format не приводится к ISheetFormat: формат листа недоступен.",
                RetryPolicy.Never);

        format.Format = SheetCode(request.Format);
        if (request.IsUser)
        {
            format.FormatWidth = request.WidthMm!.Value;
            format.FormatHeight = request.HeightMm!.Value;
        }
        else
        {
            if (request.Orientation is { } orientation)
            {
                format.VerticalOrientation = orientation == "portrait";
            }

            if (request.Multiplicity is { } multiplicity)
            {
                format.FormatMultiplicity = multiplicity;
            }
        }

        return sheet.Update();
    }

    /// <summary>Whether the sheet the document READ already carries everything the request asked for.</summary>
    /// <remarks>INVARIANT: a field the document did not answer makes the answer false, so an unread sheet is
    /// never reported as «уже такой» and the write is not skipped on a guess.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    private static bool SheetHolds(SheetDto sheet, SheetFormatRule.Request request)
    {
        if (SheetFormatRule.Normalize(sheet.Format) != request.Format)
        {
            return false;
        }

        if (request.IsUser)
        {
            return Close(sheet.WidthMm, request.WidthMm) && Close(sheet.HeightMm, request.HeightMm);
        }

        if (request.Orientation is { } orientation
            && SheetFormatRule.Normalize(sheet.Orientation) != orientation)
        {
            return false;
        }

        return request.Multiplicity is not { } multiplicity || sheet.Multiplicity == multiplicity;

        static bool Close(double? read, double? wanted) =>
            read is { } value && wanted is { } target && Math.Abs(value - target) <= 0.01d;
    }

    /// <summary>One line naming what the document reads against what was asked, in the words the help uses.</summary>
    private static string DescribeSheet(SheetDto sheet)
    {
        var sides = sheet.WidthMm is { } width && sheet.HeightMm is { } height
            ? string.Format(CultureInfo.InvariantCulture, "{0:F1}×{1:F1} мм", width, height)
            : "стороны не прочитаны";
        var multiplicity = sheet.Multiplicity is { } value
            ? "кратность " + value.ToString(CultureInfo.InvariantCulture)
            : "кратность не прочитана";
        return SheetFormatRule.Describe(sheet.Format, sheet.Orientation) + ", " + sides + ", " + multiplicity;
    }

    /// <summary>Give an existing drawing a different sheet format.</summary>
    /// <remarks>INVARIANT: the answer carries the sheet the document read BEFORE and AFTER the change, never the
    /// request echoed; a value that does not match the request is a refusal with both readings, not a success.
    /// INVARIANT: a request the sheet already satisfies is answered without a write and without a revision bump,
    /// because nothing changed. DOC: the pages named on <see cref="SetSheetFormatCommand"/>.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    public SetSheetFormatResult SetSheetFormat(SetSheetFormatCommand command)
    {
        var request = ValidateSheetRequest(
            command.SheetFormat, command.SheetOrientation, command.SheetMultiplicity,
            command.SheetWidthMm, command.SheetHeightMm, formatRequired: true)!;

        var document = RequireDrawing(command.DocumentId, command.ExpectedRevision);
        var sheet = RequireSheet(document);
        var before = SheetOf(sheet);
        if (SheetHolds(before, request))
        {
            var unchanged = new VerificationDto(
                VerificationLevel.StructureChecked,
                new[]
                {
                    new NamedCheck("sheet_format_read_back", SheetHolds(before, request),
                        DescribeSheet(before), DescribeSheet(before)),
                },
                new[] { "sheet_format_unchanged — лист уже имел запрошенные параметры: запись не выполнялась, "
                    + "ревизия не поднята" });
            return new SetSheetFormatResult(before, before, unchanged, DocumentChanged: false);
        }

        var updateReturned = ApplySheetFormat(sheet, request);
        // The sheet is part of the document: a change that landed invalidates every reference minted before,
        // and the revision moves BEFORE a refusal that follows it, so a refusal never leaves live references
        // to a changed document.
        BumpRevision(document, "drawing.set_sheet_format");

        var after = SheetOf(sheet);
        var checks = new List<NamedCheck>
        {
            new("sheet_format_read_back",
                SheetFormatRule.Normalize(after.Format) == request.Format,
                SheetFormatRule.Describe(after.Format, after.Orientation),
                SheetFormatRule.Describe(request.Format, request.Orientation ?? after.Orientation)),
        };
        if (!request.IsUser && request.Orientation is { } orientation)
        {
            checks.Add(new NamedCheck("sheet_orientation_read_back",
                SheetFormatRule.Normalize(after.Orientation) == orientation,
                after.Orientation ?? "не прочитано", orientation));
        }

        if (!request.IsUser && request.Multiplicity is { } multiplicity)
        {
            checks.Add(new NamedCheck("sheet_multiplicity_read_back", after.Multiplicity == multiplicity,
                after.Multiplicity?.ToString(CultureInfo.InvariantCulture) ?? "не прочитано",
                multiplicity.ToString(CultureInfo.InvariantCulture)));
        }

        if (request.IsUser)
        {
            checks.Add(new NamedCheck("sheet_size_read_back",
                after.WidthMm is { } readWidth && after.HeightMm is { } readHeight
                && request.WidthMm is { } wantedWidth && request.HeightMm is { } wantedHeight
                && Math.Abs(readWidth - wantedWidth) <= 0.01d && Math.Abs(readHeight - wantedHeight) <= 0.01d,
                string.Format(CultureInfo.InvariantCulture, "{0}×{1}", after.WidthMm, after.HeightMm),
                string.Format(CultureInfo.InvariantCulture, "{0}×{1}", request.WidthMm, request.HeightMm)));
        }

        var unverified = new List<string>();
        if (after.FrameLeftMm is null)
        {
            unverified.Add("sheet_frames_not_read — свободное место внутри рамок (GetPlaceInsideFrames) не "
                + "прочитано: перенос рамки и основной надписи не подтверждён чтением");
        }

        var matched = checks.All(check => check.Passed);
        if (!matched)
        {
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                "Формат листа записан, но документ читает не то, что просили: было "
                + DescribeSheet(before) + ", прочитано " + DescribeSheet(after) + ". Изменение листа "
                + "осталось в документе (частичный эффект): ревизия "
                + document.Revision.ToString(CultureInfo.InvariantCulture) + ". Выход: назовите формат из "
                + "документированного перечня и прочитайте лист через kompas_get_context (поле sheet).",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["sheet_before"] = before,
                    ["sheet_after"] = after,
                    ["sheet_requested"] = new
                    {
                        format = request.Format,
                        orientation = request.Orientation,
                        multiplicity = request.Multiplicity,
                        width_mm = request.WidthMm,
                        height_mm = request.HeightMm,
                    },
                    ["update_returned"] = updateReturned,
                    ["revision_after"] = document.Revision,
                });
        }

        var warnings = new List<string>();
        if (!updateReturned)
        {
            warnings.Add("sheet_update_returned_false — ILayoutSheet.Update() вернул false, хотя лист "
                + "перечитан и совпадает с запросом: возврат метода не вердикт, вердикт — чтение");
        }

        var verification = new VerificationDto(VerificationLevel.StructureChecked, checks, unverified);
        return new SetSheetFormatResult(before, after, verification, DocumentChanged: true);
    }

    private static IReadOnlyList<double>? SafeDoubles(Func<object?> call)
    {
        try
        {
            return AsDoubles(call());
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>A COM <c>VT_ARRAY|VT_R8</c> as doubles; <c>null</c> when it is not a full numeric array.</summary>
    private static IReadOnlyList<double>? AsDoubles(object? value)
    {
        if (value is not Array array)
        {
            return null;
        }

        var result = new double[array.Length];
        var index = 0;
        foreach (var item in array)
        {
            if (item is null)
            {
                return null;
            }

            result[index++] = Convert.ToDouble(item, CultureInfo.InvariantCulture);
        }

        return result;
    }

    private static void EnsurePoints(IReadOnlyList<double>? point, string name)
    {
        if (point is not { Count: >= 2 })
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Точка '{name}' должна содержать две координаты [x, y].",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { [name] = point });
        }
    }

    private static double Distance(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var dx = a[0] - b[0];
        var dy = a[1] - b[1];
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double DeriveRadius(AddDimensionCommand command)
    {
        if (command.Point2 is { Count: >= 2 })
        {
            return Distance(command.Point1, command.Point2);
        }

        throw new KompasContractException(
            ErrorCodes.InvalidArgument,
            "Радиальный/диаметральный размер требует value_mm либо point2 (точку на окружности): "
            + "радиус не из чего вывести.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["dimension_type"] = command.DimensionType });
    }

    /// <summary>The number a dimension shows, its caption and whether it was overridden - through the
    /// documented extra interface; all three null when the object does not answer QI(IDimensionText).</summary>
    /// <remarks>DOC: <c>idimensiontext_props.html</c> - <c>NominalValue</c>, <c>NominalText</c>,
    /// <c>AutoNominalValue</c>; <c>idimensiontext.html</c> - the interface is an extra one of
    /// <c>ILineDimension</c>/<c>IRadialDimension</c>/<c>IDiametralDimension</c>.
    /// History: docs/decisions/drawings.md#drawing-dimensions-scale</remarks>
    private static (double? Nominal, string? Caption, bool? Overridden, string? SignText) ReadDimensionText(
        object dimension, bool v25)
    {
        if (dimension is not KompasAPI7.IDimensionText text)
        {
            return (null, null, null, null);
        }

        var overridden = SafeBool(() => text.AutoNominalValue) is { } auto ? !auto : (bool?)null;
        string? caption = null;
        try
        {
            // DOC: idimensiontext_props.html - NominalText is the text of the number;
            // itextline_getstr.html - ITextLine.Str is that text. MEASURED: NominalValue RE-READS as the
            // kernel's own value (the sheet radius, doubled for a diametral dimension), NOT as the
            // displayed number, so the number is taken from the TEXT. The caption is OPTIONAL.
            if (text.NominalText is KompasAPI7.ITextLine line)
            {
                caption = SafeString(() => line.Str);
            }
        }
        catch (COMException)
        {
            caption = null;
        }

        // DOC: idimensiontext_signtext.html - the read-only text that REPLACES the sign, typed ITextLine.
        // MEASURED: the shipped wrapper omits the member, so it is read through the typed twin of the
        // installed type library; below v25 nothing is called and the field stays null. A refused read is
        // null like the caption above: both are optional text, and a substitute would claim a value.
        // History: docs/decisions/kompas-v25.md#new-members
        string? signText = null;
        if (v25 && text is IDimensionTextTwin twin)
        {
            try
            {
                signText = twin.get_SignText() is KompasAPI7.ITextLine line ? line.Str : null;
            }
            catch (COMException)
            {
                signText = null;
            }
        }

        return (ViewDimensionScale.ParseNumber(caption), caption, overridden, signText);
    }

    /// <summary>Text and tolerance fields the document holds, read through <c>IDimensionText</c>.</summary>
    /// <remarks>DOC: <c>idimensiontext_props.html</c> — <c>Prefix</c>/<c>Suffix</c> return an
    /// <c>ITextLine</c> whose <c>Str</c> is writable (<c>itextline_str.html</c>); <c>Sign</c>,
    /// <c>Tolerance</c>, <c>ToleranceOn</c>, <c>DeviationOn</c>, <c>DeviationType</c>,
    /// <c>HighDeviationValue</c>, <c>LowDeviationValue</c>, <c>Accuracy</c>.
    /// History: docs/decisions/drawings.md#dimension-text</remarks>
    private readonly record struct DimensionTextFields(
        string? Prefix,
        string? Suffix,
        int? Sign,
        string? Tolerance,
        bool? ToleranceOn,
        bool? DeviationOn,
        double? HighDeviationMm,
        double? LowDeviationMm,
        string? DeviationType,
        int? Accuracy);

    private static DimensionTextFields ReadDimensionTextFields(object dimension)
    {
        if (dimension is not KompasAPI7.IDimensionText text)
        {
            return default;
        }

        string? prefix = null;
        string? suffix = null;
        try
        {
            prefix = text.Prefix is KompasAPI7.ITextLine prefixLine
                ? SafeString(() => prefixLine.Str)
                : null;
            suffix = text.Suffix is KompasAPI7.ITextLine suffixLine
                ? SafeString(() => suffixLine.Str)
                : null;
        }
        catch (COMException)
        {
            prefix = null;
            suffix = null;
        }

        var type = SafeInt(() => (int)text.DeviationType);
        return new DimensionTextFields(
            prefix,
            suffix,
            SafeInt(() => text.Sign),
            SafeString(() => text.Tolerance),
            SafeBool(() => text.ToleranceOn),
            SafeBool(() => text.DeviationOn),
            SafeDouble(() => text.HighDeviationValue),
            SafeDouble(() => text.LowDeviationValue),
            type is null ? null : DeviationTypeName(type.Value),
            SafeInt(() => (int)text.Accuracy));
    }

    private static string? DeviationTypeName(int value) => value switch
    {
        0 => "deviation",
        1 => "limits",
        2 => "line_limits",
        _ => null,
    };

    /// <summary>Apply the requested caption text/tolerance fields BEFORE <c>Update</c>.</summary>
    /// <remarks>INVARIANT: a field that was not asked for is not written. A request the document cannot
    /// answer is refused by name, never silently dropped. History: docs/decisions/drawings.md#dimension-text</remarks>
    private static void ApplyDimensionText(object dimension, AddDimensionCommand command)
    {
        var wanted = command.Prefix is not null || command.Suffix is not null || command.Sign is not null
            || command.Tolerance is not null || command.ToleranceOn is not null
            || command.HighDeviationMm is not null || command.LowDeviationMm is not null
            || command.DeviationOn is not null || command.DeviationType is not null
            || command.Accuracy is not null;
        if (!wanted)
        {
            return;
        }

        if (dimension is not KompasAPI7.IDimensionText text)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Размер не отвечает QI(IDimensionText): текст и допуск записать негде.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = "caption" });
        }

        if ((command.HighDeviationMm is null) != (command.LowDeviationMm is null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Отклонения задаются парой high_deviation_mm и low_deviation_mm: одно без другого не "
                + "определяет допуск.",
                RetryPolicy.Never);
        }

        if (command.Prefix is not null)
        {
            SetTextLine(text.Prefix as KompasAPI7.ITextLine, command.Prefix, "prefix");
        }

        if (command.Suffix is not null)
        {
            SetTextLine(text.Suffix as KompasAPI7.ITextLine, command.Suffix, "suffix");
        }

        if (command.Sign is int sign)
        {
            text.Sign = sign;
        }

        if (command.Tolerance is not null)
        {
            text.Tolerance = command.Tolerance;
        }

        if (command.ToleranceOn is bool toleranceOn)
        {
            text.ToleranceOn = toleranceOn;
        }

        if (command.HighDeviationMm is double high && command.LowDeviationMm is double low
            && !text.InitDeviations(high, low))
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "IDimensionText.InitDeviations вернул false: отклонения не записаны.",
                RetryPolicy.SameOperationId);
        }

        if (command.DeviationOn is bool deviationOn)
        {
            text.DeviationOn = deviationOn;
        }

        if (command.DeviationType is string deviationType)
        {
            text.DeviationType = deviationType switch
            {
                "deviation" => ksDimensionDeviationEnum.ksDimDeviation,
                "limits" => ksDimensionDeviationEnum.ksDimLimits,
                "line_limits" => ksDimensionDeviationEnum.ksDimLineLimits,
                _ => throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Тип отклонений '{deviationType}' не документирован: опубликованы deviation, limits, "
                    + "line_limits (ksDimensionDeviationEnum).",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["deviation_type"] = deviationType }),
            };
        }

        if (command.Accuracy is int accuracy)
        {
            if (accuracy is < -1 or > 10)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"accuracy={accuracy} вне документированного ksAccuracyEnum: -1 (по умолчанию) … 10.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["accuracy"] = accuracy });
            }

            text.Accuracy = (ksAccuracyEnum)accuracy;
        }
    }

    private static void SetTextLine(KompasAPI7.ITextLine? line, string value, string field)
    {
        if (line is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"IDimensionText.{field} не отдал ITextLine: текст записать негде.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = field });
        }

        line.Str = value;
    }

    /// <summary>The caption placement route read back: <c>IDimensionParams</c> is an extra interface.</summary>
    /// <remarks>DOC: <c>idimensionparams_props.html</c> — <c>TextType</c>, <c>ShelfAngle</c>,
    /// <c>ShelfLength</c>; <c>ksdimensiontexttypeenum.html</c> names the three values.
    /// History: docs/decisions/drawings.md#dimension-position-diametral</remarks>
    private static (string? TextType, double? ShelfAngleDeg, double? ShelfLengthMm) ReadDimensionParams(
        object dimension)
    {
        if (dimension is not IDimensionParams parameters)
        {
            return (null, null, null);
        }

        var textType = SafeInt(() => (int)parameters.TextType) switch
        {
            (int)ksDimensionTextTypeEnum.ksDimTAuto => "auto",
            (int)ksDimensionTextTypeEnum.ksDimTManual => "manual",
            (int)ksDimensionTextTypeEnum.ksDTPOnShelf => "shelf",
            _ => null,
        };
        return (textType, SafeDouble(() => parameters.ShelfAngle), SafeDouble(() => parameters.ShelfLength));
    }

    /// <summary>The view scale a dimension's radius must be multiplied by, or 1 if the view reports none.</summary>
    /// <remarks>MEASURED: the kernel scales a dimension's anchor points by the view scale but takes
    /// <c>Radius</c> as-is in sheet mm — docs/decisions/drawings.md#drawing-dimensions-scale.</remarks>
    private static double ReadViewScale(IView view)
    {
        var scale = SafeDouble(() => view.Scale);
        return scale is > 0 ? scale.Value : 1d;
    }

    /// <summary>Write a dimension's displayed number through the documented extra interface.</summary>
    /// <remarks>DOC: <c>idimensiontext.html</c> — <c>IDimensionText</c> is an extra interface of
    /// <c>ILineDimension</c>/<c>IRadialDimension</c>/<c>IDiametralDimension</c>;
    /// <c>idimensiontext_nominalvalue.html</c> — «значение размера», read/write. MEASURED: the value is
    /// applied by <c>Update()</c>, so it must be written BEFORE the update; writing it clears
    /// <c>AutoNominalValue</c>.
    /// History: docs/decisions/drawings.md#drawing-dimensions-scale</remarks>
    private static void SetDimensionNominal(object dimension, double nominal)
    {
        if (dimension is KompasAPI7.IDimensionText text)
        {
            text.NominalValue = nominal;
        }
    }

    /// <summary>The number a dimension DISPLAYS, parsed from the documented caption text; null when the
    /// object does not answer QI(IDimensionText) or its caption is not a plain number.</summary>
    /// <remarks>DOC: <c>idimensiontext_props.html</c> — <c>NominalText</c> is the text of the number;
    /// <c>itextline_getstr.html</c> — <c>ITextLine.Str</c> is that text. MEASURED: <c>NominalValue</c>
    /// RE-READS as the kernel's own value (the sheet radius, doubled for a diametral dimension) rather
    /// than the written one, so the number is verified through the TEXT.
    /// History: docs/decisions/drawings.md#drawing-dimensions-scale</remarks>
    private static double? ReadDimensionNumber(object dimension)
    {
        if (dimension is not KompasAPI7.IDimensionText text)
        {
            return null;
        }

        try
        {
            if (text.NominalText is not KompasAPI7.ITextLine line)
            {
                return null;
            }

            var caption = SafeString(() => line.Str);
            return ViewDimensionScale.ParseNumber(caption);
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>Refuse a radial/diametral dimension that did not read back as requested.</summary>
    /// <remarks>INVARIANT: a re-read centre, radius, number or shelf that disagrees with the request is a
    /// FAILED creation, never a success — the caller would otherwise build a part at the wrong size. The
    /// created object stays in the document, so the revision moves before this refusal names it.</remarks>
    private void RefuseDimensionMismatch(
        string kind, DocumentEntry document, double centreX, double centreY, double sheetRadius,
        double nominal, bool nominalWritten, double? readXc, double? readYc, double? readRadius,
        double? readNumber, IReadOnlyList<double>? requestedShelf = null,
        IReadOnlyList<double>? readShelf = null)
    {
        var mismatches = ViewDimensionScale.Mismatches(
            centreX, centreY, sheetRadius, nominal, nominalWritten, readXc, readYc, readRadius, readNumber)
            .ToList();
        if (requestedShelf is { Count: >= 2 } && !ViewDimensionScale.NearPair(readShelf, requestedShelf))
        {
            mismatches.Add("полка: задано " + PointText(requestedShelf) + ", прочитано "
                + PointText(readShelf));
        }

        if (mismatches.Count == 0)
        {
            return;
        }

        BumpRevision(document, "drawing.add_dimension");
        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            $"Размер '{kind}' создан, но перечитанные параметры расходятся с заданными: "
            + string.Join("; ", mismatches) + ". Размер оставлен в документе.",
            RetryPolicy.SameOperationId,
            details: new Dictionary<string, object?>
            {
                ["dimension_type"] = kind,
                ["document_id"] = document.Id,
                ["partial_effects"] = true,
                ["mismatches"] = mismatches,
            });
    }

    private static string PointText(IReadOnlyList<double>? point) =>
        point is { Count: >= 2 }
            ? point[0].ToString("0.######", CultureInfo.InvariantCulture) + ", "
              + point[1].ToString("0.######", CultureInfo.InvariantCulture)
            : "не прочитано";

    /// <summary>Refuse a linear dimension whose re-read anchor points differ from the request.</summary>
    /// <remarks>INVARIANT: same rule as <see cref="RefuseDimensionMismatch"/> — the points are in VIEW mm,
    /// so a read-back that disagrees means the dimension does not measure what was asked.</remarks>
    private static void RefusePointMismatch(
        DocumentEntry document, IReadOnlyList<double> p1, IReadOnlyList<double> p2, DimensionRowDto row)
    {
        if (ViewDimensionScale.NearPair(row.Point1, p1) && ViewDimensionScale.NearPair(row.Point2, p2))
        {
            return;
        }

        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            "Линейный размер создан, но перечитанные точки привязки расходятся с заданными. "
            + "Размер оставлен в документе.",
            RetryPolicy.SameOperationId,
            details: new Dictionary<string, object?>
            {
                ["dimension_type"] = "linear",
                ["document_id"] = document.Id,
                ["partial_effects"] = true,
                ["point1_requested"] = p1,
                ["point1_read"] = row.Point1,
                ["point2_requested"] = p2,
                ["point2_read"] = row.Point2,
            });
    }

    private static KompasContractException NoCollection(string kind) =>
        new(
            ErrorCodes.CapabilityUnavailable,
            $"Контейнер размеров вида не отдал коллекцию '{kind}'.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["dimension_type"] = kind });

    private static KompasContractException AddReturnedNull(string kind) =>
        new(
            ErrorCodes.GeometryFailed,
            $"Add() для размера '{kind}' вернул null: объект размера не создан.",
            RetryPolicy.SameOperationId);

    private static void ConfirmUpdate(bool updated, string what)
    {
        if (!updated)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Update() для '{what}' вернул false: изменение не подтверждено.",
                RetryPolicy.SameOperationId);
        }
    }

    /// <summary>Read a line dimension into a row and mint its reference.</summary>
    /// <remarks>LIMIT: the reference payload is NULL. <c>IDimension</c> publishes no address, and the RCW
    /// this row is read from is released right after the read — storing it would leave a separated RCW in
    /// the registry. The reference is a display handle only: the server never resolves a dimension
    /// reference back into an object, so there is nothing to look up.</remarks>
    private DimensionRowDto ReadLineDimension(
        DocumentEntry document, ILineDimension dim, string kind, double? valueMm)
    {
        var text = ReadDimensionTextFields(dim);
        var (textType, shelfAngle, shelfLength) = ReadDimensionParams(dim);
        return new DimensionRowDto
        {
            DimensionRef = References.Register("dimension", document.Id, document.Revision, payload: null).Id,
            Kind = kind,
            ValueMm = valueMm,
            Point1 = SafePair(() => dim.X1, () => dim.Y1),
            Point2 = SafePair(() => dim.X2, () => dim.Y2),
            PositionMm = SafePair(() => dim.X3, () => dim.Y3),
            Valid = SafeBool(() => dim.Valid),
            Prefix = text.Prefix,
            Suffix = text.Suffix,
            Sign = text.Sign,
            Tolerance = text.Tolerance,
            ToleranceOn = text.ToleranceOn,
            DeviationOn = text.DeviationOn,
            HighDeviationMm = text.HighDeviationMm,
            LowDeviationMm = text.LowDeviationMm,
            DeviationType = text.DeviationType,
            Accuracy = text.Accuracy,
            TextType = textType,
            ShelfAngleDeg = shelfAngle,
            ShelfLengthMm = shelfLength,
        };
    }

    /// <summary>Whether a documentation-named export format is published, and the document type the
    /// converter produces for it.</summary>
    /// <remarks>DOC: <c>iconverter_getfilter.html</c> — at export the first argument is the document type
    /// the converter PRODUCES, and the constant block for the DXF/DWG converter publishes
    /// <c>FORMAT_DXF=1</c> and <c>FORMAT_DWG=2</c>. Those numeric values are the converter's own
    /// document-type codes; the command id used at the call site is the library's, taken from
    /// <c>GetFilter</c> and not from here.</remarks>
    private static bool TryResolveExportFormat(string format, out string wire, out int docType)
    {
        switch (format.Trim().ToLowerInvariant())
        {
            case "dxf":
                wire = "dxf";
                docType = ExportDocType.Dxf;
                return true;
            case "dwg":
                wire = "dwg";
                docType = ExportDocType.Dwg;
                return true;
            default:
                wire = format;
                docType = 0;
                return false;
        }
    }

    private static (long ByteLength, string Signature) ConfirmExportedFile(
        string path, string format, out string signature)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Конвертер сообщил об успехе, но файла '{path}' нет.",
                RetryPolicy.SameOperationId);
        }

        signature = format switch
        {
            "dxf" => DetectDxfSignature(path),
            "dwg" => DetectDwgSignature(path),
            _ => "unknown",
        };

        return (info.Length, signature);
    }

    /// <summary>Confirm the exported file is the expected format, reporting WHAT was found.</summary>
    /// <remarks>INVARIANT: the format is read from the file's own CONTENT, never from its extension. A
    /// file named <c>.dxf</c> that is really something else must be reported as that something else.
    /// MEASURED: a native KOMPAS drawing (<c>.cdw</c>) is a ZIP container («PK\x03\x04») whose
    /// <c>FileInfo</c> member declares <c>FileTypeName=Kompas.cdw</c>; the earlier revision presented such
    /// a container as a successful DXF/DWG export. A container is therefore named as a container and is
    /// NOT accepted as either published format. History: docs/decisions/drawings.md#export-formats</remarks>
    private static string DetectDxfSignature(string path)
    {
        try
        {
            var zip = DetectZipContainer(path);
            if (zip is not null)
            {
                return zip;
            }

            using var reader = new StreamReader(path);
            var first = reader.ReadLine()?.Trim();
            var second = reader.ReadLine()?.Trim();
            if (first == "0" && string.Equals(second, "SECTION", StringComparison.OrdinalIgnoreCase))
            {
                return "dxf_section_header";
            }

            return first is null ? "unknown" : $"unexpected:{first}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unknown";
        }
    }

    /// <summary>DWG files start with the ASCII signature "AC10xx". Report it, or the ZIP shape (see
    /// <see cref="DetectDxfSignature"/>).</summary>
    private static string DetectDwgSignature(string path)
    {
        try
        {
            var zip = DetectZipContainer(path);
            if (zip is not null)
            {
                return zip;
            }

            using var stream = File.OpenRead(path);
            var buffer = new byte[6];
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read >= 6 && buffer[0] == (byte)'A' && buffer[1] == (byte)'C' && buffer[2] == (byte)'1' && buffer[3] == (byte)'0')
            {
                return "dwg_ac10xx";
            }

            return "unknown";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unknown";
        }
    }

    /// <summary>If the file is a ZIP container, report it by shape and member set; else null.</summary>
    /// <remarks>REPORTING ONLY: the container shape is returned so the caller can NAME what was found —
    /// it is never treated as success for any published format. The container's member set is read from
    /// its central directory, not by decompressing the file.</remarks>
    private static string? DetectZipContainer(string path)
    {
        using var stream = File.OpenRead(path);
        var head = new byte[4];
        if (stream.Read(head, 0, 4) < 4
            || head[0] != (byte)'P' || head[1] != (byte)'K'
            || head[2] != 0x03 || head[3] != 0x04)
        {
            return null;
        }

        // Read the member names from the central directory rather than trusting the local header: the
        // central directory is what any reader uses to decide the container's content.
        stream.Seek(0, SeekOrigin.Begin);
        using var reader = new BinaryReader(stream);
        var length = (int)Math.Min(stream.Length, 4 * 1024 * 1024);
        stream.Seek(Math.Max(0, stream.Length - length), SeekOrigin.Begin);
        var tail = reader.ReadBytes(length);
        var idx = LastIndexOf(tail, new byte[] { 0x50, 0x4b, 0x01, 0x02 });
        if (idx < 0)
        {
            return "zip_container";
        }

        // The entry name follows the 46-byte central-directory header.
        var nameLenOffset = idx + 28;
        if (nameLenOffset + 2 > tail.Length)
        {
            return "zip_container";
        }

        var nameLen = tail[nameLenOffset] | (tail[nameLenOffset + 1] << 8);
        var nameStart = idx + 46;
        if (nameStart + nameLen > tail.Length || nameLen <= 0)
        {
            return "zip_container";
        }

        var firstName = System.Text.Encoding.ASCII.GetString(tail, nameStart, nameLen);
        return $"zip:{firstName}";
    }

    private static int LastIndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = haystack.Length - needle.Length; i >= 0; i--)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    private static string? SafeString(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static string? SafeViewType(Func<LtViewType> read)
    {
        try
        {
            return read().ToString();
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static IReadOnlyList<double>? SafePair(Func<double> x, Func<double> y)
    {
        try
        {
            return new[] { x(), y() };
        }
        catch (COMException)
        {
            return null;
        }
    }
}

/// <summary>Document-type codes the DXF/DWG converter produces, for <c>IConverter.GetFilter</c>
/// (<c>iconverter_getfilter.html</c>) — the vendor's own constants, taken from the help rather than from
/// a literal at a call site.</summary>
internal static class ExportDocType
{
    /// <summary>Document type produced for a DXF export (<c>FORMAT_DXF</c>).</summary>
    public const int Dxf = 1;

    /// <summary>Document type produced for a DWG export (<c>FORMAT_DWG</c>).</summary>
    public const int Dwg = 2;
}
