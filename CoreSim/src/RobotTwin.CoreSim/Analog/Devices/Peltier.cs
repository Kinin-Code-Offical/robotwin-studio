using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [cf-aktuator] A thermoelectric (Peltier) module: electrically its resistance R in series with its Seebeck EMF
    /// S·(Th − Tc); thermally it pumps Qc = S·I·Tc − ½I²R − K·(Th − Tc) out of its cold face and gives
    /// Qh = Qc + V·I to its hot face (Tc, Th in kelvin). S, R and K come from the datasheet's Vmax, Imax, ΔTmax at the hot
    /// side's rated temperature, as module makers derive them. The faces' temperatures are set by whoever holds the
    /// module (the world's heat network on each face's object); unset they sit at the room's, ΔT = 0, and the module is a
    /// resistor that pumps. Run backwards (heat across it, no supply) it is a generator: its EMF drives a current.
    /// </summary>
    public sealed class Peltier : AnalogDevice
    {
        public Peltier(string id, int plus, int minus, double seebeck, double resistance, double conductance) : base(id)
        {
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

        public int Plus { get; }
        public int Minus { get; }
        public double Seebeck { get; }
        public double Resistance { get; }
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
            ctx.AddMatrix(k, k, -Resistance);
            ctx.AddRhs(k, Seebeck * (Th - Tc));
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Plus, Minus);
            Current = ctx.Unknown(BranchBase);
            double i = Current, dt = Th - Tc;
            ColdHeat = Seebeck * i * Tc - 0.5 * i * i * Resistance - Conductance * dt;
            HotHeat = ColdHeat + Voltage * i;
        }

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
