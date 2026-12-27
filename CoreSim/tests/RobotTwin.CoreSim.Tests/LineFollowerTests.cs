using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cizgi-ornek] The ready line follower with its own program: it took the first bend at 0.8 m/s, slid off the mat 2.3 s after its start and drove away for
    /// good. It holds the matte tape, may lose the faded and the glossy one (that is what the world shows), and then looks for it near the track.
    /// </summary>
    public class LineFollowerTests
    {
        private readonly ITestOutputHelper _out;

        public LineFollowerTests(ITestOutputHelper output) => _out = output;

        /// <summary>How far a place is from the oval's centre line (m).</summary>
        private static double Off(double x, double y)
        {
            const double half = 0.6, radius = 0.45;
            return Math.Abs(x) <= half ? Math.Abs(Math.Abs(y) - radius) : Math.Abs(Math.Sqrt((Math.Abs(x) - half) * (Math.Abs(x) - half) + y * y) - radius);
        }

        [Fact]
        public void TheReadyLineFollowerHoldsTheMatteTapeAndStaysByTheTrack()
        {
            var w = WorldCatalog.Build("line-follower", PartLibrary.Default)!;
            string bar = w.Objects.First(o => o.Name.StartsWith("Çizgi sensörü", StringComparison.Ordinal)).Id;
            var options = new RunnerOptions { Seed = 1 };
            options.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var r = new WorldRunner(w, options);
            Assert.True(Assert.Single(r.Boards).Running, "its program did not load");
            double matte = 0, most = 0;
            bool faded = false;
            for (int i = 0; i < 800; i++)
            {
                r.Step(0.05);
                var p = r.Physics!.PoseOf(bar)!.Value.Position;
                double off = Off(p.X, p.Y);
                faded |= p.X < 0.62 && p.Y > 0.3;   // the bend behind it, the faded stretch before it
                if (!faded) matte = Math.Max(matte, off);
                most = Math.Max(most, off);
            }

            _out.WriteLine($"mat bantta en çok {matte * 1000:0} mm, 40 s içinde en çok {most * 1000:0} mm");
            Assert.True(faded, "it never came round the first bend");
            Assert.InRange(matte, 0, 0.025);
            Assert.InRange(most, 0, 0.9);
        }

        /// <summary>[es-eksen] The two driven wheels of every ready car stand on one line across it: a wheel ahead of the other is dragged sideways in every turn.</summary>
        [Fact]
        public void TheDrivenWheelsOfAReadyCarStandInLine()
        {
            int cars = 0;
            foreach (string name in WorldCatalog.Names)
            {
                var w = WorldCatalog.Build(name, PartLibrary.Default)!;
                var wheels = w.Objects.Where(o => o.Shape == "wheel" && w.Joints.Any(j => j.ObjectA == o.Id && j.PortB == "shaft")).ToList();
                if (wheels.Count < 2) continue;
                cars++;
                foreach (var wheel in wheels)
                {
                    double apart = wheels.Where(o => o != wheel && Math.Abs(o.Pose.Y - wheel.Pose.Y) > 0.03).Min(o => Math.Abs(o.Pose.X - wheel.Pose.X));
                    _out.WriteLine($"{name}: {wheel.Id} is {apart * 1000:0.0} mm out of line");
                    Assert.True(apart < 1e-6, $"{name}: {wheel.Id} is {apart * 1000:0.0} mm out of line with the nearest wheel across");
                }
            }

            Assert.True(cars >= 3, $"{cars} cars with driven wheels");
        }

        /// <summary>[es-eksen] One wheel forwards and one back at the same speed turn a ready car on the spot; with one of them 45 mm ahead it turned at 1.6 rad/s of the 2 asked for.</summary>
        [Theory]
        [InlineData("line-follower")]
        [InlineData("car")]
        [InlineData("ps5-car")]
        [InlineData("sensor-rover")]
        public void ItTurnsOnTheSpot(string name)
        {
            var w = WorldCatalog.Build(name, PartLibrary.Default)!;
            var wheels = w.Objects.Where(o => o.Shape == "wheel" && w.Joints.Any(j => j.ObjectA == o.Id && j.PortB == "shaft")).ToList();
            string motor = w.Joints.First(j => j.ObjectA == wheels[0].Id && j.PortB == "shaft").ObjectB;
            string body = w.Joints.First(j => j.ObjectA == motor).ObjectB;
            foreach (var o in w.Objects) o.Parameters.Remove("firmware");
            var g = new ApproximateGeometry(w, PartLibrary.Default).GeometryOf;
            var car = WorldVehicle.Build(w, g, body)!;
            var p = WorldPhysics.Build(w, g, null);
            var axle = new Vec3((wheels[0].Pose.X + wheels[1].Pose.X) / 2, (wheels[0].Pose.Y + wheels[1].Pose.Y) / 2, 0);
            var start = p.PoseOf(body)!.Value;
            var inBody = start.Orientation.Conjugate.Rotate(axle - start.Position);
            var rates = car.ShaftRates(new PlanarTwist(0, 0, 2.0));
            p.DriveOverride = (id, j) =>
            {
                int i = car.Wheels.ToList().FindIndex(x => x.MotorId == id);
                if (i < 0) return false;
                (j.Drive, j.TargetSpeed, j.Damping, j.MaxTorque) = (JointDrive.Velocity, rates[i], 0, 0.3);
                return true;
            };
            while (p.Scene.Time < 0.5) p.Advance(p.Step, null);
            double from = p.Scene.Time, yaw = 0, away = 0, last = Yaw();
            Vec3 middle = Middle();
            while (p.Scene.Time < from + 1)
            {
                p.Advance(p.Step, null);
                double now = Yaw();
                yaw += Math.IEEERemainder(now - last, 2 * Math.PI);
                last = now;
                away = Math.Max(away, (Middle() - middle).Length);
            }

            yaw /= p.Scene.Time - from;
            _out.WriteLine($"{name}: turns at {yaw:0.000} rad/s, asked for 2; the middle of its axle went {away * 1000:0.00} mm");
            Assert.InRange(yaw, 1.9, 2.1);
            Assert.InRange(away, 0, 0.005);

            double Yaw()
            {
                var ahead = p.PoseOf(body)!.Value.Orientation.Rotate(new Vec3(1, 0, 0));
                return Math.Atan2(ahead.Y, ahead.X);
            }

            Vec3 Middle()
            {
                var at = p.PoseOf(body)!.Value;
                return at.Position + at.Orientation.Rotate(inBody);
            }
        }
    }
}
