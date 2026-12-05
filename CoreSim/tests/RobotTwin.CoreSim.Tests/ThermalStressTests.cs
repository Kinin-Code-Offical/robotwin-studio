using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [fem-isil-gerilme] Thermal stress from a temperature field, against closed forms: a bar held at both ends,
    /// a free plate hotter on one face, Timoshenko's bimetal strip, and a fin's steady temperature.
    /// </summary>
    public class ThermalStressTests
    {
        private readonly ITestOutputHelper _out;

        public ThermalStressTests(ITestOutputHelper output) => _out = output;

        private static int Nearest(TetMesh mesh, Vec3 p)
        {
            int best = 0;
            double d = double.MaxValue;
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                double di = (mesh.Nodes[i] - p).LengthSquared;
                if (di < d)
                {
                    d = di;
                    best = i;
                }
            }

            return best;
        }

        [Fact]
        public void ABarHeldAtBothEndsIsCompressedByEAlphaDeltaT()
        {
            // 100 × 10 × 10 mm steel, 50 K warmer, its ends held along the bar, free across (rollers)
            const double L = 0.1, a = 0.01, dT = 50;
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, a, a), 10, 2, 2);
            var m = new ElasticModel(mesh, StructuralMaterial.For("ÇELİK"));
            m.SetTemperature(_ => 20 + dT);
            m.FixNodes(p => p.X < 1e-9 || p.X > L - 1e-9, true, false, false);
            m.FixNodes(p => p.Y < 1e-9, false, true, false);
            m.FixNodes(p => p.Z < 1e-9, false, false, true);
            var sol = m.Solve(new FemLoadCase { InertiaRelief = false });
            // σ = −E·∫α dT: steel's α grows with its temperature (EN 1993-1-2), its E holds to 100 °C
            double theory = -m.Material.E * m.Material.ModulusFactor(20 + dT) * m.Material.FreeStrain(20, 20 + dT);
            var layer = m.Layers(sol, Vec3.UnitX).Single();
            _out.WriteLine($"σ along the bar {layer.MeanAxial / 1e6:F2} MPa ({layer.MinAxial / 1e6:F2}…{layer.MaxAxial / 1e6:F2}), theory {theory / 1e6:F2} MPa");
            ValidationRecord.Row("fem.thermal-bar", theory / 1e6, layer.MeanAxial / 1e6, "MPa", 2, 3);
            Assert.InRange(layer.MeanAxial / theory, 0.999, 1.001);
            Assert.InRange(layer.MinAxial / theory, 0.99, 1.01);
            Assert.InRange(layer.MaxAxial / theory, 0.99, 1.01);
        }

        [Fact]
        public void AFreePlateHotterOnOneFaceBendsWithoutStress()
        {
            // 100 × 20 × 2 mm aluminium, 20 K hotter on top than below, linear through the thickness: κ = α·ΔT/h, no stress
            const double L = 0.1, w = 0.02, h = 0.002, dT = 20;
            var mesh = TetMesh.Box(new Vec3(-L / 2, -w / 2, 0), new Vec3(L / 2, w / 2, h), 40, 8, 2);
            var m = new ElasticModel(mesh, StructuralMaterial.For("ALÜMİNYUM"));
            m.SetTemperature(p => 20 + dT * (p.Z / h - 0.5));
            var sol = m.Solve(new FemLoadCase());
            double Z(Vec3 p) => sol.Displacement[3 * Nearest(mesh, p) + 2];
            double sag = (Z(new Vec3(-L / 2, 0, h / 2)) + Z(new Vec3(L / 2, 0, h / 2))) / 2 - Z(new Vec3(0, 0, h / 2));
            double kappa = 8 * sag / (L * L);
            double theory = m.Material.Alpha * dT / h;
            double scale = m.Material.E * m.Material.Alpha * dT;
            _out.WriteLine($"curvature {kappa:F5} 1/m (theory {theory:F5}), largest von Mises {sol.MaxVonMises / 1e6:F4} MPa against E·α·ΔT {scale / 1e6:F1} MPa");
            ValidationRecord.Row("fem.thermal-plate", theory, Math.Abs(kappa), "1/m", 4, 3);
            Assert.InRange(Math.Abs(kappa) / theory, 0.99, 1.01);
            Assert.True(kappa < 0, "the hot top grows: the plate's ends curl down");
            Assert.True(sol.MaxVonMises < 0.01 * scale, "a linear temperature in a free body is stress free");
        }

        [Fact]
        public void ABimetalStripCurlsAsTimoshenkoSaid()
        {
            // 40 × 2 mm strip, 1 mm Invar under 1 mm brass, 100 K warmer
            const double L = 0.04, b = 0.002, h1 = 0.001, h2 = 0.001, dT = 100;
            var invar = StructuralMaterial.For("İNVAR");
            var brass = StructuralMaterial.For("PİRİNÇ");
            var mesh = TetMesh.Box(new Vec3(-L / 2, -b / 2, 0), new Vec3(L / 2, b / 2, h1 + h2), 40, 2, 8);
            var m = new ElasticModel(mesh, invar);
            m.SetMaterials(p => p.Z < h1 ? invar : brass);
            m.SetTemperature(_ => 20 + dT);
            var sol = m.Solve(new FemLoadCase());
            double Z(Vec3 p) => sol.Displacement[3 * Nearest(mesh, p) + 2];
            double zm = h1;
            double sag = (Z(new Vec3(-L / 2, 0, zm)) + Z(new Vec3(L / 2, 0, zm))) / 2 - Z(new Vec3(0, 0, zm));
            double kappa = -8 * sag / (L * L);   // the brass on top grows more: the strip arches, its ends go down
            // Timoshenko (1925): 1/ρ = 6·Δα·ΔT·(1 + m)² / (h·(3(1 + m)² + (1 + m·n)(m² + 1/(m·n)))), m = h1/h2, n = E1/E2
            double mm = h1 / h2, n = invar.E / brass.E, hh = h1 + h2;
            double theory = 6 * (brass.Alpha - invar.Alpha) * dT * (1 + mm) * (1 + mm) / (hh * (3 * (1 + mm) * (1 + mm) + (1 + mm * n) * (mm * mm + 1 / (mm * n))));
            var layers = m.Layers(sol, Vec3.UnitX);
            foreach (var l in layers) _out.WriteLine($"{l.Material}: mean σ {l.MeanAxial / 1e6:F1} MPa ({l.MinAxial / 1e6:F1}…{l.MaxAxial / 1e6:F1}), von Mises ≤ {l.MaxVonMises / 1e6:F1} MPa, safety {l.SafetyFactor:F2}");
            _out.WriteLine($"curvature {kappa:F4} 1/m, Timoshenko {theory:F4} 1/m ({(kappa / theory - 1) * 100:F2} %)");
            ValidationRecord.Row("fem.bimetal", theory, kappa, "1/m", 3, 2);
            Assert.InRange(kappa / theory, 0.97, 1.03);   // a 3D strip against beam theory: its width and the layers' Poisson ratios
            var low = layers.Single(l => l.Material == invar.Name);
            var high = layers.Single(l => l.Material == brass.Name);
            Assert.True(low.MeanAxial > 0 && high.MeanAxial < 0, "the brass would grow more: it is held back, the Invar pulled");
            // no net force along the free strip: the layers' mean stresses balance
            Assert.InRange(Math.Abs(low.MeanAxial * low.Volume + high.MeanAxial * high.Volume) / (Math.Abs(low.MeanAxial) * low.Volume), 0, 0.02);
        }

        [Fact]
        public void AFinsSteadyTemperatureFallsAsTheCoshProfile()
        {
            // 100 × 4 × 4 mm aluminium fin, its root held at 100 °C, a 25 W/m²K film to 20 °C air on its sides (tip insulated)
            const double L = 0.1, a = 0.004, h = 25, root = 100, air = 20;
            var mesh = TetMesh.Box(Vec3.Zero, new Vec3(L, a, a), 50, 2, 2);
            var mat = StructuralMaterial.For("ALÜMİNYUM");
            var m = new ElasticModel(mesh, mat);
            var bc = new ThermalBoundary
            {
                Held = p => p.X < 1e-9 ? root : null, Film = h, Ambient = air,
                FilmOn = p => p.X > 1e-9 && p.X < L - 1e-9
            };
            var t = m.SolveTemperature(bc);
            // T(x) − T∞ = (T0 − T∞)·cosh(m(L − x))/cosh(mL), m² = h·P/(k·A)
            double mf = Math.Sqrt(h * 4 * a / (mat.Conductivity * a * a));
            double tip = air + (root - air) / Math.Cosh(mf * L);
            double sim = t[Nearest(mesh, new Vec3(L, a / 2, a / 2))];
            double mid = air + (root - air) * Math.Cosh(mf * L / 2) / Math.Cosh(mf * L);
            double simMid = t[Nearest(mesh, new Vec3(L / 2, a / 2, a / 2))];
            _out.WriteLine($"tip {sim:F3} °C (theory {tip:F3}), middle {simMid:F3} °C (theory {mid:F3})");
            ValidationRecord.Row("fem.fin", tip, sim, "°C", 2, 3);
            Assert.InRange(sim - tip, -0.3, 0.3);
            Assert.InRange(simMid - mid, -0.3, 0.3);

            // its stress, free and warmed unevenly: no bar of uniform cross-section bends from a temperature along it
            var sol = m.Solve(new FemLoadCase());
            Assert.True(sol.MaxVonMises < 0.02 * mat.E * mat.Alpha * (root - air), $"{sol.MaxVonMises / 1e6:F3} MPa");
        }
    }
}
