using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using static RobotWin.Studio.Pcb.PcbForms;
using Track = RobotTwin.CoreSim.Pcb.Track;
using Path = System.IO.Path;
using Geometry = System.Windows.Media.Geometry;

namespace RobotWin.Studio.Pages
{
    public partial class PcbPage
    {
        // ================================================================ tools

        private void OnTool(object sender, RoutedEventArgs e)
        {
            string tag = (sender as FrameworkElement)?.Tag as string ?? string.Empty;
            if (tag.StartsWith("Dimension:", StringComparison.Ordinal) && Enum.TryParse<DimensionKind>(tag.Substring(10), out var kind))
            {
                // [flyout] a dimension kind from its group: the dimension tool with that kind
                Canvas.DimKind = kind;
                tag = nameof(PcbTool.Dimension);
            }

            if (Enum.TryParse<PcbTool>(tag, out var tool))
            {
                Show3D(false);
                Canvas.SetTool(tool);
                Canvas.Focus();
            }

            SyncTools();
        }

        private void SyncTools()
        {
            string current = Canvas.Tool == PcbTool.Dimension ? "Dimension:" + Canvas.DimKind : Canvas.Tool.ToString();   // [flyout] the dimension group's tags carry the kind
            foreach (var tb in _toolButtons)
            {
                Theme.ToolFlyout.Select(tb, current);   // [flyout] a group shows the tool picked by its key too
                string tag = tb.Tag as string ?? string.Empty;
                tb.IsChecked = tag.StartsWith("Dimension:", StringComparison.Ordinal) ? Canvas.Tool == PcbTool.Dimension : Enum.TryParse<PcbTool>(tag, out var t) && t == Canvas.Tool;
            }

            ToolDraw.IsChecked = DrawingTools.Contains(Canvas.Tool) || _drawPanel?.IsOpen == true;   // [overlays] the drawing strip open, or drawing
            _drawPanel?.Sync();

            UpdateToolOptions();

            if (Canvas.Tool == PcbTool.Outline || Canvas.Tool == PcbTool.Hole) ShowPanel(0);
        }

        private void OnZoneDrawn(object? sender, List<PcbPoint> pts)
        {
            var board = Board;
            var zone = new Zone { Net = Canvas.HighlightNet ?? "GND", Layer = Canvas.ActiveLayer, Outline = pts };
            if (!PcbDialogs.ZoneProperties(Owner, board, zone, true, out _)) return;
            Edit($"{zone.Net} dolgu alanı eklendi ({PcbLayers.DisplayName(zone.Layer)})", () =>
            {
                board.Zones.Add(zone);
                ZoneFiller.FillAll(board);
            });
            Canvas.Select(zone);
            Canvas.SetTool(PcbTool.Select);
        }

        private void OnOutlineDrawn(object? sender, List<PcbPoint> pts)
        {
            var board = Board;
            Edit("Kart kenarı çokgen olarak çizildi", () =>
            {
                board.Outline = pts.Select(p => new OutlinePoint(p.X, p.Y, Canvas.OutlineCornerRadius)).ToList();
                board.FitSizeToOutline();
            });
            Canvas.SetTool(PcbTool.Select);
            Canvas.Fit();
        }

        private void OnTextRequested(object? sender, PcbPoint at)
        {
            var board = Board;
            var text = new BoardText { Text = string.IsNullOrWhiteSpace(W.Schematic.Title) ? "ROBOTWIN" : W.Schematic.Title, X = at.X, Y = at.Y, Size = 1.5, Layer = Canvas.ActiveLayer == CopperLayer.Bottom ? GraphicLayer.SilkBottom : GraphicLayer.SilkTop };
            if (!PcbDialogs.TextProperties(Owner, text, true, out _)) return;
            Edit($"'{text.Text}' yazısı eklendi", () => board.Texts.Add(text));
            Canvas.Select(text);
        }

        private void EditItem(object item)
        {
            var board = Board;
            switch (item)
            {
                case Zone z:
                {
                    var copy = z.CloneSettings();
                    if (!PcbDialogs.ZoneProperties(Owner, board, copy, false, out bool delete)) return;
                    if (delete)
                    {
                        Edit($"{z.Net} dolgusu silindi", () => board.Zones.Remove(z));
                        return;
                    }

                    Edit($"{copy.Net} dolgusu güncellendi", () =>
                    {
                        z.Net = copy.Net;
                        z.Layer = copy.Layer;
                        z.Name = copy.Name;
                        z.Priority = copy.Priority;
                        z.Clearance = copy.Clearance;
                        z.MinWidth = copy.MinWidth;
                        z.PadConnection = copy.PadConnection;
                        z.ThermalGap = copy.ThermalGap;
                        z.ThermalSpokeWidth = copy.ThermalSpokeWidth;
                        z.IslandRemoval = copy.IslandRemoval;
                        z.MinIslandArea = copy.MinIslandArea;
                        ZoneFiller.FillAll(board);
                    });
                    return;
                }

                case BoardText t:
                {
                    // [textbox] the box's width and frame go into the dialog and come back with the rest
                    var copy = new BoardText { Text = t.Text, X = t.X, Y = t.Y, Size = t.Size, Thickness = t.Thickness, Layer = t.Layer, Rotation = t.Rotation, BoxWidth = t.BoxWidth, Border = t.Border };
                    if (!PcbDialogs.TextProperties(Owner, copy, false, out bool delete)) return;
                    Edit(delete ? "Yazı silindi" : "Yazı güncellendi", () =>
                    {
                        if (delete)
                        {
                            board.Texts.Remove(t);
                            return;
                        }

                        t.Text = copy.Text;
                        t.Size = copy.Size;
                        t.Thickness = copy.Thickness;
                        t.Layer = copy.Layer;
                        t.Rotation = copy.Rotation;
                        t.BoxWidth = copy.BoxWidth;
                        t.Border = copy.Border;
                    });
                    return;
                }

                case BoardGraphic { Shape: GraphicShape.Table } table:   // [table] Pages/PcbPage.Table.cs
                    EditTable(table);
                    return;

                case BoardComponent c:
                {
                    if (!PcbDialogs.ComponentProperties(Owner, c, out var r)) return;
                    Edit($"{c.RefDes} özellikleri güncellendi", () =>
                    {
                        c.X = r.X;
                        c.Y = r.Y;
                        c.Rotation = r.Rotation;
                        c.Side = r.Side;
                        c.Locked = r.Locked;
                    });
                    return;
                }

                default:
                    ShowPanel(0);
                    return;
            }
        }
    }
}
