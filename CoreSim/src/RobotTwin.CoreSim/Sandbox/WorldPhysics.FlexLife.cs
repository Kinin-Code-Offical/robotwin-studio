using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yorulma-omur] Rainflow counting as the values come (ASTM E1049-85, 5.4.4, as <see cref="Fatigue.Rainflow"/> counts a
    /// whole series): a turning point is kept once the next one has turned; each kept point goes on the stack and closes the
    /// cycles it closes there and then; what is left (and the point not yet turned) counts half cycles when asked. Over a
    /// series it gives the cycles the whole-series count gives.
    /// </summary>
    public sealed class StreamingRainflow
    {
        private readonly List<double> _stack = new List<double>();
        private double _last, _prev;
        private int _points;

        /// <summary>The next value; each cycle it closes to <paramref name="cycle"/> (range, mean, count).</summary>
        public void Add(double v, Action<double, double, double> cycle)
        {
            if (_points >= 1 && v == _last) return;
            if (_points >= 2 && (_last - _prev) * (v - _last) > 0)
            {
                _last = v;   // the same way on: the turning point moves along
                return;
            }

            if (_points >= 1)
            {
                Push(_stack, _last, cycle);
                _prev = _last;
            }

            _last = v;
            _points++;
        }

        /// <summary>The turning points whose cycles are still open.</summary>
        internal int Open => _stack.Count;

        /// <summary>[canli-hasar] What is still open taken as half cycles for good; the count goes on from the last turning point.</summary>
        internal void Close(Action<double, double, double> cycle)
        {
            for (int i = 0; i + 1 < _stack.Count; i++) cycle(Math.Abs(_stack[i + 1] - _stack[i]), (_stack[i + 1] + _stack[i]) / 2, 0.5);
            if (_stack.Count > 1) _stack.RemoveRange(0, _stack.Count - 1);
        }

        /// <summary>The cycles still open (the stack and the point not yet turned): their half cycles, without changing the count.</summary>
        public void Residue(Action<double, double, double> cycle)
        {
            if (_points == 0) return;
            var copy = new List<double>(_stack);
            Push(copy, _last, cycle);
            for (int i = 0; i + 1 < copy.Count; i++) cycle(Math.Abs(copy[i + 1] - copy[i]), (copy[i + 1] + copy[i]) / 2, 0.5);
        }

        private static void Push(List<double> stack, double p, Action<double, double, double> cycle)
        {
            stack.Add(p);
            while (stack.Count >= 3)
            {
                double x = Math.Abs(stack[stack.Count - 1] - stack[stack.Count - 2]);
                double y = Math.Abs(stack[stack.Count - 2] - stack[stack.Count - 3]);
                if (x < y) break;
                if (stack.Count == 3)
                {
                    cycle(y, (stack[0] + stack[1]) / 2, 0.5);
                    stack.RemoveAt(0);
                }
                else
                {
                    cycle(y, (stack[stack.Count - 2] + stack[stack.Count - 3]) / 2, 1.0);
                    stack.RemoveAt(stack.Count - 2);
                    stack.RemoveAt(stack.Count - 2);
                }
            }
        }
    }

    /// <summary>
    /// [yorulma-omur] A flexible body's fatigue as it moves: at each of its sections (the clamp's first) the four corner
    /// fibres, each's stress with its sign every step, σ = σ_thermal ± M_A/W_A ± M_B/W_B (the sections' moments), counted by
    /// rainflow; each cycle's amplitude made fully reversed by Goodman's line (a pulling mean) and taken off the material's
    /// S-N line, Miner's sum. The part's damage is its worst fibre's. [gevrek-yorulma] What breaks without flowing wears by what pulls it:
    /// a press counts by the share of its strength it takes (<see cref="BrittleStrength.Cycled"/>).
    /// </summary>
    public sealed class FlexFatigueLife
    {
        private readonly StreamingRainflow[] _fibres;
        private readonly double[] _closed;
        private readonly double[] _cycles;
        private readonly double[] _highest, _lowest, _dearest;   // [omur-hizi] each fibre's stresses so far, and the most a whole cycle between them wears it
        private readonly Action<double, double, double>[] _fold;   // a closed cycle, into its fibre's sums
        private readonly BrittleStrength? _breaks;

        internal FlexFatigueLife(string part, string name, StructuralMaterial material, int sections, WeakPlanes? weak = null)
        {
            Part = part;
            Name = name;
            Material = material;
            Weak = weak;
            _breaks = BrittleStrength.Of(material);
            _fibres = Enumerable.Range(0, 4 * (sections + 1)).Select(_ => new StreamingRainflow()).ToArray();
            _closed = new double[_fibres.Length];
            _cycles = new double[_fibres.Length];
            _dearest = new double[_fibres.Length];
            _highest = Enumerable.Repeat(double.NegativeInfinity, _fibres.Length).ToArray();
            _lowest = Enumerable.Repeat(double.PositiveInfinity, _fibres.Length).ToArray();
            _fold = Enumerable.Range(0, _fibres.Length).Select(k => (Action<double, double, double>)((range, mean, count) =>
            {
                _closed[k] += CycleDamage(range, mean, count);
                _cycles[k] += count;
            })).ToArray();
        }

        public string Part { get; }

        public string Name { get; }

        public StructuralMaterial Material { get; }

        public double Seconds { get; private set; }

        /// <summary>The fibres' stress now (Pa): section k's (0 the clamp) four corners at 4k … 4k + 3 (+A+B, −A+B, +A−B, −A−B).</summary>
        public double[] Stress { get; private set; } = Array.Empty<double>();

        internal bool Told;

        /// <summary>[katman-esnek] The planes it comes apart along, in its sections' frame; null for a material as strong every way.</summary>
        internal WeakPlanes? Weak { get; }

        // what the most worn plane feels of a fibre's stress, pulled and pressed (a plane whose normal has x of the pull's way takes x² of it as pull, x·√(1 − x²) as slide)
        private (double Pulled, double Pressed)[]? _felt;

        private (double Pulled, double Pressed)[] Felt()
        {
            if (_felt != null) return _felt;
            var felt = new System.Collections.Generic.List<(double, double)>();
            foreach (var q in Weak?.Counted() ?? Array.Empty<Vec3>())
            {
                double pull = q.X * q.X / Weak!.Opens, slide = Math.Abs(q.X) * Math.Sqrt(Math.Max(0, 1 - q.X * q.X)) / Weak.Slides;
                felt.Add((Math.Sqrt(pull * pull + slide * slide), slide));
            }

            // one that feels no more than another, pulled and pressed, is never the worst; nor is one that feels nothing
            return _felt = felt.Where((a, i) => (a.Item1 > 1e-9 || a.Item2 > 1e-9) && !felt.Where((b, j) => b.Item1 >= a.Item1 && b.Item2 >= a.Item2 && (b != a || j < i)).Any()).ToArray();
        }

        /// <summary>A cycle's damage: Goodman's fully reversed amplitude on the S-N line.</summary>
        public double CycleDamage(double range, double mean, double count)
        {
            double worst = _breaks is { } b ? count / Fatigue.CyclesToFailure(Material, b.Cycled(mean + range / 2, mean - range / 2)) : Damaged(range, mean, count);
            foreach (var (pulled, pressed) in Felt())
            {
                // [katman-esnek] between its layers it wears as the whole would under what they feel: pressed, they only slide
                double hi = mean + range / 2, lo = mean - range / 2;
                hi *= hi > 0 ? pulled : pressed;
                lo *= lo > 0 ? pulled : pressed;
                worst = Math.Max(worst, Damaged(hi - lo, (hi + lo) / 2, count));
            }

            return worst;
        }

        private double Damaged(double range, double mean, double count)
        {
            double amplitude = range / 2, ultimate = Material.Ultimate;
            if (mean >= ultimate) return count;
            double reversed = mean > 0 ? amplitude / (1 - mean / ultimate) : amplitude;
            double n = Fatigue.CyclesToFailure(Material, reversed);
            return double.IsInfinity(n) ? 0 : count / n;
        }

        /// <summary>
        /// [omur-hizi] No less than what any whole cycle wears that stays between two stresses: the widest one, since a cycle wears more the
        /// higher it goes and the deeper it comes back, as long as its top stays under the strength; ∞ past that.
        /// </summary>
        internal double Dearest(double high, double low)
        {
            double most = 0;
            if (_breaks is { } b)
            {
                double peak = Math.Max(Math.Abs(high), Math.Abs(low));   // (a press counts for no more than a pull as large)
                if (peak >= b.Pulled) return double.PositiveInfinity;
                most = 1 / Fatigue.CyclesToFailure(Material, b.Reversed((high - low) / 2, peak));
            }
            else
            {
                if (high >= Material.Ultimate) return double.PositiveInfinity;
                most = Damaged(high - low, (high + low) / 2, 1);
            }

            foreach (var (pulled, pressed) in Felt())
            {
                double hi = high * (high > 0 ? pulled : pressed), lo = low * (low > 0 ? pulled : pressed);
                if (hi >= Material.Ultimate) return double.PositiveInfinity;
                most = Math.Max(most, Damaged(hi - lo, (hi + lo) / 2, 1));
            }

            return most;
        }

        /// <summary>
        /// [omur-hizi] Whether the damage may have come to <paramref name="limit"/>: never no when it has. Every turning point still open
        /// counts for half a cycle at most. Counted out at every step, the open cycles of a dozen strips took a fifteenth of their world's time.
        /// </summary>
        internal bool MayReach(double limit)
        {
            for (int k = 0; k < _fibres.Length; k++)
                if (_closed[k] + (_dearest[k] > 0 ? 0.5 * (_fibres[k].Open + 1) * _dearest[k] : 0) >= limit) return true;
            return false;
        }

        /// <summary>Each fibre's Miner sum, its closed cycles and its open half cycles.</summary>
        public double[] FibreDamage()
        {
            var d = (double[])_closed.Clone();
            for (int k = 0; k < _fibres.Length; k++)
            {
                int f = k;
                _fibres[k].Residue((r, m, c) => d[f] += CycleDamage(r, m, c));
            }

            return d;
        }

        /// <summary>The worst fibre's damage now and where it is (section index, 0 the clamp; corner 0–3).</summary>
        public (double Damage, int Section, int Corner) Worst
        {
            get
            {
                var d = FibreDamage();
                int k = Enumerable.Range(0, d.Length).OrderByDescending(i => d[i]).First();
                return (d[k], k / 4, k % 4);
            }
        }

        public double Damage => Worst.Damage;

        /// <summary>The closed cycles at the worst fibre.</summary>
        public double Cycles => _cycles[Worst.Section * 4 + Worst.Corner];

        /// <summary>The life at this rate of damage (h); ∞ while it has none.</summary>
        public double LifeHours => Damage > 0 && Seconds > 0 ? Seconds / Damage / 3600 : double.PositiveInfinity;

        internal void Add(FlexReading r, double dt)
        {
            Seconds += dt;
            int sections = _fibres.Length / 4 - 1;
            if (Stress.Length != _fibres.Length) Stress = new double[_fibres.Length];
            for (int s = 0; s <= sections; s++)
            {
                var m = s == 0 ? r.RootMoments : s - 1 < r.SectionMoments.Length ? r.SectionMoments[s - 1] : Vec3.Zero;
                double a = r.ModulusA > 0 ? m.Y / r.ModulusA : 0, b = r.ModulusB > 0 ? m.Z / r.ModulusB : 0;
                for (int c = 0; c < 4; c++)
                {
                    double sa = (c & 1) == 0 ? 1 : -1, sb = (c & 2) == 0 ? 1 : -1;
                    int k = 4 * s + c;
                    double v = r.ThermalStress + sb * a + sa * b;
                    Stress[k] = v;
                    _fibres[k].Add(v, _fold[k]);
                    if (v <= _highest[k] && v >= _lowest[k]) continue;
                    _highest[k] = Math.Max(_highest[k], v);
                    _lowest[k] = Math.Min(_lowest[k], v);
                    _dearest[k] = Dearest(_highest[k], _lowest[k]);
                }
            }
        }
    }

    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<string, FlexFatigueLife> _flexLives = new Dictionary<string, FlexFatigueLife>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[yorulma-omur] The flexible bodies' fatigue so far.</summary>
        public IReadOnlyCollection<FlexFatigueLife> FlexLives => _flexLives.Values;

        /// <summary>[yorulma-omur] Each flexible body's fibres counted this step; the event when one's Miner sum reaches one.</summary>
        private void StepFlexLife(double dt)
        {
            foreach (var it in _items.Values)
            {
                if (it.FlexInfo?.Last is not { } r || r.SectionMoments == null) continue;
                if (!_flexLives.TryGetValue(it.Object.Id, out var life))
                    _flexLives[it.Object.Id] = life = new FlexFatigueLife(it.Object.Id, it.Object.Name, it.FlexInfo.Material, r.SectionMoments.Length, it.FlexInfo.Weak);
                life.Add(r, dt);
                if (life.Told || !life.MayReach(1)) continue;
                var worst = life.Worst;
                if (worst.Damage < 1) continue;
                life.Told = true;
                Scene.Report(new PhysicsEvent(Scene.Time, it.Object.Id, PhysicsEventKind.Information, EventCodes.FlexFatigue,
                    $"{it.Object.Name}: yorulma ömrü doldu ({(worst.Section == 0 ? "kenette" : worst.Section + ". kesitte")}, köşe {worst.Corner + 1}; Miner toplamı bire vardı)",
                    FormattableString.Invariant($"{it.Object.Name}: its fatigue life is used up ({(worst.Section == 0 ? "at the clamp" : "at section " + worst.Section)}, corner {worst.Corner + 1}; Miner's sum reached one)"),
                    worst.Damage, false));
            }
        }
    }
}
