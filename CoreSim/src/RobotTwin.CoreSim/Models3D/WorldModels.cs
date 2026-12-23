using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>A model an object of the world is drawn by: and how far up it stands in the object's frame.</summary>
    public readonly struct StandingModel
    {
        public StandingModel(PartModel model, double lift = 0) => (Model, Lift) = (model, lift);

        public PartModel Model { get; }

        /// <summary>Millimetres.</summary>
        public double Lift { get; }
    }

    /// <summary>
    /// [bas-isik] Which model each object of a world is drawn by, asked by the app's scene and by a picture made without a window
    /// alike: parts, ready wheels and propellers, gears and bearings.
    /// </summary>
    public static class WorldModels
    {
        /// <summary>A ready part in its model frame (mm; wheels centred on the hub, propellers on the hub's bottom).</summary>
        public static PartModel Ready(ReadyPartSpec spec, string? colour = null) =>
            PartModels.Of(new ModelRequest("ready", spec.Id + "|" + (colour ?? spec.Color), b => Gen.ReadyPart(b, spec, colour)));

        /// <summary>A gear, pulley, bearing, shaft or screw in its own frame (mm; the axis along +Z from z = 0).</summary>
        public static PartModel Drive(DrivePartSpec spec, string? colour = null) =>
            PartModels.Of(new ModelRequest("drive", spec.Id + "|" + (colour ?? spec.Color), b => Gen.DrivePart(b, spec, colour)));

        /// <summary>A body of the "wheel" shape, in its own colour (mm; centred, the axle along Y).</summary>
        public static PartModel PlainWheel(double diameter, double width, uint rgb) =>
            PartModels.Of(new ModelRequest("wheel-body", FormattableString.Invariant($"{diameter:0.###}|{width:0.###}|{rgb:X6}"), b => Gen.PlainWheel(b, diameter, width, rgb)));

        public static double StepperLength(IReadOnlyDictionary<string, string> p) =>
            p.TryGetValue("length", out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double l) && l > 5 ? l : 40;

        public static string RegulatorModel(IReadOnlyDictionary<string, string> p) => p.TryGetValue("model", out var m) && !string.IsNullOrWhiteSpace(m) ? m : "LM2596";

        /// <summary>[hucre-model] A feeder's carton (mm; centred).</summary>
        public static PartModel Carton(double sx, double sy, double sz) =>
            PartModels.Of(new ModelRequest("carton", string.Format(CultureInfo.InvariantCulture, "{0:0.##}x{1:0.##}x{2:0.##}", sx, sy, sz), b => Gen.Carton(b, sx, sy, sz)));

        /// <summary>The models an object is drawn by, or none: a plain body, a CAD part, a board.</summary>
        public static IReadOnlyList<StandingModel> Of(WorldObject o, PartLibrary library)
        {
            if (o.Kind == WorldObjectKind.Body)
            {
                if (ReadyParts.Of(o) is { } ready) return new[] { new StandingModel(Ready(ready, o.Color), ready.IsWheel ? ready.Radius * 1000 : 0) };
                if (DriveParts.Of(o) is { } drive) return new[] { new StandingModel(Drive(drive, o.Color)) };
                return Array.Empty<StandingModel>();
            }

            if (o.Kind != WorldObjectKind.Component || o.PartId == null || library.Find(o.PartId) is not { } def) return Array.Empty<StandingModel>();
            var p = library.ResolveParameters(def, o.PresetId != null ? library.FindPreset(o.PresetId) : null, o.Parameters);
            var model = PartModels.Of(def, p);
            // (a model no cable can reach is no use in a world: a plain box stands for it, in the app too)
            return model.Anchors.Count == 0 && def.Pins.Count > 0 ? Array.Empty<StandingModel>() : new[] { new StandingModel(model) };
        }
    }
}
