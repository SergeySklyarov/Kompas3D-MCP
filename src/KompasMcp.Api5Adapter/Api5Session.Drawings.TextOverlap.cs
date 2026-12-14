using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Domain.Drawings;
using KompasMcp.Domain.Verification;

namespace KompasMcp.Api5Adapter;

/// <summary>Text overlap on a drawing sheet: which inscriptions collide, and the warning a new dimension
/// carries. DOC: <c>idimensiontext_width.html</c> and <c>_height.html</c> — the caption's size;
/// <c>ksdocument2d_ksgetshelfpoint.html</c> — the shelf's ends in SHEET coordinates;
/// <c>kompasobject_getiterator.html</c> + <c>ksiterator_kscreateiterator.html</c> and
/// <c>ksiterator_ksmoveiterator.html</c> — walking a view's objects; <c>objtypes.html</c> — the type numbers
/// and the API7 interface each maps to; <c>ksdocument2d_ksgetobjgabaritrect.html</c> — a text object's
/// rectangle; <c>itext_str.html</c> — the text itself.
/// History: docs/decisions/drawings.md#text-overlap</summary>
public sealed partial class Api5Session
{
    /// <summary>Object type of a drawing text (<c>objtypes.html</c>: <c>ksDrDrawText</c>).</summary>
    private const int DrawingTextType = 4;

    /// <summary>Value of <c>ksDrawingObjectParamTypeEnum.ksSheetAllParam</c>: all parameters in sheet
    /// coordinates (<c>ksdrawingobjectparamtypeenum.html</c>: −2).</summary>
    private const int SheetAllParam = -2;

    /// <summary>The stamp's standard width, mm: GOST 2.104 form 1, the corner the «основная надпись»
    /// occupies.</summary>
    /// <remarks>ASSUMPTION: the help publishes no route for the stamp's rectangle on v24 (<c>IStamp</c> has no
    /// gabarit member; <c>TablesGabarits</c> is v25 and its number layout is unpublished), so the block is
    /// the standard corner of the inner frame and the answer says so. LIMIT: a client that replaced the stamp
    /// with a non-standard form gets a box of this size.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    private const double TitleBlockWidthMm = 185d;

    /// <summary>See <see cref="TitleBlockWidthMm"/>.</summary>
    private const double TitleBlockHeightMm = 55d;

    /// <summary>The label of a dimension whose caption text could not be read.</summary>
    private const string CaptionNotRead = "(подпись не прочитана)";

    /// <summary>Every inscription of the sheet whose box overlaps another; an empty list means the sheet is
    /// clear.</summary>
    /// <remarks>INVARIANT: a box is placed only from members the read actually returned; a caption without a
    /// published size is NAMED in the notes instead of being given a made-up box, so an empty list never
    /// stands for "could not look". History: docs/decisions/drawings.md#text-overlap</remarks>
    public CheckTextOverlapResult CheckTextOverlap(CheckTextOverlapCommand command)
    {
        var document = RequireDrawingKind(command.DocumentId);
        var (texts, notes) = ReadSheetTexts(document);
        var overlaps = TextOverlapRule.Find(texts);
        var geometry = ReadSheetGeometry(document);
        notes.AddRange(geometry.Notes);

        var dimensionViews = texts
            .Where(text => (text.Kind is DimensionTextKind.Linear or "radial" or "diametral")
                && text.ViewNumber is not null)
            .Select(text => text.ViewNumber!.Value)
            .Distinct()
            .ToList();
        var geometryGaps = dimensionViews
            .Where(view => !geometry.Views.TryGetValue(view, out var read) || !read.Complete)
            .Select(view => $"dimension_geometry_not_read[view {view}] — геометрия вида не прочитана; "
                + "наложение размеров на неё не проверено")
            .ToList();
        var geometryOverlaps = new List<GeometryOverlapDto>();
        foreach (var text in texts)
        {
            if (text.Kind is not (DimensionTextKind.Linear or "radial" or "diametral")
                || text.ViewNumber is not { } viewNumber
                || !geometry.Views.TryGetValue(viewNumber, out var viewGeometry))
            {
                continue;
            }

            geometryOverlaps.AddRange(GeometryOverlapsOf(text, viewGeometry, notes));
        }

        geometryOverlaps = geometryOverlaps.OrderByDescending(hit => hit.DepthMm).ToList();
        notes.Add(
            "caption_box_estimated — прямоугольник размерной надписи ВЫЧИСЛЕН по документированным "
            + "Width/Height и положению размерной линии (смещения измерены), а не прочитан: справка v24 не "
            + "публикует прямоугольник размерной надписи");
        notes.Add(
            "dimension_lines_not_compared — выносные и размерные линии с геометрией и между собой НЕ "
            + "сравниваются; отдельно проверяется только «размерная линия внутри контура» "
            + "(geometry_overlaps), чтобы вложенные размеры наложением не считались");
        notes.Add(
            "geometry_overlap_basis — надпись размера проверяется по документированной геометрии вида: "
            + "отрезок, окружность и дуга — своей формой, прочие объекты — габаритом; дуга проверяется "
            + "как полная окружность (LIMIT); контур — объединение габаритов геометрии без размеров и "
            + "надписей");

        // INVARIANT: the check is about the READ, not about a find: zero overlaps on a sheet that was read is
        // a correct answer, not a failed check (the false negative the client acceptance reported).
        // History: docs/decisions/drawings.md#text-overlap
        var checks = new List<NamedCheck>
        {
            new("inscriptions_read", texts.Count > 0,
                string.Format(CultureInfo.InvariantCulture, "надписей {0}, наложений {1}", texts.Count,
                    overlaps.Count), "> 0 надписей"),
            new("dimension_geometry_read", geometryGaps.Count == 0,
                geometryGaps.Count == 0
                    ? string.Format(CultureInfo.InvariantCulture, "видов с размерами {0}, геометрия прочитана",
                        dimensionViews.Count)
                    : string.Join("; ", geometryGaps),
                "геометрия видов с размерами прочитана"),
        };
        var unverified = new List<string>();
        if (texts.Count == 0)
        {
            unverified.Add("inscriptions_not_placed");
        }

        unverified.AddRange(geometryGaps);
        return new CheckTextOverlapResult(overlaps.Select(ToOverlapDto).ToList(), texts.Count, notes)
        {
            Verification = new VerificationDto(
                texts.Count > 0 && geometryGaps.Count == 0
                    ? VerificationLevel.StructureChecked
                    : VerificationLevel.CallReturned,
                checks,
                unverified),
            GeometryOverlaps = geometryOverlaps.Count > 0 ? geometryOverlaps : null,
        };
    }

    /// <summary>The warning a just-placed dimension carries when its caption lands on another inscription.</summary>
    /// <remarks>INVARIANT: the warning is not a refusal — the dimension IS placed, and where to move it is the
    /// client's decision. The new caption's box is the one the sheet GAINED, found by comparing the placed
    /// boxes taken BEFORE the call with those read after it, so the same caption elsewhere is not mistaken
    /// for it. History: docs/decisions/drawings.md#text-overlap</remarks>
    private (IReadOnlyList<TextOverlapDto> Overlaps, IReadOnlyList<string>? Warnings,
        IReadOnlyList<GeometryOverlapDto> GeometryOverlaps, IReadOnlyList<string> Notes)
        OverlapsOfNewCaptions(DocumentEntry document, IReadOnlyList<SheetText> before, string dimensionType)
    {
        try
        {
            var (after, _) = ReadSheetTexts(document);
            var known = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var text in before)
            {
                known[BoxKey(text)] = known.TryGetValue(BoxKey(text), out var count) ? count + 1 : 1;
            }

            var fresh = new List<SheetText>();
            foreach (var text in after)
            {
                var key = BoxKey(text);
                if (known.TryGetValue(key, out var count) && count > 0)
                {
                    known[key] = count - 1;
                    continue;
                }

                fresh.Add(text);
            }

            if (fresh.Count == 0)
            {
                return (Array.Empty<TextOverlapDto>(), null, Array.Empty<GeometryOverlapDto>(),
                    Array.Empty<string>());
            }

            var collisions = TextOverlapRule.Find(after)
                .Where(overlap => fresh.Contains(overlap.First) || fresh.Contains(overlap.Second))
                .ToList();
            var warnings = collisions.Select(overlap =>
            {
                var mine = fresh.Contains(overlap.First) ? overlap.First : overlap.Second;
                var other = ReferenceEquals(mine, overlap.First) ? overlap.Second : overlap.First;
                return "caption_overlaps — надпись нового размера «" + mine.Label + "» пересекается с «"
                       + other.Label + "» (" + KindName(other.Kind) + ") на "
                       + overlap.DepthMm.ToString("F2", CultureInfo.InvariantCulture)
                       + " мм: размер ПОСТАВЛЕН, решает клиент. "
                       + DimensionCaptionAdvice.For(dimensionType);
            }).ToList();

            var geometry = ReadSheetGeometry(document);
            var geometryOverlaps = new List<GeometryOverlapDto>();
            var geometryNotes = new List<string>();
            foreach (var mine in fresh)
            {
                if (mine.Kind is not (DimensionTextKind.Linear or "radial" or "diametral")
                    || mine.ViewNumber is not { } viewNumber)
                {
                    continue;
                }

                if (!geometry.Views.TryGetValue(viewNumber, out var viewGeometry))
                {
                    geometryNotes.Add($"dimension_geometry_not_read[view {viewNumber}] — геометрия вида не "
                        + "прочитана; наложение нового размера на неё не проверено");
                    continue;
                }

                var overlaps = GeometryOverlapsOf(mine, viewGeometry, geometryNotes);
                geometryOverlaps.AddRange(overlaps);
                foreach (var hit in overlaps)
                {
                    var sentence = hit.Kind == "dimension_line_inside_contour"
                        ? "dimension_line_inside_contour — размерная линия нового размера «"
                          + hit.Caption + "» лежит внутри контура вида: размер ПОСТАВЛЕН, решает клиент. "
                        : "caption_on_geometry — надпись нового размера «" + hit.Caption
                          + "» перекрывает геометрию вида (" + hit.GeometryKind + "): размер ПОСТАВЛЕН, "
                          + "решает клиент. ";
                    warnings.Add(sentence + (hit.Advice ?? string.Empty));
                }
            }

            return (collisions.Select(ToOverlapDto).ToList(),
                warnings.Count > 0 ? warnings : null,
                geometryOverlaps,
                geometryNotes);
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            // The dimension is placed; a sheet that cannot be re-read costs the warning, not the answer.
            return (Array.Empty<TextOverlapDto>(),
                new[] { "caption_overlap_not_checked — лист не перечитан после постановки: " + ex.GetType().Name },
                Array.Empty<GeometryOverlapDto>(), Array.Empty<string>());
        }
    }

    /// <summary>The caption boxes of the sheet BEFORE a dimension is placed, or <c>null</c> when the sheet
    /// cannot be read: a missing "before" would make every box look new and invent warnings.</summary>
    private IReadOnlyList<SheetText>? CaptionsBeforePlacement(DocumentEntry document)
    {
        try
        {
            return ReadSheetTexts(document).Texts;
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            return null;
        }
    }

    /// <summary>Every inscription the sheet carries, with what could not be read named.</summary>
    private (IReadOnlyList<SheetText> Texts, List<string> Notes) ReadSheetTexts(DocumentEntry document)
    {
        var texts = new List<SheetText>();
        var notes = new List<string>();

        var views = Api7Views.Of(RequireDrawing7(document));
        if (views is null)
        {
            notes.Add("inscriptions_not_read — чертёж не отдал коллекцию видов");
            return (texts, notes);
        }

        var editor = RequireDrawing5(document);
        var application = RequireApplication(document.ApplicationId).Application;
        for (var index = 0; index < views.Count; index++)
        {
            IView? view = null;
            try
            {
                view = views.get_View(index);
                var number = view is null ? null : SafeInt(() => view.Number);
                if (view is null || number is not > 0)
                {
                    continue;
                }

                ReadViewInscriptions(view, number.Value, editor, application, texts, notes);
            }
            catch (COMException ex)
            {
                notes.Add($"view_inscriptions_not_read[{index}] — {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(view);
            }
        }

        AddTechnicalDemandBox(document, texts, notes);
        AddTitleBlockBox(document, texts, notes);
        return (texts, notes);
    }

    /// <summary>The dimension captions and the drawing texts of one view.</summary>
    /// <remarks>INVARIANT: a dimension's address is <c>IKompasAPIObject.Reference</c> — the same value the
    /// object iterator returns (MEASURED) — so the shelf is read through the documented
    /// <c>ksGetShelfPoint</c> without walking the view twice.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    private void ReadViewInscriptions(
        IView view, int number, ksDocument2D editor, KompasObject application,
        List<SheetText> texts, List<string> notes)
    {
        var viewX = SafeDouble(() => view.X) ?? 0d;
        var viewY = SafeDouble(() => view.Y) ?? 0d;
        var scale = ReadViewScale(view);

        if (view is not ISymbols2DContainer container)
        {
            notes.Add($"dimension_container_unavailable[view {number}] — вид не отвечает QI(ISymbols2DContainer)");
            ReadDrawingTexts(number, editor, application, texts, notes);
            return;
        }

        ReadCaptions(container.LineDimensions as ILineDimensions, "linear", number, viewX, viewY, scale,
            editor, texts, notes);
        ReadCaptions(container.RadialDimensions as IRadialDimensions, "radial", number, viewX, viewY, scale,
            editor, texts, notes);
        ReadCaptions(container.DiametralDimensions as IDiametralDimensions, "diametral", number, viewX, viewY,
            scale, editor, texts, notes);
        ReadDrawingTexts(number, editor, application, texts, notes);
    }

    /// <summary>One dimension collection of a view, turned into caption boxes.</summary>
    private void ReadCaptions(
        object? collection, string kind, int viewNumber, double viewX, double viewY, double scale,
        ksDocument2D editor, List<SheetText> texts, List<string> notes)
    {
        var count = collection switch
        {
            ILineDimensions lines => SafeInt(() => lines.Count) ?? 0,
            IRadialDimensions radial => SafeInt(() => radial.Count) ?? 0,
            IDiametralDimensions diametral => SafeInt(() => diametral.Count) ?? 0,
            _ => 0,
        };

        for (var index = 0; index < count; index++)
        {
            object? dimension = null;
            try
            {
                dimension = collection switch
                {
                    ILineDimensions lines => lines.get_LineDimension(index),
                    IRadialDimensions radial => radial.get_RadialDimension(index),
                    IDiametralDimensions diametral => diametral.get_DiametralDimension(index),
                    _ => null,
                };
                if (dimension is not IKompasAPIObject apiObject
                    || DimensionInput(apiObject, kind, viewNumber, viewX, viewY, scale, editor) is not { } input
                    || TextOverlapRule.PlaceCaption(input) is not { } box)
                {
                    notes.Add($"caption_not_placed[{kind} {index} view {viewNumber}] — надпись не прочитана");
                    continue;
                }

                texts.Add(box);
            }
            catch (COMException ex)
            {
                notes.Add($"caption_not_placed[{kind} {index} view {viewNumber}] — {ex.GetType().Name}");
            }
            finally
            {
                ComApartment.Release(dimension);
            }
        }
    }

    /// <summary>What one dimension published, in the units each member carries.</summary>
    private DimensionTextInput? DimensionInput(
        IKompasAPIObject dimension, string kind, int viewNumber, double viewX, double viewY, double scale,
        ksDocument2D editor)
    {
        if (dimension is not IDimensionText text || dimension is not IDimensionTextTwin twin)
        {
            return null;
        }

        var (shelf0, shelf1) = SafeInt(() => dimension.Reference) is { } pointer
            ? Shelf(editor, pointer)
            : (null, null);

        if (dimension is ILineDimension line)
        {
            var x3 = SafeDouble(() => line.X3);
            var y3 = SafeDouble(() => line.Y3);
            return new DimensionTextInput
            {
                Label = Caption(text),
                Kind = DimensionTextKind.Linear,
                ViewNumber = viewNumber,
                WidthMm = twin.get_Width(),
                HeightMm = twin.get_Height(),
                ViewX = viewX,
                ViewY = viewY,
                ViewScale = scale,
                X1 = SafeDouble(() => line.X1),
                Y1 = SafeDouble(() => line.Y1),
                X2 = SafeDouble(() => line.X2),
                Y2 = SafeDouble(() => line.Y2),
                X3 = x3,
                Y3 = y3,
                PositionViewMm = x3 is { } px && y3 is { } py ? new[] { px, py } : null,
                Shelf0 = shelf0,
                Shelf1 = shelf1,
            };
        }

        var centreX = dimension is IRadialDimension radial
            ? SafeDouble(() => radial.Xc)
            : dimension is IDiametralDimension diametral ? SafeDouble(() => diametral.Xc) : null;
        var centreY = dimension is IRadialDimension radialY
            ? SafeDouble(() => radialY.Yc)
            : dimension is IDiametralDimension diametralY ? SafeDouble(() => diametralY.Yc) : null;
        if (centreX is null || centreY is null)
        {
            return null;
        }

        double? shelfX = null;
        double? shelfY = null;
        if (dimension is IRadialDimension radialShelf && dimension is IDimensionParams parameters
            && SafeInt(() => (int)parameters.TextType) == (int)ksDimensionTextTypeEnum.ksDTPOnShelf)
        {
            shelfX = SafeDouble(() => radialShelf.ShelfX);
            shelfY = SafeDouble(() => radialShelf.ShelfY);
        }

        var angle = dimension is IDiametralDimension diametralAngle
            ? SafeDouble(() => diametralAngle.Angle)
            : null;
        return new DimensionTextInput
        {
            Label = Caption(text),
            Kind = kind,
            ViewNumber = viewNumber,
            WidthMm = twin.get_Width(),
            HeightMm = twin.get_Height(),
            ViewX = viewX,
            ViewY = viewY,
            ViewScale = scale,
            Xc = centreX,
            Yc = centreY,
            PositionViewMm = shelfX is { } sx && shelfY is { } sy ? new[] { sx, sy } : null,
            Shelf0 = shelf0,
            Shelf1 = shelf1,
            AngleDeg = angle,
        };
    }

    /// <summary>The shelf's far end and start in sheet millimetres, when the kernel reports them.</summary>
    private static (IReadOnlyList<double>? Far, IReadOnlyList<double>? Near) Shelf(
        ksDocument2D editor, int pointer)
    {
        var far = ShelfPoint(editor, pointer, 0);
        var near = ShelfPoint(editor, pointer, 1);
        return far is null || near is null ? (null, null) : (far, near);
    }

    private static IReadOnlyList<double>? ShelfPoint(ksDocument2D editor, int pointer, int index)
    {
        try
        {
            return editor.ksGetShelfPoint(pointer, index, out var x, out var y, SheetAllParam)
                ? new[] { x, y }
                : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>The number the caption shows, from the documented text of the nominal.</summary>
    private static string Caption(IDimensionText text)
    {
        try
        {
            return text.NominalText is ITextLine line && SafeString(() => line.Str) is { Length: > 0 } caption
                ? caption
                : CaptionNotRead;
        }
        catch (COMException)
        {
            return CaptionNotRead;
        }
    }

    /// <summary>The drawing texts of one view — the designations of the sections among them.</summary>
    /// <remarks>INVARIANT: an object the kernel does not hand out is not invented; the iterator is deleted
    /// per call, and a view whose objects cannot be walked is NAMED.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    private void ReadDrawingTexts(
        int viewNumber, ksDocument2D editor, KompasObject application, List<SheetText> texts,
        List<string> notes)
    {
        var viewPointer = editor.ksGetViewReference(viewNumber);
        if (viewPointer == 0)
        {
            notes.Add($"view_pointer_not_read[view {viewNumber}] — ksGetViewReference вернул 0");
            return;
        }

        if (application.GetIterator() is not ksIterator iterator)
        {
            notes.Add("drawing_texts_not_read — KompasObject.GetIterator не вернул ksIterator");
            return;
        }

        try
        {
            if (!iterator.ksCreateIterator(DrawingTextType, viewPointer))
            {
                return;
            }

            int pointer;
            while ((pointer = iterator.ksMoveIterator("N")) != 0)
            {
                if (TextBox(application, editor, pointer, viewNumber, notes) is { } box
                    && box.LengthMm > 0 && box.HeightMm > 0)
                {
                    texts.Add(box);
                }
            }
        }
        finally
        {
            iterator.ksDeleteIterator();
            ComApartment.Release(iterator);
        }
    }

    /// <summary>One drawing text as a box: its gabarit, its own text and the view it belongs to.</summary>
    private SheetText? TextBox(
        KompasObject application, ksDocument2D editor, int pointer, int viewNumber, List<string> notes)
    {
        try
        {
            if (application.GetParamStruct(KompasStructTypes.RectParam) is not ksRectParam rect)
            {
                return null;
            }

            try
            {
                if (editor.ksGetObjGabaritRect(pointer, rect) == 0)
                {
                    notes.Add($"text_gabarit_not_read[view {viewNumber}] — ksGetObjGabaritRect вернул 0");
                    return null;
                }

                var bottom = rect.GetpBot() as ksMathPointParam;
                var top = rect.GetpTop() as ksMathPointParam;
                try
                {
                    return bottom is null || top is null
                        ? null
                        : SheetText.FromGabarit(InscriptionLabel(application, pointer, viewNumber),
                            DimensionTextKind.Text, viewNumber,
                            new[] { bottom.x, bottom.y, top.x, top.y });
                }
                finally
                {
                    ComApartment.Release(bottom);
                    ComApartment.Release(top);
                }
            }
            finally
            {
                ComApartment.Release(rect);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            notes.Add($"text_gabarit_not_read[view {viewNumber}] — {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>The inscription's own text, with the kernel's markup reduced to what is drawn.</summary>
    /// <remarks>DOC: <c>objtypes.html</c> — a <c>ksDrDrawText</c> object answers API7 <c>IDrawingText</c> and
    /// <c>IText</c>; <c>itext_str.html</c> — <c>Str</c> is the text. MEASURED: a view designation reads back as
    /// markup («^(#3~А-А)brackets=0;…»), so the visible parts are joined and a plain text is returned as it is.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    private static string InscriptionLabel(KompasObject application, int pointer, int viewNumber)
    {
        var fallback = "текст вида №" + viewNumber.ToString(CultureInfo.InvariantCulture);
        try
        {
            if (application.TransferReference(pointer, 0) is not IText text
                || SafeString(() => text.Str) is not { Length: > 0 } raw)
            {
                return fallback;
            }

            var parts = Regex.Matches(raw, @"\^\(#\d+~((?:[^()]|\([^()]*\))*)\)")
                .Select(match => match.Groups[1].Value.Trim())
                .Where(part => part.Length > 0)
                .ToList();
            var label = parts.Count > 0 ? string.Concat(parts) : raw.Trim();
            return label.Length > 60 ? label[..60] : label;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return fallback;
        }
    }

    /// <summary>The technical-requirements block as one box, when the kernel reports it.</summary>
    private void AddTechnicalDemandBox(DocumentEntry document, List<SheetText> texts, List<string> notes)
    {
        try
        {
            var demand = RequireTechnicalDemand(document);
            try
            {
                if (SafeBool(() => demand.IsCreated) != true)
                {
                    return;
                }

                var placement = ReadDemandPlacement(document, demand);
                if (placement.Gabarits is { Count: 4 } gabarits)
                {
                    texts.Add(SheetText.FromGabarit("технические требования", DimensionTextKind.TechnicalDemand,
                        null, gabarits));
                }
                else
                {
                    notes.Add("demand_box_not_read — габарит блока технических требований не прочитан: "
                        + (placement.Reason ?? "причина не названа"));
                }
            }
            finally
            {
                ComApartment.Release(demand);
            }
        }
        catch (Exception ex) when (ex is COMException or KompasContractException)
        {
            notes.Add("demand_box_not_read — блок технических требований недоступен: " + ex.GetType().Name);
        }
    }

    /// <summary>The «основная надпись» as the corner the kernel's free area already excludes.</summary>
    /// <remarks>MEASURED: <c>GetPlaceInsideFrames</c> reports the free place WITHOUT the stamp — on the
    /// acceptance drawing its lower border is 60 mm while the drawn stamp's upper border is 61.4 mm — so the
    /// stamp occupies everything between the sheet's own edge and that border.
    /// ASSUMPTION: its WIDTH is the standard 185 mm, because the help publishes no route for it on v24.
    /// <c>IStamp.TablesGabarits</c> is v25 and its number layout is unpublished.
    /// History: docs/decisions/drawings.md#text-overlap</remarks>
    private void AddTitleBlockBox(DocumentEntry document, List<SheetText> texts, List<string> notes)
    {
        if ((SafeSheet(document) is { } sheet ? Frames(sheet) : null) is not { Count: 4 } frames)
        {
            notes.Add("title_block_not_compared — рамки листа не прочитаны, прямоугольник основной надписи "
                + "взять не из чего");
            return;
        }

        var right = Math.Max(frames[0], frames[2]);
        var freeBottom = Math.Min(frames[1], frames[3]);
        if (freeBottom <= 0)
        {
            notes.Add("title_block_not_compared — свободное место листа доходит до края, область под основную "
                + "надпись не отделена");
            return;
        }

        texts.Add(SheetText.FromGabarit("основная надпись", DimensionTextKind.TitleBlock, null,
            new[] { right - TitleBlockWidthMm, 0d, right, freeBottom }));
        notes.Add("title_block_box_assumed — прямоугольник основной надписи ВЗЯТ как низ листа до нижней "
            + "границы свободного места (её отдаёт GetPlaceInsideFrames) и шириной "
            + TitleBlockWidthMm.ToString("F0", CultureInfo.InvariantCulture)
            + " мм: справка v24 маршрута его габарита не публикует");
    }

    private static TextOverlapDto ToOverlapDto(TextOverlap overlap) => new(
        overlap.First.Label, KindName(overlap.First.Kind), overlap.First.ViewNumber,
        Corner(overlap.First.Bounds(), 0), Corner(overlap.First.Bounds(), 2),
        overlap.Second.Label, KindName(overlap.Second.Kind), overlap.Second.ViewNumber,
        Corner(overlap.Second.Bounds(), 0), Corner(overlap.Second.Bounds(), 2),
        Math.Round(overlap.DepthMm, 3));

    private static IReadOnlyList<double> Corner(IReadOnlyList<double> bounds, int offset) =>
        new[] { Math.Round(bounds[offset], 3), Math.Round(bounds[offset + 1], 3) };

    private static string KindName(string kind) => kind switch
    {
        DimensionTextKind.Linear => "линейный размер",
        "radial" => "радиальный размер",
        "diametral" => "диаметральный размер",
        DimensionTextKind.Text => "надпись",
        DimensionTextKind.TechnicalDemand => "технические требования",
        DimensionTextKind.TitleBlock => "основная надпись",
        _ => kind,
    };

    /// <summary>A box's identity for the before/after comparison: its kind, view and rounded bounds.</summary>
    private static string BoxKey(SheetText text)
    {
        var bounds = text.Bounds();
        return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2:F1}|{3:F1}|{4:F1}|{5:F1}",
            text.Kind, text.ViewNumber, bounds[0], bounds[1], bounds[2], bounds[3]);
    }
}
