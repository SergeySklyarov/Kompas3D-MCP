using System.Runtime.InteropServices;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace PartOpsProbe;

/// <summary>Typed pipe interfaces declared from the installed kAPI7.tlb for this probe.</summary>
/// <remarks>INVARIANT: flat vtable order; the probe uses typed slots, not IDispatch. The product has the same
/// layout in its own twin. History: docs/decisions/part-ops.md#pipe-element</remarks>
internal static class PipeTwinIds
{
    public const string ModelContainerIid = "2c6e8a0f-edc8-413c-9304-9278817b915b";
    public const string PipeElementsIid = "b93d1aa5-844b-47dc-8b0e-45151e589042";
    public const string PipeElementIid = "9ee80be7-b6e3-4e06-89f1-07feba4f0144";
}

[ComImport]
[Guid(PipeTwinIds.ModelContainerIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IModelContainerTwin
{
    object get_Objects(object Index);
    object get_Sketchs();
    object get_Extrusions();
    object get_Points3D();
    object get_FeaturePatterns();
    object get_SurfaceThickenings();
    object get_Rotateds();
    object get_Scalings3D();
    object get_BilletsObsoletes();
    object get_CopiesGeometry();
    object get_CollectionsGeometry();
    object get_UserObjects();
    object get_Holes3D();
    object get_Chamfers();
    object get_Fillets();
    object get_Inclines();
    object get_Ribs();
    object get_Shells();
    object get_Booleans();
    object get_Cuts();
    object get_Lofts();
    object get_Evolutions();
    object get_UnionsComponents();
    object get_MoldCavities();
    object get_MacroObjects3D();
    object get_BodyRepositions();
    object AddObject(object ObjectType);
    object get_FullFillets();
    object get_WireFrames3D();
    object get_SplitSolids();
    object get_DraftsFromEdges();
    object get_ElementaryBodies();
    IPipeElementsTwin get_PipeElements();
}

[ComImport]
[Guid(PipeTwinIds.PipeElementsIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IPipeElementsTwin
{
    object get_Parent();
    object get_Application();
    object get_Type();
    int get_Reference();
    object get__NewEnum();
    int get_Count();
    object get_Item(object Index);
    IPipeElementTwin get_PipeElement(object Index);
    IPipeElementTwin Add();
}

[ComImport]
[Guid(PipeTwinIds.PipeElementIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IPipeElementTwin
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
    void set_OperationResult(ksOperationResultEnum PVal);
    ksOperationResultEnum get_OperationResult();
    void set_Trajectory(object PVal);
    object get_Trajectory();
    void set_Diameter(double PVal);
    double get_Diameter();
    void set_DiameterBaseObject(object PVal);
    object get_DiameterBaseObject();
    int get_BuildingType();
    void set_BuildingType(int PVal);
    void set_WallDirection(int PVal);
    int get_WallDirection();
    void set_WallThickness(double PVal);
    double get_WallThickness();
    void set_Diameter2(double PVal);
    double get_Diameter2();
    double GetPathLength(ksLengthUnitsEnum Unit);
}
