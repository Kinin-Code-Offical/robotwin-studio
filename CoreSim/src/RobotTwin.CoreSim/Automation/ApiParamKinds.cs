using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-tur] The kind of value a parameter's name usually stands for, for the signatures that name it and say no more ("{id,
    /// closed}"): a client is told it, and a value of another kind is refused. A method that takes another kind under the same name, or
    /// more than one, says so in its signature ("to?: integer", "depth?: number | formula"). ApiSignatureTests holds both to what the
    /// methods read.
    /// </summary>
    internal static class ApiParamKinds
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["number"] =
                "A after_s alpha ambient ambient_c angle angle_deg area_m2 arrow_scale awg backlash band baud beams before_s bins board_alpha_ppm brake budget cable_hz " +
                "camera_m cell_mm cells celsius check_every_s clearance clock convection_h cores corner_radius crease_deg cycles cycles_per_day damping deflection_mm " +
                "deform_scale delta_force delta_t delta_t_c dense_factor dense_window_s density determinism_s diameter direction_deg distance drill dt duration " +
                "duration_s duty e_inf_mpa efficiency element_mm element_size elevation_deg elevation_max elevation_min every every_s exploded exposure extend_s extent_m face_friction fall " +
                "fov_deg fps frames frequency frequency_hz friction from fx fy fz ghost_alpha gps_hz gps_sigma grasp_max_m grid_mm grip_mm head head_friction heat_hz height_mm " +
                "hole_c hours humidity infill inner_pct instants joint_mm k_ic kelvin kinetic length length_m length_mm level limit_mm line liquid_hz lmp_c lower_mm lumens " +
                "lux m mass mass_g mass_kg max_lag_ms max_lag_s max_m max_s max_speed max_step max_torque mean_c memory_mb min min_area_px min_depth_m min_force_n " +
                "min_m mm modulus moisture moments n noise nominal_mm nu12 odom_noise offset_s ortho_height_m pace paris_c paris_m particles passes penalty period_ms " +
                "pitch position_m predict_s preload pressure pressure_kpa pressure_pa q quality radius range_m range_max rate rate_hz reference_c refine rel_tol " +
                "resistance resolution resolution_m rise roll roughness_b_um roughness_um rpm run run_a run_b run_s seconds sensor_noise shadow_alpha shaft_c size smooth_deg axial_gap_m step_m " +
                "size_a size_b size_max size_min size_mm size_x size_y slow slow_ms smagorinsky specific_heat speed speed_m_s start static step step_s stiffness " +
                "stribeck_exponent stribeck_speed supply surface_length_mm swing target_altitude temperature_c thickness_m thickness_mm thread_friction threshold " +
                "target_ohm threshold_m threshold_rad throttle tightening time timeout_ms timeout_s to tolerance torque_nm track track_scale turn_deg uncertainty_runs unit " +
                "upper_mm value velocity_m_s viscosity viscous volume w wait_s wheel_radius width_mm x x_mm y y_mm yaw yaw_deg z zoom " +
                "E_pa conductivity_w_mk crushes_pa elongation emissivity expansion_per_k fatigue_pa poisson ultimate_pa weibull yield_pa",
            ["integer"] =
                "after_ply colour_seed command count cycle depth elements fmi_version height index layers max max_frames max_iterations max_notes max_peaks max_points " +
                "max_steps modes most nelx nely nelz network nu nv per_decade per_source points repeat runs samples seed segments steps substeps tones width",
            ["string"] =
                "a accuracy align arena axes axis b background base board by c cable camera case category channel class code color column compass coupling def description device display " +
                "distribution event example experiment_id expr face fastening field file file_name filter fit fix folder form format formula fqbn frame geometry gps " +
                "grain gravity_case group hex hole_material host id ignore imu inputs joint joints_topic key kind language layer lidar make material material_a material_b method metric " +
                "mode model name net new_ref node object odom of op out output overlay package palette param parent part part_material path pin plane plc point port pose_topic prefix " +
                "rename preset project project_data projection purpose quantity query queue_id ref reference resume robot root_link rope run_id runtime schema_version search severity " +
                "shaft_material shape side source space stress_unit style subject target tcp template test text time_column title to_face topic type units url variant view " +
                "with world world_data world_json zone",
            ["boolean"] =
                "again air all apply armed bodies cable_ropes cache circuit clear clear_obstacles colours construction contacts damage determinism dry_run earth " +
                "electrical_only enabled ends events experiment external firmware fixed flexible follow gravity heading hidden holes joints keep keep_tools " +
                "keep_velocity labels large_displacement light limits locked log map mesh_check modal nodes occlude order_check pairing positions power realtime " +
                "endurance_limit own own_pins release replace replay reset reverse rows shadow shadows stop_on_failure three_d tied time_step_check truth tunnel verify visible wait_hello whole world_solids",
            ["array"] =
                "anchor angular_velocity at buttons center chamfer channels codes combinations constraints corner direction entities eye fillet fixtures front ghost " +
                "hide kinds layer_objects left loads mirror names nets normal objects observe offset orientation origin outputs packages pattern plots position probe remove " +
                "right rotation rpy_deg sections sensors spin supports t tools topics u v velocity x_axis sn stress_strain temperature",
        };

        private static readonly Dictionary<string, string> Kinds =
            Names.SelectMany(kv => kv.Value.Split(' ').Select(name => (name, kv.Key))).ToDictionary(x => x.name, x => x.Key, StringComparer.Ordinal);

        /// <summary>number, integer, string, boolean or array; null for a name that has no usual kind.</summary>
        public static string? Of(string name) => Kinds.TryGetValue(name, out var kind) ? kind : null;
    }
}
