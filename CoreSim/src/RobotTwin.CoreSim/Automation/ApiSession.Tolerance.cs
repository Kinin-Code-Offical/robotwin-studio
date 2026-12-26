using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    public sealed partial class ApiSession
    {
        /// <summary>[tolerans-analiz] assembly.fit and assembly.tolerance: ISO 286 fits and dimension chains (Mechanics/ToleranceStack.cs).</summary>
        private void AddToleranceMethods()
        {
            Add("assembly.fit", "{size_mm, fit (hole/shaft: H7/g6, H7/p6, …), hole_material?, shaft_material?, hole_c=20, shaft_c=20} → {hole{class, lower_um, upper_um}, shaft{…}, min_um, max_um, kind: clearance|transition|interference, at_temperature?{min_um, max_um, kind}} — ISO 286's limits (IT5–IT11; shafts d e f g h js k m n p, holes D E F G H JS; to 500 mm), and the clearance once each part is at its temperature", p =>
            {
                double size = J.ReqNum(p, "size_mm") / 1000;
                string fit = J.ReqStr(p, "fit");
                var parts = fit.Split('/');
                (double Lower, double Upper) h, s;
                (double Min, double Max, string Kind) f;
                try
                {
                    if (parts.Length != 2) throw new ArgumentException("a fit as hole/shaft: H7/g6");
                    h = IsoFits.Deviations(size, parts[0]);
                    s = IsoFits.Deviations(size, parts[1]);
                    f = IsoFits.Fit(size, fit);
                }
                catch (ArgumentException e)
                {
                    throw ApiException.BadParam(e.ParamName == "size" ? "size_mm" : "fit", e.Message.Split('(')[0].Trim());
                }

                var o = new JsonObject
                {
                    ["hole"] = new JsonObject { ["class"] = parts[0].Trim(), ["lower_um"] = J.N(h.Lower * 1e6), ["upper_um"] = J.N(h.Upper * 1e6) },
                    ["shaft"] = new JsonObject { ["class"] = parts[1].Trim(), ["lower_um"] = J.N(s.Lower * 1e6), ["upper_um"] = J.N(s.Upper * 1e6) },
                    ["min_um"] = J.N(f.Min * 1e6),
                    ["max_um"] = J.N(f.Max * 1e6),
                    ["kind"] = f.Kind
                };
                double holeC = J.Celsius(p, "hole_c", 20), shaftC = J.Celsius(p, "shaft_c", 20);
                StructuralMaterial? hole = Stiff(p, "hole_material"), shaft = Stiff(p, "shaft_material");
                foreach (var (given, of, needs) in new[] { ("hole_c", hole, "hole_material"), ("shaft_c", shaft, "shaft_material") })
                    if (of == null && J.Has(p, given)) throw ApiException.BadParam(needs, "what it is made of, to grow at '" + given + "'");
                if (hole != null || shaft != null)
                {
                    double grows = size * ((hole?.Alpha ?? 0) * (holeC - 20) - (shaft?.Alpha ?? 0) * (shaftC - 20));   // one not told of stays as at 20 °C
                    double min = f.Min + grows, max = f.Max + grows;
                    o["at_temperature"] = new JsonObject { ["min_um"] = J.N(min * 1e6), ["max_um"] = J.N(max * 1e6), ["kind"] = min >= 0 ? "clearance" : max <= 0 ? "interference" : "transition" };
                }

                return o;
            });
            Add("assembly.bolt", "{torque_nm?, grip_mm=6, part_material=steel, thread_friction=0.12, head_friction=0.12, face_friction=0.2, delta_t=0} → {preload_n, screw_limit_n, bearing_limit_n, torque_at_limit_nm, screw_stiffness_n_um, part_stiffness_n_um, joint_constant, thermal_change_n, separating_n, slip_n} — an M3 8.8 screw and nut: preload from the torque (VDI 2230), held under the screw's and the part's limits, the joint's stiffnesses (Shigley's frusta), the preload's change with ΔT, the pull that opens it and the shear it slips at", p =>
            {
                var m = Stiff(p, "part_material") ?? StructuralMaterial.For("steel");
                double grip = J.Num(p, "grip_mm", 6) / 1000;
                if (!(grip > 0)) throw ApiException.BadParam("grip_mm", "must be above zero");
                var bolt = new Sandbox.BoltedJoint
                {
                    Grip = grip, PartModulus = m.E, PartYield = Math.Max(m.Yield, m.Crushes), PartAlpha = m.Alpha,
                    ThreadFriction = J.Num(p, "thread_friction", 0, 5) ?? 0.12, HeadFriction = J.Num(p, "head_friction", 0, 5) ?? 0.12, FaceFriction = J.Num(p, "face_friction", 0, 5) ?? 0.2
                };
                double limit = Math.Min(bolt.ScrewLimit, bolt.BearingLimit);
                double torque = J.Num(p, "torque_nm", 0, 1e6) ?? bolt.TorqueFor(limit), warmer = J.Num(p, "delta_t", -2000, 2000) ?? 0;
                double preload = Math.Max(0, bolt.PreloadFor(torque) + bolt.ThermalChange(warmer));
                return new JsonObject
                {
                    ["preload_n"] = J.N(preload), ["screw_limit_n"] = J.N(bolt.ScrewLimit), ["bearing_limit_n"] = J.N(bolt.BearingLimit),
                    ["torque_at_limit_nm"] = J.N(bolt.TorqueFor(limit)), ["screw_stiffness_n_um"] = J.N(bolt.ScrewStiffness * 1e-6), ["part_stiffness_n_um"] = J.N(bolt.PartStiffness * 1e-6),
                    ["joint_constant"] = J.N(bolt.JointConstant), ["thermal_change_n"] = J.N(bolt.ThermalChange(warmer)),
                    ["separating_n"] = J.N(bolt.SeparatingLoad(preload)), ["slip_n"] = J.N(bolt.SlipLoad(preload))
                };
            });
            Add("assembly.contact", "{material_a, material_b=material_a, pressure_kpa, roughness_um=1 (RMS, each surface), roughness_b_um?, air=true} → {solid_w_m2k, gas_w_m2k, total_w_m2k, resistance_m2k_w, regime: plastic|elastic} — two pressed surfaces' thermal contact conductance: Mikic–Yovanovich through the asperities (plastic for metals, elastic for polymers), Yovanovich's gas gap", p =>
            {
                var a = Stiff(p, "material_a") ?? throw ApiException.BadParam("material_a", "required");
                var b = Stiff(p, "material_b") ?? a;
                double pressure = J.ReqNum(p, "pressure_kpa") * 1e3;
                if (!(pressure > 0)) throw ApiException.BadParam("pressure_kpa", "must be above zero");
                double s1 = J.Num(p, "roughness_um", 1) * 1e-6, s2 = (J.Num(p, "roughness_b_um") ?? J.Num(p, "roughness_um", 1)) * 1e-6;
                if (!(s1 > 0) || !(s2 > 0)) throw ApiException.BadParam("roughness_um", "must be above zero");
                bool elastic = Math.Min(a.E, b.E) < 20e9;   // polymers touch elastically
                double hardness = 3 * Math.Min(a.Yield, b.Yield);   // Tabor
                var h = Sandbox.ContactConductance.Of(a.Conductivity, b.Conductivity, s1, s2, hardness, a.E, a.Nu, b.E, b.Nu, pressure, J.Bool(p, "air", true), elastic);
                return new JsonObject
                {
                    ["solid_w_m2k"] = J.N(h.Solid), ["gas_w_m2k"] = J.N(h.Gas), ["total_w_m2k"] = J.N(h.Solid + h.Gas),
                    ["resistance_m2k_w"] = J.N(1 / (h.Solid + h.Gas)), ["regime"] = elastic ? "elastic" : "plastic"
                };
            });
            Add("assembly.tolerance", "{dims: [{name?, nominal_mm, lower_mm & upper_mm | class (an ISO 286 class at the nominal: g6, H7), direction: integer = 1 (−1 takes from the gap), distribution: normal|uniform = normal, material?, temperature_c=20}], limit_mm=0, runs=10000, seed=1} → {nominal_mm, mean_mm, worst{min_mm, max_mm}, rss{sigma_mm, min_mm, max_mm, below_limit}, monte_carlo{runs, mean_mm, sigma_mm, min_mm, max_mm, below_limit}} — a dimension chain's gap: worst case, root sum of squares (±3σ) and Monte Carlo, each dimension grown by its thermal expansion from 20 °C", p =>
            {
                var stack = new ToleranceStack();
                if (p["dims"] is not JsonArray dims || dims.Count == 0) throw ApiException.BadParam("dims", "one dimension at least");
                foreach (var node in dims)
                {
                    if (node is not JsonObject d) throw ApiException.BadParam("dims", "each dimension an object");
                    double nominal = J.ReqNum(d, "nominal_mm") / 1000;
                    double lower, upper;
                    if (J.Str(d, "class") is { } cls)
                    {
                        try
                        {
                            (lower, upper) = IsoFits.Deviations(nominal, cls);
                        }
                        catch (ArgumentException e)
                        {
                            throw ApiException.BadParam("class", e.Message.Split('(')[0].Trim());
                        }
                    }
                    else
                    {
                        lower = J.ReqNum(d, "lower_mm") / 1000;
                        upper = J.ReqNum(d, "upper_mm") / 1000;
                    }

                    if (upper < lower) throw ApiException.BadParam("upper_mm", "the upper limit under the lower");
                    string distribution = J.Str(d, "distribution") ?? "normal";
                    if (distribution != "normal" && distribution != "uniform") throw ApiException.BadParam("distribution", "normal or uniform");
                    int direction = J.Int(d, "direction") ?? 1;
                    if (direction != 1 && direction != -1) throw ApiException.BadParam("direction", "1 or −1");
                    stack.Dimensions.Add(new StackDimension
                    {
                        Name = J.Str(d, "name") ?? "D" + (stack.Dimensions.Count + 1), Nominal = nominal, Lower = lower, Upper = upper, Direction = direction,
                        Distribution = distribution, Alpha = Stiff(d, "material")?.Alpha ?? 0, TemperatureC = J.Celsius(d, "temperature_c", 20)
                    });
                }

                double limit = J.Num(p, "limit_mm", 0) / 1000;
                int runs = J.Int(p, "runs") ?? 10000;
                if (runs < 1 || runs > 1_000_000) throw ApiException.BadParam("runs", "must be within 1 … 1000000");
                var gaps = stack.Sample(runs, J.Int(p, "seed") ?? 1);
                double mcMean = gaps.Average(), mcSigma = Math.Sqrt(gaps.Sum(g => (g - mcMean) * (g - mcMean)) / Math.Max(1, runs - 1));
                var worst = stack.WorstCase;
                return new JsonObject
                {
                    ["nominal_mm"] = J.N(stack.Nominal * 1000),
                    ["mean_mm"] = J.N(stack.Mean * 1000),
                    ["worst"] = new JsonObject { ["min_mm"] = J.N(worst.Min * 1000), ["max_mm"] = J.N(worst.Max * 1000) },
                    ["rss"] = new JsonObject
                    {
                        ["sigma_mm"] = J.N(stack.Sigma * 1000), ["min_mm"] = J.N((stack.Mean - 3 * stack.Sigma) * 1000), ["max_mm"] = J.N((stack.Mean + 3 * stack.Sigma) * 1000),
                        ["below_limit"] = J.N(stack.ShareBelow(limit))
                    },
                    ["monte_carlo"] = new JsonObject
                    {
                        ["runs"] = runs, ["mean_mm"] = J.N(mcMean * 1000), ["sigma_mm"] = J.N(mcSigma * 1000), ["min_mm"] = J.N(gaps.Min() * 1000), ["max_mm"] = J.N(gaps.Max() * 1000),
                        ["below_limit"] = J.N(gaps.Count(g => g < limit) / (double)runs)
                    }
                };
            });
        }

        /// <summary>[api-sinir] A part's material by its name, or null when none is given: "stel" was reckoned with as PLA.</summary>
        private static StructuralMaterial? Stiff(JsonObject? p, string param) => J.Str(p, param) is not { } name ? null
            : StructuralMaterial.IsKnown(name) ? StructuralMaterial.For(name) : throw ApiException.UnknownMaterial(name,
                StructuralMaterial.Names.Concat(Mechanics.Materials.Names.Where(StructuralMaterial.IsKnown)), param);
    }
}
