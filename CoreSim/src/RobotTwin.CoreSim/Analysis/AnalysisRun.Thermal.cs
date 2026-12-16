using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Thermal;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    public static partial class AnalysisRun
    {
        /// <summary>The least mean heat a part is given for when none is named (W).</summary>
        private const double ThermalFrom = 0.001;

        /// <summary>
        /// [render-isi] How hot the parts the circuit heats became. The temperatures are the world's own (its heat network: each
        /// part's heat capacity and surface, its devices' losses, a motor's winding and can, what it stands on and is fastened
        /// to, its radiation and the air), read from the recording; with <see cref="AnalysisSettings.ThermalExtend"/> the same
        /// network goes on alone after it, every part losing its last second's mean. A part is one temperature, for what is inside
        /// a ready part is not known; a board is mapped: its parts' own losses over their own footprints, spread by its copper
        /// (<see cref="BoardCopper"/>) about the board's temperature in the world.
        /// </summary>
        public static List<ThermalResult> Thermal(WorldDocument world, PhysicsScene? scene, AnalysisResult result, AnalysisSettings s,
            CancellationToken cancel, Action<string, double>? progress = null, WorldPhysics? physics = null)
        {
            var store = result.Channels;
            double recorded = store.Duration, total = recorded + Math.Max(0, s.ThermalExtend), start = store.Count > 0 ? store.Time(0) : 0;
            var ids = (s.ThermalObjects.Count > 0 ? s.ThermalObjects : world.Objects.Select(o => o.Id))
                .Select(id => (Id: id, Heat: store.Find("pose/" + id + "/heat"), Temp: store.Find("pose/" + id + "/temp")))
                .Where(x => x.Temp != null && (s.ThermalObjects.Count > 0 || x.Heat != null))
                .Select(x => (x.Id, x.Heat, Temp: x.Temp!, Tail: x.Heat != null ? MeanTail(x.Heat, store) : 0))
                .Where(x => s.ThermalObjects.Count > 0 || x.Tail > ThermalFrom || x.Heat != null && Most(x.Heat) > ThermalFrom)
                .OrderByDescending(x => x.Tail).ToList();
            if (ids.Count == 0 || total <= 0 || physics == null) return new List<ThermalResult>();

            int frames = Math.Max(2, s.ThermalFrames);
            int steps = Math.Min(4000, Math.Max(frames * 4, (int)Math.Ceiling(total / 0.05)));
            double dt = total / steps;
            var parts = new List<PartHeat>();
            foreach (var (id, heat, temp, tail) in ids)
                if (world.Find(id) is { } o) parts.Add(new PartHeat(world, o, PartOf(world, scene, id, physics), heat, temp, tail, result, s, physics, total));

            for (int k = 0; k <= steps; k++)
            {
                if (cancel.IsCancellationRequested) break;
                double t = k * dt;
                bool after = t > recorded + 1e-9;
                if (after) physics.HeatOn(Math.Min(dt, t - recorded));
                int i = SampleAt(store, t);
                foreach (var p in parts)
                {
                    if (k == 0) p.Begin(i);
                    else p.Step(i, after, t, dt, cancel);
                    if (k % Math.Max(1, steps / frames) == 0 || k == steps) p.Frame(t);
                }

                if ((k & 15) == 0) progress?.Invoke("Isı", (double)k / steps);
            }

            foreach (var p in parts) p.End();
            return parts.Select(p => p.Result).ToList();
        }

        private static double Most(Channel c)
        {
            double most = 0;
            for (int i = 0; i < c.Count; i++)
                if (double.IsFinite(c[i])) most = Math.Max(most, c[i]);
            return most;
        }

        private static double MeanTail(Channel c, ChannelStore store)
        {
            if (c.Count == 0) return 0;
            double t1 = store.Time(c.Count - 1);
            double sum = 0;
            int n = 0;
            for (int i = c.Count - 1; i >= 0 && store.Time(i) >= t1 - 1.0; i--)
            {
                if (!double.IsFinite(c[i])) continue;
                sum += Math.Abs(c[i]);
                n++;
            }

            return n > 0 ? sum / n : 0;
        }

        /// <summary>One part's heat through the run.</summary>
        private sealed class PartHeat
        {
            private readonly WorldObject _o;
            private readonly WorldPhysics _physics;
            private readonly Channel? _heat, _inside;
            private readonly Channel _temp;
            private readonly double _ambient, _tail;
            private readonly double _forced, _still;   // W/m²K the air solved by the render gives it, and the still air's asked for (0: the part's own)
            private readonly ThermalGrid? _grid;
            private readonly List<(Channel Heat, Vec3 Min, Vec3 Max, double Tail)> _sources = new List<(Channel, Vec3, Vec3, double)>();
            private double _off;       // K: how far the render's own air takes it from the run's temperature
            private double _now, _hot;   // °C
            private double _power;

            public ThermalResult Result { get; }

            public PartHeat(WorldDocument world, WorldObject o, PartGeometry? part, Channel? heat, Channel temp, double tail, AnalysisResult r, AnalysisSettings s, WorldPhysics physics, double total)
            {
                (_o, _physics, _heat, _temp, _tail) = (o, physics, heat, temp, tail);
                _inside = r.Channels.Find("pose/" + o.Id + "/temp-inside");
                _ambient = world.Environment.AmbientC;
                _forced = r.FlowConvection.TryGetValue(o.Id, out double flow) ? flow : 0;
                _still = s.ConvectionH;
                var board = world.FindDesign(o.DesignId)?.Package.Schematic.Board;
                double sx = board != null ? board.Width / 1000 : part != null ? 2 * part.Size.X : Math.Max(o.SizeX, 0.01);
                double sy = board != null ? board.Height / 1000 : part != null ? 2 * part.Size.Y : Math.Max(o.SizeY, 0.01);
                double sz = board != null ? Math.Max(0.2, board.Stackup.Thickness) / 1000 : part != null ? Math.Max(0.001, 2 * part.Size.Z) : Math.Max(o.SizeZ, 0.001);
                int nx = 2, ny = 2;
                if (board != null)
                {
                    double cell = Math.Max(s.ThermalCell, Math.Max(sx, sy) / 120);
                    (nx, ny) = (Math.Max(2, (int)Math.Ceiling(sx / cell)), Math.Max(2, (int)Math.Ceiling(sy / cell)));
                    _grid = Board(board, nx, ny, sx, sy, sz, r);
                }

                bool isBoard = board != null || o.Kind == WorldObjectKind.Board;
                Result = new ThermalResult
                {
                    ObjectId = o.Id, Name = o.Name, BodyOffset = part == null ? Vec3.Zero : part.BodyOffset + (part.Shape == "shell" ? part.BodyTurn.Rotate((part.Solid.Bounds.Min + part.Solid.Bounds.Max) * 0.5) : Vec3.Zero), BodyTurn = part?.BodyTurn ?? Quat.Identity,
                    Kind = isBoard ? "board" : "part", Nx = nx, Ny = ny, Nz = 1, Dx = sx / nx, Dy = sy / ny, Dz = sz, Origin = Vec3.Zero,
                    // the ABS of a placed part is a placeholder, not what it is made of
                    Material = isBoard ? "FR-4" : o.Kind == WorldObjectKind.Component && string.Equals(o.Material, "ABS", StringComparison.OrdinalIgnoreCase) ? string.Empty : o.Material
                };
                if (board == null && _tail > ThermalFrom) Result.Sources.Add((o.Name, sx / 2, sy / 2));
                if (board != null)
                    foreach (var c in board.Components)
                        if (_sources.Exists(x => x.Tail > ThermalFrom && x.Heat.Name.EndsWith("/" + c.RefDes, StringComparison.OrdinalIgnoreCase)))
                            Result.Sources.Add((c.RefDes, c.X / 1000, sy - c.Y / 1000));
            }

            /// <summary>The board's grid: its laminate and copper, its parts over their own footprints, its faces' conductance to the room.</summary>
            private ThermalGrid Board(Pcb.BoardDocument board, int nx, int ny, double sx, double sy, double sz, AnalysisResult r)
            {
                var edge = board.OutlinePolygon(0.05);
                double dx = sx / nx, dy = sy / ny;
                var grid = new ThermalGrid(nx, ny, 1, dx, dy, sz, Vec3.Zero, (i, j, _) => Pcb.Polygon.Winding(edge, (i + 0.5) * dx * 1000, (sy - (j + 0.5) * dy) * 1000) != 0)
                {
                    AmbientC = _ambient, Radiation = false   // its radiation is in the conductance the world's board has
                };
                if (grid.SolidCells == 0) grid = new ThermalGrid(nx, ny, 1, dx, dy, sz, Vec3.Zero) { AmbientC = _ambient, Radiation = false };
                var k = BoardCopper.Conductivity(board, nx, ny);
                double held = (_physics.HeatPathOf(_o.Id)?.Capacity ?? 1850 * 1100 * sx * sy * sz) / (grid.SolidCells * dx * dy * sz);
                grid.SetMaterial(BoardCopper.LaminateK, held);
                for (int c = 0; c < k.Length; c++) grid.Kx[c] = grid.Ky[c] = k[c];
                foreach (var channel in r.Channels.Channels)
                {
                    string head = "pose/" + _o.Id + "/heat/";
                    if (!channel.Name.StartsWith(head, StringComparison.OrdinalIgnoreCase)) continue;
                    var comp = board.Components.FirstOrDefault(x => string.Equals(x.RefDes, channel.Name.Substring(head.Length), StringComparison.OrdinalIgnoreCase));
                    Vec3 min = Vec3.Zero, max = new Vec3(sx, sy, sz);   // a part that is not on the board's layout: all over it
                    if (comp != null)
                    {
                        var (x0, y0, x1, y1) = Pcb.FootprintLibrary.Get(comp.FootprintId) is { } fp ? comp.Courtyard(fp) : (comp.X - 2.5, comp.Y - 2.5, comp.X + 2.5, comp.Y + 2.5);
                        min = new Vec3(x0 / 1000, sy - y1 / 1000, 0);
                        max = new Vec3(x1 / 1000, sy - y0 / 1000, sz);
                    }

                    _sources.Add((channel, min, max, MeanTail(channel, r.Channels)));
                }

                return grid;
            }

            public void Begin(int sample)
            {
                _now = At(_temp, sample, _ambient);
                _hot = _inside != null ? At(_inside, sample, _now) : _now;
                _power = At(_heat, sample, 0);
                _grid?.SetUniformTemperature(_now);
                Note(0);
            }

            private static double At(Channel? c, int i, double otherwise) => c != null && i >= 0 && i < c.Count && double.IsFinite(c[i]) ? c[i] : otherwise;

            public void Step(int sample, bool after, double t, double dt, CancellationToken cancel)
            {
                double run = after ? _physics.TemperatureOf(_o.Id) : At(_temp, sample, _ambient);
                double inside = after ? _physics.HottestOf(_o.Id) : _inside != null ? At(_inside, sample, run) : run;
                _power = after ? _tail : At(_heat, sample, 0);
                var path = _physics.HeatPathOf(_o.Id);
                // [cht] the air the render solved round it, or the still air asked for, in place of the run's own convection:
                // what it takes more (or less) than that, C·dδ/dt = −G·δ − ΔG·(T − T_room)
                if (path is { } p && (_forced > 0 || _still > 0))
                {
                    double was = p.StillAir, still = _still > 0 ? _still : p.StillAir;
                    double more = (Math.Cbrt(_forced * _forced * _forced + still * still * still) - was) * p.Area;
                    _off = (p.Capacity / dt * _off - more * (run - _ambient)) / (p.Capacity / dt + Math.Max(1e-6, p.ToRoom + more));
                }

                _now = run + _off;
                _hot = Math.Max(_now, inside + _off);
                if (_grid != null)
                {
                    _grid.ClearSources();
                    foreach (var (heat, min, max, tail) in _sources)
                    {
                        double w = after ? tail : At(heat, sample, 0);
                        if (w > 0) _grid.AddSource(min, max, w);
                    }

                    if (path is { Area: > 0 } q) _grid.H = q.ToRoom / q.Area;
                    _grid.Step(dt, cancel);
                    _grid.Shift(_now - _grid.MeanTemperature());   // about the board's own temperature in the world, which its mounts, its neighbours and the air have a share in
                    _hot = _grid.MaxTemperature();
                }

                Note(t);
            }

            private void Note(double t) => Result.History.Add((t, _hot, _now, _power));

            public void Frame(double t)
            {
                Result.Times.Add(t);
                if (_grid != null) Result.Frames.Add(_grid.Snapshot());
                else Result.Frames.Add(Enumerable.Repeat((float)_now, Result.Nx * Result.Ny).ToArray());
            }

            public void End()
            {
                string cooled = string.Empty;
                if (_forced > 0 || _still > 0)
                {
                    double still = _still > 0 ? _still : _physics.HeatPathOf(_o.Id)?.StillAir ?? 0;
                    cooled = $", h = {Math.Cbrt(_forced * _forced * _forced + still * still * still):0} W/m²K" + (_forced > 0 ? $" (akıştan {_forced:0})" : string.Empty);
                }

                if (_grid != null)
                    Result.Notes.Add($"{Result.Nx}×{Result.Ny} hücre ({Result.Dx * 1000:0.#}×{Result.Dy * 1000:0.#} mm), bakırıyla iletkenliği {_grid.Kx.Min():0.#}–{_grid.Kx.Max():0.#} W/m·K, ortalaması kartın dünyadaki sıcaklığı{cooled}, ortam {_ambient:0} °C.");
                else Result.Notes.Add($"Sıcaklığı dünyanın ısı hesabından: ısı sığası {_physics.HeatPathOf(_o.Id)?.Capacity ?? double.NaN:0.#} J/K{cooled}, ortam {_ambient:0} °C.");
                if (_inside != null) Result.Notes.Add($"En yüksek sıcaklık parçanın içindedir: {string.Join(", ", _physics.PartTemperatures(_o.Id).Select(x => $"{x.Label} {x.T:0.#} °C"))}.");
            }
        }
    }
}
