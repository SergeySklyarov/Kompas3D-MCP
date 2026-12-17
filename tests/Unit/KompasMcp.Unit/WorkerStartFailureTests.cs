using System.Diagnostics;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Domain.Journaling;
using KompasMcp.Host;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The Host's answer when the Worker exits before the pipe exists.</summary>
/// <remarks>TEST: a real child process (StartFailureProbe) exits with a chosen code and structured stderr,
/// or stays alive without opening the channel. MEASURED: an early exit used to wait the whole
/// ConnectTimeout and answer WORKER_UNRESPONSIVE, naming no reason.
/// History: docs/decisions/host.md#worker-start-failure</remarks>
public class WorkerStartFailureTests : IDisposable
{
    private readonly string _directory;
    private readonly string _copies;
    private readonly string _helper;

    public WorkerStartFailureTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "kompas-mcp-tests",
            "worker-start-" + Guid.NewGuid().ToString("N")[..8]);
        _copies = Path.Combine(_directory, "copies");
        Directory.CreateDirectory(_copies);
        _helper = Path.Combine(AppContext.BaseDirectory, "helpers", "StartFailureProbe.exe");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A killed helper may hold the directory for a moment; the temp tree is still disposable.
        }
    }

    private HostOptions Options() => new()
    {
        WorkerPath = _helper,
        ControlCopyDirectory = _copies,
        JournalPath = Path.Combine(_directory, "operations.jsonl"),
        LogPath = Path.Combine(_directory, "host.jsonl"),
        UpdateCheckEnabled = false,
    };

    private void WriteFailure(int exitCode, string reason, string[] probed, string? remedy = null)
    {
        File.WriteAllText(Path.Combine(_copies, "start-failure.json"),
            new JsonObject
            {
                ["exit_code"] = exitCode,
                ["reason"] = reason,
                ["probed"] = new JsonArray(probed.Select(item => (JsonNode?)JsonValue.Create(item)).ToArray()),
                ["remedy"] = remedy,
            }.ToJsonString());
    }

    [Fact]
    public async Task EarlyExit_ReportsExitCodeReasonAndProbed_WithoutWaitingForTheTimeout()
    {
        Assert.True(File.Exists(_helper), "StartFailureProbe.exe не скопирован рядом с тестами: " + _helper);
        WriteFailure(3, "Interop.Kompas6API5.dll не найден", new[] { @"C:\a", @"C:\b" }, "установите КОМПАС");

        var log = HostLog.Open(Path.Combine(_directory, "worker-start-host.jsonl"));
        await using var supervisor = new WorkerSupervisor(Options(), log);
        var elapsed = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<KompasContractException>(
            () => supervisor.EnsureStartedAsync(CancellationToken.None));
        elapsed.Stop();

        Assert.Equal(ErrorCodes.WorkerStartFailed, error.Code);
        Assert.NotEqual(ErrorCodes.WorkerUnresponsive, error.Code);
        Assert.Equal(3, Assert.IsType<int>(error.Details!["exit_code"]));
        Assert.Equal("Interop.Kompas6API5.dll не найден", error.Details["reason"]);
        Assert.Equal(new[] { @"C:\a", @"C:\b" },
            Assert.IsAssignableFrom<IReadOnlyList<string>>(error.Details["probed"]));
        Assert.Equal("установите КОМПАС", error.Details["remedy"]);
        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(15),
            $"ожидание законной причины шло {elapsed.Elapsed.TotalSeconds:0.0} с — это близко к ConnectTimeout");

        var failure = Assert.IsType<WorkerSupervisor.WorkerStartFailure>(supervisor.LastStartFailure);
        Assert.Equal(3, failure.ExitCode);
        Assert.Equal("Interop.Kompas6API5.dll не найден", failure.Reason);
        Assert.Equal(new[] { @"C:\a", @"C:\b" }, failure.Probed);
        Assert.Equal("установите КОМПАС", failure.Remedy);
    }

    [Fact]
    public async Task LiveWorkerWithoutChannel_StaysWorkerUnresponsive()
    {
        Assert.True(File.Exists(_helper), "StartFailureProbe.exe не скопирован рядом с тестами: " + _helper);
        File.WriteAllText(Path.Combine(_copies, "stay-alive"), "1");

        var log = HostLog.Open(Path.Combine(_directory, "worker-alive-host.jsonl"));
        await using var supervisor = new WorkerSupervisor(Options(), log);
        var elapsed = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<KompasContractException>(
            () => supervisor.EnsureStartedAsync(CancellationToken.None));
        elapsed.Stop();

        Assert.Equal(ErrorCodes.WorkerUnresponsive, error.Code);
        Assert.True(elapsed.Elapsed >= TimeSpan.FromSeconds(29),
            $"таймаут канала наступил за {elapsed.Elapsed.TotalSeconds:0.0} с — раньше ConnectTimeout");
        Assert.Null(supervisor.LastStartFailure);

        // The live helper is killed here so disposal does not spend its own graceful window on it.
        if (supervisor.WorkerProcessId is { } pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                process.Kill();
            }
            catch (ArgumentException)
            {
                // Already gone.
            }
        }
    }

    [Fact]
    public async Task HealthAfterStartFailure_NamesTheLastFailureAndStillAnswers()
    {
        Assert.True(File.Exists(_helper), "StartFailureProbe.exe не скопирован рядом с тестами: " + _helper);
        WriteFailure(4, "процесс x86, а КОМПАС — x64", new[] { @"C:\probed" }, "x64-сборка");

        var options = Options();
        var log = HostLog.Open(Path.Combine(_directory, "health-host.jsonl"));
        await using var session = new HostSession(options, HostOwnership.Open(options.JournalPath), log);
        var acquire = await session.InvokeAsync(HostSession.AcquireTool, new JsonObject(), CancellationToken.None);
        Assert.Equal(OperationStatus.Succeeded, acquire.Status);

        var failed = await session.InvokeAsync("kompas_capabilities", new JsonObject(), CancellationToken.None);
        Assert.Equal(OperationStatus.Failed, failed.Status);
        Assert.Equal(ErrorCodes.WorkerStartFailed, failed.Error!.Code);
        Assert.Equal(4, failed.Error.Details!["exit_code"]!.GetValue<int>());
        Assert.Equal("процесс x86, а КОМПАС — x64", failed.Error.Details["reason"]!.GetValue<string>());

        var health = await session.InvokeAsync("kompas_health", new JsonObject { ["detail"] = "minimal" },
            CancellationToken.None);
        Assert.Equal(OperationStatus.Succeeded, health.Status);
        var body = Assert.IsType<JsonObject>(health.Result);
        var failure = Assert.IsType<JsonObject>(body["worker_start_failure"]);
        Assert.Equal(4, failure["exit_code"]!.GetValue<int>());
        Assert.Equal("процесс x86, а КОМПАС — x64", failure["reason"]!.GetValue<string>());
        Assert.Equal(new[] { @"C:\probed" },
            failure["probed"]!.AsArray().Select(node => node!.GetValue<string>()).ToArray());
        Assert.Equal("x64-сборка", failure["remedy"]!.GetValue<string>());
    }
}
