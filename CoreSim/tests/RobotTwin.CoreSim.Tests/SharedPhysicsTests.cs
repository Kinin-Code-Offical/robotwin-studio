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
        /// <summary>
        /// The temperature a part's heat gives (°C): its heat over its capacity; [e-render-fizik] a part with a temperature
        /// field is hotter in its middle than <see cref="WorldPhysics.TemperatureOf"/>'s hottest cell says of the whole of it.
        /// </summary>
        private static double Heat(WorldPhysics p, string id) => p.HeatFieldOf(id)?.Mean() ?? p.TemperatureOf(id);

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
                return 120 - Heat(p, bar.Id);
            }

            double rigid = Drop(false), flexible = Drop(true);
            _out.WriteLine($"5 s: rigid −{rigid:F3} K, flexible −{flexible:F3} K");
            Assert.True(rigid > 0.2, "the bar cools");
            ValidationRecord.Cells("flex.cool", ValidationRecord.Text("{0} K (rijit)", "{0} K (rigid)", ValidationRecord.Num(-rigid, "0.000")), new ValidationRecord.Cell(-flexible, "0.000", "K"),   // [d21-1b]
                new ValidationRecord.Cell(rigid - flexible, "+0.000", "K"), new ValidationRecord.Cell((flexible / rigid - 1) * 100, "+0", "", true));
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
            ValidationRecord.Cells("flex.push", new ValidationRecord.Cell(expected * 1000, "0.00", "mm"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} mm", "{0} / {1} mm", ValidationRecord.Num(root * 1000, "0.00"), ValidationRecord.Num(tip * 1000, "0.00")),
                new ValidationRecord.Cell((root - expected) * 1000, "+0.00", "mm"), new ValidationRecord.Cell((root / expected - 1) * 100, "+0.00", "", true));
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
        /// the contacts), bends it well past its own sag and rests on it, never with more energy than it fell with. On a damped
        /// ruler: bouncing twenty times on a ringing one, where it ends is a matter of its last micrometre.
        /// </summary>
        [Fact]
        public void ABallDroppedOnAFlexibleRulerLandsOnItAndBendsIt()
        {
            var w = new WorldDocument();
            var bar = Bar(w, flex: true, clamped: true);
            bar.Parameters[WorldPhysics.FlexDampingKey] = "0.1";
            var ball = w.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = L / 2 - 0.015, Z = 0.53 }, "steel");
            ball.MassKg = 0.05;
            var p = WorldPhysics.Build(w, Geometry, null);
            double z0 = p.FlexTip(bar.Id)!.Value.Z, lowest = 0, start = double.NaN, most = 0;
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(1e-3, null);
                lowest = Math.Min(lowest, p.FlexTip(bar.Id)!.Value.Z - z0);
                var body = p.Scene.Bodies.First(b => b.Tag == ball);   // about its middle, its turning with it
                double e = body.KineticEnergy + 0.05 * 9.81 * (body.Position.Z - 0.005);
                if (double.IsNaN(start)) start = e;
                most = Math.Max(most, e);
            }

            var rest = p.PoseOf(ball.Id)!.Value.Position;
            _out.WriteLine($"tip lowest {lowest * 1000:F2} mm, block rests at ({rest.X * 1000:F1}, {rest.Y * 1000:F1}, {rest.Z * 1000:F1}) mm, energy {start * 1000:F2} → most {most * 1000:F2} mJ");
            Assert.True(lowest < -0.002, "the landing bends the ruler");
            Assert.True(rest.Z > 0.49 && Math.Abs(rest.Y) < 0.005, "the block rests on the ruler");
            ValidationRecord.Cells("flex.drop-energy", ValidationRecord.Text("{0} mJ (başlangıç)", "{0} mJ (start)", ValidationRecord.Num(start * 1000, "0.00")),   // [d21-1b]
                new ValidationRecord.Cell(most * 1000, "0.00", "mJ"), new ValidationRecord.Cell((most - start) * 1000, "+0.00", "mJ"), new ValidationRecord.Cell((most / start - 1) * 100, "+0", "", true));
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
            ValidationRecord.Cells("flex.pla-warm", ValidationRecord.Text("×{0}", "×{0}", ValidationRecord.Num(expected, "0.000")), ValidationRecord.Text("×{0}", "×{0}", ValidationRecord.Num(warm / cold, "0.000")),   // [d21-1b]
                new ValidationRecord.Cell(warm / cold - expected, "+0.000"), new ValidationRecord.Cell((warm / cold / expected - 1) * 100, "+0.00", "", true));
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
                // [convection] still air over a 20 mm cube by Churchill and Chu's correlation at its temperature now, over its own share at rest
                // [malzeme-sicaklik] its c_p at its temperature (EN 1993-1-2)
                t -= (ConvectionReference.StillAir(0.02, t, 20, 0, ConvectionReference.CubeAtRest) + steel.Emissivity * sigma * (tk * tk + ta * ta) * (tk + ta)) * area * (t - 20) * dt / (c * steel.SpecificHeatAt(t) / steel.SpecificHeat);
            }

            double model = p.TemperatureOf(cube.Id);
            _out.WriteLine($"10 s: {model:F4} °C (heat balance {t:F4} °C)");
            ValidationRecord.Cells("heat.cube", new ValidationRecord.Cell(t, "0.0000", "°C"), new ValidationRecord.Cell(model, "0.0000", "°C"),   // [d21-1b]
                new ValidationRecord.Cell(model - t, "+0.0000", "K"), new ValidationRecord.Cell((model - t) / (80 - t) * 100, "+0.0", "", true));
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

                // (held clear of the glass's bottom, which would take its heat too)
                var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.02 }, "steel");
                block.IsStatic = true;
                block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
                block.Parameters["temperature"] = "80";
                w.Environment.AmbientC = 20;
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
                return 80 - p.TemperatureOf(block.Id);
            }

            double air = Drop(false), water = Drop(true);
            _out.WriteLine($"2 s: in air −{air:F3} K, in water −{water:F3} K");
            ValidationRecord.Cells("liq.block-cools", ValidationRecord.Cell.Of("—"),   // [d21-1b]
                ValidationRecord.Text("{0} K / {1} K", "{0} K / {1} K", ValidationRecord.Num(water, "0.000"), ValidationRecord.Num(air, "0.000")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Text("×{0}", "×{0}", ValidationRecord.Num(water / air, "0")));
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
            double lost = block.MassKg!.Value * steel.SpecificHeat * steel.SpecificHeatCurve!.Integral(p.TemperatureOf(block.Id), 80);   // [malzeme-sicaklik] ∫c_p dT
            double inWater = water.TotalMass * water.Kind.SpecificHeat * (p.TemperatureOf(liquid.Id) - 20);
            double inGlass = 0.21 * cam.SpecificHeat * (Heat(p, glass.Id) - 20);
            _out.WriteLine($"3 s: block −{80 - p.TemperatureOf(block.Id):F3} K ({lost:F1} J), water +{p.TemperatureOf(liquid.Id) - 20:F4} K ({inWater:F1} J), glass +{p.TemperatureOf(glass.Id) - 20:F4} K ({inGlass:F2} J)");
            Assert.True(lost > 50, "the block gives its heat to the water");
            ValidationRecord.Row("heat.block-water", 1, (inWater + inGlass) / lost, "", 3, 1);   // [d21-1b]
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
            {
                double mw = LiquidKind.Water.ViscosityAt(80), mg = LiquidKind.Glycerol.ViscosityAt(40);   // [d21-1b]
                ValidationRecord.Cells("liq.viscosity", ValidationRecord.Cell.Of("0,355 mPa·s / 0,284 Pa·s", "0.355 mPa·s / 0.284 Pa·s"),
                    ValidationRecord.Text("{0} mPa·s / {1} Pa·s", "{0} mPa·s / {1} Pa·s", ValidationRecord.Num(mw * 1000, "0.000"), ValidationRecord.Num(mg, "0.000")), ValidationRecord.Cell.Of("—"),
                    ValidationRecord.Text("{0} / {1} %", "{0} / {1} %", ValidationRecord.Num((mw / 0.355e-3 - 1) * 100, "+0.00"), ValidationRecord.Num((mg / 0.284 - 1) * 100, "+0.0")));
            }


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
            ValidationRecord.Cells("liq.honey", ValidationRecord.Cell.Of("~0,1", "~0.1"), new ValidationRecord.Cell(body.ViscosityFactor, "0.0000"), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));   // [d21-1b]
            Assert.InRange(t, 39.5, 40.5);
            Assert.InRange(body.ViscosityFactor, LiquidKind.Honey.ViscosityAt(t) / 10 * 0.999, LiquidKind.Honey.ViscosityAt(t) / 10 * 1.001);
        }

        /// <summary>
        /// [d4-6] A liquid's surface tension follows its temperature: water as the IAPWS table gives it from 0 to 100 °C,
        /// ethanol at 50 °C as measured (Vázquez et al. 1995), and a pool of water kept at 80 °C holds together with that.
        /// </summary>
        [Fact]
        public void ALiquidHoldsTogetherAsItsTemperatureLetsIt()
        {
            foreach (var (c, mnm) in new[] { (0.0, 75.65), (20.0, 72.74), (50.0, 67.94), (80.0, 62.67), (100.0, 58.91) })   // IAPWS
                Assert.InRange(LiquidKind.Water.SurfaceTensionAt(c) * 1000, mnm * 0.998, mnm * 1.002);
            Assert.InRange(LiquidKind.Ethanol.SurfaceTensionAt(50) * 1000, 19.89 * 0.99, 19.89 * 1.01);
            Assert.Equal(LiquidKind.Glycerol.SurfaceTension, LiquidKind.Glycerol.SurfaceTensionAt(20), 9);

            var w = new WorldDocument();
            const double ro = 0.035, height = 0.10, ri = ro - 0.0025 - 0.0005;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = "80";
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.03, new WorldPose { Z = 0.0065 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["temperature"] = "80";
            w.Environment.AmbientC = 80;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 100; i++) p.Advance(1e-3, null);
            var body = p.Liquids.Single().Body;
            double t = p.TemperatureOf(water.Id);
            _out.WriteLine($"water at {t:F2} °C: surface tension ×{body.SurfaceTensionFactor:F4} ({LiquidKind.Water.SurfaceTensionAt(t) * 1000:F2} mN/m)");
            {
                // [d21-1b] water within how much of IAPWS, ethanol at 50 °C, the solver's factor in an 80 °C pool
                double worst = new[] { (0.0, 75.65), (20.0, 72.74), (50.0, 67.94), (80.0, 62.67), (100.0, 58.91) }.Max(x => Math.Abs(LiquidKind.Water.SurfaceTensionAt(x.Item1) * 1000 / x.Item2 - 1)) * 100;
                double eth = LiquidKind.Ethanol.SurfaceTensionAt(50) * 1000, factor = 62.67 / 72.74;
                ValidationRecord.Cells("liq.surface-tension", ValidationRecord.Text("75,65 / 72,74 / 67,94 / 62,67 / 58,91 mN/m; 19,89 mN/m; ×{0}", "75.65 / 72.74 / 67.94 / 62.67 / 58.91 mN/m; 19.89 mN/m; ×{0}", ValidationRecord.Num(factor, "0.0000")),
                    ValidationRecord.Text("{0} içinde; {1} mN/m; ×{2}", "within {0}; {1} mN/m; ×{2}", ValidationRecord.Pct(worst, "0.0"), ValidationRecord.Num(eth, "0.00"), ValidationRecord.Num(body.SurfaceTensionFactor, "0.0000")),
                    ValidationRecord.Cell.Of("—"),
                    ValidationRecord.Text("≤ {0}; {1}; {2}", "≤ {0}; {1}; {2}", ValidationRecord.Pct(worst, "0.0"), ValidationRecord.Pct((eth / 19.89 - 1) * 100, "+0.0"), ValidationRecord.Pct((body.SurfaceTensionFactor / factor - 1) * 100, "+0.00")));
            }

            Assert.InRange(body.SurfaceTensionFactor, 62.67 / 72.74 * 0.99, 62.67 / 72.74 * 1.01);
        }

        /// <summary>
        /// [shared] A liquid boils where its vapour pressure meets the room's (Antoine): water at 99.997 °C at sea level and
        /// 93.4 °C at 2000 m (steam tables 93.4), ethanol at 78.3 °C, sea water half a degree above water; an oil does not.
        /// Its latent heat falls as it warms (Watson): water's 2.49 MJ/kg at 20 °C (steam tables 2.454), 2.38 at 60 °C (2.359).
        /// </summary>
        [Fact]
        public void ALiquidBoilsWhereItsVapourPressureMeetsTheRooms()
        {
            Assert.InRange(LiquidKind.Water.BoilingPointAt(101325), 99.9, 100.1);
            Assert.InRange(LiquidKind.Water.BoilingPointAt(RobotTwin.CoreSim.Sdk.Atmosphere.PressureAt(101325, 2000)), 93.4 - 0.3, 93.4 + 0.3);
            Assert.InRange(LiquidKind.Ethanol.BoilingPointAt(101325), 78.37 - 0.3, 78.37 + 0.3);
            Assert.InRange(LiquidKind.SeaWater.BoilingPointAt(101325), 100.3, 100.8);
            Assert.True(double.IsPositiveInfinity(LiquidKind.Oil.BoilingPointAt(101325)));
            Assert.InRange(LiquidKind.Water.LatentHeatAt(20), 2.454e6 * 0.98, 2.454e6 * 1.02);
            Assert.InRange(LiquidKind.Water.LatentHeatAt(60), 2.359e6 * 0.98, 2.359e6 * 1.02);   // steam tables 2358.5 kJ/kg

            // a world on a 2000 m plateau boils its water there
            var (w, _, liquid) = GlassOf("water", 20, 0.02);
            w.Sdk.Atmosphere.AltitudeM = 2000;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            p.Advance(0.06, null);
            _out.WriteLine($"boiling points: sea level {LiquidKind.Water.BoilingPointAt(101325):F3} °C, 2000 m {p.Liquids.Single().BoilingTemperature:F2} °C, ethanol {LiquidKind.Ethanol.BoilingPointAt(101325):F2} °C");
            {
                double sea = LiquidKind.Water.BoilingPointAt(101325), high = p.Liquids.Single().BoilingTemperature, eth = LiquidKind.Ethanol.BoilingPointAt(101325);   // [d21-1b]
                ValidationRecord.Cells("liq.boiling-point", ValidationRecord.Cell.Of("100,00 / 93,4 / 78,37 °C", "100.00 / 93.4 / 78.37 °C"),
                    ValidationRecord.Text("{0} / {1} / {2} °C", "{0} / {1} / {2} °C", ValidationRecord.Num(sea, "0.000"), ValidationRecord.Num(high, "0.00"), ValidationRecord.Num(eth, "0.00")),
                    ValidationRecord.Text("{0} / {1} / {2} °C", "{0} / {1} / {2} °C", ValidationRecord.Num(sea - 100, "+0.000"), ValidationRecord.Num(high - 93.4, "+0.00"), ValidationRecord.Num(eth - 78.37, "+0.00")),
                    ValidationRecord.Cell.Of("—"));
                double l20 = LiquidKind.Water.LatentHeatAt(20) / 1e6, l60 = LiquidKind.Water.LatentHeatAt(60) / 1e6;
                ValidationRecord.Cells("liq.latent", ValidationRecord.Cell.Of("2,454 / 2,359 MJ/kg", "2.454 / 2.359 MJ/kg"),
                    ValidationRecord.Text("{0} / {1} MJ/kg", "{0} / {1} MJ/kg", ValidationRecord.Num(l20, "0.000"), ValidationRecord.Num(l60, "0.000")),
                    ValidationRecord.Text("{0} / {1} MJ/kg", "{0} / {1} MJ/kg", ValidationRecord.Num(l20 - 2.454, "+0.000"), ValidationRecord.Num(l60 - 2.359, "+0.000")),
                    ValidationRecord.Text("{0} / {1} %", "{0} / {1} %", ValidationRecord.Num((l20 / 2.454 - 1) * 100, "+0.0"), ValidationRecord.Num((l60 / 2.359 - 1) * 100, "+0.0")));
            }

            Assert.InRange(p.Liquids.Single().BoilingTemperature, 93.1, 93.7);
        }

        /// <summary>
        /// [shared] A liquid evaporates off its free surface: the heat-mass analogy (Chilton–Colburn) carries its vapour away as
        /// natural convection carries its heat. A square metre of water in a room loses as much as Shah's (2012) correlation of
        /// measured pool evaporation gives, E = 35·ρ_w·(ρ_r − ρ_w)^⅓·(W_w − W_r) kg/m²h (±15 %, his own scatter), lukewarm to
        /// 80 °C. A glass of 80 °C water in a 20 °C room loses most of its heat by evaporating, and what evaporates leaves it.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void ALiquidEvaporatesAsAPoolDoes()
        {
            static double Pv(double t) => LiquidKind.Water.VapourPressure(t);
            static double Moist(double t, double pv) => ((101325 - pv) * 0.028965 + pv * 0.018015) / (8.314462 * (t + 273.15));
            var pools = new System.Collections.Generic.List<(double Ours, double Shah)>();   // [d21-1b] 25, 40, 60, 80 °C into a 20 °C room at 50 %
            foreach (var (hot, air, rh) in new[] { (25.0, 20.0, 0.5), (30.0, 20.0, 0.5), (40.0, 20.0, 0.5), (60.0, 20.0, 0.5), (80.0, 20.0, 0.5), (30.0, 25.0, 0.3), (50.0, 25.0, 0.6) })
            {
                WorldPhysics.SurfaceExchange(LiquidKind.Water, hot, air, rh, 101325, 1, out double ours);
                double pw = Pv(hot), pr = rh * Pv(air);
                double ww = 0.622 * pw / (101325 - pw), wr = 0.622 * pr / (101325 - pr);
                double shah = 35 * Moist(hot, pw) * Math.Pow(Moist(air, pr) - Moist(hot, pw), 1.0 / 3) * (ww - wr) / 3600;
                _out.WriteLine($"1 m² of {hot} °C water, {air} °C air at {rh * 100} %: {ours * 3600:F3} kg/h (Shah {shah * 3600:F3})");
                if (air == 20 && rh == 0.5 && hot != 30) pools.Add((ours * 3600, shah * 3600));
                Assert.InRange(ours, 0.85 * shah, 1.15 * shah);
            }

            string F(double v) => v < 10 ? "0.000" : "0.00";
            ValidationRecord.Cells("liq.evaporation", ValidationRecord.Cell.Of(string.Join(" / ", pools.Select(x => ValidationRecord.Num(x.Shah, F(x.Shah)).Tr)) + " kg/h", string.Join(" / ", pools.Select(x => ValidationRecord.Num(x.Shah, F(x.Shah)).En)) + " kg/h"),
                ValidationRecord.Cell.Of(string.Join(" / ", pools.Select(x => ValidationRecord.Num(x.Ours, F(x.Ours)).Tr)) + " kg/h", string.Join(" / ", pools.Select(x => ValidationRecord.Num(x.Ours, F(x.Ours)).En)) + " kg/h"),
                ValidationRecord.Cell.Of(string.Join(" / ", pools.Select(x => ValidationRecord.Num(x.Ours - x.Shah, "+" + F(x.Shah)).Tr)) + " kg/h", string.Join(" / ", pools.Select(x => ValidationRecord.Num(x.Ours - x.Shah, "+" + F(x.Shah)).En)) + " kg/h"),
                ValidationRecord.Nums("+0.0", "%", " / ", pools.Select(x => (x.Ours / x.Shah - 1) * 100).ToArray()));

            // a small dish evaporates faster for each square metre than a pool, its boundary layer thinner
            WorldPhysics.SurfaceExchange(LiquidKind.Water, 40, 20, 0.5, 101325, 1, out double pool);
            WorldPhysics.SurfaceExchange(LiquidKind.Water, 40, 20, 0.5, 101325, 0.003, out double dish);
            Assert.True(dish / 0.003 > 1.3 * pool);

            var (w, glass, water) = GlassOf("water", 20, 0.03);
            water.Parameters["temperature"] = "80";
            w.Sdk.Atmosphere.Humidity = 0.5;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            var l = p.Liquids.Single();
            double mass0 = l.Body.TotalMass;
            int count0 = l.Body.Count;
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            double share = l.EvaporationHeat / (l.EvaporationHeat + l.GAir * (l.Temperature - 20));
            _out.WriteLine($"80 °C water, 20 °C room at 50 %: {l.Evaporation * 1e6 * 60:F1} mg/min off {l.Surface * 1e4:F1} cm² ({l.Evaporation / l.Surface * 3600:F2} kg/m²h), " +
                           $"{l.EvaporationHeat:F1} W of its {l.EvaporationHeat + l.GAir * (l.Temperature - 20):F1} W to the air by evaporating ({share * 100:F0} %); " +
                           $"{l.Evaporated * 1e3:F3} g gone in 2 s, {count0 - l.Body.Count} particles");
            ValidationRecord.Cells("liq.evaporation-share", ValidationRecord.Cell.Of("—"), new ValidationRecord.Cell(share * 100, "0", "", percentFirst: true), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));   // [d21-1b]
            Assert.InRange(share, 0.5, 0.9);
            Assert.InRange((count0 - l.Body.Count) * l.Body.Mass, l.Evaporated - l.Body.Mass, l.Evaporated);
            Assert.InRange(mass0 - l.Body.TotalMass, l.Evaporated - l.Body.Mass, l.Evaporated);
        }

        /// <summary>
        /// [shared] Every material in the app's list is the same material to every model: its structure and heat (the material
        /// itself, not PLA), its contacts (a known surface, not plastic), the app's mass estimate (its density) and a flexible
        /// body's stiffness. Looked up through the contact table's name, a flexible glass strip was PLA (E 3.5 GPa for 70);
        /// copper, lead, balsa and PET had plastic's contacts; and PİRİNÇ and ÇİNKO, lowered without their dotted İ, were PLA
        /// everywhere.
        /// </summary>
        [Fact]
        public void EveryListedMaterialIsTheSameMaterialToEveryModel()
        {
            var lib = Design.PartLibrary.Default;
            foreach (var name in RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.Names)
            {
                var s = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(name);
                Assert.True(name == "PLA" || s.Name != RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("PLA").Name, name + " is itself");
                Assert.True(Materials.IsKnown(name), name + " has its own contacts");
                double density = MechatronicSystem.DensityOf(name);
                Assert.True(Math.Abs(density - s.Density) <= 0.15 * s.Density, $"{name}: the app's mass estimate {density} kg/m³ against {s.Density}");
                var w = new WorldDocument();
                var strip = w.AddBody("box", 0.2, 0.02, 0.002, new WorldPose(), name);
                strip.Parameters[WorldPhysics.FlexKey] = "true";
                double ei = WorldPhysics.FlexSection(strip, WorldPhysics.FlexSize(strip), 0.01).EIa;
                Assert.Equal(s.E * 0.02 * 0.002 * 0.002 * 0.002 / 12, ei, 9);
            }

            // and every metal of it shadows a radio as a metal does (copper, lead and invar passed 2.4 GHz as plastic)
            foreach (var metal in new[] { "ÇELİK", "ALÜMİNYUM", "PİRİNÇ", "ÇİNKO", "BAKIR", "KURŞUN", "İNVAR" })
                Assert.Equal(20, RobotTwin.CoreSim.Sandbox.Radio.WorldRadio.RadioLossDb(new WorldDocument().AddBody("box", 0.1, 0.1, 0.1, new WorldPose(), metal)), 9);
        }

        /// <summary>A glass (0.21 kg) holding a column of liquid at a temperature, the room and the glass at it too.</summary>
        private static (WorldDocument World, WorldObject Glass, WorldObject Liquid) GlassOf(string liquid, double tempC, double column)
        {
            var w = new WorldDocument();
            const double ro = 0.035, height = 0.10, bottom = 0.006, ri = ro - 0.0025 - 0.0005;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.MassKg = 0.21;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = tempC.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var body = w.AddBody("cylinder", 2 * ri, 2 * ri, column, new WorldPose { Z = bottom + 0.0005 }, "PLA");
            body.Parameters["liquid"] = liquid;
            body.Parameters["temperature"] = tempC.ToString(System.Globalization.CultureInfo.InvariantCulture);
            w.Environment.AmbientC = tempC;
            return (w, glass, body);
        }

        /// <summary>
        /// [shared] A warm liquid takes more room: its density follows its temperature (water by Kell's equation, 971.8 kg/m³ at
        /// 80 °C; ethanol by its β). A glass filled with 80 °C water holds 971.8 kg/m³ of it; a column of 20 °C water warmed to
        /// 80 °C stands as much taller as its density fell (2.7 %): the particles keep their mass and are held to the warm density.
        /// </summary>
        [Fact]
        public void AWarmLiquidTakesMoreRoom()
        {
            Assert.Equal(998.2, LiquidKind.Water.DensityAt(20), 9);
            Assert.InRange(LiquidKind.Water.DensityAt(80), 971.8 - 0.1, 971.8 + 0.1);    // CRC: 971.80
            Assert.InRange(LiquidKind.Water.DensityAt(4), 999.95, 1000.0);              // its densest
            Assert.InRange(LiquidKind.Ethanol.DensityAt(60), 756.3 - 0.1, 756.3 + 0.1);   // 789.3 / (1 + 1.09e-3 · 40)

            var (hw, _, hot) = GlassOf("water", 80, 0.03);
            var hp = WorldPhysics.Build(hw, new Automation.ApproximateGeometry(hw, Design.PartLibrary.Default).GeometryOf, null);
            Assert.InRange(hp.Liquids.Single().Body.TotalMass / WorldPhysics.LiquidVolume(hot), 971.8 - 0.1, 971.8 + 0.1);

            double Height(bool warm)
            {
                var (w, _, _) = GlassOf("water", 20, 0.03);
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
                if (warm) p.Liquids.Single().T = 80;   // warmed through (the test is about its density, not how long heating takes)
                for (int i = 0; i < 900; i++) p.Advance(1e-3, null);
                var body = p.Liquids.Single().Body;
                double z = 0;
                for (int i = 0; i < body.Count; i++) z += body.Position(i).Z;
                return z / body.Count - 0.006;   // its centre over the glass's floor: half its height
            }

            double cold = Height(false), warmed = Height(true), expected = LiquidKind.Water.DensityAt(20) / LiquidKind.Water.DensityAt(80);
            _out.WriteLine($"centre of the column: at 20 °C {cold * 1000:F3} mm, warmed to 80 °C {warmed * 1000:F3} mm: ×{warmed / cold:F4} (densities ×{expected:F4})");
            ValidationRecord.Cells("heat.water-column", ValidationRecord.Text("×{0}", "×{0}", ValidationRecord.Num(expected, "0.0000")),   // [d21-1b]
                ValidationRecord.Text("×{0}", "×{0}", ValidationRecord.Num(warmed / cold, "0.0000")), new ValidationRecord.Cell(warmed / cold - expected, "+0.0000"),
                ValidationRecord.Text("{0} (artışın)", "{0} (of the rise)", ValidationRecord.Pct(((warmed / cold - 1) / (expected - 1) - 1) * 100, "+0")));
            Assert.InRange(warmed / cold, 1 + (expected - 1) * 0.7, 1 + (expected - 1) * 1.3);
        }

        /// <summary>
        /// [shared] Water at its boiling point stays there and what more heat comes in boils it away: a 600 °C steel block dropped
        /// into 99.5 °C water in a 100 °C room. The heat the block loses is what warms the water to 100 °C and the glass, plus the
        /// latent heat (2.257 MJ/kg) of what boiled away, which left the water's surface as particles.
        /// </summary>
        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void BoilingWaterStaysAtItsBoilingPointAndWhatBoilsAwayTakesItsLatentHeat()
        {
            var (w, glass, liquid) = GlassOf("water", 99.5, 0.03);
            w.Environment.AmbientC = 100;
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.045 }, "steel");
            block.MassKg = 7850 * 0.02 * 0.02 * 0.02;
            block.Parameters["temperature"] = "600";
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
            var water = p.Liquids.Single();
            int before = water.Body.Count;
            double mass0 = water.Body.TotalMass;
            for (int i = 0; i < 3000; i++) p.Advance(1e-3, null);
            var steel = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel");
            var cam = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("CAM");
            double lost = block.MassKg!.Value * steel.SpecificHeat * steel.SpecificHeatCurve!.Integral(p.TemperatureOf(block.Id), 600);   // [malzeme-sicaklik] ∫c_p dT
            double warmed = mass0 * LiquidKind.Water.SpecificHeat * (water.Temperature - 99.5);
            double inGlass = 0.21 * cam.SpecificHeat * (Heat(p, glass.Id) - 99.5);
            double latent = (water.Boiled + water.Evaporated) * LiquidKind.Water.LatentHeat;   // boiled, and evaporated off its surface
            int gone = before - water.Body.Count;
            double vapour = water.Boiled + water.Evaporated;
            var boiling = p.DrainEvents().FirstOrDefault(e => e.Message.Contains("kaynıyor"));
            _out.WriteLine($"3 s: block −{600 - p.TemperatureOf(block.Id):F1} K ({lost:F0} J); water {water.Temperature:F4} °C ({warmed:F0} J), " +
                           $"glass {p.TemperatureOf(glass.Id):F3} °C ({inGlass:F1} J), boiled {water.Boiled * 1000:F3} g ({latent:F0} J, {gone} particles); " +
                           $"balance {(warmed + inGlass + latent) / lost:F4}; event: {boiling?.Message}");
            Assert.InRange(water.Temperature, 99.99, 100.0 + 1e-9);
            Assert.True(water.Boiled > 1e-4, "the block boils some of it away");
            Assert.InRange(gone * water.Body.Mass, vapour - water.Body.Mass, vapour);
            // the 100 °C room's air gives the water and the glass a little heat of its own (0.03 %)
            ValidationRecord.Row("heat.boiling", 1, (warmed + inGlass + latent) / lost, "", 4, 2);   // [d21-1b]
            Assert.InRange((warmed + inGlass + latent) / lost, 0.95, 1.002);
            Assert.NotNull(boiling);
            Assert.Equal(PhysicsEventKind.Information, boiling!.Kind);   // a change of state, not a knock (it was heard and listed as one)
        }

        /// <summary>
        /// [shared] A body shadows the radios where the physics has it now, turned as it is: a steel door moved between two radios
        /// shadows their ray (less than its own 20 dB: the waves bend round its edges), knocked over it no longer does, and a steel body named in English shadows as one named in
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
            Assert.InRange(m.Propagation.ObstacleLossDb(a, b, out int crossed), 8, 20);
            Assert.Equal(1, crossed);
            turn = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // knocked over: it lies flat, below the ray
            m.Advance(0.03, 0.01);
            Assert.InRange(m.Propagation.ObstacleLossDb(a, b, out crossed), 0, 1);
            Assert.Equal(0, crossed);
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
            // [cok-oranli] the flexible body's substep: its pieces' own with multi-rate steps, the scene's without
            double Substep() => p.Scene.MultiRate ? p.Scene.Bodies.Min(x => x.SubstepLimit) : p.Scene.MaxSubstep;
            double own = Substep();
            Assert.True(own < 5e-4, "the pieces ask for a finer substep than the default");
            p.Scene.MaxSubstep = 5e-4;   // an analysis's accuracy, set after the build
            p.Advance(1e-3, null);
            Assert.InRange(Substep(), own * 0.999, own * 1.001);
            p.SubstepScale = 0.5;   // the time-step check
            p.Advance(1e-3, null);
            Assert.InRange(Substep(), own * 0.4995, own * 0.5005);
            Assert.NotNull(p.FlexTip(bar.Id));
        }
    }
}
