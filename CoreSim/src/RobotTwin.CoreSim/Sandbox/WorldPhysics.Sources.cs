using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    public sealed partial class WorldPhysics
    {
        /// <summary>The most particles a liquid source fills its liquid up to when it has no volume of its own to stop at.</summary>
        public const int SourceParticleLimit = 200_000;

        /// <summary>
        /// [fir-sivi] A liquid that keeps coming: a tap, a hose, a leak. A liquid body with "liquid.flow" (L/min) gives off its
        /// liquid at that rate through one of its faces ("liquid.flow.dir": +z, the top, unless −z, ±x or ±y in its own axes
        /// names another), at its "temperature", until "liquid.flow.max" litres have come (or <see cref="SourceParticleLimit"/>
        /// particles). The liquid leaves the face as whole layers of particles at the speed the flow takes through it,
        /// v = Q / A; "liquid.empty" starts it with none of its own volume, only what flows. What comes in is from outside the
        /// world: its warmth c·m·(T − T_room) and its motion ½·m·v² are booked from the room.
        /// </summary>
        private sealed class LiquidSource
        {
            public LiquidItem Liquid = null!;
            public Vec3 Centre, Normal;
            public readonly List<Vec3> Face = new List<Vec3>();
            public double Flow, Max, Emitted, Pending, TempC, Speed;
        }

        private readonly List<LiquidSource> _liquidSources = new List<LiquidSource>();

        /// <summary>[fir-sivi] How much a liquid source has given (m³), by its object; 0 for a liquid that is not one.</summary>
        public double LiquidSourceEmitted(string objectId)
        {
            foreach (var s in _liquidSources)
                if (s.Liquid.Object.Id == objectId) return s.Emitted;
            return 0;
        }

        private static bool StartsEmpty(WorldObject o) =>
            o.Parameters.TryGetValue("liquid.empty", out var v) && (v == "true" || v == "1");

        private void BuildLiquidSources(WorldDocument world)
        {
            foreach (var l in _liquids)
            {
                var o = l.Object;
                double flow = Param(o, "liquid.flow", 0) / 1000.0 / 60.0;   // L/min → m³/s
                if (!(flow > 0)) continue;
                double s = l.Body.Spacing;
                var q = o.Pose.Orientation;
                var half = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ / 2);
                var centre = o.Pose.Position + q.Rotate(new Vec3(0, 0, half.Z));
                string dir = o.Parameters.TryGetValue("liquid.flow.dir", out var d) ? d.Trim().ToLowerInvariant() : "+z";
                int axis = dir.EndsWith("x") ? 0 : dir.EndsWith("y") ? 1 : 2;
                double sign = dir.StartsWith("-") ? -1 : 1;
                var local = axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
                double depth = axis == 0 ? half.X : axis == 1 ? half.Y : half.Z;
                // the face's two directions and half sizes in the object's axes
                var (u, hu) = axis == 0 ? (Vec3.UnitY, half.Y) : (Vec3.UnitX, half.X);
                var (v, hv) = axis == 2 ? (Vec3.UnitY, half.Y) : (Vec3.UnitZ, half.Z);
                bool round = axis == 2 && o.Shape is "cylinder" or "cylinder-z";
                var src = new LiquidSource
                {
                    Liquid = l,
                    Normal = q.Rotate(local * sign),
                    Centre = centre + q.Rotate(local * (sign * depth)),
                    Flow = flow,
                    Max = Param(o, "liquid.flow.max", 0) / 1000.0,
                    TempC = Param(o, "temperature", _ambient)
                };
                int nu = Math.Max(1, (int)Math.Round(2 * hu / s)), nv = Math.Max(1, (int)Math.Round(2 * hv / s));
                for (int i = 0; i < nu; i++)
                    for (int j = 0; j < nv; j++)
                    {
                        double a = (i + 0.5) * s - nu * s / 2, b = (j + 0.5) * s - nv * s / 2;
                        if (round && (a * a) / Math.Max(hu * hu, 1e-12) + (b * b) / Math.Max(hv * hv, 1e-12) > 1) continue;
                        src.Face.Add(q.Rotate(u * a + v * b));
                    }

                if (src.Face.Count == 0) src.Face.Add(Vec3.Zero);
                src.Speed = flow / (src.Face.Count * s * s);   // v = Q / A, the face's area being its particles' cells
                _liquidSources.Add(src);
            }
        }

        /// <summary>[fir-sivi] Each source's flow over a physics step, as whole layers on its face.</summary>
        private void EmitLiquids(double dt)
        {
            foreach (var src in _liquidSources)
            {
                var body = src.Liquid.Body;
                double cell = body.Mass / body.RestDensity, layer = src.Face.Count * cell;
                double left = src.Max > 0 ? src.Max - src.Emitted : double.PositiveInfinity;
                if (left < layer / 2 || body.Count + src.Face.Count > SourceParticleLimit) continue;
                src.Pending += src.Flow * dt;
                int layers = 0;
                while (src.Pending >= (layers + 1) * layer && left - layers * layer >= layer / 2 && body.Count + (layers + 1) * src.Face.Count <= SourceParticleLimit) layers++;
                if (layers == 0) continue;
                src.Pending -= layers * layer;
                var points = new List<Vec3>(layers * src.Face.Count);
                double s = body.Spacing;
                for (int k = 0; k < layers; k++)
                {
                    // the newest at the face, the earlier ones of this step as far out as they have come
                    var at = src.Centre + src.Normal * (s / 2 + (layers - 1 - k) * s);
                    foreach (var p in src.Face) points.Add(at + p);
                }

                double m = points.Count * body.Mass, cp = body.Kind.SpecificHeat;
                var l = src.Liquid;
                // its warmth mixes into the liquid's one temperature, its heat capacity joins it now (the thermal step reads
                // the capacity from the mass and would book what it found added as the vapour's)
                double t = double.IsNaN(l.T) ? Param(l.Object, "temperature", _ambient) : l.T;
                double c = l.Capacity > 0 ? l.Capacity : body.TotalMass * cp;
                l.T = c + cp * m > 0 ? (c * t + cp * m * src.TempC) / (c + cp * m) : src.TempC;
                l.Capacity = c + cp * m;
                body.Add(points, src.Normal * src.Speed);
                src.Emitted += points.Count * cell;
                Energy.Book(EnergyAccount.Room, EnergyAccount.Thermal, cp * m * (src.TempC - _ambient), "sıvı kaynağı");
                Energy.Book(EnergyAccount.Room, EnergyAccount.Fluid, 0.5 * m * src.Speed * src.Speed, "sıvı kaynağı");
            }
        }

        /// <summary>
        /// [fir-isi] A body's own heat source: "heat.w" watts into it (a heater painted on a plate, a hot spot), and with
        /// "heat.hold" a thermostat: it puts in or takes out what holds the body at that temperature (°C), at most |heat.w|
        /// either way when that is given, without limit when not. From outside the world: booked from the room (to it when it
        /// cools).
        /// </summary>
        internal sealed class HeatSource
        {
            public double Watts, Hold = double.NaN, Limit = double.PositiveInfinity, Applied;
            public bool Holds => !double.IsNaN(Hold);
        }

        private readonly List<(ThermalNode Node, HeatSource Source)> _heatSources = new List<(ThermalNode, HeatSource)>();

        /// <summary>[fir-isi] What a body's heat source put in over the last thermal step (W; negative cooling), by its object.</summary>
        public double HeatSourcePower(string objectId) =>
            _thermal.TryGetValue(objectId, out var n) && n.Source != null ? n.Source.Applied : 0;

        private void BuildHeatSources()
        {
            foreach (var n in _thermal.Values)
            {
                var o = n.Item.Object;
                double w = Param(o, "heat.w", 0), hold = Param(o, "heat.hold", double.NaN);
                if (w == 0 && double.IsNaN(hold)) continue;
                var src = new HeatSource { Watts = w, Hold = hold };
                if (src.Holds && w != 0) src.Limit = Math.Abs(w);
                n.Source = src;
                _heatSources.Add((n, src));
            }
        }

        /// <summary>[fir-isi] A constant source's watts into its node before the sweeps (a thermostat's are found in them).</summary>
        private void HeatSourcesIn()
        {
            foreach (var (n, src) in _heatSources)
            {
                if (src.Holds)
                {
                    // a temperature field holds its mean at the setting: what its capacity and its air ask now
                    if (n.Field == null) continue;
                    double ct = 0, mean = 0, air = 0;
                    for (int c = 0; c < n.Field.Count; c++)
                    {
                        ct += n.Field.C[c];
                        mean += n.Field.C[c] * n.Field.T[c];
                        air += n.Field.Air[c];
                    }

                    mean /= Math.Max(ct, 1e-12);
                    src.Applied = Math.Max(-src.Limit, Math.Min(src.Limit, ct / Math.Max(ThermalStep, 1e-6) * (src.Hold - mean) + air * (src.Hold - _ambient)));
                    n.Power += src.Applied;
                    continue;
                }

                src.Applied = src.Watts;
                n.Power += src.Watts;
            }
        }

        /// <summary>[fir-isi] A thermostat's node in a sweep: the power that brings it to its setting, within its limit.</summary>
        private static double HeldTemperature(ThermalNode n, double num, double den)
        {
            var src = n.Source!;
            double need = den * src.Hold - num;
            src.Applied = Math.Max(-src.Limit, Math.Min(src.Limit, need));
            return (num + src.Applied) / den;
        }

        /// <summary>
        /// [enerji-ayri] What the heaters gave and what the coolers took, each on its own line: summed into one, a 10 W heater
        /// and a 10 W cooler read as nothing moving (an outside tester's 0.12 report).
        /// </summary>
        private void BookHeatSources(double h)
        {
            double heating = 0, cooling = 0;
            foreach (var (_, src) in _heatSources)
            {
                if (src.Applied > 0) heating += src.Applied;
                else cooling -= src.Applied;
            }

            Energy.Book(EnergyAccount.Room, EnergyAccount.Thermal, heating * h, "ısı kaynağı");
            Energy.Book(EnergyAccount.Thermal, EnergyAccount.Room, cooling * h, "ısı kaynağı");
        }
    }
}
