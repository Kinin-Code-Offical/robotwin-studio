using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] [enerji-induksiyon] Generators of random sizes: a magnet on a shaft turning over a coil, a resistor across the
    /// coil. Whatever the sizes, the flux that swings through the coil in half a turn is twice the closed form's with the magnet along
    /// it, and what the shaft loses is what the induced voltage gives the circuit: no more, at any speed. The voltage was two steps late and the push
    /// told from where each step began, and a fifth more electricity came out than the shaft was braked for.
    /// </summary>
    public class RandomLabGeneratorTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabGeneratorTests(ITestOutputHelper output) => _out = output;

        private sealed record Run(double Speed, double Left, double HalfTurns, double Swung, double Linkage, double Lost, double Given);

        private static Run Turn(int seed, bool open)
        {
            var rng = new Random(seed * 7919 + 17);
            double In(double a, double b) => a + (b - a) * rng.NextDouble();
            string N(double v) => v.ToString(CultureInfo.InvariantCulture);
            double radius = In(0.005, 0.015), length = In(0.01, 0.04), coilD = In(0.02, 0.05), coilL = In(0.01, 0.03), gap = In(0.002, 0.015), speed = In(40, 400);
            double load = Math.Pow(10, In(0, 3));
            int turns = (int)In(100, 1500), awg = rng.Next(24, 37);
            string grade = new[] { "N35", "N42", "N52" }[rng.Next(3)];
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var coil = w.AddComponent(lib, "coil", new WorldPose { Z = 0.05 });
            coil.IsStatic = true;
            coil.Parameters["turns"] = turns.ToString(CultureInfo.InvariantCulture);
            coil.Parameters["diameter"] = N(coilD * 1000);
            coil.Parameters["length"] = N(coilL * 1000);
            coil.Parameters["awg"] = awg.ToString(CultureInfo.InvariantCulture);
            var r = w.AddComponent(lib, "resistor", new WorldPose { X = 0.4 });
            if (open) load = 1e7;
            r.Parameters["resistance"] = N(load);
            w.Connect(new CableEnd { ObjectId = coil.Id, Pin = "1" }, new CableEnd { ObjectId = r.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = r.Id, Pin = "B" }, new CableEnd { ObjectId = coil.Id, Pin = "2" }, 26);
            double reach = Math.Sqrt(radius * radius + length * length / 4);
            var magnet = w.AddBody("cylinder", 2 * radius, 2 * radius, length, new WorldPose { Z = 0.05 + coilL + gap + reach - length / 2 }, "PLA");
            magnet.Parameters[WorldPhysics.MagnetKey] = grade;

            var geo = new ApproximateGeometry(w, lib);
            var wc = WorldCompiler.Compile(w, lib);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var winding = wc.Compiled.DevicesOf(wc.ComponentRef(coil.Id)!).OfType<Coil>().Single();
            var rotor = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, magnet));
            rotor.LinearDrag = rotor.AngularDrag = 0;
            rotor.DragArea = Vec3.Zero;
            rotor.Collides = false;
            p.Scene.AddJoint(JointKind.Hinge, rotor, null, rotor.Position, Vec3.UnitY, "shaft");
            rotor.AngularVelocity = new Vec3(0, speed, 0);
            double start = rotor.KineticEnergy, given = 0, swung = 0, turned = 0, i0 = 0;
            double linkage = Induction.CoilMagnetLinkage(p.PoseOf(coil.Id)!.Value.Position + new Vec3(0, 0, coilL / 2), Vec3.UnitZ, coilD / 2, coilL / 2, turns,
                rotor.Position, Vec3.UnitZ, radius, length / 2, Magnetics.Remanence(grade) / MagneticField.Mu0);
            for (int i = 0; i < 400; i++)
            {
                for (int k = 0; k < 10; k++)
                {
                    sim.Step(1e-4);
                    double i1 = winding.PreviousCurrent;
                    given += winding.Emf * 0.5 * (i0 + i1) * 1e-4;
                    i0 = i1;
                }

                p.Advance(1e-3, sim);
                swung += Math.Abs(p.CoilState(coil.Id)!.Value.Emf) * 1e-3;
                turned += Math.Abs(rotor.AngularVelocity.Y) * 1e-3;
            }

            return new Run(speed, rotor.AngularVelocity.Y, turned / Math.PI, swung, Math.Abs(linkage), start - rotor.KineticEnergy, given);
        }

        [Fact]
        public void AGeneratorGivesWhatItsShaftLoses()
        {
            double worst = 0, worstFlux = 0;
            for (int seed = 0; seed < 12; seed++)
            {
                var open = Turn(seed, true);
                var loaded = Turn(seed, false);
                double flux = open.Swung / open.HalfTurns / (2 * open.Linkage) - 1, off = loaded.Lost / loaded.Given - 1;
                _out.WriteLine($"generator {seed}: at {open.Speed:F0} rad/s {open.Swung / open.HalfTurns * 1000:F3} mV·s swing in half a turn (closed form {2000 * open.Linkage:F3}); loaded {loaded.Speed:F0} → {loaded.Left:F1} rad/s, {loaded.Lost * 1000:F4} mJ off the shaft, {loaded.Given * 1000:F4} mJ to the circuit ({off:P2})");
                if (open.HalfTurns > 10) worstFlux = Math.Max(worstFlux, Math.Abs(flux));
                worst = Math.Max(worst, Math.Abs(off));
            }

            _out.WriteLine($"the flux off by {worstFlux:P2}, the energy by {worst:P2}");
            Assert.True(worstFlux < 0.03, $"{worstFlux:P2}");   // (a run ends partway through a half turn)
            Assert.True(worst < 0.025, $"{worst:P2}");   // (a shaft stopped within a few steps the most)
        }
    }
}
