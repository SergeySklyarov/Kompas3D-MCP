using System.Runtime.InteropServices;
using Kompas6Constants;
using Kompas6Constants3D;
using KompasAPI7;

namespace KompasMcp.Api5Adapter.Api7;

/// <summary>Typed twins of the v25 interfaces whose members the shipped wrapper does not declare.</summary>
/// <remarks>MEASURED: the wrapper is an older snapshot than the installed <c>kAPI7.tlb</c>, so it declares
/// these interfaces without the members v25 documents. The IIDs are the SAME ones the wrapper declares: the
/// vendor appended the members, so a twin is the interface the wrapper would generate from the installed
/// library. INVARIANT: typed vtable calls, never <c>IDispatch</c> (ADR-004); the declaration is FLAT -
/// every member in vtable order, slots 7 + i - and ends at the used member. LIMIT: a later member needs the
/// slots before it added here first. History: docs/decisions/kompas-v25.md#new-members</remarks>
internal static class Api7V25Twin
{
    /// <summary>The IID of <c>IStamp</c>; the same value the shipped wrapper declares.</summary>
    public const string StampIid = "250CE350-7C21-47FD-8FF2-C44A9FF177DF";

    /// <summary>The IID of <c>IThreadsParameters</c>; the same value the shipped wrapper declares.</summary>
    public const string ThreadsParametersIid = "6DBF5262-75A5-4BB9-8EF6-159F204B49D8";

    /// <summary>The IID of <c>IThread</c>; the same value the shipped wrapper declares.</summary>
    public const string ThreadIid = "BC710E4D-A679-40FC-B5AE-16302ABBFEB8";

    /// <summary>The IID of <c>IDimensionText</c>; the same value the shipped wrapper declares.</summary>
    public const string DimensionTextIid = "E0197BA7-C3FB-44A3-9C13-49115A150ED2";
}

/// <summary><c>IStamp</c> as the installed type library declares it, up to <c>TablesGabarits</c> (slot 16).</summary>
/// <remarks>DOC: <c>istamp_tablesgabarits.html</c> - «Габариты таблиц штампа», type <c>VARIANT</c>, read-only.
/// MEASURED: the v25 library puts <c>TablesGabarits</c> at slot 16 and <c>IsCellPresent</c> after it, both
/// appended to the members the wrapper has. History: docs/decisions/kompas-v25.md#new-members</remarks>
[ComImport]
[Guid(Api7V25Twin.StampIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IStampTwin
{
    IKompasAPIObject get_Parent(); // slot 7

    IApplication get_Application(); // slot 8

    KompasAPIObjectTypeEnum get_Type(); // slot 9

    int get_Reference(); // slot 10

    Text get_Text(int Id); // slot 11

    bool Update(); // slot 12

    bool Clear(int Id); // slot 13

    int GetNextColumnId(int Id); // slot 14

    bool get_Crossed(); // slot 15

    object get_TablesGabarits(); // slot 16
}

/// <summary><c>IThreadsParameters</c> as the installed type library declares it, up to <c>Standard</c>
/// (slot 17).</summary>
/// <remarks>DOC: <c>ithreadsparameters_designation.html</c> and <c>ithreadsparameters_standard.html</c> -
/// «Обозначение резьбы» and «Обозначение стандарта», <c>BSTR</c>, read-only, «KOMPAS v25».
/// MEASURED: the v25 library appends <c>Designation</c> (16) and <c>Standard</c> (17) to the members the
/// wrapper has. History: docs/decisions/kompas-v25.md#new-members</remarks>
[ComImport]
[Guid(Api7V25Twin.ThreadsParametersIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IThreadsParametersTwin
{
    bool Init(string StandardFileName, double Diameter, double Pitch); // slot 7

    double get_Diameter(); // slot 8

    void set_Diameter(double PVal); // slot 9

    double get_Pitch(); // slot 10

    void set_Pitch(double PVal); // slot 11

    string get_ThreadStandardFileName(); // slot 12

    double get_InternalDiameterCoefficient(); // slot 13

    double get_ConicalThreadAngle(); // slot 14

    bool get_Internal(); // slot 15

    string get_Designation(); // slot 16

    string get_Standard(); // slot 17
}

/// <summary><c>IThread</c> as the installed type library declares it, up to <c>GetLimitPoints</c>
/// (slot 43).</summary>
/// <remarks>DOC: <c>ithread_getlimitpoints.html</c> - <c>BOOL GetLimitPoints(double* X1, ..., double* Z2)</c>,
/// «Граничные точки на оси резьбы», «KOMPAS v25».
/// MEASURED: the v25 library keeps <c>ThreadFaces</c> at slot 42 - documented and absent from the wrapper -
/// and puts <c>GetLimitPoints</c> AFTER it, so the slot before the published member is declared here even
/// though nothing calls it. ThreadFaces' type is not readable from the help (the v25 page repeats the
/// <c>Lenght</c> text), and for an uncalled slot only its position matters.
/// History: docs/decisions/kompas-v25.md#new-members</remarks>
[ComImport]
[Guid(Api7V25Twin.ThreadIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IThreadTwin
{
    IKompasAPIObject get_Parent(); // slot 7

    IApplication get_Application(); // slot 8

    KompasAPIObjectTypeEnum get_Type(); // slot 9

    int get_Reference(); // slot 10

    string get_Name(); // slot 11

    void set_Name(string PVal); // slot 12

    void set_Hidden(bool PVal); // slot 13

    bool get_Hidden(); // slot 14

    bool Update(); // slot 15

    bool get_Valid(); // slot 16

    Part7 get_Part(); // slot 17

    ksObj3dTypeEnum get_ModelObjectType(); // slot 18

    IFeature7 get_Owner(); // slot 19

    IModelObject get_BaseObject(); // slot 20

    void set_BaseObject(IModelObject PVal); // slot 21

    IModelObject get_InitialBorder(); // slot 22

    void set_InitialBorder(IModelObject PVal); // slot 23

    IModelObject get_FinalBorder(); // slot 24

    void set_FinalBorder(IModelObject PVal); // slot 25

    bool get_AutoLenght(); // slot 26

    void set_AutoLenght(bool PVal); // slot 27

    double get_Lenght(); // slot 28

    void set_Lenght(double PVal); // slot 29

    void set_AutoDiameter(bool PVal); // slot 30

    bool get_AutoDiameter(); // slot 31

    bool get_Direction(); // slot 32

    void set_Direction(bool PVal); // slot 33

    bool get_BaseObjectAdjustment(); // slot 34

    void set_BaseObjectAdjustment(bool PVal); // slot 35

    bool get_BaseObjectAdjustmentOffset1(); // slot 36

    void set_BaseObjectAdjustmentOffset1(bool PVal); // slot 37

    bool get_BaseObjectAdjustmentOffset2(); // slot 38

    void set_BaseObjectAdjustmentOffset2(bool PVal); // slot 39

    bool get_LeftThread(); // slot 40

    void set_LeftThread(bool PVal); // slot 41

    object get_ThreadFaces(); // slot 42

    bool GetLimitPoints(
        out double X1, out double Y1, out double Z1, out double X2, out double Y2, out double Z2); // slot 43
}

/// <summary><c>IDimensionText</c> as the installed type library declares it, up to <c>SignText</c>
/// (slot 52).</summary>
/// <remarks>DOC: <c>idimensiontext_signtext.html</c> - «Произвольный текст, заменяющий знак в размерной
/// надписи», type <c>ITextLine</c>, read-only, «KOMPAS v25».
/// MEASURED: the v25 library appends <c>Width</c> (50), <c>Height</c> (51) and <c>SignText</c> (52) after the
/// members the wrapper has - both preceding slots are documented for v24 and absent from the wrapper, and only
/// their POSITION matters here because nothing calls them.
/// History: docs/decisions/kompas-v25.md#new-members</remarks>
[ComImport]
[Guid(Api7V25Twin.DimensionTextIid)]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IDimensionTextTwin
{
    int get_Style(); // slot 7

    void set_Style(int Result); // slot 8

    int get_Sign(); // slot 9

    void set_Sign(int Result); // slot 10

    string get_SignFont(); // slot 11

    void set_SignFont(string Result); // slot 12

    double get_NominalValue(); // slot 13

    void set_NominalValue(double Result); // slot 14

    bool get_AutoNominalValue(); // slot 15

    void set_AutoNominalValue(bool Result); // slot 16

    bool get_ToleranceOn(); // slot 17

    void set_ToleranceOn(bool Result); // slot 18

    bool get_DeviationOn(); // slot 19

    void set_DeviationOn(bool Result); // slot 20

    ksDimensionDeviationEnum get_DeviationType(); // slot 21

    void set_DeviationType(ksDimensionDeviationEnum Result); // slot 22

    bool get_Rectangle(); // slot 23

    void set_Rectangle(bool Result); // slot 24

    bool get_Underline(); // slot 25

    void set_Underline(bool Result); // slot 26

    ksDimensionTextBracketsEnum get_Brackets(); // slot 27

    void set_Brackets(ksDimensionTextBracketsEnum Result); // slot 28

    ksDimensionTextAlignEnum get_TextAlign(); // slot 29

    void set_TextAlign(ksDimensionTextAlignEnum Result); // slot 30

    TextLine get_Prefix(); // slot 31

    TextLine get_NominalText(); // slot 32

    string get_Tolerance(); // slot 33

    void set_Tolerance(string PVal); // slot 34

    TextLine get_HighDeviation(); // slot 35

    TextLine get_LowDeviation(); // slot 36

    TextLine get_Unit(); // slot 37

    TextLine get_Suffix(); // slot 38

    Text get_TextUnder(); // slot 39

    ksDimTextFormatEnum get_TextFormat(); // slot 40

    void set_TextFormat(ksDimTextFormatEnum PVal); // slot 41

    bool get_HasTolerance(); // slot 42

    void set_HasTolerance(bool Result); // slot 43

    double get_HighDeviationValue(); // slot 44

    double get_LowDeviationValue(); // slot 45

    bool InitDeviations(double HighDeviationValue, double LowDeviationValue); // slot 46

    ksAccuracyEnum get_Accuracy(); // slot 47

    void set_Accuracy(ksAccuracyEnum Result); // slot 48

    int get_AccuracyDecimalsCount(); // slot 49

    double get_Width(); // slot 50

    double get_Height(); // slot 51

    TextLine get_SignText(); // slot 52
}
