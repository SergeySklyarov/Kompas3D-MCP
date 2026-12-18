using System.Text.Json.Nodes;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Journaling;
using KompasMcp.Host;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Refusals before COM name the resolver vocabulary and enum values on both call paths.</summary>
/// <remarks>TEST: the Host path and the <c>kompas_run</c> path publish one shape of refusal details.
/// History: docs/decisions/adapter-core.md#selection-refusal-details</remarks>
public class SelectionRefusalFieldsTests
{
    private static ToolDefinition Resolver() =>
        ToolCatalog.All.Single(tool => tool.Name == "kompas_resolve_selection");

    private static JsonObject Request(string element, string? foreignField = null)
    {
        var args = new JsonObject
        {
            ["element"] = element,
            ["require_unique"] = true,
            ["limit"] = 10,
        };
        if (foreignField == "area_range_mm2")
        {
            args["area_range_mm2"] = new JsonArray(1, 2);
        }
        else if (foreignField == "curve_types")
        {
            args["curve_types"] = new JsonArray("line");
        }

        return args;
    }

    private static JsonObject HostDetails(JsonObject args) =>
        ToolInvoker.RefusalDetails(ToolInvoker.ArgumentViolations(Resolver(), args));

    private static void AssertForeign(JsonObject details, string field, SelectionElement element)
    {
        var allowed = SemanticSelection.AllowedFields(element);
        Assert.Equal(SemanticSelection.Name(element), details["element"]!.GetValue<string>());
        Assert.Equal(new[] { field },
            details["foreign_fields"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
        Assert.Equal(allowed,
            details["allowed_fields"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());

        var violation = Assert.Single(details["violations"]!.AsArray());
        Assert.Equal("additionalProperties", violation!["keyword"]!.GetValue<string>());
        Assert.Contains(field, violation["path"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.All(allowed, name => Assert.Contains(name, violation["message"]!.GetValue<string>(), StringComparison.Ordinal));
    }

    [Fact]
    public void HostRefusal_ForeignField_CarriesForeignAndAllowedFields()
    {
        AssertForeign(HostDetails(Request("edge", "area_range_mm2")), "area_range_mm2", SelectionElement.Edge);
        AssertForeign(HostDetails(Request("face", "curve_types")), "curve_types", SelectionElement.Face);
    }

    [Fact]
    public void HostRefusal_ForeignFieldTypo_CarriesSuggestionBesideAllowedFields()
    {
        var details = HostDetails(new JsonObject
        {
            ["element"] = "edge",
            ["curve_type"] = new JsonArray("line"),
        });

        Assert.Equal(new[] { "curve_type" },
            details["foreign_fields"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
        Assert.Equal(new[] { "curve_types" },
            details["did_you_mean"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void HostRefusal_EnumValue_CarriesTheSchemaAllowedValues()
    {
        var details = HostDetails(Request("vertex"));
        Assert.False(details.ContainsKey("allowed_fields"));

        var violation = Assert.Single(details["violations"]!.AsArray());
        Assert.Equal("enum", violation!["keyword"]!.GetValue<string>());
        Assert.Equal(new[] { "face", "edge" },
            violation["allowed"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task RunPath_PublishesTheSameRefusalFields()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kompas-mcp-tests", "selection-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(directory);
        try
        {
            var options = new HostOptions
            {
                JournalPath = Path.Combine(directory, "operations.jsonl"),
                LogPath = Path.Combine(directory, "host.jsonl"),
            };
            var log = HostLog.Open(Path.Combine(directory, "host.jsonl"));
            await using var session = new HostSession(options, HostOwnership.Open(options.JournalPath), log);

            foreach (var (args, field, element) in new[]
                     {
                         (Request("edge", "area_range_mm2"), "area_range_mm2", SelectionElement.Edge),
                         (Request("face", "curve_types"), "curve_types", SelectionElement.Face),
                     })
            {
                var envelope = await session.InvokeAsync("kompas_run", new JsonObject
                {
                    ["id"] = "kompas_resolve_selection",
                    ["args"] = args.DeepClone(),
                }, CancellationToken.None);

                AssertForeign(envelope.Error!.Details!, field, element);
            }

            var refused = await session.InvokeAsync("kompas_run", new JsonObject
            {
                ["id"] = "kompas_resolve_selection",
                ["args"] = Request("vertex"),
            }, CancellationToken.None);
            var violation = Assert.Single(refused.Error!.Details!["violations"]!.AsArray());
            Assert.Equal(new[] { "face", "edge" },
                violation!["allowed"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
