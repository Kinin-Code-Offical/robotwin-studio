using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Aero;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [aero] Wings, tails and fins drawn in the world fly: every physics step each lifting surface
    /// sees the real local airflow at its own pose (the body's velocity and rotation minus the wind),
    /// the strip / lifting-line model (<see cref="LiftingSurface"/>) gives lift, drag and pitching
    /// moment, and they act on the body at the surface. Control surfaces (elevator, rudder, flap,
    /// ailerons) follow a fixed deflection or a servo's horn angle through a pushrod ratio, so a
    /// servo command really pitches / rolls / yaws the aircraft.
    /// </summary>
    /// <remarks>
    /// A wing object is a body with shape "wing": SizeX = root chord (x forward, leading edge at +x),
    /// SizeY = span, SizeZ = thickness; parameters (all optional): taper ("tipchord" m), "sweep",
    /// "dihedral", "incidence" (degrees), "airfoil" (clarky, naca0012, naca2412, flat), "symmetric"
    /// (false for a single fin), "control" (elevator, rudder, flap, aileron, none), "control.chord"
    /// (flap chord / chord), "control.deflection" (degrees), "control.servo" (servo object id),
    /// "control.gain" (surface degrees per servo degree), "control.offset" (degrees),
    /// "downwash" (id of the wing whose downwash a tail flies in).
    /// </remarks>
    public sealed partial class WorldPhysics
    {
        private sealed class WingLink
        {
            public Item Item = null!;
            public LiftingSurface Surface = null!;
            public List<(ControlSurface Control, double Sign)> Controls = new List<(ControlSurface, double)>();
            public string? ServoId;
            public Analog.Devices.Servo? ServoDevice;
            public double Gain = 1, Offset, Fixed;
            public AeroLoads Last;
            public PushrodLinkage? Linkage;   // [linkage] Sandbox/WorldPhysics.Linkage.cs
            public (Vec3 Position, Quat Orientation) Frame;   // [flex-wing] the wing's frame this step
            public Func<(SceneBody Body, Vec3 Position, Quat Orientation)>? FlexFrame;   // [flex-wing] the frame its middle piece carries
            public Action? FlexStepped;   // [flex-wing] its pieces' poses kept for the next step's strip velocities
            public Func<SceneBody, Vec3, Quat, (Vec3 Velocity, Vec3 Spin)>? FrameMotion;   // [flex-wing] its frame's motion, as the strips see theirs
        }

        /// <summary>
        /// [flex-wing] A flexible wing flies strip by strip on its pieces: each strip sees the air at its own piece, bent and
        /// twisted as the piece is (so the wing's bending and twist change its local angle of attack, as a real wing's do), and
        /// its lift, drag and pitching moment push that piece where the strip is. The strips are at least as many as the pieces.
        /// </summary>
        private void FlexWing(WingLink link, LiftingSurface surface)
        {
            var it = link.Item;
            var o = it.Object;
            int n = FlexSegments(o);
            surface.StripsPerSide = Math.Max(surface.StripsPerSide, surface.Symmetric ? (n + 1) / 2 + 1 : n + 1);
            // the pieces as the physics built them: their lengths along the beam's axis, centres from its middle
            int axis = it.FlexAxis;
            var lengths = it.FlexLengths!;
            double total = lengths.Sum(), from = -total / 2;
            var centres = new double[lengths.Length];
            for (int j = 0; j < lengths.Length; j++)
            {
                centres[j] = from + lengths[j] / 2;
                from += lengths[j];
            }

            var beam = it.Centre - Along(axis, centres[0]);   // the beam's centre in the object's frame
            double Coord(Vec3 v) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
            int PieceAt(Vec3 r)
            {
                double a = Coord(r - beam);
                for (int j = 0; j < centres.Length; j++)
                    if (a <= centres[j] + lengths[j] / 2) return j;
                return centres.Length - 1;
            }

            Vec3 Rest(int j) => beam + Along(axis, centres[j]);   // a piece's unbent centre in the object's frame
            // the wing's frame is its middle piece's (where it is held on a fuselage): its readings (α, β) do not swing with a tip
            int middle = centres.Length / 2;
            link.FlexFrame = () =>
            {
                var b = it.Flex![middle];
                var q = (b.Orientation * it.ShapeTurn.Conjugate).Normalized();
                return (b, b.Position - q.Rotate(Rest(middle)), q);
            };
            // Each strip's velocity is how far its point moved over the last physics step: the pieces' stiff in-plane bending is
            // not resolved by the substep (it stays as good as rigid) and its velocity rings at the step's own frequency; fed
            // back through the lift a step late, that ringing grew without bound (a steel wing's middle piece reached ±1.3 m/s
            // in 40 ms). Over a step it averages out, while the wing's real bending (tens of hertz) is followed within a step.
            var prev = new (Vec3 P, Quat Q)[it.Flex!.Count];
            double prevAt = double.NaN;
            var smooth = Array.Empty<Vec3>();
            var seen = Array.Empty<bool>();
            // the frame's own motion for the wing's readings (α, β, airspeed), seen the same way as the strips'
            (Vec3 P, Quat Q)? lastFrame = null;
            double lastAt = double.NaN;
            Vec3 frameV = default, frameW = default;
            link.FrameMotion = (b, p, q) =>
            {
                double dt = Scene.Time - lastAt;
                if (lastFrame is not { } f || !(dt > 1e-9))
                {
                    frameV = b.Velocity + b.AngularVelocity.Cross(p - b.Position);
                    frameW = b.AngularVelocity;
                }
                else
                {
                    var dq = (q * f.Q.Conjugate).Normalized();
                    double sign = dq.W < 0 ? -1 : 1;
                    double k = Math.Min(1, dt / 0.005);
                    frameV += ((p - f.P) / dt - frameV) * k;
                    frameW += (new Vec3(dq.X, dq.Y, dq.Z) * (2 * sign / dt) - frameW) * k;
                }

                lastFrame = (p, q);
                lastAt = Scene.Time;
                return (frameV, frameW);
            };
            link.FlexStepped = () =>
            {
                for (int j = 0; j < prev.Length; j++) prev[j] = (it.Flex[j].Position, it.Flex[j].Orientation);
                prevAt = Scene.Time;
            };
            surface.StripFrame = (i, r) =>
            {
                var (_, q) = link.Frame;
                int j = PieceAt(r);
                var b = it.Flex![j];
                var turn = (q.Conjugate * b.Orientation * it.ShapeTurn.Conjugate).Normalized();   // the piece's bend and twist from the wing's frame
                var local = it.ShapeTurn.Conjugate.Rotate(r - Rest(j));
                var point = b.Position + b.Orientation.Rotate(local);
                double dt = Scene.Time - prevAt;
                var motion = dt > 1e-9 ? (point - (prev[j].P + prev[j].Q.Rotate(local))) / dt : b.PointVelocity(point);
                // and seen through the air's own lag (5 ms: a flight's manoeuvres are slower by far, the step's ringing faster)
                if (smooth.Length != surface.StripCount)
                {
                    smooth = new Vec3[surface.StripCount];
                    seen = new bool[surface.StripCount];
                }

                smooth[i] = dt > 1e-9 && seen[i] ? smooth[i] + (motion - smooth[i]) * Math.Min(1, dt / 0.005) : motion;
                seen[i] = true;
                return (q.InverseRotate(smooth[i] - Scene.WindAt(point)), turn);
            };
            surface.StripLoad = (i, f, r, m) =>
            {
                var (_, q) = link.Frame;
                int j = PieceAt(r);
                var b = it.Flex![j];
                if (b.IsStatic) return;
                var point = b.Position + b.Orientation.Rotate(it.ShapeTurn.Conjugate.Rotate(r - Rest(j)));
                Scene.Wake(b);   // the air's load wakes a piece that went still before the wind came
                b.AddForceAtPoint(q.Rotate(f), point);
                b.AddTorque(q.Rotate(m));
            };
        }

        private readonly List<WingLink> _wings = new List<WingLink>();

        /// <summary>[analysis] The objects that fly as wings (for the recording).</summary>
        public IEnumerable<string> WingObjectIds => _wings.Select(w => w.Item.Object.Id).ToList();

        public static bool IsWing(WorldObject o) => o.Kind == WorldObjectKind.Body && string.Equals(o.Shape, "wing", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// [kanat-govde] A rigid wing's body: its weight spread through its own solid (<see cref="WingShape"/>), and met as its
        /// panels, so nothing stands on the air between two panels with dihedral.
        /// </summary>
        private static SceneBody WingBody(WorldObject o, double mass, string material)
        {
            var body = SceneBody.FromMesh(o.Id, WingShape.Mesh(o), null, mass, material, default, 64);
            var panels = WingShape.Panels(o);
            if (panels.Count > 1)
            {
                var pieces = new CollisionShape[panels.Count];
                for (int i = 0; i < pieces.Length; i++) pieces[i] = CollisionShape.ConvexHull(panels[i].ConvertAll(p => p - body.ModelOffset), 64);
                body.Pieces = CollisionShape.WithShared(pieces);
            }

            return body;
        }

        // [api-parametre] a yes or no among the numbers ("rb.kinematic") may be written as one: "true" read as no number left the part free
        private static double Param(WorldObject o, string key, double fallback) =>
            !o.Parameters.TryGetValue(key, out var s) ? fallback
            : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v
            : string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) ? 1
            : string.Equals(s, "false", StringComparison.OrdinalIgnoreCase) ? 0 : fallback;

        /// <summary>
        /// [sessiz-sinir] A number of the object's within what its key takes (<see cref="BodyParameters.Ranges"/>): the physics' limits
        /// are the ones the API refuses by and the world's check names, so none changes a value without a word.
        /// </summary>
        internal static double Within(WorldObject o, string key, double fallback)
        {
            double v = Param(o, key, fallback);
            return BodyParameters.RangeOf(key) is { } range ? Math.Max(range.Min, Math.Min(range.Max, v)) : v;
        }

        /// <summary>[rigidbody] Axes named in a parameter ("xz") as a mask: X = 1, Y = 2, Z = 4.</summary>
        internal static int AxisMask(WorldObject o, string key)
        {
            if (!o.Parameters.TryGetValue(key, out var s) || string.IsNullOrEmpty(s)) return 0;
            int m = 0;
            foreach (char c in s.ToLowerInvariant())
                m |= c == 'x' ? 1 : c == 'y' ? 2 : c == 'z' ? 4 : 0;
            return m;
        }

        private void BuildWings()
        {
            _wings.Clear();
            foreach (var it in _items.Values)
            {
                var o = it.Object;
                if (!IsWing(o) || it.Body == null) continue;
                double chord = Math.Max(0.005, o.SizeX), span = Math.Max(0.01, o.SizeY), thick = Math.Max(0.0005, o.SizeZ);
                bool symmetric = !o.Parameters.TryGetValue("symmetric", out var sym) || !string.Equals(sym, "false", StringComparison.OrdinalIgnoreCase);
                var surface = new LiftingSurface
                {
                    Name = o.Name,
                    Root = new Vec3(chord / 4, 0, thick / 2),   // quarter chord, mid thickness (object origin: base centre)
                    Span = span,
                    RootChord = chord,
                    TipChord = Within(o, "tipchord", chord),
                    Sweep = Param(o, "sweep", 0) * Math.PI / 180,
                    Dihedral = Param(o, "dihedral", 0) * Math.PI / 180,
                    Incidence = Param(o, "incidence", 0) * Math.PI / 180,
                    Symmetric = symmetric,
                    StripsPerSide = 6,
                    Airfoil = ParametricAirfoil.Preset(o.Parameters.TryGetValue("airfoil", out var af) ? af : "clarky")
                };
                if (!symmetric)
                {
                    // A single panel standing on a fuselage (vertical fin): span up, normal sideways.
                    surface.SpanAxis = Vec3.UnitZ;
                    surface.Root = new Vec3(chord / 4, 0, 0);
                }

                var link = new WingLink { Item = it, Surface = surface };
                string kind = o.Parameters.TryGetValue("control", out var k) ? k.Trim().ToLowerInvariant() : "none";
                double cr = Within(o, "control.chord", 0.3);
                if (kind == "aileron")
                {
                    // Negative eta is the -y half (the right wing, y points left): a positive command lowers the
                    // right aileron's trailing edge and raises the left one, rolling the aircraft to the left.
                    var right = new ControlSurface { Name = "Sağ kanatçık", EtaStart = -1, EtaEnd = -0.5, ChordRatio = cr };
                    var left = new ControlSurface { Name = "Sol kanatçık", EtaStart = 0.5, EtaEnd = 1, ChordRatio = cr };
                    surface.Controls.Add(right);
                    surface.Controls.Add(left);
                    link.Controls.Add((right, 1));
                    link.Controls.Add((left, -1));
                }
                else if (kind != "none" && kind.Length > 0)
                {
                    var c = new ControlSurface { Name = kind, EtaStart = symmetric ? -1 : 0, EtaEnd = 1, ChordRatio = cr };
                    surface.Controls.Add(c);
                    link.Controls.Add((c, 1));
                }

                link.ServoId = o.Parameters.TryGetValue("control.servo", out var sv) && sv.Length > 0 ? sv : null;
                if (link.ServoId != null && _circuit != null && _circuit.ComponentRef(link.ServoId) is { } sref)
                    foreach (var d in _circuit.Compiled.DevicesOf(sref))
                        if (d is Analog.Devices.Servo servo) link.ServoDevice = servo;
                link.Gain = Param(o, "control.gain", 1);
                link.Offset = Within(o, "control.offset", 0);
                link.Fixed = Within(o, "control.deflection", 0);
                link.Linkage = LinkageOf(o);
                // The surface's own aerodynamics replace the body's generic box drag (every piece of a flexible wing).
                foreach (var b in SolidsOf(it)) b.DragArea = Vec3.Zero;
                if (it.Flex != null) FlexWing(link, surface);   // [flex-wing]
                _wings.Add(link);
            }

            // Tails fly in the downwash of the wing named in "downwash".
            foreach (var w in _wings)
            {
                if (!w.Item.Object.Parameters.TryGetValue("downwash", out var src)) continue;
                foreach (var other in _wings)
                    if (string.Equals(other.Item.Object.Id, src, StringComparison.OrdinalIgnoreCase)) w.Surface.DownwashSource = other.Surface;
            }

            // [kanat-sirasi] A wing is reckoned before those in its downwash. Listed after its tail it gave the tail the lift it had a step ago, none in the
            // first: the ready glider pitched four times as fast in its first step for the order its parts were written in.
            int Behind(WingLink w)
            {
                int n = 0;
                for (var s = w.Surface.DownwashSource; s != null && n <= _wings.Count; s = s.DownwashSource) n++;
                return n;
            }

            var ordered = _wings.OrderBy(Behind).ToList();
            _wings.Clear();
            _wings.AddRange(ordered);
        }

        /// <summary>
        /// Hand launch: an object with a "launch" parameter (m/s) starts moving along its own +x with
        /// that speed, together with everything joined to it (the whole aircraft). With "launch.delay"
        /// (s) it is first held still in the hand — ESCs arm and a flight controller calibrates its IMU
        /// on a still airframe, as before a real throw — and thrown at that time.
        /// </summary>
        private void ApplyLaunches(WorldDocument world)
        {
            foreach (var it in _items.Values)
            {
                var o = it.Object;
                double speed = Param(o, "launch", 0);
                if (speed == 0 || it.Body == null || PoseOf(o.Id) is not { } pose) continue;
                var v = pose.Orientation.Rotate(Vec3.UnitX) * speed;
                double delay = Param(o, "launch.delay", 0);
                var thrown = new List<SceneBody>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { o.Id };
                var queue = new Queue<string>();
                queue.Enqueue(o.Id);
                while (queue.Count > 0)
                {
                    string id = queue.Dequeue();
                    if (_items.TryGetValue(id, out var x) && x.Body != null && !x.Body.IsStatic)
                    {
                        // The body with its rotors, shell walls and a flexible body's pieces: they move as one.
                        thrown.AddRange(SolidsOf(x));
                        if (x.Rotor != null) thrown.Add(x.Rotor);
                    }

                    foreach (var j in world.Joints)
                    {
                        string? other = j.ObjectA == id ? j.ObjectB : j.ObjectB == id ? j.ObjectA : null;
                        if (other != null && seen.Add(other)) queue.Enqueue(other);
                    }
                }

                if (delay <= 0)
                {
                    foreach (var b in thrown) b.Velocity = v;
                    continue;
                }

                // Held in the hand: welded to the world at its centre until the throw.
                var hold = Scene.AddJoint(JointKind.Fixed, it.Body, null, it.Body.Position, Vec3.UnitZ, o.Id + ":el");
                _pendingLaunches.Add((hold, thrown, v, delay));
            }
        }

        private readonly List<(SceneJoint Hold, List<SceneBody> Bodies, Vec3 Velocity, double At)> _pendingLaunches = new List<(SceneJoint, List<SceneBody>, Vec3, double)>();

        /// <summary>Throws the aircraft still held in the hand once their launch time has come.</summary>
        private void ReleaseLaunches()
        {
            for (int k = _pendingLaunches.Count - 1; k >= 0; k--)
            {
                var (hold, bodies, v, at) = _pendingLaunches[k];
                if (Scene.Time < at) continue;
                hold.Enabled = false;
                foreach (var b in bodies)
                {
                    var (p, l) = Scene.Throw(b, v, b.AngularVelocity);   // [kirik-firlatma] (whoever throws it gives it its momentum)
                    _momentumSites.TryGetValue("fırlatma", out var s);
                    _momentumSites["fırlatma"] = (s.Linear + p, s.Angular + l);
                }

                _pendingLaunches.RemoveAt(k);
            }
        }

        /// <summary>[kanat-model] Where a wing's control surface stands before anything moves it (degrees): its fixed deflection, or its servo's middle.</summary>
        public static double RestDeflection(WorldObject o)
        {
            bool servo = o.Parameters.TryGetValue("control.servo", out var s) && s.Length > 0;
            return Within(o, servo ? "control.offset" : "control.deflection", 0);
        }

        /// <summary>Control surface deflection of a wing object right now (degrees), or 0.</summary>
        public double WingDeflection(string objectId)
        {
            foreach (var w in _wings)
                if (string.Equals(w.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase))
                    return DeflectionOf(w);
            return 0;
        }

        private static double DeflectionOf(WingLink w) => w.Controls.Count > 0 ? w.Controls[0].Control.Deflection * 180 / Math.PI * w.Controls[0].Sign : 0;

        /// <summary>[flex-wing] A wing's strips now: each one's (unbent) point in the object's frame, its lift coefficient, whether it stalls and its area (narrower towards the tips); empty for anything else.</summary>
        public IReadOnlyList<(Vec3 Point, double Cl, bool Stalled, double Area)> WingStrips(string objectId)
        {
            foreach (var w in _wings)
                if (string.Equals(w.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) return w.Surface.StripStates().ToList();
            return Array.Empty<(Vec3, double, bool, double)>();
        }

        /// <summary>Last aerodynamic loads of a wing object (object frame), or null.</summary>
        public AeroLoads? WingLoads(string objectId)
        {
            foreach (var w in _wings)
                if (string.Equals(w.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) return w.Last;
            return null;
        }

        private void StepWings(double dt)
        {
            if (_wings.Count == 0) return;
            double rho = Scene.AirDensity;
            if (rho <= 0) return;   // vacuum: no lift, no drag
            foreach (var w in _wings)
            {
                var body = w.Item.Body;
                if (body == null || PoseOf(w.Item.Object.Id) is not { } pose) continue;
                var (p, q) = pose;
                if (w.FlexFrame != null) (body, p, q) = w.FlexFrame();   // [flex-wing]
                double delta = w.Fixed;
                if (w.ServoId != null)
                {
                    // Horn angle from the physics when something is mounted on the horn, else the
                    // servo's own geared output (a pushrod carries no body of its own).
                    bool onPhysics = _items.TryGetValue(w.ServoId, out var sit) && sit.RotorJoint != null;
                    if (w.Linkage is { } lk && !onPhysics && w.ServoDevice is { } sd)
                    {
                        // [linkage] four-bar geometry; the hinge moment loads the servo through the rod.
                        double s = w.Gain < 0 ? -1 : 1;
                        double hinge = 0;
                        foreach (var (c, sign) in w.Controls) hinge += c.HingeMoment * sign * s;
                        double command = double.IsNaN(sd.TargetAngleDeg) ? lk.Horn * 180 / Math.PI : sd.TargetAngleDeg - 90;
                        double stood = lk.Horn;
                        lk.Step(command, hinge, sd.SpeedDegPerSec * Math.Min(1.4, sd.DriveMotor() / 5.0), dt);
                        sd.HornWork -= lk.ServoLoad * (lk.Horn - stood);   // [devre-enerjisi]
                        sd.MechanicallyDriven = true;
                        sd.DrivenAngleDeg = 90 + lk.Horn * 180 / Math.PI;
                        sd.DrivenCurrent = lk.Current(sd.IdleCurrent, sd.StallCurrent);
                        delta = w.Offset + s * lk.Surface * 180 / Math.PI;
                    }
                    else
                    {
                        double horn = onPhysics ? PortAngle(w.ServoId) * 180 / Math.PI : w.ServoDevice != null ? w.ServoDevice.AngleDeg - 90 : 0;
                        delta = w.Offset + w.Gain * horn;
                    }
                }
                foreach (var (c, sign) in w.Controls)
                    c.Deflection = Math.Max(-c.MaxDeflection, Math.Min(c.MaxDeflection, sign * delta * Math.PI / 180));
                var moving = body.Velocity + body.AngularVelocity.Cross(p - body.Position);
                var spin = body.AngularVelocity;
                if (w.FrameMotion != null) (moving, spin) = w.FrameMotion(body, p, q);   // [flex-wing]
                var v = moving - Scene.WindAt(p);
                // [air] the speed of sound and viscosity of the world's air at its temperature (Mach and Reynolds numbers)
                double airC = Sdk?.TemperatureC ?? _ambient;
                var state = new AeroState(q.InverseRotate(v), q.InverseRotate(spin), rho, RobotTwin.CoreSim.Sdk.Atmosphere.SpeedOfSound(airC), RobotTwin.CoreSim.Sdk.Atmosphere.Viscosity(airC));
                w.Frame = (p, q);
                var loads = w.Surface.Evaluate(state);
                w.Last = loads;
                if (w.Item.Flex != null)
                {
                    w.FlexStepped?.Invoke();   // [flex-wing] each strip already pushed its own piece
                    continue;
                }

                body.AddForceAtPoint(q.Rotate(loads.Force), p);
                body.AddTorque(q.Rotate(loads.Moment));
            }
        }
    }
}
