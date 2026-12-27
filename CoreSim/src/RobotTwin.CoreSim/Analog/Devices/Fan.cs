using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [cf-aktuator] A cased brushless fan with its own driver, as its datasheet gives it: it draws its rated current at its
    /// rated voltage (a load of V/I, as a fan's current goes about with its voltage), and its driver spins it to its rated
    /// speed × V/V_rated once the voltage reaches its starting voltage (below it the driver cannot start the rotor; a running
    /// one keeps turning down to 60 % of it), getting there with the rotor's spin-up time. What it draws heats its body but
    /// for what its blades give the air (<see cref="AirPower"/>: of its free delivery, or of the world's disc on it).
    /// [ters-fan] Wired backwards it stands and draws nothing: its driver's protection is an open circuit then, as its data sheet says.
    /// </summary>
    public sealed class Fan : AnalogDevice
    {
        public Fan(string id, int plus, int minus, double ratedVoltage, double ratedCurrent, double ratedSpeed, double startVoltage, double spinUp) : base(id)
        {
            Plus = plus;
            Minus = minus;
            RatedVoltage = Math.Max(0.1, ratedVoltage);
            RatedCurrent = Math.Max(1e-4, ratedCurrent);
            RatedSpeed = Math.Max(1, ratedSpeed);
            StartVoltage = Math.Max(0, startVoltage);
            SpinUp = Math.Max(1e-3, spinUp);
        }

        public int Plus { get; }
        public int Minus { get; }
        public double RatedVoltage { get; }
        public double RatedCurrent { get; }

        /// <summary>Rated speed (rad/s).</summary>
        public double RatedSpeed { get; }

        public double StartVoltage { get; }

        /// <summary>The rotor's spin-up time constant (s).</summary>
        public double SpinUp { get; }

        public double Voltage { get; private set; }
        public double Current { get; private set; }

        /// <summary>[darbe-ses] The power it takes (W) over the last milliseconds: its noise goes by it.</summary>
        internal double MeanPower { get; private set; }

        /// <summary>The rotor's speed (rad/s).</summary>
        public double Speed { get; private set; }

        /// <summary>
        /// [fan-havasi] What its blades give free air at its rated speed (W), as its speed to the cube; a world has a disc of its own on it (<see cref="InWorld"/>).
        /// Outside one all it drew was heat, and a circuit's energy had no work of it.
        /// </summary>
        internal double FreeAirPower { get; set; }

        internal bool InWorld { get; set; }

        private double _owed;   // J its blades have given that it has not drawn yet: a pulsed fan's between two pulses

        /// <summary>What the blades give the air (W), set by the world from its disc; the rest of what it draws heats it.</summary>
        public double AirPower { get; set; }

        /// <summary>[is-isi] The work its blades have done on the air since the run began (J), set by the world likewise.</summary>
        public double AirWork { get; set; }

        internal override double GivenOn => AirWork;

        public override int BranchCount => 0;

        private double _dt, _accepted = double.NaN, _time;
        private bool _dc, _fed = true;   // _fed: stamped as with its + above its −

        public override bool IsNonlinear => true;

        internal override bool TellsIfHeld => true;

        private bool FedAt(double volts) => Math.Abs(volts) < 1e-6 ? _fed : volts > 0;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) => FedAt(ctx.V(Plus, Minus)) == _fed;

        public override void BeginStep(StepInfo step)
        {
            _dt = step.Dt;
            _dc = step.IsDc;
            _time = step.Time;
        }

        public override void Stamp(StampContext ctx)
        {
            if (FedAt(ctx.V(Plus, Minus)) is var fed && fed != _fed)
            {
                _fed = fed;
                ctx.LimitingApplied = true;
            }

            ctx.AddConductance(Plus, Minus, _fed ? RatedCurrent / RatedVoltage : ctx.Gmin);
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Plus, Minus);
            Current = Math.Max(0, Voltage) * RatedCurrent / RatedVoltage;
            if (_dc || _time == _accepted) return;   // once a step
            _accepted = _time;
            MeanPower = HeardNoise.Over(MeanPower, Voltage * Current, _dt);
            bool turns = Voltage >= StartVoltage || (Speed > 0.05 * RatedSpeed && Voltage >= 0.6 * StartVoltage);
            double target = turns ? RatedSpeed * Math.Min(1.3, Voltage / RatedVoltage) : 0;
            Speed = target + (Speed - target) * Math.Exp(-_dt / SpinUp);
            if (InWorld || !(FreeAirPower > 0) || !(_dt > 0)) return;
            double x = Speed / RatedSpeed, blades = FreeAirPower * 288.15 / (273.15 + ctx.AmbientTempC) * x * x * x;   // (its figure is for air of 15 °C)
            _owed = Math.Min(_owed, 0.01 * blades) + blades * _dt;   // (a rotor coasting down gives what it carried)
            double given = Math.Min(_owed, Voltage * Current * _dt);
            _owed -= given;
            AirPower = given / _dt;
            AirWork += given;
        }

        public override void Reset()
        {
            Voltage = Current = MeanPower = Speed = AirPower = AirWork = _owed = 0;
            _fed = true;
            _accepted = double.NaN;
        }

        /// <summary>The heat it makes (W): what it draws less what goes into the air.</summary>
        public double Heat => Math.Max(0, Voltage * Current - AirPower);

        protected internal override double HeatNow => Heat;

        internal override double TakenNow => Voltage * Current;   // [devre-enerjisi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Heat);
            sink.Write(Id, "RPM", Speed * 60 / (2 * Math.PI));
            sink.Write(Id, "AIR", AirPower);
        }
    }
}
