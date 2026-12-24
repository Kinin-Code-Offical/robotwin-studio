using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class MeshModel
    {
        // ================================================================== COLLADA (.dae)
        //
        // [urdf] [dae] The meshes ROS robots draw their links with (UR, Franka, many vendors' URDFs): the geometries' triangles,
        // polylists and polygons (fanned into triangles), placed by the visual scene's node transforms (matrix, translate, rotate,
        // scale, through instance_node), in the file's own unit (asset/unit meter). Each triangle takes the diffuse colour of the
        // material its primitive is bound to (phong, blinn, lambert, constant). The file's up axis is not applied, as ROS's
        // viewers (RViz, Gazebo) do not: a URDF author places the mesh in the link frame as the numbers stand.

        internal static MeshModel ReadDae(Stream stream, MeshLoadOptions options)
        {
            XDocument doc;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (var xr = XmlReader.Create(stream, settings)) doc = XDocument.Load(xr);
            var root = doc.Root ?? throw new InvalidDataException("COLLADA kökü yok.");
            XNamespace ns = root.Name.Namespace;
            XElement? E(XElement? e, string name) => e?.Element(ns + name);
            IEnumerable<XElement> All(XElement? e, string name) => e?.Elements(ns + name) ?? Enumerable.Empty<XElement>();
            var ids = root.Descendants().Where(x => x.Attribute("id") != null).GroupBy(x => (string)x.Attribute("id")!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            XElement? Ref(string? url) => url != null && url.StartsWith("#", StringComparison.Ordinal) && ids.TryGetValue(url.Substring(1), out var x) ? x : null;

            double unit = 1.0;
            if (E(E(root, "asset"), "unit")?.Attribute("meter") is { } meter && double.TryParse(meter.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double m) && m > 0) unit = m;
            double factor = unit * options.Scale;
            var up = options.UpAxis;

            var model = new MeshModel();
            var colors = new List<MeshColor>();
            bool anyColor = false;

            // ---------------------------------------------------------------- materials: symbol → diffuse colour
            MeshColor? ColorOf(XElement? material)
            {
                var effect = Ref((string?)E(material, "instance_effect")?.Attribute("url"));
                var technique = effect?.Descendants(ns + "technique").FirstOrDefault(t => t.Parent?.Name == ns + "profile_COMMON");
                var shading = technique?.Elements().FirstOrDefault(x => x.Name == ns + "phong" || x.Name == ns + "blinn" || x.Name == ns + "lambert" || x.Name == ns + "constant");
                var color = E(E(shading, "diffuse"), "color") ?? E(E(shading, "emission"), "color");
                if (color == null) return null;
                var c = Floats(color.Value);
                if (c.Length < 3) return null;
                byte B(double v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v * 255)));
                return new MeshColor(B(c[0]), B(c[1]), B(c[2]), c.Length > 3 ? B(c[3]) : (byte)255);
            }

            // ---------------------------------------------------------------- one geometry, placed by a transform
            void AddGeometry(XElement geometry, double[] transform, Dictionary<string, MeshColor?> bound)
            {
                var mesh = E(geometry, "mesh");
                if (mesh == null) return;
                var sources = new Dictionary<string, (double[] Data, int Stride)>(StringComparer.Ordinal);
                foreach (var s in All(mesh, "source"))
                {
                    var data = Floats(E(s, "float_array")?.Value ?? string.Empty);
                    int stride = (int?)E(E(s, "technique_common"), "accessor")?.Attribute("stride") ?? 3;
                    sources[(string)s.Attribute("id")! ?? string.Empty] = (data, Math.Max(1, stride));
                }

                string? positionSource = null;
                var vertices = E(mesh, "vertices");
                foreach (var input in All(vertices, "input"))
                    if ((string?)input.Attribute("semantic") == "POSITION") positionSource = ((string?)input.Attribute("source"))?.TrimStart('#');
                if (positionSource == null || !sources.TryGetValue(positionSource, out var positions)) return;
                // a mirroring transform turns the triangles inside out: their winding is turned back
                double det = transform[0] * (transform[5] * transform[10] - transform[6] * transform[9])
                             - transform[1] * (transform[4] * transform[10] - transform[6] * transform[8])
                             + transform[2] * (transform[4] * transform[9] - transform[5] * transform[8]);
                bool mirrored = det < 0;

                foreach (var prim in mesh.Elements())
                {
                    string kind = prim.Name.LocalName;
                    if (kind != "triangles" && kind != "polylist" && kind != "polygons") continue;
                    var inputs = All(prim, "input").ToList();
                    int stride = inputs.Count == 0 ? 1 : inputs.Max(i => (int?)i.Attribute("offset") ?? 0) + 1;
                    int vertexOffset = (int?)inputs.FirstOrDefault(i => (string?)i.Attribute("semantic") == "VERTEX")?.Attribute("offset") ?? 0;
                    string? material = (string?)prim.Attribute("material");
                    var color = material != null && bound.TryGetValue(material, out var bc) ? bc : null;

                    var polygons = new List<int[]>();
                    if (kind == "triangles")
                    {
                        var p = Ints(E(prim, "p")?.Value ?? string.Empty);
                        for (int k = 0; k + 3 * stride <= p.Length; k += 3 * stride)
                            polygons.Add(new[] { p[k + vertexOffset], p[k + stride + vertexOffset], p[k + 2 * stride + vertexOffset] });
                    }
                    else if (kind == "polylist")
                    {
                        var counts = Ints(E(prim, "vcount")?.Value ?? string.Empty);
                        var p = Ints(E(prim, "p")?.Value ?? string.Empty);
                        int at = 0;
                        foreach (int n in counts)
                        {
                            if (at + n * stride > p.Length) break;
                            polygons.Add(Enumerable.Range(0, n).Select(v => p[at + v * stride + vertexOffset]).ToArray());
                            at += n * stride;
                        }
                    }
                    else
                    {
                        foreach (var pe in All(prim, "p"))
                        {
                            var p = Ints(pe.Value);
                            polygons.Add(Enumerable.Range(0, p.Length / stride).Select(v => p[v * stride + vertexOffset]).ToArray());
                        }
                    }

                    var index = new Dictionary<int, int>();
                    int Vertex(int i)
                    {
                        if (index.TryGetValue(i, out int at)) return at;
                        int b = i * positions.Stride;
                        double x = b + 2 < positions.Data.Length ? positions.Data[b] : 0, y = b + 2 < positions.Data.Length ? positions.Data[b + 1] : 0, z = b + 2 < positions.Data.Length ? positions.Data[b + 2] : 0;
                        var t = Apply(transform, x, y, z);
                        model.Vertices.Add(FromFile(t.X, t.Y, t.Z, factor, up));
                        index[i] = model.Vertices.Count - 1;
                        return model.Vertices.Count - 1;
                    }

                    foreach (var poly in polygons)
                        foreach (var (first, second, third) in FaceTriangles(poly.Length, i => model.Vertices[Vertex(poly[i])]))
                        {
                            model.Indices.Add(Vertex(poly[first]));
                            model.Indices.Add(Vertex(poly[mirrored ? third : second]));
                            model.Indices.Add(Vertex(poly[mirrored ? second : third]));
                            colors.Add(color ?? new MeshColor(200, 200, 200));
                            anyColor |= color != null;
                        }
                }
            }

            // ---------------------------------------------------------------- the visual scene's nodes
            void Walk(XElement node, double[] parent, int depth)
            {
                if (depth > 64) return;
                var local = Identity();
                foreach (var t in node.Elements())
                {
                    var v = Floats(t.Value);
                    switch (t.Name.LocalName)
                    {
                        case "matrix" when v.Length >= 16: local = Multiply(local, v); break;
                        case "translate" when v.Length >= 3: local = Multiply(local, new double[] { 1, 0, 0, v[0], 0, 1, 0, v[1], 0, 0, 1, v[2], 0, 0, 0, 1 }); break;
                        case "scale" when v.Length >= 3: local = Multiply(local, new double[] { v[0], 0, 0, 0, 0, v[1], 0, 0, 0, 0, v[2], 0, 0, 0, 0, 1 }); break;
                        case "rotate" when v.Length >= 4: local = Multiply(local, Rotation(v[0], v[1], v[2], v[3] * Math.PI / 180)); break;
                    }
                }

                var world = Multiply(parent, local);
                foreach (var ig in All(node, "instance_geometry"))
                {
                    if (Ref((string?)ig.Attribute("url")) is not { } geometry) continue;
                    var bound = new Dictionary<string, MeshColor?>(StringComparer.Ordinal);
                    foreach (var im in ig.Descendants(ns + "instance_material"))
                        if ((string?)im.Attribute("symbol") is { } symbol) bound[symbol] = ColorOf(Ref((string?)im.Attribute("target")));
                    AddGeometry(geometry, world, bound);
                }

                foreach (var child in All(node, "node")) Walk(child, world, depth + 1);
                foreach (var inode in All(node, "instance_node"))
                    if (Ref((string?)inode.Attribute("url")) is { } target) Walk(target, world, depth + 1);
            }

            var scene = Ref((string?)E(E(root, "scene"), "instance_visual_scene")?.Attribute("url"))
                        ?? E(E(root, "library_visual_scenes"), "visual_scene");
            if (scene != null)
            {
                foreach (var node in All(scene, "node")) Walk(node, Identity(), 0);
            }
            else
            {
                foreach (var geometry in All(E(root, "library_geometries"), "geometry")) AddGeometry(geometry, Identity(), new Dictionary<string, MeshColor?>());
            }

            if (model.Indices.Count == 0) throw new InvalidDataException("COLLADA dosyasında üçgen yok.");
            if (anyColor) model.TriangleColors = colors;
            model.Name = (string?)E(E(root, "asset"), "title") ?? string.Empty;
            return model;
        }

        private static double[] Floats(string text) =>
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0).ToArray();

        private static int[] Ints(string text) =>
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0).ToArray();

        private static double[] Identity() => new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

        /// <summary>a · b for row-major 4 × 4 matrices (COLLADA's matrix element is row-major, column vectors).</summary>
        private static double[] Multiply(double[] a, double[] b)
        {
            var r = new double[16];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                {
                    double s = 0;
                    for (int k = 0; k < 4; k++) s += a[4 * i + k] * b[4 * k + j];
                    r[4 * i + j] = s;
                }

            return r;
        }

        private static double[] Rotation(double x, double y, double z, double angle)
        {
            double len = Math.Sqrt(x * x + y * y + z * z);
            if (len < 1e-12) return Identity();
            x /= len;
            y /= len;
            z /= len;
            double c = Math.Cos(angle), s = Math.Sin(angle), t = 1 - c;
            return new[]
            {
                t * x * x + c, t * x * y - s * z, t * x * z + s * y, 0,
                t * x * y + s * z, t * y * y + c, t * y * z - s * x, 0,
                t * x * z - s * y, t * y * z + s * x, t * z * z + c, 0,
                0, 0, 0, 1,
            };
        }

        private static (double X, double Y, double Z) Apply(double[] m, double x, double y, double z) =>
            (m[0] * x + m[1] * y + m[2] * z + m[3], m[4] * x + m[5] * y + m[6] * z + m[7], m[8] * x + m[9] * y + m[10] * z + m[11]);
    }
}
