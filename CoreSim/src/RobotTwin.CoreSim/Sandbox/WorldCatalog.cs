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
    /// detailed model's numbers the app reads, as the car always was. Since 0.12 every template of the app is built here
    /// (api-sablon); <see cref="AppOnly"/> is empty.
    /// </summary>
    public static class WorldCatalog
    {
        // The detailed TT motor's mount (its gearbox height, the shaft's x, z and tip) as the app reads it from the model.
        private const double TtHeight = 0.0224, TtShaftX = -0.0227, TtShaftZ = 0.0112, TtShaftTip = 0.0184;

        private static readonly (string Name, Func<PartLibrary, WorldDocument> Build)[] Worlds =
        {
            ("empty", _ => WorldDocument.Empty("Atölye")),   // [d12-6] the empty workshop, to build a world on through the API
            ("two-boards", WorldExamples.TwoBoards),   // [api-sablon] the rest of the app's templates, in its order
            ("servo-arm", WorldExamples.ServoArm),
            ("z-axis", lib => WorldExamples.ZAxis(lib)),
            ("displays", WorldExamples.Displays),
            ("car", WorldExamples.CarDetailed),
            ("sonar", WorldExamples.Sonar),
            ("motor-wheel", lib => WorldExamples.MotorWheel(lib)),
            ("production-line", _ => FactoryCell.Line()),   // [d9-11]
            ("factory-cell", _ => FactoryCell.Build()),
            ("scara-cell", _ => FactoryCell.Scara()),
            ("prop-stand", lib => WorldExamples.PropStand(lib)),
            ("mini-drone", lib => WorldExamples.MiniDrone(lib)),
            ("esp32-quad", lib => WorldExamples.Quad(lib)),
            ("shell-box", WorldExamples.ShellBox),
            ("motor-glider", lib => WorldExamples.MotorGlider(lib)),
            ("glider", WorldExamples.Glider),
            ("mecanum", lib => WorldExamples.Mecanum(lib)),
            ("cloth", WorldExamples.Cloth),   // [basliksiz-render-kumas] the app's own, now built by the core
            ("lake", WorldExamples.Lake),
            ("lights", WorldExamples.Lights),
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
            ("su-alti-robotu", WorldExamples.UnderwaterRov),   // [d20-16]
            ("kizaran-tel", WorldExamples.GlowingWire),   // [tel-isinma]
            ("line-follower", lib => WorldExamples.LineFollower(lib)),
            ("sensor-rover", WorldExamples.SensorRover),
            ("camera-line", WorldExamples.CameraLine),
            ("wind-lab", _ => WorldExamples.WindLab()),
            // the courses with the car one drives (its controller, the on-screen pad's W/S and A/D): the plain car's motors on
            // its battery only went straight and left the course in 13 s
            ("arazi-parkuru", lib => WorldExamples.Parkour(() => WorldExamples.GamepadCar(lib, TtHeight, TtShaftX, TtShaftZ, TtShaftTip))),
            ("kapali-atolye", lib => WorldExamples.Workshop(() => WorldExamples.GamepadCar(lib, TtHeight, TtShaftX, TtShaftZ, TtShaftTip))),
            ("toprak-alani", lib => WorldExamples.SoilField(() => WorldExamples.GamepadCar(lib, TtHeight, TtShaftX, TtShaftZ, TtShaftTip))),   // [e-toprak]
        };

        /// <summary>The app's templates the core cannot build yet: none since 0.12 (api-sablon); kept for the API's message.</summary>
        public static IReadOnlyList<string> AppOnly { get; } = Array.Empty<string>();

        /// <summary>Every world the core builds by name, in the app's order.</summary>
        public static IReadOnlyList<string> Names { get; } = Worlds.Select(w => w.Name).ToArray();

        private static readonly Dictionary<string, string[]> Expected = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["kizaran-tel"] = new[] { EventCodes.WireMelted },   // the thin lead glows and melts through: what it is built to show
        };

        /// <summary>
        /// [ornek-arizasiz] The failures a ready-made world is built to show, by their event codes; none for the others, and any
        /// other failure in their first seconds is a fault of the world or the engine (ExamplesRunCleanTests runs them all).
        /// </summary>
        public static IReadOnlyList<string> ExpectedFaults(string name) => Expected.TryGetValue(name, out var codes) ? codes : Array.Empty<string>();

        /// <summary>The world named <paramref name="name"/> (case does not matter), or null when the core does not build it.</summary>
        public static WorldDocument? Build(string name, PartLibrary lib)
        {
            foreach (var (n, build) in Worlds)
            {
                if (!string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) continue;
                using (Design.Schematic.NamedUids("ornek/" + n)) return build(lib);   // [ayni-ozet]
            }

            return null;
        }
    }
}
