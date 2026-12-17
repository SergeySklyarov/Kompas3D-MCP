using System.Text.Json;

namespace KompasMcp.Contracts;

/// <summary>The one stderr line a Worker writes when it exits before opening the IPC pipe.</summary>
/// <remarks>INVARIANT: the Host only forwards what the Worker wrote; no field is derived from the exit
/// code. The line is JSON after a fixed prefix so a human and the Host read the same stderr.
/// LIMIT: a Worker killed before it can write the line leaves the reason hidden; the Host then names
/// only the exit code and does not guess.
/// History: docs/decisions/host.md#worker-start-failure</remarks>
public static class WorkerStartFailureLine
{
    public const string Prefix = "[worker] start-failure ";

    /// <summary>The fields of the line; absent or null fields were not named by the Worker.</summary>
    public sealed record Payload(string? Reason, string[]? Probed, string? Remedy);

    public static string Format(string? reason, IReadOnlyList<string>? probed = null, string? remedy = null) =>
        Prefix + JsonSerializer.Serialize(new Payload(reason, probed?.ToArray(), remedy), KompJson.Options);

    public static bool TryParse(string? line, out Payload? payload)
    {
        payload = null;
        if (line is null || !line.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            payload = JsonSerializer.Deserialize<Payload>(line[Prefix.Length..], KompJson.Options);
            return payload is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
