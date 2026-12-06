using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>An answer names a hole mode with the word the caller sends, so a client matches them directly.</summary>
/// <remarks>INVARIANT: the answer word is derived from the contract's single naming policy and the published
/// input set is compared as a SET - a second list of names could drift from the schema.
/// History: docs/decisions/adapter-features.md#hole-mode-word</remarks>
public sealed class EnumWireNameTests
{
    [Fact]
    public void EveryHoleModeAnswerWordIsThePublishedInputWord()
    {
        var schema = ToolCatalog.All.Single(tool => tool.Name == "kompas_hole").InputSchema;
        var properties = (JsonObject)schema["properties"]!;
        var inputWords = ((JsonObject)properties["mode"]!)["enum"]!.AsArray()
            .Select(word => word!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

        var answerWords = Enum.GetValues<HoleMode>().Select(KompJson.EnumName).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(inputWords, answerWords);
    }
}
