namespace KompasMcp.Contracts;

/// <summary>Read the BOM of an assembly — block <c>BOM_MINIMAL</c>, profile <c>bom-minimal-v1</c>,
/// mode <c>BOM-01</c>.</summary>
/// <remarks>INVARIANT: the walk is the documented <c>ksDocument3D.PartCollection(true)</c> over
/// <c>ksPart</c>, and the filters are the TOOL's work: an excluded or hidden instance stays in the
/// collection and in the instance count, so it is skipped here and counted in <c>skipped</c>.
/// History: docs/decisions/bom.md#bom-tool</remarks>
public sealed record GetBomCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Include hidden instances instead of skipping them.</summary>
    public bool IncludeHidden { get; init; }

    /// <summary>Include instances excluded from the calculation.</summary>
    public bool IncludeExcluded { get; init; }

    /// <summary>Include standard (library) components.</summary>
    public bool IncludeStandard { get; init; }

    /// <summary>Walk nested sub-assemblies by opening their files.</summary>
    public bool Recurse { get; init; }

    /// <summary><c>file</c> or <c>file+designation</c>.</summary>
    public string GroupBy { get; init; } = "file";
}

/// <summary>Write the same rows to a CSV or JSON file — mode <c>BOM-02</c>.</summary>
/// <remarks>INVARIANT: the file is written from the SAME rows as the <c>kompas_get_bom</c> answer: one
/// builder, so a divergence between the answer and the file cannot exist by construction.
/// History: docs/decisions/bom.md#bom-tool</remarks>
public sealed record ExportBomCommand
{
    public required string DocumentId { get; init; }

    public bool IncludeHidden { get; init; }

    public bool IncludeExcluded { get; init; }

    public bool IncludeStandard { get; init; }

    public bool Recurse { get; init; }

    public string GroupBy { get; init; } = "file";

    /// <summary>Absolute path of the output file; the extension selects the format.</summary>
    public required string OutputPath { get; init; }

    /// <summary>Overwrite an existing file. Default false: rewriting without an explicit flag is a silent
    /// data loss (spec 1.12, the same rule the other exports follow).</summary>
    public bool Overwrite { get; init; }
}

/// <summary>Read one component's properties — block <c>BOM_PROPERTIES</c>, mode <c>BOM-03</c>.</summary>
/// <remarks>INVARIANT: the reference is the one <c>kompas_list_components</c> issued and is resolved by
/// the SAME registry as <c>kompas_delete_component</c>; the address is the index in the flat
/// <c>ksDocument3D.PartCollection(true)</c>, found by matching the record with the instance.
/// History: docs/decisions/bom.md#component-properties</remarks>
public sealed record GetComponentPropertiesCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Component reference from <c>kompas_list_components</c>.</summary>
    public required string ComponentRef { get; init; }
}

/// <summary>Read the native specification objects of a model — block <c>BOM_SPEC_READ</c>, mode
/// <c>BOM-04</c>.</summary>
/// <remarks>INVARIANT: this is level (b) of the BOM — what the designer put into the specification. It
/// counts nothing and is never mixed with the component tree of <c>kompas_get_bom</c>.
/// History: docs/decisions/bom.md#spec-read</remarks>
public sealed record GetSpecificationCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>Read the rows of a <c>.spw</c> DOCUMENT: an already-open one, or a file opened by this call.</summary>
/// <remarks>INVARIANT: exactly one of the two fields names the source. Both or neither is refused before
/// COM — the server never picks a source for the caller. History: docs/decisions/bom.md#spec-read-spw</remarks>
public sealed record GetSpecificationDocumentCommand
{
    /// <summary>Absolute path of a <c>.spw</c>, already checked by the read path policy.</summary>
    public string? Path { get; init; }

    /// <summary>A specification document this session registered, from kompas_open_document.</summary>
    public string? DocumentId { get; init; }
}

/// <summary>One specification object as the document answers it. A null field means "not read", never
/// an empty string and never zero.</summary>
/// <remarks>INVARIANT: every field rests on its own documented read call; a field without one does not
/// enter the contract. <c>section_number</c> is the number the object sits in, <c>section</c> is the name
/// the document gives for it — both are read, neither is derived from the other.
/// INVARIANT: <c>unique_number</c> is the number the DOCUMENT assigned («присваивается при создании»), and
/// the address a write tool takes back: a row that was not created by this session is addressable only
/// because the row publishes it.
/// INVARIANT: <c>columns</c> and <c>column_types</c> are the values the DOCUMENT answered, keyed by column
/// TYPE and number — never by an ordinal, which depends on the style. A missing column is null, an empty
/// text is "" and an emptied number answers 0: three answers, three meanings.
/// INVARIANT: <c>column_editable</c> names what the EDIT tool is measured to write for that column's type —
/// it is the same list the refusal of an unmeasured type quotes, so a client never learns «writable» from a
/// contract it cannot exercise. A type outside the list has no fixture column and stays unmeasured.
/// DOC: <c>ksspecificationcolumntypeenum.html</c>, <c>ispecificationcolumns_column.html</c>,
/// <c>ispecificationcolumnitem_value.html</c>.
/// History: docs/decisions/bom.md#spec-edit-row, docs/decisions/bom.md#spec-spw-row-write,
/// docs/decisions/bom.md#spec-spw-columns</remarks>
public sealed record SpecificationLineDto(
    string? Section,
    int? SectionNumber,
    string? Position,
    string? Marking,
    string? Name,
    string? Quantity,
    double? UniqueNumber = null,
    IReadOnlyDictionary<string, object?>? Columns = null,
    IReadOnlyDictionary<string, string>? ColumnTypes = null,
    IReadOnlyDictionary<string, bool>? ColumnEditable = null);

/// <summary>The specification rows, their number, the route and the notes.</summary>
/// <remarks>INVARIANT: <c>count</c> is the number of rows in the answer, so a caller reads one number
/// instead of recounting. An empty specification is an empty list with a note, not a refusal.
/// History: docs/decisions/bom.md#spec-read</remarks>
public sealed record GetSpecificationResult(
    IReadOnlyList<SpecificationLineDto> Rows,
    int Count,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named rows check, its level, and every row the read could not
    /// publish. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }

    /// <summary>The model's connection to a <c>.spw</c> document, read next to the rows. <c>null</c> when
    /// the document has no specification description at all — an empty model is not a broken link.
    /// History: docs/decisions/bom.md#spec-link</summary>
    public SpecificationLinkDto? Link { get; init; }
}

/// <summary>The connection between a model (assembly or drawing) and a <c>.spw</c> document, as the
/// MODEL reads it back.</summary>
/// <remarks>DOC: <c>ispecificationdescription_specificationdocumentname.html</c> —
/// «полное имя файла документа спецификации подключенного к данному чертежу или сборке»;
/// <c>ispecificationtuning_linktype.html</c> — the three modes and what each transmits on save.
/// INVARIANT: an unread member is <c>null</c> with the reason in <see cref="Notes"/>, never <c>""</c>.
/// History: docs/decisions/bom.md#spec-link</remarks>
public sealed record SpecificationLinkDto(
    string? SpecificationDocumentName,
    string? LinkType,
    int? LinkTypeCode,
    IReadOnlyList<string> Notes);

/// <summary>Connect an assembly or a drawing to a <c>.spw</c> document
/// (<c>kompas_link_specification</c>).</summary>
/// <remarks>DOC: <c>ispecificationdescription_specificationdocumentname.html</c> (the full file name is
/// settable on a drawing or an assembly only) and <c>ispecificationtuning_linktype.html</c>; the change
/// takes effect after the description's <c>Update()</c>.
/// History: docs/decisions/bom.md#spec-link</remarks>
public sealed record LinkSpecificationCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Absolute path to the <c>.spw</c> file the model is connected to. The file must exist: a
    /// link to a missing file reads back as a name and transmits nothing.</summary>
    public required string SpecificationPath { get; init; }

    /// <summary>What the link transmits on save: <c>none</c> (connected, transmission off),
    /// <c>only_objects</c> (the default) or <c>with_position_calculate</c>.</summary>
    public string? LinkType { get; init; }
}

/// <summary>Answer of <c>kompas_link_specification</c>: the link READ BACK from the model.</summary>
/// <remarks>MEASURED: the kernel may normalize the mode — a request for <c>only_objects</c> read back as
/// <c>with_position_calculate</c> when the specification style recalculates positions (section 20 has
/// <c>PutPosition = TRUE</c>). The read mode is therefore published next to the requested one, and the
/// difference is named in <see cref="Notes"/> rather than hidden behind a refusal of a link that IS set.
/// MEASURED: a repeat that asks for the link the model already holds still made the kernel dirty and moved
/// the revision, so the repeat is answered WITHOUT a write; a write reports its own revision.
/// History: docs/decisions/bom.md#spec-link</remarks>
public sealed record LinkSpecificationResult(
    string DocumentId,
    string SpecificationDocumentNameReadBack,
    string LinkType,
    int LinkTypeCode,
    string LinkTypeRequested,
    bool Applied,
    string Route,
    bool DocumentChanged,
    long RevisionAfter,
    IReadOnlyList<string> Notes);

/// <summary>The document the rows came from, its server identifier and who opened it.</summary>
/// <param name="DocumentId">Identifier of the document the rows were read from: it addresses the same
/// document in <c>kompas_close_document</c> and every other call that takes a document, whether this call
/// opened the file or found it already open. MEASURED defect: the field was absent, so a client that opened
/// a <c>.spw</c> by <c>path</c> had to find the id by listing every document of the session.</param>
/// <param name="OpenedByTool">True only when THIS call opened the file; the closing then stays with the
/// client, exactly as for every other open. A document that was already open answers false.</param>
public sealed record SpecificationDocumentDto(
    string DocumentId,
    string? Path,
    DocumentKind Kind,
    bool OpenedByTool);

/// <summary>Rows of a <c>.spw</c>, the document they belong to, the routes walked and what stayed
/// unverified.</summary>
/// <remarks>INVARIANT: the second, independent road (API5) is read only while the document IS active; when
/// it is unavailable the answer NAMES that in <c>UnverifiedAspects</c> instead of implying one road was
/// two. History: docs/decisions/bom.md#spec-read-spw</remarks>
public sealed record GetSpecificationDocumentResult(
    SpecificationDocumentDto Document,
    IReadOnlyList<SpecificationLineDto> Rows,
    int Count,
    string Route,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> UnverifiedAspects)
{
    /// <summary>What the answer read: the named rows check, its level, and what the level does not
    /// cover. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>Create one row of a specification — block <c>SPEC-02.row.create</c> for a MODEL, block
/// <c>SPEC-05.spw.row.create</c> for a <c>.spw</c> DOCUMENT.</summary>
/// <remarks>ROUTE: a MODEL through API5 <c>ksSpcObjectCreate</c> → columns → <c>ksSpcObjectEnd</c>
/// (<c>ksspecification_ksspcobjectcreate.html</c>); a <c>.spw</c> through <c>BaseObjects.Add(section, 0)</c> and
/// <c>Update()</c> (<c>ispecificationbaseobjects_add.html</c>, <c>ispecificationobject_update.html</c>).
/// INVARIANT: a row the document did not answer back through BOTH roads is a refusal with a snapshot, never
/// a success. History: docs/decisions/bom.md#spec-add-row-saved-model, #spec-spw-row-write</remarks>
public sealed record AddSpecificationRowCommand
{
    /// <summary>A part, an assembly or a <c>.spw</c> document: each has its own specification rows.</summary>
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>The number a section carries in the specification STYLE, not its ordinal.</summary>
    public required int SectionNumber { get; init; }

    public required string Marking { get; init; }

    public required string Name { get; init; }

    public required string Quantity { get; init; }

    /// <summary>Row position; null leaves the numbering to the document.</summary>
    public int? Position { get; init; }

    /// <summary>Columns beyond the four fields, written at creation.</summary>
    /// <remarks>LIMIT: an existing row's extra columns are not edited by this call — a column written after
    /// <c>Update()</c> does not reach the file for the main columns (measured), so the write is create-only.
    /// DOC: <c>ksspecificationcolumntypeenum.html</c> names the types, <c>ispecificationcolumns_column.html</c>
    /// the [type, number, block] address.
    /// History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    public IReadOnlyList<SpecificationExtraColumnDto>? ExtraColumns { get; init; }
}

/// <summary>One column beyond the four fields: its documented TYPE, its number and the value as text.</summary>
/// <param name="Type">Stable latin key of a <c>ksSpecificationColumnTypeEnum</c> value: format, zone, note,
/// mass, material, user, code, factory, document_number, document_name, document_code, code_okp.</param>
/// <param name="Number">«номер колонки данного типа, начиная с 1»; null means the first one.</param>
/// <param name="Block">«номер блока исполнений, начиная с 0»; null means the main block.</param>
/// <remarks>INVARIANT: the four row fields address their columns themselves, so their keys are refused here
/// instead of being written twice. History: docs/decisions/bom.md#spec-spw-row-write</remarks>
public sealed record SpecificationExtraColumnDto(string Type, int? Number, int? Block, string Value);

/// <summary>The row that was created, named the way the rest of the contract names a row.</summary>
/// <param name="UniqueNumber">Read from the object itself and confirmed by <c>ksGetSpcObjectNumber</c>;
/// it is what a later edit/delete addresses.</param>
public sealed record SpecificationRowRefDto(string DocumentId, double UniqueNumber, string? Marking);

/// <summary>The created row, read back through both roads, plus what stayed unverified.</summary>
/// <remarks>INVARIANT: <c>Row</c> is the row the DOCUMENT answered after the creation call, not a retelling of
/// the request; a field the document did not give stays null. The verification level names only what the
/// checks confirmed, and the aspects list what they do not cover (the file itself is not written here).
/// History: docs/decisions/bom.md#spec-add-row-saved-model</remarks>
public sealed record AddSpecificationRowResult(
    SpecificationRowRefDto RowRef,
    SpecificationLineDto Row,
    string Route,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> UnverifiedAspects);

/// <summary>Edit one row of a specification: a MODEL or a <c>.spw</c> DOCUMENT.</summary>
/// <remarks>ROUTE: API5 only — the documented road whose write SURVIVES the file: <c>ksSpcObjectEdit</c> →
/// <c>ksSetSpcObjectColumnText</c>/<c>ksSpcCount</c>/<c>ksSpcPosition</c> → <c>ksSpcObjectEnd</c>
/// (<c>ksspecification_ksspcobjectedit.html</c>). The API7 column write answers <c>Update() = false</c> on an
/// existing row (measured), so it is not a write road here.
/// INVARIANT: the row is addressed by the reference the creation and the read publish; a row that is gone,
/// or whose marking no longer matches it, is <c>STALE_REFERENCE</c> with the document untouched.
/// History: docs/decisions/bom.md#spec-edit-row, docs/decisions/bom.md#spec-spw-row-write</remarks>
public sealed record EditSpecificationRowCommand
{
    /// <summary>A part, an assembly or a <c>.spw</c> document.</summary>
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Row reference issued by <c>kompas_specification_add_row</c> or the read, of THIS document.</summary>
    public required SpecificationRowRefDto RowRef { get; init; }

    public string? Marking { get; init; }

    public string? Name { get; init; }

    public string? Quantity { get; init; }

    /// <summary>Row position; null leaves the position as it is.</summary>
    /// <remarks>LIMIT: a <c>.spw</c> row's position is the DOCUMENT's own number (its order in the section
    /// from <c>InitialPosition</c>): the written value reads back in the session, and the file keeps the
    /// document's number — the answer carries that as a warning.
    /// DOC: <c>ispecificationtuning_initialposition.html</c>, <c>ispecificationtuningsection_putposition.html</c>.
    /// History: docs/decisions/bom.md#spec-spw-columns</remarks>
    public int? Position { get; init; }

    /// <summary>Columns beyond the four fields, written through the same API5 edit route.</summary>
    /// <remarks>INVARIANT: a column type the route was not measured to write is refused BEFORE the mutation,
    /// with the list of the measured ones — never written and reported as success.
    /// DOC: <c>ksspecification_kssetspcobjectcolumntext.html</c>, <c>ksspecification_ksspcmassa.html</c>,
    /// <c>ksspecificationcolumntypeenum.html</c>.
    /// History: docs/decisions/bom.md#spec-spw-columns</remarks>
    public IReadOnlyList<SpecificationExtraColumnDto>? ExtraColumns { get; init; }
}

/// <summary>The row after the edit, the row as it was before it, and what stays unverified.</summary>
/// <remarks>INVARIANT: <c>Row</c> is what the DOCUMENT answered through both roads after
/// <c>ksSpcObjectEnd</c>, and <c>Previous</c> is what it answered before the first setter; a field the
/// document did not give stays null in both. The reference is reissued because the marking may have changed.
/// INVARIANT: <c>Warnings</c> names a non-fatal fact the call cannot change — a <c>.spw</c> row's position is
/// the document's number, so a written position is reported, never presented as persisted.
/// History: docs/decisions/bom.md#spec-edit-row, docs/decisions/bom.md#spec-spw-columns</remarks>
public sealed record EditSpecificationRowResult(
    SpecificationRowRefDto RowRef,
    SpecificationLineDto Previous,
    SpecificationLineDto Row,
    string Route,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> UnverifiedAspects,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Delete one row of a specification — block <c>SPEC-04.row.delete</c> for a MODEL, block
/// <c>SPEC-07.spw.row.delete</c> for a <c>.spw</c> DOCUMENT.</summary>
/// <remarks>ROUTE: API7 <c>ISpecificationObject.Delete()</c> — «удалить базовый или вспомогательный объект
/// спецификации из документа и из коллекции» (<c>ispecificationobject_delete.html</c>). The row is found by
/// the SAME shared lookup the edit uses, and its marking is checked against the reference before the call.
/// INVARIANT: a row that is gone, or whose marking no longer matches, is <c>STALE_REFERENCE</c> with the
/// document untouched; success is the absence the document answers through BOTH roads after the call, never
/// the answer of <c>Delete()</c> itself.
/// History: docs/decisions/bom.md#spec-delete-row, docs/decisions/bom.md#spec-spw-row-write</remarks>
public sealed record DeleteSpecificationRowCommand
{
    /// <summary>A part, an assembly or a <c>.spw</c> document.</summary>
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Row reference issued by <c>kompas_specification_add_row</c> or the read, of THIS document.</summary>
    public required SpecificationRowRefDto RowRef { get; init; }
}

/// <summary>The deleted row as it was, the row counts on both sides, and what stays unverified.</summary>
/// <remarks>INVARIANT: <c>Row</c> is what the document answered BEFORE the deletion — the row is gone
/// afterwards, so its values cannot be read later — and <c>RowsAfter</c> is counted from the document, not
/// derived from <c>RowsBefore</c>. The reference is not reissued: it addresses a row that no longer exists.
/// History: docs/decisions/bom.md#spec-delete-row</remarks>
public sealed record DeleteSpecificationRowResult(
    SpecificationLineDto Row,
    int RowsBefore,
    int RowsAfter,
    string Route,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> UnverifiedAspects);

/// <summary>The properties as <c>ksPart</c> answers them. A null value means "not read", never empty,
/// zero or false.</summary>
/// <remarks>INVARIANT: every field here rests on its own help page of <c>IPart</c>; a field with no page
/// does not enter the contract, and the unit test holds this list to the page table.
/// History: docs/decisions/bom.md#component-properties</remarks>
public sealed record ComponentPropertiesDto(
    string? File,
    string? Name,
    string? Marking,
    string? Material,
    bool? Hidden,
    bool? Excluded,
    bool? Standard,
    bool? MultiBody);

/// <summary>One component's documented properties, the route they were read by, and the notes.</summary>
public sealed record GetComponentPropertiesResult(
    ComponentPropertiesDto Properties,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named properties check, its level, and every property that
    /// stayed unread (a null in <see cref="Properties"/> is "not read", never an empty value).
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>One BOM row. A null field means "not read", not an empty value.</summary>
public sealed record BomLineDto(string? File, string? Name, string? Marking, string? Material, int Instances);

/// <summary>Instances left out by the filters, by reason.</summary>
public sealed record BomSkippedDto(int Hidden, int Excluded, int Standard);

/// <summary>The BOM answer and its totals.</summary>
/// <remarks>INVARIANT: <c>instances + skipped</c> equals the number of instances the walk enumerated —
/// stated as a field so the caller can check the sum instead of trusting it.
/// History: docs/decisions/bom.md#bom-tool</remarks>
public sealed record GetBomResult(
    IReadOnlyList<BomLineDto> Rows,
    int Instances,
    int UniqueFiles,
    BomSkippedDto Skipped,
    int InstancesWalked,
    string GroupBy,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named walk check, its level, and every level the walk did not
    /// open. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>The written file as it is on disk: size and hash of the bytes, not a retelling of the request.</summary>
public sealed record ExportBomResult(
    string OutputPath,
    string Format,
    long ByteLength,
    string Sha256,
    int Rows,
    int Instances,
    IReadOnlyList<string> Notes);
