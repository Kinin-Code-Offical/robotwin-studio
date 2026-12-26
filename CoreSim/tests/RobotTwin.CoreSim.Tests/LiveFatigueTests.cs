using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [canli-hasar] A rigid part that a load coming and going wears out parts after as many cycles as its material's S-N line gives the
    /// stress at its worst section; one under a steel's endurance limit never does; a warm one bears less; one that spins faster than it
    /// can hold itself flies apart.
    /// </summary>
    public class LiveFatigueTests
    {
        private readonly ITestOutputHelper _out;

        public LiveFatigueTests(ITestOutputHelper output) => _out = output;

        private const double B = 0.01, H = 0.012, L = 0.2, In = 0.96 * L;   // the first section is a twenty-fifth of the bar in

        private static (WorldDocument World, WorldObject Bar) Clamped(string material, double ambient = 20)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = ambient;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            var block = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 0.975 }, "ÇELİK");
            block.IsStatic = true;
            var bar = w.AddBody("box", L, B, H, new WorldPose { X = L / 2, Z = 1 - H / 2 }, material);
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            return (w, bar);
        }

        private static WorldPhysics Build(WorldDocument w)
        {
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var b in p.Scene.Bodies) b.LinearDrag = b.AngularDrag = 0;
            return p;
        }

        /// <summary>The push at the tip that bends the clamped bar to a stress.</summary>
        private static double PushFor(double stress) => stress * B * H * H / 6 / In;

        private static TimedLoad Tip(WorldObject bar, double force, TimedLoadShape shape, double hertz, double seconds) =>
            new TimedLoad { Id = "L" + (int)shape, Target = bar.Id, Kind = TimedLoadKind.Force, Z = -force, Start = 0, Duration = seconds, Shape = shape, Frequency = hertz, At = new[] { L / 2, 0, H } };

        [Theory]
        [InlineData(0.85, 0)]     // bent both ways
        [InlineData(0.45, 0.35)]  // about a pull that stays: Goodman
        public void ABarBentBackAndForthLastsAsItsSnLineSays(double swing, double stays)
        {
            var m = StructuralMaterial.For("ALÜMİNYUM");
            double amplitude = swing * m.Ultimate, mean = Math.Min(stays * m.Ultimate, m.Yield - amplitude), reversed = amplitude / (1 - mean / m.Ultimate);
            double top = 0.9 * m.Ultimate, expected = Math.Pow(10, 3 + 4 * Math.Log(top / reversed) / Math.Log(top / m.FatigueStrength));
            const double hertz = 25;   // forty steps a cycle: its peak is met within 0.3 %
            var (w, bar) = Clamped("ALÜMİNYUM");
            double seconds = 1.5 * expected / hertz;
            w.Loads = new List<TimedLoad> { Tip(bar, PushFor(swing * m.Ultimate), TimedLoadShape.Sine, hertz, seconds) };
            if (stays > 0) w.Loads.Add(Tip(bar, PushFor(stays * m.Ultimate), TimedLoadShape.Constant, 0, seconds));
            var p = Build(w);
            double half = 0;
            while (p.Breaks.Count == 0 && p.Scene.Time < seconds - 0.1)
            {
                p.Advance(p.Step, null);
                if (half == 0 && p.Scene.Time > expected / hertz / 2) half = p.PartLives.Single().Damage;
            }

            Assert.True(p.Breaks.Count > 0, "it did not wear out");
            var broke = p.Breaks[0];
            _out.WriteLine($"±{swing} of the strength about {stays}: {broke.Cycles:F0} cycles of {expected:F0}, half way its damage {half:F3}, {broke.Point.X * 1000:F1} mm from the clamp");
            ValidationRecord.Row(stays > 0 ? "fracture.worn-pulled" : "fracture.worn", expected, broke.Cycles, "", 0, 1);
            Assert.InRange(broke.Cycles / expected, 0.93, 1.1);
            Assert.InRange(half, 0.45, 0.55);
            Assert.InRange(broke.Point.X, 0, 0.1 * L);
            Assert.Equal(2, broke.Pieces);
        }

        [Fact]
        public void SteelUnderItsEnduranceLimitNeverWears()
        {
            var m = StructuralMaterial.For("ÇELİK");
            var (w, bar) = Clamped("ÇELİK");
            w.Loads = new List<TimedLoad> { Tip(bar, PushFor(0.95 * m.FatigueStrength), TimedLoadShape.Sine, 50, 10) };
            var p = Build(w);
            for (int i = 0; i < 3000; i++) p.Advance(p.Step, null);
            _out.WriteLine(string.Join("; ", p.PartLives.Select(x => $"{x.Damage} {x.PeakStress / 1e6:F1} MPa")));
            Assert.All(p.PartLives, x => Assert.Equal(0, x.Damage));
            Assert.Empty(p.Breaks);
        }

        /// <summary>
        /// [gevrek-yorulma] A glass bar wears by what pulls it, as its life map in a study says: pulled and let go, pressed and let go (a seventeenth as a pull), pulled and pressed by turns, and twisted
        /// to and fro, where the pull across the 45° plane is the twist's own stress. A steady twist beside a bending is a pull too, on a plane between them.
        /// </summary>
        [Theory]
        [InlineData("pulled")]
        [InlineData("pressed")]
        [InlineData("turned")]
        [InlineData("wrung")]
        public void AGlassBarWearsByWhatPullsIt(string how)
        {
            var m = StructuralMaterial.For("CAM");
            const double r = 0.005, l = 0.1, most = 25e6;
            var mesh = WorldPhysics.MeshOf(CollisionShape.Cylinder(r, l / 2))!;
            var mass = MassProperties.FromMesh(mesh, 2500);
            var section = SolidSections.Of(mesh, mass.PrincipalAxes, mass.Mass)!.Sections.First(s => Math.Abs(s.Normal.Z) > 0.99);
            double w = Math.PI * r * r * r / 4;
            var life = new PartFatigue("P", "bar", m, new[] { section }, 0);
            for (int i = 0; i <= 100 * 40; i++)
            {
                double a = 2 * Math.PI * i / 40.0, go = (1 - Math.Cos(a)) / 2;
                var force = section.Normal * (section.Area * (how == "pulled" ? most * go : how == "pressed" ? -4 * most * go : how == "turned" ? most * Math.Sin(a) : 0));
                life.Add(_ => (force, how == "wrung" ? new Vec3(0, 0, most * 2 * w * Math.Sin(a)) : Vec3.Zero), 1, i * 1e-3);
            }

            var stress = how == "wrung" ? new[] { 0, 0, 0, most, 0, 0 } : new[] { how == "pressed" ? -4 * most : most, 0, 0, 0, 0, 0 };
            double cycles = Fatigue.LifeMap(m, stress, how == "pulled" || how == "pressed")[0];
            _out.WriteLine($"{how}: lasts {100 / life.Damage:E3} times ({cycles:E3})");
            Assert.InRange(100 / life.Damage / cycles, 0.8, 1.25);   // (a round section of straight sides twists a little stiffer)

            // and the fibres of a flexible one
            var flex = new FlexFatigueLife("P", "strip", m, 0);
            if (how == "wrung") return;
            double high = how == "pressed" ? 0 : most, low = how == "pulled" ? 0 : how == "pressed" ? -4 * most : -most;
            Assert.Equal(1 / cycles, flex.CycleDamage(high - low, (high + low) / 2, 1), 1e-9 / cycles);
        }

        [Fact]
        public void ASteadyTwistTakesNothingOffAShaftThatBendsAsItTurns()
        {
            // Sines: what the shaft bears in bending it bears with a steady torque beside it, while neither makes it flow
            var m = StructuralMaterial.For("ÇELİK");
            const double r = 0.005, l = 0.1;
            var mesh = WorldPhysics.MeshOf(CollisionShape.Cylinder(r, l / 2))!;
            var mass = MassProperties.FromMesh(mesh, 7850);
            var sections = SolidSections.Of(mesh, mass.PrincipalAxes, mass.Mass)!.Sections.Where(s => Math.Abs(s.Normal.Z) > 0.99).ToList();
            double w = Math.PI * r * r * r / 4, bend = 230e6, twist = 60e6 * 2 * w, hold = 200e6 / Math.Sqrt(3) * 2 * w;

            double After(Func<double, Vec3> moment)
            {
                var life = new PartFatigue("P", "shaft", m, sections, 0);
                for (int i = 0; i <= 200 * 40; i++) life.Add(_ => (Vec3.Zero, moment(2 * Math.PI * i / 40.0)), 1, i * 1e-3);
                return life.Damage / 200;
            }

            double turning = After(a => new Vec3(bend * w * Math.Cos(a), bend * w * Math.Sin(a), 0));
            double twisted = After(a => new Vec3(bend * w * Math.Cos(a), bend * w * Math.Sin(a), twist));
            double wrung = After(a => new Vec3(0, 0, hold * Math.Sin(a)));   // τ alone: at von Mises' √3·τ
            double n1 = 1 / PartFatigue.Cycle(m, bend), n2 = 1 / PartFatigue.Cycle(m, 200e6);
            _out.WriteLine($"a turn takes {turning:E3} ({n1:E3}), with the twist {twisted:E3}; twisted to and fro {wrung:E3} ({n2:E3})");
            Assert.InRange(turning / n1, 0.85, 1.15);
            Assert.InRange(twisted / turning, 0.9, 1.25);
            Assert.InRange(wrung / n2, 0.85, 1.15);
        }

        [Fact]
        public void AWarmBarBearsLess()
        {
            const double warm = 55;
            var m = StructuralMaterial.For("PLA");
            double expected = B * H * H * m.Ultimate * m.UltimateFactor(warm) / (m.Elongation < 0.05 ? 6 : 4) / In;
            var (w, bar) = Clamped("PLA", warm);
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -2 * expected, Start = 0, Duration = 4, Rise = 4, At = new[] { L / 2, 0, H } } };
            var p = Build(w);
            double force = 0;
            while (p.Breaks.Count == 0 && p.Scene.Time < 3.9)
            {
                force = p.TimedLoadNow("L1") is { } now ? -now.Force.Z : 0;
                p.Advance(p.Step, null);
            }

            _out.WriteLine($"at {warm} °C broke at {force:F1} N of {expected:F1} ({m.UltimateFactor(warm):P0} of its cold strength)");
            ValidationRecord.Row("fracture.warm", expected, force, "N", 1, 1);
            Assert.Single(p.Breaks);
            Assert.InRange(force / expected, 0.97, 1.03);
        }

        [Fact]
        public void ABarSpunTooFastFliesApartAtItsMiddle()
        {
            // ρ·ω²·R²/2 across its middle
            var m = StructuralMaterial.For("ÇELİK");
            const double half = 0.1;
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Environment.AmbientC = 20;
            w.Environment.Fracture = true;
            w.Sdk.Aero.Drag = false;
            var bar = w.AddBody("box", 2 * half, 0.01, 0.01, new WorldPose { Z = 10 }, "ÇELİK");
            double density = Build(w).Scene.Bodies.Single(b => b.Tag == bar).Mass / (2 * half * 1e-4), expected = Math.Sqrt(2 * m.Ultimate / density) / half;
            double found = 0, from = 0;
            for (double share = 0.97; share < 1.035 && found == 0; share += 0.005)
            {
                w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Spin, Z = share * expected, Start = 0 } };
                var p = Build(w);
                for (int i = 0; i < 50; i++) p.Advance(p.Step, null);
                if (p.Breaks.Count > 0) (found, from) = (share * expected, Math.Abs(p.Breaks[0].Point.X));
            }

            _out.WriteLine($"flies apart from {found * 30 / Math.PI:F0} rpm of {expected * 30 / Math.PI:F0}, {from * 1000:F1} mm from its middle");
            ValidationRecord.Row("fracture.burst", expected * 30 / Math.PI, found * 30 / Math.PI, "rpm", 0, 1);
            Assert.InRange(found / expected, 0.98, 1.02);
            Assert.InRange(from, 0, 0.01);
        }
    }
}
