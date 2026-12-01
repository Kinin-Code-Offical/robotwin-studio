using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-olaylar] Every event the physics reports carries a permanent code and its text in English beside the Turkish one:
    /// the codes are unique, snake_case and described, and the English of real runs (a water rocket that flies and one that
    /// bursts, a sugar motor that burns out, a resistor and an LED that burn) has a known code, no Turkish words of the
    /// simulator's own and its numbers in the invariant culture even when the thread's culture writes decimal commas.
    /// </summary>
    public class EventCodesTests
    {
        private readonly ITestOutputHelper _out;

        public EventCodesTests(ITestOutputHelper output) => _out = output;

        private static readonly PartLibrary Lib = PartLibrary.Default;
        private static readonly Regex Turkish = new Regex("[çğıöşüÇĞİÖŞÜ]");
        private static readonly Regex DecimalComma = new Regex(@"\d,\d");

        private static List<string> Codes() => typeof(EventCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();

        [Fact]
        public void EveryCodeIsUniqueSnakeCaseAndDescribed()
        {
            var codes = Codes();
            Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
            foreach (var c in codes)
            {
                Assert.Matches("^[a-z][a-z0-9]*(_[a-z0-9]+)*$", c);
                Assert.True(EventCodes.Descriptions.TryGetValue(c, out var d) && d.Length > 10, c + " has no description");
                Assert.False(Turkish.IsMatch(d!), c + "'s description is not English");
            }

            Assert.Equal(codes.Count, EventCodes.Descriptions.Count);
            Assert.Equal("ground", EventCodes.En("zemin"));
            Assert.Equal("my part", EventCodes.En("my part"));
        }

        [Fact]
        public void EventsOfRealRunsCarryAKnownCodeAndEnglish()
        {
            var culture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            var seen = new List<(string Code, string Message, string English, string[] Names)>();
            try
            {
                foreach (var (w, seconds) in new[]
                         {
                             (WorldExamples.WaterRocket(Lib, 0.6, 4), 1.0),
                             (WorldExamples.WaterRocket(Lib, 0.6, 10), 0.2),
                             (WorldExamples.SugarMotorStand(Lib), 4.0)
                         })
                {
                    var names = w.Objects.Select(o => o.Name).Where(n => !string.IsNullOrEmpty(n)).OrderByDescending(n => n.Length).ToArray();
                    var p = WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
                    for (int i = 0; i < (int)(seconds * 1000); i++)
                    {
                        p.Advance(1e-3, (AnalogSimulator?)null);
                        foreach (var e in p.DrainEvents()) seen.Add((e.Code, e.Message, e.English, names));
                    }
                }

                // 3 W into a quarter-watt resistor, and an LED straight across 12 V
                var c = new AnalogCircuit();
                int vcc = c.Node("vcc");
                c.Add(new VoltageSource("V1", vcc, AnalogCircuit.Ground, 12.0));
                var r = c.Add(new Resistor("R1", vcc, 0, 47) { PowerRating = 0.25 });
                var led = c.Add(new Led("D1", vcc, 0, 2.0));
                var sim = new AnalogSimulator(c);
                sim.Initialize();
                for (int i = 0; i < 2000 && !(r.IsFailed && led.IsFailed); i++) sim.Step(0.01);
                foreach (var e in sim.Events) seen.Add((e.Code, e.Message, e.English, Array.Empty<string>()));
                Assert.Equal(EventCodes.ResistorBurnt, r.FailureCode);
                Assert.StartsWith("burnt out at ", r.FailureReasonEnglish);
                r.Repair();
                Assert.Equal(string.Empty, r.FailureCode);
                Assert.Equal(string.Empty, r.FailureReasonEnglish);
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }

            foreach (var e in seen) _out.WriteLine($"{e.Code}: {e.English}  |  {e.Message}");
            foreach (var e in seen)
            {
                Assert.True(EventCodes.Descriptions.ContainsKey(e.Code), $"unknown code '{e.Code}' for: {e.Message}");
                Assert.False(string.IsNullOrWhiteSpace(e.English), e.Message);
                string bare = e.English;
                foreach (var n in e.Names) bare = bare.Replace(n, "");
                Assert.False(Turkish.IsMatch(bare), "not English: " + e.English);
                Assert.False(DecimalComma.IsMatch(bare), "a decimal comma: " + e.English);
            }

            foreach (var code in new[]
                     {
                         EventCodes.Liftoff, EventCodes.WaterOut, EventCodes.VesselBurst, EventCodes.IgniterFired, EventCodes.GrainIgnited,
                         EventCodes.FlameSpread, EventCodes.FuelOut, EventCodes.ResistorBurnt
                     })
                Assert.Contains(seen, e => e.Code == code);
            Assert.Contains(seen, e => e.Code is EventCodes.DiodeOverheated or EventCodes.DiodeOvercurrent);
        }
    }
}
