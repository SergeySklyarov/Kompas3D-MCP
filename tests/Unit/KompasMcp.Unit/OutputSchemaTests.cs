using System.Text.Json.Nodes;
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
                    Assert.Contains(types, node => node!.GetValue<string>() == "null");
                }
            }
        }
    }
}
