using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [pil-yaslanma] A cell's ageing: what it loses of its capacity and gains in resistance, from calendar time and from
    /// cycling, as the semi-empirical models of the literature write them (Schmalstieg et al., J. Power Sources 257, 2014,
    /// for lithium-ion): calendar fade grows as t^0.75, faster when warm (Arrhenius, its pace doubling about every 10 K)
    /// and when held full; cycle fade as √(equivalent full cycles) for lithium cells, linearly for nickel and lead, deeper
    /// cycles wearing more (√N counted from the cell's formation cycles). The constants are each chemistry's typical
    /// datasheet ratings: the calendar loss in a year at
    /// 25 °C and half charge, the full cycles to 80 % of its capacity; a cell's own datasheet fits them. Its resistance
    /// grows with what it lost: half as much again at 80 %. Under changing conditions each law is carried by its
    /// equivalent time (or throughput): the fade so far is where the law at today's pace would be after that long.
    /// </summary>
    public sealed class BatteryAgeing
    {
        /// <summary>A chemistry's ratings: calendar loss in a year at 25 °C, half charge (share); full cycles to 80 % at full depth; whether cycle fade goes as √N (lithium) or N.</summary>
        public static (double YearLoss, double CyclesTo80, bool Root) Ratings(BatteryChemistry chemistry) => chemistry switch
        {
            BatteryChemistry.LithiumIon => (0.025, 500, true),
            BatteryChemistry.LiFePO4 => (0.015, 2000, true),
            BatteryChemistry.NiMH => (0.03, 500, false),
            BatteryChemistry.LeadAcid => (0.04, 300, false),
            BatteryChemistry.LithiumCoin => (0.01, double.PositiveInfinity, true),
            BatteryChemistry.ZincCarbon => (0.07, double.PositiveInfinity, false),
            _ => (0.02, double.PositiveInfinity, false)   // alkaline: its shelf loss
        };

        /// <summary>Activation energy of calendar ageing (J/mol): the pace about doubles every 10 K near room temperature.</summary>
        public const double ActivationEnergy = 50e3;

        /// <summary>Resistance growth per share of capacity lost: ×1.5 at 80 % of its capacity.</summary>
        public const double ResistancePerFade = 2.5;

        /// <summary>
        /// The full cycles a cell has had before it is sold (its formation): a √N law counts from there, so a new cell's
        /// wear has a finite pace (√N itself is infinitely steep at nought).
        /// </summary>
        public const double FormationCycles = 50;

        public BatteryAgeing(BatteryChemistry chemistry) => Chemistry = chemistry;

        public BatteryChemistry Chemistry { get; }

        /// <summary>Calendar days and equivalent full cycles it has lived (cycles: charge throughput over twice its capacity).</summary>
        public double Days { get; private set; }
        public double FullCycles { get; private set; }

        /// <summary>Capacity lost to calendar time and to cycling (shares of the new cell's).</summary>
        public double CalendarFade { get; private set; }
        public double CycleFade { get; private set; }

        /// <summary>State of health: the share of its new capacity left.</summary>
        public double Health => Math.Max(0, 1 - CalendarFade - CycleFade);

        /// <summary>Its resistance over the new cell's.</summary>
        public double ResistanceGrowth => 1 + ResistancePerFade * (CalendarFade + CycleFade);

        /// <summary>The calendar pace at <paramref name="tempC"/> and charge <paramref name="soc"/> relative to 25 °C, half charge: Arrhenius times the strain of a full cell (lithium ages faster held full).</summary>
        public double CalendarPace(double tempC, double soc)
        {
            double t = Math.Max(-40, Math.Min(80, tempC)) + 273.15;
            double arrhenius = Math.Exp(-ActivationEnergy / 8.314462618 * (1 / t - 1 / 298.15));
            bool lithium = Chemistry is BatteryChemistry.LithiumIon or BatteryChemistry.LiFePO4 or BatteryChemistry.LithiumCoin;
            double strain = lithium ? 1 + 1.5 * (Math.Max(0, Math.Min(1, soc)) - 0.5) : 1;
            return arrhenius * Math.Max(0.1, strain);
        }

        /// <summary>The cycle wear of cycles <paramref name="depth"/> deep (share of the capacity) relative to full ones: a shallow cycle wears less than its share (DoD^1.5 per its throughput's).</summary>
        public static double DepthFactor(double depth) => Math.Sqrt(Math.Max(0.02, Math.Min(1, depth)));

        /// <summary>
        /// Lives <paramref name="days"/> more at <paramref name="tempC"/> and charge <paramref name="soc"/>, and
        /// <paramref name="fullCycles"/> more equivalent full cycles <paramref name="depth"/> deep.
        /// </summary>
        public void Advance(double days, double tempC, double soc, double fullCycles, double depth)
        {
            var (year, cycles, root) = Ratings(Chemistry);
            if (days > 0)
            {
                // fade = a·pace·t^0.75, a from the rating: a·365^0.75 = the year's loss
                double a = year / Math.Pow(365, 0.75) * CalendarPace(tempC, soc);
                if (a > 0)
                {
                    double equivalent = Math.Pow(CalendarFade / a, 1 / 0.75);
                    CalendarFade = a * Math.Pow(equivalent + days, 0.75);
                }

                Days += days;
            }

            if (fullCycles > 0)
            {
                FullCycles += fullCycles;
                if (double.IsFinite(cycles))
                {
                    const double n0 = FormationCycles;
                    double b = 0.2 / (root ? Math.Sqrt(cycles + n0) - Math.Sqrt(n0) : cycles) * DepthFactor(depth);
                    if (root)
                    {
                        // fade = b·(√(N + N0) − √N0)
                        double s = CycleFade / b + Math.Sqrt(n0);
                        CycleFade = b * (Math.Sqrt(s * s + fullCycles) - Math.Sqrt(n0));
                    }
                    else CycleFade += b * fullCycles;
                }
            }
        }

        /// <summary>Sets its age from the outset: calendar loss and cycle wear as the laws give them under steady conditions.</summary>
        public void Start(double days, double fullCycles, double tempC = 25, double soc = 0.5, double depth = 1)
        {
            Days = FullCycles = CalendarFade = CycleFade = 0;
            Advance(days, tempC, soc, fullCycles, depth);
        }
    }
}
