using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;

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

        private static Lamina LaminaOf(JsonNode? node, string at)
        {
            if (node is JsonValue v && v.TryGetValue(out string? name))
                return Lamina.Library.TryGetValue(name ?? "", out var lib) ? lib : throw ApiException.Missing("material", name ?? "", Lamina.Library.Keys);
            if (node is JsonObject o)
            {
                double Need(string key, double scale) => (J.Num(o, key) is { } x && x > 0 ? x : throw ApiException.BadParam(at + "." + key, "above 0")) * scale;
                return new Lamina
                {
                    Name = J.Str(o, "name") ?? "ply", E1 = Need("e1", 1e9), E2 = Need("e2", 1e9), G12 = Need("g12", 1e9), Nu12 = J.Num(o, "nu12", 0, 0.5) ?? 0.3,
                    Xt = Need("xt", 1e6), Xc = Need("xc", 1e6), Yt = Need("yt", 1e6), Yc = Need("yc", 1e6), S = Need("s", 1e6)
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
            var lam = new Laminate();
            for (int i = 0; i < plies.Count; i++)
            {
                if (!(plies[i] is JsonObject ply)) throw ApiException.BadParam("plies[" + i + "]", "{material, angle_deg, thickness_mm?}");
                var m = LaminaOf(J.Get(ply, "material"), "plies[" + i + "].material");
                double angle = J.Num(ply, "angle_deg", -360, 360) ?? 0;
                double t = J.Num(ply, "thickness_mm", 1e-4, 100) is { } mm ? mm * 1e-3 : m.PlyThickness;
                lam.Ply(m, angle, t);
            }

            var n = Three(p, "n").Select(x => x * 1000).ToArray();   // N/mm → N/m
            var mo = Three(p, "m");   // N·mm/mm = N = N·m/m
            var abd = lam.Abd();
            var response = lam.Response(n[0], n[1], n[2], mo[0], mo[1], mo[2]);
            bool loaded = n.Any(x => x != 0) || mo.Any(x => x != 0);
            var (stresses, first, reserve) = lam.PlyStresses(response);
            JsonArray Block(int r0, int c0, double scale) => new JsonArray(Enumerable.Range(0, 3).Select(i => (JsonNode)J.Arr(Enumerable.Range(0, 3).Select(j => abd[r0 + i, c0 + j] * scale).ToArray())).ToArray());
            var result = new JsonObject
            {
                ["thickness_mm"] = J.N(lam.Thickness * 1000),
                ["abd"] = new JsonObject { ["a"] = Block(0, 0, 1e-3), ["b"] = Block(0, 3, 1), ["d"] = Block(3, 3, 1e3) },   // N/mm, N, N·mm
                ["strains"] = J.Arr(new[] { response[0], response[1], response[2] }),
                ["curvatures"] = J.Arr(new[] { response[3] * 1e-3, response[4] * 1e-3, response[5] * 1e-3 }),
                ["plies"] = new JsonArray(stresses.Select(s =>
                {
                    var m = lam.Plies[s.Ply].Material;
                    var (h, mode) = m.Hashin(s.S1, s.S2, s.T12);
                    return (JsonNode)new JsonObject
                    {
                        ["ply"] = s.Ply, ["angle_deg"] = J.N(lam.Plies[s.Ply].Angle), ["material"] = m.Name, ["z_mm"] = J.N(s.Z * 1000),
                        ["s1"] = J.N(s.S1 / 1e6), ["s2"] = J.N(s.S2 / 1e6), ["t12"] = J.N(s.T12 / 1e6),
                        ["tsai_wu"] = J.N(m.TsaiWu(s.S1, s.S2, s.T12)), ["hashin"] = J.N(h), ["mode"] = mode
                    };
                }).ToArray()),
                ["materials"] = new JsonArray(Lamina.Library.Keys.Select(k => (JsonNode)k).ToArray())
            };
            if (loaded && double.IsFinite(reserve))
                result["first_ply"] = new JsonObject
                {
                    ["ply"] = first, ["factor"] = J.N(reserve),
                    ["n"] = J.Arr(n.Select(x => x * reserve / 1000).ToArray()), ["m"] = J.Arr(mo.Select(x => x * reserve).ToArray())
                };
            return result;
        }
    }
}
