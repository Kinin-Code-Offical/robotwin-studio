using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [em-induksiyon] An electric arc across a gap, one model for a melted wire's parted ends, a fuse's element and a switch's
    /// or a relay's opening contacts. It burns at its electrodes' falls (the material's <see cref="WireMaterial.ArcVoltage"/>)
    /// plus its column's voltage, which grows with the gap and falls as the current rises, as measured (<see cref="VoltageAt"/>),
    /// stamped as that voltage in its current's direction behind a small resistance; it goes out below the material's least
    /// arc current. The falls' heat melts the electrodes back. A gap that no arc
    /// bridges breaks down when its voltage passes the air's: Paschen's law, V = B·p·d/(ln(A·p·d) − ln(ln(1 + 1/γ))) with
    /// A = 11.25 /(Pa·m), B = 273.75 V/(Pa·m), γ = 0.01, and below a few micrometres field emission at 75 V/µm, whichever is
    /// less (the "modified" Paschen curve of micro-gaps).
    /// </summary>
    public sealed class ArcColumn
    {
        // [ark-gerilimi] across these gaps in air (m) an arc of I amperes, 0.3 to 100, takes c·I^−n volts: J. Paukert's fits (1993)
        // to seven laboratories' measurements. A millimetre was given 1.5 V whatever the current; an ampere takes 23 V more there
        // than at no gap, so a relay never let go of 24 V and 2 A
        private static readonly double[] Gaps = { 1e-3, 5e-3, 10e-3, 20e-3, 50e-3, 100e-3, 200e-3 };
        private static readonly double[] AtOneAmpere = { 36.32, 71.39, 105.25, 153.63, 262.02, 481.20, 662.34 };
        private static readonly double[] Falling = { 0.124, 0.186, 0.239, 0.278, 0.310, 0.350, 0.283 };

        /// <summary>The falls (V) those measurements hold (copper's).</summary>
        private const double MeasuredFalls = 13;

        /// <summary>Paschen's constants for air: A (1/(Pa·m)), B (V/(Pa·m)), γ.</summary>
        public const double PaschenA = 11.25, PaschenB = 273.75, Gamma = 0.01;

        /// <summary>The field (V/m) at which a micro-gap's electrodes emit (the breakdown below Paschen's minimum).</summary>
        public const double FieldEmission = 75e6;

        public ArcColumn(WireMaterial material) => Material = material;

        public WireMaterial Material { get; }

        /// <summary>The gap (m).</summary>
        public double Gap { get; set; }

        /// <summary>+1 / −1 while it burns (its current's direction from A to B), 0 out.</summary>
        public int Sign { get; private set; }

        public bool Burning => Sign != 0;

        /// <summary>The energy it has dissipated (J) and the electrodes' volume its falls have melted (m³).</summary>
        public double Energy { get; private set; }

        public double Melted { get; private set; }

        /// <summary>The current it carried in its last step (A), which its voltage follows.</summary>
        public double Carried { get; private set; }

        /// <summary>The voltage across it now (V): the falls and the column.</summary>
        public double Voltage => VoltageAt(Material.ArcVoltage, Gap, Carried);

        /// <summary>
        /// [ark-gerilimi] What an arc of <paramref name="amps"/> takes (V) across <paramref name="gap"/> m between electrodes of
        /// <paramref name="falls"/>: the falls alone at no gap, straight lines between the measured gaps, and over 100 A what 100 A
        /// takes (it hardly changes there).
        /// </summary>
        public static double VoltageAt(double falls, double gap, double amps)
        {
            if (!(gap > 0)) return falls;
            double i = Math.Min(100, Math.Max(0.3, Math.Abs(amps)));
            double Column(int k) => AtOneAmpere[k] * Math.Pow(i, -Falling[k]) - MeasuredFalls;
            if (gap <= Gaps[0]) return falls + Column(0) * gap / Gaps[0];
            int far = 1;
            while (far < Gaps.Length - 1 && gap > Gaps[far]) far++;
            double near = Column(far - 1);
            return falls + near + (Column(far) - near) * (gap - Gaps[far - 1]) / (Gaps[far] - Gaps[far - 1]);
        }

        public void Strike(double current)
        {
            Sign = current >= 0 ? 1 : -1;
            Carried = Math.Abs(current);
        }

        public void Quench() => Sign = 0;

        /// <summary>Stamps it between <paramref name="a"/> and <paramref name="b"/> behind <paramref name="series"/> Ω.</summary>
        public void Stamp(StampContext ctx, int a, int b, double series)
        {
            double g = 1.0 / series;
            ctx.AddConductance(a, b, g);
            ctx.AddCurrent(a, b, -Sign * Voltage * g);
        }

        /// <summary>Its current (A, from A to B) at a voltage across it behind <paramref name="series"/> Ω.</summary>
        public double CurrentAt(double voltage, double series) => CurrentAt(voltage, series, Sign);

        /// <summary>The same of an arc that burnt <paramref name="sign"/>'s way in the step just solved, and may be out by now.</summary>
        internal double CurrentAt(double voltage, double series, int sign) => (voltage - sign * Voltage) / series;

        /// <summary>
        /// A step's burning: false (and out) below the least current; else its energy, and the falls' heat melting the
        /// electrodes over <paramref name="area"/> m² (each side's), the gap growing by what melted when <paramref name="growGap"/>.
        /// </summary>
        public bool Step(double current, double dt, double ambientC, double area, bool growGap)
        {
            double along = Sign * current;
            if (along < Material.ArcMinCurrent)
            {
                Sign = 0;
                return false;
            }

            Energy += Voltage * along * dt;
            double perVolume = Material.Density * (Material.SpecificHeat * Math.Max(0, Material.MeltingPointC - ambientC) + Material.LatentHeat);
            double melted = Material.ArcVoltage * along * dt / perVolume;
            Melted += melted;
            if (growGap && area > 0) Gap = Math.Min(0.1, Gap + melted / area);
            Carried = along;
            return true;
        }

        /// <summary>The voltage (V) at which <paramref name="gap"/> m of air at <paramref name="pressure"/> Pa breaks down (Paschen, field emission below its minimum).</summary>
        public static double Breakdown(double gap, double pressure = 101325) =>
            gap > 0 ? Math.Min(Paschen(gap, pressure), FieldEmission * gap) : 0;

        /// <summary>Paschen's law alone (V): infinite left of where its denominator vanishes.</summary>
        public static double Paschen(double gap, double pressure = 101325)
        {
            double pd = Math.Max(1e-12, pressure * gap);
            double denominator = Math.Log(PaschenA * pd) - Math.Log(Math.Log(1 + 1 / Gamma));
            return denominator > 0.05 ? PaschenB * pd / denominator : double.PositiveInfinity;
        }
    }
}
