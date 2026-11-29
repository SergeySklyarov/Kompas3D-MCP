using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace GapAssemblyComponentProbe;

/// <summary>Does the kernel accept a top-level COMPONENT with no bodies of its own as an
/// <c>IMeasurement3D</c> object?</summary>
/// <remarks>WHY A PROBE: the product refuses such a component with its own <c>NO_BODY</c> guard before any COM
/// call, so the kernel was never asked. The help lists «компонент» among the measurable object types and says
/// nothing about bodies, but a documented enumeration is not an answer to "does it measure".
/// DOC: <c>imeasurement3d.html</c> — «Объекты могут быть следующих типов: … тела, компоненты»;
/// <c>ipart7_measurement3d.html</c> — «Версия Компас v23».
/// History: docs/decisions/assembly.md#gap-assembly</remarks>
internal sealed class GapProbe : IDisposable
{
    private readonly string _modelPath;
    private readonly string _outPath;
    private readonly string? _chassisHint;
    private readonly string[]? _names;
    private readonly bool _inventoryOnly;
    private readonly JsonArray _components = new();
    private readonly JsonArray _rows = new();
    private KompasObject? _app5;
    private IApplication? _app7;
    private ksDocument3D? _doc5;
    private IPart7? _top;

    public GapProbe(string modelPath, string outPath, string? chassisHint, string[]? names,
        bool inventoryOnly = false)
    {
        _modelPath = modelPath;
        _outPath = outPath;
        _chassisHint = chassisHint;
        _names = names;
        _inventoryOnly = inventoryOnly;
    }

    public int Run()
    {
        try
        {
            Launch();
            Open();
            MeasureAll();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException
                                       or IOException)
        {
            Row("проба", "—", "—", "FAIL", null, $"{ex.GetType().Name}: {ex.Message}", "исключение");
        }

        Write();
        return _rows.Any(row => row?["outcome"]?.GetValue<string>() == "FAIL") ? 1 : 0;
    }

    // ── environment ───────────────────────────────────────────────────────────────────────────

    private void Launch()
    {
        var type = Type.GetTypeFromProgID("KOMPAS.Application.5", throwOnError: false)
                   ?? throw new InvalidOperationException("ProgID KOMPAS.Application.5 не зарегистрирован");
        _app5 = Activator.CreateInstance(type) as KompasObject
                ?? throw new InvalidOperationException("KompasObject недостижим");
        _app5.Visible = false;
        _app7 = _app5.ksGetApplication7() as IApplication
                ?? throw new InvalidOperationException("ksGetApplication7 не дал IApplication");
    }

    private void Open()
    {
        if (!File.Exists(_modelPath))
        {
            throw new IOException("нет файла модели: " + _modelPath);
        }

        _doc5 = (ksDocument3D)_app5!.Document3D();
        if (!_doc5.Open(_modelPath, true))
        {
            throw new InvalidOperationException("ksDocument3D.Open вернул false: " + _modelPath);
        }

        var document7 = _app5.TransferInterface(_doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument3D
                        ?? throw new InvalidOperationException("TransferInterface(документ → API7) не дал IKompasDocument3D");
        _top = document7.TopPart as IPart7
               ?? throw new InvalidOperationException("IKompasDocument3D.TopPart не даёт IPart7");
    }

    // ── measurement ──────────────────────────────────────────────────────────────────────────

    /// <summary>One row of inventory: the component as the API5 collection and the API7 record see it.</summary>
    private sealed record Inventory(string Name, string File, bool? Detail, bool? Hidden, bool? Excluded,
        int? Bodies, IPart7 Part7);

    private void MeasureAll()
    {
        var inventory = InventoryOf();
        var tops = inventory.ToList();

        // THE CHASSIS: the component that owns the most bodies, unless the caller named one. The pair
        // "component without bodies <-> chassis" is the one the client reported.
        var chassis = (_chassisHint is null
                          ? tops.OrderByDescending(row => row.Bodies ?? 0).FirstOrDefault()
                          : tops.FirstOrDefault(row =>
                              row.Name.Contains(_chassisHint, StringComparison.OrdinalIgnoreCase)))
                      ?? throw new InvalidOperationException("шасси не найдено среди компонентов верхнего уровня");

        var second = tops.Where(row => !ReferenceEquals(row, chassis) && (row.Bodies ?? 0) > 0)
            .OrderByDescending(row => row.Bodies ?? 0).FirstOrDefault();

        var candidates = _names is null
            ? tops.Where(row => (row.Bodies ?? 0) == 0 && !ReferenceEquals(row, chassis)).ToList()
            : tops.Where(row => _names.Any(name =>
                    row.Name.Contains(name, StringComparison.OrdinalIgnoreCase))).ToList();

        Row("инвентарь", "—", "—",
            $"компонентов {tops.Count}, из них без тел {tops.Count(row => (row.Bodies ?? 0) == 0)}; "
            + $"шасси «{chassis.Name}» (тел {chassis.Bodies?.ToString() ?? "не прочитано"})",
            null, null, "PASS");

        foreach (var row in tops)
        {
            Console.WriteLine("   {0} | {1} | detail={2} hidden={3} excluded={4} тел={5}",
                row.Name, Path.GetFileName(row.File), row.Detail, row.Hidden, row.Excluded, row.Bodies);
        }

        if (_inventoryOnly)
        {
            Console.WriteLine("режим --inventory-only: измерения не выполнялись");
            return;
        }

        foreach (var candidate in candidates)
        {
            Measure(candidate, chassis, "компонент без тел <-> шасси");
        }

        if (second is not null)
        {
            // CONTROL: the same route on a pair whose components both have bodies must give a number, or a
            // refusal above is a broken route rather than an answer about body-less components.
            Measure(second, chassis, "контроль: компонент с телами <-> шасси");
        }
    }

    private List<Inventory> InventoryOf()
    {
        var parts = new List<ksPart>();
        if (_doc5!.PartCollection(true) is ksPartCollection collection)
        {
            for (var index = 0; index < collection.GetCount(); index++)
            {
                if (collection.GetByIndex(index) is ksPart part)
                {
                    parts.Add(part);
                }
            }
        }

        var used = new HashSet<int>();
        var rows = new List<Inventory>();
        foreach (var child in Children())
        {
            var source = Text(() => child.FileName);
            var match = -1;
            for (var index = 0; index < parts.Count; index++)
            {
                if (!used.Contains(index) && SamePath(source, Text(() => parts[index].fileName)))
                {
                    match = index;
                    break;
                }
            }

            var part5 = match >= 0 ? parts[match] : null;
            if (match >= 0)
            {
                used.Add(match);
            }

            var name = Text(() => child.Name);
            var detail = Bool(() => child.Detail);
            var hidden = Bool(() => ((IPart7Twin)(object)child).get_Hidden());
            var excluded = part5 is null ? null : Bool(() => part5.excluded);
            var bodies = part5 is null ? null : BodiesOf(part5);

            _components.Add(new JsonObject
            {
                ["name"] = name,
                ["file"] = source,
                ["detail"] = detail,
                ["hidden"] = hidden,
                ["excluded"] = excluded,
                ["body_count"] = bodies,
                ["api5_matched"] = part5 is not null,
            });
            rows.Add(new Inventory(name ?? "?", source ?? "?", detail, hidden, excluded, bodies, child));
        }

        return rows;
    }

    private List<IPart7> Children()
    {
        var children = new List<IPart7>();
        try
        {
            var raw = _top!.get_PartsEx((object)(int)ksPart7CollectionTypeEnum.ksAllParts);
            switch (raw)
            {
                case null:
                    return children;
                case Array array:
                    foreach (var item in array)
                    {
                        if (item is IPart7 part)
                        {
                            children.Add(part);
                        }
                    }

                    return children;
                case IPart7 single:
                    children.Add(single);
                    return children;
                default:
                    throw new InvalidOperationException($"PartsEx(ksAllParts) вернул {raw.GetType().Name}");
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            throw new InvalidOperationException("PartsEx не прочитан: " + ex.Message);
        }
    }

    /// <summary>One measurement through a FRESH service, released after the call — the same shape the
    /// product uses.</summary>
    private void Measure(Inventory first, Inventory second, string what)
    {
        IMeasurement3DTwin? measurement = null;
        string? failedCall = null;
        // A kernel call cannot be cancelled from inside: the line before it is what tells a hung run
        // WHICH pair it was sitting in.
        Console.WriteLine("начал: {0} | {1} <-> {2}", what, first.Name, second.Name);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            measurement = ((IPart7Twin)(object)_top!).get_Measurement3D();
            if (measurement is null)
            {
                Row(what, first.Name, second.Name, "IPart7.Measurement3D вернул null", null, null, "FAIL");
                return;
            }

            failedCall = "set_Object1";
            measurement.set_Object1((IKompasAPIObject)(object)first.Part7);
            failedCall = "set_Object2";
            measurement.set_Object2((IKompasAPIObject)(object)second.Part7);
            failedCall = "Calculate";
            var result = measurement.Calculate();
            failedCall = null;

            double? lmin = null;
            try
            {
                lmin = result == ksMeasureResultEnum.ksMResUnknown ? null : measurement.get_Lmin();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // An unread distance is named, never replaced by zero.
            }

            Row(what, first.Name, second.Name,
                "Calculate = " + result.ToString(), lmin, null,
                result == ksMeasureResultEnum.ksMResUnknown ? "ksMResUnknown" : "число",
                clock.Elapsed.TotalSeconds);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            var snapshot = new JsonObject
            {
                ["failed_call"] = failedCall ?? "get_Measurement3D",
                ["hresult"] = ex.HResult,
                ["hresult_hex"] = $"0x{ex.HResult:X8}",
                ["exception_type"] = ex.GetType().Name,
                ["exception_message"] = ex.Message,
                ["object1"] = first.Name,
                ["object2"] = second.Name,
                ["object1_bodies"] = first.Bodies,
                ["object2_bodies"] = second.Bodies,
            };
            Row(what, first.Name, second.Name,
                $"исключение на {failedCall ?? "get_Measurement3D"} (0x{ex.HResult:X8})", null,
                JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = false }),
                "исключение", clock.Elapsed.TotalSeconds);
        }
        finally
        {
            if (measurement is not null)
            {
                try
                {
                    Marshal.ReleaseComObject(measurement);
                }
                catch (ArgumentException)
                {
                    // Not an RCW: nothing to release.
                }
            }
        }
    }

    private void Row(string what, string object1, string object2, string? answer, double? lmin,
        string? exception, string outcome, double? seconds = null)
    {
        _rows.Add(new JsonObject
        {
            ["what"] = what,
            ["object1"] = object1,
            ["object2"] = object2,
            ["answer"] = answer,
            ["lmin_mm"] = lmin,
            ["exception"] = exception,
            ["outcome"] = outcome,
            ["seconds"] = seconds,
        });
        Console.WriteLine("{0}: {1} | {2} <-> {3} | ответ: {4}{5}{6}{7}", outcome, what, object1, object2,
            answer ?? "—", lmin is null ? string.Empty : $", Lmin = {lmin.Value.ToString("0.############", CultureInfo.InvariantCulture)} мм",
            exception is null ? string.Empty : ", отказ: " + exception,
            seconds is null ? string.Empty : $", {seconds.Value.ToString("0.00", CultureInfo.InvariantCulture)} с");
    }

    // ── output ───────────────────────────────────────────────────────────────────────────────

    private void Write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_outPath) ?? ".");
        var evidence = new JsonObject
        {
            ["model"] = _modelPath,
            ["application"] = _app7 is null ? null : Text(() => _app7.get_ApplicationName(true)),
            ["components"] = _components,
            ["rows"] = _rows,
            ["probe"] = "scripts/probes/gap-assembly-component",
        };
        File.WriteAllText(_outPath, evidence.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new System.Text.UTF8Encoding(false));
        Console.WriteLine("отчёт: " + _outPath);
    }

    public void Dispose()
    {
        try
        {
            if (_doc5 is not null)
            {
                var document7 = _app5?.TransferInterface(_doc5, (int)ksAPITypeEnum.ksAPI7Dual, 0) as IKompasDocument;
                if (document7 is not null)
                {
                    document7.Close(DocumentCloseOptions.kdDoNotSaveChanges);
                }
                else
                {
                    _doc5.close();
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Console.Error.WriteLine("документ не закрыт: " + ex.Message);
        }

        try
        {
            _app5?.Quit();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Console.Error.WriteLine("КОМПАС не завершён: " + ex.Message);
        }
    }

    // ── reads ────────────────────────────────────────────────────────────────────────────────

    private static string? Text(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static bool? Bool(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static int? BodiesOf(ksPart part)
    {
        try
        {
            return part.BodyCollection() is ksBodyCollection bodies ? bodies.GetCount() : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    private static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
