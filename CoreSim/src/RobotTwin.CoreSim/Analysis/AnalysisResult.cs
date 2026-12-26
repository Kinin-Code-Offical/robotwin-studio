using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>Serial text a board printed, with the simulated time it appeared.</summary>
    public sealed class SerialLine
    {
        public double Time { get; set; }
        public string Board { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
    }

    public sealed class EventLine
    {
        public double Time { get; set; }
        public string Source { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;

        /// <summary>[api-olaylar] The event's permanent code (EventCodes); empty in recordings made before it.</summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>[ai-ozet] The message in English, as the API gives it (<see cref="Message"/> stays the app's Turkish); empty in recordings made before it.</summary>
        public string English { get; set; } = string.Empty;

        /// <summary>[ai-ozet] The event's number (an impact's force in N, a part's temperature …), NaN when it has none.</summary>
        public double Value { get; set; } = double.NaN;

        /// <summary>[h-temas-kuvvet] The event's measured quantities (an impact's duration_s, impulse_ns, where it was …); null in files written before they were kept.</summary>
        public Dictionary<string, double>? Data { get; set; }
    }

    /// <summary>
    /// [unified-timeline] One pin of a board over the run, as its chip's own logic analyzer saw it: the level at
    /// <see cref="Start"/> and every change after it (each edge flips the level).
    /// </summary>
    public sealed class LogicTrack
    {
        public string Board { get; set; } = string.Empty;

        /// <summary>"D13", "A0".</summary>
        public string Pin { get; set; } = string.Empty;

        public double Start { get; set; }

        public bool Initial { get; set; }

        public List<double> Edges { get; } = new List<double>();

        /// <summary>More edges than are kept (a fast PWM by software): the first ones are kept.</summary>
        public bool Truncated { get; set; }

        /// <summary>The level at <paramref name="t"/>.</summary>
        public bool LevelAt(double t)
        {
            int lo = 0, hi = Edges.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (Edges[mid] <= t) lo = mid + 1;
                else hi = mid;
            }

            return Initial ^ ((lo & 1) == 1);
        }
    }

    /// <summary>[unified-timeline] An interrupt handler's run on a board: from its entry to its RETI.</summary>
    public sealed class InterruptSpan
    {
        public string Board { get; set; } = string.Empty;

        /// <summary>The datasheet's name of the vector ("TIMER0_OVF").</summary>
        public string Vector { get; set; } = string.Empty;

        public double Start { get; set; }

        public double End { get; set; }
    }

    /// <summary>A rigid body of the run, for 3D playback (pose channels "body/{Id}/…").</summary>
    public sealed class BodyInfo
    {
        public string Id { get; set; } = string.Empty;
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        /// <summary>"box", "sphere", "cylinder" (body z), "mesh".</summary>
        public string Shape { get; set; } = "box";

        /// <summary>Box half extents, or (radius, radius, half height) for a cylinder, radius for a sphere.</summary>
        public Vec3 Size { get; set; }

        public bool IsStatic { get; set; }
        public Vec3 StaticPosition { get; set; }
        public Quat StaticOrientation { get; set; } = Quat.Identity;
        public uint Color { get; set; } = 0xFFB0B4BA;
        public double Mass { get; set; }

        /// <summary>Mesh in the body frame (flattened xyz) for mesh bodies; null = draw the size box.</summary>
        public float[]? MeshVertices { get; set; }

        public int[]? MeshIndices { get; set; }
    }

    /// <summary>All loads on one part at one sample (body frame).</summary>
    public sealed class LoadSample
    {
        /// <summary>
        /// [darbe-yuku] The blow in one load: its force at its peak (the part's frame), how long it lasts, half a sine (0: none of it is a
        /// blow's), and when it started against the hardest one (s; two corners land one after the other). Where the part itself was
        /// struck there: how fast (m/s, as an elastic blow of the same peak) and what mass it stopped (kg); else 0. And whose blow it is:
        /// the body that was struck, and when (the scene's time; neither is kept in a file).
        /// </summary>
        internal readonly struct Blow
        {
            public Blow(Vec3 force, double time, double from, double speed = 0, double mass = 0, string? by = null, double at = 0)
            {
                By = by;
                At = at;
                Force = force;
                Time = time;
                From = from;
                Speed = speed;
                Mass = mass;
            }

            public readonly Vec3 Force;
            public readonly double Time, From, Speed, Mass;
            public readonly string? By;
            public readonly double At;
        }

        public double Time { get; set; }
        public Vec3 Gravity { get; set; }
        public Vec3 Omega { get; set; }
        public Vec3 Acceleration { get; set; }

        /// <summary>[fem-yukler] How fast its spin changes (rad/s², body frame); zero in a file written before it was kept.</summary>
        public Vec3 AngularAcceleration { get; set; }

        /// <summary>[fem-yukler] The body's mass then (kg; 0 in an older file) and whether it stood fixed in the world.</summary>
        public double Mass { get; set; }

        public bool Fixed { get; set; }

        public List<(Vec3 Point, Vec3 Force, byte Kind)> Loads { get; } = new List<(Vec3, Vec3, byte)>();

        public const byte KindContact = 0, KindJoint = 1, KindJointTorque = 2, KindRope = 3;

        /// <summary>
        /// [hf-render] Which touch each load is of, beside <see cref="Loads"/>: k + 1 a place of touch k, −(k + 1) one of the two
        /// forces that make the couple at the place before it, 0 none (a joint's). Empty in a file written before it was kept.
        /// </summary>
        internal List<short> TouchOf { get; } = new List<short>();

        /// <summary>[hf-render] Which way each touch pushes into the part (its frame); zero for a push or a rope, the surface there says it.</summary>
        internal List<Vec3> Touches { get; } = new List<Vec3>();

        /// <summary>
        /// [darbe-yuku] The blow in each load, beside <see cref="Loads"/>; empty where nothing struck. The loads are those
        /// <see cref="BlowAt"/> after the hardest starts, when they are largest.
        /// </summary>
        internal List<Blow> Blows { get; } = new List<Blow>();

        /// <summary>
        /// [montaj-kipleri] The blows on the parts this one is joined to, itself among them, with when each starts against the hardest one
        /// (s); empty for a part that stands alone. Not kept in a file.
        /// </summary>
        internal List<(Recording.JoinedBlow Blow, double From)> Joined { get; } = new List<(Recording.JoinedBlow, double)>();

        /// <summary>[darbe-yuku] How long after the hardest blow's start these loads are (s).</summary>
        public double BlowAt { get; internal set; }

        /// <summary>[darbe-yuku] Whether something struck the part then.</summary>
        internal bool Struck => Blows.Count > 0;

        /// <summary>[darbe-yuku] A blow's force as a share of its peak, <paramref name="t"/> after its start: half a sine as long as it lasts.</summary>
        internal static double Pulse(double t, double lasts) => t > 0 && t < lasts ? Math.Sin(Math.PI * t / lasts) : 0;

        /// <summary>[darbe-yuku] These loads with each blow at <paramref name="share"/> of its peak, <paramref name="t"/> after the hardest one starts.</summary>
        internal LoadSample After(double t, Func<Blow, double> share) => With((f, b) => f + b.Force * (share(b) - Pulse(BlowAt - b.From, b.Time)), t);

        /// <summary>
        /// [kabuk-gerilme] Another body's loads taken in, where the two are one part: <paramref name="turn"/> and <paramref name="shift"/> bring its frame into
        /// this one's. The blows on both are then read at one moment, the one of the body loaded harder.
        /// </summary>
        internal void Include(LoadSample other, Quat turn, Vec3 shift)
        {
            bool struck = Struck || other.Struck;
            double at = !other.Struck || Struck && Magnitude >= other.Magnitude ? BlowAt : other.BlowAt;
            if (struck)
                while (Blows.Count < Loads.Count) Blows.Add(default);
            if (Struck && at != BlowAt)
                for (int k = 0; k < Loads.Count; k++)
                    Loads[k] = (Loads[k].Point, Loads[k].Force + Blows[k].Force * (Pulse(at - Blows[k].From, Blows[k].Time) - Pulse(BlowAt - Blows[k].From, Blows[k].Time)), Loads[k].Kind);
            int touches = Touches.Count;
            for (int k = 0; k < other.Loads.Count; k++)
            {
                var (p, f, kind) = other.Loads[k];
                var b = k < other.Blows.Count ? other.Blows[k] : default;
                f += b.Force * (Pulse(at - b.From, b.Time) - Pulse(other.BlowAt - b.From, b.Time));
                Loads.Add((turn.Rotate(p) + shift, turn.Rotate(f), kind));
                int of = k < other.TouchOf.Count ? other.TouchOf[k] : 0;
                TouchOf.Add((short)(of > 0 ? of + touches : of < 0 ? of - touches : 0));
                if (struck) Blows.Add(new Blow(turn.Rotate(b.Force), b.Time, b.From, b.Speed, b.Mass, b.By, b.At));
            }

            foreach (var n in other.Touches) Touches.Add(turn.Rotate(n));
            Mass += other.Mass;
            if (struck) BlowAt = at;
        }

        /// <summary>[darbe-yuku] The blow alone, the share of it that lasts <paramref name="lasts"/> from <paramref name="from"/>, at its peak.</summary>
        internal LoadSample BlowAlone(double lasts, double from)
        {
            var s = With((_, b) => b.Time == lasts && b.From == from ? b.Force : Vec3.Zero, 0);
            s.Gravity = s.Omega = s.Acceleration = s.AngularAcceleration = Vec3.Zero;
            return s;
        }

        private LoadSample With(Func<Vec3, Blow, Vec3> force, double at)
        {
            var s = new LoadSample
            {
                Time = Time, Gravity = Gravity, Omega = Omega, Acceleration = Acceleration, AngularAcceleration = AngularAcceleration, Mass = Mass, Fixed = Fixed, BlowAt = at
            };
            for (int k = 0; k < Loads.Count; k++)
            {
                var (p, f, kind) = Loads[k];
                s.Loads.Add((p, force(f, k < Blows.Count ? Blows[k] : default), kind));
            }

            s.TouchOf.AddRange(TouchOf);
            s.Touches.AddRange(Touches);
            s.Blows.AddRange(Blows);
            s.Joined.AddRange(Joined);
            return s;
        }

        /// <summary>[hf-render] The touches put together: each one's places with their forces and couples. A load of no known touch is one of its own.</summary>
        internal List<Fem.TouchLoad> Touching()
        {
            var all = new List<Fem.TouchLoad>();
            var by = new Dictionary<int, Fem.TouchLoad>();
            for (int k = 0; k < Loads.Count; k++)
            {
                var (p, f, kind) = Loads[k];
                if (kind == KindJoint || kind == KindJointTorque) continue;
                int of = k < TouchOf.Count ? TouchOf[k] : 0;
                if (of < 0 && by.TryGetValue(-of, out var last) && last.Places.Count > 0)
                {
                    var (at, force, moment) = last.Places[last.Places.Count - 1];
                    last.Places[last.Places.Count - 1] = (at, force, moment + (p - at).Cross(f));
                    continue;
                }

                if (of <= 0 || !by.TryGetValue(of, out var touch))
                {
                    touch = new Fem.TouchLoad(of > 0 && of <= Touches.Count ? Touches[of - 1] : Vec3.Zero);
                    all.Add(touch);
                    if (of > 0) by[of] = touch;
                }

                touch.Places.Add((p, f, Vec3.Zero));
            }

            return all;
        }

        /// <summary>How hard the part is loaded (N): its loads' sizes added up, a joint's couple as two forces 10 mm apart.</summary>
        public double Magnitude
        {
            get
            {
                double s = 0;
                for (int k = 0; k < Loads.Count; k++)
                    if (Loads[k].Kind != KindContact || k >= TouchOf.Count || TouchOf[k] >= 0) s += Loads[k].Force.Length;   // a face's friction counts once, not its couple's arms too
                return s;
            }
        }
    }

    /// <summary>One solved instant of a part's stress analysis.</summary>
    public sealed class StressFrame
    {
        public double Time { get; set; }
        public float[] VonMises { get; set; } = Array.Empty<float>();

        /// <summary>3 per node (m).</summary>
        public float[] Displacement { get; set; } = Array.Empty<float>();

        public double MaxVonMises { get; set; }

        /// <summary>[thermal] Part temperature at this instant (°C); its strength and thermal strain follow it.</summary>
        public double Temperature { get; set; } = double.NaN;
        public double MaxDisplacement { get; set; }
        public double MinSafetyFactor { get; set; }

        /// <summary>
        /// [katman-dayanimi] The largest share of what the planes between its layers or along its grain bear that they are asked for (1: it comes apart
        /// there), and at which node; 0 for a material as strong every way. <see cref="Used"/>: each node's share of what it bears there, of its yield
        /// or of such a plane's strength, whichever is nearer (empty where only the yield counts).
        /// </summary>
        public double Split { get; set; }

        public int SplitNode { get; set; } = -1;
        public float[] Used { get; set; } = Array.Empty<float>();

        /// <summary>It is a weak plane that gives first, not the material.</summary>
        public bool SplitsFirst => Split * MinSafetyFactor > 1 - 1e-9;

        /// <summary>A node's share of what it bears (1: it gives): of its yield, or of its layers' or its grain's strength where they are nearer to parting.</summary>
        public double UsedAt(int node, double yield) =>
            node < Used.Length ? Used[node] : node < VonMises.Length ? VonMises[node] / Math.Max(1, yield) : double.NaN;

        /// <summary>The largest of them.</summary>
        public double UsedMost(double yield) => Split > 0 ? 1 / MinSafetyFactor : MaxVonMises / Math.Max(1, yield);

        /// <summary>The part works harder in this one: by its largest stress, or by how near it is to giving where that is not the same.</summary>
        internal bool Harder(StressFrame than) => Split > 0 || than.Split > 0 ? MinSafetyFactor < than.MinSafetyFactor : MaxVonMises > than.MaxVonMises;

        public double ReactionRatio { get; set; }
        public double TotalLoad { get; set; }
        public int Iterations { get; set; }
        public int LoadCount { get; set; }

        /// <summary>[hf-render] The same solution at another time (its fields shared, not copied).</summary>
        internal StressFrame At(double time)
        {
            var f = (StressFrame)MemberwiseClone();
            f.Time = time;
            return f;
        }
    }

    /// <summary>Structural result of one part: its mesh (body frame) and the solved instants.</summary>
    public sealed class StressResult
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Method { get; set; } = "tet";
        public string Material { get; set; } = string.Empty;
        public double Yield { get; set; }
        public double ElementSize { get; set; }
        public int Order { get; set; } = 2;

        /// <summary>Node coordinates (body frame, xyz).</summary>
        public float[] Nodes { get; set; } = Array.Empty<float>();

        /// <summary>Elements (10 or 4 nodes each, flattened) — tetrahedra; for beams the node chain.</summary>
        public int[] Elements { get; set; } = Array.Empty<int>();

        /// <summary>Boundary triangles (6 node indices each: a b c ab bc ca; −1 for linear).</summary>
        public int[] Surface { get; set; } = Array.Empty<int>();

        /// <summary>Beam: section width/height or diameter (m) and circular flag.</summary>
        public double BeamWidth { get; set; }
        public double BeamHeight { get; set; }
        public bool BeamCircular { get; set; }

        /// <summary>Critical instant as the exact discrete problem (for export to another solver): nodal forces incl. body loads, fixed DOFs, material.</summary>
        public double[]? ExportForces { get; set; }
        public int[]? ExportFixed { get; set; }
        public double ExportYoung { get; set; }
        public double ExportPoisson { get; set; }
        public double ExportTime { get; set; }

        /// <summary>Mesh convergence of the largest stress at the critical instant: relative change on a finer mesh, NaN if not checked.</summary>
        public double MeshChange { get; set; } = double.NaN;

        /// <summary>[hf-render] The mesh was chosen for the part's largest stress (made finer where it works hardest), and whether that stress settled with it.</summary>
        public bool MeshChosen { get; set; }

        public bool MeshSettled { get; set; } = true;

        /// <summary>[convergence] The three-grid study: the fine mesh's convergence index and the grid-independent value (Pa), NaN if not run.</summary>
        public double MeshGci { get; set; } = double.NaN;

        public double MeshExtrapolated { get; set; } = double.NaN;

        /// <summary>Beam: direction of the section height (thinnest side) in the body frame.</summary>
        public Vec3 BeamUp { get; set; } = Vec3.UnitZ;

        /// <summary>[katman-dayanimi] The planes it may part along lie between layers (else along a grain); told by its frames' <see cref="StressFrame.Split"/>.</summary>
        public bool Layered { get; set; }

        /// <summary>[gevrek-olcut] It breaks without flowing: its frames' <see cref="StressFrame.Split"/> is the share of what it bears, pulled and pressed.</summary>
        public bool Brittle { get; set; }

        /// <summary>How much of a print is solid (1: all of it): its stiffness and strength are its material's by as much.</summary>
        public double Solidity { get; set; } = 1;

        /// <summary>[lif-esnekligi] The way its fibres run or its layers are stacked, in the part's frame; zero for a material as stiff every way.</summary>
        public Vec3 Grain { get; set; }

        internal Fem.FibreStiffness? Fibres => Fem.FibreStiffness.Of(Stuff, Grain);

        /// <summary>What it was solved as.</summary>
        internal Fem.StructuralMaterial Stuff => Fem.StructuralMaterial.For(Material).Filled(Solidity);

        public List<StressFrame> Frames { get; } = new List<StressFrame>();

        /// <summary>[yorulma-cevrim] Miner's damage of one pass of the run at each node (empty in a file written before it was kept: then from the frames).</summary>
        public float[] Damage { get; set; } = Array.Empty<float>();

        /// <summary>[fatigue] The S-N fatigue check over the run, or null when there was too little of it.</summary>
        public Fem.FatigueResult? Fatigue { get; set; }

        /// <summary>[modal] The part's lowest natural frequencies and mode shapes, or null when not asked for.</summary>
        public Fem.ModalResult? Modal { get; set; }

        /// <summary>Body centre relative to the object origin (object frame): the mesh nodes are in the body frame.</summary>
        public Vec3 BodyOffset { get; set; }

        /// <summary>Rotation of the body relative to the object (object frame): a wheel's body is its model turned so the
        /// cylinder axis runs along the axle. Mesh and grid coordinates are in the body frame.</summary>
        public Quat BodyTurn { get; set; } = Quat.Identity;
        public List<string> Notes { get; } = new List<string>();
        public int NodeCount => Nodes.Length / 3;
        public int NodesPerElement => Method == "beam" ? 2 : Order == 2 ? 10 : 4;

        public StressFrame? Critical
        {
            get
            {
                StressFrame? most = null;
                foreach (var f in Frames)
                    if (most == null || f.Harder(most)) most = f;
                return most;
            }
        }

        public Vec3 Node(int i) => new Vec3(Nodes[3 * i], Nodes[3 * i + 1], Nodes[3 * i + 2]);
    }

    /// <summary>Spatial temperature result of one board or part.</summary>
    public sealed class ThermalResult
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Kind { get; set; } = "board";

        /// <summary>Centre of the heated body relative to the object origin (object frame): where the grid sits.</summary>
        public Vec3 BodyOffset { get; set; }

        /// <summary>Rotation of the body relative to the object (object frame): a wheel's body is its model turned so the
        /// cylinder axis runs along the axle. Mesh and grid coordinates are in the body frame.</summary>
        public Quat BodyTurn { get; set; } = Quat.Identity;
        public int Nx { get; set; }
        public int Ny { get; set; }
        public int Nz { get; set; }
        public double Dx { get; set; }
        public double Dy { get; set; }
        public double Dz { get; set; }
        public Vec3 Origin { get; set; }
        public List<double> Times { get; } = new List<double>();
        public List<float[]> Frames { get; } = new List<float[]>();

        /// <summary>Peak / mean temperature at every thermal step (for the time plot).</summary>
        public List<(double Time, double Max, double Mean, double Power)> History { get; } = new List<(double, double, double, double)>();

        /// <summary>Named heat sources (label, x, y in grid metres) for the map overlay.</summary>
        public List<(string Name, double X, double Y)> Sources { get; } = new List<(string, double, double)>();

        public List<string> Notes { get; } = new List<string>();
        public string Material { get; set; } = string.Empty;
        public double PeakTemperature => History.Count == 0 ? double.NaN : History.Max(h => h.Max);
    }

    /// <summary>Offline flow result for one body.</summary>
    public sealed class CfdResult
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool Is3D { get; set; }
        public string Axis { get; set; } = "+X";
        public int Nx { get; set; }
        public int Ny { get; set; }

        /// <summary>3D: number of cells along the third axis (fields below are the mid slice).</summary>
        public int Nz { get; set; } = 1;

        /// <summary>Cell size (m).</summary>
        public double Dx { get; set; }

        public double Speed { get; set; }
        public double ReferenceLength { get; set; }

        /// <summary>Reference (frontal) area, m² (3D) or m²/m (2D, per unit span).</summary>
        public double ReferenceArea { get; set; }

        public double ReynoldsPhysical { get; set; }
        public double ReynoldsLattice { get; set; }
        public double Tau { get; set; }
        public double LatticeSpeed { get; set; }
        public double AirDensity { get; set; } = 1.2;
        public double TimeStep { get; set; }
        public List<double> Times { get; } = new List<double>();
        public List<double> Cd { get; } = new List<double>();
        public List<double> Cl { get; } = new List<double>();
        public List<double> Cs { get; } = new List<double>();

        /// <summary>Slice fields (nx·ny, lattice → physical: velocity m/s, pressure Pa gauge).</summary>
        public float[] Ux { get; set; } = Array.Empty<float>();

        public float[] Uy { get; set; } = Array.Empty<float>();
        public float[] Pressure { get; set; } = Array.Empty<float>();
        public float[] Vorticity { get; set; } = Array.Empty<float>();
        public bool[] Solid { get; set; } = Array.Empty<bool>();

        /// <summary>3D only: full velocity magnitude (m/s) for VTK export, possibly coarsened.</summary>
        public float[]? Speed3D { get; set; }

        public int Coarse3D { get; set; } = 1;
        public List<float[]> Streamlines { get; } = new List<float[]>();
        public double MeanCd { get; set; }
        public double MeanCl { get; set; }
        public double Strouhal { get; set; }

        /// <summary>3D: frontal area over the domain cross-section.</summary>
        public double BlockageRatio { get; set; }

        /// <summary>Grid convergence index of Cd (fraction; NaN when no grid study was run).</summary>
        public double GridUncertainty { get; set; } = double.NaN;

        /// <summary>True when the force settled (successive averaging windows within 1 %).</summary>
        public bool Converged { get; set; }

        /// <summary>Estimated y+ of the first fluid node off the wall (boundary-layer resolution).</summary>
        public double WallYPlus { get; set; }

        /// <summary>Mean drag force (N) at the physical speed.</summary>
        public double DragForce => Is3D ? Force.Length : 0.5 * AirDensity * Speed * Speed * ReferenceArea * MeanCd;

        /// <summary>Recording time of this flow frame (s).</summary>
        public double Time { get; set; }

        /// <summary>3D: world position of grid cell (0,0,0)'s corner and the grid axes (x = along the relative wind).</summary>
        public Vec3 Origin { get; set; }
        public Vec3 AxisX { get; set; } = Vec3.UnitX;
        public Vec3 AxisY { get; set; } = Vec3.UnitY;
        public Vec3 AxisZ { get; set; } = Vec3.UnitZ;

        /// <summary>3D: aerodynamic force on the assembly (N, world frame).</summary>
        public Vec3 Force { get; set; }

        /// <summary>
        /// [air] Smoke particles carried by the air at this instant: x, y, z (m, world) and vx, vy, vz (m/s) each. Only the
        /// ones moving faster than a few per cent of the run's top speed are kept: still air stays invisible.
        /// </summary>
        public float[]? Tracers { get; set; }

        /// <summary>
        /// [render] 3D: the flow's velocity (world, m/s, 3 per cell), gauge pressure (Pa) and solid cells on the grid coarsened
        /// by <see cref="Field3DCoarse"/> cells along each axis (each coarse cell the mean of its fluid cells), for streamlines
        /// and section planes through the recorded air (<see cref="AirField"/>); null in recordings made before they were kept.
        /// </summary>
        public float[]? Velocity3D { get; set; }

        public float[]? Pressure3D { get; set; }
        public bool[]? Solid3D { get; set; }
        public int Field3DCoarse { get; set; } = 1;

        /// <summary>
        /// [hava-ince] The air close round the parts on the finer cells it was solved on there: its box (<see cref="Nx"/>, <see cref="Dx"/>,
        /// <see cref="Origin"/>) and 3D field only; null when the whole air was solved on one grid. <see cref="AirField"/> reads both.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public CfdResult? Near { get; set; }

        /// <summary>[render] Keeps the frame's 3D field from a solved grid (velocity world m/s, pressure Pa, solid), coarsened.</summary>
        public void KeepField(Func<int, int, int, (Vec3 Velocity, double Pressure, bool Solid)> cell)
        {
            var (k, v, p, s) = AirField.Coarsen(Nx, Ny, Nz, cell);
            Field3DCoarse = k;
            Velocity3D = v;
            Pressure3D = p;
            Solid3D = s;
        }

        public List<string> Notes { get; } = new List<string>();
    }

    /// <summary>
    /// [analysis] Everything an offline run produced. Saved as a .rwanalysis file (zip: JSON metadata,
    /// binary channel data, meshes and fields), normally next to the world file.
    /// </summary>
    /// <summary>[render] A cable's rope over the recording: its points (world, m) and whether each plug is still in its pin.</summary>
    public sealed class CableTrack
    {
        public string CableId { get; set; } = string.Empty;

        public List<double> Times { get; } = new List<double>();
        public List<float[]> Points { get; } = new List<float[]>();
        public List<byte> Plugs { get; } = new List<byte>();

        public void Add(double time, IReadOnlyList<Vec3> pts, bool plugA, bool plugB)
        {
            var a = new float[pts.Count * 3];
            for (int i = 0; i < pts.Count; i++)
            {
                a[3 * i] = (float)pts[i].X;
                a[3 * i + 1] = (float)pts[i].Y;
                a[3 * i + 2] = (float)pts[i].Z;
            }

            Times.Add(time);
            Points.Add(a);
            Plugs.Add((byte)((plugA ? 1 : 0) | (plugB ? 2 : 0)));
        }

        /// <summary>The rope at a time: the recorded frames around it blended (they hold the same number of points).</summary>
        public (Vec3[] Points, bool PlugA, bool PlugB)? At(double time)
        {
            int n = Times.Count;
            if (n == 0) return null;
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Times[mid] <= time) lo = mid;
                else hi = mid - 1;
            }

            int j = Math.Min(n - 1, lo + 1);
            var a = Points[lo];
            var b = Points[j];
            double w = j == lo || Times[j] <= Times[lo] || b.Length != a.Length ? 0 : Math.Max(0, Math.Min(1, (time - Times[lo]) / (Times[j] - Times[lo])));
            var r = new Vec3[a.Length / 3];
            for (int i = 0; i < r.Length; i++)
            {
                double x = a[3 * i], y = a[3 * i + 1], z = a[3 * i + 2];
                if (w > 0)
                {
                    x += (b[3 * i] - x) * w;
                    y += (b[3 * i + 1] - y) * w;
                    z += (b[3 * i + 2] - z) * w;
                }

                r[i] = new Vec3(x, y, z);
            }

            byte plugs = Plugs[lo];
            return (r, (plugs & 1) != 0, (plugs & 2) != 0);
        }
    }

    /// <summary>[vapour] The puffs of vapour over the recording, for the replay: each one's place, size, kind and contents.</summary>
    public sealed class VapourTrack
    {
        /// <summary>[vapour] One puff in a frame.</summary>
        public readonly struct Puff
        {
            public Puff(Vec3 position, float radius, string species, float vapourDensity, float mistDensity, float temperature)
            {
                Position = position;
                Radius = radius;
                Species = species;
                VapourDensity = vapourDensity;
                MistDensity = mistDensity;
                Temperature = temperature;
            }

            public Vec3 Position { get; }
            public float Radius { get; }
            public string Species { get; }

            /// <summary>Its vapour above the room's (kg/m³).</summary>
            public float VapourDensity { get; }

            /// <summary>Its mist (kg of droplets per m³).</summary>
            public float MistDensity { get; }

            public float Temperature { get; }

            /// <summary>How opaque its mist makes it across its middle (fresh steam's 5 µm droplets).</summary>
            public double Opacity => Sandbox.WorldPhysics.MistOpacity(MistDensity, Radius);
        }

        /// <summary>[vapour] A drop of condensate on a part in a frame: where, its surface's normal, its mass and what it is.</summary>
        public readonly struct Drop
        {
            public Drop(Vec3 position, Vec3 normal, float kg, string species)
            {
                Position = position;
                Normal = normal;
                Kg = kg;
                Species = species;
            }

            public Vec3 Position { get; }
            public Vec3 Normal { get; }
            public float Kg { get; }
            public string Species { get; }

            /// <summary>How wide it sits on the surface (m): a hemispherical cap of its mass.</summary>
            public double Width => 2 * Math.Pow(3 * Kg / (2 * Math.PI * (Mechanics.LiquidKind.Find(Species) ?? Mechanics.LiquidKind.Water).Density), 1.0 / 3);
        }

        public List<double> Times { get; } = new List<double>();
        public List<Puff[]> Frames { get; } = new List<Puff[]>();

        /// <summary>[vapour] The condensate on the parts at each frame (empty in recordings made before it was kept).</summary>
        public List<Drop[]> Drops { get; } = new List<Drop[]>();

        public void Add(double time, IReadOnlyList<Sandbox.WorldPhysics.VapourParcel> parcels) => Add(time, parcels, Array.Empty<(Vec3, Vec3, double, string)>());

        /// <summary>[buhar-hacim] The solved air round each steaming liquid at each frame (empty in recordings made before it was), and how many of the frame's puffs are its cells' (the rest are on their own).</summary>
        public List<SteamFrame[]> Steam { get; } = new List<SteamFrame[]>();

        public List<int> Solved { get; } = new List<int>();

        /// <summary>[buhar-hacim] The solved air at a frame (none when it was not recorded).</summary>
        public SteamFrame[] SteamAt(int frame) => frame >= 0 && frame < Steam.Count ? Steam[frame] : Array.Empty<SteamFrame>();

        /// <summary>[buhar-hacim] A frame of a world's steam: its puffs, what has condensed and the solved air.</summary>
        public void Add(double time, Sandbox.WorldPhysics physics)
        {
            Add(time, physics.Vapour, physics.Condensate);
            var airs = new List<SteamFrame>();
            foreach (var a in physics.Steam)
                if (SteamFrame.Of(a, Steam.Count > 0 && airs.Count < Steam[Steam.Count - 1].Length ? Steam[Steam.Count - 1][airs.Count] : null) is { } f) airs.Add(f);
            while (Steam.Count < Frames.Count - 1)
            {
                Steam.Add(Array.Empty<SteamFrame>());
                Solved.Add(0);
            }

            Steam.Add(airs.ToArray());
            Solved.Add(physics.SolvedVapour);
        }

        public void Add(double time, IReadOnlyList<Sandbox.WorldPhysics.VapourParcel> parcels, IReadOnlyList<(Vec3 Position, Vec3 Normal, double Kg, string Species)> condensate)
        {
            var frame = new Puff[parcels.Count];
            for (int i = 0; i < parcels.Count; i++)
            {
                var v = parcels[i];
                frame[i] = new Puff(v.Position, (float)v.Radius, v.Species, (float)v.VapourDensity, (float)v.MistDensity, (float)v.Temperature);
            }

            var drops = new Drop[condensate.Count];
            for (int i = 0; i < condensate.Count; i++)
            {
                var c = condensate[i];
                drops[i] = new Drop(c.Position, c.Normal, (float)c.Kg, c.Species);
            }

            Times.Add(time);
            Frames.Add(frame);
            Drops.Add(drops);
        }

        /// <summary>
        /// [kayit-eksik] Every list as long as the frames. A file leaves out what no frame had, and a render carried on from one
        /// then put its next frame's drops first in the list: they were drawn on the run's start.
        /// </summary>
        internal void Even()
        {
            while (Drops.Count < Frames.Count) Drops.Add(Array.Empty<Drop>());
            while (Steam.Count < Frames.Count) Steam.Add(Array.Empty<SteamFrame>());
            while (Solved.Count < Frames.Count) Solved.Add(0);
        }

        /// <summary>[render-olay-kalan] What it holds, in bytes (near enough to keep it under a limit).</summary>
        internal double Bytes
        {
            get
            {
                double b = 0;
                for (int i = 0; i < Frames.Count; i++) b += Frames[i].Length * 48 + DropsAt(i).Length * 64 + SteamAt(i).Where(f => i == 0 || Array.IndexOf(SteamAt(i - 1), f) < 0).Sum(f => (double)f.Size);
                return b;
            }
        }

        /// <summary>[render-olay-kalan] Drops every second frame (the first and the last stay).</summary>
        internal void Thin()
        {
            int n = Frames.Count;
            if (n < 3) return;
            void Every<T>(List<T> list)
            {
                if (list.Count < n) return;
                var kept = Enumerable.Range(0, n).Where(k => k % 2 == 0 || k == n - 1).Select(k => list[k]).ToList();
                list.Clear();
                list.AddRange(kept);
            }

            Every(Times);
            Every(Frames);
            Every(Drops);
            Every(Steam);
            Every(Solved);
        }

        /// <summary>[vapour] The condensate at a frame (empty when it was not recorded).</summary>
        public Drop[] DropsAt(int frame) => frame >= 0 && frame < Drops.Count ? Drops[frame] : Array.Empty<Drop>();

        /// <summary>The frame at a time (the last one recorded at or before it), or −1.</summary>
        public int FrameAt(double time)
        {
            int lo = 0, hi = Times.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Times[mid] <= time)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }

            return found;
        }
    }

    /// <summary>
    /// [r-cesit-2] Where the bodies touched over the recording: each frame's contacts (the strongest, between which two bodies,
    /// where, the force on the first) and each body's hardest impact since the frame before (its force and where; a hit
    /// shorter than a frame is kept).
    /// </summary>
    public sealed class ContactTrack
    {
        public readonly struct Touch
        {
            public Touch(string a, string b, Vec3 point, Vec3 force, float impact)
            {
                A = a;
                B = b;
                Point = point;
                Force = force;
                Impact = impact;
            }

            /// <summary>The body (its id; a part's own when it is one body).</summary>
            public string A { get; }

            /// <summary>The other body, or "" for the ground.</summary>
            public string B { get; }

            public Vec3 Point { get; }

            /// <summary>The force on <see cref="A"/> (N, world); zero on an impact's entry.</summary>
            public Vec3 Force { get; }

            /// <summary>An impact's peak force (N) since the frame before, 0 for a contact.</summary>
            public float Impact { get; }
        }

        public List<double> Times { get; } = new List<double>();
        public List<Touch[]> Frames { get; } = new List<Touch[]>();

        /// <summary>The hardest touch of the recording (N): a contact's force or an impact's peak.</summary>
        public double Peak => Frames.SelectMany(f => f).Select(t => Math.Max(t.Force.Length, t.Impact)).DefaultIfEmpty(0).Max();
    }

    /// <summary>
    /// [r-cesit-2] How the load went through the joints over the recording (the force flow): each frame every working joint's
    /// load, what it passes from the body before it (its parent, or the world) to the body after it: where, the force and the
    /// torque on that body (a motor's own torque included).
    /// </summary>
    public sealed class JointTrack
    {
        public readonly struct Load
        {
            public Load(string joint, string parent, string child, Vec3 anchor, Vec3 force, Vec3 torque)
            {
                Joint = joint;
                Parent = parent;
                Child = child;
                Anchor = anchor;
                Force = force;
                Torque = torque;
            }

            /// <summary>The joint's id.</summary>
            public string Joint { get; }

            /// <summary>The body the load comes from, or "" for the world (a joint to the ground).</summary>
            public string Parent { get; }

            /// <summary>The body the load goes into.</summary>
            public string Child { get; }

            /// <summary>Where (m, world).</summary>
            public Vec3 Anchor { get; }

            /// <summary>The force on <see cref="Child"/> (N, world).</summary>
            public Vec3 Force { get; }

            /// <summary>The torque on <see cref="Child"/> (N·m, world).</summary>
            public Vec3 Torque { get; }
        }

        public List<double> Times { get; } = new List<double>();
        public List<Load[]> Frames { get; } = new List<Load[]>();

        /// <summary>The largest force any joint carried in the recording (N).</summary>
        public double Peak => Frames.SelectMany(f => f).Select(l => l.Force.Length).DefaultIfEmpty(0).Max();
    }

    /// <summary>
    /// [render] How the liquids pressed on the parts over the recording, frame by frame (each frame's patches of the parts'
    /// surfaces they pressed on: the object, place, outward normal, pressure and the cell's area), what the render colours a
    /// wetted surface with.
    /// </summary>
    public sealed class PressureTrack
    {
        public readonly struct Patch
        {
            public Patch(string objectId, Vec3 position, Vec3 normal, float pressure, float area)
            {
                ObjectId = objectId;
                Position = position;
                Normal = normal;
                Pressure = pressure;
                Area = area;
            }

            public string ObjectId { get; }
            public Vec3 Position { get; }
            public Vec3 Normal { get; }

            /// <summary>Pa.</summary>
            public float Pressure { get; }

            /// <summary>m².</summary>
            public float Area { get; }
        }

        public List<double> Times { get; } = new List<double>();
        public List<Patch[]> Frames { get; } = new List<Patch[]>();

        public void Add(double time, IReadOnlyList<(string ObjectId, Vec3 Position, Vec3 Normal, double Pressure, double Area)> cells)
        {
            var f = new Patch[cells.Count];
            for (int i = 0; i < f.Length; i++)
            {
                var c = cells[i];
                f[i] = new Patch(c.ObjectId, c.Position, c.Normal, (float)c.Pressure, (float)c.Area);
            }

            Times.Add(time);
            Frames.Add(f);
        }

        /// <summary>The frame at a time (the last one recorded at or before it), or −1.</summary>
        public int FrameAt(double time)
        {
            int lo = 0, hi = Times.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Times[mid] <= time)
                {
                    found = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }

            return found;
        }
    }

    /// <summary>[liquid] A liquid's particles over the recording (quantized to 16 bits within each frame's box).</summary>
    public sealed class LiquidTrack
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        /// <summary>Liquid kind id (see <c>LiquidKind</c>).</summary>
        public string Kind { get; set; } = "water";

        /// <summary>Particle spacing at rest (m).</summary>
        public double Spacing { get; set; }

        public List<double> Times { get; } = new List<double>();
        public List<(Vec3 Lo, Vec3 Hi, ushort[] Q)> Frames { get; } = new List<(Vec3, Vec3, ushort[])>();

        public void Add(double time, float[] xyz)
        {
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i + 2 < xyz.Length; i += 3)
            {
                lo = new Vec3(Math.Min(lo.X, xyz[i]), Math.Min(lo.Y, xyz[i + 1]), Math.Min(lo.Z, xyz[i + 2]));
                hi = new Vec3(Math.Max(hi.X, xyz[i]), Math.Max(hi.Y, xyz[i + 1]), Math.Max(hi.Z, xyz[i + 2]));
            }

            if (xyz.Length == 0) lo = hi = Vec3.Zero;
            var q = new ushort[xyz.Length];
            double sx = 65535 / Math.Max(hi.X - lo.X, 1e-9), sy = 65535 / Math.Max(hi.Y - lo.Y, 1e-9), sz = 65535 / Math.Max(hi.Z - lo.Z, 1e-9);
            for (int i = 0; i + 2 < xyz.Length; i += 3)
            {
                q[i] = (ushort)Math.Round((xyz[i] - lo.X) * sx);
                q[i + 1] = (ushort)Math.Round((xyz[i + 1] - lo.Y) * sy);
                q[i + 2] = (ushort)Math.Round((xyz[i + 2] - lo.Z) * sz);
            }

            Times.Add(time);
            Frames.Add((lo, hi, q));
        }

        /// <summary>[hf-render] The middle of a frame's particles.</summary>
        internal Vec3 Middle(int frame)
        {
            var (lo, hi, q) = Frames[frame];
            double x = 0, y = 0, z = 0, n = Math.Max(1, q.Length / 3) * 65535.0;
            for (int i = 0; i + 2 < q.Length; i += 3)
            {
                x += q[i];
                y += q[i + 1];
                z += q[i + 2];
            }

            return new Vec3(lo.X + x / n * (hi.X - lo.X), lo.Y + y / n * (hi.Y - lo.Y), lo.Z + z / n * (hi.Z - lo.Z));
        }

        /// <summary>Particle positions (x, y, z) of a frame.</summary>
        public float[] Positions(int frame)
        {
            var (lo, hi, q) = Frames[frame];
            var a = new float[q.Length];
            double sx = (hi.X - lo.X) / 65535, sy = (hi.Y - lo.Y) / 65535, sz = (hi.Z - lo.Z) / 65535;
            for (int i = 0; i + 2 < q.Length; i += 3)
            {
                a[i] = (float)(lo.X + q[i] * sx);
                a[i + 1] = (float)(lo.Y + q[i + 1] * sy);
                a[i + 2] = (float)(lo.Z + q[i + 2] * sz);
            }

            return a;
        }

        /// <summary>The recorded frame at or before a time (s from the recording's start).</summary>
        public int FrameAt(double time)
        {
            int lo = 0, hi = Times.Count - 1;
            if (hi < 0) return -1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Times[mid] <= time) lo = mid;
                else hi = mid - 1;
            }

            return lo;
        }
    }

    public sealed class AnalysisResult
    {
        public const string Extension = ".rwanalysis";
        public const string Format = "robotwin.analysis";

        public AnalysisSettings Settings { get; set; } = new AnalysisSettings();
        public string WorldTitle { get; set; } = string.Empty;

        /// <summary>
        /// [calisma] The world file the run was made on (absolute; empty when it was not saved), so the study opens with its
        /// world and is run again on it. A study moved with its project finds the world beside it by its file name.
        /// </summary>
        public string WorldPath { get; set; } = string.Empty;

        /// <summary>[calisma] The world this study belongs to: its recorded path, or a file of that name beside the study.</summary>
        public string? WorldFileFor(string studyPath)
        {
            if (WorldPath.Length > 0 && File.Exists(WorldPath)) return WorldPath;
            if (WorldPath.Length > 0 && Path.GetDirectoryName(studyPath) is { } dir)
            {
                string beside = Path.Combine(dir, Path.GetFileName(WorldPath));
                if (File.Exists(beside)) return beside;
            }

            return null;
        }
        public DateTime Created { get; set; } = DateTime.UtcNow;
        public double WallSeconds { get; set; }

        /// <summary>[per-gpu] Where the airflow ran: "CPU" or the GPU's name.</summary>
        public string ComputeDevice { get; set; } = "CPU";
        public double SimulatedSeconds { get; set; }
        public bool Cancelled { get; set; }

        /// <summary>[kayit-eksik] What the run was (Automation/Provenance.cs): the world's hash, the version that made it, when, with which seed and settings. Null in files from before.</summary>
        public JsonObject? Provenance { get; set; }

        /// <summary>[r-arayuz] What each part of this render cost, measured (kept in memory only: not in the saved file).</summary>
        public RenderCosts? Costs { get; set; }

        /// <summary>
        /// [r-simulasyon] Set on a checkpoint (a record cut short to be carried on): the world's and the settings' digest, the
        /// sample it reached and the run's counters there. Null on a finished record.
        /// </summary>
        public System.Text.Json.Nodes.JsonObject? Checkpoint { get; set; }
        public string HaltReason { get; set; } = string.Empty;

        /// <summary>
        /// [cf-enerji-defteri] The run's energy books at its end: each account (its store, in, out and what it is short of)
        /// and every coupling's joules, from the ledger between the solvers. Empty for a run without a world.
        /// </summary>
        public List<(string Account, double Store, double In, double Out, double Unaccounted)> EnergyAccounts { get; } =
            new List<(string, double, double, double, double)>();

        public List<(string Site, string From, string To, double Joules)> EnergySites { get; } = new List<(string, string, string, double)>();
        public ChannelStore Channels { get; set; } = new ChannelStore();

        /// <summary>
        /// [r-simulasyon] The windows after impacts and failures recorded at every sub-step, each sample with its own time and
        /// the channels' own names; drawn over <see cref="Channels"/>. The FFT and the uncertainty bands read Channels only.
        /// </summary>
        public ChannelStore? Dense { get; set; }
        public List<SerialLine> Serial { get; } = new List<SerialLine>();
        public List<EventLine> Events { get; } = new List<EventLine>();

        /// <summary>[unified-timeline] The programmable boards' pins that moved, edge by edge (ATmega328P boards).</summary>
        public List<LogicTrack> Logic { get; } = new List<LogicTrack>();

        /// <summary>[unified-timeline] Every interrupt the boards serviced, entry to RETI.</summary>
        public List<InterruptSpan> Interrupts { get; } = new List<InterruptSpan>();

        /// <summary>[unified-timeline] Each programmable board's name by the key its serial lines carry ("O8/U1" → "Arduino Uno U1").</summary>
        public Dictionary<string, string> BoardNames { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<BodyInfo> Bodies { get; } = new List<BodyInfo>();
        public Dictionary<string, List<LoadSample>> Loads { get; } = new Dictionary<string, List<LoadSample>>(StringComparer.OrdinalIgnoreCase);
        public List<StressResult> Stress { get; } = new List<StressResult>();

        /// <summary>[parca-gerilme] The stress in the pieces of the parts that broke or bent, from then on.</summary>
        public List<PieceStress> PieceStress { get; } = new List<PieceStress>();

        internal Dictionary<string, PieceRecord> PieceLoads { get; } = new Dictionary<string, PieceRecord>(StringComparer.Ordinal);
        public List<ThermalResult> Thermal { get; } = new List<ThermalResult>();
        public CfdResult? Aero { get; set; }

        /// <summary>Min–max envelope of each channel over the tolerance runs (channel name → per-sample bounds).</summary>
        public Dictionary<string, (double[] Lo, double[] Hi)> Bands { get; } = new Dictionary<string, (double[] Lo, double[] Hi)>(StringComparer.Ordinal);

        /// <summary>Number of tolerance runs behind <see cref="Bands"/>.</summary>
        public int BandRuns { get; set; }

        /// <summary>[hf-render] Each object's size (its body's diameter, m), for judging how far off its path is; not saved.</summary>
        internal Dictionary<string, double> Sizes { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[hf-render] Each liquid's middle through the run, kept when its frames are let go: how it moved, for holding two runs against each other; not saved.</summary>
        internal Dictionary<string, List<(double Time, Vec3 At)>> LiquidPaths { get; } = new Dictionary<string, List<(double, Vec3)>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[uncertainty] The time-step check (<see cref="AnalysisSettings.TimeStepCheck"/>), or null.</summary>
        public StepCheck? StepCheck { get; set; }

        /// <summary>[order] The order check (<see cref="AnalysisSettings.OrderCheck"/>), or null.</summary>
        public OrderCheck? OrderCheck { get; set; }

        /// <summary>Flow around the whole assembly at keyframes of the recording (render mode).</summary>
        public List<CfdResult> AeroFrames { get; } = new List<CfdResult>();

        /// <summary>[cht] Each part's heat transfer coefficient from the render's air (W/m²K, by object id), for the thermal analysis.</summary>
        public Dictionary<string, double> FlowConvection { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[liquid] Every liquid's particles over the recording, for the replay.</summary>
        public List<LiquidTrack> Liquids { get; } = new List<LiquidTrack>();

        /// <summary>[e-render-fizik] The temperature field inside each part that has one, over the recording.</summary>
        public List<HeatFieldTrack> HeatFields { get; } = new List<HeatFieldTrack>();

        /// <summary>[r-sensor] Every LiDAR's scans over the render (the other sensors' readings are channels, "sense/…").</summary>
        public List<LidarTrack> Lidars { get; } = new List<LidarTrack>();

        /// <summary>[vapour] The puffs of vapour over the recording, for the replay (null when no liquid gave any off).</summary>
        public VapourTrack? Vapour { get; set; }

        /// <summary>[canli-kirilma] The parts that broke, with their pieces sample by sample (null when none did).</summary>
        public BreakTrack? Breaks { get; set; }

        /// <summary>[render] How the liquids pressed on the parts, frame by frame (null when no liquid pressed on any).</summary>
        public PressureTrack? Pressure { get; set; }

        /// <summary>[r-cesit-2] Where the bodies touched, frame by frame, and the hardest hits between frames (null: none recorded).</summary>
        public ContactTrack? Contacts { get; set; }

        /// <summary>[r-cesit-2] What each joint carried, frame by frame: the force flow (null: no joints recorded).</summary>
        public JointTrack? Joints { get; set; }

        /// <summary>[render] Cable ropes as simulated, for the replay.</summary>
        public List<CableTrack> Cables { get; } = new List<CableTrack>();

        /// <summary>[render-yeni-fizik] The magnetic field through the run (null: the world has no magnets, coils or currents in cables).</summary>
        public FieldTrack? Field { get; set; }

        /// <summary>[titresim-ornek] How the bodies shake, taken fast (null in a file written before it was kept).</summary>
        public Recording.ShakeTrack? Shake { get; set; }

        public List<string> Log { get; } = new List<string>();

        /// <summary>Device id → part designator (for thermal source placement).</summary>
        public Dictionary<string, string> DeviceParts { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        public void Note(string text) => Log.Add(text);

        // ================================================================ save / load

        public void Save(string path)
        {
            string tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var manifest = new JsonObject
                {
                    ["format"] = Format,
                    ["version"] = 1,
                    ["world"] = WorldTitle,
                    ["worldPath"] = WorldPath,
                    ["created"] = Created.ToString("o", CultureInfo.InvariantCulture),
                    ["wall_seconds"] = WallSeconds,
                    ["compute_device"] = ComputeDevice,
                    ["simulated_seconds"] = SimulatedSeconds,
                    ["cancelled"] = Cancelled,
                    ["halt_reason"] = HaltReason,
                    ["checkpoint"] = Checkpoint?.DeepClone(),
                    ["energy_accounts"] = new JsonArray(EnergyAccounts.Select(a => (JsonNode)new JsonObject
                    {
                        ["account"] = a.Account, ["store"] = Num(a.Store), ["in"] = Num(a.In), ["out"] = Num(a.Out), ["unaccounted"] = Num(a.Unaccounted)
                    }).ToArray()),
                    ["energy_sites"] = new JsonArray(EnergySites.Select(e => (JsonNode)new JsonObject
                    {
                        ["site"] = e.Site, ["from"] = e.From, ["to"] = e.To, ["joules"] = Num(e.Joules)
                    }).ToArray()),
                    ["band_runs"] = BandRuns,
                    ["flow_convection"] = new JsonObject(FlowConvection.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, Num(kv.Value)))),
                    ["settings"] = Settings.ToJson(),
                    ["step_check"] = StepCheck == null ? null : new JsonObject
                    {
                        ["seconds"] = StepCheck.Seconds,
                        ["step"] = StepCheck.Step,
                        ["half_step"] = StepCheck.HalfStep,
                        ["chosen"] = StepCheck.Chosen,
                        ["settled"] = StepCheck.Settled,
                        ["position_share"] = Num(StepCheck.PositionShare),
                        ["load_relative"] = Num(StepCheck.LoadRelative),
                        ["load_object"] = StepCheck.LoadObject,
                        ["position_m"] = Num(StepCheck.PositionM),
                        ["position_object"] = StepCheck.PositionObject,
                        ["worst_relative"] = Num(StepCheck.WorstRelative),
                        ["worst_channel"] = StepCheck.WorstChannel
                    },
                    ["order_check"] = OrderCheck == null ? null : new JsonObject
                    {
                        ["seconds"] = OrderCheck.Seconds,
                        ["position_share"] = Num(OrderCheck.PositionShare),
                        ["load_relative"] = Num(OrderCheck.LoadRelative),
                        ["load_object"] = OrderCheck.LoadObject,
                        ["position_m"] = Num(OrderCheck.PositionM),
                        ["position_object"] = OrderCheck.PositionObject,
                        ["worst_relative"] = Num(OrderCheck.WorstRelative),
                        ["worst_channel"] = OrderCheck.WorstChannel
                    },
                    ["log"] = new JsonArray(Log.Select(l => (JsonNode)JsonValue.Create(l)!).ToArray())
                };
                Text(zip, "manifest.json", manifest.ToJsonString());
                if (Provenance != null) Text(zip, "provenance.json", Provenance.ToJsonString());
                using (var s = zip.CreateEntry("channels.bin", CompressionLevel.Optimal).Open()) Channels.Write(s);
                if (Dense is { Count: > 0 } dense)
                    using (var s = zip.CreateEntry("dense.bin", CompressionLevel.Optimal).Open()) dense.Write(s);   // [r-simulasyon]
                var serial = new JsonArray(Serial.Select(x => (JsonNode)new JsonObject { ["t"] = x.Time, ["b"] = x.Board, ["s"] = x.Text }).ToArray());
                Text(zip, "serial.json", serial.ToJsonString());
                var events = new JsonArray(Events.Select(x =>
                {
                    var o = new JsonObject { ["t"] = x.Time, ["src"] = x.Source, ["k"] = x.Kind, ["m"] = x.Message, ["c"] = x.Code };
                    if (x.English.Length > 0) o["e"] = x.English;
                    if (double.IsFinite(x.Value)) o["v"] = x.Value;
                    if (x.Data != null) o["d"] = new JsonObject(x.Data.Select(kv => new KeyValuePair<string, JsonNode?>(kv.Key, Num(kv.Value))));   // [kayit-eksik]
                    return (JsonNode)o;
                }).ToArray());
                Text(zip, "events.json", events.ToJsonString());
                if (Settings.Inputs is { } inputs) Text(zip, "inputs.json", inputs.ToJson());   // [kayit-eksik] the study run again is driven as it was
                if (Bands.Count > 0)
                    using (var s = zip.CreateEntry("bands.bin", CompressionLevel.Optimal).Open()) WriteBands(s);
                if (BoardNames.Count > 0)
                {
                    var names = new JsonObject();
                    foreach (var kv in BoardNames) names[kv.Key] = kv.Value;
                    Text(zip, "boards.json", names.ToJsonString());
                }

                if (Logic.Count > 0 || Interrupts.Count > 0)
                {
                    using var s = zip.CreateEntry("logic.bin", CompressionLevel.Optimal).Open();
                    WriteLogic(s);
                }
                var parts = new JsonObject();
                foreach (var kv in DeviceParts) parts[kv.Key] = kv.Value;
                Text(zip, "device_parts.json", parts.ToJsonString());
                using (var s = zip.CreateEntry("bodies.bin", CompressionLevel.Optimal).Open()) WriteBodies(s);
                using (var s = zip.CreateEntry("loads.bin", CompressionLevel.Optimal).Open()) WriteLoads(s);
                if (Shake != null)
                    using (var s = zip.CreateEntry("shake.bin", CompressionLevel.Optimal).Open()) WriteShake(s, Shake);
                for (int i = 0; i < Stress.Count; i++)
                {
                    using var s = zip.CreateEntry($"stress/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteStress(s, Stress[i]);
                }

                for (int i = 0; i < PieceStress.Count; i++)   // [parca-gerilme]
                {
                    using var s = zip.CreateEntry($"piece_stress/{i}.bin", CompressionLevel.Optimal).Open();
                    using (var w = new BinaryWriter(s, Encoding.UTF8, true))
                    {
                        w.Write(PieceStress[i].ObjectId);
                        w.Write(PieceStress[i].Numbers.Length);
                        foreach (int n in PieceStress[i].Numbers) w.Write(n);
                        w.Write(PieceStress[i].NodeOf.Length);
                        w.Write(PieceStress[i].NodeOf);
                    }

                    WriteStress(s, PieceStress[i].Stress);
                }

                for (int i = 0; i < Thermal.Count; i++)
                {
                    using var s = zip.CreateEntry($"thermal/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteThermal(s, Thermal[i]);
                }

                if (Aero != null)
                {
                    using var s = zip.CreateEntry("cfd.bin", CompressionLevel.Optimal).Open();
                    WriteCfd(s, Aero);
                }

                for (int i = 0; i < Liquids.Count; i++)
                {
                    using var s = zip.CreateEntry($"liquids/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteLiquid(s, Liquids[i]);
                }

                for (int i = 0; i < HeatFields.Count; i++)
                {
                    using var s = zip.CreateEntry($"heatfields/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteHeatField(s, HeatFields[i]);
                }

                for (int i = 0; i < Lidars.Count; i++)
                {
                    using var s = zip.CreateEntry($"lidars/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteLidar(s, Lidars[i]);
                }

                if (Breaks != null)
                {
                    using (var s = zip.CreateEntry("breaks.bin", CompressionLevel.Optimal).Open()) Breaks.Write(s);
                    using (var s = zip.CreateEntry("bends.bin", CompressionLevel.Optimal).Open()) Breaks.WriteBends(s);   // [canli-hasar]
                    using (var s = zip.CreateEntry("pieces.bin", CompressionLevel.Optimal).Open()) Breaks.WritePlaces(s);   // [kayit-eksik]
                    using (var s = zip.CreateEntry("carried.bin", CompressionLevel.Optimal).Open()) Breaks.WriteCarried(s);   // [parca-kopma]
                    using (var s = zip.CreateEntry("cracks.bin", CompressionLevel.Optimal).Open()) Breaks.WriteCracks(s);   // [catlak-kayit]
                }
                if (Vapour != null)
                {
                    using (var s = zip.CreateEntry("vapour.bin", CompressionLevel.Optimal).Open()) WriteVapour(s, Vapour);
                    if (Vapour.Steam.Exists(d => d.Length > 0))
                    {
                        // [buhar-hacim]
                        using var s = zip.CreateEntry("steam.bin", CompressionLevel.Optimal).Open();
                        using var w = new BinaryWriter(s, Encoding.UTF8, true);
                        SteamFrame.Write(w, Vapour.Steam);
                        foreach (int n in Vapour.Solved) w.Write(n);
                    }

                    if (Vapour.Drops.Exists(d => d.Length > 0))
                    {
                        using var s = zip.CreateEntry("condensate.bin", CompressionLevel.Optimal).Open();
                        WriteCondensate(s, Vapour);
                    }
                }

                if (Pressure != null)
                {
                    using var s = zip.CreateEntry("pressure.bin", CompressionLevel.Optimal).Open();
                    WritePressure(s, Pressure);
                }

                if (Contacts != null)
                {
                    using var s = zip.CreateEntry("contacts.bin", CompressionLevel.Optimal).Open();
                    WriteContacts(s, Contacts);
                }

                if (Joints != null)
                {
                    using var s = zip.CreateEntry("joints.bin", CompressionLevel.Optimal).Open();
                    WriteJoints(s, Joints);
                }

                for (int i = 0; i < Cables.Count; i++)
                {
                    using var s = zip.CreateEntry($"cables/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteCable(s, Cables[i]);
                }

                if (Field != null)   // [render-yeni-fizik]
                {
                    using var s = zip.CreateEntry("field.bin", CompressionLevel.Optimal).Open();
                    Field.Write(s);
                }

                for (int i = 0; i < AeroFrames.Count; i++)
                {
                    using var s = zip.CreateEntry($"air/{i}.bin", CompressionLevel.Optimal).Open();
                    WriteCfd(s, AeroFrames[i]);
                    using var w = new BinaryWriter(s, Encoding.UTF8, true);
                    var a = AeroFrames[i];
                    w.Write(a.Time);
                    W(w, a.Origin);
                    W(w, a.AxisX);
                    W(w, a.AxisY);
                    W(w, a.AxisZ);
                    W(w, a.Force);
                    w.Write(a.BlockageRatio);
                    w.Write(a.GridUncertainty);
                    w.Write(a.Converged);
                    w.Write(a.WallYPlus);
                    W(w, a.Tracers);
                    // [render] its 3D field, last (older readers stop before it)
                    WriteField(w, a);
                    // [hava-ince] and the finer one round the parts, where there is one
                    w.Write(a.Near != null);
                    if (a.Near is { } near)
                    {
                        w.Write(near.Nx);
                        w.Write(near.Ny);
                        w.Write(near.Nz);
                        w.Write(near.Dx);
                        W(w, near.Origin);
                        WriteField(w, near);
                    }
                }
            }

            Formats.DocumentFile.Put(tmp, path);
        }

        /// <summary>[kayit-eksik] A number for the manifest: JSON has none that is not finite, and a result holding one could not be saved at all.</summary>
        private static JsonNode Num(double v) => double.IsFinite(v) ? JsonValue.Create(v) : JsonValue.Create(v.ToString(CultureInfo.InvariantCulture))!;

        private static double Num(JsonNode? n, double otherwise) => n is not JsonValue v ? otherwise
            : v.TryGetValue(out double d) ? d
            : v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : otherwise;

        /// <summary>[kayit-eksik] The tolerance runs' bounds. A channel they did not move is only named: its bounds are its own samples.</summary>
        private void WriteBands(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(1);   // version
            w.Write(Bands.Count);
            foreach (var kv in Bands)
            {
                w.Write(kv.Key);
                bool still = Channels.Find(kv.Key) is { } c && c.ToArray() is var own && own.AsSpan().SequenceEqual(kv.Value.Lo) && own.AsSpan().SequenceEqual(kv.Value.Hi);
                w.Write(still);
                if (still) continue;
                foreach (var side in new[] { kv.Value.Lo, kv.Value.Hi })
                {
                    w.Write(side.Length);
                    foreach (double v in side) w.Write(v);
                }
            }
        }

        private void ReadBands(BinaryReader r)
        {
            if (r.ReadInt32() != 1) return;
            for (int k = r.ReadInt32(); k > 0; k--)
            {
                string name = r.ReadString();
                if (r.ReadBoolean())
                {
                    if (Channels.Find(name) is { } c) Bands[name] = (c.ToArray(), c.ToArray());
                    continue;
                }

                double[] Side()
                {
                    var a = new double[r.ReadInt32()];
                    for (int i = 0; i < a.Length; i++) a[i] = r.ReadDouble();
                    return a;
                }

                var lo = Side();
                Bands[name] = (lo, Side());
            }
        }

        /// <summary>[unified-timeline] The pins' edges and the interrupts' spans.</summary>
        private void WriteLogic(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(1);   // version
            w.Write(Logic.Count);
            foreach (var l in Logic)
            {
                w.Write(l.Board);
                w.Write(l.Pin);
                w.Write(l.Start);
                w.Write(l.Initial);
                w.Write(l.Truncated);
                w.Write(l.Edges.Count);
                foreach (double e in l.Edges) w.Write(e);
            }

            w.Write(Interrupts.Count);
            foreach (var i in Interrupts)
            {
                w.Write(i.Board);
                w.Write(i.Vector);
                w.Write(i.Start);
                w.Write(i.End);
            }
        }

        private void ReadLogic(BinaryReader r)
        {
            if (r.ReadInt32() != 1) return;
            int n = r.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                var l = new LogicTrack { Board = r.ReadString(), Pin = r.ReadString(), Start = r.ReadDouble(), Initial = r.ReadBoolean(), Truncated = r.ReadBoolean() };
                int e = r.ReadInt32();
                for (int j = 0; j < e; j++) l.Edges.Add(r.ReadDouble());
                Logic.Add(l);
            }

            int m = r.ReadInt32();
            for (int k = 0; k < m; k++) Interrupts.Add(new InterruptSpan { Board = r.ReadString(), Vector = r.ReadString(), Start = r.ReadDouble(), End = r.ReadDouble() });
        }

        private static void Text(ZipArchive zip, string name, string text)
        {
            using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            var b = new UTF8Encoding(false).GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        private static string? ReadText(ZipArchive zip, string name)
        {
            var e = zip.GetEntry(name);
            return e == null ? null : Formats.PackedEntry.Text(e);
        }

        public static AnalysisResult Load(string path)
        {
            using var zip = Formats.PackedEntry.Open(path);
            var manifest = JsonNode.Parse(ReadText(zip, "manifest.json") ?? throw new InvalidDataException("manifest.json yok")) as JsonObject
                ?? throw new InvalidDataException("manifest");
            if ((string?)manifest["format"] != Format) throw new InvalidDataException("RobotWin analiz dosyası değil");
            var r = new AnalysisResult
            {
                WorldTitle = (string?)manifest["world"] ?? string.Empty,
                WorldPath = (string?)manifest["worldPath"] ?? string.Empty,
                Created = DateTime.TryParse((string?)manifest["created"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var c) ? c : DateTime.UtcNow,
                WallSeconds = (double?)manifest["wall_seconds"] ?? 0,
                ComputeDevice = (string?)manifest["compute_device"] ?? "CPU",
                SimulatedSeconds = (double?)manifest["simulated_seconds"] ?? 0,
                Cancelled = (bool?)manifest["cancelled"] ?? false,
                HaltReason = (string?)manifest["halt_reason"] ?? string.Empty,
                Checkpoint = manifest["checkpoint"]?.DeepClone() as JsonObject,
                Settings = manifest["settings"] is JsonObject so ? AnalysisSettings.FromJson(so) : new AnalysisSettings()
            };
            r.BandRuns = (int?)manifest["band_runs"] ?? 0;
            if (ReadText(zip, "provenance.json") is { } made) r.Provenance = JsonNode.Parse(made) as JsonObject;
            if (manifest["flow_convection"] is JsonObject convection)
                foreach (var kv in convection) r.FlowConvection[kv.Key] = Num(kv.Value, 0);
            if (ReadText(zip, "inputs.json") is { } journal) r.Settings.Inputs = RobotTwin.CoreSim.Automation.InputJournal.FromJson(journal);
            if (manifest["log"] is JsonArray log) r.Log.AddRange(log.Select(x => (string?)x ?? string.Empty));
            if (manifest["energy_accounts"] is JsonArray accounts)
                foreach (var a in accounts.OfType<JsonObject>())
                    r.EnergyAccounts.Add(((string?)a["account"] ?? string.Empty, Num(a["store"], 0), Num(a["in"], 0), Num(a["out"], 0), Num(a["unaccounted"], 0)));
            if (manifest["energy_sites"] is JsonArray sites)
                foreach (var e in sites.OfType<JsonObject>())
                    r.EnergySites.Add(((string?)e["site"] ?? string.Empty, (string?)e["from"] ?? string.Empty, (string?)e["to"] ?? string.Empty, Num(e["joules"], 0)));
            if (manifest["step_check"] is JsonObject sc)
            {
                r.StepCheck = new StepCheck
                {
                    Seconds = (double?)sc["seconds"] ?? 0,
                    Step = (double?)sc["step"] ?? 0,
                    HalfStep = (double?)sc["half_step"] ?? 0,
                    Chosen = (bool?)sc["chosen"] ?? false,
                    Settled = (bool?)sc["settled"] ?? true,
                    PositionShare = Num(sc["position_share"], 0),
                    LoadRelative = Num(sc["load_relative"], 0),
                    LoadObject = (string?)sc["load_object"],
                    PositionM = Num(sc["position_m"], 0),
                    PositionObject = (string?)sc["position_object"],
                    WorstRelative = Num(sc["worst_relative"], 0),
                    WorstChannel = (string?)sc["worst_channel"]
                };
            }

            if (manifest["order_check"] is JsonObject oc)
            {
                r.OrderCheck = new OrderCheck
                {
                    Seconds = (double?)oc["seconds"] ?? 0,
                    PositionShare = Num(oc["position_share"], 0),
                    LoadRelative = Num(oc["load_relative"], 0),
                    LoadObject = (string?)oc["load_object"],
                    PositionM = Num(oc["position_m"], 0),
                    PositionObject = (string?)oc["position_object"],
                    WorstRelative = Num(oc["worst_relative"], 0),
                    WorstChannel = (string?)oc["worst_channel"]
                };
            }
            var ch = zip.GetEntry("channels.bin");
            if (ch != null)
                r.Channels = ChannelStore.Read(new MemoryStream(Formats.PackedEntry.Bytes(ch)));

            if (zip.GetEntry("dense.bin") is { } dn)   // [r-simulasyon]
                r.Dense = ChannelStore.Read(new MemoryStream(Formats.PackedEntry.Bytes(dn)));

            if (JsonNode.Parse(ReadText(zip, "serial.json") ?? "[]") is JsonArray serial)
                foreach (var x in serial.OfType<JsonObject>())
                    r.Serial.Add(new SerialLine { Time = (double?)x["t"] ?? 0, Board = (string?)x["b"] ?? string.Empty, Text = (string?)x["s"] ?? string.Empty });
            if (JsonNode.Parse(ReadText(zip, "events.json") ?? "[]") is JsonArray events)
                foreach (var x in events.OfType<JsonObject>())
                    r.Events.Add(new EventLine
                    {
                        Time = (double?)x["t"] ?? 0, Source = (string?)x["src"] ?? string.Empty, Kind = (string?)x["k"] ?? string.Empty, Message = (string?)x["m"] ?? string.Empty,
                        Code = (string?)x["c"] ?? string.Empty, English = (string?)x["e"] ?? string.Empty, Value = (double?)x["v"] ?? double.NaN,
                        Data = (x["d"] as JsonObject)?.ToDictionary(kv => kv.Key, kv => Num(kv.Value, double.NaN)),
                    });
            Binary(zip, "logic.bin", rd => r.ReadLogic(rd));
            Binary(zip, "bands.bin", rd => r.ReadBands(rd));
            if (JsonNode.Parse(ReadText(zip, "boards.json") ?? "{}") is JsonObject bn)
                foreach (var kv in bn)
                    r.BoardNames[kv.Key] = (string?)kv.Value ?? kv.Key;
            if (JsonNode.Parse(ReadText(zip, "device_parts.json") ?? "{}") is JsonObject dp)
                foreach (var kv in dp)
                    r.DeviceParts[kv.Key] = (string?)kv.Value ?? string.Empty;
            Binary(zip, "bodies.bin", rd => r.ReadBodies(rd));
            Binary(zip, "loads.bin", rd => r.ReadLoads(rd));
            Binary(zip, "shake.bin", rd => r.Shake = ReadShake(rd));
            for (int i = 0; zip.GetEntry($"stress/{i}.bin") != null; i++) Binary(zip, $"stress/{i}.bin", rd => r.Stress.Add(ReadStress(rd)));
            for (int i = 0; zip.GetEntry($"piece_stress/{i}.bin") != null; i++) Binary(zip, $"piece_stress/{i}.bin", rd => r.PieceStress.Add(new PieceStress { ObjectId = rd.ReadString(), Numbers = Enumerable.Range(0, rd.ReadInt32()).Select(_ => rd.ReadInt32()).ToArray(), NodeOf = rd.ReadBytes(rd.ReadInt32()), Stress = ReadStress(rd) }));
            for (int i = 0; zip.GetEntry($"thermal/{i}.bin") != null; i++) Binary(zip, $"thermal/{i}.bin", rd => r.Thermal.Add(ReadThermal(rd)));
            Binary(zip, "cfd.bin", rd => r.Aero = ReadCfd(rd));
            for (int i = 0; zip.GetEntry($"liquids/{i}.bin") != null; i++) Binary(zip, $"liquids/{i}.bin", rd => r.Liquids.Add(ReadLiquid(rd)));
            for (int i = 0; zip.GetEntry($"heatfields/{i}.bin") != null; i++) Binary(zip, $"heatfields/{i}.bin", rd => r.HeatFields.Add(ReadHeatField(rd)));
            for (int i = 0; zip.GetEntry($"lidars/{i}.bin") != null; i++) Binary(zip, $"lidars/{i}.bin", rd => r.Lidars.Add(ReadLidar(rd)));
            Binary(zip, "breaks.bin", rd => r.Breaks = BreakTrack.Read(rd));
            Binary(zip, "bends.bin", rd => r.Breaks?.ReadBends(rd));
            Binary(zip, "pieces.bin", rd => r.Breaks?.ReadPlaces(rd));
            Binary(zip, "carried.bin", rd => r.Breaks?.ReadCarried(rd));
            Binary(zip, "cracks.bin", rd => r.Breaks?.ReadCracks(rd));
            Binary(zip, "vapour.bin", rd => r.Vapour = ReadVapour(rd));
            Binary(zip, "steam.bin", rd =>
            {
                // [buhar-hacim]
                if (r.Vapour == null) return;
                r.Vapour.Steam.AddRange(SteamFrame.Read(rd));
                foreach (var _ in r.Vapour.Steam) r.Vapour.Solved.Add(rd.ReadInt32());
            });
            Binary(zip, "condensate.bin", rd => { if (r.Vapour != null) ReadCondensate(rd, r.Vapour); });
            r.Vapour?.Even();
            Binary(zip, "pressure.bin", rd => r.Pressure = ReadPressure(rd));
            Binary(zip, "contacts.bin", rd => r.Contacts = ReadContacts(rd));
            Binary(zip, "joints.bin", rd => r.Joints = ReadJoints(rd));
            for (int i = 0; zip.GetEntry($"cables/{i}.bin") != null; i++) Binary(zip, $"cables/{i}.bin", rd => r.Cables.Add(ReadCable(rd)));
            Binary(zip, "field.bin", rd => r.Field = FieldTrack.Read(rd));   // [render-yeni-fizik]
            for (int i = 0; zip.GetEntry($"air/{i}.bin") != null; i++)
                Binary(zip, $"air/{i}.bin", rd =>
                {
                    var a = ReadCfd(rd);
                    a.Time = rd.ReadDouble();
                    a.Origin = V(rd);
                    a.AxisX = V(rd);
                    a.AxisY = V(rd);
                    a.AxisZ = V(rd);
                    a.Force = V(rd);
                    a.BlockageRatio = rd.ReadDouble();
                    a.GridUncertainty = rd.ReadDouble();
                    a.Converged = rd.ReadBoolean();
                    a.WallYPlus = rd.ReadDouble();
                    a.Tracers = Fa(rd);
                    if (rd.BaseStream.Position < rd.BaseStream.Length)
                    {
                        // [render] its 3D field (recordings from before it was kept end here)
                        ReadField(rd, a);
                        if (rd.BaseStream.Position < rd.BaseStream.Length && rd.ReadBoolean())
                        {
                            a.Near = new CfdResult { Name = a.Name, Is3D = true, Time = a.Time, Nx = rd.ReadInt32(), Ny = rd.ReadInt32(), Nz = rd.ReadInt32(), Dx = rd.ReadDouble(), Origin = V(rd) };
                            ReadField(rd, a.Near);
                        }
                    }

                    r.AeroFrames.Add(a);
                });
            return r;
        }

        private static void WriteField(BinaryWriter w, CfdResult a)
        {
            w.Write(a.Field3DCoarse);
            W(w, a.Velocity3D);
            W(w, a.Pressure3D);
            w.Write(a.Solid3D?.Length ?? -1);
            if (a.Solid3D != null)
                foreach (bool b in a.Solid3D) w.Write(b);
        }

        private static void ReadField(BinaryReader rd, CfdResult a)
        {
            a.Field3DCoarse = rd.ReadInt32();
            a.Velocity3D = Fa(rd);
            a.Pressure3D = Fa(rd);
            int ns = rd.ReadInt32();
            if (ns < 0) return;
            a.Solid3D = new bool[ns];
            for (int k = 0; k < ns; k++) a.Solid3D[k] = rd.ReadBoolean();
        }

        private static void Binary(ZipArchive zip, string name, Action<BinaryReader> read)
        {
            var e = zip.GetEntry(name);
            if (e == null) return;
            using var r = new BinaryReader(new MemoryStream(Formats.PackedEntry.Bytes(e)), Encoding.UTF8);
            read(r);
        }

        // ---------------------------------------------------------------- binary helpers

        private static void W(BinaryWriter w, Vec3 v)
        {
            w.Write(v.X);
            w.Write(v.Y);
            w.Write(v.Z);
        }

        private static Vec3 V(BinaryReader r) => new Vec3(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());

        private static void W(BinaryWriter w, float[]? a)
        {
            w.Write(a?.Length ?? -1);
            if (a == null) return;
            var bytes = new byte[a.Length * 4];
            Buffer.BlockCopy(a, 0, bytes, 0, bytes.Length);
            w.Write(bytes);
        }

        private static float[]? Fa(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0) return null;
            var bytes = r.ReadBytes(n * 4);
            var a = new float[n];
            Buffer.BlockCopy(bytes, 0, a, 0, bytes.Length);
            return a;
        }

        private static void W(BinaryWriter w, int[]? a)
        {
            w.Write(a?.Length ?? -1);
            if (a == null) return;
            foreach (int x in a) w.Write(x);
        }

        private static int[]? Ia(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0) return null;
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = r.ReadInt32();
            return a;
        }

        private static void W(BinaryWriter w, List<double> list)
        {
            w.Write(list.Count);
            foreach (double x in list) w.Write(x);
        }

        private static void Dl(BinaryReader r, List<double> into)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) into.Add(r.ReadDouble());
        }

        private static void W(BinaryWriter w, List<string> list)
        {
            w.Write(list.Count);
            foreach (var x in list) w.Write(x);
        }

        private static void Sl(BinaryReader r, List<string> into)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) into.Add(r.ReadString());
        }

        private void WriteBodies(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(Bodies.Count);
            foreach (var b in Bodies)
            {
                w.Write(b.Id);
                w.Write(b.ObjectId);
                w.Write(b.Name);
                w.Write(b.Shape);
                W(w, b.Size);
                w.Write(b.IsStatic);
                W(w, b.StaticPosition);
                w.Write(b.StaticOrientation.W);
                w.Write(b.StaticOrientation.X);
                w.Write(b.StaticOrientation.Y);
                w.Write(b.StaticOrientation.Z);
                w.Write(b.Color);
                w.Write(b.Mass);
                W(w, b.MeshVertices);
                W(w, b.MeshIndices);
            }
        }

        private void ReadBodies(BinaryReader r)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var b = new BodyInfo { Id = r.ReadString(), ObjectId = r.ReadString(), Name = r.ReadString(), Shape = r.ReadString(), Size = V(r), IsStatic = r.ReadBoolean(), StaticPosition = V(r) };
                b.StaticOrientation = new Quat(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
                b.Color = r.ReadUInt32();
                b.Mass = r.ReadDouble();
                b.MeshVertices = Fa(r);
                b.MeshIndices = Ia(r);
                Bodies.Add(b);
            }
        }

        private static void WriteShake(Stream s, Recording.ShakeTrack shake)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(shake.Every);
            w.Write(shake.Steps);
            w.Write(shake.At);
            w.Write(shake.Taken);
            w.Write(shake.Sum.Count);
            foreach (var kv in shake.Sum.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                w.Write(kv.Key);
                W(w, kv.Value);
            }

            w.Write(shake.Velocity.Count);
            foreach (var kv in shake.Velocity.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                w.Write(kv.Key);
                W(w, kv.Value.ToArray());
            }
        }

        private static Recording.ShakeTrack ReadShake(BinaryReader r)
        {
            var shake = Recording.ShakeTrack.Read(r.ReadDouble(), r.ReadInt32(), r.ReadDouble(), r.ReadInt32());
            for (int n = r.ReadInt32(); n > 0; n--) shake.Sum[r.ReadString()] = V(r);
            for (int n = r.ReadInt32(); n > 0; n--) shake.Velocity[r.ReadString()] = new List<float>(Fa(r) ?? Array.Empty<float>());
            return shake;
        }

        private void WriteLoads(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(Loads.Count);
            foreach (var kv in Loads.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                w.Write(kv.Key);
                w.Write(kv.Value.Count);
                foreach (var l in kv.Value)
                {
                    w.Write(l.Time);
                    W(w, l.Gravity);
                    W(w, l.Omega);
                    W(w, l.Acceleration);
                    w.Write(l.Loads.Count);
                    foreach (var (p, f, k) in l.Loads)
                    {
                        W(w, p);
                        W(w, f);
                        w.Write(k);
                    }
                }
            }

            // [fem-yukler] after them, so an older reader stops before it: each sample's angular acceleration and mass, in the same order
            foreach (var kv in Loads.OrderBy(k => k.Key, StringComparer.Ordinal))
                foreach (var l in kv.Value)
                {
                    W(w, l.AngularAcceleration);
                    w.Write(l.Mass);
                    w.Write(l.Fixed);
                }

            // [hf-render] and after those, each sample's touches
            foreach (var kv in Loads.OrderBy(k => k.Key, StringComparer.Ordinal))
                foreach (var l in kv.Value)
                {
                    w.Write(l.TouchOf.Count);
                    foreach (short of in l.TouchOf) w.Write(of);
                    w.Write(l.Touches.Count);
                    foreach (var into in l.Touches) W(w, into);
                }

            // [darbe-yuku] and after those, each sample's blow
            foreach (var kv in Loads.OrderBy(k => k.Key, StringComparer.Ordinal))
                foreach (var l in kv.Value)
                {
                    w.Write(l.BlowAt);
                    w.Write(l.Blows.Count);
                    foreach (var b in l.Blows)
                    {
                        W(w, b.Force);
                        w.Write(b.Time);
                        w.Write(b.From);
                        w.Write(b.Speed);
                        w.Write(b.Mass);
                    }
                }
        }

        private void ReadLoads(BinaryReader r)
        {
            int n = r.ReadInt32();
            var read = new List<List<LoadSample>>();
            for (int i = 0; i < n; i++)
            {
                string key = r.ReadString();
                int m = r.ReadInt32();
                var list = new List<LoadSample>(m);
                for (int j = 0; j < m; j++)
                {
                    var l = new LoadSample { Time = r.ReadDouble(), Gravity = V(r), Omega = V(r), Acceleration = V(r) };
                    int k = r.ReadInt32();
                    for (int q = 0; q < k; q++) l.Loads.Add((V(r), V(r), r.ReadByte()));
                    list.Add(l);
                }

                Loads[key] = list;
                read.Add(list);
            }

            if (r.BaseStream.Position >= r.BaseStream.Length) return;   // an older file ends here
            foreach (var list in read)
                foreach (var l in list) (l.AngularAcceleration, l.Mass, l.Fixed) = (V(r), r.ReadDouble(), r.ReadBoolean());
            if (r.BaseStream.Position >= r.BaseStream.Length) return;
            foreach (var list in read)
                foreach (var l in list)
                {
                    for (int n1 = r.ReadInt32(); n1 > 0; n1--) l.TouchOf.Add(r.ReadInt16());
                    for (int n2 = r.ReadInt32(); n2 > 0; n2--) l.Touches.Add(V(r));
                }

            if (r.BaseStream.Position >= r.BaseStream.Length) return;
            foreach (var list in read)
                foreach (var l in list)
                {
                    l.BlowAt = r.ReadDouble();
                    for (int n3 = r.ReadInt32(); n3 > 0; n3--) l.Blows.Add(new LoadSample.Blow(V(r), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()));
                }
        }

        private static void WriteStress(Stream s, StressResult x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.ObjectId);
            w.Write(x.Name);
            w.Write(x.Method);
            w.Write(x.Material);
            w.Write(x.Yield);
            w.Write(x.ElementSize);
            w.Write(x.Order);
            W(w, x.Nodes);
            W(w, x.Elements);
            W(w, x.Surface);
            w.Write(x.BeamWidth);
            w.Write(x.BeamHeight);
            w.Write(x.BeamCircular);
            w.Write(x.Frames.Count);
            foreach (var f in x.Frames)
            {
                w.Write(f.Time);
                W(w, f.VonMises);
                W(w, f.Displacement);
                w.Write(f.MaxVonMises);
                w.Write(f.MaxDisplacement);
                w.Write(f.MinSafetyFactor);
                w.Write(f.ReactionRatio);
                w.Write(f.TotalLoad);
                w.Write(f.Iterations);
                w.Write(f.LoadCount);
            }

            W(w, x.Notes);
            // [fatigue] [modal] after the notes, so a file written before them still reads: a tag, then each part that is there
            w.Write(0x52574658);   // "XFWR"
            w.Write(x.Fatigue != null);
            if (x.Fatigue is { } fa)
            {
                w.Write(fa.Damage);
                w.Write(fa.WorstNode);
                w.Write(fa.LifeSeconds);
                w.Write(fa.PeakAmplitude);
                w.Write(fa.Cycles);
            }

            w.Write(x.Modal != null);
            if (x.Modal is { } mo)
            {
                w.Write(mo.RigidModes);
                w.Write(mo.Iterations);
                w.Write(mo.Converged);
                w.Write(mo.Frequencies.Count);
                for (int k = 0; k < mo.Frequencies.Count; k++)
                {
                    w.Write(mo.Frequencies[k]);
                    W(w, k < mo.Shapes.Count ? mo.Shapes[k] : Array.Empty<float>());
                }
            }

            // [hf-render] how far the mesh decides the stress: a file opened again did not say it
            w.Write(x.MeshChange);
            w.Write(x.MeshGci);
            w.Write(x.MeshExtrapolated);
            w.Write(x.MeshChosen);
            w.Write(x.MeshSettled);
            W(w, x.Damage);   // [yorulma-cevrim]
            // [kayit-yer] where its mesh stands on its object: in a render opened again a bowl had sunk into the table and a wheel lay on its side
            Place(w, x.BodyOffset, x.BodyTurn);
            W(w, x.BeamUp);
            // [kayit-eksik] each instant's temperature, and the critical one as another solver takes it
            foreach (var f in x.Frames) w.Write(f.Temperature);
            w.Write(x.ExportForces != null && x.ExportFixed != null);
            if (x.ExportForces != null && x.ExportFixed != null)
            {
                w.Write(x.ExportForces.Length);
                foreach (double v in x.ExportForces) w.Write(v);
                W(w, x.ExportFixed);
                w.Write(x.ExportYoung);
                w.Write(x.ExportPoisson);
                w.Write(x.ExportTime);
            }

            // [katman-dayanimi] how solid it is, and how near its layers or its grain are to parting
            w.Write(x.Solidity);
            bool weak = x.Frames.Exists(f => f.Split > 0);
            w.Write(weak);
            if (weak) w.Write((byte)(x.Brittle ? 2 : x.Layered ? 1 : 0));
            foreach (var f in weak ? x.Frames : new List<StressFrame>())
            {
                w.Write(f.Split);
                w.Write(f.SplitNode);
                W(w, f.Used);
            }

            if (x.Grain.LengthSquared > 0) W(w, x.Grain);   // [lif-esnekligi]
        }

        private static void Place(BinaryWriter w, Vec3 offset, Quat turn)
        {
            W(w, offset);
            w.Write(turn.W);
            w.Write(turn.X);
            w.Write(turn.Y);
            w.Write(turn.Z);
        }

        private static (Vec3 Offset, Quat Turn) Place(BinaryReader r) => (V(r), new Quat(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()));

        private static StressResult ReadStress(BinaryReader r)
        {
            var x = new StressResult
            {
                ObjectId = r.ReadString(), Name = r.ReadString(), Method = r.ReadString(), Material = r.ReadString(), Yield = r.ReadDouble(), ElementSize = r.ReadDouble(),
                Order = r.ReadInt32()
            };
            x.Nodes = Fa(r) ?? Array.Empty<float>();
            x.Elements = Ia(r) ?? Array.Empty<int>();
            x.Surface = Ia(r) ?? Array.Empty<int>();
            x.BeamWidth = r.ReadDouble();
            x.BeamHeight = r.ReadDouble();
            x.BeamCircular = r.ReadBoolean();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var f = new StressFrame { Time = r.ReadDouble() };
                f.VonMises = Fa(r) ?? Array.Empty<float>();
                f.Displacement = Fa(r) ?? Array.Empty<float>();
                f.MaxVonMises = r.ReadDouble();
                f.MaxDisplacement = r.ReadDouble();
                f.MinSafetyFactor = r.ReadDouble();
                f.ReactionRatio = r.ReadDouble();
                f.TotalLoad = r.ReadDouble();
                f.Iterations = r.ReadInt32();
                f.LoadCount = r.ReadInt32();
                x.Frames.Add(f);
            }

            Sl(r, x.Notes);
            // [fatigue] [modal] the trailer, when the file has it
            if (r.BaseStream.Length - r.BaseStream.Position >= 4 && r.ReadInt32() == 0x52574658)
            {
                if (r.ReadBoolean())
                {
                    x.Fatigue = new Fem.FatigueResult
                    {
                        Damage = r.ReadDouble(), WorstNode = r.ReadInt32(), LifeSeconds = r.ReadDouble(), PeakAmplitude = r.ReadDouble(), Cycles = r.ReadDouble()
                    };
                }

                if (r.ReadBoolean())
                {
                    var mo = new Fem.ModalResult { RigidModes = r.ReadInt32(), Iterations = r.ReadInt32(), Converged = r.ReadBoolean() };
                    int count = r.ReadInt32();
                    for (int k = 0; k < count; k++)
                    {
                        mo.Frequencies.Add(r.ReadDouble());
                        mo.Shapes.Add(Fa(r) ?? Array.Empty<float>());
                    }

                    x.Modal = mo;
                }

                if (r.BaseStream.Length - r.BaseStream.Position >= 26)
                    (x.MeshChange, x.MeshGci, x.MeshExtrapolated, x.MeshChosen, x.MeshSettled) = (r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadBoolean(), r.ReadBoolean());
                if (r.BaseStream.Length - r.BaseStream.Position >= 4) x.Damage = Fa(r) ?? Array.Empty<float>();   // [yorulma-cevrim]
                if (r.BaseStream.Length - r.BaseStream.Position >= 80)   // [kayit-yer]
                {
                    (x.BodyOffset, x.BodyTurn) = Place(r);
                    x.BeamUp = V(r);
                }

                if (r.BaseStream.Length - r.BaseStream.Position >= 8L * x.Frames.Count + 1)   // [kayit-eksik]
                {
                    foreach (var f in x.Frames) f.Temperature = r.ReadDouble();
                    if (r.ReadBoolean())
                    {
                        var forces = new double[r.ReadInt32()];
                        for (int i = 0; i < forces.Length; i++) forces[i] = r.ReadDouble();
                        (x.ExportForces, x.ExportFixed) = (forces, Ia(r));
                        (x.ExportYoung, x.ExportPoisson, x.ExportTime) = (r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
                    }

                    if (r.BaseStream.Length - r.BaseStream.Position < 9) return x;   // [katman-dayanimi]
                    x.Solidity = r.ReadDouble();
                    if (r.ReadBoolean())
                    {
                        int which = r.ReadByte();
                        (x.Layered, x.Brittle) = (which == 1, which == 2);
                        foreach (var f in x.Frames) (f.Split, f.SplitNode, f.Used) = (r.ReadDouble(), r.ReadInt32(), Fa(r) ?? Array.Empty<float>());
                    }

                    if (r.BaseStream.Length - r.BaseStream.Position >= 24) x.Grain = V(r);   // [lif-esnekligi]
                }
            }

            return x;
        }

        private static void WriteThermal(Stream s, ThermalResult x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.ObjectId);
            w.Write(x.Name);
            w.Write(x.Kind);
            w.Write(x.Material);
            w.Write(x.Nx);
            w.Write(x.Ny);
            w.Write(x.Nz);
            w.Write(x.Dx);
            w.Write(x.Dy);
            w.Write(x.Dz);
            W(w, x.Origin);
            W(w, x.Times);
            w.Write(x.Frames.Count);
            foreach (var f in x.Frames) W(w, f);
            w.Write(x.History.Count);
            foreach (var h in x.History)
            {
                w.Write(h.Time);
                w.Write(h.Max);
                w.Write(h.Mean);
                w.Write(h.Power);
            }

            w.Write(x.Sources.Count);
            foreach (var so in x.Sources)
            {
                w.Write(so.Name);
                w.Write(so.X);
                w.Write(so.Y);
            }

            W(w, x.Notes);
            Place(w, x.BodyOffset, x.BodyTurn);   // [kayit-yer]
        }

        private static ThermalResult ReadThermal(BinaryReader r)
        {
            var x = new ThermalResult
            {
                ObjectId = r.ReadString(), Name = r.ReadString(), Kind = r.ReadString(), Material = r.ReadString(), Nx = r.ReadInt32(), Ny = r.ReadInt32(), Nz = r.ReadInt32(),
                Dx = r.ReadDouble(), Dy = r.ReadDouble(), Dz = r.ReadDouble(), Origin = V(r)
            };
            Dl(r, x.Times);
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) x.Frames.Add(Fa(r) ?? Array.Empty<float>());
            n = r.ReadInt32();
            for (int i = 0; i < n; i++) x.History.Add((r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()));
            n = r.ReadInt32();
            for (int i = 0; i < n; i++) x.Sources.Add((r.ReadString(), r.ReadDouble(), r.ReadDouble()));
            Sl(r, x.Notes);
            if (r.BaseStream.Length - r.BaseStream.Position >= 56) (x.BodyOffset, x.BodyTurn) = Place(r);   // [kayit-yer]
            return x;
        }

        private static void WriteCable(Stream s, CableTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.CableId);
            w.Write(x.Times.Count);
            for (int i = 0; i < x.Times.Count; i++)
            {
                w.Write(x.Times[i]);
                w.Write(x.Plugs[i]);
                var a = x.Points[i];
                w.Write(a.Length);
                var bytes = new byte[a.Length * 4];
                Buffer.BlockCopy(a, 0, bytes, 0, bytes.Length);
                w.Write(bytes);
            }
        }

        private static CableTrack ReadCable(BinaryReader r)
        {
            var x = new CableTrack { CableId = r.ReadString() };
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                x.Plugs.Add(r.ReadByte());
                int m = r.ReadInt32();
                var bytes = r.ReadBytes(m * 4);
                var a = new float[m];
                Buffer.BlockCopy(bytes, 0, a, 0, bytes.Length);
                x.Points.Add(a);
            }

            return x;
        }

        private static void WriteVapour(Stream s, VapourTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.Frames.Count);
            for (int i = 0; i < x.Frames.Count; i++)
            {
                w.Write(x.Times[i]);
                var f = x.Frames[i];
                w.Write(f.Length);
                foreach (var p in f)
                {
                    w.Write((float)p.Position.X);
                    w.Write((float)p.Position.Y);
                    w.Write((float)p.Position.Z);
                    w.Write(p.Radius);
                    w.Write(p.Species);
                    w.Write(p.VapourDensity);
                    w.Write(p.MistDensity);
                    w.Write(p.Temperature);
                }
            }
        }

        /// <summary>[vapour] The condensate's drops, frame by frame (the vapour's frames).</summary>
        /// <summary>[render] The liquids' pressure on the parts, frame by frame (each object's id written once per frame it appears in).</summary>
        private static void WritePressure(Stream s, PressureTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(1);   // version
            w.Write(x.Frames.Count);
            for (int i = 0; i < x.Frames.Count; i++)
            {
                w.Write(x.Times[i]);
                var f = x.Frames[i];
                var ids = f.Select(p => p.ObjectId).Distinct().ToList();
                w.Write(ids.Count);
                foreach (var id in ids) w.Write(id);
                w.Write(f.Length);
                foreach (var p in f)
                {
                    w.Write((short)ids.IndexOf(p.ObjectId));
                    w.Write((float)p.Position.X);
                    w.Write((float)p.Position.Y);
                    w.Write((float)p.Position.Z);
                    w.Write((float)p.Normal.X);
                    w.Write((float)p.Normal.Y);
                    w.Write((float)p.Normal.Z);
                    w.Write(p.Pressure);
                    w.Write(p.Area);
                }
            }
        }

        private static PressureTrack? ReadPressure(BinaryReader r)
        {
            if (r.ReadInt32() != 1) return null;
            var x = new PressureTrack();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                var ids = new string[r.ReadInt32()];
                for (int k = 0; k < ids.Length; k++) ids[k] = r.ReadString();
                var f = new PressureTrack.Patch[r.ReadInt32()];
                for (int k = 0; k < f.Length; k++)
                {
                    string id = ids[r.ReadInt16()];
                    var at = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    var normal = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    f[k] = new PressureTrack.Patch(id, at, normal, r.ReadSingle(), r.ReadSingle());
                }

                x.Frames.Add(f);
            }

            return x;
        }

        private static void WriteContacts(Stream s, ContactTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(1);   // version
            w.Write(x.Frames.Count);
            for (int i = 0; i < x.Frames.Count; i++)
            {
                w.Write(x.Times[i]);
                var f = x.Frames[i];
                var ids = f.Select(t => t.A).Concat(f.Select(t => t.B)).Distinct().ToList();
                w.Write(ids.Count);
                foreach (var id in ids) w.Write(id);
                w.Write(f.Length);
                foreach (var t in f)
                {
                    w.Write((short)ids.IndexOf(t.A));
                    w.Write((short)ids.IndexOf(t.B));
                    w.Write((float)t.Point.X);
                    w.Write((float)t.Point.Y);
                    w.Write((float)t.Point.Z);
                    w.Write((float)t.Force.X);
                    w.Write((float)t.Force.Y);
                    w.Write((float)t.Force.Z);
                    w.Write(t.Impact);
                }
            }
        }

        private static void WriteJoints(Stream s, JointTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(1);   // version
            w.Write(x.Frames.Count);
            for (int i = 0; i < x.Frames.Count; i++)
            {
                w.Write(x.Times[i]);
                var f = x.Frames[i];
                var ids = f.Select(l => l.Joint).Concat(f.Select(l => l.Parent)).Concat(f.Select(l => l.Child)).Distinct().ToList();
                w.Write(ids.Count);
                foreach (var id in ids) w.Write(id);
                w.Write(f.Length);
                foreach (var l in f)
                {
                    w.Write((short)ids.IndexOf(l.Joint));
                    w.Write((short)ids.IndexOf(l.Parent));
                    w.Write((short)ids.IndexOf(l.Child));
                    foreach (var v in new[] { l.Anchor, l.Force, l.Torque })
                    {
                        w.Write((float)v.X);
                        w.Write((float)v.Y);
                        w.Write((float)v.Z);
                    }
                }
            }
        }

        private static JointTrack? ReadJoints(BinaryReader r)
        {
            if (r.ReadInt32() != 1) return null;
            var x = new JointTrack();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                var ids = new string[r.ReadInt32()];
                for (int k = 0; k < ids.Length; k++) ids[k] = r.ReadString();
                var f = new JointTrack.Load[r.ReadInt32()];
                for (int k = 0; k < f.Length; k++)
                {
                    string joint = ids[r.ReadInt16()], parent = ids[r.ReadInt16()], child = ids[r.ReadInt16()];
                    Vec3 V() => new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    var anchor = V();
                    var force = V();
                    f[k] = new JointTrack.Load(joint, parent, child, anchor, force, V());
                }

                x.Frames.Add(f);
            }

            return x;
        }

        private static ContactTrack? ReadContacts(BinaryReader r)
        {
            if (r.ReadInt32() != 1) return null;
            var x = new ContactTrack();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                var ids = new string[r.ReadInt32()];
                for (int k = 0; k < ids.Length; k++) ids[k] = r.ReadString();
                var f = new ContactTrack.Touch[r.ReadInt32()];
                for (int k = 0; k < f.Length; k++)
                {
                    string a = ids[r.ReadInt16()], b = ids[r.ReadInt16()];
                    var at = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    var force = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    f[k] = new ContactTrack.Touch(a, b, at, force, r.ReadSingle());
                }

                x.Frames.Add(f);
            }

            return x;
        }

        private static void WriteCondensate(Stream s, VapourTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(1);   // version
            w.Write(x.Drops.Count);
            foreach (var f in x.Drops)
            {
                w.Write(f.Length);
                foreach (var d in f)
                {
                    w.Write((float)d.Position.X);
                    w.Write((float)d.Position.Y);
                    w.Write((float)d.Position.Z);
                    w.Write((float)d.Normal.X);
                    w.Write((float)d.Normal.Y);
                    w.Write((float)d.Normal.Z);
                    w.Write(d.Kg);
                    w.Write(d.Species);
                }
            }
        }

        private static void ReadCondensate(BinaryReader r, VapourTrack x)
        {
            if (r.ReadInt32() != 1) return;
            int n = r.ReadInt32();
            x.Drops.Clear();
            for (int i = 0; i < n; i++)
            {
                var f = new VapourTrack.Drop[r.ReadInt32()];
                for (int k = 0; k < f.Length; k++)
                {
                    var at = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    var normal = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    float kg = r.ReadSingle();
                    f[k] = new VapourTrack.Drop(at, normal, kg, r.ReadString());
                }

                x.Drops.Add(f);
            }
        }

        private static VapourTrack ReadVapour(BinaryReader r)
        {
            var x = new VapourTrack();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                var f = new VapourTrack.Puff[r.ReadInt32()];
                for (int k = 0; k < f.Length; k++)
                {
                    var at = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    float radius = r.ReadSingle();
                    string species = r.ReadString();
                    f[k] = new VapourTrack.Puff(at, radius, species, r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                }

                x.Frames.Add(f);
            }

            return x;
        }

        private static void WriteLiquid(Stream s, LiquidTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.ObjectId);
            w.Write(x.Name);
            w.Write(x.Kind);
            w.Write(x.Spacing);
            w.Write(x.Frames.Count);
            for (int i = 0; i < x.Frames.Count; i++)
            {
                var (lo, hi, q) = x.Frames[i];
                w.Write(x.Times[i]);
                W(w, lo);
                W(w, hi);
                w.Write(q.Length);
                var bytes = new byte[q.Length * 2];
                Buffer.BlockCopy(q, 0, bytes, 0, bytes.Length);
                w.Write(bytes);
            }
        }

        private static void WriteHeatField(Stream s, HeatFieldTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.ObjectId);
            w.Write(x.Name);
            w.Write(x.Grid.Nx);
            w.Write(x.Grid.Ny);
            w.Write(x.Grid.Nz);
            W(w, x.Grid.Min);
            W(w, x.Grid.Max);
            W(w, x.Grid.Grid);
            W(w, x.Offset);
            w.Write(x.Turn.W);
            w.Write(x.Turn.X);
            w.Write(x.Turn.Y);
            w.Write(x.Turn.Z);
            w.Write(x.Frames.Count);
            for (int i = 0; i < x.Frames.Count; i++)
            {
                w.Write(x.Times[i]);
                W(w, x.Frames[i]);
            }

            w.Write(x.Conductivity);   // [kayit-eksik] last: a reader from before stops at the frames
        }

        private static void WriteLidar(Stream s, LidarTrack x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.ObjectId);
            w.Write(x.Name);
            w.Write(x.Times.Count);
            for (int i = 0; i < x.Times.Count; i++)
            {
                w.Write(x.Times[i]);
                W(w, x.Frames[i]);
            }
        }

        private static LidarTrack ReadLidar(BinaryReader r)
        {
            var x = new LidarTrack { ObjectId = r.ReadString(), Name = r.ReadString() };
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                x.Frames.Add(Fa(r) ?? System.Array.Empty<float>());
            }

            return x;
        }

        private static HeatFieldTrack ReadHeatField(BinaryReader r)
        {
            var x = new HeatFieldTrack { ObjectId = r.ReadString(), Name = r.ReadString() };
            int nx = r.ReadInt32(), ny = r.ReadInt32(), nz = r.ReadInt32();
            var min = V(r);
            var max = V(r);
            x.Grid = new RobotTwin.CoreSim.Sandbox.HeatGrid(nx, ny, nz, min, max, Ia(r) ?? Array.Empty<int>());
            x.Offset = V(r);
            x.Turn = new Quat(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                x.Times.Add(r.ReadDouble());
                x.Frames.Add(Fa(r) ?? Array.Empty<float>());
            }

            if (r.BaseStream.Length - r.BaseStream.Position >= 8) x.Conductivity = r.ReadDouble();
            return x;
        }

        private static LiquidTrack ReadLiquid(BinaryReader r)
        {
            var x = new LiquidTrack { ObjectId = r.ReadString(), Name = r.ReadString(), Kind = r.ReadString(), Spacing = r.ReadDouble() };
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                double t = r.ReadDouble();
                var lo = V(r);
                var hi = V(r);
                int m = r.ReadInt32();
                var bytes = r.ReadBytes(m * 2);
                var q = new ushort[m];
                Buffer.BlockCopy(bytes, 0, q, 0, bytes.Length);
                x.Times.Add(t);
                x.Frames.Add((lo, hi, q));
            }

            return x;
        }

        private static void WriteCfd(Stream s, CfdResult x)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            w.Write(x.ObjectId);
            w.Write(x.Name);
            w.Write(x.Is3D);
            w.Write(x.Axis);
            w.Write(x.Nx);
            w.Write(x.Ny);
            w.Write(x.Nz);
            w.Write(x.Dx);
            w.Write(x.Speed);
            w.Write(x.ReferenceLength);
            w.Write(x.ReferenceArea);
            w.Write(x.ReynoldsPhysical);
            w.Write(x.ReynoldsLattice);
            w.Write(x.Tau);
            w.Write(x.LatticeSpeed);
            w.Write(x.AirDensity);
            w.Write(x.TimeStep);
            W(w, x.Times);
            W(w, x.Cd);
            W(w, x.Cl);
            W(w, x.Cs);
            W(w, x.Ux);
            W(w, x.Uy);
            W(w, x.Pressure);
            W(w, x.Vorticity);
            w.Write(x.Solid.Length);
            foreach (bool b in x.Solid) w.Write(b);
            W(w, x.Speed3D);
            w.Write(x.Coarse3D);
            w.Write(x.Streamlines.Count);
            foreach (var sl in x.Streamlines) W(w, sl);
            w.Write(x.MeanCd);
            w.Write(x.MeanCl);
            w.Write(x.Strouhal);
            W(w, x.Notes);
        }

        private static CfdResult ReadCfd(BinaryReader r)
        {
            var x = new CfdResult
            {
                ObjectId = r.ReadString(), Name = r.ReadString(), Is3D = r.ReadBoolean(), Axis = r.ReadString(), Nx = r.ReadInt32(), Ny = r.ReadInt32(), Nz = r.ReadInt32(),
                Dx = r.ReadDouble(), Speed = r.ReadDouble(), ReferenceLength = r.ReadDouble(), ReferenceArea = r.ReadDouble(), ReynoldsPhysical = r.ReadDouble(),
                ReynoldsLattice = r.ReadDouble(), Tau = r.ReadDouble(), LatticeSpeed = r.ReadDouble(), AirDensity = r.ReadDouble(), TimeStep = r.ReadDouble()
            };
            Dl(r, x.Times);
            Dl(r, x.Cd);
            Dl(r, x.Cl);
            Dl(r, x.Cs);
            x.Ux = Fa(r) ?? Array.Empty<float>();
            x.Uy = Fa(r) ?? Array.Empty<float>();
            x.Pressure = Fa(r) ?? Array.Empty<float>();
            x.Vorticity = Fa(r) ?? Array.Empty<float>();
            int n = r.ReadInt32();
            x.Solid = new bool[n];
            for (int i = 0; i < n; i++) x.Solid[i] = r.ReadBoolean();
            x.Speed3D = Fa(r);
            x.Coarse3D = r.ReadInt32();
            n = r.ReadInt32();
            for (int i = 0; i < n; i++) x.Streamlines.Add(Fa(r) ?? Array.Empty<float>());
            x.MeanCd = r.ReadDouble();
            x.MeanCl = r.ReadDouble();
            x.Strouhal = r.ReadDouble();
            Sl(r, x.Notes);
            return x;
        }
    }

    /// <summary>
    /// [r-arayuz] A render's measured costs (wall-clock seconds), from which the render window estimates the next one with
    /// other settings: the recording scales with the simulated time, the stress with the solves (instants × parts), the
    /// air and the heat field with the time, each check with the time.
    /// </summary>
    public sealed class RenderCosts
    {
        public AccuracyPreset Accuracy { get; set; }
        public double SimSeconds { get; set; }

        /// <summary>Building the world, stepping it and recording it.</summary>
        public double Recording { get; set; }

        public double Stress { get; set; }

        /// <summary>The stress solves made: instants × parts (0 with the stress off).</summary>
        public int StressSolves { get; set; }

        public double Air { get; set; }
        public double Heat { get; set; }
        public double Bands { get; set; }
        public double StepCheck { get; set; }
        public double OrderCheck { get; set; }
    }
}
