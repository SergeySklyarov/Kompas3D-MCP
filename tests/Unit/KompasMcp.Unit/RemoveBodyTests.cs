using KompasMcp.Api5Adapter;
using KompasMcp.Contracts;
using KompasMcp.Contracts.Ipc;
using KompasMcp.Host.Catalog;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Input rules, body-set comparison and the published description of body removal.</summary>
public sealed class RemoveBodyTests
{
    private static Api5Session.RemoveBodySignature Body(
        int reference, double volume = 100, int faces = 6, int edges = 12) =>
        new(reference, volume, [0, 0, 0], [10, 10, 10], faces, edges);

    [Fact]
    public void RemoveBody_Threshold_IsTwentyThree()
    {
        Assert.False(Api5Session.RemoveBodyAvailable(null));
        Assert.False(Api5Session.RemoveBodyAvailable("22.0.0.0"));
        Assert.True(Api5Session.RemoveBodyAvailable("23.0.0.0"));
        Assert.True(Api5Session.RemoveBodyAvailable("24.0.7.0"));
        Assert.True(Api5Session.RemoveBodyAvailable("25.0.5.0"));
    }

    [Fact]
    public void RemoveBody_InputRejectsEmptyAndDuplicate()
    {
        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateRemoveBodyCommand(new RemoveBodyCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                BodyRefs = [],
            }));

        Assert.Throws<KompasContractException>(() =>
            Api5Session.ValidateRemoveBodyCommand(new RemoveBodyCommand
            {
                DocumentId = "doc",
                ExpectedRevision = 1,
                BodyRefs = ["body:a", "body:a"],
            }));

        Api5Session.ValidateRemoveBodyCommand(new RemoveBodyCommand
        {
            DocumentId = "doc",
            ExpectedRevision = 1,
            BodyRefs = ["body:a", "body:b"],
        });
    }

    [Fact]
    public void RemoveBody_SetComparison_RequestedGoneAndOthersKept()
    {
        var before = new[] { Body(1), Body(2) };
        var after = new[] { Body(1) };

        var verdict = Api5Session.EvaluateRemoveBodySets(before, new HashSet<int> { 2 }, after);

        Assert.True(verdict.TargetsAbsent);
        Assert.True(verdict.CountMatches);
        Assert.True(verdict.OthersPreserved);
        Assert.Null(verdict.Problem);
    }

    [Fact]
    public void RemoveBody_SetComparison_DetectsChangedOtherAndLeftTarget()
    {
        var before = new[] { Body(1), Body(2) };

        var changed = Api5Session.EvaluateRemoveBodySets(
            before, new HashSet<int> { 2 }, new[] { Body(1, volume: 101) });
        Assert.False(changed.OthersPreserved);
        Assert.Equal("other_body_changed_or_disappeared", changed.Problem);

        var left = Api5Session.EvaluateRemoveBodySets(before, new HashSet<int> { 2 }, before);
        Assert.False(left.TargetsAbsent);
        Assert.False(left.CountMatches);
        Assert.Contains(2, left.LeftTargetReferences);
    }

    [Fact]
    public void RemoveBody_UpdateComparison_AcceptsRestoredBody()
    {
        var before = new[] { Body(1), Body(2) };
        var after = new[] { Body(2), Body(3) };

        var verdict = Api5Session.EvaluateRemoveBodyUpdateSets(
            before, new HashSet<int> { 1 }, new HashSet<int> { 3 }, after);

        Assert.True(verdict.TargetsAbsent);
        Assert.True(verdict.CountMatches);
        Assert.True(verdict.OthersPreserved);
        Assert.Null(verdict.Problem);
    }

    [Fact]
    public void RemoveBody_ReadSet_ComparesRequestedAndReadBack()
    {
        Assert.True(Api5Session.RemoveBodySetReadMatches([1, 2], [2, 1]));
        Assert.True(Api5Session.RemoveBodySetReadMatches([1], [1]));
        Assert.False(Api5Session.RemoveBodySetReadMatches([1, 2], [1]));
        Assert.False(Api5Session.RemoveBodySetReadMatches([1, 2], [1, 2, 2]));
        Assert.False(Api5Session.RemoveBodySetReadMatches([1, 2], [1, 3]));
    }

    [Fact]
    public void RemoveBody_SetReadDecision_ToleratesOnlyRenumberedProvenComposition()
    {
        var before = new[] { Body(1), Body(2) };
        var proven = Api5Session.EvaluateRemoveBodySets(before, new HashSet<int> { 1 }, [Body(2)]);

        Assert.Equal(
            Api5Session.RemoveBodySetReadOutcome.Exact,
            Api5Session.EvaluateRemoveBodySetRead([1], [1], proven));
        Assert.Equal(
            Api5Session.RemoveBodySetReadOutcome.RenumberedSameComposition,
            Api5Session.EvaluateRemoveBodySetRead([1], [9], proven));
        Assert.Equal(
            Api5Session.RemoveBodySetReadOutcome.CountDiffers,
            Api5Session.EvaluateRemoveBodySetRead([1], [9, 8], proven));

        var unproven = Api5Session.EvaluateRemoveBodySets(before, new HashSet<int> { 1 }, before);
        Assert.Equal(
            Api5Session.RemoveBodySetReadOutcome.CompositionNotProven,
            Api5Session.EvaluateRemoveBodySetRead([1], [9], unproven));
    }

    [Fact]
    public void RemoveBody_FeatureDependents_WalkPastAnotherBody()
    {
        (string Name, int Type, IReadOnlyList<int>? Results)[] features =
        [
            ("A", KompasObjectTypes.BossExtrusion, [1]),
            ("B", KompasObjectTypes.BossExtrusion, [2]),
            ("remove", KompasObjectTypes.BodySurfaceRemover, []),
            ("FilletOnB", KompasObjectTypes.Fillet, []),
            ("FilletOnA", KompasObjectTypes.Fillet, []),
        ];

        var scan = Api5Session.RemoveBodyFeatureDependents(features, new HashSet<int> { 1 });

        Assert.True(scan.Complete);
        Assert.DoesNotContain("B", scan.Candidates);
        Assert.DoesNotContain("remove", scan.Candidates);
        Assert.Contains("FilletOnA", scan.Candidates);
        Assert.Contains("FilletOnB", scan.Candidates);
    }

    [Fact]
    public void RemoveBody_FeatureDependents_UnreadBodiesStayCandidatesAndIncomplete()
    {
        (string Name, int Type, IReadOnlyList<int>? Results)[] features =
        [
            ("A", KompasObjectTypes.BossExtrusion, [1]),
            ("Unread", KompasObjectTypes.Fillet, null),
            ("NoBody", KompasObjectTypes.Fillet, []),
        ];

        var scan = Api5Session.RemoveBodyFeatureDependents(features, new HashSet<int> { 1 });

        Assert.False(scan.Complete);
        Assert.Contains("Unread", scan.Candidates);
        Assert.Contains("NoBody", scan.Candidates);
    }

    [Fact]
    public void RemoveBody_FeatureDependents_EverySourceAndMissingTargetAreNamed()
    {
        (string Name, int Type, IReadOnlyList<int>? Results)[] features =
        [
            ("FirstSource", KompasObjectTypes.BossExtrusion, [1]),
            ("SecondSource", KompasObjectTypes.BossExtrusion, [1]),
            ("Fillet", KompasObjectTypes.Fillet, []),
            ("OtherBody", KompasObjectTypes.BossExtrusion, [2]),
        ];

        var scan = Api5Session.RemoveBodyFeatureDependents(features, new HashSet<int> { 1 });
        Assert.True(scan.Complete);
        Assert.Equal(["Fillet"], scan.Candidates);

        var missing = Api5Session.RemoveBodyFeatureDependents(features, new HashSet<int> { 9 });
        Assert.False(missing.Complete);
        Assert.Empty(missing.Candidates);
    }

    [Fact]
    public void RemoveBody_DependentRefusal_UsesClientRefsAndGrammar()
    {
        var scan = new Api5Session.RemoveBodyDependencyScan(
            ["Скругление:1"], true, "тела результатов признаков", "note");

        var error = Api5Session.DependentRefusal(scan, "модели", ["body:a", "body:b"]);

        Assert.Contains("body:a, body:b в модели", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("в в модели", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("107374", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveBody_Description_ExplainsHistoryAndRestore()
    {
        var tool = ToolCatalog.All.Single(candidate => candidate.Name == "kompas_remove_body");

        Assert.Contains("НЕ удаление признака", tool.Description, StringComparison.Ordinal);
        Assert.Contains("историю", tool.Description, StringComparison.Ordinal);
        Assert.Contains("ВОЗВРАЩАЕТ", tool.Description, StringComparison.Ordinal);
        Assert.Contains("confirm_dependents", tool.Description, StringComparison.Ordinal);
        Assert.Contains("object_error=54", tool.Description, StringComparison.Ordinal);
        Assert.Contains("kompas_delete_feature", tool.Description, StringComparison.Ordinal);
        Assert.Contains("remove_body", tool.Description, StringComparison.Ordinal);
        Assert.Contains("включить НЕЛЬЗЯ", tool.Description, StringComparison.Ordinal);
        Assert.Contains("отдельной операцией", tool.Description, StringComparison.Ordinal);
        Assert.Contains("только это тело из оставшихся", tool.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveBody_UpdateDescription_NamesSecondOperationForRemovedBody()
    {
        var tool = ToolCatalog.All.Single(candidate => candidate.Name == "kompas_update_feature");
        var description = tool.InputSchema["properties"]?["body_refs"]?["description"]?
            .GetValue<string>() ?? string.Empty;

        Assert.Contains("включить НЕЛЬЗЯ", description, StringComparison.Ordinal);
        Assert.Contains("отдельной операцией kompas_remove_body", description,
            StringComparison.Ordinal);
        Assert.Contains("указав только его", description, StringComparison.Ordinal);
    }
}
