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
            public double Load;   // [e-toprak] the ground load, settled as the sinkage is (a landing's blow is no load the soil sinks under)
            public bool Active;
        }

        private readonly Dictionary<SceneBody, SoilState> _soil = new Dictionary<SceneBody, SoilState>();
        private readonly Dictionary<int, (double N, Vec3 P)> _soilLoad = new Dictionary<int, (double N, Vec3 P)>();

        /// <summary>Time constant (s) with which a body settles into / rises out of loose ground.</summary>
        public double SoilSettleTime { get; set; } = 0.04;

        /// <summary>Current sinkage (m) of a body into loose terrain (0 on rigid ground).</summary>
        public double SoilSinkage(SceneBody body) => _soil.TryGetValue(body, out var s) && s.Active ? s.Sink : 0;

        /// <summary>[e-toprak] The grip loose ground gives a body now (the friction coefficient its contacts take there), NaN on rigid ground.</summary>
        public double SoilTraction(SceneBody body) => _soil.TryGetValue(body, out var s) && s.Active ? s.Traction : double.NaN;

        /// <summary>Ground collision of one body with its soil state applied to the contacts.</summary>
        private void CollideGroundSoil(int a, double h)
        {
            var nw = Narrow;
            nw.GroundSoil = _soil.Count > 0 && _soil.TryGetValue(Bodies[a], out var s) && s.Active ? s : null;
            CollideGround(a, h);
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
            double muK = Math.Min(mu, (1 - share) * props.KineticFriction + share * s.Traction * 0.95);
            double crr = Math.Max(props.RollingResistance, share * s.Rolling);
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
                if (c.B >= 0 || c.Pn <= 0) continue;
                var p = _state[c.SA].X + c.RA;   // [weld] RA is from the solver body's centre
                load[c.A] = load.TryGetValue(c.A, out var prev) ? (prev.N + c.Pn, prev.P + p * c.Pn) : (c.Pn, p * c.Pn);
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
                var down = -GroundNormal(at.X, at.Y);
                switch (shape.Kind)
                {
                    case ShapeKind.Cylinder:
                    {
                        var axis = body.Orientation.Rotate(Vec3.UnitZ);
                        if (Math.Abs(axis.Dot(down)) < 0.5)
                        {
                            radius = shape.Radius;
                            width = 2 * shape.HalfHeight;
                        }
                        else
                        {
                            area = Math.PI * shape.Radius * shape.Radius;
                            width = 2 * shape.Radius;
                            halfU = halfV = shape.Radius;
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
                double slip = 0;
                if (radius > 0)
                {
                    var vc = body.PointVelocity(at);
                    vc -= down * vc.Dot(down);
                    double travel = Math.Max(0.05, Math.Max(body.Velocity.Length, body.AngularVelocity.Length * radius));
                    slip = Math.Min(1, vc.Length / travel);
                }

                double carried = kv.Value.N / dt;
                if (ts.Map.Run != null)
                {
                    // [e-toprak] with a run the ground keeps its ruts: they follow the settled load, not each substep's
                    _soil.TryGetValue(body, out var was);
                    carried = was != null ? was.Load + (carried - was.Load) * k : carried * k;
                }

                if (!ts.BodySoil(at.X, at.Y, carried, radius, width, area, slip, out double sink, out double rolling, out double traction)) continue;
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
                    double was = ts.PressedAt(centre.X, centre.Y), allowed = _soil.TryGetValue(body, out var before) ? before.Sink : 0;
                    var moved = run.Press(centre.X, centre.Y, reach, Math.Min(sink, was + allowed), 1);
                    if (moved.C1 >= moved.C0) ts.Map.NotifyChanged(moved.C0, moved.R0, moved.C1, moved.R1, true, false);
                    gained = Math.Max(0, ts.PressedAt(centre.X, centre.Y) - was);
                    sink = Math.Max(0, sink - ts.PressedAt(centre.X, centre.Y));
                    // a flat footprint pressing past what the soil bears digs in (PhysicsScene.Soil.cs)
                    if (radius <= 0) DigUnder(body, ts, run, at, carried, area, width, along, halfU, halfV, dt);
                }

                if (!_soil.TryGetValue(body, out var st))
                {
                    st = new SoilState { Traction = traction, Rolling = rolling };
                    _soil[body] = st;
                }

                st.Load = carried;
                // what the rut took is no longer to sink past it: the floor the body stands on stays where it was (else it
                // dropped by the rut's step each step, the body fell onto it, and the blows, 100–400 N on a 15 N wheel,
                // pressed the rut to the sinkage's cap)
                st.Sink = Math.Max(0, st.Sink - gained);
                st.Sink += (sink - st.Sink) * k;
                st.Rolling += (rolling - st.Rolling) * k;
                st.Traction += (traction - st.Traction) * k;
                st.X = at.X;
                st.Y = at.Y;
                st.Active = true;
            }

            load.Clear();   // the next step gathers its own

            if (ts.Map.Run is { } settling) SettleSoil(ts, settling, dt);   // [e-toprak] clumps rejoin the ground, heaps slide

            // Lifted bodies come out of their ruts.
            List<SceneBody>? gone = null;
            foreach (var kv in _soil)
            {
                if (kv.Value.Active) continue;
                kv.Value.Sink -= kv.Value.Sink * k;
                if (kv.Value.Sink < 1e-5) (gone ??= new List<SceneBody>()).Add(kv.Key);
                else kv.Value.Active = true;
            }

            if (gone != null)
                foreach (var b in gone)
                    _soil.Remove(b);
        }
    }
}
