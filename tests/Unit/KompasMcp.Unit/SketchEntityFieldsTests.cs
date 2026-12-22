using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Domain.Geometry;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: the published <c>sketch_entity</c> description lists, for EVERY kind, exactly the
/// fields the refusal allows — one source (<c>SketchValidation.AllowedFields</c>) feeds both.</summary>
/// <remarks>MEASURED defect: the description said only "the set depends on kind; extra fields are refused",
/// and a client sent <c>start_mm</c>+<c>end_mm</c> for a rectangle, was refused, and had to guess that a
/// rectangle takes <c>start_mm</c>/<c>center_mm</c> plus <c>width_mm</c>/<c>height_mm</c>. A description
/// written by hand next to the rule drifts from it, so this test reads both and compares them.
/// History: docs/decisions/host.md#sketch-entity-fields</remarks>
public sealed class SketchEntityFieldsTests
{
    public static TheoryData<SketchEntityKind> Kinds { get; } = new()
    {
        SketchEntityKind.Line,
        SketchEntityKind.Point,
        SketchEntityKind.Circle,
        SketchEntityKind.Arc,
        SketchEntityKind.Rectangle,
        SketchEntityKind.Polyline,
        SketchEntityKind.Spline,
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void DescriptionListsExactlyTheAllowedFields(SketchEntityKind kind)
    {
        var listed = ListedFields(kind);
        var allowed = SketchValidation.AllowedFields(kind)
            .Where(field => field != "kind")
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(allowed.OrderBy(name => name), listed.OrderBy(name => name));
    }

    /// <summary>The fields the refusal names as foreign must never be advertised for that kind.</summary>
    [Fact]
    public void AFieldOfAnotherKindIsNotAdvertised()
    {
        Assert.DoesNotContain("end_mm", ListedFields(SketchEntityKind.Rectangle));
        Assert.DoesNotContain("points_mm", ListedFields(SketchEntityKind.Rectangle));
        Assert.Contains("width_mm", ListedFields(SketchEntityKind.Rectangle));
        Assert.Contains("height_mm", ListedFields(SketchEntityKind.Rectangle));
    }

    private static HashSet<string> ListedFields(SketchEntityKind kind)
    {
        var description = Description();
        var start = description.IndexOf("Поля по видам: ", StringComparison.Ordinal);
        Assert.True(start >= 0, "описание sketch_entity не называет поля по видам");
        var list = description[(start + "Поля по видам: ".Length)..];
        var end = list.IndexOf('.');
        if (end >= 0)
        {
            list = list[..end];
        }

        foreach (var segment in list.Split("; ", StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = segment.Split(" — ", StringSplitOptions.None);
            Assert.Equal(2, parts.Length);
            if (!string.Equals(parts[0], kind.ToString().ToLowerInvariant(), StringComparison.Ordinal))
            {
                continue;
            }

            return parts[1].Split(", ", StringSplitOptions.RemoveEmptyEntries)
                .Select(field => field.Trim())
                .ToHashSet(StringComparer.Ordinal);
        }

        Assert.Fail($"вид {kind} в описании sketch_entity не назван");
        return new HashSet<string>();
    }

    private static string Description() =>
        ToolCatalog.SharedDefinitions["sketch_entity"]!.AsObject()["description"]!.GetValue<string>();
}
