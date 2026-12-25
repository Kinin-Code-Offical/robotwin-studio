using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d20-8] A thin wire under a heavy load (Mechanics/CableRope.cs, Mechanics/PhysicsScene.Tethers.cs): its curl straightens
    /// (0.5 %), then the copper carries the pull with its E·A, flows past its yield, hardens to its tensile strength and
    /// breaks at its elongation at break (annealed copper: 70 and 220 MPa, 45 %). Pulled straight, the copper's pull is
    /// the rigid solver's (a one-sided implicit spring), so a 4 kg weight on a 22 AWG wire hangs still on it.
    /// </summary>
    public class CableStretchTests
    {
        private const double G = 9.81;
        private readonly ITestOutputHelper _out;

        public CableStretchTests(ITestOutputHelper output) => _out = output;

        /// <summary>A wire of <paramref name="length"/> hanging from a fixed point, a 3 cm steel block on its lower end, just slack.</summary>
        private static (PhysicsScene Scene, SceneBody Weight, CableRope Rope) Hang(double mass, double awg, double length, double slack = 0.001, bool soldered = true, bool gravity = true)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            if (!gravity) s.Gravity = Vec3.Zero;
            var top = new Vec3(0, 0, 1);
            double span = length * (1 - slack);
            var w = s.AddBody(SceneBody.Box("w", new Vec3(0.03, 0.03, 0.03), mass, top - new Vec3(0, 0, span + 0.015), "steel"));
            var a = new RopeEnd { Local = top, Exit = -Vec3.UnitZ, Soldered = soldered };
            var b = new RopeEnd { Body = w, Local = new Vec3(0, 0, 0.015), Exit = Vec3.UnitZ, Soldered = soldered };
            var rope = new CableRope("c", a, b, length, awg);
            rope.AttachTether(s);
            return (s, w, rope);
        }

        private static double Stretch(CableRope rope) => (rope.A.World - rope.B.World).Length / rope.Length - 1;

        /// <summary>
        /// Lets the weight down onto the wire slowly, held up by a hand: first through the curl (its pull 0.4 N, over three
        /// seconds: on the curl's soft spring the weight swings slowly, and let down faster it strikes the copper and rings on
        /// it past its yield), then the rest over a second, then held still for <paramref name="hold"/> s. The hand also
        /// eases the weight's motion (100 N·s/m): flowing, the wire is soft (its hardening over its length, ≈ 400 N/m), and
        /// a weight still sinking at 0.1 m/s when the hand lets go would stretch it a centimetre further before it stops.
        /// </summary>
        private static void LetDown(PhysicsScene s, SceneBody w, CableRope rope, double hold)
        {
            double weight = w.Mass * G, curl = rope.CurlForce;
            const double curlTime = 3;
            int steps = (int)Math.Round((curlTime + 1 + hold) / 1e-3);
            for (int i = 0; i < steps; i++)
            {
                double t = i * 1e-3;
                double hand = weight - curl * Math.Min(1, t / curlTime) - (weight - curl) * Math.Max(0, Math.Min(1, t - curlTime)) - 100 * w.Velocity.Z;
                w.AddForce(new Vec3(0, 0, hand));
                s.Step(1e-3);
                rope.Step(s, 1e-3, true);
            }
        }

        /// <summary>
        /// The wire's pull stretched steadily to <paramref name="e"/> (theory): its curl, the copper's E·A, then flowing on
        /// its hardening curve, where e = curl + permanent stretch + (pull − curl's pull) / E·A.
        /// </summary>
        private static double Monotone(CableRope r, double e)
        {
            double t = r.ElasticPull(e);
            if (t <= r.YieldForce) return t;
            double lo = 0, hi = e;
            for (int k = 0; k < 80; k++)
            {
                double mid = 0.5 * (lo + hi);
                double at = CableRope.CurlStrain + mid + (r.FlowForce(mid) - r.CurlForce) / r.CopperStiffness;
                if (at < e) lo = mid;
                else hi = mid;
            }

            return r.FlowForce(0.5 * (lo + hi));
        }

        /// <summary>The permanent stretch a steady pull of <paramref name="pull"/> leaves (theory): the flow curve inverted.</summary>
        private static double SetUnder(CableRope r, double pull)
        {
            double x = (pull - r.YieldForce) / (r.BreakingForce - r.YieldForce);
            return x <= 0 ? 0 : r.Conductor.Elongation * Math.Pow(x, 1 / CableRope.HardeningExponent);
        }

        [Fact]
        public void TheWiresStrengthComesFromItsCopper()
        {
            var (_, _, r) = Hang(1, 22, 0.3);
            double area = Math.PI * Math.Pow(0.127e-3 * Math.Pow(92, (36 - 22) / 39.0), 2) / 4;
            _out.WriteLine($"22 AWG: {area * 1e6:F4} mm², E·A {r.CopperStiffness / 1000:F1} kN, yields at {r.YieldForce:F1} N, breaks at {r.BreakingForce:F1} N ({r.BreakingForce / 4.448:F1} lbf), curl straight at {r.CurlForce * 1000:F0} mN");
            Assert.Equal(area, r.ConductorArea, 12);
            Assert.Equal(117e9 * area, r.CopperStiffness, 3);
            Assert.Equal(70e6 * area, r.YieldForce, 6);
            Assert.Equal(220e6 * area, r.BreakingForce, 6);
            // published: soft 22 AWG 7/30 (7 strands of 30 AWG, 0.356 mm²) breaks at 17.2 lb at least, 215 MPa
            double published = 17.2 * 4.448 / (7 * Math.PI * Math.Pow(0.127e-3 * Math.Pow(92, (36 - 30) / 39.0), 2) / 4);
            _out.WriteLine($"breaking stress {r.BreakingForce / area / 1e6:F0} MPa, published {published / 1e6:F0} MPa");
            double got = r.BreakingForce / area;   // [d21-1b]
            ValidationRecord.Cells("cable.copper", new ValidationRecord.Cell(published / 1e6, "0", "MPa"), new ValidationRecord.Cell(got / 1e6, "0", "MPa"),
                new ValidationRecord.Cell((got - published) / 1e6, "+0", "MPa"), new ValidationRecord.Cell((got / published - 1) * 100, "+0.0", "", percentFirst: true));
            Assert.InRange(r.BreakingForce / area, published * 0.97, published * 1.05);
        }

        /// <summary>
        /// Below its yield a weight hangs on the wire stretched by its curl and by W/E·A: 1.5 kg on 30 cm of 22 AWG,
        /// let down slowly, 0.5 % + 14.3 N / 38.1 kN. Nothing stays.
        /// </summary>
        [Fact]
        public void AWeightBelowTheYieldStretchesTheWireElastically()
        {
            var (s, w, rope) = Hang(1.5, 22, 0.3);
            double weight = w.Mass * G;
            LetDown(s, w, rope, 0.5);

            double e = Stretch(rope);
            double theory = CableRope.CurlStrain + (weight - rope.CurlForce) / rope.CopperStiffness;
            _out.WriteLine($"1.5 kg on 22 AWG: stretched {e * 100:F5} % (theory {theory * 100:F5} %), {e * rope.Length * 1000:F3} mm; pull {rope.Pull:F2} N (weight {weight:F2}), the solver's {rope.Tether!.Tension:F2} N; set {rope.PlasticStrain:E2}; moving {w.Velocity.Length * 1000:F3} mm/s");
            ValidationRecord.Cells("cable.elastic", new ValidationRecord.Cell(theory * 100, "0.00000", "", percentFirst: true), new ValidationRecord.Cell(e * 100, "0.00000", "", percentFirst: true),   // [d21-1b]
                new ValidationRecord.Cell((e - theory) * 100, "+0.00000"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(e, theory - 3e-5, theory + 3e-5);
            Assert.Equal(0, rope.PlasticStrain);
            Assert.InRange(rope.Pull, weight * 0.99, weight * 1.01);
            Assert.InRange(w.Velocity.Length, 0, 1e-3);
            Assert.False(rope.Broken);
        }

        /// <summary>
        /// Past its yield the wire flows and stays longer: 4 kg (39.2 N, between 22.8 and 71.6 N) let down slowly on 30 cm
        /// of 22 AWG sets it 5.1 % (the flow curve inverted). Partly lifted off again (down to 1 kg), it springs back only
        /// the copper's elastic part: the set stays.
        /// </summary>
        [Fact]
        public void AWeightPastTheYieldLeavesThePermanentStretchTheCopperGives()
        {
            var (s, w, rope) = Hang(4, 22, 0.3);
            double weight = w.Mass * G;
            LetDown(s, w, rope, 1.5);

            double set = rope.PlasticStrain, loaded = Stretch(rope);
            double theory = SetUnder(rope, weight);
            double loadedTheory = CableRope.CurlStrain + theory + (weight - rope.CurlForce) / rope.CopperStiffness;
            _out.WriteLine($"4 kg: set {set * 100:F3} % (theory {theory * 100:F3} %), stretched {loaded * 100:F3} % (theory {loadedTheory * 100:F3} %), pull {rope.Pull:F2} N");
            ValidationRecord.Cells("cable.set", new ValidationRecord.Cell(theory * 100, "0.000", "", percentFirst: true), new ValidationRecord.Cell(set * 100, "0.000", "", percentFirst: true),   // [d21-1b]
                new ValidationRecord.Cell((set - theory) * 100, "+0.000"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(set, theory * 0.99, theory * 1.01);
            Assert.InRange(loaded, loadedTheory - 0.001, loadedTheory + 0.001);

            // lifted until 1 kg is left on it
            double lift = weight - 1 * G;
            for (int i = 0; i < 1000; i++)
            {
                double t = i * 1e-3;
                w.AddForce(new Vec3(0, 0, lift * Math.Min(1, t / 0.5) - 100 * w.Velocity.Z));
                s.Step(1e-3);
                rope.Step(s, 1e-3, true);
            }

            double unloaded = Stretch(rope);
            double unloadedTheory = CableRope.CurlStrain + set + (1 * G - rope.CurlForce) / rope.CopperStiffness;
            _out.WriteLine($"lifted to 1 kg: stretched {unloaded * 100:F4} % (theory {unloadedTheory * 100:F4} %), set {rope.PlasticStrain * 100:F3} %, sprang back {(loaded - unloaded) * rope.Length * 1000:F3} mm");
            Assert.InRange(rope.PlasticStrain, set, set + 1e-5);   // the set stays: unloading takes none of it back
            ValidationRecord.Cells("cable.unload", new ValidationRecord.Cell(unloadedTheory * 100, "0.0000", "", percentFirst: true),   // [d21-1b]
                new ValidationRecord.Cell(unloaded * 100, "0.0000", "", percentFirst: true), new ValidationRecord.Cell((unloaded - unloadedTheory) * 100, "+0.0000"), ValidationRecord.Cell.Of("—"));
            Assert.InRange(unloaded, unloadedTheory - 5e-5, unloadedTheory + 5e-5);
        }

        /// <summary>
        /// A tensile test: 30 cm of 22 AWG pulled at 0.1 m/s by a heavy block, gravity off. Its pull follows the copper's
        /// curve (curl, E·A, the yield at 22.8 N, the hardening) and it breaks at 71.6 N, stretched 45.7 % (the copper's
        /// 45 % elongation at break, the curl and the elastic part), at a plug, letting go of it.
        /// </summary>
        [Fact]
        public void PulledApartTheWireFollowsTheCoppersCurveAndBreaksAtItsStrength()
        {
            var (s, w, rope) = Hang(1e5, 22, 0.3, slack: 0, gravity: false);
            w.Velocity = new Vec3(0, 0, -0.1);
            RopeEnd? brokeAt = null;
            double brokeWith = 0, strainAtBreak = 0, worst = 0;
            rope.Broke += (end, f) =>
            {
                brokeAt = end;
                brokeWith = f;
            };
            bool unplugged = false;
            rope.Unplugged += (_, _) => unplugged = true;
            var checks = new[] { 0.002, 0.01, 0.05, 0.1, 0.2, 0.3, 0.4 };
            int next = 0;
            for (int i = 0; i < 6000 && brokeAt == null; i++)
            {
                s.Step(1e-3);
                double before = Stretch(rope);
                rope.Step(s, 1e-3, true);
                if (brokeAt != null)
                {
                    strainAtBreak = before;
                    break;
                }

                if (next < checks.Length && before >= checks[next])
                {
                    double theory = Monotone(rope, before);
                    double err = Math.Abs(rope.Pull - theory) / Math.Max(theory, 1e-9);
                    worst = Math.Max(worst, err);
                    _out.WriteLine($"  at {before * 100:F2} %: pull {rope.Pull:F3} N, theory {theory:F3} N ({err * 100:F2} %), the solver's {rope.Tether!.Tension:F3} N, set {rope.PlasticStrain * 100:F2} %");
                    next++;
                }
            }

            double breakTheory = CableRope.CurlStrain + rope.Conductor.Elongation + (rope.BreakingForce - rope.CurlForce) / rope.CopperStiffness;
            _out.WriteLine($"broke at {strainAtBreak * 100:F2} % (theory {breakTheory * 100:F2} %) with {brokeWith:F2} N (theory {rope.BreakingForce:F2} N), at end {(ReferenceEquals(brokeAt, rope.A) ? "A" : "B")}; worst curve error {worst * 100:F2} %");
            ValidationRecord.Cells("cable.curve", ValidationRecord.Cell.Of("bakır eğrisi", "the copper's curve"), ValidationRecord.Cell.Of("aynı", "the same"), ValidationRecord.Cell.Of("—"),   // [d21-1b]
                ValidationRecord.Text("<%{0}", "<{0} %", ValidationRecord.Num(Math.Max(worst * 100, 0.01), "0.00")));
            ValidationRecord.Cells("cable.break", ValidationRecord.Text("%{0} / {1} N", "{0} % / {1} N", ValidationRecord.Num(breakTheory * 100, "0.00"), ValidationRecord.Num(rope.BreakingForce, "0.00")),
                ValidationRecord.Text("%{0} / {1} N", "{0} % / {1} N", ValidationRecord.Num(strainAtBreak * 100, "0.00"), ValidationRecord.Num(brokeWith, "0.00")),
                ValidationRecord.Text("{0} / {1} N", "{0} / {1} N", ValidationRecord.Pct((strainAtBreak - breakTheory) * 100, "+0.00"), ValidationRecord.Num(brokeWith - rope.BreakingForce, "+0.00")),
                ValidationRecord.Cell.Of("—"));
            Assert.NotNull(brokeAt);
            Assert.False(unplugged, "soldered: it breaks, it does not come out");
            Assert.True(rope.Broken);
            Assert.False(brokeAt!.Attached);
            Assert.False(rope.Tether!.Enabled);
            Assert.InRange(strainAtBreak, breakTheory - 0.002, breakTheory + 0.002);
            Assert.InRange(brokeWith, rope.BreakingForce * 0.999, rope.BreakingForce * 1.001);
            Assert.True(worst < 0.01, "the pull follows the copper's curve within 1 %");
        }

        /// <summary>
        /// A plugged wire lets go where it is weakest: a 24 AWG jumper's Dupont plug comes out at 3.5 N, long before its
        /// copper (45.0 N); a 36 AWG wire on the same plug breaks first (2.8 N); soldered, the 24 AWG wire breaks at 45.0 N.
        /// </summary>
        [Theory]
        [InlineData(24, false, "unplugs")]
        [InlineData(36, false, "breaks")]
        [InlineData(24, true, "breaks")]
        public void AWireLetsGoWhereItIsWeakest(double awg, bool soldered, string expected)
        {
            var (s, w, rope) = Hang(1e5, awg, 0.2, slack: 0, soldered: soldered, gravity: false);
            w.Velocity = new Vec3(0, 0, -0.1);
            string? what = null;
            double force = 0;
            rope.Broke += (_, f) => (what, force) = ("breaks", f);
            rope.Unplugged += (_, f) => (what, force) = ("unplugs", f);
            for (int i = 0; i < 5000 && what == null; i++)
            {
                s.Step(1e-3);
                rope.Step(s, 1e-3, true);
            }

            double at = expected == "unplugs" ? rope.PullOutForce : rope.BreakingForce;
            _out.WriteLine($"{awg} AWG {(soldered ? "soldered" : "plugged")}: {what} at {force:F2} N (expected {expected} at {at:F2} N; plug {rope.PullOutForce:F1} N, copper {rope.BreakingForce:F2} N), set {rope.PlasticStrain * 100:F2} %");
            ValidationRecord.Gather("cable.weakest", awg == 24 && !soldered ? 0 : awg == 36 ? 1 : 2, 3, (E: expected, At: at, What: what ?? "", F: force), r =>   // [d21-1b]
            {
                string Tr(string w) => w == "unplugs" ? "çıkar" : w == "breaks" ? "kopar" : "—";
                ValidationRecord.Cell Line(Func<(string E, double At, string What, double F), string> word, Func<(string E, double At, string What, double F), double> n) =>
                    ValidationRecord.Cell.Of(string.Join(" / ", r.Select(x => Tr(word(x)) + " " + ValidationRecord.Num(n(x), "0.00").Tr)), string.Join(" / ", r.Select(x => word(x) + " " + ValidationRecord.Num(n(x), "0.00").En)));
                ValidationRecord.Cells("cable.weakest", Line(x => x.E, x => x.At), Line(x => x.What, x => x.F),
                    ValidationRecord.Cell.Of(r.All(x => Math.Abs(x.F - x.At) < 0.005) ? "0" : "—"), ValidationRecord.Cell.Of("—"));
            });
            Assert.Equal(expected, what);
            Assert.InRange(force, at * 0.999, at * 1.001);
        }

        /// <summary>
        /// [fis-kayma] A plug holds with 3.5 N over the 4 mm it slides: a jerk with less in it than that leaves it in, as far out as its
        /// energy goes into that force; one with more takes it out.
        /// </summary>
        [Theory]
        [InlineData(0.02, 0.5)]
        [InlineData(0.02, 0.9)]
        [InlineData(0.2, 0.3)]
        [InlineData(0.02, 1.3)]
        [InlineData(0.5, 0.3)]
        public void AJerkMovesThePlugAsFarAsItsEnergyGoes(double mass, double speed)
        {
            var (s, w, rope) = Hang(mass, 24, 0.2, slack: 0, soldered: false, gravity: false);
            w.Velocity = new Vec3(0, 0, -speed);
            for (int i = 0; i < 300; i++)
            {
                s.Step(1e-3);
                rope.Step(s, 1e-3, true);
            }

            double energy = 0.5 * mass * speed * speed, first = 0.5 * rope.CurlForce * CableRope.CurlStrain * rope.Length;   // (what straightening the wire takes)
            double slides = (energy - first) / rope.PullOutForce, slid = rope.A.Slid + rope.B.Slid;
            _out.WriteLine($"{mass * 1000:F0} g at {speed} m/s, {energy * 1000:F2} mJ: the plug slid {slid * 1000:F2} mm (its energy over the plug's hold: {slides * 1000:F2} mm)");
            bool stays = slides < CableRope.PlugTravel;
            Assert.Equal(stays, rope.A.Attached && rope.B.Attached);
            if (stays) Assert.InRange(slid, slides - 0.5 * speed * 1e-3, slides + 0.5 * speed * 1e-3);   // (within half a step's way)
        }

        /// <summary>
        /// A weight dropped onto a slack wire: it falls the slack, then the wire stops it, flowing (a snatch load). Its
        /// permanent stretch is where the work the wire took (the area under its curve) equals the weight's fall: 2 kg
        /// dropped 5 cm on 30 cm of 22 AWG stretches it 15 %, though it would hang on it with no set at all. Dropped
        /// 25 cm, the work it can take before breaking is not enough: it breaks.
        /// </summary>
        [Theory]
        [InlineData(0.05)]
        [InlineData(0.25)]
        public void AWeightDroppedOntoASlackWireIsCaughtOrBreaksIt(double drop)
        {
            const double length = 0.3, mass = 2;
            var (s, w, rope) = Hang(mass, 22, length, slack: drop / length);
            bool broke = false;
            rope.Broke += (_, _) => broke = true;
            double peak = 0;
            for (int i = 0; i < 1500 && !broke; i++)
            {
                s.Step(1e-3);
                rope.Step(s, 1e-3, true);
                peak = Math.Max(peak, rope.Pull);
            }

            // theory: the stretch e where m·g·(drop + e·L) = L·∫ pull de along the curve (steps of 1e-6)
            double work = 0, e = 0, de = 1e-6, setTheory = double.NaN;
            bool breaks = true;
            double breakAt = CableRope.CurlStrain + rope.Conductor.Elongation + (rope.BreakingForce - rope.CurlForce) / rope.CopperStiffness;
            while (e < breakAt)
            {
                work += Monotone(rope, e + de / 2) * de * length;
                e += de;
                if (work >= mass * G * (drop + e * length))
                {
                    breaks = false;
                    double pull = Monotone(rope, e);
                    setTheory = e - CableRope.CurlStrain - (pull - rope.CurlForce) / rope.CopperStiffness;
                    break;
                }
            }

            _out.WriteLine($"2 kg dropped {drop * 100:F0} cm: {(broke ? "broke" : "caught")} (theory: {(breaks ? "breaks" : "caught")}), set {rope.PlasticStrain * 100:F2} % (theory {setTheory * 100:F2} %), peak pull {peak:F1} N (the weight {mass * G:F1} N)");
            if (drop > 0.1)   // [d21-1b]
                ValidationRecord.Cells("cable.drop-breaks", breaks ? ValidationRecord.Cell.Of("kopar", "breaks") : ValidationRecord.Cell.Of("tutar", "caught"),
                    broke ? ValidationRecord.Cell.Of("kopar", "breaks") : ValidationRecord.Cell.Of("tutar", "caught"), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            else
                ValidationRecord.Cells("cable.drop-caught", new ValidationRecord.Cell(setTheory * 100, "0.00", "", percentFirst: true), new ValidationRecord.Cell(rope.PlasticStrain * 100, "0.00", "", percentFirst: true),
                    new ValidationRecord.Cell((rope.PlasticStrain - setTheory) * 100, "+0.00", "", percentFirst: true), ValidationRecord.Cell.Of("—"));
            Assert.Equal(breaks, broke);
            if (breaks) return;
            Assert.InRange(rope.PlasticStrain, setTheory * 0.95, setTheory * 1.05);
            Assert.True(peak > 1.5 * mass * G, "the snatch pulls far harder than the weight");
        }

        /// <summary>
        /// In a world: a soldered 24 AWG wire from a battery to a part dragged away with 100 N does not come out of its
        /// pads; it stretches and breaks (its copper holds 45.0 N), and its circuit opens with a cable_broken event.
        /// </summary>
        [Fact]
        public void ASolderedWireDraggedTooHardBreaksAndOpensItsCircuit()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = -0.05 });
            bat.IsStatic = true;
            var cart = w.AddComponent(lib, "motor-tt", new WorldPose { X = 0.05 });
            cart.MassKg = 0.2;
            var cable = w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = cart.Id, Pin = "A" }, 24);
            cable.Length = 0.16;
            cable.SolderedA = cable.SolderedB = true;
            var wc = WorldCompiler.Compile(w, lib, c => c.Length);
            var p = WorldPhysics.Build(w, o => new WorldBodyGeometry { Min = new Vec3(-0.03, -0.02, 0), Max = new Vec3(0.03, 0.02, 0.015), MassKg = 0.05 }, wc);
            p.AttachCables(w, c => new CablePins(new Vec3(0, 0, 0.015), new Vec3(0, 0, 0.03)), 200);
            var body = p.Scene.FindBody(cart.Id)!;
            var rope = p.RopeOf(cable.Id)!;
            PhysicsEvent? ev = null;
            double peak = 0;
            for (int i = 0; i < 3000 && ev == null; i++)
            {
                body.AddForce(new Vec3(100, 0, 0));
                p.Advance(1e-3, null);
                peak = Math.Max(peak, Math.Max(rope.A.Tension, rope.B.Tension));
                ev = p.DrainEvents().FirstOrDefault(e => e.Code == EventCodes.CableBroken);
            }

            var wire = wc.CableDevices[cable.Id];
            _out.WriteLine($"peak {peak:F1} N (copper {rope.BreakingForce:F1} N, plug {rope.PullOutForce:F1} N); {ev?.Message}; {ev?.English}; wire {wire.Resistance:G3} Ω");
            ValidationRecord.Cells("cable.world", ValidationRecord.Text("{0} N, açık", "{0} N, open", ValidationRecord.Num(rope.BreakingForce, "0.0")),   // [d21-1b]
                ValidationRecord.Text("{0} N, {1} Ω", "{0} N, {1} Ω", ValidationRecord.Num(peak, "0.0"), ValidationRecord.Sci(wire.Resistance)), ValidationRecord.Cell.Of("—"), ValidationRecord.Cell.Of("—"));
            Assert.NotNull(ev);
            Assert.True(p.CableBroken(cable.Id));
            Assert.True(wire.Resistance > 1e9, "the broken wire no longer conducts");
            Assert.InRange(peak, rope.BreakingForce * 0.97, rope.BreakingForce * 1.05);
        }
    }
}
