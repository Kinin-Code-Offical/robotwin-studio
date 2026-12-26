using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-govde] What moves in the liquid is solved with it. To the pressure a body was a wall that went its way whatever pushed it: water met by a piston was
    /// set going at the piston's full speed, the piston was given all of that momentum only afterwards, and one lighter than its water was thrown back faster than
    /// it came. Here each round of the pressure moves the body by what it has pushed it so far (welded parts as one), and the coarse nodes' equations hold its
    /// six motions too. The liquid then gives a body no more than it takes to go on together, and the body gets all of it in the same step.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>One rigid body, or several welded into one, that the liquid can push along.</summary>
        private sealed class Mover
        {
            public readonly List<SceneBody> Parts = new List<SceneBody>();
            public readonly List<int> Slots = new List<int>();   // the particles' slots on it
            public double Mass;
            public Mat3 Inertia, Inverse;
            public Vec3 Centre;                // where its centre is going to be by its speed
            public bool Gives;                 // what else moves it is known: it gives way
            public Vec3 Speed, Turning;        // at the step's start
            public Vec3 Other, OtherTurn;      // what all but the liquid speeds it up by (m/s², rad/s²)
            public Vec3 Had, HadTurn;          // what the liquid did in its last step
            public Vec3 Drawn, DrawnTurn;      // of that, what its surface and its viscosity did, found only after the pressure
            public Vec3 Pressed, PressedTurn;  // what the pressure has given it in this step so far (N·s, N·m·s)
            public Vec3 HeldBy, HeldTurn;      // what its contacts gave it then (N, N·m)
            public Vec3 Kept, KeptTurn;        // and what they have given it in this step so far (N·s, N·m·s)
            public Vec3 Round, RoundTurn;    // of that, in this substep's rounds so far
            public Vec3 V, W;                  // the speed the pushes so far bring it to over what it had
            public Mat3 Root;                  // of its inverse inertia
            public int Holds, Floor;           // the ways its contacts hold it now, and how many bodies there are from it down to what stands by itself
            public readonly Vec3[] HoldA = new Vec3[6], HoldB = new Vec3[6];
            public Vec3 Gain, Spin;            // speed it gained in this step
            public Vec3 Went, Turned;          // how far it is from where its speed at the start would have it
            public Vec3 Move, Turn;            // of that, in this substep
            public readonly double[] Water = new double[36];   // what goes along with it
            public double Per;                 // of that, for each m² of it
            public readonly List<int> Nodes = new List<int>();  // the coarse nodes it is felt at, and by how much a move of it presses the liquid there
            public double[] Presses = new double[6 * 32];
        }

        /// <summary>Whether what moves in it is solved with it: one kept free of divergence works its walls' shares into its own pressures.</summary>
        private bool GivesWay => !DivergenceFree;

        private readonly List<Mover> _movers = new List<Mover>();
        private int _moving;                                  // how many of them are in use
        private int[] _moverOf = Array.Empty<int>();          // by near body (−1: it does not give way)
        private (Vec3 X, Quat Q)[] _free = Array.Empty<(Vec3, Quat)>();   // where each near body would be by its speed
        private readonly Dictionary<SceneBody, int> _moverBy = new Dictionary<SceneBody, int>();
        private readonly Dictionary<SceneBody, Before> _before = new Dictionary<SceneBody, Before>(), _beforeNext = new Dictionary<SceneBody, Before>();

        /// <summary>A mover as the last step left it: its speed then, what the liquid gave it and what else sped it up.</summary>
        private struct Before
        {
            public Vec3 Speed, Turning, Push, Twist, Other, OtherTurn, Had, HadTurn, Pull, PullTwist, Drawn, DrawnTurn;
            public double Over;
            public int Of;       // how many parts
            public bool Known;   // Other to HadTurn, Drawn and DrawnTurn are those of the step before it
        }

        /// <summary>Finds what near the liquid can give way, and what else pushes it: its change of speed over the last step less the liquid's own push.</summary>
        private void FindMovers(PhysicsScene scene)
        {
            _moving = 0;
            _moverBy.Clear();
            if (_moverOf.Length < _near.Count) (_moverOf, _free) = (new int[2 * _near.Count], new (Vec3, Quat)[2 * _near.Count]);
            for (int b = 0; b < _near.Count; b++)
            {
                _moverOf[b] = -1;
                var body = _near[b];
                if (body.IsStatic || body.IsKinematic) continue;
                if (_moverBy.TryGetValue(body, out int had))
                {
                    _moverOf[b] = had;
                    continue;
                }

                if (_moving == _movers.Count) _movers.Add(new Mover());
                var m = _movers[_moving];
                m.Parts.Clear();
                m.Slots.Clear();
                if (!scene.RideWith(body, m.Parts)) continue;
                foreach (var part in m.Parts) _moverBy[part] = _moving;
                _moverOf[b] = _moving++;
                Weigh(m);
                m.Gives = false;
                m.Holds = 0;
                m.HeldBy = m.HeldTurn = m.Kept = m.KeptTurn = m.Pressed = m.PressedTurn = m.V = m.W = Vec3.Zero;
                m.Gain = m.Spin = m.Went = m.Turned = m.Move = m.Turn = Vec3.Zero;
            }

            FindSupports(scene);
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                m.Gives = true;
                m.Other = scene.Gravity;   // of one not met before nothing else is known
                m.OtherTurn = m.Had = m.HadTurn = m.Drawn = m.DrawnTurn = Vec3.Zero;
                if (!_before.TryGetValue(m.Parts[0], out var was) || was.Over <= 0 || was.Of != m.Parts.Count) continue;   // (welded or broken off since: another body)
                Vec3 had = was.Push / m.Mass, hadTurn = m.Inverse * was.Twist, drawn = was.Pull / m.Mass, drawnTurn = m.Inverse * was.PullTwist;
                Vec3 other = (m.Speed - was.Speed) / was.Over - had - m.HeldBy / m.Mass, turn = (m.Turning - was.Turning) / was.Over - hadTurn - m.Inverse * m.HeldTurn;
                // a knock lasts one step and says nothing of the next: only what was so for two is counted on
                m.Other = was.Known ? Least(other, was.Other) : other;
                m.OtherTurn = was.Known ? Least(turn, was.OtherTurn) : turn;
                if (was.Known) (m.Had, m.HadTurn, m.Drawn, m.DrawnTurn) = (Least(had, was.Had), Least(hadTurn, was.HadTurn), Least(drawn, was.Drawn), Least(drawnTurn, was.DrawnTurn));
                (was.Other, was.OtherTurn, was.Had, was.HadTurn, was.Drawn, was.DrawnTurn, was.Known) = (other, turn, had, hadTurn, drawn, drawnTurn, true);
                _before[m.Parts[0]] = was;
            }
        }

        private double[] _far = Array.Empty<double>();

        /// <summary>In what time what a blow pressed together is let go (s).</summary>
        private const double CatchUp = 0.02;

        /// <summary>
        /// (s) In what time a body is caught up with where it is. [kap-yeri] In 20 ms, a cup of a millimetre's wall that came to rest askew on a table lay up to 1.4 mm off for the
        /// water round it at its rim: water above its bottom was under it still, and went on into the honey. A dropped cup's liquid leaves it no faster for 3 ms.
        /// </summary>
        private const double PlaceCaughtUp = 3e-3;

        /// <summary>
        /// Where near body b goes for the liquid over the step (the scene has it where it will be at its end): on at its speed from where it was. What that is off from where it
        /// is going to be, a table having stopped it since, is no motion of its own: taken for one, the millimetre a dropped cup's water had gone too far was made good in the next, and the water
        /// left the cup four times as fast as it had come. It is caught up with little by little. (One moved by hand has no speed; how far it went since the last step is all there is to know.)
        /// </summary>
        private void Foresee(int b, double dt)
        {
            var body = _near[b];
            (Vec3 X, Quat Q) at = (body.Position, body.Orientation);
            _far[b] = 0;
            _goal[b] = at;
            double radius = body.EffectiveShape?.BoundingRadius ?? 0, goes = (body.Velocity.Length + body.AngularVelocity.Length * radius) * dt;
            bool known = _poses.TryGetValue(body, out var was);
            _was[b] = known ? (was.X, was.Q) : at;
            if (!GivesWay || !body.Goes) return;
            double w = body.AngularVelocity.Length, left = Math.Exp(-dt / PlaceCaughtUp);
            var turn = w > 0 ? Quat.FromAxisAngle(body.AngularVelocity / w, w * dt) : Quat.Identity;
            if (!known) _was[b] = (at.X - body.Velocity * dt, (turn.Conjugate * at.Q).Normalized());   // (it comes from where its speed brings it from)
            (Vec3 X, Quat Q) on = (_was[b].X + body.Velocity * dt, (turn * _was[b].Q).Normalized());
            double off = Moved(on, at, radius);
            if (off > 1.5 * was.Far + (body.IsKinematic && goes == 0 ? 0 : Spacing)) return;   // put elsewhere, or moved by hand
            _far[b] = Math.Max(goes, off * left > 1e-4 * Spacing ? off * left : 0);
            _goal[b] = (at.X + (on.X - at.X) * left, (Part(on.Q * at.Q.Conjugate, left) * at.Q).Normalized());
        }

        /// <summary>That share of a turn.</summary>
        private static Quat Part(Quat q, double share)
        {
            double s = q.W < 0 ? -share : share;
            return new Quat(1 - share + s * q.W, s * q.X, s * q.Y, s * q.Z).Normalized();
        }

        private static Vec3 Least(Vec3 a, Vec3 b) => new Vec3(Least(a.X, b.X), Least(a.Y, b.Y), Least(a.Z, b.Z));

        private static double Least(double a, double b) => a * b <= 0 ? 0 : Math.Abs(a) < Math.Abs(b) ? a : b;

        private static void Weigh(Mover m)
        {
            m.Mass = 0;
            Vec3 centre = Vec3.Zero, speed = Vec3.Zero;
            foreach (var p in m.Parts)
            {
                m.Mass += p.Mass;
                centre += p.Position * p.Mass;
                speed += p.Velocity * p.Mass;
            }

            m.Centre = centre / m.Mass;
            m.Speed = speed / m.Mass;
            m.Turning = m.Parts[0].AngularVelocity;
            m.Inertia = Mat3.Zero;
            foreach (var p in m.Parts)
            {
                var at = p.Position - m.Centre;
                m.Inertia += Mat3.RotatedDiagonal(p.Orientation * p.PrincipalAxes, p.Inertia) + (Mat3.Identity * at.LengthSquared - Mat3.Outer(at, at)) * p.Mass;
            }

            m.Inverse = m.Inertia.Inverse();
            m.Root = RootOf(m.Inverse);
        }

        /// <summary>Before a substep: each mover goes on as it was speeding up last, and stands where that brings it.</summary>
        private void MoveOn(double h)
        {
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                m.Slots.Clear();
                if (!m.Gives) continue;
                m.V = m.Gain + (m.Other + m.Had) * h;
                m.W = m.Spin + (m.OtherTurn + m.HadTurn) * h;
            }

            StartHolding();
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives) continue;
                m.Move = m.V * h;
                m.Turn = m.W * h;
                m.Went += m.Move;
                m.Turned += m.Turn;
            }

            for (int b = 0; b < _near.Count; b++) _free[b] = _now[b];
            PlaceMovers();
        }

        private void PlaceMovers()
        {
            for (int b = 0; b < _near.Count; b++)
            {
                if (_moverOf[b] < 0) continue;
                var m = _movers[_moverOf[b]];
                if (!m.Gives) continue;
                var (x, q) = _free[b];
                double angle = m.Turned.Length;
                var turn = angle > 1e-12 ? Quat.FromAxisAngle(m.Turned / angle, angle) : Quat.Identity;
                var arm = _near[b].Position - m.Centre;
                _now[b] = (x + m.Went + turn.Rotate(arm) - arm, angle > 1e-12 ? (turn * q).Normalized() : q);
            }
        }

        /// <summary>Where a mover's centre is, as the substep has near body b of it.</summary>
        private Vec3 CentreBy(int b, Mover m) => _free[b].X - (_near[b].Position - m.Centre);

        /// <summary>What a mover's surface goes faster by at a point than the scene knows (m/s).</summary>
        private Vec3 Gained(int b, Vec3 at)
        {
            if (_moving == 0 || _moverOf[b] < 0) return Vec3.Zero;
            var m = _movers[_moverOf[b]];
            return m.Gives ? (m.Move + m.Turn.Cross(at - CentreBy(b, m))) / _substep : Vec3.Zero;
        }

        /// <summary>The slots on each mover, once the substep's walls are found, and the water that goes along with it.</summary>
        private void WetMovers(int n)
        {
            if (_moving == 0) return;
            for (int ws = 0; ws < n * Slots; ws++)
            {
                int b = _wb[ws];
                if (b < 0 || _moverOf[b] < 0) continue;
                var m = _movers[_moverOf[b]];
                if (m.Gives) m.Slots.Add(ws);
            }

            Span<double> v = stackalloc double[6];
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                Array.Clear(m.Water, 0, 36);
                foreach (int ws in m.Slots)
                {
                    if (_wd[ws] >= Spacing) continue;
                    NormalAt(ws, m, v);
                    for (int r = 0; r < 6; r++)
                        for (int c = 0; c < 6; c++) m.Water[6 * r + c] += v[r] * v[c] * Spacing * Spacing;
                }

                m.Per = TakenAlong(m.Water);
                for (int c = 0; c < 36; c++) m.Water[c] *= m.Per;
            }
        }

        /// <summary>A slot's normal and its moment about the mover's centre.</summary>
        private void NormalAt(int ws, Mover m, Span<double> v)
        {
            int k = 3 * (ws / Slots), t = 3 * ws;
            var n = new Vec3(_wn[t], _wn[t + 1], _wn[t + 2]);
            var arm = (new Vec3(_p[k], _p[k + 1], _p[k + 2]) - CentreBy(_wb[ws], m)).Cross(n);
            (v[0], v[1], v[2], v[3], v[4], v[5]) = (n.X, n.Y, n.Z, arm.X, arm.Y, arm.Z);
        }

        private double MassOf(int i) => _members == null ? Mass : _members[_of[i]].Mass;

        /// <summary>
        /// After a round's pushes: how far what each mover has been pushed by so far moves it, and the walls it is to the particles with it. A round's pushes were found
        /// against a wall that stood still; taken whole, they would send a body lighter than its water back past where it came from, so it goes the part of the way that
        /// it goes together with its water. The coarse round (<paramref name="whole"/>) has counted that in.
        /// </summary>
        private void GiveWay(bool whole)
        {
            double h = _substep;
            Span<double> r = stackalloc double[6], k = stackalloc double[36];
            PushMovers();
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives) continue;
                Vec3 move = m.V * h - m.Move, turn = m.W * h - m.Turn;
                if (!whole)
                {
                    var twist = m.Inertia * turn;
                    (r[0], r[1], r[2], r[3], r[4], r[5]) = (m.Mass * move.X, m.Mass * move.Y, m.Mass * move.Z, twist.X, twist.Y, twist.Z);
                    m.Water.CopyTo(k);
                    for (int a = 0; a < 3; a++)
                    {
                        k[7 * a] += m.Mass;
                        for (int c = 0; c < 3; c++) k[6 * (a + 3) + c + 3] += m.Inertia[a, c];
                    }

                    if (!LiquidPushes.Solve(k, r)) continue;
                    (move, turn) = (new Vec3(r[0], r[1], r[2]), new Vec3(r[3], r[4], r[5]));
                }

                m.Move += move;
                m.Turn += turn;
                m.Went += move;
                m.Turned += turn;
                foreach (int ws in m.Slots)
                {
                    int i = 3 * (ws / Slots), t = 3 * ws;
                    var goes = move + turn.Cross(new Vec3(_p[i], _p[i + 1], _p[i + 2]) - CentreBy(_wb[ws], m));
                    _wd[ws] = Math.Max(0, _wd[ws] - (goes.X * _wn[t] + goes.Y * _wn[t + 1] + goes.Z * _wn[t + 2]));
                    PlanarSlot(ws);
                }
            }
        }

        /// <summary>
        /// After the last round: what its pushes would send a mover on by over where the liquid stood back for it is shared with the water that goes along with it. The scene
        /// gives a body all of its push: a box of 3 g went on half as far again as the water had made room for, met it in the next step and was sent back, 0.4 g to and fro for ever.
        /// </summary>
        private void ShareTheRest()
        {
            double h = _substep;
            Span<double> r = stackalloc double[6], k = stackalloc double[36], v = stackalloc double[6];
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives || m.Slots.Count == 0) continue;
                Vec3 move = m.V - m.Move / h, twist = m.Inertia * (m.W - m.Turn / h);
                (r[0], r[1], r[2], r[3], r[4], r[5]) = (m.Mass * move.X, m.Mass * move.Y, m.Mass * move.Z, twist.X, twist.Y, twist.Z);
                m.Water.CopyTo(k);
                for (int a = 0; a < 3; a++)
                {
                    k[7 * a] += m.Mass;
                    for (int c = 0; c < 3; c++) k[6 * (a + 3) + c + 3] += m.Inertia[a, c];
                }

                if (!LiquidPushes.Solve(k, r)) continue;
                foreach (int ws in m.Slots)
                {
                    if (_wd[ws] >= Spacing) continue;
                    NormalAt(ws, m, v);
                    double goes = 0;
                    for (int c = 0; c < 6; c++) goes += v[c] * r[c];
                    int i = 3 * (ws / Slots), t = 3 * ws;
                    double by = Math.Max(m.Per * Spacing * Spacing * goes * h / MassOf(ws / Slots), -(_imp[t] * v[0] + _imp[t + 1] * v[1] + _imp[t + 2] * v[2]));   // (it pushes, it does not pull)
                    if (by < 0 && _imp[t] * v[0] + _imp[t + 1] * v[1] + _imp[t + 2] * v[2] <= 0) continue;
                    for (int c = 0; c < 3; c++)
                    {
                        _imp[t + c] += v[c] * by;
                        _p[i + c] += v[c] * by;
                    }
                }
            }

            PushMovers();
        }

        /// <summary>The speed over the scene's that all the liquid has pushed each mover with so far in this substep brings it to, and what holds it up.</summary>
        private void PushMovers()
        {
            double h = _substep;
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                m.V = m.W = Vec3.Zero;
                if (!m.Gives) continue;
                Vec3 push = Vec3.Zero, twist = Vec3.Zero;
                foreach (int ws in m.Slots)
                {
                    int i = ws / Slots, k = 3 * i, t = 3 * ws;
                    var f = new Vec3(_imp[t], _imp[t + 1], _imp[t + 2]) * -MassOf(i);
                    push += f;
                    twist += (new Vec3(_p[k], _p[k + 1], _p[k + 2]) - CentreBy(_wb[ws], m)).Cross(f);
                }

                m.V = m.Gain + (m.Other + m.Drawn) * h + push / (m.Mass * h);
                m.W = m.Spin + (m.OtherTurn + m.DrawnTurn) * h + m.Inverse * twist / h;
                (m.Round, m.RoundTurn) = (push / h, twist / h);
            }

            HoldUp();
        }

        /// <summary>Once the pressure is found: the bodies stand where it brought them, their faces go as fast as that.</summary>
        private void MoversStand()
        {
            if (_moving == 0) return;
            PlaceMovers();
            PushMovers();
            for (int g = 0; g < _moving; g++)
                if (_movers[g].Gives) (_movers[g].Pressed, _movers[g].PressedTurn) = (_movers[g].Pressed + _movers[g].Round, _movers[g].PressedTurn + _movers[g].RoundTurn);
            for (int g = 0; g < _moving; g++)
                foreach (int ws in _movers[g].Slots)
                {
                    int k = 3 * (ws / Slots), t = 3 * ws;
                    var v = SurfaceSpeed(_wb[ws], new Vec3(_p[k] - _wn[t] * _wd[ws], _p[k + 1] - _wn[t + 1] * _wd[ws], _p[k + 2] - _wn[t + 2] * _wd[ws]));
                    (_wv[t], _wv[t + 1], _wv[t + 2]) = (v.X, v.Y, v.Z);
                }
        }

        /// <summary>The supports begin with what they gave in the last step; what the movers get of them over the step is summed for the next substep.</summary>
        private void StartHolding()
        {
            for (int s = 0; s < _held1; s++)
            {
                ref var c = ref _holding[s];
                var p = c.Force * _substep;
                c.Pn = Math.Max(0, p.Dot(c.Normal));
                c.P1 = p.Dot(c.Across);
                c.P2 = p.Dot(c.Along);
            }

            HoldUp();
        }

        /// <summary>After a substep: what each mover has gained since the step began (<paramref name="gone"/> s ago) by all the liquid gave it.</summary>
        private void MoversGain(double gone, double stepDt)
        {
            for (int s = 0; s < _held1; s++)
            {
                ref var c = ref _holding[s];
                c.Gap = Math.Max(0, c.Gap + Meets(c).Dot(c.Normal) * _substep);
                var p = c.Normal * c.Pn + c.Across * c.P1 + c.Along * c.P2;
                if (c.A >= 0) (_movers[c.A].Kept, _movers[c.A].KeptTurn) = (_movers[c.A].Kept + p, _movers[c.A].KeptTurn + (c.At - _movers[c.A].Centre).Cross(p));
                if (c.B >= 0) (_movers[c.B].Kept, _movers[c.B].KeptTurn) = (_movers[c.B].Kept - p, _movers[c.B].KeptTurn - (c.At - _movers[c.B].Centre).Cross(p));
            }

            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives) continue;
                var (push, twist) = PushOn(m);
                m.Gain = m.Other * gone + (push * stepDt + m.Kept) / m.Mass;
                m.Spin = m.OtherTurn * gone + m.Inverse * (twist * stepDt + m.KeptTurn);
            }
        }

        private (Vec3 Push, Vec3 Twist) PushOn(Mover m)
        {
            Vec3 push = Vec3.Zero, twist = Vec3.Zero;
            for (int l = 0; l < Kinds; l++)
            {
                var of = _members == null ? this : _members[l];
                foreach (var p in m.Parts)
                {
                    if (!of._forces.TryGetValue(p, out var f)) continue;
                    of._torques.TryGetValue(p, out var t);
                    push += f;
                    twist += t + (p.Position - m.Centre).Cross(f);
                }
            }

            return (push, twist);
        }

        /// <summary>At the step's end: each mover's speed when it began and what the liquid gave it, for the next.</summary>
        private void KeepMovers(double dt)
        {
            _beforeNext.Clear();
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                _before.TryGetValue(m.Parts[0], out var now);
                (now.Push, now.Twist) = PushOn(m);
                (now.Pull, now.PullTwist) = m.Gives ? (now.Push - m.Pressed / dt, now.Twist - m.PressedTurn / dt) : (Vec3.Zero, Vec3.Zero);
                if (now.Of != m.Parts.Count) now.Known = false;
                (now.Speed, now.Turning, now.Over, now.Of) = (m.Speed, m.Turning, dt, m.Parts.Count);
                _beforeNext[m.Parts[0]] = now;
            }

            _before.Clear();
            foreach (var (body, was) in _beforeNext) _before[body] = was;
        }

        // ------------------------------------------------------------------ in the coarse nodes' equations

        private int[] _nodeMark = Array.Empty<int>();

        /// <summary>
        /// How much a mover's move presses the liquid each node weighs together (Presses), and what the pushes so far would still move it by, taken off the nodes' errors.
        /// By the same numbers a pressure at the nodes pushes the mover: the pairs that meet through its mirror give it what is not along their own line.
        /// </summary>
        private void PressNodes(int nodes)
        {
            if (_nodeMark.Length < nodes) _nodeMark = new int[2 * nodes];
            Span<double> v = stackalloc double[6];
            PushMovers();
            FindHolds();
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                m.Nodes.Clear();
                if (!m.Gives || m.Slots.Count == 0) continue;
                foreach (int ws in m.Slots)
                {
                    if (!Mirrors(ws)) continue;
                    int i = ws / Slots, s = ws % Slots;
                    NormalAt(ws, m, v);
                    var list = _seen[_seenIn[i]];
                    var pushes = _pushes[_seenIn[i]];
                    for (int a = _seenFrom[i], all = a + _seenCount[i]; a < all; a++)
                    {
                        ref var e = ref list[a];
                        if ((e.In >> s & 1) == 0 || pushes[a].F == 0) continue;
                        double w = -2 * pushes[a].F * _wdAt[e.At >= 0 ? e.Slots : e.Of * Slots + (e.Slots >> 3 * s & 7)];
                        PressBy(m, i, w, v);
                        PressBy(m, e.Of, w, v);
                    }
                }

                for (int a = 0; a < m.Nodes.Count; a++) _nodeMark[m.Nodes[a]] = 0;
                Vec3 move = m.V * _substep - m.Move, turn = m.W * _substep - m.Turn;
                double[] presses = m.Presses;
                for (int a = 0; a < m.Nodes.Count; a++)
                {
                    int k = 6 * a, node = m.Nodes[a];
                    Vec3 p = new Vec3(presses[k], presses[k + 1], presses[k + 2]), q = new Vec3(presses[k + 3], presses[k + 4], presses[k + 5]);
                    _nodeR[node] -= p.Dot(move) + q.Dot(turn);
                    var (v1, w1) = Speeds(m, p, q);
                    _nodeD[node] += Mass * (p.Dot(v1) + q.Dot(w1));
                }
            }
        }

        private void PressBy(Mover m, int i, double w, Span<double> v)
        {
            if (_parts[i] <= 0) return;
            for (int a = 8 * i; a < 8 * i + 8; a++)
            {
                if (_shares[a] == 0) continue;
                int node = _nodeOf[a], at = _nodeMark[node] - 1;
                if (at < 0)
                {
                    at = m.Nodes.Count;
                    m.Nodes.Add(node);
                    _nodeMark[node] = at + 1;
                    if (6 * at + 6 > m.Presses.Length) Array.Resize(ref m.Presses, 2 * m.Presses.Length);
                    Array.Clear(m.Presses, 6 * at, 6);
                }

                double by = w * _shares[a];
                for (int c = 0; c < 6; c++) m.Presses[6 * at + c] += by * v[c];
            }
        }

        /// <summary>What the nodes' pressures (d) push the movers by presses each node back by (q).</summary>
        private void MoversPress(double[] d, double[] q)
        {
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (!m.Gives || m.Nodes.Count == 0) continue;
                Vec3 move = Vec3.Zero, turn = Vec3.Zero;
                double[] presses = m.Presses;
                for (int a = 0; a < m.Nodes.Count; a++)
                {
                    int k = 6 * a;
                    double by = d[m.Nodes[a]];
                    move += new Vec3(presses[k], presses[k + 1], presses[k + 2]) * by;
                    turn += new Vec3(presses[k + 3], presses[k + 4], presses[k + 5]) * by;
                }

                (move, turn) = Speeds(m, move * Mass, turn * Mass);
                for (int a = 0; a < m.Nodes.Count; a++)
                {
                    int k = 6 * a;
                    q[m.Nodes[a]] += presses[k] * move.X + presses[k + 1] * move.Y + presses[k + 2] * move.Z + presses[k + 3] * turn.X + presses[k + 4] * turn.Y + presses[k + 5] * turn.Z;
                }
            }
        }
    }
}
