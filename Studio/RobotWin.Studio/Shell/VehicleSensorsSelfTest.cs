using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [arac-algi] --selftest: a vehicle standing in a world with the Moon's gravity at 60 °C. Its accelerometer reads that gravity and that
    /// temperature, the push of a start as one steady figure rather than nothing and a spike, and its barometer the height it stands at.
    /// </summary>
    internal static class VehicleSensorsSelfTest
    {
        public static string Check()
        {
            var library = PartLibrary.Default;
            var car = VehicleTemplates.ObstacleAvoider(library);
            SchematicPart On(string preset, double y)
            {
                var part = car.AddPart(library, preset, new GridPoint(-20, y));
                foreach (var (pin, net) in new[] { ("VCC", "5V"), ("GND", "GND"), ("SDA", "SDA"), ("SCL", "SCL") }) VehicleTemplates.Tie(car, library, part, pin, net);
                return part;
            }

            var imu = On("gy-521", 20);
            var air = On("bmp280", 30);
            var compass = On("gy-271", 40);
            foreach (var part in car.Parts.ToArray())
                if (part.PartId == "arduino-uno")
                {
                    VehicleTemplates.Tie(car, library, part, "A4", "SDA");
                    VehicleTemplates.Tie(car, library, part, "A5", "SCL");
                }

            car.Assembly!.Sensors.RemoveAll(s => s.RefDes == imu.RefDes);
            car.Assembly.Sensors.Add(new SensorMount { RefDes = imu.RefDes, Kind = SensorKind.Imu });
            car.Assembly.Arena = "custom";
            car.Assembly.World = new WorldSpec { Gravity = 1.62, AmbientC = 60 };

            var workspace = new Workspace();
            workspace.Load(car, null);
            var run = workspace.Simulation;
            if (!run.Start()) return "the run did not start: " + run.StatusText;
            try
            {
                run.Pause();
                var wrong = new List<string>();
                if (run.I2cDeviceOf(imu.RefDes) is not Mpu6050 mpu || run.I2cDeviceOf(air.RefDes) is not Bmp280 bmp || run.I2cDeviceOf(compass.RefDes) is not RobotTwin.CoreSim.Sandbox.Sensing.Hmc5883l needle) return "the sensors are not on the board's bus";
                for (int i = 0; i < 300; i++) run.StepOnce();
                double up = 0;
                for (int i = 0; i < 100; i++)
                {
                    run.StepOnce();
                    up += mpu.AccelZ / 100;
                }

                // [arac-mpu] its zero is up to 0.16 g off (4σ), and it warms up by a degree or two of its own
                if (Math.Abs(up - 1.62) > 1.6) wrong.Add($"the accelerometer reads {up:0.00} m/s² upwards");
                if (mpu.TemperatureC is not (> 60 and < 63)) wrong.Add($"its chip is at {mpu.TemperatureC:0.0} °C");

                // the body moves in whole milliseconds: between two of its steps the reading stays
                int moved = 0;
                double time = run.Mechanics!.Time, before = mpu.AccelZ;
                for (int i = 0; i < 100; i++)
                {
                    run.StepOnce(1e-4);
                    if (run.Mechanics.Time == time)
                    {
                        if (mpu.AccelZ != before)
                        {
                            wrong.Add($"with the body where it was, its reading went from {before:0.000} to {mpu.AccelZ:0.000} m/s²");
                            break;
                        }
                    }
                    else moved++;

                    time = run.Mechanics.Time;
                    before = mpu.AccelZ;
                }

                if (moved > 50) wrong.Add("the body moved at every slice");

                // turned about, the car has the same field from the other side
                Vec3 Field() => new Vec3(needle.FieldX, needle.FieldY, needle.FieldZ);
                var one = Field();
                run.Mechanics.Body.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI) * run.Mechanics.Body.Orientation;
                run.StepOnce(1e-4);
                var other = Field();
                if (!(one.Length is > 0.2 and < 0.7)) wrong.Add($"the compass reads a field of {one.Length:0.00} Gauss");
                if ((one + other - 2 * Vec3.UnitZ * one.Z).Length > 0.05 * one.Length) wrong.Add($"turned about, the compass went from {one} to {other}");

                run.Mechanics.Body.Position = new Vec3(0, 0, 500);
                bmp.Start(false);
                bmp.Write(0xF4);
                bmp.Write(0x25);   // one measurement of both: 5.5 ms
                bmp.Stop();
                for (int i = 0; i < 80; i++) run.StepOnce(1e-4);
                bmp.Start(false);
                bmp.Write(0xF7);
                bmp.Start(true);
                int Next() => (bmp.Read(true) << 12) | (bmp.Read(true) << 4) | (bmp.Read(true) >> 4);
                int pressure = Next(), temperature = Next();
                double pa = Bmp280.CompensatePressure(pressure, Bmp280.TFine(temperature)) / 256.0;
                if (Math.Abs(pa - Bmp280.PressureAt(500)) > 40) wrong.Add($"500 m up the barometer reads {pa:0} Pa, not {Bmp280.PressureAt(500):0}");
                if (Math.Abs(Bmp280.CompensateTemperature(temperature) - 6000) > 20) wrong.Add($"the barometer reads {Bmp280.CompensateTemperature(temperature) / 100.0:0.0} °C");
                return string.Join("; ", wrong);
            }
            finally
            {
                run.Stop();
            }
        }
    }
}
