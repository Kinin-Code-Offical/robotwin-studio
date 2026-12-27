using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [cf-aktuator] A thermoelectric (Peltier) module: electrically its resistance R in series with its Seebeck EMF
    /// S·(Th − Tc); thermally it pumps Qc = S·I·Tc − ½I²R − K·(Th − Tc) out of its cold face and gives
    /// Qh = Qc + V·I to its hot face (Tc, Th in kelvin). S, R and K come from the datasheet's Vmax, Imax, ΔTmax and Qmax at the hot
    /// side's rated temperature, as module makers derive them. The faces' temperatures are set by whoever holds the
    /// module (the world's heat network on each face's object); unset they sit at the room's, ΔT = 0, and the module is a
    /// resistor that pumps. Run backwards (heat across it, no supply) it is a generator: its EMF drives a current.
    /// </summary>
    public sealed class Peltier : AnalogDevice
    {
        /// <param name="resistance">With both faces at 25 °C (Ω).</param>
        /// <param name="tempCoefficient">How much of it more per kelvin that the module is warmer in its middle.</param>
        public Peltier(string id, int plus, int minus, double seebeck, double resistance, double conductance, double tempCoefficient = 0) : base(id)
        {
            TempCoefficient = tempCoefficient;
            Plus = plus;
            Minus = minus;
            Seebeck = Math.Max(0, seebeck);
            Resistance = Math.Max(1e-3, resistance);
            Conductance = Math.Max(0, conductance);
        }

        /// <summary>S, R, K from a datasheet: Vmax (V), Imax (A), ΔTmax (K) at the hot side's temperature Th (°C).</summary>
        public static (double S, double R, double K) FromDatasheet(double vmax, double imax, double dtmax, double thC = 50)
        {
            double th = thC + 273.15, tc = th - dtmax;
            double s = vmax / th;
            double r = vmax / imax * tc / th;
            double k = vmax * imax * tc / (2 * th * dtmax);
            return (s, r, k);
        }

        /// <summary>
        /// [peltier-qmax] The same with the sheet's fourth value, Qmax (W) at no temperature difference, R at 25 °C and how much it rises per
        /// kelvin. The other three were measured with the module halfway to its coldest, Qmax with all of it at Th: the heat that it falls short
        /// of the three's Vmax·Imax·(Th + ΔTmax)/2Th is the warmer legs' greater resistance. A TEC1-12706's two columns give 0.45 and 0.48 %/K.
        /// </summary>
        public static (double S, double R, double K, double Warmer) FromDatasheet(double vmax, double imax, double dtmax, double qmax, double thC)
        {
            double th = thC + 273.15;
            var (s, r, k) = FromDatasheet(vmax, imax, dtmax, thC);
            double all = qmax > 0 ? 2 * (s * imax * th - qmax) / (imax * imax) : r;
            double rise = (Math.Max(r, Math.Min(1.5 * r, all)) - r) / (dtmax / 2), at25 = r + rise * (dtmax / 2 - (thC - 25));
            return (s, at25, k, rise / at25);
        }

        public int Plus { get; }
        public int Minus { get; }
        public double Seebeck { get; }
        public double Resistance { get; }
        public double TempCoefficient { get; }

        /// <summary>[peltier-qmax] Its resistance now, as warm as it is halfway between its faces.</summary>
        public double ResistanceNow => Resistance * Math.Max(0.2, 1 + TempCoefficient * ((Th + Tc) / 2 - 298.15));

        public double Conductance { get; }

        private double _hot = double.NaN, _cold = double.NaN;

        /// <summary>The hot and cold faces' temperatures (°C); NaN: the room's.</summary>
        public double HotC
        {
            get => _hot;
            set
            {
                if (Equals(_hot, value)) return;
                _hot = value;
                PendingDiscontinuity = true;
            }
        }

        public double ColdC
        {
            get => _cold;
            set
            {
                if (Equals(_cold, value)) return;
                _cold = value;
                PendingDiscontinuity = true;
            }
        }

        private double _ambient = 25;

        public double Voltage { get; private set; }
        public double Current { get; private set; }

        /// <summary>The heat pumped out of the cold face (W) and given to the hot face (W).</summary>
        public double ColdHeat { get; private set; }

        public double HotHeat { get; private set; }

        public override int BranchCount => 1;

        private double Th => (double.IsNaN(_hot) ? _ambient : _hot) + 273.15;
        private double Tc => (double.IsNaN(_cold) ? _ambient : _cold) + 273.15;

        public override void BeginStep(StepInfo step) => _ambient = step.AmbientTempC;

        public override void Stamp(StampContext ctx)
        {
            // V(+) − V(−) − R·i = S·(Th − Tc): the current through it from + to −
            int k = BranchBase;
            ctx.AddBranchCurrent(Plus, Minus, k);
            ctx.AddRowNode(k, Plus, 1.0);
            ctx.AddRowNode(k, Minus, -1.0);
            ctx.AddMatrix(k, k, -ResistanceNow);
            ctx.AddRhs(k, Seebeck * (Th - Tc));
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Plus, Minus);
            Current = ctx.Unknown(BranchBase);
            (HotHeat, ColdHeat) = Faces(Current, Current * Current * ResistanceNow, 1);
        }

        /// <summary>
        /// [peltier-darbe] What goes into its hot face and out of its cold one (J) while this much charge passes (A·s), its resistance makes this
        /// much heat (J) and this much time goes by (s): a pulsed current pumps by its mean and heats by the mean of its square.
        /// </summary>
        internal (double Hot, double Cold) Faces(double charge, double heat, double seconds)
        {
            double leaks = Conductance * (Th - Tc) * seconds;
            return (Seebeck * charge * Th + 0.5 * heat - leaks, Seebeck * charge * Tc - 0.5 * heat - leaks);
        }

        /// <summary>[peltier-darbe] What its resistance turns into heat; the rest of what it takes pumps (or, heated across, it gives).</summary>
        protected internal override double HeatNow => Current * Current * ResistanceNow;

        internal override double TakenNow => Voltage * Current;

        public override void Reset()
        {
            Voltage = Current = ColdHeat = HotHeat = 0;
        }

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "PIN", Voltage * Current);   // drawn, not lost at one place: it leaves through the hot face
            sink.Write(Id, "QC", ColdHeat);
            sink.Write(Id, "QH", HotHeat);
            sink.Write(Id, "DT", Th - Tc);
        }
    }
}
