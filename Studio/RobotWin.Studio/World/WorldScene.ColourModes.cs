using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    // [render] What a replay's colour modes paint beyond the parts' own models: a flexible body piece by piece (by its
    // stress), a liquid and the steam by their temperature under the thermal camera.
    public sealed partial class WorldScene
    {
        private Func<string, Point3D, double?>? _thermalAt;
        private double _thermalLow, _thermalHigh = 1;
        private readonly Dictionary<Color, Material> _tintMaterials = new Dictionary<Color, Material>();

        /// <summary>
        /// [render] Tints a flexible body's pieces one by one (object id, piece → colour, or null to leave it), e.g. by their
        /// stress; null gives every piece its own material back.
        /// </summary>
        public void SetFlexPieceTints(Func<string, int, Color?>? tintOf)
        {
            foreach (var it in _items.Values)
            {
                if (it.FlexModels == null) continue;
                for (int i = 0; i < it.FlexModels.Count; i++)
                {
                    var model = it.FlexModels[i];
                    if (tintOf?.Invoke(it.Object.Id, i) is Color c)
                    {
                        var m = TintMaterial(c);
                        model.Material = m;
                        model.BackMaterial = m;
                    }
                    else
                    {
                        model.Material = it.FlexFront;
                        model.BackMaterial = it.FlexBack;
                    }
                }
            }
        }

        /// <summary>
        /// [render] The flexible body's piece a model is (what a hit test met): its object and the piece's index, whose stress
        /// a render keeps as the channel <c>flexs/&lt;id&gt;/&lt;k&gt;</c> (MPa); null when the model is no piece of one.
        /// </summary>
        public (string ObjectId, int Piece)? FlexPieceOf(Model3D? model)
        {
            if (model is not GeometryModel3D g) return null;
            foreach (var it in _items.Values)
            {
                if (it.FlexModels == null) continue;
                int k = it.FlexModels.IndexOf(g);
                if (k >= 0) return (it.Object.Id, k);
            }

            return null;
        }

        /// <summary>
        /// [render] The flexible body's piece under a point of this view (its own coordinates), when the frontmost thing there
        /// is one: its object and piece, whose stress a render keeps as <c>flexs/&lt;id&gt;/&lt;k&gt;</c> (MPa). The helpers'
        /// layer (axes, handles) is looked through; anything else in front (another part, a stress mesh) gives null.
        /// </summary>
        public (string ObjectId, int Piece)? FlexPieceAt(System.Windows.Point at)
        {
            (string, int)? found = null;
            var p = TranslatePoint(at, _view);
            VisualTreeHelper.HitTest(_view, null, r =>
            {
                if (r is not RayMeshGeometry3DHitTestResult hit) return HitTestResultBehavior.Continue;
                if (ReferenceEquals(hit.VisualHit, _overlay)) return HitTestResultBehavior.Continue;
                found = FlexPieceOf(hit.ModelHit);
                return HitTestResultBehavior.Stop;
            }, new PointHitTestParameters(p));
            return found;
        }

        /// <summary>A flat colour as a material (lit, a little self-lit so it reads in shade), made once per colour.</summary>
        private Material TintMaterial(Color c)
        {
            if (_tintMaterials.TryGetValue(c, out var m)) return m;
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            var g = new MaterialGroup { Children = { new DiffuseMaterial(brush), new EmissiveMaterial(new SolidColorBrush(Color.FromRgb((byte)(c.R / 4), (byte)(c.G / 4), (byte)(c.B / 4)))) } };
            g.Freeze();
            if (_tintMaterials.Count > 512) _tintMaterials.Clear();
            return _tintMaterials[c] = g;
        }

        /// <summary>[render] The thermal camera's colour for an object's temperature (its whole: a liquid's), or null when it is off or has none.</summary>
        private Color? ThermalColourOf(string objectId)
        {
            if (!ThermalCamera || _thermalAt?.Invoke(objectId, new Point3D()) is not double t || !double.IsFinite(t)) return null;
            return Iron(Math.Clamp((t - _thermalLow) / Math.Max(1e-6, _thermalHigh - _thermalLow), 0.002, 0.998));
        }

        /// <summary>[render] The thermal camera's colour for a temperature (the steam's puffs), or null when it is off.</summary>
        private Color? ThermalColourAt(double t) =>
            ThermalCamera && double.IsFinite(t) ? Iron(Math.Clamp((t - _thermalLow) / Math.Max(1e-6, _thermalHigh - _thermalLow), 0.002, 0.998)) : null;
    }
}
