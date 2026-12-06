using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [render-yeni-fizik] The world's magnetic field through a run, for its replay: at each frame the field lines the
    /// physics traces through its magnets, coils and current-carrying cables (each point with the field's strength there)
    /// and the strength over a level plane through them (<see cref="WorldPhysics.MagneticFieldLines"/>,
    /// <see cref="WorldPhysics.MagneticFieldSlice"/>), as the world view draws them live.
    /// </summary>
    public sealed class FieldTrack
    {
        /// <summary>The map's points along each side.</summary>
        public const int MapSize = 32;

        /// <summary>One frame of the field.</summary>
        public sealed class Frame
        {
            /// <summary>Each line's points, x y z after one another (m).</summary>
            public List<float[]> Lines { get; } = new List<float[]>();

            /// <summary>The field's strength at each line's points (T).</summary>
            public List<float[]> Strength { get; } = new List<float[]>();

            /// <summary>The strength over the plane (T), [i + j·<see cref="MapSize"/>] at corner + u·i/(n−1) + v·j/(n−1); empty without one.</summary>
            public float[] Map { get; set; } = Array.Empty<float>();

            /// <summary>The plane: its corner, then its two sides (m), nine numbers; empty without one.</summary>
            public float[] Plane { get; set; } = Array.Empty<float>();

            /// <summary>The strongest field on the map or along the lines (T).</summary>
            public double Peak => Math.Max(Map.Length > 0 ? Map.Max() : 0, Strength.Count > 0 ? Strength.Max(s => s.Length > 0 ? s.Max() : 0) : 0);
        }

        public List<double> Times { get; } = new List<double>();
        public List<Frame> Frames { get; } = new List<Frame>();

        /// <summary>The field of the running world now.</summary>
        public void Add(double time, WorldPhysics physics)
        {
            var frame = new Frame();
            var all = new List<Vec3>();
            foreach (var line in physics.MagneticFieldLines(8, false, 400))
            {
                var xyz = new float[line.Count * 3];
                var b = new float[line.Count];
                for (int k = 0; k < line.Count; k++)
                {
                    xyz[3 * k] = (float)line[k].X;
                    xyz[3 * k + 1] = (float)line[k].Y;
                    xyz[3 * k + 2] = (float)line[k].Z;
                    b[k] = (float)physics.MagneticSourcesAt(line[k]).Length;
                }

                frame.Lines.Add(xyz);
                frame.Strength.Add(b);
                all.AddRange(line);
            }

            if (PlaneThrough(all) is { } plane)
            {
                var grid = physics.MagneticFieldSlice(plane.Corner, plane.U, plane.V, MapSize, MapSize, false);
                var map = new float[MapSize * MapSize];
                for (int i = 0; i < MapSize; i++)
                    for (int j = 0; j < MapSize; j++)
                        map[i + j * MapSize] = (float)grid[i, j].Length;
                frame.Map = map;
                frame.Plane = new[] { plane.Corner, plane.U, plane.V }.SelectMany(p => new[] { (float)p.X, (float)p.Y, (float)p.Z }).ToArray();
            }

            Times.Add(time);
            Frames.Add(frame);
        }

        /// <summary>A level plane at the lines' mean height over their extent, padded by 15 % and a centimetre; null under two points.</summary>
        public static (Vec3 Corner, Vec3 U, Vec3 V)? PlaneThrough(IReadOnlyCollection<Vec3> pts)
        {
            if (pts.Count < 2) return null;
            double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
            double z = pts.Average(p => p.Z), pad = 0.15 * Math.Max(x1 - x0, y1 - y0) + 0.01;
            return (new Vec3(x0 - pad, y0 - pad, z), new Vec3(x1 - x0 + 2 * pad, 0, 0), new Vec3(0, y1 - y0 + 2 * pad, 0));
        }

        /// <summary>The last frame at or before a time (the first before it starts); −1 when there is none.</summary>
        public int FrameAt(double time)
        {
            if (Times.Count == 0) return -1;
            int i = Times.BinarySearch(time);
            if (i < 0) i = ~i - 1;
            return Math.Max(0, Math.Min(Times.Count - 1, i));
        }

        internal void Write(Stream s)
        {
            using var w = new BinaryWriter(s, Encoding.UTF8, true);
            static void Floats(BinaryWriter w, float[] a)
            {
                w.Write(a.Length);
                var bytes = new byte[a.Length * 4];
                Buffer.BlockCopy(a, 0, bytes, 0, bytes.Length);
                w.Write(bytes);
            }

            w.Write(Frames.Count);
            for (int f = 0; f < Frames.Count; f++)
            {
                var fr = Frames[f];
                w.Write(Times[f]);
                w.Write(fr.Lines.Count);
                for (int k = 0; k < fr.Lines.Count; k++)
                {
                    Floats(w, fr.Lines[k]);
                    Floats(w, fr.Strength[k]);
                }

                Floats(w, fr.Map);
                Floats(w, fr.Plane);
            }
        }

        internal static FieldTrack Read(BinaryReader r)
        {
            static float[] Floats(BinaryReader r)
            {
                int n = r.ReadInt32();
                var bytes = r.ReadBytes(n * 4);
                var a = new float[n];
                Buffer.BlockCopy(bytes, 0, a, 0, bytes.Length);
                return a;
            }

            var t = new FieldTrack();
            int frames = r.ReadInt32();
            for (int f = 0; f < frames; f++)
            {
                t.Times.Add(r.ReadDouble());
                var fr = new Frame();
                int lines = r.ReadInt32();
                for (int k = 0; k < lines; k++)
                {
                    fr.Lines.Add(Floats(r));
                    fr.Strength.Add(Floats(r));
                }

                fr.Map = Floats(r);
                fr.Plane = Floats(r);
                t.Frames.Add(fr);
            }

            return t;
        }
    }
}
