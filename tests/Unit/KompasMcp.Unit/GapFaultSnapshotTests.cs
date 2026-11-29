using KompasMcp.Domain.Interference;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The snapshot a failed <c>IMeasurement3D.Calculate()</c> must carry.</summary>
/// <remarks>WHY IT IS TESTED WITHOUT KOMPAS. The fault does not reproduce on a saved model, so the one
/// part that must not fail silently is its SHAPE: the same keys every time, an unread count named
/// instead of zero, and no refusal of this class built without the snapshot. The reads themselves need
/// a live session and are covered by the probe.
/// History: docs/decisions/tests.md#gap-fault-snapshot</remarks>
public class GapFaultSnapshotTests
{
    private static GapFaultSnapshot.Observation Measured() => new(
        Hresult: unchecked((int)0x80010105),
        ExceptionType: "COMException",
        ExceptionMessage: "The server threw an exception. (0x80010105 (RPC_E_SERVERFAULT))",
        Object1: new GapFaultSnapshot.Side("component:11111111111111111111111111111111", null, 57, 76),
        Object2: new GapFaultSnapshot.Side("component:22222222222222222222222222222222", 3, 1, 1687),
        Route: "api7:IKompasDocument3D.TopPart → IPart7.Measurement3D → Calculate",
        GapOrdinal: 4,
        Revision: 7);

    private static GapFaultSnapshot.Observation NothingRead() => new(
        Hresult: unchecked((int)0x80004005),
        ExceptionType: null,
        ExceptionMessage: null,
        Object1: new GapFaultSnapshot.Side("component:33333333333333333333333333333333", null, null, null),
        Object2: new GapFaultSnapshot.Side("component:44444444444444444444444444444444", 0, null, null),
        Route: "api7:IKompasDocument3D.TopPart → IPart7.Measurement3D → Calculate",
        GapOrdinal: 1,
        Revision: 2);

    [Fact]
    public void SameKeysOnEveryRefusal()
    {
        // INVARIANT: an absent key is indistinguishable from "we forgot to fill it", which is the loss
        // this snapshot exists to end.
        var full = GapFaultSnapshot.Snapshot(Measured());
        var bare = GapFaultSnapshot.Snapshot(NothingRead());

        Assert.Equal(full.Keys.OrderBy(k => k), bare.Keys.OrderBy(k => k));
        foreach (var required in new[]
                 {
                     "hresult", "object1", "object2", "route", "gap_ordinal", "revision",
                 })
        {
            Assert.Contains(required, full.Keys);
        }
    }

    [Fact]
    public void BothSidesCarryTheReferenceTheCountsAndTheFace()
    {
        var snapshot = GapFaultSnapshot.Snapshot(Measured());
        var first = Assert.IsType<Dictionary<string, object?>>(snapshot["object1"]);
        var second = Assert.IsType<Dictionary<string, object?>>(snapshot["object2"]);

        Assert.Equal("component:11111111111111111111111111111111", first["component_ref"]);
        Assert.Equal(57, Assert.IsType<int>(first["body_count"]));
        Assert.Equal(76, Assert.IsType<int>(first["face_count"]));
        Assert.Contains("целиком", Assert.IsType<string>(first["face_index"]));

        Assert.Equal("component:22222222222222222222222222222222", second["component_ref"]);
        Assert.Equal(3, Assert.IsType<int>(second["face_index"]));
        Assert.Equal(1, Assert.IsType<int>(second["body_count"]));
        Assert.Equal(1687, Assert.IsType<int>(second["face_count"]));
    }

    [Fact]
    public void HresultIsPublishedAsTheCodeAndAsTheHexTheClientLogShows()
    {
        // MEASURED: the client log names this failure `0x80010105 (RPC_E_SERVERFAULT)`, so both
        // spellings travel and neither has to be converted by hand.
        var snapshot = GapFaultSnapshot.Snapshot(Measured());
        Assert.Equal(unchecked((int)0x80010105), Assert.IsType<int>(snapshot["hresult"]));
        Assert.Equal("0x80010105", snapshot["hresult_hex"]);
    }

    [Fact]
    public void UnreadCountsAreNamed_NotZero()
    {
        var snapshot = GapFaultSnapshot.Snapshot(NothingRead());
        var second = Assert.IsType<Dictionary<string, object?>>(snapshot["object2"]);
        Assert.Contains("не прочитано", Assert.IsType<string>(second["body_count"]));
        Assert.Contains("не прочитано", Assert.IsType<string>(second["face_count"]));
    }

    [Fact]
    public void UnnamedExceptionIsGivenAReasonInsteadOfAnEmptyText()
    {
        var snapshot = GapFaultSnapshot.Snapshot(NothingRead());
        Assert.Contains("не прочитано", Assert.IsType<string>(snapshot["exception_type"]));
        Assert.Contains("не прочитано", Assert.IsType<string>(snapshot["exception_message"]));
    }

    [Fact]
    public void TheOrdinalAndTheRevisionAreTheOnesObserved()
    {
        var snapshot = GapFaultSnapshot.Snapshot(Measured());
        Assert.Equal(4, Assert.IsType<int>(snapshot["gap_ordinal"]));
        Assert.Equal(7L, Assert.IsType<long>(snapshot["revision"]));
    }

    // ── the negative control ──
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KompasMcp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("KompasMcp.sln не найден выше " + AppContext.BaseDirectory);
    }

    [Fact]
    public void CalculateRefusalWithoutSnapshotIsForbidden()
    {
        // INVARIANT: the Calculate catch clause builds its refusal through GapCalculateFault, which
        // always carries details.failure_snapshot (AGENTS.md, «Отказ ядра КОМПАС - класс»). The guard
        // reads the SOURCE, so it sees the form and not the meaning — but the form here IS the rule:
        // a bare `throw new KompasContractException(...)` in that clause is the defect class itself.
        var path = Path.Combine(RepoRoot(), "src", "KompasMcp.Api5Adapter", "Api5Session.Interference.cs");
        var text = File.ReadAllText(path);

        var calculate = text.IndexOf("measureResult = measurement.Calculate();", StringComparison.Ordinal);
        Assert.True(calculate >= 0, "в маршруте зазора не найден вызов Calculate()");

        var handler = text.IndexOf(
            "catch (Exception ex) when (ex is COMException or InvalidCastException)",
            calculate, StringComparison.Ordinal);
        Assert.True(handler > calculate, "у Calculate() нет перехвата COM-исключения");

        // The clause ends at its own closing brace, so the NEXT refusal (ksMResUnknown) is not part of
        // the window and cannot mask a bare throw here.
        var close = text.IndexOf("\n            }", handler, StringComparison.Ordinal);
        Assert.True(close > handler, "не найден конец перехвата Calculate()");
        var clause = text.Substring(handler, close - handler);
        Assert.Contains("GapCalculateFault(", clause);
        Assert.DoesNotContain("throw new KompasContractException(", clause);
    }

    [Fact]
    public void TheSameClassFaultCannotBeRetriedForever()
    {
        // INVARIANT: the policy of this class is ONE bounded repeat (`same_operation_id`), never
        // `never` — a COM fault on a read leaves the model untouched, and the research found that the
        // old policy forbade the only cure such a fault has.
        var path = Path.Combine(RepoRoot(), "src", "KompasMcp.Api5Adapter", "Api5Session.Interference.cs");
        var text = File.ReadAllText(path);

        var factory = text.IndexOf("private static KompasContractException GapCalculateFault(", StringComparison.Ordinal);
        Assert.True(factory >= 0, "GapCalculateFault не найден");
        var body = text.Substring(factory, Math.Min(1200, text.Length - factory));
        Assert.Contains("RetryPolicy.SameOperationId", body);
        Assert.DoesNotContain("RetryPolicy.Never", body);
    }
}
