using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Mechanics
{
    public enum VehicleKind
    {
        None,

        /// <summary>Two driven wheels plus a front ball caster (differential drive robot car).</summary>
        Rover,

        /// <summary>Quadcopter in X layout.</summary>
        Quadcopter
    }

    public enum SensorKind
    {
        /// <summary>Downward IR reflectance (TCRT5000 / line sensor).</summary>
        Line,

        /// <summary>Forward IR proximity switch.</summary>
        Obstacle,

        /// <summary>HC-SR04 time-of-flight ranger.</summary>
        Ultrasonic,

        /// <summary>Accelerometer / gyroscope.</summary>
        Imu,

        /// <summary>[arac-lidar] A scanning LiDAR: the mount is the middle of its foot.</summary>
        Lidar,

        /// <summary>[arac-kamera] Camera module.</summary>
        Camera
    }

    /// <summary>A motor of the schematic attached to a wheel or propeller slot.</summary>
    public sealed class MotorMount
    {
        public string RefDes { get; set; } = string.Empty;

        /// <summary>"L" / "R" for a rover (and "L2" / "R2" on its second axle), "M1".."M4" for a quadcopter.</summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>Mounted the other way round: positive motor rotation drives backwards.</summary>
        public bool Reverse { get; set; }

        /// <summary>Gearbox efficiency override (0..1); null = typical for the ratio (≈0.9 per 4:1 plastic stage).</summary>
        public double? GearEfficiency { get; set; }

        /// <summary>Gear backlash at the output shaft in degrees; null = typical (2° plastic gearhead, 0 direct drive).</summary>
        public double? BacklashDeg { get; set; }
    }

    /// <summary>
    /// A rigid part attached to the chassis (or to another link) by a joint: robot arm
    /// segment, gripper finger, flap, lifting fork. Its box extends from the joint along the
    /// link's +x axis; at rest the link frame is parallel to the chassis frame. A servo of the
    /// schematic can drive a hinge.
    /// </summary>
    public sealed class LinkMount
    {
        public string Name { get; set; } = "kol";

        /// <summary>Name of the parent link; empty = the chassis.</summary>
        public string Parent { get; set; } = string.Empty;

        public JointKind Joint { get; set; } = JointKind.Hinge;

        /// <summary>Joint position in the parent frame (chassis frame for the chassis, metres).</summary>
        public double X { get; set; }

        public double Y { get; set; }
        public double Z { get; set; }

        /// <summary>Joint axis in the parent frame (default: pitch about y).</summary>
        public double AxisX { get; set; }

        public double AxisY { get; set; } = 1;
        public double AxisZ { get; set; }

        public double Length { get; set; } = 0.08;
        public double Width { get; set; } = 0.02;
        public double Thickness { get; set; } = 0.006;

        /// <summary>Mass in kg; 0 = from the material density and the box volume.</summary>
        public double Mass { get; set; }

        public string Material { get; set; } = "PLA";

        /// <summary>Joint limits (degrees for a hinge, metres for a slider).</summary>
        public double? Lower { get; set; }

        public double? Upper { get; set; }

        /// <summary>Servo of the schematic driving this joint (empty = passive).</summary>
        public string ServoRefDes { get; set; } = string.Empty;

        /// <summary>Servo angle (degrees) at which the joint angle is zero.</summary>
        public double ServoOffsetDeg { get; set; } = 90;

        /// <summary>+1, or −1 for a mirrored finger driven by the same servo.</summary>
        public double ServoScale { get; set; } = 1;

        /// <summary>Joint friction torque (N·m).</summary>
        public double Friction { get; set; }

        /// <summary>The joint snaps above this force (N) / torque (N·m); null = from the link's material strength.</summary>
        public double? BreakForce { get; set; }

        public double? BreakTorque { get; set; }
    }

    /// <summary>A sensor of the schematic placed on the vehicle (body frame, metres, yaw in degrees).</summary>
    public sealed class SensorMount
    {
        public string RefDes { get; set; } = string.Empty;
        public SensorKind Kind { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double Yaw { get; set; }

        /// <summary>[arac-yerlesim] Tilt in degrees, + looks down, as a world's rpy_deg turns.</summary>
        public double Pitch { get; set; }

        /// <summary>[arac-yerlesim] How it is turned on the vehicle.</summary>
        internal Quat Turn => (Quat.FromYaw(Yaw * Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitY, Pitch * Math.PI / 180)).Normalized();

        /// <summary>Switching distance of a proximity sensor (m).</summary>
        public double Range { get; set; } = 0.12;

        /// <summary>[cizgi-arac] The same mount at another height.</summary>
        internal SensorMount At(double z)
        {
            var moved = (SensorMount)MemberwiseClone();
            moved.Z = z;
            return moved;
        }
    }

    /// <summary>A board, battery or module placed on the chassis deck (body frame, metres).</summary>
    public sealed class ModuleMount
    {
        public string RefDes { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public int Rotation { get; set; }

        /// <summary>Weight override in kg (null = estimated from the part).</summary>
        public double? MassKg { get; set; }

        /// <summary>
        /// Force (N) the fastening holds before the module tears off (double-sided tape ≈ 20 N,
        /// zip ties ≈ 80 N, screws ≈ 300 N); null = 60 N (foam tape).
        /// </summary>
        public double? HoldForce { get; set; }
    }

    /// <summary>
    /// Mechanical build of the project: what kind of vehicle the circuits sit on,
    /// which motors turn which wheels or propellers, where sensors look and where
    /// boards are mounted. Saved inside the schematic file.
    /// </summary>
    public sealed class AssemblyDocument
    {
        public VehicleKind Kind { get; set; } = VehicleKind.None;
        public string Arena { get; set; } = "oval";

        /// <summary>Imported chassis model (any shape), in the chassis frame: x forward, z up, top at the deck.</summary>
        public EmbeddedMesh? ChassisMesh { get; set; }

        public string ChassisMeshName { get; set; } = string.Empty;

        /// <summary>PLA, PETG, ABS, Akrilik, Alüminyum, Çelik, Karbon, MDF, Kontrplak, FR4 …</summary>
        public string ChassisMaterial { get; set; } = "PLA";

        /// <summary>3D-print infill (0..1); solid for non-printed materials.</summary>
        public double ChassisInfill { get; set; } = 0.3;

        /// <summary>Weighed chassis mass in kg; overrides volume × density.</summary>
        public double? ChassisMassOverride { get; set; }

        /// <summary>The user's own world, used when <see cref="Arena"/> is "custom".</summary>
        public WorldSpec? World { get; set; }

        // Rover chassis
        public double Length { get; set; } = 0.20;
        public double Width { get; set; } = 0.13;
        public double ChassisMass { get; set; } = 0.08;
        public double WheelRadius { get; set; } = 0.033;
        public double WheelWidth { get; set; } = 0.026;

        /// <summary>Axle position along the chassis (negative = rear).</summary>
        public double AxleX { get; set; } = -0.035;

        /// <summary>
        /// [dort-teker] Where a second axle is along the chassis (docs/gelistirici/tasarim/arac-dort-teker.md); null: motors that turn its
        /// wheels put one opposite the first, and without them the rover has two wheels and a ball caster.
        /// </summary>
        public double? Axle2X { get; set; }

        // Quadcopter frame
        public double ArmLength { get; set; } = 0.045;
        public double FrameMass { get; set; } = 0.006;
        public double PropDiameter { get; set; } = 0.055;

        public List<MotorMount> Motors { get; set; } = new List<MotorMount>();
        public List<SensorMount> Sensors { get; set; } = new List<SensorMount>();
        public List<ModuleMount> Modules { get; set; } = new List<ModuleMount>();

        /// <summary>Articulated parts (arms, grippers) attached by joints.</summary>
        public List<LinkMount> Links { get; set; } = new List<LinkMount>();

        /// <summary>Tyre material (rubber, foam, plastic …).</summary>
        public string WheelMaterial { get; set; } = "rubber";

        /// <summary>Hard impacts can break parts (propellers, arms, wheels, modules, joints).</summary>
        public bool Breakable { get; set; } = true;

        /// <summary>Start pose (m, m, degrees); null uses the arena's default.</summary>
        public double? StartX { get; set; }

        public double? StartY { get; set; }
        public double? StartYaw { get; set; }

        /// <summary>Height of the deck top above the body origin.</summary>
        public double DeckZ => Kind == VehicleKind.Quadcopter ? 0.006 : 0.004;

        /// <summary>[dort-teker] Where the second axle is, its wheels clear of the first's; null for a rover without one.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double? SecondAxle
        {
            get
            {
                if (Kind != VehicleKind.Rover || Axle2X == null && MotorFor("L2") == null && MotorFor("R2") == null) return null;
                double apart = 2 * WheelRadius + 0.004, at = Axle2X ?? -AxleX;
                return at < AxleX || at == AxleX && AxleX > 0 ? Math.Min(at, AxleX - apart) : Math.Max(at, AxleX + apart);
            }
        }

        /// <summary>[dort-teker] The rover's wheels by their task: the first axle's, then the second's where it has one.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<string> WheelRoles => SecondAxle == null ? TwoWheels : FourWheels;

        /// <summary>[dort-teker] Where the wheel of a task stands along the chassis.</summary>
        public double WheelX(string role) => role.EndsWith("2", StringComparison.Ordinal) ? SecondAxle ?? AxleX : AxleX;

        /// <summary>
        /// [dort-teker] Which way a gear motor's body lies from its axle, +1 forward and -1 back: forward on two wheels, between the axles
        /// where they are far enough apart for two (a TT motor reaches 59 mm), else outwards.
        /// </summary>
        public int BodySide(string role)
        {
            if (SecondAxle is not { } second) return 1;
            bool rear = WheelX(role) <= Math.Min(AxleX, second), between = Math.Abs(second - AxleX) >= 0.12;
            return rear == between ? 1 : -1;
        }

        internal static readonly string[] TwoWheels = { "L", "R" }, FourWheels = { "L", "R", "L2", "R2" };

        /// <summary>[cizgi-arac] Height of the body origin above the floor it stands on.</summary>
        public double RideHeight => Kind == VehicleKind.Quadcopter ? 0.012 : WheelRadius + 0.012;

        /// <summary>
        /// [cizgi-arac] The height on the vehicle that puts a line module 4 mm above the floor, where its eyes see best. They were
        /// hung 16 mm above it, farther than such an eye sees; a mount still standing at that height comes down.
        /// </summary>
        private double LineZ => 0.004 - RideHeight - DeckZ;

        public MotorMount? MotorFor(string role) =>
            Motors.FirstOrDefault(m => string.Equals(m.Role, role, StringComparison.OrdinalIgnoreCase));

        // ------------------------------------------------------------------ auto configuration

        /// <summary>
        /// Builds a sensible assembly from the schematic: a flight controller makes a
        /// quadcopter whose motor slots follow the FC outputs they are wired to;
        /// otherwise two motors make a rover. Sensors and modules are placed on the deck.
        /// Existing mounts that still refer to parts in the schematic are kept.
        /// </summary>
        public static AssemblyDocument AutoConfigure(Schematic schematic, PartLibrary library, AssemblyDocument? existing = null)
        {
            var doc = existing ?? new AssemblyDocument();
            Configure(doc, schematic, library, existing == null, decides: true);
            return doc;
        }

        /// <summary>
        /// [arac-yerlesim] The vehicle as a run builds it: a part of the circuit nobody gave a place takes a free one, a motor nobody gave a
        /// task takes a wheel or a propeller that has none; what the circuit no longer has is left out. This very document when nothing
        /// is missing, else a copy: the project's own stays as it is (docs/gelistirici/tasarim/arac-yerlesim-api.md).
        /// </summary>
        public AssemblyDocument Placed(Schematic schematic, PartLibrary library)
        {
            if (Kind == VehicleKind.None) return this;
            var copy = (AssemblyDocument)MemberwiseClone();
            copy.Motors = new List<MotorMount>(Motors);
            copy.Sensors = new List<SensorMount>(Sensors);
            copy.Modules = new List<ModuleMount>(Modules);
            Configure(copy, schematic, library, false, decides: false);
            return copy.Motors.SequenceEqual(Motors) && copy.Sensors.SequenceEqual(Sensors) && copy.Modules.SequenceEqual(Modules) ? this : copy;
        }

        /// <summary>
        /// The first free place for one more sensor of a kind: where it stands, then beside it, one side and the other, as far as the
        /// vehicle is wide. [montaj-yeri] Where the front is full it stands at the tail and looks back, and then in rows further in;
        /// a line sensor in rows further in at once.
        /// </summary>
        private static void Stand(AssemblyDocument doc, SensorMount mount, double step, int side)
        {
            double front = mount.X, half = Math.Max(0, doc.Width / 2);
            for (int row = 0; ; row++)
            {
                bool tail = row == 1 && mount.Kind != SensorKind.Line;
                mount.X = tail ? -front : front - 0.025 * (mount.Kind == SensorKind.Line ? row : Math.Max(0, row - 1));
                mount.Yaw = tail ? 180 : 0;
                for (int n = 0; step * ((n + 1) / 2) <= half + 1e-9; n++)
                {
                    mount.Y = (n % 2 == 0 ? side : -side) * step * ((n + 1) / 2) + 0.0;   // (never -0)
                    if (doc.Sensors.All(s => s == mount || s.Kind != mount.Kind || Math.Abs(s.X - mount.X) > 0.02 || Math.Abs(s.Y - mount.Y) >= step * 0.6)) return;
                }
            }
        }

        /// <param name="decides">The circuit says what kind of vehicle it is; else it stays the kind it is.</param>
        private static void Configure(AssemblyDocument doc, Schematic schematic, PartLibrary library, bool fresh, bool decides)
        {
            var netlist = schematic.BuildNetlist(library);
            var parts = schematic.Parts.Select(p => (Part: p, Def: library.Find(p.PartId))).Where(x => x.Def != null).ToList();
            var motors = parts.Where(x => x.Def!.MotorLeads != null).Select(x => x.Part).ToList();
            var fc = parts.FirstOrDefault(x => x.Def!.Id == "flight-controller").Part;

            doc.Motors.RemoveAll(m => schematic.FindPart(m.RefDes) == null);
            doc.Sensors.RemoveAll(m => schematic.FindPart(m.RefDes) == null);
            doc.Modules.RemoveAll(m => schematic.FindPart(m.RefDes) == null);
            for (int i = 0; i < doc.Sensors.Count; i++)
                if (doc.Kind == VehicleKind.Rover && doc.Sensors[i] is { Kind: SensorKind.Line } hung && Math.Abs(hung.Z - doc.LineZ - 0.012) < 1e-6) doc.Sensors[i] = hung.At(doc.LineZ);

            if (decides && fc != null)
            {
                doc.Kind = VehicleKind.Quadcopter;
                if (doc.Arena == "oval" && fresh) doc.Arena = "empty";
            }
            else if (decides && motors.Count >= 2)
            {
                doc.Kind = VehicleKind.Rover;
            }

            if (doc.Kind == VehicleKind.Quadcopter && fc != null)
            {
                foreach (var role in new[] { "M1", "M2", "M3", "M4" })
                {
                    if (doc.MotorFor(role) != null) continue;
                    var net = netlist.NetOf(fc.RefDes, role);
                    var motor = net == null ? null : motors.FirstOrDefault(m => net.Connections.Any(c => c.RefDes == m.RefDes));
                    if (motor != null && doc.Motors.All(x => x.RefDes != motor.RefDes))
                    {
                        doc.Motors.Add(new MotorMount { RefDes = motor.RefDes, Role = role });
                    }
                }
            }
            else if (doc.Kind == VehicleKind.Rover)
            {
                var ordered = motors.OrderBy(m => m.Position.X).ThenBy(m => m.Position.Y).ToList();
                List<SchematicPart> Free() => ordered.Where(m => doc.Motors.All(x => x.RefDes != m.RefDes) && doc.Modules.All(x => x.RefDes != m.RefDes)).ToList();
                if (doc.Motors.Count == 0 && Free() is { Count: >= 4 } all)
                {
                    // [dort-teker] two motors on the same two nets turn the wheels of one side
                    string Fed(SchematicPart m)
                    {
                        var (a, b) = library.Find(m.PartId)!.MotorLeads!.Value;
                        return string.Join("|", new[] { a, b }.Select(pin => netlist.NetOf(m.RefDes, pin)?.Name ?? m.RefDes + "." + pin).OrderBy(n => n, StringComparer.Ordinal));
                    }

                    var left = all[0];
                    var right = all.Skip(1).FirstOrDefault(m => Fed(m) != Fed(left)) ?? all[1];
                    var left2 = all.FirstOrDefault(m => m != left && m != right && Fed(m) == Fed(left)) ?? all.First(m => m != left && m != right);
                    var right2 = all.FirstOrDefault(m => m != left && m != right && m != left2 && Fed(m) == Fed(right)) ?? all.First(m => m != left && m != right && m != left2);
                    foreach (var (role, motor) in new[] { ("L", left), ("R", right), ("L2", left2), ("R2", right2) }) doc.Motors.Add(new MotorMount { RefDes = motor.RefDes, Role = role });
                }

                foreach (var role in new[] { "L", "R" })
                {
                    var free = ordered.FirstOrDefault(m => doc.Motors.All(x => x.RefDes != m.RefDes));
                    if (doc.MotorFor(role) == null && free != null) doc.Motors.Add(new MotorMount { RefDes = free.RefDes, Role = role });
                }

                // two more that have no place take the second axle; a single one turns something else, a pump, a brush
                var more = Free();
                var open = new[] { "L2", "R2" }.Where(role => doc.MotorFor(role) == null).ToList();
                if (more.Count >= open.Count)
                    foreach (var (role, motor) in open.Zip(more, (role, motor) => (role, motor))) doc.Motors.Add(new MotorMount { RefDes = motor.RefDes, Role = role });
            }
            else if (doc.Kind == VehicleKind.None)
            {
                return;
            }

            doc.Modules.RemoveAll(m => doc.Motors.Any(x => x.RefDes == m.RefDes));   // [kodlayicili-motor] it lay on the deck as a module does

            // Sensors
            bool linesStand = doc.Sensors.Any(s => s.Kind == SensorKind.Line);
            var lineSensors = new List<SensorMount>();
            foreach (var (part, def) in parts)
            {
                if (doc.Sensors.Any(s => s.RefDes == part.RefDes)) continue;
                var kind = SensorKindOf(def!, schematic.ResolveParameters(library, part));
                if (kind == null) continue;
                if (kind is SensorKind.Lidar or SensorKind.Camera && doc.Modules.Any(m => m.RefDes == part.RefDes)) continue;   // [arac-lidar] it stands on the deck already
                var mount = new SensorMount { RefDes = part.RefDes, Kind = kind.Value };
                if (doc.Kind == VehicleKind.Rover)
                {
                    double front = doc.Length / 2;
                    switch (kind.Value)
                    {
                        case SensorKind.Line:
                            mount.X = front + 0.004;
                            mount.Z = doc.LineZ;
                            if (linesStand) Stand(doc, mount, 0.016, 1);
                            else lineSensors.Add(mount);
                            break;
                        case SensorKind.Obstacle:
                            mount.X = front;
                            Stand(doc, mount, 0.03, 1);
                            mount.Yaw += mount.Y * (mount.Yaw == 0 ? 600 : -600);
                            mount.Z = 0.01;
                            break;
                        case SensorKind.Ultrasonic:
                            mount.X = front - 0.01;
                            Stand(doc, mount, 0.048, 1);   // one is 45 mm wide
                            mount.Z = 0.025;
                            break;
                        case SensorKind.Camera:
                            // [arac-kamera] at the front, over the ranger where there is one; more of them side by side
                            mount.X = front - 0.01;
                            Stand(doc, mount, 0.03, -1);
                            mount.Z = parts.Any(p => p.Def!.Id == "hc-sr04") ? 0.05 : 0.02;
                            break;
                        case SensorKind.Lidar:
                            mount.Z = 0.03;   // on stand-offs, over the boards
                            break;
                        default:
                            mount.Z = 0.01;
                            break;
                    }
                }
                else
                {
                    mount.Z = kind.Value == SensorKind.Ultrasonic ? -0.01 : kind.Value == SensorKind.Lidar ? 0.02 : 0.01;
                    mount.Yaw = 0;
                    if (kind.Value == SensorKind.Camera) mount.X = 0.03;   // ahead of the flight controller
                }

                doc.Sensors.Add(mount);
            }

            // Line sensors straddle the tape symmetrically, left (+y) to right.
            if (lineSensors.Count > 0)
            {
                var sorted = lineSensors.OrderBy(s => schematic.FindPart(s.RefDes)!.Position.X).ToList();
                double spacing = sorted.Count == 2 ? 0.03 : 0.016;
                for (int i = 0; i < sorted.Count; i++)
                {
                    sorted[i].Y = (sorted.Count - 1) / 2.0 * spacing - i * spacing;
                }
            }

            // Modules on the deck in a simple grid (boards first, then the rest).
            var mountable = parts.Where(x => IsModule(x.Def!) && doc.Sensors.All(s => s.RefDes != x.Part.RefDes) &&
                                             doc.Motors.All(m => m.RefDes != x.Part.RefDes))
                .OrderBy(x => x.Def!.Symbol == SymbolKind.Board ? 0 : x.Def!.Symbol == SymbolKind.Battery ? 1 : 2)
                .Select(x => x.Part).ToList();
            foreach (var part in mountable)
            {
                if (doc.Modules.Any(m => m.RefDes == part.RefDes)) continue;
                if (doc.Kind == VehicleKind.Quadcopter)
                {
                    doc.Modules.Add(new ModuleMount { RefDes = part.RefDes, X = 0, Y = 0 });
                    continue;
                }

                double gx, gy;
                int idx = 0;
                do
                {
                    gx = doc.Length / 2 - 0.045 - idx / 2 * 0.06;
                    gy = idx % 2 == 0 ? 0.03 : -0.03;
                    idx++;
                }
                while (doc.Modules.Any(m => Math.Abs(m.X - gx) < 0.03 && Math.Abs(m.Y - gy) < 0.03));
                doc.Modules.Add(new ModuleMount { RefDes = part.RefDes, X = gx, Y = gy });
            }
        }

        public static SensorKind? SensorKindOf(PartDefinition def, IReadOnlyDictionary<string, string> parameters)
        {
            if (def.Id == "hc-sr04") return SensorKind.Ultrasonic;
            if (def.Id.IndexOf("mpu", StringComparison.OrdinalIgnoreCase) >= 0) return SensorKind.Imu;
            if (SensingParts.IsLineSensor(def.Id)) return SensorKind.Line;   // the real optical line modules
            if (def.Id == SensingParts.LidarId) return SensorKind.Lidar;
            if (def.Id == SensingParts.CameraId) return SensorKind.Camera;
            if (def.Id != "sensor-module") return null;
            parameters.TryGetValue("quantity", out var q);
            switch (q)
            {
                case "reflectance": return SensorKind.Line;
                case "obstacle": return SensorKind.Obstacle;
                default: return null;
            }
        }

        private static bool IsModule(PartDefinition def) =>
            def.Symbol == SymbolKind.Board || def.Symbol == SymbolKind.Battery || def.Symbol == SymbolKind.Module ||
            def.Id == "motor-driver" || def.Id == "breadboard";

        // ------------------------------------------------------------------ masses

        /// <summary>
        /// [tek-kutle] What a part of the vehicle's circuit weighs (kg): as the same part does in a world. The vehicle had a rule of
        /// its own, where a servo, a relay and everything soldered weighed nothing and a lidar 3 g. A label, a meter, a fault put in
        /// a line and a supply on the bench are no weight on the vehicle.
        /// </summary>
        public static double PartMass(SchematicPart part, PartLibrary library)
        {
            if (library.Find(part.PartId) is not { } def || Sandbox.ProjectAssembly.IsVirtual(def)) return 0;
            if (def.Symbol is SymbolKind.VoltageSource or SymbolKind.CurrentSource or SymbolKind.SignalSource or SymbolKind.BenchSupply || def.Id is "line-fault" or "loose-contact") return 0;
            var o = new Sandbox.WorldObject { Kind = Sandbox.WorldObjectKind.Component, PartId = part.PartId, PresetId = part.PresetId };
            foreach (var own in part.Parameters) o.Parameters[own.Key] = own.Value;
            return new Automation.ApproximateGeometry(new Sandbox.WorldDocument(), library).MassOf(o);
        }
    }
}
