using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [montaj-ortami] The ruler's marks over the view: the first pick's dot, then the measured line with its ends and its
    /// value at the middle (drawn over the parts, never hidden in them), and the result card in the view's lower left.
    /// </summary>
    internal sealed class MeasureMarks : FrameworkElement
    {
        public Point? First;
        public Point? A, B;
        public string Label = string.Empty;

        public MeasureMarks() => IsHitTestVisible = false;

        private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        protected override void OnRender(DrawingContext dc)
        {
            var accent = Res("B.Accent", Brushes.DodgerBlue);
            var back = Res("B.Overlay", Brushes.Black);
            var text = Res("B.Text", Brushes.White);
            var edge = Res("B.BorderStrong", Brushes.Gray);
            var pen = new Pen(accent, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (First is { } f) dc.DrawEllipse(accent, new Pen(back, 1.5), f, 4.5, 4.5);
            if (A is not { } a || B is not { } b) return;
            dc.DrawLine(pen, a, b);
            dc.DrawEllipse(accent, new Pen(back, 1.5), a, 4, 4);
            dc.DrawEllipse(accent, new Pen(back, 1.5), b, 4, 4);
            if (Label.Length == 0) return;
            var ft = new FormattedText(Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                12, text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var box = new Rect(mid.X - ft.Width / 2 - 7, mid.Y - ft.Height / 2 - 3, ft.Width + 14, ft.Height + 6);
            dc.DrawRoundedRectangle(back, new Pen(edge, 1), box, 4, 4);
            dc.DrawText(ft, new Point(box.X + 7, box.Y + 3));
        }
    }

    public sealed partial class WorldScene
    {
        private readonly MeasureMarks _measureMarks = new MeasureMarks();
        private Point3D? _measureFirst, _measureA, _measureB;

        private readonly Border _measureCard = new Border
        {
            Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 6, 6, 8), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 0, 40), MinWidth = 150
        };

        private readonly Grid _measureRows = new Grid();

        /// <summary>A pick with the ruler (Ölç): the part, the spot and the face's normal there.</summary>
        public event Action<string, Point3D, Vector3D>? MeasurePicked;

        /// <summary>The card's close button, Esc, or a click on empty room: the measurement goes.</summary>
        public event Action? MeasureCleared;

        private void InitMeasure()
        {
            var stack = new StackPanel();
            var close = new Button { Style = TryFindResource("Btn.Icon") as Style, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(2), ToolTip = Lang.T("Kapat") };
            if (TryFindResource("I.Close") is Geometry x) close.Content = new Theme.Icon { Data = x, Size = 10 };
            close.Click += (_, _) => MeasureCleared?.Invoke();
            stack.Children.Add(close);
            _measureRows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _measureRows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            stack.Children.Add(_measureRows);
            _measureCard.Child = stack;
            _measureCard.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            _measureCard.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            Children.Add(_measureMarks);
            Children.Add(_measureCard);
            Panel.SetZIndex(_measureCard, 1000);
        }

        /// <summary>The first pick, waiting for the second: its dot.</summary>
        public void SetMeasureFirst(Point3D at)
        {
            _measureFirst = at;
            _measureA = _measureB = null;
            _measureMarks.Label = string.Empty;
            _measureCard.Visibility = Visibility.Collapsed;
            PlaceMeasure();
        }

        /// <summary>A measurement: the line between its ends with its value, and the card's rows (name, value).</summary>
        public void ShowMeasure(Point3D a, Point3D b, string label, System.Collections.Generic.IReadOnlyList<(string Name, string Value)> rows)
        {
            _measureFirst = null;
            _measureA = a;
            _measureB = b;
            _measureMarks.Label = label;
            _measureRows.Children.Clear();
            _measureRows.RowDefinitions.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                _measureRows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var name = new TextBlock { Text = rows[i].Name, Margin = new Thickness(0, 1, 14, 1), FontSize = 11.5 };
                name.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                var value = new TextBlock { Text = rows[i].Value, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 1, 4, 1), FontSize = 11.5, FontWeight = i == 0 ? FontWeights.SemiBold : FontWeights.Normal };
                value.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                Lang.SetKeep(value, true);   // numbers as they are
                System.Windows.Controls.Grid.SetRow(name, i);
                System.Windows.Controls.Grid.SetRow(value, i);
                System.Windows.Controls.Grid.SetColumn(value, 1);
                _measureRows.Children.Add(name);
                _measureRows.Children.Add(value);
            }

            _measureCard.Visibility = Visibility.Visible;
            PlaceMeasure();
        }

        /// <summary>No measurement on the view.</summary>
        public void ClearMeasure()
        {
            _measureFirst = _measureA = _measureB = null;
            _measureMarks.Label = string.Empty;
            _measureCard.Visibility = Visibility.Collapsed;
            PlaceMeasure();
        }

        /// <summary>Whether a measurement (or its first pick) is on the view.</summary>
        public bool HasMeasure => _measureFirst != null || _measureA != null;

        /// <summary>The marks where the points are on screen now (each frame: the camera may have moved).</summary>
        private void PlaceMeasure()
        {
            Point? On(Point3D? p) => p is { } w && Project(w) is var (s, _, visible) && visible ? s : null;
            var first = On(_measureFirst);
            var a = On(_measureA);
            var b = On(_measureB);
            if (first == null && a == null && _measureMarks.First == null && _measureMarks.A == null) return;   // nothing drawn, nothing to draw
            _measureMarks.First = first;
            _measureMarks.A = a;
            _measureMarks.B = b;
            _measureMarks.InvalidateVisual();
        }
    }
}
