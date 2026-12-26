using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Fluids
{
    /// <summary>A liquid: density, dynamic viscosity and display colour.</summary>
    public sealed class LiquidSpec
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;

        /// <summary>kg/m³ at 20 °C.</summary>
        public double Density { get; init; }

        /// <summary>Pa·s at 20 °C.</summary>
        public double Viscosity { get; init; }

        public string Color { get; init; } = "#3A7BD5";

        /// <summary>Surface tension (N/m), informative.</summary>
        public double SurfaceTension { get; init; } = 0.072;

        public double KinematicViscosity => Viscosity / Density;
    }

    /// <summary>
    /// [fluid] Liquid table, typical values at 20 °C and 1 atm (CRC Handbook of Chemistry and Physics,
    /// 97th ed.; oils and honey vary with grade and moisture, the values are representative).
    /// </summary>
    public static class Liquids
    {
        public static IReadOnlyList<LiquidSpec> All { get; } = new[]
        {
            new LiquidSpec { Id = "water", Name = "Tatlı su", Density = 998.2, Viscosity = 1.002e-3, Color = "#3A86C8", SurfaceTension = 0.0728 },
            new LiquidSpec { Id = "seawater", Name = "Deniz suyu (35 ‰)", Density = 1024.8, Viscosity = 1.08e-3, Color = "#2C6E8F", SurfaceTension = 0.0735 },
            new LiquidSpec { Id = "mercury", Name = "Cıva", Density = 13546, Viscosity = 1.55e-3, Color = "#B8BCC2", SurfaceTension = 0.487 },
            new LiquidSpec { Id = "glycerin", Name = "Gliserin (saf)", Density = 1261, Viscosity = 1.41, Color = "#E8E4C8", SurfaceTension = 0.063 },
            new LiquidSpec { Id = "olive-oil", Name = "Zeytinyağı", Density = 911, Viscosity = 0.084, Color = "#B5A642", SurfaceTension = 0.032 },
            new LiquidSpec { Id = "motor-oil", Name = "Motor yağı (SAE 30)", Density = 875, Viscosity = 0.29, Color = "#7A5A1E", SurfaceTension = 0.031 },
            new LiquidSpec { Id = "ethanol", Name = "Etanol", Density = 789, Viscosity = 1.2e-3, Color = "#D8E8F0", SurfaceTension = 0.0223 },
            new LiquidSpec { Id = "gasoline", Name = "Benzin", Density = 740, Viscosity = 0.6e-3, Color = "#E8D890", SurfaceTension = 0.021 },
            new LiquidSpec { Id = "diesel", Name = "Dizel", Density = 832, Viscosity = 2.5e-3, Color = "#C8B060", SurfaceTension = 0.028 },
            new LiquidSpec { Id = "honey", Name = "Bal", Density = 1420, Viscosity = 10, Color = "#D89A1E", SurfaceTension = 0.05 }
        };

        public static LiquidSpec Water => All[0];

        public static LiquidSpec Find(string? id) =>
            All.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Name, id, StringComparison.OrdinalIgnoreCase)) ?? Water;
    }

    /// <summary>
    /// [fluid] A body of liquid: a level basin (pool, tank, sea patch), a box in its own axes, with a free surface,
    /// optional linear (Airy) waves and a uniform current. Waves: η = A·cos(k·x − ωt) with the full
    /// dispersion relation ω² = g·k·tanh(k·d); water particles move with the deep-water orbital velocity
    /// A·ω·e^(k·z) under the crest. Hydrostatic pressure p = p_surface + ρ·g·depth.
    /// </summary>
    public sealed class WaterBody
    {
        public string Id { get; set; } = "water";
        public LiquidSpec Liquid { get; set; } = Liquids.Water;

        /// <summary>
        /// [su-donuk] Where its own axes stand in the world: the point its bounds are measured from (m) and how far they are turned
        /// about the vertical (°). Its bounds, its waves and its current are in these axes; left as they are, they are the world's.
        /// </summary>
        public double OriginX { get; set; }

        public double OriginY { get; set; }

        public double YawDeg
        {
            get => _yaw;
            set
            {
                _yaw = value;
                var q = Quat.FromAxisAngle(Vec3.UnitZ, value * Math.PI / 180);   // as an object's pose turns it
                var x = q.Rotate(Vec3.UnitX);
                (_cos, _sin) = (x.X, x.Y);
            }
        }

        private double _yaw, _cos = 1, _sin;

        /// <summary>A place in the world, in the basin's own axes.</summary>
        public (double X, double Y) Inside(double x, double y)
        {
            double dx = x - OriginX, dy = y - OriginY;
            return (_cos * dx + _sin * dy, -_sin * dx + _cos * dy);
        }

        /// <summary>A place in the basin's own axes, in the world.</summary>
        public Vec3 InWorld(double x, double y, double z) => new Vec3(OriginX + _cos * x - _sin * y, OriginY + _sin * x + _cos * y, z);

        private Vec3 TurnOut(Vec3 v) => new Vec3(_cos * v.X - _sin * v.Y, _sin * v.X + _cos * v.Y, v.Z);

        /// <summary>Basin bounds (in its own axes, their heights the world's, m). The surface is at <see cref="SurfaceZ"/> (≤ Max.Z).</summary>
        public Vec3 Min { get; set; } = new Vec3(-1, -1, 0);

        public Vec3 Max { get; set; } = new Vec3(1, 1, 0.5);

        public double SurfaceZ { get; set; } = 0.4;

        public double WaveAmplitude { get; set; }
        public double WaveLength { get; set; } = 2.0;

        /// <summary>Direction the waves travel (deg from the basin's own +X).</summary>
        public double WaveDirectionDeg { get; set; }

        public Vec3 Current { get; set; }

        /// <summary>Pressure on the free surface (Pa): the atmosphere at that height.</summary>
        public double SurfacePressure { get; set; } = 101325;

        public double Gravity { get; set; } = 9.81;

        public double Depth => SurfaceZ - Min.Z;

        /// <summary>
        /// [dalga-spektrum] An irregular sea on top of the regular wave: each component a linear wave of its own amplitude,
        /// frequency, wave number, direction and phase, summed (<see cref="SetSea"/>).
        /// </summary>
        public List<WaveComponent> Sea { get; } = new List<WaveComponent>();

        /// <summary>The sea's spectrum ("jonswap", "pm"), significant height Hs (m), peak period Tp (s): what <see cref="SetSea"/> was given.</summary>
        public string SeaSpectrum { get; private set; } = string.Empty;
        public double SeaHs { get; private set; }
        public double SeaTp { get; private set; }

        /// <summary>
        /// [dalga-spektrum] Makes the irregular sea: <paramref name="count"/> waves from a JONSWAP spectrum with peak enhancement
        /// <paramref name="gamma"/> (1: Pierson–Moskowitz), significant height <paramref name="hs"/> (m), peak period
        /// <paramref name="tp"/> (s), travelling toward <paramref name="directionDeg"/>, drawn from <paramref name="seed"/>.
        /// Hs ≤ 0 or Tp ≤ 0 clears it.
        /// </summary>
        public void SetSea(string spectrum, double hs, double tp, double gamma = 3.3, double directionDeg = 0, int count = 64, int seed = 1)
        {
            Sea.Clear();
            SeaSpectrum = string.Empty;
            SeaHs = SeaTp = 0;
            if (!(hs > 0) || !(tp > 0)) return;
            bool pm = string.Equals(spectrum, "pm", StringComparison.OrdinalIgnoreCase) || string.Equals(spectrum, "pierson-moskowitz", StringComparison.OrdinalIgnoreCase);
            Func<double, double> s = pm ? w => WaveSpectrum.PiersonMoskowitz(w, hs, tp) : w => WaveSpectrum.Jonswap(w, hs, tp, gamma);
            Sea.AddRange(WaveSpectrum.Components(s, tp, Math.Max(1, Math.Min(1024, count)), Math.Max(1e-3, Depth), directionDeg, seed, Gravity));
            SeaSpectrum = pm ? "pm" : "jonswap";
            SeaHs = hs;
            SeaTp = tp;
        }

        /// <summary>
        /// [dalga-spektrum] A copy for drawing: its basin, level, liquid, regular wave, current and sea (the components copied),
        /// which a drawing thread may read while the physics carries on with this one.
        /// </summary>
        public WaterBody Snapshot()
        {
            var copy = new WaterBody
            {
                Id = Id, Liquid = Liquid, Min = Min, Max = Max, SurfaceZ = SurfaceZ, WaveAmplitude = WaveAmplitude, WaveLength = WaveLength,
                OriginX = OriginX, OriginY = OriginY, YawDeg = YawDeg,
                WaveDirectionDeg = WaveDirectionDeg, Current = Current, SurfacePressure = SurfacePressure, Gravity = Gravity,
                SeaSpectrum = SeaSpectrum, SeaHs = SeaHs, SeaTp = SeaTp
            };
            copy.Sea.AddRange(Sea);
            return copy;
        }

        /// <summary>[dalga-spektrum] The highest the surface can stand over its level (m): the regular wave's and every sea wave's amplitude.</summary>
        public double MaxElevation
        {
            get
            {
                double a = Math.Max(0, WaveAmplitude);
                foreach (var c in Sea) a += c.Amplitude;
                return a;
            }
        }

        /// <summary>[dalga-spektrum] The shortest wave on it (m): the regular one's length, the sea's shortest; infinite on a still pool.</summary>
        public double ShortestWave
        {
            get
            {
                double l = WaveAmplitude > 0 ? WaveLength : double.PositiveInfinity;
                foreach (var c in Sea) l = Math.Min(l, 2 * Math.PI / c.K);
                return l;
            }
        }

        public double WaveNumber => 2 * Math.PI / Math.Max(1e-3, WaveLength);

        public double WaveFrequency
        {
            get
            {
                double k = WaveNumber;
                return Math.Sqrt(Gravity * k * Math.Tanh(k * Math.Max(1e-3, Depth)));
            }
        }

        public bool ContainsXY(double x, double y)
        {
            (x, y) = Inside(x, y);
            return x >= Min.X && x <= Max.X && y >= Min.Y && y <= Max.Y;
        }

        /// <summary>How many waves are on it: the regular one and the sea's.</summary>
        private int Waves => Sea.Count + (WaveAmplitude > 0 ? 1 : 0);

        /// <summary>
        /// One of its waves at a place of its own axes: how high it is, its wave number, its frequency in the water, its way, and its phase
        /// there and then. [dalga-ivmesi] The current carries the waves with it, as it carries everything: seen from a raft adrift the
        /// waves are those of still water.
        /// </summary>
        private (double A, double K, double Omega, double Cos, double Sin, double Phase) Wave(int i, double x, double y, double t)
        {
            (x, y) = (x - Current.X * t, y - Current.Y * t);
            if (i < Sea.Count)
            {
                var c = Sea[i];   // [dalga-spektrum]
                return (c.Amplitude, c.K, c.Omega, c.Cos, c.Sin, c.K * (x * c.Cos + y * c.Sin) - c.Omega * t + c.Phase);
            }

            double way = WaveDirectionDeg * Math.PI / 180, cos = Math.Cos(way), sin = Math.Sin(way), k = WaveNumber, w = WaveFrequency;
            return (WaveAmplitude, k, w, cos, sin, k * (x * cos + y * sin) - w * t);
        }

        /// <summary>
        /// [dalga-ivmesi] A wave's orbit at a height, over its height at the surface: along its way cosh k(z+d)/sinh kd, up sinh k(z+d)/sinh kd,
        /// its pressure cosh k(z+d)/cosh kd (z from the mean level, not over it: linear waves). Deep under it all are e^kz; over a
        /// near bed the water only goes to and fro.
        /// </summary>
        private (double Along, double Up, double Pressure) Orbit(double k, double height)
        {
            double d = Math.Max(1e-3, Depth), z = Math.Max(-d, Math.Min(0, height - SurfaceZ));
            double fall = Math.Exp(k * z), low = Math.Exp(-2 * k * (z + d)), bed = Math.Exp(-2 * k * d);
            return (fall * (1 + low) / (1 - bed), fall * (1 - low) / (1 - bed), fall * (1 + low) / (1 + bed));
        }

        /// <summary>Free-surface height at a point and time.</summary>
        public double SurfaceAt(double x, double y, double t)
        {
            double z = SurfaceZ;
            (x, y) = Inside(x, y);
            for (int i = 0; i < Waves; i++)
            {
                var w = Wave(i, x, y, t);
                z += w.A * Math.Cos(w.Phase);
            }

            return z;
        }

        /// <summary>Surface normal (up) at a point and time.</summary>
        public Vec3 NormalAt(double x, double y, double t)
        {
            // the surface's slope: ∂η/∂x and ∂η/∂y, summed over its waves
            double gx = 0, gy = 0;
            (x, y) = Inside(x, y);
            for (int i = 0; i < Waves; i++)
            {
                var w = Wave(i, x, y, t);
                double s = -w.A * w.K * Math.Sin(w.Phase);
                gx += s * w.Cos;
                gy += s * w.Sin;
            }

            return gx == 0 && gy == 0 ? Vec3.UnitZ : TurnOut(new Vec3(-gx, -gy, 1)).Normalized();
        }

        /// <summary>Velocity of the water at a point (current + wave orbital motion).</summary>
        public Vec3 VelocityAt(Vec3 p, double t)
        {
            var v = Current;
            var (x, y) = Inside(p.X, p.Y);
            for (int i = 0; i < Waves; i++)
            {
                var w = Wave(i, x, y, t);
                var o = Orbit(w.K, p.Z);
                double speed = w.A * w.Omega, along = speed * o.Along * Math.Cos(w.Phase);
                v += new Vec3(along * w.Cos, along * w.Sin, speed * o.Up * Math.Sin(w.Phase));
            }

            return TurnOut(v);
        }

        /// <summary>[dalga-ivmesi] How the water at a point is speeding up in its waves (m/s²), as what drifts with its current meets it; none in still water or in a current alone.</summary>
        public Vec3 AccelerationAt(Vec3 p, double t)
        {
            if (Waves == 0) return Vec3.Zero;
            var a = Vec3.Zero;
            var (x, y) = Inside(p.X, p.Y);
            for (int i = 0; i < Waves; i++)
            {
                var w = Wave(i, x, y, t);
                var o = Orbit(w.K, p.Z);
                double most = w.A * w.Omega * w.Omega, along = most * o.Along * Math.Sin(w.Phase);
                a += new Vec3(along * w.Cos, along * w.Sin, -most * o.Up * Math.Cos(w.Phase));
            }

            return TurnOut(a);
        }

        /// <summary>
        /// Absolute pressure at a point (Pa): the surface pressure, plus ρ·g·depth below the surface. [dalga-ivmesi] A wave's share of it dies
        /// out with depth as its orbit does: at half its length down a wave is no longer felt.
        /// </summary>
        public double PressureAt(Vec3 p, double t)
        {
            if (!(SurfaceAt(p.X, p.Y, t) > p.Z) || !ContainsXY(p.X, p.Y) || p.Z < Min.Z) return SurfacePressure;
            double head = SurfaceZ - p.Z;
            var (x, y) = Inside(p.X, p.Y);
            for (int i = 0; i < Waves; i++)
            {
                var w = Wave(i, x, y, t);
                head += w.A * Math.Cos(w.Phase) * Orbit(w.K, p.Z).Pressure;
            }

            return SurfacePressure + Liquid.Density * Gravity * Math.Max(0, head);
        }
    }
}
