using System.Runtime.InteropServices;
using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;
using KompasMcp.Api5Adapter.Api7;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;

namespace KompasMcp.Api5Adapter;

/// <summary>Colour and optical properties of ONE object, addressed the way the rest of the product
/// addresses objects: the document's own top component, an assembly instance or a solid body.</summary>
/// <remarks>INVARIANT: the answer is the state READ BACK after the write, never the request and never the
/// return of <c>Update</c>; a field the write could not confirm is a refusal naming both values.
/// INVARIANT: only the fields that arrived are written — an absent field is left exactly as it was.
/// LIMIT: the byte order inside <c>Color</c> is not documented, so the number passes through unchanged.
/// DOC: <c>icolorparam7.html</c> note 1 (additional interface of <c>IModelObject</c>, <c>IBody7</c>,
/// <c>IEmbodiment</c> via <c>QueryInterface</c>), <c>ikompasdocument3d_toppart.html</c> («TopPart - Верхний
/// компонент (сам документ)»), <c>imodelobject_update.html</c>.
/// History: docs/decisions/adapter-core.md#model-color</remarks>
public sealed partial class Api5Session
{
    /// <summary>One resolved colour target: the documented interface plus the object that owns the
    /// documented <c>Update</c>, when the help gives one for this kind.</summary>
    /// <param name="Updatable">The <c>IModelObject</c> whose <c>Update</c> the help requires after
    /// <c>Set</c>-properties; null for a body, whose <c>Update</c> is documented for name, marking and
    /// mass-inertia properties only.</param>
    private sealed record ColorAddress(
        string Target, string TargetRef, ColorTarget Kind, string Route,
        IColorParam7 Param, IModelObject? Updatable);

    /// <summary>The property names as the answer publishes them, in the order the write applies them.
    /// </summary>
    /// <remarks>INVARIANT: ONE order for the write, the comparison and the answer, so "written" and
    /// "confirmed" cannot disagree about which fields they mean.</remarks>
    private static readonly string[] ColorFieldOrder =
    {
        "color", "use_color", "ambient", "diffuse", "specularity", "shininess", "transparency", "emission",
    };

    public GetColorResultDto GetColor(GetColorCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        var address = ResolveColor(document, command.ComponentRef, command.BodyRef);
        var notes = new List<string>();

        var state = ReadColorState(address.Param);
        var read = ColorFieldOrder.Where(field => ValueOf(state, field) is not null).ToArray();
        if (read.Length == 0)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Ни одно свойство цвета не прочитано: IColorParam7 доступен, но не ответил ни одним "
                + "членом. Состояние не заявляется — «цвет не задан» и «не прочитан» различить было бы "
                + "нечем.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target"] = address.Target,
                    ["target_ref"] = address.TargetRef,
                    ["route"] = address.Route,
                });
        }

        foreach (var field in ColorFieldOrder.Where(field => ValueOf(state, field) is null))
        {
            notes.Add($"color_field_not_read — «{field}» не прочитан: поле null, а не ноль и не прежнее "
                + "значение");
        }

        AddUseColorNote(address.Kind, state, notes);

        var complete = read.Length == ColorFieldOrder.Length;
        var checks = new List<NamedCheck>
        {
            new("color_state_read", complete,
                Observed: $"{read.Length} из {ColorFieldOrder.Length} свойств",
                Expected: $"{ColorFieldOrder.Length} из {ColorFieldOrder.Length} свойств"),
        };

        return new GetColorResultDto
        {
            Target = address.Target,
            TargetRef = address.TargetRef,
            State = state,
            Verification = new VerificationDto(
                complete ? VerificationLevel.StructureChecked : VerificationLevel.CallReturned,
                checks,
                UnverifiedAspects(address)),
            Notes = notes,
        };
    }

    public SetColorResultDto SetColor(SetColorCommand command)
    {
        var document = RequireDocument(command.DocumentId);
        RequireRevision(document, command.ExpectedRevision);

        var address = ResolveColor(document, command.ComponentRef, command.BodyRef);
        var notes = new List<string>();
        var requested = RequestedValues(command);

        // INVARIANT: the input is judged BEFORE the first write, so a combination the help does not list
        // for this object kind cannot leave half of its fields applied.
        if (requested.Count == 0)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Ни одно свойство не задано: назовите хотя бы одно из color, ambient, diffuse, "
                + "specularity, shininess, transparency, emission. Пустой вызов ничего не пишет и не "
                + "может ничего подтвердить.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["target"] = address.Target,
                    ["accepted_fields"] = ColorFieldOrder,
                });
        }

        foreach (var (field, value) in requested)
        {
            CheckColorInput(address.Kind, field, value);
        }

        // THE BEFORE STATE IS REQUIRED: it tells "this call changed the object" from "the value was
        // already there", and a revision is raised only by a change.
        var documentChangedBefore = KompasDocumentChanged(document);
        var before = ReadColorState(address.Param);
        if (ColorFieldOrder.All(field => ValueOf(before, field) is null))
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Текущее состояние цвета не прочитано: записывать свойства, состояние которых не измерено, "
                + "нельзя — «значение было другим» и «значение было тем же» различить было бы нечем.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target"] = address.Target,
                    ["target_ref"] = address.TargetRef,
                    ["route"] = address.Route,
                });
        }

        var written = new List<string>();
        foreach (var (field, value) in requested)
        {
            try
            {
                WriteColorField(address.Param, field, value);
                written.Add(field);
            }
            catch (COMException ex)
            {
                // The model is NOT rolled back by a failed write, so the state after the failure is read
                // and published: a refusal that named only what it tried would hide what it left behind.
                var afterFailure = ReadColorState(address.Param);
                var moved = MovedFields(before, afterFailure, written);
                if (moved.Count > 0)
                {
                    BumpRevision(document, "color." + address.Target + ".partial");
                }

                throw new KompasContractException(
                    ErrorCodes.GeometryFailed,
                    $"Запись «{field}» бросила {ex.GetType().Name}: {ex.Message}. Записано до отказа: "
                    + (written.Count == 0 ? "ничего" : string.Join(", ", written))
                    + "; состояние после отказа прочитано и названо в details.",
                    RetryPolicy.SameOperationId,
                    partialEffects: written.Count > 0,
                    hresult: ex.HResult,
                    details: new Dictionary<string, object?>
                    {
                        ["target"] = address.Target,
                        ["target_ref"] = address.TargetRef,
                        ["failed_field"] = field,
                        ["written_fields"] = written.ToArray(),
                        ["changed_fields"] = moved,
                        ["before"] = before,
                        ["after"] = afterFailure,
                    });
            }
        }

        // DOC: imodelobject_update.html — «метод Update необходимо вызвать для объекта, свойства которого
        // были изменены … чтобы эти изменения вступили в силу». TRUE means «принято», so the answer is
        // built from the read-back below, not from this return.
        bool? updateReturned = null;
        if (address.Updatable is { } updatable)
        {
            updateReturned = Bool(() => updatable.Update());
            if (updateReturned is false)
            {
                notes.Add("update_returned_false — Update() ответил FALSE: запись принята не была, и "
                    + "единственное доказательство — обратное чтение ниже");
            }
        }

        var after = ReadColorState(address.Param);
        var mismatches = new List<string>();
        var checks = new List<NamedCheck>();
        foreach (var (field, value) in requested)
        {
            var observed = ValueOf(after, field);
            var confirmed = Confirms(field, value, observed);
            checks.Add(new NamedCheck(
                field + "_read_back",
                confirmed,
                Observed: observed?.ToString(),
                Expected: value.ToString()));
            if (!confirmed)
            {
                mismatches.Add($"{field}: записано {value}, прочитано "
                    + (observed is null ? "не прочитано" : observed.ToString()));
            }
        }

        // INVARIANT: the revision moves BEFORE the refusal is thrown when the model really changed: a
        // partial write invalidates the caller's references exactly like a confirmed one, and hiding the
        // move behind a refusal would leave live handles pointing at a changed model.
        var changed = MovedFields(before, after);
        if (changed.Count > 0)
        {
            BumpRevision(document, "color." + address.Target);
        }

        if (mismatches.Count > 0)
        {
            throw new KompasContractException(
                ErrorCodes.VerificationFailed,
                "Записанное и прочитанное расходятся: " + string.Join("; ", mismatches)
                + ". Изменение не заявляется как выполненное; записанные поля перечислены в details, "
                + "и часть из них в модели осталась.",
                RetryPolicy.SameOperationId,
                partialEffects: true,
                details: new Dictionary<string, object?>
                {
                    ["target"] = address.Target,
                    ["target_ref"] = address.TargetRef,
                    ["written_fields"] = written.ToArray(),
                    ["changed_fields"] = changed,
                    ["before"] = before,
                    ["after"] = after,
                    ["mismatches"] = mismatches.ToArray(),
                    ["document_changed_after"] = KompasDocumentChanged(document),
                });
        }

        var documentChangedAfter = KompasDocumentChanged(document);
        AddUseColorNote(address.Kind, after, notes);
        foreach (var (field, value) in requested)
        {
            if (ValueOf(after, field) is { } observed
                && Math.Abs(observed - value) > ModelColorSpec.ExactnessEpsilon)
            {
                notes.Add($"stored_on_kernel_grid — «{field}» прочитан как {observed} вместо {value}: "
                    + "ядро хранит оптику шагом 0.01 (ИЗМЕРЕНО: 0.375 читается как 0.37)");
            }
        }

        return new SetColorResultDto
        {
            Target = address.Target,
            TargetRef = address.TargetRef,
            Before = before,
            After = after,
            WrittenFields = written,
            ChangedFields = changed,
            DocumentChangedBefore = documentChangedBefore,
            DocumentChangedAfter = documentChangedAfter,
            Verification = new VerificationDto(
                VerificationLevel.GeometryChecked,
                checks,
                UnverifiedAspects(address)),
            Notes = notes,
        };
    }

    /// <summary>The requested properties as (name, number): one entry per field that arrived.</summary>
    /// <remarks>INVARIANT: <c>color</c> is an integer in the kernel's own units and the optics are the
    /// documented 0…1 doubles; the list is the only place that decides which field was asked for, so the
    /// mode <c>use_color</c> is never among them (it is derived, not written).</remarks>
    private static List<(string Field, double Value)> RequestedValues(SetColorCommand command)
    {
        var values = new List<(string, double)>();

        void Add(string field, double? value)
        {
            if (value is { } number)
            {
                values.Add((field, number));
            }
        }

        Add("color", command.Color);
        Add("ambient", command.Ambient);
        Add("diffuse", command.Diffuse);
        Add("specularity", command.Specularity);
        Add("shininess", command.Shininess);
        Add("transparency", command.Transparency);
        Add("emission", command.Emission);
        return values;
    }

    /// <summary>Judges one requested property against the documentation of its object kind.</summary>
    /// <remarks>INVARIANT: a refusal names the FIELD and the documented bound it left. DOC:
    /// <c>icolorparam7_ambient.html</c> «(от 0 до 1)». History: docs/decisions/adapter-core.md#model-color
    /// </remarks>
    private static void CheckColorInput(ColorTarget target, string field, double value)
    {
        if (field != "color" && !ModelColorSpec.InRange(value))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Поле '{field}' = {value}: оптические свойства задаются в относительных единицах 0…1 "
                + "(icolorparam7_ambient.html и остальные члены: «(от 0 до 1)»). Значение не записано.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["field"] = field,
                    ["requested"] = value,
                    ["minimum"] = ModelColorSpec.MinValue,
                    ["maximum"] = ModelColorSpec.MaxValue,
                });
        }

        if (field != "color" && !ModelColorSpec.AllowsOptics(target))
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                $"Поле '{field}': оптические свойства для этого вида объектов справка не даёт "
                + "(icolorparam7.html, примечание 2 — оптика только у верхнего компонента, вставки, тела, "
                + "операций, поверхностей и грани). Значение не записано.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["field"] = field,
                    ["target"] = target.ToString().ToLowerInvariant(),
                });
        }
    }

    /// <summary>What the READ colour mode means for this object, named instead of silently published.
    /// </summary>
    /// <remarks>MEASURED: the mode is derived from the object's state, not stored as asked — the top
    /// component always reads <c>unknown</c> (-1), a body reads <c>own</c> right after its own colour was
    /// written and <c>owner</c> again after save → reopen, and the value a body reads is not on the
    /// help's list for a body. DOC: <c>icolorparam7_usecolor.html</c> (the per-kind table),
    /// <c>usecolor.html</c> (<c>useColorUnknown</c> — «тип не определен»).
    /// History: docs/decisions/adapter-core.md#model-color</remarks>
    private static void AddUseColorNote(ColorTarget kind, ColorStateDto state, List<string> notes)
    {
        if (state.UseColorValue is not { } use)
        {
            return;
        }

        if (use is < 0 or > 3)
        {
            notes.Add("use_color_unknown — режим прочитан как unknown (useColorUnknown): у объекта режим "
                + "не определён, и собственный цвет задаётся записью самих свойств, а не режимом");
            return;
        }

        var parsed = (ColorUse)use;
        if (!ModelColorSpec.AllowsUse(kind, parsed))
        {
            notes.Add($"use_color_not_listed_for_kind — режим «{ModelColorSpec.UseName(use)}» справка для "
                + "этого вида объектов не перечисляет (icolorparam7_usecolor.html): значение прочитано "
                + "как есть, записью оно не задаётся");
        }
    }

    /// <summary>Works out which object the command names and hands back the documented interface.</summary>
    /// <remarks>INVARIANT: at most ONE address; no address means the document's own top component
    /// («Верхний компонент (сам документ)»), which is what the customer's «свойства модели» edits.
    /// History: docs/decisions/adapter-core.md#model-color</remarks>
    private ColorAddress ResolveColor(
        DocumentEntry document, string? componentRef, string? bodyRef)
    {
        var component = componentRef is { Length: > 0 } componentValue ? componentValue : null;
        var body = bodyRef is { Length: > 0 } bodyValue ? bodyValue : null;
        if (component is not null && body is not null)
        {
            throw new KompasContractException(
                ErrorCodes.InvalidArgument,
                "Заданы оба адреса (component_ref и body_ref): нужен не более одного, иначе неясно, чьи "
                + "цвет и оптика читаются или меняются. Ни одного адреса — сам документ.",
                RetryPolicy.Never,
                details: new Dictionary<string, object?>
                {
                    ["component_ref"] = componentRef,
                    ["body_ref"] = bodyRef,
                });
        }

        var bridge = BridgeFor(document);
        if (bridge.Application() is null)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "API7 недоступен: " + (bridge.BridgeFailure ?? "ksGetApplication7() вернул null")
                + ". IColorParam7 объявлен только в API7, поэтому цвет этим маршрутом не читается и не "
                + "пишется.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target_ref"] = component ?? body ?? document.Id,
                });
        }

        return body is not null
            ? ResolveBodyColor(document, body, bridge)
            : ResolveModelColor(document, component, bridge);
    }

    /// <summary>The document's top component, or one assembly instance: both are an <c>IPart7</c>, whose
    /// <c>IModelObject</c> carries the documented <c>IColorParam7</c>.</summary>
    private ColorAddress ResolveModelColor(
        DocumentEntry document, string? componentRef, Api7Bridge bridge)
    {
        IPart7? part7;
        string target;
        string targetRef;
        string route;

        if (componentRef is null)
        {
            // DOC: ikompasdocument3d_toppart.html — «TopPart - Верхний компонент (сам документ)».
            var document7 = bridge.TransferTo7(document.Document3D) as IKompasDocument3D;
            if (document7?.TopPart is not { } topPart)
            {
                throw new KompasContractException(
                    ErrorCodes.CapabilityUnavailable,
                    "Документ не переносится в API7 как IKompasDocument3D, либо TopPart пуст: "
                    + (bridge.BridgeFailure ?? "TransferInterface вернул объект без IKompasDocument3D")
                    + ". Верхний компонент — единственный документированный адрес цвета самой модели, "
                    + "и цвет не прочитан.",
                    RetryPolicy.ReacquireContext,
                    details: new Dictionary<string, object?> { ["document_id"] = document.Id });
            }

            part7 = topPart;
            target = "part";
            targetRef = document.Id;
            route = "api7:IKompasDocument3D.TopPart → QI(IModelObject) → QI(IColorParam7)";
        }
        else
        {
            var stored = References.Require(componentRef, document.Id, document.Revision);
            if (!string.Equals(stored.Kind, ComponentRefKind, StringComparison.Ordinal))
            {
                throw new KompasContractException(
                    ErrorCodes.InvalidArgument,
                    $"component_ref '{componentRef}' указывает на '{stored.Kind}', а не на экземпляр "
                    + "сборки.",
                    RetryPolicy.Never,
                    details: new Dictionary<string, object?> { ["kind"] = stored.Kind });
            }

            if (stored.Payload is not ComponentPayload payload)
            {
                throw new KompasContractException(
                    ErrorCodes.StaleReference,
                    $"Ссылка '{componentRef}' не несёт объекта экземпляра: цвет не прочитан и не "
                    + "записан.",
                    RetryPolicy.ReacquireContext);
            }

            part7 = payload.Part7;
            target = "component";
            targetRef = componentRef;
            route = "api7:IPart7 → QI(IModelObject) → QI(IColorParam7)";
        }

        // DOC: imodelobject.html note 3 — «Интерфейс может быть получен с помощью метода IUnknown
        // QueryInterface от модельного объекта, например, IPart7», note 6 — «Имеет дополнительный
        // интерфейс IColorParam7 … посредством IUnknown::QueryInterface».
        if (part7 as IModelObject is not { } model)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IPart7 не привёл к IModelObject по QueryInterface: документированная цепочка "
                + "IPart7 → IModelObject → IColorParam7 не сложилась, цвет не прочитан и не записан.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target"] = target,
                    ["target_ref"] = targetRef,
                });
        }

        if (model as IColorParam7 is not { } param)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IModelObject не привёл к IColorParam7 по QueryInterface: цвет этим маршрутом не "
                + "читается и не пишется (icolorparam7.html — интерфейс дополнительный).",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?>
                {
                    ["target"] = target,
                    ["target_ref"] = targetRef,
                });
        }

        return new ColorAddress(target, targetRef, componentRef is null ? ColorTarget.Part : ColorTarget.Component,
            route, param, model);
    }

    /// <summary>A solid body: the documented <c>IBody7</c>, whose additional interface is
    /// <c>IColorParam7</c>.</summary>
    private ColorAddress ResolveBodyColor(DocumentEntry document, string bodyRef, Api7Bridge bridge)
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
                $"Ссылка '{bodyRef}' не несёт объекта тела: цвет не прочитан и не записан.",
                RetryPolicy.ReacquireContext);
        }

        // The body is found by IUnknown among the collection's elements, exactly as the body-ref route of
        // the feature tools does it: a position from the reference is not trusted across a rebuild.
        var index = MatchBodyIndexByPointer(document.PartNow(), stored.Payload, out var rawElement);
        if (index is null || rawElement is null)
        {
            throw new KompasContractException(
                ErrorCodes.StaleReference,
                $"Заявленное тело '{bodyRef}' не найдено среди элементов BodyCollection по IUnknown: "
                + "цвет не записан, чтобы не уйти в другое тело.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = bodyRef });
        }

        if (bridge.TransferTo7(rawElement) is not IBody7 body7)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "Тело не переносится в API7 как IBody7: " + (bridge.BridgeFailure ?? "TransferInterface "
                + "вернул объект без IBody7") + ". Цвет тела этим маршрутом не прочитан и не записан.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = bodyRef });
        }

        // DOC: ibody7.html note 3 — «Имеет дополнительные интерфейсы … IColorParam7 …, которые можно
        // получить с помощью метода IUnknown::QueryInterface».
        if (body7 as IColorParam7 is not { } param)
        {
            throw new KompasContractException(
                ErrorCodes.CapabilityUnavailable,
                "IBody7 не привёл к IColorParam7 по QueryInterface: цвет тела этим маршрутом не читается "
                + "и не пишется.",
                RetryPolicy.ReacquireContext,
                details: new Dictionary<string, object?> { ["body_ref"] = bodyRef });
        }

        return new ColorAddress("body", bodyRef, ColorTarget.Body,
            "api7:IBody7 → QI(IColorParam7)", param, null);
    }

    /// <summary>The whole documented state, read property by property; an unread one stays null.</summary>
    private static ColorStateDto ReadColorState(IColorParam7 param) => new()
    {
        Color = Int(() => param.Color),
        UseColorValue = Int(() => (int)param.UseColor),
        UseColor = Int(() => (int)param.UseColor) is { } use ? ModelColorSpec.UseName(use) : null,
        Ambient = Double(() => param.Ambient),
        Diffuse = Double(() => param.Diffuse),
        Specularity = Double(() => param.Specularity),
        Shininess = Double(() => param.Shininess),
        Transparency = Double(() => param.Transparency),
        Emission = Double(() => param.Emission),
    };

    /// <summary>One documented property by name, as the answer and the comparison see it.</summary>
    private static double? ValueOf(ColorStateDto state, string field) => field switch
    {
        "color" => state.Color,
        "use_color" => state.UseColorValue,
        "ambient" => state.Ambient,
        "diffuse" => state.Diffuse,
        "specularity" => state.Specularity,
        "shininess" => state.Shininess,
        "transparency" => state.Transparency,
        "emission" => state.Emission,
        _ => null,
    };

    /// <summary>Writes one documented property. <c>Color</c> and <c>UseColor</c> are integers in the
    /// kernel's own enumeration; the six optics are the documented 0…1 doubles.</summary>
    private static void WriteColorField(IColorParam7 param, string field, double value)
    {
        switch (field)
        {
            case "color":
                param.Color = (int)value;
                break;
            case "use_color":
                param.UseColor = (ksUseColorEnum)(int)value;
                break;
            case "ambient":
                param.Ambient = value;
                break;
            case "diffuse":
                param.Diffuse = value;
                break;
            case "specularity":
                param.Specularity = value;
                break;
            case "shininess":
                param.Shininess = value;
                break;
            case "transparency":
                param.Transparency = value;
                break;
            case "emission":
                param.Emission = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field), field, "неизвестное свойство цвета");
        }
    }

    /// <summary>Whether the re-read value confirms the written one: an unread value confirms nothing, an
    /// integer property is compared exactly and an optic within the documented tolerance.</summary>
    private static bool Confirms(string field, double requested, double? observed) => field switch
    {
        "color" or "use_color" => observed is double number && Math.Abs(number - requested) < 0.5,
        _ => ModelColorSpec.Matches(requested, observed),
    };

    /// <summary>Which properties really moved, measured on ALL of them: writing the colour also changes
    /// the read mode of a body or a component (MEASURED), and a change the call caused must not be hidden
    /// behind "the written fields' list".</summary>
    private static IReadOnlyList<string> MovedFields(
        ColorStateDto before, ColorStateDto after, IReadOnlyList<string>? written = null) =>
        ColorFieldOrder
            .Where(field => written is null || written.Contains(field))
            .Where(field => !SameValue(ValueOf(before, field), ValueOf(after, field)))
            .ToArray();

    /// <summary>Whether two observations are the same value: both unread, or both read and equal in the
    /// same sense as <see cref="Confirms"/>.</summary>
    private static bool SameValue(double? before, double? after) => (before, after) switch
    {
        (null, null) => true,
        (double left, double right) => Math.Abs(left - right) <= ModelColorSpec.ObservationTolerance,
        _ => false,
    };

    /// <summary>What this call does NOT establish, named per target.</summary>
    private static IReadOnlyList<string> UnverifiedAspects(ColorAddress address)
    {
        var aspects = new List<string>
        {
            "color_format_not_documented — порядок байтов внутри Color справка не называет "
            + "(icolorparam7_color.html: «Тип данных: long»), поэтому значение передаётся и "
            + "возвращается как есть и не истолковывается как RGB",
            "color_scope_not_measured — цвет меняет ОТОБРАЖЕНИЕ объекта: объём и масса этим вызовом не "
            + "перечитывались",
        };
        if (address.Kind == ColorTarget.Body)
        {
            aspects.Add("body_update_not_documented — у тела применение записи цветовых свойств методом "
                + "Update не описано (ibody7_update.html перечисляет имя, обозначение и свойства ММХ); "
                + "доказательство — только обратное чтение");
        }

        return aspects;
    }
}
