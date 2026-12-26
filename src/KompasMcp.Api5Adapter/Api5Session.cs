using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Api5Adapter.Com;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Applications;
using KompasMcp.Domain.Documents;
using KompasMcp.Domain.Drawings;
using KompasMcp.Domain.Files;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.Paths;
using KompasMcp.Domain.Com;

namespace KompasMcp.Api5Adapter;

/// <summary>One KOMPAS instance the Worker owns or is attached to, plus the documents registered
/// against it. Every method must run on the Worker's single STA thread.</summary>
/// <remarks>INVARIANT: a document is addressed by server UUID, never by "the active tab"; revisions are
/// server-side counters; COM references are held here and released on close (spec 1.6).
/// History: docs/decisions/adapter-core.md#session-identity-rules</remarks>
public sealed partial class Api5Session : IDisposable
{
    private readonly Dictionary<string, DocumentEntry> _documents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ApplicationEntry> _applications = new(StringComparer.Ordinal);

    public KompasMcp.Domain.References.ReferenceRegistry References { get; } = new();

    /// <summary>Age of this session, the ordinal of the current extrusion and how many extrusions have
    /// been refused by <c>Create() = false</c> in it.</summary>
    /// <remarks>MEASURED: one <see cref="Api5Session"/> lives for the whole Worker process, so the clock
    /// measures the age of the CAD session rather than of one command. These three numbers are what
    /// separates "this configuration is refused" from "this session has gone stale": the same call at
    /// ordinal 5 of a fresh session and at ordinal 400 of a long one is the discriminating comparison,
    /// and a failure message cannot carry it.
    /// History: docs/decisions/adapter-features.md#create-false-snapshot</remarks>
    private readonly System.Diagnostics.Stopwatch _sessionClock = System.Diagnostics.Stopwatch.StartNew();

    private int _extrudeOrdinal;
    private int _extrudeCreateFalseCount;

    /// <summary>Ordinal of the current native-hole operation in this session, for its refusal snapshot.</summary>
    private int _holeOrdinal;

    public bool IsConnected => _applications.Count > 0;

    /// <summary>Journal hook of the process that owns the session, for facts a caller cannot see.</summary>
    public Action<string>? Warn { get; set; }

    /// <summary>Root policy for files the MODEL names (a table-file path), not for client arguments.</summary>
    /// <remarks>INVARIANT: a path outside these roots is refused before any existence check or read.
    /// The policy is set from the Worker's configured roots; empty means fail closed.
    /// History: docs/decisions/part-ops.md#table-implemented</remarks>
    public PathPolicy PatternFilePolicy { get; set; } =
        new(Array.Empty<string>(), Array.Empty<string>());

    public IReadOnlyCollection<ApplicationEntry> Applications => _applications.Values;

    public IReadOnlyCollection<DocumentEntry> Documents => _documents.Values;

    public DocumentEntry RequireDocument(string documentId)
    {
        if (!_documents.TryGetValue(documentId, out var document))
        {
            throw new KompasContractException(
                ErrorCodes.DocumentNotFound,
                $"Документ '{documentId}' не зарегистрирован в этой сессии сервера. Сессия видит ТОЛЬКО " +
                "документы того экземпляра КОМПАС, к которому подключена: файл, открытый в ДРУГОМ экземпляре " +
                "(другое окно КОМПАС), здесь не появится — его нужно открыть через kompas_open_document или " +
                "подключиться к тому экземпляру.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = documentId,
                    ["known_documents"] = _documents.Keys.ToArray(),
                    ["scope"] = "сессия видит документы только своего экземпляра КОМПАС",
                });
        }

        ApplyExternalChangeMark(document);
        return document;
    }

    /// <summary>Applies the mark the event handler raised, if there is one to apply.</summary>
    /// <remarks>INVARIANT: one burst of events bumps the revision by one and makes the save state an external
    /// change, exactly like the fingerprint path; old references stop resolving because the revision moved.
    /// MEASURED: our own rebuild raises the same event, so the handler drops it inside the own window and
    /// nothing is left to apply here.
    /// History: docs/decisions/adapter-core.md#document-events</remarks>
    private void ApplyExternalChangeMark(DocumentEntry document)
    {
        if (!document.Events.TryTake())
        {
            return;
        }

        BumpRevision(document, "external.events", invalidateAll: true);

        // After BumpRevision, which names an ordinary mutation: what arrived here came from outside.
        document.SaveState = DocumentSaveTracking.AfterExternalChange();

        // BumpRevision took the new fingerprint and counted the change as OUR own, so the fingerprint
        // comparison can no longer report it: the note travels to the next context read instead.
        document.ExternalChangePending = true;
    }

    public DocumentEntry TryFindDocumentByPath(string normalizedPath)
    {
        foreach (var document in _documents.Values)
        {
            if (document.Path is not null && PathsEqual(document.Path, normalizedPath)
                && StillOpenInKompas(document))
            {
                return document;
            }
        }

        return null!;
    }

    /// <summary>Whether the document the registry holds is still open in KOMPAS.</summary>
    /// <remarks>INVARIANT: a registry entry outlives the document itself — a file closed by another client
    /// or in the KOMPAS window keeps its id, and only the kernel's answer tells the two apart. MEASURED: a
    /// closed document answers <c>GetPart(-1) = null</c> (and <c>IsDetail() = false</c>), so the root part
    /// is the probe. Treating such an entry as "already open" is what answered a re-open of the same path
    /// with a dead document instead of opening the file.
    /// History: docs/decisions/adapter-core.md#stale-document-id</remarks>
    private static bool StillOpenInKompas(DocumentEntry document)
    {
        if (document.Document is null)
        {
            // A drawing or a specification carries its own handle; no root part exists to ask.
            return document.Drawing is not null || document.Drawing7 is not null
                || document.SpecificationDocument is not null;
        }

        try
        {
            return document.Document.GetPart(-1) is not null;
        }
        catch (Exception ex) when (ex is InvalidCastException or COMException)
        {
            return false;
        }
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------------------------------------
    // Connection
    // ---------------------------------------------------------------------------------------------

    /// <summary>Attach to an existing instance or launch a new one, and prove which process the returned
    /// object belongs to (spec 1.6): a launch not attributable to exactly one new PID is refused.</summary>
    public ApplicationEntry Connect(ConnectCommand command)
    {
        if (command.Mode == ConnectMode.Launch)
        {
            return Launch(command);
        }

        return Attach(command);
    }

    /// <summary>Applies the requested visibility and records the document mode from the OBSERVED result.</summary>
    /// <remarks>INVARIANT: <c>launch</c> applies either value (the instance is ours); <c>attach</c> — true
    /// shows, false is NOT applied (another user's window is not hidden). Documents inherit the
    /// application's actual visibility, not "hidden by default".
    /// History: docs/decisions/adapter-core.md#session-compaction</remarks>
    private ApplicationEntry WithVisibility(ApplicationEntry entry, ConnectMode mode, bool makeVisible)
    {
        if (mode == ConnectMode.Attach && !makeVisible)
        {
            var current = entry.Observe();
            entry.DocumentsVisible = current.Visible;
            return entry;
        }

        entry.Window = ApplyApplicationVisibility(entry.Application, makeVisible);
        entry.DocumentsVisible = entry.Window.Visible;
        return entry;
    }

    private ApplicationEntry Launch(ConnectCommand command)
    {
        var serverType = Type.GetTypeFromProgID(KompasProgId, throwOnError: false)
            ?? throw new KompasContractException(
                ErrorCodes.ComRegistrationError,
                $"ProgID '{KompasProgId}' не зарегистрирован: КОМПАС недоступен для COM.");

        var serverProcess = KompasServerRegistration.ResolveProcess(KompasProgId);
        var before = KompasInteropResolver.SnapshotProcessIds(serverProcess.ProcessName);
        object created;
        try
        {
            created = Activator.CreateInstance(serverType)
                ?? throw new KompasContractException(
                    ErrorCodes.LicenseUnavailable,
                    "Activator.CreateInstance вернул null: запуск КОМПАС не состоялся (лицензия или сессия пользователя).");
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ComHResult.IsRegistrationFailure(ex.HResult) ? ErrorCodes.ComRegistrationError : ErrorCodes.ApplicationDisconnected,
                $"Запуск КОМПАС не удался: {ex.Message}",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult);
        }

        var after = KompasInteropResolver.SnapshotProcessIds(serverProcess.ProcessName);
        var appeared = after.Except(before).ToArray();

        // Two ways to bind the object to a process; at least one must succeed (P0.4).
        var pid = ResolveProcessId(created, appeared);
        if (pid is null)
        {
            throw new KompasContractException(
                ErrorCodes.AmbiguousApplication,
                $"Запущен КОМПАС, но привязать объект к PID не удалось (процессов " +
                $"'{serverProcess.ProcessName}' появилось: {appeared.Length}). " +
                "Сеанс не регистрируется: дальше команды могли бы уйти не в тот экземпляр.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["new_process_ids"] = appeared,
                    ["kompas_process_name"] = serverProcess.ProcessName,
                    ["kompas_process_name_source"] = serverProcess.Source,
                });
        }

        return WithVisibility(
            Register(created, pid.Value, ApplicationOwnership.Launched, "launch"),
            ConnectMode.Launch, command.MakeVisible);
    }

    private ApplicationEntry Attach(ConnectCommand command)
    {
        // Scoped to the ProgID this adapter can drive: one running KOMPAS also registers its API7 CLSID,
        // which would look like a second instance. Every matching ROT entry is a candidate, including ones
        // whose COM object failed to bind or whose PID cannot be resolved: filtering them out made an
        // unattributable instance vanish and an implicit attach then picked the first one.
        // History: docs/decisions/adapter-core.md#session-compaction
        var entries = RunningObjectTable.EnumerateKompasEntries(KompasProgId);
        var candidates = entries
            .Select(e => (Entry: e, Pid: e.Object is null ? null : ProcessIdOf(e.Object)))
            .ToList();

        if (candidates.Count == 0)
        {
            // Report the unfiltered ROT total AND the running KOMPAS processes: "the process is not
            // running" and "it runs but is not registered in the ROT" are different diagnoses, and
            // without both the refusal is unfalsifiable. The refusal code is NOT
            // AMBIGUOUS_APPLICATION — zero instances is "not found", not "ambiguous".
            var (total, names) = RunningObjectTable.EnumerateAllEntries();
            var serverProcess = KompasServerRegistration.ResolveProcess(KompasProgId);
            var kompasProcesses = KompasInteropResolver.SnapshotProcessIds(serverProcess.ProcessName);
            var refusal = AttachDiagnosis.NoInstance(kompasProcesses.Length, total, entries.Count);

            throw new KompasContractException(
                refusal.Code,
                refusal.Message,
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["reason"] = refusal.ReasonCode,
                    ["kompas_process_ids"] = kompasProcesses,
                    ["kompas_process_name"] = serverProcess.ProcessName,
                    ["kompas_process_name_source"] = serverProcess.Source,
                    ["rot_entries_matching_kompas"] = entries.Count,
                    ["rot_total_entries"] = total,
                    // A COUNT, never the names: a foreign ROT entry is somebody else's document (a PDF, a
                    // project) and its file name is not the diagnosis. The count is what tells "the table
                    // holds other things" apart from "the table is empty".
                    // History: docs/decisions/adapter-core.md#attach-diagnosis-no-foreign-names
                    ["rot_other_entries"] = names.Count,
                });
        }

        if (command.ProcessId is int wanted)
        {
            var match = candidates.FirstOrDefault(c => c.Pid == wanted);
            if (match.Entry?.Object is null)
            {
                throw new KompasContractException(
                    ErrorCodes.AmbiguousApplication,
                    $"Среди экземпляров КОМПАС нет процесса {wanted} (наблюдены: " +
                    string.Join(", ", candidates.Select(c => c.Pid?.ToString() ?? "не атрибутирован")) + ").",
                    RetryPolicy.SameOperationId,
                    details: new Dictionary<string, object?>
                    {
                        ["requested_process_id"] = wanted,
                        ["observed_process_ids"] = candidates.Select(c => c.Pid).ToArray(),
                    });
            }

            return WithVisibility(
                Register(match.Entry.Object, match.Pid!.Value, ApplicationOwnership.Attached, "attach"),
                ConnectMode.Attach, command.MakeVisible);
        }

        var distinctPids = candidates.Select(c => c.Pid).Distinct().Count();
        if (candidates.Count > 1 || distinctPids > 1)
        {
            throw new KompasContractException(
                ErrorCodes.AmbiguousApplication,
                $"Найдено {candidates.Count} экземпляров КОМПАС (PID: {string.Join(", ", candidates.Select(c => c.Pid?.ToString() ?? "?"))}). " +
                "Нужен явный process_id: выбирать «первый попавшийся» запрещено.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["candidates"] = candidates.Select(c => c.Entry.DisplayName).ToArray(),
                    ["process_ids"] = candidates.Select(c => c.Pid).ToArray(),
                });
        }

        var only = candidates[0];
        if (only.Pid is null)
        {
            throw new KompasContractException(
                ErrorCodes.AmbiguousApplication,
                "Единственный экземпляр не удаётся сопоставить с процессом; attach без привязки к PID не регистрируется.",
                RetryPolicy.SameOperationId);
        }

        return WithVisibility(
            Register(only.Entry.Object!, only.Pid.Value, ApplicationOwnership.Attached, "attach"),
            ConnectMode.Attach, command.MakeVisible);
    }

    private int? ResolveProcessId(object kompasObject, int[] newlyAppeared)    {
        if (newlyAppeared.Length == 1)
        {
            return newlyAppeared[0];
        }

        return ProcessIdOf(kompasObject);
    }

    /// <summary>PID behind the application's main window; null while the instance is headless, which is
    /// exactly when the process-diff route has to carry the attribution.</summary>
    public static int? ProcessIdOf(object kompasObject)
    {
        try
        {
            if (kompasObject is not KompasObject app)
            {
                return null;
            }

            var raw = app.ksGetHWindow();
            var handle = new IntPtr(raw);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            NativeMethods.GetWindowThreadProcessId(handle, out var processId);
            return processId == 0 ? null : (int)processId;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private ApplicationEntry Register(object comObject, int processId, ApplicationOwnership ownership, string connectedAs)
    {
        if (comObject is not KompasObject app)
        {
            throw new KompasContractException(
                ErrorCodes.ComRegistrationError,
                "Объект не приводитесь к KompasObject — версия или разрядность не те.");
        }

        var (version, versionReason) = ReadVersion(app);
        var (name, nameReason) = ReadApplicationName(app);
        var identity = new ApplicationBlockDto
        {
            ApplicationName = name,
            ApplicationVersion = version,
            InteropDirectory = KompasInteropResolver.ResolvedDirectory,
            InstallRoot = KompasInteropResolver.InstallRoot,
            // INVARIANT: a value that was not read is null WITH its reason - "unknown" is not a version.
            UnavailableReason = version is not null && name is not null
                ? null
                : string.Join("; ", new[] { versionReason, nameReason }.Where(r => r is not null)),
            Source = "ksGetSystemVersion + IApplication.ApplicationName, прочитано при kompas_connect",
        };

        var entry = new ApplicationEntry(
            Guid.NewGuid().ToString("N"),
            app,
            processId,
            ownership,
            connectedAs,
            version ?? "unknown",
            identity);

        _applications[entry.Id] = entry;
        return entry;
    }

    public const string KompasProgId = "KOMPAS.Application.5";

    /// <summary>Run one CAD call with KOMPAS's interactive messages hidden, then restore the previous rule.</summary>
    /// <remarks>DOC: <c>iapplication_hidemessage.html</c> — «HideMessage - Скрывать/показывать сообщения», and
    /// note 1 requires re-arming after the command, otherwise the messages stay suppressed for the operator;
    /// <c>kshidemessageenum.html</c> — ksShowMessage / ksHideMessageYes / ksHideMessageNo.
    /// MEASURED: opening an associative drawing whose model file is missing left a modal question up, and the
    /// Worker stayed inside the call for the whole 40 s budget without an answer.
    /// CHOICE: ksHideMessageNo, not ksHideMessageYes — the same page says Yes answers «Да» (saving the source
    /// and rebuilding), and saving the CLIENT'S file is a side effect this server must not take silently;
    /// the rebuilds this server needs are its own explicit calls. LIMIT: a prompt whose «Да» was the wanted
    /// answer is answered «Нет», and the call's own answer is what shows the consequence.
    /// History: docs/decisions/drawings.md#no-modal-dialogs</remarks>
    public T WithMessagesHidden<T>(Func<T> work)
    {
        var suppressed = new List<(IApplication Api7, ksHideMessageEnum Before)>();
        foreach (var entry in _applications.Values)
        {
            try
            {
                if (entry.Application.ksGetApplication7() is not IApplication api7)
                {
                    continue;
                }

                var before = api7.HideMessage;
                api7.HideMessage = ksHideMessageEnum.ksHideMessageNo;
                suppressed.Add((api7, before));
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or FileNotFoundException or MissingMethodException)
            {
                // INVARIANT: suppression is AUXILIARY - a failure to set it never fails the CAD call it
                // was meant to protect; "not suppressed" is the absence of the entry, not a claim.
            }
        }

        try
        {
            return work();
        }
        finally
        {
            foreach (var (api7, before) in suppressed)
            {
                try
                {
                    api7.HideMessage = before;
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException
                                           or FileNotFoundException or MissingMethodException)
                {
                    // The instance is gone: its rule cannot matter any more.
                }
            }
        }
    }

    private static (string? Version, string? Reason) ReadVersion(KompasObject app)
    {
        try
        {
            int major = 0, minor = 0, build = 0, revision = 0;
            app.ksGetSystemVersion(out major, out minor, out build, out revision);
            return ($"{major}.{minor}.{build}.{revision}", null);
        }
        catch (Exception ex) when (ex is COMException or MissingMethodException)
        {
            return (null, "ksGetSystemVersion не прочитался: " + ex.Message);
        }
    }

    /// <summary>The application name the product itself reports, or null with the reason it could not be
    /// read.</summary>
    /// <remarks>DOC: <c>iapplication_applicationname.html</c> - «ApplicationName = Object.ApplicationName(
    /// FullName )», FullName TRUE is «полное отображаемое имя приложения в заголовке окна Компас»; the
    /// route from API5 is the documented <c>KompasObject.ksGetApplication7()</c>
    /// (<c>kompasobject_ksgetapplication7.html</c>). INVARIANT: the name is READ, never composed from a
    /// literal - one build serves both v24 and v25, and a constant would name the wrong version.
    /// History: docs/decisions/kompas-v25.md#report-version</remarks>
    private static (string? Name, string? Reason) ReadApplicationName(KompasObject app)
    {
        try
        {
            if (app.ksGetApplication7() is not IApplication application7)
            {
                return (null, "ksGetApplication7() не дал IApplication: имя приложения читать нечем");
            }

            var name = application7.get_ApplicationName(true);
            return string.IsNullOrWhiteSpace(name)
                ? (null, "IApplication.ApplicationName вернул пустую строку")
                : (name, null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException)
        {
            return (null, "IApplication.ApplicationName не прочитался: " + ex.Message);
        }
    }

    /// <summary>Detach from a session; an attached KOMPAS is left running because it is the user's
    /// process, while an owned instance is stopped without leaving it behind.</summary>
    /// <remarks>MEASURED: <c>Quit()</c> returns at once and does NOT wait for the instance to exit; an
    /// unsaved document left <c>KOMPAS.exe</c> alive on a "save changes?" window. The DOCUMENTED
    /// <c>IKompasDocument.Close(kdDoNotSaveChanges)</c> before <c>Quit()</c> ended it; suppressing dialogs
    /// did not. DOC: ikompasdocument_close.html. History: docs/decisions/host.md#shutdown-no-orphans</remarks>
    /// <param name="copies">Where a rescue copy of an unsaved document goes; <c>null</c> - no copy is
    /// taken and the caller names that choice. <paramref name="budget"/> bounds the whole sequence.</param>
    public OwnedShutdownReport? Disconnect(
        string applicationId, bool closeOwnedApplication, DocumentControlCopies? copies = null,
        SessionEndBudget? budget = null)
    {
        if (!_applications.TryGetValue(applicationId, out var application))
        {
            throw new KompasContractException(ErrorCodes.ApplicationDisconnected, $"Сеанс '{applicationId}' не найден.");
        }

        // An instance this server LAUNCHED is stopped through its documented shutdown — and only such an
        // instance: killing the user's KOMPAS is forbidden (spec 1.6).
        if (closeOwnedApplication && application.Ownership == ApplicationOwnership.Launched)
        {
            return ShutdownOwned(application, copies, budget);
        }

        foreach (var document in _documents.Values.Where(d => d.ApplicationId == applicationId).ToArray())
        {
            DropDocument(document);
        }

        try
        {
            // An ATTACHED instance is the user's process: nothing is quit, nothing is killed.
        }
        finally
        {
            if (_api7Bridges.Remove(applicationId, out var bridge))
            {
                bridge.ReleaseAll();
            }

            ComApartment.Release(application.Application);
            _applications.Remove(applicationId);
        }

        return null;
    }

    /// <summary>Stop an instance this server launched without leaving it behind: rescue copy, the
    /// DOCUMENTED close-without-save for every document, then <c>Quit()</c>, and LAST the one PID.</summary>
    /// <remarks>INVARIANT: the rescue copy is written BEFORE the close; the client's own file is never the
    /// target. INVARIANT: the documents saved and closed are those of EVERY entry bound to the ended
    /// process, not only of the launched one. INVARIANT: the whole sequence fits
    /// <see cref="SessionEndBudget"/>, or the Host would kill the Worker before it terminates its own
    /// instance's PID; the budget bounds the rescue loop and the close alike, and what it cuts short is NAMED.
    /// History: docs/decisions/host.md#shutdown-no-orphans, #shutdown-many-docs</remarks>
    public OwnedShutdownReport ShutdownOwned(
        ApplicationEntry application, DocumentControlCopies? copies, SessionEndBudget? budget = null)
    {
        var clock = budget ?? new SessionEndBudget();
        var rescued = new List<OwnedShutdownRescue>();
        var problems = new List<string>();
        // INVARIANT: the entry is not the unit here, the PROCESS is: an entry attached to this launched PID
        // holds documents that the Quit() below ends as surely as this entry's own. MEASURED: rescuing by
        // entry rescued only the launched entry's documents and let the attached entry's unsaved work die.
        // History: docs/decisions/host.md#client-shutdown
        var entries = SessionEndProcess.EndingWith(
            application.ProcessId,
            _applications.Values.Select(a => new SessionApplication(
                a.Id, a.ProcessId, a.Ownership == ApplicationOwnership.Launched)));
        var mine = _documents.Values
            .Where(d => entries.Any(entry => string.Equals(entry.ApplicationId, d.ApplicationId, StringComparison.Ordinal)))
            .ToArray();
        var skippedByBudget = 0;

        // (а) Rescue copy of every document that still carries unsaved changes, WHILE the budget allows.
        // The FILE the client opened is not touched: the copy goes through the documented SaveAs into
        // the service path.
        var rescueClock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var document in mine)
        {
            if (!IsDirty(document))
            {
                continue;
            }

            if (copies is null)
            {
                rescued.Add(new OwnedShutdownRescue(document.Id, null,
                    "каталог служебных копий не задан: спасательная копия не снята, правки теряются"));
                continue;
            }

            if (!clock.CanRescueMore)
            {
                // A copy that would not fit is NOT started: the Worker must reach its own exit before the
                // Host's window ends, and a half-written copy is worse than a NAMED absence. Which
                // documents were skipped is stated, not left to be inferred from a missing file.
                skippedByBudget++;
                rescued.Add(new OwnedShutdownRescue(document.Id, null, OwnedShutdownRescue.BudgetExhausted));
                continue;
            }

            var folderProblem = copies.EnsureRescueFolder();
            if (folderProblem is not null)
            {
                rescued.Add(new OwnedShutdownRescue(document.Id, null, folderProblem));
                continue;
            }

            var target = copies.RescuePath(document.Id, document.Kind, DateTimeOffset.UtcNow);
            if (target is null)
            {
                // INVARIANT: no copy rather than a copy whose name states a kind the document has not.
                // MEASURED: a drawing rescued as ".m3d" was opened correctly but not found by its
                // extension - the client searched for the drawing's own extension.
                rescued.Add(new OwnedShutdownRescue(document.Id, null,
                    $"спасательная копия НЕ снята: у вида документа '{document.Kind}' нет документированного " +
                    "расширения, а прежнее '.m3d' не подставляется (правки теряются)"));
                continue;
            }

            var (ok, reason) = RescueCopyTo(document, target);
            rescued.Add(new OwnedShutdownRescue(document.Id, ok ? target : null, ok ? null : reason));
        }

        var rescueMs = rescueClock.ElapsedMilliseconds;

        // (б) Close every document through the documented close-without-save, so Quit() finds nothing
        // to ask about. MEASURED: this is the step that makes the difference — the dialog appears for a
        // document that is still open and modified when Quit() runs. INVARIANT: the close is bounded by
        // the SAME budget: it grows with the number of documents just as the copies do, and a close that
        // would not fit is stopped — the instance is then taken down by its own PID, because nobody can
        // answer the dialog the close prevents.
        var closeClock = System.Diagnostics.Stopwatch.StartNew();
        var closeSkippedByBudget = 0;
        foreach (var document in mine)
        {
            ReleaseDocumentViews(document);
            References.InvalidateDocument(document.Id, ReleaseComPayload);
            if (clock.Exhausted)
            {
                // `alreadyClosed: true` here means "do NOT run a close route": the document is left OPEN
                // on purpose, because a close that does not fit the budget is what the budget forbids.
                closeSkippedByBudget++;
                DropDocument(document, alreadyClosed: true);
                continue;
            }

            var close = CloseDiscarding(document);
            if (close.Note is not null)
            {
                problems.Add($"документ {document.Id}: {close.Note}");
            }

            DropDocument(document, alreadyClosed: true);
        }

        if (closeSkippedByBudget > 0)
        {
            problems.Add($"документов не закрыто из-за бюджета завершения: {closeSkippedByBudget}; "
                + "Quit() может спросить о сохранении, поэтому экземпляр завершается по своему PID");
        }

        var closeMs = closeClock.ElapsedMilliseconds;

        // INVARIANT: every cached API7 view of the ending process is released BEFORE Quit(); a container
        // left in the bridge would be released against a process that is already gone.
        foreach (var entry in entries)
        {
            if (_api7Bridges.Remove(entry.ApplicationId, out var bridge))
            {
                bridge.ReleaseAll();
            }
        }

        // (г) Quit() — the documented shutdown of an instance this server started.
        var quitClock = System.Diagnostics.Stopwatch.StartNew();
        var quitIssued = false;
        try
        {
            application.Application.Quit();
            quitIssued = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            problems.Add("Quit() бросил: " + Describe(ex));
        }

        // LAST RESORT. Quit() is asynchronous and answers at once, so "the call returned" says nothing
        // about the process. Only the PID THIS session launched is ever terminated (spec 1.6 forbids
        // killing by name and forbids touching an attached instance). INVARIANT: an already spent budget
        // does not wait at all - waiting is what would let the Host kill the Worker before this step.
        var processId = application.ProcessId;
        var exitWaitMs = clock.Exhausted ? 0 : KompasExitWaitMs;
        var exited = WaitForProcessExit(processId, exitWaitMs);
        var killed = false;
        if (!exited && processId is int pid)
        {
            killed = TryKillProcess(pid);
            if (killed)
            {
                exited = WaitForProcessExit(pid, KilledExitWaitMs);
            }
        }

        var quitMs = quitClock.ElapsedMilliseconds;

        // Every entry of the ended process loses its COM object here, not just the one that was asked for:
        // leaving the others registered would point them at a process that is gone, and their documents are
        // already closed above. History: docs/decisions/host.md#client-shutdown
        foreach (var entry in entries)
        {
            if (_applications.TryGetValue(entry.ApplicationId, out var ended))
            {
                ComApartment.Release(ended.Application);
                _applications.Remove(entry.ApplicationId);
            }
        }

        return new OwnedShutdownReport(rescued, problems, quitIssued, exited, killed, processId,
            clock.TotalMs, skippedByBudget, closeSkippedByBudget, rescueMs, closeMs, quitMs);
    }

    /// <summary>How long to wait for the launched instance to leave after <c>Quit()</c> before the PID is
    /// terminated. MEASURED: a clean sequence ends the instance in well under 1 s, so this is a bound on
    /// the pathological case, not a normal wait — and it must stay small enough that the whole Worker
    /// shutdown fits the Host's 20 s window.</summary>
    private const int KompasExitWaitMs = 5_000;

    /// <summary>How long to wait after a forced termination before reporting whether it worked.</summary>
    private const int KilledExitWaitMs = 2_000;

    /// <summary>Write a rescue copy of the CURRENT model through the documented <c>SaveAs</c> route of
    /// whichever handle the document carries. Returns success, or the named reason there is none.</summary>
    /// <remarks>INVARIANT: the rescue copy is a WRITE to the service path, never to the document's own
    /// file, so the client's file keeps the state it had. DOC: ikompasdocument_saveas.html.
    /// History: docs/decisions/files.md#rescue-copies</remarks>
    private (bool Ok, string? Reason) RescueCopyTo(DocumentEntry document, string targetPath)
    {
        // INVARIANT: the copy is a claim about the FILE, not about SaveAs' answer — the target is a fresh
        // service path, so "it exists and is not empty" is the proof, read the same way as a client save,
        // temporary file included.
        // History: docs/decisions/files.md#save-file-write
        var before = SavedFileWrite.Capture(targetPath);
        var temporaryPath = targetPath + SavedFileWrite.TemporarySuffix;
        var temporaryBefore = SavedFileWrite.Capture(temporaryPath);
        try
        {
            if (document.Document is not null)
            {
                if (document.Document.SaveAs(targetPath) != true)
                {
                    return (false, "ksDocument3D.SaveAs вернул не true");
                }
            }
            else if (document.Drawing is not null)
            {
                if (document.Drawing.ksSaveDocument(targetPath) != true)
                {
                    return (false, "ksDocument2D.ksSaveDocument вернул не true");
                }
            }
            else if (document.Drawing7 is IKompasDocument drawing7)
            {
                // DOC: IKompasDocument.SaveAs returns Void, so the file itself is the confirmation.
                drawing7.SaveAs(targetPath);
            }
            else
            {
                return (false, "у документа нет ни 3D-, ни 2D-дескриптора: сохранять нечем");
            }

            var notWritten = SavedFileWrite.UnconfirmedReason(
                before, SavedFileWrite.Capture(targetPath),
                temporaryBefore, SavedFileWrite.Capture(temporaryPath));
            if (notWritten is not null)
            {
                return (false, $"спасательная копия '{targetPath}' не подтверждена файлом: {notWritten}");
            }

            return (true, null);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException)
        {
            return (false, "SaveAs бросил: " + Describe(ex));
        }
    }

    /// <summary>Close a document WITHOUT saving through the documented route, so KOMPAS has nothing to
    /// ask about at <c>Quit()</c>. <see cref="DocumentClose.Confirmed"/> says whether the kernel confirmed
    /// the close; the note names the route when a weaker one was used, or why it was not done.</summary>
    /// <remarks>DOC: ikompasdocument_close.html — <c>Close(kdDoNotSaveChanges)</c> closes an edited
    /// document without saving and without a prompt; the API5 <c>ksDocument3D.close()</c> carries no
    /// option at all, so it is the fallback and its weakness is reported.
    /// History: docs/decisions/host.md#shutdown-no-orphans</remarks>
    private DocumentClose CloseDiscarding(DocumentEntry document)
    {
        try
        {
            var doc7 = DocumentAsApi7(document);
            if (doc7 is not null)
            {
                return doc7.Close(DocumentCloseOptions.kdDoNotSaveChanges)
                    ? new DocumentClose(true, null)
                    : new DocumentClose(false, "IKompasDocument.Close(kdDoNotSaveChanges) вернул false");
            }

            if (document.Document is not null)
            {
                document.Document.close();
                return new DocumentClose(true,
                    "закрыт через API5 ksDocument3D.close(): у него нет выбора «не сохранять»");
            }

            if (document.Drawing is not null)
            {
                document.Drawing.ksCloseDocument();
                return new DocumentClose(true,
                    "закрыт через API5 ksDocument2D.ksCloseDocument(): у него нет выбора «не сохранять»");
            }

            return new DocumentClose(false, "у документа нет ни одного дескриптора для закрытия");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // INVARIANT: EVERY failure of the close route is an UNCONFIRMED close, named — including the
            // dead-CAD null dereference. A close whose effect was not observed is never reported as done.
            // History: docs/decisions/adapter-core.md#stale-document-id
            return new DocumentClose(false, "закрытие бросило: " + Describe(ex));
        }
    }

    /// <summary>Whether one close attempt was CONFIRMED by the kernel, plus the note that travels with a
    /// confirmed close made by a weaker route (and with every unconfirmed one).</summary>
    private readonly record struct DocumentClose(bool Confirmed, string? Note);

    /// <summary>The document as an API7 <see cref="IKompasDocument"/>, or <c>null</c> when the transfer
    /// does not yield one. A 3D document reaches it by transferring the API5 handle; a drawing created
    /// through the API7 route already carries it.</summary>
    private IKompasDocument? DocumentAsApi7(DocumentEntry document)
    {
        if (document.SpecificationDocument is { } specification)
        {
            // A .spw was obtained from API7 in the first place: no transfer is needed or possible.
            return specification;
        }

        if (document.Drawing7 is IKompasDocument drawing7)
        {
            return drawing7;
        }

        var application = _applications.TryGetValue(document.ApplicationId, out var entry) ? entry : null;
        if (application is null)
        {
            return null;
        }

        var source = document.Document is not null ? (object)document.Document
            : document.Drawing is not null ? document.Drawing
            : null;
        if (source is null)
        {
            return null;
        }

        return BridgeForApplication(application).TransferTo7(source) as IKompasDocument;
    }

    /// <summary>Whether the process is gone, waiting at most <paramref name="timeoutMs"/>.</summary>
    private static bool WaitForProcessExit(int? processId, int timeoutMs)
    {
        if (processId is not int pid)
        {
            // The PID was never attributed: "not attributed" is not "gone". Reported as not gone so the
            // caller does not claim the instance was stopped on evidence it does not have.
            return false;
        }

        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (!IsProcessAlive(pid))
            {
                return true;
            }

            System.Threading.Thread.Sleep(200);
        }

        return !IsProcessAlive(pid);
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Terminate ONE process by the PID this session attributed to its own launch. Returns
    /// whether the call was accepted; whether the process is gone is a separate question the caller
    /// answers by looking again.</summary>
    /// <remarks>LIMIT, NAMED: this is the last resort the order allows and it is never reached on a
    /// normal shutdown. Killing by NAME is forbidden by the project spec and appears nowhere here.
    /// History: docs/decisions/host.md#shutdown-no-orphans</remarks>
    private static bool TryKillProcess(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            process.Kill(entireProcessTree: false);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
            or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Documents
    // ---------------------------------------------------------------------------------------------

    /// <summary>Session inventory: the instances and documents this adapter holds, with their unsaved flag.
    /// Changes nothing — it reads the registry and the document fingerprint.</summary>
    /// <remarks>The unsaved flag comes ONLY from <see cref="SaveStateOf"/> (the fingerprint and the state the
    /// server itself keeps). DOC: a "document modified" property does exist (<c>IKompasDocument.Changed</c>,
    /// ikompasdocument_changed.html); the inventory does not read it. The fingerprint is read through COM,
    /// which is why the inventory runs on the CAD lane.</remarks>
    public object Inventory()
    {
        var documents = Documents.Select(document =>
        {
            var state = SaveStateOf(document);
            return new
            {
                document_id = document.Id,
                application_id = document.ApplicationId,
                kind = document.Kind.ToString().ToLowerInvariant(),
                path = document.Path,
                revision = document.Revision,
                dirty = DocumentSaveTracking.IsDirty(state),
                save_state = state.ToString().ToLowerInvariant(),
            };
        }).ToArray();

        var applications = Applications.Select(application => new
        {
            application_id = application.Id,
            process_id = application.ProcessId,
            ownership = application.Ownership.ToString().ToLowerInvariant(),
            connected_as = application.ConnectedAs,
            version = application.Version,
            document_count = documents.Count(d => d.application_id == application.Id),
        }).ToArray();

        return new { applications, documents };
    }

    /// <summary>The named instance, or the refusal a call on a foreign id has to give.</summary>
    /// <param name="whenMissing">Policy of that refusal; a READ passes
    /// <see cref="RetryPolicy.ReacquireContext"/>, because a reconnect makes every id of the dead
    /// instance invalid, so repeating the same call cannot succeed.</param>
    public ApplicationEntry RequireApplication(string applicationId, RetryPolicy? whenMissing = null) =>
        _applications.TryGetValue(applicationId, out var application)
            ? application
            : throw new KompasContractException(
                ErrorCodes.ApplicationDisconnected,
                $"Экземпляр '{applicationId}' не подключён; сначала kompas_connect.",
                whenMissing ?? RetryPolicy.SameOperationId);

    /// <summary>The version string the application reported at <c>kompas_connect</c> («major.minor…»),
    /// or the literal <c>unknown</c> when it could not be read.</summary>
    internal string ApplicationVersion(DocumentEntry document) =>
        RequireApplication(document.ApplicationId).Version;

    /// <summary>Whether the members documented only from КОМПАС v25 may be read on this application.</summary>
    /// <remarks>INVARIANT: the decision comes from the version read at <c>kompas_connect</c>, never from a
    /// trial call whose exception would be the test. History: docs/decisions/kompas-v25.md#new-members</remarks>
    internal bool V25MembersAvailable(DocumentEntry document) =>
        ApplicationVersionGate.V25Members(ApplicationVersion(document));

    /// <summary>Whether the application behind a target still answers a CHEAP documented call; null when
    /// there is nothing to probe.</summary>
    /// <remarks>WHY IT EXISTS. The session latch observes EXCEPTIONS, not owners: a connection loss raised
    /// while binding a stale ROT entry of a DEAD FOREIGN instance looks exactly like the loss of our own
    /// session. Before a read is refused, the mark is CONFIRMED against OUR object — a live answer means
    /// the loss was not ours, and the mark is lifted by name. The probe reads one documented property
    /// (<c>KompasObject.Visible</c>, the same one the visibility observation reads) and changes nothing.
    /// History: docs/decisions/adapter-core.md#disconnect-latch</remarks>
    public bool? ProbeApplication(string? applicationId, string? documentId)
    {
        var target = TargetApplication(applicationId, documentId);
        if (target is null)
        {
            return null;
        }

        try
        {
            _ = target.Application.Visible;
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException)
        {
            return false;
        }
    }

    /// <summary>The application a command targets: the owner of its document, else the one it names, else
    /// the only one registered. Null when the command names an instance this session does not hold — then
    /// nothing can be confirmed and the caller must stay conservative.
    /// History: docs/decisions/adapter-core.md#disconnect-latch</summary>
    private ApplicationEntry? TargetApplication(string? applicationId, string? documentId)
    {
        if (documentId is not null && _documents.TryGetValue(documentId, out var document))
        {
            return _applications.TryGetValue(document.ApplicationId, out var owner) ? owner : null;
        }

        if (applicationId is not null)
        {
            return _applications.TryGetValue(applicationId, out var named) ? named : null;
        }

        return _applications.Values.Count == 1 ? _applications.Values.First() : null;
    }

    public DocumentEntry CreateDocument(CreateDocumentCommand command)
    {
        var application = RequireApplication(command.ApplicationId);

        // API5's ksDocument3D.Create makes only a part or an assembly. A DRAWING is created by the
        // documented 2D route instead: KompasObject.Document2D() + ksDocumentParam (type from DocType,
        // regime) + ksDocument2D.ksCreateDocument(par) — ksdocument2d_kscreatedocument.html,
        // ksdocumentparam_type.html, doctype.html (lt_DocSheetStandart = 1).
        // History: docs/decisions/drawings.md#create-drawing
        if (command.Kind == DocumentKind.Drawing)
        {
            return CreateDrawingDocument(application, command);
        }

        if (command.Kind == DocumentKind.Fragment)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Создание {command.Kind.ToString().ToLowerInvariant()} в этой сборке не реализовано: " +
                "фрагмент не входит в блок DRW, а выдавать деталь или сборку за фрагмент запрещено.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = command.Kind.ToString(),
                    ["supported_kinds"] = new[] { "part", "assembly", "drawing", "specification" },
                });
        }

        // A specification document (.spw) is created by its own documented route: IDocuments.Add with
        // ksDocumentSpecification, not Document3D.Create. History: docs/decisions/bom.md#spec-create
        if (command.Kind == DocumentKind.Specification)
        {
            return CreateSpecificationDocument(application, command);
        }

        // INVARIANT: the sheet fields belong to a 2D document. Accepting them for a part and ignoring them
        // would answer «создано» for a request that carried a format — the silence would read as applied.
        // History: docs/decisions/drawings.md#sheet-format
        if (command.SheetFormat is not null || command.SheetOrientation is not null
            || command.SheetMultiplicity is not null || command.SheetWidthMm is not null
            || command.SheetHeightMm is not null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Поля листа применимы только к kind=drawing: у {command.Kind.ToString().ToLowerInvariant()} "
                + "листа нет. Уберите sheet_format, sheet_orientation, sheet_multiplicity, sheet_width_mm, "
                + "sheet_height_mm.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = command.Kind.ToString(),
                    ["supported_kinds"] = new[] { "drawing" },
                });
        }

        var document = (ksDocument3D)application.Application.Document3D();

        // Create(invisible, isDetail): the first argument is exactly the invisibility flag (P0.4b), taken
        // from the instance's observed mode, so a hidden session stays hidden.
        var isPart = command.Kind == DocumentKind.Part;
        if (!document.Create(!application.DocumentsVisible, isPart))
        {
            ComApartment.Release(document);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Create(invisible=true, isDetail={isPart}) вернул false для типа {command.Kind}.",
                RetryPolicy.SameOperationId,
                partialEffects: true);
        }

        var part = (ksPart)document.GetPart(-1);
        if (command.Name is not null)
        {
            part.name = command.Name;
        }

        if (command.Marking is not null)
        {
            part.marking = command.Marking;
        }

        // Attribute assignment is committed only by Update() (P0.6: name and marking were silently
        // lost across save/reopen without it).
        part.Update();
        document.RebuildDocument();

        return RegisterDocument(document, part, application, command.Kind, path: null, kindVerified: true);
    }

    public DocumentEntry OpenDocument(OpenDocumentCommand command)
    {
        var application = RequireApplication(command.ApplicationId);

        var existing = TryFindDocumentByPath(command.Path);
        if (existing is not null && existing.ApplicationId == application.Id)
        {
            // Never open the same file twice behind the user's back (spec 2.4).
            return existing;
        }

        // A DRAWING ('.cdw') is opened through the documented 2D route, not Document3D: the 3D handle
        // has no parts and would misreport the kind. The extension is the only signal available BEFORE
        // the open, and it is confirmed by the document's own answer afterwards.
        // History: docs/decisions/drawings.md#open-drawing
        if (IsDrawingPath(command.Path))
        {
            GuardFileNotLocked(command.Path, application);
            return OpenDrawingDocument(application, command);
        }

        // A specification document ('.spw') is NOT a ksDocument3D either: its documented route is
        // IDocuments.Open, and the type is confirmed by the document's own answer afterwards.
        // History: docs/decisions/bom.md#spec-read-spw
        if (IsSpecificationPath(command.Path))
        {
            return OpenSpecificationDocument(application, command.Path, command.Access);
        }

        GuardFileNotLocked(command.Path, application);
        var document = (ksDocument3D)application.Application.Document3D();
        if (!document.Open(command.Path, !application.DocumentsVisible))
        {
            ComApartment.Release(document);
            // WHY THE VERSION IS ASKED BEFORE THE REFUSAL IS WORDED. MEASURED: v24 refuses a file written
            // by v25 exactly as it refuses a damaged one, so the former message («Файла нет, он повреждён
            // или занят») named three causes, none of which was the file's own version — a healthy v25 file
            // was reported as damaged. The version comes from the file's marker, not from the core.
            // History: docs/decisions/files.md#open-version-refusal
            var writer = DocumentVersionRule.WriterVersion(command.Path);
            if (DocumentVersionRule.IsWrittenByNewerApplication(
                    writer, DocumentVersionRule.Parse(application.Version)))
            {
                throw new KompasContractException(
                    ErrorCodes.DocumentVersionUnsupported,
                    $"Файл '{command.Path}' записан КОМПАС {writer}, а подключён {application.Version}: эта "
                    + "версия файлы более нового выпуска не открывает. Файл НЕ повреждён — его открыла бы "
                    + "та версия, которая его записала. Откройте его той установкой либо подключитесь к "
                    + "экземпляру (kompas_connect mode=attach); конвертировать вниз эта версия не умеет.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["path"] = command.Path,
                        ["file_app_version"] = writer?.ToString(),
                        ["application_version"] = application.Version,
                    });
            }

            throw new KompasContractException(
                ErrorCodes.DocumentNotFound,
                $"Открыть документ не удалось: {command.Path}. Файла нет, он повреждён или занят; " +
                "занятость проверяется ДО вызова, поэтому сюда она не доходит. Документ, открытый в другом " +
                "экземпляре КОМПАС, этим вызовом тоже не открывается — подключитесь к тому экземпляру.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?> { ["path"] = command.Path });
        }

        var isDetail = CallIsDetail(document);
        var kind = isDetail switch
        {
            true => DocumentKind.Part,
            false => DocumentKind.Assembly,
            // An unread kind is a PART, the same fallback RegisterImportedDocument uses: `command.Access`
            // has no say in the kind, and both branches used to return Part anyway.
            null => DocumentKind.Part,
        };

        if (kind == DocumentKind.Part && command.Access == DocumentAccess.Edit && IsReadOnlyHint(command.Path))
        {
            // Nothing to enforce here beyond reporting; KOMPAS itself refuses the write later.
        }

        var part = (ksPart)document.GetPart(-1);
        var entry = RegisterDocument(document, part, application, kind, command.Path, kindVerified: isDetail is not null);

        // ACCESS IS REMEMBERED BECAUSE IT DECIDES THE OUTCOME OF A LATER WRITE: a document opened
        // `read_only` must not be saved "in place" — the save call carries no path field, so the Host's
        // policy does not judge it (defect H4). The access flag closes that write.
        // History: docs/decisions/adapter-core.md#readonly-save-guard
        entry.Access = command.Access;
        return entry;
    }

    private static bool IsReadOnlyHint(string path)
    {
        try
        {
            return new FileInfo(path).IsReadOnly;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Refuses an open BEFORE KOMPAS is asked when another process holds the file.</summary>
    /// <remarks>WHY BEFORE COM. A file that another process has open on write makes KOMPAS show a MODAL
    /// DIALOG («документ редактируется пользователем …») and the <c>Open</c> call does not return until a
    /// human closes it — the call stays in flight and the client sees only "running". The v24 SDK documents
    /// no way to suppress that dialog (<c>ksdocument3d_open.html</c> declares only <c>invisible</c>), so the
    /// boundary is drawn here: the file is probed with a shared-write-exclusive open, and a refusal names the
    /// holder where the OS can supply one.
    /// INVARIANT: a MISSING file is not this refusal — that stays the open's own DOCUMENT_NOT_FOUND, so the
    /// two states keep two different remedies.
    /// History: docs/decisions/files.md#file-locked-guard</remarks>
    private static void GuardFileNotLocked(string path, ApplicationEntry? application = null)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            // The holder lookup has its OWN budget: a slow lookup must not delay the refusal, because a
            // refusal that arrives after the client's sync budget is reported as `running` and cannot be
            // told from a hang. A holder the budget cannot reach is named UNREAD with the reason.
            // History: docs/decisions/files.md#file-locked-guard
            var owner = FileLockOwnerLookup.Within(path, FileLockOwner.TryFind, FileLockOwnerLookup.DefaultBudget);
            // INVARIANT: when the holder IS the attached instance, the refusal says the document sits in
            // that window and what the client can do, instead of sending it to "another application".
            var attachedOwner = FileLockOwnerMatch.IsAttachedApplication(owner.Owner, application?.ProcessId);
            var guidance = attachedOwner
                ? " Владелец — ЭТОТ экземпляр КОМПАС (pid " + application!.ProcessId + ", к которому сервер "
                    + "подключён): файл открыт в его окне. Закройте документ в окне КОМПАС и повторите "
                    + "open_document: документ, открытый вне сеанса, этим вызовом под управление не берётся."
                : " Закройте файл в другом приложении и повторите.";
            throw new KompasContractException(
                ErrorCodes.FileLocked,
                $"Файл '{path}' занят другим процессом и не открывается на запись ({ex.GetType().Name}: " +
                $"{ex.Message}). КОМПАС на такой файл отвечает модальным диалогом и не возвращает управление, " +
                "поэтому открытие не начато." + guidance,
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?>
                {
                    ["path"] = path,
                    ["probe"] = "File.Open(ReadWrite, FileShare.None)",
                    ["os_error"] = ex.Message,
                    ["owner_process"] = owner.Owner,
                    ["owner_process_note"] = owner.UnavailableReason,
                    ["owner_is_attached_application"] = attachedOwner,
                    ["owner_lookup_budget_ms"] = (int)FileLockOwnerLookup.DefaultBudget.TotalMilliseconds,
                    ["code"] = "document_file_locked",
                });
        }
        catch (UnauthorizedAccessException)
        {
            // Read-only attribute or an ACL: the file is not held by another process. KOMPAS may still open
            // it (read-only), so this is not the lock refusal and is left to the open itself.
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException)
        {
            // A path the OS cannot even open is named by the open call, not here.
        }
    }

    /// <summary>Whether a path names a drawing sheet. INVARIANT: the extension only routes the OPEN; the
    /// kind is confirmed by the document afterwards, so a wrongly-named file becomes a named refusal.</summary>
    private static bool IsDrawingPath(string path) =>
        string.Equals(Path.GetExtension(path), ".cdw", StringComparison.OrdinalIgnoreCase);

    /// <summary>The <c>regim</c> of <c>ksOpenDocument</c> for a drawing: FALSE = visible. The blind mode
    /// (TRUE) is documented for hidden batch generation and MEASURED to cost the drawing its API7
    /// identity after a converter export — see <see cref="OpenDrawingDocument"/>.</summary>
    private const bool DrawingOpenRegimVisible = false;

    /// <summary>Create a drawing. The API7 documented route <c>IDocuments.Add</c> is preferred; the API5
    /// 2D route is the fallback (see History).</summary>
    /// <remarks>MEASURED: with cell, text, write order and re-read expression held identical, a drawing
    /// made through API7 <c>Documents.Add</c> reads its <c>IStamp.Text[id].Str</c> back UNCHANGED after
    /// <c>Update()</c>, while one made through API5 <c>ksCreateDocument</c> reads an empty string — the
    /// difference is a property of the creation ROUTE; the internal cause is not established. API7 is
    /// chosen first so a title-block write round-trips and the drawing carries a NATIVE
    /// <c>IDrawingDocument</c>. History: docs/decisions/drawings.md#create-drawing</remarks>
    private DocumentEntry CreateDrawingDocument(ApplicationEntry application, CreateDocumentCommand command)
    {
        // INVARIANT: the sheet request is CHECKED before a document exists. An unknown format word must not
        // leave a drawing behind: the caller would hold no handle to it and the session would keep an
        // unnamed sheet. History: docs/decisions/drawings.md#sheet-format
        var sheetRequest = ValidateSheetRequest(
            command.SheetFormat, command.SheetOrientation, command.SheetMultiplicity,
            command.SheetWidthMm, command.SheetHeightMm, formatRequired: false);

        // ROUTE 1 (preferred) — documented API7 IDocuments.Add. The document types differ between the two
        // APIs, so the API7 enum member is used here and the API5 DocType in the fallback below.
        var bridge = BridgeForApplication(application);
        if (bridge.Application() is { Documents: { } documents })
        {
            try
            {
                if (documents.Add(DocumentTypeEnum.ksDocumentDrawing, application.DocumentsVisible)
                        is IDrawingDocument added)
                {
                    var created = RegisterDrawing7(application, added, route: "API7.Documents.Add");
                    return ApplySheetOnCreate(created, sheetRequest);
                }
            }
            catch (COMException ex)
            {
                // Fall through to the API5 route rather than fail: the choice is a preference, and a
                // refused preferred route must not cost the caller the working one. The failure is kept
                // for the note below when BOTH routes fail.
                _lastDrawingRouteFailure = $"IDocuments.Add прервался: {ex.Message}";
            }
        }
        else
        {
            _lastDrawingRouteFailure = "API7 недоступен: " + (bridge.BridgeFailure ?? "причина не названа");
        }

        // ROUTE 2 (fallback) — documented API5 2D ksCreateDocument.
        return ApplySheetOnCreate(
            CreateDrawingDocumentApi5(application, command, _lastDrawingRouteFailure), sheetRequest);
    }

    /// <summary>Give a freshly created drawing the requested sheet format and confirm it by READING the sheet.</summary>
    /// <remarks>INVARIANT: a drawing whose sheet does not read back as requested is a refusal, not a success —
    /// the caller gets a document on a format it did not ask for, and that is named with the document id so it
    /// can be closed. DOC: <c>ilayoutsheet_format.html</c>, <c>ilayoutsheet_update.html</c>.
    /// History: docs/decisions/drawings.md#sheet-format</remarks>
    private DocumentEntry ApplySheetOnCreate(DocumentEntry entry, SheetFormatRule.Request? request)
    {
        if (request is null)
        {
            return entry;
        }

        var sheet = RequireSheet(entry);
        var updateReturned = ApplySheetFormat(sheet, request);
        var after = SheetOf(sheet);
        entry.LastRevisionReason = "create:sheet_format";
        if (SheetHolds(after, request))
        {
            return entry;
        }

        throw new KompasContractException(
            ErrorCodes.VerificationFailed,
            $"Чертёж создан (document_id {entry.Id}), но лист читается не как запрошено: просили "
            + SheetFormatRule.Describe(request.Format, request.Orientation) + ", документ читает "
            + DescribeSheet(after) + ". Чертёж остался в сессии (частичный эффект): закройте его "
            + "kompas_close_document либо смените формат kompas_set_sheet_format.",
            RetryPolicy.Never,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = entry.Id,
                ["sheet_after"] = after,
                ["update_returned"] = updateReturned,
            });
    }

    /// <summary>Why the preferred API7 drawing route was not taken (carried into a both-routes refusal).</summary>
    private string? _lastDrawingRouteFailure;

    /// <summary>Register a drawing created through the API7 route: it has a NATIVE <c>IDrawingDocument</c>
    /// and no API5 2D handle of its own, so <see cref="DocumentEntry.Drawing"/> stays null and every 2D
    /// route reaches the sheet through <see cref="DocumentEntry.Drawing7"/>.</summary>
    private DocumentEntry RegisterDrawing7(
        ApplicationEntry application, IDrawingDocument added, string route)
    {
        var entry = RegisterDocument(
            document: null, part: null, application, DocumentKind.Drawing, path: null,
            kindVerified: true, drawing: null, drawing7: added);
        entry.LastRevisionReason = "create:" + route;
        entry.Drawing7Resolution = "native:" + route;
        return entry;
    }

    /// <summary>Create a drawing through the documented API5 2D route (fallback of
    /// <see cref="CreateDrawingDocument"/>).</summary>
    private DocumentEntry CreateDrawingDocumentApi5(
        ApplicationEntry application, CreateDocumentCommand command, string? api7Failure)
    {
        var application5 = application.Application;
        var param = application5.GetParamStruct(KompasStructTypes.DocumentParam) as ksDocumentParam;
        if (param is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "KompasObject.GetParamStruct(ksDocumentParam) не вернул параметры документа: "
                + "создать чертёж этим маршрутом нельзя. Предпочтительный маршрут API7 тоже не сработал: "
                + (api7Failure ?? "причина не названа") + ".",
                RetryPolicy.Never);
        }

        param.Init();
        param.type = KompasDocTypes.DrawingSheetStandard;
        param.regime = (short)(application.DocumentsVisible ? 0 : 1);
        if (command.Name is { Length: > 0 })
        {
            // The name is a document attribute, not a file name (fileName would imply saving).
            param.comment = command.Name;
        }

        var drawing = application5.Document2D() as ksDocument2D;
        if (drawing is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "KompasObject.Document2D() не вернул ksDocument2D: создать чертёж этим маршрутом нельзя. "
                + "Предпочтительный маршрут API7 тоже не сработал: " + (api7Failure ?? "причина не названа") + ".",
                RetryPolicy.Never);
        }

        bool created;
        try
        {
            created = drawing.ksCreateDocument(param);
        }
        catch (COMException ex)
        {
            ComApartment.Release(drawing);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"ksCreateDocument прервался: {ex.Message}. Чертёж не создан. Предпочтительный маршрут "
                + "API7 тоже не сработал: " + (api7Failure ?? "причина не названа") + ".",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult);
        }

        if (!created)
        {
            ComApartment.Release(drawing);
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "ksCreateDocument вернул false: ядро отказало в создании чертежа.",
                RetryPolicy.SameOperationId);
        }

        ComApartment.Release(param);
        return RegisterDocument(
            document: null, part: null, application, DocumentKind.Drawing, path: null,
            kindVerified: true, drawing);
    }

    /// <summary>Open an existing drawing through the documented API5 2D route.</summary>
    /// <remarks>DOC: <c>ksdocument2d_ksopendocument.html</c> — <c>ksOpenDocument(nameDoc, regim)</c>,
    /// where <c>regim</c> is «0 - видимый, 1 - невидимый ("слепой")» and «Невидимый режим применяется
    /// при пакетном (скрытом) формировании документа». The drawing is opened with <c>regim = 0</c>
    /// (visible): the blind mode is documented for hidden BATCH GENERATION, and a drawing the session
    /// must keep addressing through API7 is not that case.
    /// MEASURED: a drawing opened with <c>regim = 1</c> stops being addressable through API7 as soon as
    /// <c>IConverter.Convert</c> runs on it — the API7 collection drops to 0, a fresh transfer no longer
    /// yields a drawing, <c>ViewsAndLayersManager</c> is lost and <c>RebuildDocument()</c> does not
    /// restore it; the same export leaves a <c>regim = 0</c> drawing intact, and this holds with the
    /// APPLICATION invisible. LIMIT: the internal cause is NOT established — the note in
    /// <c>iconverter_convert.html</c> («конвертация будет происходить в новый документ системы
    /// КОМПАС») is conditioned on a missing output file name, which this tool always passes, so it does
    /// not explain the observation and is not cited as its cause.
    /// History: docs/decisions/drawings.md#open-drawing</remarks>
    private DocumentEntry OpenDrawingDocument(ApplicationEntry application, OpenDocumentCommand command)
    {
        var drawing = application.Application.Document2D() as ksDocument2D;
        if (drawing is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "KompasObject.Document2D() не вернул ksDocument2D: открыть чертёж этим маршрутом нельзя.",
                RetryPolicy.Never);
        }

        bool opened;
        try
        {
            opened = drawing.ksOpenDocument(command.Path, DrawingOpenRegimVisible);
        }
        catch (COMException ex)
        {
            ComApartment.Release(drawing);
            throw new KompasContractException(
                ErrorCodes.DocumentNotFound,
                $"ksOpenDocument прервался: {ex.Message}. Чертёж не открыт.",
                RetryPolicy.SameOperationId,
                hresult: ex.HResult,
                details: new Dictionary<string, object?> { ["path"] = command.Path });
        }

        if (!opened)
        {
            ComApartment.Release(drawing);
            throw new KompasContractException(
                ErrorCodes.DocumentNotFound,
                $"Открыть чертёж не удалось: {command.Path}",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?> { ["path"] = command.Path });
        }

        var entry = RegisterDocument(
            document: null, part: null, application, DocumentKind.Drawing, command.Path,
            kindVerified: true, drawing);
        entry.Access = command.Access;
        return entry;
    }

    private static bool? CallIsDetail(ksDocument3D document)
    {
        try
        {
            var method = typeof(ksDocument3D).GetMethod("IsDetail");
            return method?.Invoke(document, null) as bool?;
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException)
        {
            return null;
        }
    }

    private DocumentEntry RegisterDocument(
        ksDocument3D? document,
        ksPart? part,
        ApplicationEntry application,
        DocumentKind kind,
        string? path,
        bool kindVerified,
        ksDocument2D? drawing = null,
        IDrawingDocument? drawing7 = null,
        IKompasDocument? specification = null)
    {
        var entry = new DocumentEntry(
            Guid.NewGuid().ToString("N"),
            application.Id,
            kind,
            NormalizePath(path) ?? NormalizePath(part is null ? null : SafeFileName(part)),
            document,
            part,
            drawing,
            drawing7,
            specification)
        {
            Revision = 1,
            KindVerified = kindVerified,
            DocumentsVisible = application.DocumentsVisible,
        };

        // A document can be created "invisibly" and still end up on screen (and vice versa), so its state
        // is re-read from the document itself. A drawing has no 3D presentation call, so its activation
        // is left UNREAD (null) rather than substituted by the requested mode.
        if (document is not null)
        {
            var (activated, _) = PresentDocument(application.Application, document, application.DocumentsVisible);
            entry.ActiveReported = activated;
            entry.Visible = application.DocumentsVisible ? ObserveDocumentVisible(document) : false;
        }

        entry.Fingerprint = ComputeFingerprint(entry);

        // Open: KOMPAS read it from disk, so the model matches the file. Create: the document exists only
        // in memory and was never written — a change the close must notice.
        entry.SaveState = entry.Path is null
            ? DocumentSaveTracking.AfterCreate()
            : DocumentSaveTracking.AfterOpen();

        _documents[entry.Id] = entry;

        // Events are the documented way to learn about a rebuild that did not pass through this server.
        // DOC: ksdocument3dnotify_events.html - the interface carries Rebuild, and nothing about a save.
        if (document is not null)
        {
            entry.EventsSubscription = DocumentEventSubscription.TrySubscribe(
                SafeNotifySource(document), entry.Events, out _, Warn);
            entry.ExternalChangeDetection = DetectionFor(entry.EventsSubscription);
            if (entry.EventsSubscription is not null)
            {
                // The open itself rebuilds the model and raises the same event as a foreign change.
                entry.Events.ExpectOwnBurst();
            }
        }

        return entry;
    }

    /// <summary>What the caller may assume about external-change detection for a document with this
    /// subscription.</summary>
    /// <remarks>INVARIANT: <c>Reliable</c> is NOT claimed. MEASURED: both a window edit and an edit by
    /// ANOTHER process through COM of the same instance raised the rebuild event; delivery is nevertheless
    /// not guaranteed for every route that changes the model, and an edit that never rebuilds is caught only
    /// by the fingerprint on every context read. Every document answers <c>conservative</c>, and a failed
    /// subscription is not an error. TEST: DocumentEventSubscriptionTests.
    /// History: docs/decisions/adapter-core.md#document-events</remarks>
    internal static ExternalChangeDetection DetectionFor(DocumentEventSubscription? subscription) =>
        ExternalChangeDetection.Conservative;

    /// <summary>The event source of a model document, or null when KOMPAS did not give one.</summary>
    /// <remarks>DOC: <c>ksdocument3d_getdocument3dnotify.html</c>. A drawing has no model notifications and
    /// stays on the fingerprint, which is why the failure is not an error.
    /// History: docs/decisions/adapter-core.md#document-events</remarks>
    private static object? SafeNotifySource(ksDocument3D document)
    {
        try
        {
            return document.GetDocument3DNotify();
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>Document that owns a minted reference, without resolving or validating it.</summary>
    public string? OwningDocumentId(string referenceId) =>
        References.TryGet(referenceId, out var stored) && stored is not null ? stored.DocumentId : null;

    /// <summary>Document owning a reference, for commands addressed by reference rather than by document id.
    /// An unknown handle is the same STALE_REFERENCE the resolution path would report.</summary>
    public DocumentEntry DocumentForReference(string referenceId)
    {
        var documentId = OwningDocumentId(referenceId)
            ?? throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{referenceId}' не найдена в реестре.",
                RetryPolicy.ReacquireContext);

        return RequireDocument(documentId);
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>File name KOMPAS reports for a component, or null. Read defensively: an unsaved document
    /// reports an empty string and some interop versions expose the member as a property, not a getter.</summary>
    private static string SafeFileName(ksPart part)
    {
        try
        {
            return part.fileName ?? string.Empty;
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException)
        {
            return string.Empty;
        }
    }

    public DocumentContextDto Context(DocumentEntry document, bool includeTopology,
        IReadOnlyList<string>? extraUnverified = null)
    {
        // Every counter is read through a route that keeps "not read" apart from a measured number; the
        // reasons travel next to the values, so a null counter is never mistaken for "forgotten".
        // History: docs/decisions/adapter-core.md#unread-counters
        var unverified = new List<string>();
        // A read that publishes the context verifies the model it publishes: a divergence noticed here
        // moves the revision BEFORE the answer is built, so revision and fingerprint describe the model
        // the same answer measures. History: docs/decisions/adapter-core.md#external-fingerprint-read
        if (ApplyObservedFingerprint(document) is { } externalChange)
        {
            unverified.Add(externalChange);
        }
        else if (document.ExternalChangePending)
        {
            // The event path already moved the revision, so the marker is published here, once: the note
            // appears in the FIRST context read after the burst and a repeat changes nothing.
            unverified.Add(ExternalChangeNote);
        }

        document.ExternalChangePending = false;

        var bodies = ReadBodyCount(document, unverified);
        var features = ReadFeatureCount(document, unverified);
        var components = document.Kind == DocumentKind.Assembly ? ReadComponentCount(document, unverified) : 0;
        if (extraUnverified is not null)
        {
            // A caller's own reason for the same list: the context is the only place a rebuild can name
            // what it could not confirm without adding a field to the published result.
            unverified.AddRange(extraUnverified);
        }

        return new DocumentContextDto
        {
            Id = document.Id,
            ApplicationId = document.ApplicationId,
            Kind = document.Kind,
            Path = document.Path,
            Dirty = IsDirty(document),
            Revision = document.Revision,
            FeatureCount = features,
            BodyCount = bodies,
            ComponentCount = components,
            UnverifiedAspects = unverified,
            UnitSystem = "mm",
            Origin = new double[] { 0, 0, 0 },
            Fingerprint = document.Fingerprint,
            // Only for detail=full: the box of the whole document AND the box of the solid bodies, each with
            // its scope named. The fingerprint alone carried the full box, and a caller read it as the box of
            // the part — a sketch 89 mm across inflates it without any body changing.
            Gabarit = includeTopology ? ReadGabarits(document) : null,
            // Document visibility is separate: the application can be shown while the document is not.
            DocumentVisible = document.Visible,
            DocumentsVisibleMode = document.DocumentsVisible,
            DocumentActiveReported = document.ActiveReported,
            // A drawing's sheet is part of what a caller addresses: the format decides what fits on it, and
            // a client that created the drawing must see the format the DOCUMENT holds, not the one asked
            // for. A sheet that did not answer is null with its reason in UnverifiedAspects.
            Sheet = document.Kind == DocumentKind.Drawing ? TryReadSheet(document, unverified) : null,
            ExternalChangeDetection = document.ExternalChangeDetection,
        };
    }

    public bool IsDirty(DocumentEntry document) => DocumentSaveTracking.IsDirty(SaveStateOf(document));

    /// <summary>A context row for a document this session could not read at all: what the registry knows,
    /// with every counter null and the reason named.</summary>
    /// <remarks>INVARIANT: one unreadable entry never takes the whole list down — the other documents are
    /// still enumerated, and this row says why it carries no numbers instead of disappearing.
    /// INVARIANT: <c>Dirty</c> is the LAST TRACKED savedness, not a fresh read: the document just refused
    /// to answer, and pretending it is clean would be the one claim this row cannot support.
    /// History: docs/decisions/adapter-core.md#stale-document-id</remarks>
    public DocumentContextDto UnreadableContext(DocumentEntry document, string reason) =>
        new()
        {
            Id = document.Id,
            ApplicationId = document.ApplicationId,
            Kind = document.Kind,
            Path = document.Path,
            Dirty = DocumentSaveTracking.IsDirty(document.SaveState),
            Revision = document.Revision,
            FeatureCount = null,
            BodyCount = null,
            ComponentCount = null,
            UnverifiedAspects = new[] { "document_unreadable — " + reason },
            UnitSystem = "mm",
            DocumentVisible = null,
            DocumentsVisibleMode = document.DocumentsVisible,
            DocumentActiveReported = null,
            ExternalChangeDetection = document.ExternalChangeDetection,
        };

    /// <summary>Move the revision and the baseline when the LIVE model diverged from the last observation.</summary>
    /// <remarks>INVARIANT: a context read publishes the state it just measured. MEASURED: a foreign process
    /// changed the body's height through COM, the box read 60x40x30, and the answer still carried the OLD
    /// revision and the OLD fingerprint; a client checking expected_revision saw "6 matches 6" on a different
    /// model. The event that names such a change need not arrive (see <see cref="DetectionFor"/>), so the
    /// divergence bumps the revision by one, makes the previous references unresolvable and moves the
    /// baseline to the observed state. Returns the note, or null when the observation matched.
    /// History: docs/decisions/adapter-core.md#external-fingerprint-read</remarks>
    public string? ApplyObservedFingerprint(DocumentEntry document)
    {
        var observed = ComputeFingerprint(document);
        if (observed == DocumentSaveTracking.UnreadableFingerprint)
        {
            return null;
        }

        // Our own change is not a foreign one: the box read right after a mutation may still be the one
        // KOMPAS recomputes later. The observation adopts it and no revision moves (see the marker's note).
        var ownChange = document.OwnChangesSinceObservation > 0;
        document.OwnChangesSinceObservation = 0;
        if (document.Fingerprint is null || ownChange)
        {
            document.Fingerprint = observed;
            return null;
        }

        if (string.Equals(observed, document.Fingerprint, StringComparison.Ordinal))
        {
            return null;
        }

        BumpRevision(document, "external.fingerprint", invalidateAll: true);
        return ExternalChangeNote;
    }

    /// <summary>The note a context read carries when it noticed a change made outside the server.</summary>
    public const string ExternalChangeNote =
        "external_change_detected — модель изменилась не через сервер (событие перестроения либо "
        + "разошедшийся отпечаток): ревизия поднята на 1 без переоткрытия, прежние ссылки на грани и "
        + "рёбра больше не разрешаются";

    /// <summary>Document save state: whether the model KOMPAS holds is exactly what is on disk. Kept by the
    /// server because the target version has no documented "document modified" flag.</summary>
    /// <remarks>The fingerprint answers one question — did anyone other than us change the model (a UI edit
    /// does not pass through <see cref="BumpRevision"/>). An unreadable fingerprint does NOT prove
    /// immutability and yields "unknown", not "clean".
    /// History: docs/decisions/adapter-core.md#save-state-fingerprint</remarks>
    public DocumentSaveState SaveStateOf(DocumentEntry document)
    {
        var observed = ComputeFingerprint(document);
        if (observed == DocumentSaveTracking.UnreadableFingerprint)
        {
            // INVARIANT: a document that has no 3D model has no fingerprint ROUTE at all (its body counter
            // answers "not applicable", not "read failed"), so "unreadable" here is a property of the TYPE.
            // Reporting it as unknown made every drawing dirty at once, including a file just reopened from
            // disk. LIMIT: such a document's own UI edits are then NOT noticed; its save state decides.
            // History: docs/decisions/drawings.md#save-dirty-2d
            return document.Document is null
                ? document.SaveState
                : DocumentSaveTracking.AfterUnreadableObservation();
        }

        if (document.Fingerprint is not null && observed != document.Fingerprint)
        {
            // The baseline is not moved: until the document is saved or changed via MCP, a noticed
            // discrepancy stays noticed rather than being "forgotten" after the first read.
            return DocumentSaveTracking.AfterExternalChange();
        }

        return document.SaveState;
    }

    /// <summary>Cheap state digest that backs the events: it catches an edit the events cannot report, and it
    /// runs before every mutation. Deliberately coarse: its job is to catch "the user changed the model", not
    /// to identify which feature moved, and it is NOT evidence that the file on disk is current (that is
    /// <see cref="DocumentSaveState"/>).</summary>
    /// <remarks>INVARIANT: the events and the fingerprint are both kept - the events report a rebuild, the
    /// digest reports a change that never rebuilt.
    /// History: docs/decisions/adapter-core.md#document-events</remarks>
    public string ComputeFingerprint(DocumentEntry document)
    {
        if (document.SpecificationDocument is not null)
        {
            // A .spw has no ksDocument3D: its own rows are the state a read shows.
            return SpecificationFingerprint(document);
        }

        try
        {
            var bodies = CountBodies(document);
            if (bodies < 0)
            {
                // The body collection did not answer. A fingerprint of "0:0:…" would turn a read failure
                // into an invented external edit; a read failure is named a read failure.
                return DocumentSaveTracking.UnreadableFingerprint;
            }

            var features = CountFeatures(document);
            var gabarit = TryGetGabarit(document, out var dims);
            var dimsText = gabarit ? string.Join(";", dims.Select(d => d.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture))) : "n/a";
            return $"{bodies}:{features}:{dimsText}";
        }
        catch (Exception ex) when (ex is COMException)
        {
            return DocumentSaveTracking.UnreadableFingerprint;
        }
    }

    public bool TryGetGabarit(DocumentEntry document, out double[] dimensions)
    {
        dimensions = Array.Empty<double>();
        if (document.Document is null)
        {
            // A drawing has no 3D model space: there is no gabarit to read, and "not read" is the honest
            // answer (a zero box would be an invented measurement).
            return false;
        }

        if (!TryReadGabaritCorners(document, full: true, customizable: true, out var min, out var max))
        {
            return false;
        }

        dimensions = new[]
        {
            max[0] - min[0], max[1] - min[1], max[2] - min[2],
            min[0], min[1], min[2],
            max[0], max[1], max[2],
        };
        return true;
    }

    /// <summary>Both boxes a caller needs to read a part's extent without guessing: the whole document
    /// (<c>GetGabarit(full=true)</c> — sketches and auxiliary geometry included) and the solid bodies only
    /// (<c>GetGabarit(full=false)</c>, the documented "только тела" mode). Each carries its scope in words,
    /// and the box that leaves a component out because of its visibility names that component.</summary>
    /// <remarks>DOC: <c>kspart_getgabarit.html</c> — «full — TRUE — полный, FALSE — только тела; customizable
    /// — TRUE — с учетом настроек видимости, FALSE — без учета; при full == false игнорируется».
    /// INVARIANT: the published box keeps the document's visibility settings; the unconstrained box is read
    /// only to say WHERE an excluded component goes beyond it.
    /// History: docs/decisions/adapter-core.md#gabarit-scope</remarks>
    private GabaritDto? ReadGabarits(DocumentEntry document)
    {
        if (document.Document is null)
        {
            return null;
        }

        var full = DescribeBox(document, full: true, GabaritScopeWords.Full);
        var bodies = DescribeBox(document, full: false, GabaritScopeWords.Bodies);
        if (full is null || bodies is null)
        {
            return null;
        }

        var warnings = new List<string>();
        var excluded = ExcludedComponents(document, warnings);
        if (excluded.Count > 0
            && TryReadGabaritCorners(document, full: true, customizable: false, out var rawMin, out var rawMax))
        {
            var outside = GabaritExclusions.Outside(full.MinMm, full.MaxMm, rawMin, rawMax);
            if (outside.Count > 0)
            {
                warnings.Add("excluded_components_outside_gabarit — без учёта настроек видимости габарит "
                    + "шире опубликованного: " + string.Join("; ", outside) + ", значит за опубликованной "
                    + "границей лежит геометрия, которую в габарит вносят только исключённые по видимости "
                    + "компоненты (их тела или эскизы). Исключены: "
                    + string.Join(", ", excluded.Select(row => $"«{row.Name ?? "?"}» ({row.Reason})"))
                    + ".");
            }
        }

        return new GabaritDto(full, bodies, excluded, warnings);
    }

    /// <summary>Components the visibility settings keep out of the box, each with the reference the
    /// component tools accept.</summary>
    /// <remarks>INVARIANT: a component is named only when a flag was READ as true — an unread
    /// <c>hidden</c>/<c>excluded</c> is not "visible". INVARIANT: the reference is reused from the live
    /// registry when its identity is confirmed, and an EXCLUDED instance gets <c>null</c>: it is absent
    /// from <c>IPart7.PartsEx</c>, so no API7 view of it exists and a neighbour's reference would address
    /// another component. That null is explained in the warnings.
    /// History: docs/decisions/assembly.md#gabarit-visible-scope</remarks>
    private List<GabaritExcludedComponentDto> ExcludedComponents(
        DocumentEntry document, List<string> warnings)
    {
        var rows = new List<GabaritExcludedComponentDto>();
        if (document.Kind != DocumentKind.Assembly)
        {
            return rows;
        }

        var parts = ComponentParts5(document);
        var notes = new List<string>();
        IPart7? top = null;
        List<IPart7>? children = null;
        var ranks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var ordinal = 0; ordinal < parts.Count; ordinal++)
        {
            var part = parts[ordinal];
            var hidden = Bool(() => part.hidden) == true;
            var excluded = Bool(() => part.excluded) == true;
            if (!hidden && !excluded)
            {
                continue;
            }

            var name = Text(() => part.name);
            var bodyCount = BodyCountOf(part);
            string? reference = null;
            if (excluded)
            {
                warnings.Add($"excluded_component_without_reference — у компонента «{name ?? "?"}» "
                    + $"(исключён из расчёта, тел {bodyCount?.ToString() ?? "не прочитано"}) нет "
                    + "component_ref: IPart7.PartsEx не перечисляет исключённый экземпляр, поэтому "
                    + "API7-ссылки у него нет, а чужую ссылку подставлять нельзя.");
            }
            else
            {
                reference = ComponentReference(document, part, ordinal, ref top, ref children, ranks, notes);
            }

            rows.Add(new GabaritExcludedComponentDto(reference, name,
                excluded ? "excluded" : "hidden", bodyCount));
        }

        if (rows.Count > 0 && notes.Count > 0)
        {
            // The walk's own reasons (an address that did not match, a bridge that did not build) are
            // what explains a missing reference; dropping them would leave a null unexplained.
            warnings.AddRange(notes);
        }

        return rows;
    }

    /// <summary>A reference for one TOP-LEVEL component: the live one when its identity is confirmed, or
    /// a new one found through the same address rule the enumeration uses.</summary>
    private string? ComponentReference(
        DocumentEntry document, ksPart part5, int ordinal, ref IPart7? top, ref List<IPart7>? children,
        Dictionary<string, int> ranks, List<string> notes)
    {
        var source = SafeFileName(part5);
        foreach (var id in References.ForDocument(document.Id))
        {
            if (References.TryGet(id, out var stored)
                && stored is { Payload: ComponentPayload payload }
                && stored.Revision == document.Revision
                && payload.Ordinal == ordinal
                && IdentityMatches(part5, payload, out _) == true)
            {
                return stored.Id;
            }
        }

        top ??= TopPart7(document, notes);
        if (top is null)
        {
            return null;
        }

        children ??= ChildrenOf(top, notes);
        foreach (var child in children)
        {
            var matrix = SummMatrix7(top, child);
            if (AddressOf(document, child, matrix, ranks, notes) != ordinal)
            {
                continue;
            }

            // INVARIANT: one live reference per instance per revision — the same rule as the structure
            // read, stated by RegisterLive, not repeated here (a hidden instance must not get a second
            // address while an excluded one keeps none).
            // History: docs/decisions/assembly.md#one-live-reference
            return References.RegisterLive(
                ComponentRefKind, document.Id, document.Revision,
                new ComponentPayload(child, top, Int(() => child.Reference), ordinal),
                ComIdentity.Of(child)).Id;
        }

        notes.Add($"excluded_component_reference_unmatched — у компонента «{Text(() => part5.name) ?? "?"}» "
            + $"(источник «{source}», порядковый номер {ordinal}) не нашлось записи IPart7.PartsEx: "
            + "component_ref не выдаётся, соседняя ссылка не подставляется");
        return null;
    }

    private static GabaritBoxDto? DescribeBox(DocumentEntry document, bool full, string scope)
    {
        // customizable=true for the full box, as before this change: it folds the document's visibility
        // settings into the box, and the fingerprint that uses it is meant to notice a UI edit.
        if (!TryReadGabaritCorners(document, full, customizable: full, out var min, out var max))
        {
            return null;
        }

        return new GabaritBoxDto(
            scope,
            min,
            max,
            new[] { max[0] - min[0], max[1] - min[1], max[2] - min[2] });
    }

    /// <summary>Corners of the document box; <paramref name="full"/> chooses the documented mode. The
    /// normalisation and the "no box" rule live in <see cref="ModelBox"/>, shared with the fingerprint.</summary>
    private static bool TryReadGabaritCorners(
        DocumentEntry document, bool full, bool customizable, out double[] min, out double[] max)
    {
        min = Array.Empty<double>();
        max = Array.Empty<double>();
        try
        {
            if (!document.PartNow().GetGabarit(full, customizable, out var x1, out var y1, out var z1, out var x2, out var y2, out var z2))
            {
                return false;
            }

            // INVARIANT: a box the kernel answers with service values is NOT a measurement — the same
            // rule must hold for the published gabarit and for the fingerprint.
            // History: docs/decisions/adapter-core.md#gabarit-scope
            return ModelBox.TryNormalise(x1, y1, z1, x2, y2, z2, out min, out max);
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException)
        {
            return false;
        }
    }

    public int CountBodies(DocumentEntry document)
    {
        if (document.Document is null)
        {
            // A drawing has no body collection. A flat sheet is not "a body", and 0 would read as
            // "the part has no geometry".
            return -1;
        }

        try
        {
            var bodies = (ksBodyCollection)document.PartNow().BodyCollection();
            // Same refresh rule as ListBodies: a collection read right after a rebuild can report stale
            // membership, disagreeing with the measurement.
            bodies.refresh();
            return bodies.GetCount();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return -1;
        }
    }

    public int CountFeatures(DocumentEntry document)
    {
        if (document.Document is null)
        {
            return 0;
        }

        try
        {
            var collection = (ksEntityCollection)document.PartNow().EntityCollection(KompasObjectTypes.Of(KompasObjectTypes.OperationElement));
            return collection.GetCount();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return 0;
        }
    }

    /// <summary>Body count for the context: a number when read, null with a named reason when not.</summary>
    /// <remarks>INVARIANT: "not read" and "no bodies" never share a value. A document with no 3D model has
    /// no body collection at all, which is "not applicable"; a collection that refused is "not read".
    /// Publishing -1 (or 0) for either made a client read "the model is empty" where it was not measured.
    /// History: docs/decisions/adapter-core.md#unread-counters</remarks>
    private int? ReadBodyCount(DocumentEntry document, List<string> unverified)
    {
        if (document.Document is null)
        {
            unverified.Add("body_count_not_applicable — у документа нет трёхмерной модели "
                           + "(чертёж/фрагмент): коллекции тел нет, и 0 означал бы «тел нет»");
            return null;
        }

        var count = CountBodies(document);
        if (count < 0)
        {
            unverified.Add("body_count_unread — коллекция тел КОМПАС не ответила: число тел НЕ "
                           + "ПРОЧИТАНО, а не ноль");
            return null;
        }

        return count;
    }

    /// <summary>Feature count for the context: a number when read, null with a named reason when not.</summary>
    /// <remarks>INVARIANT: a document whose kind has no model feature tree (a drawing, a fragment) gets a
    /// named "not applicable", not a zero that reads as a measurement.
    /// History: docs/decisions/adapter-core.md#unread-counters</remarks>
    private int? ReadFeatureCount(DocumentEntry document, List<string> unverified)
    {
        if (!ModelFeatureTree.Applies(document.Kind))
        {
            unverified.Add("feature_count_not_applicable — у документа этого типа нет дерева признаков "
                           + "(чертёж/фрагмент): 0 означал бы «признаков нет», а не «неприменимо»");
            return null;
        }

        var count = TryCountFeatures(document);
        if (count is null)
        {
            unverified.Add("feature_count_unread — коллекция признаков КОМПАС не ответила: число "
                           + "признаков НЕ ПРОЧИТАНО, а не ноль");
        }

        return count;
    }

    /// <summary>Component count for the context, with "the structure did not resolve" named apart from
    /// "the assembly has no components". History: docs/decisions/adapter-core.md#unread-counters</summary>
    private int? ReadComponentCount(DocumentEntry document, List<string> unverified)
    {
        var count = TryCountComponents(document);
        if (count is null)
        {
            unverified.Add("component_count_unread — структуру сборки (IPart7.PartsEx) прочитать не "
                           + "удалось: число компонентов НЕ ПРОЧИТАНО, а не ноль");
        }

        return count;
    }

    /// <summary>Component count that keeps "could not be read" apart from "no components".</summary>
    /// <remarks><see cref="CountComponents"/> answers 0 when the API7 structure does not resolve, and for
    /// an assembly that is "not read", not "empty". History: docs/decisions/adapter-core.md#unread-counters</remarks>
    private int? TryCountComponents(DocumentEntry document)
    {
        var notes = new List<string>();
        return TopPart7(document, notes) is null ? null : CountComponents(document);
    }

    /// <summary>Assembly component count — from the STRUCTURE (<c>IPart7.PartsEx</c>), not the API5 collection.</summary>
    /// <remarks>MEASURED: the API5 <c>EntityCollection(o3d_part = 104)</c> route is not a component count;
    /// the count comes from API7 <c>IAssemblyDocument.TopPart</c> → <c>IPart7.PartsEx(ksAllParts)</c>,
    /// recursively over subassemblies. LIMIT: the walk is bounded by depth (64 levels), so a subassembly
    /// cycle cannot loop the server.
    /// History: docs/decisions/adapter-core.md#component-count-structure</remarks>
    public int CountComponents(DocumentEntry document)
    {
        var notes = new List<string>();
        var top = TopPart7(document, notes);
        if (top is null)
        {
            return 0;
        }

        var count = 0;
        CountComponentsInto(top, ref count, depth: 0, notes);
        return count;
    }

    private const int MaxComponentDepth = 64;

    private void CountComponentsInto(IPart7 node, ref int count, int depth, List<string> notes)
    {
        if (depth >= MaxComponentDepth)
        {
            notes.Add($"component_depth_limit — обход структуры остановлен на глубине {MaxComponentDepth}");
            return;
        }

        foreach (var child in ChildrenOf(node, notes))
        {
            count++;
            var isDetail = Bool(() => child.Detail);
            if (isDetail is null)
            {
                // An unread "detail/assembly" flag is not replaced by `true` or `false`: the walk under an
                // unknown node is NOT continued, and an unread value must not PERMIT the walk.
                notes.Add("component_detail_unread — признак «деталь/сборка» не прочитан: обход под " +
                          "этим узлом не продолжен, число компонентов может быть неполным");
                continue;
            }

            if (isDetail == false)
            {
                CountComponentsInto(child, ref count, depth + 1, notes);
            }
        }
    }

    /// <summary>Raise the revision and move the document's references with it.</summary>
    /// <param name="reason">Recorded for diagnostics ("extrude", "rebuild", …).</param>
    /// <param name="invalidateAll">True when the model was re-read or rebuilt rather than edited by this
    /// server: then handles from the previous revision must not resolve. False for an ordinary mutation.</param>
    public void BumpRevision(DocumentEntry document, string reason, bool invalidateAll = false)
    {
        document.Revision++;
        References.RevisionForward(document.Id, document.Revision, invalidateAll);

        // The single point every mutation passes through, so the redraw does not depend on which operation
        // changed the model. In hidden mode it does nothing (see RefreshViewAfterMutation).
        RefreshViewAfterMutation(document);

        if (invalidateAll)
        {
            // Analytic profile areas belong to sketch handles; once those stop resolving, a stale area must
            // not be reused as the expected volume of a later feature. The same covers the drawn profile's
            // extent and the plane it was drawn on.
            foreach (var orphan in _sketchProfiles.Keys.Where(key => !References.TryGet(key, out _)).ToArray())
            {
                _sketchProfiles.Remove(orphan);
            }

            foreach (var orphan in _sketchProfileBox.Keys.Where(key => !References.TryGet(key, out _)).ToArray())
            {
                _sketchProfileBox.Remove(orphan);
            }

            foreach (var orphan in _sketchPlaneBase.Keys.Where(key => !References.TryGet(key, out _)).ToArray())
            {
                _sketchPlaneBase.Remove(orphan);
            }

            foreach (var orphan in _sketchPlaneHint.Keys.Where(key => !References.TryGet(key, out _)).ToArray())
            {
                _sketchPlaneHint.Remove(orphan);
            }
        }

        document.Fingerprint = ComputeFingerprint(document);

        // The fingerprint taken HERE is not "the last observation" of the model: KOMPAS may recompute the
        // box between two reads. The marker keeps that from reading as an external change.
        document.OwnChangesSinceObservation++;

        document.LastRevisionReason = reason;

        // Our own rebuild raises the same event as a foreign one: the burst keeps it from bumping twice.
        document.Events.ExpectOwnBurst();

        // Bumping the revision does NOT confirm savedness: the only place a document is declared saved is a
        // confirmed write to file (SaveDocument); doing it here would defeat both close guards.
        document.SaveState = DocumentSaveTracking.AfterMutation();
    }

    public void CloseDocument(DocumentEntry document, DirtyPolicy dirtyPolicy)
    {
        var state = SaveStateOf(document);
        switch (DocumentSaveTracking.Decide(state, dirtyPolicy))
        {
            case CloseAction.Refuse:
                throw new KompasContractException(
                    ErrorCodes.DocumentDirty,
                    "Документ изменён и не сохранён; закрытие отклонено. Выход: dirty_policy=discard - "
                    + "закрыть без сохранения (несохранённые изменения теряются), либо kompas_save_document "
                    + "и затем закрытие.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["dirty_state"] = state.ToString(),
                    });

            case CloseAction.SaveThenClose:
                // A failed save throws — the document stays open and still modified, not "closed with
                // the edit lost".
                SaveDocument(document, targetPath: null);
                break;
        }

        // INVARIANT: the cached API7 view and the event subscription reference the document while it is
        // alive; release them BEFORE the close call, never after it. DOC: eventscommon.html.
        var releasedReferences = References.ForDocument(document.Id).Count;
        var hadEventsSubscription = document.EventsSubscription is not null;
        ReleaseDocumentViews(document);
        References.InvalidateDocument(document.Id, ReleaseComPayload);

        // Close through the DOCUMENTED route with an explicit "what happens to unsaved changes": the
        // option-less API5 close() puts the question back to a user who is not there. DOC:
        // ikompasdocument_close.html. History: docs/decisions/host.md#shutdown-no-orphans
        var close = CloseDiscarding(document);
        if (!close.Confirmed)
        {
            // INVARIANT: a close the kernel did not confirm is a MUTATION with an UNKNOWN outcome, not a
            // success. MEASURED: with the CAD connection lost the close route answers a COM failure, and
            // reporting "closed" would claim the one thing this session cannot observe. The entry stays
            // registered and the refusal names the reason and the revision to continue from.
            // History: docs/decisions/adapter-core.md#stale-document-id
            throw new KompasContractException(
                ErrorCodes.OutcomeUnknown,
                CloseOutcomeUnknownMessage(close.Note ?? "причина не названа", releasedReferences,
                    hadEventsSubscription),
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: CloseOutcomeUnknownDetails(
                    document.Id, close.Note ?? "причина не названа", document.Revision,
                    releasedReferences, hadEventsSubscription));
        }

        DropDocument(document, alreadyClosed: true);
    }

    private void DropDocument(DocumentEntry document, bool alreadyClosed = false)
    {
        References.InvalidateDocument(document.Id, ReleaseComPayload);
        _documents.Remove(document.Id);

        // The subscription belongs to the document that is leaving. DOC: ksdocumentfilenotify_closedocument.html
        // - "При обработке данного события необходимо отписаться от всех событий, связанных с закрываемым
        // документом." A document already closed answers the release with an error, which is why the
        // release itself never throws. The cached API7 view is released by the same call.
        ReleaseDocumentViews(document);
        try
        {
            if (alreadyClosed)
            {
                // The caller already closed the document through the documented route, with the option
                // that says what happens to unsaved changes (CloseDiscarding). Closing a second time
                // through the option-less API5 route would put the question back.
                return;
            }

            // A drawing created through the API7 route closes through its own API7 IKompasDocument.Close;
            // one created/opened through API5 closes through its 2D handle. A 3D document closes through
            // the 3D handle. Each branch names the handle it actually holds.
            if (document.Document is not null)
            {
                document.Document.close();
            }
            else if (document.Drawing is not null)
            {
                document.Drawing.ksCloseDocument();
            }
            else if (document.Drawing7 is not null)
            {
                // Save-then-close was already performed by CloseDocument before the drop, so the drop
                // itself discards. DOC: ikompasdocument_close.html + documentcloseoptions.html
                // (kdDoNotSaveChanges = 0). MEASURED: the close returns Boolean, reported nowhere — the
                // registry entry is removed regardless, exactly as for the other two handles.
                if (document.Drawing7 is IKompasDocument kompasDocument)
                {
                    kompasDocument.Close(DocumentCloseOptions.kdDoNotSaveChanges);
                }
            }
            else if (document.SpecificationDocument is IKompasDocument specification)
            {
                // A .spw was obtained from API7, so it closes through the same documented
                // IKompasDocument.Close with the "discard" option (documentcloseoptions.html).
                specification.Close(DocumentCloseOptions.kdDoNotSaveChanges);
            }
        }
        catch (Exception ex) when (ex is COMException)
        {
            // Already closed by the user; the registry entry is gone regardless.
        }
        finally
        {
            if (document.Document is not null)
            {
                // BOOKKEEPING, not a read: the CACHED part handle is released. Re-acquiring it through
                // `PartNow()` after the close above asked a closed document for its root part and threw
                // out of a `finally` — the registry entry then survived the close it had just performed.
                ComApartment.Release(document.Part);
            }

            ComApartment.Release(document.Document);
            ComApartment.Release(document.Drawing);
            ComApartment.Release(document.SpecificationDocument);
        }
    }

    /// <summary>The refusal text when a document close could not be confirmed.</summary>
    /// <remarks>INVARIANT: the answer names the references and the event subscription that were already
    /// released before the close attempt; staying silent would hide a real loss of change detection.
    /// TEST: DocumentCloseOutcomeTests.</remarks>
    internal static string CloseOutcomeUnknownMessage(
        string note, int releasedReferences, bool hadEventsSubscription)
    {
        var subscription = hadEventsSubscription ? "снята" : "отсутствовала";
        return "Закрытие документа НЕ подтверждено: " + note + ". Исход неизвестен: КОМПАС мог закрыть "
            + "документ и мог не закрыть. Перед попыткой закрытия сняты ссылки документа ("
            + releasedReferences.ToString(CultureInfo.InvariantCulture) + "); подписка на события "
            + subscription + ". Если документ остался открыт, они не восстановлены. Документ остаётся "
            + "зарегистрированным, повтор того же вызова не гарантирует исхода — перечитайте контекст "
            + "(kompas_get_context) и решите заново.";
    }

    /// <summary>Structured state loss carried by an unconfirmed close.</summary>
    internal static Dictionary<string, object?> CloseOutcomeUnknownDetails(
        string documentId, string note, long revision, int releasedReferences, bool hadEventsSubscription) =>
        new()
        {
            ["document_id"] = documentId,
            ["reason"] = note,
            ["revision_after"] = revision,
            ["references_released"] = releasedReferences,
            ["event_subscription_released"] = hadEventsSubscription,
            ["event_subscription_restored"] = false,
        };

    /// <summary>Release the cached API7 view and the event subscription of a document that is leaving.</summary>
    /// <remarks>INVARIANT: both are released before the document is closed. MEASURED: after the change the
    /// Windows Application Error events stopped; the exact COM type that caused them is not named.
    /// ASSUMPTION: a wrapper left to the finalizer can outlive the document. DOC: eventscommon.html.
    /// History: docs/decisions/part-ops.md#document-reference-release</remarks>
    private void ReleaseDocumentViews(DocumentEntry document)
    {
        if (_api7Bridges.TryGetValue(document.ApplicationId, out var bridge))
        {
            bridge.Invalidate(document.Id);
        }

        document.EventsSubscription?.Dispose();
        document.EventsSubscription = null;
    }

    /// <summary>Release one reference's COM payload while the document that owns it is still alive.</summary>
    /// <remarks>MEASURED: releasing before close made the Application Error events disappear; which COM
    /// type caused them is not named. ASSUMPTION: a wrapper left to the finalizer can outlive its document.
    /// TEST: ReferenceReleaseTests. History: docs/decisions/part-ops.md#document-reference-release</remarks>
    private static void ReleaseComPayload(object? payload) => ComApartment.Release(payload);

    public SaveDocumentResult SaveDocument(DocumentEntry document, string? targetPath)
    {
        var path = targetPath is null ? document.Path : NormalizePath(targetPath);
        if (path is null)
        {
            // The document has no file name: per the docs Save() writes "to the file with the previously set
            // name", and calling it without a name yields either a name prompt or false. A new document with
            // no path therefore refuses explicitly rather than "saving" silently.
            throw new KompasContractException(
                ErrorCodes.SaveFailed,
                "Сохранить документ без имени нельзя: путь не задан ни документом, ни вызовом.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });
        }

        // The extension of a NAMED target states the kind, and KOMPAS writes the file by it — but not always with
        // the document's kind: MEASURED, with a VISIBLE application an assembly saved to 'x.m3d' lands as a part
        // (FileType=4, no components) while the answer says kind=assembly, and a hidden application keeps the
        // document's kind. The extension cannot decide the outcome, so the written file's OWN marker is read after
        // the write and a file of another kind is never published as a success.
        // History: docs/decisions/files.md#save-extension-kind
        var expectedExtension = DocumentFileKind.ExtensionFor(document.Kind);
        var targetStatesAnotherKind = targetPath is not null && expectedExtension is not null
            && !DocumentFileKind.MatchesSaveTarget(path, document.Kind);
        var extensionWarning = targetStatesAnotherKind
            ? $"save_target_states_another_kind — цель '{Path.GetExtension(path)}' называет не тот вид, что "
              + $"документ ({document.Kind}, '{expectedExtension}'): КОМПАС пишет файл по расширению, поэтому вид "
              + "записанного файла проверяется чтением самого файла, а не расширения"
            : null;

        // WRITING TO THE FILE OF A DOCUMENT OPENED READ-ONLY. A call without target_path carries no path
        // field, so the Host's policy does not check it (defect H4). Saving "in place" is closed here,
        // while "save as" to a named path stays allowed.
        // History: docs/decisions/adapter-core.md#readonly-save-guard
        if (targetPath is null && document.Access == DocumentAccess.ReadOnly)
        {
            throw new KompasContractException(
                ErrorCodes.PathNotAllowed,
                $"Сохранение документа «{document.Id}» в его файл '{path}' отклонено: документ открыт " +
                "с access=read_only. Запись в исходный файл этим доступом не разрешена; укажите " +
                "target_path внутри записываемого корня.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["path"] = path,
                    ["access"] = "read_only",
                });
        }

        // The target's FOLDER is created when it is absent, exactly as every export tool of this product
        // already does: one product, one answer to "what if the folder does not exist yet". A folder that
        // cannot be created is a refusal naming it, not a save that later reports target_missing.
        // History: docs/decisions/files.md#save-directory
        var directory = SaveTargetDirectory.Ensure(path);
        if (directory.Error is not null)
        {
            throw new KompasContractException(
                ErrorCodes.SaveFailed,
                $"Каталог сохранения '{directory.Directory}' отсутствует и создать его не удалось: "
                + directory.Error + ". Документ не сохранён.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["path"] = path,
                    ["directory"] = directory.Directory,
                    ["reason"] = "target_directory_unavailable",
                });
        }

        // INVARIANT: success is proved by the FILE, never by the call's answer. DOC: ksdocument3d_saveas.html
        // («TRUE - в случае успешного завершения»); ksapi_ikompasdocument_saveas.html («false - неуспешное
        // (например, нет прав на запись/перезапись файла)»). The write can also end in '<имя>.$$$' beside an
        // untouched target while the call answers TRUE, which neither page covers — so the stamp is taken
        // BEFORE the call and compared with the one after it.
        // History: docs/decisions/files.md#save-file-write
        // SUBASSEMBLY FILES: a save of a parent assembly WRITES the files of the subassemblies whose
        // components were changed (MEASURED), so their stamps are taken HERE, before the call, for the same
        // reason the target's are: a stamp taken afterwards cannot tell this save from the previous one.
        // History: docs/decisions/assembly-ext.md#nested-implemented
        var nestedNotes = new List<string>();
        var nestedFiles = document.Kind == DocumentKind.Assembly
            ? NestedSourceFiles(document, nestedNotes)
            : [];
        var nestedBefore = nestedFiles.ToDictionary(
            file => file, SavedFileWrite.Capture, StringComparer.OrdinalIgnoreCase);
        if (nestedFiles.Count > 0)
        {
            WaitForNestedRebuild(document, nestedNotes);
        }

        var before = SavedFileWrite.Capture(path);
        var temporaryPath = path + SavedFileWrite.TemporarySuffix;
        var temporaryBefore = SavedFileWrite.Capture(temporaryPath);
        var mode = targetPath is null ? "Save" : "SaveAs";

        // One documented call of the handle this document carries. A local function, because the save may be
        // repeated ONCE by the SAME call (see the loop).
        bool SaveThroughDocumentedRoute()
        {
            if (document.Document is not null)
            {
                return targetPath is null
                    ? document.Document.Save()
                    : document.Document.SaveAs(path);
            }

            if (document.Drawing is not null)
            {
                // A drawing saves through its documented 2D route: ksDocument2D.ksSaveDocument(fileName)
                // (ksdocument2d.html). It has no "save to previous name" form, so a document that has a path
                // but no target_path still passes that path explicitly.
                return document.Drawing.ksSaveDocument(path);
            }

            if (document.Drawing7 is IKompasDocument kompasDocument)
            {
                // An API7-created drawing has no API5 2D handle and saves through IKompasDocument.
                // DOC: ikompasdocument_save.html — Save() writes to the document's own file;
                // ikompasdocument_saveas.html — SaveAs(path) writes to a named file. MEASURED: both return
                // Void, so the write is confirmed ONLY by the file, never by a return value.
                if (targetPath is null)
                {
                    kompasDocument.Save();
                }
                else
                {
                    kompasDocument.SaveAs(path);
                }

                return true;
            }

            if (document.SpecificationDocument is IKompasDocument specification)
            {
                // The same documented pair on the same base interface: a .spw has no 3D and no 2D handle.
                // History: docs/decisions/bom.md#spec-read-spw
                if (targetPath is null)
                {
                    specification.Save();
                }
                else
                {
                    specification.SaveAs(path);
                }

                return true;
            }

            throw new KompasContractException(
                ErrorCodes.SaveFailed,
                $"Документ «{document.Id}» не имеет ни 3D-, ни 2D-дескриптора: сохранять нечем.",
                RetryPolicy.SameOperationId,
                details: new Dictionary<string, object?> { ["document_id"] = document.Id });
        }

        // INVARIANT: the stamps of the FIRST call stay the baseline for its one repeat, so a repeat that only
        // moved the target's write time cannot confirm the content the first call left in the temporary file.
        SavedFileStamp? after = null;
        string[]? warnings = null;
        var earlierAttempts = new List<Dictionary<string, object?>>();
        for (var attempt = 1; ; attempt++)
        {
            var ok = SaveThroughDocumentedRoute();
            after = SavedFileWrite.Capture(path);
            var temporaryAfter = SavedFileWrite.Capture(temporaryPath);

            if (!ok)
            {
                // A failed save does not clear the state: the document stays modified.
                // INVARIANT: the refusal carries the КОМПАС error code, read through the documented route, so
                // a client sees WHY the save failed and not only that the boolean was false. DOC:
                // iapplication_kompaserror.html → IKompasError.Code/Description; ksapi_ikompasdocument_save.html —
                // «false - неуспешное (например, нет прав на перезапись файла)».
                // MEASURED: a save onto a target another process holds answers false and can leave the target
                // TRUNCATED (0 bytes), so the file state travels with the refusal as well.
                // History: docs/decisions/adapter-core.md#kompas-error-route
                var failed = CodeDetails(new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["path"] = path,
                    ["mode"] = mode,
                }, document);
                failed[SavedFileWrite.DetailKey] = SaveFailureSnapshot(
                    path, mode, callResult: false, reason: "call_returned_false", attempt,
                    before, after, temporaryBefore, temporaryAfter, earlierAttempts);

                throw new KompasContractException(
                    ErrorCodes.SaveFailed,
                    $"Сохранение не подтверждено возвращаемым значением ({mode}). Файл-цель после вызова: "
                    + $"{DescribeFileState(after)}.",
                    RetryPolicy.SameOperationId,
                    partialEffects: true,
                    details: failed);
            }

            var unconfirmed = SavedFileWrite.UnconfirmedReason(before, after, temporaryBefore, temporaryAfter);
            if (unconfirmed is null)
            {
                if (attempt > 1)
                {
                    warnings = new[]
                    {
                        $"Сохранение подтверждено ПОВТОРОМ того же вызова: первая попытка оставила содержимое "
                        + $"модели во временном файле '{temporaryPath}' и не заменила файл-цель.",
                    };
                }

                break;
            }

            earlierAttempts.Add(SaveFailureSnapshot(
                path, mode, callResult: true, unconfirmed, attempt,
                before, after, temporaryBefore, temporaryAfter));

            if (!SavedFileWrite.MayRepeat(unconfirmed, attempt))
            {
                // INVARIANT: the answer says the FILE was NOT saved and names where the model's content may
                // be. The document stays open and unsaved in KOMPAS; a client that is told "succeeded" here
                // would close the session over a file that never received the work.
                var details = CodeDetails(new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["path"] = path,
                    ["mode"] = mode,
                }, document);
                var snapshot = SaveFailureSnapshot(
                    path, mode, callResult: true, unconfirmed, attempt,
                    before, after, temporaryBefore, temporaryAfter, earlierAttempts);
                details[SavedFileWrite.DetailKey] = snapshot;

                throw new KompasContractException(
                    ErrorCodes.SaveFailed,
                    SaveNotWrittenMessage(path, unconfirmed, snapshot, attempt),
                    RetryPolicy.SameOperationId,
                    partialEffects: true,
                    details: details);
            }
        }

        // THE FILE'S OWN KIND, read from the container's marker: the extension is what KOMPAS was TOLD, not what it
        // wrote. MEASURED marker names: Kompas.m3d (part), Kompas.a3d (assembly), Kompas.cdw (drawing), Kompas.frw
        // (fragment), Kompas.spw (specification). A file of another kind is a refusal, never a success: the client
        // asked for THIS document to be saved, and the file holds another one.
        // History: docs/decisions/files.md#save-extension-kind
        if (extensionWarning is not null)
        {
            warnings = (warnings ?? []).Concat([extensionWarning]).ToArray();
        }

        if (directory.Created)
        {
            warnings = (warnings ?? []).Concat(
            [
                $"save_directory_created — каталога '{directory.Directory}' не было, он создан этим вызовом; "
                + "создание выполняется всегда, когда каталога нет, и называется здесь, а не произносится молча",
            ]).ToArray();
        }

        var fileKind = DocumentFileKind.KindOfNativeFile(path);
        if (fileKind is { } written && written != document.Kind)
        {
            var kindDetails = new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["path"] = path,
                ["kind"] = document.Kind.ToString(),
                ["file_kind"] = written.ToString(),
                ["expected_extension"] = DocumentFileKind.ExtensionFor(document.Kind),
                ["actual_extension"] = Path.GetExtension(path),
            };
            kindDetails[SavedFileWrite.DetailKey] = SaveFailureSnapshot(
                path, mode, callResult: true, reason: "file_kind_mismatch", attempt: 1,
                before, after, temporaryBefore, SavedFileWrite.Capture(temporaryPath));
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                $"Файл '{path}' записан, но его собственная метка называет вид '{written}', а не "
                + $"'{document.Kind}': КОМПАС записал файл по расширению цели, и содержимое документа видом "
                + $"'{document.Kind}' не сохранено. Ожидаемое расширение — "
                + $"'{DocumentFileKind.ExtensionFor(document.Kind)}'; сохраните в него. Файл на диске "
                + "принадлежит другому виду, и называть это сохранением документа нельзя.",
                RetryPolicy.Never,
                partialEffects: true,
                details: kindDetails);
        }

        if (fileKind is null)
        {
            warnings = (warnings ?? []).Concat(["save_file_kind_unread — вид записанного файла по его собственной "
                + "метке не прочитан: ответ называет вид документа и файл на диске, но совпадение вида файла не "
                + "подтверждено"]).ToArray();
        }

        document.Path = path;
        document.Document?.UpdateDocumentParam();
        // "Save as" to a named path was checked by the Host as writable, so writing to the document's file
        // is now allowed: the access flag follows the path rather than staying forever from the open.
        if (targetPath is not null)
        {
            document.Access = DocumentAccess.Edit;
        }

        BumpRevision(document, "save");

        // The only place savedness is declared confirmed: the operation returned success AND the file proves
        // THIS call wrote it — it is the file that is read, not a flag inside CAD.
        document.SaveState = DocumentSaveTracking.AfterConfirmedSave();
        document.SavedFileSha256 = after!.Sha256;
        document.SavedFileByteLength = after.ByteLength;
        document.SavedAtUtc = after.WrittenUtc;

        // WHICH SUBASSEMBLY FILES THIS SAVE WROTE — read from the files, never assumed: a file whose stamp
        // did not move was not written by this call, and a stamp that could not be compared is NAMED instead
        // of being counted as written or as untouched.
        var nestedWritten = new List<string>();
        foreach (var file in nestedFiles)
        {
            var stampAfter = SavedFileWrite.Capture(file);
            var stampBefore = nestedBefore[file];
            if (stampAfter is not { Exists: true })
            {
                nestedNotes.Add($"subassembly_file_not_written — «{file}»: "
                                + (stampAfter is null ? "отметка после сохранения не прочитана"
                                    : "файла после сохранения нет")
                                + ", поэтому запись его этим сохранением не подтверждена");
                continue;
            }

            if (stampBefore is not { Exists: true })
            {
                nestedNotes.Add($"subassembly_file_not_compared — «{file}»: отметка до сохранения не "
                                + "прочитана, сверять не с чем; считать ли файл записанным — неизвестно");
                continue;
            }

            if (stampBefore.ByteLength != stampAfter.ByteLength
                || stampBefore.WrittenUtc != stampAfter.WrittenUtc
                || !string.Equals(stampBefore.Sha256, stampAfter.Sha256, StringComparison.Ordinal))
            {
                nestedWritten.Add(file);
            }
        }

        if (nestedNotes.Count > 0)
        {
            warnings = (warnings ?? []).Concat(nestedNotes).ToArray();
        }

        return new SaveDocumentResult(
            path,
            after.ByteLength,
            after.Sha256!,
            Context(document, includeTopology: false),
            document.Revision,
            warnings,
            nestedWritten,
            fileKind?.ToString(),
            // WHAT THIS ANSWER ACTUALLY PROVED. The file on disk was replaced BY THIS CALL and its own
            // container was parsed (the kind marker), so the level is syntax_checked; the model's own
            // entities inside the file were NOT re-read, and that gap is named instead of implied.
            // A container whose marker could not be read is only file_created: parsing it failed.
            // History: docs/decisions/files.md#save-verification-level
            fileKind is null ? VerificationLevel.FileCreated : VerificationLevel.SyntaxChecked,
            new[]
            {
                "saved_file_contents_not_reopened — записанный файл не переоткрыт КОМПАС: тела, признаки "
                + "и объём из него не перечитаны, подтверждена структура контейнера и его метка вида",
            });
    }

    /// <summary>What the file on disk holds, in words a client can act on: a size, or the reason it is not
    /// there. Never a bare "0": "absent" and "empty" are different answers.</summary>
    private static string DescribeFileState(SavedFileStamp? stamp) => stamp switch
    {
        null => "не прочитан (файл занят или недоступен)",
        { Exists: false } => "файла на диске нет",
        { ByteLength: 0 } => "0 байт (файл пуст)",
        { } present => $"{present.ByteLength} байт",
    };

    /// <summary>The file evidence of a save attempt: the target and the temporary file beside it before and
    /// after the call, the call's answer, the reason and the attempt's number. Built AT the refusal, so a save
    /// that failed once carries its own facts instead of a guess made afterwards.</summary>
    /// <remarks>INVARIANT: the temporary file is described by its own BEFORE and AFTER stamps — its appearance
    /// or change during the call is where the model's content goes when KOMPAS does not replace the target.
    /// History: docs/decisions/files.md#save-file-write</remarks>
    private static Dictionary<string, object?> SaveFailureSnapshot(
        string path, string mode, bool callResult, string reason, int attempt,
        SavedFileStamp? before, SavedFileStamp? after,
        SavedFileStamp? temporaryBefore, SavedFileStamp? temporaryAfter,
        IReadOnlyList<Dictionary<string, object?>>? earlierAttempts = null)
    {
        var snapshot = new Dictionary<string, object?>
        {
            ["target_path"] = path,
            ["mode"] = mode,
            ["attempt"] = attempt,
            ["call_result"] = callResult,
            ["reason"] = reason,
            ["target_before"] = SavedFileWrite.Describe(before),
            ["target_after"] = SavedFileWrite.Describe(after),
            ["temporary_path"] = path + SavedFileWrite.TemporarySuffix,
            ["temporary_before"] = SavedFileWrite.Describe(temporaryBefore),
            ["temporary_after"] = SavedFileWrite.Describe(temporaryAfter),
        };
        if (earlierAttempts is { Count: > 0 })
        {
            snapshot["earlier_attempts"] = earlierAttempts;
        }

        return snapshot;
    }

    /// <summary>The refusal text of a save the call reported as done and the file did not: it says the file
    /// was NOT saved, names the reason, and says where the content most likely went.</summary>
    private static string SaveNotWrittenMessage(
        string path, string reason, Dictionary<string, object?> snapshot, int attempts)
    {
        var what = reason switch
        {
            "target_missing" => "файла-цели на диске нет после вызова",
            "target_empty" => "файл-цель после вызова пуст",
            "target_unchanged" => "цель не изменилась: её содержимое и время записи те же, что до вызова",
            SavedFileWrite.ContentLeftInTemporary =>
                "цель не заменена, а временный файл рядом появился или изменился за этот вызов",
            _ => "файл-цель не прочитан с диска",
        };
        var message = $"Файл НЕ сохранён: {what} (путь '{path}', причина: {reason}). "
            + "Документ в КОМПАС остаётся открытым и несохранённым.";

        // The folder is created before the call, so an absent one HERE is a fact about the refusal and the
        // one thing the client can still fix by hand.
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            message += $" Каталог-цель '{directory}' на момент отказа отсутствует.";
        }
        if (attempts > 1)
        {
            message += " Сохранение повторено один раз документированным вызовом; снимок первой попытки - "
                + "в details.failure_snapshot.earlier_attempts.";
        }

        if (reason != SavedFileWrite.ContentLeftInTemporary
            && snapshot["temporary_after"] is Dictionary<string, object?> temporary
            && temporary["state"] as string == "present")
        {
            message += $" Новое содержимое, вероятно, осталось во временном файле "
                + $"'{path}{SavedFileWrite.TemporarySuffix}' ({temporary["bytes"]} байт).";
        }

        return message;
    }

    public void Dispose()
    {
        foreach (var document in _documents.Values.ToArray())
        {
            try
            {
                DropDocument(document);
            }
            catch (Exception ex) when (ex is KompasContractException or COMException)
            {
                // Shutdown must not be blocked by one stuck document.
            }
        }

        _applications.Clear();
    }
}

/// <summary>An application the Worker holds a live COM handle to.</summary>
public sealed record ApplicationEntry(
    string Id,
    KompasObject Application,
    int ProcessId,
    ApplicationOwnership Ownership,
    string ConnectedAs,
    string Version,
    ApplicationBlockDto? Identity = null)
{
    /// <summary>The mode in which this instance should create and open documents. Derived from the observed
    /// application visibility after make_visible is applied, not from what was requested: showing the
    /// application does not mean showing already open documents.</summary>
    public bool DocumentsVisible { get; set; }

    /// <summary>The latest window observation: the COM property, the Windows answer, and the document window
    /// titles.</summary>
    public Api5Session.WindowObservation? Window { get; set; }

    public Api5Session.WindowObservation Observe() =>
        (Window = Api5Session.ObserveApplicationWindow(Application));

    public ApplicationInfoDto ToDto(int openDocuments)
    {
        // The observation is taken afresh: the window state can change outside the session.
        var observed = Observe();
        return new ApplicationInfoDto
        {
            ApplicationId = Id,
            ProcessId = ProcessId,
            Version = Version,
            Application = Identity,
            Ownership = Ownership,
            ConnectedAs = ConnectedAs,
            ExecutablePath = KompasInteropResolver.LocalServerPath(Api5Session.KompasProgId),

            // Visible when both the COM property and Windows agree: "a PID is obtained from the HWND" was
            // falsely positive by construction, since a hidden window also has an HWND.
            Visible = observed.Visible,
            ApplicationVisibleByCom = observed.ComProperty,
            ApplicationWindowVisibleByWindows = observed.WindowVisible,
            WindowHandle = observed.WindowHandle,
            DocumentVisibleTitles = observed.VisibleChildTitles,
            VisibilityObservationError = observed.Error,
            DocumentsVisible = DocumentsVisible,
            OpenDocumentCount = openDocuments,
        };
    }

    public static int? ProcessIdOf(KompasObject application) => Api5Session.ProcessIdOf(application);
}

/// <summary>One rescue copy taken while stopping an instance this server launched: where it was written,
/// or the named reason there is none.</summary>
/// <remarks>"No copy" and "copy taken" are different states and are never conflated: a rescue copy that
/// could not be written means the edits WERE dropped, and the client has to be told.
/// History: docs/decisions/files.md#rescue-copies</remarks>
public sealed record OwnedShutdownRescue(string DocumentId, string? Path, string? Reason)
{
    /// <summary>The NAMED reason of a document whose rescue copy did not fit the session-end budget.</summary>
    /// <remarks>"No copy" and "copy taken" are different states; so are "no copy because it failed" and
    /// "no copy because the window ran out". The client is told which one it got.
    /// History: docs/decisions/host.md#shutdown-many-docs</remarks>
    public const string BudgetExhausted =
        "спасательная копия НЕ снята: истёк бюджет завершения сеанса (правки теряются)";
}

/// <summary>What stopping an instance this server launched actually did.</summary>
/// <remarks>Rescued - one entry per document with unsaved changes; a document the budget cut short
/// carries <see cref="OwnedShutdownRescue.BudgetExhausted"/> and no path. Problems - named failures of
/// the close/quit steps. QuitIssued / ProcessExited / KilledByPid / ProcessId - whether <c>Quit()</c>
/// returned, whether the process is gone (the orphan number), whether the PID had to be terminated.
/// BudgetMs / RescueSkippedByBudget / CloseSkippedByBudget / phase times - the budget and what it cut
/// short, so "all rescued" and "the budget was the limit" are different answers.
/// History: docs/decisions/host.md#shutdown-many-docs</remarks>
public sealed record OwnedShutdownReport(
    IReadOnlyList<OwnedShutdownRescue> Rescued,
    IReadOnlyList<string> Problems,
    bool QuitIssued,
    bool ProcessExited,
    bool KilledByPid,
    int? ProcessId,
    int BudgetMs,
    int RescueSkippedByBudget,
    int CloseSkippedByBudget,
    long RescueMs,
    long CloseMs,
    long QuitMs);

/// <summary>A document registered by the server, with its live COM handles and revision.</summary>
/// <remarks>MEASURED: a DRAWING has no <c>ksDocument3D</c>/<c>ksPart</c> at all — it is an API5
/// <c>ksDocument2D</c> (created by <c>ksCreateDocument</c>) and an API7 <c>IDrawingDocument</c>. The two
/// 3D handles are therefore nullable, and every 3D route names its absence instead of dereferencing null.
/// History: docs/decisions/drawings.md#document-entry</remarks>
public sealed class DocumentEntry
{
    public DocumentEntry(
        string id, string applicationId, DocumentKind kind, string? path,
        ksDocument3D? document, ksPart? part, ksDocument2D? drawing = null,
        IDrawingDocument? drawing7 = null, IKompasDocument? specification = null)
    {
        Id = id;
        ApplicationId = applicationId;
        Kind = kind;
        Path = path;
        Document = document;
        Part = part;
        Drawing = drawing;
        Drawing7 = drawing7;
        SpecificationDocument = specification;
    }

    public string Id { get; }

    public string ApplicationId { get; }

    public DocumentKind Kind { get; internal set; }

    public string? Path { get; internal set; }

    /// <summary>The access mode the document is open in. It decides whether ITS file may be written: a save
    /// call without <c>target_path</c> carries no path field and the Host's policy does not judge it.
    /// Defaults to <see cref="DocumentAccess.Edit"/> — a created document has no file of its own yet.</summary>
    public DocumentAccess Access { get; set; } = DocumentAccess.Edit;

    /// <summary>Whether the server holds a LIVE CAD handle for the document — i.e. it is open in KOMPAS
    /// right now. INVARIANT: a mutation runs only on such a document, so its FILE is held by KOMPAS and
    /// must not be overwritten from a control copy; the decision is <see
    /// cref="KompasMcp.Domain.Files.ControlCopyRestorePolicy"/>, this is the fact it is fed.</summary>
    public bool OpenInKompas => Document is not null || Drawing is not null || Drawing7 is not null
                                || SpecificationDocument is not null;

    /// <summary>The API7 handle of a specification document (<c>.spw</c>), set by the open that yielded
    /// it. Null for every other kind: a model and a drawing never carry one.</summary>
    /// <remarks>DOC: <c>idocuments_open.html</c> returns <c>IKompasDocument</c>. The handle is kept because
    /// the rows are read through <c>IKompasDocument.SpecificationDescriptions</c>, which belongs to that
    /// interface and not to a 3D document. History: docs/decisions/bom.md#spec-read-spw</remarks>
    public IKompasDocument? SpecificationDocument { get; }

    /// <summary>The API5 3D document handle. Null for a drawing.</summary>
    public ksDocument3D? Document { get; }    /// <summary>The 3D handle as a NON-NULL value, or a NAMED refusal. Every 3D-only operation reads the
    /// document through this member so that calling one on a drawing yields <c>DOCUMENT_KIND_MISMATCH</c>
    /// rather than a null dereference — the crash would be an instrument defect, not a fact about the
    /// document. Same contract as <see cref="Require3D"/>, kept as a property for call-site ergonomics.</summary>
    public ksDocument3D Document3D => Document
        ?? throw new KompasContractException(
            ErrorCodes.WrongDocumentKind,
            $"Документ «{Id}» имеет тип {Kind}: трёхмерный маршрут к нему не применим.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["kind"] = Kind.ToString() });

    /// <summary>The API5 root part handle. Null for a drawing.</summary>
    public ksPart? Part { get; }

    /// <summary>The API5 2D document handle (<c>ksDocument2D</c>). Non-null only for a drawing; a 3D
    /// document reaches 2D only through a sketch edit, which is a different, transient handle.</summary>
    public ksDocument2D? Drawing { get; }

    /// <summary>The API7 drawing handle. Set at creation when the drawing was made through the API7 route
    /// (<c>IDocuments.Add</c>), and — MEASURED — ALSO cached here after the FIRST successful resolution of
    /// a reopened drawing by the bridge. A reopened drawing has no native handle, so without the cache
    /// every call re-transfers the API5 2D handle; that transfer was measured to stop yielding a drawing
    /// once another document has been created and closed in the same session, while the draft obtained
    /// beforehand keeps working. Holding the first successful value keeps later calls from depending on a
    /// transfer that can degrade. Null when the drawing was never resolved as an API7 drawing.
    /// History: docs/decisions/drawings.md#create-drawing</summary>
    public IDrawingDocument? Drawing7 { get; internal set; }

    /// <summary>Which stage produced <see cref="Drawing7"/>, for the refusal diagnosis: the API7 route
    /// that minted the native handle, or the bridge transfer / fresh transfer / collection scan that
    /// resolved a reopened drawing. Recorded so a LATER refusal can say whether the handle it is now
    /// missing was ever obtained, and how.</summary>
    public string? Drawing7Resolution { get; internal set; }

    /// <summary>The 3D handle, or a NAMED refusal: a drawing has no <c>ksDocument3D</c>, and a null
    /// dereference would be an instrument crash, not a fact about the document.</summary>
    public ksDocument3D Require3D() => Document
        ?? throw new KompasContractException(
            ErrorCodes.WrongDocumentKind,
            $"Документ «{Id}» имеет тип {Kind}: трёхмерный маршрут к нему не применим.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?> { ["kind"] = Kind.ToString() });

    /// <summary>The visibility mode this document was created or opened in: inherited from the application
    /// instance. Separate from <see cref="Visible"/>: what was requested and what the document reports about
    /// itself are different quantities, and conflating the two is what produced a false visible=true.</summary>
    public bool DocumentsVisible { get; set; }

    /// <summary>Re-read document state (<c>!ksDocument3D.invisibleMode</c>), null — could not be read.</summary>
    public bool? Visible { get; set; }

    /// <summary>What <c>SetActive()</c> answered: document presentation separate from application
    /// presentation.</summary>
    public bool? ActiveReported { get; set; }

    /// <summary>Current root part of the document.</summary>
    /// <remarks>The handle captured at creation goes stale once a feature is created: a cached <c>ksPart</c>
    /// returns an empty <c>BodyCollection</c> and a null <c>GetMainBody()</c>, so it is re-acquired per
    /// operation; <see cref="Part"/> stays for identity checks and release bookkeeping only.
    /// INVARIANT: a document CLOSED outside this session answers <c>GetPart(-1) = null</c> (MEASURED), so a
    /// null root part is a refusal naming the closed document — never a null dereference three calls later.
    /// History: docs/decisions/adapter-core.md#part-now-reacquire
    /// History: docs/decisions/adapter-core.md#stale-document-id</remarks>
    public ksPart PartNow()
    {
        // The CAST is explicit on purpose: `GetPart` answers a COM object the interop coerces to `ksPart`,
        // while `as` would answer null for every live document that is not already wrapped.
        if ((ksPart)Require3D().GetPart(-1) is { } part)
        {
            return part;
        }

        throw new KompasContractException(
            ErrorCodes.DocumentNotFound,
            $"Документ «{Id}» больше не отдаёт корневую деталь: он закрыт вне этого сеанса (другой клиент, " +
            "окно КОМПАС или конец пакетной обработки). Чтение и правка этого id невозможны: переоткройте " +
            "файл и возьмите новый document_id.",
            RetryPolicy.ReacquireContext,
            partialEffects: false,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = Id,
                ["reason"] = "document_closed_outside_session",
                ["path"] = Path,
            });
    }

    public long Revision { get; set; }

    /// <summary>Fingerprint of the last OBSERVATION of the model: it catches an edit made outside MCP. It is
    /// not a savedness flag — <see cref="SaveState"/> handles that.</summary>
    public string? Fingerprint { get; set; }

    /// <summary>How many of OUR OWN changes happened since the last context observation.</summary>
    /// <remarks>INVARIANT: a fingerprint taken right after a mutation is not proof of an external change. A
    /// box KOMPAS recomputes BETWEEN two reads differs from the one read at the mutation, so comparing them
    /// without this marker turned our own change into "someone else changed the model": a second revision
    /// bump and dead references (MEASURED: `set_sketch_plane` moved the revision by 2). The marker is
    /// consumed by the next observation, which adopts the observed state without a bump.
    /// LIMIT: a foreign edit landing between our mutation and the next context read is counted as ours.
    /// History: docs/decisions/adapter-core.md#external-fingerprint-read</remarks>
    public int OwnChangesSinceObservation { get; set; }

    /// <summary>How a change made outside MCP is noticed for THIS document: events when the subscription
    /// succeeded, the pre-mutation fingerprint check otherwise.</summary>
    /// <remarks>INVARIANT: <c>Reliable</c> is only claimed for a document the subscription really covers; a
    /// failed subscription leaves the document working exactly as before.
    /// History: docs/decisions/adapter-core.md#document-events</remarks>
    public ExternalChangeDetection ExternalChangeDetection { get; set; } = ExternalChangeDetection.Conservative;

    /// <summary>Marks raised by the event handler, applied before the next command.</summary>
    public DocumentEventMark Events { get; } = new();

    /// <summary>True when the EVENT path already bumped the revision for a change made outside the server,
    /// and the note for the caller has not been published yet.</summary>
    /// <remarks>INVARIANT: the marker is published exactly once, by the first context read after the burst,
    /// and a repeat neither repeats the note nor moves the revision.
    /// History: docs/decisions/adapter-core.md#document-events</remarks>
    public bool ExternalChangePending { get; set; }

    /// <summary>The subscription itself, released when the document leaves the session.</summary>
    public DocumentEventSubscription? EventsSubscription { get; set; }

    /// <summary>Savedness state: whether a write to file confirmed the current model is on disk.</summary>
    public DocumentSaveState SaveState { get; set; } = DocumentSaveState.Unknown;

    /// <summary>Hash of the file re-read after the last confirmed save.</summary>
    public string? SavedFileSha256 { get; set; }

    /// <summary>Size of the same file in bytes.</summary>
    public long? SavedFileByteLength { get; set; }

    /// <summary>Write time of the same file by the machine clock (UTC).</summary>
    public DateTime? SavedAtUtc { get; set; }

    public string LastRevisionReason { get; set; } = "create";

    /// <summary>What THIS session observed when it suppressed a feature, so that removing the suppression
    /// can be compared with the state the model was in before it. Null when this session suppressed
    /// nothing, or after a suppression was removed.</summary>
    /// <remarks>INVARIANT: only the LAST suppression is remembered. A second suppression replaces the
    /// record, and the comparison for the earlier feature is then UNAVAILABLE and named as such — losing a
    /// record may never turn into "matched". MEASURED: a suppressed feature leaves collection 110, so it
    /// cannot be asked about by position after the write; the caller's handle and the revision tie the
    /// record to a feature. History: docs/decisions/adapter-core.md#suppression-restore-comparison</remarks>
    public SuppressionRecord? Suppression { get; set; }

    /// <summary>False when the kind had to be assumed rather than read from the document.</summary>
    public bool KindVerified { get; init; }
}

/// <summary>What a confirmed save answers: the file's size and hash re-read from disk, the context, the revision,
/// and the kind the FILE itself says it holds.</summary>
/// <remarks>INVARIANT: <paramref name="FileKind"/> comes from the written file's marker, never from the document
/// (MEASURED: an assembly saved to a <c>.m3d</c> target can land as a part). <c>Warnings</c> names a save
/// confirmed only on its repeat and a file kind that could not be read; <c>SavedSubassemblyFiles</c> names the
/// subassembly files this save wrote, because a parent save writes them (MEASURED).
/// History: docs/decisions/files.md#save-extension-kind, docs/decisions/files.md#save-file-write,
/// docs/decisions/assembly-ext.md#nested-implemented</remarks>
public sealed record SaveDocumentResult(
    string? Path,
    long ByteLength,
    string Sha256,
    DocumentContextDto Context,
    long Revision,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<string>? SavedSubassemblyFiles = null,
    string? FileKind = null,
    VerificationLevel ReachedLevel = VerificationLevel.FileCreated,
    IReadOnlyList<string>? UnverifiedAspects = null);

/// <summary>Struct-type selectors for <c>KompasObject.GetParamStruct(Int16)</c>, from
/// <c>StructType2DEnum</c> (<c>Interop.Kompas6Constants.dll</c>). The member names are the vendor's;
/// the values are read from the shipped assembly, not guessed — a wrong number returns a different
/// parameter block or nothing.</summary>
public static class KompasStructTypes
{
    /// <summary><c>StructType2DEnum.ko_DocumentParam</c> — the <c>ksDocumentParam</c> block that
    /// <c>ksDocument2D.ksCreateDocument</c> consumes: MEASURED 35.</summary>
    public const short DocumentParam = 35;

    /// <summary><c>StructType2DEnum.ko_PolylineParam</c> — the <c>ksPolylineParam</c> block that
    /// <c>ksDocument2D.ksPolylineByParam</c> consumes: MEASURED 76. The block is the ONLY documented
    /// way to ask for a CLOSED polyline — <c>ksdocument2d_kspolyline.html</c> has no closure parameter,
    /// while <c>kspolylineparam_closed.html</c> declares one.</summary>
    public const short PolylineParam = 76;

    /// <summary><c>StructType2DEnum.ko_MathPointParam</c> — one vertex of the <c>POINT_ARR</c> the
    /// polyline block carries: MEASURED 14.</summary>
    public const short MathPointParam = 14;

    /// <summary><c>StructType2DEnum.ko_NurbsPointParam</c> — one node of a NURBS curve
    /// (<c>ksdocument2d_ksnurbspoint.html</c>): MEASURED 18.</summary>
    public const short NurbsPointParam = 18;

    /// <summary><c>StructType2DEnum.ko_BezierPointParam</c> — one node of a Bezier curve
    /// (<c>ksdocument2d_ksbezierpoint.html</c>): MEASURED 17.</summary>
    public const short BezierPointParam = 17;

    /// <summary><c>StructType2DEnum.ko_RectParam</c> — the <c>ksRectParam</c> block of
    /// <c>ksDocument2D.ksGetObjGabaritRect</c>: DOC <c>structtype2denum.html</c> lists
    /// «ko_RectParam 15 ksRectParam».</summary>
    public const short RectParam = 15;
}

/// <summary>Dynamic-array selectors for <c>KompasObject.GetDynamicArray(Int32)</c>, from the help page
/// «Типы динамических массивов» (<c>ksdmtypes.html</c>) — the values are the vendor's, not inferred:
/// <c>POINT_ARR</c> = 2, «динамический массив указателей на интерфейсы ksMathPointParam».</summary>
public static class KompasDynamicArrayTypes
{
    public const int PointArr = 2;
}

/// <summary>Document type selectors for <c>ksDocumentParam.type</c>, from the <c>DocType</c> help
/// enumeration (<c>doctype.html</c>). They are NOT the same numbers as <c>DocumentTypeEnum</c>:
/// <c>lt_DocSheetStandart</c> = 1 where <c>DocumentTypeEnum.ksDocumentDrawing</c> is also 1, but the
/// neighbour values diverge (fragment is 3 here, 2 there), so the two must not be interchanged.</summary>
public static class KompasDocTypes
{
    /// <summary><c>DocType.lt_DocSheetStandart</c> — a drawing on a standard-format sheet.</summary>
    public const short DrawingSheetStandard = 1;
}

/// <summary>Entity type numbers, taken from the vendor enum instead of the reference scripts.</summary>
public static class KompasObjectTypes
{
    public const int PlaneXoy = 1;
    public const int PlaneXoz = 2;
    public const int PlaneYoz = 3;
    public const int Sketch = 5;
    public const int Edge = 7;
    public const int Face = 6;
    public const int PlaneOffset = 14;
    public const int BaseExtrusion = 24;
    public const int BossExtrusion = 25;
    public const int CutExtrusion = 26;

    /// <summary><c>o3d_baseRotated</c> — the factory number a rotation is CREATED under
    /// (<c>IModelContainer.Rotateds.Add</c>): MEASURED 27.</summary>
    /// <remarks>27/28/29 are FACTORY numbers, not the tree number: a finished rotation lies under
    /// <see cref="Rotated3D"/> = 29 — the same two-numbering trap as a hole.
    /// History: docs/decisions/adapter-core.md#rotated3d-numbering</remarks>
    public const int BaseRotated = 27;

    /// <summary><c>o3d_bossRotated</c> — boss by rotation, factory number (MEASURED R.24: 28).</summary>
    public const int BossRotated = 28;

    /// <summary><c>o3d_cutRotated</c> — cut by rotation, factory number (MEASURED R.24: 29).</summary>
    public const int CutRotated = 29;

    /// <summary>MEASURED 29 — the type a finished rotation feature is seen under in the API5 tree.</summary>
    /// <remarks>DOC: the documented table names the number 29 <c>o3d_cutRotated</c> and declares no
    /// separate rotation tree type, so the constant cites the name the table gives that number instead of
    /// a name the table does not have. MEASURED: for a rotation the FACTORY number and the tree number
    /// COINCIDE (29), unlike a hole — the value is measured, not derived.
    /// History: docs/decisions/adapter-core.md#rotated3d-numbering</remarks>
    public const int Rotated3D = 29;
    public const int BaseLoft = 30;
    public const int BossLoft = 31;
    public const int CutLoft = 32;
    public const int Fillet = 34;

    /// <summary><c>o3d_FullFillet</c> — the tree number of a finished full fillet created through
    /// <c>IModelContainer.FullFillets</c> (MEASURED 618, <c>ksObj3dTypeEnum.o3d_FullFillet</c>).</summary>
    public const int FullFillet = 618;

    /// <summary><c>o3d_PipeElement</c> — the tree number of a finished tube element (MEASURED 673).</summary>
    /// <remarks>MEASURED on v24 and v25 through the typed <c>PipeElements</c> twin; the finished feature
    /// appears in the operation collection under this number. History: docs/decisions/part-ops.md#pipe-element</remarks>
    public const int PipeElement = 673;

    /// <summary><c>o3d_BodySurfaceRemover</c> — the tree number of a finished body-removal operation
    /// (MEASURED 646 on v24 and v25).</summary>
    /// <remarks>MEASURED through the BodySurfaceRemovers twin: the operation appears in collection 110
    /// under 646. History: docs/decisions/part-ops.md#remove-body</remarks>
    public const int BodySurfaceRemover = 646;

    /// <summary><c>o3d_DraftFromEdges</c> — the type a finished draft-from-a-base-line feature is seen
    /// under in the API5 tree.</summary>
    /// <remarks>MEASURED: the tree shows 644 for a feature created through API7
    /// <c>IDraftsFromEdges.Add</c>, and the API5 tree element carries no definition — the family is
    /// recognised by this number alone.
    /// History: docs/decisions/adapter-features.md#draft-from-edges-read-and-edit</remarks>
    public const int DraftFromEdges = 644;

    /// <summary><c>o3d_thread</c> — условное изображение резьбы, as the vendor table numbers it (58).</summary>
    /// <remarks>DOC: <c>obj3dtype.html</c> names 58 <c>o3d_thread</c> with <c>ksThreadDefinition</c> in
    /// API5 and <c>IThread</c> in API7 — one number for both routes, unlike a hole.
    /// History: docs/decisions/adapter-features.md#thread-route</remarks>
    public const int Thread = 58;

    /// <summary><c>o3d_incline</c> — «Уклон» от основания as the API5 tree numbers it (42).</summary>
    /// <remarks>MEASURED: a feature created through API7 <c>IInclines.Add</c> appears in the tree under
    /// the same number, which is what the name match of the reference relies on.
    /// History: docs/decisions/adapter-features.md#draft-route-and-direction</remarks>
    public const int Incline = 42;
    public const int Chamfer = 33;
    public const int BaseEvolution = 45;

    /// <summary><c>o3d_bossEvolution</c> — the type a finished sweep is READ under in the API5 tree.</summary>
    /// <remarks>MEASURED: <c>NewEntity(o3d_baseEvolution=45)</c> is a different COM object and appears in
    /// the operation collection as 46. The reference must name the tree element, not the factory object.
    /// History: docs/decisions/adapter-features.md#sweep-route</remarks>
    public const int BossEvolution = 46;

    /// <summary><c>o3d_holeOperation</c> — the number a hole feature is CREATED under via
    /// <c>ksPart.NewEntity</c>. This is NOT the number under which it appears in the tree after
    /// creation.</summary>
    public const int HoleOperation = 52;

    /// <summary><c>o3d_Hole3D</c> — the number under which a finished hole feature lies in the API5 tree.</summary>
    /// <remarks>MEASURED, fixing a real defect: searching by <see cref="HoleOperation"/> = 52 never found the
    /// feature created by the API7 route, so no <c>feature_ref</c> was issued and editing was unreachable.
    /// Two numbering systems that must not be confused.
    /// History: docs/decisions/adapter-core.md#hole3d-numbering</remarks>
    public const int Hole3D = 583;

    /// <summary>The type a BOOLEAN OPERATION feature is seen under in the API5 tree
    /// (<c>o3d_aggregate</c>): MEASURED 69.</summary>
    /// <remarks>After <c>kompas_boolean</c> exactly one tree entry appears, <c>type=69</c>; the same number
    /// as <c>ksObj3dTypeEnum.o3d_aggregate</c>.
    /// History: docs/decisions/adapter-core.md#object-type-numbers</remarks>
    public const int BooleanOperation = 69;

    /// <summary>The split feature type in the API5 tree (<c>o3d_SplitSolid</c>): MEASURED 633.</summary>
    /// <remarks>After <c>kompas_split</c> exactly one new tree entry appears, <c>type=633</c>.
    /// History: docs/decisions/adapter-core.md#object-type-numbers</remarks>
    public const int SplitSolid = 633;

    /// <summary>The cut-by-plane feature type in the API5 tree (<c>o3d_cutByPlane</c>): MEASURED 50.</summary>
    /// <remarks>After <c>kompas_cut_by_plane</c> exactly one new tree entry appears, <c>type=50</c>.
    /// History: docs/decisions/adapter-core.md#object-type-numbers</remarks>
    public const int CutByPlane = 50;

    /// <summary>The reposition feature type in the API5 tree: MEASURED <b>79</b>.</summary>
    /// <remarks>After <c>kompas_reposition</c> exactly one new tree entry appears, <c>type=79</c>.
    /// <b>79 is NOT 569</b> (<c>o3d_BodyReposition</c> creates the object) — the same two-numbering trap
    /// as a hole. The same number 79 is also carried by the auxiliary "Body copy" feature
    /// (<c>keep_tools=true</c>); the collision is harmless only because the filter is applied WITHIN one
    /// operation. Do not rely on "79 means reposition" outside the operation's context.
    /// History: docs/decisions/adapter-core.md#body-reposition-numbering</remarks>
    public const int BodyRepositionFeature = 79;

    public const int Polyline3d = 53;
    public const int Part = 104;
    public const int Body = 115;
    public const int FaceCollection = 116;
    public const int FeatureCollection = 119;
    public const int EdgeCollection = 121;
    public const int OperationElement = 110;
    public const int CurveElement = 111;
    public const int ConstructionElement = 109;

    public static short Of(int value) => checked((short)value);
}
