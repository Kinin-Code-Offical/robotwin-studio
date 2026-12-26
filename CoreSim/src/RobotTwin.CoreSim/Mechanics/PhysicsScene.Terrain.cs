using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    // [terrain] Rigid bodies on loose terrain layers: load-dependent sinkage, compaction rolling
    // resistance and soil shear traction (Bekker / Mohr–Coulomb / Janosi–Hanamoto, see SoilModel).
    public sealed partial class PhysicsScene
    {
        private sealed class SoilState
        {
            public double Sink, Rolling, Traction, X, Y;
            /// <summary>
            /// [toprak-izgara] How deep below the painted ground a flat body has pressed and dug its own floor (m), how much of that it dug and how deep it pressed. The grid
            /// has it by its cells: narrower than one, or at its corners, the body stands deeper than the grid shows, and what others put
            /// down beside it, which a coarse grid shows under it too, does not lift it.
            /// </summary>
            public double Level = double.NegativeInfinity, Dug, Rut;
            public bool Round;   // a round body's floor is as deep as it pressed it (Rut), under whatever is dug or heaped there
            /// <summary>
            /// [toprak-izgara] A rolling body presses its rut ahead of its middle, and the soil there presses back against its way, toward its axle: by Bekker's
            /// compaction resistance over the load, along this. A ramp at the rut's end did it on a grid as fine as the wheel, and none on a coarser one.
            /// [toprak-gecis] A push of its own: leant back, the ground's push was a ramp that stood still, and threw the wheel up at its speed.
            /// </summary>
            public Vec3 Against;
            public double Stands = 1;   // the share of that resistance a body holds against as it stands, as a couple that sticks
            public double Bottom = double.NaN;   // where its lowest point was a step ago
            public double Load;   // [e-toprak] the ground load, settled as the sinkage is (a landing's blow is no load the soil sinks under)
            public double Now, Off;   // [toprak-adim] what it bears on the ground with by the last few milliseconds (N), and how long it has not touched it (s)
            public bool Active;
        }

        private readonly Dictionary<SceneBody, SoilState> _soil = new Dictionary<SceneBody, SoilState>();
        private readonly Dictionary<int, (double N, Vec3 P)> _soilLoad = new Dictionary<int, (double N, Vec3 P)>();

        /// <summary>The speed (m/s) from which on a body on loose ground rolls, and no longer stands.</summary>
        private const double RollsAt = 0.01;

        /// <summary>[toprak-gecis] How many time constants a rolling body settles by while it rolls the length it touches the ground along (to 95 %).</summary>
        private const double RollsIn = 3;

        /// <summary>[toprak-adim] The time (s) a body's bearing on loose ground is taken over, before it is told from a blow.</summary>
        private const double BlowTime = 2e-3;

        /// <summary>[toprak-adim] What a body bears on the ground with is taken for no blow up to this much of its own mass (m/s²: its weight).</summary>
        private const double FirstBears = 9.81;

        /// <summary>Time constant (s) with which a body settles into / rises out of loose ground.</summary>
        public double SoilSettleTime { get; set; } = 0.04;

        /// <summary>Current sinkage (m) of a body into loose terrain (0 on rigid ground).</summary>
        public double SoilSinkage(SceneBody body) => _soil.TryGetValue(body, out var s) && s.Active ? s.Sink + OwnFloor(s, s.X, s.Y) : 0;

        /// <summary>[e-toprak] The grip loose ground gives a body now (the friction coefficient its contacts take there), NaN on rigid ground.</summary>
        public double SoilTraction(SceneBody body) => _soil.TryGetValue(body, out var s) && s.Active ? s.Traction : double.NaN;

        /// <summary>Ground collision of one body with its soil state applied to the contacts.</summary>
        private void CollideGroundSoil(int a, double h)
        {
            var nw = Narrow;
            nw.GroundSoil = _soil.Count > 0 && _soil.TryGetValue(Bodies[a], out var s) && s.Active ? s : null;
            nw.GroundCentre = Bodies[a].Position;
            int first = nw.Count;
            CollideGround(a, h);
            if (Bodies[a].Seams != 0) DropSeams(first, Bodies[a], null);   // [ek-dibi]
            nw.GroundSoil = null;
        }

        /// <summary>Extra separation of a ground contact point: the body has sunk into the loose layer there.</summary>
        private double SoilSink(Vec3 p)
        {
            var nw = Narrow;
            var s = nw.GroundSoil;
            if (s == null || s.Sink <= 0 || Terrain is not TerrainSurface ts) return 0;
            double share = ts.LooseFraction(p.X, p.Y, out _);
            return share <= 1e-4 ? 0 : s.Sink * share;
        }

        /// <summary>
        /// [toprak-izgara] The separation of a ground contact point from the floor a flat body made itself, where it lies under the grid's ground:
        /// it runs as the ground did before the run touched it, whatever the pit's walls beside it do on the grid. Taken as a lift along
        /// the wall's normal, a floor 45 mm down stood 54 mm down where the wall was at its repose.
        /// </summary>
        private double? OnOwnFloor(Vec3 p, ref Vec3 normal)
        {
            var s = Narrow.GroundSoil;
            if (s == null || !s.Round && s.Level == double.NegativeInfinity || Terrain is not TerrainSurface ts) return null;
            double share = ts.LooseFraction(p.X, p.Y, out _), under = share <= 1e-4 ? 0 : OwnFloor(s, p.X, p.Y) * share;
            if (s.Round && share <= 1e-4 || !s.Round && under <= 0) return null;
            normal = s.Round ? ts.Map.UnpressedNormal(p.X, p.Y) : ts.Map.PaintedNormal(p.X, p.Y);
            return (p.Z - ts.Map.Height(p.X, p.Y) + under) * normal.Z + s.Sink * share;
        }

        /// <summary>[toprak-gecis] What the soil a rolling body presses ahead of it pushes back with, at its axle, for a substep: no more than stops it.</summary>
        private void PushSoilResistance(double h)
        {
            foreach (var kv in _soil)
            {
                var (b, s) = (kv.Key, kv.Value);
                if (!s.Round || !s.Active || s.Against.LengthSquared == 0 || b.IsStatic || Asleep(b.Slot)) continue;
                double on = -b.Velocity.Dot(s.Against.Normalized());
                if (!(on > 0)) continue;
                var push = s.Against * s.Load;
                double most = b.Mass * on / h, size = push.Length;
                if (size > most) push *= most / size;
                b.Force += push;
                Meter(b.Slot, MeterWheel, push, Vec3.Zero);
                Impulse(MomentumSource.Wheels, b.Position, push * h, Vec3.Zero);
            }
        }

        /// <summary>[toprak-izgara] How far under the grid's ground at a point the floor lies that a body made itself (m).</summary>
        private double OwnFloor(SoilState s, double x, double y)
        {
            if (Terrain is not TerrainSurface { Map: { Run: { } run } }) return 0;
            if (s.Round) return Math.Max(0, s.Rut - run.PressedAt(x, y));
            return s.Level > double.NegativeInfinity ? Math.Max(0, s.Level + run.At(run.Offset, x, y)) : 0;
        }

        /// <summary>Contact on the painted surface, with the soil's traction and compaction resistance for a sunk body.</summary>
        private ContactProperties SoilContact(TerrainSurface surface, int bodyMaterial, double x, double y, bool caster)
        {
            var nw = Narrow;
            var props = surface.Contact(bodyMaterial, x, y, caster);
            var s = nw.GroundSoil;
            if (s == null || caster || !s.Active) return props;
            double share = surface.LooseFraction(x, y, out _);
            if (share <= 1e-4) return props;
            double mu = (1 - share) * props.StaticFriction + share * s.Traction;
            double muK = Math.Min(mu, (1 - share) * props.KineticFriction + share * s.Traction);   // (Janosi–Hanamoto's is what it has while it slips)
            // [toprak-gecis] (a round body in its rut has Bekker's resistance as a push at its axle: the layer's own, of the same loose ground, was counted
            // on top of it, and a wheel rolling free on sand stopped a quarter short)
            double crr = Math.Max((s.Round ? 1 - share : 1) * props.RollingResistance, share * s.Rolling * s.Stands);
            return new ContactProperties(mu, muK, props.Restitution, crr, props.Stiffness);
        }

        /// <summary>
        /// After a step: the ground load of every body (from the last substep's contact impulses) gives
        /// its sinkage, rolling resistance and traction on the loose layers under it; they settle with
        /// <see cref="SoilSettleTime"/> so contact and soil do not chase each other.
        /// </summary>
        /// <summary>
        /// [e-toprak] After each substep: its ground contacts' impulses added to each body's (and their points, weighted). The
        /// soil reads the step's whole impulse over the step, the load the body put on it on average: the last substep's
        /// alone read a body bouncing on its rut at its blows (40–50 N on a 15 N wheel) and sank it to the sinkage's cap.
        /// </summary>
        private void AccumulateSoilLoad()
        {
            if (Terrain is not TerrainSurface ts || !ts.HasLooseGround) return;
            var load = _soilLoad;
            for (int i = 0; i < _contactCount; i++)
            {
                ref var c = ref _contacts[i];
                if (c.B >= 0) continue;
                double push = c.Pn;
                if (push <= 0) continue;
                var p = _state[c.SA].X + c.RA;   // [weld] RA is from the solver body's centre
                load[c.A] = load.TryGetValue(c.A, out var prev) ? (prev.N + push, prev.P + p * push) : (push, p * push);
            }
        }

        private void UpdateSoil(double dt)
        {
            if (Terrain is not TerrainSurface ts || !ts.HasLooseGround)
            {
                if (_soil.Count > 0) _soil.Clear();
                _soilLoad.Clear();
                return;
            }

            foreach (var st in _soil.Values) st.Active = false;
            var load = _soilLoad;   // the step's impulses (AccumulateSoilLoad): over the step, the mean force

            double k = Math.Min(1, dt / Math.Max(1e-4, SoilSettleTime));
            foreach (var kv in load)
            {
                var body = Bodies[kv.Key];
                var shape = body.EffectiveShape;
                if (shape == null || body.Tag is "soil") continue;   // [e-toprak] a clump of the soil is the soil: it neither sinks nor digs
                var at = kv.Value.P / kv.Value.N;   // the impulses' middle
                double radius = 0, width = 0, area = 0;
                Vec3 along = Vec3.UnitX;   // [e-toprak] the footprint's long side (horizontal), and its half sides
                double halfU = 0, halfV = 0;
                Vec3? face = null;   // [toprak-izgara] the middle of a flat footprint: the load wanders over it, from end to end of a blade
                var down = -ts.Map.UnpressedNormal(at.X, at.Y);
                var level = -ts.Map.PaintedNormal(at.X, at.Y);   // (not the rut's: on its own rut's wall a wheel standing up was taken for one lying on its side, and dug as a plate)
                switch (shape.Kind)
                {
                    case ShapeKind.Cylinder:
                    {
                        var axis = body.Orientation.Rotate(Vec3.UnitZ);
                        if (Math.Abs(axis.Dot(level)) < 0.5)
                        {
                            radius = shape.Radius;
                            width = 2 * shape.HalfHeight;
                        }
                        else
                        {
                            area = Math.PI * shape.Radius * shape.Radius;
                            width = 2 * shape.Radius;
                            halfU = halfV = shape.Radius;
                            face = body.Position + axis * (axis.Dot(down) < 0 ? -shape.HalfHeight : shape.HalfHeight);
                        }

                        break;
                    }

                    case ShapeKind.Sphere:
                        radius = shape.Radius;
                        width = shape.Radius;
                        break;
                    case ShapeKind.Box:
                    {
                        // Footprint = the face turned to the ground.
                        var e = shape.HalfExtents * 2;
                        var local = body.Orientation.InverseRotate(down);
                        double ax = Math.Abs(local.X), ay = Math.Abs(local.Y), az = Math.Abs(local.Z);
                        (double u, double v) = az >= ax && az >= ay ? (e.X, e.Y) : ay >= ax ? (e.X, e.Z) : (e.Y, e.Z);
                        area = u * v;
                        width = Math.Min(u, v);
                        // [e-toprak] the face's first side in the world, for the rectangle a dig takes
                        var first = az >= ax && az >= ay ? Vec3.UnitX : ay >= ax ? Vec3.UnitX : Vec3.UnitY;
                        along = body.Orientation.Rotate(first);
                        halfU = u / 2;
                        halfV = v / 2;
                        var h = shape.HalfExtents;
                        face = body.Position + body.Orientation.Rotate(az >= ax && az >= ay ? new Vec3(0, 0, local.Z < 0 ? -h.Z : h.Z)
                            : ay >= ax ? new Vec3(0, local.Y < 0 ? -h.Y : h.Y, 0) : new Vec3(local.X < 0 ? -h.X : h.X, 0, 0));
                        break;
                    }

                    default:
                    {
                        double r = shape.BoundingRadius;
                        area = Math.Max(1e-4, 0.8 * r * r);
                        width = Math.Sqrt(area);
                        halfU = halfV = width / 2;
                        break;
                    }
                }

                // Slip of a round body: speed of its contact point along the ground relative to its travel (its sinking into the
                // ground is not slip: counted, a wheel settling on sand at 0.1 m/s sank as one spinning, 13 % past Bekker)
                if (face is { } middle) at = middle;
                double slip = 0;
                if (radius > 0)
                {
                    var vc = body.PointVelocity(body.Position + down * radius);
                    vc -= down * vc.Dot(down);
                    double travel = Math.Max(0.05, Math.Max(body.Velocity.Length, body.AngularVelocity.Length * radius));
                    slip = Math.Min(1, vc.Length / travel);
                }

                double carried = kv.Value.N / dt, ahead = 0, made = double.PositiveInfinity, speed = 0;
                var way = Vec3.Zero;   // [toprak-izgara] the way a round body rolls, along the ground
                _soil.TryGetValue(body, out var st);
                // [e-toprak] the ground goes down under the settled load, not each substep's
                // [toprak-adim] A blow is over in milliseconds, and what stands there goes on bearing: it counts as no more than twice what has been borne.
                // Counted whole, a landing's blow asked for a deeper floor, which sank away from under the body, which fell on it again: at a step
                // of 0.4 ms a wheel hopped along the sand for good, by up to ten times its load
                double bears = st?.Now ?? 0;
                bears += (carried - bears) * Math.Min(1, dt / BlowTime);
                carried = Borne(st?.Load ?? 0, bears, body, k);
                if (ts.Map.Run is { } pressing && radius > 0)
                {
                    way = body.Velocity - down * body.Velocity.Dot(down);
                    if (shape.Kind == ShapeKind.Cylinder)
                    {
                        var axle = body.Orientation.Rotate(Vec3.UnitZ);
                        way -= axle * way.Dot(axle);
                    }

                    speed = way.Length;
                    way = speed > 1e-9 ? way / speed : Vec3.Zero;
                    made = st != null ? st.Rut + st.Sink : 0;
                    var front = body.Position + down * radius + way * (0.5 * Math.Max(width, SoilModel.ContactLength(radius, made)) + 2 * ts.Map.CellSize);   // (past the cells its own rut reaches)
                    ahead = pressing.PressedAt(front.X, front.Y);
                }

                if (!ts.BodySoil(at.X, at.Y, carried, radius, width, area, slip, out double sink, out double rolling, out double traction, ahead, made)) continue;
                if (st == null) _soil[body] = st = new SoilState { Traction = traction, Rolling = rolling };
                double bottom = shape.WorldBounds(body.Position, body.Orientation).Min.Z;
                double gained = 0;   // how much deeper the rut went under the body this step
                if (ts.Map.Run is { } run)
                {
                    // [e-toprak] the soil stays pressed: the ground under the footprint goes down to the sinkage (a rut), and the
                    // body sinks only past what is already pressed there (a second pass with the same load does not sink again)
                    double reach = radius > 0 ? 0.5 * Math.Max(width, SoilModel.ContactLength(radius, sink)) : 0.5 * Math.Sqrt(Math.Max(1e-6, area));
                    // the soil gives way under the body as the body comes down, not ahead of it: pressed straight to the load's
                    // whole sinkage the ground dropped from under a wheel set on it (9.5 mm in 17 ms on damp sand), which fell
                    // into its rut, was thrown up off its floor, and stopped wherever the bouncing left it (13 or 33 mm from
                    // starts 0.1 µm apart); pressed down to the body's lowest point it took the contact's own give from under
                    // it each step. The rut takes only the sinking the body has been let into (its contact's soil allowance,
                    // which settles over SoilSettleTime), and the allowance gives it up (below): the floor the body stands on
                    // goes down only as the soil gives way. A rolling wheel still leaves its rut
                    // a round body presses its footprint under its middle, not where its load leans: centred on the load's
                    // point, the side a wheel leant on went deeper, it tipped further onto that edge and rocked from tread edge
                    // to tread edge, each swing pressing the rut on (14.8 mm of Bekker's became 13–17 by where it started)
                    var centre = radius > 0 ? body.Position + down * radius : at;
                    double was = ts.PressedAt(centre.X, centre.Y), allowed = st.Sink;
                    if (radius > 0)
                    {
                        // [toprak-izgara] the floor under it is as deep as it pressed it, all across its tread, whatever the grid can show of that: on
                        // a 20 mm grid a 40 mm wheel stood on its two edges 5 mm down, over a rut of 17 (10–16 mm of Bekker's 14.8
                        // by the grid and where on it it stood). Rolling on, it comes onto ground pressed as the grid has it
                        var axis = shape.Kind == ShapeKind.Cylinder ? body.Orientation.Rotate(Vec3.UnitZ) : Vec3.Zero;
                        var edge = axis * (0.5 * width);
                        double lies = 0.25 * (2 * was + ts.PressedAt(centre.X + edge.X, centre.Y + edge.Y) + ts.PressedAt(centre.X - edge.X, centre.Y - edge.Y));
                        double aside = body.Velocity.Dot(axis), on = Math.Sqrt(Math.Max(0, body.Velocity.LengthSquared - Math.Pow(body.Velocity.Dot(down), 2) - aside * aside));
                        double left = Math.Max(0, 1 - on * dt / SoilModel.ContactLength(radius, sink)) * Math.Max(0, 1 - Math.Abs(aside) * dt / width);
                        // [toprak-gecis] and presses that as deep as its load asks, by its own round: what it loses as it rolls on is only what it
                        // stands deeper than that (losing it toward the grid's ground it stood 7 mm deep at 1 m/s, of Bekker's 14.8)
                        lies = Math.Max(lies, Math.Min(st.Rut, sink));
                        was = lies + Math.Max(0, st.Rut - lies) * left;
                        st.Round = true;
                        st.Level = double.NegativeInfinity;
                    }
                    else st.Round = false;

                    var moved = run.Press(centre.X, centre.Y, reach, Math.Min(sink, was + allowed), 1);
                    if (moved.C1 >= moved.C0) ts.Map.NotifyChanged(moved.C0, moved.R0, moved.C1, moved.R1, true, false);
                    double pressed = radius > 0 ? Math.Max(was, Math.Min(sink, was + allowed)) : ts.PressedAt(centre.X, centre.Y);
                    gained = Math.Max(0, pressed - was);
                    if (radius > 0) st.Rut = pressed;
                    else
                    {
                        // (its load wanders along it: what it pressed at one end is pressed under all of it)
                        gained = Math.Max(0, pressed - Math.Max(was, st.Rut));
                        if (gained > 0) Lower(st, ts, run, at, bottom, gained);
                        st.Rut = pressed = Math.Max(st.Rut, pressed);
                    }

                    sink = Math.Max(0, sink - pressed);
                    // a flat footprint pressing past what the soil bears digs in (PhysicsScene.Soil.cs)
                    if (radius <= 0) DigUnder(body, st, ts, run, at, bottom, carried, area, width, along, halfU, halfV, dt);
                }

                st.Load = carried;
                (st.Now, st.Off) = (bears, 0);
                // what the rut took is no longer to sink past it: the floor the body stands on stays where it was (else it
                // dropped by the rut's step each step, the body fell onto it, and the blows, 100–400 N on a 15 N wheel,
                // pressed the rut to the sinkage's cap)
                st.Sink = Math.Max(0, st.Sink - gained);
                // [toprak-gecis] the soil gives way as it is pressed, not as time goes by: what a rolling body stands on has its load by the
                // time it has rolled over it, however fast
                double given = speed > 0 ? 1 - (1 - k) * Math.Exp(-RollsIn * speed * dt / SoilModel.ContactLength(radius, st.Rut + st.Sink)) : k;
                st.Sink += (sink - st.Sink) * given;
                st.Rolling += (rolling - st.Rolling) * k;
                st.Traction += (traction - st.Traction) * k;
                if (st.Round)
                {
                    double rolls = Math.Min(1, speed / RollsAt);
                    st.Stands = 1 - rolls;
                    st.Against = way * (-Math.Min(1, st.Rolling) * rolls);
                }
                else (st.Stands, st.Against) = (1, Vec3.Zero);

                st.X = at.X;
                st.Y = at.Y;
                st.Bottom = bottom;
                st.Active = true;
            }

            load.Clear();   // the next step gathers its own

            if (ts.Map.Run is { } settling) SettleSoil(ts, settling, dt);   // [e-toprak] clumps rejoin the ground, heaps slide

            // Lifted bodies come out of their ruts.
            List<SceneBody>? gone = null;
            foreach (var kv in _soil)
            {
                if (kv.Value.Active) continue;
                kv.Value.Now -= kv.Value.Now * Math.Min(1, dt / BlowTime);
                kv.Value.Off += dt;
                // [toprak-izgara] (thrown off its floor it bears on nothing: averaged over the steps it touched alone, 48 N read as 200)
                kv.Value.Load = Borne(kv.Value.Load, kv.Value.Now, kv.Key, k);
                kv.Value.Sink -= kv.Value.Sink * k;
                // (its pit falls in as it leaves it, not while it is still down there, thrown off its floor for a moment)
                if ((kv.Value.Round || kv.Value.Level > double.NegativeInfinity) && kv.Key.EffectiveShape is { } left)
                {
                    kv.Value.Bottom = left.WorldBounds(kv.Key.Position, kv.Key.Orientation).Min.Z;
                    double floor = ts.Map.Height(kv.Value.X, kv.Value.Y) - OwnFloor(kv.Value, kv.Value.X, kv.Value.Y);
                    if (kv.Value.Round) kv.Value.Rut -= Math.Max(0, Math.Min(kv.Value.Rut, kv.Value.Bottom - floor)) * k;
                    else
                    Raise(kv.Value, Math.Max(0, kv.Value.Level - (ts.Map.Height(kv.Value.X, kv.Value.Y) - Offset(ts, kv.Value) - kv.Value.Bottom)) * k);
                }

                // [toprak-adim] (nor is it gone from the ground for a step it does not touch it: at a step of 0.1 ms the floor had gone down less than this by
                // then, began again from nothing each time, and a wheel set on sand stood on top of it)
                if (kv.Value.Off > SoilSettleTime && kv.Value.Sink + OwnFloor(kv.Value, kv.Value.X, kv.Value.Y) < 1e-5) (gone ??= new List<SceneBody>()).Add(kv.Key);
                else kv.Value.Active = true;
            }

            if (gone != null)
                foreach (var b in gone)
                    _soil.Remove(b);

            static double Offset(TerrainSurface ground, SoilState s) => ground.Map.Run is { } run ? run.At(run.Offset, s.X, s.Y) : 0;
        }

        /// <summary>[toprak-adim] The load a body's floor settles under, a step on: toward what it bears now, a blow counted as no more than twice what it has borne.</summary>
        private static double Borne(double load, double now, SceneBody body, double k) => load + Math.Min(now - load, Math.Max(load, FirstBears * body.Mass)) * k;

        /// <summary>[toprak-izgara] A flat body's own floor goes down by <paramref name="by"/>, from where it stands if it had none.</summary>
        private static void Lower(SoilState st, TerrainSurface ground, TerrainRun run, Vec3 at, double bottom, double by)
        {
            double offset = run.At(run.Offset, at.X, at.Y);
            if (st.Level == double.NegativeInfinity) st.Level = Math.Max(-offset - by, ground.Map.Height(at.X, at.Y) - offset - bottom - st.Sink);
            st.Level += by;
        }

        private static void Raise(SoilState st, double by)
        {
            st.Level -= by;
            st.Dug = Math.Max(0, st.Dug - by);
        }
    }
}
