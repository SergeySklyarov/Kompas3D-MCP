using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KompasMcp.Domain.Journaling;

namespace KompasMcp.Host;

/// <summary>Category of a configuration problem found by <see cref="HostOptions.Validate"/>.</summary>
public enum HostConfigProblemKind
{
    /// <summary>A writable root cannot be canonicalized or lies inside a read-only root: a call could
    /// write where the operator forbade it, so no call runs at all.</summary>
    Error,

    /// <summary>No writable root is configured, or the Host log cannot be opened: reads still work.</summary>
    Warning,
}

/// <summary>One configuration problem: the category decides whether calls are refused, the message is what
/// the operator and the client read.</summary>
public sealed record HostConfigProblem(HostConfigProblemKind Kind, string Message);

/// <summary>Host configuration. Loaded from a JSON file and environment overrides; nothing is downloaded
/// and no default points at a user's model directory (spec 1.12).</summary>
public sealed class HostOptions
{
    /// <summary>Model roots the server may read but never write.</summary>
    public IReadOnlyList<string> ReadOnlyRoots { get; init; } = Array.Empty<string>();

    /// <summary>Scratch roots the server may create files in.</summary>
    public IReadOnlyList<string> WritableRoots { get; init; } = Array.Empty<string>();

    /// <summary>Where exports and generated packages go.</summary>
    public IReadOnlyList<string> ExportRoots { get; init; } = Array.Empty<string>();

    public bool AllowUncPaths { get; init; }

    public string? WorkerPath { get; init; }

    public string? WorkerLogPath { get; init; }

    public string LogPath { get; init; } = Default("logs", "host.jsonl");

    public string JournalPath { get; init; } = Default("journal", "operations.jsonl");

    /// <summary>PARENT service directory for control copies of document files. Mandatory: the copy the
    /// server takes before a mutation must not land next to the user's document. The copies themselves
    /// go into <c>&lt;ControlCopyDirectory&gt;/control-copies/</c> — <see cref="DocumentControlCopies"/>
    /// appends that folder name, so the value here must NOT already end in it.</summary>
    public string ControlCopyDirectory { get; init; } = Default();

    /// <summary>Bounded CAD queue depth (spec 1.13: 64).</summary>
    public int QueueCapacity { get; init; } = 64;

    /// <summary>Synchronous wait before a mutation is handed back as a poll-able operation.</summary>
    // INVARIANT: this bounds only the synchronous wait; the acceptance rule "half the budget" reads
    // the value from the run configuration, so raising the default raises that threshold as well.
    // History: docs/decisions/host.md#sync-budget
    public int SyncBudgetMs { get; init; } = 40_000;

    /// <summary>Per-operation budget on the Worker side.</summary>
    public int OperationBudgetMs { get; init; } = 120_000;

    /// <summary>Whether the Host asks GitHub once a day for a newer stable release. The only network
    /// request the product makes on its own: one GET with <c>User-Agent: KompasMCP/&lt;version&gt;</c>.</summary>
    public bool UpdateCheckEnabled { get; init; } = true;

    // LIMIT: `max_response_bytes`, `default_page_limit`, `max_page_limit`, `artifact_directory` and
    // `require_read_only_model_roots` were read from the configuration and applied NOWHERE - a promise
    // the product did not keep, and a documented one for the last of them (the operator guide promised
    // a startup warning). They were removed rather than left reading as working. The real bound on a
    // response is the IPC frame (16 MB), and the list tools carry their own `limit` argument.
    // History: docs/decisions/host.md#unused-config-keys

    internal static string Default(params string[] parts)
    {
        var root = Path.Combine(Path.GetTempPath(), "kompas-mcp");
        if (parts.Length == 0)
        {
            return root;
        }

        var full = parts.Length == 1 ? Path.Combine(root, parts[0]) : Path.Combine(new[] { root }.Concat(parts).ToArray());
        return full;
    }

    /// <summary>Load the configuration file, then apply the environment overrides.</summary>
    /// <remarks>MEASURED: a key the loader does not read is ignored - the Host starts and publishes its
    /// catalog with <c>"catalog_mode": "full"</c> and an invented key in the file. No compatibility
    /// branch is written for the removed key; the example file says so in words.
    /// History: docs/decisions/host.md#catalog-mode-removed</remarks>
    public static HostOptions Load(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return FromEnvironment(new HostOptions());
        }

        var node = JsonNode.Parse(File.ReadAllText(path))?.AsObject()
            ?? throw new InvalidDataException("Файл конфигурации пуст или не является объектом.");

        var options = new HostOptions
        {
            ReadOnlyRoots = ReadList(node, "read_only_roots"),
            WritableRoots = ReadList(node, "writable_roots"),
            ExportRoots = ReadList(node, "export_roots"),
            AllowUncPaths = ReadBool(node, "allow_unc_paths") ?? false,
            WorkerPath = ReadString(node, "worker_path"),
            WorkerLogPath = ReadString(node, "worker_log_path"),
            LogPath = ReadString(node, "log_path") ?? Default("logs", "host.jsonl"),
            JournalPath = ReadString(node, "journal_path") ?? Default("journal", "operations.jsonl"),
            ControlCopyDirectory = ReadString(node, "control_copy_directory") ?? Default(),
            QueueCapacity = ReadInt(node, "queue_capacity") ?? 64,
            SyncBudgetMs = ReadInt(node, "sync_budget_ms") ?? 40_000,
            OperationBudgetMs = ReadInt(node, "operation_budget_ms") ?? 120_000,
            UpdateCheckEnabled = ReadBool(node, "update_check") ?? true,
        };

        return FromEnvironment(options);
    }

    private static HostOptions FromEnvironment(HostOptions options)
    {
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in new[] { "KOMPAS_MCP_CONFIG", "KOMPAS_MCP_READONLY_ROOTS", "KOMPAS_MCP_WRITABLE_ROOTS", "KOMPAS_MCP_EXPORT_ROOTS", "KOMPAS_MCP_WORKER_PATH", "KOMPAS_MCP_UPDATE_CHECK" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                overrides[name] = value;
            }
        }

        if (overrides.Count == 0)
        {
            return options;
        }

        string[] Split(string? value) => value is null ? Array.Empty<string>() : value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new HostOptions
        {
            ReadOnlyRoots = overrides.TryGetValue("KOMPAS_MCP_READONLY_ROOTS", out var ro) ? Split(ro) : options.ReadOnlyRoots,
            WritableRoots = overrides.TryGetValue("KOMPAS_MCP_WRITABLE_ROOTS", out var rw) ? Split(rw) : options.WritableRoots,
            ExportRoots = overrides.TryGetValue("KOMPAS_MCP_EXPORT_ROOTS", out var ex) ? Split(ex) : options.ExportRoots,
            WorkerPath = overrides.TryGetValue("KOMPAS_MCP_WORKER_PATH", out var wp) ? wp : options.WorkerPath,
            AllowUncPaths = options.AllowUncPaths,
            WorkerLogPath = options.WorkerLogPath,
            LogPath = options.LogPath,
            JournalPath = options.JournalPath,
            ControlCopyDirectory = options.ControlCopyDirectory,
            QueueCapacity = options.QueueCapacity,
            SyncBudgetMs = options.SyncBudgetMs,
            OperationBudgetMs = options.OperationBudgetMs,
            // "0"/"1" is the same pair the installer and the operator guide use; any other value keeps
            // the configured one, so a typo cannot silently switch the request on or off.
            UpdateCheckEnabled = overrides.TryGetValue("KOMPAS_MCP_UPDATE_CHECK", out var uc)
                ? uc switch { "0" => false, "1" => true, _ => options.UpdateCheckEnabled }
                : options.UpdateCheckEnabled,
        };
    }

    private static IReadOnlyList<string> ReadList(JsonObject node, string key) =>
        node[key] is JsonArray array
            ? array.Select(item => item?.GetValue<string>() ?? string.Empty).Where(s => s.Length > 0).ToArray()
            : Array.Empty<string>();

    private static string? ReadString(JsonObject node, string key) => node[key]?.GetValue<string>();

    private static int? ReadInt(JsonObject node, string key) => node[key] is JsonValue value && value.TryGetValue<int>(out var parsed) ? parsed : null;

    private static bool? ReadBool(JsonObject node, string key) => node[key] is JsonValue value && value.TryGetValue<bool>(out var parsed) ? parsed : null;

    /// <summary>Problems of the loaded configuration, each with the category that decides whether calls
    /// may still run.</summary>
    /// <remarks>INVARIANT: an ERROR refuses every tool but <c>kompas_health</c> with
    /// <c>CONFIG_INVALID</c>; a WARNING never blocks a call. The Host does not exit on either: exiting
    /// would take away all tools without a reason the client can read.
    /// History: docs/decisions/host.md#config-problems</remarks>
    public IReadOnlyList<HostConfigProblem> Validate()
    {
        var problems = new List<HostConfigProblem>();

        if (WritableRoots.Count == 0 && ExportRoots.Count == 0)
        {
            problems.Add(new HostConfigProblem(
                HostConfigProblemKind.Warning,
                "Не задан ни один корень для записи: экспорты и сохранение будут невозможны (paths.writable_roots)."));
        }

        foreach (var writable in WritableRoots.Concat(ExportRoots))
        {
            var full = TryFull(writable);
            if (full is null)
            {
                problems.Add(new HostConfigProblem(HostConfigProblemKind.Error, $"Корень записи не канонизируется: {writable}"));
                continue;
            }

            foreach (var readOnly in ReadOnlyRoots)
            {
                var ro = TryFull(readOnly);
                if (ro is not null && (KompasMcp.Domain.Paths.PathPolicy.IsWithin(full, ro) || string.Equals(full, ro, StringComparison.OrdinalIgnoreCase)))
                {
                    problems.Add(new HostConfigProblem(
                        HostConfigProblemKind.Error,
                        $"Корень записи '{full}' лежит внутри только-для-чтения '{ro}': так рабочие модели не защищены."));
                }
            }
        }

        return problems;
    }

    private static string? TryFull(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

/// <summary>JSONL host log. stdout is reserved for MCP frames, so nothing here is ever written there.</summary>
/// <remarks>INVARIANT: one <c>Write</c> per line, at the CURRENT end of file, under the named cross-process
/// lock. A <c>StreamWriter</c> slices bytes by its own buffer, so lines from two processes could interleave.
/// MEASURED: <c>FileMode.Append</c> does NOT seek to the end before each write — two handles on one file
/// each write at their own remembered position, so the second Host OVERWRITES the first Host's records
/// (six records from two handles left three). The lock alone does not help: the stale position is the
/// cause, the seek is the remedy, and the lock keeps the seek-and-write pair whole.
/// History: docs/decisions/host.md#hostlog-second-writer</remarks>
public sealed class HostLog : IDisposable
{
    private readonly object _gate = new();
    private readonly FileStream? _stream;
    private readonly NamedFileLock? _fileGate;

    private HostLog(FileStream? stream, NamedFileLock? fileGate, string? unavailableReason)
    {
        _stream = stream;
        _fileGate = fileGate;
        UnavailableReason = unavailableReason;
    }

    /// <summary>Why the Host log is not being written; empty means it is. Named, not swallowed: a log
    /// without a "host starting" line is indistinguishable from a Host that never started.</summary>
    public string? UnavailableReason { get; }

    public static HostLog Open(string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Simple size guard: rotation by truncation. Losing history beats filling a disk.
            // INVARIANT: a rotation that another Host prevents (its handle has no delete share) must NOT
            // cost this Host its log: the answer is "keep appending", named on stderr.
            // History: docs/decisions/host.md#hostlog-locking
            if (File.Exists(path) && new FileInfo(path).Length > 16L * 1024 * 1024)
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    StderrWriter.WriteLine($"журнал Хоста '{path}' больше 16 МБ и не удаляется ({ex.Message}): "
                        + "запись продолжается в него");
                }
            }

            // Readable while open: the operator guide tells the reader to tail this file.
            // bufferSize 1 = unbuffered: a line leaves in one system call. Delete share so that another
            // Host's rotation (above) can succeed.
            return new HostLog(
                new FileStream(path, FileMode.Append, FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.None),
                NamedFileLock.For(path, "hostlog"),
                null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The Host log is optional (the OPERATIONS journal is mandatory, see Program), but its
            // absence is named aloud rather than turned into an empty file.
            var reason = $"журнал Хоста '{path}' не открывается: {ex.Message}";
            StderrWriter.WriteLine(reason);
            return new HostLog(null, null, reason);
        }
    }

    public void Write(string level, string message, object? fields = null)
    {
        var line = Build(level, message, fields);
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        lock (_gate)
        {
            if (_stream is null)
            {
                return;
            }

            // The lock is NOT held longer than one line: a Host log line must not delay a tool call.
            var locked = _fileGate?.Enter(WriteLockTimeout) ?? false;
            try
            {
                // MEASURED: an appended stream keeps its OWN file position, so without this seek a
                // second Host writes over the first Host's records. Under the lock the pair is whole.
                _stream.Position = _stream.Length;
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // Best effort: diagnostics must not bring down a tool call.
            }
            finally
            {
                if (locked)
                {
                    _fileGate!.Exit();
                }
            }
        }
    }

    private static readonly TimeSpan WriteLockTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Diagnostics that must reach a human when the log file itself is unavailable.</summary>
    public void WriteStderr(string message) => StderrWriter.WriteLine(message);

    /// <summary>Best-effort flush; the provider may be logging while the host is shutting down.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            try
            {
                _stream?.Flush();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or IOException)
            {
                // Already disposed; a trailing line is not worth a crash.
            }
        }
    }

    private string Build(string level, string message, object? fields)
    {
        var node = fields is null ? new JsonObject() : JsonSerializer.SerializeToNode(fields, Contracts.KompJson.Options)?.AsObject() ?? new JsonObject();
        node["ts_utc"] = DateTimeOffset.UtcNow.ToString("O");
        node["level"] = level;
        node["message"] = message;
        node["host_pid"] = Environment.ProcessId;
        return node.ToJsonString(Contracts.KompJson.Options);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try
            {
                _stream?.Flush();
                _stream?.Dispose();
                _fileGate?.Dispose();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or IOException)
            {
                // Already closed.
            }
        }
    }
}
