using System;
using System.Collections.Generic;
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
    /// [hf-lab] The books of random worlds: bodies dropped on floors and ramps, and hinged chains and roped weights let go. What
    /// the energy ledger cannot account for stays under 2 % of what flowed and what could have swung (a chain whipping round; most leave far less), the momentum ledger's
    /// under its arithmetic, and whatever touches has its edge in the interaction graph.
    /// <para>
    /// [eklem-defteri] The chains found it: a joint's two anchors were set against each other with the speeds the substep began
    /// with at the arms it ended with, so a fast link's seemed to part at ω²·r·h, and the ledger booked the joint for a stop
    /// that never was (1.26 J of a chain that had lost 0.26 J).
    /// </para>
    /// </summary>
    public class RandomLabBooksTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabBooksTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("dropped")]
        [InlineData("linked")]
        public void RandomWorldsCloseTheirBooks(string family)
        {
            double worstE = 0, worstP = 0, worstL = 0;
            int worstSeed = -1, touched = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var w = family == "dropped" ? RandomLabTests.Make(seed) : RandomLabTests.MakeLinked(seed, out _, out _, out _);
                var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                p.EnergyBalance();
                p.MomentumBalance();
                var contacts = new List<ContactSample>();
                for (int i = 0; i < 2000; i++)
                {
                    p.Advance(1e-3, null);
                    if (i % 100 != 0) continue;
                    contacts.Clear();
                    p.Scene.CopyContacts(contacts);
                    if (contacts.Count == 0) continue;
                    var edges = p.Graph().Edges.Where(e => e.Kind == InteractionKind.Contact).Select(e => (e.A, e.B)).ToHashSet();
                    foreach (var c in contacts)
                    {
                        string a = ((WorldObject)c.A.Tag!).Id, b = c.B == null ? InteractionGraph.World : ((WorldObject)c.B.Tag!).Id;
                        Assert.True(edges.Contains((a, b)) || edges.Contains((b, a)), $"seed {seed}: {a} touches {b} with no edge");
                        touched++;
                    }
                }

                double swing = w.Objects.Where(o => !o.IsStatic).SelectMany(o => p.BodiesOf(o.Id)).Sum(b => b.Mass) * 9.81 * 0.1;
                double open = p.EnergyBalance().Max(l => Math.Abs(l.Unaccounted)) / (p.Energy.TotalFlow + swing);
                var m = p.MomentumBalance();
                if (open > worstE) (worstE, worstSeed) = (open, seed);
                worstP = Math.Max(worstP, m.UnaccountedLinear.Length / Math.Max(1e-9, m.TotalLinear));
                worstL = Math.Max(worstL, m.UnaccountedAngular.Length / Math.Max(1e-9, m.TotalAngular));
            }

            _out.WriteLine($"{family}: energy open by {worstE:P3} at most (seed {worstSeed}), momentum {worstP:E1}, angular momentum {worstL:E1}; {touched} contacts in the graph");
            Assert.True(worstE < 0.02, $"seed {worstSeed}: energy open by {worstE:P2}");
            Assert.True(worstP < 1e-10, $"momentum {worstP:E2}");
            Assert.True(worstL < 2e-3, $"angular momentum {worstL:E2}");
        }
    }
}
