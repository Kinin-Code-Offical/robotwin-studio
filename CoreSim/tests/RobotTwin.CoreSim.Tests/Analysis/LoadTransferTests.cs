using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [analysis] The forces the physics hands the stress solver, against an analytical case (YOL_HARITASI d5-3): a 200 × 20 ×
    /// 5 mm steel bar welded to a fixed block at one end, a 0.5 kg block welded to its other end (welded parts are one rigid
    /// body: the tip's weight reaches the bar through its mass, not a joint force). The render records the wall weld's force
    /// and moment on the bar; with its own weight and the inertia balance they must hold it as a cantilever does. The weld's
    /// load enters the part over its root (a distributing coupling): as two forces 10 mm apart it read 136 % over the
    /// root's beam-theory stress in T10 elements.
    /// </summary>
    public class LoadTransferTests
    {
        private readonly ITestOutputHelper _out;

        public LoadTransferTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("beam")]
        [InlineData("tet")]
        public void AWeldedCantileverCarriesItsTipMassAsBeamTheorySays(string method)
        {
            const double L = 0.2, b = 0.02, h = 0.005, tip = 0.5, a = 0.02;   // bar, the tip block's side
            var w = new WorldDocument();
            var wall = w.AddBody("box", 0.05, 0.05, 0.1, new WorldPose { X = 0, Z = 0 }, "steel");
            wall.IsStatic = true;
            var bar = w.AddBody("box", L, b, h, new WorldPose { X = 0.025 + L / 2, Z = 0.08 }, "steel");
            var end = w.AddBody("box", a, a, a, new WorldPose { X = 0.025 + L + a / 2, Z = 0.08 + h / 2 - a / 2 }, "steel");
            end.MassKg = tip;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = wall.Id, AnchorX = 0.025, AnchorZ = 0.08 + h / 2 });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = end.Id, ObjectB = bar.Id, AnchorX = 0.025 + L, AnchorZ = 0.08 + h / 2 });
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom, Duration = 0.3, OutputRate = 200, Accuracy = AccuracyPreset.Fine, Firmware = false,
                Stress = true, StressObjects = { bar.Id }, StressInstants = 3, StressTargetCells = 700, StressMethod = method
            };
            var r = AnalysisRun.Run(w, s);
            var st = r.Stress.Single();
            foreach (var n in st.Notes) _out.WriteLine("  " + n);

            // what the physics handed over: the weld at the wall carries the bar's and the tip's weight
            double barMass = 7850 * L * b * h, g = 9.81;
            var last = r.Loads[bar.Id].Last();
            var held = last.Loads.Where(l => l.Kind == LoadSample.KindJoint && l.Point.X < 0.03).Aggregate(Vec3.Zero, (acc, l) => acc + l.Force);
            double weight = (barMass + tip) * g;

            // the cantilever: at the root M = m_bar g L/2 + m_tip g (L + a/2), σ = M (h/2) / I
            double I = b * h * h * h / 12, M = barMass * g * L / 2 + tip * g * (L + a / 2), sigma = M * (h / 2) / I;
            var frame = st.Frames.Last();
            _out.WriteLine($"{method}: the wall's weld holds {held.Z:F3} N up (bar and tip weigh {weight:F3} N), " +
                           $"root stress {frame.MaxVonMises / 1e6:F2} MPa, beam theory {sigma / 1e6:F2} MPa ({(frame.MaxVonMises / sigma - 1) * 100:+0.0;-0.0} %)");
            ValidationRecord.Gather("fem.load-transfer", method == "tet" ? 0 : 1, 2, (Held: held.Z, W: weight, S: frame.MaxVonMises, Sig: sigma), r =>   // [d21-1b] T10, then the beam
                ValidationRecord.Cells("fem.load-transfer",
                    ValidationRecord.Text("{0} N / {1} MPa", "{0} N / {1} MPa", ValidationRecord.Num(r[0].W, "0.000"), ValidationRecord.Num(r[0].Sig / 1e6, "0.00")),
                    ValidationRecord.Text("{0} N / {1}; {2} MPa", "{0} N / {1}; {2} MPa", ValidationRecord.Num(r[1].Held, "0.000"), ValidationRecord.Num(r[0].S / 1e6, "0.00"), ValidationRecord.Num(r[1].S / 1e6, "0.00")),
                    ValidationRecord.Text("{0} / {1}; {2} MPa", "{0} / {1}; {2} MPa", ValidationRecord.Num(r[1].Held - r[1].W, "+0.000"), ValidationRecord.Num((r[0].S - r[0].Sig) / 1e6, "+0.00"),
                        ValidationRecord.Num((r[1].S - r[1].Sig) / 1e6, "+0.00")),
                    ValidationRecord.Text("{0} / {1} %; {2} %", "{0} / {1} %; {2} %", ValidationRecord.Num((r[1].Held / r[1].W - 1) * 100, "+0.0"), ValidationRecord.Num((r[0].S / r[0].Sig - 1) * 100, "+0.0"),
                        ValidationRecord.Num((r[1].S / r[1].Sig - 1) * 100, "+0.0"))));
            Assert.InRange(held.Z / weight, 0.98, 1.02);
            Assert.InRange(frame.MaxVonMises / sigma, method == "beam" ? 0.98 : 0.9, method == "beam" ? 1.02 : 1.1);
        }
    }
}
