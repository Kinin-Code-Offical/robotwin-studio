using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[faz-degisim-izleme] One way a species changes phase: the mass that went (kg) and the latent heat it took or gave (J, positive).</summary>
    public sealed class PhaseFlow
    {
        public double Kg { get; internal set; }

        public double Heat { get; internal set; }

        internal void Add(double kg, double heat)
        {
            if (!(kg > 0)) return;
            Kg += kg;
            Heat += Math.Max(0, heat);
        }
    }

    /// <summary>
    /// [faz-degisim-izleme] A species' phase changes since the world started, each with its mass and latent heat. Taking heat:
    /// boiled and evaporated off the liquid, mist evaporating again in the air, condensate drying off parts, frost subliming,
    /// ice melting. Giving it: mist condensing in the air, vapour condensing on parts, the room's moisture as dew or frost,
    /// condensate freezing.
    /// </summary>
    public sealed class PhaseBook
    {
        public PhaseBook(string species) => Species = species;

        public string Species { get; }

        public PhaseFlow Boiled { get; } = new PhaseFlow();
        public PhaseFlow Evaporated { get; } = new PhaseFlow();
        public PhaseFlow MistFormed { get; } = new PhaseFlow();
        public PhaseFlow MistEvaporated { get; } = new PhaseFlow();
        public PhaseFlow CondensedOnParts { get; } = new PhaseFlow();
        public PhaseFlow Dew { get; } = new PhaseFlow();
        public PhaseFlow Frost { get; } = new PhaseFlow();
        public PhaseFlow Dried { get; } = new PhaseFlow();
        public PhaseFlow Sublimated { get; } = new PhaseFlow();
        public PhaseFlow Frozen { get; } = new PhaseFlow();
        public PhaseFlow Melted { get; } = new PhaseFlow();

        /// <summary>The latent heat taken from parts, liquids and air (J): vaporisation, sublimation, melting.</summary>
        public double HeatTaken => Boiled.Heat + Evaporated.Heat + MistEvaporated.Heat + Dried.Heat + Sublimated.Heat + Melted.Heat;

        /// <summary>The latent heat given back (J): condensation, deposition, freezing.</summary>
        public double HeatGiven => MistFormed.Heat + CondensedOnParts.Heat + Dew.Heat + Frost.Heat + Frozen.Heat;

        /// <summary>The vapour that came into the air (kg): boiled, evaporated, mist and condensate evaporated, frost sublimed.</summary>
        public double VapourIn => Boiled.Kg + Evaporated.Kg + MistEvaporated.Kg + Dried.Kg + Sublimated.Kg;

        /// <summary>The vapour that left the air (kg): into mist, onto parts, as dew or frost.</summary>
        public double VapourOut => MistFormed.Kg + CondensedOnParts.Kg + Dew.Kg + Frost.Kg;
    }

    /// <summary>
    /// [faz-degisim-izleme] A closed vessel's gas now: its pressure (Pa) and its two parts, the air shut in (p₀·(T/T₀)·(V₀/V))
    /// and the vapour gathered (ρ_v·R·T/M); the vapour's saturation pressure at the liquid's temperature and how far the
    /// headspace is to it; its temperature (°C, the liquid's), its volume (m³) and where the liquid boils at its pressure (°C).
    /// </summary>
    public readonly struct VesselReading
    {
        public VesselReading(double pressure, double air, double vapour, double saturation, double temperatureC, double volume, double boilingPoint, bool vented)
        {
            Pressure = pressure;
            Air = air;
            Vapour = vapour;
            Saturation = saturation;
            TemperatureC = temperatureC;
            Volume = volume;
            BoilingPoint = boilingPoint;
            Vented = vented;
        }

        public double Pressure { get; }
        public double Air { get; }
        public double Vapour { get; }
        public double Saturation { get; }
        public double TemperatureC { get; }
        public double Volume { get; }
        public double BoilingPoint { get; }
        public bool Vented { get; }

        /// <summary>The vapour's partial pressure over its saturation pressure (1: the headspace holds all it can).</summary>
        public double RelativeSaturation => Saturation > 0 ? Vapour / Saturation : 0;
    }

    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<string, PhaseBook> _phases = new Dictionary<string, PhaseBook>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[faz-degisim-izleme] Each species' phase changes since the world started (empty until something changed phase).</summary>
        public IReadOnlyDictionary<string, PhaseBook> PhaseBooks => _phases;

        private PhaseBook Phase(string species)
        {
            if (!_phases.TryGetValue(species, out var b)) _phases[species] = b = new PhaseBook(species);
            return b;
        }

        /// <summary>[faz-degisim-izleme] The species a liquid's vapour is (its own name for one without a vapour species).</summary>
        private static string SpeciesOf(LiquidItem l) => l.Body.Kind.Vapour ?? l.Body.Kind.Id;

        /// <summary>
        /// [faz-degisim-izleme] A liquid's closed vessel now (see <see cref="VesselReading"/>); null when the liquid is not
        /// under a cover (it evaporates into the room) or no liquid has that object's id.
        /// </summary>
        public VesselReading? VesselState(string liquidObjectId)
        {
            foreach (var l in _liquids)
            {
                if (!string.Equals(l.Object.Id, liquidObjectId, StringComparison.Ordinal)) continue;
                if (HeadspaceOf(l) is not { } hs) return null;
                var kind = l.Body.Kind;
                return new VesselReading(hs.Pressure, hs.AirPressure, hs.VapourPressure, kind.VapourPressure(l.T), l.T, hs.Volume, l.BoilingPoint, hs.Vented);
            }

            return null;
        }
    }
}
