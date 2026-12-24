using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [eklem-api] Everything a world's joint is set to beside its two parts, as JSON: its limits, what breaks it, its fastening,
    /// friction, bearing, spring and motor, the joint it follows, and a character's or configurable joint's six axes. Read and
    /// written with the same names and the file's own units (a hinge's ° and N·m, a slider's m and N), so that what
    /// world.describe tells can be given back. A setting that does not act on the joint's kind is refused, not kept unused.
    /// </summary>
    internal static class JointSettings
    {
        /// <summary>The fields of world.edit's join and joint that set the joint itself.</summary>
        public static readonly string[] Fields =
        {
            "lower", "upper", "break_force", "break_torque", "friction", "collide", "fastening", "tightening_torque", "motor", "spring", "bearing", "follows",
            "swing_axis", "swing_deg", "slide", "turn", "slide_limit", "slide_drive", "turn_drive",
        };

        private const string Screws = "vida-somun";

        private static string Word(WorldJointKind kind) => kind.ToString().ToLowerInvariant();

        // ================================================================ reading

        /// <summary>What the joint is set to; a setting left as it comes is not told.</summary>
        public static JsonObject Read(WorldJoint j)
        {
            var o = new JsonObject
            {
                ["id"] = j.Id,
                ["kind"] = Word(j.Kind),
                ["child"] = j.ObjectA,
                ["parent"] = j.ObjectB,
                ["parent_port"] = string.IsNullOrEmpty(j.PortB) ? null : j.PortB,
                ["anchor"] = J.V(new Vec3(j.AnchorX, j.AnchorY, j.AnchorZ)),
                ["axis"] = J.V(new Vec3(j.AxisX, j.AxisY, j.AxisZ)),
                ["lower"] = j.Lower is { } lower ? J.N(lower) : null,
                ["upper"] = j.Upper is { } upper ? J.N(upper) : null
            };
            if (!string.IsNullOrEmpty(j.Name)) o["name"] = j.Name;
            if (j.BreakForce > 0) o["break_force"] = J.N(j.BreakForce);
            if (j.BreakTorque > 0) o["break_torque"] = J.N(j.BreakTorque);
            if (j.Friction > 0) o["friction"] = J.N(j.Friction);
            if (j.CollideConnected) o["collide"] = true;
            if (j.Fastening.Length > 0) o["fastening"] = j.Fastening;
            if (j.TighteningTorque > 0) o["tightening_torque"] = J.N(j.TighteningTorque);
            if (j.Driven)
            {
                var motor = new JsonObject { ["mode"] = j.Drive };
                if (j.MimicOf == null) motor["target"] = J.N(j.DriveTarget);
                if (j.DriveForce > 0) motor["max_force"] = J.N(j.DriveForce);
                if (j.DriveSpeed > 0) motor["max_speed"] = J.N(j.DriveSpeed);
                o["motor"] = motor;
            }

            if (j.Sprung) o["spring"] = new JsonObject { ["stiffness"] = J.N(j.SpringStiffness), ["rest"] = J.N(j.SpringRest), ["damping"] = J.N(j.SpringDamping) };
            if (j.Bearing != null)
            {
                var bearing = new JsonObject { ["kind"] = j.Bearing };
                if (j.BearingBore > 0) bearing["bore_mm"] = J.N(j.BearingBore);
                if (!string.IsNullOrEmpty(j.Fit)) bearing["fit"] = j.Fit;
                o["bearing"] = bearing;
            }

            if (j.MimicOf != null)
                o["follows"] = new JsonObject
                {
                    ["joint"] = j.MimicOf, ["factor"] = J.N(j.MimicFactor ?? 1), ["offset"] = J.N(j.Kind == WorldJointKind.Hinge ? j.MimicOffset * 180 / Math.PI : j.MimicOffset)
                };
            if (!j.SixAxis) return o;
            var swingAxis = new Vec3(j.SwingAxisX, j.SwingAxisY, j.SwingAxisZ);
            if (swingAxis.LengthSquared > 0) o["swing_axis"] = J.V(swingAxis);
            o["swing_deg"] = new JsonArray(J.N(j.SwingLimit1), J.N(j.SwingLimit2));
            if (j.Kind != WorldJointKind.Configurable) return o;
            o["slide"] = J.Strs(new[] { j.MotionX, j.MotionY, j.MotionZ }.Select(Word));
            o["turn"] = J.Strs(new[] { j.AngularMotionX, j.AngularMotionY, j.AngularMotionZ }.Select(Word));
            if (j.LinearLimit > 0) o["slide_limit"] = J.N(j.LinearLimit);
            if (j.LinearDriveStiffness > 0 || j.LinearDriveDamping > 0)
                o["slide_drive"] = new JsonObject
                {
                    ["stiffness"] = J.N(j.LinearDriveStiffness), ["damping"] = J.N(j.LinearDriveDamping), ["target"] = J.V(new Vec3(j.TargetX, j.TargetY, j.TargetZ))
                };
            if (j.AngularDriveStiffness > 0 || j.AngularDriveDamping > 0)
                o["turn_drive"] = new JsonObject
                {
                    ["stiffness"] = J.N(j.AngularDriveStiffness), ["damping"] = J.N(j.AngularDriveDamping),
                    ["target"] = J.V(new Vec3(j.TargetTwist, j.TargetSwing1, j.TargetSwing2))
                };
            return o;
        }

        private static string Word(AxisMotion motion) => motion.ToString().ToLowerInvariant();

        // ================================================================ writing

        /// <summary>The settings an edit gives, put on the joint; <paramref name="named"/> finds another joint by its id or name.</summary>
        public static void Take(WorldDocument doc, WorldJoint j, JsonObject op, Func<string, string, WorldJoint> named, Action<string> warn)
        {
            void Only(bool acts, string name, string where)
            {
                if (!acts && J.Has(op, name)) throw ApiException.BadParam(name, where + ", and " + (j.Id.Length > 0 ? j.Id : "this") + " is a " + Word(j.Kind) + " joint");
            }

            bool hinge = j.Kind == WorldJointKind.Hinge, slider = j.Kind == WorldJointKind.Slider, free = j.Kind == WorldJointKind.Configurable;
            Only(j.Axial || j.SixAxis, "lower", "a fixed joint has no limits");
            Only(j.Axial || j.SixAxis, "upper", "a fixed joint has no limits");
            foreach (var name in new[] { "friction", "motor", "spring", "bearing", "follows" }) Only(j.Axial, name, "it acts on a hinge or a slider");
            foreach (var name in new[] { "swing_axis", "swing_deg" }) Only(j.SixAxis, name, "it acts on a character or a configurable joint");
            foreach (var name in new[] { "slide", "turn", "slide_limit", "slide_drive", "turn_drive" }) Only(free, name, "it acts on a configurable joint");

            Hold(j, op);
            if (j.SixAxis) SixAxes(j, op);
            if (j.Axial)
            {
                j.Friction = OrNought(op, "friction", 1e9, j.Friction);
                Spring(j, op);
                Bearing(j, op);
                Follow(doc, j, op, named);
                Motor(j, op);
            }

            Limits(j, op, warn, slider ? 1e6 : hinge ? 1e7 : 180, slider ? " m" : "°");
        }

        /// <summary>A setting that is off at nought, and taken off by null.</summary>
        private static double OrNought(JsonObject op, string name, double most, double now) => op.ContainsKey(name) && op[name] == null ? 0 : J.Num(op, name, 0, most) ?? now;

        /// <summary>One of the joint's features as given: null when the edit leaves it out, "off" when it takes it away.</summary>
        private static JsonObject? Part(JsonObject op, string name, out bool off, params string[] fields)
        {
            off = op.ContainsKey(name) && op[name] == null;
            if (off || !op.ContainsKey(name)) return null;
            if (!(op[name] is JsonObject o)) throw ApiException.BadParam(name, "expected {" + string.Join(", ", fields) + "}, or null to take it off");
            ApiException.OnlyFields(o, "'" + name + "'", fields);
            return o;
        }

        /// <summary>What holds it and what it takes to part it.</summary>
        private static void Hold(WorldJoint j, JsonObject op)
        {
            j.BreakForce = OrNought(op, "break_force", 1e12, j.BreakForce);
            j.BreakTorque = OrNought(op, "break_torque", 1e12, j.BreakTorque);
            j.CollideConnected = J.Bool(op, "collide", j.CollideConnected);
            if (op.ContainsKey("fastening"))
            {
                string given = J.Str(op, "fastening") ?? string.Empty;
                if (given.Length > 0 && (j.Kind != WorldJointKind.Fixed || !string.IsNullOrEmpty(j.PortB)))
                    throw ApiException.BadParam("fastening", "a fastening (screw, glue, solder) holds a fixed joint, not " + (j.Kind == WorldJointKind.Fixed ? "one on a part's shaft or socket" : "a " + Word(j.Kind)));
                j.Fastening = given.Length == 0 ? string.Empty
                    : given == j.Fastening ? given   // a file's own, whatever it says
                    : Fastening.All.FirstOrDefault(f => string.Equals(f.Id, given, StringComparison.OrdinalIgnoreCase))?.Id
                      ?? throw ApiException.Missing("fastening", given, Fastening.All.Select(f => f.Id).Where(id => id.Length > 0));
                if (j.Fastening != Screws) j.TighteningTorque = 0;   // it was the screws'
            }

            if (J.Has(op, "tightening_torque") && j.Fastening != Screws) throw ApiException.BadParam("tightening_torque", "the torque of screws: it needs fastening \"" + Screws + "\"");
            j.TighteningTorque = OrNought(op, "tightening_torque", 1e4, j.TighteningTorque);
        }

        private static void Spring(WorldJoint j, JsonObject op)
        {
            if (Part(op, "spring", out bool off, "stiffness", "rest", "damping") is { } s)
            {
                j.SpringStiffness = J.Num(s, "stiffness", 0, 1e12) ?? j.SpringStiffness;
                j.SpringRest = J.Num(s, "rest", -1e7, 1e7) ?? j.SpringRest;
                j.SpringDamping = J.Num(s, "damping", 0, 1e12) ?? j.SpringDamping;
                if (!(j.SpringStiffness > 0 || j.SpringDamping > 0))
                    throw ApiException.BadParam("spring", j.Kind == WorldJointKind.Hinge ? "give its stiffness (N·m/rad), its damping (N·m·s/rad) or both" : "give its stiffness (N/m), its damping (N·s/m) or both");
            }
            else if (off) j.SpringStiffness = j.SpringRest = j.SpringDamping = 0;
        }

        private static void Bearing(WorldJoint j, JsonObject op)
        {
            var b = Part(op, "bearing", out bool off, "kind", "bore_mm", "fit");
            if (off) (j.Bearing, j.BearingBore, j.Fit) = (null, 0, null);
            if (b == null) return;
            var known = Bearings.For(j.Kind).Select(x => x.Id).ToList();
            string id = J.Str(b, "kind") ?? j.Bearing ?? throw ApiException.BadParam("kind", "the bearing: one of " + string.Join(" | ", known));
            if (known.FirstOrDefault(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)) is not { } found)
                throw ApiException.Missing("bearing", id, known);
            j.Bearing = found;
            if (j.Kind != WorldJointKind.Hinge && (J.Has(b, "bore_mm") || J.Has(b, "fit"))) throw ApiException.BadParam(J.Has(b, "bore_mm") ? "bore_mm" : "fit", "a slider's bearing has no bore");
            j.BearingBore = b.ContainsKey("bore_mm") && b["bore_mm"] == null ? 0 : J.Num(b, "bore_mm", 0.01, 1e4) ?? j.BearingBore;
            if (b.ContainsKey("fit")) j.Fit = J.Str(b, "fit") is { Length: > 0 } fit ? fit : null;
            if (j.Fit == null) return;
            var spec = Bearings.Find(found)!;
            if (!(spec.Mu >= 0.01)) throw ApiException.BadParam("fit", "a shaft's fit in a plain bearing (" + string.Join(", ", Bearings.For(j.Kind).Where(x => x.Mu >= 0.01).Select(x => x.Id)) + "), not in a rolling one");
            try
            {
                IsoFits.Fit((j.BearingBore > 0 ? j.BearingBore : spec.Bore) / 1000, j.Fit);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam(ex.ParamName == "size" ? "bore_mm" : "fit", Told.Of(ex).English.Split('(')[0].Trim());
            }
        }

        private static void Follow(WorldDocument doc, WorldJoint j, JsonObject op, Func<string, string, WorldJoint> named)
        {
            var f = Part(op, "follows", out bool off, "joint", "factor", "offset");
            if (off) (j.MimicOf, j.MimicFactor, j.MimicOffset) = (null, null, 0);
            if (f == null) return;
            var leader = J.Str(f, "joint") is { } key ? named(key, "joint")
                : j.MimicOf is { } now ? named(now, "joint") : throw ApiException.BadParam("joint", "the joint it follows (id or name)");
            if (!leader.Axial) throw ApiException.BadParam("joint", leader.Id + " is a " + Word(leader.Kind) + " joint: a hinge or a slider can be followed");
            var passed = new HashSet<WorldJoint>();   // a file's own ring ends there
            for (WorldJoint? at = leader; at != null && passed.Add(at); at = at.MimicOf is { } next ? doc.Joints.FirstOrDefault(x => x.Id == next) : null)
                if (at == j) throw ApiException.BadParam("joint", leader == j ? "a joint cannot follow itself" : leader.Id + " follows " + j.Id + " already: the two would chase each other");
            j.MimicOf = leader.Id;
            j.MimicFactor = J.Num(f, "factor", -1e6, 1e6) ?? j.MimicFactor ?? 1;
            if (J.Num(f, "offset", -1e7, 1e7) is { } offset) j.MimicOffset = j.Kind == WorldJointKind.Hinge ? offset * Math.PI / 180 : offset;
            if (!j.Driven) j.Drive = WorldJoint.DrivePosition;   // its motor is what holds it to the other
            else if (j.Drive == WorldJoint.DriveSpeedMode) (j.Drive, j.DriveTarget) = (WorldJoint.DrivePosition, 0);
        }

        private static void Motor(WorldJoint j, JsonObject op)
        {
            var m = Part(op, "motor", out bool off, "mode", "target", "max_force", "max_speed");
            if (off)
            {
                if (j.MimicOf != null) throw ApiException.BadParam("motor", "it holds the joint to " + j.MimicOf + ", which it follows (\"follows\": null lets go)");
                (j.Drive, j.DriveTarget, j.DriveForce, j.DriveSpeed) = (null, 0, 0, 0);
            }

            if (m == null) return;
            string? was = j.Driven ? j.Drive : null;
            string mode = (J.Str(m, "mode") ?? was ?? WorldJoint.DrivePosition).ToLowerInvariant();
            if (mode != WorldJoint.DrivePosition && mode != WorldJoint.DriveSpeedMode) throw ApiException.BadParam("mode", "one of position | speed");
            if (j.MimicOf != null && (mode != WorldJoint.DrivePosition || J.Has(m, "target")))
                throw ApiException.BadParam(J.Has(m, "target") ? "target" : "mode", "it follows " + j.MimicOf + ", which gives it its place (\"follows\": null lets go)");
            if (mode != was) j.DriveTarget = 0;   // 45° is no speed
            j.Drive = mode;
            j.DriveTarget = J.Num(m, "target", -1e7, 1e7) ?? j.DriveTarget;
            j.DriveForce = OrNought(m, "max_force", 1e12, j.DriveForce);
            if (mode == WorldJoint.DriveSpeedMode)
            {
                if (J.Has(m, "max_speed")) throw ApiException.BadParam("max_speed", "a position motor's: a speed motor turns at its target");
                j.DriveSpeed = 0;
            }
            else j.DriveSpeed = OrNought(m, "max_speed", 1e9, j.DriveSpeed);
        }

        private static void Limits(WorldJoint j, JsonObject op, Action<string> warn, double most, string unit)
        {
            if (!j.Axial && !j.SixAxis) return;
            j.Lower = op.ContainsKey("lower") && op["lower"] == null ? null : J.Num(op, "lower", -most, most) ?? j.Lower;
            j.Upper = op.ContainsKey("upper") && op["upper"] == null ? null : J.Num(op, "upper", -most, most) ?? j.Upper;
            string which = J.Has(op, "upper") ? "upper" : "lower";
            bool given = J.Has(op, "lower") || J.Has(op, "upper");
            if (j.Lower > j.Upper) throw ApiException.BadParam(which, FormattableString.Invariant($"the joint would run from {j.Lower} up to {j.Upper}{unit}"));
            if (given && j.Kind == WorldJointKind.Configurable && j.AngularMotionX != AxisMotion.Limited)
                throw ApiException.BadParam(which, "a configurable joint's twist is held to them only while \"turn\"[0] is \"limited\"");
            if (given && (j.Lower > 0 || j.Upper < 0))
                warn(FormattableString.Invariant($"{j.Id}: it is built at 0, outside its limits: the run begins by pushing it to {(j.Lower > 0 ? j.Lower : j.Upper)}{unit}"));
            if (!given && !J.Has(op, "motor")) return;
            if (j.Drive != WorldJoint.DrivePosition || j.MimicOf != null || !(j.DriveTarget < j.Lower || j.DriveTarget > j.Upper)) return;
            throw ApiException.BadParam(J.Get(op, "motor") is JsonObject m && J.Has(m, "target") ? "target" : which,
                FormattableString.Invariant($"the motor's target, {j.DriveTarget}{unit}, is outside the joint's limits ({(object?)j.Lower ?? "none"} … {(object?)j.Upper ?? "none"})"));
        }

        // ================================================================ six axes

        private static void SixAxes(WorldJoint j, JsonObject op)
        {
            if (op.ContainsKey("swing_axis"))
            {
                var axis = J.Vec(op, "swing_axis", 1e6);
                if (axis is { } given && given.Length < 1e-9) throw ApiException.BadParam("swing_axis", "a direction, not [0, 0, 0]");
                (j.SwingAxisX, j.SwingAxisY, j.SwingAxisZ) = axis is { } a ? (a.X, a.Y, a.Z) : (0, 0, 0);
            }

            if (J.Has(op, "swing_deg"))
            {
                if (!(op["swing_deg"] is JsonArray two) || two.Count != 2) throw ApiException.BadParam("swing_deg", "expected [about Y, about Z] in degrees");
                double s1 = J.Item(two, 0, "swing_deg"), s2 = J.Item(two, 1, "swing_deg");
                if (!(s1 >= 0 && s1 <= 177 && s2 >= 0 && s2 <= 177)) throw ApiException.BadParam("swing_deg", "each within 0 … 177");
                (j.SwingLimit1, j.SwingLimit2) = (s1, s2);
            }

            if (j.Kind != WorldJointKind.Configurable) return;
            if (Motions(op, "slide") is { } slide) (j.MotionX, j.MotionY, j.MotionZ) = (slide[0], slide[1], slide[2]);
            if (Motions(op, "turn") is { } turn) (j.AngularMotionX, j.AngularMotionY, j.AngularMotionZ) = (turn[0], turn[1], turn[2]);
            j.LinearLimit = OrNought(op, "slide_limit", 1e6, j.LinearLimit);
            var s = Part(op, "slide_drive", out bool off, "stiffness", "damping", "target");
            if (off) j.LinearDriveStiffness = j.LinearDriveDamping = j.TargetX = j.TargetY = j.TargetZ = 0;
            if (s != null)
            {
                j.LinearDriveStiffness = J.Num(s, "stiffness", 0, 1e12) ?? j.LinearDriveStiffness;
                j.LinearDriveDamping = J.Num(s, "damping", 0, 1e12) ?? j.LinearDriveDamping;
                if (J.Vec(s, "target", 1e6) is { } to) (j.TargetX, j.TargetY, j.TargetZ) = (to.X, to.Y, to.Z);
                if (!(j.LinearDriveStiffness > 0 || j.LinearDriveDamping > 0)) throw ApiException.BadParam("slide_drive", "give its stiffness (N/m), its damping (N·s/m) or both");
            }

            var t = Part(op, "turn_drive", out off, "stiffness", "damping", "target");
            if (off) j.AngularDriveStiffness = j.AngularDriveDamping = j.TargetTwist = j.TargetSwing1 = j.TargetSwing2 = 0;
            if (t == null) return;
            j.AngularDriveStiffness = J.Num(t, "stiffness", 0, 1e12) ?? j.AngularDriveStiffness;
            j.AngularDriveDamping = J.Num(t, "damping", 0, 1e12) ?? j.AngularDriveDamping;
            if (J.Vec(t, "target", 180) is { } at) (j.TargetTwist, j.TargetSwing1, j.TargetSwing2) = (at.X, at.Y, at.Z);
            if (!(j.AngularDriveStiffness > 0 || j.AngularDriveDamping > 0)) throw ApiException.BadParam("turn_drive", "give its stiffness (N·m/rad), its damping (N·m·s/rad) or both");
        }

        private static AxisMotion[]? Motions(JsonObject op, string name)
        {
            if (!J.Has(op, name)) return null;
            var words = J.StrList(op, name);
            if (words.Count != 3) throw ApiException.BadParam(name, "expected three of locked | limited | free, for X (the axis), Y and Z");
            return words.Select(w => w.ToLowerInvariant() switch
            {
                "locked" => AxisMotion.Locked, "limited" => AxisMotion.Limited, "free" => AxisMotion.Free,
                _ => throw ApiException.BadParam(name, "each one of locked | limited | free")
            }).ToArray();
        }
    }
}
