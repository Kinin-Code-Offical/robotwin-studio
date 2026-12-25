using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[esp-kamera] A world's camera modules, drawn for the sketches that read them (<see cref="RunnerCameras"/>).</summary>
    public sealed partial class WorldRunner : ICameraCarrier
    {
        private RunnerCameras? _pictures;

        internal RunnerCameras Pictures => _pictures ??= new RunnerCameras(this, this);

        /// <summary>The frames drawn for the sketches so far.</summary>
        public long CameraFrames => _pictures?.Frames ?? 0;

        IReadOnlyList<CameraUnit> ICameraCarrier.Cameras => Sensing?.Cameras ?? Array.Empty<CameraUnit>();

        CameraUnit? ICameraCarrier.CameraFor(string board) => Sensing?.CameraFor(board);

        (Vec3 Eye, Quat Turned) ICameraCarrier.LensOf(CameraUnit camera)
        {
            Physics?.WaitBodies();   // [yan-yana] the picture is of this moment
            var (eye, _, _, q) = Sensing!.CameraFrame(camera);
            return (eye, q);
        }

        void ICameraCarrier.Take(CameraUnit camera, byte[] bgra, double time) =>
            Sensing!.Submit(camera, bgra, camera.Width, camera.Height, time, Sensing.TurnOf(camera));

        string? ICameraCarrier.CarrierOf(CameraUnit camera) => null;
    }
}
