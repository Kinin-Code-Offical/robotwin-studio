using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-tam-sema] Every parameter name the API's methods read (J.Str(p, "…") and the like in Automation/*.cs): a name sent
    /// to a method whose signature leaves it out is never refused when some method reads it, only answered with a warning.
    /// ApiSchemaTests keeps this list in step with the source.
    /// </summary>
    internal static class ApiParamNames
    {
        public static readonly HashSet<string> All = new HashSet<string>(StringComparer.Ordinal)
        {
            "A", "dims", "fem", "fixtures", "heat", "hz", "lines", "loads", "orientation", "p", "record", "series", "stress", "supports", "temporary", "thermal",   // [api-imza] read past a helper
            "backlash", "coupling", "efficiency", "joint_a", "joint_b", "reverse", "size_a", "size_b",   // [api-bag] world.edit couple, uncouple
            "belt_stiffness", "between", "gap", "layout", "mate", "part_a", "part_b", "press_fit", "radial", "turn_over", "value2",   // [montaj-api] world.edit couple, mate, explode
            "chain", "grade", "least_mm", "most_mm",   // [tolerans-zinciri] world.edit tolerance, assembly.tolerance
            "altitude_m", "ambient_ir", "ambient_lux", "exposure_ev100", "finish", "gloss", "latitude", "longitude", "magnetic_declination_deg", "magnetic_dip_deg", "magnetic_ut",   // [cevre-api] a world's environment
            "amount", "cell", "east", "flatten", "hardness", "north", "prop", "repose_deg", "south", "tool", "west",   // [arazi-api] world.edit terrain, add_prop
            "reflectance", "room_light", "sky", "sun_azimuth_deg", "sun_elevation_deg", "sun_lux", "tapes", "wear",
            "elevation_max", "elevation_min",   // [robot-algilayici] a lidar's planes
            "cell_size", "columns", "elevation", "movable", "patches", "slope_deg", "terrain", "wavelength",   // [arac-alani] a vehicle's own ground
            "args", "fixed_base", "packages", "self_collide",   // [api-urdf] world.edit add_urdf
            "altitude", "angular_damping", "bounded", "buoyancy", "drag", "expression", "grip", "gust_amplitude", "gust_duration", "gust_interval", "gusts", "inflow", "intensity",   // [davranis-api] world.edit air, object_air, field, behavior
            "length_scale", "power_exponent", "pressure_hpa", "reference_height", "roughness", "strength", "targets", "updraft", "vertical_ratio", "wind_direction_deg", "wind_speed", "wind_up",
            "bearing", "bore_mm", "break_force", "break_torque", "collide", "factor", "follows", "friction", "lower", "max_force", "motor", "rest", "slide", "slide_drive", "slide_limit",   // [eklem-api]
            "spring", "swing_axis", "swing_deg", "tightening_torque", "turn", "turn_drive", "upper",
            "infill", "soldered_a", "soldered_b",   // [nesne-api]
            "grain",   // [katman-dayanimi]
            "at_mm", "details", "flip", "radius_mm",   // [kesit-gorunus]
            "comments", "description", "grid_mm", "parent", "smooth_deg", "visible",   // [parca-gorunus] model.edit set, about; model.constrain
            "arm_length", "axle_x", "axle2_x", "breakable", "pitch_deg", "prop_diameter", "role", "tyre", "wheel_width",   // [arac-yerlesim] circuit.edit vehicle, mount
            "servo", "servo_scale", "servo_zero_deg",   // [arac-kollari] circuit.edit link
            "attempts",   // [b52-rota-en-iyi] pcb.edit route
            "amplitude", "blind_vias", "border", "box_width", "column_widths", "comment", "curved", "dfm", "dielectric", "dielectric_constant", "dimensions", "drawings", "edge_clearance", "fab", "file_origin", "filled", "from_fab", "from_layer", "grid_origin", "hole_clearance", "hole_to_hole", "impedance", "inner_copper_um", "islands", "keepouts", "lead_length", "length_ratio", "loss_tangent", "margin", "mask_color", "max_amplitude", "max_length", "max_skew", "max_width", "min_drill", "min_island_mm2", "min_ring", "min_track", "min_via_ring", "min_width", "negative", "no_parts", "no_pours", "no_tracks", "no_vias", "offset_x", "offset_y", "on_pads", "on_vias", "openings", "outer_copper_um", "outline", "parts", "positive", "pours", "prepreg", "priority", "refill", "resize", "row_heights", "rule", "spacing", "spoke_width", "standoff", "target_ohm", "temp_rise_c", "text_size", "texts", "thermal_gap", "to_layer", "track_width", "tracks", "via_diameter", "via_drill", "via_hole_to_hole", "vias", "width_ratio",   // [kart-api] pcb.edit, pcb.drc, pcb.impedance
            "display", "rows",   // [ekran-besleme] display.read
            "results", "subject",   // [hf-guvenilirlik] analysis.trust, validation.list
            "cameras", "closeups", "most", "slow", "zoom",   // [video-olay] analysis.video, analysis.moments
            "inner_pct", "kelvin", "lumens", "lux", "range_m",   // [isik] add_light
            "modulus", "rope", "wraps",   // [dr-ip-makara] add_rope, remove_rope
            "acceleration", "axes", "force", "large_displacement", "pressure", "rpm", "stiffness", "limits", "torque", "case", "combinations", "moments", "preload", "tightening", "head", "swing", "factors", "gravity_case",   // [fem-yukler] part.stress
            "vector", "frame", "rise", "fall", "frequency_hz", "repeat", "every", "limit", "whole", "when", "again", "zone",   // [yuk-cizelgesi] load.add, load.set
            "move",   // [fem-yer-degistirme] part.stress
            "replay",   // [gercek-checkpoint] sim.checkpoint_restore
            "surface_length_mm",   // [kirilma-mekanigi-2] part.crack
            "bottom", "elements", "height_mm", "panel", "top", "width_mm", "x_mm", "y_mm", "after_ply", "delamination", "mm", "push", "strength_mpa", "toughness_j_m2",   // [kompozit-2] part.laminate panel
            "currents", "thickness",   // [uretim-api] pcb.drc, pcb.edit
            "new_name", "reversed",   // [kart-secimi] circuit.edit rename_board, harness
            "boards", "bold", "boxed", "copy_of", "currency", "dashed", "fitted", "manufacturer", "minimum_order", "mpn", "net_class", "note", "notes", "on", "order", "power_symbols", "refs", "sheet",
            "inside",   // [sayfa-api] circuit.edit sheet_pin
            "supplier", "supplier_pn", "unit_price", "variant",   // [sema-api] circuit.edit, circuit.bom, circuit.erc
            "model",   // [hf-baglanti] world.couplings
            "brake", "buttons", "pairing", "power", "release",   // [api-kumanda] gamepad.set
            "command", "compass", "key",   // [api-ir] ir.send
            "acquire", "bandwidth_limit", "black", "coupling", "cs", "decode", "delay", "hold", "holdoff", "invert", "jack", "level", "mask", "math", "new_fuse", "noise", "off", "parity", "position",   // [alet-api] scope.set, meter.set
            "probe", "probe_load", "protocol", "range", "record", "red", "reference", "scale", "sck", "scl", "sda", "seconds_per_div", "slope", "spi_mode", "trigger",
            "alarm", "condition", "grid", "label", "roles", "screen", "variable", "widget",   // [panel-api] world.edit, alarm.acknowledge
            "blocks", "col", "declarations", "initial", "input", "link_down", "links", "location", "networks", "operand", "qualifier", "row", "rungs", "variables",   // [plc-api] plc.load
            "axial_gap_m", "joined", "overlapping", "step_m", "touching",   // [gercek-yuzey] geometry.clashes, geometry.clearance, geometry.hole_alignment
            "own", "E_pa", "conductivity_w_mk", "crushes_pa", "elongation", "emissivity", "endurance_limit", "expansion_per_k", "fatigue_pa", "poisson", "rename", "sn", "stress_strain", "temperature", "ultimate_pa", "weibull", "yield_pa",   // [malzeme-api] materials.list, world.edit material
            "arc", "c", "chamfer", "circle", "clearance", "constraints", "construction", "count2", "d", "deflection_mm", "ellipse", "entities", "external", "feature", "fillet", "heights", "major", "make", "minor", "mirror", "pattern", "plane", "polyline", "rect", "replace", "search", "set", "spline", "step2", "through", "values", "x_axis",   // [api-cad] model.sketch, model.feature, model.library, model.import
            "a", "accuracy", "action_latency_ms", "actions", "actuator", "after_s", "air", "align", "all", "alpha",
            "ambient", "ambient_c", "anchor", "angle", "angle_deg", "angle_max", "angle_min", "angular_velocity", "any", "apply",
            "area_m2", "arena", "armed", "arms", "around", "arrow_scale", "at", "awg", "axis", "b", "background", "band", "base",
            "baud", "beams", "before_s", "bind", "bins", "board", "board_alpha_ppm", "bodies", "box", "boxes", "budget", "by", "cable", "cable_hz", "cable_ropes",
            "cache", "camera", "camera_m", "cancelled", "category", "cell_mm", "cells", "celsius", "center", "cfd",
            "channel", "channels", "check_every_s", "checkpoint", "circuit", "class", "clear", "clear_obstacles", "clock", "closed",
            "code", "codes", "color", "colour_seed", "colours", "column", "contacts", "convection_h", "cores", "corner",
            "corner_radius", "count", "crack", "crease_deg", "creep_fatigue", "crop", "cycle", "cycles", "cycles_per_day", "damage", "damping", "data", "def", "deform_scale",
            "delta_force", "delta_t", "delta_t_c", "dense_factor", "dense_window_s", "density", "depth", "design", "determinism", "determinism_s", "device", "diameter",
            "direction", "direction_deg", "distance", "distribution", "drill", "drive", "dry_run", "dt", "duration", "duration_s",
            "duty", "e_inf_mpa", "earth", "edges", "electrical_only", "element_mm", "element_size", "elevation_deg", "enabled", "ends", "environment", "event", "events",
            "every_s", "example", "experiment", "experiment_id", "exploded", "exposure", "expr", "extend_s", "extent_m",
            "eye", "face", "face_friction", "faces", "fastening", "field", "file", "file_name", "filter", "firmware", "fit", "fix",
            "fixed", "flexible", "flight", "fluid", "fmi_version", "focal_mm", "folder", "follow", "footprint", "form", "format", "formula", "fov_deg",
            "fps", "fqbn", "frames", "frequency", "friction", "from", "fx", "fy", "fz", "geometry", "ghost", "ghost_alpha",
            "gps", "gps_hz", "gps_outage", "gps_sigma", "grasp_max_m", "gravity", "grip_mm", "group", "head_friction",
            "heading", "heat_hz", "heat_size", "height", "hex", "hidden", "hide", "history", "hole_c", "hole_material", "holes", "host", "hours",
            "humidity", "id", "ignore", "imu", "index", "inputs", "instants", "isolate_scripts", "jobs", "joint", "joint_mm", "joints", "keep", "joints_topic",
            "k_ic", "keep_tools", "keep_velocity", "kind", "kinds", "kinetic", "labels", "language", "latency_s", "layer", "layer_objects", "layers", "left",
            "length", "length_m", "length_mm", "level", "lidar", "light", "limit_mm", "line", "liquid_hz", "lmp", "lmp_c", "load", "load_history", "lock", "locked", "log", "longer_steps",
            "lower_mm", "m", "map", "mass", "mass_g", "mass_kg", "material", "material_a", "material_b", "max",
            "max_frames", "max_iterations", "max_lag_ms", "max_lag_s", "max_m", "max_notes", "max_peaks", "max_points",
            "max_s", "max_speed", "max_step", "max_steps", "max_torque", "mean_c", "measured", "memory_mb", "mesh_check", "message",
            "message_bytes", "method", "metric", "min", "min_area_px", "min_depth_m", "min_force_n", "min_m", "modal", "mode", "modes",
            "moisture", "mute", "n", "name", "names", "nelx", "nely", "nelz", "net", "nets", "network", "new_ref", "node",
            "nodes", "noise", "nominal_mm", "normal", "nu", "nu12", "nv", "object", "objects", "observe", "obstacles", "occlude",
            "odom", "odom_noise", "of", "offset", "offset_s", "op", "ops", "order_check", "origin", "ortho_height_m",
            "options", "out", "output", "outputs", "overlay", "overlays", "own_pins", "pace", "package", "pads", "page", "palette", "param", "parameters", "params", "paris_c", "paris_m", "part",
            "part_material", "particles", "passes", "path", "paths", "peak", "penalty", "per_decade", "per_source", "period_ms",
            "pin", "pin_names", "pins", "pitch", "place", "plc", "plies", "plots", "point", "points", "port", "port_axis", "port_pivot",
            "pose_topic", "position", "position_m", "positions", "predict_s", "prefix", "preset", "pressure_kpa", "pressure_pa", "probe", "project", "project_data",
            "projection", "prony", "psd", "purpose", "q", "quality", "quantity", "query", "queue_id", "radius", "randomize", "range_max", "rate",
            "rate_hz", "realtime", "recording", "ref", "reference", "reference_c", "refine", "regions", "rel_tol", "remove", "reset",
            "resistance", "resolution", "resolution_m", "resume", "right", "robot", "roll", "root_link", "ropes_beside", "rotation", "roughness_b_um", "roughness_um",
            "rpy_deg", "run", "run_a", "run_b", "run_id", "run_s", "runs", "runtime", "samples", "scale", "schema_version",
            "seconds", "section", "sections", "seed", "segments", "sensor_axis", "sensor_mm", "sensor_noise", "sensor_origin",
            "sensors", "severity", "shadow", "shadow_alpha", "shadows", "shaft_c", "shaft_material", "shape", "side_by_side", "side",
            "size", "size_max", "size_min", "size_mm", "size_x", "size_y", "slow_ms", "smagorinsky", "source", "sources", "space",
            "spec", "specific_heat", "speed", "speed_m_s", "spin", "start", "static", "step", "step_s", "steps", "stop_on_failure",
            "stress_unit", "stribeck_exponent", "stribeck_speed", "style", "substeps", "supply", "target", "target_altitude", "task", "tcp",
            "temperature_c", "temperatures", "template", "test", "text", "thickness_m", "thickness_mm", "thread_friction", "three_d", "threshold", "threshold_m",
            "threshold_rad", "throttle", "tied", "time", "time_column", "time_step_check", "timeout_ms", "timeout_s", "title",
            "to", "to_face", "token", "tolerance", "tones", "tools", "topic", "topics", "torque_nm", "track", "track_scale",
            "truncated", "truth", "tunnel", "turn", "turn_deg", "turns", "type", "u", "uncertainty_runs", "uneven", "unit", "units", "until", "upper_mm", "url",
            "v", "value", "vars", "vary", "velocity", "velocity_m_s", "verify", "version", "video", "view", "viscosity", "viscous", "volume", "w", "wait_hello", "wait_s",
            "wall", "walls", "wheel_radius", "width", "with", "world", "world_data", "world_json", "world_solids", "x", "y", "yaw", "yaw_deg", "z",
        };
    }
}
