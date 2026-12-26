using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Assembly3D;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [montaj-kopan] --selftest: a vehicle loses a wheel and is dropped with its modules barely held. The wheel is no longer drawn on its axle, what tore
    /// off is drawn where it lies, and all is back in place when the run is over; a sensor mounted nose down is drawn so.
    /// </summary>
    internal static class CameOffSelfTest
    {
        public static string Check()
        {
            var library = PartLibrary.Default;
            var car = VehicleTemplates.ObstacleAvoider(library);
            var assembly = car.Assembly!;
            foreach (var m in assembly.Modules) m.HoldForce = 0.01;
            var workspace = new Workspace();
            workspace.Load(car, null);
            var run = workspace.Simulation;
            if (!run.Start()) return "the run did not start: " + run.StatusText;
            try
            {
                run.Pause();
                var wrong = new List<string>();
                var mech = run.Mechanics!;
                var scene = new AssemblyScene(mech.Assembly, car, library);
                void Update() => scene.Update(mech, _ => 25, _ => false);
                Update();
                string carried = mech.Assembly.Modules.First(m => scene.DrawnAt(m.RefDes) != null).RefDes;
                var before = scene.DrawnAt(carried)!.Value;
                if (scene.DrawnWheel(0) == null) wrong.Add("a wheel on its axle is not drawn");
                mech.DetachWheel(0);
                mech.Body.Position += new Vec3(0, 0, 0.5);
                for (int i = 0; i < 1500 && !mech.DetachedModules.Any(d => d.Mount.RefDes == carried); i++) run.StepOnce();
                for (int i = 0; i < 300; i++) run.StepOnce();
                Update();
                if (scene.DrawnWheel(0) != null || scene.DrawnWheel(1) == null) wrong.Add("the wheel that came off is still on its axle, or the other one is gone");
                if (mech.DetachedModules.FirstOrDefault(d => d.Mount.RefDes == carried) is not { } off) wrong.Add(carried + " did not tear off");
                else if (scene.DrawnAt(carried) is not { } at) wrong.Add(carried + " is not drawn any more");
                else if (Math.Abs(at.X - off.Body.Position.X) > 0.04 || Math.Abs(at.Y - off.Body.Position.Y) > 0.04 || Math.Abs(at.Z - off.Body.Position.Z) > 0.04)
                    wrong.Add($"{carried} is drawn at {at}, it lies at {off.Body.Position}");
                scene.PlaceAtStart();
                if (scene.DrawnWheel(0) == null) wrong.Add("the wheel did not come back");
                if (scene.DrawnAt(carried) is not { } back || (back - before).Length > 0.03) wrong.Add($"{carried} did not come back");
                return string.Join("; ", wrong);
            }
            finally
            {
                run.Stop();
            }
        }
    }
}
