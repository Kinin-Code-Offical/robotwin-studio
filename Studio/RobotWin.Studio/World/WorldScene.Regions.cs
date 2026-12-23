using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [mesh-bolge] A model split by its flexible regions bends on screen as it does in the physics: while the world runs
    /// (or a replay plays) each rigid piece is drawn where the physics has it in the model's frame
    /// (<see cref="WorldPhysics.RegionPiecesLocal"/>, the replay's regp/ channels), and each band between two pieces is
    /// drawn bent: every point of it goes with the piece on its side, blended across the band's length, so the band stays
    /// joined to both. Stopped, it is the one model again.
    /// </summary>
    public sealed partial class WorldScene
    {
        /// <summary>A band drawn between its two pieces: its triangles' points at rest, and how far each is toward piece B (0–1).</summary>
        private sealed class RegionBand
        {
            public int A, B;
            public Point3D[] Rest = Array.Empty<Point3D>();
            public double[] Toward = Array.Empty<double>();
            public MeshGeometry3D Geometry = new MeshGeometry3D();
            public GeometryModel3D Model = null!;
        }

        /// <summary>The model's group for a split model: the whole model in a holder, its pieces and bands (hidden until it runs).</summary>
        private void AddRegionParts(Item it, Model3DGroup group)
        {
            var o = it.Object;
            if (it.FlexParts != null || !WorldPhysics.HasFlexRegions(o) || o.Mesh == null) return;
            MeshModel mesh;
            MeshRegionLayout layout;
            try
            {
                mesh = MeshModel.FromEmbedded(o.Mesh);
                var mb = mesh.Bounds;
                mesh.Translate(new Vec3(-(mb.Min.X + mb.Max.X) / 2, -(mb.Min.Y + mb.Max.Y) / 2, -mb.Min.Z));   // as the model is drawn and built
                layout = WorldPhysics.RegionLayout(o, mesh);
            }
            catch (Exception ex) when (ex is FormatException || ex is System.IO.InvalidDataException || ex is ArgumentException || ex is InvalidOperationException)
            {
                return;
            }

            if (layout.Bands.Count == 0 || layout.Pieces.Count < 2) return;
            var (front, back) = MaterialOf(it.Model.Body);
            group.Children.Remove(it.Model.Body);
            it.FlexHolder = new Model3DGroup { Transform = new MatrixTransform3D() };
            it.FlexHolder.Children.Add(it.Model.Body);
            group.Children.Insert(0, it.FlexHolder);
            it.FlexParts = new List<MatrixTransform3D>();
            it.FlexModels = new List<GeometryModel3D>();
            it.FlexFront = front;
            it.FlexBack = back;
            foreach (var piece in layout.Pieces)
            {
                var transform = new MatrixTransform3D(Hidden);
                var model = new GeometryModel3D(Triangles(mesh, piece.Triangles), front) { BackMaterial = back, Transform = transform };
                group.Children.Add(model);
                it.FlexParts.Add(transform);
                it.FlexModels.Add(model);
            }

            // each band: its points blended from piece A's pose to piece B's across its length (the side away from the pivot)
            Vec3 Centre(MeshPiece p)
            {
                var c = Vec3.Zero;
                int n = 0;
                foreach (int t in p.Triangles)
                    for (int k = 0; k < 3; k++)
                    {
                        c += mesh.Vertices[mesh.Indices[3 * t + k]];
                        n++;
                    }

                return n > 0 ? c / n : c;
            }

            it.RegionBands = new List<RegionBand>();
            foreach (var band in layout.Bands)
            {
                var across = Centre(layout.Pieces[band.B]) - Centre(layout.Pieces[band.A]);
                across -= band.Axis * across.Dot(band.Axis);
                across = across.LengthSquared > 1e-18 ? across.Normalized() : Vec3.Zero;
                double length = Math.Max(1e-6, band.Length);
                var geometry = Triangles(mesh, band.Triangles);
                var rest = geometry.Positions.ToArray();
                var toward = rest.Select(p =>
                {
                    double s = (new Vec3(p.X, p.Y, p.Z) - band.Pivot).Dot(across);
                    double u = Math.Max(0, Math.Min(1, 0.5 + s / length));
                    return u * u * (3 - 2 * u);   // smooth at both ends
                }).ToArray();
                geometry.Normals = new Vector3DCollection();   // none: worked out again as it bends
                var model = new GeometryModel3D(geometry, front) { BackMaterial = back, Transform = new MatrixTransform3D(Hidden) };
                group.Children.Add(model);
                it.RegionBands.Add(new RegionBand { A = band.A, B = band.B, Rest = rest, Toward = toward, Geometry = geometry, Model = model });
            }
        }

        /// <summary>Some triangles of a mesh as their own geometry (flat shaded).</summary>
        private static MeshGeometry3D Triangles(MeshModel mesh, IEnumerable<int> triangles)
        {
            var g = new MeshGeometry3D();
            foreach (int t in triangles)
            {
                var a = mesh.Vertices[mesh.Indices[3 * t]];
                var b = mesh.Vertices[mesh.Indices[3 * t + 1]];
                var c = mesh.Vertices[mesh.Indices[3 * t + 2]];
                var n = (b - a).Cross(c - a);
                var normal = n.LengthSquared > 0 ? n.Normalized() : new Vec3(0, 0, 1);
                int i = g.Positions.Count;
                foreach (var v in new[] { a, b, c })
                {
                    g.Positions.Add(new Point3D(v.X, v.Y, v.Z));
                    g.Normals.Add(new Vector3D(normal.X, normal.Y, normal.Z));
                }

                g.TriangleIndices.Add(i);
                g.TriangleIndices.Add(i + 1);
                g.TriangleIndices.Add(i + 2);
            }

            return g;
        }

        /// <summary>A split model's pieces where the physics (or the replay) has them, its bands bent between them; stopped, the one model.</summary>
        private void UpdateRegionParts(Item it, IEngineView? run)
        {
            var pieces = Playback != null ? Playback.RegionPiecesLocal(it.Object.Id) : run?.RegionPiecesLocal(it.Object.Id);
            if (pieces == null || it.FlexParts == null || it.FlexHolder == null || pieces.Count != it.FlexParts.Count)
            {
                if (it.FlexHolder != null) ((MatrixTransform3D)it.FlexHolder.Transform).Matrix = Matrix3D.Identity;
                foreach (var part in it.FlexParts ?? new List<MatrixTransform3D>()) part.Matrix = Hidden;
                foreach (var band in it.RegionBands!) ((MatrixTransform3D)band.Model.Transform).Matrix = Hidden;
                return;
            }

            ((MatrixTransform3D)it.FlexHolder.Transform).Matrix = Hidden;
            for (int i = 0; i < pieces.Count; i++)
            {
                var (position, orientation) = pieces[i];
                var m = Matrix3D.Identity;
                m.Rotate(new Quaternion(orientation.X, orientation.Y, orientation.Z, orientation.W));
                m.Translate(new Vector3D(position.X, position.Y, position.Z));
                it.FlexParts[i].Matrix = m;
            }

            foreach (var band in it.RegionBands!)
            {
                var a = it.FlexParts[band.A].Matrix;
                var b = it.FlexParts[band.B].Matrix;
                var points = new Point3DCollection(band.Rest.Length);
                for (int k = 0; k < band.Rest.Length; k++)
                {
                    var pa = a.Transform(band.Rest[k]);
                    var pb = b.Transform(band.Rest[k]);
                    double w = band.Toward[k];
                    points.Add(new Point3D(pa.X + (pb.X - pa.X) * w, pa.Y + (pb.Y - pa.Y) * w, pa.Z + (pb.Z - pa.Z) * w));
                }

                band.Geometry.Positions = points;
                ((MatrixTransform3D)band.Model.Transform).Matrix = Matrix3D.Identity;
            }
        }
    }
}
