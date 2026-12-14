using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.Theme;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [yuk-cizelgesi] The world's timeline tab (World/LoadTimeline.cs): forces, torques, blows, speeds and accelerations put on
    /// the parts at their times. An edit is the world's, undone like any other; a running world takes it up at once. The clip
    /// picked has its values in the inspector and its arrow in the scene.
    /// </summary>
    public partial class WorldPage
    {
        private RadioButton? _dockLoads;
        private LoadTimeline? _loads;
        private string? _loadPick;
        private bool _loadsQuiet;   // an edit of the timeline's: the 3D scene and the tree have not changed

        private void BuildLoadsDock()
        {
            if (DockRf.Parent is not Panel tabs || LogList.Parent is not Grid host) return;
            _dockLoads = new RadioButton { Style = (Style)FindResource("Chip"), Content = "Zaman çizelgesi", GroupName = "dock", Margin = new Thickness(0, 0, 4, 0) };
            tabs.Children.Insert(0, _dockLoads);   // the first of the run's tabs
            _loads = new LoadTimeline { Visibility = Visibility.Collapsed };
            host.Children.Add(_loads);
            _dockLoads.Checked += (_, _) =>
            {
                if (_dock == null) _loads.Show(World);
            };
            _loads.Edit = (status, change) =>
            {
                if (World is not { } world) return;
                _loadsQuiet = true;
                try
                {
                    Edit(status, () => change(world));
                }
                finally
                {
                    _loadsQuiet = false;
                }

                LoadsChanged();
            };
            _loads.Picked = PickLoad;
            _loads.PickObject = id => Scene.Select(id);
            _loads.ObjectAt = p => Scene.ObjectAtScreen(p) is { } id && World?.Find(id) != null ? id : null;
            _loads.HeldOver = id => Scene.LoadHeldOver = id;
            _loads.SceneObject = () => World?.Find(Scene.Selected) is { IsStatic: false, Kind: not WorldObjectKind.Empty } o ? o.Id : null;
            _loads.Make = NewLoad;
            _loads.HappenedAt = id => _session.State == SimState.Stopped ? null : _session.Physics?.TimedLoadEventAt(id);   // [yuk-tetik]
            Scene.Pulled += load =>
            {
                // [elle-cekme] let go: the pull becomes a clip where it was given, when the timeline keeps them
                if (_loads?.KeepPulls != true || World?.Find(load.Target) == null) return;
                load.Id = World.NextId("L");
                _loads.Edit!("Çekme çizelgeye eklendi", w => (w.Loads ??= new List<TimedLoad>()).Add(load));
            };
            _loads.AllowDrop = true;
            _loads.DragOver += (_, e) =>
            {
                if (!e.Data.GetDataPresent(TreeDragFormat)) return;
                e.Effects = DragDropEffects.Move;
                e.Handled = true;
            };
            _loads.Drop += (_, e) =>
            {
                if (e.Data.GetData(TreeDragFormat) is not string id) return;
                _loads.OpenLane(id);
                e.Handled = true;
            };
            _session.Updated += (_, _) =>
            {
                if (_loads != null && DockShowing("loads", _dockLoads)) _loads.Now = _session.State == SimState.Stopped ? double.NaN : _session.Time;
            };
            _session.StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_session.State == SimState.Stopped) _loads.Now = double.NaN;
            }));
            Scene.SelectionChanged += _ =>
            {
                if (Scene.Selected != null && _loadPick != null) ForgetLoadPick();
                if (DockShowing("loads", _dockLoads)) _loads.Draw();
            };
        }

        /// <summary>The timeline shown again after the world changed or its tab came into view.</summary>
        private void ShowLoads()
        {
            if (_loads == null) return;
            _loads.Show(World);
            _loads.Now = _session.State == SimState.Stopped ? double.NaN : _session.Time;
            if (_loadPick != null && World?.Loads?.Any(l => l.Id == _loadPick) != true) ForgetLoadPick();
        }

        /// <summary>The loads as they are now, into the running world.</summary>
        private void LoadsChanged()
        {
            if (_session.State != SimState.Stopped && _session.Physics is { } physics)
                using (SimThread.Hold()) physics.SetTimedLoads(World?.Loads);
            ShowLoads();
            if (!_loadCardKept) BuildInspector();
        }

        /// <summary>[yuk-formul] A function's box has just given its text: the card shows what it says already and stays as it is, the keyboard in it.</summary>
        private bool _loadCardKept;

        /// <summary>The world changed elsewhere (an undo, a part deleted with what was on it): the running world and the timeline follow.</summary>
        private void LoadsFollow()
        {
            if (_session.State != SimState.Stopped && _session.Physics is { } physics && (World?.Loads?.Count > 0 || physics.TimedLoads.Count > 0))
                using (SimThread.Hold()) physics.SetTimedLoads(World?.Loads);
            if (DockShowing("loads", _dockLoads)) ShowLoads();
        }

        private void PickLoad(string? id)
        {
            if (id != null && Scene.Selected != null) Scene.Select(null);   // its handler lets a pick go: picked after it
            _loadPick = id;
            Scene.PickedLoad = id;
            _loads?.Pick(id);
            string? joint = World?.Loads?.FirstOrDefault(l => l.Id == id) is { OfJoint: true } on ? on.Target : null;
            if (joint != null || _jointOfPick) Scene.HighlightJoint(joint);   // [yuk-eklem] the joint it is on, in the scene
            _jointOfPick = joint != null;
            BuildInspector();
        }

        private bool _jointOfPick;

        private void ForgetLoadPick()
        {
            _loadPick = null;
            Scene.PickedLoad = null;
            _loads?.Pick(null);
        }

        /// <summary>A new load of a kind with a size that shows: a push of 2 m/s² on what the part weighs, a blow of 1 m/s, a turn a second …</summary>
        private TimedLoad NewLoad(WorldDocument world, LoadClipKind kind, string objectId, double time)
        {
            if (kind.OfWorld)
                return new TimedLoad
                {
                    Target = TimedLoad.World, Kind = kind.Kind, Start = time, Duration = 2,
                    Vector = kind.Kind == TimedLoadKind.Wind ? new Vec3(5, 0, 0) : new Vec3(0, 0, Math.Round(world.Environment.RunGravity, 5))   // weightless while it lasts
                };
            if (kind.OfJoint && LoadTimeline.Moving(world, objectId) is { } joint)
            {
                // [yuk-eklem] a push its part feels, a turn in six seconds, half a radian
                double weighs = Math.Max(1e-4, world.Find(joint.ObjectA) is { } moved ? EstimateMass(world, moved) / 1000.0 : 0.1);
                bool slide = joint.Kind == WorldJointKind.Slider;
                return new TimedLoad
                {
                    Target = objectId, Kind = kind.Kind, Start = time, Duration = 1,
                    X = kind.Kind switch { TimedLoadKind.JointForce => Math.Round(slide ? 5 * weighs : weighs, 3) is var f && f > 0 ? f : 0.001, TimedLoadKind.JointSpeed => slide ? 0.1 : 1, _ => slide ? 0.05 : 0.5 }
                };
            }

            var o = world.Find(objectId)!;
            double kg = Math.Max(1e-4, EstimateMass(world, o) / 1000.0);
            var box = Scene.LocalBounds(objectId);
            double size = box.IsEmpty ? 0.05 : Math.Max(1e-3, Math.Sqrt(box.SizeX * box.SizeX + box.SizeY * box.SizeY)), inertia = kg * size * size / 8;
            static double Nice(double v)
            {
                double p = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-9, v)))), m = v / p;
                return (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * p;
            }

            bool joined = o.Robot != null || world.Joints.Any(j => j.Kind != WorldJointKind.Fixed && (j.ObjectA == o.Id || j.ObjectB == o.Id));
            var vector = kind.Kind switch
            {
                TimedLoadKind.Force => new Vec3(Nice(world.Environment.Gravity > 0 ? 0.8 * kg * world.Environment.Gravity : 2 * kg), 0, 0),   // enough to slide it
                TimedLoadKind.Torque => new Vec3(0, 0, Nice(10 * inertia)),
                TimedLoadKind.Impulse => new Vec3(Nice(kg), 0, 0),
                TimedLoadKind.Twist => new Vec3(0, 0, Nice(10 * inertia)),
                TimedLoadKind.Velocity => new Vec3(1, 0, 0),
                TimedLoadKind.Spin => new Vec3(0, 0, 10),
                _ => new Vec3(2, 0, 0)
            };
            return new TimedLoad
            {
                Target = objectId, Kind = kind.Kind, Vector = vector, Start = time, Duration = kind.Held ? 1 : 0,
                Whole = joined && kind.Kind is TimedLoadKind.Velocity or TimedLoadKind.Acceleration && joined
            };
        }

        /// <summary>The picked clip's card; false when none is.</summary>
        private bool LoadCard(WorldDocument world)
        {
            if (_loadPick == null || world.Loads?.FirstOrDefault(l => l.Id == _loadPick) is not { } load) return false;
            void Add(UIElement e) => Inspector.Children.Add(e);
            void Set(string status, Action<TimedLoad> change) => _loads!.Edit!(status, w =>
            {
                if (w.Loads?.FirstOrDefault(l => l.Id == _loadPick) is { } l) change(l);
            });
            string unit = LoadTimeline.Unit(world, load);
            var kind = LoadClipKind.Of(load);
            Add(Caption(Shell.Lang.T(kind.Name) + " · " + (load.OfWorld ? Shell.Lang.T("Ortam") : LoadTimeline.Moving(world, load.Target) is { } hinge ? LoadTimeline.JointName(world, hinge) : world.Find(load.Target) is { } on ? Shell.Lang.T(on.Name) : "?"), 0));
            if (load.Problem() is { } wrong) Add(Note(Shell.Lang.T(wrong.Turkish)));
            Add(Switch("Açık", !load.Off, on => Set(on ? "Klip açıldı" : "Klip kapatıldı", l => l.Off = !on)));
            bool follows = load.HasFunctions, canFollow = TimedLoad.CanFollow(load.Kind) && !load.AtOnce && load.Track == null;
            if (canFollow || follows)
            {
                var by = new Segmented(new[] { ("number", Shell.Lang.T("Sabit")), ("function", Shell.Lang.T("Fonksiyon")) }, follows ? "function" : "number");
                by.Changed += v => Set("Değer değişti", l => FollowFunctions(l, v == "function"));
                Add(Labeled(Shell.Lang.T("Değer"), by));
            }

            if (follows) FunctionFields(load, unit, Add, Set);
            if (load.OfJoint && !follows) Add(NumberField(Shell.Lang.T("Değer") + $" ({unit})", load.X, v => Set("Değer değişti", l => l.X = v), -1e9, 1e9, "0.#####"));
            if (load.Track == null && !follows && !load.OfJoint) Add(Vector3Row($"X · Y · Z ({unit})", load.X, load.Y, load.Z, (x, y, z) => Set("Değer değişti", l => l.Vector = new Vec3(x, y, z)), "0.#####"));
            if (!follows && !load.OfJoint) Add(NumberField(Shell.Lang.T("Değer") + $" ({unit})", load.Vector.Length, v => Set("Değer değişti", l =>
            {
                double n = l.Vector.Length;
                l.Vector = n > 1e-12 ? l.Vector * (v / n) : new Vec3(v, 0, 0);
            }), 0, 1e9, "0.#####"));
            var frame = new Segmented(new[] { ("world", Shell.Lang.T("Dünya")), ("part", Shell.Lang.T("Parça")) }, load.Local ? "part" : "world");
            frame.Changed += v => Set("Eksenler değişti", l => l.Local = v == "part");
            if (load.Track == null && !load.OfWorld && !load.OfJoint) Add(Labeled(Shell.Lang.T("Eksenler"), frame));   // (a recorded pull goes the world's ways it went)
            if (!load.OfWorld && !load.OfJoint) Add(Caption("Etki yeri"));
            if (load.Kind is TimedLoadKind.Force or TimedLoadKind.Impulse && !load.Whole)
            {
                Add(Switch("Ağırlık merkezinde", load.At == null, on => Set("Etki noktası değişti", l =>
                {
                    var b = Scene.LocalBounds(l.Target);
                    l.Point = on ? (Vec3?)null : b.IsEmpty ? Vec3.Zero : new Vec3(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
                })));
                Add(Action(Scene.PickingSurface ? "Yüzeye tıklayın" : "Yüzeyden seç", () =>
                {
                    if (Scene.PickingSurface) Scene.CancelPointPick();
                    else Scene.PickSurface(load.Target, at => Set("Etki noktası değişti", l => l.Point = at), () => BuildInspector());
                    BuildInspector();
                }));
                if (load.Point is { } at)
                    Add(Vector3Row("Etki noktası (mm) X · Y · Z", at.X * 1000, at.Y * 1000, at.Z * 1000, (x, y, z) => Set("Etki noktası değişti", l => l.Point = new Vec3(x, y, z) / 1000), "0.###"));
            }

            if (load.IsSpeed && !load.AtOnce || load.Kind is TimedLoadKind.JointSpeed or TimedLoadKind.JointPosition)
            {
                Add(Switch("Gücü sınırlı", load.Limit != null, on => Set("Sınır değişti", l => l.Limit = on ? 10 : (double?)null)));
                if (load.Limit is { } most) Add(NumberField(load.Turns || load.OfJoint && LoadTimeline.Moving(world, load.Target)?.Kind == WorldJointKind.Hinge ? "En çok tork (N·m)" : "En çok kuvvet (N)", most, v => Set("Sınır değişti", l => l.Limit = v), 1e-9, 1e12, "0.#####"));
            }

            if (load.Kind is not (TimedLoadKind.Torque or TimedLoadKind.Twist) && !load.OfWorld && !load.OfJoint)
                Add(Switch("Bağlı her şeye", load.Whole, on => Set("Etki değişti", l => l.Whole = on)));

            Add(Caption("Zaman"));
            WhenFields(world, load, Add, Set);
            Add(NumberField(load.When == null ? "Başlangıç (s)" : "Gecikme (s)", load.Start, v => Set("Klip taşındı", l => l.Start = v), 0, 1e9, "0.######"));
            Add(NumberField("Süre (s)", load.Duration, v => Set("Klip değişti", l => l.Duration = v), TimedLoad.CanBeAtOnce(load.Kind) ? 0 : 1e-6, 1e9, "0.######"));
            if (!load.AtOnce && load.Track == null)
            {
                Add(NumberField("Yumuşak giriş (s)", load.Rise, v => Set("Klip değişti", l => l.Rise = v), 0, 1e9, "0.######"));
                Add(NumberField("Yumuşak çıkış (s)", load.Fall, v => Set("Klip değişti", l => l.Fall = v), 0, 1e9, "0.######"));
                var shape = new ComboBox();
                foreach (var (s, name) in LoadTimeline.Shapes)
                    if (!(TimedLoad.IsWave(s) && load.Kind is TimedLoadKind.Impulse or TimedLoadKind.Twist && TimedLoad.IsWave(s)))
                        shape.Items.Add(new ComboBoxItem { Content = Shell.Lang.T(name), Tag = s, IsSelected = s == load.Shape });
                shape.SelectionChanged += (_, _) =>
                {
                    if (shape.SelectedItem is not ComboBoxItem { Tag: TimedLoadShape s } || s == load.Shape) return;
                    Set("Biçim değişti", l =>
                    {
                        l.Shape = s;
                        if (TimedLoad.IsWave(s) && !(l.Frequency > 0)) l.Frequency = 1;
                    });
                };
                Add(Labeled(Shell.Lang.T("Dalga biçimi"), shape));
                if (TimedLoad.IsWave(load.Shape)) Add(NumberField("Sıklık (Hz)", load.Frequency, v => Set("Biçim değişti", l => l.Frequency = v), 1e-6, 1e4, "0.######"));
            }

            Add(NumberField("Tekrar (kez)", load.Times, v => Set("Klip tekrarlanıyor", l =>
            {
                l.Repeat = (int)Math.Round(v);
                if (l.Repeat > 1 && !(l.Every > 0)) l.Every = Math.Max(0.1, 2 * l.Duration);
            }), 1, 1e6, "0"));
            if (load.Times > 1) Add(NumberField("Aralık (s)", load.Every, v => Set("Klip tekrarlanıyor", l => l.Every = Math.Max(v, l.Duration)), Math.Max(1e-6, load.Duration), 1e9, "0.######"));
            Add(Action("Çoğalt (Ctrl+D)", () => _loads!.Duplicate()));
            Add(Action("Sil (Del)", () => _loads!.Delete()));
            return true;
        }

        /// <summary>[yuk-tetik] What starts the clip: the run's clock, or something that happens in the world.</summary>
        private void WhenFields(WorldDocument world, TimedLoad load, Action<UIElement> add, Action<string, Action<TimedLoad>> set)
        {
            const string changed = "Klibi başlatan değişti";
            var zones = world.Objects.Where(WorldPhysics.IsTrigger).ToList();
            var parts = world.Objects.Where(o => o.Kind != WorldObjectKind.Empty && !WorldPhysics.IsTrigger(o)).ToList();
            var wired = world.Objects.Where(o => Scene.PinsOf(o.Id).Count > 0).ToList();
            void Pick(string label, IEnumerable<(string? Key, string Name)> from, string? now, Action<string?> take)
            {
                var box = new ComboBox();
                var all = from.ToList();
                if (!string.IsNullOrEmpty(now) && !all.Any(x => string.Equals(x.Key, now, StringComparison.OrdinalIgnoreCase))) all.Insert(0, (now, "?"));   // what it waits for is not there (any more)
                foreach (var (key, name) in all)
                {
                    var item = new ComboBoxItem { Content = name, Tag = key, IsSelected = string.Equals(key ?? string.Empty, now ?? string.Empty, StringComparison.OrdinalIgnoreCase) };
                    Shell.Lang.SetKeep(item, true);
                    box.Items.Add(item);
                }

                box.SelectionChanged += (_, _) =>
                {
                    if (box.SelectedItem is ComboBoxItem { Tag: var tag } && (tag as string ?? string.Empty) != (now ?? string.Empty)) take(tag as string);
                };
                add(Labeled(Shell.Lang.T(label), box));
            }

            (string?, string) Named(WorldObject o) => (o.Id, Shell.Lang.T(o.Name));
            var starts = new ComboBox();
            starts.Items.Add(new ComboBoxItem { Content = Shell.Lang.T("Saatle"), IsSelected = load.When == null });
            foreach (var (e, name) in LoadTimeline.Events)
                starts.Items.Add(new ComboBoxItem
                {
                    Content = Shell.Lang.T(name), Tag = e, IsSelected = load.When?.Event == e,
                    IsEnabled = e switch { LoadEvent.Enter or LoadEvent.Exit => zones.Count > 0, LoadEvent.Above or LoadEvent.Below => wired.Count > 0, _ => true }
                });
            starts.SelectionChanged += (_, _) =>
            {
                var to = (starts.SelectedItem as ComboBoxItem)?.Tag as LoadEvent?;
                if (to == load.When?.Event) return;
                set(changed, l =>
                {
                    if (to is not { } e)
                    {
                        l.When = null;
                        return;
                    }

                    if (l.When == null) l.Start = 0;
                    var was = l.When;
                    l.When = new LoadTrigger { Event = e, Again = was?.Again ?? false };
                    if (l.When.OfZone) l.When.With = was?.OfZone == true ? was.With : zones[0].Id;
                    if ((l.OfWorld || l.OfJoint) && e is LoadEvent.Contact or LoadEvent.Break && (l.OfWorld || l.OfJoint)) l.When.Of = parts.FirstOrDefault()?.Id;
                    if (!l.When.OfPin) return;
                    l.When.Level = was?.OfPin == true ? was.Level : 2.5;
                    l.When.Pin = was?.OfPin == true ? was.Pin : wired[0].Id + ":" + Scene.PinsOf(wired[0].Id)[0].Pin;
                });
            };
            add(Labeled(Shell.Lang.T("Başlatan"), starts));
            if (load.When is not { } when) return;
            void Change(Action<LoadTrigger> to) => set(changed, l =>
            {
                if (l.When != null) to(l.When);
            });
            if (when.OfZone)
            {
                Pick("Tetik bölgesi", zones.Select(Named), when.With, id => Change(w => w.With = id));
                Pick(when.Event == LoadEvent.Enter ? "Giren" : "Çıkan", parts.Select(Named).Prepend((null, Shell.Lang.T("Herhangi biri"))), when.Of, id => Change(w => w.Of = id));
            }
            else if (when.OfPin)
            {
                int colon = when.Pin?.LastIndexOf(':') ?? -1;
                string on = colon > 0 ? when.Pin!.Substring(0, colon) : string.Empty, pin = colon > 0 ? when.Pin!.Substring(colon + 1) : when.Pin ?? string.Empty;
                Pick("Devre parçası", wired.Select(Named), on, id => Change(w => w.Pin = id + ":" + Scene.PinsOf(id!)[0].Pin));
                Pick("Pin", Scene.PinsOf(on).Select(p => ((string?)p.Pin, p.Label)), pin, p => Change(w => w.Pin = on + ":" + p));
                add(NumberField("Gerilim (V)", when.Level, v => Change(w => w.Level = v), -1e6, 1e6, "0.###"));
            }
            else
            {
                Pick("Parça", parts.Select(Named), when.Of ?? load.Target, id => Change(w => w.Of = id == load.Target ? null : id));
                if (when.Event == LoadEvent.Contact)
                {
                    Pick("Değdiği", parts.Where(o => o.Id != (when.Of ?? load.Target)).Select(Named).Prepend((InteractionGraph.World, Shell.Lang.T("Zemin"))).Prepend((null, Shell.Lang.T("Herhangi bir şey"))),
                        when.With, id => Change(w => w.With = id));
                    add(NumberField("En az kuvvet (N)", when.Level, v => Change(w => w.Level = v), 0, 1e12, "0.###"));
                }
            }

            add(Switch("Her seferinde", when.Again, again => Change(w => w.Again = again)));
        }

        /// <summary>[elle-cekme] The app's own check: a box of the running world pulled with the mouse and let go, its pull kept as a clip.</summary>
        internal string CheckPull()
        {
            var told = new System.Text.StringBuilder();
            if (World is not { } world || _loads == null) return "no world";
            world.Loads = null;
            _loads.KeepPulls = true;
            Run();
            _session.Pause();
            bool Go(double s)
            {
                for (double t = 0; t < s - 1e-9; t += 0.01) _session.StepOnce(0.01);
                OnSimUpdated();
                Scene.UpdateLayout();
                return _session.Physics != null;
            }

            Go(0.3);
            var box = world.Objects.First(o => o.Kind == WorldObjectKind.Body && !o.IsStatic);
            var from = Scene.ScreenPointOf(box.Id) is { } p ? Scene.PointFromScreen(p) : new Point(0, 0);
            told.AppendLine(Scene.CheckPull(from, new Vector(60, -220), Go));
            var was = _session.Physics!.PoseOf(box.Id)!.Value.Position;
            told.AppendLine($"{box.Name} at {was}");
            if (Environment.GetEnvironmentVariable("ROBOTWIN_PULL_HELD") == "1") return told.ToString();   // (a picture of the pull itself)
            Scene.EndPull();
            Go(0.5);
            told.AppendLine($"let go: {box.Name} at {_session.Physics.PoseOf(box.Id)!.Value.Position}, holds {_session.Physics.Scene.Holds.Count}");
            var clip = world.Loads?.FirstOrDefault();
            told.AppendLine(clip == null ? "no clip" : $"clip {clip.Id}: {clip.Start:F2} s, {clip.Duration:F2} s long, at most {clip.Vector.Length:F1} N, {clip.Track?.Length / 3} samples, {(clip.Problem() == null ? "sound" : clip.Problem()!.Value.English)}");
            return told.ToString();
        }

        private CheckBox Switch(string text, bool on, Action<bool> set)
        {
            var box = new CheckBox { Style = (Style)FindResource("Switch"), Content = text, IsChecked = on, Margin = new Thickness(0, 0, 0, 8) };
            box.Click += (_, _) => set(box.IsChecked == true);
            return box;
        }

        /// <summary>Three boxes with a few clips, for the timeline's check.</summary>
        internal static WorldDocument TimelineSample()
        {
            var w = new WorldDocument { Title = "Çizelge", Loads = new List<TimedLoad>() };
            string Box(double x, double y) => w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = x, Y = y }, "PLA").Id;
            string a = Box(0, 0), b = Box(0.4, 0.2), c = Box(-0.3, 0.3);
            w.Loads.Add(new TimedLoad { Id = "L1", Target = a, Kind = TimedLoadKind.Force, X = 5, Start = 0.5, Duration = 1.5 });
            w.Loads.Add(new TimedLoad { Id = "L2", Target = b, Kind = TimedLoadKind.Impulse, Z = 1, Start = 3 });
            w.Loads.Add(new TimedLoad { Id = "L3", Target = b, Kind = TimedLoadKind.Velocity, Y = 0.5, Start = 3.6, Duration = 1 });
            w.Loads.Add(new TimedLoad { Id = "L4", Target = c, Kind = TimedLoadKind.Spin, Z = 5, Start = 0.2, Duration = 2 });
            return w;
        }

        /// <summary>--fault timeline: the timeline's own check, written beside the picture.</summary>
        internal string CheckLoads()
        {
            if (World == null || _loads == null || _dockLoads == null) return "FAIL dünya yok";
            RevealDock("loads", _dockLoads);
            DockRow.Height = new GridLength(270);
            ShowLoads();
            Scene.Select(null);
            Scene.FrameAll();
            UpdateLayout();
            var lines = new List<string>();
            if (Environment.GetEnvironmentVariable("ROBOTWIN_LOAD_FUNCTION") == "1")
            {
                // (a picture of clips that follow functions, and the card of one)
                var f = World.Loads!;
                (f[0].Size, f[0].XOf, f[0].YOf) = ("5*exp(-t)", "cos(2*pi*t)", "sin(2*pi*t)");
                (f[2].Start, f[2].Size) = (3.2, "0.5*sin(2*pi*2*t)");
                (f[3].Size, f[3].Duration) = ("if(t < 1, 5*t, 5)", 2.5);
                PickLoad(f[0].Id);
                ShowLoads();
                return "functions";
            }

            if (Environment.GetEnvironmentVariable("ROBOTWIN_LOAD_WAITS") is { Length: > 0 } waits && Enum.TryParse(waits, out LoadEvent on))
            {
                // (a picture of a clip that waits, and its card)
                var l = World.Loads![0];
                string first = World.Objects[0].Id, second = World.Objects[1].Id;
                l.When = new LoadTrigger { Event = on, Of = second, Pin = second + ":1", Level = on == LoadEvent.Contact ? 3 : 2.5, With = on == LoadEvent.Contact ? first : World.Objects[2].Id };
                l.Start = 0.2;
                PickLoad(l.Id);
                ShowLoads();
                return "waits";
            }

            foreach (var (what, ok, got) in _loads.Check(id => Scene.ScreenPointOf(id), () => W.Undo()))
            {
                lines.Add((ok ? "OK   " : "FAIL ") + what + " (" + got + ")");
                UpdateLayout();
            }

            lines.Add(lines.Any(l => l.StartsWith("FAIL", StringComparison.Ordinal)) ? "HATA" : "TÜMÜ GEÇTİ");
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>A key while the timeline has the keyboard.</summary>
        private bool LoadKeys(KeyEventArgs e) =>
            _loads is { IsKeyboardFocused: true } && _loads.Key(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
    }
}
