using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The snapshot a refused <c>kompas_hole</c> creation or parameter edit carries.</summary>
/// <remarks>WHY IT IS TESTED WITHOUT KOMPAS. The refusal that motivated it happens once in dozens of runs,
/// so the part that must not fail silently is its SHAPE: the same keys on a create and on an edit, an
/// unread value named instead of dropped, and no refusal of this family built without a snapshot. The
/// reads themselves need a live session and are covered by the acceptance rows.
/// History: docs/decisions/tests.md#hole-failure-snapshot</remarks>
public class HoleFailureSnapshotTests
{
    private static FeatureCreateFailure.KompasReads Measured() => new(
        ResultCode: 54,
        ResultText: "Невозможно выполнить операцию",
        ResultUnavailable: null,
        ErrorCode: 54,
        ErrorDescription: null,
        ErrorIs3D: true,
        ErrorUnavailable: null);

    private static FeatureCreateFailure.HoleObservation Created() => new(
        Operation: "create",
        Mode: "through_counterbore",
        DiameterMm: 9.0,
        DepthMm: null,
        CounterboreDiameterMm: 15.0,
        CounterboreDepthMm: 6.5,
        CountersinkDiameterMm: null,
        CountersinkAngleDeg: null,
        ConicAngleDeg: null,
        OffsetXMm: 25.0,
        OffsetYMm: 15.0,
        BaseFaceRef: "face:6d0c6c0c6c0c6c0c6c0c6c0c6c0c6c0c",
        HoleTypeRead: null,
        ObjectError: null,
        Kompas: Measured(),
        KompasUnread: null,
        SessionSeconds: 930.5,
        OperationOrdinal: 12);

    private static FeatureCreateFailure.HoleObservation Edited() => Created() with
    {
        Operation = "update",
        Mode = "blind_flat",
        DepthMm = 6.0,
        CounterboreDiameterMm = null,
        CounterboreDepthMm = null,
        OffsetXMm = null,
        OffsetYMm = null,
        BaseFaceRef = null,
        HoleTypeRead = "ksHTBase",
        ObjectError = 32,
    };

    private static FeatureCreateFailure.HoleObservation NothingRead() => new(
        Operation: "create",
        Mode: "blind_flat",
        DiameterMm: 6.0,
        DepthMm: 8.0,
        CounterboreDiameterMm: null,
        CounterboreDepthMm: null,
        CountersinkDiameterMm: null,
        CountersinkAngleDeg: null,
        ConicAngleDeg: null,
        OffsetXMm: null,
        OffsetYMm: null,
        BaseFaceRef: null,
        HoleTypeRead: null,
        ObjectError: null,
        Kompas: null,
        KompasUnread: "не читалось: отказ до вызова КОМПАС",
        SessionSeconds: 1.0,
        OperationOrdinal: 1);

    [Fact]
    public void SameKeysOnEveryRefusal_CreateAndEdit()
    {
        // INVARIANT: an absent key is indistinguishable from "we forgot to fill it", which is the loss this
        // snapshot exists to end. The two observations differ in every parameter the two halves carry.
        var create = FeatureCreateFailure.HoleSnapshot(Created());
        var edit = FeatureCreateFailure.HoleSnapshot(Edited());
        var bare = FeatureCreateFailure.HoleSnapshot(NothingRead());

        Assert.Equal(create.Keys.OrderBy(k => k), edit.Keys.OrderBy(k => k));
        Assert.Equal(create.Keys.OrderBy(k => k), bare.Keys.OrderBy(k => k));
    }

    [Fact]
    public void TheSnapshotIsTheAssembledSet_NotTheRawObservation()
    {
        // The raw record carries five members that are NOT keys (Kompas, KompasUnread, the unavailable
        // reasons); passing it into details instead of assembling it is the defect this test keeps caught.
        var keys = FeatureCreateFailure.HoleSnapshot(Created()).Keys.OrderBy(k => k).ToArray();
        Assert.Equal(
            new[]
            {
                "base_face_ref", "conic_angle_deg", "counterbore_depth_mm", "counterbore_diameter_mm",
                "countersink_angle_deg", "countersink_diameter_mm", "depth_mm", "diameter_mm",
                "hole_type_read", "kompas_error_code", "kompas_error_description", "kompas_error_is_3d",
                "kompas_result_code", "kompas_result_text", "mode", "object_error", "offset_x_mm",
                "offset_y_mm", "operation", "operation_ordinal", "session_seconds",
            },
            keys);
    }

    [Fact]
    public void CreationCarriesTheCallAsItWasSent()
    {
        var snapshot = FeatureCreateFailure.HoleSnapshot(Created());

        Assert.Equal("create", snapshot["operation"]);
        Assert.Equal("through_counterbore", snapshot["mode"]);
        Assert.Equal(9.0, snapshot["diameter_mm"]);
        Assert.Equal(15.0, snapshot["counterbore_diameter_mm"]);
        Assert.Equal(6.5, snapshot["counterbore_depth_mm"]);
        Assert.Equal(25.0, snapshot["offset_x_mm"]);
        Assert.Equal(15.0, snapshot["offset_y_mm"]);
        Assert.Equal("face:6d0c6c0c6c0c6c0c6c0c6c0c6c0c6c0c", snapshot["base_face_ref"]);
        // A through mode has no depth of its own: "not specified" is a different claim from "not read".
        Assert.Contains("не задано", Assert.IsType<string>(snapshot["depth_mm"]));
    }

    [Fact]
    public void EditCarriesItsOwnParameters_AndNamesWhatAnEditHasNot()
    {
        var snapshot = FeatureCreateFailure.HoleSnapshot(Edited());

        Assert.Equal("update", snapshot["operation"]);
        Assert.Equal("blind_flat", snapshot["mode"]);
        Assert.Equal(6.0, snapshot["depth_mm"]);
        Assert.Equal("ksHTBase", snapshot["hole_type_read"]);
        Assert.Equal(32, snapshot["object_error"]);
        // The support face and the offsets do not exist on an edit: wording them as unread values would
        // blame a route the call never uses.
        Assert.Contains("не задано", Assert.IsType<string>(snapshot["base_face_ref"]));
        Assert.Contains("не задано", Assert.IsType<string>(snapshot["offset_x_mm"]));
        Assert.Contains("не задано", Assert.IsType<string>(snapshot["offset_y_mm"]));
        Assert.Contains("не задано", Assert.IsType<string>(snapshot["counterbore_diameter_mm"]));
    }

    [Fact]
    public void BothDocumentedRoutesSurvive()
    {
        var snapshot = FeatureCreateFailure.HoleSnapshot(Created());

        Assert.Equal(54, snapshot["kompas_result_code"]);
        Assert.Equal("Невозможно выполнить операцию", snapshot["kompas_result_text"]);
        Assert.Equal(54, snapshot["kompas_error_code"]);
        Assert.True(Assert.IsType<bool>(snapshot["kompas_error_is_3d"]));
        Assert.Contains("сбросило", Assert.IsType<string>(snapshot["kompas_error_description"]));
    }

    [Fact]
    public void ZeroResultCodeIsAFact_NotAMissingValue()
    {
        // DOC: ksReturnResult returns 0 when KOMPAS recorded no error. Publishing a reason string for a
        // measured zero would merge "no code" with "could not read", the conflation this snapshot ends.
        var snapshot = FeatureCreateFailure.HoleSnapshot(Created() with
        {
            Kompas = Measured() with { ResultCode = 0, ResultText = null },
        });
        Assert.Equal(0, snapshot["kompas_result_code"]);
        Assert.Contains("кода ошибки не вернул", Assert.IsType<string>(snapshot["kompas_result_text"]));
    }

    [Fact]
    public void UnreadRoutesAreNamedWithTheRefusalsOwnReason()
    {
        // A refusal that is not a refused COM call (a feature error, a zero effect, a bridge that did not
        // build) must say WHICH of the routes was not read, not attach the session's last error to it.
        var snapshot = FeatureCreateFailure.HoleSnapshot(NothingRead());

        foreach (var route in new[]
                 {
                     "kompas_result_code", "kompas_result_text", "kompas_error_code",
                     "kompas_error_description", "kompas_error_is_3d",
                 })
        {
            Assert.Equal("не читалось: отказ до вызова КОМПАС", snapshot[route]);
        }
    }

    [Fact]
    public void UnreadValueIsNamed_NotDroppedAndNotZero()
    {
        var snapshot = FeatureCreateFailure.HoleSnapshot(NothingRead());

        // "object_error = 0" and "the state was not read" are different claims.
        Assert.Contains("не прочитано", Assert.IsType<string>(snapshot["object_error"]));
        Assert.Contains("не прочитано", Assert.IsType<string>(snapshot["hole_type_read"]));
        Assert.Equal(1.0, snapshot["session_seconds"]);
        Assert.Equal(1, snapshot["operation_ordinal"]);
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

    private static string AdapterSource(string file) =>
        File.ReadAllText(Path.Combine(RepoRoot(), "src", "KompasMcp.Api5Adapter", file));

    private static int Count(string source, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void EveryGeometryFailedHoleRefusalIsWiredToTheSnapshot()
    {
        // FORM guard: the source is read, so it sees the wiring and not the meaning. The hole family refuses
        // with GEOMETRY_FAILED in five places (transfer, Create()=false, feature error, write refused, edit
        // feature error), the zero-effect branch refuses with its own code, and the placement branch lives in
        // the edge file beside the shell's refusal, which is another family. A NEW branch without the
        // builder changes these counts and fails here.
        var hole = AdapterSource("Api5Session.Hole.cs");
        var edge = AdapterSource("Api5Session.EdgePlacement.cs");

        Assert.Equal(5, Count(hole, "ErrorCodes.GeometryFailed"));
        Assert.Equal(5, Count(hole, "HoleCreateFailureSnapshot("));
        Assert.Equal(3, Count(hole, "HoleEditFailureSnapshot("));
        Assert.Equal(2, Count(edge, "ErrorCodes.GeometryFailed"));
        Assert.Equal(1, Count(edge, "HoleCreateFailureSnapshot("));
    }
}
