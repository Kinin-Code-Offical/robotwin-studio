using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [d20-9] Light through clear bodies. A clear pane (glass, clear acrylic, PET) lets a ray through, its two faces taking a
    /// share of it each (Fresnel's 4 % at n ≈ 1.5, a little more inside it): a camera sees what is behind the glass, a
    /// LiDAR's beam goes on and measures what is behind it. A pane hit within <see cref="Optics.ReturnAngle"/> of square on
    /// sends the beam straight back as a mirror does, and the LiDAR measures the pane: the way scanners see glass, and why
    /// robots drive into glass doors. Sound is not light: an ultrasonic sensor's echo off glass is a plain hit.
    /// </summary>
    public static class Optics
    {
        /// <summary>How far from square on (rad) a pane still sends a LiDAR's or a range finder's beam back to it (3°).</summary>
        public const double ReturnAngle = 3 * Math.PI / 180;

        /// <summary>
        /// The share of light a clear material lets through, both faces counted (a 4–6 mm pane): soda-lime glass and clear
        /// acrylic 0.92, PET 0.89, ice 0.85; every other material is opaque (0).
        /// </summary>
        public static double Transmittance(string? material) => Materials.Canonical(material) switch
        {
            "glass" => 0.92,
            "acrylic" => 0.92,
            "pet" => 0.89,
            "ice" => 0.85,
            _ => 0
        };

        /// <summary>A body's transmittance: its own (a part's "transmittance" setting) or its material's.</summary>
        public static double Of(SceneBody body) =>
            double.IsNaN(body.Transmittance) ? Transmittance(body.Material) : Math.Max(0, Math.Min(1, body.Transmittance));
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [d20-9] A ray of light through the scene: clear bodies let it through (each taking its share, see
        /// <see cref="Optics"/>); the first opaque surface is the hit, or a clear one hit within <paramref name="returnAngle"/>
        /// of square on (0: none returns, a camera's ray). <paramref name="transmitted"/>: the share of light that got
        /// through on the way there, one way.
        /// </summary>
        public bool RaycastOptical(Vec3 origin, Vec3 direction, double maxDistance, out SceneRayHit hit, out double transmitted,
            Func<SceneBody, bool>? filter = null, bool ground = true, double returnAngle = 0)
        {
            transmitted = 1;
            double travelled = 0, cosReturn = returnAngle > 0 ? Math.Cos(returnAngle) : 2;
            var from = origin;
            var passed = new System.Collections.Generic.HashSet<SceneBody>();
            for (int pane = 0; pane < 16; pane++)
            {
                var skip = passed;
                bool Keep(SceneBody b) => !skip.Contains(b) && (filter == null || filter(b));
                if (!Raycast(from, direction, maxDistance - travelled, out hit, Keep, ground)) return false;
                double t = hit.Body != null ? Optics.Of(hit.Body) : 0;
                if (t <= 0 || Math.Abs(hit.Normal.Dot(direction)) >= cosReturn)
                {
                    hit.Distance += travelled;
                    return true;
                }

                // through it: on from where it was entered, past the whole body
                transmitted *= t;
                passed.Add(hit.Body!);
                travelled += hit.Distance;
                from = origin + direction * travelled;
            }

            hit = default;
            return false;
        }
    }
}
