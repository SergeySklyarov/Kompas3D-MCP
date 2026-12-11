using System.Runtime.InteropServices;
using Kompas6Constants;
using KompasAPI7;
using KompasMcp.Contracts;
using KompasMcp.Domain.Bom;
using KompasMcp.Domain.Com;

namespace KompasMcp.Api5Adapter;

/// <summary>The CONNECTION between a model and a <c>.spw</c> document: writing it and reading it back
/// (<c>kompas_link_specification</c>; the read is published by <c>kompas_get_specification</c>).</summary>
/// <remarks>DOC: <c>ispecificationdescription_specificationdocumentname.html</c> — «полное имя файла
/// документа спецификации подключенного к данному чертежу или сборке», available on a drawing or an
/// assembly only; <c>ispecificationdescription_specificationtuning.html</c> — the tuning interface;
/// <c>ispecificationtuning_linktype.html</c> — the three modes and what each transmits on save. Both
/// changes take effect after <c>ISpecificationDescription::Update()</c>.
/// INVARIANT: success is the link READ BACK from the model, never the return of a setter.
/// History: docs/decisions/bom.md#spec-link</remarks>
public partial class Api5Session
{
    private const string SpecificationLinkRoute =
        "api7:IKompasDocument.SpecificationDescriptions.Active → ISpecificationDescription."
        + "SpecificationDocumentName = <путь> → QI(SpecificationTuning).LinkType = ksLink… → Update() → "
        + "перечитывание имени и режима";

    /// <summary>Connects an assembly or a drawing to a <c>.spw</c> and re-reads the link.</summary>
    public LinkSpecificationResult LinkSpecification(LinkSpecificationCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        if (document.Kind is not (DocumentKind.Assembly or DocumentKind.Drawing))
        {
            throw new KompasContractException(
                ErrorCodes.WrongDocumentKind,
                $"Документ «{command.DocumentId}» имеет тип {document.Kind}: подключить спецификацию можно "
                + "только к сборке или чертежу — справка прямо ограничивает свойство этими двумя видами.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["kind"] = document.Kind.ToString(),
                    ["supported_kinds"] = new[] { "assembly", "drawing" },
                });
        }

        var mode = SpecificationLinkModes.Resolve(command.LinkType);
        if (!SpecificationLinkModes.IsDeclared(mode))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"link_type '{mode}' не объявлен; принимаются "
                + string.Join(", ", SpecificationLinkModes.All)
                + $". Отсутствие поля означает '{SpecificationLinkModes.Default}'.",
                details: new Dictionary<string, object?> { ["link_type"] = command.LinkType });
        }

        var path = (command.SpecificationPath ?? string.Empty).Trim();
        if (path.Length == 0 || !Path.IsPathFullyQualified(path))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "specification_path обязан быть абсолютным путём к файлу .spw.");
        }

        if (!string.Equals(Path.GetExtension(path), ".spw", StringComparison.OrdinalIgnoreCase))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"specification_path '{path}' не оканчивается на .spw: документ-спецификация имеет "
                + "расширение spw.");
        }

        if (!File.Exists(path))
        {
            throw new KompasContractException(
                ErrorCodes.DocumentNotFound,
                $"Файл спецификации не найден: {path}. Связь с отсутствующим файлом читалась бы именем, "
                + "но ничего не передавала бы, поэтому она не записывается.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["path"] = path });
        }

        var notes = new List<string>();
        var linkType = LinkTypeOf(mode);

        // INVARIANT: the link the model ALREADY holds is read before any write. MEASURED: a repeat with the
        // same name and mode still made the document dirty and moved the revision (Update() answers FALSE
        // while the kernel applies it), so the repeat answered nothing about the change and the client's
        // next mutation hit REVISION_CONFLICT. A request the model already satisfies writes nothing.
        // History: docs/decisions/bom.md#spec-link
        var held = ReadSpecificationLink(document, new List<string>());
        if (held.SpecificationDocumentName is { } heldName && held.LinkTypeCode is { } heldCode
            && held.LinkType is { } heldType
            && SpecificationLinkHold.Holds(heldName, heldCode, path, (int)linkType))
        {
            notes.Add("specification_link_already_set — документ уже держит эту связь (имя файла и режим "
                + "совпали): запись не выполнялась, документ не изменён, ревизия не поднималась");
            return new LinkSpecificationResult(
                document.Id,
                heldName,
                heldType,
                heldCode,
                mode,
                Applied: true,
                Route: SpecificationLinkRoute,
                DocumentChanged: false,
                RevisionAfter: document.Revision,
                Notes: notes);
        }

        var description = SpecificationDescriptionForWrite(document, notes, out var descriptionCreated);

        var nameWritten = false;
        try
        {
            description.SpecificationDocumentName = path;
            nameWritten = true;
            var tuning = description.SpecificationTuning;
            if (tuning is null)
            {
                // The name may already be written: the revision moves BEFORE the refusal so no live
                // reference addresses a possibly changed model (the colour rule, adapter-core.md).
                BumpRevision(document, "specification.link");
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "ISpecificationDescription.SpecificationTuning вернул null: режим связи не "
                    + "записывается документированным членом; имя файла могло быть записано. Состояние "
                    + "модели названо полем revision_after.",
                    RetryPolicy.Never,
                    partialEffects: true,
                    details: new Dictionary<string, object?>
                    {
                        ["document_id"] = document.Id,
                        ["revision_after"] = document.Revision,
                    });
            }

            tuning.LinkType = linkType;
            var updated = description.Update();
            notes.Add($"SpecificationDocumentName = '{path}', LinkType = {linkType}: Update() → {updated}; "
                + $"описание спецификации создано: {descriptionCreated}");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            if (nameWritten)
            {
                BumpRevision(document, "specification.link");
            }

            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Связь со спецификацией не записана: " + ex.Message,
                RetryPolicy.ReacquireContext,
                partialEffects: true,
                hresult: ex.HResult,
                details: new Dictionary<string, object?>
                {
                    ["path"] = path,
                    ["document_id"] = document.Id,
                    ["revision_after"] = document.Revision,
                });
        }

        BumpRevision(document, "specification.link");

        // Success is the link READ BACK: the setters' returns say nothing about what the document kept.
        var read = ReadSpecificationLink(document, notes);
        var nameMatches = SpecificationLinkHold.SameFile(read.SpecificationDocumentName, path);
        var modeRead = read.LinkTypeCode is { } code && LinkTypeName((ksSpecificationLinkTypeEnum)code) is not null;
        if (!nameMatches || !modeRead)
        {
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                "Связь записана, но перечитанное не совпало: имя файла "
                + $"{read.SpecificationDocumentName ?? "не прочитано"} (запрошено {path}), режим "
                + $"{read.LinkType ?? "не прочитан"} (запрошен {mode}).",
                RetryPolicy.AfterReconciliation,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["document_id"] = document.Id,
                    ["requested_path"] = path,
                    ["requested_link_type"] = mode,
                    ["read"] = read,
                    ["notes"] = notes.ToArray(),
                    ["document_changed"] = true,
                    ["revision_after"] = document.Revision,
                });
        }

        // MEASURED: a request for only_objects read back as with_position_calculate while the style has
        // PutPosition = TRUE. The link IS set, so the difference is named, not turned into a refusal.
        if (read.LinkTypeCode != (int)linkType)
        {
            notes.Add($"link_type_normalised — запрошен '{mode}', документ держит "
                + $"'{read.LinkType}': пересчёт позиций включён у раздела стиля спецификации "
                + "(ISpecificationTuningSection.PutPosition = TRUE), и КОМПАС ведёт связь в режиме "
                + "пересчёта; имя файла записано.");
        }

        return new LinkSpecificationResult(
            DocumentId: document.Id,
            SpecificationDocumentNameReadBack: read.SpecificationDocumentName!,
            LinkType: read.LinkType!,
            LinkTypeCode: read.LinkTypeCode!.Value,
            LinkTypeRequested: mode,
            Applied: true,
            Route: SpecificationLinkRoute,
            DocumentChanged: true,
            RevisionAfter: document.Revision,
            Notes: notes);
    }

    /// <summary>The link a model reports, read next to the specification rows. A document without a
    /// description has no link and is not an error.</summary>
    internal SpecificationLinkDto ReadSpecificationLink(DocumentEntry document, List<string> notes)
    {
        var local = new List<string>();
        var description = ActiveSpecificationDescription(document, notes);
        if (description is null)
        {
            return new SpecificationLinkDto(null, null, null,
                new[] { "specification_link_absent — у документа нет описания спецификации" });
        }

        string? name = null;
        try
        {
            name = description.SpecificationDocumentName;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            local.Add("specification_link_name_unread — имя подключённой спецификации не прочитано: "
                + ex.GetType().Name);
        }

        string? typeName = null;
        int? typeCode = null;
        try
        {
            var tuning = description.SpecificationTuning;
            if (tuning is null)
            {
                local.Add("specification_link_tuning_absent — SpecificationTuning вернул null");
            }
            else
            {
                typeCode = (int)tuning.LinkType;
                typeName = LinkTypeName(tuning.LinkType);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            local.Add("specification_link_type_unread — режим связи не прочитан: " + ex.GetType().Name);
        }

        notes.AddRange(local);
        return new SpecificationLinkDto(name, typeName, typeCode, local);
    }

    /// <summary>The COM mode of a client-facing link name.</summary>
    private static ksSpecificationLinkTypeEnum LinkTypeOf(string mode) => mode switch
    {
        SpecificationLinkModes.None => ksSpecificationLinkTypeEnum.ksLinkNone,
        SpecificationLinkModes.WithPositionCalculate => ksSpecificationLinkTypeEnum.ksLinkWithPositionCalculate,
        _ => ksSpecificationLinkTypeEnum.ksLinkOnlyObjects,
    };

    private static string? LinkTypeName(ksSpecificationLinkTypeEnum type) => type switch
    {
        ksSpecificationLinkTypeEnum.ksLinkNone => SpecificationLinkModes.None,
        ksSpecificationLinkTypeEnum.ksLinkWithPositionCalculate => SpecificationLinkModes.WithPositionCalculate,
        ksSpecificationLinkTypeEnum.ksLinkOnlyObjects => SpecificationLinkModes.OnlyObjects,
        _ => null,
    };
}
