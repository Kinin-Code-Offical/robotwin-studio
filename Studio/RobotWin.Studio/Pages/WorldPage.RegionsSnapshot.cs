using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    public partial class WorldPage
    {
        /// <summary>
        /// [mesh-bolge] The snapshot's lidded box: one mesh (the box 20 × 20 mm, the lid 20 mm open beside it, 40 mm wide),
        /// the band between them a flexible region of polypropylene 0.2 mm thick, made in a part document and sent as a
        /// model; the box held, 2 kg in all, so the lid hangs on its band.
        /// </summary>
        private static WorldDocument RegionsSnapshotWorld()
        {
            const double wd = 40;
            var profile = new (double X, double Z)[] { (0, 0), (20, 0), (20, 19.6), (21.5, 19.6), (21.5, 18), (41.5, 18), (41.5, 20), (21.5, 20), (20, 20), (0, 20) };
            var m = new PolyMesh();
            int n = profile.Length;
            var near = new int[n];
            var far = new int[n];
            for (int i = 0; i < n; i++)
            {
                near[i] = m.AddVertex(new Vec3(profile[i].X, 0, profile[i].Z));
                far[i] = m.AddVertex(new Vec3(profile[i].X, wd, profile[i].Z));
            }

            var band = new List<int>();
            int[][] ends = { new[] { 0, 1, 2, 8, 9 }, new[] { 2, 3, 7, 8 }, new[] { 4, 5, 6, 7, 3 } };
            for (int k = 0; k < ends.Length; k++)
            {
                int a = m.AddFace(ends[k].Select(i => near[i]).ToArray());
                int b = m.AddFace(ends[k].Reverse().Select(i => far[i]).ToArray());
                if (k == 1) band.AddRange(new[] { a, b });
            }

            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int f = m.AddFace(near[i], far[i], far[j], near[j]);
                if (i == 2 || i == 7) band.Add(f);
            }

            var doc = new ModelDocument();
            var o = doc.Add(new ModelObject { Id = "M1", Name = "Kapaklı kutu", Material = "PP" });
            o.SetMesh(m);
            o.Regions = new List<MeshRegion> { new MeshRegion { Name = "Menteşe", Faces = band, Material = "PP", Thickness = 0.0002 } };
            var model = ModelOps.ToMeshModel(doc, doc.Objects, "Kapaklı kutu", out var regions);
            var w = new WorldDocument { Title = "Canlı menteşe" };
            var part = w.AddModel(model, "Kapaklı kutu", new WorldPose(), "PP");
            part.Regions = regions;
            part.MassKg = 2;
            part.IsStatic = true;
            part.Color = "#5B8DEF";
            return w;
        }
    }
}
