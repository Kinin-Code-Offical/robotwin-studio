using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [pil-sarji] What is pushed into a cell that is full or cannot be recharged is heat ("the bulk of the electrical energy
    /// input to the battery is converted to heat", Energizer's nickel-metal hydride handbook). It was in no book, and the cell
    /// stayed as cold as its resistance alone would leave it.
    /// </summary>
    public class CellChargeTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;

        /// <summary>A cell behind a resistance on a supply; what its books say it gave and lost, and what its terminals took (J).</summary>
        private static (Battery Cell, AnalogSimulator Sim, CircuitBooks Books) Fed(BatteryChemistry chemistry, double soc, Waveform supply, double ohm, double capacityAh = 2.0, double roomC = 25, int cells = 1)
        {
            var c = new AnalogCircuit();
            int p = c.Node("p"), s = c.Node("s");
            c.Add(new VoltageSource("V1", s, 0, supply));
            c.Add(new Resistor("R1", s, p, ohm));
            var cell = c.Add(new Battery("B1", p, 0, chemistry, cells, capacityAh) { InitialStateOfCharge = soc });
            var sim = new AnalogSimulator(c, new AnalogOptions { AmbientTempC = roomC, MaxStep = 1e-3 });
            var books = new CircuitBooks();
            sim.Initialize();
            books.Follow(sim);
            return (cell, sim, books);
        }

        /// <summary>The chemical energy it holds, with the capacity it began with: what its age takes meanwhile is its own row in a world's ledger.</summary>
        private static double Held(Battery cell, double health) => cell.EnergyLeft * health / cell.Ageing.Health;

        /// <summary>Charged with its capacity's current in an hour: a cell that has room stores its share, and one that has none turns all of it into heat.</summary>
        [Theory]
        [InlineData(BatteryChemistry.Alkaline, 0.5, false)]
        [InlineData(BatteryChemistry.ZincCarbon, 1.0, false)]
        [InlineData(BatteryChemistry.LithiumCoin, 0.9, false)]
        [InlineData(BatteryChemistry.NiMH, 1.0, false)]
        [InlineData(BatteryChemistry.LithiumIon, 1.0, false)]
        [InlineData(BatteryChemistry.LeadAcid, 1.0, false)]
        [InlineData(BatteryChemistry.NiMH, 0.5, true)]
        [InlineData(BatteryChemistry.LithiumIon, 0.5, true)]
        public void WhatACellCannotStoreIsHeat(BatteryChemistry chemistry, double soc, bool stores)
        {
            var (cell, sim, books) = Fed(chemistry, soc, new DcWaveform(12), 5);
            double before = cell.EnergyLeft, health = cell.Ageing.Health, taken = 0;
            for (int i = 0; i < 200; i++)
            {
                double was = -cell.Voltage * cell.Current;
                sim.Step(0.05);
                taken += 0.5 * ((i == 0 ? -cell.Voltage * cell.Current : was) - cell.Voltage * cell.Current) * 0.05;
            }

            var row = books.All().Single(b => ReferenceEquals(b.Device, cell));
            double stored = Held(cell, health) - before;
            Assert.InRange(taken, 10, 400);
            Assert.InRange(-row.Given - stored, -1e-3, 1e-3);   // its books and the charge it holds agree
            Assert.InRange((stored + row.Heat + row.Held) / taken, 0.995, 1.005);
            Assert.InRange(stored / taken, stores ? 0.5 : -1e-9, stores ? 0.99 : 1e-9);
            // its own heat capacity and its loss to the room take that heat
            double warm = cell.Thermal.TemperatureC - 25, most = row.Heat / cell.Thermal.ThermalCapacitance;
            Assert.InRange(warm / most, 0.9, 1.0);
        }

        /// <summary>Emptied and filled a thousand times a second across its full mark, and in the cold where part of its charge is held back: its books and its charge still agree.</summary>
        [Theory]
        [InlineData(BatteryChemistry.LithiumIon, 1.0, 25)]
        [InlineData(BatteryChemistry.NiMH, 0.99999, 25)]
        [InlineData(BatteryChemistry.LithiumIon, 0.6, -10)]
        [InlineData(BatteryChemistry.Alkaline, 0.9, -10)]
        [InlineData(BatteryChemistry.LeadAcid, 0.3, 0)]
        public void ItsBooksFollowItsCharge(BatteryChemistry chemistry, double soc, double roomC)
        {
            var (cell, sim, books) = Fed(chemistry, soc, new PulseWaveform(0, 12, 1e-3, 0.4e-3, 0, 1e-6, 1e-6), 0.5, roomC: roomC);
            double before = cell.EnergyLeft, health = cell.Ageing.Health;
            sim.Step(0.5);
            var rows = books.All().ToList();
            var row = rows.Single(b => ReferenceEquals(b.Device, cell));
            double fed = rows.Where(b => b.Given > 0).Sum(b => b.Given);
            Assert.InRange(fed, 1, 200);
            Assert.InRange(Math.Abs(Held(cell, health) - before + row.Given), 0, 1e-4 * fed);
            Assert.InRange(row.Heat, 0, fed);
            Assert.InRange(Math.Abs(rows.Sum(b => b.Given) - rows.Sum(b => b.Heat + b.Held)), 0, 0.005 * fed);
        }

        /// <summary>A world's chemical account closes while a supply is switched onto its cells, and as one of them burns.</summary>
        [Theory]
        [InlineData("bat-aa", 12, 0.4, false)]
        [InlineData("bat-18650", 12, 0.4, false)]
        [InlineData("bat-4nimh", 12, 0.4, false)]
        [InlineData("bat-18650", 24, 1.0, true)]
        public void AWorldsChemicalAccountCloses(string preset, double volts, double duty, bool burns)
        {
            var w = new WorldDocument();
            var o = w.AddComponent(Lib, preset, new WorldPose { Z = 0.3 });
            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.3, Z = 0.3 });
            o.IsStatic = psu.IsStatic = true;
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = o.Id, Pin = "+" }, 16);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "-" }, new CableEnd { ObjectId = o.Id, Pin = "-" }, 16);
            using var r = new WorldRunner(w, new RunnerOptions { Clock = 0, Firmware = false });
            foreach (var v in r.Compiled!.DevicesOf(r.Circuit!.ComponentRef(psu.Id)!).OfType<VoltageSource>())
                v.Waveform = duty < 1 ? new PulseWaveform(0, volts, 1e-3, duty * 1e-3, 0, 1e-6, 1e-6) : new DcWaveform(volts);
            r.RestartEnergy();
            r.Physics!.Energy.Reset();
            r.Physics.EnergyBalance();
            for (int i = 0; i < 20; i++) r.Step(0.1);
            var cell = r.Compiled.DevicesOf(r.Circuit.ComponentRef(o.Id)!).OfType<Battery>().Single();
            double given = r.CircuitEnergy().Where(e => e.Given > 0).Sum(e => e.Given);
            Assert.Equal(burns, cell.IsFailed);
            foreach (var row in r.Physics.EnergyBalance().Where(e => e.Account is EnergyAccount.Chemical or EnergyAccount.Electrical))
                Assert.True(Math.Abs(row.Unaccounted) < 1e-4 * given, $"{row.Account}: {row.Unaccounted} J of {given} J");
        }

        private static List<Diagnosis> Found(string cell, string soc, double volts, string ohm, double seconds, out Battery battery, string chemistry = "")
        {
            var sch = SpiceExportTests.Circuit("pil", (cell, "soc=" + soc + chemistry, "P GND"), ("dc-source", FormattableString.Invariant($"voltage={volts}"), "S GND"), ("resistor", "power=1e6;resistance=" + ohm, "S P"));
            var compiled = CircuitCompiler.Compile(sch, Lib);
            var sim = new AnalogSimulator(compiled.Circuit, new AnalogOptions { MaxStep = 1e-2 });
            sim.Initialize();
            var stress = new StressTracker();
            while (sim.Time < seconds)
            {
                sim.Step(0.05);
                stress.Sample(compiled.Circuit, sim.Time);
            }

            battery = compiled.Circuit.Devices.OfType<Battery>().Single();
            return DiagnosticsTests.InEnglishToo(CircuitDiagnostics.Analyze(sch, Lib, compiled, sim, stress));
        }

        /// <summary>A cell charged in vain is told: a primary one always, a full one beyond what it bears; a leak or a trickle is not.</summary>
        [Theory]
        [InlineData("bat-aa", "0.5", 5, "10", "BATTERY_CHARGED")]
        [InlineData("bat-cr2032", "0.9", 5, "200", "BATTERY_CHARGED")]      // the clock module that charges its coin cell
        [InlineData("bat-aa", "0.5", 5, "100k", null)]                       // a diode's leak
        [InlineData("bat-4nimh", "1", 12, "10", "BATTERY_OVERCHARGED")]
        [InlineData("bat-4nimh", "1", 12, "120", null)]                      // a trickle
        [InlineData("bat-4nimh", "0.5", 12, "10", null)]                     // it stores it
        [InlineData("bat-18650", "1", 5, "1", "BATTERY_OVERCHARGED")]
        [InlineData("bat-18650", "0.5", 5, "1", null)]
        [InlineData("bat-aa", "0.5", 1, "10", null)]                         // it gives
        public void ChargeACellCannotStoreIsTold(string cell, string soc, double volts, string ohm, string? code)
        {
            var found = Found(cell, soc, volts, ohm, 2, out var battery);
            Assert.Equal(code != null ? new[] { code } : Array.Empty<string>(), found.Select(d => d.Code).Where(c => c.StartsWith("BATTERY_", StringComparison.Ordinal)));
            if (code == null) return;
            var said = found.Single(d => d.Code == code).InEnglish();
            Assert.Contains(code == "BATTERY_CHARGED" ? "cannot be recharged" : "full battery is still being charged", said.Title);
            Assert.Equal(battery.IsLithium && battery.Rechargeable, said.Detail.Contains("thermal runaway"));
        }

        /// <summary>A pack's charging current has a limit of its own, and its discharge current is not what flows into it.</summary>
        [Theory]
        [InlineData("bat-18650", 12, "1", true)]
        [InlineData("bat-18650", 5, "2", false)]
        [InlineData("bat-12v-sla", 24, "2", true)]
        public void AChargingCurrentAboveItsLimitIsTold(string cell, double volts, string ohm, bool told)
        {
            var found = Found(cell, "0.5", volts, ohm, 2, out var battery);
            Assert.True(battery.Current < 0);
            var over = found.Where(d => d.Code == "OVER_RATING").Select(d => d.InEnglish().Title).ToList();
            Assert.Equal(told, over.Any(t => t.Contains("charging current above its rating", StringComparison.OrdinalIgnoreCase)));
            Assert.DoesNotContain(over, t => t.Contains("discharge", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A cell that was charged until it leaked or burnt is told so, not that its load drew too much.</summary>
        [Theory]
        [InlineData("bat-aa", 12, "0.1", "cannot be recharged")]
        [InlineData("bat-18650", 24, "0.1", "still pushed into it when it was full")]
        public void ACellChargedToDeathIsExplained(string cell, double volts, string ohm, string why)
        {
            var said = Found(cell, "1", volts, ohm, 60, out var battery).Single(d => d.Code == "FAILED").InEnglish();
            Assert.True(battery.IsFailed);
            Assert.Contains(why, said.Detail);
            Assert.Contains(battery.Rechargeable ? "ends the current when the battery is full" : "with a diode or a switch", said.Suggestion);
        }
    }
}
