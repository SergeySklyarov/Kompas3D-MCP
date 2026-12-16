using System.Text.Json.Nodes;
using KompasMcp.Domain.Schema;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: every tool publishes an answer schema, and that schema describes the envelope a
/// client validates <c>structuredContent</c> against.</summary>
/// <remarks>The schema must not break a client on a correct answer: the payload stays open and no payload
/// field is required, while every envelope field is named with a description.
/// History: docs/decisions/contracts.md#output-schema-depth</remarks>
public sealed class OutputSchemaTests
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

    private static IEnumerable<ToolDefinition> Published() => ToolCatalog.All.Concat(CompactCatalog.Tools);

    [Fact]
    public void EveryTool_PublishesAnObjectSchemaWithDescribedFields()
    {
        var envelope = new HashSet<string>(StringComparer.Ordinal)
        {
            "contract_version", "operation_id", "status", "application_id", "document_id",
            "revision_before", "revision_after", "result", "verification", "warnings", "artifacts",
            "error",
        };

        foreach (var tool in Published())
        {
            var schema = OutputSchemas.For(tool);
            Assert.Equal("object", schema["type"]?.GetValue<string>());
            Assert.True(schema["properties"] is JsonObject, tool.Name + ": нет properties");

            var properties = (JsonObject)schema["properties"]!;
            var required = (schema["required"] as JsonArray ?? new JsonArray())
                .Select(node => node!.GetValue<string>())
                .ToArray();

            Assert.Equal(envelope.OrderBy(n => n, StringComparer.Ordinal), required.OrderBy(n => n, StringComparer.Ordinal));
            foreach (var (name, value) in properties)
            {
                Assert.True(envelope.Contains(name), tool.Name + ": лишнее поле конверта " + name);
                Assert.False(string.IsNullOrWhiteSpace((value as JsonObject)?["description"]?.GetValue<string>()),
                    tool.Name + ": у поля " + name + " нет description");
            }

            // The payload is the part that depends on the mode: a closed one would reject a correct
            // answer the branch produced.
            var result = (JsonObject)properties["result"]!;
            Assert.True(result["additionalProperties"]?.GetValue<bool>() is true,
                tool.Name + ": нагрузка обязана быть открытой");
            Assert.True(result["properties"] is JsonObject, tool.Name + ": нет properties нагрузки");
        }
    }

    [Fact]
    public void AnswerSchemas_AreEmittedOneFilePerTool()
    {
        // INVARIANT: schemas/output/ is the published ANSWER contract, one document per tool that the
        // wire publishes outputSchema for; the committed copy must be what the build emits.
        var folder = Path.Combine(RepoRoot, "schemas", "output");
        var onDisk = Directory.EnumerateFiles(folder, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Select(name => name!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var expected = Published().Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(expected, onDisk);

        foreach (var tool in Published())
        {
            var path = Path.Combine(folder, tool.Name + ".json");
            var committed = JsonNode.Parse(File.ReadAllText(path));
            var built = OutputSchemas.For(tool);
            built["$schema"] = Contracts.Schema.Sch.Draft;
            Assert.True(JsonNode.DeepEquals(built, committed),
                tool.Name + ": schemas/output расходится с публикуемой схемой ответа — перевыпустить --emit-schemas");
        }
    }

    [Fact]
    public void PayloadFieldNames_AreSnakeCaseAndTypesAreKnown()
    {
        var known = new HashSet<string>(StringComparer.Ordinal)
        {
            "string", "number", "integer", "boolean", "object", "array", "null",
        };

        foreach (var tool in ToolCatalog.All)
        {
            var result = (JsonObject)OutputSchemas.For(tool)["properties"]!["result"]!;
            foreach (var (name, value) in (JsonObject)result["properties"]!)
            {
                Assert.Matches("^[a-z][a-z0-9_]*$", name);
                if (value is JsonObject { } field && field["type"] is JsonArray types)
                {
                    Assert.All(types, node => Assert.True(known.Contains(node!.GetValue<string>()),
                        tool.Name + ": неизвестный тип у " + name));
                    // INVARIANT: a field the answer never returns null for must not advertise null; every
                    // other measured field keeps null allowed as "not read".
                    if ((tool.Name, name) is ("kompas_add_dimension", "geometry_overlaps")
                        or ("kompas_check_text_overlap", "geometry_overlaps"))
                    {
                        Assert.DoesNotContain(types, node => node!.GetValue<string>() == "null");
                    }
                    else
                    {
                        Assert.Contains(types, node => node!.GetValue<string>() == "null");
                    }
                }
            }
        }
    }

    /// <summary>INVARIANT: a length, area, volume, angle or density is a real value in the answer, so its
    /// published type is <c>number</c> even when the run that measured the field returned a whole value:
    /// a strict client rejects a correct 2.54 answer declared <c>integer</c>.</summary>
    /// <remarks>LIMIT: pixel counts stay <c>integer</c> - they are whole by code, not measured lengths.
    /// An empty type is allowed: it means the run saw more than one type, so no type is claimed.
    /// History: docs/decisions/contracts.md#output-schema-depth</remarks>
    [Fact]
    public void PayloadFieldsWithMeasurementUnits_AreNumberOrUnconstrained()
    {
        foreach (var tool in Published())
        {
            foreach (var (name, type) in OutputResultFields.Of(tool.Name))
            {
                // A measurement carried in an array (a point, a vector) is not a scalar declaration.
                if (type is not ("integer" or "number") || !IsMeasurement(name))
                {
                    continue;
                }

                Assert.Equal("number", type);
            }
        }

        static bool IsMeasurement(string name) =>
            name.EndsWith("_mm", StringComparison.Ordinal) || name.EndsWith("_mm2", StringComparison.Ordinal)
            || name.EndsWith("_mm3", StringComparison.Ordinal) || name.EndsWith("_deg", StringComparison.Ordinal)
            || name.EndsWith("_kg_per_m3", StringComparison.Ordinal);
    }

    /// <summary>The fields that proved the defect: the run answered 2.54 and 48.26, the schema said
    /// <c>integer</c>. Each is <c>number</c>, and the real value validates against the answer schema.
    /// </summary>
    /// <remarks>The validator is the one the Host applies to arguments, so a client that checks
    /// <c>structuredContent</c> the same way no longer rejects a correct answer.
    /// History: docs/decisions/contracts.md#output-schema-depth</remarks>
    [Theory]
    [InlineData("kompas_chamfer", "distance1_read_back_mm", 2.54)]
    [InlineData("kompas_chamfer", "distance2_read_back_mm", 2.54)]
    [InlineData("kompas_create_aux_geometry", "offset_mm", 48.26)]
    public void MeasuredRealValue_ValidatesAgainstTheAnswerSchema(string toolName, string field, double value)
    {
        var tool = Published().Single(candidate => candidate.Name == toolName);
        var payload = new JsonObject
        {
            ["contract_version"] = "1.0",
            ["operation_id"] = null,
            ["status"] = "succeeded",
            ["application_id"] = null,
            ["document_id"] = null,
            ["revision_before"] = 28,
            ["revision_after"] = 29,
            ["result"] = new JsonObject { [field] = value },
            ["verification"] = null,
            ["warnings"] = new JsonArray(),
            ["artifacts"] = new JsonArray(),
            ["error"] = null,
        };

        Assert.Empty(JsonSchemaValidator.Validate(OutputSchemas.For(tool), payload));
        Assert.Equal("number", OutputResultFields.Of(toolName).Single(entry => entry.Name == field).Type);
    }
}
