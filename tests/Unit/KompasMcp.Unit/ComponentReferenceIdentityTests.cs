using KompasMcp.Domain.References;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>One live reference per component: the insert answer and the structure read must name one
/// instance the same way, or the state remembered under one address looks absent from the other.</summary>
/// <remarks>INVARIANT: the rule is <c>ReferenceRegistry.RegisterLive</c> — identity decides, and an
/// unstated identity never merges two instances. The component kind carries one bit the sketch case does
/// not: a NESTED component's id ends with its path, and a reused reference must keep that address.
/// MEASURED: the enumeration registered a fresh reference for every row, so two strings named one
/// inserted instance and each read grew the registry.
/// History: docs/decisions/assembly.md#one-live-reference</remarks>
public class ComponentReferenceIdentityTests
{
    private const string Document = "0123456789abcdef0123456789abcdef";
    private const string Inserted = "000001eac71938d0";
    private const string Twin = "000001eac7193a48";

    /// <summary>INVARIANT: the instance the insert addressed keeps that address on the structure read.</summary>
    [Fact]
    public void SameInstance_SameRevision_KeepsTheReferenceTheInsertMinted()
    {
        var registry = new ReferenceRegistry();
        var inserted = registry.RegisterLive("component", Document, 1, new object(), Inserted).Id;

        var read = registry.RegisterLive("component", Document, 1, new object(), Inserted);

        Assert.Equal(inserted, read.Id);
        Assert.Equal(1, registry.Count);
    }

    /// <summary>INVARIANT: two instances of one file are two objects — a second insert must not be folded
    /// into the first instance's address.</summary>
    [Fact]
    public void TwinInstance_GetsItsOwnReference()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("component", Document, 1, new object(), Inserted).Id;
        var second = registry.RegisterLive("component", Document, 1, new object(), Twin).Id;

        Assert.NotEqual(first, second);
        Assert.Equal(2, registry.Count);
    }

    /// <summary>INVARIANT: a reused nested reference keeps the path that IS its address; a fresh read of
    /// the same nested instance must not hand out the same object under a suffix-less id.</summary>
    [Fact]
    public void NestedReference_KeepsItsPathSuffix()
    {
        var registry = new ReferenceRegistry();
        var path = ComponentPath.Separator + ComponentPath.Format(new[] { 0, 1 });
        var minted = registry.RegisterLive("component", Document, 1, new object(), Inserted, path).Id;

        var reread = registry.RegisterLive("component", Document, 1, new object(), Inserted, path).Id;

        Assert.Equal(minted, reread);
        Assert.EndsWith(path, minted, StringComparison.Ordinal);
    }

    /// <summary>INVARIANT: an unstated identity is not a match — two instances whose COM identity could not
    /// be read stay two addresses, never one.</summary>
    [Fact]
    public void UnstatedIdentity_NeverMergesInstances()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("component", Document, 1, new object(), identity: null).Id;
        var second = registry.RegisterLive("component", Document, 1, new object(), identity: null).Id;

        Assert.NotEqual(first, second);
        Assert.Equal(2, registry.Count);
    }

    /// <summary>INVARIANT: an ordinary revision move re-stamps the reference and the next read finds it;
    /// a rebuild drops it and the next read mints a new address.</summary>
    [Fact]
    public void RevisionMove_ReStampsTheReference_AndInvalidateAllDropsIt()
    {
        var registry = new ReferenceRegistry();
        var inserted = registry.RegisterLive("component", Document, 1, new object(), Inserted).Id;

        registry.RevisionForward(Document, 2, invalidateAll: false);
        Assert.Equal(inserted, registry.RegisterLive("component", Document, 2, new object(), Inserted).Id);

        registry.RevisionForward(Document, 3, invalidateAll: true);
        Assert.NotEqual(inserted,
            registry.RegisterLive("component", Document, 3, new object(), Inserted).Id);
    }
}
