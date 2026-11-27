using KompasMcp.Domain.Geometry;
using Xunit;

namespace KompasMcp.Unit;

/// <summary>The build mode of an auxiliary plane is decided by its native type, not by the interfaces it
/// answers.</summary>
/// <remarks>TEST: holds the rule the read of a plane rests on. MEASURED: both plane types answer both
/// <c>IPlane3DByOffset</c> and <c>IPlane3DByAngle</c> on one of the supported versions, so a rule derived
/// from the interfaces has no single answer; the native <c>ksObj3dTypeEnum</c> value always has one.
/// DOC: <c>obj3dtype.html</c> - 14 <c>o3d_planeOffset</c>, 15 <c>o3d_planeAngle</c>.
/// History: docs/decisions/adapter-api7.md#plane-mode</remarks>
public class AuxPlaneBuildModeTests
{
    [Fact]
    public void OffsetTypeReadsAsOffset()
    {
        Assert.Equal("offset", AuxPlaneBuildMode.Of(14));
        Assert.Equal(AuxPlaneBuildMode.Offset, AuxPlaneBuildMode.Of(AuxPlaneBuildMode.OffsetType));
    }

    [Fact]
    public void AngleTypeReadsAsAngle()
    {
        Assert.Equal("angle", AuxPlaneBuildMode.Of(15));
        Assert.Equal(AuxPlaneBuildMode.Angle, AuxPlaneBuildMode.Of(AuxPlaneBuildMode.AngleType));
    }

    [Fact]
    public void OtherTypesHaveNoWordInTheRequestVocabulary()
    {
        foreach (var nativeType in new[] { 0, 1, 16, 17, 66, 643 })
        {
            Assert.Null(AuxPlaneBuildMode.Of(nativeType));
        }
    }
}
