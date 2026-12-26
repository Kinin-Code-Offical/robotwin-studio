using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [canli-hasar] A rigid part's fatigue as it runs. What goes through each of its sections is known every step
    /// (Mechanics/SectionStrength.cs); here the stress at the section's outline, bending and twist together, is counted into cycles by
    /// rainflow as it comes, each cycle taken off the material's S-N line and summed by Miner's rule. At one the section parts.
    /// <para>
    /// Bending σ and twist τ are one point in the plane (σ, √3·τ), whose distance from nothing is von Mises' stress. The history is
    /// counted along four directions of that plane: a load that keeps its kind is counted at von Mises' amplitude with its sign, and a
    /// steady twist takes nothing off a shaft that bends as it turns (Sines). A pulling mean counts by Goodman's line, no higher than
    /// yielding leaves it; a pressing one gives no credit.
    /// </para>
    /// <para>
    /// [gevrek-yorulma] What breaks without flowing (glass, a ceramic, concrete, acrylic) wears by what opens a crack: there the four directions
    /// are seven planes, square to the section and turned to either side of it by up to 67.5°, each counted by the stress across it,
    /// σ·cos²θ + τ·sin 2θ, a press by the share of its strength it takes (<see cref="BrittleStrength.Cycled"/>).
    /// </para>
    /// <para>
    /// Limits: the stress is the section's nominal one, with no rise at a notch or a thread; the swings inside a blow are not counted;
    /// a piece begins anew.
    /// </para>
    /// </summary>
    public sealed class PartFatigue
    {
        /// <summary>Cycles a run could never count: what does less than this is passed over.</summary>
        private const double Ages = 1e9;

        private static readonly (double Bend, double Twist)[] Ways =
        {
            (1, 0), (Math.Sqrt(0.5), Math.Sqrt(0.5)), (0, 1), (Math.Sqrt(0.5), -Math.Sqrt(0.5))
        };

        /// <summary>[gevrek-yorulma] The planes a brittle part's stress is counted across, the twist's share over the √3 that von Mises' plane has.</summary>
        private static readonly (double Bend, double Twist)[] Planes = Enumerable.Range(-3, 7).Select(i => i * Math.PI / 8)
            .Select(t => (Math.Cos(t) * Math.Cos(t), Math.Sin(2 * t) / Math.Sqrt(3))).ToArray();

        private readonly (double Bend, double Twist)[] _ways;
        private readonly BrittleStrength? _breaks;

        private sealed class Channel
        {
            public readonly StreamingRainflow Flow = new StreamingRainflow();
            public double Last, Closed, Cycles, Most;
        }

        private readonly Dictionary<int, Channel> _channels = new Dictionary<int, Channel>();
        private readonly IReadOnlyList<SolidSection> _sections;
        private readonly (double U, double V)[][] _fibres;
        private readonly double _born;
        private readonly (double Pull, double Twist, double U, double V)[] _weak;
        private Channel? _worst;
        private int _worstKey;

        internal PartFatigue(string part, string name, StructuralMaterial material, IReadOnlyList<SolidSection> sections, double time, WeakPlanes? weak = null)
        {
            Part = part;
            Name = name;
            Material = material;
            Floor = Least(material);
            _breaks = BrittleStrength.Of(material);
            _ways = _breaks != null ? Planes : Ways;
            _sections = sections;
            _born = time;

            // [katman-dayanimi] between its layers or along its fibres a stress wears it as one so many times as large does along them
            _weak = sections.Select(s =>
            {
                if (weak == null) return (1, 1, 1, 1);
                var q = weak.Opened(s.Normal);
                double c = Math.Abs(q.Dot(s.Normal)), slid = 1 / (Math.Sqrt(3) * weak.Slides);
                double On(Vec3 way) => weak.Layers ? Math.Sqrt(c * c + Math.Pow(way.Dot(q), 2)) : 1;
                return (Math.Max(1, c * c / weak.Opens), Math.Max(1, slid), Math.Max(1, slid * On(s.U)), Math.Max(1, slid * On(s.V)));
            }).ToArray();

            // the outline's farthest points sixteen ways round: a box's corners, a round one's within 2 %
            _fibres = sections.Select(s => Enumerable.Range(0, 16).Select(i =>
            {
                double c = Math.Cos(i * Math.PI / 8 + 1e-3), d = Math.Sin(i * Math.PI / 8 + 1e-3);
                return s.Outline.OrderByDescending(p => p.U * c + p.V * d).First();
            }).Distinct().ToArray()).ToArray();
        }

        internal SceneBody Body { get; set; } = null!;
        public string Part { get; }
        public string Name { get; }
        public StructuralMaterial Material { get; }

        /// <summary>The stress nothing under which wears it in a run (Pa): a steel's endurance limit, for the others what they bear 10⁹ times.</summary>
        public double Floor { get; }

        /// <summary>How long it has been watched (s).</summary>
        public double Seconds { get; private set; }

        /// <summary>Miner's sum at the worst point of the worst section, its cycles still open as halves; one: it parts.</summary>
        public double Damage => _channels.Count == 0 ? 0 : _channels.Values.Max(With);

        /// <summary>The closed cycles there, the largest stress of them (Pa), and the section.</summary>
        public double Cycles => _worst?.Cycles ?? 0;

        public double PeakStress => _worst?.Most ?? 0;
        /// <summary>Its life is over.</summary>
        public bool Gone => _worst is { Closed: >= 1 };

        public SolidSection? Section => _worst == null ? null : _sections[_worstKey / 256];

        /// <summary>How long it lasts at the rate of the cycles that closed (h); ∞ while none did.</summary>
        public double LifeHours => _worst is { Closed: > 0 } w && Seconds > 0 ? Seconds / w.Closed / 3600 : double.PositiveInfinity;

        private double With(Channel c)
        {
            double d = c.Closed;
            var (bend, _) = _ways[KeyOf(c) % 8];
            c.Flow.Residue((range, mean, count) => d += Took(range, mean, Math.Max(0, bend), count));
            return d;
        }

        private int KeyOf(Channel c) => _channels.First(x => ReferenceEquals(x.Value, c)).Key;

        /// <summary>
        /// Cycles to failure at a fully reversed amplitude: the material's S-N line (<see cref="Fatigue.CyclesToFailure"/>), which goes on past its
        /// strength, for a section's nominal stress may (a flowing bar of square section carries one and a half times it).
        /// </summary>
        internal static double Cycle(StructuralMaterial m, double amplitude)
        {
            if (amplitude < m.Ultimate) return Fatigue.CyclesToFailure(m, amplitude);
            double top = 0.9 * m.Ultimate, low = m.FatigueStrength;
            if (m.BasquinCoefficient > 0 && m.BasquinExponent < 0) return Math.Max(1, 0.5 * Math.Pow(amplitude / m.BasquinCoefficient, 1 / m.BasquinExponent));
            return top <= low || low <= 0 ? double.PositiveInfinity : Math.Max(1, Math.Pow(10, 3 + 4 * Math.Log(top / amplitude) / Math.Log(top / low)));
        }

        /// <summary>What a cycle takes: its amplitude made fully reversed by Goodman's line, its mean no higher than yielding leaves it.</summary>
        internal static double CycleDamage(StructuralMaterial m, double range, double mean, double count)
        {
            double amplitude = range / 2;
            if (mean > 0) mean = Math.Min(mean, Math.Max(0, m.Yield - amplitude));
            double n = Cycle(m, mean > 0 ? amplitude / (1 - mean / m.Ultimate) : amplitude);
            return double.IsInfinity(n) ? 0 : count / n;
        }

        /// <summary>What a cycle along one of the ways takes; <paramref name="with"/>: how much of its mean is a pull (a twist's is none).</summary>
        private double Took(double range, double mean, double with, double count)
        {
            if (!(_breaks is { } b)) return CycleDamage(Material, range, mean * with, count);
            double n = Fatigue.CyclesToFailure(Material, b.Cycled(mean + range / 2, mean - range / 2));
            return double.IsInfinity(n) ? 0 : count / n;
        }

        internal static double Least(StructuralMaterial m)
        {
            double top = 0.9 * m.Ultimate, low = m.FatigueStrength;
            if (top <= low || low <= 0) return double.PositiveInfinity;
            if (m.EnduranceLimit) return low;
            if (m.BasquinCoefficient > 0 && m.BasquinExponent < 0) return m.BasquinCoefficient * Math.Pow(2 * Ages, m.BasquinExponent);
            return top * Math.Pow(low / top, (Math.Log10(Ages) - 3) / 4);
        }

        /// <summary>
        /// One step: what goes through each section (its force and moment), at the share of its cold strength the part has left.
        /// The section that has had its life, or null.
        /// </summary>
        internal SolidSection? Add(Func<SolidSection, (Vec3 Force, Vec3 Moment)> through, double strength, double time)
        {
            Seconds = time - _born;
            SolidSection? gone = null;
            for (int k = 0; k < _sections.Count; k++)
            {
                var s = _sections[k];
                var (force, moment) = through(s);
                double n = force.Dot(s.Normal) / s.Area, mu = moment.Dot(s.U), mv = moment.Dot(s.V);
                double det = s.Iuu * s.Ivv - s.Iuv * s.Iuv;
                double a = det > 0 ? (mu * s.Ivv + mv * s.Iuv) / det : 0, b = det > 0 ? (mv * s.Iuu + mu * s.Iuv) / det : 0;
                double twist = s.TwistModulus > 0 ? moment.Dot(s.Normal) / s.TwistModulus : 0;
                var fibres = _fibres[k];
                for (int f = 0; f < fibres.Length + 2; f++)
                {
                    // the outline's points bend and twist; on the two middle lines what slides across is at its most
                    double bend = f < fibres.Length ? n + a * fibres[f].V - b * fibres[f].U : n;
                    double slide = f < fibres.Length ? twist * _weak[k].Twist : f == fibres.Length ? twist * _weak[k].Twist + 1.5 * force.Dot(s.U) / s.Area * _weak[k].U : twist * _weak[k].Twist + 1.5 * force.Dot(s.V) / s.Area * _weak[k].V;
                    if (bend > 0) bend *= _weak[k].Pull;   // (pressed, a weak plane stays shut)
                    bend /= strength;
                    slide *= Math.Sqrt(3) / strength;
                    for (int w = 0; w < _ways.Length; w++)
                    {
                        double v = bend * _ways[w].Bend + slide * _ways[w].Twist;
                        int key = 256 * k + 8 * f + w;
                        if (!_channels.TryGetValue(key, out var c))
                        {
                            if (Math.Abs(v) < Floor) continue;
                            _channels[key] = c = new Channel();
                            c.Flow.Add(0, (_, _, _) => { });   // it stood unloaded before
                        }

                        v = Math.Round(v / (0.005 * Floor)) * 0.005 * Floor;   // peaks the solver's rounding tells apart are one peak
                        if (v == c.Last) continue;
                        c.Last = v;
                        c.Most = Math.Max(c.Most, Math.Abs(v));
                        double with = _ways[w].Bend;
                        void Take(double range, double mean, double count)
                        {
                            double took = Took(range, mean, with, count);
                            if (!(took > 0)) return;
                            c.Closed += took;
                            c.Cycles += count;
                        }

                        c.Flow.Add(v, Take);
                        if (c.Flow.Open > 40) c.Flow.Close(Take);   // a swing that dies down closes nothing: what it left open counts as halves
                        if (_worst == null || c.Closed > _worst.Closed || _worst.Closed == 0 && c.Most > _worst.Most) (_worst, _worstKey) = (c, key);
                        if (c.Closed >= 1) gone = s;
                    }
                }
            }

            return gone == null ? null : Section;
        }
    }

    public sealed partial class WorldPhysics
    {
        /// <summary>[canli-hasar] The rigid parts whose load wears them (those past their material's floor at least once), while parts can break.</summary>
        public IEnumerable<PartFatigue> PartLives => _breakables.Values.Where(b => b?.Wear is { PeakStress: > 0 }).Select(b => b!.Wear!);

        /// <summary>[canli-hasar] A part's strength as warm as it is now, as a share of its cold one; its check takes the same.</summary>
        private double Warmed(SceneBody body, Breakable part)
        {
            double now = Math.Max(0.01, Math.Min(1, part.Solid.UltimateFactor(PieceTemperature(body))));
            if (Math.Abs(now - part.Warm) > 1e-3)
            {
                part.Warm = now;
                part.Soft = Math.Max(0.01, Math.Min(1, part.Solid.YieldFactor(PieceTemperature(body))));
                part.Material = new PartingStrength(part.Solid.Ultimate * now, part.Solid.Elongation, part.Solid.E * part.Solid.ModulusFactor(PieceTemperature(body)), part.Solid.FractureToughness, part.Material.Weak, part.Solid.Crushes * now);
            }

            return part.Warm;
        }

        /// <summary>[canli-hasar] This step's loads on a part counted; the section that has had its life with what goes through it, or null.</summary>
        private (SolidSection At, SolidSection.Load Load)? Wears(SceneBody body, Breakable part, List<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads)
        {
            part.Wear ??= new PartFatigue(part.Item.Object.Id, part.Item.Object.Name, part.Solid, part.Sections.Sections, part.Since, part.Material.Weak) { Body = body };
            var gravity = body.Orientation.InverseRotate(Scene.Gravity);
            var (moves, spinning) = Moving(body, loads, gravity);
            var spin = body.Orientation.InverseRotate(body.AngularVelocity);
            (Vec3 Force, Vec3 Moment) Through(SolidSection s) => SolidSections.Through(s, loads, moves, spin, spinning, gravity);
            if (part.Wear.Add(Through, part.Warm, Scene.Time) is not { } gone) return null;
            var (force, moment) = Through(gone);
            return (gone, gone.Of(force, moment, part.Material));
        }
    }
}
