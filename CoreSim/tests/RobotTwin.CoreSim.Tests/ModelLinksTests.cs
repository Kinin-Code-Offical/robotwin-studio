using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[l4-l5] A modelled part in a world follows its model: its shape changes, where it stands and is mounted does not.</summary>
    public class ModelLinksTests
    {
        private static (ModelDocument Doc, ModelObject Plate, ModelObject Post) Model()
        {
            var doc = new ModelDocument { Title = "Şasi", Uid = Guid.NewGuid().ToString("N") };
            var plate = new ModelObject { Name = "Plaka", Material = "PLA" };
            plate.SetMesh(PrimitiveBuilder.Box(100, 60, 4));
            var post = new ModelObject { Name = "Direk", Material = "ALÜMİNYUM" };
            post.SetMesh(PrimitiveBuilder.Box(10, 10, 40));
            doc.Add(plate);
            doc.Add(post);
            return (doc, plate, post);
        }

        [Fact]
        public void APartFollowsItsModelWhereItStands()
        {
            var (doc, plate, post) = Model();
            string path = Path.Combine(Path.GetTempPath(), "rw-link-" + Guid.NewGuid().ToString("N") + ModelDocument.Extension);
            try
            {
                doc.Save(path);
                var world = new WorldDocument();
                foreach (var root in new[] { plate, post })
                {
                    var part = ModelLinks.PartOf(doc, root)!;
                    var wo = world.AddModel(part.Mesh, root.Name, new WorldPose { X = 0.2, Y = 0.1 }, part.Material);
                    wo.ModelSource = ModelLinks.KeyOf(doc, root);
                    ModelLinks.Apply(wo, part, root.Name, path);
                }

                var plateBody = world.Objects.Single(o => o.Name == "Plaka");
                Assert.InRange(plateBody.MassKg ?? 0, 0.008, 0.031);   // 100 × 60 × 4 mm of PLA: 29.8 g solid, less with its infill
                Assert.Empty(ModelLinks.Stale(world));

                // the plate made twice as long towards +x, saved later: the world's plate is stale, then follows
                plate.SetMesh(PrimitiveBuilder.Box(200, 60, 4).Transformed(Affine.Translate(new Vec3(50, 0, 0))));
                doc.Save(path);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
                Assert.Equal(2, ModelLinks.Stale(world).Count);
                double x0 = plateBody.Pose.X;
                Assert.Equal(2, ModelLinks.RefreshStale(world));
                Assert.Empty(ModelLinks.Stale(world));
                var b = MeshModel.FromEmbedded(plateBody.Mesh!).Bounds;
                Assert.InRange(b.Max.X - b.Min.X, 0.199, 0.201);
                // its own origin stays put: the box grew 100 mm towards +x, so the body's frame moved 50 mm that way
                Assert.InRange(plateBody.Pose.X - x0, 0.049, 0.051);

                // a part gone from the model is named and left as it is
                doc.Objects.Remove(post);
                var gone = new System.Collections.Generic.List<string>();
                Assert.Equal(1, ModelLinks.Refresh(world, doc, path, gone));
                Assert.Equal(new[] { "Direk" }, gone);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
