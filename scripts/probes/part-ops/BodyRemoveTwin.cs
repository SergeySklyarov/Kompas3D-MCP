using System.Runtime.InteropServices;

namespace PartOpsProbe;

/// <summary>Typed body/surface remover interfaces declared from the installed kAPI7.tlb.</summary>
/// <remarks>INVARIANT: flat vtable order; the probe uses typed slots, not IDispatch. The product has
/// the same layout in its own twin. History: docs/decisions/part-ops.md#remove-body</remarks>
internal static class BodyRemoveTwinIds
{
    public const string SurfaceContainerIid = "2fe3b199-a6b2-4644-9950-f9905250ff0d";
    public const string BodySurfaceRemoversIid = "7c51dd59-1e24-48d6-8782-a79136ddadf0";
    public const string BodySurfaceRemoverIid = "852d67aa-f05c-49dc-8500-9eb7eab936dd";
}

[ComImport]
[Guid(BodyRemoveTwinIds.SurfaceContainerIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface ISurfaceContainerTwin
{
    object get_SurfacePatches();
    object get_FaceRemovers();
    object get_SurfaceSewers();
    object get_NurbsSurfaces();
    object get_RuledSurfaces();
    object get_EquidistantSurfaces();
    object get_TrimmedSurfaces();
    object get_ExtensionSurfaces();
    object get_ExtrusionSurfaces();
    object get_RotatedSurfaces();
    object get_MeshPointsSurfaces();
    object get_CloudPointsSurfaces();
    object get_ImportedSurfaces();
    object get_LoftSurfaces();
    object get_EvolutionSurfaces();
    object get_NurbsSurfacesByCurvesMeshs();
    object get_JointSurfaces();
    object get_RestoredSurfaces();
    object get_FaceMovers();
    object get_ConicSurfaces();
    IBodySurfaceRemoversTwin get_BodySurfaceRemovers();
}

[ComImport]
[Guid(BodyRemoveTwinIds.BodySurfaceRemoversIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IBodySurfaceRemoversTwin
{
    object get_Parent();
    object get_Application();
    object get_Type();
    int get_Reference();
    object get__NewEnum();
    int get_Count();
    object get_Item(object Index);
    IBodySurfaceRemoverTwin get_BodySurfaceRemover(object Index);
    IBodySurfaceRemoverTwin Add();
}

[ComImport]
[Guid(BodyRemoveTwinIds.BodySurfaceRemoverIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IBodySurfaceRemoverTwin
{
    object get_Parent();
    object get_Application();
    object get_Type();
    int get_Reference();
    string get_Name();
    void set_Name(string PVal);
    void set_Hidden(bool PVal);
    bool get_Hidden();
    bool Update();
    bool get_Valid();
    object get_Part();
    object get_ModelObjectType();
    object get_Owner();
    object get_DeletingObjects();
    void set_DeletingObjects(object PVal);
}
