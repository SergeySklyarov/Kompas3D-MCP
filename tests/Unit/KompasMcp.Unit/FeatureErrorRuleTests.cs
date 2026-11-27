using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The one rule that turns a tree feature's own kernel error into a refusal.</summary>
/// <remarks>WHY. A write call that answered true can leave the feature in the tree carrying a non-zero
/// <c>objectError</c> with the body unchanged. The hole order closed that for a hole; every other
/// feature-creating or feature-editing mutation needs the same decision, and it is one rule.
/// History: docs/decisions/adapter-features.md#feature-error-refusal</remarks>
public class FeatureErrorRuleTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(-5)]
    public void NonZeroObjectError_IsARefusal(int code)
    {
        Assert.True(FeatureErrorRule.IsRefusal(code));
    }

    [Fact]
    public void ZeroObjectError_IsNotARefusal()
    {
        Assert.False(FeatureErrorRule.IsRefusal(0));
    }

    /// <summary>An unread state is a named gap: "we could not read it" must never become a refusal.</summary>
    [Fact]
    public void UnreadObjectError_IsNotARefusal()
    {
        Assert.False(FeatureErrorRule.IsRefusal(null));
    }

    /// <summary>The rule and the hole's own verdict must not disagree about the same input.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(null)]
    public void TheHolePolicyAgreesWithTheSharedRule(int? code)
    {
        var effect = HoleEffectPolicy.Evaluate(
            objectError: code, 100d, 100d, facesBefore: 6d, facesAfter: 6d, declaredMismatch: false);

        Assert.Equal(
            FeatureErrorRule.IsRefusal(code),
            effect.Verdict == HoleEffectVerdict.FeatureError);
    }

    /// <summary>A version that sets NO kernel error must still refuse a measured no-change: the second
    /// observable is decisive on its own, and that is the shape the shared rule is asked about.</summary>
    /// <remarks>TEST: the rule the extrusion family asks before answering a created feature.
    /// History: docs/decisions/adapter-features.md#feature-error-refusal</remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public void NoKernelErrorButNoChange_IsARefusal(int? code)
    {
        Assert.True(FeatureErrorRule.IsRefusal(code, changed: false));
    }

    /// <summary>A measured change is not a refusal, and an unread change stays a named gap — the number
    /// of the kernel error decides neither of those.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(null, true)]
    [InlineData(0, null)]
    [InlineData(null, null)]
    public void MeasuredChangeAndUnreadChange_AreNotRefusals(int? code, bool? changed)
    {
        Assert.False(FeatureErrorRule.IsRefusal(code, changed));
    }

    /// <summary>A kernel error refuses even when the body was measured to have moved: the feature is
    /// broken, and the movement is not evidence about the feature that claims it.</summary>
    [Theory]
    [InlineData(32, true)]
    [InlineData(145, null)]
    public void KernelError_RefusesWhateverTheChangeSays(int code, bool? changed)
    {
        Assert.True(FeatureErrorRule.IsRefusal(code, changed));
    }
}
