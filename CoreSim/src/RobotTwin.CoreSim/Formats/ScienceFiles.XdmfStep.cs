using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Formats
{
    public static partial class ScienceFiles
    {
        /// <summary>
        /// [buyuk-veri] An XDMF 3 file with its data inline (one file, no HDF5 beside it): one uniform grid of tetrahedra (VTK
        /// cell type 10) or of points (any other), its node coordinates, and fields at the nodes (one value, or three for a
        /// vector); the metadata as Information entries.
        /// </summary>
        public static string Xdmf(IReadOnlyList<Vec3> points, IReadOnlyList<(int Type, int[] Nodes)> cells, IReadOnlyList<(string Name, int Components, double[] Values)> pointData,
            IReadOnlyDictionary<string, string> metadata, string gridName = "part")
        {
            var inv = CultureInfo.InvariantCulture;
            string N(double v) => double.IsFinite(v) ? v.ToString("R", inv) : "0";
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Xdmf Version=\"3.0\">\n <Domain>\n");
            sb.Append("  <Grid Name=\"").Append(SecurityElement.Escape(gridName)).Append("\" GridType=\"Uniform\">\n");
            foreach (var kv in metadata) sb.Append("   <Information Name=\"").Append(SecurityElement.Escape(kv.Key)).Append("\" Value=\"").Append(SecurityElement.Escape(kv.Value)).Append("\"/>\n");
            bool tets = cells.Count > 0 && cells.All(c => c.Type == 10 && c.Nodes.Length == 4);
            if (tets)
            {
                sb.Append("   <Topology TopologyType=\"Tetrahedron\" NumberOfElements=\"").Append(cells.Count).Append("\">\n");
                sb.Append("    <DataItem Dimensions=\"").Append(cells.Count).Append(" 4\" NumberType=\"Int\" Format=\"XML\">\n");
                foreach (var (_, nodes) in cells) sb.Append("     ").Append(string.Join(" ", nodes)).Append('\n');
            }
            else
            {
                sb.Append("   <Topology TopologyType=\"Polyvertex\" NumberOfElements=\"").Append(points.Count).Append("\" NodesPerElement=\"1\">\n");
                sb.Append("    <DataItem Dimensions=\"").Append(points.Count).Append("\" NumberType=\"Int\" Format=\"XML\">\n     ");
                sb.Append(string.Join(" ", Enumerable.Range(0, points.Count))).Append('\n');
            }

            sb.Append("    </DataItem>\n   </Topology>\n");
            sb.Append("   <Geometry GeometryType=\"XYZ\">\n    <DataItem Dimensions=\"").Append(points.Count).Append(" 3\" NumberType=\"Float\" Precision=\"8\" Format=\"XML\">\n");
            foreach (var p in points) sb.Append("     ").Append(N(p.X)).Append(' ').Append(N(p.Y)).Append(' ').Append(N(p.Z)).Append('\n');
            sb.Append("    </DataItem>\n   </Geometry>\n");
            foreach (var (name, components, values) in pointData)
            {
                sb.Append("   <Attribute Name=\"").Append(SecurityElement.Escape(name)).Append("\" AttributeType=\"").Append(components == 3 ? "Vector" : "Scalar").Append("\" Center=\"Node\">\n");
                sb.Append("    <DataItem Dimensions=\"").Append(points.Count).Append(components == 3 ? " 3" : "").Append("\" NumberType=\"Float\" Precision=\"8\" Format=\"XML\">\n");
                for (int i = 0; i < points.Count; i++)
                {
                    sb.Append("     ");
                    for (int k = 0; k < components; k++) sb.Append(k > 0 ? " " : "").Append(N(values[components * i + k]));
                    sb.Append('\n');
                }

                sb.Append("    </DataItem>\n   </Attribute>\n");
            }

            sb.Append("  </Grid>\n </Domain>\n</Xdmf>\n");
            return sb.ToString();
        }

        /// <summary>
        /// [buyuk-veri] A STEP file (ISO 10303-21, AP214) of the world's solids at a moment as faceted boundary representations:
        /// each object a product whose shape is a FACETED_BREP of planar triangles (POLY_LOOP bounds on their PLANEs), in
        /// millimetres; CAD tools take it in as solids or shells.
        /// </summary>
        public static string Step(IReadOnlyList<(string Name, List<Vec3> Vertices, List<int> Indices)> meshes, string title)
        {
            var inv = CultureInfo.InvariantCulture;
            var body = new StringBuilder();
            int id = 0;
            int Add(string entity)
            {
                id++;
                body.Append('#').Append(id).Append('=').Append(entity).Append(";\n");
                return id;
            }

            string S(string s) => "'" + string.Concat(s.Select(ch => ch == '\'' ? "''" : ch < 128 && ch >= 32 ? ch.ToString() : "_")) + "'";
            string R(double v) => (v * 1000).ToString("0.0#########E+00", inv);   // metres → millimetres
            string D(double v) => v.ToString("0.0###############", inv);
            string Refs(IEnumerable<int> ids) => "(" + string.Join(",", ids.Select(i => "#" + i)) + ")";

            int app = Add("APPLICATION_CONTEXT('automotive design')");
            Add($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,#{app})");
            int productContext = Add($"PRODUCT_CONTEXT('',#{app},'mechanical')");
            int definitionContext = Add($"PRODUCT_DEFINITION_CONTEXT('part definition',#{app},'design')");
            int length = Add("(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.))");
            int angle = Add("(NAMED_UNIT(*) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.))");
            int solid = Add("(NAMED_UNIT(*) SI_UNIT($,.STERADIAN.) SOLID_ANGLE_UNIT())");
            int uncertainty = Add($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-06),#{length},'distance_accuracy_value','confusion accuracy')");
            int context = Add($"(GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{uncertainty})) GLOBAL_UNIT_ASSIGNED_CONTEXT((#{length},#{angle},#{solid})) REPRESENTATION_CONTEXT('Context #1','3D Context with UNIT and UNCERTAINTY'))");
            int origin = Add("CARTESIAN_POINT('',(0.,0.,0.))");
            int z = Add("DIRECTION('',(0.,0.,1.))");
            int x = Add("DIRECTION('',(1.,0.,0.))");
            int placement = Add($"AXIS2_PLACEMENT_3D('',#{origin},#{z},#{x})");

            foreach (var (name, vertices, indices) in meshes)
            {
                var point = new int[vertices.Count];
                for (int i = 0; i < vertices.Count; i++) point[i] = Add($"CARTESIAN_POINT('',({R(vertices[i].X)},{R(vertices[i].Y)},{R(vertices[i].Z)}))");
                var faces = new List<int>();
                for (int t = 0; t + 2 < indices.Count; t += 3)
                {
                    int ia = indices[t], ib = indices[t + 1], ic = indices[t + 2];
                    Vec3 a = vertices[ia], b = vertices[ib], c = vertices[ic];
                    var n = (b - a).Cross(c - a);
                    if (n.Length < 1e-18) continue;   // a sliver with no plane
                    n = n.Normalized();
                    var e = (b - a).Normalized();
                    int loop = Add($"POLY_LOOP('',(#{point[ia]},#{point[ib]},#{point[ic]}))");
                    int bound = Add($"FACE_OUTER_BOUND('',#{loop},.T.)");
                    int nd = Add($"DIRECTION('',({D(n.X)},{D(n.Y)},{D(n.Z)}))");
                    int ed = Add($"DIRECTION('',({D(e.X)},{D(e.Y)},{D(e.Z)}))");
                    int axis = Add($"AXIS2_PLACEMENT_3D('',#{point[ia]},#{nd},#{ed})");
                    int plane = Add($"PLANE('',#{axis})");
                    faces.Add(Add($"FACE_SURFACE('',(#{bound}),#{plane},.T.)"));
                }

                if (faces.Count == 0) continue;
                int shell = Add($"CLOSED_SHELL('',{Refs(faces)})");
                int brep = Add($"FACETED_BREP({S(name)},#{shell})");
                int shape = Add($"FACETED_BREP_SHAPE_REPRESENTATION({S(name)},(#{placement},#{brep}),#{context})");
                int product = Add($"PRODUCT({S(name)},{S(name)},'',(#{productContext}))");
                int formation = Add($"PRODUCT_DEFINITION_FORMATION('','',#{product})");
                int definition = Add($"PRODUCT_DEFINITION('design','',#{formation},#{definitionContext})");
                int definitionShape = Add($"PRODUCT_DEFINITION_SHAPE('','',#{definition})");
                Add($"SHAPE_DEFINITION_REPRESENTATION(#{definitionShape},#{shape})");
            }

            var sb = new StringBuilder();
            sb.Append("ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('").Append(S(title).Trim('\'')).Append("'),'2;1');\n");
            sb.Append("FILE_NAME('robotwin.step','").Append(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss", inv)).Append("',(''),(''),'RobotWin Studio','RobotWin Studio','');\n");
            sb.Append("FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;\n");
            sb.Append(body).Append("ENDSEC;\nEND-ISO-10303-21;\n");
            return sb.ToString();
        }
    }
}
