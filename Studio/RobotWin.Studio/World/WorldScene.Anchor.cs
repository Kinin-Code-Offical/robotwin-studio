using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    public partial class WorldScene
    {
        // ================================================================ [cap-nokta] an object's own turning point

        /// <summary>
        /// [cap-nokta] The parameter that holds an object's turning point: "x;y;z" in metres in the object's own frame. The
        /// handles stand there and a turn goes about it, whatever the pivot or middle setting; the physics does not read it.
        /// </summary>
        public const string AnchorKey = "turnpoint";

        /// <summary>[cap-nokta] The object's turning point in its own frame, or null when it has none of its own.</summary>
        public static Point3D? AnchorOf(WorldObject o)
        {
            if (!o.Parameters.TryGetValue(AnchorKey, out var s)) return null;
            var p = s.Split(';');
            if (p.Length != 3) return null;
            return double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                   && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                   && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z)
                ? new Point3D(x, y, z) : null;
        }

        /// <summary>[cap-nokta] Sets (or with null clears) the object's turning point, in its own frame.</summary>
        public static void SetAnchor(WorldObject o, Point3D? local)
        {
            if (local is not { } p)
            {
                o.Parameters.Remove(AnchorKey);
                return;
            }

            o.Parameters[AnchorKey] = string.Format(CultureInfo.InvariantCulture, "{0:0.######};{1:0.######};{2:0.######}", p.X, p.Y, p.Z);
        }

        /// <summary>[cap-nokta] The point of an object that the last right click fell on (object frame), for "turn about here".</summary>
        public (string ObjectId, Point3D Local)? RightClickPoint { get; private set; }

        /// <summary>[cap-nokta] The object's shape's box in its own frame (empty when it has no model).</summary>
        public Rect3D LocalBounds(string id) => _items.TryGetValue(id, out var it) && !it.Model.Bounds.IsEmpty ? it.Model.Bounds : Rect3D.Empty;

        /// <summary>[cap-nokta] Where the turning point stands in the world now, or null when the object has none.</summary>
        private Point3D? AnchorNow(WorldObject o) =>
            AnchorOf(o) is { } local && _items.TryGetValue(o.Id, out var it) ? ExplodedMatrix(o.Id, it.Current).Transform(local) : null;

        /// <summary>[cap-nokta] Records what a right click fell on (called once the button is let go where it went down).</summary>
        private void NoteRightClick(Point onView) => RightClickPoint = SurfacePointAt(onView);
    }
}
