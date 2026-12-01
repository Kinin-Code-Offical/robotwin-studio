using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>
        /// [d20-1] An A4 sheet of 80 g/m² office paper (210 × 297 × 0.1 mm, 5.0 g) let go 1.5 m above the floor, tipped 8°
        /// about its short side and 4° about its long one: the air it falls through rocks it (up to 18°) and slows it, and it
        /// is down in 1.7 s, 0.3 s after a sheet falling flat at its terminal speed would be (Mechanics/PlateAero.cs). It bends
        /// as paper does (6 × 4 cells, 0.1 mm thick: Mechanics/PlateSheet.cs), so an edge meeting the floor gives way.
        /// </summary>
        public static WorldDocument PaperDrop(PartLibrary lib)
        {
            _ = lib;
            var w = new WorldDocument { Title = "A4 kâğıt düşürme" };
            w.Environment.AmbientC = 20;
            var sheet = w.AddBody("box", 0.297, 0.210, 0.0001, new WorldPose { Z = 1.5, Pitch = 8, Roll = 4 }, "KAĞIT");
            sheet.Name = "A4 kâğıt (80 g/m²)";
            sheet.MassKg = 0.080 * 0.297 * 0.210;
            sheet.Parameters[WorldPhysics.FlexKey] = "true";
            sheet.Color = "#F4F4F0";
            return w;
        }
    }
}
