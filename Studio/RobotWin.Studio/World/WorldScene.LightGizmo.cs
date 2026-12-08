using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldScene
    {
        /// <summary>
        /// [isik] The selected light's reach and beam as thin lines on the selection's layer: a point light's reach as three
        /// circles, a spot's cone out to its reach with its full-strength core inside, a directional or area light's direction
        /// as an arrow (docs/gelistirici/tasarim/dunya-duzenleme.md).
        /// </summary>
        private void AppendLightGizmo()
        {
            CollectSunHandle();   // [isik] World/WorldScene.LightHandles.cs
            if (World == null || Selected == null || SelectedAll.Count != 1 || !_items.TryGetValue(Selected, out var it)) return;
            var o = it.Object;
            if (!WorldComponents.Has(o, WorldLights.LightKey)) return;
            var l = WorldLights.Read(o);
            var m = ExplodedMatrix(o.Id, it.Current);
            var outer = new List<(Point3D, Point3D)>();
            var inner = new List<(Point3D, Point3D)>();
            var origin = new Point3D();

            static void Circle(List<(Point3D, Point3D)> into, Func<double, Point3D> at, int n = 64)
            {
                for (int i = 0; i < n; i++) into.Add((at(2 * Math.PI * i / n), at(2 * Math.PI * (i + 1) / n)));
            }

            switch (l.Kind)
            {
                case SceneKind.Spot:
                {
                    double reach = l.Range > 0 ? l.Range : 1;
                    // a beam aimed at the ground ends on it: the pool of light it throws, not lines under the floor
                    var at = m.Transform(origin);
                    var axis = m.Transform(new Vector3D(0, 0, -1));
                    axis.Normalize();
                    double drop = at.Z - GroundZAt(at.X, at.Y);
                    double toGround = axis.Z < -0.05 && drop > 0 ? drop / -axis.Z : double.PositiveInfinity;
                    (double R, double Z) Cone(List<(Point3D, Point3D)> into, double half)
                    {
                        double len = Math.Min(reach, toGround / Math.Cos(half));
                        double r = len * Math.Sin(half), z = -len * Math.Cos(half);
                        Circle(into, a => new Point3D(r * Math.Cos(a), r * Math.Sin(a), z));
                        for (int k = 0; k < 4; k++) into.Add((origin, new Point3D(r * Math.Cos(k * Math.PI / 2), r * Math.Sin(k * Math.PI / 2), z)));
                        return (r, z);
                    }

                    double halfOuter = l.Angle / 2 * Math.PI / 180, halfInner = halfOuter * l.Inner / 100;
                    var rim = Cone(outer, halfOuter);
                    if (l.Inner > 0 && l.Inner < 100) Cone(inner, halfInner);
                    // [isik] its handles: the reach at the axis's end when it ends in the air (on the ground the card sets it), the cone and its core by their rims
                    double innerLen = Math.Min(reach, toGround / Math.Cos(halfInner));
                    if (reach < toGround) _lightHandles.Add((m.Transform(new Point3D(0, 0, -reach)), LightHandle.SpotReach));   // its reach ends in the air
                    _lightHandles.Add((m.Transform(new Point3D(rim.R, 0, rim.Z)), LightHandle.SpotAngle));
                    _lightHandles.Add((m.Transform(new Point3D(0, innerLen * Math.Sin(halfInner), -innerLen * Math.Cos(halfInner))), LightHandle.SpotInner));
                    break;
                }

                case SceneKind.Point:
                {
                    double r = l.Range;
                    if (r <= 0) break;
                    _lightHandles.Add((m.Transform(new Point3D(r, 0, 0)), LightHandle.PointReach));   // [isik] its reach, dragged
                    Circle(outer, a => new Point3D(r * Math.Cos(a), r * Math.Sin(a), 0));
                    Circle(outer, a => new Point3D(r * Math.Cos(a), 0, r * Math.Sin(a)));
                    Circle(outer, a => new Point3D(0, r * Math.Cos(a), r * Math.Sin(a)));
                    break;
                }

                default:
                {
                    const double len = 0.5, head = 0.06;
                    var tip = new Point3D(0, 0, -len);
                    outer.Add((origin, tip));
                    for (int k = 0; k < 4; k++)
                        outer.Add((tip, new Point3D(head * 0.5 * Math.Cos(k * Math.PI / 2), head * 0.5 * Math.Sin(k * Math.PI / 2), -len + head)));
                    break;
                }
            }

            if (outer.Count > 0) _selectionBoxes.Add((outer.Select(e => (m.Transform(e.Item1), m.Transform(e.Item2))).ToArray(), BoxActive));
            if (inner.Count > 0) _selectionBoxes.Add((inner.Select(e => (m.Transform(e.Item1), m.Transform(e.Item2))).ToArray(), BoxRelated));
        }
    }
}
