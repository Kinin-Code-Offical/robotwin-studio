using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kompozit] A laminate through the API (docs/gelistirici/tasarim/test-api-0.14-kalan.md, 2): part.laminate stacks plies
    /// (a library ply or one given by its moduli and strengths, an angle, a thickness) from the bottom up, and gives its A, B
    /// and D matrices, its midplane strains and curvatures under force and moment resultants, each ply's stresses in its
    /// material axes at its bottom and top with Tsai–Wu's and Hashin's indices, and the first ply to fail with the load
    /// factor at which it does and the resultants then. [kompozit-2] With panel, the same laminate as a flat panel of laminate
    /// shells under a pressure or a force across it: its deflection and each ply's worst stresses over the panel; with
    /// delamination, the panel as two sublaminates bonded by a cohesive interface above a ply, under its load raised step by
    /// step: where and at what load the interface starts to soften, fails and what it takes.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartLaminateMethods()
        {
            Add("part.laminate", "{plies: [{material (T300/5208 | AS/3501 | Scotchply 1002) | {name?, e1 GPa, e2 GPa, g12 GPa, nu12, xt MPa, xc MPa, yt MPa, yc MPa, s MPa}, angle_deg, thickness_mm?}], n?: [Nx, Ny, Nxy] N/mm, m?: [Mx, My, Mxy] N·mm/mm, panel?: {width_mm, height_mm, edges?: simple | clamped | free | {left: simple|clamped|free, right: simple|clamped|free, bottom: simple|clamped|free, top: simple|clamped|free}, pressure_pa?, force?: {x_mm, y_mm, n}, elements?=24, delamination?: {after_ply?, toughness_j_m2?: [i, ii], strength_mpa?: [i, ii], crack?: {x_mm: [from, to], y_mm: [from, to]}, push?: {x_mm?, y_mm?, mm}, steps?=10}}} → {thickness_mm, abd{a N/mm, b N, d N·mm}, strains[3], curvatures[3] 1/mm, plies[{ply, angle_deg, z_mm, s1, s2, t12 MPa, tsai_wu, hashin, mode}], first_ply{ply, factor, n, m}, materials[], panel?{elements[2], deflection_max_mm, at_mm[2], deflection_centre_mm, plies[{ply, tsai_wu, at_mm, s1, s2, t12 MPa}], first_ply{ply, factor, at_mm}, delamination?{after_ply, onset_factor, gives_way_factor?, peak_force_n?, steps[{factor, force_n?, deflection_max_mm, opening_max_mm, delaminated_mm2, softening_mm2, dissipated_mj, by, stood}], delaminated_mm2, extent_mm?{x[2], y[2]}, damage[rows], seconds}, seconds}}", LaminateCall);
        }

        private static LaminatePly PlyOf(JsonNode? node, string at)
        {
            if (node is JsonValue v && v.TryGetValue(out string? name))
                return Lamina.Library.ContainsKey(name ?? "") ? new LaminatePly { Material = name! } : throw ApiException.Missing("material", name ?? "", Lamina.Library.Keys);
            if (node is JsonObject o)
            {
                double Need(string key) => J.Num(o, key) is { } x && x > 0 ? x : throw ApiException.BadParam(at + "." + key, "above 0");
                return new LaminatePly
                {
                    Material = J.Str(o, "name") ?? "ply",
                    Custom = new LaminaData
                    {
                        Name = J.Str(o, "name") ?? "ply", E1Gpa = Need("e1"), E2Gpa = Need("e2"), G12Gpa = Need("g12"), Nu12 = J.Num(o, "nu12", 0, 0.5) ?? 0.3,
                        XtMpa = Need("xt"), XcMpa = Need("xc"), YtMpa = Need("yt"), YcMpa = Need("yc"), SMpa = Need("s")
                    }
                };
            }

            throw ApiException.BadParam(at, "a library ply's name (" + string.Join(", ", Lamina.Library.Keys) + ") or {e1, e2, g12, nu12, xt, xc, yt, yc, s}");
        }

        private static double[] Three(JsonObject? p, string key)
        {
            if (J.Get(p, key) is null) return new double[3];
            if (!(J.Get(p, key) is JsonArray a) || a.Count != 3 || !a.All(x => x is JsonValue jv && jv.TryGetValue(out double _))) throw ApiException.BadParam(key, "three numbers");
            return a.Select(x => (double)x!).ToArray();
        }

        private JsonNode LaminateCall(JsonObject? p)
        {
            if (!(J.Get(p, "plies") is JsonArray plies) || plies.Count == 0) throw ApiException.BadParam("plies", "at least one ply: {material, angle_deg, thickness_mm?}");
            if (plies.Count > 400) throw ApiException.BadParam("plies", "at most 400 plies");
            // the same laminate a part keeps (ModelObject.Laminate)
            var lam = new PartLaminate { N = Three(p, "n"), M = Three(p, "m") };
            for (int i = 0; i < plies.Count; i++)
            {
                if (!(plies[i] is JsonObject ply)) throw ApiException.BadParam("plies[" + i + "]", "{material, angle_deg, thickness_mm?}");
                var lp = PlyOf(J.Get(ply, "material"), "plies[" + i + "].material");
                lp.AngleDeg = J.Num(ply, "angle_deg", -360, 360) ?? 0;
                lp.ThicknessMm = J.Num(ply, "thickness_mm", 1e-4, 100) ?? 0;
                lam.Plies.Add(lp);
            }

            var a = lam.Analyze();
            JsonArray Block(double[] b) => new JsonArray(Enumerable.Range(0, 3).Select(i => (JsonNode)J.Arr(new[] { b[3 * i], b[3 * i + 1], b[3 * i + 2] })).ToArray());
            var result = new JsonObject
            {
                ["thickness_mm"] = J.N(a.ThicknessMm),
                ["abd"] = new JsonObject { ["a"] = Block(a.A), ["b"] = Block(a.B), ["d"] = Block(a.D) },   // N/mm, N, N·mm
                ["strains"] = J.Arr(a.Strains),
                ["curvatures"] = J.Arr(a.Curvatures),
                ["plies"] = new JsonArray(a.Plies.Select(s => (JsonNode)new JsonObject
                {
                    ["ply"] = s.Ply, ["angle_deg"] = J.N(s.AngleDeg), ["material"] = s.Material, ["z_mm"] = J.N(s.ZMm),
                    ["s1"] = J.N(s.S1), ["s2"] = J.N(s.S2), ["t12"] = J.N(s.T12), ["tsai_wu"] = J.N(s.TsaiWu), ["hashin"] = J.N(s.Hashin), ["mode"] = s.Mode
                }).ToArray()),
                ["materials"] = new JsonArray(Lamina.Library.Keys.Select(k => (JsonNode)k).ToArray())
            };
            if (a.FirstPly >= 0)
                result["first_ply"] = new JsonObject { ["ply"] = a.FirstPly, ["factor"] = J.N(a.FirstPlyFactor), ["n"] = J.Arr(a.FirstN), ["m"] = J.Arr(a.FirstM) };
            if (J.Get(p, "panel") is JsonNode panel)
                result["panel"] = PanelCall(panel as JsonObject ?? throw ApiException.BadParam("panel", "{width_mm, height_mm, edges?, pressure_pa?, force?, elements?, delamination?}"), lam);
            return result;
        }

        private static PanelEdge EdgeOf(JsonNode? node, string at)
        {
            string? how = node is JsonValue v && v.TryGetValue(out string? text) ? text : null;
            return how switch
            {
                null when node is null => PanelEdge.Simple,
                "simple" => PanelEdge.Simple,
                "clamped" => PanelEdge.Clamped,
                "free" => PanelEdge.Free,
                _ => throw ApiException.BadParam(at, "simple, clamped or free")
            };
        }

        /// <summary>
        /// [kompozit-2] The laminate as a flat panel of laminate shells (Analysis/Fem/LaminateShell.cs): its edges simply
        /// supported, clamped or free, a pressure over it and a force at a point across it; its deflection and each ply's worst
        /// Tsai–Wu index over its elements, and the first ply to fail with the load factor at which it does.
        /// </summary>
        private static JsonObject PanelCall(JsonObject panel, PartLaminate part)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var lam = part.ToLaminate();
            double width = (J.Num(panel, "width_mm", 1e-3, 1e5) ?? throw ApiException.BadParam("panel.width_mm", "the panel's width along x, mm")) * 1e-3;
            double height = (J.Num(panel, "height_mm", 1e-3, 1e5) ?? throw ApiException.BadParam("panel.height_mm", "the panel's height along y, mm")) * 1e-3;
            PanelEdge left, right, bottom, top;
            var edges = J.Get(panel, "edges");
            if (edges is JsonObject e)
            {
                left = EdgeOf(J.Get(e, "left"), "panel.edges.left");
                right = EdgeOf(J.Get(e, "right"), "panel.edges.right");
                bottom = EdgeOf(J.Get(e, "bottom"), "panel.edges.bottom");
                top = EdgeOf(J.Get(e, "top"), "panel.edges.top");
            }
            else left = right = bottom = top = EdgeOf(edges, "panel.edges");

            var all = new[] { left, right, bottom, top };
            if (!all.Contains(PanelEdge.Clamped) && all.Count(x => x == PanelEdge.Simple) < 2)
                throw ApiException.BadParam("panel.edges", "the panel is not held across: one clamped edge or two simply supported ones at least");
            int most = J.Int(panel, "elements", 24);
            if (most < 2 || most > 64) throw ApiException.BadParam("panel.elements", "2 to 64 elements along the longer side");
            int nx = width >= height ? most : Math.Max(2, (int)Math.Round(most * width / height));
            int ny = height >= width ? most : Math.Max(2, (int)Math.Round(most * height / width));
            var shell = new LaminateShell(lam, width, height, nx, ny) { InPlaneSpring = 1e-9 };
            shell.Hold(left, right, bottom, top);
            double pressure = J.Num(panel, "pressure_pa") ?? 0;
            if (pressure != 0) shell.Pressure((x, y) => pressure);
            bool forced = false;
            int fi = -1, fj = -1;
            double force = 0;
            if (J.Get(panel, "force") is JsonNode fn)
            {
                if (!(fn is JsonObject f)) throw ApiException.BadParam("panel.force", "{x_mm, y_mm, n}");
                double fx = (J.Num(f, "x_mm", 0, width * 1e3) ?? width * 500) * 1e-3, fy = (J.Num(f, "y_mm", 0, height * 1e3) ?? height * 500) * 1e-3;
                force = J.Num(f, "n") ?? throw ApiException.BadParam("panel.force.n", "the force across the panel, N (+ along z)");
                fi = (int)Math.Round(fx / width * nx);
                fj = (int)Math.Round(fy / height * ny);
                shell.Force(shell.Node(fi, fj), 0, 0, force);
                forced = force != 0;
            }

            bool pushed = J.Get(panel, "delamination") is JsonObject dl && J.Get(dl, "push") != null;
            if (pressure == 0 && !forced && !pushed) throw ApiException.BadParam("panel", "a load: pressure_pa, force or delamination.push");
            try
            {
                shell.Solve();
            }
            catch (InvalidOperationException ex)
            {
                throw ApiException.BadParam("panel.edges", Told.Of(ex).English);
            }

            int deepest = 0;
            for (int node = 0; node < shell.Nodes; node++)
                if (Math.Abs(shell.W(node)) > Math.Abs(shell.W(deepest))) deepest = node;
            var (dx, dy) = shell.Position(deepest);
            double centre = 0;
            {
                // the middle of the panel, between the nodes round it where the counts are odd
                double cx = nx / 2.0, cy = ny / 2.0;
                int i0 = (int)Math.Floor(cx), j0 = (int)Math.Floor(cy), i1 = (int)Math.Ceiling(cx), j1 = (int)Math.Ceiling(cy);
                centre = (shell.W(shell.Node(i0, j0)) + shell.W(shell.Node(i1, j0)) + shell.W(shell.Node(i0, j1)) + shell.W(shell.Node(i1, j1))) / 4;
            }

            int plies = lam.Plies.Count;
            var worst = new (double Index, double X, double Y, double S1, double S2, double T12)[plies];
            for (int k = 0; k < plies; k++) worst[k] = (double.NegativeInfinity, 0, 0, 0, 0, 0);
            int firstPly = -1;
            double least = double.PositiveInfinity, fxAt = 0, fyAt = 0;
            for (int ej = 0; ej < ny; ej++)
            for (int ei = 0; ei < nx; ei++)
            {
                var (stresses, first, reserve) = shell.PlyStresses(ei, ej);
                double x = (ei + 0.5) * width / nx, y = (ej + 0.5) * height / ny;
                foreach (var (ply, _, s1, s2, t12) in stresses)
                {
                    double index = lam.Plies[ply].Material.TsaiWu(s1, s2, t12);
                    if (index > worst[ply].Index) worst[ply] = (index, x, y, s1, s2, t12);
                }

                if (reserve < least)
                {
                    least = reserve;
                    firstPly = first;
                    fxAt = x;
                    fyAt = y;
                }
            }

            var answer = new JsonObject
            {
                ["elements"] = new JsonArray(nx, ny),
                ["deflection_max_mm"] = J.N(shell.W(deepest) * 1e3),
                ["at_mm"] = J.Arr(new[] { dx * 1e3, dy * 1e3 }),
                ["deflection_centre_mm"] = J.N(centre * 1e3),
                ["plies"] = new JsonArray(Enumerable.Range(0, plies).Select(k => (JsonNode)new JsonObject
                {
                    ["ply"] = k, ["tsai_wu"] = J.N(worst[k].Index), ["at_mm"] = J.Arr(new[] { worst[k].X * 1e3, worst[k].Y * 1e3 }),
                    ["s1"] = J.N(worst[k].S1 / 1e6), ["s2"] = J.N(worst[k].S2 / 1e6), ["t12"] = J.N(worst[k].T12 / 1e6)
                }).ToArray())
            };
            if (firstPly >= 0 && double.IsFinite(least))
                answer["first_ply"] = new JsonObject { ["ply"] = firstPly, ["factor"] = J.N(least), ["at_mm"] = J.Arr(new[] { fxAt * 1e3, fyAt * 1e3 }) };
            if (J.Get(panel, "delamination") is JsonNode dn)
            {
                var d = dn as JsonObject ?? throw ApiException.BadParam("panel.delamination", "{after_ply?, toughness_j_m2?, strength_mpa?, crack?, steps?}");
                answer["delamination"] = DelaminationCall(d, part, width, height, nx, ny, new[] { left, right, bottom, top }, pressure, fi, fj, force);
            }

            answer["seconds"] = J.N(clock.Elapsed.TotalSeconds);
            return answer;
        }

        /// <summary>
        /// [kompozit-2] The panel as two sublaminates, the plies up to <c>after_ply</c> and those above, bonded by a cohesive
        /// interface (Analysis/Fem/DelaminatingPanel.cs), on the same edges and elements, followed along its path to its whole
        /// load: in equal shares of it while the interface takes little, past that by the energy the interface takes, so that
        /// where the delamination runs and the load falls the path is followed too (<see cref="DelaminatingPanel.Advance"/>).
        /// It gives the load factor at which the interface starts to soften (from the response to a thousandth of the load,
        /// which grows with the load until then), the largest one where the load falls after it (the panel gives way there),
        /// and at each step the deflection, how far the layers stand apart, the areas failed and softening and the energy
        /// taken; at the end each node's damage. With push a point is pushed across the panel instead (a quasi-static
        /// indentation, ASTM D6264): the same path under a force on it, until it is as deep as asked, each step's force on it.
        /// </summary>
        private static JsonObject DelaminationCall(JsonObject d, PartLaminate part, double width, double height, int nx, int ny, PanelEdge[] edges, double pressure, int fi, int fj, double force)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int count = part.Plies.Count;
            if (count < 2) throw ApiException.BadParam("panel.delamination", "two plies at least: one either side of the interface");
            int after = J.Int(d, "after_ply", count / 2 - 1);
            if (after < 0 || after > count - 2) throw ApiException.BadParam("panel.delamination.after_ply", "0 to " + (count - 2) + ": the interface above that ply");
            double[] Pair(string key, double first, double second)
            {
                var node = J.Get(d, key);
                if (node is null) return new[] { first, second };
                if (!(node is JsonArray a) || a.Count != 2 || !a.All(x => x is JsonValue v && v.TryGetValue(out double y) && y > 0))
                    throw ApiException.BadParam("panel.delamination." + key, "two numbers above 0: opening (mode I), sliding (mode II)");
                return new[] { (double)a[0]!, (double)a[1]! };
            }

            var toughness = Pair("toughness_j_m2", 352, 1002);
            var strength = Pair("strength_mpa", 30, 60);
            int steps = J.Int(d, "steps", 10);
            if (steps < 1 || steps > 100) throw ApiException.BadParam("panel.delamination.steps", "1 to 100");
            var lower = new PartLaminate { Plies = part.Plies.Take(after + 1).ToList() };
            var upper = new PartLaminate { Plies = part.Plies.Skip(after + 1).ToList() };
            var dp = new DelaminatingPanel(lower.ToLaminate(), upper.ToLaminate(), width, height, nx, ny)
            {
                ToughnessI = toughness[0], ToughnessII = toughness[1], StrengthI = strength[0] * 1e6, StrengthII = strength[1] * 1e6, InPlaneSpring = 1e-9
            };
            dp.Hold(edges[0], edges[1], edges[2], edges[3]);
            if (J.Get(d, "crack") is JsonNode cn)
            {
                var c = cn as JsonObject ?? throw ApiException.BadParam("panel.delamination.crack", "{x_mm: [from, to], y_mm: [from, to]}");
                (double From, double To) Span(string key, double size)
                {
                    var node = J.Get(c, key);
                    if (node is null) return (0, size);
                    if (!(node is JsonArray a) || a.Count != 2 || !a.All(x => x is JsonValue v && v.TryGetValue(out double _)) || (double)a[0]! > (double)a[1]!)
                        throw ApiException.BadParam("panel.delamination.crack." + key, "[from, to] mm, from ≤ to");
                    return ((double)a[0]! * 1e-3, (double)a[1]! * 1e-3);
                }

                var (x0, x1) = Span("x_mm", width);
                var (y0, y1) = Span("y_mm", height);
                double slack = 1e-9 * Math.Max(width, height);
                dp.Unbond((x, y) => x >= x0 - slack && x <= x1 + slack && y >= y0 - slack && y <= y1 + slack);
            }

            int pushAt = -1;
            double depth = 0;
            if (J.Get(d, "push") is JsonNode pn)
            {
                var push = pn as JsonObject ?? throw ApiException.BadParam("panel.delamination.push", "{x_mm?, y_mm?, mm}");
                double px = (J.Num(push, "x_mm", 0, width * 1e3) ?? width * 500) * 1e-3, py = (J.Num(push, "y_mm", 0, height * 1e3) ?? height * 500) * 1e-3;
                depth = (J.Num(push, "mm") is { } mm && mm != 0 ? mm : throw ApiException.BadParam("panel.delamination.push.mm", "how far the point is pushed, mm (+ along z: the lower layer from below; −: the upper from above)")) * 1e-3;
                pushAt = dp.Node((int)Math.Round(px / width * nx), (int)Math.Round(py / height * ny));
                dp.Force(pushAt, Math.Sign(depth));   // a newton along the push: the load factor is the force on the point
            }
            else
            {
                if (pressure != 0) dp.Pressure((x, y) => pressure);
                if (fi >= 0 && force != 0) dp.Force(dp.Node(fi, fj), force);
            }

            // how far along the run is: the load factor, or the pushed point's share of its depth
            double Along() => pushAt < 0 ? dp.LoadFactor : dp.W(pushAt, depth > 0 ? 0 : 1) / depth;

            // until the first node starts to soften the response grows with the load (the contact where the layers are not
            // bonded too: pressed or apart, it scales), so a thousandth of the load gives where that is
            dp.LoadFactor = 1e-3;
            dp.Solve();
            double ratio = dp.OnsetRatio(), unit = Along() / 1e-3;
            // along the path: equal shares of the way while the interface takes little, past that by the energy it takes (a
            // step's at most what the whole interface takes in sliding, shared over eight times the steps), the load falling
            // where the delamination runs, until the whole load (or push) is reached
            double energy = Math.Max(toughness[0], toughness[1]) * width * height / (8 * steps), peak = 0, givesWay = double.NaN;
            var rows = new JsonArray();
            for (int s = 1; s <= 10 * steps && Along() < 1 - 1e-9; s++)
            {
                double secant = dp.LoadFactor > 0 && Along() > 0 ? Along() / dp.LoadFactor : unit;
                dp.Advance(Math.Min(1.0 / steps / unit, (1 - Along()) / secant), energy);
                peak = Math.Max(peak, dp.LoadFactor);
                if (pushAt < 0 && double.IsNaN(givesWay) && dp.LoadFactor < peak * (1 - 1e-3)) givesWay = peak;
                double deepest = 0, apart = 0;
                for (int node = 0; node < dp.Nodes; node++)
                {
                    for (int layer = 0; layer < 2; layer++)
                        if (Math.Abs(dp.W(node, layer)) > Math.Abs(deepest)) deepest = dp.W(node, layer);
                    apart = Math.Max(apart, dp.W(node, 1) - dp.W(node, 0));
                }

                var row = new JsonObject { ["factor"] = J.N(Along()) };
                if (pushAt >= 0) row["force_n"] = J.N(Math.Sign(depth) * dp.LoadFactor);
                row["deflection_max_mm"] = J.N(deepest * 1e3);
                row["opening_max_mm"] = J.N(apart * 1e3);
                row["delaminated_mm2"] = J.N(dp.Failed() * 1e6);
                row["softening_mm2"] = J.N(dp.Softening() * 1e6);
                row["dissipated_mj"] = J.N(dp.Dissipated() * 1e3);
                row["by"] = dp.ByEnergy ? "energy" : "load";
                row["stood"] = dp.Stood;
                rows.Add(row);
            }

            var answer = new JsonObject { ["after_ply"] = after };
            if (ratio > 0) answer["onset_factor"] = J.N(1e-3 / ratio * unit);
            if (!double.IsNaN(givesWay)) answer["gives_way_factor"] = J.N(givesWay);
            if (pushAt >= 0) answer["peak_force_n"] = J.N(Math.Sign(depth) * peak);
            answer["steps"] = rows;
            answer["delaminated_mm2"] = J.N(dp.Failed() * 1e6);
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            var damage = new JsonArray();
            for (int j = 0; j <= ny; j++)
            {
                var row = new JsonArray();
                for (int i = 0; i <= nx; i++)
                {
                    int node = dp.Node(i, j);
                    double dmg = dp.Damage(node);
                    row.Add(J.N(Math.Round(dmg, 3)));
                    if (dmg < 1 || !dp.Bonded(node)) continue;   // failed, not the starter crack
                    var (x, y) = dp.Position(node);
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }

                damage.Add(row);
            }

            if (minX <= maxX) answer["extent_mm"] = new JsonObject { ["x"] = J.Arr(new[] { minX * 1e3, maxX * 1e3 }), ["y"] = J.Arr(new[] { minY * 1e3, maxY * 1e3 }) };
            answer["damage"] = damage;
            answer["seconds"] = J.N(clock.Elapsed.TotalSeconds);
            return answer;
        }
    }
}
