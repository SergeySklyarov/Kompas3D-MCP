using KompasMcp.Contracts;
using KompasMcp.Domain.References;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>One live reference per face or edge: a second read of an unchanged body must return the address
/// the first read issued, and a mutation must still revoke it.</summary>
/// <remarks>INVARIANT: <c>ReferenceForObject</c> is the one route for auxiliary geometry creation,
/// topology rows and face selection. The registry tests hold the key; the source guards keep every
/// issuing site on that route.
/// MEASURED: two reads of an unchanged face or edge wrapper answer the same COM <c>IUnknown</c>, so the
/// existing identity rule can be used without a new one.
/// History: docs/decisions/adapter-sketch.md#topology-reference-identity</remarks>
public sealed class TopologyReferenceIdentityTests
{
    private const string Document = "0123456789abcdef0123456789abcdef";
    private const string Face = "000001eac71938d0";
    private const string Edge = "000001eac7193a48";

    private static readonly string Adapter = Path.Combine(
        RepoRoot(), "src", "KompasMcp.Api5Adapter");

    /// <summary>INVARIANT: two reads of one unchanged face at one revision return one address.</summary>
    [Fact]
    public void SameFace_SameRevision_KeepsTheReference()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("face", Document, 1, new object(), Face).Id;
        var second = registry.RegisterLive("face", Document, 1, new object(), Face).Id;

        Assert.Equal(first, second);
        Assert.Equal(1, registry.Count);
    }

    /// <summary>INVARIANT: two reads of one unchanged edge at one revision return one address.</summary>
    [Fact]
    public void SameEdge_SameRevision_KeepsTheReference()
    {
        var registry = new ReferenceRegistry();
        var first = registry.RegisterLive("edge", Document, 1, new object(), Edge).Id;
        var second = registry.RegisterLive("edge", Document, 1, new object(), Edge).Id;

        Assert.Equal(first, second);
        Assert.Equal(1, registry.Count);
    }

    /// <summary>INVARIANT: different faces and edges are different objects and never share a live address.</summary>
    [Fact]
    public void DistinctFacesAndEdges_GetDistinctReferences()
    {
        var registry = new ReferenceRegistry();
        var face = registry.RegisterLive("face", Document, 1, new object(), Face).Id;
        var edge = registry.RegisterLive("edge", Document, 1, new object(), Edge).Id;

        Assert.NotEqual(face, edge);
        Assert.Equal(2, registry.Count);
    }

    /// <summary>INVARIANT: an ordinary mutation revokes the face and edge addresses bound to the old
    /// revision, and the next read mints a new address rather than reviving the old one.</summary>
    [Fact]
    public void AfterMutation_TopologyReferencesAreRevoked()
    {
        var registry = new ReferenceRegistry();
        var face = registry.RegisterLive("face", Document, 1, new object(), Face).Id;
        var edge = registry.RegisterLive("edge", Document, 1, new object(), Edge).Id;

        registry.RevisionForward(Document, 2, invalidateAll: false);

        Assert.Null(registry.FindLiveByIdentity("face", Document, 2, Face));
        Assert.Null(registry.FindLiveByIdentity("edge", Document, 2, Edge));
        var staleFace = Assert.Throws<KompasContractException>(() => registry.Require(face, Document, 2));
        Assert.Equal(ErrorCodes.StaleReference, staleFace.Code);
        var staleEdge = Assert.Throws<KompasContractException>(() => registry.Require(edge, Document, 2));
        Assert.Equal(ErrorCodes.StaleReference, staleEdge.Code);
        Assert.NotEqual(face, registry.RegisterLive("face", Document, 2, new object(), Face).Id);
        Assert.NotEqual(edge, registry.RegisterLive("edge", Document, 2, new object(), Edge).Id);
    }

    /// <summary>INVARIANT: the auxiliary-geometry creation path registers through the same identity
    /// helper as the enumeration, never through a raw <c>Register</c>.</summary>
    [Fact]
    public void AuxGeometryCreate_RegistersThroughReferenceForObject()
    {
        var body = CodeOnly(MethodBody("Api5Session.AuxGeometry.cs", "public AuxGeometryResult CreateAuxGeometry("));

        Assert.Contains("ReferenceForObject(\"plane\"", body, StringComparison.Ordinal);
        Assert.Contains("ReferenceForObject(\"axis\"", body, StringComparison.Ordinal);
        Assert.Contains("ReferenceForObject(\"point\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("References.Register(", body, StringComparison.Ordinal);
    }

    /// <summary>INVARIANT: topology rows and face selection reuse the live address of the face or edge,
    /// not a fresh one per read.</summary>
    [Theory]
    [InlineData("private FaceRowDto DescribeFace(", "face")]
    [InlineData("private EdgeRowDto DescribeEdge(", "edge")]
    public void TopologyRows_RegisterThroughReferenceForObject(string signature, string kind)
    {
        var body = CodeOnly(MethodBody("Api5Session.Geometry.cs", signature));

        Assert.Contains($"ReferenceForObject(\"{kind}\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain($"References.Register(\"{kind}\"", body, StringComparison.Ordinal);
    }

    /// <summary>INVARIANT: face selection reuses the reference the row it just built carries.</summary>
    [Fact]
    public void FaceSelection_ReusesTheRowReference()
    {
        var body = CodeOnly(MethodBody("Api5Session.Geometry.cs", "private IReadOnlyList<ReferenceDto> ResolveFaces("));

        Assert.Contains("References.Require(row.FaceRef", body, StringComparison.Ordinal);
        Assert.DoesNotContain("References.Register(", body, StringComparison.Ordinal);
    }

    private static string CodeOnly(string body) => string.Join('\n', body
        .Split('\n')
        .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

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
