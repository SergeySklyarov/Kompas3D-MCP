using System.Text.Json;
using System.Text.Json.Nodes;
using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Schema;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Agreement between the PUBLISHED mirror-plane schema and the form rule the adapter applies.</summary>
/// <remarks>TEST: "published schema → schema-valid JSON → DTO → form verdict" for every accepted form, plus
/// the rejected forms. HISTORY: the tool referenced <c>cut_plane</c>, so <c>plane_ref</c>, <c>point_mm</c>
/// and <c>normal_mm</c> never reached the command, while the adapter-supported <c>base</c> was banned.
/// History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
public sealed class PatternMirrorPlaneContractTests
{
    private static JsonObject MirrorPlaneSchema() =>
        (JsonObject)ToolCatalog.SharedDefinitions["pattern_mirror_plane"]!.DeepClone();

    private static JsonObject MirrorPlaneRoot()
    {
        var root = MirrorPlaneSchema();
        root["$defs"] = ToolCatalog.SharedDefinitions.DeepClone();
        return root;
    }

    private static PatternMirrorPlaneDto Deserialize(JsonObject payload) =>
        JsonSerializer.Deserialize<PatternMirrorPlaneDto>(payload.ToJsonString(), KompJson.Options)
        ?? throw new InvalidOperationException("payload плоскости зеркала не разобран как PatternMirrorPlaneDto");

    [Fact]
    public void MirrorTool_UsesItsOwnPlaneDefinition_NotTheCutPlane()
    {
        var tool = ToolCatalog.All.Single(t => t.Name == "kompas_pattern_mirror");
        var properties = (JsonObject)tool.InputSchema["properties"]!;
        var plane = (JsonObject)properties["plane"]!;
        Assert.Equal("#/$defs/pattern_mirror_plane", plane["$ref"]?.GetValue<string>());
    }

    [Fact]
    public void SchemaPublishesExactlyTheFieldsOfTheMirrorPlaneDto()
    {
        var schema = MirrorPlaneSchema();
        var properties = (JsonObject)schema["properties"]!;
        var names = properties.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            new[] { "base", "normal_mm", "offset_mm", "plane_ref", "point_mm" },
            names);
        Assert.False(schema["additionalProperties"]?.GetValue<bool>() ?? true);
    }

    [Fact]
    public void EveryAcceptedForm_IsValidUnderTheSchema_AndAppliesAsOk()
    {
        var cases = new (string Name, JsonObject Payload)[]
        {
            ("base", new JsonObject
            {
                ["base"] = "xz",
                ["offset_mm"] = 5.0,
            }),
            ("base without offset", new JsonObject { ["base"] = "xy" }),
            ("base null with reference", new JsonObject
            {
                ["base"] = null,
                ["plane_ref"] = "plane:1",
            }),
            ("plane_ref", new JsonObject { ["plane_ref"] = "plane:1" }),
            ("face_ref", new JsonObject { ["plane_ref"] = "face:2" }),
            ("point + normal", new JsonObject
            {
                ["point_mm"] = new JsonArray(0, 0, 10),
                ["normal_mm"] = new JsonArray(0, 0, 1),
            }),
        };

        foreach (var (name, payload) in cases)
        {
            var violations = JsonSchemaValidator.Validate(MirrorPlaneRoot(), payload).ToArray();
            Assert.True(violations.Length == 0,
                $"{name}: собственная схема отвергла форму: "
                + string.Join("; ", violations.Select(v => $"{v.Path} {v.Keyword} {v.Message}")));
            Assert.Equal(PatternMirrorPlaneFormVerdict.Ok, PatternMirrorPlaneForm.Validate(Deserialize(payload)));
        }
    }

    [Fact]
    public void EveryRejectedForm_IsNamedByTheFormRule()
    {
        var cases = new (string Name, JsonObject Payload, PatternMirrorPlaneFormVerdict Want)[]
        {
            ("no form", new JsonObject(), PatternMirrorPlaneFormVerdict.NoForm),
            ("base + plane_ref", new JsonObject
            {
                ["base"] = "xy",
                ["plane_ref"] = "plane:1",
            }, PatternMirrorPlaneFormVerdict.MoreThanOneForm),
            ("base + point", new JsonObject
            {
                ["base"] = "xy",
                ["point_mm"] = new JsonArray(0, 0, 0),
                ["normal_mm"] = new JsonArray(0, 0, 1),
            }, PatternMirrorPlaneFormVerdict.MoreThanOneForm),
            ("plane_ref + point", new JsonObject
            {
                ["plane_ref"] = "plane:1",
                ["point_mm"] = new JsonArray(0, 0, 0),
                ["normal_mm"] = new JsonArray(0, 0, 1),
            }, PatternMirrorPlaneFormVerdict.MoreThanOneForm),
            ("offset without base", new JsonObject { ["offset_mm"] = 5.0 },
                PatternMirrorPlaneFormVerdict.OffsetWithoutBase),
            ("point without normal", new JsonObject { ["point_mm"] = new JsonArray(0, 0, 0) },
                PatternMirrorPlaneFormVerdict.PointWithoutNormal),
            ("normal without point", new JsonObject { ["normal_mm"] = new JsonArray(0, 0, 1) },
                PatternMirrorPlaneFormVerdict.NormalWithoutPoint),
            ("empty reference", new JsonObject { ["plane_ref"] = "" },
                PatternMirrorPlaneFormVerdict.EmptyReference),
        };

        foreach (var (name, payload, want) in cases)
        {
            var got = PatternMirrorPlaneForm.Validate(Deserialize(payload));
            Assert.True(want == got, $"{name}: ожидался {want}, получен {got}");
        }
    }

    [Fact]
    public void TheSchemaNamesTheAllowedForms_AndRejectsForeignFields()
    {
        var schema = MirrorPlaneSchema();
        var text = schema["description"]?.GetValue<string>() ?? string.Empty;
        Assert.Contains("base", text);
        Assert.Contains("plane_ref", text);
        Assert.Contains("point_mm", text);
        Assert.Contains("normal_mm", text);
        Assert.Contains("РОВНО ОДНА", text);

        Assert.NotEmpty(JsonSchemaValidator.Validate(MirrorPlaneRoot(),
            new JsonObject { ["reference"] = "plane:1" }));
        Assert.NotEmpty(JsonSchemaValidator.Validate(MirrorPlaneRoot(),
            new JsonObject
            {
                ["base"] = new JsonObject { ["base"] = "xy", ["offset_mm"] = 0 },
            }));
    }

    [Fact]
    public void RefusalAfterBuildingThePlane_NamesItInMessageAndDetails()
    {
        const string planeRef = "plane:0123456789abcdef";
        var (message, details) = Api5Session.PatternCreationRefusal(
            "mirror", "FeaturePatterns.Add вернул false", new[] { "Плоскость построена." }, planeRef);

        Assert.Contains(planeRef, message);
        Assert.Contains("осталась", message);
        Assert.True((bool)details["aux_plane_left_in_tree"]!);
        Assert.Equal(planeRef, details["aux_plane_ref"]);
        Assert.Equal(new[] { "Плоскость построена." }, (string[])details["route_notes"]!);
    }

    [Fact]
    public void RefusalWithoutABuiltPlane_DoesNotClaimOneWasLeft()
    {
        var (message, details) = Api5Session.PatternCreationRefusal(
            "mirror", "FeaturePatterns.Add вернул false", Array.Empty<string>(), null);

        Assert.DoesNotContain("осталась", message);
        Assert.False(details.ContainsKey("aux_plane_left_in_tree"));
        Assert.False(details.ContainsKey("aux_plane_ref"));
    }
}
