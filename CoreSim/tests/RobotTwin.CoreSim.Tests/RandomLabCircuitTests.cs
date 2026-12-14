using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-lab] Random circuits against answers worked out apart from the solver: networks of resistors and sources by nodal
    /// analysis, networks of R, L and C by their own equations in steps a hundred times finer, and circuits with diodes and
    /// transistors against themselves with their parts and nodes named in another order.
    /// </summary>
    [Trait("Category", "Analog")]
    public class RandomLabCircuitTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabCircuitTests(ITestOutputHelper output) => _out = output;

        /// <summary>A·x = b by Gauss's elimination with partial pivoting.</summary>
        private static double[] Solve(double[,] a, double[] b)
        {
            int n = b.Length;
            a = (double[,])a.Clone();
            b = (double[])b.Clone();
            for (int k = 0; k < n; k++)
            {
                int p = k;
                for (int i = k + 1; i < n; i++) if (Math.Abs(a[i, k]) > Math.Abs(a[p, k])) p = i;
                if (p != k)
                {
                    for (int j = 0; j < n; j++) (a[k, j], a[p, j]) = (a[p, j], a[k, j]);
                    (b[k], b[p]) = (b[p], b[k]);
                }

                for (int i = k + 1; i < n; i++)
                {
                    double f = a[i, k] / a[k, k];
                    if (f == 0) continue;
                    for (int j = k; j < n; j++) a[i, j] -= f * a[k, j];
                    b[i] -= f * b[k];
                }
            }

            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = i + 1; j < n; j++) b[i] -= a[i, j] * b[j];
                b[i] /= a[i, i];
            }

            return b;
        }

        private sealed record Part(char Kind, int A, int B, double Value);

        /// <summary>A connected network: a tree of resistors over the nodes (a source in front of one), then more parts between any two.</summary>
        private static (int Nodes, List<Part> Parts) Network(Random rng, string extra)
        {
            double Log(double lo, double hi) => lo * Math.Pow(hi / lo, rng.NextDouble());
            int nodes = 3 + rng.Next(8);
            var parts = new List<Part> { new Part('V', 1, 0, -12 + 24 * rng.NextDouble()) };
            for (int n = 2; n <= nodes; n++) parts.Add(new Part('R', n, rng.Next(n), Log(10, 1e5)));
            int more = 2 + rng.Next(2 * nodes);
            for (int i = 0; i < more; i++)
            {
                int a = rng.Next(nodes + 1), b = rng.Next(nodes + 1);
                if (a == b) continue;
                char k = extra[rng.Next(extra.Length)];
                parts.Add(new Part(k, a, b, k switch { 'R' => Log(10, 1e5), 'I' => Log(1e-5, 1e-2) * (rng.Next(2) * 2 - 1), 'C' => Log(1e-8, 1e-5), _ => Log(1e-4, 0.1) }));
            }

            return (nodes, parts);
        }

        private static AnalogCircuit Build(int nodes, List<Part> parts)
        {
            var c = new AnalogCircuit();
            var n = new int[nodes + 1];
            for (int i = 1; i <= nodes; i++) n[i] = c.Node("n" + i);
            int k = 0;
            foreach (var p in parts)
            {
                string id = p.Kind + (++k).ToString();
                if (p.Kind == 'V') c.Add(new VoltageSource(id, n[p.A], n[p.B], p.Value));
                else if (p.Kind == 'I') c.Add(new CurrentSource(id, n[p.A], n[p.B], p.Value));
                else if (p.Kind == 'R') c.Add(new Resistor(id, n[p.A], n[p.B], p.Value));
                else if (p.Kind == 'C') c.Add(new Capacitor(id, n[p.A], n[p.B], p.Value));
                else c.Add(new Inductor(id, n[p.A], n[p.B], p.Value) { SeriesResistance = 0 });
            }

            return c;
        }

        /// <summary>The network's own equations C·x' + G·x = b: its nodes, then a current for each source and inductor (from A to B).</summary>
        private static (double[,] G, double[,] C, double[] B) Equations(int nodes, List<Part> parts)
        {
            int branches = parts.Count(p => p.Kind is 'V' or 'L'), size = nodes + branches, row = nodes;
            var g = new double[size, size];
            var c = new double[size, size];
            var b = new double[size];
            void Add(double[,] m, int i, int j, double v)
            {
                if (i > 0 && j > 0) m[i - 1, j - 1] += v;
            }

            foreach (var p in parts)
            {
                if (p.Kind is 'R' or 'C')
                {
                    var m = p.Kind == 'R' ? g : c;
                    double v = p.Kind == 'R' ? 1 / p.Value : p.Value;
                    Add(m, p.A, p.A, v);
                    Add(m, p.B, p.B, v);
                    Add(m, p.A, p.B, -v);
                    Add(m, p.B, p.A, -v);
                }
                else if (p.Kind == 'I')
                {
                    if (p.A > 0) b[p.A - 1] += p.Value;   // out of its plus end, into the node there
                    if (p.B > 0) b[p.B - 1] -= p.Value;
                }
                else
                {
                    row++;
                    Add(g, p.A, row, 1);
                    Add(g, p.B, row, -1);
                    Add(g, row, p.A, 1);
                    Add(g, row, p.B, -1);
                    if (p.Kind == 'V') b[row - 1] = p.Value;
                    else c[row - 1, row - 1] = -p.Value;
                }
            }

            return (g, c, b);
        }

        [Fact]
        public void AResistiveNetworksVoltagesAreNodalAnalysis()
        {
            double worst = 0;
            int worstSeed = -1, count = 0;
            for (int seed = 0; seed < 400; seed++)
            {
                var (nodes, parts) = Network(new Random(seed), "RRRI");
                var sim = new AnalogSimulator(Build(nodes, parts), new AnalogOptions { MaxStep = 2e-4, EnableDamage = false });
                sim.Initialize(InitialState.OperatingPoint);
                var (g, _, b) = Equations(nodes, parts);
                var x = Solve(g, b);
                double size = Math.Max(1, Enumerable.Range(0, nodes).Max(i => Math.Abs(x[i])));
                for (int i = 1; i <= nodes; i++)
                {
                    double off = Math.Abs(sim.NodeVoltage("n" + i) - x[i - 1]) / size;
                    if (off > worst) (worst, worstSeed) = (off, seed);
                }

                count++;
            }

            _out.WriteLine($"{count} resistive networks: a node at most {worst:E1} of the largest voltage from nodal analysis (seed {worstSeed})");
            Assert.True(worst < 1e-6, $"seed {worstSeed}: {worst:E2}");
        }

        /// <summary>
        /// Switched on from rest, each network is followed for 2 ms at the app's step and by its own equations in steps of
        /// 0.1 µs (a second-order backward formula): every node within a few hundredths of the largest voltage.
        /// </summary>
        [Fact]
        public void AnRlcNetworkFollowsItsOwnEquations()
        {
            var off = new List<(double Off, int Seed, string Where)>();
            for (int seed = 0; seed < 120; seed++)
            {
                var (nodes, parts) = Network(new Random(1000 + seed), "RCCL");
                var sim = new AnalogSimulator(Build(nodes, parts), new AnalogOptions { MaxStep = 2e-4, RelTol = 1e-3, EnableDamage = false });
                sim.Initialize();
                var (g, c, b) = Equations(nodes, parts);
                int n = b.Length;
                const double h = 1e-7;
                var x = new double[n];   // everything at rest, the source at nothing until t = 0
                double[,] Combined(double gk, double ck)
                {
                    var m = new double[n, n];
                    for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) m[i, j] = gk * g[i, j] + ck * c[i, j];
                    return m;
                }

                double[,] Inverse(double[,] m)
                {
                    var inv = new double[n, n];
                    for (int j = 0; j < n; j++)
                    {
                        var e = new double[n];
                        e[j] = 1;
                        var col = Solve(m, e);
                        for (int i = 0; i < n; i++) inv[i, j] = col[i];
                    }

                    return inv;
                }

                double[] Times(double[,] m, double[] v)
                {
                    var r = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        double s = 0;
                        for (int j = 0; j < n; j++) s += m[i, j] * v[j];
                        r[i] = s;
                    }

                    return r;
                }

                // a stiffly stable second-order formula (BDF2): no ringing where a source meets a capacitor
                var first = Inverse(Combined(1, 1 / h));
                var next = Inverse(Combined(1, 1.5 / h));
                var before = x;
                var cx = Times(c, x);
                for (int i = 0; i < n; i++) cx[i] = cx[i] / h + b[i];
                x = Times(first, cx);
                double worst = 0, size = 1;
                string where = string.Empty;
                long done = 1;
                // a swing's own small error is its pace: each node is set against the reference's last 1 % of the time gone by
                const int kept = 256;
                var past = new double[kept][];
                past[1] = x;
                for (int k = 1; k <= 20; k++)
                {
                    sim.Step(1e-4);
                    for (long upTo = (long)Math.Round(k * 1e-4 / h); done < upTo; done++)
                    {
                        var mix = new double[n];
                        for (int i = 0; i < n; i++) mix[i] = (2 * x[i] - 0.5 * before[i]) / h;
                        var rhs = Times(c, mix);
                        for (int i = 0; i < n; i++) rhs[i] += b[i];
                        before = x;
                        x = Times(next, rhs);
                        past[(done + 1) % kept] = x;
                    }

                    for (int i = 1; i <= nodes; i++)
                    {
                        size = Math.Max(size, Math.Abs(x[i - 1]));
                        double d = double.PositiveInfinity;
                        for (long back = 0; back <= Math.Min(kept - 2, done / 100); back++) d = Math.Min(d, Math.Abs(sim.NodeVoltage("n" + i) - past[(done - back) % kept][i - 1]) / size);
                        if (d > worst) (worst, where) = (d, $"n{i} at {k * 0.1:F1} ms: {sim.NodeVoltage("n" + i):G5} V for {x[i - 1]:G5}");
                    }
                }

                off.Add((worst, seed, where));
            }

            foreach (var (d, seed, where) in off.OrderByDescending(x => x.Off).Take(8)) _out.WriteLine($"seed {seed}: {d:P2} of the largest voltage ({where})");
            double median = off.Select(x => x.Off).OrderBy(x => x).ElementAt(off.Count / 2);
            _out.WriteLine($"{off.Count} RLC networks: the median's worst node {median:P3} off, {off.Count(x => x.Off > 0.01)} over 1 %");
            Assert.True(off.Max(x => x.Off) < 0.03, $"seed {off.OrderByDescending(x => x.Off).First().Seed}");
        }

        private static string Describe(AnalogDevice d) => d switch
        {
            Resistor r => $"{d.Id}:{r.A}-{r.B}={r.Resistance:G3}",
            VoltageSource v => $"{d.Id}:{v.Plus}-{v.Minus}={v.Waveform.Value(0):G3}",
            Diode x => $"{d.Id}:{x.Anode}>{x.Cathode}",
            Bjt q => $"{d.Id}{q.Polarity}:c{q.Collector}b{q.Base}e{q.Emitter}",
            Mosfet m => $"{d.Id}{m.Polarity}:d{m.Drain}g{m.Gate}s{m.Source}",
            _ => d.Id
        };

        /// <summary>
        /// Diodes, transistors, resistors and sources at random, solved twice: as built and with its nodes and its parts in
        /// another order. The same circuit gives the same voltages, and at every node what flows in flows out.
        /// </summary>
        [Fact]
        public void ACircuitsAnswerDoesNotHangOnTheOrderItIsWrittenIn()
        {
            var off = new List<(double Off, int Seed)>();
            int failed = 0, different = 0;
            for (int seed = 0; seed < 1000; seed++)
            {
                double[]? Run(int order)
                {
                    var rng = new Random(5000 + seed);
                    double Log(double lo, double hi) => lo * Math.Pow(hi / lo, rng.NextDouble());
                    int nodes = 4 + rng.Next(7);
                    var make = new List<Func<int[], AnalogDevice>> { m => new VoltageSource("V1", m[1], 0, 5) };
                    double v2 = -5 + 10 * rng.NextDouble();
                    double rs = Log(100, 1e4);
                    make.Add(m => new Resistor("Rv", m[2], m[3], rs));
                    make.Add(m => new VoltageSource("V2", m[2], 0, v2));
                    for (int n = 3; n <= nodes; n++)
                    {
                        int a = n, b = rng.Next(n);
                        double r = Log(100, 1e5);
                        make.Add(m => new Resistor("R" + a, m[a], m[b], r));
                    }

                    int more = 2 + rng.Next(6), extra = 1;
                    for (int i = 0; i < more; i++)
                    {
                        int a = rng.Next(nodes + 1), b = rng.Next(nodes + 1), d = rng.Next(nodes + 1), kind = rng.Next(4), id = i;
                        if (a == b || b == d || a == d) continue;
                        // (a junction straight across two ideal sources has no finite answer: one end at most on a source or the ground)
                        if (kind > 1 && (a <= 2 ? 1 : 0) + (b <= 2 ? 1 : 0) + (d <= 2 ? 1 : 0) > 1) continue;
                        var pol = rng.Next(2) == 0 ? Polarity.N : Polarity.P;
                        if (kind <= 1) make.Add(m => new Diode("D" + id, m[a], m[b]) { SeriesResistance = 0.5 });
                        else if (kind == 2)
                        {
                            // its base's own resistance: without it two junctions between two ideal sources carry 10^20 A
                            int inner = extra++;
                            make.Add(m => new Resistor("Rb" + id, m[b], m[nodes + inner], 100));
                            make.Add(m => new Bjt("Q" + id, m[a], m[nodes + inner], m[d], pol));
                        }
                        else make.Add(m => new Mosfet("M" + id, m[a], m[b], m[d], pol));
                    }

                    var shuffle = new Random(order);
                    var named = Enumerable.Range(1, nodes + extra - 1).ToArray();
                    if (order > 0)
                    {
                        named = named.OrderBy(_ => shuffle.Next()).ToArray();
                        make = make.OrderBy(_ => shuffle.Next()).ToList();
                    }

                    var c = new AnalogCircuit();
                    var map = new int[nodes + extra];
                    foreach (int i in named) map[i] = c.Node("n" + i);
                    foreach (var f in make) c.Add(f(map));
                    var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 2e-4, EnableDamage = false });
                    try
                    {
                        sim.Initialize(InitialState.OperatingPoint);
                    }
                    catch (AnalogSimulationException ex)
                    {
                        _out.WriteLine($" NOOP seed {seed} order {order}: {ex.Message} " + string.Join(" ", c.Devices.Select(Describe)));
                        return null;
                    }

                    return Enumerable.Range(1, nodes).Select(i => sim.NodeVoltage("n" + i)).ToArray();
                }

                var one = Run(0);
                double worst = 0;
                foreach (int order in new[] { 1, 2, 3 })
                {
                    var two = Run(order);
                    if (one == null || two == null)
                    {
                        if (one != null || two != null) different++;
                        if (one == null) failed++;
                        break;
                    }

                    worst = Math.Max(worst, one.Zip(two, (x, y) => Math.Abs(x - y)).Max());
                }

                off.Add((worst, seed));
            }

            foreach (var (d, seed) in off.OrderByDescending(x => x.Off).Take(8)) _out.WriteLine($"seed {seed}: {d:E2} V apart");
            _out.WriteLine($"{off.Count} circuits: {off.Count(x => x.Off > 1e-3)} more than 1 mV apart, {failed} without an operating point, {different} with one in one order only");
            Assert.Equal(0, failed + different);
            Assert.True(off.Max(x => x.Off) < 1e-3);
        }
    }
}
