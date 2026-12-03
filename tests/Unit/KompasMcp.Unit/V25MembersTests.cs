using System.Text.Json;
using System.Text.Json.Nodes;
using KompasMcp.Contracts;
using KompasMcp.Domain.Applications;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Which version may read a member documented only from KOMPAS v25, and how the answer carries the
/// new optional fields when they are filled and when they are not.</summary>
/// <remarks>TEST: the two branches the adapter takes without COM - "the version is below 25" and "the version
/// is 25" - plus what a v24 answer carries INSTEAD of the value. The COM read itself is covered by the
/// acceptance rows on both versions. History: docs/decisions/kompas-v25.md#new-members</remarks>
public class V25MembersTests
{
    [Theory]
    [InlineData("25.0.5.2780", true)]
    [InlineData("25.0.1.0", true)]
    [InlineData("24.0.7.0", false)]
    [InlineData("23.0.0.0", false)]
    [InlineData("unknown", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Gate_OpensOnlyFromV25(string? version, bool expected) =>
        Assert.Equal(expected, ApplicationVersionGate.V25Members(version));

    [Fact]
    public void Unavailable_NamesTheFieldAndTheVersion()
    {
        var note = ApplicationVersionGate.V25MembersUnavailable(["limit_points", "tables_gabarits"], "24.0.7.0");

        Assert.Contains("limit_points", note);
        Assert.Contains("tables_gabarits", note);
        Assert.Contains("v25", note);
        Assert.Contains("24.0.7.0", note);
    }

    [Fact]
    public void ThreadResult_CarriesTheDesignationAndTheLimitPoints()
    {
        var json = JsonSerializer.Serialize(Answer("M20x2,5", [[0d, 0d, 40d], [0d, 0d, 15d]]), KompJson.Options);
        var result = JsonNode.Parse(json)!.AsObject();

        Assert.Equal("M20x2,5", result["designation"]!.GetValue<string>());
        var points = result["limit_points"]!.AsArray();
        Assert.Equal(2, points.Count);
        Assert.Equal(40d, points[0]![2]!.GetValue<double>());
        Assert.Equal(15d, points[1]![2]!.GetValue<double>());
    }

    [Fact]
    public void ThreadResult_NewFieldsAreNull_NotMissing_WhenTheVersionCannotGiveThem()
    {
        var json = JsonSerializer.Serialize(Answer(null, null), KompJson.Options);
        var result = JsonNode.Parse(json)!.AsObject();

        Assert.True(result.ContainsKey("designation"));
        Assert.True(result.ContainsKey("limit_points"));
        Assert.Null(result["designation"]);
        Assert.Null(result["limit_points"]);
    }

    [Fact]
    public void DimensionReading_CarriesTheSignTextOrNull()
    {
        var withText = JsonSerializer.Serialize(
            new DimensionReadingDto { Kind = "linear", SignText = "2 отв." }, KompJson.Options);
        Assert.Equal("2 отв.", JsonNode.Parse(withText)!["sign_text"]!.GetValue<string>());

        var without = JsonSerializer.Serialize(new DimensionReadingDto { Kind = "linear" }, KompJson.Options);
        var node = JsonNode.Parse(without)!.AsObject();
        Assert.True(node.ContainsKey("sign_text"));
        Assert.Null(node["sign_text"]);
    }

    [Fact]
    public void TitleBlockResult_TablesGabaritsAreOptional()
    {
        var withValues = JsonSerializer.Serialize(
            new GetTitleBlockResult(Array.Empty<TitleBlockCellReadingDto>(), Verification(), [20d, 5d, 205d]),
            KompJson.Options);
        Assert.Equal(3, JsonNode.Parse(withValues)!["tables_gabarits"]!.AsArray().Count);

        var without = JsonSerializer.Serialize(
            new GetTitleBlockResult(
                Array.Empty<TitleBlockCellReadingDto>(), Verification(), null,
                ["tables_gabarits — поле доступно с КОМПАС v25; подключён v24.0.7.0, значения в ответе нет."]),
            KompJson.Options);
        var node = JsonNode.Parse(without)!;
        Assert.True(node.AsObject().ContainsKey("tables_gabarits"));
        Assert.Null(node["tables_gabarits"]);
        Assert.Contains("v25", node["notes"]![0]!.GetValue<string>());
    }

    [Fact]
    public void DimensionList_UnavailableFieldsAreSeparateFromReadNotes()
    {
        var result = new ListDimensionsResult(
            Array.Empty<DimensionReadingDto>(), "route", Array.Empty<string>(),
            ["sign_text — поле доступно с КОМПАС v25; подключён v24.0.7.0, значения в ответе нет."]);
        var json = JsonSerializer.Serialize(result, KompJson.Options);
        var node = JsonNode.Parse(json)!.AsObject();

        Assert.Empty(node["notes"]!.AsArray());
        Assert.Contains("v25", node["unavailable_fields"]![0]!.GetValue<string>());
    }

    private static ThreadResult Answer(
        string? designation, IReadOnlyList<IReadOnlyList<double>>? limitPoints) =>
        new()
        {
            FeatureRef = new ReferenceDto
            {
                Id = "feature:1", Kind = "feature", DocumentId = "doc-1", Revision = 1,
            },
            Family = "thread",
            BaseKind = "edge",
            NominalDiameterMm = 20,
            PitchMm = 2.5,
            LengthMm = 25,
            Internal = false,
            LeftHand = false,
            AutoDiameter = false,
            AutoLength = false,
            VolumeBeforeMm3 = 100,
            VolumeAfterMm3 = 100,
            FacesBefore = 3,
            FacesAfter = 3,
            RevisionBefore = 1,
            RevisionAfter = 2,
            Verification = Verification(),
            Designation = designation,
            Standard = designation is null ? null : string.Empty,
            LimitPoints = limitPoints,
        };

    private static VerificationDto Verification() =>
        new(VerificationLevel.CallReturned, Array.Empty<NamedCheck>(), Array.Empty<string>());
}
