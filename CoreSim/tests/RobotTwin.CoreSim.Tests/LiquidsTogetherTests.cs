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
    /// [sivi-karismaz] Liquids that touch, solved as one (<see cref="LiquidBody.Together"/>): water drawn in two parts is one body of water, a lighter liquid
    /// stands on a heavier one and rises through it, the face between two sways as fast as two layers do, and what a tap gives raises the water it falls into.
    /// </summary>
    public class LiquidsTogetherTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidsTogetherTests(ITestOutputHelper output) => _out = output;

        private const double G = 9.81;

        /// <summary>A glass tank, L × W inside and open on top; its floor is the first body.</summary>
        private static PhysicsScene Tank(double l, double w, double h)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            void Slab(Vec3 size, Vec3 at) => scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = at, IsStatic = true, Material = "glass" });
            const double b = 0.006;
            Slab(new Vec3(l + 2 * b, w + 2 * b, b), new Vec3(l / 2, w / 2, -b / 2));
            foreach (double x in new[] { -b / 2, l + b / 2 }) Slab(new Vec3(b, w + 2 * b, h), new Vec3(x, w / 2, h / 2));
            foreach (double y in new[] { -b / 2, w + b / 2 }) Slab(new Vec3(l, b, h), new Vec3(l / 2, y, h / 2));
            return scene;
        }

        private static LiquidBody Fill(string id, LiquidKind kind, double s, Vec3 to, Func<Vec3, bool> where, double volume)
        {
            var e = new Vec3(1e-9, 1e-9, 1e-9);
            var l = new LiquidBody(id, kind, s) { SleepEnabled = false };
            l.Add(LiquidBody.Lattice(Vec3.Zero - e, to + e, s, where));
            l.SetTotalMass(kind.Density * volume);
            return l;
        }

        private static void Run(PhysicsScene scene, LiquidBody all, IReadOnlyList<LiquidBody> each, double seconds, Action<double>? see = null)
        {
            int steps = (int)Math.Round(seconds * 1000);
            for (int i = 1; i <= steps; i++)
            {
                scene.Step(1e-3);
                all.StepMembers(scene, 1e-3);
                foreach (var l in each) l.ApplyForces();
                see?.Invoke(i * 1e-3);
            }
        }

        private static Vec3 Middle(LiquidBody l)
        {
            var sum = Vec3.Zero;
            for (int i = 0; i < l.Count; i++) sum += l.Position(i);
            return sum / l.Count;
        }

        private static Vec3 Books(IEnumerable<LiquidBody> each)
        {
            var sum = Vec3.Zero;
            foreach (var l in each) sum += l.Book.Gravity + l.Book.Moving + l.Book.Fixed + l.Book.Ground + l.Book.Air + l.Book.Pushed + l.Book.Carried - l.Momentum();
            return sum;
        }

        [Fact]
        public void WaterDrawnInTwoHalvesStandsAsOne()
        {
            // side by side: apart, each half would run out under the other over the whole floor, to half the height
            const double l = 0.05, w = 0.02, h = 0.03, s = 0.0025;
            var scene = Tank(l, w, 0.06);
            var to = new Vec3(l, w, h);
            var each = new[] { Fill("left", LiquidKind.Water, s, to, p => p.X < l / 2, l * w * h / 2), Fill("right", LiquidKind.Water, s, to, p => p.X >= l / 2, l * w * h / 2) };
            var all = LiquidBody.Together(each);
            double floor = 0;
            int seen = 0;
            Run(scene, all, each, 0.6, t =>
            {
                if (t < 0.4) return;
                foreach (var part in each) floor -= part.LastForces.TryGetValue(scene.Bodies[0], out var f) ? f.Z : 0;
                seen++;
            });
            double weight = each.Sum(x => x.TotalMass) * G, off = Books(each).Length;
            _out.WriteLine($"middles {Middle(each[0]).Z * 1000:F2} and {Middle(each[1]).Z * 1000:F2} mm high (15), {Middle(each[0]).X * 1000:F2} and {Middle(each[1]).X * 1000:F2} mm along (12.5, 37.5); the floor carries {floor / seen:F5} N of {weight:F5}; books short {off:E1} N·s of {weight * 0.6:E1}");
            foreach (var part in each) Assert.InRange(Middle(part).Z, 0.0147, 0.0153);
            Assert.InRange(floor / seen, 0.995 * weight, 1.005 * weight);
            Assert.True(off < 1e-4 * weight * 0.6, "what one half pushes the other by is not lost");
        }

        [Fact]
        [Trait("Speed", "Slow")]
        public void OilUnderWaterRisesAndStandsOnIt()
        {
            // poured the other way round they stand 22.3 and 7.7 mm high: water climbs the glass at the face between them
            const double l = 0.03, w = 0.015, h = 0.015, s = 0.0025;
            var scene = Tank(l, w, 0.06);
            var to = new Vec3(l, w, 2 * h);
            var oil = Fill("oil", LiquidKind.Oil, s, to, p => p.Z < h, l * w * h);
            var water = Fill("water", LiquidKind.Water, s, to, p => p.Z >= h, l * w * h);
            var each = new[] { oil, water };
            var all = LiquidBody.Together(each);
            Run(scene, all, each, 3);
            double lost = 0;   // how much of either is still on the other's side of the face
            for (int i = 0; i < oil.Count; i++) lost += oil.Position(i).Z < h - s ? 1.0 / oil.Count : 0;
            for (int i = 0; i < water.Count; i++) lost += water.Position(i).Z > h + s ? 1.0 / water.Count : 0;
            _out.WriteLine($"after 3 s the oil's middle is {Middle(oil).Z * 1000:F2} mm high (22.3), the water's {Middle(water).Z * 1000:F2} (7.7); {lost / 2:P1} on the wrong side; books short {Books(each).Length:E1} N·s");
            Assert.InRange(Middle(oil).Z - Middle(water).Z, 0.012, 0.0148);   // from −15 mm; a little oil stays stuck to the floor's corners
            Assert.True(lost / 2 < 0.07, "they part");
        }

        [Fact]
        public void TwoLayersKeepTheirVolumesAndPressBySum()
        {
            const double l = 0.04, w = 0.02, h1 = 0.02, h2 = 0.015, s = 0.0025;
            var scene = Tank(l, w, 0.06);
            var to = new Vec3(l, w, h1 + h2);
            var water = Fill("water", LiquidKind.Water, s, to, p => p.Z < h1, l * w * h1);
            var oil = Fill("oil", LiquidKind.Oil, s, to, p => p.Z >= h1, l * w * h2);
            var each = new[] { water, oil };
            var all = LiquidBody.Together(each);
            double floor = 0;
            int seen = 0;
            Run(scene, all, each, 0.8, t =>
            {
                if (t < 0.5) return;
                foreach (var part in each) floor -= part.LastForces.TryGetValue(scene.Bodies[0], out var f) ? f.Z : 0;
                seen++;
            });
            double pressure = floor / seen / (l * w), theory = (LiquidKind.Water.Density * h1 + LiquidKind.Oil.Density * h2) * G;
            double deep = 2 * (Middle(water).Z * h1 + Middle(oil).Z * h2) / (h1 + h2);   // both at their own density: their volume's height
            _out.WriteLine($"the floor under both carries {pressure:F1} Pa, ρ₁gh₁ + ρ₂gh₂ = {theory:F1}; together {deep * 1000:F2} mm deep (35), their middles {Middle(water).Z * 1000:F2} (10) and {Middle(oil).Z * 1000:F2} (27.5); density inside {water.MeanInteriorDensity / water.RestDensity:F4} and {oil.MeanInteriorDensity / oil.RestDensity:F4} of its own");
            ValidationRecord.Row("liq.two-pressure", theory, pressure, "Pa", 1, 1);
            Assert.InRange(pressure, 0.99 * theory, 1.01 * theory);
            Assert.InRange(deep, 0.99 * (h1 + h2), 1.01 * (h1 + h2));
            Assert.InRange(Middle(water).Z, 0.0098, 0.0104);   // the face between them bends up at the glass over √(σ/Δρg) = 5.8 mm, and the water with it
            foreach (var part in each) Assert.InRange(part.MeanInteriorDensity / part.RestDensity, 0.99, 1.01);
        }

        [Fact]
        [Trait("Speed", "Slow")]
        public void TheFaceBetweenTwoLayersSwaysAsTheirDensitiesSay()
        {
            // a light liquid on a heavy one, the face between them started off a cosine: Lamb §231, two layers with a free top,
            // ω⁴(ρ₁c₁c₂ + ρ₂) − ω²ρ₁(c₁ + c₂)gk + (ρ₁ − ρ₂)g²k² = 0 with c = coth kh, the slower root
            const double l = 0.06, w = 0.02, h1 = 0.025, h2 = 0.025, s = 0.0025, a = 0.005;
            double k = Math.PI / l;
            var scene = Tank(l, w, 0.08);
            var to = new Vec3(l, w, h1 + h2);
            double Face(double x) => h1 + a * Math.Cos(k * x);
            var low = Fill("water", LiquidKind.Water, s, to, p => p.Z < Face(p.X), l * w * h1);
            var high = Fill("alcohol", LiquidKind.Ethanol, s, to, p => p.Z >= Face(p.X), l * w * h2);
            var each = new[] { low, high };
            var all = LiquidBody.Together(each);
            var sway = new List<(double T, double A)>();
            Run(scene, all, each, 1.3, t =>
            {
                double sum = 0;
                for (int i = 0; i < low.Count; i++) sum += Math.Cos(k * low.Position(i).X);
                sway.Add((t, sum / low.Count));
            });
            double r1 = LiquidKind.Water.Density, r2 = LiquidKind.Ethanol.Density, c1 = 1 / Math.Tanh(k * h1), c2 = 1 / Math.Tanh(k * h2);
            double qa = r1 * c1 * c2 + r2, qb = r1 * (c1 + c2) * G * k, qc = (r1 - r2) * G * G * k * k;
            double theory = Math.Sqrt((qb - Math.Sqrt(qb * qb - 4 * qa * qc)) / (2 * qa));
            // the layers its viscosity makes at the walls, the ends and the face itself take of its rate what they take of its swing
            double nu = 0.5 * (LiquidKind.Water.KinematicViscosity + LiquidKind.Ethanol.KinematicViscosity), layers = Math.Sqrt(nu * theory / 2) * (1 / w + 1 / l + k * c1 / 2);
            var (omega, decay, amplitude) = Swing(sway, theory);
            theory -= layers;
            _out.WriteLine($"the face sways at {omega:F3} rad/s, theory {theory:F3} with {layers:F3} for its layers ({100 * (omega / theory - 1):+0.0;-0.0} %), dying at {decay:F2} /s, amplitude {amplitude:F4}; {string.Join(" ", sway.Where((_, i) => i % 100 == 99).Select(x => x.A.ToString("F4", CultureInfo.InvariantCulture)))}");
            ValidationRecord.Row("liq.two-sway", theory, omega, "rad/s", 2, 1);
            Assert.InRange(omega, 0.91 * theory, 1.03 * theory);   // the face is two to three spacings thick: the one that holds to the glass more climbs it a little between them
        }

        /// <summary>The damped cosine nearest a record: its rate (rad/s), decay (1/s) and amplitude.</summary>
        private static (double Omega, double Decay, double Amplitude) Swing(List<(double T, double A)> record, double about)
        {
            double best = double.MaxValue;
            (double, double, double) found = default;
            for (double omega = 0.6 * about; omega <= 1.4 * about; omega += 0.005 * about)
                for (double decay = 0; decay <= about; decay += 0.02 * about)
                {
                    // least squares of A·e·cos + B·e·sin + C
                    var m = new double[3, 4];
                    foreach (var (t, y) in record)
                    {
                        double e = Math.Exp(-decay * t);
                        var row = new[] { e * Math.Cos(omega * t), e * Math.Sin(omega * t), 1 };
                        for (int r = 0; r < 3; r++)
                        {
                            for (int c = 0; c < 3; c++) m[r, c] += row[r] * row[c];
                            m[r, 3] += row[r] * y;
                        }
                    }

                    for (int p = 0; p < 3; p++)
                        for (int r = 0; r < 3; r++)
                        {
                            if (r == p) continue;
                            double f = m[r, p] / m[p, p];
                            for (int c = p; c < 4; c++) m[r, c] -= f * m[p, c];
                        }

                    double u = m[0, 3] / m[0, 0], v = m[1, 3] / m[1, 1], z = m[2, 3] / m[2, 2], miss = 0;
                    foreach (var (t, y) in record)
                    {
                        double d = Math.Exp(-decay * t) * (u * Math.Cos(omega * t) + v * Math.Sin(omega * t)) + z - y;
                        miss += d * d;
                    }

                    if (miss < best) (best, found) = (miss, (omega, decay, Math.Sqrt(u * u + v * v)));
                }

            return found;
        }

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>A glass of water, 60 mm across inside and 20 mm deep, with a tap over it that gives 1.2 L/min.</summary>
        private static (WorldDocument World, WorldObject Tap) Glass(double most)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 0.066, 0.066, 0.07, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.003";
            glass.Parameters["tube.bottom"] = "0.005";
            var water = w.AddBody("cylinder", 0.06, 0.06, 0.02, new WorldPose { Z = 0.005 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["liquid.spacing"] = "0.0033";   // the tap's too: they can meet
            var tap = w.AddBody("box", 0.012, 0.012, 0.01, new WorldPose { Z = 0.06 }, "PLA");
            tap.Parameters["liquid"] = "water";
            tap.Parameters["liquid.flow"] = "1.2";
            tap.Parameters["liquid.flow.dir"] = "-z";
            tap.Parameters["liquid.flow.max"] = F(most);
            tap.Parameters["liquid.empty"] = "true";
            return (w, tap);
        }

        [Fact]
        public void WhatATapGivesRaisesTheWaterItFallsInto()
        {
            var (w, tap) = Glass(0.012);
            var p = Build(w);
            var inGlass = p.Liquids.Single(x => x.Object.Id != tap.Id);
            var fromTap = p.Liquids.Single(x => x.Object.Id == tap.Id);
            Assert.Equal(inGlass.Body.Spacing, fromTap.Body.Spacing, 12);
            for (int i = 0; i < 1100; i++) p.Advance(1e-3, null);
            double area = Math.PI * 0.03 * 0.03, given = p.LiquidSourceEmitted(tap.Id), depth = 0.02 + given / area;
            double sum = 0, kg = 0;
            foreach (var l in p.Liquids)
            {
                kg += l.Body.TotalMass;
                sum += l.Body.TotalMass * (Middle(l.Body).Z - 0.005);
            }

            _out.WriteLine($"{given * 1e6:F1} mL came into {area * 0.02 * 1e6:F1} mL at a spacing of {fromTap.Body.Spacing * 1000:F2} mm: together {2 * sum / kg * 1000:F2} mm deep, {depth * 1000:F2} by their volume (the glass's own alone 20)");
            ValidationRecord.Row("liq.two-tap", depth * 1000, 2 * sum / kg * 1000, "mm", 1, 1);
            Assert.InRange(given, 11.5e-6, 12.5e-6);
            Assert.InRange(2 * sum / kg, 0.96 * depth, 1.05 * depth);
        }

        [Fact]
        public void LiquidsFarApartDoAsEachWouldAlone()
        {
            WorldDocument Two(bool second)
            {
                var w = new WorldDocument();
                w.Environment.AmbientC = 20;
                foreach (double x in second ? new[] { 0.0, 0.5 } : new[] { 0.0 })
                {
                    var l = w.AddBody("box", 0.03, 0.03, 0.02, new WorldPose { X = x, Z = 0.01 }, "PLA");
                    l.Parameters["liquid"] = "water";
                    l.Parameters["liquid.spacing"] = "0.0025";
                }

                return w;
            }

            WorldPhysics alone = Build(Two(false)), both = Build(Two(true));
            for (int i = 0; i < 150; i++)
            {
                alone.Advance(1e-3, null);
                both.Advance(1e-3, null);
            }

            var (a, b) = (alone.Liquids[0].Body, both.Liquids[0].Body);
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) Assert.Equal(a.Position(i), b.Position(i));
        }

        [Theory]
        [InlineData(0.04, null, true)]    // two glasses' worth forty centimetres apart: what is poured from one gets to the other
        [InlineData(0.2, null, false)]    // a basin's beside a glass's: each keeps its own
        [InlineData(0.04, "0.002", false)]   // given another than the one it would have
        public void LiquidsOfAboutOneSizeAreGivenOneSpacing(double wide, string? asked, bool same)
        {
            var w = new WorldDocument();
            var a = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { Z = 0.01 }, "PLA");
            var b = w.AddBody("box", wide, wide, 0.03, new WorldPose { X = 0.4, Z = 0.01 }, "PLA");
            (a.Parameters["liquid"], b.Parameters["liquid"]) = ("water", "oil");
            if (asked != null) (a.Parameters["liquid.spacing"], b.Parameters["liquid.spacing"]) = ("0.0025", asked);
            var p = Build(w);
            double sa = p.Liquids[0].Body.Spacing, sb = p.Liquids[1].Body.Spacing;
            _out.WriteLine($"{sa * 1e3:0.000} and {sb * 1e3:0.000} mm, {p.Liquids[0].Body.Count} and {p.Liquids[1].Body.Count} particles");
            Assert.Equal(same, Math.Abs(sa - sb) < 1e-9);
            foreach (var l in p.Liquids) Assert.InRange(l.Body.TotalMass / (l.Body.Kind.DensityAt(20) * l.Object.SizeX * l.Object.SizeY * l.Object.SizeZ), 0.99, 1.01);
        }

        [Fact]
        public void TwoSizesOfParticlesInEachOtherAreTold()
        {
            // water spilt in particles four times as large as those of the oil it runs over
            var w = new WorldDocument();
            var water = w.AddBody("box", 0.08, 0.08, 0.04, new WorldPose { Z = 0.001 }, "PLA");
            var oil = w.AddBody("box", 0.01, 0.01, 0.02, new WorldPose { X = 0.11, Z = 0.001 }, "PLA");
            (water.Parameters["liquid"], oil.Parameters["liquid"]) = ("water", "oil");
            (water.Parameters["liquid.spacing"], oil.Parameters["liquid.spacing"]) = ("0.008", "0.002");
            var p = Build(w);
            var told = new List<PhysicsEvent>();
            for (int i = 0; i < 400; i++)
            {
                p.Advance(1e-3, null);   // they run into each other on the floor
                told.AddRange(p.Scene.DrainEvents());
            }

            var one = Assert.Single(told, e => e.Code == EventCodes.ModelLimit && e.Data?.ContainsKey("spacing") == true);
            _out.WriteLine($"{one.Time:0.00} s: {one.English}");
            Assert.Contains("8.0 and 2.0 mm", one.English);
        }

        /// <summary>
        /// [sivi-duvar-arasi] A tank parted by a pane a millimetre thick, water 32 mm deep on one side and 16 on the other, in particles of 4 mm: the pane alone presses
        /// either. Seen through it they pressed each other too, took 18 mN off what it carries on both sides, and the fastest particle went at 14 cm/s.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WaterOnTheTwoSidesOfAThinWallSeesTheWallAlone(bool one)
        {
            const double s = 0.004, l = 0.04, w = 0.028, thick = 0.001;
            var scene = Tank(2 * l + thick, w, 0.08);
            var pane = scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(thick, w, 0.08)), Position = new Vec3(l + thick / 2, w / 2, 0.04), IsStatic = true, Material = "glass" });
            var each = new List<LiquidBody>();
            foreach (var (x, deep) in new[] { (0.0, 0.032), (l + thick, 0.016) })
            {
                var e = new Vec3(1e-9, 1e-9, 1e-9);
                var side = new LiquidBody("water " + each.Count, LiquidKind.Water, s) { SleepEnabled = false };
                side.Add(LiquidBody.Lattice(new Vec3(x, 0, 0) - e, new Vec3(x + l, w, deep) + e, s, _ => true));
                side.SetTotalMass(LiquidKind.Water.Density * l * w * deep);
                each.Add(side);
            }

            if (one)
            {
                each[0].Add(Enumerable.Range(0, each[1].Count).Select(each[1].Position).ToList());
                each.RemoveAt(1);
            }

            var all = one ? null : LiquidBody.Together(each);
            var push = new double[2];
            double fastest = 0;
            for (int i = 0; i < 400; i++)
            {
                scene.Step(1e-3);
                if (all != null) all.StepMembers(scene, 1e-3);
                else each[0].Step(scene, 1e-3);
                foreach (var side in each) side.ApplyForces();
                if (i < 200) continue;
                for (int k = 0; k < each.Count; k++) push[k] += each[k].LastForces.TryGetValue(pane, out var f) ? f.X / 200 : 0;
                fastest += each[0].LastMaxSpeed / 200;
            }

            double Bears(double deep) => 0.5 * LiquidKind.Water.Density * G * deep * deep * w;
            _out.WriteLine($"{push[0] * 1000:0.0} and {push[1] * 1000:0.0} mN on the pane ({Bears(0.032) * 1000:0.0} and {-Bears(0.016) * 1000:0.0}), the fastest at {fastest * 100:0.0} cm/s");
            if (one) Assert.InRange(push[0] / (Bears(0.032) - Bears(0.016)), 0.96, 1.04);
            else
            {
                Assert.InRange(push[0] / Bears(0.032), 0.96, 1.04);
                Assert.InRange(push[1] / -Bears(0.016), 0.93, 1.07);
                Assert.Equal(0, all!.MeetingArea(0, 1));   // and passes no heat past it
            }

            Assert.InRange(fastest, 0, 0.07);
        }

        /// <summary>Two that touch only by way of a third made after them: the first of them stood in the air, neither stepped nor drawn.</summary>
        [Fact]
        public void ThoseAThirdJoinsAreAllStepped()
        {
            var w = new WorldDocument();
            foreach (var (x, wide) in new[] { (-0.03, 0.02), (0.03, 0.02), (0.0, 0.04) })
            {
                var o = w.AddBody("box", wide, 0.02, 0.02, new WorldPose { X = x, Z = 0.3 }, "PLA");
                o.Parameters["liquid"] = "water";
                o.Parameters["liquid.spacing"] = "0.004";
            }

            var physics = Build(w);
            var from = physics.Liquids.Select(l => Middle(l.Body).Z).ToList();
            for (int i = 0; i < 100; i++) physics.Advance(1e-3, null);
            var fallen = physics.Liquids.Select((l, i) => (from[i] - Middle(l.Body).Z) * 1000).ToList();
            _out.WriteLine(string.Join(", ", fallen.Select(F)) + " mm");
            Assert.All(fallen, mm => Assert.InRange(mm, 0.95 * 49.05, 1.05 * 49.05));   // g·t²/2

            var drawn = LiquidSurface.Joined(physics.Liquids.Select(l => (l.Body.Kind.Id, l.Body.Spacing, l.Body.Snapshot(), (float[]?)null)).ToList());
            Assert.Equal(physics.Liquids.Sum(l => 3 * l.Body.Count), Assert.Single(drawn).Xyz.Length);
        }

        [Fact]
        public void WhereTwoAreDrawnOverEachOtherOnlyOneIs()
        {
            // a block of oil drawn inside a larger one of water: the water has a hole there
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var water = w.AddBody("box", 0.04, 0.04, 0.02, new WorldPose(), "PLA");
            water.Parameters["liquid"] = "water";
            var oil = w.AddBody("box", 0.02, 0.02, 0.01, new WorldPose(), "PLA");
            oil.Parameters["liquid"] = "oil";
            var p = Build(w);
            double Kg(WorldObject o) => p.Liquids.Single(x => x.Object.Id == o.Id).Body.TotalMass;
            double left = 0.04 * 0.04 * 0.02 - 0.02 * 0.02 * 0.01;
            _out.WriteLine($"oil {Kg(oil) * 1000:F2} g of {919 * 4e-6 * 1000:F2}, water {Kg(water) * 1000:F2} of {998.2 * left * 1000:F2}");
            Assert.InRange(Kg(oil), 0.99 * 919 * 4e-6, 1.01 * 919 * 4e-6);
            Assert.InRange(Kg(water), 0.95 * 998.2 * left, 1.05 * 998.2 * left);
        }

        [Fact]
        public void HeatGoesFromOneToTheOtherAndTheLowerDoesNotDry()
        {
            // warm oil on cool water in a tank: the water warms by what the oil gives, and gives off no vapour through it
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            const double inside = 0.04, wall = 0.005;
            void Slab(double sx, double sy, double sz, double x, double y, double z) => w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "PLA").IsStatic = true;
            Slab(inside + 2 * wall, inside + 2 * wall, wall, 0, 0, 0);
            foreach (int side in new[] { -1, 1 })
            {
                Slab(wall, inside + 2 * wall, 0.05, side * (inside + wall) / 2, 0, wall);
                Slab(inside, wall, 0.05, 0, side * (inside + wall) / 2, wall);
            }

            WorldObject Layer(string kind, double z, double depth, double t)
            {
                var l = w.AddBody("box", inside, inside, depth, new WorldPose { Z = wall + z }, "PLA");
                l.Parameters["liquid"] = kind;
                l.Parameters["liquid.spacing"] = "0.004";
                l.Parameters["temperature"] = F(t);
                return l;
            }

            WorldObject water = Layer("water", 0, 0.012, 20), oil = Layer("oil", 0.012, 0.012, 70);
            var p = Build(w);
            WorldPhysics.LiquidItem of(WorldObject o) => p.Liquids.Single(x => x.Object.Id == o.Id);
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            var heat = p.EnergyBalance().Single(x => x.Account == EnergyAccount.Thermal);
            // 250 W/m²K between two films of 500 and 180 in series, over the tank's floor
            double film = 1 / (1 / WorldPhysics.LiquidConvection(LiquidKind.Water, 20) + 1 / WorldPhysics.LiquidConvection(LiquidKind.Oil, 70)), given = film * inside * inside * 48;
            double got = of(water).Body.TotalMass * LiquidKind.Water.SpecificHeat * (of(water).Temperature - 20);
            _out.WriteLine($"in 1 s the water took {got:F2} J ({film:F0} W/m²K over the tank's {inside * inside * 1e4:F0} cm² and 48 K: {given:F2}), it is at {of(water).Temperature:F3} °C, the oil at {of(oil).Temperature:F2}; evaporated {of(water).Evaporated * 1e6:F3} mg; heat short {heat.Unaccounted:F4} J of {heat.Out:F2}");
            ValidationRecord.Row("liq.two-heat", given, got, "J", 1, 0);
            Assert.InRange(got, 0.8 * given, 1.5 * given);
            Assert.True(of(water).Evaporated < 1e-8, "the oil lies on it");
            Assert.True(Math.Abs(heat.Unaccounted) < 0.02 * given, "what one gives the other takes");
        }
    }
}
