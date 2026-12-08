namespace KompasMcp.Contracts;

/// <summary>Document kind as exposed by the contract (spec 2.3).</summary>
public enum DocumentKind
{
    Part,
    Assembly,
    Drawing,
    Fragment,

    /// <summary>A <c>.spw</c> — the specification document itself, not the rows of a model.</summary>
    /// <remarks>DOC: <c>documenttypeenum.html</c> — «ksDocumentSpecification»; <c>idocuments_open.html</c> is
    /// the open route that yields it. History: docs/decisions/bom.md#spec-read-spw</remarks>
    Specification,
}

/// <summary>Axis-aligned box in public units (mm).</summary>
public sealed record BoundingBoxDto(
    IReadOnlyList<double> MinMm,
    IReadOnlyList<double> MaxMm)
{
    public static BoundingBoxDto Empty { get; } = new(
        new double[] { double.NaN, double.NaN, double.NaN },
        new double[] { double.NaN, double.NaN, double.NaN });
}

/// <summary>One bounding box WITH the scope it covers named, in mm.</summary>
/// <remarks>INVARIANT: a box is never published without its scope. <c>ksPart.GetGabarit(full=true)</c> covers the
/// WHOLE part document — sketches and auxiliary geometry included — so the "gabarit" of a part is NOT the box of
/// its solid bodies: a sketch far from the material inflates it while no body changes. <c>full=false</c> is the
/// documented "тела" mode and gives the solid bodies only.
/// History: docs/decisions/adapter-core.md#gabarit-scope</remarks>
public sealed record GabaritBoxDto(
    /// <summary>What the box covers, in words; the caller must not have to guess.</summary>
    string Scope,
    IReadOnlyList<double>? MinMm,
    IReadOnlyList<double>? MaxMm,
    /// <summary>Extent along x/y/z in mm, or null when the box was not read.</summary>
    IReadOnlyList<double>? SizeMm);

/// <summary>One component the visibility settings keep OUT of the gabarit box.</summary>
/// <remarks>DOC: <c>kspart_hidden.html</c>, <c>kspart_excluded.html</c> — the flags;
/// <c>kspart_getgabarit.html</c> counts visibility settings into the box, so a body listed by
/// <c>kompas_list_components</c> may be absent from the box — the contradiction this row explains.
/// INVARIANT: <see cref="ComponentRef"/> is <c>null</c> when the component has no API7 view (an EXCLUDED
/// instance is absent from <c>IPart7.PartsEx</c>); the reason travels in <see cref="GabaritDto.Warnings"/>
/// and a neighbour's reference is never substituted.
/// History: docs/decisions/assembly.md#gabarit-visible-scope</remarks>
public sealed record GabaritExcludedComponentDto(
    /// <summary>Reference of the component, or <c>null</c> when the route cannot address it.</summary>
    string? ComponentRef,
    /// <summary>Component name as the tree shows it, or <c>null</c> when unread.</summary>
    string? Name,
    /// <summary>Which flag keeps the component out of the box: <c>hidden</c> or <c>excluded</c>.</summary>
    string Reason,
    /// <summary>Bodies of the component, or <c>null</c> when the collection did not answer.</summary>
    int? BodyCount);

/// <summary>Both boxes a part's extent is read from, each with its scope: the whole document-model and the solid
/// bodies alone. The two differ exactly when a sketch or auxiliary geometry lies outside the material.</summary>
/// <remarks>INVARIANT: <see cref="ExcludedComponents"/> names every component the box leaves out because of
/// its visibility, and <see cref="Warnings"/> says when that material lies OUTSIDE the published box — a
/// contradiction is explained in the answer, not left for the client to discover.
/// History: docs/decisions/assembly.md#gabarit-visible-scope</remarks>
public sealed record GabaritDto(
    /// <summary>Whole document-model: bodies + sketches + auxiliary geometry (<c>GetGabarit(full=true)</c>).</summary>
    GabaritBoxDto Full,
    /// <summary>Solid bodies only (<c>GetGabarit(full=false)</c>). Compare THIS with <c>list_bodies</c>.</summary>
    GabaritBoxDto Bodies,
    /// <summary>Components whose visibility keeps them out of the box; empty when there are none.</summary>
    IReadOnlyList<GabaritExcludedComponentDto> ExcludedComponents,
    /// <summary>What the excluded components mean for this box; empty when they change nothing.</summary>
    IReadOnlyList<string> Warnings);

/// <summary> Everything a caller needs to address a document safely (spec 2.3). Commands must carry <see cref="Id"/>
/// and, for mutations, <see cref="Revision"/> — never rely on the active tab. </summary>
public sealed record DocumentContextDto
{
    public required string Id { get; init; }

    public required string ApplicationId { get; init; }

    public required DocumentKind Kind { get; init; }

    /// <summary>Normalised absolute path, or null while the document has never been saved.</summary>
    public string? Path { get; init; }

    public required bool Dirty { get; init; }

    public required long Revision { get; init; }

    /// <summary>Operations of the model feature tree (o3d_operationElement), or null when the collection
    /// did not answer. INVARIANT: an unread count is null with a reason in <see cref="UnverifiedAspects"/>;
    /// it is never -1 and never 0, because 0 reads as a measured "no features".
    /// History: docs/decisions/adapter-core.md#unread-counters</summary>
    public required int? FeatureCount { get; init; }

    /// <summary>Solid bodies of the document, or null when the collection did not answer, or when the
    /// document has no 3D model at all (a drawing). A reason for the null travels in
    /// <see cref="UnverifiedAspects"/>. History: docs/decisions/adapter-core.md#unread-counters</summary>
    public required int? BodyCount { get; init; }

    /// <summary>Component instances for an assembly; 0 for a part, which genuinely has no components.
    /// Null when the assembly structure could not be read, with a reason in <see cref="UnverifiedAspects"/>.
    /// History: docs/decisions/adapter-core.md#unread-counters</summary>
    public required int? ComponentCount { get; init; }

    /// <summary>What this context could NOT read, each entry naming the field and the reason. Empty when
    /// every counter was measured. INVARIANT: a null counter above always has an entry here — silence
    /// would make "not read" indistinguishable from "forgotten to fill in".
    /// History: docs/decisions/adapter-core.md#unread-counters</summary>
    public IReadOnlyList<string> UnverifiedAspects { get; init; } = Array.Empty<string>();

    /// <summary>What the answer read: the named counters check, its level, and every counter that did not
    /// answer. Published by <c>kompas_get_context</c> only: a context embedded in another answer keeps its
    /// gaps in <see cref="UnverifiedAspects"/>, because that answer carries its own block.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }

    /// <summary>Unit system the server reports for this document, e.g. "mm".</summary>
    public required string UnitSystem { get; init; }

    /// <summary>Origin of the document model space in mm.</summary>
    public IReadOnlyList<double>? Origin { get; init; }

    /// <summary>Opaque fingerprint of geometry state, used when events are unavailable.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Gabarit of the document with its scope named: the WHOLE part document (sketches and auxiliary
    /// geometry included) and, separately, the solid bodies only. Populated for <c>detail=full</c>; null when the
    /// document has no 3D model space or the boxes could not be read.</summary>
    public GabaritDto? Gabarit { get; init; }

    /// <summary>Re-read state of the document itself: <c>!invisibleMode</c>; null means the document did not answer.
    /// INVARIANT: separate from application visibility — showing the application and showing the document are two
    /// facts. History: docs/decisions/contracts.md#document-visible</summary>
    public bool? DocumentVisible { get; init; }

    /// <summary>Mode in which the document was created or opened (inherited from the instance).</summary>
    public bool DocumentsVisibleMode { get; init; }

    /// <summary>What <c>ksDocument3D.SetActive()</c> returned when the document was presented.</summary>
    public bool? DocumentActiveReported { get; init; }

    /// <summary>The sheet of a DRAWING, read from the document; null for a part, an assembly and a
    /// specification, and for a drawing whose sheet did not answer (the reason then travels in
    /// <see cref="UnverifiedAspects"/>). History: docs/decisions/drawings.md#sheet-format</summary>
    public SheetDto? Sheet { get; init; }

    public required ExternalChangeDetection ExternalChangeDetection { get; init; }
}

/// <summary>Opaque handle to a topology element. It is scoped to a document revision: after a rebuild the server
/// rejects it instead of silently re-resolving (spec 1.7).</summary>
public sealed record ReferenceDto
{
    /// <summary>Opaque id, e.g. "face:6f2c…". Raw COM pointers never leave the Worker.</summary>
    public required string Id { get; init; }

    /// <summary>face | edge | body | vertex | feature | sketch | plane | component | view …</summary>
    public required string Kind { get; init; }

    public required string DocumentId { get; init; }

    /// <summary>Document revision the reference was minted against.</summary>
    public required long Revision { get; init; }

    /// <summary>Feature id if the API guarantees stability across rebuilds; null otherwise.</summary>
    public string? PersistentFeatureId { get; init; }

    public BoundingBoxDto? Bbox { get; init; }

    /// <summary>Human-readable hint ("planar face at +Z", "circular edge r=5"). Never used for matching.</summary>
    public string? SemanticHint { get; init; }
}

/// <summary>Rigid placement: origin plus orthonormal X and Y of a right-handed frame; Z = X × Y is computed by the
/// server (spec 1.10). Composition order is documented in Domain.TransformMath.</summary>
public sealed record TransformDto
{
    public required IReadOnlyList<double> OriginMm { get; init; }

    public required IReadOnlyList<double> XAxis { get; init; }

    public required IReadOnlyList<double> YAxis { get; init; }

    /// <summary>Identity placement at the origin.</summary>
    public static TransformDto Identity { get; } = new()
    {
        OriginMm = new double[] { 0, 0, 0 },
        XAxis = new double[] { 1, 0, 0 },
        YAxis = new double[] { 0, 1, 0 },
    };
}

/// <summary>Continuation-token list (spec 2.3). The token is bound to a revision.</summary>
public sealed record PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }

    public string? NextCursor { get; init; }

    /// <summary>Null when the total is not cheaply known — do not fabricate it.</summary>
    public int? TotalKnown { get; init; }
}

/// <summary>How a BOM line is sourced (spec 1.11). Classified by project metadata, not name prefix.</summary>
public enum ItemClassification
{
    Manufactured,
    Purchased,
    Reference,
    Unknown,
}

public sealed record BomRowDto
{
    /// <summary>Grouping key: normalised file + configuration/execution + marking.</summary>
    public required string PartKey { get; init; }

    public string? Marking { get; init; }

    public string? Name { get; init; }

    public string? SourcePath { get; init; }

    public string? Configuration { get; init; }

    public ItemClassification Classification { get; init; }

    /// <summary>Instance count, not distinct file count.</summary>
    public required int Quantity { get; init; }

    /// <summary>Never guessed from a file name (spec 2.3).</summary>
    public string? Material { get; init; }

    public string? Specification { get; init; }

    public required IReadOnlyList<string> SourceInstances { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>Which KOMPAS the server actually runs against: the name and version the application itself
/// reports, and where its interop assemblies were taken from.</summary>
/// <remarks>INVARIANT: the name and the version are READ from the application
/// (<c>ksGetSystemVersion</c>, <c>IApplication.ApplicationName</c>), never taken from a constant: one
/// build serves both v24 and v25, so a literal would name the wrong version. INVARIANT: an unread value
/// is null WITH <see cref="UnavailableReason"/>, never an empty string or a guess.
/// DOC: kompasobject_ksgetsystemversion.html, iapplication_applicationname.html - both pages are
/// identical in the installed v24 and v25 help. History: docs/decisions/kompas-v25.md#report-version</remarks>
public sealed record ApplicationBlockDto
{
    /// <summary><c>IApplication.ApplicationName(true)</c>: the full displayed application name.</summary>
    public string? ApplicationName { get; init; }

    /// <summary><c>ksGetSystemVersion</c> as <c>major.minor.build.revision</c>.</summary>
    public string? ApplicationVersion { get; init; }

    /// <summary>Directory the interop assemblies were resolved from (empty when none was found).</summary>
    public string? InteropDirectory { get; init; }

    /// <summary>KOMPAS installation the resolved interop belongs to; null when it does not follow the
    /// installed layout.</summary>
    public string? InstallRoot { get; init; }

    /// <summary>Why the name and the version are absent; null when both are present.</summary>
    public string? UnavailableReason { get; init; }

    /// <summary>Where the values came from and when they were read, so a cached value is not mistaken
    /// for a fresh observation.</summary>
    public string? Source { get; init; }
}

/// <summary>Session-level facts about one KOMPAS instance (spec 1.6).</summary>
public sealed record ApplicationInfoDto
{
    public required string ApplicationId { get; init; }

    /// <summary>The application behind this instance: name, version and the interop it loaded.</summary>
    public ApplicationBlockDto? Application { get; init; }

    public required int ProcessId { get; init; }

    public required string Version { get; init; }

    public required ApplicationOwnership Ownership { get; init; }

    /// <summary>attach or launch — how this session came to exist.</summary>
    public required string ConnectedAs { get; init; }

    /// <summary>Executable path as registered for this instance.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Actual window visibility of the application: true only when the COM <c>Visible</c> property AND Win32
    /// <c>IsWindowVisible</c> agree. An HWND or a resolvable PID is not visibility — a hidden KOMPAS window has
    /// both.</summary>
    public required bool Visible { get; init; }

    /// <summary><c>KompasObject.Visible</c>, re-read from the application.</summary>
    public bool? ApplicationVisibleByCom { get; init; }

    /// <summary><c>IsWindowVisible</c> on the application's main window — an independent observation.</summary>
    public bool? ApplicationWindowVisibleByWindows { get; init; }

    /// <summary>Main window of the application as returned by <c>ksGetHWindow</c> (0 — no window).</summary>
    public long WindowHandle { get; init; }

    /// <summary>Titles of visible child windows: document windows open for the user.</summary>
    public IReadOnlyList<string> DocumentVisibleTitles { get; init; } = Array.Empty<string>();

    /// <summary>How the observation ended when it did not complete. Absent when everything was observed.</summary>
    public string? VisibilityObservationError { get; init; }

    /// <summary>Mode in which the server creates and opens documents of this instance. Separate from application
    /// visibility: showing the window is not the same as showing the document.</summary>
    public bool DocumentsVisible { get; init; }

    public required int OpenDocumentCount { get; init; }
}

/// <summary>Intersection verdict categories (spec 1.10). Contact and overlap are different answers.</summary>
public enum IntersectionVerdict
{
    Clear,
    Contact,
    Overlap,
    Unknown,
}

/// <summary>Thread/geometry result of one discrete position probe (spec 2.7 A07).</summary>
public sealed record PositionProbeResultDto
{
    public required int Index { get; init; }
    public required TransformDto Transform { get; init; }
    public required IntersectionVerdict Verdict { get; init; }
    public required IReadOnlyList<string> CollidingInstances { get; init; }
}
