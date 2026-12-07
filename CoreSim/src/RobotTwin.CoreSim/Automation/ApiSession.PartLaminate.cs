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
    /// factor at which it does and the resultants then.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddPartLaminateMethods()
        {
            Add("part.laminate", "{plies: [{material (T300/5208 | AS/3501 | Scotchply 1002) | {e1, e2, g12 GPa, nu12, xt, xc, yt, yc, s MPa}, angle_deg, thickness_mm?}], n?: [Nx, Ny, Nxy] N/mm, m?: [Mx, My, Mxy] N·mm/mm} → {thickness_mm, abd{a N/mm, b N, d N·mm}, strains[3], curvatures[3] 1/mm, plies[{ply, angle_deg, z_mm, s1, s2, t12 MPa, tsai_wu, hashin, mode}], first_ply{ply, factor, n, m}, materials[]}", LaminateCall);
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
            return result;
        }
    }
}
