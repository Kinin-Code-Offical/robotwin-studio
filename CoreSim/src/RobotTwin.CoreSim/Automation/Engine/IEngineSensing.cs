using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[per-surec] What an app reads of a run's sensors, draws for its cameras and hears of it (<see cref="IEngine.Sensing"/>). A reading is published whole and never changed after.</summary>
    public interface IEngineSensing
    {
        /// <summary>The latest reading of every sensor.</summary>
        IReadOnlyList<SensorReading> Readings { get; }

        SensorReading? Of(string objectId);

        /// <summary>The light of the room as it is dimmed (lx).</summary>
        double RoomLux { get; }

        /// <summary>While on, every reading is kept until it is taken, a camera's pictures left out.</summary>
        bool Keeps { get; set; }

        IReadOnlyList<SensorReading> TakeKept();

        // ---------------------------------------------------------------- cameras

        IReadOnlyList<CameraView> Cameras { get; }

        /// <summary>Whether a camera makes a picture now: the run waits for it.</summary>
        bool PictureDue { get; }

        /// <summary>The pictures the cameras make now; <paramref name="all"/>: one of every camera that has power, due or not.</summary>
        IReadOnlyList<CameraShot> DuePictures(bool all = false);

        /// <summary>Gives a camera the picture asked for, drawn: BGRA pixels, row by row.</summary>
        void Submit(CameraShot shot, byte[] bgra);

        // ---------------------------------------------------------------- sound

        IReadOnlyList<SoundReading> Sounds { get; }

        /// <summary>The impacts that ring, struck after a time (s).</summary>
        IReadOnlyList<RingReading> RingsAfter(double time);
    }

    /// <summary>A camera as it stands: its lens and what it looks along (world), its picture's size and how wide it sees (°).</summary>
    public sealed record CameraView(string Id, Vec3 Eye, Vec3 Forward, Vec3 Up, int Width, int Height, double HorizontalFovDeg, double VerticalFovDeg);

    /// <summary>A picture a camera makes at a moment (s), and how the camera turns meanwhile.</summary>
    public sealed record CameraShot(double Time, CameraView View, CameraMotion Motion);

    /// <summary>A source of sound: what it is (motor, propeller …), where, and its tones one metre away.</summary>
    public sealed record SoundReading(string Key, string ObjectId, string Kind, Vec3 At, IReadOnlyList<SoundTone> Tones, double Pascal);

    /// <summary>An impact's ring: when it was struck (s), how loud it was one metre away then (Pa), its tone and how fast it dies away (s).</summary>
    public sealed record RingReading(double Time, Vec3 At, double Pascal, double Hz, double Decay);
}
