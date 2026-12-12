using System.Text.RegularExpressions;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>What the notes of a narrowed topology read account for: every dropped element, by cause.</summary>
/// <remarks>INVARIANT under test: matched plus every number the notes give equals the composition of the
/// kind. The numbers are parsed back out of the published TEXT, because that text is what a client adds up;
/// a count kept only in code would pass while the reply still read wrong.
/// History: docs/decisions/adapter-core.md#topology-filter</remarks>
public class TopologyNotesTests
{
    private static ReadTopologyCommand Command(
        string include,
        string? detail = null,
        IReadOnlyList<string>? curveTypes = null,
        IReadOnlyList<string>? surfaceTypes = null,
        BoundingBoxDto? region = null,
        IReadOnlyList<double>? radius = null,
        int? limit = null) => new()
    {
        DocumentId = "00000000000000000000000000000000",
        BodyRef = "body:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
        Include = include,
        Detail = detail,
        CurveTypes = curveTypes,
        SurfaceTypes = surfaceTypes,
        RegionMm = region,
        RadiusRangeMm = radius,
        Limit = limit,
    };

    /// <summary>The number written after one kind's word ("граней"/"рёбер") in one note.</summary>
    private static int Kinds(string note, string kind) =>
        Regex.Matches(note, kind + @" (\d+)").Sum(m => int.Parse(m.Groups[1].Value));

    /// <summary>Every number the notes give for one kind under one cause.</summary>
    private static int Dropped(IEnumerable<string> notes, string cause, string kind) =>
        notes.Where(n => n.StartsWith(cause, StringComparison.Ordinal)).Sum(n => Kinds(n, kind));

    private static List<string> NotesOf(TopologyFilter filter, TopologyReadCounts counts)
    {
        var notes = new List<string>();
        TopologyNotes.Append(notes, filter, counts);
        return notes;
    }

    [Fact]
    public void BriefRadiusRead_AccountsForTheCylinderThatWasReadAndDidNotFit()
    {
        // The case a client acceptance found: a cylinder radius was READ and lay outside the range, so it
        // was counted nowhere. Planes have no radius to check, cylinders may still be unread.
        var filter = TopologyFilter.From(Command("both", detail: "brief", radius: new[] { 4.9, 5.1 }));
        var counts = new TopologyReadCounts
        {
            FacesRequested = true,
            EdgesRequested = true,
            FaceCount = 8,
            UniqueEdgeCount = 16,
            MatchedFaces = 1,
            FaceRows = 1,
            MatchedEdges = 4,
            EdgeRows = 4,
            FacesWithoutRadius = 5,
            FacesRadiusOutOfRange = 2,
            EdgesWithoutRadius = 6,
            EdgesRadiusOutOfRange = 6,
        };

        var notes = NotesOf(filter, counts);
        var unread = notes.Single(n => n.StartsWith("radius_range_mm", StringComparison.Ordinal)
                                      && n.Contains("не прочитан", StringComparison.Ordinal));
        var outside = notes.Single(n => n.StartsWith("radius_range_mm", StringComparison.Ordinal)
                                       && n.Contains("вне диапазона", StringComparison.Ordinal));

        Assert.Equal(5, Kinds(unread, "граней"));
        Assert.Equal(2, Kinds(outside, "граней"));
        Assert.Equal(6, Kinds(unread, "рёбер"));
        Assert.Equal(6, Kinds(outside, "рёбер"));
        Assert.Equal(counts.FaceCount, counts.MatchedFaces + Dropped(notes, "radius_range_mm", "граней"));
        Assert.Equal(counts.UniqueEdgeCount,
            counts.MatchedEdges + Dropped(notes, "radius_range_mm", "рёбер"));
    }

    [Fact]
    public void EveryCauseThatDropsAFaceHasItsOwnNumber()
    {
        var filter = TopologyFilter.From(Command(
            "faces", surfaceTypes: new[] { "cylinder" }, radius: new[] { 4.9, 5.1 }));
        var counts = new TopologyReadCounts
        {
            FacesRequested = true,
            FaceCount = 6,
            MatchedFaces = 1,
            FaceRows = 1,
            FacesBySurfaceType = 2,
            FacesUnread = 1,
            FacesWithoutRadius = 1,
            FacesRadiusOutOfRange = 1,
        };

        var notes = NotesOf(filter, counts);

        Assert.Equal(2, Dropped(notes, "surface_types", "граней"));
        Assert.Equal(1, Dropped(notes, "faces_unread", "граней"));
        Assert.Equal(counts.FaceCount,
            counts.MatchedFaces
            + Dropped(notes, "surface_types", "граней")
            + Dropped(notes, "faces_unread", "граней")
            + Dropped(notes, "radius_range_mm", "граней"));
        // Only the kinds that were asked for are named: a number for edges would read as a measurement.
        Assert.DoesNotContain(notes, n => n.StartsWith("radius_range_mm", StringComparison.Ordinal)
                                         && n.Contains("рёбер", StringComparison.Ordinal));
        Assert.DoesNotContain(notes, n => n.StartsWith("curve_types", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryCauseThatDropsAnEdgeHasItsOwnNumber()
    {
        var filter = TopologyFilter.From(Command(
            "edges",
            curveTypes: new[] { "circle" },
            region: new BoundingBoxDto(new double[] { 0, 0, 0 }, new double[] { 1, 1, 1 }),
            radius: new[] { 4.9, 5.1 },
            limit: 2));
        var counts = new TopologyReadCounts
        {
            EdgesRequested = true,
            UniqueEdgeCount = 10,
            MatchedEdges = 3,
            EdgeRows = 2,
            EdgesByCurveType = 4,
            EdgesOutsideRegion = 1,
            EdgesWithoutPoints = 1,
            EdgesWithoutRadius = 0,
            EdgesRadiusOutOfRange = 1,
        };

        var notes = NotesOf(filter, counts);

        Assert.Equal(4, Dropped(notes, "curve_types", "рёбер"));
        Assert.Equal(2, Dropped(notes, "region_mm", "рёбер"));
        Assert.Equal(counts.UniqueEdgeCount,
            counts.MatchedEdges
            + Dropped(notes, "curve_types", "рёбер")
            + Dropped(notes, "region_mm", "рёбер")
            + Dropped(notes, "radius_range_mm", "рёбер"));
        // The row limit is not a drop: it names the rows sent out of the elements that matched.
        Assert.Contains(notes, n => n.StartsWith("row_limit", StringComparison.Ordinal)
                                   && n.Contains("рёбер 2 из 3", StringComparison.Ordinal));
        Assert.DoesNotContain(notes, n => n.StartsWith("radius_range_mm", StringComparison.Ordinal)
                                         && n.Contains("граней", StringComparison.Ordinal));
    }
}
