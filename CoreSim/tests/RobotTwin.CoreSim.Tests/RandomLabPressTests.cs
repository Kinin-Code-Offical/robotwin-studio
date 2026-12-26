using System;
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
    /// [lab-mekanizma] Hydraulic presses of random sizes: a drive pushes the small piston of two that stand on one water, and the big one lifts its
    /// load. Nothing is told of the press: the water is particles between walls. The load goes up by what the small piston sweeps over the
    /// big one's area, the drive pushes with the load's force shared by the areas, and what it works is what is lifted, braked and set moving,
    /// and a little more.
    /// </summary>
    public class RandomLabPressTests
    {
        private const double G = 9.80665;

        private readonly ITestOutputHelper _out;

        public RandomLabPressTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void APressLiftsByWhatItsDrivePushes(int seed)
        {
            const double s = 0.004, thick = 0.01, slot = 5 * s, gap = 0.0005, high = 0.3, pace = 0.03;
            var rng = new Random(seed * 7919 + 17);
            double In(double a, double b) => a + (b - a) * rng.NextDouble();
            double big = Math.Round(In(9, 13)) * s, small = Math.Round(In(5, 7)) * s, wide = Math.Round(In(7, 10)) * s, depth = Math.Round(In(12, 16)) * s;
            double load = In(0.1, 0.4), travel = In(0.02, 0.03), whole = big + thick + small;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            void Wall(double x, double y, double z, double sx, double sy, double sz) => w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "AHŞAP").IsStatic = true;
            Wall(-thick / 2, wide / 2, 0, thick, wide + 2 * thick, high);
            Wall(big + thick / 2, wide / 2, slot, thick, wide, high - slot);
            Wall(whole + thick / 2, wide / 2, 0, thick, wide + 2 * thick, high);
            Wall(whole / 2, -thick / 2, 0, whole, thick, high);
            Wall(whole / 2, wide + thick / 2, 0, whole, thick, high);
            double poured = Math.Round((depth * (big + small) + thick * slot) / big / s) * s;
            WorldObject Piston(double x, double across, double kg)
            {
                var o = w.AddBody("box", across - 2 * gap, wide - 2 * gap, 0.02, new WorldPose { X = x, Y = wide / 2, Z = poured + 0.006 }, "PLA");
                o.MassKg = kg;
                return o;
            }

            // the small one weighs what holds the load where it is: the two stand level
            var made = new[] { Piston(big / 2, big, load), Piston(big + thick + small / 2, small, load * small / big) };
            var pool = w.AddBody("box", big + s * 0.02, wide + s * 0.02, poured, new WorldPose { X = big / 2, Y = wide / 2, Z = 0.0001 }, "PLA");
            pool.Parameters["liquid"] = "water";
            pool.Parameters["liquid.spacing"] = s.ToString(CultureInfo.InvariantCulture);
            pool.MassKg = 998.2 * wide * big * poured;

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var water = p.Liquids.Single().Body;
            water.AirDrag = false;
            var pistons = made.Select(o => p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, o))).ToArray();
            var rails = new SceneJoint[2];
            for (int k = 0; k < 2; k++)
            {
                var b = pistons[k];
                foreach (var o in p.Scene.Bodies.Where(o => o != b)) p.Scene.NoCollide.Add((b, o));
                rails[k] = p.Scene.AddJoint(JointKind.Slider, b, null, b.Position, Vec3.UnitZ, "rail" + k);
                rails[k].SpringDamping = 8 * b.Mass;
                b.LinearDrag = b.AngularDrag = 0;
                b.DragArea = Vec3.Zero;
                b.Position += new Vec3(0, 0, 0.02);
                b.LockPosition = 7;
            }

            for (int i = 0; i < 2000; i++)
            {
                if (i == 700)
                    foreach (var b in pistons)
                    {
                        b.LockPosition = 0;
                        p.Scene.Wake(b);
                    }

                p.Advance(1e-3, null);
            }

            double Height() => Enumerable.Range(0, water.Count).Sum(i => water.Position(i).Z) * water.Mass * G + pistons.Sum(b => b.Mass * G * b.Position.Z);
            double Moving() => water.KineticEnergy() + pistons.Sum(b => b.KineticEnergy);
            double[] at = { pistons[0].Position.Z, pistons[1].Position.Z }, start = (double[])at.Clone();
            double stood = Height(), still = Moving(), worked = 0, braked = 0, pushed = 0, due = 0;
            (rails[1].Drive, rails[1].TargetSpeed, rails[1].Damping, rails[1].MaxTorque) = (JointDrive.Velocity, -pace, 200, 50);
            int steps = (int)(travel / pace / 1e-3), counted = 0;
            for (int i = 0; i < steps; i++)
            {
                p.Advance(1e-3, null);
                double[] went = { pistons[0].Position.Z - at[0], pistons[1].Position.Z - at[1] };
                double brake0 = rails[0].SpringDamping * went[0] / 1e-3, brake1 = rails[1].SpringDamping * -went[1] / 1e-3;
                (at[0], at[1]) = (pistons[0].Position.Z, pistons[1].Position.Z);
                worked += rails[1].DriveTorque * went[1];
                braked += brake0 * went[0] - brake1 * went[1];
                if (i < steps / 3) continue;   // (it has come to its pace)
                double pressure = (pistons[0].Mass * G + brake0) / (big * wide) + 998.2 * G * (at[0] - at[1]);
                pushed -= rails[1].DriveTorque;
                due += pressure * small * wide - pistons[1].Mass * G + brake1;
                counted++;
            }

            double rose = at[0] - start[0], swept = (start[1] - at[1]) * small / big, lifted = Height() - stood, moving = Moving() - still, carried = pistons[0].Mass * G * small / big;
            double over = (pushed - due) / counted / carried, lost = (worked - lifted - braked - moving) / (pistons[0].Mass * G * rose);
            _out.WriteLine($"legs {big * 1000:F0} and {small * 1000:F0} by {wide * 1000:F0} mm under {load * 1000:F0} g: up {rose * 1000:F2} mm for {swept * 1000:F2} swept ({rose / swept - 1:P1}); the drive pushes {pushed / counted:F3} N for {due / counted:F3}, {over:P1} of the load's share more; " +
                $"{worked * 1000:F2} mJ worked = {lifted * 1000:F2} lifted + {braked * 1000:F2} braked + {moving * 1000:F2} moving + {lost:P1} of the load's work lost");
            Assert.InRange(rose / swept, 0.985, 1.015);
            Assert.InRange(over, 0, 0.05);
            Assert.InRange(lost, 0, 0.04);
        }
    }
}
