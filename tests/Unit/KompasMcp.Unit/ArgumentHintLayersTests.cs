using System.Text.Json.Nodes;
using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Domain.Geometry;
using KompasMcp.Domain.References;
using KompasMcp.Host.Catalog;
using KompasMcp.Host.Scenarios;
using KompasMcp.Worker;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The same nearest-name hint reaches the Domain, Worker and adapter refusals.</summary>
/// <remarks>INVARIANT: a list of allowed names is machine-readable and a hint never crosses the vocabulary
/// of another mode; a dangerous checkpoint action carries no value hint.
/// History: docs/decisions/contracts.md#did-you-mean</remarks>
public class ArgumentHintLayersTests
{
    static ArgumentHintLayersTests()
    {
        // The adapter is built against the vendor interop without copying it: resolve it from the
        // installation before any adapter type initializer touches an interop type.
        Assert.True(
            KompasInteropResolver.TryInstall(out var failure),
            "интероп КОМПАС не найден: " + failure);
    }

    private static string[] Strings(object? value) =>
        Assert.IsAssignableFrom<IEnumerable<string>>(value).ToArray();

    [Fact]
    public void Domain_FieldOfAnotherSketchKind_ListsTheAllowedFieldsWithoutAHint()
    {
        var failure = Assert.Throws<KompasContractException>(() =>
            SketchValidation.Validate(new SketchEntityDto
            {
                Kind = SketchEntityKind.Rectangle,
                EndMm = new double[] { 10, 10 },
            }));

        Assert.Equal(new[] { "end_mm" }, Strings(failure.Details!["foreign_fields"]));
        Assert.Contains("width_mm", Strings(failure.Details!["allowed_fields"]));
        Assert.False(failure.Details!.ContainsKey("did_you_mean"));
    }

    [Fact]
    public void Worker_UnknownCheckpointAction_IsDangerousAndHasNoValueHint()
    {
        var failure = CommandDispatcher.UnknownCheckpointAction("dropp");

        Assert.Equal(new[] { "create", "restore", "drop" }, Strings(failure.Details!["allowed"]));
        Assert.False(failure.Details!.ContainsKey("did_you_mean"));
    }

    [Fact]
    public void Worker_UnknownExternalPartsMode_HasAHint()
    {
        var command = new CheckpointCommand
        {
            OperationId = "op",
            Action = "create",
            ExternalParts = "copyy",
        };

        var failure = Assert.Throws<KompasContractException>(() =>
            CommandDispatcher.CheckpointExternalParts(command, DocumentKind.Assembly));

        Assert.Equal(new[] { "copy" }, Strings(failure.Details!["did_you_mean"]));
        Assert.Equal(new[] { "copy", "read_only" }, Strings(failure.Details!["allowed"]));
    }

    [Fact]
    public void Worker_FieldOfAnotherCheckpointAction_ListsAllowedFieldsWithoutAHint()
    {
        var command = new CheckpointCommand
        {
            OperationId = "op",
            Action = "restore",
            Label = "not for restore",
        };

        var failure = Assert.Throws<KompasContractException>(() =>
            CommandDispatcher.RejectForeign(command, "restore"));

        Assert.Equal("label", failure.Details!["field"]);
        Assert.Equal("restore", failure.Details["action"]);
        Assert.Equal(
            new[] { "checkpoint_id", "document_id", "reopen" },
            Strings(failure.Details["allowed_fields"]));
        Assert.False(failure.Details!.ContainsKey("did_you_mean"));
    }

    [Fact]
    public void Adapter_AuxGeometryFieldOfAnotherMode_ListsTheModeVocabularyWithoutAHint()
    {
        var command = new CreateAuxGeometryCommand
        {
            DocumentId = "doc",
            ExpectedRevision = 1,
            Kind = "plane",
            Mode = "offset",
            AngleDeg = 15,
        };
        var allowed = new[]
        {
            "document_id", "expected_revision", "kind", "mode", "offset_mm", "direction",
            "base_plane", "base_face_ref", "name",
        };

        var failure = Assert.Throws<KompasContractException>(() =>
            Api5Session.RejectForeignFields(command, allowed));

        Assert.Equal(new[] { "angle_deg" }, Strings(failure.Details!["foreign_fields"]));
        Assert.Equal(allowed, Strings(failure.Details!["allowed_fields"]));
        Assert.False(failure.Details!.ContainsKey("did_you_mean"));
    }

    [Fact]
    public void Adapter_DraftFieldOfAnotherFamily_ListsTheDraftVocabularyWithoutAHint()
    {
        var command = new UpdateFeatureCommand
        {
            FeatureRef = "feature",
            ExpectedRevision = 1,
            RadiusMm = 5,
        };

        var failure = Assert.Throws<KompasContractException>(() =>
            Api5Session.RejectForeignDraftEditFields(command));

        Assert.Contains("radius_mm", Strings(failure.Details!["foreign_fields"]));
        Assert.Equal(
            new[] { "angle_deg", "direction", "face_refs", "base_face_ref", "base_plane" },
            Strings(failure.Details!["allowed_fields"]));
        Assert.False(failure.Details!.ContainsKey("did_you_mean"));
    }

    [Fact]
    public void Adapter_HoleFieldOfAnotherMode_ListsOwnFieldsAndHintsOnlyAtThatVocabulary()
    {
        var foreign = Assert.Throws<KompasContractException>(() =>
            Api5Session.RejectForeignHoleEditField("through_conic", "depth_mm", 5));
        Assert.Equal(new[] { "diameter_mm", "conic_angle_deg" }, Strings(foreign.Details!["allowed_fields"]));
        Assert.False(foreign.Details!.ContainsKey("did_you_mean"));

        var typo = Assert.Throws<KompasContractException>(() =>
            Api5Session.RejectForeignHoleEditField("through_conic", "conic_angle_de", 5));
        Assert.Equal(new[] { "conic_angle_deg" }, Strings(typo.Details!["did_you_mean"]));
    }

    [Fact]
    public void UnknownVariableName_ShowsAvailableNamesAndHint()
    {
        var details = Api5Session.VariableNameDetails(
            "lenght_mm", "doc", new[] { "length_mm", "radius_mm" });

        Assert.Equal(new[] { "length_mm", "radius_mm" }, Strings(details["available_names"]));
        Assert.Equal(new[] { "length_mm" }, Strings(details["did_you_mean"]));
    }

    [Fact]
    public void UnknownVariableName_WithMoreThanTwentyVariables_PublishesOnlyTheHint()
    {
        var names = Enumerable.Range(0, 20).Select(index => $"var{index}").Append("length_mm").ToArray();

        var details = Api5Session.VariableNameDetails("lenght_mm", "doc", names);

        Assert.False(details.ContainsKey("available_names"));
        Assert.Equal(new[] { "length_mm" }, Strings(details["did_you_mean"]));
    }

    [Fact]
    public void StaleReference_NamesTheKindAndTheRevisions()
    {
        const string document = "0123456789abcdef0123456789abcdef";
        var registry = new ReferenceRegistry();
        var id = registry.Register("face", document, 2, payload: new object()).Id;

        var failure = Assert.Throws<KompasContractException>(() =>
            registry.Require(id, document, 4));

        Assert.Equal(ErrorCodes.StaleReference, failure.Code);
        Assert.Equal("face", failure.Details!["reference_kind"]);
        Assert.Equal(2L, Convert.ToInt64(failure.Details!["reference_revision"]));
        Assert.Equal(4L, Convert.ToInt64(failure.Details!["current_revision"]));
    }

    [Fact]
    public void StaleReference_RevokedByRebuild_StillNamesTheKindAndRevisions()
    {
        const string document = "0123456789abcdef0123456789abcdef";
        var registry = new ReferenceRegistry();
        var id = registry.Register("face", document, 5, payload: new object()).Id;
        registry.RevisionForward(document, 6, invalidateAll: true);

        var failure = Assert.Throws<KompasContractException>(() =>
            registry.Require(id, document, 6));

        Assert.Equal(ErrorCodes.StaleReference, failure.Code);
        Assert.Equal("face", failure.Details!["reference_kind"]);
        Assert.Equal(5L, Convert.ToInt64(failure.Details!["reference_revision"]));
        Assert.Equal(6L, Convert.ToInt64(failure.Details!["current_revision"]));
    }

    [Fact]
    public void StaleReference_NeverIssued_NamesKindOnlyWhenThePrefixIsKnown()
    {
        const string document = "0123456789abcdef0123456789abcdef";
        var registry = new ReferenceRegistry();

        var known = Assert.Throws<KompasContractException>(() =>
            registry.Require("face:00000000000000000000000000000000", document, 3));
        Assert.Equal("face", known.Details!["reference_kind"]);
        Assert.False(known.Details.ContainsKey("reference_revision"));

        var unknown = Assert.Throws<KompasContractException>(() =>
            registry.Require("bogus:00000000000000000000000000000000", document, 3));
        Assert.False(unknown.Details!.ContainsKey("reference_kind"));
    }

    [Fact]
    public void RevokedReferences_AreBounded_OldestFallsBackToThePrefixKind()
    {
        var registry = new ReferenceRegistry();
        var ids = new string[ReferenceRegistry.RevokedLimit + 1];
        for (var index = 0; index < ids.Length; index++)
        {
            var document = "0123456789abcdef0123456789abcde" + index.ToString("x3");
            ids[index] = registry.Register("face", document, 7, payload: index).Id;
            registry.InvalidateDocument(document);
        }

        var evicted = Assert.Throws<KompasContractException>(() =>
            registry.Require(ids[0], "0123456789abcdef0123456789abcdef", 8));
        Assert.Equal("face", evicted.Details!["reference_kind"]);
        Assert.False(evicted.Details.ContainsKey("reference_revision"));

        var kept = Assert.Throws<KompasContractException>(() =>
            registry.Require(ids[^1], "0123456789abcdef0123456789abcdef", 8));
        Assert.Equal(7L, Convert.ToInt64(kept.Details!["reference_revision"]));
    }

    [Fact]
    public async Task ScenarioUnknownStepTool_UsesTheSameNearestIdsAsKompasRun()
    {
        const string parent = "35fc1d4a-58a4-441c-91dc-108426c0ce5a";
        const string document = "0123456789abcdef0123456789abcdef";
        const string wrong = "kompas_creat_sketch";
        var calls = new List<string>();
        var runner = new ScenarioRunner(@"C:\temp\control", (tool, _, _, _) =>
        {
            calls.Add(tool);
            return Task.FromResult(new ResultEnvelope<JsonNode?> { Status = OperationStatus.Failed });
        });
        var plan = new JsonObject
        {
            ["scenario_version"] = 1,
            ["document_id"] = document,
            ["operation_id"] = parent,
            ["on_error"] = "stop",
            ["checkpoint_policy"] = "none",
            ["steps"] = new JsonArray(new JsonObject
            {
                ["step_id"] = "s1",
                ["tool"] = wrong,
                ["arguments"] = new JsonObject(),
            }),
        };

        var answer = await runner.RunAsync(plan, CancellationToken.None);

        Assert.Equal(OperationStatus.Failed, answer.Status);
        var ids = answer.Error!.Details!["nearest_ids"]!.AsArray()
            .Select(node => node!.GetValue<string>())
            .ToArray();
        Assert.Equal(CompactCatalog.NearestIds(wrong), ids);
        Assert.Empty(calls);
    }
}
