namespace KompasMcp.Domain.Interference;

/// <summary>What was measured at the moment <c>IMeasurement3D.Calculate()</c> threw.</summary>
/// <remarks>WHY. A COM fault on the gap lives in one client session and does not reproduce on the saved
/// model, so the session is gone by the time it is investigated; the snapshot is written AT the refusal.
/// INVARIANT: the same keys on every refusal, and an unread value carries a reason string, never null.
/// AGENTS.md ("Отказ ядра КОМПАС - класс") makes a refusal of this class WITHOUT the snapshot a product
/// defect, however rare.
/// History: docs/decisions/assembly.md#gap-com-fault</remarks>
public static class GapFaultSnapshot
{
    /// <summary>Key under which the snapshot travels inside an error's <c>details</c>.</summary>
    public const string DetailKey = "failure_snapshot";

    /// <summary>One side of the measurement: the component, the face it measured (or null for the whole
    /// component) and the two counts that make the pair comparable with the reproducing snapshot.</summary>
    public sealed record Side(string ComponentRef, int? FaceIndex, int? BodyCount, int? FaceCount);

    /// <summary>Everything the adapter read before the failed call. <c>Hresult</c> is the COM failure
    /// code, so it is never "unread": it is the fact the refusal is about.</summary>
    public sealed record Observation(
        int Hresult,
        string? ExceptionType,
        string? ExceptionMessage,
        Side Object1,
        Side Object2,
        string Route,
        int GapOrdinal,
        long Revision);

    /// <summary>The snapshot as the <c>details</c> dictionary of a refusal.</summary>
    public static Dictionary<string, object?> Snapshot(Observation observation) =>
        new(StringComparer.Ordinal)
        {
            ["hresult"] = observation.Hresult,
            // The client's own log names this failure in hex (`0x80010105`), so the same number is
            // published in both spellings rather than left to be converted by hand.
            ["hresult_hex"] = $"0x{observation.Hresult:X8}",
            ["exception_type"] = Text(observation.ExceptionType, "не прочитано: тип исключения не назван"),
            ["exception_message"] = Text(observation.ExceptionMessage, "не прочитано: сообщение пусто"),
            ["object1"] = SideSnapshot(observation.Object1),
            ["object2"] = SideSnapshot(observation.Object2),
            ["route"] = observation.Route,
            // The ordinal separates "this pair is refused" from "this session has gone stale": the same
            // call at ordinal 2 of a fresh session and at ordinal 40 of a long one is the comparison.
            ["gap_ordinal"] = observation.GapOrdinal,
            ["revision"] = observation.Revision,
        };

    /// <summary>One measured side with its own counts. An unread count is a reason string, not 0.</summary>
    private static Dictionary<string, object?> SideSnapshot(Side side) => new(StringComparer.Ordinal)
    {
        ["component_ref"] = side.ComponentRef,
        ["face_index"] = side.FaceIndex.HasValue
            ? side.FaceIndex.Value
            : "не задано: измерялся компонент целиком",
        ["body_count"] = Count(side.BodyCount, "не прочитано: ksPart.BodyCollection не ответил"),
        ["face_count"] = Count(side.FaceCount, "не прочитано: ksBody.FaceCollection не ответил"),
    };

    private static object Count(int? value, string unavailable) => value.HasValue ? value.Value : unavailable;

    private static object Text(string? value, string unavailable) =>
        string.IsNullOrWhiteSpace(value) ? unavailable : value;
}
