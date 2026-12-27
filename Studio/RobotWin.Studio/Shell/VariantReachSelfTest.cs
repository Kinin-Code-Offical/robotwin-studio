using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [varyant-her-yerde] --selftest: a project with an alternative chosen is that alternative in the app too. On the Circuit and Assembly pages
    /// its sensor answers at the alternative's address and the vehicle weighs what its battery does; in a world its board stands without what is left off.
    /// </summary>
    internal static class VariantReachSelfTest
    {
        public static string Check()
        {
            var wrong = new List<string>();
            var library = PartLibrary.Default;
            Vehicle(library, wrong);
            Board(library, wrong);
            RefDesChange Change(string from, string to) => new RefDesChange(new SchematicPart(), from, to);
            var renamed = Pages.SchematicPage.Renamed(new[] { Change("U?", "U1"), Change("U?", "U2"), Change("U9", "U3") });
            if (renamed.Count != 1 || renamed["u9"] != "U3") wrong.Add("two parts of one name lead to one board");
            return string.Join("; ", wrong);
        }

        private static void Vehicle(PartLibrary library, List<string> wrong)
        {
            var car = VehicleTemplates.ObstacleAvoider(library);
            var air = car.AddPart(library, "bmp280", new GridPoint(-20, 30));
            foreach (var (pin, net) in new[] { ("VCC", "3V3"), ("GND", "GND"), ("SDA", "SDA"), ("SCL", "SCL") }) VehicleTemplates.Tie(car, library, air, pin, net);
            foreach (var part in car.Parts.ToArray())
                if (part.PartId == "arduino-uno")
                {
                    VehicleTemplates.Tie(car, library, part, "3V3", "3V3");
                    VehicleTemplates.Tie(car, library, part, "A4", "SDA");
                    VehicleTemplates.Tie(car, library, part, "A5", "SCL");
                }

            var battery = car.Parts.First(p => p.PartId == "battery");
            double was = AssemblyDocument.PartMass(battery, library);
            var other = library.Presets.First(x => x.PartId == "battery" && Math.Abs(AssemblyDocument.PartMass(new SchematicPart { PartId = "battery", PresetId = x.Id }, library) - was) > 0.02);
            double now = AssemblyDocument.PartMass(new SchematicPart { PartId = "battery", PresetId = other.Id }, library);
            var variant = new DesignVariant { Name = "other" };
            variant.Edit(battery).PresetId = other.Id;
            variant.Edit(air).Parameters["address"] = "0x77";
            car.Variants.Add(variant);

            (double Mass, int Address) Run(string? name)
            {
                car.ActiveVariant = name;
                var workspace = new Workspace();
                workspace.Load(car, null);
                var run = workspace.Simulation;
                if (!run.Start()) return (double.NaN, -1);
                try
                {
                    run.Pause();
                    return (run.Mechanics?.TotalMass ?? double.NaN, (run.I2cDeviceOf(air.RefDes) as Bmp280)?.Address ?? -1);
                }
                finally
                {
                    run.Stop();
                }
            }

            var (drawn, chosen) = (Run(null), Run("other"));
            if (Math.Abs(chosen.Mass - drawn.Mass - (now - was)) > 1e-9) wrong.Add($"the vehicle weighs {chosen.Mass * 1000:0.0} g with the other battery, {drawn.Mass * 1000:0.0} g as drawn ({(now - was) * 1000:0.0} g apart)");
            if (drawn.Address != 0x76 || chosen.Address != 0x77) wrong.Add($"the barometer is at 0x{drawn.Address:X2} as drawn, at 0x{chosen.Address:X2} in the alternative");
        }

        private static void Board(PartLibrary library, List<string> wrong)
        {
            var sch = new Schematic { Title = "variant" };
            var low = sch.AddPart(library, "resistor", new GridPoint(0, 0));
            var tall = sch.AddPart(library, "arduino-uno", new GridPoint(30, 0));
            sch.Board = Models3D.BoardModels.BoardOf(sch, library);
            var variant = new DesignVariant { Name = "bare" };
            variant.Edit(tall).NotFitted = true;
            sch.Variants.Add(variant);
            foreach (var name in new[] { null, "bare" })
            {
                sch.ActiveVariant = name;
                var world = new WorldDocument();
                var o = world.AddBoard(world.AddDesign(new RobotTwin.CoreSim.Formats.ProjectPackage { Schematic = sch }), new WorldPose { Z = 0.5 });
                var model = World.ObjectModels.Build(o, world, library);
                var stands = model.Parts.Select(p => p.RefDes).Where(r => !r.Contains('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!stands.Contains(low.RefDes) || stands.Contains(tall.RefDes) != (name == null)) wrong.Add($"the board {(name ?? "as drawn")} carries {string.Join(", ", stands)}");
                double height = PinPlaces.BoardHeight(sch.Board, Variants.LeftOff(sch)) * 1e-3;
                if (Math.Abs(model.CollisionBounds.SizeZ - height) > 1e-6) wrong.Add($"the board {(name ?? "as drawn")} is {model.CollisionBounds.SizeZ * 1000:0.0} mm high here, {height * 1000:0.0} mm in a run without a window");
                if (name != null && model.Pins.Any(p => p.Pin.StartsWith(tall.RefDes + ".", StringComparison.OrdinalIgnoreCase))) wrong.Add("a cable can plug into what is not fitted");
            }
        }
    }
}
