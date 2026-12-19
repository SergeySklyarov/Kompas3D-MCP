using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The pure choices behind a selection by meaning: which body, which document, which vocabulary, and
/// what "nothing matched" answers with.</summary>
/// <remarks>Every rule here is a function of the request and of numbers the read produced, so each branch is
/// exercised without a CAD session. The rows are the ones a real body answers: a pad's plane, a cylinder and
/// three edges of different kinds.
/// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
public class SemanticSelectionTests
{
    private static string CodeOf(Action action) =>
        Assert.Throws<KompasContractException>(action).Code;

    private static ResolveSelectionCommand EdgeCommand(
        string? documentId = "00000000000000000000000000000000",
        string? bodyRef = "body:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
        IReadOnlyList<string>? curveTypes = null,
        IReadOnlyList<double>? radius = null,
        BoundingBoxDto? region = null,
        int limit = 100) => new()
    {
        DocumentId = documentId,
        BodyRef = bodyRef,
        Element = "edge",
        CurveTypes = curveTypes,
        RadiusRangeMm = radius,
        RegionMm = region,
        Limit = limit,
    };

    private static FaceRowDto Face(string surface, double? area, double? radius = null) => new()
    {
        FaceRef = "face:" + surface + area,
        SurfaceType = surface,
        AreaMm2 = area,
        RadiusMm = radius,
    };

    private static EdgeRowDto Edge(string curve, double? radius = null, string? reference = null) => new()
    {
        EdgeRef = reference ?? "edge:" + curve + radius,
        CurveType = curve,
        LengthMm = 10,
        RadiusMm = radius,
        VerticesMm = new[] { new double[] { 0, 0, 0 }, new double[] { 10, 0, 0 } },
    };

    // ── the one-body rule ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void OneBodyRule_TakesTheOnlyBody_AndNamesZeroAndMany()
    {
        Assert.Equal(BodyChoice.None, SemanticSelection.ChooseBody(0));
        Assert.Equal(BodyChoice.Only, SemanticSelection.ChooseBody(1));
        Assert.Equal(BodyChoice.Ambiguous, SemanticSelection.ChooseBody(2));
        Assert.Equal(BodyChoice.Ambiguous, SemanticSelection.ChooseBody(7));
    }

    // ── the document a reference addresses ────────────────────────────────────────────────────────

    [Fact]
    public void ReadTarget_WithoutADocument_IsTheReferenceOwn()
    {
        var byBody = SemanticSelection.ReadTarget(null, "body:ABC", null);
        Assert.Null(byBody.DocumentId);
        Assert.Equal("body:ABC", byBody.BodyRef);

        var byComponent = SemanticSelection.ReadTarget(null, null, "component:ABC");
        Assert.Null(byComponent.DocumentId);
        Assert.Equal("component:ABC", byComponent.BodyRef);
    }

    [Fact]
    public void ReadTarget_KeepsTheNamedDocument_AndItsReference()
    {
        var target = SemanticSelection.ReadTarget("0123456789abcdef0123456789abcdef", "body:ABC", null);

        Assert.Equal("0123456789abcdef0123456789abcdef", target.DocumentId);
        Assert.Equal("body:ABC", target.BodyRef);
    }

    [Fact]
    public void ReadTarget_RefusesTwoReferences_AndRefusesNothingToRead()
    {
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => SemanticSelection.ReadTarget(null, "body:ABC", "component:ABC")));
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => SemanticSelection.ReadTarget("0123456789abcdef0123456789abcdef", "body:ABC", "component:ABC")));

        // Neither a document nor a reference leaves nothing to read: never "the only open document".
        var nothing = Assert.Throws<KompasContractException>(
            () => SemanticSelection.ReadTarget(null, null, null));
        Assert.Equal(ErrorCodes.InvalidArgument, nothing.Code);
        Assert.Contains("document_id", nothing.Message, StringComparison.Ordinal);
    }

    // ── the vocabulary of the chosen element ──────────────────────────────────────────────────────

    [Fact]
    public void Element_DefaultsToFace_AndRefusesAnUnnamedWord()
    {
        Assert.Equal(SelectionElement.Face, SemanticSelection.ParseElement(null));
        Assert.Equal(SelectionElement.Face, SemanticSelection.ParseElement(string.Empty));
        Assert.Equal(SelectionElement.Face, SemanticSelection.ParseElement("face"));
        Assert.Equal(SelectionElement.Edge, SemanticSelection.ParseElement("edge"));
        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => SemanticSelection.ParseElement("solid")));
    }

    [Fact]
    public void Vocabulary_IsTheElementsOwn_AndNamesEveryAllowedField()
    {
        var face = SemanticSelection.AllowedFields(SelectionElement.Face);
        var edge = SemanticSelection.AllowedFields(SelectionElement.Edge);

        Assert.Contains("predicate", face);
        Assert.DoesNotContain("curve_types", face);
        Assert.DoesNotContain("region_mm", face);
        Assert.DoesNotContain("radius_range_mm", face);

        Assert.Contains("curve_types", edge);
        Assert.Contains("radius_range_mm", edge);
        Assert.Contains("region_mm", edge);
        Assert.DoesNotContain("predicate", edge);

        // Addressing and the row limit belong to both: they are not a vocabulary of their own.
        Assert.All(SemanticSelection.CommonFields, field => Assert.Contains(field, face));
        Assert.All(SemanticSelection.CommonFields, field => Assert.Contains(field, edge));

        Assert.Equal(new[] { "normal_mm" },
            SemanticSelection.ForeignFields(SelectionElement.Edge, new[] { "body_ref", "curve_types", "normal_mm" }));
        Assert.Empty(SemanticSelection.ForeignFields(SelectionElement.Edge, edge));
    }

    /// <summary>INVARIANT: the published schema declares exactly the union of the two vocabularies, so the
    /// check that names the allowed fields and the schema a client reads cannot drift apart.</summary>
    [Fact]
    public void PublishedSchema_DeclaresExactlyTheTwoVocabularies()
    {
        var tool = ToolCatalog.All.Single(t => t.Name == "kompas_resolve_selection");
        var properties = (JsonObject)tool.InputSchema["properties"]!;
        var declared = properties.Select(pair => pair.Key).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        var vocabulary = SemanticSelection.AllowedFields(SelectionElement.Face)
            .Concat(SemanticSelection.EdgeOnlyFields)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(vocabulary, declared);
    }

    // ── the edge dictionary is the reading one ────────────────────────────────────────────────────

    [Fact]
    public void EdgeFilter_IsTheReadingDictionary_WithItsOwnRefusals()
    {
        var filter = SemanticSelection.EdgeFilter(EdgeCommand(curveTypes: new[] { "circle" }, radius: new[] { 4.0, 6.0 }));

        Assert.True(filter.Narrows);
        Assert.True(filter.KeepsCurveType("circle"));
        Assert.False(filter.KeepsCurveType("line"));
        Assert.True(filter.KeepsRadius(5.0));
        Assert.False(filter.KeepsRadius(9.0));

        // The words and bounds are the read's: an unnamed kind and an inverted range are refused with the
        // SAME code the read refuses them with.
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => SemanticSelection.EdgeFilter(EdgeCommand(curveTypes: new[] { "spline" }))));
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => SemanticSelection.EdgeFilter(EdgeCommand(radius: new[] { 6.0, 4.0 }))));
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => SemanticSelection.EdgeFilter(EdgeCommand(radius: new[] { 4.0 }))));
    }

    [Fact]
    public void RadiusFilter_UsesArcRadius_CountsAnUnreadArc_AndKeepsCircleBehaviour()
    {
        var rows = new[]
        {
            Edge("arc", 5.0, "edge:arc-read"),
            Edge("arc", null, "edge:arc-unread"),
            Edge("circle", 5.0, "edge:circle-read"),
            Edge("circle", null, "edge:circle-unread"),
        };
        var filter = SemanticSelection.EdgeFilter(EdgeCommand(
            curveTypes: new[] { "arc", "circle" }, radius: new[] { 4.0, 6.0 }));

        var narrowed = SemanticSelection.NarrowEdges(rows, filter);

        Assert.Equal(new[] { "edge:arc-read", "edge:circle-read" },
            narrowed.Matched.Select(row => row.EdgeRef));
        Assert.Equal(2, narrowed.Counts.EdgesWithoutRadius);
        var notes = new List<string>();
        TopologyNotes.Append(notes, filter, narrowed.Counts);
        Assert.Contains(notes, note => note.Contains("радиус не прочитан", StringComparison.Ordinal)
            && note.Contains("рёбер 2", StringComparison.Ordinal));
    }

    [Fact]
    public void NarrowEdges_KeepsWhatTheDictionaryKeeps_AndCountsEveryDropOnce()
    {
        var rows = new[]
        {
            Edge("line", reference: "edge:line"),
            Edge("line", reference: "edge:second-line"),
            Edge("arc", 5.0, "edge:arc-inside"),
            Edge("circle", 2.0, "edge:circle-small"),
            Edge("circle", null, "edge:circle-unread"),
            Edge("arc", 5.0, "edge:far") with
            {
                VerticesMm = new[] { new double[] { 100, 0, 0 }, new double[] { 110, 0, 0 } },
            },
            Edge("arc", 5.0, "edge:pointless") with { VerticesMm = null },
        };

        var narrowed = SemanticSelection.NarrowEdges(
            rows,
            SemanticSelection.EdgeFilter(EdgeCommand(
                curveTypes: new[] { "arc", "circle" },
                radius: new[] { 4.0, 6.0 },
                region: new BoundingBoxDto(new double[] { -1, -1, -1 }, new double[] { 20, 20, 20 }))));

        // Only the arc of R5 is both inside the area and inside the radius range.
        Assert.Equal(new[] { "edge:arc-inside" }, narrowed.Matched.Select(row => row.EdgeRef));
        var counts = narrowed.Counts;
        Assert.Equal(rows.Length, counts.UniqueEdgeCount);
        Assert.Equal(1, counts.MatchedEdges);
        Assert.Equal(2, counts.EdgesByCurveType);
        Assert.Equal(1, counts.EdgesOutsideRegion);
        Assert.Equal(1, counts.EdgesWithoutPoints);
        Assert.Equal(1, counts.EdgesWithoutRadius);
        Assert.Equal(1, counts.EdgesRadiusOutOfRange);

        // INVARIANT: matched plus every drop is the composition - the numbers add up.
        Assert.Equal(counts.UniqueEdgeCount, counts.MatchedEdges + counts.EdgesDropped);
    }

    // ── what "nothing matched" answers with ───────────────────────────────────────────────────────

    [Fact]
    public void Present_NamesTheRead_TheKinds_TheRanges_AndWhatWasDropped()
    {
        var counts = new TopologyReadCounts
        {
            FacesRequested = true,
            FaceCount = 3,
            UniqueEdgeCount = 4,
            MatchedFaces = 0,
            FacesWithoutRadius = 1,
            EdgesByCurveType = 2,
            EdgesWithoutPoints = 1,
        };

        var present = SemanticSelection.Present(
            counts,
            new[] { Face("plane", 120.5), Face("cylinder", 80.0, 4.0), Face("plane", null) },
            new[] { Edge("line"), Edge("arc", 4.0), Edge("circle", 6.0) },
            new[] { "curve_types — отброшено по виду кривой: рёбер 2" });

        Assert.Equal(3, present.FaceCount);
        Assert.Equal(4, present.EdgeCount);
        Assert.Equal(2, present.FacesBySurfaceType["plane"]);
        Assert.Equal(1, present.FacesBySurfaceType["cylinder"]);
        Assert.Equal(1, present.EdgesByCurveType["circle"]);
        Assert.Equal(2, present.EdgesByCurveType["line"] + present.EdgesByCurveType["arc"]);

        // The ranges are over the READ numbers only: the face without an area neither invents one nor hides
        // the range of the two that were read.
        Assert.Equal(new[] { 80.0, 120.5 }, present.AreaRangeMm2);
        Assert.Equal(new[] { 4.0, 6.0 }, present.RadiusRangeMm);

        Assert.Equal(1, present.Dropped.FacesWithoutRadius);
        Assert.Equal(2, present.Dropped.EdgesByCurveType);
        Assert.Equal(1, present.Dropped.EdgesWithoutPoints);
        Assert.Equal(0, present.Dropped.FacesUnread);

        // The notes travel verbatim: the selection's "nothing matched" is worded like the read.
        Assert.Equal(new[] { "curve_types — отброшено по виду кривой: рёбер 2" }, present.Notes);
    }

    [Fact]
    public void Present_WithNoReadNumbers_ClaimsNoRange()
    {
        var present = SemanticSelection.Present(
            new TopologyReadCounts { FacesRequested = true, FaceCount = 0 },
            Array.Empty<FaceRowDto>(),
            Array.Empty<EdgeRowDto>(),
            Array.Empty<string>());

        Assert.Null(present.AreaRangeMm2);
        Assert.Null(present.RadiusRangeMm);
        Assert.Empty(present.FacesBySurfaceType);
    }
}
