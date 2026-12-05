namespace KompasMcp.Domain.Geometry;

/// <summary>What was observed at the moment a solid feature's <c>Create()</c> answered false.</summary>
/// <remarks>WHY. A refusal that happens once in dozens of runs and cannot be reproduced afterwards is
/// unusable - the session is gone by the time it is investigated; this snapshot is written AT the
/// refusal, so the next one carries its own evidence.
/// INVARIANT: the SAME keys on every failure; an unread key carries a reason string, never <c>null</c>.
/// DOC: the reason comes from <c>KompasObject::ksReturnResult</c> / <c>ksStrResult</c> -
/// «Код ошибки в зависимости от типа документа: графического или документа-модели при выполнении
/// библиотечной программы»; a zero code is NAMED as "no code returned", never invented.
/// History: docs/decisions/adapter-features.md#create-false-snapshot</remarks>
public static class FeatureCreateFailure
{
    /// <summary>Key under which the snapshot travels inside an error's <c>details</c>.</summary>
    public const string DetailKey = "failure_snapshot";

    /// <summary>Everything the adapter read at the refusal. Nullable members are the ones a route could
    /// not answer; the reason travels next to the value in the snapshot, not in this record.</summary>
    public sealed record Observation(
        string Operation,
        int DirectionType,
        string EndCondition,
        double? DepthMm,
        double? DraftMm,
        string? TargetBodyRef,
        string? SketchPlane,
        int? FeatureCount,
        int? BodyCount,
        string? SketchState,
        string? SketchStateUnavailable,
        int? SketchProfileEntities,
        double? SketchProfileAreaMm2,
        string? SketchProfileAreaUnavailable,
        int? KompasResultCode,
        string? KompasResultText,
        string? KompasResultUnavailable,
        double SessionSeconds,
        int OperationOrdinal,
        int CreateFalseCount);

    /// <summary>The snapshot as the <c>details</c> dictionary of a refusal.</summary>
    public static Dictionary<string, object?> Snapshot(Observation observation) =>
        new(StringComparer.Ordinal)
        {
            ["operation"] = observation.Operation,
            // The three parameters below are the ones the adapter just WROTE into the definition; they are
            // reported as sent, not as read back - the definition of a feature that was never created has
            // no read-back route, and "what we asked for" and "what the model stored" are different claims.
            ["direction_type"] = observation.DirectionType,
            ["end_condition"] = observation.EndCondition,
            ["depth_mm"] = Number(observation.DepthMm, "не задано: режим без глубины"),
            ["draft_mm"] = Number(observation.DraftMm, "не задано: без уклона"),
            ["target_body_ref"] = Text(observation.TargetBodyRef, "не задано: тело не выбиралось"),
            ["sketch_plane"] = Text(observation.SketchPlane, "не прочитана: плоскость эскиза неизвестна"),
            ["feature_count"] = Number(observation.FeatureCount, "не прочитано: коллекция признаков не ответила"),
            ["body_count"] = Number(observation.BodyCount, "не прочитано: коллекция тел не ответила"),
            ["sketch_state"] = Text(
                observation.SketchState,
                observation.SketchStateUnavailable ?? "не прочитано: причина не названа"),
            ["sketch_profile_entities"] = Number(
                observation.SketchProfileEntities,
                "не прочитано: адаптер не рисовал этот эскиз"),
            ["sketch_profile_area_mm2"] = Number(
                observation.SketchProfileAreaMm2,
                observation.SketchProfileAreaUnavailable ?? "не прочитано: причина не названа"),
            // The documented reason route: the KOMPAS result code and its message, read right after the
            // refused Create(). A zero code is NOT a missing value - it is the fact "KOMPAS returned no
            // code", named as such; only an unreadable route becomes a reason string.
            ["kompas_result_code"] = Code(observation.KompasResultCode, observation.KompasResultUnavailable),
            ["kompas_result_text"] = ResultText(
                observation.KompasResultCode,
                observation.KompasResultText,
                observation.KompasResultUnavailable),
            // Session age and the ordinal of this operation are the two numbers that separate "this
            // configuration is refused" from "this session has gone stale": the same call at ordinal 5 of
            // a fresh session and at ordinal 400 of a long one is the discriminating comparison.
            ["session_seconds"] = observation.SessionSeconds,
            ["operation_ordinal"] = observation.OperationOrdinal,
            ["create_false_count"] = observation.CreateFalseCount,
        };

    /// <summary>What the two documented error routes answered at a refusal, or <c>null</c> on a refusal
    /// that was not a refused COM call.</summary>
    /// <remarks>INVARIANT: a route that could not answer carries its own reason string, never a zero; a
    /// zero code is the fact "KOMPAS returned no code" and is published as that number.
    /// History: docs/decisions/adapter-features.md#hole-failure-snapshot</remarks>
    public sealed record KompasReads(
        int? ResultCode,
        string? ResultText,
        string? ResultUnavailable,
        int? ErrorCode,
        string? ErrorDescription,
        bool? ErrorIs3D,
        string? ErrorUnavailable);

    /// <summary>What was read at a native hole's refusal: its call parameters, which the extrusion's
    /// record has no fields for. The <c>Operation</c> says which half answered - <c>create</c> or
    /// <c>update</c>.</summary>
    /// <remarks>WHY A SECOND SHAPE. A hole has its own parameters (mode, six mode fields, offsets, support
    /// face) and no sketch; the extrusion's keys would report values this call never asks about as "not
    /// read", blaming a route that was not used. INVARIANT: the SAME keys on every hole refusal, an unread
    /// one carrying a reason string.
    /// History: docs/decisions/adapter-features.md#hole-failure-snapshot</remarks>
    public sealed record HoleObservation(
        string Operation,
        string Mode,
        double? DiameterMm,
        double? DepthMm,
        double? CounterboreDiameterMm,
        double? CounterboreDepthMm,
        double? CountersinkDiameterMm,
        double? CountersinkAngleDeg,
        double? ConicAngleDeg,
        double? OffsetXMm,
        double? OffsetYMm,
        string? BaseFaceRef,
        string? HoleTypeRead,
        int? ObjectError,
        KompasReads? Kompas,
        string? KompasUnread,
        double SessionSeconds,
        int OperationOrdinal);

    /// <summary>The hole refusal's snapshot: the call as it was sent, the two documented error routes and
    /// the two session numbers that separate "this input is refused" from "this session has gone stale".</summary>
    /// <remarks><c>Kompas</c> is <c>null</c> where the refusal is not a refused COM call (a feature error, a
    /// measured zero effect, a bridge that did not build); <c>KompasUnread</c> then names why the routes were
    /// not read, and every route key carries that reason instead of an invented value.
    /// History: docs/decisions/adapter-features.md#hole-failure-snapshot</remarks>
    public static Dictionary<string, object?> HoleSnapshot(HoleObservation observation) =>
        new(StringComparer.Ordinal)
        {
            ["operation"] = observation.Operation,
            ["mode"] = observation.Mode,
            ["diameter_mm"] = Number(observation.DiameterMm, "не задано: диаметр не передавался"),
            ["depth_mm"] = Number(observation.DepthMm, "не задано: режим без глубины"),
            ["counterbore_diameter_mm"] = Number(
                observation.CounterboreDiameterMm, "не задано: режим без цековки"),
            ["counterbore_depth_mm"] = Number(
                observation.CounterboreDepthMm, "не задано: режим без цековки"),
            ["countersink_diameter_mm"] = Number(
                observation.CountersinkDiameterMm, "не задано: режим без зенковки"),
            ["countersink_angle_deg"] = Number(
                observation.CountersinkAngleDeg, "не задано: режим без зенковки"),
            ["conic_angle_deg"] = Number(observation.ConicAngleDeg, "не задано: режим без конуса"),
            ["offset_x_mm"] = Number(observation.OffsetXMm, "не задано: смещение не передавалось"),
            ["offset_y_mm"] = Number(observation.OffsetYMm, "не задано: смещение не передавалось"),
            ["base_face_ref"] = Text(observation.BaseFaceRef, "не задано: опорная грань не передавалась"),
            ["hole_type_read"] = Text(
                observation.HoleTypeRead, "не прочитано: режим признака не читался"),
            ["object_error"] = Number(
                observation.ObjectError, "не прочитано: состояние признака не читалось"),
            ["kompas_result_code"] = observation.Kompas is null
                ? Unread(observation)
                : Code(observation.Kompas.ResultCode, observation.Kompas.ResultUnavailable),
            ["kompas_result_text"] = observation.Kompas is null
                ? Unread(observation)
                : ResultText(
                    observation.Kompas.ResultCode,
                    observation.Kompas.ResultText,
                    observation.Kompas.ResultUnavailable),
            ["kompas_error_code"] = observation.Kompas is null
                ? Unread(observation)
                : ErrorCode(observation.Kompas),
            ["kompas_error_description"] = observation.Kompas is null
                ? Unread(observation)
                : ErrorDescription(observation.Kompas),
            ["kompas_error_is_3d"] = observation.Kompas is null
                ? Unread(observation)
                : ErrorIs3D(observation.Kompas),
            ["session_seconds"] = observation.SessionSeconds,
            ["operation_ordinal"] = observation.OperationOrdinal,
        };

    /// <summary>The reason the error routes were not read at all on this refusal.</summary>
    private static object Unread(HoleObservation observation) =>
        observation.KompasUnread ?? "не читалось: причина не названа";

    private const string DefaultReason = "не прочитано: причина не названа";

    /// <summary>The library-program code: a measured zero is the fact "no code", never a missing value.</summary>
    private static object Code(int? code, string? unavailable) =>
        code.HasValue ? code.Value : unavailable ?? DefaultReason;

    /// <summary>The library-program message, with a zero code named as what it is.
    /// INVARIANT: a code of zero is reported as "no code returned", never as an empty text and never as an
    /// invented cause; an unread route carries the route's own reason.</summary>
    private static object ResultText(int? code, string? text, string? unavailable)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (code == 0)
        {
            return "КОМПАС кода ошибки не вернул — текста нет";
        }

        if (code.HasValue)
        {
            return "код ошибки прочитан, строка сообщения пуста";
        }

        return unavailable ?? DefaultReason;
    }

    private static object ErrorCode(KompasReads reads) =>
        reads.ErrorCode.HasValue ? reads.ErrorCode.Value : reads.ErrorUnavailable ?? DefaultReason;

    private static object ErrorDescription(KompasReads reads) =>
        reads.ErrorDescription is { Length: > 0 } named
            ? named
            : reads.ErrorUnavailable is null
                ? DescriptionCleared
                : "не прочитано: " + reads.ErrorUnavailable;

    private static object ErrorIs3D(KompasReads reads) =>
        reads.ErrorIs3D.HasValue ? reads.ErrorIs3D.Value : reads.ErrorUnavailable ?? DefaultReason;

    private const string DescriptionCleared =
        "пусто: чтение ksStrResult уже сбросило тот же сбой (маршруты читают одно хранилище)";

    /// <summary>The value as measured. INVARIANT: no rounding — a diagnostic figure that was rounded in
    /// the instrument cannot be compared with the same figure published unrounded elsewhere.</summary>
    private static object Number(double? value, string unavailable) =>
        value.HasValue ? value.Value : unavailable;

    private static object Number(int? value, string unavailable) =>
        value.HasValue ? value.Value : unavailable;

    private static object Text(string? value, string unavailable) =>
        string.IsNullOrWhiteSpace(value) ? unavailable : value;
}
