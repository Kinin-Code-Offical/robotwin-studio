using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [adim-enerji] What turns the shaft of a stepper: its windings' currents over a stretch of time, and the magnets they pull on. The pull
    /// is a spring from the rotor to where the currents would have it, so the bodies take it at the angle the shaft is at, substep by
    /// substep: as a torque worked out before the step it came late by as much, and a late spring gives energy at every swing.
    /// </summary>
    public sealed class ShaftMagnets
    {
        private const int Bins = 64;

        /// <summary>The rotor's teeth; the torque of an ampere (N·m/A) and of the magnets alone (N·m).</summary>
        public double Teeth { get; internal set; } = 50;
        public double Constant { get; internal set; }
        public double Detent { get; internal set; }

        private double[] _a = new double[Bins], _b = new double[Bins];   // A·s in each bin
        private double _bin = 1.0 / 64000, _length, _into;               // s: a bin, the stretch, and how much of it the steps before took

        /// <summary>Writes down two currents over the next stretch of time.</summary>
        internal void Add(double a, double b, double seconds)
        {
            double at = _length;
            while (at + seconds > Bins * _bin * (1 + 1e-9))
            {
                for (int i = 0; i < Bins; i++)
                {
                    int k = 2 * i;
                    _a[i] = k < Bins ? _a[k] + _a[k + 1] : 0;
                    _b[i] = k < Bins ? _b[k] + _b[k + 1] : 0;
                }

                _bin *= 2;
            }

            _length = at + seconds;
            for (int i = Math.Min(Bins - 1, (int)(at / _bin)); i < Bins && i * _bin < _length; i++)
            {
                double part = Math.Min(_length, (i + 1) * _bin) - Math.Max(at, i * _bin);
                if (i == Bins - 1) part = _length - Math.Max(at, i * _bin);
                if (!(part > 0)) continue;
                _a[i] += a * part;
                _b[i] += b * part;
            }
        }

        internal double Length => _length;

        /// <summary>The stretch before this one: the bodies' first pull is centred on where theirs ends.</summary>
        internal ShaftMagnets? Before;

        /// <summary>The substep the bodies last asked for (s).</summary>
        internal double Wide { get; private set; }

        internal void Clear()
        {
            Array.Clear(_a, 0, Bins);
            Array.Clear(_b, 0, Bins);
            _bin = 1.0 / 64000;
            _length = _into = Wide = 0;
            Before = null;
        }

        /// <summary>The mechanism's next step begins so far into the stretch (s).</summary>
        internal double Into
        {
            get => _into;
            set => _into = value;
        }

        /// <summary>The mean currents (A) from a moment of the stretch on, for so long; past its end they stay as they were at it.</summary>
        internal (double A, double B) Currents(double from, double seconds)
        {
            if (!(_length > 0)) return (0, 0);
            if (from < 0)
            {
                double early = Math.Min(seconds, -from);
                var late = early < seconds ? Currents(0, seconds - early) : (A: 0.0, B: 0.0);
                var last = Before is { Length: > 0 } earlier ? earlier.Currents(Math.Max(0, earlier._length + from), early) : Currents(0, early);
                return ((last.A * early + late.A * (seconds - early)) / seconds, (last.B * early + late.B * (seconds - early)) / seconds);
            }

            if (from + seconds > _length) from = Math.Max(0, _length - seconds);
            double to = Math.Min(_length, from + seconds), a = 0, b = 0;
            for (int i = Math.Min(Bins - 1, (int)(from / _bin)); i < Bins && i * _bin < to; i++)
            {
                double end = i == Bins - 1 ? _length : Math.Min(_length, (i + 1) * _bin), wide = end - i * _bin;
                double part = Math.Min(to, end) - Math.Max(from, i * _bin);
                if (!(part > 0) || !(wide > 0)) continue;
                a += _a[i] * part / wide;
                b += _b[i] * part / wide;
            }

            return (a / (to - from), b / (to - from));
        }

        /// <summary>
        /// The torque on the shaft (N·m) at the angle (rad) it is at that moment of the step, for a substep of so many seconds. The bodies
        /// push at the angle they are at and then go on at the new speed: their speeds are those half a substep before and after,
        /// and the currents of that push are the ones around the moment.
        /// </summary>
        internal double At(double angle, double moment, double seconds)
        {
            Wide = seconds;
            return Pull(angle, _into + moment - 0.5 * seconds, seconds);
        }

        /// <summary>The torque (N·m) at an angle, of the mean currents from a moment of the stretch on.</summary>
        internal double Pull(double angle, double from, double seconds)
        {
            var (a, b) = Currents(from, seconds);
            double e = Teeth * angle;
            return Constant * (-a * Math.Sin(e) + b * Math.Cos(e)) - Detent * Math.Sin(4 * e);
        }
    }

    public sealed partial class SceneJoint
    {
        /// <summary>[adim-enerji] The magnets that turn it in place of <see cref="MotorTorque"/>, which then says what they pull with as the step begins.</summary>
        public ShaftMagnets? Magnets { get; set; }

        /// <summary>What turns it over the substep under way (N·m, or N on a slider).</summary>
        internal double MotorNow;
    }
}
