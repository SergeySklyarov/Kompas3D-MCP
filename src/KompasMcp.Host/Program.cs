using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Schema;
using KompasMcp.Domain.Journaling;
using KompasMcp.Domain.Schema;
using KompasMcp.Host.Catalog;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace KompasMcp.Host;

/// <summary>KompasMcp.Host: the only process that speaks MCP. stdout carries protocol frames and nothing
/// else — diagnostics go to stderr and to the JSONL log, because a stray log line on stdout breaks
/// the transport for the client.</summary>
public static class Program
{
    public const string ServerName = "kompas-mcp";

    /// <summary>Product version the client sees in <c>serverInfo.version</c>.</summary>
    /// <remarks>INVARIANT: taken from the assembly, i.e. from <c>Version</c> in Directory.Build.props — the
    /// same number as the release tag. The commit after '+' stays in the binary stamp, not in serverInfo.
    /// History: docs/decisions/releases.md#versioning</remarks>
    public static readonly string ServerVersion =
        (typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.0.0").Split('+')[0];

    public static async Task<int> Main(string[] args)
    {
        string? configPath;
        string? schemaOnlyDirectory;
        string? diagnosticPath;
        try
        {
            configPath = Argument(args, "--config");
            schemaOnlyDirectory = Argument(args, "--emit-schemas");
            diagnosticPath = Argument(args, "--diagnostic-package");
        }
        catch (ArgumentException ex)
        {
            StderrWriter.WriteLine(ex.Message);
            return 64;
        }

        var showSchemas = args.Contains("--print-schemas");
        var toolListing = args.Contains("--print-tool-listing");

        // The tool listing is pure catalog output: it needs neither config nor a Worker, so it is
        // answered before HostOptions is read — the same reason --emit-schemas is.
        // INVARIANT: the listing is written as UTF-8. The descriptions are Russian, and the console
        // default code page would mangle them — a generated file the next run cannot match.
        if (toolListing)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.Write(ToolListing.Markdown(ToolCatalog.All));
            return 0;
        }

        HostOptions options;
        try
        {
            options = HostOptions.Load(configPath);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            StderrWriter.WriteLine($"Не удалось прочитать конфигурацию: {ex.Message}");
            return 64;
        }

        if (schemaOnlyDirectory is not null)
        {
            return EmitSchemas(schemaOnlyDirectory);
        }

        // A schema that this build cannot fully interpret would silently accept input the client
        // believes is rejected, so it is a startup failure rather than a runtime surprise.
        foreach (var tool in ToolCatalog.All.Concat(CompactCatalog.Tools))
        {
            try
            {
                JsonSchemaValidator.AssertSchemaIsUnderstood(tool.InputSchema);
            }
            catch (InvalidOperationException ex)
            {
                StderrWriter.WriteLine($"Схема инструмента {tool.Name} непроверяема: {ex.Message}");
                return 65;
            }
        }

        if (showSchemas)
        {
            Console.WriteLine(JsonSerializer.Serialize(ToolCatalog.All.ToDictionary(t => t.Name, t => t.InputSchema), KompJson.Options));
            return 0;
        }

        // stderr is for the operator; the client reads the same problems in kompas_health and in the
        // CONFIG_INVALID refusal. Startup continues either way - see the Validate() remarks.
        foreach (var problem in options.Validate())
        {
            StderrWriter.WriteLine("конфигурация: " + problem.Message);
        }

        // The same builder the tool uses, reachable when the client cannot connect and the tool cannot
        // be called. It starts no Worker and no MCP loop, and it opens no Host log: the log it packs is
        // the one already on disk. History: docs/decisions/diagnostics.md#cli-key
        if (diagnosticPath is not null)
        {
            return WriteDiagnosticPackage(options, diagnosticPath);
        }

        using var log = HostLog.Open(options.LogPath);
        if (log.UnavailableReason is { } logProblem)
        {
            log.WriteStderr("предупреждение: " + logProblem);
        }

        log.Write("info", "host starting", new { version = ServerVersion, pid = Environment.ProcessId, roots = new { read_only = options.ReadOnlyRoots, writable = options.WritableRoots, export = options.ExportRoots } });

        // INVARIANT: ownership is NOT taken at start — a measured decision. MEASURED: an earlier Host
        // captured the journal before the transport came up and refused a second Host at `initialize`,
        // so the client lost ALL tools with no visible reason, and `tools/list` alone took the session.
        // Ownership comes only from an EXPLICIT `kompas_acquire_session` or a coordinated admission.
        // History: docs/decisions/host.md#ownership-model
        using var ownership = HostOwnership.Open(options.JournalPath);
        var update = UpdateCheck.Open(options, log);
        await using var session = new HostSession(options, ownership, log, update);

        var initialState = session.Status().Result as JsonObject;
        log.Write("info", "host waiting for session", new
        {
            journal = options.JournalPath,
            record = ownership.RecordPath,
            session_state = initialState?["session_state"]?.GetValue<string>(),
            can_acquire = initialState?["can_acquire"]?.GetValue<bool>(),
        });

        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(args);
        // stdout carries MCP frames, so the framework's console logger cannot be used: SDK errors
        // are routed to the JSONL log (and warnings to stderr) instead of being silenced.
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new HostLogProvider(log));
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
        builder.Services.AddMcpServer(serverOptions =>
        {
            serverOptions.ServerInfo = new Implementation { Name = ServerName, Title = "КОМПАС-3D MCP", Version = ServerVersion };
            // The release line is appended ONLY from the outcome already cached on disk: initialize must
            // not wait for the background check. History: docs/decisions/host.md#update-notice
            serverOptions.ServerInstructions = update.InstructionsLine is { } notice
                ? CompactCatalog.Instructions + "\n" + notice
                : CompactCatalog.Instructions;

            // The schemas in ToolCatalog are the contract: published verbatim and the same document the
            // Host validates against, so tools/list and validation cannot drift. The SDK-generated
            // schema cannot express additionalProperties:false, hence this registration.
            //
            // Capabilities starts null on a bare McpServerOptions, so the whole object is assigned.
            serverOptions.Capabilities = new ServerCapabilities { Tools = new ToolsCapability() };
            serverOptions.Handlers.ListToolsHandler = (request, cancellationToken) => ListTools(request, cancellationToken, log);
            serverOptions.Handlers.CallToolHandler = async (request, cancellationToken) => await CallToolAsync(session, log, request, cancellationToken).ConfigureAwait(false);
        }).WithStdioServerTransport();

        var host = builder.Build();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
        };

        try
        {
            // After the transport is set up and before the first frame is served: the request runs in
            // the background, so no client call ever waits for it.
            update.StartBackground();
            await host.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            // INVARIANT: transport end hands the session back by the SAME mechanism as an explicit
            // release. An earlier revision wrote `draining` before cleanup finished, and a second Host
            // read it as "free to take" while the first Worker still held COM. Cleanup is now confirmed
            // before the state becomes `free`. History: docs/decisions/host.md#transport-end
            await session.OnTransportEndAsync().ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>The tool list: the same catalog for the owner and for a waiting Host.</summary>
    /// <remarks>INVARIANT: the catalog does not depend on ownership. An earlier refusal arrived at
    /// <c>initialize</c>, leaving the second chat with ZERO tools. A refusal is not returned here either:
    /// an exception from this handler never reaches the client — the SDK replaces it with <c>-32603</c> —
    /// so refusals travel in the call envelope (<see cref="CallToolAsync"/>). Ownership is neither taken
    /// nor refreshed here.
    /// History: docs/decisions/host.md#listtools-no-ownership</remarks>
    private static ValueTask<ListToolsResult> ListTools(RequestContext<ListToolsRequestParams> request, CancellationToken cancellationToken, HostLog log)
    {
        _ = request;
        _ = cancellationToken;
        var published = CompactCatalog.Listing();
        log.Write("debug", "tools/list", new { tools = published.Count });

        // The mapping lives in McpToolFactory so the size guard measures exactly this listing.
        // History: docs/decisions/host.md#tools-list-size-guard
        var tools = McpToolFactory.CreateAll(published);

        return ValueTask.FromResult(new ListToolsResult { Tools = tools, NextCursor = null });
    }

    private static async ValueTask<CallToolResult> CallToolAsync(HostSession session, HostLog log, RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
    {
        var name = request.Params?.Name ?? string.Empty;
        var arguments = ToArgumentsObject(request.Params?.Arguments);
        var started = DateTimeOffset.UtcNow;

        ResultEnvelope<JsonNode?> envelope;
        try
        {
            // Routing, ownership and release are decided INSIDE HostSession: an ownership refusal must
            // arrive before any journal write and before COM, and only the place that creates the
            // journal and the Worker can guarantee that.
            envelope = await session.InvokeAsync(name, arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Client went away: report the state we know, do not invent a CAD outcome.
            envelope = new ResultEnvelope<JsonNode?>
            {
                Status = OperationStatus.Cancelled,
                Error = new ErrorDto(ErrorCodes.CancelNotConfirmed, "Запрос отменён клиентом; фактическое состояние модели не подтверждено.", RetryPolicy.AfterReconciliation, null, true, null),
            };
        }
        catch (Exception ex)
        {
            // Anything escaping the invoker must still come back as a contract envelope: a raw exception
            // would surface as a JSON-RPC error with no status, no operation_id and no error code — what
            // spec 2.2 forbids ("an exception is not the only error channel"). Type and message are
            // reported verbatim.
            log.Write("error", "tool call escaped the invoker", new { tool = name, type = ex.GetType().Name, message = ex.Message, stack = ex.StackTrace });
            envelope = new ResultEnvelope<JsonNode?>
            {
                Status = OperationStatus.Failed,
                OperationId = ReadOperationId(arguments),
                Verification = new VerificationDto(VerificationLevel.None, Array.Empty<NamedCheck>(), new[] { "outcome_of_partial_effects_unknown" }),
                Error = new ErrorDto(
                    ErrorCodes.VerificationFailed,
                    $"Необработанная ошибка сервера: {ex.GetType().Name}: {ex.Message}",
                    RetryPolicy.AfterReconciliation,
                    null,
                    true,
                    new JsonObject
                    {
                        // The first frames are the actionable part; the full stack is in the log.
                        ["exception"] = ex.GetType().Name,
                        ["stack_head"] = string.Join("\n", (ex.StackTrace ?? string.Empty).Split('\n').Take(6)),
                    }),
            };
        }

        log.Write("info", "tool call", new
        {
            tool = name,
            operation_id = envelope.OperationId,
            status = envelope.Status.ToString().ToLowerInvariant(),
            error = envelope.Error?.Code,
            // Both sides of the revision chain, so a stale expectation is traceable to the Worker's
            // payload or the Host's envelope.
            //
            // Read through ResultField(), never Result["key"]: a list-valued result is a JsonArray, and
            // indexing one by property name throws "The node must be of type 'JsonObject'".
            payload_revision = ResultField(envelope, "revision"),
            envelope_revision_after = envelope.RevisionAfter,
            duration_ms = (int)(DateTimeOffset.UtcNow - started).TotalMilliseconds,
        });

        var answer = BuildAnswer(envelope, name);

        // A measurement, not a decision: the next order shortens the biggest answers by number, not by
        // guess. `info` because the log has no level switch - a `debug` label would change nothing a
        // reader greps for, and the measurement is wanted on every call.
        log.Write("info", "answer size", new
        {
            tool = name,
            operation = OperationName(name, arguments),
            operation_id = envelope.OperationId,
            text_chars = answer.TextChars,
            text_chars_escaped = answer.TextCharsEscaped,
            image_bytes = answer.Image?.Length ?? 0,
        });

        var content = new System.Collections.Generic.List<ModelContextProtocol.Protocol.ContentBlock>
        {
            // Both the human summary and the machine envelope travel in the TEXT block, not only in
            // structuredContent: MEASURED, a client that builds model-visible content from text blocks
            // ONLY would leave the agent with no document_id, no revision, no error code, no
            // measurement. MCP 2025-06-18 asks a tool returning structured content to also return the
            // serialized JSON in a text block. History: docs/decisions/host.md#text-block-envelope
            new ModelContextProtocol.Protocol.TextContentBlock { Text = answer.Text },
        };

        if (answer.Image is { Length: > 0 } image)
        {
            content.Add(ModelContextProtocol.Protocol.ImageContentBlock.FromBytes(image, answer.ImageMimeType));
        }

        return new CallToolResult
        {
            Content = content,
            // The full envelope also goes out as structuredContent so a client never has to parse the
            // text summary to act on a revision or an error code.
            StructuredContent = answer.Structured.RootElement,
            IsError = envelope.Status is OperationStatus.Failed or OperationStatus.OutcomeUnknown,
        };
    }

    /// <summary>What one answered call delivers, built in one place so the text block, its parsed twin
    /// and the image block cannot disagree.</summary>
    /// <param name="TextChars">Length of <paramref name="Text"/>.</param>
    /// <param name="TextCharsEscaped">Length of the same text under the default JSON encoder.</param>
    internal sealed record ToolAnswer(
        string Text,
        JsonDocument Structured,
        byte[]? Image,
        string ImageMimeType,
        int TextChars,
        int TextCharsEscaped);

    /// <summary>Text-block serializer: a non-ASCII character goes out as itself, not as <c>\uXXXX</c>.</summary>
    /// <remarks>INVARIANT: the block is JSON inside a JSON-RPC frame for a model, never HTML in a browser,
    /// so HTML-safe escaping buys nothing here and costs four to six characters per letter.
    /// History: docs/decisions/host.md#text-block-unescaped</remarks>
    private static readonly JsonSerializerOptions TextBlockJson = new()
    {
        // The tree is already built, so only the encoder and the indentation are decided here; a number
        // keeps the token text it was parsed with (12.50, 1E+21).
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The same tree under the default encoder: the size the answer would have had.</summary>
    private static readonly JsonSerializerOptions EscapedTextJson = new() { WriteIndented = false };

    internal static ToolAnswer BuildAnswer(ResultEnvelope<JsonNode?> envelope, string toolName)
    {
        var json = JsonSerializer.SerializeToNode(envelope, KompJson.Options) ?? JsonValue.Create("null");
        var summary = Summarize(toolName, envelope);

        // INVARIANT: the image goes as a separate MCP image block, never as base64 inside the result.
        // MEASURED: some clients build model-visible content from TEXT blocks only and park
        // structuredContent where the model never sees it, so base64 there would arrive as a huge wall
        // of text. The field is removed from the structure because the block already delivered it.
        // History: docs/decisions/host.md#image-block
        byte[]? image = null;
        var imageMimeType = "application/octet-stream";
        if (json is JsonObject envelopeNode && envelopeNode["result"] is JsonObject resultNode)
        {
            if (resultNode["image_base64"] is JsonNode base64Node)
            {
                image = Convert.FromBase64String(base64Node.GetValue<string>());
                resultNode.Remove("image_base64");
            }

            if (resultNode["mime_type"]?.GetValue<string>() is { Length: > 0 } declaredMime)
            {
                imageMimeType = declaredMime;
            }
        }

        // The ONE place the answer becomes text: both the text block and structuredContent are parsed
        // from THIS string, so a value rejected by a strict client is removed once, not per tool.
        // History: docs/decisions/host.md#lossless-json
        KompJson.NormalizeNegativeZero(json);
        var jsonText = json.ToJsonString(TextBlockJson);
        var text = summary + "\n" + jsonText;

        // Both lengths are string lengths of the SAME text under two encoders, so their difference is
        // the escaping cost and nothing else.
        return new ToolAnswer(
            text,
            JsonDocument.Parse(jsonText),
            image,
            imageMimeType,
            text.Length,
            summary.Length + 1 + json.ToJsonString(EscapedTextJson).Length);
    }

    /// <summary>The operation a <c>kompas_run</c> call reached: the same argument the dispatcher reads.</summary>
    private static string? OperationName(string toolName, JsonObject arguments) =>
        string.Equals(toolName, CompactCatalog.RunTool, StringComparison.Ordinal)
            ? JsonScalars.ReadString(arguments["id"])
            : null;

    private static string? ReadOperationId(JsonObject arguments) => JsonScalars.ReadString(arguments["operation_id"]);

    /// <summary>Read a field of the result only when the result actually is an object. Log lines must not be
    /// able to fail a call: results are objects for reads of one entity and arrays for listings.</summary>
    private static string? ResultField(ResultEnvelope<JsonNode?> envelope, string field) =>
        envelope.Result is JsonObject obj ? JsonScalars.ReadString(obj[field]) ?? JsonScalars.ReadLong(obj[field])?.ToString() : null;

    private static JsonObject ToArgumentsObject(IDictionary<string, JsonElement>? arguments)
    {
        var node = new JsonObject();
        if (arguments is null)
        {
            return node;
        }

        foreach (var pair in arguments)
        {
            node[pair.Key] = JsonNode.Parse(pair.Value.GetRawText());
        }

        return node;
    }

    private static string Summarize(string tool, ResultEnvelope<JsonNode?> envelope)
    {
        var parts = new List<string> { $"{tool}: {envelope.Status.ToString().ToLowerInvariant()}" };

        if (envelope.Error is { } error)
        {
            parts.Add($"{error.Code} — {error.Message} (повтор: {error.RetryPolicy.ToString().ToLowerInvariant()})");
        }

        if (envelope.RevisionAfter is long revision)
        {
            parts.Add($"rev {revision}");
        }

        if (envelope.Verification is { } verification)
        {
            parts.Add($"verified: {verification.Level.ToString().ToLowerInvariant()}");
        }

        if (envelope.Warnings.Count > 0)
        {
            parts.Add(string.Join("; ", envelope.Warnings));
        }

        return string.Join(" | ", parts);
    }

    private static int EmitSchemas(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            // The answer schemas live in their own subfolder: `schemas/<tool>.json` is the INPUT contract
            // every delivery instrument compares with what tools/list publishes, and a second document in
            // that file would break that comparison. History: docs/decisions/contracts.md#output-schema-depth
            var answerDirectory = Path.Combine(directory, "output");
            Directory.CreateDirectory(answerDirectory);
            foreach (var tool in ToolCatalog.All.Concat(CompactCatalog.Tools))
            {
                var answer = OutputSchemas.For(tool);
                answer["$schema"] = Sch.Draft;
                File.WriteAllText(
                    Path.Combine(answerDirectory, tool.Name + ".json"),
                    answer.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

                if (CompactCatalog.IsCompactTool(tool.Name))
                {
                    continue;
                }

                var schema = (JsonObject)tool.InputSchema.DeepClone();
                schema["$schema"] = Sch.Draft;
                File.WriteAllText(Path.Combine(directory, tool.Name + ".json"), schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }

            StderrWriter.WriteLine($"Записано схем: {ToolCatalog.All.Count} в {directory}, ответов: {ToolCatalog.All.Count + CompactCatalog.Tools.Count} в {answerDirectory}");
            return 0;
        }
        catch (IOException ex)
        {
            StderrWriter.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>Builds the package for the <c>--diagnostic-package</c> key: the same builder the tool
    /// uses, without a client, a Worker or an MCP loop.</summary>
    /// <remarks>Exit codes: 0 written, 64 bad argument, 73 write refused — path policy, existing file or
    /// medium. The messages go to stderr, never to stdout, which carries MCP frames.
    /// History: docs/decisions/diagnostics.md#cli-key</remarks>
    private static int WriteDiagnosticPackage(HostOptions options, string destination)
    {
        try
        {
            var package = Diagnostics.DiagnosticPackage.Build(options, destination, allowOverwrite: false);
            StderrWriter.WriteLine(
                $"Пакет диагностики записан: {package.Path}, {package.SizeBytes} байт, sha256 {package.Sha256}");
            return 0;
        }
        catch (KompasContractException ex)
        {
            StderrWriter.WriteLine(ex.Message);
            return ex.Code == ErrorCodes.InvalidArgument ? 64 : 73;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            StderrWriter.WriteLine($"Пакет диагностики не записан: {ex.Message}");
            return 73;
        }
    }

    /// <summary>Value of <paramref name="name"/>, or <c>null</c> when the flag is not present.</summary>
    /// <remarks>INVARIANT: a flag that needs a value never degrades to "not present". MEASURED: a bare
    /// <c>--emit-schemas</c> started the server, wrote no schema and answered 0, so a wrong call looked
    /// successful. History: docs/decisions/host.md#cli-args</remarks>
    /// <exception cref="ArgumentException">The flag is present without a value: it is the last argument,
    /// or the next argument is itself a flag.</exception>
    internal static string? Argument(string[] args, string name)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Аргумент {name} требует значения: он последний или следующий аргумент начинается с «--».");
            }

            return args[i + 1];
        }

        return null;
    }
}
