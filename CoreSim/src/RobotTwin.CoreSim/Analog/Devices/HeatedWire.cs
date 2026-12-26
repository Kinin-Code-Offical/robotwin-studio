using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>[tel-isinma] What a conductor is made of: its resistance, heat, melting and how it glows.</summary>
    public sealed class WireMaterial
    {
        public string Name { get; set; } = string.Empty;

        /// <summary>Resistivity at 20 °C (Ω·m).</summary>
        public double Resistivity { get; set; }

        /// <summary>
        /// How the resistivity follows the absolute temperature: ρ(T) = ρ20·(T / 293.15 K)^<see cref="ResistivityExponent"/>
        /// when set (tungsten), otherwise linearly with <see cref="TempCoefficient"/>.
        /// </summary>
        public double ResistivityExponent { get; set; }

        /// <summary>Fractional change of the resistivity per kelvin about 20 °C.</summary>
        public double TempCoefficient { get; set; }

        public double Density { get; set; }

        /// <summary>Specific heat (J/(kg·K)).</summary>
        public double SpecificHeat { get; set; }

        public double MeltingPointC { get; set; }

        /// <summary>Latent heat of fusion (J/kg).</summary>
        public double LatentHeat { get; set; }

        /// <summary>Emissivity of its surface hot (oxidised for copper and steel).</summary>
        public double Emissivity { get; set; }

        /// <summary>
        /// The arc between its broken ends: the voltage its cathode and anode falls take (V) and the least current that keeps
        /// it burning (A) (copper: about 13 V and 0.4 A).
        /// </summary>
        public double ArcVoltage { get; set; } = 13;

        public double ArcMinCurrent { get; set; } = 0.4;

        /// <summary>Resistivity at a temperature (Ω·m).</summary>
        public double ResistivityAt(double tempC)
        {
            if (ResistivityExponent > 0) return Resistivity * Math.Pow(Math.Max(1.0, tempC + 273.15) / 293.15, ResistivityExponent);
            return Resistivity * Math.Max(0.05, 1 + TempCoefficient * (tempC - 20));
        }

        public static readonly WireMaterial Copper = new WireMaterial
        {
            Name = "copper", Resistivity = 1.724e-8, TempCoefficient = 0.00393, Density = 8960, SpecificHeat = 385,
            MeltingPointC = 1085, LatentHeat = 205e3, Emissivity = 0.5, ArcVoltage = 13, ArcMinCurrent = 0.4
        };

        public static readonly WireMaterial Aluminium = new WireMaterial
        {
            Name = "aluminium", Resistivity = 2.82e-8, TempCoefficient = 0.0039, Density = 2700, SpecificHeat = 897,
            MeltingPointC = 660, LatentHeat = 397e3, Emissivity = 0.2, ArcVoltage = 14, ArcMinCurrent = 0.4
        };

        /// <summary>Nichrome 80/20: a heating element's wire, its resistance nearly flat with temperature.</summary>
        public static readonly WireMaterial Nichrome = new WireMaterial
        {
            Name = "nichrome", Resistivity = 1.10e-6, TempCoefficient = 0.0001, Density = 8400, SpecificHeat = 450,
            MeltingPointC = 1400, LatentHeat = 290e3, Emissivity = 0.85, ArcVoltage = 15, ArcMinCurrent = 0.5
        };

        /// <summary>Tungsten: a lamp's filament (ρ ∝ T^1.2).</summary>
        public static readonly WireMaterial Tungsten = new WireMaterial
        {
            Name = "tungsten", Resistivity = 5.6e-8, ResistivityExponent = 1.2, Density = 19300, SpecificHeat = 134,
            MeltingPointC = 3422, LatentHeat = 192e3, Emissivity = 0.35, ArcVoltage = 15, ArcMinCurrent = 1.0
        };

        public static readonly WireMaterial Steel = new WireMaterial
        {
            Name = "steel", Resistivity = 1.43e-7, TempCoefficient = 0.0045, Density = 7850, SpecificHeat = 490,
            MeltingPointC = 1450, LatentHeat = 270e3, Emissivity = 0.7, ArcVoltage = 15, ArcMinCurrent = 0.5
        };

        /// <summary>[em-induksiyon] Silver: a relay's and a switch's contacts (Holm: its arc's least voltage and current about 12 V, 0.4 A).</summary>
        public static readonly WireMaterial Silver = new WireMaterial
        {
            Name = "silver", Resistivity = 1.59e-8, TempCoefficient = 0.0038, Density = 10490, SpecificHeat = 235,
            MeltingPointC = 961.8, LatentHeat = 104.6e3, Emissivity = 0.03, ArcVoltage = 12, ArcMinCurrent = 0.4
        };

        /// <summary>Tin-lead and tin alloys of fuse elements (low melting point).</summary>
        public static readonly WireMaterial Tin = new WireMaterial
        {
            Name = "tin", Resistivity = 1.09e-7, TempCoefficient = 0.0045, Density = 7310, SpecificHeat = 227,
            MeltingPointC = 232, LatentHeat = 59e3, Emissivity = 0.3, ArcVoltage = 12, ArcMinCurrent = 0.3
        };

        public static WireMaterial? Find(string? name) => (name ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "copper" or "bakır" or "cu" => Copper,
            "aluminium" or "aluminum" or "alüminyum" or "al" => Aluminium,
            "nichrome" or "nikrom" or "nicr" => Nichrome,
            "tungsten" or "volfram" or "w" => Tungsten,
            "steel" or "çelik" => Steel,
            "tin" or "kalay" => Tin,
            "silver" or "gümüş" or "ag" => Silver,
            _ => null
        };
    }

    /// <summary>
    /// [tel-isinma] A wire as it is: a conductor of its material, diameter and length, in its insulation or bare, heated by
    /// the current it carries (its resistance rising with its temperature) and cooled by the air around it (natural
    /// convection off a horizontal cylinder, Churchill–Chu, and radiation, εσ(T⁴ − T∞⁴)). It glows as it heats (see
    /// <see cref="Incandescence"/>); its insulation softens (105 °C), smokes (200 °C) and burns off (300 °C); past its
    /// melting point it takes its latent heat and parts. If the current at that moment is enough to keep one, an arc
    /// burns across the gap: its voltage is the electrodes' falls plus the column's gradient over the gap, and the falls'
    /// power melts the ends back, so the gap grows until the circuit can no longer keep the arc (or, on AC, it goes out at
    /// a zero crossing and stays out). A cable, a bare wire, a fuse's element and a lamp's filament are this one model.
    /// The heat it gives off leaves for the room's air (the world's energy books it there, as a cable's).
    /// </summary>
    public class HeatedWire : Resistor
    {
        protected const double Sigma = 5.670374419e-8;

        private double _temp = double.NaN;     // °C, the conductor (and its thin insulation with it)
        private double _melted;                // share of the conductor's latent heat taken
        private double _gap;                   // m, between the ends once parted
        private double _arcSign;               // +1 / −1 while an arc burns, 0 otherwise
        private double _arcAmps;               // A, what it carried in its last step
        private int _insulation;               // 0 sound, 1 softened, 2 smoking, 3 burnt off
        private double _r;                     // Ω the circuit sees this step
        private double _acceptedAt = double.NaN, _rate;

        public HeatedWire(string id, int a, int b, WireMaterial material, double diameter, double length) : base(id, a, b, 0)
        {
            Material = material;
            Diameter = Math.Max(1e-6, diameter);
            Length = Math.Max(1e-5, length);
            _area = Math.PI * Diameter * Diameter / 4;
            Resistance = ConductorResistance(20) + ContactResistance;
        }

        public WireMaterial Material { get; }

        /// <summary>The conductor's diameter (m).</summary>
        public double Diameter { get; }

        public double Length { get; }

        /// <summary>Insulation's thickness (m); 0 for a bare wire. PVC: k 0.19 W/(m·K), 1400 kg/m³, 1000 J/(kg·K), ε 0.9.</summary>
        public double Insulation { get; set; }

        /// <summary>Resistance of what is in series and does not heat with it: the plug contacts at both ends (Ω).</summary>
        public double ContactResistance { get; set; }

        /// <summary>
        /// The air around it is still (a lamp's filament in its bulb: no convection, only radiation, and a fill gas's
        /// little conduction left out).
        /// </summary>
        public bool InVacuum { get; set; }

        /// <summary>[cekim-isi] [hava-basinci] The gravity (m/s²) its warm air rises by and that air's pressure (Pa): its world's.</summary>
        public double Gravity { get; set; } = 9.81;

        public double AirPressure { get; set; } = 101325;

        /// <summary>Whether a melted wire may strike an arc (a fuse's sand quenches it: false).</summary>
        public bool CanArc { get; set; } = true;

        /// <summary>
        /// [sigorta-kutusu] Heat that leaves along the conductor to what holds its ends (W/K, its mean excess temperature to
        /// the ambient): a fuse element soldered into its end caps loses most of its heat this way (for a uniformly heated
        /// wire whose ends are held at the ambient, 12·k·A/L).
        /// </summary>
        public double EndConductance { get; set; }

        /// <summary>
        /// [sigorta-uc-kapak] What the ends lead into, when it has a heat capacity of its own (J/K): a glass fuse's two brass
        /// end caps. The element's end flow then warms them, and they pass it on to their holder by
        /// <see cref="CapConductance"/> (W/K); 0 for ends held at the ambient.
        /// </summary>
        public double CapHeatCapacity { get; set; }

        public double CapConductance { get; set; }

        /// <summary>[sigorta-uc-kapak] The end caps' temperature (°C).</summary>
        public double CapTemperatureC => double.IsNaN(_cap) ? 25 : _cap;

        private double _cap = double.NaN;

        /// <summary>[sigorta-kutusu] A fuse's rated current (A); NaN for a wire. A fuse that melts has blown (fuse_blown).</summary>
        public double FuseRating { get; set; } = double.NaN;

        /// <summary>[sigorta-kutusu] The fuse's kind as its part names it (fast, slow, blade …), for what it says.</summary>
        public string FuseKind { get; set; } = string.Empty;

        /// <summary>The ambient the wire cools to (°C); NaN: the simulator's.</summary>
        public double AmbientC { get; set; } = double.NaN;

        public double TemperatureC => double.IsNaN(_temp) ? 25 : _temp;

        public bool Arcing => _arcSign != 0;

        /// <summary>Gap between the parted ends (m).</summary>
        public double Gap => _gap;

        /// <summary>Share of the latent heat taken (0 … 1); 1 parts it.</summary>
        public double Melted => _melted;

        /// <summary>0 sound, 1 softened, 2 smoking, 3 burnt off (and a bare wire 3).</summary>
        public int InsulationState => Insulation > 0 ? _insulation : 3;

        /// <summary>The arc's voltage across the present gap (V).</summary>
        public double ArcVoltageNow => ArcColumn.VoltageAt(Material.ArcVoltage, _gap, _arcAmps);

        private double Area => _area;

        private readonly double _area;

        private double OuterDiameter => Diameter + (Insulation > 0 && _insulation < 3 ? 2 * Insulation : 0);

        /// <summary>[spice-aygit] [tel-direnci] The resistance the circuit sees this step (Ω): its conductor's as warm as it is, and what is in series with it.</summary>
        public override double EffectiveResistance => _r > 0 ? _r : Math.Max(MinResistance, Resistance);

        private double ConductorResistance(double tempC) => Material.ResistivityAt(tempC) * Length / Area;

        /// <summary>Heat capacity of the conductor and its insulation while it has it (J/K).</summary>
        public double HeatCapacityNow
        {
            get
            {
                double c = Area * Length * Material.Density * Material.SpecificHeat;
                if (Insulation > 0 && _insulation < 3)
                {
                    double ro = Diameter / 2 + Insulation;
                    c += Math.PI * (ro * ro - Diameter * Diameter / 4) * Length * 1400 * 1000;
                }

                return c;
            }
        }

        private const double Prandtl = 0.71;

        /// <summary>
        /// [tel-sabit] Churchill–Chu's divisor, (1 + (0.559/Pr)^(9/16))^(8/27): the air's alone, the same at every call. It was
        /// raised to its two powers again for every wire at every accepted step of the circuit (25 cables, 40 000 steps a second
        /// under a motor's PWM).
        /// </summary>
        private static readonly double ChurchillChuDivisor = Math.Pow(1 + Math.Pow(0.559 / Prandtl, 9.0 / 16), 8.0 / 27);

        /// <summary>
        /// Heat it gives the air at a temperature (W): free convection off its outer surface (Churchill–Chu for a horizontal
        /// cylinder, the air's properties at the film temperature) and radiation.
        /// </summary>
        public double HeatLoss(double tempC, double ambientC) => SurfaceLoss(tempC, ambientC) + EndLoss(tempC, ambientC);

        /// <summary>What leaves along the conductor's ends (W).</summary>
        private double EndLoss(double tempC, double ambientC) =>
            EndConductance * (tempC - (CapHeatCapacity > 0 && !double.IsNaN(_cap) ? _cap : ambientC));   // [sigorta-uc-kapak] into the caps

        // [tel-kayip] the surface's loss where it was last worked out, how it changes per kelvin there, and what it held for
        private double _lossAt = double.NaN, _loss, _lossPerK, _lossAmbient, _lossDiameter, _lossGravity, _lossPressure;
        private bool _lossInVacuum;

        /// <summary>
        /// [tel-kayip] <see cref="SurfaceLoss"/> for the wire's own step. A wire takes seconds to warm and the circuit steps in
        /// microseconds: its loss was raised to four powers at every one of them, for a temperature a millionth of a kelvin
        /// further. Within a hundredth of its excess over the air (a kelvin at most) it is followed along its slope: 10⁻⁵ of
        /// the loss off at most, where the coefficients themselves hold to a few per cent.
        /// </summary>
        internal double SurfaceLossNear(double tempC, double ambientC)
        {
            double off = tempC - _lossAt, d = OuterDiameter;
            double span = 1e-6 + Math.Min(1, 0.01 * Math.Abs(_lossAt - ambientC));
            if (!(Math.Abs(off) <= span) || ambientC != _lossAmbient || d != _lossDiameter || InVacuum != _lossInVacuum || Gravity != _lossGravity || AirPressure != _lossPressure)
            {
                (_lossAt, _lossAmbient, _lossDiameter, _lossInVacuum) = (tempC, ambientC, d, InVacuum);
                (_lossGravity, _lossPressure) = (Gravity, AirPressure);
                _lossPerK = double.NaN;   // worked out when it is first asked for: a wire that heats fast never does
                return _loss = SurfaceLoss(tempC, ambientC);
            }

            if (off == 0) return _loss;
            if (double.IsNaN(_lossPerK)) _lossPerK = (SurfaceLoss(_lossAt + span, ambientC) - SurfaceLoss(_lossAt - span, ambientC)) / (2 * span);
            return _loss + _lossPerK * off;
        }

        internal double SurfaceLoss(double tempC, double ambientC)
        {
            double d = OuterDiameter, area = Math.PI * d * Length;
            double t = tempC + 273.15, ta = ambientC + 273.15;
            double eps = Insulation > 0 && _insulation < 3 ? 0.9 : Material.Emissivity;
            double rad = eps * Sigma * area * (t * t * t * t - ta * ta * ta * ta);
            if (InVacuum) return rad;
            double dt = t - ta;
            if (Math.Abs(dt) < 1e-9) return rad;
            double film = Math.Max(200, 0.5 * (t + ta));
            double k = 0.0241 * Math.Pow(film / 273.15, 0.81);          // air's conductivity
            double nu = 1.33e-5 * Math.Pow(film / 273.15, 1.75) * (101325 / Math.Max(1, AirPressure));   // its kinematic viscosity
            const double pr = Prandtl;
            double ra = Gravity / film * Math.Abs(dt) * d * d * d / (nu * nu) * pr;
            double nuss = 0.6 + 0.387 * Math.Pow(ra, 1.0 / 6) / ChurchillChuDivisor;
            nuss *= nuss;
            return rad + nuss * k / d * area * dt;
        }

        public override void Setup(AnalogCircuit circuit)
        {
            // its own thermal model, below; the base's ThermalState is set from it for whoever reads one
            Thermal = new ThermalState(1, 1);
        }

        public override void Reset()
        {
            _temp = double.NaN;
            _cap = double.NaN;
            _melted = 0;
            _gap = 0;
            _arcSign = 0;
            _insulation = 0;
            _acceptedAt = double.NaN;
            _rate = 0;
            _lossAt = double.NaN;
            Voltage = Current = Power = 0.0;
            Thermal?.Reset(25.0);
        }

        /// <summary>A new wire: cold, whole, in its insulation.</summary>
        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        public override void BeginStep(StepInfo step)
        {
            // Resistance set to (nearly) open from outside: the cable cut or pulled out
            if (Resistance >= 1e11 || (IsFailed && !Arcing))
            {
                _r = 1e12;
                return;
            }

            _r = Math.Max(MinResistance, ConductorResistance(TemperatureC) + ContactResistance);
        }

        public override void Stamp(StampContext ctx)
        {
            if (Arcing && Resistance < 1e11)
            {
                // I = (V − s·Va)/Rs: the arc as a fixed voltage drop in its current's direction behind a small resistance
                double g = 1.0 / ArcSeries;
                ctx.AddConductance(A, B, g);
                ctx.AddCurrent(A, B, -_arcSign * ArcVoltageNow * g);
                return;
            }

            ctx.AddConductance(A, B, 1.0 / _r);
        }

        private double ArcSeries => 0.02 + ContactResistance;

        public override void Accept(AcceptContext ctx)
        {
            double ambient = double.IsNaN(AmbientC) ? ctx.AmbientTempC : AmbientC;
            if (double.IsNaN(_temp)) _temp = ambient;
            Voltage = ctx.V(A, B);
            if (Arcing && Resistance < 1e11)
            {
                Current = (Voltage - _arcSign * ArcVoltageNow) / ArcSeries;
                Power = Voltage * Current;
            }
            else
            {
                Current = Voltage / _r;
                Power = Voltage * Current;
            }

            Thermal?.Set(TemperatureC);
            if (ctx.IsDc || ctx.Dt <= 0) return;
            _acceptedAt = ctx.Time;

            if (Arcing)
            {
                ArcStep(ctx, ambient);
                return;
            }

            if (IsFailed) return;
            Heat(Power, ctx.Dt, ambient, ctx);
            Thermal?.Set(TemperatureC);
        }

        /// <summary>The conductor's heat over a step at the power the circuit put into it (sub-stepped where it heats fast).</summary>
        private void Heat(double power, double dt, double ambient, AcceptContext ctx)
        {
            double c = HeatCapacityNow;
            double left = dt;
            int guard = 0;
            _rate = 0;
            while (left > 0 && guard++ < 2000)
            {
                if (CapHeatCapacity > 0 && double.IsNaN(_cap)) _cap = ambient;
                double loss = SurfaceLossNear(_temp, ambient) + EndLoss(_temp, ambient);
                // the step a tenth of the time it takes to move 20 K (or to lose its excess)
                double net = power - loss;
                double h = left;
                if (Math.Abs(net) > 1e-12) h = Math.Min(h, Math.Max(1e-7, 20 * c / Math.Abs(net)));
                double excess = Math.Abs(_temp - ambient);
                if (loss != 0 && excess > 1e-6) h = Math.Min(h, Math.Max(1e-7, 0.2 * c * excess / Math.Abs(loss)));
                if (CapHeatCapacity > 0)
                {
                    // [sigorta-uc-kapak] the caps take the element's end flow and give their holder theirs: within a tenth of their own time
                    double capNet = EndConductance * (_temp - _cap) - CapConductance * (_cap - ambient);
                    if (Math.Abs(capNet) > 1e-12) h = Math.Min(h, Math.Max(1e-6, 2 * CapHeatCapacity / Math.Abs(capNet)));
                    h = Math.Min(h, Math.Max(1e-6, 0.1 * CapHeatCapacity / Math.Max(1e-9, EndConductance + CapConductance)));
                    _cap += capNet * h / CapHeatCapacity;
                }
                double melt = Material.MeltingPointC;
                if (_temp >= melt - 1e-9 && net > 0)
                {
                    // at the melting point: the heat goes into melting it
                    double latent = Area * Length * Material.Density * Material.LatentHeat;
                    double need = (1 - _melted) * latent;
                    double got = net * h;
                    if (got >= need)
                    {
                        _melted = 1;
                        Part(ctx, ctx.Time - (left - need / net));
                        return;
                    }

                    _melted += got / latent;
                    _temp = melt;
                }
                else
                {
                    double next = _temp + net * h / c;
                    if (next > melt && _temp < melt)
                    {
                        // up to the melting point; the rest of the step melts it
                        double hm = (melt - _temp) * c / net;
                        _temp = melt;
                        left -= hm;
                        continue;
                    }

                    _temp = next;
                }

                left -= h;
                _rate = net / c;
                Insulate(ctx);
            }
        }

        /// <summary>Where its PVC goes soft (°C).</summary>
        public const double InsulationSoftensC = 105;

        private void Insulate(AcceptContext ctx)
        {
            if (Insulation <= 0 || _insulation >= 3) return;
            int now = _temp >= 300 ? 3 : _temp >= 200 ? 2 : _temp >= InsulationSoftensC ? 1 : 0;
            while (_insulation < now)
            {
                _insulation++;
                var (code, tr, en) = _insulation switch
                {
                    1 => (EventCodes.InsulationSoftened, $"yalıtımı {TemperatureC:F0} °C'de yumuşadı", Invariant($"insulation softened at {TemperatureC:F0} °C")),
                    2 => (EventCodes.InsulationSmoking, $"yalıtımı {TemperatureC:F0} °C'de dumanlanıyor", Invariant($"insulation smoking at {TemperatureC:F0} °C")),
                    _ => (EventCodes.InsulationBurnt, $"yalıtımı {TemperatureC:F0} °C'de yandı, tel çıplak", Invariant($"insulation burnt off at {TemperatureC:F0} °C, the wire is bare"))
                };
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, code, tr, en));
            }
        }

        /// <summary>
        /// It melts through at <paramref name="when"/> (inside the step just taken): the circuit opens, or an arc takes the
        /// current on if there is enough of it.
        /// </summary>
        private void Part(AcceptContext ctx, double when)
        {
            if (!ctx.EnableDamage)
            {
                _melted = 0.999;
                return;
            }

            double amps = Math.Abs(Current);
            int before = ctx.Events.Count;
            var (code, tr, en) = PartedEvent(amps);
            Fail(FailureMode.Open, code, tr, en, ctx);
            // the event at the moment it parted, not the step's end
            if (ctx.Events.Count > before && when < ctx.Time && when > ctx.Time - ctx.Dt)
            {
                var e = ctx.Events[ctx.Events.Count - 1];
                ctx.Events[ctx.Events.Count - 1] = new AnalogEvent(when, e.DeviceId, e.Kind, e.Code, e.Message, e.English);
            }

            _temp = Material.MeltingPointC;
            _gap = 0;
            if (CanArc && amps >= Material.ArcMinCurrent && Math.Abs(Voltage) + amps * _r > 0)
            {
                _arcSign = Current >= 0 ? 1 : -1;
                _arcAmps = amps;
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.ArcStruck,
                    $"kopan uçlar arasında {amps:F1} A'lik ark", Invariant($"an arc of {amps:F1} A across the parted ends")));
            }
        }

        /// <summary>What is said when it melts through at a current: a fuse has blown, a wire has melted (a lamp: its filament broke).</summary>
        protected virtual (string Code, string Turkish, string English) PartedEvent(double amps) =>
            !double.IsNaN(FuseRating)
                ? (EventCodes.FuseBlown, $"{amps:F2} A ile attı (anma {FuseRating:G3} A)", Invariant($"blew at {amps:F2} A (rated {FuseRating:G3} A)"))
                : (EventCodes.WireMelted, $"{amps:F2} A ile eriyip koptu ({Material.MeltingPointC:F0} °C)", Invariant($"melted through at {amps:F2} A ({Material.MeltingPointC:F0} °C)"));

        /// <summary>An arc's step: the falls' heat melts the ends back; out below its least current or once reversed.</summary>
        private void ArcStep(AcceptContext ctx, double ambient)
        {
            double along = _arcSign * Current;   // in the arc's own direction
            if (along < Material.ArcMinCurrent)
            {
                _arcSign = 0;
                Current = Power = 0;
                ctx.RequestDiscontinuity();
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.ArcOut,
                    Invariant($"ark söndü (aralık {_gap * 1000:F1} mm)"), Invariant($"the arc went out (gap {_gap * 1000:F1} mm)")));
                return;
            }

            // the electrodes' falls (Va·I) melt the ends back: the gap grows by the conductor they melt from room heat
            double perVolume = Material.Density * (Material.SpecificHeat * Math.Max(0, Material.MeltingPointC - ambient) + Material.LatentHeat);
            _gap += Material.ArcVoltage * along * ctx.Dt / (perVolume * Area);
            _gap = Math.Min(_gap, 0.1);
            _arcAmps = along;
        }

        /// <summary>
        /// A step ends where the wire would reach its melting point (and every tenth of a millisecond while an arc burns), so
        /// it parts when it would and not at the end of a long step.
        /// </summary>
        public override double NextBreakpoint(double time)
        {
            if (Arcing) return time + 1e-4;
            if (IsFailed || double.IsNaN(_acceptedAt) || _rate <= 0 || double.IsNaN(_temp)) return double.PositiveInfinity;
            double t = _acceptedAt + (Material.MeltingPointC - _temp) / _rate;
            return t > time ? t : double.PositiveInfinity;
        }

        /// <summary>Light it gives off in the visible (W), from its surface at its temperature.</summary>
        public double VisibleLight
        {
            get
            {
                if (IsFailed && !Arcing) return 0;
                double eps = Insulation > 0 && _insulation < 3 ? 0.9 : Material.Emissivity;
                return eps * Math.PI * OuterDiameter * Length * Incandescence.VisibleExitance(TemperatureC);
            }
        }

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Power);
            sink.Write(Id, "R", Arcing ? ArcSeries : _r);
            sink.Write(Id, "T", TemperatureC);
            sink.Write(Id, "GLOW", VisibleLight);
            sink.Write(Id, "ARC", Arcing ? 1.0 : 0.0);
            sink.Write(Id, "GAP", _gap);
            sink.Write(Id, "MELT", _melted);
            sink.Write(Id, "INS", InsulationState);   // [render-yeni-fizik] its insulation in a replay: 0 sound … 3 burnt off
        }

        /// <summary>
        /// [sigorta-kutusu] A fuse's kinds: its element's length (m) inside the body, its nominal melting I²t per square
        /// ampere of rating (A²s/A²), the current it melts at in the long run per its rating, and whether its body quenches
        /// the arc. Fast and time-lag glass (IEC 60127-2: holds 1.5·In, opens at 2.1·In; Littelfuse 217 and 218 put I²t
        /// near 0.7·In² and 4·In²), 6.3 × 32 glass, ceramic sand-filled (the arc quenched), automotive blades (ISO 8820-3:
        /// holds 1.1·In, opens at 1.35·In).
        /// </summary>
        public static (double Length, double I2tPerA2, double FusingRatio, bool Quenched) FuseKindOf(string kind) => kind switch
        {
            "slow" => (0.018, 4.0, 1.8, false),
            "glass32" => (0.028, 0.9, 1.8, false),
            "glass32-slow" => (0.028, 5.0, 1.8, false),
            "ceramic" => (0.018, 0.7, 1.8, true),
            "ceramic-slow" => (0.018, 4.0, 1.8, true),
            "blade" => (0.006, 2.0, 1.25, false),
            "blade-mini" => (0.004, 1.5, 1.25, false),
            "blade-maxi" => (0.010, 3.0, 1.25, false),
            _ => (0.018, 0.7, 1.8, false)
        };

        /// <summary>
        /// The adiabatic constant of a conductor: the I²t (per square metre of its section squared) that takes it from the
        /// ambient through its melting point with no heat lost, ∫ρ_m·c/ρ_e(T) dT + ρ_m·L_f/ρ_e(T_m) (A²s/m⁴).
        /// </summary>
        public static double AdiabaticConstant(WireMaterial m, double ambientC)
        {
            double sum = 0;
            const int n = 400;
            double dt = (m.MeltingPointC - ambientC) / n;
            for (int i = 0; i < n; i++)
            {
                double tc = ambientC + (i + 0.5) * dt;
                sum += m.Density * m.SpecificHeat / m.ResistivityAt(tc) * dt;
            }

            return sum + m.Density * m.LatentHeat / m.ResistivityAt(m.MeltingPointC);
        }

        /// <summary>
        /// [sigorta-kutusu] A fuse as its element: a copper wire in its body (still air: radiation only) whose section gives
        /// its kind's melting I²t at its rating (short faults melt it with no time to lose heat), and whose loss to its end
        /// caps is what lets it carry its rating and melt at its fusing current in the long run. Everything between (its
        /// time–current curve) follows from the same heat balance.
        /// </summary>
        public static HeatedWire Fuse(string id, int a, int b, double rating, string kind, double ambientC = 25)
        {
            rating = Math.Max(1e-3, rating);
            var (length, i2t, ratio, quenched) = FuseKindOf(kind);
            var m = WireMaterial.Copper;
            double area = Math.Sqrt(i2t * rating * rating / AdiabaticConstant(m, ambientC));
            double d = Math.Sqrt(4 * area / Math.PI);
            var w = new HeatedWire(id, a, b, m, d, length) { InVacuum = true, CanArc = !quenched, FuseRating = rating, FuseKind = kind };
            // in the long run it holds at its melting point at ratio × its rating: the ends take what radiation does not
            double fusing = ratio * rating, rm = m.ResistivityAt(m.MeltingPointC) * length / area;
            double rad = w.HeatLoss(m.MeltingPointC, ambientC);
            w.EndConductance = Math.Max(0, (fusing * fusing * rm - rad) / (m.MeltingPointC - ambientC));
            if (kind is "fast" or "slow" or "ceramic" or "ceramic-slow") EndCaps(w);   // [sigorta-uc-kapak] 5 × 20 mm bodies
            return w;
        }

        /// <summary>
        /// [sigorta-uc-kapak] A 5 × 20 mm fuse's end caps and holder. Caps by IEC 60127-2's standard sheets: Ø5.2 mm and 6 mm
        /// long, of brass (8.5 g/cm³, 380 J/(kg·K)); their wall 0.2 mm is taken, not measured: 0.20 g a cap, 0.15 J/K the
        /// two. Each held by a phosphor bronze clip (k 70 W/(m·K), a strip 0.4 × 4 mm, 8 mm to the board, the board at the
        /// ambient): 0.014 W/K a clip; the caps' own convection and radiation, about 10 W/(m²·K) over their 1.2 cm², add
        /// 0.0012 W/K each. The element's end conductance is set so that, in series with the caps' to the holder, it is what
        /// the fuse needs to melt at its fusing current in the long run: that and the short-fault I²t stay as they were,
        /// while a middle overload warms the caps and melts the element sooner.
        /// </summary>
        public static void EndCaps(HeatedWire w)
        {
            const double d = 5.2e-3, l = 6e-3, wall = 0.2e-3, brass = 8500, cBrass = 380;
            double capMass = (Math.PI * d * l + Math.PI / 4 * d * d) * wall * brass;
            double clip = 70 * (0.4e-3 * 4e-3) / 8e-3, surface = 10 * (Math.PI * d * l + Math.PI / 4 * d * d);
            double gHolder = 2 * (clip + surface), gFit = w.EndConductance;
            if (!(gHolder > gFit * 1.05)) return;   // the holder cannot carry what the element needs: the ends stay at the ambient
            w.CapHeatCapacity = 2 * capMass * cBrass;
            w.CapConductance = gHolder;
            w.EndConductance = gFit * gHolder / (gHolder - gFit);
        }

        /// <summary>A world cable: copper of its gauge in PVC (0.25 of its diameter thick, at least 0.2 mm), plus its plugs.</summary>
        public static HeatedWire Cable(string id, int a, int b, double awg, double length, double contactResistance)
        {
            double area = Sandbox.WorldCable.CrossSection(awg), d = Math.Sqrt(4 * area / Math.PI);
            return new HeatedWire(id, a, b, WireMaterial.Copper, d, length)
            {
                Insulation = Math.Max(0.2e-3, 0.25 * d),
                ContactResistance = contactResistance,
                Resistance = WireMaterial.Copper.ResistivityAt(20) * Math.Max(1e-5, length) / area + contactResistance
            };
        }
    }

    /// <summary>
    /// [tel-isinma] A hot surface's glow: Planck's law over the visible band, and the colour it is seen in. A body is
    /// first seen dull red around 525 °C (Draper point), turns orange, yellow and white as it heats.
    /// </summary>
    public static class Incandescence
    {
        private const double H = 6.62607015e-34, C = 2.99792458e8, K = 1.380649e-23;

        /// <summary>Spectral exitance of a black body (W/m² per metre of wavelength).</summary>
        public static double Planck(double lambda, double kelvin)
        {
            double x = H * C / (lambda * K * kelvin);
            if (x > 700) return 0;
            return 2 * Math.PI * H * C * C / Math.Pow(lambda, 5) / (Math.Exp(x) - 1);
        }

        /// <summary>A black body's exitance between 380 and 780 nm at a temperature (W/m²).</summary>
        public static double VisibleExitance(double tempC)
        {
            double t = tempC + 273.15;
            if (t < 600) return 0;
            double sum = 0;
            const int n = 40;
            for (int i = 0; i < n; i++)
            {
                double l = 380e-9 + (i + 0.5) * 400e-9 / n;
                sum += Planck(l, t);
            }

            return sum * 400e-9 / n;
        }

        // CIE 1931 colour matching functions, the multi-lobe Gaussian fit of Wyman, Sloan and Shirley (2013); λ in nm
        private static double G(double l, double mu, double s1, double s2)
        {
            double t = (l - mu) / (l < mu ? s1 : s2);
            return Math.Exp(-0.5 * t * t);
        }

        private static double Xbar(double l) => 1.056 * G(l, 599.8, 37.9, 31.0) + 0.362 * G(l, 442.0, 16.0, 26.7) - 0.065 * G(l, 501.1, 20.4, 26.2);
        private static double Ybar(double l) => 0.821 * G(l, 568.8, 46.9, 40.5) + 0.286 * G(l, 530.9, 16.3, 31.1);
        private static double Zbar(double l) => 1.217 * G(l, 437.0, 11.8, 36.0) + 0.681 * G(l, 459.0, 26.0, 13.8);

        /// <summary>A black body's CIE XYZ (unnormalised; Y is its luminance's measure) at a temperature.</summary>
        public static (double X, double Y, double Z) Xyz(double tempC)
        {
            double t = tempC + 273.15, x = 0, y = 0, z = 0;
            for (double l = 380; l <= 780; l += 5)
            {
                double p = Planck(l * 1e-9, t);
                x += p * Xbar(l);
                y += p * Ybar(l);
                z += p * Zbar(l);
            }

            return (x, y, z);
        }

        /// <summary>
        /// The colour a glowing body is seen in (sRGB, gamma-encoded, the brightest channel 1) with how bright it reads (0
        /// cold … 1 white-hot): its black-body XYZ in sRGB's primaries, and its luminance on a log scale from Draper's point
        /// (≈ 800 K, first seen in the dark) to ≈ 2800 K.
        /// </summary>
        public static (double R, double G, double B, double Strength) Glow(double tempC)
        {
            double t = tempC + 273.15;
            if (t < 750) return (0, 0, 0, 0);
            var (x, y, z) = Xyz(tempC);
            double r = Math.Max(0, 3.2406 * x - 1.5372 * y - 0.4986 * z);
            double g = Math.Max(0, -0.9689 * x + 1.8758 * y + 0.0415 * z);
            double b = Math.Max(0, 0.0557 * x - 0.2040 * y + 1.0570 * z);
            double m = Math.Max(r, Math.Max(g, b));
            if (m <= 0) return (0, 0, 0, 0);
            static double Gamma(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
            double y0 = Xyz(800 - 273.15).Y, y1 = Xyz(2800 - 273.15).Y;
            double s = y <= y0 ? 0 : Math.Min(1, Math.Log(y / y0) / Math.Log(y1 / y0));
            return (Gamma(r / m), Gamma(g / m), Gamma(b / m), s);
        }
    }
}
