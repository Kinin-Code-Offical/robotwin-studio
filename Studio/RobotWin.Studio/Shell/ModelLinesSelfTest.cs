using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// --selftest: the lines of the Part page. [bos-cizgi] A set without a line takes no room (its corners were the largest numbers there are, and the
    /// whole picture lay in shadow); [duz-kenar] the triangles of a flat face with a hole are told from cuts put in by hand; [yumusak] a new ball is drawn round.
    /// </summary>
    internal static class ModelLinesSelfTest
    {
        public static string Check()
        {
            var wrong = new List<string>();
            var none = Render.LineSet.From(Array.Empty<(System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3)>());
            var dots = Render.LineSet.Dots(Array.Empty<(System.Numerics.Vector3, float)>());
            if (!none.Draw(Colors.Black, 1, Render.LineSet.Which.All).Bounds.IsEmpty || !dots.Draw(Colors.Black, 1, Render.LineSet.Which.All).Bounds.IsEmpty)
                wrong.Add("a set without a line takes room");

            var doc = new ModelDocument();
            var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            ModelOps.ConvertToMesh(plate);
            var cut = plate.LocalMesh().Clone();
            int faces = cut.Faces.Count;
            var top = cut.Faces[Enumerable.Range(0, faces).First(f => cut.FaceNormal(f).Z > 0.9)];
            MeshCut.LoopCut(cut, top[0], top[1], 3);
            int byHand = Modeling.ModelViewport.CountFlatInside(cut);
            if (cut.Faces.Count <= faces || byHand != 0) wrong.Add($"{byHand} of the cuts by hand are taken for triangles");

            var drill = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
            drill.Primitive!.Set("d", 6);
            drill.Primitive.Set("h", 200);
            ModelOps.Boolean(doc, plate, new[] { drill }.ToList(), BooleanOp.Difference);
            var drilled = plate.LocalMesh();
            int inside = Modeling.ModelViewport.CountFlatInside(drilled);
            if (inside < 20 || inside >= drilled.Faces.Count * 3) wrong.Add($"{inside} edges inside the drilled faces");

            if (!ModelOps.AddPrimitive(doc, PrimitiveKind.Sphere).SmoothShading) wrong.Add("a new ball is not drawn round");
            return string.Join("; ", wrong);
        }
    }
}
