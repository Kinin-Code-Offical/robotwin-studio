using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>Height of the glass's turning axis above the base (m).</summary>
        public const double PourAxisZ = 0.12;

        /// <summary>
        /// [liquid] A glass of water turned over by a servo, pouring into a bowl. An SG90 lies on its side on a stand with
        /// its horn axis horizontal; an arm on the horn holds a 70 mm glass whose axis crosses the horn axis at mid-height,
        /// so the servo only has to carry the water's shifting weight. An ESP32 tips the glass 90° slowly, holds it while it
        /// empties into the bowl and stands it up again.
        /// </summary>
        public static WorldDocument GlassPour(PartLibrary lib)
        {
            var w = new WorldDocument
            {
                Title = "Su bardağı",
                Description = "Servo dolu bardağı yavaşça devirir; su kâseye dökülür (parçacıklı sıvı, gerçek yoğunluk, viskozite ve yüzey gerilimi)."
            };
            var deck = w.AddBody("box", 0.44, 0.26, 0.012, new WorldPose { X = 0.0 }, "AHŞAP");
            deck.Name = "Taban";
            deck.IsStatic = true;
            const double top = 0.012;
            double zs = top + PourAxisZ;
            // SG90 on its side (roll −90°: its top, with the horn, faces +Y); it lies on its +Y face, 5.9 mm below its origin.
            var stand = w.AddBody("box", 0.03, 0.026, zs - 0.0059 - top, new WorldPose { X = -0.002, Y = -0.062, Z = top }, "AHŞAP");
            stand.Name = "Servo ayağı";
            stand.IsStatic = true;
            var servo = w.AddComponent(lib, "servo-sg90", new WorldPose { X = 0, Y = -0.062, Z = zs, Roll = -90 });
            servo.Name = "Servo (SG90)";
            // Screwed to the stand, which stands on the base: fixed in the world. (A 9 g servo body held only by a joint
            // between a fixed stand and the 0.4 kg glass of water would be the weak link of the solver, not of reality.)
            servo.IsStatic = true;
            // Horn axis: 5.4 mm from the body centre along x, 31 mm out of its top (now along +Y).
            double ax = servo.Pose.X - 0.0054, hornY = servo.Pose.Y + 0.031;
            var arm = w.AddBody("box", 0.03, 0.003, 0.05, new WorldPose { X = ax, Y = hornY + 0.0035, Z = zs - 0.025 }, "PLA");
            arm.Name = "Bardak kolu";
            arm.Color = "#E87A2C";
            // The glass: Ø70 mm, 100 mm tall, 2.5 mm wall, 6 mm base; its axis crosses the horn axis at half its height.
            const double ro = 0.035, height = 0.10, wall = 0.0025, bottom = 0.006;
            double gy = hornY + 0.005 + ro;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose { X = ax, Y = gy, Z = zs - height / 2 }, "CAM");
            glass.Name = "Bardak";
            glass.MassKg = 0.21;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            // 193 ml of water: 64 mm across (half a millimetre off the wall), 60 mm deep.
            double ri = ro - wall - 0.0005;
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.06, new WorldPose { X = ax, Y = gy, Z = glass.Pose.Z + bottom + 0.0005 }, "PLA");
            water.Name = "Su";
            water.Parameters["liquid"] = "water";
            water.MassKg = 998.2 * System.Math.PI * ri * ri * 0.06;
            // The bowl it pours into, on the side the glass tips to (servo angle 90 → 0 turns the glass's top towards −x).
            var bowl = w.AddBody("cylinder", 0.15, 0.15, 0.04, new WorldPose { X = ax - 0.092, Y = gy, Z = top }, "PLA");
            bowl.Name = "Kâse";
            bowl.Color = "#EEEDE8";
            bowl.MassKg = 0.18;
            bowl.Parameters["tube.wall"] = "0.003";
            bowl.Parameters["tube.bottom"] = "0.004";

            var esp = w.AddComponent(lib, "esp32-devkit-v1", new WorldPose { X = 0.13, Y = 0.06, Z = OnPins(top) });
            esp.Name = "ESP32";
            esp.Firmware = new Formats.FirmwareSource { FileName = "su-bardagi.ino", Target = "esp32:esp32:esp32", Source = GlassPourSketch };
            var bat = w.AddComponent(lib, "bat-4nimh", new WorldPose { X = 0.13, Y = -0.05, Z = top, Yaw = 90 });   // [longrun] NiMH: fresh alkalines gave the SG90 6.4 V, over its 6 V
            bat.Name = "4×AA pil kutusu";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = esp.Id, Pin = "VIN" }, 24, "#E5484D").Length = 0;
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = esp.Id, Pin = "GND1" }, 24, "#1F1F23").Length = 0;
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = servo.Id, Pin = "V+" }, 24, "#E5484D").Length = 0;
            w.Connect(new CableEnd { ObjectId = servo.Id, Pin = "GND" }, new CableEnd { ObjectId = esp.Id, Pin = "GND2" }, 24, "#5A3A22").Length = 0;
            w.Connect(new CableEnd { ObjectId = esp.Id, Pin = "IO25" }, new CableEnd { ObjectId = servo.Id, Pin = "SIG" }, 24, "#F2A33B").Length = 0;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = servo.Id, ObjectB = stand.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = arm.Id, ObjectB = servo.Id, PortB = "horn" });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = glass.Id, ObjectB = arm.Id });
            foreach (var o in new[] { esp, bat }) w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = o.Id, ObjectB = deck.Id });
            return w;
        }

        /// <summary>Sketch of <see cref="GlassPour"/>.</summary>
        /// <summary>
        /// [vapour] Boiling water under a cold lid: a 900 °C steel stone dropped into a glass of 99 °C water boils it (a stone
        /// boiling, as the oldest cooks did; [e-render-fizik] a 600 °C one, which soon cools in the water, sent too little up for
        /// the lid, warming where the steam meets it, to drip in most runs). The steam rises, turns to a visible mist where it meets the room's air (20 °C,
        /// 50 %) and clears again higher up; under the steel lid over half of the glass it condenses, warms the lid with its
        /// latent heat and drips back into the water.
        /// </summary>
        public static WorldDocument SteamLid(PartLibrary lib)
        {
            var w = new WorldDocument
            {
                Title = "Buhar: kaynayan su ve soğuk kapak",
                Description = "Kaynayan suyun buharı soğuk kapakta yoğuşup damlar (buhar, sis, yoğuşma)."
            };
            w.Environment.AmbientC = 20;
            w.Sdk.Atmosphere.Humidity = 0.5;
            var deck = w.AddBody("box", 0.30, 0.22, 0.012, new WorldPose(), "AHŞAP");
            deck.Name = "Taban";
            deck.IsStatic = true;
            const double top = 0.012, ro = 0.035, height = 0.10, ri = ro - 0.0025 - 0.0005;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose { Z = top }, "CAM");
            glass.Name = "Bardak";
            glass.IsStatic = true;
            glass.MassKg = 0.21;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = "95";
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.035, new WorldPose { Z = top + 0.0065 }, "PLA");
            water.Name = "Su";
            water.Parameters["liquid"] = "water";
            water.Parameters["temperature"] = "99";
            var stone = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = top + 0.0065 + 0.036 }, "ÇELİK");
            stone.Name = "Kızgın taş (900 °C çelik)";
            stone.MassKg = 7850 * 0.02 * 0.02 * 0.02;
            stone.Parameters["temperature"] = "900";
            // the lid over the glass's far half, on a post beside it
            var post = w.AddBody("box", 0.012, 0.012, height + 0.006, new WorldPose { X = 0.07, Z = top }, "AHŞAP");
            post.Name = "Kapak ayağı";
            post.IsStatic = true;
            var lid = w.AddBody("box", 0.11, 0.08, 0.002, new WorldPose { X = 0.03, Y = 0, Z = top + height + 0.006 }, "ÇELİK");
            lid.Name = "Kapak (çelik)";
            lid.IsStatic = true;
            lid.MassKg = 7850 * 0.11 * 0.08 * 0.002;
            return w;
        }

        /// <summary>
        /// [flex] Flexible bodies side by side: a steel ruler held at one end with 20 g at its tip, an aluminium plate held
        /// along one edge with 50 g at a free corner (it bends and twists), a quarter-circle steel arch carrying its own weight,
        /// and a bimetal strip (Invar under brass) placed at 120 °C, curled, that straightens as it cools.
        /// </summary>
        public static WorldDocument FlexShowcase(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Esnek gövdeler: cetvel, plaka, kemer, bimetal", Description = "Esnek gövdeler yan yana: eğilme, iki yönde eğilme ve burulma, eğri gövde, bimetal." };
            w.Environment.AmbientC = 20;
            var deck = w.AddBody("box", 0.70, 0.45, 0.012, new WorldPose(), "AHŞAP");
            deck.Name = "Taban";
            deck.IsStatic = true;
            const double top = 0.012, rise = 0.08, z = top + rise;
            WorldObject Stand(string name, double x, double y, double sx, double sy, double height)
            {
                var s = w.AddBody("box", sx, sy, height, new WorldPose { X = x, Y = y, Z = top }, "AHŞAP");
                s.Name = name;
                s.IsStatic = true;
                return s;
            }

            WorldObject Flexible(string shape, string name, double length, double width, double thickness, double x, double y, double zb, string material, double density)
            {
                var b = w.AddBody(shape, length, width, thickness, new WorldPose { X = x, Y = y, Z = zb }, material);
                b.Name = name;
                b.IsStatic = true;
                b.MassKg = density * length * width * thickness;
                b.Parameters[WorldPhysics.FlexKey] = "true";
                return b;
            }

            void Hang(WorldObject on, string name, double mass, double size, double x, double y, double zb)
            {
                var weight = w.AddBody("box", size, size, size, new WorldPose { X = x, Y = y, Z = zb - size - 0.0005 }, "ÇELİK");
                weight.Name = name;
                weight.MassKg = mass;
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = weight.Id, ObjectB = on.Id, AnchorX = x, AnchorY = y, AnchorZ = zb });
            }

            // the ruler: its root on its stand, 20 g at its tip
            // each stand only as wide as the root (half) piece it holds: bending down, the beam does not press on it
            Stand("Cetvel ayağı", -0.3225, -0.13, 0.015, 0.05, rise);
            var ruler = Flexible("box", "Çelik cetvel (300 × 25 × 1 mm)", 0.30, 0.025, 0.001, -0.33 + 0.15, -0.13, z, "ÇELİK", 7850);
            Hang(ruler, "20 g ağırlık", 0.020, 0.01, -0.33 + 0.30 - 0.005, -0.13, z);

            // the plate: held along its −x edge, 50 g at its far corner
            Stand("Plaka ayağı", -0.3175, 0.10, 0.025, 0.16, rise);
            var plate = Flexible("box", "Alüminyum plaka (200 × 150 × 1 mm)", 0.20, 0.15, 0.001, -0.33 + 0.10, 0.10, z, "ALÜMİNYUM", 2700);
            plate.Parameters[WorldPhysics.FlexSegmentsKey] = "4";   // 4 cells along it: its corner quarters set the substep, so fewer run the world faster
            Hang(plate, "50 g ağırlık", 0.050, 0.015, -0.33 + 0.20 - 0.01, 0.10 + 0.075 - 0.01, z);

            // the arch: a quarter circle of 100 mm radius rising from the deck
            double arc = System.Math.PI / 2 * 0.10;
            var arch = Flexible("box", "Çelik kemer (r 100 mm)", arc, 0.02, 0.001, 0.05 + arc / 2, -0.13, top, "ÇELİK", 7850);
            arch.Parameters[WorldPhysics.FlexRadiusKey] = "0.1";
            arch.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            arch.Parameters[WorldPhysics.FlexSegmentsKey] = "6";

            // the bimetal: Invar under brass, half each, placed hot
            Stand("Bimetal ayağı", 0.205, 0.10, 0.01, 0.03, 0.06);
            var bimetal = Flexible("box", "Bimetal şerit (invar + pirinç, 120 °C)", 0.10, 0.01, 0.001, 0.20 + 0.05, 0.10, top + 0.06, "İNVAR", 8100);
            bimetal.Parameters[WorldPhysics.FlexLayerKey] = "PİRİNÇ";
            bimetal.Parameters[WorldPhysics.FlexSegmentsKey] = "5";
            bimetal.Parameters["temperature"] = "120";
            return w;
        }

        public const string GlassPourSketch = @"// Su bardağı (ESP32 + SG90).
// Bardak 1 s dik bekler, 3 s'de yavaşça 90° devrilir, su boşalana kadar 4 s tutulur, 2 s'de dikilir.
#include <Arduino.h>
#include <ESP32Servo.h>

const int SERVO = 25;
const int DIK = 90, DEVRIK = 0;   // servo açısı: 90 = bardak dik, 0 = yan yatmış
Servo servo;

void yavasca(int from, int to, unsigned long ms) {
  int adim = from < to ? 1 : -1;
  int n = abs(to - from);
  for (int a = from; a != to; a += adim) {
    servo.write(a);
    delay(ms / n);
  }
  servo.write(to);
}

void setup() {
  Serial.begin(115200);
  servo.attach(SERVO);
  servo.write(DIK);
  delay(1000);
  Serial.println(""Devriliyor"");
  yavasca(DIK, DEVRIK, 3000);
  Serial.println(""Dokuluyor"");
  delay(4000);
  Serial.println(""Dikiliyor"");
  yavasca(DEVRIK, DIK, 2000);
  Serial.println(""Bitti"");
}

void loop() {
}
";
    }
}
