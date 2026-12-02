using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [onizleme] A list row's details in a small window that opens after the pointer rests on the row for a moment (and
    /// closes when it leaves): the row itself stays one plain line, and what used to crowd it (a picture, what it is, where
    /// it is used, its numbers) is a glance away. One window serves every list; its content is made only when shown.
    /// </summary>
    internal static class HoverPreview
    {
        private static readonly Popup Window = new Popup
        {
            AllowsTransparency = true, Placement = PlacementMode.Right, HorizontalOffset = 10, VerticalOffset = -4,
            IsHitTestVisible = false, Focusable = false, PopupAnimation = PopupAnimation.None,
        };

        private static readonly DispatcherTimer Wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        private static FrameworkElement? _over;
        private static Func<FrameworkElement?>? _make;

        static HoverPreview()
        {
            Wait.Tick += (_, _) =>
            {
                Wait.Stop();
                if (_over == null || _make == null || !_over.IsMouseOver) return;
                if (_make() is not { } content) return;
                var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), MaxWidth = 360, Child = content };
                card.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
                card.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
                Lang.Translate(card);
                Window.Child = card;
                Window.PlacementTarget = _over;
                Window.IsOpen = true;
            };
        }

        /// <summary>Gives <paramref name="target"/> a preview made by <paramref name="make"/> when the pointer rests on it.</summary>
        public static void Attach(FrameworkElement target, Func<FrameworkElement?> make)
        {
            target.MouseEnter += (_, _) =>
            {
                _over = target;
                _make = make;
                Window.IsOpen = false;
                Wait.Stop();
                Wait.Start();
            };
            target.MouseLeave += (_, _) => Close(target);
            target.PreviewMouseDown += (_, _) => Close(target);   // a click acts on the row: the preview steps aside
            target.Unloaded += (_, _) => Close(target);
        }

        private static void Close(FrameworkElement target)
        {
            if (_over != target) return;
            Wait.Stop();
            Window.IsOpen = false;
            _over = null;
        }

        /// <summary>
        /// A preview's usual content: a picture (optional), a title, a line under it and the facts as name–value rows.
        /// </summary>
        public static FrameworkElement Card(string title, string? subtitle, IEnumerable<(string Name, string Value)>? facts = null, UIElement? picture = null)
        {
            var panel = new StackPanel();
            if (picture != null)
            {
                var frame = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 8), Child = picture, HorizontalAlignment = HorizontalAlignment.Left };
                frame.SetResourceReference(Border.BackgroundProperty, "B.Canvas");
                panel.Children.Add(frame);
            }

            var head = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            head.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            panel.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var sub = new TextBlock { Text = subtitle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
                sub.SetResourceReference(FrameworkElement.StyleProperty, "Text.Caption");
                panel.Children.Add(sub);
            }

            if (facts != null)
            {
                var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int r = 0;
                foreach (var (name, value) in facts)
                {
                    if (string.IsNullOrWhiteSpace(value)) continue;
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var n = new TextBlock { Text = name, Margin = new Thickness(0, 1, 10, 1) };
                    n.SetResourceReference(FrameworkElement.StyleProperty, "Text.Caption");
                    var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), FontSize = TypeScale.Caption };
                    v.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                    Grid.SetRow(n, r);
                    Grid.SetRow(v, r);
                    Grid.SetColumn(v, 1);
                    grid.Children.Add(n);
                    grid.Children.Add(v);
                    r++;
                }

                if (r > 0) panel.Children.Add(grid);
            }

            return panel;
        }
    }
}
