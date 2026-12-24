using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [objs] Positional audio (the camera is the listener, every sound comes from its object)
    /// and the light emitted by free-standing LEDs and lamps.
    /// </summary>
    public sealed partial class WorldSession
    {
        private Vec3 _earLast, _earVelocity;
        private DateTime _earTime;

        /// <summary>Called every frame with the 3D camera: where the ears are and which way they face.</summary>
        public void SetListener(Vec3 position, Vec3 forward, Vec3 up)
        {
            var now = DateTime.UtcNow;
            double dt = (now - _earTime).TotalSeconds;
            var v = dt > 1e-3 && dt < 0.5 ? (position - _earLast) / dt : Vec3.Zero;
            // Orbiting / zooming jumps are not a moving listener.
            if (v.Length > 15) v = Vec3.Zero;
            _earVelocity = _earVelocity * 0.7 + v * 0.3;
            _earLast = position;
            _earTime = now;
            _sounds.Listener = new AudioListener(position, forward, up, _earVelocity);
            _sounds.Locate ??= LocateSound;
            if (World != null && Simulator != null && (now - _hotChecked).TotalSeconds > 0.25)
            {
                _hotChecked = now;
                string? hot = null;
                double max = double.NegativeInfinity;
                foreach (var o in World.Objects)
                {
                    double t = Temperature(o);
                    if (!double.IsNaN(t) && t > max)
                    {
                        max = t;
                        hot = o.Id;
                    }
                }

                _sounds.HotSource = hot;
            }
        }

        private DateTime _hotChecked;

        /// <summary>World position and velocity of a sound's source: device "O3/M1", physics body "O3:shaft", object "O3" or a cable.</summary>
        private (Vec3 Position, Vec3 Velocity)? LocateSound(string source)
        {
            var world = World;
            if (world == null) return null;
            if (source.StartsWith("cable:", StringComparison.Ordinal))
            {
                var c = world.Cables.FirstOrDefault(x => "cable:" + x.Id == source);
                if (c == null) return null;
                var a = Where(world.Find(c.A.ObjectId));
                var b = Where(world.Find(c.B.ObjectId));
                return a != null && b != null ? ((a.Value + b.Value) * 0.5, Vec3.Zero) : null;
            }

            int cut = source.IndexOfAny(new[] { '/', ':' });
            var o = world.Find(cut > 0 ? source.Substring(0, cut) : source);
            var at = Where(o);
            if (at == null) return null;
            return (at.Value, Engine?.MotionOf(o!.Id)?.Velocity ?? Vec3.Zero);
        }

        private Vec3? Where(WorldObject? o)
        {
            if (o == null) return null;
            if (Engine?.PoseOf(o.Id) is { } p) return p.Position + p.Orientation.Rotate(new Vec3(0, 0, 0.012));
            return o.Pose.Position + new Vec3(0, 0, 0.012);
        }

        // ================================================================ light output

        private sealed class LightInfo
        {
            public readonly List<WorldLights.Emitter> Emitters = new List<WorldLights.Emitter>();
        }

        private readonly Dictionary<string, LightInfo?> _lights = new Dictionary<string, LightInfo?>(StringComparer.OrdinalIgnoreCase);
        private WorldCircuit? _lightsFor;

        /// <summary>True for parts that emit light into the world (LEDs, lamps, LED strips, power LEDs).</summary>
        public static bool IsLight(PartDefinition? def) => WorldLights.IsLight(def);

        /// <summary>
        /// Light an object emits right now: colour (linear 0..1 per channel, weighted by flux) and the luminous
        /// flux (lm) from the simulated current of each LED / lamp in it.
        /// </summary>
        public (double R, double G, double B, double Lumens) LightOutput(WorldObject o)
        {
            if (Circuit == null || o.Kind != WorldObjectKind.Component) return (0, 0, 0, 0);
            if (_lightsFor != Circuit)
            {
                _lights.Clear();
                _lightsFor = Circuit;
            }

            if (!_lights.TryGetValue(o.Id, out var info))
            {
                info = BuildLight(o);
                _lights[o.Id] = info;
            }

            if (info == null) return (0, 0, 0, 0);
            double r = 0, g = 0, b = 0, lm = 0;
            foreach (var e in info.Emitters)
            {
                double f = e.Flux;
                if (f <= 0) continue;
                r += e.R * f;
                g += e.G * f;
                b += e.B * f;
                lm += f;
            }

            return lm <= 0 ? (0, 0, 0, 0) : (r / lm, g / lm, b / lm, lm);
        }

        /// <summary>[ambient] The part's emitters from the one light model the world's light sensors use too.</summary>
        private LightInfo? BuildLight(WorldObject o)
        {
            var def = o.PartId != null ? _library.Find(o.PartId) : null;
            if (!IsLight(def) || Circuit?.ComponentRef(o.Id) is not { } r) return null;
            var preset = o.PresetId != null ? _library.FindPreset(o.PresetId) : null;
            var p = _library.ResolveParameters(def!, preset, o.Parameters);
            var info = new LightInfo();
            info.Emitters.AddRange(WorldLights.EmittersOf(def!, p, Circuit.Compiled.DevicesOf(r)));
            return info.Emitters.Count > 0 ? info : null;
        }
    }
}
