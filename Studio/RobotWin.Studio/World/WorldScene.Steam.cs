using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Render;

namespace RobotWin.Studio.World
{
    // [buhar-hacim] Steam as the GPU renderer draws it: the solved air (the live run's, or a replay's recorded one) as a volume
    // that light goes through, and the puffs outside it as one more. The physics takes the air on 20 times a second: the picture
    // goes from one step to the next in between. The volumes are made off the interface's thread, the live ones a step behind,
    // a replay's ahead of its time.
    public sealed partial class WorldScene
    {
        private sealed class ShownAir
        {
            public readonly Medium Medium = new Medium();
            public double Taken = double.NaN;             // the step last taken to be made
            public Task<Medium.Texels?>? Making;
            public double BeforeTime, NowTime;
            public readonly Stopwatch Since = Stopwatch.StartNew();
            public double Interval = 0.05;
            public readonly Queue<Medium.Texels> Spent = new Queue<Medium.Texels>();   // shown no more: the next ones are made in them
        }

        private readonly List<ShownAir> _airs = new List<ShownAir>();
        private readonly ModelVisual3D _steamVisual = new ModelVisual3D();

        // a replay's volumes as they are needed: the frame's own, and those the next few will ask for
        private readonly Dictionary<object, Task<Medium.Texels?>> _steamMade = new Dictionary<object, Task<Medium.Texels?>>();
        private readonly List<object> _steamOrder = new List<object>();
        private string _steamLook = string.Empty;

        /// <summary>[buhar-hacim] Whether the GPU renderer draws the scene, steam too; WPF's own drawing shows the puffs.</summary>
        private bool SteamAsVolume => Shell.AppSettings.Current.Renderer3D != "wpf" && _gpu?.Failed != true;

        private Vec3 ToSun
        {
            get
            {
                var d = _sunLight?.Direction ?? new Vector3D(0.4, 0.5, -0.75);
                return new Vec3(-d.X, -d.Y, -d.Z);
            }
        }

        /// <summary>
        /// The colours the air is drawn in under the thermal camera and in the density view, from its vapour, mist (kg/m³) and
        /// temperature; null when it is drawn as steam. (They are read on another thread: what they need is taken here.)
        /// </summary>
        private Func<float, float, float, (float R, float G, float B, float Extinction)>? SteamColours(string species, out string look)
        {
            double ambient = World!.Environment.AmbientC;
            double saturated = Math.Max(1e-6, (LiquidKind.Find(species) ?? LiquidKind.Water).VapourDensity(ambient));
            const double across = 0.06;   // a puff's width: as dense over it as its vapour was drawn before
            static float Linear(byte c) => (float)Math.Pow(c / 255.0, 2.2);
            (float, float, float, float) Seen(Color c, double cover) => (Linear(c.R), Linear(c.G), Linear(c.B), (float)(-Math.Log(1 - Math.Min(0.95, Math.Max(0, cover))) / across));
            double Cover(double vapour) => vapour / saturated < 0.01 ? 0 : Math.Min(0.35, 0.04 + 0.08 * Math.Log(1 + vapour / saturated));
            if (ThermalCamera)
            {
                double low = _thermalLow, high = _thermalHigh;
                look = FormattableString.Invariant($"thermal {Math.Round(low, 1)} {Math.Round(high, 1)}");
                return (v, m, t) =>
                {
                    double cover = Math.Max(Cover(v), 1 - Math.Exp(-SteamVolume.ExtinctionOf(m) * across));
                    return cover < 0.01 ? default : Seen(Iron(Math.Clamp((t - low) / Math.Max(1e-6, high - low), 0.002, 0.998)), cover);
                };
            }

            if (_showVapourDensity)
            {
                var scale = _vapourDensityColour;
                var own = VapourColour(species);
                look = "density " + species + (scale != null ? " " + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(scale) : "");
                return (v, m, t) => Cover(v) is var cover && cover < 0.01 ? default : Seen(scale?.Invoke(v) ?? own, cover);
            }

            look = "steam";
            return null;
        }

        /// <summary>Takes the steam to show now; true when the volume pass draws it (the puffs are then not drawn as spheres).</summary>
        private bool TakeSteam(bool now)
        {
            if (!SteamAsVolume)
            {
                if (_airs.Count > 0) ClearSteam();
                return false;
            }

            var densest = new Dictionary<string, double>();
            void Dense(string species, double v) => densest[species] = Math.Max(densest.TryGetValue(species, out double d) ? d : 0, v);
            double ambient = World!.Environment.AmbientC;
            var sun = ToSun;
            if (Playback is { } pb)
            {
                var track = pb.VapourTrack;
                int f = track?.FrameAt(pb.Time + 1e-9) ?? -1;
                if (track == null || f < 0)
                {
                    ClearSteam();
                    return true;
                }

                int next = Math.Min(f + 1, track.Frames.Count - 1);
                var (a, b) = (Ready(track, f), Ready(track, next));
                for (int q = next + 1; q <= Math.Min(next + 3, track.Frames.Count - 1); q++) Ready(track, q);
                double blend = next > f ? Math.Clamp((pb.Time - track.Times[f]) / Math.Max(1e-9, track.Times[next] - track.Times[f]), 0, 1) : 0;
                int many = Math.Max(a.Count, b.Count);
                Keep(many);
                for (int k = 0; k < many; k++)
                {
                    // (asked for ahead: it is there unless the replay has just jumped)
                    var m = _airs[k].Medium;
                    (m.Before, m.Now) = (k < a.Count ? a[k].GetAwaiter().GetResult() : null, k < b.Count ? b[k].GetAwaiter().GetResult() : null);
                    (m.Blend, m.Time) = (blend, pb.Time);
                }

                if (_showVapourDensity)
                    foreach (var p in track.Frames[f]) Dense(p.Species, p.VapourDensity);
                ShowSteam(densest);
                return true;

                List<Task<Medium.Texels?>> Ready(VapourTrack t, int frame)
                {
                    var list = new List<Task<Medium.Texels?>>();
                    foreach (var air in t.SteamAt(frame))
                    {
                        var colours = SteamColours(air.Species, out string look);
                        list.Add(Made(air, look, () => SteamVolume.Of(air.View(), sun, colours)));
                    }

                    int solved = frame < t.Solved.Count ? t.Solved[frame] : 0;
                    var puffs = t.Frames[frame];
                    foreach (var group in puffs.Skip(solved).GroupBy(p => p.Species))
                    {
                        var colours = SteamColours(group.Key, out string look);
                        var own = group.Select(p => new SteamFrame.Puff(p.Position, p.Radius, p.MistDensity, p.VapourDensity, p.Temperature)).ToList();
                        list.Add(Made((puffs, group.Key), look, () => SteamFrame.FromPuffs(own, ambient, t.Times[frame], group.Key) is { } view ? SteamVolume.Of(view, sun, colours) : null));
                    }

                    return list;
                }
            }

            var physics = Session != null && Session.State != Simulation.SimState.Stopped ? Session.Physics : null;
            if (physics == null)
            {
                ClearSteam();
                return true;
            }

            // the live run: each air's last step, made beside the interface; and the puffs outside as one more
            var due = new List<(double Time, Func<SteamVolume?, SteamVolume?> Make)>();
            foreach (var air in physics.Steam)
            {
                var colours = SteamColours(air.Species, out string look);
                due.Add((air.Time + look.GetHashCode() % 1000 * 1e6, spent => SteamVolume.Of(air, sun, colours, spent)));
                if (_showVapourDensity) Dense(air.Species, air.Vapour.Max());
            }

            var loose = physics.Vapour.Skip(physics.SolvedVapour).ToList();
            foreach (var group in loose.GroupBy(p => p.Species))
            {
                var colours = SteamColours(group.Key, out string look);
                if (colours == null && group.All(p => p.Mist <= 0)) continue;
                double at = Math.Floor(physics.Scene.Time / 0.05) * 0.05;
                var own = group.Select(p => new SteamFrame.Puff(p.Position, p.Radius, p.MistDensity, p.VapourDensity, p.Temperature)).ToList();
                due.Add((at + look.GetHashCode() % 1000 * 1e6, spent => SteamFrame.FromPuffs(own, ambient, at, group.Key) is { } view ? SteamVolume.Of(view, sun, colours, spent) : null));
                if (_showVapourDensity) Dense(group.Key, group.Max(p => p.VapourDensity));
            }

            Keep(due.Count);
            for (int k = 0; k < due.Count; k++)
            {
                var s = _airs[k];
                if (s.Making is { IsCompleted: true } done)
                {
                    s.Making = null;
                    var made = done.IsCompletedSuccessfully ? done.Result : null;
                    Land(s, made);
                }

                if (s.Making == null && s.Taken != due[k].Time)
                {
                    s.Taken = due[k].Time;
                    var make = due[k].Make;
                    // (three steps after it was last shown no picture is drawn from it any more)
                    var spent = s.Spent.Count > 3 ? s.Spent.Dequeue() : null;
                    Medium.Texels? Make() => make(spent?.Volume) is { } v ? new Medium.Texels(v, spent) : null;
                    if (now)
                    {
                        Land(s, Make());
                        s.Medium.Before = null;
                        s.BeforeTime = s.NowTime;
                    }
                    else s.Making = Task.Run(Make);
                }

                s.Medium.Blend = now ? 1 : Math.Clamp(s.Since.Elapsed.TotalSeconds / s.Interval, 0, 1);
                s.Medium.Time = s.BeforeTime + (s.NowTime - s.BeforeTime) * s.Medium.Blend;
            }

            ShowSteam(densest);
            return true;

            static void Land(ShownAir s, Medium.Texels? made)
            {
                if (s.Medium.Before is { } gone) s.Spent.Enqueue(gone);
                (s.Medium.Before, s.BeforeTime) = (s.Medium.Now, s.NowTime);
                s.Medium.Now = made;
                s.NowTime = made?.Volume.Time ?? s.NowTime;
                if (s.Medium.Before == null) s.BeforeTime = s.NowTime;
                s.Interval = Math.Clamp(s.Since.Elapsed.TotalSeconds, 0.02, 0.4);
                s.Since.Restart();
            }
        }

        private Task<Medium.Texels?> Made(object key, string look, Func<SteamVolume?> make)
        {
            if (look != _steamLook)
            {
                // drawn another way: all of them afresh
                _steamLook = look;
                _steamMade.Clear();
                _steamOrder.Clear();
            }

            if (_steamMade.TryGetValue(key, out var task)) return task;
            _steamMade[key] = task = Task.Run(() => make() is { } v ? new Medium.Texels(v) : null);
            _steamOrder.Add(key);
            while (_steamOrder.Count > 24)
            {
                _steamMade.Remove(_steamOrder[0]);
                _steamOrder.RemoveAt(0);
            }

            return task;
        }

        private void Keep(int count)
        {
            while (_airs.Count < count) _airs.Add(new ShownAir());
            if (_airs.Count > count) _airs.RemoveRange(count, _airs.Count - count);
        }

        private void ShowSteam(Dictionary<string, double> densest)
        {
            var media = _airs.Where(s => s.Medium.Now != null || s.Medium.Before != null).Select(s => s.Medium).ToArray();
            Medium.SetMedia(_steamVisual, media.Length > 0 ? media : null);
            if (media.Length > 0 && !_view.Children.Contains(_steamVisual)) _view.Children.Add(_steamVisual);
            if (_vapourDensityColour != null) densest.Clear();   // [r-esdeger] the shared scale says it: no legend of its own
            VapourLegend(densest);
        }

        private void ClearSteam()
        {
            _airs.Clear();
            Medium.SetMedia(_steamVisual, null);
            _vapourLegend.Visibility = System.Windows.Visibility.Collapsed;
        }

        /// <summary>[buhar-hacim] What the scene's air is filled with now, for a picture of it from another camera.</summary>
        internal IReadOnlyList<Medium> SteamMedia => Medium.GetMedia(_steamVisual) ?? Array.Empty<Medium>();
    }
}
