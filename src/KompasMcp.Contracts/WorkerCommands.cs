using System.Text.Json.Serialization;

namespace KompasMcp.Contracts.Ipc;

/// <summary>Command names on the Host→Worker pipe. Adding a command means adding a handler in the Worker; an unhandled
/// name fails as CAPABILITY_UNAVAILABLE rather than being ignored.</summary>
public static class WorkerCommands
{
    public const string EnvironmentProbe = "env.probe";
    public const string Ping = "sys.ping";

    /// <summary>Session inventory: KOMPAS instances and documents held by THIS Worker, with a dirty flag. A control
    /// command, not geometry: it serves exactly one decision — whether the session can be released without losing
    /// edits.</summary> <remarks>A separate command, not a repeat of <c>doc.list</c>: that one requires
    /// <c>application_id</c> and describes one instance, while release needs an inventory of ALL instances at once —
    /// otherwise a second application's document would stay unnamed and the "unsaved edits" refusal would be
    /// incomplete.</remarks>
    public const string SessionInventory = "session.inventory";
    public const string Connect = "app.connect";
    public const string Disconnect = "app.disconnect";
    public const string ListDocuments = "doc.list";
    public const string CreateDocument = "doc.create";
    public const string OpenDocument = "doc.open";
    public const string GetContext = "doc.context";

    /// <summary>Which document owns each minted reference. A REGISTRY lookup: no COM, no model change.</summary>
    /// <remarks>WHY A SEPARATE COMMAND. The Host must journal the document of a mutation that addresses it by
    /// reference (<c>sketch_ref</c>, <c>face_ref</c>, ...) BEFORE the command leaves for the Worker, because an
    /// unknown outcome is exactly the case where no answer comes back. The reference-to-document mapping lives
    /// in the Worker's registry, so the Host asks for it instead of guessing. A control-lane command: the
    /// lookup is pure memory, so it must not queue behind a long CAD command.
    /// History: docs/decisions/host.md#reference-document</remarks>
    public const string ReferenceDocuments = "ref.documents";
    public const string SaveDocument = "doc.save";
    public const string CloseDocument = "doc.close";

    /// <summary>A file checkpoint of a PART or a DRAWING outside any scenario: create, restore or drop.</summary>
    /// <remarks>The point is a copy of the document FILE, not a <c>SaveAs</c> of the live document: MEASURED,
    /// <c>SaveAs</c> moves the live document into the copy, so a point taken that way would be overwritten by
    /// the client's next ordinary save. The copy lives in the service directory under
    /// <c>&lt;control_copy_directory&gt;/control-copies/checkpoints/</c>.
    /// History: docs/decisions/files.md#checkpoint-store</remarks>
    public const string Checkpoint = "doc.checkpoint";

    /// <summary>Read-only listing of the checkpoints of one document path.</summary>
    public const string ListCheckpoints = "doc.checkpoints";
    public const string ListFeatures = "feat.list";

    /// <summary>Enumerates a part's SKETCHES — the objects <c>kompas_list_features</c> deliberately does not
    /// list.</summary>
    /// <remarks>DOC: <c>ksPart.EntityCollection(short objType)</c> — «При создании массив заполняется объектами
    /// указанного типа, содержащимися в компоненте» (<c>kspart_entitycollection.html</c>) with the type
    /// <c>o3d_sketch = 5</c>, «эскиз» → <c>ksSketchDefinition</c> / <c>ISketch</c> (<c>obj3dtype.html</c>).
    /// MEASURED: that collection still yields sketches with readable definitions after save → close → reopen
    /// (probe L), which is exactly what a reference minted at creation time does not survive. A separate
    /// command, not a wider <c>feat.list</c>: <c>feature_count</c> is asserted unchanged by neighbouring
    /// operations, so the meaning of that number must not move.
    /// History: docs/decisions/adapter-sketch.md#sketch-enumeration</remarks>
    public const string ListSketches = "sketch.list";
    public const string ListBodies = "body.list";

    /// <summary>Show or hide one assembly component or one solid body by its published address.</summary>
    /// <remarks>DOC: <c>imodelobject_hidden.html</c> / <c>imodelobject_update.html</c> — the flag is a
    /// read/write property and takes effect after <c>Update</c>; <c>kspart_hidden.html</c> names the same
    /// state for a component through API5. History: docs/decisions/adapter-core.md#object-visibility</remarks>
    public const string SetVisibility = "visibility.set";

    /// <summary>Reads the colour and optical properties of ONE object: the document's own top component,
    /// an assembly instance or a solid body.</summary>
    /// <remarks>DOC: <c>icolorparam7.html</c> — the additional interface of <c>IModelObject</c>,
    /// <c>IBody7</c>, <c>IEmbodiment</c> via <c>IUnknown::QueryInterface</c>; members <c>Color</c>,
    /// <c>UseColor</c>, <c>Ambient</c>, <c>Diffuse</c>, <c>Specularity</c>, <c>Shininess</c>,
    /// <c>Transparency</c>, <c>Emission</c>. History: docs/decisions/adapter-core.md#model-color</remarks>
    public const string GetColor = "color.get";

    /// <summary>Writes the colour and optical properties of ONE object and answers with the re-read
    /// state.</summary>
    /// <remarks>DOC: <c>imodelobject_update.html</c> — «метод Update необходимо вызвать … чтобы эти
    /// изменения вступили в силу». History: docs/decisions/adapter-core.md#model-color</remarks>
    public const string SetColor = "color.set";

    /// <summary>Creates one «Копия геометрии» operation from another part's saved file.</summary>
    /// <remarks>DOC: <c>imodelcontainer_copiesgeometry.html</c> → <c>icopiesgeometry_add.html</c> →
    /// <c>icopygeometry_addinitialobjectsfromexternaldocument.html</c> →
    /// <c>imodelobject_update.html</c>. MEASURED: without the <c>Update()</c> the operation stays a draft
    /// while the add call already answers TRUE.
    /// History: docs/decisions/master-geometry.md#copy-geometry-route</remarks>
    public const string CopyGeometry = "master.copy_geometry";

    /// <summary>Lists the document's copy operations: source path, watching flag, mode flags.</summary>
    public const string ListCopiesGeometry = "master.list_copies_geometry";

    /// <summary>Synchronises one copy with its source.</summary>
    public const string SynchroniseCopy = "master.synchronise_copy";

    public const string Measure = "geom.measure";
    public const string ResolveSelection = "geom.resolve";
    public const string ReadTopology = "topo.read";
    public const string CreateSketch = "sketch.create";
    public const string EditSketch = "sketch.edit";

    /// <summary>Changes the SUPPORT plane of an EXISTING sketch through the documented
    /// <c>ksSketchDefinition.SetPlane</c> («Изменить базовую плоскость эскиза»,
    /// <c>kssketchdefinition_setplane.html</c>), then a mandatory <c>sketch.Update()</c>.</summary> <remarks>DOC: the
    /// second half of the <c>edit</c> action of row <c>AUX-SKETCH.plane_and_profile_lifecycle</c>; the profile half is
    /// <c>kompas_edit_sketch</c>. A separate command, not a <c>plane</c> field on <c>kompas_edit_sketch</c>.
    /// History: docs/decisions/contracts.md#sketch-plane-command</remarks>
    public const string SetSketchPlane = "sketch.set_plane";
    public const string FinishSketch = "sketch.finish";
    public const string Extrude = "feat.extrude";

    /// <summary>Fillet by explicit references to the edges of the final body.</summary>
    public const string Fillet = "feat.fillet";

    /// <summary>Full fillet by three face groups (SM-10, profile part-ops-v1).</summary>
    public const string FullFillet = "feat.full_fillet";

    /// <summary>Tube element by a sketch or one body edge (SM-06, profile part-ops-v1).</summary>
    public const string PipeElement = "feat.pipe_element";

    /// <summary>Remove chosen bodies of a part (SM-25, profile part-body-remove-v1).</summary>
    public const string RemoveBody = "feat.remove_body";

    /// <summary>Chamfer by explicit edge references (docs/05 SM-11). MEASURED: in API5 this is
    /// <c>NewEntity(o3d_chamfer=33)</c> + <c>ksChamferDefinition.SetChamferParam</c>; the «расстояние и угол» mode is
    /// API7 only (<c>IChamfer.Angle</c>).
    /// History: docs/decisions/contracts.md#chamfer-route</summary>
    public const string Chamfer = "feat.chamfer";

    /// <summary>Native hole (docs/05 SM-07). Modes MEASURED and reachable only through API7: mode parameters live on
    /// <c>HoleParameters</c> cast to the interface of its own mode (<c>ISpotfacingHoleParameters</c>,
    /// <c>ICountersinkHoleParameters</c>). A position off the origin is set by <c>IHoleDisposal.Point3DParamSurface</c>
    /// + <c>OffsetType=ksOffsetByCoords</c>.
    /// History: docs/decisions/contracts.md#hole-route</summary>
    public const string Hole = "feat.hole";

    /// <summary>Rotation (docs/05 SM-03). Route lies ENTIRELY in API7: <c>IModelContainer.Rotateds.Add(type)</c> →
    /// <c>QI(IRotated)</c> → write parameters → <c>Update()</c>. The API5 wrapper (<c>NewEntity</c> + <c>Create()</c>)
    /// does not work on this object — MEASURED, not a property of rotation.
    /// History: docs/decisions/contracts.md#rotation-route</summary>
    public const string Rotated = "feat.rotated";

    /// <summary>Sweep — «Элемент по траектории» (docs/05 SM-04).</summary> <remarks>DOC: the route is documented API5.
    /// <c>obj3dtype.html</c> documents <c>o3d_baseEvolution = 45 → ksBaseEvolutionDefinition</c>, but
    /// <c>ievolutions_add.html</c> lists only <c>o3d_bossEvolution</c> and <c>o3d_cutEvolution</c> for
    /// <c>IEvolutions::Add</c> — the base type is absent. MEASURED: <c>IEvolutions.Add(45)</c> returns
    /// <c>KompasAPI7.EvolutionClass</c>; the working route is <c>ksPart.NewEntity(45)</c> +
    /// <c>ksBaseEvolutionDefinition</c>.
    /// History: docs/decisions/contracts.md#sweep-route</remarks>
    public const string Sweep = "feat.sweep";

    /// <summary>Loft (docs/05 SM-05).</summary> <remarks>DOC: the route is documented API5, as with sweep.
    /// <c>obj3dtype.html</c> documents <c>o3d_baseLoft = 30 → ksBaseLoftDefinition</c>, but <c>ilofts_add.html</c>
    /// lists only <c>o3d_bossLoft</c> and <c>o3d_cutLoft</c> for <c>ILofts::Add</c>. MEASURED: the working route is
    /// <c>ksPart.NewEntity(30)</c> + <c>ksBaseLoftDefinition</c>, confirmed by volume <c>28000</c>.
    /// History: docs/decisions/contracts.md#loft-route</remarks>
    public const string Loft = "feat.loft";

    /// <summary>Shell (docs/05 SM-13).</summary> <remarks>DOC: the route is documented API7, the only one of the three
    /// needing no base type: <c>ishells_add.html</c> declares <c>IShells::Add()</c> with no type argument. MEASURED:
    /// <c>IModelContainer.Shells.Add()</c> returns <c>KompasAPI7._ShellClass</c> and casts to <c>IShell</c>; volumes
    /// 21632 / 24832 / 40256 confirm.
    /// History: docs/decisions/contracts.md#shell-route</remarks>
    public const string Shell = "feat.shell";

    /// <summary>Draft from a base — «Уклон» (docs/05 SM-12).</summary> <remarks>DOC: <c>ksinclinedefinition.html</c>
    /// (definition from <c>ksEntity::GetDefinition</c>, members <c>FaceArray</c>, <c>SetPlane</c>, <c>angle</c>,
    /// <c>direction</c>), <c>obj3dtype.html</c> (<c>o3d_incline = 42</c>). MEASURED: the angle is in degrees and the
    /// product flag is read against the normal of the base object.
    /// History: docs/decisions/adapter-features.md#draft-route-and-direction</remarks>
    public const string Draft = "feat.draft";

    /// <summary>Draft from a base line — «Уклон от базовой линии» (docs/05 SM-12).</summary> <remarks>DOC: API7 only —
    /// <c>idraftsfromedges_add.html</c> (<c>Add</c> → properties → <c>Update</c>); API5 has no definition for
    /// <c>o3d_DraftFromEdges = 644</c>, so no API5 route is attempted.
    /// History: docs/decisions/adapter-features.md#draft-route-and-direction</remarks>
    public const string DraftFromEdges = "feat.draft_from_edges";

    /// <summary>Rib — «Ребро жёсткости» (docs/05 SM-14).</summary> <remarks>DOC: API5 route —
    /// <c>obj3dtype.html</c> gives <c>o3d_ribOperation = 44</c> with <c>ksRibDefinition</c>, obtained through
    /// <c>ksEntity::GetDefinition</c>. The route is API5 and not API7 because the THICKNESS lives only on
    /// <c>ksRibDefinition.SetThinParam</c>: <c>irib_propers.html</c> lists five members of <c>IRib</c> and no
    /// thickness among them. MEASURED: <c>Side</c> counts from the DIRECTION OF THE CURVE, so only one of the four
    /// values builds on a given chain; success is therefore confirmed by numbers, never by the value passed.
    /// History: docs/decisions/ribs.md#routes</remarks>
    public const string Rib = "feat.rib";

    /// <summary>Native thread designation — условное изображение резьбы (docs/05 SM-08).</summary> <remarks>DOC: API7
    /// only — <c>ibody7_threads.html</c> → <c>ithreads_add.html</c> (<c>Add</c> → properties → <c>Update</c>);
    /// diameter and pitch live on the ADDITIONAL interface <c>IThreadsParameters</c>, and <c>Internal</c> is
    /// read-only there, so the type is read from the model instead of taken as input.
    /// History: docs/decisions/adapter-features.md#thread-route</remarks>
    public const string Thread = "feat.thread";

    /// <summary>Boolean operation on bodies with an explicit target and tools (docs/05 SM-15).</summary> <remarks>DOC:
    /// the documented API7 boolean path: <c>IModelContainer.Booleans.Add()</c> → <c>IBoolean</c> with <c>BaseObject</c>
    /// (target), <c>ModifyObjects</c> (tools), <c>BooleanType</c>, <c>SaveCopyModifyObjects</c>, then <c>Update()</c>.
    /// MEASURED: difference is target minus tools; the <c>ksBooleanType</c> values <c>ksIntersect=1</c>,
    /// <c>ksDifference=2</c>, <c>ksUnion=3</c> come from the enum, not the catalog. INVARIANT: the core neither rejects
    /// a repeated reference nor checks the target is outside the tool set.
    /// History: docs/decisions/contracts.md#boolean-route</remarks>
    public const string SolidBoolean = "solid.boolean";

    /// <summary>Splitting a body into parts by a plane (docs/05 SM-16).</summary> <remarks>DOC: route is the documented
    /// API7 path: <c>IModelContainer.SplitSolids.Add()</c> → <c>ISplitSolid</c> with the single meaningful member
    /// <c>CutObjects</c>, then <c>Update()</c>. MEASURED: splitting keeps ALL parts by construction, so no separate
    /// "kept set" member is needed.
    /// History: docs/decisions/contracts.md#split-route</remarks>
    public const string SolidSplit = "solid.split";

    /// <summary>Cutting a body by a plane with a chosen kept side (docs/05 SM-16).</summary> <remarks>DOC: route is the
    /// documented API7 path: <c>IModelContainer.Cuts.Add()</c> → <c>ICut</c> with <c>BuildingType = ksCutByPlane</c>,
    /// <c>CutObject</c> = plane, <c>Direction</c> = side choice, then <c>Update()</c>. MEASURED sign rule: with normal
    /// <c>(1,0,0)</c> and plane <c>x = 10</c>, <c>Direction = true</c> keeps the side along the normal (<c>s &gt;
    /// 0</c>, V = 18 000), <c>false</c> the opposite one (<c>s &lt; 0</c>, V = 6 000).
    /// History: docs/decisions/contracts.md#cut-by-plane-route</remarks>
    public const string SolidCutByPlane = "solid.cut_by_plane";

    /// <summary>Body translation and rotation (docs/05 SM-17).</summary> <remarks>DOC: route is the documented API7
    /// path: <c>IModelContainer.BodyRepositions.Add()</c> → <c>IBodyReposition</c> with <c>RepositionBody</c> = body,
    /// the placement written by <c>Position.InitByMatrix3D</c>, then <c>Update()</c>. MEASURED: only a homogeneous 4×4
    /// matrix writes the placement; routes from 12 numbers and <c>SetDisplacementByAxis</c> return <c>Update()
    /// = true</c> and do NOT move the body, so the adapter MUST verify the placement. Rotation direction is the
    /// right-hand rule, <c>(x,y) → (−y,x)</c>.
    /// History: docs/decisions/contracts.md#reposition-route</remarks>
    public const string SolidReposition = "solid.reposition";

    /// <summary>Direct face move without the feature tree (docs/05 SM-24.move_faces).</summary> <remarks>DOC: the
    /// documented API7 route — <c>ISurfaceContainer.FaceMovers</c> (obtained from <c>IPart7</c>) →
    /// <c>IFaceMovers.Add</c> → <c>IFaceMover.SetFaces(Faces, TangentFaces)</c> with <c>Offset</c> and
    /// <c>Direction</c> → <c>IModelObject.Update</c>. MEASURED: an API5 face answers as <c>IFace</c> only through
    /// <c>TransferInterface(face, ksAPI7Dual, 0)</c>; <c>Update() = true</c> alone does not prove the move, so the
    /// volume and the area are read back.
    /// History: docs/decisions/direct-faces.md#implementation</remarks>
    public const string MoveFaces = "solid.move_faces";

    /// <summary>Direct face deletion in two documented modes (docs/05 SM-24.delete_faces).</summary> <remarks>DOC:
    /// the documented API7 route — <c>ISurfaceContainer.FaceRemovers</c> (obtained from <c>IPart7</c>) →
    /// <c>IFaceRemovers.Add</c> → <c>IFaceRemover.Faces</c> + <c>SaveBody</c> → <c>IModelObject.Update</c>.
    /// MEASURED: on a box all six faces answer <c>Update() = false</c> with <c>SaveBody = true</c> and <c>true</c>
    /// with <c>SaveBody = false</c>, so the mode is judged by the numbers read back, never by <c>Update()</c>.
    /// History: docs/decisions/direct-faces.md#delete-restore</remarks>
    public const string DeleteFaces = "solid.delete_faces";

    /// <summary>Restore a surface from a face (docs/05 SM-24.restore_faces.by_face).</summary> <remarks>DOC: the
    /// documented API7 route — <c>ISurfaceContainer.RestoredSurfaces</c> → <c>IRestoredSurfaces.Add</c> →
    /// <c>IRestoredSurface.Face</c> → <c>IModelObject.Update</c>. MEASURED: the result is a separate surface
    /// object, not a healed body, so the check is «one more body», not «volume back».
    /// History: docs/decisions/direct-faces.md#delete-restore</remarks>
    public const string RestoreFaces = "solid.restore_faces";

    /// <summary>Parametric definiteness of an existing sketch — the status KOMPAS shows with the «+», «−», «!»
    /// signs.</summary> <remarks>DOC: route is documented API7: <c>TransferInterface(sketchEntity, ksAPI7Dual, 0)</c> →
    /// <c>ISketch.ConstraintsState</c> of type <c>ksConstraintsStateEnum</c>. MEASURED: five repeated reads changed
    /// neither volume nor topology counts, so the command runs as a READ — without <c>BeginEdit</c>, <c>Update</c> or
    /// rebuild.
    /// History: docs/decisions/contracts.md#sketch-status-route</remarks>
    public const string SketchStatus = "sketch.status";

    /// <summary>Writes ONE parametritic constraint on an object of an existing sketch (block G6).
    /// </summary> <remarks>DOC: the documented API7 route —
    /// <c>IDrawingObject1::NewConstraint()</c> (<c>idrawingobject1_newconstraint.html</c>) →
    /// <c>IParametriticConstraint</c> → <c>Create()</c> (<c>iparametriticconstraint_create.html</c>).
    /// MEASURED: the object is taken from the sketch's own drawing container, and its <c>Constraints</c>
    /// list is readable ONLY inside the edit session — outside it the same object answers <c>null</c>
    /// without an exception, so every confirmation happens inside the session.
    ///</remarks>
    public const string CreateSketchConstraint = "sketch.constraint.create";

    /// <summary>Reads the constraints of the sketch's objects (block G6).</summary>
    public const string ListSketchConstraints = "sketch.constraint.list";

    /// <summary>Deletes one constraint of an object or all of them (block G6).</summary>
    public const string DeleteSketchConstraint = "sketch.constraint.delete";

    /// <summary>Creates a LINEAR DIMENSION on a segment of an existing sketch (block G6).
    /// </summary> <remarks>DOC: <c>IView</c> QI <c>ISymbols2DContainer</c> →
    /// <c>ILineDimensions::Add()</c> → <c>ILineDimension</c> → <c>Update()</c>; then the association
    /// (<c>ksCAssociation</c>), the fixed dimension (<c>ksCFixedDim</c>) and the value
    /// (<c>ksCDimWithVariable</c>). MEASURED: the association is what makes the value drive the
    /// geometry; without it the value is accepted and the length does not move.
    /// History: docs/decisions/contracts.md#sketch-dimension</remarks>
    public const string CreateSketchDimension = "sketch.dimension.create";

    /// <summary>Reading the parameters of an existing feature (docs/05 §7 kompas_get_feature).</summary>
    public const string GetFeature = "feat.get";
    /// <summary>Editing the parameters of an existing feature in place (docs/05 §4.3, §7).</summary>
    public const string UpdateFeature = "feat.update";

    /// <summary>Grid pattern (docs/05 SM-18). Route is API7 only:
    /// <c>IModelContainer.FeaturePatterns.Add(o3d_meshCopy=35)</c> → <c>QI(ILinearPattern)</c>.</summary> <remarks>DOC:
    /// the API7 route is published by SDK page <c>copytype.html</c> («o3d_meshCopy 35 ILinearPattern»). Not API5: the
    /// API5 definitions exist in the metadata dump, but patterns have no product route through <c>NewEntity +
    /// Create()</c> — the API5 wrapper around an API7 factory object builds nothing (<c>Create()</c> returns
    /// <c>true</c>, the volume does not change).
    /// History: docs/decisions/contracts.md#pattern-grid-route</remarks>
    public const string PatternGrid = "pattern.grid";

    /// <summary>Circular pattern (docs/05 SM-19): <c>FeaturePatterns.Add(o3d_circularCopy=36)</c> →
    /// <c>QI(ICircularPattern)</c>.</summary>
    public const string PatternCircular = "pattern.circular";

    /// <summary>Mirror pattern (docs/05 SM-23): <c>FeaturePatterns.Add(o3d_mirrorOperation=48</c> or
    /// <c>o3d_mirrorAllOperation=49)</c> → <c>QI(IMirrorPattern)</c>, the second kind additionally
    /// <c>QI(IChooseBodies7)</c>.</summary>
    public const string PatternMirror = "pattern.mirror";

    /// <summary>Re-read the parameters of an existing pattern or mirror from the model.</summary>
    public const string PatternRead = "pattern.read";

    /// <summary>Component array along a curve (profile <c>assembly-ext-v1</c>, ASM-13):
    /// <c>IModelContainer.FeaturePatterns.Add(o3d_curvePartArray=40)</c> → <c>QI(IPathPattern)</c>.</summary>
    /// <remarks>DOC: <c>copytype.html</c> («o3d_curvePartArray 40 IPathPattern»), <c>ipathpattern_props.html</c>.
    /// MEASURED by the probe: the trajectory must be an EDGE of the assembly's component — a sketch and a
    /// collection element of <c>o3d_curveElement</c> are written and read back as null, and <c>Update()</c>
    /// answers false. History: docs/decisions/assembly-ext.md#path-pattern</remarks>
    public const string PatternPath = "pattern.path";

    /// <summary>Array of part operations by points (profile <c>part-ops-v1</c>, SM-21).</summary>
    public const string PatternPoints = "pattern.points";
    public const string PatternTable = "pattern.table";

    /// <summary>Array of assembly components by sample (profile <c>part-ops-v1</c>, SM-22).</summary>
    public const string PatternDerived = "pattern.derived";

    /// <summary>Suppress and restore a feature (ksFeature.excluded, MEASURED).</summary>
    public const string SuppressFeature = "feat.suppress";

    /// <summary>Delete a feature with a list of dependent candidates before touching KOMPAS.</summary>
    public const string DeleteFeature = "feat.delete";
    public const string Rebuild = "doc.rebuild";
    public const string ExportStep = "export.step";
    public const string ImportStep = "import.step";
    public const string ExportImage = "export.image";

    /// <summary>Save a body/part to STL through the documented additional-format route
    /// (<c>ksDocument3D.SaveAsToAdditionFormat</c> with <c>format_STL</c>). The file is a MUTATION of the
    /// file system, so the tool carries an <c>operation_id</c>; the model itself is not changed.</summary>
    public const string ExportStl = "export.stl";

    /// <summary>Save a part/assembly to IGES through the same documented additional-format route, with
    /// <c>format_IGES</c>. A file-system mutation like <see cref="ExportStl"/>; the model is not changed.</summary>
    public const string ExportIges = "export.iges";
    public const string UnitProbe = "probe.units";

    // BOM domain (block BOM_MINIMAL, profile bom-minimal-v1): bom.get → BOM-01, bom.export → BOM-02,
    // bom.component_properties → BOM-03 (block BOM_PROPERTIES).
    public const string GetBom = "bom.get";
    public const string ExportBom = "bom.export";
    public const string GetComponentProperties = "bom.component_properties";

    // Level (b) of the BOM (block BOM_SPEC_READ): the native specification objects of a model.
    public const string GetSpecification = "bom.get_specification";

    /// <summary>Rows of a <c>.spw</c> DOCUMENT — the document-level read of the specification block.</summary>
    /// <remarks>DOC: <c>idocuments_open.html</c> (open by the documented route),
    /// <c>ikompasdocument_specificationdescriptions.html</c> (the collection is a property of the base
    /// <c>IKompasDocument</c>). History: docs/decisions/bom.md#spec-read-spw</remarks>
    public const string GetSpecificationDocument = "bom.get_specification_document";

    /// <summary>Creation of one row of a MODEL specification — the first write of the block.</summary>
    /// <remarks>DOC: <c>ispecificationbaseobjects_add.html</c> (the object enters the collection only),
    /// <c>ispecificationobject_update.html</c> (this is what creates it in the document).
    /// History: docs/decisions/bom.md#spec-add-row</remarks>
    public const string AddSpecificationRow = "bom.specification_add_row";

    /// <summary>Edit of one row of a MODEL specification — the API5 road, which is the one that persists.</summary>
    /// <remarks>DOC: <c>ksspecification_ksspcobjectedit.html</c> (the object is opened for editing and the edit
    /// ends with <c>ksSpcObjectEnd</c>), <c>ksspecification_kssetspcobjectcolumntext.html</c> (text by column
    /// TYPE), <c>ksspecification_ksspccount.html</c>, <c>ksspecification_ksspcposition.html</c>.
    /// History: docs/decisions/bom.md#spec-edit-row</remarks>
    public const string EditSpecificationRow = "bom.specification_edit_row";

    /// <summary>Deletion of one row of a MODEL specification — the last write of the block.</summary>
    /// <remarks>DOC: <c>ispecificationobject_delete.html</c> — the documented member removes a base or an
    /// auxiliary specification object «из документа и из коллекции».
    /// History: docs/decisions/bom.md#spec-delete-row</remarks>
    public const string DeleteSpecificationRow = "bom.specification_delete_row";

    /// <summary>Connection of a model (assembly or drawing) to a <c>.spw</c> document.</summary>
    /// <remarks>DOC: <c>ispecificationdescription_specificationdocumentname.html</c> («полное имя файла
    /// документа спецификации подключенного к данному чертежу или сборке») and
    /// <c>ispecificationtuning_linktype.html</c> (<c>slNone</c>/<c>slOnlyObjects</c>/
    /// <c>slWithPositionCalculate</c>); both are changed by the description's <c>Update()</c>.
    /// History: docs/decisions/bom.md#spec-link</remarks>
    public const string LinkSpecification = "bom.specification_link";

    // Assembly domain (order C1). Commands are named after the modes of profile assemblies-minimal-v1:
    // asm.list_components → ASM-03, asm.insert_component → ASM-02, asm.set_placement → ASM-04,
    // asm.replace_component → ASM-05, asm.check_links → ASM-06. ASM-01/ASM-07 reuse the common
    // lifecycle (doc.create/doc.open/doc.save/doc.close) instead of starting a second one.
    public const string ListComponents = "asm.list_components";
    public const string InsertComponent = "asm.insert_component";
    public const string SetComponentPlacement = "asm.set_placement";
    public const string ReplaceComponent = "asm.replace_component";
    public const string CheckComponentLinks = "asm.check_links";
    public const string DeleteComponent = "asm.delete_component";

    // ── block G9 "exploded view" (profile dismantle-minimal-v1) ──
    // asm.set_dismantle → DSM-01…DSM-03, asm.list_dismantle_steps → DSM-04. Both rest on the documented
    // QI(IAssemblyDocument → IDismantleParameters); a step's direction is an OBJECT (an auxiliary axis),
    // because the interface has no numeric direction input.
    public const string SetDismantle = "asm.set_dismantle";
    public const string ListDismantleSteps = "asm.list_dismantle_steps";

    // ── block G11 "dynamic cross-sections" (profile sections-minimal-v1) ──
    // model.create_section → SEC-01/SEC-02, model.set_section_mode → SEC-03, model.list_sections → SEC-04.
    // All three rest on the documented QI(IKompasDocument3D → IDynamicCrossSectionsManager); a step's plane
    // is an OBJECT handed out by the parameters (IPlane3DByOffset), because the interface has no numeric
    // plane input.
    public const string CreateSection = "model.create_section";
    public const string SetSectionMode = "model.set_section_mode";
    public const string ListSections = "model.list_sections";

    // ── block C2 "minimal mates" (profile mates-minimal-v1) ──
    // mate.create → MATE-01, mate.list → MATE-02, mate.set_parameter → MATE-03,
    // mate.set_fixed → MATE-04, mate.delete → MATE-05. MATE-06 (component placement after a mate)
    // is read by the existing asm.list_components and starts no tool of its own.
    public const string ListMates = "mate.list";
    public const string CreateMate = "mate.create";
    public const string SetMateParameter = "mate.set_parameter";
    public const string SetMateFixed = "mate.set_fixed";
    public const string DeleteMate = "mate.delete";
    // ── block SMB "sheet-metal body" (profile sheet-metal-minimal-v1) ──
    // sheet_metal.create_body → SMB-01, sheet_metal.get → SMB-02, sheet_metal.edit_body → SMB-03.
    // The route is the documented API7 one: ISheetMetalContainer from IPart7, then Add() and Update().
    public const string CreateSheetMetalBody = "sheet_metal.create_body";
    public const string GetSheetMetal = "sheet_metal.get";
    public const string EditSheetMetalBody = "sheet_metal.edit_body";
    // sheet_metal.create_bend → SMB-04, sheet_metal.create_hole → SMB-05: the two features of a body.
    public const string CreateSheetMetalBend = "sheet_metal.create_bend";
    public const string CreateSheetMetalHole = "sheet_metal.create_hole";
    // sheet_metal.create_cut: a cut by a sketch standing on a flat face of the body.
    public const string CreateSheetMetalCut = "sheet_metal.create_cut";
    // sheet_metal.set_unfold / sheet_metal.get_unfold: the unfold STATE of a body, not a feature.
    public const string SetSheetMetalUnfold = "sheet_metal.set_unfold";
    public const string GetSheetMetalUnfold = "sheet_metal.get_unfold";
    // sheet_metal.export_flat_dxf: the unfolded body as a DXF file, through a temporary drawing.
    public const string ExportSheetMetalFlatDxf = "sheet_metal.export_flat_dxf";
    // flat_part.export_dxf: the contour of a flat part of constant thickness as a DXF file.
    public const string ExportFlatDxf = "flat_part.export_dxf";
    // ── block DRW "drawings" (profile drawings-minimal-v1) ──
    // drawing.create_views → DRW-01, drawing.list_views → DRW-02, drawing.add_dimension → DRW-03,
    // drawing.set_title_block → DRW-04, drawing.export → DRW-05, drawing.set_technical_demand →
    // DRW-06, drawing.edit_view → the view edit action of DRW-01.
    public const string CreateDrawingViews = "drawing.create_views";

    public const string CreateSectionView = "drawing.create_section_view";

    public const string CreateLocalView = "drawing.create_local_view";

    public const string AddDrawingSymbol = "drawing.add_symbol";

    public const string GetSectionView = "drawing.get_section_view";

    public const string DeleteSectionView = "drawing.delete_section_view";

    public const string UpdateSectionView = "drawing.update_section_view";
    public const string ListDrawingViews = "drawing.list_views";
    public const string AddDimension = "drawing.add_dimension";
    public const string SetTitleBlock = "drawing.set_title_block";
    // drawing.set_sheet_format: the format of an EXISTING drawing through ILayoutSheet.Format →
    // ISheetFormat, committed by ILayoutSheet.Update(). A separate command, not a field of the stamp setter:
    // that answer's document_changed is a comparison of STAMP CELL readings, and a sheet that changed while
    // every cell stayed would be reported as «документ не изменён».
    public const string SetSheetFormat = "drawing.set_sheet_format";
    public const string ExportDrawing = "drawing.export";
    public const string SetTechnicalDemand = "drawing.set_technical_demand";
    public const string EditView = "drawing.edit_view";
    // READ-ONLY siblings of the two setters above. A setter cannot witness persistence: it assigns the
    // expected value and then reads it back, so it passes even on a document that lost the value at
    // reopen. These read without carrying any expected value. History: docs/decisions/drawings.md#stamp-read
    public const string GetTitleBlock = "drawing.get_title_block";
    public const string GetTechnicalDemand = "drawing.get_technical_demand";
    // READ-ONLY dimension enumeration of the DRW-03 `read` action: a typed route that pairs each placed
    // dimension and reads its nominal, so survival across save → close → reopen can be judged on the
    // dimension objects themselves instead of on the view-wide `IView.ObjectCount`.
    public const string ListDimensions = "drawing.list_dimensions";
    // READ-ONLY sheet-wide text-overlap check: the captions of the dimensions, the designations and the
    // technical-requirements block are placed as boxes and compared, so a client can see the collisions
    // BEFORE saving and after a view edit moved dimensions it had already placed.
    // History: docs/decisions/drawings.md#text-overlap
    public const string CheckTextOverlap = "drawing.check_text_overlap";
    // Rebuild the drawing after a model change (DRW-01 `rebuild` action). DOC:
    // ikompasdocument2d1_rebuilddocument.html. The typed member exists in the shipped interop;
    // IDrawingDocument.RebuildViews does NOT (measured by reflection).
    public const string RebuildDrawingViews = "drawing.rebuild_views";
    // ── block VM "variables and material" (profile variables-material-minimal-v1) ──
    // var.list → VM-01, var.set_value → VM-02, var.set_expression → VM-03, mat.get → VM-04,
    // mat.set → VM-04. VM-05 (save → close → reopen) reuses the common lifecycle plus the two
    // read-only commands, VM-06 measures an existing tool (kompas_measure), VM-07 reuses the shared
    // mutation/revision/dedup mechanism, VM-08 is the refusal class of all five commands.
    public const string ListVariables = "var.list";
    public const string SetVariableValue = "var.set_value";
    public const string SetVariableExpression = "var.set_expression";
    public const string GetMaterial = "mat.get";
    public const string SetMaterial = "mat.set";
    // ── block G3 "variable creation and parameter binding" (profile variables-bind-minimal-v1) ──
    // var.create → VB-01, feat.parameters → VB-02 (READ: no operation_id, no revision bump),
    // feat.bind_parameter → VB-03/VB-04. Unbinding is the same command with a numeric constant
    // expression, so no fourth command is introduced for VB-04.
    public const string CreateVariable = "var.create";
    public const string ListFeatureParameters = "feat.parameters";
    public const string BindParameter = "feat.bind_parameter";
    // ── block G1 "assembly interference and gaps" (profile assembly-interference-minimal-v1) ──
    // asm.check_interference → INT-01/INT-02/INT-03, asm.measure_gap → INT-04. Both are READ: no
    // operation_id, no revision bump. INT-05…INT-08 are a SCENARIO over these two commands plus the
    // existing asm.set_placement, so no third command is introduced for the placement series.
    public const string CheckInterference = "asm.check_interference";
    public const string MeasureGap = "asm.measure_gap";
    public const string Shutdown = "sys.shutdown";

    /// <summary>Creates a part auxiliary-geometry object — a plane, axis or point (<c>dep.refs.planes</c>,
    /// <c>dep.refs.axes</c>, <c>dep.refs.points_axes</c>).</summary> <remarks>DOC: route is documented API7, from the
    /// v24 help: <c>IAuxiliaryGeomContainer.GetPlanes3D/GetAxes3D</c>, <c>IModelContainer.GetPoints3D</c>, then
    /// <c>Add(ksObj3dTypeEnum)</c> with a type from the official table <c>obj3dtype.html</c>: <c>o3d_planeOffset</c> =
    /// 14, <c>o3d_planeAngle</c> = 15, <c>o3d_axis2Points</c> = 10, <c>o3d_axisConeFace</c> = 11, <c>o3d_axisEdge</c> =
    /// 12, <c>o3d_point3D</c> = 70.
    /// History: docs/decisions/contracts.md#aux-geometry-route</remarks>
    public const string CreateAuxGeometry = "aux.create";

    /// <summary>Enumerates and reads part auxiliary-geometry objects: planes, axes, points.</summary>
    /// <remarks>MEASURED: the help documents <c>IAxes3D.GetAxis3DByName</c>, <c>IPoints3D.GetPoint3DByName</c> and
    /// <c>ISketchs.GetSketchByName</c>, but the shipped <c>Interop.KompasAPI7.dll</c> has NOT ONE member containing
    /// <c>ByName</c>. A name is therefore matched by enumerating the collection through the documented members
    /// <c>Count</c> + indexed property + <c>Name</c>. The returned collection index is NOT declared a stable address: a
    /// rebuild shifts it.
    /// History: docs/decisions/contracts.md#aux-list-route</remarks>
    public const string ListAuxGeometry = "aux.list";

    /// <summary>Edits an ALREADY CREATED plane as a part object: offset, tilt angle, support (<c>dep.refs.planes</c>,
    /// action <c>edit</c>).</summary> <remarks>A separate route, not a field on another call. MEASURED: editing the
    /// feature through a <c>plane</c> field was ACCEPTED (failure code <c>None</c>) and did NOT change the geometry.
    /// Here the edit goes through the documented setters <c>IPlane3DByOffset.Offset</c> / <c>IPlane3DByAngle.Angle</c>
    /// / <c>IPlane3DBy*.BasePlane</c>, then <c>Update()</c> and <c>RebuildModel</c>, and the answer carries the value
    /// READ BACK, not a success code passed off as an applied edit. History:
    /// docs/decisions/contracts.md#update-plane-route</remarks>
    public const string UpdatePlane = "aux.update_plane";

    /// <summary>Enumerates the entities of an EXISTING sketch with a STABLE ADDRESS (<c>dep.sketch.entities</c>,
    /// actions <c>discover</c> and <c>read</c>).</summary> <remarks>DOC: route documented by the v24 help:
    /// <c>ISketch.BeginEditEx(true)</c> → <c>IKompasDocument2D.ViewsAndLayersManager.Views</c> → <c>IView</c> →
    /// <c>IDrawingContainer.GetObjects(ksAllObj)</c> → address <c>IKompasDocument1.GetObjectId</c> →
    /// <c>ISketch.EndEdit()</c>. The address is not a collection index nor a coordinate: it is the <c>GetObjectId</c>
    /// string that <c>FindObjectById</c> accepts back, so it survives a rebuild and a reopen; a collection index is NOT
    /// declared a stable address.</remarks>
    public const string ListSketchEntities = "sketch.entities";

    /// <summary>Address-targeted edit of ONE existing sketch entity (<c>dep.sketch.entities</c>, action
    /// <c>edit</c>).</summary> <remarks>MEASURED: the earlier sketch-edit schema accepted only a mode
    /// (<c>append</c>/<c>replace</c>/<c>delete_entities</c>) and a WHOLE NEW set of primitives — it recreated the
    /// contour rather than editing an entity (after <c>replace</c> the base-body volume changed from 80000 to 24000).
    /// Here the edit targets exactly one entity, and the answer carries the state read AFTER the edit — "accepted" and
    /// "applied" differ by measurement, not wording.
    /// History: docs/decisions/contracts.md#sketch-entity-edit-route</remarks>
    public const string EditSketchEntity = "sketch.entity_edit";

    /// <summary>Bounded scenario: a plan of registered tool calls orchestrated by the Host.</summary>
    /// <remarks>INVARIANT: this command is never sent to the Worker — the Host runs the plan and each
    /// step travels as its own command. It exists so the tool has a behaviour and a schema like any
    /// other registry entry. History: docs/decisions/scenario.md#scenario-run</remarks>
    public const string Scenario = "scenario.run";
}

/// <summary>Request to create an auxiliary-geometry object.</summary> <remarks><para><b>Kind and mode are separated,
/// not merged into one field.</b> <see cref="Kind"/> answers "what it is" (plane, axis, point), <see cref="Mode"/> "how
/// it is built". One field with six values would make the answer ambiguous: "angle" without a kind does not say the
/// angle of what.</para> <para><b>Fields of foreign modes are not silently ignored.</b> Each mode declares its own set;
/// a field outside the set is rejected with <c>INVALID_ARGUMENT</c> listing its own fields. An accepted and ignored
/// field survives to acceptance looking like completed work — exactly the defect the contract forbids.</para></remarks>
public sealed record CreateAuxGeometryCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary><c>plane</c>, <c>axis</c> or <c>point</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>Construction mode. For a plane: <c>offset</c> (offset along the normal) or <c>angle</c> (tilt around a
    /// base line). For an axis: <c>by_2_points</c>, <c>by_face</c> (cylindrical or conical surface), <c>by_edge</c>.
    /// For a point: <c>coordinates</c> or <c>displace</c> (offset from a support vertex).</summary>
    public required string Mode { get; init; }

    /// <summary>Offset in mm. Only for <c>plane/offset</c>.</summary>
    public double? OffsetMm { get; init; }

    /// <summary>Angle in degrees. Only for <c>plane/angle</c>.</summary>
    public double? AngleDeg { get; init; }

    /// <summary>Direction sign. For an offset plane — along or against the normal; for a tilted one — the side the
    /// angle is measured from. <c>null</c> means "not set", and then the documented KOMPAS default is used rather than
    /// ours: substituting a sign ourselves would pass a guess off as a parameter.</summary>
    public bool? Direction { get; init; }

    /// <summary>Base plane by name: <c>xy</c>, <c>xz</c> or <c>yz</c>. Plane only.</summary>
    public string? BasePlane { get; init; }

    /// <summary>Base line (tilt axis) — a reference to an axis. Only for <c>plane/angle</c>.</summary>
    public string? BaseAxisRef { get; init; }

    /// <summary>Support — a FLAT FACE by reference. For <c>plane/offset</c> this is the documented support
    /// (<c>IPlane3DByOffset.BasePlane</c> accepts «базовую плоскость ИЛИ плоскую грань»).</summary>
    public string? BaseFaceRef { get; init; }

    /// <summary>First axis point. Only for <c>axis/by_2_points</c>.</summary>
    public double[]? Point1Mm { get; init; }

    /// <summary>Second axis point. Only for <c>axis/by_2_points</c>.</summary>
    public double[]? Point2Mm { get; init; }

    /// <summary>Axis face. Only for <c>axis/by_face</c>.</summary>
    public string? FaceRef { get; init; }

    /// <summary>Axis edge. Only for <c>axis/by_edge</c>.</summary>
    public string? EdgeRef { get; init; }

    /// <summary>Point coordinates. Only for <c>point/coordinates</c>.</summary>
    public double[]? CoordinatesMm { get; init; }

    /// <summary>Support vertex of the point. Only for <c>point/displace</c>.</summary>
    public string? AssociationVertexRef { get; init; }

    /// <summary>Point offset from the support vertex. Only for <c>point/displace</c>.</summary>
    public double[]? DisplacementMm { get; init; }

    /// <summary>Name of the object to create. Optional: without it KOMPAS supplies its own. A name is not an address:
    /// the address is the reference minted by enumeration.</summary>
    public string? Name { get; init; }
}

/// <summary>Result of creating an auxiliary-geometry object: read BACK from the model, not a restatement of the
/// request.</summary>
/// <param name="Kind">WHAT was created: <c>plane</c>, <c>axis</c>, <c>point</c> — read from the model.</param>
/// <param name="Mode">HOW it was built, read from the model in the request vocabulary. <c>null</c> when the native
/// construction is not expressible in that vocabulary (then <see cref="SubKind"/> carries the native type and the
/// reason is in <see cref="Diagnostics"/>). It is NEVER the echoed request: <see cref="Verification"/> carries a
/// <c>mode_read_back</c> check comparing the two, so a mismatch is visible instead of silently substituted.</param>
public sealed record AuxGeometryResult(
    string Kind,
    string? Mode,
    string? ReferenceId,
    string? Name,
    string? SubKind,
    double[]? PointMm,
    double[]? DirectionMm,
    double? AngleDeg,
    double? OffsetMm,
    bool? Direction,
    string? BaseName,
    string? LineName,
    int PlaneCount,
    int AxisCount,
    int PointCount,
    IReadOnlyList<string> Diagnostics,
    VerificationDto? Verification = null);

/// <summary>Request to enumerate auxiliary-geometry objects.</summary>
public sealed record ListAuxGeometryCommand
{
    public required string DocumentId { get; init; }

    /// <summary>What to read: <c>planes</c>, <c>axes</c>, <c>points</c> or <c>all</c>.</summary>
    public required string Include { get; init; }

    /// <summary>Name to address ONE object. Optional.</summary>
    public string? Name { get; init; }

    /// <summary>Row limit. The bound is named as a number: a row costs one COM call.</summary>
    public int? Limit { get; init; }
}

/// <summary>Enumeration answer: rows, route and collection counts.</summary>
public sealed record AuxGeometryListResult(
    IReadOnlyList<AuxGeometryRowDto> Rows,
    IReadOnlyDictionary<string, int?> CollectionCounts,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named rows check, its level, and every collection the read
    /// could not enumerate.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>Auxiliary-geometry enumeration row: an empty field means "not read", not zero.</summary>
/// <param name="Kind">WHAT it is: <c>plane</c>, <c>axis</c>, <c>point</c> (or <c>unreadable</c>).</param>
/// <param name="Mode">HOW it was built, in the request vocabulary of <c>kompas_create_aux_geometry</c>;
/// <c>null</c> when not expressible there (native type then in <see cref="SubKind"/>, reason in the notes).</param>
/// <param name="ReferenceId">Reference to this object, of the SAME kind the consuming tools accept
/// (<c>kompas_create_sketch</c>, <c>kompas_create_aux_geometry</c>, <c>kompas_update_plane</c>). <c>null</c>
/// when it could not be registered — the reason is then in <see cref="Notes"/>, and the row stays published.</param>
public sealed record AuxGeometryRowDto(
    string Kind,
    string? Mode,
    int Index,
    string? Name,
    string? SubKind,
    double[]? PointMm,
    double[]? DirectionMm,
    double? AngleDeg,
    double? OffsetMm,
    bool? Direction,
    string? BaseName,
    string? LineName,
    string? ReferenceId,
    IReadOnlyList<string> Notes);

/// <summary>Request to edit an existing plane. Exactly ONE of <see cref="OffsetMm"/> and <see cref="AngleDeg"/> is set,
/// and it must match the plane kind: an offset plane has no angle, a tilted one has no offset.</summary> <remarks>A
/// field of a foreign kind is rejected with <c>INVALID_ARGUMENT</c> listing the allowed ones — for the same reason
/// creation does this: an accepted and ignored field survives to acceptance looking like a completed edit.</remarks>
public sealed record UpdatePlaneCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Plane reference minted by creation or enumeration.</summary>
    public required string PlaneRef { get; init; }

    /// <summary>New offset along the normal, mm. Offset plane only.</summary>
    public double? OffsetMm { get; init; }

    /// <summary>New tilt angle, degrees. Tilted plane only.</summary>
    public double? AngleDeg { get; init; }

    /// <summary>New support by name: <c>xy</c>, <c>xz</c> or <c>yz</c>.</summary>
    public string? BasePlane { get; init; }

    /// <summary>Direction sign: along or against the normal, the side the angle is measured from.</summary>
    public bool? Direction { get; init; }
}

/// <summary>Plane-edit result: the value READ BACK from the model and an applied flag derived from comparing the
/// request with the read-back.</summary>
public sealed record PlaneUpdateResult(
    string? ReferenceId,
    string? Kind,
    string? Mode,
    string? SubKind,
    string? Name,
    double? OffsetMm,
    double? AngleDeg,
    bool? Direction,
    string? BaseName,
    double[]? PointMm,
    double[]? DirectionMm,
    bool Applied,
    string? AppliedEvidence,
    int PlaneCount,
    IReadOnlyList<string> Diagnostics);

/// <summary>Request to enumerate sketch entities.</summary>
public sealed record ListSketchEntitiesCommand
{
    public required string SketchRef { get; init; }

    /// <summary>Address of ONE entity. Optional: without it all are enumerated.</summary>
    public string? Address { get; init; }

    /// <summary>Row limit: a row costs one COM call, the bound is named as a number.</summary>
    public int? Limit { get; init; }

    /// <summary>Ask for the FULL vertex list of a polyline or a spline. The default is <c>false</c>, and
    /// then <c>points_mm</c> is <c>null</c> while <c>start_mm</c>/<c>end_mm</c> are still read — a curve
    /// with 2000 vertices would otherwise dominate an enumeration that exists to find its free ends.
    /// <c>points_complete</c> says which of the two happened, so a list that is absent is never read as
    /// a short one.</summary>
    public bool IncludePoints { get; init; }

    /// <summary><c>full</c> (the default) or <c>brief</c>: brief publishes the ADDRESS and the kind of each
    /// entity only, so a sketch of hundreds of entities answers with a list of addresses instead of a table
    /// of coordinates.</summary>
    /// <remarks>WHY IT EXISTS: the entity table carries 27 fields per row and a client that only wants to
    /// know WHICH objects exist pays for all of them (MEASURED: a full enumeration of a dense sketch ran to
    /// hundreds of thousands of characters). INVARIANT: a brief row is marked as such in the answer's notes,
    /// so an absent coordinate never reads as an unread one.
    /// History: docs/decisions/adapter-sketch.md#sketch-entity-brief</remarks>
    public string? Detail { get; init; }
}

/// <summary>Sketch-entity enumeration answer: rows, collection counts, route, notes.</summary>
public sealed record SketchEntitiesResult(
    IReadOnlyList<SketchEntityRowDto> Rows,
    IReadOnlyDictionary<string, int?> CollectionCounts,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named entities check, its level, and every entity the read
    /// could not address.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

/// <summary>Sketch-entity enumeration row. An empty field means "not read", not zero; the reason is
/// named in <see cref="Notes"/>.</summary>
/// <param name="PointsCount">Vertices of a polyline/spline; <c>null</c> for other kinds and when the
/// member did not answer. Members and figures: docs/decisions/adapter-sketch.md#sketch-entity-kind</param>
/// <param name="Closed">Closure of a polyline/spline; <c>null</c> for other kinds and when the member
/// did not answer.</param>
/// <param name="EntityKind">Normalised kind in the INPUT contract's vocabulary, so a client need not
/// know the vendor's <c>DrawingObjectType</c> names; <c>null</c> when the object is none of them.</param>
public sealed record SketchEntityRowDto(
    int Index,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Address,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? TypeCode,
    IReadOnlyList<string> Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? PointsCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Closed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? EntityKind = null,
    /// <summary>Length of a LINE SEGMENT in millimetres, read from the object itself. <c>null</c> for
    /// other kinds and when the member did not answer — "not read", never zero. It is what lets a
    /// client verify that a driving dimension really moved the geometry.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? LengthMm = null,
    /// <summary>Radius of an ARC or a CIRCLE in millimetres, read from the object itself. <c>null</c>
    /// for other kinds and when the member did not answer — "not read", never zero. It is the quantity a
    /// diametral or a radial driving dimension moves, so the same argument as <see cref="LengthMm"/>
    /// applies: the client reads it back instead of trusting the answer of the write.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? RadiusMm = null,
    /// <summary>Inclination of a LINE SEGMENT to the X axis of the sketch, in degrees, read from the
    /// object itself. <c>null</c> for other kinds and when unread. MEASURED: 0 for a segment along X and
    /// 30 for one at 30°, so the angle BETWEEN two segments is the difference of their readings — the
    /// quantity an angular driving dimension moves.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? AngleDeg = null,
    /// <summary>Coordinates of a POINT entity, mm (<c>IPoint.X/Y</c>). <c>null</c> for other kinds and
    /// when unread. A client reads them to verify a relation itself instead of trusting the answer of a
    /// write that claimed to establish it.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? XMm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? YMm = null,
    /// <summary>End points of a LINE SEGMENT or an ARC, mm (<c>ILineSegment.X1/Y1/X2/Y2</c>,
    /// <c>IArc.X1/Y1/X2/Y2</c>). <c>null</c> for other kinds and when unread.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? X1Mm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? Y1Mm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? X2Mm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? Y2Mm = null,
    /// <summary>Centre of a CIRCLE or an ARC, mm (<c>ICircle.Xc/Yc</c>, <c>IArc.Xc/Yc</c>). <c>null</c>
    /// for other kinds and when unread.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? CenterXMm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? CenterYMm = null,
    /// <summary>The point in the MIDDLE of an ARC, mm (<c>IArc.X3/Y3</c>). <c>null</c> for other kinds
    /// and when unread; it is what a "point on the middle of a curve" relation is checked against.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? MidXMm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? MidYMm = null,
    /// <summary>Vertices of a polyline or the THROUGH points of a spline, mm, in storage order and as
    /// long as <see cref="PointsCount"/>. <c>null</c> for other kinds, when unread, and when
    /// <c>include_points</c> was not asked for — see <see cref="PointsComplete"/>, which tells the two
    /// apart. Coordinates are in the SKETCH frame, the same frame the write takes.
    /// Figures: docs/decisions/adapter-sketch.md#sketch-vertex-read</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<IReadOnlyList<double>>? PointsMm = null,
    /// <summary>WHAT <see cref="PointsMm"/> holds, named honestly instead of assumed: <c>vertices</c> —
    /// a polyline's own vertices (<c>IPolyLine2D.GetPoint</c>); <c>through_points</c> — the base points of
    /// a Bezier curve's nodes, the points the curve PASSES THROUGH (<c>IBezier.GetPoint</c>; the node's
    /// left/right points are tangent handles and are NOT mixed in); <c>control_points</c> — the poles of a
    /// NURBS curve (<c>INurbs.GetPoint</c>), through which the curve does NOT pass. <c>null</c> for other
    /// kinds.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PointsKind = null,
    /// <summary>First point of an OPEN curve, mm — the same point as <see cref="PointsMm"/>[0], read even
    /// when the full list was not asked for, so a client finds free ends without knowing the storage
    /// order. <c>null</c> for a CLOSED curve (there is no free end) and for other kinds.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<double>? StartMm = null,
    /// <summary>Last point of an OPEN curve, mm — the same point as <see cref="PointsMm"/>[^1]. The same
    /// rules as <see cref="StartMm"/>.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<double>? EndMm = null,
    /// <summary><c>true</c> when <see cref="PointsMm"/> carries ALL <see cref="PointsCount"/> points;
    /// <c>false</c> when the list is absent because <c>include_points</c> was not set, or (named in the
    /// row notes) because a point did not read. <c>null</c> when the field does not apply to the kind.
    /// INVARIANT: the list is never shortened silently — an absent list is always told apart from a
    /// short one.</summary>
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? PointsComplete = null);

/// <summary>Request for an address-targeted sketch-entity edit. <see cref="Address"/> is mandatory: an edit of "the
/// first entity that comes up" is not address-targeted.</summary>
public sealed record EditSketchEntityCommand
{
    public required string SketchRef { get; init; }

    public required long ExpectedRevision { get; init; }

    public required string Address { get; init; }

    /// <summary><c>set_layer</c> — assign the layer number, <c>delete</c> — delete the entity.</summary>
    public required string Action { get; init; }

    /// <summary>Layer number. Mandatory when <c>action = set_layer</c>.</summary>
    public int? LayerNumber { get; init; }
}

/// <summary>Address-targeted edit result: the state READ AFTER the edit through the same address, and an applied flag.
/// "The code did not refuse" is not declared an application.</summary>
public sealed record SketchEntityEditResult(
    string? Address,
    string Action,
    bool Applied,
    bool? ResolvedAfter,
    int? LayerAfter,
    string? KindAfter,
    int EntityCountBefore,
    int EntityCountAfter,
    string Route,
    IReadOnlyList<string> Notes);

/// <summary>Result of <see cref="WorkerCommands.EnvironmentProbe"/> — the P0 evidence record.</summary>
public sealed record EnvironmentProbeResult
{
    public required string WorkerRuntime { get; init; }

    public required string ProcessBitness { get; init; }

    /// <summary>ProgID → CLSID resolution actually observed in the registry.</summary>
    public required IReadOnlyDictionary<string, string?> ProgIdMap { get; init; }

    public required string? RegisteredServerPath { get; init; }

    public required string ServerPathBitness { get; init; }

    /// <summary>Live KOMPAS processes found by the OS, with window state. Read-only observation.</summary>
    public required IReadOnlyList<RunningInstanceInfo> RunningInstances { get; init; }

    /// <summary>Number of KOMPAS objects visible in the running object table.</summary>
    public required int RotEntryCount { get; init; }

    public required IReadOnlyList<string> InteropAssemblies { get; init; }

    public required IReadOnlyList<string> TypeLibraries { get; init; }

    /// <summary>Anything the probe could not determine — surfaced, not hidden.</summary>
    public IReadOnlyList<string> Unknowns { get; init; } = Array.Empty<string>();
}

public sealed record RunningInstanceInfo(int ProcessId, string ProcessName, bool HasMainWindow, string? MainWindowTitle, DateTimeOffset? StartTimeUtc, long WorkingSetBytes);

/// <summary>Payload of <see cref="WorkerCommands.Connect"/>.</summary>
public sealed record ConnectCommand
{
    public required ConnectMode Mode { get; init; }

    /// <summary>Explicit selector. Null means "attach is only allowed if exactly one candidate exists". Never resolves
    /// to "whichever object the ROT handed back first".</summary>
    public int? ProcessId { get; init; }

    public string? WindowTitle { get; init; }

    public string? ApplicationId { get; init; }

    public bool MakeVisible { get; init; }
}

public sealed record ConnectConflict
{
    public required IReadOnlyList<RunningInstanceInfo> Candidates { get; init; }

    /// <summary>ROT entries grouped by PID; more than one PID means the caller must choose.</summary>
    public required IReadOnlyList<int> RotProcessIds { get; init; }
}

public sealed record DisconnectCommand
{
    public required string ApplicationId { get; init; }

    public bool CloseOwnedApplication { get; init; }
}

public sealed record ListDocumentsCommand
{
    public required string ApplicationId { get; init; }
}

public sealed record CreateDocumentCommand
{
    public required string ApplicationId { get; init; }

    public required DocumentKind Kind { get; init; }

    public string? Name { get; init; }

    public string? Marking { get; init; }

    /// <summary>Sheet format of a DRAWING: <c>a0</c>…<c>a5</c> or <c>user</c>. Null keeps the template's own
    /// format, which is what the tool did before this field existed. Refused for a part or an assembly: a
    /// sheet belongs to a 2D document, and silence would read as «applied».
    /// History: docs/decisions/drawings.md#sheet-format</summary>
    public string? SheetFormat { get; init; }

    /// <summary><c>portrait</c> or <c>landscape</c>; null leaves the template's orientation alone.</summary>
    public string? SheetOrientation { get; init; }

    /// <summary>Multiplicity of the standard format; null leaves the template's value alone.</summary>
    public int? SheetMultiplicity { get; init; }

    /// <summary>Width of a USER format in mm; required with <c>user</c>, refused otherwise.</summary>
    public double? SheetWidthMm { get; init; }

    /// <summary>Height of a USER format in mm; required with <c>user</c>, refused otherwise.</summary>
    public double? SheetHeightMm { get; init; }
}

public sealed record OpenDocumentCommand
{
    public required string ApplicationId { get; init; }

    /// <summary>Absolute, already policy-checked by the Host.</summary>
    public required string Path { get; init; }

    public required DocumentAccess Access { get; init; }
}

public sealed record GetContextCommand
{
    public required string DocumentId { get; init; }

    public string Detail { get; init; } = "minimal";
}

/// <summary>References whose owning document the Host needs before it journals a mutation.</summary>
public sealed record ReferenceDocumentsCommand
{
    public required IReadOnlyList<string> References { get; init; }
}

public sealed record SaveDocumentCommand
{
    public required string DocumentId { get; init; }

    public string? TargetPath { get; init; }

    public required long ExpectedRevision { get; init; }
}

public sealed record CloseDocumentCommand
{
    public required string DocumentId { get; init; }

    public required DirtyPolicy DirtyPolicy { get; init; }
}

/// <summary>One <c>kompas_checkpoint</c> call: the action plus only the fields that action uses.</summary>
/// <remarks>INVARIANT: a field of a FOREIGN action is rejected with <c>INVALID_ARGUMENT</c> listing the
/// allowed ones — an accepted and ignored field survives to acceptance looking like completed work.
/// History: docs/decisions/files.md#checkpoint-tool</remarks>
public sealed record CheckpointCommand
{
    public required string OperationId { get; init; }

    /// <summary><c>create</c>, <c>restore</c> or <c>drop</c>.</summary>
    public required string Action { get; init; }

    /// <summary>The document. Required for <c>create</c>; optional for <c>restore</c>, where the point's
    /// manifest names the path and a document that is not open only means there is nothing to close.</summary>
    public string? DocumentId { get; init; }

    /// <summary>The point to restore or drop, as issued by <c>create</c>. Required there, refused by
    /// <c>create</c>.</summary>
    public string? CheckpointId { get; init; }

    /// <summary>Free-form note kept in the manifest, up to 64 characters. <c>create</c> only.</summary>
    public string? Label { get; init; }

    /// <summary>Save the document before copying it. <c>create</c> only.</summary>
    public bool? SaveFirst { get; init; }

    /// <summary>Open the restored file again after writing it back. <c>restore</c> only.</summary>
    public bool? Reopen { get; init; }

    /// <summary>How external components of an ASSEMBLY are referenced by the point: <c>copy</c> (default;
    /// components are copied into the point) or <c>read_only</c> (the point holds the top file alone and
    /// protects no component). Refused for a part and a drawing: they have one file, so a mode there would be
    /// accepted and ignored. <c>create</c> only; the recorded mode is published as <c>external_parts</c>.</summary>
    public string? ExternalParts { get; init; }
}

/// <summary>Arguments of the checkpoint LISTING: exactly one of the two names the document.</summary>
public sealed record ListCheckpointsCommand
{
    public string? DocumentId { get; init; }

    /// <summary>Absolute path of the document file, already policy-checked by the Host.</summary>
    public string? Path { get; init; }
}

public sealed record ListFeaturesCommand
{
    public required string DocumentId { get; init; }
}

public sealed record ListSketchesCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>One sketch of a part, as a row of <c>kompas_list_sketches</c>.</summary>
/// <param name="SketchRef">A FRESH reference minted against the current revision — the same kind the
/// sketch tools accept; it is what makes a sketch reachable again after a rebuild or a reopen.</param>
/// <param name="Index">Position in the collection. A POSITION, not an address: a rebuild shifts it.</param>
/// <param name="Created">Whether the object is built. <c>null</c> means the flag did not read — named in
/// <see cref="Notes"/>, never reported as "not created".</param>
/// <param name="SupportPlaneName">Name of the support plane, read through <c>ksSketchDefinition.GetPlane()</c>;
/// <c>null</c> when it did not read, named in <see cref="Notes"/>.</param>
public sealed record SketchRowDto
{
    public required string SketchRef { get; init; }

    public string? Name { get; init; }

    public required int Index { get; init; }

    public bool? Created { get; init; }

    public string? SupportPlaneName { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>Answer of <c>kompas_list_sketches</c>: the rows, the named route and the collection-level
/// notes.</summary>
/// <remarks>An OBJECT, not a bare array, and that is the same shape the neighbouring readers publish
/// (<c>kompas_list_sketch_entities</c>, <c>kompas_list_aux_geometry</c>): a bare array has nowhere to
/// put the route, and a client that receives an empty array cannot tell "no sketches" from "the
/// collection was not read" — the distinction this tool exists to keep.</remarks>
public sealed record SketchListResult(
    IReadOnlyList<SketchRowDto> Rows,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named sketch check, its level, and every element the collection
    /// could not describe.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

public sealed record ListBodiesCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>Show or hide ONE object by its published address: an assembly component or a solid body.</summary>
/// <remarks>INVARIANT: exactly one address, and the answer names the state READ BACK from the kernel — a
/// write is not an observation (<c>VisibilityVerdict</c>). LIMIT: visibility only; the object is neither
/// deleted nor excluded from calculation, so volumes and masses stay what they were.
/// DOC: <c>imodelobject_hidden.html</c>, <c>ibody7_hidden.html</c>, <c>imodelobject_update.html</c>.
/// History: docs/decisions/adapter-core.md#object-visibility</remarks>
public sealed record SetVisibilityCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Reference to the instance from <c>kompas_list_components</c> (nested ones included).</summary>
    public string? ComponentRef { get; init; }

    /// <summary>Reference to the body from <c>kompas_list_bodies</c>.</summary>
    public string? BodyRef { get; init; }

    /// <summary>What the caller wants: TRUE — the object is shown, FALSE — hidden.</summary>
    public required bool Visible { get; init; }
}

/// <summary>Result of a visibility write: the state before and after, both READ from the kernel.</summary>
public sealed record SetVisibilityResultDto
{
    /// <summary>What was addressed: <c>component</c> or <c>body</c>.</summary>
    public required string Target { get; init; }

    /// <summary>The address the call used, echoed so the answer names the object it measured.</summary>
    public required string TargetRef { get; init; }

    /// <summary>What the caller asked for.</summary>
    public required bool RequestedVisible { get; init; }

    /// <summary>The flag before the write; null — not read.</summary>
    public bool? HiddenBefore { get; init; }

    /// <summary>The flag after the write, read back; null — not read.</summary>
    public bool? HiddenAfter { get; init; }

    /// <summary>The observation as a word: <c>hidden</c>, <c>visible</c> or <c>not_read</c>
    /// (<c>VisibilityVerdict</c>).</summary>
    public required string ObservedState { get; init; }

    /// <summary>The kernel's own «документ изменён с момента сохранения» flag before and after the write,
    /// read through <c>IKompasDocument.Changed</c>; null — not read.</summary>
    public bool? DocumentChangedBefore { get; init; }

    public bool? DocumentChangedAfter { get; init; }

    public required VerificationDto Verification { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>The colour and optical properties of one object, as the kernel reports them now.</summary>
/// <remarks>INVARIANT: an unread field is null, never zero and never the previous value. DOC:
/// <c>icolorparam7_color.html</c> (long), <c>icolorparam7_usecolor.html</c> (<c>UseColor</c>), the six
/// members «от 0 до 1» (<c>icolorparam7_ambient.html</c> … <c>icolorparam7_emission.html</c>).
/// LIMIT: the byte order inside <c>Color</c> is not named by the help, so the number is passed through
/// as the kernel's own value and never interpreted as RGB. History:
/// docs/decisions/adapter-core.md#model-color</remarks>
public sealed record ColorStateDto
{
    public int? Color { get; init; }

    /// <summary>The documented word of the <c>UseColor</c> value: <c>own</c>, <c>owner</c>,
    /// <c>source</c>, <c>layer</c> or <c>unknown</c>.</summary>
    public string? UseColor { get; init; }

    /// <summary>The same value as the number the enumeration defines, so a client can compare it with
    /// the property itself.</summary>
    public int? UseColorValue { get; init; }

    public double? Ambient { get; init; }

    public double? Diffuse { get; init; }

    public double? Specularity { get; init; }

    public double? Shininess { get; init; }

    public double? Transparency { get; init; }

    public double? Emission { get; init; }
}

/// <summary>Read the colour and optics of one object: exactly one address or none (the document itself).</summary>
/// <remarks>DOC: <c>ikompasdocument3d_toppart.html</c> — «TopPart - Верхний компонент (сам документ)»;
/// <c>icolorparam7.html</c> note 1 — the interface is additional for <c>IModelObject</c>,
/// <c>IBody7</c>, <c>IEmbodiment</c>. History: docs/decisions/adapter-core.md#model-color</remarks>
public sealed record GetColorCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Reference to an instance from <c>kompas_list_components</c>; mutually exclusive with
    /// <c>body_ref</c>.</summary>
    public string? ComponentRef { get; init; }

    /// <summary>Reference to a body from <c>kompas_list_bodies</c>; mutually exclusive with
    /// <c>component_ref</c>.</summary>
    public string? BodyRef { get; init; }
}

public sealed record GetColorResultDto
{
    /// <summary><c>part</c>, <c>component</c> or <c>body</c>.</summary>
    public required string Target { get; init; }

    /// <summary>The address the call used: the reference, or the document's own top component.</summary>
    public required string TargetRef { get; init; }

    public required ColorStateDto State { get; init; }

    public required VerificationDto Verification { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>Write colour and optics of one object. Only the fields that arrive are written; the rest of
/// the object's properties are left exactly as they were.</summary>
/// <remarks>INVARIANT: a value outside the documented 0…1 is refused BEFORE the write.
/// LIMIT: <c>UseColor</c> is read-only here — MEASURED that the mode is derived from the object's state
/// (the top component always reads <c>unknown</c>, a body reads <c>own</c> after its colour was written),
/// so writing it would publish a mode the kernel does not keep.
/// DOC: <c>icolorparam7_ambient.html</c> «(от 0 до 1)», <c>icolorparam7_usecolor.html</c> (the mode's own
/// table). History: docs/decisions/adapter-core.md#model-color</remarks>
public sealed record SetColorCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    public string? ComponentRef { get; init; }

    public string? BodyRef { get; init; }

    /// <summary>The kernel's own value, passed through unchanged (see <see cref="ColorStateDto"/>).</summary>
    public int? Color { get; init; }

    public double? Ambient { get; init; }

    public double? Diffuse { get; init; }

    public double? Specularity { get; init; }

    public double? Shininess { get; init; }

    public double? Transparency { get; init; }

    public double? Emission { get; init; }
}

/// <summary>What a colour write measured: the state before, the state read back after, which fields
/// moved, and the kernel's own «документ изменён» flag.</summary>
public sealed record SetColorResultDto
{
    public required string Target { get; init; }

    public required string TargetRef { get; init; }

    public required ColorStateDto Before { get; init; }

    public required ColorStateDto After { get; init; }

    /// <summary>The names of the properties this call wrote.</summary>
    public required IReadOnlyList<string> WrittenFields { get; init; }

    /// <summary>The names of the properties whose value actually moved.</summary>
    public required IReadOnlyList<string> ChangedFields { get; init; }

    public bool? DocumentChangedBefore { get; init; }

    public bool? DocumentChangedAfter { get; init; }

    public required VerificationDto Verification { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>Copy geometry from another part's saved file into this document.</summary>
public sealed record CopyGeometryCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Absolute path to the source part inside an allowed root (checked by the Host).</summary>
    public required string SourcePath { get; init; }

    /// <summary>What to copy: <c>body</c> (the first body of the source collection) or
    /// <c>plane_xoy</c>. Only these two were measured as addressable.</summary>
    public string ObjectKind { get; init; } = "body";

    /// <summary>Write <c>WatchForSourceChange</c> after the copy is created.</summary>
    public bool WatchForSourceChange { get; init; } = true;
}

public sealed record CopyGeometryResult(
    int CopyIndex,
    string SourcePath,
    string ObjectKind,
    int BodiesBefore,
    int BodiesAfter,
    double? VolumeBeforeMm3,
    double? VolumeAfterMm3,
    VerificationDto Verification);

public sealed record ListCopiesGeometryCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>One copy operation. <c>Index</c> is the position the mutation commands accept.</summary>
public sealed record CopiesGeometryRowDto
{
    public required int Index { get; init; }

    /// <summary>The source file the operation records; read-only in the product.</summary>
    public string? SourcePath { get; init; }

    public bool? WatchForSourceChange { get; init; }

    public bool? ContextObjects { get; init; }

    public bool? MirrorCopy { get; init; }

    public bool? ByCollectionGeometry { get; init; }
}

public sealed record ListCopiesGeometryResult(
    IReadOnlyList<CopiesGeometryRowDto> Rows,
    string Route,
    IReadOnlyList<string> Notes)
{
    /// <summary>What the answer read: the named copies check, its level, and every copy the read
    /// could not describe.
    /// History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }
}

public sealed record SynchroniseCopyCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Number from <c>kompas_list_copies_geometry</c>.</summary>
    public int CopyIndex { get; init; }
}

public sealed record SynchroniseCopyResult(
    int CopyIndex,
    string? SourcePath,
    bool SynhroniseReturned,
    int BodiesBefore,
    int BodiesAfter,
    double? VolumeBeforeMm3,
    double? VolumeAfterMm3,
    VerificationDto Verification);

public sealed record MeasureCommand
{
    public required string TargetRef { get; init; }

    public required IReadOnlyList<MeasurableProperty> Properties { get; init; }

    /// <summary>Density in kg/m³, supplied by the caller. Server never guesses it.</summary>
    public double? DensityKgPerM3 { get; init; }

    /// <summary>Unit selector for <see cref="MeasurableProperty.Inertia"/>. Ignored when inertia is not
    /// requested. The unit of the returned moments is an ARGUMENT of the kernel call, not a constant.</summary>
    public InertiaUnits InertiaUnits { get; init; } = InertiaUnits.MmKg;
}

public sealed record ResolveSelectionCommand
{
    /// <summary>Document whose bodies are searched. Optional when <see cref="BodyRef"/> is given: a
    /// reference already names its document.</summary>
    public string? DocumentId { get; init; }

    /// <summary>Body to search (<c>kompas_list_bodies</c>). Optional by the ONE-BODY rule: without it the
    /// document's bodies are read, and exactly one is used.</summary>
    /// <remarks>INVARIANT: with no body_ref and no document_id there is nothing to search, and that is a
    /// refusal naming the missing field, never "the only open document".
    /// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
    public string? BodyRef { get; init; }

    /// <summary><c>face</c> (the default) or <c>edge</c>. The two use different vocabularies and a field
    /// outside the chosen one is refused.</summary>
    public string? Element { get; init; }

    /// <summary>Face predicate. Required for <c>element=face</c>; refused for <c>element=edge</c>.</summary>
    public SelectionPredicateDto? Predicate { get; init; }

    /// <summary>Edge vocabulary, the SAME dictionary as <c>kompas_read_topology</c>
    /// (<see cref="ReadTopologyCommand.CurveTypes"/>).</summary>
    public IReadOnlyList<string>? CurveTypes { get; init; }

    /// <summary>Edge vocabulary, the same meaning as <see cref="ReadTopologyCommand.RegionMm"/>.</summary>
    public BoundingBoxDto? RegionMm { get; init; }

    /// <summary>Edge vocabulary, the same meaning as <see cref="ReadTopologyCommand.RadiusRangeMm"/>.</summary>
    public IReadOnlyList<double>? RadiusRangeMm { get; init; }

    public bool RequireUnique { get; init; } = true;

    public int Limit { get; init; } = 100;
}

/// <summary>What a selection that matched nothing actually read — the numbers behind <c>NO_MATCH</c>.</summary>
/// <remarks>INVARIANT: "nothing matched" is a statement about the MODEL, so it says how much was read, which
/// kinds it held, which ranges were observed and how many elements were left out because their numbers were
/// not read. The same <c>notes</c> the read answers with travel here verbatim.
/// History: docs/decisions/adapter-core.md#semantic-selection</remarks>
public sealed record SelectionPresentDto
{
    /// <summary>Faces the body answered.</summary>
    public required int FaceCount { get; init; }

    /// <summary>Edges the read took by identity, each one once.</summary>
    public required int EdgeCount { get; init; }

    /// <summary>Surface kinds the READ rows held and how many of each.</summary>
    public required IReadOnlyDictionary<string, int> FacesBySurfaceType { get; init; }

    /// <summary>Curve kinds the READ rows held and how many of each.</summary>
    public required IReadOnlyDictionary<string, int> EdgesByCurveType { get; init; }

    /// <summary>Observed area range over the rows, mm², or null when no row carried a read area.</summary>
    public IReadOnlyList<double>? AreaRangeMm2 { get; init; }

    /// <summary>Observed radius range over the rows, mm, or null when no row carried a read radius.</summary>
    public IReadOnlyList<double>? RadiusRangeMm { get; init; }

    /// <summary>Elements each test dropped — the numbers the reading notes are worded from.</summary>
    public required SelectionDroppedDto Dropped { get; init; }

    public required IReadOnlyList<string> Notes { get; init; }
}

/// <summary>Counts of elements a selection dropped, cause by cause.</summary>
/// <remarks>INVARIANT: "not read" and "read and outside the request" are separate numbers — the first can be
/// re-asked for, the second cannot. History: docs/decisions/adapter-core.md#semantic-selection</remarks>
public sealed record SelectionDroppedDto
{
    public required int FacesUnread { get; init; }

    public required int FacesBySurfaceType { get; init; }

    public required int FacesWithoutRadius { get; init; }

    public required int FacesRadiusOutOfRange { get; init; }

    public required int EdgesByCurveType { get; init; }

    public required int EdgesOutsideRegion { get; init; }

    public required int EdgesWithoutPoints { get; init; }

    public required int EdgesWithoutRadius { get; init; }

    public required int EdgesRadiusOutOfRange { get; init; }
}

public sealed record ReadTopologyCommand
{
    /// <summary>Document to read. Optional when <see cref="BodyRef"/> or <see cref="ComponentRef"/> is
    /// given: the reference names its document, and a named id that disagrees is refused.</summary>
    public string? DocumentId { get; init; }

    /// <summary>Body of THIS document (<c>kompas_list_bodies</c>). Exactly one of this and
    /// <see cref="ComponentRef"/>. Coordinates in the rows are the body's own — for a part, model coordinates.</summary>
    public string? BodyRef { get; init; }

    /// <summary>Assembly component whose FIRST body is read: <c>ksPart.BodyCollection()</c> of the component,
    /// the same documented route the component list uses for its body and face counts.</summary>
    /// <remarks>WHY IT EXISTS: a component edge is the only trajectory <c>kompas_pattern_path</c> accepts
    /// (measured), and a component body has no <c>body:</c> reference, so the edges of a component are
    /// unreachable without this field. INVARIANT: the rows of a component are in the COMPONENT'S LOCAL frame —
    /// the placement is not applied to them — and that is what the answer says.
    /// History: docs/decisions/assembly-ext.md#path-pattern</remarks>
    public string? ComponentRef { get; init; }

    /// <summary>faces | edges | both</summary>
    public required string Include { get; init; }

    /// <summary>How much of each row to publish: <c>full</c> (the default) or <c>brief</c> — the
    /// address and what identifies the element, with the measured numbers not read at all.</summary>
    /// <remarks>WHY IT EXISTS: a full topology read of one body in the self-build profile cost ~31 000
    /// characters per call and the client needed a handful of edges out of ~96 rows. The brief row keeps
    /// the address and the identity (`edge_ref`/`curve_type`/`vertices_mm` for an edge,
    /// `face_ref`/`surface_type` for a face) and drops the numbers a narrowing query does not read.
    /// History: docs/decisions/adapter-core.md#topology-filter</remarks>
    public string? Detail { get; init; }

    /// <summary>Keep only edges whose curve is one of these: <c>line</c>, <c>arc</c>, <c>circle</c>,
    /// <c>other</c>. Not accepted together with a faces-only read.</summary>
    public IReadOnlyList<string>? CurveTypes { get; init; }

    /// <summary>Keep only faces whose surface is one of these: <c>plane</c>, <c>cylinder</c>,
    /// <c>cone</c>, <c>sphere</c>, <c>torus</c>, <c>other</c>. Not accepted together with an
    /// edges-only read.</summary>
    public IReadOnlyList<string>? SurfaceTypes { get; init; }

    /// <summary>Keep only elements lying INSIDE this box (mm, model frame): an edge when BOTH of its
    /// endpoints are inside. Edges with unread endpoints cannot be proven inside and are left out, and
    /// the answer says how many.</summary>
    /// <remarks>LIMIT: applies to edges only — the body read has no documented per-face point or box, and
    /// a face whose position is not measured cannot be proven to lie inside an area.</remarks>
    public BoundingBoxDto? RegionMm { get; init; }

    /// <summary>Keep only elements whose RADIUS is in <c>[min, max]</c> (mm): a circular or arc edge, a
    /// cylindrical face. An element whose radius was not read is left out, not guessed.</summary>
    public IReadOnlyList<double>? RadiusRangeMm { get; init; }

    /// <summary>Largest number of ROWS of each kind to publish. The answer names how many matched before
    /// the cut and whether it cut anything, so a short answer never reads as a short model.</summary>
    public int? Limit { get; init; }
}

public sealed record CreateSketchCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Support as a plane: <c>base</c>+<c>offset_mm</c> or a <c>plane</c> reference. Exactly one
    /// of <see cref="Plane"/> and <see cref="FaceRef"/>.</summary>
    public PlaneRefDto? Plane { get; init; }

    /// <summary>Support as a flat FACE of the model — a <c>face:</c> reference from
    /// <c>kompas_read_topology</c>.</summary>
    /// <remarks>MEASURED: the kernel takes the face's own entity as the sketch plane, and that is the only
    /// measured way to stand a sketch on a face. History: docs/decisions/sheet-metal.md#cut-probe</remarks>
    public string? FaceRef { get; init; }

    public string? Name { get; init; }

    /// <summary>Revision the caller read. Enforced before any COM call, never advisory.</summary>
    public required long ExpectedRevision { get; init; }
}

public sealed record EditSketchCommand
{
    public required string SketchRef { get; init; }

    public required SketchEditMode Mode { get; init; }

    public required IReadOnlyList<SketchEntityDto> Entities { get; init; }

    /// <summary>Revision the caller read for the owning document.</summary>
    public required long ExpectedRevision { get; init; }
}

/// <summary>Request to change the support plane of an existing sketch (command <see
/// cref="WorkerCommands.SetSketchPlane"/>).</summary> <remarks>The shape of <see cref="Plane"/> is THE SAME as at
/// creation: <c>base</c>+<c>offset_mm</c> OR <c>reference</c>, exactly one at a time. A non-plane refusal happens
/// BEFORE COM and is named by a code. MEASURED: the core ACCEPTS a flat face as support — all six faces of a box rebind
/// the dependent body — and REJECTS an edge and a body (<c>SetPlane = False</c>). A <c>reference</c> not leading to a
/// plane is rejected by the KIND of the reference from the registry, without COM.
/// History: docs/decisions/contracts.md#sketch-plane-command</remarks>
public sealed record SetSketchPlaneCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Sketch reference minted by creation or by reading the feature.</summary>
    public required string SketchRef { get; init; }

    public required PlaneRefDto Plane { get; init; }

    /// <summary>Revision the caller read. Checked before touching COM.</summary>
    public required long ExpectedRevision { get; init; }
}

/// <summary>Support-change result: the support READ BACK through the documented <c>GetPlane()</c>, and the state of the
/// dependent body before and after — what distinguishes "accepted" from "applied".</summary> <remarks><b>The two halves
/// are named separately, and neither is passed off as the other.</b> Reading the support answers "was the support
/// written"; the bbox and volume of the dependent body answer "was the model rebuilt". MEASURED that on a support
/// change it is <c>sketch.Update()</c> that rebuilds, so <see cref="ApplyRoute"/> carries the route ACTUALLY invoked,
/// not the intent.</remarks>
public sealed record SetSketchPlaneResult(
    string SketchRef,
    string? SupportTypeBefore,
    string? SupportTypeAfter,
    string? SupportNameAfter,
    string? GabaritBefore,
    string? GabaritAfter,
    double? VolumeBefore,
    double? VolumeAfter,
    bool GeometryChanged,
    string ApplyRoute,
    IReadOnlyList<string> Diagnostics);

public sealed record FinishSketchCommand
{
    public required string SketchRef { get; init; }

    public bool RequireClosedProfile { get; init; } = true;
}

/// <summary>Extrusion (docs/05 SM-02). The SIDE is given by exactly one of <see cref="Direction"/> and
/// <see cref="MaterialToward"/>; the Host refuses "both" and "neither" before COM.</summary>
/// <remarks>WHY two fields for one thing. <c>direction</c> is KOMPAS's own word and it means OPPOSITE sides
/// for a cut and for a base/boss (v24 help), so a client that does not know the rule asks for the wrong
/// side and the kernel does not complain - it creates the feature and changes nothing. <c>material_toward</c>
/// names the side in part coordinates, which is what the caller knows; the server translates it by the same
/// documented rule it publishes the side with. <c>direction</c> stays for the one case the axis vocabulary
/// cannot express: <c>symmetric</c>. History: docs/decisions/adapter-core.md#material-toward-input</remarks>
public sealed record ExtrudeCommand
{
    public required string SketchRef { get; init; }

    public required ExtrudeOperation Operation { get; init; }

    /// <summary> Depth in mm. Mandatory for <see cref="ExtrudeEndCondition.Blind"/>, forbidden for <see
    /// cref="ExtrudeEndCondition.Through"/> — the Host rejects either mistake before COM, because through-all ignores
    /// the number entirely. </summary>
    public double? DepthMm { get; init; }

    public ExtrudeEndCondition EndCondition { get; init; } = ExtrudeEndCondition.Blind;

    /// <summary>KOMPAS's own side word. Optional since <see cref="MaterialToward"/> exists: exactly one of the
    /// two must be set. <c>symmetric</c> is expressible ONLY here.</summary>
    public ExtrudeDirection? Direction { get; init; }

    /// <summary>The side material is removed from (cut) or added to (base/boss), in PART coordinates:
    /// <c>+x</c>, <c>-x</c>, <c>+y</c>, <c>-y</c>, <c>+z</c> or <c>-z</c>. The server resolves it to
    /// positive/negative against the sketch normal; a requested axis that is not the normal is refused before
    /// the feature is created, because the word would be a guess. Optional — exactly one of this and
    /// <see cref="Direction"/> must be set.
    /// History: docs/decisions/adapter-core.md#material-toward-input</summary>
    public string? MaterialToward { get; init; }

    public string? TargetBodyRef { get; init; }

    /// <summary>Analytic expectation of the MATERIAL this feature moves, in mm³: positive means material
    /// added by base/boss and material removed by cut, so the sign is part of the quantity. Declared
    /// SEPARATELY from the server's own prism (profile area × depth), which is only an upper bound of that
    /// figure. A declared expectation that did not hold is a failed check, never a refusal.</summary>
    /// <remarks>History: docs/decisions/adapter-core.md#volume-bound</remarks>
    public double? ExpectedVolumeDeltaMm3 { get; init; }

    /// <summary>Revision the caller read; mismatch is REVISION_CONFLICT before anything is created.</summary>
    public required long ExpectedRevision { get; init; }
}

/// <summary>One variable-radius point of a fillet: position along the edge and radius there.</summary>
/// <remarks>INVARIANT: 0% is the edge's first vertex (<c>ksEdgeDefinition.GetVertex(true)</c>, the first
/// entry of <c>vertices_mm</c> in topology); 100% is the second. The measured law between points is linear
/// for the straight edge, with the endpoints anchored to their vertices. History:
/// docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
public sealed record FilletVariableRadiusPoint
{
    /// <summary>Position along the edge, percent: 0 is the first vertex, 100 the second.</summary>
    public required double PositionPercent { get; init; }

    /// <summary>Radius at this point, mm. Must be positive.</summary>
    public required double RadiusMm { get; init; }
}

/// <summary>Fillet of selected edges (docs/03 G04, docs/05 SM-09).</summary>
public sealed record FilletCommand
{
    /// <summary>Explicit <c>edge:</c> references obtained from kompas_read_topology. Collection position numbers are
    /// not accepted: docs/05 §6.5 forbids using indices as persistent identifiers.</summary>
    public required IReadOnlyList<string> EdgeRefs { get; init; }

    /// <summary>Constant radius, mm. Exactly one of this and <see cref="VariableRadius"/> is supplied.</summary>
    public double? RadiusMm { get; init; }

    /// <summary>Variable-radius points. Exactly one straight edge is supported; the points are read back
    /// from the feature and their radii are measured on the new face. History:
    /// docs/decisions/part-ops.md#fillet-ext-implemented</summary>
    public IReadOnlyList<FilletVariableRadiusPoint>? VariableRadius { get; init; }

    /// <summary>Analytic expectation of the volume change, when derivable by the caller (e.g. 4·(1−π/4)·r²·h for four
    /// parallel edges). The server checks the measurement against it and does not report geometry_checked without a
    /// match. Without it, only the radius read-back confirms the edit, and the result is honestly marked as unproven
    /// geometry.</summary>
    public double? ExpectedVolumeDeltaMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Full fillet (SM-10): two side face groups and one central face group, one face each.</summary>
/// <remarks>ROUTE: <c>IModelContainer.FullFillets.Add()</c> → <c>IFullFillet</c> → side/center face groups →
/// <c>Update()</c> → rebuild. Radius is not an input: it follows from the geometry. Groups of several faces and
/// <c>Tangent</c> are excluded until measured separately (measured attempts gave Update=false or an effect equal to
/// Tangent=false). History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
public sealed record FullFilletCommand
{
    public required string DocumentId { get; init; }

    public required IReadOnlyList<string> Side1FaceRefs { get; init; }

    public required IReadOnlyList<string> Side2FaceRefs { get; init; }

    public required IReadOnlyList<string> CenterFaceRefs { get; init; }

    public required long ExpectedRevision { get; init; }
}

public sealed record RebuildCommand
{
    public required string DocumentId { get; init; }
}

/// <summary>Chamfer by explicit edges (docs/05 SM-11). The mode is stated explicitly: two legs are not enough for every
/// mode, and an angle is physically absent from the API5 definition.</summary>
public sealed record ChamferCommand
{
    /// <summary>Explicit <c>edge:</c> references from kompas_read_topology. Collection positions are not accepted:
    /// docs/05 §6.5 forbids using indices as persistent identifiers.</summary>
    public required IReadOnlyList<string> EdgeRefs { get; init; }

    /// <summary>two_distances (API5) or distance_angle (API7); see <see cref="ChamferMode"/>.</summary>
    public required ChamferMode Mode { get; init; }

    /// <summary>First leg, mm. Units MEASURED: the number is passed to the API as is and yields mm.</summary>
    public required double Distance1Mm { get; init; }

    /// <summary>Second leg, mm. Mandatory for two_distances, forbidden for distance_angle.</summary>
    public double? Distance2Mm { get; init; }

    /// <summary>Chamfer angle in DEGREES — MEASURED (Angle=30 with Distance1=2 removed 20·d·(d·tg 30°) as predicted;
    /// the radian hypothesis was rejected by the number). Mandatory for distance_angle, forbidden for
    /// two_distances.</summary>
    public double? AngleDeg { get; init; }

    /// <summary>Chamfer side: in API5 this is the <c>transfer</c> parameter, in API7 <c>IChamfer.Direction</c>.
    /// MEASURED (F.4, F.11): with unequal legs the value changes which leg lands on which face; the volume does not
    /// differ, so the distinguisher is the lateral face areas.</summary>
    public bool Direction { get; init; }

    /// <summary>Analytic expectation of the volume decrease. For N parallel straight edges of length L this is
    /// N·(d₁·d₂/2)·L; without it only the direction of change is confirmed.</summary>
    public double? ExpectedVolumeDeltaMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Native hole (docs/05 SM-07). The mode is stated explicitly because modes have different fields, and the
/// server MUST reject mismatches before touching COM rather than apply half.</summary> <remarks><para>The support face
/// is given by a <c>face:</c> reference, not "the top face of the body": <c>IChamfer.BaseObjects</c> and
/// <c>IHoleDisposal.BaseSurface</c> accept an object, and choosing it for the client would invent the support. Probe M
/// took the largest face by area, but that was a probe technique, not the contract.</para> <para>The position is an
/// optional coordinate pair ON the support face (MEASURED M.5: a Ø10 hole landed exactly at (25, 15)). Without it the
/// hole stays at the surface origin.</para></remarks>
public sealed record HoleCommand
{
    /// <summary>Explicit <c>face:</c> reference from kompas_read_topology: the surface the hole starts from.</summary>
    public required string FaceRef { get; init; }

    /// <summary>blind_flat (API7: ksDTValue + ksEFFlat), blind_sphere (ksEFSphere), through_counterbore
    /// (M.2), through_countersink (M.3), through_conic (ksHTConic + ksCNAngle).</summary>
    public required HoleMode Mode { get; init; }

    /// <summary>Hole diameter, mm: for counterbore and countersink this is the PILOT diameter, not the recess or the
    /// mouth.</summary>
    public required double DiameterMm { get; init; }

    /// <summary>Depth, mm. Only when mode=blind_flat; forbidden for through modes.</summary>
    public double? DepthMm { get; init; }

    /// <summary>Counterbore recess diameter, mm (counterbore, M.2). Must exceed the pilot diameter.</summary>
    public double? CounterboreDiameterMm { get; init; }

    /// <summary>Counterbore recess depth, mm (counterbore, M.2).</summary>
    public double? CounterboreDepthMm { get; init; }

    /// <summary>Countersink mouth diameter, mm (M.3). Must exceed the pilot diameter.</summary>
    public double? CountersinkDiameterMm { get; init; }

    /// <summary>Countersink angle in DEGREES, strictly between 0 and 180 (M.3: a table of three angles — 60, 90, 120).
    /// For the "diameter + angle" mode the depth is DERIVED: the object returns <c>(rM − rP)/tan(angle/2)</c>, where
    /// <c>rM</c> is the mouth radius and <c>rP</c> the pilot radius (MEASURED N.2: a series of mouths Ø14/16/18/20/24
    /// at pilot Ø10 and 90° gave h = 2/3/4/5/7).</summary>
    public double? CountersinkAngleDeg { get; init; }

    /// <summary>Hole centre offset along the support face X, mm. Together with <see cref="OffsetYMm"/>.</summary>
    public double? OffsetXMm { get; init; }

    /// <summary>Hole centre offset along the support face Y, mm.</summary>
    public double? OffsetYMm { get; init; }

    /// <summary>Cone apex angle in DEGREES for mode=through_conic, strictly between 0 and 180: the FULL
    /// angle at the apex, not the half one.</summary>
    /// <remarks>MEASURED: a written 30° removed exactly the frustum of a cone whose half-angle is 15°,
    /// with the top diameter the object derives from it; the diameter-driven <c>ksCNDiameter</c> reads the
    /// angle back as 0 and builds a cylinder.
    /// History: docs/decisions/adapter-features.md#hole-extended-modes</remarks>
    public double? ConicAngleDeg { get; init; }

    /// <summary>Analytic expectation of the volume decrease, when derivable by the caller: <c>π·r²·h</c> (blind),
    /// <c>π·r²·h + π/4·(D²−d²)·h_recess</c> (counterbore), <c>π·r²·h + π·h_actual/3·(rM² + rP·rM − 2·rP²)</c>
    /// (countersink, where <c>h_actual</c> is the depth the object returned, not the requested one). Without it, only
    /// the parameter read-back confirms the edit, and the result is honestly marked as unproven geometry.</summary>
    public double? ExpectedVolumeDeltaMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Rotation (docs/05 SM-03). The operation kind is stated explicitly and in advance: the factory kind
/// (<c>Rotateds.Add(27/28/29)</c>) declares which <c>OperationResult</c> values are admissible for it. MEASURED on one
/// geometry: <c>ksOperationUnion</c> fuses (bodies 1→1), <c>ksOperationNewBody</c> makes a second body (1→2).
/// History: docs/decisions/contracts.md#rotation-operation-result</summary>

/// <remarks>The axis is mandatory and is built in the SAME part. MEASURED: a rotation written without an axis is not
/// built at all — <c>Update()</c> returns False and 0 bodies remain. The axis is given by two points in MODEL
/// coordinates, built by the server as <c>o3d_axis2Points</c>, because <c>IRotated.Axis</c> accepts a model object, not
/// a sketch line, and a foreign axis is not substituted. The angle is in DEGREES and equals the built one up to a full
/// turn: <c>Angle[true]</c> carries the requested angle directly (90→90°, 180→180°, 360→360°); refusal starts only
/// above 360. Thin wall was not tested. History: docs/decisions/contracts.md#rotation-angle-limit</remarks>
public sealed record RotatedCommand
{
    /// <summary>Profile sketch: an explicit <c>sketch:</c> reference from kompas_create_sketch /
    /// kompas_get_feature.</summary>
    public required string SketchRef { get; init; }

    /// <summary>Operation kind. The factory call itself decides the action, not OperationResult.</summary>
    public required RotationOperation Operation { get; init; }

    /// <summary>Angle in DEGREES, strictly greater than 0 and not more than 360. A full turn (360) is built with one
    /// call: MEASURED that the write yields a full cylinder (at r=20, h=40), confirmed by a blind read of the saved
    /// <c>.m3d</c>. A value above 360 is rejected before mutating: a sector cannot exceed a full turn.
    /// History: docs/decisions/contracts.md#rotation-angle-limit</summary>
    public required double AngleDeg { get; init; }

    /// <summary>First axis point in model coordinates, mm.</summary>
    public required IReadOnlyList<double> AxisPoint1Mm { get; init; }

    /// <summary>Second axis point in model coordinates, mm. Must differ from the first. MEASURED: the
    /// order of the two points is the address of the axis LINE and does not steer the sweep — at 90° the
    /// swapped pair gave the same volume and the same box of the new body (v24 and v25); the side is set
    /// by <see cref="Direction"/>.</summary>
    public required IReadOnlyList<double> AxisPoint2Mm { get; init; }

    /// <summary>Direction. <see cref="RotationDirection.Reverse"/> is rejected before mutating: MEASURED (R.26.sector)
    /// that this value builds nothing.</summary>
    public RotationDirection Direction { get; init; } = RotationDirection.Normal;

    /// <summary>Target body for boss and cut — an explicit <c>body:</c> reference. Mandatory for boss and cut: gluing
    /// and cutting "in general" means choosing the body for the client, and a multi-body part does not forgive such a
    /// choice. Forbidden for base.</summary>
    public string? TargetBodyRef { get; init; }

    /// <summary>Thin wall, mm. Not set — the body is solid, and this is the MEASURED route setting:
    /// <c>IThinParameters.Thin = false</c> (R.24/R.25). Thin wall was not tested by any run, so if it is set the server
    /// refuses CAPABILITY_UNAVAILABLE rather than write a number that was not measured.</summary>
    public double? ThinWallMm { get; init; }

    /// <summary>Analytic expectation of the volume AFTER the operation, when derivable by the caller. Without it, only
    /// the parameter read-back confirms the edit, and the result is honestly marked as unproven geometry.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Grid pattern (docs/05 SM-18).</summary> <remarks>The axis is
/// given by two MODEL points, not a reference: <c>ILinearPattern.Axis1/Axis2</c> accept <c>IModelObject</c>, and the
/// server builds the axis itself as <c>o3d_axis2Points</c> in the SAME part — an axis reference could drag one in from
/// a foreign part. MEASURED: <c>ILinearPattern.Vector1/Vector2</c> declare getters only in <c>kAPI7.tlb</c>, absent AT
/// ALL in <c>Interop.KompasAPI7.dll</c>, so direction is set by an axis, not a vector. The second direction
/// is optional: without <see cref="Axis2Point1Mm"/> and <see cref="Count2"/> this is a single-row pattern, <c>Count2 =
/// 1</c>. History: docs/decisions/contracts.md#pattern-grid-axis</remarks>
public sealed record PatternGridCommand
{
    public required string DocumentId { get; init; }

    /// <summary>What is copied: operations, bodies or components. The factory numeric type decides, not a flag.</summary>
    /// <remarks><c>components</c> is the assembly mode: <c>o3d_meshPartArray=39</c>, sources are
    /// <c>component:</c> references and the document must be an assembly.</remarks>
    public required PatternCopyKind CopyKind { get; init; }

    /// <summary>Pattern source objects: <c>feature:</c> references (operations), <c>body:</c> references (bodies) or
    /// <c>component:</c> references (components; assembly only). An empty list is rejected before COM: a pattern
    /// without sources is not built.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>First axis point of the first direction, model coordinates, mm.</summary>
    public required IReadOnlyList<double> Axis1Point1Mm { get; init; }

    /// <summary>Second axis point of the first direction, model coordinates, mm.</summary>
    public required IReadOnlyList<double> Axis1Point2Mm { get; init; }

    /// <summary>Step along the first direction, mm.</summary>
    public required double Step1Mm { get; init; }

    /// <summary>Instance count along the first direction, including the source. Greater than 1.</summary>
    public required int Count1 { get; init; }

    /// <summary>Tilt angle of the first grid axis, DEGREES. Not set — the model value stays as is (0), i.e. the axis is
    /// taken as built.</summary> <remarks>The type was MADE OPTIONAL BY MEASUREMENT, not for looks: while the field was
    /// mandatory "not set" was inexpressible and the adapter ALWAYS wrote zero, which for the second axis broke the
    /// grid (a rectangular grid degenerated into a line). The tool schema already declared both angles optional
    /// (Sch.Nullable), so the change does not alter the wire contract — only the behaviour when the field is omitted.
    /// History: docs/decisions/contracts.md#pattern-grid-angles</remarks>
    public double? Angle1Deg { get; init; }

    /// <summary>Copy direction along the first axis.</summary>
    public bool Direction1 { get; init; } = true;

    /// <summary>Interpretation of the step at the first-direction boundary (<c>BoundaryInstancesStepFactor1</c>).
    /// Default <c>false</c>.</summary>
    public bool BoundaryInstancesStepFactor1 { get; init; }

    /// <summary>First axis point of the second direction; not set — a single-row pattern.</summary>
    public IReadOnlyList<double>? Axis2Point1Mm { get; init; }

    /// <summary>Second axis point of the second direction.</summary>
    public IReadOnlyList<double>? Axis2Point2Mm { get; init; }

    /// <summary>Step along the second direction, mm. Effective only together with <see cref="Count2"/>.</summary>
    public double? Step2Mm { get; init; }

    /// <summary>Instance count along the second direction. Not set — the direction does not participate.</summary>
    public int? Count2 { get; init; }

    /// <summary>Angle BETWEEN grid directions, DEGREES. A rectangular grid is 90°; 0° aligns the second direction with
    /// the first. Not set — the model value stays as is (90°).</summary> <remarks>"Angle between directions", not "tilt
    /// of the second axis": MEASURED in one setup, at 0° copies continued the first axis, at 90° they stood along the
    /// second, and at 270° the model normalized the value to 180° and sent the second direction the opposite way. The
    /// second axis itself sets WHICH way the angle is laid out.
    /// History: docs/decisions/contracts.md#pattern-grid-angles</remarks>
    public double? Angle2Deg { get; init; }

    /// <summary>Copy direction along the second axis.</summary>
    public bool Direction2 { get; init; } = true;

    /// <summary>Interpretation of the step at the second-direction boundary.</summary>
    public bool BoundaryInstancesStepFactor2 { get; init; }

    /// <summary>Pattern building method, <c>ksLinearPatternBuildingTypeEnum</c> as a contract word: <c>save_all</c>
    /// (0), <c>save_along_perimeter</c> (1), <c>save_along_axially</c> (2), <c>chess_order_by_axis1</c> (3),
    /// <c>chess_order_by_axis2</c> (4). The numbers were read from <c>Interop.Kompas6Constants3D.dll</c>, not from the
    /// catalog.</summary>
    public string BuildingType { get; init; } = "save_all";

    /// <summary>Geometric copy (<c>IFeaturePattern.GeometryPattern</c>). Documented by SDK page
    /// <c>ifeaturepattern_geometrypattern.html</c>; route B4 is measured on <c>false</c>, so <c>true</c> is rejected
    /// before COM as an unmeasured mode.</summary>
    public bool GeometryPattern { get; init; }

    /// <summary>Analytic expectation of the document volume AFTER the operation, mm³.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    /// <summary>Analytic expectation of the body count AFTER the operation. For an operation pattern it equals the body
    /// count before, for a body pattern it grows. The comparison is exact: no tolerance is applied to countable
    /// quantities (the profile's tolerance_classes).</summary>
    public int? ExpectedBodyCount { get; init; }

    /// <summary>Radius of the cylindrical face by which the instance count is taken (mm). A Ø10 hole gives radius 5.
    /// Without it the per-name instance check is not performed, and this is honestly marked in
    /// <c>unverified_aspects</c> rather than passed off as a check.</summary>
    public double? ExpectedHoleRadiusMm { get; init; }

    /// <summary>Height of the cylindrical face, mm (plate thickness for a through hole).</summary>
    public double? ExpectedHoleHeightMm { get; init; }

    /// <summary>Analytic expectation of the hole-instance count. Exact match.</summary>
    public int? ExpectedHoleCount { get; init; }

    /// <summary>Analytic axis coordinates of each instance in model coordinates, mm. Volume does not distinguish four
    /// holes from three plus one superimposed — this set does.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? ExpectedHoleCentersMm { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Circular pattern (docs/05 SM-19).</summary> <remarks>DOC: the direction mapping is taken from SDK page
/// <c>icircularpattern_props.html</c>: <c>Count1</c>/<c>Step1</c> are the RADIAL direction, <c>Count2</c>/<c>Step2</c>
/// the CIRCULAR one («Количество экземпляров в КОЛЬЦЕВОМ направлении», «УГЛОВОЙ шаг (ГРАДУСЫ)»).
/// INVARIANT: a full turn is expressed by the pair (Count2, Step2), not a flag — <c>ICircularPattern</c> has no
/// separate "full turn" member; the semantics is <c>Step2 = 360 / Count2</c>.
/// History: docs/decisions/contracts.md#pattern-circular-mapping</remarks>
public sealed record PatternCircularCommand
{
    public required string DocumentId { get; init; }

    /// <summary>What is copied: operations, bodies or components (<c>o3d_circPartArray=38</c>, assembly only).</summary>
    public required PatternCopyKind CopyKind { get; init; }

    /// <summary>Pattern source objects: <c>feature:</c>, <c>body:</c> or <c>component:</c> references.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>First pattern axis point, model coordinates, mm.</summary>
    public required IReadOnlyList<double> AxisPoint1Mm { get; init; }

    /// <summary>Second pattern axis point, model coordinates, mm.</summary>
    public required IReadOnlyList<double> AxisPoint2Mm { get; init; }

    /// <summary>Instance count in the RADIAL direction (<c>Count1</c>). Not set — 1.</summary>
    public int Count1 { get; init; } = 1;

    /// <summary>Step in the RADIAL direction (<c>Step1</c>), mm. Effective when <c>Count1 &gt; 1</c>.</summary>
    public double Step1Mm { get; init; }

    /// <summary>Instance count in the CIRCULAR direction (<c>Count2</c>).</summary>
    public required int Count2 { get; init; }

    /// <summary>ANGULAR step in the CIRCULAR direction (<c>Step2</c>), DEGREES. The unit is named by the help page
    /// itself; the "degrees versus radians" discrepancy differs by a factor of 57.3 and is checked by a separate
    /// calibration probe.</summary>
    public required double Step2Deg { get; init; }

    /// <summary>Step along the axis (<c>StepByAxis</c>), mm.</summary>
    public double StepByAxisMm { get; init; }

    /// <summary>Interpretation of the step at the radial-direction boundary.</summary>
    public bool BoundaryInstancesStepFactor1 { get; init; }

    /// <summary>Interpretation of the step at the circular-direction boundary.</summary>
    public bool BoundaryInstancesStepFactor2 { get; init; }

    /// <summary>Pattern build direction (<c>ReverseDirection</c>).</summary>
    public bool ReverseDirection { get; init; }

    /// <summary>Instance orientation (<c>SaveInitialOrientation</c>). The member exists ONLY on the circular
    /// pattern: <c>ILinearPattern</c> lacks it in both the help and the interop assembly, so it does not carry
    /// over between families. Not set - <see cref="DefaultSaveInitialOrientation"/> applies.</summary>
    /// <remarks>DOC: <c>icircularpattern_saveinitialorientation.html</c> - «TRUE - сохранять исходную
    /// ориентацию, FALSE - доворачивать до радиального направления»; the page names no default.
    /// INVARIANT: the effective default is FALSE, declared in ONE place - the constant below.
    /// The property is nullable so "the client omitted the field" stays expressible and reportable.
    /// History: docs/decisions/contracts.md#circular-orientation-default</remarks>
    public bool? SaveInitialOrientation { get; init; }

    /// <summary>Orientation written when the client omits the field: FALSE - instances turn to the radial
    /// direction, the usual meaning of a circular pattern for holes, slots and teeth.</summary>
    public const bool DefaultSaveInitialOrientation = false;

    /// <summary>The orientation actually written to the feature: the client's value, else the default.</summary>
    public bool EffectiveSaveInitialOrientation => SaveInitialOrientation ?? DefaultSaveInitialOrientation;

    /// <summary>True when the client omitted the field and the default was applied instead.</summary>
    public bool SaveInitialOrientationDefaulted => SaveInitialOrientation is null;

    /// <summary>Build method: <c>save_all</c> (0), <c>chess_order_by_axis1</c> (1), <c>chess_order_by_axis2</c>
    /// (2).</summary>
    public string BuildingType { get; init; } = "save_all";

    /// <summary>Geometric copy. <c>true</c> is rejected before COM as an unmeasured mode.</summary>
    public bool GeometryPattern { get; init; }

    public double? ExpectedVolumeMm3 { get; init; }

    public int? ExpectedBodyCount { get; init; }

    /// <summary>Radius of the cylindrical instance face, mm (Ø10 → 5). See PatternGridCommand.</summary>
    public double? ExpectedHoleRadiusMm { get; init; }

    /// <summary>Height of the cylindrical instance face, mm.</summary>
    public double? ExpectedHoleHeightMm { get; init; }

    /// <summary>Analytic expectation of the hole-instance count.</summary>
    public int? ExpectedHoleCount { get; init; }

    /// <summary>Analytic axis coordinates of the instances in model coordinates, mm.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? ExpectedHoleCentersMm { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Component array along a curve (profile <c>assembly-ext-v1</c>, ASM-13).</summary>
/// <remarks>ROUTE, measured: <c>FeaturePatterns.Add(o3d_curvePartArray=40)</c> → <c>QI(IPathPattern)</c> →
/// <c>Curves</c> → <c>AddInitialObjects</c> → <c>Count</c>/<c>ByStep</c>/<c>Step</c> → <c>Update()</c>.
/// MEASURED: the trajectory must be an EDGE of a component — a sketch and an element of
/// <c>EntityCollection(o3d_curveElement=111)</c> read back as <c>null</c> and build nothing.
/// INVARIANT: copies are NOT placed ON the curve; the proof compares offsets from the source.
/// LIMIT: exactly one curve; a chained trajectory was never measured.
/// History: docs/decisions/assembly-ext.md#path-pattern</remarks>
public sealed record PatternPathCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Copied components: <c>component:</c> references of TOP-LEVEL components, as in the grid mode.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>The trajectory: exactly one <c>edge:</c> reference. In an assembly the edge is read from a
    /// component by <c>kompas_read_topology</c> with <c>component_ref</c>.</summary>
    public required IReadOnlyList<string> CurveRefs { get; init; }

    /// <summary>Instance count INCLUDING the source. At least 2.</summary>
    public required int Count { get; init; }

    /// <summary>Step along the trajectory, mm. Mandatory when <see cref="ByStep"/> is true; ignored
    /// otherwise, where the model spreads the instances over the whole trajectory.</summary>
    public double? StepMm { get; init; }

    /// <summary><c>IPathPattern.ByStep</c>: true — instances by step, false — along the whole trajectory
    /// (the first and the last land on its ends). DOC: <c>ipathpattern_bystep.html</c>.</summary>
    public bool ByStep { get; init; } = true;

    /// <summary><c>IPathPattern.ReverseDirection</c>: the other way along the trajectory.
    /// DOC: <c>ipathpattern_reversedirection.html</c>.</summary>
    public bool ReverseDirection { get; init; }

    /// <summary><c>IPathPattern.SaveInitialOrientation</c>: true — copies keep the source orientation, false —
    /// they turn to the trajectory. DOC: <c>ipathpattern_saveinitialorientation.html</c>. Not set — true, the
    /// measured mode.</summary>
    public bool? SaveInitialOrientation { get; init; }

    /// <summary>Orientation written when the client omits the field.</summary>
    public const bool DefaultSaveInitialOrientation = true;

    /// <summary>The orientation actually written: the client's value, else the measured default.</summary>
    public bool EffectiveSaveInitialOrientation => SaveInitialOrientation ?? DefaultSaveInitialOrientation;

    public required long ExpectedRevision { get; init; }
}

/// <summary>Mirror pattern (docs/05 SM-23).</summary> <remarks>The plane is an explicit object, not the current window
/// selection: the reflection side is set by the plane itself, not by the order of the selection points. The YOZ normal
/// sign (pointing in −X) is recorded in the plane contract (<c>PlaneRefDto</c>), not hidden in reference resolution.
/// DOC: <c>copytype.html</c> publishes the type numbers — <c>o3d_mirrorOperation=48</c> («зеркальный массив»,
/// <c>IMirrorPattern</c>) and <c>o3d_mirrorAllOperation=49</c> («зеркально отразить все», the same
/// <c>IMirrorPattern</c>, additionally <c>IChooseBodies7</c>).
/// History: docs/decisions/contracts.md#pattern-mirror-route</remarks>
public sealed record PatternMirrorCommand
{
    public required string DocumentId { get; init; }

    public required PatternMirrorMode Mode { get; init; }

    /// <summary>Source objects. For <see cref="PatternMirrorMode.SelectedOperations"/> — <c>feature:</c> references and
    /// a non-empty list; for <see cref="PatternMirrorMode.AllBodies"/> — either empty ("all bodies") or explicit
    /// <c>body:</c> references.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>Symmetry plane in exactly ONE of the published forms.</summary>
    public required PatternMirrorPlaneDto Plane { get; init; }

    /// <summary>Keep the source objects (<c>SaveInitialObjects</c>). <c>true</c> adds a reflected copy, leaving the
    /// source; <c>false</c> replaces the source with it.</summary> <remarks>DOC: the scope is bounded by page
    /// <c>imirrorpattern_saveinitialobjects.html</c> (the property works ONLY for <c>o3d_mirrorAllOperation</c>).
    /// MEASURED: on <c>o3d_mirrorAllOperation</c> a write of <c>false</c> reads back as <c>false</c> and the bodies
    /// really are replaced; on <c>o3d_mirrorOperation</c> it reads back as <c>true</c> and the geometry does not change.
    /// So the parameter is accepted and its non-acceptance is a route note.
    /// History: docs/decisions/contracts.md#pattern-mirror-save-initial</remarks>
    public required bool SaveInitialObjects { get; init; }

    /// <summary>Body action type for <c>IChooseBodies7.ChooseBodiesType</c>: <c>new_body</c> (0), <c>automatic</c> (1),
    /// <c>manual</c> (2), <c>all_bodies</c> (3). Effective only on <see cref="PatternMirrorMode.AllBodies"/>.</summary>
    public string ChooseBodiesType { get; init; } = "all_bodies";

    public double? ExpectedVolumeMm3 { get; init; }

    public int? ExpectedBodyCount { get; init; }

    /// <summary>Radius of the cylindrical instance face, mm.</summary>
    public double? ExpectedHoleRadiusMm { get; init; }

    /// <summary>Height of the cylindrical instance face, mm.</summary>
    public double? ExpectedHoleHeightMm { get; init; }

    /// <summary>Analytic expectation of the hole-instance count.</summary>
    public int? ExpectedHoleCount { get; init; }

    /// <summary>Analytic axis coordinates of the instances in model coordinates, mm.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? ExpectedHoleCentersMm { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Symmetry plane of a mirror pattern: base + offset, a plane/face reference, or point + normal.</summary>
/// <remarks>INVARIANT: exactly one form — <see cref="PatternMirrorPlaneForm"/>. DOC:
/// <c>imirrorpattern_plane.html</c> (Plane is IModelObject), <c>ksmirrorcopydefinition_setplane.html</c>
/// (a plane entity), <c>ksapi_iplane3dbyoffset_setbaseplane.html</c> (a flat face may be the base).
/// History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
public sealed record PatternMirrorPlaneDto
{
    /// <summary>Standard base plane (<c>xy</c> | <c>xz</c> | <c>yz</c>), optionally with <see cref="OffsetMm"/>.</summary>
    public PlaneBase? Base { get; init; }

    /// <summary>Reference to a plane or a planar face, never together with <see cref="Base"/>.</summary>
    public string? PlaneRef { get; init; }

    /// <summary>Point of the plane in model coordinates, mm; requires <see cref="NormalMm"/>.</summary>
    public IReadOnlyList<double>? PointMm { get; init; }

    /// <summary>Non-zero plane normal in model coordinates; requires <see cref="PointMm"/>.</summary>
    public IReadOnlyList<double>? NormalMm { get; init; }

    /// <summary>Offset along the base plane normal, mm. Only meaningful together with <see cref="Base"/>.</summary>
    public double? OffsetMm { get; init; }
}

/// <summary>Shape verdict for the mirror plane, decided before any mutation.</summary>
public enum PatternMirrorPlaneFormVerdict
{
    /// <summary>Exactly one admissible form.</summary>
    Ok,

    /// <summary>No form was named.</summary>
    NoForm,

    /// <summary>Two or more forms were named at once.</summary>
    MoreThanOneForm,

    /// <summary><c>offset_mm</c> without <c>base</c> does not express a plane.</summary>
    OffsetWithoutBase,

    /// <summary><c>point_mm</c> without <c>normal_mm</c> does not express a plane.</summary>
    PointWithoutNormal,

    /// <summary><c>normal_mm</c> without <c>point_mm</c> does not express a plane.</summary>
    NormalWithoutPoint,

    /// <summary>An empty <c>plane_ref</c> is not a reference.</summary>
    EmptyReference,
}

/// <summary>The ONE shape rule of <see cref="PatternMirrorPlaneDto"/>.</summary>
/// <remarks>The rule is in one place and without COM; the server applies it before any mutation.
/// History: docs/decisions/contracts.md#pattern-mirror-plane</remarks>
public static class PatternMirrorPlaneForm
{
    /// <summary>The forms the tool accepts, in the wording of the refusal.</summary>
    public const string AllowedForms =
        "base (xy/xz/yz, при необходимости с offset_mm), plane_ref (plane: или face:) либо point_mm и normal_mm";

    public static PatternMirrorPlaneFormVerdict Validate(PatternMirrorPlaneDto plane)
    {
        if (plane.PlaneRef is { Length: 0 })
        {
            return PatternMirrorPlaneFormVerdict.EmptyReference;
        }

        if (plane.OffsetMm is not null && plane.Base is null)
        {
            return PatternMirrorPlaneFormVerdict.OffsetWithoutBase;
        }

        var hasPoint = plane.PointMm is not null;
        var hasNormal = plane.NormalMm is not null;
        if (hasPoint && !hasNormal)
        {
            return PatternMirrorPlaneFormVerdict.PointWithoutNormal;
        }

        if (!hasPoint && hasNormal)
        {
            return PatternMirrorPlaneFormVerdict.NormalWithoutPoint;
        }

        var forms = (plane.Base is not null ? 1 : 0)
            + (plane.PlaneRef is not null ? 1 : 0)
            + (hasPoint ? 1 : 0);
        return forms switch
        {
            0 => PatternMirrorPlaneFormVerdict.NoForm,
            > 1 => PatternMirrorPlaneFormVerdict.MoreThanOneForm,
            _ => PatternMirrorPlaneFormVerdict.Ok,
        };
    }
}

/// <summary>Limits of the point-driven pattern shared by the schema and the adapter.</summary>
public static class PatternPointLimits
{
    /// <summary>Upper bound on control points in one call.</summary>
    /// <remarks>LIMIT: each point is a separate COM call; larger sets were not measured. The refusal
    /// happens before the first point is created. History: docs/decisions/part-ops.md#points-implemented</remarks>
    public const int MaxDrivenPoints = 1000;
}

/// <summary>Array of part operations by points (profile <c>part-ops-v1</c>, SM-21).</summary>
/// <remarks>ROUTE: <c>IModelContainer.FeaturePatterns.Add(o3d_PointDrivenPattern=507)</c> →
/// <c>IPointDrivenPattern</c>; control points are either model points created in <c>IModelContainer.Points3D</c>
/// or one sketch with points. ORIENTATION is preserved: <c>ksOrientationSave</c> and
/// <c>SaveInitialOrientation=true</c>. LIMIT: only operations; bodies, components, auxiliary geometry,
/// projections and other point sources are not part of the tool.
/// History: docs/decisions/part-ops.md#points-implemented</remarks>
public sealed record PatternPointsCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Operations to copy: non-empty list of <c>feature:</c> references of the same document.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>Model coordinates of control points, mm. Exactly one of this field and
    /// <see cref="SketchRef"/> must be given.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? PointsMm { get; init; }

    /// <summary>Sketch with points whose points drive the pattern. Not combined with
    /// <see cref="PointsMm"/>.</summary>
    public string? SketchRef { get; init; }

    /// <summary>Analytic expectation of the document volume AFTER the operation, mm³.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    /// <summary>Analytic expectation of the body count AFTER the operation.</summary>
    public int? ExpectedBodyCount { get; init; }

    /// <summary>Radius of the cylindrical face by which hole instances are counted, mm.</summary>
    public double? ExpectedHoleRadiusMm { get; init; }

    /// <summary>Height of the cylindrical face, mm.</summary>
    public double? ExpectedHoleHeightMm { get; init; }

    /// <summary>Analytic expectation of the hole-instance count.</summary>
    public int? ExpectedHoleCount { get; init; }

    /// <summary>Analytic axis coordinates of each hole instance in model coordinates, mm.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? ExpectedHoleCentersMm { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Array of part operations by a table of coordinates (profile <c>part-ops-v1</c>, SM-18).</summary>
/// <remarks>ROUTE: <c>IModelContainer.FeaturePatterns.Add(o3d_TablePattern=522)</c> →
/// <c>ITablePattern.FileName</c> (<c>.txt</c>, ASCII/UTF-8, space separator, decimal point, <c>#</c>
/// comments), <c>PointsType=ksPParamCoord</c>, orientation saved → <c>Update()</c>. Every data row is an
/// instance (MEASURED); the source operation stays in the model. LIMIT: operations only; bodies,
/// components, auxiliary geometry, cylindrical/spherical coordinates, other file formats and orientation
/// by normal/object are not part of the tool. History: docs/decisions/part-ops.md#table-implemented</remarks>
public sealed record PatternTableCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Operations to copy: non-empty list of <c>feature:</c> references of the same document.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>Absolute path to the <c>.txt</c> table file: one <c>x y z</c> row per instance.</summary>
    public required string InputPath { get; init; }

    /// <summary>Analytic expectation of the document volume AFTER the operation, mm³.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    /// <summary>Analytic expectation of the body count AFTER the operation.</summary>
    public int? ExpectedBodyCount { get; init; }

    /// <summary>Radius of the cylindrical face by which hole instances are counted, mm.</summary>
    public double? ExpectedHoleRadiusMm { get; init; }

    /// <summary>Height of the cylindrical face, mm.</summary>
    public double? ExpectedHoleHeightMm { get; init; }

    /// <summary>Analytic expectation of the hole-instance count.</summary>
    public int? ExpectedHoleCount { get; init; }

    /// <summary>Analytic axis coordinates of each hole instance in model coordinates, mm.</summary>
    public IReadOnlyList<IReadOnlyList<double>>? ExpectedHoleCentersMm { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Array of assembly components by sample (profile <c>part-ops-v1</c>, SM-22).</summary>
/// <remarks>ROUTE: <c>IModelContainer.FeaturePatterns.Add(o3d_derivPartArray=41)</c> →
/// <c>IDerivedPattern.MasterPattern</c> (a measured component pattern: grid, circular or path) →
/// <c>AddInitialObjects</c> (top-level components) → <c>Update()</c>. The source components stay and
/// every other master exemplar yields a copy. LIMIT: assembly only; SourceExemplar/AllowNesting/
/// AllowDeleted are not written (the first was not applied when set; the last two are read only).
/// History: docs/decisions/part-ops.md#derived-implemented</remarks>
public sealed record PatternDerivedCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Top-level components to copy: non-empty list of <c>component:</c> references.</summary>
    public required IReadOnlyList<string> SourceRefs { get; init; }

    /// <summary>Feature reference of the master component pattern.</summary>
    public required string MasterPatternRef { get; init; }

    /// <summary>Whether instances are oriented by a sample exemplar. Omitted leaves the measured default false.</summary>
    public bool? OrientBySample { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Re-read the parameters of a pattern or mirror by a feature reference.</summary>
public sealed record PatternReadCommand
{
    public required string FeatureRef { get; init; }
}

/// <summary>New parameters of an EXISTING pattern feature, passed in the <c>pattern</c> field.</summary> <remarks>A
/// pattern has no depth, no radius, no sketch: its members belong to THREE API7 interfaces (<c>ILinearPattern</c>,
/// <c>ICircularPattern</c>, <c>IMirrorPattern</c>), and some names coincide only in appearance. A flat set of fields on
/// <see cref="UpdateFeatureCommand"/> would read as "all this applies to any pattern". Axes and plane are non-editable:
/// they accept <c>IModelObject</c>, and no run measured changing the support of an existing pattern. An edit must carry
/// ALL mode parameters that should remain — the only way to tell "exactly the requested thing changed" from "this too".
/// History: docs/decisions/contracts.md#pattern-edit-members</remarks>
public sealed record PatternEditDto
{
    /// <summary>Instance count along the first direction. For grid — axis 1, for circular — RADIAL.</summary>
    public int? Count1 { get; init; }

    /// <summary>Instance count along the second direction. For circular — CIRCULAR.</summary>
    public int? Count2 { get; init; }

    /// <summary>Step along the first direction, mm (for circular — the radial step).</summary>
    public double? Step1Mm { get; init; }

    /// <summary>Step along the second direction of a GRID pattern, mm. Not applicable to circular.</summary>
    public double? Step2Mm { get; init; }

    /// <summary>ANGULAR step of the circular direction of a circular pattern, DEGREES. Not applicable to
    /// grid.</summary>
    public double? Step2Deg { get; init; }

    /// <summary>Tilt angle of the first grid axis, DEGREES. Not applicable to circular.</summary>
    public double? Angle1Deg { get; init; }

    /// <summary>Tilt angle of the second grid axis, DEGREES. Not applicable to circular.</summary>
    public double? Angle2Deg { get; init; }

    /// <summary>Copy direction along the first axis. Not applicable to circular.</summary>
    public bool? Direction1 { get; init; }

    /// <summary>Copy direction along the second axis. Not applicable to circular.</summary>
    public bool? Direction2 { get; init; }

    /// <summary>Building method. The contract words are the same as at creation: for grid <c>save_all</c>,
    /// <c>save_along_perimeter</c>, <c>save_along_axially</c>, <c>chess_order_by_axis1</c>,
    /// <c>chess_order_by_axis2</c>; for circular <c>save_all</c>, <c>chess_order_by_axis1</c>,
    /// <c>chess_order_by_axis2</c>. An unknown word is rejected before mutating rather than substituted with a
    /// default.</summary>
    public string? BuildingType { get; init; }

    /// <summary>Step along the axis of a circular pattern, mm. Not applicable to grid.</summary>
    public double? StepByAxisMm { get; init; }

    /// <summary>Build direction of a circular pattern. Not applicable to grid.</summary>
    public bool? ReverseDirection { get; init; }

    /// <summary>Instance orientation of a circular pattern. Not applicable to grid or mirror.</summary>
    public bool? SaveInitialOrientation { get; init; }

    /// <summary>Keep the source objects of a mirror pattern. Not applicable to grid or circular.</summary>
    public bool? SaveInitialObjects { get; init; }

    /// <summary>Instances to exclude, each named by its two grid indices <c>[index1, index2]</c>.</summary>
    /// <remarks>DOC: <c>ifeaturepattern_instancedeletedindexes.html</c> declares the member WRITABLE («управления
    /// составом удалённых копий»). Nothing about writing it was measured — for a component pattern not at all — so
    /// the value is refused CAPABILITY_UNAVAILABLE before COM instead of being written as an unmeasured set.
    /// History: docs/decisions/assembly-ext.md#component-arrays</remarks>
    public IReadOnlyList<IReadOnlyList<int>>? InstanceDeletedIndexes { get; init; }

    /// <summary>Analytic expectation of the document volume AFTER the edit, mm³.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    /// <summary>Analytic expectation of the body count AFTER the edit. Exact comparison.</summary>
    public int? ExpectedBodyCount { get; init; }
}

/// <remarks><see cref="AngleDeg"/> is what lies in the model as the first slot of the pair <c>Angle[true]</c>, and it
/// equals the requested angle up to a full turn (MEASURED, confirmed by a blind file read).
/// History: docs/decisions/contracts.md#rotation-angle-limit</remarks>
public sealed record RotatedDto(
    string? OperationType,
    double? AngleDeg,
    string? Direction,
    string? AxisState,
    int? ProfileInputCount);


/// <remarks><see cref="CountersinkDepthMm"/> is what the OBJECT returned, not what was written: in the
/// "diameter + angle" mode the depth is derived, and writing 2/4/6 into it changes nothing (M.3). The
/// counterdrill mode exposes no depth member, so the same formula is applied to its two diameters.</remarks>
public sealed record HoleDto(
    string? HoleType,
    double? DiameterMm,
    string? DepthType,
    double? DepthMm,
    string? EndFaceType,
    double? CounterboreDiameterMm,
    double? CounterboreDepthMm,
    double? CountersinkDiameterMm,
    double? CountersinkAngleDeg,
    double? CountersinkDepthMm,
    double[]? CenterMm,
    string? EndFace = null,
    double? ConicAngleDeg = null,
    double? ConicDiameterMm = null);

/// <summary>One extrusion side, as returned by <c>GetSideParam</c>.</summary>
public sealed record FeatureSideDto(    bool Side,
    short EndConditionType,
    string EndCondition,
    double DepthMm,
    double DraftValue,
    bool DraftOutward);

/// <summary>Extrusion thin wall; <c>ReverseThicknessMm</c> is a member with a vendor typo in the getter.</summary>
public sealed record FeatureThinDto(
    bool Thin,
    short ThinType,
    double NormalThicknessMm,
    double ReverseThicknessMm);

/// <summary>Chamfer re-read from the model. Fields are null when the call did not provide them: "not read" and "zero"
/// are different answers, and they must not be mixed (the same standard as measure).</summary>
public sealed record ChamferDto(
    bool? Transfer,
    double? Distance1Mm,
    double? Distance2Mm,
    double? AngleDeg,
    string? BuildingType,
    bool? Direction,
    int? BaseObjectCount);

/// <summary>Fillet parameters. The radius is read from API7 (<c>IFillet.Radius1</c>): API5
/// <c>ksFilletDefinition.radius</c> is readable but NOT applied when written to an existing feature (MEASURED), so the
/// live model is authoritative; empty = "not read".</summary> <param name="BaseObjectReferences">Feature input
/// references — <c>IModelObject.Reference</c> of each <c>IFillet.BaseObjects</c> element. History:
/// docs/decisions/contracts.md#fillet-base-object-references</param> <param name="BaseObjectInputRefs">Registry
/// references to the feature's OWN inputs — <c>input:&lt;hex&gt;</c>, one per <c>IFillet.BaseObjects</c> element, in
/// the same order as <paramref name="BaseObjectReferences"/>; <c>null</c> — not read.</param>
public sealed record FilletDto(
    double? RadiusMm,
    double? Radius2Mm,
    bool? Tangent,
    string? BuildingType,
    int? BaseObjectCount,
    IReadOnlyList<int>? BaseObjectReferences = null,
    IReadOnlyList<string>? BaseObjectInputRefs = null,
    bool? VariableRadiusOn = null,
    string? VariableRadiusBuildingType = null,
    int? VariableRadiusCount = null,
    IReadOnlyList<FilletVariablePointDto>? VariableRadiusPoints = null);

/// <summary>One variable-radius point read from the feature or measured on the new face.</summary>
/// <remarks>Position is percent from the edge's first vertex (the first <c>vertices_mm</c> entry). The point
/// coordinates are returned where the edge can be evaluated; null means not read, never zero. The measured radius
/// is a geometric section fit, not the requested number. History:
/// docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
public sealed record FilletVariablePointDto(
    double PositionPercent,
    double RadiusMm,
    IReadOnlyList<double>? PointMm = null,
    double? MeasuredRadiusMm = null,
    double? MeasuredResidualMm = null);

/// <summary>Full-fillet parameters read from the feature and its new cylindrical face.</summary>
/// <remarks>Face groups are returned both as registry <c>face:</c> references and as raw
/// <c>IModelObject.Reference</c> numbers. The radius lives nowhere on <c>IFullFillet</c>; it is measured on the
/// cylindrical face adjacent to both side faces. History: docs/decisions/part-ops.md#fillet-ext-implemented</remarks>
public sealed record FullFilletDto(
    IReadOnlyList<string>? Side1FaceRefs,
    IReadOnlyList<string>? Side2FaceRefs,
    IReadOnlyList<string>? CenterFaceRefs,
    IReadOnlyList<int>? Side1FaceReferences,
    IReadOnlyList<int>? Side2FaceReferences,
    IReadOnlyList<int>? CenterFaceReferences,
    bool? Tangent,
    double? RadiusMm);

/// <summary>Parameters of a tube element read from the feature itself.</summary>
/// <remarks>Every field is nullable: an empty number means "not read", never zero. The route is
/// the typed twin of <c>IPipeElement</c>; the shipped interop declares no pipe type at all.
/// History: docs/decisions/part-ops.md#pipe-element</remarks>
public sealed record PipeDto(
    double? OuterDiameterMm,
    double? InnerDiameterMm,
    string? BuildingType,
    string? OperationResult,
    double? PathLengthMm);

/// <summary>Bodies a body/surface remover operation deletes, read from <c>DeletingObjects</c>.</summary>
/// <remarks>The set survives a rebuild and a save/reopen; an <c>IBody7</c> reference is the address
/// the list returns. History: docs/decisions/part-ops.md#remove-body</remarks>
public sealed record RemoveBodyDto(
    int? BodyCount,
    IReadOnlyList<int>? BodyReferences);

/// <summary>Support of a B3 feature, read FROM THE MODEL: a point, a unit normal, and — separately — the three
/// construction points the normal is derived from.</summary> <remarks>The three points are published deliberately: the
/// normal is a DERIVED quantity (a cross product), and a reader is entitled to see what it was derived from rather than
/// take it on faith. MEASURED: the read returns exactly the three construction points and the derived normal, and it
/// distinguishes different supports.
/// History: docs/decisions/contracts.md#support-plane-read</remarks>
public sealed record SupportPlaneDto(
    IReadOnlyList<double> PointMm,
    IReadOnlyList<double> NormalMm,
    IReadOnlyList<double> Point1Mm,
    IReadOnlyList<double> Point2Mm,
    IReadOnlyList<double> Point3Mm);

/// <summary>Parameters of a B3 feature (boolean, split, cut, reposition), read FROM THE MODEL.</summary> <remarks>Only
/// fields of its own family are filled; for other families they are <c>null</c>. An empty field means "not read", not
/// zero, and the reason goes into <see cref="UnreadableParameters"/>. Of the five reposition fields ONE is not
/// published — <see cref="RepositionAxisPointMm"/>: an axis point has no documented member and is not a placement
/// property, so it is always <c>null</c>. The other four are read by the documented parametric route
/// (<c>ksEulerCorners</c> + <c>LocalCSParameters</c>; <c>ksPDisplace</c> + <c>Parameters</c>).
/// History: docs/decisions/contracts.md#solid-feature-reposition-read</remarks>
public sealed record SolidFeatureDto(
    /// <summary>Boolean operation kind: <c>union</c>, <c>difference</c> or <c>intersect</c>.</summary>
    string? Operation = null,
    /// <summary>Whether the tool is kept as a separate body (<c>IBoolean.SaveCopyModifyObjects</c>).</summary>
    bool? KeepTools = null,
    /// <summary>Support of the split or cut: point, normal and three construction points.</summary>
    SupportPlaneDto? Plane = null,
    /// <summary>Which side remained in the cut (<c>ICut.Direction</c>): true — the normal side.</summary>
    bool? KeepSide = null,
    /// <summary>Kind of the reposition: <c>translate</c> or <c>rotate</c>. Read from the placement parameters: a unit
    /// read rotation with a read translation is a translation, a non-unit one is a rotation (see remarks).</summary>
    string? RepositionKind = null,
    /// <summary>Translation vector, mm. Read for a translation (<c>ksPDisplace</c> + <c>IPoint3DParamDisplace</c>); for
    /// a rotation <c>null</c> and named not applicable — the rotation contract does not accept a vector.</summary>
    IReadOnlyList<double>? RepositionVectorMm = null,
    /// <summary>Point on the rotation axis, mm. ALWAYS null: for a rotation it is not readable (no documented member,
    /// and it is not a placement property), for a translation it is not applicable (see remarks).</summary>
    IReadOnlyList<double>? RepositionAxisPointMm = null,
    /// <summary>Unit direction of the rotation axis — read for a rotation; <c>null</c> for a translation.</summary>
    IReadOnlyList<double>? RepositionAxisDirectionMm = null,
    /// <summary>Rotation angle in degrees — read for a rotation; <c>null</c> for a translation.</summary>
    double? RepositionAngleDeg = null,
    /// <summary>Names of unread parameters with the MEASURED reason. A non-empty list is not a read failure but its
    /// boundary: the other fields are filled.</summary>
    IReadOnlyList<string>? UnreadableParameters = null);

/// <summary>What the server read from the definition of an existing feature (docs/05 §7 kompas_get_feature).</summary>
public sealed record FeatureReadDto(
    ReferenceDto FeatureRef,
    string Family,
    string DefinitionInterface,
    string Name,
    int EntityTypeName,
    int UpdateStamp,
    bool IsValid,
    bool Excluded,
    bool IsRollBacked,
    int ObjectError,
    short? DirectionType,
    IReadOnlyList<FeatureSideDto> Sides,
    FeatureThinDto? Thin,
    string? OwnerFeatureName,
    ChamferDto? Chamfer,
    VerificationDto Verification,
    /// <summary>Fillet parameters. Trailing so as not to shift positional arguments: filled only for <c>family =
    /// "fillet"</c>, null otherwise.</summary>
    FilletDto? Fillet = null,
    /// <summary>Native-hole parameters. Trailing: filled only for <c>family = "hole"</c>. Read entirely from API7
    /// (<c>IHole3D</c> + <c>HoleParameters</c> cast to its own mode), because in API5 a hole definition does not exist
    /// physically — MEASURED: the vendor wrapper declares no <c>ksHoleDefinition</c>.
    /// History: docs/decisions/contracts.md#hole-no-api5-definition</remarks>
    HoleDto? Hole = null,
    /// <summary>Rotation parameters. Trailing: filled only for <c>family = "rotation"</c>. Read from API7
    /// (<c>IRotated</c>), because rotation has no API5 definition — <c>entity.GetDefinition()</c> returns null
    /// (MEASURED).</summary>
    RotatedDto? Rotated = null,
    /// <summary>B3 feature parameters. Trailing: filled only for a <c>family</c> of {<c>boolean</c>, <c>split</c>,
    /// <c>cut_by_plane</c>, <c>reposition</c>}. Read from API7, because these families have no API5 definition —
    /// <c>entity.GetDefinition()</c> returns null — and they are recognized by the FEATURE NUMBER IN THE TREE (69 / 633
    /// / 50 / 79), MEASURED.
    /// History: docs/decisions/contracts.md#solid-feature-numbers</remarks>
    SolidFeatureDto? Solid = null,
    /// <summary>Sweep parameters. Trailing: filled only for <c>family = "sweep"</c>.</summary> <remarks>Read from the
    /// TREE, and the tree type number does not equal the creation number: a feature created by <c>NewEntity(45)</c>
    /// (<c>o3d_baseEvolution</c>) appears under number <b>46</b> (<c>o3d_bossEvolution</c>) and answers
    /// <c>ksBossEvolutionDefinition</c>, not <c>ksBaseEvolutionDefinition</c>. The family is recognized BY THE
    /// DEFINITION INTERFACE, not the creation number. <c>OperationResult</c> lives only in API7 (<c>IEvolution</c>); if
    /// unavailable the field stays null — "not read".
    /// History: docs/decisions/contracts.md#sweep-tree-number</remarks>
    SweepDto? Sweep = null,
    /// <summary>Loft parameters. Trailing: only for <c>family = "loft"</c>.</summary> <remarks>MEASURED: a feature
    /// created by the adapter route (<c>ILofts.Add(o3d_bossLoft = 31)</c>) appears in the tree under the same number
    /// <b>31</b> and answers <c>ksBossLoftDefinition</c>. The parameters are read from the <b>document collection</b>
    /// (<c>IModelContainer.Lofts</c> → <c>ILofts</c>), not the creation handle.
    /// History: docs/decisions/contracts.md#loft-tree-number</remarks>
    LoftDto? Loft = null,
    /// <summary>Shell parameters. Trailing: only for <c>family = "shell"</c>.</summary> <remarks>MEASURED: a feature
    /// created by <c>NewEntity(43)</c> appears under number <b>43</b> (<c>o3d_shellOperation</c>) and answers
    /// <c>ksShellDefinition</c>. From API7 (<c>IShells</c> → <c>IShell</c>) the same quantities appear in the other
    /// half: two independent halves of one setup.
    /// History: docs/decisions/contracts.md#shell-tree-number</remarks>
    ShellDto? Shell = null,
    /// <summary>Draft parameters. Trailing: only for <c>family = "draft"</c>.</summary> <remarks>MEASURED: a
    /// feature created by <c>NewEntity(42)</c> appears in the tree under number <b>42</b> and answers
    /// <c>ksInclineDefinition</c>; the base-line family has no API5 definition.
    /// History: docs/decisions/adapter-features.md#draft-route-and-direction</remarks>
    DraftDto? Draft = null,
    /// <summary>Reference to the sketch an extrusion is built on, the SAME address <c>kompas_list_features</c> hands
    /// out for that sketch. Trailing and optional: filled only where <c>GetSketch()</c> answers, null otherwise.
    /// </summary> <remarks>INVARIANT: one live reference per object — the read uses the shared
    /// <c>SketchRefOfFeature</c> helper, so the two tools cannot mint two addresses for one sketch. Null means "no
    /// sketch read back" and is named in <c>verification.unverified_aspects</c>, never left silent.
    /// History: docs/decisions/contracts.md#sketch-ref-readback</remarks>
    string? SketchRef = null,
    /// <summary>Side of the sketch plane this extrusion moved material to, in part coordinates, read from the
    /// recorded <c>directionType</c> and the sketch normal (documented route). Null when unreadable — the
    /// reason then travels in <c>verification.unverified_aspects</c>. Extrusion families only.
    /// History: docs/decisions/adapter-core.md#material-direction-toward</summary>
    string? MaterialToward = null,
    /// <summary>Source of <see cref="MaterialToward"/>: <c>sketch_normal_rule</c> for a read feature.</summary>
    string? MaterialTowardSource = null,
    /// <summary>The sketch normal read in part coordinates, or null when unreadable.</summary>
    double[]? MaterialTowardSketchNormal = null,
    /// <summary>Thread designation parameters. Trailing: only for <c>family = "thread"</c>.</summary>
    /// <remarks>MEASURED: a designation created through API7 <c>IThreads.Add</c> appears in the tree under the
    /// number 58 (<c>o3d_thread</c>) and carries no API5 definition, so the parameters are read through the API7
    /// collection by the feature name. History: docs/decisions/adapter-features.md#thread-route</remarks>
    ThreadDto? Thread = null,
    /// <summary>Rib parameters. Trailing: only for <c>family = "rib"</c>.</summary> <remarks>MEASURED: a rib created
    /// by <c>NewEntity(44)</c> answers <c>ksRibDefinition</c> in the tree, so the parameters are read from the
    /// definition rather than from the creation response. The thickness is read through <c>GetThinParam</c>, because
    /// <c>IRib</c> has no thickness at all.
    /// History: docs/decisions/ribs.md#routes</remarks>
    RibDto? Rib = null,
    /// <summary>Full-fillet parameters. Trailing: only for <c>family = "full_fillet"</c>. The tree number is
    /// 618 (<c>o3d_FullFillet</c>) and the parameters live in API7. History:
    /// docs/decisions/part-ops.md#fillet-ext-implemented</summary>
    FullFilletDto? FullFillet = null,
    /// <summary>Tube-element parameters. Trailing: only for <c>family = "pipe"</c>. The tree number is
    /// 673 (<c>o3d_PipeElement</c>) and the parameters live in the typed API7 twin. History:
    /// docs/decisions/part-ops.md#pipe-element</summary>
    PipeDto? Pipe = null,
    /// <summary>Body-removal parameters. Trailing: only for <c>family = "remove_body"</c>. The tree
    /// number is 646. History: docs/decisions/part-ops.md#remove-body</summary>
    RemoveBodyDto? RemoveBody = null);

public sealed record GetFeatureCommand
{
    /// <summary>A <c>feature:</c> reference from kompas_list_features or a mutation result. Its revision is what is
    /// checked — a read has no separate expected_revision for the same reason as measure.</summary>
    public required string FeatureRef { get; init; }
}

/// <summary>Reading the parametric definiteness of an existing sketch (<see cref="WorkerCommands.SketchStatus"/>,
/// <c>kompas_get_sketch_status</c>).</summary> <remarks>A read has no separate <c>expected_revision</c> — for the same
/// reason as measure and get_feature: the revision the reference was minted for already lies in the registry and is
/// checked there. A silent "take the current one" here would be exactly what the contract forbids.</remarks>
public sealed record GetSketchStatusCommand
{
    /// <summary>A <c>sketch:</c> reference minted by this server (kompas_create_sketch or a feature read). The active
    /// document, the current selection and "the first sketch that comes up" are not used: addressing is explicit only,
    /// and the revision comes from the reference registry.</summary>
    public required string SketchRef { get; init; }
}

/// <summary>Normalized sketch-definiteness status — what the server actually read, not what it assumed.</summary>
/// <remarks>MEASURED mapping to native states: <c>ksStateWellConstrained</c> (1) → <see cref="FullyDefined"/>;
/// <c>ksStateUnderConstrained</c> (2) → <see cref="UnderDefined"/>; <c>ksStateUnknown</c> (0) → <see cref="Unknown"/>;
/// <c>ksStateUnresolvedRedundancy</c> (3) → <see cref="NeedsAttention"/> — declared, but live control was <b>not
/// obtained</b>, published conservatively. The API returns no degrees of freedom: <c>ISketch.ConstraintsState</c>
/// returns a status, not a counter, so <see cref="SketchStatusResult.DegreesOfFreedom"/> is always <c>null</c> and is
/// not derived.
/// History: docs/decisions/contracts.md#sketch-status-mapping</remarks>
public enum SketchDefinitionStatus
{
    /// <summary>State not established. <c>ksStateUnknown</c> (0) or an unknown enum value.</summary>
    Unknown,

    /// <summary>Fully defined: «+». <c>ksStateWellConstrained</c> (1).</summary>
    FullyDefined,

    /// <summary>Under-defined: «−». <c>ksStateUnderConstrained</c> (2).</summary>
    UnderDefined,

    /// <summary>Needs attention: «!». <c>ksStateUnresolvedRedundancy</c> (3), live control not obtained.</summary>
    NeedsAttention,
}

/// <summary>Snapshot of sketch definiteness. <see cref="IsFullyDefined"/> is nullable deliberately: <c>null</c> means
/// "not reliably established", and substituting <c>false</c> is forbidden.</summary> <param
/// name="DefinitionStatus">Normalized status.</param> <param
/// name="IsFullyDefined"><c>true</c>/<c>false</c>/<c>null</c>; <c>null</c> for Unknown/NeedsAttention.</param> <param
/// name="DegreesOfFreedom">Always <c>null</c>: the confirmed route returns a status, not a number, and it is not
/// substituted with zero.</param> <param name="Diagnostics">Understandable reasons: why the status is what it
/// is.</param> <param name="Limitations">Bounds of the answer's reliability, named explicitly.</param>
public sealed record SketchStatusResult(
    SketchDefinitionStatus DefinitionStatus,
    bool? IsFullyDefined,
    int? DegreesOfFreedom,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> Limitations,
    /// <summary>Raw <c>ksConstraintsStateEnum</c> value as KOMPAS returned it. <c>null</c> — the call did not arrive.
    /// Kept separately from the normalized status so "unknown enum value" and "KOMPAS answered <c>ksStateUnknown</c>"
    /// do not merge into one <c>unknown</c>.</summary>
    int? RawState = null,
    /// <summary>State name as declared in the constants assembly. <c>null</c> for an unknown number.</summary>
    string? NativeStateName = null,
    /// <summary>Sketch name in the model — so a human can confirm that exactly that sketch was read.</summary>
    string? SketchName = null,
    /// <summary>By which route the object reached <c>ISketch</c>: "ISketch directly" or "IModelObject →
    /// ISketch".</summary>
    string? TransferRoute = null)
{
    /// <summary>What the answer read: the named status check, its level, and every field that stayed
    /// unread. History: docs/decisions/contracts.md#read-verification</summary>
    public VerificationDto? Verification { get; init; }

    /// <summary>Expand the normalized status from the raw enum value. A pure function — kept separate from COM so it
    /// can be tested without KOMPAS, and separate from <see cref="DegreesOfFreedom"/>, which the route does not have at
    /// all.</summary> <remarks>The value 3 normalizes to <see cref="SketchDefinitionStatus.NeedsAttention"/> only when
    /// <paramref name="redundancyVerified"/> is true. Until live control is obtained the caller MUST pass <c>false</c>,
    /// and the value 3 honestly stays <see cref="SketchDefinitionStatus.Unknown"/>: "declared in the enum" is not the
    /// same as "measured on a live model".</remarks>
    public static SketchStatusResult FromRawState(
        int? raw,
        bool redundancyVerified,
        IReadOnlyList<string> diagnostics,
        IReadOnlyList<string> limitations,
        string? sketchName = null,
        string? transferRoute = null)
    {
        if (raw is null)
        {
            return new SketchStatusResult(
                SketchDefinitionStatus.Unknown, null, null, diagnostics, limitations,
                RawState: null, NativeStateName: null, SketchName: sketchName, TransferRoute: transferRoute);
        }

        var (status, isFullyDefined, name, extraDiagnostics, extraLimitations) = raw switch
        {
            1 => (SketchDefinitionStatus.FullyDefined, (bool?)true, "ksStateWellConstrained",
                  Array.Empty<string>(),
                  Array.Empty<string>()),
            2 => (SketchDefinitionStatus.UnderDefined, (bool?)false, "ksStateUnderConstrained",
                  Array.Empty<string>(),
                  Array.Empty<string>()),
            0 => (SketchDefinitionStatus.Unknown, (bool?)null, "ksStateUnknown",
                  new[] { "КОМПАС ответил ksStateUnknown: состояние эскиза не установлено. Это ответ " +
                          "продукта, а не отказ сервера — в частности, так отвечает пустой эскиз." },
                  Array.Empty<string>()),
            3 when redundancyVerified =>
                 (SketchDefinitionStatus.NeedsAttention, (bool?)null, "ksStateUnresolvedRedundancy",
                  Array.Empty<string>(), Array.Empty<string>()),
            3 => (SketchDefinitionStatus.Unknown, (bool?)null, "ksStateUnresolvedRedundancy",
                  new[] { "КОМПАС вернул ksStateUnresolvedRedundancy (3) — «эскиз требует внимания», — " +
                          "но живой контроль этого состояния в подтверждённом прогоне не получен. " +
                          "Значение опубликовано консервативно как unknown, чтобы объявленное в " +
                          "перечислении состояние не выдавалось за измеренное." },
                  new[] { "unresolved_redundancy_not_verified" }),
            _ => (SketchDefinitionStatus.Unknown, (bool?)null, null,
                  new[] { "КОМПАС вернул значение ksConstraintsStateEnum, которого нет в объявленном " +
                          "перечислении (" + raw.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                          "). Это не «недоопределён»: смысл значения неизвестен, ответ остаётся неизвестным." },
                  new[] { "unknown_enum_value" }),
        };

        return new SketchStatusResult(
            status,
            isFullyDefined,
            null,
            [.. diagnostics, .. extraDiagnostics],
            [.. limitations, .. extraLimitations],
            RawState: raw,
            NativeStateName: name,
            SketchName: sketchName,
            TransferRoute: transferRoute);
    }
}

/// <summary>Editing the parameters of a real feature in place (docs/05 §4.3: not "delete and create a similar one").
/// Extrusions are supported for now; the value is checked by re-reading from the new definition object, and the
/// geometry by measuring the volume.</summary>
public sealed record UpdateFeatureCommand
{
    public required string FeatureRef { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Depth for end_condition=blind. A side is expected, not "change everything at once".</summary>
    public double? DepthMm { get; init; }

    public ExtrudeEndCondition? EndCondition { get; init; }

    /// <summary>New section-motion mode of a sweep (family=<c>sweep</c>). A separate field, not a shared
    /// <c>direction</c>: for a chamfer <c>direction</c> is the chamfer side, for a shell the wall side, and one name
    /// for three different things would make the answer ambiguous.</summary> <remarks>MEASURED: changing the mode
    /// <c>orthogonal → parallel → orthogonal</c> on ONE feature changed the volume, and <c>sketchShiftType</c> read
    /// back 0 and 2. The setup distinguishes only on an ARC: on a straight path both modes give one body.
    /// History: docs/decisions/contracts.md#sweep-shift-mode</remarks>
    public SweepShiftMode? ShiftMode { get; init; }

    /// <summary>New set of loft sections (family=<c>loft</c>), in joining order.</summary> <remarks>MEASURED: rebinding
    /// sections on a built feature changes the geometry. The <c>closed</c> field is absent deliberately: writing
    /// <c>ILoft.Closed</c> on a built feature returns <c>Update() = True</c> but reads back <c>False</c> with the
    /// volume unchanged, so closure is set ONLY at creation (<c>kompas_loft.closed</c>).
    /// History: docs/decisions/contracts.md#loft-section-refs</remarks>
    public IReadOnlyList<string>? SectionRefs { get; init; }

    /// <summary>New set of coupling chains (family=<c>loft</c>) — a <b>full replacement</b>, as with <see
    /// cref="SectionRefs"/>.</summary> <remarks>A chain describes the point correspondence of a SPECIFIC section set,
    /// so after the section set is replaced the old chain would keep a foreign correspondence. If an edit changes the
    /// sections and does NOT name the chains, the call is rejected; an empty list means "no chains".
    /// DOC: the chain is set by <c>ILoft.AddCoupling()</c> → <c>ICoupling</c> → <c>PositionOffset(Index)</c>, replaced
    /// by <c>ClearCouplings()</c> + <c>AddCoupling()</c>.
    /// History: docs/decisions/contracts.md#loft-couplings-edit</remarks>
    public IReadOnlyList<LoftCoupling>? Couplings { get; init; }

    /// <summary>New shell wall thickness (family=<c>shell</c>), mm.</summary> <remarks>MEASURED: changing <c>t</c> on
    /// one feature changed the read-back volume. The edit carries BOTH mode parameters — thickness and direction —
    /// because otherwise "exactly the requested thing changed" is indistinguishable from "this changed too".
    /// History: docs/decisions/contracts.md#shell-thickness-edit</remarks>
    public double? ThicknessMm { get; init; }

    /// <summary>New draft angle of a rib (family=<c>rib</c>), degrees — <c>ksRibDefinition.angle</c>.</summary>
    /// <remarks>A separate field from <c>angle_deg</c>: for a chamfer that name means the chamfer angle, and one
    /// name for two different angles would make the answer ambiguous. MEASURED: a draft ADDS material, so an edit
    /// that leaves the volume unchanged is a refusal, not a success.
    /// History: docs/decisions/ribs.md#edit</remarks>
    public double? DraftAngleDeg { get; init; }

    /// <summary>New rib thickness mode (family=<c>rib</c>): true — <c>dtBoth</c> (<c>SetThinParam(2, t, t)</c>),
    /// false — <c>dtNormal</c>. Null keeps the mode read from the model.</summary> <remarks>DOC:
    /// <c>direction_type.html</c>. The mode is written TOGETHER with the thickness: writing one half would make
    /// "exactly what was asked changed" indistinguishable from "this changed too".
    /// History: docs/decisions/ribs.md#edit</remarks>
    public bool? Symmetric { get; init; }

    /// <summary>Rib position (family=<c>rib</c>) — declared so the field is visible, and REFUSED by name.</summary>
    /// <remarks>DOC: <c>ksribdefinition_props.html</c> and <c>ksapi_irib_setside.html</c> give a setter, but no
    /// numeric confirmation separates "applied" from "accepted" for a side change, so the edit is refused instead
    /// of claimed. History: docs/decisions/ribs.md#edit</remarks>
    public int? Side { get; init; }

    /// <summary>Rib draft segment (family=<c>rib</c>) — declared and REFUSED by name, same rule as
    /// <see cref="Side"/>.</summary>
    public int? SegmentIndex { get; init; }

    /// <summary>New shell wall direction (family=<c>shell</c>): <c>true</c> — inward, <c>false</c> — outward. A
    /// separate field, not the chamfer's shared <c>direction</c>.</summary>
    public bool? ThinInward { get; init; }

    /// <summary>New SET of removed shell faces (family=<c>shell</c>) — a full replacement: what is passed is what
    /// should remain removed. Faces come from <c>kompas_read_topology</c>, not collection positions.</summary>
    /// <remarks>MEASURED: changing the removed-face set changes the read-back volume and face count, and re-writing the
    /// same set does not move the volume. A separate route, not a carry-over from the fillet: <c>Clear()</c> +
    /// <c>Add()</c> over <c>ksEntityCollection</c> measurably did NOT work for the FILLET. An empty list is rejected
    /// too: the operation is accepted (<c>Create/Update = true</c>) but the body does not change. History:
    /// docs/decisions/contracts.md#shell-face-refs</remarks>
    public IReadOnlyList<string>? FaceRefs { get; init; }

    /// <summary>Change the support sketch of the same feature (support edit per docs/05 §4.3). Needed for modes where
    /// there is no depth parameter: in a through cut the number is ignored by the solver, so "change the parameter"
    /// there is possible only by changing the profile.</summary>
    public string? SketchRef { get; init; }

    /// <summary>New first chamfer leg (mm). family=<c>chamfer</c>; not applied to extrusions. MEASURED:
    /// <c>SetChamferParam</c> on a 2×2→3×3 feature changes the volume by exactly 20·(d₂²−d₁²)·… and the value is
    /// re-read from the new definition object.</summary>
    public double? Distance1Mm { get; init; }

    /// <summary>New second chamfer leg (mm).</summary>
    public double? Distance2Mm { get; init; }

    /// <summary>New chamfer angle in degrees; editable only through the API7 route.</summary>
    public double? AngleDeg { get; init; }

    /// <summary>New chamfer side (API5 transfer / API7 Direction).</summary>
    public bool? Direction { get; init; }

    /// <summary>New base of a draft (family=<c>draft</c>) as a flat face of the body — the counterpart of
    /// <see cref="BasePlane"/>; exactly one of the two.</summary>
    public string? BaseFaceRef { get; init; }

    /// <summary>New base of a draft (family=<c>draft</c>) as a plane in the project's own <c>plane</c>
    /// form. The side is carried across the edit: the product flag is recomputed from the new base.</summary>
    public PlaneRefDto? BasePlane { get; init; }

    /// <summary>New <c>Reverse</c> of a draft from a base line (family=<c>draft_from_edges</c>). A separate
    /// field, not <see cref="Direction"/>: there the flag is the chamfer side, here it swaps the side the
    /// material is taken from. A separate field keeps "what was asked" distinguishable from "what else
    /// moved".</summary> <remarks>MEASURED: on one feature <c>FALSE</c> takes material away and
    /// <c>TRUE</c> adds it, with the angle unchanged.
    /// History: docs/decisions/adapter-features.md#draft-from-edges-read-and-edit</remarks>
    public bool? Reverse { get; init; }

    /// <summary>New ROTATION angle (family=<c>rotation</c>), degrees. A separate field, not the shared <see
    /// cref="AngleDeg"/> (the chamfer angle): a call with <see cref="AngleDeg"/> on a rotation feature is rejected with
    /// INVALID_ARGUMENT pointing at this field.</summary> <remarks>MEASURED: changing the angle on ONE feature gave a
    /// geometric change. The order "write the angle to <c>IRotated.Angle[true]</c> → <c>IRotated.Update()</c> →
    /// <c>RebuildModel</c>" is part of the contract. Angle only: changing the profile and axis is NOT done by this
    /// call.
    /// History: docs/decisions/contracts.md#rotation-angle-edit</remarks>
    public double? RotationAngleDeg { get; init; }

    /// <summary>New rotation direction (family=<c>rotation</c>). <c>reverse</c> is rejected before mutating: MEASURED
    /// (R.26.sector) that it builds nothing.</summary>
    public RotationDirection? RotationDirection { get; init; }

    /// <summary>Kind of transformation when editing a REPOSITION feature (family=<c>reposition</c>).</summary>
    /// <remarks>An edit must change the parameters of an EXISTING feature relative to its ORIGINAL inputs, not to the
    /// current placement — a repeated <c>kompas_reposition</c> call creates a SECOND feature and shifts the body from
    /// the current one. MEASURED: re-writing the same vector leaves the bbox unchanged and returning it to zero brings
    /// the body home — the parameter is applied to the original body. Here <c>angle_deg</c> is the CHAMFER angle, so
    /// the rotation angle is <see cref="RepositionAngleDeg"/>.
    /// History: docs/decisions/contracts.md#reposition-kind-edit</remarks>
    public RepositionKind? RepositionKind { get; init; }

    /// <summary>New translation vector, mm, model coordinates. Mandatory for <c>translate</c>.</summary>
    public IReadOnlyList<double>? RepositionVectorMm { get; init; }

    /// <summary>New point on the rotation axis, mm. Mandatory for <c>rotate</c>.</summary>
    public IReadOnlyList<double>? RepositionAxisPointMm { get; init; }

    /// <summary>New rotation axis direction. Mutually exclusive with <c>reposition_axis_point2_mm</c>.</summary>
    public IReadOnlyList<double>? RepositionAxisDirectionMm { get; init; }

    /// <summary>New second rotation axis point. Mutually exclusive with <c>reposition_axis_direction_mm</c>.</summary>
    public IReadOnlyList<double>? RepositionAxisPoint2Mm { get; init; }

    /// <summary>New rotation angle, degrees. Mandatory for <c>rotate</c>.</summary>
    public double? RepositionAngleDeg { get; init; }

    /// <summary>Analytic expectation of the body bbox after the edit.</summary> <remarks>Needed where volume cannot
    /// serve as the expectation. Under a rigid transformation volume is an INVARIANT, so <see
    /// cref="ExpectedVolumeMm3"/> for the <c>reposition</c> family confirms only that the transformation stayed rigid,
    /// not that the body went where it was asked: for a translation "moved" and "stayed" are indistinguishable by
    /// volume. The bbox distinguishes, and the same requirement is in acceptance. Not by reading the parameter back:
    /// <c>IBodyReposition.Position.X/Y/Z</c> does NOT carry the translation (MEASURED), so the check moved to geometry.
    /// History: docs/decisions/contracts.md#reposition-position-member</remarks>
    public BoundingBoxDto? ExpectedBboxMm { get; init; }

    /// <summary>New support of a SPLIT (<c>family=split</c>) or CUT (<c>family=cut_by_plane</c>) feature.</summary>
    /// <remarks>An edit must change the parameters of an EXISTING feature relative to its ORIGINAL inputs — a repeated
    /// <c>kompas_split_body</c> creates a SECOND split feature and cuts the already obtained part. The shape is the
    /// same as the like-named field of <c>kompas_split_body</c>/<c>kompas_cut_body</c>: <c>plane_ref</c> or
    /// <c>point_mm</c> + <c>normal_mm</c>; the side is <c>s = n·(p − p₀)</c>. MEASURED: the route moves the
    /// CONSTRUCTION POINTS of the feature's OWN support; a SECOND plane does not.
    /// History: docs/decisions/contracts.md#split-support-route</remarks>

    public CutPlaneDto? Plane { get; init; }

    /// <summary>New kept side for <c>family=cut_by_plane</c>: <c>positive</c> — <c>s &gt; 0</c>, <c>negative</c> — <c>s
    /// &lt; 0</c>.</summary> <remarks>MEASURED: <c>ICut.Direction = true</c> keeps the side along the normal (<c>s &gt;
    /// 0</c>), <c>false</c> the opposite one (<c>s &lt; 0</c>). When editing the side the feature is the same: the edit
    /// changes the REMAINDER, not the body count.</remarks>
    public string? KeepSide { get; init; }

    /// <summary>Analytic expectation of the PART volumes after a split edit (<c>family=split</c>).</summary>
    /// <remarks>The only quantity that confirms a split edit. The SUM of part volumes does not change, so volume
    /// preservation is an invariant, not a confirmation — a row checking only the sum would pass on complete inaction.
    /// Only the PER-VOLUME composition distinguishes, matched by volume equality WITHIN TOLERANCE (0.01 mm³ abs. / 1e-6
    /// rel.) with multiplicity: each expected volume gets its own body, order does not matter. On mismatch the call
    /// returns <c>NO_GEOMETRY_CHANGE</c> with <c>partial_effects=true</c> and the composition in <c>details</c>.
    /// History: docs/decisions/contracts.md#split-part-volumes</remarks>
    public IReadOnlyList<double>? ExpectedPartVolumesMm3 { get; init; }

    /// <summary>New KIND of an existing boolean operation (family=<c>boolean</c>): <c>union</c>, <c>difference</c> or
    /// <c>intersect</c>.</summary> <remarks>MEASURED: re-writing <c>IBoolean.BooleanType</c> on an EXISTING feature
    /// followed by <c>Update()</c> and a rebuild changes the geometry. The control is mandatory: on the reference the
    /// difference and intersection volumes are EQUAL, so the distinguishing case compares the bbox while the volume
    /// stays. Support bodies are NOT changed; <c>ksBooleanUnknown</c> (0) is normalized to <c>ksUnion</c>; the field
    /// name coincides with the <c>operation</c> parameter of <c>kompas_boolean</c>.
    /// History: docs/decisions/contracts.md#boolean-edit-kind</remarks>
    public BooleanOperation? Operation { get; init; }

    /// <summary>New fillet radius (mm); family=<c>fillet</c>. Editable only through the API7 route: in API5
    /// <c>ksFilletDefinition</c> has a radius, but writing to it on an existing feature is NOT applied — MEASURED: the
    /// setter returns success while <c>entity.Update()</c> + <c>RebuildDocument()</c> leave the volume unchanged (see
    /// <c>Api5Session.UpdateFilletRadius</c>). The radius is written to <c>IFillet.Radius1</c> on the live model, and
    /// the API5 feature is matched to it by RADIUS EQUALITY, not by name (a name set in API5 reads differently in
    /// API7).
    /// History: docs/decisions/contracts.md#fillet-radius-edit</remarks>
    public double? RadiusMm { get; init; }

    /// <summary>New SET of fillet edges (family=<c>fillet</c>) — a full replacement.</summary> <remarks>The edges come
    /// from <c>kompas_read_topology</c>, not collection positions. DOC: the route is API7 —
    /// <c>IModelContainer.Fillets[i] → IFillet</c>, read/write of <c>IFillet.BaseObjects</c> (full replacement), then
    /// the mandatory <c>IFillet.Update()</c>; objects come from the LIVE model. INVARIANT: the negative result on the
    /// API5 route holds — <c>ksFilletDefinition.array()</c> → <c>Clear()</c> → <c>Add()</c> → <c>entity.Update()</c>
    /// does NOT edit the set on an existing feature (<c>edges_read_back=0</c>).
    /// History: docs/decisions/contracts.md#fillet-edge-set-history</remarks>
    public IReadOnlyList<string>? EdgeRefs { get; init; }

    /// <summary>New set by the feature's OWN inputs (family=<c>fillet</c>) — the second currency.</summary>
    /// <remarks>MEASURED: shrinking a set and replacing its composition are different operations with different
    /// currencies — shrinkage is expressed only by objects read FROM the feature's <c>BaseObjects</c>, while <see
    /// cref="EdgeRefs"/> takes BODY edges. A feature's own input is an <c>IModelObject</c> from
    /// <c>IFillet.BaseObjects</c>, addressed by <c>IModelObject.Reference</c> (the same number in
    /// <c>fillet.base_object_references</c>); it has NO registry <c>edge:&lt;hex&gt;</c> string. The form is
    /// <c>input:&lt;hex Reference&gt;</c>, a FULL replacement.
    /// History: docs/decisions/contracts.md#fillet-base-object-references</remarks>
    public IReadOnlyList<string>? BaseObjectRefs { get; init; }

    /// <summary>Analytic expectation of the volume after the edit (G03: 100·80·12 = 96000 mm³).</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    /// <summary>Body the feature's scope is directed at when editing (family=<c>cut_by_plane</c>).</summary>
    /// <remarks>The scope must be assignable and RESTORABLE at create/edit/rebuild/save-reopen. If the feature ended up
    /// in the "All objects" default (help page <c>rezultat_oper_v_zavisimosti_ot_s_o.html</c>), moving the support
    /// would remove material from unrelated bodies, with nothing to fix it but deletion and rebuilding. An absent field
    /// is not "all the same": if not set, the adapter MUST READ the scope of the live feature before mutation and
    /// refuse if it is not addressed (<c>ChooseType ≠ ksChBodies</c> or an empty body list).
    /// History: docs/decisions/contracts.md#cut-area-scope-edit</remarks>
    public string? TargetBodyRef { get; init; }

    /// <summary>New parameters of a PATTERN feature (family=<c>pattern</c>: SM-18/19/23).</summary>
    /// <remarks>The <c>pattern</c> family is the only one whose edit subject belongs to THREE API7 interfaces at once,
    /// and some names coincide only in appearance — a flat <c>count2</c> would read as "applicable to any pattern". The
    /// feature is identified BY THE FIELD ITSELF, not the tree type number: it is matched to an element of
    /// <c>IModelContainer.FeaturePatterns</c> by the same instrument as reading (<see cref="PatternReadCommand"/>). If
    /// the field is not set, no branch is chosen; mixing with other families is rejected. History:
    /// docs/decisions/contracts.md#pattern-edit-routing</remarks>
    public PatternEditDto? Pattern { get; init; }

    /// <summary>New hole diameter (family=<c>hole</c>), mm: the pilot of a counterbore/countersink.</summary>
    /// <remarks>DOC: the existing hole is taken by <c>IHoles3D.Hole3D[index]</c>, its own mode's members are written,
    /// then <c>IModelObject.Update()</c> and a rebuild. INVARIANT: the address is not guessed — the "tree feature ↔
    /// <c>Holes3D</c> record" correspondence is proved by the uniqueness of the hole; with several holes the call is
    /// rejected <c>CAPABILITY_UNAVAILABLE</c> before COM. The mode is NOT changed by an edit: it is read
    /// (<c>IHole3D.HoleType</c>) and serves as the frame — a foreign-mode field is rejected <c>INVALID_ARGUMENT</c>
    /// before COM.
    /// History: docs/decisions/contracts.md#hole-edit-address</remarks>
    public double? DiameterMm { get; init; }

    /// <summary>New counterbore relief diameter (mode <c>through_counterbore</c>), mm. A field of a FOREIGN mode for
    /// the rest: on a blind hole and on a countersink it is rejected <c>INVALID_ARGUMENT</c>.</summary>
    /// <remarks>MEASURED: a relief edit changed the removed volume by the ring difference π/4·(D²−d²)·h. It is written
    /// to <c>ISpotfacingHoleParameters.SpotfacingDiameter</c>; on a foreign mode this interface is UNREACHABLE on the
    /// object.
    /// History: docs/decisions/contracts.md#hole-counterbore-edit</remarks>
    public double? CounterboreDiameterMm { get; init; }

    /// <summary>New counterbore relief depth (mode <c>through_counterbore</c>), mm.</summary>
    public double? CounterboreDepthMm { get; init; }

    /// <summary>New countersink MOUTH diameter (mode <c>through_countersink</c>), mm — the mouth, not the pilot: the
    /// pilot is set by <see cref="DiameterMm"/>.</summary> <remarks>MEASURED: a mouth edit changed the removed volume
    /// by the difference <c>π·h/3·(rM² + rP·rM − 2·rP²)</c> with the derivative <c>h = (rM − rP)/tan(angle/2)</c>.
    /// History: docs/decisions/contracts.md#hole-countersink-edit</remarks>
    public double? CountersinkDiameterMm { get; init; }

    /// <summary>New countersink angle (mode <c>through_countersink</c>), degrees.</summary>
    public double? CountersinkAngleDeg { get; init; }

    /// <summary>New cone apex angle (mode <c>through_conic</c>), degrees, strictly between 0 and 180.</summary>
    /// <remarks>The full angle at the apex, as on creation. The diameter of the cone is derived from it and
    /// is not writable on its own.
    /// History: docs/decisions/adapter-features.md#hole-extended-modes</remarks>
    public double? ConicAngleDeg { get; init; }

    /// <summary>Analytic expectation of the material REMOVED by the edit, mm³: <c>volume_before −
    /// volume_after</c>.</summary> <remarks>The sign is part of the definition: a hole removes material, so "became
    /// deeper" is positive and "became shallower" negative; comparing the magnitude is not allowed. The delta
    /// distinguishes "exactly what was requested applied" from "something else applied". <see
    /// cref="ExpectedVolumeMm3"/> is also accepted. Without a declared expectation the level stays
    /// <c>call_returned</c>, and <c>expected_volume_delta_not_supplied</c> appears in <c>unverified_aspects</c>.
    /// History: docs/decisions/contracts.md#hole-volume-delta</remarks>
    public double? ExpectedVolumeDeltaMm3 { get; init; }

    /// <summary>New nominal diameter of a thread designation (family=<c>thread</c>), mm. Mutually
    /// exclusive with <see cref="AutoDiameter"/> — the same rule as at creation.</summary>
    /// <remarks>DOC: <c>ithread_propers.html</c> and <c>ithreadsparameters_propers.html</c> — the diameter
    /// and the pitch live on the ADDITIONAL <c>IThreadsParameters</c> interface of the same <c>IThread</c>.
    /// INVARIANT: a designation is a label, so the volume is expected to stay and is NOT the confirmation
    /// here; the confirmation is the value read back from the model.
    /// History: docs/decisions/adapter-features.md#thread-route</remarks>
    public double? NominalDiameterMm { get; init; }

    /// <summary>New thread pitch (family=<c>thread</c>), mm. Mandatory for the family: the profile does
    /// not pick a pitch by standard, and a designation without a pitch has nothing to write.</summary>
    public double? PitchMm { get; init; }

    /// <summary>New thread length (family=<c>thread</c>), mm. Mutually exclusive with
    /// <see cref="AutoLength"/>, which takes the length from the borders.</summary>
    public double? LengthMm { get; init; }

    /// <summary>Auto-detect the diameter of a thread designation (family=<c>thread</c>). DOC: with the
    /// flag set the value the caller names is not used, so both at once is refused.</summary>
    public bool? AutoDiameter { get; init; }

    /// <summary>Auto-detect the thread length by its borders (family=<c>thread</c>).</summary>
    public bool? AutoLength { get; init; }

    /// <summary>Left-hand thread (family=<c>thread</c>). A separate field, not <see cref="Direction"/>:
    /// there the flag is the chamfer side.</summary>
    public bool? LeftHand { get; init; }

    /// <summary>Border a thread is measured from — REFUSED by name on an existing designation: the base
    /// object and the borders are outside the edit profile.</summary>
    public string? InitialBorderRef { get; init; }

    /// <summary>Border a thread ends at — refused by name, as <see cref="InitialBorderRef"/>.</summary>
    public string? FinalBorderRef { get; init; }

    /// <summary>New outer diameter of a tube element (family=<c>pipe</c>), mm. A separate field, not
    /// <see cref="DiameterMm"/>: that one is the pilot of a hole and has its own modes.</summary>
    /// <remarks>MEASURED: changing it on a built tube changes the volume; the value is read back and
    /// compared. History: docs/decisions/part-ops.md#pipe-element</remarks>
    public double? OuterDiameterMm { get; init; }

    /// <summary>New inner diameter of a tube element (family=<c>pipe</c>), mm. Zero means solid; the
    /// value is written together with the retained outer diameter, so "changed both" is visible.</summary>
    public double? InnerDiameterMm { get; init; }

    /// <summary>Trajectory sketch offered to an update of a tube element. DECLARED and REFUSED: replacing
    /// the trajectory is not supported, and the caller is told to delete and recreate the feature.</summary>
    public string? PathRef { get; init; }

    /// <summary>New set of bodies a remove-body operation deletes (family=<c>remove_body</c>), a
    /// full replacement. MEASURED: replacing the set on a built operation rewrites what it removes.</summary>
    public IReadOnlyList<string>? BodyRefs { get; init; }

    /// <summary>Explicit consent to replace the remove-body set when dependent features are named or
    /// their relation could not be read. Nullable so that a call of another family that names the field
    /// is still recognised as foreign, while omitting it is not.</summary>
    public bool? ConfirmDependents { get; init; }
}

/// <summary>Suppress or restore a feature. Route MEASURED: <c>ksFeature.excluded = true</c> removes the extrusion body
/// down to the plate volume, <c>false</c> restores it; the feature count does not change.</summary>
public sealed record SuppressFeatureCommand
{
    public required string FeatureRef { get; init; }

    /// <summary>true — suppress, false — restore.</summary>
    public required bool Suppressed { get; init; }

    /// <summary>Analytic expectation of the volume after suppression (or restore). Without it only the feature state is
    /// confirmed, and the result is honestly marked as unproven geometry.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Feature deletion. Dependents are listed BEFORE calling KOMPAS; neither API5 nor API7 gives a reliable list,
/// so the tree returns the candidates after the deleted feature, and their presence requires <see
/// cref="ConfirmDependents"/>.</summary>
public sealed record DeleteFeatureCommand
{
    public required string FeatureRef { get; init; }

    /// <summary>Explicit consent to delete a feature that has others after it in the tree.</summary>
    public bool ConfirmDependents { get; init; }

    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Body in the result of operation B3: reference, volume, bounding box and a multi-piece flag.</summary>
/// <remarks>A separate record, not <c>BodyRowDto</c>: acceptance B3 is counted by VOLUMES, and <c>BodyRowDto</c>
/// carries no volume. <c>MultiBodyParts</c> is no decoration — the core represents a result of several pieces as ONE
/// body with several pieces (MEASURED), and without it "one body" would read as "material intact". <c>VolumeMm3</c> is
/// <c>null</c> when unread: "not read" and "zero" differ.</remarks>
public sealed record SolidBodyDto
{
    public required string BodyRef { get; init; }

    /// <summary><c>solid</c> or <c>sheet</c>.</summary>
    public required string Kind { get; init; }

    public double? VolumeMm3 { get; init; }

    public required BoundingBoxDto Bbox { get; init; }

    public required int FaceCount { get; init; }

    /// <summary>The body consists of several disconnected pieces. This is exactly how the core represents a broken-up
    /// result, and it is exactly this field that distinguishes "one body of two pieces" from "one body
    /// intact".</summary>
    public required bool MultiBodyParts { get; init; }
}

/// <summary>Plane for operations B3: an existing support, a point + normal, or a base plane + offset.</summary>
/// <remarks>The three ways are mutually exclusive, checked before the COM call. The plane side is NOT set here: it is
/// set by the sign <c>s = n·(p − p₀)</c> in the cut command itself. The normal must be non-zero and finite; point and
/// normal are in MODEL coordinates, mm. INVARIANT: the field shape matches the PUBLISHED <c>cut_plane</c> schema
/// literally — MEASURED: a divergence by one nesting level made the declared <c>CAPABILITY_UNAVAILABLE</c> unreachable
/// and the call failed parsing (<c>JsonException</c> at <c>$.plane.base</c>, <c>VERIFICATION_FAILED</c>).
/// History: docs/decisions/contracts.md#cut-plane-shape</remarks>
public sealed record CutPlaneDto
{
    /// <summary>Reference to an existing document plane.</summary>
    public string? PlaneRef { get; init; }

    /// <summary>Point the plane passes through, mm, model coordinates.</summary>
    public IReadOnlyList<double>? PointMm { get; init; }

    /// <summary>Plane normal, dimensionless, model coordinates. Non-zero and finite.</summary>
    public IReadOnlyList<double>? NormalMm { get; init; }

    /// <summary> Base plane (<c>xy</c> | <c>xz</c> | <c>yz</c>) — a DECLARED but NOT SUPPORTED way: the API7
    /// auxiliary-plane-with-offset route is not measured, and a call with this field refuses
    /// <c>CAPABILITY_UNAVAILABLE</c> before any mutation. </summary>
    public PlaneBase? Base { get; init; }

    /// <summary>Offset along the base plane normal, mm. Meaningful only together with <see cref="Base"/>.</summary>
    public double? OffsetMm { get; init; }
}

/// <summary>Shape verdict for a plane: which outcome it commits to, BEFORE any work with the model.
public enum CutPlaneFormVerdict
{
    /// <summary>Shape admissible: further checks are up to the route (reference, finiteness, normal).</summary>
    Ok,

    /// <summary>More than one way was named. A contradictory request — <c>INVALID_ARGUMENT</c>.</summary>
    ModesConflict,

    /// <summary><c>base</c> was named — a declared and NOT supported way: <c>CAPABILITY_UNAVAILABLE</c>.</summary>
    BaseUnsupported,

    /// <summary><c>offset_mm</c> without <c>base</c> — the offset does not express a plane:
    /// <c>INVALID_ARGUMENT</c>.</summary>
    OffsetWithoutBase,
}

/// <summary>The shape rule of <see cref="CutPlaneDto"/> — in one place and without COM.</summary> <remarks>The priority
/// is declared and does not depend on the order of fields in JSON: <see cref="CutPlaneFormVerdict.ModesConflict"/> —
/// <c>base</c> together with <c>plane_ref</c> or a point with a normal, checked FIRST; <see
/// cref="CutPlaneFormVerdict.BaseUnsupported"/> — <c>base</c> alone; <see
/// cref="CutPlaneFormVerdict.OffsetWithoutBase"/> — an offset without a base plane; <see
/// cref="CutPlaneFormVerdict.Ok"/> — either <c>plane_ref</c> or a point with a normal. The mutual exclusion
/// "<c>plane_ref</c> vs a point with a normal" is NOT checked here: the route names it.
/// History: docs/decisions/contracts.md#cut-plane-form-rule</remarks>
public static class CutPlaneForm
{
    public static CutPlaneFormVerdict Validate(CutPlaneDto plane)
    {
        var namesPointOrNormal = plane.PointMm is not null || plane.NormalMm is not null;
        var namesReference = plane.PlaneRef is { Length: > 0 };

        if (plane.Base is not null)
        {
            return namesReference || namesPointOrNormal
                ? CutPlaneFormVerdict.ModesConflict
                : CutPlaneFormVerdict.BaseUnsupported;
        }

        if (plane.OffsetMm is not null)
        {
            return CutPlaneFormVerdict.OffsetWithoutBase;
        }

        return CutPlaneFormVerdict.Ok;
    }
}

/// <summary>Boolean operation kind. The numbers correspond to <c>Kompas6Constants.ksBooleanType</c>.</summary>
public enum BooleanOperation
{
    Union = 3,
    Difference = 2,
    Intersect = 1,
}

/// <summary>Boolean operation on bodies: explicit target, explicit tool list, operation kind and tool-keeping policy
/// (docs/05 SM-15).</summary> <remarks>Addressing is by references only: neither "the current window", nor "index 0",
/// nor the collection order is a target — the declared body is searched among the BodyCollection elements by IUnknown,
/// and on no match the call is refused rather than a position substituted. INVARIANT: the checks the core does NOT make
/// live in the contract — the target is not part of the tool set; the set has no repeats; the list is non-empty. The
/// core accepts a repeated reference silently (MEASURED).</remarks>
public sealed record BooleanCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Target body. Difference is computed as "target minus tools".</summary>
    public required string TargetBodyRef { get; init; }

    /// <summary>Tool bodies. A non-empty list without repeats and without the target.</summary>
    public required IReadOnlyList<string> ToolBodyRefs { get; init; }

    public required BooleanOperation Operation { get; init; }

    /// <summary>Keep the tools as separate bodies in their former place (<c>IBoolean.SaveCopyModifyObjects</c>). A copy
    /// of the target is not supported: that is a separate mode <c>SM-15.union.mode_save_base_copy</c> with priority
    /// <c>next</c>, outside the mandatory scope.</summary>
    public bool KeepTools { get; init; }

    /// <summary>Analytic expectation of the result volume, when the caller can derive it.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Splitting a body into parts by a plane. All resulting parts are kept — this is the measured behaviour of
/// <c>ISplitSolid</c>, not a chosen policy.</summary>
public sealed record SplitCommand
{
    public required string DocumentId { get; init; }

    public required string TargetBodyRef { get; init; }

    public required CutPlaneDto Plane { get; init; }

    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Cutting a body on one side of a plane (docs/05 SM-16). <remarks>The kept side is set by the sign <c>s =
/// n·(p − p₀)</c>. MEASURED correspondence: the side "in the direction of the normal" (<c>s &gt; 0</c>) is
/// <c>ICut.Direction = true</c>.</remarks>
public sealed record CutByPlaneCommand
{
    public required string DocumentId { get; init; }

    public required string TargetBodyRef { get; init; }

    public required CutPlaneDto Plane { get; init; }

    /// <summary>Kept side: <c>positive</c> — <c>s &gt; 0</c>, <c>negative</c> — <c>s &lt; 0</c>.</summary>
    public required string KeepSide { get; init; }

    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Body position transform kind.</summary>
public enum RepositionKind
{
    Translate,
    Rotate,
}

/// <summary> Translation and rotation of a body (docs/05 SM-17). Both kinds are one feature <c>IBodyReposition</c>, and
/// both are written by a homogeneous 4×4 matrix: only it writes the position. </summary> <remarks>The rotation
/// axis is given by a point and a direction, or by two distinct points — in model coordinates, mm. A degenerate axis
/// (coincident points, zero direction) is refused before COM. The angle is in degrees, the sign by the right-hand rule
/// around the axis direction.</remarks>
public sealed record RepositionCommand
{
    public required string DocumentId { get; init; }

    public required string TargetBodyRef { get; init; }

    public required RepositionKind Kind { get; init; }

    /// <summary>Translation vector, mm, model coordinates. Mandatory for <c>translate</c>.</summary>
    public IReadOnlyList<double>? VectorMm { get; init; }

    /// <summary>Point on the rotation axis, mm. Mandatory for <c>rotate</c>.</summary>
    public IReadOnlyList<double>? AxisPointMm { get; init; }

    /// <summary>Rotation axis direction. Mutually exclusive with <c>AxisPoint2Mm</c>.</summary>
    public IReadOnlyList<double>? AxisDirectionMm { get; init; }

    /// <summary>Second point of the rotation axis. Mutually exclusive with <c>AxisDirectionMm</c>.</summary>
    public IReadOnlyList<double>? AxisPoint2Mm { get; init; }

    /// <summary>Rotation angle in degrees. Mandatory for <c>rotate</c>.</summary>
    public double? AngleDeg { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Actual structure of a boolean result. There are no promises about the body count: the core represents a
/// result of several pieces as ONE body with several pieces (MEASURED: V = 18 000, <c>MultiBodyParts = true</c>, 12
/// faces for two pieces of 6).</summary>
public sealed record BooleanResultDto
{
    public required string FeatureRef { get; init; }

    public required string Operation { get; init; }

    public required bool KeepTools { get; init; }

    /// <summary>Bodies after the operation — the actual composition, not the expected one.</summary>
    public required IReadOnlyList<SolidBodyDto> ResultBodies { get; init; }

    /// <summary>Tools kept as separate bodies (an empty list if the policy consumed them).</summary>
    public required IReadOnlyList<SolidBodyDto> SavedTools { get; init; }

    /// <summary>Bodies the operation consumed.</summary>
    public required IReadOnlyList<string> ConsumedInputs { get; init; }

    /// <summary>Sum of the volumes of all document bodies after the operation.</summary>
    public required double TotalVolumeMm3 { get; init; }

    /// <summary>The sum of the individual volumes and the volume of the spatial union are different quantities and must
    /// not be mixed. Here it is exactly the sum over bodies.</summary>
    public string? VolumeNote { get; init; }

    public required long Revision { get; init; }

    public IReadOnlyList<string>? UnverifiedAspects { get; init; }

    /// <summary>Named checks of this call. The declared-expectation check is here, with
    /// <c>passed=false</c> when the declared volume was not confirmed.</summary>
    public IReadOnlyList<NamedCheck>? Checks { get; init; }

    /// <summary>Non-fatal findings the caller must not miss — a declared expectation that did
    /// not hold is the one this release publishes.</summary>
    public IReadOnlyList<string>? Warnings { get; init; }
}

/// <summary>Split result: the full list of parts, each with its own reference.</summary>
public sealed record SplitResultDto
{
    public required string FeatureRef { get; init; }

    /// <summary>All parts produced by the split, with references and volumes.</summary>
    public required IReadOnlyList<SolidBodyDto> Parts { get; init; }

    /// <summary>Document bodies that did not take part in the operation — proof of their non-involvement.</summary>
    public required IReadOnlyList<SolidBodyDto> UntouchedBodies { get; init; }

    public required double PartsVolumeSumMm3 { get; init; }

    /// <summary>Plane normal in model coordinates — the one that actually applied.</summary>
    public IReadOnlyList<double>? PlaneNormalMm { get; init; }

    public IReadOnlyList<double>? PlanePointMm { get; init; }

    public required long Revision { get; init; }

    public IReadOnlyList<string>? UnverifiedAspects { get; init; }

    /// <summary>Non-fatal findings the caller must not miss — a declared expectation that did
    /// not hold is the one this release publishes.</summary>
    public IReadOnlyList<string>? Warnings { get; init; }
}

/// <summary>Cut result: what remained and what was removed, named explicitly.</summary>
public sealed record CutByPlaneResultDto
{
    public required string FeatureRef { get; init; }

    /// <summary>The remaining body.</summary>
    public required SolidBodyDto Remaining { get; init; }

    /// <summary>The side named by the sign: <c>positive</c> — <c>s &gt; 0</c>.</summary>
    public required string KeptSide { get; init; }

    public required IReadOnlyList<double> PlaneNormalMm { get; init; }

    public required IReadOnlyList<double> PlanePointMm { get; init; }

    /// <summary>Document bodies that did not take part in the operation.</summary>
    public required IReadOnlyList<SolidBodyDto> UntouchedBodies { get; init; }

    public required long Revision { get; init; }

    public IReadOnlyList<string>? UnverifiedAspects { get; init; }

    /// <summary>Non-fatal findings the caller must not miss — a declared expectation that did
    /// not hold is the one this release publishes.</summary>
    public IReadOnlyList<string>? Warnings { get; init; }

    /// <summary> The checks the verdict rests on: addressing (material removed from the NAMED body) and the integrity
    /// of unrelated bodies. They are published separately from <see cref="UnverifiedAspects"/>, because an empty
    /// limitation list with a vanished unrelated body would read as "fully verified" — this is how a client acceptance
    /// once got a false <c>geometry_checked</c> (defect <c>CUT-PLANE-APPLIED-TO-UNNAMED-BODIES</c>). </summary>
    public IReadOnlyList<NamedCheck>? Checks { get; init; }
}

/// <summary>Reposition result: the position before and after, the volume and the body count.</summary>
public sealed record RepositionResultDto
{
    public required string FeatureRef { get; init; }

    public required string Kind { get; init; }

    public required BoundingBoxDto BboxBefore { get; init; }

    public required BoundingBoxDto BboxAfter { get; init; }

    public required double VolumeMm3 { get; init; }

    /// <summary>Document body count before and after — a position transform neither creates nor consumes
    /// bodies.</summary>
    public required int BodiesBefore { get; init; }

    public required int BodiesAfter { get; init; }

    public required IReadOnlyList<SolidBodyDto> UntouchedBodies { get; init; }

    public required long Revision { get; init; }

    public IReadOnlyList<string>? UnverifiedAspects { get; init; }
}

public sealed record ExportStepCommand
{
    public required string DocumentId { get; init; }

    public required string OutputPath { get; init; }

    /// <summary>Revision the caller read; a mismatch aborts before the converter runs.</summary>
    public required long ExpectedRevision { get; init; }
}

/// <summary>Save a part/body to STL through the documented additional-format route.</summary>
/// <remarks>DOC: <c>ksdocument3d_saveastoadditionformat.html</c> — «Сохранить модель в файле формата
/// SAT, XT, STEP, IGES, VRML, STL»; the format parameters come from
/// <c>ksDocument3D::AdditionFormatParam</c> (<c>ksadditionformatparam.html</c>). The tessellation accuracy
/// is <c>length</c> («максимально допустимое расстояние между соседними точками на расстоянии шага») and
/// <c>angle</c> (<c>ksadditionformatparam_length.html</c>, <c>ksadditionformatparam_angle.html</c>);
/// binary/text is <c>formatBinary</c> (<c>ksadditionformatparam_formatbinary.html</c>).
/// History: docs/decisions/geometry.md#stl</remarks>
public sealed record ExportStlCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Full destination path; judged by the Host path policy before any COM call.</summary>
    public required string TargetPath { get; init; }

    /// <summary>Binary (true) or text (false) STL — <c>IAdditionFormatParam.formatBinary</c>.</summary>
    public required bool Binary { get; init; }

    /// <summary>Maximum distance between adjacent tessellation points, mm — <c>IAdditionFormatParam.length</c>.</summary>
    public required double MaxEdgeLengthMm { get; init; }

    /// <summary>Maximum angular deviation of normals between adjacent points, degrees —
    /// <c>IAdditionFormatParam.angle</c>.</summary>
    public required double NormalAngleDeg { get; init; }

    /// <summary>Revision the caller read; a mismatch aborts before the converter runs.</summary>
    public required long ExpectedRevision { get; init; }
}

/// <summary>What <c>kompas_export_stl</c> actually produced, measured from the FILE rather than from the
/// converter's return value.</summary>
/// <remarks>INVARIANT: <c>SaveAsToAdditionFormat = true</c> is NOT proof of a file; the triangle count is
/// read back from the bytes on disk and its source is named, so the number cannot be mistaken for a value
/// the kernel returned. History: docs/decisions/geometry.md#stl</remarks>
public sealed record ExportStlResultDto
{
    public required string TargetPath { get; init; }

    public required long Bytes { get; init; }

    public required long TriangleCount { get; init; }

    /// <summary>How <see cref="TriangleCount"/> was obtained: <c>binary_header</c> (from the 84-byte
    /// header) or <c>text_facet_lines</c> (counting <c>facet normal</c> lines).</summary>
    public required string TriangleCountSource { get; init; }

    /// <summary>What the caller asked for.</summary>
    public required bool BinaryRequested { get; init; }

    /// <summary>What the FILE turned out to be: "binary" or "text". Read from the content, never assumed
    /// from the request — MEASURED: on the target build the kernel's <c>formatBinary</c> produces the
    /// OPPOSITE kind from what the help page states, so the flag is verified by the file.</summary>
    public required string FileKindDetected { get; init; }

    /// <summary>Whether the KEPT FILE is binary, judged from the bytes on disk: the field names the file,
    /// not the request and not the setting. MEASURED: the kernel's <c>formatBinary</c> yields the OPPOSITE
    /// kind from what the help page states, so a binary file can carry setting <c>false</c>.</summary>
    public required bool FormatBinaryWritten { get; init; }

    /// <summary>Value READ BACK from <c>IAdditionFormatParam.formatBinary</c> for the kept file: the
    /// SETTING, not the file. It may disagree with <see cref="FormatBinaryWritten"/>; the answer then
    /// carries a warning naming the measured inversion. History: docs/decisions/geometry.md#stl</summary>
    public required bool FormatBinarySettingReadBack { get; init; }

    /// <summary>Format name on the wire; always "stl".</summary>
    public required string Format { get; init; }

    /// <summary>Value written to <c>IAdditionFormatParam.length</c> and read BACK from the object, mm.</summary>
    /// <remarks>INVARIANT: this is what the parameter object holds, NOT the step the file has. MEASURED on
    /// the target build: the STL converter ignores <c>length</c>/<c>angle</c>, so the mesh step of a file
    /// does not follow them; the step read from the file is <see cref="MeshStepMm"/>.
    /// History: docs/decisions/geometry.md#stl</remarks>
    public required double AppliedLengthMm { get; init; }

    /// <summary>Value written to <c>IAdditionFormatParam.angle</c> and read BACK from the object, degrees.
    /// Not the angular accuracy of the file — see <see cref="AppliedLengthMm"/>.</summary>
    public required double AppliedAngleDeg { get; init; }

    /// <summary>Longest triangle edge read FROM THE FILE, mm — the mesh step the file actually holds. Null
    /// when no triangle was readable.</summary>
    public double? MeshStepMm { get; init; }

    /// <summary>Box of the tessellation read FROM THE FILE, mm. Null when no vertex was readable — a box
    /// of infinities would not serialise, and a box of zeros would be an invented measurement.</summary>
    public BoundingBoxDto? TriangleBox { get; init; }

    /// <summary>Box of the body measured through the documented gabarit route, mm. Null when unread.</summary>
    public BoundingBoxDto? BodyBox { get; init; }
    /// <summary>Largest per-axis difference between <see cref="TriangleBox"/> and <see cref="BodyBox"/>,
    /// mm; null when the comparison could not be made.</summary>
    public double? BoxDeviationMm { get; init; }

    /// <summary>Tolerance <see cref="BoxDeviationMm"/> is judged against: the mesh step MEASURED from the
    /// file (<see cref="MeshStepMm"/>), because a chord over one tessellation step deviates from the
    /// surface by at most that step. The requested <see cref="AppliedLengthMm"/> is used only when no step
    /// could be measured, and that fallback is named in <see cref="UnverifiedAspects"/>.</summary>
    public required double BoxToleranceMm { get; init; }

    public required VerificationLevel ReachedLevel { get; init; }

    /// <summary>Verification block of the envelope, so the level the Host publishes is the level THIS
    /// call reached rather than a substituted <c>call_returned</c>.</summary>
    public required VerificationDto Verification { get; init; }

    public required IReadOnlyList<string> UnverifiedAspects { get; init; }

    /// <summary>Non-fatal findings the Host folds into the envelope's warnings, in the same channel the
    /// extrusion's <c>warnings</c> uses.</summary>
    public IReadOnlyList<string>? Warnings { get; init; }

    public required long SourceRevision { get; init; }
}

/// <summary>Save a part or assembly to IGES through the documented additional-format route.</summary>
/// <remarks>DOC: <c>ksdocument3d_saveastoadditionformat.html</c> — «Сохранить модель в файле формата SAT,
/// XT, STEP, IGES, VRML, STL»; <c>d3formatconvtype.html</c> — <c>format_IGES = 4</c>. The answer is built
/// from the BYTES of the file, never from the converter's <c>true</c>.
/// History: docs/decisions/geometry.md#iges</remarks>
public sealed record ExportIgesCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Full destination path; the extension must be .igs or .iges, judged before any COM call.</summary>
    public required string OutputPath { get; init; }

    /// <summary>Revision the caller read; a mismatch aborts before the converter runs.</summary>
    public required long ExpectedRevision { get; init; }
}

/// <summary>What <c>kompas_export_iges</c> produced, measured from the FILE.</summary>
/// <remarks>INVARIANT: the section counts are read from the records and compared with the declaration in
/// the terminate record; a file that does not agree with itself is <c>EXPORT_FAILED</c>, not a success.
/// History: docs/decisions/geometry.md#iges</remarks>
public sealed record ExportIgesResultDto
{
    public required string OutputPath { get; init; }

    public required long ByteLength { get; init; }

    public required string Sha256 { get; init; }

    /// <summary>Entities in the directory section: two records per entity.</summary>
    public required int EntityCount { get; init; }

    public required int StartRecords { get; init; }

    public required int GlobalRecords { get; init; }

    public required int DirectoryRecords { get; init; }

    public required int ParameterRecords { get; init; }

    public required int TerminateRecords { get; init; }

    /// <summary>Units flag of global field 14; null when the field is unreadable.</summary>
    public int? UnitsFlag { get; init; }

    /// <summary>Units name of global field 15 as written; null when empty.</summary>
    public string? UnitsName { get; init; }

    /// <summary>Millimetres per unit, resolved from the flag only; null when the flag is not defined by
    /// the standard or means "see the name".</summary>
    public double? UnitsMmPerUnit { get; init; }

    public required VerificationLevel ReachedLevel { get; init; }

    public required IReadOnlyList<string> UnverifiedAspects { get; init; }

    public required long SourceRevision { get; init; }
}

public sealed record ImportStepCommand
{
    public required string ApplicationId { get; init; }
    public required string InputPath { get; init; }

    public string DesiredKind { get; init; } = "auto";

    public string? TargetPath { get; init; }

    /// <summary>P0 diagnostic mode: log every return value, null and interface type observed around the import instead
    /// of throwing at the first null. Used only by the probe.</summary>
    public bool TraceLifecycle { get; init; }
}

/// <summary>Raster snapshot of the current session's model by the documented API5 route:
/// <c>ksDocument3D.RasterFormatParam()</c> → <c>ksRasterFormatParam</c> →
/// <c>ksDocument3D.SaveAsToRasterFormat(fileName, rasterPar)</c>.</summary> <remarks>MEASURED: the two route modes are
/// MUTUALLY EXCLUSIVE — with a NON-EMPTY file name the core writes the file and <c>resultArrayBytes</c> stays null;
/// with an EMPTY file name the core returns <c>System.Byte[]</c> (PNG magic) and does NOT create a file. So "return the
/// picture" and "write the file" are two different route calls. Fields not confirmed by the probe are not part of the
/// contract.
/// History: docs/decisions/contracts.md#export-image-route</remarks>
public sealed record ExportImageCommand
{
    public required string DocumentId { get; init; }

    /// <summary>Revision read by the caller; a mismatch gives REVISION_CONFLICT before COM.</summary>
    public required long ExpectedRevision { get; init; }

    /// <summary>Format name on the wire: png, jpg, bmp or tif.</summary>
    public required string Format { get; init; }

    /// <summary>Value of <c>extResolution</c>. Not set — the member is NOT written and the core default applies
    /// (MEASURED). The response limits apply to the result in any case: an excess is refused, not squeezed.</summary>
    public int? Resolution { get; init; }

    /// <summary>Value of <c>extScale</c>. Not set — the member is not written.</summary>
    public double? Scale { get; init; }

    /// <summary>Target long side of the snapshot in pixels. Not set — 1024. Only meaningful when NEITHER
    /// <see cref="Resolution"/> NOR <see cref="Scale"/> is given: those are explicit values the server
    /// does not touch, and combining them with a target is a contradictory request (INVALID_ARGUMENT
    /// before COM). The server reaches the target in TWO passes — a probe render, then the scale computed
    /// from it — because the raster base depends on the projection of the concrete part and on the
    /// current window view, and no formula for it exists (measured, docs/04_KOMPAS_API_NOTES.md §4.66).
    /// </summary>
    public int? LongSidePx { get; init; }

    /// <summary>Where to put the file. Not set — no file is created (byte mode).</summary>
    public string? SavePath { get; init; }

    /// <summary>Whether to return the picture in the response. Default — yes.</summary>
    public bool ReturnImageContent { get; init; } = true;

    /// <summary>Projection to show in the snapshot, by published name (front, rear, up, down, left, right,
    /// isometric). Not set — the current view is captured and left untouched. Set — applied before the
    /// render and RESTORED after it, unless <see cref="KeepView"/> says otherwise.</summary>
    /// <remarks>MEASURED: switching the projection does NOT mark the document changed
    /// (<c>IKompasDocument.Changed</c> stays false). In a VISIBLE window before the first <c>SetCurrent</c>
    /// no projection answers <c>IsCurrent=true</c>, so a call without <c>keep_view=true</c> refuses BEFORE
    /// changing the view. History: docs/decisions/contracts.md#view-projection</remarks>
    public string? View { get; init; }

    /// <summary>Keep the requested projection after the snapshot instead of restoring the previous one.
    /// Default — false (restore). Only meaningful together with <see cref="View"/>. In a visible window
    /// whose current projection cannot be read, <c>keep_view=true</c> is REQUIRED: there is nothing to
    /// restore, and the call refuses rather than move the window silently.</summary>
    public bool KeepView { get; init; }

    /// <summary>Hide the document's auxiliary geometry for the picture and put the previous value back
    /// afterwards. Default — false: nothing is touched, the snapshot shows what the window shows.
    /// The value is READ before it is written and restored in the call's <c>finally</c>, so a refused
    /// snapshot does not cost the caller the flag; an unread value refuses instead of hiding.
    /// DOC: <c>ksdocument3d_hideallauxiliarygeom.html</c> («Получить свойство», «Установить свойство»);
    /// <c>ksdocument3d_hideincomponentsmode.html</c> — the flag's scope depends on that toggle, and the
    /// answer names the scope it acted on. LIMIT: 3D documents only — <c>ksDocument2D</c> has no such
    /// member, so a drawing is refused by name.
    /// History: docs/decisions/adapter-core.md#aux-visibility</summary>
    public bool HideAuxiliary { get; init; }
}

/// <summary>Raster snapshot result. The dimensions are READ FROM THE HEADER, not taken from the request: the parameter
/// says what was asked for, the header says what came out.</summary>
public sealed record ExportImageResultDto
{
    public required string Format { get; init; }

    public required string MimeType { get; init; }

    /// <summary>Dimension from the header; null — not read (JPG and TIF dimensions are not parsed).</summary>
    public int? PixelWidth { get; init; }

    public int? PixelHeight { get; init; }

    /// <summary>Which route produced the size: <c>explicit</c> (the caller passed resolution/scale) or
    /// <c>auto_two_pass</c> (the server took a probe render and computed the scale from it).</summary>
    public string? Sizing { get; init; }

    /// <summary>Long side of the PROBE render in pixels, when the server sized the snapshot itself; null
    /// otherwise. Published because the computed scale is derived from it — without it the number in
    /// <see cref="AppliedScale"/> cannot be checked by the caller.</summary>
    public int? ProbeLongSidePx { get; init; }

    /// <summary>The <c>extScale</c> actually written, when the server computed it.</summary>
    public double? AppliedScale { get; init; }

    /// <summary>The target long side the server aimed at (the caller's or the default 1024).</summary>
    public int? TargetLongSidePx { get; init; }

    /// <summary>Why the result missed the target or was clamped; null when nothing needed saying.</summary>
    public string? SizingNote { get; init; }

    /// <summary>Artifact size in bytes — MEASURED, not derived from the request.</summary>
    public required long BytesCount { get; init; }

    /// <summary>Path of the written file; null — no file was requested.</summary>
    public string? SavePath { get; init; }

    /// <summary>By which route mode the artifact was obtained: <c>memory</c> (empty file name, bytes in the response)
    /// or <c>file</c> (non-empty name, file on disk). Named because these are different core calls.</summary>
    public required string RasterRoute { get; init; }

    /// <summary>The file was written FROM THE SAME bytes that came back in the response (one render, not
    /// two).</summary>
    public bool? SavePathFromMemory { get; init; }

    /// <summary>View state: which projection was requested and what the collection reported back.</summary>
    public required string ViewNote { get; init; }

    /// <summary>Projection the CALLER asked for by name; null — the current view was captured.</summary>
    public string? RequestedView { get; init; }

    /// <summary>Projection SWITCHED TO, read back from the kernel after the change; null — not applied
    /// (no view requested, or the document carries no entry of that type). This is a measurement, not the
    /// echo of the request: the field names the type the collection reported as current.</summary>
    public string? AppliedView { get; init; }

    /// <summary>Projection the document showed BEFORE the change, read back by type; null — not read.
    /// MEASURED: in a visible window before the first <c>SetCurrent</c> this is always null, and a call
    /// asking for a switch WITHOUT <c>keep_view=true</c> is refused before the view changes, so a null
    /// here never means "the window was moved anyway".</summary>
    public string? PreviousView { get; init; }

    /// <summary>Whether the previous projection was restored after the snapshot.</summary>
    public bool? ViewRestored { get; init; }

    /// <summary>How many projections were read looking for the CURRENT one (<c>IsCurrent</c> plus the
    /// type of each entry): the number of read attempts the answer is based on.</summary>
    public int? ViewReadAttempts { get; init; }

    /// <summary>How many of those reads REFUSED (a COM failure or an unreadable type): "no current
    /// projection" and "the read failed" are different facts, and this number separates them.</summary>
    public int? ViewReadFailures { get; init; }

    /// <summary>What the read of the current projection established: <c>current_projection_named</c> (a
    /// current projection was read and the document carries its published name), <c>no_current_projection</c>
    /// (none reported <c>IsCurrent=true</c>), <c>read_failed</c> (every read refused) or
    /// <c>unpublished_current_projection</c> (a type was read with no published name, so it cannot be
    /// restored by name).</summary>
    public string? ViewCause { get; init; }

    /// <summary>Value of the collection's <c>viewProjectionScheme</c> — the document's orientation
    /// scheme, read alongside the projection type.</summary>
    public long? ViewProjectionScheme { get; init; }

    /// <summary>The flag the call found before the snapshot; null — <c>hide_auxiliary</c> was not asked
    /// for (or the read refused, in which case the call itself refused).</summary>
    public bool? AuxiliaryHiddenBefore { get; init; }

    /// <summary>The flag as read back while the snapshot was taken; null — not asked for.</summary>
    public bool? AuxiliaryHiddenDuring { get; init; }

    /// <summary>What the flag acts on, read from <c>hideInComponentsMode</c>: <c>document</c> — the
    /// document's own auxiliary geometry; <c>insertions</c> — that of the assembly's insertions; null —
    /// not read. DOC: <c>ksdocument3d_hideincomponentsmode.html</c>.</summary>
    public string? AuxiliaryScope { get; init; }

    /// <summary>Whether the flag was put back and the read-back confirms it; null — no restore was
    /// needed.</summary>
    public bool? AuxiliaryRestored { get; init; }

    /// <summary>What was done with the flag, or why nothing was: one sentence, never empty.</summary>
    public string AuxiliaryNote { get; init; } = string.Empty;

    /// <summary>The kernel's own «документ изменён» flag before the hide and after the restore
    /// (<c>IKompasDocument.Changed</c>); null — <c>hide_auxiliary</c> was not asked for, or not read.</summary>
    public bool? DocumentChangedBefore { get; init; }

    public bool? DocumentChangedAfter { get; init; }

    /// <summary>base64 of the picture. The Host moves it into an image block and REMOVES it from the
    /// structure.</summary>
    public string? ImageBase64 { get; init; }

    /// <summary>SHA-256 of the bytes the response carries, lowercase hex — the same hash a caller gets
    /// by hashing the file named in <see cref="SavePath"/>.</summary>
    public string? Sha256 { get; init; }

    /// <summary>When the snapshot was taken, UTC, ISO 8601 with <c>Z</c>. Read from the clock of the
    /// call that produced the bytes, not from the file's modification time.</summary>
    public string? CapturedAt { get; init; }

    public required VerificationLevel ReachedLevel { get; init; }

    public required IReadOnlyList<string> UnverifiedAspects { get; init; }
}


/// <summary>Deliberate unit experiment (spec 1.10 / G08): draw known geometry, read it back every way.</summary>
public sealed record UnitProbeCommand
{
    public required string ApplicationId { get; init; }

    public required double KnownLengthMm { get; init; }

    public required double KnownRadiusMm { get; init; }
}

public sealed record UnitProbeResult
{
    public required double KnownLengthMm { get; init; }

    public required double KnownRadiusMm { get; init; }

    /// <summary>Raw, unconverted readings keyed by API call. Conversions live in the adapter.</summary>
    public required IReadOnlyDictionary<string, double?> RawReadings { get; init; }

    public required IReadOnlyDictionary<string, string?> Observations { get; init; }

    public required IReadOnlyList<string> ConfirmedScales { get; init; }

    public required IReadOnlyList<string> UnverifiedAspects { get; init; }
}

// The assembly-domain contracts live in AssemblyCommands.cs (order C1).
// History: docs/decisions/contracts.md#assembly-domain-contracts
/// <summary>Feature row returned to the Host (spec 2.5).</summary>
public sealed record FeatureRowDto
{
    public required string FeatureRef { get; init; }

    public required string Type { get; init; }

    public required string Name { get; init; }

    public required bool State { get; init; }

    public string? PersistentId { get; init; }

    public IReadOnlyList<string> Dependencies { get; init; } = Array.Empty<string>();

    /// <summary>Reference to the sketch this feature is built on, when it is an extrusion and the sketch can be read
    /// back through <c>GetSketch()</c>. Null for feature families without a sketch and when the read-back
    /// fails.</summary> <remarks>This closes the long-standing <c>sketch_reference_not_resolved</c> gap: before it, a
    /// sketch that arrived with a reopened document could be neither named nor edited, because nothing handed the
    /// caller a reference to it. It is a plain reference minted against the current revision, so the usual staleness
    /// rules apply unchanged (it dies on the next rebuild like any other handle).
    /// History: docs/decisions/contracts.md#sketch-ref-readback</remarks>
    public string? SketchRef { get; init; }

    /// <summary>Family the row belongs to, published ONLY where the read side recognises it without
    /// opening the definition — today the thread designation (SM-08), which lives in the tree collection
    /// 58 rather than among the operations. Null elsewhere, not a guess.</summary>
    public string? Family { get; init; }
}

/// <summary>Body row returned to the Host.</summary>
public sealed record BodyRowDto
{
    public required string BodyRef { get; init; }

    public required string Kind { get; init; }

    public required BoundingBoxDto Bbox { get; init; }

    public required int FaceCount { get; init; }

    public required int EdgeCount { get; init; }

    /// <summary>Visibility state as the kernel reports it (<c>IBody7.Hidden</c>): TRUE — hidden, FALSE —
    /// shown. Null means NOT READ (the body does not transfer to API7 or the read refused), never "shown".
    /// DOC: <c>ibody7_hidden.html</c>. History: docs/decisions/adapter-core.md#object-visibility</summary>
    public bool? Hidden { get; init; }
}

public sealed record FaceRowDto
{
    public required string FaceRef { get; init; }

    public required string SurfaceType { get; init; }

    /// <summary>Area in mm²; <c>null</c> means NOT READ — a brief row does not read it at all, and a
    /// failed read is named in the notes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? AreaMm2 { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? CenterMm { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? NormalAtCenter { get; init; }

    /// <summary>Radius of a cylindrical face, mm; null for non-cylindrical ones.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RadiusMm { get; init; }

    /// <summary>Extent of a cylindrical face along the axis, mm; not the operation depth.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? HeightMm { get; init; }

    /// <summary>Axis direction of a cylindrical face (from placement, not from GetAxis).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? AxisMm { get; init; }

    /// <summary>Whether the normal read was ambiguous. <c>null</c> means the normal was NOT read (a brief
    /// row) — neither "reliable" nor "ambiguous" is claimed then.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? NormalAmbiguous { get; init; }
}

public sealed record EdgeRowDto
{
    public required string EdgeRef { get; init; }

    public required string CurveType { get; init; }

    /// <summary>Length in mm; <c>null</c> means NOT READ — a brief row does not read it at all.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LengthMm { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IReadOnlyList<double>>? VerticesMm { get; init; }

    /// <summary>Circle/arc parameters when analytically recovered, mm.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RadiusMm { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? CenterMm { get; init; }
}

/// <summary>Where the Worker put a file and what it verified about it.</summary>
public sealed record ExportResultDto
{
    public required string OutputPath { get; init; }

    public required long ByteLength { get; init; }

    public required string Sha256 { get; init; }

    /// <summary>Schema string of the <c>FILE_SCHEMA</c> header entry, as written in the file; null —
    /// the header was not read (<c>schema_not_found</c> in <see cref="UnverifiedAspects"/>).</summary>
    public string? Schema { get; init; }

    /// <summary>Length unit of the file's context, canonical name: <c>mm</c> for
    /// <c>SI_UNIT(.MILLI.,.METRE.)</c>, the name of a conversion-based unit otherwise. Null — not found
    /// (<c>units_not_read</c>), never a default.</summary>
    public string? Units { get; init; }

    /// <summary>Number of B-rep solid entities in the file: one per body for a part.</summary>
    public int? UniqueSolids { get; init; }

    /// <summary>Number of occurrences: one per body for a part, the count of
    /// <c>NEXT_ASSEMBLY_USAGE_OCCURRENCE</c> for an assembly (null when the file has none).</summary>
    public int? InstanceCount { get; init; }

    public required VerificationLevel ReachedLevel { get; init; }

    public required IReadOnlyList<string> UnverifiedAspects { get; init; }

    public required long SourceRevision { get; init; }
}

/// <summary>What an import actually created — the question the historical attempt could not answer.</summary>
public sealed record ImportResultDto
{
    public required IReadOnlyList<string> CreatedDocumentIds { get; init; }

    public required IReadOnlyList<DocumentKind> CreatedDocumentKinds { get; init; }

    public required int BodyCount { get; init; }

    public required int ComponentCount { get; init; }

    public required VerificationLevel ReachedLevel { get; init; }

    public required IReadOnlyList<string> UnverifiedAspects { get; init; }

    /// <summary>Step-by-step record of returns/nulls when <see cref="ImportStepCommand.TraceLifecycle"/> is
    /// set.</summary>
    public IReadOnlyList<string> Trace { get; init; } = Array.Empty<string>();

    /// <summary>The read document kind against the caller's <c>desired_kind</c>: a FAILED check on a
    /// mismatch, <c>null</c> when <c>auto</c> declared no expectation. A mismatch never refuses the
    /// import: the document is open and named in <see cref="CreatedDocumentIds"/>.</summary>
    public NamedCheck? DesiredKindCheck { get; init; }
}

/// <summary>Sweep: a flat closed profile is carried along a continuous path (docs/05 SM-04).</summary>
/// <remarks>INVARIANT: the document comes from the PROFILE, not a separate field, so a reference from a foreign part
/// cannot enter the mutation. DOC: API5 page <c>ksbaseevolutiondefinition.html</c> gives the composition. MEASURED: the
/// path holder is cast to <c>ksEntityCollection</c> and <c>Add(sketch)</c> returns <c>True</c>; a path break is a
/// <b>refusal</b>. The orthogonality mode must be checked ON AN ARC: on a straight path <see
/// cref="SweepShiftMode.Parallel"/> and <see cref="SweepShiftMode.Orthogonal"/> give one body, on an R50/90° arc they
/// differ.
/// History: docs/decisions/contracts.md#sweep-route-b5</remarks>
public sealed record SweepCommand
{
    /// <summary>Profile sketch: an explicit <c>sketch:</c> reference. It also sets the document.</summary>
    public required string SketchRef { get; init; }

    /// <summary>Path sketch: an explicit <c>sketch:</c> reference. It must lie in the SAME part.</summary>
    public required string PathRef { get; init; }

    /// <summary> Kind of section motion along the path. Default <see cref="SweepShiftMode.Orthogonal"/>: this is the
    /// documented behaviour «плоскость образующей ортогональна направляющей», and it is what gives <c>S × L</c>.
    /// </summary>
    public SweepShiftMode ShiftMode { get; init; } = SweepShiftMode.Orthogonal;

    /// <summary>Analytic expectation of the volume AFTER the operation. Without it only the read-back of the parameters
    /// is confirmed, and the result is honestly marked as unproven geometry.</summary>
    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Loft: the body is built on an ordered set of sections (docs/05 SM-05).</summary> <remarks>DOC: the route is
/// API7 — the mandatory row <c>SM-05.base.mode_couplings</c> requires section correspondence chains, and API5 has none.
/// Sections are set by <c>ILoft.Sketchs</c> of type <c>VARIANT</c> («массив <c>SAFEARRAY</c> объектов <c>LPDISPATCH</c>»).
/// MEASURED: <c>AddCoupling()</c> returns <c>KompasAPI7.CouplingClass</c>. The volume is the truncated-pyramid formula
/// <c>V = h/3 · (A₁ + A₂ + √(A₁A₂))</c>, not "average area × height".
/// History: docs/decisions/contracts.md#loft-route-b5</remarks>
public sealed record LoftCommand
{
    /// <summary>Part document: a section set has no single "support" object, unlike a profile.</summary>
    public required string DocumentId { get; init; }

    /// <summary>Sections IN THE ORDER of connection. At least two: a body is not built from a single section. Sketches,
    /// contours, spatial curves and faces — the composition is declared by the SDK help
    /// (<c>iloft_propers.html</c>).</summary>
    public required IReadOnlyList<string> SectionRefs { get; init; }

    /// <summary>Build method at the extreme sections — <c>ILoft.BuildingType(BeginSection)</c>. The values are
    /// documented by the page <c>ksloftbuildingtype.html</c>; <c>Auto</c> is confirmed by measurement
    /// (<c>BuildingType(true) = 0</c> and <c>BuildingType(false) = 0</c> for a just-created feature, i.e. <c>ksLoftAuto
    /// = 0</c>).</summary>
    public LoftBuilding Building { get; init; } = LoftBuilding.Auto;

    /// <summary> Close the path — <c>ILoft.Closed</c>. The write and the read-back are MEASURED (written
    /// <c>false</c>, read <c>False</c>). The difference from a "closed shell": here it is the <b>path joining the
    /// sections</b> that closes, not the body. </summary>
    public bool Closed { get; init; }

    /// <summary>Section correspondence chains — what makes the mandatory row <c>SM-05.base.mode_couplings</c> different
    /// from "just a body through sections".</summary>
/// <remarks>DOC: <c>iloft_addcoupling.html</c> — <c>AddCoupling()</c> → <c>ICoupling</c>; <c>icoupling_count.html</c> —
/// <c>Count</c> is «Количество сечений в цепочке». MEASURED: an explicit correspondence <b>replaces</b> the automatic
/// one; the offset is in mm (not a fraction). The chain is set BEFORE the first <c>Update()</c>.
/// History: docs/decisions/contracts.md#loft-couplings-create</remarks>
    public IReadOnlyList<LoftCoupling> Couplings { get; init; } = Array.Empty<LoftCoupling>();

    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary> Section correspondence chain: one offset per EACH section, in the order of <see
/// cref="LoftCommand.SectionRefs"/>. The number of offsets must match the number of sections — checked by
/// <c>ICoupling.Count</c> («количество сечений в цепочке»). </summary>
public sealed record LoftCoupling
{
    /// <summary> Offsets along the section contours, mm — <c>ICoupling.PositionOffset(Index)</c>, where <c>Index</c> is
    /// the section index in the chain. Zero means the start of the contour and reproduces the automatic correspondence.
    /// </summary>
    public required IReadOnlyList<double> OffsetsMm { get; init; }
}

/// <summary>Shell: a cavity of the given thickness is subtracted from the body, optionally with faces removed (docs/05
/// SM-13).</summary> <remarks>MEASURED on BOTH APIs: an empty face list does NOT give a closed shell, so an empty face
/// list is <b>refused before COM</b>. DOC: <c>ksshelldefinition_thintype.html</c> — «<c>TRUE</c> — внутрь, <c>FALSE</c>
/// — наружу» for API5. INVARIANT: the half types differ — API7 <c>ThinType</c> is <c>long</c> (interop
/// <c>ksDirectionTypeEnum</c>), API5 <c>thinType</c> is <c>bool</c>.
/// History: docs/decisions/contracts.md#shell-route-b5</remarks>
public sealed record ShellCommand
{
    public required string DocumentId { get; init; }

    /// <summary> Faces removed before the wall is formed — <c>face:</c> references. The list must be <b>non-empty</b>:
    /// an empty one does not give a closed shell (MEASURED on both APIs), and such a call is refused with a named
    /// refusal before touching COM. </summary>
    public IReadOnlyList<string> FaceRefs { get; init; } = Array.Empty<string>();

    /// <summary>Wall thickness, mm. Strictly greater than 0.</summary>
    public required double ThicknessMm { get; init; }

    /// <summary>Wall formation direction. The correspondence is MEASURED, see the type description.</summary>
    public ShellThinDirection ThinDirection { get; init; } = ShellThinDirection.Inward;

    /// <summary>Tangent faces — <c>IShell.SetFaces(Faces, TangentFaces)</c> in API7.</summary> <remarks>The parameter
    /// is <b>declared</b> because an undeclared parameter is invisible to the product: <c>additionalProperties:
    /// false</c> would reject the call before COM, reading as "not supported". But <c>true</c> is <b>refused with a
    /// named refusal</b> rather than silently ignored: API5 <c>ksShellDefinition</c> has no "tangent faces" member, and
    /// this tool's route is API5. The mode <c>SM-13.shell.mode_tangent_faces</c> is outside the mandatory scope, so the
    /// bound is named.
    /// History: docs/decisions/contracts.md#shell-tangent-faces</remarks>
    public bool TangentFaces { get; init; }

    public double? ExpectedVolumeMm3 { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Rib: a stiffening rib built on an open sketch chain (docs/05 SM-14).</summary> <remarks>DOC:
/// <c>ksribdefinition.html</c> — the definition comes from <c>ksEntity::GetDefinition</c>; members used here are
/// <c>SetSketch</c>, <c>side</c>, <c>angle</c>, <c>index</c> and <c>SetThinParam(thinType, normal, reverse)</c>.
/// MEASURED: the entity <c>NewEntity(44)</c> returns enters the tree only after <c>Create()</c>.
/// INVARIANT: <c>Create() = true</c> is "accepted" — the volume is compared with the chain's area times the
/// thickness, and a call that leaves the body unchanged is refused.
/// LIMIT: <c>body</c> is refused when set — the definition has no body member.
/// History: docs/decisions/ribs.md#rib-tool</remarks>
public sealed record RibCommand
{
    /// <summary>The chain sketch: an explicit <c>sketch:</c> reference. It also sets the document.</summary>
    public required string SketchRef { get; init; }

    /// <summary>Rib position — <c>ksRibDefinition.side</c>: 0 left, 1 right. MEASURED: the value counts from
    /// the DIRECTION OF THE CURVE, and only one of the two builds on a given chain, so the field is passed as
    /// given and success is confirmed by volume. 2 up and 3 down are REFUSED by name: they build on neither of
    /// the two measured geometries where 0 and 1 build. <c>LIMIT</c> — the enum is documented, the route is not.
    /// History: docs/decisions/ribs.md#side-enum</summary>
    public int Side { get; init; }

    /// <summary>Rib thickness, mm — <c>SetThinParam(thinType, thickness, reverse)</c>. Strictly positive.</summary>
    public required double ThicknessMm { get; init; }

    /// <summary>Symmetric thickness — <c>SetThinParam(2, t, t)</c>, i.e. <c>dtBoth</c>: material on BOTH
    /// sides of the sketch plane. False is <c>dtNormal</c>, one side.</summary> <remarks>DOC:
    /// <c>direction_type.html</c> — 0 <c>dtNormal</c>, 2 <c>dtBoth</c>. MEASURED: <c>dtBoth</c> gives exactly
    /// twice the <c>dtNormal</c> increase at the same thickness and the same bounding box.
    /// History: docs/decisions/ribs.md#thickness</remarks>
    public bool Symmetric { get; init; }

    /// <summary>Draft angle of the rib faces, degrees — <c>ksRibDefinition.angle</c>. MEASURED: a draft ADDS
    /// material (6 mm rib: 2400 mm³ at 0°, 2663.389 at 2°, 3059.881 at 5°), so an expectation built on "the rib
    /// narrows" would call a working route broken.</summary>
    public double DraftAngleDeg { get; init; }

    /// <summary>Guiding segment of the draft — <c>ksRibDefinition.index</c>, zero-based. DOC:
    /// <c>ksribdefinition_index.html</c> — «0 — первое ребро эскиза, 1, 2… — последующие».</summary>
    public int SegmentIndex { get; init; }

    /// <summary>Target body. Declared so the field is visible to the caller, and REFUSED when set: the API5
    /// definition carries no body member, so accepting it would claim a target that was never honoured.
    /// </summary>
    public string? BodyRef { get; init; }

    public required long ExpectedRevision { get; init; }
}

/// <summary>Rib result.</summary>
public sealed record RibResult(
    ReferenceDto? FeatureRef,
    int Side,
    double ThicknessMm,
    double DraftAngleDeg,
    int SegmentIndex,
    double? ContourAreaMm2,
    double? ExpectedVolumeMm3,
    double? VolumeAddedMm3,
    int BodyCount,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    RibDto? Parameters,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Rib parameters read FROM THE MODEL. Every field is nullable: an empty one means "not read", not
/// zero — the read-back of the parameters is what tells "the edit applied" from "the call returned".</summary>
public sealed record RibDto(
    int? Side,
    double? AngleDeg,
    int? SegmentIndex,
    string? ThinType,
    double? NormalThicknessMm,
    double? ReverseThicknessMm,
    string? SketchRef);

/// <summary>Sweep result.</summary>
public sealed record SweepResult(
    ReferenceDto? FeatureRef,
    string ShiftMode,
    int SectionCount,
    int PathPartCount,
    double? PathLengthMm,
    int BodyCount,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? Warnings = null);

/// <summary>What a tube-element operation does to material.</summary>
public enum PipeElementOperation
{
    /// <summary>Adds a separate body (<c>ksOperationNewBody</c>).</summary>
    NewBody,

    /// <summary>Removes material from the part (<c>ksOperationCut</c>).</summary>
    Cut,

    /// <summary>Joins the tube with existing material (<c>ksOperationUnion</c>).</summary>
    Union,
}

/// <summary>Tube element by a sketch trajectory or one straight body edge (SM-06).</summary>
/// <remarks>ROUTE: <c>IModelContainer.PipeElements.Add()</c> through the typed twin of the installed
/// <c>kAPI7.tlb</c>; the API5 tree number of the finished feature is 673. The shipped interop declares
/// neither the pipe collection nor its interfaces. Success is read from the feature and measured on
/// geometry, never inferred from <c>Update()=true</c>. History: docs/decisions/part-ops.md#pipe-element</remarks>
public sealed record PipeElementCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary>Sketch trajectory. Exactly one of <see cref="PathRef"/> and <see cref="EdgeRefs"/>.</summary>
    public string? PathRef { get; init; }

    /// <summary>One straight edge of the body. Confirmed by the twin measurement for a new body only.</summary>
    public IReadOnlyList<string>? EdgeRefs { get; init; }

    public required double OuterDiameterMm { get; init; }

    /// <summary>Inner diameter; null or zero means a solid tube.</summary>
    public double? InnerDiameterMm { get; init; }

    public required PipeElementOperation Operation { get; init; }

    public double? ExpectedVolumeMm3 { get; init; }
}

/// <summary>The tube element read from the model, its geometry checks and the measured state change.</summary>
public sealed record PipeElementResult(
    ReferenceDto FeatureRef,
    string Operation,
    string BuildingType,
    string OperationResult,
    double OuterDiameterMm,
    double InnerDiameterMm,
    double PathLengthMm,
    double? ExpectedVolumeMm3,
    double? VolumeBeforeMm3,
    double? VolumeAfterMm3,
    double? VolumeDeltaMm3,
    int BodyCountBefore,
    int BodyCountAfter,
    int FaceCountBefore,
    int FaceCountAfter,
    int PipeCountBefore,
    int PipeCountAfter,
    IReadOnlyList<double> MeasuredOuterDiametersMm,
    IReadOnlyList<double> MeasuredInnerDiametersMm,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Remove one or more bodies of a part by the documented remover operation (SM-25).</summary>
/// <remarks>ROUTE: <c>ISurfaceContainer.BodySurfaceRemovers.Add()</c> through the typed twin of the
/// installed <c>kAPI7.tlb</c>; <c>DeletingObjects</c> takes <c>IBody7</c> objects. Success is read from the
/// body list, never from <c>Update()=true</c>. History: docs/decisions/part-ops.md#remove-body</remarks>
public sealed record RemoveBodyCommand
{
    public required string DocumentId { get; init; }

    public required long ExpectedRevision { get; init; }

    /// <summary><c>body:</c> references of THIS document; the set is a full replacement of what the
    /// operation removes.</summary>
    public required IReadOnlyList<string> BodyRefs { get; init; }

    /// <summary>Explicit consent to remove bodies that have features built on or after them.</summary>
    public bool ConfirmDependents { get; init; }
}

/// <summary>A body as it was before removal: volume, box and topology counts.</summary>
public sealed record RemovedBodyDto(
    string BodyRef,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    int? FaceCount,
    int? EdgeCount);

/// <summary>A body that remained after removal, with its NEW reference.</summary>
public sealed record RemainingBodyDto(
    string BodyRef,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    int FaceCount,
    int EdgeCount);

/// <summary>A model feature whose kernel error was read after removal.</summary>
public sealed record ErroredFeatureDto(
    string Name,
    string? FeatureRef,
    int ObjectError,
    bool NewError);

/// <summary>Result of removing chosen bodies of a part.</summary>
public sealed record RemoveBodyResult(
    ReferenceDto FeatureRef,
    IReadOnlyList<RemovedBodyDto> RemovedBodies,
    IReadOnlyList<RemainingBodyDto> RemainingBodies,
    IReadOnlyList<ErroredFeatureDto> FeaturesWithError,
    int BodyCountBefore,
    int BodyCountAfter,
    double? VolumeBeforeMm3,
    double? VolumeAfterMm3,
    IReadOnlyList<string> CandidateDependents,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Loft result.</summary>
public sealed record LoftResult(
    ReferenceDto? FeatureRef,
    string Building,
    bool Closed,
    int SectionCount,
    int? CouplingCount,
    IReadOnlyList<LoftCouplingDto>? Couplings,
    int BodyCount,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Shell result.</summary>
public sealed record ShellResult(
    ReferenceDto? FeatureRef,
    double ThicknessMm,
    string ThinDirection,
    int RemovedFaceCount,
    int BodyCount,
    double? VolumeMm3,
    BoundingBoxDto? BoundsMm,
    VerificationDto Verification,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string>? Warnings = null);

/// <summary>Sweep parameters read from the model. All fields are nullable: an empty field means "NOT READ", not
/// zero.</summary>
public sealed record SweepDto(
    string? ShiftMode,
    int? SectionCount,
    int? PathPartCount,
    double? PathLengthMm);

/// <summary> A correspondence chain read <b>FROM THE MODEL</b> — not a retelling of the request. An element of <see
/// cref="OffsetsMm"/> is <c>null</c> if the offset on that section could not be read: "not read" differs from zero.
/// <see cref="SectionCount"/> is <c>ICoupling.Count</c>, «количество сечений в цепочке»; <c>null</c> means the chain
/// size was not read either. </summary>
public sealed record LoftCouplingDto(int? SectionCount, IReadOnlyList<double?> OffsetsMm);

/// <summary>Loft parameters read from the model.</summary> <remarks><see cref="SectionRefs"/> — SECTIONS AS REFERENCES,
/// derived from the feature definition (<c>ksBaseLoftDefinition.Sketches()</c> /
/// <c>ksBossLoftDefinition.Sketches()</c>, returning <c>ksEntityCollection</c>), not saved since creation. A loft edit
/// changes ONLY the section set (<c>kompas_update_feature</c>, field <c>section_refs</c>); <c>kompas_list_features</c>
/// returns only shaping elements, so two sketches and one loft show ONE row. Without this field, editing an existing
/// loft is inexpressible after <c>save → close → reopen</c>.
/// History: docs/decisions/contracts.md#loft-read-section-refs</remarks>
public sealed record LoftDto(
    string? Building,
    bool? Closed,
    int? SectionCount,
    int? CouplingsCount,
    IReadOnlyList<LoftCouplingDto>? Couplings = null,
    IReadOnlyList<string>? SectionRefs = null);

/// <summary>Shell parameters read from the model.</summary> <remarks><see cref="RemovedFaceRefs"/> — REMOVED FACES AS
/// REFERENCES, derived from the feature definition (<c>ksShellDefinition.FaceArray()</c> → <c>ksEntityCollection</c>),
/// like <see cref="LoftDto.SectionRefs"/>: the set of removed faces is the edit input, and without a reference to the
/// faces removed BY THE FEATURE ITSELF a repeated set edit after a mutation is inexpressible. Such faces are ABSENT
/// from the body topology, so <c>kompas_read_topology</c> has nothing to take them from.
/// History: docs/decisions/contracts.md#shell-read-face-refs</remarks>

/// <summary>Draft parameters read from the model. An empty field means "not read", not zero.</summary>
/// <remarks>INVARIANT: <c>DirectionFlag</c> is the PRODUCT flag the model holds; the side relative to the
/// body is not derived here, because the base of a built feature does not answer an object whose
/// orientation this route reads.
/// History: docs/decisions/adapter-features.md#draft-edit-and-plane-base</remarks>
public sealed record DraftDto(
    double? AngleDeg,
    bool? DirectionFlag,
    int? FaceCount,
    string? BaseKind,
    bool? Reverse = null,
    int? BaseLineEdgeCount = null);

/// <summary>Thread designation parameters read from the model. An empty field means "not read", not zero.</summary>
/// <remarks>INVARIANT: <c>Internal</c> is read-only in the product (<c>IThreadsParameters</c>), so it is never
/// an input of <c>kompas_create_thread</c> or of an edit — it is reported as the model holds it.
/// History: docs/decisions/adapter-features.md#thread-route</remarks>
public sealed record ThreadDto(
    double? NominalDiameterMm,
    double? PitchMm,
    double? LengthMm,
    bool? Internal,
    bool? LeftHand,
    bool? AutoDiameter,
    bool? AutoLength,
    string? BaseKind,
    string? Designation = null,
    string? Standard = null,
    IReadOnlyList<IReadOnlyList<double>>? LimitPoints = null);

public sealed record ShellDto(
    double? ThicknessMm,
    string? ThinDirection,
    int? RemovedFaceCount,
    IReadOnlyList<string>? RemovedFaceRefs = null);
