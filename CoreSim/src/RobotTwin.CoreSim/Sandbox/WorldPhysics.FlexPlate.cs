using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [flex-plate] A thin flexible body that is wide as well as long (a sheet, a PCB, a panel) bends in both directions, as a
    /// Kirchhoff plate does: a lattice of rigid pieces, (N + 1) × (M + 1) by the midpoint rule (half pieces along the edges,
    /// quarter ones at the corners), its cells as near square as the sides allow. Neighbours along each side are joined at
    /// their shared edge's middle (bending about the in-plane axis, twisting about the side, the stiff in-plane turn); the
    /// two diagonals of every cell hold only a bending spring about their in-plane normal, which carries Poisson's coupling.
    /// With the plate's D = E·h³/(12(1 − ν²)) the springs are chosen so the lattice's energy is the plate's,
    /// D/2·[κu² + κv² + 2ν·κu·κv + 2(1 − ν)·κuv²]: each diagonal family kd = ν·D/(4c²s²) (c, s the diagonal's cosine and sine),
    /// the edges' bending D/2 − 2c⁴·kd (and D/2 − 2s⁴·kd), their twist D(1 − 3ν)/2 each (none past ν = 1/3, whose small excess
    /// of twisting stiffness the diagonals then carry). A narrow strip (fewer than three cells across) or a thick block stays a
    /// beam (WorldPhysics.Flex.cs), whose bending is E·I: a strip curls across freely, a wide plate cannot.
    /// A static plate is clamped along its −u edge (its longest side's start), the rest free.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>[flex-plate] A plate's lattice: the axes (u its longest side, v the middle one, n the thickness), the cells and every piece's place.</summary>
        public sealed class FlexPlate
        {
            public int AxisU, AxisV, AxisN, Nu, Nv;
            public double Lu, Lv, Thickness;

            /// <summary>
            /// [d20-1] The material's own thickness, which bends and carries the stress; <see cref="Thickness"/> is its pieces'
            /// collision boxes', never under a millimetre (an 80 g/m² sheet is 0.1 mm: it bent a thousand times too stiffly).
            /// </summary>
            public double Wall;
            public double CellU => Lu / Nu;
            public double CellV => Lv / Nv;
            public double[] CentresU = Array.Empty<double>(), LengthsU = Array.Empty<double>(), CentresV = Array.Empty<double>(), LengthsV = Array.Empty<double>();
            public int Count => (Nu + 1) * (Nv + 1);
            public int Index(int i, int j) => i * (Nv + 1) + j;
        }

        /// <summary>
        /// [flex-plate] Cells along a plate's longest side unless "flex.segments" says: 6. A plate's substep follows its lightest
        /// pieces' own swing, so its cost grows fast with the cells (a 200 × 200 × 2 mm steel plate: 6 cells about 2.3 ms of
        /// computing a simulated millisecond, 10 about 21); 6 keeps its first mode within 0.2 % of Leissa and its twist within 4 %.
        /// </summary>
        public const int PlateSegments = 6;

        /// <summary>[flex-plate] An object's lattice, as built (its own "flex.segments", else <see cref="PlateSegments"/>); null when it is a beam.</summary>
        public static FlexPlate? FlexPlateFor(WorldObject o, Vec3 size)
        {
            var p = FlexPlateLayout(size, o.Parameters.ContainsKey(FlexSegmentsKey) ? FlexSegments(o) : PlateSegments);
            if (p == null) return null;
            var drawn = FlexSize(o);
            double wall = p.AxisN == 0 ? drawn.X : p.AxisN == 1 ? drawn.Y : drawn.Z;
            if (wall > 0 && wall < p.Thickness) p.Wall = wall;   // [d20-1] thinner than its collision box
            return p;
        }

        /// <summary>[flex-plate] The lattice of a thin, wide body; null for a strip (fewer than three cells across) or a thick block (a beam then).</summary>
        public static FlexPlate? FlexPlateLayout(Vec3 size, int segments)
        {
            var dims = new[] { (Axis: 0, L: size.X), (Axis: 1, L: size.Y), (Axis: 2, L: size.Z) }.OrderByDescending(d => d.L).ToArray();
            double lu = dims[0].L, lv = dims[1].L, h = dims[2].L;
            double cell = lu / segments;
            int nv = (int)Math.Round(lv / cell);
            if (nv < 3 || h > 0.5 * Math.Min(cell, lv / nv)) return null;
            var p = new FlexPlate { AxisU = dims[0].Axis, AxisV = dims[1].Axis, AxisN = dims[2].Axis, Nu = segments, Nv = nv, Lu = lu, Lv = lv, Thickness = h, Wall = h };
            (p.CentresU, p.LengthsU) = MidpointPieces(lu, segments);
            (p.CentresV, p.LengthsV) = MidpointPieces(lv, nv);
            return p;
        }

        /// <summary>Pieces along a side by the midpoint rule: half pieces at the two ends, the rest one cell long; centres from the side's middle.</summary>
        private static (double[] Centres, double[] Lengths) MidpointPieces(double length, int n)
        {
            double l = length / n;
            var centres = new double[n + 1];
            var lengths = new double[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double from = i == 0 ? 0 : (i - 0.5) * l, to = i == n ? length : (i + 0.5) * l;
                centres[i] = -length / 2 + (from + to) / 2;
                lengths[i] = to - from;
            }

            return (centres, lengths);
        }

        private static Vec3 InPlane(FlexPlate p, double u, double v) => Along(p.AxisU, u) + Along(p.AxisV, v);

        private static Vec3 PieceSize(FlexPlate p, int i, int j) =>
            Along(p.AxisU, p.LengthsU[i]) + Along(p.AxisV, p.LengthsV[j]) + Along(p.AxisN, p.Thickness);

        /// <summary>[flex] Every piece's size in the object's frame, in the order of <see cref="FlexPieces"/> (for drawing it bent); null for a rigid body.</summary>
        public static List<Vec3>? FlexPieceSizes(WorldObject o)
        {
            if (IsHinged(o)) return HingePieceSizes(o);   // [canli-mentese] its pieces between its bands
            if (!IsFlexible(o)) return null;
            var size = FlexSize(o);
            int n = FlexSegments(o);
            if (FlexPlateFor(o, size) is { } plate)
            {
                var list = new List<Vec3>(plate.Count);
                for (int i = 0; i <= plate.Nu; i++)
                    for (int j = 0; j <= plate.Nv; j++) list.Add(PieceSize(plate, i, j));
                return list;
            }

            var (axis, _, lengths) = FlexLayout(size, n);
            return lengths.Select(l => WithLength(size, axis, l)).ToList();
        }

        /// <summary>
        /// [oto-incelik] The pieces' sizes of a body a recording keeps <paramref name="pieces"/> of: its own cut, or the finer one the run was solved on; null
        /// when no cut of it has so many.
        /// </summary>
        public static List<Vec3>? FlexPieceSizes(WorldObject o, int pieces)
        {
            var own = FlexPieceSizes(o);
            if (own == null || own.Count == pieces) return own;
            if (IsHinged(o)) return null;
            var size = FlexSize(o);
            bool plate = FlexPlateFor(o, size) != null;
            for (int n = 2; n <= 40; n++)
            {
                var p = FlexPlateLayout(size, n);
                if ((p != null) != plate || (p?.Count ?? n + 1) != pieces) continue;
                var copy = o.Clone();
                copy.Parameters[FlexSegmentsKey] = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return FlexPieceSizes(copy);
            }

            return null;
        }

        /// <summary>[flex-plate] The first piece (the object's own body, the −u, −v corner); the rest follow in <see cref="AddFlexPlate"/>.</summary>
        private static SceneBody FlexPlateRoot(WorldObject o, Vec3 centre, double mass, string material, Item it, FlexPlate p)
        {
            it.Centre = centre + InPlane(p, p.CentresU[0], p.CentresV[0]);
            return SceneBody.Box(o.Id, PieceSize(p, 0, 0), mass * p.LengthsU[0] * p.LengthsV[0] / (p.Lu * p.Lv), default, material);
        }

        private void AddFlexPlate(Item it, double mass, string material, FlexPlate p)
        {
            var o = it.Object;
            var whole = new Vec3(o.SizeX, o.SizeY, o.SizeZ);
            var mat = FlexStuff(o, whole, p.AxisU);   // [lif-esnekligi] fibres: as stiff as they are along u
            double e = mat.E, nu = Math.Max(0, Math.Min(0.49, mat.Nu)), h = p.Wall, cu = p.CellU, cv = p.CellV;
            double d = e * h * h * h / (12 * (1 - nu * nu)), v = 1, c = nu, t = 1 - nu, eV = e, g = e / (2 * (1 + nu));
            if (GrainOf(o, whole) is { } run && FibreStiffness.Of(MaterialOf(o).Structure(), new Vec3(run.Dot(Along(p.AxisU, 1)), run.Dot(Along(p.AxisV, 1)), run.Dot(Along(p.AxisN, 1)))) is { } fibres)
            {
                var (quu, qvv, quv, shear) = fibres.InPlane();
                double solid = SolidShare(o, o.Material ?? string.Empty), i = solid * h * h * h / 12;
                (d, v, c, t) = (quu * i, qvv / quu, quv / quu, 2 * shear / quu);
                (eV, g) = (FlexStuff(o, whole, p.AxisV).E, shear * solid);
            }

            double c2 = cu * cu / (cu * cu + cv * cv), s2 = 1 - c2;
            double kd = c * d / (4 * c2 * s2);                      // each diagonal family's energy coefficient
            double kU = Math.Max(0, d / 2 - 2 * c2 * c2 * kd), kV = Math.Max(0, v * d / 2 - 2 * s2 * s2 * kd);
            double tw = Math.Max(0, d * (t - 2 * c) / 2);           // each side's twist
            double zeta = Within(o, FlexDampingKey, MaterialOf(o).LossFactor / 2);   // [d2-9] its material's
            double rhoH = mass / (p.Lu * p.Lv);
            // stiffness-proportional damping tuned at the cantilever plate's first mode (λ² ≈ 3.5 on the long side)
            double w1 = 3.5 / (p.Lu * p.Lu) * Math.Sqrt(d / Math.Max(1e-12, rhoH));
            Vec3 Damp(Vec3 k) => new Vec3(2 * zeta * k.X / w1, 2 * zeta * k.Y / w1, 2 * zeta * k.Z / w1);

            var q = o.Pose.Orientation;
            var root = it.Body;
            // [shell] a curved panel: its cells along an arc of "flex.radius" along u from its root edge, toward its face; the
            // sides' rest turns hold the curve
            double radius = ClampRadius(FlexRadius(o), p.Lu);
            Vec3 alongU = Along(p.AxisU, 1), face = Along(p.AxisN, 1);
            (Vec3 At, Quat Turn) Surface(double u, double v)
            {
                var (offset, turn) = Arc(alongU, face, u - p.CentresU[0], radius);
                return (it.Centre + offset + Along(p.AxisV, v - p.CentresV[0]), turn);
            }

            var pieces = new SceneBody[p.Count];
            var lengths = new double[p.Count];
            pieces[0] = root;
            for (int i = 0; i <= p.Nu; i++)
            {
                for (int j = 0; j <= p.Nv; j++)
                {
                    int k = p.Index(i, j);
                    lengths[k] = p.LengthsU[i];
                    if (k == 0) continue;
                    var piece = SceneBody.Box(o.Id + ":esnek" + k, PieceSize(p, i, j), Math.Max(1e-6, mass * p.LengthsU[i] * p.LengthsV[j] / (p.Lu * p.Lv)), default, material);
                    var (at, turn) = Surface(p.CentresU[i], p.CentresV[j]);
                    piece.Orientation = q * turn;
                    piece.Position = o.Pose.Position + q.Rotate(at);
                    piece.IsStatic = o.IsStatic && i == 0;   // a static plate held along its −u edge
                    piece.Tag = o;
                    piece.LinearDamping = root.LinearDamping;
                    piece.AngularDamping = root.AngularDamping;
                    Scene.AddBody(piece);
                    pieces[k] = piece;
                }
            }

            // its pieces never meet one another (a thin plate bends, it does not fold onto itself): no contact between any two
            int own = ++_flexBodies;
            for (int i = 0; i <= p.Nu; i++)
                for (int j = 0; j <= p.Nv; j++)
                {
                    var piece = pieces[p.Index(i, j)];
                    piece.PieceOf = own;
                    if (i > 0) piece.JoinSide(p.AxisU, false);   // [esnek-dikis]
                    if (i == 1 && o.IsStatic) piece.HoldSide(p.AxisU, false, p.LengthsU[1], p.Thickness);
                    if (i < p.Nu) piece.JoinSide(p.AxisU, true);
                    if (j > 0) piece.JoinSide(p.AxisV, false);
                    if (j < p.Nv) piece.JoinSide(p.AxisV, true);
                }

            it.Flex = pieces.ToList();
            foreach (var piece in pieces) (piece.BendImpedance, piece.FaceAxis) = (8 * Math.Sqrt(d * Math.Sqrt(v) * rhoH), p.AxisN);   // [darbe-levha]
            it.FlexLengths = lengths;
            it.FlexAxis = p.AxisU;
            var info = new FlexInfo { Plate = p, Yield = mat.Yield, Length = p.Lu, Piece = cu, RootStatic = o.IsStatic, PlateD = d, PlateV = v, PlateC = c, PlateT = t, Material = mat, Yield0 = mat.Yield, Ultimate0 = mat.Ultimate };
            // [katman-esnek] its planes in its cells' own axes; layers that lie in it are not opened by its bending
            if (GrainOf(o, whole) is { } way && WeakPlanes.Of(mat, new Vec3(way.Dot(Along(p.AxisU, 1)), way.Dot(Along(p.AxisV, 1)), way.Dot(Along(p.AxisN, 1)))) is { } weak && !(weak.Layers && Math.Abs(weak.Axis.Z) > 0.9999)) info.Weak = weak;
            it.FlexInfo = info;
            var V = q.Rotate(Along(p.AxisV, 1));   // the arc turns about it: the same everywhere
            Vec3 UAt(Quat turn) => q.Rotate(turn.Rotate(alongU));   // u's direction where the panel has turned so
            double maxOmega = 0;
            int flexBody = own;   // [esnek-birlikte]

            // [esnek-birlikte] each side also stretches and shears as the sheet between its two pieces does: across the gap E·h, in
            // the plane 2·G·h (the sides of u and of v share a shear, each turned half of it), through the thickness 5/6·G·h
            Vec3 Stretch(double e, double w, double gap) => new Vec3(e, 2 * g, g * 5 / 6) * (h * w / gap);

            SceneJoint Join(SceneBody a, SceneBody b, Vec3 anchorLocal, Vec3 axis, Vec3 secondary, Vec3 k, bool point, string name)
            {
                var joint = Scene.AddJoint(JointKind.Configurable, a, b, o.Pose.Position + q.Rotate(anchorLocal), axis, name);
                joint.SetSecondaryAxis(secondary);
                var motion = point ? AxisMotion.Locked : AxisMotion.Free;
                joint.MotionX = joint.MotionY = joint.MotionZ = motion;
                joint.AngularMotionX = joint.AngularMotionY = joint.AngularMotionZ = AxisMotion.Free;
                joint.AngularDriveStiffnessAxes = k;
                joint.AngularDriveDampingAxes = Damp(k);
                joint.HardPoint = point;   // an edge's middle stays shared: the material bends at the springs, it does not open
                _flexJoints.Add(joint);
                joint.FlexBody = flexBody;
                return joint;
            }

            // the sides: along u (bending about v, twist about u) and along v (bending about u, twist about v)
            for (int i = 0; i <= p.Nu; i++)
            {
                for (int j = 0; j <= p.Nv; j++)
                {
                    if (i > 0)
                    {
                        double w = p.LengthsV[j];
                        var k = new Vec3(2 * tw * w / cu, 2 * kU * w / cu, e * h * w * w * w / 12 / cu);
                        var (at, bend) = Surface(-p.Lu / 2 + (i - 0.5) * cu, p.CentresV[j]);
                        var joint = Join(pieces[p.Index(i - 1, j)], pieces[p.Index(i, j)], at, UAt(bend), V, k, true, o.Id + ":esnek-u" + i + "-" + j);
                        joint.PointStiffness = Stretch(e, w, cu);
                        info.PlateJoints.Add((joint, 0, w, i, j));
                    }

                    if (j > 0)
                    {
                        double w = p.LengthsU[i];
                        var k = new Vec3(2 * tw * w / cv, 2 * kV * w / cv, eV * h * w * w * w / 12 / cv);
                        var (at, bend) = Surface(p.CentresU[i], -p.Lv / 2 + (j - 0.5) * cv);
                        var joint = Join(pieces[p.Index(i, j - 1)], pieces[p.Index(i, j)], at, V, UAt(bend), k, true, o.Id + ":esnek-v" + i + "-" + j);
                        joint.PointStiffness = Stretch(eV, w, cv);
                        info.PlateJoints.Add((joint, 1, w, i, j));
                    }
                }
            }

            // the cells' two diagonals: bending about each one's in-plane normal (Poisson's coupling), no point held
            double sd2 = cu * cu + cv * cv, kDiag = 2 * kd * cu * cv / sd2;
            for (int i = 1; i <= p.Nu; i++)
            {
                for (int j = 1; j <= p.Nv; j++)
                {
                    var (corner, bend) = Surface(-p.Lu / 2 + (i - 0.5) * cu, -p.Lv / 2 + (j - 0.5) * cv);
                    var U = UAt(bend);
                    var d1 = (U * cu + V * cv).Normalized();
                    var d2 = (U * cu - V * cv).Normalized();
                    info.PlateDiagonals.Add((Join(pieces[p.Index(i - 1, j - 1)], pieces[p.Index(i, j)], corner, d1, (V * cu - U * cv).Normalized(), new Vec3(0, kDiag, 0), false, o.Id + ":esnek-d" + i + "-" + j), i, j));
                    info.PlateDiagonals.Add((Join(pieces[p.Index(i - 1, j)], pieces[p.Index(i, j - 1)], corner, d2, (V * cu + U * cv).Normalized(), new Vec3(0, kDiag, 0), false, o.Id + ":esnek-e" + i + "-" + j), i, j));
                }
            }

            // The substep resolves the lightest pieces' own swing: a corner's quarter piece, held by half-width sides and one
            // diagonal, against its own inertia (ω = 2·√(Σk/I) within ω·h ≤ 6, as for a beam's pieces). [shared] A piece turns
            // about u against the v sides' bending and the u sides' twist, about v the other way round: the twist was left out,
            // and a plate longer than wide (10 × 5 cells, 14 × 3) swung a hundred millimetres under its own weight.
            foreach (var (i, j) in new[] { (p.Nu, p.Nv), (p.Nu / 2, p.Nv / 2), (p.Nu, p.Nv / 2), (p.Nu / 2, p.Nv), (0, p.Nv / 2) })
            {
                double m = mass * p.LengthsU[i] * p.LengthsV[j] / (p.Lu * p.Lv);
                double lu = p.LengthsU[i], lv = p.LengthsV[j];
                double iU = m * (lv * lv + h * h) / 12, iV = m * (lu * lu + h * h) / 12;
                double kAboutV = 2 * 2 * kU * lv / cu + 2 * 2 * tw * lu / cv + 2 * kDiag, kAboutU = 2 * 2 * kV * lu / cv + 2 * 2 * tw * lv / cu + 2 * kDiag;
                maxOmega = Math.Max(maxOmega, 2 * Math.Sqrt(Math.Max(kAboutV / iV, kAboutU / iU)));
            }

            // [shared] coarse alone, fine when it touches something; cells thick for their size (h over a tenth of a cell: a
            // 10 mm PLA strip 150 mm wide cut in 14 × 3) need the fine one alone too: at the coarse one it swung ±115 mm for the
            // 19 mm it sags
            bool together = Scene.FlexBlockFits(p.Count, p.Nv + 2);
            NoteFlexOmega(it, maxOmega, 1e-5, h > 0.1 * Math.Min(cu, cv), together ? 13.47 / (p.Lu * p.Lu) * Math.Sqrt(d / Math.Max(1e-12, rhoH)) : 0);
            var tipPiece = pieces[p.Index(p.Nu, p.Nv / 2)];   // [shell] where its free edge's middle rests, in its root's frame
            info.RestTip = root.Orientation.Conjugate.Rotate(tipPiece.Position + tipPiece.Orientation.Rotate(Along(p.AxisU, p.LengthsU[p.Nu] / 2)) - root.Position);
        }

        /// <summary>
        /// [flex-plate] A plate's stresses now: at every piece its curvatures from its sides' turns (κu from the u sides, κv from
        /// the v sides, κuv from their twist), the plate's moments m = D(κ + ν·κ′) and D(1 − ν)·κuv, the surface stresses
        /// 6·m/h² and von Mises' plane stress; the free edge's middle against where a rigid plate would hold it.
        /// [d5-4] A side whose bending moment reaches the plate's plastic moment σy·h²/4 a unit width hinges as a beam's
        /// joint does (hardened by (H/E)·D/ℓ for each radian it has turned plastically): its rest bend moves so the moment
        /// stays there, and the two diagonals of each cell beside it take the same set (their share of it), so the plate
        /// keeps its bent shape free of stress when the load goes.
        /// </summary>
        private void StepFlexPlate(Item it, FlexInfo f)
        {
            var p = f.Plate!;
            int n = p.Count;
            f.PlateRest ??= new double[f.PlateJoints.Count];
            f.PlateHardened ??= new double[f.PlateJoints.Count];
            f.DiagonalRest ??= new double[f.PlateDiagonals.Count];
            var (ku, kv, kuv, cnt) = PlateCurvatures(f);
            if (PlateHinges(f, ku, kv)) (ku, kv, kuv, cnt) = PlateCurvatures(f);

            // [render] every piece's stress is kept, for colouring the plate cell by cell in a replay
            if (f.PlateStresses == null || f.PlateStresses.Length != n) f.PlateStresses = new double[n];
            PlateStressesNow(it, f, ku, kv, kuv, cnt);
        }

        /// <summary>[flex-plate] Each piece's elastic curvatures now (κu, κv, κuv) and how many sides it has.</summary>
        private static (double[] Ku, double[] Kv, double[] Kuv, int[] Count) PlateCurvatures(FlexInfo f)
        {
            var p = f.Plate!;
            int n = p.Count;
            // each piece's curvatures: the mean over the sides it has (a piece on an edge has them on one face only)
            var sum = new double[n, 3];
            var count = new int[n, 3];
            for (int q = 0; q < f.PlateJoints.Count; q++)
            {
                var (joint, dir, _, i, j) = f.PlateJoints[q];
                // turn across the side over its cell, less its plastic set: bending about the in-plane axis (swing 1), twist about the side
                double l = dir == 0 ? p.CellU : p.CellV;
                double bend = (joint.Swing1 - f.PlateRest![q]) / l, twist = joint.Twist / l;
                int a = dir == 0 ? p.Index(i - 1, j) : p.Index(i, j - 1), b = p.Index(i, j);
                foreach (int k in new[] { a, b })
                {
                    sum[k, dir] += bend;
                    count[k, dir]++;
                    sum[k, 2] += dir == 0 ? twist : -twist;
                    count[k, 2]++;
                }
            }

            var ku = new double[n];
            var kv = new double[n];
            var kuv = new double[n];
            var cnt = new int[n];
            for (int k = 0; k < n; k++)
            {
                ku[k] = count[k, 0] > 0 ? sum[k, 0] / count[k, 0] : 0;
                kv[k] = count[k, 1] > 0 ? sum[k, 1] / count[k, 1] : 0;
                kuv[k] = count[k, 2] > 0 ? sum[k, 2] / count[k, 2] : 0;
                cnt[k] = count[k, 0] + count[k, 1];
            }

            return (ku, kv, kuv, cnt);
        }

        /// <summary>
        /// [d5-4] Hinges every side whose bending moment a unit width, D(κ + ν·κ′) from its own bend and its pieces' across, passes the
        /// plastic moment σy·h²/4 (grown by its hardening); each cell's diagonals take the set of the sides beside them,
        /// projected on their own bending axis. True when any side moved.
        /// </summary>
        private static bool PlateHinges(FlexInfo f, double[] ku, double[] kv)
        {
            var p = f.Plate!;
            double h = p.Wall, mp = f.Yield * h * h / 4;
            double hard = f.Material is { } m0 && m0.E > 0 ? m0.Hardening / m0.E : 0;
            if (mp <= 0 || f.PlateD <= 0) return false;
            double[,]? setU = null, setV = null;
            for (int q = 0; q < f.PlateJoints.Count; q++)
            {
                var (joint, dir, _, i, j) = f.PlateJoints[q];
                if (joint.Broken) continue;
                int a = dir == 0 ? p.Index(i - 1, j) : p.Index(i, j - 1), b = p.Index(i, j);
                double l = dir == 0 ? p.CellU : p.CellV, d = dir == 0 ? f.PlateD : f.PlateD * f.PlateV, nu = dir == 0 ? f.PlateC : f.PlateC / f.PlateV, k1 = d / l;
                double across = dir == 0 ? (kv[a] + kv[b]) / 2 : (ku[a] + ku[b]) / 2;
                double m = d * ((joint.Swing1 - f.PlateRest![q]) / l + nu * across);
                double cap = mp + hard * k1 * f.PlateHardened![q];
                if (Math.Abs(m) <= cap) continue;
                double turn = (Math.Abs(m) - cap) / (k1 * (1 + hard)) * Math.Sign(m);
                f.PlateRest![q] += turn;
                f.PlateHardened[q] += Math.Abs(turn);
                joint.TargetRotation = SceneJoint.FromSwingTwist(0, f.PlateRest[q], 0);
                setU ??= new double[p.Nu + 1, p.Nv + 1];
                setV ??= new double[p.Nu + 1, p.Nv + 1];
                if (dir == 0) setU[i, j] += turn;
                else setV[i, j] += turn;
            }

            if (setU == null) return false;
            f.Plastic = true;
            // a diagonal across cell (i, j) turns with its u sides' bend about v and its v sides' about u: on its own axis
            // (θu·cu − θv·cv)/√(cu² + cv²)
            double cu = p.CellU, cv = p.CellV, sd = Math.Sqrt(cu * cu + cv * cv);
            for (int q = 0; q < f.PlateDiagonals.Count; q++)
            {
                var (joint, i, j) = f.PlateDiagonals[q];
                double tu = (setU[i, j - 1] + setU[i, j]) / 2, tv = (setV![i - 1, j] + setV[i, j]) / 2;
                if (tu == 0 && tv == 0) continue;
                f.DiagonalRest![q] += (tu * cu - tv * cv) / sd;
                joint.TargetRotation = SceneJoint.FromSwingTwist(0, f.DiagonalRest[q], 0);
            }

            return true;
        }

        /// <summary>[flex-plate] Every piece's stress from its curvatures, the plate's reading and its first yield.</summary>
        private void PlateStressesNow(Item it, FlexInfo f, double[] ku, double[] kv, double[] kuv, int[] cnt)
        {
            var p = f.Plate!;
            var stresses = f.PlateStresses!;
            // [flex-plate] [shared] held at both ends its thermal stress adds to the bending stress on the compressed face, in every cell
            double thermal = f.ThermalStress;
            double split = 0, splitAt = 0, ultimate = f.Ultimate0 * (f.Yield0 > 0 ? f.Yield / f.Yield0 : 1);   // [katman-esnek]
            double best = 0, bestM = 0, bestSigma = 0, bestTau = 0, where = 0, h = p.Wall, d = f.PlateD, c = f.PlateC;
            for (int i = 0; i <= p.Nu; i++)
            {
                for (int j = 0; j <= p.Nv; j++)
                {
                    int k = p.Index(i, j);
                    if (cnt[k] == 0)
                    {
                        stresses[k] = Math.Abs(thermal);
                        continue;
                    }

                    double mu = d * (ku[k] + c * kv[k]), mv = d * (f.PlateV * kv[k] + c * ku[k]), muv = d * f.PlateT * kuv[k];
                    double su = 6 * mu / (h * h), sv = 6 * mv / (h * h), tau = 6 * muv / (h * h);
                    double sigma = Math.Max(Math.Abs(su), Math.Abs(sv)), eq;
                    if (thermal != 0)
                    {
                        sigma += Math.Abs(thermal);
                        eq = Math.Sqrt(sigma * sigma + 3 * tau * tau);
                    }
                    else eq = Math.Sqrt(su * su - su * sv + sv * sv + 3 * tau * tau);   // von Mises' plane stress

                    if (f.Weak is { } weak && (Math.Abs(su) + Math.Abs(sv) + 2 * Math.Abs(tau) + Math.Abs(thermal)) > split * weak.Least * ultimate)
                    {
                        // both faces: what bends one open presses the other
                        var s = f.Stress6 ??= new double[6];
                        for (int side = -1; side <= 1; side += 2)
                        {
                            (s[0], s[1], s[2], s[3], s[4], s[5]) = (side * su + thermal, side * sv, 0, side * tau, 0, 0);
                            double v = weak.At(s, 0, ultimate, out _);
                            if (v > split) (split, splitAt) = (v, p.Lu / 2 + p.CentresU[i]);
                        }
                    }

                    stresses[k] = eq;
                    if (eq <= best) continue;
                    best = eq;
                    bestM = Math.Sqrt(mu * mu + mv * mv) * p.CellV;
                    bestSigma = sigma;
                    bestTau = Math.Abs(tau);
                    where = p.Lu / 2 + p.CentresU[i];
                }
            }

            var root = it.Flex![0];
            var tipPiece = it.Flex[p.Index(p.Nu, p.Nv / 2)];
            var edge = Along(p.AxisU, p.LengthsU[p.Nu] / 2);
            var tip = tipPiece.Position + tipPiece.Orientation.Rotate(edge);
            var rigid = root.Position + root.Orientation.Rotate(f.RestTip ?? InPlane(p, p.Lu / 2 - p.CentresU[0], p.CentresV[p.Nv / 2] - p.CentresV[0]));
            // [d5-4] the set its hinged sides keep along its middle row: each side's bend turns the plate beyond it
            double residual = 0;
            if (f.Plastic)
                for (int q = 0; q < f.PlateJoints.Count; q++)
                    if (f.PlateJoints[q] is { Dir: 0 } side && side.J == p.Nv / 2) residual += Math.Abs(f.PlateRest![q]) * (p.Lu - (side.I - 0.5) * p.CellU);
            f.Last = new FlexReading((tip - rigid).Length, bestM, bestSigma, bestTau, best, f.Yield, where, f.Plastic, residual, thermalStress: thermal, split: split, layered: f.Weak?.Layers == true);
            if (split >= 1 && !f.SplitTold)
            {
                f.SplitTold = true;
                bool layers = f.Weak!.Layers;
                Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Yielded, EventCodes.FlexSplit,
                    $"{it.Object.Name}: kökten {splitAt * 1000:0} mm'de {(layers ? "katmanlarının arası açıldı" : "lifi boyunca yarıldı")}: taşıdığının {split:0.00} katı",
                    Invariant($"{it.Object.Name}: {(layers ? "its layers parted" : "split along its grain")} {splitAt * 1000:0} mm from the root: {split:0.00} times what it bears"),
                    split, true));
            }

            if (!f.Yielded && best >= f.Yield && f.Yield > 0)
            {
                f.Yielded = true;
                Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Yielded, EventCodes.FlexYielded,
                    $"{it.Object.Name}: akma sınırı aşıldı, σeş {best / 1e6:0} MPa (akma {f.Yield / 1e6:0} MPa), kökten {where * 1000:0} mm",
                    Invariant($"{it.Object.Name}: past its yield, σeq {best / 1e6:0} MPa (yield {f.Yield / 1e6:0} MPa), {where * 1000:0} mm from the root"),
                    best, true));
            }
        }

        /// <summary>[flex-plate] Where a plate's free edge's middle is now (world), or null for anything else.</summary>
        public Vec3? FlexPlateEdge(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Flex == null || it.FlexInfo?.Plate is not { } p) return null;
            var piece = it.Flex[p.Index(p.Nu, p.Nv / 2)];
            return piece.Position + piece.Orientation.Rotate(Along(p.AxisU, p.LengthsU[p.Nu] / 2));
        }

        /// <summary>[flex-plate] A plate's lattice as built (its axes, cells and pieces), or null.</summary>
        public FlexPlate? FlexPlateOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.FlexInfo?.Plate : null;
    }
}
