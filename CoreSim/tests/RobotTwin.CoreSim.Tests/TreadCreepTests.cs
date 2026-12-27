using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [teker-kivrim] A rolling wheel turns on the spot for the least couple, by Carter's law of rolling with slip across its tread; a standing one only for as much as its whole tread rubs with.
    /// </summary>
    public class TreadCreepTests
    {
        private const double Radius = 0.03, Width = 0.02, Speed = 0.5, Step = 1e-3, Weight = 1;   // m, m, m/s, s, kg
        private readonly ITestOutputHelper _out;

        public TreadCreepTests(ITestOutputHelper output) => _out = output;

        /// <summary>A wheel in a fork that turns about the upright through its middle, on a mast that goes up and down on a light sledge, which goes sideways; what is under it runs at <paramref name="speed"/>.</summary>
        private static (PhysicsScene Scene, SceneBody Fork, SceneBody Wheel) Castor(double speed)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var belt = SceneBody.StaticBox("belt", new Vec3(4, 4, 0.1), new Vec3(0, 0, -0.05), Quat.Identity, "rubber");
            belt.SurfaceVelocity = new Vec3(speed, 0, 0);
            s.AddBody(belt);
            var centre = new Vec3(0, 0, Radius);
            var wheel = s.AddBody(SceneBody.Cylinder("wheel", Radius, Width, 0.05, centre, "rubber"));
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            wheel.AngularVelocity = new Vec3(0, -speed / Radius, 0);
            var fork = s.AddBody(SceneBody.Box("fork", new Vec3(0.02, 0.02, 0.02), 0.05, new Vec3(0, 0, 0.08), "steel"));
            var mast = s.AddBody(SceneBody.Box("mast", new Vec3(0.02, 0.02, 0.02), Weight - 0.1, new Vec3(0, 0, 0.12), "steel"));
            var sledge = s.AddBody(SceneBody.Box("sledge", new Vec3(0.02, 0.02, 0.02), 0.02, new Vec3(0, 0, 0.16), "steel"));
            s.AddJoint(JointKind.Slider, sledge, null, sledge.Position, Vec3.UnitY);
            s.AddJoint(JointKind.Slider, mast, sledge, mast.Position, Vec3.UnitZ);
            s.AddJoint(JointKind.Hinge, fork, mast, fork.Position, Vec3.UnitZ);
            s.AddJoint(JointKind.Hinge, wheel, fork, centre, Vec3.UnitY);
            for (int i = 0; i < 200; i++) s.Step(Step);
            return (s, fork, wheel);
        }

        /// <summary>The couple its whole tread rubs with, and the turning at which its edge comes to slide.</summary>
        private static (double Whole, double Edge) Tread(double speed)
        {
            var p = Materials.Pair(Materials.IndexOf("rubber"), Materials.IndexOf("rubber"));
            double load = Weight * 9.80665, deep = Math.Min(new PhysicsScene().TreadDeflection, load / p.Stiffness);
            return (p.StaticFriction * load * Width / 4, speed * p.StaticFriction * Math.Sqrt(2 * deep / Radius) / (Width / 2));
        }

        /// <summary>What of the whole couple holds a tread back whose edge slips u times what it comes to slide at.</summary>
        private static double Share(double u) => u < 1 ? 4 * u / 3 - u * u / 2 : 1 - 1 / (6 * u * u);

        [Theory]
        [InlineData(0.05)]
        [InlineData(0.3)]
        [InlineData(0.6)]
        [InlineData(0.8)]
        [InlineData(0.9)]
        public void ARollingWheelTurnsForWhatItSlips(double share)
        {
            var (s, fork, _) = Castor(Speed);
            var (whole, edge) = Tread(Speed);
            double low = 0, high = 100;
            for (int i = 0; i < 60; i++)
                if (Share((low + high) / 2) < share) low = (low + high) / 2;
                else high = (low + high) / 2;
            for (int way = -1; way <= 1; way += 2)
            {
                for (int i = 0; i < 40; i++)
                {
                    fork.AddTorque(new Vec3(0, 0, way * share * whole));
                    s.Step(Step);
                }

                _out.WriteLine($"{way * share:0.##} of its couple: {fork.AngularVelocity.Z:F4} rad/s, {way * low * edge:F4} by its law ({low:F3} of where its edge slides)");
                Assert.InRange(way * fork.AngularVelocity.Z, 0.97 * low * edge, 1.03 * low * edge);
            }
        }

        [Theory]
        [InlineData(0.95, false)]
        [InlineData(1.05, true)]
        public void AStandingWheelIsHeldByItsWholeTread(double share, bool turns)
        {
            var (s, fork, _) = Castor(0);
            double whole = Tread(0).Whole;
            for (int i = 0; i < 200; i++)
            {
                fork.AddTorque(new Vec3(0, 0, share * whole));
                s.Step(Step);
            }

            _out.WriteLine($"{share} of its couple: {fork.AngularVelocity.Z:E2} rad/s");
            if (turns) Assert.True(fork.AngularVelocity.Z > 0.1);
            else Assert.InRange(fork.AngularVelocity.Z, -1e-6, 1e-6);
        }
    }
}
