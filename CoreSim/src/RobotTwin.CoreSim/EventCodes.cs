using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim
{
    /// <summary>
    /// [api-olaylar] The permanent codes of the events the simulation reports. An event carries its code, its Turkish text
    /// (what the app shows, translated by its language pack) and its English text (what the API gives). A code never changes
    /// once released: a program reading events keys on it, not on the wording. Codes are snake_case and name the subject
    /// first (body_, joint_, vessel_, battery_ …). <see cref="Descriptions"/> says in a line what each one means.
    /// </summary>
    public static class EventCodes
    {
        // ---- Mechanics and the world ----
        public const string BodyBroken = "body_broken";
        public const string Impact = "impact";
        public const string JointBroken = "joint_broken";
        public const string CableUnplugged = "cable_unplugged";
        public const string CableBroken = "cable_broken";
        public const string FastenerWeakening = "fastener_weakening";
        public const string FastenerReleased = "fastener_released";
        public const string FlexYielded = "flex_yielded";
        public const string FlexThermalBuckled = "flex_thermal_buckled";
        public const string FlexSnapped = "flex_snapped";
        public const string TubeBuckled = "tube_buckled";
        public const string TubeCollapsed = "tube_collapsed";
        public const string LivingHingeTorn = "living_hinge_torn";
        public const string LivingHingeCracked = "living_hinge_cracked";
        public const string IgniterFired = "igniter_fired";
        public const string GrainIgnited = "grain_ignited";
        public const string FlameSpread = "flame_spread";
        public const string WaterOut = "water_out";
        public const string IgnitionFailed = "ignition_failed";
        public const string FuelOut = "fuel_out";
        public const string Liftoff = "liftoff";
        public const string VesselBurst = "vessel_burst";
        public const string SwitchClosed = "switch_closed";
        public const string SwitchOpened = "switch_opened";
        public const string ParachuteDeployed = "parachute_deployed";
        public const string ParachuteOpen = "parachute_open";
        public const string LiquidBoiling = "liquid_boiling";
        public const string MaterialSoftening = "material_softening";
        public const string MaterialSoftened = "material_softened";
        public const string MaterialMelting = "material_melting";
        public const string MaterialCooled = "material_cooled";
        public const string JointMelted = "joint_melted";
        public const string TriggerEnter = "trigger_enter";
        public const string TriggerExit = "trigger_exit";

        // ---- The circuit ----
        public const string SolverNotConverged = "solver_not_converged";
        public const string CircuitFloating = "circuit_floating";
        public const string RegulatorThermalShutdown = "regulator_thermal_shutdown";
        public const string RegulatorThermalRecovered = "regulator_thermal_recovered";
        public const string RegulatorOvervoltage = "regulator_overvoltage";
        public const string MotorWindingBurnt = "motor_winding_burnt";
        public const string RelayPulledIn = "relay_pulled_in";
        public const string RelayReleased = "relay_released";
        public const string PinOvercurrent = "pin_overcurrent";
        public const string PinDriverBurnt = "pin_driver_burnt";
        public const string DriverOverheated = "driver_overheated";
        public const string DriverOvercurrent = "driver_overcurrent";
        public const string LampFilamentBroken = "lamp_filament_broken";
        public const string ResistorBurnt = "resistor_burnt";
        public const string CapacitorOvervoltage = "capacitor_overvoltage";
        public const string CapacitorReversed = "capacitor_reversed";
        public const string FuseBlown = "fuse_blown";
        public const string DiodeOverheated = "diode_overheated";
        public const string DiodeOvercurrent = "diode_overcurrent";
        public const string TransistorOverheated = "transistor_overheated";
        public const string TransistorOvercurrent = "transistor_overcurrent";
        public const string TransistorBreakdown = "transistor_breakdown";
        public const string MosfetOverheated = "mosfet_overheated";
        public const string MosfetGateBreakdown = "mosfet_gate_breakdown";
        public const string MosfetAvalanche = "mosfet_avalanche";
        public const string BatteryRunaway = "battery_runaway";
        public const string BatteryOverheated = "battery_overheated";
        public const string BatteryEmpty = "battery_empty";
        public const string BmsOverDischarge = "bms_over_discharge";
        public const string BmsOverCharge = "bms_over_charge";
        public const string BmsOverCurrent = "bms_over_current";
        public const string BmsReconnected = "bms_reconnected";
        public const string SupplyOvp = "supply_ovp";
        public const string ConverterThermalShutdown = "converter_thermal_shutdown";
        public const string ConverterOvervoltage = "converter_overvoltage";
        public const string StepperWindingBurnt = "stepper_winding_burnt";
        public const string EmatchFired = "ematch_fired";
        public const string MeterFuseBlown = "meter_fuse_blown";

        // ---- Vehicles (the mechatronics model) ----
        public const string VehicleCrash = "vehicle_crash";
        public const string VehicleFlipped = "vehicle_flipped";
        public const string PropellerBroken = "propeller_broken";
        public const string ArmBroken = "arm_broken";
        public const string WheelLost = "wheel_lost";
        public const string ModuleDetached = "module_detached";
        public const string ServoStripped = "servo_stripped";
        public const string MotorsArmed = "motors_armed";
        public const string MotorsDisarmed = "motors_disarmed";
        public const string TiltCutoff = "tilt_cutoff";

        // ---- The run, its boards and its networks (the runners) ----
        public const string WorldStarted = "world_started";
        public const string AssemblyStarted = "assembly_started";
        public const string CompilerWarning = "compiler_warning";
        public const string PhysicsSetupFailed = "physics_setup_failed";
        public const string SensorsSetupFailed = "sensors_setup_failed";
        public const string SensorProviderFailed = "sensor_provider_failed";
        public const string RadioSetupFailed = "radio_setup_failed";
        public const string SolverStopped = "solver_stopped";
        public const string SupplyLow = "supply_low";
        public const string SupplyHigh = "supply_high";
        public const string SupplyRecovered = "supply_recovered";
        public const string CablesWithoutPhysics = "cables_without_physics";
        public const string InputReplaced = "input_replaced";
        public const string ModelLimit = "model_limit";   // [gecerlilik]
        public const string GeometryStale = "geometry_stale";
        public const string FirmwareRunning = "firmware_running";
        public const string FirmwareLoadFailed = "firmware_load_failed";
        public const string FirmwareMissing = "firmware_missing";
        public const string FirmwareBuildFailed = "firmware_build_failed";
        public const string FirmwareStartFailed = "firmware_start_failed";
        public const string FirmwareLog = "firmware_log";
        public const string FlashRestored = "flash_restored";
        public const string Esp32ModeFallback = "esp32_mode_fallback";
        public const string Esp32HardwareGap = "esp32_hardware_gap";
        public const string ToolchainMissing = "toolchain_missing";
        public const string I2cAttached = "i2c_attached";
        public const string DeviceAttached = "device_attached";
        public const string DeviceWarning = "device_warning";
        public const string LedStripAttached = "led_strip_attached";
        public const string ModbusListening = "modbus_listening";
        public const string ModbusProblem = "modbus_problem";
        public const string OpcUaListening = "opcua_listening";
        public const string OpcUaProblem = "opcua_problem";
        public const string MachineMessage = "machine_message";
        public const string MachineFault = "machine_fault";

        // ---- The cell's machines, each message with its own code (machine_message/machine_fault when none fits) ----
        public const string CylinderExtended = "cylinder_extended";
        public const string CylinderRetracted = "cylinder_retracted";
        public const string HydraulicUnitMissing = "hydraulic_unit_missing";
        public const string AirSourceMissing = "air_source_missing";
        public const string CompressorStarted = "compressor_started";
        public const string CompressorStopped = "compressor_stopped";
        public const string MotorSupplyLow = "motor_supply_low";
        public const string LimitSwitchPressed = "limit_switch_pressed";
        public const string LimitSwitchReleased = "limit_switch_released";
        public const string LightCurtainBroken = "light_curtain_broken";
        public const string LightCurtainClear = "light_curtain_clear";
        public const string SafetyRelayOn = "safety_relay_on";
        public const string SafetyRelayOpened = "safety_relay_opened";
        public const string SafetyRelayFault = "safety_relay_fault";
        public const string GuardDoorOpened = "guard_door_opened";
        public const string GuardDoorClosed = "guard_door_closed";
        public const string FaultInjected = "fault_injected";
        public const string VacuumGripLost = "vacuum_grip_lost";
        public const string PalletChanged = "pallet_changed";
        public const string PathCollision = "path_collision";
        public const string PlcBuildFailed = "plc_build_failed";
        public const string PlcStop = "plc_stop";
        public const string PlcLoaded = "plc_loaded";
        public const string PlcRestarted = "plc_restarted";
        public const string ArmProgramError = "arm_program_error";
        public const string ArmNoProgram = "arm_no_program";
        public const string ArmNotReset = "arm_not_reset";
        public const string ArmBusy = "arm_busy";
        public const string ArmSafetyOpen = "arm_safety_open";
        public const string ArmSafetyStop = "arm_safety_stop";
        public const string ArmFault = "arm_fault";
        public const string ArmOverload = "arm_overload";
        public const string ArmTrackingError = "arm_tracking_error";
        public const string ArmTargetUnreachable = "arm_target_unreachable";
        public const string ArmIoMissing = "arm_io_missing";
        public const string ArmGripFailed = "arm_grip_failed";
        public const string ArmProgramDone = "arm_program_done";
        public const string ArmPalletFull = "arm_pallet_full";

        /// <summary>Every code with a line in English on what it means.</summary>
        public static IReadOnlyDictionary<string, string> Descriptions { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [BodyBroken] = "A body broke: an impact passed its strength.",
            [Impact] = "A body was struck hard (several times its weight); the value is the force in N.",
            [JointBroken] = "A joint broke: the force or torque on it passed what it holds.",
            [CableUnplugged] = "A cable end was pulled out of its socket; its circuit opened.",
            [CableBroken] = "A cable's wire was stretched past its elongation at break and broke at a plug; its circuit opened. The value is the pull in N.",
            [FastenerWeakening] = "A heated fastener started to lose its strength; the value is its temperature in °C.",
            [FastenerReleased] = "A heated fastener let go of what it held.",
            [FlexYielded] = "A flexible beam or plate passed its material's yield stress and stays bent.",
            [FlexThermalBuckled] = "A beam held at both ends buckled from its own thermal expansion.",
            [FlexSnapped] = "A flexible beam, rod or tube was bent at a plastic hinge until its outer fibre stretched past the material's elongation at break, and snapped there; the value is that strain.",
            [TubeBuckled] = "A thin-walled tube's compressed wall buckled locally.",
            [TubeCollapsed] = "A bent tube flattened and collapsed (Brazier).",
            [LivingHingeTorn] = "A living hinge was folded so far that its outer layer stretched past the material's elongation at break; the value is that strain.",
            [LivingHingeCracked] = "A living hinge cracked through by fatigue (its folds' Miner sum reached one); the value is the folds counted.",
            [IgniterFired] = "A motor's igniter fired.",
            [GrainIgnited] = "A motor's propellant grain caught fire.",
            [FlameSpread] = "The flame covered a motor's whole burning surface.",
            [WaterOut] = "A water rocket ran out of water; air is leaving.",
            [IgnitionFailed] = "An igniter burnt out without lighting the propellant.",
            [FuelOut] = "A motor's propellant burnt out.",
            [Liftoff] = "A vessel left its pad on its own thrust; the value is the thrust in N.",
            [VesselBurst] = "A pressure vessel's wall gave way; the value is the gauge pressure in Pa.",
            [SwitchClosed] = "A timed switch (a launcher's valve, an igniter's switch) closed.",
            [SwitchOpened] = "A timed switch opened.",
            [ParachuteDeployed] = "A parachute was deployed.",
            [ParachuteOpen] = "A parachute opened fully; the value is the opening shock in N.",
            [LiquidBoiling] = "A liquid started to boil; the value is its temperature in °C.",
            [MaterialSoftening] = "A heated part nears its glass transition and is stiffening less.",
            [MaterialSoftened] = "A heated part passed its glass transition and softened; its joints weakened.",
            [MaterialMelting] = "A heated part is melting; its joints no longer hold.",
            [MaterialCooled] = "A part cooled back to a firmer state.",
            [JointMelted] = "A joint let go because the material holding it melted.",
            [TriggerEnter] = "An object entered a trigger zone.",
            [TriggerExit] = "An object left a trigger zone.",

            [SolverNotConverged] = "The circuit solver did not converge at its smallest step and took its best iterate.",
            [CircuitFloating] = "Parts of the circuit have no reference to ground; they were tied to it through a high resistance.",
            [RegulatorThermalShutdown] = "A linear regulator shut down on its own temperature.",
            [RegulatorThermalRecovered] = "A linear regulator cooled and came back from its thermal shutdown.",
            [RegulatorOvervoltage] = "A linear regulator's input passed its rating and it failed short.",
            [MotorWindingBurnt] = "A DC motor's winding burnt open.",
            [RelayPulledIn] = "A relay's coil pulled its contacts in.",
            [RelayReleased] = "A relay released its contacts.",
            [PinOvercurrent] = "A microcontroller pin carries more than its rated current.",
            [PinDriverBurnt] = "A microcontroller pin's driver burnt out.",
            [DriverOverheated] = "A motor driver's switches overheated and failed short.",
            [DriverOvercurrent] = "A motor driver burnt out on a current past its rating.",
            [LampFilamentBroken] = "A lamp's filament broke on an overvoltage.",
            [ResistorBurnt] = "A resistor burnt open on more power than its rating.",
            [CapacitorOvervoltage] = "A capacitor's dielectric broke down on an overvoltage.",
            [CapacitorReversed] = "An electrolytic capacitor burst on a reverse voltage.",
            [FuseBlown] = "A fuse blew.",
            [DiodeOverheated] = "A diode's junction overheated and it failed open.",
            [DiodeOvercurrent] = "A diode burnt out on a current past its surge limit.",
            [TransistorOverheated] = "A bipolar transistor's junction overheated and it failed short.",
            [TransistorOvercurrent] = "A bipolar transistor burnt out on a collector current far past its limit.",
            [TransistorBreakdown] = "A bipolar transistor's collector-emitter junction broke down.",
            [MosfetOverheated] = "A MOSFET's junction overheated and it failed short.",
            [MosfetGateBreakdown] = "A MOSFET's gate oxide broke down.",
            [MosfetAvalanche] = "A MOSFET's drain-source broke down in avalanche.",
            [BatteryRunaway] = "A lithium cell went into thermal runaway and caught fire.",
            [BatteryOverheated] = "A battery overheated and leaked.",
            [BatteryEmpty] = "A battery ran flat.",
            [BmsOverDischarge] = "A lithium protection circuit cut the cell off: over-discharge.",
            [BmsOverCharge] = "A lithium protection circuit cut the cell off: over-charge.",
            [BmsOverCurrent] = "A lithium protection circuit cut the cell off: over-current.",
            [BmsReconnected] = "A lithium protection circuit reconnected the cell.",
            [SupplyOvp] = "A bench supply's over-voltage protection turned its output off.",
            [ConverterThermalShutdown] = "A switching regulator shut down on its own temperature.",
            [ConverterOvervoltage] = "A switching regulator's input passed its rating and its switch failed short.",
            [StepperWindingBurnt] = "A stepper motor's winding burnt open.",
            [EmatchFired] = "An electric match fired and its bridge wire opened.",
            [MeterFuseBlown] = "A multimeter's current-input fuse blew.",

            [VehicleCrash] = "A vehicle hit something hard.",
            [VehicleFlipped] = "A vehicle turned over (a drone upside down, a car on its roof or side).",
            [PropellerBroken] = "A vehicle's propeller broke.",
            [ArmBroken] = "A drone's arm broke and its motor came away.",
            [WheelLost] = "A vehicle's wheel came off.",
            [ModuleDetached] = "A module tore off its mount.",
            [ServoStripped] = "A servo's gears stripped or its linkage broke.",
            [MotorsArmed] = "A flight controller armed its motors.",
            [MotorsDisarmed] = "A flight controller disarmed its motors.",
            [TiltCutoff] = "A flight controller stopped its motors on too steep a tilt.",
            [WorldStarted] = "A world started: its objects, cables and the parts solved as one circuit.",
            [AssemblyStarted] = "A vehicle assembly started: its kind, mass and arena.",
            [CompilerWarning] = "The circuit compiler warned about the design (a part it could not place, a pin left open).",
            [PhysicsSetupFailed] = "The physics scene could not be built; the run goes on with the circuit alone.",
            [SensorsSetupFailed] = "The sensors that read the world could not be built.",
            [SensorProviderFailed] = "A module that adds sensors to a run failed.",
            [RadioSetupFailed] = "The radio medium (Wi-Fi, BLE, ESP-NOW) could not be built.",
            [SolverStopped] = "The simulation stopped: the solver could not go on.",
            [SupplyLow] = "A part's supply fell below its working range (a brown-out).",
            [SupplyHigh] = "A part's supply rose above its rating.",
            [SupplyRecovered] = "A part's supply came back into its working range.",
            [CablesWithoutPhysics] = "Some cables have no plug positions and run without cable physics.",
            [InputReplaced] = "A value the physics could not use (NaN or absurd) was replaced by the part's own.",
            [ModelLimit] = "The run went past where a model was checked (a contact held over a millimetre in, a joint held a millimetre open): its numbers there are not to be trusted.",
            [GeometryStale] = "The baked geometry was made from another state of the world.",
            [FirmwareRunning] = "A board's program started.",
            [FirmwareLoadFailed] = "A board's program could not be loaded.",
            [FirmwareMissing] = "A board has no program (or its file was not found); it idles.",
            [FirmwareBuildFailed] = "A board's sketch could not be built; the board idles.",
            [FirmwareStartFailed] = "A board's chip model could not be started.",
            [FirmwareLog] = "A message of a board's chip model or emulator (as it gave it).",
            [FlashRestored] = "An ESP32 started with the flash its object kept from the previous run.",
            [Esp32ModeFallback] = "An ESP32 sketch could not run in fast mode and runs in hardware-compatible mode.",
            [Esp32HardwareGap] = "An ESP32 sketch uses what the hardware-compatible emulator lacks; it runs in fast mode.",
            [ToolchainMissing] = "The ESP32 toolchain is not installed; the board runs in fast mode.",
            [I2cAttached] = "A device joined a board's I2C bus.",
            [DeviceAttached] = "A device was attached to a board (a bus, a pin).",
            [DeviceWarning] = "A board's device model warned (as it gave it).",
            [LedStripAttached] = "An LED strip was attached to a board's pin.",
            [ModbusListening] = "A remote I/O module's Modbus TCP server is listening.",
            [ModbusProblem] = "A Modbus TCP server could not be opened.",
            [OpcUaListening] = "A PLC's OPC UA server is listening.",
            [OpcUaProblem] = "An OPC UA server could not be opened.",
            [MachineMessage] = "A machine said something about its state (a cylinder at its end, a compressor started).",
            [MachineFault] = "A machine faulted (a PLC in STOP, an injected fault, a safety circuit open).",
            [CylinderExtended] = "A pneumatic or hydraulic cylinder reached its extended end.",
            [CylinderRetracted] = "A pneumatic or hydraulic cylinder reached its retracted end.",
            [HydraulicUnitMissing] = "A hydraulic cylinder names a unit the world does not have; it uses its own supply pressure.",
            [AirSourceMissing] = "A pneumatic cylinder or tool names a compressor the world does not have; it uses a fixed supply.",
            [CompressorStarted] = "A compressor started: its tank fell to the cut-in pressure (bar in the message).",
            [CompressorStopped] = "A compressor stopped: its tank reached the cut-out pressure (bar in the message).",
            [MotorSupplyLow] = "A machine's motor (a compressor, a hydraulic unit) wired to a supply cannot start or stalls: the supply's voltage at its L and N is under 80 % of the motor's rating (volts in the message).",
            [LimitSwitchPressed] = "A limit switch was pressed.",
            [LimitSwitchReleased] = "A limit switch was let go.",
            [LightCurtainBroken] = "Something broke a light curtain's beams: its safety circuit opened.",
            [LightCurtainClear] = "A light curtain's beams are clear again.",
            [SafetyRelayOn] = "A safety relay closed its safety contacts: both channels closed and its reset released.",
            [SafetyRelayOpened] = "A safety relay opened its safety contacts: an emergency stop, a guard door or a light curtain broke its chain.",
            [SafetyRelayFault] = "A safety relay locked out: its two channels disagreed for longer than their simultaneity time (a welded or broken contact); both must open to clear it.",
            [GuardDoorOpened] = "A guard door's safety switch opened: its actuator left the switch head.",
            [GuardDoorClosed] = "A guard door's safety switch closed: its actuator is in the switch head.",
            [FaultInjected] = "A fault set on a machine began (its id in the message).",
            [VacuumGripLost] = "A vacuum gripper let its part go: the part pulled harder than the cups hold.",
            [PalletChanged] = "A full pallet was taken away and an empty one put in its place.",
            [PathCollision] = "An arm's next move runs into something (checked before it starts).",
            [PlcBuildFailed] = "A PLC program did not build: the PLC stays in STOP.",
            [PlcStop] = "A PLC went to STOP: its program faulted.",
            [PlcLoaded] = "A PLC program was loaded and the PLC is in RUN.",
            [PlcRestarted] = "A PLC was restarted and is in RUN.",
            [ArmProgramError] = "An arm program has an error (its line in the message); it will not start.",
            [ArmNoProgram] = "An arm was started with no program.",
            [ArmNotReset] = "An arm with a fault was started before it was reset.",
            [ArmBusy] = "An arm refused a manual move: its program runs, it has a fault or a safety stop is on.",
            [ArmSafetyOpen] = "An arm was started while its safety circuit was open.",
            [ArmSafetyStop] = "The safety circuit opened while an arm moved: it made a controlled stop.",
            [ArmFault] = "An arm faulted.",
            [ArmOverload] = "An arm's axis cannot carry its load on this path.",
            [ArmTrackingError] = "An arm's joint fell too far behind its path: an obstacle, a collision or too heavy a load.",
            [ArmTargetUnreachable] = "An arm's target is outside its joint limits or its reach, or the straight path to it cannot be planned.",
            [ArmIoMissing] = "An arm program uses an input or an output the arm does not have.",
            [ArmGripFailed] = "An arm's gripper did not get hold of its part in time.",
            [ArmProgramDone] = "An arm program came to its end.",
            [ArmPalletFull] = "An arm filled its pallet pattern; the pallet is changed."
        };

        /// <summary>
        /// The English name of a catalog name used in an event's text (a material, a liquid, the ground); a name it does not
        /// know (a part the user named) comes back as written.
        /// </summary>
        public static string En(string? name) => name != null && Names.TryGetValue(name, out var en) ? en : name ?? string.Empty;

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["zemin"] = "ground",
            ["Ahşap (çam, lif yönü)"] = "Wood (pine, along the grain)",
            ["Akrilik (PMMA)"] = "Acrylic (PMMA)",
            ["Alüminyum 6061-T6"] = "Aluminium 6061-T6",
            ["Asetal (POM)"] = "Acetal (POM)",
            ["Bakır"] = "Copper",
            ["Balsa (lif yönü)"] = "Balsa (along the grain)",
            ["Cam (soda-kireç)"] = "Glass (soda-lime)",
            ["Karbon fiber (pultrüzyon)"] = "Carbon fibre (pultruded)",
            ["Karton boru (kraft)"] = "Cardboard tube (kraft)",
            ["Kauçuk"] = "Rubber",
            ["Kontrplak"] = "Plywood",
            ["Kurşun"] = "Lead",
            ["PET şişe (çift yönlü gerilmiş)"] = "PET bottle (biaxially oriented)",
            ["Pirinç (CuZn39Pb3)"] = "Brass (CuZn39Pb3)",
            ["Yapı çeliği S235"] = "Structural steel S235",
            ["Çinko döküm (Zamak 3)"] = "Die-cast zinc (Zamak 3)",
            ["Su"] = "Water",
            ["Deniz suyu"] = "Sea water",
            ["Etil alkol"] = "Ethanol",
            ["Süt"] = "Milk",
            ["Ayçiçek yağı"] = "Sunflower oil",
            ["Gliserin"] = "Glycerol",
            ["Bal"] = "Honey",
            ["Sabit (belirtilmemiş)"] = "Fixed (unspecified)",
            ["M3 vida + somun (2 adet)"] = "M3 screw + nut (2 pcs)",
            ["Plastiğe vida (M3, 2 adet, yivli)"] = "Screw into plastic (M3, 2 pcs, thread-forming)",
            ["Japon yapıştırıcısı (siyanoakrilat)"] = "Super glue (cyanoacrylate)",
            ["Epoksi (iki bileşenli)"] = "Epoxy (two-part)",
            ["Sıcak tutkal (EVA)"] = "Hot glue (EVA)",
            ["Çift taraflı köpük bant"] = "Double-sided foam tape",
            ["Kelepçe (plastik zip bağı)"] = "Cable tie (plastic zip tie)",
            ["Lehim (Sn63/Pb37)"] = "Solder (Sn63/Pb37)",
            ["ateşleyici"] = "igniter"
        };
    }
}
