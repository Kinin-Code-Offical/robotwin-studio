using System;
using System.Windows;
using RobotTwin.CoreSim.Analysis;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [buhar-hacim] What fills a part of the scene's air: steam, drawn by the GPU renderer as light goes through it. Set on a
    /// visual (its own place does not matter: the volume says where it is). It holds the last two of the physics' steps and how
    /// far the picture is from the one to the other.
    /// </summary>
    internal sealed class Medium
    {
        public static readonly DependencyProperty MediaProperty =
            DependencyProperty.RegisterAttached("Media", typeof(Medium[]), typeof(Medium), new PropertyMetadata(null));

        public static Medium[]? GetMedia(DependencyObject o) => (Medium[]?)o.GetValue(MediaProperty);

        public static void SetMedia(DependencyObject o, Medium[]? value) => o.SetValue(MediaProperty, value);

        /// <summary>The step before and the last one (either may have nothing to show).</summary>
        public Texels? Before { get; set; }

        public Texels? Now { get; set; }

        /// <summary>From the step before (0) to the last one (1).</summary>
        public double Blend { get; set; } = 1;

        /// <summary>The simulated time it shows (s): its eddies go on with it.</summary>
        public double Time { get; set; }

        /// <summary>A volume as the graphics card takes it: half floats, made off the interface's thread.</summary>
        internal sealed class Texels
        {
            public Texels(SteamVolume volume, Texels? spent = null)
            {
                Volume = volume;
                int n = volume.Count;
                First = spent != null && spent.First.Length >= 4 * n ? spent.First : new ushort[5 * n];
                Second = spent != null && spent.Second.Length >= 4 * n ? spent.Second : new ushort[5 * n];
                static ushort H(float v) => BitConverter.HalfToUInt16Bits((Half)v);
                for (int c = 0; c < n; c++)
                {
                    (First[4 * c], First[4 * c + 1], First[4 * c + 2], First[4 * c + 3]) =
                        (H(volume.Extinction[c]), H(volume.Sun[c]), H(volume.Sky[c]), H(volume.Motion[4 * c + 3]));
                    if (volume.Colours is { } own)
                        for (int a = 0; a < 4; a++) Second[4 * c + a] = H(own[4 * c + a]);
                    else
                    {
                        for (int a = 0; a < 3; a++) Second[4 * c + a] = H(volume.Motion[4 * c + a]);
                        Second[4 * c + 3] = H(volume.Clear[c]);
                    }
                }

                // where along each axis a place in the box falls among the cells' middles
                Map = new float[4 * MapSize];
                for (int i = 0; i < MapSize; i++)
                {
                    double at = i / (MapSize - 1.0);
                    Map[4 * i] = Among(volume.X, volume.Min.X + at * (volume.Max.X - volume.Min.X));
                    Map[4 * i + 1] = Among(volume.Y, volume.Min.Y + at * (volume.Max.Y - volume.Min.Y));
                    Map[4 * i + 2] = Among(volume.Z, volume.Min.Z + at * (volume.Max.Z - volume.Min.Z));
                }
            }

            public const int MapSize = 512;

            public SteamVolume Volume { get; }

            /// <summary>Extinction, the sun's share, the sky's share, the eddies' speed.</summary>
            public ushort[] First { get; }

            /// <summary>The air's velocity and how far the nearest surface is, or its own colour and extinction.</summary>
            public ushort[] Second { get; }

            public float[] Map { get; }

            private static float Among(float[] middles, double x)
            {
                int n = middles.Length, lo = 0, hi = n - 1;
                if (x <= middles[0]) return 0.5f / n;
                if (x >= middles[n - 1]) return (n - 0.5f) / n;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) / 2;
                    if (middles[mid] <= x) lo = mid;
                    else hi = mid;
                }

                return (float)((lo + 0.5 + (x - middles[lo]) / (middles[hi] - middles[lo])) / n);
            }
        }
    }
}
