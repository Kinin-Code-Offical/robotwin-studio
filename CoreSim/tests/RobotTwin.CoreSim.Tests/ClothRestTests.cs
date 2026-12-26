using System;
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
    /// [kumas-uyku] A cloth comes to rest: it lies on what it lies on without a quiver, sleeps, goes on pressing on what bears it, and wakes when something stirs it. A tablecloth
    /// that had hung still for a minute was worked out in full in every step, and most never hung still: each step let it sink by some micrometres and lifted it again.
    /// </summary>
    public class ClothRestTests
    {
        private readonly ITestOutputHelper _out;

        public ClothRestTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Built(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        private static void Run(WorldPhysics p, double seconds)
        {
            for (int i = 0, n = (int)Math.Round(seconds * 1000); i < n; i++) p.Advance(1e-3, null);
        }

        private static double Fastest(ClothSheet c) => c.Velocities.Max(v => v.Length);

        /// <summary>A cloth over a box of 8 cm on a table, its edges over the table's.</summary>
        private static (WorldPhysics P, ClothSheet? Cloth, SceneBody Box) OverABox(bool covered = true)
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.4, 0.4, 0.7, new WorldPose(), "AHŞAP").IsStatic = true;
            var box = w.AddBody("box", 0.08, 0.08, 0.08, new WorldPose { Z = 0.7 }, "AHŞAP");
            if (covered) Cover(w);
            var p = Built(w);
            return (p, p.Cloths.SingleOrDefault(), p.BodiesOf(box.Id).Single());
        }

        private static void Cover(WorldDocument w)
        {
            var cloth = w.AddBody("box", 0.5, 0.5, 0.0003, new WorldPose { Z = 0.79 }, "fabric");
            cloth.MassKg = 0.15 * 0.25;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
        }

        /// <summary>A flag held by its edge on a pole.</summary>
        private static (WorldPhysics P, ClothSheet Flag, SceneBody Pole) OnAPole(bool stands = true, double air = 0)
        {
            var w = new WorldDocument();
            w.Environment.WindX = air;
            var pole = w.AddBody("box", 0.02, 0.02, 1.6, new WorldPose(), "AHŞAP");
            pole.IsStatic = stands;
            var flag = w.AddBody("box", 0.3, 0.0003, 0.2, new WorldPose { X = 0.16, Z = 1.35 }, "fabric");
            flag.MassKg = 0.15 * 0.3 * 0.2;
            flag.Parameters[WorldPhysics.ClothKey] = "true";
            flag.Parameters["cloth.pin"] = "edge";
            flag.Parameters["cloth.cells"] = "8";
            w.Joints.Add(new WorldJoint { Id = "hoist", Kind = WorldJointKind.Fixed, ObjectA = flag.Id, ObjectB = pole.Id, AnchorX = 0.01, AnchorZ = 1.45 });
            var p = Built(w);
            return (p, p.Cloths.Single(), p.BodiesOf(pole.Id).First());
        }

        /// <summary>
        /// The cloth over the box lies still within seconds and sleeps; the box pushed under it wakes it, and it lies still again where the box took it. Before, points at the
        /// table's edge went on at 25–50 mm/s for as long as it was left. [kumas-fren] And the box, struck to 0.5 m/s, stopped after 11 mm, as if the cloth of 37 g held it:
        /// it goes three quarters as far as without the cloth, which rides on it and is pushed along in front.
        /// </summary>
        [Fact]
        public void AClothOverABoxComesToRestAndWakesWithTheBox()
        {
            var (p, sheet, box) = OverABox();
            var c = sheet!;
            double slept = -1;
            for (int i = 0; i < 120 && slept < 0; i++)
            {
                Run(p, 0.1);
                if (c.Asleep) slept = 0.1 * (i + 1);
            }

            var lies = c.Positions.ToArray();
            Run(p, 0.5);
            double went = Enumerable.Range(0, lies.Length).Max(k => (c.Positions[k] - lies[k]).Length);
            double stood = box.Position.X;
            p.Scene.Wake(box);
            box.Velocity = new Vec3(0.5, 0, 0);
            Run(p, 0.05);
            bool woke = !c.Asleep;
            Run(p, 0.25);
            var (q, _, bare) = OverABox(covered: false);
            Run(q, 0.2);
            double from = bare.Position.X;
            q.Scene.Wake(bare);
            bare.Velocity = new Vec3(0.5, 0, 0);
            Run(q, 0.3);
            _out.WriteLine($"asleep after {slept:0.0} s; moved {went * 1e6:0.000} µm in the next half second; the box went {(box.Position.X - stood) * 1e3:0.0} mm, bare {(bare.Position.X - from) * 1e3:0.0} mm");
            Assert.InRange(slept, 0.1, 12);
            Assert.Equal(0, went);
            Assert.True(woke);
            Assert.InRange((box.Position.X - stood) / (bare.Position.X - from), 0.6, 0.95);
        }

        /// <summary>
        /// [kumas-kenar] A cloth that reaches 2 to 20 mm over the table's edge lies still too. The triangles across the edge were let go of whenever a corner of theirs was as deep, so
        /// the row past the edge fell for a step and was caught again, at 12–20 mm/s for ever.
        /// </summary>
        [Theory]
        [InlineData(0.304, 0, false)]
        [InlineData(0.31, 10, false)]
        [InlineData(0.32, 0, true)]
        [InlineData(0.34, 10, false)]
        [InlineData(0.4, 0, true)]   // [kumas-nokta] a point of it just over the table's corner
        public void AClothALittleOverATablesEdgeLiesStill(double wide, double yaw, bool box)
        {
            var w = new WorldDocument();
            if (box) w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 0.23 }, "PLA");
            w.AddBody("box", 0.3, 0.3, 0.2, new WorldPose(), "AHŞAP").IsStatic = true;
            w.AddBody("box", wide, wide, 0.0004, new WorldPose { Z = 0.21, Yaw = yaw }, "PAMUK").Parameters[WorldPhysics.ClothKey] = "true";
            var p = Built(w);
            var c = p.Cloths.Single();
            for (int i = 0; i < 80 && !c.Asleep; i++) Run(p, 0.1);
            _out.WriteLine($"{wide * 1e3:0} mm at {yaw}°: {Fastest(c) * 1e3:0.000} mm/s, asleep {c.Asleep}");
            Assert.True(c.Asleep);
        }

        /// <summary>
        /// [kumas-nokta] A stiff sheet on a narrow ledge stands while its middle is over the ledge and tips over once it is past its edge, whatever its cells: it is pushed where
        /// the ledge is. Pushed at its triangles' middles, one of eleven cells stood with its middle 8 mm past a ledge of 20 mm.
        /// </summary>
        [Theory]
        [InlineData("6")]
        [InlineData("8")]
        [InlineData("11")]
        public void AStiffSheetTipsOnceItsMiddleIsPastItsLedge(string cells)
        {
            foreach (double ledge in new[] { 0.02, 0.03 })
            {
                Assert.True(Stands(ledge, ledge / 2 - 1e-3), $"{ledge * 1e3:0} mm: tips with its middle 1 mm within the edge");
                Assert.False(Stands(ledge, ledge / 2 + 1e-3), $"{ledge * 1e3:0} mm: stands with its middle 1 mm past the edge");
            }

            bool Stands(double ledge, double off)
            {
                var w = new WorldDocument();
                w.AddBody("box", ledge, 0.2, 0.2, new WorldPose(), "AHŞAP").IsStatic = true;
                var sheet = w.AddBody("box", 0.3, 0.06, 0.002, new WorldPose { Z = 0.2006, X = off }, "PLA");
                sheet.Parameters[WorldPhysics.ClothKey] = "true";
                sheet.Parameters["cloth.cells"] = cells;
                var p = Built(w);
                Run(p, 2);
                return p.Cloths.Single().Positions.Min(q => q.Z) > 0.15;
            }
        }

        /// <summary>
        /// A cup stands on a tablecloth, the cloth's corners still swinging, without a quiver of its own: it went up and down at 0.22 mm/s for ever, and the cloth's
        /// points at the table's corners at 5 mm/s.
        /// </summary>
        [Fact]
        public void ACupOnATableclothStandsStill()
        {
            var w = new WorldDocument();
            w.AddBody("box", 0.4, 0.4, 0.7, new WorldPose(), "AHŞAP").IsStatic = true;
            var cloth = w.AddBody("box", 0.5, 0.5, 0.0003, new WorldPose { Z = 0.705 }, "fabric");
            cloth.MassKg = 0.15 * 0.25;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            var cup = w.AddBody("cylinder", 0.06, 0.06, 0.09, new WorldPose { Z = 0.72, X = 0.05 }, "CAM");
            var p = Built(w);
            var c = p.Cloths.Single();
            c.Damping = 3;   // (the swing of its edges is not what is asked after)
            var b = p.BodiesOf(cup.Id).Single();
            Run(p, 3);
            double fastest = 0, sheet = 0, low = double.MaxValue, high = double.MinValue;
            for (int i = 0; i < 300; i++)
            {
                Run(p, 1e-3);
                (low, high) = (Math.Min(low, b.Position.Z), Math.Max(high, b.Position.Z));
                (fastest, sheet) = (Math.Max(fastest, b.Velocity.Length), Math.Max(sheet, Fastest(c)));
            }

            _out.WriteLine($"the cup at most {fastest * 1e3:0.0000} mm/s, {(high - low) * 1e6:0.00} µm up and down; the cloth's fastest point {sheet * 1e3:0.000} mm/s");
            Assert.InRange(fastest, 0, 2e-5);
            Assert.InRange(sheet, 0, 1.5e-3);

            // the cloth falls asleep under it and bears it on; a push of a tenth of a newton moves neither, one of three newtons takes the cup along
            for (int i = 0; i < 80 && !c.Asleep; i++) Run(p, 0.1);
            Assert.True(c.Asleep);
            var stood = b.Position;
            Run(p, 2);
            double drift = (b.Position - stood).Length;
            Assert.True(c.Asleep);
            Pushed(0.1, 0.2);
            double held = (b.Position - stood).Length;
            Pushed(3, 0.1);
            double went = (b.Position - stood).Length;
            _out.WriteLine($"asleep, the cup went {drift * 1e6:0.0000} µm in two seconds; pushed by 0.1 N {held * 1e6:0.0} µm, by 3 N {went * 1e3:0.0} mm");
            Assert.InRange(drift, 0, 1e-6);
            Assert.InRange(held, 0, 2e-4);
            Assert.InRange(went, 2e-3, 0.1);

            void Pushed(double newtons, double seconds)
            {
                for (int i = 0; i < seconds * 1000; i++)
                {
                    b.AddForce(new Vec3(newtons, 0, 0));
                    p.Advance(1e-3, null);
                }
            }
        }

        /// <summary>A flag that hangs still sleeps, and wakes when the wind rises, when it is pushed on and when gravity turns.</summary>
        [Theory]
        [InlineData("wind")]
        [InlineData("push")]
        [InlineData("gravity")]
        [InlineData("pin")]
        public void AHangingClothWakesWhenWhatItHangsInChanges(string what)
        {
            var (p, c, _) = OnAPole();
            Run(p, 2.5);
            Assert.True(c.Asleep);
            var hung = c.Positions.ToArray();
            int free = Enumerable.Range(0, c.Positions.Count).Last(k => !c.IsPinned(k)), held = Enumerable.Range(0, c.Positions.Count).First(c.IsPinned);
            if (what == "wind") p.Scene.Wind = new Vec3(0, 3, 0);
            else if (what == "push") c.Push(free, new Vec3(0, 0.002, 0));
            else if (what == "gravity") p.Scene.Gravity = new Vec3(0, 2, -9.6);
            else c.MovePin(held, c.PinLocal(held) + new Vec3(0, 0.005, 0));
            for (int i = 0; i < 100; i++) p.Scene.StepCloth(c);
            double went = Enumerable.Range(0, hung.Length).Max(k => (c.Positions[k] - hung[k]).Length);
            _out.WriteLine($"{what}: {went * 1e3:0.00} mm in a tenth of a second");
            Assert.False(c.Asleep);
            Assert.InRange(went, 1e-3, 0.2);
        }
    }

    internal static class ClothSteps
    {
        /// <summary>One millisecond of the sheet alone, with the scene as it was set by hand (the world would set its own wind again).</summary>
        public static void StepCloth(this PhysicsScene scene, ClothSheet c) => c.Step(scene, 1e-3);
    }
}
