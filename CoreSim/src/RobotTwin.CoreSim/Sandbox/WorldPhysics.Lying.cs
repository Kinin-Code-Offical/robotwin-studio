using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [duz-yatan] A part lying flat is held all over the face it lies on. The solver holds a rigid body at that face's corners, which is the same
    /// for how it moves, and not for what goes through it: a glass pane flat on the floor with a weight on its middle was bent like one on
    /// two stands, and broke. What presses it down is carried right under itself here, as far as the corners' pushes allow; the sum and the
    /// moment of them all stay what the solver found.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>How far off a face's plane its corners may be (m), and how many places along it the part's own weight is carried at.</summary>
        private const double OnePlane = 2e-4;

        private const int Stations = 9;

        /// <summary>The loads of the last step on a part that may break, those of the faces it lies on where they are carried.</summary>
        private void LoadsOn(SceneBody body)
        {
            _breakLoads.Clear();
            BodyLoads.On(Scene, body, _breakContacts, _breakLoads);
            LieFlat(body, _breakLoads);
        }

        /// <summary>Whether a solid has no hollow between two places it touches at: a convex one, or the flat ground.</summary>
        private bool NoHollow(SceneBody? b) => b == null ? Scene.Terrain == null : b.Pieces is not { Length: > 1 } && b.EffectiveShape is { Kind: ShapeKind.Box or ShapeKind.Cylinder or ShapeKind.ConvexHull };

        /// <summary>The contacts of one face: the same two solids on one plane, two at the least.</summary>
        private static List<List<int>> Faces(int count, Func<int, (SceneBody? By, Vec3 Point, Vec3 Normal)?> of)
        {
            var faces = new List<List<int>>();
            for (int i = 0; i < count; i++)
            {
                if (of(i) is not { } c) continue;
                var face = faces.Find(f => of(f[0]) is { } first && ReferenceEquals(first.By, c.By) && first.Normal.Dot(c.Normal) > 0.9999 && Math.Abs((c.Point - first.Point).Dot(first.Normal)) < OnePlane);
                if (face == null) faces.Add(new List<int> { i });
                else face.Add(i);
            }

            faces.RemoveAll(f => f.Count < 2);
            return faces;
        }

        /// <summary>
        /// The faces a struck part lies on, or lands on, as a row of springs along each instead of its corners (Mechanics/StruckPart.cs): the contacts
        /// that go so. A face that is not along the part, or is shorter than a third of it, stays at its corners: its edges are where the part bends
        /// away from it, and an end against another's (a break's two sides) bends nothing.
        /// </summary>
        private HashSet<int> HoldFlat(StruckPart to, SceneBody body, Dictionary<SceneBody, int> ends, bool still)
        {
            var gone = new HashSet<int>();
            if (!NoHollow(body)) return gone;
            var turn = body.Orientation.Conjugate;
            (SceneBody? By, Vec3 Point, Vec3 Normal)? Of(int i)
            {
                var c = _breakContacts[i];
                bool first = ReferenceEquals(c.A, body);
                if (!first && !ReferenceEquals(c.B, body) || !(c.NormalForce > 0)) return null;
                var by = first ? c.B : c.A;
                return NoHollow(by) && (by is not { IsStatic: false } || ends.ContainsKey(by)) ? (by, c.Point, c.Normal * (first ? 1 : -1)) : null;
            }

            var (lo, hi) = AssemblyDrag.LocalBounds(body.EffectiveShape!);
            var size = hi - lo;
            double span = Math.Max(size.X, Math.Max(size.Y, size.Z));
            var longest = body.Orientation.Rotate(size.X >= span ? Vec3.UnitX : size.Y >= span ? Vec3.UnitY : Vec3.UnitZ);
            foreach (var face in Faces(_breakContacts.Count, Of))
            {
                var (by, origin, n) = Of(face[0])!.Value;
                var plane = new FacePlane(origin, n, face.Select(i => _breakContacts[i].Point));
                if (plane.Length < span / 3 || Math.Abs(plane.Along.Dot(longest)) < 0.9) continue;
                var pressing = new List<Vec3>();
                for (int i = 0; i < _breakContacts.Count; i++)
                {
                    var c = _breakContacts[i];
                    bool first = ReferenceEquals(c.A, body);
                    if (!(_meetings[i].Force > 0) || !first && !ReferenceEquals(c.B, body) || c.Normal.Dot(n) * (first ? 1 : -1) >= 0) continue;
                    pressing.Add((first ? c.OnA : c.OnB) is { } on ? body.ToWorld(on) : c.Point);
                }

                var places = plane.Held(pressing);
                double spring = 0, held = 0, speed = 0, start = 0, back = 1, pressed = 0;
                var pushed = Vec3.Zero;
                foreach (int i in face)
                {
                    var m = _meetings[i];
                    bool struck = m.Force > 0 && !(still && by is not { IsStatic: false });
                    pushed += _breakContacts[i].ForceOnA * (ReferenceEquals(_breakContacts[i].A, body) ? 1 : -1);
                    pressed += _breakContacts[i].NormalForce;
                    spring += struck ? m.Spring : Scene.PairOf(Materials.IndexOf(body.Material), Materials.IndexOf(by?.Material ?? Scene.GroundMaterialAt(origin.X, origin.Y))).Stiffness;
                    held += CalmShare(_breakContacts[i]) * _breakContacts[i].NormalForce;
                    if (struck && m.Speed > speed) (speed, start, back) = (m.Speed, double.IsNaN(_breakContacts[i].When) ? 0 : _breakContacts[i].When, m.Back);
                    gone.Add(i);
                }

                if (!(spring > 0)) continue;
                int end = by is { IsStatic: false } ? ends[by] : StruckPart.Ground;
                Vec3 normal = turn.Rotate(n), push = turn.Rotate(pushed) / pressed;   // (its friction beside it)
                // (landing on it, all of the contact's springs together stop the part; lying on it, each place is as hard as a flat punch of its share of
                // the face, 2·E*·√(A/π): the contact's own spring is a small round spot's, and the part would bend down into it)
                if (speed > 0) spring /= places.Count;
                else spring = Math.Max(spring, 2 * Together(body.Material, by?.Material ?? Scene.GroundMaterialAt(origin.X, origin.Y)) * Math.Sqrt(plane.Area / places.Count / Math.PI));
                foreach (var p in places) to.Touch(StruckPart.Part, end, turn.Rotate(p - body.Position), normal, push, spring, held / places.Count, speed, start, back);
            }

            return gone;
        }

        /// <summary>Two materials' stiffness against each other, E* (Pa): 1/E* = (1 − ν²)/E of the one and of the other; concrete's where one has none.</summary>
        private static double Together(string one, string other)
        {
            double Gives(string m)
            {
                var s = Analysis.Fem.StructuralMaterial.IsKnown(m) ? Analysis.Fem.StructuralMaterial.For(m) : null;
                return s != null ? (1 - s.Nu * s.Nu) / s.E : 0.96 / 30e9;
            }

            return 1 / (Gives(one) + Gives(other));
        }

        private void LieFlat(SceneBody body, List<BodyLoad> loads)
        {
            if (!NoHollow(body)) return;
            int given = loads.Count;
            var faces = Faces(given, i => loads[i].Source == LoadSource.Contact && loads[i].Force.Dot(loads[i].Normal) > 0 && NoHollow(loads[i].By) ? (loads[i].By, loads[i].Point, loads[i].Normal) : null);
            foreach (var face in faces)
            {
                var n = loads[face[0]].Normal;
                var plane = new FacePlane(loads[face[0]].Point, n, face.Select(i => loads[i].Point));
                var push = face.Select(i => loads[i].Force.Dot(n)).ToArray();
                var was = (double[])push.Clone();

                // what presses it on the face from the other side, and its own weight (with what it takes to stop it) along its length
                var pressing = new List<(Vec3 At, double Force)>();
                for (int i = 0; i < given; i++)
                    if (!face.Contains(i) && -loads[i].Force.Dot(n) is > 0 and var f) pressing.Add((loads[i].Point, f));
                double weight = -body.Mass * (Scene.Gravity - body.StepAcceleration).Dot(n);
                for (int k = 0; weight > 0 && k < Stations; k++) pressing.Add((body.Position + plane.Along * (plane.Length * ((k + 0.5) / Stations - 0.5)), weight / Stations));

                var taken = plane.Carry(pressing, push);
                for (int k = 0; k < face.Count; k++)
                    if (push[k] < was[k]) loads[face[k]] = With(loads[face[k]], loads[face[k]].Point, loads[face[k]].Force - n * (was[k] - push[k]), loads[face[k]].Torque);
                int most = face[Array.IndexOf(was, was.Max())];
                foreach (var (at, force) in taken) loads.Add(With(loads[most], at, n * force, Vec3.Zero));
            }

            static BodyLoad With(in BodyLoad l, Vec3 at, Vec3 force, Vec3 torque) => new BodyLoad(l.Source, at, force, torque, l.By, l.Joint, l.Rope, l.Normal, l.When, l.Contact);
        }

        /// <summary>A face a part lies on: its corners in its plane, the way it is longest, and what lies over it.</summary>
        private sealed class FacePlane
        {
            private readonly Vec3 _origin, _normal, _u, _v;
            private readonly (double U, double V)[] _corners;
            private readonly List<(double U, double V)> _hull = new List<(double, double)>();

            public FacePlane(Vec3 origin, Vec3 normal, IEnumerable<Vec3> corners)
            {
                var at = corners.ToList();
                (_origin, _normal) = (origin, normal);
                var far = Vec3.Zero;
                foreach (var a in at)
                    foreach (var b in at)
                        if ((b - a).LengthSquared > far.LengthSquared * (1 + 1e-9)) far = b - a;
                far -= normal * far.Dot(normal);
                _u = far.Length > 1e-9 ? far.Normalized() : normal.AnyPerpendicular().Normalized();
                _v = normal.Cross(_u);
                _corners = at.Select(Flat).ToArray();

                // the hull, its corners in turn (Andrew's chains)
                var sorted = _corners.OrderBy(c => c.U).ThenBy(c => c.V).ToList();
                foreach (var chain in new[] { sorted, Enumerable.Reverse(sorted).ToList() })
                {
                    int from = _hull.Count;
                    foreach (var c in chain)
                    {
                        while (_hull.Count >= from + 2 && Side(_hull[_hull.Count - 2], _hull[_hull.Count - 1], c) <= 0) _hull.RemoveAt(_hull.Count - 1);
                        _hull.Add(c);
                    }

                    _hull.RemoveAt(_hull.Count - 1);
                }

                for (int i = 1; i + 1 < _hull.Count; i++) Area += Side(_hull[0], _hull[i], _hull[i + 1]) / 2;
                if (_hull.Count < 3) Area = far.Length * far.Length * 1e-4;   // (a round one lying on its side: a strip a hundredth as wide)

                // along its longer side, not its diagonal
                double best = 0;
                (Along, Length) = (_u, far.Length);
                for (int i = 0; i < _hull.Count; i++)
                {
                    var (a, b) = (_hull[i], _hull[(i + 1) % _hull.Count]);
                    double l = Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V));
                    if (!(l > best)) continue;
                    best = l;
                    (Along, Length) = ((_u * (b.U - a.U) + _v * (b.V - a.V)) / l, l);
                }
            }

            public Vec3 Along { get; }

            public double Length { get; }

            public double Area { get; }

            /// <summary>The places it is held at along its length, at both of its long edges: evenly, and under what strikes it.</summary>
            public List<Vec3> Held(IEnumerable<Vec3> struck)
            {
                var across = _normal.Cross(Along);
                var all = _corners.Select(c => _origin + _u * c.U + _v * c.V).ToList();
                double from = all.Min(p => p.Dot(Along)), one = all.Min(p => p.Dot(across)), other = all.Max(p => p.Dot(across)), level = _origin.Dot(_normal);
                var places = Enumerable.Range(0, Stations).Select(k => from + Length * k / (Stations - 1)).Concat(struck.Where(Under).Select(p => p.Dot(Along)));
                return places.SelectMany(a => new[] { one, other }.Select(c => Along * a + across * c + _normal * level)).ToList();
            }

            private static double Side((double U, double V) a, (double U, double V) b, (double U, double V) c) => (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);

            private (double U, double V) Flat(Vec3 p) => ((p - _origin).Dot(_u), (p - _origin).Dot(_v));

            /// <summary>A place's foot on the face's plane.</summary>
            public Vec3 Foot(Vec3 p) => p - _normal * (p - _origin).Dot(_normal);

            /// <summary>Whether a place lies over the face (half a millimetre past its edge counts).</summary>
            public bool Under(Vec3 p)
            {
                const double edge = 5e-4;
                var c = Flat(p);
                if (_hull.Count >= 3)
                {
                    for (int i = 0; i < _hull.Count; i++)
                    {
                        var (a, b) = (_hull[i], _hull[(i + 1) % _hull.Count]);
                        if (Side(a, b, c) < -edge * Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V))) return false;
                    }

                    return true;
                }

                return Math.Abs(c.V) < edge && c.U > _corners.Min(x => x.U) - edge && c.U < _corners.Max(x => x.U) + edge;
            }

            /// <summary>
            /// Takes what the corners push (<paramref name="push"/>, lessened) under the places that press on the face, as much as presses there and
            /// the corners have: each share of theirs with its sum and its moment about the place, so that nothing else changes.
            /// </summary>
            public List<(Vec3 At, double Force)> Carry(List<(Vec3 At, double Force)> pressing, double[] push)
            {
                var over = pressing.Where(p => Under(p.At)).ToList();
                var given = new double[over.Count];
                for (int round = 0; round < 4; round++)
                    for (int i = 0; i < over.Count; i++)
                    {
                        double left = over[i].Force - given[i];
                        if (!(left > 1e-9 * over[i].Force)) continue;
                        if (Shares(Flat(over[i].At), push) is not { } share) continue;
                        double most = share.Max(), sum = 0;
                        for (int k = 0; k < push.Length; k++) sum += push[k] * share[k];
                        double take = Math.Min(1 / most, left / sum);
                        for (int k = 0; k < push.Length; k++) push[k] *= Math.Max(0, 1 - take * share[k]);
                        given[i] += take * sum;
                    }

                return over.Select((p, i) => (Foot(p.At), given[i])).Where(p => p.Item2 > 0).ToList();
            }

            /// <summary>
            /// How much of each corner's push goes under a place, to one another, for no moment about it: as even as can be, none of it less than
            /// nought (the corners that would be are left out, the far ones of a load over an edge). Null where the corners cannot.
            /// </summary>
            private double[]? Shares((double U, double V) at, double[] push)
            {
                var share = new double[push.Length];
                var kept = push.Select(p => p > 0).ToArray();
                for (int turn = 0; turn < push.Length; turn++)
                {
                    double uu = 0, uv = 0, vv = 0, mu = 0, mv = 0;
                    for (int k = 0; k < push.Length; k++)
                    {
                        if (!kept[k]) continue;
                        double u = _corners[k].U - at.U, v = _corners[k].V - at.V;
                        (uu, uv, vv, mu, mv) = (uu + push[k] * u * u, uv + push[k] * u * v, vv + push[k] * v * v, mu + push[k] * u, mv + push[k] * v);
                    }

                    double soft = 1e-9 * (uu + vv);
                    (uu, vv) = (uu + soft, vv + soft);
                    double det = uu * vv - uv * uv, bu = 0, bv = 0;
                    if (det > 0) (bu, bv) = ((uv * mv - vv * mu) / det, (uv * mu - uu * mv) / det);
                    int least = -1;
                    double sum = 0, offU = 0, offV = 0;
                    for (int k = 0; k < push.Length; k++)
                    {
                        double u = _corners[k].U - at.U, v = _corners[k].V - at.V;
                        share[k] = kept[k] ? 1 + bu * u + bv * v : 0;
                        if (share[k] < -1e-9 && (least < 0 || share[k] < share[least])) least = k;
                        (sum, offU, offV) = (sum + push[k] * share[k], offU + push[k] * share[k] * u, offV + push[k] * share[k] * v);
                    }

                    if (least >= 0)
                    {
                        kept[least] = false;
                        continue;
                    }

                    // (half a millimetre past an edge is still over it)
                    return sum > 0 && Math.Sqrt(offU * offU + offV * offV) < 1e-3 * sum ? share : null;
                }

                return null;
            }
        }
    }
}
