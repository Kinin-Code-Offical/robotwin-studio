using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cizge-neden] The interaction graph's edges that act over a distance or through a machine, each against what theory gives it: a screw's nut and its
    /// carriage, two meshing gears in bearings of their own, a joint that follows another, a rope and the pulley under it, a hot plate and the one it shines on, a hot
    /// part and the liquid round it, a propeller and what stands in its slipstream, a pot's gas and its lid.
    /// </summary>
    public class InteractionEdgeTests
    {
        private const double G = 9.81;

        private readonly ITestOutputHelper _out;

        public InteractionEdgeTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Physics(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        private static bool Joins(Interaction e, WorldObject a, WorldObject b) => e.A == a.Id && e.B == b.Id || e.A == b.Id && e.B == a.Id;

        private Interaction Edge(WorldPhysics p, WorldObject a, WorldObject b, InteractionKind kind)
        {
            var e = p.Graph().Edges.Single(x => x.Kind == kind && Joins(x, a, b));
            _out.WriteLine(e.ToString());
            return e;
        }

        private static WorldJoint On(WorldDocument w, WorldObject o, WorldJointKind kind, double speed = 0)
        {
            var j = new WorldJoint { Id = "j-" + o.Id, Kind = kind, ObjectA = o.Id, AnchorX = o.Pose.X, AnchorZ = o.Pose.Z, AxisZ = 1 };
            if (speed != 0) (j.Drive, j.DriveTarget, j.DriveForce) = (WorldJoint.DriveSpeedMode, speed, 2);
            w.Joints.Add(j);
            return j;
        }

        /// <summary>
        /// A T8×8 screw lowering a 0.5 kg carriage: the edge between the two is the torque the nut turns the screw with, F·l/(2π) by the carriage's weight (what the thread
        /// rubs away is friction at the screw, beside it). Two gears on shafts of their own, and a joint that follows another at half its angle, join parts nothing else does.
        /// </summary>
        [Fact]
        public void AScrewGearsAndAFollowingJointJoinTheirParts()
        {
            var w = new WorldDocument();
            var pinion = w.AddBody("cylinder", 0.02, 0.02, 0.01, new WorldPose { X = 0, Z = 0.2 }, "PLA");
            var wheel = w.AddBody("cylinder", 0.04, 0.04, 0.01, new WorldPose { X = 0.03, Z = 0.2 }, "PLA");
            var screw = w.AddBody("cylinder", 0.008, 0.008, 0.2, new WorldPose { X = 0.2, Z = 0.15 }, "steel");
            var carriage = w.AddBody("box", 0.03, 0.03, 0.02, new WorldPose { X = 0.23, Z = 0.25 }, "PLA");
            carriage.MassKg = 0.5;
            var lead = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = -0.3, Z = 0.2 }, "PLA");
            var follower = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = -0.4, Z = 0.2 }, "PLA");
            var (a, b, s, n) = (On(w, pinion, WorldJointKind.Hinge, 360), On(w, wheel, WorldJointKind.Hinge), On(w, screw, WorldJointKind.Hinge, 360), On(w, carriage, WorldJointKind.Slider));
            var master = On(w, lead, WorldJointKind.Hinge, 90);
            var follows = On(w, follower, WorldJointKind.Hinge);
            (follows.MimicOf, follows.MimicFactor, follows.Drive, follows.DriveForce) = (master.Id, 0.5, WorldJoint.DrivePosition, 2);
            w.Couplings = new List<WorldCoupling>
            {
                new WorldCoupling { Id = "gears", Kind = WorldCoupling.Gear, JointA = a.Id, JointB = b.Id, SizeA = 20, SizeB = 40 },
                new WorldCoupling { Id = "thread", Kind = WorldCoupling.Screw, JointA = s.Id, JointB = n.Id, SizeA = 8, SizeB = 8 }
            };
            var p = Physics(w);
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);

            var nut = Edge(p, screw, carriage, InteractionKind.Coupling);
            double theory = 0.5 * G * 0.008 / (2 * Math.PI);
            _out.WriteLine($"the carriage's weight on the screw {theory * 1e3:F3} mN·m");
            Assert.Equal(("thread", "N·m", "bodies"), (nut.Id, nut.Unit, nut.Operator.Id));
            Assert.InRange(nut.Measure, 0.98 * theory, 1.02 * theory);
            Assert.Equal("gears", Edge(p, pinion, wheel, InteractionKind.Coupling).Id);
            Assert.Equal("joint-drives", Edge(p, lead, follower, InteractionKind.Coupling).Operator.Id);
            Assert.InRange(p.Scene.Joints.Single(j => j.Id == follows.Id).Angle / p.Scene.Joints.Single(j => j.Id == master.Id).Angle, 0.49, 0.51);
        }

        /// <summary>Two weights over a wheel on a bearing: the rope joins each with the wheel, its measure that side's pull, T = m(g ± a) with Atwood's a = Δm·g/(Σm + I/r²).</summary>
        [Fact]
        public void ARopeJoinsEachWeightWithTheWheelItRunsOver()
        {
            const double box = 0.04, r = 0.05;
            var w = new WorldDocument();
            var pulley = w.AddBody("cylinder", 2 * r, 2 * r, 0.02, new WorldPose { Z = 1, Roll = 90 }, "steel");
            pulley.MassKg = 1;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = pulley.Id, Kind = WorldJointKind.Hinge, AxisY = 1, AxisZ = 0 });
            var light = w.AddBody("box", box, box, box, new WorldPose { X = -r, Z = 0.4 }, "steel");
            light.MassKg = 1;
            var heavy = w.AddBody("box", box, box, box, new WorldPose { X = r, Z = 0.4 }, "steel");
            heavy.MassKg = 1.5;
            w.Ropes = new List<WorldRope>
            {
                new WorldRope
                {
                    Id = "R1", A = new WorldRopeEnd { ObjectId = light.Id, Z = box }, B = new WorldRopeEnd { ObjectId = heavy.Id, Z = box }, Modulus = 2e11,
                    Wraps = { new WorldRopeWrap { ObjectId = pulley.Id, Z = 0.01 } }
                }
            };
            var p = Physics(w);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double a = 0.5 * G / (2.5 + 0.5), up = 1 * (G + a), down = 1.5 * (G - a);
            _out.WriteLine($"Atwood: {up:F3} N and {down:F3} N");
            Assert.InRange(Edge(p, light, pulley, InteractionKind.Rope).Measure, 0.97 * up, 1.03 * up);
            Assert.InRange(Edge(p, heavy, pulley, InteractionKind.Rope).Measure, 0.97 * down, 1.03 * down);
        }

        /// <summary>
        /// A plate at 100 °C 10 mm under one at 20 °C, joined by nothing: the edge's W/K times their difference is the heat the network sends between them, and at
        /// least what two grey faces exchange, σ·(T₁⁴ − T₂⁴)·A·F/(1 + F·(1/ε₁ + 1/ε₂ − 2)).
        /// </summary>
        [Fact]
        public void AHotPlateShinesOnTheOneOverIt()
        {
            const double s = 0.1, t = 0.003, gap = 0.01;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var hot = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 }, "PLA");
            var cold = w.AddBody("box", s, s, t, new WorldPose { Z = 0.5 + t + gap }, "PLA");
            hot.IsStatic = cold.IsStatic = true;
            hot.Parameters["temperature"] = "100";
            var p = Physics(w);
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var e = Edge(p, hot, cold, InteractionKind.Radiation);
            double sent = p.RadiationBetween(hot.Id, cold.Id), by = e.Measure * (p.TemperatureOf(hot.Id) - p.TemperatureOf(cold.Id));
            double f = WorldPhysics.ParallelViewFactor(s, s, gap), eps = p.MaterialOf(hot.Id)!.Emissivity, th = p.TemperatureOf(hot.Id) + 273.15, tc = p.TemperatureOf(cold.Id) + 273.15;
            double grey = 5.670374e-8 * (Math.Pow(th, 4) - Math.Pow(tc, 4)) * s * s * f / (1 + f * (2 / eps - 2));
            _out.WriteLine($"{sent:F3} W between them, by the edge {by:F3} W; two grey faces {grey:F3} W");
            Assert.Equal(("W/K", "thermal"), (e.Unit, e.Operator.Id));
            Assert.InRange(by, 0.95 * sent, 1.05 * sent);
            Assert.InRange(sent, 0.97 * grey, 1.35 * grey);   // the edges' faces add theirs
        }

        /// <summary>A propeller on its motor blowing down on a resistor in the air: an edge between the two, its speed what the resistor is cooled by, 2·v_i of the disc far down its wake.</summary>
        [Fact]
        public void APropellersSlipstreamJoinsItToWhatItBlowsOn()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var res = w.AddComponent(lib, "res-10R-2W", new WorldPose { Y = 0.02, Z = 0.045 });
            res.IsStatic = true;
            var aside = w.AddComponent(lib, "res-10R-2W", new WorldPose { Y = 0.2, Z = 0.045 });
            aside.IsStatic = true;
            var stand = w.AddBody("box", 0.012, 0.012, 0.05, new WorldPose(), "wood");
            stand.IsStatic = true;
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { Z = 0.05 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            var g = new ApproximateGeometry(w, lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            var pack = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = -0.3 });
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);
            var geo = new ApproximateGeometry(w, lib);
            var wc = WorldCompiler.Compile(w, lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            for (int i = 0; i < 1000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var e = Edge(p, prop, res, InteractionKind.Air);
            double most = 2 * Math.Sqrt(p.PropReadout(prop.Id)!.Value.Thrust / (2 * p.Scene.AirDensity * Math.PI * 0.0275 * 0.0275));
            _out.WriteLine($"over the resistor {p.AirSpeedOver(res.Id):F3} m/s, far down the wake {most:F3}");
            Assert.Equal(("m/s", "thermal"), (e.Unit, e.Operator.Id));
            Assert.InRange(e.Measure, 0.99 * p.AirSpeedOver(res.Id), 1.01 * p.AirSpeedOver(res.Id));
            Assert.InRange(e.Measure, 0.5 * most, most);
            Assert.DoesNotContain(p.Graph().Edges, x => x.Kind == InteractionKind.Air && (x.A == aside.Id || x.B == aside.Id));   // beside it, out of its air
        }

        /// <summary>
        /// Water at 95 °C and a 900 °C steel cube in it, in a glass under a 5 kg lid: the edge between the gas's vessel and the lid is (p − p₀)·A over the mouth, the
        /// hot cube has a heat edge with the water, and the lid sits on the rim with its weight less the gas's push.
        /// </summary>
        [Fact]
        public void APotsGasPushesItsLidByItsPressureOverTheMouth()
        {
            const double ro = 0.035, ri = ro - 0.0025 - 0.0005, height = 0.10;
            var w = new WorldDocument();
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"], glass.Parameters["temperature"]) = ("0.0025", "0.006", "95");
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.03, new WorldPose { Z = 0.0065 }, "PLA");
            (water.Parameters["liquid"], water.Parameters["temperature"]) = ("water", "95");
            var cube = w.AddBody("box", 0.015, 0.015, 0.015, new WorldPose { Z = 0.0065 }, "steel");
            cube.Parameters["temperature"] = "900";
            var lid = w.AddBody("box", 0.12, 0.12, 0.002, new WorldPose { Z = height }, "steel");
            lid.MassKg = 5;
            lid.Parameters["temperature"] = "95";
            var p = Physics(w);
            for (int i = 0; i < 980; i++) p.Advance(1e-3, null);   // (not as a thermal step ends: its steam pushes from the next step on)
            var gas = Edge(p, glass, lid, InteractionKind.Gas);
            var hs = p.HeadspaceOf(p.Liquids.Single())!;
            double mouth = Math.PI * (ro - 0.0025) * (ro - 0.0025), theory = (hs.Pressure - 101325) * mouth, seat = Edge(p, glass, lid, InteractionKind.Contact).Measure;
            _out.WriteLine($"{hs.Pressure - 101325:F0} Pa over the room's on {mouth * 1e4:F2} cm²: {theory:F2} N; the rim carries {seat:F2} N of the lid's {5 * G:F2} N");
            Assert.Equal(("N", "lids"), (gas.Unit, gas.Operator.Id));
            Assert.InRange(gas.Measure, 0.97 * theory, 1.03 * theory);
            Assert.InRange(seat + gas.Measure, 0.99 * 5 * G, 1.01 * 5 * G);
            Assert.True(Edge(p, cube, water, InteractionKind.Heat).Measure > 0);
        }
    }
}
