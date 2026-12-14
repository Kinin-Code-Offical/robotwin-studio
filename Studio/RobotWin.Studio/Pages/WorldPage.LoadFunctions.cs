using System;
using System.Globalization;
using System.Windows;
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
            l.Vector = new Vec3(Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6));
        }

        private void FunctionFields(TimedLoad load, string unit, Action<UIElement> add, Action<string, Action<TimedLoad>> set)
        {
            const string changed = "Değer değişti";
            void Give(Action<TimedLoad> to)
            {
                var now = load.Clone();
                to(now);
                _loadCardKept = now.HasFunctions && now.Size == null == (load.Size == null);   // else the card is another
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
            var sizeBox = new FunctionBox(Shell.Lang.T("Büyüklüğü") + " (" + unit + ")", load.Size ?? string.Empty, waves, true, f => Give(l => l.Size = f.Length > 0 ? f : null));
            add(sizeBox);
            var ways = new[] { ("Dönerek", "cos(2*pi*t)"), ("Dönerek, çeyrek tur sonra", "sin(2*pi*t)") };
            FunctionBox Part(string axis, string? function, double number, Action<TimedLoad, string?, double> take)
            {
                var box = new FunctionBox(load.Size != null ? Shell.Lang.T("Yön") + " " + axis : axis + " (" + unit + ")", FunctionBox.Shown(function, number), ways, false, f => Give(l =>
                {
                    if (double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) take(l, null, v);
                    else take(l, f, 0);
                }));
                add(box);
                return box;
            }

            var x = Part("X", load.XOf, load.X, (l, f, v) => (l.XOf, l.X) = (f, v));
            var y = Part("Y", load.YOf, load.Y, (l, f, v) => (l.YOf, l.Y) = (f, v));
            var z = Part("Z", load.ZOf, load.Z, (l, f, v) => (l.ZOf, l.Z) = (f, v));
            add(curve);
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
    }
}
