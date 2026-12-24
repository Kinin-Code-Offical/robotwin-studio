using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// [sivi-yonsuz-basinc] [bosluklu-piston] Water between walls a few particles apart: two pistons over one water come to the level their weights
    /// ask for, as still water holds no shear; and a piston that goes down a bore with room round it lets the air under it by.
    /// </summary>
    public class NarrowVesselTests
    {
        private readonly ITestOutputHelper _out;

        public NarrowVesselTests(ITestOutputHelper output) => _out = output;

        private static string N(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static void Wall(WorldDocument w, double x, double y, double z, double sx, double sy, double sz) =>
            w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "AHŞAP").IsStatic = true;

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>A glass of water in a room of 20 °C, standing on the ground: its bore's radius, its height and its water's depth (m).</summary>
        private static WorldDocument GlassOfWater(double bore, double high, double deep)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 2 * bore + 0.004, 2 * bore + 0.004, high, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.002";
            glass.Parameters["tube.bottom"] = "0.005";
            var water = w.AddBody("cylinder", 2 * bore - 0.001, 2 * bore - 0.001, deep, new WorldPose { Z = 0.0055 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["liquid.spacing"] = "0.0035";
            return w;
        }

        /// <summary>
        /// [ici-kapak-degil] A steel cube let go in a glass over its water falls into it as it falls anywhere, and lies on the bottom. It was taken for
        /// the glass's lid, shutting in the air under it: cubes stood over the water for half a second, one was thrown 13 cm up.
        /// </summary>
        [Theory]
        [InlineData(0.016, 0.031, 0.019)]
        [InlineData(0.020, 0.042, 0.044)]
        [InlineData(0.034, 0.041, 0.021)]
        public void WhatFallsIntoAGlassOfWaterIsNoLidOfIt(double side, double bore, double deep)
        {
            var w = GlassOfWater(bore, 0.09, deep);
            double from = Math.Max(0.0675, 0.0055 + deep + 0.02), surface = 0.0055 + deep;
            w.AddBody("box", side, side, side, new WorldPose { Z = from }, "steel").MassKg = 7850 * side * side * side;
            var p = Build(w);
            var cube = p.Scene.Bodies.Single(b => !b.IsStatic);
            int wet = 0;
            double highest = 0;
            for (int i = 1; i <= 500; i++)
            {
                p.Advance(1e-3, null);
                if (wet == 0 && cube.Position.Z - side / 2 < surface) wet = i;
                if (wet > 0) highest = Math.Max(highest, cube.Position.Z - side / 2);
            }

            double due = 1e3 * Math.Sqrt(2 * (from - surface) / 9.81);
            _out.WriteLine($"at the water after {wet} ms (falling freely {due:F0}), no higher than {highest * 1e3:F1} mm since; it lies at {(cube.Position.Z - side / 2) * 1e3:F1} mm");
            Assert.InRange(wet, due - 2, due + 4);
            Assert.InRange(highest, 0, surface);
            Assert.InRange(cube.Position.Z - side / 2, 0.0045, 0.006);
        }

        /// <summary>[ici-kapak-degil] What hangs in a covered glass is not its cover: the lid over it is, and the air up to the lid is shut in.</summary>
        [Fact]
        public void ALidCoversAGlassWithSomethingHangingInIt()
        {
            var w = GlassOfWater(0.03, 0.09, 0.02);
            var hung = w.AddBody("box", 0.012, 0.012, 0.012, new WorldPose { Z = 0.045 }, "steel");
            var lid = w.AddBody("box", 0.08, 0.08, 0.004, new WorldPose { Z = 0.09 }, "steel");
            hung.IsStatic = lid.IsStatic = true;
            var p = Build(w);
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var air = p.HeadspaceOf(p.Liquids.Single())!;
            _out.WriteLine($"covered at {air.Top * 1e3:F1} mm, {air.Radius * 1e3:F1} mm wide, vented: {air.Vented}");
            Assert.InRange(air.Top, 0.0899, 0.0901);
            Assert.InRange(air.Radius, 0.029, 0.031);
            Assert.False(air.Vented);
        }

        /// <summary>
        /// A press of two legs, 7 to 12 particles wide, joined under the wall between them: let go from the same height, the small leg's piston rises over
        /// the big one's by what the big one weighs more on its area. They come to it within a particle's spacing (±3 mm in 16 presses);
        /// with the particles' rows holding shear they stood still 7 mm under it.
        /// </summary>
        [Theory]
        [InlineData(0.040, 0.036, 0.028, 0.0326)]
        [InlineData(0.048, 0.036, 0.020, 0.0179)]
        public void TwoPistonsInNarrowLegsComeToTheirLevel(double big, double wide, double small, double due)
        {
            const double s = 0.004, thick = 0.01, slot = 5 * s, high = 0.3, gap = 0.0005, depth = 0.06, light = 0.04;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            double whole = big + thick + small;
            Wall(w, -thick / 2, wide / 2, 0, thick, wide + 2 * thick, high);
            Wall(w, big + thick / 2, wide / 2, slot, thick, wide, high - slot);
            Wall(w, whole + thick / 2, wide / 2, 0, thick, wide + 2 * thick, high);
            Wall(w, whole / 2, -thick / 2, 0, whole, thick, high);
            Wall(w, whole / 2, wide + thick / 2, 0, whole, thick, high);
            double poured = Math.Round((depth * (big + small) + thick * slot) / big / s) * s;
            WorldObject Piston(double x, double across, double kg)
            {
                var o = w.AddBody("box", across - 2 * gap, wide - 2 * gap, 0.02, new WorldPose { X = x, Y = wide / 2, Z = poured + 0.006 }, "PLA");
                o.MassKg = kg;
                return o;
            }

            var pistons = new[] { Piston(big / 2, big, light * big / small + 998.2 * due * big * wide), Piston(big + thick + small / 2, small, light) };
            var pool = w.AddBody("box", big + s * 0.02, wide + s * 0.02, poured, new WorldPose { X = big / 2, Y = wide / 2, Z = 0.0001 }, "PLA");
            pool.Parameters["liquid"] = "water";
            pool.Parameters["liquid.spacing"] = N(s);
            pool.MassKg = 998.2 * wide * big * poured;

            var p = Build(w);
            var bodies = pistons.Select(o => p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, o))).ToArray();
            foreach (var b in bodies)
            {
                foreach (var o in p.Scene.Bodies.Where(o => o != b)) p.Scene.NoCollide.Add((b, o));
                p.Scene.AddJoint(JointKind.Slider, b, null, b.Position, Vec3.UnitZ, b.Id + "-rail").SpringDamping = 8 * b.Mass;
                b.Position += new Vec3(0, 0, 0.02);
                b.LockPosition = 7;
            }

            double sum = 0, fastest = 0;
            for (int i = 0; i < 3500; i++)
            {
                if (i == 800)
                    foreach (var b in bodies)
                    {
                        b.LockPosition = 0;
                        p.Scene.Wake(b);
                    }

                p.Advance(1e-3, null);
                fastest = Math.Max(fastest, bodies.Max(b => b.Velocity.Z));
                if (i >= 3000) sum += (bodies[1].Position.Z - bodies[0].Position.Z) / 500;
            }

            _out.WriteLine($"legs {big * 1000:F0} and {small * 1000:F0} mm by {wide * 1000:F0}, particles {s * 1000:F0} mm apart: the small one's piston {sum * 1000:F1} mm over the big one's, {due * 1000:F1} by their weights ({sum / due - 1:P0})");
            if (big == 0.048) ValidationRecord.Row("liquid.narrow-press", due * 1000, sum * 1000, "mm", 1, 0);
            Assert.InRange(sum - due, -s, s);
            Assert.True(fastest < 1.5, $"no piston is thrown up ({fastest:F1} m/s)");
        }

        /// <summary>
        /// [sivi-ince-aralik] A liquid asked for fine particles has them. A spacing under 1.2 mm was taken as 1.2 without a word, and a vessel of
        /// 5 mm was four particles wide whatever was asked.
        /// </summary>
        [Fact]
        public void ASmallVesselHasTheFineParticlesItIsAskedFor()
        {
            const double length = 0.014, wide = 0.005, deep = 0.006, thick = 0.003, high = 0.012;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            Wall(w, -thick / 2, wide / 2, 0, thick, wide + 2 * thick, high);
            Wall(w, length + thick / 2, wide / 2, 0, thick, wide + 2 * thick, high);
            Wall(w, length / 2, -thick / 2, 0, length, thick, high);
            Wall(w, length / 2, wide + thick / 2, 0, length, thick, high);
            var pool = w.AddBody("box", length, wide, deep, new WorldPose { X = length / 2, Y = wide / 2 }, "PLA");
            pool.Parameters["liquid"] = "water";
            pool.Parameters["liquid.spacing"] = N(0.0005);
            double kg = 998.2 * length * wide * deep;
            pool.MassKg = kg;
            var p = Build(w);
            var water = p.Liquids.Single().Body;
            double top = 0;
            for (int i = 0; i < 100; i++)
            {
                p.Advance(1e-3, null);
                for (int j = 0; j < water.Count; j++) top = Math.Max(top, water.Position(j).Z);
            }

            _out.WriteLine($"{water.Count} particles {water.Spacing * 1000:F2} mm apart, {water.TotalMass * 1e6:F0} mg of {kg * 1e6:F0}; highest {top * 1000:F1} mm of {deep * 1000:F0} deep");
            Assert.InRange(water.Spacing, 0.00049, 0.00051);
            Assert.InRange(water.TotalMass / kg, 0.97, 1.03);
            Assert.True(top < high, $"the water rose to {top * 1000:F1} mm");
        }

        /// <summary>A 40 mm square bore with 40 mm of water in it and a 20 mm thick piston on a rail 50 mm over the water, held until the water is still.</summary>
        private static (WorldPhysics P, SceneBody Piston) Bore(double gap, double kg)
        {
            const double bore = 0.04, thick = 0.01, high = 0.2, level = 0.04;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            Wall(w, -bore / 2 - thick / 2, 0, 0, thick, bore + 2 * thick, high);
            Wall(w, bore / 2 + thick / 2, 0, 0, thick, bore + 2 * thick, high);
            Wall(w, 0, -bore / 2 - thick / 2, 0, bore, thick, high);
            Wall(w, 0, bore / 2 + thick / 2, 0, bore, thick, high);
            var pool = w.AddBody("box", bore, bore, level, new WorldPose { Z = 0.0001 }, "PLA");
            pool.Parameters["liquid"] = "water";
            pool.Parameters["liquid.spacing"] = "0.004";
            var o = w.AddBody("box", bore - 2 * gap, bore - 2 * gap, 0.02, new WorldPose { Z = level + 0.05 }, "PLA");
            o.MassKg = kg;
            var p = Build(w);
            var piston = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, o));
            foreach (var other in p.Scene.Bodies.Where(b => b != piston)) p.Scene.NoCollide.Add((piston, other));
            p.Scene.AddJoint(JointKind.Slider, piston, null, piston.Position, Vec3.UnitZ, "rail");
            piston.LockPosition = 7;
            for (int i = 0; i < 400; i++) p.Advance(1e-3, null);
            piston.LockPosition = 0;
            p.Scene.Wake(piston);
            return (p, piston);
        }

        /// <summary>
        /// [kapali-gaz] A piston with room round it sinks as fast as the air under it gets by: slowly along it, 12μLQ/(P·g³), and with its way in
        /// and out, 1.5·ρu²/2, against its weight. Taken for a lid on its rim, the one with half a millimetre was thrown out of its bore at 5 m/s.
        /// </summary>
        [Theory]
        [InlineData(0.0002)]
        [InlineData(0.0005)]
        public void APistonSinksAsItsAirGetsByIt(double gap)
        {
            const double kg = 0.1, area = 0.04 * 0.04, round = 0.16, length = 0.02, mu = 1.81e-5, rho = 1.204;
            var (p, piston) = Bore(gap, kg);
            double start = piston.Position.Z, up = 0, by = 0, hand = 0, speed = 0, took = double.NaN, due = double.NaN;
            for (int i = 1; i <= 600 && (double.IsNaN(took) || double.IsNaN(due)); i++)
            {
                p.Advance(1e-3, null);
                up = Math.Max(up, piston.Velocity.Z);
                double q = speed * area, drop = 12 * mu * length / (round * gap * gap * gap) * q + 1.5 * rho * q * q / (2 * round * round * gap * gap);
                // by hand, the piston's own equation with nothing but its weight and that drop (implicitly, the drop is stiff)
                double stiff = (12 * mu * length / (round * gap * gap * gap) + 1.5 * rho * q / (round * round * gap * gap)) * area * area / kg * 1e-3;
                speed += (9.80665 - drop * area / kg) * 1e-3 / (1 + stiff);
                (double was, double before) = (hand, by);
                hand += speed * 1e-3;
                by = start - piston.Position.Z;
                if (double.IsNaN(due) && hand >= 0.04) due = i - (hand - 0.04) / (hand - was);
                if (double.IsNaN(took) && by >= 0.04) took = i - (by - 0.04) / (by - before);
            }

            _out.WriteLine($"{gap * 1000:F1} mm of room all round: 40 mm down in {took:F0} ms, {due:F0} by hand; up at most {up:F2} m/s");
            if (gap < 0.0003) ValidationRecord.Row("gas.piston-leak", due, took, "ms", 0, 0);
            Assert.InRange(took / due, 0.95, 1.05);
            Assert.True(up < 0.3, "nothing throws it up");
        }

        /// <summary>
        /// [kapali-gaz] Rüchardt's experiment: a piston let go on the air shut in under it swings on it as p·V^1.4 holds, down to where the air has
        /// taken its weight's work. Its pressure kept for the 50 ms of a thermal step, a 0.1 kg one left the bore at 1200 m/s.
        /// </summary>
        [Fact]
        public void APistonSwingsOnTheAirShutInUnderIt()
        {
            const double kg = 1, area = 0.04 * 0.04, g = 1.4, room = 101325;
            var (p, piston) = Bore(1e-5, kg);
            var shut = p.HeadspaceOf(p.Liquids.Single())!;
            double air = shut.Volume / area, held = shut.Pressure;   // a little off the room's: the water settled under it
            double start = piston.Position.Z, before = 0, lowest = 0;
            var turns = new List<double>();
            for (int i = 1; i <= 400; i++)
            {
                p.Advance(1e-3, null);
                double v = piston.Velocity.Z;
                if (before < 0 && v >= 0)
                {
                    turns.Add(i - 1 + before / (before - v));
                    if (turns.Count == 1) lowest = start - piston.Position.Z;
                }

                before = v;
            }

            // by hand: the same swing without the warmth the air gives to the walls
            double x = 0, u = 0, down = 0, first = double.NaN;
            for (int i = 1; double.IsNaN(first); i++)
            {
                double was = u;
                u += (9.80665 - (held * Math.Pow(air / (air - x), g) - room) * area / kg) * 1e-6;
                x += u * 1e-6;
                down = Math.Max(down, x);
                if (was > 0 && u <= 0) first = i * 1e-3;
            }

            double period = (turns[^1] - turns[0]) / (turns.Count - 1), due = 2 * first;
            _out.WriteLine($"{kg} kg on {air * 1000:F1} mm of air, {held - room:F0} Pa over the room's: {lowest * 1000:F2} mm down, {down * 1000:F2} by hand; a swing {period:F1} ms, {due:F1} by hand");
            ValidationRecord.Row("gas.piston-swing", due, period, "ms", 1, 0);
            Assert.InRange(lowest / down, 0.96, 1.02);
            Assert.InRange(period / due, 0.97, 1.03);
        }
    }
}
