using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [gas] What a hot jet does to whatever it hits, and the geometry the scene and the replay need to draw it.
    /// The exhaust heats what stands in its path and is not part of the vessel's own assembly (a launch pad, a test-stand
    /// plate, a wall), each by the share of the jet it stands in: forced convection of an impinging round jet, h = ½·(k/D)·Re^½·Pr^0.4 at the
    /// stagnation region, falling off as 6·D/H beyond the potential core, over the spot the jet has spread to
    /// (≈ 11° half-angle). The heat goes into those parts' nodes of the heat network.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<string, double> _jetHeat = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[e-render-fizik] Where a jet last hit each object (world): the cell its heat goes into.</summary>
        private readonly Dictionary<string, Vec3> _jetSpot = new Dictionary<string, Vec3>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where an object's nozzle exit sits (object frame, origin at the bottom centre) and which way its jet leaves.</summary>
        public static (Vec3 Point, Vec3 Axis) NozzleFrame(WorldObject o)
        {
            var axis = AxisOf(o.Parameters.TryGetValue("nozzle.axis", out var ax) ? ax : null);
            double hz = o.Shape == "sphere" ? o.SizeX : o.SizeZ;
            var face = new Vec3(axis.X * o.SizeX / 2, axis.Y * (o.Shape == "cylinder" ? o.SizeX : o.SizeY) / 2, hz / 2 + axis.Z * hz / 2);
            return (face, axis);
        }

        /// <summary>Nozzle exit diameter (m) from an object's parameters (the throat when the nozzle does not expand).</summary>
        public static double NozzleExitDiameterOf(WorldObject o)
        {
            double Mm(string key) => o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
            return Math.Max(Mm("nozzle"), Mm("nozzle.exit")) / 1000;
        }

        /// <summary>Total mass (kg) of a body and everything joined to it.</summary>
        public double AssemblyMass(SceneBody body)
        {
            var seen = new HashSet<SceneBody> { body };
            var stack = new Stack<SceneBody>();
            stack.Push(body);
            double m = 0;
            while (stack.Count > 0)
            {
                var b = stack.Pop();
                m += b.Mass;
                foreach (var j in Scene.Joints)
                {
                    if (!j.Enabled || j.Broken || j.ParentBody == null) continue;
                    var other = j.ChildBody == b ? j.ParentBody : j.ParentBody == b ? j.ChildBody : null;
                    if (other != null && !other.IsStatic && seen.Add(other)) stack.Push(other);
                }
            }

            return m;
        }

        private void ImpingeJet(Vessel v, Vec3 nozzle, Vec3 jet, double dt)
        {
            if (v.MassFlow <= 1e-6 || v.WaterVolume > 1e-9) return;
            double t0 = v.Temperature;
            if (t0 < 400) return;   // a cold gas jet takes heat rather than gives it; left out
            double de = Math.Sqrt(4 * Math.Max(v.Exit, v.Throat) / Math.PI);
            var own = v.Item.Body;
            var mix = v.Mix;
            double ta = _ambient + 273.15, mu = SolidGrain.Viscosity(mix, t0), pr = SolidGrain.Prandtl(mix), k = mu * mix.Cp / pr;
            double re = 4 * v.MassFlow / (Math.PI * de * mu), stagnation = 0.5 * k / de * Math.Sqrt(re) * Math.Pow(pr, 0.4);
            // [alev-pay] threads of equal area over the jet, opening with it: an igniter's lead under the nozzle takes its own
            // share and the pad behind it the rest
            var side = jet.Cross(Math.Abs(jet.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Normalized();
            var up = jet.Cross(side);
            bool Meets(SceneBody b) => b != own && !SameAssembly(own, b);
            _jetHits.Clear();
            foreach (var (a, c) in JetThreads)
            {
                var off = side * a + up * c;
                if (!Scene.Raycast(nozzle + jet * 1e-4 + off * (de / 2), (jet + off * 0.2).Normalized(), 41 * de, out var hit, Meets, false)) continue;
                if (hit.Body?.Tag is not WorldObject target) continue;
                double along = (hit.Point - nozzle).Dot(jet);
                if (along > 40 * de) continue;
                double h = Math.Max(de, along);
                double tw = (_thermal.TryGetValue(target.Id, out var tn) ? TempAt(tn, hit.Body!, hit.Point) : _ambient) + 273.15;   // [e-render-fizik] the spot's
                double decay = Math.Min(1, 6 * de / h);                      // potential core ≈ 6 exit diameters
                double tJet = ta + (0.9 * t0 - ta) * decay;                  // recovery temperature at the stagnation region
                double spot = Math.PI * Math.Pow(de / 2 + 0.2 * h, 2) / JetThreads.Length;
                double q = Math.Max(0, stagnation * decay * spot * (tJet - tw));
                int at = _jetHits.FindIndex(x => ReferenceEquals(x.Target, target));
                if (at < 0) _jetHits.Add((target, hit.Point, 1, q));
                else _jetHits[at] = (target, _jetHits[at].Sum + hit.Point, _jetHits[at].Threads + 1, _jetHits[at].Heat + q);
            }

            foreach (var (target, sum, threads, heat) in _jetHits)
            {
                _jetSpot[target.Id] = sum / threads;
                Act(v.Item.Object.Id, target.Id, InteractionKind.Air, PhysicsOperator.Gas, Math.Abs(v.Thrust) / v.MassFlow * Math.Min(1, 6 * de / Math.Max(de, (sum / threads - nozzle).Dot(jet))));   // [cizge-neden]
                _jetHeat[target.Id] = (_jetHeat.TryGetValue(target.Id, out var had) ? had : 0) + heat * dt;
                _jetHeatTotal[target.Id] = (_jetHeatTotal.TryGetValue(target.Id, out var tot) ? tot : 0) + heat * dt;
            }
        }

        private readonly List<(WorldObject Target, Vec3 Sum, int Threads, double Heat)> _jetHits = new List<(WorldObject, Vec3, int, double)>();

        /// <summary>The middles of nineteen equal parts of a round jet, in its radii: one, a ring of six, a ring of twelve.</summary>
        private static readonly (double A, double B)[] JetThreads = Threads();

        private static (double A, double B)[] Threads()
        {
            var all = new List<(double, double)> { (0, 0) };
            foreach (var (count, radius) in new[] { (6, Math.Sqrt(4 / 19.0)), (12, Math.Sqrt(13 / 19.0)) })   // the radius halving each ring's area
                for (int i = 0; i < count; i++) all.Add((radius * Math.Cos(2 * Math.PI * i / count), radius * Math.Sin(2 * Math.PI * i / count)));
            return all.ToArray();
        }

        /// <summary>Heat a jet put into an object since the last thermal step (W over <paramref name="h"/> seconds).</summary>
        private double TakeJetHeat(string objectId, double h)
        {
            if (!_jetHeat.TryGetValue(objectId, out var j) || j <= 0) return 0;
            _jetHeat[objectId] = 0;
            return h > 0 ? j / h : 0;
        }

        /// <summary>Heat (J) a jet has put into an object so far (for tests and the inspector).</summary>
        public double JetHeatTotal(string objectId) => _jetHeatTotal.TryGetValue(objectId, out var j) ? j : 0;

        private readonly Dictionary<string, double> _jetHeatTotal = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    }
}
