using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kesit-gorunus] A part's sheet with sections and details.</summary>
    public sealed class SheetSectionTests
    {
        private readonly ITestOutputHelper _out;

        public SheetSectionTests(ITestOutputHelper o) => _out = o;

        private static PolyMesh At(PolyMesh m, double x, double y, double z)
        {
            m.Transform(Affine.Translate(new Vec3(x, y, z)));
            return m;
        }

        /// <summary>80 × 50 × 20 from −40, −25, −10: a through hole Ø6 at (15, 35) of its corner, a blind one Ø8, 6 deep, at (60, 13), a pocket 30 × 20 × 12 deep from the top.</summary>
        private static PolyMesh Block(int segments = 64) => Csg.Difference(Csg.Difference(Csg.Difference(PrimitiveBuilder.Box(80, 50, 20),
            At(PrimitiveBuilder.Cylinder(3, 40, segments), -25, 10, 0)),
            At(PrimitiveBuilder.Cylinder(4, 12, segments), 20, -12, 10)),
            At(PrimitiveBuilder.Box(30, 20, 24), 0, 5, 10));

        private static SheetSection Cut(string axis, double at, bool flip = false) => new SheetSection { Axis = axis, AtMm = at, Flip = flip };

        private static WorldDrawing.PartDrawing Draw(MeshModel mesh, IEnumerable<SheetSection>? sections = null, IEnumerable<SheetDetail>? details = null) =>
            WorldDrawing.Part("Part", mesh, "PLA", 0.1, new SheetSetup { Sections = (sections ?? new SheetSection[0]).ToList(), Details = (details ?? new SheetDetail[0]).ToList() });

        private static IEnumerable<double[]> Lines(WorldDrawing.PartDrawing d, string cls, string letter) =>
            d.Plot.Items.Where(i => i.Kind == "line" && i.Class == cls + " " + letter).Select(i => i.V.ToArray());

        private static double Long(double[] l) => Math.Sqrt((l[2] - l[0]) * (l[2] - l[0]) + (l[3] - l[1]) * (l[3] - l[1]));

        /// <summary>The hatching's length times its pitch: the area it covers (the pitch from the lines themselves).</summary>
        private static (double Area, double Pitch) Hatched(WorldDrawing.PartDrawing d, SheetView v)
        {
            var lines = Lines(d, "hatch", v.Name).ToList();
            // a 45° line's own row: how far it is from the corner, square to it
            var rows = lines.Select(l => Math.Round((l[0] + l[1]) * Math.Sqrt(0.5), 4)).Distinct().OrderBy(r => r).ToList();
            double pitch = rows.Zip(rows.Skip(1), (a, b) => b - a).Where(p => p > 1e-2).Min();
            return (lines.Sum(Long) * pitch / (v.PerMm * v.PerMm), pitch);
        }

        [Fact]
        public void ASectionsAreaIsTheClosedForms()
        {
            var mesh = Block(180).ToMeshModel();
            double hole(double r) => 90 * r * r * Math.Sin(2 * Math.PI / 180);   // the 180-sided holes themselves
            var cases = new[]
            {
                (Cut("x", 40), 50.0 * 20 - 20 * 12), (Cut("x", 15), 50.0 * 20 - 6 * 20), (Cut("x", 60), 50.0 * 20 - 8 * 6), (Cut("x", 5), 50.0 * 20),
                (Cut("y", 30), 80.0 * 20 - 30 * 12), (Cut("y", 35, true), 80.0 * 20 - 30 * 12 - 6 * 20), (Cut("y", 13), 80.0 * 20 - 8 * 6),
                (Cut("z", 4), 80.0 * 50 - hole(3)), (Cut("z", 10, true), 80.0 * 50 - hole(3) - 30 * 20), (Cut("z", 17), 80.0 * 50 - hole(3) - hole(4) - 30 * 20)
            };
            foreach (var (section, area) in cases)
            {
                var d = Draw(mesh, new[] { section });
                Assert.Empty(d.LeftOut);
                var v = d.Views.Single(x => x.Kind == "section");
                Assert.InRange(v.AreaMm2, area * 0.9995, area * 1.0005);
                var (hatched, pitch) = Hatched(d, v);
                _out.WriteLine($"{section.Axis} {section.AtMm}: {v.AreaMm2:F3} for {area:F3} mm², hatched {hatched:F1}");
                Assert.InRange(hatched, area * 0.96, area * 1.04);   // as finely as its lines stand
                Assert.InRange(pitch, 2.99, 8.51);
                // nothing drawn dashed in it
                Assert.Empty(Lines(d, "hidden", v.Name));
            }

            // a tube and a ball: a ring, a disc, and a slab through a slanted bore
            var tube = Csg.Difference(PrimitiveBuilder.Cylinder(20, 60, 180), PrimitiveBuilder.Cylinder(15, 80, 180)).ToMeshModel();
            Assert.InRange(Draw(tube, new[] { Cut("z", 21) }).Views.Single(v => v.Kind == "section").AreaMm2, (hole(20) - hole(15)) * 0.9995, (hole(20) - hole(15)) * 1.0005);
            Assert.InRange(Draw(tube, new[] { Cut("x", 20) }).Views.Single(v => v.Kind == "section").AreaMm2, 60 * 10 * 0.999, 60 * 10 * 1.001);
            Assert.InRange(Draw(tube, new[] { Cut("x", 2) }).Views.Single(v => v.Kind == "section").AreaMm2, 60 * 2 * Math.Sqrt(400 - 324) * 0.998, 60 * 2 * Math.Sqrt(400 - 324) * 1.002);
        }

        [Fact]
        public void AFaceInThePlaneGoesWithWhatIsBehindIt()
        {
            // the pocket's floor is 8 up, the blind hole's 14: looked at from above they are floors, from below the cut covers them
            var mesh = Block(180).ToMeshModel();
            double At(double z, bool flip) => Draw(mesh, new[] { Cut("z", z, flip) }).Views.Single(v => v.Kind == "section").AreaMm2;
            double through = 90 * 9 * Math.Sin(2 * Math.PI / 180), blind = 90 * 16 * Math.Sin(2 * Math.PI / 180);
            Assert.InRange(At(8, false), 4000 - through - 600 - 1, 4000 - through - 600 + 1);
            Assert.InRange(At(8, true), 4000 - through - 1, 4000 - through + 1);
            Assert.InRange(At(14, false), 4000 - through - 600 - blind - 1, 4000 - through - 600 - blind + 1);
            Assert.InRange(At(14, true), 4000 - through - 600 - 1, 4000 - through - 600 + 1);
        }

        [Fact]
        public void HatchingStaysInTheMaterial()
        {
            var d = Draw(Block(180).ToMeshModel(), new[] { Cut("z", 17) });
            var v = d.Views.Single(x => x.Kind == "section");
            int seen = 0;
            foreach (var l in Lines(d, "hatch", "A"))
            {
                for (int k = 0; k <= 200; k++)
                {
                    var (x, y) = v.At(l[0] + (l[2] - l[0]) * k / 200, l[1] + (l[3] - l[1]) * k / 200);
                    const double e = 0.02;
                    Assert.InRange(x, -e, 80 + e);
                    Assert.InRange(y, -e, 50 + e);
                    Assert.False(x > 25 + e && x < 55 - e && y > 20 + e && y < 40 - e, $"in the pocket at {x:F3} {y:F3}");
                    Assert.False(Math.Sqrt((x - 15) * (x - 15) + (y - 35) * (y - 35)) < 3 - e, $"in the through hole at {x:F3} {y:F3}");
                    Assert.False(Math.Sqrt((x - 60) * (x - 60) + (y - 13) * (y - 13)) < 4 - e, $"in the blind hole at {x:F3} {y:F3}");
                    seen++;
                }
            }

            Assert.True(seen > 5000);
        }

        [Fact]
        public void ASectionLooksTheWayItsArrowsPoint()
        {
            var step = Csg.Union(PrimitiveBuilder.Box(80, 50, 20), At(PrimitiveBuilder.Box(10, 10, 10), -30, -20, 15)).ToMeshModel();   // a block standing at the front left
            foreach (bool flip in new[] { false, true })
            {
                var d = Draw(step, new[] { Cut("y", 25, flip) });
                var v = d.Views.Single(x => x.Kind == "section");
                double top = Lines(d, "visible", "A").Concat(Lines(d, "cut", "A")).Max(l => Math.Max(v.At(l[0], l[1]).Y, v.At(l[2], l[3]).Y));
                Assert.Equal(flip ? 30 : 20, top, 2);   // it is behind the plane only for one who looks to the front
                var tips = d.Plot.Items.Where(i => i.Class == "cut-letter").Select(i => i.V[1]).ToList();
                double line = d.Plot.Items.First(i => i.Class == "cut-line A").V[1];
                Assert.Equal(2, tips.Count);
                Assert.All(tips, t => Assert.True(flip ? t < line : t > line, "the letter stands on the side it looks from"));
            }
        }

        [Fact]
        public void ADetailIsItsViewsOwnLinesLarger()
        {
            var mesh = Block().ToMeshModel();
            var asked = new[] { new SheetDetail { View = "top", XMm = 15, YMm = 35, RadiusMm = 5 }, new SheetDetail { View = "A", XMm = 25, YMm = 8, RadiusMm = 4, Scale = 7 }, new SheetDetail { View = "left", XMm = 0, YMm = 0, RadiusMm = 6 } };
            var d = Draw(mesh, new[] { Cut("y", 30) }, asked);
            Assert.Empty(d.LeftOut);
            var details = d.Views.Where(v => v.Kind == "detail").ToList();
            Assert.Equal(new[] { "B", "C", "D" }, details.Select(v => v.Name));
            Assert.Equal(new[] { 5.0, 7, 5 }, details.Select(v => v.Scale));   // 60 mm over 10 and 12 mm: 6 and 5, standard 5
            for (int k = 0; k < 3; k++)
            {
                var (v, a) = (details[k], asked[k]);
                var on = d.Views.Single(x => x.Name == a.View);
                var source = d.Plot.Items.Where(i => i.Kind == "line" && (i.Class == "visible " + a.View || i.Class == "hidden " + a.View || i.Class == "cut " + a.View)).Select(i => i.V.ToArray()).ToList();
                var mine = d.Plot.Items.Where(i => i.Kind == "line" && (i.Class == "visible " + v.Name || i.Class == "hidden " + v.Name || i.Class == "cut " + v.Name)).Select(i => i.V.ToArray()).ToList();
                Assert.NotEmpty(mine);
                foreach (var l in mine)
                foreach (double t in new[] { 0, 0.5, 1 })
                {
                    var (x, y) = v.At(l[0] + (l[2] - l[0]) * t, l[1] + (l[3] - l[1]) * t);
                    Assert.True(Math.Sqrt((x - a.XMm) * (x - a.XMm) + (y - a.YMm) * (y - a.YMm)) <= a.RadiusMm + 1e-6);
                    // back in its view it lies on one of that view's lines
                    double px = on.X + x * on.PerMm, py = on.Y + on.Height - y * on.PerMm;
                    Assert.True(source.Min(q => Off(q, px, py)) < 1e-6, $"{v.Name}: {x:F3} {y:F3} is on no line of {a.View}");
                }

                double inside = source.Sum(q => Enumerable.Range(0, 2000).Count(i =>
                {
                    var (x, y) = on.At(q[0] + (q[2] - q[0]) * (i + 0.5) / 2000, q[1] + (q[3] - q[1]) * (i + 0.5) / 2000);
                    return Math.Sqrt((x - a.XMm) * (x - a.XMm) + (y - a.YMm) * (y - a.YMm)) < a.RadiusMm;
                }) / 2000.0 * Long(q)) / on.PerMm;
                Assert.InRange(mine.Sum(Long) / v.PerMm, inside * 0.995 - 1e-6, inside * 1.005 + 1e-6);   // and none of them is missing
            }

            static double Off(double[] q, double x, double y)
            {
                double dx = q[2] - q[0], dy = q[3] - q[1], n = dx * dx + dy * dy, t = n > 0 ? Math.Clamp(((x - q[0]) * dx + (y - q[1]) * dy) / n, 0, 1) : 0;
                return Math.Sqrt(Math.Pow(q[0] + dx * t - x, 2) + Math.Pow(q[1] + dy * t - y, 2));
            }
        }

        [Fact]
        public void NothingStandsOnAnotherAndThePartKeepsItsScale()
        {
            var random = new Random(27);
            var sheets = new Dictionary<string, int>();
            for (int k = 0; k < 200; k++)
            {
                double w = 5 * Math.Pow(60, random.NextDouble()), dp = 5 * Math.Pow(60, random.NextDouble()), h = 2 * Math.Pow(60, random.NextDouble());
                var mesh = Csg.Difference(PrimitiveBuilder.Box(w, dp, h), PrimitiveBuilder.Cylinder(Math.Min(w, dp) * 0.2, 2 * h, 16)).ToMeshModel();
                string[] axes = { "x", "y", "z" }, views = { "front", "top", "left", "A", "B" };
                var sizes = new[] { w, dp, h };
                var sections = Enumerable.Range(0, random.Next(0, 5)).Select(_ => random.Next(3)).Select(a => Cut(axes[a], sizes[a] * random.NextDouble(), random.Next(2) == 0)).ToList();
                var details = Enumerable.Range(0, random.Next(0, 5)).Select(_ => new SheetDetail { View = views[random.Next(5)], XMm = w * random.NextDouble(), YMm = h * random.NextDouble(), RadiusMm = Math.Min(w, h) * (0.05 + 0.4 * random.NextDouble()) }).ToList();
                var d = Draw(mesh, sections, details);
                sheets[d.SheetName] = sheets.TryGetValue(d.SheetName, out int n) ? n + 1 : 1;
                Assert.Equal(Draw(mesh).Scale, d.Scale);
                Assert.Equal(sections.Count + details.Count, d.Views.Count(v => v.Kind != "view") + d.LeftOut.Count);
                Assert.Equal(sections.Count, d.Views.Count(v => v.Kind == "section"));
                foreach (var v in d.Views)
                {
                    Assert.True(v.X >= 14 && v.Y >= 14 && v.X + v.Width <= d.Plot.Width - 14 && v.Y + v.Height <= d.Plot.Height - 14, $"{k}: {v.Name} leaves the frame");
                    Assert.False(v.X + v.Width > d.Plot.Width - 14 - 230 && v.Y + v.Height > d.Plot.Height - 14 - 97, $"{k}: {v.Name} on the title block");
                }

                for (int i = 0; i < d.Views.Count; i++)
                for (int j = i + 1; j < d.Views.Count; j++)
                {
                    var (a, b) = (d.Views[i], d.Views[j]);
                    Assert.False(a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height, $"{k}: {a.Name} on {b.Name}");
                }

                // no title, letter or line runs out of the frame
                foreach (var i in d.Plot.Items.Where(i => i.Kind == "text"))
                {
                    double wide = i.V[2] * PdfText.Width(i.Text), left = i.V[3] == 1 ? i.V[0] - wide / 2 : i.V[3] == 2 ? i.V[0] - wide : i.V[0];
                    Assert.True(left >= 14 && left + wide <= d.Plot.Width - 14 && i.V[1] <= d.Plot.Height - 14 && i.V[1] - i.V[2] >= 10, $"{k}: '{i.Text}' ({i.Class}) at {left:F1} {i.V[1]:F1} on {d.SheetName}");
                }
            }

            _out.WriteLine(string.Join(", ", sheets.OrderBy(s => s.Key).Select(s => s.Key + " " + s.Value)));
        }

        [Fact]
        public void WhatNoLongerMeetsThePartIsNamedAndManyStillEnd()
        {
            var mesh = Block().ToMeshModel();
            var d = Draw(mesh, new[] { Cut("x", 90), Cut("x", 40), Cut("z", 0) }, new[] { new SheetDetail { View = "A", XMm = 5, YMm = 5 }, new SheetDetail { View = "B", XMm = 5, YMm = 5 }, new SheetDetail { View = "top", XMm = 500 } });
            Assert.Equal(new[] { "A", "C", "D", "F" }, d.LeftOut);
            Assert.Equal(new[] { "B", "E" }, d.Views.Where(v => v.Kind != "view").Select(v => v.Name));
            // a detail larger than any sheet is drawn at the scale that fits
            var huge = Draw(mesh, null, new[] { new SheetDetail { View = "top", XMm = 40, YMm = 25, RadiusMm = 50, Scale = 1000 } });
            Assert.Equal("A0", huge.SheetName);
            Assert.Equal(5, huge.Views.Single(v => v.Kind == "detail").Scale);
            var many = Draw(mesh, Enumerable.Range(1, 60).Select(i => Cut("y", i * 0.8)));
            Assert.Equal(60, many.Views.Count(v => v.Kind == "section"));
            Assert.Equal("BH", many.Views.Last(v => v.Kind == "section").Name);
        }

        [Fact]
        public void APlainSetupIsTheSheetWithoutOne()
        {
            var mesh = Block().ToMeshModel();
            string Svg(SheetSetup? s) => WorldDrawing.Part("Part", mesh, "PLA", 0.1, s).Plot.Svg();
            Assert.Equal(Svg(null), Svg(new SheetSetup()));
            Assert.DoesNotContain("class=\"hidden", Svg(new SheetSetup { Hidden = false }));
            Assert.DoesNotContain("class=\"hidden", Svg(new SheetSetup { Hidden = false, Sections = { Cut("x", 40) } }));
            Assert.Contains("class=\"hidden front", Svg(new SheetSetup { Sections = { Cut("x", 40) } }));
        }

        [Fact]
        public void ADrawerKeepsWhatItWorkedOut()
        {
            var mesh = Block().ToMeshModel();
            var drawer = new SheetDrawer("Part", mesh, "PLA", 0.1);
            var random = new Random(5);
            string[] axes = { "x", "y", "z" };
            for (int k = 0; k < 40; k++)
            {
                var setup = new SheetSetup { Hidden = random.Next(2) == 0 };
                for (int i = random.Next(4); i > 0; i--) setup.Sections.Add(Cut(axes[random.Next(3)], 2 * random.Next(1, 9), random.Next(2) == 0));   // the same ones come again under other letters
                if (setup.Sections.Count > 0) setup.Details.Add(new SheetDetail { View = "A", XMm = 12, YMm = 10, RadiusMm = 4 });
                Assert.Equal(WorldDrawing.Part("Part", mesh, "PLA", 0.1, setup).Plot.Svg(), drawer.Draw(setup).Plot.Svg());
            }
        }

        [Fact]
        public void APlaneThroughAViewsLineIsSeenThere()
        {
            // the hole Ø6 stands at (15, 35), the blind one at (60, 13): a plane through either, taken from any view it shows in
            var drawer = new SheetDrawer("Part", Block(180).ToMeshModel(), "PLA", 0.1);
            var d = drawer.Draw(new SheetSetup());
            double Area(SheetSection s) => drawer.Draw(new SheetSetup { Sections = { s } }).Views.Single(v => v.Kind == "section").AreaMm2;
            Assert.Equal(("x", 15.0), Of(drawer.Through("top", true, 15)));
            Assert.Equal(("y", 13.0), Of(drawer.Through("top", false, 13)));
            Assert.Equal(("x", 60.0), Of(drawer.Through("front", true, 60)));
            Assert.Equal(("z", 5.0), Of(drawer.Through("front", false, 5)));
            Assert.Equal(("z", 5.0), Of(drawer.Through("left", false, 5)));
            var left = d.Views.Single(v => v.Name == "left");
            var line = d.Plot.Items.Where(i => i.Class == "hidden left" && Math.Abs(i.V[0] - i.V[2]) < 1e-6).Select(i => left.At(i.V[0], i.V[1]).X).ToList();
            Assert.Contains(line, x => Math.Abs(x - (50 - 13 - 4)) < 0.01);   // the blind hole's side, as the left view has it
            Assert.InRange(Area(drawer.Through("left", true, 50 - 13)), 80 * 20 - 8 * 6 - 1, 80 * 20 - 8 * 6 + 1);
            Assert.Equal(new[] { 13.0, 25, 35 }, SheetDrawer.Places(d, "y").OrderBy(v => v).Select(v => Math.Round(v, 3)));
            Assert.Equal(new[] { 15.0, 40, 60 }, SheetDrawer.Places(d, "x").OrderBy(v => v).Select(v => Math.Round(v, 3)));
            Assert.Equal(new[] { 10.0 }, SheetDrawer.Places(d, "z").Select(v => Math.Round(v, 3)));

            static (string, double) Of(SheetSection s) => (s.Axis, Math.Round(s.AtMm, 6));
        }

        [Fact]
        public void ASectionTakenOffLeavesTheOthersDetailsOnThem()
        {
            var setup = new SheetSetup { Sections = { Cut("x", 10), Cut("x", 20), Cut("x", 30) } };
            foreach (string view in new[] { "top", "A", "B", "C" }) setup.Details.Add(new SheetDetail { View = view, XMm = 5, YMm = 5 });
            var before = setup.Clone();
            Assert.True(before.Same(setup));
            setup.RemoveSection(1);
            Assert.False(before.Same(setup));
            Assert.Equal(new[] { 10.0, 30 }, setup.Sections.Select(s => s.AtMm));
            Assert.Equal(new[] { "top", "A", "B" }, setup.Details.Select(d => d.View));   // what stood on C stands on it still: it is B now
        }

        [Fact]
        public void PictureForTheEye()
        {
            if (Environment.GetEnvironmentVariable("ROBOTWIN_WRITE_PDF") is not { Length: > 0 } path) return;
            var mesh = Block().ToMeshModel();
            var d = Draw(mesh, new[] { Cut("x", 40), Cut("y", 30), Cut("z", 14) }, new[] { new SheetDetail { View = "top", XMm = 15, YMm = 35, RadiusMm = 5 }, new SheetDetail { View = "B", XMm = 55, YMm = 8, RadiusMm = 4 } });
            File.WriteAllBytes(path, d.Plot.Pdf());
        }
    }
}
