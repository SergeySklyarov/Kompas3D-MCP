using System.Text.Json.Nodes;
using KompasMcp.Contracts.Schema;

namespace KompasMcp.Host.Catalog;

/// <summary>The published answer schema of a tool: the envelope every tool returns, plus the payload fields
/// the operation is known to answer with.</summary>
/// <remarks>INVARIANT: the envelope is described at full depth because every tool returns exactly it, so a
/// client validates ONE shape instead of 134; `result` stays OPEN (`additionalProperties: true`) because its
/// composition belongs to the operation and depends on the branch taken — a closed payload would reject a
/// correct answer. `required` names the envelope fields only: they are serialised in every answer, nulls
/// included. Descriptions are one line each: this document travels to the client in EVERY `tools/list`.
/// History: docs/decisions/contracts.md#output-schema-depth</remarks>
public static class OutputSchemas
{
    private static readonly string[] EnvelopeFields =
    {
        "contract_version", "operation_id", "status", "application_id", "document_id",
        "revision_before", "revision_after", "result", "verification", "warnings", "artifacts", "error",
    };

    /// <summary>The answer schema of one catalog entry.</summary>
    public static JsonObject For(ToolDefinition tool) => For(tool.Name, tool.Title);

    /// <summary>The answer schema of a tool named outside the catalog (the three catalog tools).</summary>
    public static JsonObject For(string name, string title) => Sch.Obj(
        "Ответ " + title,
        EnvelopeFields,
        Sch.Props(
            ("contract_version", Sch.Str("Версия контракта ответа.")),
            ("operation_id", Sch.Nullable(Sch.Str(
                "Идентификатор мутации; у чтения — null. Повтор с ним возвращает записанный исход."))),
            ("status", Sch.Enum(
                "Исход вызова: succeeded — выполнена, failed — отказ, queued и running — ещё идёт, "
                + "cancelled — отменена, outcome_unknown — исход не наблюдён.",
                "queued", "running", "succeeded", "failed", "cancelled", "outcome_unknown")),
            ("application_id", Sch.Nullable(Sch.Str("UUID экземпляра КОМПАС."))),
            ("document_id", Sch.Nullable(Sch.Str("UUID документа."))),
            ("revision_before", Sch.Nullable(Sch.Int("Ревизия до операции; null — документ не менялся."))),
            ("revision_after", Sch.Nullable(Sch.Int("Ревизия после операции; null — документ не менялся."))),
            ("result", Result(name)),
            ("verification", Sch.Described(Verification(), "Что проверено, а что нет.")),
            ("warnings", Sch.Arr(Sch.Str("Предупреждение, которое клиент обязан учесть."),
                "Предупреждения ответа.")),
            ("artifacts", Sch.Arr(Artifact(), "Файлы, созданные вызовом.")),
            ("error", Sch.Described(Error(), "Структурный отказ; null — отказа не было."))));

    /// <summary>Payload fields whose answer is never null and whose schema therefore omits null.</summary>
    /// <remarks>INVARIANT: a field is named here only when every answer carries the declared JSON type;
    /// a schema that allows null would let a client accept null as "not read".
    /// History: docs/decisions/drawings.md#geometry-overlaps-empty</remarks>
    private static readonly HashSet<(string Tool, string Field)> NonNullPayloadFields = new()
    {
        ("kompas_add_dimension", "geometry_overlaps"),
        ("kompas_check_text_overlap", "geometry_overlaps"),
    };

    /// <summary>The payload of one operation: open, with the field names its answers were measured with.
    /// </summary>
    /// <remarks>MEASURED: a field's type is named only when the same JSON type was observed for it; null is
    /// allowed unless <see cref="NonNullPayloadFields"/> says the answer never returns it. A field the run
    /// never took is absent from <c>properties</c> and still legal — the payload is open on purpose.
    /// History: docs/decisions/contracts.md#output-schema-depth</remarks>
    private static JsonObject Result(string name)
    {
        var properties = new JsonObject();
        foreach (var (field, type) in OutputResultFields.Of(name))
        {
            properties[field] = type.Length > 0
                ? new JsonObject
                {
                    ["type"] = NonNullPayloadFields.Contains((name, field))
                        ? new JsonArray(JsonValue.Create(type))
                        : new JsonArray(JsonValue.Create(type), JsonValue.Create("null")),
                }
                : new JsonObject();
        }

        return new JsonObject
        {
            ["description"] = "Нагрузка операции " + name + ": состав задаёт операция, ни одно поле не "
                + "обязательно.",
            ["properties"] = properties,
            ["additionalProperties"] = true,
        };
    }

    /// <summary>What the answer actually verified and what it did not.</summary>
    private static JsonObject Verification() => Sch.Nullable(Sch.Obj(
        "Что проверено",
        new[] { "level", "checks", "unverified_aspects" },
        Sch.Props(
            ("level", Sch.Enum(
                "Уровень проверки: от none до geometry_roundtrip_checked.",
                "none", "argument_validated", "call_returned", "file_created", "syntax_checked",
                "structure_checked", "geometry_checked", "geometry_roundtrip_checked")),
            ("checks", Sch.Arr(Check(), "Именованные проверки ответа.")),
            ("unverified_aspects", Sch.Arr(Sch.Str("Аспект, который уровнем не покрыт."),
                "Что этим ответом не проверено.")))));

    /// <summary>One named check: the name is the contract, the strings are measurements.</summary>
    /// <remarks>No per-field description: the fields of one check are self-explaining, and every byte of
    /// this document is paid by the client in each session.
    /// History: docs/decisions/contracts.md#output-schema-depth</remarks>
    private static JsonObject Check() => Sch.Obj(
        "Одна проверка",
        new[] { "name", "passed", "observed", "expected" },
        Sch.Props(
            ("name", Sch.Str(
                "Имя проверки: одно свойство модели во всех инструментах — одно имя (набор тел — "
                + "body_set_outcome).")),
            ("passed", Sch.Bool()),
            ("observed", Sch.Nullable(Sch.Str())),
            ("expected", Sch.Nullable(Sch.Str()))));

    /// <summary>A file the call produced.</summary>
    private static JsonObject Artifact() => Sch.Obj(
        "Файл, созданный вызовом",
        new[]
        {
            "id", "relative_path", "absolute_path", "media_type", "byte_length", "sha256",
            "created_at_utc", "operation_id", "source_revision", "provenance",
        },
        Sch.Props(
            ("id", Sch.Str()),
            ("relative_path", Sch.Str()),
            ("absolute_path", Sch.Str()),
            ("media_type", Sch.Str()),
            ("byte_length", Sch.Int()),
            ("sha256", Sch.Str()),
            ("created_at_utc", Sch.Str()),
            ("operation_id", Sch.Nullable(Sch.Str())),
            ("source_revision", Sch.Nullable(Sch.Int())),
            ("provenance", Sch.Str())));

    /// <summary>The structured refusal.</summary>
    private static JsonObject Error() => Sch.Nullable(Sch.Obj(
        "Отказ",
        new[] { "code", "message", "retry_policy", "hresult", "partial_effects", "details" },
        Sch.Props(
            ("code", Sch.Str("Код отказа.")),
            ("message", Sch.Str()),
            ("retry_policy", Sch.Enum(
                "Что делать с повтором.",
                "never", "same_operation_id", "reacquire_context", "after_reconciliation")),
            ("hresult", Sch.Nullable(Sch.Int())),
            ("partial_effects", Sch.Bool()),
            ("details", Sch.Nullable(Sch.Map(new JsonObject()))))));
}
