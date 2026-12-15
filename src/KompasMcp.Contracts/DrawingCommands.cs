namespace KompasMcp.Contracts;

/// <summary>Drawing-domain contracts — block DRW (profile <c>drawings-minimal-v1</c>, modes
/// <c>DRW-01…DRW-06</c>).</summary>
/// <remarks>INVARIANT: an association view is addressed by the source MODEL FILE and a projection name from
/// the document's own projection list; the request carries no geometry, so the response is read back from
/// the drawing rather than echoing the request. INVARIANT: a drawing dimension attaches to view POINTS in
/// view coordinates, not to model topology — associativity is NOT claimed
/// (<c>iassociationview_projectionname.html</c> documents projection names, not a point binding).
/// History: docs/decisions/drawings.md#contracts</remarks>

/// <summary>Create a group of standard associative views of a model.</summary>
public sealed record CreateDrawingViewsCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Absolute path to the saved source model inside the allowed root (checked by the Host).
    /// INVARIANT: the model must exist on disk — a standard view is a projection OF A FILE, and an
    /// in-memory unsaved model has no file to project.</summary>
    public required string SourcePath { get; init; }

    /// <summary>Model orientation name from the source document's projection list
    /// (<c>iassociationview_projectionname.html</c>: «имя проекции (из списка проекций в
    /// документе-источнике)»). Null means the documented KOMPAS default ("Спереди"), not a guess.</summary>
    public string? ProjectionName { get; init; }

    /// <summary>View types to build, from the documented <c>ProjectionType</c> enum
    /// (<c>projectiontype.html</c>): <c>front</c>=vp_Front, <c>top</c>=vp_Up, <c>left</c>=vp_Left,
    /// <c>right</c>=vp_Right, <c>rear</c>=vp_Rear, <c>bottom</c>=vp_Down, <c>isometric</c>=vp_IsoXYZ,
    /// <c>dimetric</c>=vp_Dio. Empty means "the document default set".</summary>
    public IReadOnlyList<string> Projections { get; init; } = Array.Empty<string>();

    /// <summary>Anchor point of the view group, in drawing mm.</summary>
    public double X { get; init; }

    public double Y { get; init; }

    /// <summary>View scale; null means the documented KOMPAS default (1:1), not a server guess.</summary>
    public double? Scale { get; init; }

    /// <summary>Gap between views along X and Y, in drawing mm. Null means the KOMPAS default.</summary>
    public double? DX { get; init; }

    public double? DY { get; init; }
}

/// <summary>The drawing's sheet as the DOCUMENT reads it back: format, orientation, multiplicity, the sides
/// in mm and the free place inside the frames.</summary>
/// <remarks>DOC: <c>ilayoutsheet_format.html</c> — <c>ILayoutSheet.Format</c> is a READ-ONLY pointer to
/// <c>ISheetFormat</c>; <c>isheetformat_format.html</c>, <c>isheetformat_verticalorientation.html</c>,
/// <c>isheetformat_formatmultiplicity.html</c>, <c>isheetformat_formatwidth.html</c>,
/// <c>isheetformat_formatheight.html</c>; <c>ilayoutsheet_getplaceinsideframes.html</c>.
/// INVARIANT: every member is nullable and null means «не прочитано», never zero or a default: a sheet whose
/// format the document did not answer must not read as A4. The sides are read from the document, never
/// computed from the format word — MEASURED: A5 reads 148.5, not the standard's 148.
/// History: docs/decisions/drawings.md#sheet-format</remarks>
public sealed record SheetDto
{
    /// <summary>Wire word of the format: <c>a0</c>…<c>a5</c> or <c>user</c>.</summary>
    public string? Format { get; init; }

    /// <summary><c>portrait</c> (книжная) or <c>landscape</c> (альбомная); read from the document.</summary>
    public string? Orientation { get; init; }

    /// <summary>Multiplicity of the standard format; null when the document did not answer.</summary>
    public int? Multiplicity { get; init; }

    /// <summary>Sheet side in mm as the document reports it, WITH the multiplicity applied.</summary>
    public double? WidthMm { get; init; }

    public double? HeightMm { get; init; }

    /// <summary>Free place inside the frames (<c>GetPlaceInsideFrames</c>), mm: upper-left corner.</summary>
    public double? FrameLeftMm { get; init; }

    public double? FrameTopMm { get; init; }

    public double? FrameRightMm { get; init; }

    public double? FrameBottomMm { get; init; }
}

/// <summary>Give an EXISTING drawing a different sheet format.</summary>
/// <remarks>DOC: <c>ilayoutsheet_format.html</c> — «После изменения значений свойств формата листа, для того
/// чтобы изменения вступили в силу, надо вызвать метод Update»; <c>ilayoutsheet_update.html</c> — every
/// change of this interface and of the format interface applies only after <c>Update()</c>; the application
/// help page «Диалог Формат листа» — multiplicity is a multiple of the standard size and the sheet's side
/// fields include it. MEASURED: the frame and the free place inside it move only after <c>Update()</c>.
/// History: docs/decisions/drawings.md#sheet-format</remarks>
public sealed record SetSheetFormatCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Wire word of the target format: <c>a0</c>…<c>a5</c> or <c>user</c>. Required: the tool's whole
    /// purpose is the format, and a rotation alone is the same format with the other orientation.</summary>
    public required string SheetFormat { get; init; }

    /// <summary><c>portrait</c> or <c>landscape</c>; null leaves the sheet's own orientation alone. Applies only
    /// to a standard format (<c>isheetformat_verticalorientation.html</c>).</summary>
    public string? SheetOrientation { get; init; }

    /// <summary>Multiplicity of the standard format; null leaves the document's value alone. Standard formats
    /// only (<c>isheetformat_formatmultiplicity.html</c>).</summary>
    public int? SheetMultiplicity { get; init; }

    /// <summary>Width of a USER format in mm (<c>isheetformat_formatwidth.html</c>); required with
    /// <c>user</c>, refused with a standard format.</summary>
    public double? SheetWidthMm { get; init; }

    /// <summary>Height of a USER format in mm (<c>isheetformat_formatheight.html</c>).</summary>
    public double? SheetHeightMm { get; init; }
}

/// <summary>Result of changing the sheet format: the sheet READ BEFORE and AFTER, never the request echoed.</summary>
/// <remarks>INVARIANT: <see cref="SheetAfter"/> is read after <c>Update()</c>; a value that differs from the
/// request is refused, not reported as success. <see cref="DocumentChanged"/> is the comparison of the two
/// readings: re-requesting the current format leaves the document as it was, and then the revision does not
/// move. History: docs/decisions/drawings.md#sheet-format</remarks>
public sealed record SetSheetFormatResult(
    SheetDto Before,
    SheetDto After,
    VerificationDto Verification,
    bool DocumentChanged);

/// <summary>Enumerate the views of a drawing.</summary>
public sealed record ListDrawingViewsCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>One drawing view, read back from the document.</summary>
public sealed record DrawingViewRowDto
{
    /// <summary>Opaque reference to the view, bound to the revision.</summary>
    public required string ViewRef { get; init; }

    /// <summary>View number in the document (<c>IView.Number</c>).</summary>
    public int? Number { get; init; }

    public string? Name { get; init; }

    /// <summary>View type name (<c>IView.ViewType</c>, <c>LtViewType</c>).</summary>
    public string? ViewType { get; init; }

    public double? Scale { get; init; }

    /// <summary>Anchor X in drawing mm (<c>IView.X</c>).</summary>
    public double? X { get; init; }

    /// <summary>Anchor Y in drawing mm (<c>IView.Y</c>).</summary>
    public double? Y { get; init; }

    /// <summary>View rotation in degrees (<c>IView.Angle</c>); null when not read.</summary>
    public double? AngleDeg { get; init; }

    /// <summary>Anchor X of the view designation text in sheet mm (<c>IViewDesignation.DrawingText</c>
    /// → QI <c>IDrawingText.X</c>); null when the view has no readable designation text.</summary>
    public double? DesignationX { get; init; }

    /// <summary>Anchor Y of the view designation text in sheet mm; null when not read.</summary>
    public double? DesignationY { get; init; }

    /// <summary>Source model file of an associative view (<c>IAssociationView.SourceFileName</c>).</summary>
    public string? SourcePath { get; init; }

    /// <summary>Projection name of an associative view (<c>IAssociationView.ProjectionName</c>).</summary>
    public string? ProjectionName { get; init; }

    /// <summary>Which standard projection the view is: <c>front</c>, <c>rear</c>, <c>top</c>,
    /// <c>bottom</c>, <c>left</c>, <c>right</c>, <c>isometric</c>, <c>dimetric</c>, or the source
    /// orientation name for an arbitrary base view. Null when the kernel labels the view only
    /// generically (e.g. «Проекционный вид N») and no creation-order mapping was available.</summary>
    public string? Projection { get; init; }

    /// <summary>Whether hidden lines are shown (<c>IAssociationView.HiddenLinesVisible</c>).</summary>
    public bool? HiddenLinesVisible { get; init; }

    /// <summary>Whether the view keeps its projection link to its base view
    /// (<c>IAssociationView.ProjectionLink</c>); null for a non-associative view or unread.</summary>
    public bool? ProjectionLink { get; init; }

    /// <summary>Whether centre lines are shown (<c>IAssociationView.CenterLinesVisible</c>).</summary>
    public bool? CenterLinesVisible { get; init; }

    /// <summary>Number of objects in the view (<c>IView.ObjectCount</c>).</summary>
    public int? ObjectCount { get; init; }

    /// <summary>For a <c>vt_Section</c> view: <c>cut</c> or <c>section</c>, read from
    /// <c>IAssociationView.Section</c>. Null for other views and for an unread value.</summary>
    public string? Kind { get; init; }

    /// <summary>Gabarit of the view (min/max in drawing mm), when the documented route yields it.</summary>
    public IReadOnlyList<double>? GabaritMin { get; init; }

    public IReadOnlyList<double>? GabaritMax { get; init; }

    /// <summary>Contour of the view — the union of its GEOMETRY objects' gabarits, without dimensions or
    /// inscriptions — min/max in SHEET millimetres; null when it was not read.</summary>
    public IReadOnlyList<double>? ContourMin { get; init; }

    public IReadOnlyList<double>? ContourMax { get; init; }

    /// <summary>The same contour in VIEW millimetres; null when the view is rotated or the contour was not
    /// read. History: docs/decisions/drawings.md#dim-placement</summary>
    public IReadOnlyList<double>? ContourViewMin { get; init; }

    public IReadOnlyList<double>? ContourViewMax { get; init; }
}

/// <summary>Answer to a drawing-view enumeration.</summary>
public sealed record ListDrawingViewsResult(
    IReadOnlyList<DrawingViewRowDto> Views,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named views check, its level, and every view the read could
    /// not describe.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>Result of creating standard views: re-read from the drawing, not a retelling of the request.</summary>
/// <remarks>INVARIANT: <see cref="TitleBlockChanges"/> names every title-block cell the kernel refilled while
/// building the associative views (MEASURED: the name cell arrives from the source model), so a client never
/// finds its stamp changed without a word. History: docs/decisions/drawings.md#stamp-cells-name</remarks>
public sealed record CreateDrawingViewsResult(
    IReadOnlyList<DrawingViewRowDto> Views,
    int CreatedCount,
    VerificationDto Verification,
    IReadOnlyList<TitleBlockCellChangeDto>? TitleBlockChanges = null);

/// <summary>Change an EXISTING view through the documented writable properties.</summary>
/// <remarks>DOC: <c>iview_scale.html</c> — <c>Scale</c> is read/write and «вступает в силу после вызова
/// метода IDrawingObject::Update»; <c>iview_x.html</c>/<c>iview_y.html</c> — the anchor point follows the
/// same update route. INVARIANT: this edits the object the caller already has, and the response is the
/// SAME view re-read afterwards — adding another view is not an edit.
/// History: docs/decisions/drawings.md#view-edit</remarks>
public sealed record EditViewCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Reference to the view to change (from <c>kompas_list_drawing_views</c>).</summary>
    public required string ViewRef { get; init; }

    /// <summary>New view scale. Null means "leave the scale alone" — not a server-invented default.</summary>
    public double? Scale { get; init; }

    /// <summary>New anchor X in drawing mm. Null means "leave X alone".</summary>
    public double? X { get; init; }

    /// <summary>New anchor Y in drawing mm. Null means "leave Y alone".</summary>
    public double? Y { get; init; }

    /// <summary>New view rotation in degrees (<c>IView.Angle</c>, read/write; takes effect after
    /// <c>IDrawingObject.Update</c>). Null means "leave the angle alone".
    /// DOC: <c>iview_props.html</c> names <c>Angle</c>; <c>iview_angle.html</c> (v25) publishes the
    /// read/write signature and the Update requirement.</summary>
    public double? AngleDeg { get; init; }

    /// <summary>Projection link to the base view (<c>IAssociationView.ProjectionLink</c>); null leaves
    /// it alone. MEASURED: a linked projection keeps its orientation and ignores <c>Angle</c>, so a
    /// rotation of a derived view needs this flag cleared. DOC:
    /// <c>iassociationview_projectionlink.html</c>.</summary>
    public bool? ProjectionLink { get; init; }
}

/// <summary>Result of editing a view: the same view re-read, plus the before/after comparison.</summary>
public sealed record EditViewResult(
    DrawingViewRowDto Before,
    DrawingViewRowDto After,
    VerificationDto Verification);

/// <summary>Add a dimension to a view.</summary>
public sealed record AddDimensionCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Reference to the target view (from <c>kompas_list_drawing_views</c>).</summary>
    public required string ViewRef { get; init; }

    /// <summary>Dimension kind: <c>linear</c>, <c>diametral</c>, <c>radial</c> or <c>angular</c> —
    /// the collections documented for the container (<c>isymbols2dcontainer_props.html</c>).</summary>
    public required string DimensionType { get; init; }

    /// <summary>First attachment point (linear). For diametral/radial — the centre of the measured arc.</summary>
    public required IReadOnlyList<double> Point1 { get; init; }

    /// <summary>Second attachment point (linear only). Diametral/radial dimensions ignore it.</summary>
    public IReadOnlyList<double>? Point2 { get; init; }

    /// <summary>Third point of an angular dimension: a point on its second ray. Null for other kinds.</summary>
    public IReadOnlyList<double>? Point3 { get; init; }

    /// <summary>Dimension-line position: linear — X3/Y3, radial — the shelf point.</summary>
    public IReadOnlyList<double>? Position { get; init; }

    /// <summary>Angle of the dimension line in DEGREES, <c>diametral</c> only.</summary>
    /// <remarks>DOC: <c>idiametraldimension_angle.html</c> — <c>Angle</c> is a read/write property of
    /// <c>IDiametralDimension</c> («Угол наклона размерной линии»). MEASURED: a diametral dimension has no
    /// shelf, so this is the ONLY documented way to turn its caption away from another inscription; the
    /// value is re-read after <c>Update()</c> and a mismatch is a refusal.
    /// History: docs/decisions/drawings.md#dimension-angle</remarks>
    public double? AngleDeg { get; init; }

    /// <summary>Measured value to set: linear — the dimension line offset is derived from the points;
    /// radial/diametral — the radius. Null means "let the kernel measure from the points".</summary>
    public double? ValueMm { get; init; }

    /// <summary>Caption text before the nominal (<c>IDimensionText.Prefix</c> → <c>ITextLine.Str</c>).
    /// Null leaves it alone. DOC: <c>idimensiontext_prefix.html</c>.</summary>
    public string? Prefix { get; init; }

    /// <summary>Caption text after the nominal (<c>IDimensionText.Suffix</c> → <c>ITextLine.Str</c>).
    /// Null leaves it alone. DOC: <c>idimensiontext_suffix.html</c>.</summary>
    public string? Suffix { get; init; }

    /// <summary>Sign before the nominal (<c>IDimensionText.Sign</c>: 0 none, 1 diameter, 2 square,
    /// 3 radius, 4 metric thread, >4 a font symbol). Null leaves it alone.
    /// DOC: <c>idimensiontext_sign.html</c>.</summary>
    public int? Sign { get; init; }

    /// <summary>Qualitet (tolerance grade) shown in the caption (<c>IDimensionText.Tolerance</c>),
    /// e.g. <c>H9</c>. Null leaves it alone. DOC: <c>idimensiontext_tolerance.html</c>.</summary>
    public string? Tolerance { get; init; }

    /// <summary>Whether the qualitet is drawn (<c>IDimensionText.ToleranceOn</c>); null leaves it alone.</summary>
    public bool? ToleranceOn { get; init; }

    /// <summary>Upper deviation in mm (<c>IDimensionText.InitDeviations</c>); null leaves deviations
    /// alone. DOC: <c>idimensiontext_initdeviations.html</c>.</summary>
    public double? HighDeviationMm { get; init; }

    /// <summary>Lower deviation in mm, paired with <see cref="HighDeviationMm"/>.</summary>
    public double? LowDeviationMm { get; init; }

    /// <summary>Whether deviations/limits are drawn (<c>IDimensionText.DeviationOn</c>).</summary>
    public bool? DeviationOn { get; init; }

    /// <summary><c>deviation</c> (0), <c>limits</c> (1) or <c>line_limits</c> (2), written to
    /// <c>IDimensionText.DeviationType</c>; null leaves it alone.</summary>
    public string? DeviationType { get; init; }

    /// <summary>Decimal places <c>-1</c>…<c>10</c> (<c>IDimensionText.Accuracy</c>); null leaves it
    /// alone. DOC: <c>idimensiontext_accuracy.html</c>, <c>ksaccuracyenum.html</c>.</summary>
    public int? Accuracy { get; init; }
}

/// <summary>A dimension read back from the drawing.</summary>
public sealed record DimensionRowDto
{
    /// <summary>Opaque reference to the dimension, bound to the revision.</summary>
    public required string DimensionRef { get; init; }

    /// <summary>linear | diametral | radial | angular.</summary>
    public required string Kind { get; init; }

    /// <summary>Value read back from the dimension object: linear — the distance between the attachment
    /// points; radial/diametral — the radius. This is the measured GEOMETRY, never the number the drawing
    /// shows: for a diametral dimension that number is the diameter (see <see cref="NominalMm"/>).</summary>
    public double? ValueMm { get; init; }

    /// <summary>Angle of an angular dimension, degrees (<c>IDimensionText.NominalValue</c>); null for
    /// other kinds and when not read.</summary>
    public double? ValueDeg { get; init; }

    /// <summary>The number the dimension SHOWS, mm: the diameter for a diametral one, the radius for a radial
    /// one. Read from the caption (<c>IDimensionText.NominalText</c> → <c>ITextLine.Str</c>) when the server
    /// wrote it, and the documented 2×radius / radius otherwise. Null when it was not read.
    /// History: docs/decisions/drawings.md#drawing-dimensions-scale</summary>
    public double? NominalMm { get; init; }

    /// <summary>First attachment point: <c>X1,Y1</c> for a linear dimension, the centre <c>Xc,Yc</c>
    /// otherwise.</summary>
    public IReadOnlyList<double>? Point1 { get; init; }

    /// <summary>Second attachment point: <c>X2,Y2</c> for a linear dimension; the shelf point
    /// (<c>ShelfX,ShelfY</c>) READ BACK from a radial dimension whose caption is on a shelf;
    /// null for a diametral one, whose documented members have no shelf at all.
    /// History: docs/decisions/drawings.md#dimensions</summary>
    public IReadOnlyList<double>? Point2 { get; init; }

    /// <summary>Second ray point of an angular dimension; null for other kinds.</summary>
    public IReadOnlyList<double>? Point3 { get; init; }

    /// <summary>Position read back in VIEW mm: <c>X3,Y3</c> for a linear dimension, the shelf point
    /// (<c>ShelfX,ShelfY</c>) for a radial one on a shelf, null for a diametral one.
    /// History: docs/decisions/drawings.md#dim-placement</summary>
    public IReadOnlyList<double>? PositionMm { get; init; }

    /// <summary>Whether the dimension reports itself valid (<c>Valid</c>).</summary>
    public bool? Valid { get; init; }

    /// <summary>Caption text before the nominal, read through <c>IDimensionText.Prefix</c>.</summary>
    public string? Prefix { get; init; }

    /// <summary>Caption text after the nominal, read through <c>IDimensionText.Suffix</c>.</summary>
    public string? Suffix { get; init; }

    /// <summary>Sign before the nominal (<c>IDimensionText.Sign</c>); null when not answered.</summary>
    public int? Sign { get; init; }

    /// <summary>Qualitet drawn in the caption (<c>IDimensionText.Tolerance</c>).</summary>
    public string? Tolerance { get; init; }

    /// <summary>Whether the qualitet is drawn (<c>IDimensionText.ToleranceOn</c>).</summary>
    public bool? ToleranceOn { get; init; }

    /// <summary>Whether deviations/limits are drawn (<c>IDimensionText.DeviationOn</c>).</summary>
    public bool? DeviationOn { get; init; }

    /// <summary>Upper/lower deviation read back, mm (<c>IDimensionText.HighDeviationValue</c>).</summary>
    public double? HighDeviationMm { get; init; }

    /// <summary>Lower deviation read back, mm (<c>IDimensionText.LowDeviationValue</c>).</summary>
    public double? LowDeviationMm { get; init; }

    /// <summary>Deviation kind as the kernel reports it: <c>deviation</c>, <c>limits</c> or
    /// <c>line_limits</c>.</summary>
    public string? DeviationType { get; init; }

    /// <summary>Decimal places as <c>IDimensionText.Accuracy</c> reports them (-1 = default).</summary>
    public int? Accuracy { get; init; }

    /// <summary>Caption placement kind (<c>IDimensionParams.TextType</c>): <c>auto</c>, <c>manual</c>
    /// or <c>shelf</c>.</summary>
    public string? TextType { get; init; }

    /// <summary>Shelf angle in degrees (<c>IDimensionParams.ShelfAngle</c>), read back.</summary>
    public double? ShelfAngleDeg { get; init; }

    /// <summary>Shelf leg length in mm (<c>IDimensionParams.ShelfLength</c>), read back.</summary>
    public double? ShelfLengthMm { get; init; }
}

/// <summary>Result of adding a dimension: the dimension re-read, plus a verification.
/// History: docs/decisions/drawings.md#text-overlap</summary>
/// <param name="Overlaps">Captions whose text box intersects the new one; null when clear.
/// History: docs/decisions/drawings.md#text-overlap</param>
/// <param name="Warnings">Client-facing placement sentences; null when clear.</param>
/// <param name="RequestedAngleDeg">Requested diametral angle; null when none was asked.</param>
/// <param name="ReadAngleDeg">Re-read diametral angle; null when not requested or not read.
/// History: docs/decisions/drawings.md#dimension-angle</param>
public sealed record AddDimensionResult(
    DimensionRowDto Dimension,
    VerificationDto Verification,
    IReadOnlyList<TextOverlapDto>? Overlaps = null,
    IReadOnlyList<string>? Warnings = null,
    double? RequestedAngleDeg = null,
    double? ReadAngleDeg = null,
    IReadOnlyList<GeometryOverlapDto>? GeometryOverlaps = null);

/// <summary>A dimension caption over view geometry, or a dimension line inside the view's contour.</summary>
/// <param name="Kind"><c>caption_on_geometry</c> or <c>dimension_line_inside_contour</c>.</param>
/// <param name="Caption">The dimension's caption, or null when it was not read.</param>
/// <param name="DimensionKind"><c>linear</c>, <c>radial</c> or <c>diametral</c>.</param>
/// <param name="GeometryKind"><c>line</c>, <c>circle</c>, <c>arc</c>, <c>box</c> or <c>contour</c>.</param>
/// <param name="CaptionBounds">The caption's or dimension line's box, sheet mm, min/max pairs.</param>
/// <param name="GeometryBounds">The covered geometry's box, sheet mm, min/max pairs.</param>
/// <param name="Advice">Where to move the dimension, in its documented handle words.</param>
public sealed record GeometryOverlapDto(
    string Kind,
    string? Caption,
    string? DimensionKind,
    int? ViewNumber,
    string GeometryKind,
    IReadOnlyList<double> CaptionBoundsMin,
    IReadOnlyList<double> CaptionBoundsMax,
    IReadOnlyList<double> GeometryBoundsMin,
    IReadOnlyList<double> GeometryBoundsMax,
    double DepthMm,
    string? Advice);

/// <summary>Two inscriptions whose text boxes intersect on one sheet.</summary>
/// <remarks>INVARIANT: both rectangles are reported, so the client can tell WHICH text collides and by
/// how much, and can move the one it owns. The boxes are the texts' own borders, not the objects' —
/// History: docs/decisions/drawings.md#text-overlap</remarks>
public sealed record TextOverlapDto(
    string LabelA,
    string KindA,
    int? ViewNumberA,
    IReadOnlyList<double> BoundsAMin,
    IReadOnlyList<double> BoundsAMax,
    string LabelB,
    string KindB,
    int? ViewNumberB,
    IReadOnlyList<double> BoundsBMin,
    IReadOnlyList<double> BoundsBMax,
    double DepthMm);

/// <summary>Check every inscription of the sheet for overlapping text.</summary>
public sealed record CheckTextOverlapCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>Answer to a sheet-wide text-overlap check.</summary>
/// <param name="Overlaps">Every colliding pair, deepest first; an empty list means the sheet is clear.
/// History: docs/decisions/drawings.md#text-overlap</param>
/// <param name="TextsChecked">How many inscriptions were placed: the count the empty list speaks for.</param>
/// <param name="Notes">What was NOT read (a view that answered no object, a caption without a size), with
/// the placement named <c>estimated</c> where it is not measured.
/// History: docs/decisions/drawings.md#text-overlap</param>
public sealed record CheckTextOverlapResult(
    IReadOnlyList<TextOverlapDto> Overlaps,
    int TextsChecked,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: a named check per view group and the level.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }

    /// <summary>Dimension captions that cover view geometry and dimension lines inside the contour; an
    /// empty list when none. Separate from <see cref="Overlaps"/>, which stays a text-against-text list.
    /// History: docs/decisions/drawings.md#dim-placement</summary>
    public IReadOnlyList<GeometryOverlapDto>? GeometryOverlaps { get; init; }
}

/// <summary>Fill the cells of the drawing's title block (основная надпись).</summary>
public sealed record SetTitleBlockCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Cell values keyed by the DOCUMENTED cell identifier (<c>IStamp.Text(Id)</c>). The mapping
    /// from a GOST 2.104 notion ("наименование", "обозначение", …) to a numeric cell id is NOT documented
    /// in the SDK reference — the caller supplies the id from the drawing's own stamp layout. History:
    /// docs/decisions/drawings.md#stamp-cells</summary>
    public IReadOnlyDictionary<string, string> Cells { get; init; } = new Dictionary<string, string>();
}

/// <summary>One title-block cell, re-read after <c>IStamp.Update()</c>.</summary>
public sealed record TitleBlockCellDto(
    string CellId,
    string? Requested,
    string? ReadBack,
    bool Matched);

/// <summary>One title-block cell an operation refilled on its own, with the value it held before.</summary>
/// <remarks>DOC: <c>istamp_text.html</c> — <c>IStamp.Text(Id)</c> is read-only, so taking the snapshot
/// changes nothing; <c>istamp_getnextcolumnid.html</c> — <c>GetNextColumnId(Id)</c> gives the next NON-EMPTY
/// cell id, which is how the cells are walked. INVARIANT: a cell the document changed is named with its
/// value BEFORE the operation — a silent change of the title block is the defect this field exists for.
/// History: docs/decisions/drawings.md#stamp-cells-name</remarks>
public sealed record TitleBlockCellChangeDto(string CellId, string? Before, string? After);

/// <summary>Result of filling the title block: cells re-read, not echoed, plus what the call changed.</summary>
/// <remarks>INVARIANT: <see cref="DocumentChanged"/> is the comparison of the cell readings BEFORE and
/// AFTER the call, never the setter's return value — a repeated value leaves every cell as it was, and
/// that call is not a change. <see cref="KompasDocumentChangedBefore"/>/<see cref="After"/> carry the
/// documented <c>IKompasDocument.Changed</c> flag (<c>ikompasdocument_changed.html</c>), the kernel's own
/// opinion, so a difference between the two is visible instead of hidden.
/// History: docs/decisions/drawings.md#stamp-linked-cell</remarks>
public sealed record SetTitleBlockResult(
    IReadOnlyList<TitleBlockCellDto> Cells,
    VerificationDto Verification,
    bool DocumentChanged,
    bool? KompasDocumentChangedBefore,
    bool? KompasDocumentChangedAfter,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Export a drawing to a documented interchange format.</summary>
public sealed record ExportDrawingCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Absolute path for the exported file inside the allowed export root.</summary>
    public required string OutputPath { get; init; }

    /// <summary>Target format: <c>dxf</c> or <c>dwg</c> — the only two the SDK reference names for the
    /// converter (<c>iconverter_getfilter.html</c>: FORMAT_DXF=1, FORMAT_DWG=2). PDF is NOT a documented
    /// programmatic route and is refused by name. History: docs/decisions/drawings.md#export-formats</summary>
    public required string Format { get; init; }

    /// <summary>Overwrite an existing file. Default false: rewriting without an explicit flag is a silent
    /// data loss.</summary>
    public bool Overwrite { get; init; }
}

/// <summary>Result of exporting a drawing: the file confirmed by existence, size and signature.</summary>
/// <remarks>DOC: <c>iconverter_convert.html</c> — <c>Convert</c> returns <c>1</c> on success and <c>0</c>
/// on failure; the documented return is reported alongside the file evidence so the caller can see the
/// code and the file agree. History: docs/decisions/drawings.md#export-formats</remarks>
public sealed record ExportDrawingResult(
    string OutputPath,
    string Format,
    long ByteLength,
    string Signature,
    int ConvertResult,
    VerificationDto Verification);

/// <summary>Write the drawing's technical requirements (технические требования) and apply them.</summary>
/// <remarks>DOC: <c>itechnicaldemand_text.html</c> — <c>IDrawingDocument.TechnicalDemand</c> →
/// <c>ITechnicalDemand.Text</c> returns the <c>IText</c> of the block («доступно только для чтения»
/// applies to the property, the text itself is written through <c>IText.Str</c>);
/// <c>itechnicaldemand_update.html</c> — <c>Update()</c> «применить заданные параметры технических
/// требований». The block is created on write, so <c>IsCreated</c> is read back as evidence that the
/// text landed. History: docs/decisions/drawings.md#technical-demand</remarks>
public sealed record SetTechnicalDemandCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Full text of the technical requirements block. Lines are separated by newlines.</summary>
    public required string Text { get; init; }

    /// <summary>Explicit block bounds, <c>[x1, y1, x2, y2]</c> in sheet mm; null — auto placement.</summary>
    /// <remarks>DOC: <c>itechnicaldemand_blocksgabarits.html</c> — <c>BlocksGabarits</c> is a WRITABLE
    /// <c>VT_ARRAY|VT_R8</c> of the block's bounds, and <c>itechnicaldemand_autoplacement.html</c> — the
    /// auto-placement flag. MEASURED: four numbers per block are the two corner pairs ({0,2} = X, {1,3} = Y),
    /// and an explicit write turns <c>AutoPlacement</c> off, so a request cannot ask for both.
    /// History: docs/decisions/drawings.md#technical-demand-placement</remarks>
    public IReadOnlyList<double>? Position { get; init; }
}

/// <summary>Result of writing the technical requirements: the text re-read after Update().</summary>
public sealed record SetTechnicalDemandResult(
    string? ReadBack,
    bool? IsCreated,
    VerificationDto Verification);

/// <summary>Read title-block cells WITHOUT writing them.</summary>
/// <remarks>INVARIANT: this command neither assigns <c>IText.Str</c> nor calls <c>IStamp.Update()</c> —
/// it only reads the ids it is given. A read-only route is required because a setter cannot witness
/// persistence: re-writing the same text before reading it back would pass even on a document that lost
/// the value at reopen. DOC: <c>istamp_text.html</c> — <c>IStamp.Text(Id)</c> is a read-only property
/// returning the cell's <c>IText</c>; <c>itext_str.html</c> — <c>Str</c> is read/write, so reading it is
/// non-mutating. History: docs/decisions/drawings.md#stamp-read</remarks>
public sealed record GetTitleBlockCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Numeric cell identifiers to read, as strings (<c>IStamp.Text(Int32 Id)</c>).</summary>
    public IReadOnlyList<string> CellIds { get; init; } = Array.Empty<string>();
}

/// <summary>One title-block cell read for its own sake, with no requested value to compare against.</summary>
/// <param name="Linked">The cell holds a reference rather than a literal: it carries a
/// <c>ksTItHyperText</c> item (<c>itextitem_itemtype.html</c>, <c>kstextitemenum.html</c>) or reads as the
/// measured expression form <c>^(#…~</c>. A literal written there REPLACES the reference.
/// History: docs/decisions/drawings.md#stamp-linked-cell</param>
public sealed record TitleBlockCellReadingDto(
    string CellId,
    string? ReadBack,
    bool Exists,
    bool Linked);

/// <summary>Result of a read-only title-block read: the cells as the document holds them.</summary>
/// <param name="TablesGabarits">Raw bounds of the stamp's tables as the model returns them
/// (<c>IStamp.TablesGabarits</c>, a variant of doubles). The help names the property «Габариты таблиц
/// штампа» and does not publish the layout of the numbers, so they are passed through uninterpreted.
/// Null on a version without the member (v24), where <see cref="Notes"/> names the version.</param>
/// <param name="Notes">What the answer could not give and why; null when there is nothing to say.</param>
public sealed record GetTitleBlockResult(
    IReadOnlyList<TitleBlockCellReadingDto> Cells,
    VerificationDto Verification,
    IReadOnlyList<double>? TablesGabarits = null,
    IReadOnlyList<string>? Notes = null);

/// <summary>Read the drawing's technical requirements WITHOUT writing them.</summary>
/// <remarks>INVARIANT: no assignment to <c>IText.Str</c> and no <c>Update()</c> — the block is only read.
/// DOC: <c>itechnicaldemand_text.html</c> — <c>Text</c> is read-only and returns the block's <c>IText</c>;
/// <c>itechnicaldemand_iscreated.html</c> — <c>IsCreated</c> reports whether the block is displayed.
/// History: docs/decisions/drawings.md#technical-demand-read</remarks>
public sealed record GetTechnicalDemandCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>Result of a read-only technical-requirements read: the text and the display flag.</summary>
public sealed record GetTechnicalDemandResult(
    string? Text,
    bool? IsCreated,
    VerificationDto Verification);

/// <summary>Enumerate the dimensions of a drawing view WITHOUT creating anything.</summary>
/// <remarks>INVARIANT: a pure read. It exists because <c>IView.ObjectCount</c> is a view-wide counter
/// that cannot name a dimension or a nominal (<c>iview_objectcount.html</c>), while survival across
/// save → close → reopen must be judged on the DIMENSION OBJECTS of the REOPENED document, not on the
/// live object the setter held. DOC: <c>isymbols2dcontainer.html</c> — <c>LineDimensions</c>/
/// <c>RadialDimensions</c>/<c>DiametralDimensions</c>; <c>ilinedimensions.html</c> —
/// <c>X1/Y1/X2/Y2</c>; <c>iradialdimension_props.html</c> — <c>Xc/Yc/Radius</c>;
/// <c>idrawingobject_props.html</c> — <c>Valid</c>. History: docs/decisions/drawings.md#dimensions-read</remarks>
public sealed record ListDimensionsCommand
{
    public required string DocumentId { get; init; }

    /// <summary>View to read (<c>view_ref</c> from <c>kompas_list_drawing_views</c>).</summary>
    public required string ViewRef { get; init; }

    /// <summary>Upper bound on the number of dimension rows returned.</summary>
    public int Limit { get; init; } = 200;
}

/// <summary>One dimension read back from the view's own collections.</summary>
public sealed record DimensionReadingDto
{
    /// <summary>Kind: <c>linear</c>, <c>radial</c>, <c>diametral</c> or <c>angular</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>Code from <c>IDrawingObject.DrawingObjectType</c> (vendor enum).</summary>
    public int? DrawingObjectType { get; init; }

    /// <summary>Whether the object is valid (<c>IDrawingObject.Valid</c>); false after deletion.</summary>
    public bool? Valid { get; init; }

    /// <summary>Nominal, mm: linear — anchor-point distance; radial/diametral — the radius.</summary>
    public double? ValueMm { get; init; }

    /// <summary>Angle of an angular dimension, degrees; null for other kinds.</summary>
    public double? ValueDeg { get; init; }

    /// <summary>The number the dimension SHOWS, parsed from its caption text
    /// (<c>IDimensionText.NominalText</c> → <c>ITextLine.Str</c>): the diameter for a diametral
    /// dimension, the radius for a radial one, the distance for a linear one. Independent of
    /// <see cref="ValueMm"/>, which is the measured GEOMETRY. Null when the object does not answer
    /// QI(IDimensionText). MEASURED: <c>NominalValue</c> is NOT used — it re-reads as the kernel's own
    /// value (the sheet radius, doubled for a diametral dimension), not as the displayed number.
    /// History: docs/decisions/drawings.md#drawing-dimensions-scale</summary>
    public double? NominalMm { get; init; }

    /// <summary>The caption of the number (<c>IDimensionText.NominalText</c>). Null when not answered.</summary>
    public string? Caption { get; init; }

    /// <summary>True when the number was overridden rather than computed — <c>AutoNominalValue</c> is
    /// false. Null when the object does not answer QI(IDimensionText).</summary>
    public bool? CaptionOverridden { get; init; }

    /// <summary><c>X1,Y1</c> for a linear dimension; the centre <c>Xc,Yc</c> otherwise.</summary>
    public IReadOnlyList<double>? Point1 { get; init; }

    /// <summary><c>X2,Y2</c> for a linear dimension; null otherwise.</summary>
    public IReadOnlyList<double>? Point2 { get; init; }

    /// <summary>Position read back in VIEW mm: <c>X3,Y3</c> for a linear dimension, the shelf point for a
    /// radial one on a shelf; null otherwise. History: docs/decisions/drawings.md#dim-placement</summary>
    public IReadOnlyList<double>? PositionMm { get; init; }

    /// <summary>The arbitrary text that REPLACES the sign of the dimension caption
    /// (<c>IDimensionText.SignText</c> → <c>ITextLine.Str</c>). Null when the object does not answer
    /// <c>IDimensionText</c> or on a version without the member (v24), where the answer's notes name the
    /// version. History: docs/decisions/kompas-v25.md#new-members</summary>
    public string? SignText { get; init; }

    /// <summary>Caption text before the nominal (<c>IDimensionText.Prefix</c>), read back.</summary>
    public string? Prefix { get; init; }

    /// <summary>Caption text after the nominal (<c>IDimensionText.Suffix</c>), read back.</summary>
    public string? Suffix { get; init; }

    /// <summary>Sign before the nominal (<c>IDimensionText.Sign</c>).</summary>
    public int? Sign { get; init; }

    /// <summary>Qualitet in the caption (<c>IDimensionText.Tolerance</c>).</summary>
    public string? Tolerance { get; init; }

    /// <summary>Whether the qualitet is drawn (<c>IDimensionText.ToleranceOn</c>).</summary>
    public bool? ToleranceOn { get; init; }

    /// <summary>Whether deviations/limits are drawn (<c>IDimensionText.DeviationOn</c>).</summary>
    public bool? DeviationOn { get; init; }

    /// <summary>Upper/lower deviation, mm (<c>IDimensionText.HighDeviationValue</c>/<c>LowDeviationValue</c>).</summary>
    public double? HighDeviationMm { get; init; }

    public double? LowDeviationMm { get; init; }

    /// <summary>Deviation kind as the kernel reports it: <c>deviation</c>, <c>limits</c> or
    /// <c>line_limits</c>.</summary>
    public string? DeviationType { get; init; }

    /// <summary>Decimal places as <c>IDimensionText.Accuracy</c> reports them (-1 = default).</summary>
    public int? Accuracy { get; init; }

    /// <summary>Caption placement kind (<c>IDimensionParams.TextType</c>): <c>auto</c>, <c>manual</c>
    /// or <c>shelf</c>.</summary>
    public string? TextType { get; init; }

    /// <summary>Shelf angle in degrees (<c>IDimensionParams.ShelfAngle</c>), read back.</summary>
    public double? ShelfAngleDeg { get; init; }

    /// <summary>Shelf leg length in mm (<c>IDimensionParams.ShelfLength</c>), read back.</summary>
    public double? ShelfLengthMm { get; init; }
}

/// <summary>Answer to a dimension enumeration: the rows, the route and named notes.</summary>
/// <param name="UnavailableFields">Fields this answer cannot carry because the connected КОМПАС version has
/// no such member, each with the version named; null when every field was available. It is a separate list
/// because <see cref="Notes"/> means "the read had a problem" and an instrument treats it as such.
/// History: docs/decisions/kompas-v25.md#new-members</param>
public sealed record ListDimensionsResult(
    IReadOnlyList<DimensionReadingDto> Dimensions,
    string Route,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? UnavailableFields = null)
{
    /// <summary>What the answer read: the named dimensions check, its level, and every collection the
    /// view did not answer. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>Rebuild the drawing after a model change so associative views pick up the new geometry.</summary>
/// <remarks>DOC: <c>ikompasdocument2d1_rebuilddocument.html</c> — <c>IKompasDocument2D1.RebuildDocument()</c>
/// «перестроить документ», returning TRUE on success. MEASURED: the shipped interop declares
/// <c>IKompasDocument2D1.RebuildDocument()</c> (Boolean), while <c>IDrawingDocument.RebuildViews</c> —
/// named by the SDK reference — is declared NOWHERE in the assembly, so the documented-but-absent member
/// is named rather than guessed. The rebuild is applied on the document, and the views are RE-READ
/// afterwards to show the effect, never assumed.</remarks>
public sealed record RebuildDrawingViewsCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Revision the mutation is based on; a stale value is refused, not silently applied.</summary>
    public required long ExpectedRevision { get; init; }

    /// <summary>Reference to the associative view whose content is expected to change. It is re-read
    /// after the rebuild so the effect is measured, not assumed.</summary>
    public required string ViewRef { get; init; }
}

/// <summary>Result of a drawing rebuild: the documented return value plus the view re-read afterwards.</summary>
/// <remarks>INVARIANT: <see cref="TitleBlockChanges"/> names every title-block cell the rebuild refilled or
/// cleared, with the value it held BEFORE — MEASURED: <c>RebuildDocument</c> refills the name cell from the
/// source model's <c>ksPart.name</c> and clears the designation cell when the model has no
/// <c>ksPart.marking</c>. History: docs/decisions/drawings.md#stamp-cells-name</remarks>
public sealed record RebuildDrawingViewsResult(
    bool RebuildReturned,
    DrawingViewRowDto ViewBefore,
    DrawingViewRowDto ViewAfter,
    string Route,
    VerificationDto Verification,
    IReadOnlyList<TitleBlockCellChangeDto>? TitleBlockChanges = null)
{
    /// <summary>Views whose anchor moved during the rebuild, with both readings.</summary>
    /// <remarks>MEASURED: a rebuild moved А-А from y 255 to 199.88 and Б-Б from x 300 to 260.04, so a
    /// client that expected only a redrawn picture lost its layout. INVARIANT: every view that moved is named
    /// with the OLD and the NEW anchor; a view whose anchor could not be read before or after is not called
    /// "moved" — it is named in <c>views_anchor_unread</c> instead.
    /// History: docs/decisions/drawings.md#rebuild-moves-views</remarks>
    public IReadOnlyList<MovedViewDto>? ViewsMoved { get; init; }

    /// <summary>View numbers whose anchor was unreadable on one side of the rebuild.</summary>
    public IReadOnlyList<int>? ViewsAnchorUnread { get; init; }
}

/// <summary>One view whose anchor a rebuild moved: identity plus the anchor before and after.</summary>
public sealed record MovedViewDto(
    string? Name,
    int? Number,
    double? XBefore,
    double? XAfter,
    double? YBefore,
    double? YAfter);

/// <summary>Add a drawing designation: roughness, datum or form/location tolerance.</summary>
/// <remarks>DOC: <c>isymbols2dcontainer_props.html</c> names <c>Roughs</c>, <c>Bases</c> and
/// <c>Tolerances</c>; <c>iroughs_add.html</c>, <c>ibases_add.html</c>, <c>itolerances_add.html</c>
/// create the objects; <c>irough_props.html</c>, <c>ibase_props.html</c>, <c>itolerance_props.html</c>
/// and their extra interfaces publish the fields written here. INVARIANT: the answer is re-read from
/// the created object, not the request. History: docs/decisions/drawings.md#drawing-symbols</remarks>
public sealed record AddDrawingSymbolCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    public required string ViewRef { get; init; }

    /// <summary><c>roughness</c>, <c>base</c> or <c>tolerance</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>Anchor in VIEW mm: roughness sign position, datum point or tolerance frame origin.</summary>
    public required IReadOnlyList<double> Position { get; init; }

    /// <summary>Optional leader/branch end in VIEW mm.</summary>
    public IReadOnlyList<double>? BranchPoint { get; init; }

    /// <summary>Roughness parameter, datum label or tolerance value, as text.</summary>
    public string? Text { get; init; }

    /// <summary>Roughness sign type (<c>ksRoughSignEnum</c> 0/1/2) or tolerance special-sign number.</summary>
    public int? Sign { get; init; }

    /// <summary>Roughness icon rotation in degrees (<c>IRough.Angle</c>).</summary>
    public double? AngleDeg { get; init; }

    /// <summary>Roughness leader length (<c>IRoughParams.LeaderLength</c>).</summary>
    public double? LeaderLength { get; init; }

    /// <summary>Roughness leader angle in degrees (<c>IRoughParams.LeaderAngle</c>).</summary>
    public double? LeaderAngleDeg { get; init; }

    /// <summary>Datum drawing type (<c>IBase.DrawType</c>); null leaves it alone.</summary>
    public bool? DrawType { get; init; }

    /// <summary>Datum auto-sorting (<c>IBase.AutoSorted</c>); when false, <c>Text</c> is writable.</summary>
    public bool? AutoSorted { get; init; }

    /// <summary>Tolerance prefix sign (<c>ksTolerancePrefixSignEnum</c>).</summary>
    public int? PrefixSign { get; init; }

    /// <summary>Tolerance suffix sign (<c>ksToleranceSuffixSignEnum</c>).</summary>
    public int? SuffixSign { get; init; }
}

/// <summary>The created drawing symbol, re-read from the document.</summary>
public sealed record AddDrawingSymbolResult(
    string SymbolRef,
    string Kind,
    string? Text,
    int? Sign,
    IReadOnlyList<double>? PositionMm,
    VerificationDto Verification);

/// <summary>Create a local view (broken-out view) bounded by a closed contour in an existing view.</summary>
/// <remarks>DOC: <c>iassociationview_createlocalview.html</c> — <c>CreateLocalView(Contour)</c> takes
/// a closed curve located in the base view; <c>icircles_add.html</c> creates the circle contour;
/// <c>iassociationview_local.html</c> — <c>Local</c> switches the truncated display.
/// INVARIANT: the contour is a circle created in the base view; its centre and radius are in VIEW mm.
/// The contour stays in the drawing because the view owns it as its boundary. To get a local SECTION,
/// first create a section view (<c>kompas_create_section_view</c>) and apply this tool to it.
/// History: docs/decisions/drawings.md#local-view</remarks>
public sealed record CreateLocalViewCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Associative view in which the contour is created.</summary>
    public required string ViewRef { get; init; }

    /// <summary>Circle centre in VIEW mm.</summary>
    public required IReadOnlyList<double> ContourCenter { get; init; }

    /// <summary>Circle radius in VIEW mm.</summary>
    public required double ContourRadiusMm { get; init; }
}

/// <summary>The local view re-read from the document.</summary>
public sealed record CreateLocalViewResult(
    string? ViewRef,
    bool LocalViewCreated,
    bool? LocalDisplayEnabled,
    int? ViewCount,
    VerificationDto Verification);

/// <summary>Create an associative SECTION view of an existing associative view's model.</summary>
/// <remarks>DOC: the trace is a cut line of the base view (<c>isymbols2dcontainer_cutlines.html</c>,
/// <c>icutlines_add.html</c>, <c>icutline_points.html</c>), the section itself is <c>IViews.Add</c> with
/// <c>vt_Section</c> plus <c>IAssociationView.BaseObject</c> (<c>iviews_add.html</c>,
/// <c>iassociationview_baseobject.html</c>). MEASURED: <c>Section = FALSE</c> builds the CUT (the picture
/// behind the plane), <c>TRUE</c> the plain section; the value is honoured only at build time.
/// INVARIANT: the trace is given in ONE system, model or view, never both.
/// History: docs/decisions/drawings.md#section-route</remarks>
public sealed record CreateSectionViewCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Reference to the associative view the cut line is drawn on.</summary>
    public required string BaseViewRef { get; init; }

    /// <summary><c>simple</c> (two points), <c>stepped</c> (four or more points with parallel cutting
    /// runs) or <c>broken</c> (three or more points whose cutting runs meet at an angle).</summary>
    public required string Mode { get; init; }

    /// <summary>Which picture the view holds: <c>cut</c> (the default) or <c>section</c>. Written to
    /// <c>IAssociationView.Section</c> before the first <c>Update</c>, which is the only moment the kernel
    /// honours it. History: docs/decisions/drawings.md#section-kind</summary>
    public string? Kind { get; init; }

    /// <summary>Trace points in MODEL millimetres, flat <c>x0, y0, x1, y1, ...</c>. Mutually exclusive
    /// with <see cref="TraceView"/>.</summary>
    public IReadOnlyList<double>? TraceModel { get; init; }

    /// <summary>Trace points already in VIEW millimetres, the system the cut line stores.</summary>
    public IReadOnlyList<double>? TraceView { get; init; }

    /// <summary><c>left</c> or <c>right</c>: which side of the trace the arrows look to
    /// (<c>icutline_arrowpos.html</c>: TRUE is the left). Mutually exclusive with
    /// <see cref="LookVector"/>.</summary>
    public string? Look { get; init; }

    /// <summary>Look direction as a vector in VIEW millimetres; it must be perpendicular to the cutting
    /// runs, and its side is what the arrows follow.</summary>
    public IReadOnlyList<double>? LookVector { get; init; }

    /// <summary>Anchor point of the section view on the sheet, in drawing mm.</summary>
    public double X { get; init; }

    public double Y { get; init; }

    /// <summary>Section view scale; null leaves the KOMPAS default (1:1).</summary>
    public double? Scale { get; init; }

    /// <summary>Whether the section keeps the projection link of its base view
    /// (<c>iassociationview_projectionlink</c> is a FLAG, not a name); null leaves it as it is.</summary>
    public bool? ProjectionLink { get; init; }

    /// <summary>Letter of the cut line; null lets KOMPAS assign it.</summary>
    public string? Letter { get; init; }
}

/// <summary>A section view read back from the drawing.</summary>
public sealed record SectionViewDto
{
    public required string ViewRef { get; init; }

    public string? CutLineRef { get; init; }

    public string? ViewType { get; init; }

    /// <summary><c>simple</c>, <c>stepped</c> or <c>broken</c>, as the trace it was built from.</summary>
    public string? Mode { get; init; }

    /// <summary>The value the view was built with: FALSE is the cut, TRUE the plain section.</summary>
    public bool? Section { get; init; }

    /// <summary>The same value in the client's words: <c>cut</c> or <c>section</c>, read from
    /// <see cref="Section"/>. Null when the value was not read.</summary>
    public string? Kind { get; init; }

    public double? Scale { get; init; }

    public double? X { get; init; }

    public double? Y { get; init; }

    /// <summary>Trace re-read from the cut line, in VIEW mm.</summary>
    public IReadOnlyList<double>? TraceView { get; init; }

    /// <summary>Whether the arrows look to the left of the trace.</summary>
    public bool? LookLeft { get; init; }

    public string? Letter { get; init; }

    /// <summary>Designation as the kernel writes it, e.g. <c>Б-Б(1:1)</c>.</summary>
    public string? Designation { get; init; }

    public string? SourcePath { get; init; }

    public bool? ProjectionLink { get; init; }

    public int? ObjectCount { get; init; }

    public double? HatchStep { get; init; }

    public double? HatchAngle { get; init; }

    public int? HatchStyle { get; init; }
}

/// <summary>Result of creating a section view: re-read from the drawing.</summary>
public sealed record CreateSectionViewResult(
    SectionViewDto Section,
    VerificationDto Verification);

/// <summary>Read one section view back from the drawing.</summary>
/// <remarks>DOC: the same members the creation reads — <c>IView</c>, <c>IAssociationView</c>,
/// <c>IViewDesignation</c>, <c>IHatchParam</c> and the base <c>ICutLine</c> of the view.
/// INVARIANT: a view of another type is refused with its type named, not read as a section.
/// History: docs/decisions/drawings.md#section-route</remarks>
public sealed record GetSectionViewCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Reference to the section view (from <c>kompas_list_drawing_views</c> or creation).</summary>
    public required string ViewRef { get; init; }
}

/// <summary>Answer to reading one section view.</summary>
public sealed record GetSectionViewResult(
    SectionViewDto Section,
    VerificationDto Verification);

/// <summary>Delete a section view and, unless told otherwise, the cut line it was built from.</summary>
/// <remarks>MEASURED: <c>IDrawingObject.Delete()</c> removes the view alone — the cut line stays in the
/// document's cut-line container, so it is deleted separately here.
/// History: docs/decisions/drawings.md#section-route</remarks>
public sealed record DeleteSectionViewCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    public required string ViewRef { get; init; }

    /// <summary>Keep the cut line in the drawing instead of deleting it with the view; null means
    /// "delete it with the view", the measured default of the kernel.</summary>
    public bool? KeepCutLine { get; init; }
}

/// <summary>Answer to deleting a section view: what is left of it, re-read from the document.</summary>
public sealed record DeleteSectionViewResult(
    bool ViewDeleted,
    bool CutLineDeleted,
    int RemainingViews,
    VerificationDto Verification);

/// <summary>Change an existing section: its trace, the arrow side, its scale and its anchor.</summary>
/// <remarks>DOC: the trace is written through the view's own <c>ICutLine.Points</c> and the geometry
/// through <c>IView.Scale/X/Y</c>, both followed by <c>IDrawingObject.Update</c>.
/// INVARIANT: the response is the SAME view re-read afterwards, so adding a view cannot pass as an edit.
/// MEASURED: <c>Section</c> cannot be switched after the view is built — <c>Update</c> answers false and the
/// picture stays; the value is a property of creation, not of editing.
/// History: docs/decisions/drawings.md#section-route</remarks>
public sealed record UpdateSectionViewCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    public required string ViewRef { get; init; }

    /// <summary>New trace in VIEW millimetres, flat <c>x0, y0, ...</c>; null leaves it alone.</summary>
    public IReadOnlyList<double>? TraceView { get; init; }

    /// <summary><c>left</c> or <c>right</c>; null leaves the arrows as they are.</summary>
    public string? Look { get; init; }

    /// <summary>Kind the caller expects the view to have (<c>cut</c> or <c>section</c>). Asking for the
    /// OTHER kind is refused: a built view keeps its picture (measured), so it must be deleted and built
    /// again. Repeating the current kind is accepted and changes nothing.</summary>
    public string? Kind { get; init; }

    /// <summary>New scale; null leaves it alone.</summary>
    public double? Scale { get; init; }

    public double? X { get; init; }

    public double? Y { get; init; }
}

/// <summary>Result of changing a section: the same view before and after.</summary>
public sealed record UpdateSectionViewResult(
    SectionViewDto Before,
    SectionViewDto After,
    VerificationDto Verification);
