using KompasMcp.Contracts;
using KompasMcp.Domain.Documents;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The two pure rules behind <c>kompas_import_step</c>: which ids the answer names and what a
/// failed route is allowed to leave behind.</summary>
/// <remarks>WHY. A client could not address the document an import had just created: the answer carried
/// a raw COM handle ("0x13B95153910") instead of a host document id, and a refused import left
/// registrations the refusal never named. Both are decided here, away from COM, so the rules are held by
/// tests rather than by a live run.
/// History: docs/decisions/adapter-core.md#import-step-contract</remarks>
public class ImportStepContractTests
{
    private static readonly string[] None = Array.Empty<string>();

    /// <summary>The answer names what the registry GAINED — the ids kompas_list_documents issues, which
    /// are the ones every document-addressing tool accepts.</summary>
    [Fact]
    public void CreatedDocumentIds_AreTheRegistryDiff()
    {
        var created = ImportStepContract.CreatedDocumentIds(
            registeredBefore: new[] { "aaaa", "bbbb" },
            registeredAfter: new[] { "aaaa", "bbbb", "cccc" });

        Assert.Equal(new[] { "cccc" }, created);
    }

    /// <summary>Nothing gained is an empty list, never a substituted handle: a failed import must not
    /// name a document it did not create.</summary>
    [Fact]
    public void CreatedDocumentIds_AreEmptyWhenTheRegistryDidNotGrow()
    {
        var created = ImportStepContract.CreatedDocumentIds(
            registeredBefore: new[] { "aaaa", "bbbb" },
            registeredAfter: new[] { "aaaa", "bbbb" });

        Assert.Empty(created);
    }

    /// <summary>The order is deterministic and duplicates collapse, so two runs over the same registry
    /// answer the same list.</summary>
    [Fact]
    public void CreatedDocumentIds_AreOrderedAndDeduplicated()
    {
        var created = ImportStepContract.CreatedDocumentIds(
            registeredBefore: None,
            registeredAfter: new[] { "cccc", "aaaa", "cccc", "bbbb" });

        Assert.Equal(new[] { "aaaa", "bbbb", "cccc" }, created);
    }

    /// <summary>A document a failed route created but could not remove is what forces
    /// <c>partial_effects = true</c>; everything it did remove is not named.</summary>
    [Fact]
    public void DocumentsLeftOpen_AreCreatedMinusRemoved()
    {
        var left = ImportStepContract.DocumentsLeftOpen(
            created: new[] { "aaaa", "bbbb" },
            removed: new[] { "aaaa" });

        Assert.Equal(new[] { "bbbb" }, left);
    }

    /// <summary>Everything removed — the normal case — leaves nothing to name, so the refusal may
    /// honestly answer <c>partial_effects = false</c>.</summary>
    [Fact]
    public void DocumentsLeftOpen_AreEmptyWhenEverythingWasRemoved()
    {
        var left = ImportStepContract.DocumentsLeftOpen(
            created: new[] { "aaaa", "bbbb" },
            removed: new[] { "aaaa", "bbbb" });

        Assert.Empty(left);
    }

    /// <summary>A removal of something that was never created does not invent a leftover, and the order
    /// is deterministic here too.</summary>
    [Fact]
    public void DocumentsLeftOpen_IgnoreForeignRemovals()
    {
        var left = ImportStepContract.DocumentsLeftOpen(
            created: new[] { "cccc", "aaaa" },
            removed: new[] { "zzzz" });

        Assert.Equal(new[] { "aaaa", "cccc" }, left);
    }

    /// <summary>The caller's expectation is checked against the READ kind: a part imported as a part
    /// passes, and the check carries both numbers so the answer is not a bare boolean.</summary>
    [Fact]
    public void DesiredKindCheck_PassesWhenTheReadKindMatches()
    {
        var check = ImportStepContract.DesiredKindCheck("part", DocumentKind.Part);

        Assert.NotNull(check);
        Assert.True(check.Passed);
        Assert.Equal("part", check.Observed);
        Assert.Equal("part", check.Expected);
    }

    /// <summary>A mismatch is a FAILED check, not a refusal: the imported document exists, and the check
    /// names what was read instead of the expectation alone.</summary>
    [Fact]
    public void DesiredKindCheck_FailsWhenTheReadKindDiffers()
    {
        var check = ImportStepContract.DesiredKindCheck("assembly", DocumentKind.Part);

        Assert.NotNull(check);
        Assert.False(check.Passed);
        Assert.Equal("part", check.Observed);
        Assert.Equal("assembly", check.Expected);
    }

    /// <summary><c>auto</c> declares no expectation, so no check is published — an unperformed check
    /// must not be reported as a passed one.</summary>
    [Fact]
    public void DesiredKindCheck_IsAbsentForAuto()
    {
        Assert.Null(ImportStepContract.DesiredKindCheck("auto", DocumentKind.Part));
        Assert.Null(ImportStepContract.DesiredKindCheck(null, DocumentKind.Part));
    }

    /// <summary>A document with components and no bodies of its own is an ASSEMBLY structure, and asking
    /// for a part is then a FAILED check that names the assembly — never a passed "it matched".</summary>
    /// <remarks>MEASURED: `kompas_import_step` with `desired_kind=part` on a STEP that carries an assembly
    /// answered `passed = true` for a document holding 35 components; the check compared the request with
    /// the creation branch instead of the document. History:
    /// docs/decisions/adapter-core.md#import-step-assembly-kind</remarks>
    [Fact]
    public void DesiredKindCheck_OnAnAssemblyStructureFailsForAPartRequest()
    {
        Assert.True(ImportStepContract.IsAssemblyStructure(bodyCount: 0, componentCount: 35));

        var check = ImportStepContract.DesiredKindCheck("part", DocumentKind.Assembly);

        Assert.NotNull(check);
        Assert.False(check.Passed);
        Assert.Equal("assembly", check.Observed);
        Assert.Equal("part", check.Expected);
    }

    /// <summary>A document with bodies of its own is a part even when it also holds inserted components:
    /// the bodies are what the caller asked to import.</summary>
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(1, 3, false)]
    [InlineData(0, 1, true)]
    [InlineData(0, 0, false)]
    public void IsAssemblyStructure_NeedsComponentsAndNoBodies(int bodies, int components, bool expected)
    {
        Assert.Equal(expected, ImportStepContract.IsAssemblyStructure(bodies, components));
    }
}
