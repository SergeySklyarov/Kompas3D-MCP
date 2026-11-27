namespace KompasMcp.Domain.Geometry;

/// <summary>How an auxiliary plane was BUILT, decided by the native object type alone.</summary>
/// <remarks>INVARIANT: the mode follows the documented <c>ksObj3dTypeEnum</c> value of the object, never the
/// set of interfaces it happens to answer. MEASURED: on one of the two supported versions an offset plane
/// AND an angled plane answer BOTH <c>IPlane3DByOffset</c> and <c>IPlane3DByAngle</c>, and the member of the
/// foreign interface answers WITHOUT an error, reading 0 — so a read that takes the first answering
/// interface describes an offset plane as a tilted one and reports its offset as "not read".
/// DOC: <c>obj3dtype.html</c> - «o3d_planeOffset» = 14, «o3d_planeAngle» = 15.
/// LIMIT: the other construction ways have no word in the request vocabulary and stay <c>null</c>; a
/// substituted word would be a guess about the model.
/// History: docs/decisions/adapter-api7.md#plane-mode</remarks>
public static class AuxPlaneBuildMode
{
    /// <summary><c>o3d_planeOffset</c> - «смещённая плоскость».</summary>
    public const int OffsetType = 14;

    /// <summary><c>o3d_planeAngle</c> - «плоскость под углом».</summary>
    public const int AngleType = 15;

    /// <summary>The word of an offset plane, as the request vocabulary spells it.</summary>
    public const string Offset = "offset";

    /// <summary>The word of an angled plane, as the request vocabulary spells it.</summary>
    public const string Angle = "angle";

    /// <summary>The mode word for a native type, or <c>null</c> when the type is outside the vocabulary.</summary>
    public static string? Of(int nativeType) => nativeType switch
    {
        OffsetType => Offset,
        AngleType => Angle,
        _ => null,
    };
}
