using System;
using System.Linq;
using RobotTwin.CoreSim.Fluids;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [boru-agi] Pipe networks against their closed forms: a laminar pipe is Hagen–Poiseuille, a turbulent one Swamee–Jain's
    /// explicit discharge, a pump against a valve meets where its curve crosses the valve's, identical pipes in parallel
    /// share the flow, a valve's characteristic is its Kv at its opening, and every junction of a looped network balances.
    /// </summary>
    public class PipeNetworkTests
    {
        private readonly ITestOutputHelper _out;

        public PipeNetworkTests(ITestOutputHelper output) => _out = output;

        /// <summary>Oil (ν 1e-4 m²/s) through 10 m of 10 mm pipe under a 1 m head: Re ≈ 3, Q = π·D⁴·ρ·g·Δh/(128·μ·L).</summary>
        [Fact]
        public void ALaminarPipeIsHagenPoiseuille()
        {
            var net = new PipeNetwork { Density = 870, Viscosity = 0.087 };
            int a = net.AddReservoir("A", 1), b = net.AddReservoir("B", 0);
            int j = net.AddJunction("J");
            net.AddPipe("1", a, j, 5, 0.01);
            net.AddPipe("2", j, b, 5, 0.01);
            Assert.True(net.Solve());
            double q = net.Links[0].Flow, hp = Math.PI * Math.Pow(0.01, 4) * 870 * 9.81 * 1 / (128 * 0.087 * 10);
            _out.WriteLine($"Q {q * 1e6:F4} mL/s (Hagen–Poiseuille {hp * 1e6:F4}), Re {net.Links[0].Reynolds:F1}, the middle at {net.Nodes[j].Head:F6} m");
            Assert.InRange(q, hp * (1 - 1e-6), hp * (1 + 1e-6));
            Assert.InRange(net.Nodes[j].Head, 0.5 - 1e-6, 0.5 + 1e-6);
        }

        /// <summary>
        /// Water through 100 m of 50 mm steel pipe (ε 0.045 mm) under a 10 m head: Swamee and Jain's explicit discharge
        /// Q = −0.965·D²·√(g·D·h/L)·ln(ε/(3.7D) + 1.784ν/(D·√(g·D·h/L))), within 2 % of Colebrook's (their stated accuracy).
        /// </summary>
        [Fact]
        public void ATurbulentPipeIsSwameeJainsDischarge()
        {
            var net = new PipeNetwork();
            int a = net.AddReservoir("A", 10), b = net.AddReservoir("B", 0);
            net.AddPipe("1", a, b, 100, 0.05, 4.5e-5);
            Assert.True(net.Solve());
            double nu = net.Viscosity / net.Density, s = Math.Sqrt(9.81 * 0.05 * 10 / 100);
            double sj = -0.965 * 0.05 * 0.05 * s * Math.Log(4.5e-5 / (3.7 * 0.05) + 1.784 * nu / (0.05 * s));
            var l = net.Links[0];
            _out.WriteLine($"Q {l.Flow * 1000:F3} L/s (Swamee–Jain {sj * 1000:F3}), Re {l.Reynolds:F0}, f {l.Friction:F5}");
            ValidationRecord.Row("pipe.turbulent", sj * 1000, l.Flow * 1000, "L/s", 3, 2);
            Assert.InRange(l.Flow, sj * 0.98, sj * 1.02);
            Assert.True(l.Reynolds > 4000, "turbulent");
        }

        /// <summary>
        /// A pump (shut-off 20 m, free flow 10 L/s) lifting 5 m through a valve (Kvs 20 m³/h, open): the valve's loss is k·Q²
        /// and the pump gives H0 − c·Q², so Q = √((H0 − Δz)/(c + k)); at half speed the affinity laws quarter its head.
        /// </summary>
        [Fact]
        public void APumpMeetsItsValveWhereTheirCurvesCross()
        {
            foreach (var speed in new[] { 1.0, 0.7 })
            {
                var net = new PipeNetwork();
                int low = net.AddReservoir("low", 0), high = net.AddReservoir("high", 5);
                int j = net.AddJunction("J");
                net.AddPump("P", low, j, 20, 0.01, speed);
                var v = net.AddValve("V", j, high, 20);
                Assert.True(net.Solve());
                double h0 = 20 * speed * speed, qmax = 0.01 * speed, c = h0 / (qmax * qmax);
                double k = 1e5 / (998.2 * 9.81) * 0.9982 * Math.Pow(3600 / 20.0, 2);   // Δp(bar) = SG·(Q·3600/Kv)², as head
                double expect = Math.Sqrt((h0 - 5) / (c + k));
                _out.WriteLine($"speed {speed}: Q {v.Flow * 1000:F4} L/s (closed form {expect * 1000:F4}), pump outlet head {net.Nodes[j].Head:F3} m");
                Assert.InRange(v.Flow, expect * (1 - 1e-6), expect * (1 + 1e-6));
            }

            // too slow to lift it: the check valve holds the water back
            var weak = new PipeNetwork();
            int lo2 = weak.AddReservoir("low", 0), hi2 = weak.AddReservoir("high", 5);
            int j2 = weak.AddJunction("J");
            weak.AddPump("P", lo2, j2, 20, 0.01, 0.4);   // 3.2 m at shut-off
            weak.AddValve("V", j2, hi2, 20);
            weak.Solve();
            Assert.InRange(weak.Links[0].Flow, -1e-9, 1e-9);
        }

        [Fact]
        public void AValvesCharacteristicIsItsKvAtItsOpening()
        {
            var v = new PipeNetwork.Link { Kind = PipeNetwork.LinkKind.Valve, Kvs = 40, Opening = 0.5 };
            v.Characteristic = PipeNetwork.ValveCharacteristic.Linear;
            Assert.Equal(20, PipeNetwork.KvAt(v), 9);
            v.Characteristic = PipeNetwork.ValveCharacteristic.EqualPercentage;
            Assert.Equal(40 * Math.Pow(50, -0.5), PipeNetwork.KvAt(v), 9);
            v.Characteristic = PipeNetwork.ValveCharacteristic.QuickOpening;
            Assert.Equal(40 * Math.Sqrt(0.5), PipeNetwork.KvAt(v), 9);
            v.Opening = 0;
            Assert.Equal(0, PipeNetwork.KvAt(v));
            // a valve alone between two heads: Q = Kv·√(Δp/SG), its definition
            var net = new PipeNetwork();
            int a = net.AddReservoir("A", 10.2), b = net.AddReservoir("B", 0);
            var valve = net.AddValve("V", a, b, 10);
            Assert.True(net.Solve());
            double dpBar = 998.2 * 9.81 * 10.2 / 1e5;
            Assert.InRange(valve.Flow * 3600, 10 * Math.Sqrt(dpBar / 0.9982) * (1 - 1e-6), 10 * Math.Sqrt(dpBar / 0.9982) * (1 + 1e-6));
        }

        /// <summary>
        /// A looped network: two reservoirs feed a ring of four junctions with demands, crossed by a fifth pipe. Each
        /// junction's inflow is its demand to a micro-litre a second, identical parallel pipes share alike, and the head losses
        /// round each loop add up to nought (Kirchhoff's second law for pipes).
        /// </summary>
        [Fact]
        public void ALoopedNetworkBalancesAtEveryJunctionAndRoundEveryLoop()
        {
            var net = new PipeNetwork();
            int r1 = net.AddReservoir("R1", 30), r2 = net.AddReservoir("R2", 25);
            int a = net.AddJunction("A", 0, 0.004), b = net.AddJunction("B", 0, 0.006), c = net.AddJunction("C", 0, 0.003), d = net.AddJunction("D", 0, 0.005);
            net.AddPipe("R1A", r1, a, 300, 0.1, 4.5e-5);
            net.AddPipe("R2C", r2, c, 400, 0.08, 4.5e-5);
            net.AddPipe("AB", a, b, 200, 0.08, 4.5e-5);
            net.AddPipe("BC", b, c, 250, 0.08, 4.5e-5);
            net.AddPipe("CD", c, d, 200, 0.06, 4.5e-5);
            net.AddPipe("DA", d, a, 250, 0.08, 4.5e-5);
            net.AddPipe("AC", a, c, 350, 0.05, 4.5e-5);
            net.AddPipe("BD1", b, d, 150, 0.04, 4.5e-5);
            net.AddPipe("BD2", b, d, 150, 0.04, 4.5e-5);
            Assert.True(net.Solve());
            foreach (var l in net.Links) _out.WriteLine($"{l.Name}: {l.Flow * 1000:F3} L/s, loss {l.HeadLoss:F3} m");
            for (int i = 0; i < net.Nodes.Count; i++)
            {
                if (net.Nodes[i].FixedHead != null) continue;
                double inflow = net.Links.Where(l => l.To == i).Sum(l => l.Flow) - net.Links.Where(l => l.From == i).Sum(l => l.Flow);
                Assert.InRange(inflow - net.Nodes[i].Demand, -1e-9, 1e-9);
            }

            double Loss(string name) => net.Links.Single(l => l.Name == name).HeadLoss;
            Assert.InRange(Loss("AB") + Loss("BC") - Loss("AC"), -1e-9, 1e-9);
            Assert.InRange(Loss("AC") + Loss("CD") + Loss("DA"), -1e-9, 1e-9);
            Assert.InRange(net.Links.Single(l => l.Name == "BD1").Flow - net.Links.Single(l => l.Name == "BD2").Flow, -1e-12, 1e-12);
            double fed = net.Links.Single(l => l.Name == "R1A").Flow + net.Links.Single(l => l.Name == "R2C").Flow;
            Assert.InRange(fed, 0.018 - 1e-9, 0.018 + 1e-9);   // what the reservoirs give is what the junctions take
        }
    }
}
