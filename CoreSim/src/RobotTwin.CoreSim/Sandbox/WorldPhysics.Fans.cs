using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-aktuator] A cased fan (Analog/Devices/Fan.cs) blows its rated airflow through its face: its body carries a
    /// propeller's disc the size of its blades' ring, turning at the fan's speed, whose thrust at the rated speed is the
    /// momentum of the rated flow through it, T = 2ρQ²/A (an actuator disc: the air at v_i = Q/A through the disc, 2·v_i in
    /// the wake), and whose drag on the shaft takes the ideal power T·v_i over a small fan's efficiency. Its slipstream cools
    /// what stands in front of it as any draught does; its thrust pushes the fan back and its torque twists its mount.
    /// What its blades give the air the ledger books to the room; the rest of what it draws heats the fan.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>A small axial fan's aerodynamic efficiency at free delivery: the ideal power over its shaft's.</summary>
        public const double FanEfficiency = 0.4;

        private sealed class FanUnit
        {
            public Fan Device = null!;
            public Propeller Disc = null!;
            public string ObjectId = string.Empty;
            public double Work;   // [is-isi] J its blades have given the air
        }

        private readonly List<FanUnit> _fans = new List<FanUnit>();

        private void BuildFans(WorldDocument world)
        {
            if (_circuit == null) return;
            foreach (var o in world.Objects)
            {
                if (!_items.TryGetValue(o.Id, out var it) || _circuit.ComponentRef(o.Id) is not { } r) continue;
                var fan = _circuit.Compiled.DevicesOf(r).OfType<Fan>().FirstOrDefault();
                if (fan == null) continue;
                var p = ParamsOf(o);
                var (diameter, thrust, power) = FreeDelivery(Read(p, "airflow", 10.2), p.TryGetValue("body", out var body) ? body : "4010");
                double w = fan.RatedSpeed;
                fan.InWorld = true;
                var disc = new Propeller
                {
                    Body = it.Body,
                    Mount = Vec3.Zero,
                    Axis = -Vec3.UnitZ,   // it blows out of its +Z face: its thrust the other way
                    Diameter = diameter,
                    ThrustCoefficient = thrust / (w * w),
                    TorqueCoefficient = power / (w * w * w),
                    SpinDirection = 1
                };
                Scene.Propellers.Add(disc);
                _fans.Add(new FanUnit { Device = fan, Disc = disc, ObjectId = o.Id });
            }
        }

        /// <summary>[fan-havasi] A fan's disc (m), its thrust (N) and what its blades give the air (W) at its free delivery (m³/h).</summary>
        internal static (double Diameter, double Thrust, double Power) FreeDelivery(double airflow, string body)
        {
            airflow = Math.Max(0, airflow) / 3600;   // m³/h → m³/s
            // the blades' ring: about 95 % of the frame, its hub 40 % of that; the disc of the same area
            double blades = 0.95 * FanFrame(body), area = Math.PI / 4 * blades * blades * (1 - 0.16);
            double vi = airflow / area, thrust = 2 * 1.225 * airflow * airflow / area;
            return (Math.Sqrt(4 * area / Math.PI), thrust, thrust * vi / FanEfficiency);
        }

        /// <summary>A fan's frame size (m) from its body: 4010 is 40 mm square, 10 mm deep.</summary>
        internal static double FanFrame(string body)
        {
            string b = (body ?? string.Empty).Trim();
            int n = b.Length >= 4 && int.TryParse(b.Substring(0, b.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mm) ? mm : 40;
            return Math.Max(10, Math.Min(250, n)) / 1000.0;
        }

        private static double Read(Dictionary<string, string> p, string key, double fallback) =>
            p.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        /// <summary>The fans' discs turn at their rotors' speed; what their blades give the air goes to the room.</summary>
        private void DriveFans()
        {
            foreach (var f in _fans)
            {
                double w = f.Device.Speed;
                f.Disc.AngularVelocity = w;
                // what the blades give the air, no more than the fan draws (a rotor coasting down gives what it carried)
                double drawn = _booksKept ? _circuitBooks.TakenIn(f.Device) / Step : f.Device.TakenNow;   // [is-isi] over the circuit's steps
                double air = Math.Min(Math.Abs(f.Disc.TorqueCoefficient * f.Disc.DensityRatio * w * w * w), Math.Max(0, drawn));
                f.Device.AirPower = air;
                f.Device.AirWork = f.Work += air * Step;
                Energy.Book(EnergyAccount.Electrical, EnergyAccount.Room, air * Step, "fan havası");
            }
        }

        /// <summary>A fan's speed (rpm), its airflow at that speed (m³/h, free delivery) and its thrust (N); null when the object is no fan.</summary>
        public (double Rpm, double Airflow, double Thrust)? FanReadout(string objectId)
        {
            var f = _fans.FirstOrDefault(x => string.Equals(x.ObjectId, objectId, StringComparison.OrdinalIgnoreCase));
            if (f == null) return null;
            double area = Math.PI / 4 * f.Disc.Diameter * f.Disc.Diameter, rho = 1.225 * f.Disc.DensityRatio;
            double vi = rho > 0 ? Math.Sqrt(Math.Abs(f.Disc.Thrust) / (2 * rho * area)) : 0;
            return (f.Device.Speed * 60 / (2 * Math.PI), vi * area * 3600, f.Disc.Thrust * f.Disc.GroundGain);
        }
    }
}
