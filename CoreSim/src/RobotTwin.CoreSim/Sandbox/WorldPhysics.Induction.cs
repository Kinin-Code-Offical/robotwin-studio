using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [em-induksiyon] Induction in the world.
    ///
    /// A coil (a "coil" part in air, a solenoid's or a holding electromagnet's winding) is linked by the flux of what is
    /// outside it, the magnets and the cables carrying a current (λ = N·∫B·dA over its section, averaged along it); its
    /// circuit sees e = −dλ/dt each step, so a magnet passing through it or turning in front of it makes a voltage. Its own
    /// inductance is a solenoid's in air (Nagaoka) or its iron circuit's at the current it carries and the gap it has,
    /// whichever is more, and a plunger closing the gap induces the back-EMF of its own flux's change. Coils near each
    /// other are coupled by their mutual inductance (the flux of one's field through the other per ampere) inside the
    /// circuit: a transformer. Their currents push back on the magnets near them (the magnet's sheet current in the coil's
    /// field) and the coil takes the reaction.
    ///
    /// [enerji-induksiyon] The circuit steps first and the bodies after it, over the same millisecond. Its voltage is the flux change of
    /// that millisecond, told from how fast the parts move as it starts (the flux told so far is kept, so what was told wrong is made up
    /// in the next), and the push on the magnet is the current that went through in it, on the middle of the magnet's way: what the
    /// circuit takes is what the motion gives. The voltage was of the motion two steps before and the push from where the step
    /// started: a generator at 2500 rpm gave a fifth more electricity than its shaft was braked for.
    ///
    /// A tube of copper, aluminium or brass ("tube.wall") is a stack of rings, each its resistance 2π·r/(σ·w·h) and
    /// inductance, coupled to the others (Maxwell's coaxial loops): a magnet moving along it changes each ring's flux
    /// (a coaxial cylinder's closed form), the rings' currents solve (M + R·Δt)·i = M·i_old − Δλ, and they brake the magnet
    /// by Σ i·∂λ/∂z, put in implicitly along its motion (a light magnet in a thick tube is stiffly damped). Their heat goes
    /// into the tube. Limits: the tube's magnet must lie along its axis (its lateral offset and tilt are left out), plates
    /// and discs do not carry eddy currents yet, and a coil's iron does not gather the outside flux.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class InductionCoil
        {
            public Item Item = null!;
            public IWinding Device = null!;
            public double Turns, Radius, Half;

            /// <summary>[dr-bobin-induksiyon] Its axis in its part's frame: Z, or an inductor body's longest side.</summary>
            public Vec3 LocalAxis = Vec3.UnitZ;

            /// <summary>Where it was when its mutual inductances were last worked out.</summary>
            public Vec3 MutualCentre, MutualAxis;
            public Magnetics.CoilCircuit? Circuit;
            public MagnetSource? Source;
            public double Linkage = double.NaN, Gap = double.NaN;

            /// <summary>The flux its circuit has been told of so far.</summary>
            public double Told = double.NaN;
            public Vec3 Centre, Axis;
            public double AirInductance;
        }

        private sealed class EddyTube
        {
            public Item Item = null!;
            public double R, Wall, Half, H, Sigma;
            public int N;
            public double[] Z = Array.Empty<double>();         // the rings' heights from the tube's middle
            public double[] Resistance = Array.Empty<double>();
            public double[,] M = new double[0, 0];             // own and mutual inductances
            public double[,] Factor = new double[0, 0];        // Cholesky of M + R·Δt
            public double FactorDt;
            public double[] I = Array.Empty<double>();
            public readonly Dictionary<MagnetSource, double[]> Linkage = new Dictionary<MagnetSource, double[]>();
            public double LastForce, LastHeat;
        }

        private List<InductionCoil>? _coils;
        private List<EddyTube>? _tubes;

        /// <summary>[isi-etken] How much slower a liquid-crystal display on this object answers than at 25 °C (its temperature's viscosity).</summary>
        public double DisplayResponseFactor(string objectId) => TemperatureEffects.LcdResponseFactor(TemperatureOf(objectId));

        /// <summary>Electrical conductivity (S/m) of the metals a tube can carry eddy currents in, by the world's material names.</summary>
        public static double ElectricalConductivity(string? material) => RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.KeyOf(material) switch   // [malzeme-editor] a project material conducts as its base
        {
            "BAKIR" => 5.8e7,              // annealed copper, 100 % IACS
            "ALÜMİNYUM" => 2.5e7,   // 6061-T6, 43 % IACS
            "PİRİNÇ" => 1.6e7,              // C26000, 28 % IACS
            _ => 0
        };

        /// <summary>
        /// [em-induksiyon] A winding's body: its outer diameter and length (m) and its wall (the winding's layers of enamelled
        /// wire, AWG's bare diameter × 1.07, on a 1 mm bobbin), its copper's mass (kg).
        /// </summary>
        public static (double Outer, double Wall, double Length, double CopperKg) CoilBody(WorldObject o)
        {
            double Get(string key, double fallback) =>
                o.Parameters.TryGetValue(key, out var v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : fallback;
            double turns = Math.Max(1, Get("turns", 500)), d = Math.Max(1e-3, Get("diameter", 20) / 1000), length = Math.Max(1e-3, Get("length", 20) / 1000);
            double awg = Get("awg", 30);
            double bare = 0.127e-3 * Math.Pow(92, (36 - awg) / 39), wire = 1.07 * bare;
            int perLayer = Math.Max(1, (int)(length / wire));
            double layers = Math.Ceiling(turns / perLayer), winding = layers * wire;
            double copper = turns * Math.PI * d * Math.PI * bare * bare / 4 * 8960;
            return (d + winding, winding + 1e-3, length, copper);
        }

        private static double CoilWall(WorldObject o) => CoilBody(o).Wall;

        private static bool IsCoil(WorldObject o) => o.Kind == WorldObjectKind.Component && string.Equals(o.PartId, "coil", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// [sargi-govde] A winding's body: round, standing on its end and hollow, with its copper's and a PLA bobbin's weight. The
        /// app handed over the hull round its model, a full one: no magnet went through a coil there.
        /// </summary>
        internal static WorldBodyGeometry CoilGeometry(WorldObject o)
        {
            var (outer, _, length, copper) = CoilBody(o);
            double bobbin = Math.PI * outer * 1e-3 * length * 1240;
            return new WorldBodyGeometry
            {
                Min = new Vec3(-outer / 2, -outer / 2, 0), Max = new Vec3(outer / 2, outer / 2, length), Shape = "cylinder-z", MassKg = Math.Max(1e-3, copper + bobbin),
                SpecificHeat = (385 * copper + 1800 * bobbin) / (copper + bobbin)   // [paket-isi] copper on PLA; the placed part's ABS held four times that
            };
        }

        private void BuildInduction()
        {
            _coils = null;
            _tubes = null;
            if (_fieldSources != null)
                foreach (var m in _fieldSources)
                {
                    if (m.Permanent || m.Coil is not Coil device) continue;
                    var o = m.Item.Object;
                    var p = ParamsOf(o);
                    double radius = Math.Max(1e-4, m.FieldRadius), half = Math.Max(1e-4, m.FieldHalf);
                    var c = new InductionCoil
                    {
                        Item = m.Item, Device = device, Turns = m.Turns, Radius = radius, Half = half, Circuit = m.Circuit, Source = m,
                        AirInductance = Induction.SolenoidSelf(m.Turns, radius, 2 * half)
                    };
                    device.Inductance = c.AirInductance;
                    (_coils ??= new List<InductionCoil>()).Add(c);
                }

            // [dr-bobin-induksiyon] an inductor in the world is a winding too: as many turns, in its body, as give its own
            // inductance in air (its core taken as air), its axis along its body's longest side. Two of them side by side,
            // or one by a coil, are a transformer; a magnet passing one induces in it.
            if (_circuit != null)
                foreach (var it in _items.Values)
                {
                    if (it.Body == null || _circuit.ComponentRef(it.Object.Id) is not { } ir) continue;
                    foreach (var ind in _circuit.Compiled.DevicesOf(ir).OfType<Inductor>())
                    {
                        if (!(ind.Inductance > 0)) continue;
                        var (hx, hy, hz) = LocalHalfSizes(it);
                        Vec3 local;
                        double half, across;
                        if (it.Body.Shape.Kind == ShapeKind.Cylinder || hz >= hx && hz >= hy)
                        {
                            local = Vec3.UnitZ;
                            half = hz;
                            across = it.Body.Shape.Kind == ShapeKind.Cylinder ? it.Body.Shape.Radius : Math.Sqrt(4 * hx * hy / Math.PI);
                        }
                        else if (hx >= hy)
                        {
                            local = Vec3.UnitX;
                            half = hx;
                            across = Math.Sqrt(4 * hy * hz / Math.PI);
                        }
                        else
                        {
                            local = Vec3.UnitY;
                            half = hy;
                            across = Math.Sqrt(4 * hx * hz / Math.PI);
                        }

                        double radius = Math.Max(1e-4, across), length = 2 * Math.Max(1e-4, half);
                        double turns = Math.Sqrt(ind.Inductance / Induction.SolenoidSelf(1, radius, length));
                        if (!(turns > 0) || !double.IsFinite(turns)) continue;
                        (_coils ??= new List<InductionCoil>()).Add(new InductionCoil
                        {
                            Item = it, Device = ind, Turns = turns, Radius = radius, Half = length / 2, LocalAxis = local, AirInductance = ind.Inductance
                        });
                    }
                }

            foreach (var it in _items.Values)
            {
                var o = it.Object;
                if (it.Body == null || o.Kind != WorldObjectKind.Body || o.Shape != "cylinder") continue;
                double sigma = Param(o, "electrical.conductivity", MaterialOf(o).Conductivity), wall = Param(o, "tube.wall", 0);
                if (!(sigma > 0) || !(wall > 0)) continue;
                double ro = o.SizeX / 2, height = o.SizeZ;
                wall = Math.Min(wall, ro * 0.9);
                double r = ro - wall / 2;
                double h = Math.Max(5e-4, Math.Min(r / 3, height / 8));
                int n = Math.Max(2, Math.Min(400, (int)Math.Ceiling(height / h)));
                h = height / n;
                var t = new EddyTube { Item = it, R = r, Wall = wall, Half = height / 2, H = h, Sigma = sigma, N = n, Z = new double[n], Resistance = new double[n], M = new double[n, n], I = new double[n] };
                for (int k = 0; k < n; k++)
                {
                    t.Z[k] = -height / 2 + (k + 0.5) * h;
                    t.Resistance[k] = 2 * Math.PI * r / (sigma * wall * h);
                }

                double self = Induction.RingSelf(r, wall, h);
                for (int a = 0; a < n; a++)
                {
                    t.M[a, a] = self;
                    for (int b = a + 1; b < n; b++) t.M[a, b] = t.M[b, a] = Induction.LoopMutual(r, r, t.Z[b] - t.Z[a]);
                }

                (_tubes ??= new List<EddyTube>()).Add(t);
            }
        }

        /// <summary>[em-induksiyon] What a coil's circuit sees now: its induced voltage (V) and inductance (H); null for a part that is not one.</summary>
        public (double Emf, double Inductance, double Linkage)? CoilState(string objectId)
        {
            var c = _coils?.FirstOrDefault(x => string.Equals(x.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase));
            return c == null ? null : (c.Device.Emf, c.Device.Inductance, c.Linkage);
        }

        /// <summary>[em-induksiyon] A conductive tube's eddy braking on its magnet this step (N, along its axis) and the heat its rings made (W).</summary>
        public (double Force, double Heat, int Rings)? EddyState(string objectId)
        {
            var t = _tubes?.FirstOrDefault(x => string.Equals(x.Item.Object.Id, objectId, StringComparison.OrdinalIgnoreCase));
            return t == null ? null : (t.LastForce, t.LastHeat, t.N);
        }

        /// <summary>The field of the cables carrying a current (what links a coil from outside besides the magnets; coils are coupled in the circuit).</summary>
        private Vec3 CableField(Vec3 p)
        {
            var b = Vec3.Zero;
            foreach (var c in _cables)
            {
                double i = CableCurrent(c);
                if (i == 0) continue;
                var pts = c.Rope.Points;
                double core = Math.Sqrt(c.Rope.ConductorArea / Math.PI);
                for (int k = 0; k + 1 < pts.Count; k++) b += MagneticField.Segment(pts[k], pts[k + 1], i, p, core);
            }

            return b;
        }

        private void StepInduction(double dt)
        {
            if (_coils != null) StepCoils(dt);
            if (_tubes != null) StepTubes(dt);
        }

        /// <summary>A point of a body and a direction in it <paramref name="t"/> from now, the body going on as it does.</summary>
        private static (Vec3 Point, Vec3 Direction) Ahead(SceneBody body, Vec3 point, Vec3 direction, double t)
        {
            if (body.IsStatic || t == 0) return (point, direction);
            double turn = body.AngularVelocity.Length * t;
            var q = turn > 1e-12 ? Quat.FromAxisAngle(body.AngularVelocity.Normalized(), turn) : Quat.Identity;
            return (body.Position + body.Velocity * t + q.Rotate(point - body.Position), q.Rotate(direction));
        }

        /// <summary>The flux of the magnets through a coil's turns <paramref name="ahead"/> from now.</summary>
        private double MagnetsThrough(InductionCoil c, double ahead, bool note)
        {
            if (_fieldSources == null) return 0;
            double linkage = 0;
            var (centre, axis) = Ahead(c.Item.Body, c.Centre, c.Axis, ahead);
            foreach (var m in _fieldSources)
            {
                if (!m.Permanent || Frame(m) is not { } f) continue;
                if ((f.Centre - c.Centre).Length > 12 * (c.Radius + c.Half + m.FieldRadius + m.FieldHalf)) continue;
                var (mc, ma) = Ahead(m.Item.Body, f.Centre, f.Axis, ahead);
                double through = Induction.CoilMagnetLinkage(centre, axis, c.Radius, c.Half, c.Turns, mc, ma, m.FieldRadius, m.FieldHalf, m.Br / MagneticField.Mu0);
                linkage += through;
                // [cizge-eksik] the magnet is its side's current Br/μ0 over its length: what it links over that current is their mutual inductance
                double around = Math.Abs(m.Br) / MagneticField.Mu0 * 2 * m.FieldHalf;
                if (note && through != 0 && around > 0) Act(m.Item.Object.Id, c.Item.Object.Id, InteractionKind.Induction, PhysicsOperator.Induction, Math.Abs(through) / around);
            }

            return linkage;
        }

        private bool PlaceCoil(InductionCoil c)
        {
            if (PoseOf(c.Item.Object.Id) is not { } pose) return false;
            c.Centre = c.Item.Body.Position;
            c.Axis = pose.Orientation.Rotate(c.LocalAxis);
            return true;
        }

        /// <summary>After the bodies: each coil's induced voltage for the circuit's next step, and its inductance.</summary>
        private void InduceCoils(double dt)
        {
            if (_coils == null) return;
            foreach (var c in _coils)
            {
                if (!PlaceCoil(c)) continue;
                // the flux of what is outside it, through its turns: magnets circle to circle (a magnet passing through it has
                // its sheet current inside the disc, where a sum over the disc would not see the field's jump), cables over the disc
                double cables = c.Turns * Induction.FluxThroughDisc(c.Centre, c.Axis, c.Radius, c.Half, 3, CableField);
                c.Linkage = cables + MagnetsThrough(c, 0, true);
                if (double.IsNaN(c.Told)) c.Told = c.Linkage;
                double next = cables + MagnetsThrough(c, dt, false), emf = -(next - c.Told) / dt;
                c.Told = next;
                // its own inductance: in air, or its iron circuit's at its current and gap, and the plunger's back-EMF
                double inductance = c.AirInductance;
                if (c.Circuit != null && c.Source != null)
                {
                    var circuit = c.Circuit;
                    double ni = c.Turns * CurrentOf(c.Source.Coil!).Effective, gap = Math.Min(c.Source.LastGap, 0.05);
                    double Lambda(double amps, double g) => c.Turns * circuit.FluxDensity(amps, g) * circuit.PoleArea * Math.Sign(amps);
                    double step = Math.Max(1e-3, 1e-3 * Math.Abs(ni));
                    double iron = c.Turns * (Lambda(ni + step, gap) - Lambda(ni - step, gap)) / (2 * step);   // N·dλ/d(NI): its incremental L
                    inductance = Math.Max(inductance, iron);
                    // the plunger's back-EMF: its own flux's change with the gap at the current it carries (L·di/dt is the circuit's)
                    if (!double.IsNaN(c.Gap)) emf -= (Lambda(ni, gap) - Lambda(ni, c.Gap)) / dt;
                    c.Gap = gap;
                }

                c.Device.Inductance = inductance;
                c.Device.Emf = emf;
            }
        }

        private void StepCoils(double dt)
        {
            foreach (var c in _coils!)
                if (PlaceCoil(c) && double.IsNaN(c.Told)) c.Told = c.Turns * Induction.FluxThroughDisc(c.Centre, c.Axis, c.Radius, c.Half, 3, CableField) + MagnetsThrough(c, 0, false);

            // the coils near each other: their mutual inductances in the circuit ([dr-bobin-induksiyon] worked out again only
            // for a pair of which one has moved: two inductors on a board keep theirs)
            var moved = new bool[_coils!.Count];
            for (int a = 0; a < _coils.Count; a++)
            {
                var c = _coils[a];
                moved[a] = (c.Centre - c.MutualCentre).Length > 1e-7 || (c.Axis - c.MutualAxis).Length > 1e-7;
            }

            for (int a = 0; a < _coils.Count; a++)
                for (int b = a + 1; b < _coils.Count; b++)
                {
                    var ca = _coils[a];
                    var cb = _coils[b];
                    if (!moved[a] && !moved[b]) continue;
                    double reach = 10 * Math.Max(ca.Radius + ca.Half, cb.Radius + cb.Half);
                    double m = 0;
                    if ((ca.Centre - cb.Centre).Length < reach)
                    {
                        m = Induction.CoilMutual(ca.Centre, ca.Axis, ca.Radius, ca.Half, ca.Turns, cb.Centre, cb.Axis, cb.Radius, cb.Half, cb.Turns);
                        // never past perfect coupling (the disc integral's error on two tight coils)
                        double most = 0.999 * Math.Sqrt(ca.Device.Inductance * cb.Device.Inductance);
                        m = Math.Max(-most, Math.Min(most, m));
                    }

                    // [ortak-enerji] no step of the circuit gave or took what their shared field holds more or less where they are now
                    var (da, db) = ((Analog.AnalogDevice)ca.Device, (Analog.AnalogDevice)cb.Device);
                    double heldA = da.Stored, heldB = db.Stored;
                    Winding.Couple(ca.Device, cb.Device, m);
                    if (da.Stored == heldA && db.Stored == heldB) continue;
                    Energy.Restate(EnergyAccount.Electrical, da.Stored - heldA + db.Stored - heldB);
                    _circuitBooks.Restate(da, da.Stored - heldA);
                    _circuitBooks.Restate(db, db.Stored - heldB);
                }

            for (int a = 0; a < _coils.Count; a++)
                if (moved[a])
                {
                    _coils[a].MutualCentre = _coils[a].Centre;
                    _coils[a].MutualAxis = _coils[a].Axis;
                }

            // a coil's current pushes the magnets near it (their side's sheet current in its field), and takes it back: the current that went
            // through it in this step, where the magnet is halfway through it (at two places of a long way, as Gauss sums one)
            foreach (var c in _coils)
            {
                double ni = c.Turns * c.Device.TakeMeanCurrent();
                if (_fieldSources == null || Math.Abs(ni) < 1e-6) continue;
                double sheet = ni / (2 * c.Half);
                var coil = c.Item.Body;
                foreach (var m in _fieldSources)
                {
                    if (!m.Permanent || Frame(m) is not { } f) continue;
                    if ((f.Centre - c.Centre).Length > 10 * (c.Radius + c.Half + m.FieldRadius + m.FieldHalf)) continue;
                    var body = m.Item.Body;
                    double size = Math.Min(c.Radius, Math.Max(m.FieldRadius, m.FieldHalf));
                    double way = ((body.Goes ? body.Velocity : Vec3.Zero) - (coil.Goes ? coil.Velocity : Vec3.Zero)).Length * dt / size
                                 + ((body.Goes ? body.AngularVelocity : Vec3.Zero) - (coil.Goes ? coil.AngularVelocity : Vec3.Zero)).Length * dt;
                    Vec3 force = Vec3.Zero, torque = Vec3.Zero, onCoil = Vec3.Zero;
                    int places = way > 0.15 ? 2 : 1;
                    for (int i = 0; i < places; i++)
                    {
                        double ahead = places == 1 ? 0.5 * dt : (i == 0 ? 0.2113248654051871 : 0.7886751345948129) * dt;
                        var (mc, ma) = Ahead(body, f.Centre, f.Axis, ahead);
                        var (cc, ca) = Ahead(coil, c.Centre, c.Axis, ahead);
                        var (push, twist) = MagnetPush(m, mc, ma, q => MagneticField.Solenoid(cc, ca, c.Radius, c.Half, sheet, q));
                        force += push / places;
                        torque += twist / places;
                        onCoil -= (twist + (mc - cc).Cross(push)) / places;
                    }

                    Scene.PushAtOnce(body, force, torque, "indüksiyon");   // [cift-itis]
                    Scene.PushAtOnce(coil, -force, onCoil, "indüksiyon");
                }
            }
        }

        /// <summary>
        /// The push (N) and twist (N·m, about its centre) of a field on a magnet: its side's sheet current Br/μ0 in rings
        /// (four or eight along it, twelve pieces round), I·dl × B at each piece's Gauss points.
        /// </summary>
        private static (Vec3 Force, Vec3 Torque) MagnetPush(MagnetSource m, Vec3 centre, Vec3 axis, Func<Vec3, Vec3> field)
        {
            var u = Induction.Perpendicular(axis);
            var v = axis.Cross(u);
            const int Pieces = 12;
            // (straight pieces round the circle's own area: between its points they enclosed 4.5 % less, and pushed as much less than the flux
            // through the coil changed by)
            double sheet = m.Br / MagneticField.Mu0, b = m.FieldHalf, a = m.FieldRadius * Math.Sqrt(2 * Math.PI / (Pieces * Math.Sin(2 * Math.PI / Pieces)));
            var force = Vec3.Zero;
            var torque = Vec3.Zero;
            // rings at Gauss's places along it, more of them for a long one near a small coil (four evenly spaced pushed a 32 mm magnet 4 % wrong)
            var (x, w) = MagneticField.Gauss(b > 1.2 * a ? 8 : 4);
            for (int r = 0; r < x.Length; r++)
            {
                double z = b * x[r], current = sheet * b * w[r];
                for (int k = 0; k < Pieces; k++)
                {
                    double t0 = 2 * Math.PI * k / Pieces, t1 = 2 * Math.PI * (k + 1) / Pieces;
                    var p0 = centre + axis * z + (u * Math.Cos(t0) + v * Math.Sin(t0)) * a;
                    var p1 = centre + axis * z + (u * Math.Cos(t1) + v * Math.Sin(t1)) * a;
                    var f = MagneticField.ForceOnPiece(p0, p1, current, field);
                    force += f;
                    torque += ((p0 + p1) * 0.5 - centre).Cross(f);
                }
            }

            return (force, torque);
        }

        private void StepTubes(double dt)
        {
            if (_fieldSources == null) return;
            foreach (var t in _tubes!)
            {
                t.LastForce = 0;
                t.LastHeat = 0;
                if (PoseOf(t.Item.Object.Id) is not { } pose) continue;
                var tc = t.Item.Body.Position;
                var ta = pose.Orientation.Rotate(new Vec3(0, 0, 1));
                if (t.FactorDt != dt) Factorise(t, dt);
                // the magnets along its axis, in its bore
                var dlam = new double[t.N];
                var grad = new List<(MagnetSource Magnet, double[] Gradient, double Sign)>();
                foreach (var m in _fieldSources)
                {
                    if (!m.Permanent || Frame(m) is not { } f) continue;
                    var rel = f.Centre - tc;
                    double along = rel.Dot(ta), off = (rel - ta * along).Length;
                    double sign = Math.Sign(f.Axis.Dot(ta));
                    bool inside = off < t.R - t.Wall / 2 && Math.Abs(f.Axis.Dot(ta)) > 0.95 && Math.Abs(along) < t.Half + 10 * t.R;
                    if (!inside)
                    {
                        t.Linkage.Remove(m);
                        continue;
                    }

                    double sheet = sign * m.Br / MagneticField.Mu0;
                    var now = new double[t.N];
                    var g = new double[t.N];
                    double reach = m.FieldHalf + 10 * t.R, dz = 1e-5;
                    for (int k = 0; k < t.N; k++)
                    {
                        double d = along - t.Z[k];
                        if (Math.Abs(d) > reach) continue;
                        now[k] = Induction.MagnetFluxThroughLoop(t.R, m.FieldRadius, m.FieldHalf, sheet, d);
                        g[k] = (Induction.MagnetFluxThroughLoop(t.R, m.FieldRadius, m.FieldHalf, sheet, d + dz)
                                - Induction.MagnetFluxThroughLoop(t.R, m.FieldRadius, m.FieldHalf, sheet, d - dz)) / (2 * dz);
                    }

                    if (t.Linkage.TryGetValue(m, out var was))
                        for (int k = 0; k < t.N; k++) dlam[k] += now[k] - was[k];
                    t.Linkage[m] = now;
                    grad.Add((m, g, sign));
                }

                // (M + R·Δt)·i = M·i_old − Δλ
                var rhs = new double[t.N];
                for (int a = 0; a < t.N; a++)
                {
                    double s = -dlam[a];
                    for (int b = 0; b < t.N; b++) s += t.M[a, b] * t.I[b];
                    rhs[a] = s;
                }

                var next = Solve(t.Factor, rhs);
                double heat = 0;
                for (int k = 0; k < t.N; k++) heat += next[k] * next[k] * t.Resistance[k];
                Array.Copy(next, t.I, t.N);
                t.LastHeat = heat;
                if (heat > 0 && _thermal.TryGetValue(t.Item.Object.Id, out var node))
                {
                    DepositHeat(node, t.Item.Body, tc, heat * dt);
                    Energy.Book(EnergyAccount.Electrical, EnergyAccount.Thermal, heat * dt, "girdap akımı");
                }

                // each magnet: braked by Σ i·∂λ/∂z, put in implicitly along the axis (its drag coefficient from one more solve)
                foreach (var (m, g, _) in grad)
                {
                    double force = 0;
                    for (int k = 0; k < t.N; k++) force += t.I[k] * g[k];
                    var body = m.Item.Body;
                    // moved by Δz the rings answer i = −(M + RΔt)⁻¹·G·Δz: a drag C = Gᵀ(M + RΔt)⁻¹G·Δt (N per m/s); taken
                    // implicitly, v' = (v + Δt·g)/(1 + C·Δt/m), so a light magnet in a thick tube settles instead of ringing
                    double stiff = 0;
                    var sol = Solve(t.Factor, g);
                    for (int k = 0; k < t.N; k++) stiff += g[k] * sol[k];
                    double a = body.IsStatic ? 0 : stiff * dt * dt / Math.Max(1e-12, body.Mass);
                    double gravity = Scene.Gravity.Dot(ta);
                    double applied = (force - a * body.Mass * gravity) / (1 + a);
                    if (!body.IsStatic) body.AddForce(ta * applied);
                    if (!t.Item.Body.IsStatic)
                    {
                        t.Item.Body.AddForce(ta * -applied);
                        if (!body.IsStatic) t.Item.Body.AddTorque((t.Item.Body.Position - body.Position).Cross(ta * applied));   // [cift-moment] the magnet off its axis
                    }

                    t.LastForce += applied;
                    Act(m.Item.Object.Id, t.Item.Object.Id, InteractionKind.Magnet, PhysicsOperator.Induction, Math.Abs(applied));   // [cizge-eksik] its eddy brake
                }
            }
        }

        private static void Factorise(EddyTube t, double dt)
        {
            int n = t.N;
            var a = new double[n, n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) a[i, j] = t.M[i, j];
                a[i, i] += t.Resistance[i] * dt;
            }

            for (int j = 0; j < n; j++)
            {
                double d = a[j, j];
                for (int k = 0; k < j; k++) d -= a[j, k] * a[j, k];
                d = Math.Sqrt(Math.Max(d, 1e-300));
                a[j, j] = d;
                for (int i = j + 1; i < n; i++)
                {
                    double s = a[i, j];
                    for (int k = 0; k < j; k++) s -= a[i, k] * a[j, k];
                    a[i, j] = s / d;
                }
            }

            t.Factor = a;
            t.FactorDt = dt;
        }

        private static double[] Solve(double[,] l, double[] b)
        {
            int n = b.Length;
            var y = new double[n];
            for (int i = 0; i < n; i++)
            {
                double s = b[i];
                for (int k = 0; k < i; k++) s -= l[i, k] * y[k];
                y[i] = s / l[i, i];
            }

            for (int i = n - 1; i >= 0; i--)
            {
                double s = y[i];
                for (int k = i + 1; k < n; k++) s -= l[k, i] * y[k];
                y[i] = s / l[i, i];
            }

            return y;
        }
    }
}
