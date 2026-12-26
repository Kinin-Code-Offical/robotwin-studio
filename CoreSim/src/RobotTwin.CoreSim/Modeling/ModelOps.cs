using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    public enum Axis
    {
        X,
        Y,
        Z
    }

    /// <summary>Object-level operations of the modeller (add, duplicate, join, booleans, mirror, arrays …).</summary>
    public static class ModelOps
    {
        public static Vec3 AxisVector(Axis a) => a == Axis.X ? Vec3.UnitX : a == Axis.Y ? Vec3.UnitY : Vec3.UnitZ;

        // ------------------------------------------------------------------ transforms

        /// <summary>Splits an affine matrix into translation, Euler XYZ rotation (degrees) and scale.</summary>
        public static (Vec3 Position, Vec3 Rotation, Vec3 Scale) Decompose(Affine m)
        {
            var cx = new Vec3(m.M00, m.M10, m.M20);
            var cy = new Vec3(m.M01, m.M11, m.M21);
            var cz = new Vec3(m.M02, m.M12, m.M22);
            double sx = cx.Length, sy = cy.Length, sz = cz.Length;
            if (m.Determinant < 0) sx = -sx;
            var rx = sx != 0 ? cx / sx : Vec3.UnitX;
            var ry = sy != 0 ? cy / sy : Vec3.UnitY;
            var rz = sz != 0 ? cz / sz : Vec3.UnitZ;
            return (m.Translation, EulerFromMatrix(rx, ry, rz), new Vec3(sx, sy, sz));
        }

        /// <summary>Euler XYZ (degrees) of a rotation given by its columns (R = Rz·Ry·Rx).</summary>
        public static Vec3 EulerFromMatrix(Vec3 c0, Vec3 c1, Vec3 c2)
        {
            double r00 = c0.X, r10 = c0.Y, r20 = c0.Z, r01 = c1.X, r11 = c1.Y, r21 = c1.Z, r22 = c2.Z;
            double a, b, c;
            if (Math.Abs(r20) < 0.9999999)
            {
                b = Math.Asin(-r20);
                a = Math.Atan2(r21, r22);
                c = Math.Atan2(r10, r00);
            }
            else
            {
                b = r20 < 0 ? Math.PI / 2 : -Math.PI / 2;
                a = 0;
                c = Math.Atan2(-r01, r11);
            }

            const double k = 180 / Math.PI;
            return new Vec3(Clean(a * k), Clean(b * k), Clean(c * k));
        }

        private static double Clean(double deg)
        {
            double r = Math.Round(deg, 9);
            return r == 0 ? 0 : r;
        }

        /// <summary>Sets the local transform so the object ends up with the given world matrix.</summary>
        public static void SetWorldMatrix(ModelDocument doc, ModelObject o, Affine world)
        {
            var local = doc.ParentMatrix(o).Inverse() * world;
            var (p, r, s) = Decompose(local);
            o.Transform.Position = Round(p);
            o.Transform.Rotation = r;
            o.Transform.Scale = Round(s);
        }

        private static Vec3 Round(Vec3 v) => new Vec3(Math.Round(v.X, 9), Math.Round(v.Y, 9), Math.Round(v.Z, 9));

        // ------------------------------------------------------------------ create

        /// <summary>Adds a primitive standing on the floor at (x, y).</summary>
        public static ModelObject AddPrimitive(ModelDocument doc, PrimitiveKind kind, double x = 0, double y = 0, double floorZ = 0)
        {
            var spec = PrimitiveSchema.Create(kind);
            var o = new ModelObject { Name = NewNames.Of(PrimitiveSchema.Name(kind)), Primitive = spec, Anchor = "bottom" };   // [api-cad] it stands there, whatever its dimensions become
            doc.Add(o);
            o.Transform.Position = new Vec3(x, y, floorZ + PrimitiveSchema.BottomOffset(spec));
            return o;
        }

        public static ModelObject AddMesh(ModelDocument doc, PolyMesh mesh, string name)
        {
            var o = new ModelObject { Name = name };
            o.SetMesh(mesh);
            return doc.Add(o);
        }

        /// <summary>Copies objects where they stand, what is parented under them with them; returns the copies, the asked ones' first.</summary>
        public static List<ModelObject> Duplicate(ModelDocument doc, IEnumerable<ModelObject> objects) => CopyGroups(doc, objects).ConvertAll(x => x.Copy);

        /// <summary>
        /// [b51-kopan-baglar] Copies of whole groups: an object's children are copied with it and hang on its copy (one left on the
        /// original stayed behind when the copy moved). An asked object keeps its own parent unless that is copied too.
        /// </summary>
        private static List<(ModelObject From, ModelObject Copy)> CopyGroups(ModelDocument doc, IEnumerable<ModelObject> objects)
        {
            var pairs = new List<(ModelObject From, ModelObject Copy)>();
            var copyOf = new Dictionary<string, ModelObject>(StringComparer.Ordinal);
            foreach (var o in doc.WithDescendants(objects.ToList()))
            {
                var c = o.Clone();
                c.Name = o.Name;
                doc.Add(c);
                copyOf[o.Id] = c;
                pairs.Add((o, c));
            }

            foreach (var (_, c) in pairs)
                if (c.ParentId != null && copyOf.TryGetValue(c.ParentId, out var parent)) c.ParentId = parent.Id;
            return pairs;
        }

        /// <summary>The copies whose parent is not one of them: the rest go where these go.</summary>
        public static List<ModelObject> TopOf(IReadOnlyCollection<ModelObject> objects)
        {
            var ids = new HashSet<string>(objects.Select(o => o.Id), StringComparer.Ordinal);
            return objects.Where(o => o.ParentId == null || !ids.Contains(o.ParentId)).ToList();
        }

        /// <summary>Copies of groups laid elsewhere in the world by a rigid move.</summary>
        private static List<ModelObject> CopiesAt(ModelDocument doc, IEnumerable<ModelObject> objects, Affine move)
        {
            var pairs = CopyGroups(doc, objects);
            var copies = pairs.ConvertAll(x => x.Copy);
            var top = new HashSet<ModelObject>(TopOf(copies));
            foreach (var (from, copy) in pairs)
                if (top.Contains(copy)) SetWorldMatrix(doc, copy, move * doc.WorldMatrix(from));
            return copies;
        }

        /// <summary>Where a group's objects go when it is mirrored: every one its own way, parents before what hangs on them.</summary>
        private static void MirrorGroup(ModelDocument doc, List<(ModelObject From, ModelObject To)> pairs, Affine mirror, bool studies)
        {
            var localMirror = Affine.Scale(new Vec3(-1, 1, 1));
            var worlds = pairs.ToDictionary(x => x.To, x => mirror * doc.WorldMatrix(x.From) * localMirror);
            int Depth(ModelObject o)
            {
                int n = 0;
                for (var p = doc.Find(o.ParentId); p != null && n <= doc.Objects.Count; p = doc.Find(p.ParentId)) n++;
                return n;
            }

            foreach (var (from, to) in pairs.OrderBy(x => Depth(x.To)).ToList())
            {
                MirrorPicks(doc, to, from, localMirror, studies);
                if (!from.IsReference && !IsSymmetricPrimitive(from)) to.SetMesh(from.LocalMesh().Transformed(localMirror));
                SetWorldMatrix(doc, to, worlds[to]);
            }
        }

        // ------------------------------------------------------------------ combine

        /// <summary>Merges the objects' meshes into <paramref name="active"/> (Ctrl+J); the others are removed.</summary>
        public static ModelObject Join(ModelDocument doc, ModelObject active, IEnumerable<ModelObject> others)
        {
            var inv = doc.WorldMatrix(active).Inverse();
            var mesh = active.LocalMesh().Clone();
            foreach (var o in others.Where(o => o != active).ToList())
            {
                mesh.Append(doc.WorldMesh(o).Transform(inv));
                doc.Remove(o);
            }

            active.SetMesh(mesh);
            return active;
        }

        /// <summary>
        /// Boolean of the target with the tools (difference subtracts every tool). The target
        /// becomes an editable mesh; tools are removed unless <paramref name="keepTools"/> (then hidden).
        /// </summary>
        public static ModelObject Boolean(ModelDocument doc, ModelObject target, IEnumerable<ModelObject> tools, BooleanOp op, bool keepTools = false)
        {
            var toolList = tools.Where(t => t != target).ToList();
            var result = doc.WorldMesh(target);
            result = Csg.Apply(result, toolList.Select(doc.WorldMesh), op);
            result.Transform(doc.WorldMatrix(target).Inverse());
            target.SetMesh(result);
            foreach (var t in toolList)
            {
                if (keepTools) t.Visible = false;
                else doc.Remove(t);
            }

            return target;
        }

        /// <summary>Turns a primitive into an editable mesh (keeps the transform).</summary>
        public static void ConvertToMesh(ModelObject o)
        {
            // [d10-7] a mesh-based part with features is baked too (its history applied into its mesh)
            if (o.Primitive == null && o.Features is not { Count: > 0 }) return;
            o.SetMesh(o.LocalMesh().Clone());
        }

        /// <summary>Bakes rotation and scale into the mesh (Ctrl+A); the position stays. With neither there is nothing to bake: a parametric part keeps its dimensions.</summary>
        public static bool ApplyTransform(ModelDocument doc, ModelObject o)
        {
            var t = o.Transform;
            if (t.RX == 0 && t.RY == 0 && t.RZ == 0 && t.SX == 1 && t.SY == 1 && t.SZ == 1) return false;
            var lin = Affine.Euler(t.Rotation) * Affine.Scale(t.Scale);
            var mesh = o.LocalMesh().Transformed(lin);
            o.SetMesh(mesh);
            // children keep their world placement
            var children = doc.Children(o.Id).Select(c => (c, doc.WorldMatrix(c))).ToList();
            t.Rotation = Vec3.Zero;
            t.Scale = new Vec3(1, 1, 1);
            foreach (var (c, w) in children) SetWorldMatrix(doc, c, w);
            return true;
        }

        /// <summary>Moves the object origin to the centre of its bounding box without moving the geometry.</summary>
        public static void OriginToGeometry(ModelDocument doc, ModelObject o)
        {
            var local = o.LocalMesh();
            if (local.IsEmpty) return;
            var c = local.Bounds.Center;
            var world = doc.WorldMatrix(o);
            var mesh = local.Clone().Translate(-c);
            o.SetMesh(mesh);
            SetWorldMatrix(doc, o, world * Affine.Translate(c));
        }

        /// <summary>Moves the selected faces of a mesh object into a new object (P → Separate).</summary>
        public static ModelObject? Separate(ModelDocument doc, ModelObject o, IEnumerable<int> faces)
        {
            var sel = new HashSet<int>(faces);
            if (sel.Count == 0 || o.Primitive != null) return null;
            var src = o.LocalMesh().Clone();
            var part = new PolyMesh();
            part.Vertices.AddRange(src.Vertices);
            foreach (int f in sel.Where(f => f < src.Faces.Count)) part.Faces.Add((int[])src.Faces[f].Clone());
            part.RemoveUnusedVertices();
            MeshEdit.DeleteFaces(src, sel);
            o.SetMesh(src);
            var c = o.Clone();
            c.Name = o.Name;
            doc.Add(c);
            c.SetMesh(part);
            ShareRegions(o, c);
            return c;
        }

        // ------------------------------------------------------------------ slice

        /// <summary>
        /// Cuts an object in two with a world plane: <paramref name="o"/> keeps the part behind the plane,
        /// a new object gets the part in front; both openings are capped so each piece is a closed solid
        /// again. Returns null when the plane misses the object.
        /// </summary>
        public static ModelObject? Slice(ModelDocument doc, ModelObject o, Vec3 worldPoint, Vec3 worldNormal)
        {
            var src = o.LocalMesh();
            if (src.IsEmpty) return null;
            var w = doc.WorldMatrix(o);
            var lp = w.Inverse().Apply(worldPoint);
            // a plane's normal maps with the transpose of the linear part (exact under non-uniform scale)
            var n = worldNormal;
            var ln = new Vec3(w.M00 * n.X + w.M10 * n.Y + w.M20 * n.Z, w.M01 * n.X + w.M11 * n.Y + w.M21 * n.Z, w.M02 * n.X + w.M12 * n.Y + w.M22 * n.Z);
            var (front, back) = MeshCut.Slice(src, lp, ln);
            if (front.IsEmpty || back.IsEmpty) return null;
            o.SetMesh(back);
            var c = o.Clone();
            c.Name = o.Name;
            doc.Add(c);
            c.SetMesh(front);
            ShareRegions(o, c);
            return c;
        }

        /// <summary>[analiz-yuzey] A part in two pieces: each keeps the regions (they were copied) that have faces on it.</summary>
        private static void ShareRegions(ModelObject one, ModelObject other)
        {
            if (one.Regions == null) return;
            foreach (var o in new[] { one, other })
            {
                foreach (var r in o.Regions!)
                {
                    r.Surface = o.FollowPicked(r.Faces, r.Surface);
                    if (r.Surface is { Lost: > 0 } && r.Faces.Count > 0) r.Surface = null;   // the rest of it went with the other piece
                }
            }

            // one that is on neither any more stays where it was picked, and is said to be lost there
            var here = new HashSet<string>(one.Regions.Concat(other.Regions!).Where(r => r.Faces.Count > 0).Select(r => r.Name));
            one.Regions.RemoveAll(r => r.Faces.Count == 0 && here.Contains(r.Name));
            other.Regions!.RemoveAll(r => r.Faces.Count == 0);
            if (one.Regions.Count == 0) one.Regions = null;
            if (other.Regions.Count == 0) other.Regions = null;
        }

        // ------------------------------------------------------------------ mirror & arrays

        /// <summary>Its own mirror image, so its placement alone mirrors it: not once steps are cut into it on one side.</summary>
        private static bool IsSymmetricPrimitive(ModelObject o) =>
            o.Primitive != null && o.Features is not { Count: > 0 } && (o.Primitive.Kind == PrimitiveKind.Box || o.Primitive.Kind == PrimitiveKind.Cylinder || o.Primitive.Kind == PrimitiveKind.Cone ||
                                    o.Primitive.Kind == PrimitiveKind.Sphere || o.Primitive.Kind == PrimitiveKind.Torus || o.Primitive.Kind == PrimitiveKind.Tube);

        /// <summary>
        /// Mirrored copies across the document plane through <paramref name="center"/> perpendicular to <paramref name="axis"/>
        /// (left/right versions of a part). Symmetric primitives stay parametric.
        /// </summary>
        public static List<ModelObject> MirrorCopy(ModelDocument doc, IEnumerable<ModelObject> objects, Axis axis, Vec3 center) =>
            MirrorCopy(doc, objects, AxisVector(axis), center);

        /// <summary>[refgeom] Mirrored copies across any plane: through <paramref name="center"/>, square to <paramref name="normal"/>.</summary>
        public static List<ModelObject> MirrorCopy(ModelDocument doc, IEnumerable<ModelObject> objects, Vec3 normal, Vec3 center)
        {
            var pairs = CopyGroups(doc, objects);
            MirrorGroup(doc, pairs, Affine.Mirror(normal.Normalized(), center), studies: false);
            return pairs.ConvertAll(x => x.Copy);
        }

        /// <summary>
        /// [analiz-yuzey] What was picked on a part that is its own mirror image: its faces kept their numbers but changed sides, so the
        /// picks are looked for where the mirror took them. A baked part's faces are mirrored with it, numbers and all.
        /// </summary>
        private static void MirrorPicks(ModelDocument doc, ModelObject o, ModelObject from, Affine localMirror, bool studies)
        {
            if (!IsSymmetricPrimitive(from)) return;
            PickedSurface? Follow(List<int> faces, PickedSurface? was)
            {
                var kept = from.FollowPicked(faces, was);
                return kept == null ? null : o.FollowPicked(faces, PickedSurface.Moved(kept, localMirror));
            }

            foreach (var r in o.Regions ?? Enumerable.Empty<MeshRegion>()) r.Surface = Follow(r.Faces, r.Surface);
            if (!studies) return;
            foreach (var s in (doc.Studies ?? Enumerable.Empty<Analysis.Studies.PartStudy>()).Where(s => s.ObjectId == o.Id)) s.Follow(Follow);
        }

        /// <summary>Mirrors objects in place (their meshes are baked).</summary>
        public static void MirrorInPlace(ModelDocument doc, IEnumerable<ModelObject> objects, Axis axis, Vec3 center)
        {
            MirrorGroup(doc, doc.WithDescendants(objects.ToList()).ConvertAll(o => (o, o)), Affine.Mirror(AxisVector(axis), center), studies: true);
        }

        /// <summary><paramref name="count"/> − 1 copies, each moved by <paramref name="offset"/> (mm) from the previous one.</summary>
        public static List<ModelObject> ArrayLinear(ModelDocument doc, IEnumerable<ModelObject> objects, int count, Vec3 offset)
        {
            var result = new List<ModelObject>();
            var src = objects.ToList();
            for (int i = 1; i < Math.Max(1, count); i++) result.AddRange(CopiesAt(doc, src, Affine.Translate(offset * i)));

            return result;
        }

        /// <summary>
        /// <paramref name="count"/> − 1 copies rotated about an axis through <paramref name="center"/>;
        /// <paramref name="totalDegrees"/> = 360 spreads them evenly around the circle.
        /// </summary>
        public static List<ModelObject> ArrayCircular(ModelDocument doc, IEnumerable<ModelObject> objects, int count, double totalDegrees, Axis axis, Vec3 center) =>
            ArrayCircular(doc, objects, count, totalDegrees, AxisVector(axis), center);

        /// <summary>[refgeom] A circular pattern about any axis: along <paramref name="axis"/>, through <paramref name="center"/>.</summary>
        public static List<ModelObject> ArrayCircular(ModelDocument doc, IEnumerable<ModelObject> objects, int count, double totalDegrees, Vec3 axis, Vec3 center)
        {
            var result = new List<ModelObject>();
            var src = objects.ToList();
            count = Math.Max(1, count);
            double step = Math.Abs(totalDegrees) >= 359.999 ? totalDegrees / count : count > 1 ? totalDegrees / (count - 1) : 0;
            for (int i = 1; i < count; i++)
            {
                var rot = Affine.Translate(center) * Affine.Rotate(axis.Normalized(), step * i) * Affine.Translate(-center);
                result.AddRange(CopiesAt(doc, src, rot));
            }

            return result;
        }

        // ------------------------------------------------------------------ export

        public static Aabb WorldBounds(ModelDocument doc, IEnumerable<ModelObject> objects)
        {
            var b = Aabb.Empty;
            foreach (var o in objects) b = b.Union(doc.WorldMesh(o).Bounds);
            return b;
        }

        /// <summary>All objects merged into one polygon mesh in document coordinates (mm).</summary>
        public static PolyMesh Merged(ModelDocument doc, IEnumerable<ModelObject> objects)
        {
            var m = new PolyMesh();
            foreach (var o in objects) m.Append(doc.WorldMesh(o));
            return m;
        }

        /// <summary>
        /// Triangle mesh in metres for export or the world, with per-triangle colours of the
        /// objects; <paramref name="name"/> becomes the mesh name.
        /// </summary>
        public static MeshModel ToMeshModel(ModelDocument doc, IEnumerable<ModelObject> objects, string name) => ToMeshModel(doc, objects, name, out _);

        /// <summary>
        /// [mesh-bolge] The objects as one triangle mesh (metres) and their regions as triangles of it, in the order the
        /// objects' triangles are appended: what a world object sent from the part carries (<c>WorldObject.Regions</c>).
        /// </summary>
        public static MeshModel ToMeshModel(ModelDocument doc, IEnumerable<ModelObject> objects, string name, out List<MeshRegion> regions)
        {
            var result = new MeshModel { Name = name };
            regions = new List<MeshRegion>();
            foreach (var o in objects)
            {
                var tri = doc.WorldMesh(o).Triangulate(out var triangleFace);
                if (o.Regions is { Count: > 0 }) regions.AddRange(MeshRegion.ToTriangles(o.Regions, triangleFace, result.TriangleCount));
                tri.Scale(0.001);
                MeshColor col;
                try
                {
                    col = MeshColor.FromHex(o.Color);
                }
                catch (FormatException)
                {
                    col = MeshColor.DefaultGrey;
                }

                tri.TriangleColors = Enumerable.Repeat(col, tri.TriangleCount).ToList();
                result.Append(tri);
            }

            return result;
        }

        /// <summary>Imports a triangle mesh (metres, from <see cref="MeshModel.Load(string, MeshLoadOptions)"/>) as a mm polygon mesh with merged coplanar faces.</summary>
        public static PolyMesh FromImported(MeshModel mesh) => FromImported(mesh, out _);

        /// <summary>
        /// [d10-7] As <see cref="FromImported(MeshModel)"/>, mended on the way (<see cref="MeshRepair"/>): coincident vertices
        /// welded, empty and doubled faces dropped, T-junctions split, small holes filled, faces turned outwards.
        /// </summary>
        public static PolyMesh FromImported(MeshModel mesh, out MeshRepairReport repair)
        {
            var size = mesh.Bounds.Size;
            double tol = Math.Max(1e-6, Math.Max(size.X, Math.Max(size.Y, size.Z)) * 1000 * 1e-7);
            var p = new PolyMesh();   // unwelded: the repair counts what it welds and what that collapses
            foreach (var v in mesh.Vertices) p.Vertices.Add(v * 1000);
            for (int t = 0; t < mesh.TriangleCount; t++) p.Faces.Add(new[] { mesh.Indices[3 * t], mesh.Indices[3 * t + 1], mesh.Indices[3 * t + 2] });
            repair = p.Faces.Count <= 400_000 ? MeshRepair.Repair(p, tol) : new MeshRepairReport { Welded = p.Weld(tol) };
            repair.Welded = Math.Max(0, repair.Welded - CornersShared(mesh));
            if (p.Faces.Count <= 200_000) p.DissolveCoplanar(1e-3, tol * 10);
            return p;
        }

        /// <summary>The welds every triangle soup needs (its corners stored once per triangle), not counted as a repair.</summary>
        private static int CornersShared(MeshModel mesh) => mesh.TriangleCount * 3 - mesh.AnalyzeTopology().UniquePositions;
    }
}
