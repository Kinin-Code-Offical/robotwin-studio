using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [gevrek-olcut] What a material that breaks without flowing bears: glass, a ceramic, concrete, acrylic. Pulled it parts at a fraction of what it
    /// bears pressed, which one equivalent stress cannot say. The modified Mohr criterion, by the largest and the least principal stress σ1 ≥ σ3:
    /// σ1 = T parts it; where the other two press harder than it is pulled, σ1·(C − T)/(C·T) − σ3/C = 1; pressed all round, only the difference
    /// counts, σ1 − σ3 = C. One that bears less than twice as much pressed (acrylic) shears before that middle line is reached: σ1 = T and σ1 − σ3 = C
    /// alone, the largest shear stress's (Tresca) where T = C.
    /// </summary>
    public readonly struct BrittleStrength
    {
        public BrittleStrength(double pulled, double pressed)
        {
            Pulled = pulled;
            Pressed = Math.Max(pulled, pressed);
        }

        /// <summary>A material's; null for one that flows, or whose strength pressed is not known.</summary>
        internal static BrittleStrength? Of(Analysis.Fem.StructuralMaterial m) => m.Crushes > 0 ? new BrittleStrength(m.Ultimate, m.Crushes) : (BrittleStrength?)null;

        /// <summary>What it bears pulled and pressed (Pa).</summary>
        public double Pulled { get; }

        public double Pressed { get; }

        /// <summary>The share of its strength a stress takes (1: it breaks), by its largest and its least principal stress (tension positive).</summary>
        public double Share(double most, double least)
        {
            double both = Pressed > 2 * Pulled ? most * (1 / Pulled - 1 / Pressed) - least / Pressed : 0;   // (else its corner would lie inside, and pressed all round it would break)
            return Math.Max(0, Math.Max(most / Pulled, Math.Max(both, (most - least) / Pressed)));
        }

        /// <summary>
        /// [gevrek-yorulma] The fully reversed pull that wears it as a cycle does, seen from one end of it: <paramref name="swing"/> what half the way there pulls, <paramref name="peak"/> what
        /// that end does (Pa, as pulls that take the same share). What is left of the peak is the mean, by Goodman's line. Where the swing is more than the peak, the rest of it presses a crack
        /// shut: the peak is all that counts. A cycle wears as its worse end does.
        /// </summary>
        internal double Reversed(double swing, double peak)
        {
            double mean = peak - swing;
            return mean <= 0 ? Math.Min(Pulled, peak) : mean >= Pulled ? Pulled : Math.Min(Pulled, swing / (1 - mean / Pulled));
        }

        /// <summary>[gevrek-yorulma] The same of a cycle between two stresses along one line (a fibre's, a plane's normal one), pull positive.</summary>
        internal double Cycled(double high, double low)
        {
            double pressed = Pulled / Pressed, swing = Math.Abs(high - low) / 2;
            if (low > high) (high, low) = (low, high);
            double Pull(double v) => v > 0 ? v : -v * pressed;
            return Math.Max(Reversed(swing, Pull(high)), Reversed(swing * pressed, Pull(low)));
        }

        /// <summary>The same of a normal stress with a shear beside it: a beam's fibre, a section's edge.</summary>
        public double Beside(double normal, double shear)
        {
            double r = Math.Sqrt(normal * normal / 4 + shear * shear);
            return Share(normal / 2 + r, normal / 2 - r);
        }

        /// <summary>The same of a whole stress (xx yy zz xy yz zx from <paramref name="o"/>).</summary>
        public double At(double[] s, int o)
        {
            var (most, least) = Principal(s[o], s[o + 1], s[o + 2], s[o + 3], s[o + 4], s[o + 5]);
            return Share(most, least);
        }

        /// <summary>
        /// The factor on the stress <paramref name="grown"/>, added to <paramref name="held"/>, at which it breaks, if that is under <paramref name="under"/>
        /// (else that). The share is convex along the way (each of its parts is), so once past 1 it stays past it: halved to its last digits.
        /// </summary>
        internal double Factor(double[]? held, double[] grown, int o, double under)
        {
            var (strength, start) = (this, held);
            double Of(double times)
            {
                double S(int k) => (start == null ? 0 : start[o + k]) + times * grown[o + k];
                var (most, least) = Principal(S(0), S(1), S(2), S(3), S(4), S(5));
                return strength.Share(most, least);
            }

            if (start != null && Of(0) >= 1) return 0;
            if (start == null) return Of(1) is var one && one > 0 ? Math.Min(under, 1 / one) : under;   // (it grows with the load)
            double low = 0, high = under;
            if (double.IsInfinity(high))
            {
                for (high = 1; Of(high) < 1; high *= 2)
                    if (high > 1e12) return under;
            }
            else if (Of(high) < 1) return under;

            for (int i = 0; i < 60 && high - low > 1e-12 * high; i++)
            {
                double mid = (low + high) / 2;
                if (Of(mid) < 1) low = mid;
                else high = mid;
            }

            return high;
        }

        /// <summary>The largest and the least principal stress, in closed form.</summary>
        internal static (double Most, double Least) Principal(double x, double y, double z, double xy, double yz, double zx)
        {
            double mean = (x + y + z) / 3, a = x - mean, b = y - mean, c = z - mean;
            double j2 = (a * a + b * b + c * c) / 2 + xy * xy + yz * yz + zx * zx;
            if (!(j2 > 0)) return (mean, mean);
            double j3 = a * (b * c - yz * yz) - xy * (xy * c - yz * zx) + zx * (xy * yz - b * zx);
            double r = Math.Sqrt(j2 / 3), turn = Math.Acos(Math.Max(-1, Math.Min(1, j3 / (2 * r * r * r)))) / 3;
            return (mean + 2 * r * Math.Cos(turn), mean + 2 * r * Math.Cos(turn + 2 * Math.PI / 3));
        }
    }
}
