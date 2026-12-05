using System;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[basliksiz-render-kumas] The app's cloth and lake worlds, built by the core so the headless tool loads them too.</summary>
    public static partial class WorldExamples
    {
        /// <summary>[f-acik-su] A lake with waves: a loaded hollow hull and a half-dense buoy riding them (the open water tests' set-ups).</summary>
        public static WorldDocument Lake(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Göl" };
            var lake = w.AddBody("box", 4, 4, 1, new WorldPose(), "PLA");
            lake.Name = "Göl";
            lake.IsStatic = true;
            lake.Parameters[WorldPhysics.WaterKey] = "water";
            lake.Parameters["water.wave"] = "0.04";
            lake.Parameters["water.wavelength"] = "1.5";
            const double l = 0.3, b = 0.15, h = 0.08, wall = 0.003, load = 0.4;
            double hullMass = 1240 * (l * b * h - (l - 2 * wall) * (b - 2 * wall) * (h - wall));
            var hull = w.AddBody("box", l, b, h, new WorldPose { X = -0.6, Z = 1 - (hullMass + load) / (998.2 * l * b) }, "PLA");
            hull.Name = "Kayık";
            hull.Parameters["shell"] = "true";
            hull.Parameters["wall"] = wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            hull.MassKg = hullMass;
            var cargo = w.AddBody("box", 0.06, 0.06, 0.03, new WorldPose { X = -0.6, Z = hull.Pose.Z + wall }, "ÇELİK");
            cargo.Name = "Yük";
            cargo.MassKg = load;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = cargo.Id, ObjectB = hull.Id });
            const double r = 0.06;
            var buoy = w.AddBody("sphere", 2 * r, 2 * r, 2 * r, new WorldPose { X = 0.6, Z = 1 - r }, "PLA");
            buoy.Name = "Şamandıra";
            buoy.MassKg = 0.5 * 998.2 * 4.0 / 3 * Math.PI * r * r * r;
            return w;
        }

        /// <summary>[kumas-zar] A tablecloth over a table and a flag on a pole in the wind (the cloth tests' set-ups).</summary>
        public static WorldDocument Cloth(PartLibrary lib)
        {
            var w = new WorldDocument { Title = "Kumaş" };
            w.Environment.WindX = 6;
            var table = w.AddBody("box", 0.4, 0.4, 0.7, new WorldPose { X = -0.5 }, "AHŞAP");
            table.Name = "Masa";
            table.IsStatic = true;
            var cloth = w.AddBody("box", 0.7, 0.7, 0.0003, new WorldPose { X = -0.5, Z = 0.72 }, "fabric");
            cloth.Name = "Masa örtüsü";
            cloth.MassKg = 0.15 * 0.7 * 0.7;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            var pole = w.AddBody("box", 0.02, 0.02, 1.6, new WorldPose { X = 0.5 }, "AHŞAP");
            pole.Name = "Direk";
            pole.IsStatic = true;
            var flag = w.AddBody("box", 0.3, 0.0003, 0.2, new WorldPose { X = 0.66, Z = 1.35 }, "fabric");
            flag.Name = "Bayrak";
            flag.MassKg = 0.15 * 0.3 * 0.2;
            flag.Parameters[WorldPhysics.ClothKey] = "true";
            flag.Parameters["cloth.pin"] = "edge";
            flag.Parameters["cloth.cells"] = "15";
            w.Joints.Add(new WorldJoint { Id = "hoist", Kind = WorldJointKind.Fixed, ObjectA = flag.Id, ObjectB = pole.Id, AnchorX = 0.51, AnchorZ = 1.45 });
            return w;
        }
    }
}
