using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] The random physics laboratory: seeded valid worlds nobody built by hand (boxes, balls and cylinders of random
    /// size, material and turn dropped on the floor and on fixed ramps), run as the app and the runner build them and checked
    /// every step for what must hold in any world: finite numbers, no energy gained in a passive world, nothing below the
    /// floor. A world that breaks one is cut down to the least that still breaks it and written with its seed, to become a
    /// regression test (docs/gelistirici/tasarim/hibrit-fizik.md, Rastgele fizik laboratuvarı).
    /// </summary>
    public class RandomLabTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Shapes = { "box", "sphere", "cylinder" };
        private static readonly string[] Surfaces = { "steel", "aluminium", "wood", "rubber", "pla", "glass", "brass", "abs" };

        /// <summary>A valid passive world from a seed: 2 to 6 bodies (sides 3 to 150 mm, up to 1.5 m high) over the floor, sometimes a fixed ramp under them.</summary>
        internal static WorldDocument Make(int seed)
        {
            var rng = new Random(seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            var w = new WorldDocument { Title = "Lab " + seed };
            double top = 0;
            if (rng.NextDouble() < 0.5)
            {
                double tilt = U(8, 35), thick = 0.02;
                var ramp = w.AddBody("box", 0.7, 0.5, thick, new WorldPose { Z = U(0.01, 0.05), Pitch = tilt, Yaw = U(0, 360) }, Surfaces[rng.Next(Surfaces.Length)]);
                ramp.IsStatic = true;
                ramp.Name = "Ramp";
                top = ramp.Pose.Z + 0.35 * Math.Sin(tilt * Math.PI / 180) + thick + 0.02;
            }

            int n = 2 + rng.Next(5);
            for (int i = 0; i < n; i++)
            {
                string shape = Shapes[rng.Next(Shapes.Length)];
                // sides 3 mm to 150 mm, even in log: thin plates, rods and blocks alike
                double Side() => Math.Exp(U(Math.Log(0.003), Math.Log(0.15)));
                double a = Side(), b = Side(), c = Side();
                if (shape != "box") a = Math.Max(a, 0.01);
                if (shape == "sphere") b = c = a;
                if (shape == "cylinder") b = a;
                // a grid 0.15 m apart, each a level higher: nothing starts inside anything
                var pose = new WorldPose
                {
                    X = (i % 3 - 1) * 0.25 + U(-0.02, 0.02), Y = (i / 3 - 0.5) * 0.25 + U(-0.02, 0.02), Z = top + 0.05 + 0.2 * i + U(0, 1.5),
                    Roll = U(0, 360), Pitch = U(0, 360), Yaw = U(0, 360)
                };
                var o = w.AddBody(shape, a, b, c, pose, Surfaces[rng.Next(Surfaces.Length)]);
                o.Name = "Body " + (i + 1);
            }

            return w;
        }

        /// <summary>What a run of the world broke, or null: finite numbers, energy, the floor.</summary>
        internal static string? Check(WorldDocument w, double seconds, out double worstGain) => Check(w, seconds, out worstGain, out _, out _);

        /// <summary>The same, with the deepest a resting contact pressed in while the world was quiet and the deepest any impact did (m).</summary>
        internal static string? Check(WorldDocument w, double seconds, out double worstGain, out double restingPress, out double impactPress)
        {
            worstGain = 0;
            restingPress = 0;
            impactPress = 0;
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            double g = w.Environment.RunGravity;
            var free = w.Objects.Where(o => !o.IsStatic).ToList();
            double Energy()
            {
                double e = 0;
                foreach (var o in free)
                foreach (var b in p.BodiesOf(o.Id))
                    if (!b.IsStatic) e += b.KineticEnergy + b.Mass * g * b.Position.Z;
                return e;
            }

            // a fixed slab (a ramp): a free body's centre crossing its middle plane from above to below while over its
            // footprint went through it, which nothing can do
            var slabs = w.Objects.Where(o => o.IsStatic && o.Shape == "box").ToList();
            var above = new Dictionary<(string, string), bool>();
            bool? Over(WorldObject slab, Vec3 at)
            {
                var local = slab.Pose.Orientation.InverseRotate(at - slab.Pose.Position);
                if (Math.Abs(local.X) > slab.SizeX / 2 || Math.Abs(local.Y) > slab.SizeY / 2) return null;
                return local.Z > slab.SizeZ / 2;
            }

            double e0 = Energy(), floor0 = free.SelectMany(o => p.BodiesOf(o.Id)).Sum(b => b.Mass * g * 0.0);
            // the share of the energy that can turn into motion: down to the floor
            double budget = Math.Max(1e-3, e0 - floor0);
            const double dt = 1e-3;
            int steps = (int)Math.Round(seconds / dt);
            double low = double.PositiveInfinity;
            for (int i = 1; i <= steps; i++)
            {
                p.Advance(dt, null);
                foreach (var o in free)
                foreach (var b in p.BodiesOf(o.Id))
                {
                    if (!double.IsFinite(b.Position.X + b.Position.Y + b.Position.Z + b.Velocity.X + b.Velocity.Y + b.Velocity.Z))
                        return $"not finite: {o.Name} at {i * dt:F3} s";
                    if (b.Position.Z < -0.01) return $"below the floor: {o.Name} at z {b.Position.Z * 1000:F1} mm, {i * dt:F3} s";
                    foreach (var slab in slabs)
                    {
                        var key = (o.Id, slab.Id);
                        if (Over(slab, b.Position) is not bool now)
                        {
                            above.Remove(key);
                            continue;
                        }

                        if (above.TryGetValue(key, out bool was) && was && !now)
                            return $"through a fixed body: {o.Name} went through {slab.Name} at {i * dt:F3} s";
                        above[key] = now;
                    }
                }

                double e = Energy(), gain = (e - e0) / budget;
                if (gain > 0.01 && e - e0 > 2e-3) return $"energy gained: {gain * 100:F2} % of {budget:F4} J at {i * dt:F3} s";
                // once the drops are over, a quiet passive world only loses energy: a rise over the least it has had since is energy
                // the solver put in (a resting body that jitters or creeps), beyond what a soft contact gives back
                // only while the world is quiet: an impact stores energy in the soft contact (not counted here) and gives it back
                double kinetic = free.SelectMany(o => p.BodiesOf(o.Id)).Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);
                if (i * dt < 1.0 || kinetic > 0.002 * budget)
                {
                    low = double.PositiveInfinity;
                    continue;
                }

                low = Math.Min(low, e);
                restingPress = Math.Max(restingPress, p.Scene.CurrentPenetration);
                double rise = (e - low) / budget;
                if (rise > worstGain) worstGain = rise;
                if (rise > 0.005 && e - low > 1e-3) return $"energy rose after settling: {(e - low) * 1000:F2} mJ ({rise * 100:F2} %) at {i * dt:F3} s";
            }

            impactPress = p.Scene.DeepestPenetration;
            return null;
        }

        /// <summary>The world cut down to the least that still breaks: bodies taken out one by one while it still fails.</summary>
        internal static WorldDocument Shrink(WorldDocument w, double seconds, string kind)
        {
            var best = w;
            bool cut = true;
            while (cut)
            {
                cut = false;
                foreach (var o in best.Objects.ToList())
                {
                    var trial = WorldDocument.FromJson(best.ToJson());
                    trial.Objects.RemoveAll(x => x.Id == o.Id);
                    if (trial.Objects.All(x => x.IsStatic)) continue;
                    string? again = Check(trial, seconds, out _);
                    if (again != null && again.Split(':')[0] == kind)
                    {
                        best = trial;
                        cut = true;
                        break;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// [hf-lab] Seeds 45 and 83 cut down: a long thin brass bar (3.2 × 25 × 89 mm, 4.1 × 7.9 × 94 mm) falls across a
        /// fixed 20 mm plate's side edge, one end above the plate and the other past its side. Boxes met only by their faces'
        /// axes and their corners: no corner was inside the plate, so no contact, and the bar went through it at 1 m/s.
        /// </summary>
        [Theory]
        [InlineData(45)]
        [InlineData(83)]
        public void ABarCrossingAPlatesEdgeStopsOnIt(int seed)
        {
            var w = Make(seed);
            w.Objects.RemoveAll(o => o.Id != "O1" && o.Id != "O2");   // the plate and the bar
            string? broke = Check(w, 1.5, out _);
            _out.WriteLine($"seed {seed}, plate and bar: {broke ?? "held"}");
            Assert.Null(broke);
        }

        [Fact]
        public void RandomWorldsKeepWhatMustHold()
        {
            const double seconds = 3;
            var failures = new List<string>();
            for (int seed = 1; seed <= 60; seed++)
            {
                var w = Make(seed);
                string? broke = Check(w, seconds, out double worst, out double resting, out double impact);
                string bodies = string.Join(", ", w.Objects.Select(o => (o.IsStatic ? "ramp " : "") + o.Shape + " " + o.Material));
                _out.WriteLine($"seed {seed}: {(broke ?? "held")}; worst rise after settling {worst * 100:F3} %; pressed in {resting * 1000:F3} mm resting, {impact * 1000:F2} mm at impact; {bodies}");
                if (broke == null) continue;
                var least = Shrink(w, seconds, broke.Split(':')[0]);
                string json = string.Join(" ", least.ToJson().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
                _out.WriteLine($"  cut down to {least.Objects.Count} object(s): {json}");
                failures.Add($"seed {seed}: {broke}");
            }

            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }
    }
}
