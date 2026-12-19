using System.Globalization;
using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Contracts;
using KompasMcp.Domain.Bom;
using KompasMcp.Domain.Com;

namespace KompasMcp.Api5Adapter;

/// <summary>Creation of one row of a specification — a MODEL document or a <c>.spw</c> DOCUMENT.</summary>
/// <remarks>ROUTE: a MODEL through API5 <c>ksSpcObjectCreate … ksSpcObjectEnd</c>; a <c>.spw</c> through API7
/// <c>BaseObjects.Add(section, 0) → Update()</c>.
/// MEASURED: API5 creates the row of a document opened into a hidden session, where API7 answers false; a PART
/// takes one row per description on both roads; <c>ksSpcCount(1, "1")</c> answers 0 with the value in place.
/// INVARIANT: a row the document did not answer back through BOTH roads is a refusal with a snapshot, not a
/// success. History: docs/decisions/bom.md#spec-add-row-saved-model, #spec-spw-row-write</remarks>
public partial class Api5Session
{
    private const string SpecificationRowRoute =
        "модель: api5:ksDocument3D.GetSpecification() → ksSpcObjectCreate(\"\", 0, раздел, 0, 0, 0) → "
        + "ksSetSpcObjectColumnText(тип, 1, 0) / ksSpcCount(1) / ksSpcPosition → ksSpcObjectEnd; "
        + ".spw: api7:SpecificationDescriptions.Active → BaseObjects.Add(section, 0) → Columns / "
        + "AdditionalColumns → ColumnItems.Value по типу колонки → Update(); перечитывание в обоих случаях - "
        + "api7:Objects → UniqueNumber → Columns → ColumnItems и api5:ksGetSpcObject → ksGetSpcObjectNumber "
        + "+ ksGetSpcObjectColumnText";

    /// <summary>Create the row and answer what the document holds afterwards.</summary>
    public AddSpecificationRowResult AddSpecificationRow(AddSpecificationRowCommand command)
    {
        // The same pure rule the Host applies, repeated where COM is about to be asked.
        if (SpecificationRowInput.Validate(
                command.SectionNumber, command.Marking, command.Name, command.Quantity, command.Position)
            is { } refused)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                refused.Message,
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = refused.Field });
        }

        var extra = SpecificationExtraColumns.Parse(command.ExtraColumns, out var extraRefused) ?? [];
        if (extraRefused is not null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                extraRefused.Message,
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["field"] = extraRefused.Field });
        }

        var document = RequireRowWriteDocument(command.DocumentId, "создаёт");
        var notes = new List<string>();
        var checks = new List<NamedCheck>();

        // The API5 road is resolved BEFORE anything enters the collection: for a .spw it exists only while the
        // document is active, and a write that cannot be read back through it would have to be reported as an
        // unverified effect. History: docs/decisions/bom.md#spec-spw-row-write
        var specification = SpecificationForRowWrite(document, notes);
        var descriptionCreated = false;
        var description = SpecificationDescriptionForWrite(document, notes, out descriptionCreated);

        // An unknown section is refused by the STYLE's own list, before anything enters the collection.
        var sections = SpecificationSectionNames(description, notes);
        if (sections.Count > 0 && !sections.ContainsKey(command.SectionNumber))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Раздела {command.SectionNumber} нет в стиле спецификации документа "
                + $"«{command.DocumentId}». Доступные разделы: {DescribeSections(sections)}. Строку можно "
                + "добавить только в существующий раздел (ispecificationbaseobjects_add.html).",
                RetryPolicy.Never,
                partialEffects: descriptionCreated,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["section_number"] = command.SectionNumber,
                    ["available_sections"] = DescribeSections(sections),
                    ["description_created"] = descriptionCreated,
                    ["failure_snapshot"] = new Dictionary<string, object?>
                    {
                        ["requested_section"] = command.SectionNumber,
                        ["available_sections"] = sections.OrderBy(pair => pair.Key)
                            .Select(pair => new { number = pair.Key, name = pair.Value }).ToArray(),
                    },
                });
        }

        // The numbers the document already had: the row this call creates is the one that appears
        // afterwards. MEASURED: the number the created object reports is NOT the number the document gives
        // the row, so the handle cannot be trusted as the row's identity; the difference of the two lists
        // can. History: docs/decisions/bom.md#spec-add-row
        var numbersBefore = SpecificationObjects(description, new List<string>())
            .Select(item => Double(() => item.UniqueNumber))
            .Where(number => number is not null)
            .Select(number => number!.Value)
            .ToHashSet();

        // A MODEL row is created through API5 — the road that also reaches a document opened into a hidden
        // session — and a .spw row through the API7 road the acceptance holds. One road per document kind, so
        // neither answer is a fallback from the other.
        // History: docs/decisions/bom.md#spec-add-row-saved-model
        return document.Kind is DocumentKind.Specification
            ? AddRowThroughApi7(document, command, specification, description, sections, numbersBefore, extra,
                descriptionCreated, notes, checks)
            : AddRowThroughApi5(document, command, specification, numbersBefore, extra, descriptionCreated,
                notes, checks);
    }

    /// <summary>Create a <c>.spw</c> row through the API7 collection and <c>Update()</c>.</summary>
    /// <remarks>DOC: <c>ispecificationbaseobjects_add.html</c> — the object enters the COLLECTION only, and
    /// <c>ispecificationobject_update.html</c> — <c>Update()</c> creates it in the document.
    /// The road is unchanged by the model migration: a <c>.spw</c> carries its own description, the acceptance
    /// SPEC-05 proves this write, and switching it was neither measured nor needed by the debt.
    /// History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    private AddSpecificationRowResult AddRowThroughApi7(
        DocumentEntry document, AddSpecificationRowCommand command, ksSpecification specification,
        ISpecificationDescription description, Dictionary<int, string> sections, HashSet<double> numbersBefore,
        IReadOnlyList<SpecificationExtraColumn> extra, bool descriptionCreated, List<string> notes,
        List<NamedCheck> checks)
    {
        var baseObjects = BaseObjectsOf(description, document, command, descriptionCreated);
        var created = AddBaseObject(baseObjects, document, command, descriptionCreated, sections);
        var fields = RowFields(command);
        WriteRowFields(created, fields, document, command, descriptionCreated);
        WriteExtraColumns(created, extra, document, command, descriptionCreated);

        var updated = UpdateRow(created, document, command, descriptionCreated);

        // The document changed: the revision moves before anything is read back, so a read-back failure
        // still reports the revision the client has to continue from.
        BumpRevision(document, "specification.add_row");

        var handleUnique = ReadCreatedRow(created, document, command, updated);
        var (row, documentUnique) = VerifyRowBack(
            document, specification, handleUnique, numbersBefore, fields, extra, command, checks, notes,
            descriptionCreated);

        return RowResult(document, command, row, documentUnique, checks, notes);
    }

    /// <summary>Create a MODEL row through <c>ksSpcObjectCreate … ksSpcObjectEnd</c>.</summary>
    /// <remarks>DOC: <c>ksspecification_ksspcobjectcreate.html</c> — «Объект спецификации - составной объект.
    /// Его создание завершается функцией ksSpcObjectEnd»; <c>ksspecification_ksspcobjectend.html</c> — «Если
    /// объект новый, он подключается к соответствующему описанию спецификации текущего документа»;
    /// <c>ksspecification_kssetspcobjectcolumntext.html</c>, <c>ksspecification_ksspccount.html</c>,
    /// <c>ksspecification_ksspcposition.html</c>, <c>ksspecification_ksspcmassa.html</c>.
    /// MEASURED: this road creates the row of a document opened into a HIDDEN session, where API7 answers
    /// <c>Update() = false</c>; a PART still takes one row per description and is refused BEFORE the call.
    /// INVARIANT: nothing is read after a refused creation — that read fails <c>RPC_E_SERVERFAULT</c> in the same
    /// session (measured) — so the refusal carries what was attempted, not a re-read description.
    /// History: docs/decisions/bom.md#spec-add-row-saved-model</remarks>
    private AddSpecificationRowResult AddRowThroughApi5(
        DocumentEntry document, AddSpecificationRowCommand command, ksSpecification specification,
        HashSet<double> numbersBefore, IReadOnlyList<SpecificationExtraColumn> extra, bool descriptionCreated,
        List<string> notes, List<NamedCheck> checks)
    {
        var snapshot = new Dictionary<string, object?>
        {
            ["document_id"] = document.Id,
            ["document_kind"] = document.Kind.ToString(),
            ["section_number"] = command.SectionNumber,
            ["marking"] = command.Marking,
            ["name"] = command.Name,
            ["quantity"] = command.Quantity,
            ["position"] = command.Position,
            ["existing_rows"] = numbersBefore.Count,
            ["description_created"] = descriptionCreated,
        };

        // The limit is named BEFORE creation: a refused call costs the client the answer AND the reading of the
        // row the document already holds. History: docs/decisions/bom.md#spec-add-row-saved-model
        if (SpecificationRowLimit.Refuse(document.Kind is DocumentKind.Part, numbersBefore.Count) is { } limited)
        {
            snapshot["create_attempted"] = false;
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                limited,
                RetryPolicy.Never,
                partialEffects: descriptionCreated,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["section_number"] = command.SectionNumber,
                    ["description_created"] = descriptionCreated,
                    ["failure_snapshot"] = snapshot,
                });
        }

        var fields = RowFields(command);

        // DOC: «1 - в случае удачного завершения, 0 - в случае неудачи». The section number is the documented
        // input, so no other value is substituted and no retry is made.
        var created = Int(() => specification.ksSpcObjectCreate(
            string.Empty, 0, command.SectionNumber, 0, 0, 0));
        if (created != 1)
        {
            snapshot["ksSpcObjectCreate"] = created is null ? "не прочитан" : created;
            snapshot["create_attempted"] = true;
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"ksSpecification.ksSpcObjectCreate(\"\", 0, {command.SectionNumber}, 0, 0, 0) вернул "
                + (created is null
                    ? "непрочитанный результат"
                    : created.Value.ToString(CultureInfo.InvariantCulture))
                + ": объект спецификации не создан, и этот вызов документ не изменил"
                + (descriptionCreated ? " (описание спецификации по умолчанию уже создано)." : "."),
                RetryPolicy.Never,
                partialEffects: descriptionCreated,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["section_number"] = command.SectionNumber,
                    ["description_created"] = descriptionCreated,
                    ["failure_snapshot"] = snapshot,
                });
        }

        // Every setter answers 1 on success (its own page says so), but the answer is NOT a verdict on the
        // write: MEASURED, ksSpcCount(1, "1") answers 0 on a new row whose quantity already is 1, and the value
        // is there. A non-1 answer is recorded, the row is closed, and the read-back decides.
        var applied = new List<string>();
        var notConfirmed = new List<string>();
        string? failedField = null;
        string? failedReason = null;
        foreach (var (field, text, type) in fields)
        {
            if (failedField is not null)
            {
                break;
            }

            var answer = field switch
            {
                "quantity" => Int(() => specification.ksSpcCount(SpecificationColumnNumbers.FirstOfType, text)),
                "position" => Int(() => specification.ksSpcPosition(command.Position ?? 0)),
                _ => Int(() => specification.ksSetSpcObjectColumnText(
                    (int)type, SpecificationColumnNumbers.FirstOfType, SpecificationColumnNumbers.MainBlock,
                    text)),
            };
            if (answer is null)
            {
                failedField = field;
                failedReason = "вызов прервался, результат не прочитан";
                break;
            }

            if (answer != 1)
            {
                notConfirmed.Add($"{field}={answer}");
            }

            applied.Add(field);
        }

        // A mass goes through its own documented setter, every other extra column through the column text by
        // type, number and block. DOC: ksspecification_ksspcmassa.html,
        // ksspecification_kssetspcobjectcolumntext.html. History: docs/decisions/bom.md#spec-spw-columns
        foreach (var column in extra)
        {
            if (failedField is not null)
            {
                break;
            }

            var key = SpecificationColumnKeys.KeyOf(column.Type, column.Number);
            if (SpecificationColumnKeys.NarrowTextRefusalMessage(key, column.Type, column.Value) is { } overCell)
            {
                failedField = key;
                failedReason = overCell;
                break;
            }

            var answer = column.Type == (int)ksSpecificationColumnTypeEnum.ksSColumnMass
                ? Int(() => specification.ksSpcMassa(column.Value))
                : Int(() => specification.ksSetSpcObjectColumnText(
                    column.Type, column.Number, column.Block, column.Value));
            if (answer is null)
            {
                failedField = key;
                failedReason = "вызов прервался, результат не прочитан";
                break;
            }

            if (answer != 1)
            {
                notConfirmed.Add($"{key}={answer}");
            }

            applied.Add(key);
        }

        // The closing call answers the POINTER of the object, not 1 on success: it is read as an address and the
        // row is confirmed by the document afterwards, never by this return.
        var ended = Int(() => specification.ksSpcObjectEnd());

        // The document changed: the revision moves before anything is read back, so a refusal still names the
        // revision the client has to continue from.
        BumpRevision(document, "specification.add_row");

        snapshot["applied_by_setters"] = applied.ToArray();
        snapshot["setters_answered_not_one"] = notConfirmed.ToArray();
        snapshot["failed_field"] = failedField;
        snapshot["failed_reason"] = failedReason;
        snapshot["ksSpcObjectEnd"] = ended is null
            ? "указатель не прочитан"
            : "вернул указатель " + ended.Value.ToString(CultureInfo.InvariantCulture);
        if (failedField is not null || ended is null or <= 0)
        {
            snapshot["create_attempted"] = true;
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                (failedField is null
                    ? "ksSpecification.ksSpcObjectEnd() не дал указатель на объект спецификации: строка в "
                      + "документ не подключена"
                    : $"Создание строки прервалось на поле {failedField} ({failedReason}); ksSpcObjectEnd "
                      + (ended is null or <= 0 ? "указателя не дал" : "вызван"))
                + ". Сеттеры вызваны для полей: "
                + (applied.Count == 0 ? "ни одного" : string.Join(", ", applied))
                + (notConfirmed.Count > 0 ? "; ответили не 1: " + string.Join(", ", notConfirmed) : "")
                + ". Описание спецификации после отказа НЕ перечитывается: на этом маршруте такое чтение "
                + "падает (RPC_E_SERVERFAULT, измерено). Отказ с частичными эффектами: документ мог остаться "
                + "изменённым — принимайте его по контексту и чтению спецификации, а не по этому ответу.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["section_number"] = command.SectionNumber,
                    ["failed_field"] = failedField,
                    ["failure_snapshot"] = snapshot,
                });
        }

        var unique = Double(() => specification.ksGetSpcObjectNumber(ended.Value));
        if (unique is null)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                "Строка создана (ksSpcObjectEnd вернул указатель "
                + ended.Value.ToString(CultureInfo.InvariantCulture) + "), но её уникальный номер не прочитан: "
                + "строку нельзя ни назвать, ни найти обратным чтением.",
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["section_number"] = command.SectionNumber,
                    ["failure_snapshot"] = snapshot,
                });
        }

        var (row, documentUnique) = VerifyRowBack(
            document, specification, unique.Value, numbersBefore, fields, extra, command, checks, notes,
            descriptionCreated);

        if (notConfirmed.Count > 0)
        {
            notes.Add("specification_setter_answer_not_one — сеттеры ответили не 1: "
                + string.Join(", ", notConfirmed) + "; это не отказ записи (измерено: ksSpcCount(1, \"1\") "
                + "отвечает 0, когда количество новой строки уже 1), и значения подтверждены перечитыванием");
        }

        return RowResult(document, command, row, documentUnique, checks, notes);
    }

    /// <summary>The answer a successful creation builds, whichever road created the row.</summary>
    private static AddSpecificationRowResult RowResult(
        DocumentEntry document, AddSpecificationRowCommand command, SpecificationLineDto row,
        double documentUnique, List<NamedCheck> checks, List<string> notes)
    {
        notes.Insert(0, $"specification_row_created — строка создана и прочитана обратно: "
            + $"unique_number={Fmt(documentUnique)}, раздел {command.SectionNumber}, документ "
            + DocumentKindName(document.Kind));

        // LIMIT: the tool works in memory; the file is written by kompas_save_document, so survival of the
        // row across a save and a reopen is the acceptance's business, not this call's.
        var unverified = new List<string>
        {
            "row_not_written_to_file — строка живёт в документе до kompas_save_document; переживание "
            + "сохранения и переоткрытия проверяет приёмка (SPEC-02.save_reopen для модели, "
            + "SPEC-05.save_reopen для .spw), а не этот вызов",
        };

        return new AddSpecificationRowResult(
            new SpecificationRowRefDto(document.Id, documentUnique, row.Marking),
            row,
            SpecificationRowRoute,
            new VerificationDto(
                checks.All(check => check.Passed) ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            notes.Distinct(StringComparer.Ordinal).ToList(),
            unverified);
    }

    /// <summary>The document a row write may address: a model or a <c>.spw</c> specification document.</summary>
    /// <param name="operation">The verb of the call («создаёт», «правит») — the refusal has to name what was
    /// refused, and two tools writing rows must not answer with one another's sentence.</param>
    /// <remarks>DOC: <c>ikompasdocument_specificationdescriptions.html</c> — the description collection belongs
    /// to the BASE document, so a specification document carries its own rows.
    /// LIMIT: a drawing is refused too — its specification description is a different level and is not in this
    /// contract. The refusal is <c>WRONG_DOCUMENT_KIND</c>: the same code the read tool answers, so two calls
    /// on one wrong document do not speak two vocabularies.
    /// History: docs/decisions/bom.md#spec-add-row, docs/decisions/bom.md#spec-spw-row-write</remarks>
    private DocumentEntry RequireRowWriteDocument(string documentId, string operation)
    {
        var document = RequireDocument(documentId);
        if (document.Kind is DocumentKind.Assembly or DocumentKind.Part or DocumentKind.Specification)
        {
            return document;
        }

        throw new KompasContractException(
            ErrorCodes.WrongDocumentKind,
            $"Документ «{documentId}» имеет тип {document.Kind}: строку спецификации {operation} модель "
            + "(сборка или деталь) либо документ-спецификация .spw. У чертежа своя спецификация, и её строки "
            + "в этот контракт не входят.",
            RetryPolicy.Never,
            details: new Dictionary<string, object?>
            {
                ["kind"] = document.Kind.ToString(),
                ["supported_kinds"] = new[] { "assembly", "part", "specification" },
            });
    }

    /// <summary>The API5 specification a row write goes through — one road for a model and for a <c>.spw</c>.</summary>
    /// <remarks>DOC: <c>ksdocument3d_getspecification.html</c> (the model's own specification);
    /// <c>kompasobject_spcactivedocument.html</c> — «Если документ спецификации не активен, функция
    /// возвращает NULL»; <c>ksspcdocument_getspecification.html</c>.
    /// INVARIANT: v24 documents no call that ACTIVATES a document, so a <c>.spw</c> that is not active is a
    /// refusal BEFORE any mutation, with the remedy named — never a write whose second road is missing.
    /// History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    private ksSpecification SpecificationForRowWrite(DocumentEntry document, List<string> notes)
    {
        if (document.Kind is DocumentKind.Assembly or DocumentKind.Part)
        {
            return Specification5(document);
        }

        if (document.Access == DocumentAccess.ReadOnly)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Документ-спецификация «{document.Id}» открыт только для чтения (access=read_only): строку "
                + "писать некуда, документ не тронут. Откройте файл через kompas_open_document с "
                + "access=edit — этот доступ делает документ активным, и запись пойдёт документированным "
                + "маршрутом.",
                RetryPolicy.Never);
        }

        var specification = ActiveDocumentSpecification5(document, out var reason);
        if (specification is not null)
        {
            notes.Add("specification_row_write_by_active_document — запись строк .spw идёт маршрутом "
                + "документа-спецификации: SpcActiveDocument().GetSpecification()");
            return specification;
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"Документ-спецификация «{document.Id}» не активен, а API5-дорога адресует только активный "
            + "документ (" + reason + "): писать строку без неё нельзя — успех подтверждается перечитыванием "
            + "ОБЕИМИ дорогами. Документ не тронут. Выход: закройте его (kompas_close_document) и откройте "
            + "снова kompas_open_document — открытый этим вызовом документ становится активным.",
            RetryPolicy.ReacquireContext,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["reason"] = reason,
                ["remedy"] = "kompas_close_document, затем kompas_open_document с access=edit",
            });
    }

    /// <summary>The document's kind in the words the answer uses.</summary>
    private static string DocumentKindName(DocumentKind kind) => kind switch
    {
        DocumentKind.Assembly => "сборка",
        DocumentKind.Part => "деталь",
        DocumentKind.Specification => "документ-спецификация .spw",
        _ => kind.ToString(),
    };

    /// <summary>The description the row goes into: the document's own, or the DEFAULT one created here.</summary>
    /// <remarks>DOC: <c>ispecificationdescriptions_add.html</c> — «Если LayoutName и StyleID не заданы, то
    /// добавляется описание спецификации по умолчанию». A model without a description is a legal state, so
    /// the absence is not a refusal — but the creation IS a change of the model and is NAMED in the answer.
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private ISpecificationDescription SpecificationDescriptionForWrite(
        DocumentEntry document, List<string> notes, out bool created)
    {
        created = false;
        var document7 = DocumentAsApi7(document);
        if (document7 is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"Документ «{document.Id}» не переносится в API7: описания спецификации недоступны.",
                RetryPolicy.ReacquireContext);
        }

        ISpecificationDescriptions? descriptions;
        try
        {
            descriptions = document7.SpecificationDescriptions;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Описание спецификации не читается через API7: " + ex.Message,
                RetryPolicy.ReacquireContext);
        }

        if (descriptions is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IKompasDocument.SpecificationDescriptions вернул null: описание спецификации не "
                + "прочитано, строку некуда добавить.",
                RetryPolicy.Never);
        }

        try
        {
            if (descriptions.Active is { } active)
            {
                return active;
            }

            var added = descriptions.Add(string.Empty, 0, string.Empty)
                ?? throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "ISpecificationDescriptions.Add(\"\", 0, \"\") вернул null: описание спецификации по "
                    + "умолчанию не создано, строку некуда добавить.",
                    RetryPolicy.Never);

            created = true;
            notes.Add("specification_description_created — у документа не было описания спецификации "
                + "(Active = NULL): оно создано документированным ISpecificationDescriptions.Add(\"\", 0, "
                + "\"\"): иначе строку некуда добавить");
            return added;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Описание спецификации не создаётся через API7: " + ex.Message,
                RetryPolicy.Never,
                partialEffects: true);
        }
    }

    /// <summary>The collection rows enter, or a named refusal.</summary>
    private static ISpecificationBaseObjects BaseObjectsOf(
        ISpecificationDescription description, DocumentEntry document, AddSpecificationRowCommand command,
        bool descriptionCreated)
    {
        try
        {
            if (description.BaseObjects is ISpecificationBaseObjects baseObjects)
            {
                return baseObjects;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "ISpecificationDescription.BaseObjects прервался: " + ex.Message,
                RetryPolicy.Never,
                partialEffects: descriptionCreated);
        }

        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            "ISpecificationDescription.BaseObjects не дал ISpecificationBaseObjects: строку "
            + "документированным маршрутом не создать.",
            RetryPolicy.Never,
            partialEffects: descriptionCreated,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["section_number"] = command.SectionNumber,
                ["description_created"] = descriptionCreated,
            });
    }

    /// <summary><c>BaseObjects.Add</c> puts the object into the COLLECTION — the document shows nothing yet.</summary>
    /// <remarks>DOC: <c>ispecificationbaseobjects_add.html</c>, including the note that section 0 cannot be
    /// used. A null answer means the section did not take the object: the call names the section and the
    /// available ones rather than reporting a bare failure. The description promises that list, so a style
    /// that could not be read is NAMED as unread instead of being printed as an empty list.
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private ISpecificationBaseObject AddBaseObject(
        ISpecificationBaseObjects baseObjects, DocumentEntry document, AddSpecificationRowCommand command,
        bool descriptionCreated, Dictionary<int, string> sections)
    {
        ISpecificationBaseObject? created;
        try
        {
            created = baseObjects.Add(command.SectionNumber, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                $"BaseObjects.Add({command.SectionNumber}, 0) прервался: {ex.Message}. Строка в документ "
                + "не добавлена.",
                RetryPolicy.Never,
                partialEffects: descriptionCreated,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["section_number"] = command.SectionNumber,
                    ["description_created"] = descriptionCreated,
                });
        }

        if (created is not null)
        {
            return created;
        }

        var available = DescribeSections(sections);
        throw new KompasContractException(
            ErrorCodes.CapabilityUnavailable,
            $"ISpecificationBaseObjects.Add({command.SectionNumber}, 0) вернул null: объект в коллекцию не "
            + "добавлен. Раздел должен существовать в стиле спецификации. Доступные разделы стиля: "
            + available + ".",
            RetryPolicy.Never,
            partialEffects: descriptionCreated,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["section_number"] = command.SectionNumber,
                ["description_created"] = descriptionCreated,
                ["available_sections"] = available,
                ["failure_snapshot"] = new Dictionary<string, object?>
                {
                    ["requested_section"] = command.SectionNumber,
                    ["add_returned_null"] = true,
                    ["available_sections"] = available,
                    ["description_created"] = descriptionCreated,
                },
            });
    }

    /// <summary>The fields the call writes, in the order the probe wrote them.</summary>
    private static List<(string Field, string Text, ksSpecificationColumnTypeEnum Type)> RowFields(
        AddSpecificationRowCommand command)
    {
        var fields = new List<(string Field, string Text, ksSpecificationColumnTypeEnum Type)>
        {
            ("marking", command.Marking.Trim(), ksSpecificationColumnTypeEnum.ksSColumnMark),
            ("name", command.Name.Trim(), ksSpecificationColumnTypeEnum.ksSColumnName),
            ("quantity", command.Quantity.Trim(), ksSpecificationColumnTypeEnum.ksSColumnCount),
        };

        if (command.Position is { } position)
        {
            fields.Add(("position", position.ToString(CultureInfo.InvariantCulture),
                ksSpecificationColumnTypeEnum.ksSColumnPosition));
        }

        return fields;
    }

    /// <summary>Write every requested value into the column of its TYPE.</summary>
    /// <remarks>DOC: <c>ispecificationcolumns_column.html</c> («type, ColumnNumber, BlockNumber»),
    /// <c>ispecificationcolumnitems_item.html</c>, <c>ispecificationcolumnitem_value.html</c> (the value
    /// type follows <c>ValueType</c>).
    /// INVARIANT: a style that has no column of the requested type cannot receive the value, so the object
    /// that only entered the collection is DELETED again and the refusal says whether that worked.
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private void WriteRowFields(
        ISpecificationBaseObject created,
        List<(string Field, string Text, ksSpecificationColumnTypeEnum Type)> fields,
        DocumentEntry document, AddSpecificationRowCommand command, bool descriptionCreated)
    {
        foreach (var (field, text, type) in fields)
        {
            var element = ElementOf(ColumnOf(
                created, type, SpecificationColumnNumbers.FirstOfType, SpecificationColumnNumbers.MainBlock));
            if (element is null)
            {
                throw RowWriteRefusal(
                    ErrorCodes.CapabilityUnavailable,
                    $"В стиле нет колонки {field} (тип {(int)type}): значение записать некуда. Строка в "
                    + "документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?> { ["missing_column"] = field, ["column_type"] = (int)type });
            }

            var valueType = SafeRead.EnumOrNull<ksValueTypeEnum>(() => element.ValueType);
            if (valueType is null)
            {
                throw RowWriteRefusal(
                    ErrorCodes.CapabilityUnavailable,
                    $"Тип значения колонки {field} (тип {(int)type}) не прочитан: значение записывать "
                    + "нечем. Строка в документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?> { ["unread_value_type"] = field });
            }

            if (!TryColumnValue(text, valueType.Value, out var value))
            {
                throw RowWriteRefusal(
                    ErrorCodes.InvalidArgument,
                    $"Значение «{text}» не подходит колонке {field}: её элемент ждёт "
                    + $"{DescribeValueType(valueType.Value)}. Строка в документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?>
                    {
                        ["field"] = field,
                        ["value"] = text,
                        ["value_type"] = valueType.Value.ToString(),
                    });
            }

            try
            {
                element.Value = value;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
            {
                throw RowWriteRefusal(
                    ErrorCodes.CapabilityUnavailable,
                    $"ISpecificationColumnItem.Value колонки {field} прервался: {ex.Message}. Строка в "
                    + "документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?> { ["field"] = field, ["value"] = text });
            }
        }
    }

    /// <summary>Write the requested extra columns — BEFORE the first <c>Update()</c>, which is what carries them
    /// into the file.</summary>
    /// <remarks>DOC: <c>ispecificationobject_additionalcolumns.html</c>, <c>ispecificationcolumns_column.html</c>
    /// ([type, number, block]), <c>ispecificationcolumnitem_value.html</c> (the value follows ValueType).
    /// MEASURED: a main column written before the first <c>Update()</c> reaches the file, one written after it
    /// does not. INVARIANT: a column the document does not have is refused with the list of the ones it HAS,
    /// and the object that only entered the collection is deleted again.
    /// History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    private void WriteExtraColumns(
        ISpecificationBaseObject created, IReadOnlyList<SpecificationExtraColumn> extra, DocumentEntry document,
        AddSpecificationRowCommand command, bool descriptionCreated)
    {
        foreach (var column in extra)
        {
            var type = (ksSpecificationColumnTypeEnum)column.Type;
            var key = SpecificationColumnKeys.KeyOf(column.Type, column.Number);
            var found = ColumnOf(created, type, column.Number, column.Block);
            var items = found is null ? null : SafeRead.Ref(() => found.ColumnItems);
            // ASSUMPTION: the item order of a column follows its block numbers, so block 0 is the first item.
            // Every column of the acceptance fixture has one item, and a column with several is refused rather
            // than guessed. History: docs/decisions/bom.md#spec-spw-row-write
            if (items is null || items.Count == 0 || column.Block >= items.Count)
            {
                var available = DescribeAvailableColumns(created);
                throw RowWriteRefusal(
                    ErrorCodes.CapabilityUnavailable,
                    $"Колонки «{key}» (тип {column.Type}, номер {column.Number}, блок {column.Block}) у объекта "
                    + "нет: в стиле спецификации такой колонки не задано, значение записать некуда. Доступные "
                    + $"колонки: {available}. Строка в документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?>
                    {
                        ["missing_column"] = key,
                        ["column_type"] = column.Type,
                        ["column_number"] = column.Number,
                        ["column_block"] = column.Block,
                        ["available_columns"] = available,
                    });
            }

            var read = SafeRead.TryRead(() => items[column.Block]);
            var element = read.Ok ? read.Value : null;
            var valueType = element is null
                ? null
                : SafeRead.EnumOrNull<ksValueTypeEnum>(() => element.ValueType);
            if (element is null || valueType is null)
            {
                throw RowWriteRefusal(
                    ErrorCodes.CapabilityUnavailable,
                    $"Элемент колонки «{key}» не прочитан: тип значения неизвестен, записывать нечем. Строка в "
                    + "документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?> { ["unread_value_type"] = key });
            }

            if (!TryColumnValue(column.Value, valueType.Value, out var value))
            {
                throw RowWriteRefusal(
                    ErrorCodes.InvalidArgument,
                    $"Значение «{column.Value}» не подходит колонке «{key}»: её элемент ждёт "
                    + $"{DescribeValueType(valueType.Value)}. Строка в документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?>
                    {
                        ["field"] = key,
                        ["value"] = column.Value,
                        ["value_type"] = valueType.Value.ToString(),
                    });
            }

            // The narrow cells («Формат», «Зона») hold only a few characters; a longer text is moved by KOMPAS
            // into «Примечание» with a marker left in the cell, so the class is judged BEFORE the value is set.
            // MEASURED: docs/decisions/bom.md#spec-spw-zone-text. History: docs/decisions/bom.md#spec-spw-zone-text
            if (SpecificationColumnKeys.NarrowTextRefusalMessage(key, column.Type, column.Value) is { } overCell)
            {
                throw RowWriteRefusal(
                    ErrorCodes.InvalidArgument,
                    overCell + " Строка в документ не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?>
                    {
                        ["field"] = key,
                        ["value"] = column.Value,
                        ["value_length"] = column.Value.Length,
                        ["capacity"] = SpecificationColumnKeys.NarrowTextCapacity,
                    });
            }

            try
            {
                element.Value = value;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
            {
                throw RowWriteRefusal(
                    ErrorCodes.CapabilityUnavailable,
                    $"ISpecificationColumnItem.Value колонки «{key}» прервался: {ex.Message}. Строка в документ "
                    + "не добавлена.",
                    created, document, command, descriptionCreated,
                    new Dictionary<string, object?> { ["field"] = key, ["value"] = column.Value });
            }
        }
    }

    /// <summary>The column of a type, number and block, searched in the MAIN collection and then in the
    /// ADDITIONAL one — the style decides which collection holds it.</summary>
    /// <remarks>DOC: <c>ispecificationobject_columns.html</c> and <c>ispecificationobject_additionalcolumns.html</c>
    /// name the two collections; <c>ispecificationcolumns_column.html</c> the address [type, number, block].
    /// MEASURED: Формат, Зона, Примечание are main columns of the <c>.spw</c> style, Масса and the user columns
    /// are additional ones. History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    private static ISpecificationColumn? ColumnOf(
        ISpecificationBaseObject item, ksSpecificationColumnTypeEnum type, int number, int block)
    {
        foreach (var additional in new[] { false, true })
        {
            var columns = additional ? SafeRead.Ref(() => item.AdditionalColumns) : SafeRead.Ref(() => item.Columns);
            var column = columns is null
                ? null
                : SafeRead.Ref(() => columns.Column[type, number, block]);
            if (column is ISpecificationColumn found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The element a value is written through: a column without items carries no value.</summary>
    private static ISpecificationColumnItem? ElementOf(ISpecificationColumn? column)
    {
        var items = column is null ? null : SafeRead.Ref(() => column.ColumnItems);
        return items is { Count: > 0 } ? items[0] : null;
    }

    /// <summary>What the object DOES have, for the refusal that cannot write into what it does not.</summary>
    /// <remarks>DOC: <c>ispecificationcolumn_columntype.html</c>, <c>_columntypenumber.html</c>,
    /// <c>_valuetype.html</c>.</remarks>
    private static string DescribeAvailableColumns(ISpecificationBaseObject item)
    {
        var published = Api7ColumnPublication(item, model: false, new List<string>());
        if (published.Types.Count == 0)
        {
            return "ни одной колонки у объекта не прочитано";
        }

        return string.Join(", ", published.Types.Select(pair => pair.Key + " (" + pair.Value + ")"));
    }

    /// <summary><c>Update()</c> is what creates the object in the document — a false answer is not success.</summary>
    /// <remarks>DOC: <c>ispecificationobject_update.html</c>. A refused creation removes the object from the
    /// collection again and names whether it managed to; the model is never presented as clean when it is
    /// not. History: docs/decisions/bom.md#spec-add-row</remarks>
    private bool? UpdateRow(
        ISpecificationBaseObject created, DocumentEntry document, AddSpecificationRowCommand command,
        bool descriptionCreated)
    {
        bool? updated;
        try
        {
            updated = Bool(() => created.Update());
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw RowWriteRefusal(
                ErrorCodes.CapabilityUnavailable,
                "ISpecificationObject.Update() прервался: " + ex.Message + ". Строка в документ не "
                + "добавлена тем вызовом, которым её создавали.",
                created, document, command, descriptionCreated,
                new Dictionary<string, object?> { ["update"] = "вызов прервался" });
        }

        if (updated == true)
        {
            return updated;
        }

        throw RowWriteRefusal(
            ErrorCodes.CapabilityUnavailable,
            "ISpecificationObject.Update() вернул "
            + (updated is null ? "непрочитанный результат" : "false")
            + ": документ строку не создал. Это отказ ядра, а не успех: строка, которой нет, не "
            + "опубликована.",
            created, document, command, descriptionCreated,
            new Dictionary<string, object?> { ["update"] = updated });
    }

    /// <summary>The unique number of the created row — it is what a later edit or delete addresses.</summary>
    /// <remarks>DOC: <c>ispecificationobject_uniquenumber.html</c> — «присваивается при создании».
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private double ReadCreatedRow(
        ISpecificationBaseObject created, DocumentEntry document, AddSpecificationRowCommand command,
        bool? updated)
    {
        var unique = Double(() => created.UniqueNumber);
        if (unique is not null)
        {
            return unique.Value;
        }

        throw new KompasContractException(
            ErrorCodes.GeometryFailed,
            "Строка создана (Update() = " + (updated?.ToString() ?? "не прочитан") + "), но её UniqueNumber "
            + "не прочитан: строку нельзя ни назвать, ни найти обратным чтением.",
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["section_number"] = command.SectionNumber,
                ["failure_snapshot"] = new Dictionary<string, object?>
                {
                    ["unique_number"] = null,
                    ["marking"] = command.Marking,
                    ["update"] = updated,
                },
            });
    }

    /// <summary>Read the row back through API7 and API5 and compare both with the request.</summary>
    /// <remarks>INVARIANT: the row must BE in the description's list, its pointer must answer the same
    /// unique number, and BOTH roads must show the requested values. A disagreement is
    /// <c>GEOMETRY_FAILED</c> with the snapshot, because the model then holds something other than what the
    /// client asked for. History: docs/decisions/bom.md#spec-add-row</remarks>
    private (SpecificationLineDto Row, double Unique) VerifyRowBack(
        DocumentEntry document, ksSpecification specification, double handleUnique, HashSet<double> numbersBefore,
        List<(string Field, string Text, ksSpecificationColumnTypeEnum Type)> fields,
        IReadOnlyList<SpecificationExtraColumn> extra, AddSpecificationRowCommand command,
        List<NamedCheck> checks, List<string> notes, bool descriptionCreated)
    {
        var readNotes = new List<string>();

        // The description is read AGAIN from the document: the collection seen before Update() does not
        // have to answer for the row that Update() created, and a lookup on the old handle would report a
        // created row as missing.
        // History: docs/decisions/bom.md#spec-add-row
        var description = ActiveSpecificationDescription(document, readNotes);
        var objects = description is null
            ? new List<ISpecificationBaseObject>()
            : SpecificationObjects(description, readNotes);
        var observed = objects.Select(item => new Dictionary<string, object?>
        {
            ["unique_number"] = Double(() => item.UniqueNumber),
            ["section_number"] = Int(() => item.Section),
            ["marking"] = Api7Column(item, ksSpecificationColumnTypeEnum.ksSColumnMark, "marking", new List<string>()),
            ["name"] = Api7Column(item, ksSpecificationColumnTypeEnum.ksSColumnName, "name", new List<string>()),
        }).ToList();

        // The row is the object the document did NOT have before this call. MEASURED: the number the
        // created handle reports differs from the number the document gives the row (the handle stays a
        // collection-time number), so identity comes from the DIFFERENCE of the lists, not from the handle.
        // History: docs/decisions/bom.md#spec-add-row
        var appeared = objects
            .Where(item => Double(() => item.UniqueNumber) is { } number && !numbersBefore.Contains(number))
            .ToList();
        var listed = appeared.Count == 1 ? appeared[0] : null;
        var unique = listed is null ? handleUnique : Double(() => listed.UniqueNumber) ?? handleUnique;
        if (listed is null)
        {
            // A second road to the same identity: the values THIS call wrote, and only a single match.
            // A pre-existing duplicate leaves this empty on purpose — the answer is then a refusal with
            // the list the document holds, never a pick.
            var byValues = objects.Where(item => RowMatchesRequest(item, command)).ToList();
            if (byValues.Count == 1)
            {
                listed = byValues[0];
                unique = Double(() => listed.UniqueNumber) ?? handleUnique;
                notes.Add("specification_row_found_by_values — строку не удалось отличить по номеру "
                    + $"(появилось объектов: {appeared.Count}, у созданного — {Fmt(handleUnique)}): она "
                    + $"найдена по запрошенным значениям, номер взят у документа: {Fmt(unique)}");
            }
        }
        else if (!SameUniqueNumber(unique, handleUnique))
        {
            notes.Add("specification_row_number_from_document — UniqueNumber созданного объекта "
                + $"({Fmt(handleUnique)}) — номер коллекции, а не строки: документ дал строке "
                + $"{Fmt(unique)}, и этот номер — адрес строки (ksGetSpcObjectNumber подтверждает его)");
        }

        checks.Add(new NamedCheck("row_listed_after_update", listed is not null, Expected: "строка найдена в спецификации после обновления"));
        if (listed is null)
        {
            throw RowReadRefusal(document, command, unique,
                "Строка после Update() в ISpecificationDescription.Objects не опознана: новых объектов "
                + $"{appeared.Count}, совпадений по значениям — "
                + $"{objects.Count(item => RowMatchesRequest(item, command))}. Документ не показал ровно "
                + "одну новую строку, и угадывать её нельзя.",
                readNotes, null, null, observed, descriptionCreated);
        }

        var specification5 = specification;
        var pointer = Int(() => specification5.ksGetSpcObject(unique));
        var numberReadBack = pointer is > 0 ? Double(() => specification5.ksGetSpcObjectNumber(pointer.Value)) : null;
        var pointerMatches = pointer is > 0 && SameUniqueNumber(numberReadBack, unique);
        checks.Add(new NamedCheck("unique_number_read_back", pointerMatches,
            numberReadBack?.ToString(CultureInfo.InvariantCulture),
            Fmt(unique)));
        if (!pointerMatches)
        {
            throw RowReadRefusal(document, command, unique,
                "ksGetSpcObject(" + Fmt(unique) + ") + ksGetSpcObjectNumber не подтвердили строку: указатель "
                + (pointer is > 0 ? "отвечает номером " + Fmt(numberReadBack) : "не получен")
                + ". Тексты чужой строки под этим номером не публикуются.",
                readNotes, null, null, observed, descriptionCreated);
        }

        var api7 = new Dictionary<string, string?>(StringComparer.Ordinal);
        var api5 = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (field, text, type) in fields)
        {
            api7[field] = Api7Column(listed, type, field, readNotes);
            api5[field] = Column(specification5, pointer!.Value, type);
            var matches = SpecificationValueMatches(text, api7[field]) &&
                          SpecificationValueMatches(text, api5[field]);
            checks.Add(new NamedCheck(field + "_read_back", matches, api7[field] + " / " + api5[field], text));
        }

        // The extra columns are verified the same way, and with the TYPE of their element: a mass is a number,
        // so "1.25" and "1,25" are one value while "1.2" is not. History: docs/decisions/bom.md#spec-spw-row-write
        var published = Api7ColumnPublication(
            listed, document.Kind is DocumentKind.Assembly or DocumentKind.Part, readNotes);
        foreach (var column in extra)
        {
            var key = SpecificationColumnKeys.KeyOf(column.Type, column.Number);
            var api7Value = published.Values.TryGetValue(key, out var value) ? value : null;
            var api5Value = Column(
                specification5, pointer!.Value, (ksSpecificationColumnTypeEnum)column.Type, column.Number,
                column.Block);
            var valueType = published.Types.TryGetValue(key, out var typeName) ? typeName : null;
            var matches = ColumnValueMatches(column.Value, api7Value, valueType)
                          && ColumnValueMatches(column.Value, api5Value, valueType);
            checks.Add(new NamedCheck(
                key + "_read_back", matches,
                $"{FormatValue(api7Value)} / {api5Value}", column.Value));
            api7[key] = FormatValue(api7Value);
            api5[key] = api5Value;
        }

        var read = ReadSpecificationLine(specification5, listed, readNotes);
        checks.Add(new NamedCheck("row_fields_read_back", read is not null, Expected: "поля строки прочитаны обратно"));
        if (read is null)
        {
            throw RowReadRefusal(document, command, unique,
                "Строка найдена, но её поля не прочитаны документированным маршрутом (API5-указатель и "
                + "тексты колонок): прочитанное не публикуется как строка.",
                readNotes, api7, api5, observed, descriptionCreated);
        }

        if (checks.Any(check => !check.Passed))
        {
            throw RowReadRefusal(document, command, unique,
                "Прочитанные назад значения расходятся с запрошенными: документ держит не то, что просил "
                + "клиент. Публиковать это как успех нельзя.",
                readNotes, api7, api5, observed, descriptionCreated);
        }

        notes.AddRange(readNotes);
        var row = read with
        {
            Columns = published.Values,
            ColumnTypes = published.Types,
            ColumnEditable = published.Editable,
        };
        return (row, unique);
    }

    /// <summary>Whether the document answered the requested column value, by the TYPE of its element.</summary>
    /// <remarks>INVARIANT: a number is compared AS a number and a text AS a text — «1,25» and «1.25» are one
    /// mass, while «007» and «7» are two markings. The comparison is per column, not per row, because the
    /// element's <c>ValueType</c> is what decides how the document answers.
    /// DOC: <c>ispecificationcolumnitem_value.html</c>.
    /// History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    private static bool ColumnValueMatches(string requested, object? readBack, string? valueType)
    {
        var read = readBack as string ?? FormatValue(readBack);
        if (read is null)
        {
            return false;
        }

        if (string.Equals(requested.Trim(), read.Trim(), StringComparison.Ordinal))
        {
            return true;
        }

        if (valueType is not null && valueType.Contains("Integer", StringComparison.Ordinal))
        {
            return TryInteger(requested, out var left) && TryInteger(read, out var right) && left == right;
        }

        if (valueType is not null && valueType.Contains("Float", StringComparison.Ordinal))
        {
            return TryReal(requested, out var left) && TryReal(read, out var right)
                   && Math.Abs(left - right) < 1e-9;
        }

        return false;
    }

    /// <summary>A number the document or the client wrote, in either decimal separator.</summary>
    /// <remarks>A specification column of a Russian style answers «1,25» while the request may carry «1.25»:
    /// the value is one number, and refusing it would be a false failure.
    /// History: docs/decisions/bom.md#spec-spw-row-write</remarks>
    private static bool TryReal(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        || double.TryParse(
            text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool TryInteger(string text, out long value) =>
        long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>The raw value of a column as one text, for a refusal or a comparison.</summary>
    private static string? FormatValue(object? value) =>
        value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    /// <summary>Whether a row of the document carries exactly the values this call wrote.</summary>
    /// <remarks>Used ONLY to find the row when the number read from the created handle is not the number
    /// the document shows; a second row with the same values makes the answer a refusal, not a pick.
    /// </remarks>
    private static bool RowMatchesRequest(ISpecificationBaseObject item, AddSpecificationRowCommand command)
    {
        var notes = new List<string>();
        return SpecificationValueMatches(command.Marking.Trim(),
                   Api7Column(item, ksSpecificationColumnTypeEnum.ksSColumnMark, "marking", notes))
               && SpecificationValueMatches(command.Name.Trim(),
                   Api7Column(item, ksSpecificationColumnTypeEnum.ksSColumnName, "name", notes))
               && SpecificationValueMatches(command.Quantity.Trim(),
                   Api7Column(item, ksSpecificationColumnTypeEnum.ksSColumnCount, "quantity", notes));
    }

    /// <summary>The refusal of a write that already touched the collection: it says what was removed.</summary>
    private static KompasContractException RowWriteRefusal(
        string code, string message, ISpecificationBaseObject created, DocumentEntry document,
        AddSpecificationRowCommand command, bool descriptionCreated, Dictionary<string, object?> snapshot)
    {
        var deleted = SafeRead.Bool(() => (created as ISpecificationObject)?.Delete() == true);
        snapshot["collection_object_deleted"] = deleted;
        snapshot["document_id"] = document.Id;
        snapshot["section_number"] = command.SectionNumber;
        snapshot["marking"] = command.Marking;
        snapshot["name"] = command.Name;
        snapshot["quantity"] = command.Quantity;
        snapshot["position"] = command.Position;
        snapshot["description_created"] = descriptionCreated;

        // The object entered no document: it existed only in the collection, and the attempt to remove it
        // is reported. A failed removal IS a partial effect, and saying otherwise would hide it.
        return new KompasContractException(
            code,
            message + (deleted == true
                ? " Объект, попавший в коллекцию, удалён обратно."
                : " Объект остался в коллекции (Delete() не подтвердил удаление) — его нужно убрать."),
            RetryPolicy.Never,
            partialEffects: deleted != true || descriptionCreated,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["section_number"] = command.SectionNumber,
                ["description_created"] = descriptionCreated,
                ["collection_object_deleted"] = deleted,
                ["failure_snapshot"] = snapshot,
            });
    }

    /// <summary>The refusal of a read-back that did not confirm the created row.</summary>
    /// <remarks>INVARIANT: the code is <c>VERIFICATION_FAILED</c>, not <c>GEOMETRY_FAILED</c>: a specification row
    /// is text, and the failed thing is the declared check of the result, not a curve the kernel refused.
    /// History: docs/decisions/bom.md#spec-spw-zone-text</remarks>
    private static KompasContractException RowReadRefusal(
        DocumentEntry document, AddSpecificationRowCommand command, double unique, string message,
        IReadOnlyList<string> readNotes, Dictionary<string, string?>? api7, Dictionary<string, string?>? api5,
        IReadOnlyList<Dictionary<string, object?>>? observed = null, bool descriptionCreated = false) =>
        new(
            ErrorCodes.VerificationFailed,
            message,
            RetryPolicy.ReacquireContext,
            partialEffects: true,
            details: new Dictionary<string, object?>
            {
                ["document_id"] = document.Id,
                ["unique_number"] = unique,
                ["description_created"] = descriptionCreated,
                ["failure_snapshot"] = new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["unique_number"] = unique,
                    ["section_number"] = command.SectionNumber,
                    ["description_created"] = descriptionCreated,
                    ["collection_objects_listed"] = observed?.Count,
                    ["requested"] = new Dictionary<string, object?>
                    {
                        ["marking"] = command.Marking,
                        ["name"] = command.Name,
                        ["quantity"] = command.Quantity,
                        ["position"] = command.Position,
                    },
                    ["api7"] = api7,
                    ["api5"] = api5,
                    ["read_notes"] = readNotes.ToArray(),
                    ["observed_objects"] = observed,
                },
            });

    /// <summary>Section number to "number «name»" for the refusal that lists what DOES exist.</summary>
    private static string DescribeSections(Dictionary<int, string> sections) =>
        SpecificationStyleSections.Describe(sections);

    /// <summary>Two unique numbers are the same number; COM hands a double and it is compared as one.</summary>
    private static bool SameUniqueNumber(double? left, double right) =>
        left is not null && Math.Abs(left.Value - right) <= double.Epsilon;

    /// <summary>The value the element of a column accepts, in the type its <c>ValueType</c> names.</summary>
    /// <remarks>DOC: <c>ispecificationcolumnitem_value.html</c> — <c>ksValueTypeInteger</c> is VT_I4,
    /// <c>ksValueTypeFloat</c> is VT_R8, <c>ksValueTypeString</c> is VT_BSTR.
    /// INVARIANT: a real number is taken in both decimal separators («1,25» and «1.25» are one mass), because
    /// the contract's own wording publishes exactly that and a Russian style answers with a comma.
    /// History: docs/decisions/bom.md#spec-spw-columns</remarks>
    private static bool TryColumnValue(string text, ksValueTypeEnum type, out object? value)
    {
        switch (type)
        {
            case ksValueTypeEnum.ksValueTypeInteger:
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
                {
                    value = integer;
                    return true;
                }

                break;
            case ksValueTypeEnum.ksValueTypeFloat:
                if (TryReal(text, out var real))
                {
                    value = real;
                    return true;
                }

                break;
            default:
                value = text;
                return true;
        }

        value = null;
        return false;
    }

    /// <summary>The type an element expects, in the words the client reads in the refusal.</summary>
    private static string DescribeValueType(ksValueTypeEnum type) => type switch
    {
        ksValueTypeEnum.ksValueTypeInteger => "целое число (ksValueTypeInteger, VT_I4)",
        ksValueTypeEnum.ksValueTypeFloat => "вещественное число (ksValueTypeFloat, VT_R8)",
        ksValueTypeEnum.ksValueTypeString => "строку (ksValueTypeString, VT_BSTR)",
        _ => $"значение типа {type} (справка его не описывает)",
    };

    /// <summary>Whether the document answered the requested value, in the type the column carries.</summary>
    /// <remarks>INVARIANT: a number is compared AS a number — «03» and «3» are one quantity — while text is
    /// compared as text, because «007» and «7» are two different markings.
    /// MEASURED: the probe wrote values through the typed element, so the document answers their canonical
    /// form; a byte-for-byte comparison would refuse a legitimate call whose text was «03».
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    private static bool SpecificationValueMatches(string requested, string? readBack)
    {
        if (readBack is null)
        {
            return false;
        }

        var left = requested.Trim();
        var right = readBack.Trim();
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        return long.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out var leftInteger)
               && long.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rightInteger)
               && leftInteger == rightInteger;
    }
}
