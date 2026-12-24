using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kumas-zar] [kagit-kat] [d2-11] A sheet as a grid of particles (Mechanics/Cloth.cs) against what is measured of
    /// real ones: its bending (Peirce's cantilever, the textile test ASTM D1388), its stretch (a block hung on a strip), its
    /// draping and friction, a flag in the wind, a paper strip folded flat keeping its crease where a cloth springs back,
    /// and a falling sheet's speed against the air's pressure on a flat plate.
    /// </summary>
    public class ClothTests
    {
        private readonly ITestOutputHelper _out;

        public ClothTests(ITestOutputHelper output) => _out = output;

        // a medium cotton: 150 g/m², 5 kN/m along warp and weft, shear 50 N/m, bending rigidity 1e-4 N·m
        private static readonly SheetStiffness Cotton = new SheetStiffness(5000, 5000, 50, 1e-4, 1e-4, 0.15);

        private static ClothSheet Flat(string id, int nx, int ny, double lu, double lv, SheetStiffness s, Vec3 origin, string material = "fabric",
            double yieldMoment = 0, double hardening = 0, double thickness = 3e-4) =>
            new ClothSheet(id, nx, ny, lu, lv, thickness, s, (i, j) => origin + new Vec3(i * lu / (nx - 1), j * lv / (ny - 1), 0), material, yieldMoment, hardening);

        private static void Run(PhysicsScene scene, ClothSheet cloth, double seconds, double dt = 1e-3, Action<int>? each = null)
        {
            int n = (int)Math.Round(seconds / dt);
            for (int i = 0; i < n; i++)
            {
                scene.Step(dt);
                cloth.Step(scene, dt);
                each?.Invoke(i);
            }
        }

        /// <summary>
        /// Peirce (1930): a strip held flat at one end and overhanging by l bends its tip down so that the chord from the
        /// edge to the tip makes θ with the horizontal, c = l·[cos(θ/2)/(8·tan θ)]^⅓ its bending length (B/w)^⅓. At l = 2c
        /// the chord stands at 41.5°.
        /// </summary>
        [Fact]
        public void AStripOverhangingTwiceItsBendingLengthBendsTo41Degrees()
        {
            double w = Cotton.Areal * 9.81, c = Math.Pow(Cotton.BendU / w, 1.0 / 3);
            int nx = 32;
            double dx = 2 * c / (nx - 2);   // two particles held, the rest overhang
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var cloth = Flat("strip", nx, 4, dx * (nx - 1), 0.025, Cotton, new Vec3(0, 0, 1));
            cloth.Damping = 5;
            for (int j = 0; j < 4; j++)
            {
                cloth.Pin(cloth.Index(0, j), null);
                cloth.Pin(cloth.Index(1, j), null);
            }

            Run(scene, cloth, 3);
            var edge = cloth.Positions[cloth.Index(1, 1)];
            var tip = (cloth.Positions[cloth.Index(nx - 1, 1)] + cloth.Positions[cloth.Index(nx - 1, 2)]) / 2;
            double theta = Math.Atan2(edge.Z - tip.Z, tip.X - edge.X), l = 2 * c;
            double cSim = l * Math.Pow(Math.Cos(theta / 2) / (8 * Math.Tan(theta)), 1.0 / 3);
            _out.WriteLine($"bending length {c * 1000:F2} mm, overhang {l * 1000:F2} mm: chord at {theta * 180 / Math.PI:F2}° (Peirce 41.5°); its bending length from that {cSim * 1000:F2} mm");
            ValidationRecord.Row("cloth.peirce", c * 1000, cSim * 1000, "mm", 2, 1);
            Assert.InRange(cSim, 0.95 * c, 1.05 * c);
        }

        /// <summary>A 200 × 50 mm strip hung from its top edge with a 0.5 kg block on its bottom one stretches by F·L/(Y·W).</summary>
        [Fact]
        public void AStripCarryingABlockStretchesAsItsStiffnessSays()
        {
            const double L = 0.2, W = 0.05, M = 0.5;
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            int nx = 21, ny = 6;
            var cloth = new ClothSheet("strip", nx, ny, L, W, 3e-4, Cotton, (i, j) => new Vec3(j * W / (ny - 1), 0, 1 - i * L / (nx - 1)), "fabric");
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.06, 0.02, 0.02), M, new Vec3(W / 2, 0, 1 - L - 0.01)));
            block.DragArea = Vec3.Zero;
            block.LinearDamping = 2;
            for (int j = 0; j < ny; j++)
            {
                cloth.Pin(cloth.Index(0, j), null);
                cloth.Pin(cloth.Index(nx - 1, j), block);
            }

            double z0 = block.Position.Z, sum = 0;
            int count = 0;
            Run(scene, cloth, 3, each: i =>
            {
                if (i < 2000) return;
                sum += block.Position.Z;
                count++;
            });
            double stretch = z0 - sum / count;
            double force = M * 9.81 + cloth.Mass * 9.81 / 2, expected = force * L / (Cotton.StretchU * W);
            _out.WriteLine($"stretched {stretch * 1000:F3} mm under {force:F3} N (F·L/(Y·W) {expected * 1000:F3} mm)");
            ValidationRecord.Row("cloth.stretch", expected * 1000, stretch * 1000, "mm", 3, 1);
            Assert.InRange(stretch, 0.95 * expected, 1.05 * expected);
        }

        /// <summary>
        /// A 600 mm square cloth dropped on a 300 mm table drapes over it: it rests on top, nothing in the table, its corners hanging, 114 to 135 mm down as its folds
        /// happen to fall (they are held by friction). [kumas-temas] What holds it up does not stretch it: 1.1–1.3 mJ at steps of 1, ½ and ¼ ms; put out of the table
        /// after its own solve it held 5.9 mJ at 1 ms, 1.4 at ¼.
        /// </summary>
        [Fact]
        public void ACothDroppedOnATableDrapesOverIt()
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            scene.AddBody(SceneBody.StaticBox("table", new Vec3(0.3, 0.3, 0.5), new Vec3(0, 0, 0.25), Quat.Identity));
            var cloth = Flat("cloth", 25, 25, 0.6, 0.6, Cotton, new Vec3(-0.3, -0.3, 0.53));
            Run(scene, cloth, 2.5);
            var x = cloth.Positions;
            double inside = x.Where(p => Math.Abs(p.X) < 0.149 && Math.Abs(p.Y) < 0.149).Select(p => 0.5 - p.Z).DefaultIfEmpty(0).Max();
            double corner = new[] { cloth.Index(0, 0), cloth.Index(24, 0), cloth.Index(0, 24), cloth.Index(24, 24) }.Average(k => x[k].Z);
            var middle = x[cloth.Index(12, 12)];
            _out.WriteLine($"middle at {middle.Z * 1000:F1} mm (table top 500), deepest into the table {inside * 1000:F2} mm, corners at {corner * 1000:F0} mm; its energy {cloth.KineticEnergy * 1000:F3} mJ, stretched {cloth.ElasticEnergy().Membrane * 1000:F2} mJ");
            Assert.InRange(middle.Z, 0.5, 0.505);
            Assert.True(inside < 0.002, "nothing sinks into the table");
            Assert.True(corner < 0.5 - 0.1, "its corners hang down");
            Assert.InRange(cloth.ElasticEnergy().Membrane, 0, 2e-3);
        }

        /// <summary>
        /// [h-kumas-masa] The cloth template's tablecloth rests on the table and over its edges: no point of its surface (its
        /// triangles, not only its particles) lies inside the table, so nowhere does the top show through it, at the
        /// edges where its triangles fold down over the table's corner least of all.
        /// </summary>
        [Fact]
        public void TheTemplatesTableclothLiesOverTheTablesEdges()
        {
            var w = RobotTwin.CoreSim.Sandbox.WorldExamples.Cloth(RobotTwin.CoreSim.Design.PartLibrary.Default);
            var table = w.Objects.First(o => o.Name == "Masa");
            var sheet = w.Objects.First(o => o.Name == "Masa örtüsü");
            using var r = new RobotTwin.CoreSim.Automation.WorldRunner(w);
            r.Step(2.0);
            var cloth = r.Physics!.ClothOf(sheet.Id)!;
            var x = cloth.Positions;
            // the table as the physics has it: a box, its top face the one the cloth lies on
            var body = r.Physics.Scene.Bodies.First(b => ReferenceEquals(b.Tag, table));
            var box = body.EffectiveShape!;
            double Depth(Vec3 p)
            {
                var l = body.Orientation.InverseRotate(p - body.Position) - box.LocalCentre;
                var e = box.HalfExtents;
                return Math.Min(Math.Min(e.X - Math.Abs(l.X), e.Y - Math.Abs(l.Y)), e.Z - Math.Abs(l.Z));
            }

            double top = body.Position.Z + body.Orientation.Rotate(box.LocalCentre).Z + box.HalfExtents.Z;
            double deepest = 0, onTop = double.MaxValue;
            foreach (var (a, b, c) in cloth.Triangles())
            {
                for (int i = 0; i <= 8; i++)
                    for (int j = 0; i + j <= 8; j++)
                        deepest = Math.Max(deepest, Depth(x[a] + (x[b] - x[a]) * (i / 8.0) + (x[c] - x[a]) * (j / 8.0)));
            }

            foreach (var p in x)
                if (Depth(new Vec3(p.X, p.Y, top - 0.01)) > 0) onTop = Math.Min(onTop, p.Z - top);
            _out.WriteLine($"the cloth's surface reaches {deepest * 1000:F2} mm into the table; its particles over the top lie {onTop * 1000:F2} mm above it at the least");
            Assert.True(deepest < 1e-4, "no part of the top shows through the cloth");
            Assert.InRange(onTop, 0, 0.003);   // it rests on the top
        }

        /// <summary>On a wooden slope a cloth stays below its static friction's angle and slides above its kinetic one's.</summary>
        [Theory]
        [InlineData(0.7, false)]
        [InlineData(1.3, true)]
        public void ACothOnASlopeHoldsOrSlidesByItsFriction(double share, bool slides)
        {
            var pair = Materials.Pair("fabric", "wood");
            double mu = slides ? pair.KineticFriction : pair.StaticFriction, angle = Math.Atan(share * mu);
            var turn = Quat.FromAxisAngle(Vec3.UnitY, -angle);
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            scene.AddBody(SceneBody.StaticBox("slope", new Vec3(1, 0.4, 0.02), new Vec3(0, 0, 0.49), turn)).Material = "wood";
            var up = turn.Rotate(Vec3.UnitZ);
            var along = turn.Rotate(Vec3.UnitX);
            var cloth = new ClothSheet("cloth", 9, 9, 0.1, 0.1, 3e-4, Cotton, (i, j) => new Vec3(0, 0, 0.49) + up * (0.0105) + along * (i * 0.1 / 8 - 0.05) + new Vec3(0, j * 0.1 / 8 - 0.05, 0), "fabric");
            var start = cloth.Centre;
            Run(scene, cloth, 1);
            double moved = (cloth.Centre - start).Length;
            _out.WriteLine($"μs {pair.StaticFriction}, μk {pair.KineticFriction}; at {angle * 180 / Math.PI:F1}° it moved {moved * 1000:F1} mm in 1 s");
            if (slides) Assert.True(moved > 0.05, "it slides down");
            else Assert.True(moved < 0.003, "it holds");
        }

        /// <summary>A 300 × 200 mm flag on a pole in an 8 m/s wind streams downwind and keeps flapping.</summary>
        [Fact]
        public void AFlagInTheWindStreamsAndFlaps()
        {
            var scene = new PhysicsScene { GroundEnabled = false, Wind = new Vec3(8, 0, 0) };
            int nx = 16, ny = 11;
            var cloth = new ClothSheet("flag", nx, ny, 0.3, 0.2, 3e-4, Cotton, (i, j) => new Vec3(i * 0.3 / (nx - 1), 0.001 * Math.Sin(i), 1.5 - j * 0.2 / (ny - 1)), "fabric");
            for (int j = 0; j < ny; j++) cloth.Pin(cloth.Index(0, j), null);
            double sumX = 0, sumY = 0, sumY2 = 0;
            int count = 0;
            Run(scene, cloth, 3, each: i =>
            {
                if (i < 1500) return;
                var tip = cloth.Positions[cloth.Index(nx - 1, ny / 2)];
                sumX += tip.X;
                sumY += tip.Y;
                sumY2 += tip.Y * tip.Y;
                count++;
            });
            double meanX = sumX / count, swing = Math.Sqrt(Math.Max(0, sumY2 / count - (sumY / count) * (sumY / count)));
            _out.WriteLine($"its free edge {meanX * 1000:F0} mm downwind on average, swinging {swing * 1000:F1} mm rms across");
            Assert.True(meanX > 0.2, "it streams downwind");
            Assert.True(swing > 0.005, "it flaps");
            Assert.True(cloth.Positions.All(p => double.IsFinite(p.X + p.Y + p.Z)));
        }

        /// <summary>
        /// A 100 × 30 mm strip folded flat over its middle, held and let go: paper (0.1 mm: its plastic moment σy·t²/4 passed
        /// in the fold) keeps a crease and springs open to a right angle; the same strip of cotton opens out flat again.
        /// The set follows the grid: the sheet bends at its particles, a hinge staying elastic up to κy·Δx (14° at 1 mm).
        /// </summary>
        [Theory]
        [InlineData("paper")]
        [InlineData("fabric")]
        public void AStripFoldedFlatKeepsItsCreaseIfItIsPaper(string material)
        {
            const double L = 0.1, W = 0.03, T = 1e-4;
            double e = 3e9, nu = 0.3, sy = 25e6;
            var paper = new SheetStiffness(e * T, e * T, e / (2 * (1 + nu)) * T, e * T * T * T / 12, e * T * T * T / 12, 700 * T, nu);
            bool isPaper = material == "paper";
            var s = isPaper ? paper : new SheetStiffness(5000, 5000, 50, paper.BendU, paper.BendU, paper.Areal);
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            int nx = 101, ny = 5, mid = nx / 2;   // 1 mm cells: a fold keeps the set a cell's curvature allows
            var cloth = Flat("strip", nx, ny, L, W, s, new Vec3(0, 0, 1), isPaper ? "paper" : "fabric", isPaper ? sy * T * T / 4 : 0, isPaper ? 0.14 : 0, T);
            cloth.Damping = 3;
            for (int i = 0; i <= mid - 1; i++)
                for (int j = 0; j < ny; j++) cloth.Pin(cloth.Index(i, j), null);
            for (int j = 0; j < ny; j++) cloth.Pin(cloth.Index(nx - 1, j), null);
            // its free end carried over the fold line onto the held half, 2 mm above it, in half a second, and held there
            // half a second more, as a hand pressing a fold does
            double hinge = L / 2, reach = L / 2;
            var start = Enumerable.Range(0, ny).Select(j => cloth.PinLocal(cloth.Index(nx - 1, j))).ToArray();
            Run(scene, cloth, 1.0, each: i =>
            {
                double a = Math.Min(1, (i + 1) / 500.0) * Math.PI;
                for (int j = 0; j < ny; j++)
                    cloth.MovePin(cloth.Index(nx - 1, j), new Vec3(hinge + reach * Math.Cos(a), start[j].Y, 1 + 0.002 * Math.Sin(a / 2) + reach * Math.Sin(a)));
            });
            for (int j = 0; j < ny; j++) cloth.Unpin(cloth.Index(nx - 1, j));
            Run(scene, cloth, 1.0);
            var x = cloth.Positions;
            var held = x[cloth.Index(mid - 12, 2)] - x[cloth.Index(mid - 3, 2)];
            var free = x[cloth.Index(nx - 1, 2)] - x[cloth.Index(mid + 9, 2)];
            double open = Math.Acos(Math.Max(-1, Math.Min(1, held.Normalized().Dot(free.Normalized())))) * 180 / Math.PI;
            _out.WriteLine($"{material}: folded and let go, its halves stand {open:F0}° apart (0 folded flat, 180 open); creased {cloth.Creased}, largest set {cloth.LargestSet * 180 / Math.PI:F0}°");
            if (isPaper)
            {
                Assert.True(cloth.Creased);
                // [kumas-temas] 90° at steps of 1, ½ and ¼ ms; with one Newton pass a step it stood at 60 to 76°, more the shorter the step, its crease 109° going down to these 82
                Assert.InRange(open, 80, 100);
                Assert.InRange(cloth.LargestSet * 180 / Math.PI, 75, 90);
            }
            else
            {
                Assert.False(cloth.Creased);
                Assert.True(open > 150, "the cloth opens out");
            }
        }

        /// <summary>[adim-yolu] A plate lifted under a cloth takes it along, in a step longer than the cloth's own too: at 5 m/s in 4 ms steps it was flung 177 mm off it.</summary>
        [Theory]
        [InlineData(0.5, 1e-3)]
        [InlineData(5, 1e-3)]
        [InlineData(0.5, 4e-3)]
        [InlineData(5, 4e-3)]
        public void ALiftedPlateKeepsTheClothOnIt(double speed, double dt)
        {
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var plate = scene.AddBody(new SceneBody { IsStatic = true, IsKinematic = true, Shape = CollisionShape.Box(new Vec3(0.4, 0.4, 0.02)), Position = new Vec3(0, 0, -0.01) });
            var cloth = Flat("cloth", 13, 13, 0.24, 0.24, Cotton, new Vec3(-0.12, -0.12, 3e-4));
            for (double t = 0; t < 0.1; t += dt) cloth.Step(scene, dt);
            double off = 0;
            for (double t = 0; t < 0.2; t += dt)
            {
                plate.Velocity = new Vec3(0, 0, speed * Math.Min(1, t / 0.05));
                plate.Position += plate.Velocity * dt;
                cloth.Step(scene, dt);
                off = Math.Max(off, cloth.Positions.Max(x => x.Z) - plate.Position.Z - 0.01 - cloth.CollisionRadius);
            }

            _out.WriteLine($"lifted at {speed} m/s in {dt * 1e3} ms steps: at most {off * 1e3:F3} mm off the plate");
            Assert.InRange(off, -1e-6, 1e-4);
        }

        /// <summary>
        /// A 200 × 150 mm sheet of 80 g/m² paper let go flat falls at the speed where the air's pressure on a flat plate
        /// carries its weight, √(2·m·g/(ρ·C_n·A)) with C_n 1.17: about 1 m/s, not free fall's.
        /// </summary>
        [Fact]
        public void AFallingSheetOfPaperFallsAtItsTerminalSpeed()
        {
            const double T = 1e-4;
            var paper = new SheetStiffness(3e5, 3e5, 1.15e5, 2.5e-4, 2.5e-4, 0.08);
            var scene = new PhysicsScene { GroundEnabled = false };
            var cloth = Flat("sheet", 17, 13, 0.2, 0.15, paper, new Vec3(0, 0, 3), "paper", 0.0625, 0.14, T);
            double vt = Math.Sqrt(2 * paper.Areal * 9.81 / (1.225 * ClothSheet.PlateNormalCoefficient));
            double z1 = 0, z2 = 0;
            Run(scene, cloth, 0.8, each: i =>
            {
                if (i == 499) z1 = cloth.Centre.Z;
                if (i == 799) z2 = cloth.Centre.Z;
            });
            double v = (z1 - z2) / 0.3;
            _out.WriteLine($"falling at {v:F3} m/s between 0.5 and 0.8 s (√(2mg/(ρ·C_n·A)) {vt:F3} m/s; free fall would be at {9.81 * 0.65:F1})");
            ValidationRecord.Row("cloth.paper-fall", vt, v, "m/s", 3, 1);
            Assert.InRange(v, 0.9 * vt, 1.1 * vt);
        }
    }
}
