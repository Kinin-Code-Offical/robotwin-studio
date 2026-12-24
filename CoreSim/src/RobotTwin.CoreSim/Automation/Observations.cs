using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-gorev-kalan] Readings as the API gives them, for the API and the app alike: an object's pose ("pose:"), a pin's
    /// state ("pin:"), a world sensor's latest reading by its fields (snake_case). The app's world page follows a task from
    /// the same readings the API judges it by.
    /// </summary>
    public static class Observations
    {
        /// <summary>An object's pose and motion: position, orientation (quaternion), rpy, linear and angular velocity.</summary>
        public static JsonObject Pose(string id, BodyState s)
        {
            var (roll, pitch, yaw) = s.Orientation.ToEuler();
            return new JsonObject
            {
                ["id"] = id,
                ["position"] = J.V(s.Position),
                ["orientation"] = J.Q(s.Orientation),
                ["rpy"] = J.Arr(new[] { roll, pitch, yaw }),
                ["linear_velocity"] = J.V(s.Velocity),
                ["angular_velocity"] = J.V(s.AngularVelocity)
            };
        }

        /// <summary>The body state of an object in a world's physics (its sheet's mean frame for a bending sheet); false: none.</summary>
        public static bool TryGetBody(WorldPhysics physics, string objectId, out BodyState state)
        {
            state = default;
            var pose = physics.PoseOf(objectId);
            if (pose == null) return false;
            var (pos, q) = pose.Value;
            var body = physics.Scene.FindBody(objectId);
            Vec3 v = Vec3.Zero, w = Vec3.Zero;
            if (body?.Sheet != null && physics.SheetFrameOf(objectId) is { } sheet)
            {
                v = sheet.Velocity;   // [d20-1] a bending sheet moves as its mean frame
                w = sheet.AngularVelocity;
            }
            else if (body != null && !body.IsStatic)
            {
                w = body.AngularVelocity;
                v = body.Velocity + w.Cross(pos - body.Position);
            }

            state = new BodyState(pos, q, v, w);
            return true;
        }

        /// <summary>A board pin's state: voltage, level, mode, current, PWM.</summary>
        public static JsonObject Pin(PinReading pin) => new JsonObject
        {
            ["voltage"] = J.N(pin.Voltage),
            ["level"] = pin.Level,
            ["mode"] = pin.Mode,
            ["current"] = J.N(pin.Current),
            ["pwm_frequency"] = J.N(pin.PwmFrequency),
            ["pwm_duty"] = J.N(pin.PwmDuty),
            ["overridden"] = pin.Overridden
        };

        public static PinReading PinState(DigitalPin dev, bool overridden) =>
            new PinReading(dev.Voltage, dev.DigitalValue, dev.Mode.ToString().ToLowerInvariant(), dev.Current, dev.PwmFrequency, dev.PwmActive ? dev.PwmDuty : double.NaN, overridden);

        /// <summary>
        /// A world sensor's reading (Sandbox/Sensing) by its public fields and properties, named in snake_case
        /// (AngularVelocity → angular_velocity): numbers, vectors as [x, y, z], lists of numbers.
        /// </summary>
        public static JsonObject Reading(object reading)
        {
            var o = new JsonObject();
            var type = reading.GetType();
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
                Put(o, p.Name, p.GetValue(reading));
            foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                Put(o, f.Name, f.GetValue(reading));
            return o;
        }

        private static void Put(JsonObject o, string name, object? value)
        {
            var node = Node(value);
            if (node != null || value == null) o[Snake(name)] = node;
        }

        private static JsonNode? Node(object? value)
        {
            switch (value)
            {
                case null: return null;
                case double d: return J.N(d);
                case float f: return J.N(f);
                case int i: return i;
                case long l: return l;
                case bool b: return b;
                case string s: return s;
                case Vec3 v: return J.V(v);
                case Quat q: return J.Q(q);
                case double[] xs: return J.Arr(xs);
                case float[] fs: return J.Arr(fs.Select(x => (double)x).ToArray());
                case Enum e: return e.ToString();
                case IEnumerable list when !(value is string):
                    var a = new JsonArray();
                    foreach (var item in list)
                    {
                        if (item is double or float or int or long or bool or Vec3) a.Add(Node(item));
                        else return null;   // a list of records (a camera's pixels, a scan's hits) stays out
                    }

                    return a;
                default: return null;
            }
        }

        /// <summary>PascalCase → snake_case.</summary>
        public static string Snake(string name)
        {
            var sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])))) sb.Append('_');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else sb.Append(c);
            }

            return sb.ToString();
        }
    }
}
