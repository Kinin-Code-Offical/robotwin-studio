using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [analysis] The world's machines and fluid power as channels ("Makineler/&lt;name&gt;"): pneumatic and hydraulic
    /// cylinders (position, speed, chamber pressures, force, air or oil flow, valve), compressors and hydraulic units (tank
    /// or line pressure, pump and relief flow, motor, oil temperature), grippers and vacuum cups, conveyors, light curtains,
    /// photoelectric sensors, limit switches, PLCs (step, scan time), robot arms (axis angles), pressure vessels (pressure,
    /// temperature, thrust, mass flow) and wings (airspeed, angle of attack, lift coefficient, force, stall). Everything
    /// the live panels show is recorded, plotted and exported with the rest of the run.
    /// </summary>
    public sealed partial class WorldProbe
    {
        private readonly List<(Channel Ch, Func<double> Read)> _machines = new List<(Channel, Func<double>)>();

        private void DiscoverMachines()
        {
            var ph = _runner.Physics;
            if (ph == null) return;
            const double Atm = 101325;
            string N(WorldObject o) => string.IsNullOrWhiteSpace(o.Name) ? o.Id : o.Name;
            void Add(WorldObject o, string key, string label, string unit, Func<double> read)
            {
                string name = N(o);
                _machines.Add((_store.Get("machine/" + o.Id + "/" + key, name + " · " + label, unit, "Makineler/" + name), read));
            }

            double B(bool b) => b ? 1 : 0;
            foreach (var c in ph.Cylinders)
            {
                Add(c.Object, "x", "piston konumu", "m", () => c.Position);
                Add(c.Object, "v", "piston hızı", "m/s", () => c.Speed);
                Add(c.Object, "pa", "A haznesi basıncı", "bar", () => (c.PressureA - Atm) / 1e5);
                Add(c.Object, "pb", "B haznesi basıncı", "bar", () => (c.PressureB - Atm) / 1e5);
                Add(c.Object, "f", "hava kuvveti", "N", () => c.Force);
                Add(c.Object, "supply", "besleme basıncı", "bar", () => (c.SupplyPressure - Atm) / 1e5);
                Add(c.Object, "air", "harcanan hava", "NL", () => c.AirUsed);
                Add(c.Object, "coil", "valf enerjili", "", () => B(c.Energised));
            }

            foreach (var k in ph.Compressors)
            {
                Add(k.Object, "p", "tank basıncı", "bar", () => (k.Pressure - Atm) / 1e5);
                Add(k.Object, "run", "motor çalışıyor", "", () => B(k.Running));
                Add(k.Object, "pumped", "basılan hava", "NL", () => k.AirPumped);
                Add(k.Object, "drawn", "çekilen hava", "NL", () => k.AirDrawn);
            }

            foreach (var h in ph.HydraulicCylinders)
            {
                Add(h.Object, "x", "piston konumu", "m", () => h.Position);
                Add(h.Object, "v", "piston hızı", "m/s", () => h.Speed);
                Add(h.Object, "pa", "A haznesi basıncı", "bar", () => h.PressureA / 1e5);
                Add(h.Object, "pb", "B haznesi basıncı", "bar", () => h.PressureB / 1e5);
                Add(h.Object, "f", "yağ kuvveti", "N", () => h.Force);
                Add(h.Object, "q", "debi", "L/dk", () => h.Flow * 60000);
                Add(h.Object, "spool", "valf (+1 ileri, −1 geri)", "", () => h.Spool);
            }

            foreach (var u in ph.HydraulicUnits)
            {
                Add(u.Object, "p", "hat basıncı", "bar", () => u.Pressure / 1e5);
                Add(u.Object, "qp", "pompa debisi", "L/dk", () => u.PumpFlow * 60000);
                Add(u.Object, "qr", "emniyetten dönen debi", "L/dk", () => u.ReliefFlow * 60000);
                Add(u.Object, "power", "motor gücü", "W", () => u.MotorWatts);
                Add(u.Object, "oil", "yağ sıcaklığı", "°C", () => u.OilTemperature);
            }

            foreach (var t in ph.Tools)
            {
                Add(t.Object, "hold", "parça tutuyor", "", () => B(t.Holding));
                Add(t.Object, "finger", "parmak yolu", "m", () => t.FingerTravel.Length > 0 ? t.FingerTravel[0] : 0);
                Add(t.Object, "cup", "vantuz yolu", "m", () => t.CupTravel);
                Add(t.Object, "cmd", "komut", "", () => B(t.Command));
                if (t.IsVacuum)
                {
                    Add(t.Object, "vac", "vakum", "kPa", () => t.Pressure / 1e3);
                    Add(t.Object, "fhold", "tutma kuvveti", "N", () => t.HoldForce);
                }
            }

            foreach (var cv in ph.Conveyors)
            {
                Add(cv.Object, "run", "çalışıyor", "", () => B(cv.Running));
                Add(cv.Object, "sensor", "sensör", "", () => B(cv.SensorOn));
                Add(cv.Object, "travel", "bant yolu", "m", () => cv.Travel);
            }

            foreach (var cu in ph.Curtains)
            {
                Add(cu.Object, "blocked", "ışın kesildi", "", () => B(cu.Blocked));
                // each beam: how far along it the light gets (1 through, less where a hand or a part cuts it)
                int beams = WorldPhysics.CurtainBeams(cu.Object).Count;
                for (int k = 0; k < beams; k++)
                {
                    int beam = k;
                    Add(cu.Object, "b" + (k + 1), $"ışın {k + 1}", "", () => cu.Reach(beam));
                }
            }

            foreach (var p in ph.PhotoSensors)
            {
                Add(p.Object, "out", "çıkış", "", () => B(p.Output));
                Add(p.Object, "seen", "cisim görüyor", "", () => B(p.Present));
                Add(p.Object, "dist", "cisme uzaklık", "m", () => double.IsNaN(p.Distance) ? 0 : p.Distance);
            }

            foreach (var l in ph.LimitSwitches)
            {
                Add(l.Object, "pressed", "basılı", "", () => B(l.Pressed));
                Add(l.Object, "travel", "makara yolu", "m", () => l.Travel);
            }

            foreach (var plc in ph.Plcs)
            {
                Add(plc.Object, "run", "RUN", "", () => B(plc.Running));
                Add(plc.Object, "step", "adım", "", () => double.IsNaN(plc.CurrentStep) ? 0 : plc.CurrentStep);
                Add(plc.Object, "scan", "çevrim işleme süresi", "µs", () => plc.ScanMicros);
            }

            foreach (var arm in ph.Arms)
                for (int i = 0; i < arm.Model.Dof; i++)
                {
                    int axis = i;
                    Add(arm.Object, "q" + (i + 1), $"eksen {i + 1}", "rad", () => arm.Measured[axis]);
                }

            foreach (string id in ph.GasObjectIds)
            {
                if (_runner.World.Find(id) is not { } o) continue;
                Add(o, "p", "iç basınç", "bar", () => (ph.GasOf(id)?.GaugePressure ?? 0) / 1e5);
                Add(o, "temp", "gaz sıcaklığı", "°C", () => (ph.GasOf(id)?.TemperatureK ?? 273.15) - 273.15);
                Add(o, "gas", "gaz kütlesi", "g", () => (ph.GasOf(id)?.GasMass ?? 0) * 1000);
                Add(o, "thrust", "itki", "N", () => ph.GasOf(id)?.Thrust ?? 0);
                Add(o, "mdot", "kütle debisi", "g/s", () => (ph.GasOf(id)?.MassFlow ?? 0) * 1000);
                Add(o, "water", "kalan su", "L", () => ph.GasOf(id)?.WaterLitres ?? 0);
            }

            foreach (string id in ph.WingObjectIds)
            {
                if (_runner.World.Find(id) is not { } o) continue;
                Add(o, "airspeed", "hava hızı", "m/s", () => ph.WingLoads(id)?.Airspeed ?? 0);
                Add(o, "alpha", "hücum açısı", "°", () => (ph.WingLoads(id)?.Alpha ?? 0) * 180 / Math.PI);
                Add(o, "cl", "kaldırma katsayısı", "", () => ph.WingLoads(id)?.LiftCoefficient ?? 0);
                Add(o, "force", "aerodinamik kuvvet", "N", () => ph.WingLoads(id)?.Force.Length ?? 0);
                Add(o, "stall", "perdövites payı", "", () => ph.WingLoads(id)?.StalledFraction ?? 0);
                Add(o, "deflection", "kumanda yüzeyi", "°", () => ph.WingDeflection(id));
            }
        }

        private readonly HashSet<string> _spawnSeen = new HashSet<string>(System.StringComparer.Ordinal);

        private void SampleMachines()
        {
            foreach (var (ch, read) in _machines)
            {
                double v = read();
                _store.Set(ch, double.IsFinite(v) ? v : 0);
            }

            // parts a feeder brings in during the run (cartons on a conveyor): their pose and size from when they appear, NaN
            // after they are taken away, so the render shows them as they came and went
            var ph = _runner.Physics;
            if (ph == null) return;
            foreach (var s in ph.SpawnedParts)
            {
                string id = s.Id, g = "Sahne/Gelen parçalar";
                var sp = s;
                if (_spawnSeen.Add(id))
                {
                    foreach (var (key, unit, read) in new (string, string, System.Func<double>)[]
                             {
                                 ("px", "m", () => sp.Body.Position.X), ("py", "m", () => sp.Body.Position.Y), ("pz", "m", () => sp.Body.Position.Z),
                                 ("qw", "", () => sp.Body.Orientation.W), ("qx", "", () => sp.Body.Orientation.X), ("qy", "", () => sp.Body.Orientation.Y),
                                 ("qz", "", () => sp.Body.Orientation.Z), ("sx", "m", () => sp.Size.X), ("sy", "m", () => sp.Size.Y), ("sz", "m", () => sp.Size.Z)
                             })
                        _spawnChannels.Add((sp, _store.Get("spawn/" + id + "/" + key, id + " · " + key, unit, g), read));
                }
            }

            var alive = new HashSet<SpawnedPart>(ph.SpawnedParts);
            foreach (var (part, ch, read) in _spawnChannels)
                if (alive.Contains(part)) _store.Set(ch, read());
        }

        private readonly List<(SpawnedPart Part, Channel Ch, System.Func<double> Read)> _spawnChannels = new List<(SpawnedPart, Channel, System.Func<double>)>();
    }
}
