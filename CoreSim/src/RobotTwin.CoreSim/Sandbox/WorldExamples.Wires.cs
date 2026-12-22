using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>
        /// [tel-isinma] A thick and a thin cable in one loop: two 12 V lead-acid batteries in series (24 V) drive a 2.2 Ω
        /// load out through AWG 14 and back through AWG 36 (about 8 A cold). The thick lead stays cool; the thin one (0.13 mm
        /// of copper) softens and burns its insulation off, glows red, orange and yellow and melts through, and the 24 V keep
        /// a short arc across the break until the gap burns too wide. The batteries and the load are fixed to the board; the cables are left slack.
        /// </summary>
        public static WorldDocument GlowingWire(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Kızaran tel ve ark" };
            var board = w.AddBody("box", 0.42, 0.24, 0.018, new WorldPose(), "wood");
            board.Name = "Tahta";
            board.IsStatic = true;
            var b1 = w.AddComponent(lib, "bat-12v-sla", new WorldPose { X = -0.13, Y = 0.05, Z = 0.018 });
            b1.Name = "Akü 1";
            b1.IsStatic = true;   // strapped and screwed to the board, as on a test bench
            var b2 = w.AddComponent(lib, "bat-12v-sla", new WorldPose { X = -0.13, Y = -0.05, Z = 0.018 });
            b2.Name = "Akü 2";
            b2.IsStatic = true;
            var load = w.AddComponent(lib, "res-10R-2W", new WorldPose { X = 0.13, Z = OnPins(0.018) });   // standing on its leads
            load.Name = "Yük";
            load.IsStatic = true;
            load.Parameters["resistance"] = "2.2";
            load.Parameters["power"] = "1000";   // the load survives: the thin lead is the weak link
            var link = w.Connect(new CableEnd { ObjectId = b1.Id, Pin = "-" }, new CableEnd { ObjectId = b2.Id, Pin = "+" }, awg: 14, color: "#1E1E1E");
            var thick = w.Connect(new CableEnd { ObjectId = b1.Id, Pin = "+" }, new CableEnd { ObjectId = load.Id, Pin = "A" }, awg: 14, color: "#C62828");
            var thin = w.Connect(new CableEnd { ObjectId = load.Id, Pin = "B" }, new CableEnd { ObjectId = b2.Id, Pin = "-" }, awg: 36, color: "#2F5DA8");
            link.Length = 0.24;
            thick.Length = 0.46;
            thin.Length = 0.40;
            return w;
        }
    }
}
