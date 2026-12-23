using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Editor;
using Geometry = RobotTwin.CoreSim.Pcb.Geometry;

namespace RobotWin.Studio.Pcb
{
    /// <summary>Editing tools of the PCB canvas.</summary>
    public enum PcbTool
    {
        Select,
        Route,
        Zone,
        Measure,
        Text,
        Dimension,
        Outline,
        Hole,

        // [graphics] KiCad's drawing tools and the standalone via (Pcb/BoardCanvas.Graphics.cs)
        Line,
        Rectangle,
        Circle,
        Arc,
        Polygon,

        /// <summary>[bezier] A cubic Bézier curve: start, end, then its two control points.</summary>
        Bezier,

        /// <summary>[image] A reference picture picked from a file, placed where clicked.</summary>
        Image,

        /// <summary>[table] A table of cells, placed by its top-left corner, then filled in.</summary>
        Table,
        Via,

        /// <summary>[tuning] KiCad's length tuner: meanders on the clicked segment up to its pair's or group's length.</summary>
        Tune,

        /// <summary>[keepout] A rule area: drawn as a polygon like a zone.</summary>
        Keepout,

        /// <summary>[diffroute] KiCad's differential pair router: both nets of a pair laid together (Pcb/BoardCanvas.DiffPair.cs).</summary>
        DiffPair,

        /// <summary>[highlight] KiCad's Highlight Net tool: a click lights up the net under it; the same net or empty space clears it.</summary>
        Highlight,

        /// <summary>[eraser] Altium's and Eagle's delete tool: each click deletes what is under it (as the selection filter allows).</summary>
        Erase
    }

    /// <summary>
    /// Interactive 2D PCB editor: every copper layer of the stackup (active layer on top,
    /// others dimmed), zone fills, pads, vias, silkscreen, drawings, ratsnest and DRC
    /// markers; selection and dragging (parts, track segments with rubber-banding, vias,
    /// texts, holes), the DRC-aware interactive router, zone/outline polygon drawing,
    /// measuring, texts, dimensions and mounting holes.
    /// </summary>
    public sealed partial class BoardCanvas : FrameworkElement
    {
        // [theme] Around the board, the board and its ink follow the theme (Shell.CanvasColors); copper keeps its colours.
        private static Color Back => Shell.CanvasColors.PcbBack;
        private static Color Substrate => Shell.CanvasColors.PcbSubstrate;
        private static Color SubstrateEdge => Shell.CanvasColors.PcbEdge;
        private static readonly Color PadGold = Color.FromRgb(0xB8, 0xB8, 0xBE);
        private static Color Silk => Shell.CanvasColors.PcbSilk;
        private static Color Rats => Shell.CanvasColors.PcbRats;
        private static Color Accent => Shell.CanvasColors.Accent;
        private static readonly Color Danger = Color.FromRgb(0xE5, 0x48, 0x4D);
        private static readonly Color Warning = Color.FromRgb(0xD4, 0xA8, 0x4B);
        private static Color Drawing => Shell.CanvasColors.PcbDrawing;

        // Inner layers cycle through these (In1 green, In2 ochre, In3 violet, In4 teal …), so neighbours differ.
        private static readonly Color[] InnerColors =
        {
            Color.FromRgb(0x5E, 0x9A, 0x6E), Color.FromRgb(0xB0, 0x92, 0x4A), Color.FromRgb(0x92, 0x6E, 0xB2), Color.FromRgb(0x4E, 0x9C, 0xA2),
            Color.FromRgb(0xB0, 0x6A, 0x86), Color.FromRgb(0x8A, 0xA2, 0x4E), Color.FromRgb(0x6A, 0x7E, 0xC0), Color.FromRgb(0xC0, 0x7A, 0x4E)
        };

        /// <summary>Display colour of a copper layer.</summary>
        /// <summary>[net-colors] A net's own colour (Board.NetColors), or null.</summary>
        private static Color? NetColor(BoardDocument board, string? net)
        {
            if (board.NetColorOf(net) is not { } hex) return null;
            try
            {
                return (Color)ColorConverter.ConvertFromString(hex);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>[net-colors] The colour a net's copper is drawn in on a layer: its own when it has one, else the layer's.</summary>
        private static Color CopperColor(BoardDocument board, CopperLayer layer, string? net) => NetColor(board, net) ?? LayerColor(layer);

        public static Color LayerColor(CopperLayer layer) => layer switch
        {
            CopperLayer.Top => Color.FromRgb(0xB0, 0x82, 0x6A),
            CopperLayer.Bottom => Color.FromRgb(0x5A, 0x72, 0xB0),
            _ => InnerColors[((int)layer - (int)CopperLayer.In1) % InnerColors.Length]
        };

        private double _scale = 8;
        private Vector _offset = new Vector(40, 40);
        private PcbTool _tool = PcbTool.Select;
        private CopperLayer _activeLayer = CopperLayer.Top;
        private readonly List<object> _sel = new List<object>();

        /// <summary>The primary selected item (first of the selection).</summary>
        private object? _selected
        {
            get => _sel.Count > 0 ? _sel[0] : null;
            set
            {
                _sel.Clear();
                if (value != null) _sel.Add(value);
            }
        }
        private BoardComponent? _hover;
        private (double X, double Y) _cursor;
        private bool _panning;
        private Point _panStartPoint;
        private Vector _panStart;
        private readonly Dictionary<Zone, (object Key, StreamGeometry Geo)> _zoneGeo = new Dictionary<Zone, (object, StreamGeometry)>();

        public BoardCanvas()
        {
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
            Shell.WhileShown.Theme(this, InvalidateVisual);   // [theme] the board and its ink
        }

        // ================================================================ public state

        private BoardDocument? _board;

        public BoardDocument? Board
        {
            get => _board;
            set
            {
                if (!ReferenceEquals(_board, value))
                {
                    _sel.Clear();
                    CancelInteractions();
                }

                _board = value;
                if (_board != null && !_board.HasLayer(_activeLayer)) ActiveLayer = CopperLayer.Top;
                Refresh();
            }
        }

        public IReadOnlyList<DrcViolation> Violations { get; set; } = Array.Empty<DrcViolation>();

        /// <summary>The violation picked in the DRC list (drawn larger).</summary>
        public DrcViolation? FocusedViolation { get; set; }

        public PcbTool Tool => _tool;

        public CopperLayer ActiveLayer
        {
            get => _activeLayer;
            set
            {
                if (_activeLayer == value) return;
                _activeLayer = value;
                HiddenLayers.Remove(value);
                ActiveLayerChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
        }

        public HashSet<CopperLayer> HiddenLayers { get; } = new HashSet<CopperLayer>();
        public bool ShowSilk { get; set; } = true;
        public bool ShowRatsnest { get; set; } = true;
        public bool ShowZones { get; set; } = true;

        /// <summary>[zone-look] KiCad's zone display: pours drawn by their outline only (the copper under them shows).</summary>
        public bool ZoneOutlines { get; set; }

        /// <summary>[opacity] KiCad's Objects tab: how opaque tracks (with their teardrops), vias, pads and pours are drawn, 0–1.</summary>
        public double TrackOpacity { get; set; } = 1;
        public double ViaOpacity { get; set; } = 1;
        public double PadOpacity { get; set; } = 1;
        public double ZoneOpacity { get; set; } = 1;
        public bool ShowDrawings { get; set; } = true;
        public bool ShowPadNames { get; set; } = true;

        /// <summary>Draws the layers other than the active one faded (KiCad's high-contrast mode).</summary>
        public bool HighContrast { get; set; } = true;

        /// <summary>Snap grid in mm.</summary>
        public double GridSize { get; set; } = 0.635;

        /// <summary>Show lengths in mil instead of mm.</summary>
        public bool UseMil { get; set; }

        /// <summary>Net drawn highlighted (others faded); null for none.</summary>
        public string? HighlightNet { get; private set; }

        /// <summary>Corner radius applied to every vertex of a newly drawn board outline.</summary>
        public double OutlineCornerRadius { get; set; } = 1.0;

        public double HoleDrill { get; set; } = 3.2;
        public double HolePad { get; set; }

        public object? Selected => _selected;
        public BoardComponent? SelectedComponent => _selected as BoardComponent;
        public bool Routing => _tool == PcbTool.Route;
        public bool RouteInProgress => _routePts.Count > 0;

        // ================================================================ coordinates

        private Point S(double x, double y) => new Point(x * _scale + _offset.X, y * _scale + _offset.Y);
        private (double X, double Y) ToBoard(Point p) => ((p.X - _offset.X) / _scale, (p.Y - _offset.Y) / _scale);
        private double Snap(double v) => GridSize > 0 ? Math.Round(Math.Round(v / GridSize) * GridSize, 6) : v;

        // [origins] a point snaps to the grid as it runs through the board's grid origin (a step, dx or dy, keeps Snap)
        private double SnapX(double v) => SnapFrom(v, Board?.GridOrigin?.X ?? 0);

        private double SnapY(double v) => SnapFrom(v, Board?.GridOrigin?.Y ?? 0);

        private double SnapFrom(double v, double origin) => GridSize > 0 ? Math.Round(origin + Math.Round((v - origin) / GridSize) * GridSize, 6) : v;

        public string Length(double mm) => UseMil
            ? (mm / 0.0254).ToString("0.#", CultureInfo.CurrentCulture) + " mil"
            : mm.ToString("0.###", CultureInfo.CurrentCulture) + " mm";

        public void Fit()
        {
            if (Board == null || ActualWidth < 10) return;
            _scale = Math.Min((ActualWidth - 80) / Board.Width, (ActualHeight - 80) / Board.Height);
            _scale = Math.Max(1, _scale);
            _offset = new Vector((ActualWidth - Board.Width * _scale) / 2, (ActualHeight - Board.Height * _scale) / 2);
            InvalidateVisual();
        }

        /// <summary>[viewports] The view as it is now: its middle on the board and the width it shows (mm).</summary>
        public BoardViewport CurrentView(string name)
        {
            var (x, y) = ToBoard(new Point(ActualWidth / 2, ActualHeight / 2));
            return new BoardViewport { Name = name, X = Math.Round(x, 3), Y = Math.Round(y, 3), Width = Math.Round(ActualWidth / _scale, 3) };
        }

        /// <summary>[viewports] Goes back to a saved view: its middle in the middle, its width across the window.</summary>
        public void ShowView(BoardViewport v)
        {
            if (ActualWidth < 10 || v.Width <= 0) return;
            _scale = Math.Max(0.5, ActualWidth / v.Width);
            _offset = new Vector(ActualWidth / 2 - v.X * _scale, ActualHeight / 2 - v.Y * _scale);
            InvalidateVisual();
        }

        /// <summary>[crossprobe] Pans so a board point (mm) is in view when it is not (the zoom stays).</summary>
        public void EnsureVisible(double x, double y)
        {
            if (ActualWidth < 10) return;
            double sx = _offset.X + x * _scale, sy = _offset.Y + y * _scale;
            if (sx >= 40 && sy >= 40 && sx <= ActualWidth - 40 && sy <= ActualHeight - 40) return;
            _offset = new Vector(ActualWidth / 2 - x * _scale, ActualHeight / 2 - y * _scale);
            InvalidateVisual();
        }

        public void ZoomTo(double x, double y)
        {
            _scale = Math.Max(_scale, 14);
            _offset = new Vector(ActualWidth / 2 - x * _scale, ActualHeight / 2 - y * _scale);
            InvalidateVisual();
        }

        private static Pen P(Color c, double w, bool round = true)
        {
            var pen = new Pen(SymbolRenderer.Brush(c), w);
            if (round)
            {
                pen.StartLineCap = PenLineCap.Round;
                pen.EndLineCap = PenLineCap.Round;
                pen.LineJoin = PenLineJoin.Round;
            }

            pen.Freeze();
            return pen;
        }

        private static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

        private static Color A(Color c, double alpha) => Color.FromArgb((byte)Math.Max(0, Math.Min(255, alpha * 255)), c.R, c.G, c.B);

        private double Dip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

        private FormattedText Text(string s, double size, Color c, bool mono = false) =>
            new FormattedText(RobotWin.Studio.Shell.Lang.T(s), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, mono ? Typefaces.Mono : Typefaces.Ui, size, SymbolRenderer.Brush(c), Dip);

        private bool Visible(CopperLayer l) => !HiddenLayers.Contains(l);

        /// <summary>Opacity multiplier for an item of a net on a layer (highlight and high-contrast).</summary>
        private double Fade(string? net, CopperLayer? layer)
        {
            double f = 1;
            if (layer.HasValue && HighContrast && layer.Value != _activeLayer) f *= 0.45;
            if (HighlightNet != null)
            {
                bool hit = string.Equals(net, HighlightNet, StringComparison.OrdinalIgnoreCase);
                f = hit ? 1 : f * 0.3;
            }

            return f;
        }

        // ================================================================ measure and dimensions

        private PcbPoint? _measureA, _measureB;
        private PcbPoint? _dimA, _dimB;

        private void MeasureClick(double x, double y)
        {
            var p = Magnet(x, y);
            if (_measureA == null || _measureB != null)
            {
                _measureA = p;
                _measureB = null;
            }
            else
            {
                _measureB = p;
                double dx = p.X - _measureA.Value.X, dy = p.Y - _measureA.Value.Y;
                Say($"Ölçüm: {Length(Math.Sqrt(dx * dx + dy * dy))} · Δx {Length(Math.Abs(dx))} · Δy {Length(Math.Abs(dy))} · açı {Math.Atan2(-dy, dx) * 180 / Math.PI:0.#}°");
            }

            InvalidateVisual();
        }

        private void DrawMeasure(DrawingContext dc)
        {
            if (_tool != PcbTool.Measure || _measureA == null) return;
            var a = _measureA.Value;
            var b = _measureB ?? Magnet(_cursor.X, _cursor.Y);
            double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
            var pen = P(Accent, 1.4);
            var dash = new Pen(SymbolRenderer.Brush(A(Accent, (byte)0x70)), 1) { DashStyle = DashStyles.Dash };
            dash.Freeze();
            dc.DrawLine(dash, S(a.X, a.Y), S(b.X, a.Y));
            dc.DrawLine(dash, S(b.X, a.Y), S(b.X, b.Y));
            dc.DrawLine(pen, S(a.X, a.Y), S(b.X, b.Y));
            foreach (var p in new[] { a, b }) dc.DrawEllipse(null, pen, S(p.X, p.Y), 4, 4);
            string text = $"{Length(d)}\nΔx {Length(Math.Abs(dx))}  Δy {Length(Math.Abs(dy))}\n∠ {Math.Atan2(-dy, dx) * 180 / Math.PI:0.#}°";
            var ft = Text(text, 12, Silk, true);
            var at = S((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var box = new Rect(at.X + 10, at.Y + 6, ft.Width + 12, ft.Height + 8);
            dc.DrawRoundedRectangle(SymbolRenderer.Brush(A(Color.FromRgb(0x20, 0x20, 0x23), (byte)0xE8)), P(A(Accent, (byte)0x60), 1, false), box, 4, 4);
            dc.DrawText(ft, new Point(box.X + 6, box.Y + 4));
        }

        /// <summary>[dims] The kind the dimension tool places (KiCad's aligned, orthogonal, radial, leader, centre mark).</summary>
        public DimensionKind DimKind { get; set; } = DimensionKind.Aligned;

        private void DimensionClick(double x, double y)
        {
            var p = Magnet(x, y);
            if (_dimA == null)
            {
                _dimA = p;
            }
            else if (_dimB == null)
            {
                if (Math.Abs(p.X - _dimA.Value.X) + Math.Abs(p.Y - _dimA.Value.Y) < 1e-6) return;
                _dimB = p;
                if (DimKind is DimensionKind.Leader or DimensionKind.Center) PlaceDimension();   // two clicks are all they need
                else InvalidateVisual();
                return;
            }
            else
            {
                PlaceDimension();
                return;
            }

            InvalidateVisual();
        }

        private void PlaceDimension()
        {
            var dim = PreviewDimension()!;
            if (dim.Kind == DimensionKind.Leader)
            {
                // KiCad asks for the leader's note as it is placed
                string? note = Window.GetWindow(this) is { } owner ? RobotWin.Studio.Shell.Dialog.Prompt(owner, "Kılavuz", "Kılavuzun notu:", "Not") : "Not";
                if (note == null)
                {
                    _dimA = _dimB = null;
                    InvalidateVisual();
                    return;
                }

                dim.Text = note;
            }

            BeforeEdit?.Invoke(this, EventArgs.Empty);
            Board!.Dimensions.Add(dim);
            _dimA = _dimB = null;
            Edited(dim.Kind switch
            {
                DimensionKind.Leader => $"Kılavuz eklendi: {dim.Label(UseMil)}",
                DimensionKind.Center => "Merkez işareti eklendi",
                _ => $"Ölçü eklendi: {dim.Label(UseMil)}"
            });
        }

        private BoardDimension? PreviewDimension()
        {
            if (_dimA == null) return null;
            var a = _dimA.Value;
            var b = _dimB ?? Magnet(_cursor.X, _cursor.Y);
            var dim = new BoardDimension { Kind = DimKind, X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Offset = DimKind == DimensionKind.Radial ? 3 : 0 };
            if (_dimB == null || dim.Span < 1e-9) return dim;
            switch (DimKind)
            {
                case DimensionKind.Orthogonal:
                {
                    // KiCad: dragged above or below it measures across, to the side it measures up and down
                    double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
                    dim.Vertical = Math.Abs(_cursor.X - mx) > Math.Abs(_cursor.Y - my);
                    dim.Offset = Math.Round((dim.Vertical ? _cursor.X - a.X : _cursor.Y - a.Y) * 4) / 4;
                    break;
                }

                case DimensionKind.Radial:
                {
                    var (ux, uy) = dim.OffsetDirection();
                    dim.Offset = Math.Max(1, Math.Round(((_cursor.X - b.X) * ux + (_cursor.Y - b.Y) * uy) * 4) / 4);
                    break;
                }

                case DimensionKind.Aligned:
                {
                    var (nx, ny) = dim.OffsetDirection();
                    dim.Offset = Math.Round(((_cursor.X - a.X) * nx + (_cursor.Y - a.Y) * ny) * 4) / 4;
                    break;
                }
            }

            return dim;
        }

        private void DrawDimensionPreview(DrawingContext dc)
        {
            if (_tool != PcbTool.Dimension) return;
            var dim = PreviewDimension();
            if (dim == null || dim.Span < 1e-9) return;
            var pen = P(A(Accent, (byte)0xC0), 1);
            foreach (var s in RobotTwin.CoreSim.Pcb.Silk.DimensionStrokes(dim, UseMil)) dc.DrawLine(pen, S(s.X1, s.Y1), S(s.X2, s.Y2));
        }
    }
}
