using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [analysis] Samples every signal of a running world (an <see cref="IProbeSource"/>: a headless
    /// <see cref="WorldRunner"/>, or the app's live session) into a <see cref="ChannelStore"/>:
    /// rigid bodies (pose, velocity, acceleration, net contact force, energy), joints (angle, speed,
    /// reaction force/torque, drive torque), every analog device signal (currents, voltages, power,
    /// temperatures, speeds …), named circuit nodes, scene totals, firmware serial and events — and the
    /// full load set (contacts, joint reactions) of the parts selected for stress analysis.
    /// </summary>
    public sealed partial class WorldProbe
    {
        private sealed class BodyChannels
        {
            public SceneBody Body = null!;
            public Channel Px = null!, Py = null!, Pz = null!, Qw = null!, Qx = null!, Qy = null!, Qz = null!;
            public Channel Vx = null!, Vy = null!, Vz = null!, V = null!, Wx = null!, Wy = null!, Wz = null!, W = null!;
            public Channel Ax = null!, Ay = null!, Az = null!, A = null!, Fc = null!, FcPeak = null!, Ke = null!;
            public Vec3 PrevV, CurV, PrevW, CurW;
            public Vec3 Pressed;   // [kayit-ortalama] the contacts' impulse since the last sample (N·s)
            public double Peak;
            public double SliceDt;
        }

        private sealed class JointChannels
        {
            public SceneJoint Joint = null!;
            public Channel Angle = null!, Speed = null!, Fx = null!, Fy = null!, Fz = null!, F = null!, T = null!, Drive = null!, Power = null!, FPeak = null!, TPeak = null!;

            // [kayit-ortalama] since the last sample: what it passed (N·s, N·m·s), its drive's and its work, and the hardest of it
            public Vec3 Passed, Calm, CalmTurn;
            public double Turned, Driven, Worked, MostForce, MostTurn;
        }

        private readonly IProbeSource _runner;
        private readonly AnalysisSettings _settings;
        private readonly AnalysisResult _result;
        private readonly ChannelStore _store;
        private readonly List<BodyChannels> _bodies = new List<BodyChannels>();
        private readonly List<JointChannels> _joints = new List<JointChannels>();
        private readonly List<(int Node, Channel Channel)> _nodes = new List<(int, Channel)>();
        private readonly List<ContactSample> _contacts = new List<ContactSample>();
        private readonly Dictionary<SceneBody, Vec3> _contactForce = new Dictionary<SceneBody, Vec3>();

        // [r-cesit-2] the contacts' frames: at most this many a frame (the strongest), a frame every so often (the impacts
        // between frames kept by the physics, Sandbox/WorldPhysics.Impacts.cs)
        private const int MostTouches = 64;
        private double _contactEvery, _nextContactAt = double.NegativeInfinity;

        /// <summary>[r-simulasyon] When the next contact frame is due, kept in a checkpoint so a resumed record takes them at the same times.</summary>
        public (double Every, double Next) ContactClock
        {
            get => (_contactEvery, _nextContactAt);
            set => _nextContactAt = value.Next;   // the period is found again on the first frame (and the impacts kept from then)
        }
        private readonly List<(string BodyId, double Force, Vec3 Point)> _impacts = new List<(string, double, Vec3)>();
        private readonly Dictionary<string, List<ContactTrack.Touch>> _restingTouches = new Dictionary<string, List<ContactTrack.Touch>>();
        private readonly HashSet<string> _loadBodies;
        private Channel? _ke, _pe, _et, _nc, _pc, _pen, _drift;
        private readonly Dictionary<string, Channel> _signals = new Dictionary<string, Channel>(StringComparer.Ordinal);

        /// <summary>
        /// [r-simulasyon] A probe that writes only its channels (the dense record of an event's window): the serial lines,
        /// the events, the loads, the contacts, the machines' and sensors' records and the firmware taps stay the main probe's.
        /// </summary>
        private readonly bool _channelsOnly;

        public WorldProbe(IProbeSource runner, AnalysisSettings settings, AnalysisResult result, IEnumerable<string> loadBodies, bool channelsOnly = false)
        {
            _channelsOnly = channelsOnly;
            _runner = runner;
            _settings = settings;
            _result = result;
            _store = result.Channels;
            _loadBodies = new HashSet<string>(loadBodies, StringComparer.OrdinalIgnoreCase);
            Discover();
            if (!_channelsOnly && (_loadBodies.Count > 0 || _bodies.Count > 0 || _joints.Count > 0) && _runner.Physics != null) _runner.Physics.Scene.KeepStepContacts = true;   // [fem-yukler] the parts' loads (WorldProbe.Loads.cs)
            _runner.Stepped += OnStepped;
        }

        public void Detach()
        {
            _runner.Stepped -= OnStepped;
            if (!_channelsOnly && _loadBodies.Count > 0 && _runner.Physics != null) _runner.Physics.Scene.KeepStepContacts = false;
            foreach (var (board, handler, irq) in _espTaps)
            {
                board.PinChanged -= handler;
                board.InterruptHandled -= irq;
            }
        }

        private string NameOf(SceneBody b)
        {
            if (b.Tag is WorldObject o) return string.IsNullOrWhiteSpace(o.Name) ? o.Id : o.Name;
            int colon = b.Id.IndexOf(':');
            if (colon > 0 && _runner.World.Find(b.Id.Substring(0, colon)) is { } owner)
                return (string.IsNullOrWhiteSpace(owner.Name) ? owner.Id : owner.Name) + " · " + b.Id.Substring(colon + 1);
            return b.Id;
        }

        private void Discover()
        {
            var scene = _runner.Physics?.Scene;
            if (scene != null)
            {
                foreach (var b in scene.Bodies)
                {
                    if (b.IsStatic) continue;
                    if (b.Id == "obstacle") continue;
                    if (!_settings.RecordBodies && !_loadBodies.Contains(b.Id)) continue;
                    string id = b.Id, name = NameOf(b), g = "Gövdeler/" + name;
                    Channel C(string key, string label, string unit) => _store.Get("body/" + id + "/" + key, name + " · " + label, unit, g);
                    var bc = new BodyChannels
                    {
                        Body = b,
                        Px = C("px", "konum x", "m"), Py = C("py", "konum y", "m"), Pz = C("pz", "konum z", "m"),
                        Qw = C("qw", "yönelim w", ""), Qx = C("qx", "yönelim x", ""), Qy = C("qy", "yönelim y", ""), Qz = C("qz", "yönelim z", ""),
                        Vx = C("vx", "hız x", "m/s"), Vy = C("vy", "hız y", "m/s"), Vz = C("vz", "hız z", "m/s"), V = C("v", "hız |v|", "m/s"),
                        Wx = C("wx", "açısal hız x", "rad/s"), Wy = C("wy", "açısal hız y", "rad/s"), Wz = C("wz", "açısal hız z", "rad/s"), W = C("w", "açısal hız |ω|", "rad/s"),
                        Ax = C("ax", "ivme x", "m/s²"), Ay = C("ay", "ivme y", "m/s²"), Az = C("az", "ivme z", "m/s²"), A = C("a", "ivme |a|", "m/s²"),
                        Fc = C("fc", "net temas kuvveti", "N"), FcPeak = C("fc_peak", "net temas kuvvetinin tepesi", "N"), Ke = C("ke", "kinetik enerji", "J"),
                        CurV = b.Velocity, PrevV = b.Velocity, CurW = b.AngularVelocity, PrevW = b.AngularVelocity
                    };
                    _bodies.Add(bc);
                }

                if (_settings.RecordJoints)
                {
                    foreach (var j in scene.Joints)
                    {
                        string id = j.Id, g = "Eklemler/" + id;
                        Channel C(string key, string label, string unit) => _store.Get("joint/" + id + "/" + key, id + " · " + label, unit, g);
                        bool slider = j.Kind == JointKind.Slider;
                        _joints.Add(new JointChannels
                        {
                            Joint = j,
                            Angle = C("angle", slider ? "konum" : "açı", slider ? "m" : "rad"),
                            Speed = C("speed", "hız", slider ? "m/s" : "rad/s"),
                            Fx = C("fx", "tepki kuvveti x", "N"), Fy = C("fy", "tepki kuvveti y", "N"), Fz = C("fz", "tepki kuvveti z", "N"),
                            F = C("f", "tepki kuvveti |F|", "N"), T = C("t", "tepki momenti |M|", "N·m"),
                            Drive = C("drive", slider ? "sürücü kuvveti" : "sürücü torku", slider ? "N" : "N·m"),
                            Power = C("power", "mekanik güç", "W"),
                            FPeak = C("f_peak", "tepki kuvvetinin tepesi", "N"), TPeak = C("t_peak", "tepki momentinin tepesi", "N·m")
                        });
                    }
                }

                _ke = _store.Get("scene/ke", "Toplam kinetik enerji", "J", "Sahne");
                _pe = _store.Get("scene/pe", "Toplam potansiyel enerji", "J", "Sahne");
                _et = _store.Get("scene/e", "Toplam mekanik enerji", "J", "Sahne");
                _nc = _store.Get("scene/contacts", "Temas sayısı", "", "Sahne");
                _pc = _store.Get("scene/peak_contact", "En büyük temas kuvveti", "N", "Sahne");
                // [guvenilirlik-raporu] how far the solver let the contacts in and the joints open, step by step
                _pen = _store.Get("scene/penetration", "En derin iç içe geçme", "m", "Sahne");
                _drift = _store.Get("scene/joint_drift", "En büyük eklem açıklığı", "m", "Sahne");
            }

            DiscoverMachines();   // [analysis] WorldProbe.Machines.cs
            DiscoverLinks();   // [r-eksikler] WorldProbe.Links.cs: radio nodes, cable ropes

            if (_settings.RecordNodes && _runner.Compiled != null)
            {
                var names = _runner.Compiled.Circuit.NodeNames;
                int count = 0;
                for (int n = 1; n < names.Count && count < 600; n++)
                {
                    string nm = names[n];
                    if (string.IsNullOrEmpty(nm) || nm.IndexOf('#') >= 0) continue;
                    _nodes.Add((n, _store.Get("node/" + nm, nm, "V", "Devre/Düğüm gerilimleri")));
                    count++;
                }
            }

            if (_runner.Compiled != null)
            {
                foreach (var d in _runner.Compiled.Circuit.Devices)
                {
                    var part = _runner.Compiled.PartOf(d);
                    if (part != null) _result.DeviceParts[d.Id] = part;
                }
            }
        }

        /// <summary>[ornek-serit] After each whole step of the bodies: what is gathered step by step until the next sample.</summary>
        private void OnStepped(double time, double step)
        {
            foreach (var b in _bodies)
            {
                b.PrevV = b.CurV;
                b.PrevW = b.CurW;
                b.CurV = b.Body.Velocity;
                b.CurW = b.Body.AngularVelocity;
                b.SliceDt = step;
            }

            TakeStep();   // [kayit-ortalama] WorldProbe.Means.cs
            WatchLoads(time);   // [fem-yukler] WorldProbe.Loads.cs
            TakeShake();
        }

        private double _shakenAt = double.NaN;

        /// <summary>[titresim-ornek] After each of the physics' steps: the bodies' velocities into the fast track's means.</summary>
        private void TakeShake()
        {
            if (_channelsOnly || !_settings.RecordBodies || _bodies.Count == 0 || !(_runner.Physics?.Scene is { } scene) || scene.Time == _shakenAt || scene.Time <= _result.Shake?.At) return;   // (a run carried on is first run up to there)
            double step = scene.Time - _shakenAt;
            _shakenAt = scene.Time;
            if (double.IsNaN(step) && _result.Shake == null) return;   // the first step tells how long one is (a run carried on knows)
            var track = _result.Shake ??= ShakeTrack.For(_bodies.Count, _settings.Duration, step);
            foreach (var b in _bodies) track.Take(b.Body.Id, b.Body.Velocity);
            track.Next(scene.Time);
        }

        private static string UnitOf(string key) => key switch
        {
            "V" or "VOUT" or "VIN" or "VC" or "VBAT" => "V",
            "I" or "IOUT" or "IIN" or "IC" or "IB" => "A",
            "P" or "PLOSS" => "W",
            "T" or "TC" or "TJ" => "°C",
            "RPM" => "dev/dk",
            "W" or "OMEGA" => "rad/s",
            "TORQUE" or "TAU" => "N·m",
            "SOC" => "",
            "E" or "ENERGY" => "J",
            "F" or "FREQ" => "Hz",
            _ => string.Empty
        };

        private static string LabelOf(string key) => key switch
        {
            "V" => "gerilim",
            "I" => "akım",
            "P" => "güç kaybı",
            "T" => "sıcaklık",
            "RPM" => "devir",
            "SOC" => "şarj durumu",
            _ => key
        };

        /// <summary>
        /// [r-cesit-2] A frame of the contacts, every 1/1200 of the run (or every sample, when that is longer): the strongest
        /// contacts of the last substep and each body's hardest impact since the frame before.
        /// </summary>
        private void RecordContacts(double t)
        {
            if (_runner.Physics is not { } physics || !_settings.RecordBodies) return;
            if (_contactEvery <= 0)
            {
                _contactEvery = Math.Max(1.0 / Math.Max(1, _settings.OutputRate), _settings.Duration / 1200);
                physics.KeepImpacts = true;
            }

            if (t < _nextContactAt - 1e-12) return;
            _nextContactAt = t + _contactEvery;
            _impacts.Clear();
            physics.TakeImpactPeaks(_impacts);
            var touches = new List<ContactTrack.Touch>();
            var touching = new HashSet<string>();
            foreach (var c in _contacts.OrderByDescending(c => c.ForceOnA.LengthSquared).Take(MostTouches))
            {
                touches.Add(new ContactTrack.Touch(c.A.Id, c.B?.Id ?? string.Empty, c.Point, c.ForceOnA, 0));
                touching.Add(c.A.Id);
            }

            // a body at rest sleeps and its contacts are not solved: it still stands on them, as it did when it fell asleep
            var scene = physics.Scene;
            foreach (var b in scene.Bodies)
            {
                if (b.IsStatic) continue;
                if (touching.Contains(b.Id))
                {
                    _restingTouches[b.Id] = touches.Where(x => x.A == b.Id).ToList();
                }
                else if (scene.IsSleeping(b) && _restingTouches.TryGetValue(b.Id, out var kept))
                {
                    touches.AddRange(kept);
                }
                else
                {
                    _restingTouches.Remove(b.Id);
                }
            }

            foreach (var (id, force, point) in _impacts)
                if (force > 0) touches.Add(new ContactTrack.Touch(id, string.Empty, point, Vec3.Zero, (float)force));
            var track = _result.Contacts ??= new ContactTrack();
            track.Times.Add(t);
            track.Frames.Add(touches.ToArray());
            RecordJoints(t, scene);
        }

        /// <summary>
        /// [r-cesit-2] The force flow at this frame: every working joint's load on the body after it (its reaction, a motor's
        /// torque added), as the stress analysis reads a joint's load.
        /// </summary>
        private void RecordJoints(double t, PhysicsScene scene)
        {
            if (scene.Joints.Count == 0) return;
            var loads = new List<JointTrack.Load>(scene.Joints.Count);
            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                var torque = j.ReactionTorque;
                if (j.Kind == JointKind.Hinge) torque += j.WorldAxis * j.MotorTorque;
                loads.Add(new JointTrack.Load(j.Id, j.ParentBody?.Id ?? string.Empty, j.ChildBody.Id, j.WorldAnchor, j.ReactionForce, torque));
            }

            var track = _result.Joints ??= new JointTrack();
            track.Times.Add(t);
            track.Frames.Add(loads.ToArray());
        }

        /// <summary>
        /// Records one sample at the runner's current time. [ornek-serit] What the circuit, the boards and the sensors' readings are is
        /// written now; what the bodies are, with the machines, the ropes and <paramref name="bodies"/> (what the caller has to add of
        /// them), into the same sample as soon as the step that brings them to this moment has ended: at once, unless it runs beside
        /// the circuit. Nobody waits for it, and the run is the one that nobody recorded.
        /// </summary>
        public void Sample(Action? bodies = null)
        {
            double t = _runner.Time;
            _store.BeginSample(t);
            int row = _store.Row;
            bool late = !_channelsOnly && SensorsWait;
            _runner.WhenWhole(() => _store.Into(row, () =>
            {
                SampleBodies(t);
                if (late) SampleSensors(t);
                bodies?.Invoke();
            }));
            if (!_channelsOnly && !late) SampleSensors(t);   // [r-sensor] Analysis/Recording/WorldProbe.Sensors.cs
            SampleCircuit(t);
        }

        // [algi-serit] the sensors read the bodies with the step that is under way: their readings of this moment come with it
        private bool SensorsWait => _runner.Physics is { } physics && (physics.BodiesRunning || physics.StepOwed);

        private void SampleBodies(double t)
        {
            var scene = _runner.Physics?.Scene;
            if (scene != null)
            {
                _contacts.Clear();
                _contactForce.Clear();
                scene.CopyContacts(_contacts);
                foreach (var c in _contacts)
                {
                    _contactForce[c.A] = (_contactForce.TryGetValue(c.A, out var fa) ? fa : Vec3.Zero) + c.ForceOnA;
                    if (c.B != null) _contactForce[c.B] = (_contactForce.TryGetValue(c.B, out var fb) ? fb : Vec3.Zero) - c.ForceOnA;
                }

                foreach (var b in _bodies)
                {
                    var body = b.Body;
                    var p = body.Position;
                    var q = body.Orientation;
                    var v = body.Velocity;
                    var w = body.AngularVelocity;
                    // [titresim-ornek] over the time since the last sample: one step's alone was a blow of three metres a second in half a
                    // millisecond, or nothing, by the step the sample fell on
                    // (from what was written then: a run carried on from its file goes on the same)
                    int last = _channelsOnly ? -1 : _store.Row - 1;
                    var a = last >= 0 && t - _store.Time(last) > 1e-12 ? (v - new Vec3(b.Vx[last], b.Vy[last], b.Vz[last])) / (t - _store.Time(last))
                        : b.SliceDt > 0 ? (b.CurV - b.PrevV) / b.SliceDt : Vec3.Zero;
                    _store.Set(b.Px, p.X);
                    _store.Set(b.Py, p.Y);
                    _store.Set(b.Pz, p.Z);
                    _store.Set(b.Qw, q.W);
                    _store.Set(b.Qx, q.X);
                    _store.Set(b.Qy, q.Y);
                    _store.Set(b.Qz, q.Z);
                    _store.Set(b.Vx, v.X);
                    _store.Set(b.Vy, v.Y);
                    _store.Set(b.Vz, v.Z);
                    _store.Set(b.V, v.Length);
                    _store.Set(b.Wx, w.X);
                    _store.Set(b.Wy, w.Y);
                    _store.Set(b.Wz, w.Z);
                    _store.Set(b.W, w.Length);
                    _store.Set(b.Ax, a.X);
                    _store.Set(b.Ay, a.Y);
                    _store.Set(b.Az, a.Z);
                    _store.Set(b.A, a.Length);
                    double pressed = _contactForce.TryGetValue(body, out var fc) ? fc.Length : 0;
                    _store.Set(b.Fc, _since > 0 ? b.Pressed.Length / _since : Stands(b.Fc, pressed));
                    _store.Set(b.FcPeak, _since > 0 ? b.Peak : Stands(b.FcPeak, pressed));
                    _store.Set(b.Ke, body.KineticEnergy);
                }

                foreach (var j in _joints)
                {
                    var jt = j.Joint;
                    _store.Set(j.Angle, jt.Angle);
                    _store.Set(j.Speed, jt.Speed);
                    bool mean = _since > 0;
                    var f = mean ? j.Passed / _since : jt.ReactionForce;
                    if (!mean) f = new Vec3(Stands(j.Fx, f.X), Stands(j.Fy, f.Y), Stands(j.Fz, f.Z));
                    double drive = jt.DriveTorque + jt.MotorTorque;
                    _store.Set(j.Fx, f.X);
                    _store.Set(j.Fy, f.Y);
                    _store.Set(j.Fz, f.Z);
                    _store.Set(j.F, f.Length);
                    _store.Set(j.T, mean ? j.Turned / _since : Stands(j.T, jt.ReactionTorque.Length));
                    _store.Set(j.Drive, mean ? j.Driven / _since : Stands(j.Drive, drive));
                    _store.Set(j.Power, mean ? j.Worked / _since : Stands(j.Power, drive * jt.Speed));
                    _store.Set(j.FPeak, mean ? j.MostForce : Stands(j.FPeak, f.Length));
                    _store.Set(j.TPeak, mean ? j.MostTurn : Stands(j.TPeak, jt.ReactionTorque.Length));
                }

                double ke = scene.KineticEnergy(), pe = scene.PotentialEnergy();
                _store.Set(_ke!, ke);
                _store.Set(_pe!, pe);
                _store.Set(_et!, ke + pe);
                _store.Set(_nc!, _contacts.Count);
                _store.Set(_pc!, scene.PeakContactForce);
                _store.Set(_pen!, scene.CurrentPenetration);
                _store.Set(_drift!, scene.CurrentJointDrift);
                if (!_channelsOnly)
                {
                    RecordLoads(scene, t);
                    RecordContacts(t);
                    Forget();
                }
            }

            if (_channelsOnly) return;
            SampleMachines();   // [analysis]
            SampleLinks();   // [r-eksikler]
        }

        private void SampleCircuit(double t)
        {
            if (!_channelsOnly)
                foreach (var (ch, read) in _packets) _store.Set(ch, read());

            var sim = _runner.Simulator;
            if (sim != null)
            {
                if (_settings.RecordCircuit)
                {
                    foreach (var kv in sim.Signals)
                    {
                        if (!_signals.TryGetValue(kv.Key, out var ch))
                        {
                            int colon = kv.Key.LastIndexOf(':');
                            string dev = colon > 0 ? kv.Key.Substring(0, colon) : kv.Key;
                            string key = colon > 0 ? kv.Key.Substring(colon + 1) : string.Empty;
                            string obj = dev.IndexOf('/') > 0 ? dev.Substring(0, dev.IndexOf('/')) : dev;
                            string objName = _runner.World.Find(obj)?.Name ?? obj;
                            string label = dev + " · " + LabelOf(key.ToUpperInvariant());
                            ch = _store.Get("dev/" + kv.Key, label, UnitOf(key.ToUpperInvariant()), "Devre/" + objName);
                            while (ch.Count < _store.Count) ch.Append(double.NaN);
                            _signals[kv.Key] = ch;
                        }

                        _store.Set(ch, kv.Value);
                    }
                }

                foreach (var (node, ch) in _nodes) _store.Set(ch, sim.NodeVoltage(node));
            }

            if (_channelsOnly) return;
            foreach (var kv in _runner.TakeSerial())
            {
                if (kv.Value.Length > 0) _result.Serial.Add(new SerialLine { Time = t, Board = kv.Key, Text = kv.Value });
            }

            TapFirmware();   // [unified-timeline]
            foreach (var e in _runner.TakeEvents())
            {
                if (_result.Events.Count < 20000)
                    _result.Events.Add(new EventLine { Time = e.Time, Source = e.Source, Kind = e.Kind.ToString().ToLowerInvariant(), Message = e.Message, Code = e.Code, English = e.English, Value = e.Value, Data = e.Data != null ? new Dictionary<string, double>(e.Data) : null });
            }
        }

        // ---------------------------------------------------------------- [unified-timeline] the boards' pins and interrupts

        private sealed class FirmwareTap
        {
            public FirmwareTap(ProbeBoard board, Firmware.FirmwareCoSimulation avr, Firmware.McuTrace trace, string name)
            {
                Board = board;
                Avr = avr;
                Trace = trace;
                Name = name;
            }

            public ProbeBoard Board { get; }
            public Firmware.FirmwareCoSimulation Avr { get; }
            public Firmware.McuTrace Trace { get; }
            public string Name { get; }
            public long Done;
            public readonly LogicTrack?[] Pins = new LogicTrack?[Firmware.McuTrace.Pins];
            public readonly bool[] Initial = new bool[Firmware.McuTrace.Pins];
            public double Start;
            public readonly Stack<(int Vector, double Start)> Open = new Stack<(int, double)>();
        }

        private readonly List<FirmwareTap> _taps = new List<FirmwareTap>();
        private readonly List<(Firmware.Esp32.IEsp32Board Board, Action<double, int, bool> Handler, Action<double, double, string, int> Irq)> _espTaps =
            new List<(Firmware.Esp32.IEsp32Board, Action<double, int, bool>, Action<double, double, string, int>)>();
        private const int MaxEdgesPerPin = 200_000, MaxInterrupts = 400_000;

        /// <summary>
        /// Every running ATmega328P board's chip records its pin changes and interrupts (<see cref="Firmware.McuTrace"/>);
        /// what it recorded since the last sample becomes the run's logic tracks and interrupt spans, timed on the board's
        /// own clock as the run sees it. A board's trace starts the first time it is seen running.
        /// </summary>
        private void TapFirmware()
        {
            foreach (var b in _runner.ProbeBoards)
            {
                if (b.RefDes.Length > 0 && !_result.BoardNames.ContainsKey(b.RefDes)) _result.BoardNames[b.RefDes] = string.IsNullOrWhiteSpace(b.Name) ? b.RefDes : b.Name;
                if (b.Esp32 is { } esp && !_espTaps.Any(x => ReferenceEquals(x.Board, esp))) TapEsp32(esp, string.IsNullOrWhiteSpace(b.Name) ? b.RefDes : b.Name);
                if (b.Avr == null || !b.Running || _taps.Any(x => ReferenceEquals(x.Board, b))) continue;
                var trace = b.Avr.Mcu.StartTrace(65536);
                var tap = new FirmwareTap(b, b.Avr, trace, string.IsNullOrWhiteSpace(b.Name) ? b.RefDes : b.Name) { Done = trace.Total, Start = b.Avr.ProgramTime };
                for (int p = 0; p < Firmware.McuTrace.Pins; p++) tap.Initial[p] = trace.LevelAtStart(p);
                _taps.Add(tap);
            }

            foreach (var tap in _taps)
            {
                var trace = tap.Trace;
                var mcu = tap.Avr.Mcu;
                double now = tap.Avr.ProgramTime, hz = mcu.ClockHz;
                long first = trace.Total - trace.Count;
                long from = Math.Max(tap.Done, first);
                for (long n = from; n < trace.Total; n++)
                {
                    var e = trace[(int)(n - first)];
                    double t = now - ((double)mcu.Cycles - e.Cycle) / hz;
                    switch (e.Kind)
                    {
                        case Firmware.TraceKind.Pin:
                        {
                            var track = tap.Pins[e.Index];
                            if (track == null)
                            {
                                track = new LogicTrack { Board = tap.Name, Pin = e.Index < 14 ? "D" + e.Index : "A" + (e.Index - 14), Start = tap.Start, Initial = tap.Initial[e.Index] };
                                tap.Pins[e.Index] = track;
                                _result.Logic.Add(track);
                            }

                            if (track.Edges.Count < MaxEdgesPerPin) track.Edges.Add(t);
                            else track.Truncated = true;
                            break;
                        }

                        case Firmware.TraceKind.Enter:
                            tap.Open.Push((e.Index, t));
                            break;
                        case Firmware.TraceKind.Return when tap.Open.Count > 0:
                        {
                            var (v, start) = tap.Open.Pop();
                            if (_result.Interrupts.Count < MaxInterrupts)
                                _result.Interrupts.Add(new InterruptSpan { Board = tap.Name, Vector = Firmware.AvrRegisters.VectorName(v), Start = start, End = t });
                            break;
                        }
                    }
                }

                tap.Done = trace.Total;
            }
        }

        /// <summary>
        /// An ESP32 board (either mode) reports each pad the firmware drives as it changes; each report is an edge, so the
        /// pad's level before its first report was the opposite. In the hardware-compatible mode it reports each interrupt
        /// handler too (entry to return, on either core: the APP core's marked), as the ATmega328P's chip does.
        /// </summary>
        private void TapEsp32(Firmware.Esp32.IEsp32Board esp, string name)
        {
            var pins = new Dictionary<int, LogicTrack>();
            void Handler(double t, int gpio, bool level)
            {
                if (!pins.TryGetValue(gpio, out var track))
                {
                    track = new LogicTrack { Board = name, Pin = "GPIO" + gpio, Start = 0, Initial = !level };
                    pins[gpio] = track;
                    _result.Logic.Add(track);
                }

                if (track.Edges.Count < MaxEdgesPerPin) track.Edges.Add(t);
                else track.Truncated = true;
            }

            void Irq(double start, double end, string what, int core)
            {
                if (_result.Interrupts.Count < MaxInterrupts)
                    _result.Interrupts.Add(new InterruptSpan { Board = name, Vector = core == 1 ? what + " (APP)" : what, Start = start, End = end });
            }

            esp.PinChanged += Handler;
            esp.InterruptHandled += Irq;
            _espTaps.Add((esp, Handler, Irq));
        }
    }
}
