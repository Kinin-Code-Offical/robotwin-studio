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
    /// [arac-yerlesim] The vehicle a circuit's draft is: its size, which motor turns which wheel, where its sensors look and its boards
    /// sit; read with circuit.vehicle, changed with circuit.edit's "vehicle" and "mount" (docs/gelistirici/tasarim/arac-yerlesim-api.md).
    /// </summary>
    public sealed partial class ApiSession
    {
        private const double PlateThickness = 0.003;   // the rover's plate (Mechanics/Mechatronics.cs, Sandbox/ProjectAssembly.cs)

        private static readonly string[] VehicleKinds = { "none", "rover", "quadcopter" };

        private static readonly string[] RoverFields = { "length", "width", "wheel_radius", "wheel_width", "axle_x", "axle2_x", "tyre" };
        private static readonly string[] CopterFields = { "arm_length", "prop_diameter" };
        private static readonly string[] SensorFields = { "x", "y", "z", "yaw_deg", "pitch_deg", "range" };
        private static readonly string[] ModuleFields = { "x", "y", "yaw_deg", "mass_g", "break_force" };
        private static readonly string[] MotorFields = { "role", "reverse", "efficiency", "backlash" };

        private void AddVehicleMethods()
        {
            Add("circuit.vehicle", "→ {kind: none|rover|quadcopter, arena, environment, length, width, wheel_radius, wheel_width, axle_x, axle2_x, tyre, arm_length, prop_diameter, material, infill, mass_g, breakable, start: {x, y, yaw_deg}, model, " +
                "motors[{ref, role, reverse, efficiency, backlash, automatic}], sensors[{ref, kind, x, y, z, yaw_deg, pitch_deg, range, automatic}], modules[{ref, x, y, yaw_deg, mass_g, break_force, automatic}], links[{name, parent, joint: hinge|slider|fixed, x, y, z, axis, length, width, thickness, material, mass_g, lower, upper, servo, servo_zero_deg, servo_scale, friction, break_force, break_torque}], missing[]} — the vehicle the draft is: " +
                "x forward, y left, z over the deck (m); automatic: nobody gave it its place, a run finds it one; missing: wheels or propellers no motor turns. links: arms, fingers and forks jointed to it; circuit.edit's vehicle, mount and link change it", p => VehicleJson(Draft.Schematic, _host.Library));
        }

        private static string[] RolesOf(VehicleKind kind) => kind switch
        {
            VehicleKind.Rover => AssemblyDocument.FourWheels,
            VehicleKind.Quadcopter => new[] { "M1", "M2", "M3", "M4" },
            _ => Array.Empty<string>()
        };

        private static JsonObject VehicleJson(Schematic doc, PartLibrary library)
        {
            var own = doc.Assembly;
            if (own == null || own.Kind == VehicleKind.None) return new JsonObject { ["kind"] = "none" };
            var a = own.Placed(doc, library);
            bool rover = a.Kind == VehicleKind.Rover;
            var o = new JsonObject { ["kind"] = VehicleKinds[(int)a.Kind], ["arena"] = a.Arena };
            if (rover)
            {
                o["length"] = J.N(a.Length);
                o["width"] = J.N(a.Width);
                o["wheel_radius"] = J.N(a.WheelRadius);
                o["wheel_width"] = J.N(a.WheelWidth);
                o["axle_x"] = J.N(a.AxleX);
                o["axle2_x"] = J.N(a.SecondAxle ?? double.NaN);   // null: two wheels and a caster
                o["tyre"] = a.WheelMaterial;
            }
            else
            {
                o["arm_length"] = J.N(a.ArmLength);
                o["prop_diameter"] = J.N(a.PropDiameter);
            }

            o["material"] = a.ChassisMaterial;
            o["infill"] = J.N(a.ChassisInfill);
            o["mass_g"] = J.N(1000 * (a.ChassisMesh != null ? a.ChassisMassOverride ?? double.NaN : rover ? a.ChassisMass : a.FrameMass));   // null: the model's own
            o["breakable"] = a.Breakable;
            var arena = a.CreateArena();
            o["start"] = new JsonObject
            {
                ["x"] = J.N(a.StartX ?? arena.StartX), ["y"] = J.N(a.StartY ?? arena.StartY), ["yaw_deg"] = J.N(a.StartYaw ?? arena.StartYaw * 180 / Math.PI)
            };
            o["environment"] = GroundJson(a);   // [arac-alani]
            o["model"] = a.ChassisMesh != null ? a.ChassisMeshName : null;
            o["motors"] = new JsonArray(a.Motors.Select(m => (JsonNode)MountJson(m, !own.Motors.Contains(m))).ToArray());
            o["sensors"] = new JsonArray(a.Sensors.Select(m => (JsonNode)MountJson(m, !own.Sensors.Contains(m))).ToArray());
            o["modules"] = new JsonArray(a.Modules.Select(m => (JsonNode)MountJson(m, !own.Modules.Contains(m))).ToArray());
            o["links"] = new JsonArray(a.Links.Select(l => (JsonNode)LinkJson(l, doc)).ToArray());
            // a second axle without a motor rolls freely, and with one of its two it misses the other
            bool free = a.MotorFor("L2") == null && a.MotorFor("R2") == null;
            o["missing"] = J.Strs((rover ? free ? AssemblyDocument.TwoWheels : AssemblyDocument.FourWheels : RolesOf(a.Kind)).Where(r => a.MotorFor(r) == null));
            return o;
        }

        private static JsonObject MountJson(MotorMount m, bool automatic) => new JsonObject
        {
            ["ref"] = m.RefDes, ["role"] = m.Role, ["reverse"] = m.Reverse, ["efficiency"] = J.N(m.GearEfficiency ?? double.NaN), ["backlash"] = J.N(m.BacklashDeg ?? double.NaN), ["automatic"] = automatic
        };

        private static JsonObject MountJson(SensorMount s, bool automatic)
        {
            var o = new JsonObject
            {
                ["ref"] = s.RefDes, ["kind"] = s.Kind.ToString().ToLowerInvariant(), ["x"] = J.N(s.X), ["y"] = J.N(s.Y), ["z"] = J.N(s.Z), ["yaw_deg"] = J.N(s.Yaw), ["pitch_deg"] = J.N(s.Pitch)
            };
            if (s.Kind == SensorKind.Obstacle) o["range"] = J.N(s.Range);
            o["automatic"] = automatic;
            return o;
        }

        private static JsonObject MountJson(ModuleMount m, bool automatic) => new JsonObject
        {
            ["ref"] = m.RefDes, ["x"] = J.N(m.X), ["y"] = J.N(m.Y), ["yaw_deg"] = m.Rotation, ["mass_g"] = J.N((m.MassKg ?? double.NaN) * 1000), ["break_force"] = J.N(m.HoldForce ?? double.NaN), ["automatic"] = automatic
        };

        /// <summary>The draft's vehicle to change, with every part that had no place of its own in the one it was found: moving one moves no other.</summary>
        private static AssemblyDocument Settled(Schematic doc, PartLibrary library)
        {
            if (doc.Assembly == null || doc.Assembly.Kind == VehicleKind.None)
                throw new ApiException(ApiException.Unsupported, "The circuit is no vehicle yet: {op: \"vehicle\", kind: \"rover\"} makes it one", "not_a_vehicle");
            return doc.Assembly = doc.Assembly.Placed(doc, library);
        }

        private static void NotFor(JsonObject op, IEnumerable<string> fields, string whatItIs)
        {
            foreach (var f in fields)
                if (op.ContainsKey(f)) throw ApiException.BadParam(f, "is not for " + whatItIs);
        }

        private static JsonObject VehicleOp(Schematic doc, PartLibrary library, JsonObject op)
        {
            var a = doc.Assembly ?? new AssemblyDocument();
            string? word = J.Str(op, "kind");
            if (word != null)
            {
                int at = Array.IndexOf(VehicleKinds, word);
                if (at < 0) throw ApiException.UnknownName("kind", word, VehicleKinds, "kind", "invalid_param");
                var kind = (VehicleKind)at;
                if (kind != a.Kind)
                {
                    // the places on one kind of vehicle mean nothing on another
                    a.Motors.Clear();
                    a.Sensors.Clear();
                    a.Modules.Clear();
                    a.Links.Clear();
                    if (kind == VehicleKind.Quadcopter && a.Arena == "oval") a.Arena = "empty";
                    a.Kind = kind;
                }
            }
            else if (a.Kind == VehicleKind.None)
            {
                a = AssemblyDocument.AutoConfigure(doc, library, doc.Assembly);
                if (a.Kind == VehicleKind.None) throw ApiException.BadParam("kind", "rover or quadcopter: the circuit has neither two motors nor a flight controller to tell it by");
            }

            doc.Assembly = a;
            if (a.Kind == VehicleKind.None)
            {
                NotFor(op, op.Select(f => f.Key).Where(f => f != "op" && f != "kind").ToList(), "a circuit that is no vehicle");
                return VehicleJson(doc, library);
            }

            bool rover = a.Kind == VehicleKind.Rover;
            NotFor(op, rover ? CopterFields : RoverFields, rover ? "a rover" : "a quadcopter");
            if (J.Str(op, "arena") != null) ApplyArena(doc, op);
            var (length, width, material, infill) = (a.Length, a.Width, a.ChassisMaterial, a.ChassisInfill);
            a.Length = J.Num(op, "length", 0.05, 5) ?? a.Length;
            a.Width = J.Num(op, "width", 0.03, 5) ?? a.Width;
            a.WheelRadius = J.Num(op, "wheel_radius", 0.005, 1) ?? a.WheelRadius;
            a.WheelWidth = J.Num(op, "wheel_width", 0.003, 1) ?? a.WheelWidth;
            a.AxleX = J.Num(op, "axle_x", -a.Length / 2, a.Length / 2) ?? Math.Max(-a.Length / 2, Math.Min(a.Length / 2, a.AxleX));
            if (op.ContainsKey("axle2_x"))
            {
                a.Axle2X = J.Num(op, "axle2_x", -a.Length / 2, a.Length / 2);
                if (a.Axle2X != null && Math.Abs(a.Axle2X.Value - a.AxleX) < 2 * a.WheelRadius)
                    throw ApiException.BadParam("axle2_x", "at least a wheel's width (" + J.N(2 * a.WheelRadius)!.ToJsonString() + " m) from axle_x: the wheels would stand in each other");
            }

            a.WheelMaterial = MaterialOf(op, "tyre") ?? a.WheelMaterial;
            a.ArmLength = J.Num(op, "arm_length", 0.02, 3) ?? a.ArmLength;
            a.PropDiameter = J.Num(op, "prop_diameter", 0.01, 2) ?? a.PropDiameter;
            a.ChassisMaterial = MaterialOf(op) ?? a.ChassisMaterial;
            a.ChassisInfill = J.Num(op, "infill", 0, 1) ?? a.ChassisInfill;
            a.Breakable = J.Bool(op, "breakable", a.Breakable);
            double? kg = J.Num(op, "mass_g", 0.1, 1e7) / 1000;
            if (a.ChassisMesh != null)
            {
                if (op.ContainsKey("mass_g")) a.ChassisMassOverride = kg;   // null: what its volume weighs
            }
            else if (rover)
            {
                // a plate of another size or material weighs what that makes, unless it was weighed
                bool other = (length, width, infill) != (a.Length, a.Width, a.ChassisInfill) || material != a.ChassisMaterial;
                if (kg != null) a.ChassisMass = kg.Value;
                else if (other || op.ContainsKey("mass_g")) a.ChassisMass = a.Length * a.Width * PlateThickness * MechatronicSystem.EffectiveDensity(a.ChassisMaterial, a.ChassisInfill);
            }
            else if (kg != null)
            {
                a.FrameMass = kg.Value;
            }

            if (op.ContainsKey("start"))
            {
                var at = J.Get(op, "start") switch
                {
                    null => null,
                    JsonObject given => given,
                    _ => throw ApiException.BadParam("start", "{x, y, yaw_deg}, or null for the arena's own")
                };
                if (at != null) ApiException.OnlyFields(at, "'start'", "x", "y", "yaw_deg");
                a.StartX = at == null ? null : J.Num(at, "x", -1e4, 1e4) ?? a.StartX;
                a.StartY = at == null ? null : J.Num(at, "y", -1e4, 1e4) ?? a.StartY;
                a.StartYaw = at == null ? null : J.Num(at, "yaw_deg", -3600, 3600) ?? a.StartYaw;
            }

            return VehicleJson(doc, library);
        }

        private JsonObject MountOp(Schematic doc, PartLibrary library, JsonObject op)
        {
            var part = PartOf(doc, J.ReqStr(op, "ref"));
            var a = Settled(doc, library);
            string name = part.RefDes;
            bool Is(string other) => string.Equals(other, name, StringComparison.OrdinalIgnoreCase);
            if (J.Bool(op, "reset", false))
            {
                a.Motors.RemoveAll(m => Is(m.RefDes));
                a.Sensors.RemoveAll(m => Is(m.RefDes));
                a.Modules.RemoveAll(m => Is(m.RefDes));
                a = Settled(doc, library);
            }

            if (a.Motors.FirstOrDefault(m => Is(m.RefDes)) is { } motor) return MotorOp(a, motor, op);
            if (a.Sensors.FirstOrDefault(m => Is(m.RefDes)) is { } sensor)
            {
                NotFor(op, MotorFields.Concat(ModuleFields).Except(SensorFields), name + ", a sensor");
                if (sensor.Kind == SensorKind.Line) NotFor(op, new[] { "yaw_deg", "pitch_deg" }, name + ": it looks straight down");
                if (sensor.Kind != SensorKind.Obstacle) NotFor(op, new[] { "range" }, name + ": only a proximity sensor has a distance it switches at");
                sensor.X = J.Num(op, "x", -5, 5) ?? sensor.X;
                sensor.Y = J.Num(op, "y", -5, 5) ?? sensor.Y;
                sensor.Z = J.Num(op, "z", -5, 5) ?? sensor.Z;
                sensor.Yaw = J.Num(op, "yaw_deg", -360, 360) ?? sensor.Yaw;
                sensor.Pitch = J.Num(op, "pitch_deg", -90, 90) ?? sensor.Pitch;
                sensor.Range = J.Num(op, "range", 0.005, 2) ?? sensor.Range;
                return MountJson(sensor, false);
            }

            var module = a.Modules.FirstOrDefault(m => Is(m.RefDes));
            if (library.Find(part.PartId)?.MotorLeads != null && op.ContainsKey("role"))
            {
                var added = new MotorMount { RefDes = name };
                var driven = MotorOp(a, added, op);
                a.Motors.Add(added);
                if (module != null) a.Modules.Remove(module);   // from the deck to a wheel
                return driven;
            }

            if (module == null)
            {
                if (!(AssemblyDocument.PartMass(part, library) > 0)) throw ApiException.BadParam("ref", name + " has no weight to place: it is no part of the vehicle");
                a.Modules.Add(module = new ModuleMount { RefDes = name });   // a servo, a buzzer: its weight, where it is put
            }

            NotFor(op, MotorFields.Concat(SensorFields).Except(ModuleFields), name + ", which lies on the deck");
            module.X = J.Num(op, "x", -5, 5) ?? module.X;
            module.Y = J.Num(op, "y", -5, 5) ?? module.Y;
            module.Rotation = J.Int(op, "yaw_deg", -360, 360) ?? module.Rotation;
            if (op.ContainsKey("mass_g")) module.MassKg = J.Num(op, "mass_g", 0, 1e7) / 1000;
            if (op.ContainsKey("break_force")) module.HoldForce = J.Num(op, "break_force", 0.01, 1e7);
            return MountJson(module, false);
        }

        private static JsonObject MotorOp(AssemblyDocument a, MotorMount motor, JsonObject op)
        {
            NotFor(op, SensorFields.Concat(ModuleFields), motor.RefDes + ", which stands where its wheel or propeller is: give it a 'role'");
            if (J.Str(op, "role") is { } wanted)
            {
                var roles = RolesOf(a.Kind);
                string role = roles.FirstOrDefault(r => string.Equals(r, wanted.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.UnknownName("role", wanted, roles, "role", "invalid_param");
                if (a.MotorFor(role) is { } other && other != motor)
                {
                    if (motor.Role.Length > 0) other.Role = motor.Role;   // the two change places
                    else a.Motors.Remove(other);
                }

                motor.Role = role;
            }

            motor.Reverse = J.Bool(op, "reverse", motor.Reverse);
            if (op.ContainsKey("efficiency")) motor.GearEfficiency = J.Num(op, "efficiency", 0.05, 1);
            if (op.ContainsKey("backlash")) motor.BacklashDeg = J.Num(op, "backlash", 0, 90);
            return MountJson(motor, false);
        }
    }
}
