using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [bag-yuku] What a part is told to bear (<see cref="BodyLoads.On"/>) is all it bears: on machines put together at random (joints of every
    /// kind with their limits, springs, drives and friction, couplings, ropes, a rope over a pulley, holds, thrown balls) the listed loads and the
    /// weight add up to each part's mass times its acceleration, and their moments to what its angular momentum gained. What a load does while its
    /// part moves within the step is left over, a quarter of it at a quarter of the step; it is weighed against the largest load in the machine.
    /// </summary>
    public class RandomMachineLoadsTests
    {
        private const double Dt = 2.5e-4, Arm = 0.05;

        [Theory]
        [InlineData(0)]
        [InlineData(10)]
        [InlineData(20)]
        [InlineData(30)]
        public void EveryPartsLoadsAddUpToItsMotion(int from)
        {
            for (int seed = from; seed < from + 10; seed++)
            {
                var (made, force, moment) = Misfit(seed);
                Assert.True(force < 0.03 && moment < 0.15, $"machine {seed} ({made}): {force:P1} of the force and {moment:P1} of the moment told by no load");
            }
        }

        private static Vec3 Spin(SceneBody b) => Mat3.RotatedDiagonal(b.Orientation * b.PrincipalAxes, b.Inertia) * b.AngularVelocity;

        private static (string Made, double Force, double Moment) Misfit(int seed)
        {
            var (s, made) = Machine(new Random(seed));
            s.KeepStepContacts = true;
            var contacts = new List<ContactSample>();
            var loads = new List<BodyLoad>();
            double force = 0, moment = 0;
            for (int i = 0; i < 1000; i++)
            {
                var before = s.Bodies.Select(b => (Spin: Spin(b), At: b.Position)).ToArray();
                s.Step(Dt);
                contacts.Clear();
                s.CopyStepContacts(contacts);
                double most = 1, f = 0, t = 0;
                for (int k = 0; k < s.Bodies.Count; k++)
                {
                    var b = s.Bodies[k];
                    if (b.IsStatic || s.IsSleeping(b)) continue;
                    loads.Clear();
                    BodyLoads.On(s, b, contacts, loads);
                    Vec3 sum = s.Gravity * b.Mass, turn = Vec3.Zero, middle = (before[k].At + b.Position) * 0.5;
                    foreach (var l in loads)
                    {
                        sum += l.Force;
                        turn += (l.Point - middle).Cross(l.Force) + l.Torque;
                        most = Math.Max(most, l.Force.Length + l.Torque.Length / Arm);
                    }

                    f = Math.Max(f, (b.StepAcceleration * b.Mass - sum).Length);
                    t = Math.Max(t, ((Spin(b) - before[k].Spin) / Dt - turn).Length);
                }

                Assert.True(!double.IsNaN(f + t), $"machine {seed} ({made}): no number at step {i}");
                force = Math.Max(force, f / most);
                moment = Math.Max(moment, t / (Arm * most));
            }

            return (made, force, moment);
        }

        private static (PhysicsScene, string) Machine(Random rng)
        {
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            bool Chance(double p) => rng.NextDouble() < p;
            var made = new List<string>();
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = Chance(0.5) };
            var parts = new List<SceneBody>();
            var ways = new List<SceneJoint>();
            for (int i = rng.Next(2, 7); i > 0; i--)
            {
                // a tree of parts, none in another (each is at most 0.05 a side)
                var on = parts.Count == 0 ? null : parts[rng.Next(parts.Count)];
                Vec3 from = on?.Position ?? new Vec3(0, 0, 0.6), at = from;
                for (int tries = 0; tries < 200 && parts.Any(q => (q.Position - at).Length < 0.09); tries++)
                    at = from + new Vec3(rng.Next(-1, 2) * U(0.09, 0.12), rng.Next(-1, 2) * U(0.09, 0.12), rng.Next(-1, 2) * U(0.09, 0.12));
                if (parts.Any(q => (q.Position - at).Length < 0.09)) break;
                string id = "p" + parts.Count;
                var size = new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.02, 0.05));
                double mass = Math.Exp(U(Math.Log(0.05), Math.Log(2)));
                var p = rng.Next(4) switch
                {
                    0 => SceneBody.Sphere(id, size.X / 2, mass, at, "steel"),
                    1 => SceneBody.Cylinder(id, size.X / 2, size.Z, mass, at, "steel"),
                    _ => SceneBody.Box(id, size, mass, at, "steel"),
                };
                s.AddBody(p);
                parts.Add(p);
                if (on == null && Chance(0.4)) continue;   // (a machine in flight)
                var kind = (JointKind)rng.Next(4);
                var j = s.AddJoint(kind, p, on, (from + at) * 0.5, rng.Next(3) == 0 ? Vec3.UnitX : rng.Next(2) == 0 ? Vec3.UnitY : Vec3.UnitZ, "j" + id);
                if (on != null) s.NoCollide.Add((p, on));
                j.Weld = kind == JointKind.Fixed && Chance(0.6);
                string what = j.Weld ? "Weld" : kind.ToString();
                if (kind == JointKind.Hinge || kind == JointKind.Slider)
                {
                    bool h = kind == JointKind.Hinge;
                    ways.Add(j);
                    if (Chance(0.3)) { (j.Lower, j.Upper) = h ? (-0.5, 0.5) : (-0.02, 0.02); what += "+limits"; }
                    if (Chance(0.3)) { (j.SpringStiffness, j.SpringRest) = h ? (0.5, 0.2) : (500, 0.01); what += "+spring"; }
                    if (Chance(0.3)) { (j.Drive, j.TargetSpeed, j.MaxTorque, j.Damping) = (JointDrive.Velocity, h ? 3 : 0.1, h ? 0.3 : 10, h ? 0.01 : 50); what += "+drive"; }
                    else if (Chance(0.3)) { j.MotorTorque = h ? 0.005 : 3; what += "+motor"; }   // (past 800 rad/s a part not round about its shaft is taken as round)
                    if (Chance(0.3)) { j.Friction = h ? 0.02 : 1; what += "+friction"; }
                }

                made.Add(what);
            }

            if (ways.Count > 1 && Chance(0.5))
            {
                s.Couplings.Add(new SceneCoupling("c", ways[0], ways[1], U(0.5, 3)) { Efficiency = Chance(0.5) ? 1 : 0.8 });
                made.Add("coupling");
            }

            if (Chance(0.4))
            {
                var a = parts[rng.Next(parts.Count)];
                var far = a.Position + new Vec3(U(-0.3, 0.3), U(-0.3, 0.3), 0.4);
                s.Tethers.Add(new SceneTether(a, new Vec3(0.01, 0, 0), null, far) { Stiffness = 2e4, Damping = 20, Length = (far - a.Position).Length * 0.99 });
                made.Add("rope");
            }

            if (Chance(0.2))
            {
                s.Holds.Add(new SceneHold(parts[rng.Next(parts.Count)], Vec3.UnitZ, Chance(0.5)) { SpeedTo = 0.1, Limit = 40 });
                made.Add("hold");
            }

            if (Chance(0.25))
            {
                var pulley = SceneBody.Cylinder("pulley", 0.05, 0.02, 1, new Vec3(2, 0, 1), "steel");
                pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                s.AddBody(pulley);
                s.AddJoint(JointKind.Hinge, pulley, null, pulley.Position, Vec3.UnitY, "bearing");
                var load = s.AddBody(SceneBody.Box("load", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(2.05, 0, 0.5), "steel"));
                var rope = new SceneTether(null, new Vec3(1.95, 0, 0.5), load, new Vec3(0, 0, 0.02)) { Stiffness = 2e5, Damping = 200 };
                rope.Wraps.Add(new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), 0.05, 1, 0.2));
                rope.Length = s.MeasureWrapped(rope);
                s.Tethers.Add(rope);
                made.Add("pulley");
            }

            for (int k = rng.Next(3); k > 0; k--)
            {
                var a = parts[rng.Next(parts.Count)];
                var way = new Vec3(U(-1, 1), U(-1, 1), U(-0.3, 1)).Normalized();
                var from = a.Position + way * 0.12;
                if (s.Bodies.Any(q => (q.Position - from).Length < 0.06)) continue;
                s.AddBody(SceneBody.Sphere("ball" + k, 0.015, U(0.05, 0.5), from, "steel")).Velocity = way * -U(1, 4);
                made.Add("ball");
            }

            foreach (var b in s.Bodies) (b.LinearDrag, b.AngularDrag, b.DragArea) = (0, 0, Vec3.Zero);
            return (s, string.Join(", ", made));
        }
    }
}
