using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Industrial;

namespace RobotTwin.CoreSim.Sandbox.Radio
{
    /// <summary>
    /// [spp] An HC-05 style Bluetooth serial module on the world's radio: its UART pins (RXD, TXD) carry the frames bit by
    /// bit (<see cref="UartLine"/>), and while a master is connected what arrives on RXD goes over the air and what comes
    /// over the air goes out on TXD; STATE is high while connected. It is a discoverable slave under its name while VCC is
    /// above its regulator's dropout (3.6 V); below that it is off, its link drops and it drives nothing.
    /// </summary>
    public sealed class BtSerialModule
    {
        public BtSerialModule(Esp32RadioNode node, UartLine line, string name)
        {
            Node = node;
            Line = line;
            Name = name;
            Node.IsOn = () => Powered;
        }

        public Esp32RadioNode Node { get; }
        public UartLine Line { get; }
        public string Name { get; }
        public DigitalPin? State { get; set; }

        /// <summary>
        /// [radio-current] The module's draw from VCC, as its datasheets give it: about 35 mA while discoverable and waiting
        /// (inquiry and page scans, its LED blinking fast), about 8 mA once linked and idle.
        /// </summary>
        public Resistor? Load { get; set; }

        public double WaitingCurrent { get; set; } = 0.035;
        public double LinkedCurrent { get; set; } = 0.008;

        private void SetDraw(double amps)
        {
            if (Load == null) return;
            // its regulator draws the same current whatever VCC is (3.6–6 V): the load follows VCC to keep it
            double vcc = Supply?.Invoke() ?? 5.0;
            if (vcc < 1.0) vcc = 5.0;
            double r = vcc / Math.Max(1e-4, amps);
            if (Math.Abs(r - Load.Resistance) > 0.02 * Load.Resistance) Load.Resistance = r;
        }

        /// <summary>VCC − GND as the module's sense pin reads it (null: always powered).</summary>
        public Func<double>? Supply { get; set; }

        public bool Powered => Supply == null || Supply() >= 3.6;

        /// <summary>The open link, 0 when none.</summary>
        public int Connection { get; private set; }

        private bool _on;

        public void Step(RadioMedium m, double now)
        {
            if (!Powered)
            {
                if (_on) m.SppEnd(Node, now);
                _on = false;
                Connection = 0;
                Line.Receive(now);   // what reaches an unpowered RXD is lost
                if (State != null) State.Mode = PinMode.Input;
                if (Line.Tx != null) Line.Tx.Mode = PinMode.Input;
                return;
            }

            if (!_on)
            {
                m.SppBegin(Node, false, Name, now);
                _on = true;
                if (Line.Tx != null) Line.Tx.Mode = PinMode.OutputHigh;   // an idle line is high
            }

            while (m.SppPoll(Node, now) is { } ev)
            {
                if (ev.Kind == SppEvent.Opened && Connection == 0) Connection = ev.Connection;
                else if (ev.Kind == SppEvent.Closed && ev.Connection == Connection) Connection = 0;
            }

            // the wire is known only as far as the circuit has run: frames are taken up to its time, and what goes out
            // starts no earlier than it (the radio's clock and the circuit's can be a step apart)
            double circuit = Line.Rx is { } rx && !double.IsNaN(rx.Time) ? Math.Min(now, rx.Time) : now;
            var got = Line.Receive(circuit);
            if (Connection > 0 && got.Count > 0)
            {
                // a broken frame's byte is still sent, as a module's UART passes on what it latched
                m.SppWrite(Node, Connection, got.Select(g => g.Value).ToArray(), now);
            }

            if (Connection > 0)
            {
                var data = m.SppRead(Node, Connection, 4096, now);
                if (data == null) Connection = 0;
                else if (data.Length > 0) Line.Send(data, Line.Tx is { } tx && !double.IsNaN(tx.Time) ? Math.Max(now, tx.Time) : now);
            }

            if (State != null) State.Mode = Connection > 0 ? PinMode.OutputHigh : PinMode.OutputLow;
            SetDraw(Connection > 0 ? LinkedCurrent : WaitingCurrent);
        }
    }
}
