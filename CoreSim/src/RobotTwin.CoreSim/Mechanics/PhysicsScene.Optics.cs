using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [d20-9] Light through clear bodies. A clear pane (glass, clear acrylic, PET) lets a ray through, its two faces taking a
    /// share of it each (Fresnel's 4 % at n ≈ 1.5, a little more inside it): a camera sees what is behind the glass, a
    /// LiDAR's beam goes on and measures what is behind it. A pane hit within <see cref="Optics.ReturnAngle"/> of square on
    /// sends the beam straight back as a mirror does, and the LiDAR measures the pane: the way scanners see glass, and why
    /// robots drive into glass doors. Sound is not light: an ultrasonic sensor's echo off glass is a plain hit.
    /// [d11-7] A mirror (a part's "reflectance") turns the ray as light is turned, at the angle it came in, and the ray goes
    /// on to what it meets: a LiDAR measures the whole path, and sees what the mirror shows as standing behind it; hit
    /// within <see cref="Optics.ReturnAngle"/> of square on, the mirror sends the beam straight back and is measured itself.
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

        /// <summary>
        /// [d20-9] What of a light beam comes back from where it stopped: a clear pane square on sends it straight back, as a
        /// mirror (0.9); anything else its reflectance, dimmed by the glass the beam went through, there and back.
        /// </summary>
        public static double LightBack(SceneRayHit hit, double through) =>
            hit.Body != null && Of(hit.Body) > 0 ? 0.9 : MechatronicSystem.Reflectance(hit.Material ?? string.Empty) * through * through;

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
            // the path is walked in metres: a direction not of unit length (the caller's) is made one first, or the next
            // segment started off the surface by its excess (1e-5 m behind a pane for a ray 1.00001 long); a unit one is
            // left as it is, to the last bit
            double l2 = direction.LengthSquared;
            if (l2 > 0 && Math.Abs(l2 - 1) > 1e-12) direction /= Math.Sqrt(l2);
            double travelled = 0, cosReturn = returnAngle > 0 ? Math.Cos(returnAngle) : 2;
            var from = origin;
            var passed = new System.Collections.Generic.HashSet<SceneBody>();
            SceneBody? mirror = null;
            for (int pane = 0; pane < 16; pane++)
            {
                var skip = passed;
                var last = mirror;
                bool Keep(SceneBody b) => !skip.Contains(b) && !ReferenceEquals(b, last) && (filter == null || filter(b));
                if (!Raycast(from, direction, maxDistance - travelled, out hit, Keep, ground)) return false;
                double t = hit.Body != null ? Optics.Of(hit.Body) : 0, r = hit.Body?.Reflectance ?? 0;
                bool square = Math.Abs(hit.Normal.Dot(direction)) >= cosReturn;
                if (r > 0 && !square)
                {
                    // [d11-7] off the mirror, as light is turned: on from where it struck it
                    transmitted *= r;
                    travelled += hit.Distance;
                    from += direction * hit.Distance;
                    var n = hit.Normal.Normalized();
                    direction = (direction - n * (2 * direction.Dot(n))).Normalized();
                    passed.Clear();
                    mirror = hit.Body;
                    continue;
                }

                if (t <= 0 || square)
                {
                    hit.Distance += travelled;
                    return true;
                }

                // through it: on from where it was entered, past the whole body
                transmitted *= t;
                passed.Add(hit.Body!);
                travelled += hit.Distance;
                from += direction * hit.Distance;
            }

            hit = default;
            return false;
        }
    }
}
