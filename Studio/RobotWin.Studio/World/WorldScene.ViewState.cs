using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ui-agac-gorunurluk] What the view shows: "show only this" (a moment's view, not saved), translucent objects (drawn
    /// as a see-through copy of their model) and locked ones (a click in the view goes through them).
    /// </summary>
    public sealed partial class WorldScene
    {
        /// <summary>Only these drawn (Yalnız bunu göster), for the moment: not saved; null: everything.</summary>
        public HashSet<string>? Isolated { get; set; }

        /// <summary>Whether an object is drawn in the view now.</summary>
        public bool IsDrawn(string id) => _items.TryGetValue(id, out var it) && it.Visual.Content != null && _view.Children.Contains(it.Visual);

        /// <summary>Whether an object is drawn see-through.</summary>
        public bool IsTranslucent(string id) => _items.TryGetValue(id, out var it) && it.Visual.Content != null && _ghosts.Contains(it.Visual.Content);

        /// <summary>Whether a click in the view can pick an object (drawn, not locked, not filtered out).</summary>
        public bool CanPick(string id) => _items.TryGetValue(id, out var it) && IsDrawn(id) && !EditorLocked(it.Object) && Pickable(it.Object);

        private readonly HashSet<Model3D> _ghosts = new HashSet<Model3D>();

        /// <summary>The translucent objects drawn as see-through copies (after the build: the fixings are in their models).</summary>
        private void ApplyGhosts()
        {
            _ghosts.Clear();
            foreach (var it in _items.Values)
            {
                if (!WorldBuilding.IsGhost(it.Object) || it.Visual.Content is not { } model) continue;
                var ghost = Ghosted(model);
                it.Visual.Content = ghost;
                _ghosts.Add(ghost);
            }
        }

        /// <summary>
        /// A see-through copy of a model: its geometry and transforms shared (a turning part keeps turning), each surface's
        /// colour at a third of its strength, seen from both sides.
        /// </summary>
        private static Model3D Ghosted(Model3D m)
        {
            switch (m)
            {
                case Model3DGroup g:
                {
                    var copy = new Model3DGroup { Transform = g.Transform };
                    foreach (var c in g.Children) copy.Children.Add(Ghosted(c));
                    return copy;
                }

                case GeometryModel3D gm:
                {
                    var tint = GhostColour(gm.Material) ?? Color.FromRgb(160, 160, 170);
                    var brush = new SolidColorBrush(Color.FromArgb(84, tint.R, tint.G, tint.B));
                    brush.Freeze();
                    var mat = new DiffuseMaterial(brush);
                    mat.Freeze();
                    return new GeometryModel3D(gm.Geometry, mat) { BackMaterial = mat, Transform = gm.Transform };
                }

                default:
                    return m;
            }
        }

        private static Color? GhostColour(Material? m) => m switch
        {
            DiffuseMaterial { Brush: SolidColorBrush b } => b.Color,
            EmissiveMaterial { Brush: SolidColorBrush b } => b.Color,
            MaterialGroup g => First(g),
            _ => null
        };

        private static Color? First(MaterialGroup g)
        {
            foreach (var c in g.Children)
                if (GhostColour(c) is { } colour)
                    return colour;
            return null;
        }
    }
}
