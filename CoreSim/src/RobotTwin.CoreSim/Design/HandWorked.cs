using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [elle-isletme] What a hand works of a part in a running circuit: a button's cap, a switch's lever, a knob; and on a bench, where
    /// nothing else gives it, the light, the temperature or the distance a sensor sees and the load on a motor's shaft
    /// (docs/gelistirici/tasarim/elle-isletme-api.md). The value is the part's, not its contacts': an emergency stop that is
    /// pressed is "true", and both of its contacts open.
    /// </summary>
    public sealed class HandWorked
    {
        public const string Button = "button", Switch = "switch", Plug = "plug", Knob = "knob", Temperature = "temperature", Light = "light", Distance = "distance", Level = "level", Load = "load";

        private readonly Func<double> _read;
        private readonly Action<double> _write;
        private readonly bool _opens;   // worked, its first contact opens (an emergency stop's)

        private HandWorked(string kind, string unit, double min, double max, AnalogDevice device, Func<double> read, Action<double> write, bool opens = false)
        {
            (Kind, Unit, Min, Max, Device, _read, _write, _opens) = (kind, unit, min, max, device, read, write, opens);
        }

        /// <summary>What of it changes: one of the names above.</summary>
        public string Kind { get; }

        /// <summary>The unit of its value; empty: a share, or a state.</summary>
        public string Unit { get; }

        public double Min { get; }
        public double Max { get; }

        /// <summary>The device the value is set on (the first of its contacts).</summary>
        public AnalogDevice Device { get; }

        /// <summary>What a sensor module measures ("obstacle", "moisture" …); empty: not told.</summary>
        public string Quantity { get; private set; } = string.Empty;

        /// <summary>A sensor module's model ("LM35"); empty: not told.</summary>
        public string Model { get; private set; } = string.Empty;

        /// <summary>It is one of two states: pressed or not, closed or open, plugged in or pulled out.</summary>
        public bool TwoState => Kind is Button or Switch or Plug;

        /// <summary>Its value now (a state: 1 or 0).</summary>
        public double Value
        {
            get => _read();
            set => _write(Math.Max(Min, Math.Min(Max, value)));
        }

        /// <summary>Whether its contact is closed; null: it has none. Of an emergency stop its first, which opens as it is pressed.</summary>
        public bool? Closed
        {
            get => TwoState ? Value > 0.5 != _opens : null;
            set
            {
                if (TwoState && value is { } closed) Value = closed != _opens ? 1 : 0;
            }
        }

        /// <summary>What a hand works of a part, by its definition, its parameters and its devices in the circuit; null: nothing.</summary>
        public static HandWorked? Of(PartDefinition def, IReadOnlyDictionary<string, string> parameters, IReadOnlyList<AnalogDevice> devices)
        {
            if (devices.Count == 0) return null;
            if (ContactsOf(def.Id, devices) is { } contacts) return contacts;
            if (UsbPlug(devices) is { } plug) return plug;
            string Text(string key) => parameters.TryGetValue(key, out var v) ? v : string.Empty;
            if (def.Id == "sensor-module" && devices.OfType<ControlledSource>().FirstOrDefault() is { } source) return Module(source, Text("quantity"), Text("model"));
            foreach (var d in devices)
                switch (d)
                {
                    case Potentiometer pot:
                        return new HandWorked(Knob, string.Empty, 0, 1, pot, () => pot.Position, v => pot.Position = v);
                    case Thermistor ntc:
                        return new HandWorked(Temperature, "°C", -100, 1000, ntc, () => ntc.SensedTempC, v => ntc.SensedTempC = v);
                    case Photoresistor ldr:
                        return new HandWorked(Light, "lx", 0, 200_000, ldr, () => ldr.Lux, v => ldr.Lux = v);
                    case UltrasonicSensor sonar:
                        return new HandWorked(Distance, "m", 0, 1000, sonar, () => sonar.Distance, v => sonar.Distance = v);
                    case DcMotor motor:
                        return new HandWorked(Load, "N·m", 0, 1e5, motor, () => motor.LoadTorque, v => motor.LoadTorque = v);
                    case StepperMotor stepper:
                        return new HandWorked(Load, "N·m", 0, 1e5, stepper, () => stepper.LoadTorque, v => stepper.LoadTorque = v);
                }

            return null;
        }

        /// <summary>The contacts a hand works of a part, by its definition's id; null: it has none (a relay's coil and a battery's protection move theirs).</summary>
        public static HandWorked? ContactsOf(string partId, IReadOnlyList<AnalogDevice> devices) => partId switch
        {
            "button" => Contacts(Button, devices, _ => true),
            "switch" or "mcb" or "rcd" or CellParts.DoorSwitchId => Contacts(Switch, devices, _ => true),   // (an rcd's two poles are on one lever)
            CellParts.EstopId => Contacts(Button, devices, _ => false),
            CellParts.LimitId => Contacts(Button, devices, d => d.Id.EndsWith("NO", StringComparison.Ordinal)),
            _ => null
        };

        /// <summary>[usb-tak] A USB cable's plug, by the boards' and packs' devices it feeds; null: a cable feeds none of them.</summary>
        public static HandWorked? UsbPlug(IReadOnlyList<AnalogDevice> devices) => Contacts(Plug, devices.Where(d => d.Id.EndsWith(UsbContact, StringComparison.Ordinal)).ToList(), _ => true);

        /// <summary>What a board's or a pack's contact at its USB cable is called, after its designator (WirelessParts.UsbSupply).</summary>
        internal const string UsbContact = ".USBSW";

        /// <param name="closes">Whether a contact closes as the part is worked.</param>
        private static HandWorked? Contacts(string kind, IReadOnlyList<AnalogDevice> devices, Func<Analog.Devices.Switch, bool> closes)
        {
            var contacts = devices.OfType<Analog.Devices.Switch>().Select(s => (Contact: s, Closes: closes(s))).ToArray();
            if (contacts.Length == 0) return null;
            var (first, does) = contacts[0];
            return new HandWorked(kind, string.Empty, 0, 1, first, () => first.Closed == does ? 1 : 0, v =>
            {
                foreach (var (contact, on) in contacts) contact.Closed = v > 0.5 == on;
            }, !does);
        }

        /// <summary>[oda-isisi] Whether a module that measures <paramref name="quantity"/> is a TMP36 (true) or an LM35 (false); null: neither.</summary>
        internal static bool? Thermometer(string quantity, string model) =>
            quantity != "temperature" ? null
            : model.IndexOf("TMP36", StringComparison.OrdinalIgnoreCase) >= 0 ? true
            : model.IndexOf("LM35", StringComparison.OrdinalIgnoreCase) >= 0 ? false : (bool?)null;

        /// <summary>An analog module by what it measures: a thermometer takes the temperature, a thumb stick its place, any other its output.</summary>
        private static HandWorked Module(ControlledSource source, string quantity, string model)
        {
            if (Thermometer(quantity, model) is { } tmp36)
                return new HandWorked(Temperature, "°C", tmp36 ? -40 : 0, tmp36 ? 125 : 150, source, () => (source.Level - (tmp36 ? 0.5 : 0)) * 100,
                    v => source.Level = Sandbox.Sensing.WorldSensing.TemperatureVolts(tmp36, v)) { Quantity = quantity, Model = model };
            return new HandWorked(quantity == "position" ? Knob : Level, source.Ratiometric ? string.Empty : "V", 0, source.Ratiometric ? 1 : 100, source, () => source.Level,
                v => source.Level = v) { Quantity = quantity, Model = model };
        }
    }
}
