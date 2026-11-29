using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[flex] What a flexible body is going through now, as a strain gauge, a dial gauge and a calculation would say.</summary>
    public readonly struct FlexReading
    {
        public FlexReading(double tip, double moment, double bending, double shear, double equivalent, double yield, double where, bool plastic, double residual)
        {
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

        public double SafetyFactor => EquivalentStress > 0 ? Yield / EquivalentStress : double.PositiveInfinity;

        /// <summary>A section has yielded through (a plastic hinge): the body stays bent when the load goes.</summary>
        public bool Plastic { get; }

        /// <summary>The tip's set the hinges keep: where it would rest with no load at all (m).</summary>
        public double ResidualTip { get; }
    }

    /// <summary>
    /// [flex] Stresses and yield of a flexible body. Each joint's bending moment is its springs' (k·θ about each cross-section
    /// axis, G·J/ℓ·θ in torsion), and a static body's clamp section takes the first joint's moment plus its shear times the
    /// half piece. Bending stress is σ = M·c/I in each direction (added at the corner), torsion's τ = T·(3w + 1.8t)/(w²t²)
    /// (Roark, a rectangle w ≥ t), and von Mises' √(σ² + 3τ²) is weighed against the material's yield. A joint whose moment
    /// reaches the section's plastic moment (σy·w·t²/4 across, σy/√3·t²(3w − t)/6 in torsion) yields: its rest angle moves so
    /// the moment stays there (an elastic, perfectly plastic hinge), and the body keeps that set when the load goes, as a
    /// steel ruler bent too far does. First yield is an event.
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
            public double Centre0;               // the root piece's centre along the beam, from the beam's centre (m)
            public bool Rod;                     // [flex-rod] a round section: a solid rod or a tube
            public double RodOuter, RodInner;    // its radii (m)
            public bool RootStatic, Yielded, Plastic;
            public FlexReading Last;

            // [shared] its material at its temperature: E and the yield stress follow StructuralMaterial's curves (a warm PLA
            // arm sags, past its glass transition it droops), from the build's values at 25 °C
            public StructuralMaterial? Material;
            public double Yield0, PlateD0, Softening = 1;
            public List<(SceneJoint Joint, Vec3? K, Vec3? C)>? Springs;

            /// <summary>[flex-plate] A plate's lattice (null for a beam), its D and ν, and its sides' joints (direction 0 u, 1 v; the width each carries; the piece it ends at).</summary>
            public FlexPlate? Plate;
            public double PlateD, PlateNu;
            public readonly List<(SceneJoint Joint, int Dir, double Width, int I, int J)> PlateJoints = new List<(SceneJoint, int, double, int, int)>();
        }

        private static FlexInfo NewFlexInfo(WorldObject o, Vec3 size, Vec3 k, double length, double piece, double centre0, double sideA, double sideB)
        {
            var mat = StructuralMaterial.For(MaterialOf(o));
            return new FlexInfo
            {
                K = k, SideA = sideA, SideB = sideB, Yield = mat.Yield, Length = length, Piece = piece, Centre0 = centre0,
                RootStatic = o.IsStatic, Material = mat, Yield0 = mat.Yield
            };
        }

        /// <summary>[flex] The flexible body's stresses, deflection and yield now; null for any other object.</summary>
        public FlexReading? FlexStateOf(string objectId) =>
            _items.TryGetValue(objectId, out var it) && it.FlexInfo != null ? it.FlexInfo.Last : null;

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
            if (f.Springs == null)
            {
                var solids = new HashSet<SceneBody>(it.Flex!);
                f.Springs = _flexJoints.Where(j => solids.Contains(j.A) || (j.B != null && solids.Contains(j.B)))
                    .Select(j => (j, j.AngularDriveStiffnessAxes, j.AngularDriveDampingAxes)).ToList();
                f.PlateD0 = f.PlateD;
            }

            f.Softening = k;
            double c = Math.Sqrt(Math.Max(0, k));
            foreach (var (joint, stiffness, damping) in f.Springs)
            {
                if (stiffness is { } s) joint.AngularDriveStiffnessAxes = s * Math.Max(1e-6, k);
                if (damping is { } d) joint.AngularDriveDampingAxes = d * c;
            }

            f.Yield = f.Yield0 * f.Material.YieldFactor(tempC);
            if (f.Plate != null) f.PlateD = f.PlateD0 * k;
            Scene.Wake(it.Body);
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
                    StepFlexPlate(it, f);   // [flex-plate]
                    continue;
                }
                var root = it.Flex[0];
                var rootTurn = root.Orientation;
                double best = -1, bestM = 0, bestSigma = 0, bestTau = 0, where = 0;

                void Section(double ma, double mb, double t, double at)
                {
                    var (sigma, tau, eq) = SectionStress(f, ma, mb, t);
                    if (eq <= best) return;
                    best = eq;
                    bestM = Math.Sqrt(ma * ma + mb * mb);
                    bestSigma = sigma;
                    bestTau = tau;
                    where = at;
                }

                for (int i = 0; i < f.Joints.Count; i++)
                {
                    var j = f.Joints[i];
                    // the joint's elastic turn from its rest, and the hinge that yields (Plasticity)
                    var rest = f.Rest[i];
                    double eT = j.Twist - rest.X, e1 = j.Swing1 - rest.Y, e2 = j.Swing2 - rest.Z;
                    double mpA = f.Yield * f.SideA * f.SideB * f.SideB / 4, mpB = f.Yield * f.SideB * f.SideA * f.SideA / 4;
                    double w = Math.Max(f.SideA, f.SideB), th = Math.Min(f.SideA, f.SideB);
                    double tp = f.Yield / Math.Sqrt(3) * th * th * (3 * w - th) / 6;
                    bool moved = false;
                    double Clamp(double e, double k, double mp, ref double r, double now)
                    {
                        if (k <= 0 || Math.Abs(k * e) <= mp) return e;
                        r = now - Math.Sign(e) * mp / k;
                        moved = true;
                        return now - r;
                    }

                    double rx = rest.X, ry = rest.Y, rz = rest.Z;
                    if (f.Rod)
                    {
                        // [flex-rod] a round section's plastic moment (ro³ − ri³)·4σy/3 against the bending's resultant, its
                        // plastic torque (ro³ − ri³)·2π·τy/3 (τy = σy/√3)
                        double cube = Math.Pow(f.RodOuter, 3) - Math.Pow(f.RodInner, 3);
                        mpA = mpB = 4 * f.Yield * cube / 3;
                        tp = 2 * Math.PI * f.Yield / Math.Sqrt(3) * cube / 3;
                        double m = Math.Sqrt(f.K.Y * e1 * f.K.Y * e1 + f.K.Z * e2 * f.K.Z * e2);
                        if (m > mpA && m > 0)
                        {
                            double keep = mpA / m;
                            e1 *= keep;
                            e2 *= keep;
                            ry = j.Swing1 - e1;
                            rz = j.Swing2 - e2;
                            moved = true;
                        }

                        eT = Clamp(eT, f.K.X, tp, ref rx, j.Twist);
                    }
                    else
                    {
                        eT = Clamp(eT, f.K.X, tp, ref rx, j.Twist);
                        e1 = Clamp(e1, f.K.Y, mpA, ref ry, j.Swing1);
                        e2 = Clamp(e2, f.K.Z, mpB, ref rz, j.Swing2);
                    }
                    if (moved)
                    {
                        f.Rest[i] = new Vec3(rx, ry, rz);
                        j.TargetRotation = SceneJoint.FromSwingTwist(rx, ry, rz);
                        f.Plastic = true;
                    }

                    double at = (i + 0.5) * f.Piece;
                    Section(f.K.Y * e1, f.K.Z * e2, f.K.X * eT, at);
                    if (i == 0 && f.RootStatic)
                    {
                        // the clamp: the first joint's moment plus its shear's arm from the clamped end, in the root's frame
                        var arm = j.WorldAnchor - (root.Position + rootTurn.Rotate(Along(it.FlexAxis, -it.FlexLengths[0] / 2)));
                        var wall = rootTurn.Conjugate.Rotate(j.ReactionTorque + arm.Cross(j.ReactionForce));
                        double Comp(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
                        Section(Comp(wall, (it.FlexAxis + 1) % 3), Comp(wall, (it.FlexAxis + 2) % 3), Comp(wall, it.FlexAxis), 0);
                    }
                }

                // the tip against where a rigid body would hold it, and the set the hinges keep
                double toTip = f.Length / 2 - f.Centre0;
                var rigidTip = root.Position + rootTurn.Rotate(Along(it.FlexAxis, toTip));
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

                f.Last = new FlexReading((tip - rigidTip).Length, bestM, bestSigma, bestTau, Math.Max(0, best), f.Yield, where, f.Plastic, residual);
                if (!f.Yielded && best >= f.Yield && f.Yield > 0)
                {
                    f.Yielded = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Yielded,
                        $"{it.Object.Name}: akma sınırı aşıldı, σeş {best / 1e6:0} MPa (akma {f.Yield / 1e6:0} MPa), kökten {where * 1000:0} mm; plastik momente varan kesit kalıcı eğilir",
                        best, true));
                }
            }
        }
    }
}
