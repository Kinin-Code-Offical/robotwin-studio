using System;
using System.Collections.Generic;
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
    /// [em-induksiyon] Induction against its closed forms and in the world: Nagaoka's coefficient against his table, two
    /// coaxial loops' mutual inductance and a magnet's flux through a loop against the flux of their fields summed over the
    /// disc; a magnet dropped through a winding induces −dλ/dt of its own path, and a shorted winding brakes it; a magnet
    /// falling in a copper tube settles at the speed where its weight is the thin wall's eddy drag σ·w·2π·a·v·∫B_ρ² dz
    /// (whose far, dipole limit is Levin et al.'s 45/1024 formula, Am. J. Phys. 74, 815, 2006).
    /// </summary>
    public class InductionTests
    {
        private readonly ITestOutputHelper _out;

        public InductionTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheClosedFormsAgreeWithTheirFieldsSummed()
        {
            // Nagaoka's table: 2a/ℓ = 1 → 0.6884, 0.1 → 0.9588, 4 → 0.3654
            Assert.InRange(Induction.Nagaoka(0.5, 1), 0.6884 - 2e-4, 0.6884 + 2e-4);
            Assert.InRange(Induction.Nagaoka(0.05, 1), 0.9588 - 2e-4, 0.9588 + 2e-4);
            Assert.InRange(Induction.Nagaoka(2, 1), 0.3654 - 2e-4, 0.3654 + 2e-4);
            // a loop of 10 mm, another of 15 mm 7 mm away: Maxwell against the flux of a thin ring's field through the disc
            const double Thin = 1e-6;
            double maxwell = Induction.LoopMutual(0.015, 0.010, 0.007);
            double summed = Induction.FluxThroughDisc(new Vec3(0, 0, 0.007), Vec3.UnitZ, 0.010, 0, 1, q => MagneticField.Solenoid(Vec3.Zero, Vec3.UnitZ, 0.015, Thin, 1 / (2 * Thin), q));
            _out.WriteLine($"M of two loops: Maxwell {maxwell * 1e9:F4} nH, field summed {summed * 1e9:F4} nH");
            Assert.InRange(summed, maxwell * 0.999, maxwell * 1.001);
            // an N42 disc Ø10 × 5 mm 8 mm from a 12 mm loop
            double sheet = Magnetics.Remanence("N42") / MagneticField.Mu0;
            double closed = Induction.MagnetFluxThroughLoop(0.012, 0.005, 0.0025, sheet, 0.008);
            double disc = Induction.FluxThroughDisc(new Vec3(0, 0, -0.008), Vec3.UnitZ, 0.012, 0, 1, q => MagneticField.Solenoid(Vec3.Zero, Vec3.UnitZ, 0.005, 0.0025, sheet, q));
            _out.WriteLine($"a magnet's flux through a loop: closed {closed * 1e6:F4} µWb, field summed {disc * 1e6:F4} µWb");
            Assert.InRange(disc, closed * 0.995, closed * 1.005);
            // Neumann's circle to circle against Maxwell (coaxial) and the closed form of the magnet's flux
            double neumann = Induction.CircleMutual(Vec3.Zero, Vec3.UnitZ, 0.015, new Vec3(0, 0, 0.007), Vec3.UnitZ, 0.010);
            Assert.InRange(neumann, maxwell * 0.9999, maxwell * 1.0001);
            double ring = Induction.CoilMagnetLinkage(Vec3.Zero, Vec3.UnitZ, 0.012, 1e-9, 1, new Vec3(0, 0, -0.008), Vec3.UnitZ, 0.005, 0.0025, sheet);
            _out.WriteLine($"Neumann {neumann * 1e9:F4} nH; the magnet's linkage ring to ring {ring * 1e6:F4} µWb");
            Assert.InRange(ring, closed * 0.9999, closed * 1.0001);
        }

        /// <summary>
        /// [sargi-govde] The app hands the physics the hull round a part's model, a full cylinder for a winding: a magnet let go
        /// over it has to go through all the same.
        /// </summary>
        [Fact]
        public void AMagnetGoesThroughACoilWhateverItsModelIs()
        {
            var (w, coil, magnet) = MagnetOverCoil(100);
            var known = new ApproximateGeometry(w, PartLibrary.Default);
            using var run = new WorldRunner(w, new RunnerOptions { Firmware = false }, new HulledCoil(known, coil));
            Assert.NotNull(run.Physics!.TubeOf(coil.Id));
            var body = run.Physics.Scene.Bodies.Single(b => b.Id == magnet.Id);
            run.Step(0.3);
            _out.WriteLine($"0.3 s after it was let go, the magnet is at {body.Position.Z * 1e3:F1} mm, the coil's foot at {coil.Pose.Z * 1e3:F1} mm");
            Assert.True(body.Position.Z < coil.Pose.Z, "it stands on the coil");
        }

        private sealed class HulledCoil : IWorldGeometry
        {
            private readonly IWorldGeometry _known;
            private readonly WorldObject _coil;

            public HulledCoil(IWorldGeometry known, WorldObject coil) => (_known, _coil) = (known, coil);

            public WorldBodyGeometry GeometryOf(WorldObject o)
            {
                var g = _known.GeometryOf(o);
                if (!ReferenceEquals(o, _coil)) return g;
                var hull = new List<Vec3>();
                for (int k = 0; k < 24; k++)
                    foreach (double z in new[] { g.Min.Z, g.Max.Z })
                        hull.Add(new Vec3(g.Max.X * Math.Cos(k * Math.PI / 12), g.Max.X * Math.Sin(k * Math.PI / 12), z));
                (g.Shape, g.Hull) = ("hull", hull);
                return g;
            }

            public double CableLength(WorldCable cable) => _known.CableLength(cable);
        }

        internal static (WorldDocument W, WorldObject Coil, WorldObject Magnet) MagnetOverCoil(double load)
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var coil = w.AddComponent(lib, "coil", new WorldPose { Z = 0.05 });
            coil.IsStatic = true;
            coil.Parameters["turns"] = "500";
            coil.Parameters["diameter"] = "24";
            coil.Parameters["length"] = "20";
            coil.Parameters["awg"] = "30";
            var r = w.AddComponent(lib, "resistor", new WorldPose { X = 0.2 });
            r.Parameters["resistance"] = load.ToString(System.Globalization.CultureInfo.InvariantCulture);
            w.Connect(new CableEnd { ObjectId = coil.Id, Pin = "1" }, new CableEnd { ObjectId = r.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = r.Id, Pin = "B" }, new CableEnd { ObjectId = coil.Id, Pin = "2" }, 26);
            var magnet = w.AddBody("cylinder", 0.010, 0.010, 0.005, new WorldPose { Z = 0.12 }, "PLA");
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            return (w, coil, magnet);
        }

        [Fact]
        public void AMagnetFallingThroughAWindingInducesItsFluxsChange()
        {
            var (w, coilObj, magnetObj) = MagnetOverCoil(1e6);
            var lib = PartLibrary.Default;
            var geo = new ApproximateGeometry(w, lib);
            var wc = WorldCompiler.Compile(w, lib);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(coilObj.Id)!).OfType<Coil>().Single();
            var coilCentre = p.PoseOf(coilObj.Id)!.Value.Position + new Vec3(0, 0, 0.010);
            double sheet = Magnetics.Remanence("N42") / MagneticField.Mu0;
            // the linkage by the closed form along the magnet's own path: 500 turns of the 12 mm loop over the 20 mm length
            double Linkage(double z)
            {
                double sum = 0;
                for (int k = 0; k < 20; k++) sum += Induction.MagnetFluxThroughLoop(0.012, 0.005, 0.0025, sheet, z - (coilCentre.Z - 0.01 + (k + 0.5) * 0.001));
                return 500 * sum / 20;
            }

            // [enerji-induksiyon] the voltage a step of the circuit has is the flux change of that step, told as the last one ended
            var body = p.Scene.Bodies.First(x => ReferenceEquals(x.Tag, magnetObj));
            double before = Linkage(body.Position.Z), told = double.NaN, peak = 0, peakTheory = 0, worst = 0;
            for (int i = 0; i < 250; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
                var state = p.CoilState(coilObj.Id)!.Value;
                double now = Linkage(body.Position.Z);
                if (!double.IsNaN(told))
                {
                    double theory = -(now - before) / 1e-3;
                    peak = Math.Max(peak, Math.Abs(told));
                    peakTheory = Math.Max(peakTheory, Math.Abs(theory));
                    worst = Math.Max(worst, Math.Abs(told - theory));
                }

                told = state.Emf;
                before = now;
            }

            _out.WriteLine($"peak induced {peak * 1000:F2} mV (−dλ/dt of its path {peakTheory * 1000:F2} mV), largest difference {worst * 1000:F3} mV; L {device.Inductance * 1000:F3} mH");
            ValidationRecord.Row("em.faraday", peakTheory * 1000, peak * 1000, "mV", 2, 2);
            Assert.True(peakTheory > 0.05, "the magnet went through");
            Assert.True(worst < 0.03 * peakTheory, "the induced voltage is the closed form's −dλ/dt");
            // its own inductance: Nagaoka's for a 500-turn, 24 mm, 20 mm long winding
            double nagaoka = Induction.SolenoidSelf(500, 0.012, 0.020);
            Assert.InRange(device.Inductance, nagaoka * 0.999, nagaoka * 1.001);
        }

        [Fact]
        public void AShortedWindingBrakesAMagnetMoreThanAnOpenOne()
        {
            double Time(double load)
            {
                var (w, coilObj, magnetObj) = MagnetOverCoil(load);
                var lib = PartLibrary.Default;
                var geo = new ApproximateGeometry(w, lib);
                var wc = WorldCompiler.Compile(w, lib);
                var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-4 });
                sim.Initialize(InitialState.OperatingPoint);
                var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
                var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, magnetObj));
                for (int i = 0; i < 400; i++)
                {
                    sim.Step(1e-3);
                    p.Advance(1e-3, sim);
                    if (body.Position.Z < 0.03) return sim.Time;
                }

                return double.NaN;
            }

            double open = Time(1e6), shorted = Time(0.01);
            _out.WriteLine($"through the winding: open {open * 1000:F1} ms, shorted {shorted * 1000:F1} ms");
            Assert.True(shorted > open, "Lenz: the shorted winding's current opposes the magnet");
        }

        [Fact]
        public void AMagnetFallingInACopperTubeSettlesAtItsEddyDrag()
        {
            const double Ro = 0.013, Wall = 0.002, Length = 0.4, R = 0.005, H = 0.010;
            double a = Ro - Wall / 2, br = Magnetics.Remanence("N42");
            var w = new WorldDocument();
            var tube = w.AddBody("cylinder", 2 * Ro, 2 * Ro, Length, new WorldPose { Z = 0 }, "BAKIR");
            tube.IsStatic = true;
            tube.Parameters["tube.wall"] = Wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var magnet = w.AddBody("cylinder", 2 * R, 2 * R, H, new WorldPose { Z = Length - 0.02 }, "PLA");
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, magnet));
            double mass = body.Mass;
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);   // it settles within a few hundredths of a second
            double z0 = body.Position.Z;
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            double speed = (z0 - body.Position.Z) / 0.2;

            // its weight against the thin wall's drag σ·w·2π·a·v·∫B_ρ(a, z)² dz, the field of the magnet itself
            double sheet = br / MagneticField.Mu0, integral = 0, dz = 1e-4;
            for (double z = -0.3; z <= 0.3; z += dz)
            {
                double b = MagneticField.SolenoidLocal(R, H / 2, sheet, a, z).Rho;
                integral += b * b * dz;
            }

            double sigma = WorldPhysics.ElectricalConductivity("BAKIR");
            double terminal = mass * 9.81 / (sigma * Wall * 2 * Math.PI * a * integral);
            // the same drag of a dipole of this moment: Levin et al.'s 45·μ0²·m²·σ·w/(1024·a⁴)
            double moment = sheet * Math.PI * R * R * H;
            double dipole = mass * 9.81 * 1024 * Math.Pow(a, 4) / (45 * MagneticField.Mu0 * MagneticField.Mu0 * moment * moment * sigma * Wall);
            _out.WriteLine($"{mass * 1000:F2} g magnet in a Ø{2 * Ro * 1000:F0} × {Wall * 1000:F0} mm copper tube: {speed * 1000:F1} mm/s (thin wall's drag {terminal * 1000:F1} mm/s; as a dipole {dipole * 1000:F1} mm/s); heat {p.EddyState(tube.Id)!.Value.Heat * 1000:F2} mW, its weight's power {mass * 9.81 * speed * 1000:F2} mW");
            ValidationRecord.Row("em.eddy-tube", terminal * 1000, speed * 1000, "mm/s", 1, 2);
            Assert.InRange(speed, terminal * 0.95, terminal * 1.05);
            Assert.InRange(p.EddyState(tube.Id)!.Value.Heat, 0.9 * mass * 9.81 * speed, 1.1 * mass * 9.81 * speed);   // at its speed its weight's work is the rings' heat
        }

        /// <summary>
        /// Levin, da Silveira and Rizzato's copper pipe (arXiv physics/0603270, Table I): inner radius 7.85 mm, wall 1.9 mm,
        /// ρ = 1.75·10⁻⁸ Ω·m; one, two and three Ø12.7 × 6.35 mm, 6 g magnets stuck together, their face's field measured
        /// 393, 501 and 516 mT (Br = 2·B·√(h² + r²)/h); measured to fall at 7.4, 6.4 and 7.2 cm/s.
        /// </summary>
        [Theory]
        [InlineData(1, 0.393, 0.074)]
        [InlineData(2, 0.501, 0.064)]
        [InlineData(3, 0.516, 0.072)]
        public void MagnetsFallThroughACopperPipeAsMeasured(int n, double faceField, double measured)
        {
            const double Ri = 0.00785, Wall = 0.0019, R = 0.00635, D = 0.00635;
            double h = n * D, br = 2 * faceField * Math.Sqrt(h * h + R * R) / h;
            var w = new WorldDocument();
            var tube = w.AddBody("cylinder", 2 * (Ri + Wall), 2 * (Ri + Wall), 0.5, new WorldPose { Z = 0 }, "BAKIR");
            tube.IsStatic = true;
            tube.Parameters["tube.wall"] = Wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            tube.Parameters["electrical.conductivity"] = (1 / 1.75e-8).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var magnet = w.AddBody("cylinder", 2 * R, 2 * R, h, new WorldPose { Z = 0.45 }, "PLA");
            magnet.MassKg = 0.006 * n;
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            magnet.Parameters["magnet.br"] = br.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.First(b => ReferenceEquals(b.Tag, magnet));
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
            double z0 = body.Position.Z;
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);
            double speed = (z0 - body.Position.Z) / 0.5;
            _out.WriteLine($"{n} magnet(s), Br {br:F3} T, {body.Mass * 1000:F0} g: {speed * 100:F2} cm/s (measured {measured * 100:F1} cm/s)");
            ValidationRecord.Row("em.eddy-levin-" + n, measured * 100, speed * 100, "cm/s", 2, 1);
            Assert.InRange(speed, measured * 0.85, measured * 1.15);
        }
    }
}
