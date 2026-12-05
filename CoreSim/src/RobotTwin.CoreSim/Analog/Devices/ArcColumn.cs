using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [em-induksiyon] An electric arc across a gap, one model for a melted wire's parted ends, a fuse's element and a switch's
    /// or a relay's opening contacts. It burns at its electrodes' falls (the material's <see cref="WireMaterial.ArcVoltage"/>)
    /// plus its column's 1.5 V a millimetre, stamped as that voltage in its current's direction behind a small resistance;
    /// it goes out below the material's least arc current. The falls' heat melts the electrodes back. A gap that no arc
    /// bridges breaks down when its voltage passes the air's: Paschen's law, V = B·p·d/(ln(A·p·d) − ln(ln(1 + 1/γ))) with
    /// A = 11.25 /(Pa·m), B = 273.75 V/(Pa·m), γ = 0.01, and below a few micrometres field emission at 75 V/µm, whichever is
    /// less (the "modified" Paschen curve of micro-gaps).
    /// </summary>
    public sealed class ArcColumn
    {
        /// <summary>The column's gradient in air (V/m): about 1.5 V a millimetre for a short arc of a few amperes.</summary>
        public const double Gradient = 1500;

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

        /// <summary>The voltage across it now (V): the falls and the column.</summary>
        public double Voltage => VoltageAt(Material.ArcVoltage, Gap);

        public static double VoltageAt(double falls, double gap) => falls + Gradient * gap;

        public void Strike(double current) => Sign = current >= 0 ? 1 : -1;

        public void Quench() => Sign = 0;

        /// <summary>Stamps it between <paramref name="a"/> and <paramref name="b"/> behind <paramref name="series"/> Ω.</summary>
        public void Stamp(StampContext ctx, int a, int b, double series)
        {
            double g = 1.0 / series;
            ctx.AddConductance(a, b, g);
            ctx.AddCurrent(a, b, -Sign * Voltage * g);
        }

        /// <summary>Its current (A, from A to B) at a voltage across it behind <paramref name="series"/> Ω.</summary>
        public double CurrentAt(double voltage, double series) => (voltage - Sign * Voltage) / series;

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
