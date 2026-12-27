using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [cf-enerji-defteri] The world's energy ledger (Sandbox/EnergyLedger.cs): its stores, and the couplings that book what
    /// they move. Booked so far: the cells' chemical energy into the circuit and a supply's from outside; the circuit's
    /// losses into the parts' heat (devices, cells' internal resistance, motors' copper and friction, a Peltier's input);
    /// bearings' and contacts' friction and impacts into heat (a floor's share to the room); heat to the room's air;
    /// evaporation and boiling into vapour and dew back into heat. Not yet: a motor's shaft into the bodies and the air's
    /// drag on them: they show as what the circuit and the bodies are short of.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        public EnergyLedger Energy { get; } = new EnergyLedger();

        private double _contactHeatBooked;

        /// <summary>
        /// Each account's store now (J), by <see cref="EnergyAccount"/>: the bodies' motion and height, the parts' and
        /// liquids' heat above the room, the cells' charge × their open-circuit voltage, and in the circuit what its
        /// capacitors, coils and motors' rotors hold (vapour and the room keep none here), each with the heat it has yet to hand on.
        /// </summary>
        public double[] EnergyStores()
        {
            var s = new double[Enum.GetValues(typeof(EnergyAccount)).Length];
            s[(int)EnergyAccount.Mechanical] = MechanicalEnergy();
            if (_circuit != null)
                foreach (var d in _circuit.Compiled.Circuit.Devices) s[(int)EnergyAccount.Electrical] += d.Stored;   // [devre-isi]
            var (lost, rubbed) = HeatOnItsWay();
            s[(int)EnergyAccount.Electrical] += lost;
            s[(int)EnergyAccount.Mechanical] += rubbed;

            foreach (var n in _thermalNodes)
            {
                // [malzeme-sicaklik] its heat above the room: C·∫c_p(T)/c_p(20 °C) dT where its material's c_p changes
                var cp = n.Material.SpecificHeatCurve;
                double Above(double t) => cp != null ? cp.Integral(_ambient, t) : t - _ambient;
                if (n.Field != null)
                    for (int c = 0; c < n.Field.Count; c++) s[(int)EnergyAccount.Thermal] += n.Field.C[c] * Above(n.Field.T[c]);
                else s[(int)EnergyAccount.Thermal] += n.Capacity * Above(n.T);
            }

            // a liquid takes its temperature and capacity in its first thermal step: before it, what it will start with
            foreach (var l in _liquids)
            {
                double t = double.IsNaN(l.T) ? Param(l.Object, "temperature", _ambient) : l.T;
                double c = l.Capacity > 0 ? l.Capacity : Math.Max(1e-3, l.Body.TotalMass * l.Body.Kind.SpecificHeat);
                s[(int)EnergyAccount.Thermal] += c * (t - _ambient);
            }
            foreach (var b in Cells()) s[(int)EnergyAccount.Chemical] += ChemicalEnergy(b);
            return s;
        }

        /// <summary>
        /// [isi-yolda] The heat the circuit's parts and the bodies' rubbing have made since the last thermal step (J). It is handed to the parts
        /// in the next one, and until then it stays with the account it comes from: asked for between two of them (every 50 ms), the
        /// books were open by as much.
        /// </summary>
        private (double Lost, double Rubbed) HeatOnItsWay()
        {
            if (_thermal.Count == 0) return default;
            double lost = 0, rubbed = Scene.ContactHeatTotal - _contactHeatBooked;
            foreach (var n in _thermalNodes)
                if (!n.Inner) lost += n.LossJ;
            foreach (var mt in _motorThermal) lost += mt.CopperJ + mt.FrictionJ + mt.GearJ;
            foreach (double q in _batteryLossJ) lost += q;
            foreach (var j in Scene.Joints) rubbed += j.FrictionSince;
            return (lost, rubbed);
        }

        /// <summary>The bodies' motion and height: Σ ½mv² + ½ωᵀIω − m·g·x (J).</summary>
        private double MechanicalEnergy()
        {
            double e = 0;
            var g = Scene.Gravity;
            foreach (var b in Scene.Bodies)
                if (!b.IsStatic) e += MechanicalEnergyOf(b, g);
            return e;
        }

        private static double MechanicalEnergyOf(SceneBody b, Vec3 g)
        {
            var w = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
            return 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * w.X * w.X + b.Inertia.Y * w.Y * w.Y + b.Inertia.Z * w.Z * w.Z)
                   - b.Mass * g.Dot(b.Position);
        }

        /// <summary>Each account now: its store, what came in and went out, and what it is short of (J).</summary>
        public IReadOnlyList<(EnergyAccount Account, double Store, double In, double Out, double Unaccounted)> EnergyBalance()
        {
            var stores = EnergyStores();
            if (!Energy.Started) StartBooks(stores);
            var list = new List<(EnergyAccount, double, double, double, double)>();
            foreach (EnergyAccount a in Enum.GetValues(typeof(EnergyAccount)))
            {
                bool kept = a == EnergyAccount.Mechanical || a == EnergyAccount.Thermal || a == EnergyAccount.Chemical || a == EnergyAccount.Electrical;
                list.Add((a, stores[(int)a], Energy.In(a), Energy.Out(a), kept ? Energy.Unaccounted(a, stores[(int)a]) : 0));
            }

            return list;
        }

        /// <summary>The books open on the stores now: what the bodies hold is also where the next stage's change is counted from.</summary>
        private void StartBooks(double[] stores)
        {
            Energy.Start(stores);
            _markStore = MechanicalEnergy();
            _markedOnce = true;
        }

        private readonly Dictionary<Battery, double> _cellHealth = new Dictionary<Battery, double>();
        private readonly List<AnalogDevice> _sources = new List<AnalogDevice>();
        private object? _sourcesOf;
        private int _sourcesIn;

        /// <summary>The cells in the world's circuit.</summary>
        private IEnumerable<Battery> Cells()
        {
            if (_circuit == null) yield break;
            foreach (var kv in _circuit.Compiled.DevicesByPart)
                foreach (var d in kv.Value)
                    if (d is Battery b) yield return b;
        }

        /// <summary>A cell's chemical energy left (J).</summary>
        private static double ChemicalEnergy(Battery b) => b.EnergyLeft;

        private readonly CircuitBooks _circuitBooks = new CircuitBooks();

        /// <summary>[devre-enerjisi] The circuit's own books, device by device.</summary>
        internal CircuitBooks CircuitBooks => _circuitBooks;

        /// <summary>[devre-enerjisi] The shaft joints of its motors and servos.</summary>
        internal IEnumerable<(AnalogDevice Device, SceneJoint Shaft)> Shafts()
        {
            foreach (var it in _items.Values)
                if (it.RotorJoint is { } shaft && ((AnalogDevice?)it.Motor ?? (AnalogDevice?)it.Stepper ?? it.Servo) is { } device) yield return (device, shaft);
        }

        /// <summary>
        /// [devre-defteri] The simulator this world's circuit runs on, before its first step: what its devices give and lose is
        /// counted over every step it takes. (Not told, the world starts counting at its own first step.)
        /// </summary>
        public void FollowCircuit(AnalogSimulator sim) => _circuitBooks.Follow(sim);

        private bool _booksKept;

        /// <summary>[cf-enerji-defteri] The circuit's sources over a physics step: the cells' chemical energy and a supply's from outside.</summary>
        private void BookSources(double dt)
        {
            _booksKept = _circuit != null && _stepSim != null && _circuitBooks.Close(_stepSim);   // [devre-defteri] over every step the circuit took since the last one
            if (!Energy.Started)
            {
                // the circuit has taken its first step already: what the cells gave in it is booked below, so they start with it
                var stores = EnergyStores();
                if (_booksKept) foreach (var b in Cells()) stores[(int)EnergyAccount.Chemical] += _circuitBooks.GivenBy(b);
                StartBooks(stores);
            }

            if (_circuit == null) return;
            var parts = _circuit.Compiled.DevicesByPart;
            if (!ReferenceEquals(_sourcesOf, parts) || _sourcesIn != parts.Count)
            {
                // [seri-kisim] what gives the circuit energy, in the parts' order: a few of a car's hundred devices
                (_sourcesOf, _sourcesIn) = (parts, parts.Count);
                _sources.Clear();
                foreach (var kv in parts)
                    foreach (var d in kv.Value)
                        if (d is Battery || d is VoltageSource && !(d is Ammeter) || d is CurrentSource || d is BenchSupply || d is DcMotor) _sources.Add(d);
            }

            foreach (var d in _sources)
            {
                if (d is DcMotor m)
                {
                    if (m.Bench != null) Energy.Book(EnergyAccount.Room, EnergyAccount.Electrical, _booksKept ? _circuitBooks.GivenBy(m) : m.Voltage * m.Current * dt, "besleme");   // [surulen-motor]
                }
                else if (d is Battery b)
                {
                    Energy.Book(EnergyAccount.Chemical, EnergyAccount.Electrical, _booksKept ? _circuitBooks.GivenBy(b) : b.ChemicalStep, "hücre");
                    // [pil-sarji] what it still held as it burnt or leaked went into the room with its flames and gas
                    double burnt = b.TakeBurnt();
                    if (burnt > 0) Energy.Book(EnergyAccount.Chemical, EnergyAccount.Room, burnt, "yanan hücre");
                    // [pil-yaslanma] the capacity its age took holds no more charge: what was stored in it is gone
                    // with it (side reactions), its share of the cell's chemical energy since the last step
                    double health = b.Ageing.Health;
                    if (_cellHealth.TryGetValue(b, out double was) && was > health && health > 0)
                        Energy.Book(EnergyAccount.Chemical, EnergyAccount.Room, ChemicalEnergy(b) * (was / health - 1), "pil yaşlanması");
                    _cellHealth[b] = health;
                }
                else if (d is VoltageSource v && !(d is Ammeter)) Energy.Book(EnergyAccount.Room, EnergyAccount.Electrical, _booksKept ? _circuitBooks.GivenBy(v) : v.Voltage * v.Current * dt, "besleme");
                else if (d is CurrentSource i) Energy.Book(EnergyAccount.Room, EnergyAccount.Electrical, _booksKept ? _circuitBooks.GivenBy(i) : i.Voltage * i.Current * dt, "besleme");
                else if (d is BenchSupply bench) Energy.Book(EnergyAccount.Room, EnergyAccount.Electrical, _booksKept ? _circuitBooks.GivenBy(bench) : bench.Power * dt, "besleme");
            }

            // the cables' copper and plug contacts: their heat goes to the room's air (they keep their own temperature)
            double wires = 0;
            foreach (var wire in _circuit.CableDevices.Values) wires += _booksKept ? _circuitBooks.LostIn(wire) : Math.Abs(wire.Power) * dt;
            Energy.Book(EnergyAccount.Electrical, EnergyAccount.Room, wires, "kablo");
        }

        // ------------------------------------------------------------------ forces on the bodies

        private Vec3[] _markF = Array.Empty<Vec3>(), _markT = Array.Empty<Vec3>();
        private SceneBody?[] _markBody = Array.Empty<SceneBody?>();
        private int _marked;
        private double _markStore;
        private bool _markedOnce;
        private readonly List<(string Site, EnergyAccount From, SceneBody Body, Vec3 F, Vec3 T)> _pushes =
            new List<(string, EnergyAccount, SceneBody, Vec3, Vec3)>();
        private Dictionary<SceneJoint, (EnergyAccount From, string Site)>? _driveSources;
        private int _driveSourcesFor = -1;

        /// <summary>[cf-enerji-defteri] Notes the forces on the bodies and their energy now: what a stage adds after this is its own.</summary>
        private void MarkForces(double? store = null)
        {
            _markStore = store ?? MechanicalEnergy();
            _markedOnce = true;
            _movedSinceTake = false;
            int n = Scene.Bodies.Count;
            if (_markF.Length < n)
            {
                int m = Math.Max(n, 2 * _markF.Length);
                _markF = new Vec3[m];
                _markT = new Vec3[m];
                _markBody = new SceneBody?[m];
            }

            for (int i = 0; i < n; i++)
            {
                var b = Scene.Bodies[i];
                _markF[i] = b.Force;
                _markT[i] = b.Torque;
                _markBody[i] = b;
            }

            _marked = n;
        }

        /// <summary>
        /// [cf-enerji-defteri] What a stage put on the bodies since the last mark, booked under its name from where it came
        /// once the bodies have stepped under it (its work: F·travel + τ·turn), and marks again.
        /// </summary>
        /// <summary>[hf-derleyici] How many times the ledger took the stages' forces since the world was built (a take after nothing moved is left out).</summary>
        public long ForceTakes { get; private set; }

        private void TakeForces(string site, EnergyAccount from)
        {
            // [hf-derleyici] nothing that moves or pushes the bodies has run since the last take: this one would find the same
            // energy and no new force, book nothing and mark the same again
            if (!_movedSinceTake && _markedOnce) return;
            ForceTakes++;
            long since = System.Diagnostics.Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread();
            TakeForcesOf(site, from);
            LedgerLap(since, bytes);   // [hf-operator] the books' own time, not the next operator's
        }

        private void TakeForcesOf(string site, EnergyAccount from)
        {
            // what the stage did to the bodies directly (a velocity set, a launch, a rocket's mass gone, a body added or
            // moved) changed their energy with no force: booked as it is
            double store = MechanicalEnergy();
            if (_markedOnce) Energy.Book(from, EnergyAccount.Mechanical, store - _markStore, site);
            int n = Scene.Bodies.Count;
            for (int i = 0; i < n; i++)
            {
                var b = Scene.Bodies[i];
                bool same = i < _marked && ReferenceEquals(_markBody[i], b);
                Vec3 f = b.Force - (same ? _markF[i] : Vec3.Zero), t = b.Torque - (same ? _markT[i] : Vec3.Zero);
                if (f.LengthSquared > 0 || t.LengthSquared > 0) _pushes.Add((site, from, b, f, t));
            }

            MarkForces(store);
        }

        /// <summary>[cf-enerji-defteri] After the bodies' step: the work of every stage's forces, the scene's own (air, propellers, wheels, damping) and the joints' drives.</summary>
        private void BookPushes()
        {
            foreach (var (site, from, b, f, t) in _pushes)
            {
                // [cift-itis] a pair's push is given at the step's start: what that did more is in the same booking
                Energy.Book(from, EnergyAccount.Mechanical, f.Dot(b.ForceTravel) + t.Dot(b.ForceTurn) + Scene.TakePairWork(site), site);
                if (!b.IsStatic) BookMomentum(site, b, f, t);   // [enerji-momentum] the same push's impulse, by its site
            }
            _pushes.Clear();
            Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, Scene.TakeAirWork(), "hava");
            Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, Scene.TakePropellerWork(), "pervane");
            Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, Scene.TakeWheelWork(), "tekerlek");
            Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Room, Scene.TakeDampingWork(), "sönüm");
            Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, Scene.TakeSurfaceWork(), "yürüyen yüzey");
            if (_driveSources == null || _driveSourcesFor != Scene.Joints.Count) DriveSources();
            foreach (var j in Scene.Joints)
            {
                double w = j.TakeDriveWork();
                if (w == 0) continue;
                var (from, site) = !j.DrivenOutside && _driveSources!.TryGetValue(j, out var s) ? s : (EnergyAccount.Room, "eklem sürücüsü");
                Energy.Book(from, EnergyAccount.Mechanical, w, site);
            }

            foreach (var j in Scene.Joints)
            {
                var (spring, limits, hold) = j.TakeConstraintWork();
                Energy.Book(EnergyAccount.Elastic, EnergyAccount.Mechanical, spring, "eklem yayı");
                Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, limits, "eklem sınırı");
                Energy.Book(EnergyAccount.Room, EnergyAccount.Mechanical, hold, "eklem kısıtı");
            }

            foreach (var c in Scene.Couplings)
            {
                var (stretch, heat) = c.TakeWork();   // [bag-defteri]
                Energy.Book(EnergyAccount.Elastic, EnergyAccount.Mechanical, stretch, "kayış esnemesi");
                Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Room, heat, "dişli ve kayış");
            }

            // a world without a heat network: the joints' friction warms the room (with one, the parts it joins: "yatak")
            if (_thermal.Count == 0)
                foreach (var j in Scene.Joints)
                    Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Room, j.TakeFrictionHeat(), "eklem sürtünmesi");
        }

        /// <summary>Which joints a circuit's motor turns: their drives' work comes out of the circuit, the others' from outside.</summary>
        private void DriveSources()
        {
            _driveSources = new Dictionary<SceneJoint, (EnergyAccount, string)>();
            _driveSourcesFor = Scene.Joints.Count;
            foreach (var it in _items.Values)
            {
                if (it.RotorJoint == null) continue;
                if (it.Motor != null) _driveSources[it.RotorJoint] = (EnergyAccount.Electrical, "motor mili");
                else if (it.ServoMotor != null) _driveSources[it.RotorJoint] = (EnergyAccount.Electrical, "servo mili");
                else if (it.Stepper != null) _driveSources[it.RotorJoint] = (EnergyAccount.Electrical, "step motor mili");
            }
        }

        /// <summary>[cf-enerji-defteri] Contact friction and impacts over a thermal step: what went into the bodies' heat, the rest to the floor.</summary>
        private void BookContacts(double intoBodies)
        {
            double total = Scene.ContactHeatTotal, made = total - _contactHeatBooked;
            _contactHeatBooked = total;
            Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Thermal, intoBodies, "temas");
            Energy.Book(EnergyAccount.Mechanical, EnergyAccount.Room, made - intoBodies, "temas (zemin)");
        }
    }
}
