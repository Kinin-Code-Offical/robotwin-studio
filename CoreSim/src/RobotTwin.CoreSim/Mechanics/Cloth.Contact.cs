using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-temas] A cloth's contact inside its own implicit step. What comes into a surface is held by a spring there, solved with the sheet's own: the whole sheet is
    /// stopped by it. A particle put out of the surface after the solve stretched a steel sheet's cell by a tenth, hundreds of joules from nowhere, and one in four of
    /// the stiff sheets let fall went to infinity as it landed.
    /// </summary>
    public sealed partial class ClothSheet
    {
        /// <summary>A particle, or a triangle by its three particles' mean, touching a body or the ground; or two of its own particles.</summary>
        private struct Touch
        {
            public int A, B, C;             // B below 0: the one particle; C below −1: A against B
            public SceneBody? Body;         // null: the ground
            public Vec3 Out, At;            // the way out of the surface, and where
            public double Deep, Inside;     // how far it came in over the substep to where it is now (less than nothing: a gap), and all it is in
            public double Sunk;             // what its spring was strained into the surface before the substep
            public double Gone;             // how far it went since its plane was last looked at
            public Vec3 Slid, Held;         // its way along the surface over the substep; what its grip was strained before it
            public double K, Ks, Kt, Press; // the spring's stiffness into the surface, along it while it holds, along it now, and its force
            public int On;                  // which of the bodies that can go it is on; −1: none
            public Vec3 Arm;                // from that body's middle
            public bool Grips, Off, Later;  // it holds its place along the surface; it does not press; it only just came in, and is held from the next substep on
            public ContactProperties Pair;

            public readonly bool Self => C < -1;
            public readonly double Strain => Math.Max(0, Deep);

            /// <summary>Its force on the body (N).</summary>
            public readonly Vec3 Push => (Grips ? Held + Slid : Slid) * Kt - Out * (K * Strain);

            /// <summary>What its springs answer a way with.</summary>
            public readonly Vec3 Against(Vec3 way) => way * Kt + Out * ((K - Kt) * Out.Dot(way));

            /// <summary>What each of its particles has of its way, and takes of its push: a triangle's by where in it the two meet.</summary>
            public Vec3 Shares;
        }

        private const double Stiff = 100;   // the contact spring against the particle's own m/h²
        private const int Usual = 5, Passes = 10;   // the solves a substep takes at most; those past the usual ones only while it is far from its balance
        private const int Shaped = 4;   // the passes that look at the surfaces and the slip again; then each touch keeps its plane
        private const double Unbalanced = 1e-3;   // what a substep may leave out of balance, of the energy its own weight puts into it
        private const double Spare = 1e-4;   // the work what is left out of balance may do over a substep, of what its weight does over it
        private const double Moves = 0.025;   // or of twice its inertia's energy
        private const double Fine = 0.02;   // and what of that a solve may leave

        private bool _settled = true;   // whether the last substep's passes came to an end of their own
        private double _slipped;   // what the touches that let go of their place in the last pass held back and no longer do, as an energy (J): the balance is yet to see it
        private readonly List<Touch> _kept = new List<Touch>();
        private Touch[] _touches = new Touch[16];
        private int _touchCount;
        private readonly Dictionary<(int, int, SceneBody?), int> _touchAt = new Dictionary<(int, int, SceneBody?), int>();

        private Span<Touch> Touches => _touches.AsSpan(0, _touchCount);

        /// <summary>The passes its last substep took: two, the second only a look, while what it touches stays the same.</summary>
        public int LastPasses { get; private set; }

        /// <summary>
        /// The substep's solve with what it touches: first with what it touched in the last one; while the answer leaves the sheet out of balance (it turned, another
        /// particle came into a surface, one was pulled on, one began or ceased to slide), again from there. Each goes only as far as lowers the substep's energy (its
        /// inertia's, its springs' and its touches'): cut short it can lose some, never gain.
        /// </summary>
        private void Settle(PhysicsScene scene, double h, double share)
        {
            double invH2 = 1 / (h * h), start = 0, weight = Mass * Math.Max(1, scene.Gravity.LengthSquared) * h * h;
            _solveFrom = 0;
            double going = 0;
            for (int k = 0; k < _p.Length; k++) going += _m[k] * _v[k].LengthSquared;
            _spare = Spare * Math.Sqrt(going * weight);
            Free(h);   // Mechanics/Cloth.Bodies.cs
            Keep(scene, h);
            Gather(h);   // Mechanics/Cloth.Near.cs
            Bear(scene, h);
            double sheet = Linearise(invH2);
            for (int k = 0, n = _p.Length; k < n; k++)
            {
                var goes = _pinned[k] ? Vec3.Zero : _v[k] * h - (_p[k] - _x[k]);
                (_goes[k], _goes[n + k], _goes[2 * n + k]) = (goes.X, goes.Y, goes.Z);
            }

            for (int pass = 1; ; pass++)
            {
                LastPasses = pass;
                Stiffen(invH2);
                double all = sheet + Held(0) + Swerved(0, invH2);
                if (pass == 1) start = all;
                double most = pass < Shaped ? Math.Max(start, all) : all;   // touches that open and close: a full step on, as long as nothing is gained over the substep
                double slope = TakeOut(invH2), by = 1;
                LineariseTouches();
                double off = RightSide();
                if (pass > 1 && _slipped <= Unbalanced * weight && (!_restless || pass > Usual) && Math.Abs(_work) < _spare + Moves * _inert && off < (pass > Usual ? 10 : 1) * Unbalanced * (weight + _inert)) break;
                Solve(pass == 1 ? 0 : Fine * Unbalanced * (weight + _inert), pass == 1);   // Mechanics/Cloth.Solve.cs
                GoAlong();
                Array.Copy(_p, _from, _p.Length);
                for (int a = 0; a < 3; a++) slope += Dot(_force, a * _run + _pad, _cx, a * _p.Length, _p.Length);

                for (int cut = 0; ; cut++)
                {
                    for (int k = 0; k < _p.Length; k++) _p[k] = _from[k] + Went(k) * by;
                    sheet = Linearise(invH2);
                    double more = sheet + Held(by) + Swerved(by, invH2) - all;
                    if (more <= most - all + 1e-4 * by * slope + 1e-10 * all || cut == 12) break;
                    double least = more > by * slope ? -slope * by * by / (2 * (more - by * slope)) : 0;   // the lowest point of the parabola through them
                    by = Math.Max(0.1 * by, Math.Min(0.5 * by, least));
                }

                Load(pass, by);
                Find(scene, h, pass);
                _settled = pass < Passes;
                if (!_settled) break;
            }

            foreach (var l in _loose) (l.Speed, l.Spin) = (l.Way / h, l.Turn / h);
            foreach (var l in _loose) l.Count = 0;
            foreach (ref readonly var t in Touches)
                if (t.Press > 0 && t.On >= 0) _loose[t.On].Count++;
                else if (t.Press > 0 && t.Body is { IsStatic: false } b)
                {
                    b.AddForceAtPoint(t.Push * share, t.At);
                    Leans(b, t.Push * share, (t.At - b.Position).Cross(t.Push * share));
                    Pushed(b, t.Push * share);
                }

            // [kumas-hiz] a body that can go gets what the way it went in the solve comes of, not the touches' springs: where they never settled (a rubber sheet on its edge
            // along a box's) the last ones pushed with thousands of newtons nothing had answered to, and threw a box of a kilogram metres high
            foreach (var l in _loose)
            {
                if (l.Count == 0) continue;
                var (f, turn) = Without(l, invH2);
                l.Body.AddForce(f * -share);
                l.Body.AddTorque(turn * -share);
                Leans(l.Body, f * -share, turn * -share);
                Pushed(l.Body, f * -share);
            }

            void Pushed(SceneBody b, Vec3 push) => _pushed[b] = (b.Velocity, _pushed.TryGetValue(b, out var so) ? so.Force + push : push);
        }

        /// <summary>
        /// What pressed on it in the last substep, where it would be now. [kumas-uyku] Each spring goes on with the push it had: from nothing, a cloth that hung over a table's
        /// edge sank by some micrometres in every substep to be borne, was put out again and strained by it, and never stopped quivering.
        /// </summary>
        private void Keep(PhysicsScene scene, double h)
        {
            _kept.Clear();
            foreach (ref readonly var t in Touches)
                if ((t.Press > 0 || t.Deep > 0) && (t.Body == null ? scene.GroundEnabled : _near.Contains(t.Body)) && !(t.B < 0 && _pinned[t.A]))
                {
                    var k = t;
                    k.Held = !t.Grips ? Vec3.Zero : t.Held + t.Slid;
                    k.Sunk = _settled && t.K > 0 ? t.Press / t.K : 0;   // (touches that never settled pressed with what nothing answered to)
                    k.On = LooseAt(k.Body);
                    k.Off = k.Later = false;
                    if (Look(scene, ref k, h)) _kept.Add(k);
                }

            Take();
        }

        private void Take()
        {
            _touchCount = 0;
            _touchAt.Clear();
            foreach (var t in _kept) Hold(t);
        }

        private void Hold(in Touch t)
        {
            if (_touchCount == _touches.Length) Array.Resize(ref _touches, 2 * _touchCount);
            _touchAt[(t.A, t.C, t.Body)] = _touchCount;
            _touches[_touchCount++] = t;
        }

        /// <summary>Where a touch is now (at _p): false when there is no surface there any more.</summary>
        private bool Look(PhysicsScene scene, ref Touch t, double h)
        {
            double r = CollisionRadius, inside;
            Vec3 nrm, surface;
            if (t.Self)
            {
                var apart = _p[t.A] - _p[t.B];
                double l = apart.Length;
                if (l < 1e-12) return false;
                inside = 2 * SelfRadius - l;
                t.Shares = Whole;
                Place(ref t, _p[t.A], apart / l, inside, _p[t.A] - _x[t.A] - (_p[t.B] - _x[t.B]));
                return true;
            }

            if (t.B < 0)
            {
                var p = _p[t.A];
                if (t.Body == null)
                {
                    nrm = scene.GroundNormal(p.X, p.Y);
                    inside = scene.GroundHeight(p.X, p.Y) + r - p.Z;
                    surface = Vec3.Zero;
                }
                else
                {
                    var b = t.Body;
                    var local = b.Orientation.InverseRotate(p - b.Position);
                    if (!b.SignedDistanceSolid(b.WireShape!, local, 4 * r + 0.01, out double d, out var nl)) return false;
                    if (d < 0)
                    {
                        // [kumas-yuz] with its middle in the body it goes out by the face it came in at: the nearest was the underside for a sheet that a box's side stood in
                        // by the floor, and the sheet jacked the box up
                        var from = b.Orientation.InverseRotate(_x[t.A] - b.Position);
                        if (b.SignedDistanceSolid(b.WireShape!, from, 4 * r + 0.01, out double off, out var face) && off > 0 && off + face.Dot(local - from) is < 0 and var deep) (d, nl) = (deep, face);
                    }

                    nrm = b.Orientation.Rotate(nl);
                    inside = r - d;
                    surface = Carried(b, p, h);
                }

                t.Shares = Whole;
                Place(ref t, p, nrm, inside, _p[t.A] - _x[t.A] - surface);
                if (t.On >= 0) t.Deep = t.Sunk + nrm.Dot(surface - p + _x[t.A]) + Math.Min(0, inside + nrm.Dot(p - _x[t.A] - _v[t.A] * h));
                return true;
            }

            var body = t.Body!;
            double about = 0.1 * r;   // one that is only just out is still there
            if (Into(body, t.A, t.B, t.C, r + about, out var meets) is not { } push) return false;
            nrm = push / push.Length;
            inside = push.Length - about;
            // [kumas-kenar] one that bears stays until it bears no more: let go whenever a corner was as deep, the row past a table's edge fell for a step, was caught and let go
            // again, and a cloth that reached a little over the edge quivered at 12–20 mm/s for ever
            if (!(t.Press > 0) && (AtCorner(body, t.A, r) >= inside - 0.02 * r || AtCorner(body, t.B, r) >= inside - 0.02 * r || AtCorner(body, t.C, r) >= inside - 0.02 * r)) return false;
            // [kumas-nokta] it is pushed where the two meet: in the triangle's middle, one whose corner lay over a table's corner rocked about that middle for ever
            t.Shares = meets.Shares;
            inside = meets.Deep - about;
            var at = Of(_p, t);
            surface = Carried(body, at, h);
            // [kumas-uyku] how far that point came in, which is what its springs push out: taken from its fastest corner, one that rocked on a table's edge was thrown up at
            // each touch by more than it had come down with, and a cloth over a box never came to rest
            var moved = at - Of(_x, t) - surface;
            Place(ref t, at, nrm, inside, moved);
            // a body that can go is yet to make its way: what there is between them is where both would be, gone on as they went
            if (t.On >= 0) t.Deep = t.Sunk - nrm.Dot(moved) + Math.Min(0, inside + nrm.Dot(moved + surface - Of(_v, t) * h));
            return true;
        }

        private static readonly Vec3 Whole = new Vec3(1, 0, 0);

        /// <summary>A triangle's particles' values where it is touched.</summary>
        private static Vec3 Of(Vec3[] v, in Touch t) => v[t.A] * t.Shares.X + v[t.B] * t.Shares.Y + v[t.C] * t.Shares.Z;

        /// <summary>How far one of a triangle's particles is in: on a flat face the triangle is in no further, and the particle's own touch holds it.</summary>
        private double AtCorner(SceneBody body, int k, double r) =>
            body.SignedDistanceSolid(body.WireShape!, body.Orientation.InverseRotate(_p[k] - body.Position), 2 * r, out double d, out _) ? r - d : double.NegativeInfinity;

        private static void Place(ref Touch t, Vec3 at, Vec3 nrm, double inside, Vec3 moved)
        {
            double along = nrm.Dot(moved);
            (t.At, t.Out, t.Inside, t.Deep, t.Slid, t.Gone) = (at, nrm, inside, t.Sunk + Math.Min(inside, -along), moved - nrm * along, 0);
            t.Held -= nrm * nrm.Dot(t.Held);
        }

        /// <summary>The least move out of a body for one of its triangles; null when they do not touch.</summary>
        private Vec3? Into(SceneBody body, int a, int b, int c, double r, out (Vec3 Shares, double Deep) meets)
        {
            Vec3 la = body.Orientation.InverseRotate(_p[a] - body.Position), lb = body.Orientation.InverseRotate(_p[b] - body.Position), lc = body.Orientation.InverseRotate(_p[c] - body.Position);
            meets = default;
            if (Into(body, la, lb, lc, r, out var solid) is not { } push) return null;
            meets = Meets(solid!, la, lb, lc, body.Orientation.InverseRotate(push), r);
            return push;
        }

        /// <summary>The same with the triangle in the body's own frame.</summary>
        private static Vec3? Into(SceneBody body, Vec3 la, Vec3 lb, Vec3 lc, double r, out CollisionShape? solid)
        {
            Vec3? local = null;
            solid = body.WireShape;
            if (body.Pieces is { Length: > 0 } pieces)
            {
                foreach (var piece in pieces)
                    if (TrianglePush(piece, la, lb, lc, r) is { } q && (local == null || q.LengthSquared > local.Value.LengthSquared)) (local, solid) = (q, piece);
            }
            else
            {
                local = TrianglePush(body.WireShape!, la, lb, lc, r);
            }

            return local is { } l && l.LengthSquared > 1e-24 ? body.Orientation.Rotate(l) : (Vec3?)null;
        }

        /// <summary>What the touches' springs hold (J), <paramref name="by"/> of the solve's way on.</summary>
        private double Held(double by)
        {
            double e = 0;
            foreach (ref readonly var t in Touches)
            {
                if (t.Later) continue;
                var way = by > 0 ? Slips(t) * by : Vec3.Zero;
                double into = Math.Max(0, t.Deep - t.Out.Dot(way));
                var slid = (t.Grips ? t.Held + t.Slid : t.Slid) + way - t.Out * t.Out.Dot(way);
                e += 0.5 * (t.K * into * into + t.Kt * slid.LengthSquared);
            }

            return e;
        }

        /// <summary>The springs' forces after a solve; one that would pull lets go.</summary>
        private void Load(int pass, double by)
        {
            _slipped = 0;
            foreach (var l in _loose) (l.Way, l.Turn) = (l.Way + l.By * by, l.Turn + l.ByTurn * by);
            var all = Touches;
            for (int i = 0; i < all.Length; i++)
            {
                ref var t = ref all[i];
                var way = Slips(t) * by;
                double back = t.Out.Dot(way);
                (t.At, t.Inside, t.Deep, t.Slid) = (t.At + way, t.Inside - back, t.Deep - back, t.Slid + way - t.Out * back);
                t.Gone += way.Length;
                t.Press = t.Off ? 0 : t.K * t.Strain;
                if (t.Press <= 0)
                {
                    (t.Off, t.Grips, t.Kt, t.Held, t.Press) = (true, false, 0, Vec3.Zero, 0);
                }
                else if (pass < Shaped)
                {
                    double far = t.Slid.Length, most = t.Pair.KineticFriction * t.Press;
                    if (t.Grips)
                    {
                        double held = t.Ks * (t.Held + t.Slid).Length;
                        if (held > t.Pair.StaticFriction * t.Press)
                        {
                            (t.Grips, t.Kt, t.Held) = (false, far > 0 ? Math.Min(t.Ks, most / far) : 0, Vec3.Zero);
                            _slipped += (held - most) * (held - most) / _heavy[t.A];
                        }
                    }
                    else if (most >= t.Ks * far) (t.Grips, t.Kt, t.Held) = (true, t.Ks, Vec3.Zero);
                    else t.Kt = most / far;
                }
            }
        }

        /// <summary>How far a touch went in the last solve.</summary>
        private Vec3 Slips(in Touch t) => t.On < 0 ? Went(t) : Went(t) - _loose[t.On].By - _loose[t.On].ByTurn.Cross(t.Arm);

        private Vec3 Went(in Touch t)
        {
            var w = Went(t.A);
            return t.B < 0 ? w : t.Self ? w - Went(t.B) : w * t.Shares.X + Went(t.B) * t.Shares.Y + Went(t.C) * t.Shares.Z;
        }

        private Vec3 Went(int k) => _pinned[k] ? Vec3.Zero : new Vec3(_cx[k], _cx[_x.Length + k], _cx[2 * _x.Length + k]);

        /// <summary>What it touches where the solve left it.</summary>
        private void Find(PhysicsScene scene, double h, int pass)
        {
            var all = Touches;
            double r = CollisionRadius, slight = 0.02 * r;
            bool again = false;
            for (int i = 0; i < all.Length; i++)
            {
                ref var t = ref all[i];
                if (pass < Shaped && t.Gone > 0.1 * r) Look(scene, ref t, h);
                if (t.Later ? t.Deep > slight : t.Deep > 0) t.Off = t.Later = false;
            }

            if (Strayed()) GatherPlates();
            int n = _p.Length;
            if (_local.Length < n * _near.Count) _local = new Vec3[n * _near.Count];
            for (int k = 0; k < n; k++)
            {
                _on[k] = default;
                for (int i = 0; i < _near.Count; i++) _local[i * n + k] = _near[i].Orientation.InverseRotate(_p[k] - _near[i].Position);
                if (_pinned[k]) continue;
                if (scene.GroundEnabled && scene.GroundHeight(_p[k].X, _p[k].Y) + r > _p[k].Z) again |= Add(scene, k, -1, -1, null, h, slight);
                for (int i = 0; i < _near.Count; i++)
                {
                    var b = _near[i];
                    var shape = b.WireShape!;
                    var local = _local[i * n + k];
                    if (local.LengthSquared > (shape.BoundingRadius + r) * (shape.BoundingRadius + r)) continue;
                    if (!b.SignedDistanceSolid(shape, local, r, out double d, out var nl) || !(d < r)) continue;
                    if (!Hollow(b, shape)) _on[k] = (b, nl);
                    again |= Add(scene, k, -1, -1, b, h, slight);
                }
            }

            if (again) return;   // the triangles and its own folds once its particles are held
            FindSelf(scene, h, slight);
            for (int i = 0; i < _plateCount; i++)
            {
                var (a, b, c, by) = _plates[i];
                var body = _near[by];
                Vec3 la = _local[by * n + a], lb = _local[by * n + b], lc = _local[by * n + c];
                if (Beside(body, la, lb, lc, r)) continue;
                // on one flat face of a body that is nowhere hollow a triangle is in no further than its deepest particle, which has its own touch
                var (one, face) = _on[a];
                if (one == body && _on[b].Body == body && _on[c].Body == body && face.Dot(_on[b].Face) > 1 - 1e-12 && face.Dot(_on[c].Face) > 1 - 1e-12) continue;
                if (_touchAt.ContainsKey((a, c, body)) || Into(body, la, lb, lc, r, out _) is not { } push || push.LengthSquared < slight * slight) continue;
                Add(scene, a, b, c, body, h, slight);
            }
        }

        /// <summary>The whole of a triangle on the far side of one of a box's faces: most of those near it are, and nothing else needs to be asked of them.</summary>
        private static bool Beside(SceneBody body, Vec3 a, Vec3 b, Vec3 c, double r)
        {
            var shape = body.WireShape!;
            if (shape.Kind != ShapeKind.Box || body.Pieces is { Length: > 0 }) return false;
            var e = shape.HalfExtents;
            return Off(a.X, b.X, c.X, e.X) || Off(a.Y, b.Y, c.Y, e.Y) || Off(a.Z, b.Z, c.Z, e.Z);

            bool Off(double a, double b, double c, double e) => Math.Min(a, Math.Min(b, c)) - r >= e || Math.Max(a, Math.Max(b, c)) + r <= -e;
        }

        /// <summary>Its own particles keep apart: two further than two grid steps apart along it stay a cell's width apart.</summary>
        private void FindSelf(PhysicsScene scene, double h, double slight)
        {
            double cell = 2 * SelfRadius;
            if (!(cell > 0)) return;
            GatherPairs();
            foreach (var (a, b) in _pairs)
                if ((_p[b] - _p[a]).LengthSquared < cell * cell && !(_pinned[a] && _pinned[b])) Add(scene, a, b, -2 - b, null, h, slight);
        }

        /// <summary>A new touch; true when it came in far enough to be solved for at once (a slighter one is held from the next substep on).</summary>
        private bool Add(PhysicsScene scene, int a, int b, int c, SceneBody? body, double h, double slight)
        {
            if (_touchAt.ContainsKey((a, c, body))) return false;
            var t = new Touch { On = LooseAt(body), A = a, B = b, C = c, Body = body, Pair = Materials.Pair(Material, c < -1 ? Material : body == null ? scene.GroundMaterial : body.Material) };
            if (!Look(scene, ref t, h)) return false;
            Hold(t);
            ref var it = ref _touches[_touchCount - 1];
            it.Off = it.Later = t.Deep <= slight;
            return !it.Off;
        }

        /// <summary>The touches' part of the system: their pushes and stiffness at each particle.</summary>
        private void LineariseTouches()
        {
            _work = 0;
            foreach (var l in _loose)
                if (l.Count > 0) _work -= l.F.Dot(l.Way) + l.T.Dot(l.Turn);
            _pressCount = 0;
            if (_presses.Length < _touchCount) _presses = new Press[_touches.Length];
            foreach (ref readonly var t in Touches)
            {
                if (t.Off) continue;
                _presses[_pressCount++] = new Press { A = t.A, B = t.B, C = t.C, On = t.On, Shares = t.Shares, Kt = t.Kt, Kn = t.K - t.Kt, Out = t.Out, Arm = t.Arm };
                var push = t.Push;
                if (t.On >= 0)
                {
                    // the body's own way with the cloth where it is
                    var l = _loose[t.On];
                    var taken = t.Against(l.First + l.FirstTurn.Cross(t.Arm));
                    push -= taken;
                    var way = _p[t.A] - _x[t.A];
                    if (t.B >= 0) way = Of(_p, t) - Of(_x, t);
                    _work += taken.Dot(way);
                }

                On(t.A, t, push, t.Shares.X);
                if (t.B < 0) continue;
                On(t.B, t, push, t.Self ? -1 : t.Shares.Y);
                if (!t.Self) On(t.C, t, push, t.Shares.Z);
            }

            void On(int k, in Touch t, Vec3 push, double w)
            {
                int at = _pad + k, m = _run;
                double along = t.Kt * w * w, into = (t.K - t.Kt) * w * w;
                push *= w;
                var o = t.Out;
                _force[at] += push.X;
                _force[at + m] += push.Y;
                _force[at + 2 * m] += push.Z;
                _stiff[at] += along + into * o.X * o.X;
                _stiff[at + m] += along + into * o.Y * o.Y;
                _stiff[at + 2 * m] += along + into * o.Z * o.Z;
                _stiff[at + 3 * m] += into * o.X * o.Y;
                _stiff[at + 4 * m] += into * o.X * o.Z;
                _stiff[at + 5 * m] += into * o.Y * o.Z;
            }
        }

        /// <summary>What a multiplication needs of a touch that presses: gone through at every iteration, the touches themselves took longer to read than to work out.</summary>
        private struct Press
        {
            public int A, B, C, On;
            public double Kt, Kn;
            public Vec3 Out, Arm, Shares;

            public readonly Vec3 Against(Vec3 way) => way * Kt + Out * (Kn * Out.Dot(way));
        }

        private Press[] _presses = new Press[16];
        private int _pressCount;

        /// <summary>q += the touches' stiffness on d.</summary>
        private void MultiplyTouches(double[] d, double[] q)
        {
            int x = _pad, y = _run + _pad, z = 2 * _run + _pad;
            foreach (var l in _loose) (l.F, l.T) = (Vec3.Zero, Vec3.Zero);
            var all = _presses.AsSpan(0, _pressCount);
            foreach (ref readonly var t in all)
            {
                var s = new Vec3(d[x + t.A], d[y + t.A], d[z + t.A]);
                if (t.C < -1) s -= new Vec3(d[x + t.B], d[y + t.B], d[z + t.B]);
                else if (t.B >= 0) s = s * t.Shares.X + new Vec3(d[x + t.B], d[y + t.B], d[z + t.B]) * t.Shares.Y + new Vec3(d[x + t.C], d[y + t.C], d[z + t.C]) * t.Shares.Z;
                var f = t.Against(s);
                if (t.On >= 0)
                {
                    _loose[t.On].F += f;
                    _loose[t.On].T += t.Arm.Cross(f);
                }

                All(t, f);
            }

            if (_loose.Count == 0) return;
            foreach (var l in _loose)
                if (l.Count > 0) (l.F, l.T) = Give(l);
            foreach (ref readonly var t in all)
                if (t.On >= 0) All(t, t.Against(_loose[t.On].F + _loose[t.On].T.Cross(t.Arm)) * -1);

            void All(in Press t, Vec3 f)
            {
                Put(t.A, f * t.Shares.X);
                if (t.B < 0) return;
                Put(t.B, f * (t.C < -1 ? -1 : t.Shares.Y));
                if (t.C >= 0) Put(t.C, f * t.Shares.Z);

                void Put(int k, Vec3 f)
                {
                    q[x + k] += f.X;
                    q[y + k] += f.Y;
                    q[z + k] += f.Z;
                }
            }
        }

        /// <summary>The time a particle's stiffest springs answer in (s): moved out of a surface faster than that, it squeezes a steel sheet as nothing real could.</summary>
        private double Settles => Math.Min(Dx / Math.Sqrt(Stiffness.StretchU / Stiffness.Areal), Dy / Math.Sqrt(Stiffness.StretchV / Stiffness.Areal));

        /// <summary>
        /// [kumas-zemin] What it is in a surface already is undone in place and gives no speed, no faster than bodies are: a curtain hung 10 cm into the floor was thrown out
        /// of it at 100 m/s. A loose sheet comes out whole, as a body does: its lowest rows alone would be pushed up into the rest of it.
        /// </summary>
        private void ComeOut(double speed, double h)
        {
            double most = speed * Math.Min(h, Settles), slop = 0.02 * CollisionRadius;   // (left in by a hair, what it touches stays touched)
            if (_low.Length != _x.Length) (_low, _high) = (new Vec3[_x.Length], new Vec3[_x.Length]);
            Array.Clear(_low, 0, _low.Length);
            Array.Clear(_high, 0, _high.Length);
            foreach (ref readonly var t in Touches)
            {
                if (!(t.Inside > slop)) continue;
                var out1 = t.Out * Math.Min(t.Inside - slop, most);
                if (t.Self)
                {
                    double half = _pinned[t.A] || _pinned[t.B] ? 1 : 0.5;
                    Ask(t.A, out1 * half);
                    Ask(t.B, -out1 * half);
                    continue;
                }

                if (t.B < 0)
                {
                    Ask(t.A, out1);
                    continue;
                }

                out1 /= t.Shares.LengthSquared;   // the least that takes the point where it is touched so far
                Ask(t.A, out1 * t.Shares.X);
                Ask(t.B, out1 * t.Shares.Y);
                Ask(t.C, out1 * t.Shares.Z);
            }

            for (int k = 0; k < _x.Length; k++) _x[k] += _low[k] + _high[k];
            Vec3 lo = Vec3.Zero, hi = Vec3.Zero;
            _lifted.Clear();
            foreach (ref readonly var t in Touches)
            {
                if (!(t.Inside > slop) || t.Self) continue;
                var gone = t.B < 0 ? Gone(t.A) : Gone(t.A) * t.Shares.X + Gone(t.B) * t.Shares.Y + Gone(t.C) * t.Shares.Z;
                double by = Math.Min(t.Inside - slop, most), left = by - t.Out.Dot(gone);
                if (left > 1e-9 && t.Body is { IsStatic: false } b)
                {
                    // [kumas-temas] something behind the cloth holds it: the body gives way (a cup let fall on a tablecloth went through it and stood on the table)
                    _lifted.TryGetValue(b, out var at);
                    _lifted[b] = (Vec3.Min(at.Low, t.Out * -left), Vec3.Max(at.High, t.Out * -left));
                }

                var still = t.Out * (t.Inside - by);
                (lo, hi) = (Vec3.Min(lo, still), Vec3.Max(hi, still));
            }

            foreach (var (b, (low, high)) in _lifted)
                if (b.Goes) b.Position += low + high;

            var way = lo + hi;
            double far = way.Length;
            if (far <= CollisionRadius || Torn > 0 || Array.IndexOf(_pinned, true) >= 0) return;
            way *= Math.Min(1, speed * h / far);
            for (int k = 0; k < _x.Length; k++) _x[k] += way;

            Vec3 Gone(int k) => _low[k] + _high[k];

            void Ask(int k, Vec3 way1)
            {
                if (!_pinned[k]) (_low[k], _high[k]) = (Vec3.Min(_low[k], way1), Vec3.Max(_high[k], way1));
            }
        }

        private Vec3[] _low = Array.Empty<Vec3>(), _high = Array.Empty<Vec3>();   // the furthest each particle is asked out of what it is in, each way
        private readonly Dictionary<SceneBody, (Vec3 Low, Vec3 High)> _lifted = new Dictionary<SceneBody, (Vec3, Vec3)>();
    }
}
