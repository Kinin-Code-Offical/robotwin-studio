using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>[yuk-formul] The picked clip's size and direction as functions of the time, with their curve as they are typed.</summary>
    public partial class WorldPage
    {
        /// <summary>A load changed over to functions, or back to the numbers it has where it is largest.</summary>
        private static void FollowFunctions(TimedLoad l, bool follow)
        {
            if (follow == l.HasFunctions) return;
            if (l.OfJoint)
            {
                // [yuk-eklem] one value, along the joint's axis
                (l.X, l.XOf) = follow ? (0, l.X.ToString("0.######", CultureInfo.InvariantCulture)) : (Math.Round(l.LargestVector().X, 6), (string?)null);
                if (!follow) l.Series = null;
                return;
            }

            if (follow)
            {
                // the size apart, the vector is a way: 1, 0, 0 rather than the 5, 0, 0 it was
                l.Size = l.Vector.Length.ToString("0.######", CultureInfo.InvariantCulture);
                var way = l.Vector.LengthSquared > 0 ? l.Vector.Normalized() : Vec3.UnitX;
                l.Vector = new Vec3(Math.Round(way.X, 6), Math.Round(way.Y, 6), Math.Round(way.Z, 6));
                return;
            }

            var v = l.LargestVector();
            l.Size = l.XOf = l.YOf = l.ZOf = null;
            l.Series = null;
            l.Vector = new Vec3(Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6));
        }

        private void FunctionFields(TimedLoad load, string unit, Action<UIElement> add, Action<string, Action<TimedLoad>> set)
        {
            const string changed = "Değer değişti";
            void Give(Action<TimedLoad> change)
            {
                // with the size taken away and plain numbers left, it still follows functions: the next one is being written
                void To(TimedLoad l)
                {
                    change(l);
                    if (!l.HasFunctions) (l.XOf, l.X) = (l.X.ToString("0.######", CultureInfo.InvariantCulture), 0);
                }

                Action<TimedLoad> to = To;
                var now = load.Clone();
                to(now);
                _loadCardKept = now.HasFunctions && now.Size == null == (load.Size == null) && (load.Series?.All(o => now.Calls(o) == load.Calls(o)) ?? true);   // else the card is another
                try
                {
                    set(changed, to);
                }
                finally
                {
                    _loadCardKept = false;
                }

                (load.Size, load.XOf, load.X, load.YOf, load.Y, load.ZOf, load.Z) = (now.Size, now.XOf, now.X, now.YOf, now.Y, now.ZOf, now.Z);
            }

            load = load.Clone();   // (the card's own: it outlives the edits it makes)
            double size = load.Size != null && double.TryParse(load.Size, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? Math.Abs(n) : load.Peak().Most is var most && most > 0 ? most : 1;
            string s = Math.Round(size, 4).ToString("0.####", CultureInfo.InvariantCulture);
            var curve = new LoadCurve { Margin = new Thickness(0, 0, 0, 8) };
            var waves = new[]
            {
                ("Sinüs", s + "*sin(2*pi*t)"), ("Artan", s + "*t/T"), ("Azalan", s + "*(1 - t/T)"), ("Sönen titreşim", s + "*exp(-3*t)*cos(2*pi*5*t)"), ("Aç kapa", s + "*(square(t, 0.5) > 0)")
            };
            if (load.OfJoint)
            {
                // [yuk-eklem] one box: the joint's twist or push, its speed or its place
                curve.Unit = unit;
                var one = new FunctionBox(Shell.Lang.T("Değer") + " (" + unit + ")", FunctionBox.Shown(load.XOf, load.X), waves, false, f => Give(l => (l.XOf, l.X) = (f, 0)), load.Series)
                {
                    FromFile = () => AddSeries(load, set, (l, f) => (l.XOf, l.X) = (f, 0))
                };
                add(one);
                add(curve);
                foreach (var file in (load.Series ?? new List<LoadSeries>()).GroupBy(x => x.File ?? string.Empty)) add(SeriesRow(load, file.ToList(), set));
                void Redraw()
                {
                    if (one.Now == null) return;
                    var l = load.Clone();
                    (l.XOf, l.X) = (one.Now, 0);
                    curve.Load = l;
                }

                one.Typing = Redraw;
                Redraw();
                return;
            }

            var sizeBox = new FunctionBox(Shell.Lang.T("Büyüklüğü") + " (" + unit + ")", load.Size ?? string.Empty, waves, true, f => Give(l => l.Size = f.Length > 0 ? f : null), load.Series)
            {
                FromFile = () => AddSeries(load, set, (l, f) => l.Size = f)
            };
            add(sizeBox);
            var ways = new[] { ("Dönerek", "cos(2*pi*t)"), ("Dönerek, çeyrek tur sonra", "sin(2*pi*t)") };
            FunctionBox Part(string axis, string? function, double number, Action<TimedLoad, string?, double> take)
            {
                var box = new FunctionBox(load.Size != null ? Shell.Lang.T("Yön") + " " + axis : axis + " (" + unit + ")", FunctionBox.Shown(function, number), ways, false, f => Give(l =>
                {
                    if (double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) take(l, null, v);
                    else take(l, f, 0);
                }), load.Series)
                {
                    FromFile = () => AddSeries(load, set, (l, f) => take(l, f, 0))
                };
                add(box);
                return box;
            }

            var x = Part("X", load.XOf, load.X, (l, f, v) => (l.XOf, l.X) = (f, v));
            var y = Part("Y", load.YOf, load.Y, (l, f, v) => (l.YOf, l.Y) = (f, v));
            var z = Part("Z", load.ZOf, load.Z, (l, f, v) => (l.ZOf, l.Z) = (f, v));
            add(curve);
            foreach (var file in (load.Series ?? new List<LoadSeries>()).GroupBy(s => s.File ?? string.Empty)) add(SeriesRow(load, file.ToList(), set));
            void Draw()
            {
                // as it is typed: a box that cannot be read leaves the curve as it was
                if (!sizeBox.Empty && sizeBox.Now == null || x.Now == null || y.Now == null || z.Now == null) return;
                var l = load.Clone();
                l.Size = sizeBox.Now;
                (l.XOf, l.X) = Read(x.Now);
                (l.YOf, l.Y) = Read(y.Now);
                (l.ZOf, l.Z) = Read(z.Now);
                curve.Load = l;
            }

            static (string?, double) Read(string f) => double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? (null, v) : (f, 0);
            sizeBox.Typing = x.Typing = y.Typing = z.Typing = Draw;
            Draw();
        }

        /// <summary>[yuk-dizi] A file's columns become series of the load: the box asked from follows the first, and the clip lasts as long as the record.</summary>
        private void AddSeries(TimedLoad load, Action<string, Action<TimedLoad>> set, Action<TimedLoad, string> follow)
        {
            var dlg = new OpenFileDialog { Filter = Shell.Lang.Filter("Ölçüm kaydı (*.csv;*.txt)|*.csv;*.txt|Tüm dosyalar|*.*") };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            List<LoadSeries> read;
            try
            {
                if (new FileInfo(dlg.FileName).Length > 64L << 20) throw new LoadSeriesException("Dosya 64 MB'tan büyük.", "The file is over 64 MB.");
                read = LoadSeries.Read(File.ReadAllText(dlg.FileName), Path.GetFileName(dlg.FileName), load.Series?.Select(s => s.Name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or LoadSeriesException)
            {
                string why = ex is LoadSeriesException s ? Shell.Lang.Current == "tr" ? s.Turkish : s.Message : Shell.Lang.Of(ex);
                Shell.Dialog.Show(Window.GetWindow(this)!, "Dosya okunamadı", why, "Tamam");
                return;
            }

            set("Dosyadan okundu", l =>
            {
                l.Series = (l.Series ?? new List<LoadSeries>()).Concat(read).ToList();
                l.Duration = read[0].End;
                (l.Rise, l.Fall, l.Shape) = (0, 0, TimedLoadShape.Constant);   // the record as it is
                follow(l, read[0].Name + "(t)");
            });
        }

        /// <summary>A file's series in the card: which they are, how many samples and how long; taken away once nothing calls them.</summary>
        private UIElement SeriesRow(TimedLoad load, List<LoadSeries> series, Action<string, Action<TimedLoad>> set)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (!series.Any(load.Calls))
            {
                var away = new Button { Width = 22, Height = 22, ToolTip = Shell.Lang.T("Sil"), Content = new Theme.Icon { Size = 12 } };
                ((Theme.Icon)away.Content).SetResourceReference(Theme.Icon.DataProperty, "I.Close");
                away.SetResourceReference(StyleProperty, "Btn.Icon");
                away.Click += (_, _) => set("Değer değişti", l => l.Series = l.Series?.Where(s => series.All(o => o.Name != s.Name)).ToList() is { Count: > 0 } left ? left : null);
                DockPanel.SetDock(away, Dock.Right);
                row.Children.Add(away);
            }

            string file = series[0].File is { Length: > 0 } name ? name + " · " : string.Empty;
            var text = new TextBlock
            {
                Text = file + string.Join(", ", series.Select(s => s.Name)) + " · " + series[0].Times.Length.ToString("N0", CultureInfo.CurrentCulture) + " " + Shell.Lang.T("örnek")
                    + " · " + series[0].End.ToString("0.###", CultureInfo.CurrentCulture) + " s",
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
            };
            text.ToolTip = text.Text;
            Shell.Lang.SetKeep(text, true);
            text.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            text.SetResourceReference(TextBlock.FontSizeProperty, "T.Caption");
            row.Children.Add(text);
            return row;
        }
    }
}
