using KompasMcp.Domain.References;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>What a document close does with the payloads of its references.</summary>
/// <remarks>INVARIANT: every dropped payload is offered to the owner exactly once, while the document
/// is still alive. A COM wrapper left to the finalizer is released after the document is gone and the
/// kernel answers that release with an access violation. MEASURED: one Windows Application Error per
/// session in the part_fillet group, on a call that still succeeded.
/// History: docs/decisions/part-ops.md#document-reference-release</remarks>
public class ReferenceReleaseTests
{
    private const string First = "11111111111111111111111111111111";
    private const string Second = "22222222222222222222222222222222";

    [Fact]
    public void InvalidateDocument_OffersEachDistinctPayloadOnce()
    {
        var registry = new ReferenceRegistry();
        var shared = new object();
        var unique = new object();
        var foreign = new object();
        registry.Register("face", First, 1, shared);
        registry.Register("edge", First, 1, shared);
        registry.Register("feature", First, 1, unique);
        registry.Register("face", Second, 1, foreign);
        var released = new List<object?>();

        var dropped = registry.InvalidateDocument(First, released.Add);

        Assert.Equal(3, dropped);
        Assert.Equal(2, released.Count);
        Assert.Contains(shared, released);
        Assert.Contains(unique, released);
        Assert.DoesNotContain(foreign, released);
        Assert.Equal(1, registry.Count);
    }

    [Fact]
    public void InvalidateDocument_WithoutRelease_StillDropsTheReferences()
    {
        var registry = new ReferenceRegistry();
        registry.Register("face", First, 1, new object());

        Assert.Equal(1, registry.InvalidateDocument(First));
        Assert.Equal(0, registry.Count);
    }
}
