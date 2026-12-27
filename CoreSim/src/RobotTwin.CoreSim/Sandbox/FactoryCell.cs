using System;
using System.Globalization;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [arm] "Fabrika hücresi": a fenced robot work cell. A belt conveyor with a box feeder brings
    /// cartons to an end stop; its photo-eye is wired to the robot's DI1. A 6-axis arm on a
    /// pedestal picks each carton with a vacuum cup and stacks them 3 × 2 × 2 on a pallet; when
    /// the pallet is full it is exchanged and the cycle continues. A light curtain guards the
    /// pallet opening and is wired to the robot's SAFE input.
    /// </summary>
    public static class FactoryCell
    {
        public const double PedestalHeight = 0.40;
        public const double ConveyorHeight = 0.60;
        public const double PalletX = 0.0, PalletY = -0.56;
        public static readonly (double X, double Y, double Z) Box = (0.16, 0.12, 0.10);

        public static WorldDocument Build()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument
            {
                Title = "Fabrika hücresi",
                Description = "Konveyör kutuları getirir, 6 eksenli kol vakumla alıp palete 3×2×2 dizer; ışık perdesi ve çit ile korunan hücre.",
                Environment = new WorldSpec { Name = "Fabrika", Width = 5, Depth = 4, Walls = false, Friction = 0.7, FloorMaterial = "concrete" }
            };

            // The arm first: the page selects it and shows its teach pendant.
            var arm = w.AddComponent(lib, "arm-rw6-850", new WorldPose { Z = PedestalHeight });
            arm.Name = "Robot";
            arm.IsStatic = true;
            arm.Parameters["autostart"] = "true";
            arm.Parameters["q0"] = "0, -10, 25, 0, 75, 0";
            var ped = w.AddComponent(lib, "robot-pedestal-400", new WorldPose());
            ped.Name = "Kaide";
            ped.IsStatic = true;

            var cup = w.AddComponent(lib, "vacuum-cup-50", new WorldPose());
            cup.Name = "Vantuz";
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = cup.Id, ObjectB = arm.Id, PortB = "flange" });
            CellGeometry.SeatTools(w, arm);

            // Conveyor runs toward −X and ends 0.45 m in front of the robot.
            var cv = w.AddComponent(lib, "conveyor-feed", new WorldPose { X = 1.25, Yaw = 180 });
            cv.Name = "Konveyör";
            cv.IsStatic = true;
            cv.Parameters["speed"] = "0.30";
            cv.Parameters["feed_period"] = "5";
            cv.Parameters["height"] = ConveyorHeight.ToString(CultureInfo.InvariantCulture);

            var pallet = w.AddComponent(lib, "pallet-800x600", new WorldPose { X = PalletX, Y = PalletY });
            pallet.Name = "Euro palet";   // not "Palet": that is the editor's palette, and one text has one translation
            pallet.IsStatic = true;

            var curtain = w.AddComponent(lib, "light-curtain-900", new WorldPose { X = 0, Y = -1.0, Yaw = 90 });
            curtain.Name = "Işık perdesi";
            curtain.IsStatic = true;

            // Fence: back, left and right (the right side leaves room for the conveyor).
            void Fence(string name, double x, double y, double width, double yaw)
            {
                var f = w.AddComponent(lib, "fence-1000", new WorldPose { X = x, Y = y, Yaw = yaw });
                f.Name = name;
                f.IsStatic = true;
                f.Parameters["width"] = width.ToString("0.###", CultureInfo.InvariantCulture);
            }

            Fence("Çit arka 1", -0.475, 0.85, 0.95, 0);
            Fence("Çit arka 2", 0.475, 0.85, 0.95, 0);
            Fence("Çit sol 1", -0.95, 0.375, 0.95, 90);
            Fence("Çit sol 2", -0.95, -0.55, 0.9, 90);
            Fence("Çit sağ 1", 0.95, 0.55, 0.6, 90);
            Fence("Çit sağ 2", 0.95, -0.6, 0.8, 90);

            // I/O wiring: photo-eye → DI1, light curtain OSSD → SAFE, common 0 V.
            var wire = "#F2A33B";
            w.Connect(new CableEnd { ObjectId = cv.Id, Pin = "SENSOR" }, new CableEnd { ObjectId = arm.Id, Pin = "DI1" }, 24, wire);
            w.Connect(new CableEnd { ObjectId = cv.Id, Pin = "GND" }, new CableEnd { ObjectId = arm.Id, Pin = "GND" }, 24, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = curtain.Id, Pin = "OSSD" }, new CableEnd { ObjectId = arm.Id, Pin = "SAFE" }, 24, "#E5C04B");
            w.Connect(new CableEnd { ObjectId = curtain.Id, Pin = "GND" }, new CableEnd { ObjectId = arm.Id, Pin = "GND" }, 24, "#1F1F23");

            // Program (points in the robot base frame: mm and degrees; tool Z pointing down = rx 180).
            double pickX = 1.25 - (1.6 / 2 - 0.02 - Box.X / 2);     // box centre at the end stop
            double pickZ = ConveyorHeight + Box.Z - 0.006 - PedestalHeight;
            double placeX = PalletX - 0.18, placeY = PalletY - 0.07;
            double placeZ = 0.144 + Box.Z - 0.003 - PedestalHeight;
            arm.Parameters["points"] = string.Join("\n",
                "BEKLEME = J(0, -10, 25, 0, 75, 0)",
                Fmt("ALMA", pickX, 0, pickZ),
                Fmt("BIRAKMA", placeX, placeY, placeZ));
            arm.Parameters["program"] = string.Join("\n",
                "; Fabrika hücresi: konveyörden vakumla al, palete 3 x 2 x 2 diz",
                "PALET 3 2 2 180 140 100",
                "MOVEJ BEKLEME HIZ=60",
                "GIRISBEKLE 1 1          ; konveyör sonu fotoseli",
                "MOVEL ALMA OFS=0,0,120 HIZ=1200",
                "MOVEL ALMA HIZ=250",
                "KAVRA",
                "TUTUSBEKLE 1.0",
                "MOVEL ALMA OFS=0,0,250 HIZ=900          ; tamponun üstü 80 mm: kutu dönerken ona sürtmesin",
                "MOVEJ BIRAKMA PAL OFS=0,0,300 HIZ=90",
                "MOVEL BIRAKMA PAL OFS=0,0,40 HIZ=900",
                "MOVEL BIRAKMA PAL HIZ=150",
                "BIRAK",
                "BEKLE 0.25",
                "MOVEL BIRAKMA PAL OFS=0,0,150 HIZ=900",
                "PALETSONRAKI");
            return w;
        }

        /// <summary>
        /// "SCARA al-bırak": a SCARA on a riser beside a work table moves four aluminium blocks with a
        /// parallel gripper from one row to the other and back, forever (friction grasp, 150 mm Z stroke).
        /// </summary>
        public static WorldDocument Scara()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument
            {
                Title = "SCARA al-bırak",
                Description = "SCARA paralel tutucuyla dört alüminyum bloğu bir sıradan diğerine taşır ve geri getirir.",
                Environment = new WorldSpec { Name = "Atölye", Width = 3, Depth = 2.5, Walls = false }
            };
            const double tableTop = 0.75, riser = 0.10;
            var robot = w.AddComponent(lib, "arm-rws-500", new WorldPose { X = -0.25, Z = tableTop + riser });
            robot.Name = "SCARA";
            robot.IsStatic = true;
            robot.Parameters["autostart"] = "true";
            robot.Parameters["q0"] = "30, -60, 20, 0";
            var table = w.AddBody("box", 1.0, 0.8, tableTop, new WorldPose { X = 0.0 }, "AHŞAP");
            table.Name = "Masa";
            table.IsStatic = true;
            var stand = w.AddComponent(lib, "robot-pedestal-400", new WorldPose { X = -0.25, Z = tableTop });
            stand.Name = "Yükseltici";
            stand.IsStatic = true;
            stand.Parameters["height"] = riser.ToString(CultureInfo.InvariantCulture);
            stand.Parameters["size"] = "0.3";
            var gripper = w.AddComponent(lib, "gripper-2f-60", new WorldPose());
            gripper.Name = "Tutucu";
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = gripper.Id, ObjectB = robot.Id, PortB = "flange" });
            CellGeometry.SeatTools(w, robot);

            // Rows along X (fingers close along Y), robot base frame.
            double[] xs = { 0.22, 0.28, 0.34, 0.40 };
            const double yA = -0.15, yB = 0.20, block = 0.05;
            for (int k = 0; k < xs.Length; k++)
            {
                var b = w.AddBody("box", 0.04, 0.03, block, new WorldPose { X = -0.25 + xs[k], Y = yA, Z = tableTop }, "ALÜMİNYUM");
                b.Name = "Blok " + (k + 1).ToString(CultureInfo.InvariantCulture);
                b.MassKg = 0.16;
                b.Color = k % 2 == 0 ? "#3E7CC8" : "#E5484D";
            }

            double grip = block - 0.025 - riser, above = block - riser + 0.05;
            var points = new System.Text.StringBuilder();
            var program = new System.Text.StringBuilder("; SCARA: blokları A sırasından B sırasına, sonra geri taşı\nHIZ 100\n");
            for (int k = 0; k < xs.Length; k++)
            {
                points.AppendLine(string.Format(CultureInfo.InvariantCulture, "A{0} = C({1:0.#}, {2:0.#}, {3:0.#}, 0)", k + 1, xs[k] * 1000, yA * 1000, grip * 1000));
                points.AppendLine(string.Format(CultureInfo.InvariantCulture, "B{0} = C({1:0.#}, {2:0.#}, {3:0.#}, 0)", k + 1, xs[k] * 1000, yB * 1000, grip * 1000));
            }

            string up = string.Format(CultureInfo.InvariantCulture, "OFS=0,0,{0:0}", (above - grip) * 1000);
            foreach (var (from, to) in new[] { ("A", "B"), ("B", "A") })
            {
                for (int k = 1; k <= xs.Length; k++)
                {
                    program.Append($"MOVEJ {from}{k} {up} HIZ=100\nMOVEL {from}{k} HIZ=600\nKAVRA\nTUTUSBEKLE 1.0\nMOVEL {from}{k} {up} HIZ=1500\n");
                    program.Append($"MOVEJ {to}{k} {up} HIZ=100\nMOVEL {to}{k} HIZ=600\nBIRAK\nBEKLE 0.3\nMOVEL {to}{k} {up} HIZ=1500\n");
                }
            }

            robot.Parameters["points"] = points.ToString().TrimEnd().Replace("\r", string.Empty);
            robot.Parameters["program"] = program.ToString().TrimEnd();
            return w;
        }

        /// <summary>
        /// [d9-11] "Üretim hattı": the factory cell grown into a line of stations. A 2.8 m conveyor brings cartons past a sorting
        /// station, where a photo-eye and a Ø32 × 300 mm pneumatic pusher driven by a PLC put every second carton off the belt into
        /// a reject tray; the rest reach the end stop, where the arm stacks them on the pallet. An emergency stop and the
        /// maintenance door's safety switch run through a dual-channel safety relay: its first safety contact carries the light
        /// curtain's OSSD on to the arm's SAFE input, its second tells the PLC the line may run (the belt and the pusher stop
        /// with it). An operator's reset at the start (the reset button pressed for 0.2 s) closes the relay.
        /// </summary>
        public static WorldDocument Line()
        {
            var lib = PartLibrary.Default;
            var w = Build();
            w.Title = "Üretim hattı";
            w.Description = "Uzun konveyör kutuları ayıklama istasyonuna getirir: fotosel ve PLC'nin sürdüğü pnömatik itici her ikinci kutuyu ret tablasına iter, kalanları robot palete dizer. Acil durdurma ve bakım kapısı emniyet rölesinden geçer; röle robotu ve hattı durdurur, reset ile yeniden başlatılır.";
            w.Environment.Width = 7;
            w.Environment.Depth = 5;
            string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            WorldObject Named(string name) => w.Objects.Find(o => o.Name == name)!;
            void Cable(WorldObject a, string pa, WorldObject b, string pb, string color = "#F2A33B") =>
                w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb }, 24, color);

            // the conveyor grows upstream: its end stop stays where the arm picks (x = 0.45), its feeder moves to x = 3.25
            const double length = 2.8, end = 0.45, pusherX = 2.5;
            var cv = Named("Konveyör");
            cv.Pose = new WorldPose { X = end + length / 2, Yaw = 180 };
            cv.Parameters["length"] = Num(length);
            // the reject gate at the pusher: the belt runs toward −X, so its local +x is the world's −x
            cv.Parameters["opening"] = Num(end + length / 2 - pusherX);
            cv.Parameters["opening_w"] = "0.26";
            cv.Parameters["io_v"] = "24";
            var arm = Named("Robot");
            arm.Parameters["io_v"] = "24";
            arm.Parameters["safety_restart"] = "otomatik";   // the safety relay's monitored reset is the restart
            var curtain = Named("Işık perdesi");
            curtain.Parameters["io_v"] = "24";
            // the light curtain's OSSD goes through the safety relay to the arm, not straight to it
            w.Cables.RemoveAll(c => (c.A.ObjectId == curtain.Id && c.A.Pin == "OSSD") || (c.B.ObjectId == curtain.Id && c.B.Pin == "OSSD"));

            // ---- the sorting station: a photo-eye across the belt and a pusher beside it, both on the PLC
            const double beltZ = ConveyorHeight, boxMid = ConveyorHeight + 0.05;
            var cyl = w.AddComponent(lib, "cylinder-20x100", new WorldPose { X = pusherX, Y = 0.15 + 0.01 + 0.18, Z = boxMid - 0.022, Yaw = -90 });
            cyl.Name = "İtici";
            cyl.IsStatic = true;
            cyl.Parameters["bore"] = "32";
            cyl.Parameters["rod"] = "12";
            cyl.Parameters["stroke"] = "300";
            cyl.Parameters["plate"] = "140x60";
            // [hat-kablo] the eye, the cabinet and the emergency stop on the pusher's side: no wire has to cross the belt, where every
            // carton caught it and in the end pulled a plug out
            var eye = w.AddComponent(lib, "photo-diffuse-300", new WorldPose { X = pusherX + EyeAhead, Y = 0.30, Z = boxMid - 0.025, Yaw = -90 });
            eye.Name = "Ayıklama fotoseli";
            eye.IsStatic = true;
            eye.Parameters["range"] = "0.4";
            // the reject bin right against the belt's edge, under the gate: a 0.7 × 0.5 m plywood box, its floor 0.2 m up and its
            // walls to 0.45 m (below the belt, so a pushed carton falls over the near one and the far one stops it)
            const double binX = pusherX - 0.05, binY0 = -0.16, binDepth = 0.5, binLength = 0.7, wall = 0.015, binTop = 0.45, binFloor = 0.2;
            void Board(string name, double sx, double sy, double sz, double x, double y, double z)
            {
                var b = w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "AHŞAP");
                b.Name = name;
                b.IsStatic = true;
                b.Color = "#B8925A";
            }

            Board("Ret kasası", binLength, binDepth, binFloor, binX, binY0 - binDepth / 2, 0);
            Board("Ret kasası ön", binLength, wall, binTop - binFloor, binX, binY0 - wall / 2, binFloor);
            Board("Ret kasası arka", binLength, wall, binTop - binFloor, binX, binY0 - binDepth + wall / 2, binFloor);
            Board("Ret kasası sol", wall, binDepth, binTop - binFloor, binX - binLength / 2 + wall / 2, binY0 - binDepth / 2, binFloor);
            Board("Ret kasası sağ", wall, binDepth, binTop - binFloor, binX + binLength / 2 - wall / 2, binY0 - binDepth / 2, binFloor);
            var plc = w.AddComponent(lib, "plc-st-8di8do", new WorldPose { X = pusherX + 0.5, Y = 0.55, Z = CabinetHeight });
            plc.Name = "PLC";
            plc.IsStatic = true;
            plc.Parameters["program"] = LineProgram;

            // ---- the safety chain: 24 V, the emergency stop, the maintenance door, the safety relay and its reset button
            var psu = w.AddComponent(lib, "dc-source", new WorldPose { X = pusherX - 0.4, Y = 0.55, Z = CabinetHeight });
            psu.Name = "24 V";
            psu.IsStatic = true;
            psu.Parameters["voltage"] = "24";
            var relay = w.AddComponent(lib, "safety-relay-24", new WorldPose { X = pusherX - 0.15, Y = 0.55, Z = CabinetHeight });
            relay.Name = "Emniyet rölesi";
            relay.IsStatic = true;
            var reset = w.AddComponent(lib, "tact-6mm", new WorldPose { X = pusherX + 0.05, Y = 0.55, Z = 0.8 });
            reset.Name = "Reset";
            reset.IsStatic = true;
            reset.Parameters["close.at"] = "0.5";   // the operator's reset at the start
            reset.Parameters["open.at"] = "0.7";
            var stop = w.AddComponent(lib, "estop-40", new WorldPose { X = 1.4, Y = 0.95, Z = 0.9, Yaw = 180 });
            stop.Name = "Acil durdurma";
            stop.IsStatic = true;
            var door = w.AddComponent(lib, "door-switch-tongue", new WorldPose { X = -1.05, Y = -0.2, Z = 0.9 });
            door.Name = "Bakım kapısı anahtarı";
            door.IsStatic = true;
            var tongue = w.AddBody("box", 0.004, 0.03, 0.06, new WorldPose { X = -1.05 + 0.015 + 0.004, Y = -0.2, Z = 0.9 + 0.05 }, "ÇELİK");
            tongue.Name = "Kapı dili";
            tongue.IsStatic = true;
            Stand("Kapı anahtarı ayağı", -1.05, -0.2);
            Stand("Acil durdurma ayağı", 1.4, 0.95);

            void Stand(string name, double x, double y)
            {
                var stand = w.AddComponent(lib, "robot-pedestal-400", new WorldPose { X = x, Y = y });
                stand.Name = name;
                stand.IsStatic = true;
                stand.Parameters["height"] = "0.9";
                stand.Parameters["size"] = "0.08";
            }

            const string red = "#E5484D", black = "#1F1F23", yellow = "#E5C04B";
            Cable(psu, "+", relay, "A1", red);
            Cable(psu, "-", relay, "A2", black);
            Cable(relay, "S11", stop, "11", yellow);
            Cable(stop, "12", door, "11", yellow);
            Cable(door, "12", relay, "S12", yellow);
            Cable(relay, "S21", stop, "21", yellow);
            Cable(stop, "22", door, "21", yellow);
            Cable(door, "22", relay, "S22", yellow);
            Cable(relay, "S33", reset, "A", yellow);
            Cable(reset, "B", relay, "S34", yellow);
            Cable(curtain, "OSSD", relay, "13", yellow);   // the curtain's OSSD through the relay's first safety contact
            Cable(relay, "14", arm, "SAFE", yellow);
            Cable(psu, "+", relay, "23", red);   // its second safety contact: the line may run
            Cable(relay, "24", plc, "I1", yellow);
            Cable(eye, "OUT", plc, "I0");
            Cable(plc, "Q0", cyl, "SOL");
            Cable(plc, "Q1", cv, "RUN");
            foreach (var o in new[] { plc, cyl, eye, cv, arm, curtain })
                Cable(psu, "-", o, "GND", black);
            return w;
        }

        /// <summary>
        /// [d9-11] How far upstream of the pusher the sorting eye sits (m), clear of the reject tray; the PLC waits for the carton
        /// to come from there to the gate: (0.35 + half a carton − the 45 mm it moves while the plate comes out) / 0.3 m/s ≈ 1.25 s.
        /// </summary>
        public const double EyeAhead = 0.35;

        /// <summary>[hat-kablo] The line's cabinet hangs lower than the belt (m): the wires to the other side run under it.</summary>
        private const double CabinetHeight = 0.25;

        /// <summary>The PLC program of <see cref="Line"/> (Structured Text).</summary>
        public const string LineProgram =
            "(* Üretim hattı: I0 ayıklama fotoseli, I1 emniyet rölesi (hat çalışabilir); Q0 itici, Q1 konveyör.\n" +
            "   Her ikinci kutu iticiyle ret tablasına; emniyet açılınca bant ve itici durur.\n" +
            "   Fotosel kapının 35 cm önünde: kutu 0,3 m/s ile kapıya 1,25 s'de gelir (bant hızı değişirse bu süre de değişir).\n" +
            "   İstasyonun adımları: 0 ayrılacak kutuyu bekler, 1 kutu kapıya gider, 2 itici iter. *)\n" +
            "VAR\n" +
            "    Foto AT %IX0.0 : BOOL;\n" +
            "    Guvenli AT %IX0.1 : BOOL;\n" +
            "    Itici AT %QX0.0 : BOOL;\n" +
            "    Bant AT %QX0.1 : BOOL;\n" +
            "    Gelen : R_TRIG;\n" +
            "    Gecikme : TON;\n" +
            "    Vur : TP;\n" +
            "    Istek : BOOL;\n" +
            "    Adim : INT := 0;\n" +
            "    Sayac AT %MW0 : INT := 0;\n" +
            "    Ayiklanan AT %MW1 : INT := 0;\n" +
            "END_VAR\n" +
            "\n" +
            "Gelen(CLK := Foto AND Guvenli);\n" +
            "IF Gelen.Q THEN\n" +
            "    Sayac := Sayac + 1;\n" +
            "    IF Sayac MOD 2 = 0 THEN Istek := TRUE; Ayiklanan := Ayiklanan + 1; END_IF\n" +
            "END_IF\n" +
            "Gecikme(IN := Istek, PT := T#1250ms);\n" +
            "IF Gecikme.Q THEN Istek := FALSE; END_IF\n" +
            "Vur(IN := Gecikme.Q, PT := T#900ms);\n" +
            "Itici := Vur.Q AND Guvenli;\n" +
            "IF Vur.Q THEN Adim := 2; ELSIF Istek THEN Adim := 1; ELSE Adim := 0; END_IF\n" +
            "Bant := Guvenli;\n";

        private static string Fmt(string name, double x, double y, double z) =>
            string.Format(CultureInfo.InvariantCulture, "{0} = C({1:0.#}, {2:0.#}, {3:0.#}, 180, 0, 0)", name, x * 1000, y * 1000, z * 1000);
    }
}
