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

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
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

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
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

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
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
            // what goes in comes out, within the lattice's little compressibility (as the solver's own test allows); it held to
            // 0.1 % only while the API rounded every number to 9 decimals (1.77e-8 and −1.77e-8 m³/s both read 1.8e-8)
            Assert.InRange((double)res["faces"]!["x_max"]!["flow_m3_s"]! / (double)res["faces"]!["x_min"]!["flow_m3_s"]!, -1.01, -0.99);
            Assert.True((double)res["pressure_drop_pa"]! > 0 && (double)res["pressure_drop_pa"]! < 0.002);
        }

        [Fact]
        public void ACylinderShedsVorticesAtRoshkosStrouhal()
        {
            // a 10 mm cylinder across a 3 mm periodic slice of a 80 mm channel, 150 mm long, 0.15 m/s in a fluid of ν 1e-5 m²/s: Re 150.
            // Roshko (1954): St = 0.212·(1 − 21.2/Re) = 0.182 behind a free cylinder. The channel's walls (1/8 blocked) speed the flow
            // past it: with the usual correction U_eff = U/(1 − D/H) the free cylinder's number is St·(1 − D/H).
            const double d = 0.01, u = 0.15;
            var s = new DuctFlowSpec { Min = new Vec3(0, 0, 0), Max = new Vec3(0.15, 0.08, 0.003), Cell = 0.001, Density = 1, Viscosity = 1e-5, Seconds = 2.5 };
            s.Faces[0] = new FlowFace { Kind = FlowFace.Velocity, VelocityMs = new Vec3(u, 0, 0) };
            s.Faces[1] = new FlowFace { Kind = FlowFace.Pressure, PressurePa = 0 };
            s.Faces[4] = new FlowFace { Kind = FlowFace.Periodic };
            s.Faces[5] = new FlowFace { Kind = FlowFace.Periodic };
            var centre = new Vec3(0.05, 0.04, 0);
            s.Solid = p => (p.X - centre.X) * (p.X - centre.X) + (p.Y - centre.Y) * (p.Y - centre.Y) <= d * d / 4;
            var r = DuctFlow.Solve(s);
            double roshko = 0.212 * (1 - 21.2 / 150);
            double free = r.Strouhal * (1 - 0.01 / 0.08);
            _out.WriteLine($"f {r.SheddingHz:F3} Hz, St {r.Strouhal:F4}, blockage-corrected {free:F4} (Roshko {roshko:F4}, {free / roshko - 1:P1}); L {r.StrouhalLength * 1000:F1} mm, U {r.StrouhalSpeed:F4} m/s, Re {r.Reynolds:F0}; probe {r.ProbeAt}; drop {r.DropMean:F5} ± {r.DropSwing:F5} Pa; {r.Steps} steps, {r.ProbeTimes.Length} samples");
            foreach (var n in r.Notes) _out.WriteLine(n);
            Assert.InRange(r.Strouhal, 0.18, 0.22);   // the design's 0.2 ± 0.02
            Assert.InRange(free / roshko, 0.95, 1.05);
            Assert.Equal(u, r.StrouhalSpeed, 9);
            Assert.InRange(r.StrouhalLength, 0.0095, 0.0115);
            Assert.True(r.DropSwing > 0);

            // the same body in a steady run: no swing is followed
            s.Seconds = 0;
            s.MaxSteps = 2000;
            Assert.True(double.IsNaN(DuctFlow.Solve(s).Strouhal));
        }

        [Fact]
        public void CfdSolveFollowsTheFlowInTimeThroughPeriodicFaces()
        {
            // a short unsteady run through the API: the answer's unsteady block, its probe behind the solid and its record
            using var s = new ApiSession();
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"cfd.solve\",\"params\":{\"box\":[[0,0,0],[0.06,0.03,0.003]],\"cell_mm\":1,\"fluid\":{\"density\":1,\"viscosity\":1e-5},\"faces\":{\"x_min\":{\"velocity_m_s\":[0.1,0,0]},\"x_max\":{\"pressure_pa\":0},\"z_min\":\"periodic\",\"z_max\":\"periodic\"},\"regions\":[{\"box\":[[0.012,0.012,-1],[0.018,0.018,1]],\"kind\":\"solid\"}],\"seconds\":0.3}}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var u = r["result"]!["unsteady"]!;
            _out.WriteLine(u.ToJsonString().Substring(0, 300));
            Assert.Equal(0.006, (double)u["length_m"]!, 6);   // the solid's 6 mm across the flow
            Assert.Equal(0.1, (double)u["speed_m_s"]!, 9);
            Assert.True((double)u["probe"]![0]! > 0.018);   // behind it
            Assert.True(u["times"]!.AsArray().Count > 16);
            Assert.Equal("periodic", (string)r["result"]!["faces"]!["z_min"]!["kind"]!);

            // one periodic z face alone is refused
            var bad = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"cfd.solve\",\"params\":{\"box\":[[0,0,0],[0.06,0.03,0.01]],\"cell_mm\":2,\"faces\":{\"x_min\":{\"pressure_pa\":0.01},\"x_max\":{\"pressure_pa\":0},\"z_min\":\"periodic\"}}}")!)!;
            Assert.NotNull(bad["error"]);
        }

        [Fact]
        public void AFastFlowPastABlockStaysAFlowOrStopsAtOnce()
        {
            // the Main session's case: air at 0.5 m/s through a 200 × 40 × 40 mm box on 2.5 mm cells past a 20 mm cube. The cell
            // Reynolds number is past what the lattice holds: Smagorinsky's model damps what a cell cannot carry, and a field that
            // goes to NaN anyway stops the run at once with why, not after every step
            var cfd = new WorldCfd
            {
                Min = new[] { 0.0, 0, 0 }, Max = new[] { 0.2, 0.04, 0.04 }, Fluid = "air",
                Faces = { new WorldCfdFace { Face = "x_min", Kind = FlowFace.Velocity, VelocityMs = new[] { 0.5, 0, 0 } }, new WorldCfdFace { Face = "x_max", Kind = FlowFace.Pressure } },
                Regions = { new WorldCfdRegion { Min = new[] { 0.09, 0.01, 0.01 }, Max = new[] { 0.11, 0.03, 0.03 }, Kind = FlowRegion.Solid } },
            };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var a = cfd.Run();
                _out.WriteLine($"{watch.Elapsed.TotalSeconds:F1} s, {a.Steps} steps, converged {a.Converged}; in {a.Faces[0].FlowM3s:E3} m³/s, drop {a.PressureDropPa:F4} Pa, vmax {a.MaxSpeedMs:F3} m/s; " + string.Join(" / ", a.Notes));
                Assert.True(double.IsFinite(a.Faces[0].FlowM3s) && double.IsFinite(a.PressureDropPa) && double.IsFinite(a.MaxSpeedMs));
                Assert.InRange(a.Faces[0].FlowM3s / (0.5 * 0.04 * 0.04), 0.97, 1.03);
            }
            catch (ArgumentException ex)
            {
                _out.WriteLine($"stopped after {watch.Elapsed.TotalSeconds:F1} s: {ex.Message}");
                Assert.Equal(DuctFlow.Diverged, ex.Message);
                Assert.True(watch.Elapsed.TotalSeconds < 30);
            }
        }
    }
}
