using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [d20-8] A wire, string or rope between two bodies (or a body and a point in the world) as the rigid solver sees it:
    /// past <see cref="Length"/> of path it pulls its ends back as a one-sided implicit spring of <see cref="Stiffness"/>,
    /// at most <see cref="MaxForce"/>; shorter, it is slack and gives the solver nothing (it ties no islands together and
    /// holds nothing up). The path runs straight from end to end, or, wrapped around parts, from each end to its guide
    /// (<see cref="GuideA"/>, <see cref="GuideB"/>: where it first and last bends around one, world) plus
    /// <see cref="GuideLength"/> between them, and each end is pulled towards its guide, as over a pulley. Not a joint: it
    /// is not in <see cref="PhysicsScene.Joints"/>, so nothing that walks the joints (heat paths, recordings, held plates)
    /// takes a wire for one.
    /// </summary>
    public sealed partial class SceneTether
    {
        public SceneTether(SceneBody? a, Vec3 localA, SceneBody? b, Vec3 localB)
        {
            A = a;
            LocalA = localA;
            B = b;
            LocalB = localB;
        }

        /// <summary>The body end A sits on; null = fixed in the world at <see cref="LocalA"/>.</summary>
        public SceneBody? A { get; internal set; }

        /// <summary>End A in A's frame (world when A is null).</summary>
        public Vec3 LocalA { get; set; }

        public SceneBody? B { get; internal set; }

        public Vec3 LocalB { get; set; }

        /// <summary>The path's length past which it pulls (m); 0 = nothing.</summary>
        public double Length { get; set; }

        /// <summary>Its stiffness past <see cref="Length"/> (N/m).</summary>
        public double Stiffness { get; set; }

        public double Damping { get; set; }

        /// <summary>The most it pulls (N): a wire flowing plastically holds its flow stress whatever it is stretched by.</summary>
        public double MaxForce { get; set; } = double.PositiveInfinity;

        /// <summary>Where the path from end A first bends around a part (world); null with <see cref="GuideB"/> = straight.</summary>
        public Vec3? GuideA { get; set; }

        public Vec3? GuideB { get; set; }

        /// <summary>The path's length between the guides (m).</summary>
        public double GuideLength { get; set; }

        public bool Enabled { get; set; } = true;

        /// <summary>The path's length as the last substep found it (m).</summary>
        public double Path { get; internal set; }

        /// <summary>The pull it carried, averaged over the last step (N).</summary>
        public double Tension { get; internal set; }

        /// <summary>Whether it was taut at the last substep (its path past <see cref="Length"/>).</summary>
        public bool Taut => Enabled && Length > 0 && Path > Length;

        /// <summary>
        /// [dr-ip-makara] The parts it wraps round on its way from A to B, in order (pulleys, drums, pegs): it pulls on each
        /// as a rope does, turns them by its friction on them and slips on them past the capstan's limit. Empty: straight, or
        /// through <see cref="GuideA"/> and <see cref="GuideB"/> as before.
        /// </summary>
        public List<TetherWrap> Wraps { get; } = new List<TetherWrap>();

        /// <summary>[dr-ip-makara] Its rows' impulses at the end of the last substep (length, then each wrap's no slip, 0 where it has none).</summary>
        internal double[] RopeImpulse = Array.Empty<double>();

        /// <summary>[dr-ip-makara] Wrapped, its way at the last substep (world points: the ends, and each arc it lies on in eight, or sixteen past a turn).</summary>
        public List<Vec3> WayPoints { get; } = new List<Vec3>();

        /// <summary>[ip-darbe] Wrapped, its straight runs at the last substep, from end A on.</summary>
        internal RopeRun[] Runs = Array.Empty<RopeRun>();

        /// <summary>[ip-sarim] The wraps it lies on, between those runs.</summary>
        internal readonly List<int> On = new List<int>();

        public Vec3 WorldA => A != null ? A.ToWorld(LocalA) : LocalA;

        public Vec3 WorldB => B != null ? B.ToWorld(LocalB) : LocalB;

        internal double Impulse, StepImpulse;
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[d20-8] Wires and ropes between bodies (see <see cref="SceneTether"/>).</summary>
        public List<SceneTether> Tethers { get; } = new List<SceneTether>();

        /// <summary>A body's slot in the scene now, -1 for none (the world) and -2 for one no longer in it.</summary>
        private int TetherSlot(SceneBody? b)
        {
            if (b == null) return -1;
            int s = b.Slot;
            return s >= 0 && s < Bodies.Count && ReferenceEquals(Bodies[s], b) ? s : -2;
        }

        /// <summary>[d20-8] Whether neither end can move (both asleep or static): its rows wait, its pull stays as it was.</summary>
        private bool TetherAsleep(int a, int b)
        {
            return AtRest(a) && AtRest(b) && ((a >= 0 && !Bodies[a].IsStatic) || (b >= 0 && !Bodies[b].IsStatic));
        }

        private bool AtRest(int s) => s < 0 || Bodies[s].IsStatic || (s < _asleep.Length && _asleep[s]);

        /// <summary>[tel-halka] The same with the parts it runs round or through: a pulley can move between two ends that cannot.</summary>
        private bool TetherAsleep(SceneTether t, int a, int b)
        {
            if (t.Wraps.Count == 0) return (a >= 0 || b >= 0) && TetherAsleep(a, b);
            bool moves = (a >= 0 && !Bodies[a].IsStatic) || (b >= 0 && !Bodies[b].IsStatic);
            foreach (var w in t.Wraps)
            {
                int on = TetherSlot(w.Body);
                if (on == -2 || !AtRest(on)) return false;
                moves |= on >= 0 && !Bodies[on].IsStatic;
            }

            return moves && AtRest(a) && AtRest(b);
        }

        /// <summary>
        /// [d20-8] The taut tethers' rows: one each, along the path, one-sided (it only pulls), a soft spring of the tether's
        /// stiffness past its length (implicit, as the drives' springs) with its pull clamped to the tether's
        /// <see cref="SceneTether.MaxForce"/>.
        /// </summary>
        private void PrepareTethers(double h)
        {
            _ropeCount = 0;
            for (int k = 0; k < Tethers.Count; k++)
            {
                var t = Tethers[k];
                int a = TetherSlot(t.A), b = TetherSlot(t.B);
                if (t.Enabled && t.Length > 0 && a != -2 && b != -2 && t.Wraps.Count > 0)
                {
                    // [dr-ip-makara] wrapped round parts: rows of their own (Mechanics/PhysicsScene.Ropes.cs); both its ends may
                    // be fixed and a pulley it carries still move
                    t.Impulse = 0;
                    if (!PrepareRope(t, a, b, h) && !TetherAsleep(t, a, b)) t.RopeImpulse = Array.Empty<double>();   // ([kenarda-duran] what waits keeps its pull)
                    continue;
                }

                if (!t.Enabled || t.Length <= 0 || a == -2 || b == -2 || (a < 0 && b < 0))
                {
                    t.Impulse = 0;
                    continue;
                }

                bool staticA = a < 0 || Bodies[a].IsStatic, staticB = b < 0 || Bodies[b].IsStatic;
                if ((staticA && staticB) || TetherAsleep(a, b))
                {
                    if (staticA && staticB) t.Impulse = 0;
                    continue;
                }

                if (a >= 0 && b >= 0 && SameWeldGroup(a, b))
                {
                    t.Impulse = 0;   // [weld] inside one rigid body: its pull is internal
                    continue;
                }

                var pA = t.WorldA;
                var pB = t.WorldB;
                Vec3 nA, nB;
                double len;
                if (t.GuideA is Vec3 gA && t.GuideB is Vec3 gB)
                {
                    var da = pA - gA;
                    var db = pB - gB;
                    double la = da.Length, lb = db.Length;
                    nA = la > 1e-12 ? da / la : Vec3.Zero;
                    nB = lb > 1e-12 ? db / lb : Vec3.Zero;
                    len = la + Math.Max(0, t.GuideLength) + lb;
                }
                else
                {
                    var d = pB - pA;
                    len = d.Length;
                    nB = len > 1e-12 ? d / len : Vec3.Zero;
                    nA = -nB;
                }

                t.Path = len;
                double over = len - t.Length;
                double ks = Math.Max(0, t.Stiffness), kd = Math.Max(0, t.Damping), den = kd + h * ks;
                if (!(over > 0) || den <= 0 || (nA.LengthSquared == 0 && nB.LengthSquared == 0))
                {
                    t.Impulse = 0;
                    continue;
                }

                // The rows act on the solver bodies (a welded group's representative), with arms from their centres.
                int sa = a, sb = b;
                Vec3 rA = Vec3.Zero, rB = Vec3.Zero;
                if (a >= 0)
                {
                    sa = InWeldGroup(a) ? SolverIndex(a) : a;
                    rA = pA - (InWeldGroup(a) ? _state[sa].X : Bodies[a].Position);
                }

                if (b >= 0)
                {
                    sb = InWeldGroup(b) ? SolverIndex(b) : b;
                    rB = pB - (InWeldGroup(b) ? _state[sb].X : Bodies[b].Position);
                }

                // The row's child must be a body: with end B in the world, A is the child.
                int p = sa, c = sb;
                Vec3 lp = nA, ap = rA.Cross(nA), lc = nB, ac = rB.Cross(nB);
                if (c < 0)
                {
                    (p, c) = (sb, sa);
                    (lp, lc) = (lc, lp);
                    (ap, ac) = (ac, ap);
                }

                if (p < 0)
                {
                    lp = Vec3.Zero;
                    ap = Vec3.Zero;
                }

                double maxImp = double.IsPositiveInfinity(t.MaxForce) ? double.PositiveInfinity : Math.Max(0, t.MaxForce) * h;
                AddRow(new Row
                {
                    P = p, C = c, Joint = ~k, Slot = 0, LP = lp, AP = ap, LC = lc, AC = ac, Mass = RowMass(p, c, lp, ap, lc, ac),
                    Err = over, Lo = -maxImp, Hi = 0, Type = RowType.Spring, Gamma = 1 / (h * den), BiasCoef = ks / den
                });
            }
        }

        /// <summary>[d20-8] The impulse a row carried back to where it is kept: its joint's slot, or its tether.</summary>
        private void KeepRowImpulse(int i)
        {
            ref var r = ref _rows[i];
            if (IsHold(r)) HoldOf(r).Impulse = r.Acc;   // [yuk-cizelgesi]
            else if (r.Joint < 0) Tethers[~r.Joint].Impulse = r.Acc;
            else Joints[r.Joint].Impulse[r.Slot] = r.Acc;
        }

        /// <summary>[d20-8] The impulse a row starts its substep with (warm start).</summary>
        private double RowImpulse(in Row r) => IsHold(r) ? HoldOf(r).Impulse : r.Joint < 0 ? Tethers[~r.Joint].Impulse : Joints[r.Joint].Impulse[r.Slot];
    }
}
