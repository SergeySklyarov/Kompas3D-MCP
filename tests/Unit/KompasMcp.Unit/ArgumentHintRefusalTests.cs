using System.Text.Json.Nodes;
using KompasMcp.Domain.Journaling;
using KompasMcp.Host;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The direct and <c>kompas_run</c> paths publish the same nearest-name hint.</summary>
/// <remarks>TEST: both paths go through <see cref="ToolInvoker.ArgumentViolations"/> and one
/// <see cref="ToolInvoker.RefusalDetails"/> shape. History: docs/decisions/contracts.md#did-you-mean</remarks>
public class ArgumentHintRefusalTests
{
    private static ToolDefinition Tool(string name) =>
        ToolCatalog.All.Single(tool => tool.Name == name);

    private static async Task<JsonObject> RunAsync(HostSession session, string tool, JsonObject args)
    {
        var envelope = await session.InvokeAsync("kompas_run", new JsonObject
        {
            ["id"] = tool,
            ["args"] = args.DeepClone(),
        }, CancellationToken.None);
        return envelope.Error!.Details!;
    }

    private static async Task<string> WithSession(Func<HostSession, Task<string>> action)
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "kompas-mcp-tests", "hints-" + Guid.NewGuid().ToString("N")[..8]);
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
            return await action(session);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task UnknownField_WithTypo_HasTheSameHintOnBothPaths()
    {
        var detailsJson = await WithSession(async session =>
        {
            var tool = Tool("kompas_create_document");
            var args = new JsonObject
            {
                ["application_id"] = Guid.NewGuid().ToString("N"),
                ["kind"] = "part",
                ["knd"] = "part",
                ["operation_id"] = Guid.NewGuid().ToString("D"),
            };
            var direct = ToolInvoker.RefusalDetails(
                ToolInvoker.ArgumentViolations(tool, (JsonObject)args.DeepClone()));
            var run = await RunAsync(session, tool.Name, args);

            Assert.Equal(
                direct["violations"]!.ToJsonString(),
                run["violations"]!.ToJsonString());
            var row = run["violations"]!.AsArray().Single(
                item => item!["keyword"]!.GetValue<string>() == "additionalProperties")!;
            Assert.Equal(new[] { "kind" },
                row["did_you_mean"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
            return run.ToJsonString();
        });

        Assert.False(string.IsNullOrEmpty(detailsJson));
    }

    [Fact]
    public async Task EnumTypo_HasTheSameHintOnBothPaths()
    {
        var detailsJson = await WithSession(async session =>
        {
            var tool = Tool("kompas_create_document");
            var args = new JsonObject
            {
                ["application_id"] = Guid.NewGuid().ToString("N"),
                ["kind"] = "prt",
                ["operation_id"] = Guid.NewGuid().ToString("D"),
            };
            var direct = ToolInvoker.RefusalDetails(
                ToolInvoker.ArgumentViolations(tool, (JsonObject)args.DeepClone()));
            var run = await RunAsync(session, tool.Name, args);

            Assert.Equal(
                direct["violations"]!.ToJsonString(),
                run["violations"]!.ToJsonString());
            var row = Assert.Single(run["violations"]!.AsArray());
            Assert.Equal(new[] { "part" },
                row!["did_you_mean"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
            return run.ToJsonString();
        });

        Assert.False(string.IsNullOrEmpty(detailsJson));
    }
}
