using System;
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
    /// [d20-16] A propeller turns in whatever it is in: under the water of a tank its disc works on water's density (815
    /// times the air's), so the water's torque loads its motor down to a tenth of its speed in air, the motor draws more
    /// current, and each turn pushes far harder. The disc drives the water as an actuator disc does: what it gives the
    /// water behind it is its own thrust, the water speeds up through it (slower ahead, faster behind), at the order of the
    /// disc's induced speed v_i = √(T/(2ρA)) (less here: the jet meets the motor right behind the disc and the floor under
    /// it). Its hub no longer sweeps the water as a solid plate: a gram-light disc struck by the particles round it every
    /// substep flew apart at hundreds of metres a second.
    /// </summary>
    public class UnderwaterPropellerTests
    {
        private readonly ITestOutputHelper _out;

        public UnderwaterPropellerTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private const double Level = 0.085;

        private (double Rpm, double Thrust, double DensityRatio, bool InLiquid, double Amps, double Vi, double Ahead, double Through, double Behind, double Fastest) Run(bool water)
        {
            var w = new WorldDocument();
            var tank = w.AddBody("box", 0.26, 0.26, 0.12, new WorldPose(), "PLA");
            tank.IsStatic = true;
            tank.Parameters["shell"] = "true";
            tank.Parameters["wall"] = "0.005";
            if (water)
            {
                var liquid = w.AddBody("box", 0.248, 0.248, Level - 0.005, new WorldPose { Z = 0.005 }, "PLA");
                liquid.Parameters["liquid"] = "water";
                liquid.Parameters["liquid.spacing"] = "0.005";
            }

            // the motor on a post in the middle of the tank, its propeller on top pushing the water down, its disc ~45 mm under the surface
            var stand = w.AddBody("box", 0.012, 0.012, 0.012, new WorldPose { Z = 0.005 }, "AHŞAP");
            stand.IsStatic = true;
            var motor = w.AddComponent(Lib, "motor-8520", new WorldPose { Z = 0.017 });
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = motor.Id, ObjectB = stand.Id });
            var g = new ApproximateGeometry(w, Lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            var pack = w.AddComponent(Lib, "bat-1s-lipo-300", new WorldPose { X = 0.3 });
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22);

            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
            var dc = wc.Compiled.DevicesOf(wc.ComponentRef(motor.Id)!).OfType<RobotTwin.CoreSim.Analog.Devices.DcMotor>().Single();
            double fastest = 0, ahead = water ? 0 : double.NaN, through = ahead, behind = ahead;
            var disc = p.Scene.Propellers.Single();
            for (int i = 0; i < 400; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
                if (water) fastest = Math.Max(fastest, p.Liquids.Single().Body.LastMaxSpeed);
                if (water && i >= 240 && i % 20 == 19) Jet();   // its mean over the last 160 ms: at one instant it is 0.08 to 0.12 m/s behind, as the particles go
            }

            var pr = p.PropReadout(prop.Id)!.Value;
            double rho = water ? p.Liquids.Single().Body.RestDensity : p.Scene.AirDensity;
            double area = Math.PI * disc.Diameter * disc.Diameter / 4, vi = Math.Sqrt(Math.Abs(pr.Thrust) / (2 * rho * area));
            void Jet()
            {
                var hub = disc.Body!.ToWorld(disc.Mount);
                var axis = disc.Body.Orientation.Rotate(disc.Axis).Normalized();
                // the water within the disc's radius of its axis, in three slabs: its mean speed along the jet (against the thrust)
                var l = p.Liquids.Single().Body;
                double Slab(double a0, double a1)
                {
                    var s = Enumerable.Range(0, l.Count).Where(i =>
                    {
                        var d = l.Position(i) - hub;
                        double along = d.Dot(axis), r = (d - axis * along).Length;
                        return along >= a0 && along < a1 && r < disc.Diameter / 2;
                    }).ToList();
                    return s.Count > 0 ? -s.Average(i => l.Velocity(i).Dot(axis)) : 0;
                }

                ahead += Slab(0, 0.015) / 8;
                through += Slab(-0.01, 0.01) / 8;
                behind += Slab(-0.025, -0.01) / 8;
            }

            return (pr.Rpm, pr.Thrust, disc.DensityRatio, disc.InLiquid, Math.Abs(dc.Current), vi, ahead, through, behind, fastest);
        }

        /// <summary>
        /// [pervane-adim] A light propeller turned under water comes to the speed at which the water holds its torque, ω = √(τ/(k_Q·ρ/ρ₀)), and
        /// let go it slows as 1/(1/ω₀ + k·t/I), whatever the step (it turned 8 % too fast at 0.5 ms, 17 % at 1 ms).
        /// </summary>
        [Theory]
        [InlineData(0.05e-3)]
        [InlineData(0.2e-3)]
        [InlineData(0.5e-3)]
        [InlineData(1e-3)]
        public void APropellerInWaterTurnsAsFastAsItsTorqueHolds(double step)
        {
            const double torque = 2e-3, inertia = 9.075e-8, kq = 1.2e-10, k = kq * 998.2 / 1.225;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero, MaxSubstep = step, LiquidDensityAt = (_, _) => 998.2 };
            var hub = SceneBody.Cylinder("hub", 0.01, 0.005, 0.00045, Vec3.Zero, "pla");
            hub.Inertia = new Vec3(inertia / 2, inertia / 2, inertia);
            hub.LinearDrag = hub.AngularDrag = 0;
            hub.DragArea = Vec3.Zero;
            hub.LockPosition = 7;
            s.AddBody(hub);
            var prop = new Propeller { Body = hub, Diameter = 0.055, ThrustCoefficient = 1.7e-8, TorqueCoefficient = kq };
            s.Propellers.Add(prop);
            void Run(double seconds, double pushed)
            {
                for (int i = 0, n = (int)Math.Round(seconds / step); i < n; i++)
                {
                    prop.AngularVelocity = hub.AngularVelocity.Z;
                    hub.AddTorque(new Vec3(0, 0, pushed));
                    s.Step(step);
                }
            }

            Run(0.05, torque);
            double steady = hub.AngularVelocity.Z, holds = Math.Sqrt(torque / k);
            Run(0.01, 0);
            double left = hub.AngularVelocity.Z, slowed = 1 / (1 / steady + k * 0.01 / inertia);
            _out.WriteLine($"step {step * 1e3} ms: {steady:F2} rad/s (√(τ/k) {holds:F2}); 10 ms after it is let go {left:F2} rad/s ({slowed:F2})");
            Assert.InRange(steady, 0.998 * holds, 1.002 * holds);
            Assert.InRange(left, 0.93 * slowed, 1.07 * slowed);
        }

        /// <summary>
        /// [d20-16] The "su-alti-robotu" template: its bow thruster takes it round and round in the tank's middle under water, upright
        /// on its keel, its motor loaded down by the water as the propeller's own test says. It touches nothing, so runs nudged by
        /// 10⁻⁷ m stay together (without a keel it rolled over in half a second, and where it went from there was chance).
        /// </summary>
        [Fact]
        public void TheUnderwaterRobotCirclesInItsTank()
        {
            var ends = new List<Vec3>();
            for (int k = 0; k < 2; k++)
            {
                var w = WorldExamples.UnderwaterRov(Lib);
                var hull = w.Objects.Single(o => o.Name == "Gövde");
                hull.Pose.X += k * 1e-7;
                var prop = w.Objects.Single(o => ReadyParts.Of(o)?.Kind == ReadyPartKind.Propeller);
                var tank = w.Objects.Single(o => o.Name == "Tank");
                var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
                var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
                sim.Initialize(InitialState.OperatingPoint);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, wc);
                var body = p.Scene.FindBody(hull.Id)!;
                double highest = double.MinValue, turned = 0, upright = 1, wide = -9;
                double x0 = 9, x1 = -9, y0 = 9, y1 = -9;
                for (int i = 0; i < 8000; i++)
                {
                    sim.Step(1e-3);
                    p.Advance(1e-3, sim);
                    highest = Math.Max(highest, body.Position.Z + hull.SizeZ / 2);
                    upright = Math.Min(upright, body.Orientation.Rotate(new Vec3(0, 0, 1)).Z);
                    wide = Math.Max(wide, Math.Max(Math.Abs(body.Position.X) - tank.SizeX / 2, Math.Abs(body.Position.Y) - tank.SizeY / 2));
                    if (i < 4000) continue;
                    turned += body.AngularVelocity.Z * 1e-3;
                    (x0, x1) = (Math.Min(x0, body.Position.X), Math.Max(x1, body.Position.X));
                    (y0, y1) = (Math.Min(y0, body.Position.Y), Math.Max(y1, body.Position.Y));
                }

                var disc = p.Scene.Propellers.Single();
                var pr = p.PropReadout(prop.Id)!.Value;
                _out.WriteLine($"nudged {k}: circle {(x1 - x0) * 1000:F0} × {(y1 - y0) * 1000:F0} mm about {(x0 + x1) * 500:F0}, {(y0 + y1) * 500:F0}; {turned / 4:F2} rad/s; leans to {Math.Acos(upright) * 180 / Math.PI:F0}°; " +
                               $"hull top at most {highest * 1000:F0} mm (water {WorldExamples.RovWaterLevel * 1000:F0} mm); {pr.Rpm:F0} rpm, thrust {pr.Thrust * 1000:F0} mN, in water {disc.InLiquid}; speed {body.Velocity.Length * 1000:F0} mm/s");
                Assert.True(disc.InLiquid, "its thruster works in the water");
                Assert.True(pr.Rpm < 5000, "the water loads its motor down (26 000 rpm in air)");
                Assert.True(highest < WorldExamples.RovWaterLevel, "it stays under the water");
                Assert.True(upright > 0.8, "its keel keeps it upright");
                Assert.True(wide < -0.1, "it keeps clear of the walls");
                Assert.True(turned > 2 * Math.PI, "it goes round");
                Assert.InRange(x1 - x0, 0.15, 0.30);
                Assert.InRange(y1 - y0, 0.15, 0.30);
                ends.Add(body.Position);
            }

            Assert.True((ends[1] - ends[0]).Length < 1e-3, $"{(ends[1] - ends[0]).Length * 1e6:G3} µm apart");
        }

        [Fact]
        public void UnderWaterThePropellerWorksOnWatersDensityAndDrivesTheWater()
        {
            var wet = Run(true);
            var dry = Run(false);
            _out.WriteLine($"in water: {wet.Rpm:F0} rpm, thrust {wet.Thrust * 1000:F0} mN, density ×{wet.DensityRatio:F0}, {wet.Amps:F2} A; " +
                           $"the water along the jet: ahead {wet.Ahead:F3}, at the disc {wet.Through:F3}, behind {wet.Behind:F3} m/s (v_i {wet.Vi:F3} m/s); fastest particle {wet.Fastest:F2} m/s");
            _out.WriteLine($"in air: {dry.Rpm:F0} rpm, thrust {dry.Thrust * 1000:F0} mN, {dry.Amps:F2} A");
            Assert.True(wet.InLiquid, "the disc is under the water");
            Assert.False(dry.InLiquid);
            Assert.InRange(wet.DensityRatio, 0.99 * 998.2 / 1.225, 1.01 * 998.2 / 1.225);
            Assert.True(dry.Rpm > 5 * wet.Rpm, "the water's torque loads the motor down");
            Assert.True(wet.Amps > dry.Amps, "and it draws more current doing it");
            Assert.True(wet.Thrust > dry.Thrust, "each turn pushes on 815 times the mass");
            Assert.True(0 < wet.Ahead && wet.Ahead < wet.Through && wet.Through < wet.Behind, "the water speeds up through the disc");
            Assert.InRange(wet.Behind, 0.3 * wet.Vi, 2 * wet.Vi);   // the jet at the order of the disc's induced speed
            Assert.True(wet.Fastest < 3, "the water stays a jet, not a spray");
            ValidationRecord.Cells("liq.underwater-prop", ValidationRecord.Text("×{0}; v_i {1} m/s", "×{0}; v_i {1} m/s", ValidationRecord.Num(998.2 / 1.225, "0"), ValidationRecord.Num(wet.Vi, "0.000")),
                ValidationRecord.Text("×{0}; {1} / {2} / {3} m/s; {4} / {5} rpm", "×{0}; {1} / {2} / {3} m/s; {4} / {5} rpm", ValidationRecord.Num(wet.DensityRatio, "0"),
                    ValidationRecord.Num(wet.Ahead, "0.000"), ValidationRecord.Num(wet.Through, "0.000"), ValidationRecord.Num(wet.Behind, "0.000"), ValidationRecord.Num(wet.Rpm, "0"), ValidationRecord.Num(dry.Rpm, "0")),
                ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
        }
    }
}
