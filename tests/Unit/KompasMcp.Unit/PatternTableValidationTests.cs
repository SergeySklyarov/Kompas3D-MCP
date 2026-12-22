using System.Text;
using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Paths;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Input checks of the table-driven pattern and its file reader.</summary>
/// <remarks>INVARIANT: the reader refuses before COM what the kernel silently skips or truncates, and
/// every refusal of a row names its line. History: docs/decisions/part-ops.md#table-implemented</remarks>
public class PatternTableValidationTests
{
    private static string TempFile(string name, byte[] content)
    {
        var directory = Path.Combine(Path.GetTempPath(), "kompas-mcp-table-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static string TempFile(string name, string content) =>
        TempFile(name, Encoding.UTF8.GetBytes(content));

    [Fact]
    public void AsciiFile_ReadsPointsAndTheirLines()
    {
        var path = TempFile("table.txt", "# x y z\n0 0 0\n20 -5.5 3.5\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(problem);
        Assert.NotNull(file);
        Assert.Equal(2, file.Points.Count);
        Assert.Equal([2, 3], file.LineNumbers);
        Assert.Equal([20d, -5.5d, 3.5d], file.Points[1]);
    }

    [Fact]
    public void Utf8BomCrlfAndTrailingEmptyLine_AreAccepted()
    {
        var bytes = new UTF8Encoding(true).GetPreamble()
            .Concat(Encoding.UTF8.GetBytes("# координаты\r\n0 0 0\r\n20 0 0\r\n\r\n"))
            .ToArray();
        var path = TempFile("table.txt", bytes);

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(problem);
        Assert.Equal(2, file!.Points.Count);
        Assert.Equal(["0 0 0", "20 0 0"], file.Points.Select(point =>
            string.Join(" ", point.Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
    }

    [Fact]
    public void InvalidEncoding_IsRefused()
    {
        var path = TempFile("table.txt", [0x23, 0x20, 0xFF, 0xFE, 0x0A, 0x30, 0x20, 0x30, 0x20, 0x30, 0x0A]);

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Contains("Кодировка", problem!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFile_IsRefused()
    {
        var path = Path.Combine(Path.GetTempPath(), "kompas-mcp-table-tests", Guid.NewGuid().ToString("N") + ".txt");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Contains("не найден", problem!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NonTxt_IsRefused()
    {
        var path = TempFile("table.csv", "0 0 0\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Contains(".txt", problem!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyOrCommentsOnly_IsRefused()
    {
        var path = TempFile("table.txt", "# x y z\n\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Contains("координат нет", problem!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoCoordinates_IsRefusedWithLine()
    {
        var path = TempFile("table.txt", "# x y z\n0 0 0\n20 0\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Equal(3, problem!.LineNumber);
        Assert.Contains("Строка 3", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FourNumbers_IsRefusedWithLine()
    {
        var path = TempFile("table.txt", "0 0 0 1\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Equal(1, problem!.LineNumber);
        Assert.Contains("значений: 4", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TextInsteadOfNumber_IsRefusedWithLine()
    {
        var path = TempFile("table.txt", "0 0 0\nabc 0 0\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Equal(2, problem!.LineNumber);
        Assert.Contains("'abc'", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BlankLineInside_IsRefusedWithLine()
    {
        var path = TempFile("table.txt", "0 0 0\n\n20 0 0\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Equal(2, problem!.LineNumber);
        Assert.Contains("пустая строка", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AboveLimit_IsRefusedWithLine()
    {
        var rows = Enumerable.Range(0, PatternPointLimits.MaxDrivenPoints + 1)
            .Select(index => $"{index} 0 0");
        var path = TempFile("table.txt", string.Join("\n", rows) + "\n");

        var file = PatternTableFileReader.TryRead(path, out var problem);

        Assert.Null(file);
        Assert.Equal(PatternPointLimits.MaxDrivenPoints + 1, problem!.LineNumber);
        Assert.Contains("больше предела", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateRows_AreRefusedWithTheirLines()
    {
        var refusal = Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateDistinctPatternPoints(
                [[1, 2, 3], [1, 2, 3]], [4, 7]));

        Assert.Equal(ErrorCodes.InvalidArgument, refusal.Code);
        Assert.Contains("Строки 4 и 7", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(4, Assert.IsType<int>(refusal.Details!["first_line"]));
        Assert.Equal(7, Assert.IsType<int>(refusal.Details!["second_line"]));
    }

    [Fact]
    public void EmptySourceList_IsRefusedBeforeFile()
    {
        var command = new PatternTableCommand
        {
            DocumentId = "doc",
            SourceRefs = [],
            InputPath = "C:\\nonexistent\\table.txt",
            ExpectedRevision = 1,
        };

        var refusal = Assert.Throws<KompasContractException>(
            () => Api5Session.ValidatePatternTable(command));

        Assert.Equal(ErrorCodes.InvalidArgument, refusal.Code);
        Assert.Contains("source_refs", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Description_NamesFormatLinkAndAlternative()
    {
        var description = ToolCatalog.All.Single(t => t.Name == "kompas_pattern_table").Description;

        Assert.Contains("КАЖДАЯ СТРОКА ФАЙЛА — ЭКЗЕМПЛЯР", description, StringComparison.Ordinal);
        Assert.Contains(".txt", description, StringComparison.Ordinal);
        Assert.Contains("ASCII", description, StringComparison.Ordinal);
        Assert.Contains("UTF-8", description, StringComparison.Ordinal);
        Assert.Contains("1000", description, StringComparison.Ordinal);
        Assert.Contains("компас", description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("kompas_pattern_points", description, StringComparison.Ordinal);
        Assert.Contains("связь", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("опровергнуто", description, StringComparison.Ordinal);
    }

    [Fact]
    public void TableFileInsideWritableRoot_IsRead()
    {
        var path = TempFile("table.txt", "0 0 0\n20 0 0\n");
        var directory = Path.GetDirectoryName(path)!;
        var policy = new PathPolicy([], [directory]);

        var access = PatternTableFileAccessReader.Read(path, policy);

        Assert.True(access.Exists);
        Assert.NotNull(access.File);
        Assert.Equal(2, access.File.Points.Count);
        Assert.Null(access.Failure);
    }

    [Fact]
    public void TableFileInsideReadOnlyRoot_IsRead()
    {
        var path = TempFile("table.txt", "0 0 0\n");
        var directory = Path.GetDirectoryName(path)!;
        var policy = new PathPolicy([directory], []);

        var access = PatternTableFileAccessReader.Read(path, policy);

        Assert.True(access.Exists);
        Assert.NotNull(access.File);
        Assert.Single(access.File.Points);
        Assert.Null(access.Failure);
    }

    [Fact]
    public void TableFileOutsideRoots_IsDeniedWithoutPointsOrExistence()
    {
        var path = TempFile("table.txt", "0 0 0\n");
        var other = Path.Combine(Path.GetTempPath(), "kompas-mcp-table-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(other);
        var policy = new PathPolicy([], [other]);

        var access = PatternTableFileAccessReader.Read(path, policy);

        Assert.Null(access.Exists);
        Assert.Null(access.File);
        Assert.Contains("политикой", access.Failure!, StringComparison.Ordinal);
    }

    [Fact]
    public void UncTablePath_IsDeniedEvenWhenPolicyAllowsUnc()
    {
        var directory = Path.GetTempPath();
        var policy = new PathPolicy([], [directory], allowUncPaths: true);

        var access = PatternTableFileAccessReader.Read(@"\\server\share\table.txt", policy);

        Assert.Null(access.Exists);
        Assert.Null(access.File);
        Assert.Contains("UNC", access.Failure!, StringComparison.Ordinal);
    }

    [Fact]
    public void LeftInTreeText_AgreesWithTheCountState()
    {
        var notLeft = Api5Session.DescribeTablePatternFailure(
            patternCreated: true, patternLeft: false, patternsBefore: 1, patternsAfter: 1, featureRef: null);
        Assert.False(notLeft.PartialEffects);
        Assert.Contains("не остался", notLeft.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Признак остался в дереве", notLeft.Text, StringComparison.Ordinal);

        var unknown = Api5Session.DescribeTablePatternFailure(
            patternCreated: true, patternLeft: null, patternsBefore: null, patternsAfter: null, featureRef: "feature:1");
        Assert.True(unknown.PartialEffects);
        Assert.Contains("Число признаков в дереве не прочитано", unknown.Text, StringComparison.Ordinal);

        var left = Api5Session.DescribeTablePatternFailure(
            patternCreated: true, patternLeft: true, patternsBefore: 1, patternsAfter: 2, featureRef: "feature:1");
        Assert.True(left.PartialEffects);
        Assert.Contains("Признак остался в дереве", left.Text, StringComparison.Ordinal);
        Assert.Contains("feature:1", left.Text, StringComparison.Ordinal);

        var notCreated = Api5Session.DescribeTablePatternFailure(
            patternCreated: false, patternLeft: false, patternsBefore: null, patternsAfter: null, featureRef: null);
        Assert.False(notCreated.PartialEffects);
        Assert.Contains("не создавался", notCreated.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingHoleExpectations_UseThePointGap()
    {
        var gap = Api5Session.DrivenPointsGeometryGap(holeRadius: null, holeHeight: null, pointsRead: true);

        Assert.Contains("driven_points_geometry_not_checked", gap, StringComparison.Ordinal);
        Assert.Contains("expected_hole_radius_mm", gap, StringComparison.Ordinal);
        Assert.Contains("expected_hole_height_mm", gap, StringComparison.Ordinal);
    }

    [Fact]
    public void LeftInTree_NamesPatternBeforePoints()
    {
        var pointRefs = new[]
        {
            new ReferenceDto { Id = "point:1", Kind = "point", DocumentId = "doc", Revision = 3 },
        };
        var patternRef = new ReferenceDto
        {
            Id = "feature:9", Kind = "feature", DocumentId = "doc", Revision = 3,
        };

        var (suffix, details) = Api5Session.PointPatternLeftInTree(
            1, pointRefs, "Массив 1", patternRef);

        Assert.Contains("feature:9", suffix, StringComparison.Ordinal);
        Assert.True(suffix.IndexOf("Массив «Массив 1»", StringComparison.Ordinal)
            < suffix.IndexOf("точки Points3D", StringComparison.Ordinal));
        var keys = details.Keys.ToList();
        Assert.True(keys.IndexOf("pattern_ref") < keys.IndexOf("created_points"));
        Assert.Equal(patternRef, details["pattern_ref"]);
    }
}
