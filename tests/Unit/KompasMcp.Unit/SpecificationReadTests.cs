using System.Reflection;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Domain.Bom;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Specification read (BOM-04): the field-to-page table and the contract it must match.</summary>
/// <remarks>TEST: what is checkable without KOMPAS — no published field without a documented read call, the
/// input schema, and the read-only shape of the tool. The values themselves and the empty-specification
/// answer need a live session: they are held by the acceptance rows BOM-04.* of <c>mcp-smoke.py</c>.
/// History: docs/decisions/bom.md#spec-read</remarks>
public class SpecificationReadTests
{
    [Fact]
    public void EveryPublishedFieldHasItsOwnDocumentedCall()
    {
        var published = typeof(SpecificationLineDto)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => Snake(p.Name))
            .ToArray();
        var documented = SpecificationFieldPages.All.Select(p => p.Field).ToArray();

        Assert.Equal(documented.OrderBy(f => f, StringComparer.Ordinal),
            published.OrderBy(f => f, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryPageIsAHelpPageOfTheSpecificationRoute()
    {
        var pages = SpecificationFieldPages.All;

        Assert.Equal(10, pages.Count);
        Assert.All(pages, p => Assert.EndsWith(".html", p.Page, StringComparison.Ordinal));
        Assert.All(pages, p => Assert.Contains("specification", p.Page, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheToolTakesOneDocumentAndNothingElse()
    {
        var schema = Tool("kompas_get_specification").InputSchema;
        var properties = (JsonObject)schema["properties"]!;

        Assert.False((bool)schema["additionalProperties"]!);
        // `timeout_ms` is added to every tool by the request builder, not declared by this one.
        Assert.Equal(new[] { "document_id" },
            properties.Select(p => p.Key).Except(new[] { "timeout_ms" }).ToArray());
    }

    [Fact]
    public void TheToolIsAReadOfTheBomDomainAndNamesItsLimit()
    {
        var tool = Tool("kompas_get_specification");

        Assert.Equal("bom.get_specification", tool.WorkerCommand);
        Assert.False(tool.IsMutation);
        Assert.True(tool.Behaviour.RequiresDocument);
        // A limit a caller cannot see in the answer is a limit the caller will report as a defect.
        Assert.Contains(".spw", tool.Description);
    }

    /// <summary>PascalCase to the snake_case the contract publishes (<c>SectionNumber</c> →
    /// <c>section_number</c>).</summary>
    private static string Snake(string name)
    {
        var text = new System.Text.StringBuilder();
        foreach (var letter in name)
        {
            if (char.IsUpper(letter) && text.Length > 0)
            {
                text.Append('_');
            }

            text.Append(char.ToLowerInvariant(letter));
        }

        return text.ToString();
    }

    /// <summary>The model read publishes the column block the write answers publish — from the same reader.
    /// </summary>
    /// <remarks>LIMIT: the read cannot be run without KOMPAS — its arguments are <c>[ComImport]</c> interop
    /// types, and such an interface cannot be implemented by a test double — so the wiring is held here by
    /// the source it must keep: the model read fills the three dictionaries with
    /// <c>Api7ColumnPublication(…, model: true, …)</c> and a third column reader is not written. A model row
    /// whose columns came back null is exactly the defect this catches.
    /// History: docs/decisions/bom.md#spec-model-columns</remarks>
    [Fact]
    public void TheModelReadPublishesTheColumnsThroughTheSameReaderTheWriteAnswersUse()
    {
        var source = WithoutComments(File.ReadAllText(Path.Combine(
            RepoRoot, "src", "KompasMcp.Api5Adapter", "Api5Session.Specification.cs")));

        Assert.Contains("Api7ColumnPublication(item, model: true, notes)", source, StringComparison.Ordinal);
        Assert.Contains("Columns = published.Values", source, StringComparison.Ordinal);
        Assert.Contains("ColumnTypes = published.Types", source, StringComparison.Ordinal);
        Assert.Contains("ColumnEditable = published.Editable", source, StringComparison.Ordinal);
    }

    /// <summary>Comments would make the check pass on prose alone, so they are dropped before the search.</summary>
    private static string WithoutComments(string text) =>
        string.Join('\n', text.Split('\n').Select(line => line.Split("//")[0]));

    private static string RepoRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "KompasMcp.sln")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName
                ?? throw new InvalidOperationException("Корень репозитория не найден от каталога теста.");
        }
    }

    private static ToolDefinition Tool(string name) =>
        ToolCatalog.All.SingleOrDefault(t => t.Name == name)
        ?? throw new InvalidOperationException($"Инструмент {name} в каталоге не найден.");
}
