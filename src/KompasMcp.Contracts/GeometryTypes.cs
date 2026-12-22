using System.Text.Json.Serialization;

namespace KompasMcp.Contracts;

public enum SketchEntityKind
{
    Line,
    Point,
    Circle,
    Arc,
    Rectangle,
    Polyline,
    Spline,
}

/// <summary>Sketch primitive in sketch-local millimetres (spec 2.6). Each variant uses only the fields its <see
/// cref="SketchEntityKind"/> needs; the validator rejects the rest so a circle cannot quietly carry an ignored <see
/// cref="EndMm"/>.</summary>
public sealed record SketchEntityDto
{
    public required SketchEntityKind Kind { get; init; }

    /// <summary>line/polyline start or vertex; rectangle lower-left corner.</summary>
    public IReadOnlyList<double>? StartMm { get; init; }

    /// <summary>line end point.</summary>
    public IReadOnlyList<double>? EndMm { get; init; }

    /// <summary>circle/arc centre; rectangle centre (its sides are parallel to the sketch axes).</summary>
    public IReadOnlyList<double>? CenterMm { get; init; }

    public double? RadiusMm { get; init; }

    /// <summary>Arc start angle, degrees, CCW from +X of the sketch frame.</summary>
    public double? StartDeg { get; init; }

    /// <summary>Arc sweep in degrees. Negative means clockwise — the sign is meaningful and must be preserved by the
    /// adapter (spec 2.6).</summary>
    public double? SweepDeg { get; init; }

    /// <summary>Arc by END POINTS: the start point on the circle. An alternative to <see cref="StartDeg"/> and
    /// <see cref="SweepDeg"/> — the two forms are mutually exclusive.</summary> <remarks>DOC:
    /// <c>ksdocument2d_ksarcbypoint.html</c> documents the route (centre, radius, start point, end point,
    /// direction), so a caller holding two points of a real contour need not convert them to angles.
    /// History: docs/decisions/adapter-core.md#arc-direction-documented</remarks>
    public IReadOnlyList<double>? StartPointMm { get; init; }

    /// <summary>Arc by END POINTS: the end point on the circle. Required together with
    /// <see cref="StartPointMm"/> and <see cref="Clockwise"/>.</summary>
    public IReadOnlyList<double>? EndPointMm { get; init; }

    /// <summary>Arc by END POINTS: draw direction — <c>true</c> clockwise, <c>false</c> counter-clockwise. It is
    /// REQUIRED with the end-point form (no silent default): the same two points name two different arcs, and
    /// guessing one would draw the complement of what the caller meant.</summary>
    public bool? Clockwise { get; init; }

    /// <summary>rectangle width along sketch +X, mm.</summary>
    public double? WidthMm { get; init; }

    /// <summary>rectangle height along sketch +Y, mm.</summary>
    public double? HeightMm { get; init; }

    /// <summary>polyline/spline vertices, mm.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? PointsMm { get; init; }

    /// <summary>Polyline: the closing edge from the last vertex to the first. Spline: the closing
    /// segment, passed as the kernel's own closure flag (<c>ksBezier</c>'s <c>closed</c>) rather than as
    /// a repeated vertex.</summary>
    public bool? Closed { get; init; }
}

/// <summary>Which named plane, or an offset plane / planar face reference.</summary>
public sealed record PlaneRefDto
{
    public PlaneBase? Base { get; init; }

    /// <summary>Reference to an existing plane/face. Mutually exclusive with <see cref="Base"/>.</summary>
    public string? Reference { get; init; }

    /// <summary>Offset along the base plane normal, mm (sign convention is adapter-verified, G07).</summary>
    public double OffsetMm { get; init; }
}

/// <summary>The created sketch: the reference plus the support the kernel actually took.</summary>
/// <remarks>INVARIANT: the reference fields are FLAT (<c>id</c>, <c>kind</c>, <c>revision</c>) because that
/// is the shape this answer has always had; <c>support</c> and <c>face_ref</c> are added beside them so a
/// caller can tell a sketch on a plane from one standing on a face without reading the hint text.
/// History: docs/decisions/sheet-metal.md#cut-probe</remarks>
public sealed record CreateSketchResult
{
    public required string Id { get; init; }

    public required string Kind { get; init; }

    public required string DocumentId { get; init; }

    public required long Revision { get; init; }

    public string? SemanticHint { get; init; }

    /// <summary><c>plane</c> or <c>face</c> — what the sketch stands on.</summary>
    public required string Support { get; init; }

    /// <summary>The face reference the sketch stands on; <c>null</c> for a plane support.</summary>
    public string? FaceRef { get; init; }
}

public enum PlaneBase
{
    Xy,
    Xz,
    Yz,
}

public enum SketchEditMode
{
    Append,
    Replace,
    DeleteEntities,
}

public enum ExtrudeOperation
{
    /// <summary>First solid of an empty body list.</summary>
    Base,

    /// <summary>Add material to an existing body.</summary>
    Boss,

    /// <summary>Remove material from an existing body.</summary>
    Cut,
}

public enum ExtrudeDirection
{
    Positive,
    Negative,
    Symmetric,
}

/// <summary>How an extrusion ends. MEASURED: <see cref="Blind"/> honours depth_mm for every directionType, while <see
/// cref="Through"/> (vendor etThroughAll) is honoured only when the extrusion runs symmetric — with directionType 0
/// nothing is cut and with 1 every end condition collapses to the same result. Through therefore takes no depth: 1 mm
/// and 1000 mm cut identically through a plate, and up-to-near-surface is a different condition, not a big
/// number.</summary>
public enum ExtrudeEndCondition
{
    /// <summary>To a given depth (vendor etBlind). Default value.</summary>
    Blind,

    /// <summary>Cutting only: right through all the material (vendor etThroughAll).</summary>
    Through,
}

/// <summary>Chamfer construction method (docs/05 SM-11). The method must be named by the caller because <see
/// cref="DistanceAngle"/> is physically unavailable in API5: no angle exists in either <c>ksChamferDefinition</c> or
/// <c>SetChamferParam(transfer, d1, d2)</c>.
/// History: docs/decisions/contracts.md#chamfer-mode</summary>
public enum ChamferMode
{
    /// <summary>Two legs; API5 route (<c>NewEntity(o3d_chamfer=33)</c> + <c>SetChamferParam</c>).</summary>
    TwoDistances,

    /// <summary>Distance and angle; API7 route (<c>IChamfer.Angle</c>). The angle is in degrees.</summary>
    DistanceAngle,
}

/// <summary>Native-hole mode (docs/05 SM-07). All were MEASURED and live only in API7 of the same session: API5 has a
/// hole (<c>o3d_hole=52</c>) but no mode parameters in its definition.</summary>
public enum HoleMode
{
    /// <summary>Blind with a flat bottom: <c>ksDTValue</c> + <c>ksEFFlat</c>; removes π·r²·h.</summary>
    BlindFlat,

    /// <summary>Through counterbore: a pilot through plus an annular recess.</summary>
    ThroughCounterbore,

    /// <summary>Through countersink: a pilot through plus a conical chamfer.</summary>
    ThroughCountersink,

    /// <summary>Blind with a SPHERICAL bottom: <c>ksDTValue</c> + <c>ksEFSphere</c>; removes
    /// π·r²·h + ⅔·π·r³.</summary>
    /// <remarks>MEASURED: the bottom ADDS a hemisphere beyond the cylinder of the same depth — the depth is
    /// measured to the cylinder's end, not to the sphere's apex.
    /// History: docs/decisions/adapter-features.md#hole-extended-modes</remarks>
    BlindSphere,

    /// <summary>Through CONE given by its apex angle: <c>ksHTConic</c> + <c>ksCNAngle</c>; the diameter is
    /// the one on the support face.</summary>
    /// <remarks>MEASURED: the written angle is the FULL apex angle (30 → half-angle 15°), and the top
    /// diameter is DERIVED from it. The diameter-driven <c>ksCNDiameter</c> degenerates into a cylinder.
    /// History: docs/decisions/adapter-features.md#hole-extended-modes</remarks>
    ThroughConic,

    /// <summary>Through hole with a spotfacing AND a countersink: <c>ksHTCounterdrill</c> +
    /// <c>ICountersinkSpotfacingHoleParameters</c>.</summary>
    /// <remarks>MEASURED: the cone sits at the BOTTOM of the spotfacing and tapers to the pilot; the
    /// written angle is the FULL apex angle. The interface has ONE diameter, shared by the spotfacing
    /// and the countersink, so there is no separate countersink diameter to give.
    /// History: docs/decisions/adapter-features.md#hole-counterdrill</remarks>
    ThroughCounterdrill,
}

/// <summary>Rotation operation kind. THIS value decides the action, not <c>IRotated1.OperationResult</c>.</summary>
/// <remarks>MEASURED: on a prepared plate <c>o3d_bossRotated</c> with a written AND read-back <c>OperationResult =
/// ksOperationCut</c> changed the volume by 0, while the same operation created as <c>Add(o3d_cutRotated)</c> removed
/// material. So <c>OperationResult</c> round-trips and affects NOTHING — it is metadata. The kind is set by the CHOICE
/// of factory call; hence <c>kompas_update_feature</c> refuses a kind change (that would delete and recreate, not
/// edit).
/// History: docs/decisions/contracts.md#rotation-operation</remarks>
public enum RotationOperation
{
    /// <summary>First body: <c>o3d_baseRotated</c> (27).</summary>
    Base,

    /// <summary>Boss onto an existing body: <c>o3d_bossRotated</c> (28).</summary>
    Boss,

    /// <summary>Cut: <c>o3d_cutRotated</c> (29).</summary>
    Cut,
}

/// <summary>Rotation direction — <c>ksDirectionTypeEnum</c>, as MEASURED.</summary> <remarks>MEASURED on a half-turn:
/// <c>Normal</c> (dtNormal=0) and <c>Both</c> (dtBoth=2) put material on both sides (x[−20,20]); <c>MiddlePlane</c>
/// (dtMiddlePlane=3) is one-sided (x[0,20]) and the ONLY one whose direction change moves the sector; <c>Reverse</c>
/// (dtReverse=1) builds NOTHING (<c>Update()</c> returns False, 0 bodies) and the server rejects it before mutating.
/// INVARIANT: on a half-turn the volume does not differ between directions, so "the sector moved" is proved only by the
/// side of the material, not the volume.
/// History: docs/decisions/contracts.md#rotation-direction</remarks>
public enum RotationDirection
{
    /// <summary>dtNormal=0 — both sides of the axis.</summary>
    Normal,

    /// <summary>dtReverse=1 — MEASURED: builds NOTHING. The server rejects it before mutating.</summary>
    Reverse,

    /// <summary>dtBoth=2 — both sides.</summary>
    Both,

    /// <summary>dtMiddlePlane=3 — one-sided, and the only one that moves the sector.</summary>
    MiddlePlane,
}

/// <summary>Thread specification (spec 2.6). Structural description, not a modelled helix unless asked.</summary>
public sealed record ThreadSpecDto
{
    public required string Kind { get; init; }

    public required double NominalDiameterMm { get; init; }

    public required double PitchMm { get; init; }

    public required string Handedness { get; init; }

    /// <summary>cosmetic | native | nominal_envelope — the caller must state which one is real.</summary>
    public required string Representation { get; init; }
}

/// <summary>Structural selection predicate (spec 2.5). Deliberately not free text.</summary>
/// <remarks>Every field here is applied by the server. A field the server would not apply is not
/// carried at all: the published schema closes the object, so an unknown field is refused by
/// validation before it can reach this DTO — a nullable member for it would be dead code promising a
/// choice the tool does not offer.
/// History: docs/decisions/contracts.md#selection-predicate-coordinate-space</remarks>
public sealed record SelectionPredicateDto
{
    public string? SurfaceType { get; init; }

    /// <summary>Unit normal direction in the coordinate system of the part that owns the body — the
    /// tool resolves faces from a body reference and has no other frame.</summary>
    public IReadOnlyList<double>? NormalDirection { get; init; }

    public double? NormalAngleToleranceDeg { get; init; }

    public IReadOnlyList<double>? AreaRangeMm2 { get; init; }
}

/// <summary>Properties a caller asks <c>kompas_measure</c> to return (spec 2.5).</summary>
public enum MeasurableProperty
{
    Bbox,
    Volume,
    SurfaceArea,
    Mass,
    Centroid,

    /// <summary>Mass-centre inertia: axial, centrifugal, plane, principal moments and the principal
    /// axes. Available on a BODY only — the interface that carries it is the mass-centre one.</summary>
    Inertia,
}

/// <summary>Unit selector for <see cref="MeasurableProperty.Inertia"/> — the length/mass dimension of
/// the values the mass-centre interface returns.</summary>
/// <remarks>DOC: <c>kspart_calcmassinertiaproperties.html</c> — <c>bitVector</c> «определяет
/// размерность длины, размерность массы», values in <c>[ST_MIX_MM..ST_MIX_KG]</c>. INVARIANT: the unit
/// is an ARGUMENT of the call, never a code constant, so the response can say which one was used.
/// History: docs/decisions/geometry.md#inertia</remarks>
public enum InertiaUnits
{
    /// <summary>Length in millimetres, mass in kilograms — <c>ST_MIX_MM|ST_MIX_KG</c>. The default.</summary>
    MmKg,

    /// <summary>Length in metres, mass in kilograms — <c>ST_MIX_M|ST_MIX_KG</c>. Moment values are then
    /// smaller by the square of the length ratio (1e6), which is what makes the unit selector observable.</summary>
    MKg,
}

/// <summary>Axial moments in the central system (<c>jx</c>, <c>jy</c>, <c>jz</c>).</summary>
/// <remarks>DOC: <c>ksmassinertiaparam_jx.html</c> — «Осевые моменты инерции в центральной системе
/// координат», read-only.</remarks>
public sealed record InertiaAxialDto
{
    public double? Jx { get; init; }

    public double? Jy { get; init; }

    public double? Jz { get; init; }
}

/// <summary>Centrifugal moments in the central system (<c>jxjy</c>, <c>jxz</c>, <c>jyz</c>).</summary>
/// <remarks>DOC: <c>ksmassinertiaparam_jxy.html</c> — «Центробежные моменты инерции в центральной
/// системе координат».</remarks>
public sealed record InertiaCentrifugalDto
{
    public double? Jxjy { get; init; }

    public double? Jxz { get; init; }

    public double? Jyz { get; init; }
}

/// <summary>Plane moments (<c>jx0z</c>, <c>jy0z</c>, <c>jx0y</c>).</summary>
/// <remarks>DOC: <c>ksmassinertiaparam_jx0z.html</c> — «Плоскостные моменты инерции».</remarks>
public sealed record InertiaPlaneDto
{
    public double? Jx0z { get; init; }

    public double? Jy0z { get; init; }

    public double? Jx0y { get; init; }
}

/// <summary>Principal central moments (<c>jx0</c>, <c>jy0</c>, <c>jz0</c>).</summary>
/// <remarks>DOC: <c>ksmassinertiaparam_jx0.html</c> — «Главный центральный момент инерции (в главной
/// центральной системе координат — с началом в центре масс и осями, ориентированными так, что все
/// центробежные моменты равны нулю)»; «применимо только для трехмерных объектов».</remarks>
public sealed record InertiaPrincipalDto
{
    /// <summary>Always "principal": the principal central system, not the same system as
    /// <see cref="InertiaDto.System"/> — the same name <c>Jx</c> means a different quantity here.</summary>
    public required string System { get; init; }

    public double? Jx0 { get; init; }

    public double? Jy0 { get; init; }

    public double? Jz0 { get; init; }
}

/// <summary>Directions of the principal central axes as three unit vectors.</summary>
/// <remarks>DOC: <c>ksmassinertiaparam_getaxisx.html</c> — «GetAxisX, GetAxisY, GetAxisZ — Получить
/// вектора направлений главных центральных осей инерции»; «применим только для трехмерных объектов».
/// A vector that did not read stays null, and the reason is named in <see cref="Notes"/> — an invented
/// (0,0,0) would be indistinguishable from a measured axis.</remarks>
public sealed record InertiaAxesDto
{
    public IReadOnlyList<double>? X { get; init; }

    public IReadOnlyList<double>? Y { get; init; }

    public IReadOnlyList<double>? Z { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>Mass-centre inertia block of <c>kompas_measure</c>.</summary>
/// <remarks>INVARIANT: <see cref="Units"/> and <see cref="System"/> are mandatory, because one and the
/// same name <c>Jx</c> denotes three different quantities in three systems, and a number without its
/// unit and its system is not a measurement. INVARIANT: a value that did not read is null with its
/// reason in <see cref="Notes"/> — never a zero.
/// History: docs/decisions/geometry.md#inertia</remarks>
public sealed record InertiaDto
{
    /// <summary>Unit system of every value below: "mm|kg" or "m|kg". Set by the call argument.</summary>
    public required string Units { get; init; }

    /// <summary>System of <see cref="Axial"/>, <see cref="Centrifugal"/> and <see cref="Plane"/>: "central".</summary>
    public required string System { get; init; }

    /// <summary>kg/m³. Density of the part MATERIAL the moments below were computed with — the interface's
    /// own <c>r</c>, NOT the caller's <c>density_kg_per_m3</c>, which governs <c>mass_kg</c> alone. Null
    /// with its reason in <see cref="Notes"/> when it did not read.</summary>
    /// <remarks>DOC: <c>ksmassinertiaparam_r.html</c> — <c>r</c> is «Плотность материала».
    /// History: docs/decisions/geometry.md#measure-density</remarks>
    public double? DensityKgPerM3 { get; init; }

    public InertiaAxialDto? Axial { get; init; }

    public InertiaCentrifugalDto? Centrifugal { get; init; }

    public InertiaPlaneDto? Plane { get; init; }

    public InertiaPrincipalDto? Principal { get; init; }

    public InertiaAxesDto? PrincipalAxes { get; init; }

    /// <summary>Named reasons for every group or value that stayed null.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>Result of measuring one target.</summary>
public sealed record MeasurementDto
{
    public BoundingBoxDto? Bbox { get; init; }

    /// <summary>mm³. Null when not requested or not derivable.</summary>
    public double? VolumeMm3 { get; init; }

    public double? SurfaceAreaMm2 { get; init; }

    /// <summary>kg. Only when a density is actually known — a nullable beats an invented density (spec 1.10).</summary>
    public double? MassKg { get; init; }

    public IReadOnlyList<double>? CentroidMm { get; init; }

    /// <summary>Mass-centre inertia; null unless <see cref="MeasurableProperty.Inertia"/> was requested.</summary>
    public InertiaDto? Inertia { get; init; }

    /// <summary>Aspect the server could NOT confirm in the unit system, e.g. "volume_units".</summary>
    public IReadOnlyList<string> UnverifiedAspects { get; init; } = Array.Empty<string>();

    /// <summary>What the answer read: the named measurement check, its level, and every requested value
    /// that stayed unread. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>Section-motion type along a kinematic path — <c>ksEvolutionShiftSketchTypeEnum</c>.</summary> <remarks>DOC:
/// <c>ksevolutionshiftsketchtypeenum.html</c> — the numbers were read from the official SDK help, not inferred by
/// analogy: <c>ksEvShiftParallel = 0</c> — «образующая переносится параллельно самой себе»; <c>ksEvShiftKeepAngle =
/// 1</c> — «образующая при переносе сохраняет исходный угол с направляющей»; <c>ksEvShiftOrtogonal = 2</c> — «плоскость
/// образующей выставляется и сохраняется ортогональной направляющей» (vendor spelling preserved). MEASURED on an arc:
/// the orthogonal mode matched the expected <c>S × L</c>, the parallel one did not, so the orthogonality row MUST stand
/// on an ARC.
/// History: docs/decisions/contracts.md#sweep-shift-mode</remarks>
public enum SweepShiftMode
{
    /// <summary>ksEvShiftParallel = 0 — translated parallel to itself.</summary>
    Parallel,

    /// <summary>ksEvShiftKeepAngle = 1 — keeps the initial angle with the guide.</summary>
    KeepAngle,

    /// <summary>ksEvShiftOrtogonal = 2 — orthogonal to the guide.</summary>
    Orthogonal,
}

/// <summary>How a loft builds its end sections — <c>ksLoftBuildingType</c>.</summary> <remarks>DOC:
/// <c>ksloftbuildingtype.html</c> — the numbers were read from the official SDK help, not inferred: <c>ksLoftAuto =
/// 0</c>, <c>ksLoftByNormal = 1</c>, <c>ksLoftByObject = 2</c>, <c>ksLoftCupola = 3</c>.</remarks>
public enum LoftBuilding
{
    /// <summary>ksLoftAuto = 0 — automatic.</summary>
    Auto,

    /// <summary>ksLoftByNormal = 1 — by normal.</summary>
    ByNormal,

    /// <summary>ksLoftByObject = 2 — by object.</summary>
    ByObject,

    /// <summary>ksLoftCupola = 3 — cupola.</summary>
    Cupola,
}

/// <summary>Direction in which a shell's thin wall is formed. The VALUE mapping is MEASURED, not inferred.</summary>
/// <remarks>MEASURED on a box with the top face removed: <c>thinType = true</c> gives the INWARD cavity, <c>thinType =
/// false</c> the OUTWARD one — the two differ. INVARIANT: the half types differ — API7 <c>IShell.ThinType</c> is
/// <c>long</c>, API5 <c>ksShellDefinition.thinType</c> is <c>bool</c>.
/// History: docs/decisions/contracts.md#shell-thin-direction</remarks>
public enum ShellThinDirection
{
    /// <summary>thinType = true — material inward, cavity along the outer contour. MEASURED: 21632 at t = 2.</summary>
    Inward,

    /// <summary>thinType = false — material outward. MEASURED: 24832 at t = 2.</summary>
    Outward,
}
