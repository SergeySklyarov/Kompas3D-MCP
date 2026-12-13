namespace KompasMcp.Domain.Drawings;

/// <summary>What a client can do about a dimension caption that landed on another inscription.</summary>
/// <remarks>DOC: <c>ilinedimension_x3.html</c>/<c>_y3.html</c> — the line's position;
/// <c>iradialdimension_shelfx.html</c>/<c>_shelfy.html</c> — the radial dimension's shelf;
/// <c>idiametraldimension_props.html</c> — Radius, Xc, Yc,
/// Angle and BaseObject, and NO shelf. INVARIANT: the advice names only a member the type actually has, so a
/// <c>diametral</c> answer never tells the client to write a field its own schema refuses.
/// TEST: <c>DimensionCaptionAdviceTests</c>. History: docs/decisions/drawings.md#text-overlap</remarks>
public static class DimensionCaptionAdvice
{
    /// <summary>The way out of an overlapping caption, in the words of the dimension type that was placed.</summary>
    public static string For(string dimensionType) => dimensionType.Trim().ToLowerInvariant() switch
    {
        "diametral" =>
            "У диаметрального размера position НЕТ (полка у IDiametralDimension не документирована): "
            + "разведите размеры по разным центрам либо сдвиньте вид (kompas_edit_view, x/y) и поставьте "
            + "размер заново — надпись диаметрального ядро размещает само.",
        "radial" =>
            "Сдвиньте position (точку полки ShelfX/ShelfY) так, чтобы надпись встала в свободное место листа.",
        _ =>
            "Сдвиньте position (положение размерной линии X3/Y3) так, чтобы надпись встала в свободное "
            + "место листа.",
    };
}
