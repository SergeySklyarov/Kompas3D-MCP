using KompasMcp.Contracts;
using KompasMcp.Domain.Interference;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>INVARIANT: the interference answer's level and checks describe what the kernel actually
/// answered — a pair nobody answered is named and withholds the geometry level from the whole answer.</summary>
/// <remarks>MEASURED defect (customer SSZ2, KMCP-03): both calls were answered by the kernel
/// (<c>itBody</c>, then "no intersection" with a 10 mm gap) while the envelope said
/// <c>verification.level=argument_validated</c> with the single check <c>host_validation</c>.
/// History: docs/decisions/assembly.md#interference-verification</remarks>
public sealed class InterferenceVerificationTests
{
    private static InterferencePairDto Pair(bool? intersecting, string basis = "kernel_intersection_result") =>
        new("a", "b", intersecting, intersecting == true ? true : null,
            Array.Empty<InterferenceHitDto>(), basis);

    [Fact]
    public void KernelAnsweredPairsAreGeometryChecked()
    {
        var (level, checks, unverified) = InterferenceVerification.Build([Pair(true), Pair(false)]);

        Assert.Equal(VerificationLevel.GeometryChecked, level);
        Assert.All(checks, check => Assert.True(check.Passed));
        Assert.Empty(unverified);
    }

    [Fact]
    public void UnknownPairWithholdsTheLevelAndIsNamed()
    {
        var (level, checks, unverified) = InterferenceVerification.Build(
            [Pair(true), Pair(null, InterferenceRules.FailedBasis)]);

        Assert.Equal(VerificationLevel.CallReturned, level);
        Assert.False(checks[1].Passed);
        Assert.Contains(unverified, aspect => aspect.StartsWith(InterferenceVerification.PairUnknownPrefix,
            StringComparison.Ordinal) && aspect.Contains("«a»/«b»"));
    }

    [Fact]
    public void EmptyAnswerIsNotGeometryChecked()
    {
        var (level, checks, unverified) = InterferenceVerification.Build([]);

        Assert.Equal(VerificationLevel.CallReturned, level);
        Assert.Empty(checks);
        Assert.Empty(unverified);
    }
}
