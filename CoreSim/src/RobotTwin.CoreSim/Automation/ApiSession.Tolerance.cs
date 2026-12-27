using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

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
            Add("assembly.tolerance", "{dims?: [{name?, nominal_mm, lower_mm & upper_mm | class (an ISO 286 class at the nominal: g6, H7), direction: integer = 1 (−1 takes from the gap), distribution: normal|uniform = normal, material?, temperature_c=20}], from?: {…}, to?: {…} (two parallel faces of the assembly as world.edit's mate takes them: the dimensions between them are found through its mates), chain?: string (one kept by world.edit's tolerance, instead), grade: string = m (f, m, c, v of ISO 2768-1, an ISO 286 class or ±0.1), own?: {…} (a dimension's own tolerance by its key), least_mm?: number, most_mm?: number, temperature_c?: number, limit_mm=0, runs=10000, seed=1} → {nominal_mm, mean_mm, worst{min_mm, max_mm}, rss{sigma_mm, min_mm, max_mm, below_limit}, monte_carlo{runs, mean_mm, sigma_mm, min_mm, max_mm, below_limit}, outside?, dims?[{key, name, kind: part|distance|limits|play, part?, mate?, nominal_mm, lower_mm, upper_mm, direction, share, tolerance?, from, to}]} — a dimension chain's gap: worst case, root sum of squares (±3σ) and Monte Carlo, each dimension grown by its thermal expansion from 20 °C", p =>
            {
                if (J.Has(p, "from") || J.Has(p, "to") || J.Has(p, "chain")) return ToleranceOfChain(p);
                var stack = new ToleranceStack();
                foreach (string other in ChainSettings.Fields)
                    if (J.Has(p, other)) throw ApiException.BadParam(other, "it is a chain's: give its two faces by from and to, or a kept one by chain");
                if (p["dims"] is not JsonArray dims || dims.Count == 0) throw ApiException.BadParam("dims", "one dimension at least, or two faces of the assembly by from and to");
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

                return Reckoned(p, stack);
            });
        }

        /// <summary>A chain's gap as its three reckonings give it.</summary>
        private static JsonObject Reckoned(JsonObject p, ToleranceStack stack)
        {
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
        }

        // ------------------------------------------------------------------ [tolerans-zinciri] a chain found through the mates

        /// <summary>A chain's fields; a class of its own, so that world.edit's table (another file of this one) finds them made.</summary>
        private static class ChainSettings
        {
            public static readonly string[] Fields = { "name", "from", "to", "grade", "own", "least_mm", "most_mm", "temperature_c" };
        }

        private JsonObject ToleranceOfChain(JsonObject p)
        {
            var doc = Design(WorldOnly("assembly.tolerance"));
            if (J.Has(p, "dims")) throw ApiException.BadParam("dims", "the dimensions between from and to are the mates'; give one or the other");
            var had = J.Str(p, "chain") is { } key ? ChainNamed(doc, key) : null;
            var chain = ChainOf(doc, p, had);
            var loop = LoopOf(doc, chain, p);
            var stack = loop.Stack(doc, chain);
            var said = Reckoned(p, stack);
            if (chain.Least != null || chain.Most != null) said["outside"] = J.N(stack.ShareOutside(chain.Least, chain.Most));
            said["dims"] = new JsonArray(loop.Links.Select((link, i) =>
            {
                var d = stack.Dimensions[i];
                var row = new JsonObject
                {
                    ["key"] = link.Key, ["name"] = d.Name, ["kind"] = link.Part != null ? "part" : link.Play ? "play" : link.Fixed != null ? "limits" : "distance",
                    ["nominal_mm"] = J.N(d.Nominal * 1000), ["lower_mm"] = J.N(d.Lower * 1000), ["upper_mm"] = J.N(d.Upper * 1000), ["direction"] = d.Direction,
                    ["share"] = J.N(stack.ShareOf(d)), ["from"] = J.V(link.From), ["to"] = J.V(link.To)
                };
                if (link.Part != null) row["part"] = link.Part;
                if (link.Mate != null) row["mate"] = link.Mate;
                if (chain.Own.TryGetValue(link.Key, out string? own)) row["tolerance"] = own;
                else if (link.Fixed == null) row["tolerance"] = chain.Grade;
                return (JsonNode)row;
            }).ToArray());
            return said;
        }

        /// <summary>world.edit's "tolerance": a chain kept with the assembly, changed or taken off.</summary>
        private JsonNode EditTolerance(WorldDocument doc, JsonObject op)
        {
            var had = J.Str(op, "chain") is { } key ? ChainNamed(doc, key) : null;
            if (J.Bool(op, "remove", false))
            {
                if (had == null) throw ApiException.BadParam("chain", "the chain to remove, by its id");
                doc.ToleranceChains!.Remove(had);
                if (doc.ToleranceChains.Count == 0) doc.ToleranceChains = null;
                return had.Id;
            }

            var next = ChainOf(doc, op, had);
            next.Name = J.Str(op, "name") ?? (next.Name.Length > 0 ? next.Name : next.Id);
            LoopOf(doc, next, op);
            var all = doc.ToleranceChains ??= new List<ToleranceChain>();
            if (had != null) all[all.IndexOf(had)] = next;
            else all.Add(next);
            return next.Id;
        }

        internal static JsonObject DescribeChain(ToleranceChain c)
        {
            static JsonObject Face(MateFeature f) => new JsonObject { ["object"] = f.Object, ["kind"] = f.Kind.ToString().ToLowerInvariant(), ["at"] = J.V(f.Origin), ["direction"] = J.V(f.Direction) };
            var r = new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["from"] = Face(c.From), ["to"] = Face(c.To), ["grade"] = c.Grade };
            if (c.Own.Count > 0) r["own"] = new JsonObject(c.Own.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new KeyValuePair<string, JsonNode?>(x.Key, x.Value)));
            if (c.Least is { } least) r["least_mm"] = J.N(least * 1000);
            if (c.Most is { } most) r["most_mm"] = J.N(most * 1000);
            if (c.TemperatureC is { } t) r["temperature_c"] = J.N(t);
            return r;
        }

        private static ToleranceChain ChainNamed(WorldDocument doc, string key) =>
            doc.ToleranceChains?.FirstOrDefault(c => c.Id == key) ?? doc.ToleranceChains?.FirstOrDefault(c => c.Name == key)
            ?? throw ApiException.Missing("chain", key, (doc.ToleranceChains ?? new List<ToleranceChain>()).Select(c => c.Id));

        private ToleranceChain ChainOf(WorldDocument doc, JsonObject p, ToleranceChain? had)
        {
            var c = had?.Clone() ?? new ToleranceChain { Id = ToleranceChain.NewId(doc) };
            if (had == null || J.Has(p, "from")) c.From = FeatureOf(doc, p, "from");
            if (had == null || J.Has(p, "to")) c.To = FeatureOf(doc, p, "to");
            if (J.Str(p, "grade") is { } grade) c.Grade = grade.Trim();
            if (J.Has(p, "own"))
            {
                if (J.Get(p, "own") is not JsonObject own) throw ApiException.BadParam("own", "an object: {key of a dimension: its tolerance}");
                foreach (var (key, _) in own)
                    if (J.Str(own, key) is { } text && text.Trim().Length > 0) c.Own[key] = text.Trim();
                    else c.Own.Remove(key);   // "" or null: the chain's again
            }

            if (J.Has(p, "least_mm")) c.Least = J.Num(p, "least_mm", -1e6, 1e6) / 1000;
            if (J.Has(p, "most_mm")) c.Most = J.Num(p, "most_mm", -1e6, 1e6) / 1000;
            if (c.Least > c.Most) throw ApiException.BadParam("most_mm", "the most under the least");
            if (J.Has(p, "temperature_c")) c.TemperatureC = J.Celsius(p, "temperature_c", 20);
            return c;
        }

        /// <summary>A chain's dimensions, every tolerance of it readable at its size.</summary>
        private ToleranceLoop LoopOf(WorldDocument doc, ToleranceChain chain, JsonObject p)
        {
            var (loop, why) = ToleranceLoop.Between(doc, chain.From, chain.To, ToleranceLoop.RadiusIn(doc, new ApproximateGeometry(doc, _host.Library), _host.Library));
            if (loop == null) throw ApiException.BadParam("to", why!.Value.English);
            if (J.Get(p, "own") is JsonObject own)
                foreach (var (key, _) in own)
                    if (loop.Links.All(l => l.Key != key)) throw ApiException.UnknownName("dimension", key, loop.Links.Select(l => l.Key), "own", "invalid_param");
            foreach (var link in loop.Links)
                try
                {
                    ToleranceLoop.Limits(link, chain);
                }
                catch (ArgumentException e)
                {
                    throw ApiException.BadParam(chain.Own.ContainsKey(link.Key) ? "own." + link.Key : "grade", e.Message.Split('(')[0].Trim());
                }

            return loop;
        }

        /// <summary>[api-sinir] A part's material by its name, or null when none is given: "stel" was reckoned with as PLA.</summary>
        private static StructuralMaterial? Stiff(JsonObject? p, string param) => J.Str(p, param) is not { } name ? null
            : StructuralMaterial.IsKnown(name) ? StructuralMaterial.For(name) : throw ApiException.UnknownMaterial(name,
                StructuralMaterial.Names.Concat(Mechanics.Materials.Names.Where(StructuralMaterial.IsKnown)), param);
    }
}
