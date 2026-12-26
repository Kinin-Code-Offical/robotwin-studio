using System;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kagit-hiz] The film of air under a plate (Mechanics/PlateFilm.cs), its band in vector lanes, against the same cells written out whole and solved by elimination.</summary>
    public class PlateFilmTests
    {
        private readonly ITestOutputHelper _out;

        public PlateFilmTests(ITestOutputHelper output) => _out = output;

        /// <summary>∫ p_r·t_q over the face, the cells' equations in a full matrix.</summary>
        private static double[,] Whole(PlateFilm f, double sideA, double sideB)
        {
            int n = f.Cells;
            double da = sideA / f.A, db = sideB / f.B, cell = da * db;
            var m = new double[n, n + 3];
            for (int i = 0; i < f.A; i++)
                for (int j = 0; j < f.B; j++)
                {
                    int k = i * f.B + j;
                    void Face(bool inside, int other, double ratio)
                    {
                        double c = f.Conductance[k];
                        double g = inside ? 2 * c * f.Conductance[other] / (c + f.Conductance[other]) * ratio : 2 * c * ratio;
                        m[k, k] += g;
                        if (inside) m[k, other] -= g;
                    }

                    Face(i > 0, k - f.B, db / da);
                    Face(i < f.A - 1, k + f.B, db / da);
                    Face(j > 0, k - 1, da / db);
                    Face(j < f.B - 1, k + 1, da / db);
                    m[k, n] = f.T0[k] * cell;
                    m[k, n + 1] = f.T1[k] * cell;
                    m[k, n + 2] = f.T2[k] * cell;
                }

            for (int p = 0; p < n; p++)
                for (int r = p + 1; r < n; r++)
                {
                    double by = m[r, p] / m[p, p];
                    if (by == 0) continue;
                    for (int c = p; c < n + 3; c++) m[r, c] -= by * m[p, c];
                }

            for (int p = n - 1; p >= 0; p--)
                for (int q = n; q < n + 3; q++)
                {
                    for (int c = p + 1; c < n; c++) m[p, q] -= m[p, c] * m[c, q];
                    m[p, q] /= m[p, p];
                }

            var into = new double[3, 3];
            for (int q = 0; q < 3; q++)
                for (int r = 0; r < 3; r++)
                    for (int k = 0; k < n; k++) into[q, r] += m[k, n + r] * (q == 0 ? f.T0 : q == 1 ? f.T1 : f.T2)[k] * cell;
            return into;
        }

        /// <summary>Faces from a strip three cells across to one 24 across its cells, gaps from 0.5 mm to 50 mm beside one another.</summary>
        [Fact]
        public void ItsBandGivesWhatTheWholeMatrixDoes()
        {
            var rng = new Random(1226);
            double worst = 0;
            for (int trial = 0; trial < 60; trial++)
            {
                double sideA = 0.02 + 0.4 * rng.NextDouble(), sideB = sideA * Math.Pow(12, 2 * rng.NextDouble() - 1);
                var film = new PlateFilm(sideA, sideB);
                for (int k = 0; k < film.Cells; k++)
                {
                    double h = 5e-4 * Math.Pow(100, rng.NextDouble());
                    film.Conductance[k] = h * h * h / (12 * 1.8e-5);
                    film.T0[k] = 1;
                    film.T1[k] = rng.NextDouble() - 0.5;
                    film.T2[k] = rng.NextDouble() - 0.5;
                }

                var got = new double[3, 3];
                film.Matrix(got, 0.5);
                film.Matrix(got, 0.5);   // added to what is there; nothing of the first is left in the second
                var asked = Whole(film, sideA, sideB);
                for (int q = 0; q < 3; q++)
                    for (int r = 0; r < 3; r++)
                    {
                        double off = Math.Abs(got[q, r] - asked[q, r]) / Math.Sqrt(asked[q, q] * asked[r, r]);
                        worst = Math.Max(worst, off);
                        Assert.True(off < 1e-10, $"{film.A} x {film.B} cells, [{q}, {r}]: {got[q, r]:E6}, whole {asked[q, r]:E6}");
                        Assert.Equal(got[q, r], got[r, q]);
                    }
            }

            _out.WriteLine("worst " + worst.ToString("E1", CultureInfo.InvariantCulture));
        }
    }
}
