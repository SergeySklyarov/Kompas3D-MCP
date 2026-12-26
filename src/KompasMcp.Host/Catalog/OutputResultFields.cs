namespace KompasMcp.Host.Catalog;

/// <summary>Field names of an operation's <c>result</c>, measured in an acceptance run.</summary>
/// <remarks>MEASURED: the union of the keys each operation answered with in that run; NOT claimed
/// complete, which is why the payload stays open (<c>additionalProperties: true</c>) with no required
/// field. INVARIANT: a field read from a real value (<c>double</c>/<c>float</c>/<c>decimal</c> in code,
/// from COM or computed) is <c>number</c>, even when the measured value was whole; <c>integer</c> is for
/// counters, indexes, revisions, codes and identifiers only.
/// History: docs/decisions/contracts.md#output-schema-depth</remarks>
public static class OutputResultFields
{
    /// <summary>Name and JSON type of each measured field; an empty type means "observed with
    /// more than one type", so no type is claimed.</summary>
    public static IReadOnlyList<(string Name, string Type)> Of(string tool) =>
        ByTool.TryGetValue(tool, out var fields) ? fields : Array.Empty<(string, string)>();

    private static IReadOnlyDictionary<string, (string Name, string Type)[]> ByTool { get; } =
        new Dictionary<string, (string Name, string Type)[]>(StringComparer.Ordinal)
        {
            ["kompas_add_dimension"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("dimension", "object"),
                ("document_id", "string"), ("geometry_overlaps", "array"), ("overlaps", "array"),
                ("read_angle_deg", "number"),
                ("requested_angle_deg", "number"), ("revision", "integer"),
                ("verification", "object"), ("warnings", "array")
            },
            ["kompas_capabilities"] = new[]
            {
                ("cad_channel", "string"), ("environment_unavailable", "string"),
                ("host_pid", "integer"), ("host_process_bitness", "string"),
                ("host_runtime", "string"), ("install_root", "string"),
                ("interop_directory", "string"), ("interop_loaded", "array"),
                ("interop_probed", "array"), ("kompas_process_name", "string"),
                ("kompas_process_name_source", "string"), ("local_server", "string"),
                ("machine_bitness", "string"), ("operations", "array"),
                ("operations_note", "string"), ("operations_via_run", "array"),
                ("os", "string"), ("process_bitness", "string"),
                ("read_only_roots", "array"), ("reason", "string"), ("remedy", "string"),
                ("rot_kompas_entries", "integer"), ("rot_kompas_entries_failure", "string"),
                ("rot_kompas_entries_unavailable", "string"), ("running_instances", "integer"),
                ("server_version", "string"), ("session_state", "string"),
                ("tool_count", "integer"), ("tools", "array"), ("worker_runtime", "string"),
                ("writable_roots", "array")
            },
            ["kompas_check_text_overlap"] = new[]
            {
            ("geometry_overlaps", "array"), ("notes", "array"), ("overlaps", "array"),
                ("texts_checked", "integer"), ("verification", "object"),
                ("document_id", "string"),
                ("revision", "integer")
            },
            ["kompas_checkpoint"] = new[]
            {
            ("application_id", "string"), ("bytes_total", "integer"), ("checkpoint_id", "string"),
                ("closed", "array"), ("dirty_before", "boolean"), ("document_id", "string"),
                ("document_id_after", ""), ("document_path", "string"), ("document_path_after", "string"),
                ("dropped", "boolean"), ("external_parts", "string"), ("files", "array"),
                ("files_deleted", "array"), ("files_failed", "array"), ("files_restored", "array"),
                ("kind", "string"), ("label", ""), ("notes", "array"), ("partial_effects", "boolean"),
                ("path", "string"), ("reopened", "boolean"), ("revision", "integer"),
                ("revision_after", ""), ("saved", "boolean"),
                ("verification", "object")
            },
            ["kompas_list_checkpoints"] = new[]
            {
            ("checkpoints", "array"), ("count", "integer"), ("document_path", "string"),
                ("limit", "integer"), ("path", "string"), ("unreadable", "array"),
                ("verification", "object")
            },
            ["kompas_bind_parameter"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("diagnostics", "array"),
                ("document_id", "string"), ("expected_volume_matched", ""), ("expected_volume_mm3", ""),
                ("expression_read_back", "string"), ("feature_ref", "string"), ("parameter_name", "string"),
                ("parameter_note", "string"), ("rebuild_succeeded", "boolean"),
                ("requested_expression", "string"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("value_after", "number"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "number"),
                ("volume_delta_mm3", "number"), ("warnings", ""),
                ("body_refs", "array")
            },
            ["kompas_boolean"] = new[]
            {
            ("body_refs", "array"), ("checks", "array"), ("consumed_inputs", "array"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("feature_ref", "string"),
                ("keep_tools", "boolean"), ("operation", "string"), ("result_bodies", "array"),
                ("revision", "integer"), ("saved_tools", "array"), ("total_volume_mm3", "number"),
                ("unverified_aspects", "array"), ("volume_note", "string"), ("warnings", "array")
            },
            ["kompas_chamfer"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("distance1_read_back_mm", "number"),
                ("distance2_read_back_mm", "number"), ("document_id", "string"), ("edge_count", "integer"),
                ("edge_unwrap_route", "string"), ("feature_ref", "object"), ("revision", "integer"),
                ("transfer_read_back", "boolean"), ("verification", "object"), ("volume_mm3", "number"),
                ("warnings", "array")
            },
            ["kompas_close_document"] = new[]
            {
            ("closed", "boolean"), ("document_id", "string")
            },
            ["kompas_connect"] = new[]
            {
            ("application", "object"), ("application_id", "string"), ("application_visible_by_com", "boolean"),
                ("application_window_visible_by_windows", "boolean"), ("connected_as", "string"),
                ("document_visible_titles", "array"), ("documents_visible", "boolean"),
                ("executable_path", "string"), ("open_document_count", "integer"), ("ownership", "string"),
                ("process_id", "integer"), ("version", "string"), ("visibility_observation_error", ""),
                ("visible", "boolean"), ("window_handle", "integer"),
                ("notes", "array")
            },
            ["kompas_copy_geometry"] = new[]
            {
            ("bodies_after", "integer"), ("bodies_before", "integer"), ("copy_index", "integer"),
                ("object_kind", "string"), ("source_path", "string"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "")
            },
            ["kompas_create_aux_geometry"] = new[]
            {
            ("angle_deg", "number"), ("axis_count", "integer"), ("base_name", "string"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("diagnostics", "array"),
                ("direction", "boolean"), ("direction_mm", "array"), ("document_id", "string"),
                ("kind", "string"), ("line_name", "string"), ("mode", "string"), ("name", "string"),
                ("offset_mm", "number"), ("plane_count", "integer"), ("point_count", "integer"),
                ("point_mm", "array"), ("reference_id", "string"), ("revision", "integer"),
                ("sub_kind", "string"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_create_document"] = new[]
            {
            ("application_id", "string"), ("body_count", "integer"), ("component_count", "integer"),
                ("dirty", "boolean"), ("document_active_reported", "boolean"), ("document_visible", "boolean"),
                ("documents_visible_mode", "boolean"), ("external_change_detection", "string"),
                ("feature_count", "integer"), ("fingerprint", "string"), ("gabarit", ""), ("id", "string"),
                ("kind", "string"), ("origin", "array"), ("path", ""), ("revision", "integer"),
                ("sheet", "object"), ("unit_system", "string"), ("unverified_aspects", "array"),
                ("verification", "object")
            },
            ["kompas_create_drawing_views"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"),
                ("created_count", "integer"), ("document_id", "string"), ("revision", "integer"),
                ("title_block_changes", "array"), ("verification", "object"), ("views", "array")
            },
            ["kompas_create_mate"] = new[]
            {
            ("alignment_read", "string"), ("alignment_requested", "string"), ("by_sample", "boolean"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("face_normals_dot", "number"), ("mate", "object"), ("mate_count", "integer"),
                ("mate_ref", "object"), ("origins_after_mm", "array"), ("origins_before_mm", "array"),
                ("plane_read", "boolean"), ("revision", "integer"), ("sample1", "string"),
                ("sample2", "string"), ("valid", "boolean"), ("verification", "object")
            },
            ["kompas_create_section"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("mode", "boolean"), ("notes", "array"), ("revision", "integer"), ("sections", "array"),
                ("sections_count_after", "integer"), ("sections_count_before", "integer"),
                ("steps_written", "array"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_create_section_view"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("revision", "integer"), ("section", "object"), ("verification", "object")
            },
            ["kompas_create_sheet_metal_bend"] = new[]
            {
            ("bend", "object"), ("bend_ref", "object"), ("bends_after", "integer"),
                ("bends_before", "integer"), ("body", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("revision", "integer"),
                ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_create_sheet_metal_body"] = new[]
            {
            ("bodies_after", "integer"), ("bodies_before", "integer"), ("body", "object"),
                ("body_ref", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("revision", "integer"),
                ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_create_sheet_metal_cut"] = new[]
            {
            ("body", "object"), ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("cut", "object"),
                ("cut_ref", "object"), ("cuts_after", "integer"), ("cuts_before", "integer"),
                ("document_id", "string"), ("faces_after", "number"), ("faces_before", "number"),
                ("gabarit_after", "string"), ("gabarit_before", "string"), ("revision", "integer"),
                ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_create_sheet_metal_hole"] = new[]
            {
            ("body", "object"), ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("hole", "object"), ("hole_ref", "object"), ("holes_after", "integer"),
                ("holes_before", "integer"), ("revision", "integer"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_create_sketch"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("body_refs", "array"), ("face_ref", "string"), ("id", "string"), ("kind", "string"), ("revision", "integer"),
                ("semantic_hint", "string"), ("support", "string")
            },
            ["kompas_create_sketch_constraint"] = new[]
            {
            ("applied", "boolean"), ("constraint_count_after", "integer"),
                ("constraint_count_before", "integer"), ("constraint_type", "string"),
                ("constraints", "array"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("notes", "array"),
                ("object_ref", "string"), ("relation_expected", "number"), ("relation_measured", "number"),
                ("relation_tolerance", "number"), ("revision", "integer"), ("route", "string"),
                ("state_name", "string"), ("state_raw", "integer"), ("type_code", "integer"),
                ("unverified_aspects", "array"), ("verified_relation", "string"),
                ("body_refs", "array")
            },
            ["kompas_create_sketch_dimension"] = new[]
            {
            ("applied", "boolean"), ("association_as_merge_points", "integer"),
                ("association_created", "boolean"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("dimension_points_count", "integer"), ("dimension_ref", "string"),
                ("dimension_variable", "string"), ("document_id", "string"), ("expression", "string"),
                ("fixed_dim_created", "boolean"),
                ("geometry_after", "number"), ("geometry_before", "number"), ("geometry_name", "string"),
                ("kind", "string"), ("length_after_mm", "number"), ("length_before_mm", "number"),
                ("notes", "array"), ("object_ref", "string"), ("points_match_segment", "boolean"),
                ("revision", "integer"), ("route", "string"), ("second_object_ref", "string"),
                ("value_deg", "number"), ("value_dim_created", "boolean"), ("value_mm", "number"),
                ("value_read", "number"), ("value_unit", "string"),
                ("body_refs", "array")
            },
            ["kompas_create_thread"] = new[]
            {
            ("body_refs", "array"), ("auto_diameter", "boolean"), ("auto_length", "boolean"), ("base_kind", "string"),
                ("base_ref", ""), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("designation", "string"), ("document_id", "string"),
                ("faces_after", "number"),
                ("faces_before", "number"), ("family", "string"), ("feature_ref", "object"),
                ("final_border_ref", ""), ("initial_border_ref", ""), ("internal", "boolean"),
                ("left_hand", "boolean"), ("length_mm", "number"), ("limit_points", "array"),
                ("nominal_diameter_mm", "number"),
                ("pitch_mm", "number"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("standard", "string"), ("verification", "object"),
                ("volume_after_mm3", "number"),
                ("volume_before_mm3", "number"), ("warnings", "array")
            },
            ["kompas_create_variable"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("diagnostics", "array"),
                ("document_id", "string"), ("expression", "string"), ("external", "boolean"),
                ("name", "string"), ("note", "string"), ("read_back_verified", "boolean"),
                ("requested_expression", "string"), ("requested_external", "boolean"),
                ("requested_name", "string"), ("requested_value", "number"), ("revision", "integer"),
                ("revision_after", "integer"), ("revision_before", "integer"), ("value", "number"),
                ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_cut_by_plane"] = new[]
            {
            ("body_refs", "array"), ("checks", "array"), ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("feature_ref", "string"), ("kept_side", "string"), ("plane_normal_mm", "array"),
                ("plane_point_mm", "array"), ("remaining", "object"), ("revision", "integer"),
                ("untouched_bodies", "array"), ("unverified_aspects", "array"), ("warnings", "")
            },
            ["kompas_delete_component"] = new[]
            {
            ("component_ref", "object"), ("components_after", "integer"), ("components_before", "integer"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"),
                ("dependent_mates", "array"), ("dependent_mates_disposition", "string"),
                ("document_id", "string"), ("revision", "integer"), ("source_path", "string"),
                ("verification", "object"), ("warnings", "array")
            },
            ["kompas_delete_faces"] = new[]
            {
            ("body_refs", "array"), ("area_after_mm2", "number"), ("area_before_mm2", "number"), ("body_count_after", "integer"),
                ("body_count_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("face_count", "integer"),
                ("faces_after", "integer"), ("faces_before", "integer"), ("mode", "string"),
                ("notes", "array"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("update_accepted", "boolean"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "number"), ("warnings", "")
            },
            ["kompas_delete_feature"] = new[]
            {
            ("body_refs", "array"), ("candidate_dependents", "array"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("deleted", "boolean"), ("document_id", "string"),
                ("feature_name", "string"), ("features_after", "integer"), ("features_before", "integer"),
                ("removed_objects", "array"), ("revision", "integer"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "number"), ("warnings", "")
            },
            ["kompas_delete_mate"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("mate_count_after", "integer"), ("mate_count_before", "integer"), ("mate_ref", "object"),
                ("revision", "integer"), ("verification", "object")
            },
            ["kompas_delete_section_view"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"),
                ("cut_line_deleted", "boolean"), ("document_id", "string"), ("remaining_views", "integer"),
                ("revision", "integer"), ("verification", "object"), ("view_deleted", "boolean")
            },
            ["kompas_delete_sketch_constraint"] = new[]
            {
            ("all", "boolean"), ("applied", "boolean"), ("constraint_count_after", "integer"),
                ("constraint_count_before", "integer"), ("constraints", "array"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("notes", "array"),
                ("object_ref", "string"), ("revision", "integer"), ("route", "string"),
                ("state_name", "string"), ("state_raw", "integer"),
                ("body_refs", "array")
            },
            ["kompas_disconnect"] = new[]
            {
            ("application_id", "string"), ("disconnected", "boolean"), ("owned_instance_shutdown", "object")
            },
            ["kompas_draft"] = new[]
            {
            ("body_refs", "array"), ("angle_read_back_deg", "number"), ("base_kind", "string"), ("bodies_after", "integer"),
                ("bodies_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("direction_read_back", "string"), ("document_id", "string"),
                ("face_count", "integer"), ("family", "string"), ("feature_ref", "object"),
                ("reverse_read_back", ""), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("verification", "object"), ("volume_after_mm3", "number"),
                ("volume_before_mm3", "number"), ("warnings", "array")
            },
            ["kompas_draft_from_edges"] = new[]
            {
            ("body_refs", "array"), ("angle_read_back_deg", "number"), ("base_kind", ""), ("bodies_after", "integer"),
                ("bodies_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("direction_read_back", ""), ("document_id", "string"),
                ("face_count", "integer"), ("family", "string"), ("feature_ref", "object"),
                ("reverse_read_back", "boolean"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("verification", "object"), ("volume_after_mm3", "number"),
                ("volume_before_mm3", "number"), ("warnings", "array")
            },
            ["kompas_edit_sheet_metal_body"] = new[]
            {
            ("body_after", "object"), ("body_before", "object"), ("body_ref", "object"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("revision", "integer"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_edit_sketch"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"),
                ("body_refs", "array"),
                ("deleted_entities", "integer"), ("document_id", "string"), ("edit_closed_out", "boolean"),
                ("entity_count", "integer"), ("expected_deleted", "integer"), ("kinds", "array"),
                ("profile_area_mm2", "number"), ("profile_area_unavailable", "string"),
                ("revision", "integer")
            },
            ["kompas_edit_sketch_entity"] = new[]
            {
            ("action", "string"), ("address", "string"), ("applied", "boolean"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("entity_count_after", "integer"),
                ("entity_count_before", "integer"), ("kind_after", "string"), ("layer_after", "integer"),
                ("notes", "array"), ("resolved_after", "boolean"), ("revision", "integer"),
                ("route", "string"),
                ("body_refs", "array")
            },
            ["kompas_edit_view"] = new[]
            {
            ("after", "object"), ("before", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("revision", "integer"),
                ("verification", "object")
            },
            ["kompas_export_bom"] = new[]
            {
            ("byte_length", "integer"), ("format", "string"), ("instances", "integer"), ("notes", "array"),
                ("output_path", "string"), ("rows", "integer"), ("sha256", "string")
            },
            ["kompas_export_drawing"] = new[]
            {
            ("byte_length", "integer"), ("convert_result", "integer"), ("document_id", "string"),
                ("format", "string"), ("output_path", "string"), ("revision", "integer"),
                ("signature", "string"), ("verification", "object")
            },
            ["kompas_export_flat_dxf"] = new[]
            {
            ("byte_length", "integer"), ("contour", "object"), ("contour_area_mm2", "number"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("entity_counts", "object"), ("face_area_mm2", "number"), ("inner_loops", "integer"),
                ("layer", "string"), ("loops", "integer"), ("normal", "array"), ("outer_loops", "integer"),
                ("output_path", "string"), ("reached_level", "string"), ("revision", "integer"),
                ("thickness_mm", "number"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_export_iges"] = new[]
            {
            ("byte_length", "integer"), ("directory_records", "integer"), ("document_id", "string"),
                ("entity_count", "integer"), ("global_records", "integer"), ("output_path", "string"),
                ("parameter_records", "integer"), ("reached_level", "string"), ("revision", "integer"),
                ("sha256", "string"), ("source_revision", "integer"), ("start_records", "integer"),
                ("terminate_records", "integer"), ("units_flag", ""), ("units_mm_per_unit", ""),
                ("units_name", ""), ("unverified_aspects", "array")
            },
            ["kompas_export_image"] = new[]
            {
            ("applied_scale", "number"), ("applied_view", "string"),
                ("auxiliary_hidden_before", "boolean"), ("auxiliary_hidden_during", "boolean"),
                ("auxiliary_note", "string"), ("auxiliary_restored", "boolean"),
                ("auxiliary_scope", "string"), ("bytes_count", "integer"),
                ("captured_at", "string"), ("document_changed_after", "boolean"),
                ("document_changed_before", "boolean"), ("document_id", "string"), ("format", "string"),
                ("image_base64", "string"), ("mime_type", "string"), ("pixel_height", "integer"),
                ("pixel_width", "integer"), ("previous_view", "string"), ("probe_long_side_px", "integer"),
                ("raster_route", "string"), ("reached_level", "string"), ("requested_view", "string"),
                ("revision", "integer"), ("save_path", "string"), ("save_path_from_memory", "boolean"),
                ("sha256", "string"), ("sizing", "string"), ("sizing_note", "string"),
                ("target_long_side_px", "integer"), ("unverified_aspects", "array"), ("view_cause", "string"),
                ("view_note", "string"), ("view_projection_scheme", "integer"),
                ("view_read_attempts", "integer"), ("view_read_failures", "integer"),
                ("view_restored", "boolean")
            },
            ["kompas_export_sheet_metal_flat_dxf"] = new[]
            {
            ("body_unfolded", "boolean"), ("byte_length", "integer"), ("contour", "object"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("flat_height_mm", "number"), ("flat_width_mm", "number"), ("output_path", "string"),
                ("reached_level", "string"), ("revision", "integer"), ("unfold_kind", "string"),
                ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_export_step"] = new[]
            {
            ("byte_length", "integer"), ("document_id", "string"), ("instance_count", "integer"),
                ("output_path", "string"), ("reached_level", "string"), ("revision", "integer"),
                ("schema", "string"), ("sha256", "string"), ("source_revision", "integer"),
                ("unique_solids", "integer"), ("units", "string"), ("unverified_aspects", "array")
            },
            ["kompas_export_stl"] = new[]
            {
            ("applied_angle_deg", "number"), ("applied_length_mm", "number"), ("binary_requested", "boolean"),
                ("body_box", "object"), ("box_deviation_mm", "number"), ("box_tolerance_mm", "number"),
                ("bytes", "integer"), ("document_id", "string"), ("file_kind_detected", "string"),
                ("format", "string"), ("format_binary_setting_read_back", "boolean"),
                ("format_binary_written", "boolean"), ("mesh_step_mm", "number"), ("reached_level", "string"),
                ("revision", "integer"), ("source_revision", "integer"), ("target_path", "string"),
                ("triangle_box", "object"), ("triangle_count", "integer"), ("triangle_count_source", "string"),
                ("unverified_aspects", "array"), ("verification", "object"), ("warnings", "array")
            },
            ["kompas_extrude"] = new[]
            {
            ("body_refs", "array"), ("body_changes", "array"), ("body_count", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("direction_resolved", "string"), ("document_id", "string"),
                ("document_volume_after_mm3", "number"), ("document_volume_before_mm3", "number"),
                ("feature_ref", "object"), ("material_added_toward", "string"),
                ("material_removed_toward", "string"), ("material_toward_requested", "string"),
                ("material_toward_requested_axis", "array"), ("material_toward_sketch_normal", "array"),
                ("material_toward_source", "string"), ("material_toward_unavailable", ""),
                ("revision", "integer"), ("target_body_index", "integer"), ("verification", "object"),
                ("volume_delta_basis", "string"), ("volume_delta_mm3", "number"), ("volume_mm3", "number"),
                ("volume_note", "string"), ("warnings", "array")
            },
            ["kompas_fillet"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("edge_count", "integer"),
                ("edge_unwrap_route", "string"), ("feature_ref", "object"), ("radius_read_back_mm", "number"),
                ("revision", "integer"), ("verification", "object"), ("volume_mm3", "number"),
                ("warnings", ""), ("created_point_refs", "array"), ("variable_radius_on", "boolean"),
                ("variable_radius_building_type", "string"), ("variable_radius_count", "integer"),
                ("variable_radius_points", "array")
            },
            ["kompas_full_fillet"] = new[]
            {
                ("body_refs", "array"), ("body_count", "integer"), ("center_face_count", "integer"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("feature_ref", "object"), ("radius_mm", "number"), ("revision", "integer"),
                ("side1_face_count", "integer"), ("side2_face_count", "integer"),
                ("tangent_read_back", "boolean"), ("verification", "object"), ("volume_mm3", "number"),
                ("warnings", "array")
            },
            ["kompas_pipe_element"] = new[]
            {
                ("body_refs", "array"), ("body_count_after", "integer"), ("body_count_before", "integer"),
                ("building_type", "string"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("expected_volume_mm3", "number"),
                ("face_count_after", "integer"), ("face_count_before", "integer"),
                ("feature_ref", "object"), ("inner_diameter_mm", "number"),
                ("measured_inner_diameters_mm", "array"), ("measured_outer_diameters_mm", "array"),
                ("notes", "array"), ("operation", "string"), ("operation_result", "string"),
                ("outer_diameter_mm", "number"), ("path_length_mm", "number"),
                ("pipe_count_after", "integer"), ("pipe_count_before", "integer"),
                ("revision", "integer"), ("verification", "object"), ("volume_after_mm3", "number"),
                ("volume_before_mm3", "number"), ("volume_delta_mm3", "number"), ("warnings", "array")
            },
            ["kompas_remove_body"] = new[]
            {
                ("body_refs", "array"), ("body_count_before", "integer"), ("body_count_after", "integer"),
                ("candidate_dependents", "array"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"),
                ("features_with_error", "array"), ("feature_ref", "object"), ("notes", "array"),
                ("remaining_bodies", "array"), ("removed_bodies", "array"), ("revision", "integer"),
                ("verification", "object"), ("volume_after_mm3", "number"),
                ("volume_before_mm3", "number"), ("warnings", "array")
            },
            ["kompas_finish_sketch"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("profile_closed_confirmed", "boolean"), ("profile_input_check", "string"),
                ("profile_input_reason", "string"), ("revision", "integer"), ("unverified_aspects", "array"),
                ("warnings", "array"),
                ("body_refs", "array")
            },
            ["kompas_get_bom"] = new[]
            {
            ("group_by", "string"), ("instances", "integer"), ("instances_walked", "integer"),
                ("notes", "array"), ("route", "string"), ("rows", "array"), ("skipped", "object"),
                ("unique_files", "integer"), ("verification", "object")
            },
            ["kompas_get_color"] = new[]
            {
            ("notes", "array"), ("state", "object"), ("target", "string"), ("target_ref", "string"),
                ("verification", "object"),
                ("document_id", "string"),
                ("revision", "integer")
            },
            ["kompas_get_context"] = new[]
            {
            ("application_id", "string"), ("body_count", "integer"), ("component_count", "integer"),
                ("dirty", "boolean"), ("document_active_reported", "boolean"),
                ("document_visible", "boolean"), ("documents_visible_mode", "boolean"),
                ("external_change_detection", "string"), ("feature_count", "integer"),
                ("fingerprint", "string"), ("gabarit", "object"), ("id", "string"), ("kind", "string"),
                ("origin", "array"), ("path", "string"), ("revision", "integer"), ("sheet", "object"),
                ("unit_system", "string"), ("unverified_aspects", "array"), ("verification", "object")
            },
            ["kompas_get_title_block"] = new[]
            {
            ("cells", "array"), ("notes", "array"), ("tables_gabarits", "array"),
                ("verification", "object"),
                ("document_id", "string"),
                ("revision", "integer")
            },
            ["kompas_hole"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("center_mm", "array"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("countersink_depth_read_back_mm", "number"),
                ("depth_read_back_mm", "number"), ("diameter_read_back_mm", "number"),
                ("document_id", "string"), ("feature_ref", "object"), ("mode", "string"),
                ("placement_route", "string"), ("revision", "integer"), ("verification", "object"),
                ("volume_mm3", "number"), ("warnings", "")
            },
            ["kompas_import_step"] = new[]
            {
            ("body_count", "integer"), ("component_count", "integer"), ("created_document_ids", "array"),
                ("created_document_kinds", "array"), ("desired_kind_check", "object"),
                ("reached_level", "string"), ("trace", "array"), ("unverified_aspects", "array")
            },
            ["kompas_insert_component"] = new[]
            {
            ("component", "object"), ("component_count", "integer"), ("component_ref", "object"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("revision", "integer"), ("verification", "object")
            },
            ["kompas_link_specification"] = new[]
            {
            ("applied", "boolean"), ("document_changed", "boolean"), ("document_id", "string"),
                ("link_type", "string"), ("link_type_code", "integer"), ("link_type_requested", "string"),
                ("notes", "array"), ("revision_after", "integer"), ("route", "string"),
                ("specification_document_name_read_back", "string")
            },
            ["kompas_loft"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("bounds_mm", "object"), ("building", "string"), ("closed", "boolean"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("coupling_count", "integer"),
                ("couplings", "array"), ("document_id", "string"), ("feature_ref", "object"),
                ("notes", "array"), ("revision", "integer"), ("section_count", "integer"),
                ("verification", "object"), ("volume_mm3", "number"), ("warnings", "")
            },
            ["kompas_measure_gap"] = new[]
            {
            ("angle_deg", "number"), ("is_angle_valid", "boolean"), ("measure_result", "string"),
                ("min_distance_mm", "number"), ("min_points_mm", "array"), ("notes", "array"),
                ("revision", "integer"), ("route", "string"), ("units_basis", "string"),
                ("verification", "object")
            },
            ["kompas_move_faces"] = new[]
            {
            ("body_refs", "array"), ("area_after_mm2", "number"), ("area_before_mm2", "number"), ("body_count", "integer"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("expected_area_mm2", "number"), ("expected_volume_mm3", "number"),
                ("face_area_mm2", "number"), ("face_count", "integer"), ("notes", "array"),
                ("observed_offset_mm", "number"), ("offset_mm", "number"), ("perimeter_mm", "number"),
                ("reverse", "boolean"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("tangent_faces_moved", "integer"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "number"), ("warnings", "array")
            },
            ["kompas_open_document"] = new[]
            {
            ("application_id", "string"), ("body_count", "integer"), ("component_count", "integer"),
                ("dirty", "boolean"), ("document_active_reported", "boolean"), ("document_visible", "boolean"),
                ("documents_visible_mode", "boolean"), ("external_change_detection", "string"),
                ("feature_count", "integer"), ("fingerprint", "string"), ("gabarit", ""), ("id", "string"),
                ("kind", "string"), ("origin", "array"), ("path", "string"), ("revision", "integer"),
                ("sheet", "object"), ("unit_system", "string"), ("unverified_aspects", "array"),
                ("verification", "object")
            },
            ["kompas_pattern_circular"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", ""), ("bounds_mm", "object"), ("checks", "array"),
                ("components_after", "integer"), ("components_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("driven_point_count", "integer"),
                ("driven_point_refs", "array"), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"), ("instance_origins_mm", "array"),
                ("readout", "object"), ("revision", "integer"), ("route_notes", "array"),
                ("save_initial_orientation", "boolean"), ("save_initial_orientation_defaulted", "boolean"),
                ("untouched_body_indexes", ""), ("unverified_aspects", "array"), ("volume_mm3", "number"),
                ("warnings", "array")
            },
            ["kompas_pattern_grid"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", ""), ("bounds_mm", "object"), ("checks", "array"),
                ("components_after", "integer"), ("components_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("driven_point_count", "integer"),
                ("driven_point_refs", "array"), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"), ("instance_origins_mm", "array"),
                ("readout", "object"), ("revision", "integer"), ("route_notes", "array"),
                ("save_initial_orientation", ""), ("save_initial_orientation_defaulted", ""),
                ("untouched_body_indexes", ""), ("unverified_aspects", "array"), ("volume_mm3", "number"),
                ("warnings", "")
            },
            ["kompas_pattern_mirror"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", "array"), ("bounds_mm", "object"), ("checks", "array"),
                ("components_after", ""), ("components_before", ""), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("driven_point_count", "integer"),
                ("driven_point_refs", "array"), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"), ("instance_origins_mm", ""),
                ("readout", "object"), ("revision", "integer"), ("route_notes", "array"),
                ("save_initial_orientation", ""), ("save_initial_orientation_defaulted", ""),
                ("untouched_body_indexes", "array"), ("unverified_aspects", "array"), ("volume_mm3", "number"),
                ("warnings", "")
            },
            ["kompas_pattern_path"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", ""), ("bounds_mm", ""), ("checks", "array"),
                ("components_after", "integer"), ("components_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("driven_point_count", "integer"),
                ("driven_point_refs", "array"), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"), ("instance_origins_mm", "array"),
                ("readout", "object"), ("revision", "integer"), ("route_notes", "array"),
                ("save_initial_orientation", "boolean"), ("save_initial_orientation_defaulted", "boolean"),
                ("untouched_body_indexes", ""), ("unverified_aspects", "array"), ("volume_mm3", ""),
                ("warnings", "")
            },
            ["kompas_pattern_points"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", ""), ("bounds_mm", "object"),
                ("checks", "array"), ("components_after", ""), ("components_before", ""),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("driven_point_count", "integer"), ("driven_point_refs", "array"), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"), ("instance_origins_mm", ""),
                ("readout", "object"), ("revision", "integer"), ("route_notes", "array"),
                ("save_initial_orientation", ""), ("save_initial_orientation_defaulted", ""),
                ("untouched_body_indexes", ""), ("unverified_aspects", "array"), ("volume_mm3", "number"),
                ("warnings", "")
            },
            ["kompas_pattern_table"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", ""), ("bounds_mm", "object"),
                ("checks", "array"), ("components_after", ""), ("components_before", ""),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("driven_point_count", "integer"), ("driven_point_refs", "array"), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"), ("instance_origins_mm", ""),
                ("readout", "object"), ("revision", "integer"), ("route_notes", "array"),
                ("save_initial_orientation", ""), ("save_initial_orientation_defaulted", ""),
                ("untouched_body_indexes", ""), ("unverified_aspects", "array"), ("volume_mm3", "number"),
                ("warnings", "")
            },
            ["kompas_pattern_derived"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("body_rows", ""), ("bounds_mm", "object"),
                ("checks", "array"), ("components_after", "integer"), ("components_before", "integer"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("driven_point_count", ""), ("driven_point_refs", ""), ("family", "string"),
                ("feature_ref", "object"), ("hole_axes", "array"),
                ("instance_origins_mm", "array"), ("readout", "object"), ("revision", "integer"),
                ("route_notes", "array"), ("save_initial_orientation", ""),
                ("save_initial_orientation_defaulted", ""), ("untouched_body_indexes", ""),
                ("unverified_aspects", "array"), ("volume_mm3", "number"),
                ("warnings", "array")
            },
            ["kompas_probe_units"] = new[]
            {
            ("confirmed_scales", "array"), ("known_length_mm", "number"), ("known_radius_mm", "number"),
                ("observations", "object"), ("raw_readings", "object"), ("unverified_aspects", "array")
            },
            ["kompas_rebuild"] = new[]
            {
            ("body_refs", "array"), ("context", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("new_revision", "integer"),
                ("revision", "integer")
            },
            ["kompas_rebuild_drawing_views"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("rebuild_returned", "boolean"), ("revision", "integer"), ("route", "string"),
                ("title_block_changes", "array"), ("verification", "object"), ("view_after", "object"),
                ("view_before", "object"), ("views_anchor_unread", "array"), ("views_moved", "array")
            },
            ["kompas_replace_component"] = new[]
            {
            ("component_count", "integer"), ("component_ref", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"),
                ("placement_after_matrix", "array"), ("placement_before_matrix", "array"),
                ("revision", "integer"), ("source_path_after", "string"), ("source_path_before", "string"),
                ("verification", "object")
            },
            ["kompas_reposition"] = new[]
            {
            ("body_refs", "array"), ("bbox_after", "object"), ("bbox_before", "object"), ("bodies_after", "integer"),
                ("bodies_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("feature_ref", "string"),
                ("kind", "string"), ("revision", "integer"), ("untouched_bodies", "array"),
                ("unverified_aspects", ""), ("volume_mm3", "number")
            },
            ["kompas_restore_faces"] = new[]
            {
            ("body_refs", "array"), ("area_after_mm2", "number"), ("area_before_mm2", "number"), ("body_count_after", "integer"),
                ("body_count_before", "integer"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("face_ref", "string"),
                ("mode", "string"), ("notes", "array"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("update_accepted", "boolean"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "number"), ("warnings", "")
            },
            ["kompas_rib"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("bounds_mm", "object"), ("contour_area_mm2", "number"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("draft_angle_deg", "number"), ("expected_volume_mm3", "number"), ("feature_ref", "object"),
                ("notes", "array"), ("parameters", "object"), ("revision", "integer"),
                ("segment_index", "integer"), ("side", "integer"), ("thickness_mm", "number"),
                ("verification", "object"), ("volume_added_mm3", "number"), ("volume_mm3", "number"),
                ("warnings", "")
            },
            ["kompas_rotated"] = new[]
            {
            ("body_refs", "array"), ("angle_read_back_deg", "number"), ("axis_notes", "array"), ("axis_state", "string"),
                ("body_count", "integer"), ("bounds_mm", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("direction_read_back", "string"), ("document_id", "string"),
                ("feature_ref", "object"), ("new_body_bounds_mm", "object"), ("operation", "string"),
                ("revision", "integer"), ("verification", "object"), ("volume_mm3", "number"),
                ("warnings", "")
            },
            ["kompas_save_document"] = new[]
            {
            ("byte_length", "integer"), ("context", "object"), ("file_kind", "string"), ("path", "string"),
                ("reached_level", "string"), ("revision", "integer"), ("saved_subassembly_files", "array"),
                ("sha256", "string"), ("unverified_aspects", "array"), ("warnings", "array")
            },
            ["kompas_set_color"] = new[]
            {
            ("after", "object"), ("before", "object"), ("changed_fields", "array"),
                ("document_changed_after", "boolean"), ("document_changed_before", "boolean"),
                ("notes", "array"), ("target", "string"), ("target_ref", "string"),
                ("verification", "object"), ("written_fields", "array"),
                ("body_refs", "array"),
                ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"),
                ("control_copy_path", ""),
                ("document_id", "string"),
                ("revision", "integer")
            },
            ["kompas_set_component_placement"] = new[]
            {
            ("component_ref", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("placement_after_matrix", "array"),
                ("placement_before_matrix", "array"), ("revision", "integer"), ("verification", "object")
            },
            ["kompas_set_dismantle"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("dismantle_mode", "boolean"),
                ("document_id", "string"), ("notes", "array"), ("revision", "integer"), ("steps", "array"),
                ("steps_count_after", "integer"), ("steps_count_before", "integer"),
                ("verification", "object")
            },
            ["kompas_set_feature_suppressed"] = new[]
            {
            ("body_refs", "array"), ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("excluded_read_back", "boolean"), ("feature_count", "integer"), ("feature_ref", "object"),
                ("feature_survived", "boolean"), ("requested_suppressed", "boolean"), ("revision", "integer"),
                ("verification", "object"), ("volume_after_mm3", "number"), ("volume_before_mm3", "number"),
                ("warnings", "array")
            },
            ["kompas_set_mate_fixed"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("fixed_after", "string"), ("fixed_before", "string"), ("mate_ref", "object"),
                ("revision", "integer"), ("verification", "object")
            },
            ["kompas_set_mate_parameter"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("mate_ref", "object"), ("param_value_after", "number"), ("param_value_before", "number"),
                ("revision", "integer"), ("transmission_after", "object"), ("transmission_before", "object"),
                ("verification", "object")
            },
            ["kompas_set_material"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("density_matches", "boolean"),
                ("density_route", "string"), ("density_tolerance_kg_per_m3", "number"),
                ("density_unit", "string"), ("diagnostics", "array"), ("document_id", "string"),
                ("name_matches", "boolean"), ("read_density_kg_per_m3_after", "number"),
                ("read_name_after", "string"), ("requested_density_kg_per_m3", "number"),
                ("requested_name", "string"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("set_material_returned", "boolean"),
                ("update_returned", "boolean"), ("written_density_g_per_cm3", "number"),
                ("body_refs", "array")
            },
            ["kompas_set_section_mode"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("mode", "boolean"), ("notes", "array"), ("revision", "integer"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_set_sheet_format"] = new[]
            {
            ("after", "object"), ("before", "object"), ("control_copy", "string"),
                ("control_copy_cleanup_failure", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_changed", "boolean"),
                ("document_id", "string"), ("revision", "integer"), ("verification", "object")
            },
            ["kompas_set_sheet_metal_unfold"] = new[]
            {
            ("after", "object"), ("before", "object"), ("body", "object"), ("body_ref", "object"),
                ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("extent_after_mm", "number"), ("extent_before_mm", "number"), ("revision", "integer"),
                ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_set_sketch_plane"] = new[]
            {
            ("apply_route", "string"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("diagnostics", "array"), ("document_id", "string"),
                ("gabarit_after", "string"), ("gabarit_before", "string"), ("geometry_changed", "boolean"),
                ("revision", "integer"), ("sketch_ref", "string"), ("support_name_after", "string"),
                ("support_type_after", "string"), ("support_type_before", "string"),
                ("volume_after", "number"), ("volume_before", "number"),
                ("body_refs", "array")
            },
            ["kompas_set_technical_demand"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("is_created", "boolean"), ("read_back", "string"), ("revision", "integer"),
                ("verification", "object")
            },
            ["kompas_set_title_block"] = new[]
            {
            ("cells", "array"), ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_changed", "boolean"),
                ("document_id", "string"), ("kompas_document_changed_after", "boolean"),
                ("kompas_document_changed_before", "boolean"), ("revision", "integer"),
                ("verification", "object"), ("warnings", "array")
            },
            ["kompas_set_variable"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("diagnostics", "array"),
                ("document_id", "string"), ("expression_after", "string"), ("expression_before", "string"),
                ("mode", "string"), ("name", "string"), ("read_back_verified", "boolean"),
                ("rebuild_result", "boolean"), ("revision", "integer"), ("revision_after", "integer"),
                ("revision_before", "integer"), ("value_after", "number"), ("value_before", "number"),
                ("body_refs", "array")
            },
            ["kompas_set_visibility"] = new[]
            {
            ("document_changed_after", "boolean"), ("document_changed_before", "boolean"),
                ("document_id", "string"), ("hidden_after", "boolean"), ("hidden_before", "boolean"),
                ("notes", "array"), ("observed_state", "string"), ("requested_visible", "boolean"),
                ("revision", "integer"), ("target", "string"), ("target_ref", "string"),
                ("verification", "object"),
                ("body_refs", "array"),
                ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"),
                ("control_copy_path", "")
            },
            ["kompas_shell"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("bounds_mm", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("feature_ref", "object"),
                ("notes", "array"), ("removed_face_count", "integer"), ("revision", "integer"),
                ("thickness_mm", "number"), ("thin_direction", "string"), ("verification", "object"),
                ("volume_mm3", "number"), ("warnings", "")
            },
            ["kompas_specification_add_row"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("notes", "array"), ("revision", "integer"), ("route", "string"), ("row", "object"),
                ("row_ref", "object"), ("unverified_aspects", "array"), ("verification", "object"),
                ("body_refs", "array")
            },
            ["kompas_specification_delete_row"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("notes", "array"), ("revision", "integer"), ("route", "string"), ("row", "object"),
                ("rows_after", "integer"), ("rows_before", "integer"), ("unverified_aspects", "array"),
                ("verification", "object")
            },
            ["kompas_specification_edit_row"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", "string"), ("document_id", "string"),
                ("notes", "array"), ("previous", "object"), ("revision", "integer"), ("route", "string"),
                ("row", "object"), ("row_ref", "object"), ("unverified_aspects", "array"),
                ("verification", "object"), ("warnings", "array")
            },
            ["kompas_split"] = new[]
            {
            ("body_refs", "array"), ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("feature_ref", "string"), ("parts", "array"), ("parts_volume_sum_mm3", "number"),
                ("plane_normal_mm", "array"), ("plane_point_mm", "array"), ("revision", "integer"),
                ("untouched_bodies", "array"), ("unverified_aspects", ""), ("warnings", "")
            },
            ["kompas_sweep"] = new[]
            {
            ("body_refs", "array"), ("body_count", "integer"), ("bounds_mm", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", ""), ("document_id", "string"), ("feature_ref", "object"),
                ("notes", "array"), ("path_length_mm", "number"), ("path_part_count", "integer"),
                ("revision", "integer"), ("section_count", "integer"), ("shift_mode", "string"),
                ("verification", "object"), ("volume_mm3", "number"), ("warnings", "")
            },
            ["kompas_synchronise_copy"] = new[]
            {
            ("bodies_after", "integer"), ("bodies_before", "integer"), ("copy_index", "integer"),
                ("source_path", "string"), ("synhronise_returned", "boolean"), ("verification", "object"),
                ("volume_after_mm3", "number"), ("volume_before_mm3", "number")
            },
            ["kompas_update_feature"] = new[]
            {
            ("body_refs", "array"), ("angle_read_back_deg", "number"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("depth_read_back_mm", "number"), ("document_id", "string"),
                ("edges_read_back", "integer"), ("end_condition_read_back", "integer"), ("family", "string"),
                ("feature_count", "integer"), ("feature_ref", "object"), ("radius_read_back_mm", "number"),
                ("reverse_read_back", "boolean"), ("revision", "integer"), ("same_feature", "boolean"),
                ("thread_read_back", "object"), ("verification", "object"), ("volume_after_mm3", "number"),
                ("volume_before_mm3", "number"), ("warnings", "array"), ("pipe_read_back", "object"),
                ("remove_body_read_back", "object")
            },
            ["kompas_update_plane"] = new[]
            {
            ("angle_deg", "number"), ("applied", "boolean"), ("applied_evidence", "string"),
                ("base_name", "string"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("diagnostics", "array"), ("direction", "boolean"),
                ("direction_mm", "array"), ("document_id", "string"), ("kind", "string"), ("mode", "string"),
                ("name", "string"), ("offset_mm", "number"), ("plane_count", "integer"),
                ("point_mm", "array"), ("reference_id", "string"), ("revision", "integer"),
                ("sub_kind", "string"),
                ("body_refs", "array")
            },
            ["kompas_update_section_view"] = new[]
            {
            ("after", "object"), ("before", "object"), ("control_copy", "string"),
                ("control_copy_deleted_after_success", "boolean"), ("control_copy_made", "boolean"),
                ("control_copy_path", "string"), ("document_id", "string"), ("revision", "integer"),
                ("verification", "object")
            },
            ["kompas_acquire_session"] = new[]
            {
            ("acquired", "boolean"), ("already_owner", "boolean"), ("generation", "string"),
                ("journal_path", "string"), ("new_generation", "boolean"), ("next", "array"),
                ("session_state", "string"), ("took_over_from_live_owner", "boolean"),
                ("took_over_from_pid", ""), ("worker_pid", "integer")
            },
            ["kompas_add_drawing_symbol"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("kind", "string"), ("position_mm", "array"), ("revision", "integer"), ("sign", "integer"),
                ("symbol_ref", "string"), ("text", "string"), ("verification", "object")
            },
            ["kompas_check_component_links"] = new[]
            {
            ("broken_count", "integer"), ("links", "array"), ("verification", "object")
            },
            ["kompas_check_interference"] = new[]
            {
            ("check_tangent", "boolean"), ("check_tangent_meaning", "string"), ("notes", "array"),
                ("pairs", "array"), ("pairs_checked", "integer"), ("revision", "integer"),
                ("route", "string"), ("verification", "object")
            },
            ["kompas_create_local_view"] = new[]
            {
            ("control_copy", "string"), ("control_copy_deleted_after_success", "boolean"),
                ("control_copy_made", "boolean"), ("control_copy_path", ""), ("document_id", "string"),
                ("local_display_enabled", "boolean"), ("local_view_created", "boolean"),
                ("revision", "integer"), ("verification", "object"), ("view_count", "integer"),
                ("view_ref", "string")
            },
            ["kompas_describe_operation"] = new[]
            {
            ("behaviour", "object"), ("description", "string"), ("example", "object"), ("group", "string"),
                ("id", "string"), ("output_schema", "object"), ("output_schema_ref", "string"),
                ("purpose", "string"), ("reachable_via", "string"), ("schema", "object"),
                ("schema_ref", "string"), ("title", "string")
            },
            ["kompas_diagnostic_package"] = new[]
            {
            ("captured_at", "string"), ("files", "array"), ("notes", "array"), ("path", "string"),
                ("sha256", "string"), ("size_bytes", "integer")
            },
            ["kompas_find_operations"] = new[]
            {
            ("group", ""), ("matched", "integer"), ("operations", "array"), ("query", "string"),
                ("shown", "integer")
            },
            ["kompas_get_component_properties"] = new[]
            {
            ("notes", "array"), ("properties", "object"), ("route", "string"), ("verification", "object")
            },
            ["kompas_get_feature"] = new[]
            {
            ("chamfer", "object"), ("definition_interface", "string"), ("direction_type", "integer"),
                ("draft", "object"), ("entity_type_name", "integer"), ("excluded", "boolean"),
                ("family", "string"), ("feature_ref", "object"), ("fillet", "object"),
                ("full_fillet", "object"), ("hole", "object"),
                ("is_roll_backed", "boolean"), ("is_valid", "boolean"), ("loft", "object"),
                ("material_toward", "string"), ("material_toward_sketch_normal", "array"),
                ("material_toward_source", "string"), ("name", "string"), ("object_error", "integer"),
                ("owner_feature_name", "string"), ("pipe", "object"), ("remove_body", "object"), ("rib", "object"), ("rotated", "object"),
                ("shell", "object"), ("sides", "array"), ("sketch_ref", "string"), ("solid", "object"),
                ("sweep", "object"), ("thin", "object"), ("thread", "object"), ("update_stamp", "integer"),
                ("verification", "object")
            },
            ["kompas_get_material"] = new[]
            {
            ("density_kg_per_m3", "number"), ("density_read", "boolean"), ("density_route", "string"),
                ("density_unit", "string"), ("diagnostics", "array"), ("document_id", "string"),
                ("get_density_raw_diagnostic", "number"), ("get_density_raw_unit_documented", "string"),
                ("material_name", "string"), ("name_read", "boolean"), ("revision", "integer"),
                ("verification", "object")
            },
            ["kompas_get_pattern"] = new[]
            {
            ("deleted_instances_applicable", "boolean"), ("document_id", "string"), ("family", "string"),
                ("initial_objects", "array"), ("notes", "array"), ("pattern_count", "integer"),
                ("pattern_index", "integer"), ("readout", "object"), ("revision", "integer"),
                ("verification", "object")
            },
            ["kompas_get_section_view"] = new[]
            {
            ("document_id", "string"), ("revision", "integer"), ("section", "object"),
                ("verification", "object")
            },
            ["kompas_get_sheet_metal"] = new[]
            {
            ("bends", "array"), ("bodies", "array"), ("counters", "object"), ("cuts", "array"),
                ("holes", "array"), ("verification", "object")
            },
            ["kompas_get_sheet_metal_unfold"] = new[]
            {
            ("body", "object"), ("unfold", "object"), ("verification", "object")
            },
            ["kompas_get_sketch_status"] = new[]
            {
            ("definition_status", "string"), ("degrees_of_freedom", ""), ("diagnostics", "array"),
                ("document_id", "string"), ("is_fully_defined", "boolean"), ("limitations", "array"),
                ("native_state_name", "string"), ("raw_state", "integer"), ("revision", "integer"),
                ("sketch_name", "string"), ("transfer_route", "string"), ("verification", "object")
            },
            ["kompas_get_specification"] = new[]
            {
            ("count", "integer"), ("link", "object"), ("notes", "array"), ("route", "string"),
                ("rows", "array"), ("verification", "object")
            },
            ["kompas_get_specification_document"] = new[]
            {
            ("count", "integer"), ("document", "object"), ("notes", "array"), ("route", "string"),
                ("rows", "array"), ("unverified_aspects", "array"), ("verification", "object")
            },
            ["kompas_get_technical_demand"] = new[]
            {
            ("document_id", "string"), ("is_created", "boolean"), ("revision", "integer"), ("text", "string"),
                ("verification", "object")
            },
            ["kompas_health"] = new[]
            {
            ("application", "object"), ("build", "object"), ("cad_channel", "string"),
                ("cad_disconnect_cleared_reason", "string"),
                ("cad_disconnect_ignored_outside_session", "integer"), ("cad_disconnected", "boolean"),
                ("cad_disconnected_reason", "object"), ("com_filter", "object"), ("config_errors", "array"),
                ("config_warnings", "array"), ("failed", "integer"), ("handled", "integer"),
                ("host_pid", "integer"), ("needs_reconciliation", "boolean"), ("queue", "object"),
                ("reason", "string"), ("reconciliation_history", "object"), ("remedy", "string"),
                ("session_state", "string"), ("sta", "object"), ("timed_out", "integer"),
                ("timed_out_scope", "string"), ("update", "object"), ("uptime_ms", "integer"),
                ("worker", "string"), ("worker_pid", "integer"), ("worker_start_failure", "object"),
                ("worker_timed_out", "integer"), ("worker_utc", "string")
            },
            ["kompas_list_aux_geometry"] = new[]
            {
            ("collection_counts", "object"), ("document_id", "string"), ("notes", "array"),
                ("revision", "integer"), ("route", "string"), ("rows", "array"), ("verification", "object")
            },
            ["kompas_list_components"] = new[]
            {
            ("components", "array"), ("instance_count", "integer"), ("notes", "array"), ("route", "string"),
                ("unique_part_count", "integer"), ("verification", "object")
            },
            ["kompas_list_copies_geometry"] = new[]
            {
            ("notes", "array"), ("route", "string"), ("rows", "array"), ("verification", "object")
            },
            ["kompas_list_dimensions"] = new[]
            {
            ("dimensions", "array"), ("document_id", "string"), ("notes", "array"), ("revision", "integer"),
                ("route", "string"), ("unavailable_fields", "array"), ("verification", "object")
            },
            ["kompas_list_dismantle_steps"] = new[]
            {
            ("dismantle_mode", "boolean"), ("notes", "array"), ("route", "string"), ("steps", "array"),
                ("steps_count", "integer"), ("verification", "object")
            },
            ["kompas_list_drawing_views"] = new[]
            {
            ("document_id", "string"), ("notes", "array"), ("revision", "integer"), ("route", "string"),
                ("verification", "object"), ("views", "array")
            },
            ["kompas_list_feature_parameters"] = new[]
            {
            ("diagnostics", "array"), ("document_id", "string"), ("feature_name", "string"),
                ("feature_ref", "string"), ("parameters", "array"), ("revision", "integer"),
                ("total", "integer"), ("verification", "object")
            },
            ["kompas_list_mates"] = new[]
            {
            ("mate_count", "integer"), ("mates", "array"), ("notes", "array"), ("route", "string"),
                ("verification", "object")
            },
            ["kompas_list_sections"] = new[]
            {
            ("mode", "boolean"), ("notes", "array"), ("route", "string"), ("sections", "array"),
                ("sections_count", "integer"), ("verification", "object")
            },
            ["kompas_list_sketch_constraints"] = new[]
            {
            ("constraint_total", "integer"), ("document_id", "string"), ("notes", "array"),
                ("objects", "array"), ("parametric_mode", "boolean"), ("revision", "integer"),
                ("route", "string"), ("verification", "object")
            },
            ["kompas_list_sketch_entities"] = new[]
            {
            ("collection_counts", "object"), ("document_id", "string"), ("notes", "array"),
                ("revision", "integer"), ("route", "string"), ("rows", "array"), ("verification", "object")
            },
            ["kompas_list_sketches"] = new[]
            {
            ("document_id", "string"), ("notes", "array"), ("revision", "integer"), ("route", "string"),
                ("rows", "array"), ("verification", "object")
            },
            ["kompas_list_variables"] = new[]
            {
            ("diagnostics", "array"), ("document_id", "string"), ("returned", "integer"),
                ("revision", "integer"), ("scope", "string"), ("total", "integer"), ("truncated", "boolean"),
                ("variables", "array"), ("verification", "object")
            },
            ["kompas_measure"] = new[]
            {
            ("bbox", "object"), ("centroid_mm", "array"), ("inertia", "object"), ("mass_kg", "number"),
                ("surface_area_mm2", "number"), ("unverified_aspects", "array"), ("verification", "object"),
                ("volume_mm3", "number")
            },
            ["kompas_operation_status"] = new[]
            {
            ("answered_utc", "string"), ("command", "string"), ("document_id", "string"),
                ("expires_utc", "string"), ("request_id", "string"), ("requested_utc", "string"),
                ("result", "object"), ("result_size_bytes", "integer"), ("result_truncated", "boolean"),
                ("retention", "object"), ("revision_answer", "integer"), ("revision_check", "string"),
                ("revision_check_reason", "string"), ("revision_now", "integer"), ("stale", "boolean"),
                ("status", "string"), ("tool", "string")
            },
            ["kompas_read_topology"] = new[]
            {
            ("body_source", "string"), ("counts", "object"), ("detail", "string"), ("edges", "array"),
                ("face_count", "integer"), ("faces", "array"), ("matched_edge_count", "integer"),
                ("matched_face_count", "integer"), ("notes", "array"), ("raw_edge_references", "integer"),
                ("truncated", "boolean"), ("unique_edge_count", "integer"), ("verification", "object")
            },
            ["kompas_release_session"] = new[]
            {
            ("documents_in_session", "integer"), ("next", "string"), ("released", "boolean"),
                ("released_by_this_request", "boolean"), ("rescue_copies_directory", "string"),
                ("session_state", "string"), ("unknown_document_state_acknowledged", "boolean"),
                ("worker", "object")
            },
            ["kompas_run_scenario"] = new[]
            {
            ("atomicity", "string"), ("checkpoint", "object"), ("document_id", "string"),
                ("document_id_after", "string"), ("document_path", "string"), ("failed_step", ""),
                ("on_error", "string"), ("operation_id", "string"), ("partial_effects", "array"),
                ("restore", "object"), ("scenario_version", "integer"), ("status", "string"),
                ("steps", "array")
            },
            ["kompas_session_status"] = new[]
            {
            ("can_acquire", "boolean"), ("host_pid", "integer"), ("journal_path", "string"),
                ("operations_needing_reconciliation", "integer"), ("owner", "object"),
                ("ownership_record", "string"), ("reason", "string"), ("remedy", "string"),
                ("requires_explicit_acquire", "boolean"), ("session_state", "string"),
                ("this_host", "object")
            },
        };
}
