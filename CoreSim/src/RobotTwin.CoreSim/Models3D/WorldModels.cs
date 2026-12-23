using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>A model an object of the world is drawn by: how far up it stands in the object's frame, and whether the whole of it turns with the object's shaft.</summary>
    public readonly struct StandingModel
    {
        public StandingModel(PartModel model, double lift = 0, bool turns = false) => (Model, Lift, Turns) = (model, lift, turns);

        public PartModel Model { get; }

        /// <summary>Millimetres.</summary>
        public double Lift { get; }

        public bool Turns { get; }
    }

    /// <summary>
    /// [bas-isik] Which model each object of a world is drawn by, asked by the app's scene and by a picture made without a window
    /// alike: parts, ready wheels and propellers, gears and bearings, stepper motors, driver carriers, regulator modules.
    /// </summary>
    public static class WorldModels
    {
        /// <summary>A ready part in its model frame (mm; wheels centred on the hub, propellers on the hub's bottom).</summary>
        public static PartModel Ready(ReadyPartSpec spec, string? colour = null) =>
            PartModels.Of(new ModelRequest("ready", spec.Id + "|" + (colour ?? spec.Color), b => Gen.ReadyPart(b, spec, colour)));

        /// <summary>A gear, pulley, bearing, shaft or screw in its own frame (mm; the axis along +Z from z = 0).</summary>
        public static PartModel Drive(DrivePartSpec spec, string? colour = null) =>
            PartModels.Of(new ModelRequest("drive", spec.Id + "|" + (colour ?? spec.Color), b => Gen.DrivePart(b, spec, colour)));

        public static double StepperLength(IReadOnlyDictionary<string, string> p) =>
            p.TryGetValue("length", out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double l) && l > 5 ? l : 40;

        public static PartModel StepperBody(double length) =>
            PartModels.Of(new ModelRequest("stepper-body", length.ToString(CultureInfo.InvariantCulture), b => Gen.StepperBody(b, length)));

        public static PartModel StepperShaft(double length) =>
            PartModels.Of(new ModelRequest("stepper-shaft", length.ToString(CultureInfo.InvariantCulture), b => Gen.StepperShaft(b, length)));

        /// <summary>A stepper driver's carrier, the colour of its maker's board (a green A4988, a purple DRV8825, a black TMC2209).</summary>
        public static PartModel DriverCarrier(string partId)
        {
            uint pcb = partId switch
            {
                MotionParts.Drv8825Id => 0x4B2A7Au,
                MotionParts.Tmc2209Id => 0x1C1D21u,
                _ => 0x1B6B3Au
            };
            return PartModels.Of(new ModelRequest("stepper-driver", partId, b => Gen.A4988Carrier(b, pcb)));
        }

        /// <summary>A switching regulator's module.</summary>
        public static PartModel Regulator(string model) => PartModels.Of(new ModelRequest("regulator-module", model, b => Gen.RegulatorModule(b, model)));

        public static string RegulatorModel(IReadOnlyDictionary<string, string> p) => p.TryGetValue("model", out var m) && !string.IsNullOrWhiteSpace(m) ? m : "LM2596";

        /// <summary>
        /// A part the app draws with a scene model of its own (sensors looking at the world, a cell's machines, radio gear, an LED
        /// strip), which is not made here yet.
        /// </summary>
        public static bool HasOwnScene(string? partId) =>
            partId is LedStripWiring.PartId or WirelessParts.GamepadId or WirelessParts.UsbHostId or WirelessParts.RouterId or WirelessParts.BeaconId or WirelessParts.IrRemoteId or WirelessParts.NetServerId
                or SensingParts.CameraId or SensingParts.LidarId or SensingParts.GpsId or SensingParts.CompassId or SensingParts.EncoderMotorId
            || SensingParts.IsLineSensor(partId) || CellParts.IsCellPart(partId);

        /// <summary>The models an object is drawn by, or none: a plain body, a CAD part, a board, or a part of <see cref="HasOwnScene"/>.</summary>
        public static IReadOnlyList<StandingModel> Of(WorldObject o, PartLibrary library)
        {
            if (o.Kind == WorldObjectKind.Body)
            {
                if (ReadyParts.Of(o) is { } ready) return new[] { new StandingModel(Ready(ready, o.Color), ready.IsWheel ? ready.Radius * 1000 : 0) };
                if (DriveParts.Of(o) is { } drive) return new[] { new StandingModel(Drive(drive, o.Color)) };
                return Array.Empty<StandingModel>();
            }

            if (o.Kind != WorldObjectKind.Component || o.PartId == null || HasOwnScene(o.PartId) || library.Find(o.PartId) is not { } def) return Array.Empty<StandingModel>();
            if (MotionParts.IsDriver(o.PartId)) return new[] { new StandingModel(DriverCarrier(def.Id)) };
            var p = library.ResolveParameters(def, o.PresetId != null ? library.FindPreset(o.PresetId) : null, o.Parameters);
            if (o.PartId == MotionParts.StepperId)
            {
                double length = StepperLength(p);
                return new[] { new StandingModel(StepperBody(length)), new StandingModel(StepperShaft(length), 0, turns: true) };
            }

            if (PowerParts.IsModule(o.PartId)) return new[] { new StandingModel(Regulator(RegulatorModel(p))) };
            var model = PartModels.Of(def, p);
            // (a model no cable can reach is no use in a world: a plain box stands for it, in the app too)
            return model.Anchors.Count == 0 && def.Pins.Count > 0 ? Array.Empty<StandingModel>() : new[] { new StandingModel(model) };
        }
    }
}
