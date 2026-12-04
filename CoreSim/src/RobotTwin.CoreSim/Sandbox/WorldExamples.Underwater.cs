using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>The underwater robot's tank: its water level (m).</summary>
        public const double RovWaterLevel = 0.095;

        /// <summary>
        /// [d20-16] A small underwater robot (ROV) in a tank of water: a sealed 80 × 50 × 30 mm hull 5 % heavier than
        /// the water it displaces, an 8520 motor with a 55 mm propeller at its bow pulling it forward, a 1S LiPo on its
        /// back. The tank's water is open water (Sandbox/WorldPhysics.Water.cs): buoyancy, drag and the water it carries,
        /// at the speed of a world without particles; the propeller works on the water's density and loads its motor down.
        /// </summary>
        public static WorldDocument UnderwaterRov(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Su altı robotu" };
            w.Environment.AmbientC = 20;
            var tank = w.AddBody("box", 0.40, 0.24, 0.13, new WorldPose(), "CAM");
            tank.Name = "Tank";
            tank.IsStatic = true;
            tank.Parameters["shell"] = "true";
            tank.Parameters["wall"] = "0.005";
            var water = w.AddBody("box", 0.39, 0.23, RovWaterLevel - 0.005, new WorldPose { Z = 0.005 }, "PLA");
            water.Name = "Su";
            water.Parameters["water"] = "water";   // open water: its buoyancy and drag on the robot, no particles to step (37 000 at 6 mm ran twelve times slower than real time)

            // the hull: sealed, its whole volume displaced; with the motor, propeller and cell it weighs 5 % over its water
            const double hl = 0.08, hb = 0.05, hh = 0.03, z = 0.035;
            var hull = w.AddBody("box", hl, hb, hh, new WorldPose { X = -0.08, Z = z }, "PLA");
            hull.Name = "Gövde";
            hull.MassKg = 1.05 * 998.2 * hl * hb * hh - 0.0135;
            hull.Color = "#F2C230";

            // the thruster at the bow, its shaft forward: the propeller pulls the hull along +X
            var motor = w.AddComponent(lib, "motor-8520", new WorldPose { X = -0.08 + hl / 2 + 0.006, Z = z + hh / 2 - 0.006, Pitch = 90 });
            motor.Name = "Motor";
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = motor.Id, ObjectB = hull.Id });
            var g = new ApproximateGeometry(w, lib).GeometryOf(motor);
            var prop = ReadyParts.Add(w, "prop-55-ccw", new WorldPose());
            ReadyParts.AttachToPort(w, prop, motor, "shaft", g.PortPivot, g.PortAxis);
            var cell = w.AddComponent(lib, "bat-1s-lipo-300", new WorldPose { X = -0.09, Z = z + hh });
            cell.Name = "Pil";
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = cell.Id, ObjectB = hull.Id });
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "+" }, new CableEnd { ObjectId = motor.Id, Pin = "A" }, 26);
            w.Connect(new CableEnd { ObjectId = cell.Id, Pin = "-" }, new CableEnd { ObjectId = motor.Id, Pin = "B" }, 26);
            return w;
        }
    }
}
