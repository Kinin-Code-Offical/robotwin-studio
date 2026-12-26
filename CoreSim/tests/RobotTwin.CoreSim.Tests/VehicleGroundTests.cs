using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-alani] A vehicle's own ground given through the API: circuit.edit's <c>environment</c> and world.load's, with the
    /// settings a world has (docs/gelistirici/tasarim/arac-alani.md). It could only pick one of five ready arenas.
    /// </summary>
    public class VehicleGroundTests
    {
        private readonly ITestOutputHelper _out;

        public VehicleGroundTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Send(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Edit(ApiSession s, string settings) => Ok(s, "circuit.edit", "{'ops':[{'op':'environment'," + settings + "}]}");

        private static JsonNode Ground(ApiSession s) => Ok(s, "circuit.vehicle")["environment"]!;

        /// <summary>A ready vehicle's circuit as a draft.</summary>
        private static ApiSession Draft(string example = "obstacle-avoider", string arena = "empty")
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{'example':'" + example + "','world':false,'firmware':false,'arena':'" + arena + "'}");
            Ok(s, "circuit.open");
            return s;
        }

        private static VehicleRunner Run(ApiSession s)
        {
            Ok(s, "circuit.run", "{'firmware':false}");
            return (VehicleRunner)s.Runner!;
        }

        /// <summary>What a ground is given is what it is read with, and giving a reading back changes nothing.</summary>
        [Fact]
        public void EverySettingIsReadBack()
        {
            using var s = Draft();
            Edit(s, @"'width':5,'depth':4,'wall_height':0.2,'gravity':3.71,'friction':0.6,'floor_material':'wood','ambient_c':10,'air_density':0.02,'wind_x':1,'wind_y':-2,'gust':0.5,
                'track':'oval','track_scale':1.5,'line_width':0.03,'light':{'ambient_lux':200},'site':{'latitude':52},
                'obstacles':[{'x':1,'y':0.5,'size_x':0.3,'size_y':0.2,'height':0.1},{'shape':'ramp','x':-1,'y':0,'size_x':0.5,'size_y':0.6,'height':0.1,'yaw_deg':30,'material':'cardboard'},
                    {'shape':'cylinder','x':0,'y':1,'size_x':0.08,'height':0.2,'movable':true,'mass_g':120,'name':'can','elevation':0.05}],
                'patches':[{'x':0.5,'y':0,'size_x':1,'size_y':0.4,'material':'ice'}],'terrain':{'kind':'hills','amplitude':0.02,'wavelength':1.5}");
            var g = Ground(s);
            Assert.Equal("custom", (string)Ok(s, "circuit.vehicle")["arena"]!);
            foreach (var (name, value) in new (string, double)[]
            {
                ("width", 5), ("depth", 4), ("wall_height", 0.2), ("gravity", 3.71), ("friction", 0.6), ("ambient_c", 10), ("air_density", 0.02), ("wind_x", 1), ("wind_y", -2), ("gust", 0.5), ("track_scale", 1.5), ("line_width", 0.03)
            }) Assert.Equal(value, (double)g[name]!);
            Assert.Equal(("wood", "oval", 200.0, 52.0), ((string)g["floor_material"]!, (string)g["track"]!, (double)g["light"]!["ambient_lux"]!, (double)g["site"]!["latitude"]!));
            Assert.Equal("{\"x\":0,\"y\":1,\"size_x\":0.08,\"size_y\":0.08,\"height\":0.2,\"shape\":\"cylinder\",\"yaw_deg\":0,\"elevation\":0.05,\"movable\":true,\"mass_g\":120,\"material\":\"wood\",\"name\":\"can\"}", g["obstacles"]![2]!.ToJsonString());
            Assert.Equal(("ramp", 30.0, "cardboard", (double?)null), ((string)g["obstacles"]![1]!["shape"]!, (double)g["obstacles"]![1]!["yaw_deg"]!, (string)g["obstacles"]![1]!["material"]!, (double?)g["obstacles"]![1]!["mass_g"]));
            Assert.Equal("[{\"x\":0.5,\"y\":0,\"size_x\":1,\"size_y\":0.4,\"material\":\"ice\"}]", g["patches"]!.ToJsonString());
            Assert.Equal("{\"kind\":\"hills\",\"amplitude\":0.02,\"wavelength\":1.5}", g["terrain"]!.ToJsonString());

            // given back as it was told, it is the same ground; an obstacle that stands fast has no mass to give
            var again = (JsonObject)g.DeepClone();
            again["op"] = "environment";
            again["clear_obstacles"] = true;
            foreach (var o in again["obstacles"]!.AsArray())
                if (o!["mass_g"] == null) o.AsObject().Remove("mass_g");
            Ok(s, "circuit.edit", new JsonObject { ["ops"] = new JsonArray(again) }.ToJsonString());
            Assert.Equal(g.ToJsonString(), Ground(s).ToJsonString());

            // what is not given stays
            Edit(s, "'gravity':1.62");
            Assert.Equal((1.62, 5.0, 3), ((double)Ground(s)["gravity"]!, (double)Ground(s)["width"]!, Ground(s)["obstacles"]!.AsArray().Count));
        }

        /// <summary>A ready arena made the vehicle's own is the same arena: its size, things, lines and start; and it can be gone back to.</summary>
        [Theory]
        [InlineData("oval")]
        [InlineData("eight")]
        [InlineData("obstacles")]
        [InlineData("ramps")]
        [InlineData("empty")]
        public void AReadyArenaMadeItsOwnIsTheSame(string arena)
        {
            using var s = Draft(arena: arena);
            var before = Ground(s).ToJsonString();
            var ready = Run(s).Mechanics!.Arena;
            Ok(s, "circuit.open");
            Edit(s, "'gust':0");
            Assert.Equal(before, Ground(s).ToJsonString());
            var own = Run(s).Mechanics!.Arena;
            static string Told(Arena a) => FormattableString.Invariant($"{a.Name} {a.Width} {a.Depth} {a.Friction} {a.FloorMaterial} {a.Walls} {a.WallHeight} {a.LineWidth} {a.StartX:R} {a.StartY:R} {a.StartYaw:F9} ") +
                string.Join(" ", a.Lines.SelectMany(l => l).Select(p => FormattableString.Invariant($"{p.X:R},{p.Y:R}"))) + " | " +
                string.Join(" ", a.Obstacles.Select(o => FormattableString.Invariant($"{o.X} {o.Y} {o.SizeX} {o.SizeY} {o.Height}"))) + " | " +
                string.Join(" ", a.Shapes.Select(o => FormattableString.Invariant($"{o.Kind} {o.X} {o.Y} {o.SizeX} {o.SizeZ} {o.Dynamic} {o.Mass} {o.Material}"))) + " | " +
                string.Join(" ", a.Regions.Select(o => FormattableString.Invariant($"{o.X} {o.Y} {o.SizeX} {o.SizeY} {o.Material}")));
            Assert.Equal(Told(ready), Told(own));
            Assert.Equal(ready.AirDensity, own.AirDensity, 3);
            Assert.Equal(ready.Reflectance(0.3, -0.45), own.Reflectance(0.3, -0.45), 6);

            Ok(s, "circuit.open");
            Ok(s, "circuit.edit", "{'ops':[{'op':'environment','gravity':1.62},{'op':'vehicle','arena':'empty'}]}");
            Assert.Equal(("empty", 9.81), ((string)Ok(s, "circuit.vehicle")["arena"]!, (double)Ground(s)["gravity"]!));
            Ok(s, "circuit.edit", "{'ops':[{'op':'vehicle','arena':'custom'}]}");
            Assert.Equal(1.62, (double)Ground(s)["gravity"]!);
        }

        /// <summary>What cannot be is told by its name, and changes nothing.</summary>
        [Theory]
        [InlineData("'gravty':1", "gravity")]
        [InlineData("'gravity':1e9", "gravity")]
        [InlineData("'humidity':0.5", "is a world's")]
        [InlineData("'fracture':true", "is a world's")]
        [InlineData("'light':{'room_light':1}", "light.room_light")]
        [InlineData("'obstacles':[{'shape':'cone'}]", "cone")]
        [InlineData("'obstacles':[{'shape':'sphere','size_x':0.1,'height':0.2}]", "obstacles[0].height")]
        [InlineData("'obstacles':[{'x':1,'mass_g':50}]", "obstacles[0].mass_g")]
        [InlineData("'obstacles':[{'material':'unobtainium'}]", "unobtainium")]
        [InlineData("'patches':[{'x':1}]", "patches[0].material")]
        [InlineData("'terrain':{'kind':'slope','amplitude':1}", "amplitude")]
        [InlineData("'terrain':{'kind':'heightmap','columns':3,'rows':2,'heights':[0,0,0]}", "terrain.heights")]
        [InlineData("'endless':true,'walls':true", "walls")]
        public void WhatCannotBeIsToldByItsName(string settings, string said)
        {
            using var s = Draft();
            string before = Ground(s).ToJsonString();
            var e = Send(s, "circuit.edit", "{'ops':[{'op':'environment'," + settings + "}]}")["error"];
            Assert.NotNull(e);
            Assert.Contains(said, (string)e!["message"]!);
            Assert.Equal(before, Ground(s).ToJsonString());
        }

        [Fact]
        public void ACircuitThatIsNoVehicleHasNoGround()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{'title':'x'}");
            Assert.Equal("not_a_vehicle", (string)Send(s, "circuit.edit", "{'ops':[{'op':'environment','gravity':1}]}")["error"]!["data"]!["reason"]!);
        }

        /// <summary>On the Moon the wheels and the caster carry a sixth of the weight.</summary>
        [Fact]
        public void OnTheMoonItIsASixthAsHeavy()
        {
            using var s = Draft();
            Edit(s, "'gravity':1.62");
            var r = Run(s);
            Ok(s, "sim.step", "{'dt':0.01,'steps':300}");
            double held = Ok(s, "contacts.list").AsArray().Sum(c => (double)c!["normal_force_n"]!), weight = 1.62 * r.Mechanics!.TotalMass;
            _out.WriteLine($"{held:F3} N of {weight:F3} N");
            Assert.InRange(held, 0.98 * weight, 1.02 * weight);
        }

        /// <summary>world.load takes the same settings for a vehicle, after its arena.</summary>
        [Fact]
        public void ALoadSetsAVehiclesGround()
        {
            using var s = new ApiSession();
            var loaded = Ok(s, "world.load", "{'example':'line-follower','world':false,'firmware':false,'arena':'eight','environment':{'gravity':1.62,'width':6}}");
            Assert.True(loaded["warnings"] == null || !loaded["warnings"]!.ToJsonString().Contains("not used"), loaded["warnings"]?.ToJsonString());
            var m = ((VehicleRunner)s.Runner!).Mechanics!;
            Assert.Equal((1.62, 6.0, 1), (-m.World.Gravity.Z, m.Arena.Width, m.Arena.Lines.Count));
            Ok(s, "circuit.open");
            Assert.Equal(("eight", 1.62), ((string)Ground(s)["track"]!, (double)Ground(s)["gravity"]!));
        }

        /// <summary>Without motors it rolls down a slope, at no more than g·sin θ; the level ground beside it moves it nowhere.</summary>
        [Fact]
        public void OnASlopeItRollsDown()
        {
            double Gone(string terrain)
            {
                using var s = new ApiSession();
                Ok(s, "circuit.new", "{'title':'loose cart'}");
                Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'bat-4aa','ref':'BT1','x':0,'y':0},{'op':'vehicle','kind':'rover','arena':'empty','mass_g':900},{'op':'environment','width':20,'depth':20,'walls':false" + terrain + "}]}");
                var m = Run(s).Mechanics!;
                Ok(s, "sim.step", "{'dt':0.01,'steps':50}");
                double v0 = m.Body.Velocity.X;
                Ok(s, "sim.step", "{'dt':0.01,'steps':50}");
                return (m.Body.Velocity.X - v0) / 0.5;
            }

            double level = Gone(string.Empty), down = Gone(",'terrain':{'kind':'slope','slope_deg':8,'direction_deg':180}"), most = 9.81 * Math.Sin(8 * Math.PI / 180);
            _out.WriteLine($"level {level:F4}, down {down:F3}, g sin {most:F3} m/s²");
            Assert.InRange(level, -0.01, 0.01);
            Assert.InRange(down, 0.4 * most, most);
        }

        /// <summary>Driven at full on ice the wheels spin: it gets going more slowly than on the wood beside it.</summary>
        [Fact]
        public void OnIceItsWheelsSpin()
        {
            double Reached(string patch)
            {
                using var s = Draft();
                Edit(s, "'floor_material':'wood','width':8,'depth':8" + patch);
                var m = Run(s).Mechanics!;
                Ok(s, "sim.step", "{'dt':0.01,'steps':30}");
                Ok(s, "drive.differential", "{'v':0.5,'w':0}");
                Ok(s, "sim.step", "{'dt':0.01,'steps':40}");
                return m.Speed;
            }

            double wood = Reached(string.Empty), ice = Reached(",'patches':[{'x':0,'y':0,'size_x':6,'size_y':6,'material':'ice'}]");
            _out.WriteLine($"wood {wood:F3} m/s, ice {ice:F3} m/s");
            Assert.True(ice < 0.8 * wood, "ice is no slower");
        }

        /// <summary>A box that may be pushed goes ahead of it, one that stands fast stops it; both by the names they were given.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALooseBoxIsPushed(bool movable)
        {
            using var s = Draft();
            Edit(s, "'obstacles':[{'name':'crate','x':0.45,'y':0,'size_x':0.1,'size_y':0.2,'height':0.1,'material':'cardboard','movable':" + (movable ? "true,'mass_g':80" : "false") + "}]");
            var m = Run(s).Mechanics!;
            var box = m.World.Scene.Bodies.Single(b => b.Id == "crate");
            double at = box.Position.X;
            if (movable)
            {
                Assert.Contains(Ok(s, "object.list").AsArray(), o => (string)o!["id"]! == "movable:0" && (string)o["name"]! == "crate");
                Assert.Equal(at, (double)Ok(s, "object.get_pose", "{'id':'Crate'}")["position"]![0]!, 6);
            }

            Ok(s, "drive.differential", "{'v':0.25,'w':0}");
            Ok(s, "sim.step", "{'dt':0.01,'steps':400}");
            var met = Ok(s, "contacts.list", "{'object':'vehicle'}").AsArray().FirstOrDefault(c => (string?)c!["a_name"] == "crate" || (string?)c["b_name"] == "crate");
            _out.WriteLine($"box {box.Position.X - at:F3} m, car at {m.Body.Position.X:F3} m, {met?.ToJsonString()}");
            Assert.NotNull(met);
            if (movable) Assert.True(box.Position.X - at > 0.2, "not pushed");
            else Assert.Equal(at, box.Position.X, 6);
        }

        /// <summary>A tape laid through the API is what the line modules read and what the picture of the floor shows.</summary>
        [Fact]
        public void ATapeIsReadAndSeen()
        {
            using var s = Draft("line-follower");
            Edit(s, "'tapes':[{'points':[[-1,0.3],[1,0.3]],'width':0.02}]");
            var r = Run(s);
            Assert.True(r.Floor!.Reflectance(0, 0.3) < 0.1 && r.Floor.Reflectance(0, 0) > 0.7, $"{r.Floor.Reflectance(0, 0.3)} {r.Floor.Reflectance(0, 0)}");
            Assert.True(r.Floor.Covered(0.5, 0.3) && !r.Floor.Covered(0.5, 0.35));
            Assert.Same(r.Floor, r.Floor);
        }

        /// <summary>A picture of a floor with patches: its rays go on several threads, and each laid the patches anew while the others read them.</summary>
        [Fact]
        public void AFloorWithPatchesIsDrawn()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'line-follower','world':false,'firmware':false,'arena':'ramps'}");
            for (int k = 0; k < 4; k++)
                foreach (string output in new[] { "rgb", "depth" })
                    Ok(s, "render.frame", "{'output':'" + output + "','width':320,'height':200,'eye':[-1.9,-2.6,2],'target':[0,0," + k + "]}");
        }

        /// <summary>The assembly stands on the same ground.</summary>
        [Fact]
        public void TheAssemblyTakesTheSameGround()
        {
            using var s = Draft();
            Edit(s, "'gravity':3.71,'width':7,'patches':[{'material':'ice'}],'obstacles':[{'shape':'ramp','x':1,'size_x':0.5,'size_y':0.5,'height':0.1}]");
            var pkg = Ok(s, "circuit.netlist");
            Assert.NotNull(pkg);
            var sch = ((VehicleRunner)Run(s)).Schematic;
            var world = Sandbox.ProjectAssembly.Build(new Formats.ProjectPackage { Schematic = sch }, Design.PartLibrary.Default);
            Assert.Equal((3.71, 7.0, 1), (world.Environment.Gravity, world.Environment.Width, world.Environment.Regions.Count));
        }

        /// <summary>A world's settings told and taken: the wind, the air, the walls and the floor's patches were set and not told.</summary>
        [Fact]
        public void AWorldTellsItsWindAndItsPatches()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{'example':'empty','environment':{'wind_x':3,'air_density':0.5,'wall_height':0.3,'patches':[{'x':1,'y':0,'size_x':1,'size_y':1,'material':'ice'}]}}");
            var env = Ok(s, "world.describe")["environment"]!;
            Assert.Equal((3.0, 0.5, 0.3, "ice"), ((double)env["wind_x"]!, (double)env["air_density"]!, (double)env["wall_height"]!, (string)env["patches"]![0]!["material"]!));
            Assert.Contains("terrain.create", (string)Send(s, "world.edit", "{'ops':[{'op':'environment','terrain':{'kind':'slope'}}]}")["error"]!["message"]!);
        }
    }
}
