using System.Text.Json.Nodes;
using KompasMcp.Domain.Schema;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The name matcher only suggests equal-best names within the measured distance.</summary>
/// <remarks>TEST: every rule the implementation relies on is checked against the published vocabulary.
/// History: docs/decisions/contracts.md#did-you-mean</remarks>
public class ArgumentSuggestionTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KompasMcp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException(
            "KompasMcp.sln не найден выше " + AppContext.BaseDirectory);
    }

    [Fact]
    public void TranspositionSuggestsTheIntendedField()
    {
        Assert.Equal(new[] { "depth_mm" },
            ArgumentSuggestion.Suggest("depht_mm", new[] { "depth_mm", "width_mm" }));
    }

    [Fact]
    public void MissingUnitSuffixSuggestsTheField()
    {
        Assert.Equal(new[] { "angle_deg" },
            ArgumentSuggestion.Suggest("angle", new[] { "angle_deg", "scale" }));
    }

    [Fact]
    public void TwoUnitVariantsTieAndAreBothNamed()
    {
        Assert.Equal(new[] { "value_deg", "value_mm" },
            ArgumentSuggestion.Suggest("value", new[] { "value_mm", "value_deg" }));
    }

    [Fact]
    public void SimplePluralSuggestsTheSingularField()
    {
        Assert.Equal(new[] { "edge_refs" },
            ArgumentSuggestion.Suggest("edge_ref", new[] { "edge_refs" }));
    }

    [Fact]
    public void ThresholdZeroRefusesOneEdit()
    {
        Assert.Empty(ArgumentSuggestion.Suggest("depht_mm", new[] { "depth_mm" }, threshold: 0d));
        Assert.Equal(new[] { "depth_mm" },
            ArgumentSuggestion.Suggest("depht_mm", new[] { "depth_mm" }, threshold: 1d));
    }

    [Fact]
    public void ThresholdTwoDoesNotWidenTheBestTie()
    {
        Assert.Empty(ArgumentSuggestion.Suggest("zzzz", new[] { "depth_mm" }, threshold: 2d));
    }

    [Fact]
    public void DistantNameGetsNoSuggestion()
    {
        Assert.Empty(ArgumentSuggestion.Suggest("zzzz", new[] { "depth_mm" }));
    }

    [Fact]
    public void NoMoreThanThreeCandidatesAreNamed()
    {
        var suggestions = ArgumentSuggestion.Suggest(
            "value", new[] { "value_mm", "value_deg", "value_mm2", "value_mm3" });

        Assert.Equal(3, suggestions.Count);
        Assert.Equal(new[] { "value_deg", "value_mm", "value_mm2" }, suggestions);
    }

    [Fact]
    public void EffectiveDistanceFoldsTheUnitAndSimplePlural()
    {
        Assert.Equal(1d, ArgumentSuggestion.EffectiveDistance("depht_mm", "depth_mm"));
        Assert.Equal(0d, ArgumentSuggestion.EffectiveDistance("angle", "angle_deg"));
        Assert.Equal(0d, ArgumentSuggestion.EffectiveDistance("edge_ref", "edge_refs"));
    }

    [Fact]
    public void DangerousEnumRowsExistInPublishedSchemas()
    {
        Assert.Equal(11, ArgumentSuggestion.DangerousEnums.Count);
        foreach (var row in ArgumentSuggestion.DangerousEnums)
        {
            var path = Path.Combine(RepoRoot, "schemas", row.Tool + ".json");
            var schema = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var field = schema["properties"]![row.Field]!.AsObject();
            var values = field["enum"]!.AsArray()
                .Select(node => node!.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal);

            Assert.All(row.Values, value => Assert.Contains(value, values));
        }
    }
}
