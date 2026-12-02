using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[e-cad-olcum] A face's area and outline as a CAD measure reads them; mass properties in an object's own axes.</summary>
    public class CadMeasureTests
    {
        private static (ModelDocument Doc, ModelObject Box) Box(double x, double y, double z, Vec3 turn, bool subdivide)
        {
            var doc = new ModelDocument();
            var box = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            box.Primitive!.Set("x", x);
            box.Primitive.Set("y", y);
            box.Primitive.Set("z", z);
            box.Transform.Rotation = turn;
            ModelOps.ConvertToMesh(box);
            if (subdivide)
            {
                var m = box.LocalMesh().Clone();
                MeshEdit.Subdivide(m);
                MeshEdit.Subdivide(m);
                box.SetMesh(m);
            }

            return (doc, box);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlatFaceReadsItsAreaAndOutlineHoweverItIsCut(bool subdivided)
        {
            var (doc, box) = Box(10, 20, 30, Vec3.Zero, subdivided);
            var mesh = box.LocalMesh();
            var w = doc.WorldMatrix(box);
            var verts = mesh.Vertices.Select(w.Apply).ToList();
            int top = Enumerable.Range(0, mesh.Faces.Count).First(f => PolyMesh.NewellNormal(mesh.Faces[f], verts).Normalized().Z > 0.99);
            var (faces, area, perimeter) = ModelMeasure.PlanarFace(mesh, verts, top);
            Assert.Equal(10 * 20, area, 6);
            Assert.Equal(2 * (10 + 20), perimeter, 6);
            Assert.Equal(subdivided ? 16 : 1, faces.Length);   // two subdivisions: 4 x 4 quads on the top
        }

        [Fact]
        public void MassPropertiesInTheObjectsOwnAxesAreTheUnturnedOnes()
        {
            var (doc0, straight) = Box(10, 20, 30, Vec3.Zero, false);
            var (doc1, turned) = Box(10, 20, 30, new Vec3(0, 0, 90), false);
            var a = ModelMeasure.Of(doc0, straight);
            var b = ModelMeasure.Of(doc1, turned).InFrame(doc1.WorldMatrix(turned));
            // in the world the turned box's xx and yy moments swap; in its own axes they are the straight one's again
            Assert.Equal(a.InertiaGmm2.M00, b.InertiaGmm2.M00, 3);
            Assert.Equal(a.InertiaGmm2.M11, b.InertiaGmm2.M11, 3);
            Assert.Equal(a.InertiaGmm2.M22, b.InertiaGmm2.M22, 3);
            Assert.True(Math.Abs(b.InertiaGmm2.M01) < 1e-6 * a.InertiaGmm2.M00);
            Assert.Equal(0, (b.CenterOfMass - (a.CenterOfMass - doc0.WorldMatrix(straight).Translation)).Length, 6);
            Assert.Equal(a.MassG, b.MassG, 9);
            Assert.Contains("nesnenin eksenleri", b.Report("kutu", null, "nesnenin eksenleri"));
            Assert.DoesNotContain("-0 ", b.Report("kutu", null, "nesnenin eksenleri").Replace(")", " ").Replace(",", " ") + " ");   // a turned tensor's hair-small terms read 0
        }
    }
}
