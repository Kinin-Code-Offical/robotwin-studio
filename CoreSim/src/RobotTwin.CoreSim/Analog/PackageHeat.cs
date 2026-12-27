using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [paket-isi] How a package takes its heat: what its body holds, and how far what makes the heat runs over that body, as the
    /// transient curves of data sheets have it (a sum of first-order rises). A transistor's junction is hot within a second, its
    /// case after a minute.
    /// </summary>
    public sealed class PackageHeat
    {
        public PackageHeat(double bodyCapacity, params (double Resistance, double Seconds)[] inner)
        {
            if (!(bodyCapacity > 0)) throw new ArgumentOutOfRangeException(nameof(bodyCapacity));
            BodyCapacity = bodyCapacity;
            Inner = inner ?? Array.Empty<(double, double)>();
            InnerResistance = Inner.Sum(p => p.Resistance);
        }

        /// <summary>What its body holds (J/K): its weight times its specific heat.</summary>
        public double BodyCapacity { get; }

        /// <summary>The way from what makes the heat to the body: how much a watt raises each stretch of it (K/W), and how soon (s).</summary>
        public IReadOnlyList<(double Resistance, double Seconds)> Inner { get; }

        /// <summary>How much hotter than its body a watt keeps what makes the heat (K/W).</summary>
        public double InnerResistance { get; }

        /// <summary>The share of a part's whole resistance its package's inside is at most: a part with less than its package's (one with a heat sink on) has all of it smaller.</summary>
        internal const double MostInside = 0.9;
    }
}
