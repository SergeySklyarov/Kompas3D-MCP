using System.Runtime.InteropServices;
using Kompas6API5;
using KompasAPI7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;

namespace KompasMcp.Api5Adapter;

/// <summary>Address-based visibility of ONE assembly component or ONE solid body (order
/// VISIBILITY_CARDS_12_14, customer card 14).</summary>
/// <remarks>INVARIANT: the answer is the flag READ BACK after the write, never the request and never
/// "Update returned TRUE" — <c>Update</c> means «accepted», and the documented member is a property.
/// INVARIANT: exactly one address per call; the reference is resolved against this document and this
/// revision, so a stale one is refused instead of landing on a neighbour.
/// LIMIT: visibility only — nothing is deleted and nothing leaves the calculation, so volumes and masses
/// stay what they were; that consequence is NOT measured by this call and is named in the answer.
/// DOC: <c>imodelobject_hidden.html</c> («TRUE - объект скрыт, FALSE - объект показан»),
/// <c>imodelobject_update.html</c> («метод Update необходимо вызвать … чтобы эти изменения вступили в
/// силу»), <c>ibody7_hidden.html</c>; the same component flag is read by
/// <c>kompas_get_component_properties</c> through <c>kspart_hidden.html</c>.
/// History: docs/decisions/adapter-core.md#object-visibility</remarks>
public sealed partial class Api5Session
{
    public SetVisibilityResultDto SetVisibility(SetVisibilityCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        RequireRevision(document, command.ExpectedRevision);

        var componentRef = command.ComponentRef is { Length: > 0 } component ? component : null;
        var bodyRef = command.BodyRef is { Length: > 0 } body ? body : null;
        if ((componentRef is null) == (bodyRef is null))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                componentRef is null
                    ? "Адрес не задан: нужен РОВНО ОДИН из component_ref (экземпляр сборки) и body_ref "
                      + "(тело детали)."
                    : "Заданы оба адреса (component_ref и body_ref): нужен РОВНО ОДИН, иначе неясно, "
                      + "чей признак видимости меняется.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["component_ref"] = command.ComponentRef,
                    ["body_ref"] = command.BodyRef,
                });
        }

        return componentRef is not null
            ? SetComponentVisibility(document, componentRef, command.Visible)
            : SetBodyVisibility(document, bodyRef!, command.Visible);
    }

    private SetVisibilityResultDto SetComponentVisibility(
        DocumentEntry document, string componentRef, bool visible)
    {
        var stored = References.Require(componentRef, document.Id, document.Revision);
        if (!string.Equals(stored.Kind, ComponentRefKind, StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"component_ref '{componentRef}' указывает на '{stored.Kind}', а не на экземпляр сборки.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (stored.Payload is not ComponentPayload payload)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{componentRef}' не несёт объекта экземпляра: видимость не записана.",
                RetryPolicy.ReacquireContext);
        }

        // A NESTED component works here as well as a top-level one: IPart7 is the API7 view of the very
        // same insertion, so the write needs no API5 ordinal (documents/decisions/adapter-core.md#nested).
        return WriteVisibility(
            document, "component", componentRef, visible,
            () => Bool(() => payload.Part7.Hidden),
            hidden => payload.Part7.Hidden = hidden,
            () => payload.Part7.Update());
    }

    private SetVisibilityResultDto SetBodyVisibility(DocumentEntry document, string bodyRef, bool visible)
    {
        var stored = References.Require(bodyRef, document.Id, document.Revision);
        if (!stored.Kind.StartsWith("body", StringComparison.Ordinal))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"body_ref '{bodyRef}' указывает на '{stored.Kind}', а не на тело.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
        }

        if (stored.Payload is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Ссылка '{bodyRef}' не несёт объекта тела: видимость не записана.",
                RetryPolicy.ReacquireContext);
        }

        // The body is found by IUnknown among the collection's elements, exactly as the body-ref route of
        // the feature tools does it: the position is not taken from the reference, because nothing proves
        // the collection keeps its order across a rebuild.
        var index = MatchBodyIndexByPointer(document.PartNow(), stored.Payload, out var rawElement);
        if (index is null || rawElement is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Заявленное тело '{bodyRef}' не найдено среди элементов BodyCollection по IUnknown: "
                + "признак не записан, чтобы не уйти в другое тело.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = bodyRef });
        }

        var bridge = BridgeFor(document);
        if (bridge.Application() is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "API7 недоступен: " + (bridge.BridgeFailure ?? "ksGetApplication7() вернул null")
                + ". Видимость тела объявлена только у IBody7, у API5-тела такого члена нет.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = bodyRef });
        }

        if (bridge.TransferTo7(rawElement) is not IBody7 body7)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Тело не переносится в API7 как IBody7: " + (bridge.BridgeFailure ?? "TransferInterface "
                + "вернул объект без IBody7") + ". Видимость тела этим маршрутом не записана.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = bodyRef });
        }

        return WriteVisibility(
            document, "body", bodyRef, visible,
            () => Bool(() => body7.Hidden),
            hidden => body7.Hidden = hidden,
            () => body7.Update());
    }

    /// <summary>The write itself, shared by both addresses: state before, write, <c>Update</c>, state
    /// after — and the answer built from those four measurements.</summary>
    private SetVisibilityResultDto WriteVisibility(
        DocumentEntry document, string target, string targetRef, bool visible,
        Func<bool?> read, Action<bool> write, Func<bool> update)
    {
        var notes = new List<string>();

        // THE BEFORE STATE IS REQUIRED, not decoration: it is what tells "the write changed something"
        // from "the flag was already there", and a revision is raised only by a change.
        var documentChangedBefore = KompasDocumentChanged(document);
        var hiddenBefore = read();
        if (hiddenBefore is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Текущее состояние видимости не прочитано: записывать признак, состояние которого не "
                + "измерено, нельзя — «было скрыто» и «было видно» различить было бы нечем.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target"] = target,
                    ["target_ref"] = targetRef,
                });
        }

        try
        {
            write(!visible);
        }
        catch (COMException ex)
        {
            throw new KompasContractException(
                ErrorCodes.GeometryFailed,
                $"Запись признака видимости бросила {ex.GetType().Name}: {ex.Message}. Состояние не "
                + "подтверждено и в ответе не заявляется.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                hresult: ex.HResult,
                details: new Dictionary<string, object?>
                {
                    ["target"] = target,
                    ["target_ref"] = targetRef,
                    ["hidden_before"] = hiddenBefore,
                });
        }

        // DOC: the property takes effect after IModelObject::Update; TRUE means «принято», so the value
        // is only INFORMATIONAL and the read-back below decides.
        bool? updateReturned = null;
        try
        {
            updateReturned = update();
        }
        catch (COMException ex)
        {
            notes.Add($"update_failed — Update() бросил {ex.GetType().Name}: {ex.Message}; результат "
                + "подтверждается только обратным чтением");
        }

        var hiddenAfter = read();
        var confirmed = VisibilityVerdict.Confirmed(visible, hiddenAfter);
        var observed = VisibilityVerdict.Describe(hiddenAfter);
        if (updateReturned is false)
        {
            notes.Add("update_returned_false — Update() ответил FALSE: изменение принято не было, и "
                + "единственное доказательство — обратное чтение ниже");
        }

        // A revision is raised by a state that moved — an UNREAD after-value counts as moved, because the
        // write went through and "nothing changed" is not proven. Hiding and showing back gives the same
        // flag, and then nothing about the model changed: bumping would invalidate the caller's
        // references for a no-op.
        var changed = hiddenAfter != hiddenBefore;
        if (changed)
        {
            BumpRevision(document, "visibility." + target);
        }

        var documentChangedAfter = KompasDocumentChanged(document);
        var unverified = new List<string>
        {
            "visibility_scope_not_measured — признак меняет ОТОБРАЖЕНИЕ объекта: объём и масса этим "
            + "вызовом не перечитывались, «скрытие не удаление» здесь не измерено",
        };
        if (documentChangedAfter is null || documentChangedBefore is null)
        {
            unverified.Add(
                "document_changed_not_read — признак «документ изменён» (IKompasDocument.Changed) не "
                + "прочитан, поэтому его влияние на сохранённость не утверждается");
        }

        var checks = new List<NamedCheck>
        {
            new("visibility_read_back", confirmed,
                Observed: observed,
                Expected: visible ? VisibilityVerdict.Visible : VisibilityVerdict.Hidden),
        };

        return new SetVisibilityResultDto
        {
            Target = target,
            TargetRef = targetRef,
            RequestedVisible = visible,
            HiddenBefore = hiddenBefore,
            HiddenAfter = hiddenAfter,
            ObservedState = observed,
            DocumentChangedBefore = documentChangedBefore,
            DocumentChangedAfter = documentChangedAfter,
            Verification = new VerificationDto(
                confirmed ? VerificationLevel.GeometryChecked : VerificationLevel.CallReturned,
                checks,
                unverified),
            Notes = notes,
        };
    }
}
