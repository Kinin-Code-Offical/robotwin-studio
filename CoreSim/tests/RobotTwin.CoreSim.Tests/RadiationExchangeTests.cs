using System;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d4-11] Radiation between parts (Sandbox/WorldPhysics.Radiation.cs). The view factor of aligned parallel squares
    /// against Howell's catalogue (0.1998 at side = distance) and its limits; a PLA plate held at 100 °C warms a plate
    /// 10 mm above it by what the two-surface grey exchange gives for their faces (and their edges a little more), and one
    /// moved aside, out of its faces' view, next to nothing. [fizik-uyku] Plates at rest cast their views once, and one moved
    /// casts them again at once.
    /// </summary>
    public class RadiationExchangeTests
    {
        private readonly ITestOutputHelper _out;

        public RadiationExchangeTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        [Fact]
        public void TheViewFactorOfParallelSquaresIsHowellsAndKeepsItsLimits()
        {
            Assert.Equal(0.1998, WorldPhysics.ParallelViewFactor(1, 1, 1), 3);   // Howell C-11, X = Y = 1
            Assert.InRange(WorldPhysics.ParallelViewFactor(1, 1, 1e-3), 0.997, 1.0);   // close: each sees only the other
            Assert.InRange(WorldPhysics.ParallelViewFactor(1, 1, 100), 0, 1e-4);   // far: ≈ A/(πc²)
            Assert.Equal(WorldPhysics.ParallelViewFactor(0.2, 0.5, 0.3), WorldPhysics.ParallelViewFactor(0.5, 0.2, 0.3), 12);
        }

        private (double Upper, double Watts, double Lower, WorldPhysics P) Run(double offsetX)
        {
            const double s = 0.1, t = 0.003, gap = 0.01;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
            hot.IsStatic = true;
            hot.MassKg = 1240 * s * s * t;
            var cold = w.AddBody("box", s, s, t, new WorldPose { X = offsetX, Z = 0.5 + t + gap }, "PLA");
            cold.IsStatic = true;
            cold.MassKg = 1240 * s * s * t;
            cold.Parameters["temperature"] = "20";
            var p = WorldPhysics.Build(w, Geometry, null);
            for (int i = 0; i < 12000; i++)
            {
                p.SetTemperature(hot.Id, 100);
                p.Advance(0.05, null);
            }

            return (p.TemperatureOf(cold.Id), p.RadiationBetween(hot.Id, cold.Id), p.TemperatureOf(hot.Id), p);
        }

        [Fact]
        public void PlatesAtRestCastTheirViewsOnceAndAMovedOneAgain()
        {
            const double s = 0.1, t = 0.003, gap = 0.01;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
            hot.IsStatic = true;
            hot.MassKg = 1240 * s * s * t;
            var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + gap }, "PLA");
            cold.IsStatic = true;
            cold.MassKg = 1240 * s * s * t;
            var p = WorldPhysics.Build(w, Geometry, null);
            p.SetTemperature(hot.Id, 100);
            for (int i = 0; i < 200; i++) p.Advance(0.05, null);
            double facing = p.RadiationBetween(hot.Id, cold.Id);
            int atRest = p.ViewCasts;
            var body = System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, cold));
            body.Position += new Vec3(0.3, 0, 0);
            for (int i = 0; i < 20; i++) p.Advance(0.05, null);
            double aside = p.RadiationBetween(hot.Id, cold.Id);
            _out.WriteLine($"10 s at rest: {atRest} cast, {facing:F3} W across; moved aside: {p.ViewCasts} casts, {aside:F4} W");
            Assert.Equal(1, atRest);
            Assert.True(facing > 0.1, $"{facing} W");
            Assert.Equal(2, p.ViewCasts);
            Assert.True(Math.Abs(aside) < 5e-3, $"{aside} W");
        }

        [Fact]
        public void AHotPlateWarmsThePlateAboveItByRadiationAndNotOneAside()
        {
            var facing = Run(0);
            var aside = Run(0.3);
            double eps = 0.92, f = WorldPhysics.ParallelViewFactor(0.1, 0.1, 0.01);
            double t1 = facing.Lower + 273.15, t2 = facing.Upper + 273.15;
            double grey = 5.670374419e-8 * 0.01 * (t1 * t1 * t1 * t1 - t2 * t2 * t2 * t2) / (2 * (1 - eps) / eps + 1 / f);
            _out.WriteLine($"facing, 10 mm above (F {f:F4}): {facing.Upper:F2} °C, {facing.Watts:F3} W across (grey exchange {grey:F3} W); aside: {aside.Upper:F2} °C, {aside.Watts:F3} W");
            // the grey exchange of their faces alone: their 3 mm edges see each other's faces too (about +6 %), and the rays' grid
            // sees a close plate's rim a little fuller (+4 % at 10 mm)
            Assert.InRange(facing.Watts / grey, 0.97, 1.16);
            Assert.True(facing.Upper > 35, "the plate above is not warmed by the hot one");
            Assert.InRange(aside.Upper, 19.9, 20.5);   // a grazing view of its edge: a milliwatt, into the cell that sees it
            Assert.True(Math.Abs(aside.Watts) < 5e-3, "out of its face's view, next to nothing passes");
        }

        /// <summary>
        /// [isi-atis] Only the parts more than a quarter kelvin from the room cast rays: a plate at the room's temperature takes
        /// its share of the exchange from the hot plate's view of it, and the two pass what they pass when it casts its own (the
        /// same plate a few tenths of a kelvin warmer), within a percent of the conductance (0.3 %). Warming past the quarter
        /// kelvin, it adds its rays to the views that stand, which are not cast anew, and passes what a plate casting from the
        /// start does (0.1 %).
        /// </summary>
        [Fact]
        public void APlateAtTheRoomsTemperatureTakesItsShareFromTheHotOnesView()
        {
            (double G, int Casts, WorldPhysics P) Run(double coldC, int steps)
            {
                const double s = 0.1, t = 0.003, gap = 0.01;
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
                var cold = w.AddBody("box", s, s, t, new WorldPose { X = 0.02, Z = 0.5 + t + gap }, "PLA");
                foreach (var o in new[] { hot, cold })
                {
                    o.IsStatic = true;
                    o.MassKg = 1240 * s * s * t;
                }

                cold.Parameters["temperature"] = coldC.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var p = WorldPhysics.Build(w, Geometry, null);
                for (int i = 0; i < steps; i++)
                {
                    p.SetTemperature(hot.Id, 100);
                    p.Advance(0.05, null);
                }

                double th = p.TemperatureOf(hot.Id) + 273.15, tc = p.TemperatureOf(cold.Id) + 273.15;
                return (p.RadiationBetween(hot.Id, cold.Id) / (5.670374419e-8 * (th * th * th * th - tc * tc * tc * tc)), p.ViewCasts, p);
            }

            var alone = Run(20, 2);      // the cold plate casts none: within a quarter kelvin of the room
            var both = Run(20.4, 2);     // a few tenths warmer, it casts its own
            var warmed = Run(20, 400);   // warmed by the hot one past the quarter kelvin over 20 s, and its rays added
            var warmedBoth = Run(20.4, 400);
            _out.WriteLine($"A·F as conductance after 0.1 s: from the hot plate's view {alone.G * 1e4:F3} cm², from both {both.G * 1e4:F3} cm²; " +
                           $"after 20 s: warmed past the quarter kelvin {warmed.G * 1e4:F3} cm² ({warmed.Casts} cast), casting from the start {warmedBoth.G * 1e4:F3} cm²");
            Assert.InRange(alone.G / both.G, 0.99, 1.01);
            Assert.InRange(warmed.G / warmedBoth.G, 0.995, 1.005);   // the same views; the plates' fields warmed a little apart
            Assert.Equal(1, warmed.Casts);
        }

        /// <summary>
        /// [isi-kutu] A part whose centre of mass is set by hand keeps its solid where it was, and its rays leave from that solid's
        /// box, not from one about its centre of mass: the plate above the hot one, its centre of mass moved 30 mm along it,
        /// takes what it took (within a percent). Its rays left 30 mm to one side, a third of them from the air beyond its edge.
        /// </summary>
        [Fact]
        public void APartsRaysLeaveFromItsSolidWhereverItsCentreOfMassIs()
        {
            double Watts(bool shifted)
            {
                const double s = 0.1, t = 0.003, gap = 0.01;
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
                var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + gap }, "PLA");
                foreach (var o in new[] { hot, cold })
                {
                    o.IsStatic = true;
                    o.MassKg = 1240 * s * s * t;
                }

                cold.Parameters["temperature"] = "20.4";   // casting its own rays
                var p = WorldPhysics.Build(w, Geometry, null);
                if (shifted) System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, cold)).ShiftCentreOfMass(new Vec3(0.03, 0, 0));
                for (int i = 0; i < 2; i++)
                {
                    p.SetTemperature(hot.Id, 100);
                    p.Advance(0.05, null);
                }

                return p.RadiationBetween(hot.Id, cold.Id);
            }

            double plain = Watts(false), moved = Watts(true);
            _out.WriteLine($"the plate above takes {plain:F4} W; its centre of mass 30 mm along it, {moved:F4} W ({(moved / plain - 1) * 100:+0.00;-0.00} %)");
            Assert.InRange(moved / plain, 0.99, 1.01);
        }

        /// <summary>
        /// [perf] The exchange between the parts is refreshed every 20 ms, held between: the same temperatures as refreshed every
        /// step (a hot steel block and a hot aluminium one facing four cooler parts for 60 s, within 0.05 K, 0.1 % of the rise),
        /// and what leaves one part reaches another: over the pairs, the watts to and from the parts sum to nothing.
        /// </summary>
        [Fact]
        public void TheExchangesOwnRateGivesTheStepsTemperatures()
        {
            (double[] T, double Balance) Run(double every)
            {
                var w = new WorldDocument();
                w.Environment.FloorMaterial = "wood";
                string[] mats = { "ÇELİK", "ALÜMİNYUM", "PLA", "wood", "ÇELİK", "PLA" };
                for (int i = 0; i < 6; i++)
                {
                    var o = w.AddBody("box", 0.04, 0.12, 0.12, new WorldPose { X = 0.06 * i }, mats[i]);
                    if (i == 0) o.Parameters["temperature"] = "180";
                    if (i == 1) o.Parameters["temperature"] = "90";
                }

                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                p.RadiationEvery = every;
                for (int k = 0; k < 60000; k++) p.Advance(1e-3, null);
                double sum = 0;
                for (int i = 0; i < 6; i++)
                    for (int j = 0; j < 6; j++)
                        if (i != j) sum += p.RadiationBetween(w.Objects[i].Id, w.Objects[j].Id);
                return (w.Objects.Select(o => p.TemperatureOf(o.Id)).ToArray(), sum);
            }

            var (step, _) = Run(0);
            var (own, balance) = Run(WorldPhysics.RadiationInterval);
            for (int i = 0; i < 6; i++) _out.WriteLine($"part {i + 1}: every step {step[i]:F4} °C, every 20 ms {own[i]:F4} °C");
            _out.WriteLine($"pairs' watts, both ways: {balance:E2} W");
            Assert.All(step.Zip(own), x => Assert.True(Math.Abs(x.First - x.Second) < 0.05, $"{x.First} against {x.Second}"));
            Assert.True(Math.Abs(balance) < 1e-9, $"{balance} W made or lost between the parts");
            Assert.True(own[2] > 25.1, "the cool part facing them warms by it");
        }

        /// <summary>
        /// [isi-gorus] What the views hang on is where the parts stand against one another: a hot plate, a cool one and a roller
        /// carried off together and turned, and the roller turned on its own axis, keep the views cast once; the cool plate moved
        /// aside alone casts them again. A hot part cooling to the room and warming again keeps them too: a motor half a kelvin
        /// above the room cast them anew each half second.
        /// </summary>
        [Fact]
        public void PartsCarriedOffTogetherOrTurningOnTheirAxesKeepTheirViews()
        {
            const double s = 0.1, t = 0.003, gap = 0.01;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
            var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + gap }, "PLA");
            var roller = w.AddBody("box", 0.03, 0.03, 0.08, new WorldPose { X = 0.08, Z = 0.48 }, "PLA");
            foreach (var o in new[] { hot, cold, roller })
            {
                o.IsStatic = true;
                o.MassKg = 0.04;
            }

            WorldBodyGeometry Shape(WorldObject o) => ReferenceEquals(o, roller)
                ? new WorldBodyGeometry { Min = new Vec3(-0.015, -0.015, 0), Max = new Vec3(0.015, 0.015, 0.08), MassKg = 0.04, Shape = "cylinder-z" }
                : Geometry(o);
            var p = WorldPhysics.Build(w, Shape, null);
            SceneBody Body(WorldObject o) => System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, o));
            void Run(int steps)
            {
                for (int i = 0; i < steps; i++)
                {
                    p.SetTemperature(hot.Id, 100);
                    p.Advance(0.05, null);
                }
            }

            Run(40);
            int first = p.ViewCasts;
            var turn = Quat.FromAxisAngle(Vec3.UnitZ, 0.6) * Quat.FromAxisAngle(Vec3.UnitX, 0.2);
            var shift = new Vec3(0.4, -0.3, 0.1);
            foreach (var o in new[] { hot, cold, roller })
            {
                var b = Body(o);
                b.Position = turn.Rotate(b.Position) + shift;
                b.Orientation = turn * b.Orientation;
            }

            Run(20);
            var r = Body(roller);
            r.Orientation = r.Orientation * Quat.FromAxisAngle(Vec3.UnitZ, 1.3);   // about its own axis
            Run(20);
            int carried = p.ViewCasts;
            for (int i = 0; i < 40; i++)
            {
                p.SetTemperature(hot.Id, 20);
                p.SetTemperature(cold.Id, 20);
                p.SetTemperature(roller.Id, 20);
                p.Advance(0.05, null);
            }

            Run(20);
            int cooled = p.ViewCasts;
            Body(cold).Position += new Vec3(0.3, 0, 0);
            Run(20);
            _out.WriteLine($"cast {first}; carried off and turned {carried}; cooled and warmed {cooled}; one moved aside {p.ViewCasts}");
            Assert.Equal(1, first);
            Assert.Equal(1, carried);
            Assert.Equal(1, cooled);
            Assert.Equal(2, p.ViewCasts);
        }

        /// <summary>
        /// [gorus-artimli] A hot plate, a plate over it, a block beside them and a shutter that is slid in between the plates in
        /// three moves, then drawn out again: at each move only the rays that the shutter can change are looked at again (those
        /// that met it, thrown anew; the others asked whether it now comes before what they met; a part nothing moved against,
        /// left as it was). The plates and the block end at the temperatures they end at when every ray is thrown anew at every
        /// cast, to the last bit, and so does what they radiate to each other.
        /// </summary>
        [Fact]
        public void ViewsCastAgainOnlyWhereAPartMovedAreTheViewsCastAnew()
        {
            (double[] Temperatures, double[] Flows, int Casts, int InPart, (int Anew, int Asked, int Kept) Rays) Run(bool full)
            {
                WorldPhysics.ViewsInFull = full;
                try
                {
                    const double s = 0.1, t = 0.003;
                    var w = new WorldDocument();
                    w.Environment.AmbientC = 20;
                    var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
                    var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + 0.03 }, "PLA");
                    var block = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.09, Y = 0.02, Z = 0.49 }, "PLA");
                    var shutter = w.AddBody("box", 0.08, 0.12, 0.002, new WorldPose { X = -0.25, Z = 0.5 + t + 0.014 }, "PLA");
                    foreach (var o in new[] { hot, cold, block, shutter })
                    {
                        o.IsStatic = true;
                        o.MassKg = 0.03;
                    }

                    var p = WorldPhysics.Build(w, Geometry, null);
                    SceneBody Body(WorldObject o) => System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, o));
                    void Steps(int steps)
                    {
                        for (int i = 0; i < steps; i++)
                        {
                            p.SetTemperature(hot.Id, 100);
                            p.SetTemperature(block.Id, 60);
                            p.Advance(0.05, null);
                        }
                    }

                    Steps(40);
                    var rays = default((int, int, int));
                    foreach (double x in new[] { -0.12, -0.05, 0.0, -0.25 })
                    {
                        Body(shutter).Position = new Vec3(x, 0, Body(shutter).Position.Z);
                        Steps(30);
                        if (x == 0.0) rays = p.LastCastRays;
                    }

                    var ids = new[] { hot.Id, cold.Id, block.Id, shutter.Id };
                    return (System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(ids, id => p.TemperatureOf(id))),
                        new[] { p.RadiationBetween(hot.Id, cold.Id), p.RadiationBetween(hot.Id, block.Id), p.RadiationBetween(block.Id, cold.Id), p.RadiationBetween(hot.Id, shutter.Id) },
                        p.ViewCasts, p.ViewCastsInPart, rays);
                }
                finally
                {
                    WorldPhysics.ViewsInFull = false;
                }
            }

            var part = Run(false);
            var whole = Run(true);
            _out.WriteLine($"{part.Casts} casts, {part.InPart} of them of what moved only; the cast with the shutter between the plates: {part.Rays.Anew} rays thrown anew, {part.Rays.Asked} asked of the shutter alone, {part.Rays.Kept} left as they were " +
                $"({whole.Rays.Anew} when all are thrown); cold plate {part.Temperatures[1]:F4} °C, hot to cold {part.Flows[0]:F4} W");
            Assert.Equal(whole.Casts, part.Casts);
            Assert.Equal(0, whole.InPart);
            Assert.True(part.InPart >= 4, $"the moves' casts looked only at what moved ({part.InPart})");
            Assert.True(part.Rays.Anew < whole.Rays.Anew / 2, $"fewer than half the rays are thrown anew ({part.Rays.Anew} of {whole.Rays.Anew})");
            Assert.Equal(whole.Temperatures, part.Temperatures);   // to the last bit
            Assert.Equal(whole.Flows, part.Flows);
        }

        /// <summary>
        /// [donen-gorus] A square block spinning on the spot beside a hot plate, at 30 rad/s: over the half second between two casts
        /// it shows the plate every side more than twice, and the views cast at whatever angle it had then stand. Turned to
        /// another angle and left there, it is a part that has moved: cast again, once.
        /// </summary>
        [Fact]
        public void APartSpinningOnTheSpotDoesNotCastTheViewsAnew()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", 0.1, 0.1, 0.01, new WorldPose { Z = 0.5 }, "PLA");
            var block = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.03, Z = 0.56 }, "PLA");
            foreach (var o in new[] { hot, block })
            {
                o.IsStatic = true;
                o.MassKg = 0.04;
            }

            var p = WorldPhysics.Build(w, Geometry, null);
            SceneBody Body(WorldObject o) => System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, o));
            void Run(int steps)
            {
                for (int i = 0; i < steps; i++)
                {
                    p.SetTemperature(hot.Id, 100);
                    p.Advance(0.05, null);
                }
            }

            Run(40);
            int first = p.ViewCasts;
            var spinner = Body(block);
            spinner.IsKinematic = true;   // it goes where its own spin takes it, whatever it meets
            spinner.AngularVelocity = new Vec3(0, 0, 30);
            var before = spinner.Orientation;
            Run(60);
            int spinning = p.ViewCasts;
            double turned = 2 * Math.Acos(Math.Min(1, Math.Abs((before.Conjugate * spinner.Orientation).W)));
            spinner.AngularVelocity = Vec3.Zero;
            spinner.Orientation = before * Quat.FromAxisAngle(Vec3.UnitZ, 0.6);
            Run(40);
            _out.WriteLine($"cast {first}; three seconds spinning at 30 rad/s (it stands {turned:F2} rad off) {spinning}; stopped at another angle {p.ViewCasts}");
            Assert.Equal(1, first);
            Assert.Equal(1, spinning);
            Assert.Equal(2, p.ViewCasts);
        }

        /// <summary>
        /// [gorus-yayili] A cast thrown over the steps that follow it reads nothing that has moved on since: with a shutter
        /// sliding between two plates all the while, the views it gives are those of the same cast thrown whole in the step
        /// that asked for it and held for the same time, to the last bit.
        /// </summary>
        [Fact]
        public void ACastThrownOverTheStepsIsTheCastThrownAtOnce()
        {
            (double[] Temperatures, double[] Flows, int Casts, int Spread) Run(bool atOnce)
            {
                const double s = 0.1, t = 0.003;
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
                var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + 0.03 }, "PLA");
                var block = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.09, Y = 0.02, Z = 0.49 }, "PLA");
                var shutter = w.AddBody("box", 0.08, 0.12, 0.002, new WorldPose { X = -0.25, Z = 0.5 + t + 0.014 }, "PLA");
                foreach (var o in new[] { hot, cold, block, shutter })
                {
                    o.IsStatic = true;
                    o.MassKg = 0.03;
                }

                var p = WorldPhysics.Build(w, Geometry, null);
                p.ViewsThrownAtOnce = atOnce;
                SceneBody Body(WorldObject o) => System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, o));
                void Steps(int steps, double vx)
                {
                    for (int i = 0; i < steps; i++)
                    {
                        p.SetTemperature(hot.Id, 100);
                        p.SetTemperature(block.Id, 60);
                        // the shutter slides a tenth of a millimetre a step: 5 mm while a cast is under way
                        if (vx != 0) Body(shutter).Position += new Vec3(vx * 0.001, 0, 0);
                        p.Advance(0.001, null);
                    }
                }

                Steps(1200, 0);
                Steps(2500, 0.1);
                Steps(800, 0);
                var ids = new[] { hot.Id, cold.Id, block.Id, shutter.Id };
                return (System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(ids, id => p.TemperatureOf(id))),
                    new[] { p.RadiationBetween(hot.Id, cold.Id), p.RadiationBetween(hot.Id, block.Id), p.RadiationBetween(block.Id, cold.Id), p.RadiationBetween(hot.Id, shutter.Id) },
                    p.ViewCasts, p.ViewCastsSpread);
            }

            var over = Run(false);
            var once = Run(true);
            _out.WriteLine($"{over.Casts} casts, {over.Spread} of them thrown over the steps that followed; cold plate {over.Temperatures[1]:F6} °C, hot to cold {over.Flows[0]:F6} W");
            Assert.True(over.Spread >= 4, $"the casts while the shutter slid were thrown over the steps ({over.Spread})");
            Assert.Equal(once.Casts, over.Casts);
            Assert.Equal(once.Temperatures, over.Temperatures);   // to the last bit
            Assert.Equal(once.Flows, over.Flows);
        }

        /// <summary>
        /// [ilk-gorus] A world whose parts begin alike looks for the first time when one of them has warmed, in the middle of the
        /// run: that cast is thrown over the steps too. One that begins with a hot part exchanges from its first step on.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheFirstLookOfARunningWorldIsSpreadToo(bool hotFromTheStart)
        {
            const double s = 0.1, t = 0.003;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
            var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + 0.03 }, "PLA");
            foreach (var o in new[] { hot, cold })
            {
                o.IsStatic = true;
                o.MassKg = 0.03;
            }

            var p = WorldPhysics.Build(w, Geometry, null);
            void Steps(int steps, double celsius)
            {
                for (int i = 0; i < steps; i++)
                {
                    p.SetTemperature(hot.Id, celsius);
                    p.Advance(0.001, null);
                }
            }

            if (hotFromTheStart)
            {
                int steps = 0;
                for (; p.ViewCasts == 0 && steps < 1200; steps++) Steps(1, 100);   // (heat has a step of its own, longer than the run's)
                _out.WriteLine($"looked in step {steps}");
                Assert.True(steps <= 250, $"the first look came after {steps} ms");
                Assert.Equal((1, 0), (p.ViewCasts, p.ViewCastsSpread));
                Assert.True(p.RadiationBetween(hot.Id, cold.Id) > 0.05);
                return;   // (the cold plate looks too once it has warmed by a quarter of a kelvin: a part's own look, spread)
            }

            Steps(1200, 20);
            Assert.Equal((0, 0), (p.ViewCasts, p.ViewCastsSpread));
            Steps(1200, 100);
            Assert.Equal(1, p.ViewCasts);
            Assert.True(p.ViewCastsSpread >= 1);
            Assert.True(p.RadiationBetween(hot.Id, cold.Id) > 0.05);
        }

        /// <summary>
        /// [gorus-yayili] A cast's views take effect a fixed time after the poses they were cast from, whatever the step: a
        /// shutter put between two plates cuts their exchange <see cref="WorldPhysics.ViewLag"/> later than it does when the cast
        /// is thrown and applied in one step, with steps of a millisecond and of half a millisecond alike.
        /// </summary>
        [Theory]
        [InlineData(0.001)]
        [InlineData(0.0005)]
        public void ACastsViewsTakeEffectAFixedTimeAfterItsPoses(double h)
        {
            double Cut(bool spread)
            {
                const double s = 0.1, t = 0.003;
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
                var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + 0.03 }, "PLA");
                var shutter = w.AddBody("box", 0.12, 0.12, 0.002, new WorldPose { X = -0.4, Z = 0.5 + t + 0.014 }, "PLA");
                foreach (var o in new[] { hot, cold, shutter })
                {
                    o.IsStatic = true;
                    o.MassKg = 0.03;
                }

                var p = WorldPhysics.Build(w, Geometry, null);
                p.ViewsSpread = spread;
                SceneBody Body(WorldObject o) => System.Linq.Enumerable.First(p.Scene.Bodies, b => ReferenceEquals(b.Tag, o));
                double time = 0;
                void Step()
                {
                    p.SetTemperature(hot.Id, 100);
                    p.Advance(h, null);
                    time += h;
                }

                while (time < 1.2 - 1e-9) Step();
                double open = p.RadiationBetween(hot.Id, cold.Id);
                Assert.True(open > 0.05, $"the plates exchange heat while nothing is between them ({open:F4} W)");
                Body(shutter).Position = new Vec3(0, 0, Body(shutter).Position.Z);
                double moved = time;
                while (time < moved + 1.0)
                {
                    Step();
                    if (p.RadiationBetween(hot.Id, cold.Id) < 0.5 * open) return time - moved;
                }

                return double.NaN;
            }

            double atOnce = Cut(false), later = Cut(true);
            _out.WriteLine($"step {h * 1000:0.##} ms: the shutter cuts the exchange {atOnce * 1000:F1} ms after it is put in when the cast is applied at once, {later * 1000:F1} ms when it is thrown over the steps");
            Assert.True(atOnce <= WorldPhysics.ViewRecast + 2 * h, $"at the next cast ({atOnce:F4} s)");
            Assert.InRange(later - atOnce, WorldPhysics.ViewLag - 2 * h, WorldPhysics.ViewLag + 2 * h);
        }
    }
}
