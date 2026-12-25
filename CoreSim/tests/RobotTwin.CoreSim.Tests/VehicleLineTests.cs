using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[cizgi-arac] Line modules on a vehicle, and the floor all sensors see: its patches [zemin-yama] and its hills [arazi-isin].</summary>
    public class VehicleLineTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        /// <summary>A rover on the oval track, standing with a line module over the tape: its motors get no supply.</summary>
        private static (Schematic, SchematicPart) Parked(string preset)
        {
            var sch = new Schematic();
            var bat = sch.AddPart(Lib, "bat-4nimh", new GridPoint(0, 0));
            VehicleTemplates.Tie(sch, Lib, bat, "+", "V5");
            VehicleTemplates.Tie(sch, Lib, bat, "-", "GND");
            sch.AddPart(Lib, "motor-tt", new GridPoint(40, 0));
            sch.AddPart(Lib, "motor-tt", new GridPoint(50, 0));
            var p = sch.AddPart(Lib, preset, new GridPoint(80, 0));
            VehicleTemplates.Tie(sch, Lib, p, "VCC", "V5");
            VehicleTemplates.Tie(sch, Lib, p, "GND", "GND");
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, Lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "oval" });
            return (sch, p);
        }

        [Theory]
        [InlineData("line-5ch-module", 0.015, new[] { 2 })]
        [InlineData("qtr-8a-array", 0.009525, new[] { 3, 4 })]
        public void EveryEyeOfALineModuleSeesTheFloorUnderIt(string preset, double pitch, int[] onTape)
        {
            var (sch, p) = Parked(preset);
            using var r = new VehicleRunner(sch);
            r.Step(0.3);
            var link = r.Mechanics!.Sensors.Single(s => s.Mount.RefDes == p.RefDes);
            var eyes = link.Line!.Last!.Channels;
            for (int i = 0; i < eyes.Length; i++)
            {
                double volts = r.Compiled!.PinVoltage(r.Simulator!, p.RefDes, "OUT" + (i + 1)) - r.Compiled.PinVoltage(r.Simulator!, p.RefDes, "GND");
                Assert.Equal(((eyes.Length - 1) / 2.0 - i) * pitch, eyes[i].Spot.Y - r.Mechanics.FootOf(p.RefDes).Position.Y, 3);
                Assert.InRange(eyes[i].Distance, 0.003, 0.006);
                if (onTape.Contains(i)) Assert.True(volts > 3.5 && eyes[i].Reflectance < 0.1, $"eye {i + 1} is over the tape: {volts:F2} V");
                else Assert.True(volts < 1.0 && eyes[i].Reflectance > 0.8, $"eye {i + 1} is over the white floor: {volts:F2} V");
            }

            Assert.True(link.Triggered);
        }

        [Fact]
        public void TheApiTellsEachEyeOfAVehiclesLineModule()
        {
            var (sch, p) = Parked("line-5ch-module");
            string dir = Path.Combine(Path.GetTempPath(), "robotwin-arac-cizgi-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "arac.rwproj");
                new Formats.ProjectPackage { Schematic = sch }.Save(path);
                using var s = new ApiSession();
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                s.Call("circuit.run", new JsonObject());
                s.Call("sim.step", new JsonObject { ["dt"] = 0.2 });
                var read = s.Call("sensor.read", new JsonObject { ["name"] = p.RefDes })!;
                var eyes = read["channels"]!.AsArray();
                Assert.Equal(5, eyes.Count);
                Assert.Equal(new[] { true, true, false, true, true }, eyes.Select(e => (bool)e!["low"]!).ToArray());
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void ALineModuleHangsFourMillimetresOverTheFloorAndAnOldMountComesDown()
        {
            var (sch, p) = Parked("tcrt5000-module");
            var mount = sch.Assembly!.Sensors.Single(s => s.RefDes == p.RefDes);
            Assert.Equal(0.004, sch.Assembly.RideHeight + sch.Assembly.DeckZ + mount.Z, 9);
            mount.Z += 0.012;   // as vehicles were saved until now
            var run = sch.Assembly.Placed(sch, Lib);
            Assert.Equal(0.004, run.RideHeight + run.DeckZ + run.Sensors.Single(s => s.RefDes == p.RefDes).Z, 9);
            Assert.Equal(0.016, sch.Assembly.RideHeight + sch.Assembly.DeckZ + mount.Z, 9);   // the project's own document is left alone

            var world = ProjectAssembly.Build(new Formats.ProjectPackage { Schematic = sch }, Lib);
            var module = world.Objects.Single(o => o.PartId == SensingParts.Tcrt5000Id);
            Assert.Equal(0.004, module.Pose.Z, 4);   // and in a world at the same height

            mount.Z += 0.001;   // a height of the user's own stays
            Assert.Same(sch.Assembly, sch.Assembly.Placed(sch, Lib));
        }

        [Fact]
        public void APatchOfAnotherMaterialGivesBackItsOwnLight()
        {
            var env = new WorldSpec { Width = 4, Depth = 4, Sensing = new SensingEnvironment { FloorReflectance = 0.85 } };
            env.Regions.Add(new WorldRegion { X = 1, Y = 0, SizeX = 0.6, SizeY = 0.6, Material = "asphalt" });
            env.Sensing.Tapes.Add(new FloorTape { Width = 0.02, Points = { new[] { 0.8, 0.0 }, new[] { 1.2, 0.0 } } });
            var floor = new FloorOptics(env);
            Assert.Equal(0.85, floor.At(0, 0).Diffuse, 9);
            Assert.Equal(env.ToArena().Reflectance(1, 0.2), floor.At(1, 0.2).Diffuse, 9);
            Assert.Equal(0, floor.At(1, 0).Tape);   // a tape stuck on it is seen over it
        }

        [Fact]
        public void AWorldsSensorsSeeItsHills()
        {
            const double slope = 10;
            double tilt = Math.Tan(slope * Math.PI / 180);
            var w = new WorldDocument { Terrain = new TerrainMap(4, 4, 0.05, 0, 0, "concrete") };
            w.Terrain.Fill((x, y) => x * tilt);
            w.Environment.Walls = false;
            var s = w.AddComponent(Lib, "tcrt5000-module", new WorldPose { X = 0.5, Z = 0.5 * tilt + 0.0035, Pitch = -slope });
            var bat = w.AddComponent(Lib, "bat-4nimh", new WorldPose { X = -0.8, Y = -0.8 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = s.Id, Pin = "VCC" });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = s.Id, Pin = "GND" });
            s.IsStatic = bat.IsStatic = true;
            using var r = new WorldRunner(w);
            r.Step(0.05);

            // straight down on it, and level into it from 0.1 m over its middle
            var down = r.Sensing!.Cast(s.Id, new Vec3(0.5, 0, 1), -Vec3.UnitZ, 5);
            Assert.Equal(1 - 0.5 * tilt, down.Distance, 5);
            Assert.Equal(0.35, down.Reflectance, 9);   // concrete's, not the floor's under it
            Assert.Equal(0.1 / tilt, r.Sensing.Cast(s.Id, new Vec3(0, 0, 0.1), Vec3.UnitX, 5).Distance, 5);
            Assert.True(double.IsInfinity(r.Sensing.Cast(s.Id, new Vec3(0, 0, 0.1), -Vec3.UnitX, 5).Distance), "nothing down the hill");

            var eye = r.Sensing.Sensors.Get<LineSensorReading>(s.Id)!.Channels[0];
            Assert.InRange(eye.Distance, 0.002, 0.006);
            Assert.True(eye.DigitalLow == true, "the slope under it is seen, not a floor far below");
        }
    }
}
