using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [e-render-fizik] A part's temperature field over a recording, for the replay: its grid (in its body's frame), where that
    /// frame sits in the object's (a grid point p is at Offset + Turn·p) and each cell's temperature frame by frame (°C).
    /// </summary>
    public sealed class HeatFieldTrack
    {
        public string ObjectId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public HeatGrid Grid { get; set; } = null!;
        public Vec3 Offset { get; set; }
        public Quat Turn { get; set; } = Quat.Identity;

        /// <summary>[analiz-katmanlari-kalan] The part's thermal conductivity (W/m·K), for its heat flux.</summary>
        public double Conductivity { get; set; }
        public List<double> Times { get; } = new List<double>();
        public List<float[]> Frames { get; } = new List<float[]>();

        public void Add(double time, double[] cells)
        {
            var f = new float[cells.Length];
            for (int i = 0; i < cells.Length; i++) f[i] = (float)cells[i];
            Times.Add(time);
            Frames.Add(f);
        }

        /// <summary>The hottest cell over the whole recording (°C).</summary>
        public double Hottest => Frames.Count == 0 ? double.NaN : Frames.Max(f => f.Length > 0 ? f.Max() : float.NaN);

        /// <summary>The coldest cell over the whole recording (°C).</summary>
        public double Coldest => Frames.Count == 0 ? double.NaN : Frames.Min(f => f.Length > 0 ? f.Min() : float.NaN);

        /// <summary>A cell's temperature at a time (°C): linear between the frames around it, the first or last beyond them.</summary>
        public double Cell(int cell, double time)
        {
            if (Frames.Count == 0) return double.NaN;
            int k = Times.BinarySearch(time);
            if (k >= 0) return Frames[k][cell];
            k = ~k;
            if (k == 0) return Frames[0][cell];
            if (k >= Frames.Count) return Frames[^1][cell];
            double a = Times[k - 1], b = Times[k], s = b > a ? (time - a) / (b - a) : 0;
            return Frames[k - 1][cell] + s * (Frames[k][cell] - Frames[k - 1][cell]);
        }

        /// <summary>The temperature at a point of the object (its own frame, m) at a time (°C), between the cells around it.</summary>
        public double At(Vec3 objectLocal, double time)
        {
            var p = Turn.InverseRotate(objectLocal - Offset);
            return Grid.Interpolate(c => Cell(c, time), p);
        }

        /// <summary>A cell's centre in the object's frame (m).</summary>
        public Vec3 CentreInObject(int cell) => Offset + Turn.Rotate(Grid.Centre(cell));
    }
}
