using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Files;
using KompasMcp.Domain.Imaging;

namespace KompasMcp.Api5Adapter;

/// <summary>Raster snapshot of a model or a drawing via the documented API5 route (order §4).</summary>
/// <remarks>MEASURED: the two modes are mutually exclusive — a non-empty name writes the file with
/// <c>resultArrayBytes</c> null, an empty name gives <c>resultArrayBytes</c> and no file on disk, so
/// "return an image" and "write a file" are DIFFERENT route calls; with both wanted the render runs
/// ONCE in byte mode. LIMIT: no silent downscale, no "success" without bytes.
/// The projection IS controlled now, by <c>ksViewProjectionCollection</c> + <c>SetCurrent</c> +
/// <c>refresh</c>; the camera beyond the projection is unverified.
/// History: docs/decisions/adapter-core.md#image-export</remarks>
public sealed partial class Api5Session
{
    /// <summary>Snapshot colour depth. 24 bits is what probes P1–P6 measured.</summary>
    private const short RasterColorBitsPerPixel = 24;

    /// <summary>Take a raster of the document. One render per call; the carrier is chosen by the request,
    /// not by convenience: byte mode — empty file name, file mode — non-empty.</summary>
    public ExportImageResultDto ExportImage(ExportImageCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        if (command.ExpectedRevision != document.Revision)
        {
            throw new KompasContractException(
                ErrorCodes.RevisionConflict,
                $"Снимок запрошен для ревизии {command.ExpectedRevision}, у документа {document.Revision}.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["requested_revision"] = command.ExpectedRevision,
                    ["current_revision"] = document.Revision,
                });
        }

        if (!RasterFormats.TryResolve(command.Format, out var format))
        {
            // The list is checked BEFORE COM, here and not only in the schema: MEASURED (probe P5) — the
            // kernel does NOT reject a value outside the list; it accepts it and gives a different format
            // (the value 99 produced a 440886-byte BMP for a PNG request). A silent format substitution is
            // indistinguishable to the caller from honouring the request.
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Формат '{command.Format}' не входит в опубликованный перечень: " +
                string.Join(", ", RasterFormats.WireNames) + ".",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["format"] = command.Format,
                    ["published_formats"] = RasterFormats.WireNames,
                });
        }

        // The drawing takes the SAME documented pair on its own handle: ksDocument2D.RasterFormatParam
        // (ksdocument2d_rasterformatparam) + ksDocument2D.SaveAsToRasterFormat
        // (ksdocument2d_saveastorasterformat). The window projection is a 3D route and is refused by
        // name here, before COM, instead of being silently ignored on a drawing.
        var route = RasterDocumentRouting.Choose(
            document.Kind, document.Drawing is not null, document.Drawing7 is not null);
        ViewProjectionSpec? requestedView = null;
        if (command.View is { Length: > 0 } requestedViewName)
        {
            if (route != RasterDocumentRoute.Model3D)
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    "view задан для чертежа: проекция окна (ksViewProjectionCollection) - маршрут "
                    + "трёхмерного документа, к чертежу не применима. Снимите снимок без view.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view"] = requestedViewName,
                        ["document_kind"] = document.Kind.ToString(),
                    });
            }

            if (!ViewProjections.TryResolve(requestedViewName, out var resolved))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"Проекция '{requestedViewName}' не входит в опубликованный перечень: " +
                    string.Join(", ", ViewProjections.WireNames) + ".",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["view"] = requestedViewName,
                        ["published_views"] = ViewProjections.WireNames,
                    });
            }

            requestedView = resolved;
        }

        if (command.KeepView && requestedView is null)
        {
            // keep_view without view would express "keep the view I did not ask to change" — a promise
            // about nothing. Named refusal instead of silently ignoring the field.
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "keep_view задан без view: сохранять нечего, потому что вид не запрашивался.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["keep_view"] = true });
        }

        // DOC: the flag lives on ksDocument3D (ksdocument3d_hideallauxiliarygeom.html); ksDocument2D
        // has no such member, so a drawing is refused by NAME before COM instead of taking a picture
        // that quietly keeps every auxiliary object.
        if (command.HideAuxiliary && document.Kind == DocumentKind.Drawing)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "hide_auxiliary задан для чертежа: флаг hideAllAuxiliaryGeom объявлен у "
                + "ksDocument3D, у ksDocument2D такого члена нет. Снимите снимок без hide_auxiliary.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["hide_auxiliary"] = true,
                    ["document_kind"] = document.Kind.ToString(),
                });
        }

        if (!command.ReturnImageContent && command.SavePath is null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Запрос не просит ни картинки (return_image_content=false), ни файла (save_path не задан): " +
                "снимок некуда положить, и «успех» без результата был бы ложью.",
                RetryPolicy.Never);
        }

        // AUTO SIZING vs EXPLICIT. INVARIANT: explicit resolution/scale are never touched — the server
        // sizes the snapshot ONLY when neither is given, and a target together with them is a
        // contradictory request refused before COM.
        var explicitSizing = command.Resolution is not null || command.Scale is not null;
        var targetLongSide = command.LongSidePx ?? RasterLimits.DefaultLongSidePixels;
        var sizingToken = explicitSizing ? RasterSizing.Explicit : RasterSizing.AutoTwoPass;
        int? probeLongSide = null;
        double? appliedScale = null;
        string? sizingNote = null;

        if (command.LongSidePx is int namedTarget
            && (namedTarget < RasterLimits.MinLongSidePixels || namedTarget > RasterLimits.MaxLongSidePixels))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"long_side_px={namedTarget} вне пределов, которые сервер принимает: " +
                $"{RasterLimits.MinLongSidePixels}..{RasterLimits.MaxLongSidePixels}.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["long_side_px"] = namedTarget,
                    ["min_long_side_px"] = RasterLimits.MinLongSidePixels,
                    ["max_long_side_px"] = RasterLimits.MaxLongSidePixels,
                });
        }

        if (command.LongSidePx is not null && explicitSizing)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "long_side_px задан вместе с resolution/scale: явные значения сервер не трогает, а "
                + "целевой размер им противоречит. Задайте либо целевой размер, либо явные значения.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["long_side_px"] = command.LongSidePx,
                    ["resolution"] = command.Resolution,
                    ["scale"] = command.Scale,
                });
        }

        var bytesRoute = command.ReturnImageContent;
        var fileName = bytesRoute ? string.Empty : command.SavePath!;
        if (!bytesRoute)
        {
            // File mode: the directory is created ahead of time because MEASURED (probe P4) — the kernel
            // creates it itself and writes the file, so "the path does not exist" is not a refusal, and it
            // cannot be relied on as a guard. Directory checking is the Host's concern.
            var directory = Path.GetDirectoryName(command.SavePath!);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        byte[]? data = null;
        var viewState = ViewSwapState.NotRequested;

        // THE AUXILIARY FLAG IS MEASURED BEFORE IT IS TOUCHED. An unread previous value refuses the call:
        // hiding and then "restoring" a guess would leave the caller's document different from what it was.
        // DOC: ksdocument3d_hideallauxiliarygeom.html is read AND written; the scope of the flag is named
        // by hideInComponentsMode (ksdocument3d_hideincomponentsmode.html).
        // History: docs/decisions/adapter-core.md#aux-visibility
        var auxiliaryPrevious = command.HideAuxiliary ? AuxiliaryVisibilitySwap.Read(document) : null;
        var auxiliaryDecision = AuxiliaryVisibilityPlan.Decide(command.HideAuxiliary, auxiliaryPrevious);
        if (auxiliaryDecision == AuxiliaryHideDecision.RefuseUnreadable)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "hide_auxiliary запрошен, но текущее значение флага hideAllAuxiliaryGeom не прочитано: "
                + "скрыть и вернуть нечем, поэтому документ не тронут и снимок не снят.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["hide_auxiliary"] = true,
                    ["auxiliary_state_read"] = false,
                });
        }

        var auxiliaryScope = command.HideAuxiliary ? AuxiliaryVisibilitySwap.ReadScope(document) : null;
        var auxiliaryState = AuxVisibilityState.NotRequested;
        var documentChangedBefore = command.HideAuxiliary ? KompasDocumentChanged(document) : null;
        bool? documentChangedAfter = null;

        // A limit or a header check can refuse AFTER the flag was hidden, so the whole post-hide region
        // runs inside ONE catch: every refusal that leaves a touched flag behind names what the restore
        // did. These three are declared here because the answer is built after the finally block puts the
        // flag back, and a refusal in the region must not skip the declarations.
        RasterImageFacts facts;
        string? base64 = null;
        bool? savePathFromMemory = null;
        try
        {
            try
            {
                if (auxiliaryDecision == AuxiliaryHideDecision.Apply)
                {
                    // The state exists BEFORE the setter runs: a setter that throws may already have moved
                    // the flag, and a state lost with that exception would leave the `finally` with nothing
                    // to put back. History: docs/decisions/adapter-core.md#aux-visibility
                    auxiliaryState = AuxiliaryVisibilitySwap.Prepare(auxiliaryPrevious, auxiliaryScope);
                    try
                    {
                        AuxiliaryVisibilitySwap.Hide(document, auxiliaryState);
                    }
                    catch (COMException ex)
                    {
                        // The finally still runs, and it now has a state to restore: the setter may have
                        // moved the flag before throwing.
                        throw new KompasContractException(
                            ErrorCodes.CapabilityUnavailable,
                            "Документ не дал установить флаг hideAllAuxiliaryGeom: " + ex.Message
                            + ". Снимок не снят, прежнее значение флага возвращается.",
                            RetryPolicy.SameOperationId,
                            hresult: ex.HResult);
                    }

                    if (!auxiliaryState.Applied)
                    {
                        // The picture would otherwise be labelled "auxiliary geometry hidden" while it still
                        // shows it: the read-back, not the setter, decides.
                        throw new KompasContractException(
                            ErrorCodes.VerificationFailed,
                            "Флаг hideAllAuxiliaryGeom не подтверждён обратным чтением: прочитано "
                            + $"{auxiliaryState.HiddenDuring?.ToString() ?? "null"}, ожидалось true. Снимок "
                            + "не снят: подписывать кадр скрытой вспомогательной геометрией нельзя.",
                            RetryPolicy.SameOperationId,
                            details: new Dictionary<string, object?>
                            {
                                ["hide_auxiliary"] = true,
                                ["auxiliary_hidden_before"] = auxiliaryState.HiddenBefore,
                                ["auxiliary_hidden_during"] = auxiliaryState.HiddenDuring,
                            });
                    }
                }
                // The view is applied BEFORE the render and restored AFTER it, ONCE for BOTH passes: two
                // switches would move the caller's window twice and make `keep_view` mean two things.
                // The swap is a separate object so that the restore happens in a `finally` even when the
                // render refuses: a caller must not lose the window's view because a snapshot failed.
                if (requestedView is not null)
                {
                    viewState = ViewSwap.Apply(document, requestedView, command.KeepView);
                }

                // PASS 1 — the probe. Always the MEMORY route with the core default resolution/scale: no
                // file is created and nothing of the caller's is touched. The measured law
                // `long_side = base * (resolution / 120) * scale` is why one probe is enough.
                if (!explicitSizing)
                {
                    var probe = RenderRaster(document, format, string.Empty, bytesMode: true,
                        resolution: null, scale: null, out var probeReturned);
                    if (!probeReturned || probe is null || probe.Length == 0)
                    {
                        throw new KompasContractException(
                            ErrorCodes.RasterEmpty,
                            "Пробный снимок не дал байтов: подобрать масштаб не из чего. Передайте "
                            + "resolution или scale явно.",
                            RetryPolicy.SameOperationId,
                            details: new Dictionary<string, object?> { ["format"] = format.Wire });
                    }

                    probeLongSide = LongestSide(RasterImageReader.Inspect(probe, format));
                    var outcome = RasterSizing.FromProbe(targetLongSide, probeLongSide);
                    if (outcome.Scale is not double computedScale)
                    {
                        // The reason is NAMED, not softened: an unread probe long side is the honest answer
                        // for a format whose header the reader does not parse.
                        throw new KompasContractException(
                            ErrorCodes.CapabilityUnavailable,
                            outcome.RefusalReason!,
                            RetryPolicy.SameOperationId,
                            details: new Dictionary<string, object?> { ["format"] = format.Wire });
                    }

                    appliedScale = computedScale;
                    sizingNote = outcome.Note;
                }

                // PASS 2 — the final render. The file (if asked) is written ONLY here.
                data = RenderRaster(document, format, fileName, bytesRoute, command.Resolution,
                    appliedScale ?? command.Scale, out var returned);
                if (!returned)
                {
                    throw new KompasContractException(
                        ErrorCodes.RasterRefused,
                        "SaveAsToRasterFormat вернул false: ядро отказало в снимке.",
                        RetryPolicy.SameOperationId,
                        partialEffects: File.Exists(fileName),
                        details: new Dictionary<string, object?>
                        {
                            ["format"] = format.Wire,
                            ["route"] = bytesRoute ? "memory" : "file",
                        });
                }
            }
            finally
            {
                // The restore belongs to the `finally`: a refusal inside the render must not leave the
                // document showing a view the caller asked for only to take one picture of it.
                //
                // keep_view is the caller SAYING "leave it": with a CONFIRMED switch the restore is not
                // called at all. `view_restored` stays null and no "not restored" note reaches
                // `unverified_aspects` — there is nothing to verify, and the note would be a false alarm.
                // SwitchAttempted is different: the window may have moved without the label agreeing, so that
                // path restores even under keep_view and NAMES the outcome (the same rule ViewSwap.Apply uses).
                var confirmedConsent = viewState.Applied && viewState.KeepView;
                if (!confirmedConsent && (viewState.Applied || viewState.SwitchAttempted))
                {
                    ViewSwap.Restore(document, viewState, out var restored, out var restoreNote);
                    viewState.Restored = restored;
                    viewState.RestoreNote = restoreNote;
                }

                // THE AUXILIARY FLAG IS PUT BACK HERE TOO, and for the same reason: a refused render must not
                // cost the caller the planes and axes their document was showing. The gate is Attempted, not
                // Applied — a read-back that did not confirm the write leaves the flag in an unknown state, and
                // that is exactly when putting it back matters.
                if (auxiliaryState.Attempted)
                {
                    AuxiliaryVisibilitySwap.Restore(document, auxiliaryState, out var auxiliaryRestored,
                        out var restoreAuxNote);
                    auxiliaryState.Restored = auxiliaryRestored;
                    auxiliaryState.RestoreNote = restoreAuxNote;
                }

                // Read AFTER the restore: the question is what the document looks like when the call ends.
                documentChangedAfter = command.HideAuxiliary ? KompasDocumentChanged(document) : null;
            }

            if (data is null || data.Length == 0)
            {
                throw new KompasContractException(
                    ErrorCodes.RasterEmpty,
                    bytesRoute
                        ? "Байтовый режим заявлен успешным, но resultArrayBytes пуст: картинки нет."
                        : "Файловый режим заявлен успешным, но файла нет или он пуст: картинки нет.",
                    RetryPolicy.SameOperationId,
                    partialEffects: command.SavePath is not null && File.Exists(command.SavePath),
                    details: new Dictionary<string, object?>
                    {
                        ["format"] = format.Wire,
                        ["route"] = bytesRoute ? "memory" : "file",
                        ["file_name_passed"] = bytesRoute ? "<пустое имя: байтовый режим>" : fileName,
                    });
            }

            facts = RasterImageReader.Inspect(data, format);
            if (!facts.MagicMatches)
            {
                throw new KompasContractException(
                    ErrorCodes.RasterFormatMismatch,
                    $"Содержимое не соответствует формату {format.Wire}: магия {facts.MagicHex}, " +
                    $"ожидалась {Convert.ToHexString(format.Magic).ToLowerInvariant()}.",
                    RetryPolicy.SameOperationId,
                    details: new Dictionary<string, object?>
                    {
                        ["format"] = format.Wire,
                        ["observed_magic_hex"] = facts.MagicHex,
                        ["expected_magic_hex"] = Convert.ToHexString(format.Magic).ToLowerInvariant(),
                    });
            }

            // The file comes from the SAME bytes: one render, not two. A second kernel call could give a
            // different frame, and then "the response and the file are the same" would stop being a
            // verifiable claim.
            if (bytesRoute && command.SavePath is { Length: > 0 } savePath)
            {
                var directory = Path.GetDirectoryName(savePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(savePath, data);
                savePathFromMemory = true;
            }

            if (command.ReturnImageContent)
            {
                // HEAVY FORMATS: for an UNCOMPRESSED raster (bmp, tif) the response limit decides the size, not
                // the caller's target. A refusal at the default is not allowed (§3d п.4), so the target is
                // REDUCED and the reduction is NAMED. The byte count grows with the pixel AREA, hence the
                // square root of the ratio.
                var attempt = 0;
                while (!explicitSizing && attempt < 3 && data is { Length: > 0 }
                       && Base64Length(data) > RasterLimits.MaxBase64Characters
                       && probeLongSide is int probedForLimit && probedForLimit > 0)
                {
                    var wanted = (int)Math.Floor(targetLongSide
                        * Math.Sqrt(RasterLimits.MaxBase64Characters / (double)Base64Length(data)) * 0.95);
                    wanted = Math.Max(wanted, RasterLimits.MinLongSidePixels);
                    var reducedScale = (double)wanted / probedForLimit;
                    var reduced = RenderRaster(document, format, fileName, bytesRoute, command.Resolution,
                        reducedScale, out var again);
                    if (!again || reduced is null || reduced.Length == 0)
                    {
                        break;
                    }

                    data = reduced;
                    facts = RasterImageReader.Inspect(data, format);
                    appliedScale = reducedScale;
                    targetLongSide = wanted;
                    sizingNote = (sizingNote is null ? string.Empty : sizingNote + "; ")
                        + $"target_reduced_for_base64_limit — целевой размер уменьшен до {wanted} px, чтобы "
                        + "base64 уложился в предел ответа (тяжёлый формат)";
                    attempt++;
                }

                EnforceLimits(facts, data, format);
                base64 = Convert.ToBase64String(data);
            }
        }
        catch (KompasContractException refusal) when (command.HideAuxiliary)
        {
            throw WithAuxiliaryOutcome(refusal, auxiliaryState, documentChangedBefore, documentChangedAfter);
        }

        // The bytes are final from here on: the moment named as captured_at belongs to THIS content, so
        // it is taken after the last render, not from the file's modification time.
        var capturedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

        var unverified = new List<string>
        {
            "image_content_not_analysed — сервер не разбирает изображение и не сверяет его с моделью",
        };

        if (viewState.Applied)
        {
            unverified.Add(
                "view_identity_not_proved — применённая проекция подтверждена ТИПОМ, прочитанным обратно "
                + "из коллекции; совпадение картинки с ожидаемой проекцией не измерялось");
        }
        else
        {
            unverified.Add(
                "view_state_not_captured — снят текущий вид окна сервера; проекция не запрашивалась, "
                + "и снимок не является подтверждением ориентации геометрии");
        }

        if (facts.PixelWidth is null)
        {
            unverified.Add("pixel_size_not_read — габарит из заголовка не прочитан (формат не разбирается)");
        }

        if (viewState.RestoreNote is { Length: > 0 } note)
        {
            unverified.Add(note);
        }

        if (command.HideAuxiliary)
        {
            // INVARIANT: the answer names what it restored. The DOCUMENT flag is read and put back; the
            // per-object state of individual planes and axes is not readable here, so "the document looks
            // exactly as before" is NOT claimed for a document whose objects were hidden one by one.
            // History: docs/decisions/adapter-core.md#aux-visibility
            unverified.Add(
                "auxiliary_object_state_not_captured — восстановлен ОБЩИЙ флаг hideAllAuxiliaryGeom; "
                + "пообъектное состояние отдельных плоскостей и осей не читается, поэтому документ, где "
                + "часть объектов была скрыта по отдельности, может выглядеть не так, как до снимка");

            if (auxiliaryState.RestoreNote is { Length: > 0 } auxiliaryRestoreNote)
            {
                unverified.Add(auxiliaryRestoreNote);
            }

            if (documentChangedBefore is false && documentChangedAfter is true)
            {
                unverified.Add(
                    "hide_auxiliary_marks_document_changed — ядро пометило документ изменённым "
                    + "(IKompasDocument.Changed: false → true), хотя флаг возвращён прежним: сохранение "
                    + "запишет это состояние");
            }
            else if (documentChangedBefore is null || documentChangedAfter is null)
            {
                unverified.Add(
                    "document_changed_not_read — признак «документ изменён» (IKompasDocument.Changed) не "
                    + "прочитан, поэтому «скрытие не помечает документ изменённым» не утверждается");
            }
        }

        // HIT CHECK. The second pass is measured like the first: a miss beyond 10 % is NAMED in the
        // response, not passed off as a hit — the law the scale was computed from is measured, and a
        // measured law is not a guarantee.
        if (!explicitSizing && probeLongSide is int probedSide && LongestSide(facts) is int actualSide)
        {
            var deviation = Math.Abs(actualSide - targetLongSide) / (double)targetLongSide;
            if (deviation > 0.10)
            {
                sizingNote = (sizingNote is null ? string.Empty : sizingNote + "; ")
                    + $"target_missed — длинная сторона {actualSide} px отличается от цели "
                    + $"{targetLongSide} px на {deviation * 100:0.#} % (> 10 %); пробная сторона была "
                    + $"{probedSide} px";
            }
        }

        // The flag's story in one sentence: what was asked, what happened, and whether it is back. The
        // restore outcome is stated by the read-back, not by "the setter was called".
        var auxiliaryNote = AuxiliaryNoteOf(auxiliaryState);

        return new ExportImageResultDto
        {
            Format = format.Wire,
            MimeType = format.MimeType,
            PixelWidth = facts.PixelWidth,
            PixelHeight = facts.PixelHeight,
            Sizing = sizingToken,
            ProbeLongSidePx = probeLongSide,
            AppliedScale = appliedScale,
            TargetLongSidePx = explicitSizing ? null : targetLongSide,
            SizingNote = sizingNote,
            BytesCount = data.LongLength,
            SavePath = command.SavePath,
            RasterRoute = bytesRoute ? "memory" : "file",
            SavePathFromMemory = savePathFromMemory,
            ViewNote = viewState.Note,
            RequestedView = requestedView?.Wire,
            AppliedView = viewState.AppliedView,
            PreviousView = viewState.PreviousView,
            ViewRestored = viewState.Restored,
            // The reads the view answer rests on, published on SUCCESS too: the count and the cause are
            // what let a caller (and the acceptance row) tell "no current projection" from "the read
            // refused" without a second run. History: docs/decisions/adapter-core.md#view-swap
            ViewReadAttempts = requestedView is null ? null : viewState.ReadAttempts,
            ViewReadFailures = requestedView is null ? null : viewState.ReadFailures,
            ViewCause = requestedView is null ? null : viewState.Cause,
            ViewProjectionScheme = viewState.Scheme,
            AuxiliaryHiddenBefore = auxiliaryState.HiddenBefore,
            AuxiliaryHiddenDuring = auxiliaryState.HiddenDuring,
            AuxiliaryScope = auxiliaryState.Scope,
            AuxiliaryRestored = auxiliaryState.Restored,
            AuxiliaryNote = auxiliaryNote,
            DocumentChangedBefore = documentChangedBefore,
            DocumentChangedAfter = documentChangedAfter,
            ImageBase64 = base64,
            Sha256 = FileHash.Sha256(data),
            CapturedAt = capturedAt,
            ReachedLevel = facts.PixelWidth is null ? VerificationLevel.FileCreated : VerificationLevel.SyntaxChecked,
            UnverifiedAspects = unverified,
        };
    }

    /// <summary>The auxiliary flag's story in one sentence: what was asked, what happened, and whether the
    /// value is back — the SAME sentence the success answer publishes.</summary>
    private static string AuxiliaryNoteOf(AuxVisibilityState state)
    {
        var note = state.Note;
        if (state.Attempted)
        {
            note += state.Restored switch
            {
                true => "; флаг hideAllAuxiliaryGeom возвращён прежним, обратное чтение это подтвердило",
                false => "; флаг вернуть не удалось — что осталось изменённым, названо полями ответа",
                null => "; возврат флага не выполнялся",
            };
        }

        return note;
    }

    /// <summary>The refusal with the restore outcome of the flag it hid.</summary>
    /// <remarks>INVARIANT: runs from the catch AROUND the `finally`, so every value is the state the call
    /// leaves, not the state at the throw: a refusal must not say "no consequences" while the auxiliary
    /// geometry it hid is still hidden. A restore that failed or was never proven becomes
    /// `partial_effects=true` and is NAMED; a refusal taken before the flag was touched returns unchanged.
    /// History: docs/decisions/adapter-core.md#aux-visibility</remarks>
    private static KompasContractException WithAuxiliaryOutcome(
        KompasContractException refusal, AuxVisibilityState state, bool? changedBefore, bool? changedAfter)
    {
        var outcome = AuxiliaryOutcome.Details(state.Attempted, AuxiliaryNoteOf(state), state.HiddenBefore,
            state.HiddenDuring, state.Scope, state.Restored, state.RestoreNote, changedBefore, changedAfter);
        if (outcome.Count == 0)
        {
            return refusal;
        }

        var details = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (refusal.Details is not null)
        {
            foreach (var (key, value) in refusal.Details)
            {
                details[key] = value;
            }
        }

        foreach (var (key, value) in outcome)
        {
            details[key] = value;
        }

        var partialEffects = refusal.PartialEffects
            || AuxiliaryOutcome.IsPartialEffect(state.Attempted, state.Restored);
        var message = state.Restored == false
            ? refusal.Message + " " + AuxiliaryOutcome.FailureSentence(state.RestoreNote)
            : refusal.Message;

        return new KompasContractException(refusal.Code, message, refusal.RetryPolicy, partialEffects,
            refusal.Hresult, details);
    }

    /// <summary>One render with the documented route <c>RasterFormatParam → Init →
    /// SaveAsToRasterFormat</c>, once per call.</summary>
    /// <remarks>DOC: the pair exists on BOTH documents — <c>ksDocument3D</c> for a model,
    /// <c>ksDocument2D</c> for a drawing (<c>ksdocument2d_rasterformatparam</c>,
    /// <c>ksdocument2d_saveastorasterformat</c>); only the handle differs. INVARIANT: the branch is
    /// chosen by the DOCUMENT KIND, so a drawing never reaches the 3D route; the parameter object is
    /// released here, so a refusal cannot leak it.
    /// History: docs/decisions/adapter-core.md#image-export</remarks>
    private byte[]? RenderRaster(
        DocumentEntry document, RasterFormatSpec format, string fileName, bool bytesMode,
        int? resolution, double? scale, out bool returned)
    {
        if (document.Kind == DocumentKind.Drawing)
        {
            var drawing = RequireDrawing5(document);
            return RenderRasterOn(
                () => drawing.RasterFormatParam(),
                parameter => drawing.SaveAsToRasterFormat(fileName, parameter),
                format, fileName, bytesMode, resolution, scale, out returned);
        }

        var model = document.Document3D;
        return RenderRasterOn(
            () => model.RasterFormatParam(),
            parameter => model.SaveAsToRasterFormat(fileName, parameter),
            format, fileName, bytesMode, resolution, scale, out returned);
    }

    /// <summary>The shared body: parameter object in, kernel's answer out.</summary>
    private static byte[]? RenderRasterOn(
        Func<object> openParameter, Func<ksRasterFormatParam, bool> save,
        RasterFormatSpec format, string fileName, bool bytesMode,
        int? resolution, double? scale, out bool returned)
    {
        ksRasterFormatParam? parameter = null;
        try
        {
            parameter = (ksRasterFormatParam)openParameter();
            if (parameter is null)
            {
                throw new KompasContractException(
                    ErrorCodes.RasterRefused,
                    "RasterFormatParam() вернул null: документ не отдал объект параметров растра.",
                    RetryPolicy.SameOperationId);
            }

            parameter.Init();
            parameter.format = format.Code;
            parameter.colorBPP = RasterColorBitsPerPixel;
            if (resolution is int resolutionValue)
            {
                parameter.extResolution = resolutionValue;
            }

            if (scale is double scaleValue)
            {
                parameter.extScale = scaleValue;
            }

            if (bytesMode)
            {
                parameter.returnResultAsArrayBytes = true;
            }

            try
            {
                returned = save(parameter);
            }
            catch (COMException ex)
            {
                throw new KompasContractException(
                    ErrorCodes.RasterRefused,
                    $"SaveAsToRasterFormat бросил исключение: {ex.Message}",
                    RetryPolicy.SameOperationId,
                    partialEffects: File.Exists(fileName),
                    hresult: ex.HResult,
                    details: new Dictionary<string, object?>
                    {
                        ["format"] = format.Wire,
                        ["route"] = bytesMode ? "memory" : "file",
                    });
            }

            if (!returned)
            {
                return null;
            }

            return bytesMode ? ReadArrayBytes(parameter) : ReadFileBytes(fileName);
        }
        finally
        {
            if (parameter is not null)
            {
                ComApartment.Release(parameter);
            }
        }
    }

    /// <summary>Length of the base64 the bytes will become — computed, not encoded, so a heavy raster is
    /// not turned into a string twice.</summary>
    private static int Base64Length(byte[] data) => ((data.Length + 2) / 3) * 4;

    /// <summary>The longest side of the raster read from its HEADER, or null when the header carries no
    /// dimensions (MEASURED: JPG and TIF dimensions are not parsed) — a null is NAMED by the caller, and
    /// never treated as zero.</summary>
    private static int? LongestSide(RasterImageFacts facts) =>
        facts.PixelWidth is int w && facts.PixelHeight is int h ? Math.Max(w, h) : null;

    /// <summary>Response context limits. Exceeding them is a NAMED refusal with a hint, not silent
    /// downscaling: shrinking the image server-side would substitute the result, not deliver it.</summary>
    private static void EnforceLimits(RasterImageFacts facts, byte[] data, RasterFormatSpec format)
    {
        if (facts.PixelWidth is int width && facts.PixelHeight is int height)
        {
            var longSide = Math.Max(width, height);
            if (longSide > RasterLimits.MaxLongSidePixels)
            {
                throw new KompasContractException(
                    ErrorCodes.RasterLimitExceeded,
                    $"Снимок {width}×{height} превышает предел большей стороны " +
                    $"{RasterLimits.MaxLongSidePixels} пикселей. Уменьшите resolution.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["pixel_width"] = width,
                        ["pixel_height"] = height,
                        ["max_long_side_pixels"] = RasterLimits.MaxLongSidePixels,
                        ["suggested_max_resolution"] =
                            (int)Math.Floor(RasterLimits.MaxLongSidePixels * (double)Math.Min(width, height) / longSide),
                    });
            }
        }

        // 4/3 — the ratio of base64 length to source byte length (every 3 bytes give 4 characters).
        var base64Length = 4 * ((data.Length + 2L) / 3);
        if (base64Length > RasterLimits.MaxBase64Characters)
        {
            throw new KompasContractException(
                ErrorCodes.RasterLimitExceeded,
                $"Картинка в base64 заняла бы {base64Length} символов и превышает предел " +
                $"{RasterLimits.MaxBase64Characters}. Уменьшите resolution или запросите save_path без картинки.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["bytes_count"] = data.Length,
                    ["base64_characters"] = base64Length,
                    ["max_base64_characters"] = RasterLimits.MaxBase64Characters,
                    ["format"] = format.Wire,
                });
        }
    }

    /// <summary>Read <c>resultArrayBytes</c>. The member's interop type is <c>Object</c> (VARIANT), so there
    /// are several branches: a byte SAFEARRAY marshals both as <c>byte[]</c> and as <c>Array</c>. "Did not
    /// cast" differs from "empty" — the former is an instrument failure, the latter a fact about the
    /// kernel.</summary>
    private static byte[]? ReadArrayBytes(ksRasterFormatParam parameter)
    {
        object? raw;
        try
        {
            raw = parameter.resultArrayBytes;
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.RasterEmpty,
                $"Чтение resultArrayBytes бросило исключение: {ex.Message}",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult);
        }

        switch (raw)
        {
            case null:
                return null;
            case byte[] typed:
                return typed;
            case Array array when array.Rank == 1:
            {
                var buffer = new byte[array.Length];
                for (var i = 0; i < array.Length; i++)
                {
                    if (array.GetValue(i) is not { } item)
                    {
                        return null;
                    }

                    buffer[i] = Convert.ToByte(item, CultureInfo.InvariantCulture);
                }

                return buffer;
            }
            default:
                throw new KompasContractException(
                    ErrorCodes.RasterEmpty,
                    $"resultArrayBytes вернул {raw.GetType().FullName}, который не приводится к байтам.",
                    RetryPolicy.SameOperationId);
        }
    }

    private static byte[] ReadFileBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new KompasContractException(
                ErrorCodes.RasterEmpty,
                $"Файл снимка не прочитан: {ex.Message}",
                RetryPolicy.SameOperationId,
                partialEffects: File.Exists(path));
        }
    }
}
