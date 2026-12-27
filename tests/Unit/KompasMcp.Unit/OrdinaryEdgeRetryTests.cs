using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The shared retry for ordinary fillet and both chamfer routes.</summary>
/// <remarks>History: docs/decisions/adapter-features.md#ordinary-ops-rebuild-stage</remarks>
public class OrdinaryEdgeRetryTests
{
    private static readonly string[] FilletCodes =
        [FeatureErrorRule.DetailCode, "fillet_on_other_edge"];

    private static readonly string[] ChamferCodes =
        [FeatureErrorRule.DetailCode, "chamfer_on_other_edge"];

    private static Dictionary<string, object?> Edge(
        string reference,
        double x0,
        double x1,
        bool straight = true) => new()
    {
        ["edge_ref"] = reference,
        ["start_mm"] = new[] { x0, 0d, 0d },
        ["end_mm"] = new[] { x1, 0d, 0d },
        ["straight"] = straight,
    };

    private static Dictionary<string, object?> Snapshot(params object?[] edges) => new()
    {
        ["feature_ref"] = "feature:1",
        ["volume_before_mm3"] = 1000d,
        ["face_count_before"] = 6,
        ["bodies_before"] = 1,
        ["requested_edges"] = edges.ToList(),
    };

    private static KompasContractException Refusal(
        string code,
        object? snapshot,
        string? featureRef = "feature:1")
    {
        var details = new Dictionary<string, object?> { ["code"] = code };
        if (featureRef is not null)
        {
            details["feature_ref"] = featureRef;
        }

        if (snapshot is not null)
        {
            details["failure_snapshot"] = snapshot;
        }

        return new KompasContractException(
            ErrorCodes.GeometryFailed, "отказ", RetryPolicy.ReacquireContext, details: details);
    }

    [Fact]
    public void Retry_PlanAcceptsOnlyTheAllowedCodes()
    {
        Assert.True(Api5Session.TryReadEdgeRetryPlan(
            Refusal("feature_error", Snapshot(Edge("edge:a", 0, 10))), FilletCodes, 1, out var fillet));
        Assert.NotNull(fillet);
        Assert.Equal("feature:1", fillet.FeatureRef);
        Assert.Equal(1000d, fillet.VolumeBefore);
        Assert.Equal(6, fillet.FaceCountBefore);
        Assert.Equal(1, fillet.BodiesBefore);
        Assert.Equal("edge:a", Assert.Single(fillet.Edges).Reference);

        Assert.True(Api5Session.TryReadEdgeRetryPlan(
            Refusal("fillet_on_other_edge", Snapshot(Edge("edge:a", 0, 10))), FilletCodes, 1, out _));
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("fillet_not_applied", Snapshot(Edge("edge:a", 0, 10))), FilletCodes, 1, out _));
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("fillet_on_other_edge", Snapshot(Edge("edge:a", 0, 10))), ChamferCodes, 1, out _));
        Assert.True(Api5Session.TryReadEdgeRetryPlan(
            Refusal("feature_error", Snapshot(Edge("edge:a", 0, 10))), ChamferCodes, 1, out _));
        Assert.True(Api5Session.TryReadEdgeRetryPlan(
            Refusal("chamfer_on_other_edge", Snapshot(Edge("edge:a", 0, 10))), ChamferCodes, 1, out _));
    }

    [Fact]
    public void Retry_PlanNeedsTheFeatureReferenceAndCompleteSnapshot()
    {
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("feature_error", Snapshot(Edge("edge:a", 0, 10)), featureRef: null),
            FilletCodes, 1, out _));
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("feature_error", snapshot: null), FilletCodes, 1, out _));
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("feature_error", Snapshot()), FilletCodes, 0, out _));
    }

    [Fact]
    public void Retry_CurvedOrUnreadEdgeIsNotEligible()
    {
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("fillet_on_other_edge", Snapshot(Edge("edge:a", 0, 10, straight: false))),
            FilletCodes, 1, out _));

        var unread = new Dictionary<string, object?>
        {
            ["edge_ref"] = "edge:a",
            ["start_mm"] = null,
            ["end_mm"] = new[] { 10d, 0d, 0d },
            ["straight"] = true,
        };
        Assert.False(Api5Session.TryReadEdgeRetryPlan(
            Refusal("fillet_on_other_edge", Snapshot(unread)), FilletCodes, 1, out _));
    }

    [Fact]
    public void Retry_MultipleEdgesKeepOrderAndRejectAmbiguity()
    {
        Assert.True(Api5Session.TryReadEdgeRetryPlan(
            Refusal("feature_error", Snapshot(Edge("edge:a", 0, 10), Edge("edge:b", 20, 30))),
            FilletCodes, 2, out var plan));
        Assert.NotNull(plan);
        Assert.Equal(["edge:a", "edge:b"], plan.Edges.Select(edge => edge.Reference).ToArray());

        var left = new Api5Session.EdgeSegment([0d, 0d, 0d], [10d, 0d, 0d]);
        var right = new Api5Session.EdgeSegment([20d, 0d, 0d], [30d, 0d, 0d]);
        var matching = Api5Session.MatchUniqueEdges([left, right], [right, left]);
        Assert.NotNull(matching);
        Assert.Equal([1, 0], matching);
        Assert.Null(Api5Session.MatchUniqueEdges([left, new Api5Session.EdgeSegment(
            [0d, 0d, 0d], [10d, 0d, 0d])], [left]));
        Assert.Null(Api5Session.MatchUniqueEdges([left], [right]));
    }

    [Fact]
    public void Retry_RestorationMustMatchVolumeFacesBodiesAndTree()
    {
        Assert.True(Api5Session.IsRestorationProven(true, true, 1000d, 1000d, 6, 6, 1, 1));
        Assert.False(Api5Session.IsRestorationProven(false, true, 1000d, 1000d, 6, 6, 1, 1));
        Assert.False(Api5Session.IsRestorationProven(true, false, 1000d, 1000d, 6, 6, 1, 1));
        Assert.False(Api5Session.IsRestorationProven(true, true, 2000d, 1000d, 6, 6, 1, 1));
        Assert.False(Api5Session.IsRestorationProven(true, true, 1000d, 1000d, 7, 6, 1, 1));
        Assert.False(Api5Session.IsRestorationProven(true, true, 1000d, 1000d, 6, 6, 2, 1));
    }

    [Fact]
    public void Retry_SecondFailureKeepsBothAttemptsAndItsOwnSnapshot()
    {
        var second = Refusal("feature_error", Snapshot(Edge("edge:b", 0, 10)));
        var combined = Api5Session.WithSecondAttemptFailure(second, "fillet_on_other_edge", "первая");

        Assert.Equal(2, combined.Details!["attempts"]);
        var first = (Dictionary<string, object?>)combined.Details["first_attempt"]!;
        Assert.Equal("fillet_on_other_edge", first["code"]);
        Assert.Contains("Попыток было две", combined.Message, StringComparison.Ordinal);
        var snapshot = (Dictionary<string, object?>)combined.Details["failure_snapshot"]!;
        Assert.Equal("feature:1", snapshot["feature_ref"]);
        Assert.Equal(2, snapshot["attempts"]);
    }

    [Fact]
    public void Retry_ChamferRefusalTextNamesTheChamfer()
    {
        var first = Refusal("chamfer_on_other_edge", Snapshot(Edge("edge:a", 0, 10)));
        var refusal = Api5Session.RetryNotRestored(
            first, "Фаска", "chamfer_retry_not_restored", "объём 1000→500");

        Assert.Contains("Фаска", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Скругление", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("chamfer_retry_not_restored", refusal.Details!["code"]);

        var warning = Api5Session.EdgeRetryWarning(
            "chamfer_retry", "chamfer_on_other_edge", "первая", "построено");
        Assert.StartsWith("chamfer_retry:", warning, StringComparison.Ordinal);
        Assert.Contains("две", warning, StringComparison.Ordinal);
    }
}
