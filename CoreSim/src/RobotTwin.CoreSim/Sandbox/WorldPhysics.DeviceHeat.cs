using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [render-isi] What a render asks of the world's heat beside the parts' temperatures: what each device on a board turns into
    /// heat, and the heat alone carried on after the run with every loss at its last second's mean. A render used to keep a heat
    /// model of its own, and it had none of what this one was put right for: every powered part was a solid block of ABS its
    /// bounding box's size, a source's output was its heat (a drone's battery read 1500 °C, here 26).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>How long back the heat carried on after a run looks (s): its devices switch and turn many times in it.</summary>
        private const double HeldHeatWindow = 1;

        private bool _keepHeat;

        private sealed class HeldHeat
        {
            public double Power, Time;
            public double[]? Cells;
        }

        private readonly Dictionary<ThermalNode, HeldHeat> _heldHeat = new Dictionary<ThermalNode, HeldHeat>();

        /// <summary>Keeps from here on each part's mean heat (<see cref="HeatOn"/>) and what each device of a board loses (<see cref="TakeDeviceHeat"/>).</summary>
        internal void KeepHeat()
        {
            _keepHeat = true;
            foreach (var n in _thermalNodes)
                if (n.Item?.Object.Kind == WorldObjectKind.Board) n.DeviceJ ??= new Dictionary<AnalogDevice, double>();
        }

        /// <summary>Whether a part makes or could make heat of its own: it has devices of the circuit in it.</summary>
        internal bool HasDevices(string objectId) => _thermal.TryGetValue(objectId, out var n) && n.Devices.Count > 0;

        /// <summary>Whether a part has nodes inside it hotter than its outside (a motor's winding and can).</summary>
        internal bool HasInside(string objectId) => _thermal.TryGetValue(objectId, out var n) && _motorThermal.Exists(m => m.Mount == n);

        /// <summary>The hottest of a part's nodes (a motor's winding), °C.</summary>
        internal double HottestOf(string objectId) => _thermal.ContainsKey(objectId) ? PartTemperatures(objectId).Max(p => p.T) : _ambient;

        /// <summary>The designators of a board's parts whose devices can lose power.</summary>
        internal IReadOnlyList<string> HeatedParts(string boardId) => !_thermal.TryGetValue(boardId, out var n)
            ? (IReadOnlyList<string>)Array.Empty<string>()
            : n.Devices.Where(d => !(d is VoltageSource || d is CurrentSource || d is BenchSupply)).Select(DesignatorOf).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>What each part of a board turned into heat since it was last asked (J), by designator.</summary>
        internal Dictionary<string, double> TakeDeviceHeat(string boardId)
        {
            var by = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (!_thermal.TryGetValue(boardId, out var n) || n.DeviceJ == null) return by;
            foreach (var kv in n.DeviceJ)
            {
                string r = DesignatorOf(kv.Key);
                by[r] = (by.TryGetValue(r, out double j) ? j : 0) + kv.Value;
            }

            n.DeviceJ.Clear();
            return by;
        }

        /// <summary>A device's part on its board ("O3/U1" → U1).</summary>
        private string DesignatorOf(AnalogDevice d)
        {
            string id = _circuit?.Compiled.PartOf(d) ?? d.Id;
            int slash = id.LastIndexOf('/');
            return slash >= 0 ? id.Substring(slash + 1) : string.Empty;
        }

        /// <summary>Each node's heat over the thermal step, into its mean over the last second.</summary>
        private void HoldHeat(double h)
        {
            foreach (var n in _thermalNodes)
            {
                if (!_heldHeat.TryGetValue(n, out var held)) _heldHeat[n] = held = new HeldHeat();
                held.Time += h;
                double a = Math.Min(1, h / Math.Min(held.Time, HeldHeatWindow));
                held.Power += a * (n.Power - held.Power);
                if (n.Field == null) continue;
                held.Cells ??= new double[n.Field.Count];
                for (int c = 0; c < held.Cells.Length; c++) held.Cells[c] += a * (n.Field.Local[c] - held.Cells[c]);
            }
        }

        /// <summary>
        /// The world's heat alone for <paramref name="seconds"/> more, as after a long run of the same: nothing moves, every part
        /// goes on losing what it lost on average over the run's last second, and it warms, conducts, radiates and is cooled by
        /// the air as in the run. Call <see cref="KeepHeat"/> before the run.
        /// </summary>
        internal void HeatOn(double seconds)
        {
            if (_thermalNodes.Count == 0 || !(seconds > 0)) return;
            int steps = (int)Math.Max(1, Math.Min(20, Math.Ceiling(seconds / (2 * ThermalStep))));
            double h = seconds / steps;
            for (int k = 0; k < steps; k++)
            {
                foreach (var n in _thermalNodes)
                {
                    _heldHeat.TryGetValue(n, out var held);
                    n.Power = held?.Power ?? 0;
                    if (n.Field == null) continue;
                    if (held?.Cells != null) Array.Copy(held.Cells, n.Field.Local, n.Field.Count);
                    else Array.Clear(n.Field.Local, 0, n.Field.Count);
                }

                SolveHeat(h);
            }
        }

        /// <summary>The liquid of the open water at a point (water where none is named).</summary>
        private LiquidKind OpenLiquidAt(Vec3 at)
        {
            foreach (var w in _waters)
                if (w.Body.ContainsXY(at.X, at.Y) && at.Z >= w.Body.Min.Z && at.Z <= w.Body.SurfaceAt(at.X, at.Y, Scene.Time)) return LiquidKind.Find(w.Object.Parameters[WaterKey]);
            return LiquidKind.Water;
        }

        /// <summary>
        /// [acik-su-isi] A small part's convection coefficient in a liquid (W/m²K), by the correlations the air's comes from
        /// (<see cref="SolidConvection"/>): Churchill and Chu's natural convection, its buoyancy the liquid's own change of density
        /// between the part and the room, and Churchill and Bernstein's of a flow past it, with the liquid's properties at the film
        /// temperature. A Ø8.5 mm motor 20 K over still water: about 800.
        /// </summary>
        internal static double WaterConvection(LiquidKind kind, double across, double surfaceC, double waterC, double speed)
        {
            double hot = Math.Min(surfaceC, kind.BoilingPointAt(101325)), tf = (hot + waterC) / 2, d = Math.Max(1e-4, across);
            double k = kind.SpecificHeat > 3500 ? 0.5706 + 1.756e-3 * tf - 6.46e-6 * tf * tf : 0.16;   // water; an oil or an alcohol about a quarter of it
            double rho = kind.DensityAt(tf), nu = kind.ViscosityAt(tf) / rho, alpha = k / (rho * kind.SpecificHeat), pr = nu / alpha;
            double ra = 9.81 * Math.Abs(kind.DensityAt(hot) - kind.DensityAt(waterC)) / rho * d * d * d / (nu * alpha);
            double root = 0.6 + 0.387 * Math.Pow(ra, 1.0 / 6) / Math.Pow(1 + Math.Pow(0.559 / pr, 9.0 / 16), 8.0 / 27), natural = root * root;
            double re = Math.Max(0, speed) * d / nu;
            double forced = re > 0
                ? 0.3 + 0.62 * Math.Sqrt(re) * Math.Cbrt(pr) / Math.Pow(1 + Math.Pow(0.4 / pr, 2.0 / 3), 0.25) * Math.Pow(1 + Math.Pow(re / 282000, 5.0 / 8), 0.8)
                : 0;
            return Math.Cbrt(natural * natural * natural + forced * forced * forced) * k / d;
        }

        /// <summary>What a part's temperature answers to: its heat capacity (J/K), its surface (m²), its conductance to the room now (W/K) and what of it still air alone would give (W/m²K, convection only).</summary>
        internal (double Capacity, double Area, double ToRoom, double StillAir)? HeatPathOf(string objectId)
        {
            if (!_thermal.TryGetValue(objectId, out var n)) return null;
            double tk = n.T + 273.15, ta = _ambient + 273.15, hr = n.Material.Emissivity * 5.670374419e-8 * (tk * tk + ta * ta) * (tk + ta);
            return (n.Capacity, n.Area, n.GAmbient + n.GRated, n.Area > 0 ? Math.Max(0, n.GStill / n.Area - hr) : 0);
        }
    }
}
