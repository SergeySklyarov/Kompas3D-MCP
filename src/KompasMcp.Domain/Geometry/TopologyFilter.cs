using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;

namespace KompasMcp.Domain.Geometry;

/// <summary>Narrowing of a topology read: which elements are kept, how many rows are published, and how
/// much of each row is read at all.</summary>
/// <remarks>INVARIANT: a filter NEVER drops an element silently — the answer names how many matched
/// before the row limit and how many were left out, so "there is no such edge" and "it is outside the area
/// you asked for" never read the same. INVARIANT: an element whose shape could not be read does not match
/// a shape filter — "cannot be proven to match" is not a match — and that is counted too.
/// History: docs/decisions/adapter-core.md#topology-filter</remarks>
public sealed record TopologyFilter
{
    /// <summary>Curve kinds an edge filter may name, in the vocabulary the rows already publish.</summary>
    public static readonly IReadOnlyList<string> CurveKinds = new[] { "line", "arc", "circle", "other" };

    /// <summary>Surface kinds a face filter may name, in the vocabulary the rows already publish.</summary>
    public static readonly IReadOnlyList<string> SurfaceKinds =
        new[] { "plane", "cylinder", "cone", "sphere", "torus", "other" };

    /// <summary>The read as it is when no filter was asked for.</summary>
    public static TopologyFilter None { get; } = new();

    public bool Brief { get; init; }

    public IReadOnlyList<string>? CurveTypes { get; init; }

    public IReadOnlyList<string>? SurfaceTypes { get; init; }

    public IReadOnlyList<double>? RegionMinMm { get; init; }

    public IReadOnlyList<double>? RegionMaxMm { get; init; }

    public double? RadiusMinMm { get; init; }

    public double? RadiusMaxMm { get; init; }

    public int? Limit { get; init; }

    /// <summary>Whether the answer has to be accounted for: some element may be left out of it.</summary>
    public bool Narrows => CurveTypes is not null || SurfaceTypes is not null || HasRegion
        || RadiusMinMm is not null || Limit is not null;

    public bool HasRegion => RegionMinMm is not null && RegionMaxMm is not null;

    /// <summary>Build the filter, or refuse the combination that would otherwise be applied to the wrong
    /// kind of element.</summary>
    /// <remarks>INVARIANT: a field that does not apply to the requested kind is REFUSED, not ignored —
    /// an accepted and ignored field reaches acceptance looking like work that was done. DOC: the kinds are
    /// the row vocabularies of <see cref="EdgeKinds"/> and <see cref="SurfaceKinds"/>; nothing about the
    /// body read is assumed beyond what the rows already publish.</remarks>
    public static TopologyFilter From(ReadTopologyCommand command)
    {
        var include = command.Include;
        var faces = include is "faces" or "both";
        var edges = include is "edges" or "both";
        if (!faces && !edges)
        {
            throw Invalid(
                $"include='{include}' не назван: допустимо faces, edges или both.",
                new Dictionary<string, object?> { ["include"] = include });
        }

        var brief = ParseDetail(command.Detail);
        var curveTypes = ParseKinds(command.CurveTypes, CurveKinds, "curve_types");
        var surfaceTypes = ParseKinds(command.SurfaceTypes, SurfaceKinds, "surface_types");

        if (curveTypes is not null && !edges)
        {
            throw Invalid("curve_types фильтрует РЁБРА, а запрошены только грани (include=faces).",
                new Dictionary<string, object?> { ["include"] = include, ["foreign_field"] = "curve_types" });
        }

        if (surfaceTypes is not null && !faces)
        {
            throw Invalid("surface_types фильтрует ГРАНИ, а запрошены только рёбра (include=edges).",
                new Dictionary<string, object?> { ["include"] = include, ["foreign_field"] = "surface_types" });
        }

        double[]? regionMin = null;
        double[]? regionMax = null;
        if (command.RegionMm is { } region)
        {
            if (!edges || faces)
            {
                throw Invalid(
                    "region_mm фильтрует РЁБРА: у грани не измерены ни точка, ни габарит, поэтому "
                    + "«грань лежит в области» доказать нечем. Задайте include=edges или уберите "
                    + "region_mm.",
                    new Dictionary<string, object?>
                    {
                        ["include"] = include,
                        ["foreign_field"] = "region_mm",
                    });
            }

            regionMin = Axes(region.MinMm, "region_mm.min_mm");
            regionMax = Axes(region.MaxMm, "region_mm.max_mm");
            for (var axis = 0; axis < 3; axis++)
            {
                if (regionMin[axis] > regionMax[axis])
                {
                    throw Invalid(
                        $"region_mm: минимум по оси {axis} больше максимума ({regionMin[axis]} > "
                        + $"{regionMax[axis]}).",
                        details: new Dictionary<string, object?>
                        {
                            ["axis"] = axis,
                            ["min_mm"] = regionMin[axis],
                            ["max_mm"] = regionMax[axis],
                        });
                }
            }
        }

        double? radiusMin = null;
        double? radiusMax = null;
        if (command.RadiusRangeMm is { } range)
        {
            if (range.Count != 2)
            {
                throw Invalid($"radius_range_mm: нужно ровно два числа [мин, макс], получено {range.Count}.");
            }

            radiusMin = range[0];
            radiusMax = range[1];
            if (double.IsNaN(radiusMin.Value) || double.IsNaN(radiusMax.Value)
                || radiusMin < 0 || radiusMin > radiusMax)
            {
                throw Invalid(
                    $"radius_range_mm: ожидалось 0 <= мин <= макс, получено [{radiusMin}, {radiusMax}].");
            }
        }

        if (command.Limit is { } limit && limit < 1)
        {
            throw Invalid($"limit обязан быть положительным, получено {limit}.");
        }

        return new TopologyFilter
        {
            Brief = brief,
            CurveTypes = curveTypes,
            SurfaceTypes = surfaceTypes,
            RegionMinMm = regionMin,
            RegionMaxMm = regionMax,
            RadiusMinMm = radiusMin,
            RadiusMaxMm = radiusMax,
            Limit = command.Limit,
        };
    }

    /// <summary>Whether an edge of this curve kind is kept. An unclassified curve reads as
    /// <c>other</c>, which is a kind like any other.</summary>
    public bool KeepsCurveType(string curveType) =>
        CurveTypes is null || CurveTypes.Contains(curveType, StringComparer.Ordinal);

    /// <summary>Whether a face of this surface kind is kept.</summary>
    public bool KeepsSurfaceType(string surfaceType) =>
        SurfaceTypes is null || SurfaceTypes.Contains(surfaceType, StringComparer.Ordinal);

    /// <summary>Whether an element of this radius is kept; an unread radius is kept only when no radius
    /// filter was asked for — it cannot be proven to lie in the range.</summary>
    public bool KeepsRadius(double? radiusMm) =>
        RadiusMinMm is null || (radiusMm is double radius && radius >= RadiusMinMm && radius <= RadiusMaxMm);

    /// <summary>Whether every point of the element lies in the requested box. An element without points
    /// is kept only when no region was asked for. A closed circular edge reports one point twice, so
    /// "all points inside" means exactly "the whole edge is inside".</summary>
    public bool KeepsRegion(IReadOnlyList<IReadOnlyList<double>>? pointsMm)
    {
        if (!HasRegion)
        {
            return true;
        }

        if (pointsMm is null || pointsMm.Count == 0)
        {
            return false;
        }

        foreach (var point in pointsMm)
        {
            if (point.Count < 3)
            {
                return false;
            }

            for (var axis = 0; axis < 3; axis++)
            {
                if (point[axis] < RegionMinMm![axis] || point[axis] > RegionMaxMm![axis])
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool ParseDetail(string? detail) => detail switch
    {
        null or "" or "full" => false,
        "brief" => true,
        _ => throw Invalid($"detail='{detail}' не назван: допустимо full или brief."),
    };

    private static IReadOnlyList<string>? ParseKinds(
        IReadOnlyList<string>? values, IReadOnlyList<string> allowed, string field)
    {
        if (values is null)
        {
            return null;
        }

        if (values.Count == 0)
        {
            throw Invalid($"{field}: пустой список означал бы «ни одного элемента»; уберите поле, "
                + "чтобы не фильтровать.");
        }

        foreach (var value in values)
        {
            if (!allowed.Contains(value, StringComparer.Ordinal))
            {
                throw Invalid(
                    $"{field}: значение '{value}' не названо; допустимо {string.Join(", ", allowed)}.",
                    new Dictionary<string, object?> { ["field"] = field, ["value"] = value });
            }
        }

        return values.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static double[] Axes(IReadOnlyList<double> values, string field)
    {
        if (values.Count != 3)
        {
            throw Invalid($"{field}: нужно ровно три координаты, получено {values.Count}.");
        }

        return new[] { values[0], values[1], values[2] };
    }

    private static KompasContractException Invalid(
        string message, IReadOnlyDictionary<string, object?>? details = null) =>
        new(ErrorCodes.InvalidArgument, message, RetryPolicy.Never, details: details);
}
