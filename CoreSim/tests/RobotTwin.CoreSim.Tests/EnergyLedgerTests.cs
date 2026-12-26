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
    /// [cf-enerji-defteri] The world's energy ledger: each coupling books what it moves between accounts, each account says
    /// what it holds, and an account is short of what nothing booked. Where the couplings are booked the accounts close:
    /// a box sliding to a stop loses the motion its contacts booked as heat, a hot block cooling gives the room the heat it
    /// lost, a resistor on a cell turns the cell's chemical energy into its heat through the circuit.
    /// </summary>
    public class EnergyLedgerTests
    {
        private readonly ITestOutputHelper _out;

        public EnergyLedgerTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private (EnergyAccount A, double Store, double In, double Out, double Short) Line(WorldPhysics p, EnergyAccount a)
        {
            var l = p.EnergyBalance().Single(x => x.Account == a);
            _out.WriteLine($"{a}: store {l.Store:F4} J, in {l.In:F4} J, out {l.Out:F4} J, short {l.Unaccounted:F4} J");
            return l;
        }

        [Fact]
        public void ABoxSlidingToAStopLosesTheMotionItsContactsBooked()
        {
            var w = new WorldDocument();
            w.Environment.FloorMaterial = "concrete";
            w.Environment.AmbientC = 20;
            var box = w.AddBody("box", 0.1, 0.1, 0.04, new WorldPose { Z = 0.02 }, "ÇELİK");
            box.MassKg = 1.0;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);   // settled
            p.Energy.Reset();
            p.EnergyBalance();   // the stores now are the start
            p.Scene.Bodies.First(b => b.Tag == box).Velocity = new Vec3(3, 0, 0);
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            var mech = Line(p, EnergyAccount.Mechanical);
            var heat = Line(p, EnergyAccount.Thermal);
            Assert.InRange(mech.Out, 4.3, 4.6);   // its ½mv², 4.5 J, booked as the contacts' heat
            Assert.True(Math.Abs(mech.Short) < 0.02 * mech.Out, "the bodies are short of nothing the contacts did not book");
            Assert.True(Math.Abs(heat.Short) < 0.01 * Math.Max(heat.In, 1e-9), "the heat it took is in the parts or went to the room");
        }

        [Fact]
        public void AHotBlockCoolingGivesTheRoomTheHeatItLost()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var block = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { Z = 0.5 }, "ÇELİK");
            block.IsStatic = true;
            block.MassKg = 7850 * 2.7e-5;
            block.Parameters["temperature"] = "120";
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
            p.EnergyBalance();
            for (int i = 0; i < 20000; i++) p.Advance(1e-3, null);
            var heat = Line(p, EnergyAccount.Thermal);
            Assert.True(heat.Out > 50, "it gave the room tens of joules");
            Assert.True(Math.Abs(heat.Short) < 0.005 * heat.Out, "what it lost is what the room got");
        }

        [Fact]
        public void AResistorOnACellTurnsItsChemicalEnergyIntoHeat()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var res = w.AddComponent(Lib, "res-10R-2W", new WorldPose { Z = 0.05 });
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 22);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            p.EnergyBalance();
            for (int i = 0; i < 60000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var chem = Line(p, EnergyAccount.Chemical);
            var elec = Line(p, EnergyAccount.Electrical);
            var heat = Line(p, EnergyAccount.Thermal);
            foreach (var s in p.Energy.Sites) _out.WriteLine($"  {s.Site}: {s.From} → {s.To} {s.Joules:F3} J");
            Assert.True(chem.Out > 100, "the cells gave the circuit a hundred joules and more in a minute");
            Assert.True(Math.Abs(chem.Short) < 0.01 * chem.Out, "what the cells lost is what they gave");
            Assert.True(Math.Abs(heat.Short) < 0.01 * heat.In, "the heat is in the parts or went to the room");
            Assert.True(Math.Abs(elec.Short) < 0.005 * elec.In, "the circuit passed on what it got: to the resistor, the cells' resistance and the wires");
            Assert.True(p.Energy.Flow(EnergyAccount.Electrical, EnergyAccount.Room) > 0, "the wires warmed the room");
        }

        /// <summary>
        /// A slanted body's impact: its edge strikes still and leaves sliding, so its friction works over the slip's mean, not
        /// its end. Charged at the end it booked 9.1 J more heat than the motion lost at 16 m/s and 7.9 J at 25 m/s, and a
        /// tumbling body's own implicit gyroscopic step bled 4 J more out unbooked.
        /// </summary>
        [Theory]
        [InlineData(20.0, 16.0)]
        [InlineData(20.0, 25.0)]
        [InlineData(0.0, 16.0)]
        public void ASlantedImpactBooksAsHeatTheMotionItLoses(double tiltDeg, double speed)
        {
            var w = new WorldDocument();
            w.Environment.FloorMaterial = "concrete";
            var o = w.AddBody("cylinder", 0.06, 0.06, 0.3, new WorldPose { Z = 0.3, Roll = tiltDeg }, "PET");
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
            p.Scene.Bodies.First(b => b.Tag == o).Velocity = new Vec3(0, 0, -speed);
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 1500; i++) p.Advance(1e-3, null);
            var mech = Line(p, EnergyAccount.Mechanical);
            foreach (var site in p.Energy.Sites) _out.WriteLine($"  {site.Site}: {site.From} → {site.To} {site.Joules:F3} J");
            Assert.True(mech.Out > 100, "it hit the floor at speed and came to rest");
            Assert.True(Math.Abs(mech.Short) < 0.1, $"the motion it lost is the heat its contacts booked: short {mech.Short:F3} J");
        }

        /// <summary>The motion's energy of a scene's bodies: ½mv² + ½ωᵀIω − m·g·x (J).</summary>
        private static double MotionEnergy(PhysicsScene s)
        {
            double e = 0;
            foreach (var b in s.Bodies)
            {
                if (b.IsStatic) continue;
                var w = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
                e += 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z)
                     - b.Mass * s.Gravity.Dot(b.Position);
            }

            return e;
        }

        /// <summary>
        /// A body tumbling free keeps its energy: the gyroscopic term turns its spin and does no work. A plate spun about its
        /// middle axis flips over and over (Dzhanibekov's) and keeps ½ωᵀIω and its angular momentum; the implicit step that
        /// keeps the term stable had bled the energy off as it turned it.
        /// </summary>
        [Fact]
        public void ABodyTumblingFreeKeepsItsEnergy()
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, AirDensity = 0 };
            var b = s.AddBody(SceneBody.Box("plate", new Vec3(0.05, 0.1, 0.2), 0.5, new Vec3(0, 0, 10), "steel"));
            b.DragArea = Vec3.Zero;
            b.AngularVelocity = new Vec3(1, 20, 1);
            double Momentum() => (b.Orientation * b.PrincipalAxes).Rotate(b.Inertia.Mul((b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity))).Length;
            double e0 = MotionEnergy(s), l0 = Momentum(), flips = 0, last = b.AngularVelocity.Y;
            for (int i = 0; i < 5000; i++)
            {
                s.Step(1e-3);
                double y = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity).Y;
                if (Math.Sign(y) != Math.Sign(last)) flips++;
                last = y;
            }

            double e1 = MotionEnergy(s), l1 = Momentum();
            _out.WriteLine($"energy {e0:F6} → {e1:F6} J, angular momentum {l0:F6} → {l1:F6} N·m·s, {flips} flips");
            Assert.True(flips >= 2, "it flips about its middle axis, as a tumbling body does");
            Assert.True(Math.Abs(e1 - e0) < 1e-9 * e0, "the gyroscopic term did no work");
            Assert.True(Math.Abs(l1 - l0) < 1e-9 * l0, "its angular momentum holds");
        }

        /// <summary>
        /// Two bodies on a joint landing: they meet the floor together and bounce off it together, so what is lost is lost where they
        /// meet it and the joint takes none ([birlikte-sekme]). The lower bounced off alone while the upper still came down, and
        /// the joint stopped the two against each other: a fifth of the loss and more was the joint's. What a struck joint does take
        /// is metered by its impulse over the mean of its speed before and after, as a contact's impact.
        /// </summary>
        [Fact]
        public void TwoBodiesOnAJointLandTogetherAndLoseItAtTheFloor()
        {
            var s = new PhysicsScene { GroundMaterial = "concrete", AirDensity = 0, ContactHeatShare = (a, b) => 1.0 };
            var lower = s.AddBody(SceneBody.Box("lower", new Vec3(0.04, 0.04, 0.1), 0.5, new Vec3(0, 0, 0.06), "steel"));
            var upper = s.AddBody(SceneBody.Box("upper", new Vec3(0.04, 0.04, 0.1), 0.5, new Vec3(0, 0, 0.16), "steel"));
            lower.DragArea = upper.DragArea = Vec3.Zero;
            var joint = s.AddJoint(JointKind.Ball, upper, lower, new Vec3(0, 0, 0.11), Vec3.UnitZ, "j");
            lower.Velocity = upper.Velocity = new Vec3(0, 0, -6);
            double e0 = MotionEnergy(s), q0 = s.ContactHeatTotal, held = 0;
            for (int i = 0; i < 4000; i++)
            {
                s.Step(1e-4);
                var w = joint.TakeConstraintWork();
                held += w.Spring + w.Limits + w.Hold;
            }

            double lost = e0 - MotionEnergy(s), heat = s.ContactHeatTotal - q0;
            _out.WriteLine($"motion lost {lost:F4} J: contacts' heat {heat:F4} J, the joint took {-held:F4} J");
            Assert.True(lost > 1, "it lost something");
            Assert.True(Math.Abs(held) < 0.01 * lost, $"the joint took {-held:F4} J");
            Assert.True(Math.Abs(lost - heat + held) < 0.01 * lost, "the motion lost is what the contacts and the joint took");
        }

        /// <summary>
        /// [isi-yolda] The books asked for every 10 ms, five times in each thermal step, and begun in the middle of one: closed each time.
        /// </summary>
        [Theory]
        [InlineData("car")]
        [InlineData("sensor-rover")]
        [InlineData("motor-wheel")]
        public void TheBooksCloseBetweenTwoThermalStepsToo(string name)
        {
            using var r = new WorldRunner(WorldCatalog.Build(name, Lib)!, new RunnerOptions { Firmware = false });
            var p = r.Physics!;
            var motors = r.World.Objects.Where(o => o.PresetId?.StartsWith("motor") == true).ToList();
            foreach (var m in motors) r.SetActuator(m.Id, new System.Text.Json.Nodes.JsonObject { ["mode"] = "voltage", ["value"] = 5 });
            r.Step(0.52);
            p.Energy.Reset();
            p.EnergyBalance();
            double worst = 0, moved = 0;
            string at = "";
            for (int i = 1; i <= 50; i++)
            {
                r.Step(0.01);
                foreach (var l in p.EnergyBalance())
                {
                    if (l.Account != EnergyAccount.Electrical && l.Account != EnergyAccount.Mechanical && l.Account != EnergyAccount.Thermal) continue;
                    if (Math.Abs(l.Unaccounted) <= worst) continue;
                    worst = Math.Abs(l.Unaccounted);
                    at = $"{l.Account} at {i * 10} ms";
                }
            }

            moved = p.Energy.TotalFlow;
            _out.WriteLine($"{name}: open by {worst * 1000:F3} mJ at most ({at}) of {moved:F3} J moved");
            Assert.True(moved > 0.5, "nothing moved");
            Assert.InRange(worst, 0, 1e-3 * moved + 1e-4);
        }

        public static TheoryData<string> Worlds()
        {
            var data = new TheoryData<string>();
            foreach (var name in WorldCatalog.Names) data.Add(name);
            return data;
        }

        [Theory]
        [MemberData(nameof(Worlds))]
        public void EveryExampleWorldClosesItsBooksInTenSeconds(string name)
        {
            var w = WorldCatalog.Build(name, Lib)!;
            using var r = new WorldRunner(w);
            var p = r.Physics!;
            p.Energy.Reset();
            p.EnergyBalance();
            r.Step(10);
            double total = p.Energy.TotalFlow, bound = Math.Max(0.01 * total, 0.01);
            foreach (var l in p.EnergyBalance())
            {
                if (l.In == 0 && l.Out == 0 && l.Unaccounted == 0) continue;
                _out.WriteLine($"{l.Account}: in {l.In:G4} J, out {l.Out:G4} J, short {l.Unaccounted:G4} J (of {total:G4} J moved)");
                Assert.True(Math.Abs(l.Unaccounted) <= bound, $"{name}: {l.Account} short {l.Unaccounted:G4} J of {total:G4} J moved");
                // [devre-isi] what the circuit was given is what its parts turned into heat, work and stored energy
                if (l.Account == EnergyAccount.Electrical) Assert.True(Math.Abs(l.Unaccounted) <= 1e-3 * l.In + 1e-4, $"{name}: the circuit short {l.Unaccounted:G4} J of {l.In:G4} J");
                // (what moves closes to the rounding, but for what gravity's step holds back of a body that still falls, ½·m·g·h·v)
                if (l.Account == EnergyAccount.Mechanical && name != "motor-glider") Assert.True(Math.Abs(l.Unaccounted) <= 1e-4 * total + 1e-4, $"{name}: what moves short {l.Unaccounted:G4} J of {total:G4} J");
            }
        }
    }
}
