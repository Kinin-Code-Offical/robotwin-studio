using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>What a world object is.</summary>
    public enum WorldObjectKind
    {
        /// <summary>A circuit board the user designed (schematic + PCB + firmware), embedded in the world.</summary>
        Board,

        /// <summary>One catalogue part as a free-standing physical object: servo, motor, battery, sensor, display, Arduino …</summary>
        Component,

        /// <summary>A mechanical primitive: box, plate, cylinder, wheel, sphere.</summary>
        Body,

        /// <summary>An imported 3D model (STL/OBJ/PLY) used as a mechanical part.</summary>
        Model,

        /// <summary>
        /// [empty] Unity's empty GameObject: a named place and a parent to group parts under, with no shape, mass or
        /// circuit. A run does not see it (<see cref="WorldDocument.ForRun"/>): what is mounted on it rides on whatever
        /// it is mounted on, or stands free when it stands free.
        /// </summary>
        Empty
    }

    /// <summary>Position (metres, Z up) and orientation (degrees, roll-pitch-yaw about X, Y, Z).</summary>
    public sealed class WorldPose
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double Roll { get; set; }
        public double Pitch { get; set; }
        public double Yaw { get; set; }

        public WorldPose Clone() => (WorldPose)MemberwiseClone();

        [JsonIgnore]
        public Vec3 Position => new Vec3(X, Y, Z);

        [JsonIgnore]
        public Quat Orientation =>
            Quat.FromAxisAngle(Vec3.UnitZ, Yaw * Math.PI / 180.0) *
            Quat.FromAxisAngle(Vec3.UnitY, Pitch * Math.PI / 180.0) *
            Quat.FromAxisAngle(Vec3.UnitX, Roll * Math.PI / 180.0);

        /// <summary>Object-local point (metres) to world.</summary>
        public Vec3 ToWorld(Vec3 local) => Position + Orientation.Rotate(local);
    }

    public sealed class WorldObject
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public WorldObjectKind Kind { get; set; }
        public WorldPose Pose { get; set; } = new WorldPose();

        /// <summary>Fixed in the world (a table, a wall, a test stand); not moved by physics.</summary>
        public bool IsStatic { get; set; }

        /// <summary>Material of bodies and models (density, friction): PLA, PETG, ABS, ALÜMİNYUM, ÇELİK, AHŞAP, KAUÇUK …</summary>
        public string Material { get; set; } = "PLA";

        /// <summary>Mass override in kg (null = computed from geometry and parts).</summary>
        public double? MassKg { get; set; }

        /// <summary>
        /// [robust] The mass a run gives the part: <see cref="MassKg"/> when it is a positive number, else
        /// <paramref name="automatic"/> (the one from its shape and material). 0 means automatic, as the inspector says and
        /// the physics menu's reset writes; read as 0 kg, a reset part weighed 0.1 g.
        /// </summary>
        public double MassOr(double automatic) => MassKg is double m && m > 0 && double.IsFinite(m) ? m : automatic;

        /// <summary>Display colour "#RRGGBB" (null = material colour).</summary>
        public string? Color { get; set; }

        // ---- Board
        /// <summary>Id of the <see cref="WorldDesign"/> this board instantiates (several objects may share one design).</summary>
        public string? DesignId { get; set; }

        // ---- Component
        public string? PartId { get; set; }
        public string? PresetId { get; set; }
        public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Program of a stand-alone programmable component (an Arduino or ESP32 placed directly in the world).</summary>
        public FirmwareSource? Firmware { get; set; }

        /// <summary>
        /// [nvs] What its ESP32s' flash held when the world last stopped (NVS, EEPROM, files, the saved network), by the
        /// board's reference inside it (its own U1 when it stands alone): there again at the next run, as a board keeps
        /// it through a power cut. Null: nothing kept.
        /// </summary>
        public Dictionary<string, RobotTwin.CoreSim.Firmware.Esp32.BoardFlash>? Flash { get; set; }

        // ---- Body
        /// <summary>"box", "plate", "cylinder", "wheel", "sphere".</summary>
        public string Shape { get; set; } = "box";

        /// <summary>Size in metres: box X×Y×Z; cylinder/wheel diameter = SizeX, width/height = SizeZ; sphere diameter = SizeX.</summary>
        public double SizeX { get; set; } = 0.1;
        public double SizeY { get; set; } = 0.1;
        public double SizeZ { get; set; } = 0.1;

        // ---- Model
        public EmbeddedMesh? Mesh { get; set; }
        public string? MeshName { get; set; }

        /// <summary>
        /// [mesh-bolge] Regions of the model picked by its faces (triangles of <see cref="Mesh"/>): a flexible band splits the
        /// part into rigid pieces bending about it (Sandbox/WorldPhysics.MeshRegions.cs). Null when none.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<MeshRegion>? Regions { get; set; }

        /// <summary>
        /// [assembly] The part of a Parça (model) document this object was sent from ("document id/object id"):
        /// sending that part again updates this object (shape, mass, material) and keeps where it is mounted.
        /// </summary>
        public string? ModelSource { get; set; }

        /// <summary>
        /// [assembly] Where the part's own origin (as modelled) sits in the object's frame (m, x/y/z). The mesh is shown
        /// and simulated about its bounding box, which moves when the part changes shape; this keeps the part's
        /// origin, and so its mounting holes, where they were when it is sent again.
        /// </summary>
        public double[]? ModelOrigin { get; set; }

        /// <summary>[l4-l5] The model file the part was taken from (absolute), its live link: the part follows when the file changes.</summary>
        public string? ModelPath { get; set; }

        /// <summary>[l4-l5] When the part was taken from <see cref="ModelPath"/> (the file's write time, UTC ticks): a later file is newer.</summary>
        public long ModelStamp { get; set; }

        /// <summary>
        /// [ros] The robot-description link this part is (a URDF link's name): ROS's frame for it (<c>/tf</c>, <c>/odom</c>),
        /// whose origin is <see cref="ModelOrigin"/> in the object's frame. Null: not from a robot description.
        /// </summary>
        public string? Link { get; set; }

        /// <summary>[ros] Sensors the robot description puts on this part (a laser scanner, an IMU), published on ROS.</summary>
        public List<RobotSensor>? RobotSensors { get; set; }

        /// <summary>[assembly] The circuit part this object is ("project id/RefDes"): a Montaj follows that part.</summary>
        public string? ProjectRef { get; set; }

        /// <summary>
        /// [integrity] That part's identity (<see cref="Design.SchematicPart.Uid"/>): a renamed part keeps its object, and with
        /// it where it was put and how it was joined. Empty in Montajs saved before identities (matched by designator then).
        /// </summary>
        public string? PartUid { get; set; }

        /// <summary>[l1-l2] The robot this object came with (<see cref="WorldRobot.Id"/>, "R1"); null for the world's own objects.</summary>
        public string? Robot { get; set; }

        /// <summary>[l1-l2] Its object in that robot's Montaj (the id there): the robot brought up to date finds it again by this.</summary>
        public string? RobotPart { get; set; }

        /// <summary>
        /// [ui-gecersiz] What it was when its robot brought it ("name", "material", "mass", "static", "color", "param:&lt;key&gt;"):
        /// a value the world changed since is an override, kept when the robot is brought up to date and shown as one.
        /// </summary>
        public Dictionary<string, string>? RobotBase { get; set; }

        /// <summary>
        /// [assembly] Mounted mirrored (a rover's right motor on the shared axle): a Montaj lays its cables to the
        /// opposite lead (A ↔ B), as the wires are swapped on a real kit, so "forward" in the code drives forward.
        /// </summary>
        public bool MirroredLeads { get; set; }

        /// <summary>Infill fraction for 3D-printed models and bodies (mass).</summary>
        public double Infill { get; set; } = 1.0;

        /// <summary>[kesit-gorunus] The sections and details of its technical drawing; null for the plain sheet.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Modeling.SheetSetup? Drawing { get; set; }

        public WorldObject Clone()
        {
            var json = JsonSerializer.Serialize(this, RobotWinFormats.Json);
            return JsonSerializer.Deserialize<WorldObject>(json, RobotWinFormats.Json)!;
        }
    }

    /// <summary>A board design embedded in the world (a whole .rwproj package).</summary>
    public sealed class WorldDesign
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        /// <summary>Where the design came from (informational; the world keeps its own copy).</summary>
        public string? SourcePath { get; set; }

        [JsonIgnore]
        public ProjectPackage Package { get; set; } = new ProjectPackage();
    }

    /// <summary>
    /// One end of a cable: an object and an electrical pin on it. For a board the pin is
    /// "RefDes.Pin" of a part on the board (usually a connector, "J1.2"); for a component
    /// it is the part's pin name ("SIG", "V+", "GND", "D9" …).
    /// </summary>
    public sealed class CableEnd
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Pin { get; set; } = string.Empty;

        public override string ToString() => ObjectId + ":" + Pin;
    }

    public sealed class WorldCable
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        /// <summary>[assembly] Laid by a Montaj for this net of a project ("project id/net"); cables you lay yourself have none.</summary>
        public string? ProjectNet { get; set; }

        /// <summary>[l1-l2] The robot that brought it (<see cref="WorldRobot.Id"/>); null for the world's own.</summary>
        public string? Robot { get; set; }
        public CableEnd A { get; set; } = new CableEnd();
        public CableEnd B { get; set; } = new CableEnd();

        /// <summary>Length in metres; 0 = from the distance between the ends plus slack.</summary>
        public double Length { get; set; }

        /// <summary>
        /// [route] Cut to its way and held along it with cable ties (a drone's motor and battery leads, a robot's harness):
        /// with no length of its own it gets only a few millimetres of slack, and it is laid along its route instead of
        /// bowed out.
        /// </summary>
        public bool Tied { get; set; }

        /// <summary>
        /// [yalniz-elektrik] It carries its current and nothing else: no rope is made for it, so it neither sags, rests on parts, pulls
        /// its ends nor comes out of them, and it is drawn along the way it was laid, carried with the parts at its two ends. A harness
        /// inside a body takes none of the run's time.
        /// </summary>
        public bool ElectricalOnly { get; set; }

        /// <summary>American wire gauge (24 = typical jumper wire, 18 = motor lead, 12 = battery lead).</summary>
        public double Awg { get; set; } = 24;

        public string Color { get; set; } = "#E5484D";

        /// <summary>
        /// Contact resistance of one plugged-in end (Dupont / 2.54 mm header socket): 10–30 mΩ new,
        /// 50–100 mΩ worn. Every world cable is plugged in unless an end is marked soldered.
        /// </summary>
        public const double PlugContactResistance = 0.025;

        /// <summary>A wire soldered to a pad or terminal: the joint itself is a fraction of a milliohm.</summary>
        public const double SolderJointResistance = 0.0005;

        /// <summary>End A is soldered (no plug contact).</summary>
        public bool SolderedA { get; set; }

        /// <summary>End B is soldered (no plug contact).</summary>
        public bool SolderedB { get; set; }

        /// <summary>Contact resistance of one end; a plug being pulled loosens (tension / pull-out force, 0…1).</summary>
        public double EndContact(bool endA, double pull = 0)
        {
            if (endA ? SolderedA : SolderedB) return SolderJointResistance;
            double k = Math.Max(0, Math.Min(1, pull));
            return PlugContactFor(Awg) * (1 + 6 * k * k);
        }

        /// <summary>
        /// One plugged end's contact resistance for a wire of this gauge (Ω): a jumper's Dupont socket (AWG 22 and thinner,
        /// 25 mΩ), and the plug sized for a thicker wire, its contact falling with the square of its cross-section (an
        /// XT30 on AWG 16 ≈ 1.6 mΩ, an XT60 on AWG 12 ≈ 0.3 mΩ). A battery lead of AWG 12 had a Dupont's 50 mΩ, fifty times
        /// its own copper's, and turned a short's current into heat in it.
        /// </summary>
        public static double PlugContactFor(double awg)
        {
            if (awg >= 22) return PlugContactResistance;
            double ratio = CrossSection(22) / CrossSection(awg);
            return Math.Max(0.0003, PlugContactResistance * ratio * ratio);
        }

        /// <summary>
        /// Heat capacity of a wire of this gauge and length (J/K): its copper (8960 kg/m³, 385 J/kg·K) and its PVC
        /// insulation (1400 kg/m³, 1000 J/kg·K; a quarter of the conductor's diameter thick, at least 0.2 mm).
        /// </summary>
        public static double HeatCapacity(double awg, double length)
        {
            double area = CrossSection(awg), d = Math.Sqrt(4 * area / Math.PI), t = Math.Max(0.2e-3, 0.25 * d);
            double insulation = Math.PI * ((d / 2 + t) * (d / 2 + t) - d * d / 4);
            double l = Math.Max(1e-4, length);
            return area * l * 8960 * 385 + insulation * l * 1400 * 1000;
        }

        /// <summary>Contact resistance of both ends at rest (Ω).</summary>
        public double ContactResistance => EndContact(true) + EndContact(false);

        /// <summary>Copper resistance at 20 °C for the given length (Ω).</summary>
        public static double Resistance(double awg, double length)
        {
            double area = CrossSection(awg);
            return 1.724e-8 * Math.Max(1e-4, length) / area;
        }

        /// <summary>Conductor cross-section of a gauge (m²).</summary>
        public static double CrossSection(double awg)
        {
            double d = 0.127e-3 * Math.Pow(92.0, (36.0 - awg) / 39.0);
            return Math.PI * d * d / 4.0;
        }

        /// <summary>Continuous current a single PVC-insulated wire carries in free air (A), roughly.</summary>
        public static double Ampacity(double awg)
        {
            // Chassis-wiring values: AWG 28 ≈ 1.4 A … AWG 12 ≈ 41 A (≈ 1.25 dB per gauge).
            return 1.4 * Math.Pow(10.0, (28.0 - awg) * 0.0915);
        }
    }

    public enum WorldJointKind
    {
        /// <summary>Rigidly glued/screwed together.</summary>
        Fixed,

        /// <summary>Rotates about an axis (bearing, servo horn, motor shaft).</summary>
        Hinge,

        /// <summary>Slides along an axis (linear rail).</summary>
        Slider,

        /// <summary>
        /// [d6] Unity's character joint: a ball joint whose turns are limited, a twist about the axis between
        /// <see cref="WorldJoint.Lower"/> and <see cref="WorldJoint.Upper"/> and two swings within
        /// <see cref="WorldJoint.SwingLimit1"/> / <see cref="WorldJoint.SwingLimit2"/> (a shoulder, a hip, a ragdoll's limbs).
        /// </summary>
        Character,

        /// <summary>[d6] Unity's configurable joint: each slide and turn of the joint frame locked, limited or free, with drives.</summary>
        Configurable
    }

    /// <summary>
    /// A mechanical connection between two objects (or an object and the ground).
    /// <see cref="PortA"/>/<see cref="PortB"/> pick a moving sub-part: "horn" of a servo,
    /// "shaft" of a motor; empty = the object's main body.
    /// </summary>
    /// <summary>[assembly] How a project's circuit came into a Montaj.</summary>
    public enum AssemblyForm
    {
        /// <summary>Parts placed on the project's PCB on one board, the rest as separate parts (or all separate without a PCB).</summary>
        Auto,

        /// <summary>The PCB as made: what is placed on it is soldered on one board; motors, batteries … are separate, cabled to it.</summary>
        WithPcb,

        /// <summary>No PCB: every part is a separate part, cabled pin to pin (a prototype on jumpers).</summary>
        LooseParts
    }

    /// <summary>[assembly] A project brought into a Montaj (its own project, or another one added to it).</summary>
    public sealed class AssemblySource
    {
        public string ProjectId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;

        /// <summary>The .rwproj it is read from when it is not the Montaj's own project (null for its own).</summary>
        public string? Path { get; set; }

        public AssemblyForm Form { get; set; } = AssemblyForm.Auto;

        /// <summary>The form actually used (Auto resolved): true = with its PCB board.</summary>
        public bool UsedPcb { get; set; }
    }

    public sealed class WorldJoint
    {
        /// <summary>A copy with the same values (a run's re-targeted joint keeps the editor's untouched).</summary>
        public WorldJoint Clone() => (WorldJoint)MemberwiseClone();

        public string Id { get; set; } = string.Empty;

        /// <summary>[ros] The joint's own name (an imported robot's URDF joint name, what ROS calls it); null: its id.</summary>
        public string? Name { get; set; }

        /// <summary>[l1-l2] The robot that brought it (<see cref="WorldRobot.Id"/>); null for the world's own.</summary>
        public string? Robot { get; set; }

        [JsonIgnore]
        public string RosName => string.IsNullOrEmpty(Name) ? Id : Name!;
        public WorldJointKind Kind { get; set; }
        public string ObjectA { get; set; } = string.Empty;
        public string PortA { get; set; } = string.Empty;

        /// <summary>Null = attached to the ground/world.</summary>
        public string? ObjectB { get; set; }
        public string PortB { get; set; } = string.Empty;

        /// <summary>Anchor point in world coordinates at the time the joint was made (m).</summary>
        public double AnchorX { get; set; }
        public double AnchorY { get; set; }
        public double AnchorZ { get; set; }

        /// <summary>
        /// [eklem-baslangic] The point as one; null when none was given (three zeros in the file), and the joint then holds the
        /// part by its centre of mass. The world's own origin is kept a picometre aside, so that it is told from none: a robot
        /// put at 0, 0, 0 turned its base about its middle.
        /// </summary>
        [JsonIgnore]
        public Mechanics.Vec3? Anchor
        {
            get => AnchorX == 0 && AnchorY == 0 && AnchorZ == 0 ? (Mechanics.Vec3?)null : new Mechanics.Vec3(AnchorX, AnchorY, AnchorZ);
            set
            {
                var p = value ?? default;
                (AnchorX, AnchorY, AnchorZ) = (p.X, p.Y, value != null && p.X == 0 && p.Y == 0 && p.Z == 0 ? 1e-12 : p.Z);
            }
        }

        /// <summary>Axis in world coordinates at the time the joint was made.</summary>
        public double AxisX { get; set; }
        public double AxisY { get; set; }
        public double AxisZ { get; set; } = 1;

        /// <summary>Limits in degrees (hinge) or metres (slider); null = free.</summary>
        public double? Lower { get; set; }
        public double? Upper { get; set; }

        /// <summary>Force (N) above which the joint breaks; 0 = from the fastening (unbreakable when none is set).</summary>
        public double BreakForce { get; set; }

        /// <summary>[break] Torque (N·m) above which the joint breaks (Unity's Break Torque: a bracket bent off, a shaft sheared); 0 = never by torque.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public double BreakTorque { get; set; }

        /// <summary>Coulomb friction of a hinge (N·m: a hub turning on an axle, a bushing) or slider (N); 0 = an ideal bearing.</summary>
        public double Friction { get; set; }

        /// <summary>
        /// [collide] The two parts it joins collide with each other, and the parts beyond them are not kept apart through it:
        /// a flap that swings into its frame stops there, an arm's links strike each other. Off (as default), parts within two
        /// joints of each other pass through each other, as parts drawn touching at a pin must. On, they need their clearance.
        /// </summary>
        public bool CollideConnected { get; set; }

        /// <summary>[fasten] How a fixed joint is fastened: screws, glue, tape, zip tie, solder (<see cref="Sandbox.Fastening"/>); empty = unspecified.</summary>
        public string Fastening { get; set; } = string.Empty;

        /// <summary>
        /// [drive] A motor on a hinge or slider, like a servo axis of an industrial robot: <see cref="DrivePosition"/> holds
        /// the angle (°) or travel (m) at <see cref="DriveTarget"/>, <see cref="DriveSpeedMode"/> turns or slides at it (°/s or
        /// m/s); never with more than <see cref="DriveForce"/> (N·m or N), a position drive no faster than
        /// <see cref="DriveSpeed"/> (°/s or m/s). Empty: no motor, physics alone decides (a bearing, a rail).
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]   // a joint without a motor writes none of these
        public string? Drive { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double DriveTarget { get; set; }

        /// <summary>Peak torque (N·m) or force (N) of the drive; 0 = 10 N·m / 200 N.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double DriveForce { get; set; }

        /// <summary>Top speed of a position drive (°/s or m/s); 0 = 180 °/s / 0.5 m/s.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double DriveSpeed { get; set; }

        /// <summary>
        /// [urdf] The joint this one follows (a gripper's second finger, a URDF <c>mimic</c>): its motor holds
        /// <see cref="MimicFactor"/> × that joint's position + <see cref="MimicOffset"/> (rad or m), as the linkage that couples them.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string? MimicOf { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double? MimicFactor { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double MimicOffset { get; set; }

        /// <summary>
        /// [spring] A spring in the joint, besides any motor: a torsion spring on a hinge (N·m/rad), a coil spring along a
        /// slider (N/m), pulling toward <see cref="SpringRest"/> (° or m); <see cref="SpringDamping"/> (N·m·s/rad or N·s/m) is a
        /// damper along it (a shock absorber, a gas strut, a door closer). 0 = none.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SpringStiffness { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SpringRest { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SpringDamping { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool Sprung => Axial && (SpringStiffness > 0 || SpringDamping > 0);

        /// <summary>A hinge or a slider: one axis to turn about or run along (what motors, springs, bearings and gears act on).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Axial => Kind is WorldJointKind.Hinge or WorldJointKind.Slider;

        /// <summary>[d6] A character or configurable joint: the joint frame's six axes, each locked, limited or free.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SixAxis => Kind is WorldJointKind.Character or WorldJointKind.Configurable;

        /// <summary>
        /// [d6] A configurable joint's slides along the joint frame's X (the axis), Y (the swing axis) and Z, and its turns
        /// about them: locked, limited or free (Unity's X / Y / Z Motion and Angular X / Y / Z Motion).
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AxisMotion MotionX { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AxisMotion MotionY { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AxisMotion MotionZ { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AxisMotion AngularMotionX { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AxisMotion AngularMotionY { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public AxisMotion AngularMotionZ { get; set; }

        /// <summary>[d6] How far the limited slides let the part go from the anchor (m, Unity's Linear Limit).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double LinearLimit { get; set; }

        /// <summary>[d6] The swing limits about the joint frame's Y and Z (°, Unity's Swing 1 / 2 and Angular Y / Z Limit); 0 locks.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SwingLimit1 { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SwingLimit2 { get; set; }

        /// <summary>[d6] The secondary axis (world, Unity's Swing Axis / Secondary Axis): the joint frame's Y; 0 = one across the axis.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SwingAxisX { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SwingAxisY { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double SwingAxisZ { get; set; }

        /// <summary>[d6] The slides' position drive (Unity's X / Y / Z Drive): spring (N/m) and damper (N·s/m) toward the target (m, joint frame).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double LinearDriveStiffness { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double LinearDriveDamping { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TargetX { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TargetY { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TargetZ { get; set; }

        /// <summary>
        /// [d6] The turns' drive (Unity's slerp drive): spring (N·m/rad) and damper (N·m·s/rad) toward the target twist and
        /// swings (°).
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double AngularDriveStiffness { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double AngularDriveDamping { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TargetTwist { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TargetSwing1 { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TargetSwing2 { get; set; }

        /// <summary>
        /// [bearing] What the joint turns in or runs on (Sandbox/Bearings.cs): a ball bearing, a bushing, a linear bearing, a
        /// slide; its friction grows with the load. Null: only <see cref="Friction"/>.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string? Bearing { get; set; }

        /// <summary>[bearing] A hinge's bearing bore (mm); 0 = the bearing's usual one.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double BearingBore { get; set; }

        /// <summary>
        /// [tolerans-analiz] A plain bearing's fit as ISO 286 gives it ("H7/g6", "H7/p6"): its mean clearance at the bore
        /// stands for the bush's usual 0.25 % (negative, an interference that presses at once); null for that.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string? Fit { get; set; }

        /// <summary>[on-yuk] A screwed joint's tightening torque per screw (N·m); 0 = as far as the screw or the parts allow.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TighteningTorque { get; set; }

        public const string DrivePosition = "position";
        public const string DriveSpeedMode = "speed";

        [System.Text.Json.Serialization.JsonIgnore]
        public bool Driven => Axial && (Drive == DrivePosition || Drive == DriveSpeedMode);
    }

    /// <summary>
    /// An open world: boards you designed, free-standing parts, mechanical bodies and
    /// imported models, wired together with cables and joined mechanically, in one
    /// environment that is simulated electrically and physically as a whole.
    /// </summary>
    public sealed class WorldDocument
    {
        public const string Format = "robotwin.world";
        public const int FormatVersion = 1;
        public const string Extension = ".rwworld";

        public string Title { get; set; } = NewNames.Of("Yeni Dünya");   // [api-metin]

        /// <summary>[sonsuz-taban] A new world with nothing in it: its floor is endless. (A file without the setting has a bounded floor.)</summary>
        public static WorldDocument Empty(string title)
        {
            var world = new WorldDocument { Title = title };
            world.Environment.Endless = true;
            return world;
        }

        /// <summary>[default-parent] Unity's default parent: the object new objects are mounted on as they are made; null when none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DefaultParent { get; set; }
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// [assembly] A project's Montaj: its circuit's boards and parts as real 3D parts, the parts designed on the
        /// Parça page and the joints between them (the Montaj stage opens it; other worlds are test environments).
        /// </summary>
        public bool IsAssembly { get; set; }

        /// <summary>[assembly] The project (<see cref="Design.Schematic.ProjectId"/>) a Montaj belongs to.</summary>
        public string? ProjectId { get; set; }

        /// <summary>[assembly] The projects whose circuits are in this Montaj and how each was brought in.</summary>
        public List<AssemblySource> AssemblySources { get; set; } = new List<AssemblySource>();

        public AssemblySource? SourceOf(string projectId) =>
            AssemblySources.FirstOrDefault(s => string.Equals(s.ProjectId, projectId, StringComparison.OrdinalIgnoreCase));
        public WorldSpec Environment { get; set; } = new WorldSpec { Name = NewNames.Of("Atölye"), Width = 4, Depth = 3, Walls = false, Track = "none" };
        /// <summary>
        /// [api-0.13] Sensors added to the world through the API (sensor.add, world.load's "sensors") as they were asked for:
        /// the project's own, saved with it and added again when it is loaded. One added with "temporary": true is the run's
        /// only and is not saved. (A sensor added through the API was lost when the world was saved and opened again.)
        /// </summary>
        public List<System.Text.Json.Nodes.JsonObject>? Sensors { get; set; }

        public List<WorldObject> Objects { get; set; } = new List<WorldObject>();
        public List<WorldCable> Cables { get; set; } = new List<WorldCable>();
        public List<WorldJoint> Joints { get; set; } = new List<WorldJoint>();

        /// <summary>[couple] Gears, belts and lead screws between joints (Sandbox/WorldCoupling.cs); null when the world has none.</summary>
        public List<WorldCoupling>? Couplings { get; set; }

        /// <summary>[mate] Assembly mates between the objects' faces and axes (Sandbox/WorldMates.cs); null when the world has none.</summary>
        public List<WorldMate>? Mates { get; set; }

        /// <summary>[tolerans-zinciri] The gaps whose spread is followed (Sandbox/ToleranceLoop.cs); null when there are none.</summary>
        public List<ToleranceChain>? ToleranceChains { get; set; }

        /// <summary>[dr-ip-makara] Mechanical ropes round the parts (Sandbox/WorldRope.cs); null when the world has none.</summary>
        public List<WorldRope>? Ropes { get; set; }

        /// <summary>[yuk-cizelgesi] Forces, speeds and blows put on the parts at their times (Sandbox/TimedLoad.cs); null when the world has none.</summary>
        public List<TimedLoad>? Loads { get; set; }

        /// <summary>[surtunme-ayrinti] The world's own contact pairs over the material table's (Sandbox/WorldPhysics.Friction.cs); null when none.</summary>
        public List<FrictionPair>? FrictionPairs { get; set; }

        /// <summary>
        /// [malzeme-editor] The project's own materials (Analysis/Fem/ProjectMaterial.cs), objects name them in their material;
        /// null when none. Made known to the solvers as the world is read and as it is run.
        /// </summary>
        public List<Analysis.Fem.ProjectMaterial>? Materials
        {
            get => _materials;
            set
            {
                _materials = value;
                Analysis.Fem.UserMaterials.Use(value);
            }
        }

        private List<Analysis.Fem.ProjectMaterial>? _materials;

        /// <summary>[explode] The exploded view's steps, played in order (Sandbox/ExplodedView.cs); null when the world has none.</summary>
        public List<ExplodeStep>? Explode { get; set; }

        /// <summary>
        /// [couple] Drops what hung on joints that are gone: couplings and loads; an empty list becomes null again. [eklem-api] A joint
        /// that followed one of them keeps its motor, and is held where that says.
        /// </summary>
        public void PruneCouplings()
        {
            if (Loads != null && Loads.RemoveAll(l => l.OfJoint && !Joints.Any(j => string.Equals(j.Id, l.Target, StringComparison.OrdinalIgnoreCase))) > 0 && Loads.Count == 0) Loads = null;   // [yuk-cizelgesi] [yuk-eklem]
            foreach (var j in Joints)
                if (j.MimicOf != null && Joints.All(x => x.Id != j.MimicOf)) (j.MimicOf, j.MimicFactor, j.MimicOffset) = (null, null, 0);
            if (Couplings == null) return;
            Couplings.RemoveAll(c => Joints.All(j => j.Id != c.JointA) || Joints.All(j => j.Id != c.JointB));
            if (Couplings.Count == 0) Couplings = null;
        }

        /// <summary>[layers] Unity's layer names by number (0 is "Varsayılan"); null while only the default exists (Sandbox/WorldLayers.cs).</summary>
        public List<string>? LayerNames { get; set; }

        /// <summary>[layers] The pairs of layers that pass through each other ("a,b"); null when every layer collides.</summary>
        public List<string>? LayerIgnores { get; set; }

        /// <summary>[d15-8] The camera views saved with the world (a name and where the camera looks from); null: none.</summary>
        public List<WorldCameraView>? CameraViews { get; set; }

        /// <summary>[hmi] The operator panel's elements, bound to the PLCs' variables; null when the world has none.</summary>
        public List<HmiWidget>? Hmi { get; set; }

        /// <summary>[hmi-designer] The panel's size and grid; null: the default 800 × 480 screen.</summary>
        public HmiPanelSettings? HmiPanel { get; set; }

        /// <summary>[hmi-alarms] The panel's alarms on the PLCs' variables; null when there are none.</summary>
        public List<HmiAlarm>? HmiAlarms { get; set; }

        /// <summary>[objs] Workshop lighting 0 (dark room) … 1 (bright); the world's own lights matter more in the dark.</summary>
        public double RoomLight { get; set; } = 1.0;

        /// <summary>
        /// [isik] The view's exposure (EV100): the room, the sun, the scene lights and the LEDs drawn by their lux through one
        /// camera (full white at 1.2·π·2^EV lx: EV 4 ≈ 60 lx, 7 ≈ 480 lx an office, 15 ≈ 124 000 lx the sun). Null: each
        /// light by its own (a lamp's 60 lx full white, the sun's 50 000 lx, the room as set). It changes no physics.
        /// </summary>
        public double? Exposure { get; set; }
        /// <summary>
        /// [workspaces] What the app keeps beside the world (its own screen layout), as a project package's settings.json:
        /// a JSON object the app reads and writes; null when there is none.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? Settings { get; set; }

        /// <summary>Atmosphere, wind, force fields, behaviours, scripts and plugins of the world (Sdk/WorldSdkSettings.cs).</summary>
        public RobotTwin.CoreSim.Sdk.WorldSdkSettings Sdk { get; set; } = new RobotTwin.CoreSim.Sdk.WorldSdkSettings();   // [sdk]

        /// <summary>[ikiz-golge] The real twin's settings as last used (the window opens with them; nothing connects by itself).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public WorldTwinSettings? Twin { get; set; }

        /// <summary>
        /// [cfd-sinir] The world's steady flow set-up: the box, its cell, the fluid, the faces and regions
        /// (Analysis/Cfd/WorldCfd.cs; <see cref="RobotTwin.CoreSim.Analysis.Cfd.WorldCfd.Run"/> solves it); null when none.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public RobotTwin.CoreSim.Analysis.Cfd.WorldCfd? Cfd { get; set; }

        [JsonIgnore]
        public List<WorldDesign> Designs { get; set; } = new List<WorldDesign>();

        /// <summary>[d16-9] When the world was first saved (its manifest's); null until then.</summary>
        [JsonIgnore]
        public DateTime? Created { get; set; }

        /// <summary>[l1-l2] Robots placed here from their projects' Montajs, linked to them (Sandbox/WorldRobots.cs); null when none.</summary>
        public List<WorldRobot>? Robots { get; set; }

        /// <summary>Custom parts used by the world's components (and by embedded designs).</summary>
        public List<CustomPart> Parts { get; set; } = new List<CustomPart>();

        /// <summary>[parca-al-api] Takes along the parts standing here that came from files, as the library has them now.</summary>
        public void CarryParts(PartLibrary library)
        {
            library.Carry(Parts, Objects.Where(o => o.Kind == WorldObjectKind.Component).Select(o => (o.PresetId, o.PartId)));
            foreach (var design in Designs) design.Package.CarryParts(library);   // [parca-yolculugu] a board's own were left behind
        }

        [JsonIgnore]
        public byte[]? Preview { get; set; }

        /// <summary>Sculpted ground with painted surface layers (saved as terrain.bin, kept out of the JSON and its undo snapshots).</summary>
        [JsonIgnore]
        public TerrainMap? Terrain { get; set; } // [terrain]

        /// <summary>
        /// [calisma-klasoru] The folder the files it names are looked for in and held to (an API session's workspace); null: its
        /// paths as they are. Not saved; a copy for a run has it too.
        /// </summary>
        [JsonIgnore]
        public string? Workspace { get; set; }

        /// <summary>[zemin-kosunun] Whose the ground is while the world runs (<see cref="WorldPhysics.HoldGround"/>); one for this document and the copies a run is built from.</summary>
        internal HeldGround Ground { get; } = new HeldGround();

        internal sealed class HeldGround
        {
            public TerrainRun? Running;
        }

        /// <summary>
        /// [active] The world as a run sees it: switched-off objects (Unity's inactive GameObjects) and what is mounted
        /// on them are not there, nor their cables, joints, mates and couplings. The objects are the same instances, so
        /// what the run writes on them shows in the editor. The world itself when nothing is switched off.
        /// </summary>
        public WorldDocument WithoutInactive()
        {
            var off = Objects.Where(o => !WorldBuilding.IsActive(o)).Select(o => o.Id).ToList();
            if (off.Count == 0) return this;
            var run = RunCopy();
            WorldFragment.RemoveFrom(run, off);
            return run;
        }

        /// <summary>A copy whose lists are its own (the objects are the same instances); never exploded.</summary>
        private WorldDocument RunCopy()
        {
            var run = (WorldDocument)MemberwiseClone();
            run.Objects = new List<WorldObject>(Objects);
            run.Cables = new List<WorldCable>(Cables);
            run.Joints = new List<WorldJoint>(Joints);
            run.Couplings = Couplings == null ? null : new List<WorldCoupling>(Couplings);
            run.Mates = Mates == null ? null : new List<WorldMate>(Mates);
            run.Ropes = Ropes == null ? null : new List<WorldRope>(Ropes);   // [dr-ip-makara]
            run.Loads = Loads == null ? null : new List<TimedLoad>(Loads);   // [yuk-cizelgesi]
            run.Designs = new List<WorldDesign>(Designs);
            run.Explode = null;   // a run is never exploded (and the steps' lists stay the editor's)
            return run;
        }

        /// <summary>
        /// [active] [empty] The world a run builds from (physics, circuit, sensors alike): without switched-off objects
        /// (<see cref="WithoutInactive"/>) and without empty objects, whose children are mounted on what the empty is
        /// mounted on (through any chain of empties; the ground when it is fixed to the ground), or stand free when the
        /// empty stands free. A joint that moves (a hinge onto an empty) keeps its kind, anchor and axis.
        /// </summary>
        public WorldDocument ForRun()
        {
            var run = WithoutInactive();
            var empties = new HashSet<string>(run.Objects.Where(o => o.Kind == WorldObjectKind.Empty).Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            if (empties.Count == 0) return run;
            if (ReferenceEquals(run, this)) run = RunCopy();

            // what an empty hangs on: (true, id or null for the ground) or (false, _) when it stands free
            (bool Held, string? On) Carrier(string empty)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string? at = empty;
                while (at != null && empties.Contains(at) && seen.Add(at))
                {
                    var up = run.Joints.FirstOrDefault(j => string.Equals(j.ObjectA, at, StringComparison.OrdinalIgnoreCase));
                    if (up == null) return (false, null);
                    if (up.ObjectB == null) return (true, null);
                    at = up.ObjectB;
                }

                return at != null && !empties.Contains(at) ? (true, at) : (false, null);
            }

            var joints = new List<WorldJoint>();
            foreach (var j in run.Joints)
            {
                if (empties.Contains(j.ObjectA)) continue;   // an empty's own mounting goes with it
                if (j.ObjectB != null && empties.Contains(j.ObjectB))
                {
                    var (held, on) = Carrier(j.ObjectB);
                    if (!held) continue;   // the empty stands free: so does what hangs on it
                    var moved = j.Clone();
                    moved.ObjectB = on;
                    joints.Add(moved);
                    continue;
                }

                joints.Add(j);
            }

            run.Joints = joints;
            // [isik] an empty that carries a light stays (a copy, fixed where it stands, nothing mounted on it): the light's
            // place for the sensors. A light that is to move with a part goes on the part itself.
            var lights = run.Objects.Where(o => empties.Contains(o.Id) && RobotTwin.CoreSim.Sandbox.Sensing.WorldLights.IsSceneLight(o)).Select(o => o.Clone()).ToList();
            run.Objects.RemoveAll(o => empties.Contains(o.Id));
            foreach (var l in lights)
            {
                l.IsStatic = true;
                run.Objects.Add(l);
            }
            run.Cables.RemoveAll(c => empties.Contains(c.A.ObjectId) || empties.Contains(c.B.ObjectId));
            run.PruneCouplings();
            WorldMates.Prune(run);
            return run;
        }

        public WorldObject? Find(string? id) =>
            id == null ? null : Objects.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));

        public WorldDesign? FindDesign(string? id) =>
            id == null ? null : Designs.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>Next free short id with a prefix ("O" -> "O7").</summary>
        public string NextId(string prefix) => _adding != null ? _adding.Id(prefix) : prefix + (HighestId(prefix) + 1).ToString(CultureInfo.InvariantCulture);

        /// <summary>The highest number an id with this prefix has; 0 when there is none.</summary>
        internal int HighestId(string prefix)
        {
            int max = 0;
            foreach (var o in Objects) max = Math.Max(max, FreeNames.NumberOf(o.Id, prefix));
            foreach (var c in Cables) max = Math.Max(max, FreeNames.NumberOf(c.Id, prefix));
            foreach (var j in Joints) max = Math.Max(max, FreeNames.NumberOf(j.Id, prefix));
            foreach (var d in Designs) max = Math.Max(max, FreeNames.NumberOf(d.Id, prefix));
            if (Ropes != null) foreach (var r in Ropes) max = Math.Max(max, FreeNames.NumberOf(r.Id, prefix));   // [ip-cizim] a second rope got the first one's id
            if (Loads != null) foreach (var l in Loads) max = Math.Max(max, FreeNames.NumberOf(l.Id, prefix));
            return max;
        }

        private AddingNames? _adding;

        /// <summary>[ad-hiz] Until it is disposed the names and ids in use are read once and kept: for a stretch that only adds. Null inside another one.</summary>
        internal AddingNames? BeginAdding() => _adding != null ? null : _adding = new AddingNames(this);

        internal void EndAdding() => _adding = null;

        /// <summary>A display name not used yet ("Servo" -> "Servo 2").</summary>
        public string UniqueName(string baseName)
        {
            return _adding != null ? _adding.Name(baseName) : FreeNames.First(baseName, " ", null, Objects, o => o.Name);
        }

        // ------------------------------------------------------------------ editing helpers

        /// <summary>Adds a design (copy of a project) and returns it; the same design can be placed several times.</summary>
        public WorldDesign AddDesign(ProjectPackage package, string? sourcePath = null)
        {
            var copy = ProjectPackage.FromBytes(package.ToBytes());
            copy.Montaj = null;   // [assembly] a board inside a world does not carry its project's Montaj
            var d = new WorldDesign
            {
                Id = NextId("D"),
                Name = string.IsNullOrWhiteSpace(copy.Schematic.Title) ? "Kart" : copy.Schematic.Title,
                SourcePath = sourcePath,
                Package = copy
            };
            Designs.Add(d);
            return d;
        }

        /// <summary>[varyant-her-yerde] The circuit on a board object: its design as the chosen alternative has it (null: no such design).</summary>
        internal Schematic? CircuitOf(WorldObject o) => FindDesign(o.DesignId)?.Package.Schematic is { } drawn ? Variants.Active(drawn) : null;

        public WorldObject AddBoard(WorldDesign design, WorldPose pose)
        {
            var o = new WorldObject { Id = NextId("O"), Name = UniqueName(design.Name), Kind = WorldObjectKind.Board, DesignId = design.Id, Pose = pose, Material = "FR4" };
            Objects.Add(o);
            return o;
        }

        public WorldObject AddComponent(PartLibrary library, string presetOrPartId, WorldPose pose)
        {
            var preset = library.FindPreset(presetOrPartId);
            var def = preset != null ? library.Get(preset.PartId) : library.Get(presetOrPartId);
            var o = new WorldObject
            {
                Id = NextId("O"),
                Name = UniqueName(NewNames.Of(preset?.Name ?? def.Name)),
                Kind = WorldObjectKind.Component,
                PartId = def.Id,
                PresetId = preset?.Id,
                Pose = pose,
                Material = "ABS"
            };
            Objects.Add(o);
            return o;
        }

        public WorldObject AddBody(string shape, double sx, double sy, double sz, WorldPose pose, string material = "PLA")
        {
            string name = shape switch
            {
                "plate" => "Plaka",
                "cylinder" => "Silindir",
                "wheel" => "Tekerlek",
                "sphere" => "Küre",
                _ => "Kutu"
            };
            var o = new WorldObject
            {
                Id = NextId("O"), Name = UniqueName(NewNames.Of(name)), Kind = WorldObjectKind.Body, Shape = shape,
                SizeX = sx, SizeY = sy, SizeZ = sz, Pose = pose, Material = shape == "wheel" ? "KAUÇUK" : material
            };
            Objects.Add(o);
            return o;
        }

        public WorldObject AddModel(MeshModel mesh, string name, WorldPose pose, string material = "PLA")
        {
            var o = new WorldObject
            {
                Id = NextId("O"), Name = UniqueName(Path.GetFileNameWithoutExtension(name)), Kind = WorldObjectKind.Model,
                Mesh = mesh.ToEmbedded(), MeshName = name, Pose = pose, Material = material
            };
            Objects.Add(o);
            return o;
        }

        public WorldCable Connect(CableEnd a, CableEnd b, double awg = 24, string? color = null)
        {
            var c = new WorldCable { Id = NextId("C"), A = a, B = b, Awg = awg, Color = color ?? "#E5484D" };
            c.Name = a + " → " + b;
            Cables.Add(c);
            return c;
        }

        /// <summary>
        /// Everything mounted on an object through joints, recursively (an arm on a servo
        /// horn, a second servo on that arm …). Joint direction: <see cref="WorldJoint.ObjectA"/>
        /// is mounted on <see cref="WorldJoint.ObjectB"/>.
        /// </summary>
        public List<WorldObject> MountedOn(string objectId)
        {
            var result = new List<WorldObject>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { objectId };
            var queue = new Queue<string>();
            queue.Enqueue(objectId);
            while (queue.Count > 0)
            {
                string parent = queue.Dequeue();
                foreach (var j in Joints)
                {
                    if (!string.Equals(j.ObjectB, parent, StringComparison.OrdinalIgnoreCase) || !seen.Add(j.ObjectA)) continue;
                    var child = Find(j.ObjectA);
                    if (child == null) continue;
                    result.Add(child);
                    queue.Enqueue(child.Id);
                }
            }

            return result;
        }

        /// <summary>Moves an object and everything mounted on it by a world offset (m).</summary>
        public void MoveAssembly(WorldObject root, double dx, double dy, double dz)
        {
            foreach (var o in new[] { root }.Concat(MountedOn(root.Id)))
            {
                o.Pose.X += dx;
                o.Pose.Y += dy;
                o.Pose.Z += dz;
            }

            foreach (var j in Joints.Where(j => j.ObjectA == root.Id || MountedOn(root.Id).Any(m => m.Id == j.ObjectA)))
            {
                // without an anchor of its own the joint sits at its child's place, which moved: moved, it would become one
                // left behind at the offset, and a ball caster would turn about a point beside it
                if (j.Anchor is { } an) j.Anchor = an + new Vec3(dx, dy, dz);
            }
        }

        /// <summary>Turns an object and everything mounted on it about the vertical axis through the object (degrees).</summary>
        public void RotateAssembly(WorldObject root, double yawDegrees) =>
            RotateAssembly(root, Quat.FromAxisAngle(Vec3.UnitZ, yawDegrees * Math.PI / 180), root.Pose.Position);

        /// <summary>
        /// [gizmo] Turns an object and everything mounted on it by a rotation about a world point (the move / rotate
        /// gizmo's pivot or centre): their places, their orientations, and the anchors and axes of the joints among them
        /// (kept in world coordinates), so a turned robot keeps its hinges where they are on it.
        /// </summary>
        public void RotateAssembly(WorldObject root, Quat rotation, Vec3 pivot)
        {
            var parts = new[] { root }.Concat(MountedOn(root.Id)).ToList();
            var ids = new HashSet<string>(parts.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var o in parts)
            {
                var at = pivot + rotation.Rotate(o.Pose.Position - pivot);
                o.Pose.X = at.X;
                o.Pose.Y = at.Y;
                o.Pose.Z = at.Z;
                var (roll, pitch, yaw) = (rotation * o.Pose.Orientation).Normalized().ToEuler();
                o.Pose.Roll = Degrees(roll);
                o.Pose.Pitch = Degrees(pitch);
                o.Pose.Yaw = (Degrees(yaw) + 360) % 360;
            }

            foreach (var j in Joints.Where(j => ids.Contains(j.ObjectA)))
            {
                if (j.Anchor is { } an) j.Anchor = pivot + rotation.Rotate(an - pivot);
                var ax = rotation.Rotate(new Vec3(j.AxisX, j.AxisY, j.AxisZ));
                j.AxisX = ax.X;
                j.AxisY = ax.Y;
                j.AxisZ = ax.Z;
            }

            static double Degrees(double radians)
            {
                double d = radians * 180 / Math.PI;
                return Math.Abs(d - Math.Round(d)) < 1e-7 ? Math.Round(d) : d;   // a quarter turn stays 90, not 89.9999999
            }
        }

        /// <summary>[b40-davranis-izlesin] Gives an object another name; what names it by its name goes on doing so.</summary>
        public void Rename(WorldObject o, string name)
        {
            string was = o.Name;
            WorldBelongings.Renamed(this, o, was, name);
            o.Name = name;
        }

        /// <summary>Removes an object together with its cables and joints.</summary>
        public void Remove(WorldObject o) => Remove(new[] { o });

        /// <summary>Removes objects together with their cables and joints, what is put on them and what points at them.</summary>
        public void Remove(IReadOnlyCollection<WorldObject> objects)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in objects) names[o.Id] = o.Name;
            TakeOut(objects);
            WorldBelongings.Renumber(this, new Dictionary<string, string>(), names.ContainsKey, id => names.TryGetValue(id, out var name) ? name : null);
        }

        /// <summary>The objects out with their cables, joints, mates and ropes; what else names them is left for the caller.</summary>
        internal void TakeOut(IReadOnlyCollection<WorldObject> objects)
        {
            var gone = new HashSet<string>(objects.Select(o => o.Id), StringComparer.OrdinalIgnoreCase);
            var these = new HashSet<WorldObject>(objects);
            Objects.RemoveAll(these.Contains);
            bool Gone(string? id) => id != null && gone.Contains(id);
            Cables.RemoveAll(c => Gone(c.A.ObjectId) || Gone(c.B.ObjectId));
            Joints.RemoveAll(j => Gone(j.ObjectA) || Gone(j.ObjectB));
            PruneCouplings();
            if (Ropes != null)
            {
                // [dr-ip-makara] a rope tied to it goes; one round it is laid without it
                Ropes.RemoveAll(r => Gone(r.A.ObjectId) || Gone(r.B.ObjectId));
                foreach (var r in Ropes) r.Wraps.RemoveAll(w => Gone(w.ObjectId));
                if (Ropes.Count == 0) Ropes = null;
            }

            WorldMates.Prune(this);
            ToleranceLoop.Prune(this);
            var designs = new HashSet<string>(objects.Select(o => o.DesignId).OfType<string>());
            if (designs.Count == 0) return;
            foreach (var o in Objects)
                if (o.DesignId != null) designs.Remove(o.DesignId);
            Designs.RemoveAll(d => designs.Contains(d.Id));
        }

        // ------------------------------------------------------------------ file format

        private sealed class DesignIndex
        {
            public string Id { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public string? SourcePath { get; set; }
        }

        /// <summary>[assembly] The world as .rwworld bytes (a project keeps its Montaj this way).</summary>
        public byte[] ToBytes()
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true)) WriteTo(zip);
            return ms.ToArray();
        }

        public static WorldDocument FromBytes(byte[] data)
        {
            using var ms = new MemoryStream(data, writable: false);
            using var zip = PackedEntry.Open(ms);
            return ReadFrom(zip);
        }

        public void Save(string path) => RobotWinFormats.SaveAtomically(path, WriteTo);

        private void WriteTo(ZipArchive zip)
        {
            // [d16-9] made once: every save wrote a new creation time, so git showed a change in a world saved unchanged
            Created ??= DateTime.UtcNow;
            var info = new Manifest { Format = Format, FormatVersion = FormatVersion, Title = Title, Description = Description, Created = Created.Value };
            info.Summary["objects"] = Objects.Count.ToString(CultureInfo.InvariantCulture);
            info.Summary["boards"] = Objects.Count(o => o.Kind == WorldObjectKind.Board).ToString(CultureInfo.InvariantCulture);
            info.Summary["cables"] = Cables.Count.ToString(CultureInfo.InvariantCulture);
            {
                RobotWinFormats.WriteText(zip, "manifest.json", JsonSerializer.Serialize(info, RobotWinFormats.Json));
                RobotWinFormats.WriteText(zip, "world.json", JsonSerializer.Serialize(this, RobotWinFormats.Json));
                var index = Designs.Select(d => new DesignIndex { Id = d.Id, Name = d.Name, SourcePath = d.SourcePath }).ToList();
                RobotWinFormats.WriteText(zip, "designs/index.json", JsonSerializer.Serialize(index, RobotWinFormats.Json));
                foreach (var d in Designs) RobotWinFormats.WriteBytes(zip, "designs/" + d.Id + ProjectPackage.Extension, d.Package.ToBytes());
                if (Preview != null) RobotWinFormats.WriteBytes(zip, "preview.png", Preview);
                if (Terrain != null) RobotWinFormats.WriteBytes(zip, "terrain.bin", Terrain.ToBytes()); // [terrain]
            }
        }

        public static WorldDocument Load(string path)
        {
            using var zip = PackedEntry.Open(path);
            return ReadFrom(zip);
        }

        private static WorldDocument ReadFrom(ZipArchive zip)
        {
            var manifest = RobotWinFormats.ReadManifest(zip, Format, FormatVersion);
            var world = JsonSerializer.Deserialize<WorldDocument>(
                RobotWinFormats.ReadText(zip, "world.json") ?? throw new InvalidDataException("Dünya dosyasında world.json yok."), RobotWinFormats.Json)
                ?? throw new InvalidDataException("world.json okunamadı.");
            var index = RobotWinFormats.ReadText(zip, "designs/index.json");
            if (index != null)
            {
                foreach (var d in JsonSerializer.Deserialize<List<DesignIndex>>(index, RobotWinFormats.Json) ?? new List<DesignIndex>())
                {
                    var bytes = RobotWinFormats.ReadBytes(zip, "designs/" + d.Id + ProjectPackage.Extension);
                    if (bytes == null) continue;
                    world.Designs.Add(new WorldDesign { Id = d.Id, Name = d.Name, SourcePath = d.SourcePath, Package = ProjectPackage.FromBytes(bytes) });
                }
            }

            world.Preview = RobotWinFormats.ReadBytes(zip, "preview.png");
            world.Created = manifest.Created;
            if (RobotWinFormats.ReadBytes(zip, "terrain.bin") is { } terrain) world.Terrain = TerrainMap.FromBytes(terrain); // [terrain]
            WorldBelongings.DropOrphans(world);
            WorldMates.NamedAsHeld(world);   // [eksen-yuz]
            return world;
        }

        /// <summary>Deep copy (used for undo snapshots), with what the JSON leaves out: <see cref="Rehydrate"/>.</summary>
        public WorldDocument Clone() => Rehydrate(JsonSerializer.Serialize(this, RobotWinFormats.Json));

        /// <summary>
        /// [terrain] This world's JSON (<paramref name="json"/>, perhaps changed since: an experiment's factors) read back with
        /// what the JSON leaves out of it: the terrain (a copy), the embedded designs, the preview. Every copy for a run, a
        /// render, an edit or an experiment's runs is made so: read from the JSON alone a world lost its ground (0.14.1's
        /// world.edit saved the world without terrain.bin and its designs, and undo did not bring them back).
        /// </summary>
        public WorldDocument Rehydrate(string json)
        {
            var copy = FromJson(json);
            copy.Designs = Designs.Select(d => new WorldDesign { Id = d.Id, Name = d.Name, SourcePath = d.SourcePath, Package = d.Package }).ToList();
            copy.Preview = Preview;
            copy.Created = Created;
            copy.Terrain = Terrain?.Clone(); // [terrain]
            copy.Workspace = Workspace;
            return copy;
        }

        public string ToJson() => JsonSerializer.Serialize(this, RobotWinFormats.Json);

        /// <summary>
        /// [undo] Takes every saved property of <paramref name="other"/> (an undo step read back from its JSON), found by
        /// reflection so a property added later comes back too: mates, couplings, the exploded view, the HMI, the SDK,
        /// layers, the room light and the rest (a hand-kept list had left them out, K1 of the 0.8.0 review). The boards'
        /// designs, whose circuits and code the JSON leaves out, come from <paramref name="designs"/>: the step's own
        /// objects, so a board deleted and brought back keeps its circuit and its code.
        /// </summary>
        public void RestoreFrom(WorldDocument other, IReadOnlyList<WorldDesign>? designs = null)
        {
            foreach (var p in typeof(WorldDocument).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0) continue;
                if (p.GetCustomAttributes(typeof(JsonIgnoreAttribute), true) is { Length: > 0 } ignore
                    && ((JsonIgnoreAttribute)ignore[0]).Condition == JsonIgnoreCondition.Always) continue;   // not in the JSON: kept as it is
                p.SetValue(this, p.GetValue(other));
            }

            if (designs != null)
            {
                var kept = new Dictionary<string, WorldDesign>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in designs) kept[d.Id] = d;
                Designs = designs.ToList();
                foreach (var d in other.Designs)
                    if (!kept.ContainsKey(d.Id)) Designs.Add(d);
            }
        }

        /// <summary>[undo] An undo step: the document's JSON and its boards' designs (their circuits and code are not in the JSON).</summary>
        public sealed class Snapshot
        {
            public Snapshot(WorldDocument world)
            {
                _json = new PackedText(world.ToJson());
                Designs = world.Designs.ToList();
            }

            private readonly PackedText _json;   // [gecmis-bellek]

            public string Json => _json.Text;

            /// <summary>What the step's document takes in memory (bytes).</summary>
            public long Bytes => _json.Bytes;

            public IReadOnlyList<WorldDesign> Designs { get; }

            public void RestoreInto(WorldDocument world) => world.RestoreFrom(FromJson(Json), Designs);
        }

        /// <summary>Objects, cables, joints and environment from <see cref="ToJson"/> (designs are not part of the JSON).</summary>
        public static WorldDocument FromJson(string json) =>
            JsonSerializer.Deserialize<WorldDocument>(json, RobotWinFormats.Json) ?? throw new InvalidDataException("Dünya verisi okunamadı.");

        private static JsonSerializerOptions? _strict;

        /// <summary>
        /// [api-errors] A world read strictly: a field a world does not have ("Objects" for "objects", say) or a value of
        /// the wrong kind is a <see cref="JsonException"/> that names it, never a quietly empty world (H6 of the 0.8.0 review).
        /// </summary>
        public static WorldDocument FromJsonStrict(string json)
        {
            _strict ??= new JsonSerializerOptions(RobotWinFormats.Json) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
            return JsonSerializer.Deserialize<WorldDocument>(json, _strict) ?? throw new InvalidDataException("A world must be a JSON object.");
        }
    }

    /// <summary>[d15-8] A camera view kept with the world: the point it looks at (m), how far back, its turn and tilt (rad).</summary>
    public sealed class WorldCameraView
    {
        public string Name { get; set; } = "";

        public double[] Target { get; set; } = new double[3];

        public double Distance { get; set; } = 1;

        public double Yaw { get; set; }

        public double Pitch { get; set; }

        /// <summary>[render-kamera] The object the camera follows (its offset kept), or null for a fixed view.</summary>
        public string? Follow { get; set; }

        /// <summary>[render-kamera] A following camera's place from its object (m, world axes).</summary>
        public double[]? Offset { get; set; }

        /// <summary>[kamera-takip] The camera turns about the vertical with the object it follows.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Turn { get; set; }

        /// <summary>[kamera-takip] Which way the object faced when the view was kept (rad): it turns by the difference.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double TurnYaw { get; set; }

        /// <summary>[kamera-takip] The camera's place from its object, turned with it when it turns.</summary>
        public Vec3 OffsetFor(Quat turned)
        {
            var from = Offset is { Length: 3 } o ? new Vec3(o[0], o[1], o[2])
                : new Vec3(-Math.Cos(Pitch) * Math.Cos(Yaw), -Math.Cos(Pitch) * Math.Sin(Yaw), Math.Sin(Pitch)) * Distance;
            return Turn ? Quat.FromYaw(YawOf(turned) - TurnYaw).Rotate(from) : from;
        }

        /// <summary>[kamera-takip] How far an orientation is turned about the vertical (rad), its tilt left out.</summary>
        public static double YawOf(Quat turned) => 2 * Math.Atan2(turned.Z, turned.W);

        /// <summary>[render-kamera] The lens's angle across (degrees), or null for the picture's own.</summary>
        public double? FovDeg { get; set; }

        /// <summary>[render-kamera] "orthographic", or null for a perspective camera.</summary>
        public string? Projection { get; set; }

        /// <summary>[render-kamera] An orthographic camera's picture height (m).</summary>
        public double? OrthoHeight { get; set; }
    }
}
