using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [dipte-kaldirma] The liquid in a gap too narrow for its particles. A block that lies on the floor of a glass has water under it all the same, in what the two
    /// surfaces' roughness leaves, and at rest that water presses as the water beside it does at the same height. With no particle there nothing pushed the block's
    /// underside: it bore on the floor with 1.52 of its weight for the 0.60 that Archimedes leaves of it, and a wooden one stayed down for ever. Here the gap is followed
    /// from where the two touch to where they part by more than a particle, the pressure at its rim is that of the particles there (nought where the rim is dry), and
    /// inside it is that of a film between two faces, ∇²φ = 0 (Reynolds' lubrication in an even gap, φ = p − ρ·g·x). What of that push the particles in it do not
    /// give themselves both bodies get, at the same places, equal and opposite. It is given after the liquid's step, as a push from outside: what the liquid is solved
    /// with has it in what else moves the body.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>How wide a gap may be before it is the particles' alone (spacings).</summary>
        private const double BeneathGap = 1.5;

        /// <summary>
        /// The pressure the liquid's own pull holds it together with, by σ over the spacing: the particles bear it over what their depth asks for, and a wall, which the liquid
        /// pulls by as much, does not. Measured in a still tank at 3 and 4.5 mm: 1.57 and 1.55.
        /// </summary>
        private const double OwnPressure = 1.56;

        /// <summary>
        /// One gap between two bodies (the second null: the ground), in cells on the plane they touch at. [bilye-yuruyor] The second is the flatter of the two there, and the plane is
        /// its: kept by a ball it turned with the ball as that rolled, and pressed it from behind, 0.8 mm off its middle. Balls went about in still water by themselves, for ever.
        /// </summary>
        private sealed class Beneath
        {
            public SceneBody A = null!;
            public SceneBody? B;
            public Vec3 Middle, Next, Normal;  // by B: where its plane is, where it will be when its cells are found again, and the way from B to A
            public bool Turned, Round;         // whether the two met the other way round, and whether neither is flat there
            public Vec3 ByB;                   // where A stood by B when its cells were found: they go along with it
            public Quat TurnedB;
            public double Cell;
            public int Step;
            public Vec3 C, N, U, V;            // in the world now
            public readonly List<(int U, int V)> At = new List<(int U, int V)>();
            public readonly List<double> Share = new List<double>();   // of the cell's area that is in the gap
            public readonly List<(Vec3 Way, double Off)> Face = new List<(Vec3, double)>();   // which way it is pressed there, by the area of the plane (in U, V, N), and how far off the plane
            public readonly Dictionary<(int U, int V), int> Of = new Dictionary<(int U, int V), int>();
            public readonly List<(int U, int V, Vec3 Out)> Beyond = new List<(int U, int V, Vec3 Out)>();   // the cells round it, and the way out there (in U, V)
            public int[] Side = Array.Empty<int>();       // four a cell, the next ones: in the gap, or past its count the ones beyond
            public double[] Rim = Array.Empty<double>();   // the pressure there, beyond (infinite: a crack, nothing goes that way)
            public sbyte[] Room = Array.Empty<sbyte>();   // beyond: whether a particle finds room there, 0 not asked yet
            public double[] Phi = Array.Empty<double>();
            public double Heavy;               // the density of what is in it
            public bool Fresh, Lost;           // no pressure found in it yet; it is no longer where its cells were found
            public double Due, By;             // the pressure's push in it and what of that its particles press, evened over a few steps (N)
        }

        private readonly List<Beneath> _beneath = new List<Beneath>();
        private readonly List<PhysicsScene.Meeting> _meetings = new List<PhysicsScene.Meeting>();
        private readonly Dictionary<(int U, int V), int> _beyond = new Dictionary<(int U, int V), int>();
        private readonly Queue<(int U, int V)> _next = new Queue<(int U, int V)>();
        private int _beneathStep;

        private static (Vec3 X, Quat Q) PoseOf(SceneBody? b) => b == null ? (Vec3.Zero, Quat.Identity) : (b.Position, b.Orientation);

        /// <summary>Gives the bodies the push of what is in the gaps between them.</summary>
        private void PushBeneath(PhysicsScene scene)
        {
            _beneathStep++;
            _meetings.Clear();
            scene.Meetings(_near, _meetings);
            foreach (var m in _meetings) Follow(scene, m);
            for (int k = _beneath.Count - 1; k >= 0; k--)
            {
                var gap = _beneath[k];
                if (gap.Step != _beneathStep && !StillThere(scene, gap) || gap.At.Count == 0) _beneath.RemoveAt(k);
                else PushIn(scene, gap);
            }
        }

        /// <summary>The gap two bodies have where they touch: the one known there, or a new one.</summary>
        private void Follow(PhysicsScene scene, in PhysicsScene.Meeting m)
        {
            foreach (var had in _beneath)
            {
                if (had.Turned ? had.A != m.B || had.B != m.A : had.A != m.A || had.B != m.B) continue;
                var q = PoseOf(had.B).Q;
                var normal = had.Turned ? m.Normal * -1 : m.Normal;
                double same = q.Rotate(had.Normal).Dot(normal);
                if (same < 0.8) continue;
                if (had.Step == _beneathStep) return;   // its other corners
                if (had.Round && same < 0.9995) (had.Normal, had.Lost) = (q.InverseRotate(normal), true);   // one ball rolls on another: where they touch goes round both
                if (!StillThere(scene, had)) continue;
                return;
            }

            if (Between(scene, m.A, m.B, BeneathGap * Spacing).At.Count == 0) return;
            double roundA = Rounds(m.A, m.At, m.Normal), roundB = m.B == null ? 0 : Rounds(m.B, m.At, m.Normal);
            bool turns = m.B != null && roundA < 0.5 * roundB;
            var (x, turned) = PoseOf(turns ? m.A : m.B);
            var gap = new Beneath
            {
                A = turns ? m.B! : m.A, B = turns ? m.A : m.B, Turned = turns, Round = Math.Min(roundA, roundB) > 0.01,
                Next = turned.InverseRotate(m.At - x), Normal = turned.InverseRotate(turns ? m.Normal * -1 : m.Normal)
            };
            Place(gap);
            Spread(scene, gap);
            _beneath.Add(gap);
        }

        /// <summary>How much a body's face turns about a point, half a spacing to every side: nought where it is flat.</summary>
        private double Rounds(SceneBody body, Vec3 at, Vec3 normal)
        {
            if (!NearTo(body, at, Spacing, out _, out var here)) return 1;
            Vec3 u = normal.AnyPerpendicular().Normalized(), v = normal.Cross(u);
            double turns = 0;
            for (int k = 0; k < 4; k++)
                turns = Math.Max(turns, NearTo(body, at + (k < 2 ? u : v) * ((k % 2 - 0.5) * Spacing), 2 * Spacing, out _, out var there) ? 1 - here.Dot(there) : 1);
            return turns;
        }

        private Gap Between(PhysicsScene scene, Beneath gap) =>
            gap.Turned ? Between(scene, gap.B!, gap.A, BeneathGap * Spacing) : Between(scene, gap.A, gap.B, BeneathGap * Spacing);

        private void Place(Beneath gap)
        {
            var (x, q) = PoseOf(gap.B);
            var gone = q.InverseRotate(gap.A.Position - x) - gap.ByB;
            gap.C = x + q.Rotate(gap.Middle + gone - gap.Normal * gone.Dot(gap.Normal));
            gap.N = q.Rotate(gap.Normal);
            gap.U = q.Rotate(gap.Normal.AnyPerpendicular().Normalized());
            gap.V = gap.N.Cross(gap.U);
            gap.Step = _beneathStep;
        }

        /// <summary>Whether a gap found before is there still; its cells are found afresh once the two have gone some way by each other.</summary>
        private bool StillThere(PhysicsScene scene, Beneath gap)
        {
            if (!_near.Contains(gap.A) || gap.B != null && !_near.Contains(gap.B)) return false;
            if (gap.A.IsStatic && (gap.B == null || gap.B.IsStatic) || Between(scene, gap).At.Count == 0) return false;
            Place(gap);
            var (x, q) = PoseOf(gap.B);
            var gone = q.InverseRotate(gap.A.Position - x) - gap.ByB;
            double radius = gap.A.WireShape is { } shape && shape.Kind != ShapeKind.Sphere ? shape.BoundingRadius : 0, up = gone.Dot(gap.Normal);
            // what slides along keeps its gap longer than what comes nearer or leans
            if (gap.Lost || (gone - gap.Normal * up).LengthSquared > 0.01 * Spacing * Spacing ||
                Moved((gap.ByB, gap.TurnedB), (gap.ByB + gap.Normal * up, (q.Conjugate * gap.A.Orientation).Normalized()), radius) > 0.02 * Spacing) Spread(scene, gap);
            return gap.At.Count > 0;
        }

        /// <summary>Whether a point of its plane is in the gap: both faces look at each other there, no farther apart than that.</summary>
        private bool InGap(PhysicsScene scene, Beneath gap, Vec3 at, out (Vec3 Way, double Off) face)
        {
            double most = BeneathGap * Spacing;
            face = (Vec3.UnitZ, 0);
            if (!Apart(scene, gap, at, most, out double a, out double b, out var na, out var nb)) return false;
            // straight across: from a ball's side the nearest of the ball is not what is over the point
            (a, b) = (Across(gap.A, at, gap.N, a, most, ref na), gap.B == null ? b : Across(gap.B, at, gap.N * -1, b, most, ref nb));
            if (a + b >= most) return false;
            // along the face of the one that goes, the rounder where both do, and there: what presses a ball goes through its middle, and does not roll it
            Vec3 way = gap.A.IsStatic ? nb : na * -1;
            way /= Math.Max(0.5, way.Dot(gap.N));
            face = (new Vec3(way.Dot(gap.U), way.Dot(gap.V), way.Dot(gap.N)), gap.A.IsStatic ? -b : a);
            return true;
        }

        private double Across(SceneBody body, Vec3 at, Vec3 way, double nearest, double most, ref Vec3 normal)
        {
            if (nearest < 0.02 * Spacing) return nearest;
            if (!body.RaycastSolid(body.WireShape!, body.Orientation.InverseRotate(at - body.Position), body.Orientation.InverseRotate(way), most, out double t, out var there)) return double.PositiveInfinity;
            normal = body.Orientation.Rotate(there);
            return t;
        }

        /// <summary>How far a point is from either face, where they look at each other.</summary>
        private static bool Apart(PhysicsScene scene, Beneath gap, Vec3 at, double most, out double a, out double b, out Vec3 na, out Vec3 nb)
        {
            (b, nb) = (0, gap.N);
            if (!NearTo(gap.A, at, most, out a, out na) || na.Dot(gap.N) > -0.6) return false;
            if (gap.B != null) return NearTo(gap.B, at, most, out b, out nb) && nb.Dot(gap.N) > 0.6;
            nb = scene.GroundNormal(at.X, at.Y);
            b = (at.Z - scene.GroundHeight(at.X, at.Y)) * nb.Z;
            return b < most;
        }

        private static Vec3 CellAt(Beneath gap, double u, double v) => gap.C + gap.U * (u * gap.Cell) + gap.V * (v * gap.Cell);

        /// <summary>Finds the gap's cells, from where the two touch outwards.</summary>
        private void Spread(PhysicsScene scene, Beneath gap)
        {
            var (x, q) = PoseOf(gap.B);
            (gap.ByB, gap.TurnedB) = (q.InverseRotate(gap.A.Position - x), (q.Conjugate * gap.A.Orientation).Normalized());
            gap.Middle = gap.Next;
            Place(gap);
            (gap.Fresh, gap.Lost) = (true, false);
            // half way between the two: a plane left where a falling body was first met is inside it once it lies
            if (Apart(scene, gap, gap.C, 3 * Spacing, out double toA, out double toB, out _, out _))
            {
                gap.Middle += gap.Normal * (0.5 * (toA - toB));
                Place(gap);
            }

            for (gap.Cell = 0.5 * Spacing; ; gap.Cell *= 1.5)
            {
                gap.At.Clear();
                gap.Share.Clear();
                gap.Face.Clear();
                gap.Of.Clear();
                _next.Clear();
                // it begins by where they touch, a corner of the one or the other mostly
                for (int u = -2; u <= 2; u++)
                    for (int v = -2; v <= 2; v++) Take(u, v);
                while (_next.Count > 0 && gap.At.Count < 2500)
                {
                    var (u, v) = _next.Dequeue();
                    Take(u + 1, v);
                    Take(u - 1, v);
                    Take(u, v + 1);
                    Take(u, v - 1);
                }

                if (_next.Count == 0) break;
            }

            // a cell its edge goes through counts by what is in it
            int inside = gap.At.Count;
            for (int k = 0; k < inside; k++)
            {
                var (u, v) = gap.At[k];
                bool edge = false;
                for (int du = -1; du <= 1; du++)
                    for (int dv = -1; dv <= 1; dv++)
                    {
                        if (gap.Of.TryGetValue((u + du, v + dv), out int had) && had < inside) continue;
                        edge = true;
                        if (had == 0 && !gap.Of.ContainsKey((u + du, v + dv)) && ShareOf(u + du, v + dv) is > 0 and var share) Add(u + du, v + dv, share, gap.Face[k]);
                    }

                if (edge) gap.Share[k] = ShareOf(u, v);
            }

            int all = gap.At.Count;
            if (all == 0) return;
            // which are next to which
            var sum = Vec3.Zero;
            if (gap.Side.Length < 4 * all) gap.Side = new int[4 * all + all];
            gap.Beyond.Clear();
            _beyond.Clear();
            for (int k = 0; k < all; k++)
            {
                var (u, v) = gap.At[k];
                gap.Side[4 * k] = Next(u + 1, v, Vec3.UnitX);
                gap.Side[4 * k + 1] = Next(u - 1, v, Vec3.UnitX * -1);
                gap.Side[4 * k + 2] = Next(u, v + 1, Vec3.UnitY);
                gap.Side[4 * k + 3] = Next(u, v - 1, Vec3.UnitY * -1);
                sum += new Vec3(u, v, 0);
            }

            int around = gap.Beyond.Count;
            if (gap.Rim.Length < around) (gap.Rim, gap.Room) = (new double[around + around / 4], new sbyte[around + around / 4]);
            Array.Clear(gap.Room, 0, gap.Room.Length);
            int Next(int u, int v, Vec3 outwards)
            {
                if (gap.Of.TryGetValue((u, v), out int at)) return at;
                if (!_beyond.TryGetValue((u, v), out int beyond))
                {
                    _beyond[(u, v)] = beyond = gap.Beyond.Count;
                    gap.Beyond.Add((u, v, outwards));
                }

                return all + beyond;
            }

            // the next time it begins in the middle of what it is now: the one may have slid along the other
            sum /= all;
            int middle = 0;
            for (int k = 1; k < all; k++)
                if (Off(k) < Off(middle)) middle = k;
            gap.Next = gap.Middle + q.InverseRotate(CellAt(gap, gap.At[middle].U, gap.At[middle].V) - gap.C);

            double Off(int k) => (new Vec3(gap.At[k].U, gap.At[k].V, 0) - sum).LengthSquared;

            void Take(int u, int v)
            {
                if (gap.Of.ContainsKey((u, v)) || !InGap(scene, gap, CellAt(gap, u, v), out var face)) return;
                Add(u, v, 1, face);
                _next.Enqueue((u, v));
            }

            void Add(int u, int v, double share, (Vec3, double) face)
            {
                gap.Of[(u, v)] = gap.At.Count;
                gap.At.Add((u, v));
                gap.Share.Add(share);
                gap.Face.Add(face);
            }

            double ShareOf(int u, int v)
            {
                int hits = 0;
                for (int a = 0; a < 4; a++)
                    for (int b = 0; b < 4; b++)
                        if (InGap(scene, gap, CellAt(gap, u + (a - 1.5) / 4, v + (b - 1.5) / 4), out _)) hits++;
                return hits / 16.0;
            }
        }

        /// <summary>What a particle's place bears over the air (Pa), without what the liquid's own pull holds it together with.</summary>
        private double PressureAt(int i)
        {
            if (_id[i] >= _lastLam.Length) return 0;
            double room = _members == null ? 1 : Room(_of[i]), sigma = _members == null ? Sigma : _members[_of[i]].Sigma;
            return -_lastLam[_id[i]] * RestDensity / (room * room * _lastLamStep * _lastLamStep) - OwnPressure * sigma / Spacing;
        }

        private double HeavyAt(int i) => _members == null ? RestDensity : _members[_of[i]].RestDensity;

        private void PushIn(PhysicsScene scene, Beneath gap)
        {
            var by = Between(scene, gap);
            int n = gap.At.Count;
            if (by.At.Count == 0 || n == 0 || !(_lastLamStep > 0)) return;
            if (gap.Phi.Length < n) gap.Phi = new double[n + n / 4];
            // its rim: the liquid's pressure where it is wet, none where it is dry
            var g = scene.Gravity;
            double heavy = 0, all = 0, mean = 0;
            int wet = 0;
            Span<double> whose = stackalloc double[Kinds];
            whose.Clear();
            int around = gap.Beyond.Count;
            for (int r = 0; r < around; r++) Rim(r, whose);
            if (wet == 0) return;
            heavy /= all;
            mean /= wet;
            int kind = 0;
            for (int m = 1; m < whose.Length; m++)
                if (whose[m] > whose[kind]) kind = m;

            void Rim(int r, Span<double> whose)
            {
                var (u, v, way) = gap.Beyond[r];
                var q = CellAt(gap, u, v);
                double far = 2 * Spacing, near = 1.5 * Spacing, sum = 0, p = 0;
                bool touches = false;
                for (int k = 0; k < by.At.Count; k++)
                {
                    double d2 = (by.At[k] - q).LengthSquared;
                    if (d2 >= far * far) continue;
                    touches |= d2 < near * near;
                    int i = by.Of[k];
                    double w = 1 - d2 / (far * far), rho = HeavyAt(i);
                    w *= w;
                    sum += w;
                    p += w * (PressureAt(i) + rho * g.Dot(q - by.At[k]));   // (at the rim's own height)
                    heavy += w * rho;
                    all += w;
                    whose[_members == null ? 0 : _of[i]] += w;
                }

                if (!touches)
                {
                    if (GoesOn(gap, q, g, out p))
                    {
                        gap.Rim[r] = p;
                        return;
                    }

                    if (gap.Room[r] == 0) gap.Room[r] = (sbyte)(HasRoom(gap, q + (gap.U * way.X + gap.V * way.Y) * (0.25 * Spacing)) ? 1 : -1);
                    gap.Rim[r] = gap.Room[r] < 0 ? double.PositiveInfinity : 0;
                    return;
                }

                p = Math.Max(0, p / sum);
                gap.Rim[r] = p;
                mean += p;
                wet++;
            }

            // between: ∇²φ = 0 with φ = p − ρ·g·x, x from the gap's middle
            Vec3 down = g * (gap.Heavy = heavy);
            double Height(int u, int v) => down.Dot(gap.U) * (u * gap.Cell) + down.Dot(gap.V) * (v * gap.Cell);
            int sweeps = gap.Fresh ? 120 : 24;
            if (gap.Fresh)
                for (int k = 0; k < n; k++) gap.Phi[k] = mean;
            gap.Fresh = false;
            // (what its rim bears, as φ: kept in place of the pressure from here on)
            for (int r = 0; r < around; r++) gap.Rim[r] -= Height(gap.Beyond[r].U, gap.Beyond[r].V);
            for (int sweep = 0; sweep < sweeps; sweep++)
            {
                double most = 0;
                for (int k = 0; k < n; k++)
                {
                    // the gap's own edge is nearer than the next cell's middle, by what of this one is in the gap
                    double sum = 0, weights = 0, edge = 1 / Math.Max(0.1, Math.Min(0.5, gap.Share[k] - 0.5));
                    for (int s = 4 * k; s < 4 * k + 4; s++)
                    {
                        int to = gap.Side[s];
                        double phi = to < n ? gap.Phi[to] : gap.Rim[to - n], w = to < n ? 1 : edge;
                        if (double.IsPositiveInfinity(phi)) continue;
                        sum += w * phi;
                        weights += w;
                    }

                    if (weights == 0) continue;
                    double goes = 1.6 * (sum / weights - gap.Phi[k]);
                    gap.Phi[k] += goes;
                    most = Math.Max(most, Math.Abs(goes));
                }

                if (most < 1e-3 * mean) break;
            }

            // What the particles in it press is theirs, and what they leave of the pressure's push the gap's: none of it at a ball, which has them all round where it stands, all of it
            // under a block that lies flat, and what goes between while the one lifts off or lands. Told by how wide it is, a light block hung half a particle over the floor.
            double cell = gap.Cell * gap.Cell, due = 0;
            for (int k = 0; k < n; k++) due += Math.Max(0, gap.Phi[k] + Height(gap.At[k].U, gap.At[k].V)) * gap.Share[k] * cell;
            double begins = gap.Due > 0 ? 0.2 : 1;
            gap.Due += begins * (due - gap.Due);
            gap.By += begins * (PressedIn(gap, by) - gap.By);
            double part = gap.Due > 0 ? 1 - Math.Max(0, gap.By / gap.Due) : 0;
            if (part < 0.02) return;
            var of = _members == null ? this : _members[kind];
            var (bx, _) = PoseOf(gap.B);
            Vec3 push = Vec3.Zero, onA = Vec3.Zero, onB = Vec3.Zero;
            for (int k = 0; k < n; k++)
            {
                var (u, v) = gap.At[k];
                double p = gap.Phi[k] + Height(u, v), area = gap.Share[k] * cell * part;
                if (!(p > 0) || area <= 0) continue;
                var (way, off) = gap.Face[k];
                var q = CellAt(gap, u, v) + gap.N * off;
                var f = (gap.U * way.X + gap.V * way.Y + gap.N * way.Z) * (p * area);
                push += f;
                onA += (q - gap.A.Position).Cross(f);
                onB += (q - bx).Cross(f);
                Feel(of, gap.A, q, gap.N * -1, f, area);
                if (gap.B != null) Feel(of, gap.B, q, gap.N, f * -1, area);
            }

            Give(of, gap.A, push, onA);
            if (gap.B != null) Give(of, gap.B, push * -1, onB * -1);

            static void Give(LiquidBody of, SceneBody body, Vec3 push, Vec3 twist)
            {
                of._forces.TryGetValue(body, out var f);
                of._torques.TryGetValue(body, out var t);
                of._forces[body] = f + push;
                of._torques[body] = t + twist;
            }
        }

        /// <summary>What the particles in a gap press the two apart with (N): the one of them that goes, or what both feel on the mean.</summary>
        private double PressedIn(Beneath gap, Gap by)
        {
            int ofA = gap.A.IsStatic ? -1 : _near.IndexOf(gap.A), ofB = gap.B == null || gap.B.IsStatic ? -1 : _near.IndexOf(gap.B);
            double onA = 0, onB = 0;
            for (int k = 0; k < by.At.Count; k++)
            {
                int i = by.Of[k];
                double by2 = (_members == null ? Mass : _members[_of[i]].Mass) / (_lastLamStep * _lastLamStep);
                for (int s = 1; s < Slots; s++)
                {
                    int ws = i * Slots + s, b = _wb[ws];
                    if (b < 0 || b != ofA && b != ofB) continue;
                    // by where it touches: at a ball's side that is well inside of where it stands
                    var face = new Vec3(_wn[3 * ws], _wn[3 * ws + 1], _wn[3 * ws + 2]);
                    var d = by.At[k] - face * _wd[ws] - gap.C;
                    double inside = Inside(d.Dot(gap.U), d.Dot(gap.V), face.Dot(gap.U), face.Dot(gap.V));
                    if (inside == 0) continue;
                    double push = (_imp[3 * ws] * gap.N.X + _imp[3 * ws + 1] * gap.N.Y + _imp[3 * ws + 2] * gap.N.Z) * by2 * inside;
                    if (b == ofA) onA -= push;
                    else if (b == ofB) onB += push;
                }
            }

            return ofA < 0 ? onB : ofB < 0 ? onA : 0.5 * (onA + onB);

            // how much of the square a particle bears on, a spacing wide along the face and the narrower on the plane the more the face leans, is in the gap: a row at a cylinder's
            // side that stands just within its edge, or just without it, is half of it
            double Inside(double u, double v, double leansU, double leansV)
            {
                double inside = 0, leans = leansU * leansU + leansV * leansV, less = leans > 1e-6 ? (1 - Math.Sqrt(Math.Max(0, 1 - leans))) / leans : 0;
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++)
                    {
                        double x = (i - 1.5) * 0.25 * Spacing, y = (j - 1.5) * 0.25 * Spacing, back = (x * leansU + y * leansV) * less;
                        double pu = (u + x - back * leansU) / gap.Cell, pv = (v + y - back * leansV) / gap.Cell;
                        if (gap.Of.TryGetValue(((int)Math.Round(pu), (int)Math.Round(pv)), out int at)) inside += gap.Share[at];
                    }

                return inside / 16;
            }
        }

        /// <summary>
        /// Whether a point past a gap's rim is in the gap one of the two has with something else, and the pressure there: a block over the seam of two floor plates has one gap
        /// in two parts.
        /// </summary>
        private bool GoesOn(Beneath gap, Vec3 at, Vec3 gravity, out double pressure)
        {
            pressure = 0;
            foreach (var other in _beneath)
            {
                if (other == gap || other.Fresh || other.A != gap.A && other.A != gap.B && (other.B == null || other.B != gap.A && other.B != gap.B)) continue;
                var d = at - other.C;
                if (Math.Abs(d.Dot(other.N)) > 0.5 * Spacing || Math.Abs(other.N.Dot(gap.N)) < 0.9) continue;
                var (u, v) = ((int)Math.Round(d.Dot(other.U) / other.Cell), (int)Math.Round(d.Dot(other.V) / other.Cell));
                if (!other.Of.TryGetValue((u, v), out int k)) continue;
                pressure = Math.Max(0, other.Phi[k] + other.Heavy * gravity.Dot(other.U * (u * other.Cell) + other.V * (v * other.Cell)));
                return true;
            }

            return false;
        }

        /// <summary>Whether a particle could stand by a gap's rim, on the one side or the other. Between a block and the wall it stands by there is a crack, and nothing runs out into it.</summary>
        private bool HasRoom(Beneath gap, Vec3 at)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var stands = at + gap.N * (0.5 * side * Spacing);
                bool room = true;
                foreach (var b in _near)
                    if (NearTo(b, stands, 0.35 * Spacing, out _, out _))
                    {
                        room = false;
                        break;
                    }

                if (room && !(gap.B == null && side < 0)) return true;
            }

            return false;
        }

        /// <summary>[render] What presses a face in a gap, at the cell of the body's surface there.</summary>
        private void Feel(LiquidBody of, SceneBody body, Vec3 at, Vec3 normal, Vec3 force, double area)
        {
            if (!of._pressure.TryGetValue(body, out var cells)) of._pressure[body] = cells = new Dictionary<long, PressureCell>();
            var local = body.Orientation.InverseRotate(at - body.Position);
            var nl = body.Orientation.InverseRotate(normal);
            long key = FaceKey(local, nl);
            cells.TryGetValue(key, out var c);
            c.Local += local;
            c.Normal += nl;
            c.Touches++;
            c.Wet += area / (Spacing * Spacing) * Math.Max(1, of._pressSubsteps);
            c.Force += body.Orientation.InverseRotate(force);
            cells[key] = c;
        }
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[dipte-kaldirma] Where two bodies touch, or all but do (the second null: the ground); the normal is from the second to the first.</summary>
        internal struct Meeting
        {
            public SceneBody A;
            public SceneBody? B;
            public Vec3 At, Normal;
        }

        /// <summary>The last substep's contacts between two of the bodies asked for, or one of them and the ground, at least one of which goes where it is pushed.</summary>
        internal void Meetings(List<SceneBody> near, List<Meeting> into)
        {
            if (!(_h > 0)) return;
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.Far || c.A < 0 || c.A >= Bodies.Count || c.B >= Bodies.Count) continue;
                SceneBody a = Bodies[c.A];
                var b = c.B >= 0 ? Bodies[c.B] : null;
                if (a.IsStatic && (b == null || b.IsStatic) || !near.Contains(a) || b != null && !near.Contains(b)) continue;
                into.Add(new Meeting { A = a, B = b, At = _state[c.SA].X + c.RA, Normal = c.N });
            }
        }
    }
}
