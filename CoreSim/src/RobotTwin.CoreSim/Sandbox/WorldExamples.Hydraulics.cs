using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>
        /// [hydr] A hydraulic cylinder cycled by a PLC: the hydraulic unit (8 cm³ pump, 100 bar) feeds a Ø40/22 × 200 mm cylinder
        /// through its 4/3 valve; the PLC sends it out until its EXT sensor, holds it a second, brings it back until RET, and
        /// counts the strokes. The stroke takes what the pump's flow allows; at the ends the line rises to the relief valve.
        /// </summary>
        public static WorldDocument HydraulicPress(PartLibrary lib)
        {
            var w = new WorldDocument
            {
                Title = "Hidrolik silindir (PLC ile)",
                Description = "Hidrolik ünite 4/3 valfli bir silindiri besler; PLC silindiri uç sensörlerine kadar ileri ve geri sürer, strokları sayar."
            };
            var table = w.AddBody("box", 1.2, 0.6, 0.04, new WorldPose(), "ÇELİK");   // the pose is its centre
            table.Name = "Tezgâh";
            table.IsStatic = true;
            const double deck = 0.04;
            var unit = w.AddComponent(lib, "hydraulic-unit-8cc", new WorldPose { X = 0.95, Y = 0.05 });   // on the floor beside the bench
            unit.Name = "HPU1";
            unit.IsStatic = true;
            var cyl = w.AddComponent(lib, "hydraulic-cylinder-40x200", new WorldPose { X = -0.2, Y = 0.08, Z = deck });
            cyl.Name = "Silindir";
            cyl.IsStatic = true;
            cyl.Parameters["unit"] = "HPU1";
            var plc = w.AddComponent(lib, "plc-st-8di8do", new WorldPose { X = 0.3, Y = -0.18, Z = deck });
            plc.Name = "PLC";
            plc.IsStatic = true;
            plc.Parameters["program"] = HydraulicPressProgram;
            void Cable(WorldObject a, string pa, WorldObject b, string pb) => w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb });
            Cable(plc, "Q0", cyl, "SOLA");
            Cable(plc, "Q1", cyl, "SOLB");
            Cable(cyl, "EXT", plc, "I0");
            Cable(cyl, "RET", plc, "I1");
            Cable(unit, "PS", plc, "I2");
            Cable(plc, "GND", cyl, "GND");
            Cable(plc, "GND", unit, "GND");
            return w;
        }

        /// <summary>The PLC program of <see cref="HydraulicPress"/> (Structured Text).</summary>
        public const string HydraulicPressProgram =
            "(* Hidrolik silindir: Q0 ileri (SOLA), Q1 geri (SOLB); I0 ileride, I1 geride, I2 hat basıncı var.\n" +
            "   İleri uç sensörüne kadar, bir saniye bekle, geri uç sensörüne kadar; her stroku say. *)\n" +
            "VAR\n" +
            "    Ileri AT %QX0.0 : BOOL;\n" +
            "    Geri AT %QX0.1 : BOOL;\n" +
            "    Ileride AT %IX0.0 : BOOL;\n" +
            "    Geride AT %IX0.1 : BOOL;\n" +
            "    Basinc AT %IX0.2 : BOOL;\n" +
            "    Bekle : TON;\n" +
            "    Adim : INT := 0;\n" +
            "    Strok AT %MW0 : INT;\n" +
            "END_VAR\n" +
            "\n" +
            "Bekle(IN := Adim = 20, PT := T#1s);\n" +
            "CASE Adim OF\n" +
            "    0:  Ileri := FALSE; Geri := FALSE;\n" +
            "        IF Geride THEN Adim := 10; END_IF\n" +
            "    10: Ileri := TRUE; Geri := FALSE;\n" +
            "        IF Ileride THEN Adim := 20; END_IF\n" +
            "    20: Ileri := FALSE;   (* kapalı orta: yağ mili tutar *)\n" +
            "        IF Bekle.Q THEN Adim := 30; END_IF\n" +
            "    30: Geri := TRUE;\n" +
            "        IF Geride THEN Geri := FALSE; Strok := Strok + 1; Adim := 10; END_IF\n" +
            "END_CASE\n";
    }
}
