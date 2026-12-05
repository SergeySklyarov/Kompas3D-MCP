using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The colour tools' published schemas and the commands the Worker deserialises.</summary>
/// <remarks>INVARIANT: every schema field reaches a property of its command — a name that does not match
/// is dropped SILENTLY by deserialisation, and the call then succeeds with the value never arriving.
/// MEASURED: that is the same rule the section tools are held to (SectionContractTests).
/// History: docs/decisions/adapter-core.md#model-color</remarks>
public sealed class ColorContractTests
{
    public static TheoryData<string, Type> Tools { get; } = new()
    {
        { "kompas_get_color", typeof(GetColorCommand) },
        { "kompas_set_color", typeof(SetColorCommand) },
    };

    [Theory]
    [MemberData(nameof(Tools))]
    public void EverySchemaFieldReachesTheCommand(string name, Type commandType)
    {
        var tool = ToolCatalog.All.SingleOrDefault(candidate => candidate.Name == name)
                   ?? throw new InvalidOperationException($"Инструмент {name} в каталоге не найден.");
        var properties = tool.InputSchema["properties"] as JsonObject;
        Assert.NotNull(properties);

        // operation_id belongs to the Host: it is consumed before the Worker sees the request.
        var hostFields = new HashSet<string> { "operation_id", "timeout_ms" };
        var names = commandType.GetProperties().Select(property => property.Name).ToHashSet();
        foreach (var field in properties.Select(pair => pair.Key).Where(field => !hostFields.Contains(field)))
        {
            Assert.True(
                names.Contains(Pascal(field)),
                $"{name}: поле схемы «{field}» не совпадает ни с одним свойством {commandType.Name} — " +
                "значение было бы отброшено при десериализации молча.");
        }
    }

    /// <summary>The three object kinds are one rule for both tools: no address is the model itself, and
    /// two addresses are refused.</summary>
    [Fact]
    public void BothToolsAddressTheSameThreeKinds()
    {
        foreach (var name in new[] { "kompas_get_color", "kompas_set_color" })
        {
            var tool = ToolCatalog.All.Single(candidate => candidate.Name == name);
            var properties = (JsonObject)tool.InputSchema["properties"]!;
            Assert.True(properties.ContainsKey("component_ref"), name);
            Assert.True(properties.ContainsKey("body_ref"), name);
            Assert.True(properties.ContainsKey("document_id"), name);
        }
    }

    /// <summary>INVARIANT: the published bounds are the documented ones, so an out-of-range optic is
    /// refused before COM rather than clamped or written.</summary>
    [Fact]
    public void OpticsAreBoundedByTheDocumentedRange()
    {
        var tool = ToolCatalog.All.Single(candidate => candidate.Name == "kompas_set_color");
        var properties = (JsonObject)tool.InputSchema["properties"]!;
        foreach (var field in new[]
                 {
                     "ambient", "diffuse", "specularity", "shininess", "transparency", "emission",
                 })
        {
            var schema = (JsonObject)properties[field]!;
            var inner = schema["anyOf"] is JsonArray variants
                ? (JsonObject)variants[0]!
                : schema;
            Assert.Equal(0d, inner["minimum"]!.GetValue<double>());
            Assert.Equal(1d, inner["maximum"]!.GetValue<double>());
        }
    }

    /// <summary>INVARIANT: <c>use_color</c> is a READ observation, not a write target — MEASURED that the
    /// kernel derives the mode from the object's state (the top component always reads unknown, a body
    /// reads own right after its colour was written, owner again after save → reopen), so a published
    /// input would accept a value the read-back cannot keep.</summary>
    [Fact]
    public void UseColorIsReadOnly()
    {
        var set = ToolCatalog.All.Single(candidate => candidate.Name == "kompas_set_color");
        var setProperties = (JsonObject)set.InputSchema["properties"]!;
        Assert.False(setProperties.ContainsKey("use_color"),
            "use_color снова стал полем записи: измерено, что режим выводится из состояния объекта");

        var properties = typeof(ColorStateDto).GetProperties().Select(property => property.Name).ToArray();
        Assert.Contains("UseColor", properties);
        Assert.Contains("UseColorValue", properties);
    }

    private static string Pascal(string field) =>
        string.Concat(field.Split('_')
            .Select(part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..]));
}
