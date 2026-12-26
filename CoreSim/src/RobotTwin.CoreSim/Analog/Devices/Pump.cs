using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [cf-aktuator] A small DC liquid pump as its datasheet gives it: its rated current at its rated voltage (a load of V/I),
    /// its impeller turning in proportion to the voltage once it reaches a third of its rated voltage. The world sets what its
    /// curve delivers (Sandbox/WorldPhysics.Pumps.cs): the flow it gives the liquid and the power that takes
    /// (<see cref="HydraulicPower"/>); the rest of what it draws heats it.
    /// </summary>
    public sealed class Pump : AnalogDevice
    {
        public Pump(string id, int plus, int minus, double ratedVoltage, double ratedCurrent) : base(id)
        {
            Plus = plus;
            Minus = minus;
            RatedVoltage = Math.Max(0.1, ratedVoltage);
            RatedCurrent = Math.Max(1e-4, ratedCurrent);
        }

        public int Plus { get; }
        public int Minus { get; }
        public double RatedVoltage { get; }
        public double RatedCurrent { get; }
        public double Voltage { get; private set; }
        public double Current { get; private set; }

        /// <summary>Its speed as a fraction of the rated speed: V/V_rated from a third of its rated voltage (at most 1.3).</summary>
        public double SpeedRatio => Voltage >= RatedVoltage / 3 ? Math.Min(1.3, Voltage / RatedVoltage) : 0;

        /// <summary>What it gives the liquid (W), set by the world; flow (m³/s) and head (m) with it.</summary>
        public double HydraulicPower { get; set; }

        public double Flow { get; set; }
        public double Head { get; set; }

        public override int BranchCount => 0;

        public override void Stamp(StampContext ctx) => ctx.AddConductance(Plus, Minus, RatedCurrent / RatedVoltage);

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Plus, Minus);
            Current = Voltage * RatedCurrent / RatedVoltage;
        }

        public override void Reset()
        {
            Voltage = Current = HydraulicPower = Flow = Head = 0;
        }

        /// <summary>The heat it makes (W): what it draws less what it gives the liquid.</summary>
        public double Heat => Math.Max(0, Voltage * Current - HydraulicPower);

        protected internal override double HeatNow => Heat;

        internal override double TakenNow => Voltage * Current;   // [devre-enerjisi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Heat);
            sink.Write(Id, "FLOW", Flow * 60000);   // L/min
            sink.Write(Id, "HEAD", Head);
            sink.Write(Id, "HYD", HydraulicPower);
        }
    }
}
