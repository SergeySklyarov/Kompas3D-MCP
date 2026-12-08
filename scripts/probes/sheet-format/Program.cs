using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kompas6API5;
using Kompas6Constants;
using KompasAPI7;

namespace SheetFormatProbe;

/// <summary>Probe: what the documented sheet-format route does to a drawing sheet.</summary>
/// <remarks>DOC: <c>ilayoutsheet_format.html</c> (format read-only, «после изменения … надо вызвать
/// Update»), <c>ilayoutsheet_update.html</c>, <c>isheetformat_*.html</c>, <c>ksdocumentformatenum.html</c>.
/// INVARIANT: every field is read back from the document; an accepted write is never the evidence.
/// History: docs/decisions/drawings.md#sheet-format</remarks>
internal sealed class Probe : IDisposable
{
    private readonly JsonArray _rows = new();
    private readonly string _work;
    private KompasObject? _app5;
    private IApplication? _app7;

    public Probe(string work)
    {
        _work = Path.GetFullPath(work);
        Directory.CreateDirectory(_work);
    }

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ResolveInterop();
        var work = args.Length > 0 ? args[0] : Path.Combine("scratch", "sheet-format-probe");
        using var probe = new Probe(work);
        probe.Run();
        return probe.Failed ? 1 : 0;
    }

    private bool Failed => _rows.Any(row => (string?)row!["verdict"] == "FAIL");

    private void Run()
    {
        Launch();
        var drawing = _app7!.Documents.Add(DocumentTypeEnum.ksDocumentDrawing, false) as IDrawingDocument
            ?? throw new InvalidOperationException("Documents.Add(ksDocumentDrawing) не дал IDrawingDocument");
        try
        {
            var sheet = Sheet(drawing);
            var format = Format(sheet);
            Row("fresh", "read", null, format, sheet);
            Row("fresh", "format_width_for_standard", null, format, sheet);

            foreach (var code in new[]
                     {
                         ksDocumentFormatEnum.ksFormatA0, ksDocumentFormatEnum.ksFormatA1,
                         ksDocumentFormatEnum.ksFormatA2, ksDocumentFormatEnum.ksFormatA3,
                         ksDocumentFormatEnum.ksFormatA4, ksDocumentFormatEnum.ksFormatA5,
                     })
            {
                Write(sheet, format, code, portrait: false);
                Row("standard", code.ToString(), "landscape", format, sheet);
                Write(sheet, format, code, portrait: true);
                Row("standard", code.ToString(), "portrait", format, sheet);
            }

            Write(sheet, format, ksDocumentFormatEnum.ksFormatA4, portrait: false);
            foreach (var multiplicity in new[] { 1, 2, 3 })
            {
                format.FormatMultiplicity = multiplicity;
                var updated = sheet.Update();
                Row("multiplicity", multiplicity.ToString(CultureInfo.InvariantCulture),
                    "update=" + updated, format, sheet);
            }

            foreach (var (portrait, multiplicity) in new[]
                     {
                         (true, 1), (true, 2), (false, 1), (false, 2),
                     })
            {
                format.Format = ksDocumentFormatEnum.ksFormatA4;
                format.VerticalOrientation = portrait;
                format.FormatMultiplicity = multiplicity;
                sheet.Update();
                Row("multiplicity_orientation", "A4 portrait=" + portrait + " mult=" + multiplicity,
                    null, format, sheet);
            }

            // Does the change take effect only after Update, or immediately?
            format.FormatMultiplicity = 1;
            format.Format = ksDocumentFormatEnum.ksFormatA2;
            var beforeUpdate = Frame(sheet);
            var afterUpdate = sheet.Update() ? Frame(sheet) : null;
            _rows.Add(new JsonObject
            {
                ["group"] = "update_order",
                ["case"] = "A2_before_after_update",
                ["frames_before_update"] = FrameArray(beforeUpdate),
                ["frames_after_update"] = FrameArray(afterUpdate),
                ["format"] = Name(SafeRead(() => format.Format)),
                ["verdict"] = "INFO",
            });

            // User format: the documented width/height route, in mm.
            format.Format = ksDocumentFormatEnum.ksFormatUser;
            format.FormatWidth = 400d;
            format.FormatHeight = 300d;
            format.VerticalOrientation = false;
            var userUpdated = sheet.Update();
            Row("user", "400x300", "update=" + userUpdated, format, sheet);

            save(drawing);
        }
        finally
        {
            try
            {
                drawing.Close(DocumentCloseOptions.kdDoNotSaveChanges);
            }
            catch (COMException)
            {
                // The measurement is written either way.
            }
        }
    }

    private void Write(ILayoutSheet sheet, ISheetFormat format, ksDocumentFormatEnum code, bool portrait)
    {
        format.Format = code;
        format.VerticalOrientation = portrait;
        sheet.Update();
    }

    private void Row(string group, string @case, string? note, ISheetFormat format, ILayoutSheet sheet)
    {
        var frames = Frame(sheet);
        var read = SafeRead(() => format.Format);
        var row = new JsonObject
        {
            ["group"] = group,
            ["case"] = @case,
            ["note"] = note,
            ["format"] = Name(read),
            ["format_code"] = read is ksDocumentFormatEnum value ? (int)value : null,
            ["vertical_orientation"] = SafeRead(() => format.VerticalOrientation),
            ["multiplicity"] = SafeRead(() => format.FormatMultiplicity),
            ["width_mm"] = SafeRead(() => format.FormatWidth),
            ["height_mm"] = SafeRead(() => format.FormatHeight),
            ["frame_left_top_right_bottom"] = FrameArray(frames),
            ["frame_width_mm"] = frames is { Length: 4 } ? Math.Round(frames[2] - frames[0], 3) : null,
            ["frame_height_mm"] = frames is { Length: 4 } ? Math.Round(frames[1] - frames[3], 3) : null,
            ["sheet_type"] = SafeRead(() => sheet.SheetType.ToString()),
            ["verdict"] = "INFO",
        };
        _rows.Add(row);
        Console.WriteLine(string.Join("  ", new[]
        {
            group, @case, "format=" + row["format"], "orient=" + row["vertical_orientation"],
            "mult=" + row["multiplicity"], "wh=" + row["width_mm"] + "x" + row["height_mm"],
            "frame=" + string.Join(",", frames?.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture))
                ?? Array.Empty<string>()),
        }));
    }

    private static double[]? Frame(ILayoutSheet sheet)
    {
        try
        {
            return sheet.GetPlaceInsideFrames(out var left, out var top, out var right, out var bottom)
                ? new[] { left, top, right, bottom }
                : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static JsonNode? FrameArray(double[]? values) => values is null
        ? null
        : new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(Math.Round(v, 4))).ToArray());

    private static T? SafeRead<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (COMException)
        {
            return default;
        }
    }

    private static string Name(ksDocumentFormatEnum? code) => code?.ToString() ?? "unread";

    private static ISheetFormat Format(ILayoutSheet sheet) =>
        sheet.Format as ISheetFormat
        ?? throw new InvalidOperationException("ILayoutSheet.Format не приводится к ISheetFormat");

    private static ILayoutSheet Sheet(IDrawingDocument drawing)
    {
        var sheets = drawing.LayoutSheets as ILayoutSheets
            ?? throw new InvalidOperationException("LayoutSheets не приводится к ILayoutSheets");
        return sheets[(object)0] as ILayoutSheet
            ?? throw new InvalidOperationException("первый лист не приводится к ILayoutSheet");
    }

    private void save(IDrawingDocument drawing)
    {
        var path = Path.Combine(_work, "sheet-format-probe.json");
        var document = new JsonObject
        {
            ["at"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),

            ["drawing_path"] = drawing.PathName,
            ["rows"] = _rows.DeepClone(),
        };
        File.WriteAllText(path, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
        Console.WriteLine("записано: " + path + "; строк " + _rows.Count);
    }

    private void Launch()
    {
        var type = Type.GetTypeFromProgID("KOMPAS.Application.5", throwOnError: false)
            ?? throw new InvalidOperationException("ProgID KOMPAS.Application.5 не зарегистрирован");
        _app5 = Activator.CreateInstance(type) as KompasObject
            ?? throw new InvalidOperationException("объект не приводится к KompasObject");
        _app5.Visible = false;
        _app7 = _app5.ksGetApplication7() as IApplication
            ?? throw new InvalidOperationException("ksGetApplication7() не дал IApplication");
    }

    private static void ResolveInterop()
    {
        var directory = typeof(Probe).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "KompasInteropDir")?.Value;
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
        {
            var name = new AssemblyName(eventArgs.Name).Name;
            var candidate = Path.Combine(directory, name + ".dll");
            return name is not null && File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
        };
    }

    public void Dispose()
    {
        if (_app5 is not null)
        {
            try
            {
                ((dynamic)_app5).Exit();
            }
            catch (Exception)
            {
                // The session ends either way.
            }

            Marshal.ReleaseComObject(_app5);
        }
    }
}
