using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ikiz-golge] The real robot drawn over the simulated one: each part's own model, see-through (0.45) in the accent colour —
    /// in the warning colour where its joint is past the threshold — moved from where the part is drawn to where the real robot
    /// has it. The see-through copies are made once per model; a frame only moves them.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _twinVisual = new ModelVisual3D();
        private readonly Dictionary<string, (Model3D Source, bool Apart, Model3D Copy)> _twinCopies = new Dictionary<string, (Model3D, bool, Model3D)>(StringComparer.Ordinal);

        /// <summary>The shadow's parts and their moves (world to world); null or empty takes the shadow away.</summary>
        public void ShowTwin(IReadOnlyDictionary<string, Matrix3D>? moves, ISet<string>? apart)
        {
            if (moves == null || moves.Count == 0)
            {
                _twinVisual.Content = null;
                if (moves == null) _twinCopies.Clear();
                return;
            }

            var accent = (TryFindResource("B.Accent") as SolidColorBrush)?.Color ?? Shell.CanvasColors.Accent;
            var warn = (TryFindResource("B.Warning") as SolidColorBrush)?.Color ?? Color.FromRgb(0xE0, 0x9A, 0x3C);
            var group = new Model3DGroup();
            foreach (var (id, move) in moves)
            {
                if (!_items.TryGetValue(id, out var it) || it.Visual.Content is not { } model) continue;
                bool off = apart?.Contains(id) == true;
                if (!_twinCopies.TryGetValue(id, out var copy) || !ReferenceEquals(copy.Source, model) || copy.Apart != off)
                {
                    copy = (model, off, Tinted(model, off ? warn : accent));
                    _twinCopies[id] = copy;
                }

                var drawn = it.Visual.Transform?.Value ?? Matrix3D.Identity;
                var holder = new Model3DGroup { Transform = new MatrixTransform3D(drawn * move) };
                holder.Children.Add(copy.Copy);
                group.Children.Add(holder);
            }

            if (!_view.Children.Contains(_twinVisual)) _view.Children.Add(_twinVisual);
            _twinVisual.Content = group;
        }

        /// <summary>A model's copy in one see-through colour, seen from both sides; its own transforms kept (turning parts turn).</summary>
        private static Model3D Tinted(Model3D m, Color c)
        {
            switch (m)
            {
                case Model3DGroup g:
                {
                    var copy = new Model3DGroup { Transform = g.Transform };
                    foreach (var child in g.Children) copy.Children.Add(Tinted(child, c));
                    return copy;
                }

                case GeometryModel3D gm:
                {
                    var material = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(115, c.R, c.G, c.B)));
                    material.Freeze();
                    return new GeometryModel3D(gm.Geometry, material) { BackMaterial = material, Transform = gm.Transform };
                }

                default:
                    return new Model3DGroup();
            }
        }
    }
}
