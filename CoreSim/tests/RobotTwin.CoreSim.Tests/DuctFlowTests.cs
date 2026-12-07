using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cfd-sinir] Steady flow in a box: water pushed by a pressure through a 10 mm square duct carries Boussinesq's flow for
    /// the pressure gradient it reads (Q = 0.0351426·a⁴·(Δp/L)/μ); a velocity face lets in u·A; a porous plug across the duct
    /// takes Darcy's drop R·U·L on top of the duct's own; cfd.solve gives the same through the API.
    /// </summary>
    public sealed class DuctFlowTests
    {
        private readonly ITestOutputHelper _out;

        public DuctFlowTests(ITestOutputHelper output) => _out = output;

        private const double A = 0.01, L = 0.04, Mu = 1.0016e-3, Rho = 998.2, Dx = 0.0005;

        private static DuctFlowSpec Duct() => new DuctFlowSpec
        {
            Min = new Vec3(0, 0, 0.01), Max = new Vec3(L, A, 0.01 + A), Cell = Dx, Density = Rho, Viscosity = Mu, MaxSteps = 60000
        };

        [Fact]
        public void APressureDrivesBoussinesqsFlowThroughASquareDuct()
        {
            var s = Duct();
            s.Faces[0] = new FlowFace { Kind = FlowFace.Pressure, PressurePa = 0.002 };
            s.Faces[1] = new FlowFace { Kind = FlowFace.Pressure, PressurePa = 0 };
            var r = DuctFlow.Solve(s);
            double between = L - 3 * Dx;   // the slices read, one cell inside each face
            double gradient = (r.MeanPressure[0] - r.MeanPressure[1]) / between;
            double q = 0.0351426 * Math.Pow(A, 4) * gradient / Mu;
            _out.WriteLine($"in {r.Inflow[0]:E4} m³/s, out {-r.Inflow[1]:E4}; Boussinesq for the gradient read {q:E4} ({r.Inflow[0] / q - 1:P2}); p {r.MeanPressure[0]:E4} … {r.MeanPressure[1]:E4} Pa; {r.Steps} steps, Re {r.Reynolds:F2}");
            _out.WriteLine(string.Join(" ", r.SliceFlowX.Where((_, i) => i % 8 == 0 || i >= r.SliceFlowX.Length - 3).Select(x => x.ToString("E3"))));
            Assert.True(r.Converged);
            Assert.InRange(r.Inflow[0] / q, 0.97, 1.03);
            Assert.InRange(-r.Inflow[1] / r.Inflow[0], 0.99, 1.01);   // what goes in comes out (the lattice is a little compressible)
            Assert.True(double.IsNaN(r.Inflow[2]) && double.IsNaN(r.MeanPressure[4]));   // walls
        }

        [Fact]
        public void AVelocityFaceLetsInItsFlowAndAPorousPlugAddsDarcysDrop()
        {
            const double u = 0.0002;
            var s = Duct();
            s.Faces[0] = new FlowFace { Kind = FlowFace.Velocity, VelocityMs = new Vec3(u, 0, 0) };
            s.Faces[1] = new FlowFace { Kind = FlowFace.Pressure, PressurePa = 0 };
            var open = DuctFlow.Solve(s);
            _out.WriteLine($"velocity face: in {open.Inflow[0]:E4} m³/s (u·A {u * A * A:E4}); drop {open.MeanPressure[0] - open.MeanPressure[1]:E4} Pa");
            Assert.InRange(open.Inflow[0] / (u * A * A), 0.98, 1.02);

            // a plug 10 mm long across the duct: R = ρ/Δt for the time step of τ = 1
            double dt = Dx * Dx / (6 * Mu / Rho), rRes = Rho / dt, plug = 0.01;
            s.Regions.Add(new FlowRegion { Min = new Vec3(0.015, -1, -1), Max = new Vec3(0.025, 1, 1), Kind = FlowRegion.Porous, Resistance = rRes });
            var plugged = DuctFlow.Solve(s);
            // Brinkman: the walls slow a layer δ = √(μ/R) thick, the mean speed (G/R)·c² of the square with c = 1 − (2δ/a)·tanh(a/2δ)
            double delta = Math.Sqrt(Mu / rRes), cw = 1 - 2 * delta / A * Math.Tanh(A / (2 * delta));
            double darcy = rRes * u * plug, brinkman = darcy / (cw * cw), duct = (open.MeanPressure[0] - open.MeanPressure[1]) * (L - plug) / L;
            double drop = plugged.MeanPressure[0] - plugged.MeanPressure[1];
            _out.WriteLine($"plug R {rRes:F0} Pa·s/m²: drop {drop:E4} Pa; Darcy {darcy:E4}, with the walls' Brinkman layer {brinkman:E4}, + the duct's {duct:E4} = {brinkman + duct:E4} ({drop / (brinkman + duct) - 1:P1})");
            Assert.InRange(drop / (brinkman + duct), 0.97, 1.03);
            Assert.InRange(plugged.Inflow[0] / (u * A * A), 0.98, 1.02);
        }

        [Fact]
        public void CfdSolveGivesTheFacesFlowsAndTheDrop()
        {
            using var s = new ApiSession();
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"cfd.solve\",\"params\":{\"box\":[[0,0,0.01],[0.04,0.01,0.02]],\"cell_mm\":0.5,\"fluid\":\"water\",\"faces\":{\"x_min\":{\"pressure_pa\":0.002},\"x_max\":{\"pressure_pa\":0}},\"max_steps\":60000}}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var res = r["result"]!;
            _out.WriteLine(res.ToJsonString());
            Assert.Equal("wall", (string)res["faces"]!["y_min"]!["kind"]!);
            Assert.True((double)res["faces"]!["x_min"]!["flow_m3_s"]! > 0);
            Assert.InRange((double)res["faces"]!["x_max"]!["flow_m3_s"]! / (double)res["faces"]!["x_min"]!["flow_m3_s"]!, -1.001, -0.999);
            Assert.True((double)res["pressure_drop_pa"]! > 0 && (double)res["pressure_drop_pa"]! < 0.002);
        }
    }
}
