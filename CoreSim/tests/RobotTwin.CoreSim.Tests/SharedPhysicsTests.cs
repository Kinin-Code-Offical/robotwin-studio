using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [shared] A body made of several solids (a flexible body's pieces) is still one object to everything else in the world:
    /// the heat it holds and loses, a constant push on it, a trigger zone it reaches into, a ball that lands on it. Each check
    /// sets the flexible body beside the same rigid one (or against theory): the two must agree wherever bending plays no part.
    /// </summary>
    public class SharedPhysicsTests
    {
        private readonly ITestOutputHelper _out;

        public SharedPhysicsTests(ITestOutputHelper output) => _out = output;

        private const double L = 0.30, B = 0.025, H = 0.002;   // a 300 × 25 × 2 mm steel bar
        private static readonly double Mass = 7850 * L * B * H;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private static WorldObject Bar(WorldDocument w, bool flex, bool clamped)
        {
            var bar = w.AddBody("box", L, B, H, new WorldPose { Z = 0.5 }, "steel");
            bar.MassKg = Mass;
            bar.IsStatic = clamped;
            if (flex) bar.Parameters[WorldPhysics.FlexKey] = "true";
            return bar;
        }

        /// <summary>
        /// [shared] Hot steel cools by its whole surface against its whole heat capacity: a flexible bar and the same rigid bar,
        /// both at 120 °C in still 20 °C air, lose the same heat (their pieces are one body to the heat model).
        /// </summary>
        [Fact]
        public void AFlexibleBarCoolsAsTheSameRigidBarDoes()
        {
            double Drop(bool flex)
            {
                var w = new WorldDocument();
                var bar = Bar(w, flex, clamped: true);
                bar.Parameters["temperature"] = "120";
                var p = WorldPhysics.Build(w, Geometry, null);
                for (int i = 0; i < 5000; i++) p.Advance(1e-3, null);
                return 120 - p.TemperatureOf(bar.Id);
            }

            double rigid = Drop(false), flexible = Drop(true);
            _out.WriteLine($"5 s: rigid −{rigid:F3} K, flexible −{flexible:F3} K");
            Assert.True(rigid > 0.2, "the bar cools");
            Assert.InRange(flexible, rigid * 0.98, rigid * 1.02);
        }

        /// <summary>
        /// [shared] A constant push acts on the body's centre of mass (as on a rigid body): in free fall without gravity a
        /// flexible bar pushed across its thin side moves as a whole, F/m, its two ends together, without turning.
        /// </summary>
        [Fact]
        public void AConstantPushMovesAFlexibleBarAsAWhole()
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            var bar = Bar(w, flex: true, clamped: false);
            const double force = 0.5, t = 0.2;
            bar.Parameters[WorldPhysics.ConstantForceKey] = "0,0,0.5";
            var p = WorldPhysics.Build(w, Geometry, null);
            var before = p.FlexPieces(bar.Id)!;
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var after = p.FlexPieces(bar.Id)!;
            double expected = 0.5 * force / Mass * t * t;
            double root = after[0].Position.Z - before[0].Position.Z, tip = after[^1].Position.Z - before[^1].Position.Z;
            _out.WriteLine($"0.2 s: root +{root * 1000:F2} mm, tip +{tip * 1000:F2} mm (F/m: {expected * 1000:F2})");
            Assert.InRange(root, expected * 0.97, expected * 1.03);
            Assert.InRange(tip, expected * 0.97, expected * 1.03);
        }

        /// <summary>[shared] A trigger zone around the free end of a clamped flexible ruler sees the ruler: its tip is in it.</summary>
        [Fact]
        public void ATriggerZoneSeesTheTipOfAFlexibleRuler()
        {
            var w = new WorldDocument();
            var bar = Bar(w, flex: true, clamped: true);
            var zone = w.AddBody("box", 0.04, 0.06, 0.04, new WorldPose { X = L / 2 - 0.01, Z = 0.48 }, "PLA");
            zone.IsStatic = true;
            zone.Parameters[WorldPhysics.TriggerKey] = "true";
            var p = WorldPhysics.Build(w, Geometry, null);
            p.Advance(0.01, null);
            Assert.Contains(bar.Id, p.TriggerOccupants(zone.Id));
        }

        /// <summary>
        /// [shared] A 50 g steel block dropped on the free end of a clamped flexible ruler lands on it (the pieces are solids for
        /// the contacts), bends it well past its own sag and rests on it, never with more energy than it fell with. At the
        /// pieces' own substep (ω·h ≤ 6) it gained up to five times its energy and walked off; the contacts take ω·h ≤ 1.5.
        /// </summary>
        [Fact]
        public void ABallDroppedOnAFlexibleRulerLandsOnItAndBendsIt()
        {
            var w = new WorldDocument();
            var bar = Bar(w, flex: true, clamped: true);
            var ball = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = L / 2 - 0.015, Z = 0.53 }, "steel");
            ball.MassKg = 0.05;
            var p = WorldPhysics.Build(w, Geometry, null);
            double z0 = p.FlexTip(bar.Id)!.Value.Z, lowest = 0, start = double.NaN, most = 0;
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(1e-3, null);
                lowest = Math.Min(lowest, p.FlexTip(bar.Id)!.Value.Z - z0);
                var m = p.MotionOf(ball.Id)!.Value;
                double e = 0.5 * 0.05 * m.Velocity.LengthSquared + 0.05 * 9.81 * m.Position.Z;
                if (double.IsNaN(start)) start = e;
                most = Math.Max(most, e);
            }

            var rest = p.PoseOf(ball.Id)!.Value.Position;
            _out.WriteLine($"tip lowest {lowest * 1000:F2} mm, block rests at ({rest.X * 1000:F1}, {rest.Y * 1000:F1}, {rest.Z * 1000:F1}) mm, energy {start * 1000:F2} → most {most * 1000:F2} mJ");
            Assert.True(lowest < -0.002, "the landing bends the ruler");
            Assert.True(rest.Z > 0.49 && Math.Abs(rest.Y) < 0.005, "the block rests on the ruler");
            Assert.True(most <= start * 1.001, "no energy from nowhere");
        }

        /// <summary>
        /// [shared] A flexible PLA ruler in 55 °C air (near PLA's 60 °C glass transition) sags by 1/E(T): its springs follow
        /// the material's stiffness at its temperature, as the heat model has it.
        /// </summary>
        [Fact]
        public void AWarmPlaRulerSagsAsItsStiffnessAtThatTemperatureSays()
        {
            double Sag(double ambient)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = ambient;
                var ruler = w.AddBody("box", 0.15, 0.02, 0.003, new WorldPose { Z = 0.5 }, "PLA");
                ruler.MassKg = 1240 * 0.15 * 0.02 * 0.003;
                ruler.IsStatic = true;
                ruler.Parameters[WorldPhysics.FlexKey] = "true";
                ruler.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
                var p = WorldPhysics.Build(w, Geometry, null);
                double z0 = p.FlexTip(ruler.Id)!.Value.Z;
                for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
                return z0 - p.FlexTip(ruler.Id)!.Value.Z;
            }

            var pla = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("PLA");
            double cold = Sag(25), warm = Sag(55), expected = pla.ModulusFactor(25) / pla.ModulusFactor(55);
            _out.WriteLine($"sag 25 °C {cold * 1000:F3} mm, 55 °C {warm * 1000:F3} mm: ×{warm / cold:F3} (1/E(T): ×{expected:F3})");
            Assert.InRange(warm / cold, expected * 0.97, expected * 1.03);
        }

        /// <summary>
        /// [thermal] A 20 mm steel cube at 80 °C held still in 20 °C air cools as its lumped heat balance says, C·dT/dt =
        /// −(h_c + h_r)·A·(T − T∞), with natural convection 10.45 W/m²K and steel's radiation at ε 0.3. The network's sweeps
        /// each re-solved the step from the last sweep's temperature: it cooled three times too fast.
        /// </summary>
        [Fact]
        public void AHotCubeCoolsInStillAirAsItsHeatBalanceSays()
        {
            var w = new WorldDocument();
            var cube = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.5 }, "steel");
            cube.MassKg = 7850 * 8e-6;
            cube.IsStatic = true;
            cube.Parameters["temperature"] = "80";
            w.Environment.AmbientC = 20;
            var p = WorldPhysics.Build(w, Geometry, null);
            var steel = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel");
            double c = 7850 * 8e-6 * steel.SpecificHeat, area = 6 * 0.02 * 0.02, t = 80;
            const double dt = 1e-3, sigma = 5.670374419e-8;
            for (int i = 0; i < 10000; i++)
            {
                p.Advance(dt, null);
                double tk = t + 273.15, ta = 293.15;
                t -= (10.45 + steel.Emissivity * sigma * (tk * tk + ta * ta) * (tk + ta)) * area * (t - 20) * dt / c;
            }

            double model = p.TemperatureOf(cube.Id);
            _out.WriteLine($"10 s: {model:F4} °C (heat balance {t:F4} °C)");
            Assert.InRange(80 - model, (80 - t) * 0.99, (80 - t) * 1.01);
        }

        /// <summary>
        /// [shared] A steel block at 80 °C dropped into a glass of 20 °C water gives its heat to the water through the face the
        /// water wets (still water ~500 W/m²K), far faster than the same block cools in air.
        /// </summary>
        [Fact]
        public void AHotBlockCoolsFarFasterInWaterThanInAir()
        {
            double Drop(bool water)
            {
                var w = new WorldDocument();
                const double ro = 0.035, height = 0.10, wall = 0.0025, bottom = 0.006, ri = ro - wall - 0.0005;
                var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
                glass.IsStatic = true;
                glass.Parameters["tube.wall"] = "0.0025";
                glass.Parameters["tube.bottom"] = "0.006";
                if (water)
                {
                    var liquid = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.05, new WorldPose { Z = bottom + 0.0005 }, "PLA");
                    liquid.Parameters["liquid"] = "water";
                    liquid.Parameters["temperature"] = "20";
                    liquid.MassKg = 998.2 * Math.PI * ri * ri * 0.05;
                }

                var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.065 }, "steel");
                block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
                block.Parameters["temperature"] = "80";
                w.Environment.AmbientC = 20;
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
                return 80 - p.TemperatureOf(block.Id);
            }

            double air = Drop(false), water = Drop(true);
            _out.WriteLine($"2 s: in air −{air:F3} K, in water −{water:F3} K");
            Assert.True(water > 15 * air, "water takes the heat far faster than air");
            Assert.InRange(water, 1.0, 8.0);
        }

        /// <summary>
        /// [shared] The heat a hot steel block loses in a glass of water is what the water and the glass gain (the air takes
        /// little in 3 s): the water warms by Q/(m·c_p) with water's 4182 J/kg·K, one temperature for all of it.
        /// </summary>
        [Fact]
        public void TheWaterTakesTheHeatAHotBlockLoses()
        {
            var w = new WorldDocument();
            const double ro = 0.035, height = 0.10, wall = 0.0025, bottom = 0.006, ri = ro - wall - 0.0005;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.MassKg = 0.21;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            var liquid = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.05, new WorldPose { Z = bottom + 0.0005 }, "PLA");
            liquid.Parameters["liquid"] = "water";
            liquid.Parameters["temperature"] = "20";
            liquid.MassKg = 998.2 * Math.PI * ri * ri * 0.05;
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.065 }, "steel");
            block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
            block.Parameters["temperature"] = "80";
            w.Environment.AmbientC = 20;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var steel = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel");
            var cam = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("CAM");
            var water = p.Liquids.Single().Body;
            double lost = block.MassKg!.Value * steel.SpecificHeat * (80 - p.TemperatureOf(block.Id));
            double inWater = water.TotalMass * water.Kind.SpecificHeat * (p.TemperatureOf(liquid.Id) - 20);
            double inGlass = 0.21 * cam.SpecificHeat * (p.TemperatureOf(glass.Id) - 20);
            _out.WriteLine($"3 s: block −{80 - p.TemperatureOf(block.Id):F3} K ({lost:F1} J), water +{p.TemperatureOf(liquid.Id) - 20:F4} K ({inWater:F1} J), glass +{p.TemperatureOf(glass.Id) - 20:F4} K ({inGlass:F2} J)");
            Assert.True(lost > 50, "the block gives its heat to the water");
            Assert.InRange((inWater + inGlass) / lost, 0.97, 1.0);
        }

        /// <summary>
        /// [shared] A liquid's viscosity follows its temperature (Andrade's μ(T), fitted to the handbook): water at 80 °C, glycerol
        /// and honey at 40 °C as the tables give them, and a pool of honey kept at 40 °C flows in the solver with that viscosity.
        /// </summary>
        [Fact]
        public void ALiquidFlowsAsThickAsItsTemperatureMakesIt()
        {
            Assert.InRange(LiquidKind.Water.ViscosityAt(80), 0.355e-3 * 0.98, 0.355e-3 * 1.02);       // CRC: 0.355 mPa·s
            Assert.InRange(LiquidKind.Glycerol.ViscosityAt(40), 0.284 * 0.97, 0.284 * 1.03);         // CRC: 0.284 Pa·s
            Assert.InRange(LiquidKind.Honey.ViscosityAt(40), 0.8, 1.2);                              // ~1 Pa·s at 40 °C
            Assert.Equal(LiquidKind.Water.Viscosity, LiquidKind.Water.ViscosityAt(20), 9);

            var w = new WorldDocument();
            const double ro = 0.035, height = 0.10, wall = 0.0025, bottom = 0.006, ri = ro - wall - 0.0005;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = "40";
            var honey = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.03, new WorldPose { Z = bottom + 0.0005 }, "PLA");
            honey.Parameters["liquid"] = "honey";
            honey.Parameters["temperature"] = "40";
            honey.MassKg = 1420 * Math.PI * ri * ri * 0.03;
            w.Environment.AmbientC = 40;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var body = p.Liquids.Single().Body;
            double t = p.TemperatureOf(honey.Id);
            _out.WriteLine($"honey at {t:F2} °C: viscosity ×{body.ViscosityFactor:F4} ({LiquidKind.Honey.ViscosityAt(t):F3} Pa·s)");
            Assert.InRange(t, 39.5, 40.5);
            Assert.InRange(body.ViscosityFactor, LiquidKind.Honey.ViscosityAt(t) / 10 * 0.999, LiquidKind.Honey.ViscosityAt(t) / 10 * 1.001);
        }

        /// <summary>
        /// [shared] A body shadows the radios where the physics has it now, turned as it is: a steel door moved between two radios
        /// blocks 20 dB of their ray, knocked over it no longer does, and a steel body named in English shadows as one named in
        /// Turkish.
        /// </summary>
        [Fact]
        public void AMovingSteelBodyShadowsTheRadiosWhereItIsNow()
        {
            var w = new WorldDocument();
            var door = w.AddBody("box", 0.5, 0.05, 1.0, new WorldPose { X = 3 }, "steel");
            var at = new Vec3(3, 0, 0);
            var turn = Quat.Identity;
            var m = RobotTwin.CoreSim.Sandbox.Radio.WorldRadio.Build(w, null, Design.PartLibrary.Default, o => at, o => turn);
            Vec3 a = new Vec3(0, -1, 0.5), b = new Vec3(0, 1, 0.5);
            m.Advance(0.01, 0.01);
            Assert.Equal(0, m.Propagation.ObstacleLossDb(a, b, out _), 6);
            at = Vec3.Zero;   // the door swings shut between them
            m.Advance(0.02, 0.01);
            Assert.Equal(20, m.Propagation.ObstacleLossDb(a, b, out int crossed), 6);
            Assert.Equal(1, crossed);
            turn = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // knocked over: it lies flat, below the ray
            m.Advance(0.03, 0.01);
            Assert.Equal(0, m.Propagation.ObstacleLossDb(a, b, out _), 6);
            foreach (var name in new[] { "steel", "çelik", "Aluminium", "alüminyum" })
                Assert.Equal(20, RobotTwin.CoreSim.Sandbox.Radio.WorldRadio.RadioLossDb(w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), name)), 6);
            Assert.Equal(4, RobotTwin.CoreSim.Sandbox.Radio.WorldRadio.RadioLossDb(w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), "wood")), 6);
            Assert.Equal("steel", door.Material);
        }

        /// <summary>
        /// [shared] An analysis sets its own accuracy's substep after the world is built: a flexible body keeps the finer one it
        /// needs, and the time-step check's half step halves it too.
        /// </summary>
        [Fact]
        public void AnAnalysisSubstepNeverCoarsensAFlexibleBodysOwn()
        {
            var w = new WorldDocument();
            var bar = Bar(w, flex: true, clamped: true);
            var p = WorldPhysics.Build(w, Geometry, null);
            double own = p.Scene.MaxSubstep;
            Assert.True(own < 5e-4, "the pieces ask for a finer substep than the default");
            p.Scene.MaxSubstep = 5e-4;   // an analysis's accuracy, set after the build
            p.Advance(1e-3, null);
            Assert.InRange(p.Scene.MaxSubstep, own * 0.999, own * 1.001);
            p.SubstepScale = 0.5;   // the time-step check
            p.Advance(1e-3, null);
            Assert.InRange(p.Scene.MaxSubstep, own * 0.4995, own * 0.5005);
            Assert.NotNull(p.FlexTip(bar.Id));
        }
    }
}
