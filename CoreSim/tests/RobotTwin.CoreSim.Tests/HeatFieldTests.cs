using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [e-render-fizik] The temperature inside a part: a part whose material and shape ask for it holds a field of cells, not
    /// one temperature. A thin aluminium rod held at one end in a 100 °C block falls off along its length as a fin does,
    /// cosh(m(Lc − x))/cosh(m·Lc) with m = √(h·P/(k·A)); a PLA bar warmed at one end softens and lets go there while the joint
    /// at its cold end keeps its strength; a steel cube stays one temperature.
    /// </summary>
    public class HeatFieldTests
    {
        private readonly ITestOutputHelper _out;

        public HeatFieldTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? StructuralMaterial.For(o.Material).Density * o.SizeX * o.SizeY * o.SizeZ, Shape = "box" };   // (as heavy as its stuff)

        private static string F(double v) => v.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>
        /// A 150 × 3 × 3 mm aluminium rod (k 167 W/mK) held at one end in a steel block kept at 100 °C, in still 20 °C air: its
        /// cells (nine along it, one across) settle on the fin's profile from its first cell to its tip within 2 % of the
        /// base's rise, the tip's own face taken as Lc = L + A/P.
        /// </summary>
        [Fact]
        public void AThinRodHeldInAHotBlockFallsOffAlongItAsAFin()
        {
            const double L = 0.15, t = 0.003;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var block = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = -0.015, Z = 0.5 - 0.0135 }, "ÇELİK");
            block.IsStatic = true;
            var rod = w.AddBody("box", L, t, t, new WorldPose { X = L / 2, Z = 0.5 }, "ALÜMİNYUM");
            rod.IsStatic = true;
            rod.Parameters["temperature"] = "20";
            w.Joints.Add(new WorldJoint { Id = "held", Kind = WorldJointKind.Fixed, ObjectA = rod.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 0.5 + t / 2 });

            var p = WorldPhysics.Build(w, Geometry, null);
            Assert.Null(p.HeatFieldOf(block.Id));   // a steel cube conducts its heat through itself at once
            var f = p.HeatFieldOf(rod.Id);
            Assert.NotNull(f);
            Assert.Equal(1, f!.Grid.Ny);
            Assert.Equal(1, f.Grid.Nz);
            Assert.InRange(f.Grid.Nx, 8, 10);

            double last = 0;
            for (int i = 0; i < 24000; i++)
            {
                p.SetTemperature(block.Id, 100);
                p.Advance(0.05, null);
                if (i == 23000) last = f.T.Sum();
            }

            Assert.True(Math.Abs(f.T.Sum() - last) < 0.01 * f.Count, "it has settled");
            // still air over the 3 mm rod (Churchill and Chu at its mean temperature) and the radiation of its surface
            var mat = p.MaterialOf(rod.Id)!;
            double tm = f.Mean() + 273.15, ta = 20 + 273.15;
            double h = ConvectionReference.StillAir(t, f.Mean(), 20) + mat.Emissivity * 5.670374419e-8 * (tm * tm + ta * ta) * (tm + ta);
            double perimeter = 4 * t, area = t * t, m = Math.Sqrt(h * perimeter / (mat.Conductivity * area)), lc = L + area / perimeter;
            double x0 = f.Grid.Centre(0).X - f.Grid.Min.X, theta0 = f.T[0] - 20;
            _out.WriteLine($"{f.Grid.Nx} cells along, h {h:F2} W/m²K, m {m:F2} /m, base cell {f.T[0]:F2} °C, tip {f.T[^1]:F2} °C");
            double worst = 0, finEnd = 0, cellEnd = 0;   // [d21-1b]
            for (int c = 0; c < f.Count; c++)
            {
                double x = f.Grid.Centre(c).X - f.Grid.Min.X;
                double fin = Math.Cosh(m * (lc - x)) / Math.Cosh(m * (lc - x0)), cell = (f.T[c] - 20) / theta0;
                _out.WriteLine($"x {x * 1000:F1} mm: {F(cell)} (fin {F(fin)})");
                worst = Math.Max(worst, Math.Abs(cell - fin));
                finEnd = fin;
                cellEnd = cell;
                Assert.InRange(cell, fin - 0.02, fin + 0.02);
            }

            ValidationRecord.Cells("heat.fin", ValidationRecord.Text("1,000 … {0}", "1.000 … {0}", ValidationRecord.Num(finEnd, "0.000")),
                ValidationRecord.Text("1,000 … {0}", "1.000 … {0}", ValidationRecord.Num(cellEnd, "0.000")),
                ValidationRecord.Text("en çok {0}", "at most {0}", ValidationRecord.Num(worst, "0.000")), ValidationRecord.Cell.Of("—"));
            Assert.Equal(f.Hottest, p.TemperatureOf(rod.Id), 9);
            // a point between two cells reads between them
            var body = p.Scene.FindBody(rod.Id)!;
            var between = body.Position + body.Orientation.Rotate((f.Grid.Centre(2) + f.Grid.Centre(3)) * 0.5);
            Assert.Equal((f.T[2] + f.T[3]) / 2, p.TemperatureAt(rod.Id, between), 6);
        }

        /// <summary>
        /// A 100 × 10 × 10 mm PLA bar (k 0.13 W/mK) hung between two steel blocks, one kept at 120 °C: the face the hot block
        /// holds passes its glass transition and the joint there keeps about 1 % of its strength; a centimetre in the bar is
        /// barely warm (PLA's fin decays over a few millimetres) and the joint at its cold end keeps all of its strength. One
        /// temperature for the bar would have softened both or neither.
        /// </summary>
        [Fact]
        public void APlaBarWarmedAtOneEndSoftensThereOnly()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = -0.065, Z = 0.5 - 0.01 }, "ÇELİK");
            hot.IsStatic = true;
            var cold = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = 0.065, Z = 0.5 - 0.01 }, "ÇELİK");
            cold.IsStatic = true;
            var bar = w.AddBody("box", 0.1, 0.01, 0.01, new WorldPose { Z = 0.5 }, "PLA");
            bar.Parameters["temperature"] = "20";
            bar.MassKg = 1240 * 0.1 * 0.01 * 0.01;
            w.Joints.Add(new WorldJoint { Id = "hot", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = hot.Id, AnchorX = -0.05, AnchorZ = 0.505, BreakForce = 500 });
            w.Joints.Add(new WorldJoint { Id = "cold", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = cold.Id, AnchorX = 0.05, AnchorZ = 0.505, BreakForce = 500 });

            var p = WorldPhysics.Build(w, Geometry, null);
            var f = p.HeatFieldOf(bar.Id)!;
            Assert.NotNull(f);
            _out.WriteLine($"grid {f.Grid.Nx} × {f.Grid.Ny} × {f.Grid.Nz}");
            Assert.True(f.Grid.Nx >= 16, "its cells go along its length");
            var hotJoint = p.Scene.Joints.First(j => j.Id == "hot");
            var coldJoint = p.Scene.Joints.First(j => j.Id == "cold");
            double strength = hotJoint.BreakForce;
            for (int i = 0; i < 6000; i++)
            {
                p.SetTemperature(hot.Id, 120);
                p.Advance(0.02, null);
            }

            var body = p.Scene.FindBody(bar.Id)!;
            double TempAt(double x) => p.TemperatureAt(bar.Id, body.Position + body.Orientation.Rotate(new Vec3(x, 0, 0)));
            _out.WriteLine($"along the bar: {string.Join(" ", Enumerable.Range(0, 11).Select(k => TempAt(-0.05 + k * 0.01).ToString("F1", CultureInfo.InvariantCulture)))} °C");
            _out.WriteLine($"hottest cell {f.Hottest:F1} °C; hot joint {hotJoint.BreakForce:F1} N of {strength:F0}, cold joint {coldJoint.BreakForce:F1} N; state {p.MaterialStateOf(bar.Id)}");
            Assert.InRange(f.Hottest, 40, 80);   // its first four millimetres on the whole; the face itself is past PLA's 60 °C glass transition
            Assert.True(TempAt(-0.04) < 30, "a centimetre in, PLA has let little of it through");
            Assert.True(TempAt(0.048) < 25, "the room's temperature at the cold end");
            Assert.True(hotJoint.Enabled && coldJoint.Enabled);
            Assert.True(hotJoint.BreakForce < 0.2 * strength, "the joint at the hot end has softened");
            Assert.InRange(coldJoint.BreakForce, 0.99 * strength, 1.01 * strength);   // PLA's own strength at the room's temperature
            Assert.Equal("yumuşadı", p.MaterialStateOf(bar.Id));
        }

        /// <summary>
        /// A render keeps the field: a PLA bar held in a 200 °C steel block is recorded cell by cell, its end in the block
        /// warmer than its far end; the colour modes read it at any point of the part between its cells, and the result saved
        /// and loaded again reads the same.
        /// </summary>
        [Fact]
        public void ARenderKeepsThePartsTemperatureField()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var block = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = -0.065, Z = 0.1 - 0.01 }, "ÇELİK");
            block.IsStatic = true;
            block.Parameters["temperature"] = "200";
            var bar = w.AddBody("box", 0.1, 0.01, 0.01, new WorldPose { Z = 0.1 }, "PLA");
            bar.IsStatic = true;
            bar.Parameters["temperature"] = "20";
            w.Joints.Add(new WorldJoint { Id = "held", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = -0.05, AnchorZ = 0.105 });
            var s = new RobotTwin.CoreSim.Analysis.AnalysisSettings
            {
                Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 2, OutputRate = 60,
                Accuracy = RobotTwin.CoreSim.Analysis.AccuracyPreset.Fast, Firmware = false
            };

            var r = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(w, s);
            var track = Assert.Single(r.HeatFields);
            Assert.Equal(bar.Id, track.ObjectId);
            Assert.True(track.Frames.Count > 10);
            var last = track.Frames[^1];
            double end = RobotTwin.CoreSim.Analysis.RenderColourModes.TemperatureAt(r, bar.Id, new Vec3(-0.049, 0, 0.005), r.Channels.Time(r.Channels.Count - 1))!.Value;
            double far = RobotTwin.CoreSim.Analysis.RenderColourModes.TemperatureAt(r, bar.Id, new Vec3(0.049, 0, 0.005), r.Channels.Time(r.Channels.Count - 1))!.Value;
            _out.WriteLine($"{track.Grid.Nx} × {track.Grid.Ny} × {track.Grid.Nz} cells, {track.Frames.Count} frames; hottest {last.Max():F2} °C, at the block's end {end:F2} °C, far end {far:F2} °C");
            Assert.True(last.Max() > 21, "the cell in the block has warmed");
            Assert.True(end > far + 0.1, "the end in the block is warmer than the far end");
            Assert.Equal(last[3], track.At(track.CentreInObject(3), track.Times[^1]), 4);

            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-heatfield-" + Guid.NewGuid().ToString("N") + RobotTwin.CoreSim.Analysis.AnalysisResult.Extension);
            try
            {
                r.Save(path);
                var back = Assert.Single(RobotTwin.CoreSim.Analysis.AnalysisResult.Load(path).HeatFields);
                Assert.Equal(track.Grid.Grid, back.Grid.Grid);
                Assert.Equal(track.Times, back.Times);
                Assert.Equal(last, back.Frames[^1]);
                Assert.Equal(track.At(new Vec3(-0.03, 0.002, 0.004), 1.234), back.At(new Vec3(-0.03, 0.002, 0.004), 1.234), 9);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// The grid follows how far heat spreads in the part: none for a 20 mm steel cube or a short thick aluminium block
        /// (m·L under a quarter along every axis), a long one for a plastic bar, a plate's two in-plane axes for a plastic plate.
        /// </summary>
        [Fact]
        public void TheGridFollowsHowFarHeatSpreadsInThePart()
        {
            var w = new WorldDocument();
            var cube = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0 }, "ÇELİK");
            var block = w.AddBody("box", 0.04, 0.03, 0.02, new WorldPose { X = 0.2 }, "ALÜMİNYUM");
            var plate = w.AddBody("box", 0.2, 0.15, 0.003, new WorldPose { X = 0.5 }, "PLA");
            foreach (var o in new[] { cube, block, plate }) o.IsStatic = true;
            var p = WorldPhysics.Build(w, Geometry, null);
            Assert.Null(p.HeatFieldOf(cube.Id));
            Assert.Null(p.HeatFieldOf(block.Id));
            var f = p.HeatFieldOf(plate.Id)!;
            _out.WriteLine($"PLA plate: {f.Grid.Nx} × {f.Grid.Ny} × {f.Grid.Nz} cells, {f.Count} in all");
            Assert.True(f.Grid.Nx >= 8 && f.Grid.Ny >= 8 && f.Grid.Nz == 1);
            Assert.True(f.Count <= WorldPhysics.HeatFieldMaxCells);
            Assert.Equal(p.HeatFieldOf(plate.Id)!.C.Sum(), StructuralMaterial.For("PLA").Density * 0.2 * 0.15 * 0.003 * StructuralMaterial.For("PLA").SpecificHeat, 6);
        }
    }
}
