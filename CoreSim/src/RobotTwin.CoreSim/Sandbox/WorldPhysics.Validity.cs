using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [gecerlilik-uyari] Each model's own range, checked as the run goes: a body faster than a third of the speed of sound
    /// (the air is taken as incompressible), a part hotter than its material's tables reach, a part held at one
    /// temperature whose Biot number is past 0.1 (its inside would differ from its surface), a mode of the mechanism
    /// shorter than ten steps (the step cannot follow it), a flexible body strained past 5 % (small strains are assumed).
    /// Each goes past once with a <see cref="EventCodes.ModelLimit"/> event and comes back once with
    /// <see cref="EventCodes.ModelLimitBack"/>; a little inside the range is needed to come back, so one at the edge
    /// does not chatter.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>Speed of sound in the room's air (m/s) and the share of it past which compressibility counts.</summary>
        public const double SoundSpeed = 343, IncompressibleMach = 0.3;

        /// <summary>Biot number past which a part held at one temperature differs inside from its surface.</summary>
        public const double LumpedBiot = 0.1;

        /// <summary>Steps a period must span for the integrator to follow it.</summary>
        public const int StepsPerPeriod = 10;

        /// <summary>Strain past which a flexible body's small-strain model is out of its range.</summary>
        public const double SmallStrain = 0.05;

        /// <summary>A liquid's compression past which its weakly compressible particles are out of range.</summary>
        public const double LiquidCompression = 0.03;

        /// <summary>The chord Reynolds number the wing sections' data start from (low-Re model aircraft sections are measured from about 2·10⁴).</summary>
        public const double MinWingReynolds = 2e4;

        private const double ValidityEvery = 0.01, ComeBack = 0.95;
        private readonly Dictionary<string, bool> _outside = new Dictionary<string, bool>(StringComparer.Ordinal);
        private double _validityAt = double.NegativeInfinity;

        /// <summary>The ranges a run is past now (their keys: check and subject).</summary>
        public IReadOnlyCollection<string> OutsideRanges => _outside.Where(kv => kv.Value).Select(kv => kv.Key).ToList();

        private void CheckValidity()
        {
            double now = Scene.Time;
            if (now - _validityAt < ValidityEvery - 1e-12) return;
            _validityAt = now;
            var inv = CultureInfo.InvariantCulture;
            var tr = RobotTwin.CoreSim.Formats.TextCulture.Turkish;

            // the air: incompressible below Mach 0.3
            foreach (var it in _items.Values)
            {
                var b = it.Body;
                if (b == null || b.IsStatic || Scene.AirDensity <= 0) continue;
                double mach = (b.Velocity - Scene.WindAt(b.Position)).Length / SoundSpeed;
                Range("mach:" + it.Object.Id, mach, IncompressibleMach, true,
                    $"{it.Object.Name} {mach.ToString("0.00", tr)} Mach hızda: hava sıkıştırılamaz alınıyor (Mach 0,3'e kadar); sürükleme ve kaldırma burada güvenilmez",
                    $"{it.Object.Name} at Mach {mach.ToString("0.00", inv)}: the air is taken as incompressible (to Mach 0.3); its drag and lift are not to be trusted there",
                    $"{it.Object.Name} yeniden Mach 0,3'ün altında", $"{it.Object.Name} back under Mach 0.3");
            }

            foreach (var (id, n) in _thermal)
            {
                if (n.Inner) continue;
                string name = n.Item.Object.Name;
                double hot = n.Field?.Hottest ?? n.T;
                // the material's tables (malzeme-sicaklik): past them their end values are used
                bool past = n.Material.OutsideTables(hot);
                Range("table:" + id, past ? 1 : 0, 0.5, true,
                    $"{name} {hot.ToString("0", tr)} °C: malzemesinin ({n.Material.Name}) sıcaklık tablolarının dışında; son değerleri kullanılıyor",
                    $"{name} at {hot.ToString("0", inv)} °C: past its material's ({n.Material.Name}) temperature tables; their end values are used",
                    $"{name} malzemesinin tablolarına döndü", $"{name} back within its material's tables");
                // one temperature for the whole part: Bi = h·Lc/k, Lc = V/A (a plain solid: a part with a datasheet's
                // thermal resistance, a motor or a cell, has its inside in that figure already)
                bool plain = n.Item.Object.Kind is WorldObjectKind.Body or WorldObjectKind.Model && n.Devices.Count == 0 && n.GRated == 0
                             && Math.Abs(n.T - _ambient) > 1;   // only while heat flows through it: at the room's temperature one temperature is exact
                if (plain && n.Field == null && n.Area > 0 && n.Material.Conductivity > 0 && n.Material.Density > 0 && n.Material.SpecificHeat > 0)
                {
                    double volume = n.Capacity / (n.Material.Density * n.Material.SpecificHeat);
                    double h = n.GAmbient / n.Area;
                    double biot = h * (volume / n.Area) / n.Material.Conductivity;
                    Range("biot:" + id, biot, LumpedBiot, true,
                        $"{name} tek sıcaklıkta tutuluyor ama Biot sayısı {biot.ToString("0.00", tr)} (0,1'den büyük): içi yüzeyinden farklı ısınır",
                        $"{name} is held at one temperature but its Biot number is {biot.ToString("0.00", inv)} (over 0.1): its inside warms differently from its surface",
                        $"{name} Biot sayısı yeniden 0,1'in altında", $"{name}'s Biot number back under 0.1");
                }
            }

            // the step against the mechanism's fastest mode (when its modes have been found)
            if (_modes.Count > 0)
            {
                var top = _modes[_modes.Count - 1];
                double steps = 1 / Math.Max(1e-12, top.Frequency * Step);
                Range("step", StepsPerPeriod / steps, 1, true,
                    $"Mekanizmanın en hızlı kipi ({top.Frequency.ToString("0", tr)} Hz) {steps.ToString("0.0", tr)} adımda bir döner (10'dan az): adım onu izleyemez",
                    $"The mechanism's fastest mode ({top.Frequency.ToString("0", inv)} Hz) turns in {steps.ToString("0.0", inv)} steps (under 10): the step cannot follow it",
                    "Mekanizmanın en hızlı kipi yeniden 10 adımdan uzun", "The mechanism's fastest mode back over 10 steps");
            }

            // liquids: the particles' density held within 3 % of the rest density (weakly compressible beyond)
            foreach (var l in _liquids)
            {
                double comp = l.Body.MaxCompression;
                Range("liquid:" + l.Object.Id, comp, LiquidCompression, true,
                    $"{l.Object.Name} %{(comp * 100).ToString("0.0", tr)} sıkışıyor: sıvı %3'e kadar sıkıştırılamaz alınıyor; basınçlar ve debiler burada güvenilmez",
                    $"{l.Object.Name} compressed {(comp * 100).ToString("0.0", inv)} %: the liquid is held incompressible to 3 %; its pressures and flows are not to be trusted there",
                    $"{l.Object.Name} yeniden %3'ün altında sıkışıyor", $"{l.Object.Name} back under 3 % compression");
            }

            // wings: the section data's Reynolds range (laminar separation below it is not in them)
            foreach (var w in _wings)
            {
                double chord = (w.Surface.RootChord + w.Surface.TipChord) / 2, speed = w.Last.Airspeed;
                if (!(speed > 2)) continue;
                double re = Scene.AirDensity * speed * chord / RobotTwin.CoreSim.Sdk.Atmosphere.Viscosity(_ambient);
                Range("reynolds:" + w.Item.Object.Id, MinWingReynolds / Math.Max(1, re), 1, true,
                    $"{w.Item.Object.Name} Reynolds sayısı {re.ToString("0", tr)}: kesit verileri 20 000'den büyük için; kaldırma ve sürükleme burada güvenilmez",
                    $"{w.Item.Object.Name} at Reynolds {re.ToString("0", inv)}: its section data are for over 20 000; its lift and drag are not to be trusted there",
                    $"{w.Item.Object.Name} Reynolds sayısı yeniden aralıkta", $"{w.Item.Object.Name}'s Reynolds number back in range");
            }

            // flexible bodies: small strains
            foreach (var it in _items.Values)
            {
                if (FlexStateOf(it.Object.Id) is not { } f || !(f.EquivalentStress > 0)) continue;
                var mat = Analysis.Fem.StructuralMaterial.For(it.Object.Material);
                double strain = f.EquivalentStress / Math.Max(1, mat.E);
                Range("strain:" + it.Object.Id, strain, SmallStrain, true,
                    $"{it.Object.Name} %{(strain * 100).ToString("0.0", tr)} şekil değiştiriyor: esnek gövde küçük şekil değiştirme (%5'e kadar) varsayar",
                    $"{it.Object.Name} strained {(strain * 100).ToString("0.0", inv)} %: the flexible body assumes small strains (to 5 %)",
                    $"{it.Object.Name} yeniden %5'in altında", $"{it.Object.Name} back under 5 % strain");
            }
        }

        /// <summary>One check on one subject: past <paramref name="limit"/> once, back under <see cref="ComeBack"/>·limit once.</summary>
        private void Range(string key, double value, double limit, bool above, string tr, string en, string trBack, string enBack)
        {
            if (double.IsNaN(value)) return;
            bool was = _outside.TryGetValue(key, out var w) && w;
            bool now = was ? (above ? value > limit * ComeBack : value < limit / ComeBack) : (above ? value > limit : value < limit);
            if (now == was) return;
            _outside[key] = now;
            if (now)
            {
                _modelLimits.Add(en);
                Scene.Report(new PhysicsEvent(Scene.Time, "geçerlilik", PhysicsEventKind.Information, EventCodes.ModelLimit, tr, en, value, false));
            }
            else Scene.Report(new PhysicsEvent(Scene.Time, "geçerlilik", PhysicsEventKind.Information, EventCodes.ModelLimitBack, trBack, enBack, value, false));
        }
    }
}
