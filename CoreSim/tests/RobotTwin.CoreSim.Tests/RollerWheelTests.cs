using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [rulo-cekisi] A wheel with free rollers holds the floor along the roller that touches it, by its contact's own friction: a braked car stands on
    /// a slope, one that goes does not slip along its rollers, and one that slides slows along them by its rubber's friction and across them by their own drag.
    /// </summary>
    public class RollerWheelTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public RollerWheelTests(ITestOutputHelper output) => _out = output;

        /// <summary>A chassis of 160 × 100 mm on four TT motors with mecanum wheels. Seen from above their rollers make an X, those on the floor a diamond: each pushes past the middle
        /// by half its length and width together, and turns it.</summary>
        private static (WorldDocument World, WorldObject Chassis) Car()
        {
            var w = new WorldDocument { Title = "Mecanum" };
            const double r = 0.0325, shaftZ = 0.0112, shaftTip = 0.0184, shaftX = -0.0227, motorZ = r - shaftZ;
            var chassis = w.AddBody("plate", 0.16, 0.10, 0.003, new WorldPose { Z = motorZ + 0.0248 }, "PLA");
            chassis.MassKg = 0.35;
            foreach (var (x, left, hand) in new[] { (0.055, true, "b"), (0.055, false, "a"), (-0.055, true, "a"), (-0.055, false, "b") })
            {
                double y = left ? 0.03 : -0.03;
                var motor = w.AddComponent(Lib, "motor-tt", left ? new WorldPose { X = x - shaftX, Y = y, Z = motorZ } : new WorldPose { X = x + shaftX, Y = y, Z = motorZ, Yaw = 180 });
                var wheel = ReadyParts.Add(w, "mecanum-65-" + hand, new WorldPose { X = x, Y = left ? y + shaftTip + 0.02 : y - shaftTip - 0.02, Z = 0 });
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = motor.Id, ObjectB = chassis.Id });
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wheel.Id, ObjectB = motor.Id, PortB = "shaft" });
            }

            return (w, chassis);
        }

        private static (WorldPhysics Physics, WorldVehicle Car) Drive(PlanarTwist twist, double torque = 0.6)
        {
            var (w, chassis) = Car();
            var g = new Automation.ApproximateGeometry(w, Lib).GeometryOf;
            var v = WorldVehicle.Build(w, g, chassis.Id)!;
            var p = WorldPhysics.Build(w, g, null);
            var rates = v.ShaftRates(twist);
            p.DriveOverride = (id, j) =>
            {
                int i = v.Wheels.ToList().FindIndex(x => x.MotorId == id);
                if (i < 0) return false;
                j.Drive = JointDrive.Velocity;
                j.TargetSpeed = rates[i];
                j.Damping = 0;
                j.MaxTorque = torque;
                return true;
            };
            return (p, v);
        }

        /// <summary>It went down ten degrees at 3 mm/s.</summary>
        [Theory]
        [InlineData(2, 0)]
        [InlineData(5, 0)]
        [InlineData(10, 0)]
        [InlineData(20, 0)]
        [InlineData(10, 90)]
        [InlineData(10, 30)]
        public void ABrakedMecanumCarStandsOnASlope(double slope, double way)
        {
            var (p, v) = Drive(new PlanarTwist(0, 0, 0));
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double a = slope * Math.PI / 180, to = way * Math.PI / 180;
            p.Scene.Gravity = new Vec3(Math.Sin(a) * Math.Cos(to), Math.Sin(a) * Math.Sin(to), -Math.Cos(a)) * 9.80665;
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            var from = v.PlanarPose(p)!.Value;
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            var at = v.PlanarPose(p)!.Value;
            double went = Math.Sqrt((at.X - from.X) * (at.X - from.X) + (at.Y - from.Y) * (at.Y - from.Y));
            _out.WriteLine($"{slope} degrees, {way} from ahead: {went * 1e6:F2} µm and {(at.Heading - from.Heading) * 180 / Math.PI:E1} degrees in 2 s");
            Assert.InRange(went, 0, 2e-5);
            Assert.InRange(Math.Abs(at.Heading - from.Heading), 0, 1e-4);
        }

        /// <summary>Whichever way it goes, its way is the one its wheels turn it by: it was 1.3 mm off after 0.7 m, by the slip its rollers' push needed.</summary>
        [Theory]
        [InlineData(0, 0.4, 0)]
        [InlineData(0.4, 0, 0)]
        [InlineData(0.2, 0.3, 0)]
        [InlineData(0.1, -0.2, 1.5)]
        [InlineData(0, 0, 3)]
        public void AMecanumCarGoesAsItsWheelsTurn(double ahead, double left, double turn)
        {
            var (p, v) = Drive(new PlanarTwist(ahead, left, turn));
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            var from = v.PlanarPose(p)!.Value;
            double x = from.X, y = from.Y, heading = from.Heading;
            var was = v.ShaftAngles(p);
            for (int i = 0; i < 2000; i++)
            {
                p.Advance(1e-3, null);
                var now = v.ShaftAngles(p);
                var by = v.Twist(now.Select((q, k) => q - was[k]).ToArray());   // (over the step)
                was = now;
                double mid = heading + by.W / 2;
                x += by.Vx * Math.Cos(mid) - by.Vy * Math.Sin(mid);
                y += by.Vx * Math.Sin(mid) + by.Vy * Math.Cos(mid);
                heading += by.W;
            }

            var at = v.PlanarPose(p)!.Value;
            double way = 2 * Math.Sqrt(ahead * ahead + left * left), off = Math.Sqrt((at.X - x) * (at.X - x) + (at.Y - y) * (at.Y - y));
            double turned = Math.IEEERemainder(at.Heading - heading, 2 * Math.PI);
            _out.WriteLine($"({ahead}, {left}) m/s, {turn} rad/s: {off * 1e3:F3} mm and {turned * 180 / Math.PI:F4} degrees off its wheels' reckoning after {way * 1e3:F0} mm");
            Assert.InRange(off, 0, 5e-5 + 0.001 * way);
            Assert.InRange(Math.Abs(turned), 0, 1e-3);
        }

        /// <summary>
        /// A sled on four wheels that do not turn, their rollers all one way, thrown over the floor at an angle to them. Along the rollers it slides on
        /// their rubber and slows by μg till it stops; across them they roll, and it slows by no more than their own drag, whatever it does along them.
        /// What it loses is heat.
        /// </summary>
        [Theory]
        [InlineData(45, 0.045, 20)]
        [InlineData(45, 0.045, 80)]
        [InlineData(90, 0.045, 45)]
        [InlineData(135, 0.2, 60)]
        [InlineData(45, 0.2, 135)]
        public void ASledOnRollersSlidesAlongThemAndRollsAcross(double lean, double drag, double angle)
        {
            const double r = 0.03, mu = 0.5, g = 9.80665, speed = 1.0, time = 0.15;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var floor = s.AddBody(SceneBody.Box("floor", new Vec3(8, 8, 0.1), 10, new Vec3(0, 0, -0.05), "wood"));
            floor.IsStatic = true;
            s.SetPair("rubber", "wood", new ContactProperties(mu, mu, 0, 0.01, 1e7));
            var body = s.AddBody(SceneBody.Box("body", new Vec3(0.3, 0.3, 0.01), 1, new Vec3(0, 0, r), "steel"));
            foreach (var (x, y) in new[] { (0.12, 0.12), (-0.12, 0.12), (0.12, -0.12), (-0.12, -0.12) })
            {
                var wheel = SceneBody.Cylinder($"wheel {x} {y}", r, 0.02, 0.01, new Vec3(x, y, r), "rubber");
                wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                wheel.Rollers = new RimRollers(lean * Math.PI / 180, drag);
                s.AddBody(wheel);
                s.NoCollide.Add((wheel, body));
                s.AddJoint(JointKind.Fixed, body, wheel, new Vec3(x, y, r), Vec3.UnitZ, $"mount {x} {y}");
            }

            for (int i = 0; i < 50; i++) s.Step(1e-3);
            // along the rollers: from the axle's own way (its z), leaned towards the way it rolls
            var axle = s.Bodies.First(b => b.Rollers != null).Orientation.Rotate(Vec3.UnitZ);
            var roll = axle.Cross(Vec3.UnitZ);
            var along = roll * Math.Sin(lean * Math.PI / 180) + Vec3.UnitZ.Cross(roll) * Math.Cos(lean * Math.PI / 180);
            var across = Vec3.UnitZ.Cross(along);
            var v = (along * Math.Cos(angle * Math.PI / 180) + across * Math.Sin(angle * Math.PI / 180)) * speed;
            foreach (var b in s.Bodies.Where(b => !b.IsStatic)) b.Velocity = v;
            double mass = s.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass), heat = s.ContactHeatTotal;
            s.ContactHeatShare = (_, _) => 0.5;
            var from = body.Position;
            for (int i = 0; i < time / 1e-3; i++) s.Step(1e-3);

            var (pu, u) = Slid(v.Dot(along), mu * g);
            var (pw, w) = Slid(v.Dot(across), drag * g);

            // how far something slowed by so much gets, and its speed then
            static (double, double) Slid(double from, double slows)
            {
                double till = Math.Min(time, Math.Abs(from) / slows), by = Math.Sign(from) * slows;
                return (from * till - by * till * till / 2, from - by * till);
            }

            var went = body.Position - from;
            double gu = went.Dot(along), gw = went.Dot(across), vu = body.Velocity.Dot(along), vw = body.Velocity.Dot(across);
            double lost = 0.5 * mass * (speed * speed - vu * vu - vw * vw), warmed = s.ContactHeatTotal - heat;
            _out.WriteLine($"lean {lean}, drag {drag}, thrown at {angle}: went ({gu * 1e3:F2}, {gw * 1e3:F2}) mm, due ({pu * 1e3:F2}, {pw * 1e3:F2}); at ({vu:F4}, {vw:F4}) m/s, due ({u:F4}, {w:F4}); lost {lost * 1e3:F2} mJ, warmed {warmed * 1e3:F2}");
            Assert.InRange(gu, pu - 0.0015, pu + 0.0015);
            Assert.InRange(gw, pw - 0.0015, pw + 0.0015);
            Assert.InRange(vu, u - 0.01, u + 0.01);
            Assert.InRange(vw, w - 0.01, w + 0.01);
            Assert.InRange(warmed, 0.98 * lost, 1.02 * lost);
        }
    }
}
