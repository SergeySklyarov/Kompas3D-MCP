using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Host;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>What <c>kompas_health</c> says about timeouts.</summary>
/// <remarks>MEASURED: after a client budget expired the answer showed <c>timed_out: 0</c>, because that field
/// was the WORKER's counter and the Worker never learns of a budget applied by the Host.
/// History: docs/decisions/host.md#late-answer</remarks>
public sealed class HostHealthTimeoutTests
{
    [Fact]
    public void TheHostCountIsPublishedAndTheWorkerCountKeepsItsOwnName()
    {
        var envelope = new ResultEnvelope<JsonNode?>
        {
            Status = OperationStatus.Succeeded,
            Result = new JsonObject { ["handled"] = 6, ["timed_out"] = 0 },
        };

        var answer = HostSession.WithHostTimeouts(envelope, hostTimedOut: 1);
        var result = answer.Result!.AsObject();

        Assert.Equal(1, result["timed_out"]!.GetValue<int>());
        Assert.Equal(0, result["worker_timed_out"]!.GetValue<int>());
        Assert.False(string.IsNullOrEmpty(result["timed_out_scope"]!.GetValue<string>()));
    }

    /// <summary>An answer that carries no Worker counter still names the Host's number: 0 must mean "none",
    /// not "nothing was counted".</summary>
    [Fact]
    public void AnAnswerWithoutAWorkerCounterStillNamesTheHostNumber()
    {
        var envelope = new ResultEnvelope<JsonNode?>
        {
            Status = OperationStatus.Succeeded,
            Result = new JsonObject { ["cad_channel"] = "not_started" },
        };

        var result = HostSession.WithHostTimeouts(envelope, hostTimedOut: 0).Result!.AsObject();

        Assert.Equal(0, result["timed_out"]!.GetValue<int>());
        Assert.Null(result["worker_timed_out"]);
    }

    [Fact]
    public void AFailedAnswerIsNotDecorated()
    {
        var envelope = new ResultEnvelope<JsonNode?>
        {
            Status = OperationStatus.Failed,
            Error = new ErrorDto(ErrorCodes.ConfigInvalid, "нет", RetryPolicy.Never, null, false, null),
        };

        Assert.Null(HostSession.WithHostTimeouts(envelope, hostTimedOut: 3).Result);
    }
}
