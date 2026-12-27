using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Part-operations research probe: point/table/derived arrays, full fillet,
/// variable-radius fillet and pipe element. Only documented routes are measured.</summary>
internal sealed partial class PartOpsProbe : IDisposable
{
    private const uint MassMmKg = 17;
    private const int PlaneXoy = 1;
    private const int SketchType = 5;
    private const int BossExtrusionType = 25;
    private const int CutExtrusionType = 26;

    private const double HoleRadius = 5;
    private const double PlateLength = 100;
    private const double PlateDepth = 60;
    private const double PlateThickness = 10;
    private const double HoleVolume = Math.PI * HoleRadius * HoleRadius * PlateThickness;
    private const double PlateVolume = PlateLength * PlateDepth * PlateThickness;

    private readonly string _outPath;
    private readonly JsonArray _rows = new();
    private readonly JsonObject _facts = new();
    private KompasObject? _app5;
    private IApplication? _app7;
    private ksDocument3D? _doc5;
    private IKompasDocument3D? _doc7;
    private string _work = "";

    public PartOpsProbe(string outPath)
    {
        _outPath = Path.GetFullPath(outPath);
        _work = Path.Combine(Path.GetDirectoryName(_outPath)!, "part-ops-fixture");
    }

    public int Run(string? only, bool keepOpen)
    {
        try
        {
            Launch();
            Directory.CreateDirectory(_work);
            if (only is null or "points")
            {
                PointsScenario();
                PointsSketchScenario();
                PointsBaseScenario(-30, 5, 0, "points.base", "исходный вырез не в начале координат");
                PointsBaseScenario(-30, 5, 5, "points.zplane", "точки вне плоскости эскиза выреза (Z=5)");
                PointsCoincidentScenario();
            }

            if (only is null or "table")
            {
                TableScenario();
                TableMeasurementsScenario();
            }

            if (only is null or "derived")
            {
                DerivedMeasurementsScenario();
                DerivedSameFileScenario();
            }

            if (only is null or "full-fillet")
            {
                FullFilletScenario();
                FullFilletWedgeScenario();
                FullFilletTangentGroupScenario();
                FullFilletInvalidScenario();
                FullFilletEditSupportScenario();
            }

            if (only is null or "variable-radius")
            {
                VariableRadiusScenario();
                VariableRadiusDirectionScenario();
                VariableRadiusSectionsScenario();
                VariableRadiusInvalidScenario();
            }

            if (only is null or "pipe")
            {
                PipeScenario();
                PipeTwinScenario();
            }

            if (only is null or "body-remove-refs")
            {
                RemoveBodyFusedReferencesScenario();
            }

            if (only is null or "body-remove")
            {
                RemoveBodyTwoBodiesScenario();
                RemoveBodySeveralScenario();
                RemoveBodyReadScenario();
                RemoveBodyEditScenario();
                RemoveBodyUndoScenario();
                RemoveBodyDependencyScenario();
                RemoveBodyBoundaryScenario();
                RemoveBodySupportEditScenario();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException
                                       or NotSupportedException)
        {
            Record("probe", "проба дошла до конца", Describe(ex), "FAIL");
        }

        Write();
        if (!keepOpen)
        {
            CloseCurrent();
        }

        return _rows.Any(row => row?["verdict"]?.GetValue<string>() == "FAIL") ? 1 : 0;
    }

    // ── environment ───────────────────────────────────────────────────────────────────────────

    private void Launch()
    {
        var type = Type.GetTypeFromProgID("KOMPAS.Application.5", throwOnError: false);
        if (type is null)
        {
            throw new InvalidOperationException("ProgID KOMPAS.Application.5 не зарегистрирован");
        }

        _app5 = Activator.CreateInstance(type) as KompasObject
            ?? throw new InvalidOperationException("KompasObject недостижим");
        _app5.Visible = false;
        _app7 = _app5.ksGetApplication7() as IApplication;
        string? version = null;
        try
        {
            version = _app7?.ApplicationName[true] as string;
        }
        catch (COMException)
        {
            version = null;
        }

        Fact("kompas", version ?? "unknown");
        Record("app", "экземпляр КОМПАС и IApplication получены",
            _app7 is null ? "IApplication = null" : $"{version ?? "unknown"}: KompasObject + IApplication",
            _app7 is null ? "FAIL" : "PASS");
    }

    private IPart7 NewDocument(bool isPart, bool visible = false)
    {
        CloseCurrent();
        _doc5 = _app5!.Document3D() as ksDocument3D
            ?? throw new InvalidOperationException("Document3D не дал ksDocument3D");
        if (!_doc5.Create(!visible, isPart))
        {
            throw new InvalidOperationException($"ksDocument3D.Create(visible={visible}, part={isPart}) вернул false");
        }

        return RefreshApi7();
    }

    private IPart7 RefreshApi7()
    {
        _doc7 = null;
        for (var attempt = 0; attempt < 20 && _doc7 is null; attempt++)
        {
            _doc7 = _app5!.TransferInterface(_doc5!, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument3D;
            if (_doc7 is null)
            {
                System.Threading.Thread.Sleep(100);
            }
        }

        if (_doc7 is null)
        {
            throw new InvalidOperationException("TransferInterface(документ → API7) не дал IKompasDocument3D");
        }

        return _doc7.TopPart as IPart7
            ?? throw new InvalidOperationException("IKompasDocument3D.TopPart не даёт IPart7");
    }

    private bool Reopen(string path)
    {
        CloseCurrent();
        _doc5 = _app5!.Document3D() as ksDocument3D;
        if (_doc5 is null || !_doc5.Open(path, false))
        {
            return false;
        }

        RefreshApi7();
        _doc5.RebuildDocument();
        System.Threading.Thread.Sleep(200);
        return true;
    }

    private void CloseCurrent()
    {
        try
        {
            _doc7?.Close(DocumentCloseOptions.kdDoNotSaveChanges);
        }
        catch (COMException)
        {
            // A document already gone is not a measurement.
        }

        _doc7 = null;
        _doc5 = null;
    }

    // ── common reading and conversion ─────────────────────────────────────────────────────────

    private IModelObject? ToModelObject(object? raw) => Transfer<IModelObject>(raw);

    private T? Transfer<T>(object? raw) where T : class
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is T typed)
        {
            return typed;
        }

        try
        {
            return _app5?.TransferInterface(raw, (int)ksAPITypeEnum.ksAPI7Dual, 0) as T;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static List<object> ArrayItems(object? value)
    {
        var items = new List<object>();
        if (value is null)
        {
            return items;
        }

        if (value is Array array)
        {
            foreach (var item in array)
            {
                if (item is not null)
                {
                    items.Add(item);
                }
            }

            return items;
        }

        items.Add(value);
        return items;
    }

    private JsonObject State(string label)
    {
        var part = _doc5?.GetPart(-1) as ksPart;
        var bodies = part?.BodyCollection() as ksBodyCollection;
        var count = bodies?.GetCount() ?? 0;
        double volume = 0;
        int faces = 0;
        double[]? gabarit = null;
        for (var index = 0; index < count; index++)
        {
            var body = bodies?.GetByIndex(index) as ksBody;
            if (body is null)
            {
                continue;
            }

            try
            {
                if (body.CalcMassInertiaProperties(MassMmKg) is ksMassInertiaParam properties)
                {
                    volume += properties.v;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or MissingMethodException)
            {
                // Volume stays unmeasured; the row says so.
            }

            if (body.FaceCollection() is ksFaceCollection bodyFaces)
            {
                faces += bodyFaces.GetCount();
            }

            try
            {
                if (body.GetGabarit(out var x1, out var y1, out var z1, out var x2, out var y2, out var z2))
                {
                    gabarit = Union(gabarit, [x1, y1, z1, x2, y2, z2]);
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // No gabarit is reported as null.
            }
        }

        var state = new JsonObject
        {
            ["label"] = label,
            ["bodies"] = count,
            ["faces"] = faces,
            ["volume_mm3"] = Math.Round(volume, 4),
            ["area_mm2"] = null,
            ["gabarit"] = gabarit is null ? null : JsonSerializer.SerializeToNode(gabarit),
        };
        return state;
    }

    private static double[]? Union(double[]? left, double[] right)
    {
        if (left is null)
        {
            return right;
        }

        return
        [
            Math.Min(left[0], right[0]),
            Math.Min(left[1], right[1]),
            Math.Min(left[2], right[2]),
            Math.Max(left[3], right[3]),
            Math.Max(left[4], right[4]),
            Math.Max(left[5], right[5]),
        ];
    }

    private static double Volume(JsonObject state) =>
        state["volume_mm3"]?.GetValue<double>() ?? double.NaN;

    private static double[]? Gabarit(JsonObject state) =>
        state["gabarit"]?.Deserialize<double[]>();

    private static bool Near(double actual, double expected, double tolerance = 1e-3) =>
        Math.Abs(actual - expected) <= Math.Max(tolerance, Math.Abs(expected) * 1e-9);

    private static string Numbers(IReadOnlyList<double> values) =>
        string.Join(", ", values.Select(value => value.ToString("0.####", CultureInfo.InvariantCulture)));

    private static bool SafeBool(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return false;
        }
    }

    private static string Describe(Exception ex) => $"{ex.GetType().Name}: {ex.Message}";

    private void Record(string id, string label, string observed, string verdict, string? expected = null)
    {
        _rows.Add(new JsonObject
        {
            ["id"] = id,
            ["label"] = label,
            ["expected"] = expected,
            ["observed"] = observed,
            ["verdict"] = verdict,
        });
        Console.WriteLine($"{verdict,-6} {id,-34} {label} | {observed}");
    }

    private void Fact(string key, object? value) => _facts[key] = JsonValue.Create(value?.ToString());

    private void Write()
    {
        var document = new JsonObject
        {
            ["probe"] = "PART_OPS_RESEARCH",
            ["facts"] = _facts,
            ["rows"] = _rows,
        };
        File.WriteAllText(_outPath, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"--- записано: {_outPath}");
    }

    public void Dispose()
    {
        CloseCurrent();
        try
        {
            _app5?.Quit();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // The probe measures documents, not shutdown.
        }
    }
}
