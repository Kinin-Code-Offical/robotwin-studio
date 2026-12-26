using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [arac-kollari] What hangs on a vehicle by a joint: an arm's segments, a gripper's fingers, a fork; made and changed with
    /// circuit.edit's "link" (docs/gelistirici/tasarim/arac-kollari-api.md). A run always knew them, but nothing could make one.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly string[] LinkJoints = { "hinge", "slider", "fixed" };

        private static JsonObject LinkJson(LinkMount l, Schematic doc) => new JsonObject
        {
            ["name"] = l.Name, ["parent"] = string.IsNullOrEmpty(l.Parent) ? null : l.Parent, ["joint"] = l.Joint.ToString().ToLowerInvariant(),
            ["x"] = J.N(l.X), ["y"] = J.N(l.Y), ["z"] = J.N(l.Z), ["axis"] = J.V(new Vec3(l.AxisX, l.AxisY, l.AxisZ)),
            ["length"] = J.N(l.Length), ["width"] = J.N(l.Width), ["thickness"] = J.N(l.Thickness), ["material"] = l.Material,
            ["mass_g"] = J.N(l.Mass > 0 ? 1000 * l.Mass : double.NaN),   // null: what its volume weighs
            ["lower"] = J.N(l.Lower ?? double.NaN), ["upper"] = J.N(l.Upper ?? double.NaN),
            ["servo"] = doc.FindPart(l.ServoRefDes)?.RefDes, ["servo_zero_deg"] = J.N(l.ServoOffsetDeg), ["servo_scale"] = J.N(l.ServoScale),
            ["friction"] = J.N(l.Friction), ["break_force"] = J.N(l.BreakForce ?? double.NaN), ["break_torque"] = J.N(l.BreakTorque ?? double.NaN)
        };

        private JsonObject LinkOp(Schematic doc, PartLibrary library, JsonObject op)
        {
            var a = Settled(doc, library);
            string name = LinkName(op, "name");
            LinkMount? Find(string called) => a.Links.FirstOrDefault(l => string.Equals(l.Name, called, StringComparison.OrdinalIgnoreCase));
            var link = Find(name);
            if (J.Bool(op, "remove", false))
            {
                if (link == null) throw ApiException.Missing("link", name, a.Links.Select(l => l.Name));
                NotFor(op, op.Select(f => f.Key).Where(f => f != "op" && f != "name" && f != "remove").ToList(), "a link that is taken off");
                var gone = HangingWith(a, link);
                a.Links.RemoveAll(gone.Contains);
                return new JsonObject { ["removed"] = J.Strs(gone.Select(l => l.Name)) };
            }

            if (link == null) a.Links.Add(link = new LinkMount { Name = name });
            if (op.ContainsKey("new_name"))
            {
                string to = LinkName(op, "new_name");
                if (Find(to) is { } other && other != link) throw ApiException.BadParam("new_name", "'" + to + "' is another link's name");
                foreach (var on in HangingOn(a, link)) on.Parent = to;
                link.Name = to;
            }

            if (op.ContainsKey("parent"))
            {
                string on = J.Str(op, "parent")?.Trim() ?? string.Empty;
                var parent = on.Length == 0 ? null : Find(on) ?? throw ApiException.UnknownName("parent", on, a.Links.Where(l => l != link).Select(l => l.Name), "parent", "invalid_param");
                if (parent != null && HangingWith(a, link).Contains(parent)) throw ApiException.BadParam("parent", "'" + parent.Name + "' hangs on '" + link.Name + "' itself");
                link.Parent = parent?.Name ?? string.Empty;
            }

            if (J.Str(op, "joint") is { } word)
            {
                int at = Array.IndexOf(LinkJoints, word);
                if (at < 0) throw ApiException.UnknownName("joint", word, LinkJoints, "joint", "invalid_param");
                var joint = new[] { JointKind.Hinge, JointKind.Slider, JointKind.Fixed }[at];
                if (joint != link.Joint) link.Lower = link.Upper = null;   // degrees are no metres
                link.Joint = joint;
            }

            link.X = J.Num(op, "x", -5, 5) ?? link.X;
            link.Y = J.Num(op, "y", -5, 5) ?? link.Y;
            link.Z = J.Num(op, "z", -5, 5) ?? link.Z;
            if (J.Vec(op, "axis", 1e6) is { } axis)
            {
                if (axis.Length < 1e-6) throw ApiException.BadParam("axis", "a direction, not [0, 0, 0]");
                (link.AxisX, link.AxisY, link.AxisZ) = (axis.X, axis.Y, axis.Z);
            }

            link.Length = J.Num(op, "length", 0.005, 5) ?? link.Length;
            link.Width = J.Num(op, "width", 0.002, 5) ?? link.Width;
            link.Thickness = J.Num(op, "thickness", 0.001, 5) ?? link.Thickness;
            link.Material = MaterialOf(op) ?? link.Material;
            if (op.ContainsKey("mass_g")) link.Mass = J.Num(op, "mass_g", 0.1, 1e7) / 1000 ?? 0;
            LimitsOf(link, op);
            if (op.ContainsKey("servo"))
            {
                var servo = J.Str(op, "servo") is { } wanted ? PartOf(doc, wanted) : null;
                if (servo != null && library.Find(servo.PartId)?.Symbol != SymbolKind.Servo) throw ApiException.BadParam("servo", servo.RefDes + " (" + servo.PartId + ") is no servo");
                link.ServoRefDes = servo?.RefDes ?? string.Empty;
            }

            if (link.ServoRefDes.Length > 0 && link.Joint != JointKind.Hinge)
                throw ApiException.BadParam(op.ContainsKey("servo") ? "servo" : "joint", "a servo turns a hinge: a " + link.Joint.ToString().ToLowerInvariant() + " joint takes none (servo: null)");
            link.ServoOffsetDeg = J.Num(op, "servo_zero_deg", -360, 360) ?? link.ServoOffsetDeg;
            link.ServoScale = J.Num(op, "servo_scale", -10, 10) ?? link.ServoScale;
            if (Math.Abs(link.ServoScale) < 0.01) throw ApiException.BadParam("servo_scale", "at least 0.01 either way: how far the joint turns for a degree of the servo, −1 mirrored");
            link.Friction = J.Num(op, "friction", 0, 1e4) ?? link.Friction;
            if (op.ContainsKey("break_force")) link.BreakForce = J.Num(op, "break_force", 0.01, 1e7);
            if (op.ContainsKey("break_torque")) link.BreakTorque = J.Num(op, "break_torque", 0.0001, 1e7);
            return LinkJson(link, doc);
        }

        private static void LimitsOf(LinkMount link, JsonObject op)
        {
            double most = link.Joint == JointKind.Slider ? 5 : 3600;   // m, degrees
            foreach (string end in new[] { "lower", "upper" })
            {
                if (!op.ContainsKey(end)) continue;
                double? at = J.Num(op, end, -most, most);
                if (at != null && link.Joint == JointKind.Fixed) throw ApiException.BadParam(end, "is not for a fixed joint: it does not move");
                if (end == "lower") link.Lower = at;
                else link.Upper = at;
            }

            if (link.Lower > link.Upper) throw ApiException.BadParam(op.ContainsKey("lower") ? "lower" : "upper", "the lower end (" + J.N(link.Lower.Value)!.ToJsonString() + ") lies over the upper one (" + J.N(link.Upper.Value)!.ToJsonString() + ")");
        }

        private static string LinkName(JsonObject op, string field)
        {
            string name = J.ReqStr(op, field).Trim();
            return name.Length > 0 ? name : throw ApiException.BadParam(field, "a link needs a name");
        }

        private static List<LinkMount> HangingOn(AssemblyDocument a, LinkMount link) => a.Links.Where(l => string.Equals(l.Parent, link.Name, StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>A link and all that hangs on it.</summary>
        private static List<LinkMount> HangingWith(AssemblyDocument a, LinkMount link)
        {
            var all = new List<LinkMount> { link };
            for (int i = 0; i < all.Count; i++) all.AddRange(HangingOn(a, all[i]).Where(l => !all.Contains(l)));
            return all;
        }
    }
}
