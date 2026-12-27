using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [robust] What the run does with a world that holds values no part can have: a size, mass or place that is not a number
    /// or is absurdly large (1e308, ∞), a turn of NaN degrees, a joint's NaN anchor or axis. A NaN size or mass threw out of
    /// the build (the inertia's eigenvectors), a NaN anchor or gravity made every joined body's motion NaN, and a 1e308 mass
    /// or size made its own. Each is replaced where the run reads it, by the value a part would have without it, and listed
    /// in <see cref="InputIssues"/>; the world itself is left as it was. The rest of the world runs as it would.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>[robust] The largest part a run takes (m on a side): a kilometre.</summary>
        public const double MaxPartSize = 1e3;

        /// <summary>[robust] The heaviest part a run takes (kg): a million tonnes.</summary>
        public const double MaxPartMass = 1e9;

        /// <summary>The least mass a body is moved with (kg): lighter ones are carried as this. The heat a part holds is its true weight's.</summary>
        internal const double LeastPartMass = 1e-4;

        /// <summary>[robust] How far from the origin a part may stand (m).</summary>
        public const double MaxReach = 1e6;

        private readonly List<string> _issues = new List<string>();
        private readonly List<Told> _issuesTold = new List<Told>();

        /// <summary>
        /// [robust] The values the build had to replace, each once, in the source language: "O2: kütlesi geçersiz (NaN);
        /// otomatik 0,032 kg alındı." What a problems list shows.
        /// </summary>
        public IReadOnlyList<string> InputIssues => _issues;

        /// <summary><see cref="InputIssues"/> in both languages, in the same order.</summary>
        public IReadOnlyList<Told> InputIssuesTold => _issuesTold;

        /// <summary>
        /// [b41-montaj-eksiksiz] The parts made of a material neither the library nor the project knows run as PLA: a block of a
        /// project's own 7000 kg/m³ metal weighed 1.24 kg for 7, and nothing said so.
        /// </summary>
        private void TellUnknownMaterials(WorldDocument world)
        {
            foreach (var g in UnknownMaterials(world))
            {
                string names = string.Join(", ", g.Parts.Take(3).Select(o => o.Name)) + (g.Parts.Count > 3 ? " +" + (g.Parts.Count - 3).ToString(CultureInfo.InvariantCulture) : string.Empty);
                Issue($"'{g.Material}' malzemesi bilinmiyor ({names}); PLA alındı.", $"The material '{g.Material}' is not known ({names}); PLA is used");
            }
        }

        /// <summary>The materials named in a world that no table knows, and the parts made of them.</summary>
        internal static List<(string Material, List<WorldObject> Parts)> UnknownMaterials(WorldDocument world) =>
            world.Objects.Where(o => o.Kind == WorldObjectKind.Body && !string.IsNullOrWhiteSpace(o.Material) && !Mechanics.Materials.IsKnown(o.Material)
                                     && !Analysis.Fem.StructuralMaterial.IsKnown(o.Material) && !IsLiquid(o)
                                     && (world.Materials == null || world.Materials.All(m => !string.Equals(m.Name, o.Material, StringComparison.OrdinalIgnoreCase))))
                .GroupBy(o => o.Material!, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.ToList())).ToList();

        private void Issue(string text, string english)
        {
            if (_issues.Contains(text)) return;
            _issues.Add(text);
            _issuesTold.Add(new Told(text, english));
        }

        private static string Shown(double v) => double.IsNaN(v) ? "NaN" : double.IsInfinity(v) ? (v > 0 ? "∞" : "−∞")
            : v != 0 && (Math.Abs(v) >= 1e6 || Math.Abs(v) < 1e-3) ? v.ToString("0.##e0", CultureInfo.InvariantCulture) : v.ToString("0.###", CultureInfo.InvariantCulture);

        private static bool Finite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

        /// <summary>A part's size as the run takes it: a side that is not a number is the smallest (2 mm), one over a kilometre a kilometre.</summary>
        private Vec3 SaneSize(WorldObject o, Vec3 size)
        {
            double Side(double v, double least) => double.IsNaN(v) ? least : Math.Min(v, MaxPartSize);
            var sane = new Vec3(Side(size.X, 0.002), Side(size.Y, 0.002), Side(size.Z, 0.001));
            if (!sane.Equals(size))
                Issue($"{NameOf(o)}: boyutu geçersiz ({Shown(size.X)} × {Shown(size.Y)} × {Shown(size.Z)} m); {Shown(sane.X)} × {Shown(sane.Y)} × {Shown(sane.Z)} m alındı.",
                    $"{NameOf(o)}: its size is not valid ({Shown(size.X)} x {Shown(size.Y)} x {Shown(size.Z)} m); {Shown(sane.X)} x {Shown(sane.Y)} x {Shown(sane.Z)} m is used");
            return sane;
        }

        /// <summary>
        /// A part's mass as the run takes it: its own when it is a positive number (at least 0.1 g, at most a million tonnes),
        /// else the automatic one from its shape and material (0 means automatic), else a litre of water's per its volume.
        /// </summary>
        private double SaneMass(WorldObject o, Vec3 size, double automatic, out double weighs)
        {
            double? own = o.MassKg;
            double m = o.MassOr(automatic);
            if (!(m > 0) || !double.IsFinite(m)) m = 1000 * size.X * size.Y * size.Z;
            double sane = Math.Max(LeastPartMass, weighs = Math.Min(MaxPartMass, m));
            if (own is double given && given != 0 && (!double.IsFinite(given) || given < 0 || given > MaxPartMass))
                Issue($"{NameOf(o)}: kütlesi geçersiz ({Shown(given)} kg); {Shown(sane)} kg alındı.",
                    $"{NameOf(o)}: its mass is not valid ({Shown(given)} kg); {Shown(sane)} kg is used");
            return sane;
        }

        /// <summary>A part's place as the run takes it: a coordinate that is not a number is 0, one past a thousand kilometres is held there.</summary>
        private Vec3 SanePlace(WorldObject o)
        {
            var p = o.Pose.Position;
            double At(double v) => double.IsNaN(v) ? 0 : Math.Max(-MaxReach, Math.Min(MaxReach, v));
            var sane = new Vec3(At(p.X), At(p.Y), At(p.Z));
            if (!sane.Equals(p))
                Issue($"{NameOf(o)}: konumu geçersiz ({Shown(p.X)}, {Shown(p.Y)}, {Shown(p.Z)} m); ({Shown(sane.X)}, {Shown(sane.Y)}, {Shown(sane.Z)}) m alındı.",
                    $"{NameOf(o)}: its place is not valid ({Shown(p.X)}, {Shown(p.Y)}, {Shown(p.Z)} m); ({Shown(sane.X)}, {Shown(sane.Y)}, {Shown(sane.Z)}) m is used");
            return sane;
        }

        /// <summary>A part's turn as the run takes it: unturned when its angles are not numbers.</summary>
        private Quat SaneTurn(WorldObject o)
        {
            var q = o.Pose.Orientation;
            if (double.IsFinite(q.W) && double.IsFinite(q.X) && double.IsFinite(q.Y) && double.IsFinite(q.Z)) return q;
            Issue($"{NameOf(o)}: yönü geçersiz (açılar sayı değil); döndürülmemiş alındı.",
                $"{NameOf(o)}: its turn is not valid (the angles are not numbers); it stands unturned");
            return Quat.Identity;
        }
    }
}
