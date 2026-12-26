using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[flex] What a flexible body is going through now, as a strain gauge, a dial gauge and a calculation would say.</summary>
    public readonly struct FlexReading
    {
        public FlexReading(double tip, double moment, double bending, double shear, double equivalent, double yield, double where, bool plastic, double residual,
            double ovalization = 0, bool buckled = false, double thermalStress = 0, bool thermalBuckled = false,
            Vec3[]? sectionMoments = null, Vec3 rootMoments = default, double modulusA = 0, double modulusB = 0, double[]? sectionAt = null, double split = 0, bool layered = false)
        {
            Split = split;
            Layered = layered;
            SectionMoments = sectionMoments ?? Array.Empty<Vec3>();
            RootMoments = rootMoments;
            ModulusA = modulusA;
            ModulusB = modulusB;
            SectionAt = sectionAt ?? Array.Empty<double>();
            ThermalStress = thermalStress;
            ThermalBuckled = thermalBuckled;
            Ovalization = ovalization;
            Buckled = buckled;
            TipDeflection = tip;
            Moment = moment;
            BendingStress = bending;
            ShearStress = shear;
            EquivalentStress = equivalent;
            Yield = yield;
            Where = where;
            Plastic = plastic;
            ResidualTip = residual;
        }

        /// <summary>How far the tip is from where it would be were the body rigid (m).</summary>
        public double TipDeflection { get; }

        /// <summary>
        /// [yorulma-omur] Each section's moments now, signed (N·m): X the torque about the body's axis, Y the bending about
        /// its side A, Z about its side B; section i lies <see cref="SectionAt"/>[i] from the root. With
        /// <see cref="ModulusA"/> and <see cref="ModulusB"/> they give the stress at any fixed fibre, with its sign, at every
        /// step: σ = ThermalStress·sign + Y/W_A·(±1 by the fibre's side across B) + Z/W_B·(±1 across A), the history a
        /// fatigue count (rainflow, the mean stress's sign) wants at one point of the part.
        /// </summary>
        public Vec3[] SectionMoments { get; }

        /// <summary>[yorulma-omur] The root's section (held by a fixed part), signed as <see cref="SectionMoments"/>.</summary>
        public Vec3 RootMoments { get; }

        /// <summary>
        /// [yorulma-omur] The section's moduli W = I/c (m³) for bending about side A and about side B: the extreme fibre's
        /// stress is M/W. A round section's are the same, about any axis.
        /// </summary>
        public double ModulusA { get; }

        public double ModulusB { get; }

        /// <summary>[yorulma-omur] Each section's distance from the root along the body (m).</summary>
        public double[] SectionAt { get; }

        /// <summary>The largest bending moment in a section (N·m).</summary>
        public double Moment { get; }

        /// <summary>The largest bending stress (Pa: σ = M·c/I, both directions at the corner) and torsion's shear stress (Pa).</summary>
        public double BendingStress { get; }

        public double ShearStress { get; }

        /// <summary>von Mises: √(σ² + 3τ²) at that section (Pa).</summary>
        public double EquivalentStress { get; }

        public double Yield { get; }

        /// <summary>Where that section is, from the −axis end (m).</summary>
        public double Where { get; }

        /// <summary>[katman-esnek] The largest share of what its layers or its grain bear (1: they part), and whether they are layers; 0 for a material as strong every way.</summary>
        public double Split { get; }

        public bool Layered { get; }

        /// <summary>It comes apart there before it yields.</summary>
        public bool SplitsFirst => Split > 0 && Split * Yield > EquivalentStress;

        public double SafetyFactor => SplitsFirst ? 1 / Split : EquivalentStress > 0 ? Yield / EquivalentStress : double.PositiveInfinity;

        /// <summary>A section has yielded through (a plastic hinge): the body stays bent when the load goes.</summary>
        public bool Plastic { get; }

        /// <summary>The tip's set the hinges keep: where it would rest with no load at all (m).</summary>
        public double ResidualTip { get; }

        /// <summary>[shell] A thin tube's worst flattening ζ (its diameter's change over the diameter; Brazier's peak at 2/9).</summary>
        public double Ovalization { get; }

        /// <summary>[shell] A thin tube's wall buckled or its section collapsed (Brazier): it kinked there.</summary>
        public bool Buckled { get; }

        /// <summary>[shared] The axial stress its temperature puts in it when both its ends are held (Pa, negative in compression).</summary>
        public double ThermalStress { get; }

        /// <summary>[shared] Held at both ends and warmed past Euler's load, it bowed out.</summary>
        public bool ThermalBuckled { get; }
    }

    /// <summary>
    /// [flex] Stresses and yield of a flexible body. Each joint's bending moment is its springs' (k·θ about each cross-section
    /// axis, G·J/ℓ·θ in torsion), and a static body's clamp section takes the first joint's moment plus its shear times the
    /// half piece. Bending stress is σ = M·c/I in each direction (added at the corner), torsion's τ = T·(3w + 1.8t)/(w²t²)
    /// (Roark, a rectangle w ≥ t), and von Mises' √(σ² + 3τ²) is weighed against the material's yield. A joint whose moment
    /// reaches the section's plastic moment (σy·w·t²/4 across, σy/√3·t²(3w − t)/6 in torsion) yields: its rest angle moves so
    /// the moment stays there (a plastic hinge), and the body keeps that set when the load goes, as a steel ruler bent too far
    /// does. [d5-4] The hinge hardens as the material does: its plastic moment grows by (H/E)·k for each radian it has turned
    /// plastically (H the material's linear hardening modulus, k the joint's spring), which is a tangent stiffness of E_t·I/ℓ
    /// past yield. [d2-12] A hinged section bent until its outer fibre stretches past the material's elongation at break
    /// snaps: its joint lets go and the body comes apart there. First yield is an event, and so is a snap.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class FlexInfo
        {
            public readonly List<SceneJoint> Joints = new List<SceneJoint>();
            public Vec3 K;                       // twist, bending about A, bending about B (N·m/rad)
            public Vec3[] Rest = Array.Empty<Vec3>();   // each joint's rest angles (twist, swing about A, swing about B), rad
            public double SideA, SideB;          // the section's sides along A and along B (m)
            public double Yield, Length, Piece;  // Pa, m, m (ℓ)

            /// <summary>[kalici-sekil-olcum] The work its plastic hinges have taken (J): the moment they yield at times the turn they take.</summary>
            public double PlasticWork;
            public double Centre0;               // the root piece's centre along the beam, from the beam's centre (m)
            public bool Rod;                     // [flex-rod] a round section: a solid rod or a tube
            public double RodOuter, RodInner;    // its radii (m)
            public bool RootStatic, Yielded, Plastic;
            public FlexReading Last;

            /// <summary>
            /// [render] Each joint's section's von Mises stress at the last step (Pa), and the clamp's at a static root: what
            /// colours the body by its stress in a replay.
            /// </summary>
            public double[]? Sections;
            public double RootSection;
            public Vec3[]? Moments;               // [yorulma-omur] each section's signed (torque, about A, about B), N·m
            public double[]? MomentsAt;           // and its distance from the root (m)
            public Vec3 RootMoments;

            // [shared] its material at its temperature: E and the yield stress follow StructuralMaterial's curves (a warm PLA
            // arm sags, past its glass transition it droops), from the build's values at 25 °C
            public StructuralMaterial? Material;
            public double Yield0, PlateD0, Softening = 1;

            /// <summary>[katman-esnek] Its weak planes (a beam's in its sections' frame, a plate's in its cells'), its strength as made, whether it has said they part, and room for a stress.</summary>
            public WeakPlanes? Weak;
            public double Ultimate0;
            public bool SplitTold;
            public double[]? Stress6;
            public List<(SceneJoint Joint, Vec3? K, Vec3? C)>? Springs;   // a plate's, as built

            // [shell] a beam's springs as built (twist, about A, about B) and, for a thin tube, each joint's bending stiffness
            // left by its section's ovalisation (Brazier), its kinked joints and its worst flattening
            public Vec3 C;
            public bool LockA, LockB;   // a bending axis held rigid (too stiff for the substep): its moment from the reaction torque
            public double[]? Oval;
            public bool[]? Kinked;
            public bool Buckled;
            public double WorstOval;

            // [shared] thermal expansion: the room's temperature, where its size is as made and it is free of stress (a part
            // placed warm is already grown, a bimetal placed warm already curled), each joint's anchors as built, its
            // ends' restraint (Euler's K; 0 when an end is free), the length factor applied now, its thermal stress (Pa,
            // negative in compression) and whether that buckled it
            public double ThermalRef = double.NaN, EndK, Expansion = 1, ThermalStress, JointSpan;
            public double ExpansionV = 1;   // [flex-plate] a plate's growth across it (v) as well
            public Vec3[]? RootRow0;          // [flex-plate] its static root row's pieces as built (they spread with it)
            public (Vec3 P, Vec3 C)[]? Anchors0;
            public bool ThermalBuckled;

            // [shared] a bimetal's second layer (null for one material), its share of the thickness, whether it lies across B
            // (else A), and the turn its temperature puts in every joint's rest (twist, about A, about B)
            public StructuralMaterial? Layer;
            public double LayerShare;
            public bool LayerOnB;
            public Vec3 ThermalSwing;

            /// <summary>[shared] Posed at its warm turns this step: its joints' angles are the last substep's until the next.</summary>
            public bool JustPosed;

            /// <summary>
            /// [shared] A thermally buckled beam's bow: each joint's turn along its first buckling mode (the springs hold it, and it
            /// counts as bending in the stresses), and which way it went (+1 or −1 along the softer axis), 0 before it buckled.
            /// </summary>
            public Vec3[]? Bow;
            public int BowSide;
            public double BowAmplitude;

            /// <summary>[shell] Where its tip rests in its root piece's frame (a rigid body's tip: straight, or along its arc).</summary>
            public Vec3? RestTip;

            /// <summary>[d5-4] Each joint's plastic turn so far (twist, about A, about B; rad): what its plastic moment has grown by.</summary>
            public Vec3[]? Hardened;

            /// <summary>[fem-plastik] Its sections' fibres and their plastic state (null until built): see WorldPhysics.FlexFibres.cs.</summary>
            public FlexFibres? Fibres;

            /// <summary>
            /// [d5-4] A plate's: each side's plastic bend (rad, in its joint's swing) and its plastic turn so far, in
            /// <see cref="PlateJoints"/>' order; its cells' diagonals (the cell they cross) and their plastic bends.
            /// </summary>
            public double[]? PlateRest, PlateHardened, DiagonalRest;
            public readonly List<(SceneJoint Joint, int I, int J)> PlateDiagonals = new List<(SceneJoint, int, int)>();

            /// <summary>[flex-plate] A plate's lattice (null for a beam), its D and ν, and its sides' joints (direction 0 u, 1 v; the width each carries; the piece it ends at).</summary>
            public FlexPlate? Plate;
            public double PlateD;

            /// <summary>
            /// [lif-esnekligi] A plate's other moduli over <see cref="PlateD"/>, its bending's along u: bending along v, each one's part in the other (ν in a
            /// plate alike every way) and twisting (1 − ν).
            /// </summary>
            public double PlateV = 1, PlateC, PlateT;
            public double[]? PlateStresses;   // [render] each piece's stress now (Pa, von Mises), in the lattice's order
            public readonly List<(SceneJoint Joint, int Dir, double Width, int I, int J)> PlateJoints = new List<(SceneJoint, int, double, int, int)>();
        }

        private static FlexInfo NewFlexInfo(WorldObject o, StructuralMaterial mat, Vec3 k, double length, double piece, double centre0, double sideA, double sideB)
        {
            return new FlexInfo
            {
                K = k, SideA = sideA, SideB = sideB, Yield = mat.Yield, Length = length, Piece = piece, Centre0 = centre0,
                RootStatic = o.IsStatic, Material = mat, Yield0 = mat.Yield, Ultimate0 = mat.Ultimate
            };
        }

        /// <summary>[flex] The flexible body's stresses, deflection and yield now; null for any other object.</summary>
        public FlexReading? FlexStateOf(string objectId) =>
            _items.TryGetValue(objectId, out var it) && it.FlexInfo != null ? it.FlexInfo.Last : null;

        /// <summary>
        /// [render] A flexible body's stress piece by piece now (Pa, von Mises): a beam's piece carries the worse of the sections
        /// at its two ends (the clamp's at a static root); a plate's piece, in its lattice's order, the stress of its own cell
        /// (its moments from the turns of the sides it has); null for any other object.
        /// </summary>
        /// <summary>[kalici-sekil-olcum] The work a flexible body's plastic hinges have taken (J), and its tip's permanent set now (m); null for a part that is not one.</summary>
        public (double PlasticWork, double PermanentTip)? FlexPlasticity(string objectId) =>
            _items.TryGetValue(objectId, out var it) && it.FlexInfo is { } f ? (f.PlasticWork, f.Last.ResidualTip) : null;

        public double[]? FlexPieceStresses(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.FlexInfo is not { } f || it.Flex == null) return null;
            if (f.Plate != null) return f.PlateStresses is { } cells && cells.Length == it.Flex.Count ? (double[])cells.Clone() : new double[it.Flex.Count];
            if (f.Sections is not { } s) return null;
            var pieces = new double[it.Flex.Count];
            for (int k = 0; k < pieces.Length; k++)
            {
                double before = k == 0 ? (f.RootStatic ? f.RootSection : 0) : k - 1 < s.Length ? s[k - 1] : 0;
                double after = k < s.Length ? s[k] : 0;
                pieces[k] = Math.Max(before, after);
            }

            return pieces;
        }

        /// <summary>[yorulma-omur] The section's moduli I/c (m³) for bending about A and about B, as <see cref="SectionStress"/> takes them.</summary>
        private static (double A, double B) SectionModuli(FlexInfo f)
        {
            if (f.Rod)
            {
                double w = Math.PI * (Math.Pow(f.RodOuter, 4) - Math.Pow(f.RodInner, 4)) / 4 / Math.Max(1e-12, f.RodOuter);
                return (w, w);
            }

            // about A the section bends across B (I = a·b³/12, fibre b/2): W = a·b²/6; about B, b·a²/6
            return (f.SideA * f.SideB * f.SideB / 6, f.SideB * f.SideA * f.SideA / 6);
        }

        /// <summary>Stresses of a section carrying moments about A and B and a torque T (N·m): (σ bending, τ, von Mises).</summary>
        private static (double Sigma, double Tau, double Equivalent) SectionStress(FlexInfo f, double ma, double mb, double t)
        {
            if (f.Rod)
            {
                // [flex-rod] a round section bends about the moments' resultant: σ = M·ro/I, τ = T·ro/J at the outer fibre
                double i = Math.PI * (Math.Pow(f.RodOuter, 4) - Math.Pow(f.RodInner, 4)) / 4;
                double s = Math.Sqrt(ma * ma + mb * mb) * f.RodOuter / Math.Max(1e-24, i);
                double tr = Math.Abs(t) * f.RodOuter / Math.Max(1e-24, 2 * i);
                return (s, tr, Math.Sqrt(s * s + 3 * tr * tr));
            }

            double a = f.SideA, b = f.SideB;
            // about A the section bends across B (I = a·b³/12, fibre b/2); about B across A
            double sigma = 6 * Math.Abs(ma) / Math.Max(1e-18, a * b * b) + 6 * Math.Abs(mb) / Math.Max(1e-18, b * a * a);
            double w = Math.Max(a, b), th = Math.Min(a, b);
            double tau = Math.Abs(t) * (3 * w + 1.8 * th) / Math.Max(1e-24, w * w * th * th);
            return (sigma, tau, Math.Sqrt(sigma * sigma + 3 * tau * tau));
        }

        /// <summary>
        /// [shared] A flexible body at its temperature: its springs' stiffness scaled by E(T)/E(25 °C), their damping by the
        /// square root (the same damping ratio), the yield stress and a plate's D by the material's own factors.
        /// </summary>
        private void Soften(Item it, FlexInfo f, double tempC)
        {
            if (f.Material == null) return;
            double k = f.Material.ModulusFactor(tempC);
            if (Math.Abs(k - f.Softening) < 0.002) return;
            f.Softening = k;
            f.Yield = f.Yield0 * f.Material.YieldFactor(tempC);
            if (f.Plate != null)
            {
                if (f.Springs == null)
                {
                    var solids = new HashSet<SceneBody>(it.Flex!);
                    f.Springs = _flexJoints.Where(j => solids.Contains(j.A) || (j.B != null && solids.Contains(j.B)))
                        .Select(j => (j, j.AngularDriveStiffnessAxes, j.AngularDriveDampingAxes)).ToList();
                    f.PlateD0 = f.PlateD;
                }

                double c = Math.Sqrt(Math.Max(0, k));
                foreach (var (joint, stiffness, damping) in f.Springs)
                {
                    if (stiffness is { } s) joint.AngularDriveStiffnessAxes = s * Math.Max(1e-6, k);
                    if (damping is { } d) joint.AngularDriveDampingAxes = d * c;
                }

                f.PlateD = f.PlateD0 * k;
            }
            else
            {
                for (int i = 0; i < f.Joints.Count; i++) SetSprings(f, i);
            }

            Scene.Wake(it.Body);
        }

        /// <summary>
        /// [shared] [shell] A beam joint's springs now: as built, times E(T)/E(25 °C) (damping by its square root, the same
        /// damping ratio), a thin tube's bending times what its ovalised section has left.
        /// </summary>
        private static void SetSprings(FlexInfo f, int i)
        {
            double k = Math.Max(1e-6, f.Softening), s = f.Oval?[i] ?? 1;
            double c = Math.Sqrt(k), cs = Math.Sqrt(s);
            f.Joints[i].AngularDriveStiffnessAxes = new Vec3(f.K.X * k, f.K.Y * k * s, f.K.Z * k * s);
            f.Joints[i].AngularDriveDampingAxes = new Vec3(f.C.X * c, f.C.Y * c * cs, f.C.Z * c * cs);
        }

        /// <summary>
        /// [shell] A thin-walled tube's own limits in bending (r/t ≥ 5, mean radius r, wall t): the local buckling moment of its
        /// compressed wall, σcr·I/ro with σcr = γ·E·t/(r·√(3(1−ν²))) and NASA SP-8007's knockdown for bending
        /// γ = 1 − 0.731·(1 − e^(−√(r/t)/16)), and Brazier's limit moment 0.987·E·r·t²/√(1−ν²) where its section flattens
        /// (ovalises) until it collapses; null for anything else.
        /// </summary>
        private static (double R, double T, double Nu, double E, double SigmaCr, double Local, double Brazier)? ThinTube(FlexInfo f)
        {
            if (!f.Rod || f.RodInner <= 0 || f.Material == null) return null;
            double t = f.RodOuter - f.RodInner, r = (f.RodOuter + f.RodInner) / 2;
            if (t <= 0 || r / t < 5) return null;
            double nu = f.Material.Nu, e = f.Material.E * f.Softening, root = Math.Sqrt(1 - nu * nu);
            double gamma = 1 - 0.731 * (1 - Math.Exp(-Math.Sqrt(r / t) / 16));
            double sigmaCr = gamma * e * t / (r * Math.Sqrt(3 * (1 - nu * nu)));
            double inertia = Math.PI * (Math.Pow(f.RodOuter, 4) - Math.Pow(f.RodInner, 4)) / 4;
            return (r, t, nu, e, sigmaCr, sigmaCr * inertia / f.RodOuter, 0.987 * e * r * t * t / root);
        }

        /// <summary>
        /// [shared] A flexible beam at its temperature grows by α·ΔT from the room's (its size is as made there; its material's α): each joint's
        /// anchors move apart from their pieces' centres. Held at both ends (a static root or an end jointed to a static part, at
        /// each end) it cannot: it stays straight under the compressive stress −E·α·ΔT until that reaches Euler's load
        /// π²·E·I/(K·L)² (K 0.5 clamped at both ends, 0.7 clamped and pinned, 1 pinned at both); past it, it buckles (an event)
        /// and its stress stays at the buckling stress. The bow it takes is not simulated: it stays straight. Cooled while held,
        /// it carries the tension −E·α·ΔT.
        /// </summary>
        private void ThermalExpand(Item it, FlexInfo f, double tempC)
        {
            if (f.Material == null || f.Joints.Count == 0 || double.IsNaN(tempC)) return;
            if (double.IsNaN(f.ThermalRef))
            {
                f.ThermalRef = _ambient;   // its size is as made, at the room's temperature
                f.Anchors0 = f.Joints.Select(j => (j.AnchorP, j.AnchorC)).ToArray();
                f.JointSpan = f.Anchors0.Sum(a => a.P.Length + a.C.Length);
                f.EndK = EndRestraint(it, f);
                if (f.Layer != null)
                {
                    // [shared] a bimetal placed warm is curled from the start: posed at its warm turns, it does not lash out
                    // from straight at the first step (300 MPa at its root, past an Invar strip's yield, for a 120 °C strip)
                    Bimetal(it, f, tempC);
                    PoseAtTargets(f);
                    f.JustPosed = true;
                }

                return;
            }

            double strain = f.Material.Alpha * (tempC - f.ThermalRef), free = strain, stress = 0;
            if (f.EndK > 0)
            {
                double e = f.Material.E * Math.Max(1e-6, f.Softening);
                double area = f.Rod ? Math.PI * (f.RodOuter * f.RodOuter - f.RodInner * f.RodInner) : f.SideA * f.SideB;
                double inertia = f.Rod
                    ? Math.PI * (Math.Pow(f.RodOuter, 4) - Math.Pow(f.RodInner, 4)) / 4
                    : Math.Min(f.SideA * Math.Pow(f.SideB, 3), f.SideB * Math.Pow(f.SideA, 3)) / 12;
                double critical = Math.PI * Math.PI * inertia / Math.Pow(f.EndK * f.Length, 2) / Math.Max(1e-12, area);   // Euler's strain
                if (strain > critical)
                {
                    // [shared] past Euler's load the strain over the critical one is the beam's extra length: it bows out by it
                    // (the first mode's shortening a²·π²/(4L) taking it up) and stays compressed at the critical strain
                    free = strain - critical;
                    stress = -e * critical;
                    Bow(it, f, (strain - critical) * f.Length);
                    if (!f.ThermalBuckled)
                    {
                        f.ThermalBuckled = true;
                        Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Yielded, EventCodes.FlexThermalBuckled,
                            $"{it.Object.Name}: ısıl burkulma: iki ucu tutulu, {tempC - f.ThermalRef:0} K ısınınca basma gerilmesi Euler sınırına ({e * critical / 1e6:0.#} MPa) vardı; kiriş burkuldu",
                            Invariant($"{it.Object.Name}: thermal buckling: held at both ends and warmed {tempC - f.ThermalRef:0} K, its compressive stress reached the Euler limit ({e * critical / 1e6:0.#} MPa); the beam buckled"),
                            e * critical, false));
                    }
                }
                else
                {
                    free = 0;
                    stress = -e * strain;
                    if (f.Bow != null) Bow(it, f, 0);   // cooled back under Euler's load: straight again
                }
            }

            f.ThermalStress = stress;
            if (f.Layer != null) Bimetal(it, f, tempC);
            // the pieces themselves stay rigid: the joints' span (the beam less its end pieces' outer halves) takes the whole
            // beam's growth, so its tip goes where a continuous bar's would
            double s = 1 + free * f.Length / Math.Max(1e-9, f.JointSpan);
            if (Math.Abs(s - f.Expansion) < 1e-9) return;
            f.Expansion = s;
            for (int i = 0; i < f.Joints.Count; i++)
            {
                f.Joints[i].AnchorP = f.Anchors0![i].P * s;
                f.Joints[i].AnchorC = f.Anchors0[i].C * s;
            }

            foreach (var piece in it.Flex!) Scene.Wake(piece);   // [shared] its pieces, not its root alone: asleep they did not move
        }

        /// <summary>
        /// [shared] A beam held at both ends and buckled by heat bows out along its first mode, by as much as its extra length
        /// ΔL takes: a = (2/π)·√(L·ΔL) (both ends clamped, w = a/2·(1 − cos 2πx/L); pinned, w = a·sin πx/L: either shortens its
        /// chord by a²π²/(4L)). Each joint turns by the mode's curvature over its piece, about the softer axis, the way the
        /// beam already leant (its own sag: down for a level strip). The springs hold the bow and it counts as bending in the
        /// beam's stresses (M = E·I·κ); the joints' anchors take the extra length.
        /// </summary>
        private void Bow(Item it, FlexInfo f, double extra)
        {
            int n = f.Joints.Count;
            if (n == 0) return;
            f.Bow ??= new Vec3[n];
            double l = f.Length, a = extra > 0 ? 2 / Math.PI * Math.Sqrt(l * extra) : 0;
            bool soft = f.K.Y <= f.K.Z;   // the joint frame's A axis (its swing 1) is the softer one
            var curvature = new double[n];
            for (int i = 0; i < n; i++)
            {
                double x = (i + 0.5) * f.Piece;
                curvature[i] = f.EndK < 0.6
                    ? 2 * Math.PI * Math.PI / (l * l) * Math.Cos(2 * Math.PI * x / l)   // clamped at both ends
                    : -Math.PI * Math.PI / (l * l) * Math.Sin(Math.PI * x / l);          // pinned (and clamped–pinned, near it)
            }

            if (f.BowSide == 0 && a > 0)
            {
                // which way: as it already leans along the mode (its sag), else the first way
                double lean = 0;
                for (int i = 0; i < n; i++)
                {
                    var j = f.Joints[i];
                    double now = soft ? j.Swing1 - f.Rest[i].Y : j.Swing2 - f.Rest[i].Z;
                    lean += now * curvature[i];
                }

                f.BowSide = lean < 0 ? -1 : 1;
            }

            if (Math.Abs(a - f.BowAmplitude) < 1e-7 && a > 0) return;
            f.BowAmplitude = a;
            for (int i = 0; i < n; i++)
            {
                double turn = f.BowSide * a * curvature[i] * f.Piece;
                f.Bow[i] = soft ? new Vec3(0, turn, 0) : new Vec3(0, 0, turn);
                SetTarget(f, i);
            }

            if (a == 0) f.BowSide = 0;
            foreach (var piece in it.Flex!) Scene.Wake(piece);
        }

        /// <summary>[shared] A beam joint's drive target: its rest turn, its bimetal warmth's and its bow's.</summary>
        private static void SetTarget(FlexInfo f, int i)
        {
            var r = f.Rest[i];
            var w = f.ThermalSwing;
            var b = f.Bow?[i] ?? Vec3.Zero;
            f.Joints[i].TargetRotation = SceneJoint.FromSwingTwist(r.X + w.X + b.X, r.Y + w.Y + b.Y, r.Z + w.Z + b.Z);
        }

        /// <summary>
        /// [flex-plate] [shared] A flexible plate at its temperature grows by α·ΔT both ways from the room's (its size as made
        /// there): its pieces stay rigid, and the joints along each side take the plate's growth (the anchors along u by
        /// 1 + α·ΔT·Lu/(Lu − cu/2), across it the same with v), so its free edge goes where a continuous plate's would. A plate
        /// held at both ends along u (its static root edge and its far edge jointed to a fixed part) cannot grow that way: it
        /// carries σ = −E·α·ΔT in its yield check, still growing across. Its buckling is not modelled. A plate placed warm is
        /// grown from the start.
        /// </summary>
        private void PlateExpand(Item it, FlexInfo f, double tempC)
        {
            var p = f.Plate!;
            if (f.Material == null || f.PlateJoints.Count == 0 || double.IsNaN(tempC)) return;
            if (double.IsNaN(f.ThermalRef))
            {
                f.ThermalRef = _ambient;
                f.Anchors0 = f.PlateJoints.Select(x => (x.Joint.AnchorP, x.Joint.AnchorC)).ToArray();
                f.EndK = PlateHeldAcross(it, p) ? 0.5 : 0;
                if (it.Object.IsStatic)
                {
                    f.RootRow0 = new Vec3[p.Nv + 1];
                    for (int j = 0; j <= p.Nv; j++) f.RootRow0[j] = it.Flex![p.Index(0, j)].Position;
                }
            }

            double strain = f.Material.Alpha * (tempC - f.ThermalRef);
            double su = 1 + strain * p.Lu / Math.Max(1e-9, p.Lu - p.CellU / 2), sv = 1 + strain * p.Lv / Math.Max(1e-9, p.Lv - p.CellV / 2);
            f.ThermalStress = 0;
            if (f.EndK > 0)
            {
                su = 1;
                f.ThermalStress = -f.Material.E * Math.Max(1e-6, f.Softening) * strain;
            }

            if (Math.Abs(su - f.Expansion) < 1e-9 && Math.Abs(sv - f.ExpansionV) < 1e-9) return;
            f.Expansion = su;
            f.ExpansionV = sv;
            for (int i = 0; i < f.PlateJoints.Count; i++)
            {
                var (joint, dir, _, _, _) = f.PlateJoints[i];
                double s = dir == 0 ? su : sv;
                joint.AnchorP = f.Anchors0![i].P * s;
                joint.AnchorC = f.Anchors0[i].C * s;
            }

            if (f.RootRow0 is { } row)
            {
                // its held edge grows across with it, from its middle (pinned there, every column held its width: it could not
                // grow across at all)
                var middle = (row[0] + row[row.Length - 1]) / 2;
                var across = it.Flex![0].Orientation.Rotate(Along(p.AxisV, 1));
                for (int j = 0; j < row.Length; j++)
                {
                    var d = row[j] - middle;
                    it.Flex[p.Index(0, j)].Position = middle + d + across * (d.Dot(across) * (sv - 1));
                }
            }

            foreach (var piece in it.Flex!) Scene.Wake(piece);
        }

        /// <summary>[flex-plate] Whether a static plate's far edge (u's +end) is jointed to a fixed part too: held at both ends along u.</summary>
        private bool PlateHeldAcross(Item it, FlexPlate p)
        {
            if (!it.Object.IsStatic) return false;
            var far = new HashSet<SceneBody>();
            for (int j = 0; j <= p.Nv; j++) far.Add(it.Flex![p.Index(p.Nu, j)]);
            foreach (var j in Scene.Joints)
            {
                if (_flexJoints.Contains(j)) continue;
                var (mine, other) = far.Contains(j.A) ? (j.A, j.B) : j.B != null && far.Contains(j.B) ? (j.B, (SceneBody?)j.A) : (null, null);
                if (mine == null) continue;
                if (other == null || other.IsStatic) return true;
            }

            return false;
        }

        /// <summary>
        /// [shared] Poses a flexible beam's pieces where its joints' drives hold them now, from its root out (each child at its
        /// joint's target turn in its parent's joint frame, its anchor on its parent's), at rest.
        /// </summary>
        private static void PoseAtTargets(FlexInfo f)
        {
            foreach (var j in f.Joints)
            {
                if (j.ParentBody is not { } parent || j.B is not { } child || child.IsStatic) continue;
                var turn = (parent.Orientation * j.FrameP * j.TargetRotation * j.FrameC.Conjugate).Normalized();
                child.Orientation = turn;
                child.Position = parent.Position + parent.Orientation.Rotate(j.AnchorP) - turn.Rotate(j.AnchorC);
                child.Velocity = Vec3.Zero;
                child.AngularVelocity = Vec3.Zero;
            }
        }

        /// <summary>
        /// [shared] A bimetal strip: its layers' different expansion bend it by Timoshenko's (1925) curvature
        /// κ = 6·(α₂ − α₁)·ΔT·(1 + m)² / (h·(3·(1 + m)² + (1 + m·n)·(m² + 1/(m·n)))), m = t₁/t₂, n = E₁/E₂, toward its
        /// less expanding layer. Every joint's rest turn takes κ·ℓ: free, it curls; held, it pushes on what holds it.
        /// </summary>
        private void Bimetal(Item it, FlexInfo f, double tempC)
        {
            var m1 = f.Material!;
            var m2 = f.Layer!;
            double t = f.LayerOnB ? f.SideB : f.SideA, t2 = f.LayerShare * t, t1 = t - t2;
            double m = t1 / t2, n = m1.E / m2.E;
            double kappa = 6 * (m2.Alpha - m1.Alpha) * (tempC - f.ThermalRef) * (1 + m) * (1 + m) / (t * (3 * (1 + m) * (1 + m) + (1 + m * n) * (m * m + 1 / (m * n))));
            // the layer on the thin side's + face: the more it grows, the more the strip curls toward its − face
            double toward = -kappa * f.Piece;   // each joint's turn toward the + face
            var swing = f.LayerOnB ? new Vec3(0, -toward, 0) : new Vec3(0, 0, toward);
            if ((swing - f.ThermalSwing).Length < 1e-9) return;
            f.ThermalSwing = swing;
            for (int i = 0; i < f.Joints.Count; i++) SetTarget(f, i);

            foreach (var piece in it.Flex!) Scene.Wake(piece);   // asleep, its pieces would not follow (only its root was woken)
        }

        /// <summary>
        /// [shared] How a beam's ends are held, as Euler's effective-length factor: each end clamped (a static root, a fixed joint
        /// to a static part) or pinned (a hinge or a ball joint to one); 0 when either end is free.
        /// </summary>
        private double EndRestraint(Item it, FlexInfo f)
        {
            int Hold(SceneBody end, bool root)
            {
                int best = root && f.RootStatic ? 2 : 0;
                foreach (var j in Scene.Joints)
                {
                    if (_flexJoints.Contains(j) || (j.A != end && j.B != end)) continue;
                    var other = j.A == end ? j.B : j.A;
                    if (other != null && !other.IsStatic) continue;
                    best = Math.Max(best, j.Kind is JointKind.Fixed or JointKind.Configurable ? 2 : j.Kind is JointKind.Hinge or JointKind.Ball ? 1 : 0);
                }

                return best;
            }

            int a = Hold(it.Flex![0], true), b = Hold(it.Flex[it.Flex.Count - 1], false);
            if (a == 0 || b == 0) return 0;
            return a == 2 && b == 2 ? 0.5 : a == 1 && b == 1 ? 1.0 : 0.699;
        }

        private void StepFlex()
        {
            foreach (var it in _items.Values)
            {
                var f = it.FlexInfo;
                if (f == null || it.Flex == null || it.FlexLengths == null) continue;
                if (_thermal.TryGetValue(it.Object.Id, out var heat)) Soften(it, f, heat.T);   // [shared]
                if (f.Plate != null)
                {
                    if (heat != null) PlateExpand(it, f, heat.T);   // [flex-plate] [shared]
                    StepFlexPlate(it, f);   // [flex-plate]
                    continue;
                }

                if (heat != null) ThermalExpand(it, f, heat.T);   // [shared]
                if (f.JustPosed)
                {
                    f.JustPosed = false;   // read its stresses from the next step, at the posed angles
                    continue;
                }

                var root = it.Flex[0];
                var rootTurn = root.Orientation;
                double best = -1, bestM = 0, bestSigma = 0, bestTau = 0, where = 0, split = 0, parting = 0;
                var opened = Vec3.UnitX;

                if (f.Sections == null || f.Sections.Length != f.Joints.Count) f.Sections = new double[f.Joints.Count];
                if (f.Moments == null || f.Moments.Length != f.Joints.Count)
                {
                    f.Moments = new Vec3[f.Joints.Count];
                    f.MomentsAt = new double[f.Joints.Count];
                }
                void Section(double ma, double mb, double t, double at, int index)
                {
                    if (index >= 0)
                    {
                        f.Moments![index] = new Vec3(t, ma, mb);   // [yorulma-omur] signed, for a fatigue count
                        f.MomentsAt![index] = at;
                    }
                    else f.RootMoments = new Vec3(-t, -ma, -mb);   // the wall's reaction on the body: the section's own moment is its opposite
                    var (sigma, tau, eq) = SectionStress(f, ma, mb, t);
                    if (f.ThermalStress != 0)
                    {
                        sigma += Math.Abs(f.ThermalStress);   // [shared] its thermal stress, on every section, at the bending's worse fibre
                        eq = Math.Sqrt(sigma * sigma + 3 * tau * tau);
                    }

                    if (index >= 0) f.Sections![index] = eq;   // [render] each section's, for colouring the body
                    else f.RootSection = eq;
                    parting = 0;
                    if (f.Weak != null)
                    {
                        // [katman-esnek] its layers or its grain, at the fibre that is pulled: what its warmth presses, it presses
                        double bend = f.ThermalStress != 0 ? sigma - Math.Abs(f.ThermalStress) + f.ThermalStress : sigma;
                        parting = SplitOf(f, f.Weak, bend, tau, out opened);
                        split = Math.Max(split, parting);
                    }

                    if (eq <= best) return;
                    best = eq;
                    bestM = Math.Sqrt(ma * ma + mb * mb);
                    bestSigma = sigma;
                    bestTau = tau;
                    where = at;
                }

                var shell = ThinTube(f);   // [shell]
                if (shell != null)
                {
                    f.Oval ??= Enumerable.Repeat(1.0, f.Joints.Count).ToArray();
                    f.Kinked ??= new bool[f.Joints.Count];
                }

                double worstOval = 0;
                for (int i = 0; i < f.Joints.Count; i++)
                {
                    var j = f.Joints[i];
                    if (j.Broken)
                    {
                        Section(0, 0, 0, (i + 0.5) * f.Piece, i);   // it came apart there: its turn is no strain
                        continue;
                    }

                    // the joint's springs as they are now (its temperature, a tube's ovalisation): what its moments come from
                    double s = f.Oval?[i] ?? 1;
                    var K = new Vec3(f.K.X * f.Softening, f.K.Y * f.Softening * s, f.K.Z * f.Softening * s);
                    // the joint's elastic turn from its rest, and the hinge that yields (Plasticity)
                    var rest = f.Rest[i];
                    var warm = f.ThermalSwing;   // [shared] a bimetal's: its warmth's own turn, no strain
                    double eT = j.Twist - rest.X - warm.X, e1 = j.Swing1 - rest.Y - warm.Y, e2 = j.Swing2 - rest.Z - warm.Z;
                    double mpA = f.Yield * f.SideA * f.SideB * f.SideB / 4, mpB = f.Yield * f.SideB * f.SideA * f.SideA / 4;
                    double w = Math.Max(f.SideA, f.SideB), th = Math.Min(f.SideA, f.SideB);
                    double tp = f.Yield / Math.Sqrt(3) * th * th * (3 * w - th) / 6;
                    bool moved = false;
                    f.Hardened ??= new Vec3[f.Joints.Count];
                    double hard = f.Material is { } hm && hm.E > 0 ? hm.Hardening / hm.E : 0;
                    double Clamp(double e, double k, double mp, ref double r, double now, ref double turned)
                    {
                        double cap = mp + hard * k * turned;   // [d5-4] hardened by the plastic turn it has taken
                        if (k <= 0 || Math.Abs(k * e) <= cap) return e;
                        double d = (Math.Abs(k * e) - cap) / (k * (1 + hard));
                        f.PlasticWork += (cap + 0.5 * hard * k * d) * d;   // [kalici-sekil-olcum] its moment, hardening over the turn
                        r += Math.Sign(e) * d;
                        turned += d;
                        moved = true;
                        return now - r;
                    }

                    double rx = rest.X, ry = rest.Y, rz = rest.Z;
                    double gx = f.Hardened[i].X, gy = f.Hardened[i].Y, gz = f.Hardened[i].Z;
                    if (f.Rod && shell == null && YieldsByFibres(f))
                    {
                        // [fem-plastik] a solid rod or a thick tube yields fibre by fibre
                        BendFibres(f, i, K, j.Swing1 - warm.Y, j.Swing2 - warm.Z, ref e1, ref e2, ref ry, ref rz, ref gy, ref gz, ref moved);
                        double cube = Math.Pow(f.RodOuter, 3) - Math.Pow(f.RodInner, 3);
                        tp = 2 * Math.PI * f.Yield / Math.Sqrt(3) * cube / 3;
                        eT = Clamp(eT, K.X, tp, ref rx, j.Twist - warm.X, ref gx);
                    }
                    else if (f.Rod)
                    {
                        // [flex-rod] a round section's plastic moment (ro³ − ri³)·4σy/3 against the bending's resultant, its
                        // plastic torque (ro³ − ri³)·2π·τy/3 (τy = σy/√3)
                        double cube = Math.Pow(f.RodOuter, 3) - Math.Pow(f.RodInner, 3);
                        mpA = mpB = 4 * f.Yield * cube / 3;
                        tp = 2 * Math.PI * f.Yield / Math.Sqrt(3) * cube / 3;
                        double cap = mpA;
                        string? limit = null;
                        if (shell is { } sh)
                        {
                            // [shell] Brazier: bent at κ the section flattens by ζ = (1−ν²)·κ²·r⁴/t² and the tube bends with
                            // E·I·(1 − 3ζ/2); past the peak (ζ = 2/9) it collapses: the joint kinks at the peak's curvature
                            double bend = Math.Sqrt(e1 * e1 + e2 * e2), kappa = bend / f.Piece;
                            double zeta = (1 - sh.Nu * sh.Nu) * kappa * kappa * Math.Pow(sh.R, 4) / (sh.T * sh.T);
                            double next = f.Kinked![i] ? 2.0 / 3 : Math.Max(2.0 / 3, 1 - 1.5 * zeta);
                            if (!f.Kinked[i] && zeta >= 2.0 / 9)
                            {
                                double peak = Math.Sqrt(2.0 / (9 * (1 - sh.Nu * sh.Nu))) * sh.T / (sh.R * sh.R) * f.Piece;   // the peak's bend
                                double keep = peak / bend;
                                e1 *= keep;
                                e2 *= keep;
                                ry = j.Swing1 - warm.Y - e1;
                                rz = j.Swing2 - warm.Z - e2;
                                moved = true;
                                f.Kinked[i] = true;
                                limit = "brazier";
                                zeta = 2.0 / 9;
                            }

                            worstOval = Math.Max(worstOval, zeta);
                            if (Math.Abs(next - f.Oval![i]) > 0.002)
                            {
                                f.Oval[i] = next;
                                SetSprings(f, i);
                            }

                            s = f.Oval[i];
                            K = new Vec3(f.K.X * f.Softening, f.K.Y * f.Softening * s, f.K.Z * f.Softening * s);
                            if (sh.Local < cap)
                            {
                                cap = sh.Local;   // the compressed wall buckles before the section yields
                                limit ??= "local?";
                            }

                            if (f.Kinked[i]) cap = Math.Min(cap, Math.Min(sh.Local, sh.Brazier));   // a kinked section carries no more than it did (its fall after is not modelled)
                        }

                        // [d5-4] a section that yields hardens as it turns; one whose wall buckled or that kinked does not
                        bool hardens = limit == null && !(f.Kinked?[i] ?? false);
                        double kb = Math.Max(K.Y, K.Z);
                        if (hardens) cap += hard * kb * gy;
                        double m = Math.Sqrt(K.Y * e1 * K.Y * e1 + K.Z * e2 * K.Z * e2);
                        if (m > cap && m > 0)
                        {
                            double keep = hardens ? 1 - (m - cap) / (m * (1 + hard)) : cap / m;
                            if (kb > 0) f.PlasticWork += cap * (m - cap) / (kb * (hardens ? 1 + hard : 1));   // [kalici-sekil-olcum]
                            if (hardens && kb > 0) gy += (m - cap) / (kb * (1 + hard));
                            e1 *= keep;
                            e2 *= keep;
                            ry = j.Swing1 - warm.Y - e1;
                            rz = j.Swing2 - warm.Z - e2;
                            moved = true;
                            if (limit == "local?")
                            {
                                limit = "local";
                                if (f.Kinked != null) f.Kinked[i] = true;
                            }
                        }

                        if (limit is "brazier" or "local" && !f.Buckled && shell is { } b)
                        {
                            f.Buckled = true;
                            double at0 = (i + 0.5) * f.Piece;
                            double sigmaTube = cap * f.RodOuter / (Math.PI * (Math.Pow(f.RodOuter, 4) - Math.Pow(f.RodInner, 4)) / 4);
                            bool isLocal = limit == "local";
                            Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Yielded, isLocal ? EventCodes.TubeBuckled : EventCodes.TubeCollapsed, isLocal
                                ? $"{it.Object.Name}: ince cidarlı borunun basılan duvarı yerel burkuldu: σ {sigmaTube / 1e6:0} MPa, burkulma gerilmesi {b.SigmaCr / 1e6:0} MPa (r/t {b.R / b.T:0}), kökten {at0 * 1000:0} mm; kesit büküldü"
                                : $"{it.Object.Name}: boru ovalleşip çöktü (Brazier sınırı {b.Brazier:0.0} N·m, kesit %22 yassıldı), kökten {at0 * 1000:0} mm; kesit büküldü",
                                isLocal
                                ? Invariant($"{it.Object.Name}: the thin-walled tube's compressed wall buckled locally: σ {sigmaTube / 1e6:0} MPa, buckling stress {b.SigmaCr / 1e6:0} MPa (r/t {b.R / b.T:0}), {at0 * 1000:0} mm from the root; the section kinked")
                                : Invariant($"{it.Object.Name}: the tube ovalised and collapsed (Brazier limit {b.Brazier:0.0} N·m, section 22 % flattened), {at0 * 1000:0} mm from the root; the section kinked"),
                                cap, true));
                        }

                        eT = Clamp(eT, K.X, tp, ref rx, j.Twist - warm.X, ref gx);
                    }
                    else
                    {
                        eT = Clamp(eT, K.X, tp, ref rx, j.Twist - warm.X, ref gx);
                        if (YieldsByFibres(f)) BendFibres(f, i, K, j.Swing1 - warm.Y, j.Swing2 - warm.Z, ref e1, ref e2, ref ry, ref rz, ref gy, ref gz, ref moved);   // [fem-plastik]
                        else
                        {
                            if (!f.LockA) e1 = Clamp(e1, K.Y, mpA, ref ry, j.Swing1 - warm.Y, ref gy);
                            if (!f.LockB) e2 = Clamp(e2, K.Z, mpB, ref rz, j.Swing2 - warm.Z, ref gz);
                        }
                    }
                    if (moved)
                    {
                        f.Rest[i] = new Vec3(rx, ry, rz);
                        SetTarget(f, i);
                        f.Plastic = true;
                    }

                    f.Hardened[i] = new Vec3(gx, gy, gz);
                    if (!j.Broken && (gy > 0 || gz > 0) && f.Material is { } fm)
                    {
                        // [d2-12] its outer fibre's strain: the section's curvature (its turn over the piece) times its half depth
                        double b1 = j.Swing1 - warm.Y, b2 = j.Swing2 - warm.Z;
                        double outer = f.Rod ? Math.Sqrt(b1 * b1 + b2 * b2) * f.RodOuter / f.Piece
                            : (Math.Abs(b1) * f.SideB + Math.Abs(b2) * f.SideA) / (2 * f.Piece);
                        if (outer >= fm.Elongation)
                        {
                            j.Broken = true;   // the pieces come apart there
                            double at1 = (i + 0.5) * f.Piece, deg = Math.Sqrt(b1 * b1 + b2 * b2) * 180 / Math.PI;
                            Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.JointBroken, EventCodes.FlexSnapped,
                                $"{it.Object.Name}: kökten {at1 * 1000:0} mm'de kırıldı: dış lifi %{outer * 100:0} uzadı ({fm.Name} %{fm.Elongation * 100:0} uzayınca kopar), {deg:0}° büküldü",
                                Invariant($"{it.Object.Name}: snapped {at1 * 1000:0} mm from the root: its outer fibre stretched {outer * 100:0} % ({fm.Name} breaks at {fm.Elongation * 100:0} %), bent {deg:0}°"),
                                outer, true));
                        }
                    }

                    double at = (i + 0.5) * f.Piece;
                    double ma = K.Y * e1, mb = K.Z * e2;
                    if (f.LockA || f.LockB)
                    {
                        // a rigid axis carries its moment as the joint's reaction, in the piece's (the beam's) frame
                        var react = j.ParentBody != null ? j.ParentBody.Orientation.Conjugate.Rotate(j.ReactionTorque) : j.ReactionTorque;
                        double Of(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
                        if (f.LockA) ma = Of(react, (it.FlexAxis + 1) % 3);
                        if (f.LockB) mb = Of(react, (it.FlexAxis + 2) % 3);
                    }

                    Section(ma, mb, K.X * eT, at, i);
                    double partsAt = at, most = parting;
                    var plane = opened;
                    if (i == 0 && f.RootStatic)
                    {
                        // the clamp: the first joint's moment plus its shear's arm from the clamped end, in the root's frame
                        var arm = j.WorldAnchor - (root.Position + rootTurn.Rotate(Along(it.FlexAxis, -it.FlexLengths[0] / 2)));
                        var wall = rootTurn.Conjugate.Rotate(j.ReactionTorque + arm.Cross(j.ReactionForce));
                        double Comp(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
                        Section(Comp(wall, (it.FlexAxis + 1) % 3), Comp(wall, (it.FlexAxis + 2) % 3), Comp(wall, it.FlexAxis), 0, -1);
                        if (parting > most) (most, partsAt, plane) = (parting, 0, opened);
                    }

                    if (most >= 1) PartWeak(it, f, j, most, partsAt, plane);   // [katman-esnek]
                }

                // the tip against where a rigid body would hold it, and the set the hinges keep
                double toTip = f.Length / 2 - f.Centre0;
                var rigidTip = root.Position + rootTurn.Rotate(f.RestTip ?? Along(it.FlexAxis, toTip));
                var tip = FlexTip(it.Object.Id) ?? rigidTip;
                double residual = 0;
                if (f.Plastic)
                {
                    // each hinge's set turns the rest of the beam by its rest angles: the tip moves by angle × distance
                    for (int i = 0; i < f.Rest.Length; i++)
                    {
                        double arm = f.Length - (i + 0.5) * f.Piece;
                        residual += Math.Sqrt(f.Rest[i].Y * f.Rest[i].Y + f.Rest[i].Z * f.Rest[i].Z) * arm;
                    }
                }

                f.WorstOval = worstOval;
                var (wa, wb) = SectionModuli(f);
                f.Last = new FlexReading((tip - rigidTip).Length, bestM, bestSigma, bestTau, Math.Max(0, best), f.Yield, where, f.Plastic, residual, worstOval, f.Buckled,
                    f.ThermalStress, f.ThermalBuckled, (Vec3[])f.Moments!.Clone(), f.RootMoments, wa, wb, (double[])f.MomentsAt!.Clone(),
                    split, f.Weak?.Layers == true);
                if (!f.Yielded && best >= f.Yield && f.Yield > 0)
                {
                    f.Yielded = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Yielded, EventCodes.FlexYielded,
                        $"{it.Object.Name}: akma sınırı aşıldı, σeş {best / 1e6:0} MPa (akma {f.Yield / 1e6:0} MPa), kökten {where * 1000:0} mm; plastik momente varan kesit kalıcı eğilir",
                        Invariant($"{it.Object.Name}: past its yield, σeq {best / 1e6:0} MPa (yield {f.Yield / 1e6:0} MPa), {where * 1000:0} mm from the root; the section reaching its plastic moment stays bent"),
                        best, true));
                }
            }
        }

        /// <summary>
        /// [katman-esnek] A section bears no more between its layers or along its grain. Where the plane runs across the body it comes apart there, at once: such a
        /// parting does not stretch first. Where it runs along the body it is said once; the two halves go on side by side.
        /// </summary>
        private void PartWeak(Item it, FlexInfo f, SceneJoint joint, double share, double at, Vec3 plane)
        {
            bool layers = f.Weak!.Layers, across = Math.Abs(plane.X) > 0.5;
            if (!across && f.SplitTold) return;
            if (across) joint.Broken = true;
            else f.SplitTold = true;
            string tr = across ? layers ? "katmanlarının arasından ayrıldı" : "lifi boyunca yarılıp koptu" : layers ? "katmanlarının arası açıldı" : "lifi boyunca yarıldı";
            string en = across ? layers ? "came apart between its layers" : "split along its grain and came apart" : layers ? "its layers parted" : "split along its grain";
            Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, across ? PhysicsEventKind.JointBroken : PhysicsEventKind.Yielded, EventCodes.FlexSplit,
                $"{it.Object.Name}: kökten {at * 1000:0} mm'de {tr}: taşıdığının {share:0.00} katı",
                Invariant($"{it.Object.Name}: {en} {at * 1000:0} mm from the root: {share:0.00} times what it bears"),
                share, true));
        }
    }
}
