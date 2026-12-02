using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-enerji-defteri] The world's energy ledger (Sandbox/EnergyLedger.cs): its stores, and the couplings that book what
    /// they move. Booked so far: the cells' chemical energy into the circuit and a supply's from outside; the circuit's
    /// losses into the parts' heat (devices, cells' internal resistance, motors' copper and friction, a Peltier's input);
    /// bearings' and contacts' friction and impacts into heat (a floor's share to the room); heat to the room's air;
    /// evaporation and boiling into vapour and dew back into heat. Not yet: a motor's shaft into the bodies and the air's
    /// drag on them: they show as what the circuit and the bodies are short of.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public EnergyLedger Energy { get; } = new EnergyLedger();

        private double _contactHeatBooked;

        /// <summary>
        /// Each account's store now (J), by <see cref="EnergyAccount"/>: the bodies' motion and height, the parts' and
        /// liquids' heat above the room, the cells' charge × their open-circuit voltage (the circuit, vapour and the room
        /// keep none here).
        /// </summary>
        public double[] EnergyStores()
        {
            var s = new double[Enum.GetValues(typeof(EnergyAccount)).Length];
            var g = Scene.Gravity;
            foreach (var b in Scene.Bodies)
            {
                if (b.IsStatic) continue;
                var w = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
                s[(int)EnergyAccount.Mechanical] += 0.5 * b.Mass * b.Velocity.LengthSquared
                                                  + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z)
                                                  - b.Mass * g.Dot(b.Position);
            }

            foreach (var n in _thermalNodes)
            {
                if (n.Field != null)
                    for (int c = 0; c < n.Field.Count; c++) s[(int)EnergyAccount.Thermal] += n.Field.C[c] * (n.Field.T[c] - _ambient);
                else s[(int)EnergyAccount.Thermal] += n.Capacity * (n.T - _ambient);
            }

            foreach (var l in _liquids)
                if (!double.IsNaN(l.T)) s[(int)EnergyAccount.Thermal] += l.Capacity * (l.T - _ambient);
            foreach (var b in Cells()) s[(int)EnergyAccount.Chemical] += ChemicalEnergy(b);
            return s;
        }

        /// <summary>Each account now: its store, what came in and went out, and what it is short of (J).</summary>
        public IReadOnlyList<(EnergyAccount Account, double Store, double In, double Out, double Unaccounted)> EnergyBalance()
        {
            var stores = EnergyStores();
            if (!Energy.Started) Energy.Start(stores);
            var list = new List<(EnergyAccount, double, double, double, double)>();
            foreach (EnergyAccount a in Enum.GetValues(typeof(EnergyAccount)))
            {
                bool kept = a == EnergyAccount.Mechanical || a == EnergyAccount.Thermal || a == EnergyAccount.Chemical || a == EnergyAccount.Electrical;
                list.Add((a, stores[(int)a], Energy.In(a), Energy.Out(a), kept ? Energy.Unaccounted(a, stores[(int)a]) : 0));
            }

            return list;
        }

        /// <summary>The cells in the world's circuit.</summary>
        private IEnumerable<Battery> Cells()
        {
            if (_circuit == null) yield break;
            foreach (var kv in _circuit.Compiled.DevicesByPart)
                foreach (var d in kv.Value)
                    if (d is Battery b) yield return b;
        }

        /// <summary>A cell's chemical energy left: its charge × its open-circuit voltage along its curve (J).</summary>
        private static double ChemicalEnergy(Battery b)
        {
            const int n = 50;
            double soc = Math.Max(0, Math.Min(1, b.StateOfCharge)), sum = 0;
            for (int i = 0; i < n; i++)
            {
                double s0 = soc * i / n, s1 = soc * (i + 1) / n;
                sum += 0.5 * (Battery.CellVoltage(b.Chemistry, s0) + Battery.CellVoltage(b.Chemistry, s1)) * (s1 - s0);
            }

            return sum * b.Cells * b.CapacityAh * 3600;
        }

        /// <summary>[cf-enerji-defteri] The circuit's sources over a physics step: the cells' chemical energy and a supply's from outside.</summary>
        private void BookSources(double dt)
        {
            if (!Energy.Started) Energy.Start(EnergyStores());
            if (_circuit == null) return;
            foreach (var kv in _circuit.Compiled.DevicesByPart)
                foreach (var d in kv.Value)
                {
                    if (d is Battery b) Energy.Book(EnergyAccount.Chemical, EnergyAccount.Electrical, b.OpenCircuitVoltage * b.Current * dt, "hücre");
                    else if (d is VoltageSource v && !(d is Ammeter)) Energy.Book(EnergyAccount.Room, EnergyAccount.Electrical, v.Voltage * v.Current * dt, "besleme");
                }

            // the cables' copper and plug contacts: their heat goes to the room's air (they keep their own temperature)
            double wires = 0;
            foreach (var wire in _circuit.CableDevices.Values) wires += Math.Abs(wire.Power);
            Energy.Book(EnergyAccount.Electrical, EnergyAccount.Room, wires * dt, "kablo");
        }

        /// <summary>[cf-enerji-defteri] Contact friction and impacts over a thermal step: what went into the bodies' heat, the rest to the floor.</summary>
        private void BookContacts(double intoBodies)
        {
            double total = Scene.ContactHeatTotal, made = total - _contactHeatBooked;
            _contactHeatBooked = total;
            Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Thermal, intoBodies, "temas");
            Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Room, made - intoBodies, "temas (zemin)");
        }
    }
}
