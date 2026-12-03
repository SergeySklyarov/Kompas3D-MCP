using System.Text.Json.Nodes;
using KompasMcp.Contracts;

namespace KompasMcp.Host;

/// <summary>The one line about a newer release that the FIRST successful <c>kompas_connect</c> of a Host
/// session carries.</summary>
/// <remarks>INVARIANT: one line per session, added to the operation payload's <c>notes</c> (the payload is
/// open in <c>outputSchema</c>, so the published schema does not change), and taken only from the answer
/// already on disk. A refused connect has no payload to carry the line, so it neither shows it nor uses up
/// the session's single notice.
/// History: docs/decisions/host.md#update-notice-connect</remarks>
internal sealed class ConnectUpdateNotice
{
    /// <summary>1 once the session's single notice has ridden an answer.</summary>
    private int _sent;

    /// <summary>The envelope unchanged unless this call is the session's first successful connect AND a
    /// newer release is already known.</summary>
    public ResultEnvelope<JsonNode?> Apply(
        string toolName, ResultEnvelope<JsonNode?> envelope, UpdateCheck? update)
    {
        if (update is null || envelope.Status != OperationStatus.Succeeded
            || envelope.Result is not JsonObject result
            || !string.Equals(toolName, "kompas_connect", StringComparison.Ordinal)
            || update.ConnectNotice() is not { Length: > 0 } line
            || Interlocked.Exchange(ref _sent, 1) != 0)
        {
            return envelope;
        }

        var node = (JsonObject)result.DeepClone();
        var notes = node["notes"] as JsonArray ?? new JsonArray();
        notes.Add(JsonValue.Create(line));
        node["notes"] = notes;
        return envelope with { Result = node };
    }
}
