using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Modeling
{
    public enum ModalKind
    {
        Move,
        Rotate,
        Scale,
        Extrude,
        Inset,

        /// <summary>K: a line drawn on the screen cuts through (Blender Knife through / Bisect); in object mode it slices the object in two.</summary>
        Knife,

        /// <summary>Ctrl+R: edge loops across a ring of quads.</summary>
        LoopCut,

        /// <summary>Wall thickness for the whole surface.</summary>
        Solidify,

        /// <summary>Ctrl+B: chamfer faces in place of the selected edges.</summary>
        Bevel
    }

    public sealed partial class ModelViewport
    {
        private enum Nav
        {
            None,
            Orbit,
            Pan,
            Zoom
        }

        private sealed class Modal
        {
            public ModalKind Kind;
            public int Axis = -1;
            public bool Plane;
            public string Typed = string.Empty;
            public bool FromGizmo;

            /// <summary>[ortadan-olcek] A scale begun in the middle: the drag's direction counts, not how far out it is.</summary>
            public bool? FromMiddle;
            public Point Start;
            public Vec3 Pivot;
            public Vec3? PlaneStart;
            public readonly List<(ModelObject O, Affine World)> Objects = new List<(ModelObject, Affine)>();
            public readonly Dictionary<int, Vec3> Verts = new Dictionary<int, Vec3>();

            /// <summary>[proportional] The points that move by a share: where each was and its share.</summary>
            public readonly Dictionary<int, (Vec3 P, double W)> Soft = new Dictionary<int, (Vec3, double)>();
            public Affine EW = Affine.Identity, EI = Affine.Identity;
            public PolyMesh? Base;
            public List<int> Faces = new List<int>();
            public Vec3 LocalDir;
            public Vec3 Dir;
            public double LocalPerWorld = 1;
            public double Width;
            public double LastScreenAngle;
            public double Angle;

            /// <summary>[gizmo] The turn shown and applied so far (typed or snapped), for the overlay's sector.</summary>
            public double Shown;
            public bool Individual;
            public string Header = string.Empty;

            // [tut-surukle] the pointer as the operator takes it (slower than the real one while Shift is down), the real one, the button held, and the
            // pointer not heeded until the next press (a typed value)
            public Point At, Raw;
            public bool Held, Waiting;
            public (ModalKind Kind, int Segments)? InHand;

            // [tut-surukle] what it has done so far (before snapping), and what it had when the view was last turned
            public double Value, KeptValue;
            public Vec3 Moved, Kept;
            public Vec3? KnifeAt, ViewAxis;

            /// <summary>[tut-surukle] Loop cut: how far the cuts stand from their even places (-1..1), and whether the edge's far end is the nearer one.</summary>
            public double Slide;
            public bool FromB;

            // knife: two screen points; 0 cut, 1 delete the right-hand side, 2 delete the left-hand side
            public Point? KnifeA;
            public Point KnifeB;
            public int KnifeMode;

            // loop cut: number of cuts and the preview of the new edges (world)
            public int Cuts = 1;
            public List<(int A, int B)> Edges = new List<(int, int)>();
            public (int A, int B)? Ring;
            public readonly List<(Vec3 A, Vec3 B)> Preview = new List<(Vec3, Vec3)>();

            /// <summary>Undo text when the operator confirms (overrides the default for its kind).</summary>
            public string? Done;
        }

        private Nav _nav;
        /// <summary>[kamera-akis] The view's navigation, once a frame (Theme/FrameDrag.cs).</summary>
        private Theme.FrameDrag? _navDrag;

        private Theme.FrameDrag NavDrag => _navDrag ??= new Theme.FrameDrag(this, ApplyNav);
        private Point? _press;
        private Point? _boxStart, _boxNow;
        private bool _boxExtend, _boxSubtract;
        private Point? _rightPress;
        private Modal? _modal;
        private Vec3? _measureA, _measureB;
        private Point? _altClick;
        private bool _measureFixed;

        public bool IsModal => _modal != null;

        // ================================================================ mouse

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            Focus();
            var p = e.GetPosition(this);
            if (_busy != null && e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                e.Handled = true;
                return;
            }

            if (_modal != null)
            {
                // [tut-surukle] the view turns and pans while an operator runs; a right click that drags nothing ends it
                if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))) BeginNav(p);
                else if (e.ChangedButton == MouseButton.Left) PressModal(p);
                else if (e.ChangedButton == MouseButton.Right) _rightPress = p;
                e.Handled = true;
                return;
            }

            if (SurfacePick != null && e.ChangedButton is MouseButton.Left or MouseButton.Right)
            {
                // [holes] placing: each click on an object's surface drills there; a right click stops
                if (e.ChangedButton == MouseButton.Right)
                {
                    EndSurfacePick();
                }
                else if (PickFace(p) is { } hit)
                {
                    SurfacePick(hit.ObjectId, hit.Point, hit.Normal);
                }
                else
                {
                    _ed.Status("Yüzey yok");
                }

                e.Handled = true;
                return;
            }

            if (e.ChangedButton == MouseButton.Left)
            {
                int nav = _overlay.HitNavigator(p, out var navAxis);
                if (nav != 0)
                {
                    if (nav == 1) ViewAlong(navAxis);
                    else if (nav == 3) ToggleOrtho();
                    else if (nav == 4) FrameAll();
                    else
                    {
                        _nav = Nav.Orbit;
                        NavDrag.Begin(p);
                        CaptureMouse();
                    }

                    e.Handled = true;
                    return;
                }
            }

            bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && alt))
            {
                // Alt+click without dragging selects a loop in edit mode; dragging still orbits
                _altClick = e.ChangedButton == MouseButton.Left && _ed.Mode == EditorMode.Edit ? p : null;
                BeginNav(p);
                e.Handled = true;
                return;
            }

            if (e.ChangedButton == MouseButton.Right)
            {
                _rightPress = p;
                e.Handled = true;
                return;
            }

            if (e.ChangedButton != MouseButton.Left) return;
            if (InHand && StartInHand(p))
            {
                _modal!.Held = true;
                e.Handled = true;
                return;
            }

            if (_ed.Tool == ModelTool.Measure)
            {
                MeasureClick(p);
                e.Handled = true;
                return;
            }

            if (GizmoVisible)
            {
                int g = _overlay.HitGizmo(p);
                if (g >= 0)
                {
                    var kind = _ed.Tool == ModelTool.Rotate ? ModalKind.Rotate : _ed.Tool == ModelTool.Scale ? ModalKind.Scale : ModalKind.Move;
                    int axis = g <= 2 ? g : g >= 4 ? g - 4 : -1;
                    StartModal(kind, p, true, axis, g >= 4);
                    e.Handled = true;
                    return;
                }
            }

            _press = p;
            _boxExtend = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            _boxSubtract = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            CaptureMouse();
            e.Handled = true;
        }

        private void BeginNav(Point p)
        {
            var mods = Keyboard.Modifiers;
            _nav = mods.HasFlag(ModifierKeys.Shift) ? Nav.Pan : mods.HasFlag(ModifierKeys.Control) ? Nav.Zoom : Nav.Orbit;
            NavDrag.Begin(p);
            CaptureMouse();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            // [toolbar] the navigator's icon buttons say what they do in a tooltip
            int navHover = _overlay.HitNavigator(p, out _);
            object? tip = navHover == 3 ? Shell.Lang.T("Perspektif / ortografik (5)") : navHover == 4 ? Shell.Lang.T("Hepsini sığdır (Home)") : null;
            if (!Equals(ToolTip, tip)) ToolTip = tip;
            if (_nav == Nav.None && _rightPress is { } rightFrom && e.RightButton == MouseButtonState.Pressed && (p - rightFrom).Length > 4)
            {
                // [robot-test] a right drag pans, in the three 3D editors alike; a right click without moving opens the menu
                _rightPress = null;
                _nav = Nav.Pan;
                NavDrag.Begin(rightFrom);
                CaptureMouse();
            }

            if (_nav != Nav.None)
            {
                return;   // [kamera-akis] the next frame takes it, where the pointer is then
            }

            if (_modal != null)
            {
                MoveModal(p);
                return;
            }

            if (SurfacePick != null) FollowSurface(p);
            if (_press is { } start && e.LeftButton == MouseButtonState.Pressed)
            {
                if (_boxStart == null && (p - start).Length > 4) _boxStart = start;
                if (_boxStart != null)
                {
                    _boxNow = p;
                    _overlay.InvalidateVisual();
                }

                return;
            }

            if (_ed.Tool == ModelTool.Measure && _measureA != null && !_measureFixed)
            {
                _measureB = PickSurfacePoint(p);
                RefreshOverlays();
                return;
            }

            if (GizmoVisible)
            {
                int hot = _overlay.HitGizmo(p);
                if (hot != HotAxis)
                {
                    HotAxis = hot;
                    _overlay.InvalidateVisual();
                }
            }
        }

        /// <summary>[kamera-akis] A navigation step by what the pointer moved (pixels).</summary>
        private void ApplyNav(Vector d)
        {
            if (_nav == Nav.None) return;
            switch (_nav)
            {
                case Nav.Orbit:
                    Cam.Yaw -= d.X * 0.0085;
                    Cam.Pitch = Math.Max(-Math.PI / 2 + 1e-4, Math.Min(Math.PI / 2 - 1e-4, Cam.Pitch + d.Y * 0.0085));
                    if (Cam.Ortho && ViewName != "Ortografik")
                    {
                        Cam.Ortho = false;
                    }

                    ViewName = Cam.Ortho ? "Ortografik" : "Perspektif";
                    break;
                case Nav.Pan:
                    double px = Cam.PixelSize(Cam.Target);
                    Cam.Target = Cam.Target - Cam.Right * (d.X * px) + Cam.Up * (d.Y * px);
                    break;
                case Nav.Zoom:
                    ZoomBy(Math.Exp(d.Y * 0.01), new Point(Cam.Width / 2, Cam.Height / 2));
                    return;
            }

            UpdateCamera();
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_nav != Nav.None && (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Left || e.ChangedButton == MouseButton.Right))
            {
                NavDrag.End(p);   // [kamera-akis] where it was let go
                _nav = Nav.None;
                if (_modal != null)
                {
                    RebaseModal(p);
                    return;   // (the operator goes on, and keeps the mouse)
                }

                ReleaseMouseCapture();
                if (_altClick is { } ac && e.ChangedButton == MouseButton.Left && (p - ac).Length < 4) SelectLoopAt(p, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                _altClick = null;
                return;
            }

            if (_modal != null)
            {
                if (e.ChangedButton == MouseButton.Left) ReleaseModal(p);
                else if (e.ChangedButton == MouseButton.Right && _rightPress != null)
                {
                    _rightPress = null;
                    CancelModal();
                }

                return;
            }

            if (e.ChangedButton == MouseButton.Right && _rightPress is { } rp)
            {
                _rightPress = null;
                if (_armed != null) Disarm();
                else if ((p - rp).Length < 6) ContextMenuRequested?.Invoke(p);
                return;
            }

            if (e.ChangedButton != MouseButton.Left || _press == null) return;
            var start = _press.Value;
            _press = null;
            ReleaseMouseCapture();
            if (_boxStart != null && _boxNow != null)
            {
                var r = new Rect(_boxStart.Value, _boxNow.Value);
                _boxStart = null;
                _boxNow = null;
                BoxSelect(r, _boxExtend, _boxSubtract);
                _overlay.InvalidateVisual();
                return;
            }

            _boxStart = null;
            _boxNow = null;
            bool extend = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            if (_ed.Mode == EditorMode.Edit)
            {
                EditClick(start, extend);
                return;
            }

            var id = PickObject(start);
            if (id == null)
            {
                if (!extend) _ed.Select(null);
            }
            else _ed.Select(id, extend);
        }

        private static double ClampDistance(double d) => Math.Max(0.5, Math.Min(50000, d));

        private Theme.FrameZoom? _wheelZoom;
        private Point _zoomAt;
        private (Point At, long Ticks, Vec3 Place)? _zoomPlace;

        /// <summary>
        /// [yaklasma] Nears or leaves what is under a screen point, which stays there. It went to the middle of the orbit, a place nobody sees: where
        /// that had come to lie behind a part, the eye went in through the part's front and out at its back, and everything was gone.
        /// </summary>
        private void ZoomBy(double k, Point screen)
        {
            long now = Environment.TickCount64;
            if (_zoomPlace is not { } last || (last.At - screen).Length > 2 || now - last.Ticks > 300) last = (screen, now, ZoomPlace(screen));
            _zoomPlace = (last.At, now, last.Place);
            Cam.ZoomAbout(last.Place, k, 0.5, 50000);
            UpdateCamera();
            if (_modal != null && _nav == Nav.None) RebaseModal(screen);
        }

        /// <summary>
        /// [yaklasma] The snapshot's check: forty notches of the wheel on a part with the orbit's middle far behind it, and back. How far the place under
        /// the pointer strayed (px), how near the eye came to it, and whether it ever went behind the eye; and what one camera move costs (ms).
        /// </summary>
        internal string NavigationCheck(bool low)
        {
            var log = new System.Text.StringBuilder();
            var p = new Point(Cam.Width / 2 + 20, Cam.Height / 2 + 10);
            Cam.Target += Cam.Forward * 150;
            Cam.Distance += 150;
            UpdateCamera();
            var (hit, _, place, _) = RayPick(p);
            double before = (place - Cam.Position).Length, strayed = 0, least = double.PositiveInfinity;
            bool behind = hit == null;
            foreach (double k in Enumerable.Repeat(0.85, 40).Concat(Enumerable.Repeat(1 / 0.85, 40)))
            {
                ZoomBy(k, p);
                var (s, _, seen) = Cam.Project(place);
                behind |= !seen;
                if (seen) strayed = Math.Max(strayed, (s - p).Length);
                least = Math.Min(least, (place - Cam.Position).Length);
            }

            log.AppendLine(FormattableString.Invariant($"zoom: the place strayed {strayed:0.000} px, nearest {least:0.000} mm, {(behind ? "LOST" : "never lost")}; from {before:0.0} mm back to {(place - Cam.Position).Length:0.0}"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 300; i++)
            {
                Cam.Target += Cam.Right * 0.05;
                UpdateCamera();
            }

            log.AppendLine(FormattableString.Invariant($"a camera move: {clock.Elapsed.TotalMilliseconds / 300:0.00} ms"));
            clock.Restart();
            for (int i = 0; i < 300; i++) BuildGrid();
            log.AppendLine(FormattableString.Invariant($"of it the floor: {clock.Elapsed.TotalMilliseconds / 300:0.00} ms"));
            if (low)
            {
                Cam.Pitch = 0.12;
                Cam.Distance *= 0.6;
                UpdateCamera();
            }

            return log.ToString();
        }

        /// <summary>[agir-parca] The snapshot's check: the view turned a little every frame for a second and a half, and how far apart the frames came.</summary>
        internal void TurnCheck(Action<string> done)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Shell.Perf.BeginRecording();
            void Frame(object? sender, EventArgs e)
            {
                Cam.Yaw += 0.01;
                using (Shell.Perf.Measure("view")) UpdateCamera();
                if (clock.ElapsedMilliseconds < 2000) return;
                System.Windows.Media.CompositionTarget.Rendering -= Frame;
                done(Shell.Perf.EndRecording() + "\n");
            }

            System.Windows.Media.CompositionTarget.Rendering += Frame;
        }

        /// <summary>The place under a screen point: a surface, else as deep as what there is to see, else the floor.</summary>
        private Vec3 ZoomPlace(Point screen)
        {
            var (hit, _, point, _) = RayPick(screen);
            if (hit != null) return point;
            var (origin, way) = Cam.Ray(screen);
            double ahead = way.Dot(Cam.Forward);
            var all = VisibleBounds();
            if (!all.IsEmpty && (all.Center - Cam.Position).Dot(Cam.Forward) is > 0 and var deep) return origin + way * ((Cam.Ortho ? (all.Center - origin).Dot(Cam.Forward) : deep) / ahead);
            if (Cam.OnPlane(screen, Vec3.Zero, Vec3.UnitZ) is { } floor && (floor - Cam.Position).Length < 20 * Cam.Distance) return floor;
            return origin + way * ((Cam.Ortho ? (Cam.Target - origin).Dot(Cam.Forward) : Cam.Distance) / ahead);
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            bool zoom = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);   // [tut-surukle] where the wheel is the operator's, Ctrl gives it back to the view
            if (!zoom && _modal is { Kind: ModalKind.Move or ModalKind.Rotate or ModalKind.Scale } pm && Proportional && _ed.Mode == EditorMode.Edit)
            {
                // [proportional] Blender: the wheel grows or shrinks the circle of influence while moving
                ProportionalRadius = Math.Max(0.01, Math.Min(1e5, ProportionalRadius * Math.Pow(1.15, Math.Sign(e.Delta))));
                RefreshSoft(pm);
                UpdateModal(pm.At);
                e.Handled = true;
                return;
            }

            if (!zoom && _modal is { Kind: ModalKind.LoopCut or ModalKind.Bevel } lc)   // [fillet] the wheel sets a bevel's segments too
            {
                if (lc.Kind == ModalKind.LoopCut) lc.Typed = string.Empty;   // [pah-olcu] its typed number is the count itself; a bevel's is its width and stays
                lc.Cuts = Math.Max(1, Math.Min(64, lc.Cuts + Math.Sign(e.Delta)));
                UpdateModal(lc.At);
                e.Handled = true;
                return;
            }

            _zoomAt = e.GetPosition(this);
            (_wheelZoom ??= new Theme.FrameZoom(k => ZoomBy(k, _zoomAt))).Add(Math.Pow(0.85, e.Delta / 120.0));
            e.Handled = true;
        }

        // ================================================================ keyboard (modal operators)

        /// <summary>[delik-birak] The holes' placing ends: by a right click, by Escape, or with the part it was for.</summary>
        internal void EndSurfacePick()
        {
            if (SurfacePick == null) return;
            SurfacePick = null;
            SurfaceRings = null;
            SurfaceSpot = null;
            _overlay.InvalidateVisual();
            _ed.Status("Delik yerleştirme bitti");
        }

        /// <summary>Keys while a modal operator or the measure tool is active. Returns true when consumed.</summary>
        public bool HandleModalKey(KeyEventArgs e)
        {
            if (_busy != null) return true;   // [agir-parca]
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (_modal == null)
            {
                if (key == Key.Escape && SurfacePick != null)
                {
                    EndSurfacePick();
                    return true;
                }

                if (key == Key.Escape && _measureA != null)
                {
                    ClearMeasure();
                    return true;
                }

                if (!InHand) return false;
                if (key == Key.Escape)
                {
                    Disarm();
                    return true;
                }

                // [tut-surukle] a number with an operator in hand is its value: no drag at all
                bool number = (key >= Key.D0 && key <= Key.D9) || (key >= Key.NumPad0 && key <= Key.NumPad9) || key is Key.OemMinus or Key.Subtract or Key.OemPeriod or Key.Decimal or Key.OemComma;
                if (!number || Keyboard.Modifiers != ModifierKeys.None || Pivot() is not { } middle || !StartInHand(Cam.ProjectPoint(middle))) return false;
                _modal!.Waiting = true;
            }

            bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            switch (key)
            {
                case Key.Escape:
                    CancelModal();
                    return true;
                case Key.Enter:
                case Key.Space:
                    ConfirmModal();
                    return true;
                case Key.C when _modal.Kind == ModalKind.Knife && _ed.Mode == EditorMode.Edit:
                    _modal.KnifeMode = (_modal.KnifeMode + 1) % 3;
                    UpdateModal(_modal.At);
                    return true;
                case Key.OemPlus when _modal.Kind is ModalKind.LoopCut or ModalKind.Bevel:
                case Key.Add when _modal.Kind is ModalKind.LoopCut or ModalKind.Bevel:
                case Key.OemMinus when _modal.Kind is ModalKind.LoopCut or ModalKind.Bevel:
                case Key.Subtract when _modal.Kind is ModalKind.LoopCut or ModalKind.Bevel:
                    if (_modal.Kind == ModalKind.LoopCut) _modal.Typed = string.Empty;
                    _modal.Cuts = Math.Max(1, Math.Min(64, _modal.Cuts + (key == Key.OemPlus || key == Key.Add ? 1 : -1)));
                    UpdateModal(_modal.At);
                    return true;
                case Key.X:
                case Key.Y:
                case Key.Z:
                {
                    if (_modal.Kind != ModalKind.Move && _modal.Kind != ModalKind.Rotate && _modal.Kind != ModalKind.Scale) return true;
                    int axis = key == Key.X ? 0 : key == Key.Y ? 1 : 2;
                    if (_modal.Axis == axis && _modal.Plane == shift)
                    {
                        _modal.Axis = -1;
                        _modal.Plane = false;
                    }
                    else
                    {
                        _modal.Axis = axis;
                        _modal.Plane = shift && _modal.Kind != ModalKind.Rotate;
                    }

                    _modal.PlaneStart = null;
                    UpdateModal(_modal.At);
                    return true;
                }

                case Key.I when _modal.Kind == ModalKind.Inset:
                    _modal.Individual = !_modal.Individual;
                    UpdateModal(_modal.At);
                    return true;
                case Key.Back:
                    if (_modal.Typed.Length > 0) _modal.Typed = _modal.Typed.Substring(0, _modal.Typed.Length - 1);
                    UpdateModal(_modal.At);
                    return true;
                case Key.OemMinus:
                case Key.Subtract:
                    _modal.Typed = _modal.Typed.StartsWith("-", StringComparison.Ordinal) ? _modal.Typed.Substring(1) : "-" + _modal.Typed;
                    UpdateModal(_modal.At);
                    return true;
                case Key.OemPeriod:
                case Key.Decimal:
                case Key.OemComma:
                    if (!_modal.Typed.Contains('.')) _modal.Typed += ".";
                    UpdateModal(_modal.At);
                    return true;
            }

            int digit = key >= Key.D0 && key <= Key.D9 ? key - Key.D0 : key >= Key.NumPad0 && key <= Key.NumPad9 ? key - Key.NumPad0 : -1;
            if (digit >= 0)
            {
                _modal.Typed += digit.ToString(CultureInfo.InvariantCulture);
                UpdateModal(_modal.At);
                return true;
            }

            // swallow other keys while modal (no accidental shortcuts)
            return true;
        }

        // ================================================================ modal operators

        /// <summary>G / R / S (and the gizmo): starts an interactive transform of the selection.</summary>
        public bool StartModal(ModalKind kind, Point? at = null, bool fromGizmo = false, int axis = -1, bool plane = false)
        {
            if (_modal != null) return false;
            var p = at ?? (IsMouseOver ? Mouse.GetPosition(this) : new Point(ActualWidth / 2, ActualHeight / 2));
            Disarm();
            var m = new Modal { Kind = kind, Start = p, At = p, Raw = p, FromGizmo = fromGizmo, Axis = axis, Plane = plane };
            if (_ed.Mode == EditorMode.Edit)
            {
                var ent = EditEntry;
                if (ent == null) return false;
                if (kind == ModalKind.Extrude && _ed.SelectedFaceList().Count == 0 && _ed.SelectedEdges().Count > 0)
                {
                    // edges (vertex / edge mode): faces grow off the selected edges and their copies move (Blender E)
                    _ed.BeginChange();
                    var r = MeshCut.ExtrudeEdges(_ed.EditMesh!, _ed.SelectedEdges());
                    _ed.SelFaces.Clear();
                    _ed.SelVerts.Clear();
                    _ed.SelVerts.UnionWith(r.Vertices);
                    RefreshEditMesh();
                    if (StartModal(ModalKind.Move, p))
                    {
                        _modal!.Done = "Kenarlar çıkarıldı (extrude)";
                        return true;
                    }

                    _ed.CancelChange();
                    return false;
                }

                if (kind == ModalKind.Bevel && _ed.SelectedEdges().Count == 0)
                {
                    _ed.Status("Kenar seçilmedi");
                    return false;
                }

                if (kind == ModalKind.Knife || kind == ModalKind.LoopCut || kind == ModalKind.Solidify || kind == ModalKind.Bevel)
                {
                    m.Edges = kind == ModalKind.Bevel ? _ed.SelectedEdges() : new List<(int, int)>();
                    if (kind == ModalKind.Bevel)
                    {
                        m.Cuts = NextBevelSegments;   // [fillet] 1: a chamfer; more: a round
                        NextBevelSegments = 1;
                    }
                    _ed.BeginChange();
                    m.Base = _ed.EditMesh!.Clone();
                    m.Faces = kind == ModalKind.Knife || kind == ModalKind.Solidify ? _ed.SelectedFaceList() : new List<int>();   // [shell] the faces a shell opens
                    m.EW = ent.World;
                    m.EI = ent.Inverse;
                    m.LocalPerWorld = 1 / Math.Max(1e-9, Math.Pow(Math.Abs(m.EW.Determinant), 1.0 / 3));
                    m.Pivot = Pivot() ?? m.EW.Apply(m.Base.Bounds.Center);
                    _modal = m;
                    CaptureMouse();
                    UpdateModal(p);
                    return true;
                }

                if (kind == ModalKind.Extrude || kind == ModalKind.Inset)
                {
                    var faces = _ed.SelectedFaceList();
                    if (faces.Count == 0)
                    {
                        _ed.Status("Yüz seçilmedi");
                        return false;
                    }

                    _ed.BeginChange();
                    m.Base = _ed.EditMesh!.Clone();
                    m.Faces = faces;
                    m.EW = ent.World;
                    m.EI = ent.Inverse;
                    m.LocalDir = MeshEdit.AverageNormal(m.Base, faces);
                    if (m.LocalDir.Length < 0.5) m.LocalDir = m.Base.FaceNormal(faces[0]);
                    var wd = m.EW.ApplyVector(m.LocalDir);
                    m.LocalPerWorld = 1 / Math.Max(1e-9, wd.Length);
                    m.Dir = wd.Normalized();
                    var c = Vec3.Zero;
                    var vs = MeshEdit.VerticesOfFaces(m.Base, faces);
                    foreach (int v in vs) c += m.EW.Apply(m.Base.Vertices[v]);
                    m.Pivot = c / Math.Max(1, vs.Count);
                }
                else
                {
                    var vs = _ed.SelectedVertexSet();
                    if (vs.Count == 0)
                    {
                        _ed.Status("Seçim yok");
                        return false;
                    }

                    _ed.BeginChange();
                    m.EW = ent.World;
                    m.EI = ent.Inverse;
                    foreach (int v in vs) m.Verts[v] = _ed.EditMesh!.Vertices[v];
                    m.Pivot = Pivot() ?? Vec3.Zero;
                    if (kind is ModalKind.Move or ModalKind.Rotate or ModalKind.Scale) RefreshSoft(m);   // [proportional]
                }
            }
            else
            {
                if (kind == ModalKind.Extrude || kind == ModalKind.Inset) return false;
                if (kind == ModalKind.LoopCut || kind == ModalKind.Solidify || kind == ModalKind.Bevel)
                {
                    _ed.Status((kind == ModalKind.LoopCut ? "Halka kesim" : kind == ModalKind.Bevel ? "Pah kırma" : "Kalınlık verme") + " düzenleme modunda çalışır (Tab)");
                    return false;
                }

                if (kind == ModalKind.Knife)
                {
                    var target = _ed.Active;
                    if (target == null || !ModelEditor.IsMeshLike(target))
                    {
                        _ed.Status("Seçim yok");
                        return false;
                    }

                    m.Objects.Add((target, _ed.Doc.WorldMatrix(target)));
                    m.Pivot = ModelOps.WorldBounds(_ed.Doc, new[] { target }).Center;
                    _modal = m;
                    CaptureMouse();
                    UpdateModal(p);
                    return true;
                }

                var roots = _ed.SelectedRoots();
                if (roots.Count == 0)
                {
                    _ed.Status("Seçim yok");
                    return false;
                }

                _ed.BeginChange();
                foreach (var o in roots) m.Objects.Add((o, _ed.Doc.WorldMatrix(o)));
                m.Pivot = Pivot() ?? Vec3.Zero;
            }

            var ps = Cam.ProjectPoint(m.Pivot);
            m.LastScreenAngle = Math.Atan2(p.Y - ps.Y, p.X - ps.X);
            _modal = m;
            CaptureMouse();
            UpdateModal(p);
            return true;
        }

        /// <summary>Shift+D: the copies were just made inside an open undo step; move them right away.</summary>
        public void StartModalAfterDuplicate()
        {
            if (!StartModal(ModalKind.Move)) _ed.CommitChange("Çoğaltıldı", ModelChange.All);
        }

        /// <summary>Feeds a mouse position to the running modal operator (scripted demos).</summary>
        public void SimulateModal(Point p)
        {
            if (_modal == null) return;
            _modal.At = _modal.Raw = p;
            UpdateModal(p);
        }

        /// <summary>A left click while a modal operator runs (scripted demos): the knife's first point, otherwise confirm.</summary>
        public void SimulateClick(Point p)
        {
            if (_modal == null) return;
            if (_modal.Kind == ModalKind.Knife && _modal.KnifeA == null)
            {
                _modal.KnifeA = p;
                UpdateModal(p);
                return;
            }

            UpdateModal(p);
            ConfirmModal();
        }

        private double? Typed()
        {
            if (_modal == null || _modal.Typed.Length == 0 || _modal.Typed == "-" || _modal.Typed == ".") return null;
            return double.TryParse(_modal.Typed, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : (double?)null;
        }

        private bool SnapActive => Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ^ _ed.SnapOn;

        private static Vec3 AxisVec(int a) => a == 0 ? Vec3.UnitX : a == 1 ? Vec3.UnitY : Vec3.UnitZ;

        private static string AxisName(int a) => a == 0 ? "X" : a == 1 ? "Y" : "Z";

        /// <summary>Movement of the mouse projected onto a world direction through the pivot (world units).</summary>
        private double AlongDirection(Point p, Point start, Vec3 pivot, Vec3 dir)
        {
            double px = Cam.PixelSize(pivot), unit = px * 10;
            var s0 = Cam.ProjectPoint(pivot);
            var s1 = Cam.ProjectPoint(pivot + dir * unit);
            var sv = (s1 - s0) / unit; // pixels per world unit
            double len = sv.Length;
            var md = p - start;
            if (len < 0.02 / px) return -md.Y * px;   // [tut-surukle] it points at the eye: up is out

            // [tut-surukle] seen nearly from its end a pixel of it is a long way: no more than three times the pointer's own
            return (md.X * sv.X + md.Y * sv.Y) / (len * Math.Max(len, 0.33 / px));
        }

        private void UpdateModal(Point p)
        {
            var m = _modal;
            if (m == null) return;
            double grid = Math.Max(1e-6, _ed.Doc.GridMm);
            double? typed = Typed();
            bool snap = SnapActive;
            string typedText = m.Typed.Length > 0 ? $"[{m.Typed}|]  " : string.Empty;
            string hint = m.Soft.Count > 0 || (Proportional && _ed.Mode == EditorMode.Edit) ? $"   ·   orantılı {ProportionalRadius:0.##} mm" : string.Empty;
            Affine t;
            switch (m.Kind)
            {
                case ModalKind.Move:
                {
                    Vec3 d;
                    if (m.Axis >= 0 && !m.Plane)
                    {
                        var a = AxisVec(m.Axis);
                        double amount = typed ?? m.Kept.Dot(a) + AlongDirection(p, m.Start, m.Pivot, a);
                        m.Moved = a * amount;
                        if (snap && typed == null) amount = Math.Round(amount / grid) * grid;
                        d = a * amount;
                        m.Header = $"Taşı ({AxisName(m.Axis)} ekseni): {typedText}{amount:0.###} mm" + hint;
                    }
                    else if (m.Axis >= 0 && m.Plane)
                    {
                        var n = AxisVec(m.Axis);
                        var hit = Cam.OnPlane(p, m.Pivot, n);
                        m.PlaneStart ??= Cam.OnPlane(m.Start, m.Pivot, n);
                        d = hit != null && m.PlaneStart != null ? m.Kept + hit.Value - m.PlaneStart.Value : m.Kept;
                        m.Moved = d;
                        if (snap) d = new Vec3(Math.Round(d.X / grid) * grid, Math.Round(d.Y / grid) * grid, Math.Round(d.Z / grid) * grid);
                        d -= n * d.Dot(n);
                        m.Header = $"Taşı ({AxisName(m.Axis)} hariç): ΔX {d.X:0.###}  ΔY {d.Y:0.###}  ΔZ {d.Z:0.###} mm" + hint;
                    }
                    else if (typed != null)
                    {
                        d = Vec3.UnitX * typed.Value;
                        m.Header = $"Taşı (X): {typedText}{typed.Value:0.###} mm" + hint;
                    }
                    else
                    {
                        double px = Cam.PixelSize(m.Pivot);
                        var md = p - m.Start;
                        d = m.Kept + Cam.Right * (md.X * px) - Cam.Up * (md.Y * px);
                        m.Moved = d;
                        if (snap) d = new Vec3(Math.Round(d.X / grid) * grid, Math.Round(d.Y / grid) * grid, Math.Round(d.Z / grid) * grid);
                        m.Header = $"Taşı: ΔX {d.X:0.###}  ΔY {d.Y:0.###}  ΔZ {d.Z:0.###} mm" + hint;
                    }

                    t = Affine.Translate(d);
                    break;
                }

                case ModalKind.Rotate:
                {
                    var axis = m.Axis >= 0 ? AxisVec(m.Axis) : m.ViewAxis ??= Cam.Forward;
                    var ps = Cam.ProjectPoint(m.Pivot);
                    double sa = Math.Atan2(p.Y - ps.Y, p.X - ps.X);
                    double diff = sa - m.LastScreenAngle;
                    while (diff > Math.PI) diff -= 2 * Math.PI;
                    while (diff < -Math.PI) diff += 2 * Math.PI;
                    m.LastScreenAngle = sa;
                    m.Angle += diff * 180 / Math.PI;
                    double sign = axis.Dot(Cam.Forward) >= 0 ? 1 : -1;
                    double deg = typed ?? m.Angle * sign;
                    m.Value = deg;
                    // [grid] the rotate step of Grid and Snap, shared with Montaj and Dünya (15° unless set)
                    double turnStep = RobotWin.Studio.Shell.AppSettings.Current.WorldRotateStep > 0 ? RobotWin.Studio.Shell.AppSettings.Current.WorldRotateStep : 15;
                    if (snap && typed == null) deg = Math.Round(deg / turnStep) * turnStep;
                    m.Shown = deg;
                    t = Affine.Translate(m.Pivot) * Affine.Rotate(axis, deg) * Affine.Translate(-m.Pivot);
                    m.Header = $"Döndür ({(m.Axis >= 0 ? AxisName(m.Axis) + " ekseni" : "görüş ekseni")}): {typedText}{deg:0.##}°" + hint;
                    break;
                }

                case ModalKind.Scale:
                {
                    var ps = Cam.ProjectPoint(m.Pivot);
                    double d0 = (m.Start - ps).Length;
                    m.FromMiddle ??= d0 < Shell.ScaleDrag.LeastLever;
                    double f;
                    if (typed is { } given) f = given;
                    else if (m.FromGizmo && m.Axis >= 0 && !m.Plane && d0 > 1)
                    {
                        // an axis's own handle goes with the pointer along that axis, whatever it does beside it
                        double along = Vector.Multiply(p - m.Start, m.Start - ps) / d0;
                        f = m.FromMiddle == true ? Shell.ScaleDrag.FromMiddle(along, 0) : Shell.ScaleDrag.ByLever(d0, d0 + along);
                    }
                    else f = m.FromMiddle == true ? Shell.ScaleDrag.FromMiddle(p.X - m.Start.X, p.Y - m.Start.Y) : Shell.ScaleDrag.ByLever(d0, (p - ps).Length);
                    m.Value = f;
                    if (snap && typed == null) f = Shell.ScaleDrag.ToTenth(f);
                    var s = m.Axis < 0 ? new Vec3(f, f, f) :
                        m.Plane ? new Vec3(m.Axis == 0 ? 1 : f, m.Axis == 1 ? 1 : f, m.Axis == 2 ? 1 : f) :
                        new Vec3(m.Axis == 0 ? f : 1, m.Axis == 1 ? f : 1, m.Axis == 2 ? f : 1);
                    t = Affine.Translate(m.Pivot) * Affine.Scale(s) * Affine.Translate(-m.Pivot);
                    string ax = m.Axis < 0 ? string.Empty : m.Plane ? $" ({AxisName(m.Axis)} hariç)" : $" ({AxisName(m.Axis)} ekseni)";
                    m.Header = $"Ölçekle{ax}: {typedText}{f:0.###}" + hint;
                    break;
                }

                case ModalKind.Extrude:
                {
                    double amount = m.Value = typed ?? m.KeptValue + AlongDirection(p, m.Start, m.Pivot, m.Dir);
                    if (snap && typed == null) amount = Math.Round(amount / grid) * grid;
                    var mesh = m.Base!.Clone();
                    var r = MeshEdit.ExtrudeFaces(mesh, m.Faces, amount * m.LocalPerWorld, m.LocalDir);
                    _ed.SetEditMesh(mesh);
                    _ed.SelectResult(r);
                    m.Header = $"Çıkar (normal yönünde): {typedText}{amount:0.###} mm";
                    RefreshEditMesh();
                    return;
                }

                case ModalKind.Knife:
                {
                    m.KnifeB = p;
                    m.KnifeAt = m.KnifeA is { } ka ? Cam.OnPlane(ka, m.Pivot, Cam.Forward) : null;
                    bool edit = _ed.Mode == EditorMode.Edit;
                    string what = !edit ? "Dilimle: nesne iki kapalı parçaya ayrılır"
                        : m.KnifeMode == 0 ? (m.Faces.Count > 0 ? "Bıçak: seçili yüzleri keser" : "Bıçak: tüm ağı keser")
                        : m.KnifeMode == 1 ? "Bıçak: kesip çizginin sağ tarafını siler (kesit kapatılır)"
                        : "Bıçak: kesip çizginin sol tarafını siler (kesit kapatılır)";
                    m.Header = what;
                    RefreshOverlays();
                    return;
                }

                case ModalKind.LoopCut:
                {
                    PlaceLoop(m, p, typed, snap, grid);
                    m.Preview.Clear();
                    _ed.SetEditMesh(m.Base!.Clone());
                    if (m.Ring is { } edge)
                    {
                        var probe = m.Base!.Clone();
                        var r = MeshCut.LoopCut(probe, edge.A, edge.B, m.Cuts, m.Slide);
                        var fresh = new HashSet<int>(r.Vertices);
                        var seen = new HashSet<long>();
                        foreach (var f in probe.Faces)
                        {
                            for (int k = 0; k < f.Length; k++)
                            {
                                int a = f[k], b = f[(k + 1) % f.Length];
                                if (fresh.Contains(a) && fresh.Contains(b) && seen.Add(PolyMesh.EdgeKey(a, b)))
                                    m.Preview.Add((m.EW.Apply(probe.Vertices[a]), m.EW.Apply(probe.Vertices[b])));
                            }
                        }
                    }

                    m.Header = $"Halka kesim: {typedText}{m.Cuts} kesim";
                    RefreshEditMesh();
                    RefreshOverlays();
                    return;
                }

                case ModalKind.Bevel:
                {
                    double width = m.Value = typed ?? Wide(m, p);
                    if (snap && typed == null) width = Math.Round(width / (grid / 2)) * (grid / 2);
                    var mesh = m.Base!.Clone();
                    m.Width = width * m.LocalPerWorld;   // [d10-6] kept for a bevel that goes into the history
                    var r = MeshCut.Bevel(mesh, m.Edges, width * m.LocalPerWorld, m.Cuts);
                    _ed.SetEditMesh(mesh);
                    _ed.SelectResult(r);
                    m.Header = m.Cuts > 1
                        ? $"Yuvarla ({m.Edges.Count} kenar, {m.Cuts} parça): {typedText}{width:0.###} mm"
                        : $"Pah kır ({m.Edges.Count} kenar): {typedText}{width:0.###} mm";
                    RefreshEditMesh();
                    return;
                }

                case ModalKind.Solidify:
                {
                    double thick = m.Value = typed ?? Wide(m, p);
                    if (snap && typed == null) thick = Math.Round(thick / (grid / 2)) * (grid / 2);
                    var mesh = m.Base!.Clone();
                    if (m.Faces.Count > 0) MeshCut.Shell(mesh, m.Faces, thick * m.LocalPerWorld);   // [shell] SolidWorks' Shell: the selected faces opened
                    else MeshCut.Solidify(mesh, thick * m.LocalPerWorld);
                    _ed.SetEditMesh(mesh);
                    _ed.SelVerts.Clear();
                    _ed.SelFaces.Clear();
                    m.Header = m.Faces.Count > 0
                        ? $"Kabuk ({m.Faces.Count} yüz açık): {typedText}{thick:0.###} mm duvar"
                        : $"Kalınlık ver: {typedText}{thick:0.###} mm (içe doğru)";
                    RefreshEditMesh();
                    return;
                }

                default:
                {
                    double thick = m.Value = typed ?? Wide(m, p);
                    if (snap && typed == null) thick = Math.Round(thick / (grid / 2)) * (grid / 2);
                    var mesh = m.Base!.Clone();
                    var r = MeshEdit.InsetFaces(mesh, m.Faces, Math.Max(0, thick) * m.LocalPerWorld, m.Individual);
                    _ed.SetEditMesh(mesh);
                    _ed.SelectResult(r);
                    double went = m.LocalPerWorld > 0 ? r.Applied / m.LocalPerWorld : thick;   // (less where the face has no more room)
                    bool most = went < thick * (1 - 1e-9);
                    m.Header = $"İçe kaydır{(m.Individual ? " (tek tek)" : string.Empty)}: {typedText}{(most ? went : thick):0.###} mm{(most ? " (en çok)" : string.Empty)}";
                    RefreshEditMesh();
                    return;
                }
            }

            if (_ed.Mode == EditorMode.Edit)
            {
                var mesh = _ed.EditMesh!;
                foreach (var kv in m.Verts) mesh.Vertices[kv.Key] = m.EI.Apply(t.Apply(m.EW.Apply(kv.Value)));
                foreach (var kv in m.Soft)   // [proportional] each by its share of the move
                {
                    var from = m.EW.Apply(kv.Value.P);
                    mesh.Vertices[kv.Key] = m.EI.Apply(MeshProportional.Blend(from, t.Apply(from), kv.Value.W));
                }

                RefreshEditMesh();
            }
            else
            {
                foreach (var (o, w) in m.Objects)
                {
                    if (m.Kind == ModalKind.Scale && m.Axis >= 0)
                    {
                        // scale along the object's own axes keeps the transform free of shear
                        var nw = t * w;
                        var (pos, _, _) = ModelOps.Decompose(nw);
                        var (_, rot0, sc0) = ModelOps.Decompose(_ed.Doc.ParentMatrix(o).Inverse() * w);
                        var f = new Vec3(t.M00, t.M11, t.M22);
                        var r = Affine.Euler(rot0);
                        // world axis factor mapped to the local axis that is most aligned with it
                        double Fx(Vec3 localAxis)
                        {
                            var wa = r.ApplyVector(localAxis);
                            int dom = Math.Abs(wa.X) >= Math.Abs(wa.Y) && Math.Abs(wa.X) >= Math.Abs(wa.Z) ? 0 : Math.Abs(wa.Y) >= Math.Abs(wa.Z) ? 1 : 2;
                            return dom == 0 ? f.X : dom == 1 ? f.Y : f.Z;
                        }

                        ModelOps.SetWorldMatrix(_ed.Doc, o, nw);
                        o.Transform.Position = (_ed.Doc.ParentMatrix(o).Inverse()).Apply(pos);
                        o.Transform.Rotation = rot0;
                        o.Transform.Scale = new Vec3(sc0.X * Fx(Vec3.UnitX), sc0.Y * Fx(Vec3.UnitY), sc0.Z * Fx(Vec3.UnitZ));
                    }
                    else ModelOps.SetWorldMatrix(_ed.Doc, o, t * w);
                }

                RefreshTransforms();
            }
        }

        public void ConfirmModal()
        {
            var m = _modal;
            if (m == null) return;
            if (m.Kind == ModalKind.Knife && m.KnifeA == null) return; // still waiting for the first point
            if (m.Kind == ModalKind.LoopCut && m.Ring == null)
            {
                _ed.Status("Halka kesim için bir kenarın üzerine gelin");
                return;
            }

            _modal = null;
            ReleaseMouseCapture();
            if (m.Kind == ModalKind.Knife)
            {
                ConfirmKnife(m);
                return;
            }

            if (m.Kind == ModalKind.LoopCut)
            {
                var mesh = m.Base!.Clone();
                var r = MeshCut.LoopCut(mesh, m.Ring!.Value.A, m.Ring.Value.B, m.Cuts, m.Slide);
                _ed.SetEditMesh(mesh);
                _ed.SelFaces.Clear();
                _ed.SelVerts.Clear();
                if (_ed.Element != ElementMode.Face) _ed.SelVerts.UnionWith(r.Vertices);
                m.Preview.Clear();
                _ed.CommitChange($"Halka kesildi ({m.Cuts} kesim)", ModelChange.Geometry);
                RefreshOverlays();
                return;
            }

            string what = m.Done ?? m.Kind switch
            {
                ModalKind.Move => "Taşındı",
                ModalKind.Rotate => "Döndürüldü",
                ModalKind.Scale => "Ölçeklendi",
                ModalKind.Extrude => "Çıkarıldı (extrude)",
                ModalKind.Solidify => "Kalınlık verildi",
                ModalKind.Bevel => m.Cuts > 1 ? $"Kenar yuvarlatıldı ({m.Cuts} parça)" : "Pah kırıldı (bevel)",
                _ => "İçe kaydırıldı (inset)"
            };
            // [d10-6] a parametric part's chamfer or fillet: a feature of its history, editable later
            if (m.Kind == ModalKind.Bevel && _ed.AddBevelFeature(m.Base!, m.Edges, m.Width, m.Cuts, what))
            {
                RefreshOverlays();
                return;
            }

            if (m.Kind == ModalKind.Extrude || m.Kind == ModalKind.Inset || (m.Kind == ModalKind.Move && m.Done != null))
            {
                // drop zero-length walls of an extrusion cancelled at zero distance
                var mesh = _ed.EditMesh!;
                if (mesh.RemoveDegenerateFaces(1e-12) > 0)
                {
                    mesh.Weld(1e-9);
                    _ed.SelVerts.Clear();
                    _ed.SelFaces.Clear();
                }
            }

            _ed.CommitChange(what, ModelChange.Geometry);
        }

        public void CancelModal() => CancelModal(false);

        private void CancelModal(bool quiet)
        {
            if (_modal == null) return;
            _modal = null;
            ReleaseMouseCapture();
            _ed.CancelChange();
            if (!quiet) _ed.Status("İptal edildi");
            RefreshOverlays();
        }

        /// <summary>
        /// The plane of a knife line: it holds both screen rays, so it cuts exactly along what was drawn
        /// (through the eye in perspective, along the view in orthographic).
        /// </summary>
        private (Vec3 Point, Vec3 Normal)? KnifePlane(Point a, Point b)
        {
            if ((a - b).Length < 4) return null;
            var (o0, d0) = Cam.Ray(a);
            var (o1, d1) = Cam.Ray(b);
            var n = (o1 - o0).Length < 1e-9 ? d0.Cross(d1) : d0.Cross(o1 - o0);
            if (n.Length < 1e-12) return null;
            return (o0, n.Normalized());
        }

        private void ConfirmKnife(Modal m)
        {
            var plane = KnifePlane(m.KnifeA!.Value, m.KnifeB);
            if (plane == null)
            {
                _ed.CancelChange();
                _ed.Status("Çizgi çok kısa: iptal edildi");
                RefreshOverlays();
                return;
            }

            var (pt, n) = plane.Value;
            if (_ed.Mode == EditorMode.Edit)
            {
                // world plane → mesh space (normals map with the transpose of the linear part)
                var w = m.EW;
                var lp = m.EI.Apply(pt);
                var ln = new Vec3(w.M00 * n.X + w.M10 * n.Y + w.M20 * n.Z, w.M01 * n.X + w.M11 * n.Y + w.M21 * n.Z, w.M02 * n.X + w.M12 * n.Y + w.M22 * n.Z);
                var mesh = m.Base!.Clone();
                var mode = m.KnifeMode == 1 ? BisectMode.ClearPositive : m.KnifeMode == 2 ? BisectMode.ClearNegative : BisectMode.Cut;
                var r = MeshCut.Bisect(mesh, lp, ln, m.Faces.Count > 0 ? m.Faces : null, mode);
                _ed.SetEditMesh(mesh);
                _ed.SelFaces.Clear();
                _ed.SelVerts.Clear();
                if (_ed.Element != ElementMode.Face) _ed.SelVerts.UnionWith(r.Vertices);
                _ed.CommitChange(r.Vertices.Count == 0 ? "Bıçak hiçbir yüzü kesmedi" : mode == BisectMode.Cut ? "Bıçakla kesildi" : "Kesildi, bir taraf silindi ve kapatıldı", ModelChange.Geometry);
                RefreshEditMesh();
                RefreshOverlays();
                return;
            }

            var target = m.Objects.Count > 0 ? m.Objects[0].O : null;
            if (target != null) _ed.Slice(target, pt, n);
            RefreshOverlays();
        }

        /// <summary>Alt+click in edit mode: the edge loop (face loop in face mode) through the edge under the cursor.</summary>
        public void SelectLoopAt(Point p, bool extend)
        {
            var ent = EditEntry;
            var mesh = _ed.EditMesh;
            if (ent == null || mesh == null) return;
            var edge = NearestEdge(p, mesh, ent.World);
            if (edge == null) return;
            _ed.SelectLoop(edge.Value.A, edge.Value.B, extend);
            RefreshEditMesh();
        }

        /// <summary>The mesh edge nearest to the cursor on screen (within 40 px) in the edited object.</summary>
        private (int A, int B)? NearestEdge(Point p)
        {
            var m = _modal;
            return m?.Base == null ? null : NearestEdge(p, m.Base, m.EW);
        }

        private (int A, int B)? NearestEdge(Point p, PolyMesh mesh, Affine world)
        {
            var screen = mesh.Vertices.Select(v => Cam.ProjectPoint(world.Apply(v))).ToArray();
            double best = 40;
            (int, int)? hit = null;
            foreach (var (a, b) in mesh.Edges())
            {
                var s0 = screen[a];
                var s1 = screen[b];
                var d = s1 - s0;
                double len2 = d.X * d.X + d.Y * d.Y;
                double t = len2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((p.X - s0.X) * d.X + (p.Y - s0.Y) * d.Y) / len2));
                var q = s0 + d * t;
                double dist = (p - q).Length;
                if (dist < best)
                {
                    best = dist;
                    hit = (a, b);
                }
            }

            return hit;
        }

        /// <summary>Draws the constraint axis line through the pivot while a modal transform runs.</summary>
        private void ModalOverlay(Ribbons rb)
        {
            InHandOverlay(rb);
            var m = _modal;
            if (m == null) return;
            if (m.Kind == ModalKind.Knife)
            {
                var knife = System.Windows.Media.Color.FromRgb(0xF2, 0xC2, 0x4B);
                if (m.KnifeA is not { } ka) return;
                var a = Cam.OnPlane(ka, m.Pivot, Cam.Forward);
                var b = Cam.OnPlane(m.KnifeB, m.Pivot, Cam.Forward);
                if (a != null) rb.Dot(a.Value, knife, 8);
                if (a != null && b != null) rb.Line(a.Value, b.Value, knife, 2);
                return;
            }

            if (m.Kind == ModalKind.LoopCut)
            {
                var cut = System.Windows.Media.Color.FromRgb(0xF2, 0xC2, 0x4B);
                foreach (var (a, b) in m.Preview) rb.Line(a, b, cut, 2);
                if (m.Ring is { } on) rb.Dot((m.EW.Apply(m.Base!.Vertices[on.A]) + m.EW.Apply(m.Base.Vertices[on.B])) * 0.5, cut, 6);
                return;
            }

            if (m.Kind == ModalKind.Extrude)
            {
                double len = Cam.PixelSize(m.Pivot) * 4000;
                rb.Line(m.Pivot - m.Dir * len, m.Pivot + m.Dir * len, AxisTint(m.Dir), 1.2);
                return;
            }

            if (m.Axis < 0) return;
            var c = m.Axis == 0 ? AxisXColor : m.Axis == 1 ? AxisYColor : AxisZColor;
            double l = Cam.PixelSize(m.Pivot) * 4000;
            if (!m.Plane)
            {
                var a = AxisVec(m.Axis);
                rb.Line(m.Pivot - a * l, m.Pivot + a * l, c, 1.3);
            }
            else
            {
                for (int k = 0; k < 3; k++)
                {
                    if (k == m.Axis) continue;
                    var a = AxisVec(k);
                    rb.Line(m.Pivot - a * l, m.Pivot + a * l, k == 0 ? AxisXColor : k == 1 ? AxisYColor : AxisZColor, 1.1);
                }
            }
        }

        private static System.Windows.Media.Color AxisTint(Vec3 dir)
        {
            var a = new Vec3(Math.Abs(dir.X), Math.Abs(dir.Y), Math.Abs(dir.Z));
            return a.X >= a.Y && a.X >= a.Z ? AxisXColor : a.Y >= a.Z ? AxisYColor : AxisZColor;
        }

        // ================================================================ measure tool

        /// <summary>A click of the measure tool: the first point, or the second and what the two say.</summary>
        internal void MeasureClick(Point p)
        {
            var hit = PickSurfacePoint(p);   // snapped to a vertex nearby, as before
            if (hit == null) return;
            var face = FaceUnder(p);   // [measure] the face's normal and the hole it is the wall of, if any
            if (_measureA == null || _measureFixed)
            {
                _measureA = hit;
                _measureB = null;
                _measureFixed = false;
                _measureFaceA = face;
                // [e-cad-olcum] the flat face clicked: its area and outline, in the app's length unit
                var faceText = PlanarFaceText(p);
                if (HoleAt(face, hit.Value) is { } hole) _ed.Status(HoleText("Delik", hole) + (faceText.Length > 0 ? "  ·  " + faceText : string.Empty));
                else if (faceText.Length > 0) _ed.Status(faceText);
            }
            else
            {
                _measureB = hit;
                _measureFixed = true;
                var d = _measureB.Value - _measureA.Value;
                _ed.Status(Shell.Lang.T("Ölçü") + ": " + Len(d.Length) + string.Format(CultureInfo.CurrentCulture, "  (ΔX {0} · ΔY {1} · ΔZ {2})", Num(d.X), Num(d.Y), Num(d.Z))
                           + MeasureExtras(_measureFaceA, face, _measureA.Value, hit.Value));
            }

            RefreshOverlays();
            _overlay.InvalidateVisual();
        }

        /// <summary>[e-cad-olcum] A length in the app's unit (Settings → Birimler), with the unit.</summary>
        private static string Len(double mm) => Num(mm) + " " + Shell.LengthUnits.Current;

        private static string Num(double mm) => (Math.Round(Shell.LengthUnits.ToShown(mm), 3) + 0.0).ToString("0.###", CultureInfo.CurrentCulture);   // rounded, then + 0.0: no "-0"; the UI's decimals, as every page

        /// <summary>[e-cad-olcum] The flat face under a point: its area and outline (the coplanar polygons joined to it).</summary>
        private string PlanarFaceText(Point screen)
        {
            var (e, _, _, f) = RayPick(screen);
            if (e == null || f < 0 || f >= e.Mesh.Faces.Count) return string.Empty;
            e.EnsureWorld();
            var (faces, area, perimeter) = ModelMeasure.PlanarFace(e.Mesh, e.WV!, f);
            if (faces.Length == 0) return string.Empty;
            double k = Shell.LengthUnits.PerMm(Shell.LengthUnits.Current);
            string unit = Shell.LengthUnits.Current;
            return Shell.Lang.T("Yüz") + ": " + Shell.Lang.T("alan") + " " + (area * k * k).ToString("0.###", CultureInfo.CurrentCulture) + " " + unit + "² · "
                   + Shell.Lang.T("çevre") + " " + Len(perimeter) + (faces.Length > 1 ? " (" + Shell.Lang.T($"{faces.Length} çokgen") + ")" : string.Empty);
        }

        /// <summary>--snapshot: the first hole of an object (world), to measure on its wall.</summary>
        internal (Vec3 Center, Vec3 Axis, double Radius, double Depth)? FirstHoleForSnapshot(string objectId)
        {
            if (!_entries.TryGetValue(objectId, out var e)) return null;
            e.EnsureWorld();
            var face = (e, e.WN!.Length > 0 ? e.WN[0] : Vec3.UnitZ);
            HoleAt(face, Vec3.Zero);
            return _holesOf.TryGetValue(e, out var holes) && holes.Count > 0 ? holes[0] : null;
        }

        /// <summary>[measure] The face picked first: its world normal and its object (for the angle, parallel gap and holes).</summary>
        private (Entry Entry, Vec3 Normal)? _measureFaceA;

        private readonly Dictionary<Entry, List<(Vec3 Center, Vec3 Axis, double Radius, double Depth)>> _holesOf = new Dictionary<Entry, List<(Vec3, Vec3, double, double)>>();

        /// <summary>The face under a screen point: its object and outward normal (world), or null on empty space.</summary>
        private (Entry Entry, Vec3 Normal)? FaceUnder(Point screen)
        {
            var (e, _, _, f) = RayPick(screen);
            if (e == null || f < 0) return null;
            e.EnsureWorld();
            return f < e.WN!.Length ? (e, e.WN[f]) : null;
        }

        /// <summary>
        /// [measure] The hole whose wall a point lies on (SolidWorks' measure reads a cylinder's diameter): the part's holes
        /// found from its own mesh, the point at the hole's radius from its axis and within its depth.
        /// </summary>
        private (Vec3 Center, Vec3 Axis, double Radius, double Depth)? HoleAt((Entry Entry, Vec3 Normal)? face, Vec3 point)
        {
            if (face is not { } f) return null;
            if (!_holesOf.TryGetValue(f.Entry, out var holes))
            {
                holes = new List<(Vec3, Vec3, double, double)>();
                try
                {
                    foreach (var h in RobotTwin.CoreSim.Mechanics.HoleFinder.Find(f.Entry.Tri))
                    {
                        // the part's own scale carries over: across the axis for the radius, along it for the depth
                        var along = f.Entry.World.ApplyVector(h.Axis);
                        var across = h.Axis.Cross(Math.Abs(h.Axis.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).Normalized();
                        double scaleAcross = f.Entry.World.ApplyVector(across).Length;
                        holes.Add((f.Entry.World.Apply(h.Center), along.Normalized(), h.Radius * scaleAcross, h.Depth * along.Length));
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                }

                _holesOf[f.Entry] = holes;
            }

            foreach (var h in holes)
            {
                var rel = point - h.Center;
                double along = rel.Dot(h.Axis);
                double off = (rel - h.Axis * along).Length;
                if (Math.Abs(off - h.Radius) <= Math.Max(0.05, h.Radius * 0.04) && Math.Abs(along) <= h.Depth / 2 + 0.05) return h;
            }

            return null;
        }

        private static string HoleText(string which, (Vec3 Center, Vec3 Axis, double Radius, double Depth) h) =>
            Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == "," ? "{0} Ø{1:0.###} mm · merkez ({2:0.##}; {3:0.##}; {4:0.##}) · derinlik {5:0.##} mm" : "{0} Ø{1:0.###} mm · merkez ({2:0.##}, {3:0.##}, {4:0.##}) · derinlik {5:0.##} mm", which, h.Radius * 2, Math.Round(h.Center.X, 2) + 0.0, Math.Round(h.Center.Y, 2) + 0.0, Math.Round(h.Center.Z, 2) + 0.0, h.Depth));   // rounded, then + 0.0: no "-0" (a -0.0001 printed as -0)

        /// <summary>[measure] What two picked faces say besides the distance: their angle, a parallel pair's gap, a hole's size.</summary>
        private string MeasureExtras((Entry Entry, Vec3 Normal)? a, (Entry Entry, Vec3 Normal)? b, Vec3 pa, Vec3 pb)
        {
            var parts = new List<string>();
            if (a is { } fa && b is { } fb)
            {
                double cos = Math.Max(-1, Math.Min(1, fa.Normal.Dot(fb.Normal)));
                double angle = Math.Acos(Math.Abs(cos)) * 180 / Math.PI;   // between the planes (0–90°)
                if (angle < 0.5)
                    parts.Add(Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "paralel yüzler, aralık {0:0.###} mm", Math.Abs((pb - pa).Dot(fa.Normal)))));
                else parts.Add(Shell.Lang.T(string.Format(CultureInfo.CurrentCulture, "yüzler arası açı {0:0.##}°", angle)));
            }

            if (HoleAt(a, pa) is { } ha) parts.Add(HoleText("A deliği", ha));
            if (HoleAt(b, pb) is { } hb) parts.Add(HoleText("B deliği", hb));
            return parts.Count == 0 ? string.Empty : "  ·  " + string.Join("  ·  ", parts);
        }

        public void ClearMeasure()
        {
            _holesOf.Clear();   // the parts may have changed since
            _measureFaceA = null;
            _measureA = null;
            _measureB = null;
            _measureFixed = false;
            RefreshOverlays();
        }

        private void MeasureOverlay(Ribbons rb)
        {
            if (_measureA is not { } a) return;
            var c = System.Windows.Media.Color.FromRgb(0xF2, 0xC2, 0x4B);
            rb.Dot(a, c, 7);
            if (_measureB is { } b)
            {
                rb.Dot(b, c, 7);
                rb.Line(a, b, c, 2);
                // axis-aligned legs
                var p1 = new Vec3(b.X, a.Y, a.Z);
                var p2 = new Vec3(b.X, b.Y, a.Z);
                if ((p1 - a).Length > 1e-6) rb.Line(a, p1, AxisXColor, 1);
                if ((p2 - p1).Length > 1e-6) rb.Line(p1, p2, AxisYColor, 1);
                if ((b - p2).Length > 1e-6) rb.Line(p2, b, AxisZColor, 1);
            }
        }
    }
}
