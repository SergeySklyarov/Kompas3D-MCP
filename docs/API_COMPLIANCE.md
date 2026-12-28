# Соответствие MCP официальной документации КОМПАС-3D, аудит на сборке 24.0.7.2919

Артефакт: `docs/API_COMPLIANCE.json` (машинный) и этот файл, ПОРОЖДЁННЫЙ из него. Вручную не правится: правится источник, потом перегенерируется.

Дата сборки аудита: 2026-12-28T18:58:25+01:00, часы машины +01:00.

## 1. Что измерено

- Целевая версия: КОМПАС-3D v24, сборка 24.0.7.2919 (версия файла зарегистрированной установки); версия из отчёта приёмки: 24.0.7.0 (поле `kompas_version` отчёта приёмки); `KOMPAS.Exe` sha256 `13e9913bc8115828914abca3353060279a41043e3543354dbabf964f7fce6756`.
- Документация: https://help.ascon.ru/KOMPAS_SDK/24/ru-RU/, прочитано по проводу; интерфейсов 197, маршрутов 981.
- Измеряемая сборка: `delivery`; поставка 0.25.1, коммит 41172c7 из штампа сборки; путь `artifacts/publish-v0.25.1-41172c7`; `KompasMcp.Host.dll` sha256 `c54c1f5f826e59ffb33c808326b0341a4411a90ff3a47d9244f29ba59d2a0af6`.

## 2. Сверка полноты

| Показатель | Значение |
|---|---|
| tools_on_wire | 14 |
| schemas_on_disk | 150 |
| tools_with_schema | 11 |
| schemas_matching_wire_by_property_names | 11 |
| schemas_matching_wire_by_shape | 11 |
| matrix_rows | 261 |
| catalog_modes_and_variants | 245 |
| com_routes | 1023 |
| com_routes_confirmed_by_documentation | 981 |
| com_routes_confirmed_over_wire | 981 |
| com_routes_confirmed_from_mirror | 0 |
| com_routes_unconfirmed | 0 |
| com_routes_confirmed_by_name | 5 |
| documentation_column_complete | True |
| documentation_routes_unmeasured | 0 |
| object_type_constants_checked | 15 |
| object_type_constants_mismatched | 1 |
| rows_claiming_verified | 257 |
| rows_verified_without_any_linked_row | 0 |
| rows_verified_contradicted_by_fail | 0 |
| rows_action_without_dedicated_row | 47 |
| rows_actions_without_required_calls | 55 |
| rows_status_lowered_by_unsupported_actions | 55 |
| acceptance_rows | 2687 |
| acceptance_calls_journal | 24131 |
| acceptance_rows_with_call_window | 2687 |
| required_of_mismatches_matrix_vs_profile | 18 |
| dependency_verdict_control_proved | None |

Инструментов без присутствия в записях покрытия: 3.
Инструментов вне профилей по природе (названный класс): 7 - `kompas_acquire_session` (захват сеанса вторым клиентом - владение сеансом, а не режим); `kompas_capabilities` (что реально поддержано на этой установке - служебный отчёт); `kompas_connect` (подключение к уже запущенному КОМПАС - владение сеансом, а не режим); `kompas_disconnect` (отсоединение от КОМПАС - владение сеансом, а не режим); `kompas_health` (состояние сервера (в том числе разрыв связи) - служебный отчёт); `kompas_release_session` (освобождение сеанса - владение сеансом, а не режим); `kompas_session_status` (состояние сеанса и владельца - владение сеансом, а не режим).
Классы присутствия: {'absent': 9, 'route_field': 5}.
COM-маршрутов по сборкам: {'api7': 673, 'api5': 308, 'adapter-twins': 42}.

## 3. Инструменты

| Инструмент | Свойств | Обязательных | Схема совпала по именам | по форме | Присутствие |
|---|---|---|---|---|---|
| `kompas_acquire_session` | 1 | - | да | да | нет |
| `kompas_capabilities` | 1 | - | да | да | route_field |
| `kompas_close_document` | 4 | document_id, dirty_policy, operation_id | да | да | route_field |
| `kompas_connect` | 5 | mode, make_visible, operation_id | да | да | нет |
| `kompas_create_document` | 11 | application_id, kind, operation_id | да | да | route_field |
| `kompas_describe_operation` | 1 | id | НЕТ | НЕТ | нет |
| `kompas_disconnect` | 4 | application_id, close_owned_application, operation_id | да | да | нет |
| `kompas_find_operations` | 3 | query | НЕТ | НЕТ | нет |
| `kompas_get_context` | 3 | document_id, detail | да | да | route_field |
| `kompas_health` | 2 | detail | да | да | нет |
| `kompas_open_document` | 5 | application_id, path, access, operation_id | да | да | route_field |
| `kompas_release_session` | 3 | - | да | да | нет |
| `kompas_run` | 2 | id | НЕТ | НЕТ | нет |
| `kompas_session_status` | 1 | - | да | да | нет |

## 4. Режимы и варианты каталога

Всего строк матрицы: 261.

| Операция | Семейство | Уровень каталога | Инструменты | Маршрут | Документация |
|---|---|---|---|---|---|
| `SM-02.base_extrusion.blind` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_baseExtrusion(24) + SetSideParam(etBlind=0) | Подтверждено |
| `SM-02.cut_extrusion.through` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_cutExtrusion(26) + chooseType=3 + ChooseBodies().Bo | Не подтверждено |
| `SM-09.fillet.constant_radius_body_edges` | SM-09 | mcp_verified | kompas_fillet | API5 o3d_fillet(34) + ksFilletDefinition{radius,tangent,arra | Не подтверждено |
| `SM-07.native_hole.through_cylindrical` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + IHoleDisposal.BaseSurface(грань) + ksH | Не подтверждено |
| `SM-01.primitive_box` | SM-01 | metadata_found | - | API7 IModelContainer.ElementaryBodies (подтвердить типом уст | Не подтверждено |
| `AUX-SKETCH.plane_and_profile_lifecycle` | AUX-SKETCH | mcp_verified | kompas_create_sketch, kompas_edit_sketch, kompas_finish_sketch, kompas_read_topology, kompas_set_sketch_plane | API5: GetDefaultEntity(1/2/3), NewEntity(o3d_planeOffset=14) | Не подтверждено |
| `SM-02.base_extrusion.additional_body` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_baseExtrusion(24) вторым независимым контуром; choo | Подтверждено |
| `SM-02.base_extrusion.direction_negative` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_baseExtrusion(24) + directionType=1 (dtReverse) + S | Подтверждено |
| `SM-02.boss_extrusion.blind` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_bossExtrusion(25) + chooseType=3 + ChooseBodies().B | Не подтверждено |
| `SM-02.boss_extrusion.explicit_target_body` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_bossExtrusion(25) + chooseType=3 + ChooseBodies().B | Не подтверждено |
| `SM-02.cut_extrusion.blind` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_cutExtrusion(26) + chooseType=3 + ChooseBodies().Bo | Не подтверждено |
| `SM-02.cut_extrusion.explicit_target_body` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_cutExtrusion(26) + chooseType=3 + ChooseBodies().Bo | Не подтверждено |
| `SM-02.cut_extrusion.direction_symmetric` | SM-02 | mcp_verified | kompas_extrude | API5 o3d_cutExtrusion(26) + directionType=2 (dtBoth) + два S | Подтверждено |
| `SM-03.base_rotated.full_turn` | SM-03 | mcp_verified | kompas_rotated | API7 Api7Rotated.TryCreate: IModelContainer.Rotateds.Add(o3d | Не подтверждено |
| `SM-03.base_rotated.partial_angle` | SM-03 | mcp_verified | kompas_rotated | тот же маршрут, что у полного оборота; угол пишется в Angle[ | Подтверждено |
| `SM-03.base_rotated.axis_explicit` | SM-03 | mcp_verified | kompas_rotated | ось подаётся ДВУМЯ точками контракта (axis_point1_mm, axis_p | Не подтверждено |
| `SM-03.boss_rotated.full_turn` | SM-03 | mcp_verified | kompas_rotated | API7 Api7Rotated.TryCreate: IModelContainer.Rotateds.Add(o3d | Не подтверждено |
| `SM-03.cut_rotated.full_turn` | SM-03 | mcp_verified | kompas_rotated | API7 Api7Rotated.TryCreate: IModelContainer.Rotateds.Add(o3d | Не подтверждено |
| `SM-04.base.mode_orthogonal` | SM-04 | mcp_verified | kompas_sweep | тот же маршрут, что у SM-04.base.single_profile_flat_path; р | Не подтверждено |
| `SM-04.boss` | SM-04 | metadata_found | - | - | Не подтверждено |
| `SM-05.base.mode_couplings` | SM-05 | mcp_verified | kompas_loft | тот же маршрут API7; цепочки — ILoft.AddCoupling() → ICoupli | Не подтверждено |
| `SM-07.native_hole.blind_flat_bottom` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + IHoleDisposal.BaseSurface(грань) + ksH | Не подтверждено |
| `SM-07.native_hole.blind_sphere` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + IHoleDisposal.BaseSurface(грань) + ksH | Не подтверждено |
| `SM-07.native_hole.through_counterbore` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + ksHTCounterbore + DepthType=ksDTReachT | Не подтверждено |
| `SM-07.native_hole.through_countersink` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + ksHTCountersinking + DepthType=ksDTRea | Не подтверждено |
| `SM-07.native_hole.through_conic` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + IHoleDisposal.BaseSurface(грань) + ksH | Не подтверждено |
| `SM-07.native_hole.through_counterdrill` | SM-07 | mcp_verified | kompas_hole | API7 IHoles3D.Add() + IHoleDisposal.BaseSurface(грань) + ksH | Не подтверждено |
| `SM-07.native_hole.axis_by_face_normal` | SM-07 | mcp_verified | kompas_hole | IHoleDisposal.BaseSurface(перенесённая опорная грань) + IHol | Подтверждено |
| `SM-07.native_hole.position_off_origin` | SM-07 | mcp_verified | kompas_hole | IHoleDisposal.Point3DParamSurface → IPoint3DParamSurface, Of | Не подтверждено |
| `SM-09.fillet.read_radius_back` | SM-09 | mcp_verified | kompas_get_feature | API7 IFillet.Radius1/Radius2/Tangent/BuildingType/BaseObject | Подтверждено |
| `SM-09.fillet.change_radius_in_place` | SM-09 | mcp_verified | kompas_update_feature | API7 IFillet.Radius1 на живой модели: признак API5 сопоставл | Не подтверждено |
| `SM-09.fillet.change_edge_set` | SM-09 | mcp_verified | kompas_update_feature | API7: IModelContainer.Fillets[i] -> IFillet.BaseObjects (чте | Не подтверждено |
| `SM-11.chamfer.mode_two_distances` | SM-11 | mcp_verified | kompas_chamfer | API5 NewEntity(o3d_chamfer=33) + ksChamferDefinition.SetCham | Не подтверждено |
| `SM-11.chamfer.mode_distance_angle` | SM-11 | mcp_verified | kompas_chamfer | API7 IModelContainer.Chamfers.Add() + BaseObjects=object[] п | Не подтверждено |
| `SM-11.chamfer.mode_direction` | SM-11 | mcp_verified | kompas_chamfer | API5 SetChamferParam(transfer=direction,…) и API7 IChamfer.D | Подтверждено |
| `SM-13.shell.mode_remove_faces` | SM-13 | mcp_verified | kompas_read_topology, kompas_shell | API5: NewEntity(43 = o3d_shellOperation) → ksShellDefinition | Не подтверждено |
| `SM-13.shell.mode_direction` | SM-13 | mcp_verified | kompas_shell | тот же маршрут API5; направление стенки — ksShellDefinition. | Подтверждено |
| `SM-15.subtract` | SM-15 | mcp_verified | kompas_boolean | API7: IModelContainer (TransferInterface(document, ksAPI7Dua | Не подтверждено |
| `SM-15.intersect` | SM-15 | mcp_verified | kompas_boolean | API7: IModelContainer (TransferInterface(document, ksAPI7Dua | Не подтверждено |
| `SM-15.union.mode_save_tools` | SM-15 | mcp_verified | kompas_boolean | API7: IModelContainer (TransferInterface(document, ksAPI7Dua | Не подтверждено |
| `SM-15.union.mode_multi_tools` | SM-15 | mcp_verified | kompas_boolean | API7: IModelContainer (TransferInterface(document, ksAPI7Dua | Не подтверждено |
| `SM-16.split.mode_keep_parts` | SM-16 | mcp_verified | kompas_split | API7: container.SplitSolids.Add() → QI(ISplitSolid) → CutObj | Не подтверждено |
| `SM-16.cut_by_plane.mode_side_removed` | SM-16 | mcp_verified | kompas_cut_by_plane | API7: container.Cuts.Add() → QI(ICut) → BuildingType = ksCut | Не подтверждено |
| `SM-17.reposition.translate_by_vector` | SM-17 | mcp_verified | kompas_reposition | API7: container.BodyRepositions.Add() → QI(IBodyReposition)  | Не подтверждено |
| `SM-17.reposition.rotate_about_axis` | SM-17 | mcp_verified | kompas_reposition | API7: container.BodyRepositions.Add() → QI(IBodyReposition)  | Не подтверждено |
| `SM-18.grid.single_row` | SM-18 | mcp_verified | kompas_pattern_grid | API7 IModelContainer.FeaturePatterns.Add(o3d_meshCopy=35) →  | Не подтверждено |
| `SM-18.grid.rectangular_grid` | SM-18 | mcp_verified | kompas_pattern_grid | то же, плюс второе направление: Axis2/Angle2, Count2/Step2.  | Подтверждено |
| `SM-18.grid.operations` | SM-18 | mcp_verified | kompas_pattern_grid | то же, copy_kind=operations: копии наследуют область примене | Не подтверждено |
| `SM-18.grid.bodies` | SM-18 | mcp_verified | kompas_pattern_grid | FeaturePatterns.Add(o3d_BodiesMeshCopy=528) → QI(ILinearPatt | Не подтверждено |
| `SM-19.circular.full_circle_no_duplicate` | SM-19 | mcp_verified | kompas_pattern_circular | FeaturePatterns.Add(o3d_circularCopy=36) → QI(ICircularPatte | Не подтверждено |
| `SM-19.circular.angular_range` | SM-19 | mcp_verified | kompas_pattern_circular | то же; Count2 × Step2 < 360° даёт сектор, а не полный круг.  | Подтверждено |
| `SM-19.circular.operations` | SM-19 | mcp_verified | kompas_pattern_circular | то же, copy_kind=operations. В дереве — тип 36. | Не подтверждено |
| `SM-19.circular.bodies` | SM-19 | mcp_verified | kompas_pattern_circular | FeaturePatterns.Add(o3d_BodiesCircularCopy=529) → QI(ICircul | Не подтверждено |
| `SM-23.mirror_all.bodies_selection` | SM-23 | mcp_verified | kompas_pattern_mirror | FeaturePatterns.Add(o3d_mirrorAllOperation=49) → QI(IMirrorP | Не подтверждено |
| `SM-15.union.mode_save_base_copy` | SM-15 | metadata_found | - | - | Не подтверждено |
| `dep.sketch.entities` | AUX-SKETCH | None | kompas_edit_sketch_entity, kompas_list_sketch_entities | в API5 перечисления объектов эскиза нет (P2.6), поэтому адре | Подтверждено |
| `dep.refs.planes` | AUX-SKETCH | None | kompas_list_aux_geometry, kompas_update_plane | G07 (знаки XZ/YZ) через MCP не подтверждена ПОПРАВКА 21.09.2 | Подтверждено |
| `dep.refs.axes` | AUX-SKETCH | None | kompas_create_aux_geometry, kompas_list_aux_geometry | Ось по двум точкам создаётся `kompas_create_aux_geometry` (` | Подтверждено |
| `dep.refs.points_axes` | AUX-SKETCH | None | kompas_list_aux_geometry | попытка задать позицию отверстия точкой AssociationVertex из | Подтверждено |
| `dep.refs.planar_face` | AUX-SKETCH | None | kompas_read_topology | - | Не подтверждено |
| `dep.refs.edges_faces` | AUX-SKETCH | None | kompas_read_topology | - | Не подтверждено |
| `dep.paths.flat` | AUX-SKETCH | None | - | - | Не подтверждено |
| `dep.selection.unambiguous` | AUX-SKETCH | None | kompas_resolve_selection | G05 (неоднозначный выбор) не проверялась вообще | Не подтверждено |
| `dep.lifecycle.feature_cycle` | SM-30 | None | kompas_delete_feature, kompas_set_feature_suppressed | API5 ksFeature.excluded и ksDocument3D.DeleteObject, измерен | Подтверждено |
| `dep.bodies.multibody` | SM-02 | None | kompas_measure, kompas_read_topology | - | Не подтверждено |
| `dep.pattern.associativity` | SM-18 | None | kompas_get_pattern | OQ-B-01: фактическое поведение при правке источника не прове | Не подтверждено |
| `dep.units.confirm` | dep | None | - | - | Не подтверждено |
| `dep.api7.in_same_adapter` | dep | None | - | Api7Bridge — единственная точка входа в API7 в src/: Applica | Подтверждено |
| `dep.foundation` | dep | None | kompas_get_context | - | Подтверждено |
| `dep.preserve_unknown` | SM-30 | None | - | - | Не подтверждено |
| `SM-04.base.single_profile_flat_path` | SM-04 | mcp_verified | kompas_sweep | API5: NewEntity(45 = o3d_baseEvolution) → ksBaseEvolutionDef | Не подтверждено |
| `SM-05.base.parallel_sections_order` | SM-05 | mcp_verified | kompas_loft | API7: IModelContainer.Lofts.Add(o3d_bossLoft = 31) → ILoft.S | Не подтверждено |
| `SM-13.shell.uniform_thickness` | SM-13 | mcp_verified | kompas_shell | тот же маршрут API5; толщина — ksShellDefinition.thickness,  | Подтверждено |
| `SM-14.rib.mode_side_positions` | SM-14 | mcp_verified | kompas_rib | API5: ksPart.NewEntity(44 = o3d_ribOperation) -> ksEntity::G | Не подтверждено |
| `SM-14.rib.mode_face_draft` | SM-14 | mcp_verified | kompas_rib | тот же маршрут API5; угол - ksRibDefinition.angle в ГРАДУСАХ | Подтверждено |
| `SM-14.rib.mode_symmetric_thickness` | SM-14 | mcp_verified | kompas_rib, kompas_rib.symmetric | тот же маршрут API5; режим - SetThinParam(2, t, t) (dtBoth,  | Подтверждено |
| `SM-15.union.explicit_target_and_tools` | SM-15 | mcp_verified | kompas_boolean | API7: IModelContainer (TransferInterface(document, ksAPI7Dua | Не подтверждено |
| `SM-16.split.plane_tool` | SM-16 | mcp_verified | kompas_split | API7: container.SplitSolids.Add() → QI(ISplitSolid) → CutObj | Не подтверждено |
| `SM-23.mirror_array.selected_operations` | SM-23 | mcp_verified | kompas_pattern_mirror | FeaturePatterns.Add(o3d_mirrorOperation=48) → QI(IMirrorPatt | Не подтверждено |
| `AUX-IMAGE.raster_export` | AUX-IMAGE | mcp_verified | kompas_export_image | API5: ksDocument3D.RasterFormatParam() -> ksRasterFormatPara | Подтверждено |
| `ASM-01.document.create_open` | ASM | mcp_verified | kompas_close_document, kompas_create_document, kompas_get_context, kompas_list_documents, kompas_open_document, kompas_save_document | kompas_create_document(kind=assembly) / kompas_open_document | Подтверждено |
| `ASM-02.component.insert` | ASM | mcp_verified | kompas_insert_component, kompas_list_components, kompas_measure | kompas_insert_component: API7 IPart7.Parts → IParts7.AddFrom | Подтверждено |
| `ASM-03.structure.read` | ASM | mcp_verified | kompas_check_component_links, kompas_list_components, kompas_open_document, kompas_save_document | kompas_list_components: API7 IAssemblyDocument.TopPart → IPa | Подтверждено |
| `ASM-04.placement.set_read` | ASM | mcp_verified | kompas_list_components, kompas_list_documents, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_component_placement | kompas_set_component_placement: API5 ksDocument3D.DefaultPla | Подтверждено |
| `ASM-05.component.replace` | ASM | mcp_verified | kompas_list_components, kompas_list_documents, kompas_measure, kompas_open_document, kompas_replace_component, kompas_save_document | kompas_replace_component: ksPart.fileName (kspart_setfilenam | Не подтверждено |
| `ASM-06.links.check` | ASM | mcp_verified | kompas_check_component_links, kompas_open_document, kompas_save_document | kompas_check_component_links: API7 IPart7.FileName + IPart7. | Подтверждено |
| `ASM-07.save_reopen` | ASM | mcp_verified | kompas_close_document, kompas_get_context, kompas_list_documents, kompas_measure, kompas_open_document, kompas_save_document | kompas_save_document / kompas_open_document / kompas_close_d | Подтверждено |
| `dep.assembly.document_lifecycle` | ASM | mcp_verified | kompas_create_document, kompas_get_context, kompas_list_components, kompas_list_documents | kompas_list_components: API7 IAssemblyDocument.TopPart → IPa | Подтверждено |
| `dep.assembly.source_file` | ASM | mcp_verified | kompas_list_components | kompas_list_components: API7 IAssemblyDocument.TopPart → IPa | Подтверждено |
| `dep.assembly.component_address` | ASM | mcp_verified | kompas_list_components, kompas_list_documents, kompas_measure, kompas_open_document, kompas_save_document | kompas_list_components: API7 IAssemblyDocument.TopPart → IPa | Подтверждено |
| `dep.assembly.revisions` | ASM | mcp_verified | kompas_get_context, kompas_list_components, kompas_list_documents, kompas_open_document, kompas_save_document, kompas_set_component_placement | kompas_list_components: API7 IAssemblyDocument.TopPart → IPa | Подтверждено |
| `dep.assembly.idempotency` | ASM | mcp_verified | kompas_insert_component, kompas_list_components, kompas_list_documents | kompas_list_components: API7 IAssemblyDocument.TopPart → IPa | Подтверждено |
| `MATE-01.mate.create` | MATE | mcp_verified | kompas_create_mate, kompas_list_documents, kompas_list_mates, kompas_measure | kompas_create_mate: IPart7.MateConstraints → IMateConstraint | Не подтверждено |
| `MATE-02.mate.read` | MATE | mcp_verified | kompas_list_documents, kompas_list_mates | kompas_list_mates: ksDocument3D.MateConstraintCollection → G | Подтверждено |
| `MATE-03.mate.param_edit` | MATE | mcp_verified | kompas_list_documents, kompas_list_mates, kompas_measure, kompas_set_mate_parameter | kompas_set_mate_parameter: IMateConstraint3D.ParamValue = …  | Не подтверждено |
| `MATE-04.mate.fixed` | MATE | mcp_verified | kompas_list_documents, kompas_list_mates, kompas_set_mate_fixed | kompas_set_mate_fixed: IMateConstraint3D.Fixed = ksMateFixed | Подтверждено |
| `MATE-05.mate.delete` | MATE | mcp_verified | kompas_delete_mate, kompas_list_documents, kompas_list_mates | kompas_delete_mate: обычное сопряжение - ksDocument3D.Remove | Подтверждено |
| `MATE-06.mate.placement_effect` | MATE | mcp_verified | kompas_list_components, kompas_list_documents, kompas_list_mates, kompas_measure, kompas_open_document, kompas_save_document | kompas_list_components: ksPlacement.GetMatrix3D по компонент | Не подтверждено |
| `MATE-07.mate.create_transmission` | MATE | mcp_verified | kompas_create_mate, kompas_list_documents, kompas_list_mates, kompas_open_document, kompas_save_document, kompas_set_mate_parameter | kompas_create_mate, constraint_type=transmission: IPart7.Mat | Не подтверждено |
| `MATE-07.mate.create_transmission.rotation_rotation` | MATE | mcp_verified | kompas_create_mate, kompas_list_documents, kompas_list_mates, kompas_open_document, kompas_save_document, kompas_set_mate_parameter | kompas_create_mate, constraint_type=transmission: IPart7.Mat | Не подтверждено |
| `dep.mate.object_address` | dep | mcp_verified | kompas_list_documents, kompas_list_mates | см. строки режимов MATE-01…MATE-06 | Не подтверждено |
| `dep.mate.component_insert` | dep | mcp_verified | kompas_insert_component, kompas_list_mates, kompas_measure | см. строки режимов MATE-01…MATE-06 | Не подтверждено |
| `dep.mate.revisions` | dep | mcp_verified | kompas_list_mates, kompas_set_mate_parameter | см. строки режимов MATE-01…MATE-06 | Не подтверждено |
| `dep.mate.idempotency` | dep | mcp_verified | kompas_create_mate, kompas_list_mates | см. строки режимов MATE-01…MATE-06 | Не подтверждено |
| `dep.mate.save_reopen` | dep | mcp_verified | kompas_list_mates | см. строки режимов MATE-01…MATE-06 | Не подтверждено |
| `DRW-01.views.create_standard` | DRW | mcp_verified | kompas_create_drawing_views, kompas_edit_view, kompas_list_drawing_views, kompas_rebuild_drawing_views | kompas_create_drawing_views: API7 IDrawingDocument.ViewsAndL | Подтверждено |
| `DRW-02.views.list` | DRW | mcp_verified | kompas_list_drawing_views | kompas_list_drawing_views: API7 IViews.View / ViewByNumber / | Подтверждено |
| `DRW-03.dimension.add` | DRW | mcp_verified | kompas_add_dimension, kompas_list_dimensions | kompas_add_dimension: API7 IView как ISymbols2DContainer → L | Не подтверждено |
| `DRW-04.title_block.set` | DRW | mcp_verified | kompas_get_title_block, kompas_open_document, kompas_save_document, kompas_set_title_block | kompas_set_title_block: API7 ILayoutSheet.Stamp → IStamp.get | Не подтверждено |
| `DRW-05.export` | DRW | mcp_verified | kompas_export_drawing | kompas_export_drawing: API7 IApplication.get_Converter(Type. | Подтверждено |
| `dep.drawing.document_lifecycle` | DRW | None | - | - | Не подтверждено |
| `dep.drawing.source_file` | DRW | None | kompas_create_drawing_views, kompas_list_drawing_views | - | Подтверждено |
| `dep.drawing.view_address` | DRW | None | kompas_list_drawing_views | - | Подтверждено |
| `dep.drawing.revisions` | DRW | None | kompas_get_context | - | Подтверждено |
| `dep.drawing.idempotency` | DRW | None | kompas_list_drawing_views | - | Подтверждено |
| `dep.drawing.export_file` | DRW | None | kompas_export_drawing | - | Подтверждено |
| `DRW-06.technical_demand` | DRW | mcp_verified | kompas_get_technical_demand, kompas_open_document, kompas_save_document, kompas_set_technical_demand | kompas_set_technical_demand: API7 IDrawingDocument.Technical | Не подтверждено |
| `DRW-03.dimension.add.linear` | DRW | mcp_verified | kompas_add_dimension | kompas_add_dimension: API7 IView как ISymbols2DContainer → L | Не подтверждено |
| `DRW-03.dimension.add.radial` | DRW | mcp_verified | kompas_add_dimension | kompas_add_dimension: API7 IView как ISymbols2DContainer → L | Не подтверждено |
| `DRW-03.dimension.add.diametral` | DRW | mcp_verified | kompas_add_dimension | kompas_add_dimension: API7 IView как ISymbols2DContainer → L | Не подтверждено |
| `VM-01.variables.read` | VM | mcp_implemented | kompas_list_variables | kompas_list_variables: ksPart.VariableCollection → ksVariabl | Подтверждено |
| `VM-02.variable.set_value` | VM | mcp_implemented | kompas_list_variables, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_variable | kompas_set_variable (mode=value): проверка документа, ревизи | Подтверждено |
| `VM-03.variable.set_expression` | VM | mcp_implemented | kompas_list_variables, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_variable | kompas_set_variable (mode=expression): запись ksVariable.Exp | Подтверждено |
| `VM-04.material.read` | VM | mcp_verified | kompas_get_material | kompas_get_material: ksPart.material (свойство ТОЛЬКО ДЛЯ ЧТ | Подтверждено |
| `VM-05.material.write` | VM | mcp_verified | kompas_get_material, kompas_open_document, kompas_save_document, kompas_set_material | kompas_set_material: ksPart.SetMaterial(name, плотность в до | Не подтверждено |
| `VM-06.mass.computed_via_measure` | VM | mcp_verified | kompas_get_material, kompas_measure | kompas_measure получает плотность ОТ ВЫЗЫВАЮЩЕГО (параметр d | Не подтверждено |
| `dep.vm.part_addressing` | dep | None | - | - | Не подтверждено |
| `dep.vm.revisions` | dep | None | kompas_set_material | - | Подтверждено |
| `dep.vm.idempotency` | dep | None | kompas_get_material | - | Подтверждено |
| `dep.vm.save_reopen` | dep | None | - | - | Не подтверждено |
| `dep.vm.units` | dep | None | - | Единицы плотности: запись — документированные г/куб.см (ksPa | Подтверждено |
| `dep.sketches.enumeration` | AUX-SKETCH | None | kompas_list_sketches | API5 ksPart.EntityCollection(o3d_sketch = 5) — «При создании | Подтверждено |
| `INT-01.pairs.volumetric` | G1 | mcp_verified | kompas_check_interference | ksDocument3D.PartCollection(true) → ksPart.BodyCollection →  | Подтверждено |
| `INT-02.pairs.tangent` | G1 | mcp_verified | kompas_check_interference | ksBody.CheckIntersectionWithBody(other, checkTangent); справ | Подтверждено |
| `INT-03.pairs.faces` | G1 | mcp_verified | kompas_check_interference | ksBody.GetIntersectionFacesWithBody(other, intersectionFaces | Подтверждено |
| `INT-04.gap.min_distance` | G1 | mcp_verified | kompas_measure_gap | IKompasDocument3D.TopPart → проверка версии КОМПАС (не ниже  | Не подтверждено |
| `dep.interference.component_address` | G1 | None | kompas_list_components | ksDocument3D.PartCollection(true) → ksPart; ksPart.BodyColle | Подтверждено |
| `dep.interference.face_address` | G1 | None | - | ksPart.BodyCollection → ksBody.FaceCollection → GetByIndex;  | Подтверждено |
| `dep.interference.api7_measurer` | G1 | None | - | IKompasDocument3D.TopPart → проверка версии КОМПАС (не ниже  | Подтверждено |
| `dep.interference.distance_unit` | G1 | None | kompas_measure_gap | IMeasurement3D.Lmin / GetMinPoint1/2; единица справкой не на | Не подтверждено |
| `dep.interference.read_only` | G1 | None | kompas_check_interference | оба инструмента отвечают requires_operation_id: false и не п | Подтверждено |
| `SKB-01.limits` | G2 | mcp_verified | kompas_edit_sketch | Схема и описание поля берут число из KompasMcp.Contracts.Ske | Не подтверждено |
| `SKB-02.polyline_native` | G2 | mcp_verified | kompas_edit_sketch | ksPolylineByParam(ksPolylineParam.closed) — один объект; чте | Подтверждено |
| `SKB-03.spline` | G2 | mcp_verified | kompas_edit_sketch | ksBezier(closed) + ksBezierPoint(ksBezierPointParam) + ksEnd | Подтверждено |
| `dep.sketch_bulk.limits_source` | G2 | None | kompas_list_sketch_entities | KompasMcp.Contracts.SketchLimits → ToolCatalog (maxItems и т | Подтверждено |
| `dep.sketch_bulk.entity_read_back` | G2 | None | - | ISketch.BeginEditEx(true) → IDrawingContainer.GetObjects(ksA | Подтверждено |
| `dep.sketch_bulk.profile_area_rule` | G2 | None | - | KompasMcp.Domain.Geometry.ProfileArea — общая формула профил | Не подтверждено |
| `VB-01.variable.create` | G3 | mcp_verified | kompas_create_variable, kompas_list_variables | kompas_create_variable: IPart7.IsVariableNameValid ДО записи | Подтверждено |
| `VB-02.feature_parameters.list` | G3 | mcp_verified | kompas_list_feature_parameters, kompas_list_features | kompas_list_feature_parameters: признак (ссылка из kompas_li | Подтверждено |
| `VB-03.parameter.bind` | G3 | mcp_verified | kompas_bind_parameter, kompas_list_feature_parameters, kompas_measure | kompas_bind_parameter: поиск параметра по ТОЧНОМУ имени в ks | Подтверждено |
| `VB-04.parameter.unbind` | G3 | mcp_verified | kompas_bind_parameter, kompas_list_feature_parameters, kompas_measure | kompas_bind_parameter с числовым expression: тот же порядок, | Подтверждено |
| `dep.vb.parameter_address` | G3 | None | kompas_list_feature_parameters | Адрес параметра — поле name из kompas_list_feature_parameter | Подтверждено |
| `dep.vb.units` | G3 | None | - | Значение параметра читается и пишется как число в собственно | Не подтверждено |
| `dep.vb.rebuild_document` | G3 | None | - | После записи выражения вызывается ksDocument3D.RebuildDocume | Подтверждено |
| `dep.vb.read_only_list` | G3 | None | kompas_list_feature_parameters | kompas_list_feature_parameters не требует operation_id и exp | Не подтверждено |
| `dep.vb.idempotency` | G3 | None | kompas_bind_parameter, kompas_create_variable, kompas_list_variables | Оба мутирующих инструмента (kompas_create_variable, kompas_b | Подтверждено |
| `EI-01.stl.export` | G5 | mcp_verified | kompas_export_stl, kompas_list_bodies | kompas_export_stl: политика путей (Host, поле target_path) → | Подтверждено |
| `EI-02.stl.tessellation` | G5 | mcp_verified | kompas_export_stl | kompas_export_stl: max_edge_length_mm -> ksAdditionFormatPar | Подтверждено |
| `EI-03.inertia.central` | G7 | mcp_verified | kompas_measure | kompas_measure со свойством inertia: ksBody.CalcMassInertiaP | Подтверждено |
| `EI-04.inertia.principal` | G7 | mcp_verified | kompas_measure | kompas_measure со свойством inertia: ksMassInertiaParam.jx0/ | Подтверждено |
| `EI-05.inertia.units` | G7 | mcp_verified | kompas_measure | kompas_measure: inertia_units mm_kg → bitVector ST_MIX_MM|ST | Не подтверждено |
| `dep.ei.path_policy` | G5 | None | - | Поле target_path входит в список полей пути Host'а (ToolInvo | Подтверждено |
| `dep.ei.triangle_count_from_file` | G5 | None | - | StlFileInspector: двоичный — (размер − 84) / 50 с чтением ве | Не подтверждено |
| `dep.ei.units_system` | G7 | None | kompas_measure | bitVector собирается из аргумента inertia_units (ST_MIX_MM|S | Подтверждено |
| `dep.ei.read_only_measure` | G7 | None | kompas_measure | kompas_measure зарегистрирован как ReadOnly (requiresOperati | Не подтверждено |
| `dep.ei.idempotency` | G5 | None | kompas_export_step, kompas_export_stl | Мутирующий инструмент: журнал и дедупликация — на уровне Hos | Подтверждено |
| `SKC-01.geometric_types` | G6 | mcp_verified | kompas_create_sketch_constraint | IDrawingObject1.NewConstraint() → задать ConstraintType/Inde | Подтверждено |
| `SKC-02.dimension_types` | G6 | mcp_verified | kompas_create_sketch_dimension | У каждого вида СВОЯ коллекция контейнера ISymbols2DContainer | Не подтверждено |
| `SKC-03.read` | G6 | mcp_verified | kompas_list_sketch_constraints | ISketch.BeginEditEx(true) → контейнер эскиза → QI(IDrawingOb | Подтверждено |
| `SKC-04.delete` | G6 | mcp_verified | kompas_delete_sketch_constraint, kompas_list_sketch_constraints, kompas_measure, kompas_open_document, kompas_save_document | Внутри сеанса записи: перечитать список → Delete() по позици | Подтверждено |
| `SKC-05.state_read` | G6 | mcp_verified | kompas_get_sketch_status, kompas_list_sketch_entities | Агрегатное состояние — ISketch.ConstraintsState; состояние о | Подтверждено |
| `SKC-06.association_bisector` | G6 | metadata_found | kompas_create_sketch_constraint | Тот же маршрут; партнёр передаётся массивом (partner_refs),  | Не подтверждено |
| `dep.sketch_constraints.object_address` | G6 | None | kompas_list_sketch_entities | Устойчивая адресация объекта эскиза для ограничения | Не подтверждено |
| `dep.sketch_constraints.interop_presence` | G6 | None | kompas_list_sketch_constraints | Каждый используемый член присутствует в ПОСТАВЛЕННОМ interop | Не подтверждено |
| `dep.sketch_constraints.type_vocabulary` | G6 | None | kompas_create_sketch_constraint, kompas_list_sketch_constraints | Перечень типов берётся из ОДНОЙ сборки, числа не дублируются | Не подтверждено |
| `dep.sketch_constraints.state_agreement` | G6 | None | kompas_get_sketch_status | Состояние объекта и агрегатное состояние эскиза не подменяют | Подтверждено |
| `dep.sketch_constraints.no_silent_rewrite` | G6 | None | kompas_list_sketch_entities | Перемещение геометрии ядром не скрывается: дельта публикуетс | Не подтверждено |
| `ASM-08.component.delete` | ASM | mcp_verified | kompas_delete_component, kompas_list_components, kompas_list_mates, kompas_open_document, kompas_rebuild, kompas_save_document | kompas_delete_component: API5 ksDocument3D.DeleteObject(ksPa | Подтверждено |
| `SM-02.material_toward` | SM-02 | mcp_verified | kompas_extrude, kompas_get_feature, kompas_list_bodies, kompas_measure, kompas_open_document, kompas_rebuild, kompas_save_document | kompas_extrude, вход material_toward: ExtrusionSide.Directio | Подтверждено |
| `IGES.export` | IGES | mcp_verified | kompas_capabilities, kompas_export_iges | kompas_export_iges пишет файл документированным маршрутом AP | Подтверждено |
| `STEP.import` | STEP | mcp_verified | kompas_import_step, kompas_list_bodies, kompas_list_documents, kompas_list_features, kompas_measure, kompas_rebuild | kompas_import_step читает файл в НОВЫЙ документ: API5 ksDocu | Подтверждено |
| `DRW-08.sheet_format` | DRW | mcp_verified | kompas_create_document, kompas_get_context, kompas_open_document, kompas_save_document, kompas_set_sheet_format | kompas_set_sheet_format: API7 IKompasDocument.LayoutSheets → | Не подтверждено |
| `DRW-07.section_view.create.stepped` | DRW | mcp_verified | kompas_create_section_view | kompas_create_section_view (mode=stepped, trace_model либо t | Подтверждено |
| `DRW-07.section_view.create.simple` | DRW | mcp_verified | kompas_create_section_view | kompas_create_section_view (mode=simple) | Не подтверждено |
| `DRW-07.section_view.read` | DRW | mcp_verified | kompas_create_section_view, kompas_get_section_view | kompas_get_section_view (только чтение; на виде другого типа | Не подтверждено |
| `DRW-07.section_view.update` | DRW | mcp_verified | kompas_create_section_view, kompas_update_section_view | kompas_update_section_view (ответ несёт before и after одног | Не подтверждено |
| `DRW-07.section_view.delete` | DRW | mcp_verified | kompas_create_section_view, kompas_delete_section_view | kompas_delete_section_view (необязательный keep_cut_line ост | Не подтверждено |
| `DRW-07.section_view.save_reopen` | DRW | mcp_verified | kompas_create_section_view, kompas_get_section_view | kompas_get_section_view после повторного открытия документа | Не подтверждено |
| `DRW-07.section_view.rebuild` | DRW | mcp_verified | kompas_create_section_view, kompas_get_section_view, kompas_rebuild_drawing_views | kompas_rebuild_drawing_views + kompas_get_section_view | Не подтверждено |
| `DRW-07.section_view.geometry_validation` | DRW | mcp_verified | kompas_create_section_view, kompas_export_drawing, kompas_get_section_view | kompas_export_drawing (dxf) + kompas_get_section_view | Не подтверждено |
| `DRW-07.section_view.negative_tests` | DRW | mcp_verified | kompas_create_section_view | kompas_create_section_view (отказы с описанием частичных изм | Не подтверждено |
| `SM-12.incline.mode_faces_group` | SM-12 | mcp_verified | kompas_delete_feature, kompas_draft, kompas_get_feature, kompas_list_features, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_draft: API7 IModelContainer.Inclines -> IInclines.Add | Не подтверждено |
| `SM-12.incline.mode_base_face_or_plane` | SM-12 | mcp_verified | kompas_delete_feature, kompas_draft, kompas_get_feature, kompas_list_features, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_draft: правка основания по ссылке отвергается (draft_ | Подтверждено |
| `SM-12.incline.mode_direction` | SM-12 | mcp_verified | kompas_delete_feature, kompas_draft, kompas_get_feature, kompas_list_features, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_draft, direction: outward|inward -> BOOL признака; ст | Подтверждено |
| `SM-12.draft_from_edges.mode_dir_by_object` | SM-12 | mcp_verified | kompas_delete_feature, kompas_draft_from_edges, kompas_get_feature, kompas_list_features, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_draft_from_edges: API7 IModelContainer.DraftsFromEdge | Не подтверждено |
| `SM-12.draft_from_edges.mode_side` | SM-12 | mcp_verified | kompas_delete_feature, kompas_draft_from_edges, kompas_get_feature, kompas_list_features, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_draft_from_edges, сторона: SideFace - грань, прилегаю | Подтверждено |
| `SM-08.thread.mode_outer_by_edge` | SM-08 | mcp_verified | kompas_create_thread, kompas_delete_feature, kompas_get_feature, kompas_list_features, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_create_thread: API7 IModelContainer -> IBody7.Threads | Не подтверждено |
| `SM-08.thread.mode_inner_by_face` | SM-08 | mcp_verified | kompas_create_thread, kompas_delete_feature, kompas_get_feature, kompas_list_features, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_create_thread: API7 IModelContainer -> IBody7.Threads | Не подтверждено |
| `SM-08.thread.mode_auto` | SM-08 | mcp_verified | kompas_create_thread, kompas_delete_feature, kompas_get_feature, kompas_list_features, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_create_thread: API7 IModelContainer -> IBody7.Threads | Не подтверждено |
| `SM-08.thread.mode_hand` | SM-08 | mcp_verified | kompas_create_thread, kompas_delete_feature, kompas_get_feature, kompas_list_features, kompas_measure, kompas_open_document, kompas_save_document, kompas_set_feature_suppressed, kompas_update_feature | kompas_create_thread: API7 IModelContainer -> IBody7.Threads | Не подтверждено |
| `G8.copy_geometry.mode_body_from_file` | G8 | mcp_verified | kompas_copy_geometry, kompas_list_bodies, kompas_list_copies_geometry, kompas_measure, kompas_open_document, kompas_save_document | kompas_copy_geometry: API7 IModelContainer.CopiesGeometry -> | Не подтверждено |
| `G8.copy_geometry.mode_associativity` | G8 | mcp_verified | kompas_copy_geometry, kompas_list_copies_geometry, kompas_measure, kompas_open_document, kompas_save_document, kompas_synchronise_copy | kompas_synchronise_copy: ICopiesGeometry.CopyGeometry[Index] | Подтверждено |
| `G9.dismantle.mode_steps` | G9 | mcp_verified | kompas_list_dismantle_steps, kompas_open_document, kompas_save_document, kompas_set_dismantle | kompas_set_dismantle: API7 QI(IAssemblyDocument -> IDismantl | Не подтверждено |
| `G9.dismantle.mode_exploded` | G9 | mcp_verified | kompas_list_components, kompas_list_dismantle_steps, kompas_set_dismantle | компонент шага читается по IPart7.GetSummMatrix (тот же марш | Подтверждено |
| `G11.sections.create_read` | G11 | mcp_verified | kompas_create_section, kompas_list_sections, kompas_open_document, kompas_save_document | kompas_create_section: API7 QI(IKompasDocument3D -> IDynamic | Не подтверждено |
| `G11.sections.mode_snapshot` | G11 | mcp_verified | kompas_export_image, kompas_list_sections, kompas_set_section_mode | kompas_set_section_mode: IDynamicCrossSectionsManager.Dynami | Подтверждено |
| `dep.api7.sections_interface` | G11 | None | - | IDynamicCrossSectionsManager получается ТОЛЬКО документирова | Не подтверждено |
| `dep.api7.dismantle_interface` | G9 | None | - | IDismantleParameters получается ТОЛЬКО документированным Que | Не подтверждено |
| `SMB-01.body.create` | SMB | mcp_verified | kompas_create_sheet_metal_body | kompas_create_sheet_metal_body: QI(IPart7 -> ISheetMetalCont | Не подтверждено |
| `SMB-02.body.read` | SMB | mcp_verified | kompas_get_sheet_metal | kompas_get_sheet_metal: Count коллекций ISheetMetalContainer | Подтверждено |
| `SMB-03.body.edit` | SMB | mcp_verified | kompas_edit_sheet_metal_body | kompas_edit_sheet_metal_body: запись свойств существующего I | Не подтверждено |
| `SMB-04.bend.create` | SMB | mcp_verified | kompas_create_sheet_metal_bend | kompas_create_sheet_metal_bend: QI(IPart7 -> ISheetMetalCont | Не подтверждено |
| `SMB-05.hole.create` | SMB | mcp_verified | kompas_create_sheet_metal_hole | kompas_create_sheet_metal_hole: QI(IPart7 -> ISheetMetalCont | Не подтверждено |
| `SMB-06.cut.create` | SMB | mcp_verified | kompas_create_sheet_metal_cut | kompas_create_sheet_metal_cut: QI(IPart7 -> ISheetMetalConta | Не подтверждено |
| `SMB-07.unfold.set` | SMB | mcp_verified | kompas_set_sheet_metal_unfold | kompas_set_sheet_metal_unfold: QI(IPart7 -> ISheetMetalConta | Подтверждено |
| `SMB-08.unfold.read` | SMB | mcp_verified | kompas_get_sheet_metal_unfold | kompas_get_sheet_metal_unfold: QI(IPart7 -> ISheetMetalConta | Подтверждено |
| `SMB-09.flat_dxf.export` | SMB | mcp_verified | kompas_export_sheet_metal_flat_dxf | kompas_export_sheet_metal_flat_dxf: временный чертёж -> IVie | Не подтверждено |
| `BOM-01.bom.summary` | BOM | mcp_verified | kompas_get_bom | kompas_get_bom: ksDocument3D.PartCollection(true) -> ksPartC | Подтверждено |
| `BOM-02.bom.export` | BOM | mcp_verified | kompas_export_bom, kompas_get_bom | kompas_export_bom: те же строки, что kompas_get_bom (один по | Не подтверждено |
| `BOM-03.component.properties` | BOM | mcp_verified | kompas_delete_component, kompas_get_component_properties, kompas_list_components | kompas_get_component_properties: component_ref из kompas_lis | Подтверждено |
| `BOM-04.specification.read` | BOM | mcp_verified | kompas_get_specification | kompas_get_specification: IKompasDocument.SpecificationDescr | Подтверждено |
| `SPEC-01.specdoc.read` | BOM | mcp_verified | kompas_get_specification_document | kompas_get_specification_document: IDocuments.Open(PathName, | Подтверждено |
| `SPEC-02.row.create` | BOM | mcp_verified | kompas_specification_add_row | kompas_specification_add_row: SpecificationDescriptions.Acti | Не подтверждено |
| `SPEC-03.row.edit` | BOM | mcp_verified | kompas_specification_edit_row | kompas_specification_edit_row: строка находится по row_ref.u | Не подтверждено |
| `SPEC-04.row.delete` | BOM | mcp_verified | kompas_specification_delete_row | kompas_specification_delete_row: строка находится по row_ref | Подтверждено |
| `SPEC-05.spw.row.create` | BOM | mcp_verified | kompas_specification_add_row | kompas_specification_add_row по document_id документа-специф | Не подтверждено |
| `SPEC-06.spw.row.edit` | BOM | mcp_verified | kompas_specification_edit_row | kompas_specification_edit_row по document_id документа-специ | Подтверждено |
| `SPEC-07.spw.row.delete` | BOM | mcp_verified | kompas_specification_delete_row | kompas_specification_delete_row по document_id документа-спе | Подтверждено |
| `SPEC-08.spw.columns.read` | BOM | mcp_verified | kompas_get_specification_document | kompas_get_specification_document по path или document_id до | Подтверждено |
| `SPEC-09.spw.columns.write` | BOM | mcp_verified | kompas_specification_edit_row | kompas_specification_edit_row с extra_columns по документу-с | Подтверждено |
| `SM-24.move_faces` | SM-24 | mcp_verified | kompas_move_faces | API7: ISurfaceContainer (приведением от IPart7) → FaceMovers | Не подтверждено |
| `SM-24.move_faces.tangent_group` | SM-24 | mcp_implemented | kompas_move_faces | API7: ISurfaceContainer (приведением от IPart7) → FaceMovers | Не подтверждено |
| `SM-24.delete_faces.open_shell` | SM-24 | mcp_verified | kompas_delete_faces | API7: ISurfaceContainer (приведением от IPart7) → FaceRemove | Не подтверждено |
| `SM-24.delete_faces.keep_body` | SM-24 | mcp_verified | kompas_delete_faces | API7: ISurfaceContainer (приведением от IPart7) → FaceRemove | Не подтверждено |
| `SM-24.restore_faces.by_face` | SM-24 | mcp_verified | kompas_restore_faces | API7: ISurfaceContainer (приведением от IPart7) → RestoredSu | Не подтверждено |
| `dep.api7.surface_container` | SM-24 | metadata_found | - | ISurfaceContainer получается приведением (ISurfaceContainer) | Не подтверждено |
| `dep.refs.faces_body` | SM-24 | metadata_found | kompas_read_topology | Новых читателей не заводится: грани адресуются ссылками komp | Подтверждено |
| `ASM-09.component_pattern.grid` | ASM | mcp_verified | kompas_delete_feature, kompas_get_pattern, kompas_list_components, kompas_open_document, kompas_pattern_grid, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.FeaturePatterns.Add(o3d_meshPartArray= | Не подтверждено |
| `ASM-10.component_pattern.circular` | ASM | mcp_verified | kompas_delete_feature, kompas_get_pattern, kompas_list_components, kompas_open_document, kompas_pattern_circular, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.FeaturePatterns.Add(o3d_circPartArray= | Не подтверждено |
| `ASM-13.component_pattern.path` | ASM | mcp_verified | kompas_delete_feature, kompas_get_pattern, kompas_list_components, kompas_open_document, kompas_pattern_path, kompas_read_topology, kompas_rebuild, kompas_save_document | API7: IModelContainer.FeaturePatterns.Add(o3d_curvePartArray | Не подтверждено |
| `MATE-08.mate.create_symmetric` | MATE | mcp_verified | kompas_create_mate, kompas_delete_mate, kompas_list_components, kompas_list_mates, kompas_open_document, kompas_rebuild, kompas_save_document, kompas_set_mate_parameter | kompas_create_mate, constraint_type=symmetric: IPart7.MateCo | Не подтверждено |
| `MATE-09.mate.create_dependent` | MATE | mcp_verified | kompas_create_mate, kompas_delete_mate, kompas_list_components, kompas_list_mates, kompas_open_document, kompas_rebuild, kompas_save_document, kompas_set_mate_parameter | kompas_create_mate, constraint_type=dependent: IPart7.MateCo | Не подтверждено |
| `ASM-11.nested.placement_set` | ASM | mcp_verified | kompas_delete_component, kompas_list_components, kompas_open_document, kompas_rebuild, kompas_save_document, kompas_set_component_placement | kompas_set_component_placement на ВЛОЖЕННОМ компоненте: адре | Подтверждено |
| `ASM-12.nested.source_replace` | ASM | mcp_verified | kompas_list_components, kompas_open_document, kompas_rebuild, kompas_replace_component, kompas_save_document, kompas_set_component_placement | kompas_replace_component на ВЛОЖЕННОМ компоненте: адрес — пу | Не подтверждено |
| `DRW-09.section.broken` | DRW | mcp_verified | kompas_create_section_view | kompas_create_section_view (mode=broken, trace_view/trace_mo | Подтверждено |
| `DRW-09.local_view` | DRW | mcp_verified | kompas_create_local_view | kompas_create_local_view (view_ref, contour_center, contour_ | Не подтверждено |
| `DRW-09.view.angle` | DRW | mcp_verified | kompas_edit_view | kompas_edit_view (angle_deg) снимает ProjectionLink и пересч | Подтверждено |
| `DRW-09.dimension.text` | DRW | mcp_verified | kompas_add_dimension | kompas_add_dimension (prefix/suffix/sign/tolerance/tolerance | Подтверждено |
| `DRW-09.dimension.angular` | DRW | mcp_verified | kompas_add_dimension | kompas_add_dimension (dimension_type=angular, три точки, val | Не подтверждено |
| `DRW-09.symbols` | DRW | mcp_verified | kompas_add_drawing_symbol | kompas_add_drawing_symbol (kind=roughness|base|tolerance) | Подтверждено |
| `DRW-09.dimension.diametral_position` | DRW | mcp_verified | kompas_add_dimension | kompas_add_dimension (dimension_type=diametral, position → п | Подтверждено |
| `DRW-09.projection.names` | DRW | mcp_verified | kompas_create_drawing_views | kompas_create_drawing_views (поле projection у вида в ответе | Не подтверждено |
| `DRW-09.nurbs.contour` | DRW | mcp_verified | kompas_list_drawing_views | kompas_list_drawing_views (контур NURBS по контрольным точка | Не подтверждено |
| `SM-21.points.source.sketch_points` | SM-21 | mcp_verified | kompas_get_pattern, kompas_list_bodies, kompas_list_features, kompas_measure, kompas_open_document, kompas_pattern_points, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.FeaturePatterns.Add(o3d_PointDrivenPat | Не подтверждено |
| `SM-18.table` | SM-18 | mcp_verified | kompas_get_pattern, kompas_list_bodies, kompas_list_features, kompas_measure, kompas_open_document, kompas_pattern_table, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.FeaturePatterns.Add(o3d_TablePattern=5 | Не подтверждено |
| `SM-22.derived.orient_by_sample` | SM-22 | mcp_verified | kompas_get_pattern, kompas_list_components, kompas_list_features, kompas_open_document, kompas_pattern_derived, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.FeaturePatterns.Add(o3d_derivPartArray | Не подтверждено |
| `SM-10.full_fillet.mode_recheck_after_edit` | SM-10 | mcp_verified | kompas_full_fillet, kompas_get_feature, kompas_list_features, kompas_measure, kompas_open_document, kompas_read_topology, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.FullFillets.Add() -> IFullFillet -> Si | Не подтверждено |
| `SM-09.fillet.variable_radius` | SM-09 | mcp_verified | kompas_fillet, kompas_get_feature, kompas_list_features, kompas_measure, kompas_open_document, kompas_read_topology, kompas_rebuild, kompas_save_document, kompas_update_feature | API7: IModelContainer.Fillets.Add() -> IFillet -> BaseObject | Не подтверждено |
| `SM-06.element.mode_two_diameters` | SM-06 | mcp_verified | kompas_delete_feature, kompas_get_feature, kompas_pipe_element, kompas_update_feature | API7: IModelContainer.PipeElements.Add() -> IPipeElement (ти | Не подтверждено |
| `SM-06.element.mode_cut` | SM-06 | mcp_verified | kompas_delete_feature, kompas_get_feature, kompas_pipe_element, kompas_update_feature | API7: IModelContainer.PipeElements.Add() -> IPipeElement (ти | Не подтверждено |
| `SM-25.remove_body_surface.by_body` | SM-25 | mcp_verified | kompas_delete_feature, kompas_get_feature, kompas_remove_body, kompas_update_feature | API7: ISurfaceContainer.BodySurfaceRemovers.Add() -> IBodySu | Не подтверждено |

### Пределы, названные матрицей у режимов

- `SM-02.base_extrusion.blind`:
  - ГРАНИЦА ДЕЙСТВИЙ suppress_restore и delete_dependencies (не переносить на общий вывод): подавление БАЗОВОГО выдавливания убирает тело ЦЕЛИКОМ, а не обнуляет объём — kompas_list_bodies отдаёт пустой список, volume_after_mm3 = null, уровень проверки call_returned с честным no_measured_volume_effect (BG19). Утверждать V == 0 было бы утверждением неправды, поэтому строка проверяет исчезновение тела и именно null. Восстановление создаёт НОВОЕ тело (body_ref отличается от исходного) — объём надо читать по новой ссылке, старая мертва и измеряется как 0; это артефакт, по нему судить нельзя (BG20). Измерено только для: одиночное тело, базовое глухое выдавливание на основной XY, пластина 100×80×10. Поведение подавления/восстановления базового признака при нескольких телах и на эскизе вне XY не измерялось.
  - Удаление базового признака с зависимым вырезом: отказ DEPENDENT_FEATURES с candidate_dependents до мутации (ревизия не двигается, объём прежний — BG21), а с confirm_dependents=true удаление проходит, признаков 2 → 1, тела нет, volume_after_mm3 = null, уровень structure_checked (BG22). ИЗМЕРЕННАЯ ОСОБЕННОСТЬ, а не желаемое поведение: зависимый вырез ОСТАЁТСЯ в дереве, хотя тела больше нет — дерево после такого удаления несогласовано, и утверждается оно как есть. Это не доказательство пригодности удаления базового признака в рабочем документе.
- `SM-02.cut_extrusion.through`:
  - пред-проверка «профиль внутри целевого тела» необходима, но достаточна не для всех форм тел
  - пост-проверка no-op (создалось, но целевое тело не изменилось) случаем приёмки не строится
  - подавление и удаление вырезания измерены на окне 40×20 (V 72000↔80000, признаков 2→1)
  - отказ в правке больше не двигает ревизию: измерено L12 (ревизия 9→9 при INVALID_ARGUMENT); до правки кода отказ поднимал ревизию и инвалидировал ссылки без изменения модели
  - ГРАНИЦА ДЕЙСТВИЯ edit (не переносить на общий вывод): правка ПРОФИЛЯ существующего признака достигнута средствами API5 через правку самого опорного эскиза после save→close→reopen, точка поиска выведена из цилиндрической грани зависимого тела (G10p…G10r, реализовано 16.09.2026). Измерено только для: эскиз на основной XY, профиль — окружность, вырезание сквозное. Прямая перепривязка опоры (SetSketch/IExtrusion.Sketch/Profile) по-прежнему НЕ работает — это измеренный отрицательный результат L11 и пробы E.9, и он остаётся в силе: режим закрыт не этим маршрутом, а маршрутом правки эскиза
  - перенос 3D→2D на наклонную плоскость, отрезки, дуги и прямоугольники не проверялся и ОТКАЗЫВАЕТ ЯВНО: строка G11 даёт CAPABILITY_UNAVAILABLE с derivation=profile_not_circle, а не выполняется наугад
  - зависимость dep.sketch.entities остаётся НЕ закрытой: маршрут ищет объект по координате, а критерий приёмки зависимости требует устойчивого идентификатора сущности, который переживает изменение геометрии между шагами. Режим закрыт по критериям §5.1, но не снимает эту зависимость
- `SM-09.fillet.constant_radius_body_edges`:
  - Правка радиуса ИЗМЕРЕНА и работает, но маршрутом API7, а не API5 — это важно не потерять. Запись в ksFilletDefinition.radius на СУЩЕСТВУЮЩЕМ признаке возвращает успех, entity.Update() возвращает true, RebuildDocument() проходит, определение перечитывает новое число — а объём остаётся прежним, то есть API5 принимает значение и игнорирует его геометрически. Поэтому radius_mm пишется в IFillet.Radius1 на живой модели (мост API7), признак API5 сопоставляется с IModelContainer.Fillets по совпадению радиуса (имя между API5 и API7 не совпадает — F.8), а после записи обязательны IFillet.Update() и RebuildModel(). Измерено: R3 → R5 дало V=79785.39816339746 против аналитики 80000 − 4·(1−π/4)·5²·10 = 79785.39816339745 (снято 214.60183660253824), уровень geometry_checked (FL04); результат переживает save→close→reopen, и на открытом признаке применён R7 → V=79579.38040025899 против аналитики 79579.380400259 (FL04p). При неоднозначном совпадении радиуса вызов отвергается CAPABILITY_UNAVAILABLE до мутации: записать радиус в чужой признак нельзя. Если запись через определение API5 однажды начнёт применяться, строка FL04r обязана упасть и потребовать пересмотра маршрута.
  - Подавление скругления тело НЕ убирает (оно второй признак дерева): тело остаётся, объём возвращается к пластине 80000, уровень structure_checked, признак переживает подавление (FL02). Это отличается от БАЗОВОГО выдавливания (BG19), где тело исчезает целиком и volume_after_mm3 = null — не переносить вывод между семействами. Измерено только для: одиночное тело, пластина 100×80×10, четыре вертикальных угловых ребра, основная XY. Поведение при нескольких телах и на рёбрах вне XY не измерялось.
  - Параметрическое чтение скругления работает: kompas_get_feature распознаёт family = "fillet" и отдаёт radius_mm из IFillet (FL07: radius_mm=5 после правки, способ ksFilletCircleArc, опор 4). Пустое поле означает «не прочитано» (мост API7 не построен либо скруглений с тем же радиусом несколько), а не «ноль». Чтение радиуса только из API5 радиус перечитать может, но доверия к нему как к источнику правки нет — см. ограничение 0.
  - Порядок отказов: мёртвая ссылка на ребро перебивает проверку ревизии — при одних и тех же мёртвых рёбрах и устаревшая, и ВЕРНАЯ ревизия дают одинаковый STALE_REFERENCE (FL09, измерено сравнением двух вызовов). Это корректно и точнее называет причину; ожидать в этом месте REVISION_CONFLICT не следует.
  - Переменный радиус в API5 отсутствует (определение отвечает только {radius, tangent, array()}) — не заявлять поддержку
  - После скругления угловых рёбер сами эти рёбра перестают быть угловыми: повторное чтение topology даёт 0 рёбер того же признака. Это ограничивает адресацию «того же набора рёбер» ПО РЁБРАМ ТЕЛА и относится к маршруту через определение API5; правка через API7 IFillet.BaseObjects этим не задет — признаку предъявляются его собственные входы.
  - Правка набора рёбер скругления (SM-09.fillet.change_edge_set) перенесена в код 17.09.2026 через API7 IFillet.BaseObjects (проба H-2, docs/acceptance/api7/fillet-base-objects.md), НО ПРИЁМКА ПРОДУКТА КРАСНАЯ: действие edit строки-владельца переведено в blocked_api (FL10/FL10s/FL10b/FL10n FAIL). Ограничение адресации «того же набора рёбер» по рёбрам тела, названное выше, остаётся верным для маршрута через определение API5 и объясняет, почему он не годится; новый маршрут этим не задет, но продуктом не подтверждён.
  - Переменный радиус остаётся недоступным: ни в API5 (определение отвечает только {radius, tangent, array()}), ни в маршруте v1. У IFillet есть члены AddVariableRadius / VariableRadius* — они не измерялись и поддержка не заявляется.
  - ПРИЛЕГАНИЕ ПОВЕРХНОСТИ ПРОВЕРЯЕТСЯ, А ПЕРЕНОС НА ДРУГОЕ РЕБРО — ОТКАЗ (наряд FILLET_REBUILD_STABILITY, 13.10.2026). После операции и сверки перестроения изделие измеряет цилиндр скругления (маршрут face.GetSurface() → GetSurfaceParam() → GetPlacement(), тот же, что публикует kompas_read_topology) и отвергает GEOMETRY_FAILED с details.code = fillet_on_other_edge, partial_effects = true и feature_ref, если ось не параллельна запрошенному ребру или отстоит от смежной грани не на радиус. Отказ идёт ПОСЛЕ отказа на измеренный ноль-результат и ДО сравнения с заявленным ожиданием объёма. Зачем: на теле с равнозначными углами перенос объёмом неразличим (эталонная пластина 100×80×10 — четыре одинаковых угла). 60 «холодных» опытов прямым прибором (--fillet-rebuild, свой экземпляр КОМПАС на опыт) сдвига не воспроизвели ни разу, поэтому причина не объявлена устранённой, а класс закрыт геометрией. Знак изменения объёма больше не утверждается: на ВХОДЯЩЕМ ребре скругление материал ДОБАВЛЯЕТ (новая строка FL28: V = 68019.31416529423 при эталоне Г-пластины 68000, level = geometry_checked). Проверка применима к ПРЯМОМУ ребру; для кривого случай назван в unverified_aspects (fillet_placement_not_checked_on_curve), а не отвергнут.
- `SM-07.native_hole.through_cylindrical`:
  - Сквозной режим числа глубины не принимает: поле depth_mm запрещено контрактом и отвергается до COM (HO.13) — сквозное означает сквозное, а не большую глубину.
- `SM-01.primitive_box`:
  - метаданные установленного приложения есть, исполнения не было
- `AUX-SKETCH.plane_and_profile_lifecycle`:
  - замена и очистка после reopen работают для измеренной области: эскиз на основной XY, профиль — окружность, вырезание сквозное; точка поиска выводится из цилиндрической грани зависимого тела (проба G, строки G10…G10r)
  - вне измеренной области (наклонная плоскость, отрезки, дуги, прямоугольники) отказ явный: CAPABILITY_UNAVAILABLE с derivation=profile_not_circle / plane_not_xy, а не догадка (строка G11)
  - ограничения и размеры эскиза, проецирование и диагностика самопересечения контура — вне текущего покрытия
  - ИЗМЕРЕНО 07.10.2026 (наряд SKETCH_PLANE_REFERENCE_DEVELOPER_PROMPT.md). Форма `plane` у `kompas_create_sketch` и `kompas_set_sketch_plane` — ОДНА и та же: `base` (xy/xz/yz, при необходимости со смещением `offset_mm`) ЛИБО `reference` вида `plane`, ровно одно из двух. Прежнее утверждение этой же строки («форма „только reference“ контрактом НЕ пропускается, поэтому отказ не-плоскости по виду ссылки через контракт недостижим») СНЯТО ИЗМЕРЕНИЕМ, а не пересмотром: `base` больше не обязателен, `null` входит в его перечисление, и все пять форм спрашиваются у обоих инструментов — base+reference, ни одного, reference-грань, reference-ребро, reference+offset_mm дают INVALID_ARGUMENT, ссылка, которой сервер не выдавал, — STALE_REFERENCE (строка `AUXS.02.negative_tests`, 12 постановок, модель не изменилась). Сценарий «плоскость от грани → эскиз по ссылке → бобышка» измерен числом: объём 80000 → 87363.10778185107 при π·12.5²·15, верх z=25, цилиндр r=12.5 один (строка `AUXS.03.create`); перепривязка формой «только reference» переносит тонкое протяжение с оси Z на Y при сохранённом объёме 24000 (`AUXS.04.edit`); после save→close→reopen опора читается обратно из модели типом 14 (`AUXS.05.save_reopen`). Ограничение названо: грань и ребро опорой НЕ являются и не станут.
  - УТОЧНЕНО 07.10.2026 (наряд SKETCH_PLANE_REFERENCE_REWORK_DEVELOPER_PROMPT.md). Прежнее измерение «обратный перенос 7→5 возвращает тот же объект» получено вызовом `TransferInterface(plane, 2, 0)`, где `2` — это `ksAPI7Dual`, то есть перенос в ТОТ ЖЕ API; примечания (2)/(3) страницы `kompasobject_transferinterface.html` прямо говорят, что при совпадении API и при `apiNewType = 0` возвращается ПРИСЛАННЫЙ объект, поэтому тот же объект — документированный ответ на такой вызов, а не свойство ядра. Документированный обратный перенос `TransferInterface(…, ksAPI5Auto = 1, o3d_planeOffset = 14)` проверен отдельно и `ksEntity` НЕ даёт (проба SP, шаг SP.10, три вызова записаны раздельно; отчёт `docs/acceptance/api7/sketch-plane.json`). Поэтому разрешение ссылки вида `plane` в объект модели ПО ИМЕНИ И ТИПУ остаётся — оно и есть маршрут, а допущение «объект API5 того же имени и типа есть тот же объект модели» названо допущением в коде. Предел маршрута назван в ответе отказа: две одноимённые плоскости одного типа в одном документе адресуются неразличимо (ноль или несколько совпадений отказывают с названным числом). Схема `plane`, общая проверка опоры и отказы по виду ссылки этой доработкой НЕ пересматривались.
- `SM-02.base_extrusion.additional_body`:
  - измерено ровно одним маршрутом: изолированный контур вторым БАЗОВЫМ выдавливанием. Приклейка изолированным контуром для этой цели не годится — у base нет выбора тела, и вторая операция обязана быть тоже base
  - второе тело адресуется отдельной ссылкой (EX34), но ссылку нельзя сравнивать со ссылкой из другого снимка: `kompas_list_bodies` перевыпускает строку на каждом вызове (измерено: четыре вызова подряд без мутаций дали четыре разные строки на одно тело). Сверять тела между шагами можно только по габариту или объёму
- `SM-02.base_extrusion.direction_negative`:
  - НАЙДЕН И ИСПРАВЛЕН ДЕФЕКТ 16.09.2026: до починки режим не работал вовсе и при этом числился в каталоге как `mcp_implemented`. `ConfigureBase` вызывал `SetSideParam(true, ...)` безусловно, тогда как `directionType=1` уже означает «обратное направление»; КОМПАС отвечал `Create()=false` → `GEOMETRY_FAILED`. Исправлено `var forward = direction != 1;`
  - измерено после починки: bbox z=[-10,0], V=79999.99999999999 при глубине 10 — точное зеркало direction=positive (bbox z=[0,10], V=80000). Воспроизведено три раза подряд (EX31r)
  - отрицательное направление задаёт сторону −нормали плоскости эскиза, а не «реверс после сборки»: для плоскости XY это −z
- `SM-02.boss_extrusion.blind`:
  - target_body_ref ОБЯЗАТЕЛЕН для boss: без него отказ INVALID_ARGUMENT до COM (EX36)
  - направление «от тела в пустоту» — не ошибка: признак создаётся, тела не меняются, ответ NO_GEOMETRY_CHANGE (EX37). Выбор грани — часть контракта вызывающего
  - НАЙДЕН И ИСПРАВЛЕН ДЕФЕКТ 16.09.2026: boss с directionType=1 работал не всегда — падал с GEOMETRY_FAILED (проверено откатом починки: EX38 давал GEOMETRY_FAILED). Причина та же, что у base: безусловный SetSideParam(true, ...)
  - измерено: boss положительным от верхней грани +9000 (30×30×10) одним телом; boss отрицательным от нижней грани тоже +9000 (EX38)
- `SM-02.boss_extrusion.explicit_target_body`:
  - пред-проверка «контур лежит под заявленным телом» срабатывает ДО мутации: отказ `target_body_contradicts_profile` с габаритом цели и областью профиля в details, ни одно тело не меняется (EX44)
  - проверка сравнивает габариты по двум осям плоскости эскиза, а не вхождение контура в материал: совпадение габаритов необходимо, но достаточно не для всех форм тела
  - измерено на двух телах: выбор малого тела по габариту и применение к нему (EX43, Δ = −392.6990816987236 при ожидании π·5²·5)
- `SM-02.cut_extrusion.blind`:
  - target_body_ref ОБЯЗАТЕЛЕН и для cut: без него отказ INVALID_ARGUMENT до COM
  - глухой вырез снимает ровно π·r²·depth, но ТОЛЬКО когда контур лежит целиком в материале: измерено EX39 (снято 392.69908169873815 при ожидании 392.69908169872417). Контур, свисающий за край тела, снимает лишь свою часть — это измерено отдельно пробой 16.09.2026 (круг на кромке 40×40 снял ровно половину, 196.3495408493618)
  - направление «в пустоту» даёт NO_GEOMETRY_CHANGE, а не ошибку (EX40)
  - правка `ConfigureCut` гардом `forward` выполнена для единообразия трёх операций, но именно вырезанию она НЕ требовалась: безусловный второй вызов SetSideParam(false, ...) сам подавал обратную сторону. Это записано как есть, а не выдано за починку
- `SM-02.cut_extrusion.explicit_target_body`:
  - измерено: вырез применяется к названному телу и ТОЛЬКО к нему — Δмалого = −392.6990816987236, Δбольшого = 0.0 (EX43)
  - контур вне заявленного тела даёт отказ `target_body_contradicts_profile` до мутации (EX44), ревизия и тела не двигаются
  - адресация тела — по ссылке из list_bodies; строку ссылки нельзя сравнивать между снимками (перевыпускается на каждом вызове), сверка тел — по габариту или объёму
- `SM-02.cut_extrusion.direction_symmetric`:
  - симметричный вырез снимает обе половины: измерено 785.3981633974618 при ожидании π·5²·10 = 785.3981633974483, то есть глубину с каждой стороны (EX42)
  - для базового выдавливания симметрия тоже работает и даёт удвоенный объём: bbox z=[-10,10], V=160000 при глубине 10 (EX32)
  - по измерению P2.1 режим `etThroughAll` соблюдается только вместе с directionType=2, и число глубины в нём инертно — поэтому сквозной режим проверяется отдельной строкой SM-02.cut_extrusion.through, а не этой
- `SM-03.base_rotated.full_turn`:
  - НАЙДЕН И ИЗМЕРЕН ПРЯМОЙ МАРШРУТ СОЗДАНИЯ ВРАЩЕНИЯ (прогон 95fa844107ce41609d6278f8f6c5759f, 17.09.2026, build 24.0.0.2799, свой невидимый экземпляр, PID атрибутирован). Вращение создаётся ПРЯМОЙ ФАБРИКОЙ API7, а не определением API5: IModelContainer (достаётся TransferInterface(document, 2 /* ksAPI7Dual */, 0) → IKompasDocument3D.TopPart) → container.Rotateds → IRotateds.Add(ksObj3dTypeEnum) → полученный объект отвечает QI(IRotated) → запись Profile, Axis, Angle[true], Angle[false], Direction, RotatedType[true], ToroidShapeType → Update() → RebuildModel(). ОБОЛОЧКИ API5 NewEntity НЕТ и завершающего API5 Create() НЕТ — именно это отличает измеренный маршрут от всех прежних попыток. Измерено шагом R.24: QI(IRotated)=OK, QI(IRotated1)=OK, QI(IThinParameters)=OK для ВСЕХ ТРЁХ типов (o3d_baseRotated=27, o3d_bossRotated=28, o3d_cutRotated=29), каждый член принят и прочитан обратно, Update()=True, Valid=True, и КАЖДЫЙ из трёх дал тело с аналитическим объёмом: прирост=50265.4824574366 против π·r²·h=50265.4824574367 (r=20, h=40). Итог шага: 3 из 3.
  - ЭТАЛОН ЗАДАНИЯ ПОСТРОЕН И ПРОВЕРЕН НЕЗАВИСИМО (шаг R.25, тот же прогон). Профиль — плоский замкнутый прямоугольник u∈[0,20], v∈[-20,20] мм на плоскости XOY в ЧИСТОМ документе; ось закреплена В ТОЙ ЖЕ ДЕТАЛИ на линии u=0 и построена явно через два контейнера на одном живом объекте детали: IAuxiliaryGeomContainer (достигается ТОЛЬКО через QI) → Axes3D, и IModelContainer → Points3D; ось по двум точкам — Axes3D.Add(o3d_axis2Points=10) → IAxis3DBy2Points с Point1/Point2 и Update() ПОСЛЕ обеих точек. Измерено: Update()=True, Valid=True, тел 0→1, объём после=50265.4824574366 = π·r²·h. Объём дополнен НЕЗАВИСИМОЙ проверкой формы и размера, а не только числом: 1 цилиндрическая грань r=20 h=40, габарит 40×40×40. Смена угла у ТОГО ЖЕ признака 360°→180° дала 25132.7412287183 (полуцилиндр, габарит 40×40×20) — то есть правится СУЩЕСТВУЮЩИЙ признак, а не создаётся второй; смена направления при том же угле объём сохранила; save→close→reopen нашёл признак «Элемент вращения:1» с сохранёнными объёмом, углом и направлением и ПЕРЕПОЛУЧЕННЫМИ ссылками Axis и Profile; повтор всего маршрута на НОВОМ документе дал ровно тот же цилиндр (R25.repeat, R25.repeat.geometry).
  - ПРЕДЕЛЫ МАРШРУТА, ИЗМЕРЕННЫЕ (это ограничивающие факты, а не «не успели»). (1) ОСЬ ОБЯЗАТЕЛЬНА и должна быть настоящим объектом ТОЙ ЖЕ детали: без неё Update()=False, Valid=False и тела не появляется вовсе — R.24 без оси воспроизводил только no-op шага R.19. (2) УГОЛ НЕ НАСЫЩАЕТСЯ, И ПРЕЖНЕЕ «НАСЫЩЕНИЕ НА 180°» ОПРОВЕРГНУТО КАК ДЕФЕКТ ПРИБОРА. Вывод был сделан по F.8: на плите 120×120×40, выдавленной ОДНОСТОРОННЕ (z∈[0,40]), o3d_cutRotated снимал РОВНО 25132.7412287183 при 180°, 270° и 360°. Это число — ПРАВИЛЬНЫЙ объём пересечения инструмента (z∈[−20,20]) с НЕДОСТРОЕННОЙ заготовкой (z∈[0,40]), а не предел развёртки. Опыт F.9 (18.09.2026) поставил плиту, содержащую тело ЦЕЛИКОМ (z∈[−20,20], V0=576000), и получил аналитический сектор: 360° → 50265.4824574366, 180° → 25132.7412287183, 90° → 12566.3706143592, тел 1, цилиндрическая грань r=20 h=40. Угол управляет развёрткой до 360 включительно у ВСЕХ ТРЁХ видов; граница ровно одна — 360, и её стережёт схема (361° отвергается до COM). (3) OperationResult УПРАВЛЯЕТ РЕЗУЛЬТАТОМ, и это измерено управляемым опытом, а не выведено из одного наблюдения. Член живёт только на IRotated1 (у IRotated его нет). Прежняя запись «OperationResult не является переключателем действия» опиралась на единственный прогон R.26 и ОПРОВЕРГНУТА опытом F.10: на ОДНОЙ И ТОЙ ЖЕ геометрии, при неизменном виде фабрики o3d_bossRotated, смена ТОЛЬКО этого поля дала Union → тел 1→1 и прирост 37699.1118430774 (объём минус пересечение), NewBody → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Вид фабрики задаёт, какие значения допустимы (base → новое тело, boss → сращивание, cut → снятие), а значение выбирает результат внутри этого набора; адаптер выводит его из вида фабрики (base→NewBody, boss→Union, cut→Cut). Именно поэтому прежнее «boss не сращивается» было следствием записи NewBody САМИМ ПРИБОРОМ, а не свойством КОМПАС. (4) НАПРАВЛЕНИЕ: измерены все четыре значения ksDirectionTypeEnum. dtNormal и dtBoth дают полуцилиндр, СТОЯЩИЙ ПО ОБЕ СТОРОНЫ оси (габарит x[-20,20]); dtMiddlePlane — односторонний (габарит x[0,20]) и это единственный режим, который действительно ПЕРЕМЕЩАЕТ сектор при неизменном объёме; dtReverse на этом профиле НЕ СТРОИТ НИЧЕГО (Update()=False, тел=0) — воспроизводимый факт, который подлежит сообщению, а не обходу. ВАЖНО: направление различается ГАБАРИТОМ, а не объёмом, поэтому проверять его следует на НЕПОЛНОМ обороте — на полном тело осесимметрично и «сектор переехал» неотличимо по построению (исправлено в приёмке 18.09.2026). (5) Тонкая стенка не включается: IThinParameters → сплошное тело (проверено чтением членов).
  - МАРШРУТ ПЕРЕНЕСЁН В ПРОДУКТ И ПОДТВЕРЖДЁН ПРИЁМКОЙ (18.09.2026): scripts/mcp-smoke.py --rotation-only, 104 строки, 0 FAIL (scratch/mcp-smoke/rotation-acceptance.json); та же группа входит в общий прогон (scripts/mcp-smoke.py, 322 строки, 0 FAIL, scratch/mcp-smoke/smoke-report.json). Маршрут живёт в адаптере, а зонд продуктовой зависимостью НЕ стал: Api5Session.Rotated.cs — обычный partial-класс сеанса, работает через ту же STA-очередь и того же владельца сеанса, что и API5, а в API7 входит единственной точкой Api7Bridge (internal static class Api7Rotated). Инструмент опубликован как kompas_rotated со схемой schemas/kompas_rotated.json (required: sketch_ref, expected_revision, operation, angle_deg, axis_point1_mm, axis_point2_mm; operation ∈ {base,boss,cut}; angle_deg ограничен 0 < angle_deg <= 360 границами схемы; direction ∈ {normal,reverse,both,middle_plane}); схема публикуется тем же генератором, что и остальные инструменты (dotnet run --project src/KompasMcp.Host -- --emit-schemas schemas). Различение видов сделано по ТИПУ ФАБРИКИ, а не по имени или индексу: base/o3d_baseRotated=27 (новое тело), boss/o3d_bossRotated=28 (сращивание с существующим телом), cut/o3d_cutRotated=29 (снятие материала). Измерено приёмкой: RO.1 — base 360° на профиле R20 h40 даёт ЦИЛИНДР V=50265.4824574366 при аналитическом 50265.4824574367, level=geometry_checked, 1 цилиндрическая грань r=20 h=40; RO.3b/RO.3bv — 180° даёт ровно половину (25132.74122871834), то есть угол управляет развёрткой. ВЫРЕЗАНИЕ ПОЛНЫМ ОБОРОТОМ ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.18z/RO.18g — плита 120×120×40, выдавленная СИММЕТРИЧНО (z∈[−20,20], V0=576000), после cut 360° даёт V=525734.5175425634, то есть снято 50265.4824574366 = π·20²·40, при одном теле, цилиндрической грани r=20 h=40 и габарите x,y ±60, z ±20. Правка угла на ТОМ ЖЕ признаке доводит геометрию до аналитики: RO.18e — 360° → 180° → 360° даёт 525734.5175425634 → 550867.2587712816 → 525734.5175425634, уровни geometry_checked. СРАЩИВАНИЕ BOSS ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.17 — плита 120×120×10 (V0=144000), ось лежит В плоскости её нижней грани, тело вращения — цилиндр R20 с осью вдоль Y (z∈[−20,20]), в плиту попадает СЕГМЕНТ диска высотой 10; прирост 34959.6988175884, объём детали 178959.69881758845, тел 1 (было 1). ЭТАЛОН НАРЯДА §5.2 ПОВТОРЁН ЧЕРЕЗ MCP ОТДЕЛЬНОЙ СТРОКОЙ: RO.19 — плита 120×120×10, цилиндр R20 с осью ВДОЛЬ Z (профиль на XOZ), z∈[−20,20]; объём 144000 → 181699.1118430774, прирост 37699.1118430774 = 16000π − 4000π, тел 1, габарит x,y ±60, z ±20, цилиндрическая грань r=20 h=40. Постановка ОТЛИЧАЕТСЯ от RO.2 (там ось ЛЕЖИТ в плоскости нижней грани, и пересечение равно СЕГМЕНТУ диска), поэтому числа разные и сверять их между собой нельзя — каждая строка сверяется со своим аналитическим эталоном. Адресация признака подтверждена измерением, а не догадкой: RO.10t — после выдавливания (25) и вырезания вращением (29) дерево читается как типы ['25','29'], RO.10 — признак адресуем по выданной feature_ref и читается как семейство rotation, "Элемент вращения:1", entity_type_name 29. Внимание: у вращения фабричный номер и номер в дереве СОВПАДАЮТ (27/28/29), в отличие от отверстия (фабрика 52 против дерева 583) — предполагать по аналогии нельзя, измерено. Полный жизненный цикл пройден через реальный MCP ДЛЯ ВСЕХ ТРЁХ ВИДОВ: подавление (RO.11, RO.17s), восстановление (RO.11r, RO.17sr), удаление (RO.12, RO.17d), save→close→reopen с перечитыванием параметров С ДИСКА и ПРОДОЛЖЕНИЕМ ПРАВКИ (RO.13, RO.14, RO.17w), перестроение (RO.17r, RO.18r), правка угла (RO.16, RO.16b, RO.17e, RO.18e). ПРАВКА 18.09.2026: сущность, прочитанная из дерева API5, приходит сырым __ComObject и на QI(IRotated) отвечает отказом, поэтому опознание семейства переведено на НОМЕР ПРИЗНАКА В ДЕРЕВЕ (27/28/29), а адрес — на позицию среди вращений (RotatedOrdinal → FindIndexFor(knownIndex)); без этой правки kompas_get_feature отдавал family=unknown, а kompas_update_feature отказывал на заведомо вращательном признаке. ОТДЕЛЬНО ИЗМЕРЕНО ПРО КОНТРАКТ ССЫЛОК: kompas_rebuild вызывает BumpRevision(..., invalidateAll: true), поэтому ссылка на признак, полученная ДО перестроения, после него отвечает STALE_REFERENCE — это не дефект, а объявленное правило (дескрипторы прежней ревизии перестают разрешаться, потому что решатель мог выдать другие грани и рёбра). Строки RO.17s/RO.17sr поэтому перечитывают дерево и берут СВЕЖУЮ ссылку, как это обязан делать клиент; измерено: та же ссылка, которой RO.17e дважды правила угол, после RO.17r ответила STALE_REFERENCE.
  - ПРИКЛЕИВАНИЕ BOSS ИЗМЕРЕНО И ПОДТВЕРЖДЕНО ПРИЁМКОЙ, прежний отказ снят. Прирост равен ОБЪЁМУ ТЕЛА ВРАЩЕНИЯ МИНУС ПЕРЕСЕЧЕНИЕ, то есть приклейка происходит, а не создаётся второе тело. Управляемый опыт F.10 (проба FullTurnProbe, прогон a7f66e3e7c934b24be15a7ef0df0dd6f, шаги F.9/F.10/F.11, отчёт docs/acceptance/api7/full-turn.json, 21 pass / 0 fail) на ОДНОЙ И ТОЙ ЖЕ геометрии менял ТОЛЬКО поле IRotated1.OperationResult: ksOperationUnion(0) → тел 1→1 и прирост 37699.1118430774 (объём цилиндра 50265.4824574366 минус пересечение с плитой 12566.3706143592), ksOperationNewBody(1) → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Приёмка подтверждает сращивание положительно: RO.17 — плита 120×120×10 (V0=144000) плюс прирост 34959.6988175884, объём 178959.69881758845 при ОДНОМ теле; RO.17g — независимо от числа прочитана цилиндрическая грань r=20 h=40 и габарит x,y ±60, z ±20. ЧИСЛО 34959.6988175884, А НЕ 37699.1118430774, потому что ось бобышки лежит В плоскости нижней грани плиты (z=0), а тело вращения занимает z∈[−20,20]: в плиту попадает СЕГМЕНТ диска высотой 10, а не полный диск. ПРЕЖНИЕ основания отказа (F.6, F.7, R.26) были ДЕФЕКТОМ ПРИБОРА: CreateRotation писала ksOperationNewBody для КАЖДОГО не-cut вида, то есть прибор сам просил второе тело и получал ровно его. Тот же дефект класса «прибор описывает себя, а не предмет», что и 4/tan.
  - ВЫБОР ЦЕЛЕВОГО ТЕЛА ИЗМЕРЕН (F.11) И НЕ ЯВЛЯЕТСЯ ОТКАЗОМ. Селектора тела у IRotated/IRotated1 НЕТ (проверено по интероп-сборке; chooseType/ChooseBodies есть только у определений API5 ksBossRotatedDefinition/ksCutRotatedDefinition), поэтому НАЗНАЧИТЬ цель нельзя. Измерено, что ядро относит операцию к телу, которое ПЕРЕСЕКАЕТ инструмент, и трогает РОВНО ОДНО тело: в детали из двух тел (плита 144000 + брусок 16000) boss/Union дал изменение ровно одного тела на 37699.1118430775, а cut — ровно одного на −12566.3706143592, при неизменном втором. Поэтому адаптер ПРИНИМАЕТ target_body_ref и проверяет его ПОСЛЕ операции по поимённым снимкам тел: если тронуто не то тело, возвращается GEOMETRY_FAILED с partial_effects=true и кодом rotation_target_body_not_the_one_touched, а не молчаливое согласие. Неизвестная ссылка отвергается до мутации (RO.8e: STALE_REFERENCE). ОТДЕЛЬНО ИЗМЕРЕНО: КОМПАС ПЕРЕУПОРЯДОЧИВАЕТ коллекцию тел после операции (наблюдено [144000; 16000] → [16000; 181699.111843077]), поэтому сопоставление тел ведётся по объёму и габариту, а не по индексу, — сравнение по индексу читало перестановку как изменение чужого тела.
  - ОТКАЗЫ, ПОДТВЕРЖДЁННЫЕ ПРИЁМКОЙ (все — до мутации, с неизменным объёмом и ревизией): угол 361° (RO.8a и RO.17n2: code=INVALID_ARGUMENT, «Значение 361 больше допустимого 360») — за полным оборотом развёртки нет; нулевой угол (RO.8b, RO.17n1); направление reverse (RO.8c) — измерено, что при нём вращение НЕ СТРОИТСЯ вовсе (Update()=False, тел=0); тонкая стенка (RO.8d, CAPABILITY_UNAVAILABLE, «маршрут измерен на СПЛОШНОМ теле», IThinParameters.Thin=false); неизвестная ссылка на тело (RO.8e, RO.17n5: STALE_REFERENCE, «не найдена в реестре»); совпадающие точки оси (RO.8f, RO.17n3) — вырожденная ось не задаёт развёртки; точка оси из двух или четырёх чисел вместо трёх (RO.9, RO.9a); неизвестный вид операции (RO.9b) — отвергается перечислением, а не приводится к ближайшему; устаревшая ревизия (RO.9c, RO.17n4). ПРЕЖНЯЯ редакция этого перечня называла среди отказов угол 360° и 270° «потому что развёртка насыщается на 180°», а также target_body_ref (RO.8e) и многотельную деталь (RO.9d) «потому что маршрут выбора тела не измерялся». Оба утверждения ОПРОВЕРГНУТЫ измерением: 360° ПРИНИМАЕТСЯ и строит полный оборот (RO.1, RO.18z), а многотельная деталь не отвергается — операция относится к пересекаемому телу и трогает ровно одно (RO.9d, опыт F.11). Отвергается только выход за 360, и отвергается он ГРАНИЦЕЙ СХЕМЫ (maximum: 360), поэтому текст правила режима на 361° недостижим из tools/call по построению — это записано, а не замаскировано. Ось обязательна и задаётся ТРЕМЯ числами на точку: при чтении из контракта она строится по двум точкам через IAuxiliaryGeomContainer.Axes3D (достигается только через QI) и IModelContainer.Points3D, Update() ПОСЛЕ обеих точек.
  - ПРЕЖНЯЯ ЗАПИСЬ (17.09.2026, до переноса; НЕ ПОДЛЕЖИТ ПЕРЕЧИТЫВАНИЮ как текущая). «ПРОДУКТА НА ЭТОМ МАРШРУТЕ НЕТ» — это было верно, пока маршрут жил только в исследовательском зонде tools/KompasMcp.Api7Probe/RotationProbe.cs: поиском 17.09.2026 в src/ не находилось ни одного вызова Rotateds/IRotated, строки SM-03 не имели ни схемы параметров, ни адаптерного маршрута, ни тестов приёмки. Основание сохраняется в записи намеренно: без него читатель не поймёт, ПОЧЕМУ прежний вердикт был именно таким, и не примет его за нынешнее состояние.
  - ПОЛНЫЙ ОБОРОТ ПОДТВЕРЖДЁН ПРИЁМКОЙ ПРОДУКТА. RO.1: base 360° на профиле R20 h40 даёт ЦИЛИНДР V=50265.4824574366 при аналитическом 50265.4824574367, level=geometry_checked, тел=1, ось=есть, угол_прочитан=360, направление dtNormal. Форма подтверждена НЕЗАВИСИМО от числа: RO.1g — одна цилиндрическая поверхность r=20 h=40 читается обратно из тела. Пропорциональность угла измерена рядом: RO.3b/RO.3bv — 180° даёт ровно половину (25132.74122871834), то есть 2·V(180°) = V(360°), и это отличает «полный оборот» от «записанного числа 360». Первое тело создаётся в ПУСТОМ документе — это и есть измеренный смысл вида base. ПРЕЖНЯЯ редакция этой записи утверждала полный оборот по прогону с углом 180° — то есть выводила «полный» из «половинного»; это было логической ошибкой доказательства, и она исправлена: теперь строка опирается на прогон с углом 360, а 180 стоит рядом как контроль пропорциональности.
  - ВИД base СОЗДАЁТ ПЕРВОЕ ТЕЛО — это его измеренный смысл, а не запрет на многотельную деталь. Прежняя редакция этого ограничения утверждала, что base в детали с существующим телом отвергается; это ОПРОВЕРГНУТО опытом F.11 и приёмкой RO.9d — ядро относит операцию к ПЕРЕСЕКАЕМОМУ телу и трогает ровно одно, поэтому отказ снят, а выбор проверяется ПОСЛЕ операции по поимённым снимкам тел (см. факт о выборе тела).
  - ПОЛНЫЙ ОБОРОТ РАБОТАЕТ У ВСЕХ ТРЁХ ВИДОВ, и прежнее «у вырезания снимается только половина» ОПРОВЕРГНУТО: на cut 360° снимает ровно π·20²·40 = 50265.4824574366 (RO.18z/RO.18g, плита 120×120×40 с V0=576000, одно тело, грань r=20 h=40). Прежний вывод был следствием ОДНОСТОРОННЕЙ плиты в опыте F.8 (z∈[0,40] при теле z∈[−20,20]): 25132.7412287183 было правильным объёмом пересечения для той постановки, а не пределом развёртки.
- `SM-03.base_rotated.partial_angle`:
  - НАЙДЕН И ИЗМЕРЕН ПРЯМОЙ МАРШРУТ СОЗДАНИЯ ВРАЩЕНИЯ (прогон 95fa844107ce41609d6278f8f6c5759f, 17.09.2026, build 24.0.0.2799, свой невидимый экземпляр, PID атрибутирован). Вращение создаётся ПРЯМОЙ ФАБРИКОЙ API7, а не определением API5: IModelContainer (достаётся TransferInterface(document, 2 /* ksAPI7Dual */, 0) → IKompasDocument3D.TopPart) → container.Rotateds → IRotateds.Add(ksObj3dTypeEnum) → полученный объект отвечает QI(IRotated) → запись Profile, Axis, Angle[true], Angle[false], Direction, RotatedType[true], ToroidShapeType → Update() → RebuildModel(). ОБОЛОЧКИ API5 NewEntity НЕТ и завершающего API5 Create() НЕТ — именно это отличает измеренный маршрут от всех прежних попыток. Измерено шагом R.24: QI(IRotated)=OK, QI(IRotated1)=OK, QI(IThinParameters)=OK для ВСЕХ ТРЁХ типов (o3d_baseRotated=27, o3d_bossRotated=28, o3d_cutRotated=29), каждый член принят и прочитан обратно, Update()=True, Valid=True, и КАЖДЫЙ из трёх дал тело с аналитическим объёмом: прирост=50265.4824574366 против π·r²·h=50265.4824574367 (r=20, h=40). Итог шага: 3 из 3.
  - ЭТАЛОН ЗАДАНИЯ ПОСТРОЕН И ПРОВЕРЕН НЕЗАВИСИМО (шаг R.25, тот же прогон). Профиль — плоский замкнутый прямоугольник u∈[0,20], v∈[-20,20] мм на плоскости XOY в ЧИСТОМ документе; ось закреплена В ТОЙ ЖЕ ДЕТАЛИ на линии u=0 и построена явно через два контейнера на одном живом объекте детали: IAuxiliaryGeomContainer (достигается ТОЛЬКО через QI) → Axes3D, и IModelContainer → Points3D; ось по двум точкам — Axes3D.Add(o3d_axis2Points=10) → IAxis3DBy2Points с Point1/Point2 и Update() ПОСЛЕ обеих точек. Измерено: Update()=True, Valid=True, тел 0→1, объём после=50265.4824574366 = π·r²·h. Объём дополнен НЕЗАВИСИМОЙ проверкой формы и размера, а не только числом: 1 цилиндрическая грань r=20 h=40, габарит 40×40×40. Смена угла у ТОГО ЖЕ признака 360°→180° дала 25132.7412287183 (полуцилиндр, габарит 40×40×20) — то есть правится СУЩЕСТВУЮЩИЙ признак, а не создаётся второй; смена направления при том же угле объём сохранила; save→close→reopen нашёл признак «Элемент вращения:1» с сохранёнными объёмом, углом и направлением и ПЕРЕПОЛУЧЕННЫМИ ссылками Axis и Profile; повтор всего маршрута на НОВОМ документе дал ровно тот же цилиндр (R25.repeat, R25.repeat.geometry).
  - ПРЕДЕЛЫ МАРШРУТА, ИЗМЕРЕННЫЕ (это ограничивающие факты, а не «не успели»). (1) ОСЬ ОБЯЗАТЕЛЬНА и должна быть настоящим объектом ТОЙ ЖЕ детали: без неё Update()=False, Valid=False и тела не появляется вовсе — R.24 без оси воспроизводил только no-op шага R.19. (2) УГОЛ НЕ НАСЫЩАЕТСЯ, И ПРЕЖНЕЕ «НАСЫЩЕНИЕ НА 180°» ОПРОВЕРГНУТО КАК ДЕФЕКТ ПРИБОРА. Вывод был сделан по F.8: на плите 120×120×40, выдавленной ОДНОСТОРОННЕ (z∈[0,40]), o3d_cutRotated снимал РОВНО 25132.7412287183 при 180°, 270° и 360°. Это число — ПРАВИЛЬНЫЙ объём пересечения инструмента (z∈[−20,20]) с НЕДОСТРОЕННОЙ заготовкой (z∈[0,40]), а не предел развёртки. Опыт F.9 (18.09.2026) поставил плиту, содержащую тело ЦЕЛИКОМ (z∈[−20,20], V0=576000), и получил аналитический сектор: 360° → 50265.4824574366, 180° → 25132.7412287183, 90° → 12566.3706143592, тел 1, цилиндрическая грань r=20 h=40. Угол управляет развёрткой до 360 включительно у ВСЕХ ТРЁХ видов; граница ровно одна — 360, и её стережёт схема (361° отвергается до COM). (3) OperationResult УПРАВЛЯЕТ РЕЗУЛЬТАТОМ, и это измерено управляемым опытом, а не выведено из одного наблюдения. Член живёт только на IRotated1 (у IRotated его нет). Прежняя запись «OperationResult не является переключателем действия» опиралась на единственный прогон R.26 и ОПРОВЕРГНУТА опытом F.10: на ОДНОЙ И ТОЙ ЖЕ геометрии, при неизменном виде фабрики o3d_bossRotated, смена ТОЛЬКО этого поля дала Union → тел 1→1 и прирост 37699.1118430774 (объём минус пересечение), NewBody → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Вид фабрики задаёт, какие значения допустимы (base → новое тело, boss → сращивание, cut → снятие), а значение выбирает результат внутри этого набора; адаптер выводит его из вида фабрики (base→NewBody, boss→Union, cut→Cut). Именно поэтому прежнее «boss не сращивается» было следствием записи NewBody САМИМ ПРИБОРОМ, а не свойством КОМПАС. (4) НАПРАВЛЕНИЕ: измерены все четыре значения ksDirectionTypeEnum. dtNormal и dtBoth дают полуцилиндр, СТОЯЩИЙ ПО ОБЕ СТОРОНЫ оси (габарит x[-20,20]); dtMiddlePlane — односторонний (габарит x[0,20]) и это единственный режим, который действительно ПЕРЕМЕЩАЕТ сектор при неизменном объёме; dtReverse на этом профиле НЕ СТРОИТ НИЧЕГО (Update()=False, тел=0) — воспроизводимый факт, который подлежит сообщению, а не обходу. ВАЖНО: направление различается ГАБАРИТОМ, а не объёмом, поэтому проверять его следует на НЕПОЛНОМ обороте — на полном тело осесимметрично и «сектор переехал» неотличимо по построению (исправлено в приёмке 18.09.2026). (5) Тонкая стенка не включается: IThinParameters → сплошное тело (проверено чтением членов).
  - МАРШРУТ ПЕРЕНЕСЁН В ПРОДУКТ И ПОДТВЕРЖДЁН ПРИЁМКОЙ (18.09.2026): scripts/mcp-smoke.py --rotation-only, 104 строки, 0 FAIL (scratch/mcp-smoke/rotation-acceptance.json); та же группа входит в общий прогон (scripts/mcp-smoke.py, 322 строки, 0 FAIL, scratch/mcp-smoke/smoke-report.json). Маршрут живёт в адаптере, а зонд продуктовой зависимостью НЕ стал: Api5Session.Rotated.cs — обычный partial-класс сеанса, работает через ту же STA-очередь и того же владельца сеанса, что и API5, а в API7 входит единственной точкой Api7Bridge (internal static class Api7Rotated). Инструмент опубликован как kompas_rotated со схемой schemas/kompas_rotated.json (required: sketch_ref, expected_revision, operation, angle_deg, axis_point1_mm, axis_point2_mm; operation ∈ {base,boss,cut}; angle_deg ограничен 0 < angle_deg <= 360 границами схемы; direction ∈ {normal,reverse,both,middle_plane}); схема публикуется тем же генератором, что и остальные инструменты (dotnet run --project src/KompasMcp.Host -- --emit-schemas schemas). Различение видов сделано по ТИПУ ФАБРИКИ, а не по имени или индексу: base/o3d_baseRotated=27 (новое тело), boss/o3d_bossRotated=28 (сращивание с существующим телом), cut/o3d_cutRotated=29 (снятие материала). Измерено приёмкой: RO.1 — base 360° на профиле R20 h40 даёт ЦИЛИНДР V=50265.4824574366 при аналитическом 50265.4824574367, level=geometry_checked, 1 цилиндрическая грань r=20 h=40; RO.3b/RO.3bv — 180° даёт ровно половину (25132.74122871834), то есть угол управляет развёрткой. ВЫРЕЗАНИЕ ПОЛНЫМ ОБОРОТОМ ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.18z/RO.18g — плита 120×120×40, выдавленная СИММЕТРИЧНО (z∈[−20,20], V0=576000), после cut 360° даёт V=525734.5175425634, то есть снято 50265.4824574366 = π·20²·40, при одном теле, цилиндрической грани r=20 h=40 и габарите x,y ±60, z ±20. Правка угла на ТОМ ЖЕ признаке доводит геометрию до аналитики: RO.18e — 360° → 180° → 360° даёт 525734.5175425634 → 550867.2587712816 → 525734.5175425634, уровни geometry_checked. СРАЩИВАНИЕ BOSS ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.17 — плита 120×120×10 (V0=144000), ось лежит В плоскости её нижней грани, тело вращения — цилиндр R20 с осью вдоль Y (z∈[−20,20]), в плиту попадает СЕГМЕНТ диска высотой 10; прирост 34959.6988175884, объём детали 178959.69881758845, тел 1 (было 1). ЭТАЛОН НАРЯДА §5.2 ПОВТОРЁН ЧЕРЕЗ MCP ОТДЕЛЬНОЙ СТРОКОЙ: RO.19 — плита 120×120×10, цилиндр R20 с осью ВДОЛЬ Z (профиль на XOZ), z∈[−20,20]; объём 144000 → 181699.1118430774, прирост 37699.1118430774 = 16000π − 4000π, тел 1, габарит x,y ±60, z ±20, цилиндрическая грань r=20 h=40. Постановка ОТЛИЧАЕТСЯ от RO.2 (там ось ЛЕЖИТ в плоскости нижней грани, и пересечение равно СЕГМЕНТУ диска), поэтому числа разные и сверять их между собой нельзя — каждая строка сверяется со своим аналитическим эталоном. Адресация признака подтверждена измерением, а не догадкой: RO.10t — после выдавливания (25) и вырезания вращением (29) дерево читается как типы ['25','29'], RO.10 — признак адресуем по выданной feature_ref и читается как семейство rotation, "Элемент вращения:1", entity_type_name 29. Внимание: у вращения фабричный номер и номер в дереве СОВПАДАЮТ (27/28/29), в отличие от отверстия (фабрика 52 против дерева 583) — предполагать по аналогии нельзя, измерено. Полный жизненный цикл пройден через реальный MCP ДЛЯ ВСЕХ ТРЁХ ВИДОВ: подавление (RO.11, RO.17s), восстановление (RO.11r, RO.17sr), удаление (RO.12, RO.17d), save→close→reopen с перечитыванием параметров С ДИСКА и ПРОДОЛЖЕНИЕМ ПРАВКИ (RO.13, RO.14, RO.17w), перестроение (RO.17r, RO.18r), правка угла (RO.16, RO.16b, RO.17e, RO.18e). ПРАВКА 18.09.2026: сущность, прочитанная из дерева API5, приходит сырым __ComObject и на QI(IRotated) отвечает отказом, поэтому опознание семейства переведено на НОМЕР ПРИЗНАКА В ДЕРЕВЕ (27/28/29), а адрес — на позицию среди вращений (RotatedOrdinal → FindIndexFor(knownIndex)); без этой правки kompas_get_feature отдавал family=unknown, а kompas_update_feature отказывал на заведомо вращательном признаке. ОТДЕЛЬНО ИЗМЕРЕНО ПРО КОНТРАКТ ССЫЛОК: kompas_rebuild вызывает BumpRevision(..., invalidateAll: true), поэтому ссылка на признак, полученная ДО перестроения, после него отвечает STALE_REFERENCE — это не дефект, а объявленное правило (дескрипторы прежней ревизии перестают разрешаться, потому что решатель мог выдать другие грани и рёбра). Строки RO.17s/RO.17sr поэтому перечитывают дерево и берут СВЕЖУЮ ссылку, как это обязан делать клиент; измерено: та же ссылка, которой RO.17e дважды правила угол, после RO.17r ответила STALE_REFERENCE.
  - ПРИКЛЕИВАНИЕ BOSS ИЗМЕРЕНО И ПОДТВЕРЖДЕНО ПРИЁМКОЙ, прежний отказ снят. Прирост равен ОБЪЁМУ ТЕЛА ВРАЩЕНИЯ МИНУС ПЕРЕСЕЧЕНИЕ, то есть приклейка происходит, а не создаётся второе тело. Управляемый опыт F.10 (проба FullTurnProbe, прогон a7f66e3e7c934b24be15a7ef0df0dd6f, шаги F.9/F.10/F.11, отчёт docs/acceptance/api7/full-turn.json, 21 pass / 0 fail) на ОДНОЙ И ТОЙ ЖЕ геометрии менял ТОЛЬКО поле IRotated1.OperationResult: ksOperationUnion(0) → тел 1→1 и прирост 37699.1118430774 (объём цилиндра 50265.4824574366 минус пересечение с плитой 12566.3706143592), ksOperationNewBody(1) → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Приёмка подтверждает сращивание положительно: RO.17 — плита 120×120×10 (V0=144000) плюс прирост 34959.6988175884, объём 178959.69881758845 при ОДНОМ теле; RO.17g — независимо от числа прочитана цилиндрическая грань r=20 h=40 и габарит x,y ±60, z ±20. ЧИСЛО 34959.6988175884, А НЕ 37699.1118430774, потому что ось бобышки лежит В плоскости нижней грани плиты (z=0), а тело вращения занимает z∈[−20,20]: в плиту попадает СЕГМЕНТ диска высотой 10, а не полный диск. ПРЕЖНИЕ основания отказа (F.6, F.7, R.26) были ДЕФЕКТОМ ПРИБОРА: CreateRotation писала ksOperationNewBody для КАЖДОГО не-cut вида, то есть прибор сам просил второе тело и получал ровно его. Тот же дефект класса «прибор описывает себя, а не предмет», что и 4/tan.
  - ВЫБОР ЦЕЛЕВОГО ТЕЛА ИЗМЕРЕН (F.11) И НЕ ЯВЛЯЕТСЯ ОТКАЗОМ. Селектора тела у IRotated/IRotated1 НЕТ (проверено по интероп-сборке; chooseType/ChooseBodies есть только у определений API5 ksBossRotatedDefinition/ksCutRotatedDefinition), поэтому НАЗНАЧИТЬ цель нельзя. Измерено, что ядро относит операцию к телу, которое ПЕРЕСЕКАЕТ инструмент, и трогает РОВНО ОДНО тело: в детали из двух тел (плита 144000 + брусок 16000) boss/Union дал изменение ровно одного тела на 37699.1118430775, а cut — ровно одного на −12566.3706143592, при неизменном втором. Поэтому адаптер ПРИНИМАЕТ target_body_ref и проверяет его ПОСЛЕ операции по поимённым снимкам тел: если тронуто не то тело, возвращается GEOMETRY_FAILED с partial_effects=true и кодом rotation_target_body_not_the_one_touched, а не молчаливое согласие. Неизвестная ссылка отвергается до мутации (RO.8e: STALE_REFERENCE). ОТДЕЛЬНО ИЗМЕРЕНО: КОМПАС ПЕРЕУПОРЯДОЧИВАЕТ коллекцию тел после операции (наблюдено [144000; 16000] → [16000; 181699.111843077]), поэтому сопоставление тел ведётся по объёму и габариту, а не по индексу, — сравнение по индексу читало перестановку как изменение чужого тела.
  - ОТКАЗЫ, ПОДТВЕРЖДЁННЫЕ ПРИЁМКОЙ (все — до мутации, с неизменным объёмом и ревизией): угол 361° (RO.8a и RO.17n2: code=INVALID_ARGUMENT, «Значение 361 больше допустимого 360») — за полным оборотом развёртки нет; нулевой угол (RO.8b, RO.17n1); направление reverse (RO.8c) — измерено, что при нём вращение НЕ СТРОИТСЯ вовсе (Update()=False, тел=0); тонкая стенка (RO.8d, CAPABILITY_UNAVAILABLE, «маршрут измерен на СПЛОШНОМ теле», IThinParameters.Thin=false); неизвестная ссылка на тело (RO.8e, RO.17n5: STALE_REFERENCE, «не найдена в реестре»); совпадающие точки оси (RO.8f, RO.17n3) — вырожденная ось не задаёт развёртки; точка оси из двух или четырёх чисел вместо трёх (RO.9, RO.9a); неизвестный вид операции (RO.9b) — отвергается перечислением, а не приводится к ближайшему; устаревшая ревизия (RO.9c, RO.17n4). ПРЕЖНЯЯ редакция этого перечня называла среди отказов угол 360° и 270° «потому что развёртка насыщается на 180°», а также target_body_ref (RO.8e) и многотельную деталь (RO.9d) «потому что маршрут выбора тела не измерялся». Оба утверждения ОПРОВЕРГНУТЫ измерением: 360° ПРИНИМАЕТСЯ и строит полный оборот (RO.1, RO.18z), а многотельная деталь не отвергается — операция относится к пересекаемому телу и трогает ровно одно (RO.9d, опыт F.11). Отвергается только выход за 360, и отвергается он ГРАНИЦЕЙ СХЕМЫ (maximum: 360), поэтому текст правила режима на 361° недостижим из tools/call по построению — это записано, а не замаскировано. Ось обязательна и задаётся ТРЕМЯ числами на точку: при чтении из контракта она строится по двум точкам через IAuxiliaryGeomContainer.Axes3D (достигается только через QI) и IModelContainer.Points3D, Update() ПОСЛЕ обеих точек.
  - ПРЕЖНЯЯ ЗАПИСЬ (17.09.2026, до переноса; НЕ ПОДЛЕЖИТ ПЕРЕЧИТЫВАНИЮ как текущая). «ПРОДУКТА НА ЭТОМ МАРШРУТЕ НЕТ» — это было верно, пока маршрут жил только в исследовательском зонде tools/KompasMcp.Api7Probe/RotationProbe.cs: поиском 17.09.2026 в src/ не находилось ни одного вызова Rotateds/IRotated, строки SM-03 не имели ни схемы параметров, ни адаптерного маршрута, ни тестов приёмки. Основание сохраняется в записи намеренно: без него читатель не поймёт, ПОЧЕМУ прежний вердикт был именно таким, и не примет его за нынешнее состояние.
  - ЧАСТИЧНЫЙ УГОЛ ПОДТВЕРЖДЁН ПРИЁМКОЙ и оказался ДОЛЕЙ ОБОРОТА, а не «насыщением»: RO.4 — 90° даёт V=12566.370614359172; RO.4v сверяет его с четвертью полного (4·V=50265.48245743669 против V(360°)=50265.482457) и читает угол обратно как 90 — то есть угол УПРАВЛЯЕТ развёрткой, и правится тот же признак, а не создаётся второй. Пропорциональность подтверждена на ДВУХ точках (RO.4v: 90°, RO.3bv: 180°), поэтому утверждение «развёртка линейна по углу» опирается на измерение, а не на одну точку. Граница 360 — измеренная: RO.8 принял 360° и построил полный оборот, RO.8a отверг 361° по границам схемы с неизменным объёмом и ревизией, RO.8b отвергает ноль.
  - УГОЛ НЕ НАСЫЩАЕТСЯ НА 180° — это опровергнуто: 360° даёт ПОЛНЫЙ цилиндр, 180° ровно половину, 90° ровно четверть (RO.1/RO.3b/RO.4, опытно F.1). Прежняя формулировка «насыщение на 180°» описывала ТОЛЬКО вырезание и была ошибочно распространена на всё семейство; она заменена измеренной линейностью с верхней границей 360.
  - Angle[false] сам по себе материалом не управляет, но РАВЕНСТВО Angle[true]=Angle[false] развёртку ДВОИТ (F.1c: 180/180 = полный цилиндр). Поэтому адаптер всегда пишет Angle[false]=0 — иначе «угол 180» означал бы 360.
  - Допустимый угол ограничен СХЕМОЙ, а не кодом адаптера: ноль и 361° отвергаются валидацией Host до COM, поэтому отказ виден клиенту раньше, чем открыт сеанс (RO.8a, RO.8b).
- `SM-03.base_rotated.axis_explicit`:
  - НАЙДЕН И ИЗМЕРЕН ПРЯМОЙ МАРШРУТ СОЗДАНИЯ ВРАЩЕНИЯ (прогон 95fa844107ce41609d6278f8f6c5759f, 17.09.2026, build 24.0.0.2799, свой невидимый экземпляр, PID атрибутирован). Вращение создаётся ПРЯМОЙ ФАБРИКОЙ API7, а не определением API5: IModelContainer (достаётся TransferInterface(document, 2 /* ksAPI7Dual */, 0) → IKompasDocument3D.TopPart) → container.Rotateds → IRotateds.Add(ksObj3dTypeEnum) → полученный объект отвечает QI(IRotated) → запись Profile, Axis, Angle[true], Angle[false], Direction, RotatedType[true], ToroidShapeType → Update() → RebuildModel(). ОБОЛОЧКИ API5 NewEntity НЕТ и завершающего API5 Create() НЕТ — именно это отличает измеренный маршрут от всех прежних попыток. Измерено шагом R.24: QI(IRotated)=OK, QI(IRotated1)=OK, QI(IThinParameters)=OK для ВСЕХ ТРЁХ типов (o3d_baseRotated=27, o3d_bossRotated=28, o3d_cutRotated=29), каждый член принят и прочитан обратно, Update()=True, Valid=True, и КАЖДЫЙ из трёх дал тело с аналитическим объёмом: прирост=50265.4824574366 против π·r²·h=50265.4824574367 (r=20, h=40). Итог шага: 3 из 3.
  - ЭТАЛОН ЗАДАНИЯ ПОСТРОЕН И ПРОВЕРЕН НЕЗАВИСИМО (шаг R.25, тот же прогон). Профиль — плоский замкнутый прямоугольник u∈[0,20], v∈[-20,20] мм на плоскости XOY в ЧИСТОМ документе; ось закреплена В ТОЙ ЖЕ ДЕТАЛИ на линии u=0 и построена явно через два контейнера на одном живом объекте детали: IAuxiliaryGeomContainer (достигается ТОЛЬКО через QI) → Axes3D, и IModelContainer → Points3D; ось по двум точкам — Axes3D.Add(o3d_axis2Points=10) → IAxis3DBy2Points с Point1/Point2 и Update() ПОСЛЕ обеих точек. Измерено: Update()=True, Valid=True, тел 0→1, объём после=50265.4824574366 = π·r²·h. Объём дополнен НЕЗАВИСИМОЙ проверкой формы и размера, а не только числом: 1 цилиндрическая грань r=20 h=40, габарит 40×40×40. Смена угла у ТОГО ЖЕ признака 360°→180° дала 25132.7412287183 (полуцилиндр, габарит 40×40×20) — то есть правится СУЩЕСТВУЮЩИЙ признак, а не создаётся второй; смена направления при том же угле объём сохранила; save→close→reopen нашёл признак «Элемент вращения:1» с сохранёнными объёмом, углом и направлением и ПЕРЕПОЛУЧЕННЫМИ ссылками Axis и Profile; повтор всего маршрута на НОВОМ документе дал ровно тот же цилиндр (R25.repeat, R25.repeat.geometry).
  - ПРЕДЕЛЫ МАРШРУТА, ИЗМЕРЕННЫЕ (это ограничивающие факты, а не «не успели»). (1) ОСЬ ОБЯЗАТЕЛЬНА и должна быть настоящим объектом ТОЙ ЖЕ детали: без неё Update()=False, Valid=False и тела не появляется вовсе — R.24 без оси воспроизводил только no-op шага R.19. (2) УГОЛ НЕ НАСЫЩАЕТСЯ, И ПРЕЖНЕЕ «НАСЫЩЕНИЕ НА 180°» ОПРОВЕРГНУТО КАК ДЕФЕКТ ПРИБОРА. Вывод был сделан по F.8: на плите 120×120×40, выдавленной ОДНОСТОРОННЕ (z∈[0,40]), o3d_cutRotated снимал РОВНО 25132.7412287183 при 180°, 270° и 360°. Это число — ПРАВИЛЬНЫЙ объём пересечения инструмента (z∈[−20,20]) с НЕДОСТРОЕННОЙ заготовкой (z∈[0,40]), а не предел развёртки. Опыт F.9 (18.09.2026) поставил плиту, содержащую тело ЦЕЛИКОМ (z∈[−20,20], V0=576000), и получил аналитический сектор: 360° → 50265.4824574366, 180° → 25132.7412287183, 90° → 12566.3706143592, тел 1, цилиндрическая грань r=20 h=40. Угол управляет развёрткой до 360 включительно у ВСЕХ ТРЁХ видов; граница ровно одна — 360, и её стережёт схема (361° отвергается до COM). (3) OperationResult УПРАВЛЯЕТ РЕЗУЛЬТАТОМ, и это измерено управляемым опытом, а не выведено из одного наблюдения. Член живёт только на IRotated1 (у IRotated его нет). Прежняя запись «OperationResult не является переключателем действия» опиралась на единственный прогон R.26 и ОПРОВЕРГНУТА опытом F.10: на ОДНОЙ И ТОЙ ЖЕ геометрии, при неизменном виде фабрики o3d_bossRotated, смена ТОЛЬКО этого поля дала Union → тел 1→1 и прирост 37699.1118430774 (объём минус пересечение), NewBody → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Вид фабрики задаёт, какие значения допустимы (base → новое тело, boss → сращивание, cut → снятие), а значение выбирает результат внутри этого набора; адаптер выводит его из вида фабрики (base→NewBody, boss→Union, cut→Cut). Именно поэтому прежнее «boss не сращивается» было следствием записи NewBody САМИМ ПРИБОРОМ, а не свойством КОМПАС. (4) НАПРАВЛЕНИЕ: измерены все четыре значения ksDirectionTypeEnum. dtNormal и dtBoth дают полуцилиндр, СТОЯЩИЙ ПО ОБЕ СТОРОНЫ оси (габарит x[-20,20]); dtMiddlePlane — односторонний (габарит x[0,20]) и это единственный режим, который действительно ПЕРЕМЕЩАЕТ сектор при неизменном объёме; dtReverse на этом профиле НЕ СТРОИТ НИЧЕГО (Update()=False, тел=0) — воспроизводимый факт, который подлежит сообщению, а не обходу. ВАЖНО: направление различается ГАБАРИТОМ, а не объёмом, поэтому проверять его следует на НЕПОЛНОМ обороте — на полном тело осесимметрично и «сектор переехал» неотличимо по построению (исправлено в приёмке 18.09.2026). (5) Тонкая стенка не включается: IThinParameters → сплошное тело (проверено чтением членов).
  - МАРШРУТ ПЕРЕНЕСЁН В ПРОДУКТ И ПОДТВЕРЖДЁН ПРИЁМКОЙ (18.09.2026): scripts/mcp-smoke.py --rotation-only, 104 строки, 0 FAIL (scratch/mcp-smoke/rotation-acceptance.json); та же группа входит в общий прогон (scripts/mcp-smoke.py, 322 строки, 0 FAIL, scratch/mcp-smoke/smoke-report.json). Маршрут живёт в адаптере, а зонд продуктовой зависимостью НЕ стал: Api5Session.Rotated.cs — обычный partial-класс сеанса, работает через ту же STA-очередь и того же владельца сеанса, что и API5, а в API7 входит единственной точкой Api7Bridge (internal static class Api7Rotated). Инструмент опубликован как kompas_rotated со схемой schemas/kompas_rotated.json (required: sketch_ref, expected_revision, operation, angle_deg, axis_point1_mm, axis_point2_mm; operation ∈ {base,boss,cut}; angle_deg ограничен 0 < angle_deg <= 360 границами схемы; direction ∈ {normal,reverse,both,middle_plane}); схема публикуется тем же генератором, что и остальные инструменты (dotnet run --project src/KompasMcp.Host -- --emit-schemas schemas). Различение видов сделано по ТИПУ ФАБРИКИ, а не по имени или индексу: base/o3d_baseRotated=27 (новое тело), boss/o3d_bossRotated=28 (сращивание с существующим телом), cut/o3d_cutRotated=29 (снятие материала). Измерено приёмкой: RO.1 — base 360° на профиле R20 h40 даёт ЦИЛИНДР V=50265.4824574366 при аналитическом 50265.4824574367, level=geometry_checked, 1 цилиндрическая грань r=20 h=40; RO.3b/RO.3bv — 180° даёт ровно половину (25132.74122871834), то есть угол управляет развёрткой. ВЫРЕЗАНИЕ ПОЛНЫМ ОБОРОТОМ ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.18z/RO.18g — плита 120×120×40, выдавленная СИММЕТРИЧНО (z∈[−20,20], V0=576000), после cut 360° даёт V=525734.5175425634, то есть снято 50265.4824574366 = π·20²·40, при одном теле, цилиндрической грани r=20 h=40 и габарите x,y ±60, z ±20. Правка угла на ТОМ ЖЕ признаке доводит геометрию до аналитики: RO.18e — 360° → 180° → 360° даёт 525734.5175425634 → 550867.2587712816 → 525734.5175425634, уровни geometry_checked. СРАЩИВАНИЕ BOSS ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.17 — плита 120×120×10 (V0=144000), ось лежит В плоскости её нижней грани, тело вращения — цилиндр R20 с осью вдоль Y (z∈[−20,20]), в плиту попадает СЕГМЕНТ диска высотой 10; прирост 34959.6988175884, объём детали 178959.69881758845, тел 1 (было 1). ЭТАЛОН НАРЯДА §5.2 ПОВТОРЁН ЧЕРЕЗ MCP ОТДЕЛЬНОЙ СТРОКОЙ: RO.19 — плита 120×120×10, цилиндр R20 с осью ВДОЛЬ Z (профиль на XOZ), z∈[−20,20]; объём 144000 → 181699.1118430774, прирост 37699.1118430774 = 16000π − 4000π, тел 1, габарит x,y ±60, z ±20, цилиндрическая грань r=20 h=40. Постановка ОТЛИЧАЕТСЯ от RO.2 (там ось ЛЕЖИТ в плоскости нижней грани, и пересечение равно СЕГМЕНТУ диска), поэтому числа разные и сверять их между собой нельзя — каждая строка сверяется со своим аналитическим эталоном. Адресация признака подтверждена измерением, а не догадкой: RO.10t — после выдавливания (25) и вырезания вращением (29) дерево читается как типы ['25','29'], RO.10 — признак адресуем по выданной feature_ref и читается как семейство rotation, "Элемент вращения:1", entity_type_name 29. Внимание: у вращения фабричный номер и номер в дереве СОВПАДАЮТ (27/28/29), в отличие от отверстия (фабрика 52 против дерева 583) — предполагать по аналогии нельзя, измерено. Полный жизненный цикл пройден через реальный MCP ДЛЯ ВСЕХ ТРЁХ ВИДОВ: подавление (RO.11, RO.17s), восстановление (RO.11r, RO.17sr), удаление (RO.12, RO.17d), save→close→reopen с перечитыванием параметров С ДИСКА и ПРОДОЛЖЕНИЕМ ПРАВКИ (RO.13, RO.14, RO.17w), перестроение (RO.17r, RO.18r), правка угла (RO.16, RO.16b, RO.17e, RO.18e). ПРАВКА 18.09.2026: сущность, прочитанная из дерева API5, приходит сырым __ComObject и на QI(IRotated) отвечает отказом, поэтому опознание семейства переведено на НОМЕР ПРИЗНАКА В ДЕРЕВЕ (27/28/29), а адрес — на позицию среди вращений (RotatedOrdinal → FindIndexFor(knownIndex)); без этой правки kompas_get_feature отдавал family=unknown, а kompas_update_feature отказывал на заведомо вращательном признаке. ОТДЕЛЬНО ИЗМЕРЕНО ПРО КОНТРАКТ ССЫЛОК: kompas_rebuild вызывает BumpRevision(..., invalidateAll: true), поэтому ссылка на признак, полученная ДО перестроения, после него отвечает STALE_REFERENCE — это не дефект, а объявленное правило (дескрипторы прежней ревизии перестают разрешаться, потому что решатель мог выдать другие грани и рёбра). Строки RO.17s/RO.17sr поэтому перечитывают дерево и берут СВЕЖУЮ ссылку, как это обязан делать клиент; измерено: та же ссылка, которой RO.17e дважды правила угол, после RO.17r ответила STALE_REFERENCE.
  - ПРИКЛЕИВАНИЕ BOSS ИЗМЕРЕНО И ПОДТВЕРЖДЕНО ПРИЁМКОЙ, прежний отказ снят. Прирост равен ОБЪЁМУ ТЕЛА ВРАЩЕНИЯ МИНУС ПЕРЕСЕЧЕНИЕ, то есть приклейка происходит, а не создаётся второе тело. Управляемый опыт F.10 (проба FullTurnProbe, прогон a7f66e3e7c934b24be15a7ef0df0dd6f, шаги F.9/F.10/F.11, отчёт docs/acceptance/api7/full-turn.json, 21 pass / 0 fail) на ОДНОЙ И ТОЙ ЖЕ геометрии менял ТОЛЬКО поле IRotated1.OperationResult: ksOperationUnion(0) → тел 1→1 и прирост 37699.1118430774 (объём цилиндра 50265.4824574366 минус пересечение с плитой 12566.3706143592), ksOperationNewBody(1) → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Приёмка подтверждает сращивание положительно: RO.17 — плита 120×120×10 (V0=144000) плюс прирост 34959.6988175884, объём 178959.69881758845 при ОДНОМ теле; RO.17g — независимо от числа прочитана цилиндрическая грань r=20 h=40 и габарит x,y ±60, z ±20. ЧИСЛО 34959.6988175884, А НЕ 37699.1118430774, потому что ось бобышки лежит В плоскости нижней грани плиты (z=0), а тело вращения занимает z∈[−20,20]: в плиту попадает СЕГМЕНТ диска высотой 10, а не полный диск. ПРЕЖНИЕ основания отказа (F.6, F.7, R.26) были ДЕФЕКТОМ ПРИБОРА: CreateRotation писала ksOperationNewBody для КАЖДОГО не-cut вида, то есть прибор сам просил второе тело и получал ровно его. Тот же дефект класса «прибор описывает себя, а не предмет», что и 4/tan.
  - ВЫБОР ЦЕЛЕВОГО ТЕЛА ИЗМЕРЕН (F.11) И НЕ ЯВЛЯЕТСЯ ОТКАЗОМ. Селектора тела у IRotated/IRotated1 НЕТ (проверено по интероп-сборке; chooseType/ChooseBodies есть только у определений API5 ksBossRotatedDefinition/ksCutRotatedDefinition), поэтому НАЗНАЧИТЬ цель нельзя. Измерено, что ядро относит операцию к телу, которое ПЕРЕСЕКАЕТ инструмент, и трогает РОВНО ОДНО тело: в детали из двух тел (плита 144000 + брусок 16000) boss/Union дал изменение ровно одного тела на 37699.1118430775, а cut — ровно одного на −12566.3706143592, при неизменном втором. Поэтому адаптер ПРИНИМАЕТ target_body_ref и проверяет его ПОСЛЕ операции по поимённым снимкам тел: если тронуто не то тело, возвращается GEOMETRY_FAILED с partial_effects=true и кодом rotation_target_body_not_the_one_touched, а не молчаливое согласие. Неизвестная ссылка отвергается до мутации (RO.8e: STALE_REFERENCE). ОТДЕЛЬНО ИЗМЕРЕНО: КОМПАС ПЕРЕУПОРЯДОЧИВАЕТ коллекцию тел после операции (наблюдено [144000; 16000] → [16000; 181699.111843077]), поэтому сопоставление тел ведётся по объёму и габариту, а не по индексу, — сравнение по индексу читало перестановку как изменение чужого тела.
  - ОТКАЗЫ, ПОДТВЕРЖДЁННЫЕ ПРИЁМКОЙ (все — до мутации, с неизменным объёмом и ревизией): угол 361° (RO.8a и RO.17n2: code=INVALID_ARGUMENT, «Значение 361 больше допустимого 360») — за полным оборотом развёртки нет; нулевой угол (RO.8b, RO.17n1); направление reverse (RO.8c) — измерено, что при нём вращение НЕ СТРОИТСЯ вовсе (Update()=False, тел=0); тонкая стенка (RO.8d, CAPABILITY_UNAVAILABLE, «маршрут измерен на СПЛОШНОМ теле», IThinParameters.Thin=false); неизвестная ссылка на тело (RO.8e, RO.17n5: STALE_REFERENCE, «не найдена в реестре»); совпадающие точки оси (RO.8f, RO.17n3) — вырожденная ось не задаёт развёртки; точка оси из двух или четырёх чисел вместо трёх (RO.9, RO.9a); неизвестный вид операции (RO.9b) — отвергается перечислением, а не приводится к ближайшему; устаревшая ревизия (RO.9c, RO.17n4). ПРЕЖНЯЯ редакция этого перечня называла среди отказов угол 360° и 270° «потому что развёртка насыщается на 180°», а также target_body_ref (RO.8e) и многотельную деталь (RO.9d) «потому что маршрут выбора тела не измерялся». Оба утверждения ОПРОВЕРГНУТЫ измерением: 360° ПРИНИМАЕТСЯ и строит полный оборот (RO.1, RO.18z), а многотельная деталь не отвергается — операция относится к пересекаемому телу и трогает ровно одно (RO.9d, опыт F.11). Отвергается только выход за 360, и отвергается он ГРАНИЦЕЙ СХЕМЫ (maximum: 360), поэтому текст правила режима на 361° недостижим из tools/call по построению — это записано, а не замаскировано. Ось обязательна и задаётся ТРЕМЯ числами на точку: при чтении из контракта она строится по двум точкам через IAuxiliaryGeomContainer.Axes3D (достигается только через QI) и IModelContainer.Points3D, Update() ПОСЛЕ обеих точек.
  - ПРЕЖНЯЯ ЗАПИСЬ (17.09.2026, до переноса; НЕ ПОДЛЕЖИТ ПЕРЕЧИТЫВАНИЮ как текущая). «ПРОДУКТА НА ЭТОМ МАРШРУТЕ НЕТ» — это было верно, пока маршрут жил только в исследовательском зонде tools/KompasMcp.Api7Probe/RotationProbe.cs: поиском 17.09.2026 в src/ не находилось ни одного вызова Rotateds/IRotated, строки SM-03 не имели ни схемы параметров, ни адаптерного маршрута, ни тестов приёмки. Основание сохраняется в записи намеренно: без него читатель не поймёт, ПОЧЕМУ прежний вердикт был именно таким, и не примет его за нынешнее состояние.
  - ОСЬ ПОДТВЕРЖДЕНА ПРИЁМКОЙ как обязательный вход, а не как удобство. Она строится по двум точкам через два РАЗНЫХ контейнера на одном живом объекте детали: IAuxiliaryGeomContainer (достигается ТОЛЬКО через QI, как и IHoleDisposal в SM-07) → Axes3D, и IModelContainer → Points3D; Update() фиксируется ПОСЛЕ обеих точек. RO.5 измеряет габарит полуцилиндра и подтверждает, что ось лежит ВНУТРИ него (x ∈ [−20, 20]), а RO.6 — что middle_plane отличается габаритом при том же объёме, то есть сектор действительно переехал. Вырожденная ось отвергается до мутации: RO.8f (совпадающие точки), RO.9/RO.9a (точка из двух или четырёх чисел вместо трёх) — ось встала бы не туда, и это отказ, а не догадка.
  - ОСЬ ОБЯЗАТЕЛЬНА и должна быть настоящим объектом ТОЙ ЖЕ детали: без неё признак не собирается вовсе (Update()=False, Valid=False, тела нет; R.24).
  - ПЕРЕНОС ЧУЖОЙ ОСИ НЕ РАБОТАЕТ (SetAxis(чужой)=False, R.23) — это факт о ПЕРЕНОСЕ, а не о создании, и продуктовой подачи «взять ось из другого признака» поэтому нет.
  - Точка оси задаётся РОВНО ТРЕМЯ числами: два или четыре отвергаются до COM (RO.9, RO.9a), потому что вектор из двух чисел оставил бы третью координату на догадку сервера, а в ответе оказалась бы не та ось.
- `SM-03.boss_rotated.full_turn`:
  - НАЙДЕН И ИЗМЕРЕН ПРЯМОЙ МАРШРУТ СОЗДАНИЯ ВРАЩЕНИЯ (прогон 95fa844107ce41609d6278f8f6c5759f, 17.09.2026, build 24.0.0.2799, свой невидимый экземпляр, PID атрибутирован). Вращение создаётся ПРЯМОЙ ФАБРИКОЙ API7, а не определением API5: IModelContainer (достаётся TransferInterface(document, 2 /* ksAPI7Dual */, 0) → IKompasDocument3D.TopPart) → container.Rotateds → IRotateds.Add(ksObj3dTypeEnum) → полученный объект отвечает QI(IRotated) → запись Profile, Axis, Angle[true], Angle[false], Direction, RotatedType[true], ToroidShapeType → Update() → RebuildModel(). ОБОЛОЧКИ API5 NewEntity НЕТ и завершающего API5 Create() НЕТ — именно это отличает измеренный маршрут от всех прежних попыток. Измерено шагом R.24: QI(IRotated)=OK, QI(IRotated1)=OK, QI(IThinParameters)=OK для ВСЕХ ТРЁХ типов (o3d_baseRotated=27, o3d_bossRotated=28, o3d_cutRotated=29), каждый член принят и прочитан обратно, Update()=True, Valid=True, и КАЖДЫЙ из трёх дал тело с аналитическим объёмом: прирост=50265.4824574366 против π·r²·h=50265.4824574367 (r=20, h=40). Итог шага: 3 из 3.
  - ЭТАЛОН ЗАДАНИЯ ПОСТРОЕН И ПРОВЕРЕН НЕЗАВИСИМО (шаг R.25, тот же прогон). Профиль — плоский замкнутый прямоугольник u∈[0,20], v∈[-20,20] мм на плоскости XOY в ЧИСТОМ документе; ось закреплена В ТОЙ ЖЕ ДЕТАЛИ на линии u=0 и построена явно через два контейнера на одном живом объекте детали: IAuxiliaryGeomContainer (достигается ТОЛЬКО через QI) → Axes3D, и IModelContainer → Points3D; ось по двум точкам — Axes3D.Add(o3d_axis2Points=10) → IAxis3DBy2Points с Point1/Point2 и Update() ПОСЛЕ обеих точек. Измерено: Update()=True, Valid=True, тел 0→1, объём после=50265.4824574366 = π·r²·h. Объём дополнен НЕЗАВИСИМОЙ проверкой формы и размера, а не только числом: 1 цилиндрическая грань r=20 h=40, габарит 40×40×40. Смена угла у ТОГО ЖЕ признака 360°→180° дала 25132.7412287183 (полуцилиндр, габарит 40×40×20) — то есть правится СУЩЕСТВУЮЩИЙ признак, а не создаётся второй; смена направления при том же угле объём сохранила; save→close→reopen нашёл признак «Элемент вращения:1» с сохранёнными объёмом, углом и направлением и ПЕРЕПОЛУЧЕННЫМИ ссылками Axis и Profile; повтор всего маршрута на НОВОМ документе дал ровно тот же цилиндр (R25.repeat, R25.repeat.geometry).
  - ПРЕДЕЛЫ МАРШРУТА, ИЗМЕРЕННЫЕ (это ограничивающие факты, а не «не успели»). (1) ОСЬ ОБЯЗАТЕЛЬНА и должна быть настоящим объектом ТОЙ ЖЕ детали: без неё Update()=False, Valid=False и тела не появляется вовсе — R.24 без оси воспроизводил только no-op шага R.19. (2) УГОЛ НЕ НАСЫЩАЕТСЯ, И ПРЕЖНЕЕ «НАСЫЩЕНИЕ НА 180°» ОПРОВЕРГНУТО КАК ДЕФЕКТ ПРИБОРА. Вывод был сделан по F.8: на плите 120×120×40, выдавленной ОДНОСТОРОННЕ (z∈[0,40]), o3d_cutRotated снимал РОВНО 25132.7412287183 при 180°, 270° и 360°. Это число — ПРАВИЛЬНЫЙ объём пересечения инструмента (z∈[−20,20]) с НЕДОСТРОЕННОЙ заготовкой (z∈[0,40]), а не предел развёртки. Опыт F.9 (18.09.2026) поставил плиту, содержащую тело ЦЕЛИКОМ (z∈[−20,20], V0=576000), и получил аналитический сектор: 360° → 50265.4824574366, 180° → 25132.7412287183, 90° → 12566.3706143592, тел 1, цилиндрическая грань r=20 h=40. Угол управляет развёрткой до 360 включительно у ВСЕХ ТРЁХ видов; граница ровно одна — 360, и её стережёт схема (361° отвергается до COM). (3) OperationResult УПРАВЛЯЕТ РЕЗУЛЬТАТОМ, и это измерено управляемым опытом, а не выведено из одного наблюдения. Член живёт только на IRotated1 (у IRotated его нет). Прежняя запись «OperationResult не является переключателем действия» опиралась на единственный прогон R.26 и ОПРОВЕРГНУТА опытом F.10: на ОДНОЙ И ТОЙ ЖЕ геометрии, при неизменном виде фабрики o3d_bossRotated, смена ТОЛЬКО этого поля дала Union → тел 1→1 и прирост 37699.1118430774 (объём минус пересечение), NewBody → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Вид фабрики задаёт, какие значения допустимы (base → новое тело, boss → сращивание, cut → снятие), а значение выбирает результат внутри этого набора; адаптер выводит его из вида фабрики (base→NewBody, boss→Union, cut→Cut). Именно поэтому прежнее «boss не сращивается» было следствием записи NewBody САМИМ ПРИБОРОМ, а не свойством КОМПАС. (4) НАПРАВЛЕНИЕ: измерены все четыре значения ksDirectionTypeEnum. dtNormal и dtBoth дают полуцилиндр, СТОЯЩИЙ ПО ОБЕ СТОРОНЫ оси (габарит x[-20,20]); dtMiddlePlane — односторонний (габарит x[0,20]) и это единственный режим, который действительно ПЕРЕМЕЩАЕТ сектор при неизменном объёме; dtReverse на этом профиле НЕ СТРОИТ НИЧЕГО (Update()=False, тел=0) — воспроизводимый факт, который подлежит сообщению, а не обходу. ВАЖНО: направление различается ГАБАРИТОМ, а не объёмом, поэтому проверять его следует на НЕПОЛНОМ обороте — на полном тело осесимметрично и «сектор переехал» неотличимо по построению (исправлено в приёмке 18.09.2026). (5) Тонкая стенка не включается: IThinParameters → сплошное тело (проверено чтением членов).
  - МАРШРУТ ПЕРЕНЕСЁН В ПРОДУКТ И ПОДТВЕРЖДЁН ПРИЁМКОЙ (18.09.2026): scripts/mcp-smoke.py --rotation-only, 104 строки, 0 FAIL (scratch/mcp-smoke/rotation-acceptance.json); та же группа входит в общий прогон (scripts/mcp-smoke.py, 322 строки, 0 FAIL, scratch/mcp-smoke/smoke-report.json). Маршрут живёт в адаптере, а зонд продуктовой зависимостью НЕ стал: Api5Session.Rotated.cs — обычный partial-класс сеанса, работает через ту же STA-очередь и того же владельца сеанса, что и API5, а в API7 входит единственной точкой Api7Bridge (internal static class Api7Rotated). Инструмент опубликован как kompas_rotated со схемой schemas/kompas_rotated.json (required: sketch_ref, expected_revision, operation, angle_deg, axis_point1_mm, axis_point2_mm; operation ∈ {base,boss,cut}; angle_deg ограничен 0 < angle_deg <= 360 границами схемы; direction ∈ {normal,reverse,both,middle_plane}); схема публикуется тем же генератором, что и остальные инструменты (dotnet run --project src/KompasMcp.Host -- --emit-schemas schemas). Различение видов сделано по ТИПУ ФАБРИКИ, а не по имени или индексу: base/o3d_baseRotated=27 (новое тело), boss/o3d_bossRotated=28 (сращивание с существующим телом), cut/o3d_cutRotated=29 (снятие материала). Измерено приёмкой: RO.1 — base 360° на профиле R20 h40 даёт ЦИЛИНДР V=50265.4824574366 при аналитическом 50265.4824574367, level=geometry_checked, 1 цилиндрическая грань r=20 h=40; RO.3b/RO.3bv — 180° даёт ровно половину (25132.74122871834), то есть угол управляет развёрткой. ВЫРЕЗАНИЕ ПОЛНЫМ ОБОРОТОМ ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.18z/RO.18g — плита 120×120×40, выдавленная СИММЕТРИЧНО (z∈[−20,20], V0=576000), после cut 360° даёт V=525734.5175425634, то есть снято 50265.4824574366 = π·20²·40, при одном теле, цилиндрической грани r=20 h=40 и габарите x,y ±60, z ±20. Правка угла на ТОМ ЖЕ признаке доводит геометрию до аналитики: RO.18e — 360° → 180° → 360° даёт 525734.5175425634 → 550867.2587712816 → 525734.5175425634, уровни geometry_checked. СРАЩИВАНИЕ BOSS ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.17 — плита 120×120×10 (V0=144000), ось лежит В плоскости её нижней грани, тело вращения — цилиндр R20 с осью вдоль Y (z∈[−20,20]), в плиту попадает СЕГМЕНТ диска высотой 10; прирост 34959.6988175884, объём детали 178959.69881758845, тел 1 (было 1). ЭТАЛОН НАРЯДА §5.2 ПОВТОРЁН ЧЕРЕЗ MCP ОТДЕЛЬНОЙ СТРОКОЙ: RO.19 — плита 120×120×10, цилиндр R20 с осью ВДОЛЬ Z (профиль на XOZ), z∈[−20,20]; объём 144000 → 181699.1118430774, прирост 37699.1118430774 = 16000π − 4000π, тел 1, габарит x,y ±60, z ±20, цилиндрическая грань r=20 h=40. Постановка ОТЛИЧАЕТСЯ от RO.2 (там ось ЛЕЖИТ в плоскости нижней грани, и пересечение равно СЕГМЕНТУ диска), поэтому числа разные и сверять их между собой нельзя — каждая строка сверяется со своим аналитическим эталоном. Адресация признака подтверждена измерением, а не догадкой: RO.10t — после выдавливания (25) и вырезания вращением (29) дерево читается как типы ['25','29'], RO.10 — признак адресуем по выданной feature_ref и читается как семейство rotation, "Элемент вращения:1", entity_type_name 29. Внимание: у вращения фабричный номер и номер в дереве СОВПАДАЮТ (27/28/29), в отличие от отверстия (фабрика 52 против дерева 583) — предполагать по аналогии нельзя, измерено. Полный жизненный цикл пройден через реальный MCP ДЛЯ ВСЕХ ТРЁХ ВИДОВ: подавление (RO.11, RO.17s), восстановление (RO.11r, RO.17sr), удаление (RO.12, RO.17d), save→close→reopen с перечитыванием параметров С ДИСКА и ПРОДОЛЖЕНИЕМ ПРАВКИ (RO.13, RO.14, RO.17w), перестроение (RO.17r, RO.18r), правка угла (RO.16, RO.16b, RO.17e, RO.18e). ПРАВКА 18.09.2026: сущность, прочитанная из дерева API5, приходит сырым __ComObject и на QI(IRotated) отвечает отказом, поэтому опознание семейства переведено на НОМЕР ПРИЗНАКА В ДЕРЕВЕ (27/28/29), а адрес — на позицию среди вращений (RotatedOrdinal → FindIndexFor(knownIndex)); без этой правки kompas_get_feature отдавал family=unknown, а kompas_update_feature отказывал на заведомо вращательном признаке. ОТДЕЛЬНО ИЗМЕРЕНО ПРО КОНТРАКТ ССЫЛОК: kompas_rebuild вызывает BumpRevision(..., invalidateAll: true), поэтому ссылка на признак, полученная ДО перестроения, после него отвечает STALE_REFERENCE — это не дефект, а объявленное правило (дескрипторы прежней ревизии перестают разрешаться, потому что решатель мог выдать другие грани и рёбра). Строки RO.17s/RO.17sr поэтому перечитывают дерево и берут СВЕЖУЮ ссылку, как это обязан делать клиент; измерено: та же ссылка, которой RO.17e дважды правила угол, после RO.17r ответила STALE_REFERENCE.
  - ПРИКЛЕИВАНИЕ BOSS ИЗМЕРЕНО И ПОДТВЕРЖДЕНО ПРИЁМКОЙ, прежний отказ снят. Прирост равен ОБЪЁМУ ТЕЛА ВРАЩЕНИЯ МИНУС ПЕРЕСЕЧЕНИЕ, то есть приклейка происходит, а не создаётся второе тело. Управляемый опыт F.10 (проба FullTurnProbe, прогон a7f66e3e7c934b24be15a7ef0df0dd6f, шаги F.9/F.10/F.11, отчёт docs/acceptance/api7/full-turn.json, 21 pass / 0 fail) на ОДНОЙ И ТОЙ ЖЕ геометрии менял ТОЛЬКО поле IRotated1.OperationResult: ksOperationUnion(0) → тел 1→1 и прирост 37699.1118430774 (объём цилиндра 50265.4824574366 минус пересечение с плитой 12566.3706143592), ksOperationNewBody(1) → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Приёмка подтверждает сращивание положительно: RO.17 — плита 120×120×10 (V0=144000) плюс прирост 34959.6988175884, объём 178959.69881758845 при ОДНОМ теле; RO.17g — независимо от числа прочитана цилиндрическая грань r=20 h=40 и габарит x,y ±60, z ±20. ЧИСЛО 34959.6988175884, А НЕ 37699.1118430774, потому что ось бобышки лежит В плоскости нижней грани плиты (z=0), а тело вращения занимает z∈[−20,20]: в плиту попадает СЕГМЕНТ диска высотой 10, а не полный диск. ПРЕЖНИЕ основания отказа (F.6, F.7, R.26) были ДЕФЕКТОМ ПРИБОРА: CreateRotation писала ksOperationNewBody для КАЖДОГО не-cut вида, то есть прибор сам просил второе тело и получал ровно его. Тот же дефект класса «прибор описывает себя, а не предмет», что и 4/tan.
  - ВЫБОР ЦЕЛЕВОГО ТЕЛА ИЗМЕРЕН (F.11) И НЕ ЯВЛЯЕТСЯ ОТКАЗОМ. Селектора тела у IRotated/IRotated1 НЕТ (проверено по интероп-сборке; chooseType/ChooseBodies есть только у определений API5 ksBossRotatedDefinition/ksCutRotatedDefinition), поэтому НАЗНАЧИТЬ цель нельзя. Измерено, что ядро относит операцию к телу, которое ПЕРЕСЕКАЕТ инструмент, и трогает РОВНО ОДНО тело: в детали из двух тел (плита 144000 + брусок 16000) boss/Union дал изменение ровно одного тела на 37699.1118430775, а cut — ровно одного на −12566.3706143592, при неизменном втором. Поэтому адаптер ПРИНИМАЕТ target_body_ref и проверяет его ПОСЛЕ операции по поимённым снимкам тел: если тронуто не то тело, возвращается GEOMETRY_FAILED с partial_effects=true и кодом rotation_target_body_not_the_one_touched, а не молчаливое согласие. Неизвестная ссылка отвергается до мутации (RO.8e: STALE_REFERENCE). ОТДЕЛЬНО ИЗМЕРЕНО: КОМПАС ПЕРЕУПОРЯДОЧИВАЕТ коллекцию тел после операции (наблюдено [144000; 16000] → [16000; 181699.111843077]), поэтому сопоставление тел ведётся по объёму и габариту, а не по индексу, — сравнение по индексу читало перестановку как изменение чужого тела.
  - ОТКАЗЫ, ПОДТВЕРЖДЁННЫЕ ПРИЁМКОЙ (все — до мутации, с неизменным объёмом и ревизией): угол 361° (RO.8a и RO.17n2: code=INVALID_ARGUMENT, «Значение 361 больше допустимого 360») — за полным оборотом развёртки нет; нулевой угол (RO.8b, RO.17n1); направление reverse (RO.8c) — измерено, что при нём вращение НЕ СТРОИТСЯ вовсе (Update()=False, тел=0); тонкая стенка (RO.8d, CAPABILITY_UNAVAILABLE, «маршрут измерен на СПЛОШНОМ теле», IThinParameters.Thin=false); неизвестная ссылка на тело (RO.8e, RO.17n5: STALE_REFERENCE, «не найдена в реестре»); совпадающие точки оси (RO.8f, RO.17n3) — вырожденная ось не задаёт развёртки; точка оси из двух или четырёх чисел вместо трёх (RO.9, RO.9a); неизвестный вид операции (RO.9b) — отвергается перечислением, а не приводится к ближайшему; устаревшая ревизия (RO.9c, RO.17n4). ПРЕЖНЯЯ редакция этого перечня называла среди отказов угол 360° и 270° «потому что развёртка насыщается на 180°», а также target_body_ref (RO.8e) и многотельную деталь (RO.9d) «потому что маршрут выбора тела не измерялся». Оба утверждения ОПРОВЕРГНУТЫ измерением: 360° ПРИНИМАЕТСЯ и строит полный оборот (RO.1, RO.18z), а многотельная деталь не отвергается — операция относится к пересекаемому телу и трогает ровно одно (RO.9d, опыт F.11). Отвергается только выход за 360, и отвергается он ГРАНИЦЕЙ СХЕМЫ (maximum: 360), поэтому текст правила режима на 361° недостижим из tools/call по построению — это записано, а не замаскировано. Ось обязательна и задаётся ТРЕМЯ числами на точку: при чтении из контракта она строится по двум точкам через IAuxiliaryGeomContainer.Axes3D (достигается только через QI) и IModelContainer.Points3D, Update() ПОСЛЕ обеих точек.
  - ПРЕЖНЯЯ ЗАПИСЬ (17.09.2026, до переноса; НЕ ПОДЛЕЖИТ ПЕРЕЧИТЫВАНИЮ как текущая). «ПРОДУКТА НА ЭТОМ МАРШРУТЕ НЕТ» — это было верно, пока маршрут жил только в исследовательском зонде tools/KompasMcp.Api7Probe/RotationProbe.cs: поиском 17.09.2026 в src/ не находилось ни одного вызова Rotateds/IRotated, строки SM-03 не имели ни схемы параметров, ни адаптерного маршрута, ни тестов приёмки. Основание сохраняется в записи намеренно: без него читатель не поймёт, ПОЧЕМУ прежний вердикт был именно таким, и не примет его за нынешнее состояние.
  - ПРИКЛЕЙКА BOSS ПОДТВЕРЖДЕНА ПРИЁМКОЙ ПОЛОЖИТЕЛЬНО, а прежний отказ был следствием ДЕФЕКТА ПРИБОРА. RO.17: на плите 120×120×10 (V0=144000) boss 360° даёт объём 178959.69881758845, то есть прирост 34959.6988175884 при ОДНОМ теле (тел 1 → 1). Прирост равен ОБЪЁМУ ТЕЛА ВРАЩЕНИЯ МИНУС ПЕРЕСЕЧЕНИЕ, а не целому цилиндру, — именно это и отличает приклейку от второго тела. Форма подтверждена независимо от числа: RO.17g — цилиндрическая грань r=20 h=40 и габарит x,y ±60, z ±20. Пропорциональность угла проверена на ТОМ ЖЕ признаке: RO.17e — 360° → 180° → 360° даёт 178959.69881758845 → 153826.95758887005 → 178959.69881758845 при уровне geometry_checked. ПРЕЖНЯЯ редакция этой записи утверждала, что соединение ИЗМЕРЕНО КАК ОТСУТСТВУЮЩЕЕ, и опиралась на F.6/F.7 и R.26. Основание опровергнуто: CreateRotation писала ksOperationNewBody для КАЖДОГО не-cut вида, то есть прибор САМ просил второе тело и получал ровно его. Управляемый опыт F.10 на одной и той же геометрии, где менялось ТОЛЬКО поле OperationResult, дал Union → тел 1→1 и прирост 37699.1118430774, NewBody → тел 1→2 и прирост 50265.4824574366. Код возврата и наличие признака в дереве по-прежнему НЕ являются доказательством приклейки: доказательство — изменение объёма, сверенное с аналитическим пересечением.
  - ПРИРОСТ ЗАВИСИТ ОТ ТОГО, ГДЕ ЛЕЖИТ ОСЬ, и это не отговорка, а часть утверждения. Здесь ось лежит В плоскости нижней грани плиты (z=0), а тело вращения занимает z∈[−20,20], поэтому в плиту попадает СЕГМЕНТ диска высотой 10: прирост 34959.6988175884 = 50265.4824574366 − 382.6445909962073·10. Ожидание 37699.1118430774 (π·R²·H − π·R²·t) описывает цилиндр, СТОЯЩИЙ на плите, то есть ДРУГУЮ постановку, и подставлять его сюда нельзя. Записано потому, что такая подстановка дала бы «провал» на верном продукте — ровно это и произошло в пробе F.6/F.7.
  - ЦЕЛЕВОЕ ТЕЛО операции задать НЕЛЬЗЯ, но и отказывать в нём больше не нужно: поле target_body_ref ПРИНИМАЕТСЯ, а результат проверяется ПОСЛЕ операции по поимённым снимкам тел (см. факт о выборе тела). Неизвестная ссылка отвергается до мутации (RO.8e, RO.17n5).
  - У ЗАГОТОВКИ ЭТОЙ СТРОКИ НЕТ ЗАВИСИМЫХ ПРИЗНАКОВ, поэтому отказ DEPENDENT_FEATURES на ней НЕДОСТИЖИМ по построению. Это записано, а не выдано за проверку: сам механизм отказа измерен строкой BG21 на паре «базовое выдавливание + вырез». RO.17d поэтому проверяет удаление БЕЗ подтверждения зависимых: признак исчез (2 → 1), плита цела, объём вернулся к 144000, тел 1.
- `SM-03.cut_rotated.full_turn`:
  - НАЙДЕН И ИЗМЕРЕН ПРЯМОЙ МАРШРУТ СОЗДАНИЯ ВРАЩЕНИЯ (прогон 95fa844107ce41609d6278f8f6c5759f, 17.09.2026, build 24.0.0.2799, свой невидимый экземпляр, PID атрибутирован). Вращение создаётся ПРЯМОЙ ФАБРИКОЙ API7, а не определением API5: IModelContainer (достаётся TransferInterface(document, 2 /* ksAPI7Dual */, 0) → IKompasDocument3D.TopPart) → container.Rotateds → IRotateds.Add(ksObj3dTypeEnum) → полученный объект отвечает QI(IRotated) → запись Profile, Axis, Angle[true], Angle[false], Direction, RotatedType[true], ToroidShapeType → Update() → RebuildModel(). ОБОЛОЧКИ API5 NewEntity НЕТ и завершающего API5 Create() НЕТ — именно это отличает измеренный маршрут от всех прежних попыток. Измерено шагом R.24: QI(IRotated)=OK, QI(IRotated1)=OK, QI(IThinParameters)=OK для ВСЕХ ТРЁХ типов (o3d_baseRotated=27, o3d_bossRotated=28, o3d_cutRotated=29), каждый член принят и прочитан обратно, Update()=True, Valid=True, и КАЖДЫЙ из трёх дал тело с аналитическим объёмом: прирост=50265.4824574366 против π·r²·h=50265.4824574367 (r=20, h=40). Итог шага: 3 из 3.
  - ЭТАЛОН ЗАДАНИЯ ПОСТРОЕН И ПРОВЕРЕН НЕЗАВИСИМО (шаг R.25, тот же прогон). Профиль — плоский замкнутый прямоугольник u∈[0,20], v∈[-20,20] мм на плоскости XOY в ЧИСТОМ документе; ось закреплена В ТОЙ ЖЕ ДЕТАЛИ на линии u=0 и построена явно через два контейнера на одном живом объекте детали: IAuxiliaryGeomContainer (достигается ТОЛЬКО через QI) → Axes3D, и IModelContainer → Points3D; ось по двум точкам — Axes3D.Add(o3d_axis2Points=10) → IAxis3DBy2Points с Point1/Point2 и Update() ПОСЛЕ обеих точек. Измерено: Update()=True, Valid=True, тел 0→1, объём после=50265.4824574366 = π·r²·h. Объём дополнен НЕЗАВИСИМОЙ проверкой формы и размера, а не только числом: 1 цилиндрическая грань r=20 h=40, габарит 40×40×40. Смена угла у ТОГО ЖЕ признака 360°→180° дала 25132.7412287183 (полуцилиндр, габарит 40×40×20) — то есть правится СУЩЕСТВУЮЩИЙ признак, а не создаётся второй; смена направления при том же угле объём сохранила; save→close→reopen нашёл признак «Элемент вращения:1» с сохранёнными объёмом, углом и направлением и ПЕРЕПОЛУЧЕННЫМИ ссылками Axis и Profile; повтор всего маршрута на НОВОМ документе дал ровно тот же цилиндр (R25.repeat, R25.repeat.geometry).
  - ПРЕДЕЛЫ МАРШРУТА, ИЗМЕРЕННЫЕ (это ограничивающие факты, а не «не успели»). (1) ОСЬ ОБЯЗАТЕЛЬНА и должна быть настоящим объектом ТОЙ ЖЕ детали: без неё Update()=False, Valid=False и тела не появляется вовсе — R.24 без оси воспроизводил только no-op шага R.19. (2) УГОЛ НЕ НАСЫЩАЕТСЯ, И ПРЕЖНЕЕ «НАСЫЩЕНИЕ НА 180°» ОПРОВЕРГНУТО КАК ДЕФЕКТ ПРИБОРА. Вывод был сделан по F.8: на плите 120×120×40, выдавленной ОДНОСТОРОННЕ (z∈[0,40]), o3d_cutRotated снимал РОВНО 25132.7412287183 при 180°, 270° и 360°. Это число — ПРАВИЛЬНЫЙ объём пересечения инструмента (z∈[−20,20]) с НЕДОСТРОЕННОЙ заготовкой (z∈[0,40]), а не предел развёртки. Опыт F.9 (18.09.2026) поставил плиту, содержащую тело ЦЕЛИКОМ (z∈[−20,20], V0=576000), и получил аналитический сектор: 360° → 50265.4824574366, 180° → 25132.7412287183, 90° → 12566.3706143592, тел 1, цилиндрическая грань r=20 h=40. Угол управляет развёрткой до 360 включительно у ВСЕХ ТРЁХ видов; граница ровно одна — 360, и её стережёт схема (361° отвергается до COM). (3) OperationResult УПРАВЛЯЕТ РЕЗУЛЬТАТОМ, и это измерено управляемым опытом, а не выведено из одного наблюдения. Член живёт только на IRotated1 (у IRotated его нет). Прежняя запись «OperationResult не является переключателем действия» опиралась на единственный прогон R.26 и ОПРОВЕРГНУТА опытом F.10: на ОДНОЙ И ТОЙ ЖЕ геометрии, при неизменном виде фабрики o3d_bossRotated, смена ТОЛЬКО этого поля дала Union → тел 1→1 и прирост 37699.1118430774 (объём минус пересечение), NewBody → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Вид фабрики задаёт, какие значения допустимы (base → новое тело, boss → сращивание, cut → снятие), а значение выбирает результат внутри этого набора; адаптер выводит его из вида фабрики (base→NewBody, boss→Union, cut→Cut). Именно поэтому прежнее «boss не сращивается» было следствием записи NewBody САМИМ ПРИБОРОМ, а не свойством КОМПАС. (4) НАПРАВЛЕНИЕ: измерены все четыре значения ksDirectionTypeEnum. dtNormal и dtBoth дают полуцилиндр, СТОЯЩИЙ ПО ОБЕ СТОРОНЫ оси (габарит x[-20,20]); dtMiddlePlane — односторонний (габарит x[0,20]) и это единственный режим, который действительно ПЕРЕМЕЩАЕТ сектор при неизменном объёме; dtReverse на этом профиле НЕ СТРОИТ НИЧЕГО (Update()=False, тел=0) — воспроизводимый факт, который подлежит сообщению, а не обходу. ВАЖНО: направление различается ГАБАРИТОМ, а не объёмом, поэтому проверять его следует на НЕПОЛНОМ обороте — на полном тело осесимметрично и «сектор переехал» неотличимо по построению (исправлено в приёмке 18.09.2026). (5) Тонкая стенка не включается: IThinParameters → сплошное тело (проверено чтением членов).
  - МАРШРУТ ПЕРЕНЕСЁН В ПРОДУКТ И ПОДТВЕРЖДЁН ПРИЁМКОЙ (18.09.2026): scripts/mcp-smoke.py --rotation-only, 104 строки, 0 FAIL (scratch/mcp-smoke/rotation-acceptance.json); та же группа входит в общий прогон (scripts/mcp-smoke.py, 322 строки, 0 FAIL, scratch/mcp-smoke/smoke-report.json). Маршрут живёт в адаптере, а зонд продуктовой зависимостью НЕ стал: Api5Session.Rotated.cs — обычный partial-класс сеанса, работает через ту же STA-очередь и того же владельца сеанса, что и API5, а в API7 входит единственной точкой Api7Bridge (internal static class Api7Rotated). Инструмент опубликован как kompas_rotated со схемой schemas/kompas_rotated.json (required: sketch_ref, expected_revision, operation, angle_deg, axis_point1_mm, axis_point2_mm; operation ∈ {base,boss,cut}; angle_deg ограничен 0 < angle_deg <= 360 границами схемы; direction ∈ {normal,reverse,both,middle_plane}); схема публикуется тем же генератором, что и остальные инструменты (dotnet run --project src/KompasMcp.Host -- --emit-schemas schemas). Различение видов сделано по ТИПУ ФАБРИКИ, а не по имени или индексу: base/o3d_baseRotated=27 (новое тело), boss/o3d_bossRotated=28 (сращивание с существующим телом), cut/o3d_cutRotated=29 (снятие материала). Измерено приёмкой: RO.1 — base 360° на профиле R20 h40 даёт ЦИЛИНДР V=50265.4824574366 при аналитическом 50265.4824574367, level=geometry_checked, 1 цилиндрическая грань r=20 h=40; RO.3b/RO.3bv — 180° даёт ровно половину (25132.74122871834), то есть угол управляет развёрткой. ВЫРЕЗАНИЕ ПОЛНЫМ ОБОРОТОМ ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.18z/RO.18g — плита 120×120×40, выдавленная СИММЕТРИЧНО (z∈[−20,20], V0=576000), после cut 360° даёт V=525734.5175425634, то есть снято 50265.4824574366 = π·20²·40, при одном теле, цилиндрической грани r=20 h=40 и габарите x,y ±60, z ±20. Правка угла на ТОМ ЖЕ признаке доводит геометрию до аналитики: RO.18e — 360° → 180° → 360° даёт 525734.5175425634 → 550867.2587712816 → 525734.5175425634, уровни geometry_checked. СРАЩИВАНИЕ BOSS ИЗМЕРЕНО ПОЛОЖИТЕЛЬНО: RO.17 — плита 120×120×10 (V0=144000), ось лежит В плоскости её нижней грани, тело вращения — цилиндр R20 с осью вдоль Y (z∈[−20,20]), в плиту попадает СЕГМЕНТ диска высотой 10; прирост 34959.6988175884, объём детали 178959.69881758845, тел 1 (было 1). ЭТАЛОН НАРЯДА §5.2 ПОВТОРЁН ЧЕРЕЗ MCP ОТДЕЛЬНОЙ СТРОКОЙ: RO.19 — плита 120×120×10, цилиндр R20 с осью ВДОЛЬ Z (профиль на XOZ), z∈[−20,20]; объём 144000 → 181699.1118430774, прирост 37699.1118430774 = 16000π − 4000π, тел 1, габарит x,y ±60, z ±20, цилиндрическая грань r=20 h=40. Постановка ОТЛИЧАЕТСЯ от RO.2 (там ось ЛЕЖИТ в плоскости нижней грани, и пересечение равно СЕГМЕНТУ диска), поэтому числа разные и сверять их между собой нельзя — каждая строка сверяется со своим аналитическим эталоном. Адресация признака подтверждена измерением, а не догадкой: RO.10t — после выдавливания (25) и вырезания вращением (29) дерево читается как типы ['25','29'], RO.10 — признак адресуем по выданной feature_ref и читается как семейство rotation, "Элемент вращения:1", entity_type_name 29. Внимание: у вращения фабричный номер и номер в дереве СОВПАДАЮТ (27/28/29), в отличие от отверстия (фабрика 52 против дерева 583) — предполагать по аналогии нельзя, измерено. Полный жизненный цикл пройден через реальный MCP ДЛЯ ВСЕХ ТРЁХ ВИДОВ: подавление (RO.11, RO.17s), восстановление (RO.11r, RO.17sr), удаление (RO.12, RO.17d), save→close→reopen с перечитыванием параметров С ДИСКА и ПРОДОЛЖЕНИЕМ ПРАВКИ (RO.13, RO.14, RO.17w), перестроение (RO.17r, RO.18r), правка угла (RO.16, RO.16b, RO.17e, RO.18e). ПРАВКА 18.09.2026: сущность, прочитанная из дерева API5, приходит сырым __ComObject и на QI(IRotated) отвечает отказом, поэтому опознание семейства переведено на НОМЕР ПРИЗНАКА В ДЕРЕВЕ (27/28/29), а адрес — на позицию среди вращений (RotatedOrdinal → FindIndexFor(knownIndex)); без этой правки kompas_get_feature отдавал family=unknown, а kompas_update_feature отказывал на заведомо вращательном признаке. ОТДЕЛЬНО ИЗМЕРЕНО ПРО КОНТРАКТ ССЫЛОК: kompas_rebuild вызывает BumpRevision(..., invalidateAll: true), поэтому ссылка на признак, полученная ДО перестроения, после него отвечает STALE_REFERENCE — это не дефект, а объявленное правило (дескрипторы прежней ревизии перестают разрешаться, потому что решатель мог выдать другие грани и рёбра). Строки RO.17s/RO.17sr поэтому перечитывают дерево и берут СВЕЖУЮ ссылку, как это обязан делать клиент; измерено: та же ссылка, которой RO.17e дважды правила угол, после RO.17r ответила STALE_REFERENCE.
  - ПРИКЛЕИВАНИЕ BOSS ИЗМЕРЕНО И ПОДТВЕРЖДЕНО ПРИЁМКОЙ, прежний отказ снят. Прирост равен ОБЪЁМУ ТЕЛА ВРАЩЕНИЯ МИНУС ПЕРЕСЕЧЕНИЕ, то есть приклейка происходит, а не создаётся второе тело. Управляемый опыт F.10 (проба FullTurnProbe, прогон a7f66e3e7c934b24be15a7ef0df0dd6f, шаги F.9/F.10/F.11, отчёт docs/acceptance/api7/full-turn.json, 21 pass / 0 fail) на ОДНОЙ И ТОЙ ЖЕ геометрии менял ТОЛЬКО поле IRotated1.OperationResult: ksOperationUnion(0) → тел 1→1 и прирост 37699.1118430774 (объём цилиндра 50265.4824574366 минус пересечение с плитой 12566.3706143592), ksOperationNewBody(1) → тел 1→2 и прирост 50265.4824574366 (целый цилиндр). Приёмка подтверждает сращивание положительно: RO.17 — плита 120×120×10 (V0=144000) плюс прирост 34959.6988175884, объём 178959.69881758845 при ОДНОМ теле; RO.17g — независимо от числа прочитана цилиндрическая грань r=20 h=40 и габарит x,y ±60, z ±20. ЧИСЛО 34959.6988175884, А НЕ 37699.1118430774, потому что ось бобышки лежит В плоскости нижней грани плиты (z=0), а тело вращения занимает z∈[−20,20]: в плиту попадает СЕГМЕНТ диска высотой 10, а не полный диск. ПРЕЖНИЕ основания отказа (F.6, F.7, R.26) были ДЕФЕКТОМ ПРИБОРА: CreateRotation писала ksOperationNewBody для КАЖДОГО не-cut вида, то есть прибор сам просил второе тело и получал ровно его. Тот же дефект класса «прибор описывает себя, а не предмет», что и 4/tan.
  - ВЫБОР ЦЕЛЕВОГО ТЕЛА ИЗМЕРЕН (F.11) И НЕ ЯВЛЯЕТСЯ ОТКАЗОМ. Селектора тела у IRotated/IRotated1 НЕТ (проверено по интероп-сборке; chooseType/ChooseBodies есть только у определений API5 ksBossRotatedDefinition/ksCutRotatedDefinition), поэтому НАЗНАЧИТЬ цель нельзя. Измерено, что ядро относит операцию к телу, которое ПЕРЕСЕКАЕТ инструмент, и трогает РОВНО ОДНО тело: в детали из двух тел (плита 144000 + брусок 16000) boss/Union дал изменение ровно одного тела на 37699.1118430775, а cut — ровно одного на −12566.3706143592, при неизменном втором. Поэтому адаптер ПРИНИМАЕТ target_body_ref и проверяет его ПОСЛЕ операции по поимённым снимкам тел: если тронуто не то тело, возвращается GEOMETRY_FAILED с partial_effects=true и кодом rotation_target_body_not_the_one_touched, а не молчаливое согласие. Неизвестная ссылка отвергается до мутации (RO.8e: STALE_REFERENCE). ОТДЕЛЬНО ИЗМЕРЕНО: КОМПАС ПЕРЕУПОРЯДОЧИВАЕТ коллекцию тел после операции (наблюдено [144000; 16000] → [16000; 181699.111843077]), поэтому сопоставление тел ведётся по объёму и габариту, а не по индексу, — сравнение по индексу читало перестановку как изменение чужого тела.
  - ОТКАЗЫ, ПОДТВЕРЖДЁННЫЕ ПРИЁМКОЙ (все — до мутации, с неизменным объёмом и ревизией): угол 361° (RO.8a и RO.17n2: code=INVALID_ARGUMENT, «Значение 361 больше допустимого 360») — за полным оборотом развёртки нет; нулевой угол (RO.8b, RO.17n1); направление reverse (RO.8c) — измерено, что при нём вращение НЕ СТРОИТСЯ вовсе (Update()=False, тел=0); тонкая стенка (RO.8d, CAPABILITY_UNAVAILABLE, «маршрут измерен на СПЛОШНОМ теле», IThinParameters.Thin=false); неизвестная ссылка на тело (RO.8e, RO.17n5: STALE_REFERENCE, «не найдена в реестре»); совпадающие точки оси (RO.8f, RO.17n3) — вырожденная ось не задаёт развёртки; точка оси из двух или четырёх чисел вместо трёх (RO.9, RO.9a); неизвестный вид операции (RO.9b) — отвергается перечислением, а не приводится к ближайшему; устаревшая ревизия (RO.9c, RO.17n4). ПРЕЖНЯЯ редакция этого перечня называла среди отказов угол 360° и 270° «потому что развёртка насыщается на 180°», а также target_body_ref (RO.8e) и многотельную деталь (RO.9d) «потому что маршрут выбора тела не измерялся». Оба утверждения ОПРОВЕРГНУТЫ измерением: 360° ПРИНИМАЕТСЯ и строит полный оборот (RO.1, RO.18z), а многотельная деталь не отвергается — операция относится к пересекаемому телу и трогает ровно одно (RO.9d, опыт F.11). Отвергается только выход за 360, и отвергается он ГРАНИЦЕЙ СХЕМЫ (maximum: 360), поэтому текст правила режима на 361° недостижим из tools/call по построению — это записано, а не замаскировано. Ось обязательна и задаётся ТРЕМЯ числами на точку: при чтении из контракта она строится по двум точкам через IAuxiliaryGeomContainer.Axes3D (достигается только через QI) и IModelContainer.Points3D, Update() ПОСЛЕ обеих точек.
  - ПРЕЖНЯЯ ЗАПИСЬ (17.09.2026, до переноса; НЕ ПОДЛЕЖИТ ПЕРЕЧИТЫВАНИЮ как текущая). «ПРОДУКТА НА ЭТОМ МАРШРУТЕ НЕТ» — это было верно, пока маршрут жил только в исследовательском зонде tools/KompasMcp.Api7Probe/RotationProbe.cs: поиском 17.09.2026 в src/ не находилось ни одного вызова Rotateds/IRotated, строки SM-03 не имели ни схемы параметров, ни адаптерного маршрута, ни тестов приёмки. Основание сохраняется в записи намеренно: без него читатель не поймёт, ПОЧЕМУ прежний вердикт был именно таким, и не примет его за нынешнее состояние.
  - ПОЛНЫЙ ОБОРОТ У ВЫРЕЗАНИЯ ВЫРАЖАЕТСЯ, и это измерено на постановке, где плита содержит инструмент ЦЕЛИКОМ. RO.18z/RO.18g: плита 120×120×40, выдавленная СИММЕТРИЧНО (z∈[−20,20], V0=576000), после cut 360° даёт V=525734.5175425634, то есть снято ровно 50265.4824574366 = π·20²·40 — весь объём инструмента; тел 1, цилиндрическая грань r=20 h=40, габарит x,y ±60, z ±20. Правка угла на ТОМ ЖЕ признаке доводит геометрию до аналитики: RO.18e — 360° → 180° → 360° даёт 525734.5175425634 → 550867.2587712816 → 525734.5175425634 при уровне geometry_checked. ПРЕЖНЯЯ редакция этой записи утверждала «полный оборот не выражается», опираясь на F.8, где снятие при 180°, 270° и 360° было ОДНИМ И ТЕМ ЖЕ — 25132.7412287183. Это было ПРАВИЛЬНОЕ измерение НЕВЕРНОЙ постановки: плита выдавливалась ОДНОСТОРОННЕ (z∈[0,40]) при теле вращения z∈[−20,20], в неё попадала ровно половина цилиндра, и одинаковое число при разных углах было объёмом ПЕРЕСЕЧЕНИЯ с недостроенной заготовкой, а не пределом развёртки. Опыт F.9 повторил то же на плите, содержащей тело целиком, и получил аналитический сектор на всех трёх углах: 360° → 50265.4824574366, 180° → 25132.7412287183, 90° → 12566.3706143592. Исправлена ПОСТАНОВКА (плита), а аналитический эталон наряда §5.1 остался неизменным.
  - СНЯТОЕ РАВНО ПЕРЕСЕЧЕНИЮ ИНСТРУМЕНТА С ТЕЛОМ, и «полный оборот снимает весь цилиндр» верно ТОЛЬКО пока инструмент целиком внутри тела. Прежнее «за оборот снимается полуцилиндр» было свойством ОДНОСТОРОННЕЙ заготовки, а не вида cut: на плите z∈[0,40] при теле z∈[−20,20] снятие действительно равно половине, и это правильный ответ для такой постановки. Границы применимости названы, а не спрятаны.
  - ЗНАК И ВЕЛИЧИНА ИЗМЕНЕНИЯ ОБЪЁМА — часть утверждения, а не украшение: cut обязан СНИЖАТЬ объём на объём пересечения. Независимо от числа RO.18g читает ещё и форму: цилиндрическую грань r=20 h=40 и габарит, потому что объём не отличает цилиндр R20 h40 от плиты того же объёма.
  - Тело-цель операции задаётся ГЕОМЕТРИЕЙ, а не записью: операция относится к ПЕРЕСЕКАЕМОМУ телу и трогает ровно одно (RO.9d, опыт F.11), а неизвестная ссылка на тело отвергается до мутации.
- `SM-04.base.mode_orthogonal`:
  - недопустимое значение режима (вне parallel/keep_angle/orthogonal) отвергается схемой ДО COM — проверено на СВОЕЙ свежей заготовке с верной ревизией, чтобы отказ различал «значение вне перечня», а не «запрос неполон»
  - режим, документированно запрещённый при вырезании телом, в обязательный объём этой строки не входит: строка закрывает приклеенный тип (o3d_bossEvolution)
- `SM-05.base.mode_couplings`:
  - ILoft.AddCoupling / ICoupling есть только в API7; в API5 (ksBaseLoftDefinition, ksBossLoftDefinition) цепочек соответствия нет вовсе — это адресная зависимость от интеграции API7
  - явная цепочка 0/0 ЗАМЕЩАЕТ автоматическое соответствие: объём с ней равен 28000 — ровно как без цепочки, поэтому «цепочка создана» объёмом НЕ доказывается, и строка читает цепочки из модели отдельным числом
  - присваивание ILoft.Sketchs СБРАСЫВАЕТ цепочки соответствия (проба B5.19: 1 → 0, объём 20000 → 28000), поэтому «оставить соответствие как было» после замены сечений невыразимо в принципе; отсюда обязанность сторожа стоять ДО записи сечений, и измерено, что запрос без цепочек отвергается кодом INVALID_ARGUMENT (couplings_must_be_restated), НЕ тронув ни цепочек, ни объёма
  - содержимое цепочки (какие точки сечений сопоставлены) не задаётся через MCP: выражается существование цепочки и смещение на каждом сечении, а не произвольная пара точек
- `SM-07.native_hole.blind_flat_bottom`:
  - Глубина задаётся ТОЛЬКО значением (ksDTValue); режим «до объекта» (ksDTObject) в этом профиле не поддержан и в схеме не объявлен — попытка передать depth_mm без режима отвергается до COM (HO.11).
  - Члена ksDTBlind в вендорском перечислении НЕТ: плоское дно — это ksDTValue + ksEFFlat. Измерено пробой M.4: снято 471.238898038471 против аналитических π·5²·6 = 471.238898038469.
  - Позиция пишется ДО hole.Update() и на ТОМ ЖЕ объекте (маршрут Point3DParamSurface + OffsetType=ksOffsetByCoords + Offset1/Offset2, проба M.5). Второй Add() вместо доведения того же объекта уже приводил к отверстию в начале координат — исправлено и закрыто HO.5r.
  - Отверстие, которое КОМПАС не применил к телу, отвергается, а не объявляется успехом: признак, оставшийся в дереве с ненулевым object_error, даёт GEOMETRY_FAILED, а неизменившееся тело (объём и число граней) — NO_GEOMETRY_CHANGE; ответ несёт feature_ref оставшегося признака. Строки HO.26/HO.26t исполняют измеренный вход, на котором вызов раньше отвечал succeeded при нулевом эффекте.
- `SM-07.native_hole.blind_sphere`:
  - Снятое равно π·r²·h + ⅔·π·r³: глубина считается до конца ЦИЛИНДРА, полусфера добавляется сверх неё (измерено на плите 40×30×20: 1047.198 против 785.398 + 261.799). На плите тоньше суммы глубины и радиуса полусфера прорезает нижнюю грань, и объём перестаёт быть аналитическим.
  - Подавление и удаление признака этим режимом не измерялись: строки HO.8/HO.9 исполнены на blind_flat, а соответствие «признак дерева ↔ запись Holes3D» доказано единственностью отверстия.
- `SM-07.native_hole.through_counterbore`:
  - Выточка снимает КОЛЬЦО, а не второй полный цилиндр: π/4·(D²−d²)·h_выточки. Измерено M.2: с пилотом Ø10, выточкой Ø18 глубиной 4 снято 703.7167544041131 сверх сквозного против аналитических 703.7167544041137. Формула «полный цилиндр» двойным счётом пилота давала неверное ожидание и отклонена.
  - Диаметр выточки обязан быть больше диаметра пилота: выточка уже пилота не снимает материала, и принять это значило бы выдать бессмысленное число за выполненное (HO.15).
  - Смещение работает и на сквозном режиме, а не только на глухом (HO.6) — это проверено явно, потому что без отдельной строки сужение режима было бы скрытым.
- `SM-07.native_hole.through_countersink`:
  - Глубина зенковки ПРОИЗВОДНА и записана быть не может: при способе «диаметр + угол» объект возвращает h = (rM − rP)/tan(угол/2), где rM — радиус устья, rP — радиус пилота. Измерено N.2: серия устьев Ø14/16/18/20/24 при пилоте Ø10 и 90° дала h = 2/3/4/5/7, и все пять сошлись с этой формулой; прежняя запись «4/tan(угол/2)» была подгонкой под одну строку Ø18, где rM − rP случайно равно 4.
  - Дополнительный материал снимается как π·h/3·(rM² + rP·rM − 2·rP²); измерено M.3 на десяти строках (три угла, три входные глубины, шесть разных диаметров) и повторно сверено с возвращённой глубиной в N.2.
  - Угол обязан лежать строго между 0 и 180: конус через 200° не выражается (HO.20). Диаметр устья и угол задаются парой — устье без угла конуса не форма (HO.17).
- `SM-07.native_hole.through_conic`:
  - Записанное число — ПОЛНЫЙ угол при вершине: 30° сняли усечённый конус с полууглом 15° (E4 §4.2). Верхний диаметр ПРОИЗВОДЕН от угла и толщины тела и публикуется только для чтения (conic_diameter_mm).
  - Способ «по диаметру» (ksCNDiameter) в профиль не входит: угол читается обратно как 0, снятое равно π/4·D²·h, то есть цилиндру (E4 §4.3).
  - Подавление и удаление признака не измерялись — по той же причине, что у blind_sphere.
- `SM-07.native_hole.through_counterdrill`:
  - У режима ОДИН диаметр на выточку и зенковку (ICountersinkSpotfacingHoleParameters): поля countersink_diameter_mm нет, второе число отвергается по имени. Записанный угол — ПОЛНЫЙ угол при вершине.
  - Модель снятия проверена на сквозном пилоте и плоской опорной грани: пилот π·r²·T + кольцо выточки + усечённый конус ОТ ДНА выточки. Глухое отверстие с выточкой и зенковкой, наклонная грань и конус, доходящий до противоположной грани, не измерялись.
  - Подавление и восстановление признака не измерялись; удаление одиночного признака измерено строкой HO.41 (объём возвращается), зависимых признаков в постановке не было.
- `SM-07.native_hole.axis_by_face_normal`:
  - Контракт описывает ровно измеренную комбинацию «перенесённая грань + Perpendicular», и ничего сверх неё: вклад одного Perpendicular без грани не изолирован пробой, и заявлять его самостоятельным маршрутом было бы утверждением без измерения.
  - Грань обязана пересечь мост API5→API7: непереданная грань — это значение, которое API7 не примет, и тогда отверстие не создаётся вовсе (GEOMETRY_FAILED до мутации).
  - Грань однозначно определяет свой документ: face_ref другого документа сверлит СВОЙ документ, а номер ревизии его не подменяет (HO.23, HO.23b).
- `SM-07.native_hole.position_off_origin`:
  - Из пяти проверенных маршрутов позиционирования сработал ровно ОДИН (проба M.5): Point3DParamSurface + OffsetType=ksOffsetByCoords + Offset1/Offset2. Остальные четыре измерены как нерабочие, и это записано, а не умолчано: AssociationVertex и DirectionObject дали DISP_E_TYPEMISMATCH; эскиз со смещённой окружностью до API7 не доехал (индекс смещения не переносится); DepthVertex/DepthFace читаются как null, а Axis — как False.
  - Смещение задаётся ПАРОЙ offset_x_mm/offset_y_mm: одна координата без второй оставила бы другую на догадку сервера, а в ответе оказалась бы не та позиция (HO.18).
  - Позиция сверяется со СПИСКОМ осей подходящего радиуса, а не с первой найденной: при нескольких отверстиях одного диаметра «первое совпадение» — это ось соседа, и координата созданного признака была бы приписана ему.
  - Смещение не меняет снятый материал, пока отверстие не вышло за габарит: HO.5v сверяет V = 80000 − π·5²·6 при центре в (25, 15) — это и отличает «сдвинулось» от «сдвинулось и вылезло/наклонилось».
- `SM-09.fillet.read_radius_back`:
  - definition_interface отдаёт '__ComObject': имя типа определения COM-обёртка не разворачивает. Это не мешает чтению, но и не называет интерфейс по имени.
  - radius2_mm при способе ksFilletCircleArc отдаёт 1 — значение по умолчанию неиспользуемого второго радиуса. Тест на него не опирается; первая версия проверки требовала null и упала на своей догадке, а не на поведении продукта.
  - Поля API7 (radius_mm, base_object_count и прочие) заполняются только при построенном мосте и однозначном сопоставлении по радиусу. Иначе поле = null, а не 0, и в unverified появляется radius_not_read — это честный отказ, а не ноль.
  - После save→close→reopen сопоставление с IFillet может не состояться, и тогда base_object_count не читается (измерено: None в FL10p). Само скругление при этом на месте — проверено объёмом.
- `SM-09.fillet.change_radius_in_place`:
  - Маршрут — только API7. Запись в ksFilletDefinition.radius на существующем признаке возвращает успех, entity.Update() и RebuildDocument() проходят, определение перечитывает новое число, а объём остаётся ПРЕЖНИМ (измерено FL04r). Это отрицательный результат API5, сохранённый тестом.
  - Признак сопоставляется с IFillet по совпадению радиуса: имя между API5 и API7 не совпадает. При неоднозначном совпадении (ни одного или несколько скруглений с тем же радиусом) вызов отвергается CAPABILITY_UNAVAILABLE до мутации, а не «берёт первое».
  - Переменный радиус не поддержан: у IFillet есть AddVariableRadius/VariableRadius*, они не измерялись.
  - Границы: одиночное тело, пластина 100×80×10, четыре вертикальных угловых ребра на основной XY. Несколько тел и рёбра вне XY не измерялись.
- `SM-09.fillet.change_edge_set`:
  - СТРОКА ЗАКРЫТА 17.09.2026 приёмкой ПРОДУКТА через MCP, а не доказательством маршрута и не решением. Действие edit было в blocked_api по измерению (--fillet-only давал FL10, FL10s, FL10b FAIL), и это было честно; корень оказался НЕ в маршруте (он работал — FL10x проходил) и НЕ в валюте, а в ПУБЛИКАЦИИ: свойство base_object_refs отсутствовало в схеме kompas_update_feature, поэтому Host отвергал вызов валидацией (additionalProperties: false) ещё до COM — сокращение набора было не «невыразимо», а необъявлено. После публикации свойства приёмка стала зелёной целиком: scripts/mcp-smoke.py --fillet-only, 46 строк, 0 FAIL, включая FL10 (4→3: V=79942.0575041173 при эталоне 79942.05750411731, level=geometry_checked), FL10s (3→2: 79961.37166941153) и FL10b (2→1: 79980.68583470577). Закрывающим доказательством служит именно FL10 — объём построен по АНАЛИТИКЕ V(n)=80000−n·(1−π/4)·3²·10, а не по наблюдению. Вместе с сокращением подтверждены: замена 1→1 с переездом угла при неизменном объёме (FL23, адрес 1073742400 → 1073742403, V=79961.37166941154 при эталоне двух углов), повтор на НЕЗАВИСИМОМ документе (FL24), save→close→reopen с дальнейшей правкой, адресация на двух скруглениях одного радиуса (FL20/FL21/FL22) и отрицательные случаи (FL26 — чужая ссылка, FL27 — входы чужого признака). Отзыв пробы H НЕ отменяется: её числа — пересчёт по подставленному входу, и это остаётся верным. Отрицательный результат по определению API5 (array()) тоже сохранён: он верен и объясняет, почему маршрут лежит в API7, а не в API5.
  - ГРАНИЦА: РАСШИРЕНИЕ НАБОРА (1→2, 2→3) через контракт НЕ ВЫРАЖЕНО, и это измеренный факт, а не пробел в тестах. Проверено на Г-образной пластине (100×80×10 с вырезом 40×30, шесть вертикальных углов, V=68000), где у признака ЗАВЕДОМО оставались свободные углы: FL25 17.09.2026 предъявила edge_refs = [дуга удержанного угла, вертикальное ребро свободного угла]. Исход — отказ ПОСЛЕ мутации: GEOMETRY_FAILED, partial_effects=true, V 67980.68583470576 → 67999.99999999999 (то есть признак исчез, тело вернулось к Г-пластине без скругления). Причина названа маршрутом выбора: предъявлено 2 ребра, совпало с собственными входами признака 0 из 2, объекты перенесены 5→7 как НОВЫЕ, и ПОЛНАЯ замена набора по рёбрам ТЕЛА означает «построй скругление заново по этим рёбрам» — прежнее ребро при этом не сохраняется, а расширение требует ровно обратного: сохранить свои входы И добавить чужой. Сокращение и замена этим не затронуты («построй заново по подмножеству/по другому ребру того же размера» даёт верную геометрию и подтверждено FL10/FL10s/FL10b/FL23). Отдельно закрыт вопрос о РЕПОРТЕ: до 17.09.2026 этот исход возвращался как err=None, level=call_returned, то есть исчезновение признака выдавалось за успешную правку. Теперь исчезновение признака — отказ: адаптер бросает GEOMETRY_FAILED с partial_effects=true и details (presented_inputs, inputs_before, selection_route, volume_before_mm3, volume_after_mm3, feature_read_back, feature_state_survived). FL25 принимает ровно три честных исхода — набор вырос, чистый отказ до мутации, отказ после мутации с partial_effects — и FAIL-ит на «схлопывание, выданное за успех». Смешивать валюты в одном вызове по-прежнему нельзя: base_object_refs и edge_refs вместе отвергаются INVALID_ARGUMENT до мутации.
  - Правка НАБОРА рёбер скругления через ksFilletDefinition.array() не достигается: после скругления угловые рёбра в топологии отсутствуют (0 из 4 — углы заняты цилиндрическими гранями), исходные угловые рёбра отзывает само создание скругления (STALE_REFERENCE), а существующие вертикальные рёбра скруглённых углов признак не удерживает — набор схлопывается (edges_read_back=0) и объём возвращается к пластине. Проверено на 1, 2, 4 и 8 рёбрах, повторено 6/6 прогонов на свежих документах. Это остаётся ВЕРНЫМ и после закрытия строки: правка идёт через API7 IFillet.BaseObjects, а не через определение API5.
  - Ненулевой edges_read_back через определение API5 получается только ВТОРЫМ вызовом подряд, и это пересборка скругления с нуля (destroy-and-rebuild), а не правка набора: первый вызов снимает скругление, углы пластины снова становятся настоящими рёбрами, и их скругляют заново. Маршрут правки — другой (API7), и он пересборкой не является (см. ограничение о маршруте).
  - ПЕРЕНОС ИЗМЕРЕНИЙ (почему suppress_restore и delete_dependencies — verified): подавление и удаление адресуются САМИМ ПРИЗНАКОМ, а не тем, какой его параметр правился, поэтому измерения соседних строк SM-09 на том же признаке переносятся. Основания — FL02 (подавление: V=79999.99999999999 при эталоне 80000, тел=1, тело не исчезло, excluded_read_back=true, feature_survived=true, level=structure_checked), FL03 (восстановление: V=79922.74333882307 при эталоне 79922.74333882309, level=geometry_checked), FL05 (удаление с зависимым вырезом отказывает DEPENDENT_FEATURES до мутации: ревизия 11→11, V 77774.77886509997→77774.77886509997, ровно один кандидат, позиция в дереве названа) и FL06 (удаление с подтверждением: deleted=true, признаков 3→2, V=77989.38070170251 при эталоне 77989.38070170254, зависимый вырез остался, level=structure_checked). Все четыре — PASS в scratch/mcp-smoke/fillet-acceptance.json, в одном прогоне с FL10…FL10p и РАНЬШЕ них.
  - Проба H (docs/acceptance/api7/fillet-edge-set.md) сообщала о применении набора (79961.3716694115 при сокращении, 79922.7433388231 при расширении). Числа верны как геометрия и неверны как доказательство правки набора: проба мерила пересчёт признака по ПОДСТАВЛЕННОМУ входу (запомненные угловые рёбра пластины, снятые до создания скругления), а не правку набора существующего признака. Первоначальное объяснение «набор был сброшен предыдущей записью» сверкой с сохранившимся исходником НЕ подтверждается (17.09.2026): каждый сценарий начинает с собственного нового документа. Отзыв пробы остаётся в силе — изменилось лишь то, что маршрут найден ДРУГИМ опытом (проба H-2).
  - Порядок выдачи рёбер в kompas_read_topology не детерминирован (измерено: 6 прогонов — 6 разных порядков). Это означает, что «взять первые N рёбер» не равно «взять те же рёбра» — наборы из адресов приходится строить по геометрии, а не по позиции. Правки это не отменяет, но перекладывает груз: собственные входы признака порядком не затронуты (их читают из BaseObjects), а рёбра ТЕЛА, которыми выражается замена, отбираются по геометрии — сценарий сортирует дуги по координатам первой вершины (corner_arcs), а не берёт «первые восемь».
  - МАРШРУТ ПРАВКИ И ЕГО ГРАНИЦЫ (измерено пробой H-2, docs/acceptance/api7/fillet-base-objects.md, и отдельно от пробы H — свой run_id, свои артефакты). Правка существующего скругления делается через API7: IModelContainer.Fillets[i] → IFillet.BaseObjects (чтение) / IFillet.BaseObjects = IModelObject[] (запись) + IFillet.Update(), после save→close→reopen, без объектов, захваченных при создании. Измерено: чтение отдаёт System.Object[] из 4 элементов, каждый — System.__ComObject с IModelObject=True, Type=ksObjectEdge; сокращение 4→3 даёт ровно эталон трёх углов; сокращение 4→2 — эталон двух; на свежем документе маршрут воспроизводится. Ссылки на входы (IModelObject.Reference) перечитываются после мутации — признак переживает правку, а не пересоздаётся.
  - РЕШАЮЩЕЕ РАЗЛИЧЕНИЕ, которого не было у пробы H (опыт H2.4, тот же прогон). Объём сам по себе не различает «признак принял наш состав» и «признак пересчитал то, чем был обязан быть»: у признака, у которого сняли ребро, геометрия обязана измениться одинаково в обоих случаях. Поэтому измерена ЗАМЕНА ОДНОГО РЕБРА ДРУГИМ ПРИ НЕИЗМЕННОМ РАЗМЕРЕ НАБОРА (1→1): объём до и после БУКВАЛЬНО один и тот же (79980.6858347058), а состав меняется — скругление переезжает с угла (50,40) на угол (50,-40). Пересчёт по своему составу так себя вести не может: менять ничего не требовалось. Воспроизведено на двух прогонах.
  - АДРЕСАЦИЯ НА ДВУХ СКРУГЛЕНИЯХ ОДНОГО РАДИУСА (опыт H2.7, тот же прогон — обязательный критерий приёмки). Модель: пластина 100×80×10, два независимых признака R3 (первый на один угол, второй на два — разные размеры наборов нужны, чтобы мутация была различима). Запись во входы второго признака сняла ровно один ЕГО вход (ссылки 1073742066,1073742067 → 1073742066) и НЕ задела первый: его ссылки до и после совпали (1073742065 → 1073742065). С тела ушёл ровно один угол, объём 79942.0575041173 → 79961.3716694115 (эталон 3→2). Соответствие «запись ↔ признак» определялось по собственным входам признака, а не по позиции в коллекции.
  - ЧЕГО ЭТОТ МАРШРУТ НЕ ДЕЛАЕТ (границы, проверенные измерением). (1) РАСШИРЕНИЕ набора не выражается ни одной валютой контракта — это измерено не «нехваткой эталона», а опытом на Г-образной пластине со СВОБОДНЫМИ углами (FL25): полная замена по рёбрам тела означает «построй заново по этим рёбрам» и снимает прежнее ребро, а расширению нужно ровно обратное. Подробности и точный исход — в ограничении о границе расширения. На эталонной пластине 100×80×10 этот вопрос вообще не ставился: у неё ровно четыре вертикальных угловых ребра, поэтому вместо расширения там измерена повторяемость маршрута при ДРУГОМ сокращении (4→2). (2) Прежняя редакция этого пункта утверждала, что «ссылка IModelObject входов признака НЕ связывается со ссылкой ребра конечного тела — это разные контексты» (приводились числа: входы 1073742065–2067, уцелевшее ребро тела 1073742080). УТВЕРЖДЕНИЕ ОПРОВЕРГНУТО замером 17.09.2026: полосы ссылок СОСЕДНИЕ, а не разные (FL10x: вход признака 1073742308 против перенесённого ребра 1073742309), тип у обоих ksObjectEdge, обе устойчивы к повтору, различны лишь адресные привязки RCW — это двойственность API5/API7, а не непроходимая граница. Различие 1073742065-67 против 1073742080 в опыте H2.7 — РАЗНОСТЬ ЗНАЧЕНИЙ, а не свидетельство разных контекстов: из неё следовал вывод, которого замер не давал. (3) Источник ссылок на СОБСТВЕННЫЕ входы признака в контракт ПРОБРОШЕН и опубликован 17.09.2026: kompas_get_feature отдаёт base_object_count и base_object_input_refs (строка «input:<hex>»), а kompas_update_feature принимает base_object_refs. Ранее здесь стояло «не проброшен» — это было верно до публикации свойства и стало неверно после.
  - Продукт на маршруте через определение API5 не молчит: при схлопывании набора возвращается level=call_returned и пункт edges_not_read_back в unverified. Строка этим маршрутом НЕ закрывается и сейчас — правка идёт другим маршрутом (API7, IFillet.BaseObjects). Тот же признак молчания обнаружен 17.09.2026 и у НОВОГО маршрута: предъявление рёбер ТЕЛА при расширении схлопывало признак, а ответ возвращал err=None и level=call_returned (FL25). Это исправлено стражем в адаптере: исчезновение признака после записи и перестроения — отказ GEOMETRY_FAILED с partial_effects=true, а не «успех с пониженным уровнем». Продукт обязан говорить о потере признака отказом, а не умолчанием.
  - Границы: измерено только для одиночного тела, пластина 100×80×10, четыре вертикальных угловых ребра на основной XY; при радиусе r один угол снимает (1−π/4)·r²·10. Опыты H-2 воспроизведены 4/4 прогонов, все 14 шагов PASS.
  - СОЗДАНИЕ СКРУГЛЕНИЯ НА Г-ОБРАЗНОЙ ПЛАСТИНЕ: ложный успех исправлен, второй вид назван и НЕ закрыт (наряд FL25_FALSE_SUCCESS, 13.10.2026). Строка FL25 падала не на расширении, а на ПОДГОТОВКЕ: kompas_fillet на одном выпуклом вертикальном ребре Г-пластины отвечал status=succeeded, error=null, уровень call_returned, ревизия 5→6 - а тело не менялось. Прибор тогда не сохранял полный ответ, и разбор начинался с повторного прогона; теперь при отказе строки прибор сохраняет полные ответы вызовов её окна рядом с отчётом (<отчёт>.failures.json). Снимок назвал причину: отметка сверки перестроения rebuild_repeated с числами «было 67980.6858, стало 68000, перестроений 2», то есть Create() скругление ПРИМЕНИЛ, а контрольное перестроение сверки SettleAfterMutation его СНЯЛО. Признак оставался в дереве, тело его не удерживало - тот же класс, что у kompas_extrude, где он отвергается NO_GEOMETRY_CHANGE. ИСПРАВЛЕНО: измеренный ноль-результат (объём И топология прочитаны, ни один не сдвинулся) теперь отказ NO_GEOMETRY_CHANGE с details.code=fillet_not_applied, partial_effects=true и feature_ref признака для kompas_delete_feature, и стоит он ДО сравнения с заявленным ожиданием; правило живёт в чистой функции BodyChangePolicy.Unchanged. Правило заявленного ожидания не менялось. Приёмка: группа --fillet-only на Release-сборке чистого коммита, 50 повторов подряд - 50 PASS в каждом, 0 FAIL; полный --all на Release - 0 актуальных FAIL. НЕ ЗАКРЫТО и названо: второй вид того же корня - перестроение не снимает скругление, а ПЕРЕНОСИТ его на ВХОДЯЩИЙ угол (объём 67980.6858 → 68019.3142, граней 8 → 9). Тело при этом меняется, поэтому правилом Unchanged он не ловится, и вызов по-прежнему отвечает call_returned с проваленным volume_delta. Критерий для него у скругления уже измерен и ДРУГОЙ - СОСТАВ набора рёбер, а не объём (docs/04 §4.5.1: на входящем углу скругление материал добавляет); перенос этого критерия на СОЗДАНИЕ признака требует отдельного измерения (какой ссылкой IFillet.BaseObjects отвечает сразу после создания) и решения заказчика. Частота: до правки отказ подготовки воспроизведён 2 раза в 20 повторах в «холодной» фазе; после правки в 50 повторах не воспроизведён.
  - ДОПОЛНЕНО 13.10.2026 (наряд FILLET_REBUILD_STABILITY): вид B, названный выше как НЕ закрытый, закрыт проверкой ПРИЛЕГАНИЯ поверхности к запрошенному ребру — см. ограничение строки SM-09.fillet.constant_radius_body_edges. Само расширение набора (1→2) этим не меняется: оно по-прежнему не выражено контрактом, и строка FL25 по-прежнему принимает честный отказ как PASS.
- `SM-11.chamfer.mode_two_distances`:
  - transfer задаётся на весь признак, а не на ребро: на замкнутом контуре «первая грань» чередуется, поэтому при d1≠d2 распределение катетов по рёбрам поштучно не управляется (F.4: transfer=false → x[720,740] y[940,960], transfer=true → x[740,760] y[920,940])
  - НОЛЬ-РЕЗУЛЬТАТ ОТВЕРГАЕТСЯ, И ПРИЛЕГАНИЕ ПРОВЕРЯЕТСЯ (наряд FILLET_REBUILD_STABILITY, 13.10.2026). Фаска на ВХОДЯЩЕМ ребре Г-пластины при одном и том же входе дала два разных исхода: один раз тело не изменилось вовсе (V = 68000, Create() = true, признак в дереве), другой раз построилась и материал ДОБАВИЛА (V = 68020). Молчаливый успех на первом исходе теперь невозможен: NO_GEOMETRY_CHANGE с details.code = chamfer_not_applied. Перенос на другое ребро — GEOMETRY_FAILED с details.code = chamfer_on_other_edge: новая грань обязана быть параллельна запрошенному ребру и отсекать обе смежные грани на заданные катеты. Знак объёма не утверждается (на входящем ребре материал добавляется); заявленное ожидание expected_volume_delta_mm3 допускает отрицательное значение. Строки CH29 (выпуклый угол, V = 67980) и CH30 (входящий, V = 68020) группы --chamfer-only.
- `SM-11.chamfer.mode_distance_angle`:
  - Правка угла идёт маршрутом API7 (IChamfer на живой модели), потому что в API5 члена «угол» нет вовсе — измерено 16.09.2026 (CH24): у фаски d=2, α=30° запись d=3 и α=45° сняла ровно 20·3·(3·tg 45°) = 180 мм³ (V 79953.81197846486 → 79820), способ построения остался ksChamferSideAngle, а производный катет ядро пересчитало как d₁·tg α = 3. Правка пережила save→close→reopen (CH25: angle=45, d1=3) и была повторена после reopen (CH25r: α=60°, V 79445.74374157793)
  - ПРОИЗВОДНЫЙ КАТЕТ НЕ ЗАПИСЫВАЕТСЯ, если клиент не задал его явно: при этом способе d₂ = d₁·tg α, и запись «прежнего» числа закрепила бы устаревшую производную, потеряв связь с углом. Приёмка проверяет именно пересчёт катета ядром (check derived_leg_recomputed), а не только «значение перечиталось»
  - маршрут API5 к такой фаске НЕ применяется вовсе: вызов без angle_deg отвергается CAPABILITY_UNAVAILABLE до мутации (CH24b). Это защита от измеренного 16.09.2026 дефекта — маршрут API5 (SetChamferParam) умеет только ksChamferTwoSides и МОЛЧА переводил признак: угол 30° → 45°, производный катет 1.1547005383792515 → 3, V 79896.07695154587 → 79820, расхождение 76.08 мм³, и обратно угол не возвращался. CH24b стережёт именно отсутствие подмены (building_type и angle_deg не меняются, V и ревизия стоят) и не может быть удалена вместе с CH24: они проверяют разное
  - сопоставление признака API5 с IChamfer идёт по совпадению ПЕРВОГО КАТЕТА, а не по имени: F.8 измерила, что имя, данное в API5, читается из API7 иначе («f-ch2» → «Фаска:1»). Неоднозначное сопоставление (0 или >1 совпадений) — отказ, а не «взяли первую»: записать угол не в тот признак значило бы молча испортить чужую геометрию
  - единица угла (градусы) доказана замерами на прямых рёбрах перпендикулярных граней (F.10, CH18v, CH24); для дуг и наклонных рёбер не проверялась
  - ГРАНИЦЫ: измерено только для одиночного тела, пластина 100×80×10, четыре вертикальных угловых ребра на основной XY; несколько тел и рёбра вне XY не измерялись
- `SM-11.chamfer.mode_direction`:
  - направление различимо только геометрически: площадь снятого треугольника симметрична к перестановке катетов, поэтому объём её не различает; различатор — распределение площадей боковых граней (CH17: transfer=false → x[720,740] y[940,960], transfer=true → x[740,760] y[920,940])
  - правка direction у существующего признака подтверждена НА ТОМ ЖЕ признаке (CH17e): прежняя строка CH17 сравнивала два разных документа, поэтому edit оставался implemented; теперь доказано переключение false → true с сохранением объёма 79840 и сменой распределения площадей
  - объём не является доказательством направления и в приёмке не используется: он равен 79840 в обоих положениях, поэтому вся геометрическая проверка построена на площадях боковых граней
- `SM-13.shell.mode_remove_faces`:
  - число удаляемых граней — ОБЯЗАТЕЛЬНЫЙ вход: пустой список отвергается ИМЕНОВАННО, потому что измерено на обоих API (B5.6, B5.10), что при пустом списке операция принимается (Create/Update = true), а тело не меняется — 80000.0 при 6 гранях против 21631.999999999996 при 11. «Принято» здесь не означает «применено»
  - касательные грани (tangent_faces = true) отвергаются кодом CAPABILITY_UNAVAILABLE: у API5 ksShellDefinition такого члена нет вовсе, а объявлен он только у API7 IShell.SetFaces — маршрут этого инструмента API5
  - правка набора снятых граней берёт снятую признаком грань ИЗ ОПРЕДЕЛЕНИЯ, а добавляемую — ИЗ ТОПОЛОГИИ тела: в топологии снятой грани нет, а ссылка от создания до правки не доживает
- `SM-13.shell.mode_direction`:
  - толщина и направление пишутся ВМЕСТЕ при любой правке режима: недостающая половина берётся С МОДЕЛИ, а не из умалчиваемого значения, иначе «изменилось ровно запрошенное» стало бы неотличимо от «изменилось ещё и это»
  - сторона различается объёмом: inward 21631.999999999996 против outward 24832.000000000022, отличие 3200.0000000000255; габарит различается тоже (наружу выходит за исходный короб)
- `SM-15.subtract`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - РЕЗУЛЬТАТ ОПЕРАЦИИ ОПОЗНАЁТСЯ ПО ИЗМЕНЕНИЮ, А НЕ ПО СОВПАДЕНИЮ С ОЖИДАНИЕМ. Введены три РАЗНЫХ наблюдения: Changed (изменился объём, порог 0.01 мм³), Moved (переехал только габарит, порог 1e-6 мм), Touched (объём ИЛИ габарит). Результатом операции считается тело из Touched, а объём документа отделён от объёма результата. Причина введения ИЗМЕРЕНА на собственной поставке: разность и пересечение эталона имеют ОДИН объём (12000) и различаются только габаритом, поэтому опознание по объёму отвергало КОРРЕКТНУЮ правку intersect как NO_GEOMETRY_CHANGE. Отрицательный контроль B3.25a: объявленный объём документа ВЕРЕН (13000), а объявленный габарит принадлежит ПОСТОРОННЕМУ телу — отказ обязан прийти по bbox_expected, а не по volume_expected, и S остаётся 1000. ГРАНИЦА: проверка разделяет «габарит совпал с ожидаемым» и «объём совпал с ожидаемым» по ОДНОМУ телу; постановка, где ожидаемый габарит и ожидаемый объём принадлежат РАЗНЫМ телам одновременно, не ставилась.
- `SM-15.intersect`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - РЕЗУЛЬТАТ ОПЕРАЦИИ ОПОЗНАЁТСЯ ПО ИЗМЕНЕНИЮ, А НЕ ПО СОВПАДЕНИЮ С ОЖИДАНИЕМ. Введены три РАЗНЫХ наблюдения: Changed (изменился объём, порог 0.01 мм³), Moved (переехал только габарит, порог 1e-6 мм), Touched (объём ИЛИ габарит). Результатом операции считается тело из Touched, а объём документа отделён от объёма результата. Причина введения ИЗМЕРЕНА на собственной поставке: разность и пересечение эталона имеют ОДИН объём (12000) и различаются только габаритом, поэтому опознание по объёму отвергало КОРРЕКТНУЮ правку intersect как NO_GEOMETRY_CHANGE. Отрицательный контроль B3.25a: объявленный объём документа ВЕРЕН (13000), а объявленный габарит принадлежит ПОСТОРОННЕМУ телу — отказ обязан прийти по bbox_expected, а не по volume_expected, и S остаётся 1000. ГРАНИЦА: проверка разделяет «габарит совпал с ожидаемым» и «объём совпал с ожидаемым» по ОДНОМУ телу; постановка, где ожидаемый габарит и ожидаемый объём принадлежат РАЗНЫМ телам одновременно, не ставилась.
- `SM-15.union.mode_save_tools`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
- `SM-15.union.mode_multi_tools`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
- `SM-16.split.mode_keep_parts`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - СОСТАВ ЧАСТЕЙ РАЗДЕЛЕНИЯ СВЕРЯЕТСЯ КАК МУЛЬТИМНОЖЕСТВО, НЕЗАВИСИМО ОТ ОЖИДАНИЯ. Части берутся из изменения состава тел (Touched), а не из глобального списка объёмов документа; посторонние тела проверяются отдельно (foreign_bodies_unchanged). Шесть контролей: две равные части; отсутствующая часть (кратность); лишняя часть; постороннее тело с объёмом, РАВНЫМ ошибочно ожидаемой части; перестановка; совпавшая СУММА при неверном разбиении. РАЗЛИЧАЮЩИЙ — «постороннее с объёмом части» (B3.22b): прежняя редакция закрыла бы им объявление. ЧЕСТНО: B3.22d (отсутствующая часть) — ПОКРЫТИЕ, а не различающий контроль, прежняя редакция отказала бы и на нём; строка названа, чтобы её не выдавали за различающую. ГРАНИЦА: состав сверяется по мультимножеству ОБЪЁМОВ с допуском; совпадение объёмов при РАЗНОЙ форме частей не различается.
- `SM-16.cut_by_plane.mode_side_removed`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - АДРЕСНОСТЬ ОТСЕЧЕНИЯ: ЧТО ДОКАЗАНО И ЧЕМ. Область применения ICut НАЗНАЧАЕТСЯ при создании и ВОССТАНАВЛИВАЕТСЯ при правке (ChooseType = ksChBodies + ChoosePartsType = ksChManualEditing + ChooseBodies = object[] { перенесённое тело }), читается обратно ДО мутации и переживает save → close → open. Эталон §3.3 измерен: A 18000 и постороннее S 1000, n = (0,1,0) keep_positive → y=15 даёт остаток 9000; правки y=10/5/20 → 12000/15000/6000, S на КАЖДОМ шаге 1000, суммы 13000/16000/7000 (B3.24a). Различающие контроли: B3.24b — целью объявлено ПОСТОРОННЕЕ тело (режется только оно, 1000→500, при A = 18000; без назначения области «Все объекты» разрезало бы и A, 18000→15000); B3.24e — ДРУГОЙ НОРМАЛЬ (1,0,0), плоскость x=20, причём S лежит ЦЕЛИКОМ на положительной стороне и был бы срезан начисто; B3.24f — плоскость РОВНО по верхней грани S при keep_side, не оставляющем от S ничего. Жизненный цикл при ЖИВОМ постороннем теле: B3.24g — подавление возвращает A к 18000 и НЕ трогает S, снятие возвращает 9000 при том же S (адресность живёт в ПРИЗНАКЕ, а не в сессии); B3.24h — удаление возвращает A к 18000, S остаётся 1000, признак исчезает. Плюс B3.24c (постороннее с объёмом, равным целевому) и B3.24d (переставленный порядок создания). СОХРАНЕНИЕ-ПЕРЕОТКРЫТИЕ на стенде §3.3: B3.24i — save → close → open при ЖИВОМ постороннем теле даёт те же 9000/1000 при двух телах и признаке в дереве, а ПРАВКА ОПОРЫ ПОСЛЕ переоткрытия (y=15 → y=5) даёт 15000 при S = 1000: потеря адресности при переоткрытии разрезала бы и S (1000 → 500), чего не произошло. НЕСКОЛЬКО посторонних тел одновременно: B3.24k (S 1000 и S2 1500) — режется только A (9000), оба посторонних целы. B3.24j — плоскость x=60 НЕ пересекает цель A (x ≤ 40), а S (x ≥ 100) лежит ЦЕЛИКОМ на положительной стороне и при умолчании «Все объекты» был бы срезан начисто: продукт НЕ отказал (код ответа отсутствует) и НЕ изменил ничего — A 18000, S 1000, тел 2. ГРАНИЦА: не измерены (1) путь отказа cut_not_addressed_to_target_body — признак, созданный БЕЗ области применения (умолчание «Все объекты»), и обращение к нему как к адресованному: B3.24j отказа не дал вовсе, поэтому ветвь осталась невыполненной; (2) сочетание переоткрытия с НЕСКОЛЬКИМИ посторонними телами (переоткрытие измерено с одним посторонним, несколько посторонних — без переоткрытия); (3) адресность, переданная ДРУГОЙ сессией или другим инструментом. Строка утверждает адресность НА ПЕРЕЧИСЛЕННЫХ постановках, а не «адресность вообще».
- `SM-17.reposition.translate_by_vector`:
  - ГРАНИЦА ЧТЕНИЯ ПАРАМЕТРОВ ПРЕОБРАЗОВАНИЯ. ТРЕБОВАНИЕ ЗАКРЫТО ИЗМЕРЕНИЕМ, а не переформулировкой: продукт читает параметры преобразования из модели, включая переоткрытый документ, и публикует их. ЧЕМ ЗАКРЫТО: проба --reposition-params, прогон a336120926fc4652a8bf737562568271 (шаги RP.1–RP.25), отчёт docs/acceptance/api7/reposition-params.json; и приёмка ПРОДУКТА на бинарниках поставки строками B3M.09.read, B3M.09.save_reopen, B3M.10.read, B3M.10.save_reopen. Все четыре строки читают переоткрытый документ через свежую ссылку ДО любой записи и сверяются с ОБЪЯВЛЕННЫМ ожиданием, а не с наблюдаемым. ПОРЯДОК И ЕДИНИЦЫ УГЛОВ — ИЗ ДОКУМЕНТАЦИИ И ИЗМЕРЕНИЯ, А НЕ ПОДБРАНЫ ПОД ОДИН ПРИМЕР. Справка даёт композицию трёх углов РИСУНКОМ (rotation_pict.html → images/_praezession.jpg), поэтому шесть мыслимых порядков были СРАВНЕНЫ ПО МАТРИЦЕ на измеренных позах: расхождение нулевое только у PNR (Precession → Nutation → Rotation, M = Rz(P)·Rx(N)·Rz(R)), у остальных пяти — 1. Единицы — градусы (измерено: запрошенные 30° читаются как 29.99999999999998). ПРЕОБРАЗОВАНИЕ ДОКАЗЫВАЕТСЯ ЭКВИВАЛЕНТНОСТЬЮ МАТРИЦ, А НЕ СОВПАДЕНИЕМ ТРОЙКИ ЧИСЕЛ, и это требование наряда, а не удобство: параметризация неоднозначна — при нутации π у разложения ДВА законных решения, поэтому запись проверяется восстановлением матрицы из свежепрочитанных параметров и сравнением с запрошенной (допуск 1e-6; верный порядок расходится на 2.2e-16, неверный — на 1). Отрицательный контроль: WrongOrder_DoesNotReproduceTheMeasuredMatrix (tests/Unit/KompasMcp.Unit/EulerOrientationTests.cs) требует расхождения > 0.5 у неверного порядка. ЧТО ЧИТАЕТСЯ: reposition_kind — всегда; reposition_vector_mm — у переноса; reposition_axis_direction_mm и reposition_angle_deg — у поворота. Произвольное направление оси (не только координатное), угол и ось через точку ВНЕ начала координат выражаются: тройка углов задаёт ориентацию целиком, а переносная часть размещения читается отдельно. ЧЕГО НЕ ЧИТАЕТСЯ, И ЭТО НАЗВАНО: reposition_axis_point_mm. Документированного члена для точки оси нет ни у одного интерфейса цепочки — IBodyReposition, ILocalCoordinateSystem/IPoint3D, IPoint3DParamDisplace, ILocalCSAxesDirectionParam, ILocalCSEulerParam, ILocalCSObject (шаги RP.10, RP.13; справка объявляет ILocalCSObject.CoordinateSystem как IModelObject). Сверх того точка оси НЕ ЯВЛЯЕТСЯ свойством размещения: запись X/Y/Z = c МЕНЯЕТ габарит повёрнутого тела — (−5,0,0)…(5,20,5) вместо (−5,−5,0)…(5,15,5), — тогда как запись X/Y/Z = c − R·c его СОХРАНЯЕТ (RP.12), то есть поворот вокруг любой точки одной и той же прямой даёт ТО ЖЕ размещение. Из прочитанных ориентации и переноса восстанавливается ПРЕДСТАВИТЕЛЬ прямой, а не исходный вход, поэтому поле не публикуется и НАЗЫВАЕТСЯ причиной, а не пустует молча. ПРЕЖНИЙ ИЗМЕРЕННЫЙ ФАКТ, ИЗ-ЗА КОТОРОГО ЗАМЕНЁН МАРШРУТ ЗАПИСИ (не отменён и не переписан): матричный вид размещения отдаёт записанное ТОЛЬКО В СЕССИИ ЗАПИСИ. Живой поворот +90° вокруг Z читается (0,1,0) при габарите (−5,−5,0)…(5,15,5); тот же признак после сохранения, закрытия и открытия — (1,0,0) при ТОЙ ЖЕ геометрии (RP.16); WriteToFile на переоткрытом документе даёт единичную матрицу (RP.18); запись в тот же элемент возвращает верное чтение, но оно живёт ровно до следующего открытия (RP.20). Отличить «записано» от «не восстановлено» НЕЧЕМ, и это измерено: ILocalCoordinateSystem.Valid читается True в ОБОИХ состояниях (RP.16), OrientationType — 0 в обоих, ILocalCSAxesDirectionParam.LeadAxis — o3d_unknown в обоих; документированная последовательность работы с документом тоже чтения не восстанавливает — RP.23 прочитал (1,0,0) сразу после открытия, после IModelObject.Update() признака, после ILocalCoordinateSystem.Update() и после RebuildModel+RebuildDocument, все четыре ступени единичны при габарите, подтверждающем поворот; документированная коллекция ЛСК размещения пуста (RP.21: элементов 0). Поэтому единичная ориентация переоткрытого признака НЕ означает переноса — она не означает ничего, и именно она давала ложный ответ reposition_kind = «translate» у ЗАПИСАННОГО ПОВОРОТА. Матрица больше НЕ ЧИТАЕТСЯ НИ РАЗУ, а размещение ЗАПИСЫВАЕТСЯ ПАРАМЕТРАМИ (см. B3_REPOSITION_ROUTE). ЗАКРЫТЫЕ ВЕТВИ, чтобы их не искали заново: IPoint3DParamDisplace.DX/DY/DZ недостижимы, пока ParameterType не выставлен в ksPDisplace; Vector3D(ось) = null, ILocalCSAxesDirectionParam.DirectingObject = null, LeadAxis = o3d_unknown; IBodyReposition.RepositionObjects объявлен в библиотеке типов, но не в interop, и чисел не несёт; интерфейс IPlacement3D (GetMatrix3D/GetOrigin/GetEulerAngles/GetPoint3D) объект Position не реализует — члены отвечают DISP_E_UNKNOWNNAME (проба --reposition-read, прогон 9801ee2579f348fa8366dab2131f7b23), а Position подтверждает ровно IPoint3D, ILocalCoordinateSystem, ILocalCSObject и IModelObject (RP.10). УГОЛ В РЕЖИМЕ ОСЕЙ НЕ ЧИТАЕТСЯ ПО СПРАВКЕ: ILocalCSAxesDirectionParam.AngleByOwnAxis — «Свойство доступно только для записи» (ilocalcsaxesdirctionparam_anglebyownaxis.html), поэтому режим осей для чтения не годится и продукт читает режим углов. СОЗДАННОЕ МАТРИЦОЙ НЕ ПЕРЕВОДИТСЯ МОЛЧА: у признака, записанного прежней редакцией, OrientationType читается 0 (ksAxisOrientation), и продукт ОТКАЗЫВАЕТ, называя все пять полей преобразования, а не выдаёт нули и не выводит вид из единичной ориентации. Успех на новых признаках поддержки старых не доказывает — это разные утверждения, и второе здесь не заявлено. СНЯТИЕ — НЕ РЕАЛИЗОВАННАЯ ФУНКЦИЯ, и здесь ничего не снято: знаменатель не уменьшался, счётчик закрытых вырос на ЗАКРЫТИЕ, а не на удаление. Запрет объявлять входные поля читаемыми, когда они не прочитаны, — B3_REMOVED_READ_CLAIMS ниже и сторож REPOSITION_READ_INPUTS в scripts/mcp-smoke.py.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПОЛЯ УДАЛЕНИЯ ЧИТАЮТСЯ, А НЕ УГАДЫВАЮТСЯ. Правка §6 заменила одно условие «ровно на один меньше» на три РАЗНЫХ утверждения: feature_removed (удалён ли ЦЕЛЕВОЙ признак по идентичности объекта), cascade_within_candidates (ушли ли ТОЛЬКО он и объявленные кандидаты), independent_objects_preserved (целы ли объекты, стоявшие ДО него). Строки B3.54/B3.55 читают ИМЕННО ЭТИ поля, а не исход: без такого чтения зелёная строка не отличалась бы от строки, доказывающей геометрию. РАЗЛИЧАЮЩЕЕ: B3.54 — каскад, где дерево теряет БОЛЬШЕ одного элемента (пара чисел в наблюдении расходится на 2), и прежнее условие объявило бы цель НЕудалённой; B3.55 — удаление зависимого, где набор «до цели» НЕПУСТ и проверка идёт по настоящему набору, а не ни на чём. ПОПРАВКА ОТ 19.09.2026, 14:15: прежде здесь стояло «отрицательный контроль пути отказа не поставлен». Контроль ПОСТАВЛЕН строкой B3.57 и он РАЗЛИЧАЮЩИЙ: отказ DEPENDENT_FEATURES до мутации несёт ОДНУ проверку host_validation (блок verification при этом ЕСТЬ, но полей §6 в нём нет), а удаление с подтверждением в ТОЙ ЖЕ постановке публикует ВСЕ ТРИ поля. Обе половины обязательны: без положительной «поля нет» прошло бы и на продукте, который не публикует их никогда, — то есть отсутствие доказательства подтверждалось бы как доказательство. ОСТАЁТСЯ ГРАНИЦЕЙ: не измерена ветвь, где ушёл объект ВНЕ объявленных кандидатов — она требует постороннего исчезновения, которого штатным вызовом не получить. Отдельно названо: числа в наблюдении cascade_within_candidates считают ЭЛЕМЕНТЫ ДЕРЕВА (тела + признаки), хотя подпись говорит «признаков» — измерено 4→3 при признаках 2→1; подпись и операнд расходятся.
  - РЕВИЗИЯ: КОНВЕРТ И СВЕЖЕЕ ЧТЕНИЕ СХОДЯТСЯ — ПРОВЕРЕНО ПО КАЖДОЙ СТУПЕНИ ОТДЕЛЬНО. Строки B3.54 и B3.56 читают пару «revision_after из конверта мутации» и «revision из kompas_get_context СРАЗУ после НЕЁ ЖЕ» и требуют, чтобы продолжение работы было возможно по любой из двух. Измерено: перенос 8/8, поворот 9/9 (B3.54) и 8/8, 10/10 (B3.56) — расхождения нет ни на одной ступени, коды обеих ступеней опубликованы рядом. ЧЕСТНО: это НЕ свойство, которое продукт обязан сохранять; строка доказывает, что клиент не обрывается ни на одном из двух источников, и публикует пару, чтобы расхождение, если оно появится, было ВИДНО в доказательстве, а не выведено из вердикта. ГРАНИЦА: не измерено, отвергается ли ЗАНИЖЕННАЯ ревизия — без этого нельзя утверждать, что сверка ревизии защищает от записи по устаревшему состоянию. УСТАРЕЛО (19.09.2026, до 14:15): здесь стояло «ДВЕ ОПУБЛИКОВАННЫЕ РЕВИЗИИ ОДНОГО ДОКУМЕНТА РАСХОДЯТСЯ, ПРИЧИНА НЕ УСТАНОВЛЕНА… конверт отдаёт revision_after = 10, а свежий kompas_get_context — revision = 9… следствие измерено: продолжение по чтению принимается…» — утверждение ОПРОВЕРГНУТО починкой прибора: сравнивались величины из разных моментов. Причина искалась у продукта, а лежала в строке доказательства.
- `SM-17.reposition.rotate_about_axis`:
  - ГРАНИЦА ЧТЕНИЯ ПАРАМЕТРОВ ПРЕОБРАЗОВАНИЯ. ТРЕБОВАНИЕ ЗАКРЫТО ИЗМЕРЕНИЕМ, а не переформулировкой: продукт читает параметры преобразования из модели, включая переоткрытый документ, и публикует их. ЧЕМ ЗАКРЫТО: проба --reposition-params, прогон a336120926fc4652a8bf737562568271 (шаги RP.1–RP.25), отчёт docs/acceptance/api7/reposition-params.json; и приёмка ПРОДУКТА на бинарниках поставки строками B3M.09.read, B3M.09.save_reopen, B3M.10.read, B3M.10.save_reopen. Все четыре строки читают переоткрытый документ через свежую ссылку ДО любой записи и сверяются с ОБЪЯВЛЕННЫМ ожиданием, а не с наблюдаемым. ПОРЯДОК И ЕДИНИЦЫ УГЛОВ — ИЗ ДОКУМЕНТАЦИИ И ИЗМЕРЕНИЯ, А НЕ ПОДБРАНЫ ПОД ОДИН ПРИМЕР. Справка даёт композицию трёх углов РИСУНКОМ (rotation_pict.html → images/_praezession.jpg), поэтому шесть мыслимых порядков были СРАВНЕНЫ ПО МАТРИЦЕ на измеренных позах: расхождение нулевое только у PNR (Precession → Nutation → Rotation, M = Rz(P)·Rx(N)·Rz(R)), у остальных пяти — 1. Единицы — градусы (измерено: запрошенные 30° читаются как 29.99999999999998). ПРЕОБРАЗОВАНИЕ ДОКАЗЫВАЕТСЯ ЭКВИВАЛЕНТНОСТЬЮ МАТРИЦ, А НЕ СОВПАДЕНИЕМ ТРОЙКИ ЧИСЕЛ, и это требование наряда, а не удобство: параметризация неоднозначна — при нутации π у разложения ДВА законных решения, поэтому запись проверяется восстановлением матрицы из свежепрочитанных параметров и сравнением с запрошенной (допуск 1e-6; верный порядок расходится на 2.2e-16, неверный — на 1). Отрицательный контроль: WrongOrder_DoesNotReproduceTheMeasuredMatrix (tests/Unit/KompasMcp.Unit/EulerOrientationTests.cs) требует расхождения > 0.5 у неверного порядка. ЧТО ЧИТАЕТСЯ: reposition_kind — всегда; reposition_vector_mm — у переноса; reposition_axis_direction_mm и reposition_angle_deg — у поворота. Произвольное направление оси (не только координатное), угол и ось через точку ВНЕ начала координат выражаются: тройка углов задаёт ориентацию целиком, а переносная часть размещения читается отдельно. ЧЕГО НЕ ЧИТАЕТСЯ, И ЭТО НАЗВАНО: reposition_axis_point_mm. Документированного члена для точки оси нет ни у одного интерфейса цепочки — IBodyReposition, ILocalCoordinateSystem/IPoint3D, IPoint3DParamDisplace, ILocalCSAxesDirectionParam, ILocalCSEulerParam, ILocalCSObject (шаги RP.10, RP.13; справка объявляет ILocalCSObject.CoordinateSystem как IModelObject). Сверх того точка оси НЕ ЯВЛЯЕТСЯ свойством размещения: запись X/Y/Z = c МЕНЯЕТ габарит повёрнутого тела — (−5,0,0)…(5,20,5) вместо (−5,−5,0)…(5,15,5), — тогда как запись X/Y/Z = c − R·c его СОХРАНЯЕТ (RP.12), то есть поворот вокруг любой точки одной и той же прямой даёт ТО ЖЕ размещение. Из прочитанных ориентации и переноса восстанавливается ПРЕДСТАВИТЕЛЬ прямой, а не исходный вход, поэтому поле не публикуется и НАЗЫВАЕТСЯ причиной, а не пустует молча. ПРЕЖНИЙ ИЗМЕРЕННЫЙ ФАКТ, ИЗ-ЗА КОТОРОГО ЗАМЕНЁН МАРШРУТ ЗАПИСИ (не отменён и не переписан): матричный вид размещения отдаёт записанное ТОЛЬКО В СЕССИИ ЗАПИСИ. Живой поворот +90° вокруг Z читается (0,1,0) при габарите (−5,−5,0)…(5,15,5); тот же признак после сохранения, закрытия и открытия — (1,0,0) при ТОЙ ЖЕ геометрии (RP.16); WriteToFile на переоткрытом документе даёт единичную матрицу (RP.18); запись в тот же элемент возвращает верное чтение, но оно живёт ровно до следующего открытия (RP.20). Отличить «записано» от «не восстановлено» НЕЧЕМ, и это измерено: ILocalCoordinateSystem.Valid читается True в ОБОИХ состояниях (RP.16), OrientationType — 0 в обоих, ILocalCSAxesDirectionParam.LeadAxis — o3d_unknown в обоих; документированная последовательность работы с документом тоже чтения не восстанавливает — RP.23 прочитал (1,0,0) сразу после открытия, после IModelObject.Update() признака, после ILocalCoordinateSystem.Update() и после RebuildModel+RebuildDocument, все четыре ступени единичны при габарите, подтверждающем поворот; документированная коллекция ЛСК размещения пуста (RP.21: элементов 0). Поэтому единичная ориентация переоткрытого признака НЕ означает переноса — она не означает ничего, и именно она давала ложный ответ reposition_kind = «translate» у ЗАПИСАННОГО ПОВОРОТА. Матрица больше НЕ ЧИТАЕТСЯ НИ РАЗУ, а размещение ЗАПИСЫВАЕТСЯ ПАРАМЕТРАМИ (см. B3_REPOSITION_ROUTE). ЗАКРЫТЫЕ ВЕТВИ, чтобы их не искали заново: IPoint3DParamDisplace.DX/DY/DZ недостижимы, пока ParameterType не выставлен в ksPDisplace; Vector3D(ось) = null, ILocalCSAxesDirectionParam.DirectingObject = null, LeadAxis = o3d_unknown; IBodyReposition.RepositionObjects объявлен в библиотеке типов, но не в interop, и чисел не несёт; интерфейс IPlacement3D (GetMatrix3D/GetOrigin/GetEulerAngles/GetPoint3D) объект Position не реализует — члены отвечают DISP_E_UNKNOWNNAME (проба --reposition-read, прогон 9801ee2579f348fa8366dab2131f7b23), а Position подтверждает ровно IPoint3D, ILocalCoordinateSystem, ILocalCSObject и IModelObject (RP.10). УГОЛ В РЕЖИМЕ ОСЕЙ НЕ ЧИТАЕТСЯ ПО СПРАВКЕ: ILocalCSAxesDirectionParam.AngleByOwnAxis — «Свойство доступно только для записи» (ilocalcsaxesdirctionparam_anglebyownaxis.html), поэтому режим осей для чтения не годится и продукт читает режим углов. СОЗДАННОЕ МАТРИЦОЙ НЕ ПЕРЕВОДИТСЯ МОЛЧА: у признака, записанного прежней редакцией, OrientationType читается 0 (ksAxisOrientation), и продукт ОТКАЗЫВАЕТ, называя все пять полей преобразования, а не выдаёт нули и не выводит вид из единичной ориентации. Успех на новых признаках поддержки старых не доказывает — это разные утверждения, и второе здесь не заявлено. СНЯТИЕ — НЕ РЕАЛИЗОВАННАЯ ФУНКЦИЯ, и здесь ничего не снято: знаменатель не уменьшался, счётчик закрытых вырос на ЗАКРЫТИЕ, а не на удаление. Запрет объявлять входные поля читаемыми, когда они не прочитаны, — B3_REMOVED_READ_CLAIMS ниже и сторож REPOSITION_READ_INPUTS в scripts/mcp-smoke.py.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПОЛЯ УДАЛЕНИЯ ЧИТАЮТСЯ, А НЕ УГАДЫВАЮТСЯ. Правка §6 заменила одно условие «ровно на один меньше» на три РАЗНЫХ утверждения: feature_removed (удалён ли ЦЕЛЕВОЙ признак по идентичности объекта), cascade_within_candidates (ушли ли ТОЛЬКО он и объявленные кандидаты), independent_objects_preserved (целы ли объекты, стоявшие ДО него). Строки B3.54/B3.55 читают ИМЕННО ЭТИ поля, а не исход: без такого чтения зелёная строка не отличалась бы от строки, доказывающей геометрию. РАЗЛИЧАЮЩЕЕ: B3.54 — каскад, где дерево теряет БОЛЬШЕ одного элемента (пара чисел в наблюдении расходится на 2), и прежнее условие объявило бы цель НЕудалённой; B3.55 — удаление зависимого, где набор «до цели» НЕПУСТ и проверка идёт по настоящему набору, а не ни на чём. ПОПРАВКА ОТ 19.09.2026, 14:15: прежде здесь стояло «отрицательный контроль пути отказа не поставлен». Контроль ПОСТАВЛЕН строкой B3.57 и он РАЗЛИЧАЮЩИЙ: отказ DEPENDENT_FEATURES до мутации несёт ОДНУ проверку host_validation (блок verification при этом ЕСТЬ, но полей §6 в нём нет), а удаление с подтверждением в ТОЙ ЖЕ постановке публикует ВСЕ ТРИ поля. Обе половины обязательны: без положительной «поля нет» прошло бы и на продукте, который не публикует их никогда, — то есть отсутствие доказательства подтверждалось бы как доказательство. ОСТАЁТСЯ ГРАНИЦЕЙ: не измерена ветвь, где ушёл объект ВНЕ объявленных кандидатов — она требует постороннего исчезновения, которого штатным вызовом не получить. Отдельно названо: числа в наблюдении cascade_within_candidates считают ЭЛЕМЕНТЫ ДЕРЕВА (тела + признаки), хотя подпись говорит «признаков» — измерено 4→3 при признаках 2→1; подпись и операнд расходятся.
  - РЕВИЗИЯ: КОНВЕРТ И СВЕЖЕЕ ЧТЕНИЕ СХОДЯТСЯ — ПРОВЕРЕНО ПО КАЖДОЙ СТУПЕНИ ОТДЕЛЬНО. Строки B3.54 и B3.56 читают пару «revision_after из конверта мутации» и «revision из kompas_get_context СРАЗУ после НЕЁ ЖЕ» и требуют, чтобы продолжение работы было возможно по любой из двух. Измерено: перенос 8/8, поворот 9/9 (B3.54) и 8/8, 10/10 (B3.56) — расхождения нет ни на одной ступени, коды обеих ступеней опубликованы рядом. ЧЕСТНО: это НЕ свойство, которое продукт обязан сохранять; строка доказывает, что клиент не обрывается ни на одном из двух источников, и публикует пару, чтобы расхождение, если оно появится, было ВИДНО в доказательстве, а не выведено из вердикта. ГРАНИЦА: не измерено, отвергается ли ЗАНИЖЕННАЯ ревизия — без этого нельзя утверждать, что сверка ревизии защищает от записи по устаревшему состоянию. УСТАРЕЛО (19.09.2026, до 14:15): здесь стояло «ДВЕ ОПУБЛИКОВАННЫЕ РЕВИЗИИ ОДНОГО ДОКУМЕНТА РАСХОДЯТСЯ, ПРИЧИНА НЕ УСТАНОВЛЕНА… конверт отдаёт revision_after = 10, а свежий kompas_get_context — revision = 9… следствие измерено: продолжение по чтению принимается…» — утверждение ОПРОВЕРГНУТО починкой прибора: сравнивались величины из разных моментов. Причина искалась у продукта, а лежала в строке доказательства.
- `SM-18.grid.single_row`:
  - count1 = 5 при шаге 20 ставит пятую копию на кромку пластины (x = 100) и снимает половину отверстия: измерено снятое 3 534,29173528853 = 4,5 · 250π против аналитических 5 · 250π. Ожидание «пять полных копий» было неверным — исправлено ОНО, а не замер.
  - angle1_deg уводит направление С построенной оси: измерено, что при оси X и angle1_deg = 90 копии уходят на ось Y. Прямоугольность сетки задаётся взаимной перпендикулярностью осей и углом МЕЖДУ направлениями (по умолчанию 90°), а не равенством angle1_deg = angle2_deg = 90°.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.refs.axes` — ось для массива: маршрут авторства найден (IAuxiliaryGeomContainer → Axes3D.Add → IAxis3DBy2Points, Update() после обеих точек), но продуктовой подачи оси нет и адресация оси через контракт не спроектирована. Заявленное действие этой строки не опирается на закрытие `dep.refs.axes`; зависимость остаётся открытой и названа здесь по имени.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.units.confirm` — единицы объявлены на весь профиль, закрыты единицы режимов B4; единицы остальных семейств не перемерялись. Заявленное действие этой строки не опирается на закрытие `dep.units.confirm`; зависимость остаётся открытой и названа здесь по имени.
- `SM-18.grid.rectangular_grid`:
  - angle2_deg — угол МЕЖДУ направлениями, а не «наклон второй оси». Измерено пробой в одной постановке: при angle2_deg = 0 второе направление совмещается с первым и копии продолжают первую ось (измерены центры x = 20, 40, 60, 50, 70, 90 при y = 20); при 90° встают по второй оси; при 270° модель нормализует значение до 180°. Поэтому незаданный угол НЕ ЗАПИСЫВАЕТСЯ вовсе: пока поле было не-nullable, адаптер писал 0 всегда, и прямоугольная сетка вырождалась в линию.
  - Второе направление задаётся осью −Y, а не +Y: при оси +Y и шаге 30 второй ряд встал бы в y = 50, то есть ЦЕЛИКОМ за габаритом пластины (y ≤ 40), и снял бы ноль материала.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.refs.axes` — ось для массива: маршрут авторства найден (IAuxiliaryGeomContainer → Axes3D.Add → IAxis3DBy2Points, Update() после обеих точек), но продуктовой подачи оси нет и адресация оси через контракт не спроектирована. Заявленное действие этой строки не опирается на закрытие `dep.refs.axes`; зависимость остаётся открытой и названа здесь по имени.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.units.confirm` — единицы объявлены на весь профиль, закрыты единицы режимов B4; единицы остальных семейств не перемерялись. Заявленное действие этой строки не опирается на закрытие `dep.units.confirm`; зависимость остаётся открытой и названа здесь по имени.
- `SM-18.grid.operations`:
  - Новых тел не появляется: измерено, что число тел остаётся 1 при трёх экземплярах вырезания.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.bodies.multibody` — «тело №0» не является универсальной целью: ΔV обязан измеряться ПО КАЖДОМУ ТЕЛУ, а не только по суммарному объёму документа. Заявленное действие этой строки не опирается на закрытие `dep.bodies.multibody`; зависимость остаётся открытой и названа здесь по имени.
- `SM-18.grid.bodies`:
  - Копируется тело целиком: измерено, что при шаге 120 (пластина шириной 100 не пересекается с копией) документ содержит три тела по 80 000 мм³, а подавление признака оставляет одно.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.bodies.multibody` — «тело №0» не является универсальной целью: ΔV обязан измеряться ПО КАЖДОМУ ТЕЛУ, а не только по суммарному объёму документа. Заявленное действие этой строки не опирается на закрытие `dep.bodies.multibody`; зависимость остаётся открытой и названа здесь по имени.
- `SM-19.circular.full_circle_no_duplicate`:
  - Кольцевое направление — это (Count2, Step2), а не (Count1, Step1): страница icircularpattern_props.html называет их именно так, и измерение это подтверждает.
  - Радиус кольца задаётся положением ИСХОДНОГО экземпляра: при исходном отверстии в (20, 20) и оси (50, 0) радиус равен 36,06 мм, поэтому count2 = 3 выводит один экземпляр за габарит пластины (y ≤ 40). Правится вниз (4 → 2), а не вверх.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.units.confirm` — единицы объявлены на весь профиль, закрыты единицы режимов B4; единицы остальных семейств не перемерялись. Заявленное действие этой строки не опирается на закрытие `dep.units.confirm`; зависимость остаётся открытой и названа здесь по имени.
- `SM-19.circular.angular_range`:
  - Исходное отверстие обязано лежать так, чтобы ВСЁ кольцо помещалось в материал: измерено, что при исходном (20, 20) один экземпляр сектора выходит за габарит и снимает меньше материала (77 683,53147055213 против аналитических 77 643,80550980766, разница 39,725960744472104). Ожидание «три полных копии» было неверным; исходник перенесён в (50, 20).
  - Следствие для эталона: кольцо, не помещающееся в материал, даёт объём, который нельзя сверить аналитикой, — такие постановки для сверки не годятся.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.units.confirm` — единицы объявлены на весь профиль, закрыты единицы режимов B4; единицы остальных семейств не перемерялись. Заявленное действие этой строки не опирается на закрытие `dep.units.confirm`; зависимость остаётся открытой и названа здесь по имени.
- `SM-19.circular.operations`:
  - Новых тел не появляется: число тел остаётся 1.
- `SM-19.circular.bodies`:
  - Копируется тело целиком: измерено, что три экземпляра дают три тела по 8 000 мм³ (плита 40×20×10).
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.bodies.multibody` — «тело №0» не является универсальной целью: ΔV обязан измеряться ПО КАЖДОМУ ТЕЛУ, а не только по суммарному объёму документа. Заявленное действие этой строки не опирается на закрытие `dep.bodies.multibody`; зависимость остаётся открытой и названа здесь по имени.
- `SM-23.mirror_all.bodies_selection`:
  - Исходные объекты — ЯВНЫЕ body:-ссылки. Измерено, что пустой список создаёт признак, но не отражает ни одного тела, а до правки адаптера явные ссылки на тела отвергались STALE_REFERENCE: разбор ссылок шёл ВСЕГДА как по признакам, тогда как контракт обещает для all_bodies body:-ссылки.
  - choose_bodies_type = new_body обязателен для удвоения тел: измерено, что при all_bodies тела удваиваются НА МЕСТЕ (2 тела по 8 000 вместо 4 по 4 000), и «суммарный объём вырос вдвое» такого удвоения не различает — тела считаются по каждому отдельно.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.refs.planes` — плоскость зеркала: решение о знаке нормали (нормаль YOZ направлена в −X) обязано быть записано В КОНТРАКТ, а не спрятано в ResolvePlaneEntity. Заявленное действие этой строки не опирается на закрытие `dep.refs.planes`; зависимость остаётся открытой и названа здесь по имени.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.selection.unambiguous` — AMBIGUOUS_SELECTION при двух подходящих кандидатах не проверялся вообще. Заявленное действие этой строки не опирается на закрытие `dep.selection.unambiguous`; зависимость остаётся открытой и названа здесь по имени.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.bodies.multibody` — «тело №0» не является универсальной целью: ΔV обязан измеряться ПО КАЖДОМУ ТЕЛУ, а не только по суммарному объёму документа. Заявленное действие этой строки не опирается на закрытие `dep.bodies.multibody`; зависимость остаётся открытой и названа здесь по имени.
- `dep.sketch.entities`:
  - закрыто только ЧАСТИЧНО и это важно: 'edit'/'save_reopen' подтверждены для измеренной области (основная XY, профиль — окружность, сквозное вырезание). Требование устойчивого идентификатора сущности НЕ выполнено: маршрут ищет по координате, выведенной из модели, то есть адрес не переживает изменение геометрии между шагами
  - ограничения (совпадение, параллельность, размеры) не проверялись вообще
  - ПОПРАВКА 21.09.2026 (наряд DEPENDENCIES_FULL_CLOSURE_DEVELOPER_PROMPT.md §3): прежняя запись утверждала, что перечисления сущностей эскиза нет и потому `discover`/`read` остаются `not_started`. Измерено на поставке `publish-deproutes-r2-20260921`: перечисление ЕСТЬ — `kompas_list_sketch_entities`, строка `DEP.DSE.01.discover` (обзор по `sketch_ref`), и адресное чтение `DEP.DSE.03.read` (`sketch_ref` + `address`). Обе строки PASS, обе привязаны. Прежнее ограничение снято по измерению, а не по желанию.
- `dep.refs.planes`:
  - G07 (знаки XZ/YZ) через MCP не подтверждена
- `dep.refs.points_axes`:
  - попытка задать позицию отверстия точкой AssociationVertex из IPoints3D исход не изменила — см. SM-07.native_hole.position_off_origin
- `dep.selection.unambiguous`:
  - G05 (неоднозначный выбор) не проверялась вообще
- `dep.lifecycle.feature_cycle`:
  - реализовано в адаптере и каталоге инструментов, через MCP ещё не приёмдено: строк приёмки нет
  - зависимые — кандидаты по порядку дерева: достоверного API-перечня зависимых нет ни в API5, ни в API7 (проба L.8 + рефлексия), поэтому удаление с непустым перечнем отказывает DEPENDENT_FEATURES без confirm_dependents
  - AUX-SKETCH.entity_enumeration: маршрут перечисления найден только в API7 (ISketch.ModelObjects, dispid 2006) и ещё не исполнен; в API5 отрицательный результат подтверждён вторично на переоткрытом документе
  - подавленный признак не показывается kompas_list_features (исчезает из коллекции 110) — измерено L05
  - удаление признака, созданного вне MCP, ещё не приёмдено: L08 удалял перечитанный после reopen, но построенный сервером признак
- `dep.pattern.associativity`:
  - ЗАКРЫТА ИЗМЕРЕНИЕМ 20.09.2026 своими доказательствами и своим прогоном, а не попутно от закрытия строк B4 (наряд §12). Полная приёмка подтверждена отдельно: все семь строк, опирающихся на эту зависимость (SM-18.grid.single_row / rectangular_grid / operations / bodies, SM-19.circular.operations / bodies, SM-23.mirror_array.selected_operations), закрыты — 10/10 действий verified у каждой. Наряд §17.1 запрещает «поднимать» общие зависимости без полной приёмки; здесь она есть, и это измерено, а не предположено.
  - ПОЛОВИНА §11.1 «меняется ИСХОДНЫЙ элемент, а не массив» — строка B4.08. Правка эскиза источника: объём, снятый массивом, 2945.2431127404707 против 981.7477042468236 у источника в одиночку, отношение ровно 3.0 при ожидании ровно 3,0. Та же правка измерена ДО правки, ПОСЛЕ правки И ПОСЛЕ reopen: объём после переоткрытия 77054.75688725953 совпал с объёмом до него, снятое массивом снова 2945.2431127404707, отношение снова ровно 3.0. Это и есть OQ-B-01 — он закрыт ИЗМЕРЕНИЕМ, а не пересказом справки.
  - ПОЛОВИНА §11.2 «массив — единый объект» — строки B4M.<NN>.edit: правка меняет ТОТ ЖЕ признак через kompas_update_feature и ровно запрошенное; два похожих признака не путаются по имени, объёму или индексу.
  - Критерий зависимости «массив отдельных несвязанных тел не засчитывается» измерен и подтверждён: массив ОПЕРАЦИЙ (тип 35/36) новых тел не создаёт — число тел 1 при трёх экземплярах вырезания; массив ТЕЛ (тип 528/529) копирует тело целиком — три тела по 80 000 мм³ (плита) и по 8 000 мм³ (плита 40×20×10). Различает их ТИП объекта в дереве, а не отображаемое имя: имя у обоих — «Массив по сетке:1».
  - ОГОВОРКА О ПРИБОРЕ, А НЕ О ПРОДУКТЕ. Сторож действия `edit` (ACTION_CALLS в scratch/_build_api_compliance.py) называет ТОЛЬКО маршрут правки ПРИЗНАКА — kompas_update_feature. Правка ИСТОЧНИКА в B4.08 идёт через kompas_edit_sketch, и расширение подписи на этот маршрут измерено и ОТВЕРГНУТО: оно вывело бы `edit` на 10 ЧУЖИХ строках создания, то есть снизило бы различительную силу сторожа, а не исправило узкое правило. Поэтому заявка `edit` этой зависимости опирается на строки B4M.<NN>.edit, а половина §11.1 названа здесь ПРЯМО, чтобы её не приняли за покрытую теми же строками.
- `dep.units.confirm`:
  - ОСТАЁТСЯ ОТКРЫТОЙ, и это измеренное состояние, а не пробел записи. Обязательное действие — `geometry_validation` — НЕ выставляется: наряд §17.1 запрещает «поднимать» общие зависимости без полной приёмки, а эта зависимость объявлена на ВЕСЬ профиль («шаги, углы, толщины и глубины КАЖДОГО нового режима подтверждаются отдельным числом») и служит опорой 18 строкам, из которых закрыты 14. Единицы режимов B4 измерены, единицы остальных семейств этим проходом не перемерялись — и это названо, а не выдано за покрытое.
  - Что ИЗМЕРЕНО этим проходом для режимов B4, отдельным числом, как требует §8: шаг сетки в МИЛЛИМЕТРАХ — B4.01, оси (20,20,0), (40,20,0), (60,20,0) при шаге 20; angle1_deg уводит направление С построенной оси — B4.01b, при 90° копии уходят на ось Y; угловой шаг кругового массива в ГРАДУСАХ — B4.02, шаг 90° снял 1570.796326794909 при ожидании 2·250π = 1570.7963267948967.
  - Отрицательный контроль В ТОЙ ЖЕ ПОСТАНОВКЕ (§8.2): значение 1,5708 как «90° в радианах» сняло 884.0823376357584 против 1570.796326794909 у градусов. Исходы различаются ИЗМЕРЕНИЕМ, а не намерением, — именно это и отличает градусы от радиан (расхождение в 57,3 раза), а не совпадение с ожиданием.
- `dep.api7.in_same_adapter`:
  - Закрыто для измеренной области: четыре режима родного отверстия проходят полный цикл (создание, чтение параметров, адресуемость признака, подавление/восстановление, удаление, save→close→reopen) на целевом build 24.0.0.2799.
  - Признак API7 различим из API5 по типу 583 (o3d_Hole3D) и ищется сканированием ОБЕИХ коллекций — OperationElement(110) и EntityCollection(-1). Это измеренная поправка: прежний поиск по типу 52 (o3d_holeOperation) не находил признак НИКОГДА, потому что 52 — номер создания через NewEntity, а в дереве он не появляется (проба N.1).
  - Мост пересекается только через Api7Bridge, и ни один вызов не минует очередь Worker и реестр документов/ревизий/ссылок. Своей STA-очереди API7 не заводит.
  - Изоляция вклада Perpendicular от опорной грани не измерена (см. SM-07.native_hole.axis_by_face_normal) — это ограничение строки режима, а не зависимости.
  - Создание через API7 в том же адаптере и той же STA-очереди дополнительно проверено на условном обозначении резьбы (TH-02 внешняя по ребру, TH-04 внутренняя по грани): IBody7.Threads -> IThreads.Add идёт через Api7Bridge, второго сеанса КОМПАС не заводится.
- `SM-04.base.single_profile_flat_path`:
  - в таблице 2.1 разрешён ровно один режим; документированное ограничение «только для объекта-сечения, недоступно при вырезании телом» попало в контракт описанием инструмента
  - профиль и траектория СУЩЕСТВУЮЩЕГО признака не правятся, и это измерено на ОБОИХ хранилищах: SetSketch определения API5 принят и не применён (объём 24674.011002723353 вместо 6168.502750680849), PathPartArray Clear+Add принят и не применён (24674.011002723353 вместо 31415.926535897932) — шаг B5.15; запись документированного свойства API7 IEvolution.Sketch (объявленный тип KompasAPI7.IModelObject) принята, Update() = true, тело не изменилось (24674.011002723353 вместо 6168.502750680849), запись в оба хранилища подряд — тоже не применена (24674.011002723353), и порядок исхода не меняет: запись ДО первого обращения к API7 даёт 24674.011002723353 вместо 7853.981633974483 — шаг B5.22. Признак при этом ЖИВ: правка режима через хранилище API7 применяется (15707.963267948984), поэтому «не применено» отличимо от «признак умер». Вход строки читается, но не перепривязывается
  - режим ориентации различается объёмом ТОЛЬКО на непрямой траектории: на прямой оба режима дают одно тело (измерено), поэтому строка B5K.01 доказывает правку ЧТЕНИЕМ параметра из модели, а строка B5K.02 — объёмом
  - перестроение документа (kompas_rebuild) отзывает ВСЕ ссылки документа (invalidateAll), поэтому правка идёт до перестроения; ссылка от создания до него не доживает — это измеренное свойство продукта, а не порядок прибора
- `SM-05.base.parallel_sections_order`:
  - порядок сечений ОБЪЁМОМ не доказывается: без цепочки прямой и обратный порядок дают 28000 и 27999.999999999996 — совпадение в пределах допуска. Порядок доказывается цепочкой соответствия: 0/20 на исходном порядке даёт 20000, на переставленном — 25999.99700225
  - замкнутость (closed) правимым параметром не объявлена: её запись на построенном признаке принимается (Update = true) и не применяется — читается обратно false, объём не меняется (шаг B5.13); замкнутость задаётся при создании
  - непараллельные плоскости сечений отвергаются ИМЕНОВАННЫМ кодом non_parallel_section_planes на обеих сторонах — и при создании, и при правке, — ДО записи; нечитаемые плоскости называются числом sections_unreadable, а не считаются параллельными по умолчанию
  - вход «набор сечений» живёт в ДВУХ хранилищах (определение API5 и ILoft), и это не деталь реализации, а измеренная причина отказа: пока определения не читали, правка набора применяется записью только в ILoft (16114.285825712945 → 48000), а ПОСЛЕ одного чтения ksBaseLoftDefinition.Sketchs() — того самого члена, которым читает kompas_get_feature, — та же запись отменяется первым же обновлением (прочитано сечений 3, объём остаётся 16114.285825712945); запись в оба хранилища отмену снимает (сечений 2, объём 48000). Измерено 20.09.2026 пробой, шаг B5.21, на признаке, созданном на трёх сечениях и сводимом к двум; на приёмке та же правка даёт 17114.28571301057 → 49000
- `SM-13.shell.uniform_thickness`:
  - толщина обязана быть положительным конечным числом: ноль и нечисловое значение отвергаются схемой ДО COM
  - толщина подтверждается ВТОРЫМ числом рядом с объёмом — числом граней; по одному объёму правка толщины неотличима от правки набора граней
- `SM-14.rib.mode_side_positions`:
  - Side считается ОТ НАПРАВЛЕНИЯ КРИВОЙ, а не от осей мира: на цепочке слева направо строит 0, на той же цепочке справа налево строит 1, а 0 отказывает. Значение передаётся как есть, подбирать его под геометрию сервер не будет
  - Принимаются только 0 (left) и 1 (right): значения 2 (up) и 3 (down) отвергаются до COM именованным отказом CAPABILITY_UNAVAILABLE с details.field = side. Измерено на двух геометриях (плита со срединной плоскостью и L-образная стенка с эскизом на грани), что 2 и 3 не строят там, где 0 и 1 строят
  - Ребро в УГОЛ между бортом и плитой не строится ни одним из двух положений: контур в углу отказал и по граням, и с отступом 1.5 мм (наряд RIB_POSITIONS)
  - Правка параметров построенного ребра и сохранение-переоткрытие закрыты строками R1-22…R1-27
  - body задаётся через API7 (IRib.Body, irib_body.html) ДО Create(): после Create() ядро уже отказывает на двутельной детали. Подтверждение - по телам (целевое выросло, остальные нет), строка R1-28
  - MEASURED: удаление ребра эскиз НЕ уносит - эскизов до и после удаления одинаково, из дерева уходит только ссылка ребра; строки R1-31, R1-37 и R1-42 сравнивают это число, а не только объём
- `SM-14.rib.mode_face_draft`:
  - Угол с НЕНУЛЕВЫМ значением проверен строкой R1-23: правка 0 → 5° даёт тот же объём, что построение сразу с 5° (толщина 10, симметрично), расхождение в пределах 1 %. Другие углы не измерялись
  - Угол наклона ГРАНИ не читается: в interop v24 нет IFace.GetNormal/ParamU*, поэтому подтверждение идёт объёмом и повторным чтением параметров, а не углом грани
- `SM-14.rib.mode_symmetric_thickness`:
  - Режим проверен на одной геометрии (плита 40×30×20, цепочка 400 мм²) и одной толщине 6 мм; на других толщинах отношение приростов не измерялось
  - Отказ на НЕприменённый режим (чтение thin_type не совпало с запрошенным) реализован, но отрицательной строкой не вызывался: получить его можно только сломанным ядром
  - SetThinParam(1, t, 0) (dtReverse) на измеренной геометрии отказывает (Update() = false) - вопрос В1 отчёта исследования, разбирается вместе с положениями Side
- `SM-15.union.explicit_target_and_tools`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
- `SM-16.split.plane_tool`:
  - expected_volume_mm3 — ОДНО ИМЯ И ТРИ ВЕЛИЧИНЫ: у kompas_boolean это объём главного тела, то есть СУММА всех тел документа; у kompas_split — сумма ЧАСТЕЙ; у kompas_cut_by_plane — объём ОСТАТКА. Объявленное число, не подтверждённое моделью, НАЗЫВАЕТСЯ в unverified_aspects (B3.40), и это не отказ: геометрия сверена независимо, а расхождение названо.
  - ОТКАЗ ЯДРА ДОХОДИТ КАК ОТКАЗ: касание по ребру и разнесённые тела (входы вне объявленной области применимости объединения) отвергаются IBoolean.Update() = false с кодом GEOMETRY_FAILED, partial_effects = true и ФАКТИЧЕСКИМ состоянием модели (B3.18, B3.44), а не выдаются за успех. Правило «успешный Update() не доказывает геометрию» проверяется против ОБЪЯВЛЕННОГО ожидания, а не против наблюдаемого. Это ГРАНИЦА ПРИМЕНИМОСТИ обычного union (справка v24: «Объединение тел возможно, если они пересекаются или имеют общую поверхность»), а не отдельный положительный режим: проверка B3.44 отвечает на вопрос «честен ли отказ», и положительного создания объединения разнесённых тел она не заявляет и не заменяет.
  - ПРАВКА ПРИЗНАКА B3 — У КАЖДОГО СЕМЕЙСТВА СВОЙ МАРШРУТ, переносить между семействами запрещено: перенос и поворот — параметры размещения (Position.OrientationType = ksEulerCorners + ILocalCSEulerParam и Position.ParameterType = ksPDisplace + IPoint3DParamDisplace, см. B3_REPOSITION_ROUTE); разделение и отсечение — перенос ТРЁХ ТОЧЕК СОБСТВЕННОЙ опоры (CutObjects / CutObject) и ICut.Direction; булева — IBoolean.BooleanType вместе с Update(). Запрос правки обязан нести ВСЕ параметры режима: иначе «изменилось ровно запрошенное» неотличимо от «изменилось ещё и это». Подставить прочитанное вместо запрошенного теперь можно у переноса и поворота — вектор, направление оси и угол читаются, — но подстановка НЕ отменяет требования полноты запроса. Единственное исключение остаётся: точка оси поворота не читается и не публикуется (см. границу чтения), поэтому запрос обязан нести её сам. Накопление смещения запрещено и проверяется: правка, применённая не к исходным входам признака, отвергается кодом NO_GEOMETRY_CHANGE с фактическим габаритом (B3M.09.negative_tests, B3M.10.negative_tests).
  - СОСТАВ ЧАСТЕЙ РАЗДЕЛЕНИЯ СВЕРЯЕТСЯ КАК МУЛЬТИМНОЖЕСТВО, НЕЗАВИСИМО ОТ ОЖИДАНИЯ. Части берутся из изменения состава тел (Touched), а не из глобального списка объёмов документа; посторонние тела проверяются отдельно (foreign_bodies_unchanged). Шесть контролей: две равные части; отсутствующая часть (кратность); лишняя часть; постороннее тело с объёмом, РАВНЫМ ошибочно ожидаемой части; перестановка; совпавшая СУММА при неверном разбиении. РАЗЛИЧАЮЩИЙ — «постороннее с объёмом части» (B3.22b): прежняя редакция закрыла бы им объявление. ЧЕСТНО: B3.22d (отсутствующая часть) — ПОКРЫТИЕ, а не различающий контроль, прежняя редакция отказала бы и на нём; строка названа, чтобы её не выдавали за различающую. ГРАНИЦА: состав сверяется по мультимножеству ОБЪЁМОВ с допуском; совпадение объёмов при РАЗНОЙ форме частей не различается.
- `SM-23.mirror_array.selected_operations`:
  - SaveInitialObjects НЕ действует: справка imirrorpattern_saveinitialobjects.html говорит «Свойство работает только для o3d_mirrorAllOperation» и «у других операций зеркального копирования возможность скрыть экземпляры отсутствует». Измерено: записано false — прочитано из модели true, объём 78 429,20367320509 в обеих половинах. Требование «половины различаются на операции 48» снято как противоречащее справке, а не отложено.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.refs.planes` — плоскость зеркала: решение о знаке нормали (нормаль YOZ направлена в −X) обязано быть записано В КОНТРАКТ, а не спрятано в ResolvePlaneEntity. Заявленное действие этой строки не опирается на закрытие `dep.refs.planes`; зависимость остаётся открытой и названа здесь по имени.
  - ОТКРЫТАЯ ЗАВИСИМОСТЬ НАЗВАНА (§12), а не умолчана: строка закрыта на НЕПОКРЫТОЙ зависимости `dep.bodies.multibody` — «тело №0» не является универсальной целью: ΔV обязан измеряться ПО КАЖДОМУ ТЕЛУ, а не только по суммарному объёму документа. Заявленное действие этой строки не опирается на закрытие `dep.bodies.multibody`; зависимость остаётся открытой и названа здесь по имени.
- `AUX-IMAGE.raster_export`:
  - ВНЕ ОБЯЗАТЕЛЬНОГО ОБЪЁМА ВЫПУСКА: строка не входит в знаменатель профиля (54 режима + 15 зависимостей) и готовность не меняет — решение заказчика 20.09.2026
  - вид УПРАВЛЯЕТСЯ параметром view документированным маршрутом (ksViewProjectionCollection → SetCurrent → refresh; измерено: смена проекции меняет снимок и НЕ помечает документ изменённым). ОРИЕНТАЦИЯ И ЗЕРКАЛЬНОСТЬ ГЕОМЕТРИИ СНИМКОМ ВСЁ РАВНО НЕ ПОДТВЕРЖДАЮТСЯ — картинка вспомогательный канал, а не приёмочное доказательство (правило различающей проверки). Пользовательская проекция (ksVPUser) и диметрия как отдельный выбор остаются вне опубликованного перечня
  - два взаимно исключающих режима измерены на ядре: непустое имя файла пишет файл и оставляет resultArrayBytes пустым, ПУСТОЕ — отдаёт System.Byte[] и файла не создаёт (шесть форм вызова, проба P2b)
  - перечень форматов ядро не проверяет (значение вне enum принимается и даёт другой формат: 99 → BMP) и путь не проверяет (создаёт отсутствующий каталог, а имя с недопустимым символом принимает молча, уводя байты в поток NTFS) — и то и другое отсекает сервер ДО COM
  - габарит сверх 1600 пикселей по большей стороне и ответ сверх 2 МиБ base64 отвергаются именованно, а не ужимаются: ужатие нашим маршрутом не документировано
  - форматы, названные справкой и схемой не публикуемые: GIF, TGA, PCX, EMF; WMF справка объявляет неподдерживаемым («файл запишется в EMF») — WMF не публикуется намеренно
  - приёмка image-блоков КЛИЕНТОМ (propagation коннектором WorkBuddy) — часть клиентской приёмки и этим нарядом не исполняется; штатный фолбэк — save_path и чтение файла средствами клиента
- `ASM-01.document.create_open`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `ASM-02.component.insert`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `ASM-03.structure.read`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `ASM-04.placement.set_read`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
  - Отказ по адресу компонента решает ТОЛЬКО файл-источник; имя компонента и матрица размещения — примечания (решение 05.10.2026, регрессия п. 1). Раскладка IPart7.GetSummMatrix НЕ измерена — гипотеза, не основание отказа (п. 2). Строка ASM.04.repeat_after_mutation — живая проверка второй мутации по той же ссылке, требует прогона на бинарях поставки.
- `ASM-05.component.replace`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `ASM-06.links.check`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `ASM-07.save_reopen`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `dep.assembly.document_lifecycle`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `dep.assembly.source_file`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `dep.assembly.component_address`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `dep.assembly.revisions`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `dep.assembly.idempotency`:
  - Живой прогон 04.10.2026 (группа ASM, 52 строки, 0 отказов) на бинарях Debug; приёмка на бинарях ПОСТАВКИ — отдельный шаг.
  - Адрес компонента — индекс в плоском ksDocument3D.PartCollection(true), НАЙДЕННЫЙ сопоставлением записи с экземпляром по полному пути файла и размещению (docs/decisions/assembly.md#identity-address): порядок перечислений не предполагается, а запись без однозначного сопоставления адреса не получает.
  - Сверено только начало координат: различающий контроль по осям (поворот) не ставился.
- `MATE-01.mate.create`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `MATE-02.mate.read`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `MATE-03.mate.param_edit`:
  - живой прогон 05.10.2026, группа MATE: 34 строки, 0 отказов (бинари поставки publish-mates-20261005)
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `MATE-04.mate.fixed`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `MATE-05.mate.delete`:
  - живой прогон 05.10.2026, группа MATE: 34 строки, 0 отказов (бинари поставки publish-mates-20261005)
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `MATE-06.mate.placement_effect`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `MATE-07.mate.create_transmission`:
  - Живой прогон 19.10.2026: группа --mech-mates-only на Release-сборке 2a041e0 - 13 строк, PASS 38 / FAIL 0; зачётный --all на 7a0dc15 - группа mech_mates PASS 15 / FAIL 0, всего PASS 1708 / NAMED 6 / FAIL 0, дерево чистое.
  - Кинематика НЕ заявляется: поворот ведущего маршрутом размещения ведомый не двигает (0 град / 0 мм), а маршрут IComponentPositioner7 отказал и на компоненте без сопряжений, в том числе в видимом документе.
  - Объект сопряжения - ГРАНЬ: с конструктивными осями в BaseObject1/2 и RotationAxis1/2 то же сопряжение читается Valid=FALSE.
  - Удаление передачи - вторая документированная дорога ksDocument3D.DeleteObject (наряд DEBT_MATE_DELETE_ROUTE_0_14, проба --mate-delete): RemoveMateConstraint на передачи отвечает FALSE и оставляет её в модели, DeleteObject того же объекта сопряжения удаляет её (счёт 2 -> 1, прочее сопряжение и компоненты целы, после сохранения и переоткрытия не возвращается). Строки MM.08.delete и MM.08.delete_reopen; техдолг 53 закрыт.
  - Правка существующей передачи поддержана нарядом MATE_TRANSMISSION_EDIT: kompas_set_mate_parameter принимает scale1/scale2 (парой) и direction1/direction2, успех - сравнение перечитанных чисел, поля чужой группы отвергаются INVALID_ARGUMENT с именем поля (MM.11).
  - Вторая передача на той же паре компонентов не создаётся: Update()=False, Valid=False, отказ VERIFICATION_FAILED.
- `MATE-07.mate.create_transmission.rotation_rotation`:
  - Живой прогон 19.10.2026: группа --mech-mates-only на Release-сборке 2a041e0 - 13 строк, PASS 38 / FAIL 0; зачётный --all на 7a0dc15 - группа mech_mates PASS 15 / FAIL 0, всего PASS 1708 / NAMED 6 / FAIL 0, дерево чистое.
  - Кинематика НЕ заявляется: поворот ведущего маршрутом размещения ведомый не двигает (0 град / 0 мм), а маршрут IComponentPositioner7 отказал и на компоненте без сопряжений, в том числе в видимом документе.
  - Объект сопряжения - ГРАНЬ: с конструктивными осями в BaseObject1/2 и RotationAxis1/2 то же сопряжение читается Valid=FALSE.
  - Удаление передачи - вторая документированная дорога ksDocument3D.DeleteObject (наряд DEBT_MATE_DELETE_ROUTE_0_14, проба --mate-delete): RemoveMateConstraint на передачи отвечает FALSE и оставляет её в модели, DeleteObject того же объекта сопряжения удаляет её (счёт 2 -> 1, прочее сопряжение и компоненты целы, после сохранения и переоткрытия не возвращается). Строки MM.08.delete и MM.08.delete_reopen; техдолг 53 закрыт.
  - Правка существующей передачи поддержана нарядом MATE_TRANSMISSION_EDIT: kompas_set_mate_parameter принимает scale1/scale2 (парой) и direction1/direction2, успех - сравнение перечитанных чисел, поля чужой группы отвергаются INVALID_ARGUMENT с именем поля (MM.11).
  - Вторая передача на той же паре компонентов не создаётся: Update()=False, Valid=False, отказ VERIFICATION_FAILED.
- `dep.mate.object_address`:
  - живой прогон 05.10.2026, группа MATE: 34 строки, 0 отказов (бинари поставки publish-mates-20261005)
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `dep.mate.component_insert`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `dep.mate.revisions`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `dep.mate.idempotency`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `dep.mate.save_reopen`:
  - живой прогон 05.10.2026, группа MATE (scripts/mcp-smoke.py --mate-only): 32 строки, 0 отказов
  - Приёмка на бинарях поставки ВЫПОЛНЕНА: `publish-mates-20261005` — Host.dll `5ba127bb…`, Worker.dll `6fecb3fe…`, Api5Adapter.dll `157c9dbb…`; группа MATE снята ИМЕННО на них. `client_acceptance` — шаг заказчика и остаётся `not_run`: отсутствие проверки не PASS.
  - Ссылки на сопряжения живут в реестре сеанса и обесцениваются при подъёме ревизии: перечитывать перед каждой мутацией (проверено отрицательными контролями).
- `DRW-01.views.create_standard`:
  - Живой прогон НЕ выполнялся: код собран, но группа DRW в scripts/mcp-smoke.py ещё не написана. Уровень строки mcp_implemented — маршрут написан, подтверждения приёмкой нет.
  - Приёмка на бинарях поставки — отдельный шаг: до неё строка НЕ закрывается и обязательные действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-02.views.list`:
  - Живой прогон НЕ выполнялся: код собран, но группа DRW в scripts/mcp-smoke.py ещё не написана. Уровень строки mcp_implemented — маршрут написан, подтверждения приёмкой нет.
  - Приёмка на бинарях поставки — отдельный шаг: до неё строка НЕ закрывается и обязательные действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-03.dimension.add`:
  - АССОЦИАТИВНОСТЬ РАЗМЕРА К ГЕОМЕТРИИ ВИДА НЕ ПОДТВЕРЖДЕНА: маршрут BaseObject документирован, но получения опорного объекта ИЗ вида живьём не измерено. Размеры ставятся ПО ТОЧКАМ в координатах вида; изменение геометрии может не перетащить размер.
  - Живой прогон: номиналы размеров перечитаны и сверены с эталонами тестовой геометрии (линейный 80.0 мм, радиальный/диаметральный 12.5 мм) с допуском 0.01 мм; три типа подтверждены отдельными строками приёмки.
  - ЗНАЧЕНИЕ ЛИНЕЙНОГО РАЗМЕРА при чтении перечня считается по координатам точек (X1/Y1/X2/Y2), потому что справка не публикует готовое номинальное значение линейного размера; у радиального и диаметрального читается свойство Radius.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-04.title_block.set`:
  - Живой прогон НЕ выполнялся: код собран, но группа DRW в scripts/mcp-smoke.py ещё не написана. Уровень строки mcp_implemented — маршрут написан, подтверждения приёмкой нет.
  - Приёмка на бинарях поставки — отдельный шаг: до неё строка НЕ закрывается и обязательные действия остаются not_started.
  - ИДЕНТИФИКАТОРЫ ЯЧЕК ШТАМПА В СПРАВКЕ НЕ ПЕРЕЧИСЛЕНЫ: Id задаёт вызывающий, сервер перечитывает записанное и называет расхождение в unverified_aspects.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-05.export`:
  - Живой прогон НЕ выполнялся: код собран, но группа DRW в scripts/mcp-smoke.py ещё не написана. Уровень строки mcp_implemented — маршрут написан, подтверждения приёмкой нет.
  - Приёмка на бинарях поставки — отдельный шаг: до неё строка НЕ закрывается и обязательные действия остаются not_started.
  - Опубликованы только dxf и dwg (FORMAT_DXF=1, FORMAT_DWG=2); PDF справкой SDK 24 как маршрут не документирован и отвергается FORMAT_UNAVAILABLE до COM.
  - Успех Convert не является доказательством: подтверждение — существование файла, ненулевой размер и сигнатура формата.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `dep.drawing.document_lifecycle`:
  - Зависимость блока чертежей; живого прогона нет — действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `dep.drawing.source_file`:
  - Зависимость блока чертежей; живого прогона нет — действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `dep.drawing.view_address`:
  - Зависимость блока чертежей; живого прогона нет — действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `dep.drawing.revisions`:
  - Зависимость блока чертежей; живого прогона нет — действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `dep.drawing.idempotency`:
  - Зависимость блока чертежей; живого прогона нет — действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `dep.drawing.export_file`:
  - Зависимость блока чертежей; живого прогона нет — действия остаются not_started.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-06.technical_demand`:
  - Живой прогон НЕ выполнялся: код собран, но группа DRW в scripts/mcp-smoke.py ещё не написана. Уровень строки mcp_implemented — маршрут написан, подтверждения приёмкой нет.
  - Приёмка на бинарях поставки — отдельный шаг: до неё строка НЕ закрывается и обязательные действия остаются not_started.
  - Размещение блока на листе (AutoPlacement, BlocksGabarits) сервером не задаётся и не проверяется — названо в unverified_aspects.
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-03.dimension.add.linear`:
  - Живой прогон подтвердил перечитывание номинала и сверку с эталоном тестовой геометрии с допуском 0.01 мм (DRW-03.dimension.add.create.linear).
  - АССОЦИАТИВНОСТЬ РАЗМЕРА К ГЕОМЕТРИИ ВИДА НЕ ПОДТВЕРЖДЕНА (см. DRW-03.dimension.add).
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-03.dimension.add.radial`:
  - Живой прогон подтвердил перечитывание номинала и сверку с эталоном тестовой геометрии с допуском 0.01 мм (DRW-03.dimension.add.create.radial).
  - АССОЦИАТИВНОСТЬ РАЗМЕРА К ГЕОМЕТРИИ ВИДА НЕ ПОДТВЕРЖДЕНА (см. DRW-03.dimension.add).
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `DRW-03.dimension.add.diametral`:
  - Живой прогон подтвердил перечитывание номинала и сверку с эталоном тестовой геометрии с допуском 0.01 мм (DRW-03.dimension.add.create.diametral).
  - АССОЦИАТИВНОСТЬ РАЗМЕРА К ГЕОМЕТРИИ ВИДА НЕ ПОДТВЕРЖДЕНА (см. DRW-03.dimension.add).
  - Недоказанное закрытие снято 06.10.2026 по R5 повторного ревью: живого прогона группы DRW НЕ было (профиль держал mcp_implemented), ссылка на доказательство была битой. Действия опущены verified → implemented; закрытие вернётся после исправленной группы DRW и хранения её доказательств. Прежние ответы API не переписаны.
- `VM-01.variables.read`:
  - Область — ВНЕШНИЕ переменные верхнего компонента, а не редактор всех параметров модели; поле scope отвечает external/top_part.
  - Живой прогон группы VM выполнен на бинарях поставки: строка VM-01.variables.read.discover PASS и требует ДЕЙСТВИТЕЛЬНО прочитанных значений и выражений ОБЕИХ переменных описания (depth=10, full_depth=20 при выражении depth*2), а не наличия ключей с null.
  - Пустая коллекция — допустимое состояние и названа полем collection_empty; недоступная коллекция пустым списком не притворяется.
- `VM-02.variable.set_value`:
  - Размерность значения — собственная размерность переменной; сервер её не переводит.
  - Запись value для переменной, чьё выражение СЧИТАЕТ значение (формула или ссылка), ОТКЛОНЯЕТСЯ до COM с возвратом текущего выражения. Постоянное выражение-число — не формула, а само значение, поэтому такая переменная запись принимает (ИЗМЕРЕНО: ядро обновляет её выражение до записанного числа).
  - ksPart.RebuildModel документирован как передающий внешние переменные в модель, но ИЗМЕРЕНО, что геометрию он не двигает и после перестройки документа возвращает прежнюю глубину. Возврат перестройки — исход вызова, а не подтверждение результата: подтверждают перечитанное значение и независимое измерение (строка VM-02.variable.set_value.rebuild: объём 80000 → 160000 мм³).
- `VM-03.variable.set_expression`:
  - Утверждение «выражение применено» требует НЕ только совпадения строки выражения, но и совпадения зависимой величины с ЗАРАНЕЕ записанной формулой: строка VM-03.variable.set_expression.rebuild сверяет 20*2=40 и 10*2=20, а не «величина как-нибудь изменилась».
  - Справка не публикует перечень допустимых имён и функций выражения: недопустимое выражение даёт отказ ядра, который передаётся вызывающему.
  - Сервер НЕ исправляет выражение за клиента и НЕ исполняет строку как код.
- `VM-04.material.read`:
  - ЕДИНИЦА ПЛОТНОСТИ ЗАКРЫТА ДОКУМЕНТОМ: маршрут МЦХ API5 задаёт единицу возвращаемых данных АРГУМЕНТОМ вызова, поэтому r при ST_MIX_M|ST_MIX_KG — кг/м³. Живое измерение прибора --vm-density-mci подтвердило это на двух плотностях: 7850/8500 читаются ровно, отношение M|KG к MM|KG равно 1e9, значение переживает save→close→reopen.
  - Старый ksPart.GetDensity() остаётся ДИАГНОСТИКОЙ: его страница называет г/куб.мм, ядро отдаёт значение, согласованное с г/куб.см; это поле НЕ публикуется как плотность. Нулевая или нечисловая r, а также деталь без тела дают НАЗВАННЫЙ отказ, а не измеренную нулевую плотность; плотность из справочника сервера не подставляется.
  - Имя и плотность читаются РАЗДЕЛЬНО: успешное чтение имени не означает успешного чтения плотности.
- `VM-05.material.write`:
  - ПОДТВЕРЖДЕНЫ ИМЯ материала и ФИЗИЧЕСКАЯ плотность: плотность перечитывается тем же документированным маршрутом МЦХ, который отдаёт кг/м³ — ту же единицу, что запрошена, поэтому сравнение одноимённое в допуске DensityUnits.ReadBackToleranceKgPerM3. Несовпавшая или непрочитанная плотность подтверждения НЕ даёт.
  - Ноль или нечисловая r от маршрута чтения — НАЗВАННЫЙ отказ, а не измеренная нулевая плотность: полем плотности он не подменяется, и плотность из справочника сервера не подставляется.
  - Деталь из библиотеки моделей и стандартный элемент — документированный запрет SetMaterial; отдельной проверки этого класса в блоке нет, запрет назван в описании инструмента.
- `VM-06.mass.computed_via_measure`:
  - Это СКВОЗНАЯ проверка УЖЕ принятого инструмента kompas_measure, а не режим профиля VM и не заявление о родном GetMass: собственного родного маршрута массы блок не объявляет. Поэтому строка не входит в знаменатель режимов профиля (см. scenarios SCN-VM-MASS).
  - ЦЕПОЧКА «плотность модели → масса» ВЫПОЛНЕНА: плотность читается из МОДЕЛИ ответом kompas_get_material (поле density_kg_per_m3, документированный маршрут МЦХ) и передаётся в measure, а объём даёт независимое измерение. Значение не подставляется обратно в ту же формулу.
  - Совпадение массы с эталоном подтверждает согласованность арифметики measure и геометрии, но НЕ доказывает, что ядро считает массу так же: родного маршрута массы сервер не объявляет.
- `dep.vm.part_addressing`:
  - Маршрут справки действует на верхний компонент ДЕТАЛИ: на чертёж и на сборку он не распространяется, и неверный вид документа даёт именованный отказ до COM.
  - Сборка отвергается по имени: в сборке маршрут относится к вставленным деталям и в объём блока не входит.
- `dep.vm.revisions`:
  - ЧТЕНИЕ ревизию не меняет и не требует expected_revision; ЗАПИСИ поднимают её через общий механизм.
- `dep.vm.idempotency`:
  - Оба записи (переменная и материал) идут через ОБЩИЙ механизм мутаций, ревизий и журнала: второго механизма блок не заводит.
- `dep.vm.save_reopen`:
  - Значения читаются из НОВОГО документа ДО всякой повторной записи: иначе перечитывание подтвердило бы собственную запись, а не сохранность.
- `dep.vm.units`:
  - ИЗМЕРЕНО прибором --vm-density-mci на двух плотностях: единицу r задаёт аргумент bitVector. При ST_MIX_M|ST_MIX_KG r = 7850/8500 кг/м³, при ST_MIX_MM|ST_MIX_KG r = 7.85e-6/8.5e-6 кг/мм³, отношение 1e9 — то есть переводной множитель МЕЖДУ заданными единицами, а не 1000 «по опыту».
  - Собственная переинтерпретация единицы не выдаётся за подтверждённую: сервер ничего не пересчитывает, единица приходит из аргумента вызова. Старый getter (ksPart.GetDensity) остаётся диагностикой с единицей СТРАНИЦЫ g/mm3.
  - Разные единицы у SetMaterial (г/куб.см) и страницы GetDensity (г/куб.мм) противоречием справки НЕ являются; расхождение в опыте между страницей GetDensity и наблюдаемым результатом названо и не сглаживается.
  - Прежнее решение (перевод чтения ×1000, единица g/cm3) ОТМЕНЕНО как противоречащее справке; исторический замер 7.85/7.856 сохранён и не переписан.
- `dep.sketches.enumeration`:
  - перечисляются ЭСКИЗЫ детали; операции дерева (тип 110) перечисляет kompas_list_features, и это разные наборы
  - порядковый номер в коллекции — ПОЗИЦИЯ, а не адрес: перестроение её сдвигает, и она таковой не объявляется
- `INT-01.pairs.volumetric`:
  - Живой прогон группы INT и приёмка на бинарях поставки — отдельные шаги; до них строка открыта.
  - Маршрут зазора опирается на типизированный двойник IPart7.Measurement3D (поставленная Interop.KompasAPI7.dll этого члена не объявляет, docs/04 §4.52); раскладка двойника сверена с установленной библиотекой типов строкой INT.13.twin_layout.
  - Единица Lmin и точек справкой не названа: она ИЗМЕРЕНА строкой INT.04.unit против аналитики в миллиметрах на трёх конфигурациях и названа измеренной в units_basis.
  - Зазор требует КОМПАС v23 и новее: справка объявляет IPart7.Measurement3D начиная с этой версии. Ниже порога и при непрочитанной версии — CAPABILITY_UNAVAILABLE с названной версией и порогом, до вызова двойника. Живой отрицательный случай недоступен: КОМПАС ниже v23 на машине нет, порог держится модульным тестом разбора строки версии.
- `INT-02.pairs.tangent`:
  - Живой прогон группы INT и приёмка на бинарях поставки — отдельные шаги; до них строка открыта.
  - Маршрут зазора опирается на типизированный двойник IPart7.Measurement3D (поставленная Interop.KompasAPI7.dll этого члена не объявляет, docs/04 §4.52); раскладка двойника сверена с установленной библиотекой типов строкой INT.13.twin_layout.
  - Единица Lmin и точек справкой не названа: она ИЗМЕРЕНА строкой INT.04.unit против аналитики в миллиметрах на трёх конфигурациях и названа измеренной в units_basis.
  - Зазор требует КОМПАС v23 и новее: справка объявляет IPart7.Measurement3D начиная с этой версии. Ниже порога и при непрочитанной версии — CAPABILITY_UNAVAILABLE с названной версией и порогом, до вызова двойника. Живой отрицательный случай недоступен: КОМПАС ниже v23 на машине нет, порог держится модульным тестом разбора строки версии.
- `INT-03.pairs.faces`:
  - Живой прогон группы INT и приёмка на бинарях поставки — отдельные шаги; до них строка открыта.
  - Маршрут зазора опирается на типизированный двойник IPart7.Measurement3D (поставленная Interop.KompasAPI7.dll этого члена не объявляет, docs/04 §4.52); раскладка двойника сверена с установленной библиотекой типов строкой INT.13.twin_layout.
  - Единица Lmin и точек справкой не названа: она ИЗМЕРЕНА строкой INT.04.unit против аналитики в миллиметрах на трёх конфигурациях и названа измеренной в units_basis.
  - Зазор требует КОМПАС v23 и новее: справка объявляет IPart7.Measurement3D начиная с этой версии. Ниже порога и при непрочитанной версии — CAPABILITY_UNAVAILABLE с названной версией и порогом, до вызова двойника. Живой отрицательный случай недоступен: КОМПАС ниже v23 на машине нет, порог держится модульным тестом разбора строки версии.
- `INT-04.gap.min_distance`:
  - Живой прогон группы INT и приёмка на бинарях поставки — отдельные шаги; до них строка открыта.
  - Маршрут зазора опирается на типизированный двойник IPart7.Measurement3D (поставленная Interop.KompasAPI7.dll этого члена не объявляет, docs/04 §4.52); раскладка двойника сверена с установленной библиотекой типов строкой INT.13.twin_layout.
  - Единица Lmin и точек справкой не названа: она ИЗМЕРЕНА строкой INT.04.unit против аналитики в миллиметрах на трёх конфигурациях и названа измеренной в units_basis.
  - Зазор требует КОМПАС v23 и новее: справка объявляет IPart7.Measurement3D начиная с этой версии. Ниже порога и при непрочитанной версии — CAPABILITY_UNAVAILABLE с названной версией и порогом, до вызова двойника. Живой отрицательный случай недоступен: КОМПАС ниже v23 на машине нет, порог держится модульным тестом разбора строки версии.
- `dep.interference.component_address`:
  - Зависимость подтверждается строками группы INT; до живого прогона она открыта.
- `dep.interference.face_address`:
  - Зависимость подтверждается строками группы INT; до живого прогона она открыта.
- `dep.interference.api7_measurer`:
  - Зависимость подтверждается строками группы INT; до живого прогона она открыта.
- `dep.interference.distance_unit`:
  - Зависимость подтверждается строками группы INT; до живого прогона она открыта.
- `dep.interference.read_only`:
  - Зависимость подтверждается строками группы INT; до живого прогона она открыта.
- `SKB-01.limits`:
  - Пределы измерены на этой машине и этой сборке; на другой машине их числа могут быть иными, и это названо в описании поля как предел схемы MCP, а не ядра.
- `SKB-02.polyline_native`:
  - Нативная ломаная стоит около двух вызовов COM на вершину (блок параметров плюс элемент массива) — измеренный расход, из-за которого её предел ниже предела по числу примитивов.
- `SKB-03.spline`:
  - Площадь профиля со сплайном на стороне сервера НЕ считается: собственной аппроксимации кривой сервер не делает, и это названо в unverified_aspects, а не выдано за проверку.
  - Поле on_poles не объявлено: у маршрута ksBezier нет признака «по полюсам», а кривая всегда проходит через заданные вершины.
  - Поле degree не объявлено: у ksBezier нет порядка; порядок принадлежит маршруту ksNurbs, который отвергнут по измерению.
- `dep.sketch_bulk.limits_source`:
  - Зависимость подтверждается строками группы SB.
- `dep.sketch_bulk.entity_read_back`:
  - Поля points_count и closed у прочих видов — null: непрочитанное не выдаётся за ноль.
- `dep.sketch_bulk.profile_area_rule`:
  - Сплайн не разбирается на отрезки и дуги: собственной аппроксимации сервер не делает.
- `VB-01.variable.create`:
  - Пустое выражение не поддерживается ядром; при отсутствии expression ставится константа, равная значению (ИЗМЕРЕНО).
  - Ответ строится перечитыванием, а не эхом запроса; «создана, но не внешняя» и «создана, но нет в коллекции» — названные отказы с последствиями.
  - Удаление и переименование переменных вне объёма блока.
- `VB-02.feature_parameters.list`:
  - Область — переменные-параметры ОДНОГО признака, а не редактор всех параметров модели.
  - Непрочитанное поле остаётся null с причиной, а не нулём или пустой строкой.
  - Признак без переменных — пустой список с основанием, а не отказ; устаревшая ссылка — STALE_REFERENCE.
- `VB-03.parameter.bind`:
  - Ссылка на несуществующую переменную — ошибка выражения: отказ или явное неподтверждение, конкретное недокументированное поведение ядра не требуется.
  - Измеряется СУММАРНЫЙ объём всех тел модели; объём отдельного тела здесь не измеряется и назван в unverified_aspects.
  - Несовпадение expected_volume_mm3 — непройденная проверка и предупреждение, а не отказ (правило заявленного ожидания).
- `VB-04.parameter.unbind`:
  - Снятие привязки не удаляет переменную: переменная остаётся, меняется только выражение параметра.
  - Пустое выражение отвергается до COM; константа задаётся строкой.
- `dep.vb.parameter_address`:
  - Слабое место эталона, которое блок исправляет: эталонный прибор искал параметр глубины по ЧИСЛОВОМУ значению. Для продукта это недопустимо — два параметра с равным значением неразличимы, поэтому адрес — имя и примечание параметра.
- `dep.vb.units`:
  - Сервер размерность не выводит из имени и не переводит: значение — число в собственной размерности переменной.
- `dep.vb.rebuild_document`:
  - ИЗМЕРЕНО: ksPart.RebuildModel, чья страница обещает передать внешние переменные в модель, геометрию НЕ двигает и после перестройки документа возвращает прежнюю глубину; перестраивает именно RebuildDocument.
- `dep.vb.read_only_list`:
  - Отсутствие доступной коллекции параметров — названный отказ (CAPABILITY_UNAVAILABLE), а не пустой список: два состояния различимы в ответе.
- `dep.vb.idempotency`:
  - Проверяется на обоих мутирующих инструментах: повтор payload, конфликт аргументов и устаревшая ревизия.
- `EI-01.stl.export`:
  - Возврат конвертера true не считается доказательством файла: подтверждение — файл на диске и число треугольников ИЗ ФАЙЛА.
  - Число треугольников двоичного STL читается как (размер − 84) / 50 (заголовок 80 байт плюс 4 байта счётчика); для текстового — подсчётом строк facet normal.
  - Документ — деталь; сборка и чертёж дают WRONG_DOCUMENT_KIND.
- `EI-02.stl.tessellation`:
  - Габарит триангуляции сверяется с габаритом ТЕЛА (режим «только тела»), а не с габаритом всего документа.
  - СНЯТО ИЗ ПРОВЕРКИ (измерено 10.10.2026): требование «два разных max_edge_length_mm дают РАЗНОЕ число треугольников» измерением НЕ подтверждено — число треугольников STL не зависит ни от length, ни от angle, ни от maxTeselationCellCount (0.0001..10 мм и ячейки 1..10000 дают одни и те же 120 треугольников на цилиндре r=20 h=50). Справка приписывает length/angle точность приближения, но формату STL её не приписывает, поэтому это был неподтверждённый вывод; по AGENTS.md ошибочное требование удалено из проверки, а фактический ответ API назван строкой EI.04b.
- `EI-03.inertia.central`:
  - Непрочитанное свойство — null с причиной в inertia.notes, а не ноль.
  - Интерфейс МЦХ не вернулся — отказ INERTIA_NOT_AVAILABLE, а не блок нулей.
  - Применимость к телу от булевой операции и после кругового массива измеряется строкой EI.13.
- `EI-04.inertia.principal`:
  - Справка называет главные моменты и направления осей применимыми «только для трехмерных объектов».
  - Направление оси, которое не прочиталось, остаётся null, а не выдуманным вектором (0,0,0).
- `EI-05.inertia.units`:
  - Единица — аргумент вызова, а не константа кода; ответ называет применённую единицу полем units.
  - Одно и то же имя Jx означает разные величины в центральной и главной центральной системах, поэтому system обязателен.
- `dep.ei.path_policy`:
  - Политика путей — свойство Host, а не ядра: измерено, что ядро путь не проверяет.
- `dep.ei.triangle_count_from_file`:
  - Точный размер текстового STL зависит от форматирования: сверяется число треугольников, а не размер.
- `dep.ei.units_system`:
  - Единица — аргумент вызова: константа кода её не задаёт.
- `dep.ei.read_only_measure`:
  - Чтение МЦХ модель не меняет; проверяется строками EI.12.
- `dep.ei.idempotency`:
  - STL пишет файл, а не модель: ревизия модели не двигается, проверяется только запрошенная.
- `SKC-01.geometric_types`:
  - Ядро ДВИГАЕТ геометрию при наложении геометрического ограничения, и это публикуется: измерено, что ksCHorizontal на отрезке 25 мм под 30° доворачивает его до угла 0 вокруг СЕРЕДИНЫ отрезка, а не вокруг начала. Ожидание §11.2 наряда (конец уходит в (25,0), дельта по Y 12.5) измерением опровергнуто: измеренная дельта −6.25.
  - Типы «точка на кривой» (2) и «точка на середине кривой» (20) принимают ОБЪЕКТОМ точку, а не кривую: на отрезке ядро отвечает Create=False. Это измеренное предусловие постановки, а не отказ маршрута.
- `SKC-02.dimension_types`:
  - ИЗМЕРЕНО через поставку: управляющий размер на отрезке даёт длину 40 → 50 при значении 50, и 50 читается после save → close → reopen.
  - ИЗМЕРЕНО: цепочка переменной ДЕТАЛИ работает целиком — kompas_create_variable L=50 → kompas_list_feature_parameters на ПРИЗНАКЕ ЭСКИЗА видит переменную размера (['v8','v9']) → kompas_bind_parameter v9 → 'L' → kompas_set_variable L=60 + перестроение → длина 60 → после переоткрытия 60.
  - ПОДТВЕРЖДЕНИЕ ПО ТРЁМ ФАКТАМ, а не по общей паре: точки размера на концах отрезка, значение перечитано равным запрошенному, длина отрезка равна значению. Общая пара Create()==true && Valid!=false для прочих типов НЕ ослаблена: ассоциация читается как две ksCMergePoints (Valid=true), тогда как запись ksCAssociation несёт Valid=false.
  - Граница, названная числом: на ОТРЕЗКЕ (а не на объекте-размере) ksCFixedDim отвергается GEOMETRY_FAILED.
  - ИЗМЕРЕНО 11.10.2026 (доводка): диаметральный размер на окружности R10 со значением 30 даёт радиус 10 → 15; радиальный на дуге R10 со значением 15 — радиус 10 → 15; угловой на двух отрезках под 30° со значением 45 — угол 30 → 44.999999999797. Все три переживают save → close → reopen, и смена переменной ДЕТАЛИ двигает геометрию дальше (D 30 → 40, R 15 → 20, A 45 → 60).
  - РАЗЛИЧАЮЩИЙ КОНТРОЛЬ на всех трёх видах: значение, РАВНОЕ уже измеренной геометрии, её НЕ двигает — движение принадлежит ЗНАЧЕНИЮ, а не факту создания размера.
  - СВЯЗЫВАНИЕ У ВИДОВ РАЗНОЕ, и это измерено: у линейного вида значение двигает геометрию только через ksCAssociation, у трёх новых запрошенная ksCAssociation отвечает Create=false, а запись её в списке объекта-размера при этом есть — связывает размер ОПОРНЫЙ объект, названный справкой.
  - СЦЕНАРИЙ КЛИЕНТА измерен независимо от размера: диаметр отверстия через переменную детали двигает объём выдавленного тела по аналитике π·D²/4·h — 3141.59 при R10, 7068.58 при Ø30, 12566.37 при Ø40.
  - НАЗВАННОЕ РАСХОЖДЕНИЕ СПРАВКИ: iradialdimension.html обещает у радиального размера NominalValue-диаметр, измерено — РАДИУС. Диаметральный вид принят по справке, радиальный по измерению.
  - НАЗВАННОЕ СУЖЕНИЕ: справка допускает у диаметрального размера и окружность, и дугу; реализована ОКРУЖНОСТЬ.
- `SKC-03.read`:
  - Список ограничений читается ТОЛЬКО ВНУТРИ сеанса редактирования: вне его тот же IDrawingObject1 отвечает Constraints → null без исключения. Это измеренная ловушка прибора, и она названа в описании инструмента.
  - При ОДНОЙ записи справка обещает VARIANT VT_DISPATCH, а не массив: одиночная запись разворачивается, а не объявляется «не массивом».
- `SKC-04.delete`:
  - На ПУСТОМ списке DeleteConstraints() отвечает False: это ответ про пустой список, а не про метод, и зачитывать его как свойство удаления нельзя. Поэтому строка измеряет метод на непустом списке.
- `SKC-05.state_read`:
  - ИЗМЕРЕНО через поставку: контур из 4 отрезков БЕЗ выдавливания (4 совпадения угловых точек с указанием точки на объекте, 2 горизонтали, 2 вертикали, 2 фиксированные длины, закрепление угла) даёт состояние 1, и 1 читается ПОСЛЕ save → close → reopen.
  - ПРЕЖНЯЯ ПОСТАНОВКА, названная рядом: контур С выдавливанием и отрезок с двумя закреплёнными концами давали 2 — она измерена пробой K (шаги K.12, K.12b, K.15) и не забыта.
  - ParametricMode документирован и присутствует в установленной kAPI7.tlb слотами 74/75; в поставленной обёртке его нет, поэтому продукт читает состояние без него — состояние 1 достигнуто и без вызова этого члена.
- `SKC-06.association_bisector`:
  - Необязательный режим: обязательный объём профиля не закрывает. ksCAssociation измерен как отказ без массива партнёров (ожидаемое предусловие), ksCBisector не измерялся.
- `dep.sketch_constraints.object_address`:
  - Адрес выдаёт перечисление и принимается обратно сопоставлением с тем же перечислением; индекс коллекции адресом НЕ объявляется, потому что перестроение его сдвигает.
- `dep.sketch_constraints.interop_presence`:
  - Отсутствие члена называется, а не обходится подстановкой соседнего: измерено сканером, что IParametrizationParam7, ParametrizeObjects, ParametricMode и SnapSettings в поставленной обёртке отсутствуют.
- `dep.sketch_constraints.type_vocabulary`:
  - Имена объявлены в одном месте (KompasMcp.Contracts.SketchConstraintTypes), числа разрешает адаптер из ksConstraintTypeEnum поставленной сборки констант; расхождение наборов называется поимённо в обе стороны.
- `dep.sketch_constraints.state_agreement`:
  - Число 2 у ksObjectConstraintsStateEnum означает «переопределён», а у ksConstraintsStateEnum — «недоопределён»: одно не выдаётся за другое.
- `dep.sketch_constraints.no_silent_rewrite`:
  - Измеренная дельта координат и угла публикуется в notes; сервер движение не отменяет, потому что отмена была бы второй, не запрошенной правкой.
- `ASM-08.component.delete`:
  - Живой прогон 12.10.2026 (группа ASM) на бинарях Debug; приёмка на бинарях ПОСТАВКИ - отдельный шаг.
  - Тождество владельца сопряжения решается ссылкой на RCW: пара «имя + файл» две вставки одного файла не различает (измерено пробой DC). Перекрёстная проверка ядром (ObjectConstraints) обязана сойтись, иначе вызов отказывает.
  - Два компонента с ОДНИМ источником и ОДНИМ размещением неразличимы: это НАЗВАНО отметкой addressed_instance_indistinguishable.
- `SM-02.material_toward`:
  - Живой прогон 12.10.2026 (группа MT) на бинарях Debug; приёмка на бинарях ПОСТАВКИ - отдельный шаг.
  - material_toward выражает ОДНУ сторону: symmetric и end_condition=through им не задаются и остаются за direction.
  - На неосевой (наклонной) опоре сторона выражается вектором, а не ±осью: material_toward отвергается INVALID_ARGUMENT с нормалью и углом в details, клиенту - direction. Знак нормали на косой опоре живым прогоном не измерялся (docs/04 §4.58).
  - Обратный перевод сверен с прямым правилом модульным круговым ходом (шесть сторон x три операции x шесть осевых нормалей) и живыми строками MT.01-MT.11.
- `IGES.export`:
  - Уровень syntax_checked: проверена структура файла (счётчики секций, число сущностей), но НЕ форма. Объём и габарит с исходником не сверяются - в IGES нет объёма, а импорт IGES нарядом не заказан.
  - Единицы из глобальной секции не выдаются: позиция поля 14 не подтверждена измерением, ответ несёт units_* = null с причиной units_not_read. Масштаб не угадывается.
  - Измерено на детали и на сборке с одним компонентом. Многокомпонентная сборка, чертёж и фрагмент этим маршрутом не проверялись; чертёж и фрагмент отвергаются по имени (WRONG_DOCUMENT_KIND).
- `STEP.import`:
  - Граница чистоты отказа: документ, который закрыть документированным маршрутом не удалось, продукт ОСТАВЛЯЕТ открытым и называет (partial_effects=true и details.documents_left_open), а не выдаёт за снятый. Проверено строкой STEP.import.negative_tests.
  - Инструмент заявляет уровень structure_checked и НЕ проверяет roundtrip: unverified_aspects несёт geometry_roundtrip_not_checked и units_conversion_not_checked. Совпадение объёма и габарита с исходником проверяет строка приёмки STEP.import.geometry_validation, а не сам инструмент.
  - Документ импорта — деталь; сборка и чертёж этим режимом не проверялись. desired_kind принимается схемой, но продукт его НЕ читает: обещанной описанием «проверки ожидания» нет (находка наряда IMPORT_STEP_CONTRACT_FIX, вне наряда).
- `DRW-08.sheet_format`:
  - Стороны листа в мм читаются у самого документа (ISheetFormat.FormatWidth/FormatHeight), а не считаются из формата: измерено, что A5 читается как 148.5, а не 148. У произвольного формата эти же поля — единственный источник сторон.
  - Кратность справка описывает как «кратность размеров листа стандартному формату», но допустимый верхний предел не публикует: вердикт даёт чтение листа после Update, а не проверка диапазона.
  - Основная надпись отдельным чтением не проверяется: справка не публикует её положение, поэтому перенос рамки подтверждается GetPlaceInsideFrames, а штамп следует за рамкой как часть листа — координаты штампа не заявляются.
  - Шаблон оформления и стандарт основной надписи не выбираются: маршрут меняет только формат листа.
  - Виды сервер не переставляет: вид, оказавшийся за рамкой нового листа, называется (view_outside_sheet) вместе с подсказкой наименьшего подходящего формата, а сдвигает его клиент.
- `DRW-07.section_view.create.stepped`:
  - Контур ступенчатого разреза сверен по выгрузке DXF на плите §0 с тремя отверстиями: кромки, толщина, перегибы 45/75, стенки Ø14/Ø24/Ø8/Ø10 и конус зенковки; после перестроения при толщине 40 контур сверен заново.
  - Не сверены форма стрелок и размыкание линии сечения - они остаются за снимком PNG.
- `DRW-07.section_view.create.simple`:
  - Контур простого разреза по DXF не сверялся: строка доказывает построение и перечитывание вида, а не геометрию контура.
- `DRW-07.section_view.read`:
  - Отказ на виде другого типа проверен строкой отрицательных проверок группы.
- `DRW-07.section_view.update`:
  - Буква обозначения не задаётся: ICutLine.Text документирован как доступный только для чтения, поэтому запрос буквы отвергается CAPABILITY_UNAVAILABLE.
- `DRW-07.section_view.delete`:
  - Удаление линии вместе с видом требует отдельного вызова: ядро их не связывает.
- `DRW-07.section_view.save_reopen`:
  - Контур после повторного открытия по DXF не сверялся — названо, а не выдано за проверку.
- `DRW-07.section_view.rebuild`:
  - Контур после перестроения сверен по выгрузке DXF при толщине 40: кромки на всю новую толщину, перегибы на месте, стенки трёх отверстий. Толщина прибора ведома переменной PlateT: без привязки параметра глубины к переменной изменение модели не меняет плиту.
- `DRW-07.section_view.geometry_validation`:
  - Контур сверен на плите 120 x 80 x 32 с тремя отверстиями §0: кромки, толщина, перегибы 45/75, стенки Ø14/Ø24/Ø8/Ø10 и конус зенковки. Не сверены форма стрелок и размыкание линии сечения - они остаются за снимком PNG.
- `DRW-07.section_view.negative_tests`:
  - Путь «откат после пустого результата» проверен чтением коллекций, а не падением ядра посреди построения. ИЗМЕРЕНО: разрез (Section = FALSE) показывает материал за секущей плоскостью, поэтому трасса мимо тела даёт не пустой вид, а построенный - этот путь отката таким сценарием не достигается.
- `SM-12.incline.mode_faces_group`:
  - Живой прогон 20.10.2026: группа --drafts-only на бинарях поставки artifacts/publish-sm12-20261020l - 15 строк, PASS 38 / FAIL 0; числа - в отчёте наряда.
  - Правка базовой линии, направляющего объекта и стороны уклона от базовой линии не поддержана: запрос такой правки - именованный отказ, а не молчаливое игнорирование поля.
  - Вид основания у семейства от базовой линии не читается: направляющий объект и сторона возвращаются null с причиной, а не нулём.
  - Направление вектором (Vector3D) и поверхность вращения вне профиля: контракт отвечает CAPABILITY_UNAVAILABLE с названием причины.
  - Многотельный контекст, компоненты сборки и исполнения не входят в профиль; грани разных тел в одном вызове отвергаются.
  - Одна грань даёт 382367.30 (inward) и 417632.70 (outward) при V0 = 400000; четыре боковые грани одним признаком - 325834.73 и 484529.01; признаков добавляется один.
- `SM-12.incline.mode_base_face_or_plane`:
  - Живой прогон 20.10.2026: группа --drafts-only на бинарях поставки artifacts/publish-sm12-20261020l - 15 строк, PASS 38 / FAIL 0; числа - в отчёте наряда.
  - Правка основания ПОСТРОЕННОГО уклона по ссылке не поддержана: продукт отвечает CAPABILITY_UNAVAILABLE (draft_base_edit_unsupported) до записи, путь клиента - удалить признак и создать заново.
  - Правка базовой линии, направляющего объекта и стороны уклона от базовой линии не поддержана: запрос такой правки - именованный отказ, а не молчаливое игнорирование поля.
  - Вид основания у семейства от базовой линии не читается: направляющий объект и сторона возвращаются null с причиной, а не нулём.
  - Направление вектором (Vector3D) и поверхность вращения вне профиля: контракт отвечает CAPABILITY_UNAVAILABLE с названием причины.
  - Многотельный контекст, компоненты сборки и исполнения не входят в профиль; грани разных тел в одном вызове отвергаются.
  - Основание-плоскость z = 25 даёт объём 400000 при габарите X max = 104.408 (клинья компенсируются); основание, параллельное уклоняемой грани, и неплоская грань основания отвергаются.
- `SM-12.incline.mode_direction`:
  - Живой прогон 20.10.2026: группа --drafts-only на бинарях поставки artifacts/publish-sm12-20261020l - 15 строк, PASS 38 / FAIL 0; числа - в отчёте наряда.
  - Правка базовой линии, направляющего объекта и стороны уклона от базовой линии не поддержана: запрос такой правки - именованный отказ, а не молчаливое игнорирование поля.
  - Вид основания у семейства от базовой линии не читается: направляющий объект и сторона возвращаются null с причиной, а не нулём.
  - Направление вектором (Vector3D) и поверхность вращения вне профиля: контракт отвечает CAPABILITY_UNAVAILABLE с названием причины.
  - Многотельный контекст, компоненты сборки и исполнения не входят в профиль; грани разных тел в одном вызове отвергаются.
  - Страница справки называет смысл флага без привязки к нормали основания; измерено, что на нижней грани TRUE убирает материал, а на верхней - добавляет.
- `SM-12.draft_from_edges.mode_dir_by_object`:
  - Живой прогон 20.10.2026: группа --drafts-only на бинарях поставки artifacts/publish-sm12-20261020l - 15 строк, PASS 38 / FAIL 0; числа - в отчёте наряда.
  - Правка базовой линии, направляющего объекта и стороны уклона от базовой линии не поддержана: запрос такой правки - именованный отказ, а не молчаливое игнорирование поля.
  - Вид основания у семейства от базовой линии не читается: направляющий объект и сторона возвращаются null с причиной, а не нулём.
  - Направление вектором (Vector3D) и поверхность вращения вне профиля: контракт отвечает CAPABILITY_UNAVAILABLE с названием причины.
  - Многотельный контекст, компоненты сборки и исполнения не входят в профиль; грани разных тел в одном вызове отвергаются.
  - Направление плоскостью и прямолинейным ребром дают один и тот же объём при том же reverse; цепочка четырёх верхних рёбер даёт пару 325834.73 / 484529.01.
- `SM-12.draft_from_edges.mode_side`:
  - Живой прогон 20.10.2026: группа --drafts-only на бинарях поставки artifacts/publish-sm12-20261020l - 15 строк, PASS 38 / FAIL 0; числа - в отчёте наряда.
  - Правка базовой линии, направляющего объекта и стороны уклона от базовой линии не поддержана: запрос такой правки - именованный отказ, а не молчаливое игнорирование поля.
  - Вид основания у семейства от базовой линии не читается: направляющий объект и сторона возвращаются null с причиной, а не нулём.
  - Направление вектором (Vector3D) и поверхность вращения вне профиля: контракт отвечает CAPABILITY_UNAVAILABLE с названием причины.
  - Многотельный контекст, компоненты сборки и исполнения не входят в профиль; грани разных тел в одном вызове отвергаются.
  - Сторона, не прилегающая к базовой линии, отвергается; без side_face_ref сторону выбирает система, и выбранная грань не читается - это названо в unverified_aspects.
- `SM-08.thread.mode_outer_by_edge`:
  - Обозначение, а не геометрия: винтовая поверхность не строится, объём тела и число граней не меняются - это ОЖИДАЕМЫЙ исход, а не отсутствие эффекта. В ответе и в описании инструмента сказано прямо, в unverified_aspects это не спрятано.
  - Вид базового объекта читается ненадёжно: у обозначения, созданного по ребру, kompas_get_feature отвечает base_kind = face, тогда как ответ создания берёт вид базы из запроса. Измерено на живом признаке, причина не установлена - отчёт наряда, раздел о чтении базы.
  - kompas_capabilities для нового инструмента живьём не проверялся; tools/list и совпадение схемы с реестром проверены группой --threads-only.
  - Живой прогон 20.10.2026: цилиндр r = 10, h = 40, V0 = 12566.3706 мм3; обозначение d = 20, p = 2,5, L = 25, внешняя, правая; объём и число граней 3 -> 3; правка 18/2/30/левая прочитана из модели; удаление 5 -> 4 обозначения.
  - Смена базового объекта и границ при правке отвергается по имени поля (CAPABILITY_UNAVAILABLE), а не игнорируется молча.
- `SM-08.thread.mode_inner_by_face`:
  - Обозначение, а не геометрия: винтовая поверхность не строится, объём тела и число граней не меняются - это ОЖИДАЕМЫЙ исход, а не отсутствие эффекта. В ответе и в описании инструмента сказано прямо, в unverified_aspects это не спрятано.
  - Вид базового объекта читается ненадёжно: у обозначения, созданного по ребру, kompas_get_feature отвечает base_kind = face, тогда как ответ создания берёт вид базы из запроса. Измерено на живом признаке, причина не установлена - отчёт наряда, раздел о чтении базы.
  - kompas_capabilities для нового инструмента живьём не проверялся; tools/list и совпадение схемы с реестром проверены группой --threads-only.
  - Отверстие r = 3,4 сквозное; обозначение d = 8, длина по границам 40, тип прочитан как внутренний. Правка проверена на внешнем обозначении того же семейства (TH-07): маршрут правки один, различается только базовый объект.
  - База-грань без начальной и конечной границ отвергается до COM (INVALID_ARGUMENT).
- `SM-08.thread.mode_auto`:
  - Обозначение, а не геометрия: винтовая поверхность не строится, объём тела и число граней не меняются - это ОЖИДАЕМЫЙ исход, а не отсутствие эффекта. В ответе и в описании инструмента сказано прямо, в unverified_aspects это не спрятано.
  - Вид базового объекта читается ненадёжно: у обозначения, созданного по ребру, kompas_get_feature отвечает base_kind = face, тогда как ответ создания берёт вид базы из запроса. Измерено на живом признаке, причина не установлена - отчёт наряда, раздел о чтении базы.
  - kompas_capabilities для нового инструмента живьём не проверялся; tools/list и совпадение схемы с реестром проверены группой --threads-only.
  - Автодиаметр на ребре r = 10 прочитан из модели как 20 - диаметр цилиндра, а не эхо запроса; авто-длина на базе-грани дала 40.
  - Значение вместе с авто-флагом отвергается (INVALID_ARGUMENT); авто-длина без обеих границ отвергается. Переключение авто-флагов при правке проверено в TH-07.
- `SM-08.thread.mode_hand`:
  - Обозначение, а не геометрия: винтовая поверхность не строится, объём тела и число граней не меняются - это ОЖИДАЕМЫЙ исход, а не отсутствие эффекта. В ответе и в описании инструмента сказано прямо, в unverified_aspects это не спрятано.
  - Вид базового объекта читается ненадёжно: у обозначения, созданного по ребру, kompas_get_feature отвечает base_kind = face, тогда как ответ создания берёт вид базы из запроса. Измерено на живом признаке, причина не установлена - отчёт наряда, раздел о чтении базы.
  - kompas_capabilities для нового инструмента живьём не проверялся; tools/list и совпадение схемы с реестром проверены группой --threads-only.
  - Левая резьба прочитана как левая, соседняя без флага - как правая; правка left_hand false -> true прочитана из модели, объём прежний.
- `G8.copy_geometry.mode_body_from_file`:
  - Адресуются только два вида объектов источника: первое тело коллекции ksPart.BodyCollection и плоскость XoY. Эскиз, ось и произвольный объект источника документированного адреса через этот маршрут не получили.
  - Копируется ОДИН объект за вызов: массив исходных объектов принимает больше, но профиль ограничен одним - так адрес остаётся однозначным.
  - Автоматического обновления по WatchForSourceChange нет: справка его не обещает, признак только читается и пишется. Обновляет kompas_synchronise_copy.
  - Удаления операции в профиле нет: у ICopyGeometry документирован Destroy() массива, отдельного инструмента нет.
- `G8.copy_geometry.mode_associativity`:
  - Synhronise() отвечает TRUE и при недоступном источнике (измерено: файл удалён, геометрия прежняя), поэтому отказ выносит Хост по пути, а инструмент проверяет файл до вызова продукта.
  - Уровень подтверждения синхронизации - call_returned: ожидаемый объём клиент задаёт сам, инструмент возвращает объём и тела до и после.
  - Изменение источника выполняется инструментами Хоста (kompas_update_feature по признаку выдавливания); правка признака переоткрытого документа читает семейство как null, поэтому группа ищет признак по наличию эскиза.
- `G9.dismantle.mode_steps`:
  - Направление шага задаётся ССЫЛКОЙ на вспомогательную ось сборки: справка даёт DirectionObject типа IModelObject и не даёт векторного входа. Плоскость, ребро, грань и сам компонент смещения не дают (измерено).
  - Направление обратно не читается: DirectionObject читается null, Vector приходит с ksVector3DUnknown и без параметров. Строка приёмки этого не обещает.
  - Правки шага нет: документированный интерфейс умеет добавлять, удалять по номеру и очищать, поэтому непустой набор шагов переписывается целиком.
  - Компоненты адресуются только на верхнем уровне: вложенный компонент отвергается CAPABILITY_UNAVAILABLE.
- `G9.dismantle.mode_exploded`:
  - Разнесение читается матрицей компонента: положение и габарит меняются, сама геометрия детали - нет.
  - Поворот шага не проверяется: справка не даёт документированного способа его задать.
- `G11.sections.create_read`:
  - Вошёл только шаг смещённой плоскостью: у повёрнутой плоскости страницы дают полный маршрут записи, но второго сечения в документе не создать (AddDynamicCrossSection на детали возвращает пусто), поэтому второй вид шага пробой не подтверждён.
  - Направление шага читается как признак IPlane3DByOffset.Direction: справка даёт метод ReverseDirection() и не даёт обратного свойства у параметров шага.
  - Подтверждение записи берётся чтением обратно после IDynamicCrossSection.Update(): IPlane3DByOffset.Update() отвечает FALSE, хотя значения применяются (измерено).
  - Второе сечение: на детали AddDynamicCrossSection возвращает пусто, на сборке отдаёт объект и счётчик становится 2 - строка SEC-10 принимает оба исхода и требует, чтобы отказ был назван.
- `G11.sections.mode_snapshot`:
  - Сечение - отображение: геометрия не меняется вовсе, поэтому единственное доказательство - растр. Порог «видно» - 1 % различающихся байтов несжатого BMP; измерено 11,5 % в режиме и 0 после выключения.
  - Снимок делает существующий kompas_export_image: отдельного инструмента снимка нет.
- `dep.api7.sections_interface`:
  - Интерфейс дополнительный: его нет в объявлении IKompasDocument3D, поэтому QI - единственный маршрут, и отказ обязан называть интерфейс.
  - Работает на документе детали и сборки; на чертеже QI не отвечает - это ожидаемый отказ SEC-11.
- `dep.api7.dismantle_interface`:
  - Интерфейс дополнительный: его нет в объявлении IAssemblyDocument, поэтому QI - единственный маршрут, и отказ обязан называть интерфейс.
  - Работает только на документе сборки: деталь вместо сборки отвергается, это ожидаемый отказ строки DSM-12.not_assembly.
- `SMB-01.body.create`:
  - IsCreated у ISheetMetalBody в версии 24 нет: тело подтверждается счётчиком, свойствами и габаритом, а не признаком создания
  - из четырёх значений ksDirectionTypeEnum на листовом теле измерено только normal; reverse, both и middle_plane приняты по странице перечисления, а не прогоном
  - границ значения коэффициента, величины и уменьшения сгиба справка не называет: проверяется только конечность числа
  - созданное тело этим продуктом не удаляется (DeleteObject листовые объекты не удаляет), поэтому отказ после Add() несёт partialEffects и body_ref
- `SMB-02.body.read`:
  - счётчик коллекции, который ядро не отдало, назван в unread: пустое значение - «не прочитано», а не ноль
  - габарит по нормали берётся как протяжённость по Z: это раскладка пробы (эскиз на XOY), у тела на другой плоскости это не толщина
- `SMB-03.body.edit`:
  - сгибы этой правкой не пересчитываются и не проверяются: сгиб - объём SHEET_METAL_FEATURES
  - габарит как проверка толщины применим только к телу без сгибов; при сгибах проверка названа неприменимой, а не пропущена молча
- `SMB-04.bend.create`:
  - BendObjects измерен только с одним объектом: несколько рёбер в одном сгибе не заявляются
  - страницы угла, радиуса и длины называют только тип double: проверяется положительность и конечность, документированного предела нет
  - направление сгиба страница значения не называет: true - то, что записала проба, и это сказано в описании
  - созданный сгиб этим продуктом не удаляется, поэтому отказ после Add() несёт partialEffects и bend_ref
- `SMB-05.hole.create`:
  - up_to_surface не принимается: глубину того типа задаёт объект DepthObject, которого вызывающий не называет
  - глубина принимается только при cut_type=by_depth: при by_width ядро сохранит число и не применит его
  - страницы диаметра, координат и глубины называют только тип double: проверяется положительность и конечность, документированного предела нет
  - созданное отверстие этим продуктом не удаляется, поэтому отказ после Add() несёт partialEffects и hole_ref
- `SMB-06.cut.create`:
  - форма и объём выреза не проверяются: признак успеха - рост числа граней тела
  - up_to_surface не принимается: глубину того типа задаёт объект DepthObject, которого вызывающий не называет
  - глубина принимается только при cut_type=by_depth: при by_width ядро сохранит число и не применит его
  - созданный вырез этим продуктом не удаляется, поэтому отказ после Add() несёт partialEffects и cut_ref
- `SMB-07.unfold.set`:
  - UpdateParam() отвечает FALSE во всех состояниях (измерено) и критерием успеха не служит
  - сгибание обратно подтверждается тем, что габарит по нормали больше не равен толщине: согнутый габарит прошлого вызова между вызовами не запоминается
  - плоскость развёртки по умолчанию - сама неподвижная грань: ссылки на стандартную плоскость у клиента нет
  - сброс параметров развёртки (DeleteParam) в профиль не входит
  - форма развёртки (контур и его размеры) не проверяется - только габарит по нормали
- `SMB-08.unfold.read`:
  - ExcludedBendObjects только считается: страница не называет способа вернуть сгиб в этот массив
  - непрочитанное поле отдаётся как null и называется в unverified_aspects, а не как false
- `SMB-09.flat_dxf.export`:
  - маршрут строит вид по СОХРАНЁННОМУ файлу: несохранённая деталь - отказ DOCUMENT_DIRTY, SaveAs детали инструмент не делает
  - успех - сравнение габарита контура с независимым габаритом развёрнутого тела; у согнутой модели независимого значения нет, уровень понижается и причина названа
  - число окружностей считается по файлу в окне вида: отверстия других видов и рамки листа в контур не входят
- `BOM-01.bom.summary`:
  - Признака «деталь или подсборка» у ksPart в документированном списке нет, поэтому recurse ОТКРЫВАЕТ файл каждого компонента: деталь даёт пустой список вложенных. Цена обхода - открытие файла на каждый компонент.
  - Исключённый из расчёта экземпляр не появляется в API7-перечислении kompas_list_components (5 записей на 6 экземпляров ksPartCollection); скрытый появляется. Сверка BOM с kompas_list_components возможна только при пропуске исключённых.
  - Материал компонента-подсборки читается как материал детали (измерено пробой), поэтому материал подсборки не доказывает материал изделия.
  - Раздел спецификации и исполнения в профиль не входят: документированного COM-маршрута к IProperty нет (docs/decisions/bom.md#profile-scope).
- `BOM-02.bom.export`:
  - Поле пути - output_path, а не file_path наряда: политика путей Host судит поля по имени, и новое имя обошло бы её.
  - Формат выбирается расширением; иное расширение отвергается INVALID_ARGUMENT до записи.
  - Существующий файл без overwrite=true отвергается PATH_NOT_ALLOWED до построения строк - файл и модель не тронуты (spec 1.12, то же правило, что у kompas_export_sheet_metal_flat_dxf).
- `BOM-03.component.properties`:
  - У вложенного компонента адреса API5 нет (PartCollection перечисляет компоненты плоско), поэтому его свойства отвергаются CAPABILITY_UNAVAILABLE, а не читаются по догадке.
  - Исключённый из расчёта экземпляр не появляется в API7-перечислении kompas_list_components, значит ссылки на него нет: поле excluded у доступных ссылок всегда false (измерено).
  - Два экземпляра одного файла в одном размещении документированными свойствами не различаются: такая запись адреса не получает и отвергается STALE_REFERENCE, а не адресуется по догадке.
  - Материал компонента-подсборки читается как материал детали: свойство ksPart.material у подсборки не доказывает материал изделия.
  - Раздел спецификации и исполнения в профиль не входят (docs/decisions/bom.md#profile-scope).
- `BOM-04.specification.read`:
  - Этот инструмент читает строки МОДЕЛИ; документ-спецификация .spw читается своим инструментом kompas_get_specification_document (строка SPEC-01.specdoc.read, профиль spec-ext-v1) через документированный IDocuments.Open и IKompasDocument.SpecificationDescriptions. Прежний предел «spw не читается» снят нарядом SPEC_READ_SPW.
  - Номер раздела принадлежит стилю спецификации, а не порядку разделов ГОСТ (измерено: Документация 5, Детали 20); поэтому раздел читается, но не выводится из названия и обратно.
  - Позиция и количество читаются текстом колонки, а не числом: инструмент не разбирает формат чисел стиля.
  - Запись объектов спецификации вне наряда: единственная запись - постановка прибора документированными ksSpcObjectCreate/ksSetSpcObjectColumnText/ksSpcObjectEnd.
- `SPEC-01.specdoc.read`:
  - Запись строк .spw (создание, правка, удаление) в наряд не входит: инструмент только читает, и открытый по path документ открыт в режиме только для чтения.
  - Вторая, независимая дорога (API5 SpcActiveDocument) читается ТОЛЬКО у активного документа; чтение его не активирует. Когда дорога недоступна, это названо в unverified_aspects, и расхождение дорог - заметка, а не выбор одной молча.
  - Открытие по path без application_id возможно только при ОДНОМ подключённом экземпляре: при двух сервер не выбирает (AMBIGUOUS_APPLICATION) и называет выход - kompas_open_document с application_id и чтение по document_id.
  - Название раздела берётся из стиля спецификации по номеру; если стиль раздела не называет, section = null, а номер раздел остаётся прочитанным и причина названа.
  - Колонка, которой нет в стиле, публикуется как null, а не как пустая строка: «в стиле нет колонки» и «колонка пуста» - разные ответы, и оба названы в notes.
- `SPEC-02.row.create`:
  - Строка живёт в модели до kompas_save_document: файл этим вызовом не пишется, и это названо в unverified_aspects самого ответа; переживание сохранения и переоткрытия проверяет приёмка (SPEC-02.save_reopen).
  - Связь строки с компонентом не создаётся: ISpecificationBaseObjects.AddWithParam связывает строку с IPropertyKeeper, а точки входа в IPropertyKeeper в COM нет (граница документации).
  - subsection_number, additional_section и block в контракт не вошли: маршрут (AddWithParam / ISpecificationObjectCreateParam) документирован, но постановкой не проверен.
  - Удаление объекта, попавшего только в коллекцию (ветка «в стиле нет колонки»), не измерялось: отказ называет результат Delete(), каким он был.
  - Позиция пишется только если задана; без неё нумерацию ставит документ, и прочитанная позиция - его ответ.
  - Перенос раздела (SetSection не сохраняется) и правка/удаление строк - другие наряды блока spec-ext-v1.
- `SPEC-03.row.edit`:
  - Правка живёт в модели до kompas_save_document: файл этим вызовом не пишется, и это названо в unverified_aspects самого ответа; переживание сохранения и переоткрытия проверяет приёмка (SPEC-03.save_reopen).
  - Перенос раздела не входит и не переносится: ISpecificationObject.Section доступен только для чтения («Переместить уже созданные объекты из одного раздела в другой нельзя»), а SetSection меняет раздел в сессии и НЕ сохраняется (измерено).
  - Связь строки с компонентом не создаётся и не ищется: документированной точки входа в IPropertyKeeper в COM нет. Строка, которую КОМПАС ведёт от компонента, правится как обычная; ответ называет то, что документ сам говорит о её происхождении (State, SyncronizeWithProperties), но компонента не называет.
  - subsection_number, additional_section и block в контракт не вошли: маршрут (AddWithParam / ISpecificationObjectCreateParam) документирован, но постановкой не проверен.
  - Масса (ksSpcMassa) и составные значения (ksSpcChangeValue) не входят: не измерены.
  - Строка адресуется row_ref, а его unique_number публикует чтение (kompas_get_specification) или ответ создания: правка не ищет строку по обозначению, потому что обозначение не уникально.
  - Удаление строки - отдельный инструмент (строка SPEC-04.row.delete); запись строк .spw в блок не входит.
- `SPEC-04.row.delete`:
  - Удаление живёт в модели до kompas_save_document: файл этим вызовом не пишется, и это названо в unverified_aspects самого ответа; переживание сохранения и переоткрытия проверяет приёмка (SPEC-04.save_reopen).
  - Строка адресуется row_ref, а его unique_number публикует чтение или ответ создания: инструмент не ищет строку по обозначению, потому что обозначение не уникально.
  - Строка, которую КОМПАС ведёт от компонента, удаляется как обычная и предупреждается в notes, но восстанавливается ли она после перестроения или сохранения - не измерено: постановки с такой строкой нет, а документированного маршрута, создающего связь строки с компонентом (AddWithParam + IPropertyKeeper), в COM нет.
  - Перенумерация позиций после удаления не делается: позиции остальных строк остаются теми, что записал документ, и это видно в перечитанном списке.
  - Удаление объектов документа-спецификации .spw (ksSpcDocument.ksDeleteObj) и удаление описания спецификации (ISpecificationDescription.Delete) не входят: у .spw свои строки и свой маршрут, а описание спецификации - не строка.
- `SPEC-05.spw.row.create`:
  - Доп. колонки пишутся только при СОЗДАНИИ: записанная после Update() основная колонка в файл не попадает (измерено), поэтому правка доп. колонок у существующей строки - отдельный наряд SPEC_SPW_COLUMNS.
  - У .spw API5-дорога существует только у АКТИВНОГО документа (SpcActiveDocument), а v24 не документирует вызова активации: неактивный .spw - CAPABILITY_UNAVAILABLE до мутации с названным выходом (закрыть и открыть kompas_open_document). Открытый по path документ открыт только для чтения и для записи требует access=edit.
  - Колонка ищется сначала в основных, затем в дополнительных колонках объекта, и которой нет - CAPABILITY_UNAVAILABLE с перечнем доступных; блок исполнений адресуется в Column[тип, номер, блок], а значение пишется в элемент с индексом блока (у постановки все колонки одноблочные).
  - Строка живёт в документе до kompas_save_document: файл этим вызовом не пишется, и это названо в unverified_aspects; переживание сохранения и переоткрытия проверяет приёмка (SPEC-05.save_reopen).
  - Связь строки с компонентом (AddWithParam + IPropertyKeeper) этим инструментом не создаётся: она документирована и делается отдельным инструментом наряда SPEC_SPW_LINK_ROW.
- `SPEC-06.spw.row.edit`:
  - Правка живёт в документе до kompas_save_document: файл этим вызовом не пишется, и это названо в unverified_aspects; переживание сохранения и переоткрытия проверяет приёмка (SPEC-06.save_reopen).
  - Правка доп. колонок у существующей строки не входит (наряд SPEC_SPW_COLUMNS): этот инструмент меняет только marking, name, quantity и position.
  - API5-дорога у .spw существует только у активного документа, и сервер документ не активирует: неактивный .spw - CAPABILITY_UNAVAILABLE до правки с названным выходом.
  - Перенос раздела не входит: Section доступен только для чтения, а SetSection в файл не попадает (измерено).
- `SPEC-07.spw.row.delete`:
  - Удаление живёт в документе до kompas_save_document: файл этим вызовом не пишется, и это названо в unverified_aspects; переживание сохранения и переоткрытия проверяет приёмка (SPEC-07.save_reopen).
  - Удаление объектов документа-спецификации (ksSpcDocument.ksDeleteObj) и удаление описания спецификации не входят: удаляется СТРОКА маршрутом API7.
  - Строка, которую КОМПАС ведёт от компонента, удаляется как обычная с предупреждением specification_row_may_return; восстанавливается ли она - не измерено (нет постановки со связанной строкой).
  - API5-дорога у .spw существует только у активного документа, и сервер документ не активирует: неактивный .spw - CAPABILITY_UNAVAILABLE до удаления.
- `SPEC-08.spw.columns.read`:
  - Признак column_editable - замер на постановке прибора (.spw стиля 1 и модель того же стиля): типы, колонок которых в постановке нет (материал, код, завод, номер/наименование/код документа, код ОКП), в перечень пишущихся не входят и правкой отвергаются.
  - У .spw признак публикуется у каждой строки; у модели тот же признак приходит в ответах создания и правки строки, а kompas_get_specification колонок не публикует.
  - Три ответа чтения различаются: null - колонки нет, "" - колонка есть и пуста, 0 у массы после сохранения - пусто.
- `SPEC-09.spw.columns.write`:
  - Пишутся замером подтверждённые типы: format, zone, note, mass, user (mass - через ksSpcMassa). Типы 9 и 11-16 в перечень не входят: колонок этих типов нет ни в одной постановке, и правка отвергает их CAPABILITY_UNAVAILABLE до мутации, а не выдаёт запись за успех.
  - В модели колонка zone правкой НЕ пишется (измерено: ksSetSpcObjectColumnText отвечает 1, колонка остаётся пустой и в сеансе, и в файле) - инструмент отвергает её до мутации; остальные четыре типа в модели пишутся и переживают сохранение.
  - Позицию строки .spw ставит ДОКУМЕНТ: PutPosition раздела = TRUE и InitialPosition = 1 (ispecificationtuningsection_putposition.html, ispecificationtuning_initialposition.html), поэтому правка position читается в сеансе, а файл после сохранения держит номер строки в разделе; ответ правки называет это в warnings и в unverified_aspects. Позиция строки модели сохранение переживает.
  - Масса адресуется только первой колонкой основного блока: ksSpcMassa не принимает ни номера, ни блока. Колонка с несколькими блоками исполнений пишется в элемент своего блока - ASSUMPTION о порядке элементов, как у создания.
  - Колонка типа «Запись» (ksValueTypeRecord) не пишется: контракт передаёт текст, а элемент составной; постановки с такой колонкой нет, поэтому отказ названный, а не измеренный.
- `SM-24.move_faces`:
  - Группа mcp-smoke E5 пройдена целиком: 56 строк PASS, FAIL 0. save_reopen измерен (E5.MOVE.save_reopen), тело без истории построения тоже (E5.STEP.fixture / .move / .refusal).
  - Сторона перемещения измерена обеими сторонами на одной грани бруска: reverse=false уводит грань ПРОТИВ внешней нормали (объём 24000 -> 18000 мм3), reverse=true - по нормали (обратный вызов вернул 24000). IFaceMover.Direction - логический признак, поэтому контракт называет сторону полем reverse, а фактическое смещение со знаком сообщается в observed_offset_mm.
  - Касательные грани (SM-24.move_faces.tangent_group) выполняются отдельной строкой профиля: в этой строке SetFaces вызывается с TangentFaces = false, поэтому касательные соседи в набор не входят и их судьба здесь не читается.
  - not_applicable у suppress_restore и delete_dependencies: операция прямого моделирования не создаёт признак в дереве построения (справка isurfacecontainer.html: операции адресуют грани и тело), поэтому подавлять и удалять с зависимостями нечего.
  - Границы измеренного: одно тело, брусок 40x30x20 с историей построения, плоская грань. Многотельный контекст отвергается до COM (все грани одного вызова обязаны принадлежать одному телу), тело без истории построения - отдельный наряд DIRECT_FACES_NO_HISTORY.
- `SM-24.move_faces.tangent_group`:
  - geometry_validation оставлено implemented, а не verified: в этом режиме набор шире названных граней, поэтому объём НЕ предсказывается формулой V + d·A, ответ идёт уровнем call_returned, а успех подтверждается признаками (объём изменился, число граней и тел прежнее, набор вырос). Численного предсказания объёма для группы нет ни в справке, ни в измерении.
  - save_reopen измерен (E5.TAN.save_reopen): набор из восьми граней переживает save -> close -> reopen, числа те же (объём 45802.48, площадь 7340.74, граней 10).
  - MEASURED (проба --tangent): брусок 40x30x20 со скруглением R3 по четырём рёбрам длиной 40 - набор операции 8 граней против 1 без режима, объём 23690.97 → 45802.48 при смещении 5 мм, число граней прежнее (10). У грани 30x20 касательных соседей нет: набор остаётся из одной грани, ответ успешен с предупреждением tangent_faces_none.
  - Одиночный режим на грани с касательными соседями отказывает по арифметике V + d·A (измерено 6000 против 4800), хотя ход выполнен: касательные двигаются неявно, а признака для этого в API нет. Это долг, а не заслуга - строка E5.TAN.single_on_tangent названа, а не засчитана успехом.
  - Границы измеренного: одно тело с историей построения, плоская грань бруска со скруглением; цилиндрическая грань скругления в режиме касательных ведёт себя как плоская (измерено), но отдельной строкой не проверялась.
- `SM-24.delete_faces.open_shell`:
  - save_reopen измерен (E5.DEL.save_reopen, E5.STEP.save_reopen): оболочка переживает save -> close -> reopen и с историей построения, и на теле без истории; объём 0, граней 5.
  - not_applicable у create: операция удаления не создаёт объект в дереве построения (справка isurfacecontainer.html: операции адресуют грани и тело), поэтому создавать нечего.
  - not_applicable у suppress_restore и delete_dependencies: признака в дереве нет, зависимых признаков у операции удаления граней тоже нет.
  - Границы измеренного: одно тело, брусок 40x30x20 с историей построения, плоские грани. Отказ «удалить все грани тела» и грань другого документа проверяются до COM; грань чужого ТЕЛА в одном документе строкой не покрыта (нужно многотельное тело).
- `SM-24.delete_faces.keep_body`:
  - MEASURED на бруске 40x30x20: все шесть граней дают Update() = false при SaveBody = true - снятая грань бруска не имеет соседей, способных её заместить, поэтому отказ на бруске остаётся строкой E5.DEL.keep_body_refused.
  - MEASURED на плите со сквозным отверстием Ø10: цилиндрическая грань снимается, объём 22429.2037 -> 24000 (отверстие заполнено), граней 7 -> 6; перестроение и save->close->reopen сохраняют 24000 и 6 граней (E5.KEEP.hole, E5.KEEP.rebuild, E5.KEEP.save_reopen).
  - MEASURED на бруске со скруглением R3: снятая грань скругления закрывается ПЛОСКОЙ заплаткой между точками касания, а не острым углом - прирост равен (R² - πR²/4) × длину ребра: 77.2567 мм3 против 309.0266 у острого угла, граней 10 -> 9 (E5.KEEP.fillet). Ожидание считается по заплатке.
  - Замеры сделаны на одной геометрии каждого вида и одном размере; на других радиусах, толщинах и длинах рёбер форма заплатки не измерялась.
- `SM-24.restore_faces.by_face`:
  - save_reopen измерен (E5.RES.save_reopen): после save -> close -> reopen тел по-прежнему 2, объём тела остаётся нулевым - отдельная поверхность переоткрытие переживает.
  - MEASURED: восстановленная поверхность - ОТДЕЛЬНЫЙ объект (тел 1 -> 2), оболочку она не вылечивает, объём тела остаётся нулевым. Поэтому успех подтверждается числом тел, а объём сообщается как прочитанный, но не обещанный.
  - not_applicable у edit: операция создаёт поверхность, а не правит существующий признак; not_applicable у suppress_restore и delete_dependencies - у операции нет признака в дереве построения.
  - Восстановленная поверхность не адресуется ссылкой: реестр ссылок граней и тел её не описывает, поэтому проверка идёт по числу тел.
- `dep.api7.surface_container`:
  - MEASURED: контейнер достигается только мутацией (удаление, затем восстановление), поэтому строка E5.DEP.surface_container судит эффект операций, а не чтение коллекций FaceRemovers и RestoredSurfaces: удаление обнуляет объём и снимает ровно одну грань, восстановление добавляет ОТДЕЛЬНОЕ тело с прочитанной площадью, площадь оболочки не меняется
- `ASM-09.component_pattern.grid`:
  - Начала экземпляров сверяются только там, где ожидаемый набор узлов выводится из запроса: building_type=save_all, direction1/direction2=true, boundary-факторы false, angle1=0, angle2=90, оси перпендикулярны. Иначе сверка не выполняется и это названо в unverified_aspects, а не выдано за проверку.
  - Удаление отдельного экземпляра (instance_deleted_indexes) не измерено: поле отвергается CAPABILITY_UNAVAILABLE до мутации, хотя справка ifeaturepattern_instancedeletedindexes.html объявляет набор записываемым.
  - Источник массива — компонент ВЕРХНЕГО уровня: у вложенного нет адреса API5, и копирование вложенного входит в отдельный наряд ASM_NESTED_COMPONENTS.
  - IFeaturePattern.Exemplar[i,j] на построенном массиве компонентов возвращает null (измерено): экземпляры читаются из IPart7.Parts, а не из Exemplar.
- `ASM-10.component_pattern.circular`:
  - Ожидаемый набор начал выводится только для ОДНОГО радиального слоя (count1=1) при building_type=save_all, reverse_direction=false и step_by_axis_mm=0: направление радиального смещения ядром не измерено. Иначе сверка не выполняется и это названо в unverified_aspects.
  - Удаление отдельного экземпляра (instance_deleted_indexes) не измерено и отвергается CAPABILITY_UNAVAILABLE до мутации.
  - Источник — компонент ВЕРХНЕГО уровня; вложенный компонент входит в наряд ASM_NESTED_COMPONENTS.
- `ASM-13.component_pattern.path`:
  - Траектория — РЕБРО компонента, и только оно: эскиз и элемент EntityCollection(o3d_curveElement=111) ядро принимает молча, но IPathPattern.Curves читается null и массив не строится (измерено пробой).
  - Ровно одна кривая: сшивание нескольких кривых в одну траекторию не измерено (схема maxItems=1, рабочий слой отвечает CAPABILITY_UNAVAILABLE).
  - Сверка смещений выводится для save_initial_orientation=true (измеренный режим); при false экземпляры доворачиваются к траектории, и правило их начал не измерено — сверка снимается в unverified_aspects.
  - Знак направления траектории задаёт ориентация ребра в модели: набор начал сверяется с обоими направлениями, reverse_direction подтверждается чтением свойства.
  - Правка параметров существующего массива по кривой не входит: PatternEditDto не несёт членов IPathPattern.
- `MATE-08.mate.create_symmetric`:
  - Плоскость симметрии задаётся ссылкой plane: - её выдаёт kompas_create_aux_geometry (kind=plane) либо kompas_list_aux_geometry; стандартная плоскость сборки адреса не имеет.
  - Индексы граней 4 (x=20, нормаль +x) и 1 (x=0, нормаль -x) названы для бруска 20x10x5: они ИЗМЕРЕНЫ пробой на этой постановке, а не выводятся продуктом.
  - Зеркало проверяется только там, где оно выводится из входа (плоскость прочитана, обе грани плоские, матрицы компонентов прочитаны); иначе это названо в unverified_aspects, а не выдано за проверку.
  - Правка полей симметрии не поддержана: маршрут правки сопряжения задаёт ParamValue, отвергается CAPABILITY_UNAVAILABLE.
- `MATE-09.mate.create_dependent`:
  - Базовые объекты зависимого положения - САМИ КОМПОНЕНТЫ: номера граней для этого вида отвергаются INVALID_ARGUMENT, потому что были бы приняты и никогда не применены.
  - by_sample=false документирован (imate3ddependentposition_props.html) и НЕ измерен: режим отвергается CAPABILITY_UNAVAILABLE, а не выдаётся за поддержанный.
  - Следование проверяется смещением БАЗОВОГО компонента (наряд: «смещение базового компонента -> зависимый смещается на ту же величину»); другие виды движения не измерялись.
  - Правка полей зависимого положения не поддержана: маршрут правки сопряжения задаёт ParamValue, отвергается CAPABILITY_UNAVAILABLE.
- `ASM-11.nested.placement_set`:
  - transform вложенного компонента — ЛОКАЛЬНАЯ система координат в его родителе (IPart7.Placement), а не координаты документа: измерено, что GetSummMatrix(родитель, компонент) отвечает те же числа и начала родителя не прибавляет.
  - Число тел и граней вложенного компонента НЕ читается: ksPart.BodyCollection() доступен только по плоскому PartCollection(true), поэтому body_count/face_count у вложенной строки пусты, и это названо в notes, а не выдано за ноль.
  - Удаление, BOM, пересечения, разнесение и массивы компонентов адресуют только ВЕРХНИЙ уровень: вложенный компонент отвергается CAPABILITY_UNAVAILABLE с причиной (строка ASM.11.api5_only_refusal).
  - Признака IPart7.NeedRebuild в интероп-сборке нет (ошибка компиляции), поэтому перед сохранением сборки с подсборками перестроение ждётся по бюджету: 3 × RebuildDocument с паузой 300 мс.
- `ASM-12.nested.source_replace`:
  - Замена адресует файл-источник вложенного компонента: правка переживает сохранение только ВЕРХНЕЙ сборки (измерено), при этом записывается и файл подсборки — его называет поле saved_subassembly_files ответа kompas_save_document, а отметка файла (размер и время записи) сдвигается.
  - Документированная альтернатива для замены в МАССИВЕ компонентов (ksPartCollection.SetByIndex) не используется: вложенные экземпляры массива этим нарядом не адресуются.
  - Кратность вложенного компонента в ответе не заявляется: она читается из IPart7.InstanceCount родителя и в проверки замены не входит.
- `DRW-09.section.broken`:
  - Переходные участки между секущими не задаются: клиент передаёт точки перегибов.
  - Контур сверяется перечитанным видом и линией, не выгрузкой DXF.
- `DRW-09.local_view`:
  - Контур только круглый: произвольный замкнутый контур не поддерживается.
  - Путь ICutViewParam.AddCut не используется (измерен отрицательный индекс).
- `DRW-09.view.angle`:
  - Поворот снимает привязку к проекции и не восстанавливает её тем же инструментом.
  - Поворот вида целиком; поворот отдельных объектов не выводится.
- `DRW-09.dimension.text`:
  - Одно отклонение без пары отвергается INVALID_ARGUMENT.
  - Подпись резьбы в prefix/suffix не читает судья 2D: он берёт только NominalText.
- `DRW-09.dimension.angular`:
  - Углы с обрывом не поддерживаются.
  - Без point3 - INVALID_ARGUMENT.
- `DRW-09.symbols`:
  - IRough.Angle недоступен в v24 interop: angle_deg - CAPABILITY_UNAVAILABLE.
  - Номер спецзнака допуска формы не документирован: sign - число клиента.
- `DRW-09.dimension.diametral_position`:
  - Сверка по перечитанному Angle: на смещённом центре ShelfAngle - собственное поле ядра.
  - Правка уже поставленного размера не входит.
- `DRW-09.projection.names`:
  - Имя проекции сохраняется только в ответе создания; в list после reopen - null.
- `DRW-09.nurbs.contour`:
  - Контур по контрольным точкам - огибающая, а не точная кривая; названо в notes.
  - Fallback только при нулевом габарите.
- `SM-21.points.source.sketch_points`:
  - Подтверждён источник sketch_points: модельные точки points_mm (IModelContainer.Points3D) и эскиз с точками sketch_ref. Не входят источники on_curve, on_surface, from_file, projection, копирование тел/компонентов/вспомогательной геометрии и ориентация by_normal/by_object.
  - Копия встаёт базовой точкой исходной операции в контрольную точку; по справке базовой точкой операции на эскизе является центр масс кривых эскиза. Отдельного задания базовой точки в инструменте нет.
  - Точка вне детали не меняет модель: это видно в проверке driven_points_changed_geometry с перечислением точек без оси отверстия, а не в ложном успехе.
  - Предел 1000 точек: каждая точка — отдельный вызов COM, больший набор не измерялся.
  - Правка набора управляющих точек не входит: kompas_update_feature отвечает ясным отказом CAPABILITY_UNAVAILABLE.
- `SM-18.table`:
  - Только операции (o3d_TablePattern=522); тела, компоненты, вспомогательная геометрия и другие виды o3d_*TablePattern не входят.
  - Только .txt; принимаются ASCII и UTF-8 (BOM допускается), разделитель — пробел, десятичная точка. .csv/.xls/.xlsx/.ods, табуляция и другие кодировки не входят и отвергаются до вызова.
  - Только прямоугольные координаты ksPParamCoord; цилиндрические и сферические координаты, доворот и ориентирующий объект не входят.
  - Каждая строка файла — экземпляр, исходная операция остаётся. Модель хранит путь к файлу и перечитывает его при открытии и перестроении: изменение файла меняет копии, удаление или перенос убирает копии, Count1 может сохраниться (измерено).
  - Предел 1000 строк — общий с kompas_pattern_points. Правка через kompas_update_feature отвечает CAPABILITY_UNAVAILABLE.
- `SM-22.derived.orient_by_sample`:
  - Только сборка; мастер - массив компонентов одного из измеренных типов: сетка (39), круговой (38), вдоль кривой (40). Другой производный массив (41) мастером не принят (Update=false, MasterPattern=null), массивы операций и тел - не массив компонентов, другие типы не измерялись.
  - SampleExemplar не входит: на v24 запись не применилась (обратное чтение null), на v25 свойство хранится компонентом, но размещение не изменилось; расхождение версий названо. AllowNesting/AllowDeleted только читаются: справка не описывает, что они разрешают.
  - OrientBySample false и true измерены на круговом мастере с доворотом; с умолчательным образцом (базовый экземпляр) дают одинаковое размещение, свойство читается обратно true/false.
  - Исходник, являющийся экземпляром мастера (исходный объект или компонент той же модели, что у исходника мастера), отвергается до изменения модели: ядро иначе создаёт дубликаты поверх экземпляров мастера. Вложенный компонент отвергается.
  - Правка производного не входит: правится мастер (kompas_update_feature на него) с перестройкой; удаление мастера разрушает производный (измерено).
- `SM-10.full_fillet.mode_recheck_after_edit`:
  - Наборы из нескольких граней не входят: измеренная попытка с двумя центральными гранями дала Update=false; Tangent=true дал тот же результат, что false, поэтому поле tangent не введено.
  - Только одно тело: грани разных тел, смежные боковые и центральная, не смежная с боковой, отвергаются до мутации.
  - Сам признак не правится: kompas_update_feature отвечает CAPABILITY_UNAVAILABLE; правка опоры (глубины выдавливания) с перестроением проверена, радиус следует за толщиной.
  - Радиус не входной, а измеряется на новой цилиндрической грани; на измеренных постановках это цилиндр.
- `SM-09.fillet.variable_radius`:
  - Только одно прямое ребро: несколько рёбер и дуговое ребро отвергаются до мутации (дуговое ядро принимает, но режим не входит).
  - Точки 0% и 100% обязательны; одна точка, повтор позиции, позиция вне 0..100, оба поля radius_mm+variable_radius и ни одного из них отвергаются до мутации.
  - Сам признак не правится: kompas_update_feature отказывает для radius_mm и edge_refs; обычное скругление рядом правится как раньше (VR.07).
  - Промежуточные точки создают модельные Points3D и остаются в дереве; ссылки возвращаются в created_point_refs.
  - Закон радиуса между соседними точками проверяется линейным приближением с допуском 0.2 мм; неподтверждённый закон уходит в unverified_aspects.
- `SM-06.element.mode_two_diameters`:
  - Толщина стенки, DiameterBaseObject и пересечение не входят: режимы не измерялись.
  - Замкнутая траектория, несколько несвязных кривых, разветвление и самопересечение отвергаются до изменения модели.
  - Вырез и объединение поддержаны только для одного тела в детали; область по нескольким телам не входит.
  - Ребро тела как траектория подтверждено только для new_body; замена траектории признака отвергается с советом удалить и создать заново.
- `SM-06.element.mode_cut`:
  - Толщина стенки, DiameterBaseObject и пересечение не входят: режимы не измерялись.
  - Ребро тела как траектория для cut не измерялось; вырез по нескольким телам не входит.
  - Замкнутая траектория, несколько несвязных кривых, разветвление и самопересечение отвергаются до изменения модели.
- `SM-25.remove_body_surface.by_body`:
  - Поверхности не входят: DeletingObjects принимает только IBody7, замеров для поверхностей нет.
  - Удаление тела не удаляет связанные признаки: скругление, отверстие, эскиз на грани, булева операция и массив остаются в дереве; перечень зависимых строится по дереву и не является доказанной граф-связью, в нём возможны лишние кандидаты без собственного тела.
  - Уже удалённое тело нельзя включить в новый набор kompas_update_feature: его body:-ссылка устарела. Чтобы удалить ещё одно тело, нужна отдельная операция kompas_remove_body.
  - На v24 сама операция сообщает object_error=54 при valid=true и применённом результате; на v25 ошибка 0. Прежние признаки ошибок не получают.
  - Сборки, импортированные компоненты, удаление компонента и разрушение массива не входят.
  - Ссылка DeletingObjects у тела - результата булевой операции после перестроения указывает на базовое тело, а не на результат (измерено v24 и v25): при доказанном составе тел это не отказ, расхождение названо в verification.unverified_aspects (operation_set_renumbered), а проверка operation_set_read_back имеет passed=false.

## 5. COM-маршруты адаптера

| Маршрут | Сборка | Вид | Сигнатура | Мест | Документация | Способ |
|---|---|---|---|---|---|---|
| `IPart7.get_PartsEx` | api7 | method | `Object get_PartsEx(Object PartCollectionType)` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.Reference` | api7 | property | `prop Int32 Reference` | 3 | Подтверждено | перечень интерфейса |
| `IPart7.Name` | api7 | property | `prop String Name` | 3 | Подтверждено | перечень интерфейса |
| `IPart7.Marking` | api7 | property | `prop String Marking` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.FileName` | api7 | property | `prop String FileName` | 10 | Подтверждено | перечень интерфейса |
| `IPart7.Detail` | api7 | property | `prop Boolean Detail` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.Fixed` | api7 | property | `prop Boolean Fixed` | 2 | Подтверждено | перечень интерфейса |
| `IPart7.LoadState` | api7 | property | `prop ksLoadStateEnum LoadState` | 2 | Подтверждено | перечень интерфейса |
| `ksPart.fileName` | api5 | property | `prop String fileName` | 9 | Подтверждено | перечень интерфейса |
| `ksPart.excluded` | api5 | property | `prop Boolean excluded` | 4 | Подтверждено | перечень интерфейса |
| `IPart7.GetSummMatrix` | api7 | method | `Object GetSummMatrix(Part7 Part)` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.InstanceCount` | api7 | property | `prop Int32 InstanceCount` | 1 | Подтверждено | перечень интерфейса |
| `ksBodyCollection.GetCount` | api5 | method | `Int32 GetCount()` | 23 | Подтверждено | перечень интерфейса |
| `ksBodyCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 21 | Подтверждено | перечень интерфейса |
| `ksBody.FaceCollection` | api5 | method | `Object FaceCollection()` | 23 | Подтверждено | перечень интерфейса |
| `ksFaceCollection.GetCount` | api5 | method | `Int32 GetCount()` | 30 | Подтверждено | перечень интерфейса |
| `ksPlacement.GetMatrix3D` | api5 | method | `Boolean GetMatrix3D(Object& Result)` | 3 | Подтверждено | named_name_mismatch |
| `ksDocument3D.PartCollection` | api5 | method | `Object PartCollection(Boolean refresh)` | 2 | Подтверждено | перечень интерфейса |
| `ksPartCollection.GetCount` | api5 | method | `Int32 GetCount()` | 2 | Подтверждено | перечень интерфейса |
| `ksPartCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.DefaultPlacement` | api5 | method | `placement DefaultPlacement()` | 1 | Подтверждено | перечень интерфейса |
| `ksPlacement.InitByMatrix3D` | api5 | method | `Boolean InitByMatrix3D(Object mtr)` | 3 | Подтверждено | перечень интерфейса |
| `IKompasDocument3D.TopPart` | api7 | property | `prop Part7 TopPart` | 1 | Подтверждено | перечень интерфейса |
| `ksPart.SetPlacement` | api5 | method | `Boolean SetPlacement(Object placement)` | 2 | Подтверждено | перечень интерфейса |
| `ksPart.UpdatePlacement` | api5 | method | `Boolean UpdatePlacement()` | 2 | Подтверждено | перечень интерфейса |
| `ksPart.fixedComponent` | api5 | property | `prop Boolean fixedComponent` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.RebuildDocument` | api5 | method | `Boolean RebuildDocument()` | 18 | Подтверждено | перечень интерфейса |
| `ksPart.GetPlacement` | api5 | method | `Object GetPlacement()` | 2 | Подтверждено | перечень интерфейса |
| `IPart7.Placement` | api7 | property | `prop Placement3D Placement` | 2 | Подтверждено | перечень интерфейса |
| `IPart7.UpdatePlacement` | api7 | method | `Boolean UpdatePlacement(Boolean Redraw)` | 1 | Подтверждено | перечень интерфейса |
| `ksPart.Update` | api5 | method | `Boolean Update()` | 3 | Подтверждено | перечень интерфейса |
| `IPart7.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.DeleteObject` | api5 | method | `Boolean DeleteObject(Object obj)` | 7 | Подтверждено | перечень интерфейса |
| `ksMateConstraint.GetBaseObj` | api5 | method | `Object GetBaseObj(Int16 number)` | 7 | Подтверждено | перечень интерфейса |
| `IModelObject.Part` | api7 | property | `prop Part7 Part` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.Parts` | api7 | property | `prop Parts7 Parts` | 3 | Подтверждено | перечень интерфейса |
| `ksPart.name` | api5 | property | `prop String name` | 5 | Подтверждено | перечень интерфейса |
| `ksPart.GetDefaultEntity` | api5 | method | `Object GetDefaultEntity(Int16 objType)` | 6 | Подтверждено | перечень интерфейса |
| `IAuxiliaryGeomContainer.Planes3D` | api7 | property | `prop Planes3D Planes3D` | 5 | Подтверждено | перечень интерфейса |
| `IAuxiliaryGeomContainer.Axes3D` | api7 | property | `prop Axes3D Axes3D` | 3 | Подтверждено | перечень интерфейса |
| `IModelContainer.Points3D` | api7 | property | `prop Points3D Points3D` | 6 | Подтверждено | перечень интерфейса |
| `ksPart.marking` | api5 | property | `prop String marking` | 3 | Подтверждено | перечень интерфейса |
| `ksPart.material` | api5 | property | `prop String material` | 4 | Подтверждено | перечень интерфейса |
| `ksPart.hidden` | api5 | property | `prop Boolean hidden` | 3 | Подтверждено | перечень интерфейса |
| `ksPart.standardComponent` | api5 | property | `prop Boolean standardComponent` | 2 | Подтверждено | перечень интерфейса |
| `ksPart.MultiBodyParts` | api5 | property | `prop Boolean MultiBodyParts` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.Document3D` | api5 | method | `Object Document3D()` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.Open` | api5 | method | `Boolean Open(String fileName, Boolean invisible)` | 3 | Подтверждено | перечень интерфейса |
| `KompasObject.TransferInterface` | api5 | method | `Object TransferInterface(Object obj, Int32 apiNewType, Int32 objNewTyp` | 6 | Подтверждено | имя файла страницы |
| `IKompasDocument.Close` | api7 | method | `Boolean Close(DocumentCloseOptions closeOptions)` | 6 | Подтверждено | перечень интерфейса |
| `ksDocument3D.close` | api5 | method | `Boolean close()` | 6 | Подтверждено | перечень интерфейса |
| `ksPart.EntityCollection` | api5 | method | `Object EntityCollection(Int16 objType)` | 25 | Подтверждено | перечень интерфейса |
| `ksEntityCollection.GetCount` | api5 | method | `Int32 GetCount()` | 43 | Подтверждено | перечень интерфейса |
| `ksEntityCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 32 | Подтверждено | перечень интерфейса |
| `ksEntity.type` | api5 | property | `prop Int16 type` | 55 | Подтверждено | перечень интерфейса |
| `ksEntity.GetDefinition` | api5 | method | `Object GetDefinition()` | 42 | Подтверждено | перечень интерфейса |
| `ksChamferDefinition.SetChamferParam` | api5 | method | `Boolean SetChamferParam(Boolean transfer, Double distance1, Double dis` | 2 | Подтверждено | перечень интерфейса |
| `ksEntity.Update` | api5 | method | `Boolean Update()` | 10 | Подтверждено | перечень интерфейса |
| `IColorParam7.Color` | api7 | property | `prop Int32 Color` | 2 | Подтверждено | перечень интерфейса |
| `IColorParam7.UseColor` | api7 | property | `prop ksUseColorEnum UseColor` | 3 | Подтверждено | перечень интерфейса |
| `IColorParam7.Ambient` | api7 | property | `prop Double Ambient` | 2 | Подтверждено | перечень интерфейса |
| `IColorParam7.Diffuse` | api7 | property | `prop Double Diffuse` | 2 | Подтверждено | перечень интерфейса |
| `IColorParam7.Specularity` | api7 | property | `prop Double Specularity` | 2 | Подтверждено | перечень интерфейса |
| `IColorParam7.Shininess` | api7 | property | `prop Double Shininess` | 2 | Подтверждено | перечень интерфейса |
| `IColorParam7.Transparency` | api7 | property | `prop Double Transparency` | 2 | Подтверждено | перечень интерфейса |
| `IColorParam7.Emission` | api7 | property | `prop Double Emission` | 2 | Подтверждено | перечень интерфейса |
| `IModelContainer.CopiesGeometry` | api7 | property | `prop CopiesGeometry CopiesGeometry` | 3 | Подтверждено | перечень интерфейса |
| `ICopiesGeometry.Add` | api7 | method | `CopyGeometry Add()` | 1 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.ContextObjects` | api7 | property | `prop Boolean ContextObjects` | 2 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.IsSuitableObject` | api7 | method | `Boolean IsSuitableObject(IModelObject Object)` | 1 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.GetExternalLocalCooordinateSystem` | api7 | method | `LocalCoordinateSystem GetExternalLocalCooordinateSystem(IKompasDocumen` | 1 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.AddInitialObjectsFromExternalDocument` | api7 | method | `Boolean AddInitialObjectsFromExternalDocument(IKompasDocument3D Extern` | 1 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.WatchForSourceChange` | api7 | property | `prop Boolean WatchForSourceChange` | 2 | Подтверждено | перечень интерфейса |
| `ICopiesGeometry.Count` | api7 | property | `prop Int32 Count` | 3 | Подтверждено | перечень интерфейса |
| `ICopiesGeometry.CopyGeometry` | api7 | property | `prop CopyGeometry CopyGeometry` | 2 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.DocumentFileName` | api7 | property | `prop String DocumentFileName` | 2 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.MirrorCopy` | api7 | property | `prop Boolean MirrorCopy` | 1 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.ByCollectionGeometry` | api7 | property | `prop Boolean ByCollectionGeometry` | 1 | Подтверждено | перечень интерфейса |
| `ICopyGeometry.Synhronise` | api7 | method | `Boolean Synhronise()` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.GetPart` | api5 | method | `Object GetPart(Int32 type)` | 5 | Подтверждено | перечень интерфейса |
| `ksPart.BodyCollection` | api5 | method | `Object BodyCollection()` | 15 | Подтверждено | перечень интерфейса |
| `ksBodyCollection.refresh` | api5 | method | `Boolean refresh()` | 12 | Подтверждено | перечень интерфейса |
| `ISurfaceContainer.FaceRemovers` | api7 | property | `prop FaceRemovers FaceRemovers` | 1 | Подтверждено | перечень интерфейса |
| `IFaceRemover.Faces` | api7 | property | `prop Object Faces` | 1 | Подтверждено | перечень интерфейса |
| `IFaceRemover.SaveBody` | api7 | property | `prop Boolean SaveBody` | 1 | Подтверждено | перечень интерфейса |
| `IDismantleParameters.DismantleStepsCount` | api7 | property | `prop Int32 DismantleStepsCount` | 5 | Подтверждено | перечень интерфейса |
| `IDismantleParameters.DeleteDismantleStep` | api7 | method | `Boolean DeleteDismantleStep(Int32 Index)` | 1 | Подтверждено | перечень интерфейса |
| `IDismantleParameters.ClearDismantleParameters` | api7 | method | `Boolean ClearDismantleParameters()` | 2 | Подтверждено | перечень интерфейса |
| `IDismantleParameters.AddDismantleStep` | api7 | method | `DismantleStep AddDismantleStep()` | 1 | Подтверждено | перечень интерфейса |
| `IDismantleStep.Parts` | api7 | property | `prop Object Parts` | 2 | Подтверждено | перечень интерфейса |
| `IDismantleStep.Distance` | api7 | property | `prop Double Distance` | 1 | Подтверждено | перечень интерфейса |
| `IDismantleStep.DirectionObject` | api7 | property | `prop IModelObject DirectionObject` | 1 | Подтверждено | перечень интерфейса |
| `IDismantleStep.Update` | api7 | method | `Int32 Update()` | 1 | Подтверждено | перечень интерфейса |
| `IDismantleParameters.DismantleStep` | api7 | property | `prop DismantleStep DismantleStep` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.Inclines` | api7 | property | `prop Inclines Inclines` | 2 | Подтверждено | перечень интерфейса |
| `IIncline.Faces` | api7 | property | `prop Object Faces` | 3 | Подтверждено | перечень интерфейса |
| `IIncline.Plane` | api7 | property | `prop IModelObject Plane` | 2 | Подтверждено | перечень интерфейса |
| `IIncline.Angle` | api7 | property | `prop Double Angle` | 4 | Подтверждено | перечень интерфейса |
| `IIncline.Direction` | api7 | property | `prop Boolean Direction` | 4 | Подтверждено | перечень интерфейса |
| `IModelContainer.DraftsFromEdges` | api7 | property | `prop DraftsFromEdges DraftsFromEdges` | 2 | Подтверждено | перечень интерфейса |
| `IDraftFromEdges.BaseLine` | api7 | property | `prop Object BaseLine` | 2 | Подтверждено | перечень интерфейса |
| `IDraftFromEdges.DirectionObject` | api7 | property | `prop IModelObject DirectionObject` | 1 | Подтверждено | перечень интерфейса |
| `IDraftFromEdges.SideFace` | api7 | property | `prop IModelObject SideFace` | 1 | Подтверждено | перечень интерфейса |
| `IDraftFromEdges.Angle` | api7 | property | `prop Double Angle` | 4 | Подтверждено | перечень интерфейса |
| `IDraftFromEdges.Reverse` | api7 | property | `prop Boolean Reverse` | 4 | Подтверждено | перечень интерфейса |
| `ksPart.GetMainBody` | api5 | method | `Object GetMainBody()` | 28 | Подтверждено | перечень интерфейса |
| `ksEntity.name` | api5 | property | `prop String name` | 44 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.Roughs` | api7 | property | `prop Roughs Roughs` | 1 | Подтверждено | перечень интерфейса |
| `IRoughParams.SignType` | api7 | property | `prop ksRoughSignEnum SignType` | 2 | Подтверждено | перечень интерфейса |
| `IRoughParams.RoughParamText` | api7 | property | `prop Text RoughParamText` | 2 | Подтверждено | перечень интерфейса |
| `IText.Str` | api7 | property | `prop String Str` | 8 | Подтверждено | перечень интерфейса |
| `IRoughParams.LeaderLength` | api7 | property | `prop Double LeaderLength` | 1 | Подтверждено | перечень интерфейса |
| `IRoughParams.LeaderAngle` | api7 | property | `prop Double LeaderAngle` | 1 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.Bases` | api7 | property | `prop Bases Bases` | 1 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.Tolerances` | api7 | property | `prop Tolerances Tolerances` | 1 | Подтверждено | перечень интерфейса |
| `IBranchs.X0` | api7 | property | `prop Double X0` | 2 | Подтверждено | перечень интерфейса |
| `IBranchs.Y0` | api7 | property | `prop Double Y0` | 2 | Подтверждено | перечень интерфейса |
| `IBranchs.AddBranchByPoint` | api7 | method | `Boolean AddBranchByPoint(Int32 Index, Double X, Double Y)` | 1 | Подтверждено | перечень интерфейса |
| `IToleranceParam.Sign` | api7 | property | `prop Int32 Sign` | 2 | Подтверждено | перечень интерфейса |
| `IToleranceParam.Value` | api7 | property | `prop String Value` | 2 | Подтверждено | перечень интерфейса |
| `IToleranceParam.PrefixSign` | api7 | property | `prop ksTolerancePrefixSignEnum PrefixSign` | 1 | Подтверждено | перечень интерфейса |
| `IToleranceParam.SuffixSign` | api7 | property | `prop ksToleranceSuffixSignEnum SuffixSign` | 1 | Подтверждено | перечень интерфейса |
| `IKompasAPIObject.Reference` | api7 | property | `prop Int32 Reference` | 3 | Подтверждено | перечень интерфейса |
| `IViews.Count` | api7 | property | `prop Int32 Count` | 15 | Подтверждено | перечень интерфейса |
| `IViews.get_View` | api7 | method | `IView get_View(Object Index)` | 10 | Подтверждено | перечень интерфейса |
| `IView.Number` | api7 | property | `prop Int32 Number` | 12 | Подтверждено | перечень интерфейса |
| `IView.X` | api7 | property | `prop Double X` | 9 | Подтверждено | перечень интерфейса |
| `IView.Y` | api7 | property | `prop Double Y` | 9 | Подтверждено | перечень интерфейса |
| `IView.Scale` | api7 | property | `prop Double Scale` | 9 | Подтверждено | перечень интерфейса |
| `IView.Angle` | api7 | property | `prop Double Angle` | 5 | Подтверждено | перечень интерфейса |
| `IDrawingObject.DrawingObjectType` | api7 | property | `prop DrawingObjectTypeEnum DrawingObjectType` | 2 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.get_Objects` | api7 | method | `Object get_Objects(Object ObjType)` | 2 | Подтверждено | перечень интерфейса |
| `KompasObject.GetParamStruct` | api5 | method | `Object GetParamStruct(Int16 structType)` | 6 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksGetObjGabaritRect` | api5 | method | `Int32 ksGetObjGabaritRect(Int32 p, Object par)` | 3 | Подтверждено | имя файла страницы |
| `ksRectParam.GetpBot` | api5 | method | `Object GetpBot()` | 4 | Подтверждено | перечень интерфейса |
| `ksRectParam.GetpTop` | api5 | method | `Object GetpTop()` | 4 | Подтверждено | перечень интерфейса |
| `ksMathPointParam.x` | api5 | property | `prop Double x` | 4 | Подтверждено | групповая страница |
| `ksMathPointParam.y` | api5 | property | `prop Double y` | 4 | Подтверждено | групповая страница |
| `ILineSegment.X1` | api7 | property | `prop Double X1` | 6 | Подтверждено | перечень интерфейса |
| `ILineSegment.Y1` | api7 | property | `prop Double Y1` | 6 | Подтверждено | перечень интерфейса |
| `ILineSegment.X2` | api7 | property | `prop Double X2` | 6 | Подтверждено | перечень интерфейса |
| `ILineSegment.Y2` | api7 | property | `prop Double Y2` | 6 | Подтверждено | перечень интерфейса |
| `ICircle.Xc` | api7 | property | `prop Double Xc` | 2 | Подтверждено | перечень интерфейса |
| `ICircle.Yc` | api7 | property | `prop Double Yc` | 2 | Подтверждено | перечень интерфейса |
| `ICircle.Radius` | api7 | property | `prop Double Radius` | 4 | Подтверждено | перечень интерфейса |
| `IArc.Xc` | api7 | property | `prop Double Xc` | 2 | Подтверждено | перечень интерфейса |
| `IArc.Yc` | api7 | property | `prop Double Yc` | 2 | Подтверждено | перечень интерфейса |
| `IArc.Radius` | api7 | property | `prop Double Radius` | 3 | Подтверждено | перечень интерфейса |
| `INurbs.PointsCount` | api7 | property | `prop Int32 PointsCount` | 2 | Подтверждено | перечень интерфейса |
| `INurbs.GetPoint` | api7 | method | `Boolean GetPoint(Int32 Index, Double& X, Double& Y, Double& Weight)` | 2 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.LineDimensions` | api7 | property | `prop LineDimensions LineDimensions` | 6 | Подтверждено | перечень интерфейса |
| `ILineDimensions.Count` | api7 | property | `prop Int32 Count` | 4 | Подтверждено | перечень интерфейса |
| `ILineDimensions.get_LineDimension` | api7 | method | `LineDimension get_LineDimension(Object Index)` | 3 | Подтверждено | перечень интерфейса |
| `ILineDimension.X3` | api7 | property | `prop Double X3` | 4 | Подтверждено | перечень интерфейса |
| `ILineDimension.Y3` | api7 | property | `prop Double Y3` | 4 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.RadialDimensions` | api7 | property | `prop RadialDimensions RadialDimensions` | 5 | Подтверждено | перечень интерфейса |
| `IRadialDimensions.Count` | api7 | property | `prop Int32 Count` | 4 | Подтверждено | перечень интерфейса |
| `IRadialDimensions.get_RadialDimension` | api7 | method | `RadialDimension get_RadialDimension(Object Index)` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionParams.TextType` | api7 | property | `prop ksDimensionTextTypeEnum TextType` | 6 | Подтверждено | перечень интерфейса |
| `IRadialDimension.ShelfX` | api7 | property | `prop Double ShelfX` | 3 | Подтверждено | перечень интерфейса |
| `IRadialDimension.ShelfY` | api7 | property | `prop Double ShelfY` | 3 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.DiametralDimensions` | api7 | property | `prop DiametralDimensions DiametralDimensions` | 4 | Подтверждено | перечень интерфейса |
| `IDiametralDimensions.Count` | api7 | property | `prop Int32 Count` | 3 | Подтверждено | перечень интерфейса |
| `IDiametralDimensions.get_DiametralDimension` | api7 | method | `DiametralDimension get_DiametralDimension(Object Index)` | 2 | Подтверждено | перечень интерфейса |
| `IDimensionTextTwin.get_Width` | adapter-twins | method | `Double get_Width()` | 3 | не проверено | - |
| `IDimensionTextTwin.get_Height` | adapter-twins | method | `Double get_Height()` | 2 | не проверено | - |
| `ILineDimension.X1` | api7 | property | `prop Double X1` | 3 | Подтверждено | перечень интерфейса |
| `ILineDimension.Y1` | api7 | property | `prop Double Y1` | 3 | Подтверждено | перечень интерфейса |
| `ILineDimension.X2` | api7 | property | `prop Double X2` | 3 | Подтверждено | перечень интерфейса |
| `ILineDimension.Y2` | api7 | property | `prop Double Y2` | 3 | Подтверждено | перечень интерфейса |
| `IRadialDimension.Xc` | api7 | property | `prop Double Xc` | 2 | Подтверждено | перечень интерфейса |
| `IDiametralDimension.Xc` | api7 | property | `prop Double Xc` | 2 | Подтверждено | перечень интерфейса |
| `IRadialDimension.Yc` | api7 | property | `prop Double Yc` | 2 | Подтверждено | перечень интерфейса |
| `IDiametralDimension.Yc` | api7 | property | `prop Double Yc` | 2 | Подтверждено | перечень интерфейса |
| `IDiametralDimension.Angle` | api7 | property | `prop Double Angle` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksGetShelfPoint` | api5 | method | `Boolean ksGetShelfPoint(Int32 p, Int32 index, Double& x, Double& y, In` | 1 | Подтверждено | перечень интерфейса |
| `IDimensionText.NominalText` | api7 | property | `prop TextLine NominalText` | 3 | Подтверждено | перечень интерфейса |
| `ITextLine.Str` | api7 | property | `prop String Str` | 7 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksGetViewReference` | api5 | method | `Int32 ksGetViewReference(Int32 number)` | 2 | Подтверждено | имя файла страницы |
| `KompasObject.GetIterator` | api5 | method | `Object GetIterator()` | 1 | Подтверждено | перечень интерфейса |
| `ksIterator.ksCreateIterator` | api5 | method | `Boolean ksCreateIterator(Int32 tipSeartch, Int32 parent)` | 1 | Подтверждено | перечень интерфейса |
| `ksIterator.ksMoveIterator` | api5 | method | `Int32 ksMoveIterator(String ksMoveIterator)` | 1 | Подтверждено | перечень интерфейса |
| `ksIterator.ksDeleteIterator` | api5 | method | `Int32 ksDeleteIterator()` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.TransferReference` | api5 | method | `Object TransferReference(Int32 obj, Int32 docRef)` | 1 | Подтверждено | имя файла страницы |
| `IViews.AddStandartViews` | api7 | method | `Boolean AddStandartViews(String FileName, String ProjectionName, Objec` | 3 | Подтверждено | перечень интерфейса |
| `IView.Reference` | api7 | property | `prop Int32 Reference` | 6 | Подтверждено | перечень интерфейса |
| `IAssociationView.ProjectionLink` | api7 | property | `prop Boolean ProjectionLink` | 6 | Подтверждено | перечень интерфейса |
| `IKompasDocument2D1.RebuildDocument` | api7 | method | `Boolean RebuildDocument()` | 1 | Подтверждено | перечень интерфейса |
| `ISymbols2DContainer.AngleDimensions` | api7 | property | `prop AngleDimensions AngleDimensions` | 2 | Подтверждено | перечень интерфейса |
| `IAngleDimensions.Count` | api7 | property | `prop Int32 Count` | 2 | Подтверждено | перечень интерфейса |
| `ILineDimension.DrawingObjectType` | api7 | property | `prop DrawingObjectTypeEnum DrawingObjectType` | 1 | Подтверждено | перечень интерфейса |
| `ILineDimension.Valid` | api7 | property | `prop Boolean Valid` | 2 | Подтверждено | перечень интерфейса |
| `IRadialDimension.DrawingObjectType` | api7 | property | `prop DrawingObjectTypeEnum DrawingObjectType` | 1 | Подтверждено | перечень интерфейса |
| `IRadialDimension.Valid` | api7 | property | `prop Boolean Valid` | 1 | Подтверждено | перечень интерфейса |
| `IRadialDimension.Radius` | api7 | property | `prop Double Radius` | 1 | Подтверждено | перечень интерфейса |
| `IDiametralDimension.DrawingObjectType` | api7 | property | `prop DrawingObjectTypeEnum DrawingObjectType` | 1 | Подтверждено | перечень интерфейса |
| `IDiametralDimension.Valid` | api7 | property | `prop Boolean Valid` | 1 | Подтверждено | перечень интерфейса |
| `IDiametralDimension.Radius` | api7 | property | `prop Double Radius` | 1 | Подтверждено | перечень интерфейса |
| `IAngleDimensions.get_AngleDimension` | api7 | method | `IAngleDimension get_AngleDimension(Object Index)` | 1 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Xc` | api7 | property | `prop Double Xc` | 3 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Yc` | api7 | property | `prop Double Yc` | 3 | Подтверждено | перечень интерфейса |
| `IAngleDimension.X3` | api7 | property | `prop Double X3` | 4 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Y3` | api7 | property | `prop Double Y3` | 4 | Подтверждено | перечень интерфейса |
| `IDimensionText.NominalValue` | api7 | property | `prop Double NominalValue` | 5 | Подтверждено | перечень интерфейса |
| `IAngleDimension.DrawingObjectType` | api7 | property | `prop DrawingObjectTypeEnum DrawingObjectType` | 1 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Valid` | api7 | property | `prop Boolean Valid` | 2 | Подтверждено | перечень интерфейса |
| `IAngleDimension.X1` | api7 | property | `prop Double X1` | 4 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Y1` | api7 | property | `prop Double Y1` | 4 | Подтверждено | перечень интерфейса |
| `IAngleDimension.X2` | api7 | property | `prop Double X2` | 3 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Y2` | api7 | property | `prop Double Y2` | 3 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `IDimensionParams.ShelfAngle` | api7 | property | `prop Double ShelfAngle` | 2 | Подтверждено | перечень интерфейса |
| `IDimensionParams.ShelfLength` | api7 | property | `prop Double ShelfLength` | 2 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Radius` | api7 | property | `prop Double Radius` | 1 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Angle1` | api7 | property | `prop Double Angle1` | 2 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Angle2` | api7 | property | `prop Double Angle2` | 1 | Подтверждено | перечень интерфейса |
| `IAngleDimension.Direction` | api7 | property | `prop Boolean Direction` | 1 | Подтверждено | перечень интерфейса |
| `IStamp.get_Text` | api7 | method | `Text get_Text(Int32 Id)` | 2 | Подтверждено | перечень интерфейса |
| `IStamp.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ITechnicalDemand.Text` | api7 | property | `prop Text Text` | 3 | Подтверждено | перечень интерфейса |
| `ITechnicalDemand.AutoPlacement` | api7 | property | `prop Boolean AutoPlacement` | 3 | Подтверждено | перечень интерфейса |
| `ITechnicalDemand.BlocksGabarits` | api7 | property | `prop Object BlocksGabarits` | 3 | Подтверждено | перечень интерфейса |
| `ITechnicalDemand.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `ITechnicalDemand.IsCreated` | api7 | property | `prop Boolean IsCreated` | 2 | Подтверждено | перечень интерфейса |
| `IStampTwin.get_TablesGabarits` | adapter-twins | method | `Object get_TablesGabarits()` | 1 | не проверено | - |
| `IConverter.GetFilter` | api7 | method | `String GetFilter(Int32 DocType, Boolean SaveAs, Int32& Command)` | 2 | Подтверждено | перечень интерфейса |
| `IConverter.Convert` | api7 | method | `Int32 Convert(String InputFile, String Outfile, Int32 Command, Boolean` | 2 | Подтверждено | перечень интерфейса |
| `KompasObject.ActiveDocument3D` | api5 | method | `Object ActiveDocument3D()` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.Document2D` | api5 | method | `Object Document2D()` | 3 | Подтверждено | перечень интерфейса |
| `IApplication.Documents` | api7 | property | `prop Documents Documents` | 2 | Подтверждено | перечень интерфейса |
| `IKompasDocument.PathName` | api7 | property | `prop String PathName` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument.DocumentType` | api7 | property | `prop DocumentTypeEnum DocumentType` | 3 | Подтверждено | перечень интерфейса |
| `IView.ViewType` | api7 | property | `prop LtViewType ViewType` | 6 | Подтверждено | перечень интерфейса |
| `IView.Name` | api7 | property | `prop String Name` | 5 | Подтверждено | перечень интерфейса |
| `IAssociationView.SourceFileName` | api7 | property | `prop String SourceFileName` | 2 | Подтверждено | перечень интерфейса |
| `IAssociationView.ProjectionName` | api7 | property | `prop String ProjectionName` | 3 | Подтверждено | перечень интерфейса |
| `IAssociationView.HiddenLinesVisible` | api7 | property | `prop Boolean HiddenLinesVisible` | 3 | Подтверждено | перечень интерфейса |
| `IAssociationView.CenterLinesVisible` | api7 | property | `prop Boolean CenterLinesVisible` | 1 | Подтверждено | перечень интерфейса |
| `IView.ObjectCount` | api7 | property | `prop Int32 ObjectCount` | 3 | Подтверждено | перечень интерфейса |
| `IAssociationView.Section` | api7 | property | `prop Boolean Section` | 3 | Подтверждено | перечень интерфейса |
| `IView.Valid` | api7 | property | `prop Boolean Valid` | 1 | Подтверждено | перечень интерфейса |
| `ILayoutSheets.Count` | api7 | property | `prop Int32 Count` | 3 | Подтверждено | перечень интерфейса |
| `IText.Count` | api7 | property | `prop Int32 Count` | 1 | Подтверждено | перечень интерфейса |
| `IText.get_TextLine` | api7 | method | `TextLine get_TextLine(Int32 Index)` | 1 | Подтверждено | перечень интерфейса |
| `ITextLine.Count` | api7 | property | `prop Int32 Count` | 1 | Подтверждено | перечень интерфейса |
| `ITextLine.get_TextItem` | api7 | method | `TextItem get_TextItem(Int32 Index)` | 1 | Подтверждено | перечень интерфейса |
| `ITextItem.ItemType` | api7 | property | `prop ksTextItemEnum ItemType` | 1 | Подтверждено | перечень интерфейса |
| `ITechnicalDemand.BlocksStartLineNumbers` | api7 | property | `prop Object BlocksStartLineNumbers` | 1 | Подтверждено | перечень интерфейса |
| `ILayoutSheet.GetPlaceInsideFrames` | api7 | method | `Boolean GetPlaceInsideFrames(Double& Left, Double& Top, Double& Right,` | 2 | Подтверждено | перечень интерфейса |
| `ILayoutSheet.Format` | api7 | property | `prop SheetFormat Format` | 2 | Подтверждено | перечень интерфейса |
| `ISheetFormat.Format` | api7 | property | `prop ksDocumentFormatEnum Format` | 2 | Подтверждено | перечень интерфейса |
| `ISheetFormat.VerticalOrientation` | api7 | property | `prop Boolean VerticalOrientation` | 2 | Подтверждено | перечень интерфейса |
| `ISheetFormat.FormatMultiplicity` | api7 | property | `prop Int32 FormatMultiplicity` | 2 | Подтверждено | перечень интерфейса |
| `ISheetFormat.FormatWidth` | api7 | property | `prop Double FormatWidth` | 2 | Подтверждено | перечень интерфейса |
| `ISheetFormat.FormatHeight` | api7 | property | `prop Double FormatHeight` | 2 | Подтверждено | перечень интерфейса |
| `ILayoutSheet.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IDimensionText.AutoNominalValue` | api7 | property | `prop Boolean AutoNominalValue` | 1 | Подтверждено | перечень интерфейса |
| `IDimensionTextTwin.get_SignText` | adapter-twins | method | `TextLine get_SignText()` | 1 | не проверено | - |
| `IDimensionText.Prefix` | api7 | property | `prop TextLine Prefix` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.Suffix` | api7 | property | `prop TextLine Suffix` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.DeviationType` | api7 | property | `prop ksDimensionDeviationEnum DeviationType` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.Sign` | api7 | property | `prop Int32 Sign` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.Tolerance` | api7 | property | `prop String Tolerance` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.ToleranceOn` | api7 | property | `prop Boolean ToleranceOn` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.DeviationOn` | api7 | property | `prop Boolean DeviationOn` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.HighDeviationValue` | api7 | property | `prop Double HighDeviationValue` | 1 | Подтверждено | перечень интерфейса |
| `IDimensionText.LowDeviationValue` | api7 | property | `prop Double LowDeviationValue` | 1 | Подтверждено | перечень интерфейса |
| `IDimensionText.Accuracy` | api7 | property | `prop ksAccuracyEnum Accuracy` | 3 | Подтверждено | перечень интерфейса |
| `IDimensionText.InitDeviations` | api7 | method | `Boolean InitDeviations(Double HighDeviationValue, Double LowDeviationV` | 1 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.GetVertex` | api5 | method | `Object GetVertex(Boolean start)` | 8 | Подтверждено | перечень интерфейса |
| `ksVertexDefinition.GetPoint` | api5 | method | `Boolean GetPoint(Double& x, Double& y, Double& z)` | 5 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.IsStraight` | api5 | method | `Boolean IsStraight()` | 3 | Подтверждено | перечень интерфейса |
| `ksFaceCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 21 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.EdgeCollection` | api5 | method | `Object EdgeCollection()` | 6 | Подтверждено | перечень интерфейса |
| `ksEdgeCollection.GetCount` | api5 | method | `Int32 GetCount()` | 10 | Подтверждено | перечень интерфейса |
| `ksEdgeCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 10 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.GetSurface` | api5 | method | `Object GetSurface()` | 13 | Подтверждено | перечень интерфейса |
| `ksSurface.GetSurfaceParam` | api5 | method | `Object GetSurfaceParam()` | 12 | Подтверждено | перечень интерфейса |
| `ksCylinderParam.GetPlacement` | api5 | method | `Object GetPlacement()` | 5 | Подтверждено | перечень интерфейса |
| `ksPlacement.GetOrigin` | api5 | method | `Boolean GetOrigin(Double& x, Double& y, Double& z)` | 12 | Подтверждено | перечень интерфейса |
| `ksPlacement.GetVector` | api5 | method | `Boolean GetVector(Int32 type, Double& x, Double& y, Double& z)` | 8 | Подтверждено | перечень интерфейса |
| `ksCylinderParam.radius` | api5 | property | `prop Double radius` | 9 | Подтверждено | перечень интерфейса |
| `ksPlaneParam.GetPlacement` | api5 | method | `Object GetPlacement()` | 5 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.GetArea` | api5 | method | `Double GetArea(UInt32 bitVector)` | 5 | Подтверждено | перечень интерфейса |
| `ksSurface.IsCylinder` | api5 | method | `Boolean IsCylinder()` | 6 | Подтверждено | перечень интерфейса |
| `ksCylinderParam.height` | api5 | property | `prop Double height` | 5 | Подтверждено | перечень интерфейса |
| `ksSurface.IsCone` | api5 | method | `Boolean IsCone()` | 1 | Подтверждено | перечень интерфейса |
| `ksConeParam.GetPlacement` | api5 | method | `Object GetPlacement()` | 1 | Подтверждено | перечень интерфейса |
| `ksConeParam.radius` | api5 | property | `prop Double radius` | 1 | Подтверждено | перечень интерфейса |
| `ksConeParam.height` | api5 | property | `prop Double height` | 1 | Подтверждено | перечень интерфейса |
| `ksAdditionFormatParam.Init` | api5 | method | `Boolean Init()` | 4 | Подтверждено | перечень интерфейса |
| `ksAdditionFormatParam.format` | api5 | property | `prop Int16 format` | 4 | Подтверждено | перечень интерфейса |
| `ksAdditionFormatParam.SetObjectsOptions` | api5 | method | `Int32 SetObjectsOptions(Int32 option, Int32 set)` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.Create` | api5 | method | `Boolean Create(Boolean invisible, Boolean typeDoc)` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.AdditionFormatParam` | api5 | method | `Object AdditionFormatParam()` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.LoadFromAdditionFormat` | api5 | method | `Boolean LoadFromAdditionFormat(String fileName, Object additionPar)` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.UpdateDocumentParam` | api5 | method | `Boolean UpdateDocumentParam()` | 2 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.GetLength` | api5 | method | `Double GetLength(UInt32 bitVector)` | 5 | Подтверждено | перечень интерфейса |
| `ksPart.RebuildModel` | api5 | method | `Boolean RebuildModel()` | 6 | Подтверждено | перечень интерфейса |
| `ksBaseEvolutionDefinition.sketchShiftType` | api5 | property | `prop Int16 sketchShiftType` | 3 | Подтверждено | перечень интерфейса |
| `ksBossEvolutionDefinition.sketchShiftType` | api5 | property | `prop Int16 sketchShiftType` | 2 | Подтверждено | перечень интерфейса |
| `ILoft.Sketchs` | api7 | property | `prop Object Sketchs` | 3 | Подтверждено | перечень интерфейса |
| `ksBaseLoftDefinition.Sketchs` | api5 | method | `Object Sketchs()` | 3 | Подтверждено | named_name_mismatch |
| `ksBossLoftDefinition.Sketchs` | api5 | method | `Object Sketchs()` | 3 | Подтверждено | named_name_mismatch |
| `ksEntityCollection.Clear` | api5 | method | `Boolean Clear()` | 2 | Подтверждено | перечень интерфейса |
| `ksEntityCollection.Add` | api5 | method | `Boolean Add(Object entity)` | 6 | Подтверждено | перечень интерфейса |
| `ksEntityCollection.refresh` | api5 | method | `Boolean refresh()` | 2 | Подтверждено | перечень интерфейса |
| `ksShellDefinition.thickness` | api5 | property | `prop Double thickness` | 5 | Подтверждено | перечень интерфейса |
| `ksShellDefinition.thinType` | api5 | property | `prop Boolean thinType` | 5 | Подтверждено | перечень интерфейса |
| `ksShellDefinition.FaceArray` | api5 | method | `Object FaceArray()` | 4 | Подтверждено | перечень интерфейса |
| `ksBaseEvolutionDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 3 | Подтверждено | перечень интерфейса |
| `ksBaseEvolutionDefinition.PathPartArray` | api5 | method | `Object PathPartArray()` | 3 | Подтверждено | перечень интерфейса |
| `ksBaseEvolutionDefinition.GetPathLength` | api5 | method | `Double GetPathLength(UInt32 bitVector)` | 2 | Подтверждено | перечень интерфейса |
| `ksBossEvolutionDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 2 | Подтверждено | перечень интерфейса |
| `ksBossEvolutionDefinition.PathPartArray` | api5 | method | `Object PathPartArray()` | 1 | Подтверждено | перечень интерфейса |
| `ksBossEvolutionDefinition.GetPathLength` | api5 | method | `Double GetPathLength(UInt32 bitVector)` | 1 | Подтверждено | перечень интерфейса |
| `ksBaseExtrusionDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 4 | Подтверждено | перечень интерфейса |
| `ksBossExtrusionDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 4 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 4 | Подтверждено | перечень интерфейса |
| `ksBaseExtrusionDefinition.SetSketch` | api5 | method | `Boolean SetSketch(Object sketch)` | 2 | Подтверждено | перечень интерфейса |
| `ksBossExtrusionDefinition.SetSketch` | api5 | method | `Boolean SetSketch(Object sketch)` | 2 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.SetSketch` | api5 | method | `Boolean SetSketch(Object sketch)` | 2 | Подтверждено | перечень интерфейса |
| `ksBaseExtrusionDefinition.directionType` | api5 | property | `prop Int16 directionType` | 2 | Подтверждено | перечень интерфейса |
| `ksBaseExtrusionDefinition.GetSideParam` | api5 | method | `Boolean GetSideParam(Boolean side1, Int16& type, Double& depth, Double` | 1 | Подтверждено | перечень интерфейса |
| `ksBaseExtrusionDefinition.GetThinParam` | api5 | method | `Boolean GetThinParam(Boolean& thin, Int16& thinType, Double& normalThi` | 1 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.directionType` | api5 | property | `prop Int16 directionType` | 2 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.GetSideParam` | api5 | method | `Boolean GetSideParam(Boolean side1, Int16& type, Double& depth, Double` | 1 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.GetThinParam` | api5 | method | `Boolean GetThinParam(Boolean& thin, Int16& thinType, Double& normalThi` | 1 | Подтверждено | перечень интерфейса |
| `ksBaseExtrusionDefinition.SetSideParam` | api5 | method | `Boolean SetSideParam(Boolean side1, Int16 type, Double depth, Double d` | 3 | Подтверждено | перечень интерфейса |
| `ksBossExtrusionDefinition.SetSideParam` | api5 | method | `Boolean SetSideParam(Boolean side1, Int16 type, Double depth, Double d` | 3 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.SetSideParam` | api5 | method | `Boolean SetSideParam(Boolean side1, Int16 type, Double depth, Double d` | 3 | Подтверждено | перечень интерфейса |
| `ksEntity.GetFeature` | api5 | method | `Object GetFeature()` | 7 | Подтверждено | перечень интерфейса |
| `ksFeature.IsValid` | api5 | method | `Boolean IsValid()` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.IsRollBacked` | api5 | method | `Boolean IsRollBacked()` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.objectError` | api5 | property | `prop Int32 objectError` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.updateStamp` | api5 | property | `prop UInt32 updateStamp` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.GetOwnerFeature` | api5 | method | `Object GetOwnerFeature()` | 1 | Подтверждено | перечень интерфейса |
| `ksEntity.excluded` | api5 | property | `prop Boolean excluded` | 1 | Подтверждено | перечень интерфейса |
| `ksFilletDefinition.radius` | api5 | property | `prop Double radius` | 3 | Подтверждено | перечень интерфейса |
| `ksFilletDefinition.tangent` | api5 | property | `prop Boolean tangent` | 2 | Подтверждено | перечень интерфейса |
| `ksFilletDefinition.array` | api5 | method | `Object array()` | 3 | Подтверждено | перечень интерфейса |
| `IModelObject.Reference` | api7 | property | `prop Int32 Reference` | 2 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.IsLineSeg` | api5 | method | `Boolean IsLineSeg()` | 2 | Подтверждено | перечень интерфейса |
| `IModelContainer.Fillets` | api7 | property | `prop Fillets Fillets` | 6 | Подтверждено | перечень интерфейса |
| `IFillet.BaseObjects` | api7 | property | `prop Object BaseObjects` | 4 | Подтверждено | перечень интерфейса |
| `IFillet.Radius1` | api7 | property | `prop Double Radius1` | 3 | Подтверждено | перечень интерфейса |
| `IFillet.VariableRadiusOn` | api7 | property | `prop Boolean VariableRadiusOn` | 2 | Подтверждено | перечень интерфейса |
| `IFillet.VariableRadiusBuildingType` | api7 | property | `prop ksVariableRadiusBuildingTypeEnum VariableRadiusBuildingType` | 1 | Подтверждено | перечень интерфейса |
| `IFillet.Update` | api7 | method | `Boolean Update()` | 3 | Подтверждено | перечень интерфейса |
| `IModelContainer.FullFillets` | api7 | property | `prop FullFillets FullFillets` | 7 | Подтверждено | перечень интерфейса |
| `IFullFillet.Side1Faces` | api7 | property | `prop Object Side1Faces` | 2 | Подтверждено | перечень интерфейса |
| `IFullFillet.Side2Faces` | api7 | property | `prop Object Side2Faces` | 2 | Подтверждено | перечень интерфейса |
| `IFullFillet.CenterFaces` | api7 | property | `prop Object CenterFaces` | 2 | Подтверждено | перечень интерфейса |
| `IFullFillet.Tangent` | api7 | property | `prop Boolean Tangent` | 2 | Подтверждено | перечень интерфейса |
| `IFullFillet.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IFace.Reference` | api7 | property | `prop Int32 Reference` | 2 | Подтверждено | перечень интерфейса |
| `IEdge.GetPoint` | api7 | method | `Boolean GetPoint(Boolean Start, Double& X, Double& Y, Double& Z)` | 4 | Подтверждено | перечень интерфейса |
| `IEdge.GetLength` | api7 | method | `Double GetLength(ksLengthUnitsEnum BitVector)` | 2 | Подтверждено | перечень интерфейса |
| `IFace.IsPlanar` | api7 | property | `prop Boolean IsPlanar` | 1 | Подтверждено | перечень интерфейса |
| `IFace.GetArea` | api7 | method | `Double GetArea(ksLengthUnitsEnum Unit)` | 1 | Подтверждено | перечень интерфейса |
| `IFace.MathSurface` | api7 | property | `prop MathSurface3D MathSurface` | 2 | Подтверждено | перечень интерфейса |
| `IMathSurface3D.ParamUMin` | api7 | property | `prop Double ParamUMin` | 6 | Подтверждено | имя файла страницы |
| `IMathSurface3D.ParamUMax` | api7 | property | `prop Double ParamUMax` | 5 | Подтверждено | имя файла страницы |
| `IMathSurface3D.ParamVMin` | api7 | property | `prop Double ParamVMin` | 6 | Подтверждено | имя файла страницы |
| `IMathSurface3D.ParamVMax` | api7 | property | `prop Double ParamVMax` | 5 | Подтверждено | имя файла страницы |
| `IMathSurface3D.GetPoint` | api7 | method | `Boolean GetPoint(Double ParamU, Double ParamV, Double& X, Double& Y, D` | 6 | Подтверждено | перечень интерфейса |
| `IMathSurface3D.GetNormal` | api7 | method | `Boolean GetNormal(Double ParamU, Double ParamV, Double& X, Double& Y, ` | 2 | Подтверждено | перечень интерфейса |
| `IFillet.AddVariableRadius` | api7 | method | `Boolean AddVariableRadius(IModelObject PointObject, Double Radius, Dou` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.IsConnectedWith` | api5 | method | `Boolean IsConnectedWith(Object faceDefinition)` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.ConnectedFaceCollection` | api5 | method | `Object ConnectedFaceCollection()` | 1 | Подтверждено | перечень интерфейса |
| `IFullFillet.Owner` | api7 | property | `prop IFeature7 Owner` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument2D.ViewsAndLayersManager` | api7 | property | `prop ViewsAndLayersManager ViewsAndLayersManager` | 3 | Подтверждено | перечень интерфейса |
| `IKompasDocument2D.SaveAs` | api7 | method | `Void SaveAs(String PathName)` | 2 | Подтверждено | перечень интерфейса |
| `IViewProjectionManager.Add` | api7 | method | `ViewProjection7 Add()` | 1 | Подтверждено | перечень интерфейса |
| `IViewProjection7.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `IViewProjection7.SetMatrix3D` | api7 | method | `Boolean SetMatrix3D(Object Matrix3D)` | 1 | Подтверждено | перечень интерфейса |
| `IViewProjection7.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IViewProjectionManager.ViewProjection` | api7 | property | `prop ViewProjection7 ViewProjection` | 1 | Подтверждено | перечень интерфейса |
| `IAssociationView.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `ksSurface.GetParamUMin` | api5 | method | `Double GetParamUMin()` | 2 | Подтверждено | перечень интерфейса |
| `ksSurface.GetParamUMax` | api5 | method | `Double GetParamUMax()` | 2 | Подтверждено | перечень интерфейса |
| `ksSurface.GetParamVMin` | api5 | method | `Double GetParamVMin()` | 2 | Подтверждено | перечень интерфейса |
| `ksSurface.GetParamVMax` | api5 | method | `Double GetParamVMax()` | 2 | Подтверждено | перечень интерфейса |
| `ksSurface.GetPoint` | api5 | method | `Boolean GetPoint(Double paramU, Double paramV, Double& x, Double& y, D` | 1 | Подтверждено | перечень интерфейса |
| `ksBody.GetGabarit` | api5 | method | `Boolean GetGabarit(Double& x1, Double& y1, Double& z1, Double& x2, Dou` | 5 | Подтверждено | перечень интерфейса |
| `ksPart.NewEntity` | api5 | method | `Object NewEntity(Int16 objType)` | 7 | Подтверждено | перечень интерфейса |
| `ksSketchDefinition.SetPlane` | api5 | method | `Boolean SetPlane(Object plane)` | 2 | Подтверждено | перечень интерфейса |
| `ksEntity.Create` | api5 | method | `Boolean Create()` | 8 | Подтверждено | перечень интерфейса |
| `ksSketchDefinition.GetPlane` | api5 | method | `Object GetPlane()` | 8 | Подтверждено | перечень интерфейса |
| `ksPlaneOffsetDefinition.GetPlane` | api5 | method | `Object GetPlane()` | 2 | Подтверждено | перечень интерфейса |
| `ksPlaneOffsetDefinition.offset` | api5 | property | `prop Double offset` | 3 | Подтверждено | перечень интерфейса |
| `ksPlaneOffsetDefinition.direction` | api5 | property | `prop Boolean direction` | 2 | Подтверждено | перечень интерфейса |
| `ksPlaneOffsetDefinition.SetPlane` | api5 | method | `Boolean SetPlane(Object plane)` | 1 | Подтверждено | перечень интерфейса |
| `ksSketchDefinition.BeginEdit` | api5 | method | `Object BeginEdit()` | 1 | Подтверждено | перечень интерфейса |
| `ksSketchDefinition.EndEdit` | api5 | method | `Boolean EndEdit()` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksLineSeg` | api5 | method | `Int32 ksLineSeg(Double x1, Double y1, Double x2, Double y2, Int32 styl` | 5 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksPoint` | api5 | method | `Int32 ksPoint(Double x, Double y, Int32 style)` | 1 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksCircle` | api5 | method | `Int32 ksCircle(Double xc, Double yc, Double rad, Int32 style)` | 1 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksArcByPoint` | api5 | method | `Int32 ksArcByPoint(Double xc, Double yc, Double rad, Double x1, Double` | 1 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksArcByAngle` | api5 | method | `Int32 ksArcByAngle(Double xc, Double yc, Double rad, Double f1, Double` | 1 | Подтверждено | имя файла страницы |
| `KompasObject.GetDynamicArray` | api5 | method | `Object GetDynamicArray(Int32 type)` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksPolylineByParam` | api5 | method | `Int32 ksPolylineByParam(Object par)` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksBezier` | api5 | method | `Int32 ksBezier(Int16 closed, Int32 style)` | 1 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksBezierPoint` | api5 | method | `Int32 ksBezierPoint(Object par)` | 1 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksEndObj` | api5 | method | `Int32 ksEndObj()` | 1 | Подтверждено | имя файла страницы |
| `ksSketchDefinition.GetSurface` | api5 | method | `Object GetSurface()` | 1 | Подтверждено | перечень интерфейса |
| `ksSurface.IsPlane` | api5 | method | `Boolean IsPlane()` | 2 | Подтверждено | перечень интерфейса |
| `ksFaceCollection.refresh` | api5 | method | `Boolean refresh()` | 1 | Подтверждено | перечень интерфейса |
| `ksBossExtrusionDefinition.chooseType` | api5 | property | `prop Int32 chooseType` | 2 | Подтверждено | перечень интерфейса |
| `ksBossExtrusionDefinition.ChooseBodies` | api5 | method | `Object ChooseBodies()` | 1 | Подтверждено | перечень интерфейса |
| `ksBossExtrusionDefinition.directionType` | api5 | property | `prop Int16 directionType` | 1 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.chooseType` | api5 | property | `prop Int32 chooseType` | 2 | Подтверждено | перечень интерфейса |
| `ksCutExtrusionDefinition.ChooseBodies` | api5 | method | `Object ChooseBodies()` | 1 | Подтверждено | перечень интерфейса |
| `ksChooseBodies.ChooseBodiesType` | api5 | property | `prop Int32 ChooseBodiesType` | 1 | Подтверждено | перечень интерфейса |
| `ksChooseBodies.BodyCollection` | api5 | method | `Object BodyCollection()` | 1 | Подтверждено | перечень интерфейса |
| `ksBodyCollection.Add` | api5 | method | `Boolean Add(Object body)` | 1 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.GetEntity` | api5 | method | `Object GetEntity()` | 1 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.GetOwnerEntity` | api5 | method | `Object GetOwnerEntity()` | 1 | Подтверждено | перечень интерфейса |
| `ksChamferDefinition.array` | api5 | method | `Object array()` | 1 | Подтверждено | перечень интерфейса |
| `ksChamferDefinition.GetChamferParam` | api5 | method | `Boolean GetChamferParam(Boolean& transfer, Double& distance1, Double& ` | 1 | Подтверждено | перечень интерфейса |
| `IBody7.Hidden` | api7 | property | `prop Boolean Hidden` | 3 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.IsPlanar` | api5 | method | `Boolean IsPlanar()` | 3 | Подтверждено | перечень интерфейса |
| `ksSurface.GetNormal` | api5 | method | `Boolean GetNormal(Double paramU, Double paramV, Double& x, Double& y, ` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.normalOrientation` | api5 | property | `prop Boolean normalOrientation` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.IsCylinder` | api5 | method | `Boolean IsCylinder()` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.IsCone` | api5 | method | `Boolean IsCone()` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.IsSphere` | api5 | method | `Boolean IsSphere()` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.IsTorus` | api5 | method | `Boolean IsTorus()` | 1 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.IsCircle` | api5 | method | `Boolean IsCircle()` | 1 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.IsArc` | api5 | method | `Boolean IsArc()` | 1 | Подтверждено | перечень интерфейса |
| `ksEdgeDefinition.GetCurve3D` | api5 | method | `Object GetCurve3D()` | 1 | Подтверждено | перечень интерфейса |
| `ksCurve3D.IsCircle` | api5 | method | `Boolean IsCircle()` | 1 | Подтверждено | перечень интерфейса |
| `ksCurve3D.GetCurveParam` | api5 | method | `Object GetCurveParam()` | 2 | Подтверждено | перечень интерфейса |
| `ksCircle3dParam.GetPlacement` | api5 | method | `Object GetPlacement()` | 1 | Подтверждено | перечень интерфейса |
| `ksCircle3dParam.radius` | api5 | property | `prop Double radius` | 1 | Подтверждено | перечень интерфейса |
| `ksCurve3D.IsArc` | api5 | method | `Boolean IsArc()` | 1 | Подтверждено | перечень интерфейса |
| `ksArc3dParam.radius` | api5 | property | `prop Double radius` | 1 | Подтверждено | перечень интерфейса |
| `ksBody.IsSolid` | api5 | method | `Boolean IsSolid()` | 1 | Подтверждено | перечень интерфейса |
| `ksMassInertiaParam.xc` | api5 | property | `prop Double xc` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.yc` | api5 | property | `prop Double yc` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.zc` | api5 | property | `prop Double zc` | 1 | Подтверждено | групповая страница |
| `ksBody.CalcMassInertiaProperties` | api5 | method | `Object CalcMassInertiaProperties(UInt32 bitVector)` | 1 | Подтверждено | named_name_mismatch |
| `ksMassInertiaParam.jx` | api5 | property | `prop Double jx` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jy` | api5 | property | `prop Double jy` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jz` | api5 | property | `prop Double jz` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jxy` | api5 | property | `prop Double jxy` | 1 | Подтверждено | перечень интерфейса |
| `ksMassInertiaParam.jxz` | api5 | property | `prop Double jxz` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jyz` | api5 | property | `prop Double jyz` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jx0z` | api5 | property | `prop Double jx0z` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jy0z` | api5 | property | `prop Double jy0z` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jx0y` | api5 | property | `prop Double jx0y` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jx0` | api5 | property | `prop Double jx0` | 1 | Подтверждено | перечень интерфейса |
| `ksMassInertiaParam.jy0` | api5 | property | `prop Double jy0` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.jz0` | api5 | property | `prop Double jz0` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.GetAxisX` | api5 | method | `Boolean GetAxisX(Double& x, Double& y, Double& z)` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.GetAxisY` | api5 | method | `Boolean GetAxisY(Double& x, Double& y, Double& z)` | 1 | Подтверждено | групповая страница |
| `ksMassInertiaParam.GetAxisZ` | api5 | method | `Boolean GetAxisZ(Double& x, Double& y, Double& z)` | 1 | Подтверждено | групповая страница |
| `ksEntity.IsCreated` | api5 | method | `Boolean IsCreated()` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.RasterFormatParam` | api5 | method | `Object RasterFormatParam()` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.SaveAsToRasterFormat` | api5 | method | `Boolean SaveAsToRasterFormat(String fileName, Object rasterPar)` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.Init` | api5 | method | `Boolean Init()` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.format` | api5 | property | `prop Int16 format` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.colorBPP` | api5 | property | `prop Int16 colorBPP` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.extResolution` | api5 | property | `prop Int32 extResolution` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.extScale` | api5 | property | `prop Double extScale` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.returnResultAsArrayBytes` | api5 | property | `prop Boolean returnResultAsArrayBytes` | 1 | Подтверждено | перечень интерфейса |
| `ksRasterFormatParam.resultArrayBytes` | api5 | property | `prop Object resultArrayBytes` | 1 | Подтверждено | перечень интерфейса |
| `ksIntersectionResult.GetCount` | api5 | method | `Int32 GetCount()` | 1 | Подтверждено | перечень интерфейса |
| `ksIntersectionResult.GetIntersectionType` | api5 | method | `Int32 GetIntersectionType(Int32 index)` | 1 | Подтверждено | перечень интерфейса |
| `ksBody.GetIntersectionFacesWithBody` | api5 | method | `Int32 GetIntersectionFacesWithBody(Object otherBody, Object& intersect` | 1 | Подтверждено | перечень интерфейса |
| `IMeasurement3DTwin.set_Object1` | adapter-twins | method | `Void set_Object1(IKompasAPIObject Result)` | 1 | не проверено | - |
| `IMeasurement3DTwin.set_Object2` | adapter-twins | method | `Void set_Object2(IKompasAPIObject Result)` | 1 | не проверено | - |
| `IMeasurement3DTwin.Calculate` | adapter-twins | method | `ksMeasureResultEnum Calculate()` | 1 | не проверено | - |
| `IMeasurement3DTwin.get_Lmin` | adapter-twins | method | `Double get_Lmin()` | 1 | не проверено | - |
| `IMeasurement3DTwin.get_Angle` | adapter-twins | method | `Double get_Angle()` | 1 | не проверено | - |
| `IMeasurement3DTwin.get_IsAngleValid` | adapter-twins | method | `Boolean get_IsAngleValid()` | 1 | не проверено | - |
| `IMeasurement3DTwin.GetMinPoint1` | adapter-twins | method | `Boolean GetMinPoint1(Double& X, Double& Y, Double& Z)` | 1 | не проверено | - |
| `IMeasurement3DTwin.GetMinPoint2` | adapter-twins | method | `Boolean GetMinPoint2(Double& X, Double& Y, Double& Z)` | 1 | не проверено | - |
| `IPart7Twin.get_Measurement3D` | adapter-twins | method | `IMeasurement3DTwin get_Measurement3D()` | 1 | не проверено | - |
| `IApplication.KompasError` | api7 | property | `prop KompasError KompasError` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.excluded` | api5 | property | `prop Boolean excluded` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.GetObject` | api5 | method | `Object GetObject()` | 1 | Подтверждено | перечень интерфейса |
| `ksBaseRotatedDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 1 | Подтверждено | перечень интерфейса |
| `ksBossRotatedDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 1 | Подтверждено | перечень интерфейса |
| `ksCutRotatedDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 1 | Подтверждено | перечень интерфейса |
| `ksCutEvolutionDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 1 | Подтверждено | перечень интерфейса |
| `ksCutBySketchDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 1 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.GetSketch` | api5 | method | `Object GetSketch()` | 3 | Подтверждено | перечень интерфейса |
| `ksEntityCollection.FindIt` | api5 | method | `Int32 FindIt(Object entity)` | 2 | Подтверждено | перечень интерфейса |
| `ILofts.Add` | api7 | method | `Loft Add(ksObj3dTypeEnum LoftType)` | 1 | Подтверждено | перечень интерфейса |
| `ILoft.CouplingsCount` | api7 | property | `prop Int32 CouplingsCount` | 3 | Подтверждено | перечень интерфейса |
| `ILoft.ClearCouplings` | api7 | method | `Boolean ClearCouplings()` | 1 | Подтверждено | перечень интерфейса |
| `ILoft.AddCoupling` | api7 | method | `Coupling AddCoupling()` | 1 | Подтверждено | перечень интерфейса |
| `ILoft.Coupling` | api7 | property | `prop Coupling Coupling` | 1 | Подтверждено | перечень интерфейса |
| `ICoupling.Count` | api7 | property | `prop Int32 Count` | 1 | Подтверждено | перечень интерфейса |
| `ICoupling.PositionOffset` | api7 | property | `prop Double PositionOffset` | 1 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.BaseObject1` | api7 | property | `prop IModelObject BaseObject1` | 2 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.BaseObject2` | api7 | property | `prop IModelObject BaseObject2` | 2 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.Alignment` | api7 | property | `prop ksMateConstraintAlignmentEnum Alignment` | 2 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.ParamValue` | api7 | property | `prop Double ParamValue` | 4 | Подтверждено | перечень интерфейса |
| `IMate3DSymmetry.Plane` | api7 | property | `prop IModelObject Plane` | 2 | Подтверждено | перечень интерфейса |
| `IMate3DDependentPosition.BySample` | api7 | property | `prop Boolean BySample` | 2 | Подтверждено | перечень интерфейса |
| `IMate3DDependentPosition.SampleObject1` | api7 | property | `prop Part7 SampleObject1` | 2 | Подтверждено | перечень интерфейса |
| `IMate3DDependentPosition.SampleObject2` | api7 | property | `prop Part7 SampleObject2` | 2 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.Update` | api7 | method | `Boolean Update()` | 4 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.Valid` | api7 | property | `prop Boolean Valid` | 2 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.SetScale` | api7 | method | `Boolean SetScale(Double Scale1, Double Scale2)` | 2 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.Direction1` | api7 | property | `prop Boolean Direction1` | 3 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.Direction2` | api7 | property | `prop Boolean Direction2` | 3 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.Scale1` | api7 | property | `prop Double Scale1` | 1 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.Scale2` | api7 | property | `prop Double Scale2` | 1 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.Fixed` | api7 | property | `prop ksMateFixedTypeEnum Fixed` | 3 | Подтверждено | перечень интерфейса |
| `ksDocument3D.RemoveMateConstraint` | api5 | method | `Boolean RemoveMateConstraint(Int32 constraintType, Object obj1, Object` | 1 | Подтверждено | перечень интерфейса |
| `IMateConstraint3D.ConstraintType` | api7 | property | `prop MateConstraintType ConstraintType` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.MateConstraintCollection` | api5 | method | `Object MateConstraintCollection()` | 3 | Подтверждено | перечень интерфейса |
| `IMateConstraints3D.Count` | api7 | property | `prop Int32 Count` | 1 | Подтверждено | перечень интерфейса |
| `ksMateConstraintCollection.GetCount` | api5 | method | `Int32 GetCount()` | 2 | Подтверждено | перечень интерфейса |
| `ksMateConstraintCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 2 | Подтверждено | перечень интерфейса |
| `ksMateConstraint.constraintType` | api5 | property | `prop Int16 constraintType` | 1 | Подтверждено | перечень интерфейса |
| `ksMateConstraint.distance` | api5 | property | `prop Double distance` | 1 | Подтверждено | перечень интерфейса |
| `ksMateConstraint.direction` | api5 | property | `prop Int16 direction` | 1 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.MotionType1` | api7 | property | `prop ksMateMotionTypeEnum MotionType1` | 1 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.MotionType2` | api7 | property | `prop ksMateMotionTypeEnum MotionType2` | 1 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.RotationAxis1` | api7 | property | `prop IModelObject RotationAxis1` | 1 | Подтверждено | перечень интерфейса |
| `IMate3DTransmission.RotationAxis2` | api7 | property | `prop IModelObject RotationAxis2` | 1 | Подтверждено | перечень интерфейса |
| `ISurfaceContainer.FaceMovers` | api7 | property | `prop FaceMovers FaceMovers` | 1 | Подтверждено | перечень интерфейса |
| `IFaceMover.SetFaces` | api7 | method | `Boolean SetFaces(Object Faces, Boolean TangentFaces)` | 1 | Подтверждено | перечень интерфейса |
| `IFaceMover.Offset` | api7 | property | `prop Double Offset` | 1 | Подтверждено | перечень интерфейса |
| `IFaceMover.Direction` | api7 | property | `prop Boolean Direction` | 1 | Подтверждено | перечень интерфейса |
| `IFaceMover.Faces` | api7 | property | `prop Object Faces` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.FeaturePatterns` | api7 | property | `prop FeaturePatterns FeaturePatterns` | 12 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.IsInitialObject` | api7 | method | `Boolean IsInitialObject(IModelObject Object)` | 4 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.Owner` | api7 | property | `prop IFeature7 Owner` | 19 | Подтверждено | перечень интерфейса |
| `IPart7.Owner` | api7 | property | `prop IFeature7 Owner` | 2 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.Exemplar` | api7 | property | `prop IModelObject Exemplar` | 2 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.GetExemplarsCounts` | api7 | method | `Boolean GetExemplarsCounts(Int32& Count1, Int32& Count2)` | 2 | Подтверждено | перечень интерфейса |
| `IPipeElementTwin.get_Trajectory` | adapter-twins | method | `Object get_Trajectory()` | 1 | не проверено | - |
| `IEdge.IsCircle` | api7 | property | `prop Boolean IsCircle` | 2 | Подтверждено | перечень интерфейса |
| `IEdge.IsArc` | api7 | property | `prop Boolean IsArc` | 2 | Подтверждено | перечень интерфейса |
| `IEdge.IsStraight` | api7 | property | `prop Boolean IsStraight` | 2 | Подтверждено | перечень интерфейса |
| `IModelContainerTwin.get_PipeElements` | adapter-twins | method | `IPipeElementsTwin get_PipeElements()` | 3 | не проверено | - |
| `IPipeElementsTwin.Add` | adapter-twins | method | `IPipeElementTwin Add()` | 1 | не проверено | - |
| `IPipeElementTwin.set_Trajectory` | adapter-twins | method | `Void set_Trajectory(Object PVal)` | 1 | не проверено | - |
| `IPipeElementTwin.set_Diameter` | adapter-twins | method | `Void set_Diameter(Double PVal)` | 2 | не проверено | - |
| `IPipeElementTwin.set_Diameter2` | adapter-twins | method | `Void set_Diameter2(Double PVal)` | 2 | не проверено | - |
| `IPipeElementTwin.set_BuildingType` | adapter-twins | method | `Void set_BuildingType(ksPipeBuildingType PVal)` | 1 | не проверено | - |
| `IPipeElementTwin.set_OperationResult` | adapter-twins | method | `Void set_OperationResult(ksOperationResultEnum PVal)` | 1 | не проверено | - |
| `IPipeElementTwin.Update` | adapter-twins | method | `Boolean Update()` | 2 | не проверено | - |
| `IPipeElementTwin.get_BuildingType` | adapter-twins | method | `ksPipeBuildingType get_BuildingType()` | 4 | не проверено | - |
| `IPipeElementTwin.get_OperationResult` | adapter-twins | method | `ksOperationResultEnum get_OperationResult()` | 4 | не проверено | - |
| `IPipeElementTwin.get_Diameter` | adapter-twins | method | `Double get_Diameter()` | 4 | не проверено | - |
| `IPipeElementTwin.get_Diameter2` | adapter-twins | method | `Double get_Diameter2()` | 4 | не проверено | - |
| `IPipeElementTwin.GetPathLength` | adapter-twins | method | `Double GetPathLength(ksLengthUnitsEnum Unit)` | 4 | не проверено | - |
| `ISketch.get_Edges` | api7 | method | `Object get_Edges(ksSketchEdgesTypeEnum EdgesType)` | 1 | Подтверждено | перечень интерфейса |
| `IEdge.MathCurve` | api7 | property | `prop MathCurve3D MathCurve` | 1 | Подтверждено | перечень интерфейса |
| `IPipeElementsTwin.get_Count` | adapter-twins | method | `Int32 get_Count()` | 2 | не проверено | - |
| `IPipeElementTwin.get_Name` | adapter-twins | method | `String get_Name()` | 1 | не проверено | - |
| `IPipeElementsTwin.get_PipeElement` | adapter-twins | method | `IPipeElementTwin get_PipeElement(Object Index)` | 2 | не проверено | - |
| `IBodySurfaceRemoversTwin.Add` | adapter-twins | method | `IBodySurfaceRemoverTwin Add()` | 1 | не проверено | - |
| `IBodySurfaceRemoverTwin.set_DeletingObjects` | adapter-twins | method | `Void set_DeletingObjects(Object PVal)` | 2 | не проверено | - |
| `IBodySurfaceRemoverTwin.Update` | adapter-twins | method | `Boolean Update()` | 2 | не проверено | - |
| `ISurfaceContainerTwin.get_BodySurfaceRemovers` | adapter-twins | method | `IBodySurfaceRemoversTwin get_BodySurfaceRemovers()` | 2 | не проверено | - |
| `IBody7.Reference` | api7 | property | `prop Int32 Reference` | 5 | Подтверждено | перечень интерфейса |
| `ksFeature.BodyCollection` | api5 | method | `Object BodyCollection()` | 1 | Подтверждено | перечень интерфейса |
| `ksFaceDefinition.GetEntity` | api5 | method | `Object GetEntity()` | 1 | Подтверждено | перечень интерфейса |
| `IBodySurfaceRemoversTwin.get_Count` | adapter-twins | method | `Int32 get_Count()` | 2 | не проверено | - |
| `IBodySurfaceRemoversTwin.get_BodySurfaceRemover` | adapter-twins | method | `IBodySurfaceRemoverTwin get_BodySurfaceRemover(Object Index)` | 1 | не проверено | - |
| `IBodySurfaceRemoverTwin.get_DeletingObjects` | adapter-twins | method | `Object get_DeletingObjects()` | 2 | не проверено | - |
| `ISurfaceContainer.RestoredSurfaces` | api7 | property | `prop RestoredSurfaces RestoredSurfaces` | 1 | Подтверждено | перечень интерфейса |
| `IRestoredSurface.Face` | api7 | property | `prop IModelObject Face` | 1 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.SetSketch` | api5 | method | `Boolean SetSketch(Object sketch)` | 1 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.side` | api5 | property | `prop Int32 side` | 3 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.angle` | api5 | property | `prop Double angle` | 4 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.index` | api5 | property | `prop Int32 index` | 4 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.SetThinParam` | api5 | method | `Boolean SetThinParam(Int16 thinType, Double normalThickness, Double re` | 2 | Подтверждено | перечень интерфейса |
| `ksRibDefinition.GetThinParam` | api5 | method | `Boolean GetThinParam(Int16& thinType, Double& normalThickness, Double&` | 2 | Подтверждено | перечень интерфейса |
| `IRotated.Angle` | api7 | property | `prop Double Angle` | 7 | Подтверждено | перечень интерфейса |
| `ICutLine.Points` | api7 | property | `prop Object Points` | 2 | Подтверждено | перечень интерфейса |
| `ICutLine.ArrowPos` | api7 | property | `prop Boolean ArrowPos` | 2 | Подтверждено | перечень интерфейса |
| `IViews.Add` | api7 | method | `IView Add(LtViewType ViewType)` | 1 | Подтверждено | перечень интерфейса |
| `IAssociationView.BaseObject` | api7 | property | `prop IDrawingObject BaseObject` | 2 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.Circles` | api7 | property | `prop Circles Circles` | 2 | Подтверждено | перечень интерфейса |
| `IAssociationView.CreateLocalView` | api7 | method | `Boolean CreateLocalView(IDrawingObject Contour)` | 1 | Подтверждено | перечень интерфейса |
| `IAssociationView.Local` | api7 | property | `prop Boolean Local` | 2 | Подтверждено | перечень интерфейса |
| `IAssociationView.GetProjectionPoint` | api7 | method | `Boolean GetProjectionPoint(Double X, Double Y, Double Z, Double& Xv, D` | 1 | Подтверждено | перечень интерфейса |
| `IViewDesignation.Designation` | api7 | property | `prop String Designation` | 2 | Подтверждено | перечень интерфейса |
| `IHatchParam.Step` | api7 | property | `prop Double Step` | 1 | Подтверждено | перечень интерфейса |
| `IHatchParam.HatchAngle` | api7 | property | `prop Double HatchAngle` | 1 | Подтверждено | перечень интерфейса |
| `IHatchParam.Style` | api7 | property | `prop Int32 Style` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingObject.Delete` | api7 | method | `Boolean Delete()` | 2 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSectionsManager.DynamicCrossSectionModeOn` | api7 | property | `prop Boolean DynamicCrossSectionModeOn` | 6 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSectionsManager.DynamicCrossSectionsCount` | api7 | property | `prop Int32 DynamicCrossSectionsCount` | 4 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSectionsManager.AddDynamicCrossSection` | api7 | method | `DynamicCrossSection AddDynamicCrossSection()` | 1 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSection.FillCutPlanes` | api7 | property | `prop Boolean FillCutPlanes` | 2 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSection.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IAssemblyDocument.DismantleMode` | api7 | property | `prop Boolean DismantleMode` | 1 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSection.AddStep` | api7 | method | `DynamicCrossSectionStep AddStep(ksDynamicCrossSectionStepBuildingTypeE` | 1 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSectionStepParametersByOffsetPlane.OffsetPlane` | api7 | property | `prop Plane3DByOffset OffsetPlane` | 2 | Подтверждено | перечень интерфейса |
| `IPlane3DByOffset.BasePlane` | api7 | property | `prop IModelObject BasePlane` | 4 | Подтверждено | перечень интерфейса |
| `IPlane3DByOffset.Offset` | api7 | property | `prop Double Offset` | 5 | Подтверждено | перечень интерфейса |
| `IPlane3DByOffset.Direction` | api7 | property | `prop Boolean Direction` | 4 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSectionStepParametersByOffsetPlane.ReverseDirection` | api7 | method | `Boolean ReverseDirection()` | 1 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSectionsManager.DynamicCrossSection` | api7 | property | `prop DynamicCrossSection DynamicCrossSection` | 1 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSection.StepsCount` | api7 | property | `prop Int32 StepsCount` | 2 | Подтверждено | перечень интерфейса |
| `IDynamicCrossSection.Step` | api7 | property | `prop DynamicCrossSectionStep Step` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Sketch` | api7 | property | `prop Sketch Sketch` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Thickness` | api7 | property | `prop Double Thickness` | 4 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Radius` | api7 | property | `prop Double Radius` | 3 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Direction` | api7 | property | `prop ksDirectionTypeEnum Direction` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.UnfoldType` | api7 | property | `prop ksUnfoldTypeEnum UnfoldType` | 3 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalContainer.SheetMetalBodies` | api7 | property | `prop SheetMetalBodies SheetMetalBodies` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalContainer.SheetMetalBends` | api7 | property | `prop SheetMetalBends SheetMetalBends` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalContainer.SheetMetalHoles` | api7 | property | `prop SheetMetalHoles SheetMetalHoles` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.BendObject` | api7 | property | `prop IModelObject BendObject` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.Angle` | api7 | property | `prop Double Angle` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.Direction` | api7 | property | `prop Boolean Direction` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.InternalRadius` | api7 | property | `prop Boolean InternalRadius` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.Radius` | api7 | property | `prop Double Radius` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.LengthType` | api7 | property | `prop ksBendLengthTypeEnum LengthType` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.Length` | api7 | property | `prop Double Length` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.Body` | api7 | property | `prop IKompasAPIObject Body` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.BasePlane` | api7 | property | `prop IModelObject BasePlane` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.X` | api7 | property | `prop Double X` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.Y` | api7 | property | `prop Double Y` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.Diameter` | api7 | property | `prop Double Diameter` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.CutType` | api7 | property | `prop ksHoleCutTypeEnum CutType` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.Depth` | api7 | property | `prop Double Depth` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalHole.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalCut.Body` | api7 | property | `prop IKompasAPIObject Body` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalCut.Sketch` | api7 | property | `prop Sketch Sketch` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalCut.CutType` | api7 | property | `prop ksHoleCutTypeEnum CutType` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalCut.Depth` | api7 | property | `prop Double Depth` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalCut.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.BendCoefficient` | api7 | property | `prop Double BendCoefficient` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.BendValue` | api7 | property | `prop Double BendValue` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.BendReduction` | api7 | property | `prop Double BendReduction` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Straighten` | api7 | property | `prop Boolean Straighten` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBend.BendObjects` | api7 | property | `prop Object BendObjects` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBody.Owner` | api7 | property | `prop IFeature7 Owner` | 2 | Подтверждено | перечень интерфейса |
| `IModelObject.Owner` | api7 | property | `prop IFeature7 Owner` | 2 | Подтверждено | перечень интерфейса |
| `IAssociationView.Unfold` | api7 | property | `prop Boolean Unfold` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksRebuildDocument` | api5 | method | `Boolean ksRebuildDocument()` | 1 | Подтверждено | имя файла страницы |
| `IApplication.get_Converter` | api7 | method | `Converter get_Converter(Object Library)` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument2D.Close` | api7 | method | `Boolean Close(DocumentCloseOptions closeOptions)` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBendUnfoldParameters.FixedFaces` | api7 | property | `prop Object FixedFaces` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBendUnfoldParameters.UnfoldPlane` | api7 | property | `prop IModelObject UnfoldPlane` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBendUnfoldParameters.Unfold` | api7 | property | `prop Boolean Unfold` | 2 | Подтверждено | перечень интерфейса |
| `ISheetMetalBendUnfoldParameters.UpdateParam` | api7 | method | `Boolean UpdateParam()` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalContainer.SheetMetalBendUnfoldParameters` | api7 | property | `prop ISheetMetalBendUnfoldParameters SheetMetalBendUnfoldParameters` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBendUnfoldParameters.ExcludedBendObjects` | api7 | property | `prop Object ExcludedBendObjects` | 1 | Подтверждено | перечень интерфейса |
| `ISheetMetalBendUnfoldParameters.IsCreated` | api7 | property | `prop Boolean IsCreated` | 1 | Подтверждено | перечень интерфейса |
| `ISketch.BeginEdit` | api7 | method | `FragmentDocument BeginEdit()` | 2 | Подтверждено | перечень интерфейса |
| `ISketch.BeginEditEx` | api7 | method | `FragmentDocument BeginEditEx(Boolean ReadOnly)` | 3 | Подтверждено | перечень интерфейса |
| `ISketch.EndEdit` | api7 | method | `Boolean EndEdit()` | 4 | Подтверждено | перечень интерфейса |
| `IKompasDocument2D1Twin.get_ParametricMode` | adapter-twins | method | `Boolean get_ParametricMode()` | 1 | не проверено | - |
| `ILineSegment.Length` | api7 | property | `prop Double Length` | 4 | Подтверждено | перечень интерфейса |
| `IDrawingObject.Reference` | api7 | property | `prop Int32 Reference` | 2 | Подтверждено | перечень интерфейса |
| `IDrawingObject.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `IDrawingObject.LayerNumber` | api7 | property | `prop Int32 LayerNumber` | 2 | Подтверждено | перечень интерфейса |
| `IPlane3D.Name` | api7 | property | `prop String Name` | 6 | Подтверждено | перечень интерфейса |
| `IPlane3D.ModelObjectType` | api7 | property | `prop ksObj3dTypeEnum ModelObjectType` | 2 | Подтверждено | перечень интерфейса |
| `IModelContainer.Booleans` | api7 | property | `prop Booleans Booleans` | 3 | Подтверждено | перечень интерфейса |
| `IBoolean.BooleanType` | api7 | property | `prop ksBooleanType BooleanType` | 4 | Подтверждено | перечень интерфейса |
| `IBoolean.SaveCopyModifyObjects` | api7 | property | `prop Boolean SaveCopyModifyObjects` | 2 | Подтверждено | перечень интерфейса |
| `IModelContainer.Cuts` | api7 | property | `prop Cuts Cuts` | 2 | Подтверждено | перечень интерфейса |
| `ICut.CutObject` | api7 | property | `prop IModelObject CutObject` | 3 | Подтверждено | перечень интерфейса |
| `ICut.Direction` | api7 | property | `prop Boolean Direction` | 3 | Подтверждено | перечень интерфейса |
| `IModelContainer.SplitSolids` | api7 | property | `prop SplitSolids SplitSolids` | 2 | Подтверждено | перечень интерфейса |
| `ISplitSolid.CutObjects` | api7 | property | `prop Object CutObjects` | 3 | Подтверждено | перечень интерфейса |
| `IModelContainer.BodyRepositions` | api7 | property | `prop BodyRepositions BodyRepositions` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3DBy3Points.Point1` | api7 | property | `prop IModelObject Point1` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3DBy3Points.Point2` | api7 | property | `prop IModelObject Point2` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3DBy3Points.Point3` | api7 | property | `prop IModelObject Point3` | 3 | Подтверждено | перечень интерфейса |
| `IPoint3D.X` | api7 | property | `prop Double X` | 8 | Подтверждено | перечень интерфейса |
| `IPoint3D.Y` | api7 | property | `prop Double Y` | 8 | Подтверждено | перечень интерфейса |
| `IPoint3D.Z` | api7 | property | `prop Double Z` | 8 | Подтверждено | перечень интерфейса |
| `ISpecificationDescription.Objects` | api7 | property | `prop Object Objects` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationObject.ObjectType` | api7 | property | `prop ksSpecificationObjectTypeEnum ObjectType` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.GetSpecification` | api5 | method | `Object GetSpecification()` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.UniqueNumber` | api7 | property | `prop Double UniqueNumber` | 6 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.Section` | api7 | property | `prop Int32 Section` | 2 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksGetSpcObject` | api5 | method | `Int32 ksGetSpcObject(Double objNumb)` | 7 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksGetSpcObjectNumber` | api5 | method | `Double ksGetSpcObjectNumber(Int32 spcObj)` | 7 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksGetSpcSectionName` | api5 | method | `String ksGetSpcSectionName(Int32 spcObj)` | 2 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksGetSpcObjectColumnText` | api5 | method | `String ksGetSpcObjectColumnText(Int32 spcObj, Int32 columnType, Int32 ` | 2 | Подтверждено | перечень интерфейса |
| `ISpecificationDescription.SpecificationStyle` | api7 | property | `prop SpecificationStyle SpecificationStyle` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationSectionStyle.Number` | api7 | property | `prop Int32 Number` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationSectionStyle.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.SpcActiveDocument` | api5 | method | `Object SpcActiveDocument()` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.Columns` | api7 | property | `prop SpecificationColumns Columns` | 3 | Подтверждено | перечень интерфейса |
| `ISpecificationColumn.ColumnItems` | api7 | property | `prop SpecificationColumnItems ColumnItems` | 4 | Подтверждено | перечень интерфейса |
| `ISpecificationColumnItems.Count` | api7 | property | `prop Int32 Count` | 5 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.AdditionalColumns` | api7 | property | `prop SpecificationColumns AdditionalColumns` | 2 | Подтверждено | перечень интерфейса |
| `ISpecificationColumn.ColumnType` | api7 | property | `prop ksSpecificationColumnTypeEnum ColumnType` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationColumn.ColumnTypeNumber` | api7 | property | `prop Int32 ColumnTypeNumber` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationColumn.ValueType` | api7 | property | `prop ksValueTypeEnum ValueType` | 1 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSpcObjectCreate` | api5 | method | `Int32 ksSpcObjectCreate(String nameLib, Int32 styleNumb, Int32 secNumb` | 1 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSpcCount` | api5 | method | `Int32 ksSpcCount(Int16 ispoln, String sCount)` | 2 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSpcPosition` | api5 | method | `Int32 ksSpcPosition(Int32 pos)` | 2 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSetSpcObjectColumnText` | api5 | method | `Int32 ksSetSpcObjectColumnText(Int32 columnType, Int32 ispoln, Int32 b` | 4 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSpcMassa` | api5 | method | `Int32 ksSpcMassa(String sMassa)` | 2 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSpcObjectEnd` | api5 | method | `Int32 ksSpcObjectEnd()` | 2 | Подтверждено | перечень интерфейса |
| `ISpecificationDescriptions.Active` | api7 | property | `prop SpecificationDescription Active` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationDescriptions.Add` | api7 | method | `SpecificationDescription Add(String LayoutName, Int32 StyleID, String ` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationDescription.BaseObjects` | api7 | property | `prop SpecificationBaseObjects BaseObjects` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObjects.Add` | api7 | method | `SpecificationBaseObject Add(Int32 SectionNumb, Double AttrNumb)` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationObject.Delete` | api7 | method | `Boolean Delete()` | 1 | Подтверждено | перечень интерфейса |
| `ksSpecification.ksSpcObjectEdit` | api5 | method | `Int32 ksSpcObjectEdit(Int32 spcObj)` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.State` | api7 | property | `prop ksSpecificationObjectStateEnum State` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationBaseObject.SyncronizeWithProperties` | api7 | property | `prop Boolean SyncronizeWithProperties` | 1 | Подтверждено | перечень интерфейса |
| `ISpecificationDescription.SpecificationTuning` | api7 | property | `prop SpecificationTuning SpecificationTuning` | 1 | Подтверждено | перечень интерфейса |
| `ksAdditionFormatParam.formatBinary` | api5 | property | `prop Boolean formatBinary` | 2 | Подтверждено | перечень интерфейса |
| `ksAdditionFormatParam.length` | api5 | property | `prop Double length` | 2 | Подтверждено | перечень интерфейса |
| `ksAdditionFormatParam.angle` | api5 | property | `prop Double angle` | 2 | Подтверждено | перечень интерфейса |
| `ksBaseEvolutionDefinition.SetSketch` | api5 | method | `Boolean SetSketch(Object sketch)` | 1 | Подтверждено | перечень интерфейса |
| `IThread.BaseObject` | api7 | property | `prop IModelObject BaseObject` | 1 | Подтверждено | перечень интерфейса |
| `IThread.InitialBorder` | api7 | property | `prop IModelObject InitialBorder` | 1 | Подтверждено | перечень интерфейса |
| `IThread.FinalBorder` | api7 | property | `prop IModelObject FinalBorder` | 1 | Подтверждено | перечень интерфейса |
| `IThread.LeftThread` | api7 | property | `prop Boolean LeftThread` | 2 | Подтверждено | перечень интерфейса |
| `IThreadsParameters.Diameter` | api7 | property | `prop Double Diameter` | 2 | Подтверждено | перечень интерфейса |
| `IThreadsParameters.Pitch` | api7 | property | `prop Double Pitch` | 2 | Подтверждено | перечень интерфейса |
| `IThread.AutoDiameter` | api7 | property | `prop Boolean AutoDiameter` | 2 | Подтверждено | перечень интерфейса |
| `IThread.AutoLenght` | api7 | property | `prop Boolean AutoLenght` | 2 | Подтверждено | перечень интерфейса |
| `IThread.Lenght` | api7 | property | `prop Double Lenght` | 2 | Подтверждено | перечень интерфейса |
| `IThreadsParameters.Internal` | api7 | property | `prop Boolean Internal` | 1 | Подтверждено | перечень интерфейса |
| `IThreadsParametersTwin.get_Designation` | adapter-twins | method | `String get_Designation()` | 1 | не проверено | - |
| `IThreadsParametersTwin.get_Standard` | adapter-twins | method | `String get_Standard()` | 1 | не проверено | - |
| `IThreadTwin.GetLimitPoints` | adapter-twins | method | `Boolean GetLimitPoints(Double& X1, Double& Y1, Double& Z1, Double& X2,` | 1 | не проверено | - |
| `IPart7.IsVariableNameValid` | api7 | method | `Boolean IsVariableNameValid(String Name)` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.AddVariable` | api7 | method | `Variable7 AddVariable(String Name, Double Value, String Note)` | 1 | Подтверждено | перечень интерфейса |
| `IVariable7.External` | api7 | property | `prop Boolean External` | 1 | Подтверждено | перечень интерфейса |
| `IVariable7.Expression` | api7 | property | `prop String Expression` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.name` | api5 | property | `prop String name` | 1 | Подтверждено | перечень интерфейса |
| `ksFeature.VariableCollection` | api5 | property | `prop Object VariableCollection` | 1 | Подтверждено | перечень интерфейса |
| `ksVariableCollection.GetCount` | api5 | method | `Int32 GetCount()` | 2 | Подтверждено | перечень интерфейса |
| `ksVariableCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 2 | Подтверждено | перечень интерфейса |
| `ksPart.density` | api5 | property | `prop Double density` | 1 | Подтверждено | named_name_mismatch |
| `ksPart.CalcMassInertiaProperties` | api5 | method | `Object CalcMassInertiaProperties(UInt32 bitVector)` | 1 | Подтверждено | перечень интерфейса |
| `ksMassInertiaParam.r` | api5 | property | `prop Double r` | 1 | Подтверждено | перечень интерфейса |
| `ksPart.SetMaterial` | api5 | method | `Boolean SetMaterial(String material, Double density)` | 1 | Подтверждено | перечень интерфейса |
| `ksPart.VariableCollection` | api5 | method | `Object VariableCollection()` | 1 | Подтверждено | перечень интерфейса |
| `ksVariable.name` | api5 | property | `prop String name` | 2 | Подтверждено | перечень интерфейса |
| `ksVariableCollection.GetByName` | api5 | method | `Object GetByName(String name, Boolean testFullName, Boolean testIgnore` | 1 | Подтверждено | перечень интерфейса |
| `ksVariable.value` | api5 | property | `prop Double value` | 2 | Подтверждено | перечень интерфейса |
| `ksVariable.Expression` | api5 | property | `prop String Expression` | 2 | Подтверждено | перечень интерфейса |
| `ksVariable.displayName` | api5 | property | `prop String displayName` | 1 | Подтверждено | перечень интерфейса |
| `ksVariable.note` | api5 | property | `prop String note` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.Visible` | api5 | property | `prop Boolean Visible` | 2 | Подтверждено | перечень интерфейса |
| `KompasObject.ksGetHWindow` | api5 | method | `Int32 ksGetHWindow()` | 2 | Подтверждено | имя файла страницы |
| `ksDocument3D.invisibleMode` | api5 | property | `prop Boolean invisibleMode` | 1 | Подтверждено | имя файла страницы |
| `ksDocument3D.SetActive` | api5 | method | `Boolean SetActive()` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.ksRefreshActiveWindow` | api5 | method | `Int32 ksRefreshActiveWindow()` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.Hidden` | api7 | property | `prop Boolean Hidden` | 2 | Подтверждено | перечень интерфейса |
| `IBody7.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IApplication.HideMessage` | api7 | property | `prop ksHideMessageEnum HideMessage` | 3 | Подтверждено | перечень интерфейса |
| `KompasObject.ksGetSystemVersion` | api5 | method | `Int32 ksGetSystemVersion(Int32& iMajor, Int32& iMinor, Int32& iRelease` | 1 | Подтверждено | имя файла страницы |
| `KompasObject.ksGetApplication7` | api5 | method | `Object ksGetApplication7()` | 2 | Подтверждено | перечень интерфейса |
| `IApplication.get_ApplicationName` | api7 | method | `String get_ApplicationName(Boolean FullName)` | 1 | Подтверждено | перечень интерфейса |
| `KompasObject.Quit` | api5 | method | `Void Quit()` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.SaveAs` | api5 | method | `Boolean SaveAs(String fileName)` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksSaveDocument` | api5 | method | `Boolean ksSaveDocument(String fileName)` | 2 | Подтверждено | имя файла страницы |
| `IKompasDocument.SaveAs` | api7 | method | `Void SaveAs(String PathName)` | 3 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksCloseDocument` | api5 | method | `Boolean ksCloseDocument()` | 2 | Подтверждено | имя файла страницы |
| `ksDocumentParam.Init` | api5 | method | `Boolean Init()` | 1 | Подтверждено | перечень интерфейса |
| `ksDocumentParam.type` | api5 | property | `prop Int16 type` | 1 | Подтверждено | перечень интерфейса |
| `ksDocumentParam.regime` | api5 | property | `prop Int16 regime` | 1 | Подтверждено | перечень интерфейса |
| `ksDocumentParam.comment` | api5 | property | `prop String comment` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument2D.ksCreateDocument` | api5 | method | `Boolean ksCreateDocument(Object par)` | 1 | Подтверждено | имя файла страницы |
| `ksDocument2D.ksOpenDocument` | api5 | method | `Boolean ksOpenDocument(String nameDoc, Boolean regim)` | 1 | Подтверждено | имя файла страницы |
| `ksDocument3D.GetDocument3DNotify` | api5 | method | `Object GetDocument3DNotify()` | 1 | Подтверждено | перечень интерфейса |
| `ksPart.GetGabarit` | api5 | method | `Boolean GetGabarit(Boolean full, Boolean customizable, Double& x1, Dou` | 1 | Подтверждено | перечень интерфейса |
| `ksDocument3D.Save` | api5 | method | `Boolean Save()` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument.Save` | api7 | method | `Void Save()` | 2 | Подтверждено | перечень интерфейса |
| `ksDocument3D.hideAllAuxiliaryGeom` | api5 | property | `prop Boolean hideAllAuxiliaryGeom` | 3 | Подтверждено | имя файла страницы |
| `ksDocument3D.hideInComponentsMode` | api5 | property | `prop Boolean hideInComponentsMode` | 1 | Подтверждено | имя файла страницы |
| `ksViewProjectionCollection.refresh` | api5 | method | `Boolean refresh()` | 3 | Подтверждено | перечень интерфейса |
| `ksDocument3D.GetViewProjectionCollection` | api5 | method | `Object GetViewProjectionCollection()` | 1 | Подтверждено | перечень интерфейса |
| `ksViewProjectionCollection.GetCount` | api5 | method | `Int32 GetCount()` | 3 | Подтверждено | перечень интерфейса |
| `ksViewProjectionCollection.GetByIndex` | api5 | method | `Object GetByIndex(Int32 index)` | 3 | Подтверждено | перечень интерфейса |
| `ksViewProjection.IsCurrent` | api5 | method | `Boolean IsCurrent()` | 1 | Подтверждено | перечень интерфейса |
| `ksViewProjection.GetViewProjectonType` | api5 | method | `Int32 GetViewProjectonType()` | 2 | Подтверждено | перечень интерфейса |
| `ksViewProjectionCollection.viewProjectionScheme` | api5 | property | `prop Int32 viewProjectionScheme` | 1 | Подтверждено | перечень интерфейса |
| `IPlanes3D.Count` | api7 | property | `prop Int32 Count` | 3 | Подтверждено | перечень интерфейса |
| `IPlanes3D.get_Plane3D` | api7 | method | `IPlane3D get_Plane3D(Object Index)` | 2 | Подтверждено | перечень интерфейса |
| `IAxes3D.Count` | api7 | property | `prop Int32 Count` | 2 | Подтверждено | перечень интерфейса |
| `IAxes3D.get_Axis3D` | api7 | method | `IAxis3D get_Axis3D(Object Index)` | 1 | Подтверждено | перечень интерфейса |
| `IPoints3D.Count` | api7 | property | `prop Int32 Count` | 2 | Подтверждено | перечень интерфейса |
| `IPoints3D.get_Point3D` | api7 | method | `IPoint3D get_Point3D(Object Index)` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3D.Name` | api7 | property | `prop String Name` | 2 | Подтверждено | перечень интерфейса |
| `IPoints3D.Add` | api7 | method | `IPoint3D Add()` | 2 | Подтверждено | перечень интерфейса |
| `IPoint3D.Update` | api7 | method | `Boolean Update()` | 5 | Подтверждено | перечень интерфейса |
| `IPoint3D.ParameterType` | api7 | property | `prop ksPoint3DTypeEnum ParameterType` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3D.SetAssociationObject` | api7 | method | `Boolean SetAssociationObject(IModelObject NewVal)` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3D.Parameters` | api7 | property | `prop IKompasAPIObject Parameters` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3DParamDisplace.DX` | api7 | property | `prop Double DX` | 3 | Подтверждено | перечень интерфейса |
| `IPoint3DParamDisplace.DY` | api7 | property | `prop Double DY` | 3 | Подтверждено | перечень интерфейса |
| `IPoint3DParamDisplace.DZ` | api7 | property | `prop Double DZ` | 3 | Подтверждено | перечень интерфейса |
| `IPoint3D.AssociationObject` | api7 | property | `prop IModelObject AssociationObject` | 1 | Подтверждено | перечень интерфейса |
| `IPlanes3D.Add` | api7 | method | `IPlane3D Add(ksObj3dTypeEnum PlaneType)` | 2 | Подтверждено | перечень интерфейса |
| `IPlane3D.Update` | api7 | method | `Boolean Update()` | 5 | Подтверждено | перечень интерфейса |
| `IPlane3DByAngle.BasePlane` | api7 | property | `prop IModelObject BasePlane` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3DByAngle.BaseLine` | api7 | property | `prop IModelObject BaseLine` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3DByAngle.Angle` | api7 | property | `prop Double Angle` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3DByAngle.Direction` | api7 | property | `prop Boolean Direction` | 3 | Подтверждено | перечень интерфейса |
| `IPlane3D.Surface` | api7 | property | `prop MathSurface3D Surface` | 1 | Подтверждено | перечень интерфейса |
| `IAxes3D.Add` | api7 | method | `IAxis3D Add(ksObj3dTypeEnum Type)` | 3 | Подтверждено | перечень интерфейса |
| `IAxis3D.Name` | api7 | property | `prop String Name` | 4 | Подтверждено | перечень интерфейса |
| `IAxis3DBy2Points.Point1` | api7 | property | `prop IModelObject Point1` | 3 | Подтверждено | перечень интерфейса |
| `IAxis3DBy2Points.Point2` | api7 | property | `prop IModelObject Point2` | 3 | Подтверждено | перечень интерфейса |
| `IAxis3D.Update` | api7 | method | `Boolean Update()` | 3 | Подтверждено | перечень интерфейса |
| `IAxis3DByConeface.Face` | api7 | property | `prop IModelObject Face` | 2 | Подтверждено | перечень интерфейса |
| `IAxis3DByEdge.Edge` | api7 | property | `prop IModelObject Edge` | 2 | Подтверждено | перечень интерфейса |
| `IAxis3D.MathCurve` | api7 | property | `prop MathCurve3D MathCurve` | 1 | Подтверждено | перечень интерфейса |
| `IPart7.RebuildModel` | api7 | method | `Boolean RebuildModel(Boolean Redraw)` | 1 | Подтверждено | перечень интерфейса |
| `IChamfer.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `IChamfer.BuildingType` | api7 | property | `prop ksChamferBuildingTypeEnum BuildingType` | 1 | Подтверждено | перечень интерфейса |
| `IChamfer.BaseObjects` | api7 | property | `prop Object BaseObjects` | 2 | Подтверждено | перечень интерфейса |
| `IChamfer.Distance1` | api7 | property | `prop Double Distance1` | 3 | Подтверждено | перечень интерфейса |
| `IChamfer.Angle` | api7 | property | `prop Double Angle` | 3 | Подтверждено | перечень интерфейса |
| `IChamfer.Direction` | api7 | property | `prop Boolean Direction` | 3 | Подтверждено | перечень интерфейса |
| `IChamfer.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `IModelContainer.Chamfers` | api7 | property | `prop Chamfers Chamfers` | 2 | Подтверждено | перечень интерфейса |
| `IChamfer.Distance2` | api7 | property | `prop Double Distance2` | 2 | Подтверждено | перечень интерфейса |
| `IChamfer.Tangent` | api7 | property | `prop Boolean Tangent` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.Holes3D` | api7 | property | `prop Holes3D Holes3D` | 6 | Подтверждено | перечень интерфейса |
| `IHole3D.HoleParameters` | api7 | property | `prop IKompasAPIObject HoleParameters` | 12 | Подтверждено | перечень интерфейса |
| `IHole3D.Diameter` | api7 | property | `prop Double Diameter` | 11 | Подтверждено | перечень интерфейса |
| `ICountersinkHoleParameters.CountersinkAngle` | api7 | property | `prop Double CountersinkAngle` | 3 | Подтверждено | перечень интерфейса |
| `ICountersinkSpotfacingHoleParameters.CountersinkAngle` | api7 | property | `prop Double CountersinkAngle` | 3 | Подтверждено | перечень интерфейса |
| `IHole3D.Depth` | api7 | property | `prop Double Depth` | 3 | Подтверждено | перечень интерфейса |
| `ISpotfacingHoleParameters.SpotfacingDiameter` | api7 | property | `prop Double SpotfacingDiameter` | 3 | Подтверждено | перечень интерфейса |
| `ICountersinkSpotfacingHoleParameters.SpotfacingCountersinkDiameter` | api7 | property | `prop Double SpotfacingCountersinkDiameter` | 4 | Подтверждено | перечень интерфейса |
| `ISpotfacingHoleParameters.SpotfacingDepth` | api7 | property | `prop Double SpotfacingDepth` | 3 | Подтверждено | перечень интерфейса |
| `ICountersinkSpotfacingHoleParameters.SpotfacingDepth` | api7 | property | `prop Double SpotfacingDepth` | 3 | Подтверждено | перечень интерфейса |
| `ICountersinkHoleParameters.CountersinkDiameter` | api7 | property | `prop Double CountersinkDiameter` | 3 | Подтверждено | перечень интерфейса |
| `ICountersinkHoleParameters.CountersinkDepth` | api7 | property | `prop Double CountersinkDepth` | 4 | Подтверждено | перечень интерфейса |
| `IConicHoleParameters.ConicAngle` | api7 | property | `prop Double ConicAngle` | 3 | Подтверждено | перечень интерфейса |
| `IConicHoleParameters.ConicDiameter` | api7 | property | `prop Double ConicDiameter` | 1 | Подтверждено | перечень интерфейса |
| `IHole3D.HoleType` | api7 | property | `prop ksHoleTypeEnum HoleType` | 10 | Подтверждено | перечень интерфейса |
| `IHole3D.DepthType` | api7 | property | `prop ksDepthTypeEnum DepthType` | 10 | Подтверждено | перечень интерфейса |
| `IHole3D.EndFaceType` | api7 | property | `prop ksEndFaceTypeEnum EndFaceType` | 2 | Подтверждено | перечень интерфейса |
| `IHole3D.Update` | api7 | method | `Boolean Update()` | 12 | Подтверждено | перечень интерфейса |
| `ICountersinkHoleParameters.CountersinkType` | api7 | property | `prop ksCountersinkTypeEnum CountersinkType` | 2 | Подтверждено | перечень интерфейса |
| `IConicHoleParameters.ConicType` | api7 | property | `prop ksConicTypeEnum ConicType` | 2 | Подтверждено | перечень интерфейса |
| `IHoleDisposal.BaseSurface` | api7 | property | `prop IModelObject BaseSurface` | 6 | Подтверждено | перечень интерфейса |
| `IHoleDisposal.Perpendicular` | api7 | property | `prop Boolean Perpendicular` | 5 | Подтверждено | перечень интерфейса |
| `IHoleDisposal.Point3DParamSurface` | api7 | property | `prop IKompasAPIObject Point3DParamSurface` | 2 | Подтверждено | перечень интерфейса |
| `IHoleDisposal.OffsetType` | api7 | property | `prop ksPoint3DSurfaceParamTypeEnum OffsetType` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3DParamSurface.Offset1` | api7 | property | `prop Double Offset1` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3DParamSurface.Offset2` | api7 | property | `prop Double Offset2` | 1 | Подтверждено | перечень интерфейса |
| `IPoint3DParamSurface.SetSurfaceObject` | api7 | method | `Boolean SetSurfaceObject(IModelObject NewVal)` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.Rotateds` | api7 | property | `prop Rotateds Rotateds` | 4 | Подтверждено | перечень интерфейса |
| `IAxis3DBy2Points.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IAxis3DBy2Points.Valid` | api7 | property | `prop Boolean Valid` | 1 | Подтверждено | перечень интерфейса |
| `IRotated.Profile` | api7 | property | `prop IModelObject Profile` | 2 | Подтверждено | перечень интерфейса |
| `IRotated.Axis` | api7 | property | `prop IModelObject Axis` | 2 | Подтверждено | перечень интерфейса |
| `IRotated.Direction` | api7 | property | `prop ksDirectionTypeEnum Direction` | 2 | Подтверждено | перечень интерфейса |
| `IRotated.RotatedType` | api7 | property | `prop ksRotatedTypeEnum RotatedType` | 2 | Подтверждено | перечень интерфейса |
| `IRotated.ToroidShapeType` | api7 | property | `prop Boolean ToroidShapeType` | 1 | Подтверждено | перечень интерфейса |
| `IRotated1.OperationResult` | api7 | property | `prop ksOperationResultEnum OperationResult` | 1 | Подтверждено | перечень интерфейса |
| `IThinParameters.Thin` | api7 | property | `prop Boolean Thin` | 1 | Подтверждено | перечень интерфейса |
| `IRotated.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `IFillet.VariableRadiusCount` | api7 | property | `prop Int32 VariableRadiusCount` | 1 | Подтверждено | перечень интерфейса |
| `IFillet.get_VariableRadius` | api7 | method | `Double get_VariableRadius(Int32 Index)` | 1 | Подтверждено | перечень интерфейса |
| `IFillet.get_VariableRadiusPosition` | api7 | method | `Double get_VariableRadiusPosition(Int32 Index)` | 1 | Подтверждено | перечень интерфейса |
| `IFillet.Radius2` | api7 | property | `prop Double Radius2` | 2 | Подтверждено | перечень интерфейса |
| `IFillet.Tangent` | api7 | property | `prop Boolean Tangent` | 2 | Подтверждено | перечень интерфейса |
| `IBoolean.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `IBoolean.BaseObject` | api7 | property | `prop IKompasAPIObject BaseObject` | 1 | Подтверждено | перечень интерфейса |
| `IBoolean.ModifyObjects` | api7 | property | `prop Object ModifyObjects` | 1 | Подтверждено | перечень интерфейса |
| `IBoolean.SaveCopyBaseObject` | api7 | property | `prop Boolean SaveCopyBaseObject` | 1 | Подтверждено | перечень интерфейса |
| `IBoolean.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `ISplitSolid.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `ISplitSolid.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ICut.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `ICut.BuildingType` | api7 | property | `prop ksCutBuildingTypeEnum BuildingType` | 1 | Подтверждено | перечень интерфейса |
| `ICut.ChooseType` | api7 | property | `prop ksChooseType ChooseType` | 3 | Подтверждено | перечень интерфейса |
| `ICut.ChoosePartsType` | api7 | property | `prop ksChoosePartsType ChoosePartsType` | 2 | Подтверждено | перечень интерфейса |
| `ICut.ChooseBodies` | api7 | property | `prop Object ChooseBodies` | 3 | Подтверждено | перечень интерфейса |
| `ICut.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `IBodyReposition.Name` | api7 | property | `prop String Name` | 1 | Подтверждено | перечень интерфейса |
| `IBodyReposition.RepositionBody` | api7 | property | `prop IKompasAPIObject RepositionBody` | 1 | Подтверждено | перечень интерфейса |
| `IBodyReposition.Position` | api7 | property | `prop LocalCoordinateSystem Position` | 3 | Подтверждено | перечень интерфейса |
| `IBodyReposition.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `ILocalCoordinateSystem.OrientationType` | api7 | property | `prop ksOrientationTypeEnum OrientationType` | 1 | Подтверждено | перечень интерфейса |
| `ILocalCoordinateSystem.LocalCSParameters` | api7 | property | `prop IKompasAPIObject LocalCSParameters` | 1 | Подтверждено | перечень интерфейса |
| `ILocalCSEulerParam.PrecessionAngle` | api7 | property | `prop Double PrecessionAngle` | 2 | Подтверждено | перечень интерфейса |
| `ILocalCSEulerParam.NutationAngle` | api7 | property | `prop Double NutationAngle` | 2 | Подтверждено | перечень интерфейса |
| `ILocalCSEulerParam.RotationAngle` | api7 | property | `prop Double RotationAngle` | 2 | Подтверждено | перечень интерфейса |
| `ILocalCoordinateSystem.ParameterType` | api7 | property | `prop ksPoint3DTypeEnum ParameterType` | 1 | Подтверждено | перечень интерфейса |
| `ILocalCoordinateSystem.Parameters` | api7 | property | `prop IKompasAPIObject Parameters` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.Lofts` | api7 | property | `prop Lofts Lofts` | 2 | Подтверждено | перечень интерфейса |
| `ILoft.Closed` | api7 | property | `prop Boolean Closed` | 1 | Подтверждено | перечень интерфейса |
| `ILoft.BuildingType` | api7 | property | `prop ksLoftBuildingType BuildingType` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.Shells` | api7 | property | `prop Shells Shells` | 2 | Подтверждено | перечень интерфейса |
| `IShell.Thickness` | api7 | property | `prop Double Thickness` | 1 | Подтверждено | перечень интерфейса |
| `IShell.ThinType` | api7 | property | `prop ksDirectionTypeEnum ThinType` | 1 | Подтверждено | перечень интерфейса |
| `IShell.DeletedFaces` | api7 | property | `prop Object DeletedFaces` | 1 | Подтверждено | перечень интерфейса |
| `IModelContainer.Evolutions` | api7 | property | `prop Evolutions Evolutions` | 2 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.ModelObjectType` | api7 | property | `prop ksObj3dTypeEnum ModelObjectType` | 1 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.Update` | api7 | method | `Boolean Update()` | 2 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.AddInitialObjects` | api7 | method | `Boolean AddInitialObjects(Object Objects)` | 1 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.IsSuitableDrivenObject` | api7 | method | `Boolean IsSuitableDrivenObject(IModelObject Object)` | 1 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.DrivenObjects` | api7 | property | `prop Object DrivenObjects` | 2 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.OrientationType` | api7 | property | `prop ksPatternExemplarsOrientationTypeEnum OrientationType` | 1 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.SaveInitialOrientation` | api7 | property | `prop Boolean SaveInitialOrientation` | 2 | Подтверждено | перечень интерфейса |
| `ITablePattern.AddInitialObjects` | api7 | method | `Boolean AddInitialObjects(Object Objects)` | 1 | Подтверждено | перечень интерфейса |
| `ITablePattern.FileName` | api7 | property | `prop String FileName` | 2 | Подтверждено | перечень интерфейса |
| `ITablePattern.PointsType` | api7 | property | `prop ksPoint3DTypeEnum PointsType` | 1 | Подтверждено | перечень интерфейса |
| `ITablePattern.OrientationType` | api7 | property | `prop ksPatternExemplarsOrientationTypeEnum OrientationType` | 1 | Подтверждено | перечень интерфейса |
| `ITablePattern.SaveInitialOrientation` | api7 | property | `prop Boolean SaveInitialOrientation` | 2 | Подтверждено | перечень интерфейса |
| `ITablePattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.MasterPattern` | api7 | property | `prop IModelObject MasterPattern` | 2 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.OrientBySample` | api7 | property | `prop Boolean OrientBySample` | 2 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.IsSuitableObject` | api7 | method | `Boolean IsSuitableObject(IModelObject Object)` | 1 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.AddInitialObjects` | api7 | method | `Boolean AddInitialObjects(Object Objects)` | 1 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IPathPattern.Curves` | api7 | property | `prop Object Curves` | 2 | Подтверждено | перечень интерфейса |
| `IPathPattern.Count` | api7 | property | `prop Int32 Count` | 2 | Подтверждено | перечень интерфейса |
| `IPathPattern.ByStep` | api7 | property | `prop Boolean ByStep` | 2 | Подтверждено | перечень интерфейса |
| `IPathPattern.Step` | api7 | property | `prop Double Step` | 2 | Подтверждено | перечень интерфейса |
| `IPathPattern.ReverseDirection` | api7 | property | `prop Boolean ReverseDirection` | 2 | Подтверждено | перечень интерфейса |
| `IPathPattern.SaveInitialOrientation` | api7 | property | `prop Boolean SaveInitialOrientation` | 2 | Подтверждено | перечень интерфейса |
| `IPathPattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Axis1` | api7 | property | `prop IModelObject Axis1` | 2 | Подтверждено | перечень интерфейса |
| `ILinearPattern.InitialObjects` | api7 | property | `prop Object InitialObjects` | 1 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Step1` | api7 | property | `prop Double Step1` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Count1` | api7 | property | `prop Int32 Count1` | 3 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Angle1` | api7 | property | `prop Double Angle1` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Direction1` | api7 | property | `prop Boolean Direction1` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.BoundaryInstancesStepFactor1` | api7 | property | `prop Boolean BoundaryInstancesStepFactor1` | 2 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Axis2` | api7 | property | `prop IModelObject Axis2` | 2 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Step2` | api7 | property | `prop Double Step2` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Count2` | api7 | property | `prop Int32 Count2` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Angle2` | api7 | property | `prop Double Angle2` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Direction2` | api7 | property | `prop Boolean Direction2` | 4 | Подтверждено | перечень интерфейса |
| `ILinearPattern.BoundaryInstancesStepFactor2` | api7 | property | `prop Boolean BoundaryInstancesStepFactor2` | 2 | Подтверждено | перечень интерфейса |
| `ILinearPattern.BuildingType` | api7 | property | `prop ksLinearPatternBuildingTypeEnum BuildingType` | 2 | Подтверждено | перечень интерфейса |
| `ILinearPattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 2 | Подтверждено | перечень интерфейса |
| `ILinearPattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.IsSuitableObject` | api7 | method | `Boolean IsSuitableObject(IModelObject Object)` | 1 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.AddInitialObjects` | api7 | method | `Boolean AddInitialObjects(Object Objects)` | 1 | Подтверждено | перечень интерфейса |
| `ICircularPattern.Axis` | api7 | property | `prop IModelObject Axis` | 2 | Подтверждено | перечень интерфейса |
| `ICircularPattern.InitialObjects` | api7 | property | `prop Object InitialObjects` | 1 | Подтверждено | перечень интерфейса |
| `ICircularPattern.Count1` | api7 | property | `prop Int32 Count1` | 3 | Подтверждено | перечень интерфейса |
| `ICircularPattern.Step1` | api7 | property | `prop Double Step1` | 4 | Подтверждено | перечень интерфейса |
| `ICircularPattern.BoundaryInstancesStepFactor1` | api7 | property | `prop Boolean BoundaryInstancesStepFactor1` | 2 | Подтверждено | перечень интерфейса |
| `ICircularPattern.Count2` | api7 | property | `prop Int32 Count2` | 3 | Подтверждено | перечень интерфейса |
| `ICircularPattern.Step2` | api7 | property | `prop Double Step2` | 4 | Подтверждено | перечень интерфейса |
| `ICircularPattern.BoundaryInstancesStepFactor2` | api7 | property | `prop Boolean BoundaryInstancesStepFactor2` | 2 | Подтверждено | перечень интерфейса |
| `ICircularPattern.StepByAxis` | api7 | property | `prop Double StepByAxis` | 4 | Подтверждено | перечень интерфейса |
| `ICircularPattern.ReverseDirection` | api7 | property | `prop Boolean ReverseDirection` | 4 | Подтверждено | перечень интерфейса |
| `ICircularPattern.SaveInitialOrientation` | api7 | property | `prop Boolean SaveInitialOrientation` | 4 | Подтверждено | перечень интерфейса |
| `ICircularPattern.BuildingType` | api7 | property | `prop ksCircularPatternBuildingTypeEnum BuildingType` | 2 | Подтверждено | перечень интерфейса |
| `ICircularPattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 2 | Подтверждено | перечень интерфейса |
| `ICircularPattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IMirrorPattern.InitialObjects` | api7 | property | `prop Object InitialObjects` | 1 | Подтверждено | перечень интерфейса |
| `IMirrorPattern.Plane` | api7 | property | `prop IModelObject Plane` | 2 | Подтверждено | перечень интерфейса |
| `IMirrorPattern.SaveInitialObjects` | api7 | property | `prop Boolean SaveInitialObjects` | 6 | Подтверждено | перечень интерфейса |
| `IChooseBodies7.ChooseBodiesType` | api7 | property | `prop ksChooseBodiesType ChooseBodiesType` | 1 | Подтверждено | перечень интерфейса |
| `IChooseBodies7.Bodies` | api7 | property | `prop Object Bodies` | 1 | Подтверждено | перечень интерфейса |
| `IMirrorPattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 1 | Подтверждено | перечень интерфейса |
| `IPointDrivenPattern.ProjectionPoints` | api7 | property | `prop Boolean ProjectionPoints` | 1 | Подтверждено | перечень интерфейса |
| `ITablePattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 1 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 1 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.AllowNesting` | api7 | property | `prop Boolean AllowNesting` | 1 | Подтверждено | перечень интерфейса |
| `IDerivedPattern.AllowDeleted` | api7 | property | `prop Boolean AllowDeleted` | 1 | Подтверждено | перечень интерфейса |
| `IMirrorPattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 1 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.GeometryPattern` | api7 | property | `prop Boolean GeometryPattern` | 1 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.InitialObjects` | api7 | property | `prop Object InitialObjects` | 1 | Подтверждено | перечень интерфейса |
| `IFeaturePattern.InstanceDeletedIndexes` | api7 | property | `prop Object InstanceDeletedIndexes` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingObject1.Constraints` | api7 | property | `prop Object Constraints` | 2 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.ConstraintType` | api7 | property | `prop ksConstraintTypeEnum ConstraintType` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.Partner` | api7 | property | `prop Object Partner` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.Index` | api7 | property | `prop Int32 Index` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.PartnerIndex` | api7 | property | `prop Int32 PartnerIndex` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.SegmentIndex` | api7 | property | `prop Int32 SegmentIndex` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.PartnerSegmentIndex` | api7 | property | `prop Int32 PartnerSegmentIndex` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.Valid` | api7 | property | `prop Boolean Valid` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.Value` | api7 | property | `prop Double Value` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.Expression` | api7 | property | `prop String Expression` | 1 | Подтверждено | перечень интерфейса |
| `IParametriticConstraint.Variable` | api7 | property | `prop String Variable` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingObject1.NewConstraint` | api7 | method | `ParametriticConstraint NewConstraint()` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingObject1.DeleteConstraints` | api7 | method | `Boolean DeleteConstraints()` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingObject1.ConstraintsState` | api7 | property | `prop ksObjectConstraintsStateEnum ConstraintsState` | 1 | Подтверждено | перечень интерфейса |
| `IKompasAPIObject.Parent` | api7 | property | `prop IKompasAPIObject Parent` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.LineSegments` | api7 | property | `prop LineSegments LineSegments` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.Arcs` | api7 | property | `prop Arcs Arcs` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.PolyLines2D` | api7 | property | `prop PolyLines2D PolyLines2D` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.Nurbses` | api7 | property | `prop Nurbses Nurbses` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.Beziers` | api7 | property | `prop Beziers Beziers` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.Rectangles` | api7 | property | `prop Rectangles Rectangles` | 1 | Подтверждено | перечень интерфейса |
| `IDrawingContainer.Points` | api7 | property | `prop Points Points` | 1 | Подтверждено | перечень интерфейса |
| `IPoint.X` | api7 | property | `prop Double X` | 2 | Подтверждено | перечень интерфейса |
| `IPoint.Y` | api7 | property | `prop Double Y` | 2 | Подтверждено | перечень интерфейса |
| `ISketch.GetPoint3D` | api7 | method | `Boolean GetPoint3D(Double XIn, Double YIn, Double& XOut, Double& YOut,` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument1.GetObjectId` | api7 | method | `String GetObjectId(IKompasAPIObject Object, IKompasAPIObject Parent)` | 2 | Подтверждено | перечень интерфейса |
| `IKompasAPIObject.Type` | api7 | property | `prop KompasAPIObjectTypeEnum Type` | 1 | Подтверждено | перечень интерфейса |
| `IModelObject.Name` | api7 | property | `prop String Name` | 2 | Подтверждено | перечень интерфейса |
| `ILineSegment.Angle` | api7 | property | `prop Double Angle` | 1 | Подтверждено | перечень интерфейса |
| `IArc.X1` | api7 | property | `prop Double X1` | 1 | Подтверждено | перечень интерфейса |
| `IArc.Y1` | api7 | property | `prop Double Y1` | 1 | Подтверждено | перечень интерфейса |
| `IArc.X2` | api7 | property | `prop Double X2` | 1 | Подтверждено | перечень интерфейса |
| `IArc.Y2` | api7 | property | `prop Double Y2` | 1 | Подтверждено | перечень интерфейса |
| `IArc.X3` | api7 | property | `prop Double X3` | 1 | Подтверждено | перечень интерфейса |
| `IArc.Y3` | api7 | property | `prop Double Y3` | 1 | Подтверждено | перечень интерфейса |
| `IPolyLine2D.PointsCount` | api7 | property | `prop Int32 PointsCount` | 1 | Подтверждено | перечень интерфейса |
| `IPolyLine2D.Closed` | api7 | property | `prop Boolean Closed` | 1 | Подтверждено | перечень интерфейса |
| `IBezier.PointsCount` | api7 | property | `prop Int32 PointsCount` | 1 | Подтверждено | перечень интерфейса |
| `IBezier.Closed` | api7 | property | `prop Boolean Closed` | 1 | Подтверждено | перечень интерфейса |
| `INurbs.Closed` | api7 | property | `prop Boolean Closed` | 1 | Подтверждено | перечень интерфейса |
| `IPolyLine2D.GetPoint` | api7 | method | `Boolean GetPoint(Int32 Index, Double& X, Double& Y)` | 1 | Подтверждено | перечень интерфейса |
| `IBezier.GetPoint` | api7 | method | `Boolean GetPoint(Int32 Index, Double& XBase, Double& YBase, Double& XL` | 1 | Подтверждено | перечень интерфейса |
| `ISketch.Plane` | api7 | property | `prop IModelObject Plane` | 2 | Подтверждено | перечень интерфейса |
| `ISketch.Update` | api7 | method | `Boolean Update()` | 1 | Подтверждено | перечень интерфейса |
| `IKompasDocument1.FindObjectById` | api7 | method | `IKompasAPIObject FindObjectById(String Id, IKompasAPIObject Parent)` | 1 | Подтверждено | перечень интерфейса |
| `IConnectionPointContainer.FindConnectionPoint` | adapter-twins | method | `Void FindConnectionPoint(Guid& riid, IConnectionPoint& point)` | 1 | не проверено | - |

## 6. Типы объектов

Проверено по документированной таблице: 15, расхождений 1, констант без названного имени 26.

## 7. Находки

### F-03 - дефект документации в коде (названо имя, которого нет в таблице)

Серьёзность: низкая.

doc-блок константы называет идентификатор, отсутствующий в документированной таблице типов объектов: PipeElement=673 при o3d_PipeElement

Исправление: назвать документированное имя; значение при этом измерено и не меняется

### F-05 - заявка не подтверждена вызовами (отказ сторожа)

Серьёзность: средняя.

55 строк(и): ASM-11.nested.placement_set, ASM-12.nested.source_replace, BOM-01.bom.summary, BOM-02.bom.export, BOM-03.component.properties, BOM-04.specification.read, DRW-07.section_view.create.stepped, DRW-07.section_view.geometry_validation, DRW-07.section_view.rebuild, DRW-08.sheet_format, DRW-09.dimension.angular, DRW-09.dimension.diametral_position

Исправление: маршрут строки, посвящённая строка приёмки или понижение заявки

### F-06 - пробел трассируемости (действие не названо строкой)

Серьёзность: низкая.

47 строк(и): ASM-11.nested.placement_set, ASM-12.nested.source_replace, BOM-01.bom.summary, BOM-02.bom.export, BOM-03.component.properties, BOM-04.specification.read, DRW-07.section_view.create.stepped, DRW-07.section_view.rebuild, DRW-08.sheet_format, DRW-09.dimension.angular, DRW-09.dimension.diametral_position, DRW-09.dimension.text

Исправление: назвать действие в имени строки или объявить маршрут строки

### F-20 - инструмент на проводе без присутствия в записях покрытия

Серьёзность: средняя.

3 инструмент(ов) не названы ни своей строкой, ни маршрутом, ни схемой: kompas_describe_operation, kompas_find_operations, kompas_run

Исправление: назвать инструмент в маршруте строки, которая его исполняет, или объявить его вне покрытия режимов

## 8. Что осталось неподтверждённым

- `report_route_check` - в текущих отчётах приёмки поле режима аргументов (`args_keys`) есть, но отдельный сторож «отчёт прежней редакции прибора» не строился: перевыпуск отчёта на текущей поставке делает его неприменимым
- `com_snapshot_check` - снапшот COM-маршрутов больше не отдельный файл: инвентарь строится в самом аудите (`api-audit-routes.py`) и сверяется по времени правки исходников адаптера

