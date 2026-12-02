using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d9-6] An emergency stop, a guard door switch and a dual-channel safety relay. The relay's safety contacts close only
    /// on its reset button's release after both channels closed; either channel opening drops them within 20 ms and they stay
    /// open until the next reset (no restart by itself); a reset button jammed down never starts it; channels apart for longer
    /// than half a second (a welded contact) lock it out until both open.
    /// </summary>
    public class SafetyChainTests
    {
        private sealed class Rig
        {
            public AnalogSimulator Sim = null!;
            public SafetyRelay Relay = null!;
            public Switch Ch1 = null!, Ch2 = null!, Reset = null!;

            public void Run(double s)
            {
                double until = Sim.Time + s;
                while (Sim.Time < until - 1e-9) Sim.Step(System.Math.Min(0.005, until - Sim.Time));
            }

            public void PressReset()
            {
                Reset.Closed = true;
                Run(0.1);
                Reset.Closed = false;
                Run(0.1);
            }
        }

        private static Rig Build()
        {
            var c = new AnalogCircuit();
            int a1 = c.Node("a1"), s11 = c.Node("s11"), s12 = c.Node("s12"), s21 = c.Node("s21"), s22 = c.Node("s22"), s33 = c.Node("s33"), s34 = c.Node("s34");
            int k14 = c.Node("k14");
            c.Add(new VoltageSource("V", a1, 0, 24));
            var ch1 = c.Add(new Switch("E1", s11, s12, closed: true));
            var ch2 = c.Add(new Switch("E2", s21, s22, closed: true));
            var reset = c.Add(new Switch("RST", s33, s34));
            var k13 = c.Add(new Switch("K.13", a1, k14));
            var k23 = c.Add(new Switch("K.23", a1, c.Node("k24")));
            var k31 = c.Add(new Switch("K.31", a1, c.Node("k32"), closed: true));
            c.Add(new Resistor("LOAD", k14, 0, 1000));
            var relay = c.Add(new SafetyRelay("K", a1, 0, s11, s12, s21, s22, s33, s34, k13, k23, k31));
            var sim = new AnalogSimulator(c, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize();
            return new Rig { Sim = sim, Relay = relay, Ch1 = ch1, Ch2 = ch2, Reset = reset };
        }

        [Fact]
        public void ItStartsOnlyOnAResetAndStopsOnEitherChannel()
        {
            var r = Build();
            r.Run(0.2);
            Assert.Equal(SafetyRelayState.Ready, r.Relay.State);   // powered with both channels closed, but not reset
            Assert.False(r.Relay.Contact13.Closed);
            Assert.True(r.Relay.Contact31.Closed);
            r.PressReset();
            Assert.Equal(SafetyRelayState.On, r.Relay.State);
            Assert.True(r.Relay.Contact13.Closed && r.Relay.Contact23.Closed);
            Assert.False(r.Relay.Contact31.Closed);

            // the emergency stop pressed: both channels open, the contacts drop within the release time
            r.Ch1.Closed = r.Ch2.Closed = false;
            r.Run(0.010);
            Assert.True(r.Relay.Contact13.Closed, "not before its 20 ms release time");
            r.Run(0.020);
            Assert.False(r.Relay.Contact13.Closed);
            // released: it does not start again by itself
            r.Ch1.Closed = r.Ch2.Closed = true;
            r.Run(0.5);
            Assert.Equal(SafetyRelayState.Ready, r.Relay.State);
            r.PressReset();
            Assert.Equal(SafetyRelayState.On, r.Relay.State);
        }

        [Fact]
        public void AResetHeldDownNeverStartsIt()
        {
            var r = Build();
            r.Ch1.Closed = r.Ch2.Closed = false;
            r.Run(0.1);
            r.Reset.Closed = true;   // jammed (or bridged) while the stop is pressed
            r.Ch1.Closed = r.Ch2.Closed = true;
            r.Run(0.3);
            r.Reset.Closed = false;
            r.Run(0.3);
            Assert.Equal(SafetyRelayState.Ready, r.Relay.State);   // its release after a jammed press is no reset
            r.PressReset();
            Assert.Equal(SafetyRelayState.On, r.Relay.State);
        }

        [Fact]
        public void ChannelsApartLockItOutUntilBothOpen()
        {
            var r = Build();
            r.Run(0.2);   // powered first: a reset held through the power-up is no reset either
            r.PressReset();
            Assert.Equal(SafetyRelayState.On, r.Relay.State);
            // one channel's contact welded shut: only the other opens on the stop
            r.Ch2.Closed = false;
            r.Run(0.1);
            Assert.False(r.Relay.Contact13.Closed);   // one channel is enough to stop
            r.Run(0.6);
            Assert.Equal(SafetyRelayState.Fault, r.Relay.State);
            r.Ch2.Closed = true;
            r.PressReset();
            Assert.Equal(SafetyRelayState.Fault, r.Relay.State);   // a reset does not clear a lock-out
            r.Ch1.Closed = r.Ch2.Closed = false;
            r.Run(0.1);
            Assert.Equal(SafetyRelayState.Ready, r.Relay.State);
            r.Ch1.Closed = r.Ch2.Closed = true;
            r.Run(0.1);
            r.PressReset();
            Assert.Equal(SafetyRelayState.On, r.Relay.State);
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void AnEmergencyStopInAWorldStopsTheMachineUntilItIsReset()
        {
            // built through the API as a user would: a 24 V supply, the stop, the relay, a reset button and a contactor's coil
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"dc-source\",\"name\":\"PSU\",\"params\":{\"voltage\":\"24\"}},"
                + "{\"op\":\"add_part\",\"part\":\"estop-40\",\"name\":\"Stop\",\"position\":[0.2,0,0]},"
                + "{\"op\":\"add_part\",\"part\":\"safety-relay-24\",\"name\":\"K\",\"position\":[0.4,0,0]},"
                + "{\"op\":\"add_part\",\"part\":\"tact-6mm\",\"name\":\"Reset\",\"position\":[0.6,0,0]},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"name\":\"Coil\",\"params\":{\"resistance\":\"1k\"},\"position\":[0.8,0,0]},"
                + "{\"op\":\"connect\",\"a\":\"PSU:+\",\"b\":\"K:A1\"},{\"op\":\"connect\",\"a\":\"PSU:-\",\"b\":\"K:A2\"},"
                + "{\"op\":\"connect\",\"a\":\"K:S11\",\"b\":\"Stop:11\"},{\"op\":\"connect\",\"a\":\"Stop:12\",\"b\":\"K:S12\"},"
                + "{\"op\":\"connect\",\"a\":\"K:S21\",\"b\":\"Stop:21\"},{\"op\":\"connect\",\"a\":\"Stop:22\",\"b\":\"K:S22\"},"
                + "{\"op\":\"connect\",\"a\":\"K:S33\",\"b\":\"Reset:A\"},{\"op\":\"connect\",\"a\":\"Reset:B\",\"b\":\"K:S34\"},"
                + "{\"op\":\"connect\",\"a\":\"PSU:+\",\"b\":\"K:13\"},{\"op\":\"connect\",\"a\":\"K:14\",\"b\":\"Coil:A\"},{\"op\":\"connect\",\"a\":\"Coil:B\",\"b\":\"PSU:-\"}]}");
            double State() => (double)((JsonArray)Ok(s, "circuit.part", "{\"ref\":\"K\"}")["devices"]!).First(d => (string)d!["type"]! == "SafetyRelay")!["signals"]!["STATE"]!;
            double Coil() => System.Math.Abs((double)((JsonArray)Ok(s, "circuit.part", "{\"ref\":\"Coil\"}")["devices"]!)[0]!["signals"]!["I"]!);
            void Step(double t) => Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":" + (int)System.Math.Round(t / 0.01) + "}");
            void Reset()
            {
                Ok(s, "switch.set", "{\"id\":\"Reset\",\"closed\":true}");
                Step(0.1);
                Ok(s, "switch.set", "{\"id\":\"Reset\",\"closed\":false}");
                Step(0.1);
            }

            Step(0.2);
            Assert.Equal((double)SafetyRelayState.Ready, State());
            Assert.True(Coil() < 1e-3);
            Reset();
            Assert.Equal((double)SafetyRelayState.On, State());
            Assert.InRange(Coil(), 0.020, 0.025);   // 24 V over 1 kΩ and the cables
            Ok(s, "switch.set", "{\"id\":\"Stop\",\"closed\":false}");   // pressed: it latches
            Step(0.05);
            Assert.True(Coil() < 1e-3);
            Assert.False((bool)Ok(s, "switch.get", "{\"id\":\"Stop\"}")["closed"]!);
            Ok(s, "switch.set", "{\"id\":\"Stop\",\"closed\":true}");   // twisted to release
            Step(0.3);
            Assert.True(Coil() < 1e-3, "no restart without a reset");
            Reset();
            Assert.InRange(Coil(), 0.020, 0.025);
        }

        [Fact]
        public void AGuardDoorSwitchClosesWhileItsTongueIsIn()
        {
            foreach (bool shut in new[] { true, false })
            {
                using var s = new ApiSession();
                Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
                // the switch's head faces +X; the door's tongue (a plate) 4 mm in front of it when shut, 60 mm away when open
                double x = shut ? 0.015 + 0.004 : 0.015 + 0.06;
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"door-switch-tongue\",\"name\":\"SQ\",\"fixed\":true},"
                    + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.004,0.03,0.08],\"name\":\"Tongue\",\"fixed\":true,\"position\":[" + (x + 0.002).ToString(System.Globalization.CultureInfo.InvariantCulture) + ",0,0.045]},"
                    + "{\"op\":\"add_part\",\"part\":\"dc-source\",\"name\":\"PSU\",\"params\":{\"voltage\":\"24\"},\"position\":[0.3,0,0]},"
                    + "{\"op\":\"add_part\",\"part\":\"resistor\",\"name\":\"R\",\"params\":{\"resistance\":\"1k\"},\"position\":[0.5,0,0]},"
                    + "{\"op\":\"connect\",\"a\":\"PSU:+\",\"b\":\"SQ:11\"},{\"op\":\"connect\",\"a\":\"SQ:12\",\"b\":\"SQ:21\"},{\"op\":\"connect\",\"a\":\"SQ:22\",\"b\":\"R:A\"},{\"op\":\"connect\",\"a\":\"R:B\",\"b\":\"PSU:-\"}]}");
                Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":20}");
                double i = System.Math.Abs((double)((JsonArray)Ok(s, "circuit.part", "{\"ref\":\"R\"}")["devices"]!)[0]!["signals"]!["I"]!);
                if (shut) Assert.InRange(i, 0.020, 0.025);   // both channels in series, closed
                else Assert.True(i < 1e-4, "open door: both channels open, " + i);
            }
        }
    }
}
