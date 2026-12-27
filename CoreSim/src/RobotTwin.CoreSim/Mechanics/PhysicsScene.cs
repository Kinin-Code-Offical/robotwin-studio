using System;
using System.Collections.Generic;
using System.Linq;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Mechanics
{
    public enum JointKind
    {
        /// <summary>Welds the bodies together.</summary>
        Fixed,

        /// <summary>Revolute joint: one rotational degree of freedom about the axis.</summary>
        Hinge,

        /// <summary>Prismatic joint: one translational degree of freedom along the axis.</summary>
        Slider,

        /// <summary>Spherical joint: anchors coincide, rotation is free.</summary>
        Ball,

        /// <summary>
        /// [d6] Unity's configurable joint (PhysX's D6): each of the six axes of the joint frame locked, limited or free, with
        /// position drives (Mechanics/PhysicsScene.Configurable.cs). A character joint is one with the slides locked.
        /// </summary>
        Configurable
    }

    public enum JointDrive
    {
        None,

        /// <summary>Spring–damper toward <see cref="SceneJoint.TargetAngle"/> (PD position control).</summary>
        Position,

        /// <summary>Toward <see cref="SceneJoint.TargetSpeed"/>: rigid (Damping = 0) or a damper with gain Damping (DC-motor-like).</summary>
        Velocity
    }

    public enum PhysicsEventKind
    {
        Impact,
        BodyBroken,
        JointBroken,
        Detached,

        /// <summary>[trigger] A part came into a trigger zone (information, nothing broke).</summary>
        TriggerEnter,

        /// <summary>[trigger] A part left a trigger zone.</summary>
        TriggerExit,

        /// <summary>[flex] A flexible body's stress passed its material's yield: past it, it stays bent.</summary>
        Yielded,

        /// <summary>[shared] A change of state worth knowing (a liquid starts to boil): information, nothing hit or broke.</summary>
        Information
    }

    public sealed class PhysicsEvent
    {
        public PhysicsEvent(double time, string source, PhysicsEventKind kind, string code, string message, string english, double value, bool severe)
        {
            Time = time;
            Source = source;
            Kind = kind;
            Code = code;
            Message = message;
            English = english;
            Value = value;
            Severe = severe;
        }

        public double Time { get; }
        public string Source { get; }
        public PhysicsEventKind Kind { get; }

        /// <summary>[api-olaylar] The event's permanent code (<see cref="EventCodes"/>).</summary>
        public string Code { get; }

        /// <summary>The message in Turkish (the app translates it with its language pack).</summary>
        public string Message { get; }

        /// <summary>[api-olaylar] The message in English, its numbers in the invariant culture.</summary>
        public string English { get; }

        /// <summary>Force (N) or torque (N·m) that caused the event.</summary>
        public double Value { get; }

        /// <summary>[h-temas-kuvvet] The event's measured quantities by name (an impact's peak force, duration, impulse …), or null.</summary>
        public IReadOnlyDictionary<string, double>? Data { get; init; }

        public bool Severe { get; }
        public override string ToString() => $"{Time:F3} {Source}: {Message}";
    }

    /// <summary>Result of <see cref="PhysicsScene.Raycast"/>.</summary>
    public struct SceneRayHit
    {
        public double Distance;
        public Vec3 Point;
        public Vec3 Normal;

        /// <summary>The body hit, or null for the ground.</summary>
        public SceneBody? Body;

        public string Material;
    }

    /// <summary>
    /// A rigid body of a <see cref="PhysicsScene"/>: its origin is the centre of mass, the
    /// collision <see cref="RigidBody.Shape"/> and the mass properties are in that frame.
    /// </summary>
    public sealed partial class SceneBody : RigidBody
    {
        public SceneBody(string id = "body")
        {
            Id = id;
            LinearDrag = 0;
            AngularDrag = 0;
        }

        public string Id { get; set; }

        /// <summary>[d20-9] The share of light it lets through (0 opaque … 1 clear); NaN: its material's (see <see cref="Optics"/>).</summary>
        public double Transmittance { get; set; } = double.NaN;

        /// <summary>[d11-7] The share of light it sends back as a mirror does (0: a matt surface, the default; a mirror 0.9).</summary>
        public double Reflectance { get; set; }

        /// <summary>
        /// [d20-1] The whole body's mass when this is one piece of it (a flexible body's): its impacts are judged against the whole
        /// body's weight, as the corner of a sheet hitting the floor is no blow of a hundred times the corner's; 0: its own.
        /// </summary>
        public double WholeMass { get; set; }

        /// <summary>[layers] The collision layer (0 … 31); <see cref="PhysicsScene.LayerMasks"/> says which it meets.</summary>
        public int CollisionLayer { get; set; }

        /// <summary>Centre of mass in the source model's frame (meshes); world = Position + R·(p − ModelOffset).</summary>
        public Vec3 ModelOffset { get; set; }

        /// <summary>
        /// [acik-kabuk] Its collision shape is the convex hull of a model that is an open surface (not watertight): a solid the part
        /// does not have, which fills the part's own hollow. Bodies meet it as that hull; a wire meets the surface itself
        /// (<see cref="WireShape"/>).
        /// </summary>
        public bool HullOfOpenModel => _openMesh != null;

        private MeshModel? _openMesh;
        private Vec3 _openCentre;
        private long _openKey;
        private CollisionShape? _openSurface;

        internal void OpenModel(MeshModel mesh, Vec3 centreOfMass, long key) => (_openMesh, _openCentre, _openKey, _openSurface) = (mesh, centreOfMass, key, null);

        /// <summary>
        /// [acik-kabuk] What a wire meets of this body: the model's own surface (its triangles, from either side) where the collision
        /// shape is only the hull of an open model, else the collision shape. The hull of a car's side panel, of its wheel arches, of
        /// its lamps closes the hollow the wiring lies in: a wire laid there was inside ten such hulls at once, pushed by all of them
        /// at every step and never at rest. Made when a wire first asks, once for each model.
        /// </summary>
        internal CollisionShape? WireShape
        {
            get
            {
                if (_openMesh == null) return EffectiveShape;
                if (_openSurface != null) return _openSurface;
                lock (OpenSurfaces)
                {
                    if (!OpenSurfaces.TryGetValue(_openKey, out var made))
                    {
                        if (OpenSurfaces.Count > 256) OpenSurfaces.Clear();
                        OpenSurfaces[_openKey] = made = CollisionShape.Surface(_openMesh.Transformed(Quat.Identity, _openCentre * -1.0));
                    }

                    return _openSurface = made;
                }
            }
        }

        private static readonly Dictionary<long, CollisionShape> OpenSurfaces = new Dictionary<long, CollisionShape>();

        /// <summary>Contact force (N) above which the body fractures (raises an incident, sets <see cref="Broken"/>).</summary>
        public double BreakImpactForce { get; set; } = double.PositiveInfinity;

        public bool Broken { get; internal set; }

        /// <summary>Surface speed of a static body (a conveyor belt): contacts feel it through friction.</summary>
        public Vec3 SurfaceVelocity { get; set; }   // [arm]

        /// <summary>[hareketli-yuz] Whether it moves at all: a part held in the world does not, one moved by hand (<see cref="Body3D.IsKinematic"/>) does.</summary>
        public bool Goes => !IsStatic || IsKinematic;

        /// <summary>[hareketli-yuz] How fast its face goes at a point (m/s): what lies on it, flows or blows along it is dragged by that. A belt's face runs though the belt stands.</summary>
        public Vec3 FaceVelocity(Vec3 at) => Goes ? PointVelocity(at) : SurfaceVelocity;

        /// <summary>
        /// [rigidbody] Unity's centre of mass set by hand: the body's origin (its centre of mass) moves by
        /// <paramref name="d"/> (body frame) while its solid, contact points and model stay where they are in the world. The
        /// inertia about the new centre is kept (set it by hand too when the hidden mass changes it).
        /// </summary>
        public void ShiftCentreOfMass(Vec3 d)
        {
            if (d.LengthSquared < 1e-24) return;
            Shape = Shape?.Translated(-d);
            if (Pieces != null)
                for (int i = 0; i < Pieces.Length; i++)
                    Pieces[i] = Pieces[i].Translated(-d);
            for (int i = 0; i < ContactPoints.Count; i++) ContactPoints[i] -= d;
            for (int i = 0; i < CasterPoints.Count; i++) CasterPoints[i] -= d;
            ModelOffset += d;
            Position += Orientation.Rotate(d);
        }

        /// <summary>Places the source model's origin at <paramref name="modelOrigin"/> with the given orientation.</summary>
        public void PlaceModel(Vec3 modelOrigin, Quat orientation)
        {
            Orientation = orientation;
            Position = modelOrigin + orientation.Rotate(ModelOffset);
        }

        public Vec3 ModelToWorld(Vec3 modelPoint) => Position + Orientation.Rotate(modelPoint - ModelOffset);

        public double KineticEnergy
        {
            get
            {
                if (IsStatic) return 0;
                var frame = Orientation * PrincipalAxes;
                var w = frame.InverseRotate(AngularVelocity);
                return 0.5 * Mass * Velocity.LengthSquared + 0.5 * w.Dot(Inertia.Mul(w));
            }
        }

        public Vec3 LinearMomentum => IsStatic ? Vec3.Zero : Velocity * Mass;

        /// <summary>Angular momentum about the body's own centre of mass (world frame).</summary>
        public Vec3 SpinMomentum
        {
            get
            {
                var frame = Orientation * PrincipalAxes;
                return frame.Rotate(Inertia.Mul(frame.InverseRotate(AngularVelocity)));
            }
        }

        // ------------------------------------------------------------------ factories

        private static SceneBody Make(string id, MassProperties mp, CollisionShape shape, string material, Vec3 position)
        {
            var b = new SceneBody(id) { Shape = shape, Material = Materials.Canonical(material), Position = position };
            b.SetMassProperties(mp);
            return b;
        }

        public static SceneBody Box(string id, Vec3 size, double mass, Vec3 position = default, string material = Materials.Default) =>
            Make(id, MassProperties.Box(mass, size), CollisionShape.Box(size), material, position);

        public static SceneBody Sphere(string id, double radius, double mass, Vec3 position = default, string material = Materials.Default)
        {
            var b = Make(id, MassProperties.Sphere(mass, radius), CollisionShape.Sphere(radius), material, position);
            b.DragArea = new Vec3(1, 1, 1) * (0.47 * Math.PI * radius * radius);
            b.DragRound = 3;   // [suda-surukleme] the same from every side, however it is turned
            return b;
        }

        /// <summary>Solid cylinder along the body z axis (rotate it for a wheel).</summary>
        public static SceneBody Cylinder(string id, double radius, double height, double mass, Vec3 position = default, string material = Materials.Default) =>
            Make(id, MassProperties.Cylinder(mass, radius, height), CollisionShape.Cylinder(radius, height), material, position);

        /// <summary>
        /// Dynamic body from a model: exact mass properties (closed mesh) from density or a weighed
        /// mass, collision from the convex hull. Placed with its model origin at
        /// <paramref name="modelOrigin"/>.
        /// </summary>
        public static SceneBody FromMesh(string id, MeshModel mesh, double? densityKgPerM3 = null, double? massKg = null, string material = Materials.Default,
            Vec3 modelOrigin = default, int maxHullVertices = 32, bool concave = false,
            double tolerance = ConvexDecomposition.DefaultTolerance, int maxPieces = ConvexDecomposition.DefaultMaxPieces, bool box = false)
        {
            string mat = Materials.Canonical(material);
            var mp = massKg is double m && m > 0
                ? MassProperties.FromMeshWithMass(mesh, m)
                : MassProperties.FromMesh(mesh, densityKgPerM3 ?? Materials.Get(mat).Density);
            var com = mp.CenterOfMass;
            // [gpu-toplu-deney] the hulls follow from the mesh alone (its centre of mass is the same for any uniform density or
            // mass): built once and shared by every body of the same mesh, run after run of an experiment (immutable shapes)
            long key = ConvexDecomposition.KeyOf(mesh);
            if (box) (maxHullVertices, concave) = (-8, false);   // [carpisma-sekli] its bounding box, kept under a key of its own
            (CollisionShape Hull, CollisionShape[]? Pieces) shapes;
            lock (HullCacheLock)
            {
                if (!HullCache.TryGetValue((key, maxHullVertices, concave, tolerance, maxPieces), out shapes)) shapes = default;
            }

            if (shapes.Hull == null)
            {
                var pts = new List<Vec3>(mesh.Vertices.Count);
                if (box)
                {
                    // the box of its own axes round all its corners: eight points, as a hull about its centre of mass
                    Vec3 lo = new Vec3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity), hi = lo * -1.0;
                    foreach (var v in mesh.Vertices)
                    {
                        lo = new Vec3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z));
                        hi = new Vec3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z));
                    }

                    for (int c = 0; c < 8; c++) pts.Add(new Vec3((c & 1) == 0 ? lo.X : hi.X, (c & 2) == 0 ? lo.Y : hi.Y, (c & 4) == 0 ? lo.Z : hi.Z) - com);
                }
                else
                    foreach (var v in mesh.Vertices) pts.Add(v - com);

                shapes.Hull = CollisionShape.ConvexHull(pts, Math.Max(8, maxHullVertices));
                if (concave)
                {
                    // a hollow part (tray, cup, tube, bracket) collides as the union of convex pieces, not as its filled hull
                    var pieces = ConvexDecomposition.Decompose(mesh, tolerance, maxPieces);   // [dr-evolvent] its precision the part's own
                    // [dr-evolvent] each piece with all its corners (up to 128): a tooth's involute flanks kept as drawn
                    if (pieces.Count > 1) shapes.Pieces = CollisionShape.WithShared(pieces.Select(p => CollisionShape.ConvexHull(p.Select(v => v - com).ToList(), Math.Max(maxHullVertices, Math.Min(p.Count, 128)))).ToArray());   // [ince-dilim] and which of their faces are only cuts
                }

                lock (HullCacheLock)
                {
                    if (HullCache.Count > 256) HullCache.Clear();
                    HullCache[(key, maxHullVertices, concave, tolerance, maxPieces)] = shapes;
                }
            }

            var b = Make(id, mp, shapes.Hull, mat, modelOrigin + com);
            b.ModelOffset = com;
            if (shapes.Pieces != null) b.Pieces = (CollisionShape[])shapes.Pieces.Clone();
            if (!box && shapes.Pieces == null && !mp.IsClosed) b.OpenModel(mesh, com, key);   // [acik-kabuk]
            return b;
        }

        private static readonly Dictionary<(long Mesh, int MaxVertices, bool Concave, double Tolerance, int MaxPieces), (CollisionShape Hull, CollisionShape[]? Pieces)> HullCache =
            new Dictionary<(long, int, bool, double, int), (CollisionShape, CollisionShape[]?)>();

        private static readonly object HullCacheLock = new object();

        /// <summary>Static box; <paramref name="center"/> is the box centre.</summary>
        public static SceneBody StaticBox(string id, Vec3 size, Vec3 center, Quat orientation, string material = "wood")
        {
            var b = new SceneBody(id) { IsStatic = true, Shape = CollisionShape.Box(size), Material = Materials.Canonical(material), Position = center, Orientation = orientation };
            b.Shape.MarkFloorFaces(center, orientation);
            return b;
        }

        /// <summary>Static convex solid from world-space points (ramps, imported convex parts).</summary>
        public static SceneBody StaticHull(string id, IReadOnlyList<Vec3> worldPoints, string material = "wood")
        {
            var c = Vec3.Zero;
            foreach (var p in worldPoints) c += p;
            c /= Math.Max(1, worldPoints.Count);
            var local = new List<Vec3>(worldPoints.Count);
            foreach (var p in worldPoints) local.Add(p - c);
            var b = new SceneBody(id) { IsStatic = true, Shape = CollisionShape.ConvexHull(local, 64), Material = Materials.Canonical(material), Position = c };
            b.Shape.MarkFloorFaces(c, Quat.Identity);
            return b;
        }

        /// <summary>Static arbitrary (concave) mesh given in world coordinates, collided through its BVH.</summary>
        public static SceneBody StaticMesh(string id, MeshModel worldMesh, string material = "wood") =>
            new SceneBody(id) { IsStatic = true, Shape = CollisionShape.TriangleMesh(worldMesh), Material = Materials.Canonical(material) };
    }

    /// <summary>
    /// Joint between body A and body B (B = null: the world). Internally the parent is A and
    /// the child B; with no B the world is the parent and A the child, so <see cref="Angle"/>
    /// always measures the moving part relative to what it hangs on.
    /// </summary>
    public sealed partial class SceneJoint
    {
        internal int ParentSlot = -1, ChildSlot = -1;
        internal SceneBody? ParentBody;
        internal SceneBody ChildBody;
        internal Vec3 AnchorP, AnchorC; // parent frame (or world), child frame
        internal Vec3 AxisP, AxisC;
        internal Quat Rest;             // qP⁻¹·qC at creation
        internal double PrevWrapped;
        internal double DriveAsked = double.NaN, DriveGainWas;   // [surucu-degisti] the damper drive's target and gain when its row was last made
        internal double AngleAt = double.NaN;   // [cok-tur] the scene's time when its angle was last read (NaN: never)
        internal readonly double[] Impulse = new double[26];   // [d6] the configurable joint's rows past slot 11
        internal Vec3 PointImpulse;
        /// <summary>[mentese-surtunme-adim] Of <see cref="PointImpulse"/>, what the hinge's axis rows put in to keep the point where it is.</summary>
        internal Vec3 PointCoupled;
        internal double ForceFilter, TorqueFilter, StepDriveImpulse, SubDrive;
        internal Vec3 StepForceImpulse, StepTorqueImpulse, SubForce, SubTorque;
        internal Vec3 RotorForce, RotorTorque;   // [ai-katman] the substep's impulses of a fast rotor carried round with its frame (Mechanics/PhysicsScene.Rotors.cs)

        public SceneJoint(string id, JointKind kind, SceneBody a, SceneBody? b, Vec3 worldAnchor, Vec3 worldAxis)
        {
            Id = id;
            Kind = kind;
            A = a;
            B = b;
            ParentBody = b != null ? a : null;
            ChildBody = b ?? a;
            var axis = worldAxis.Length > 1e-12 ? worldAxis.Normalized() : Vec3.UnitZ;
            var qP = ParentBody?.Orientation ?? Quat.Identity;
            var xP = ParentBody?.Position ?? Vec3.Zero;
            AnchorP = qP.InverseRotate(worldAnchor - xP);
            AnchorC = ChildBody.Orientation.InverseRotate(worldAnchor - ChildBody.Position);
            AxisP = qP.InverseRotate(axis);
            AxisC = ChildBody.Orientation.InverseRotate(axis);
            Rest = qP.Conjugate * ChildBody.Orientation;
            InitFrame(axis, axis.AnyPerpendicular());   // [d6] the joint frame: X the axis, Y a secondary axis
        }

        public string Id { get; set; }
        public JointKind Kind { get; }
        public SceneBody A { get; private set; }
        public SceneBody? B { get; private set; }

        /// <summary>Anchor on A in A's frame.</summary>
        public Vec3 LocalAnchorA => B != null ? AnchorP : AnchorC;

        /// <summary>Anchor on B in B's frame (world point when B is null).</summary>
        public Vec3 LocalAnchorB => B != null ? AnchorC : AnchorP;

        public Vec3 LocalAxisA => B != null ? AxisP : AxisC;
        public bool Enabled { get; set; } = true;
        public bool CollideConnected { get; set; }

        /// <summary>
        /// [weld] A rigid, unbreakable bond (glue, solder, a part cut from one piece): with a fixed kind and no break
        /// force, the two bodies are solved as one rigid body (see PhysicsScene.Welds.cs) instead of through a soft constraint.
        /// </summary>
        public bool Weld { get; set; }

        /// <summary>
        /// [flex] The anchors are held together without the soft step's give (full mass, no impulse feedback): the material
        /// of a flexible body between its pieces, whose shear stiffness is millions of N/m. Soft, a chain of light pieces
        /// opened by micrometres at every joint under its shear, and a 20-piece steel ruler sagged 2.4 times what it should.
        /// </summary>
        public bool HardPoint { get; set; }

        /// <summary>[doner-top] It carries a rotor faster than the soft step's give can follow: held without it (Mechanics/PhysicsScene.Rotors.cs).</summary>
        internal bool Whirls;

        /// <summary>
        /// Lower/upper limit of the angle (rad) or position (m); null = free. [machines] It is an end stop that does not give, whatever
        /// pushes: as a spring on the mass that turns, a 200 mm hydraulic cylinder's 100 bar pressed its rod 6.4 mm past its stroke, and a
        /// gear motor its 5 g wheel 12.6° past its stop.
        /// </summary>
        public double? Lower { get; set; }

        public double? Upper { get; set; }

        /// <summary>
        /// [lastik-dayama] What its end stops are made of, when they give: their stiffness (N·m/rad; a slider's N/m) and damping (N·m·s/rad; N·s/m).
        /// 0 (the default): stops that do not give. A rubber buffer, a suction cup's folds shut on each other: the joint goes past its
        /// limit by its load over the stiffness.
        /// </summary>
        public double StopStiffness { get; set; }

        public double StopDamping { get; set; }

        /// <summary>Hinge angle (rad, continuous over turns) of the child relative to the parent.</summary>
        public double Angle { get; internal set; }

        /// <summary>Slider position along the axis (m); same value as <see cref="Angle"/> for a slider.</summary>
        public double Position => Angle;

        /// <summary>Relative angular (rad/s) or linear (m/s) speed along the axis.</summary>
        public double Speed { get; internal set; }

        /// <summary>External torque (N·m; force in N for a slider) applied along the axis: +to the child, −to the parent.</summary>
        public double MotorTorque { get; set; }

        /// <summary>[birlikte-sekme] What <see cref="MotorTorque"/> pushed the child with over the last step (N·m, or N for a slider; world): along the axis as it was each time it did.</summary>
        public Vec3 MotorPush { get; internal set; }

        internal Vec3 StepMotorImpulse;

        /// <summary>[bag-yuku] Its reaction was found this step as a weld's, with whatever its couplings give in it.</summary>
        internal bool Totalled;

        /// <summary>Alias of <see cref="MotorTorque"/> for sliders.</summary>
        public double MotorForce
        {
            get => MotorTorque;
            set => MotorTorque = value;
        }

        public JointDrive Drive { get; set; }
        public double TargetAngle { get; set; }

        public double TargetPosition
        {
            get => TargetAngle;
            set => TargetAngle = value;
        }

        public double TargetSpeed { get; set; }

        /// <summary>Position gain Kp (N·m/rad or N/m).</summary>
        public double Stiffness { get; set; }

        /// <summary>Velocity gain Kd (N·m·s/rad or N·s/m).</summary>
        public double Damping { get; set; }

        public double MaxTorque { get; set; } = double.PositiveInfinity;

        /// <summary>
        /// [rotor-satir] An inertia that turns with the joint, behind its velocity drive (kg·m²; kg along a slider): a motor's
        /// rotor as its gears show it at the shaft. It has no place among the bodies and carries no spin round with them; it
        /// only makes the joint slower to speed up and to stop. Left alone it would be at <see cref="TargetSpeed"/> when the
        /// step ends; what the joint moves takes its share of that, the two end the step at one speed, and
        /// <see cref="DriveTorque"/> is what passed from it to the joint.
        /// </summary>
        public double DriveInertia { get; set; }

        /// <summary>
        /// [rotor-satir] Where that inertia runs now (rad/s, m/s): the joint's own speed once the solve has brought the two
        /// together. Where the solver's passes have not (a heavy rotor behind a light wheel that something stops) it keeps
        /// what it has not yet given and gives it in the steps that follow: none of its momentum is lost.
        /// </summary>
        public double DriveRun { get; set; }

        internal double DriveGain;   // [rotor-satir] that inertia's own gain of speed over this step (rad/s², m/s²)
        internal double DriveSoft;   // a soft drive's push per speed (N·m·s/rad, N·s/m): a damper's gain, an inertia's over the step

        /// <summary>A velocity drive that holds its speed whatever it takes, up to its most: neither a damper toward a speed nor an inertia.</summary>
        internal bool RigidDrive => Drive == JointDrive.Velocity && Damping == 0 && DriveInertia <= 0;

        /// <summary>Coulomb friction torque (force) in the joint.</summary>
        public double Friction { get; set; }

        /// <summary>[disli-verim] The friction is a gearbox's in the parent (<see cref="PhysicsScene.GearFriction"/>): its heat stays there.</summary>
        internal bool FrictionInParent;

        /// <summary>[d20-17] The friction (N·m) of a shaft grown into its bush (Sandbox/WorldPhysics.Expansion.cs).</summary>
        internal double FitFriction;

        /// <summary>[couple] Friction of a gear mesh or a screw's thread this joint drives, from the load it carries (Mechanics/PhysicsScene.Couplings.cs).</summary>
        internal double MeshFriction;

        /// <summary>
        /// [spring] A spring in the joint itself, besides any drive: a torsion spring on a hinge, a coil spring along a slider
        /// (N·m/rad or N/m), pulling toward <see cref="SpringRest"/>. Solved implicitly, so a stiff one stays stable.
        /// </summary>
        public double SpringStiffness { get; set; }

        /// <summary>[spring] Where the spring is relaxed (rad or m).</summary>
        public double SpringRest { get; set; }

        /// <summary>[spring] A damper along the joint (N·m·s/rad or N·s/m): a shock absorber, a gas strut, a door closer.</summary>
        public double SpringDamping { get; set; }

        /// <summary>[spring] Torque (force) the spring and damper put on the child along the axis in the last substep.</summary>
        public double SpringTorque { get; internal set; }

        /// <summary>
        /// [bearing] Friction that grows with the load the joint carries: per newton, μ × bore / 2 (m) for a hinge's bearing,
        /// μ for a slider's (across the rail). 0 = none; <see cref="Friction"/> stays the load-free part (seals, grease).
        /// </summary>
        public double LoadFriction { get; set; }

        /// <summary>[bearing] The bearing's friction torque (force) from the last substep's load.</summary>
        public double BearingFriction { get; internal set; }

        /// <summary>Torque/force the built-in drive delivered, averaged over the last step.</summary>
        public double DriveTorque { get; internal set; }

        /// <summary>Constraint force on the child at the anchor (world, N), averaged over the last step.</summary>
        public Vec3 ReactionForce { get; internal set; }

        /// <summary>Constraint torque on the child (world, N·m), averaged over the last step.</summary>
        public Vec3 ReactionTorque { get; internal set; }

        /// <summary>|reaction force| filtered over ~1 ms (what a strain gauge would read).</summary>
        public double ReactionLoad => ForceFilter;

        public double BreakForce { get; set; } = double.PositiveInfinity;
        public double BreakTorque { get; set; } = double.PositiveInfinity;
        public bool Broken { get; internal set; }

        /// <summary>World anchor on the child.</summary>
        public Vec3 WorldAnchor => ChildBody.ToWorld(AnchorC);

        public Vec3 WorldAxis => ParentBody != null ? ParentBody.Orientation.Rotate(AxisP) : AxisP;
    }

    /// <summary>
    /// General rigid multi-body world: bodies with shapes and materials, joints with limits,
    /// drives and breakage, ground (flat or terrain, material regions), ray-cast tyres and
    /// propellers on any body, air drag and wind. Each <see cref="Step"/> runs fixed substeps of
    /// at most <see cref="MaxSubstep"/>: symplectic (semi-implicit) Euler with an implicit
    /// gyroscopic term, then a soft-step sequential-impulse solve (Catto's "soft step":
    /// soft position correction, relax pass, restitution, warm starting) of contacts with
    /// Coulomb cone friction (static/kinetic), rolling resistance and joints. Deterministic.
    /// </summary>
    public sealed partial class PhysicsScene // [phys] partial: sleeping, CCD, torsional friction, grip in PhysicsScene.Phys.cs
    {
        private struct BodyState
        {
            public Vec3 V, W, X, DX, DTheta;

            /// <summary>[phys] The velocity at the start of the substep, before its forces: whether a contact sticks or slides.</summary>
            public Vec3 V0, W0;
            public double InvMass;
            public Mat3 InvI;
        }

        private struct Contact
        {
            /// <summary>Bodies in contact (accounting, reports); SA / SB are the solver bodies (a welded group's representative).</summary>
            public int A, B, SA, SB;
            public Vec3 RA, RB, N, T1, T2;
            public Vec3 In;   // [yuz-surtunme] from its point to where its friction acts (0: at the point)
            public Vec3 Runs;   // [yuvarlanan-para] how far along its rim a tilted disc's lowest place gets by the middle of the substep
            public double Nearer;   // and that as a share of the way to the middle of its face's load
            public double Left;   // [kalan-aralik] how far apart they are at its point after the positions
            public double Sep, MassN, MassT1, MassT2, MassR1, MassR2;
            public double MassG;   // [levha-yuk] the mass its spring is of (0: MassN); [dayali-kol] on a chain's part, what it feels with the chain's axes free
            public double Pn, Pt1, Pt2, Pr1, Pr2, MaxPn;
            public double Carried;   // [sikisan-parca] what of its push has been there for a while (<see cref="CarriedWithin"/>)
            public double Struck, StruckAt;   // [sikisan-enerji] what of the push it starts with was a blow, and that one's speed (m/s)
            public double Borne;   // [agir-yuk] how long (s) its face has carried a load far over the weight of what it holds
            public double Began;   // [agir-yuk] how deep it was as it came to be: two parts put a little into each other
            public int Film;   // [f-sikisma-filmi] its patch's squeeze film, from 1 (on the patch's first contact)
            public double Mu, E, Crr, RollR, Stiff, Vn0;
            public double Drag;   // [rulo-cekisi] above 0: on a wheel's free roller, what that takes to turn (along T2, of the load); T1 is along the roller
            public bool Firm;      // [esnek-temas] of a flexible body's piece: as stiff as the substep bears
            public double SpinK;   // [hertz-leke] its patch: SpinK·∛Pn
            public bool Far;       // [temas-payi] looked for as far ahead as each of its two goes: it holds them on their way in this substep, and no more
            public bool Ahead;     // [degmeden-sekme] its bodies have not met in this substep
            public bool Gentle;    // [ic-ice] its two are built into each other, or held together that way by their joints: they part by its spring alone
            public double VnMet;   // [acisal-momentum] the approach its bounce is of: at the point it has after the positions
            public double Wet;   // [f-islak-surtunme] its friction's wet share of the dry
            public Vec3 Dv0, Dw0;   // [contact-heat] the contact point's relative velocity and spin as the solve starts
            public bool Rolling;
            public long Key;
            public double Ps, MassS, SpinR; // [phys] torsional (spin) friction
            public double Creep;   // [teker-kivrim] how fast a rolling tread turns on the spot for each N·m·s that resists it (Mechanics/PhysicsScene.TreadCreep.cs)

            /// <summary>
            /// [phys] A tread's friction contact: the normal loads of contacts [TreadFirst, TreadFirst + TreadCount) are
            /// added to its own for the friction limit (they carry no friction themselves). 0 for an ordinary contact.
            /// </summary>
            public int TreadFirst, TreadCount;

            /// <summary>
            /// [silindir-sirasi] The cylinder whose tread or rim this is comes second of the two. Its axle was taken from the first, whatever that was: a wheel on a loose plate went
            /// 76 mm aside or 21, as the plate or the wheel had been added first, and what ran over a pulley that stands still always had its own for the pulley's.
            /// </summary>
            public bool RoundB;
        }

        private struct WarmImpulse
        {
            public double Pn;
            public Vec3 Pt, Pr;
            public double Ps; // [phys]
            public double H;   // [adim-degisimi] the substep they were pushed in
            public double Began, Borne;   // [agir-yuk] the contact's
            public double Carried;   // [sikisan-parca]
            public double Struck, StruckAt;   // [sikisan-enerji] what of Pn was no load but a blow, and its speed
            public int A, B;   // [kirbac-geri] whose contact it is

            /// <summary>The same forces' impulses in a substep of another length.</summary>
            public WarmImpulse In(double h) => H == h || !(H > 0) ? this : new WarmImpulse { Pn = Pn * (h / H), Pt = Pt * (h / H), Pr = Pr * (h / H), Ps = Ps * (h / H), H = h, Began = Began, Borne = Borne, Carried = Carried * (h / H), Struck = Struck * (h / H), StruckAt = StruckAt, A = A, B = B };
        }

        private enum RowType : byte
        {
            Equality,
            Limit,
            Motor,
            Spring
        }

        private struct Row
        {
            public int P, C, Joint, Slot;
            public Vec3 LP, AP, LC, AC;
            public double Mass, Err, Target, Lo, Hi, Gamma, BiasCoef;
            public RowType Type;
            public bool Angular;

            /// <summary>[doner-top] A fast rotor's hinge: held without the soft step's give.</summary>
            public bool Firm;

            /// <summary>Point block (index + 1) this hinge-axis row is solved together with, and the coupling.</summary>
            public int PointPlus1;

            public Vec3 U;

            /// <summary>[lab-mekanizma] How the substep's forces part its bodies along it, and the impulse of this row that holds them (with the joint's others).</summary>
            public double Pushed, Holds;

            /// <summary>
            /// [solver] For the substep: the impulse accumulated on the row (its joint's, loaded by the warm start and written
            /// back after the relaxation passes), and the angular velocity a unit impulse gives each body (InvI · AP, InvI · AC).
            /// </summary>
            public double Acc;

            public Vec3 IAP, IAC;

            /// <summary>[birlikte-sekme] What it pushed before its direction turned with the bodies, over the same push along where it points since.</summary>
            public Vec3 Before;
        }

        private struct PointRow
        {
            public int P, C, Joint;
            public Vec3 RP, RC, Err;
            public Vec3 Pushed;       // [lab-mekanizma] how the substep's forces part its two anchors (m/s)
            public Vec3 Holds;        // and the impulse of this point that holds them (with the joint's rows)
            public Vec3 OwnP, OwnC;   // [eklem-momentum] each body's arm to its own anchor (RP, RC end halfway between the two)
            public Mat3 Mass;
        }

        internal const int RoleGap = 0, RolePerp0 = 3, RolePerp1 = 4, RoleAng0 = 5, RoleAng1 = 6, RoleAng2 = 7, RoleLower = 8, RoleUpper = 9, RoleDrive = 10, RoleFriction = 2, RoleSpring = 11;

        private BodyState[] _state = new BodyState[16];
        private Contact[] _contacts = new Contact[64];
        private bool[] _touched = Array.Empty<bool>();   // [d20-1] the bodies a contact pushed at the last substep
        private int _contactCount;
        private Row[] _rows = new Row[32];
        private int _rowCount;
        private PointRow[] _points = new PointRow[16];
        private int _pointCount;
        private Dictionary<long, WarmImpulse> _warm = new Dictionary<long, WarmImpulse>();
        private Dictionary<long, WarmImpulse> _warmNext = new Dictionary<long, WarmImpulse>();
        private readonly HashSet<long> _noCollide = new HashSet<long>();
        private int[] _order = new int[16];
        private double[] _minX = new double[16];
        private bool[] _still = new bool[16];   // [perf] static or asleep this substep, by slot (the sweep's inner test)
        private int[] _nextMoving = new int[17];   // [perf] by position in the sweep: the next body there on that moves (or m)
        private Vec3[] _lo = new Vec3[16], _hi = new Vec3[16];
        private CollisionShape?[] _shapes = new CollisionShape?[16];
        private readonly List<PhysicsEvent> _events = new List<PhysicsEvent>();
        private readonly Dictionary<RigidBody, double> _lastImpactReport = new Dictionary<RigidBody, double>();
        private readonly List<int> _nearby = new List<int>();
        private double _h;
        private double _clock = 1;   // [phys] this step's GravityClock

        public Vec3 Gravity { get; set; } = new Vec3(0, 0, -9.81);

        /// <summary>
        /// [phys] How much faster than under the Earth's gravity a scene moves under its own: √(g / 10.3 m/s²), 1 up to 5 %
        /// over 1 g. A scene at k·g goes through the same motion as at 1 g on a clock √k times faster (a fall, a swing, a
        /// slide take 1/√k of the time), so the solver runs it on that clock: its substeps √k times shorter, its contacts'
        /// and joints' stiffness √k times higher. Their give under the weight (g/ω²) then stays what it is at 1 g: at
        /// 100 g a hinge opened 0.44 mm where it opens 4.4 µm at 1 g, and five stacked cubes fell through each other.
        /// </summary>
        public double GravityClock => Gravity.Length is double g && g > 10.3 && double.IsFinite(g) ? Math.Sqrt(g / 10.3) : 1;

        /// <summary>Air density (kg/m³): 1.225 sea level, ~0.02 Mars, 0 Moon.</summary>
        public double AirDensity { get; set; } = 1.225;

        /// <summary>Mean wind (m/s, world).</summary>
        public Vec3 Wind { get; set; }

        /// <summary>RMS amplitude of deterministic gusts (m/s).</summary>
        public double GustIntensity { get; set; }

        public bool GroundEnabled { get; set; } = true;

        /// <summary>Ground surface; null = the plane z = 0.</summary>
        public Terrain? Terrain { get; set; }

        public string GroundMaterial
        {
            get => _groundMaterial;
            set
            {
                _groundMaterial = Materials.Canonical(value);
                _groundIndex = Materials.IndexOf(_groundMaterial);
            }
        }

        /// <summary>
        /// When set, every non-caster contact with the ground uses this single friction
        /// coefficient (legacy arenas with one "grip" number) instead of the material table.
        /// </summary>
        public double? GroundFriction { get; set; }

        public List<SurfaceRegion> Regions { get; } = new List<SurfaceRegion>();
        public List<SceneBody> Bodies { get; } = new List<SceneBody>();
        public List<SceneJoint> Joints { get; } = new List<SceneJoint>();
        public List<Wheel> Wheels { get; } = new List<Wheel>();
        public List<Propeller> Propellers { get; } = new List<Propeller>();

        public double MaxSubstep { get; set; } = 5e-4;
        public int Iterations { get; set; } = 4;
        public int RelaxIterations { get; set; } = 2;

        /// <summary>
        /// Penetration allowed without push-out (m). [phys] None by default: a contact is a stiff, heavily damped spring
        /// from the first micrometre, so a tilted interface pushes back on its pressed side. With a dead band of 0.5 mm
        /// every interface of a stack could lean by up to 0.5 mm across its width with nothing pushing it back, and a
        /// twenty-block stack leaned 18 mm or swayed for good.
        /// </summary>
        public double LinearSlop { get; set; }

        /// <summary>Contact stiffness of the soft step (clamped to <see cref="MostOfRate"/> of the substep rate).</summary>
        public double ContactHertz { get; set; } = 480;

        /// <summary>
        /// The most a contact's or a joint's spring may be, of the substeps' own rate: a quarter. The stiffer it is, the more passes a stack takes to be
        /// solved, and at half of it one of five blocks in substeps of a millisecond swayed for good at 0.1 mm/s. [sakin-adim] Half where substeps
        /// grow as things quieten: a contact is then the same spring in half a millisecond and in one, where three boxes on each other sank by 26 µm as the substep changed.
        /// </summary>
        private double MostOfRate => LongerWhileQuiet ? 0.5 : 0.25;

        public double ContactDampingRatio { get; set; } = 10;

        public double JointHertz { get; set; } = 240;
        public double JointDampingRatio { get; set; } = 2;
        public double MaxPushout { get; set; } = 1.0;

        /// <summary>
        /// [ayrik-mentese] The fastest a joint brings its two parts back together (m/s) and turns them back in line (rad/s). Put a metre apart they were pulled at 300 m/s on arms of
        /// half a metre that were none of theirs, spun up to 2000 rad/s, and one pair in twenty came to no number at all.
        /// </summary>
        private const double MaxPull = 5, MaxTurnBack = 50;

        private const double PullLift = 1000;   // m/s²: a hundred times the weight

        private double _mostApart, _mostAskew;   // what a substep's rows take of a gap at that (m, rad)

        /// <summary>Approach speeds below this do not bounce (m/s).</summary>
        public double RestitutionThreshold { get; set; } = 0.1;

        /// <summary>
        /// The Stribeck speed (m/s): friction falls from static to kinetic as the surfaces slide past each other,
        /// μ = μk + (μs − μk)·e^(−(v/v_s)²) (velocity weakening, as measured on dry contacts; Armstrong-Hélouvry 1994): whole
        /// static friction at rest, nearly kinetic by twice this.
        /// </summary>
        public double StickVelocity { get; set; } = 0.005;

        /// <summary>
        /// [phys] How far a tyre's tread gives under load (m): tread points of a cylinder within this depth of its lowest
        /// one share the contact patch, so a level wheel's grip sits in the middle of its tread and a cambered one's moves
        /// to its lower edge. Rubber on robot wheels gives a few tenths of a millimetre.
        /// </summary>
        public double TreadDeflection { get; set; } = 3e-4;

        /// <summary>Impacts whose peak is above this many times a body's weight are reported as events ([darbe-yuku] a plastic box's peak is 2.2 times the mean it was given by: 15 of those).</summary>
        public double ImpactReportG { get; set; } = 33;

        public double Time { get; private set; }
        public int ContactCount => _contactCount;

        /// <summary>Largest contact force (N) in the last step, any body.</summary>
        public double PeakContactForce { get; private set; }

        public IReadOnlyList<PhysicsEvent> PendingEvents => _events;

        public IReadOnlyList<PhysicsEvent> DrainEvents()
        {
            var copy = _events.ToArray();
            _events.Clear();
            return copy;
        }

        internal void Report(PhysicsEvent e)
        {
            _events.Add(e);
            if (!_holdsEvents) Reported?.Invoke(e);
        }

        private int _eventsFrom;   // [kirbac-geri] how many there were as the step began
        private bool _holdsEvents;   // while it may still be taken back they are told no one

        private void TellEvents()
        {
            _holdsEvents = false;
            if (Reported == null) return;
            for (int i = _eventsFrom; i < _events.Count; i++) Reported(_events[i]);
        }

        /// <summary>[yuk-tetik] Told each event as it happens, whoever takes the list afterwards.</summary>
        internal Action<PhysicsEvent>? Reported { get; set; }

        /// <summary>Extra body pairs that never collide (parts of one assembly modelled with approximate shapes).</summary>
        public BodyPairList NoCollide { get; } = new BodyPairList();

        /// <summary>The pairs that never meet, those of one body's pieces (<see cref="SceneBody.PieceOf"/>) with them.</summary>
        internal IEnumerable<(SceneBody A, SceneBody B)> KeptApart()
        {
            foreach (var pair in NoCollide) yield return pair;
            foreach (var pieces in Bodies.Where(b => b.PieceOf != 0).GroupBy(b => b.PieceOf))
            {
                var all = pieces.ToList();
                for (int i = 0; i < all.Count; i++)
                    for (int j = i + 1; j < all.Count; j++) yield return (all[i], all[j]);
            }
        }

        /// <summary>[layers] Unity's layer collision matrix: bit b of layer a's mask is set when its bodies meet layer b's (all set by default).</summary>
        public uint[] LayerMasks { get; } = Enumerable.Repeat(uint.MaxValue, 32).ToArray();

        private bool LayersMeet(SceneBody a, SceneBody b) => ((LayerMasks[a.CollisionLayer & 31] >> (b.CollisionLayer & 31)) & 1u) != 0;

        public SceneBody AddBody(SceneBody body)
        {
            // [ad-hiz] one that was never given to a scene is not in this one, unless the list itself was added to: a world of
            // thousands of bodies was looked through for each it was given
            if ((body.BeenInScene || Bodies.Count != _given) && Bodies.Contains(body)) return body;
            if (Bodies.Count == _given) _given++;
            Bodies.Add(body);
            body.BeenInScene = true;
            return body;
        }

        private int _given;   // how many bodies the list holds while it is only changed here

        public bool RemoveBody(SceneBody body)
        {
            Joints.RemoveAll(j => j.A == body || j.B == body);
            Tethers.RemoveAll(t => t.A == body || t.B == body);   // [d20-8]
            foreach (var t in Tethers) t.Wraps.RemoveAll(w => w.Body == body);   // [tel-halka]
            Holds.RemoveAll(o => o.Body == body);   // [yuk-cizelgesi]
            Couplings.RemoveAll(c => !Joints.Contains(c.A) || !Joints.Contains(c.B));   // [couple] a gear whose shaft is gone
            bool asGiven = Bodies.Count == _given, removed = Bodies.Remove(body);
            if (asGiven && removed) _given--;
            return removed;
        }

        public SceneJoint AddJoint(SceneJoint joint)
        {
            if (!Joints.Contains(joint)) Joints.Add(joint);
            return joint;
        }

        /// <summary>Creates a joint at a world anchor/axis using the bodies' current poses as the rest pose.</summary>
        public SceneJoint AddJoint(JointKind kind, SceneBody a, SceneBody? b, Vec3 worldAnchor, Vec3 worldAxis, string? id = null) =>
            AddJoint(new SceneJoint(id ?? $"J{Joints.Count + 1}", kind, a, b, worldAnchor, worldAxis));

        public SceneBody? FindBody(string id)
        {
            foreach (var b in Bodies)
                if (b.Id == id)
                    return b;
            return null;
        }

        // ================================================================== environment

        public double GroundHeight(double x, double y) => Terrain?.Height(x, y) ?? 0.0;

        public Vec3 GroundNormal(double x, double y) => Terrain?.Normal(x, y) ?? Vec3.UnitZ;

        public string GroundMaterialAt(double x, double y)
        {
            for (int i = Regions.Count - 1; i >= 0; i--)
                if (Regions[i].Contains(x, y))
                    return Regions[i].Material;
            if (Terrain is TerrainSurface ts) return ts.MaterialAt(x, y); // [terrain] painted surface layer
            return GroundMaterial;
        }

        /// <summary>Contact properties of a body material against the ground at (x, y).</summary>
        public ContactProperties GroundProperties(string bodyMaterial, double x, double y, bool caster = false) =>
            GroundProperties(Materials.IndexOf(bodyMaterial), x, y, caster);

        private static readonly int SteelIndex = Materials.IndexOf("steel");
        private static readonly int WoodIndex = Materials.IndexOf("wood");
        private string _groundMaterial = "concrete";
        private int _groundIndex = Materials.IndexOf("concrete");

        internal ContactProperties GroundProperties(int bodyMaterial, double x, double y, bool caster = false)
        {
            bool inRegion = false;
            int floor = _groundIndex;
            for (int i = Regions.Count - 1; i >= 0; i--)
            {
                if (!Regions[i].Contains(x, y)) continue;
                floor = Regions[i].MaterialIndex;
                inRegion = true;
                break;
            }

            if (!inRegion && Terrain is TerrainSurface surface) return SoilContact(surface, bodyMaterial, x, y, caster); // [terrain] painted surface layers, soil shear

            if (caster)
            {
                if (GroundFriction.HasValue && !inRegion) return new ContactProperties(0.04, 0.04, 0.05, 0, 2e5);
                // A ball caster rolls in every direction; its resistance grows on soft floors.
                var steel = Materials.Pair(SteelIndex, floor);
                double mu = 0.03 + 2 * steel.RollingResistance;
                return new ContactProperties(mu, mu, 0.05, 0, steel.Stiffness);
            }

            if (_pairs.Count > 0 && _pairs.TryGetValue((bodyMaterial, floor), out var own)) return own;   // [zemin-cifti] the world's own pair, whatever the floor's grip
            if (GroundGrip is double grip && !inRegion) return GripScaled(bodyMaterial, floor, grip); // [phys] material pairs scaled to the floor's tyre grip

            if (GroundFriction.HasValue && !inRegion)
            {
                double mu = GroundFriction.Value;
                var p = Materials.Pair(bodyMaterial, WoodIndex);
                return new ContactProperties(mu, mu, 0.05, p.RollingResistance, p.Stiffness);
            }

            return PairOf(bodyMaterial, floor);
        }

        /// <summary>[d20-16] The density of the liquid round a point within a reach (m) (kg/m³), null where it is air (the world's <c>MediumAt</c>).</summary>
        public Func<Vec3, double, double?>? LiquidDensityAt { get; set; }

        /// <summary>[pervane-kavitasyon] How deep a point lies under a free water surface (m); null where that is not known.</summary>
        public Func<Vec3, double?>? LiquidDepthAt { get; set; }

        /// <summary>[d20-16] Gives the liquid at a point an impulse (N·s) over a radius (m): what a propeller's disc drives back.</summary>
        public Action<Vec3, double, Vec3>? PushLiquid { get; set; }

        /// <summary>Replaces <see cref="Wind"/>/<see cref="GustIntensity"/>: air velocity at a point and time (world environment model).</summary>
        public Func<Vec3, double, Vec3>? WindProvider { get; set; }   // [sdk] Sdk/WorldSdkRuntime.cs

        /// <summary>[yuk-ortam] A wind over the whole world beside its own (m/s): the timed ones of the step.</summary>
        public Vec3 WindAdded { get; set; }

        /// <summary>Wind at a point including deterministic gusts.</summary>
        public Vec3 WindAt(Vec3 p) => WindAt(p, Time);

        /// <summary>Wind at a point and any time (s): the same air model at another instant (e.g. replaying a recording).</summary>
        public Vec3 WindAt(Vec3 p, double time) => OwnWindAt(p, time) + WindAdded;

        private Vec3 OwnWindAt(Vec3 p, double time)
        {
            if (WindProvider != null) return WindProvider(p, time);   // [sdk]
            if (GustIntensity <= 0) return Wind;
            double t = time, k = GustIntensity;
            double phase = 0.7 * p.X + 0.4 * p.Y;
            double gx = Math.Sin(1.3 * t + phase) * 0.6 + Math.Sin(3.7 * t + 1.1 + phase) * 0.35 + Math.Sin(7.9 * t + 2.3) * 0.2;
            double gy = Math.Sin(1.1 * t + 0.5 + phase) * 0.6 + Math.Sin(4.3 * t + 2.0) * 0.35 + Math.Sin(8.7 * t + 0.3 + phase) * 0.2;
            double gz = Math.Sin(2.1 * t + 1.7) * 0.3 + Math.Sin(5.9 * t + 0.9 + phase) * 0.15;
            return Wind + new Vec3(gx, gy, gz) * (k / 0.75);
        }

        // ================================================================== stepping

        public void Step(double dt)
        {
            if (dt <= 0) return;
            _phaseMark = System.Diagnostics.Stopwatch.GetTimestamp();   // [profil] the step's phases (Mechanics/PhysicsScene.Phases.cs)
            if (Joints.Count > 0) NoteJointDrift();   // [d6-8] where the last step left the joints
            _clock = GravityClock;
            int n = Math.Max(1, (int)Math.Ceiling(dt * _clock / MaxSubstep - 1e-9));   // [phys] shorter under strong gravity
            bool adaptive = StepMode == StepMode.Adaptive;
            if (adaptive) n = AdaptiveCoarse(dt, n);   // [adaptif-adim] Mechanics/PhysicsScene.Adaptive.cs
            else n = QuietCount(dt, n);   // [sakin-adim] longer ones while nothing changes (Mechanics/PhysicsScene.Quiet.cs)
            n = CcdSubsteps(dt, n); // [phys] more substeps for fast thin bodies
            double h = dt / n;
            _h = h;
            _pairStep = dt;   // [cift-itis]
            _stepFrom = Time;   // [darbe-yuku]
            if (MultiRate && Joints.Count > 0) _stepContacts ??= new Dictionary<long, StepContact>();   // [kirbac-geri] so that the step can be taken back
            if (_again == null)   // [kirik-zaman] (the others' stay: Mechanics/PhysicsScene.Again.cs)
            {
                _stepContacts?.Clear();
                _stepBeside.Clear();
                _stepHeats.Clear();
                _stillHeats.Clear();
                _beganFrom.Clear();
                foreach (var set in _warmFrom)
                {
                    set.Clear();
                    _warmSpare.Push(set);
                }

                _warmFrom.Clear();
                _keepsWarm = _stepContacts != null;
                KeepChains();   // [zincir-bellek] Mechanics/PhysicsScene.ChainMemory.cs
            }

            if (!_mends) (_eventsFrom, _holdsEvents) = (_events.Count, true);   // [kirbac-geri]
            int count = Bodies.Count;
            EnsureBodyArrays(count);
            long apart = count;   // [carpismaz-onbellek] who stands where, and which joints keep their two parts apart
            bool moved = false;
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                moved |= b.Slot != i;   // (a body new to the scene or to its place; no key by who it is: a run restored from a checkpoint is the same run)
                b.Slot = i;
                BookMassChange(b);   // [enerji-momentum] what it gained or lost since the last step, at its velocity
                if (SitsOut(b)) continue;   // [kirik-zaman]
                b.ExternalForce = b.Force;
                b.ExternalTorque = b.Torque;
                b.Force = Vec3.Zero;
                b.Torque = Vec3.Zero;
                b.ForceTravel = Vec3.Zero;   // [cf-enerji-defteri]
                b.ForceTurn = Vec3.Zero;
                b.PeakContactForce = 0;
                b.RollerLoad = b.RollerPull = 0;
                b.StepContactImpulse = Vec3.Zero;
                b.PeakImpactForce = 0;
                b.PeakAcceleration = 0;
                b.StepFromVelocity = b.Velocity;   // [ai-katman]
                if (_stepContacts != null) KeepStepStart(b);   // [canli-kirilma] Mechanics/PhysicsScene.Parting.cs
            }

            if (_stepContacts != null && _again == null) KeepBooksFrom();   // [tasan-defter] Mechanics/PhysicsScene.WildLives.cs
            BeginCouplingLoads();   // [bag-yuku]
            foreach (var j in Joints)
            {
                j.ChildSlot = j.ChildBody.Slot;
                j.ParentSlot = j.ParentBody?.Slot ?? -1;
                apart = unchecked(apart * 1000003 + (KeepsApart(j, out int beside) ? PairKey(beside, j.ChildSlot) + 1 : 0));
                if (SitsOut(j)) continue;
                j.StepDriveImpulse = 0;
                // [rotor-satir] the inertia behind a drive is at the joint's speed as the step begins; what turns it would take it to the target
                j.DriveGain = j.DriveInertia > 0 && j.Drive == JointDrive.Velocity ? (j.TargetSpeed - j.DriveRun) / dt : 0;
                j.DriveSoft = j.Drive != JointDrive.Velocity ? 0 : j.DriveInertia > 0 ? j.DriveInertia / dt : Math.Abs(j.Damping);
                j.StepForceImpulse = Vec3.Zero;
                j.StepMotorImpulse = Vec3.Zero;
                j.StepTorqueImpulse = Vec3.Zero;
                if (_stepContacts == null) continue;
                j.KeepBooks();   // [darbe-defteri]
                j.KeepPushes();   // [kirbac-geri]
            }

            if (_stepContacts != null)
                foreach (var c in Couplings)
                {
                    if (SitsOut(c.A) && SitsOut(c.B)) continue;
                    c.KeepBooks();   // [bag-defteri]
                    c.KeepPushes();   // [kirbac-geri]
                }

            KeepTurns();   // [kirbac-geri] Mechanics/PhysicsScene.LateArcs.cs
            foreach (var t in Tethers)
            {
                if (SitsOut(t.A, t.B)) continue;   // [d20-8]
                if (_stepContacts != null) t.KeepPushes();   // [kirbac-geri]
                t.StepImpulse = 0;
                foreach (var w in t.Wraps) w.GivenA = w.GivenB = 0;
            }

            BeginHolds();   // [yuk-cizelgesi] Mechanics/PhysicsScene.Holds.cs
            if (moved || apart != _apartKey || NoCollide.Version != _apartVersion || !_apartKeyed) KeyApart(apart);

            PeakContactForce = 0;
            if (!_mends) BeginSleep(dt); // [phys]
            for (int i = 0; _again != null && i < count; i++) _asleep[i] |= SitsOut(Bodies[i]);   // [kirik-zaman]
            foreach (var b in Bodies)
                if (!(_mends && SitsOut(b))) ClearWeldAccumulators(b);
            if (_again == null) ChooseHeld(dt);   // [tutulan-eklem] joints at rest ride with their body (Mechanics/PhysicsScene.HeldJoints.cs)
            BuildWelds(count);   // [weld] welded parts move as one rigid body (Mechanics/PhysicsScene.Welds.cs)
            PhaseTimes.Other += Lap();
            FindThrown();   // [agir-yuk] Mechanics/PhysicsScene.HeavyLoads.cs
            if (MultiRate) LimitTurns(dt);   // [hizli-mekanizma] a fast closed linkage at its own finer substep (Mechanics/PhysicsScene.ChangePoints.cs)
            if (adaptive) AdaptiveBegin();   // [adaptif-adim]
            if (MultiRate && _again == null && TryMultiRateStep(dt, n, count)) { }   // [cok-oranli] the islands at their own rates (Mechanics/PhysicsScene.MultiRate.cs)
            else
            {
                if (MultiRate || adaptive)
                {
                    // one rate: every body at the finest substep any of them needs
                    n = _sameCount > 0 && _mends ? _sameCount : FinestSubsteps(dt, n);
                    h = dt / n;
                    _h = h;
                }

                if (LivesTwice) NoteLived(n);
                PhaseTimes.Substeps += Substeps(h, n);
            }

            if (_mends) return;
            StepLateArcs();   // [kirbac-geri] Mechanics/PhysicsScene.LateArcs.cs
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || JointAsleep(j)) continue; // [phys] sleeping joints keep their last loads
                j.DriveTorque = j.StepDriveImpulse / dt;
                j.ReactionForce = j.StepForceImpulse / dt;
                j.MotorPush = j.StepMotorImpulse / dt;
                j.ReactionTorque = j.StepTorqueImpulse / dt;
            }

            EndCouplingLoads(dt);   // [bag-yuku]

            // [lab-mekanizma] The joints' places as the step ends, with the bodies': taken only as the substep's rows were made, they
            // were a substep old (1.7° at 60 rad/s), and an encoder, a drive or the API read a shaft where it had been
            foreach (var j in Joints)
                if (j.Enabled && !j.Broken && j.Kind != JointKind.Fixed && j.ChildSlot >= 0 && !JointAsleep(j) && !SameWeldGroup(j.ParentSlot, j.ChildSlot)) TakeAngle(j);

            foreach (var t in Tethers)
            {
                // [d20-8] a sleeping wire keeps the pull it had
                int ta = TetherSlot(t.A), tb = TetherSlot(t.B);
                if (t.Enabled && ta >= -1 && tb >= -1 && TetherAsleep(t, ta, tb)) continue;
                t.Tension = t.StepImpulse / dt;
                foreach (var w in t.Wraps) (w.TensionA, w.TensionB) = (w.GivenA / dt, w.GivenB / dt);   // [bag-yuku] over the step, as the rope's own pull (they were its last substep's)
            }

            EndHolds(dt);   // [yuk-cizelgesi]
            NotePulls(dt);   // [bag-yuku]
            WeldReactions(dt);   // [weld] loads of the welds inside the groups, by inverse dynamics
            if (_again == null) ReleaseHeld();   // [tutulan-eklem] and the held joints whose load passed what holds them
            TakeCouplingsOutOfHeld();   // [bag-yuku]
            LockedDrives();   // [kilitli-surucu] a drive inside one rigid body still pushes (Mechanics/PhysicsScene.Welds.cs)

            EndQuiet();   // [sakin-adim]
            EndPairPushes();   // [cift-itis]
            EndThrown();   // [agir-yuk]
            foreach (var b in Bodies)
            {
                if (SitsOut(b))
                {
                    PeakContactForce = Math.Max(PeakContactForce, b.PeakContactForce);
                    continue;
                }

                b.ExternalForce = Vec3.Zero;
                b.ExternalTorque = Vec3.Zero;
                if (!b.IsStatic)
                {
                    // Net contact force averaged over the step (what an accelerometer would feel).
                    double f = b.StepContactImpulse.Length / dt;
                    if (f > b.PeakContactForce) b.PeakContactForce = f;
                    double acc = f / b.Mass;
                    if (acc > b.PeakAcceleration) b.PeakAcceleration = acc;
                }

                b.StepAcceleration = b.IsStatic ? Vec3.Zero : (b.Velocity - b.StepFromVelocity) / dt;
                b.StepSpinChange = b.IsStatic || !_stepContactsAsked ? Vec3.Zero : (b.AngularVelocity - b.StepFrom.Spin) / dt;   // [parca-gerilme]
                b.StepContactImpulse = Vec3.Zero;
                (b.RollerLoad, b.RollerPull) = (b.RollerLoad / dt, b.RollerPull / dt);
                PeakContactForce = Math.Max(PeakContactForce, b.PeakContactForce);
            }

            if (adaptive) AdaptiveEnd(dt);   // [adaptif-adim] each body's substep for the next step
            if (_again == null)
            {
                EndSleep(dt); // [phys]
                UpdateSoil(dt); // [terrain] sinkage / traction of bodies on loose ground
            }
            else _soilLoad.Clear();   // [kirik-zaman] (the ground has had the step's)
            TellEvents();

            PhaseTimes.Other += Lap();
            PhaseTimes.Steps++;
        }

        private static long PairKey(int a, int b) => PairKeys.Edge(a, b);

        private long _apartKey;
        private int _apartVersion;
        private bool _apartKeyed;

        /// <summary>[carpismaz-onbellek] How often the pairs kept apart were keyed (for tests and the profiler).</summary>
        internal int ApartKeyings { get; private set; }

        /// <summary>Whether a joint keeps its two parts from meeting, and the part beside its child.</summary>
        private static bool KeepsApart(SceneJoint j, out int beside)
        {
            beside = (j.Through ?? j.ParentBody)?.Slot ?? -1;   // [canli-hasar] (a bend's two sides never meet; what its fixed end stands on it may)
            return j.Enabled && !j.Broken && !j.CollideConnected && beside >= 0;
        }

        /// <summary>
        /// [carpismaz-onbellek] The pairs that never meet, by the bodies' places: the joints' two parts and the scene's list. They were keyed
        /// anew every step; a car body of 364 parts fixed to one frame has 63 923 such pairs, and keying them took more of its step than its
        /// contacts and joints together. Keyed again only when a body, a joint that keeps two parts apart or the list has changed.
        /// </summary>
        private void KeyApart(long key)
        {
            _noCollide.Clear();
            foreach (var j in Joints)
                if (KeepsApart(j, out int beside)) _noCollide.Add(PairKey(beside, j.ChildSlot));
            foreach (var (a, b) in NoCollide)
                if (a.Slot >= 0 && b.Slot >= 0 && a.Slot != b.Slot) _noCollide.Add(PairKey(a.Slot, b.Slot));
            _apartKey = key;
            _apartVersion = NoCollide.Version;
            _apartKeyed = true;
            ApartKeyings++;
        }

        private void EnsureBodyArrays(int count)
        {
            if (_state.Length < count)
            {
                int cap = Math.Max(count, _state.Length * 2);
                Array.Resize(ref _state, cap);
                Array.Resize(ref _order, cap);
                Array.Resize(ref _minX, cap);
                Array.Resize(ref _still, cap);
                Array.Resize(ref _nextMoving, cap + 1);
                Array.Resize(ref _lo, cap);
                Array.Resize(ref _hi, cap);
                Array.Resize(ref _shapes, cap);
                Array.Resize(ref _rounds, cap);
            }
        }

        /// <summary>[cok-tur] The longest between two readings of a turning joint's angle (s): a whole step at a coarse rate; beyond it the joint was not being solved.</summary>
        private const double LongestBetweenAngles = 0.05;

        private void Substep(double h)
        {
            int count = Bodies.Count;
            var g = Gravity;
            FitWarmStarts(h);   // [adim-degisimi] Mechanics/PhysicsScene.WarmStarts.cs
            PhaseTimes.Other += Lap();
            ComputeBounds(h);
            PhaseTimes.Bounds += Lap();

            FindFastRotors(count, h);   // [rotor-girdap] Mechanics/PhysicsScene.Rotors.cs
            BeginFreeSpins(count);   // [acisal-momentum] Mechanics/PhysicsScene.FreeSpin.cs
            TakeDriveSpins(count, h);   // [rotor-tepki] Mechanics/PhysicsScene.DriveSpins.cs

            // ---------------------------------------------------------- forces
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                if (Aside(j)) continue;   // [kenarda-duran]
                if (j.Magnets != null)   // [adim-enerji] at the angle it is at
                {
                    if (JointAsleep(j)) continue;
                    TakeAngle(j);
                    j.MotorNow = j.Magnets.At(j.Angle, Time - _stepFrom, h);
                }
                else if ((j.MotorNow = j.MotorTorque) == 0) continue;

                ApplyJointMotor(j, h);
                if (!JointAsleep(j)) j.StepMotorImpulse += j.WorldAxis * (j.MotorNow * h);   // [motor-itisi] (its island sits out the others' substeps)
            }

            MeterBegin(count);   // [cf-enerji-defteri] the work of what pushes the bodies (Mechanics/PhysicsScene.Energy.cs)
            if (_pairPushes.Count + _pairFields.Count > 0) SharePairPushes(h);   // [cift-itis] Mechanics/PhysicsScene.PairPushes.cs
            foreach (var w in Wheels)
                if (w.Body != null && !w.Detached && !Aside(w.Body))
                {
                    var wb = w.Body;
                    Vec3 wf = wb.Force, wt = wb.Torque;
                    w.Apply(this, h);
                    Meter(wb.Slot, MeterWheel, wb.Force - wf, wb.Torque - wt);
                    if (!wb.IsStatic && !Asleep(wb.Slot)) Impulse(MomentumSource.Wheels, wb.Position, (wb.Force - wf) * h, (wb.Torque - wt) * h);   // [enerji-momentum]
                }

            if (_soil.Count > 0) PushSoilResistance(h);   // [toprak-gecis] Mechanics/PhysicsScene.Terrain.cs
            foreach (var p in Propellers)
                if (p.Body != null && !p.Detached && !Aside(p.Body))
                {
                    var pb = p.Body;
                    Vec3 pf = pb.Force, pt = pb.Torque;
                    p.Apply(this, h);
                    Meter(pb.Slot, MeterProp, pb.Force - pf, pb.Torque - pt);
                    if (!pb.IsStatic && !Asleep(pb.Slot)) Impulse(MomentumSource.Propellers, pb.Position, (pb.Force - pf) * h, (pb.Torque - pt) * h);   // [enerji-momentum]
                }

            bool air = AirDensity > 0;
            // [d20-1] a plate carries the air along only in flight: one that rested on something at the last substep feels its
            // whole weight against what holds it (its added mass would have taken two thirds of a sheet's off the table)
            bool plates = false;
            if (air)
                for (int i = 0; i < count && !plates; i++)
                    plates = Bodies[i].Plate != null || Bodies[i].Sheet != null;
            if (plates)
            {
                if (_touched.Length < count) _touched = new bool[Math.Max(count, 2 * _touched.Length)];
                Array.Clear(_touched, 0, _touched.Length);
                for (int k = 0; k < _contactCount; k++)
                {
                    if (!(_contacts[k].Pn > 0)) continue;   // a speculative contact ahead of it that held nothing yet
                    if (_contacts[k].A >= 0 && _contacts[k].A < count) _touched[_contacts[k].A] = true;
                    if (_contacts[k].B >= 0 && _contacts[k].B < count) _touched[_contacts[k].B] = true;
                }
            }

            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i)) // [phys]
                {
                    b.Force = Vec3.Zero;
                    b.Torque = Vec3.Zero;
                    continue;
                }

                b.Force += b.ExternalForce + g * b.Mass;
                b.Torque += b.ExternalTorque;
                if (b.Sheet == null)
                {
                    Impulse(MomentumSource.Gravity, b.Position, g * (b.Mass * h), Vec3.Zero);   // [enerji-momentum]
                    Impulse(MomentumSource.Outside, b.Position, b.ExternalForce * h, b.ExternalTorque * h);
                    if (_stepContacts != null)   // [kirbac-geri]
                    {
                        Given(b, 4, b.Position, g * (b.Mass * h), Vec3.Zero);
                        Given(b, 5, b.Position, b.ExternalForce * h, b.ExternalTorque * h);
                    }
                }

                Vec3 airF = b.Force, airT = b.Torque;   // [cf-enerji-defteri] what the air adds
                if (air && b.Plate != null) b.Plate.Apply(b, AirDensity, WindAt(b.Position), g);   // [d20-1] a free thin plate (Mechanics/PlateAero.cs)
                else if (air && b.HasDrag && b.Sheet == null)   // [d20-1] a sheet's piece takes the whole sheet's air below
                {
                    var rel = b.Velocity - WindAt(b.Position);
                    double sp = rel.Length;
                    if (sp > 1e-9)
                    {
                        // [drag] ½ρ·Cd·A·|v_i|·v_i per body axis: leading face, base, exposed sides (Mechanics/AssemblyDrag.cs)
                        // and cross-flow (RigidBody.DragVector); limited so that it can never reverse the velocity within a step.
                        var f = b.Orientation.Rotate(b.DragVector(b.Orientation.InverseRotate(rel))) * (0.5 * AirDensity);
                        double fl = f.Length, cap = b.Mass / h * sp;
                        if (fl > cap) f *= cap / fl;
                        b.Force -= f;
                    }
                }

                if (plates && b.Plate != null)
                {
                    // [d20-1] felt with the air it carries; near the floor or a table, with the air squeezed out from under it
                    var plateCentre = b.Position + b.Orientation.Rotate(b.Plate.Centre);
                    bool near = PlateSurface(plateCentre, b.Orientation.Rotate(b.Plate.FaceNormal), b.Plate, o => o != b, out var surface, out var normal);
                    b.Plate.Settle(b, AirDensity, h, _touched[i], near, surface, normal);
                }
                Meter(i, MeterAir, b.Force - airF, b.Torque - airT);
                if (b.Sheet == null) Impulse(MomentumSource.Air, b.Position, (b.Force - airF) * h, (b.Torque - airT) * h);   // [enerji-momentum]
                MeterStart(i, b);
                _state[i].V0 = b.Velocity;   // [phys] before this substep's forces (a welded group's is set with its own)
                _state[i].W0 = b.AngularVelocity;
                if (!InWeldGroup(i) && b.Sheet == null)
                {
                    var v0 = b.Velocity;
                    if (!_spinHeld[i] && b.LockRotation == 0) _freeSpin[i] = b.SpinUntwisted(h);   // [acisal-momentum]
                    b.IntegrateVelocity(h, _spinHeld[i], CarriedSpin(i));
                    _spinGiven[i] = b.AngularVelocity;
                    if (b.LinearDrag > 0) Damped(b, (b.Velocity - v0) * b.Mass - b.Force * h, Vec3.Zero);   // [enerji-momentum] the drag's share
                }
            }

            FlySheets(count, air, g, h);   // [d20-1] a flexible sheet flies as one plate (Mechanics/PlateSheet.cs)
            IntegrateWeldVelocities(h);   // [weld]
            GiveFarSpins(count, h);   // [firil-kiymik] Mechanics/PhysicsScene.FreeSpin.cs

            // ---------------------------------------------------------- state
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                ref var st = ref _state[i];
                st.X = b.Position;
                st.DX = Vec3.Zero;
                st.DTheta = Vec3.Zero;
                if (b.IsStatic || Asleep(i)) // [phys]
                {
                    // [arm] conveyor belts; zero for ordinary static bodies; [rigidbody] a kinematic body's own motion
                    st.V = b.IsKinematic ? b.Velocity : b.IsStatic ? b.SurfaceVelocity : Vec3.Zero;
                    st.W = b.IsKinematic ? b.AngularVelocity : Vec3.Zero;
                    st.V0 = st.V;
                    st.W0 = st.W;
                    st.InvMass = 0;
                    st.InvI = Mat3.Zero;
                }
                else
                {
                    st.V = b.Velocity;
                    st.W = b.AngularVelocity;
                    // [rigidbody] Unity's damping (v / (1 + c·h) each step) and frozen axes
                    if (b.LinearDamping > 0 || b.AngularDamping > 0)
                    {
                        Vec3 dv = st.V, dw = st.W;
                        if (b.LinearDamping > 0) st.V *= 1 / (1 + b.LinearDamping * h);
                        if (b.AngularDamping > 0) st.W *= 1 / (1 + b.AngularDamping * h);
                        MeterDamping(b, dv, dw, st.V, st.W);   // [cf-enerji-defteri] what it took
                        Damped(b, (st.V - dv) * b.Mass, b.InverseInertiaWorld().Inverse() * (st.W - dw));
                    }
                    st.V = RigidBody.Unlocked(st.V, b.LockPosition);
                    st.W = RigidBody.Unlocked(st.W, b.LockRotation);
                    st.InvMass = 1.0 / b.Mass;
                    st.InvI = b.InverseInertiaWorld();
                }
            }

            LoadWeldStates();   // [weld] a group is one solver body at its centre of mass
            PhaseTimes.Other += Lap();

            // ---------------------------------------------------------- contacts & joints
            _farMet.Clear();
            _mayMeet.Clear();
        again:
            _contactCount = 0;
            Detect(h);
            LetPassBy(h);   // [yandan-gecme] Mechanics/PhysicsScene.PassingBy.cs
            KeepFar(count);   // [temas-payi] Mechanics/PhysicsScene.FarPairs.cs
            PrepareFilms(h);   // [f-sikisma-filmi] a wet contact's squeeze film (Mechanics/PhysicsScene.Films.cs)
            NoteContactDepths();   // [d6-8] once the contacts are joined (the narrow phase may run side by side)
            PhaseTimes.Contacts += Lap();
            Soft(Math.Min(JointHertz * _clock, MostOfRate / h), JointDampingRatio, h, out double jBias, out double jMass, out double jImp);
            (_mostApart, _mostAskew) = jBias > 0 ? (MaxPull / jBias, MaxTurnBack / jBias) : (double.PositiveInfinity, double.PositiveInfinity);
            PrepareJoints(h);
            NotePushes();   // [lab-mekanizma]
            PrepareTethers(h);   // [d20-8] wires and ropes (Mechanics/PhysicsScene.Tethers.cs)
            PrepareHolds(h);   // [yuk-cizelgesi] what is kept at a speed (Mechanics/PhysicsScene.Holds.cs)
            PrepareCouplings(h);   // [couple] gears, belts, lead screws (Mechanics/PhysicsScene.Couplings.cs)

            Soft(Math.Min(ContactHertz * _clock, MostOfRate / h), ContactDampingRatio, h, out double cBias, out double cMass, out double cImp);
            // [esnek-temas] A contact's spring is on the mass it sees, and a flexible body's piece weighs next to nothing: the edge of a
            // stand under a thin strip gave way by a hundred times what the strip bends there, and held 0.01 N of the 1.46 it carries.
            // Its springs give, so its contacts need not: they are held rigidly, and what went in comes out at a fifth a substep.
            _firm = (0.2 / h, 1, 0);
            SpreadFaceFriction();   // [yuz-surtunme] Mechanics/PhysicsScene.FaceFriction.cs
            PreparePatches();   // [perf] each flat patch's system once for the substep (Mechanics/PhysicsScene.Patches.cs)
            FindJointGroups();   // [dr-zincir-temas] what hangs together (Mechanics/PhysicsScene.ChainContacts.cs)
            PrepareStacks();   // [dr-kutle-orani] the contacts round a light body under a heavy one: one system (Mechanics/PhysicsScene.ContactStacks.cs)
            ShareSprings();   // [levha-yuk] once it is known what hangs together (Mechanics/PhysicsScene.PairSprings.cs)
            BuildIslands();   // [islands] Mechanics/PhysicsScene.Islands.cs
            BuildFlexBlocks(h);   // [esnek-birlikte] a flexible body's springs and points together (Mechanics/PhysicsScene.FlexBlocks.cs)
            BuildJointChains(h);   // [d2-1] joints held together through their bodies: one system each (Mechanics/PhysicsScene.JointChains.cs)
            BuildAxes();   // [eksen] all that acts along a joint's axis is one question (Mechanics/PhysicsScene.Axes.cs)
            PrepareAnswers(jMass);   // [zincir-yanit] what pushes a part that joints hold pushes all that is joined to it (Mechanics/PhysicsScene.ChainAnswers.cs)
            CoupleThroughChains();   // [tasiyici] what a gear or a belt leans on, held by its joints (Mechanics/PhysicsScene.CoupledChains.cs)
            AimCouplings();   // [disli-donus] Mechanics/PhysicsScene.ChainAims.cs
            HoldPushes();   // [eklem-birlikte] what one joint holds of the substep's forces, its point and its rows together (Mechanics/PhysicsScene.JointHolds.cs)
            _pass = (h, cBias, cMass, cImp, jBias, jMass, jImp);
            FindBlows(h);   // [birlikte-sekme] Mechanics/PhysicsScene.Restitution.cs
            PhaseTimes.Setup += Lap();
            if (_islandCount < 2) IterateIsland(-1);
            else ForIslands(_iterate ??= IterateIsland);
            SettleBlows(BlowPass.Moving);   // [birlikte-sekme] a blow on a jointed part, to the end (Mechanics/PhysicsScene.Restitution.cs)
            PhaseTimes.Solve += Lap();
            if (MeetFar(count, h)) goto again;   // [temas-payi]

            // ---------------------------------------------------------- positions
            CoupleRotors(h);   // [rotor-girdap] each frame and its fast rotors turned as one by the rotors' momentum
            PlanRotorTurns(count, h);   // [rotor-girdap] a fast rotor turns with its frame, then about its hinge
            NoteFarSpins(count);   // [kiymik-kose]
            EndFirstHalves(count);   // [darbe-defteri] Mechanics/PhysicsScene.BlowBooks.cs
            TurnFreeSpins(count, h);   // [acisal-momentum] a body nothing pushed keeps its angular momentum and its energy
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsKinematic && b.IsStatic)
                {
                    // [rigidbody] a kinematic body goes where its own velocity takes it, whatever it meets
                    var k0 = b.Position;
                    b.IntegratePosition(h);
                    _state[i].DX = b.Position - k0;
                    _state[i].DTheta = b.AngularVelocity * h;
                    continue;
                }

                if (b.IsStatic || Asleep(i) || InWeldGroup(i)) continue; // [phys] [weld]
                ref var st = ref _state[i];
                st.V = RigidBody.Unlocked(st.V, b.LockPosition);   // [rigidbody] what the contacts and joints pushed along a frozen axis
                st.W = RigidBody.Unlocked(st.W, b.LockRotation);
                b.Velocity = st.V;
                b.AngularVelocity = st.W;
                var x0 = b.Position;
                bool rotor = _onShaft[i], mid = _mid[i];   // [rotor-girdap] a frame and its fast rotors
                if (rotor || mid)
                {
                    b.Position += RigidBody.Unlocked(Moving(i), b.LockPosition) * h;
                    b.Orientation = rotor ? (_turn[i] * b.Orientation).Normalized() : b.Orientation.Spun(Turning(i), h);
                }
                else b.IntegratePosition(h);
                if (b.LockPosition != 0)
                {
                    var p = b.Position;
                    int k = b.LockPosition;
                    b.Position = new Vec3((k & 1) != 0 ? x0.X : p.X, (k & 2) != 0 ? x0.Y : p.Y, (k & 4) != 0 ? x0.Z : p.Z);
                }

                st.DX = b.Position - x0;
                st.DTheta = _turnParent[i] >= 0 ? RotationVector(_turn[i]) : mid ? Turning(i) * h : st.W * h;
            }

            IntegrateWeldPositions(h);   // [weld]
            TurnRotorSpins(h);   // [rotor-girdap] a fast rotor's spin turned with its frame
            NoteRotorLoads();   // [ai-katman] and what its bearing carried for it
            MeterForces(count, h);   // [cf-enerji-defteri] the work of what pushed the bodies: force × how far they went
            if (_pairPushes.Count + _pairFields.Count > 0) MeterPairPushes();   // [cift-itis]
            PhaseTimes.Integrate += Lap();

            TurnInertias(count);   // [acisal-momentum] what is pushed from here on is pushed as it lies now
            bool far = FindFar(count, h);   // [firil-kiymik]
            NoteGaps();   // [kalan-aralik]
            TurnJointArms();   // [solver] the relaxation solves where the anchors are now
            TurnCouplings();   // [disli-donus] Mechanics/PhysicsScene.Couplings.cs
            TurnTreads();   // [iz-donus] a rolling cylinder's line of contact, with its axis
            MeetContactArms();   // [acisal-momentum] and each contact between moving bodies at one point
            if (far) MeetFarContacts(h);
            WeighTurned();
            BeginSecondHalves(count);   // [darbe-defteri] and what the rest is given from
            NoteContactsAhead();
            LetFarGo();   // [temas-payi] Mechanics/PhysicsScene.FarPairs.cs
            RefactorJointChains();   // [d2-1] with the arms turned
            PrepareAnswers(1);   // [zincir-yanit]
            CoupleThroughChains();   // [tasiyici]
            RefactorFlexBlocks();
            if (_islandCount < 2) RelaxIsland(-1);
            else ForIslands(_relax ??= RelaxIsland);
            SettleBlows(BlowPass.Relaxing);
            for (int i = 0; i < _rowCount; i++) KeepRowImpulse(i);   // [solver] the rows' impulses back to their joints (and tethers)
            KeepRopes(-1);   // [dr-ip-makara] and the wrapped tethers'

            ApplyRestitution();   // [birlikte-sekme] Mechanics/PhysicsScene.Restitution.cs
            SettleFarContacts();   // [firil-kiymik]
            BookRopes();   // [ip-darbe] the blow and its bounce with them

            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                if (b.IsStatic || Asleep(i) || InWeldGroup(i)) continue; // [phys] [weld]
                b.Velocity = RigidBody.Unlocked(_state[i].V, b.LockPosition);
                b.AngularVelocity = RigidBody.Unlocked(_state[i].W, b.LockRotation);
            }

            FinishWeldVelocities();   // [weld]
            EaseContacts();   // [ic-cekisme] Mechanics/PhysicsScene.SelfStress.cs
            PhaseTimes.Relax += Lap();

            StoreAndReport(h);
            if (_stepContacts != null) AddStepContacts();   // [adim-temas] Mechanics/PhysicsScene.StepContacts.cs
            FinishJoints(h);
            FinishCouplings(h);
            CalmBlows();   // [birlikte-sekme]
            FoldGround();   // [defter-ada] the islands' shares of the ground's momentum, in their order (Mechanics/PhysicsScene.Momentum.cs)
            PhaseTimes.Finish += Lap();
            AccumulateSoilLoad();   // [e-toprak] Mechanics/PhysicsScene.Terrain.cs
            if (StepMode == StepMode.Adaptive) AdaptiveSample(h);   // [adaptif-adim]
            Time += h;
        }

        private (double Bias, double Mass, double Impulse) _firm;

        private static void Soft(double hertz, double zeta, double h, out double biasRate, out double massScale, out double impulseScale)
        {
            if (hertz <= 0)
            {
                biasRate = 0;
                massScale = 1;
                impulseScale = 0;
                return;
            }

            double omega = 2 * Math.PI * hertz;
            double a1 = 2 * zeta + h * omega;
            double a2 = h * omega * a1;
            double a3 = 1 / (1 + a2);
            biasRate = omega / a1;
            massScale = a2 * a3;
            impulseScale = a3;
        }

        private void ApplyJointMotor(SceneJoint j, double h)
        {
            var axis = j.WorldAxis;
            bool child = !j.ChildBody.IsStatic, parent = j.ParentBody is { IsStatic: false };   // [darbe-defteri] one side on what cannot move: the ground gives it
            if (j.Kind == JointKind.Slider)
            {
                var f = axis * j.MotorNow;
                var at = j.WorldAnchor;
                if (!j.ChildBody.IsStatic) j.ChildBody.AddForceAtPoint(f, at);
                if (j.ParentBody != null && !j.ParentBody.IsStatic) j.ParentBody.AddForceAtPoint(-f, j.ParentBody.ToWorld(j.AnchorP));
                if (child != parent) Impulse(MomentumSource.Ground, child ? at : j.ParentBody!.ToWorld(j.AnchorP), f * (child ? h : -h), Vec3.Zero);
            }
            else if (j.Kind == JointKind.Hinge)
            {
                if (!j.ChildBody.IsStatic) j.ChildBody.AddTorque(axis * j.MotorNow);
                if (j.ParentBody != null && !j.ParentBody.IsStatic) j.ParentBody.AddTorque(axis * -j.MotorNow);
                if (child != parent) Impulse(MomentumSource.Ground, Vec3.Zero, Vec3.Zero, axis * (j.MotorNow * (child ? h : -h)));
            }
        }

        // ================================================================== collision detection

        private double Margin(int a, int b, double h)
        {
            double v = b < 0 ? _state[a].V.Length : Narrow.Ahead ? _state[a].V.Length + _state[b].V.Length : (_state[a].V - _state[b].V).Length;   // [temas-payi] Mechanics/PhysicsScene.FarPairs.cs
            return 0.002 + 1.5 * v * h;
        }

        /// <summary>World bounding boxes of all bodies for this substep (static ones cached while they do not move).</summary>
        private void ComputeBounds(double h)
        {
            int count = Bodies.Count;
            for (int i = 0; i < count; i++)
            {
                var b = Bodies[i];
                var shape = b.EffectiveShape;
                if (shape != null && b.Pieces == null && !shape.HasFloorFace) shape = shape.AsTurned;   // [yuvarlak-zarf] Mechanics/CollisionShape.Turned.cs
                _shapes[i] = b.Collides ? shape : null;
                _rounds[i] = shape != null && b.Collides ? RoundOf(b, shape) : null;
                if (shape == null) continue;
                if (b.IsStatic)
                {
                    var q = b.Orientation;
                    if (!ReferenceEquals(b.CachedBoundsShape, shape) || b.CachedBoundsPos.X != b.Position.X || b.CachedBoundsPos.Y != b.Position.Y ||
                        b.CachedBoundsPos.Z != b.Position.Z || b.CachedBoundsRot.W != q.W || b.CachedBoundsRot.X != q.X || b.CachedBoundsRot.Y != q.Y ||
                        b.CachedBoundsRot.Z != q.Z)
                    {
                        b.CachedBounds = shape.WorldBounds(b.Position, q).Expanded(0.002);
                        b.CachedBoundsShape = shape;
                        b.CachedBoundsPos = b.Position;
                        b.CachedBoundsRot = q;
                    }

                    _lo[i] = b.CachedBounds.Min;
                    _hi[i] = b.CachedBounds.Max;
                    if (b.IsKinematic)
                    {
                        // [rigidbody] the way it moves this substep
                        double sweep = (b.Velocity.Length + b.AngularVelocity.Length * shape.BoundingRadius) * h * 2;
                        var e = new Vec3(sweep, sweep, sweep);
                        _lo[i] -= e;
                        _hi[i] += e;
                    }
                }
                else
                {
                    double r = shape.BoundingRadius + 0.003 + b.Velocity.Length * h * 2;
                    var e = new Vec3(r, r, r);
                    _lo[i] = b.Position - e;
                    _hi[i] = b.Position + e;
                }
            }
        }

        private bool Overlap(int a, int b) =>
            _lo[a].X <= _hi[b].X && _hi[a].X >= _lo[b].X && _lo[a].Y <= _hi[b].Y && _hi[a].Y >= _lo[b].Y && _lo[a].Z <= _hi[b].Z && _hi[a].Z >= _lo[b].Z;

        private void Detect(double h)
        {
            int count = Bodies.Count;
            // Sweep and prune along x on the bounding boxes.
            int m = SortAlongX(count);   // (PhysicsScene.Sweep.cs)
            ChooseBands(m);

            // [perf] a body that does not move meets only those that do: it skips the others in one step
            _nextMoving[m] = m;
            for (int i = m - 1; i >= 0; i--) _nextMoving[i] = _still[_order[i]] ? _nextMoving[i + 1] : i;
            // (the concurrent dictionary's Count takes all its locks: looked at now and then)
            if (_apartBodies != Bodies.Count || ((++_apartChecks & 511) == 0 && _apart.Count > 4096 + 16 * Bodies.Count))
            {
                _apart.Clear();   // [perf] remembered gaps of other bodies (PhysicsScene.Apart.cs)
                _apartBodies = Bodies.Count;
            }

            // [islands] the work in order: tested here one after the other, or listed and tested side by side on the cores
            // (PhysicsScene.Narrow.cs); the contacts come out the same, in the same order
            var main = _narrowMain;
            main.Contacts = _contacts;
            main.Count = _contactCount;
            bool sideBySide = NarrowBesideEachOther(m);
            PhaseTimes.Bounds += Lap();   // [profil] the bounds and their sort along x; the sweep and contacts after it
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!sideBySide)
                for (int ii = 0; ii < m; ii++) SweepFrom(ii, m, h, null);
            else SweepSideBySide(m, h);   // the sweep too: runs of the x order on the cores, their work joined in order
            if (sideBySide) RunNarrowOps(h);
            _contacts = main.Contacts;
            _contactCount = main.Count;
            NarrowSideBySide = sideBySide;
            NoteNarrowCost(m, sideBySide, System.Diagnostics.Stopwatch.GetTimestamp() - started);
        }

        /// <summary>
        /// The sweep's work for the body at place <paramref name="ii"/> in x: against the ground, then against every later
        /// body whose box overlaps its own; done now, or listed <paramref name="into"/> for the narrow phase on the cores.
        /// </summary>
        private void SweepFrom(int ii, int m, double h, NarrowWork? into)
        {
            if (_banded)
            {
                SweepBands(ii, h, into);
                return;
            }

            int a = _order[ii];
            var ba = Bodies[a];
            if (!ba.IsStatic && GroundEnabled && !Asleep(a)) // [phys] [terrain] soil state of the body
            {
                if (into != null) into.AddOp(a, -1, 0);
                else CollideGroundSoil(a, h);
            }

            // [perf] the candidates along x are many when copies stand in rows (100 robot arms: 20 000 a substep);
            // each is settled first from the boxes' own arrays, in y and z, before its bodies are looked at. b comes after a
            // in x, so its box reaches past a's start: missing neither in y nor z, the boxes overlap.
            double maxX = _hi[a].X;
            var loA = _lo[a];
            var hiA = _hi[a];
            bool stillA = _still[a];
            var order = _order;
            var minX = _minX;
            var los = _lo;
            var his = _hi;
            var next = _nextMoving;
            // [kaynak-tarama] the parts welded into one body with it are passed by before their boxes are looked at: a car body of 364
            // parts has 66 000 such pairs, every one of them overlapping
            var groups = _groupOf;
            var groupA = a < groups.Length ? groups[a] : null;
            int looked = 0;
            for (int jj = stillA ? next[ii + 1] : ii + 1; jj < m; jj = stillA ? next[jj + 1] : jj + 1)
            {
                looked++;
                int b = order[jj];
                if (minX[b] > maxX) break;   // (a still body passes the moving ones only; those past its reach end it too)
                if (groupA != null && b < groups.Length && ReferenceEquals(groups[b], groupA)) continue;
                ref var lb = ref los[b];
                ref var hb = ref his[b];
                // one branch, taken for nearly every candidate (most miss): the four tests at once, not one by one
                if ((lb.Y > hiA.Y) | (hb.Y < loA.Y) | (lb.Z > hiA.Z) | (hb.Z < loA.Z)) continue;
                TryPair(a, ba, b, h, into);
            }

            (into ?? _narrowMain).Looked += looked;
        }

        /// <summary>A pair whose boxes overlap: tested (or listed) unless the filters keep it apart.</summary>
        private void TryPair(int a, SceneBody ba, int b, double h, NarrowWork? into)
        {
            var bb = Bodies[b];
            if (!LayersMeet(ba, bb)) return;   // [layers]
            if (ba.PieceOf != 0 && ba.PieceOf == bb.PieceOf) return;
            if (SameWeldGroup(a, b)) return;   // [weld] parts of one rigid body do not collide with each other
            if (_noCollide.Count > 0 && _noCollide.Contains(PairKey(a, b))) return;
            // [cift-sirasi] Of two that move the one listed first is the pair's first, whichever starts first along x: that changes as they pass each other, and by the last
            // bit for boxes straight above each other. What a contact pushed is kept by who is first; turned round it was not found, and the pair fell for a substep
            bool swap = ba.IsStatic || (!bb.IsStatic && (Asleep(a) == Asleep(b) ? a > b : Asleep(a))); // [phys]
            if (into != null) into.AddOp(a, b, swap ? (byte)2 : (byte)1);
            else if (swap) CollidePair(b, a, h);
            else CollidePair(a, b, h);
        }

        private double TerrainSeparation(Vec3 p, out Vec3 normal)
        {
            if (Terrain == null)
            {
                normal = Vec3.UnitZ;
                return p.Z;
            }

            double sep = Terrain.Separation(p, out normal, out _);
            return OnOwnFloor(p, ref normal) is double own ? own : sep + SoilSink(p); // [terrain] sunk into loose ground
        }

        private void CollideGround(int a, double h)
        {
            var nw = Narrow;
            var body = Bodies[a];
            var shape = _rounds[a] ?? _shapes[a]!;
            double margin = Margin(a, -1, h);
            double top = Terrain == null ? 0 : Terrain.HeightRange.Max;
            if (body.Position.Z - shape.BoundingRadius > top + margin) return;
            // [arazi-kose] what is over the ground right under it, and the corners that are (not of a body sunk in loose ground: its floor is its own)
            double clear = Terrain == null || nw.GroundSoil != null ? double.PositiveInfinity : Terrain.ClearAbove(body.Position.X, body.Position.Y, shape.BoundingRadius, margin);
            if (body.Position.Z - shape.BoundingRadius > clear) return;
            var q = body.Orientation;
            var x = body.Position;
            switch (shape.Kind)
            {
                case ShapeKind.Sphere:
                {
                    double sep = TerrainSeparation(x, out var n) - shape.Radius;
                    if (sep < margin)
                    {
                        var props = GroundProperties(body.MaterialIndex, x.X, x.Y);
                        AddContact(a, -1, x - n * shape.Radius, n, sep, 0, props, shape.Radius, h);
                    }

                    return;
                }

                case ShapeKind.Cylinder:
                {
                    shape.Stands(x, q, out x, out q);
                    TerrainSeparation(x, out var n0);
                    var dirLocal = q.InverseRotate(-n0);
                    int k = shape.CylinderCandidates(dirLocal, nw.Candidates);
                    bool support = Math.Sqrt(dirLocal.X * dirLocal.X + dirLocal.Y * dirLocal.Y) > 1e-6 * dirLocal.Length;
                    var tread = new TreadPoints();
                    int beside = shape.BesideLowest(dirLocal, out int lowest);
                    var under = Vec3.Zero;   // the lowest one's normal, once it is there
                    for (int i = 0; i < k; i++)
                    {
                        var p = x + q.Rotate(nw.Candidates[i]);
                        double sep = TerrainSeparation(p, out var n);
                        if (sep >= margin || i == beside && n.Dot(under) > 0.999) continue;
                        if (i == lowest) under = n;
                        var props = GroundProperties(body.MaterialIndex, p.X, p.Y);
                        if (support && i < CollisionShape.TreadPoints) tread.Add(p, n, sep, i, props);   // [phys] the tread shares one patch
                        else AddContact(a, -1, p, n, sep, i, props, 0, h);
                    }

                    AddTread(a, -1, ref tread, shape.Radius, shape.HalfHeight, 0, h);
                    return;
                }

                default:
                {
                    var verts = shape.Verts;
                    var caster = shape.Caster;
                    int first = nw.Count;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        var p = x + q.Rotate(verts[i]);
                        if (Terrain == null)
                        {
                            if (p.Z >= margin) continue;
                            var props = GroundProperties(body.MaterialIndex, p.X, p.Y, caster[i]);
                            AddContact(a, -1, p, Vec3.UnitZ, p.Z, i, props, 0, h);
                        }
                        else
                        {
                            if (p.Z > clear) continue;
                            double sep = TerrainSeparation(p, out var n);
                            if (sep >= margin) continue;
                            var props = GroundProperties(body.MaterialIndex, p.X, p.Y, caster[i]);
                            AddContact(a, -1, p, n, sep, i, props, 0, h);
                        }
                    }

                    DropBehind(first);
                    return;
                }
            }
        }

        /// <summary>
        /// [ince-kenar] Of one body's corners, from contact <paramref name="first"/> on, those that lie behind another of them: farther off by more than they are
        /// aside of it, so that it would have to turn by an eighth of a turn before they touched. A sheet's upper corners are as near to a table as its lower ones when it
        /// is thinner than the contact margin: two of each were taken for the whole of its face, and a sheet of 2 mm with a tenth of its length over
        /// the edge fell off; and a face of eight points at two gaps was solved one point after another, and spun.
        /// </summary>
        private void DropBehind(int first)
        {
            var nw = Narrow;
            int n = nw.Count - first;
            if (n < 2 || n > 256) return;
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            for (int i = first; i < nw.Count; i++) (lo, hi) = (Math.Min(lo, nw.Contacts[i].Sep), Math.Max(hi, nw.Contacts[i].Sep));
            if (hi - lo < 1e-5) return;
            Span<bool> behind = stackalloc bool[n];
            for (int i = 0; i < n; i++)
            {
                ref var c = ref nw.Contacts[first + i];
                for (int j = 0; j < n && !behind[i]; j++)
                {
                    ref var o = ref nw.Contacts[first + j];
                    double farther = c.Sep - o.Sep;
                    if (farther < 1e-5 || c.N.Dot(o.N) < 0.999) continue;
                    var aside = c.RA - o.RA;
                    behind[i] = (aside - c.N * aside.Dot(c.N)).LengthSquared < farther * farther;
                }
            }

            int kept = first;
            for (int i = 0; i < n; i++)
            {
                if (behind[i]) continue;
                if (kept != first + i) nw.Contacts[kept] = nw.Contacts[first + i];
                kept++;
            }

            nw.Count = kept;
        }

        /// <summary>Narrow phase between dynamic body a and body b (dynamic or static). Normals point from b to a.</summary>
        private void CollidePair(int a, int b, double h)
        {
            int first = Narrow.Count;
            CollidePieces(a, b, h);
            if (Narrow.Count == first && GoTogether(a, b, h)) LookFar(a, b, h);   // [temas-payi]
            if ((Bodies[a].Seams | Bodies[b].Seams) != 0) DropSeams(first, Bodies[a], Bodies[b]);
        }

        /// <summary>
        /// [esnek-dikis] A flexible body is pieces side by side, and the sides they share are not its surface. Where two pieces met just over
        /// the edge of a stand, the one beyond it sank a micrometre past that edge as the sheet bent down, and met the stand's side with the
        /// side it shares: pushed along the sheet against a stretch of 10⁸ N/m, a 1 mm plate rang itself up to 740 MPa for its 13. What a
        /// piece meets there its neighbour carries on its face.
        /// </summary>
        private void DropSeams(int first, SceneBody a, SceneBody? b)
        {
            var nw = Narrow;
            int kept = first;
            for (int i = first; i < nw.Count; i++)
            {
                ref var c = ref nw.Contacts[i];
                var at = _state[c.SA].X + c.RA;
                if (c.TreadCount == 0 && (AtSeam(a, -c.N) || AtSeam(b, c.N) || AtHeld(a, at) || AtHeld(b, at))) continue;
                if (kept != i) nw.Contacts[kept] = c;
                kept++;
            }

            nw.Count = kept;

            static bool AtHeld(SceneBody? body, Vec3 at) =>
                body != null && body.HeldSide is var (way, from) && way.X + way.Y + way.Z != 0 && body.Orientation.InverseRotate(at - body.Position).Dot(way) > from;   // [ek-dibi]

            static bool AtSeam(SceneBody? body, Vec3 outward)
            {
                if (body == null || body.Seams == 0) return false;
                var d = body.Orientation.InverseRotate(outward);
                double x = Math.Abs(d.X), y = Math.Abs(d.Y), z = Math.Abs(d.Z);
                int axis = x >= y && x >= z ? 0 : y >= z ? 1 : 2;
                return (body.Seams >> (2 * axis + ((axis == 0 ? d.X : axis == 1 ? d.Y : d.Z) > 0 ? 1 : 0)) & 1) != 0;
            }
        }

        private void CollidePieces(int a, int b, double h)
        {
            var nw = Narrow;
            var pa = Bodies[a].Pieces;
            var pb = Bodies[b].Pieces;
            if (pa == null && pb == null)
            {
                CollideShapes(a, b, _shapes[a]!, _shapes[b]!, h);
                return;
            }

            // concave bodies: every convex piece of one against every piece (or the shape) of the other
            // [perf] whose spheres come within the contact margin of each other: no contact is made farther apart than
            // that, and two 25-piece bodies were otherwise 625 full tests a substep.
            int na = pa?.Length ?? 1, nb = pb?.Length ?? 1;
            var A = Bodies[a];
            var B = Bodies[b];
            double margin = Margin(a, b, h);
            int first = nw.Count;
            bool treads = pa != null && _rounds[a] != null || pb != null && _rounds[b] != null, doneB = false;   // [yuvarlak-zarf] Mechanics/PhysicsScene.Rounds.cs
            if (treads && CollideTreads(a, b, pa, pb, margin, h, ref nw.OnTreads, out doneB))
            {
                MergeCoincident(first);
                return;
            }

            if (nw.PieceCentres.Length < nb) nw.PieceCentres = new Vec3[nb * 2];
            for (int j = 0; j < nb; j++)
            {
                var sj = pb != null ? pb[j] : _shapes[b]!;
                nw.PieceCentres[j] = B.Position + B.Orientation.Rotate(sj.LocalCentre);
            }

            for (int i = 0; i < na; i++)
            {
                if (treads && !doneB && nw.OnTreads[i]) continue;
                var si = pa != null ? pa[i] : _shapes[a]!;
                var ci = A.Position + A.Orientation.Rotate(si.LocalCentre);
                for (int j = 0; j < nb; j++)
                {
                    if (treads && doneB && nw.OnTreads[j]) continue;
                    var sj = pb != null ? pb[j] : _shapes[b]!;
                    double reach = si.LocalRadius + sj.LocalRadius + margin;
                    if ((ci - nw.PieceCentres[j]).LengthSquared > reach * reach) continue;
                    nw.FeatureBase = unchecked((i * nb + j + 1) << 13);
                    CollideShapes(a, b, si, sj, h);
                }
            }

            nw.FeatureBase = 0;
            MergeCoincident(first);
        }


        /// <summary>[perf] A solid whose contact test is dear enough to be settled first by <see cref="Apart"/> (not a sphere, not a mesh).</summary>
        private static bool Heavy(CollisionShape s) => s.Kind == ShapeKind.Box || s.Kind == ShapeKind.Cylinder || s.Kind == ShapeKind.ConvexHull || s.Kind == ShapeKind.Points;

        /// <summary>
        /// [perf] The pieces of a concave body share their edges: two wall pieces side by side touch a floor at the same
        /// corner, each with a contact of its own. The same point with the same normal twice is one constraint solved
        /// twice (a bowl's ring of 24 wall pieces made 120 contacts on a table for 72 points); the deeper one is kept.
        /// Contacts from <paramref name="first"/> on are this body pair's. A wheel's tread links its contacts by
        /// position, so a pair with one is left as it is.
        /// </summary>
        private void MergeCoincident(int first)
        {
            var nw = Narrow;
            int end = nw.Count;
            if (end - first < 2) return;
            for (int i = first; i < end; i++)
                if (nw.Contacts[i].TreadCount != 0)
                    return;
            const double same2 = 1e-5 * 1e-5;   // 10 µm
            int kept = first;
            for (int i = first; i < end; i++)
            {
                bool merged = false;
                for (int j = first; j < kept; j++)
                {
                    ref var k = ref nw.Contacts[j];
                    ref var c = ref nw.Contacts[i];
                    if (k.SA != c.SA || k.SB != c.SB || (k.RA - c.RA).LengthSquared > same2 || k.N.Dot(c.N) < 0.9999) continue;
                    if (c.Sep < k.Sep) k = c;
                    merged = true;
                    break;
                }

                if (merged) continue;
                if (kept != i) nw.Contacts[kept] = nw.Contacts[i];
                kept++;
            }

            nw.Count = kept;
        }

        private void CollideShapes(int a, int b, CollisionShape sa, CollisionShape sb, double h)
        {
            int first = Narrow.Count;
            if (CollideFeatures(a, b, sa, sb, h)) NearestContact(a, b, sa, sb, first, h);   // [en-yakin] Mechanics/PhysicsScene.Nearest.cs
            SweptCorners(a, b, sa, sb, first, h);   // [kose-derinlik] Mechanics/PhysicsScene.SweptCorners.cs
        }

        /// <summary>Two solids' contacts by their corners, rims and faces; false when they are proved apart.</summary>
        private bool CollideFeatures(int a, int b, CollisionShape sa, CollisionShape sb, double h)
        {
            var A = Bodies[a];
            var B = Bodies[b];
            double margin = Margin(a, b, h);
            var xa = A.Position;
            var xb = B.Position;
            var qa = A.Orientation;
            var qb = B.Orientation;
            // [perf] boxes overlapping, solids apart: settled by their support functions before the face-by-face tests
            if (Heavy(sa) && Heavy(sb) && (sa.Kind != ShapeKind.Box || sb.Kind != ShapeKind.Box) && StillApart(a, b, sa, xa, qa, sb, xb, qb, margin)) return false;
            var props = PairOf(A.MaterialIndex, B.MaterialIndex);   // [surtunme-ayrinti] the world's own pairs first

            if (sa.Kind == ShapeKind.Sphere)
            {
                if (sb.Kind == ShapeKind.Sphere)
                {
                    var d = xa - xb;
                    double len = d.Length;
                    double sep = len - sa.Radius - sb.Radius;
                    if (sep >= margin) return true;
                    var n = len > 1e-12 ? d / len : Vec3.UnitZ;
                    AddContact(a, b, xa - n * sa.Radius, n, sep, 0, props, sa.Radius, h);
                    return true;
                }

                if (!sb.HasSolid) return true;
                if (sb.SignedDistance(qb.InverseRotate(xa - xb), margin + sa.Radius, out double dist, out var nl, cuts: true))
                {
                    double sep = dist - sa.Radius;
                    if (sep < margin)
                    {
                        var n = qb.Rotate(nl);
                        AddContact(a, b, xa - n * sa.Radius, n, sep, 0, props, sa.Radius, h);
                    }
                }

                return true;
            }

            if (sb.Kind == ShapeKind.Sphere)
            {
                if (!sa.HasSolid) return true;
                if (sa.SignedDistance(qa.InverseRotate(xb - xa), margin + sb.Radius, out double dist, out var nl, cuts: true))
                {
                    double sep = dist - sb.Radius;
                    if (sep < margin)
                    {
                        var na = qa.Rotate(nl);
                        AddContact(a, b, xb - na * sb.Radius, -na, sep, 0, props, sb.Radius, h, onB: true);
                    }
                }

                return true;
            }

            if (IsPolyhedral(sa) && IsPolyhedral(sb) && (sa.Planes.Length > 0 || sb.Planes.Length > 0))
            {
                PolyPoly(a, b, sa, A, sb, B, margin, props, h);
                return true;
            }

            // A's candidates against B's solid.
            if (sb.HasSolid) Candidates(a, b, sa, A, sb, B, margin, props, h, false);
            // B's candidates against A's solid (corners of B poking into A's faces).
            if (sa.HasSolid && sb.Kind != ShapeKind.Mesh) Candidates(b, a, sb, B, sa, A, margin, props, h, true);
            else if (sa.HasSolid && sb.Kind == ShapeKind.Mesh && sb.Verts.Length > 0) Candidates(b, a, sb, B, sa, A, margin, props, h, true);
            return true;
        }

        private static bool IsPolyhedral(CollisionShape s) => s.Kind == ShapeKind.Box || s.Kind == ShapeKind.ConvexHull || s.Kind == ShapeKind.Points;


        private static int Transform(CollisionShape s, SceneBody b, ref Vec3[] verts, ref Vec3[] normals, ref double[] offsets, out int planes)
        {
            if (verts.Length < s.Verts.Length) Array.Resize(ref verts, s.Verts.Length * 2);
            if (normals.Length < s.Planes.Length)
            {
                Array.Resize(ref normals, s.Planes.Length * 2);
                Array.Resize(ref offsets, s.Planes.Length * 2);
            }

            var q = b.Orientation;
            var x = b.Position;
            for (int i = 0; i < s.Verts.Length; i++) verts[i] = x + q.Rotate(s.Verts[i]);
            planes = s.Planes.Length;
            for (int i = 0; i < planes; i++)
            {
                var n = q.Rotate(s.Planes[i].Normal);
                normals[i] = n;
                offsets[i] = s.Planes[i].Offset + n.Dot(x);
            }

            return s.Verts.Length;
        }

        /// <summary>
        /// Convex polyhedra (boxes, hulls, chassis point clouds): separating-axis test over the
        /// face normals of both, then every vertex of either body that lies behind the reference
        /// face and within the other's side faces becomes a contact with that one normal. Face–face
        /// contact (stacking) therefore gets a consistent manifold even when edges coincide.
        /// </summary>
        private void PolyPoly(int a, int b, CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, double margin, in ContactProperties props, double h)
        {
            var nw = Narrow;
            nw.Between = double.PositiveInfinity;   // (what returns below has proved them further apart than matters)
            int nva = Transform(sa, A, ref nw.Va, ref nw.Na, ref nw.Oa, out int npa);
            int nvb = Transform(sb, B, ref nw.Vb, ref nw.Nb, ref nw.Ob, out int npb);
            double best = double.NegativeInfinity;
            var n = Vec3.UnitZ;
            // B's faces: axis from B to A along +n_B.
            for (int f = 0; f < npb; f++)
            {
                if (sb.FloorPlane[f]) continue;
                var nf = nw.Nb[f];
                double min = double.PositiveInfinity;
                for (int i = 0; i < nva; i++) min = Math.Min(min, nf.Dot(nw.Va[i]));
                double sep = min - nw.Ob[f];
                if (sep > margin) return;
                if (sb.Shared.Length > 0 && sb.Shared[f])
                {
                    if (sep > 0) return;   // [ince-dilim] it lies beyond, at the next piece of the part
                    continue;
                }

                if (sep > best)
                {
                    best = sep;
                    n = nf;
                }
            }

            double bestB = best, bestA = double.NegativeInfinity;
            Vec3 nB = n, nA = n;
            // A's faces: axis from B to A along −n_A (a small bias keeps B's faces on ties, e.g. resting on a static body).
            for (int f = 0; f < npa; f++)
            {
                if (sa.FloorPlane[f]) continue;
                var nf = nw.Na[f];
                double min = double.PositiveInfinity;
                for (int i = 0; i < nvb; i++) min = Math.Min(min, nf.Dot(nw.Vb[i]));
                double sep = min - nw.Oa[f];
                if (sep > margin) return;
                if (sa.Shared.Length > 0 && sa.Shared[f])
                {
                    if (sep > 0) return;   // [ince-dilim]
                    continue;
                }

                if (sep > bestA)
                {
                    bestA = sep;
                    nA = -nf;
                }

                if (sep > best + 1e-5)
                {
                    best = sep;
                    n = -nf;
                }
            }

            if (double.IsNegativeInfinity(best)) return;
            if (sa.Kind == ShapeKind.Box && sb.Kind == ShapeKind.Box)
            {
                bool edges = BoxEdges(a, b, sa, A, sb, B, margin, best, n, in props, h, out double edgesApart);
                bool apart = edgesApart > margin;
                nw.Between = Math.Max(best, edgesApart);
                if (edges || apart) return;
                // [simetri] a corner edge square on a corner edge, one box the other's mirror image: each one's face is as good a
                // normal as the other's, and either alone sent them off askew; between the two they part as they met
                if (Math.Abs(bestA - bestB) < 1e-9 && nA.Dot(nB) < 0.9999 && nA.Dot(nB) > 0 && BoxCorners(a, b, nva, nvb, (nA + nB).Normalized(), margin, in props, h)) return;
            }

            else if (best < -2e-5 && OnEdges(sa, A, sb, B, best)) return;   // [kenar-govde] NearestContact puts the contact where they meet

            double supB = double.NegativeInfinity, supA = double.PositiveInfinity;
            for (int i = 0; i < nvb; i++) supB = Math.Max(supB, n.Dot(nw.Vb[i]));
            for (int i = 0; i < nva; i++) supA = Math.Min(supA, n.Dot(nw.Va[i]));
            const double lateral = 5e-4;
            int first = nw.Count;
            for (int i = 0; i < nva; i++)
            {
                var v = nw.Va[i];
                double s = Gap(v, -n, nw.Nb, nw.Ob, npb, sb.FloorPlane, n.Dot(v) - supB, out bool over);
                if (!over || s >= margin || !WithinSides(v, n, nw.Nb, nw.Ob, npb, sb.FloorPlane, lateral)) continue;
                if (PastCut(sa, A, v, -n) || PastCut(sb, B, v - n * s, n)) continue;   // [ince-dilim]
                AddContact(a, b, v, n, s, i, props, 0, h);
            }

            DropBehind(first);
            int fromA = nw.Count;
            double same = Math.Min(1e-3, 0.1 * Math.Min(sa.LocalRadius, sb.LocalRadius));
            for (int i = 0; i < nvb; i++)
            {
                var u = nw.Vb[i];
                double s = Gap(u, n, nw.Na, nw.Oa, npa, sa.FloorPlane, supA - n.Dot(u), out bool over);
                if (!over || s >= margin || !WithinSides(u, n, nw.Na, nw.Oa, npa, sa.FloorPlane, lateral)) continue;
                bool duplicate = false;
                for (int c = first; c < fromA; c++)
                {
                    // [kucuk-parca] the same corner told by both, not a deeper one beside it: every corner of a 0.9 mm pin was within the
                    // millimetre once taken for the same, and the one 0.1 mm into a pallet was left out for another only touching it
                    // [duz-dizi] (along the face: across a gap of more than that the same corner was two, and a face of eight points was solved one by one)
                    var aside = _state[nw.Contacts[c].SA].X + nw.Contacts[c].RA - u;
                    if ((aside - n * aside.Dot(n)).LengthSquared < same * same && s > nw.Contacts[c].Sep - 5e-6)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate && !PastCut(sa, A, u + n * s, -n) && !PastCut(sb, B, u, n)) AddContact(a, b, u, n, s, (1 << 12) + i, props, 0, h, onB: true);   // [ince-dilim]
            }

            DropBehind(fromA);
            // [kutu-kirpma] two faces crossing like a plus sign (a door's tall narrow edge into a wide short stop, a Jenga
            // block across the one below) overlap in the middle of both: no corner of either is inside the other, so the
            // corners above made no contact and the bodies went through each other
            // [kayik-yigin] or, one a little aside of the other both ways, one corner of each inside the other: two points on a
            // diagonal, and a block set so on another tipped over them. Where the faces' overlap has more corners, they carry it.
            int corners = nw.Count - first;
            // (Four of one box's corners inside the other's face are its whole face: nothing to add.)
            bool boxes = sa.Kind == ShapeKind.Box && sb.Kind == ShapeKind.Box;
            if (npa > 0 && npb > 0 && !(boxes && (fromA - first >= 4 || nw.Count - fromA >= 4)))
            {
                int mid = nw.Count;
                if (boxes) BoxFaces(a, b, sa, A, sb, B, n, margin, in props, h);
                else PolyFaces(a, b, sa, sb, nva, npa, sa.FloorPlane, nvb, npb, sb.FloorPlane, n, margin, in props, h);   // Mechanics/PhysicsScene.FaceClip.cs
                int clipped = nw.Count - mid;
                // [kucuk-parca] or where it goes deeper than any corner: a pin wider than the pallet it rests on has no corner over it, and
                // the pallet's own, beside the pin, told of no more than a touch while the pin was 0.1 mm in
                double told = double.PositiveInfinity, across = double.PositiveInfinity;
                for (int c = first; c < mid; c++) told = Math.Min(told, nw.Contacts[c].Sep);
                for (int c = mid; c < nw.Count; c++) across = Math.Min(across, nw.Contacts[c].Sep);
                if (clipped > corners || clipped > 0 && across < told - 5e-6)
                {
                    if (corners > 0) Array.Copy(nw.Contacts, mid, nw.Contacts, first, clipped);
                    nw.Count = first + clipped;
                }
                else nw.Count = mid;
            }
        }

        /// <summary>
        /// Two boxes' contact where their furthest corners along <paramref name="n"/> (from b to a) meet: each corner of one's
        /// foremost edge that faces the other's, halfway across the gap. False when none does (the edges pass each other).
        /// </summary>
        private bool BoxCorners(int a, int b, int nva, int nvb, Vec3 n, double margin, in ContactProperties props, double h)
        {
            var nw = Narrow;
            double front = double.PositiveInfinity, back = double.NegativeInfinity;
            for (int i = 0; i < nva; i++) front = Math.Min(front, n.Dot(nw.Va[i]));
            for (int i = 0; i < nvb; i++) back = Math.Max(back, n.Dot(nw.Vb[i]));
            double gap = front - back;
            if (gap >= margin) return true;   // apart this way
            const double level = 1e-7, aside = 5e-4;
            int first = nw.Count;
            // a corner against the other's foremost corners: on one of them, or between two
            bool Faces(Vec3 p, Vec3[] v, int count, double at)
            {
                for (int i = 0; i < count; i++)
                {
                    if (Math.Abs(n.Dot(v[i]) - at) > level) continue;
                    for (int k = i; k < count; k++)
                    {
                        if (Math.Abs(n.Dot(v[k]) - at) > level) continue;
                        var d = v[k] - v[i];
                        double l2 = d.LengthSquared, t = l2 > 0 ? Math.Max(0, Math.Min(1, (p - v[i]).Dot(d) / l2)) : 0;
                        var off = p - (v[i] + d * t);
                        if ((off - n * n.Dot(off)).LengthSquared < aside * aside) return true;
                    }
                }

                return false;
            }

            for (int i = 0; i < nva; i++)
                if (Math.Abs(n.Dot(nw.Va[i]) - front) <= level && Faces(nw.Va[i], nw.Vb, nvb, back)) AddContact(a, b, nw.Va[i], n, gap, i, props, 0, h);
            int fromA = nw.Count;
            for (int i = 0; i < nvb; i++)
            {
                if (Math.Abs(n.Dot(nw.Vb[i]) - back) > level || !Faces(nw.Vb[i], nw.Va, nva, front)) continue;
                var at = nw.Vb[i] + n * (0.5 * gap);
                bool met = false;
                for (int c = first; c < fromA && !met; c++) met = (_state[nw.Contacts[c].SA].X + nw.Contacts[c].RA - at).LengthSquared < 1e-6;
                if (!met) AddContact(a, b, nw.Vb[i], n, gap, (1 << 12) + i, props, 0, h, onB: true);
            }

            return nw.Count > first;
        }

        /// <summary>
        /// [kutu-kirpma] Two boxes' contact by clipping: the face of the other box most against the reference face (the one
        /// <paramref name="n"/> is the normal of) clipped by the reference face's four side planes, every point left that is
        /// below the reference face (or within the margin) a contact. Run where the corners found none, so a box resting on a
        /// box keeps its corners' contacts as before.
        /// </summary>
        private void BoxFaces(int a, int b, CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, Vec3 n, double margin, in ContactProperties props, double h)
        {
            Vec3 Ax(Quat q, int k) => q.Rotate(k == 0 ? Vec3.UnitX : k == 1 ? Vec3.UnitY : Vec3.UnitZ);
            static double Half(Vec3 e, int k) => k == 0 ? e.X : k == 1 ? e.Y : e.Z;
            int Most(Quat q, Vec3 d)
            {
                int best = 0;
                for (int k = 1; k < 3; k++)
                    if (Math.Abs(d.Dot(Ax(q, k))) > Math.Abs(d.Dot(Ax(q, best)))) best = k;
                return best;
            }

            var qa = A.Orientation;
            var qb = B.Orientation;
            int ka = Most(qa, n), kb = Most(qb, n);
            bool refB = Math.Abs(n.Dot(Ax(qb, kb))) >= Math.Abs(n.Dot(Ax(qa, ka))) - 1e-9;
            var R = refB ? B : A;
            var I = refB ? A : B;
            var qr = refB ? qb : qa;
            var qi = refB ? qa : qb;
            var hr = (refB ? sb : sa).HalfExtents;
            var hi = (refB ? sa : sb).HalfExtents;
            int kr = refB ? kb : ka;
            var outward = refB ? n : -n;   // the reference face's normal, towards the other box
            var er = Ax(qr, kr);
            var faceR = R.Position + er * (Math.Sign(outward.Dot(er)) * Half(hr, kr));
            int ur = (kr + 1) % 3, vr = (kr + 2) % 3;
            // the incident face: the other box's face whose normal is most against the reference face's
            int ki = Most(qi, outward);
            var ei = Ax(qi, ki);
            var faceI = I.Position + ei * (-Math.Sign(outward.Dot(ei)) * Half(hi, ki));
            var ui = Ax(qi, (ki + 1) % 3) * Half(hi, (ki + 1) % 3);
            var vi = Ax(qi, (ki + 2) % 3) * Half(hi, (ki + 2) % 3);
            Span<Vec3> poly = stackalloc Vec3[16];
            Span<Vec3> next = stackalloc Vec3[16];
            poly[0] = faceI + ui + vi;
            poly[1] = faceI - ui + vi;
            poly[2] = faceI - ui - vi;
            poly[3] = faceI + ui - vi;
            int count = 4;
            for (int side = 0; side < 4 && count > 0; side++)
            {
                var d = Ax(qr, side < 2 ? ur : vr) * (side % 2 == 0 ? 1 : -1);
                double limit = Half(hr, side < 2 ? ur : vr) + d.Dot(R.Position);
                int m = 0;
                for (int i = 0; i < count; i++)
                {
                    var p = poly[i];
                    var q = poly[(i + 1) % count];
                    double fp = d.Dot(p) - limit, fq = d.Dot(q) - limit;
                    if (fp <= OnTheLine) next[m++] = p;   // [ayni-kenar] Mechanics/PhysicsScene.FaceClip.cs
                    if (Math.Min(fp, fq) < -OnTheLine && Math.Max(fp, fq) > OnTheLine) next[m++] = p + (q - p) * (fp / (fp - fq));
                }

                count = m;
                for (int i = 0; i < count; i++) poly[i] = next[i];
            }

            for (int i = 0; i < count; i++)
            {
                double sep = outward.Dot(poly[i] - faceR);
                if (sep < margin) AddContact(a, b, poly[i], n, sep, (1 << 10) + i, props, 0, h, onB: !refB);
            }
        }

        /// <summary>
        /// [hf-lab] Two boxes edge across edge: the nine axes across an edge of each, as the face normals are. A face's axis
        /// alone missed a long thin bar crossing a plate's side edge: its corners were all outside the plate (one end above,
        /// the other past the side), no corner made a contact, and the bar fell through a 20 mm plate at 1 m/s (the random
        /// physics laboratory's seeds 45 and 83). An edge axis that separates them means no contact; one clearly shallower
        /// than every face's makes one contact between the two edges' nearest points. Faces resting on faces keep theirs:
        /// there an edge axis is a face normal again, and a face wins a tie. True when the edges made the contact.
        /// </summary>
        private bool BoxEdges(int a, int b, CollisionShape sa, SceneBody A, CollisionShape sb, SceneBody B, double margin, double bestFace, Vec3 face,
            in ContactProperties props, double h, out double apart)
        {
            apart = double.NegativeInfinity;
            var qa = A.Orientation;
            var qb = B.Orientation;
            var ha = sa.HalfExtents;
            var hb = sb.HalfExtents;
            Vec3 ea0 = qa.Rotate(Vec3.UnitX), ea1 = qa.Rotate(Vec3.UnitY), ea2 = qa.Rotate(Vec3.UnitZ);
            Vec3 eb0 = qb.Rotate(Vec3.UnitX), eb1 = qb.Rotate(Vec3.UnitY), eb2 = qb.Rotate(Vec3.UnitZ);
            Vec3 EA(int k) => k == 0 ? ea0 : k == 1 ? ea1 : ea2;
            Vec3 EB(int k) => k == 0 ? eb0 : k == 1 ? eb1 : eb2;
            double HA(int k) => k == 0 ? ha.X : k == 1 ? ha.Y : ha.Z;
            double HB(int k) => k == 0 ? hb.X : k == 1 ? hb.Y : hb.Z;
            var between = A.Position - B.Position;
            double best = double.NegativeInfinity;
            var n = Vec3.UnitZ;
            int ia = -1, ib = -1;
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                var axis = EA(i).Cross(EB(j));
                double len = axis.Length;
                if (len < 1e-6) continue;   // parallel edges: a face's axis already
                axis /= len;
                if (axis.Dot(between) < 0) axis = -axis;   // from B to A, as the faces' normals
                double ra = 0, rb = 0;
                for (int k = 0; k < 3; k++)
                {
                    ra += Math.Abs(axis.Dot(EA(k))) * HA(k);
                    rb += Math.Abs(axis.Dot(EB(k))) * HB(k);
                }

                double sep = axis.Dot(between) - ra - rb;
                apart = Math.Max(apart, sep);
                if (sep > margin) return false;
                if (sep > best)
                {
                    best = sep;
                    n = axis;
                    ia = i;
                    ib = j;
                }
            }

            // only an edge clearly shallower than every face: a tie is a face resting on a face
            // (one that looks nearly the way the face does is the face's own side, met at both its ends; one that looks another way is not [kacan-temas]: boxes of 3 mm 0.04 mm in
            // each other by their edges were told to be 0.13 mm in by a face, 64 degrees off, and parted that way)
            double small = Math.Min(sa.LocalRadius, sb.LocalRadius), clear = n.Dot(face) > 0.98 ? Math.Min(1e-4, 5e-3 * small) : Math.Min(2e-5, 1e-3 * small);
            if (ia < 0 || best <= bestFace + Math.Max(clear, 0.05 * Math.Abs(bestFace))) return false;
            // A's edge deepest towards B (least along n), B's deepest towards A (most along n)
            var ca = A.Position;
            var cb = B.Position;
            for (int k = 0; k < 3; k++)
            {
                if (k != ia) ca -= EA(k) * (Math.Sign(n.Dot(EA(k))) * HA(k));
                if (k != ib) cb += EB(k) * (Math.Sign(n.Dot(EB(k))) * HB(k));
            }

            // the nearest points of the two edges (segments)
            Vec3 da = EA(ia), db = EB(ib);
            double la = HA(ia), lb = HB(ib);
            var r = ca - cb;
            double d = da.Dot(db), e = da.Dot(r), f = db.Dot(r), den = 1 - d * d;
            double s = den > 1e-12 ? (d * f - e) / den : 0;
            s = Math.Max(-la, Math.Min(la, s));
            double t = Math.Max(-lb, Math.Min(lb, d * s + f));
            s = Math.Max(-la, Math.Min(la, d * t - e));
            var pa = ca + da * s;
            var pb = cb + db * t;
            double gap = n.Dot(pa - pb);
            if (gap >= margin) return false;
            AddContact(a, b, pa, n, gap, (1 << 11) + ia * 3 + ib, props, 0, h);
            return true;
        }

        /// <summary>
        /// [phys] How far a corner is from the other convex body along <paramref name="dir"/> (negative inside it): the ray
        /// from the corner enters the body through the facing plane it crosses last. It was the gap to the body's farthest
        /// corner, which on a tilted interface lies up to a face width × the tilt from the face actually above the point:
        /// that phantom penetration propped a leaning block up at its high side (and, pushed out, tipped it further), so a
        /// twenty-block stack swayed for good. A body without face planes keeps <paramref name="fallback"/>.
        /// [bos-isin] The ray has to come out of the body after it went in (<paramref name="over"/>): one that passes beside it crosses the
        /// facing planes too, but leaves it first. The corner of a floor 26 cm from a wedge hovering 0.6 mm above it was told to be 13 mm
        /// inside the wedge, between two of its slanted faces drawn on, and turned it round.
        /// </summary>
        private static double Gap(Vec3 p, Vec3 dir, Vec3[] normals, double[] offsets, int count, bool[] floor, double fallback, out bool over)
        {
            double gap = double.NegativeInfinity, leaves = double.PositiveInfinity;
            for (int f = 0; f < count; f++)
            {
                if (floor.Length > f && floor[f]) continue;
                double c = -normals[f].Dot(dir);   // the plane faces the corner when the ray runs into it
                if (Math.Abs(c) < 0.05) continue;
                double t = (normals[f].Dot(p) - offsets[f]) / c;
                if (c < 0) leaves = Math.Min(leaves, t);
                else if (t > gap) gap = t;
            }

            over = gap <= leaves + 1e-3;   // (a corner on an edge may be a little off it, as WithinSides lets it)
            return double.IsNegativeInfinity(gap) ? fallback : gap;
        }

        private static bool WithinSides(Vec3 p, Vec3 axis, Vec3[] normals, double[] offsets, int count, bool[] floor, double tol)
        {
            if (count == 0) return true;
            for (int f = 0; f < count; f++)
            {
                if (floor[f]) continue;
                var nf = normals[f];
                if (Math.Abs(nf.Dot(axis)) > 0.95) continue;
                if (nf.Dot(p) - offsets[f] > tol) return false;
            }

            return true;
        }

        /// <summary>Contact candidates of body i (shape si) against the solid of body k; flip = normals reversed (i is the "B" side).</summary>
        private void Candidates(int i, int k, CollisionShape si, SceneBody bi, CollisionShape sk, SceneBody bk, double margin, in ContactProperties props, double h, bool flip)
        {
            var nw = Narrow;
            var xi = bi.Position;
            var qi = bi.Orientation;
            var xk = bk.Position;
            var qk = bk.Orientation;
            int featureBase = flip ? 1 << 12 : 0;
            var centre = xi + qi.Rotate(si.LocalCentre);
            if (si.Kind == ShapeKind.Cylinder)
            {
                si.Stands(xi, qi, out var xo, out var qo);   // its middle, its axle along z
                sk.Stands(xk, qk, out var xs, out var qs);
                // Direction from the cylinder into the other solid.
                Vec3 dirW;
                double deep = 0;
                if (sk.Planes.Length > 0 && sk.Kind != ShapeKind.Mesh)
                {
                    // Separating-axis test over the other solid's faces.
                    double best = double.NegativeInfinity;
                    var bn = Vec3.UnitZ;
                    for (int f = 0; f < sk.Planes.Length; f++)
                    {
                        if (sk.FloorPlane.Length > f && sk.FloorPlane[f]) continue;
                        var nW = qk.Rotate(sk.Planes[f].Normal);
                        var sup = xi + qi.Rotate(si.Support(qi.InverseRotate(-nW)));
                        double d = sk.Planes[f].Distance(qk.InverseRotate(sup - xk));
                        if (sk.Shared.Length > 0 && sk.Shared[f])
                        {
                            if (d > 0) return;   // [ince-dilim] it lies beyond, at the next piece of the part
                            continue;
                        }

                        if (d > best)
                        {
                            best = d;
                            bn = nW;
                        }
                    }

                    if (best >= margin || double.IsNegativeInfinity(best)) return;
                    dirW = -bn;
                    deep = best;
                }
                else if (sk.Kind == ShapeKind.Mesh)
                {
                    if (!sk.SignedDistance(qk.InverseRotate(xo - xk), si.BoundingRadius + margin, out _, out var nm)) return;
                    dirW = -qk.Rotate(nm);
                }
                else if (sk.Kind == ShapeKind.Cylinder)
                {
                    // [kose-yeri] Another cylinder has two ends and a side: towards the one that parts them most. Towards its middle, the rim looked at was the one nearest that, not the
                    // lowest: a cylinder leaning on a disc beside the disc's middle was held up 3 mm from its corner, and tipped 15 % too slowly.
                    var axis = qs.Rotate(Vec3.UnitZ);
                    var from = xo - xs;
                    double up = axis.Dot(from), theirs = Math.Abs(sk.EndOf(up >= 0).Z);
                    if (up < 0) (axis, up) = (-axis, -up);
                    var aside = from - axis * up;
                    double away = aside.Length;
                    if (si.Rings != null) up = axis.Dot(xi - xs);   // (what is furthest is told from its body's origin)
                    double end = up + axis.Dot(qi.Rotate(si.Support(qi.InverseRotate(-axis)))) - theirs, beside = double.NegativeInfinity;
                    if (away > 1e-9)
                    {
                        aside /= away;
                        if (si.Rings != null) away = aside.Dot(xi - xs);
                        beside = away + aside.Dot(qi.Rotate(si.Support(qi.InverseRotate(-aside)))) - sk.Radius;
                    }

                    if (Math.Max(end, beside) >= margin) return;
                    dirW = end >= beside ? -axis : -aside;
                }
                else
                {
                    dirW = (xk - xi).Normalized();
                }

                var dl = qo.InverseRotate(dirW);
                int nc = si.CylinderCandidates(dl, nw.Candidates);
                bool support = Math.Sqrt(dl.X * dl.X + dl.Y * dl.Y) > 1e-6;
                var tread = new TreadPoints();
                int besideLowest = si.BesideLowest(dl, out int lowest);
                var under = Vec3.Zero;   // the lowest one's normal, once it is there
                for (int c = 0; c < nc; c++)
                {
                    var p = xo + qo.Rotate(nw.Candidates[c]);
                    if (!Facing(si, xi, qi, sk, xk, qk, p, centre, margin, out double d, out var n)) continue;
                    // [kenar-yani] apart, what it meets lies the way its own surface looks there: straight out from its side, out or past
                    // its end at a rim. The middle of a pin's side coming down to a hole's rim 0.1 mm beside it was held up by the
                    // corner under it, which that point is not the nearest to (the corner's own contact, below, is).
                    if (d > 0 && (sk.Planes.Length > 0 || sk.Kind == ShapeKind.Cylinder))
                    {
                        double up = -qo.InverseRotate(n).Z, z = nw.Candidates[c].Z;
                        if (z == 0 ? Math.Abs(up) > 0.2 : up * Math.Sign(z) < -0.2) continue;
                    }

                    if (c == besideLowest && n.Dot(under) > 0.999) continue;
                    if (c == lowest) under = n;
                    if (support && c < CollisionShape.TreadPoints)
                    {
                        tread.Add(p, flip ? -n : n, d, featureBase + c, props);   // [phys] the tread shares one patch
                        continue;
                    }

                    if (flip) AddContact(k, i, p, -n, d, featureBase + c, props, 0, h, onB: true);
                    else AddContact(i, k, p, n, d, featureBase + c, props, 0, h);
                }

                if (flip) AddTread(k, i, ref tread, si.Radius, si.HalfHeight, featureBase, h, roundB: true);
                else AddTread(i, k, ref tread, si.Radius, si.HalfHeight, featureBase, h);
                // [kenar-govde] (its side against an edge is no end in a face: a cylinder lying against a step's corner was told to have its
                // end 6 mm in the face round that corner, and thrown out of it)
                if (deep < -2e-4 && OnEdges(si, bi, sk, bk, deep)) return;
                RimCrossings(i, k, si, xo, qo, sk, xs, qs, dirW, margin, props, h, flip, featureBase);   // [tepe-kenar] Mechanics/PhysicsScene.RimClip.cs
                return;
            }

            if (sk.Kind == ShapeKind.Cylinder || sk.Kind == ShapeKind.Mesh || sk.Kind == ShapeKind.Box || sk.Planes.Length > 0)
            {
                var verts = si.Verts;
                // Quick reject against the other's bounding sphere.
                double rk = sk.BoundingRadius + margin;
                for (int c = 0; c < verts.Length; c++)
                {
                    var p = xi + qi.Rotate(verts[c]);
                    var local = qk.InverseRotate(p - xk);
                    if (sk.Kind != ShapeKind.Mesh && local.LengthSquared > rk * rk) continue;
                    if (!Facing(si, xi, qi, sk, xk, qk, p, centre, margin, out double d, out var n)) continue;
                    if (si.Shared.Length > 0 && si.PastCut(verts[c], qi.InverseRotate(-n))) continue;   // [ince-dilim]
                    if (flip) AddContact(k, i, p, -n, d, featureBase + c, props, 0, h, onB: true);
                    else AddContact(i, k, p, n, d, featureBase + c, props, 0, h);
                }
            }
        }

        /// <summary>
        /// [alt-kenar] How far a point <paramref name="p"/> of a convex body's surface is from another solid, and that solid's normal
        /// there, towards the body. Where the point is on an edge of the solid two of its faces are as near: the lower rim of a
        /// cylinder by a wall, both standing on the floor, was given the wall's underside, its line of contact leaned 26 degrees, and
        /// it would not roll along the wall. A face that looks away from the body's middle is not the one it meets: the point is asked
        /// again a thousandth nearer the middle, and left out where that meets none (a corner grazing an edge). A point deeper than
        /// a step's way has come there by being put there: it is met by the face the whole body is the least way into (a disc set
        /// 12 mm into a 20 mm ramp has its rim nearer the ramp's underside).
        /// </summary>
        private static bool Facing(CollisionShape si, Vec3 xi, Quat qi, CollisionShape sk, Vec3 xk, Quat qk, Vec3 p, Vec3 centre, double margin, out double d, out Vec3 n)
        {
            n = default;
            if (!sk.SignedDistance(qk.InverseRotate(p - xk), margin, out d, out var nl, cuts: true) || d >= margin) return false;
            n = qk.Rotate(nl);
            if (n.Dot(centre - p) > 0 || sk.Kind == ShapeKind.Mesh) return true;   // (a mesh has an inside and folds)
            if (d > -margin)
            {
                var step = (centre - p) * 1e-3;
                if (!sk.SignedDistance(qk.InverseRotate(p + step - xk), margin, out d, out nl, cuts: true)) return false;
                n = qk.Rotate(nl);
                d -= n.Dot(step);
                return d < margin && n.Dot(step) > 0;
            }

            double least = double.NegativeInfinity;
            var first = n;
            double at = d;
            void Try(Vec3 normal, double offset, ref double depth, ref Vec3 face)
            {
                double into = normal.Dot(xi + qi.Rotate(si.Support(qi.InverseRotate(-normal)))) - offset;
                if (into <= least) return;
                least = into;
                face = normal;
                depth = normal.Dot(p) - offset;
            }

            if (sk.Kind == ShapeKind.Cylinder)
            {
                sk.Stands(xk, qk, out var xs, out var qs);
                var axis = qs.Rotate(Vec3.UnitZ);
                double up = axis.Dot(xs);
                Try(axis, up + sk.EndOf(true).Z, ref at, ref first);
                Try(-axis, -sk.EndOf(false).Z - up, ref at, ref first);
                var out1 = centre - xs;
                out1 -= axis * axis.Dot(out1);
                double far = out1.Length;
                if (far > 1e-9)
                {
                    out1 /= far;
                    Try(out1, out1.Dot(xs) + sk.Radius, ref at, ref first);
                    for (int r = 0; sk.Rings is { } rings && r + 1 < rings.Length; r++)
                    {
                        if (rings[r].R == rings[r + 1].R) continue;
                        double dz = rings[r + 1].Z - rings[r].Z, dr = rings[r + 1].R - rings[r].R, along = Math.Sqrt(dz * dz + dr * dr);
                        var slope = out1 * (dz / along) - axis * (dr / along);
                        Try(slope, slope.Dot(xs) + (rings[r].R * dz - rings[r].Z * dr) / along, ref at, ref first);
                    }
                }
            }
            else
            {
                for (int f = 0; f < sk.Planes.Length; f++)
                {
                    if (sk.FloorPlane.Length > f && sk.FloorPlane[f] || sk.Shared.Length > 0 && sk.Shared[f]) continue;
                    var normal = qk.Rotate(sk.Planes[f].Normal);
                    Try(normal, normal.Dot(xk) - sk.Planes[f].Distance(Vec3.Zero), ref at, ref first);
                }
            }

            (d, n) = (at, first);
            return d < margin;
        }

        /// <summary>
        /// A contact of body <paramref name="a"/> on <paramref name="b"/> (−1: the ground) at <paramref name="p"/>, a point of a's
        /// surface (of b's when <paramref name="onB"/>), along <paramref name="n"/> (from b to a), <paramref name="sep"/> apart.
        /// Between two moving bodies it is put halfway across the gap: they are met a substep ahead, up to a substep's travel
        /// apart, and a point on one's surface stood that much further from the other's centre. Two like balls rolling at each
        /// other then rubbed (their surfaces move alike where they meet, but not a gap away) and parted 4 % unlike.
        /// </summary>
        /// <summary>
        /// A contact's name from one substep to the next: its bodies, its pair of pieces and its place on them. [temas-adi] The pieces' part had
        /// eight bits: in a body of more than 255 pieces, or between two hollow ones, contacts far from each other had one name and began
        /// with each other's forces. Where it does not fit, the pieces are mixed into the whole of it.
        /// </summary>
        private static long ContactKey(int a, int b, int pieces, int feature)
        {
            long key = ((long)(a + 1) << 42) | ((long)(b + 2) << 21) | (uint)((feature + pieces) & 0x1FFFFF);
            uint above = (uint)pieces >> 21;
            return above == 0 ? key : key ^ (long)((above * 0x9E3779B97F4A7C15UL) & ~0x1FFFFFUL);
        }

        private void AddContact(int a, int b, Vec3 p, Vec3 n, double sep, int feature, in ContactProperties props, double rollRadius, double h, bool onB = false)
        {
            var nw = Narrow;
            if (nw.Count == nw.Contacts.Length) Array.Resize(ref nw.Contacts, nw.Contacts.Length * 2);
            ref var c = ref nw.Contacts[nw.Count++];
            c.A = a;
            c.B = b;
            long key = ContactKey(a, b, nw.FeatureBase, feature);
            a = SolverIndex(a);   // [weld] the contact acts on the welded group, from its centre of mass
            b = SolverIndex(b);
            c.SA = a;
            c.SB = b;
            ref var sa = ref _state[a];
            if (b >= 0 && sa.InvMass > 0 && _state[b].InvMass > 0) p += n * (onB ? 0.5 * sep : -0.5 * sep);   // [simetri]
            c.N = n;
            c.Sep = sep;
            c.RA = p - sa.X;
            double k = sa.InvMass;
            var rnA = c.RA.Cross(n);
            k += rnA.Dot(sa.InvI * rnA);
            var dv = sa.V + sa.W.Cross(c.RA);
            var dv0 = sa.V0 + sa.W0.Cross(c.RA);
            Mat3 invIB = Mat3.Zero;
            double invMB = 0;
            if (b >= 0)
            {
                ref var sb = ref _state[b];
                c.RB = p - sb.X;
                var rnB = c.RB.Cross(n);
                k += sb.InvMass + rnB.Dot(sb.InvI * rnB);
                dv -= sb.V + sb.W.Cross(c.RB);
                dv0 -= sb.V0 + sb.W0.Cross(c.RB);
                invIB = sb.InvI;
                invMB = sb.InvMass;
            }
            else
            {
                c.RB = Vec3.Zero;
            }

            c.MassN = k > 0 ? 1 / k : 0;
            c.MassG = 0;
            double vn = dv.Dot(n);
            var vt = dv - n * vn;
            double vtl = vt.Length;
            c.T1 = vtl > 1e-9 ? vt / vtl : n.AnyPerpendicular();
            c.T2 = n.Cross(c.T1);
            AlongRoller(ref c);   // [rulo-cekisi]
            c.MassT1 = TangentMass(sa.InvMass, sa.InvI, c.RA, invMB, invIB, c.RB, c.T1, b >= 0);
            c.MassT2 = TangentMass(sa.InvMass, sa.InvI, c.RA, invMB, invIB, c.RB, c.T2, b >= 0);
            // [phys] Sticking or sliding is the motion at the start of the substep. What this substep's forces add (gravity
            // down a slope, a push) is what static friction is there to cancel, so it must not decide it: judged after
            // them, a box a slope holds slipped as soon as the step was long enough for gravity to add StickVelocity.
            // [d2-8] The Stribeck curve from the static to the kinetic as it slides (it switched at the stick speed);
            // [surtunme-ayrinti] the pair's own speed, exponent and viscous term where it has them
            c.Mu = props.FrictionAt(c.Drag > 0 ? Math.Abs(dv0.Dot(c.T1)) : (dv0 - n * dv0.Dot(n)).Length, StickVelocity);
            c.Wet = props.WetFactor;   // [f-islak-surtunme]
            c.E = props.Restitution;
            // [cift-itis] what a strong push (a magnet's tens of newtons on a gram) gave in this very substep is no approach to
            // bounce from: two magnets held together were struck anew, and bounced, every substep
            double vnBefore = dv0.Dot(n);
            c.Vn0 = c.VnMet = vn < vnBefore - 2 * Gravity.Length * h - 1e-3 ? vnBefore : vn;
            c.Dv0 = dv;
            c.Dw0 = sa.W - (b >= 0 ? _state[b].W : Vec3.Zero);
            c.Crr = props.RollingResistance;
            c.RollR = rollRadius;
            c.Stiff = props.Stiffness;
            c.Firm = Bodies[c.A].Seams != 0 || c.B >= 0 && Bodies[c.B].Seams != 0;
            c.Rolling = rollRadius > 0 && c.Crr > 0 && !(c.Drag > 0);   // (a free roller's is in its drag)
            if (c.Rolling)
            {
                var invI = sa.InvI + invIB;
                double r1 = c.T1.Dot(invI * c.T1), r2 = c.T2.Dot(invI * c.T2);
                c.MassR1 = r1 > 0 ? 1 / r1 : 0;
                c.MassR2 = r2 > 0 ? 1 / r2 : 0;
            }
            else c.MassR1 = c.MassR2 = 0;   // [eski-deger] (what was in its place before may have rolled)

            SetupSpin(ref c, sa.InvI, invIB, props, rollRadius); // [phys]
            if (c.Drag > 0) c.SpinR = 0;
            c.In = c.Runs = Vec3.Zero;
            c.Nearer = 0;
            c.TreadFirst = 0;
            c.TreadCount = 0;
            c.RoundB = false;
            c.MaxPn = 0;
            c.Film = 0;   // [f-sikisma-filmi]
            c.Ahead = false;
            c.Far = false;
            c.Key = key;
            double began = BeganOf(c.A, c.B);   // [agir-yuk]
            c.Began = double.IsPositiveInfinity(began) ? Math.Max(0, -c.Sep) : began;
            c.Gentle = c.Began > BuiltIn;   // [ic-ice]
            c.Borne = c.Carried = c.Struck = 0;
            if (_warm.TryGetValue(c.Key, out var ws))
            {
                c.Borne = ws.Borne;
                ws = ws.In(_h);
                c.Pn = ws.Pn;
                c.Carried = Math.Min(ws.Pn, ws.Carried * (1 + _h / CarriedWithin) + c.MassN * SpringGives);   // [sikisan-parca]
                (c.Struck, c.StruckAt) = (ws.Struck, ws.StruckAt);   // [sikisan-enerji] Mechanics/PhysicsScene.LooseBlows.cs
                c.Pt1 = c.Mu > 0 ? ws.Pt.Dot(c.T1) : 0;   // (friction switched off since: none is left)
                c.Pt2 = c.Mu > 0 ? ws.Pt.Dot(c.T2) : 0;
                c.Pr1 = c.Rolling ? ws.Pr.Dot(c.T1) : 0;
                c.Pr2 = c.Rolling ? ws.Pr.Dot(c.T2) : 0;
                c.Ps = c.SpinR > 0 ? ws.Ps : 0; // [phys]
            }
            else
            {
                c.Pn = c.Pt1 = c.Pt2 = c.Pr1 = c.Pr2 = 0;
                c.Ps = 0; // [phys]
            }

            c.Firm &= c.Began <= BuiltIn;   // [esnek-temas] built into each other, they part gently
        }

        private static double TangentMass(double invMA, Mat3 invIA, Vec3 rA, double invMB, Mat3 invIB, Vec3 rB, Vec3 t, bool hasB)
        {
            var ra = rA.Cross(t);
            double k = invMA + ra.Dot(invIA * ra);
            if (hasB)
            {
                var rb = rB.Cross(t);
                k += invMB + rb.Dot(invIB * rb);
            }

            return k > 0 ? 1 / k : 0;
        }

        // ================================================================== contact solver

        private void ApplyImpulse(int a, int b, Vec3 rA, Vec3 rB, Vec3 p)
        {
            GiveImpulse(a, b, rA, rB, p);
            if (!_answers) return;
            Hand(a, p, rA.Cross(p));   // [zincir-yanit] and what their joints pass on (Mechanics/PhysicsScene.ChainAnswers.cs)
            Hand(b, -p, -rB.Cross(p));
        }

        /// <summary>An impulse at a contact, to its two bodies alone.</summary>
        private void GiveImpulse(int a, int b, Vec3 rA, Vec3 rB, Vec3 p)
        {
            ref var sa = ref _state[a];
            sa.V += p * sa.InvMass;
            sa.W += sa.InvI * rA.Cross(p);
            if (b >= 0)
            {
                ref var sb = ref _state[b];
                sb.V -= p * sb.InvMass;
                sb.W -= sb.InvI * rB.Cross(p);
                if (sb.InvMass == 0) FromGround(a, p, rA.Cross(p));   // [enerji-momentum]
                else if (sa.InvMass == 0) FromGround(b, -p, -rB.Cross(p));
            }
            else FromGround(a, p, rA.Cross(p));
        }

        private void ApplyAngular(int a, int b, Vec3 l)
        {
            GiveAngular(a, b, l);
            if (!_answers) return;
            Hand(a, Vec3.Zero, l);
            Hand(b, Vec3.Zero, -l);
        }

        private void GiveAngular(int a, int b, Vec3 l)
        {
            ref var sa = ref _state[a];
            sa.W += sa.InvI * l;
            if (b >= 0)
            {
                ref var sb = ref _state[b];
                sb.W -= sb.InvI * l;
                if (sb.InvMass == 0) FromGround(a, Vec3.Zero, l);   // [enerji-momentum]
                else if (sa.InvMass == 0) FromGround(b, Vec3.Zero, -l);
            }
            else FromGround(a, Vec3.Zero, l);
        }

        private Vec3 RelativeVelocity(in Contact c)
        {
            ref var sa = ref _state[c.SA];
            var v = sa.V + sa.W.Cross(c.RA);
            if (c.B >= 0)
            {
                ref var sb = ref _state[c.SB];
                v -= sb.V + sb.W.Cross(c.RB);
            }

            return v;
        }

        /// <summary>
        /// [lab-mekanizma] How this substep's forces and torques (a motor's, the weight, a spring's) part each joint's two sides, before
        /// the solve. What holds them is held rigidly, as what bends the anchors onto their arcs is: it is known, and the soft
        /// step's give is for what is not. Left in the give, a joint opened by its parts' free acceleration over (2π·240 Hz)²:
        /// 4 µm under a hanging weight, whatever it weighed, and 0.4 mm at both ends of a light crank on a strong motor.
        /// </summary>
        private void NotePushes()
        {
            for (int t = 0; t < _pointCount; t++)
            {
                ref var pr = ref _points[t];
                ref var c = ref _state[pr.C];
                pr.Pushed = c.V - c.V0 + SpunUp(pr.C).Cross(pr.RC);
                if (pr.P < 0) continue;
                ref var p = ref _state[pr.P];
                pr.Pushed -= p.V - p.V0 + SpunUp(pr.P).Cross(pr.RP);
            }

            for (int t = 0; t < _rowCount; t++)
            {
                ref var r = ref _rows[t];
                if (r.Type != RowType.Equality || r.C < 0) continue;
                ref var c = ref _state[r.C];
                r.Pushed = r.LC.Dot(c.V - c.V0) + r.AC.Dot(SpunUp(r.C));
                if (r.P < 0) continue;
                ref var p = ref _state[r.P];
                r.Pushed += r.LP.Dot(p.V - p.V0) + r.AP.Dot(SpunUp(r.P));
            }

            _heldRows = _rowCount;   // the joints' own: a wire's and a held speed's come after them
        }

        /// <summary>The spin a body's torques gave it this substep. Its gyroscopic term is no torque: a top at 600 rad/s turns by its own momentum (PhysicsScene.FreeSpin.cs).</summary>
        private Vec3 SpunUp(int i) => (double.IsNaN(_freeSpin[i].X) ? _state[i].W : _freeSpin[i]) - _state[i].W0;

        /// <summary>The impulses of the last substep applied again (island <paramref name="k"/>'s constraints, or all: −1).</summary>
        private void WarmStart(int k = -1)
        {
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            for (int t = cf; t < ct; t++)
            {
                ref var c = ref _contacts[ci == null ? t : ci[t]];
                // (a couple alone is given too: left out, and taken back as the point bore nothing, it turned a splinter by 170 rad/s for nothing)
                if (c.Pn == 0 && c.Pt1 == 0 && c.Pt2 == 0 && c.Pr1 == 0 && c.Pr2 == 0 && c.Ps == 0) continue;
                GiveImpulse(c.SA, c.SB, c.RA, c.RB, c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2);
                if (c.In.LengthSquared > 0) GiveAngular(c.SA, c.SB, FrictionCouple(in c));   // [yuz-surtunme]
                if (c.Rolling && (c.Pr1 != 0 || c.Pr2 != 0)) GiveAngular(c.SA, c.SB, c.T1 * c.Pr1 + c.T2 * c.Pr2);
                if (c.Ps != 0) GiveAngular(c.SA, c.SB, c.N * c.Ps); // [phys]
            }

            var (pf, pt, pi) = IslandRange(k, _pointCount, _islPointStart, _islPointIndex);
            for (int t = pf; t < pt; t++)
            {
                ref var pr = ref _points[pi == null ? t : pi[t]];
                var j = Joints[pr.Joint];
                ApplyJointImpulse(pr.P, pr.C, pr.RP, pr.RC, j.PointImpulse);
                j.PointCoupled = Vec3.Zero;
            }

            var (rf, rt, ri) = IslandRange(k, _rowCount, _islRowStart, _islRowIndex);
            for (int t = rf; t < rt; t++)
            {
                ref var r = ref _rows[ri == null ? t : ri[t]];
                double imp = RowImpulse(r);
                r.Acc = imp;   // [solver] the row carries it through the passes
                if (imp != 0) ApplyRow(ref r, imp);
                if (imp != 0 && r.PointPlus1 > 0) Joints[r.Joint].PointCoupled -= _points[r.PointPlus1 - 1].Mass * r.U * imp;
            }
        }

        private void SolveContacts(bool useBias, double biasRate, double massScale, double impulseScale, double h, bool relax, int k = -1)
        {
            double invH = 1 / h;
            var (cf, ct, ci) = IslandRange(k, _contactCount, _islContactStart, _islContactIndex);
            if (_answers)
                for (int c = 0; c < _jointChainCount; c++)
                    if (_jointChains[c].TouchCount > 0 && (k < 0 || _jointChains[c].Island == k))
                        SolveChainRows(_jointChains[c], true, Iterations, useBias, biasRate, massScale, impulseScale, invH, relax);   // [zincir-satir]
            for (int t = cf; t < ct; t++)
            {
                if (_answers && _touchOf[ci == null ? t : ci[t]] >= 0) continue;
                if (_stackCount > 0)
                {
                    // [dr-kutle-orani] a stack's normals and then its friction all together at the first of its points a pass
                    // meets, each point's rolling and spin at its turn (Mechanics/PhysicsScene.ContactStacks.cs)
                    int idx = ci == null ? t : ci[t];
                    int sk = _stackOf[idx];
                    if (sk >= 0)
                    {
                        var st = _stackPool[sk];
                        if (st.Left == 0)
                        {
                            if (SolveStack(st, useBias, biasRate, massScale > 0 ? impulseScale / massScale : 0, invH, relax)) st.Left = st.N;
                            else TakeApart(st);
                        }

                        if (st.Left > 0)
                        {
                            st.Left--;
                            RollAndSpin(ref _contacts[idx]);   // a stack's points have no squeeze film
                            continue;
                        }
                    }
                }

                // [symmetric] a patch's normals together, then each point's friction (Mechanics/PhysicsScene.Patches.cs); a
                // patch the block solve leaves, point by point as before
                int run = PatchesTogether ? PatchRun(t, ct, ci) : 1;
                if (_stackCount > 0)
                    for (int q = 1; q < run; q++)
                        if (_stackOf[ci == null ? t + q : ci[t + q]] >= 0)
                        {
                            run = q;
                            break;
                        }

                for (int q = 1; q < run && _answers; q++)
                    if (_touchOf[ci == null ? t + q : ci[t + q]] >= 0) run = q;
                if (run >= 2 && SolvePatchNormals(t, run, ci, useBias, biasRate, massScale, impulseScale, invH, relax))
                {
                    CentreFaceFriction(t, run, ci);   // [yuz-surtunme]
                    for (int q = 0; q < run; q++) ContactFriction(ref _contacts[ci == null ? t + q : ci[t + q]]);
                }
                else
                    for (int q = 0; q < run; q++) SolvePoint(ref _contacts[ci == null ? t + q : ci[t + q]], useBias, biasRate, massScale, impulseScale, invH, relax);
                t += run - 1;
            }
        }

        /// <summary>One contact point's normal, friction, rolling and spin, on its own.</summary>
        private void SolvePoint(ref Contact c, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax)
        {
            SolvePointNormal(ref c, useBias, biasRate, massScale, impulseScale, invH, relax);
            ContactFriction(ref c);
        }

        /// <summary>One contact point's normal on its own.</summary>
        private void SolvePointNormal(ref Contact c, bool useBias, double biasRate, double massScale, double impulseScale, double invH, bool relax)
        {
            {
                if (relax && c.Ahead) return;
                double s = GapNow(in c, relax);

                // Normal.
                var dv = RelativeVelocity(c);
                double vn = dv.Dot(c.N);
                double bias = 0, ms = 1, isc = 0;
                if (s > (useBias ? Touching : 0)) bias = s * invH; // real gap: speculative, may close exactly ([degen-yay] what touches is a spring)
                else if (useBias && s < Touching - LinearSlop)
                {
                    // Penetration is pushed out softly (beyond LinearSlop, if one is set; within it the contact is held
                    // rigidly).
                    if (c.Firm) (biasRate, massScale, impulseScale) = _firm;
                    bias = Math.Max(biasRate * (s + LinearSlop), -MaxPushout);
                    ms = massScale;
                    isc = impulseScale;
                }

                double lambda = -c.MassN * ms * (vn + bias) - isc * c.Pn;
                if (isc > 0 && c.MassG > 0)
                {
                    double softer = isc / (ms * c.MassG);
                    lambda = -(vn + bias + softer * c.Pn) / (1 / c.MassN + softer);
                }

                // [darbe-yayi] under a blow the spring lets it in no faster than this, and it is held rigidly from there
                if (isc > 0 && HoldsBlows(in c)) lambda = Math.Max(lambda, -c.MassN * (vn + LetsIn(in c, biasRate, isc / ms)));
                double pn = Math.Max(c.Pn + lambda, 0);
                if (relax && GivesNoMore(in c)) pn = Math.Min(pn, c.MaxPn);   // [ic-ice]
                lambda = pn - c.Pn;
                c.Pn = pn;
                if (pn > c.MaxPn) c.MaxPn = pn;
                if (lambda != 0) ApplyImpulse(c.SA, c.SB, c.RA, c.RB, c.N * lambda);
            }
        }

        /// <summary>A contact point's friction (its cone), rolling resistance and spin, against its normal load so far.</summary>
        private void ContactFriction(ref Contact c)
        {
            if (c.Film > 0) SolveFilm(ref _films[c.Film - 1]);   // [f-sikisma-filmi]
            ConeFriction(ref c);
            RollAndSpin(ref c);
        }

        /// <summary>A contact point's sliding friction (its cone), against its normal load so far.</summary>
        private void ConeFriction(ref Contact c)
        {
            {
                // Friction (cone).
                if (c.Drag > 0 && c.Mu > 0) RollerFriction(ref c);   // [rulo-cekisi]
                else if (c.Mu > 0)
                {
                    var dv = FrictionVelocity(in c);
                    if (c.Runs.LengthSquared > 0) dv += (_state[c.SA].W - (c.B >= 0 ? _state[c.SB].W : Vec3.Zero)).Cross(c.Runs);
                    double l1 = c.Pt1 - c.MassT1 * dv.Dot(c.T1);
                    double l2 = c.Pt2 - c.MassT2 * dv.Dot(c.T2);
                    double max = c.Mu * (c.TreadCount > 0 ? TreadLoad(in c) : c.Pn), len = Math.Sqrt(l1 * l1 + l2 * l2);
                    if (len > max)
                    {
                        double f = len > 0 ? max / len : 0;
                        l1 *= f;
                        l2 *= f;
                    }

                    double d1 = l1 - c.Pt1, d2 = l2 - c.Pt2;
                    c.Pt1 = l1;
                    c.Pt2 = l2;
                    if (d1 != 0 || d2 != 0) ApplyImpulse(c.SA, c.SB, c.RA + c.In, c.RB + c.In, c.T1 * d1 + c.T2 * d2);
                }
            }
        }

        /// <summary>A contact point's rolling resistance and spin friction.</summary>
        private void RollAndSpin(ref Contact c)
        {
            {
                // Rolling resistance: bounded torque against relative rolling.
                if (c.Rolling)
                {
                    ref var sa = ref _state[c.SA];
                    var dw = sa.W;
                    if (c.B >= 0) dw -= _state[c.SB].W;
                    double r1 = c.Pr1 - c.MassR1 * dw.Dot(c.T1);
                    double r2 = c.Pr2 - c.MassR2 * dw.Dot(c.T2);
                    double max = c.Crr * c.RollR * (c.TreadCount > 0 ? TreadLoad(in c) : c.Pn), len = Math.Sqrt(r1 * r1 + r2 * r2);
                    if (len > max)
                    {
                        double f = len > 0 ? max / len : 0;
                        r1 *= f;
                        r2 *= f;
                    }

                    double d1 = r1 - c.Pr1, d2 = r2 - c.Pr2;
                    c.Pr1 = r1;
                    c.Pr2 = r2;
                    if (d1 != 0 || d2 != 0) ApplyAngular(c.SA, c.SB, c.T1 * d1 + c.T2 * d2);
                }

                if (c.SpinR > 0) SolveSpin(ref c); // [phys] torsional friction of the contact patch
            }
        }

        private int[] _meets = Array.Empty<int>();

        /// <summary>
        /// [degmeden-sekme] The pairs that come together fast enough to bounce and have not met in this substep. The relaxation holds a
        /// contact to the speed that closes it within the next substep, and one so held bounced there and then: a ball dropped from
        /// 37 cm turned back 1.15 mm above the floor, and a pin was thrown back by the rim of the hole it was passing into, 0.1 mm
        /// beside it. Two bodies with nothing else that holds them, or that they come to in the next substep, are left to come on and meet, on a joint
        /// or beside others too [eklemli-sekme]. One between two others is still held apart by the relaxation: a light one under a heavy one that
        /// falls on it lay 1.3 to 3 mm in it.
        /// </summary>
        private void NoteContactsAhead()
        {
            bool any = false;
            for (int i = 0; i < _contactCount && !any; i++)
            {
                ref var c = ref _contacts[i];
                any = c.Pn == 0 && c.E > 0 && c.VnMet < -RestitutionThreshold && c.Sep > 0;
            }

            if (!any) return;
            // each body's one other body (−1: none; −2: the ground and all that cannot move; −3: several)
            int count = Bodies.Count;
            if (_meets.Length < count) _meets = new int[2 * count];
            Array.Fill(_meets, -1, 0, count);
            void Meet(int a, int b)
            {
                if (a < 0 || _state[a].InvMass == 0) return;
                int with = b < 0 || _state[b].InvMass == 0 ? -2 : b;
                _meets[a] = _meets[a] == -1 || _meets[a] == with ? with : -3;
            }

            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.Far || c.Pn == 0 && c.Left + c.VnMet * _pass.H > 0) continue;   // [temas-payi] (or beside it, and not on the way to it)
                Meet(c.SA, c.SB);
                Meet(c.SB, c.SA);
            }

            // (two magnets: what they come on by is mostly what the last substep pushed)
            foreach (var p in _pairPushes)
                if (Bodies.IndexOf(p.Body) is var at && at >= 0) _meets[at] = -3;

            for (int from = 0, to; from < _contactCount; from = to)
            {
                ref var first = ref _contacts[from];
                // (one ten times the other's mass or more hardly moves from meeting it, whatever else is about it)
                double ma = _state[first.SA].InvMass, mb = first.SB < 0 ? 0 : _state[first.SB].InvMass;
                bool ahead = (10 * ma <= mb || _meets[first.SA] != -3) && (10 * mb <= ma || _meets[first.SB] != -3);
                for (to = from; to < _contactCount && _contacts[to].SA == first.SA && _contacts[to].SB == first.SB; to++)
                {
                    ref var c = ref _contacts[to];
                    if (!ahead) continue;
                    ahead = c.Pn == 0 && c.Left > 1e-7;
                }

                if (!ahead) continue;
                for (int i = from; i < to; i++) _contacts[i].Ahead = _contacts[i].E > 0 && _contacts[i].VnMet < -RestitutionThreshold;
            }
        }

        /// <summary>A point the bounce has taken load from (another corner threw it up faster than its own bounce) rubs, rolls and spins by what is left.</summary>
        private void KeepInCone(ref Contact c)
        {
            double load = c.TreadCount > 0 ? TreadLoad(in c) : c.Pn, most = c.Mu * load;
            if (c.Drag > 0 ? Math.Abs(c.Pt1) > most * (1 + 1e-9) || Math.Abs(c.Pt2) > c.Drag * load * (1 + 1e-9) : c.Pt1 * c.Pt1 + c.Pt2 * c.Pt2 > most * most * (1 + 1e-9)) ConeFriction(ref c);
            double rolls = c.Crr * c.RollR * load;
            if (c.Rolling && c.Pr1 * c.Pr1 + c.Pr2 * c.Pr2 > rolls * rolls * (1 + 1e-9) || c.Ps != 0 && most == 0) RollAndSpin(ref c);
        }

        /// <summary>
        /// [contact-heat] The share of a contact's heat its first body takes (the rest goes to the second, or to the ground
        /// when that is null), from the two surfaces' effusivities; null: contacts warm nothing (no heat network).
        /// </summary>
        public Func<SceneBody, SceneBody?, double>? ContactHeatShare { get; set; }

        /// <summary>[temas-isisi-yeri] The cell of a body a world point is on, for one that keeps its contacts' heat by cells.</summary>
        internal Func<SceneBody, Vec3, int>? ContactHeatCell { get; set; }

        /// <summary>[temas-isisi-yeri] Contact heat (J) into a body, at a world point on it as it stands now.</summary>
        private void Warm(SceneBody body, double heat, Vec3 at, SceneBody? by = null)
        {
            body.ContactHeat += heat;
            int c = body.ContactHeatCells != null && ContactHeatCell is { } cellOf ? cellOf(body, at) : -1;
            if (body.ContactHeatCells is { } cells && c >= 0 && c < cells.Length) cells[c] += heat;
            if (by != null && body.IsStatic && _stepContacts != null) _stillHeats.Add((body, by, heat, c));   // [duran-isi]
        }

        /// <summary>[contact-heat] All the heat contacts have made (J), the ground's share included.</summary>
        public double ContactHeatTotal { get; private set; }

        /// <summary>
        /// [contact-heat] What a contact takes out of the motion warms its two surfaces: the work of its impulses, each half's over the
        /// mean of the contact's relative motion as that half begins and as it ends (Mechanics/PhysicsScene.BlowBooks.cs), its normal,
        /// friction and couples alike. Each impulse's part is its own, however the solve shares them out over its passes
        /// (the soft solve, the relaxation, restitution) and substeps. A body at rest makes none, a sliding
        /// one μN·v_slip, an impact ½·m·(1 − e²)·v_n². A soft contact springing back gives some of it back in its later
        /// substeps (negative here). A body that lands books what its fall's substeps left short as well (<see cref="TakeFallen"/>).
        /// Counted only at hard impacts, a stack dropped 25 mm left a quarter of its loss unbooked: its inner contact takes its load
        /// over the following substeps, still closing.
        /// </summary>
        private void ContactLoss(ref Contact c, ref Half first, Vec3 at)
        {
            var dv = RelativeVelocity(c);
            // [cf-enerji-defteri] rolling resistance and spin friction (the contact's couples) heat it too, by the spin they
            // brake; a moving surface (a belt, a kinematic body) pushes with its own motion
            var dw = _state[c.SA].W - (c.B >= 0 ? _state[c.SB].W : Vec3.Zero);
            var push = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
            var turn = c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);
            // [darbe-defteri] the solve's share where the contact was then, the rest where it has come to
            push += c.N * first.Kept;
            double q = first.Heat - 0.5 * ((push - first.Push).Dot(Sum(_rest, c.SA, c.RA) - (c.B >= 0 ? Sum(_rest, c.SB, c.RB) : Vec3.Zero) + dv)
                                      + (turn - first.Couple).Dot(_rest[c.SA].W - (c.B >= 0 ? _rest[c.SB].W : Vec3.Zero) + dw))
                             - Late(c.SA, c.B >= 0 ? c.SB : -1, push - first.Push);
            if (c.Vn0 < -RestitutionThreshold && c.Pn > 0) q += TakeFallen(c.SA) + (c.B >= 0 ? TakeFallen(c.SB) : 0);   // [darbe-defteri] what its flight left short
            if (c.Film > 0) q += FilmHeat(_films[c.Film - 1]);   // [f-sikisma-filmi] its patch's film
            MeterSurface(c);
            first.Heat = double.IsFinite(q) ? q : 0;
            if (q == 0 || !double.IsFinite(q)) return;
            ContactHeatTotal += q;
            var a = Bodies[c.A];
            var b = c.B >= 0 ? Bodies[c.B] : null;
            double share = Math.Max(0, Math.Min(1, ContactHeatShare!(a, b)));
            double qa = q * share;
            Warm(a, qa, at, b);
            if (b != null) Warm(b, q - qa, at, a);
        }

        private void StoreAndReport(double h)
        {
            _warmNext.Clear();
            NoteStruck();   // [sikisan-enerji] Mechanics/PhysicsScene.LooseBlows.cs
            MeterFalls(Bodies.Count, h);   // [saat-isi] Mechanics/PhysicsScene.BlowBooks.cs
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                var blow = StruckBy(i);
                _warmNext[c.Key] = new WarmImpulse { Pn = c.Pn, Pt = c.T1 * c.Pt1 + c.T2 * c.Pt2, Pr = c.T1 * c.Pr1 + c.T2 * c.Pr2, Ps = c.Ps, H = h, Began = c.Began, Borne = c.Borne, Carried = c.Carried, Struck = blow.Push, StruckAt = blow.At, A = c.A, B = c.B }; // [phys] Ps

                // Net contact impulse per body (averaged over the step later); an impact is
                // spread over the physical contact time π·√(m/k) of the material pair.
                var p = c.N * c.Pn + c.T1 * c.Pt1 + c.T2 * c.Pt2;
                var point = _state[c.SA].X + c.RA;
                if (c.Film > 0) FilmLoad(in c, _films[c.Film - 1]);   // [f-sikisma-filmi]
                if (ContactHeatShare != null) ContactLoss(ref c, ref _halves[i], point);   // [contact-heat]
                var couple = c.T1 * c.Pr1 + c.T2 * c.Pr2 + c.N * c.Ps + FrictionCouple(in c);   // rolling resistance and spin friction act as torques
                if (c.Drag > 0) NoteRoller(in c);
                Bodies[c.A].StepContactImpulse += p;
                Bodies[c.A].StepContactAngular += (point - Bodies[c.A].Position).Cross(p) + couple;   // [weld]
                if (c.B >= 0)
                {
                    Bodies[c.B].StepContactImpulse -= p;
                    Bodies[c.B].StepContactAngular -= (point - Bodies[c.B].Position).Cross(p) + couple;
                }

                GroundLoad(c.A, c.B, p, point, couple);   // [tutulan-takim]
                if (c.Vn0 < -RestitutionThreshold && c.Pn > 0)
                {
                    // [darbe-yuku] as Hertz's a peak, whatever the substep is: the contact takes up what comes at it as a spring, to v·√(k·m),
                    // and gives back e of it in e of the time. (It was the impulse's mean over the whole time of a spring that loses
                    // nothing, and a light part on a stiff one was struck the softer the longer the substep.)
                    // What it stopped, by what it took to stop it: its share of the body where four corners land at once, and what the
                    // joints brought with it (a propeller of half a gram on a robot that runs into a wall with it: timed by its own mass,
                    // the robot's push took 68 µs for 2 ms, at 30 times the force)
                    double met = c.Pn / ((1 + c.E) * -c.Vn0);
                    double force = -c.Vn0 * Math.Sqrt(c.Stiff * met), tau = Math.PI / 2 * c.Pn / force;
                    if (c.RollR > 0 && Hertz(c, -c.Vn0, met) is { } hz)
                    {
                        tau = hz.Duration;   // [d2-9] a round body's blow as Hertz's contact gives it
                        force = hz.Peak;
                    }
                    var at = _state[c.SA].X + c.RA;
                    var other = c.B >= 0 ? Bodies[c.B] : null;
                    double eased = Eased(force, -c.Vn0, Gives(Bodies[c.A], c.N) + (other != null ? Gives(other, c.N) : 0));
                    if (eased < force) (force, tau) = (eased, Math.PI / 2 * c.Pn / eased);
                    Record(Bodies[c.A], force, at, -c.Vn0, met, tau, other, c.Pn);
                    if (other != null && !other.IsStatic) Record(other, force, at, -c.Vn0, met, tau, Bodies[c.A], c.Pn);
                    Hear(Bodies[c.A], other, at, -c.Vn0, met);   // [ses] PhysicsScene.Sound.cs
                }
            }

            // This substep's impulses seed the next one.
            (_warm, _warmNext) = (_warmNext, _warm);
            KeepBegan(h);   // [agir-yuk]
        }

        /// <summary>[d20-1] Flexible sheets flying free (Mechanics/PlateSheet.cs): the whole sheet's air on its pieces, then their motion.</summary>
        public List<PlateSheet> Sheets { get; } = new List<PlateSheet>();

        private void FlySheets(int count, bool air, Vec3 g, double h)
        {
            foreach (var sheet in Sheets)
            {
                bool live = false, touched = false, gone = false;
                foreach (var p in sheet.Pieces)
                {
                    int s = p.Slot;
                    if (s < 0 || s >= count || !ReferenceEquals(Bodies[s], p)) { gone = true; break; }
                    if (p.IsStatic || Asleep(s)) continue;
                    live = true;
                    touched |= s < _touched.Length && _touched[s];
                }

                if (gone || !live) continue;
                if (air)
                {
                    sheet.Gather();
                    var whole = sheet.Whole;
                    bool near = PlateSurface(whole.Position, sheet.Face, sheet.Plate, o => o.Sheet != sheet, out var surface, out var normal);
                    foreach (var p in sheet.Pieces) Meter(p.Slot, MeterAir, -p.Force, -p.Torque);   // [cf-enerji-defteri] what the air adds
                    sheet.Fly(AirDensity, WindAt(whole.Position), g, h, touched, near, surface, normal);
                    foreach (var p in sheet.Pieces) Meter(p.Slot, MeterAir, p.Force, p.Torque);
                }

                foreach (var p in sheet.Pieces)
                    if (!p.IsStatic && !Asleep(p.Slot) && !InWeldGroup(p.Slot)) p.IntegrateVelocity(h);
            }
        }

        /// <summary>
        /// [d20-1] The fixed surface a plate's face nears, within its shorter side: the ground, a table. Its point and its normal
        /// toward the plate. A moving body under it gets no film (its push back would land after that body has moved).
        /// </summary>
        private bool PlateSurface(Vec3 centre, Vec3 n, PlateAero plate, Func<SceneBody, bool> other, out Vec3 point, out Vec3 normal)
        {
            point = Vec3.Zero;
            normal = Vec3.Zero;
            double reach = Math.Min(plate.SideA, plate.SideB) + plate.Thickness, best = double.MaxValue;
            for (int k = 0; k < 2; k++)
            {
                if (!Raycast(centre, k == 0 ? n : -n, reach, out var hit, o => other(o) && o.IsStatic && !o.IsKinematic) || hit.Distance >= best) continue;
                best = hit.Distance;
                point = hit.Point;
                normal = (centre - hit.Point).Dot(hit.Normal) < 0 ? -hit.Normal : hit.Normal;
            }

            return best < double.MaxValue;
        }

        /// <summary>What a body hit, for the event text: the object's name, the body id, or the ground.</summary>
        private static string HitName(SceneBody? other) => other == null ? "zemin" : other.Tag is RobotTwin.CoreSim.Sandbox.WorldObject o ? o.Name : other.Id;

        /// <summary>
        /// [d2-9] A round body's blow on another (or the floor) as Hertz's elastic contact gives it: the contact flattens by
        /// δ = (15·m·v² / (16·E*·√R))^⅖, presses at most (4/3)·E*·√R·δ^(3/2) and lasts 2.87·(m² / (R·E*²·v))^⅕, E* the two
        /// materials' 1/((1 − ν₁²)/E₁ + (1 − ν₂²)/E₂) (the floor as concrete: 30 GPa, 0.2), R the round body's radius at the
        /// contact. A 20 mm steel ball dropped 0.5 m on steel presses 6.7 kN for 56 µs. Null when the materials are unknown.
        /// </summary>
        private (double Peak, double Duration)? Hertz(in Contact c, double v, double m)
        {
            if (!(v > 0) || !(m > 0)) return null;
            static (double E, double Nu) Elastic(SceneBody? b)
            {
                if (b == null) return (30e9, 0.2);
                var m = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(b.Material);
                return (m.E, m.Nu);
            }

            var (e1, n1) = Elastic(Bodies[c.A]);
            var (e2, n2) = Elastic(c.B >= 0 ? Bodies[c.B] : null);
            double es = 1 / ((1 - n1 * n1) / e1 + (1 - n2 * n2) / e2), r = c.RollR;
            double delta = Math.Pow(15 * m * v * v / (16 * es * Math.Sqrt(r)), 0.4);
            double peak = 4.0 / 3 * es * Math.Sqrt(r) * Math.Pow(delta, 1.5);
            double duration = 2.868 * Math.Pow(m * m / (r * es * es * v), 0.2);
            return double.IsFinite(peak) && double.IsFinite(duration) ? (peak, duration) : null;
        }

        /// <summary>[darbe-levha] How fast a piece of a thin plate runs from a push along <paramref name="n"/> (m/s per N): by its bending, as far as the push is across its face.</summary>
        private static double Gives(SceneBody b, Vec3 n)
        {
            if (!(b.BendImpedance > 0)) return 0;
            double across = b.Orientation.Rotate(b.FaceAxis == 0 ? Vec3.UnitX : b.FaceAxis == 1 ? Vec3.UnitY : Vec3.UnitZ).Dot(n);
            return across * across / b.BendImpedance;
        }

        /// <summary>
        /// [darbe-levha] The peak of a blow on something that runs from it at <paramref name="give"/> m/s per N: a mass on a spring with a
        /// damper behind it, struck at v. F″ + 2ζω·F′ + ω²·F = 0 from F = 0, F′ = k·v, with ζ half the hard blow's F/v times the give, peaks at
        /// F·exp(−ζ·acos ζ/√(1 − ζ²)) (acosh past 1): all of it at ζ = 0, v/give for a plate far softer than the contact (Zener 1941).
        /// </summary>
        internal static double Eased(double force, double v, double give)
        {
            double z = force / v * give / 2;
            if (!(z > 1e-9)) return force;
            double root = Math.Sqrt(Math.Abs(1 - z * z));
            double over = root < 1e-4 ? 1 : z < 1 ? z * Math.Acos(z) / root : z * Math.Log(z + root) / root;
            return force * Math.Exp(-over);
        }

        private void Record(SceneBody b, double force, Vec3 point, double speed, double mass, double duration, SceneBody? other = null, double impulse = double.NaN)
        {
            if (force > b.PeakContactForce) b.PeakContactForce = force;
            double acc = force / b.Mass;
            if (acc > b.PeakAcceleration) b.PeakAcceleration = acc;
            if (force > b.PeakImpactForce)
            {
                b.PeakImpactForce = force;
                b.PeakImpactPoint = point;
                b.PeakImpactSpeed = speed;
                b.PeakImpactMass = mass;
                b.PeakImpactDuration = duration;
                b.PeakImpactImpulse = impulse;
                b.PeakImpactWith = other;   // [hf-cizge] a blow inside the step is an edge of the interaction graph
            }

            double weight = (b.WholeMass > 0 ? b.WholeMass : b.Mass) * Math.Max(1e-3, Gravity.Length);   // [d20-1] a piece's blow against its whole body's weight
            if (!b.Broken && force > b.BreakImpactForce)
            {
                b.Broken = true;
                Report(new PhysicsEvent(Time, b.Id, PhysicsEventKind.BodyBroken, EventCodes.BodyBroken, $"kırıldı ({force:F0} N darbe)", Invariant($"broke ({force:F0} N impact)"), force, true));
            }
            else if (force > ImpactReportG * weight)
            {
                if (_lastImpactReport.TryGetValue(b, out double last) && Time - last < 0.25) return;
                _lastImpactReport[b] = Time;
                // [h-temas-kuvvet] the blow's peak force, how long the contact lasted (the material pair's contact time, Hertz's for a
                // round body), the speed it struck at and the impulse the solver gave it
                Report(new PhysicsEvent(Time, b.Id, PhysicsEventKind.Impact, EventCodes.Impact, $"darbe {force:F1} N ({force / weight:F0} g) · {HitName(other)}", Invariant($"impact {force:F1} N ({force / weight:F0} g) · {EventCodes.En(HitName(other))}"), force, force > 4 * ImpactReportG * weight)
                {
                    Data = new Dictionary<string, double> { ["peak_force_n"] = force, ["duration_s"] = duration, ["relative_speed_m_s"] = speed, ["impulse_ns"] = impulse, ["x_m"] = point.X, ["y_m"] = point.Y, ["z_m"] = point.Z },
                });
            }
        }

        // ================================================================== joints

        private void AddRow(in Row r)
        {
            if (_rowCount == _rows.Length) Array.Resize(ref _rows, _rows.Length * 2);
            _rows[_rowCount++] = r;
        }

        private double RowMass(int p, int c, Vec3 lp, Vec3 ap, Vec3 lc, Vec3 ac)
        {
            double k = 0;
            if (p >= 0)
            {
                ref var sp = ref _state[p];
                k += lp.LengthSquared * sp.InvMass + ap.Dot(sp.InvI * ap);
            }

            ref var sc = ref _state[c];
            k += lc.LengthSquared * sc.InvMass + ac.Dot(sc.InvI * ac);
            return k > 1e-300 ? 1 / k : 0;
        }

        private void PrepareJoints(double h)
        {
            _rowCount = 0;
            _pointCount = 0;
            for (int ji = 0; ji < Joints.Count; ji++)
            {
                var j = Joints[ji];
                if (!j.Enabled || j.Broken) continue;
                int p = j.ParentSlot, c = j.ChildSlot;
                if (c < 0 || (p >= 0 && Bodies[p].IsStatic && Bodies[c].IsStatic)) continue;
                if (JointAsleep(j)) continue; // [phys]
                var qP = p >= 0 ? Bodies[p].Orientation : Quat.Identity;
                var xP = p >= 0 ? Bodies[p].Position : Vec3.Zero;
                var qC = Bodies[c].Orientation;
                var xC = Bodies[c].Position;
                var rP = qP.Rotate(j.AnchorP);
                var rC = qC.Rotate(j.AnchorC);
                var pP = xP + rP;
                var pC = xC + rC;
                var d = pC - pP;
                var axis = qP.Rotate(j.AxisP);
                if (SameWeldGroup(p, c)) continue;   // [weld] inside one rigid body: nothing to solve (loads by inverse dynamics)

                // Joint coordinate along the axis.
                double value, speed;
                ref var stC = ref _state[c];
                var wRel = stC.W - (p >= 0 ? _state[p].W : Vec3.Zero);
                if (j.Kind == JointKind.Slider)
                {
                    TakeAngle(j, true);
                    value = j.Angle;
                    var vRel = stC.V + stC.W.Cross(rC) - (p >= 0 ? _state[p].V + _state[p].W.Cross(rP + d) : Vec3.Zero);
                    speed = vRel.Dot(axis);
                }
                else
                {
                    TakeAngle(j, true);
                    value = j.Angle;
                    speed = wRel.Dot(axis);
                }

                j.Speed = speed;

                // [weld] Rows act on the solver bodies (a welded group's representative), with arms from their centres of mass.
                if (InWeldGroup(p))
                {
                    p = SolverIndex(p);
                    rP = pP - _state[p].X;
                }

                if (InWeldGroup(c))
                {
                    c = SolverIndex(c);
                    rC = pC - _state[c].X;
                    stC = ref _state[c];
                }

                // Point constraint (a configurable joint's only while its three slides are locked).
                bool point = j.Kind != JointKind.Slider && (j.Kind != JointKind.Configurable || D6PointLocked(j));
                if (point && d.LengthSquared > _mostApart * _mostApart)
                {
                    AddLinear(ji, RoleGap, p, c, rP + d, rC, d / d.Length, d.Length);   // [ayrik-mentese]
                    j.PointImpulse = Vec3.Zero;
                }
                else if (point)
                {
                    j.Impulse[RoleGap] = 0;
                    if (_pointCount == _points.Length) Array.Resize(ref _points, _points.Length * 2);
                    ref var pr = ref _points[_pointCount++];
                    pr.P = p;
                    pr.C = c;
                    pr.Joint = ji;
                    pr.RP = pr.OwnP = rP;
                    pr.RC = pr.OwnC = rC;
                    if (pr.P >= 0)
                    {
                        var gap = (_state[pr.C].X + rC - _state[pr.P].X - rP) * 0.5;
                        pr.RC -= gap;
                        pr.RP += gap;
                    }
                    pr.Err = d;
                    var K = Mat3.Identity * stC.InvMass;
                    var sk = Mat3.Skew(pr.RC);
                    K = K - sk * stC.InvI * sk;
                    if (p >= 0)
                    {
                        ref var stP = ref _state[p];
                        var skp = Mat3.Skew(pr.RP);
                        K = K + Mat3.Identity * stP.InvMass - skp * stP.InvI * skp;
                    }

                    pr.Mass = K.Inverse();
                }
                else if (j.Kind == JointKind.Slider)
                {
                    var b1 = axis.AnyPerpendicular();
                    var b2 = axis.Cross(b1);
                    var rPd = rP + d;
                    AddLinear(ji, RolePerp0, p, c, rPd, rC, b1, d.Dot(b1));
                    AddLinear(ji, RolePerp1, p, c, rPd, rC, b2, d.Dot(b2));
                }

                // Angular constraints.
                if (j.Kind == JointKind.Fixed || j.Kind == JointKind.Slider)
                {
                    var qe = qC * (qP * j.Rest).Conjugate;
                    double sgn = qe.W < 0 ? -1 : 1;
                    var e = new Vec3(qe.X, qe.Y, qe.Z) * (2 * sgn);
                    AddAngular(ji, RoleAng0, p, c, Vec3.UnitX, e.X);
                    AddAngular(ji, RoleAng1, p, c, Vec3.UnitY, e.Y);
                    AddAngular(ji, RoleAng2, p, c, Vec3.UnitZ, e.Z);
                }
                else if (j.Kind == JointKind.Hinge)
                {
                    var aC = qC.Rotate(j.AxisC);
                    var b1 = axis.AnyPerpendicular();
                    var b2 = axis.Cross(b1);
                    var err = axis.Cross(aC);
                    AddAngular(ji, RolePerp0, p, c, b1, err.Dot(b1));
                    AddAngular(ji, RolePerp1, p, c, b2, err.Dot(b2));
                }

                if (j.Kind == JointKind.Configurable)
                {
                    PrepareConfigurable(j, ji, p, c, qP, qC, rP, rC, d, h);   // [d6] Mechanics/PhysicsScene.Configurable.cs
                    continue;
                }

                if (j.Kind != JointKind.Hinge && j.Kind != JointKind.Slider) continue;

                // Axis rows: Jacobian of the joint coordinate.
                Vec3 lp, ap, lc, ac;
                if (j.Kind == JointKind.Slider)
                {
                    lp = -axis;
                    ap = -(rP + d).Cross(axis);
                    lc = axis;
                    ac = rC.Cross(axis);
                }
                else
                {
                    lp = Vec3.Zero;
                    ap = -axis;
                    lc = Vec3.Zero;
                    ac = axis;
                }

                double mass = RowMass(p, c, lp, ap, lc, ac);
                bool angular = j.Kind == JointKind.Hinge;
                int lastRow = _rowCount;
                if (j.Lower.HasValue)
                {
                    var (give, stiff) = StopGives(j, value - j.Lower.Value, h);
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleLower, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Err = value - j.Lower.Value,
                        Type = RowType.Limit, Angular = angular, Gamma = give, BiasCoef = stiff
                    });
                }
                else j.Impulse[RoleLower] = 0;

                if (j.Upper.HasValue)
                {
                    var (give, stiff) = StopGives(j, j.Upper.Value - value, h);
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleUpper, LP = -lp, AP = -ap, LC = -lc, AC = -ac, Mass = mass, Err = j.Upper.Value - value,
                        Type = RowType.Limit, Angular = angular, Gamma = give, BiasCoef = stiff
                    });
                }
                else j.Impulse[RoleUpper] = 0;

                double maxImp = double.IsPositiveInfinity(j.MaxTorque) ? double.PositiveInfinity : Math.Max(0, j.MaxTorque) * h;
                if (j.Drive == JointDrive.Position && (j.Stiffness > 0 || j.Damping > 0))
                {
                    double kp = Math.Max(0, j.Stiffness), kd = Math.Max(0, j.Damping);
                    double den = kd + h * kp;
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleDrive, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Err = value - j.TargetAngle,
                        Target = j.TargetSpeed, Lo = -maxImp, Hi = maxImp, Type = RowType.Spring, Gamma = 1 / (h * den), BiasCoef = kp / den, Angular = angular
                    });
                }
                else if (j.Drive == JointDrive.Velocity && j.DriveInertia > 0)
                {
                    // [rotor-satir] the inertia behind the drive gains its own share of the substep, and the row leaves the joint
                    // where the inertia then is (speed + impulse / inertia = where the inertia was going); after the solve it has
                    // given that impulse up (Substeps)
                    j.DriveRun += j.DriveGain * h;
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleDrive, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Err = 0, Target = j.DriveRun,
                        Lo = -maxImp, Hi = maxImp, Type = RowType.Spring, Gamma = 1 / j.DriveInertia, BiasCoef = 0, Angular = angular
                    });
                }
                else if (j.Drive == JointDrive.Velocity && j.Damping > 0)
                {
                    // [surucu-degisti] The impulses kept from the last substep were for the drive as it was told then, and for
                    // the friction and the damping that met the motion it made. Switched off or turned round since (a servo's
                    // amplifier inside its dead band), the joint's own rows start afresh: kept, the old push and the friction
                    // that had answered it went on for a substep against each other, and a horn of two grams was thrown back
                    // out of the dead band it had just entered, every step, the servo drawing current for it.
                    if (!double.IsNaN(j.DriveAsked) && (j.TargetSpeed == 0) != (j.DriveAsked == 0 ) | j.TargetSpeed * j.DriveAsked < 0)
                        j.Impulse[RoleDrive] = j.Impulse[RoleFriction] = j.Impulse[RoleSpring] = 0;

                    j.DriveAsked = j.TargetSpeed;
                    j.DriveGainWas = j.Damping;
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleDrive, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Err = 0, Target = j.TargetSpeed,
                        Lo = -maxImp, Hi = maxImp, Type = RowType.Spring, Gamma = 1 / (h * j.Damping), BiasCoef = 0, Angular = angular
                    });
                }
                else if (j.Drive == JointDrive.Velocity)
                {
                    // [dayama-sinirsiz] nothing holds a drive without a most, so it goes no faster than its stops leave it (Firm; Err is
                    // the room below, BiasCoef the room above): told to pass one, the two pushed against each other without end
                    bool stops = double.IsPositiveInfinity(maxImp) && !(j.StopStiffness > 0) && (j.Lower.HasValue || j.Upper.HasValue);
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleDrive, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Target = j.TargetSpeed, Lo = -maxImp,
                        Hi = maxImp, Type = RowType.Motor, Angular = angular, Firm = stops,
                        Err = stops && j.Lower is { } down ? value - down : double.PositiveInfinity, BiasCoef = stops && j.Upper is { } up ? up - value : double.PositiveInfinity
                    });
                }
                else j.Impulse[RoleDrive] = 0;

                bool yields = j.YieldTorque > 0 && j.Kind == JointKind.Hinge;   // [canli-hasar] metal that flows (Mechanics/PhysicsScene.Yielding.cs)
                if (j.Friction + j.MeshFriction + j.BearingFriction + j.FitFriction > 0 || yields)
                {
                    double f = (j.Friction + j.MeshFriction + j.BearingFriction + j.FitFriction) * h;   // [d20-17] a seized fit's too
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleFriction, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Target = yields ? HoldSet(j, value, h) : 0,
                        Lo = -f - (yields ? j.YieldTorque * h : 0), Hi = f - (yields ? j.YieldBack * h : 0),
                        Type = RowType.Motor, Angular = angular
                    });
                }
                else j.Impulse[RoleFriction] = 0;

                if (j.SpringStiffness > 0 || j.SpringDamping > 0)
                {
                    // [spring] The joint's own spring and damper as a soft row. Fully implicit (backward Euler) it damps by
                    // itself, a damping ratio of ω·h/2 on top of the damper's: a 10 Hz mount at 0.25 ms substeps took 16 %
                    // more than its 5 % damper and swung 14 % short at resonance. The spring is taken at the substep's start
                    // (symplectic: no damping of its own) while ω·h is small, and implicit only toward a stiffness the
                    // substep cannot follow (ω·h ≥ 1.5), where it must stay stable; the damper is implicit throughout.
                    double ks = Math.Max(0, j.SpringStiffness), kd = Math.Max(0, j.SpringDamping);
                    double wh = mass > 0 ? h * Math.Sqrt(ks / mass) : double.PositiveInfinity;
                    double theta = Math.Max(0, Math.Min(1, wh - 0.5));
                    double den = Math.Max(kd + theta * h * ks, 1e-9 * (kd + h * ks));
                    AddRow(new Row
                    {
                        P = p, C = c, Joint = ji, Slot = RoleSpring, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Err = value - j.SpringRest, Target = 0,
                        Lo = double.NegativeInfinity, Hi = double.PositiveInfinity, Type = RowType.Spring, Gamma = 1 / (h * den), BiasCoef = ks / den, Angular = angular
                    });
                }
                else j.Impulse[RoleSpring] = 0;

                // Hinge axis rows are solved on the point-constraint manifold: Schur-complement
                // mass and a compensating point impulse, so limits and drives on slender links
                // converge in a few iterations instead of fighting the pivot.
                if (j.Kind == JointKind.Hinge && _pointCount > 0 && _points[_pointCount - 1].Joint == ji)
                {
                    ref var pr = ref _points[_pointCount - 1];
                    int first = lastRow;
                    // [doner-top] a fast rotor's two rows across its shaft as well: one after the other with its point, a ball 39 mm out along
                    // the shaft had a fifth of what turned it aside left after a pass, and its turn carried that round
                    while (j.Whirls && first > 0 && _rows[first - 1].Joint == ji) first--;
                    for (int k = first; k < _rowCount; k++)
                    {
                        ref var r = ref _rows[k];
                        var u = PointCoupling(p, c, rP, rC, r.LP, r.AP, r.LC, r.AC);
                        double kaa = r.Mass > 0 ? 1 / r.Mass : 0;
                        double keff = kaa - u.Dot(pr.Mass * u);
                        if (kaa <= 0 || keff <= 1e-6 * kaa) continue;
                        r.Mass = 1 / keff;
                        r.U = u;
                        r.PointPlus1 = _pointCount;
                    }
                }
            }
        }

        /// <summary>Change of the point-constraint velocity per unit impulse along a row.</summary>
        private Vec3 PointCoupling(int p, int c, Vec3 rP, Vec3 rC, Vec3 lp, Vec3 ap, Vec3 lc, Vec3 ac)
        {
            ref var sc = ref _state[c];
            var u = lc * sc.InvMass + (sc.InvI * ac).Cross(rC);
            if (p >= 0)
            {
                ref var sp = ref _state[p];
                u -= lp * sp.InvMass + (sp.InvI * ap).Cross(rP);
            }

            return u;
        }

        private void AddAngular(int ji, int slot, int p, int c, Vec3 dir, double err)
        {
            double mass = RowMass(p, c, Vec3.Zero, -dir, Vec3.Zero, dir);
            AddRow(new Row { P = p, C = c, Joint = ji, Slot = slot, AP = -dir, AC = dir, Mass = mass, Err = Math.Clamp(err, -_mostAskew, _mostAskew), Type = RowType.Equality, Angular = true, Firm = Joints[ji].Whirls });
        }

        /// <summary>[ayrik-mentese] Whether a joint's row finds its two parts too far apart to hold them: they are moved together as they are.</summary>
        private bool Apart(in Row r) => r.Type == RowType.Equality && !r.Angular && Math.Abs(r.Err) >= _mostApart;

        /// <summary>
        /// And what draws them together at most in a substep (N·s): what sets the two going, and what lifts all that hangs together with them at <see cref="PullLift"/>. By their own two masses
        /// alone, a link of a gram torn off by the kilogram under it was never drawn back.
        /// </summary>
        private double MostPull(in Row r) =>
            Math.Max(MaxPull * r.Mass, (Moves(r.C) ? r.C : r.P) is var b && b >= 0 ? PullLift * _pass.H * _groupMass[GroupOf(b)] : 0);

        private void AddLinear(int ji, int slot, int p, int c, Vec3 rPd, Vec3 rC, Vec3 dir, double err)
        {
            if (Math.Abs(err) >= _mostApart)
            {
                // [ayrik-mentese] by their centres of mass, which turns neither: drawn by the two anchors, pushed as the substep's solve began and that taken back at arms turned
                // since, a pair 0.1 m apart was spun from 0.3 to 150 rad/s in 12 ms
                (rPd, rC) = (Vec3.Zero, Vec3.Zero);
                err = err > 0 ? _mostApart : -_mostApart;
            }

            var lp = -dir;
            var ap = -rPd.Cross(dir);
            var lc = dir;
            var ac = rC.Cross(dir);
            double mass = RowMass(p, c, lp, ap, lc, ac);
            AddRow(new Row { P = p, C = c, Joint = ji, Slot = slot, LP = lp, AP = ap, LC = lc, AC = ac, Mass = mass, Err = err, Type = RowType.Equality });
        }

        private void ApplyRow(ref Row r, double imp)
        {
            bool groundP = true;
            if (r.P >= 0)
            {
                ref var sp = ref _state[r.P];
                sp.V += r.LP * (imp * sp.InvMass);
                sp.W += r.IAP * imp;
                groundP = sp.InvMass == 0;
            }

            ref var sc = ref _state[r.C];
            sc.V += r.LC * (imp * sc.InvMass);
            sc.W += r.IAC * imp;
            // [enerji-momentum] a joint to the world or to a part that cannot move
            if (groundP) FromGround(r.C, r.LC * imp, r.AC * imp);
            else if (sc.InvMass == 0) FromGround(r.P, r.LP * imp, r.AP * imp);
        }

        /// <summary>An impulse along a row, with what holds its joint's point meanwhile.</summary>
        private void PushRow(ref Row r, double delta)
        {
            ApplyRow(ref r, delta);
            if (_answers)   // [zincir-yanit]
            {
                Hand(r.P, r.LP * delta, r.AP * delta);
                Hand(r.C, r.LC * delta, r.AC * delta);
            }

            if (r.PointPlus1 <= 0) return;
            ref var pr = ref _points[r.PointPlus1 - 1];
            var dp = -(pr.Mass * r.U) * delta;
            Joints[r.Joint].PointImpulse += dp;
            Joints[r.Joint].PointCoupled += dp;
            ApplyJointImpulse(pr.P, pr.C, pr.RP, pr.RC, dp);
        }

        /// <summary>[lastik-dayama] A stop that gives, <paramref name="gap"/> from it: its spring from where it is met (the damping only while it is).</summary>
        private static (double Gamma, double BiasCoef) StopGives(SceneJoint j, double gap, double h)
        {
            if (!(j.StopStiffness > 0)) return (0, 0);
            double den = (gap > 0 ? 0 : Math.Max(0, j.StopDamping)) + h * j.StopStiffness;
            return (1 / (h * den), j.StopStiffness / den);
        }

        /// <summary>[dayama-sinirsiz] The speed toward an end stop <paramref name="room"/> away that the stop's own row leaves: to it and no further, back from past it.</summary>
        private static double StopLeaves(double room, double invH, double back) => room * (room > 0 ? invH : back);

        private void ApplyJointImpulse(int p, int c, Vec3 rP, Vec3 rC, Vec3 imp)
        {
            ref var sc = ref _state[c];
            sc.V += imp * sc.InvMass;
            sc.W += sc.InvI * rC.Cross(imp);
            if (p >= 0)
            {
                ref var sp = ref _state[p];
                sp.V -= imp * sp.InvMass;
                sp.W -= sp.InvI * rP.Cross(imp);
                if (sp.InvMass == 0) FromGround(c, imp, rC.Cross(imp));   // [enerji-momentum]
                else if (sc.InvMass == 0) FromGround(p, -imp, -rP.Cross(imp));
            }
            else FromGround(c, imp, rC.Cross(imp));
        }

        private void SolveJoints(bool useBias, double biasRate, double massScale, double impulseScale, double h, int island = -1)
        {
            double invH = 1 / h;
            // Friction and limits, then the drives (so a drive sees the velocity the limits leave),
            // then the rigid equality rows and the point blocks: the rows in that order, as BuildIslands lined them up
            var (rf, rt, _) = IslandRange(island, _rowCount, _islRowStart, _islRowIndex);
            var order = island < 0 ? _rowPassAll : _islRowPassIndex;
            for (int t = rf; t < rt; t++)
            {
                int ri = order[t];
                if (_flexBlockCount > 0 && _flexBlockOfRow[ri] >= 0)
                {
                    var block = _flexBlocks[_flexBlockOfRow[ri]];   // [esnek-birlikte] led by one of its springs
                    if (block.Leader == ri) SolveFlexBlock(block, useBias, biasRate, h);
                    continue;
                }

                if (_jointChainCount > 0 && _jointChainOfRow[ri] >= 0)
                {
                    // [d2-1] a chain's rigid rows: its leader's turn solves them all, with its point blocks
                    var chain = _jointChains[_jointChainOfRow[ri]];
                    if (chain.Leader == ri) SolveChain(chain);
                    continue;
                }

                if (_axisOfRow[ri] is var axis && axis >= 0)
                {
                    if (_axes[axis].First == ri && _axes[axis].Chain < 0) SolveAxis(axis, useBias, biasRate, invH);   // [eksen]
                    continue;
                }

                ref var r = ref _rows[ri];
                ref var sc = ref _state[r.C];
                double cdot = r.LC.Dot(sc.V) + r.AC.Dot(sc.W);
                if (r.P >= 0)
                {
                    ref var sp = ref _state[r.P];
                    cdot += r.LP.Dot(sp.V) + r.AP.Dot(sp.W);
                }

                double lambda = !useBias ? -r.Mass * cdot
                    : r.Firm ? -r.Mass * (cdot + biasRate * r.Err)
                    : -r.Mass * massScale * (cdot + biasRate * r.Err) - impulseScale * (r.Acc - r.Holds);
                // [ayrik-mentese] (what stands between two far apart, a wall, is to bear it: no harder than sets the two going)
                if (Apart(in r)) lambda = Math.Clamp(r.Acc + lambda, -MostPull(in r), MostPull(in r)) - r.Acc;
                r.Acc += lambda;
                if (lambda != 0) PushRow(ref r, lambda);
            }

            void SolveChain(JointChain chain)
            {
                SolveJointChain(chain, useBias, biasRate, impulseScale);
                if (!chain.Alone || chain.TouchCount == 0 || _bouncing) SolveChainRows(chain, false, 1, useBias, biasRate, massScale, impulseScale, invH, false);   // [eksen] (alone, they come next anyway: but in a bounce, which solves no contacts)
            }

            var (pf, pt, pi) = IslandRange(island, _pointCount, _islPointStart, _islPointIndex);
            for (int t = pf; t < pt; t++)
            {
                int ti = pi == null ? t : pi[t];
                if (_flexBlockCount > 0 && _flexBlockOfPoint[ti] >= 0) continue;   // [esnek-birlikte]
                if (_jointChainCount > 0 && _jointChainOfPoint[ti] >= 0)
                {
                    var chain = _jointChains[_jointChainOfPoint[ti]];   // [d2-1] a chain of ball joints is led by a point block
                    if (chain.Leader == -(1 + 3 * ti)) SolveChain(chain);
                    continue;
                }

                ref var pr = ref _points[ti];
                var j = Joints[pr.Joint];
                ref var sc = ref _state[pr.C];
                var cdot = sc.V + sc.W.Cross(pr.RC);
                if (pr.P >= 0)
                {
                    ref var sp = ref _state[pr.P];
                    cdot -= sp.V + sp.W.Cross(pr.RP);
                }

                cdot += OwnSpeed(ref pr);

                // [f-eklem-sonum] where the anchors will be, on their arcs; the push that bends them onto those arcs is held
                // rigidly, left out of the soft step's give (which is for what loads the joint)
                var arc = useBias ? PointDrift(ref pr, h) * invH : Vec3.Zero;
                cdot += arc;

                Vec3 imp;
                if (useBias && (j.HardPoint || j.Whirls)) imp = -(pr.Mass * (cdot + pr.Err * biasRate));   // [flex]
                // [mentese-surtunme-adim] the soft step gives back only what the point pushed itself: the pushes the hinge's axis
                // rows add to keep it in place (a friction row's, held at its bound by a light part) are theirs. Given back too,
                // the point let go of what they held and the part turned on its own centre of mass while its velocity read
                // nought: a 2 g horn on 0.068 N·m of friction that stops at 0.6° went on to −17° in 20 ms at 0.1 ms substeps.
                else if (useBias) imp = -(pr.Mass * (cdot + pr.Err * biasRate)) * massScale - (j.PointImpulse - j.PointCoupled + pr.Mass * arc - pr.Holds) * impulseScale;
                else imp = -(pr.Mass * cdot);
                j.PointImpulse += imp;
                ApplyJointImpulse(pr.P, pr.C, pr.RP, pr.RC, imp);
            }
        }

        /// <summary>
        /// [solver] The joints' anchor arms turned with their bodies over the substep, before the relaxation, as Box2D's relax
        /// does: it removes the velocity along each joint where its anchors are now. With the arms of the substep's start it
        /// pushed at points the bodies had turned away from, and every joint bled energy and angular momentum: a frictionless
        /// double pendulum lost half its swing energy in 20 s (5 % with the arms turned), a hinged pair tumbling in space a
        /// few per cent of its angular momentum.
        /// </summary>
        private void TurnJointArms()
        {
            for (int t = 0; t < _pointCount; t++)
            {
                ref var pr = ref _points[t];
                pr.RC = pr.OwnC = Turned(pr.C, pr.OwnC);
                if (pr.P >= 0)
                {
                    pr.RP = pr.OwnP = Turned(pr.P, pr.OwnP);
                    // [eklem-momentum] both arms end halfway between the two anchors: a joint gives a tenth of a millimetre under a
                    // fast tumble's load, and its push and pull along two lines are a moment nobody gave
                    var gap = (CentreOf(pr.C) + pr.RC - CentreOf(pr.P) - pr.RP) * 0.5;
                    pr.RC -= gap;
                    pr.RP += gap;
                }
            }

            // a hinge's angular rows are about directions fixed in its parent (its axis, the two across it): turned with the
            // parent, the same for both bodies (so the pair of torques stays equal and opposite), with their unit responses and
            // their coupling to the hinge's point recomputed
            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (Apart(in r)) continue;
                if (!r.Angular && r.P >= 0 && r.Joint >= 0 && Joints[r.Joint].Kind == JointKind.Slider)
                {
                    // [eklem-momentum] a slide's rows push along directions its parent carries, at the child's anchor for both
                    var arm = Turned(r.C, r.LC.Cross(r.AC));
                    var across = CentreOf(r.C) + arm - CentreOf(r.P);
                    var was = r.LC;
                    r.LC = Turned(r.P, r.LC);
                    r.Before = (was - r.LC) * r.Acc;
                    r.LP = -r.LC;
                    r.AC = arm.Cross(r.LC);
                    r.AP = -across.Cross(r.LC);
                    r.IAP = _state[r.P].InvI * r.AP;
                    r.IAC = _state[r.C].InvI * r.AC;
                    if (r.Mass > 0 && r.Type == RowType.Equality) r.Mass = RowMass(r.P, r.C, r.LP, r.AP, r.LC, r.AC);
                    continue;
                }

                if (!r.Angular || r.P < 0 || Joints[r.Joint].Kind != JointKind.Hinge || r.LP.LengthSquared > 0 || r.LC.LengthSquared > 0)
                {
                    if (r.P >= 0) r.IAP = _state[r.P].InvI * r.AP;
                    r.IAC = _state[r.C].InvI * r.AC;
                    continue;
                }

                var axis = r.AC;
                r.AP = Turned(r.P, r.AP);
                r.AC = -r.AP;
                r.Before = (axis - r.AC) * r.Acc;
                r.IAP = _state[r.P].InvI * r.AP;
                r.IAC = _state[r.C].InvI * r.AC;
                if (r.PointPlus1 > 0)
                {
                    ref var pr = ref _points[r.PointPlus1 - 1];
                    r.U = PointCoupling(r.P, r.C, pr.RP, pr.RC, r.LP, r.AP, r.LC, r.AC);
                }
            }
        }

        /// <summary>
        /// [eklem-momentum] How much faster the two anchors part than the bodies do at the point halfway between, where the joint
        /// pushes both: a wheel at 1000 rad/s carries its anchor round, and that point is no part of it.
        /// </summary>
        private Vec3 OwnSpeed(ref PointRow pr)
        {
            if (pr.P < 0) return Vec3.Zero;
            return _state[pr.C].W.Cross(pr.OwnC - pr.RC) - _state[pr.P].W.Cross(pr.OwnP - pr.RP);
        }

        /// <summary>
        /// [f-eklem-sonum] How far a joint's anchors part over the substep beyond what their velocities say: an arm turns on its
        /// arc, R(ω·h)·r, where the velocity row takes it along the tangent, r + h·ω × r, and the centre of mass goes straight.
        /// The solve with bias aims at where the anchors will be at the substep's end, so they meet there, and the relaxation's
        /// push (at the arms turned) goes through the joint itself; aimed at the tangent, an unbalanced rotor's anchor left
        /// the axis outward every substep, and the relaxation took the radial part of its speed back each time: a disc with
        /// its centre of mass 1 mm off a frictionless hinge lost 18 % of its energy in a second at 500 rad/s, 81 % at 2000.
        /// The push that bends the anchors onto their arcs is held rigidly: in the soft step's give, a 240 Hz joint opened
        /// 1.8 mm under the 1 mm rotor's 4000 m/s² at 2000 rad/s, a bearing a few micrometres, and the opening, turning with
        /// the rotor, ran through the joint's damping (half the energy in a second).
        /// </summary>
        private Vec3 PointDrift(ref PointRow pr, double h)
        {
            var d = ArmDrift(pr.C, pr.OwnC, h);
            if (pr.P >= 0) d -= ArmDrift(pr.P, pr.OwnP, h);
            return d;
        }

        private Vec3 ArmDrift(int slot, Vec3 r, double h)
        {
            var w = _state[slot].W;
            double wl = w.Length, a = wl * h;
            if (a < 1e-9) return Vec3.Zero;
            return Quat.FromAxisAngle(w / wl, a).Rotate(r) - r - w.Cross(r) * h;
        }

        /// <summary>An arm of a solver body turned by the body's rotation over the substep.</summary>
        private Vec3 Turned(int slot, Vec3 r)
        {
            var dth = _state[slot].DTheta;
            double a = dth.Length;
            return a < 1e-12 ? r : Quat.FromAxisAngle(dth / a, a).Rotate(r);
        }

        /// <summary>A body's spin as the substep began, before its pushes: a welded part's is its group's.</summary>
        private Vec3 SpinBegun(int i) => _state[SolverIndex(i)].W0;

        /// <summary>The joint's coordinate from where its two bodies are now: along the axis for a slide, about it for the rest, over whole turns.</summary>
        /// <param name="pushed">Read within a substep, once its pushes are in the bodies' velocities.</param>
        private void TakeAngle(SceneJoint j, bool pushed = false)
        {
            int p = j.ParentSlot, c = j.ChildSlot;
            var qP = p >= 0 ? Bodies[p].Orientation : Quat.Identity;
            if (j.Kind == JointKind.Slider)
            {
                var at = (p >= 0 ? Bodies[p].Position : Vec3.Zero) + qP.Rotate(j.AnchorP);
                j.Angle = (Bodies[c].Position + Bodies[c].Orientation.Rotate(j.AnchorC) - at).Dot(qP.Rotate(j.AxisP));
                return;
            }

            var qr = (qP * j.Rest).Conjugate * Bodies[c].Orientation;
            double wrapped = 2 * Math.Atan2(new Vec3(qr.X, qr.Y, qr.Z).Dot(j.AxisC), qr.W);
            if (wrapped > Math.PI) wrapped -= 2 * Math.PI;
            if (wrapped < -Math.PI) wrapped += 2 * Math.PI;
            // [cok-tur] The turn since it was last read, folded to the whole turns its speed says it made, not to the nearest:
            // a joint turning more than half a turn between two readings (60 000 rpm at half a millisecond; 10 000 rpm read
            // every 3 ms at a coarse rate) lost a whole turn at each, and a gear tied to it was dragged back by the jump.
            double delta = wrapped - j.PrevWrapped;
            // (a joint read for the first time, or not read for a while because it slept or was held, did not turn meanwhile)
            // ([tur-saati] by the scene's own time: a clock counted up at each substep's start read no time at all for the angle taken
            // after a step, which then lacked the last substep's turns until the next one, and with islands at several rates it ran
            // on through every rate's pass, so a joint of the coarse island was given a finer island's time as well and a gear tied
            // to it slipped a turn at 6000 rpm. A pass of another rate that begins before the last reading: no time)
            double since = double.IsNaN(j.AngleAt) ? 0 : Time - j.AngleAt;
            if (since > LongestBetweenAngles || since < 0) since = 0;
            j.AngleAt = Time;
            // (at the speed it turned with: 6 N·m on a 3 g link behind a stop told of 25 000 rad/s before the joints held it, and the link
            // was read two whole turns from where it stood)
            var spin = pushed ? SpinBegun(c) - (p >= 0 ? SpinBegun(p) : Vec3.Zero) : Bodies[c].AngularVelocity - (p >= 0 ? Bodies[p].AngularVelocity : Vec3.Zero);
            double turned = since > 0 ? spin.Dot(Bodies[c].Orientation.Rotate(j.AxisC)) * since : 0;
            delta += 2 * Math.PI * Math.Round((turned - delta) / (2 * Math.PI));
            j.Angle += delta;
            j.PrevWrapped = wrapped;
        }

        private void FinishJoints(double h)
        {
            // Reaction loads, drive torque and breakage.
            for (int ji = 0; ji < Joints.Count; ji++)
            {
                var j = Joints[ji];
                j.SubForce = j.Enabled && !j.Broken && !SameWeldGroup(j.ParentSlot, j.ChildSlot) ? j.PointImpulse : Vec3.Zero;   // [weld] no rows inside a group
                j.SubTorque = Vec3.Zero;
                j.SubDrive = 0;
                j.SpringTorque = 0;
            }

            for (int i = 0; i < _rowCount; i++)
            {
                ref var r = ref _rows[i];
                if (IsHold(r))
                {
                    FinishHold(ref r, i);   // [yuk-cizelgesi]
                    continue;
                }

                if (r.Joint < 0)
                {
                    var tether = Tethers[~r.Joint];   // [d20-8] its pull, pulling (the impulse is negative)
                    tether.StepImpulse -= tether.Impulse;
                    continue;
                }

                var j = Joints[r.Joint];
                double imp = j.Impulse[r.Slot];
                // [cf-enerji-defteri] a drive's work and a friction row's heat: its force over the substep × how far the joint
                // moved in it (the rows' impulses inside a Gauss–Seidel solve push against each other, so theirs summed pass
                // by pass are not what the joint did)
                double work = PushWork(i, ref r, imp);
                if (IsDriveSlot(r.Slot)) j.WorkSince += work;
                else if (r.Slot == RoleFriction)
                {
                    if (j.YieldTorque > 0)   // [canli-hasar] metal that flows, or holds
                    {
                        j.Flows = imp <= r.Lo * (1 - 1e-9) ? 1 : imp >= r.Hi * (1 - 1e-9) ? -1 : 0;
                        if (j.Flows != 0) j.FlowWork -= work * (imp < 0 ? j.YieldTorque * h / -r.Lo : -j.YieldBack * h / r.Hi);
                    }

                    if (j.YieldTorque > 0 && j.Flows == 0) j.HoldSince += work;
                    else j.FrictionSince -= work;
                }
                else if (r.Slot == RoleSpring)
                {
                    // [sonum-isi] What its damper took is heat in the parts it joins, the rest the spring's. The row's push is −ks·x − kd·v, so
                    // it says itself what its damper pushed with; over the mean of the speeds before and after, as all work is. A damper alone: all of it.
                    double heat = j.SpringStiffness > 0 ? Math.Max(0, -j.SpringDamping * h * (imp * r.Gamma + r.BiasCoef * r.Err) * _rowHalves[i].Speed) : -work;
                    j.FrictionSince += heat;
                    j.SpringSince += work + heat;
                }
                else if (IsLimitSlot(r.Slot)) j.LimitSince += work;
                else j.HoldSince += work;
                if (r.Slot == RoleDrive) j.SubDrive = imp;
                if (r.Slot == RoleSpring) j.SpringTorque = imp / h;   // [spring]
                if (r.Angular) j.SubTorque += r.AC * imp + r.Before;
                else j.SubForce += r.LC * imp + r.Before;
            }

            MeterPoints();   // [cf-enerji-defteri] a struck point block
            if (_passing) PassThrough(h);   // [canli-hasar]

            for (int ji = 0; ji < Joints.Count; ji++)
            {
                var j = Joints[ji];
                if (!j.Enabled || j.Broken || JointAsleep(j)) continue; // [phys]
                var force = j.SubForce + j.RotorForce;
                var torque = j.SubTorque + j.RotorTorque;
                j.RotorForce = Vec3.Zero;
                j.RotorTorque = Vec3.Zero;
                j.StepDriveImpulse += j.SubDrive;
                if (j.DriveInertia > 0 && j.Drive == JointDrive.Velocity) j.DriveRun -= j.SubDrive / j.DriveInertia;   // [rotor-satir]
                j.StepForceImpulse += force;
                j.StepTorqueImpulse += torque;
                if (!SameWeldGroup(j.ParentSlot, j.ChildSlot)) NoteJointImpulse(j, force, torque);   // [weld]
                double f = force.Length / h, t = torque.Length / h;
                if (j.LoadFriction > 0)
                {
                    // [bearing] The next substep's bearing friction from the load it carries now; a slider's along its own
                    // axis is what it slides with, not a load on its bearing.
                    var load = force / h;
                    if (j.Kind == JointKind.Slider)
                    {
                        var along = (j.ParentBody?.Orientation ?? Quat.Identity).Rotate(j.AxisP);
                        load -= along * load.Dot(along);
                    }

                    j.BearingFriction = j.LoadFriction * load.Length;
                }
                double a = h / (1e-3 + h);
                j.ForceFilter += (f - j.ForceFilter) * a;
                j.TorqueFilter += (t - j.TorqueFilter) * a;
                if (j.ForceFilter > j.BreakForce || j.TorqueFilter > j.BreakTorque)
                {
                    j.Broken = true;
                    bool byForce = j.ForceFilter > j.BreakForce;
                    double value = byForce ? j.ForceFilter : j.TorqueFilter;
                    Report(new PhysicsEvent(Time, j.Id, PhysicsEventKind.JointBroken, EventCodes.JointBroken,
                        byForce ? $"bağlantı koptu ({value:F1} N)" : $"bağlantı koptu ({value:F2} N·m)",
                        byForce ? Invariant($"joint broke ({value:F1} N)") : Invariant($"joint broke ({value:F2} N·m)"), value, true));
                }
            }

            // The joints' speeds as the step ends. PrepareJoints reads them before the constraints act, so a slider pushed
            // against its end stop (or a shaft against a limit) reported the speed it was being pushed at, not zero.
            for (int ji = 0; ji < Joints.Count; ji++)
            {
                var j = Joints[ji];
                if (!j.Enabled || j.Broken || j.Kind == JointKind.Fixed || JointAsleep(j)) continue;
                var c = j.ChildBody;
                var pb = j.ParentBody;
                var axis = (pb?.Orientation ?? Quat.Identity).Rotate(j.AxisP);
                if (j.Kind == JointKind.Slider)
                {
                    var at = c.Position + c.Orientation.Rotate(j.AnchorC);
                    j.Speed = (c.PointVelocity(at) - (pb != null ? pb.PointVelocity(at) : Vec3.Zero)).Dot(axis);
                }
                else
                {
                    j.Speed = (c.AngularVelocity - (pb?.AngularVelocity ?? Vec3.Zero)).Dot(axis);
                }
            }
        }

        // ================================================================== queries

        /// <summary>Nearest hit along a ray (bodies and ground). <paramref name="filter"/> may exclude bodies.</summary>
        public bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, Func<SceneBody, bool>? filter = null, bool ground = true) =>
            RaycastIn(Bodies, origin, direction, maxDistance, out hit, filter, ground);

        /// <summary>
        /// [api-render] The same ray against <paramref name="among"/> only (the bodies a renderer found can be on it: a picture's
        /// tile, a shadow's way to the light), and the ground: a frame of a sheet in 35 pieces costs what one of a single body did.
        /// </summary>
        public bool RaycastAmong(Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, IReadOnlyList<SceneBody> among, bool ground = true) =>
            RaycastIn(among, origin, direction, maxDistance, out hit, null, ground);

        private bool RaycastIn(IReadOnlyList<SceneBody> bodies, Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, Func<SceneBody, bool>? filter, bool ground)
        {
            hit = default;
            var d = direction.Normalized();
            if (d.LengthSquared < 0.5) return false;
            double best = maxDistance;
            bool found = false;
            // [isi-gorus] the ground first, so a ray that meets it soon looks no farther among the bodies (one met at the same
            // distance still wins, as when the ground came last)
            double groundAt = GroundAlong(origin, d, best, ground);
            double reach = groundAt >= 0 && groundAt < best ? groundAt : best;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                var shape = b.EffectiveShape;
                if (shape == null) continue;
                if (shape.Kind == ShapeKind.Points && shape.Planes.Length == 0) continue;
                var oc = b.Position - origin;
                double tc = oc.Dot(d);
                double r = shape.BoundingRadius;
                if (tc < -r || tc - r > reach) continue;
                if ((oc - d * tc).LengthSquared > r * r) continue;
                if (filter != null && !filter(b)) continue;   // [isi-atis] after the sphere: most bodies are off the ray
                var lo = b.Orientation.InverseRotate(origin - b.Position);
                var ld = b.Orientation.InverseRotate(d);
                if (!b.RaycastSolid(shape, lo, ld, reach, out double t, out var nl) || t >= best || t > reach) continue;
                best = t;
                reach = Math.Min(reach, t);
                found = true;
                hit = new SceneRayHit { Distance = t, Point = origin + d * t, Normal = b.Orientation.Rotate(nl), Body = b, Material = b.Material };
            }

            if (ground && GroundEnabled)
            {
                double t = groundAt;
                if (t >= 0 && t < best)
                {
                    best = t;
                    found = true;
                    hit = GroundHit(origin, d, t);
                }
            }

            return found;
        }

        /// <summary>[isi-atis] How far along a ray (unit <paramref name="d"/>) the ground or the terrain is, within <paramref name="best"/>; −1: not met.</summary>
        private double GroundAlong(Vec3 origin, Vec3 d, double best, bool ground) =>
            !(ground && GroundEnabled) ? -1 : Terrain != null ? Terrain.Raycast(origin, d, best) : (d.Z < -1e-12 && origin.Z >= 0 ? -origin.Z / d.Z : origin.Z < 0 ? 0 : -1);

        private SceneRayHit GroundHit(Vec3 origin, Vec3 d, double t)
        {
            var p = origin + d * t;
            return new SceneRayHit { Distance = t, Point = p, Normal = GroundNormal(p.X, p.Y), Body = null, Material = GroundMaterialAt(p.X, p.Y) };
        }

        /// <summary>True when the point lies inside a solid body (other than <paramref name="ignore"/>) or under the ground.</summary>
        public bool IsInsideSolid(Vec3 p, double margin = 0, RigidBody? ignore = null)
        {
            if (GroundEnabled && TerrainSeparation(p, out _) < margin) return true;
            foreach (var b in Bodies)
            {
                if (b == ignore || !b.Collides) continue;
                var s = b.EffectiveShape;
                if (s == null || !s.HasSolid) continue;
                var local = b.Orientation.InverseRotate(p - b.Position);
                if (local.LengthSquared > (s.BoundingRadius + margin) * (s.BoundingRadius + margin)) continue;
                if (b.SignedDistanceSolid(s, local, margin, out double d, out _) && d < margin) return true;
            }

            return false;
        }

        /// <summary>
        /// Ground probe for a tyre: the deepest of a fan of rays in the wheel plane (straight down
        /// plus ±30° and ±60° when there are slopes or obstacles nearby).
        /// </summary>
        internal bool ProbeWheel(RigidBody owner, Vec3 hub, Vec3 down, Vec3 forward, double radius, out SceneRayHit hit, out Vec3 rayDir)
        {
            hit = default;
            rayDir = down;
            _nearby.Clear();
            double reach = radius + 0.02;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                var s = i < _shapes.Length ? _shapes[i] : null;
                if (b == owner || s == null || !s.HasSolid || b.Slot != i) continue;
                if (_lo[i].X > hub.X + reach || _hi[i].X < hub.X - reach || _lo[i].Y > hub.Y + reach || _hi[i].Y < hub.Y - reach ||
                    _lo[i].Z > hub.Z + reach || _hi[i].Z < hub.Z - reach) continue;
                _nearby.Add(i);
            }

            bool flat = Terrain == null || (Terrain is PlaneTerrain pt && pt.IsFlat);
            int rays = _nearby.Count == 0 && flat ? 1 : 5;
            double bestPen = double.NegativeInfinity;
            bool found = false;
            for (int k = 0; k < rays; k++)
            {
                double ang = rays == 1 ? 0 : (k - 2) * (Math.PI / 6);
                var dir = rays == 1 ? down : (down * Math.Cos(ang) + forward * Math.Sin(ang)).Normalized();
                if (!ProbeRay(hub, dir, radius, out var h)) continue;
                double pen = radius - h.Distance;
                if (pen > bestPen)
                {
                    bestPen = pen;
                    hit = h;
                    rayDir = dir;
                    found = true;
                }
            }

            return found;
        }

        private bool ProbeRay(Vec3 origin, Vec3 d, double maxDistance, out SceneRayHit hit)
        {
            hit = default;
            double best = maxDistance;
            bool found = false;
            foreach (int i in _nearby)
            {
                var b = Bodies[i];
                var shape = _shapes[i]!;
                var lo = b.Orientation.InverseRotate(origin - b.Position);
                var ld = b.Orientation.InverseRotate(d);
                if (!b.RaycastSolid(shape, lo, ld, best, out double t, out var nl) || t >= best) continue;
                best = t;
                found = true;
                hit = new SceneRayHit { Distance = t, Point = origin + d * t, Normal = b.Orientation.Rotate(nl), Body = b, Material = b.Material };
            }

            if (GroundEnabled)
            {
                double t;
                if (Terrain == null) t = d.Z < -1e-12 ? (origin.Z <= 0 ? 0 : -origin.Z / d.Z) : (origin.Z < 0 ? 0 : -1);
                else t = Terrain.Raycast(origin, d, best);
                if (t >= 0 && t < best)
                {
                    found = true;
                    var p = origin + d * t;
                    hit = new SceneRayHit { Distance = t, Point = p, Normal = GroundNormal(p.X, p.Y), Body = null, Material = GroundMaterialAt(p.X, p.Y) };
                }
            }

            return found;
        }

        /// <summary>Total kinetic energy of the dynamic bodies (J).</summary>
        public double KineticEnergy()
        {
            double e = 0;
            foreach (var b in Bodies) e += b.KineticEnergy;
            return e;
        }

        /// <summary>Total gravitational potential energy relative to z = 0 (J).</summary>
        public double PotentialEnergy()
        {
            double e = 0;
            foreach (var b in Bodies)
                if (!b.IsStatic)
                    e -= b.Mass * Gravity.Dot(b.Position);
            return e;
        }
    }
}
