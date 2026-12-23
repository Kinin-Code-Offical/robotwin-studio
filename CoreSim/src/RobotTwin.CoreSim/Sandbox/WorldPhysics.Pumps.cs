using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-aktuator] A small DC liquid pump (Analog/Devices/Pump.cs) and its hose. It draws the liquid round it (the particles
    /// nearest it) and gives it out at the hose's end ("hose.x/y/z", world, m; "hose.dir" its way, "-z" by default; "hose.d"
    /// its bore, mm; without a hose, out of its top face), as fast as its curve lets it lift the liquid there: a centrifugal
    /// pump's head falls with the square of its flow from its shut-off head, H = H₀·s² − (H₀/Q₀²)·Q² at speed s of its
    /// rated (both its maximum flow and head scale with its speed, as the affinity laws say), and it settles where that
    /// head is what the lift from the liquid's surface over it to the hose's end and the jet's speed ask:
    /// H₀·s² − k·Q² = Δz + v²/2g, v = Q/A. A hose end higher than the shut-off head, or a pump out of the liquid, gives
    /// nothing. What it gives the liquid, ρ·g·Q·(Δz + v²/2g), the ledger books to the liquids; the rest of what it draws
    /// heats it.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class PumpUnit
        {
            public Pump Device = null!;
            public Item It = null!;
            public string ObjectId = string.Empty;
            public double MaxFlow, MaxHead, Bore, Reach, Pending, Delivered;
            public double Across = double.NaN;   // [gecerlilik-uyari] its hose's bore in the pumped liquid's particles
            public Vec3? HoseEnd;
            public Vec3 HoseDir = -Vec3.UnitZ;
        }

        private readonly List<PumpUnit> _pumps = new List<PumpUnit>();

        private void BuildPumps(WorldDocument world)
        {
            if (_circuit == null) return;
            foreach (var o in world.Objects)
            {
                if (!_items.TryGetValue(o.Id, out var it) || _circuit.ComponentRef(o.Id) is not { } r) continue;
                var pump = _circuit.Compiled.DevicesOf(r).OfType<Pump>().FirstOrDefault();
                if (pump == null) continue;
                var p = ParamsOf(o);
                var unit = new PumpUnit
                {
                    Device = pump, It = it, ObjectId = o.Id,
                    MaxFlow = Math.Max(1e-9, Read(p, "flow", 240) / 1000 / 3600),   // L/h → m³/s
                    MaxHead = Math.Max(1e-3, Read(p, "head", 3)),
                    Bore = Math.Max(1e-3, Read(p, "hose.d", 8) / 1000)
                };
                if (TryNum(o, "hose.x", out double hx) && TryNum(o, "hose.y", out double hy) && TryNum(o, "hose.z", out double hz))
                {
                    unit.HoseEnd = new Vec3(hx, hy, hz);
                    string dir = o.Parameters.TryGetValue("hose.dir", out var d) ? d.Trim().ToLowerInvariant() : "-z";
                    var axis = dir.EndsWith("x") ? Vec3.UnitX : dir.EndsWith("y") ? Vec3.UnitY : Vec3.UnitZ;
                    unit.HoseDir = dir.StartsWith("+") || !dir.StartsWith("-") && dir.Length == 1 ? axis : -axis;
                }

                var s = it.Body.EffectiveShape;
                unit.Reach = (s?.BoundingRadius ?? 0.02) + 0.01;
                _pumps.Add(unit);
            }
        }

        private readonly List<double> _overInlet = new List<double>();

        /// <summary>The pumps draw their liquid, lift it to their hoses' ends and give it out there.</summary>
        private void StepPumps(double dt)
        {
            foreach (var u in _pumps)
            {
                var dev = u.Device;
                double speed = dev.SpeedRatio;
                dev.Flow = dev.Head = dev.HydraulicPower = 0;
                if (speed <= 0) continue;
                var body = u.It.Body;
                var inlet = body.Position;
                // the liquid round it, and its surface over it: up from what is about the inlet as long as there is liquid within a spacing and a half
                // ([sivi-degme-cizgisi] a drop that clung to the tank's wall over it was its surface, and it lifted that much less)
                LiquidItem? from = null;
                double surface = double.NegativeInfinity;
                foreach (var l in _liquids)
                {
                    var lb = l.Body;
                    double top = double.NegativeInfinity;
                    _overInlet.Clear();
                    for (int pi = 0; pi < lb.Count; pi++)
                    {
                        var x = lb.Position(pi);
                        double dx = x.X - inlet.X, dy = x.Y - inlet.Y;
                        if (dx * dx + dy * dy > u.Reach * u.Reach) continue;
                        if ((x - inlet).LengthSquared <= u.Reach * u.Reach) top = Math.Max(top, x.Z);
                        _overInlet.Add(x.Z);
                    }

                    if (double.IsNegativeInfinity(top)) continue;
                    _overInlet.Sort();
                    foreach (double z in _overInlet)
                    {
                        if (z > top + 1.5 * lb.Spacing) break;
                        top = Math.Max(top, z);
                    }

                    if (top > surface)
                    {
                        surface = top;
                        from = l;
                    }
                }

                if (from == null) continue;   // out of the liquid: it turns and gives nothing
                var liquid = from.Body;
                double sp = liquid.Spacing, cell = liquid.Mass / liquid.RestDensity, rho = liquid.RestDensity, g = -Scene.Gravity.Z;
                var (outlet, dir) = u.HoseEnd is { } end ? (end, u.HoseDir) : (body.Position + body.Orientation.Rotate(new Vec3(0, 0, 0.5 * Height(body))), body.Orientation.Rotate(Vec3.UnitZ));
                var face = Disc(u.Bore, sp, dir);
                u.Across = u.Bore / sp;
                double area = face.Count * sp * sp, lift = outlet.Z - surface, k = u.MaxHead / (u.MaxFlow * u.MaxFlow);
                double q = Math.Sqrt(Math.Max(0, u.MaxHead * speed * speed - lift) / (k + 1 / (2 * g * area * area)));
                if (!(q > 0)) continue;
                double v = q / area;
                dev.Flow = q;
                dev.Head = lift + v * v / (2 * g);
                dev.HydraulicPower = rho * g * q * dev.Head;
                Energy.Book(EnergyAccount.Electrical, EnergyAccount.Fluid, dev.HydraulicPower * dt, "pompa");
                u.Pending += q * dt;
                int layers = (int)Math.Floor(u.Pending / (face.Count * cell));
                if (layers <= 0) continue;
                int taken = liquid.Take(inlet, u.Reach, layers * face.Count, g, out _);
                if (taken == 0) continue;
                var points = new List<Vec3>(taken);
                for (int n = 0; n < taken; n++)
                {
                    int layer = n / face.Count;
                    points.Add(outlet + dir * (sp / 2 + (layers - 1 - layer) * sp) + face[n % face.Count]);
                }

                liquid.Add(points, dir * v);
                u.Pending -= taken * cell;
                u.Delivered += taken * cell;
            }
        }

        private static double Height(SceneBody b) => b.EffectiveShape is { } s ? 2 * (s.Kind == ShapeKind.Box ? s.HalfExtents.Z : s.BoundingRadius) : 0.02;

        /// <summary>A hose's bore as particles across it: the points of a square grid at the liquid's spacing inside the circle.</summary>
        private static List<Vec3> Disc(double bore, double spacing, Vec3 dir)
        {
            var u = dir.AnyPerpendicular();
            var w = dir.Cross(u);
            int n = Math.Max(1, (int)Math.Round(bore / spacing));
            var pts = new List<Vec3>();
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                double a = (i + 0.5 - n / 2.0) * spacing, b = (j + 0.5 - n / 2.0) * spacing;
                if (n > 1 && a * a + b * b > bore * bore / 4 + 1e-12) continue;
                pts.Add(u * a + w * b);
            }

            if (pts.Count == 0) pts.Add(Vec3.Zero);
            return pts;
        }

        /// <summary>A pump's flow now (L/min), the head it gives (m) and what it has given (L); null when the object is no pump.</summary>
        public (double Flow, double Head, double Delivered)? PumpReadout(string objectId)
        {
            var u = _pumps.FirstOrDefault(x => string.Equals(x.ObjectId, objectId, StringComparison.OrdinalIgnoreCase));
            return u == null ? null : (u.Device.Flow * 60000, u.Device.Head, u.Delivered * 1000);
        }
    }
}
