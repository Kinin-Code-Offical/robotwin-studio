using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>A material of the modeller (names match the world's material names).</summary>
    public sealed class ModelMaterial
    {
        public ModelMaterial(string name, double density, string color, bool printed)
        {
            Name = name;
            Density = density;
            Color = color;
            Printed = printed;
        }

        public string Name { get; }

        /// <summary>Solid density (kg/m³).</summary>
        public double Density { get; }

        /// <summary>Typical colour "#RRGGBB".</summary>
        public string Color { get; }

        /// <summary>FDM printed: infill reduces the effective density.</summary>
        public bool Printed { get; }

        /// <summary>Effective density for an infill fraction (kg/m³).</summary>
        public double EffectiveDensity(double infill) => Printed ? MaterialDensity.Printed(Density, infill) : Density;

        public override string ToString() => Name;
    }

    public static class ModelMaterials
    {
        /// <summary>
        /// The part page's materials: the printed and sheet ones first, then every other material the physics knows
        /// (the world's list: wood, glass, copper …), each with the physics' density. A part's material and a world
        /// object's are one list (the servo arm's base was wood in its world and could not be on the part page).
        /// </summary>
        public static IReadOnlyList<ModelMaterial> All { get; } = Own().Concat(FromPhysics()).ToList();

        private static IEnumerable<ModelMaterial> FromPhysics()
        {
            var own = new HashSet<string>(Own().Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var name in Analysis.Fem.StructuralMaterial.Names)
            {
                if (own.Contains(name)) continue;
                yield return new ModelMaterial(name, Analysis.Fem.StructuralMaterial.For(name).Density, ColorOf(name), false);
            }
        }

        /// <summary>A material's look on the part page (its own colour, as the world draws it).</summary>
        private static string ColorOf(string name) => name.ToUpperInvariant() switch
        {
            "AHŞAP" => "#C8A06E",
            "BALSA" => "#E3CFA0",
            "KURŞUN" => "#5E6066",
            "PET" => "#CFE3EA",
            "KARTON" => "#B08A5A",
            "CAM" => "#CFE8EE",
            "BAKIR" => "#B87333",
            "POM" => "#EEEDE6",
            "İNVAR" => "#9A9EA6",
            "PİRİNÇ" => "#C9A548",
            "PP" => "#EDEDE6",
            "ÇİNKO" => "#A8ADB4",
            "BETON" => "#9A9890",
            "SERAMİK" => "#C9C4B8",
            "KÖPÜK" => "#F1F1EC",
            "PTFE" => "#F4F4F0",
            _ => "#B9BFC9"
        };

        private static ModelMaterial[] Own() => new[]
        {
            new ModelMaterial("PLA", MaterialDensity.Pla, "#E87A2C", true),
            new ModelMaterial("PETG", MaterialDensity.Petg, "#2E7DB8", true),
            new ModelMaterial("ABS", MaterialDensity.Abs, "#3A3A40", true),
            new ModelMaterial("NAYLON", MaterialDensity.Nylon, "#E8E4D8", true),
            new ModelMaterial("AKRİLİK", MaterialDensity.Acrylic, "#9EC9E0", false),
            new ModelMaterial("KONTRPLAK", MaterialDensity.Plywood, "#C8A06E", false),
            new ModelMaterial("MDF", MaterialDensity.Mdf, "#B89468", false),
            new ModelMaterial("FR4", MaterialDensity.Fr4, "#1E5631", false),
            new ModelMaterial("ALÜMİNYUM", MaterialDensity.Aluminium, "#B8BCC4", false),
            new ModelMaterial("ÇELİK", MaterialDensity.Steel, "#8A8E96", false),
            new ModelMaterial("KARBON", MaterialDensity.CarbonFibre, "#2A2A2E", false),
            new ModelMaterial("KAUÇUK", 1100, "#242427", false)
        };

        public static ModelMaterial Get(string? name) => Find(name) ?? All[0];

        /// <summary>By any of its spellings, a project's own by its base's; null for one that is only a surface (ice, grass).</summary>
        public static ModelMaterial? Known(string? name) => Find(Analysis.Fem.StructuralMaterial.KeyOf(name));

        /// <summary>The material of that name; null when the list has none.</summary>
        public static ModelMaterial? Find(string? name) => All.FirstOrDefault(m => string.Equals(Plain(m.Name), Plain(name), StringComparison.OrdinalIgnoreCase));

        /// <summary>"Çelik" is ÇELİK: i and İ, ı and I are one letter's cases only in Turkish, so they are made one for every host.</summary>
        private static string? Plain(string? name) => name?.Replace('İ', 'i').Replace('ı', 'i');
    }

    /// <summary>Measurements of a solid (millimetre units, grams).</summary>
    public sealed class ModelStats
    {
        public Aabb Bounds { get; set; } = Aabb.Empty;
        public Vec3 Size => Bounds.Size;
        public double VolumeMm3 { get; set; }
        public double AreaMm2 { get; set; }
        public double MassG { get; set; }
        public Vec3 CenterOfMass { get; set; }
        public bool Closed { get; set; }
        public int Vertices { get; set; }
        public int Faces { get; set; }
        public int Triangles { get; set; }
        public double DensityKgM3 { get; set; }

        /// <summary>[mass-props] Inertia tensor about the centre of mass along the world axes (g·mm²), as SolidWorks' Mass Properties gives it.</summary>
        public Mat3 InertiaGmm2 { get; set; } = Mat3.Zero;

        /// <summary>[mass-props] Principal moments of inertia about the centre of mass (g·mm²), smallest first as the solver orders them.</summary>
        public Vec3 PrincipalMomentsGmm2 { get; set; }

        /// <summary>[mass-props] The principal axes (unit vectors in world coordinates), one per principal moment.</summary>
        public Vec3[] PrincipalAxes { get; set; } = { new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1) };

        /// <summary>The same in SI units (kg, m), kept to add selections together.</summary>
        public MassProperties? Properties { get; set; }

        /// <summary>
        /// [mass-props] The report as SolidWorks' Mass Properties dialog writes it (copied to the clipboard): mass, volume,
        /// area, centre of mass, principal axes and moments, the tensor about the centre of mass.
        /// </summary>
        public string Report(string title, Func<string, string>? translate = null) => Report(title, translate, null);

        /// <summary>The report, its centre of mass and tensor said to be along <paramref name="axes"/> (null: the world's).</summary>
        public string Report(string title, Func<string, string>? translate, string? axes)
        {
            var t = translate ?? (x => x);
            var c = System.Globalization.CultureInfo.InvariantCulture;
            string F(double v, string f = "0.###")
            {
                string text = v.ToString(f, c);
                return text.Length > 1 && text.TrimStart('-').Trim('0', '.').Length == 0 ? text.TrimStart('-') : text;   // no "-0" for a hair below zero
            }
            string V(Vec3 v, string f = "0.###") => F(v.X, f) + ", " + F(v.Y, f) + ", " + F(v.Z, f);
            var b = new System.Text.StringBuilder();
            b.AppendLine(t("Kütle özellikleri") + ": " + title);
            b.AppendLine(t("Kütle") + " = " + F(MassG) + " g");
            b.AppendLine(t("Hacim") + " = " + F(VolumeMm3) + " mm³");
            b.AppendLine(t("Yüzey alanı") + " = " + F(AreaMm2) + " mm²");
            b.AppendLine(axes == null ? t("Ağırlık merkezi") + " (mm): " + V(CenterOfMass) : t("Ağırlık merkezi (mm, " + t(axes) + ")") + ": " + V(CenterOfMass));
            b.AppendLine(t("Asal eksenler ve asal atalet momentleri (g·mm², ağırlık merkezinde)") + ":");
            for (int i = 0; i < 3; i++)
            {
                double m = i == 0 ? PrincipalMomentsGmm2.X : i == 1 ? PrincipalMomentsGmm2.Y : PrincipalMomentsGmm2.Z;
                b.AppendLine($"    I{i + 1} = ({V(PrincipalAxes[i], "0.####")})    P{i + 1} = {F(m, "0.##")}");
            }

            b.AppendLine((axes == null ? t("Atalet momentleri (g·mm², ağırlık merkezinde, dünya eksenleri)") : t("Atalet momentleri (g·mm², ağırlık merkezinde, " + t(axes) + ")")) + ":");
            var I = InertiaGmm2;
            b.AppendLine($"    Lxx = {F(I.M00, "0.##")}    Lxy = {F(I.M01, "0.##")}    Lxz = {F(I.M02, "0.##")}");
            b.AppendLine($"    Lyx = {F(I.M10, "0.##")}    Lyy = {F(I.M11, "0.##")}    Lyz = {F(I.M12, "0.##")}");
            b.AppendLine($"    Lzx = {F(I.M20, "0.##")}    Lzy = {F(I.M21, "0.##")}    Lzz = {F(I.M22, "0.##")}");
            if (!Closed) b.AppendLine(t("Not: ağ kapalı değil; değerler tahmindir."));
            return b.ToString();
        }

        /// <summary>
        /// [e-cad-olcum] The same properties in another frame's axes (an object's own, as SolidWorks' "report relative to"):
        /// the centre of mass measured from the frame's origin along its axes, the tensor and principal axes turned into
        /// them. Only the frame's turn counts (its scale is taken out of its axes); mass, volume and area stay.
        /// </summary>
        public ModelStats InFrame(Affine frame)
        {
            var x = new Vec3(frame.M00, frame.M10, frame.M20).Normalized();
            var y = new Vec3(frame.M01, frame.M11, frame.M21);
            y = (y - x * y.Dot(x)).Normalized();
            var z = x.Cross(y);
            var r = new Mat3(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);   // the frame's axes as columns
            var rt = r.Transpose();
            var copy = (ModelStats)MemberwiseClone();
            copy.CenterOfMass = rt * (CenterOfMass - frame.Translation);
            copy.InertiaGmm2 = rt * InertiaGmm2 * r;
            copy.PrincipalAxes = PrincipalAxes.Select(a => rt * a).ToArray();
            return copy;
        }

        /// <summary>Fills the inertia fields from SI mass properties (the mesh already in world coordinates).</summary>
        internal void SetInertia(MassProperties mp)
        {
            const double ToGmm2 = 1e9;   // kg·m² → g·mm²
            Properties = mp;
            InertiaGmm2 = mp.Inertia * ToGmm2;
            PrincipalMomentsGmm2 = mp.PrincipalMoments * ToGmm2;
            var axes = Mat3.FromQuat(mp.PrincipalAxes);
            PrincipalAxes = new[] { axes.Column(0), axes.Column(1), axes.Column(2) };
        }

        public override string ToString() =>
            $"{Size.X:0.##}×{Size.Y:0.##}×{Size.Z:0.##} mm, {VolumeMm3 / 1000:0.###} cm³, {MassG:0.##} g{(Closed ? string.Empty : " (açık ağ)")}";
    }

    public static class ModelMeasure
    {
        /// <summary>Measures a mesh in millimetres with a material (density from material and infill).</summary>
        public static ModelStats Of(PolyMesh mesh, string material = "PLA", double infill = 1.0)
        {
            var mat = ModelMaterials.Get(material);
            double density = mat.EffectiveDensity(infill);
            var stats = new ModelStats
            {
                Bounds = mesh.Bounds,
                Vertices = mesh.Vertices.Count,
                Faces = mesh.Faces.Count,
                AreaMm2 = mesh.SurfaceArea(),
                DensityKgM3 = density
            };
            if (mesh.Faces.Count == 0) return stats;
            var tri = mesh.Triangulate();
            stats.Triangles = tri.TriangleCount;
            stats.Closed = tri.AnalyzeTopology().IsClosed;
            var metres = tri.Clone();
            metres.Scale(0.001);
            var mp = MassProperties.FromMesh(metres, density);
            stats.VolumeMm3 = Math.Abs(mp.Volume) * 1e9;
            stats.MassG = Math.Abs(mp.Mass) * 1000;
            stats.CenterOfMass = mp.CenterOfMass * 1000;
            stats.SetInertia(mp);   // [mass-props]
            return stats;
        }

        /// <summary>Measures an object in document coordinates.</summary>
        public static ModelStats Of(ModelDocument doc, ModelObject o) => Of(doc.WorldMesh(o), o.Material, o.Infill);

        /// <summary>Total over several objects (each with its own material).</summary>
        public static ModelStats Total(ModelDocument doc, IEnumerable<ModelObject> objects)
        {
            var total = new ModelStats { Closed = true };
            var b = Aabb.Empty;
            double massG = 0;
            var com = Vec3.Zero;
            var parts = new List<MassPart>();
            foreach (var o in objects)
            {
                var s = Of(doc, o);
                if (s.Properties != null) parts.Add(new MassPart(s.Properties, Vec3.Zero));   // [mass-props] already in world coordinates
                b = b.Union(s.Bounds);
                total.VolumeMm3 += s.VolumeMm3;
                total.AreaMm2 += s.AreaMm2;
                massG += s.MassG;
                com += s.CenterOfMass * s.MassG;
                total.Closed &= s.Closed;
                total.Vertices += s.Vertices;
                total.Faces += s.Faces;
                total.Triangles += s.Triangles;
            }

            total.Bounds = b;
            total.MassG = massG;
            total.CenterOfMass = massG > 0 ? com / massG : b.Center;
            if (parts.Count > 0) total.SetInertia(MassProperties.Combine(parts));   // [mass-props] parallel axis theorem
            total.DensityKgM3 = total.VolumeMm3 > 0 ? massG / 1000 / (total.VolumeMm3 * 1e-9) : 0;
            return total;
        }

        /// <summary>Distance between two points (mm) and its axis components.</summary>
        public static (double Distance, Vec3 Delta) Distance(Vec3 a, Vec3 b) => ((b - a).Length, b - a);

        /// <summary>
        /// [e-cad-olcum] The flat face a picked polygon belongs to, as a CAD measure reads it: the polygons joined to it edge
        /// to edge that lie in its plane (within <paramref name="angleDeg"/> and a hair of its plane), their area and the
        /// length of the region's outline (holes included). <paramref name="verts"/> are the mesh's vertices where they are
        /// (world, mm).
        /// </summary>
        public static (int[] Faces, double Area, double Perimeter) PlanarFace(PolyMesh mesh, IReadOnlyList<Vec3> verts, int face, double angleDeg = 0.5)
        {
            if (face < 0 || face >= mesh.Faces.Count) return (Array.Empty<int>(), 0, 0);
            var edges = mesh.EdgeFaces();
            var n0 = PolyMesh.NewellNormal(mesh.Faces[face], verts).Normalized();
            var p0 = verts[mesh.Faces[face][0]];
            double cos = Math.Cos(angleDeg * Math.PI / 180);
            double size = 0;
            foreach (int v in mesh.Faces[face]) size = Math.Max(size, (verts[v] - p0).Length);
            double tol = Math.Max(1e-6, size * 1e-4);
            bool InPlane(int f)
            {
                var n = PolyMesh.NewellNormal(mesh.Faces[f], verts);
                if (n.Length < 1e-12 || n.Normalized().Dot(n0) < cos) return false;
                foreach (int v in mesh.Faces[f])
                    if (Math.Abs((verts[v] - p0).Dot(n0)) > tol) return false;
                return true;
            }

            var region = new HashSet<int> { face };
            var todo = new Stack<int>();
            todo.Push(face);
            while (todo.Count > 0)
            {
                var f = mesh.Faces[todo.Pop()];
                for (int i = 0; i < f.Length; i++)
                {
                    if (!edges.TryGetValue(PolyMesh.EdgeKey(f[i], f[(i + 1) % f.Length]), out var near)) continue;
                    foreach (int g in near)
                        if (!region.Contains(g) && InPlane(g))
                        {
                            region.Add(g);
                            todo.Push(g);
                        }
                }
            }

            double area = 0, perimeter = 0;
            foreach (int f in region) area += PolyMesh.NewellNormal(mesh.Faces[f], verts).Length / 2;
            foreach (int f in region)
            {
                var loop = mesh.Faces[f];
                for (int i = 0; i < loop.Length; i++)
                {
                    int a = loop[i], b = loop[(i + 1) % loop.Length];
                    bool inner = edges.TryGetValue(PolyMesh.EdgeKey(a, b), out var near) && near.Count(region.Contains) > 1;
                    if (!inner) perimeter += (verts[b] - verts[a]).Length;
                }
            }

            return (region.OrderBy(f => f).ToArray(), area, perimeter);
        }
    }
}
