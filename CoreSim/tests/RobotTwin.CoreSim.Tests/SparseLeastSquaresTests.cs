using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[seyrek-cozum] The constraint solver's kernel: derivatives by what each equation reads, repeats, and what is left free.</summary>
    public class SparseLeastSquaresTests
    {
        private readonly ITestOutputHelper _out;

        public SparseLeastSquaresTests(ITestOutputHelper output) => _out = output;

        /// <summary>Linear equations, each of a few unknowns; every <paramref name="repeat"/>th is a mixture of two before it.</summary>
        private sealed class Lines : IEquations
        {
            private readonly List<Dictionary<int, double>> _rows = new List<Dictionary<int, double>>();

            public Lines(int unknowns, int rows, int repeat, int seed)
            {
                Unknowns = unknowns;
                var r = new Random(seed);
                for (int k = 0; k < rows; k++)
                {
                    var row = new Dictionary<int, double>();
                    if (k >= 2 && repeat > 0 && k % repeat == 0)
                    {
                        foreach (var from in new[] { _rows[k - 1], _rows[r.Next(k - 1)] })
                        {
                            double by = r.NextDouble() + 0.5;
                            foreach (var (c, v) in from) row[c] = (row.TryGetValue(c, out double was) ? was : 0) + by * v;
                        }

                        Repeats.Add(k);
                    }
                    else
                        for (int i = 0; i < 3; i++) row[r.Next(unknowns)] = 2 * r.NextDouble() - 1;
                    _rows.Add(row);
                }
            }

            public List<int> Repeats { get; } = new List<int>();

            public int Unknowns { get; }

            public int Blocks => _rows.Count;

            public void Write(int block, double[] x, List<double> rows, ISet<int>? reads)
            {
                double s = -0.1 * block;
                foreach (var (c, v) in _rows[block])
                {
                    reads?.Add(c);
                    s += v * x[c];
                }

                rows.Add(s);
            }
        }

        [Fact]
        public void RepeatsAreFoundAndTheFreePartOfAMoveIsFeltByNoEquation()
        {
            double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();
            double worst = 0;
            for (int seed = 0; seed < 40; seed++)
            {
                var r = new Random(seed);
                int n = 12 + r.Next(60), m = 4 + r.Next(n / 2);
                var e = new Lines(n, m, seed % 3 == 0 ? 0 : 4, seed);
                var j = LeastSquares.Jacobian(e, new double[n]);
                var dependent = LeastSquares.DependentRows(j, out int rank);
                Assert.Equal(m, rank + dependent.Count);
                Assert.Subset(dependent.ToHashSet(), e.Repeats.ToHashSet());

                // its trace counts the freedom: every unknown's own share of what is left
                var free = new FreeSpace(j);
                double left = 0;
                var v = Enumerable.Range(0, n).Select(_ => r.NextDouble() - 0.5).ToArray();
                var part = free.Of(v);
                for (int i = 0; i < n; i++)
                {
                    var one = new double[n];
                    one[i] = 1;
                    var kept = free.Of(one);
                    left += kept[i];
                    worst = Math.Max(worst, Math.Abs(Dot(kept, v) - part[i]));   // the projection is symmetric
                }

                Assert.Equal(n - rank, left, 7);
                worst = Math.Max(worst, j.Times(part).Max(Math.Abs));
                worst = Math.Max(worst, Math.Abs(Dot(part, v) - Dot(part, part)));   // what is taken off is square to what stays
            }

            _out.WriteLine($"worst {worst:G3}");
            Assert.InRange(worst, 0, 1e-9);
        }

        [Fact]
        public void TheAnswerIsTheNearestOne()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                var r = new Random(seed);
                int n = 30;
                var e = new Lines(n, 12, 0, seed);
                var start = Enumerable.Range(0, n).Select(_ => r.NextDouble()).ToArray();
                var (x, left, _) = LeastSquares.MinNorm(e, start, 1e-10);
                Assert.InRange(LeastSquares.Max(left), 0, 1e-10);
                // nothing of the move is free: a smaller one would do otherwise
                var moved = x.Zip(start, (a, b) => a - b).ToArray();
                var idle = new FreeSpace(LeastSquares.Jacobian(e, x)).Of(moved);
                Assert.InRange(idle.Max(Math.Abs), 0, 1e-6);
            }
        }
    }
}
