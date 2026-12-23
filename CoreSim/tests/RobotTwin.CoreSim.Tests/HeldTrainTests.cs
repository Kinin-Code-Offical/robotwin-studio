using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tutulan-takim] Joints that gears, belts and screws tie together, or that turn one part about one axis side by side (a motor's
    /// shaft and the hinge drawn for what is fixed on it), stand still or turn together: at rest the whole train rides with the body
    /// it hangs on, and is let go together the step no pull its teeth can pass leaves every joint's load within what holds it.
    /// </summary>
    public class HeldTrainTests
    {
        private readonly ITestOutputHelper _out;

        public HeldTrainTests(ITestOutputHelper output) => _out = output;

        private sealed class Rig
        {
            public readonly PhysicsScene Scene = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            public readonly SceneBody Frame = SceneBody.Box("frame", new Vec3(0.3, 0.2, 0.05), 2, new Vec3(0, 0, 0.5));

            public Rig(bool hold = true)
            {
                Scene.HoldJoints = hold;
                Scene.AddBody(Frame);
            }

            public (SceneBody Body, SceneJoint Joint) Wheel(string id, double x, double friction, double z = 0.54, JointKind kind = JointKind.Hinge)
            {
                var b = SceneBody.Cylinder(id, 0.02, 0.01, 0.05, new Vec3(x, 0, z));
                Scene.AddBody(b);
                Scene.NoCollide.Add((Frame, b));
                var j = Scene.AddJoint(kind, Frame, b, new Vec3(x, 0, z), Vec3.UnitZ, id);
                j.Friction = friction;
                return (b, j);
            }

            /// <summary>A load between a wheel and the frame about (along) the wheel's axis, as a tyre's grip or a weight gives.</summary>
            public void Run(double seconds, SceneBody? on = null, double load = 0, bool along = false, Action? each = null)
            {
                for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++)
                {
                    if (on != null && load != 0)
                    {
                        if (along)
                        {
                            on.AddForce(Vec3.UnitZ * load);
                            Frame.AddForce(Vec3.UnitZ * -load);
                        }
                        else
                        {
                            on.AddTorque(Vec3.UnitZ * load);
                            Frame.AddTorque(Vec3.UnitZ * -load);
                        }
                    }

                    Scene.Step(1e-3);
                    each?.Invoke();
                }
            }
        }

        /// <summary>
        /// Two wheels geared 1:2, bearings of 2 and 1 mN·m. The fast one holds 1 mN·m itself and, through the teeth, half of the slow
        /// one's 2: pulled with 1.5 the pair stands as one body with its frame, pulled with 3 it turns as the solved pair does.
        /// </summary>
        [Fact]
        public void AGearedPairAtRestIsHeldAndTurnsOncePulledPastWhatBothBearingsHold()
        {
            double Pull(bool hold, out bool held, out double stood)
            {
                var rig = new Rig(hold);
                var (_, slow) = rig.Wheel("slow", -0.05, 2e-3);
                var (wheel, fast) = rig.Wheel("fast", 0.05, 1e-3);
                rig.Scene.AddCoupling(slow, fast, -2);
                rig.Run(0.2);
                held = slow.Held && fast.Held;
                rig.Run(0.5, wheel, 1.5e-3);
                held &= slow.Held && fast.Held;
                stood = Math.Max(Math.Abs(fast.Angle), Math.Abs(slow.Angle));
                rig.Run(0.2, wheel, 3e-3);
                if (hold) Assert.False(slow.Held || fast.Held, "turning, neither is held");
                Assert.Equal(-2 * slow.Angle, fast.Angle, 6);
                return fast.Angle;
            }

            double turned = Pull(true, out bool held, out double stood);
            double solved = Pull(false, out _, out double stoodSolved);
            _out.WriteLine($"held {held}; under 1.5 mN·m stood within {stood:E1} rad (solved {stoodSolved:E1}); under 3 mN·m turned {turned:F4} rad, solved {solved:F4}");
            Assert.True(held, "at rest and under a pull its bearings hold, the pair is held");
            Assert.True(stood < 1e-9, $"{stood} rad");
            Assert.True(turned > 0.01, $"{turned} rad");
            Assert.InRange(turned / solved, 0.97, 1.03);
        }

        /// <summary>
        /// A still motor (its drive asking for no speed, 5 mN·m at most), a shaft piece fixed on its rotor with its own hinge drawn
        /// beside the motor's, and a wheel geared to that hinge. The wheel's pull reaches the motor through the teeth: under 2 mN·m
        /// the motor holds it and its drive carries it, under 8 it is turned back.
        /// </summary>
        [Fact]
        public void AStillMotorIsTurnedBackThroughItsGearsOnceTheirPullPassesWhatItHolds()
        {
            double Pull(bool hold, out double carried, out double stood)
            {
                var rig = new Rig(hold);
                var (rotor, motor) = rig.Wheel("rotor", -0.05, 0);
                motor.Drive = JointDrive.Velocity;
                motor.TargetSpeed = 0;
                motor.MaxTorque = 5e-3;
                var (piece, shaft) = rig.Wheel("shaft", -0.05, 0, 0.56);
                rig.Scene.NoCollide.Add((rotor, piece));
                rig.Scene.AddJoint(JointKind.Fixed, rotor, piece, new Vec3(-0.05, 0, 0.55), Vec3.UnitZ, "on").Weld = true;
                var (wheel, axle) = rig.Wheel("wheel", 0.05, 1e-4);
                rig.Scene.AddCoupling(shaft, axle, -1);
                rig.Run(0.2);
                rig.Run(0.3, wheel, 2e-3);
                carried = motor.DriveTorque;
                stood = Math.Abs(axle.Angle);
                if (hold) Assert.True(motor.Held && axle.Held && shaft.Held, "held by the motor, the whole train stands with the frame");
                rig.Run(0.3, wheel, 8e-3);
                return axle.Angle;
            }

            double turned = Pull(true, out double carried, out double stood);
            double solved = Pull(false, out double carriedSolved, out _);
            _out.WriteLine($"under 2 mN·m: the drive carries {carried * 1000:F3} mN·m (solved {carriedSolved * 1000:F3}), stood within {stood:E1} rad; under 8: turned {turned:F4} rad, solved {solved:F4}");
            Assert.True(stood < 1e-9, $"{stood} rad");
            Assert.InRange(Math.Abs(carried), 1.85e-3, 2.05e-3);
            Assert.True(turned > 0.05, $"the wheel turns its motor back: {turned} rad");
            Assert.InRange(turned / solved, 0.97, 1.03);
        }

        /// <summary>
        /// A servo short of its place pushes with a part of its torque (its drive a damper toward a speed): 50 mN·m against the
        /// 68 its own gears' friction holds, it stands, held; asked for 100 it is let go that step and runs at the speed the two
        /// leave it, (100 − 68) / 10 mN·m·s = 3.2 rad/s.
        /// </summary>
        [Fact]
        public void AServoPushingShortOfItsOwnFrictionIsHeldAndLetGoAsItsPushGrows()
        {
            var rig = new Rig();
            var (_, horn) = rig.Wheel("horn", 0, 0.068);
            horn.Drive = JointDrive.Velocity;
            horn.Damping = 0.01;
            horn.TargetSpeed = 5;
            horn.MaxTorque = 0.18;
            rig.Run(0.2);
            _out.WriteLine($"pushing 50 mN·m: held {horn.Held}, speed {horn.Speed:E1}, drive {horn.DriveTorque * 1000:F1} mN·m");
            Assert.True(horn.Held, "its push within its friction, it stands");
            Assert.Equal(0.05, horn.DriveTorque, 6);
            Assert.True(Math.Abs(horn.Angle) < 1e-4, $"{horn.Angle} rad");
            horn.TargetSpeed = 10;
            rig.Run(0.001);
            Assert.False(horn.Held, "let go the step its push passes its friction");
            rig.Run(0.1);
            _out.WriteLine($"pushing 100 mN·m: speed {horn.Speed:F3} rad/s");
            Assert.InRange(horn.Speed, 3.1, 3.3);
        }

        /// <summary>
        /// A belt with 20 mrad of play between a stiff shaft (0.5 N·m of friction) and a light wheel (0.1 mN·m): pulled with 1 mN·m the
        /// wheel is not held where it stands inside the play (the belt passes nothing there), it turns the 10 mrad to the flank
        /// and is held there; pulled the other way it crosses the play to the other flank.
        /// </summary>
        [Fact]
        public void AWheelInsideItsBeltsPlayTurnsToTheFlankAndIsHeldThere()
        {
            var rig = new Rig();
            var (_, shaft) = rig.Wheel("shaft", -0.05, 0.5);
            var (wheel, axle) = rig.Wheel("wheel", 0.05, 1e-4);
            rig.Scene.AddCoupling(shaft, axle, 1).Backlash = 0.02;
            rig.Run(0.2);
            Assert.True(shaft.Held && axle.Held, "at rest in the middle of the play, held");
            rig.Run(0.6, wheel, 1e-3);
            _out.WriteLine($"pulled +: wheel {axle.Angle * 1000:F3} mrad, shaft {shaft.Angle * 1000:F4} mrad, held {axle.Held}");
            Assert.InRange(axle.Angle - shaft.Angle, 0.0099, 0.0101);
            Assert.True(Math.Abs(shaft.Angle) < 1e-4, $"{shaft.Angle} rad");
            Assert.True(shaft.Held && axle.Held, "at the flank the shaft's friction holds it: held again");
            rig.Run(0.6, wheel, -1e-3);
            _out.WriteLine($"pulled −: wheel {axle.Angle * 1000:F3} mrad, shaft {shaft.Angle * 1000:F4} mrad, held {axle.Held}");
            Assert.InRange(axle.Angle - shaft.Angle, -0.0101, -0.0099);
            Assert.True(shaft.Held && axle.Held);
        }

        /// <summary>
        /// A screw of 2 mm pitch passing 30 % (it holds its load: at half or less nothing comes back through the thread) with 5 N
        /// on its nut and next to no friction in its bearing. The thread's own friction holds it: held once, it stays held.
        /// </summary>
        [Fact]
        public void AScrewThatHoldsItsLoadStaysHeld()
        {
            var rig = new Rig();
            var (_, screw) = rig.Wheel("screw", -0.05, 1e-5);
            var (nut, slide) = rig.Wheel("nut", 0.05, 0, 0.54, JointKind.Slider);
            var thread = rig.Scene.AddCoupling(screw, slide, 0.002 / (2 * Math.PI));
            thread.Efficiency = 0.3;
            int letGo = 0;
            bool was = false;
            rig.Run(1.0, nut, -5, true, () =>
            {
                if (was && !screw.Held) letGo++;
                was = screw.Held;
            });
            _out.WriteLine($"nut {slide.Position * 1e6:F3} µm, screw {screw.Angle * 1000:F4} mrad, held {screw.Held}/{slide.Held}, let go {letGo} times");
            Assert.True(screw.Held && slide.Held, "held by its thread");
            Assert.Equal(0, letGo);
            Assert.True(Math.Abs(slide.Position) < 1e-6, $"{slide.Position} m");
        }

        /// <summary>
        /// The same screw passing 90 % does not hold: 5 N on the nut turn it back (0.0016 N·m at the screw against 10 µN·m), and
        /// the held train lets go and runs as the solved one.
        /// </summary>
        [Fact]
        public void AScrewThatDoesNotHoldItsLoadRunsBack()
        {
            double Drop(bool hold)
            {
                var rig = new Rig(hold);
                var (_, screw) = rig.Wheel("screw", -0.05, 1e-5);
                var (nut, slide) = rig.Wheel("nut", 0.05, 0, 0.54, JointKind.Slider);
                rig.Scene.AddCoupling(screw, slide, 0.002 / (2 * Math.PI)).Efficiency = 0.9;
                rig.Run(0.2);
                if (hold) Assert.True(screw.Held && slide.Held, "nothing on it, held");
                rig.Run(0.2, nut, -5, true);
                return slide.Position;
            }

            double held = Drop(true), solved = Drop(false);
            _out.WriteLine($"nut ran {held * 1000:F3} mm, solved {solved * 1000:F3} mm");
            Assert.True(held < -1e-4, $"{held} m");
            Assert.InRange(held / solved, 0.97, 1.03);
        }

        /// <summary>A cart on the ground: four wheels belted to one shaft piece fixed on a still motor's rotor (5 mN·m at most).</summary>
        private static (PhysicsScene Scene, SceneBody Cart, SceneJoint Motor, SceneJoint[] Axles) Cart(bool hold)
        {
            var scene = new PhysicsScene { AirDensity = 0, HoldJoints = hold };
            var cart = SceneBody.Box("cart", new Vec3(0.2, 0.1, 0.02), 0.3, new Vec3(0, 0, 0.045));
            scene.AddBody(cart);
            SceneBody Part(string id, SceneBody b)
            {
                scene.AddBody(b);
                scene.NoCollide.Add((cart, b));
                return b;
            }

            var rotor = Part("rotor", SceneBody.Sphere("rotor", 0.005, 0.01, new Vec3(0, -0.01, 0.045)));
            var piece = Part("piece", SceneBody.Sphere("piece", 0.005, 0.01, new Vec3(0, 0.01, 0.045)));
            scene.NoCollide.Add((rotor, piece));
            var motor = scene.AddJoint(JointKind.Hinge, cart, rotor, rotor.Position, Vec3.UnitY, "motor");
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 0;
            motor.MaxTorque = 5e-3;
            scene.AddJoint(JointKind.Fixed, rotor, piece, new Vec3(0, 0, 0.045), Vec3.UnitY, "on").Weld = true;
            var shaft = scene.AddJoint(JointKind.Hinge, cart, piece, piece.Position, Vec3.UnitY, "shaft");
            var axles = new SceneJoint[4];
            for (int i = 0; i < 4; i++)
            {
                var at = new Vec3(i < 2 ? 0.08 : -0.08, i % 2 == 0 ? 0.07 : -0.07, 0.02);
                var wheel = Part("wheel" + i, SceneBody.Sphere("wheel" + i, 0.02, 0.02, at));
                axles[i] = scene.AddJoint(JointKind.Hinge, cart, wheel, at, Vec3.UnitY, "axle" + i);
                axles[i].Friction = 2e-5;
                scene.AddCoupling(shaft, axles[i], 1);
            }

            return (scene, cart, motor, axles);
        }

        /// <summary>
        /// What the ground gives a wheel is no load of the wheel's: standing, the cart's whole train (motor, shaft piece, four
        /// wheels) is held and stays held, the bodies gathered into one once. Pushed with 0.1 N (2 mN·m at the wheels, under the
        /// motor's 5) it still stands; pushed with 1 N it is let go and rolls as the solved cart does.
        /// </summary>
        [Fact]
        public void ACartOnItsWheelsStandsHeldAndRollsWhenPushedPastItsMotor()
        {
            double Push(bool hold, out double stood, out int gathered, out bool held)
            {
                var (scene, cart, motor, axles) = Cart(hold);
                for (int i = 0; i < 1000; i++) scene.Step(1e-3);
                int before = scene.WeldGroupings;
                double x0 = cart.Position.X;
                for (int i = 0; i < 1000; i++)
                {
                    if (i >= 500) cart.AddForce(new Vec3(0.1, 0, 0));
                    scene.Step(1e-3);
                }

                gathered = scene.WeldGroupings - before;
                held = motor.Held && axles[0].Held && axles[3].Held;
                stood = Math.Abs(cart.Position.X - x0);
                for (int i = 0; i < 500; i++)
                {
                    cart.AddForce(new Vec3(1, 0, 0));
                    scene.Step(1e-3);
                }

                if (hold) Assert.False(axles[0].Held, "rolling, its wheels turn");
                return cart.Position.X - x0;
            }

            double rolled = Push(true, out double stood, out int gathered, out bool held);
            double solved = Push(false, out double stoodSolved, out _, out _);
            _out.WriteLine($"standing and under 0.1 N: held {held}, gathered anew {gathered} times, moved {stood * 1e6:F2} µm (solved {stoodSolved * 1e6:F2}); under 1 N rolled {rolled * 1000:F2} mm, solved {solved * 1000:F2} mm");
            Assert.True(held, "standing on its wheels, the whole train is held");
            Assert.True(gathered <= 2, $"held once and left so: {gathered}");
            Assert.True(stood < 2e-5, $"{stood} m");
            Assert.True(rolled > 0.05, $"{rolled} m");
            Assert.InRange(rolled / solved, 0.95, 1.05);
        }

        /// <summary>
        /// A gearbox loses by what it carries, and so holds by it: what four wheels leave to a cart's motor is never the same to the last digit (a
        /// wire sways on the cart with 10 µN, its grease warms), and by a millionth more or less of what holds it the train stands as it stood, taken once and left so.
        /// Losing what holds it for good, it goes: with 0.1 N on the cart (2 mN·m at the wheels) and the gearbox's dry friction and the motor's hold
        /// turned down bit by bit, it rolls as the solved cart does; and so when a stop keeps its motor from turning back, which holds without end the other way.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACartWhoseGearboxHoldsByItsLoadStandsHeldUntilItNoLongerHoldsIt(bool stop)
        {
            (double Moved, int Gathered, int Steps) Run(bool hold)
            {
                var (scene, cart, motor, axles) = Cart(hold);
                if (stop) motor.Lower = 0;
                double dry = 3e-3;
                void Step(double push, double sway)
                {
                    motor.Friction = scene.GearFriction(motor, 0.7, dry);
                    cart.AddForce(new Vec3(push, 0, sway));
                    scene.Step(1e-3);
                }

                for (int i = 0; i < 500; i++) Step(0, 0);
                int before = scene.WeldGroupings, held = 0;
                for (int i = 0; i < 2000; i++)
                {
                    dry = 3e-3 * (1 - 1e-8 * i);
                    Step(0.02 + 1e-6 * Math.Sin(0.05 * i), 1e-5 * Math.Sin(0.03 * i));
                    if (motor.Held && axles[0].Held && axles[3].Held) held++;
                }

                int gathered = scene.WeldGroupings - before;
                double x0 = cart.Position.X;
                for (int i = 0; i < 1500; i++)
                {
                    motor.MaxTorque = 5e-3 * Math.Max(0, 1 - i / 1000.0);
                    dry = 3e-3 * Math.Max(0, 1 - i / 1000.0);
                    Step(0.1, 0);
                }

                return (cart.Position.X - x0, gathered, held);
            }

            var it = Run(true);
            var solved = Run(false);
            _out.WriteLine($"stop {stop}, standing: held {it.Steps} of 2000 steps, gathered anew {it.Gathered} times; its hold turned down: rolled {it.Moved * 1000:F3} mm, solved {solved.Moved * 1000:F3} mm");
            Assert.True(it.Steps > 1900, $"held {it.Steps} of 2000 steps");
            Assert.True(it.Gathered <= 4, $"held once and left so: {it.Gathered}");
            Assert.True(solved.Moved > 1e-3, $"{solved.Moved} m");
            Assert.InRange(it.Moved / solved.Moved, 0.99, 1.01);
        }

        /// <summary>
        /// A wheel without friction inside the play of its belt has nothing to hold it and nothing to turn it: its load is the rounding of its
        /// train's, and the train stands held, whatever the others in it carry; the wheel's own pull lets it go the step it comes.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(2e-3)]
        [InlineData(0.5)]
        public void AFreeWheelInsideItsPlayLetsItsTrainStand(double load)
        {
            var rig = new Rig();
            var (_, motor) = rig.Wheel("motor", -0.08, 0);
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 0;
            motor.MaxTorque = 1;
            var (idler, free) = rig.Wheel("free", 0, 0);
            var (loaded, axle) = rig.Wheel("loaded", 0.08, 0);
            rig.Scene.AddCoupling(motor, free, 1).Backlash = 0.02;
            rig.Scene.AddCoupling(motor, axle, -1);
            rig.Run(1.0, loaded, load);
            int gathered = rig.Scene.WeldGroupings;
            _out.WriteLine($"{load} N·m: held {motor.Held}/{free.Held}/{axle.Held}, the free wheel's load {free.HeldLoad:E1} N·m, gathered anew {gathered} times");
            Assert.True(motor.Held && free.Held && axle.Held, "the train stands held");
            Assert.True(gathered <= 2, $"held once and left so: {gathered}");

            rig.Run(0.05, idler, 1e-6);
            Assert.False(free.Held, "a pull on the free wheel turns it");
            // [adim-basi-tarti] from the step it comes, and the frame with the other two back under it: half a substep more than ½·α·t² (it stood a step, 2 % short)
            double alpha = 1e-6 * (1 / idler.Inertia.Z + 1 / (rig.Frame.Inertia.Z + 2 * 0.05 * 0.08 * 0.08));
            Assert.InRange(free.Angle / (0.5 * alpha * 0.05 * (0.05 + 0.5e-3)), 1 - 1e-4, 1 + 1e-4);
        }

        /// <summary>
        /// A train let go that did not move is taken again after twice the wait: a joint whose load stands a hair past what holds it
        /// (a drive of 1 mN·m under a pull of 1.0005, its speed kept under what counts as still by a damper) is not taken and let
        /// go every 50 ms for good.
        /// </summary>
        [Fact]
        public void ATrainLetGoThatDidNotMoveWaitsLongerEachTime()
        {
            var rig = new Rig();
            var (wheel, axle) = rig.Wheel("wheel", 0, 0);
            axle.Drive = JointDrive.Velocity;
            axle.TargetSpeed = 0;
            axle.MaxTorque = 1e-3;
            axle.SpringDamping = 1;   // 0.5 µN·m past the drive: 0.5 µrad/s, a thousandth of what counts as still
            rig.Run(4.0, wheel, 1.0005e-3);
            int gathered = rig.Scene.WeldGroupings;   // twice for each time it is taken and let go within its step
            _out.WriteLine($"gathered anew {gathered} times in 4 s, turned {axle.Angle * 1e6:F2} µrad");
            Assert.InRange(gathered, 4, 20);   // taken after 0.05, 0.1, 0.2 … s of standing; every 50 ms would be 160
        }
    }
}
