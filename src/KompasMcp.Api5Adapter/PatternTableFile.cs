using System.Globalization;
using System.Text;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Paths;

namespace KompasMcp.Api5Adapter;

/// <summary>A parsed table file: coordinates, source lines and the exact bytes read.</summary>
/// <remarks>INVARIANT: every data row is an instance (MEASURED); the source operation remains in the
/// model. The bytes are kept so a change between the parse and the build is detected.
/// History: docs/decisions/part-ops.md#table-implemented</remarks>
internal sealed record PatternTableFile(
    string Path,
    byte[] Content,
    IReadOnlyList<IReadOnlyList<double>> Points,
    IReadOnlyList<int> LineNumbers);

/// <summary>A refusal of the table-file reader; the line number is present when the problem is in a row.</summary>
internal sealed record PatternTableFileProblem(
    string Message,
    int? LineNumber,
    Dictionary<string, object?> Details);

/// <summary>Result of reading a model-stored table path under the server root policy.</summary>
/// <remarks>INVARIANT: a path outside the allowed roots is never touched — neither by an existence
/// check nor by a read. Exists and File are null when the path was denied.</remarks>
internal sealed record PatternTableFileAccess(
    bool? Exists,
    PatternTableFile? File,
    string? Failure);

/// <summary>Reads a table file only after the path passes the same root policy as a client path.</summary>
/// <remarks>INVARIANT: UNC is refused even when the policy allows it, and a denied path reaches no
/// file-system API; the caller names the reason in the readout and its unverified aspects.
/// MEASURED: a model stores its table path and the kernel re-reads it on open/rebuild.
/// History: docs/decisions/part-ops.md#table-implemented</remarks>
internal static class PatternTableFileAccessReader
{
    public static PatternTableFileAccess Read(string? path, PathPolicy? policy)
    {
        if (string.IsNullOrEmpty(path))
        {
            return new PatternTableFileAccess(false, null, null);
        }

        if (PathPolicy.IsUnc(path))
        {
            return new PatternTableFileAccess(null, null,
                "Файл таблицы по UNC-пути не читается: UNC-пути запрещены.");
        }

        if (policy is null)
        {
            return new PatternTableFileAccess(null, null,
                "Путь файла таблицы не проверен политикой корней: файл не проверялся и не читался.");
        }

        var decision = policy.Evaluate(path, intendToWrite: false);
        if (decision.Access == PathAccess.Denied || decision.CanonicalPath is null)
        {
            return new PatternTableFileAccess(null, null,
                "Путь файла таблицы отклонён политикой файлов: " + decision.DeniedReason
                + " Файл не проверялся и не читался.");
        }

        var canonical = decision.CanonicalPath;
        if (!File.Exists(canonical))
        {
            return new PatternTableFileAccess(false, null, null);
        }

        var parsed = PatternTableFileReader.TryRead(canonical, out var problem);
        return parsed is null
            ? new PatternTableFileAccess(true, null, problem?.Message)
            : new PatternTableFileAccess(true, parsed, null);
    }
}

/// <summary>Reads the measured <c>.txt</c> table format before any CAD call.</summary>
/// <remarks>DOC: Appendix VI (<c>115_1069_coordinates_file.html</c>) and
/// <c>56_2_1_chtenie_koordinat_iz_fayla.html</c>: space-separated coordinates, decimal point, <c>#</c>
/// starts a comment line. MEASURED: the kernel accepts ASCII and UTF-8 with/without BOM, CRLF and LF,
/// an empty last line, and silently skips a malformed row or ignores extra numbers. The tool REFUSES
/// what the kernel does not reject, so the model is never built from a file the caller did not mean.
/// LIMIT: only <c>.txt</c>; <c>.csv</c>/spreadsheets and non-UTF-8 encodings are not measured.
/// History: docs/decisions/part-ops.md#probes</remarks>
internal static class PatternTableFileReader
{
    private const string TableExtension = ".txt";

    public static PatternTableFile? TryRead(string path, out PatternTableFileProblem? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            problem = Fail("Путь к файлу таблицы пуст: нужен абсолютный путь к .txt.", null);
            return null;
        }

        if (!System.IO.Path.IsPathFullyQualified(path))
        {
            problem = Fail("Путь к файлу таблицы относительный: нужен абсолютный путь.", null);
            return null;
        }

        if (!string.Equals(System.IO.Path.GetExtension(path), TableExtension, StringComparison.OrdinalIgnoreCase))
        {
            problem = Fail("Файл таблицы обязан иметь расширение .txt: другие форматы не измерялись.", null);
            return null;
        }

        if (!File.Exists(path))
        {
            problem = Fail("Файл таблицы не найден: " + path, null);
            return null;
        }

        byte[] content;
        try
        {
            content = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = Fail("Файл таблицы не прочитан: " + ex.Message, null);
            return null;
        }

        var offset = content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF
            ? 3
            : 0;
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true)
                .GetString(content, offset, content.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            problem = Fail("Кодировка файла таблицы не ASCII/UTF-8: измерены только они (BOM допускается).", null);
            return null;
        }

        var lines = text.Split('\n');
        var lastDataLine = lines.Length - 1;
        while (lastDataLine >= 0 && lines[lastDataLine].Trim().Length == 0)
        {
            lastDataLine--;
        }

        var points = new List<IReadOnlyList<double>>();
        var lineNumbers = new List<int>();
        for (var index = 0; index <= lastDataLine; index++)
        {
            var lineNumber = index + 1;
            var line = lines[index].TrimEnd('\r');
            if (line.Trim().Length == 0)
            {
                problem = Fail($"Строка {lineNumber}: пустая строка внутри файла не измерялась; пустой допускается " +
                    "только последняя строка.", lineNumber);
                return null;
            }

            if (line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (line.Contains('\t'))
            {
                problem = Fail($"Строка {lineNumber}: табуляция не измерялась, разделитель таблицы — пробел.", lineNumber);
                return null;
            }

            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length != 3)
            {
                problem = Fail($"Строка {lineNumber}: нужны три координаты x y z, найдено значений: {tokens.Length}.",
                    lineNumber);
                return null;
            }

            var values = new double[3];
            for (var axis = 0; axis < 3; axis++)
            {
                if (!double.TryParse(tokens[axis],
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out values[axis])
                    || !double.IsFinite(values[axis]))
                {
                    problem = Fail($"Строка {lineNumber}: значение '{tokens[axis]}' не является конечным числом с " +
                        "десятичной точкой.", lineNumber);
                    return null;
                }
            }

            points.Add(values);
            lineNumbers.Add(lineNumber);
            if (points.Count > PatternPointLimits.MaxDrivenPoints)
            {
                problem = Fail($"Строка {lineNumber}: строк координат больше предела " +
                    PatternPointLimits.MaxDrivenPoints + ".", lineNumber);
                return null;
            }
        }

        if (points.Count == 0)
        {
            problem = Fail("Файл таблицы пуст или содержит только комментарии: координат нет.", null);
            return null;
        }

        return new PatternTableFile(System.IO.Path.GetFullPath(path), content, points, lineNumbers);
    }

    private static PatternTableFileProblem Fail(string message, int? lineNumber)
    {
        var details = new Dictionary<string, object?>();
        if (lineNumber is int line)
        {
            details["line_number"] = line;
        }

        return new PatternTableFileProblem(message, lineNumber, details);
    }
}
