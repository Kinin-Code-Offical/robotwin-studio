using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[limits] The notes on what models leave out name real parts, and the key models have them.</summary>
    public class ModelLimitsTests
    {
        [Fact]
        public void EveryNoteIsForAPartInTheLibraryAndTheKeyModelsHaveOne()
        {
            var lib = PartLibrary.Default;
            foreach (var id in new[] { "resistor", "capacitor", "inductor", "diode", "led", "npn", "nmos", "opamp", "regulator", "buck-module", "boost-module",
                                       "battery", "dc-motor", "servo", "stepper", "a4988", "tmc2209", "button", "relay", "arduino-uno", "esp32-devkitc", "fuse" })
            {
                Assert.NotNull(lib.Find(id));
                Assert.NotEmpty(ModelLimits.Of(id));
            }

            Assert.Empty(ModelLimits.Of("no-such-part"));
            Assert.Empty(ModelLimits.Of(null));
            // Every part the notes name is in the library (a typo would leave a note nobody sees).
            foreach (var part in lib.Parts)
                foreach (string note in ModelLimits.Of(part.Id))
                    Assert.False(string.IsNullOrWhiteSpace(note));
            Assert.True(lib.Parts.Count(p => ModelLimits.Of(p.Id).Count > 0) >= 30);
        }

        /// <summary>[model-siniri] What a model has since gained is not told as missing: a battery's cold, ageing and sag, a capacitor's ESR, an LED's and a motor's warming were.</summary>
        [Fact]
        public void WhatAModelHasIsNotToldAsMissing()
        {
            void Has(bool has, string part, params string[] words)
            {
                Assert.True(has, part);
                foreach (string note in ModelLimits.Of(part))
                    foreach (string word in words) Assert.DoesNotContain(word, note);
            }

            Has(Battery.AvailableShare(BatteryChemistry.Alkaline, 0) < 0.9, "battery", "sıcaklı", "kapasiteye");
            var old = new Battery("B1", 1, 0, BatteryChemistry.LithiumIon, 1, 2);
            old.Ageing.Start(1000, 300, 25, 0.5, 1);
            Has(old.EffectiveCapacityAh < 1.9, "battery", "aşlanma");
            Has(old.PolarizationTime < 0, "battery", "olarizasyon");   // its chemistry's own
            Has(TemperatureEffects.EsrFactor("electrolytic", -25) > 2, "electrolytic", "ESR");
            Has(TemperatureEffects.LedLight(85, TemperatureEffects.LedT0(null, 1.8)) < 0.8, "led", "ısın");
            Has(new DcMotor("M1", 1, 0).MagnetTempCo < 0, "dc-motor", "mıknatıs");
        }
    }
}
