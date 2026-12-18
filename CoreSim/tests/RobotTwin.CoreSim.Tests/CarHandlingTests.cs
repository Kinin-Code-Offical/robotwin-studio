using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [arac-yol-tutus] What a small car's handling rests on, each against its closed form, on a car built as a user builds
    /// one (a body, hubs, wheels, joints): sprung hubs carry the body at the sag and the bounce its springs give; tyres
    /// that slide grip alike whichever way they slide (the friction circle, so a locked wheel has no grip left to hold its
    /// line); and with the rear wheels locked on the way into a bend the tail steps out, where rolling it follows the bend.
    /// </summary>
    public class CarHandlingTests
    {
        private readonly ITestOutputHelper _out;

        public CarHandlingTests(ITestOutputHelper output) => _out = output;

        private const double Wheelbase = 0.13, Track = 0.09, WheelD = 0.032, WheelW = 0.012, BodyKg = 0.40, HubKg = 0.002, WheelKg = 0.006;

        private sealed class Car
        {
            public WorldDocument World = null!;
            public WorldObject Body = null!;
            public List<WorldObject> Wheels = new List<WorldObject>();
            public List<WorldJoint> Struts = new List<WorldJoint>();
            public List<WorldJoint> Axles = new List<WorldJoint>();
        }

        /// <summary>
        /// A body on four wheels. <paramref name="spring"/> &gt; 0: each wheel's hub slides up and down on the body on a spring
        /// (N/m). <paramref name="locked"/>: which wheels are fixed to their hubs (0, 1 front; 2, 3 rear). <paramref name="steerDeg"/>:
        /// the front wheels built turned that far to the left.
        /// </summary>
        private static Car Build(double spring, Func<int, bool> locked, double steerDeg = 0)
        {
            var w = new WorldDocument { Title = "car" };
            w.Environment = new WorldSpec { Width = 6, Depth = 6, Walls = false, Friction = 0.9, Track = "none" };
            var car = new Car { World = w };
            double axleZ = WheelD / 2;
            car.Body = w.AddBody("box", 0.16, 0.06, 0.02, new WorldPose { Z = axleZ + 0.004 }, "PLA");
            car.Body.Name = "body";
            car.Body.MassKg = BodyKg;
            for (int i = 0; i < 4; i++)
            {
                double x = (i < 2 ? 1 : -1) * Wheelbase / 2, y = (i % 2 == 0 ? 1 : -1) * Track / 2;
                var hub = w.AddBody("box", 0.008, 0.008, 0.008, new WorldPose { X = x, Y = y - Math.Sign(y) * 0.012, Z = axleZ - 0.004 }, "PLA");
                hub.Name = "hub" + i;
                hub.MassKg = HubKg;
                var wheel = w.AddBody("wheel", WheelD, WheelW, WheelW, new WorldPose { X = x, Y = y, Z = 0, Yaw = i < 2 ? steerDeg : 0 }, "KAUÇUK");
                wheel.Name = "wheel" + i;
                wheel.MassKg = WheelKg;
                car.Wheels.Add(wheel);
                var strut = new WorldJoint { Id = w.NextId("J"), Name = "strut" + i, ObjectA = hub.Id, ObjectB = car.Body.Id };
                if (spring > 0)
                {
                    strut.Kind = WorldJointKind.Slider;
                    strut.AnchorX = hub.Pose.X;
                    strut.AnchorY = hub.Pose.Y;
                    strut.AnchorZ = axleZ;
                    strut.AxisZ = 1;
                    strut.SpringStiffness = spring;
                }

                w.Joints.Add(strut);
                car.Struts.Add(strut);
                var axle = new WorldJoint { Id = w.NextId("J"), Name = "axle" + i, ObjectA = wheel.Id, ObjectB = hub.Id };
                if (!locked(i))
                {
                    double yaw = (i < 2 ? steerDeg : 0) * Math.PI / 180;
                    axle.Kind = WorldJointKind.Hinge;
                    axle.AnchorX = x;
                    axle.AnchorY = y;
                    axle.AnchorZ = axleZ;
                    axle.AxisX = -Math.Sin(yaw);
                    axle.AxisY = Math.Cos(yaw);
                    axle.AxisZ = 0;   // (a joint's axis starts as z)
                }

                w.Joints.Add(axle);
                car.Axles.Add(axle);
            }

            return car;
        }

        [Fact]
        public void ASprungCarSagsAndBouncesAsItsSpringsSay()
        {
            const double k = 200;   // N/m a corner
            var car = Build(k, _ => true);
            using var runner = new WorldRunner(WorldDocument.FromJson(car.World.ToJson()), new RunnerOptions { Firmware = false });
            var body = runner.Physics!.BodiesOf(car.Body.Id)[0];
            double z0 = body.Position.Z;
            var z = new List<double>();
            for (int i = 0; i < 1500; i++)
            {
                runner.Step(1e-3);
                z.Add(body.Position.Z - z0);
            }

            double sag = -BodyKg * 9.81 / (4 * k), period = 2 * Math.PI * Math.Sqrt(BodyKg / (4 * k));
            double mean = (z.Max() + z.Min()) / 2;
            var ups = Enumerable.Range(1, z.Count - 1).Where(i => z[i - 1] < mean && z[i] >= mean).ToList();
            double measured = (ups[^1] - ups[0]) * 1e-3 / (ups.Count - 1);
            _out.WriteLine($"the body rides {mean * 1000:F3} mm down (m·g/4k = {sag * 1000:F3} mm), between {z.Min() * 1000:F2} and {z.Max() * 1000:F2} mm; it bounces every {measured * 1000:F1} ms (2π√(m/4k) = {period * 1000:F1} ms), {ups.Count} times in 1.5 s");
            Assert.InRange(mean, sag * 1.03, sag * 0.97);
            Assert.InRange(measured, period * 0.97, period * 1.03);
            Assert.InRange(z.Min(), 2 * sag * 1.06, 2 * sag * 0.9);   // let go at its springs' rest length: down to twice the sag
        }

        /// <summary>How far the car slides to rest on locked wheels, launched at <paramref name="speed"/> m/s, <paramref name="angleDeg"/> off straight ahead.</summary>
        private static double Slide(double speed, double angleDeg)
        {
            var car = Build(0, _ => true);
            using var runner = new WorldRunner(WorldDocument.FromJson(car.World.ToJson()), new RunnerOptions { Firmware = false });
            var scene = runner.Physics!.Scene;
            var body = runner.Physics.BodiesOf(car.Body.Id)[0];
            for (int i = 0; i < 300; i++) runner.Step(1e-3);   // standing on its wheels
            double a = angleDeg * Math.PI / 180;
            var v = new Vec3(speed * Math.Cos(a), speed * Math.Sin(a), 0);
            foreach (var b in scene.Bodies.Where(b => !b.IsStatic)) b.Velocity = v;
            var from = body.Position;
            for (int i = 0; i < 2000 && (i < 50 || body.Velocity.Length > 1e-3); i++) runner.Step(1e-3);
            var moved = body.Position - from;
            return Math.Sqrt(moved.X * moved.X + moved.Y * moved.Y);
        }

        /// <summary>
        /// The car sent into a left bend at <paramref name="speed"/> with its front wheels turned <paramref name="steerDeg"/>: how far
        /// its heading turned and how far its nose points inside the way it is going (its sideslip), after <paramref name="seconds"/>.
        /// </summary>
        /// <summary>
        /// The car sent off at <paramref name="speed"/>, going <paramref name="slipDeg"/> to the left of where it points, its front
        /// wheels turned <paramref name="steerDeg"/>: each 25 ms its heading (°), the way it goes (°), its yaw rate (rad/s) and speed.
        /// </summary>
        private static List<(double Heading, double Going, double YawRate, double Speed)> Launch(Func<int, bool> locked, double speed, double steerDeg, double slipDeg, double seconds)
        {
            var car = Build(0, locked, steerDeg);
            using var runner = new WorldRunner(WorldDocument.FromJson(car.World.ToJson()), new RunnerOptions { Firmware = false });
            var physics = runner.Physics!;
            var body = physics.BodiesOf(car.Body.Id)[0];
            for (int i = 0; i < 300; i++) runner.Step(1e-3);
            double b = slipDeg * Math.PI / 180;
            var v = new Vec3(speed * Math.Cos(b), speed * Math.Sin(b), 0);
            foreach (var part in physics.Scene.Bodies.Where(x => !x.IsStatic)) part.Velocity = v;
            for (int i = 0; i < 4; i++)
            {
                if (locked(i)) continue;   // a locked wheel does not turn
                double yaw = (i < 2 ? steerDeg : 0) * Math.PI / 180;
                var along = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
                physics.BodiesOf(car.Wheels[i].Id)[0].AngularVelocity = new Vec3(-Math.Sin(yaw), Math.Cos(yaw), 0) * (v.Dot(along) / (WheelD / 2));   // rolling as it goes
            }

            var series = new List<(double, double, double, double)>();
            for (int i = 0; i < (int)Math.Round(seconds * 1000); i++)
            {
                runner.Step(1e-3);
                if (i % 25 != 24) continue;
                var ahead = body.Orientation.Rotate(Vec3.UnitX);
                series.Add((Math.Atan2(ahead.Y, ahead.X) * 180 / Math.PI, Math.Atan2(body.Velocity.Y, body.Velocity.X) * 180 / Math.PI, body.AngularVelocity.Z, body.Velocity.Length));
            }

            return series;
        }

        [Fact]
        public void RollingTheCarFollowsTheBendItsFrontWheelsPointRound()
        {
            const double v = 1.2, steer = 12;
            var run = Launch(_ => false, v, steer, 0, 0.25);
            double bend = Math.Tan(steer * Math.PI / 180) / Wheelbase;   // 1/m: the bend held without slip
            var curvature = run.Skip(2).Select(s => s.YawRate / s.Speed).ToList();
            _out.WriteLine($"front wheels at {steer}°: the car turns {curvature.Average():F2} rad a metre ({curvature.Min():F2} to {curvature.Max():F2}); its wheels' own bend is {bend:F2}; after 0.25 s heading {run[^1].Heading:F1}°, {run[^1].Speed:F2} m/s of {v}");
            Assert.InRange(curvature.Average(), bend * 0.85, bend * 1.02);   // a little wide of it: the tyres give
            Assert.True(run[^1].Speed > v * 0.9, "it rolls on");
        }

        /// <summary>
        /// The textbook result on locked axles, and the reason a handbrake swings a car's tail out: a sliding tyre's grip points
        /// against its own motion and has none left to hold its line. Sent off pointing 10° aside of its way, a car with its rear
        /// wheels locked swings further and further aside until it stops, and one with its front wheels locked straightens out
        /// behind them.
        /// </summary>
        [Fact]
        public void LockedRearWheelsSwingTheTailRoundAndLockedFrontOnesHoldItStraight()
        {
            const double v = 2.0, aside = 10;
            static double Slip((double Heading, double Going, double YawRate, double Speed) s)
            {
                double d = s.Heading - s.Going;
                while (d > 180) d -= 360;
                while (d < -180) d += 360;
                return d;
            }

            var rear = Launch(i => i >= 2, v, 0, aside, 0.4);
            var front = Launch(i => i < 2, v, 0, aside, 0.4);
            double rearWorst = rear.Where(s => s.Speed > 0.2).Max(s => Math.Abs(Slip(s)));
            var frontMoving = front.Where(s => s.Speed > 0.2).ToList();
            _out.WriteLine($"sent off at {v} m/s pointing {aside}° aside of its way: rear wheels locked, it points up to {rearWorst:F0}° aside while still moving ({string.Join(", ", rear.Where(s => s.Speed > 0.2).Select(s => Slip(s).ToString("F0")))}); front wheels locked, {Math.Abs(Slip(frontMoving[^1])):F1}° at the end ({string.Join(", ", frontMoving.Select(s => Slip(s).ToString("F0")))})");
            Assert.True(rearWorst > 35, $"the tail swings out, further and further ({rearWorst:F0}° from {aside}°)");
            Assert.True(Math.Abs(Slip(frontMoving[^1])) < 4, "it straightens out behind its locked front wheels");
            Assert.True(frontMoving.Max(s => Math.Abs(Slip(s))) < aside + 3, "and never points further aside than it was sent");
        }

        /// <summary>
        /// Ackermann steering is a linkage, built from the parts it is made of: two knuckles on their kingpins, their arms
        /// pointing back at the rear axle's middle, a tie rod between the arms' ends. Turned by one knuckle, the other follows
        /// as the four-bar's geometry says (to a hundredth of a degree), which is the inner wheel turning further than the
        /// outer one by nearly what the two need to roll round one centre.
        /// </summary>
        [Fact]
        public void AnAckermannLinkageTurnsTheInnerWheelFurtherAsItsGeometrySays()
        {
            const double arm = 0.018, z = 0.05;
            double back = Math.Atan2(Track / 2, Wheelbase);   // the arms' angle in from straight back: at the rear axle's middle
            var w = new WorldDocument { Title = "ackermann" };
            w.Environment = new WorldSpec { Width = 2, Depth = 2, Walls = false, Friction = 0.9, Track = "none" };
            var beam = w.AddBody("box", 0.01, Track, 0.006, new WorldPose { Z = z }, "ALÜMİNYUM");
            beam.IsStatic = true;
            Vec3 Pivot(int side) => new Vec3(0, side * Track / 2, z + 0.008);
            Vec3 ArmEnd(int side) => Pivot(side) + new Vec3(-arm * Math.Cos(back), -side * arm * Math.Sin(back), 0);
            var joints = new Dictionary<string, WorldJoint>();
            WorldObject Bar(string name, Vec3 from, Vec3 to, double height)
            {
                var mid = (from + to) * 0.5;
                var d = to - from;
                var o = w.AddBody("box", d.Length, 0.004, 0.003, new WorldPose { X = mid.X, Y = mid.Y, Z = height, Yaw = Math.Atan2(d.Y, d.X) * 180 / Math.PI }, "ALÜMİNYUM");
                o.Name = name;
                return o;
            }

            void Pin(string name, WorldObject a, WorldObject b, Vec3 at)
            {
                var j = new WorldJoint { Id = w.NextId("J"), Name = name, Kind = WorldJointKind.Hinge, ObjectA = a.Id, ObjectB = b.Id, AnchorX = at.X, AnchorY = at.Y, AnchorZ = at.Z, AxisX = 0, AxisY = 0, AxisZ = 1 };
                w.Joints.Add(j);
                joints[name] = j;
            }

            var left = Bar("left knuckle", Pivot(1), ArmEnd(1), z + 0.008);
            var right = Bar("right knuckle", Pivot(-1), ArmEnd(-1), z + 0.008);
            var rod = Bar("tie rod", ArmEnd(1), ArmEnd(-1), z + 0.013);
            Pin("left kingpin", left, beam, Pivot(1));
            Pin("right kingpin", right, beam, Pivot(-1));
            Pin("left rod end", rod, left, ArmEnd(1));
            Pin("right rod end", rod, right, ArmEnd(-1));

            using var runner = new WorldRunner(WorldDocument.FromJson(w.ToJson()), new RunnerOptions { Firmware = false });
            var scene = runner.Physics!.Scene;
            var kingL = scene.Joints.Single(j => j.Id == joints["left kingpin"].Id);
            var kingR = scene.Joints.Single(j => j.Id == joints["right kingpin"].Id);
            kingL.Drive = JointDrive.Velocity;
            kingL.TargetSpeed = 0.5;   // rad/s to the left: the left wheel is the inner one
            kingL.MaxTorque = 0.5;

            // the four-bar's own answer: the right arm's end where the rod's length and the arm's put it
            double rodLength = (ArmEnd(1) - ArmEnd(-1)).Length, rest = Math.Atan2((ArmEnd(-1) - Pivot(-1)).Y, (ArmEnd(-1) - Pivot(-1)).X);
            double FourBar(double leftAngle)
            {
                var a0 = ArmEnd(1) - Pivot(1);
                var a = Pivot(1) + new Vec3(a0.X * Math.Cos(leftAngle) - a0.Y * Math.Sin(leftAngle), a0.X * Math.Sin(leftAngle) + a0.Y * Math.Cos(leftAngle), 0);
                var c = Pivot(-1);
                double d = Math.Sqrt((a.X - c.X) * (a.X - c.X) + (a.Y - c.Y) * (a.Y - c.Y));
                double along = (d * d - rodLength * rodLength + arm * arm) / (2 * d), off = Math.Sqrt(Math.Max(0, arm * arm - along * along));
                double ux = (a.X - c.X) / d, uy = (a.Y - c.Y) / d;
                // the two crossings of the circles; the one behind the beam is the linkage's
                var p1 = (X: c.X + along * ux - off * uy, Y: c.Y + along * uy + off * ux);
                var p2 = (X: c.X + along * ux + off * uy, Y: c.Y + along * uy - off * ux);
                var p = p1.X < p2.X ? p1 : p2;
                double turned = Math.Atan2(p.Y - c.Y, p.X - c.X) - rest;
                while (turned > Math.PI) turned -= 2 * Math.PI;
                while (turned < -Math.PI) turned += 2 * Math.PI;
                return turned;
            }

            double worstBar = 0, worstIdeal = 0, deg = 180 / Math.PI;
            var rows = new List<string>();
            int next = 5;
            for (int i = 0; i < 1100 && kingL.Angle * deg < 30.5; i++)
            {
                runner.Step(1e-3);
                double inner = kingL.Angle, outer = kingR.Angle;
                if (inner * deg < 2) continue;
                worstBar = Math.Max(worstBar, Math.Abs(outer - FourBar(inner)) * deg);
                double ideal = Math.Atan(1 / (1 / Math.Tan(inner) + Track / Wheelbase));   // cot(outer) − cot(inner) = track / wheelbase
                worstIdeal = Math.Max(worstIdeal, Math.Abs(outer - ideal) * deg);
                if (inner * deg >= next)
                {
                    rows.Add($"{inner * deg:F1}° → {outer * deg:F2}° (four-bar {FourBar(inner) * deg:F2}°, one centre {ideal * deg:F2}°)");
                    next += 5;
                }
            }

            _out.WriteLine("inner wheel → outer wheel: " + string.Join("; ", rows));
            _out.WriteLine($"furthest from the four-bar's geometry {worstBar:F4}°, from rolling round one centre {worstIdeal:F2}° (a trapezoid is near it, not on it)");
            Assert.True(rows.Count >= 5, "it turned to 25° and beyond");
            Assert.True(worstBar < 0.02, $"the linkage is the four-bar it is built as ({worstBar:F4}°)");
            Assert.True(worstIdeal < 2.0, $"and near Ackermann's condition, as far off it as a trapezoid with arms aimed at the rear axle is ({worstIdeal:F2}° at 30°)");
        }

        [Fact]
        public void LockedWheelsGripAlikeWhicheverWayTheySlide()
        {
            const double v = 1.0;
            double ahead = Slide(v, 0), sideways = Slide(v, 90), across = Slide(v, 45);
            double Mu(double d) => v * v / (2 * 9.81 * d);
            _out.WriteLine($"from {v} m/s the car slides {ahead * 1000:F1} mm straight ahead (μ {Mu(ahead):F3}), {sideways * 1000:F1} mm sideways (μ {Mu(sideways):F3}), {across * 1000:F1} mm across at 45° (μ {Mu(across):F3})");
            Assert.InRange(ahead, 0.03, 0.5);
            Assert.InRange(sideways / ahead, 0.95, 1.05);
            Assert.InRange(across / ahead, 0.95, 1.05);   // a friction square would stop it in 71 % of the way at 45°
        }
    }
}
