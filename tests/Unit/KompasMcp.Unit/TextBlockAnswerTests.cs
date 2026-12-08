using System.Text.Json;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Host;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The text block is what the model reads: Russian text must arrive as text, not as
/// <c>\uXXXX</c>, and the block must stay a lossless twin of <c>structuredContent</c>.</summary>
/// <remarks>TEST: the models read text blocks only, so one escaped letter costs four to six tokens and
/// hides the answer's own message. History: docs/decisions/host.md#text-block-unescaped</remarks>
public class TextBlockAnswerTests
{
    private static ResultEnvelope<JsonNode?> Succeeded(JsonNode? result) => new()
    {
        Status = OperationStatus.Succeeded,
        OperationId = "00000000000000000000000000000001",
        Result = result,
        Verification = new VerificationDto(VerificationLevel.CallReturned, Array.Empty<NamedCheck>(), Array.Empty<string>()),
    };

    /// <summary>The envelope part of the text block: everything after the one summary line.</summary>
    private static string Payload(Program.ToolAnswer answer) => answer.Text.Split('\n', 2)[1];

    [Fact]
    public void CyrillicIsWrittenAsText_AndTheSizeRecordMeasuresTheWin()
    {
        var answer = Program.BuildAnswer(Succeeded(new JsonObject { ["material"] = "Сталь 45" }), "kompas_read_material");

        Assert.Contains("Сталь 45", answer.Text);
        Assert.DoesNotContain("\\u", answer.Text, StringComparison.Ordinal);
        Assert.Equal(answer.Text.Length, answer.TextChars);
        Assert.True(answer.TextCharsEscaped > answer.TextChars, "the escaped length must show the cost of the default encoder");
    }

    [Fact]
    public void ParsedTextBlockEqualsStructuredContent_KeyOrderNullsAndNumberTokensIncluded()
    {
        var result = JsonNode.Parse("""{"zulu":null,"alpha":12.50,"huge":1E+21,"nested":{"b":false,"a":[]}}""")!;
        var answer = Program.BuildAnswer(Succeeded(result), "kompas_health");

        var payload = Payload(answer);
        Assert.Equal(payload, answer.Structured.RootElement.GetRawText());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(payload), JsonNode.Parse(answer.Structured.RootElement.GetRawText())));
        Assert.Contains("\"alpha\":12.50", payload, StringComparison.Ordinal);
        Assert.Contains("\"huge\":1E+21", payload, StringComparison.Ordinal);
        Assert.True(
            payload.IndexOf("\"zulu\"", StringComparison.Ordinal) < payload.IndexOf("\"alpha\"", StringComparison.Ordinal),
            "the wire order of the keys must survive");
    }

    [Fact]
    public void QuotesBackslashesControlsSeparatorsEmojiAndMarkup_SurviveTheTextBlock()
    {
        var values = new JsonObject
        {
            ["quote"] = "он сказал \"да\"",
            ["backslash"] = @"C:\work\X",
            ["controls"] = "line\nbreak\ttab\u0001end",
            ["separators"] = "before\u2028middle\u2029after",
            ["emoji"] = "сталь 😀 45",
            ["markup"] = "<b>&'\"</b>",
        };

        var answer = Program.BuildAnswer(Succeeded(values.DeepClone()), "kompas_health");
        var payload = Payload(answer);

        // A control character must be escaped inside the string, or the JSON is not JSON.
        Assert.DoesNotContain('\u0001', payload);
        using var document = JsonDocument.Parse(payload);
        var result = document.RootElement.GetProperty("result");
        foreach (var pair in values)
        {
            Assert.Equal(pair.Value!.GetValue<string>(), result.GetProperty(pair.Key).GetString());
        }

        // BMP text stays itself; an astral character is written as a valid surrogate escape pair,
        // which the parse above already proved by returning the value unchanged.
        Assert.Contains("он сказал", payload, StringComparison.Ordinal);
        Assert.Contains("<b>&'", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageTravelsAsBytes_AndNeverInsideTheTextOrTheStructure()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var base64 = Convert.ToBase64String(bytes);
        var result = new JsonObject
        {
            ["image_base64"] = base64,
            ["mime_type"] = "image/png",
            ["size_bytes"] = bytes.Length,
        };

        var answer = Program.BuildAnswer(Succeeded(result), "kompas_export_image");

        Assert.Equal(bytes, answer.Image);
        Assert.Equal("image/png", answer.ImageMimeType);
        Assert.DoesNotContain(base64, answer.Text, StringComparison.Ordinal);
        var structured = answer.Structured.RootElement.GetProperty("result");
        Assert.False(structured.TryGetProperty("image_base64", out _));
        Assert.Equal("image/png", structured.GetProperty("mime_type").GetString());
    }
}
