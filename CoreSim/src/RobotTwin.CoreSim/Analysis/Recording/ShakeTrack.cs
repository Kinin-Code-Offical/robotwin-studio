using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [titresim-ornek] How the bodies shake, taken fast: each body's velocity as the mean over every half millisecond (the physics'
    /// own step where that is longer), beside the channels, which take a sample every five. A part rings at hundreds of hertz; read
    /// from one step in ten, a 150 Hz tremble stood in the spectrum at 50 with its whole height.
    /// </summary>
    public sealed class ShakeTrack
    {
        /// <summary>The most numbers kept over all the bodies (then they are taken less often).</summary>
        private const double MostNumbers = 2e7;

        /// <summary>The rate asked for (Hz): vibrations up to half of it are told.</summary>
        public const double Fastest = 2000;

        /// <summary>Seconds between two velocities, and how many of the physics' steps each is the mean of.</summary>
        public double Every { get; private set; }

        public int Steps { get; private set; }

        /// <summary>Each body's velocities, three numbers a time (m/s, world frame).</summary>
        public Dictionary<string, List<float>> Velocity { get; } = new Dictionary<string, List<float>>(StringComparer.Ordinal);

        internal static ShakeTrack For(int bodies, double duration, double step)
        {
            double every = Math.Max(1 / Fastest, 3.0 * Math.Max(1, bodies) * Math.Max(step, duration) / MostNumbers);
            int steps = Math.Max(1, (int)Math.Round(every / step));
            return new ShakeTrack { Steps = steps, Every = steps * step };
        }

        internal static ShakeTrack Read(double every, int steps, double at, int taken) => new ShakeTrack { Every = every, Steps = steps, At = at, Taken = taken };

        /// <summary>The scene's time of the last step taken.</summary>
        internal double At { get; private set; } = double.NegativeInfinity;

        /// <summary>The mean being taken: how many of its steps are in it, and their sum (kept in a file too: a run is carried on from there).</summary>
        internal int Taken { get; private set; }

        internal Dictionary<string, Vec3> Sum { get; } = new Dictionary<string, Vec3>(StringComparer.Ordinal);

        internal void Take(string body, Vec3 velocity) => Sum[body] = (Sum.TryGetValue(body, out var was) ? was : Vec3.Zero) + velocity;

        /// <summary>A step is in; the last of a mean writes it.</summary>
        internal void Next(double at)
        {
            At = at;
            if (++Taken < Steps) return;
            Taken = 0;
            foreach (var kv in Sum)
            {
                if (!Velocity.TryGetValue(kv.Key, out var list)) Velocity[kv.Key] = list = new List<float>();
                list.Add((float)(kv.Value.X / Steps));
                list.Add((float)(kv.Value.Y / Steps));
                list.Add((float)(kv.Value.Z / Steps));
            }

            Sum.Clear();
        }

        /// <summary>
        /// A body's acceleration along an axis (0 … 2), uniformly at <see cref="Every"/>: what its velocity changed by from one mean to the
        /// next (m/s²); empty for a body it does not have.
        /// </summary>
        public double[] Acceleration(string body, int axis)
        {
            if (!Velocity.TryGetValue(body, out var v) || v.Count < 6) return Array.Empty<double>();
            var a = new double[v.Count / 3 - 1];
            for (int k = 0; k < a.Length; k++) a[k] = (v[3 * k + 3 + axis] - (double)v[3 * k + axis]) / Every;
            return a;
        }

        /// <summary>How much of a vibration at <paramref name="hertz"/> those differences of means still show (1 for a slow one).</summary>
        public double Seen(double hertz)
        {
            double x = Math.PI * hertz * Every, change = x < 1e-6 ? 1 : Math.Sin(x) / x, one = x / Steps;
            double mean = Steps == 1 || x < 1e-6 ? 1 : Math.Sin(x) / (Steps * Math.Sin(one));
            return Math.Abs(change * mean);
        }
    }
}
