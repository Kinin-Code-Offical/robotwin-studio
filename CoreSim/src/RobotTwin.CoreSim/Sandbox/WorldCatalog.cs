using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [api-sablon] The app's ready-made worlds that the core builds by itself, by the same names the app gives them
    /// (Studio Examples/WorldTemplates), so the API and the headless tool open them by name ("world.load {example}",
    /// "--example"). A template whose layout needs a part's 3D model (a motor's shaft read from its mesh) is built with the
    /// detailed model's numbers the app reads, as the car always was; the few still built only in the app are listed in
    /// <see cref="AppOnly"/>.
    /// </summary>
    public static class WorldCatalog
    {
        // The detailed TT motor's mount (its gearbox height, the shaft's x, z and tip) as the app reads it from the model.
        private const double TtHeight = 0.0224, TtShaftX = -0.0227, TtShaftZ = 0.0112, TtShaftTip = 0.0184;

        private static readonly (string Name, Func<PartLibrary, WorldDocument> Build)[] Worlds =
        {
            ("empty", _ => new WorldDocument { Title = "Atölye" }),   // [d12-6] the empty workshop, to build a world on through the API
            ("servo-arm", WorldExamples.ServoArm),
            ("z-axis", lib => WorldExamples.ZAxis(lib)),
            ("car", WorldExamples.CarDetailed),
            ("factory-cell", _ => FactoryCell.Build()),
            ("scara-cell", _ => FactoryCell.Scara()),
            ("production-line", _ => FactoryCell.Line()),   // [d9-11]
            ("esp32-quad", lib => WorldExamples.Quad(lib)),
            ("shell-box", WorldExamples.ShellBox),
            ("motor-glider", lib => WorldExamples.MotorGlider(lib)),
            ("glider", WorldExamples.Glider),
            ("esp32-mdns", WorldExamples.MdnsPair),
            ("esp32-internet", WorldExamples.InternetPair),
            ("hydraulic-press", WorldExamples.HydraulicPress),
            ("esp32-espnow", WorldExamples.EspNowPair),
            ("esp32-neopixel", WorldExamples.NeoPixel),
            ("trafik-isigi", WorldExamples.TrafficLight),
            ("ps5-car", lib => WorldExamples.GamepadCar(lib, TtHeight, TtShaftX, TtShaftZ, TtShaftTip)),
            ("kapali-gezgin", lib => WorldExamples.EnclosedRover(lib, TtHeight, TtShaftX, TtShaftZ, TtShaftTip)),
            ("ps5-plane", WorldExamples.Ps5Plane),
            ("water-rocket", lib => WorldExamples.WaterRocket(lib)),
            ("sugar-motor", lib => WorldExamples.SugarMotorStand(lib)),
            ("solid-rocket", WorldExamples.SolidRocket),
            ("surfaces", WorldExamples.Surfaces),
            ("containers", WorldExamples.Containers),
            ("su-bardagi", WorldExamples.GlassPour),
            ("esnek-govdeler", WorldExamples.FlexShowcase),
            ("buhar-kapak", WorldExamples.SteamLid),
            ("sarkac", WorldExamples.Pendulum),
            ("kagit-dusurme", WorldExamples.PaperDrop),   // [d20-1]
        };

        /// <summary>The app's templates the core cannot build yet: their layout reads a part's 3D model or lives in the app (0.10, api-sablon).</summary>
        public static IReadOnlyList<string> AppOnly { get; } = new[]
        {
            "two-boards", "displays", "sonar", "motor-wheel", "prop-stand", "mini-drone", "mecanum", "lights",
            "line-follower", "sensor-rover", "camera-line", "wind-lab", "arazi-parkuru", "kapali-atolye",
        };

        /// <summary>Every world the core builds by name, in the app's order.</summary>
        public static IReadOnlyList<string> Names { get; } = Worlds.Select(w => w.Name).ToArray();

        /// <summary>The world named <paramref name="name"/> (case does not matter), or null when the core does not build it.</summary>
        public static WorldDocument? Build(string name, PartLibrary lib)
        {
            foreach (var (n, build) in Worlds)
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return build(lib);
            return null;
        }
    }
}
