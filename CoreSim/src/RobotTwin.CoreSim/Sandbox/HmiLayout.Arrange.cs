using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[b50-kucuk-duzenleyiciler] The edge or the middle that several elements are brought to.</summary>
    public enum HmiAlign
    {
        Left,
        Center,
        Right,
        Top,
        Middle,
        Bottom
    }

    public static partial class HmiLayout
    {
        /// <summary>Brings the elements to one edge (or the middle) of the box round them all.</summary>
        public static void Align(IReadOnlyCollection<HmiWidget> widgets, HmiAlign to)
        {
            if (widgets.Count < 2) return;
            double left = widgets.Min(w => w.X), right = widgets.Max(w => w.X + w.Width), top = widgets.Min(w => w.Y), bottom = widgets.Max(w => w.Y + w.Height);
            foreach (var w in widgets)
            {
                switch (to)
                {
                    case HmiAlign.Left: w.X = left; break;
                    case HmiAlign.Center: w.X = Math.Round((left + right - w.Width) / 2); break;
                    case HmiAlign.Right: w.X = right - w.Width; break;
                    case HmiAlign.Top: w.Y = top; break;
                    case HmiAlign.Middle: w.Y = Math.Round((top + bottom - w.Height) / 2); break;
                    default: w.Y = bottom - w.Height; break;
                }
            }
        }

        /// <summary>Equal gaps between the elements, across or down; the two outer ones stay.</summary>
        public static void Distribute(IReadOnlyCollection<HmiWidget> widgets, bool across)
        {
            if (widgets.Count < 3) return;
            double At(HmiWidget w) => across ? w.X : w.Y;
            double Size(HmiWidget w) => across ? w.Width : w.Height;
            var order = widgets.OrderBy(w => At(w) + Size(w) / 2).ToList();
            double from = At(order[0]), to = At(order[order.Count - 1]) + Size(order[order.Count - 1]);
            double gap = (to - from - order.Sum(Size)) / (order.Count - 1), at = from;
            foreach (var w in order)
            {
                if (!ReferenceEquals(w, order[0]) && !ReferenceEquals(w, order[order.Count - 1]))
                {
                    if (across) w.X = Math.Round(at);
                    else w.Y = Math.Round(at);
                }

                at += Size(w) + gap;
            }
        }

        /// <summary>The elements over all the others (drawn last) or under them, in their own order.</summary>
        public static void Reorder(List<HmiWidget> all, IReadOnlyCollection<HmiWidget> widgets, bool front)
        {
            var moved = all.Where(widgets.Contains).ToList();
            all.RemoveAll(moved.Contains);
            all.InsertRange(front ? all.Count : 0, moved);
        }

        /// <summary>
        /// Copies of <paramref name="part"/> for a screen, their upper left corner at (<paramref name="x"/>, <paramref name="y"/>)
        /// and together inside the panel. They are not put into the panel's list yet.
        /// </summary>
        public static List<HmiWidget> CopyTo(IReadOnlyCollection<HmiWidget> part, HmiPanelSettings panel, string screen, double x, double y)
        {
            if (part.Count == 0) return new List<HmiWidget>();
            double left = part.Min(w => w.X), top = part.Min(w => w.Y);
            double width = part.Max(w => w.X + w.Width) - left, height = part.Max(w => w.Y + w.Height) - top;
            double dx = Math.Max(0, Math.Min(x, panel.Width - width)) - left, dy = Math.Max(0, Math.Min(y, panel.Height - height)) - top;
            return part.Select(w =>
            {
                var c = w.Clone();
                c.X += dx;
                c.Y += dy;
                c.Screen = screen == panel.ScreenNames[0] ? string.Empty : screen;
                if (c.Kind == HmiWidget.Navigate && !panel.ScreenNames.Contains(c.Target)) c.Target = string.Empty;
                return c;
            }).ToList();
        }
    }
}
