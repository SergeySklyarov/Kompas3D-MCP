using System.Globalization;

namespace KompasMcp.Domain.Drawings;

/// <summary>The sheet-format vocabulary of the drawing tools: the standard formats the help enumerates, the
/// two orientations, and the smallest standard format a drawing's image fits into.</summary>
/// <remarks>DOC: <c>ksdocumentformatenum.html</c> — <c>ksFormatA0</c>…<c>ksFormatA5</c>, <c>ksFormatUser</c>;
/// <c>isheetformat_verticalorientation.html</c> and <c>isheetformat_formatmultiplicity.html</c> — both apply
/// only to STANDARD formats; the application help page «Диалог Формат листа» says the width/height fields
/// show the sheet's sides «с учетом кратности», and that multiplicity is the multiple of the standard size.
/// MEASURED: the kernel reports the sides of A0…A5 itself, and multiplicity multiplies the SHORT side while
/// the long side stays (A4 landscape multiplicity 2 reads 420×297).
/// History: docs/decisions/drawings.md#sheet-format</remarks>
public static class SheetFormatRule
{
    /// <summary>Wire word of <c>ksFormatUser</c>: the format whose sides the caller states.</summary>
    public const string UserFormat = "user";

    /// <summary>Wire words of the standard formats, in the order <c>ksDocumentFormatEnum</c> numbers them.</summary>
    public static readonly IReadOnlyList<string> Formats =
        new[] { "a0", "a1", "a2", "a3", "a4", "a5", UserFormat };

    /// <summary>Wire words of the two orientations; «вертикальная» is portrait, «горизонтальная» landscape.</summary>
    public static readonly IReadOnlyList<string> Orientations = new[] { "portrait", "landscape" };

    /// <summary>The formats a hint may name, SMALLEST first: the order asks for A4…A0.</summary>
    private static readonly IReadOnlyList<string> HintFormats = new[] { "a4", "a3", "a2", "a1", "a0" };

    /// <summary>Nominal sides of the standard formats in mm, LONG side first, multiplicity 1.</summary>
    /// <remarks>DOC: the standard's own definition of the A series (ГОСТ 2.301-68 / ISO 216), not an SDK
    /// page: the SDK reference publishes the enum and the side fields, not a size table. MEASURED against the
    /// kernel: every size but A5 is read back exactly; A5 reads 148.5, so the kernel's own number is used
    /// rather than the standard's rounded 148. History: docs/decisions/drawings.md#sheet-format</remarks>
    private static readonly (string Format, double LongMm, double ShortMm)[] Nominal =
    {
        ("a0", 1189d, 841d),
        ("a1", 841d, 594d),
        ("a2", 594d, 420d),
        ("a3", 420d, 297d),
        ("a4", 297d, 210d),
        ("a5", 210d, 148.5d),
    };

    /// <summary>A standard format and the orientation its image fits in, both as wire words.</summary>
    public sealed record SheetFit(string Format, string Orientation);

    /// <summary>A sheet request already checked against the words the help publishes.</summary>
    /// <remarks>INVARIANT: the record exists only after <see cref="Validate"/>, so the writing code never sees
    /// an unknown format word, a width on a standard format, or a user format without both sides.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    public sealed record Request(
        string Format, string? Orientation, int? Multiplicity, double? WidthMm, double? HeightMm)
    {
        public bool IsUser => Format == UserFormat;
    }

    /// <summary>What <see cref="Validate"/> decided: the request, or a refusal naming the field and the values
    /// the help does publish.</summary>
    public sealed record Verdict(Request? Request, string? Refusal, string? Field, object? Value, IReadOnlyList<string>? Allowed);

    /// <summary>Check the sheet fields of a request; <c>null</c> request means «лист не трогать».</summary>
    /// <remarks>DOC: <c>ksdocumentformatenum.html</c> — the only formats; <c>isheetformat_verticalorientation.html</c>
    /// and <c>isheetformat_formatmultiplicity.html</c> — both are «только для стандартных форматов»;
    /// <c>isheetformat_formatwidth.html</c>/<c>_formatheight.html</c> — «только для пользовательских форматов»,
    /// and «Ручное изменение стандартных значений автоматически переключает формат на Пользовательский» in the
    /// application help «Диалог Формат листа». INVARIANT: every refusal names the field and the allowed values,
    /// so a typo cannot leave a half-changed sheet and the caller does not have to guess the vocabulary.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    public static Verdict Validate(
        string? format, string? orientation, int? multiplicity, double? widthMm, double? heightMm,
        bool formatRequired)
    {
        var word = Normalize(format);
        var side = Normalize(orientation);
        if (word is null)
        {
            if (formatRequired)
            {
                return Refuse("Поле sheet_format обязательно: назовите формат листа.", "sheet_format", null, Formats);
            }

            if (side is null && multiplicity is null && widthMm is null && heightMm is null)
            {
                return new Verdict(null, null, null, null, null);
            }

            return Refuse(
                "Ориентация, кратность и стороны задают свойства ФОРМАТА: назовите sheet_format вместе с "
                + "ними (a0…a5 или user).",
                "sheet_format", null, Formats);
        }

        if (!IsKnownFormat(word))
        {
            return Refuse(
                $"Формат листа «{format}» не документирован: справка публикует только "
                + string.Join(", ", Formats) + " (ksdocumentformatenum.html).",
                "sheet_format", format, Formats);
        }

        if (side is not null && !IsKnownOrientation(side))
        {
            return Refuse(
                $"Ориентация листа «{orientation}» не документирована: справка различает "
                + string.Join(", ", Orientations) + " (книжная и альбомная).",
                "sheet_orientation", orientation, Orientations);
        }

        if (multiplicity is < 1)
        {
            return Refuse(
                $"Кратность {multiplicity} недопустима: кратность — целое число листов стандартного "
                + "формата, 1 и больше (isheetformat_formatmultiplicity.html).",
                "sheet_multiplicity", multiplicity, null);
        }

        var isUser = word == UserFormat;
        if (isUser)
        {
            if (side is not null || multiplicity is not null)
            {
                return Refuse(
                    "Ориентация и кратность относятся только к СТАНДАРТНЫМ форматам "
                    + "(isheetformat_verticalorientation.html, isheetformat_formatmultiplicity.html): "
                    + "у произвольного формата стороны задаются полями sheet_width_mm и sheet_height_mm.",
                    side is not null ? "sheet_orientation" : "sheet_multiplicity",
                    side is not null ? side : multiplicity, null);
            }

            if (widthMm is null || heightMm is null)
            {
                return Refuse(
                    "Произвольный формат (user) требует ОБЕ стороны: sheet_width_mm и sheet_height_mm.",
                    widthMm is null ? "sheet_width_mm" : "sheet_height_mm",
                    widthMm ?? heightMm, null);
            }

            if (widthMm is not > 0 || heightMm is not > 0)
            {
                return Refuse(
                    "Стороны произвольного формата задаются в миллиметрах и должны быть больше нуля.",
                    "sheet_width_mm", widthMm, null);
            }
        }
        else if (widthMm is not null || heightMm is not null)
        {
            return Refuse(
                "Стороны листа задаются только у произвольного формата: у стандартного их определяет "
                + "формат с кратностью (isheetformat_formatwidth.html — «только для пользовательских форматов»).",
                "sheet_width_mm", widthMm, null);
        }

        return new Verdict(new Request(word, side, multiplicity, widthMm, heightMm), null, null, null, null);
    }

    private static Verdict Refuse(string message, string field, object? value, IReadOnlyList<string>? allowed) =>
        new(null, message, field, value, allowed);

    /// <summary>A wire word as the tools accept it: trimmed, lower case; null for blank.</summary>
    public static string? Normalize(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim().ToLowerInvariant();

    /// <summary>Whether the word names a format the tools may write.</summary>
    public static bool IsKnownFormat(string? text) => Normalize(text) is { } word && Formats.Contains(word);

    /// <summary>Whether the word names a STANDARD format (the orientation and multiplicity apply to it).</summary>
    public static bool IsStandardFormat(string? text) =>
        Normalize(text) is { } word && Formats.Contains(word) && word != UserFormat;

    /// <summary>Whether the word names an orientation the tools may write.</summary>
    public static bool IsKnownOrientation(string? text) =>
        Normalize(text) is { } word && Orientations.Contains(word);

    /// <summary>The other orientation, for a hint that has to try both.</summary>
    public static string Other(string orientation) =>
        Normalize(orientation) == "landscape" ? "portrait" : "landscape";

    /// <summary>A standard format's sides in mm at multiplicity 1, in the given orientation, or null for the
    /// user format and for a word that names no standard format.</summary>
    /// <remarks>LIMIT: multiplicity is NOT modelled here. The answer always carries the sides the DOCUMENT
    /// reports, and they are the only authority once a multiplicity is written — MEASURED: the kernel's
    /// multiplicity rule is not the plain scaling of these two numbers in both orientations.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    public static (double WidthMm, double HeightMm)? NominalMm(string? format, string? orientation)
    {
        if (Normalize(format) is not { } word)
        {
            return null;
        }

        var row = Nominal.FirstOrDefault(item => item.Format == word);
        if (row.Format is null)
        {
            return null;
        }

        return Normalize(orientation) == "landscape"
            ? (row.LongMm, row.ShortMm)
            : (row.ShortMm, row.LongMm);
    }

    /// <summary>Whether the image's own SIZE fits the sheet's usable area, whatever its position.
    /// <c>null</c> when one of the two readings did not carry four numbers.</summary>
    public static bool? FitsUsableArea(IReadOnlyList<double>? gabarit, IReadOnlyList<double>? frames)
    {
        if (!TrySize(gabarit, out var imageWidth, out var imageHeight)
            || !TrySize(frames, out var frameWidth, out var frameHeight))
        {
            return null;
        }

        return imageWidth <= frameWidth + DemandBlockPlacement.ToleranceMm
            && imageHeight <= frameHeight + DemandBlockPlacement.ToleranceMm;
    }

    /// <summary>The SMALLEST standard format (A4…A0, with an orientation) whose usable area holds the image,
    /// or null when none does or the size cannot be derived.</summary>
    /// <remarks>INVARIANT: the usable area of a candidate is the standard's nominal size minus the INSETS the
    /// document itself reports (sheet minus free place inside the frames), so a layout style with a wider
    /// stamp narrows every candidate by the same amount instead of being guessed. The current orientation is
    /// tried first: a client changing the format keeps the sheet's direction unless that cannot hold the image.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    public static SheetFit? SmallestFitting(
        IReadOnlyList<double>? gabarit,
        IReadOnlyList<double>? frames,
        double sheetWidthMm,
        double sheetHeightMm,
        string? currentOrientation)
    {
        if (!TrySize(gabarit, out var imageWidth, out var imageHeight)
            || !TrySize(frames, out var frameWidth, out var frameHeight)
            || sheetWidthMm <= 0 || sheetHeightMm <= 0)
        {
            return null;
        }

        var insetX = sheetWidthMm - frameWidth;
        var insetY = sheetHeightMm - frameHeight;
        if (insetX < 0 || insetY < 0)
        {
            return null;
        }

        var orientation = Normalize(currentOrientation) is { } word && IsKnownOrientation(word)
            ? word
            : "portrait";
        foreach (var format in HintFormats)
        {
            foreach (var candidate in new[] { orientation, Other(orientation) })
            {
                if (NominalMm(format, candidate) is not { } nominal)
                {
                    continue;
                }

                if (imageWidth <= nominal.WidthMm - insetX + DemandBlockPlacement.ToleranceMm
                    && imageHeight <= nominal.HeightMm - insetY + DemandBlockPlacement.ToleranceMm)
                {
                    return new SheetFit(format, candidate);
                }
            }
        }

        return null;
    }

    /// <summary>A standard format and orientation as one client-facing phrase, e.g. «A2, альбомная».</summary>
    public static string Describe(string? format, string? orientation)
    {
        var word = Normalize(format);
        var name = word is null ? "формат не прочитан" : word.ToUpperInvariant();
        return Normalize(orientation) switch
        {
            "landscape" => name + ", альбомная",
            "portrait" => name + ", книжная",
            _ => name,
        };
    }

    /// <summary>Width and height of the four numbers, whichever order the kernel returned the corners in.</summary>
    private static bool TrySize(IReadOnlyList<double>? box, out double width, out double height)
    {
        width = 0d;
        height = 0d;
        if (box is not { Count: 4 })
        {
            return false;
        }

        width = Math.Abs(box[2] - box[0]);
        height = Math.Abs(box[3] - box[1]);
        return true;
    }

    /// <summary>A size comparison as one line, for a note that has to name the numbers it used.</summary>
    public static string DescribeSize(IReadOnlyList<double>? box)
    {
        if (!TrySize(box, out var width, out var height))
        {
            return "габарит не прочитан";
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:F1}×{1:F1} мм", width, height);
    }
}
