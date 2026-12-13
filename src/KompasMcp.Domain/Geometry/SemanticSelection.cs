using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;

namespace KompasMcp.Domain.Geometry;

/// <summary>Which kind of element a semantic selection picks.</summary>
/// <remarks>INVARIANT: the kind decides the VOCABULARY of the request, not only the filter applied: a face is
/// narrowed by the structural predicate, an edge by the topology read's dictionary.
/// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
public enum SelectionElement
{
    Face,
    Edge,
}

/// <summary>What a document's body list leaves the one-body rule to do.</summary>
public enum BodyChoice
{
    Only,
    None,
    Ambiguous,
}

/// <summary>Which document a read works on, and the body reference that named it when there is one.</summary>
/// <param name="DocumentId">The named document, or <c>null</c> when only a reference addresses the read: then
/// the document is the reference's own.</param>
public sealed record ReadTarget(string? DocumentId, string? BodyRef);

/// <summary>The edge rows a dictionary keeps, and the counts of everything it dropped.</summary>
public sealed record NarrowedEdges(IReadOnlyList<EdgeRowDto> Matched, TopologyReadCounts Counts);

/// <summary>The choices and answers of a selection by meaning — the pure half of the resolver.</summary>
/// <remarks>INVARIANT: a field outside the chosen element's vocabulary is REFUSED with the allowed list, not
/// ignored; the one-body rule chooses only when exactly one body is there; "nothing matched" answers with the
/// numbers that were read. A field accepted and ignored would reach acceptance looking like work that was done,
/// and an empty list would read like an empty model.
/// TEST: SemanticSelectionTests. History: docs/decisions/adapter-core.md#semantic-selection</remarks>
public static class SemanticSelection
{
    /// <summary>Fields both vocabularies accept: addressing, the kind itself and the row limit.</summary>
    public static readonly IReadOnlyList<string> CommonFields = new[]
    {
        "document_id", "body_ref", "element", "require_unique", "limit", "timeout_ms",
    };

    /// <summary>Fields of <c>element=face</c>: the structural predicate and nothing of the edge dictionary.</summary>
    public static readonly IReadOnlyList<string> FaceOnlyFields = new[] { "predicate" };

    /// <summary>Fields of <c>element=edge</c>: the topology read's dictionary, same names and meaning.</summary>
    public static readonly IReadOnlyList<string> EdgeOnlyFields = new[]
    {
        "curve_types", "radius_range_mm", "region_mm",
    };

    /// <summary>The whole published vocabulary of one element, in the order the refusal lists it.</summary>
    public static IReadOnlyList<string> AllowedFields(SelectionElement element) =>
        CommonFields.Concat(element == SelectionElement.Face ? FaceOnlyFields : EdgeOnlyFields).ToArray();

    /// <summary>The word of the element, as the answer and the refusals spell it.</summary>
    public static string Name(SelectionElement element) => element == SelectionElement.Face ? "face" : "edge";

    /// <summary>Read the requested element: absent means <c>face</c>, the kind the tool had before edges existed.</summary>
    public static SelectionElement ParseElement(string? element) => element switch
    {
        null or "" or "face" => SelectionElement.Face,
        "edge" => SelectionElement.Edge,
        _ => throw Invalid(
            $"element='{element}' не назван: допустимо face или edge.",
            new Dictionary<string, object?> { ["element"] = element, ["allowed"] = new[] { "face", "edge" } }),
    };

    /// <summary>Request fields that belong to the OTHER element (or to neither), so the refusal can name them.</summary>
    public static IReadOnlyList<string> ForeignFields(SelectionElement element, IEnumerable<string> given)
    {
        var allowed = AllowedFields(element);
        return given.Where(field => !allowed.Contains(field, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The edge dictionary as the topology read builds it — ONE parser, so the two tools cannot drift.</summary>
    /// <remarks>DOC: the words and their meaning are those of <c>kompas_read_topology</c>; this constructs that
    /// read's request and reuses <see cref="TopologyFilter.From"/> instead of a second vocabulary.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    public static TopologyFilter EdgeFilter(ResolveSelectionCommand command) =>
        TopologyFilter.From(new ReadTopologyCommand
        {
            DocumentId = command.DocumentId,
            BodyRef = command.BodyRef,
            Include = "edges",
            CurveTypes = command.CurveTypes,
            RadiusRangeMm = command.RadiusRangeMm,
            RegionMm = command.RegionMm,
        });

    /// <summary>What the body list allows: exactly one body is taken, none and many are refused by name.</summary>
    public static BodyChoice ChooseBody(int bodyCount) => bodyCount switch
    {
        0 => BodyChoice.None,
        1 => BodyChoice.Only,
        _ => BodyChoice.Ambiguous,
    };

    /// <summary>The edge rows the dictionary keeps, with the drops counted the way the read counts them.</summary>
    /// <param name="rows">Every edge of the body, read in full detail — so a dropped edge still carries the
    /// numbers the answer reports.</param>
    /// <remarks>INVARIANT: the tests are <see cref="TopologyFilter"/>'s OWN predicates, applied in the read's
    /// order (kind, region, radius) and each element is counted under the FIRST test that dropped it, so
    /// matched plus every drop equals the rows read — the numbers add up as they do in the read.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    public static NarrowedEdges NarrowEdges(IReadOnlyList<EdgeRowDto> rows, TopologyFilter filter)
    {
        var matched = new List<EdgeRowDto>(rows.Count);
        var byCurveType = 0;
        var outsideRegion = 0;
        var withoutPoints = 0;
        var withoutRadius = 0;
        var radiusOutOfRange = 0;

        foreach (var row in rows)
        {
            if (!filter.KeepsCurveType(row.CurveType))
            {
                byCurveType++;
                continue;
            }

            if (!filter.KeepsRegion(row.VerticesMm))
            {
                if (row.VerticesMm is null)
                {
                    withoutPoints++;
                }
                else
                {
                    outsideRegion++;
                }

                continue;
            }

            if (!filter.KeepsRadius(row.RadiusMm))
            {
                if (row.RadiusMm is null)
                {
                    withoutRadius++;
                }
                else
                {
                    radiusOutOfRange++;
                }

                continue;
            }

            matched.Add(row);
        }

        return new NarrowedEdges(matched, new TopologyReadCounts
        {
            EdgesRequested = true,
            UniqueEdgeCount = rows.Count,
            MatchedEdges = matched.Count,
            EdgeRows = matched.Count,
            EdgesByCurveType = byCurveType,
            EdgesOutsideRegion = outsideRegion,
            EdgesWithoutPoints = withoutPoints,
            EdgesWithoutRadius = withoutRadius,
            EdgesRadiusOutOfRange = radiusOutOfRange,
        });
    }

    /// <summary>Which document to read: the reference's own, or the named one when no body reference is given.</summary>
    /// <remarks>INVARIANT: both body references at once is the caller's error and is named; neither a document
    /// nor a reference leaves nothing to read, which is also named. A named document that DISAGREES with the
    /// reference is refused by the registry when the reference is resolved (STALE_REFERENCE), so this rule only
    /// chooses what to ask for.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    public static ReadTarget ReadTarget(string? documentId, string? bodyRef, string? componentRef)
    {
        var byBody = !string.IsNullOrEmpty(bodyRef);
        var byComponent = !string.IsNullOrEmpty(componentRef);
        if (byBody && byComponent)
        {
            throw Invalid(
                "Топология читается либо по body_ref, либо по component_ref — ровно одно из двух.",
                new Dictionary<string, object?> { ["has_body_ref"] = true, ["has_component_ref"] = true });
        }

        var reference = byBody ? bodyRef : byComponent ? componentRef : null;
        if (string.IsNullOrEmpty(documentId))
        {
            if (reference is null)
            {
                throw Invalid(
                    "Ни document_id, ни body_ref/component_ref не заданы: читать нечего. Назовите document_id "
                    + "(тогда тела документа читаются по правилу одного тела) или ссылку на тело.",
                    new Dictionary<string, object?>
                    {
                        ["document_id"] = null,
                        ["body_ref"] = null,
                        ["component_ref"] = null,
                    });
            }

            // The reference decides the document; the adapter resolves it and the registry refuses a reference
            // of another document when the caller named one as well.
            return new ReadTarget(null, reference);
        }

        return new ReadTarget(documentId, reference);
    }

    /// <summary>What a selection that matched nothing read — kinds, ranges and every drop, cause by cause.</summary>
    /// <remarks>INVARIANT: the ranges are observed over the READ rows, and an unread number never makes one:
    /// a range invented from nulls would claim a measurement. The notes are the reading answer's own wording.
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    public static SelectionPresentDto Present(
        TopologyReadCounts counts,
        IReadOnlyList<FaceRowDto> faces,
        IReadOnlyList<EdgeRowDto> edges,
        IReadOnlyList<string> notes) => new()
    {
        FaceCount = counts.FaceCount,
        EdgeCount = counts.UniqueEdgeCount,
        FacesBySurfaceType = Tally(faces.Select(row => row.SurfaceType)),
        EdgesByCurveType = Tally(edges.Select(row => row.CurveType)),
        AreaRangeMm2 = Range(faces.Select(row => row.AreaMm2)),
        RadiusRangeMm = Range(faces.Select(row => row.RadiusMm).Concat(edges.Select(row => row.RadiusMm))),
        Dropped = new SelectionDroppedDto
        {
            FacesUnread = counts.FacesUnread,
            FacesBySurfaceType = counts.FacesBySurfaceType,
            FacesWithoutRadius = counts.FacesWithoutRadius,
            FacesRadiusOutOfRange = counts.FacesRadiusOutOfRange,
            EdgesByCurveType = counts.EdgesByCurveType,
            EdgesOutsideRegion = counts.EdgesOutsideRegion,
            EdgesWithoutPoints = counts.EdgesWithoutPoints,
            EdgesWithoutRadius = counts.EdgesWithoutRadius,
            EdgesRadiusOutOfRange = counts.EdgesRadiusOutOfRange,
        },
        Notes = notes.ToArray(),
    };

    private static IReadOnlyDictionary<string, int> Tally(IEnumerable<string> kinds) =>
        kinds.GroupBy(kind => kind, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    private static IReadOnlyList<double>? Range(IEnumerable<double?> values)
    {
        var read = values.Where(value => value is { }).Select(value => value!.Value).ToArray();
        return read.Length == 0 ? null : new[] { read.Min(), read.Max() };
    }

    private static KompasContractException Invalid(
        string message, IReadOnlyDictionary<string, object?>? details = null) =>
        new(ErrorCodes.InvalidArgument, message, RetryPolicy.Never, details: details);
}
