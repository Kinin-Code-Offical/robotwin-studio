using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [analysis] [api] What can be read off the world's machines, one list for everything that reads them: a render's
    /// recording (Analysis/Recording/WorldProbe.Machines.cs, channels "machine/&lt;object&gt;/&lt;key&gt;") and the automation
    /// API (<c>machine.list</c>, <c>machine.get</c>, observe <c>machine:&lt;object&gt;</c>). Pneumatic and hydraulic cylinders
    /// (position, speed, chamber pressures, force, air or oil flow, valve), compressors and hydraulic units (pressure, pump and
    /// relief flow, motor, oil temperature), grippers and vacuum cups, conveyors, light curtains (and each beam's reach),
    /// photoelectric sensors, limit switches, PLCs (step, scan time), robot arms (axis angles, controller state), emergency stops, safety relays, pressure vessels, wings,
    /// propellers, fans, pumps, magnets and the tubes that brake them.
    /// Pressures are gauge, in bar.
    /// </summary>
    public static class MachineQuantities
    {
        public sealed class Quantity
        {
            internal Quantity(WorldObject o, string key, string label, string unit, Func<double> read)
            {
                Object = o;
                Key = key;
                Label = label;
                Unit = unit;
                _read = read;
            }

            private readonly Func<double> _read;

            public WorldObject Object { get; }

            /// <summary>Short and stable ("x", "pa", "q3", "b5"): the channel's and the API's name for it.</summary>
            public string Key { get; }

            public string Label { get; }

            public string Unit { get; }

            /// <summary>The value now (0 for what has none, never NaN or infinite).</summary>
            public double Read()
            {
                double v = _read();
                return double.IsFinite(v) ? v : 0;
            }
        }

        /// <summary>Every machine quantity of a running world, object by object in the physics' order.</summary>
        public static List<Quantity> Of(WorldPhysics ph, WorldDocument world)
        {
            var list = new List<Quantity>();
            double air = ph.AirPressure;   // gauges read from the world's air
            void Add(WorldObject o, string key, string label, string unit, Func<double> read) => list.Add(new Quantity(o, key, label, unit, read));
            double B(bool b) => b ? 1 : 0;

            foreach (var c in ph.Cylinders)
            {
                Add(c.Object, "x", "piston konumu", "m", () => c.Position);
                Add(c.Object, "over", "uç taşması", "m", () => c.Overrun);
                Add(c.Object, "v", "piston hızı", "m/s", () => c.Speed);
                Add(c.Object, "pa", "A haznesi basıncı", "bar", () => (c.PressureA - air) / 1e5);
                Add(c.Object, "pb", "B haznesi basıncı", "bar", () => (c.PressureB - air) / 1e5);
                Add(c.Object, "f", "hava kuvveti", "N", () => c.Force);
                Add(c.Object, "supply", "besleme basıncı", "bar", () => (c.SupplyPressure - air) / 1e5);
                Add(c.Object, "air", "harcanan hava", "NL", () => c.AirUsed);
                Add(c.Object, "coil", "valf enerjili", "", () => B(c.Energised));
                if (c.Rotary) Add(c.Object, "angle", "tabla açısı", "°", () => c.TableAngle * 180 / Math.PI);   // [d9-8]
                if (c.SingleActing) Add(c.Object, "spring", "yay kuvveti", "N", () => c.SpringForce);
            }

            foreach (var k in ph.Compressors)
            {
                Add(k.Object, "p", "tank basıncı", "bar", () => (k.Pressure - air) / 1e5);
                Add(k.Object, "run", "motor çalışıyor", "", () => B(k.Running));
                Add(k.Object, "pumped", "basılan hava", "NL", () => k.AirPumped);
                Add(k.Object, "drawn", "çekilen hava", "NL", () => k.AirDrawn);
            }

            foreach (var h in ph.HydraulicCylinders)
            {
                Add(h.Object, "x", "piston konumu", "m", () => h.Position);
                Add(h.Object, "over", "uç taşması", "m", () => h.Overrun);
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
                Add(u.Object, "run", "motor çalışıyor", "", () => B(u.Running));
            }

            foreach (var t in ph.Tools)
            {
                Add(t.Object, "hold", "parça tutuyor", "", () => B(t.Holding));
                Add(t.Object, "finger", "parmak yolu", "m", () => t.FingerTravel.Length > 0 ? t.FingerTravel[0] : 0);
                if (t.FingerTravel.Length > 1) Add(t.Object, "finger2", "ikinci parmak yolu", "m", () => t.FingerTravel[1]);   // [hucre-model]
                Add(t.Object, "cup", "vantuz yolu", "m", () => t.CupTravel);
                Add(t.Object, "cmd", "komut", "", () => B(t.Command));
                if (t.IsVacuum)
                {
                    Add(t.Object, "vac", "vakum", "kPa", () => t.Pressure);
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
                Add(plc.Object, "scans", "tarama sayısı", "", () => plc.Program?.Scans ?? 0);   // [machine-events]
                for (int k = 0; k < 8; k++)
                {
                    int bit = k;
                    Add(plc.Object, "i" + bit, "I" + bit, "", () => B(plc.Program?.Inputs[bit] == true));
                    Add(plc.Object, "q" + bit, "Q" + bit, "", () => B(plc.Program?.Outputs[bit] == true));
                }
            }

            foreach (var arm in ph.Arms)
            {
                for (int i = 0; i < arm.Model.Dof; i++)
                {
                    int axis = i;
                    Add(arm.Object, "q" + (i + 1), $"eksen {i + 1}", arm.Model.Joints[i].IsPrismatic ? "m" : "rad", () => arm.Measured[axis]);
                }

                Add(arm.Object, "state", "kontrolör durumu", "", () => (int)arm.Controller.State);   // [hucre-model] ArmState
            }

            foreach (var m in ph.ModbusDevices) Add(m.Object, "run", "çalışıyor", "", () => 1);
            foreach (var o in world.Objects)
            {
                // [hucre-model] the safety circuit: what an emergency stop's and a relay's lamp shows
                if (o.PartId == Design.CellParts.EstopId && ph.EmergencyStopPressed(o) != null) Add(o, "pressed", "basılı", "", () => B(ph.EmergencyStopPressed(o) == true));
                if (o.PartId == Design.CellParts.SafetyRelayId && ph.SafetyRelayOf(o) is { } relay) Add(o, "state", "röle durumu", "", () => (int)relay.State);
            }

            foreach (string id in ph.GasObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "p", "iç basınç", "bar", () => (ph.GasOf(id)?.GaugePressure ?? 0) / 1e5);
                Add(o, "temp", "gaz sıcaklığı", "°C", () => (ph.GasOf(id)?.TemperatureK ?? 273.15) - 273.15);
                Add(o, "gas", "gaz kütlesi", "g", () => (ph.GasOf(id)?.GasMass ?? 0) * 1000);
                Add(o, "thrust", "itki", "N", () => ph.GasOf(id)?.Thrust ?? 0);
                Add(o, "mdot", "kütle debisi", "g/s", () => (ph.GasOf(id)?.MassFlow ?? 0) * 1000);
                Add(o, "water", "kalan su", "L", () => ph.GasOf(id)?.WaterLitres ?? 0);
            }

            foreach (string id in ph.WingObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "airspeed", "hava hızı", "m/s", () => ph.WingLoads(id)?.Airspeed ?? 0);
                Add(o, "alpha", "hücum açısı", "°", () => (ph.WingLoads(id)?.Alpha ?? 0) * 180 / Math.PI);
                Add(o, "cl", "kaldırma katsayısı", "", () => ph.WingLoads(id)?.LiftCoefficient ?? 0);
                Add(o, "force", "aerodinamik kuvvet", "N", () => ph.WingLoads(id)?.Force.Length ?? 0);
                Add(o, "stall", "perdövites payı", "", () => ph.WingLoads(id)?.StalledFraction ?? 0);
                Add(o, "deflection", "kumanda yüzeyi", "°", () => ph.WingDeflection(id));
            }

            // [makine-okuma] what else the world works out for a part (Sandbox/WorldPhysics.Readouts.cs)
            foreach (string id in ph.PropellerObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "rpm", "devir", "rpm", () => ph.PropReadout(id)?.Rpm ?? 0);
                Add(o, "thrust", "itki", "N", () => ph.PropReadout(id)?.Thrust ?? 0);
                Add(o, "torque", "pervane torku", "N·m", () => ph.PropReadout(id)?.Torque ?? 0);
                Add(o, "power", "mil gücü", "W", () => ph.PropReadout(id)?.Power ?? 0);
            }

            foreach (string id in ph.FanObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "rpm", "devir", "rpm", () => ph.FanReadout(id)?.Rpm ?? 0);
                Add(o, "air", "hava debisi", "m³/h", () => ph.FanReadout(id)?.Airflow ?? 0);
                Add(o, "thrust", "itki", "N", () => ph.FanReadout(id)?.Thrust ?? 0);
            }

            foreach (string id in ph.PumpObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "q", "debi", "L/dk", () => ph.PumpReadout(id)?.Flow ?? 0);
                Add(o, "head", "basma yüksekliği", "m", () => ph.PumpReadout(id)?.Head ?? 0);
                Add(o, "given", "verilen sıvı", "L", () => ph.PumpReadout(id)?.Delivered ?? 0);
            }

            foreach (string id in ph.MagnetObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "pull", "mıknatıs çekimi", "N", () => ph.MagneticPull(id)?.Pull ?? 0);
                Add(o, "gap", "çekilen parçaya aralık", "m", () => ph.MagneticPull(id)?.Gap ?? 0);
            }

            foreach (string id in ph.EddyTubeObjectIds)
            {
                if (world.Find(id) is not { } o) continue;
                Add(o, "brake", "girdap akımı frenlemesi", "N", () => ph.EddyState(id)?.Force ?? 0);
                Add(o, "heat", "girdap akımı ısısı", "W", () => ph.EddyState(id)?.Heat ?? 0);
            }

            return list;
        }
    }
}
