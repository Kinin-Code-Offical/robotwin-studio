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
            "address", "aim", "aim.axis", "air3d", "airfoil", "autostart", "backlash", "bore", "burst", "capacity", "cforce", "cforce.local",
            "close.at", "closed", "cloth", "cloth.bend", "cloth.cells", "cloth.pin", "cloth.seam", "cloth.seam_efficiency", "cloth.shear", "cloth.strength", "cloth.stretch", "collision.assembly", "collision.pieces", "collision.shape", "collision.tolerance",
            "color", "control", "control.arm", "control.chord", "control.deflection", "control.gain", "control.horn",
            "control.linkage", "control.offset", "control.rod", "control.servo", "control.torque", "ctorque", "ctorque.local",
            "dihedral", "downwash", "fault_at", "fault_value", "feed_period", "firmware", "flex", "flex.damping", "flex.layer",
            "flex.layer.share", "flex.radius", "flex.segments", "follow.parent", "follow.parent.rest", "follow.pos",
            "follow.pos.axes", "follow.pos.offset", "follow.rot", "follow.rot.offset", "format", "framesize", "gas",
            "grain", "grain.core", "grain.diameter", "grain.length", "grain.segments", "group", "heat.hold", "heat.w",
            "height", "hidden", "hinge.at", "hinge.damping", "hinge.face", "hinge.length", "hinge.thickness", "hole",
            "hole.u", "hole.z", "holes", "hose.dir", "host", "hostname", "http_body", "ignite.at", "igniter", "igniter.charge",
            "igniter.time", "inactive", "incidence", "io_v", "ip", "launch", "launch.delay", "layer", "length", "lid.of",
            "liquid", "liquid.empty", "liquid.flow", "liquid.flow.dir", "liquid.flow.max", "liquid.iterations", "liquid.spacing",
            "locked", "loop", "magnet", "nozzle", "nozzle.axis", "nozzle.exit", "open.at", "opening", "opening_w",
            "parachute", "parachute.cd", "parachute.deploy", "plate", "plugged", "points", "power", "pressure", "program",
            "q0", "range", "rb.angdamping", "rb.com", "rb.damping", "rb.inertia", "rb.interp", "rb.kinematic", "rb.kinspin",
            "rb.kinvel", "rb.lockpos", "rb.lockrot", "reflectance", "resistance", "rod", "running", "safety_restart",
            "screwed", "seed", "shell", "source", "speed", "ssid", "stopper", "stroke", "surface", "sweep", "symmetric",
            "tag", "target", "temperature", "tipchord", "transmittance", "trigger", "tube.bottom", "tube.wall", "unit",
            "usb", "valve.at", "vessel", "voltage", "volume", "wall", "water", "water.current.x", "water.current.y",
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
            ["collision.tolerance"] = (0.01, 100),   // [dr-evolvent] % of the solid's volume
            ["collision.pieces"] = (1, 256),
        };

        /// <summary>The names a liquid body's "liquid" may hold.</summary>
        public static IEnumerable<string> LiquidNames => LiquidKind.All.SelectMany(k => new[] { k.Id, k.Name });

        /// <summary>The names open water's "water" may hold ("true" is fresh water).</summary>
        public static IEnumerable<string> WaterNames => new[] { "true" }.Concat(Fluids.Liquids.All.SelectMany(l => new[] { l.Id, l.Name }));
    }
}
