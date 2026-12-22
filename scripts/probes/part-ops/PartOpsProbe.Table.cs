using System.Runtime.InteropServices;
using System.Text;
using Kompas6API5;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Measurements of the table-driven operation pattern file behaviour (SM-18).</summary>
/// <remarks>LIMIT: these rows are measurements, not pass/fail checks: the verdict is decided after
/// reading the observed axes and volume. History: docs/decisions/part-ops.md#probes</remarks>
internal sealed partial class PartOpsProbe
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private (ITablePattern? Pattern, ksPart? Part, string? Failure) NewTablePattern(
        double holeX, double holeY, string file)
    {
        IFeaturePatterns? patterns;
        ksPart? part;
        ksEntity? cut;
        try
        {
            (patterns, part, cut) = BeginPattern(false, holeX, holeY);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            return (null, null, "постановка: " + Describe(ex));
        }

        if (patterns?.Add(ksObj3dTypeEnum.o3d_TablePattern) is not ITablePattern table)
        {
            return (null, part, "FeaturePatterns.Add(o3d_TablePattern=522) не дал ITablePattern");
        }

        var source = ToModelObject(cut);
        if (source is null || !SafeBool(() => table.AddInitialObjects(source)))
        {
            return (table, part, "AddInitialObjects(исходный вырез) вернул false");
        }

        table.FileName = file;
        table.PointsType = ksPoint3DTypeEnum.ksPParamCoord;
        table.OrientationType = ksPatternExemplarsOrientationTypeEnum.ksOrientationSave;
        table.SaveInitialOrientation = true;
        return (table, part, null);
    }

    private (bool Read, int Count1, int Count2) ReadTableCounts(ITablePattern table)
    {
        try
        {
            var read = table.GetExemplarsCounts(out var count1, out var count2);
            return (read, read ? count1 : -1, read ? count2 : -1);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return (false, -1, -1);
        }
    }

    private static void WriteTableBytes(string path, string text, Encoding encoding, bool bom, string newline)
    {
        var normalized = text.Replace("\r\n", "\n").Replace("\n", newline);
        var bytes = encoding.GetBytes(normalized);
        if (bom)
        {
            var preamble = encoding.GetPreamble();
            bytes = preamble.Concat(bytes).ToArray();
        }

        File.WriteAllBytes(path, bytes);
    }

    private void MeasureTableFile(
        string id,
        string label,
        string file,
        string expected,
        double holeX,
        double holeY)
    {
        var (table, part, failure) = NewTablePattern(holeX, holeY, file);
        if (table is null || part is null)
        {
            Record(id, label, failure ?? "признак не создан", "MEASURED", expected);
            return;
        }

        var updated = SafeBool(table.Update);
        _doc5!.RebuildDocument();
        var (read, count1, count2) = ReadTableCounts(table);
        var state = State(id + ": после массива");
        var centers = Cylinders(part, HoleRadius);
        Record(id, label,
            $"Update={updated}, counts={read} {count1}x{count2}, V={Volume(state):0.###}, " +
            $"осей={centers.Count}, оси={CylinderText(centers)}" +
            (failure is null ? "" : ", " + failure),
            "MEASURED", expected);
    }

    private void TableMeasurementsScenario()
    {
        var work = _work;

        var firstRowFile = Path.Combine(work, "table-first-row.txt");
        WriteTableBytes(firstRowFile, "# x y z\n10 0 0\n20 0 0\n30 0 0\n40 0 0\n",
            Encoding.ASCII, false, "\n");
        MeasureTableFile("table.first_row",
            "роль первой строки: исходный вырез в (-30,5), четыре разные точки файла",
            firstRowFile,
            "если строка = экземпляр: 5 осей (источник (-30,5) + 4 строки), V=56073.009; " +
            "если первая строка - база: 4 оси (источник + 3 строки), V=56858.407",
            -30, 5);

        var fractional = Path.Combine(work, "table-fractional.txt");
        WriteTableBytes(fractional,
            "# x y z\n0 0 0\n12.5 -7.25 0\n20.25 10.75 3.5\n30.5 0 -2.5\n",
            Encoding.ASCII, false, "\n");
        MeasureTableFile("table.fractional",
            "дробные и отрицательные координаты, Z не ноль; места читаются по осям",
            fractional,
            "оси в (0,0,0), (12.5,-7.25,0), (20.25,10.75,3.5-?), (30.5,0,-2.5-?); " +
            "V=60000-(10+10+6.5+7.5)*785.398=57329.646 при сдвиге выреза по Z",
            0, 0);

        var cases = new (string Id, string Label, string Text, Encoding Encoding, bool Bom, string Newline)[]
        {
            ("table.encoding.ascii_lf", "ASCII, LF", "# x y z\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n",
                Encoding.ASCII, false, "\n"),
            ("table.encoding.ascii_crlf", "ASCII, CRLF", "# x y z\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n",
                Encoding.ASCII, false, "\r\n"),
            ("table.encoding.trailing_empty", "ASCII, LF, пустая последняя строка",
                "# x y z\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n\n", Encoding.ASCII, false, "\n"),
            ("table.encoding.utf8_nobom_ru", "UTF-8 без BOM, русский комментарий",
                "# координаты\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n", Utf8NoBom, false, "\n"),
            ("table.encoding.utf8_bom_ru", "UTF-8 с BOM, русский комментарий",
                "# координаты\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n", Utf8NoBom, true, "\n"),
            ("table.encoding.ascii_bom", "ASCII с BOM", "# x y z\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n",
                Encoding.ASCII, true, "\n"),
        };

        foreach (var item in cases)
        {
            var file = Path.Combine(work, item.Id + ".txt");
            WriteTableBytes(file, item.Text, item.Encoding, item.Bom, item.Newline);
            MeasureTableFile(item.Id, item.Label + ": что ядро прочитало", file,
                "ASCII/UTF-8 без BOM/CRLF/LF: count1=4, оси (0,0,0),(20,0,0),(30,0,0),(40,0,0), " +
                "V=56858.407; иное - записать как есть", 0, 0);
        }

        var malformed = new (string Id, string Label, string Text)[]
        {
            ("table.malformed.two_coords", "строка из двух координат",
                "# x y z\n0 0 0\n20 0\n"),
            ("table.malformed.four_numbers", "строка из четырёх чисел",
                "# x y z\n0 0 0 1\n20 0 0 1\n"),
            ("table.malformed.text", "текст вместо числа",
                "# x y z\n0 0 0\nabc 0 0\n"),
        };

        foreach (var item in malformed)
        {
            var file = Path.Combine(work, item.Id + ".txt");
            WriteTableBytes(file, item.Text, Encoding.ASCII, false, "\n");
            MeasureTableFile(item.Id, item.Label + ": что делает ядро", file,
                "записать Update, counts, V и оси без предположений", 0, 0);
        }

        TableFileLink();
    }

    private ITablePattern? ReadFirstTable()
    {
        var container = _doc7?.TopPart as IModelContainer;
        var raw = container?.FeaturePatterns?.get_FeaturePattern(0);
        return raw as ITablePattern;
    }

    private string TableStateText(string id, string label, string? failure)
    {
        var table = ReadFirstTable();
        var part = _doc5?.GetPart(-1) as ksPart;
        if (table is null || part is null)
        {
            return $"признак не прочитан; состояния нет; {failure}";
        }

        var (read, count1, count2) = ReadTableCounts(table);
        var state = State(id + ": " + label);
        var centers = Cylinders(part, HoleRadius);
        return $"counts={read} {count1}x{count2}, V={Volume(state):0.###}, " +
            $"осей={centers.Count}, оси={CylinderText(centers)}";
    }

    private void TableFileLink()
    {
        var work = _work;
        foreach (var mode in new[] { "changed", "deleted", "moved" })
        {
            var id = "table.link." + mode;
            var modelPath = Path.Combine(work, "table-link-" + mode + ".m3d");
            var file = Path.Combine(work, "table-link-" + mode + ".txt");
            WriteTableBytes(file, "# x y z\n0 0 0\n20 0 0\n30 0 0\n40 0 0\n",
                Encoding.ASCII, false, "\n");

            var (table, part, failure) = NewTablePattern(0, 0, file);
            if (table is null || part is null)
            {
                Record(id + ".build", "связь с файлом: " + mode, failure ?? "не создано", "MEASURED");
                continue;
            }

            var updated = SafeBool(table.Update);
            _doc5!.RebuildDocument();
            var (read, count1, count2) = ReadTableCounts(table);
            var beforeState = State(id + ": до сохранения");
            var saved = _doc5.SaveAs(modelPath);
            CloseCurrent();

            string? operationError = null;
            try
            {
                if (mode == "changed")
                {
                    WriteTableBytes(file, "# x y z\n0 0 0\n20 0 0\n",
                        Encoding.ASCII, false, "\n");
                }
                else if (mode == "deleted")
                {
                    File.Delete(file);
                }
                else
                {
                    File.Move(file, file + ".moved", overwrite: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                operationError = Describe(ex);
            }

            var opened = Reopen(modelPath);
            var afterOpen = opened
                ? TableStateText(id, "после повторного открытия", null)
                : "документ не открылся";
            if (opened)
            {
                try
                {
                    _doc5?.RebuildDocument();
                    operationError = null;
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    operationError = "перестроение: " + Describe(ex);
                }
            }

            var afterRebuild = opened
                ? TableStateText(id, "после перестроения", operationError)
                : "документ не открылся";
            Record(id,
                "файл " + mode + " после сохранения: открытие и перестроение",
                $"Update={updated}, counts={read} {count1}x{count2}, V={Volume(beforeState):0.###}, " +
                $"saved={saved}, open={opened}, ошибка операции={operationError ?? "нет"}; " +
                $"после открытия: {afterOpen}; после перестроения: {afterRebuild}",
                "MEASURED",
                "записать, читает ли модель файл заново и что с объёмом/осями");
            CloseCurrent();
        }
    }
}
