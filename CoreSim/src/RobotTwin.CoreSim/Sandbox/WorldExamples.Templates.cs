using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;
using RobotTwin.CoreSim.Sdk;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [api-sablon] The app's remaining ready-made worlds, built by the core so the API and the headless tool open them by name
    /// too. Where a layout reads a part's 3D model (a motor's shaft, a pack's body) it takes those numbers as parameters: the app
    /// passes what its models give, the core what its own geometry of the same parts holds (Automation/ApproximateGeometry,
    /// kept to the app's models).
    /// </summary>
    public static partial class WorldExamples
    {
        /// <summary>The detailed TT gear motor's mount as the app's model gives it: its shaft's pivot (x, tip y, z) and its gearbox height.</summary>
        public static readonly Vec3 TtShaft = new Vec3(-0.0227, 0.0184, 0.0112);

        public const double TtGearboxHeight = 0.0224;

        /// <summary>The 8520 coreless motor standing on its cap: its shaft's pivot and axis.</summary>
        public static readonly Vec3 CorelessShaft = new Vec3(0, 0, 0.0255);

        private static void Tie(Schematic s, PartLibrary lib, SchematicPart p, string pin, string net) => VehicleTemplates.Tie(s, lib, p, pin, net);

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb, double awg = 24, string? colour = null) =>
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb }, awg, colour ?? (pa.Contains('-') || pb.Contains('-') || pb == "K" ? "#1F1F23" : "#E5484D"));

        public static ProjectPackage PowerBoard(PartLibrary lib)
        {
            var s = new Schematic { Title = "Güç kartı" };
            var bat = s.AddPart(lib, "bat-9v", new GridPoint(0, 0));
            var sw = s.AddPart(lib, "toggle-spst", new GridPoint(14, -6));
            var j = s.AddPart(lib, "hdr-1x2", new GridPoint(28, 0));
            Tie(s, lib, bat, "+", "VBAT");
            Tie(s, lib, bat, "-", "GND");
            if (s.FindPart(sw.RefDes) is { } swp && lib.Find(swp.PartId)?.FindPin("A") != null)
            {
                Tie(s, lib, sw, "A", "VBAT");
                Tie(s, lib, sw, "B", "VOUT");
                sw.Parameters["closed"] = "true";
            }
            else
            {
                s.Parts.Remove(sw);
            }

            Tie(s, lib, j, "1", s.Parts.Contains(sw) ? "VOUT" : "VBAT");
            Tie(s, lib, j, "2", "GND");
            return new ProjectPackage { Schematic = s };
        }

        public static ProjectPackage LedBoard(PartLibrary lib)
        {
            var s = new Schematic { Title = "LED kartı" };
            var j = s.AddPart(lib, "hdr-1x2", new GridPoint(0, 0));
            var r1 = s.AddPart(lib, "res-470", new GridPoint(16, -4));
            var r2 = s.AddPart(lib, "res-470", new GridPoint(16, 4));
            var d1 = s.AddPart(lib, "led5-red", new GridPoint(32, -4));
            var d2 = s.AddPart(lib, "led5-green", new GridPoint(32, 4));
            Tie(s, lib, j, "1", "VIN");
            Tie(s, lib, j, "2", "GND");
            Tie(s, lib, r1, "A", "VIN");
            Tie(s, lib, r1, "B", "A1");
            Tie(s, lib, d1, "A", "A1");
            Tie(s, lib, d1, "K", "GND");
            Tie(s, lib, r2, "A", "VIN");
            Tie(s, lib, r2, "B", "A2");
            Tie(s, lib, d2, "A", "A2");
            Tie(s, lib, d2, "K", "GND");
            return new ProjectPackage { Schematic = s };
        }

        /// <summary>"two-boards": a drawn power board (9 V cell) and an LED board, two PCBs joined by two cables.</summary>
        public static WorldDocument TwoBoards(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "İki kart" };
            var power = w.AddBoard(w.AddDesign(PowerBoard(lib)), new WorldPose { X = -0.06 });
            var leds = w.AddBoard(w.AddDesign(LedBoard(lib)), new WorldPose { X = 0.06, Yaw = 0 });
            w.Connect(new CableEnd { ObjectId = power.Id, Pin = "J1.1" }, new CableEnd { ObjectId = leds.Id, Pin = "J1.1" }, 24, "#E5484D");
            w.Connect(new CableEnd { ObjectId = power.Id, Pin = "J1.2" }, new CableEnd { ObjectId = leds.Id, Pin = "J1.2" }, 24, "#1F1F23");
            return w;
        }

        /// <summary>"displays": an Uno, a 16×2 LCD, a 128×64 OLED and a pot, the displays on four-wire I²C cables.</summary>
        public static WorldDocument Displays(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Ekranlar" };
            var uno = w.AddComponent(lib, "arduino-uno", new WorldPose { X = -0.06, Y = 0 });
            uno.Parameters["firmware"] = "builtin:i2c-displays.hex";
            var lcd = w.AddComponent(lib, "lcd1602-i2c", new WorldPose { X = 0.08, Y = 0.05, Z = 0.0 });
            var oled = w.AddComponent(lib, "oled-128x64", new WorldPose { X = 0.08, Y = -0.04 });
            var pot = w.AddComponent(lib, "pot-10k", new WorldPose { X = -0.06, Y = -0.08 });
            pot.Parameters["position"] = "0.7";
            foreach (var d in new[] { lcd, oled })
            {
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "5V" }, new CableEnd { ObjectId = d.Id, Pin = "VCC" }, 26, "#E5484D");
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "GND2" }, new CableEnd { ObjectId = d.Id, Pin = "GND" }, 26, "#1F1F23");
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "A4" }, new CableEnd { ObjectId = d.Id, Pin = "SDA" }, 26, "#3E7CC8");
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "A5" }, new CableEnd { ObjectId = d.Id, Pin = "SCL" }, 26, "#F2D04B");
            }

            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "5V" }, new CableEnd { ObjectId = pot.Id, Pin = "A" }, 26, "#E5484D");
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "GND3" }, new CableEnd { ObjectId = pot.Id, Pin = "B" }, 26, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "A0" }, new CableEnd { ObjectId = pot.Id, Pin = "W" }, 26, "#F2A33B");
            return w;
        }

        /// <summary>"sonar": an HC-SR04 on a clamped stand measuring a box, on a 4×NiMH pack.</summary>
        public static WorldDocument Sonar(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Ultrasonik mesafe" };
            var stand = w.AddBody("box", 0.06, 0.04, 0.02, new WorldPose(), "AHŞAP");
            stand.Name = "Sehpa (masaya vidalı)";   // [phys] shown as clamped: it is "Sabit"
            stand.IsStatic = true;
            var sensor = w.AddComponent(lib, "hc-sr04", new WorldPose { Z = OnPins(0.02) });   // on its header pins
            sensor.Name = "HC-SR04";
            var bat = w.AddComponent(lib, "bat-4nimh", new WorldPose { X = 0.12 });   // [longrun] 4.8–5.6 V: alkaline cells gave the sonar 6.4 V, over its rating
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = sensor.Id, Pin = "VCC" }, 24, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = sensor.Id, Pin = "GND" }, 24, "#1F1F23");
            var near = w.AddBody("box", 0.08, 0.08, 0.08, new WorldPose { X = -0.35, Y = 0.02 }, "AHŞAP");
            near.Name = "Engel";
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = sensor.Id, ObjectB = stand.Id });
            return w;
        }

        /// <summary>"motor-wheel": a 4×AA pack driving a TT motor on a clamped stand, its wheel on the shaft (the shaft's pivot given).</summary>
        public static WorldDocument MotorWheel(PartLibrary lib, Vec3? ttShaft = null)
        {
            var pivot = ttShaft ?? TtShaft;
            var w = new WorldDocument { Title = "Motor ve tekerlek" };
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = -0.11, Y = 0 });
            // [phys] A bench test: the stand is screwed to the table ("Sabit") and tall enough that the
            // wheel clearly spins in the air instead of hovering a few millimetres above the floor.
            const double standH = 0.05;
            var stand = w.AddBody("box", 0.06, 0.04, standH, new WorldPose { X = 0.03, Y = 0 }, "AHŞAP");
            stand.Name = "Test sehpası (masaya vidalı)";
            stand.IsStatic = true;
            var motor = w.AddComponent(lib, "motor-tt", new WorldPose { X = 0.03, Y = 0, Z = standH });
            // The wheel hub slides onto the end of the TT output shaft.
            var wheel = w.AddBody("wheel", 0.065, 0.026, 0.026, new WorldPose { X = motor.Pose.X + pivot.X, Y = pivot.Y + 0.015, Z = motor.Pose.Z + pivot.Z - 0.0325 }, "KAUÇUK");
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = motor.Id, ObjectB = stand.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = wheel.Id, ObjectB = motor.Id, PortB = "shaft" });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 22, "#1F1F23");
            return w;
        }

        /// <summary>"prop-stand": two 8520 motors on wooden stands with 55 and 65 mm props, one 1S LiPo (the motor's shaft pivot and axis given).</summary>
        public static WorldDocument PropStand(PartLibrary lib, Vec3? shaft = null, Vec3? axis = null)
        {
            var pivot = shaft ?? CorelessShaft;
            var dir = axis ?? Vec3.UnitZ;
            var w = new WorldDocument { Title = "Pervane itki standı" };
            var bat = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = 0, Y = -0.11 });
            string[] props = { "prop-55-ccw", "prop-65-ccw" };
            for (int i = 0; i < 2; i++)
            {
                double x = i == 0 ? -0.08 : 0.08;
                var stand = w.AddBody("box", 0.04, 0.04, 0.09, new WorldPose { X = x }, "AHŞAP");
                stand.Name = "Stand " + (i + 1);
                stand.IsStatic = true;
                var motor = w.AddComponent(lib, "motor-8520", new WorldPose { X = x, Z = 0.09 });
                motor.Name = "8520 motor " + (i + 1);
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = motor.Id, ObjectB = stand.Id });
                var prop = ReadyParts.Add(w, props[i], new WorldPose { X = x, Y = 0.1 });
                ReadyParts.AttachToPort(w, prop, motor, "shaft", pivot, dir);
                Wire(w, bat, "+", motor, "A", 24, "#E5484D");
                Wire(w, bat, "-", motor, "B", 24, "#1F1F23");
            }

            return w;
        }

        /// <summary>
        /// "mini-drone": an X-frame micro quad, four 8520 motors with diagonal CCW / CW props, a 1S LiPo on top, no controller
        /// (the motor's shaft pivot and axis given, and where the pack's body centre lies in its own frame).
        /// </summary>
        public static WorldDocument MiniDrone(PartLibrary lib, Vec3? shaft = null, Vec3? axis = null, Vec3? packCentre = null)
        {
            var pivot = shaft ?? CorelessShaft;
            var dir = axis ?? Vec3.UnitZ;
            var w = new WorldDocument { Title = "Mini drone" };
            const double arm = 0.13, th = 0.002, r = 0.0424;
            // One arm through the middle, the other diagonal as two half arms butted against its sides: two bars cannot
            // cross through each other. The body plate is underneath and the arms are screwed on top of it, so the motors'
            // leads run over the arms to the middle instead of into the plate's edge.
            var a1 = w.AddBody("box", arm, 0.010, th, new WorldPose { Yaw = 45, Z = th }, "KARBON");
            a1.Name = "Kol 1";
            a1.MassKg = 0.003;
            a1.Color = "#2A2A2E";
            WorldObject HalfArm(double angle, string name)
            {
                double len = arm / 2 - 0.005, rc = 0.005 + len / 2;
                var half = w.AddBody("box", len, 0.010, th, new WorldPose { X = rc * Math.Cos(angle * Math.PI / 180), Y = rc * Math.Sin(angle * Math.PI / 180), Z = th, Yaw = angle }, "KARBON");
                half.Name = name;
                half.MassKg = 0.0015;
                half.Color = "#2A2A2E";
                return half;
            }

            var a2 = HalfArm(-45, "Kol 2 (ön sağ)");
            var a3 = HalfArm(135, "Kol 2 (arka sol)");
            var plate = w.AddBody("plate", 0.04, 0.04, th, new WorldPose(), "KARBON");
            plate.Name = "Gövde";
            plate.MassKg = 0.004;
            plate.Color = "#2A2A2E";
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = a1.Id, ObjectB = plate.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = a2.Id, ObjectB = plate.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = a3.Id, ObjectB = plate.Id });
            var bat = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { Z = 2 * th, Yaw = 90 });
            bat.Name = "1S LiPo";
            // Without a flight controller nothing corrects a tilt: the pack's centre of mass must sit on the frame's centre.
            var cb = packCentre ?? Vec3.Zero;
            var off = bat.Pose.Orientation.Rotate(new Vec3(cb.X, cb.Y, 0));
            bat.Pose.X -= off.X;
            bat.Pose.Y -= off.Y;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = bat.Id, ObjectB = plate.Id });
            // Front-right and rear-left spin CCW, the other diagonal CW (reversed leads, CW props): yaw torques cancel.
            var corners = new[] { (X: r, Y: r, Ccw: true, Arm: a1, Name: "Ön sol"), (X: r, Y: -r, Ccw: false, Arm: a2, Name: "Ön sağ"), (X: -r, Y: -r, Ccw: true, Arm: a1, Name: "Arka sağ"), (X: -r, Y: r, Ccw: false, Arm: a3, Name: "Arka sol") };
            foreach (var c in corners)
            {
                // Leads toward the middle of the frame, where the battery is.
                var m = w.AddComponent(lib, "motor-8520", new WorldPose { X = c.X, Y = c.Y, Z = 2 * th, Yaw = Math.Atan2(-c.Y, -c.X) * 180 / Math.PI });
                m.Name = c.Name + " motor";
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = m.Id, ObjectB = c.Arm.Id });
                var prop = ReadyParts.Add(w, c.Ccw ? "prop-55-ccw" : "prop-55-cw", new WorldPose());
                ReadyParts.AttachToPort(w, prop, m, "shaft", pivot, dir);
                Wire(w, bat, c.Ccw ? "+" : "-", m, "A", 26, c.Ccw ? "#E5484D" : "#1F1F23");
                Wire(w, bat, c.Ccw ? "-" : "+", m, "B", 26, c.Ccw ? "#1F1F23" : "#E5484D");
            }

            return w;
        }

        /// <summary>"mecanum": four TT motors with A/B mecanum wheels wired to strafe (the TT shaft's pivot and axis given).</summary>
        public static WorldDocument Mecanum(PartLibrary lib, Vec3? ttShaft = null, Vec3? axis = null)
        {
            var pivot = ttShaft ?? TtShaft;
            var dir = axis ?? Vec3.UnitY;
            var w = new WorldDocument { Title = "Mekanum araba" };
            var wheel = ReadyParts.Find("mecanum-65-a")!;
            double R = wheel.Radius;
            double top = R + 0.0112;
            var chassis = w.AddBody("plate", 0.19, 0.07, 0.003, new WorldPose { Z = top }, "AKRİLİK");   // wheels run clear of the edge
            chassis.Name = "Şase";
            chassis.Color = "#3E7CC8";
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { Z = top + 0.003, Yaw = 90 });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = bat.Id, ObjectB = chassis.Id });
            // [mekanum-dizilis] Seen from above the rollers of the four wheels form an X (those on the floor a diamond), so each pushes past
            // the middle by half the length and half the width together: A front-right / rear-left, B front-left / rear-right.
            var corners = new[]
            {
                (Name: "Sol ön", X: 0.06, Left: true, Wheel: "mecanum-65-b", Forward: false),
                (Name: "Sağ ön", X: 0.06, Left: false, Wheel: "mecanum-65-a", Forward: false),
                (Name: "Sol arka", X: -0.06, Left: true, Wheel: "mecanum-65-a", Forward: true),
                (Name: "Sağ arka", X: -0.06, Left: false, Wheel: "mecanum-65-b", Forward: true)
            };
            foreach (var c in corners)
            {
                // Gearboxes mirrored front/back so the motor cans point to the middle.
                bool flip = c.Left == (c.X > 0);
                var pose = new WorldPose { Yaw = c.Left ? 0 : 180, Pitch = flip ? 180 : 0 };
                var tip = new Vec3(c.X, (c.Left ? 1 : -1) * (0.045 + pivot.Y), R);
                var p = tip - pose.Orientation.Rotate(pivot);
                pose.X = p.X;
                pose.Y = p.Y;
                pose.Z = p.Z;
                var m = w.AddComponent(lib, "motor-tt", pose);
                m.Name = c.Name + " motor";
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = m.Id, ObjectB = chassis.Id });
                var wh = ReadyParts.Add(w, c.Wheel, new WorldPose());
                wh.Name = c.Name + " tekerlek";
                ReadyParts.AttachToPort(w, wh, m, "shaft", pivot, dir);
                Wire(w, bat, c.Forward ? "+" : "-", m, "A", 22, c.Forward ? "#E5484D" : "#1F1F23");
                Wire(w, bat, c.Forward ? "-" : "+", m, "B", 22, c.Forward ? "#1F1F23" : "#E5484D");
            }

            return w;
        }

        /// <summary>"lights": a dark room of indicator LEDs with resistors, an RGB LED, a 3 W LED, a flashlight bulb and a 12 V LED strip.</summary>
        public static WorldDocument Lights(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Işıklar", RoomLight = 0.06 };
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = -0.26, Y = 0.1, Yaw = 90 });
            void Indicator(string led, string res, double x)
            {
                var r = w.AddComponent(lib, res, new WorldPose { X = x, Y = 0.04, Yaw = 90 });
                var d = w.AddComponent(lib, led, new WorldPose { X = x, Y = -0.03 });
                Wire(w, bat, "+", r, "A", 26, "#E5484D");
                Wire(w, r, "B", d, "A", 26, "#F2A33B");
                Wire(w, d, "K", bat, "-", 26, "#1F1F23");
            }

            Indicator("led5-red", "res-220", -0.17);
            Indicator("led5-green", "res-180", -0.11);
            Indicator("led5-blue", "res-150", -0.05);
            // RGB LED: red and blue dies on → purple.
            var rgb = w.AddComponent(lib, "led-rgb-5mm", new WorldPose { X = 0.02, Y = -0.03 });
            var rr = w.AddComponent(lib, "res-220", new WorldPose { X = 0.0, Y = 0.04, Yaw = 90 });
            var rb = w.AddComponent(lib, "res-150", new WorldPose { X = 0.04, Y = 0.04, Yaw = 90 });
            Wire(w, bat, "+", rr, "A", 26, "#E5484D");
            Wire(w, bat, "+", rb, "A", 26, "#E5484D");
            Wire(w, rr, "B", rgb, "R", 26, "#E5484D");
            Wire(w, rb, "B", rgb, "B", 26, "#3E7CC8");
            Wire(w, rgb, "K", bat, "-", 26, "#1F1F23");
            // 3 W LED on an 18650 through a 1 Ω resistor.
            var cell = w.AddComponent(lib, "bat-18650", new WorldPose { X = 0.13, Y = 0.12 });
            var r1 = w.AddComponent(lib, "res-1R-1W", new WorldPose { X = 0.13, Y = 0.05, Yaw = 90 });
            var power = w.AddComponent(lib, "led-3w-white", new WorldPose { X = 0.13, Y = -0.04 });
            Wire(w, cell, "+", r1, "A", 22, "#E5484D");
            Wire(w, r1, "B", power, "A", 22, "#E5484D");
            Wire(w, power, "K", cell, "-", 22, "#1F1F23");
            // Flashlight bulb on a second cell.
            var cell2 = w.AddComponent(lib, "bat-18650", new WorldPose { X = 0.26, Y = 0.12 });
            var bulb = w.AddComponent(lib, "lamp-3v8-0w3", new WorldPose { X = 0.26, Y = -0.03 });
            Wire(w, cell2, "+", bulb, "A", 22, "#E5484D");
            Wire(w, bulb, "B", cell2, "-", 22, "#1F1F23");
            // 12 V LED strip on a lead-acid battery.
            var sla = w.AddComponent(lib, "bat-12v-sla", new WorldPose { X = -0.05, Y = 0.3 });
            var strip = w.AddComponent(lib, "led-strip-12v", new WorldPose { X = -0.12, Y = -0.17 });
            Wire(w, sla, "+", strip, "+", 22, "#E5484D");
            Wire(w, strip, "-", sla, "-", 22, "#1F1F23");
            return w;
        }

        /// <summary>Oval track: matte black, then a faded and a glossy section on the far straight (polylines, metres).</summary>
        public static List<FloorTape> MixedOval(double halfStraight = 0.6, double radius = 0.45, double width = 0.019)
        {
            List<double[]> Arc(double cx, double cy, double from, double to)
            {
                var pts = new List<double[]>();
                int n = 24;
                for (int i = 0; i <= n; i++)
                {
                    double a = from + (to - from) * i / n;
                    pts.Add(new[] { cx + radius * Math.Cos(a), cy + radius * Math.Sin(a) });
                }

                return pts;
            }

            return new List<FloorTape>
            {
                new FloorTape { Name = "Alt düzlük (mat)", Finish = TapeFinish.Matte, Width = width, Points = { new[] { -halfStraight, -radius }, new[] { halfStraight, -radius } } },
                new FloorTape { Name = "Sağ viraj (mat)", Finish = TapeFinish.Matte, Width = width, Points = Arc(halfStraight, 0, -Math.PI / 2, Math.PI / 2) },
                new FloorTape { Name = "Üst düzlük (solmuş)", Finish = TapeFinish.Faded, Wear = 0.6, Seed = 3, Width = width, Points = { new[] { halfStraight, radius }, new[] { 0.0, radius } } },
                new FloorTape { Name = "Üst düzlük (parlak)", Finish = TapeFinish.Glossy, Width = width, Points = { new[] { 0.0, radius }, new[] { -halfStraight, radius } } },
                new FloorTape { Name = "Sol viraj (mat)", Finish = TapeFinish.Matte, Width = width, Points = Arc(-halfStraight, 0, Math.PI / 2, 3 * Math.PI / 2) }
            };
        }

        /// <summary>
        /// "line-follower": an Arduino Uno line follower (2S LiPo, DRV8833, two TT motors with wheels and a ball caster, a
        /// 5-channel TCRT5000 module 6 mm above the floor) on a white mat with a mixed track by a sunny window (the TT shaft's
        /// pivot and gearbox height given).
        /// </summary>
        public static WorldDocument LineFollower(PartLibrary lib, Vec3? ttShaft = null, double motorHeight = TtGearboxHeight)
        {
            var pivot = ttShaft ?? TtShaft;
            var w = new WorldDocument { Title = "Çizgi izleyen araç", Description = "Mat, solmuş ve parlak bant bölümleri; pencere ışığı (IR) açık." };
            w.Environment = new WorldSpec { Name = "Çizgi pisti", Width = 2.2, Depth = 1.5, Walls = false, Friction = 0.9, Track = "none" };
            w.Environment.Sensing = new SensingEnvironment
            {
                AmbientLux = 650, AmbientIr = 0.3, LightElevationDeg = 72, LightAzimuthDeg = 135, FloorReflectance = 0.85, FloorGloss = 0.03,
                Tapes = MixedOval()
            };

            double shaftX = pivot.X, shaftZ = pivot.Z, shaftTip = pivot.Y > 0.005 ? pivot.Y : 0.0185;
            const double r = 0.0325;
            double motorZ = r - shaftZ, plateZ = motorZ + motorHeight;
            double x0 = -0.385, y0 = -0.45;   // sensor bar starts on the bottom straight, heading +X

            var plate = w.AddBody("plate", 0.22, 0.09, 0.003, new WorldPose { X = x0, Y = y0, Z = plateZ }, "AKRİLİK");   // 90 mm: the wheels run clear of the edges
            plate.Name = "Şase";
            plate.Color = "#3E7CC8";
            var ml = w.AddComponent(lib, "motor-tt", new WorldPose { X = x0 - 0.04, Y = y0 + 0.03, Z = motorZ });
            ml.Name = "Sol motor";
            // [es-eksen] on its other face, so its shaft lies in line with the left one's (turned about, it was 45 mm ahead of it, and the car could not turn on the spot)
            var mr = w.AddComponent(lib, "motor-tt", new WorldPose { X = x0 - 0.04, Y = y0 - 0.03, Z = motorZ + 2 * shaftZ, Roll = 180 });
            mr.Name = "Sağ motor";
            var wl = w.AddBody("wheel", 0.065, 0.026, 0.026, new WorldPose { X = ml.Pose.X + shaftX, Y = ml.Pose.Y + shaftTip + 0.015, Z = 0 });
            var wr = w.AddBody("wheel", 0.065, 0.026, 0.026, new WorldPose { X = mr.Pose.X + shaftX, Y = mr.Pose.Y - shaftTip - 0.015, Z = 0 });
            const double ball = 0.016;
            var caster = w.AddBody("sphere", ball, ball, ball, new WorldPose { X = x0 + 0.055, Y = y0, Z = 0 }, "ÇELİK");
            caster.Name = "Sarhoş teker";
            var post = w.AddBody("box", 0.012, 0.012, plateZ - ball * 0.8, new WorldPose { X = x0 + 0.055, Y = y0, Z = ball * 0.8 }, "PLA");
            post.Name = "Teker ayağı";

            var uno = w.AddComponent(lib, "arduino-uno", new WorldPose { X = x0 - 0.0646, Y = y0 + 0.012, Z = OnPins(plateZ + 0.003) });   // on its standoffs, at the back
            uno.Name = "Arduino Uno";
            uno.Parameters["firmware"] = "builtin:line-follower.hex";
            uno.Parameters["usb"] = "false";
            var drv = w.AddComponent(lib, "drv8833", new WorldPose { X = x0 + 0.045, Y = y0 + 0.035, Z = OnPins(plateZ + 0.003) });
            // Ahead of the Uno (not on top of it), between the wheels' tracks: the pack's weight rides on the caster.
            var bat = w.AddComponent(lib, "bat-2s-lipo", new WorldPose { X = x0 + 0.0575, Y = y0 - 0.012, Z = plateZ + 0.003 });
            bat.Name = "LiPo 2S";
            var bar = w.AddComponent(lib, "line-5ch-module", new WorldPose { X = x0 + 0.085, Y = y0, Z = 0.006 });
            bar.Name = "Çizgi sensörü (6 mm)";

            foreach (var o in new[] { ml, mr, post, caster, uno, drv, bat, bar }) w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = o.Id, ObjectB = plate.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wl.Id, ObjectB = ml.Id, PortB = "shaft" });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wr.Id, ObjectB = mr.Id, PortB = "shaft" });

            // Power: LiPo → Uno VIN and DRV8833 VM, common ground.
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = uno.Id, Pin = "VIN" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = uno.Id, Pin = "GND1" }, 22, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = drv.Id, Pin = "VM" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = drv.Id, Pin = "GND" }, 22, "#1F1F23");
            // Motors (the right one is mirrored, so its leads are swapped to drive forward).
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "D5" }, new CableEnd { ObjectId = drv.Id, Pin = "AIN1" }, 26, "#F2A33B");
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "D9" }, new CableEnd { ObjectId = drv.Id, Pin = "AIN2" }, 26, "#F2D04B");
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "D6" }, new CableEnd { ObjectId = drv.Id, Pin = "BIN1" }, 26, "#3CD064");
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "D10" }, new CableEnd { ObjectId = drv.Id, Pin = "BIN2" }, 26, "#3E7CC8");
            w.Connect(new CableEnd { ObjectId = drv.Id, Pin = "AOUT1" }, new CableEnd { ObjectId = ml.Id, Pin = "A" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = drv.Id, Pin = "AOUT2" }, new CableEnd { ObjectId = ml.Id, Pin = "B" }, 22, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = drv.Id, Pin = "BOUT1" }, new CableEnd { ObjectId = mr.Id, Pin = "B" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = drv.Id, Pin = "BOUT2" }, new CableEnd { ObjectId = mr.Id, Pin = "A" }, 22, "#1F1F23");
            // Sensor: 5 V from the Uno, OUT1 (left) … OUT5 (right) → A0 … A4.
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "5V" }, new CableEnd { ObjectId = bar.Id, Pin = "VCC" }, 26, "#E5484D");
            w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "GND2" }, new CableEnd { ObjectId = bar.Id, Pin = "GND" }, 26, "#1F1F23");
            for (int i = 1; i <= 5; i++)
                w.Connect(new CableEnd { ObjectId = bar.Id, Pin = "OUT" + i }, new CableEnd { ObjectId = uno.Id, Pin = "A" + (i - 1) }, 26, "#F2A33B");
            // The bar hangs on two posts under the plate (it stood in the air, fixed to nothing that touched it).
            const double barTop = 0.006 + 0.0086;
            foreach (double side in new[] { 0.030, -0.030 })
            {
                var leg = w.AddBody("box", 0.006, 0.006, plateZ - barTop, new WorldPose { X = x0 + 0.085, Y = y0 + side, Z = barTop }, "PLA");
                leg.Name = side > 0 ? "Sensör ayağı (sol)" : "Sensör ayağı (sağ)";
                w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = leg.Id, ObjectB = plate.Id });
            }

            return w;
        }

        /// <summary>"camera-line": an ESP32 reading a downward-looking OV2640 over the mixed track (esp_camera.h, grayscale QQVGA).</summary>
        public static WorldDocument CameraLine(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "ESP32 kamera ile bant", Description = "OV2640 bandı yukarıdan görür; ESP32 çizimi kareleri esp_camera.h ile okur." };
            w.Environment = new WorldSpec { Name = "Çizgi pisti", Width = 2.2, Depth = 1.5, Walls = false, Track = "none" };
            w.Environment.Sensing = new SensingEnvironment { AmbientLux = 400, AmbientIr = 0, FloorReflectance = 0.85, Tapes = MixedOval() };
            // beside the tape and looking along it: it runs up the picture, a dark column as the sketch looks for
            var stand = w.AddBody("box", 0.04, 0.04, 0.22, new WorldPose { X = 0.2, Y = -0.485 }, "AHŞAP");
            stand.Name = "Kamera direği";
            stand.IsStatic = true;
            var cam = w.AddComponent(lib, "cam-ov2640", new WorldPose { X = 0.22, Y = -0.485, Z = 0.22, Pitch = 50 });
            cam.Name = "OV2640 (aşağı bakıyor)";
            cam.IsStatic = true;
            cam.Parameters["framesize"] = "QQVGA";
            cam.Parameters["format"] = "GRAYSCALE";
            var esp = w.AddComponent(lib, "esp32-devkit-v1", new WorldPose { X = 0.2, Y = -0.6 });
            esp.Name = "ESP32";
            esp.Parameters["firmware"] = "builtin:esp32-camera-line.ino";
            cam.Parameters["host"] = esp.Id;
            w.Connect(new CableEnd { ObjectId = esp.Id, Pin = "3V3" }, new CableEnd { ObjectId = cam.Id, Pin = "VCC" }, 26, "#E5484D");
            w.Connect(new CableEnd { ObjectId = esp.Id, Pin = "GND1" }, new CableEnd { ObjectId = cam.Id, Pin = "GND" }, 26, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = esp.Id, Pin = "IO26" }, new CableEnd { ObjectId = cam.Id, Pin = "SDA" }, 26, "#3E7CC8");
            w.Connect(new CableEnd { ObjectId = esp.Id, Pin = "IO27" }, new CableEnd { ObjectId = cam.Id, Pin = "SCL" }, 26, "#F2D04B");
            return w;
        }

        /// <summary>
        /// "sensor-rover": a rover in a walled room with an OV2640 camera, an A1-class LiDAR, GPS, MPU-6050, HMC5883L and two
        /// encoder motors; one motor runs through a 10 Ω resistor so the rover drives in a circle.
        /// </summary>
        public static WorldDocument SensorRover(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Sensör gezgini", Description = "Kamera, LiDAR, GPS, IMU, pusula ve enkoderler aynı anda." };
            w.Environment = new WorldSpec { Name = "Oda", Width = 3.0, Depth = 2.4, Walls = true, WallHeight = 0.4, Friction = 0.9, Track = "none" };
            w.Environment.Sensing = new SensingEnvironment { AmbientLux = 300, FloorReflectance = 0.45, FloorGloss = 0.04, Sky = "open" };
            w.Environment.Obstacles.Add(new WorldObstacle { X = 0.9, Y = 0.55, SizeX = 0.3, SizeY = 0.3, Height = 0.25 });
            w.Environment.Obstacles.Add(new WorldObstacle { X = -0.8, Y = -0.6, SizeX = 0.5, SizeY = 0.2, Height = 0.18 });
            w.Environment.Obstacles.Add(new WorldObstacle { X = -1.0, Y = 0.7, SizeX = 0.2, SizeY = 0.4, Height = 0.3 });

            // JGA25 encoder motors: Ø25 mm, shaft 12.5 mm above the motor base → 65 mm wheels touch the floor.
            const double r = 0.0325, shaftZ = 0.0125, motorH = 0.025;
            double motorZ = r - shaftZ, plateZ = motorZ + motorH;
            // 150 mm wide: the wheels on the shafts start 4.5 mm past its edges (at 160 mm they rubbed it and the drive bound).
            var plate = w.AddBody("plate", 0.24, 0.15, 0.004, new WorldPose { X = 0, Y = -0.35, Z = plateZ }, "ALÜMİNYUM");
            plate.Name = "Gezgin şasesi";
            var ml = w.AddComponent(lib, "motor-jga25-encoder", new WorldPose { X = -0.05, Y = -0.35 + 0.07, Z = motorZ });
            ml.Name = "Sol enkoderli motor";
            var mr = w.AddComponent(lib, "motor-jga25-encoder", new WorldPose { X = -0.05, Y = -0.35 - 0.07, Z = motorZ, Yaw = 180 });
            mr.Name = "Sağ enkoderli motor";
            var wl = w.AddBody("wheel", 0.065, 0.026, 0.026, new WorldPose { X = -0.05, Y = ml.Pose.Y + 0.0095 + 0.013, Z = 0 });
            var wr = w.AddBody("wheel", 0.065, 0.026, 0.026, new WorldPose { X = -0.05, Y = mr.Pose.Y - 0.0095 - 0.013, Z = 0 });
            const double ball = 0.02;
            var caster = w.AddBody("sphere", ball, ball, ball, new WorldPose { X = 0.09, Y = -0.35, Z = 0 }, "ÇELİK");
            var post = w.AddBody("box", 0.014, 0.014, plateZ - ball * 0.8, new WorldPose { X = 0.09, Y = -0.35, Z = ball * 0.8 }, "PLA");

            double top = plateZ + 0.004;
            var uno = w.AddComponent(lib, "arduino-uno", new WorldPose { X = -0.07, Y = -0.35, Z = OnPins(top) });
            uno.Name = "Güç dağıtımı (Uno, USB)";
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = 0.03, Y = -0.35 - 0.05, Z = top });
            var res = w.AddComponent(lib, "res-10R-2W", new WorldPose { X = 0.03, Y = -0.35 + 0.06, Z = OnPins(top) });   // standing on its leads
            // A 20 mm post in the free strip between the Uno, the battery and the resistor lifts the scanner above them all.
            var lidar = w.AddComponent(lib, "lidar-a1", new WorldPose { X = 0.0, Y = -0.32, Z = top + 0.03 });
            lidar.Name = "2D LiDAR";
            var lidarMast = w.AddBody("box", 0.02, 0.02, 0.03, new WorldPose { X = 0.0, Y = -0.32, Z = top }, "PLA");
            lidarMast.Name = "LiDAR ayağı";
            var cam = w.AddComponent(lib, "cam-ov2640", new WorldPose { X = 0.11, Y = -0.35, Z = top });
            cam.Name = "Ön kamera";
            cam.Parameters["framesize"] = "QVGA";
            cam.Parameters["format"] = "RGB565";
            var gps = w.AddComponent(lib, "gps-neo6m", new WorldPose { X = -0.1, Y = -0.35 + 0.06, Z = top });
            var imu = w.AddComponent(lib, "gy-521", new WorldPose { X = -0.1, Y = -0.35 - 0.06, Z = OnPins(top) });
            imu.Name = "IMU";
            var mag = w.AddComponent(lib, "gy-271", new WorldPose { X = 0.06, Y = -0.35 + 0.06, Z = top });
            mag.Name = "Pusula";
            // The scanner's own 5 V from the battery: it needs 4.9 V, more than is left of the USB's on an Uno that feeds all of these.
            var five = w.AddComponent(lib, "mp1584-module", new WorldPose { X = -0.045, Y = -0.35 - 0.063, Z = OnPins(top) });
            five.Name = "LiDAR beslemesi (5 V)";

            foreach (var o in new[] { ml, mr, caster, post, uno, bat, res, lidarMast, cam, gps, imu, mag, five }) w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = o.Id, ObjectB = plate.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = lidar.Id, ObjectB = lidarMast.Id });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wl.Id, ObjectB = ml.Id, PortB = "shaft" });
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = wr.Id, ObjectB = mr.Id, PortB = "shaft" });

            // Motors from the battery; the right one through 10 Ω (slower → the rover circles).
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = ml.Id, Pin = "M1" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = ml.Id, Pin = "M2" }, 22, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = mr.Id, Pin = "M2" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = mr.Id, Pin = "M1" }, 22, "#1F1F23");
            // Sensor rails from the Uno (USB powered).
            void Power(WorldObject o, string vcc, string rail)
            {
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = rail }, new CableEnd { ObjectId = o.Id, Pin = vcc }, 26, "#E5484D");
                w.Connect(new CableEnd { ObjectId = uno.Id, Pin = "GND2" }, new CableEnd { ObjectId = o.Id, Pin = "GND" }, 26, "#1F1F23");
            }

            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = five.Id, Pin = "IN+" }, 22, "#E5484D");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = five.Id, Pin = "IN-" }, 22, "#1F1F23");
            w.Connect(new CableEnd { ObjectId = five.Id, Pin = "OUT+" }, new CableEnd { ObjectId = lidar.Id, Pin = "VCC" }, 26, "#E5484D");
            w.Connect(new CableEnd { ObjectId = five.Id, Pin = "OUT-" }, new CableEnd { ObjectId = lidar.Id, Pin = "GND" }, 26, "#1F1F23");
            Power(gps, "VCC", "5V");
            Power(imu, "VCC", "5V");
            Power(mag, "VCC", "5V");
            Power(cam, "VCC", "3V3");
            Power(ml, "VCC", "5V");
            Power(mr, "VCC", "5V");
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = uno.Id, Pin = "GND3" }, 22, "#1F1F23");

            // Things to look at.
            var red = w.AddBody("box", 0.12, 0.12, 0.12, new WorldPose { X = 0.75, Y = -0.35 }, "PLA");
            red.Color = "#E5484D";
            red.Name = "Kırmızı kutu";
            var yellow = w.AddBody("cylinder", 0.1, 0.1, 0.2, new WorldPose { X = 0.5, Y = 0.3 }, "PLA");
            yellow.Color = "#F2D04B";
            yellow.Name = "Sarı silindir";
            var green = w.AddBody("box", 0.08, 0.2, 0.08, new WorldPose { X = -0.4, Y = 0.4 }, "PLA");
            green.Color = "#3CD064";
            green.Name = "Yeşil blok";
            return w;
        }

        /// <summary>"wind-lab": turbulent wind, a fan blowing a ping-pong ball, a conveyor zone, a plate held by an expression and a magnet.</summary>
        public static WorldDocument WindLab()
        {
            var w = new WorldDocument { Title = "Rüzgâr ve kuvvet alanları" };
            w.Environment.Width = 3;
            w.Environment.Depth = 2;
            var s = w.Sdk;
            s.Wind.Speed = 3;
            s.Wind.DirectionDeg = 30;
            s.Wind.Turbulence = "dryden";
            s.Wind.Intensity = 0.6;
            s.Wind.LengthScale = 8;
            s.Wind.Gusts = true;
            s.Wind.GustAmplitude = 2.5;
            s.Wind.GustInterval = 5;

            // A desk fan blows a ping-pong ball across the floor.
            var ball = w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { X = -0.9, Y = 0.5 });
            ball.Name = "Pinpon topu";
            ball.MassKg = 0.0027;
            s.Fields.Add(new ForceFieldSpec { Id = s.NextId("F"), Name = "Masa fanı", Kind = "fan", X = -0.75, Y = 0.5, Z = 0.1, SizeX = 0.9, SizeY = 0.3, SizeZ = 0.2, Strength = 6 });

            // A conveyor zone carries a parcel.
            var parcel = w.AddBody("box", 0.08, 0.08, 0.06, new WorldPose { X = -0.65, Y = -0.5 }, "AHŞAP");
            parcel.Name = "Koli";
            s.Fields.Add(new ForceFieldSpec { Id = s.NextId("F"), Name = "Konveyör", Kind = "conveyor", X = 0, Y = -0.5, Z = 0.05, SizeX = 1.6, SizeY = 0.2, SizeZ = 0.15, Strength = 0.25 });

            // An expression holds a plate at 30 cm (a PD height controller written as a force law).
            var plate = w.AddBody("box", 0.12, 0.12, 0.01, new WorldPose { X = 0.45, Y = 0.45 });
            plate.Name = "Süzülen plaka";
            s.Behaviors.Add(new BehaviorAttachment
            {
                Id = s.NextId("B"), ObjectId = plate.Id, Name = "Yükseklik tutucu",
                Expression = "# yükseklik PD denetleyicisi\nF.z = m*g + k*(0.3 - z) - c*vz",
                Parameters = { ["k"] = "3", ["c"] = "0.6" }
            });

            // A fixed magnet pulls a steel ball (built-in behaviour).
            var magnet = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { X = 0.95, Y = -0.4 }, "ÇELİK");
            magnet.Name = "Mıknatıs";
            magnet.IsStatic = true;
            var steel = w.AddBody("sphere", 0.02, 0.02, 0.02, new WorldPose { X = 1.05, Y = -0.4 }, "ÇELİK");
            steel.Name = "Çelik bilye";
            s.Behaviors.Add(new BehaviorAttachment
            {
                Id = s.NextId("B"), ObjectId = steel.Id, Type = "builtin:RobotTwin.CoreSim.Sdk.Builtins.MagneticAttraction",
                Parameters = { ["Target"] = magnet.Id, ["Strength"] = "2", ["Exponent"] = "2", ["Range"] = "0.4" }
            });
            return w;
        }

        // ================================================================ [terrain] sculpted terrain worlds

        private static int Layer(string id) => TerrainLayers.IndexOf(id);

        /// <summary>Moves every object of a world (and its joint anchors) by (dx, dy).</summary>
        private static void Shift(WorldDocument w, double dx, double dy)
        {
            foreach (var o in w.Objects)
            {
                o.Pose.X += dx;
                o.Pose.Y += dy;
            }

            foreach (var j in w.Joints)
            {
                if (j.AnchorX == 0 && j.AnchorY == 0 && j.AnchorZ == 0) continue;
                j.AnchorX += dx;
                j.AnchorY += dy;
            }
        }

        private static void PaintRect(TerrainMap m, int layer, double x0, double y0, double x1, double y1)
        {
            var (c0, r0, c1, r1) = m.VertexRange(x0, y0, x1, y1);
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                double x = m.VertexX(c), y = m.VertexY(r);
                if (x < x0 - 1e-9 || x > x1 + 1e-9 || y < y0 - 1e-9 || y > y1 + 1e-9) continue;
                m.PaintVertex(m.Index(c, r), layer, 1);
            }

            m.NotifyChanged(c0, r0, c1, r1, false, true);
        }

        private static WorldObject Prop(WorldDocument w, string id, double x, double y, double yaw = 0, Vec3? size = null, bool align = false, string? name = null)
        {
            var o = WorldBuilding.AddProp(w, id, x, y, yaw, align, size);
            if (name != null) o.Name = w.UniqueName(name);
            return o;
        }

        private static double Smooth01(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

        /// <summary>
        /// "arazi-parkuru": a 10 × 6 m outdoor course on grass with rolling ground and two hills; an asphalt road with two
        /// speed bumps and a kerb, a gravel bed across the road, mud with a puddle, a sand pit, a wooden ramp, stairs, cones,
        /// rocks, trees and bushes. The car (<paramref name="car"/>) stands on the flat start of the road, facing +x.
        /// </summary>
        public static WorldDocument Parkour(Func<WorldDocument> car)
        {
            var w = car();
            w.Title = "Arazi parkuru";
            w.Description = "Engebeli dış mekân test parkuru: asfalt yol, hız kesiciler, çakıl, çamur, kum, rampa.";
            w.Environment.Name = "Arazi parkuru";
            w.Environment.Width = 10;
            w.Environment.Depth = 6;
            w.Environment.Walls = false;
            Shift(w, -3.7, 0);

            var m = new TerrainMap(10, 6, 0.04, 0, 0, "grass");
            m.Fill((x, y) =>
            {
                double rolling = 0.05 * (TerrainSculpt.Fbm(x * 0.45 + 3.1, y * 0.45 - 1.7, 4) + 0.2);
                double hill1 = 0.38 * Math.Exp(-((x - 2.6) * (x - 2.6) + (y - 1.9) * (y - 1.9)) / (2 * 0.8 * 0.8));
                double hill2 = 0.22 * Math.Exp(-((x + 2.4) * (x + 2.4) + (y + 2.0) * (y + 2.0)) / (2 * 0.7 * 0.7));
                double h = rolling + hill1 + hill2;
                // The first stretch of the road (the car's start and test strip) is level at z = 0.
                double across = Smooth01((Math.Abs(y) - 0.45) / 0.5);
                double along = Smooth01((x - 0.6) / 0.8);
                double keep = Math.Max(across, along);
                return h * keep;
            });

            var b = new TerrainBrush();
            // Road: straight test strip, then curving down the slope to the right.
            TerrainSculpt.Road(m, new[] { (-4.7, 0.0), (-2.0, 0.0), (0.6, 0.0), (2.2, -0.7), (3.4, -1.9), (4.6, -2.4) }, 0.7, Layer("asphalt"), true);
            // Two speed bumps across the strip (12 mm × 120 mm) and a 30 mm kerb along its left edge.
            TerrainSculpt.Stamp(m, TerrainStamp.SpeedBump, -2.7, 0, 0, 0.012, 0.12, 0.8);
            TerrainSculpt.Stamp(m, TerrainStamp.SpeedBump, -1.7, 0, 0, 0.012, 0.12, 0.8);
            TerrainSculpt.Stamp(m, TerrainStamp.Kerb, -1.4, 0.40, 90, 0.03, 0.06, 1.8);
            // Gravel bed across the road after the bumps.
            b.Radius = 0.5;
            b.Hardness = 0.55;
            b.Layer = Layer("gravel");
            TerrainSculpt.Paint(m, b, -0.5, 0, 1);
            TerrainSculpt.Paint(m, b, -0.1, 0.05, 1);
            TerrainSculpt.Paint(m, b, 2.3, -2.0, 1);
            // Mud with a puddle hollow, a sand pit, packed-dirt track up the hill.
            b.Radius = 0.65;
            b.Layer = Layer("mud");
            TerrainSculpt.Paint(m, b, 1.3, 1.2, 1);
            TerrainSculpt.Stamp(m, TerrainStamp.Pothole, 1.3, 1.2, 0, 0.035, 0.7, 0.7);
            b.Layer = Layer("wet");
            b.Radius = 0.25;
            TerrainSculpt.Paint(m, b, 1.3, 1.2, 1);
            b.Layer = Layer("sand");
            b.Radius = 0.8;
            TerrainSculpt.Paint(m, b, -2.6, 2.0, 1);
            TerrainSculpt.Road(m, new[] { (0.9, 0.4), (1.9, 1.2), (2.6, 1.9) }, 0.45, Layer("dirt"), false);
            // Rougher ground on the far side.
            b.Radius = 1.2;
            b.Hardness = 0.2;
            b.NoiseScale = 0.18;
            TerrainSculpt.Noise(m, b, 3.8, 1.6, 0.04);
            w.Terrain = m;

            // Props.
            Prop(w, "ramp", -1.6, -1.25, 0, null, true, "Rampa");
            Prop(w, "stairs", 0.4, -1.5, 180, null, true);
            Prop(w, "step", -3.0, -1.1, 0, null, true);
            for (int i = 0; i < 5; i++) Prop(w, "cone", -0.2 + i * 0.4, -1.0 + (i % 2) * 0.25);   // slalom beside the road
            Prop(w, "pipe", 3.6, 0.3, 30, null, true);
            Prop(w, "rock", 3.3, -0.6, 20);
            Prop(w, "rock", -3.6, 2.3, 75, new Vec3(0.45, 0.35, 0.25));
            Prop(w, "rock", 0.2, 2.3, 140, new Vec3(0.2, 0.18, 0.12));
            Prop(w, "box", -4.3, -0.9, 10);
            Prop(w, "box", 4.3, -0.9, -15);
            foreach (var (x, y) in new[] { (-4.4, 2.5), (4.4, 2.6), (-0.6, 2.6), (4.5, -2.6), (-4.5, -2.6) }) Prop(w, "tree", x, y, x * 40);
            foreach (var (x, y) in new[] { (-3.2, 1.2), (3.0, 2.7), (-1.0, -2.6), (2.0, 2.6), (-4.6, 0.9) }) Prop(w, "bush", x, y, y * 30);
            return w;
        }

        /// <summary>
        /// [e-toprak] "toprak-alani": a 7 × 3 m flat field across which the car (<paramref name="car"/>) drives through dry sand,
        /// damp sand and clay, side by side in strips: it sinks, slips and leaves a rut in each as the soil says (dry sand the
        /// deepest, damp sand firmer, clay between); a heap of dry sand beside the strips stands at its angle of repose and
        /// gives way under a wheel.
        /// </summary>
        public static WorldDocument SoilField(Func<WorldDocument> car)
        {
            var w = car();
            w.Title = "Kum ve toprak";
            w.Description = "Kuru kum, nemli kum ve kil şeritleri; kum yığını.";
            w.Environment.Name = "Kum ve toprak";
            w.Environment.Width = 7;
            w.Environment.Depth = 3;
            w.Environment.Walls = false;
            Shift(w, -2.9, 0);

            var m = new TerrainMap(7, 3, 0.02, 0, 0, "grass");
            PaintRect(m, Layer("sand"), -1.6, -1.0, -0.4, 1.0);
            PaintRect(m, Layer("wet-sand"), -0.2, -1.0, 1.0, 1.0);
            PaintRect(m, Layer("clay"), 1.2, -1.0, 2.4, 1.0);
            // a heap of dry sand beside the strips, at its repose (34°): 0.25 m high over a 0.37 m radius
            var b = new TerrainBrush { Radius = 0.37, Hardness = 0.15, Layer = Layer("sand") };
            TerrainSculpt.Stamp(m, TerrainStamp.Bump, -1.0, 1.3, 0, 0.25, 0.74, 0.74);
            TerrainSculpt.Paint(m, b, -1.0, 1.3, 1);
            w.Terrain = m;

            Prop(w, "cone", -1.7, -1.15);
            Prop(w, "cone", 2.5, -1.15);
            Prop(w, "cone", -1.7, 1.15);
            Prop(w, "cone", 2.5, 1.15);
            return w;
        }

        /// <summary>
        /// "kapali-atolye": a 6 × 4 m indoor floor of tiles with two rubber mats, a carpet, a concrete strip at the door and a
        /// wet spill; walls, a ramp, a step, stairs and boxes. The car (<paramref name="car"/>) stands on the tiles facing the
        /// first mat.
        /// </summary>
        public static WorldDocument Workshop(Func<WorldDocument> car)
        {
            var w = car();
            w.Title = "Kapalı atölye";
            w.Description = "Düz fayans zemin; kauçuk paspas, halı, beton ve ıslak zemin bölgeleri.";
            w.Environment.Name = "Kapalı atölye";
            w.Environment.Width = 6;
            w.Environment.Depth = 4;
            w.Environment.Walls = false;
            Shift(w, -2.0, -0.6);

            var m = new TerrainMap(6, 4, 0.05, 0, 0, "tile");
            PaintRect(m, Layer("rubbermat"), -1.2, -1.2, 0.0, 0.0);
            PaintRect(m, Layer("rubbermat"), 1.4, 0.6, 2.6, 1.6);
            PaintRect(m, Layer("carpet"), -2.8, 0.5, -1.0, 1.8);
            PaintRect(m, Layer("concrete"), 2.7, -1.95, 2.95, 1.95);
            var b = new TerrainBrush { Radius = 0.35, Hardness = 0.3, Layer = Layer("wet") };
            TerrainSculpt.Paint(m, b, 0.9, -1.2, 1);
            TerrainSculpt.Paint(m, b, 1.15, -1.0, 0.7);
            w.Terrain = m;

            Prop(w, "wall", 0, 2.03, 0, new Vec3(6, 0.06, 0.4), name: "Duvar");
            Prop(w, "wall", 0, -2.03, 0, new Vec3(6, 0.06, 0.4), name: "Duvar");
            Prop(w, "wall", -3.03, 0, 90, new Vec3(4.1, 0.06, 0.4), name: "Duvar");
            Prop(w, "wall", 3.03, 1.4, 90, new Vec3(1.3, 0.06, 0.4), name: "Duvar");
            Prop(w, "wall", 3.03, -1.4, 90, new Vec3(1.3, 0.06, 0.4), name: "Duvar");
            Prop(w, "ramp", 0.7, 0.6, 0, new Vec3(0.5, 0.35, 0.06));
            Prop(w, "step", 1.5, 0.0, 0, new Vec3(0.3, 0.3, 0.02));
            Prop(w, "stairs", -0.3, 1.5, 90);
            Prop(w, "box", -2.6, -1.6, 15);
            Prop(w, "box", -2.0, -1.6, -5);   // side by side with a gap, not inside each other
            Prop(w, "box", 2.5, 1.85, 0, new Vec3(0.4, 0.25, 0.3), name: "Raf kutusu");
            for (int i = 0; i < 4; i++) Prop(w, "cone", -0.8 + i * 0.35, -1.6);
            return w;
        }
    }
}
