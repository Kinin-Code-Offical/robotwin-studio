using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[cf-enerji-defteri] Where energy is kept, or comes from and goes to, in a world.</summary>
    public enum EnergyAccount
    {
        /// <summary>The circuit: what its capacitors, coils and motors' rotors hold.</summary>
        Electrical,

        /// <summary>The bodies' motion and height: ½mv² + ½ωᵀIω + m·g·z.</summary>
        Mechanical,

        /// <summary>Heat in the parts and liquids above the room's temperature: Σ C·(T − T_room).</summary>
        Thermal,

        /// <summary>The cells' charge: Σ charge left × open-circuit voltage.</summary>
        Chemical,

        /// <summary>Latent heat gone with what evaporated and boiled (and given back where it condenses).</summary>
        Vapour,

        /// <summary>Gas, fuel and liquids: a vessel's pressure and burning, a hydraulic or pneumatic cylinder, the liquids' push (their own models keep it).</summary>
        Fluid,

        /// <summary>What is stretched or bent: cables pulled taut, flexible bodies bending (their own models keep it).</summary>
        Elastic,

        /// <summary>Outside the world: the room's air and floor, a mains supply, a bench supply.</summary>
        Room
    }

    /// <summary>
    /// [cf-enerji-defteri] The energy that moves between a world's solvers, as Simscape's power-conserving connections keep
    /// it: every coupling books what it moves each step, from one account to another, under its own name (a resistor's
    /// heat, a contact's friction, a motor's shaft), and each account with a store says what it holds. What an account is
    /// short of is what a coupling did not book or booked twice: Δstore − (in − out) — the way the vapour balance and the
    /// contact heat were checked one by one, for every coupling at once. An audit: the solvers step as before.
    /// </summary>
    public sealed class EnergyLedger
    {
        private static readonly int Count = Enum.GetValues(typeof(EnergyAccount)).Length;
        private readonly double[,] _flow = new double[Count, Count];
        // [defter-anahtar] a site's bookings by its name and its two accounts. The key was a text put together at every booking
        // (the name and the accounts' names): a car of 364 joints made 13 KB of them a step.
        private readonly Dictionary<(string Site, EnergyAccount From, EnergyAccount To), int> _sites =
            new Dictionary<(string, EnergyAccount, EnergyAccount), int>(SiteKeys.Instance);
        private double[] _joules = new double[64];   // by the sites' numbers, in the order they first booked

        // [seri-kisim] where a site's name as it is handed in (the same text object at every booking) has its number: hashing the names
        // themselves, a car's 150 bookings a step took 8 µs
        private readonly (string? Site, int Accounts, int At)[] _near = new (string?, int, int)[256];

        private sealed class SiteKeys : IEqualityComparer<(string Site, EnergyAccount From, EnergyAccount To)>
        {
            public static readonly SiteKeys Instance = new SiteKeys();

            public bool Equals((string Site, EnergyAccount From, EnergyAccount To) a, (string Site, EnergyAccount From, EnergyAccount To) b) =>
                a.From == b.From && a.To == b.To && string.Equals(a.Site, b.Site, StringComparison.Ordinal);

            public int GetHashCode((string Site, EnergyAccount From, EnergyAccount To) k) =>
                unchecked((StringComparer.Ordinal.GetHashCode(k.Site) * 31 + (int)k.From) * 31 + (int)k.To);
        }
        private double[] _start = new double[Count];
        private bool _started;

        /// <summary>
        /// [cf-enerji-defteri] Couplings whose bookings are left out, by their site's name: a test switches one off and the
        /// accounts it joins must come up short by exactly what it moves (the audit catches a coupling that books nothing).
        /// </summary>
        public ISet<string> Muted { get; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Books <paramref name="joules"/> moved from one account to another by <paramref name="site"/> (a negative amount the other way).</summary>
        public void Book(EnergyAccount from, EnergyAccount to, double joules, string site)
        {
            if (joules == 0 || !double.IsFinite(joules) || from == to || Muted.Count > 0 && Muted.Contains(site)) return;
            if (joules < 0)
            {
                (from, to) = (to, from);
                joules = -joules;
            }

            _flow[(int)from, (int)to] += joules;
            int accounts = (int)from * Count + (int)to;
            ref var near = ref _near[unchecked((uint)(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(site) * 31 + accounts)) % (uint)_near.Length];
            if (!ReferenceEquals(near.Site, site) || near.Accounts != accounts)
            {
                var key = (site, from, to);
                if (!_sites.TryGetValue(key, out int at))
                {
                    at = _sites.Count;
                    _sites[key] = at;
                    if (at == _joules.Length) Array.Resize(ref _joules, 2 * at);
                    _joules[at] = 0;
                }

                near = (site, accounts, at);
            }

            _joules[near.At] += joules;
        }

        /// <summary>What has moved from one account to another so far (J).</summary>
        public double Flow(EnergyAccount from, EnergyAccount to) => _flow[(int)from, (int)to];

        /// <summary>What has come into an account from every other (J).</summary>
        public double In(EnergyAccount a)
        {
            double sum = 0;
            for (int i = 0; i < Count; i++) sum += _flow[i, (int)a];
            return sum;
        }

        /// <summary>What has gone out of an account to every other (J).</summary>
        public double Out(EnergyAccount a)
        {
            double sum = 0;
            for (int j = 0; j < Count; j++) sum += _flow[(int)a, j];
            return sum;
        }

        /// <summary>Every coupling's booking so far: its name, from, to and joules, largest first.</summary>
        public IReadOnlyList<(string Site, EnergyAccount From, EnergyAccount To, double Joules)> Sites
        {
            get
            {
                var list = new List<(string, EnergyAccount, EnergyAccount, double)>();
                foreach (var kv in _sites)
                {
                    string site = kv.Key.Site;
                    int bar = site.IndexOf('|');   // (a name is given to its first bar, as when the key was one text)
                    list.Add((bar >= 0 ? site.Substring(0, bar) : site, kv.Key.From, kv.Key.To, _joules[kv.Value]));
                }

                list.Sort((a, b) => b.Item4.CompareTo(a.Item4));
                return list;
            }
        }

        /// <summary>Notes the stores at the start (the world's first step).</summary>
        public void Start(IReadOnlyList<double> stores)
        {
            for (int i = 0; i < Count && i < stores.Count; i++) _start[i] = stores[i];
            _started = true;
        }

        public bool Started => _started;

        /// <summary>[devre-isi] A store set anew before anything moved (a motor's model put where its shaft is): it starts from there.</summary>
        internal void Restate(EnergyAccount a, double joules)
        {
            if (_started) _start[(int)a] += joules;
        }

        /// <summary>An account's store at the start (J).</summary>
        public double StartStore(EnergyAccount a) => _start[(int)a];

        /// <summary>
        /// What an account is short of, given its store now: Δstore − (in − out) (J). Positive: it holds more than it was
        /// given (a coupling put energy in without booking it); negative: energy left it unbooked. The room keeps no store:
        /// its balance is all the others'.
        /// </summary>
        public double Unaccounted(EnergyAccount a, double storeNow) => a == EnergyAccount.Room ? 0 : storeNow - _start[(int)a] - (In(a) - Out(a));

        /// <summary>Everything that has moved between accounts (J), the scale an account's shortfall is read against.</summary>
        public double TotalFlow
        {
            get
            {
                double sum = 0;
                foreach (double f in _flow) sum += f;
                return sum;
            }
        }

        public void Reset()
        {
            Array.Clear(_flow, 0, _flow.Length);
            _sites.Clear();
            Array.Clear(_near, 0, _near.Length);
            _start = new double[Count];
            _started = false;
        }
    }
}
