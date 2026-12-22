using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [yuk-cizelgesi] The timed loads through the API: forces, torques, blows, speeds and accelerations on the world's parts at
    /// their times, the same ones the editor's timeline holds and the world file keeps. One added while the world runs acts from
    /// then on; without a start it starts now.
    /// </summary>
    public sealed partial class ApiSession
    {
        private static readonly (string Name, TimedLoadKind Kind)[] LoadKinds =
        {
            ("force", TimedLoadKind.Force), ("torque", TimedLoadKind.Torque), ("impulse", TimedLoadKind.Impulse), ("angular_impulse", TimedLoadKind.Twist),
            ("velocity", TimedLoadKind.Velocity), ("angular_velocity", TimedLoadKind.Spin), ("acceleration", TimedLoadKind.Acceleration),
            ("wind", TimedLoadKind.Wind), ("gravity", TimedLoadKind.Gravity),
            ("joint_force", TimedLoadKind.JointForce), ("joint_speed", TimedLoadKind.JointSpeed), ("joint_position", TimedLoadKind.JointPosition)
        };

        private static readonly (string Name, TimedLoadShape Shape)[] LoadShapes =
        {
            ("constant", TimedLoadShape.Constant), ("half_sine", TimedLoadShape.HalfSine), ("sine", TimedLoadShape.Sine), ("square", TimedLoadShape.Square),
            ("triangle", TimedLoadShape.Triangle)
        };

        private static readonly string[] LoadFields =
        {
            "id", "target", "kind", "vector", "frame", "at", "start", "duration", "rise", "fall", "shape", "frequency_hz", "repeat", "every", "limit", "whole", "enabled", "name", "when", "size", "series", "value"
        };

        private static readonly (string Name, LoadEvent Event)[] LoadEvents =
        {
            ("contact", LoadEvent.Contact), ("enter", LoadEvent.Enter), ("exit", LoadEvent.Exit), ("above", LoadEvent.Above), ("below", LoadEvent.Below), ("break", LoadEvent.Break)
        };

        private void AddLoadMethods()
        {
            const string fields = "vector?[x,y,z] (each a number or a function (\"5*sin(2*pi*t)\") of t (s since it started), T (its duration), time (the run's), x y z (its place, m), vx vy vz (that place's speed)), "
                + "value?: number | formula (joint_…: a number or a function of the same, in place of vector), size?: formula (a function of the same: the vector's length over time, its direction kept; null: the vector's own), "
                + "series?: [{name, t: [s], v: [SI]} | {file (a .csv or .txt, its first column the time)}] (curves the functions call by name (\"2*Fx(t)\"), straight between samples, 0 outside them; an add without a duration lasts as long as they do; null: none), frame?: world|part = world, at?[x,y,z] m in the part's frame (force, impulse; none: its centre of mass), start? s (add: now), "
                + "duration? s, rise? s, fall? s, shape?: constant|half_sine|sine|square|triangle, frequency_hz?, repeat?, every? s, limit?: number (N or N·m: the most a held speed pushes), whole?: bool (everything joined to the part), enabled?=true, name?: text, "
                + "when?: {event: contact|enter|exit|above|below|break, of?: part (contact, break: none is the target, a break also takes a joint; enter, exit: none is any part), with?: part|\"world\" (contact: none is anything), "
                + "zone? (enter, exit: a trigger zone), node? (above, below: \"object:pin\" or a net), level?=0 V (contact: least force N), again?=false} (start is counted from this event (add: 0); null: from the run's start)";
            Add("load.list", "→ [load: the fields of load.add, unit, now?{level, value (in its unit), force, torque, point}] — the world's timed loads", p =>
            {
                var w = WorldOnly("load.list");
                return new JsonArray((w.World.Loads ?? new List<TimedLoad>()).Select(l => LoadJson(w, l)).ToArray());
            });
            Add("load.add", "{target? (every kind but wind and gravity), kind: force (N)|torque (N·m)|impulse (N·s)|angular_impulse (N·m·s)|velocity (m/s)|angular_velocity (rad/s)|acceleration (m/s²)|wind (m/s)|gravity (m/s²)|joint_force (N·m, a slide's N)|joint_speed (rad/s, m/s)|joint_position (rad, m), " + fields
                + "} → load — puts it on the part at its time; a velocity without a duration is given at once, with one it is held along its direction. A wind and a gravity act on the whole world (target: \"world\", or none) and are added to its own. The joint_… kinds act on a hinge or a slide (target: the joint's id or name) along its axis: value, a number or a function (x the joint's place, vx its speed), in place of vector; "
                + "limit is the most a held joint is pushed with", p =>
            {
                var w = WorldOnly("load.add");
                ApiException.OnlyFields(p!, "load.add", LoadFields.Where(f => f != "id").ToArray());
                if ((w.World.Loads?.Count ?? 0) >= 10_000) throw ApiException.BadParam("target", "the world has 10000 loads already");
                var l = new TimedLoad { Id = w.World.NextId("L"), Kind = LoadKind(J.ReqStr(p, "kind")), Start = R.Time };
                l.Target = l.OfWorld && p!["target"] == null ? TimedLoad.World : LoadTarget(w, l, J.ReqStr(p, "target"));
                if (!l.OfJoint && p!["vector"] == null) throw ApiException.BadParam("vector", "expected [x, y, z]");
                ReadSeries(p!, l);
                if (!p!.ContainsKey("duration") && l.Series?.Max(s => s.End) is { } lasts) l.Duration = lasts;
                ReadVector(p!, l);
                if (p!["when"] != null) l.Start = 0;
                ReadWhen(w, p!, l);
                ReadLoad(p!, l);
                (w.World.Loads ??= new List<TimedLoad>()).Add(l);
                w.Physics?.SetTimedLoads(w.World.Loads);
                return LoadJson(w, l);
            });
            Add("load.set", "{id, target?, kind?, " + fields + "} → load — changes what is given; a running world takes it up at once", p =>
            {
                var w = WorldOnly("load.set");
                ApiException.OnlyFields(p!, "load.set", LoadFields);
                var old = FindLoad(w, J.ReqStr(p, "id"));
                var l = old.Clone();
                if (J.Str(p, "kind") is { } kind) l.Kind = LoadKind(kind);
                if (J.Str(p, "target") is { } target) l.Target = LoadTarget(w, l, target);
                ReadSeries(p!, l);
                ReadVector(p!, l);
                ReadWhen(w, p!, l);
                ReadLoad(p!, l);
                w.World.Loads![w.World.Loads.IndexOf(old)] = l;
                w.Physics?.SetTimedLoads(w.World.Loads);
                return LoadJson(w, l);
            });
            Add("load.pull", "{target, to: [x,y,z] m (world), at?: [x,y,z] m in the part's frame (its centre of mass), limit? N} → {target, point, to, force, limit, since} — takes hold of a part of the running world at a point and draws it to a place, as the mouse does in the editor; the same part held already goes on to the new place. One part at a time", p =>
            {
                var w = WorldOnly("load.pull");
                ApiException.OnlyFields(p!, "load.pull", new[] { "target", "to", "at", "limit" });
                string id = ObjectId(J.ReqStr(p, "target"));
                var to = J.Vec(p, "to", 1e5) ?? throw ApiException.BadParam("to", "expected [x, y, z]");
                var physics = w.Physics ?? throw new ApiException(ApiException.NotLoaded, "The world is not running");
                if (physics.Pull?.ObjectId != id || p!.ContainsKey("at") || p.ContainsKey("limit"))
                {
                    var pose = physics.PoseOf(id) ?? throw ApiException.BadParam("target", "it has no place in the running world");
                    var point = J.Vec(p, "at", 1e5) is { } at ? pose.Position + pose.Orientation.Rotate(at) : physics.CentreOf(id) ?? pose.Position;
                    if (!physics.BeginPull(id, point, J.Num(p, "limit", 1e-6, 1e12))) throw ApiException.BadParam("target", "it is fixed: nothing of it can move");
                }

                physics.MovePull(to);
                return PullJson(physics.Pull!);
            });
            Add("load.release", "{keep?=false} → {released, load?} — lets go of the part; keep: its pull, force by force, as a load of the world (load.list), which gives the same push again", p =>
            {
                var w = WorldOnly("load.release");
                ApiException.OnlyFields(p ?? new JsonObject(), "load.release", new[] { "keep" });
                bool held = w.Physics?.Pull != null;
                var load = w.Physics?.EndPull();
                var r = new JsonObject { ["released"] = held };
                if (load == null || !J.Bool(p, "keep", false)) return r;
                load.Id = w.World.NextId("L");
                (w.World.Loads ??= new List<TimedLoad>()).Add(load);
                w.Physics?.SetTimedLoads(w.World.Loads);
                r["load"] = LoadJson(w, load);
                return r;
            });
            Add("load.remove", "{id | all: true} → {removed}", p =>
            {
                var w = WorldOnly("load.remove");
                int n = w.World.Loads?.Count ?? 0;
                if (J.Bool(p, "all", false)) w.World.Loads = null;
                else
                {
                    w.World.Loads?.Remove(FindLoad(w, J.ReqStr(p, "id")));
                    if (w.World.Loads?.Count == 0) w.World.Loads = null;
                }

                w.Physics?.SetTimedLoads(w.World.Loads);
                return new JsonObject { ["removed"] = n - (w.World.Loads?.Count ?? 0) };
            });
        }

        private static JsonObject PullJson(WorldPhysics.HandPull pull) => new JsonObject
        {
            ["target"] = pull.ObjectId, ["point"] = J.V(pull.Point), ["to"] = J.V(pull.Target), ["force"] = J.V(pull.Force), ["limit"] = J.N(pull.Limit), ["since"] = J.N(pull.Since)
        };

        private static TimedLoad FindLoad(WorldRunner w, string key) =>
            w.World.Loads?.FirstOrDefault(l => string.Equals(l.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? w.World.Loads?.FirstOrDefault(l => string.Equals(l.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.Missing("load", key, (w.World.Loads ?? new List<TimedLoad>()).Select(l => l.Id));

        private string LoadTarget(WorldRunner w, TimedLoad l, string name)
        {
            if (string.Equals(name, TimedLoad.World, StringComparison.OrdinalIgnoreCase)) return TimedLoad.World;
            if (!l.OfJoint) return ObjectId(name);
            var moving = w.World.Joints.Where(j => j.Kind is WorldJointKind.Hinge or WorldJointKind.Slider).ToList();
            return (moving.FirstOrDefault(j => string.Equals(j.Id, name, StringComparison.OrdinalIgnoreCase)) ?? moving.FirstOrDefault(j => string.Equals(j.Name, name, StringComparison.OrdinalIgnoreCase)))?.Id
                ?? throw ApiException.Missing("joint", name, moving.Select(j => j.RosName));
        }

        private static TimedLoadKind LoadKind(string name)
        {
            foreach (var (n, k) in LoadKinds)
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return k;
            throw ApiException.BadParam("kind", "one of " + string.Join(" | ", LoadKinds.Select(k => k.Name)));
        }

        /// <summary>[yuk-formul] The load's vector and size as given: numbers, or functions of the time.</summary>
        private static void ReadVector(JsonObject p, TimedLoad l)
        {
            if (l.OfJoint)
            {
                if (p["vector"] != null || p["size"] != null) throw ApiException.BadParam("value", "a joint load has one value, along the joint's axis, in place of vector and size");
                if (p["value"] != null) (l.X, l.XOf) = Part(p["value"]);
                else if (l.X == 0 && l.XOf == null && l.Kind == TimedLoadKind.JointForce) throw ApiException.BadParam("value", "a number or a function of t");
                return;
            }

            if (p["value"] != null) throw ApiException.BadParam("value", "only the joint_… kinds take it: vector [x, y, z]");
            if (p["vector"] != null)
            {
                if (p["vector"] is not JsonArray { Count: 3 } a) throw ApiException.BadParam("vector", "expected [x, y, z], each a number or a function of t");
                (l.X, l.XOf) = Part(a[0]);
                (l.Y, l.YOf) = Part(a[1]);
                (l.Z, l.ZOf) = Part(a[2]);
            }

            if (p.ContainsKey("size")) l.Size = p["size"] == null ? null : Function("size", J.Str(p, "size")!);

            (double, string?) Part(JsonNode? n)
            {
                if (n is JsonValue v && v.TryGetValue(out string? text))
                    return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number) && Math.Abs(number) <= 1e9
                        ? (number, null) : (0, Function("vector", text!));
                var one = J.Vec(new JsonObject { ["vector"] = new JsonArray(n?.DeepClone(), 0, 0) }, "vector", 1e9)!.Value;
                return (one.X, null);
            }

            string Function(string name, string text)
            {
                text = TimedLoad.CleanFunction(text);
                return TimedLoad.FunctionProblem(text, l.Series) is { } wrong ? throw ApiException.BadParam(name, wrong.English) : text;
            }
        }

        /// <summary>[yuk-dizi] The load's series as given: numbers, or the columns of a file.</summary>
        private void ReadSeries(JsonObject p, TimedLoad l)
        {
            if (!p.ContainsKey("series")) return;
            if (p["series"] == null)
            {
                l.Series = null;
                return;
            }

            if (p["series"] is not JsonArray { Count: >= 1 and <= 32 } a) throw ApiException.BadParam("series", "1 to 32 of {name, t, v} or {file}, or null");
            var list = new List<LoadSeries>();
            foreach (var n in a)
            {
                var q = n as JsonObject ?? throw ApiException.BadParam("series", "each {name, t, v} or {file}");
                if (J.Str(q, "file") is { } file)
                {
                    ApiException.OnlyFields(q, "series", "file");
                    string full = SafePath(file, ".csv", ".txt");
                    if (!File.Exists(full)) throw ApiException.BadParam("file", "there is no such file");
                    if (new FileInfo(full).Length > 64L << 20) throw ApiException.BadParam("file", "over 64 MB");
                    try
                    {
                        list.AddRange(LoadSeries.Read(File.ReadAllText(full), Path.GetFileName(full), list.Select(s => s.Name)));
                    }
                    catch (LoadSeriesException ex)
                    {
                        throw ApiException.BadParam("file", Told.Of(ex).English);
                    }
                }
                else
                {
                    ApiException.OnlyFields(q, "series", "name", "t", "v");
                    var s = new LoadSeries(J.ReqStr(q, "name"), null, Numbers(q, "t"), Numbers(q, "v"));
                    if (s.Problem() is { } wrong) throw ApiException.BadParam("series", wrong.English);
                    list.Add(s);
                }
            }

            l.Series = list;

            static double[] Numbers(JsonObject q, string name)
            {
                if (q[name] is not JsonArray a) throw ApiException.BadParam(name, "an array of numbers");
                var v = new double[a.Count];
                for (int i = 0; i < v.Length; i++)
                    if (a[i] is not JsonValue one || !one.TryGetValue(out v[i])) throw ApiException.BadParam(name, $"its item {i} is not a number");
                return v;
            }
        }

        /// <summary>The optional fields given, into the load; refused with the reason when it cannot run so.</summary>
        private static void ReadLoad(JsonObject p, TimedLoad l)
        {
            if (J.Str(p, "frame") is { } frame)
                l.Local = frame switch { "part" => true, "world" => false, _ => throw ApiException.BadParam("frame", "world | part") };
            if (p.ContainsKey("at")) l.Point = J.Vec(p, "at", 1e5);
            if (J.Num(p, "start", 0, 1e9) is { } start) l.Start = start;
            if (J.Num(p, "duration", 0, 1e9) is { } duration) l.Duration = duration;
            if (J.Num(p, "rise", 0, 1e9) is { } rise) l.Rise = rise;
            if (J.Num(p, "fall", 0, 1e9) is { } fall) l.Fall = fall;
            if (J.Str(p, "shape") is { } shape)
            {
                int k = Array.FindIndex(LoadShapes, s => string.Equals(s.Name, shape, StringComparison.OrdinalIgnoreCase));
                if (k < 0) throw ApiException.BadParam("shape", "one of " + string.Join(" | ", LoadShapes.Select(s => s.Name)));
                l.Shape = LoadShapes[k].Shape;
            }

            if (J.Num(p, "frequency_hz", 0, 1e4) is { } hz) l.Frequency = hz;
            if (J.Int(p, "repeat") is { } repeat) l.Repeat = repeat is >= 0 and <= 1_000_000 ? repeat : throw ApiException.BadParam("repeat", "must be within 0 … 1000000");
            if (J.Num(p, "every", 0, 1e9) is { } every) l.Every = every;
            if (p.ContainsKey("limit")) l.Limit = J.Num(p, "limit", 0, 1e12);
            l.Whole = J.Bool(p, "whole", l.Whole);
            l.Off = !J.Bool(p, "enabled", !l.Off);
            if (p.ContainsKey("name")) l.Name = J.Str(p, "name");
            if (l.Problem() is { } wrong) throw ApiException.BadParam(p.ContainsKey("duration") ? "duration" : "kind", wrong.English);
        }

        /// <summary>[yuk-tetik] What the load waits for, its names turned into ids; refused when the world has no such part, zone or pin.</summary>
        private void ReadWhen(WorldRunner w, JsonObject p, TimedLoad l)
        {
            if (!p.ContainsKey("when")) return;
            if (p["when"] == null)
            {
                l.When = null;
                return;
            }

            var q = p["when"] as JsonObject ?? throw ApiException.BadParam("when", "an object {event, …} or null");
            ApiException.OnlyFields(q, "when", "event", "of", "with", "zone", "node", "level", "again");
            string name = J.ReqStr(q, "event");
            int k = Array.FindIndex(LoadEvents, e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
            if (k < 0) throw ApiException.BadParam("event", "one of " + string.Join(" | ", LoadEvents.Select(e => e.Name)));
            var when = new LoadTrigger { Event = LoadEvents[k].Event, Again = J.Bool(q, "again", false), Level = J.Num(q, "level", -1e9, 1e12) ?? 0 };
            if (J.Str(q, "of") is { Length: > 0 } of)
                when.Of = when.Event == LoadEvent.Break && w.World.Joints.FirstOrDefault(j => string.Equals(j.Id, of, StringComparison.OrdinalIgnoreCase)) is { } joint ? joint.Id : ObjectId(of);
            if (when.Event == LoadEvent.Contact && J.Str(q, "with") is { Length: > 0 } with)
                when.With = string.Equals(with, InteractionGraph.World, StringComparison.OrdinalIgnoreCase) ? InteractionGraph.World : ObjectId(with);
            if (when.OfZone)
            {
                when.With = ObjectId(J.ReqStr(q, "zone"));
                if (!WorldPhysics.IsTrigger(w.World.Find(when.With)!)) throw ApiException.BadParam("zone", "it is not a trigger zone (its parameter trigger is not 1)");
            }

            if (when.OfPin)
            {
                string node = J.ReqStr(q, "node");
                if (w.Simulator != null) w.NodeVoltage(node);   // refused with the nets there are
                int colon = node.LastIndexOf(':');
                var on = colon > 0 ? w.World.Objects.FirstOrDefault(o => o.Id == node.Substring(0, colon) || string.Equals(o.Name, node.Substring(0, colon), StringComparison.OrdinalIgnoreCase)) : null;
                when.Pin = on != null ? on.Id + node.Substring(colon) : node;
            }

            l.When = when;
        }

        private static JsonObject? WhenJson(WorldRunner w, TimedLoad l)
        {
            if (l.When is not { } when) return null;
            var r = new JsonObject { ["event"] = LoadEvents.First(e => e.Event == when.Event).Name };
            if (!when.OfPin) r["of"] = string.IsNullOrEmpty(when.Of) ? when.OfZone ? null : l.Target : when.Of;
            if (when.Event == LoadEvent.Contact) r["with"] = string.IsNullOrEmpty(when.With) ? null : when.With;
            if (when.OfZone) r["zone"] = when.With;
            if (when.OfPin) r["node"] = when.Pin;
            if (when.OfPin || when.Event == LoadEvent.Contact) r["level"] = J.N(when.Level);
            r["again"] = when.Again;
            r["happened"] = w.Physics?.TimedLoadEventAt(l.Id) is { } at ? J.N(at) : null;
            return r;
        }

        private static JsonObject LoadJson(WorldRunner w, TimedLoad l)
        {
            var r = new JsonObject
            {
                ["id"] = l.Id, ["target"] = l.Target, ["target_name"] = w.World.Find(l.Target)?.Name, ["kind"] = LoadKinds.First(k => k.Kind == l.Kind).Name,
                ["vector"] = new JsonArray(Part(l.XOf, l.X), Part(l.YOf, l.Y), Part(l.ZOf, l.Z)), ["size"] = l.Size, ["unit"] = TimedLoad.UnitOf(l.Kind, l.OfJoint && w.World.Joints.Any(j => j.Id == l.Target && j.Kind == WorldJointKind.Slider)), ["frame"] = l.Local ? "part" : "world", ["at"] = l.Point is { } at ? J.V(at) : null,
                ["start"] = J.N(l.Start), ["duration"] = J.N(l.Duration), ["rise"] = J.N(l.Rise), ["fall"] = J.N(l.Fall),
                ["shape"] = LoadShapes.First(s => s.Shape == l.Shape).Name, ["frequency_hz"] = J.N(l.Frequency), ["repeat"] = l.Times, ["every"] = J.N(l.Every),
                ["limit"] = l.Limit is { } most ? J.N(most) : null, ["whole"] = l.Whole, ["enabled"] = !l.Off, ["name"] = l.Name,
            };
            if (l.OfJoint) r["value"] = Part(l.XOf, l.X);
            static JsonNode? Part(string? function, double number) => function != null ? JsonValue.Create(function) : J.N(number);
            if (WhenJson(w, l) is { } waits) r["when"] = waits;   // [yuk-tetik]
            if (l.Series != null)
                r["series"] = new JsonArray(l.Series.Select(s => (JsonNode)new JsonObject
                {
                    ["name"] = s.Name, ["file"] = s.File, ["samples"] = s.Times.Length, ["ends"] = J.N(s.End), ["min"] = J.N(s.Values.Min()), ["max"] = J.N(s.Values.Max())
                }).ToArray());
            if (l.Track != null) r["track"] = new JsonObject { ["every"] = J.N(l.TrackEvery), ["samples"] = l.Track.Length / 3 };   // [elle-cekme] a recorded pull
            if (w.Physics?.TimedLoadNow(l.Id) is { } now)
                r["now"] = new JsonObject { ["level"] = J.N(now.Level), ["value"] = J.V(w.Physics.TimedLoadValue(l.Id) ?? default), ["force"] = J.V(now.Force), ["torque"] = J.V(now.Torque), ["point"] = J.V(now.Point) };
            return r;
        }
    }
}
