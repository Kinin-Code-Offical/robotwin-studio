using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Fluids
{
    /// <summary>
    /// [boru-agi] A network of pipes, pumps and valves carrying a liquid between reservoirs and junctions, solved for its
    /// steady flows and heads. A reservoir holds its head (m of the liquid); a junction takes or gives its demand (m³/s out).
    /// Each link's flow is the exact inverse of its head loss for the head difference across it, and the junctions' heads are
    /// found by Newton's method on continuity (every junction's inflow equals its demand):
    /// <list type="bullet">
    /// <item>a pipe: Darcy–Weisbach, h = (f·L/D + ΣK)·v²/(2g), f from Colebrook–White (64/Re under Re 2000, the two blended
    /// to Re 4000);</item>
    /// <item>a pump: its head curve H(Q) = H0 − c·Q² through its shut-off head and its free flow, at a speed by the
    /// affinity laws (H0·n², free flow·n), with a check valve (no flow back through it);</item>
    /// <item>a valve: Q = Kv·√(Δp / SG) (Q in m³/h, Δp in bar), Kv at its opening by its characteristic: linear x·Kvs,
    /// equal-percentage Kvs·R^(x − 1) (R its rangeability, 50) or quick-opening √x·Kvs; shut, nothing.</item>
    /// </list>
    /// </summary>
    public sealed class PipeNetwork
    {
        public sealed class Node
        {
            public string Name { get; set; } = string.Empty;
            /// <summary>Fixed head (m): a reservoir. Null: a junction.</summary>
            public double? FixedHead { get; set; }
            /// <summary>A junction's demand (m³/s leaving the network there; negative feeds it).</summary>
            public double Demand { get; set; }
            /// <summary>Its elevation (m), for its pressure: p = ρ·g·(head − elevation).</summary>
            public double Elevation { get; set; }
            /// <summary>Solved: its head (m) and pressure (Pa above the atmosphere).</summary>
            public double Head { get; internal set; }
            public double Pressure { get; internal set; }
        }

        public enum LinkKind { Pipe, Pump, Valve }

        public enum ValveCharacteristic { Linear, EqualPercentage, QuickOpening }

        public sealed class Link
        {
            public string Name { get; set; } = string.Empty;
            public LinkKind Kind { get; set; }
            public int From { get; set; }
            public int To { get; set; }
            /// <summary>Pipe: length (m), inner diameter (m), wall roughness (m), the sum of its fittings' loss coefficients.</summary>
            public double Length { get; set; }
            public double Diameter { get; set; }
            public double Roughness { get; set; } = 1.5e-6;
            public double MinorLoss { get; set; }
            /// <summary>Pump: shut-off head (m) and free-flow (m³/s) at full speed, and its speed (1 = full).</summary>
            public double ShutoffHead { get; set; }
            public double FreeFlow { get; set; }
            public double Speed { get; set; } = 1;
            /// <summary>Valve: Kvs (m³/h at 1 bar fully open), its characteristic, rangeability and opening (0–1).</summary>
            public double Kvs { get; set; }
            public ValveCharacteristic Characteristic { get; set; } = ValveCharacteristic.Linear;
            public double Rangeability { get; set; } = 50;
            public double Opening { get; set; } = 1;
            /// <summary>Solved: its flow (m³/s, From → To), its head loss (m, From − To: negative across a pump that lifts), the Reynolds number and friction factor in a pipe.</summary>
            public double Flow { get; internal set; }
            public double HeadLoss { get; internal set; }
            public double Reynolds { get; internal set; }
            public double Friction { get; internal set; }
        }

        public List<Node> Nodes { get; } = new List<Node>();
        public List<Link> Links { get; } = new List<Link>();

        /// <summary>The liquid: density (kg/m³) and dynamic viscosity (Pa·s); water at 20 °C by default.</summary>
        public double Density { get; set; } = 998.2;
        public double Viscosity { get; set; } = 1.002e-3;
        public double Gravity { get; set; } = 9.81;

        /// <summary>Solved: Newton's iterations and the largest junction's continuity error (m³/s).</summary>
        public int Iterations { get; private set; }
        public double Residual { get; private set; }

        public int AddReservoir(string name, double head) { Nodes.Add(new Node { Name = name, FixedHead = head, Elevation = head }); return Nodes.Count - 1; }

        public int AddJunction(string name, double elevation = 0, double demand = 0) { Nodes.Add(new Node { Name = name, Elevation = elevation, Demand = demand }); return Nodes.Count - 1; }

        public Link AddPipe(string name, int from, int to, double length, double diameter, double roughness = 1.5e-6, double minorLoss = 0)
        {
            var l = new Link { Name = name, Kind = LinkKind.Pipe, From = from, To = to, Length = length, Diameter = diameter, Roughness = roughness, MinorLoss = minorLoss };
            Links.Add(l);
            return l;
        }

        public Link AddPump(string name, int from, int to, double shutoffHead, double freeFlow, double speed = 1)
        {
            var l = new Link { Name = name, Kind = LinkKind.Pump, From = from, To = to, ShutoffHead = shutoffHead, FreeFlow = freeFlow, Speed = speed };
            Links.Add(l);
            return l;
        }

        public Link AddValve(string name, int from, int to, double kvs, ValveCharacteristic characteristic = ValveCharacteristic.Linear, double opening = 1)
        {
            var l = new Link { Name = name, Kind = LinkKind.Valve, From = from, To = to, Kvs = kvs, Characteristic = characteristic, Opening = opening };
            Links.Add(l);
            return l;
        }

        /// <summary>A valve's Kv (m³/h at 1 bar) at its opening.</summary>
        public static double KvAt(Link v)
        {
            double x = Math.Max(0, Math.Min(1, v.Opening));
            if (x <= 0) return 0;
            return v.Characteristic switch
            {
                ValveCharacteristic.EqualPercentage => v.Kvs * Math.Pow(Math.Max(1.0001, v.Rangeability), x - 1),
                ValveCharacteristic.QuickOpening => v.Kvs * Math.Sqrt(x),
                _ => v.Kvs * x
            };
        }

        /// <summary>Colebrook–White's friction factor at Reynolds <paramref name="re"/> and relative roughness ε/D (laminar 64/Re, blended to Re 4000).</summary>
        public static double FrictionFactor(double re, double relRough)
        {
            if (!(re > 0)) return 0;
            if (re <= 2000) return 64 / re;
            double Turbulent(double r)
            {
                // Swamee–Jain to start, then Colebrook–White by fixed point on 1/√f
                double f = 0.25 / Math.Pow(Math.Log10(relRough / 3.7 + 5.74 / Math.Pow(r, 0.9)), 2);
                for (int i = 0; i < 50; i++)
                {
                    double x = -2 * Math.Log10(relRough / 3.7 + 2.51 / (r * Math.Sqrt(f)));
                    double next = 1 / (x * x);
                    if (Math.Abs(next - f) < 1e-14) return next;
                    f = next;
                }

                return f;
            }

            if (re >= 4000) return Turbulent(re);
            double s = (re - 2000) / 2000;   // the transition: a smooth blend of the two
            s = s * s * (3 - 2 * s);
            return (1 - s) * 64 / 2000 + s * Turbulent(4000);
        }

        /// <summary>A link's head loss (m, From − To) at flow <paramref name="q"/> (m³/s).</summary>
        public double HeadLossAt(Link l, double q)
        {
            switch (l.Kind)
            {
                case LinkKind.Pipe:
                {
                    double area = Math.PI * l.Diameter * l.Diameter / 4, v = q / area;
                    double re = Density * Math.Abs(v) * l.Diameter / Viscosity;
                    double f = FrictionFactor(re, l.Roughness / l.Diameter);
                    return (f * l.Length / l.Diameter + l.MinorLoss) * v * Math.Abs(v) / (2 * Gravity);
                }

                case LinkKind.Pump:
                {
                    double n = Math.Max(0, l.Speed), h0 = l.ShutoffHead * n * n, qmax = l.FreeFlow * n;
                    if (!(qmax > 0) || !(h0 > 0)) return q > 0 ? double.PositiveInfinity : 0;
                    double c = h0 / (qmax * qmax);
                    return -(h0 - c * Math.Max(0, q) * Math.Abs(q));
                }

                default:
                {
                    double kv = KvAt(l);
                    if (!(kv > 0)) return q == 0 ? 0 : Math.Sign(q) * double.PositiveInfinity;
                    double qh = q * 3600, sg = Density / 1000;
                    double dpBar = sg * (qh / kv) * Math.Abs(qh / kv);
                    return dpBar * 1e5 / (Density * Gravity);
                }
            }
        }

        /// <summary>A link's flow (m³/s) for the head difference <paramref name="dh"/> (m, From − To) across it, and its slope dQ/dh.</summary>
        public (double Q, double Slope) FlowAt(Link l, double dh)
        {
            if (l.Kind == LinkKind.Pump)
            {
                double n = Math.Max(0, l.Speed), h0 = l.ShutoffHead * n * n, qmax = l.FreeFlow * n;
                if (!(qmax > 0) || !(h0 > 0)) return (0, 1e-12);
                double c = h0 / (qmax * qmax), lift = h0 + dh;   // it gives h0 − cQ² against the rise −dh
                if (lift <= 0) return (0, 1e-12);   // its check valve shuts
                double qq = Math.Sqrt(lift / c);
                return (qq, 1 / (2 * c * Math.Max(qq, 1e-9)));
            }

            if (l.Kind == LinkKind.Valve && !(KvAt(l) > 0)) return (0, 1e-12);
            if (dh == 0) dh = 1e-12;
            // monotonic h(Q) through nought: bracket and Newton (bisection where it strays)
            double s = Math.Sign(dh), target = Math.Abs(dh);
            double lo = 0, hi = 1e-6;
            while (Math.Abs(HeadLossAt(l, s * hi)) < target && hi < 1e6) hi *= 4;
            double q = 0.5 * (lo + hi);
            for (int i = 0; i < 200; i++)
            {
                double h = Math.Abs(HeadLossAt(l, s * q)) - target;
                if (h > 0) hi = q; else lo = q;
                double e = Math.Max(1e-12, q * 1e-6);
                double d = (Math.Abs(HeadLossAt(l, s * (q + e))) - Math.Abs(HeadLossAt(l, s * Math.Max(0, q - e)))) / (q + e - Math.Max(0, q - e));
                double next = d > 0 ? q - h / d : 0.5 * (lo + hi);
                if (!(next > lo && next < hi)) next = 0.5 * (lo + hi);
                if (Math.Abs(next - q) <= 1e-13 * Math.Max(1e-9, q)) { q = next; break; }
                q = next;
            }

            double e2 = Math.Max(1e-12, q * 1e-6), qa = q + e2, qb = Math.Max(0, q - e2);
            double slope = (qa - qb) / Math.Max(1e-300, Math.Abs(HeadLossAt(l, s * qa)) - Math.Abs(HeadLossAt(l, s * qb)));
            return (s * q, Math.Max(1e-12, slope));
        }

        /// <summary>Solves the network's heads and flows (Newton on the junctions' continuity). Returns whether it converged.</summary>
        public bool Solve(int maxIterations = 200, double tolerance = 1e-10)
        {
            int n = Nodes.Count;
            var unknown = new List<int>();
            var index = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (Nodes[i].FixedHead is { } h) Nodes[i].Head = h;
                else
                {
                    index[i] = unknown.Count;
                    unknown.Add(i);
                }
            }

            // a first guess: the reservoirs' mean head
            double mean = 0;
            int fixedCount = 0;
            foreach (var node in Nodes)
                if (node.FixedHead is { } h)
                {
                    mean += h;
                    fixedCount++;
                }

            mean = fixedCount > 0 ? mean / fixedCount : 0;
            foreach (int i in unknown) Nodes[i].Head = mean;
            int m = unknown.Count;
            Iterations = 0;
            Residual = 0;
            if (m == 0)
            {
                Finish();
                return true;
            }

            for (int it = 0; it < maxIterations; it++)
            {
                Iterations = it + 1;
                var jac = new double[m, m];
                var res = new double[m];
                foreach (int i in unknown) res[index[i]] = -Nodes[i].Demand;
                foreach (var l in Links)
                {
                    var (q, g) = FlowAt(l, Nodes[l.From].Head - Nodes[l.To].Head);
                    bool fu = Nodes[l.From].FixedHead == null, tu = Nodes[l.To].FixedHead == null;
                    if (fu) res[index[l.From]] -= q;
                    if (tu) res[index[l.To]] += q;
                    // ∂(inflow − demand)/∂H: q grows with H_from, falls with H_to
                    if (fu) jac[index[l.From], index[l.From]] -= g;
                    if (tu) jac[index[l.To], index[l.To]] -= g;
                    if (fu && tu)
                    {
                        jac[index[l.From], index[l.To]] += g;
                        jac[index[l.To], index[l.From]] += g;
                    }
                }

                double worst = 0;
                for (int k = 0; k < m; k++) worst = Math.Max(worst, Math.Abs(res[k]));
                Residual = worst;
                if (worst < tolerance) break;
                var dx = SolveDense(jac, res);
                if (dx == null) break;
                // damped: no junction moves more than the network's head span in one go
                double span = 1;
                foreach (var node in Nodes) span = Math.Max(span, Math.Abs(node.Head - mean));
                double most = 0;
                for (int k = 0; k < m; k++) most = Math.Max(most, Math.Abs(dx[k]));
                double scale = most > span ? span / most : 1;
                for (int k = 0; k < m; k++) Nodes[unknown[k]].Head -= dx[k] * scale;
            }

            Finish();
            return Residual < tolerance * 10;
        }

        private void Finish()
        {
            foreach (var l in Links)
            {
                var (q, _) = FlowAt(l, Nodes[l.From].Head - Nodes[l.To].Head);
                l.Flow = q;
                l.HeadLoss = Nodes[l.From].Head - Nodes[l.To].Head;
                if (l.Kind == LinkKind.Pipe)
                {
                    double v = q / (Math.PI * l.Diameter * l.Diameter / 4);
                    l.Reynolds = Density * Math.Abs(v) * l.Diameter / Viscosity;
                    l.Friction = FrictionFactor(l.Reynolds, l.Roughness / l.Diameter);
                }
            }

            foreach (var node in Nodes) node.Pressure = Density * Gravity * (node.Head - node.Elevation);
        }

        /// <summary>Gaussian elimination with partial pivoting: J·x = r (null when singular).</summary>
        private static double[]? SolveDense(double[,] a, double[] r)
        {
            int n = r.Length;
            var m = (double[,])a.Clone();
            var b = (double[])r.Clone();
            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int i = c + 1; i < n; i++)
                    if (Math.Abs(m[i, c]) > Math.Abs(m[p, c])) p = i;
                if (Math.Abs(m[p, c]) < 1e-300) return null;
                if (p != c)
                {
                    for (int j = 0; j < n; j++) (m[c, j], m[p, j]) = (m[p, j], m[c, j]);
                    (b[c], b[p]) = (b[p], b[c]);
                }

                for (int i = c + 1; i < n; i++)
                {
                    double f = m[i, c] / m[c, c];
                    if (f == 0) continue;
                    for (int j = c; j < n; j++) m[i, j] -= f * m[c, j];
                    b[i] -= f * b[c];
                }
            }

            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                double s = b[i];
                for (int j = i + 1; j < n; j++) s -= m[i, j] * x[j];
                x[i] = s / m[i, i];
            }

            return x;
        }
    }
}
