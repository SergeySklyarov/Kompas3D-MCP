using System.Text.Json;
using KompasMcp.Contracts;

// TEST: a real child process for the Host's early-exit and live-without-channel paths.
// Its mode and values come from files in the --copies directory so each test owns its scenario.
string? copies = null;
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--copies")
    {
        copies = args[++i];
    }
}

if (string.IsNullOrWhiteSpace(copies))
{
    return 2;
}

if (File.Exists(Path.Combine(copies, "stay-alive")))
{
    await Task.Delay(TimeSpan.FromMinutes(2));
    return 0;
}

var failurePath = Path.Combine(copies, "start-failure.json");
if (!File.Exists(failurePath))
{
    return 7;
}

using var document = JsonDocument.Parse(File.ReadAllText(failurePath));
var root = document.RootElement;
var reason = root.TryGetProperty("reason", out var reasonNode) ? reasonNode.GetString() : null;
string[]? probed = null;
if (root.TryGetProperty("probed", out var probedNode) && probedNode.ValueKind == JsonValueKind.Array)
{
    probed = probedNode.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray();
}

var remedy = root.TryGetProperty("remedy", out var remedyNode) ? remedyNode.GetString() : null;
var exitCode = root.TryGetProperty("exit_code", out var codeNode) ? codeNode.GetInt32() : 3;
Console.Error.WriteLine(WorkerStartFailureLine.Format(reason, probed, remedy));
Console.Error.Flush();
return exitCode;
