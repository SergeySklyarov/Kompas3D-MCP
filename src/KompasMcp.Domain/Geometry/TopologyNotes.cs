namespace KompasMcp.Domain.Geometry;

/// <summary>The counts one topology read produced: what each kind holds, what matched, what each filter
/// dropped.</summary>
/// <remarks>INVARIANT: for every kind that was ASKED for, <see cref="MatchedFaces"/> (or
/// <see cref="MatchedEdges"/>) plus every drop count of that kind equals the composition of the kind -
/// <see cref="FaceCount"/> for faces, <see cref="UniqueEdgeCount"/> for edges. A cause is EXCLUSIVE: an
/// element is counted once, under the first test that dropped it, so the numbers add up. LIMIT: the edge
/// composition is what the read took by identity, so an edge that never produced one is outside it.
/// History: docs/decisions/adapter-core.md#topology-filter</remarks>
public sealed record TopologyReadCounts
{
    public bool FacesRequested { get; init; }

    public bool EdgesRequested { get; init; }

    /// <summary>Faces the body's collection answered, readable or not.</summary>
    public int FaceCount { get; init; }

    /// <summary>Edges the read took by identity, each one once.</summary>
    public int UniqueEdgeCount { get; init; }

    public int MatchedFaces { get; init; }

    public int FaceRows { get; init; }

    public int MatchedEdges { get; init; }

    public int EdgeRows { get; init; }

    /// <summary>A face whose surface kind could not be read at all — named apart from one that did not
    /// match, because the client can re-ask for the first and cannot for the second.</summary>
    public int FacesUnread { get; init; }

    public int FacesBySurfaceType { get; init; }

    /// <summary>A face with no radius to compare: a plane, or a cylinder whose radius did not read.</summary>
    public int FacesWithoutRadius { get; init; }

    /// <summary>A cylinder whose radius WAS read and lies outside the requested range.</summary>
    public int FacesRadiusOutOfRange { get; init; }

    public int EdgesByCurveType { get; init; }

    public int EdgesOutsideRegion { get; init; }

    public int EdgesWithoutPoints { get; init; }

    /// <summary>An edge with no radius to compare: a line, or a curve whose radius did not read.</summary>
    public int EdgesWithoutRadius { get; init; }

    public int EdgesRadiusOutOfRange { get; init; }

    public int FacesDropped => FacesUnread + FacesBySurfaceType + FacesWithoutRadius
        + FacesRadiusOutOfRange;

    public int EdgesDropped => EdgesByCurveType + EdgesOutsideRegion + EdgesWithoutPoints
        + EdgesWithoutRadius + EdgesRadiusOutOfRange;
}

/// <summary>What a narrowing topology read left out, cause by cause, as the notes of the reply.</summary>
/// <remarks>INVARIANT: every filter that DROPS an element says so with a number, and a number is never a
/// count of something else — "the radius was not read" and "the radius was read and does not fit" are
/// different facts, and the first is re-askable while the second is not.
/// History: docs/decisions/adapter-core.md#topology-filter</remarks>
public static class TopologyNotes
{
    public static void Append(List<string> notes, TopologyFilter filter, TopologyReadCounts counts)
    {
        if (filter.Brief)
        {
            notes.Add("detail_brief — строка несёт ТОЛЬКО адрес и вид элемента: числа не читались, "
                + "направьте detail=full, если для выбора нужна геометрия");
        }

        if (filter.HasRegion)
        {
            notes.Add($"region_mm — вне области оставлено рёбер {counts.EdgesOutsideRegion}; "
                + $"без читаемых концов (в область не доказаны) рёбер {counts.EdgesWithoutPoints}");
        }

        if (filter.SurfaceTypes is not null)
        {
            notes.Add($"surface_types — отброшено по виду поверхности: граней {counts.FacesBySurfaceType}");
        }

        if (filter.CurveTypes is not null)
        {
            notes.Add($"curve_types — отброшено по виду кривой: рёбер {counts.EdgesByCurveType}");
        }

        if (counts.FacesRequested && counts.FacesUnread > 0)
        {
            notes.Add("faces_unread — вид поверхности не прочитан и потому не проверен: "
                + $"граней {counts.FacesUnread}");
        }

        if (filter.RadiusMinMm is not null)
        {
            notes.Add("radius_range_mm — радиус не прочитан и потому не проверен: "
                + PerKind(counts, counts.FacesWithoutRadius, counts.EdgesWithoutRadius));
            notes.Add("radius_range_mm — радиус прочитан и вне диапазона: "
                + PerKind(counts, counts.FacesRadiusOutOfRange, counts.EdgesRadiusOutOfRange));
        }

        // Only the kinds that were ASKED for are named: "граней 0 из 0" on an edges-only read says
        // nothing and reads like a measurement.
        if ((counts.FacesRequested && counts.MatchedFaces > counts.FaceRows)
            || (counts.EdgesRequested && counts.MatchedEdges > counts.EdgeRows))
        {
            var rows = new List<string>();
            if (counts.FacesRequested && counts.MatchedFaces > counts.FaceRows)
            {
                rows.Add($"граней {counts.FaceRows} из {counts.MatchedFaces}");
            }

            if (counts.EdgesRequested && counts.MatchedEdges > counts.EdgeRows)
            {
                rows.Add($"рёбер {counts.EdgeRows} из {counts.MatchedEdges}");
            }

            notes.Add($"row_limit — список НЕ ПОЛНЫЙ: {string.Join(", ", rows)} "
                + $"(предел {filter.Limit})");
        }
    }

    private static string PerKind(TopologyReadCounts counts, int faces, int edges)
    {
        var one = counts.FacesRequested ? $"граней {faces}" : string.Empty;
        var other = counts.EdgesRequested ? $"рёбер {edges}" : string.Empty;
        return counts.FacesRequested && counts.EdgesRequested ? $"{one}, {other}" : one + other;
    }
}
