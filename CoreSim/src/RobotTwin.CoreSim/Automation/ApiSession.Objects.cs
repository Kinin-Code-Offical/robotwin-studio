using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    // [nesne-api] A body's size, infill, colour and collision layer, a plugged cable's gauge, length and solder, and the layers that pass
    // through each other: what only the app's inspector could change once a thing stood in the world.
    public sealed partial class ApiSession
    {
        private static string[] CableFields => new[] { "awg", "color", "length", "tied", "electrical_only", "soldered_a", "soldered_b" };

        /// <summary>What an edit gives of an object's own make, on top of its name, place and parameters.</summary>
        private static void Make(WorldDocument doc, WorldObject o, JsonObject op)
        {
            if (WorldBuilding.PropOf(o) != null && J.Vec(op, "size", 100) is { } piece)   // [arazi-api] a ready course piece is built again in its new size, as in the inspector
            {
                if (!(piece.X >= 0.005 && piece.Y >= 0.005 && piece.Z >= 0.002)) throw ApiException.BadParam("size", "[length, width, height] in m, 5 × 5 × 2 mm at least");
                WorldBuilding.ResizeProp(o, piece);
            }
            else if (J.Vec(op, "size", 100) is { } size)
            {
                if (o.Kind != WorldObjectKind.Body || o.Mesh != null)
                    throw ApiException.BadParam("size", o.Name + (o.Kind == WorldObjectKind.Model || o.Mesh != null ? " has the size of its model" : " is a part: its size is its own"));
                if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) throw ApiException.BadParam("size", "every side must be above 0 (m)");
                (o.SizeX, o.SizeY, o.SizeZ) = (size.X, size.Y, size.Z);
            }

            if (J.Num(op, "infill", 0.01, 1) is { } infill)
            {
                if (o.Kind != WorldObjectKind.Body && o.Kind != WorldObjectKind.Model) throw ApiException.BadParam("infill", o.Name + " is a part, with a mass of its own");
                if (infill < 1 && !MechatronicSystem.IsPrinted(o.Material)) throw ApiException.BadParam("infill", CatalogueEnglish.Of(o.Material) + " is not printed: it is solid");
                o.Infill = infill;
                if (infill < 1 && o.MassKg is { } mass) Warn(FormattableString.Invariant($"{o.Name} weighs the {mass * 1000:0.###} g it was given, whatever its infill (\"mass_g\": 0 works it out)"));
            }

            // [katman-dayanimi] the axis its layers are stacked along or its fibres run along
            if (J.Str(op, "grain") is { } grain)
            {
                if (o.Kind != WorldObjectKind.Body && o.Kind != WorldObjectKind.Model) throw ApiException.BadParam("grain", o.Name + " is a part, not a solid of one material");
                if (Analysis.Fem.StructuralMaterial.For(o.Material).Grain == Analysis.Fem.MaterialGrain.None) throw ApiException.BadParam("grain", o.Material + " is as strong every way");
                string way = grain.Trim().ToLowerInvariant();
                if (way is not ("x" or "y" or "z" or "auto")) throw ApiException.BadParam("grain", "x, y, z (the object's own axes) or auto");
                if (way == "auto") o.Parameters.Remove(WorldPhysics.GrainKey);
                else o.Parameters[WorldPhysics.GrainKey] = way;
            }

            if (op.ContainsKey("color")) o.Color = op["color"] == null ? null : ColourOf(op);
            if (op.ContainsKey("layer")) WorldLayers.SetLayer(o, LayerNo(doc, op["layer"], "layer", true));
        }

        private static string ColourOf(JsonObject op)
        {
            string text = J.ReqStr(op, "color").Trim();
            if (text.Length == 7 && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit)) return text.ToUpperInvariant();
            var named = System.Drawing.Color.FromName(text);   // red, orange … as the app's inspector reads them
            if (!named.IsKnownColor || named.IsSystemColor || named.A < 255) throw ApiException.BadParam("color", "expected #RRGGBB, or a colour's name (red)");
            return FormattableString.Invariant($"#{named.R:X2}{named.G:X2}{named.B:X2}");
        }

        /// <summary>A layer by its number or its name; one of a new name is made where <paramref name="make"/> says so.</summary>
        private static int LayerNo(WorldDocument doc, JsonNode? given, string param, bool make)
        {
            if (given == null) return 0;
            int? number = null;
            string? name = null;
            if (given is JsonValue v)
            {
                if (v.TryGetValue(out double d) && d == Math.Floor(d)) number = (int)Math.Max(-1, Math.Min(d, WorldLayers.Count));
                else if (v.TryGetValue(out string? text)) name = text!.Trim();
            }

            if (name != null)
            {
                if (name.Length == 0 || Same(name, WorldLayers.DefaultLayer) || Same(name, "Default")) return 0;
                for (int i = 1; i < (doc.LayerNames?.Count ?? 0) && i < WorldLayers.Count; i++)
                    if (Same(doc.LayerNames![i], name)) return i;
                if (int.TryParse(name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n)) number = n;
                else
                {
                    if (!make) throw ApiException.Missing(param, name, (doc.LayerNames ?? new List<string>()).Skip(1).Where(x => !string.IsNullOrWhiteSpace(x)));
                    int made = WorldLayers.Add(doc, name);
                    if (made < 0) throw ApiException.BadParam(param, "the world's " + (WorldLayers.Count - 1) + " layers are all taken");
                    Warn("layer '" + name + "' is new: number " + made);
                    return made;
                }
            }

            if (number is { } k && k >= 0 && k < WorldLayers.Count) return k;
            throw ApiException.BadParam(param, "a layer's name, or its number from 0 to " + (WorldLayers.Count - 1));

            static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether the parts of two layers (or of one) touch each other or pass through.</summary>
        private static JsonNode EditLayers(WorldDocument doc, JsonObject op)
        {
            int a = LayerNo(doc, op["a"] ?? throw ApiException.BadParam("a", "a layer's name or number"), "a", false);
            int b = LayerNo(doc, op["b"] ?? throw ApiException.BadParam("b", "a layer's name or number"), "b", false);
            if (!J.Has(op, "collide")) throw ApiException.BadParam("collide", "true: they touch, false: they pass through each other");
            WorldLayers.SetCollide(doc, a, b, J.Bool(op, "collide", true));
            return Math.Min(a, b) + "," + Math.Max(a, b);
        }

        private static WorldCable CableNamed(WorldDocument doc, JsonObject op)
        {
            string key = J.ReqStr(op, "cable");
            return doc.Cables.FirstOrDefault(x => x.Id == key) ?? doc.Cables.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                ?? throw ApiException.Missing("cable", key, doc.Cables.Select(c => c.Id));
        }

        private static JsonNode EditCable(WorldDocument doc, JsonObject op)
        {
            var c = CableNamed(doc, op);
            if (J.Str(op, "name") is { Length: > 0 } name) c.Name = name;
            CableMake(c, op);
            return c.Id;
        }

        /// <summary>A cable's own settings, as connect and cable give them; what is left out stays.</summary>
        private static void CableMake(WorldCable c, JsonObject op)
        {
            c.Awg = J.Num(op, "awg", 10, 40) ?? c.Awg;
            if (J.Has(op, "color")) c.Color = ColourOf(op);
            if (op.ContainsKey("length")) c.Length = op["length"] == null ? 0 : J.Num(op, "length", 0.005, 100) ?? 0;   // null: its ends' distance and some slack
            c.Tied = J.Bool(op, "tied", c.Tied);
            c.ElectricalOnly = J.Bool(op, "electrical_only", c.ElectricalOnly);   // [yalniz-elektrik]
            c.SolderedA = J.Bool(op, "soldered_a", c.SolderedA);
            c.SolderedB = J.Bool(op, "soldered_b", c.SolderedB);
        }

        /// <summary>A joint out of the world with what was on it: its gear or belt, the loads given to it.</summary>
        private static void TakeOut(WorldDocument doc, WorldJoint joint)
        {
            doc.Joints.Remove(joint);
            doc.PruneCouplings();
        }
    }
}
