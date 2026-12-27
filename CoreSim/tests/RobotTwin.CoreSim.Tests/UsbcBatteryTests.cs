using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Radio;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[usbc] Lithium packs with a built-in USB-C charger and protection board.</summary>
    public class UsbcBatteryTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public UsbcBatteryTests(ITestOutputHelper output) => _out = output;

        private static (CompiledCircuit Compiled, AnalogSimulator Sim, Battery Cell, SchematicPart Bat) Circuit(string preset, double soc, bool usb, double? load)
        {
            var s = new Schematic { Title = "usbc" };
            var bat = s.AddPart(Lib, preset, new GridPoint(0, 0));
            bat.Parameters["soc"] = soc.ToString(System.Globalization.CultureInfo.InvariantCulture);
            bat.Parameters["usb"] = usb ? "true" : "false";
            VehicleTemplates.Tie(s, Lib, bat, "+", "VB");
            VehicleTemplates.Tie(s, Lib, bat, "-", "GND");
            if (load is double ohms)
            {
                var r = s.AddPart(Lib, "res-100", new GridPoint(20, 0));
                r.Parameters["resistance"] = ohms.ToString(System.Globalization.CultureInfo.InvariantCulture);
                r.Parameters["power"] = "50";
                VehicleTemplates.Tie(s, Lib, r, "A", "VB");
                VehicleTemplates.Tie(s, Lib, r, "B", "GND");
            }

            var compiled = CircuitCompiler.Compile(s, Lib);
            var sim = new AnalogSimulator(compiled.Circuit) { MaxSubstepsPerCall = 20_000 };
            sim.Initialize();
            return (compiled, sim, compiled.Device<Battery>(bat.RefDes)!, bat);
        }

        private static void Run(AnalogSimulator sim, double seconds, double dt = 0.05)
        {
            for (int i = 0; i < (int)Math.Round(seconds / dt); i++) sim.Step(dt);
        }

        [Fact]
        public void A18650ChargesAtConstantCurrentThenHoldsFourPointTwoVolts()
        {
            var low = Circuit("bat-18650-usbc", 0.3, true, null);
            Run(low.Sim, 30);
            _out.WriteLine($"30 % pack: {low.Cell.Current:F3} A, terminal {low.Sim.NodeVoltage("VB"):F3} V");
            Assert.InRange(-low.Cell.Current, 0.95, 1.02);   // constant current, set by the charger (1 A)
            double soc0 = low.Cell.StateOfCharge;
            Run(low.Sim, 60);
            Assert.InRange(low.Cell.StateOfCharge - soc0, 0.005, 0.008);   // 1 A for 60 s into 2.6 Ah = +0.64 %

            var full = Circuit("bat-18650-usbc", 0.995, true, null);
            Run(full.Sim, 30);
            _out.WriteLine($"99.5 % pack: {full.Cell.Current:F3} A, terminal {full.Sim.NodeVoltage("VB"):F3} V");
            Assert.True(-full.Cell.Current < 0.95, "constant-voltage phase: the current tapers");
            Assert.InRange(full.Compiled.Circuit.Find<PackConverter>(full.Bat.RefDes + ".CHG")!.Vout, 4.15, 4.22);
        }

        [Fact]
        public void AFullCellIsCutFromTheChargerOnlyAfterTheChipsDelayAndStillFeedsItsLoad()
        {
            // [bms-gecikme] [bms-iki-fet] a full 18650 pack on a 20 Ω load; a 5.5 V supply behind 0.2 Ω pushed onto it through a switch
            var s = new Schematic { Title = "usbc" };
            var bat = s.AddPart(Lib, "bat-18650-usbc", new GridPoint(0, 0));
            bat.Parameters["soc"] = "1";
            bat.Parameters["usb"] = "false";
            VehicleTemplates.Tie(s, Lib, bat, "+", "VB");
            VehicleTemplates.Tie(s, Lib, bat, "-", "GND");
            var r = s.AddPart(Lib, "res-100", new GridPoint(20, 0));
            r.Parameters["resistance"] = "20";
            r.Parameters["power"] = "50";
            VehicleTemplates.Tie(s, Lib, r, "A", "VB");
            VehicleTemplates.Tie(s, Lib, r, "B", "GND");
            var compiled = CircuitCompiler.Compile(s, Lib);
            var c = compiled.Circuit;
            int src = c.Node("src"), feed = c.Node("feed");
            c.Add(new VoltageSource("VX", src, c.Node("GND"), new DcWaveform(5.5)));
            var push = c.Add(new Switch("SX", src, feed, false) { ContactMaterial = null });
            c.Add(new Resistor("RX", feed, c.Node("VB"), 0.2));
            var sim = new AnalogSimulator(c) { MaxSubstepsPerCall = 20_000 };
            sim.Initialize();
            var bms = c.Find<LithiumProtection>(bat.RefDes + ".BMS")!;
            double Out() => sim.NodeVoltage("VB") - sim.NodeVoltage("GND");

            sim.Step(0.01);
            push.Closed = true;
            sim.Step(0.005);   // 5 ms past the over-charge voltage: far under the chip's 80 ms
            double spike = bms.CellVoltage;
            push.Closed = false;
            sim.Step(0.05);
            _out.WriteLine($"5 ms push: cell {spike:F2} V, then {Out():F2} V at the pins, cut: '{bms.Tripped}'");
            Assert.True(spike > bms.OverChargeV, $"the push takes the cell past the threshold ({spike:F2} V)");
            Assert.True(bms.Tripped.Length == 0, "a spike shorter than the chip's delay is not a full cell");

            push.Closed = true;
            sim.Step(0.2);   // held: the chip cuts the charger off
            double held = Out();
            _out.WriteLine($"200 ms push: cut: '{bms.Tripped}', cell {bms.CellVoltage:F2} V, pins {held:F2} V");
            Assert.StartsWith("aşırı şarj", bms.Tripped);
            Assert.True(compiled.Device<Battery>(bat.RefDes)!.Current > -0.01, "no charge reaches the cell any more");

            push.Closed = false;
            sim.Step(0.001);
            double through = Out();   // the load draws through the charge transistor's diode for a moment
            sim.Step(0.05);
            _out.WriteLine($"supply off: {through:F2} V at the pins a millisecond later, {Out():F2} V after 50 ms, cut: '{bms.Tripped}'");
            Assert.True(through > 3.0, $"the full cell still feeds its load ({through:F2} V)");
            Assert.True(bms.Tripped.Length == 0, "with the load drawing and the cell under the threshold the chip connects again");
            Assert.True(Out() > 4.0, "the pack is back at its cell's voltage");
        }

        [Fact]
        public void AnOverChargedCellStaysCutFromAChargerWithAWinding()
        {
            // [bms-birakma] the same full pack, charged through 1 mH (a generator's winding): cut, the winding's current rings
            // across the charge transistor; that is not a load drawing, and the cell is not connected again while it is pushed
            var s = new Schematic { Title = "usbc" };
            var bat = s.AddPart(Lib, "bat-18650-usbc", new GridPoint(0, 0));
            bat.Parameters["soc"] = "1";
            bat.Parameters["usb"] = "false";
            VehicleTemplates.Tie(s, Lib, bat, "+", "VB");
            VehicleTemplates.Tie(s, Lib, bat, "-", "GND");
            var compiled = CircuitCompiler.Compile(s, Lib);
            var c = compiled.Circuit;
            int src = c.Node("src"), feed = c.Node("feed");
            c.Add(new VoltageSource("VX", src, c.Node("GND"), new DcWaveform(5.5)));
            var push = c.Add(new Switch("SX", src, feed, false) { ContactMaterial = null });
            c.Add(new Coil("LX", feed, c.Node("VB"), 0.2, 1e-3));
            var sim = new AnalogSimulator(c) { MaxSubstepsPerCall = 200_000 };
            sim.Initialize();
            var bms = c.Find<LithiumProtection>(bat.RefDes + ".BMS")!;
            var cell = compiled.Device<Battery>(bat.RefDes)!;
            sim.Step(0.01);
            push.Closed = true;
            sim.Step(0.15);   // past the chip's 80 ms: cut

            Assert.StartsWith("aşırı şarj", bms.Tripped);
            double charged = 0;
            for (int i = 0; i < 300; i++)
            {
                sim.Step(1e-3);
                charged += Math.Max(0, -cell.Current) * 1e-3;
            }

            int again = sim.Events.Count(e => e.Code == EventCodes.BmsReconnected);
            _out.WriteLine($"pushed through 1 mH for 0.3 s after the cut: connected again {again} time(s), {charged * 1000:F3} mA·s into the cell, cut: '{bms.Tripped}'");
            Assert.Equal(0, again);
            Assert.True(charged < 1e-3, $"nothing more goes into the cell ({charged * 1000:F3} mA·s)");
        }

        [Fact]
        public void TheProtectionBoardCutsAFlatPackAndUsbCRevivesIt()
        {
            var flat = Circuit("bat-18650-usbc", 0.004, false, 4.0);   // a few tens of seconds from empty
            var bms = flat.Compiled.Circuit.Find<LithiumProtection>(flat.Bat.RefDes + ".BMS")!;
            Run(flat.Sim, 40);
            _out.WriteLine($"flat pack on 4 Ω: cell {bms.CellVoltage:F2} V, {bms.Tripped}");
            Assert.StartsWith("aşırı deşarj", bms.Tripped);
            Assert.True(Math.Abs(flat.Sim.NodeVoltage("VB") - flat.Sim.NodeVoltage("GND")) < 0.6, "the pack's output is cut");

            // Same flat cell with the USB-C cable in: the charger pushes current in through the FET's body diode.
            var charging = Circuit("bat-18650-usbc", 0.002, true, null);
            var bms2 = charging.Compiled.Circuit.Find<LithiumProtection>(charging.Bat.RefDes + ".BMS")!;
            Run(charging.Sim, 120);
            _out.WriteLine($"charging the flat pack: cell {bms2.CellVoltage:F2} V, {charging.Cell.Current:F2} A, cut: '{bms2.Tripped}'");
            Assert.True(bms2.Tripped.Length == 0, "the charger woke the protection chip and the FET reconnected");
            Assert.InRange(-charging.Cell.Current, 0.995, 1.005);   // [usb-sarj] past the 2.9 V until which it got a tenth
        }

        [Fact]
        public void AUsbCAaCellHoldsOnePointFiveVoltsUntilEmpty()
        {
            var half = Circuit("bat-aa-usbc", 0.5, false, 5.0);
            var low = Circuit("bat-aa-usbc", 0.05, false, 5.0);
            Run(half.Sim, 2);
            Run(low.Sim, 2);
            double vHalf = half.Sim.NodeVoltage("VB"), vLow = low.Sim.NodeVoltage("VB");
            _out.WriteLine($"USB-C AA on 5 Ω: {vHalf:F3} V at 50 %, {vLow:F3} V at 5 %");
            Assert.InRange(vHalf, 1.45, 1.52);
            Assert.InRange(vLow, 1.45, 1.52);   // an alkaline AA would be near 1.0 V here
            var alkaline = Circuit("bat-aa", 0.05, false, 5.0);
            Run(alkaline.Sim, 2);
            Assert.True(alkaline.Sim.NodeVoltage("VB") < 1.3);
        }

        [Fact]
        public void AWorldUsbCableChargesAPackAndUnpluggingStopsIt()
        {
            var w = new WorldDocument();
            var bat = w.AddComponent(Lib, "bat-2s-usbc", new WorldPose());
            bat.Parameters["soc"] = "0.4";
            var pc = w.AddComponent(Lib, "usb-pc", new WorldPose { X = 0.3 });
            pc.Name = "Şarj adaptörü";
            pc.Parameters["target"] = bat.Id;
            var circuit = WorldCompiler.Compile(w, Lib);
            var sim = new AnalogSimulator(circuit.Compiled.Circuit) { MaxSubstepsPerCall = 20_000 };
            sim.Initialize();
            var cell = circuit.Compiled.DevicesOf(circuit.ComponentRef(bat.Id)!).OfType<Battery>().Single();
            Run(sim, 20);
            _out.WriteLine($"2S pack plugged: {cell.Current:F3} A");
            Assert.InRange(-cell.Current, 0.9, 1.02);
            Assert.True(WorldUsb.SetPlugged(circuit, bat.Id, false));
            Run(sim, 5);
            Assert.True(Math.Abs(cell.Current) < 0.01, "unplugged: no charge current");
        }
    }
}
