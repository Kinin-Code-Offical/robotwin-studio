using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bagli-zincir] [sert-bag] A 1:20 car with four-wheel drive through one shaft and its two steering knuckles tied to a servo horn by
    /// belts: it turns on its four wheels, each pressed by its share of the car's weight, and its knuckles stand where the horn does.
    /// </summary>
    public class SteeredCarTests
    {
        private readonly ITestOutputHelper _out;

        public SteeredCarTests(ITestOutputHelper output) => _out = output;

        private sealed class Car
        {
            public PhysicsScene Scene = null!;
            public SceneBody Chassis = null!;
            public SceneJoint Horn = null!, Shaft = null!;
            public readonly Dictionary<string, SceneBody> Wheels = new Dictionary<string, SceneBody>();
            public readonly Dictionary<string, SceneJoint> Knuckles = new Dictionary<string, SceneJoint>();
            public double Weight;
        }

        /// <summary>The car: a 360 g body on four 6 g wheels of 30 mm, the front ones in 2.5 g knuckles 10.5 mm inboard.</summary>
        private static Car Build()
        {
            const double r = 0.015;
            var car = new Car { Scene = new PhysicsScene { AirDensity = 0 } };
            var scene = car.Scene;
            var chassis = car.Chassis = SceneBody.Box("chassis", new Vec3(0.16, 0.07, 0.02), 0.36, new Vec3(0, 0, 0.03));
            scene.AddBody(chassis);
            var shaftBody = SceneBody.Cylinder("shaft", 0.0015, 0.1, 0.004, new Vec3(0, 0, r));
            shaftBody.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);   // along x
            scene.AddBody(shaftBody);
            car.Shaft = scene.AddJoint(JointKind.Hinge, chassis, shaftBody, new Vec3(0, 0, r), Vec3.UnitX, "shaft");
            car.Shaft.Drive = JointDrive.Velocity;
            car.Shaft.MaxTorque = 0.02;
            var hornBody = SceneBody.Box("horn", new Vec3(0.004, 0.016, 0.0016), 0.0004, new Vec3(0, 0, 0.045));
            scene.AddBody(hornBody);
            car.Horn = scene.AddJoint(JointKind.Hinge, chassis, hornBody, new Vec3(0, 0, 0.045), Vec3.UnitZ, "horn");
            car.Horn.Drive = JointDrive.Position;   // a hobby servo: stiff about its target, 0.18 N·m at most
            car.Horn.Stiffness = 2;
            car.Horn.Damping = 0.005;
            car.Horn.MaxTorque = 0.18;
            car.Horn.Lower = -0.7;
            car.Horn.Upper = 0.7;
            car.Weight = 0.36 + 0.004 + 0.0004;
            foreach (var (name, x, y) in new[] { ("front right", 0.06, -0.045), ("front left", 0.06, 0.045), ("rear right", -0.06, -0.045), ("rear left", -0.06, 0.045) })
            {
                var wheel = SceneBody.Cylinder(name, r, 0.013, 0.006, new Vec3(x, y, r));
                wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axle along y
                scene.AddBody(wheel);
                scene.NoCollide.Add((wheel, chassis));
                car.Wheels[name] = wheel;
                car.Weight += 0.006;
                SceneBody carrier = chassis;
                if (x > 0)
                {
                    var pin = new Vec3(x, y - Math.Sign(y) * 0.0105, r);
                    var knuckle = SceneBody.Box("knuckle " + name, new Vec3(0.005, 0.006, 0.006), 0.0025, pin);
                    scene.AddBody(knuckle);
                    scene.NoCollide.Add((knuckle, wheel));
                    scene.NoCollide.Add((knuckle, chassis));
                    var steer = scene.AddJoint(JointKind.Hinge, chassis, knuckle, pin, Vec3.UnitZ, "steer " + name);
                    steer.Lower = -0.56;
                    steer.Upper = 0.56;
                    car.Knuckles[name] = steer;
                    var belt = scene.AddCoupling(car.Horn, steer, 1);
                    belt.Efficiency = 0.95;
                    carrier = knuckle;
                    car.Weight += 0.0025;
                }

                var axle = scene.AddJoint(JointKind.Hinge, carrier, wheel, new Vec3(x, y, r), Vec3.UnitY, "axle " + name);
                var gear = scene.AddCoupling(car.Shaft, axle, 1);   // one shaft turns all four: no differential
                gear.Efficiency = 0.94;
                gear.Backlash = 2 * Math.PI / 180;
            }

            car.Weight *= 9.80665;
            return car;
        }

        /// <summary>
        /// Driven straight, then turned left at the horn's 26°: each wheel's load from the floor, how far the knuckles stand from the horn
        /// and the speed the car keeps. With the contacts solved through the joints and the belts left out of that, the car pressed its
        /// wheels with tens of newtons and slowed to a crawl; the belts' soft step let the knuckles swing degrees from the horn.
        /// </summary>
        [Fact]
        public void ABeltSteeredCarTurnsOnItsFourWheels()
        {
            var car = Build();
            var contacts = new List<ContactSample>();
            double most = 0, lag = 0, fastest = 0;
            int samples = 0, insideOff = 0;
            var load = new Dictionary<string, double>();
            car.Shaft.TargetSpeed = 220;   // 3.3 m/s
            for (int i = 0; i < 1700; i++)
            {
                if (i == 500) car.Horn.TargetAngle = 0.45;   // left
                car.Scene.Step(1e-3);
                if (i < 700) continue;   // the turn under way
                contacts.Clear();
                car.Scene.CopyContacts(contacts);
                load.Clear();
                foreach (var c in contacts)
                    foreach (var kv in car.Wheels)
                        if (c.B == null && ReferenceEquals(c.A, kv.Value) || c.A == null && ReferenceEquals(c.B, kv.Value))
                            load[kv.Key] = load.GetValueOrDefault(kv.Key) + c.NormalForce;
                foreach (var v in load.Values) most = Math.Max(most, v);
                fastest = Math.Max(fastest, car.Chassis.Velocity.Length);
                samples++;
                if (!(load.GetValueOrDefault("rear left") > 0)) insideOff++;
                foreach (var k in car.Knuckles.Values) lag = Math.Max(lag, Math.Abs(k.Angle - car.Horn.Angle));
            }

            car.Scene.Step(1e-3);
            _out.WriteLine($"weight {car.Weight:F2} N, the most a wheel carried {most:F2} N, inside rear wheel off the floor {100.0 * insideOff / samples:F0} % " +
                           $"of the turn, knuckles at most {lag * 180 / Math.PI:F3}° from the horn ({car.Horn.Angle * 180 / Math.PI:F1}°), speed {car.Chassis.Velocity.Length:F2} m/s, at most {fastest:F2}");
            // On this floor so tight a turn holds up to 1.1 m/s or so: past it the car lets go, goes round once and comes to a stand across its
            // way before it drives off again, so what its speed is at the end is a matter of when. From 500 µs to 31 µs a step it gets to 2.23
            // to 2.0 m/s first and is down to 0.1 to 0.35 at 1.7 s, a wheel carries 2.1 to 7.1 N (the kick of the horn), and the knuckles stand
            // with the horn; before, 30 to 59 N, 6° to 35°, and one run's numbers went to NaN.
            Assert.True(most < 3 * car.Weight, $"a wheel carried {most:F2} N of the car's {car.Weight:F2} N");
            Assert.True(lag < 0.1 * Math.PI / 180, $"{lag * 180 / Math.PI:F2}°");
            Assert.InRange(fastest, 1.85, 2.4);
        }

        /// <summary>
        /// [zincir-birim] A chain's table of its units' Jacobians gives every entry of its system as the rows and points themselves do,
        /// to the bit, straight and turning, with its inertias as they are and with each body counted as of unit mass.
        /// </summary>
        [Fact]
        public void AChainsTableOfItsUnitsGivesTheRowsOwnNumbers()
        {
            var car = Build();
            car.Shaft.TargetSpeed = 220;
            int most = 0, chains = 0;
            for (int i = 0; i < 900; i++)
            {
                if (i == 300) car.Horn.TargetAngle = 0.45;
                if (i == 600) car.Horn.TargetAngle = -0.3;
                car.Scene.Step(1e-3);
                double off = car.Scene.UnitTablesOff(out int entries);
                Assert.True(off == 0, $"step {i}: an entry is off by {off:E2}");
                most = Math.Max(most, entries);
                chains = Math.Max(chains, car.Scene.JointChains);
            }

            _out.WriteLine($"{chains} chain(s), up to {most} entries of K compared at every step: all the same");
            Assert.True(chains > 0 && most > 100, "the car's joints are solved as a chain");
        }
    }
}
