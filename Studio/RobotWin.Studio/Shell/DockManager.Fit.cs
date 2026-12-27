using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b53-bos-panel] Panels stacked on a side share its height by what is in them: one whose content is shorter than its
    /// share is as tall as its content, and the rest goes to the others (an empty history took a third of the side while the
    /// parts above it scrolled). A height the user drags is kept; a double click on the line gives it back.
    /// </summary>
    public sealed partial class DockManager
    {
        private bool _fitting;

        /// <summary>A line is held (mouse or arrow keys): the rows stay as they are until it is let go.</summary>
        private bool _held;

        /// <summary>A side's stack asks anew whenever what is in a panel, or the side itself, changes its height.</summary>
        private void FollowContent(Grid stack)
        {
            stack.SizeChanged += (_, e) =>
            {
                if (e.HeightChanged) FitLater();
            };
            stack.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
            {
                if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) FitLater();
            }), true);
        }

        private void FitLater()
        {
            if (_fitting || _shutdown) return;
            _fitting = true;
            _owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                _fitting = false;
                Fit(_leftStack, DockPlace.Left);
                Fit(_rightStack, DockPlace.Right);
            }), DispatcherPriority.Loaded);
        }

        private void Fit(Grid stack, DockPlace side)
        {
            if (stack.ActualHeight <= 1 || _held) return;
            var list = _items.Where(i => i.Place == side && i.Row != null).OrderBy(i => i.Order).ToList();
            var natural = list.Select(i => list.Count < 2 || i.Sized ? double.PositiveInfinity : Natural(i)).ToList();
            // all of them together shorter than the side: the last one takes the room that is left
            if (natural.Count > 0 && natural.Sum() + list.Count - 1 < stack.ActualHeight) natural[^1] = double.PositiveInfinity;
            // [imlec-alti] what the pointer is on stays under it: the panels above it take their new heights when it leaves (a part
            // added from the list grew the scene above, and the next click fell on the row that had come in its place)
            int over = list.FindIndex(i => i.Frame is { IsMouseOver: true });
            bool waits = false;
            for (int k = 0; k < list.Count; k++)
            {
                var row = list[k].Row!;
                if (k < over && !double.IsInfinity(row.MaxHeight) && row.MaxHeight != natural[k])
                {
                    waits = true;
                    continue;
                }

                double min = Math.Min(LeastHeight, natural[k]);
                if (row.MinHeight != min) row.MinHeight = min;
                if (row.MaxHeight != natural[k]) row.MaxHeight = natural[k];
            }

            if (!waits || _waitsFor != null) return;
            _waitsFor = list[over].Frame!;
            _waitsFor.MouseLeave += Left;

            void Left(object sender, System.Windows.Input.MouseEventArgs e)
            {
                ((FrameworkElement)sender).MouseLeave -= Left;
                _waitsFor = null;
                FitLater();
            }
        }

        /// <summary>The panel under the pointer that the ones above it wait for.</summary>
        private FrameworkElement? _waitsFor;

        private static double Natural(DockItem it) => it.Steady ? it.Tallest = Math.Max(it.Tallest, NaturalHeight(it)) : NaturalHeight(it);

        /// <summary>How tall a panel is with all of its content in view; infinite when that cannot be told (a list that only makes the rows it shows, two parts that scroll on their own).</summary>
        private static double NaturalHeight(DockItem it)
        {
            if (it.Frame == null || it.Body == null || it.Frame.ActualHeight < 1) return double.PositiveInfinity;
            var scrolls = new List<ScrollViewer>();
            Collect(it.Body);
            if (scrolls.Count != 1 || scrolls[0].CanContentScroll || scrolls[0].ActualHeight < 1) return double.PositiveInfinity;
            return it.Own = Own(it.Own, it.Frame.ActualHeight, scrolls[0].ViewportHeight, scrolls[0].ExtentHeight);

            void Collect(DependencyObject at)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                {
                    var c = VisualTreeHelper.GetChild(at, i);
                    if (c is UIElement { Visibility: not Visibility.Visible } or TextBoxBase or Selector) continue;   // a text box scrolls its text, not the panel
                    if (c is ScrollViewer s) scrolls.Add(s);
                    else Collect(c);
                }
            }
        }

        /// <summary>
        /// What a panel needs, rounded up and a pixel over: at that height it never needs its scroll bar. [yerlesim-dongusu] The
        /// last answer stands while what is in the panel still fits it closely: the same content asked at another height differs
        /// in the last digit (360.8 − 286.4 is not 362.4 − 288), which rounded to one pixel more or less, and the panel went to
        /// and fro between the two for ever, the window hearing nothing else.
        /// </summary>
        private static double Own(double last, double frame, double viewport, double extent)
        {
            double need = frame - viewport + extent;
            return last >= need && last <= need + 3 ? last : Math.Ceiling(need) + 1;
        }

        /// <summary>The line between two panels taken: the rows let go of their contents' heights and stand where they are.</summary>
        private void HoldRows(DockPlace side)
        {
            _held = true;
            var list = _items.Where(i => i.Place == side && i.Row is { ActualHeight: > 1 }).ToList();
            var tall = list.Select(i => i.Row!.ActualHeight).ToList();
            for (int k = 0; k < list.Count; k++)
            {
                var row = list[k].Row!;
                list[k].Capped = row.ActualHeight >= row.MaxHeight - 0.5;
                row.MaxHeight = double.PositiveInfinity;
                row.MinHeight = Math.Min(LeastHeight, tall[k]);
                row.Height = new GridLength(tall[k], GridUnitType.Star);
            }
        }

        /// <summary>
        /// The two panels beside a dragged line are the heights they were left at; one that was as tall as its content keeps its
        /// own share for when it has more to show.
        /// </summary>
        private void KeepDragged(DockPlace side, DockItem above, DockItem below)
        {
            above.Sized = below.Sized = true;
            above.Capped = below.Capped = false;
            CaptureWeights();
            Share(side);
        }

        /// <summary>Every row of the side back to its share of the height, each at its content's height at most.</summary>
        private void Share(DockPlace side)
        {
            _held = false;
            foreach (var it in _items.Where(i => i.Place == side && i.Row != null))
            {
                it.Capped = false;
                it.Row!.Height = new GridLength(Math.Max(0.05, it.Weight), GridUnitType.Star);
            }

            FitLater();
        }

        /// <summary>A double click on the line: both panels follow their contents again.</summary>
        private void LetGo(DockPlace side, DockItem above, DockItem below)
        {
            above.Sized = below.Sized = false;
            above.Weight = below.Weight = 1;
            var all = _items.Where(i => i.Place == side).ToList();
            if (!all.Any(i => i.Sized)) all.ForEach(i => i.Weight = 1);   // none left that was given a height: equal shares, as at first
            Share(side);
            ScheduleSave();
        }

        private const double LeastHeight = 90;

        /// <summary>
        /// --selftest: three panels on a side 900 high, the last nearly empty: it is as tall as what it holds, a height dragged
        /// for it stays when its content changes, and a double click gives it back. Empty when all hold.
        /// </summary>
        internal static string ShareCheck(Action<int> wait)
        {
            var page = new Grid { Width = 900, Height = 900 };
            foreach (double w in new[] { 268, 1, 330, 1, 300.0 }) page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
            var bottom = new Grid();
            var dock = new DockManager("selftest", page, new Grid(), page, 0, 4, new StackPanel(), new Grid(), bottom, new RowDefinition(), new RowDefinition());
            var rows = new Dictionary<string, StackPanel>();
            foreach (var (key, height) in new[] { ("list", 2000.0), ("fields", 2000.0), ("history", 30.0) })
            {
                rows[key] = new StackPanel { Children = { new Border { Height = height } } };
                dock.Add(new DockItem(key, key, new ScrollViewer { Content = rows[key], VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, DockPlace.Right));
            }

            double tall = Own(0, 360.8, 286.4, 287.6), again = Own(tall, 362.4, 288, 287.6);
            if (tall != again || Own(tall, 362.4, 288, 288.4) != tall) return $"the same content is {tall:0} high, then {again:0}";
            if (Own(tall, 362.4, 288, 290) < 364.4 || Own(tall, 362.4, 288, 200) > 277) return "a panel does not follow its content's height";
            dock.Start();
            double Tall(string key)
            {
                for (int i = 0; i < 4; i++)
                {
                    page.Measure(new Size(900, 900));
                    page.Arrange(new Rect(0, 0, 900, 900));
                    page.UpdateLayout();
                    wait(20);
                }

                return dock.Find(key)!.Row!.ActualHeight;
            }

            var (fields, history) = (dock.Find("fields")!, dock.Find("history")!);
            double own = Tall("history");
            if (own > 80) return $"a nearly empty panel is {own:0} high";
            if (Math.Abs(Tall("list") - Tall("fields")) > 1 || Tall("list") + Tall("fields") + own < 895) return "the rest does not go to the others";
            dock.HoldRows(DockPlace.Right);   // what the mouse does: taken, moved, let go
            (fields.Row!.Height, history.Row!.Height) = (new GridLength(fields.Row.Height.Value - 150, GridUnitType.Star), new GridLength(history.Row.Height.Value + 150, GridUnitType.Star));
            Tall("history");
            dock.KeepDragged(DockPlace.Right, fields, history);
            if (Math.Abs(Tall("history") - own - 150) > 2) return $"dragged to {own + 150:0}, it is {Tall("history"):0} high";
            rows["history"].Children.Add(new Border { Height = 400 });
            if (Math.Abs(Tall("history") - own - 150) > 2) return "a dragged height did not stay";
            dock.LetGo(DockPlace.Right, fields, history);
            if (Math.Abs(Tall("history") - Tall("list")) > 1) return "given back, a full panel has not its share";
            rows["history"].Children.RemoveAt(1);
            return Math.Abs(Tall("history") - own) < 1 ? string.Empty : "it does not follow its content again";
        }
    }
}
