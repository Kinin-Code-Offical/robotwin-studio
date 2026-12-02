using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-aktuator] A thermoelectric module in the world's heat network: its two faces are nodes of their own (the hot
    /// face its +Z side), each joined to the part on its side. On 12 V a TEC1-12706 glued between two aluminium blocks cools
    /// the one under it below the room and heats the one over it, by the heat it pumps (Q_c out of the cold face, Q_h = Q_c
    /// + V·I into the hot one); swapped round, the other block cools. Its faces' temperatures go back into it, so its pumping
    /// falls as the difference across it grows.
    /// </summary>
    public class PeltierHeatTests
    {
        private readonly ITestOutputHelper _out;

        public PeltierHeatTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private static (double Below, double Above, double Qc, double Dt) Run(bool upsideDown)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var tec = w.AddComponent(Lib, "tec1-12706", new WorldPose { Z = 0.1, Roll = upsideDown ? 180 : 0 });
            tec.IsStatic = true;
            var below = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.085 }, "ALÜMİNYUM");
            var above = w.AddBody("box", 0.04, 0.04, 0.01, new WorldPose { Z = 0.115 }, "ALÜMİNYUM");
            foreach (var b in new[] { below, above })
            {
                b.IsStatic = true;
                b.MassKg = 2700 * 0.04 * 0.04 * 0.01;
                w.Joints.Add(new WorldJoint { Id = "j" + b.Id, Kind = WorldJointKind.Fixed, ObjectA = tec.Id, ObjectB = b.Id, Fastening = "epoksi" });
            }

            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = tec.Id, Pin = "+" }, 16);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = tec.Id, Pin = "-" }, 16);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(tec.Id)!).OfType<Peltier>().Single();
            for (int i = 0; i < 30000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            return (p.TemperatureOf(below.Id), p.TemperatureOf(above.Id), device.ColdHeat, device.HotC - device.ColdC);
        }

        [Fact]
        public void APeltierCoolsThePartUnderItsColdFaceAndHeatsTheOneOverItsHotFace()
        {
            var up = Run(false);
            var down = Run(true);
            _out.WriteLine($"30 s on 12 V, the room at 25 °C: the block under it {up.Below:F1} °C, over it {up.Above:F1} °C (Q_c {up.Qc:F1} W, ΔT across it {up.Dt:F1} K); " +
                           $"turned over: under {down.Below:F1} °C, over {down.Above:F1} °C");
            Assert.True(up.Below < 20, "its cold face cools the block under it below the room");
            Assert.True(up.Above > 35, "its hot face heats the block over it");
            Assert.True(up.Dt > 10, "the difference across it grows");
            Assert.True(up.Qc < 45, "and its pumping falls below its Qmax as it does");
            Assert.True(down.Above < 20 && down.Below > 35, "turned over, the other block cools");
        }
    }
}
