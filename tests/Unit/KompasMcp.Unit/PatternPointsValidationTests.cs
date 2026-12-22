using System.Text.Json.Nodes;
using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Schema;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Input checks of the point-driven pattern: refusals before COM and the one source of
/// points.</summary>
/// <remarks>INVARIANT: every rule named by the work order is answered before the first point is created.
/// History: docs/decisions/part-ops.md#points-implemented</remarks>
public class PatternPointsValidationTests
{
    private static PatternPointsCommand Points(
        IReadOnlyList<IReadOnlyList<double>>? points = null,
        string? sketchRef = null,
        IReadOnlyList<string>? sourceRefs = null) => new()
    {
        DocumentId = "doc",
        SourceRefs = sourceRefs ?? ["feature:1"],
        PointsMm = points,
        SketchRef = sketchRef,
        ExpectedRevision = 1,
    };

    private static string CodeOf(Action action)
    {
        var refusal = Assert.Throws<KompasContractException>(action);
        return refusal.Code;
    }

    [Fact]
    public void Points_NoSources_IsInvalidArgument()
    {
        var command = Points(points: [[1, 2, 3]], sourceRefs: []);

        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => Api5Session.ValidatePatternPoints(command)));
    }

    [Fact]
    public void Points_EmptyList_IsInvalidArgument()
    {
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => Api5Session.ValidatePatternPoints(Points(points: []))));
    }

    [Fact]
    public void Points_BothSources_IsInvalidArgument()
    {
        var command = Points(points: [[1, 2, 3]], sketchRef: "sketch:1");

        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => Api5Session.ValidatePatternPoints(command)));
    }

    [Fact]
    public void Points_NeitherSource_IsInvalidArgument()
    {
        Assert.Equal(ErrorCodes.InvalidArgument,
            CodeOf(() => Api5Session.ValidatePatternPoints(Points())));
    }

    [Fact]
    public void Points_Duplicate_IsInvalidArgument()
    {
        var command = Points(points: [[1, 2, 3], [1, 2, 3]]);

        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => Api5Session.ValidatePatternPoints(command)));
    }

    [Fact]
    public void Points_NonFiniteCoordinate_IsInvalidArgument()
    {
        var command = Points(points: [[1, double.NaN, 3]]);

        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => Api5Session.ValidatePatternPoints(command)));
    }

    [Fact]
    public void Points_AboveLimit_IsInvalidArgument()
    {
        var points = Enumerable.Range(0, PatternPointLimits.MaxDrivenPoints + 1)
            .Select(index => (IReadOnlyList<double>)new double[] { index, 0, 0 })
            .ToList();
        var command = Points(points: points);

        Assert.Equal(ErrorCodes.InvalidArgument, CodeOf(() => Api5Session.ValidatePatternPoints(command)));
    }

    [Fact]
    public void SketchOnly_ValidShape_DoesNotRefuse()
    {
        Api5Session.ValidatePatternPoints(Points(sketchRef: "sketch:1"));
    }

    /// <summary>The input schema rejects a non-numeric coordinate before the adapter sees it.</summary>
    [Fact]
    public void Schema_NonNumericCoordinate_IsRejected()
    {
        var tool = ToolCatalog.All.Single(t => t.Name == "kompas_pattern_points");
        var payload = JsonNode.Parse("""
            {"document_id":"0123456789abcdef0123456789abcdef","expected_revision":1,
             "operation_id":"01234567-89ab-4def-8123-456789abcdef",
             "source_refs":["feature:1"],"points_mm":[[1,2,"x"]]}
            """);
        var violations = JsonSchemaValidator.Validate(tool.InputSchema, payload);

        Assert.Contains(violations, violation => violation.Path.Contains("points_mm", StringComparison.Ordinal));
    }

    /// <summary>The description states the measured placement rule and the two point sources without
    /// requiring the caller to open the help.</summary>
    [Fact]
    public void Description_NamesBothSourcesPlacementAndLimit()
    {
        var description = ToolCatalog.All.Single(t => t.Name == "kompas_pattern_points").Description;

        Assert.Contains("ОРИЕНТАЦИЯ КОПИЙ СОХРАНЯЕТСЯ", description, StringComparison.Ordinal);
        Assert.Contains("points_mm", description, StringComparison.Ordinal);
        Assert.Contains("sketch_ref", description, StringComparison.Ordinal);
        Assert.Contains("1000", description, StringComparison.Ordinal);
        Assert.Contains("базовая точка", description, StringComparison.Ordinal);
    }

    /// <summary>A missing hole expectation must name the unverified per-instance effect.</summary>
    [Fact]
    public void Gap_WithoutHoleFields_NamesEffectAndFields()
    {
        var gap = Api5Session.DrivenPointsGeometryGap(holeRadius: null, holeHeight: 10d, pointsRead: true);

        Assert.Contains("driven_points_geometry_not_checked", gap, StringComparison.Ordinal);
        Assert.Contains("действие каждого экземпляра на модель не проверено", gap, StringComparison.Ordinal);
        Assert.Contains("expected_hole_radius_mm", gap, StringComparison.Ordinal);
        Assert.Contains("expected_hole_height_mm", gap, StringComparison.Ordinal);
    }

    /// <summary>Hole fields present but control points unread is a separate named gap.</summary>
    [Fact]
    public void Gap_WithoutReadPoints_NamesUnreadPoints()
    {
        var gap = Api5Session.DrivenPointsGeometryGap(holeRadius: 5d, holeHeight: 10d, pointsRead: false);

        Assert.Contains("координаты управляющих точек не прочитаны", gap, StringComparison.Ordinal);
        Assert.Contains("expected_hole_radius_mm", gap, StringComparison.Ordinal);
        Assert.Contains("expected_hole_height_mm", gap, StringComparison.Ordinal);
    }

    /// <summary>A refusal after the points exist carries their count and references in text and details.</summary>
    [Fact]
    public void PostCreationFailure_NamesCreatedPointsAndRefs()
    {
        var pointRefs = new[]
        {
            new ReferenceDto
            {
                Id = "point:1",
                Kind = "point",
                DocumentId = "doc",
                Revision = 3,
            },
            new ReferenceDto
            {
                Id = "point:2",
                Kind = "point",
                DocumentId = "doc",
                Revision = 3,
            },
        };

        var (suffix, details) = Api5Session.PointPatternLeftInTree(2, pointRefs, "Массив 1");

        Assert.Contains("2", suffix, StringComparison.Ordinal);
        Assert.Contains("point:1", suffix, StringComparison.Ordinal);
        Assert.Contains("point:2", suffix, StringComparison.Ordinal);
        Assert.Equal(2, Assert.IsType<int>(details["created_points"]));
        Assert.Equal(pointRefs, Assert.IsType<ReferenceDto[]>(details["created_point_refs"]));
        Assert.True(Assert.IsType<bool>(details["created_points_left_in_tree"]));
        Assert.Equal("Массив 1", details["pattern_owner"]);
    }
}
