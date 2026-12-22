using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [api-parametre] The parameters a world body's physics reads (Sandbox/WorldPhysics*.cs), and what each may hold: a
    /// liquid's name, open water's, the ranges of the counted and sized ones. A name a slip away from one of them ("cloth.cellz")
    /// or a value out of its range was taken and silently ignored or clamped (an outside tester's 0.12.0 run).
    /// BodyParameterTests keeps this list in step with the keys the source reads.
    /// </summary>
    public static class BodyParameters
    {
        public static IReadOnlyList<string> Known { get; } = new[]
        {
            "model", "name", "part", "position", "size", "electrical.conductivity",
            "address", "aim", "aim.axis", "air3d", "air3d.box", "air3d.cells", "air3d.speed", "airfoil", "autostart", "backlash", "bore", "burst", "capacity", "cforce", "cforce.local",
            "close.at", "closed", "cloth", "cloth.bend", "cloth.cells", "cloth.pin", "cloth.seam", "cloth.seam_efficiency", "cloth.shear", "cloth.strength", "cloth.stretch", "collision.assembly", "collision.pieces", "collision.shape", "collision.tolerance",
            "color", "control", "control.arm", "control.chord", "control.deflection", "control.gain", "control.horn",
            "control.linkage", "control.offset", "control.rod", "control.servo", "control.torque", "ctorque", "ctorque.local",
            "dihedral", "downwash", "fault_at", "fault_value", "feed_period", "firmware", "flex", "flex.damping", "flex.layer",
            "flex.layer.share", "flex.radius", "flex.segments", "follow.parent", "follow.parent.rest", "follow.pos",
            "follow.pos.axes", "follow.pos.offset", "follow.rot", "follow.rot.offset", "format", "framesize", "gas", "ghost",
            "grain", "grain.core", "grain.diameter", "grain.length", "grain.segments", "group", "heat.hold", "heat.w",
            "height", "hidden", "hinge.at", "hinge.damping", "hinge.face", "hinge.length", "hinge.thickness", "hole",
            "hole.u", "hole.z", "holes", "hose.dir", "host", "hostname", "http_body", "ignite.at", "igniter", "igniter.charge",
            "igniter.time", "inactive", "incidence", "io_v", "ip", "launch", "launch.delay", "layer", "length", "lid.of",
            "light", "light.angle", "light.inner", "light.k", "light.lm", "light.lux", "light.range",
            "liquid", "liquid.empty", "liquid.flow", "liquid.flow.dir", "liquid.flow.max", "liquid.iterations", "liquid.spacing",
            "locked", "loop", "magnet", "nozzle", "nozzle.axis", "nozzle.exit", "open.at", "opening", "opening_w",
            "parachute", "parachute.cd", "parachute.deploy", "plate", "plugged", "points", "power", "pressure", "program",
            "q0", "range", "rb.angdamping", "rb.com", "rb.damping", "rb.inertia", "rb.interp", "rb.kinematic", "rb.kinspin",
            "rb.kinvel", "rb.lockpos", "rb.lockrot", "reflectance", "resistance", "rod", "running", "safety_restart",
            "screwed", "seed", "shell", "source", "speed", "ssid", "stopper", "stroke", "surface", "sweep", "symmetric",
            "tag", "target", "temperature", "tipchord", "transmittance", "trigger", "tube.bottom", "tube.wall", "unit",
            "usb", "valve.at", "vessel", "voltage", "volume", "wall", "water", "water.current.x", "water.current.y",
            "water.gamma", "water.hs", "water.sea", "water.seadir", "water.seawaves", "water.seed", "water.tp",
            "water.wave", "water.wavedir", "water.wavelength", "width",
        };

        /// <summary>Families of keys made from a prefix (a hole's own keys: hole.u, hole.z, hole.-x.size …).</summary>
        public static IReadOnlyList<string> Families { get; } = new[] { "hole." };

        public static bool IsKnown(string key) =>
            Known.Contains(key, StringComparer.OrdinalIgnoreCase) || Families.Any(f => key.StartsWith(f, StringComparison.OrdinalIgnoreCase));

        /// <summary>The ranges of numbers the physics clamps or cannot use, by key.</summary>
        public static IReadOnlyDictionary<string, (double Min, double Max)> Ranges { get; } = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase)
        {
            ["cloth.cells"] = (2, 80),
            ["flex.segments"] = (2, 40),
            ["liquid.spacing"] = (1e-4, 0.1),
            ["wall"] = (1e-5, 1),
            ["tube.wall"] = (1e-5, 1),
            ["tube.bottom"] = (0, 1),
            ["temperature"] = (-273.15, 1e4),
            ["water.wave"] = (0, 20),
            ["water.wavelength"] = (1e-3, 1e4),
            ["flex.damping"] = (0, 1e3),
            ["heat.w"] = (-1e7, 1e7),
            ["volume"] = (0, 1e6),
            ["burst"] = (0, 1e5),
            ["water.hs"] = (0, 40),
            ["water.seawaves"] = (1, 1024),
            ["collision.tolerance"] = (0.01, 100),   // [dr-evolvent] % of the solid's volume
            ["collision.pieces"] = (1, 256),
        };

        private static HashSet<string> Set(string keys) => new HashSet<string>(keys.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

        /// <summary>[api-parametre] The keys the physics reads as a number: any other text there was taken, and the part ran with the number it has when none is set.</summary>
        public static IReadOnlyCollection<string> Numbers => NumberKeys;

        private static readonly HashSet<string> NumberKeys = Set(
            "air3d.box air3d.cells air3d.speed backlash burst close.at cloth.bend cloth.cells cloth.seam cloth.seam_efficiency cloth.shear cloth.strength cloth.stretch "
            + "collision.pieces collision.tolerance control.arm control.chord control.deflection control.gain control.horn control.offset control.rod "
            + "control.torque dihedral electrical.conductivity flex.damping flex.radius flex.segments grain.core grain.diameter grain.length grain.segments "
            + "heat.hold heat.w hinge.damping hinge.face hinge.length hinge.thickness ignite.at igniter.charge igniter.time incidence launch launch.delay liquid.flow liquid.flow.max liquid.iterations "
            + "liquid.spacing nozzle nozzle.exit open.at parachute parachute.cd pressure rb.angdamping rb.damping sweep temperature tipchord tube.bottom tube.wall "
            + "valve.at volume wall water.current.x water.current.y water.gamma water.hs water.seadir water.seawaves water.seed water.tp water.wave "
            + "water.wavedir water.wavelength");

        /// <summary>[api-parametre] The keys read as true or false.</summary>
        public static IReadOnlyCollection<string> Flags => FlagKeys;

        private static readonly HashSet<string> FlagKeys = Set(
            "air3d cforce.local cloth ctorque.local flex ghost hidden inactive liquid.empty locked rb.kinematic screwed shell vessel");

        /// <summary>[api-parametre] The keys read as three numbers, "x,y,z".</summary>
        public static IReadOnlyCollection<string> Vectors => VectorKeys;

        private static readonly HashSet<string> VectorKeys = Set("cforce ctorque rb.com rb.inertia rb.kinspin rb.kinvel");

        public static bool IsNumber(string key) => NumberKeys.Contains(key);
        public static bool IsFlag(string key) => FlagKeys.Contains(key);
        public static bool IsVector(string key) => VectorKeys.Contains(key);

        /// <summary>[api-parametre] The keys that name something, and the names there are: a vessel's gas, its propellant, a magnet's grade, a sea's spectrum.</summary>
        public static IReadOnlyDictionary<string, IReadOnlyList<string>> Words { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["gas"] = GasSpecies.Names,
            ["grain"] = Propellant.Names,
            [WorldPhysics.MagnetKey] = Magnetics.Grades,
            ["water.sea"] = new[] { "none", "jonswap", "pm", "pierson-moskowitz" },
            ["airfoil"] = new[] { "clarky", "naca2412", "naca-2412", "2412", "naca0012", "naca-0012", "0012", "flat", "plate", "duz", "düz" },
            ["nozzle.axis"] = Directions,
            ["liquid.flow.dir"] = Directions,
            ["hose.dir"] = Directions,
            [WorldConstraints.AimAxisKey] = Directions,
            [WorldPhysics.InterpolationKey] = new[] { "none", "interpolate", "extrapolate" },
            ["cloth.pin"] = new[] { "edge" },
        };

        private static IReadOnlyList<string> Directions => new[] { "+x", "-x", "+y", "-y", "+z", "-z", "x", "y", "z" };

        /// <summary>[api-parametre] The keys read as axes by their letters ("xz").</summary>
        public static bool IsAxes(string key) => AxesKeys.Contains(key);

        private static readonly HashSet<string> AxesKeys = Set("rb.lockpos rb.lockrot follow.pos.axes");

        public static bool ReadsAxes(string value) => value.Trim().All(c => "xyzXYZ".IndexOf(c) >= 0);

        /// <summary>true or false in the words an editor or a file may write them; null when the text is neither.</summary>
        public static bool? YesNo(string value) => value.Trim().ToLowerInvariant() switch
        {
            "true" or "1" or "evet" => true,
            "false" or "0" or "hayır" => false,
            _ => null,
        };

        /// <summary>
        /// [api-parametre] The object's values that nothing can read, from an older file or one written by hand: the simulation takes
        /// its own default for each without a word.
        /// </summary>
        public static IEnumerable<(string Key, string Value)> Unreadable(WorldObject o, Design.PartDefinition? part)
        {
            foreach (var kv in o.Parameters)
            {
                string key = kv.Key, value = (kv.Value ?? string.Empty).Trim();
                if (value.Length == 0) continue;
                bool read = true;
                if (o.PartId != null)
                {
                    if (part?.Parameters.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) is { } p) read = Design.PartValues.Read(p, value) != null;
                }
                else if (Words.TryGetValue(key, out var words)) read = words.Contains(value, StringComparer.OrdinalIgnoreCase);
                else if (IsNumber(key)) read = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d);
                else if (IsVector(key)) read = WorldPhysics.TryVector(value, out _);
                else if (IsFlag(key)) read = YesNo(value) != null;
                else if (IsAxes(key)) read = ReadsAxes(value);
                if (!read) yield return (key, value);
            }
        }

        /// <summary>The names a liquid body's "liquid" may hold.</summary>
        public static IEnumerable<string> LiquidNames => LiquidKind.All.SelectMany(k => new[] { k.Id, k.Name });

        /// <summary>The names open water's "water" may hold ("true" is fresh water).</summary>
        public static IEnumerable<string> WaterNames => new[] { "true" }.Concat(Fluids.Liquids.All.SelectMany(l => new[] { l.Id, l.Name }));
    }
}
