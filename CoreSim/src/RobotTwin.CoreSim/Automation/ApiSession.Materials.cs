using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [malzeme-api] The materials a body may be of, with what the solvers take them for, and a world's own ones: a library
    /// material copied and changed (world.edit's material), as the app's material editor makes it. A property has one key here,
    /// in the edit and in material.calibrate's answer, so a fitted curve goes into a material as it comes.
    /// </summary>
    public sealed partial class ApiSession
    {
        private void AddMaterialMethods()
        {
            Add("materials.list", "{query?, own?: boolean} → [{name, name_en, own, base?, density, E_pa?, poisson?, yield_pa?, ultimate_pa?, crushes_pa? (pressed, of one that breaks without flowing), elongation?, fatigue_pa?, endurance_limit?, conductivity_w_mk?, specific_heat?, expansion_per_k?, emissivity?, melting_c?, glass_c?, stress_strain?, sn?, temperature?, friction_static, friction_kinetic, restitution, printed}] — the materials a body may be of: the library's, then the loaded world's own (world.edit material); own: only one or the other. One without E_pa is a surface only, its strength and heat are PLA's. A material is taken by either name", MaterialsList);
        }

        private JsonNode MaterialsList(JsonObject? p)
        {
            string query = (J.Str(p, "query") ?? string.Empty).Trim();
            bool? own = J.Has(p, "own") ? J.Bool(p, "own", false) : (bool?)null;
            bool Match(string name) => query.Length == 0 || name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                                       || CatalogueEnglish.Of(name).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            var list = new JsonArray();
            if (own != true)
            {
                foreach (string name in StructuralMaterial.Names.Where(Match)) list.Add(MaterialJson(name, StructuralMaterial.Library(name), null));
                foreach (string name in Mechanics.Materials.Names.Where(n => !StructuralMaterial.IsKnown(n) && Match(n))) list.Add(MaterialJson(name, null, null));
            }

            if (own != false && Runner is WorldRunner w)
                foreach (var m in (w.World.Materials ?? new List<ProjectMaterial>()).Where(m => Match(m.Name))) list.Add(MaterialJson(m.Name, m.ToStructural(), m));
            return list;
        }

        private static JsonObject MaterialJson(string name, StructuralMaterial? s, ProjectMaterial? own)
        {
            string library = own?.Base ?? name;
            var surface = Mechanics.Materials.Get(ObjectMaterial.SurfaceOf(library));
            var o = new JsonObject { ["name"] = name, ["name_en"] = own != null ? name : CatalogueEnglish.Of(name), ["own"] = own != null };
            if (own != null) o["base"] = own.Base;
            o["density"] = J.N(own is { Density: > 0 } ? own.Density : Mechanics.MechatronicSystem.DensityOf(library));
            if (s != null)
            {
                o["E_pa"] = J.N(s.E);
                o["poisson"] = J.N(s.Nu);
                o["yield_pa"] = J.N(s.Yield);
                o["ultimate_pa"] = J.N(s.Ultimate);
                if (s.Crushes > 0) o["crushes_pa"] = J.N(s.Crushes);   // [gevrek-olcut]
                if (s.Weibull > 0) o["weibull"] = J.N(s.Weibull);   // [kucuk-parca]
                o["elongation"] = J.N(s.Elongation);
                o["fatigue_pa"] = J.N(s.FatigueStrength);
                o["endurance_limit"] = s.EnduranceLimit;
                o["conductivity_w_mk"] = J.N(s.Conductivity);
                o["specific_heat"] = J.N(s.SpecificHeat);
                o["expansion_per_k"] = J.N(s.Alpha);
                o["emissivity"] = J.N(s.Emissivity);
                if (double.IsFinite(s.MeltingPoint)) o["melting_c"] = J.N(s.MeltingPoint);
                if (double.IsFinite(s.GlassTransition)) o["glass_c"] = J.N(s.GlassTransition);
            }

            void Rows(string key, List<double[]>? rows)
            {
                if (rows is { Count: > 0 }) o[key] = new JsonArray(rows.Select(r => (JsonNode)J.Arr(r)).ToArray());
            }

            Rows("stress_strain", own?.StressStrain);
            Rows("sn", own?.SN);
            Rows("temperature", own?.Temperature);
            o["friction_static"] = J.N(surface.StaticFriction);
            o["friction_kinetic"] = J.N(surface.KineticFriction);
            o["restitution"] = J.N(surface.Restitution);
            o["printed"] = ModelMaterials.Get(library).Printed && string.Equals(ModelMaterials.Get(library).Name, library, StringComparison.OrdinalIgnoreCase);
            return o;
        }

        /// <summary>world.edit's material: one of the world's own made, changed, renamed or taken out. The new list is a copy, so the world the edit started from keeps its own.</summary>
        private static string EditMaterial(WorldDocument doc, JsonObject op)
        {
            string name = J.ReqStr(op, "name").Trim();
            if (name.Length == 0) throw ApiException.BadParam("name", "the material's own name");
            if (StructuralMaterial.IsLibrary(name)) throw ApiException.BadParam("name", "'" + name + "' is one of the library's: give the world's own a name of its own, and that as its base");
            var all = (doc.Materials ?? new List<ProjectMaterial>()).ToList();
            int at = all.FindIndex(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
            if (J.Bool(op, "remove", false))
            {
                if (at < 0) throw ApiException.Missing("material", name, all.Select(m => m.Name));
                doc.MaterialRenamed(all[at].Name, all[at].Base);
                all.RemoveAt(at);
                doc.Materials = all.Count > 0 ? all : null;
                return name;
            }

            string? from = J.Str(op, "base");
            if (from != null && !StructuralMaterial.IsLibrary(from))
                throw ApiException.UnknownMaterial(from, StructuralMaterial.Names.Concat(Mechanics.Materials.Names), "base");
            if (at < 0 && from == null) throw ApiException.BadParam("base", "a new material starts from one of the library's (materials.list)");
            var m = at < 0 ? ProjectMaterial.From(LibraryName(from!), name) : all[at].Copy();
            if (at >= 0 && from != null) m.Base = LibraryName(from);   // what the world's own does not say (contact, optics, creep) is the new base's

            // a measured curve first: it gives the four values below it, and one given beside it stands
            if (Rows(op, "stress_strain", 2) is { } curve)
            {
                m.StressStrain = curve.Count > 0 ? curve : null;
                if (curve.Count > 0)
                {
                    var fit = MaterialFit.StressStrain(curve.Select(r => (r[0], r[1])).ToList())
                              ?? throw ApiException.BadParam("stress_strain", "[[strain, stress in Pa], …] from the start to the break, three points at least");
                    m.E = fit.E;
                    m.Yield = fit.Yield;
                    m.Ultimate = fit.Ultimate;
                    m.Elongation = fit.Elongation;
                }
            }

            if (Rows(op, "sn", 2) is { } sn)
            {
                if (sn.Count > 0 && MaterialFit.Basquin(sn.Select(r => (r[0], r[1])).ToList()) == null)
                    throw ApiException.BadParam("sn", "[[cycles to failure, stress amplitude in Pa], …], two points at least, the stress falling with the cycles");
                m.SN = sn.Count > 0 ? sn : null;
            }

            if (Rows(op, "temperature", 3) is { } hot) m.Temperature = hot.Count > 0 ? hot : null;
            m.E = J.Num(op, "E_pa", 1e5, 2e12) ?? m.E;
            m.Nu = J.Num(op, "poisson", 0, 0.499) ?? m.Nu;
            double? yield = J.Num(op, "yield_pa", 1e4, 1e11), ultimate = J.Num(op, "ultimate_pa", 1e4, 1e11);
            m.Yield = yield ?? m.Yield;
            m.Ultimate = ultimate ?? m.Ultimate;
            if (m.Ultimate < m.Yield)
            {
                if (ultimate != null) throw ApiException.BadParam("ultimate_pa", "at least the yield strength (" + m.Yield.ToString("G6", CultureInfo.InvariantCulture) + " Pa)");
                m.Ultimate = m.Yield;
                (_warnings ??= new List<string>()).Add("ultimate_pa: raised to the yield strength given");
            }

            m.Elongation = J.Num(op, "elongation", 1e-5, 20) ?? m.Elongation;
            if (J.Num(op, "crushes_pa", 1e4, 1e12) is { } crushes)
            {
                if (crushes < m.Ultimate) throw ApiException.BadParam("crushes_pa", "at least the tensile strength (" + m.Ultimate.ToString("G6", CultureInfo.InvariantCulture) + " Pa)");
                m.Crushes = crushes;
                if (m.Elongation >= 0.05) (_warnings ??= new List<string>()).Add("crushes_pa: used only where the elongation at break is under 0.05; one that stretches more yields pressed as it does pulled");
            }
            else if (m.Crushes > 0 && m.Crushes < m.Ultimate) m.Crushes = m.Ultimate;
            if (J.Num(op, "weibull", 1, 200) is { } even)
            {
                m.Weibull = even;
                if (m.Elongation >= 0.05) (_warnings ??= new List<string>()).Add("weibull: used only where the elongation at break is under 0.05");
            }

            m.FatigueStrength = J.Num(op, "fatigue_pa", 1e4, 1e11) ?? m.FatigueStrength;
            m.EnduranceLimit = J.Bool(op, "endurance_limit", m.EnduranceLimit);
            m.Density = J.Num(op, "density", 1, 30000) ?? m.Density;
            m.Conductivity = J.Num(op, "conductivity_w_mk", 1e-4, 5000) ?? m.Conductivity;
            m.SpecificHeat = J.Num(op, "specific_heat", 1, 50000) ?? m.SpecificHeat;
            m.Alpha = J.Num(op, "expansion_per_k", 1e-9, 1e-3) ?? m.Alpha;
            m.Emissivity = J.Num(op, "emissivity", 0.001, 1) ?? m.Emissivity;

            string was = m.Name;
            if (J.Str(op, "rename")?.Trim() is { Length: > 0 } now)
            {
                if (StructuralMaterial.IsLibrary(now)) throw ApiException.BadParam("rename", "'" + now + "' is one of the library's");
                if (all.FindIndex(x => string.Equals(x.Name, now, StringComparison.OrdinalIgnoreCase)) is >= 0 and var other && other != at)
                    throw ApiException.BadParam("rename", "the world has a material of that name");
                m.Name = now;
            }

            if (at < 0) all.Add(m);
            else all[at] = m;
            doc.Materials = all;
            if (at >= 0 && m.Name != was) doc.MaterialRenamed(was, m.Name);
            return m.Name;
        }

        /// <summary>The library's own spelling of a name ("steel" is "ÇELİK"), or the surface's.</summary>
        private static string LibraryName(string name) =>
            StructuralMaterial.Names.FirstOrDefault(n => n == StructuralMaterial.KeyOf(name)) ?? Mechanics.Materials.Canonical(name);

        /// <summary>[[a, b, …], …] of finite numbers, <paramref name="columns"/> in each; null when the op does not give it, empty to take it away.</summary>
        private static List<double[]>? Rows(JsonObject op, string key, int columns)
        {
            if (!J.Has(op, key)) return null;
            string expected = "[[" + string.Join(", ", Enumerable.Repeat("number", columns)) + "], …]";
            if (!(J.Get(op, key) is JsonArray rows)) throw ApiException.BadParam(key, expected);
            var list = new List<double[]>();
            foreach (var row in rows)
            {
                if (!(row is JsonArray r) || r.Count != columns) throw ApiException.BadParam(key, expected);
                var values = r.Select(x => x is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d) ? d : throw ApiException.BadParam(key, expected)).ToArray();
                list.Add(values);
            }

            return list;
        }
    }
}
