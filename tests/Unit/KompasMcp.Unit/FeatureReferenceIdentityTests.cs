using KompasMcp.Contracts;
using KompasMcp.Domain.References;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>One live reference per feature: a second read keeps the address, and a deleted feature
/// cannot hand that address to its replacement.</summary>
/// <remarks>INVARIANT: a feature reference is registered through <c>ReferenceForObject</c> (the
/// <c>RegisterLive</c> route), never through a bare <c>Register</c>. MEASURED: a feature wrapper keeps
/// one COM <c>IUnknown</c> across reads, so the existing identity rule applies.
/// History: docs/decisions/adapter-sketch.md#feature-reference-identity</remarks>
public sealed class FeatureReferenceIdentityTests
{
    private const string Document = "0123456789abcdef0123456789abcdef";
    private const string First = "000001eac71938d0";
    private const string Second = "000001eac7193a48";

    private static readonly string Adapter = Path.Combine(
        RepoRoot(), "src", "KompasMcp.Api5Adapter");

    [Fact]
    public void SameFeature_SameRevision_KeepsTheReference()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("feature", Document, 1, new object(), First).Id;
        var second = registry.RegisterLive("feature", Document, 1, new object(), First).Id;

        Assert.Equal(first, second);
        Assert.Equal(1, registry.Count);
    }

    [Fact]
    public void DistinctFeatures_GetDistinctReferences()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("feature", Document, 1, new object(), First).Id;
        var second = registry.RegisterLive("feature", Document, 1, new object(), Second).Id;

        Assert.NotEqual(first, second);
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public void UnknownIdentity_GetsANewReference()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("feature", Document, 1, new object(), identity: null).Id;
        var second = registry.RegisterLive("feature", Document, 1, new object(), identity: null).Id;

        Assert.NotEqual(first, second);
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public void DeletedFeature_ReferenceIsRefused_AndReplacementGetsAnother()
    {
        var registry = new ReferenceRegistry();
        var original = registry.RegisterLive("feature", Document, 1, new object(), First);
        registry.RevisionForward(Document, 2, invalidateAll: false);
        registry.Invalidate([original.Id]);

        var stale = Assert.Throws<KompasContractException>(
            () => registry.Require(original.Id, Document, 2));
        Assert.Equal(ErrorCodes.StaleReference, stale.Code);
        Assert.Null(registry.FindLiveByIdentity("feature", Document, 2, First));

        var replacement = registry.RegisterLive("feature", Document, 2, new object(), First);
        Assert.NotEqual(original.Id, replacement.Id);
    }

    [Fact]
    public void InvalidatingOneFeature_KeepsAnotherFeatureLive()
    {
        var registry = new ReferenceRegistry();
        var doomed = registry.RegisterLive("feature", Document, 1, new object(), First);
        var survivor = registry.RegisterLive("feature", Document, 1, new object(), Second);

        Assert.Equal(1, registry.Invalidate([doomed.Id]));
        Assert.NotNull(registry.FindLiveByIdentity("feature", Document, 1, Second));
        Assert.Equal(survivor.Id, registry.Require(survivor.Id, Document, 1).Id);
    }

    /// <summary>INVARIANT: every feature issuing site uses the one live-reference helper.</summary>
    [Fact]
    public void FeatureSites_RegisterThroughReferenceForObject()
    {
        foreach (var path in Directory.GetFiles(Adapter, "Api5Session*.cs"))
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("References.Register(\"feature\"", text, StringComparison.Ordinal);
        }
    }

    /// <summary>INVARIANT: the two list reads register through the same live route, including threads.</summary>
    [Fact]
    public void ListFeatures_RegistersBothCollectionsThroughReferenceForObject()
    {
        var body = MethodBody("Api5Session.Geometry.cs", "public IReadOnlyList<FeatureRowDto> ListFeatures(");

        Assert.Contains("ReferenceForObject(\"feature\", document, entity)", body, StringComparison.Ordinal);
        Assert.Contains("ReferenceForObject(\"feature\", document, thread)", body, StringComparison.Ordinal);
    }

    /// <summary>MEASURED: a base extrusion's factory object is not its tree element, so the construction
    /// site resolves the new tree element by identity difference instead of registering the factory object.</summary>
    [Fact]
    public void BaseExtrusion_ResolvesTheNewTreeElementByIdentity()
    {
        var body = MethodBody("Api5Session.Geometry.cs", "public ExtrudeResult Extrude(");

        Assert.Contains("TreeFeatureIdentities(document, KompasObjectTypes.BossExtrusion)", body,
            StringComparison.Ordinal);
        Assert.Contains("FindNewTreeFeature(document, KompasObjectTypes.BossExtrusion, beforeBaseTree)", body,
            StringComparison.Ordinal);
    }

    private static string MethodBody(string file, string signature)
    {
        var text = File.ReadAllText(Path.Combine(Adapter, file));
        var start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"no signature «{signature}» in {file}");
        var open = text.IndexOf('{', start);
        var depth = 0;
        for (var index = open; index < text.Length; index++)
        {
            if (text[index] == '{')
            {
                depth++;
            }
            else if (text[index] == '}' && --depth == 0)
            {
                return text[open..(index + 1)];
            }
        }

        throw new InvalidOperationException($"unbalanced body of «{signature}» in {file}");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KompasMcp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException(
            "KompasMcp.sln not found above " + AppContext.BaseDirectory);
    }
}
