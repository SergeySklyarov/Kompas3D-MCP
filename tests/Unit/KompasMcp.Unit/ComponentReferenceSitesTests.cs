using KompasMcp.Domain.References;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>Every place that issues a <c>component_ref</c> follows one rule: the live reference of the
/// instance, with the address found rather than counted.</summary>
/// <remarks>INVARIANT: <c>CollectLinks</c>, <c>SampleReference</c>, <c>ReadInitialComponentRefs</c> and
/// <c>ReadSteps</c> register through <c>ReferenceRegistry.RegisterLive</c> with the COM identity.
/// LIMIT: the sites take COM objects; the guard reads the method body, the acceptance rows prove the
/// behaviour.
/// History: docs/decisions/assembly.md#one-live-reference</remarks>
public sealed class ComponentReferenceSitesTests
{
    private const string Document = "0123456789abcdef0123456789abcdef";
    private const string Instance = "000001eac71938d0";

    private static readonly string Adapter = Path.Combine(
        RepoRoot(), "src", "KompasMcp.Api5Adapter");

    /// <summary>Site files and the signature of the member that issues <c>component_ref</c>.</summary>
    public static TheoryData<string, string> Sites => new()
    {
        { "Api5Session.Assembly.cs", "private void CollectLinks(" },
        { "Api5Session.Mate.cs", "private string? SampleReference(" },
        { "Api5Session.Pattern.cs", "private IReadOnlyList<ReferenceDto> ReadInitialComponentRefs(" },
        { "Api5Session.Dismantle.cs", "private List<DismantleStepRowDto> ReadSteps(" },
    };

    /// <summary>INVARIANT: one live reference per instance per revision at EVERY issuing site.</summary>
    [Theory]
    [MemberData(nameof(Sites))]
    public void Site_RegistersThroughRegisterLive(string file, string signature)
    {
        var body = CodeOnly(MethodBody(file, signature));

        Assert.Contains("RegisterLive(", body, StringComparison.Ordinal);
        Assert.Contains("ComIdentity.Of(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("References.Register(", body, StringComparison.Ordinal);
    }

    /// <summary>INVARIANT: <c>CollectLinks</c> addresses a component by the address rule of the structure
    /// read, so an excluded instance cannot shift a later component's address onto a neighbour.</summary>
    [Fact]
    public void CollectLinks_FindsTheAddressInsteadOfCountingRows()
    {
        var body = CodeOnly(MethodBody("Api5Session.Assembly.cs", "private void CollectLinks("));

        Assert.Contains("AddressOf(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("links.Count", body, StringComparison.Ordinal);
    }

    /// <summary>INVARIANT: the sites share kind and identity, so whichever answers second hands back the
    /// address the first one minted - one instance never gets two live strings.</summary>
    [Fact]
    public void AnyIssuingSite_ReissuesTheReferenceTheFirstOneMinted()
    {
        var registry = new ReferenceRegistry();
        var minted = registry.RegisterLive("component", Document, 1, new object(), Instance).Id;

        var fromLinks = registry.RegisterLive("component", Document, 1, new object(), Instance);
        var fromSample = registry.RegisterLive("component", Document, 1, new object(), Instance);
        var fromPattern = registry.RegisterLive("component", Document, 1, new object(), Instance);
        var fromStep = registry.RegisterLive("component", Document, 1, new object(), Instance);

        Assert.All(new[] { fromLinks, fromSample, fromPattern, fromStep },
            reference => Assert.Equal(minted, reference.Id));
        Assert.Equal(1, registry.Count);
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
