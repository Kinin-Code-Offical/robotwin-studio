using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Theme;


namespace RobotWin.Studio.Modeling
{
    /// <summary>
    /// [tut-surukle] Operators by press, drag and release. A button of the tool strip takes its operator in hand and no more; what it does begins from
    /// nothing where the part is pressed, follows the drag and is done where it is let go. It began with the click on the button, as far from the part as
    /// the button was: the first move of the mouse was already a value nobody had asked for. A key starts an operator under the pointer, as before.
    /// While one runs the view still turns, pans and zooms, and the operator keeps the value it had.
    /// </summary>
    public sealed partial class ModelViewport
    {
        private string? _busy;

        /// <summary>[agir-parca] What is being brought in (null: nothing); the part waits for it, the window does not.</summary>
        public string? Busy
        {
            get => _busy;
            set
            {
                if (value != null && _modal != null) CancelModal();
                if (value != null) Disarm();
                _busy = value;
                Cursor = value != null ? Cursors.AppStarting : null;
                _overlay.InvalidateVisual();
            }
        }

        private ModalKind? _armed;
        private int _armedSegments = 1;

        /// <summary>Takes an operator in hand; it starts where the part is pressed.</summary>
        public void Arm(ModalKind kind, int segments = 1)
        {
            if (_modal != null) CancelModal();
            Disarm();
            if (!CanStart(kind)) return;
            _armed = kind;
            _armedSegments = segments;
            Cursor = Cursors.Cross;
            Focus();
            RefreshOverlays();
        }

        /// <summary>Lets go of the operator in hand.</summary>
        public void Disarm()
        {
            if (_armed == null) return;
            _armed = null;
            Cursor = null;
            RefreshOverlays();
        }

        private bool InHand => _armed != null && _modal == null && _ed.Mode == EditorMode.Edit;

        private bool CanStart(ModalKind kind)
        {
            string? missing = _ed.Mode != EditorMode.Edit || EditEntry == null ? "Düzenleme modu gerekli"
                : kind == ModalKind.Bevel && _ed.SelectedEdges().Count == 0 ? "Kenar seçilmedi"
                : kind == ModalKind.Inset && _ed.SelectedFaceList().Count == 0 ? "Yüz seçilmedi"
                : kind == ModalKind.Extrude && _ed.SelectedFaceList().Count == 0 && _ed.SelectedEdges().Count == 0 ? "Yüz seçilmedi" : null;
            if (missing != null) _ed.Status(missing);
            return missing == null;
        }

        /// <summary>The operator in hand starts at a screen point (a press, or the part's middle for a typed value).</summary>
        private bool StartInHand(Point at)
        {
            if (_armed is not { } kind) return false;
            int segments = _armedSegments;
            _armed = null;
            Cursor = null;
            if (kind == ModalKind.Bevel) NextBevelSegments = segments;
            if (!StartModal(kind, at)) return false;
            _modal!.InHand = (kind, segments);
            return true;
        }

        private string? InHandHeader => _busy != null ? _busy : !InHand ? null : _armed switch
        {
            ModalKind.Extrude => "Çıkar (normal yönünde): 0 mm",
            ModalKind.Inset => "İçe kaydır: 0 mm",
            ModalKind.Solidify => "Kalınlık ver: 0 mm",
            ModalKind.Bevel => _armedSegments > 1 ? "Yuvarla: 0 mm" : "Pah kır: 0 mm",
            _ => null
        };

        /// <summary>The handle of the operator in hand: an arrow along the faces' way, or a dot in the middle of what is chosen.</summary>
        private void InHandOverlay(Ribbons rb)
        {
            if (!InHand || Pivot() is not { } pivot || EditEntry is not { } ent) return;
            var colour = System.Windows.Media.Color.FromRgb(0xF2, 0xC2, 0x4B);
            if (_armed == ModalKind.Extrude && _ed.SelectedFaceList() is { Count: > 0 } faces)
            {
                var way = ent.World.ApplyVector(MeshEdit.AverageNormal(_ed.EditMesh!, faces)).Normalized();
                if (way.Length > 0.5)
                {
                    var tip = pivot + way * (Cam.PixelSize(pivot) * 56);
                    rb.Line(pivot, tip, colour, 2);
                    pivot = tip;
                }
            }

            rb.Dot(pivot, colour, 11);
        }

        // ================================================================ the mouse while an operator runs

        private void PressModal(Point p)
        {
            var m = _modal!;
            if (m.Kind == ModalKind.Knife)
            {
                if (m.KnifeA != null)
                {
                    ConfirmModal();
                    return;
                }

                (m.KnifeA, m.Held, m.Start) = (p, true, p);
                UpdateModal(p);
                return;
            }

            if ((m.Kind == ModalKind.LoopCut && m.Ring != null && !m.Held) || m.Waiting)
            {
                (m.Held, m.Waiting, m.Start, m.At, m.Raw) = (true, false, p, p, p);
                UpdateModal(p);
                return;
            }

            ConfirmModal();
        }

        /// <summary>The pointer moved: the operator goes with it, at a tenth of it while Shift is down.</summary>
        private void MoveModal(Point p)
        {
            var m = _modal!;
            bool there = m.Kind == ModalKind.Knife || (m.Kind == ModalKind.LoopCut && !m.Held);   // (what lies under the pointer, not how far it came)
            m.At = there ? p : m.At + (p - m.Raw) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 1);
            m.Raw = p;
            if (!m.Waiting) UpdateModal(m.At);
        }

        private void ReleaseModal(Point p)
        {
            var m = _modal!;
            if (m.FromGizmo)
            {
                ConfirmModal();
                return;
            }

            if (!m.Held) return;
            bool dragged = (p - m.Start).Length > 4;
            m.Held = false;
            if (m.Kind == ModalKind.Knife && !dragged) return;   // the line's other end by a click of its own
            if (m.Kind == ModalKind.LoopCut || dragged || m.Typed.Length > 0)
            {
                ConfirmModal();
                return;
            }

            // a click that dragged nothing: the operator stays in hand
            CancelModal(true);
            if (m.InHand is { } hand) Arm(hand.Kind, hand.Segments);
        }

        // ================================================================ the view turned under a running operator

        /// <summary>The view has moved under the operator: from here on it counts the pointer's way anew, on top of what it had.</summary>
        private void RebaseModal(Point p)
        {
            var m = _modal;
            if (m == null) return;
            m.At = m.Raw = p;
            var pivot = Cam.ProjectPoint(m.Pivot);
            switch (m.Kind)
            {
                case ModalKind.Move:
                    (m.Kept, m.PlaneStart, m.Start) = (m.Moved, null, p);
                    break;
                case ModalKind.Extrude:
                    (m.KeptValue, m.Start) = (m.Value, p);
                    break;
                case ModalKind.Rotate:
                    m.LastScreenAngle = Math.Atan2(p.Y - pivot.Y, p.X - pivot.X);
                    if (m.Axis >= 0) m.Angle = m.Value * (AxisVec(m.Axis).Dot(Cam.Forward) >= 0 ? 1 : -1);
                    break;
                case ModalKind.Scale when m.FromMiddle == true && m.Axis < 0:
                    m.Start = p - new Vector(Shell.ScaleDrag.ToMiddle(m.Value), 0);
                    break;
                case ModalKind.Scale:
                    m.FromMiddle = false;
                    (m.Start, m.At) = (pivot + new Vector(100, 0), pivot + new Vector(100 * m.Value, 0));
                    break;
                case ModalKind.Knife:
                    if (m.KnifeAt is { } at) m.KnifeA = Cam.ProjectPoint(at);
                    break;
                case ModalKind.LoopCut:
                    break;
                default:
                    m.Start = p - new Vector(m.Value / Cam.PixelSize(m.Pivot), 0);
                    break;
            }

            if (!m.Waiting) UpdateModal(m.At);
        }

        /// <summary>How wide a drag has opened the operator (mm): as far as the pointer has come, whichever way.</summary>
        private double Wide(Modal m, Point p) => (p - m.Start).Length * Cam.PixelSize(m.Pivot);

        // ================================================================ where a loop goes

        /// <summary>
        /// The loop through the pointer: on the edge nearest to it, or the one that was pressed. One cut stands where the pointer is and holds to the
        /// middle when near it; more are spread evenly and go along together. A typed length is measured from the nearer end, a negative one from the other.
        /// </summary>
        private void PlaceLoop(Modal m, Point p, double? typed, bool snap, double grid)
        {
            if (!m.Held && m.Typed.Length == 0) m.Ring = NearestEdge(p);
            if (m.Ring is not { } ring) return;
            Vec3 a = m.EW.Apply(m.Base!.Vertices[ring.A]), b = m.EW.Apply(m.Base.Vertices[ring.B]);
            double length = (b - a).Length, parts = m.Cuts + 1;
            if (length < 1e-9) return;
            double first = 1 / parts;   // (the first cut's place along the edge, as a share of it)
            if (typed is { } written)
            {
                double along = Math.Max(0, Math.Min(length, written < 0 ? length + written : written)) / length;
                m.Slide = (m.FromB ? -1 : 1) * (along * parts - 1);
            }
            else
            {
                double at = AlongEdge(p, a, b);
                m.FromB = at > 0.5;
                if (m.Cuts == 1) first = at;
                else if (m.Held) first += at - AlongEdge(m.Start, a, b);
                double middle = 1 / parts, screen = (Cam.ProjectPoint(b) - Cam.ProjectPoint(a)).Length;
                if (snap) first = m.FromB ? 1 - Math.Round((1 - first) * length / grid) * grid / length : Math.Round(first * length / grid) * grid / length;
                else if (Math.Abs(first - middle) * screen < 7 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) first = middle;
                m.Slide = first * parts - 1;
            }

            m.Slide = Math.Max(-0.998, Math.Min(0.998, m.Slide));
        }

        /// <summary>Where on an edge (0..1) the pointer's line of sight passes nearest to it.</summary>
        private double AlongEdge(Point p, Vec3 a, Vec3 b)
        {
            var (eye, way) = Cam.Ray(p);
            Vec3 e = b - a, from = a - eye;
            way = way.Normalized();
            double ee = e.Dot(e), ew = e.Dot(way), bottom = ee - ew * ew;
            if (bottom < 1e-6 * ee) return 0.5;   // (seen from its end)
            return Math.Max(0, Math.Min(1, (ew * from.Dot(way) - e.Dot(from)) / bottom));
        }

        /// <summary>The lengths a loop divides its edge into, at the middles of those lengths.</summary>
        internal IEnumerable<(Vec3 At, string Text)> LoopLengths()
        {
            if (_modal is not { Kind: ModalKind.LoopCut, Ring: { } ring } m) yield break;
            Vec3 a = m.EW.Apply(m.Base!.Vertices[ring.A]), b = m.EW.Apply(m.Base.Vertices[ring.B]);
            double length = (b - a).Length, parts = m.Cuts + 1, from = (1 + m.Slide) / parts, to = (m.Cuts + m.Slide) / parts;
            yield return (a + (b - a) * (from / 2), Millimetres(from * length));
            yield return (a + (b - a) * ((1 + to) / 2), Millimetres((1 - to) * length));
        }

        private static string Millimetres(double mm) => mm.ToString("0.##", CultureInfo.CurrentCulture) + " mm";

        /// <summary>The press, the drag and the release of the left button (scripted checks).</summary>
        internal void SimulateDrag(Point from, Point to)
        {
            if (_modal == null) StartInHand(from);
            else PressModal(from);
            if (_modal == null) return;
            _modal.Held = true;
            MoveModal(to);
            ReleaseModal(to);
        }

        /// <summary>The view turned while an operator runs, and the pointer back on it (scripted checks).</summary>
        internal void SimulateTurn(double yaw, double pitch, Point p)
        {
            Cam.Yaw += yaw;
            Cam.Pitch += pitch;
            UpdateCamera();
            RebaseModal(p);
        }

        internal void SimulateTyped(string text)
        {
            if (_modal == null) return;
            _modal.Typed = text;
            UpdateModal(_modal.At);
        }
    }
}
