using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>The underwater robot's tank: its water level (m).</summary>
        public const double RovWaterLevel = 0.16;

        /// <summary>
        /// [d20-16] A small underwater vehicle in a tank of water, held at its depth and upright as real ones are: a sealed
        /// 100 × 50 × 30 mm hull, a steel keel under it and a slim foam fin over it whose top stands out of the water. An 8520
        /// motor with a 55 mm propeller at its bow pulls it from 3.5 mm off its middle, so it goes round and round in the
        /// middle of the tank on its 1S LiPo. The tank's water is open water (Sandbox/WorldPhysics.Water.cs): buoyancy, drag and
        /// the water it carries, at the speed of a world without particles; the propeller works on the water's density and loads
        /// its motor down.
        /// </summary>
        public static WorldDocument UnderwaterRov(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Su altı aracı" };
            w.Environment.AmbientC = 20;
            const double tl = 0.60, tb = 0.54, wall = 0.005;
            var tank = w.AddBody("box", tl, tb, 0.19, new WorldPose(), "CAM");
            tank.Name = "Tank";
            tank.IsStatic = true;
            tank.Parameters["shell"] = "true";
            tank.Parameters["wall"] = "0.005";
            var water = w.AddBody("box", tl - 2 * wall, tb - 2 * wall, RovWaterLevel - wall, new WorldPose { Z = wall }, "PLA");
            water.Name = "Su";
            water.Parameters["water"] = "water";   // open water: its buoyancy and drag on the vehicle, no particles to step

            const double x = -0.184, y = -0.164, z = 0.075;   // the hull's middle and its underside: its circle ends up in the tank's middle
            const double hl = 0.10, hb = 0.05, hh = 0.03;
            const double aside = 0.0035;
            var hull = w.AddBody("box", hl, hb, hh, new WorldPose { X = x, Y = y, Z = z }, "PLA");
            hull.Name = "Gövde";
            hull.MassKg = 0.115;
            hull.Color = "#F2C230";
            void Fix(WorldObject part) => w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = part.Id, ObjectB = hull.Id });

            var keel = w.AddBody("box", 0.08, 0.016, 0.006, new WorldPose { X = x + 0.0015, Y = y, Z = z - 0.006 }, "ÇELİK");   // a hair forward: the cell lies aft of the float
            keel.Name = "Omurga";
            Fix(keel);
            var fin = w.AddBody("box", 0.05, 0.010, 0.065, new WorldPose { X = x, Y = y, Z = z + hh }, "PLA");
            fin.Name = "Şamandıra";
            fin.MassKg = 0.002;   // foam, 60 kg/m³
            fin.Color = "#E8743B";
            Fix(fin);
            // the thruster at the bow, its shaft forward: the propeller pulls the hull along +X
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { X = x + hl / 2 + 0.006, Y = y - aside, Z = z + hh / 2 - 0.006, Pitch = 90 });
            motor.Name = "Motor";
            Fix(motor);
            var g = new ApproximateGeometry(w, lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            var cell = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = x - 0.0455, Y = y, Z = z + hh, Yaw = 180 });   // its leads aft, clear of the float
            cell.Name = "Pil";
            Fix(cell);
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 26);
            return w;
        }
    }
}
