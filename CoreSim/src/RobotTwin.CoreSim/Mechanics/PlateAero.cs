using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>What a plate's air did over the last step (world frame, at the plate's centre).</summary>
    public readonly struct PlateLoads
    {
        public PlateLoads(Vec3 lift, Vec3 drag, Vec3 torque, double angleOfAttack, double circulation, Vec3 cushion = default, double gap = double.NaN)
        {
            Lift = lift;
            Drag = drag;
            Torque = torque;
            AngleOfAttack = angleOfAttack;
            Circulation = circulation;
            Cushion = cushion;
            Gap = gap;
        }

        /// <summary>The air squeezed out from under it as it nears a surface, pressing its face (N); zero away from one.</summary>
        public Vec3 Cushion { get; }

        /// <summary>Its face's least gap to the surface it nears (m); NaN with none within its shorter side.</summary>
        public double Gap { get; }

        /// <summary>Lift from its circulation (N): across its motion.</summary>
        public Vec3 Lift { get; }

        /// <summary>Drag (N): against its motion.</summary>
        public Vec3 Drag { get; }

        /// <summary>The air's torque on it (N·m): its rotation damped, its added mass's.</summary>
        public Vec3 Torque { get; }

        /// <summary>Angle between its plane and its motion (rad, 0–π/2).</summary>
        public double AngleOfAttack { get; }

        /// <summary>Circulation around it per span (m²/s).</summary>
        public double Circulation { get; }
    }

    /// <summary>
    /// [d20-1] A thin plate falling or flying free in a fluid: a sheet of paper, a card, a plate. The quasi-steady model of
    /// Andersen, Pesavento and Wang (J. Fluid Mech. 541, 2005) taken to three dimensions: the plane through the plate's
    /// normal and its motion is the model's plane, its chord along the motion and its span across it.
    /// <list type="bullet">
    /// <item>Lift from the circulation Γ = −C_T·c·u·v/|V| + ½·C_R·c²·ω (translation, which stalls at high angle, and the
    /// plate's own rotation, which lifts a tumbling card), ρ·Γ across the motion over the span.</item>
    /// <item>Drag ½ρ·A·(C_D(0)·cos²α + C_D(π/2)·sin²α)·|V|·V against it.</item>
    /// <item>The rotation damped by the pressure on each patch of its face, ½ρ·C_D(π/2)·|v_n|·v_n with v_n the patch's own
    /// normal speed (the paper's (6.11), over the face in both directions), or by its fitted μ₁, μ₂ form.</item>
    /// <item>The fluid it carries along (inviscid added mass and inertia, Kirchhoff): the coupling force and the moment that
    /// turns a plate broadside to its motion; its acceleration felt with that mass added.</item>
    /// <item>The fluid it displaces lifts it (buoyancy).</item>
    /// <item>Near a fixed surface, the air squeezed out from under its face (Reynolds' thin film with the flow's inertia): the
    /// pressure 12μ·v/h³ + 2ρ·v²/h² + ρ·(dv/dt)/h shaped over the face as the rectangle's ∇²φ = −1, the film taken
    /// implicitly; the air sheared between a sliding face and the surface, μ·u/h. A sheet lands on it softly and skates.</item>
    /// </list>
    /// A finite plate's span corrections: the translation's lift by AR/(AR + 2) (the lifting line's slope, the attached flow
    /// of a glide; the rotation's lift is not cut: a short plate pitching through large angles keeps it in the vortices off
    /// its edges, and with it cut an A4 sheet fell flat), the broadside drag by its aspect ratio (Hoerner: 1.18 for a square,
    /// 2.0 for an endless strip), the added mass by DNV-RP-C205's coefficient (0.579 for a square, 1 for an endless strip).
    /// </summary>
    public sealed class PlateAero
    {
        public PlateAero(int normal, double sideA, double sideB, double thickness)
        {
            if (normal < 0 || normal > 2) throw new ArgumentOutOfRangeException(nameof(normal));
            Normal = normal;
            AxisA = (normal + 1) % 3;
            AxisB = (normal + 2) % 3;
            SideA = sideA;
            SideB = sideB;
            Thickness = thickness;
        }

        /// <summary>The body axis (0 x, 1 y, 2 z) the plate's face looks along.</summary>
        public int Normal { get; }

        /// <summary>The body axes along its sides (A × B = the normal).</summary>
        public int AxisA { get; }

        public int AxisB { get; }
        public double SideA { get; }
        public double SideB { get; }
        public double Thickness { get; }

        /// <summary>The plate's centre in its body's frame (m).</summary>
        public Vec3 Centre { get; set; }

        /// <summary>Translational lift coefficient (Andersen et al. 2005a, table 4: 1.0 for all four plates).</summary>
        public double LiftTranslation { get; set; } = 1.0;

        /// <summary>Rotational lift coefficient (2005a, table 4: 1.0–1.4, fitted to the measured lift).</summary>
        public double LiftRotation { get; set; } = 1.2;

        /// <summary>Broadside drag coefficient; NaN: from the aspect ratio (2.0 for an endless strip, 2005a).</summary>
        public double DragBroadside { get; set; } = double.NaN;

        /// <summary>
        /// Edge-on drag coefficient; NaN: the edge's pressure for a thick plate (1.1·h/c, which gives 2005a's fitted 0.08 and
        /// 0.13 for h/c 1/14 and 1/8) or the faces' laminar friction 2·1.328/√Re for a thin one, whichever is larger.
        /// </summary>
        public double DragEdge { get; set; } = double.NaN;

        /// <summary>
        /// The broadside pressure coefficient that damps its rotation, patch by patch across its face (2005a's (6.11)); NaN:
        /// its broadside drag's. (An endless strip's 2.0 on the plates of 2005a, 17 and 29 times as long as wide, damped the
        /// fluttering one to a flat fall from a 15° release and turned the tumbling one faster still.)
        /// </summary>
        public double DragDamping { get; set; } = double.NaN;

        /// <summary>The fitted dissipative torque π·ρ·a⁴·(μ₁·U/L + μ₂·|ω|)·ω (2005b) when set; NaN: the pressure on each patch.</summary>
        public double Mu1 { get; set; } = double.NaN;

        public double Mu2 { get; set; } = double.NaN;

        /// <summary>
        /// The inviscid moment (Ma·V) × V that turns a plate broadside (Kirchhoff); 2005a measured the torque on falling plates
        /// one to two orders of magnitude smaller than it.
        /// </summary>
        public double IdealMomentShare { get; set; } = 1;

        /// <summary>The finite span's corrections; false: the plate taken as a strip of an endless one (two-dimensional).</summary>
        public bool FiniteSpan { get; set; } = true;

        /// <summary>The fluid's kinematic viscosity (m²/s); NaN: air's (1.5e-5) below 100 kg/m³, water's (1.0e-6) above.</summary>
        public double KinematicViscosity { get; set; } = double.NaN;

        /// <summary>
        /// How far its face stays off a flat surface it lies on, on its own unevenness (m): the last of the air under it squeezes
        /// out through this much. A sheet of paper's curl and cockle, half a millimetre.
        /// </summary>
        public double Waviness { get; set; } = 5e-4;

        /// <summary>What the air did over the last step.</summary>
        public PlateLoads Last { get; private set; }

        public double Area => SideA * SideB;

        /// <summary>The pressure coefficient a patch of its face meets flapping across it (its rotation's damping's).</summary>
        public double FlappingDrag => double.IsNaN(DragDamping)
            ? (double.IsNaN(DragBroadside) ? (FiniteSpan ? BroadsideDrag(Math.Max(SideA, SideB) / Math.Min(SideA, SideB)) : 2.0) : DragBroadside)
            : DragDamping;

        /// <summary>Its face's normal in its body's frame.</summary>
        public Vec3 FaceNormal => Axis(Normal);

        private double Nu(double rho) => double.IsNaN(KinematicViscosity) ? (rho > 100 ? 1.0e-6 : 1.5e-5) : KinematicViscosity;

        /// <summary>The fluid it displaces (m³); NaN: its box's, A·B·h.</summary>
        public double Volume { get; set; } = double.NaN;

        private double Solid => double.IsNaN(Volume) ? Area * Thickness : Volume;

        /// <summary>Broadside drag of a flat plate of aspect ratio AR (Hoerner, Fluid-Dynamic Drag 3-16), 2.0 when endless.</summary>
        public static double BroadsideDrag(double aspect)
        {
            double ar = aspect >= 1 ? aspect : 1 / Math.Max(1e-9, aspect);
            double[] x = { 1, 5, 10, 20, 30, 40 };
            double[] y = { 1.18, 1.20, 1.30, 1.50, 1.60, 1.75 };
            if (ar >= 40) return 1.75 + 0.25 * (1 - 40 / ar);
            for (int i = 1; i < x.Length; i++)
                if (ar <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (ar - x[i - 1]) / (x[i] - x[i - 1]);
            return y[0];
        }

        /// <summary>
        /// Added mass of a rectangular plate moving across its face, as a share of an endless strip's ρ·π/4·a²·b (a the shorter
        /// side; DNV-RP-C205 table A-2): 0.579 for a square, 1 when endless.
        /// </summary>
        public static double AddedMassShare(double aspect)
        {
            double ar = aspect >= 1 ? aspect : 1 / Math.Max(1e-9, aspect);
            double[] x = { 1, 1.25, 1.5, 2, 2.5, 3, 4, 5, 6.25, 8, 10 };
            double[] y = { 0.579, 0.642, 0.704, 0.757, 0.801, 0.830, 0.871, 0.897, 0.917, 0.934, 0.947 };
            if (ar >= 10) return 0.947 + 0.053 * (1 - 10 / ar);
            for (int i = 1; i < x.Length; i++)
                if (ar <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (ar - x[i - 1]) / (x[i] - x[i - 1]);
            return y[0];
        }

        private static double Get(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

        private static Vec3 Axis(int i) => i == 0 ? new Vec3(1, 0, 0) : i == 1 ? new Vec3(0, 1, 0) : new Vec3(0, 0, 1);

        private static Vec3 Make(int i, double a, int j, double b, int k, double c)
        {
            var r = new double[3];
            r[i] = a;
            r[j] = b;
            r[k] = c;
            return new Vec3(r[0], r[1], r[2]);
        }

        /// <summary>Its added mass along its body axes (kg) in a fluid of density ρ.</summary>
        public Vec3 AddedMass(double rho)
        {
            double small = Math.Min(SideA, SideB), large = Math.Max(SideA, SideB);
            double share = FiniteSpan ? AddedMassShare(large / small) : 1;
            double across = share * rho * Math.PI / 4 * small * small * large;
            double h2 = Thickness / 2;
            return Make(Normal, across, AxisA, Math.PI * rho * h2 * h2 * SideB, AxisB, Math.PI * rho * h2 * h2 * SideA);
        }

        /// <summary>Its added moment of inertia about its body axes (kg·m²): a strip's π/128·ρ·c⁴ per span, about either side.</summary>
        public Vec3 AddedInertia(double rho)
        {
            double share = FiniteSpan ? AddedMassShare(Math.Max(SideA, SideB) / Math.Min(SideA, SideB)) : 1;
            // about axis A the B side sweeps (its chord is B, its span A), and the other way round
            double aboutA = share * Math.PI / 128 * rho * Math.Pow(SideB, 4) * SideA;
            double aboutB = share * Math.PI / 128 * rho * Math.Pow(SideA, 4) * SideB;
            return Make(Normal, 0, AxisA, aboutA, AxisB, aboutB);
        }

        /// <summary>
        /// The fluid's force and torque on the plate now, added to <paramref name="body"/>'s: lift, drag, the rotation's damping,
        /// the added mass's coupling and moment, buoyancy.
        /// </summary>
        public void Apply(RigidBody body, double rho, Vec3 wind, Vec3 gravity)
        {
            if (!(rho > 0)) return;
            var q = body.Orientation;
            var arm = q.Rotate(Centre);
            var vb = q.InverseRotate(body.Velocity + body.AngularVelocity.Cross(arm) - wind);
            var wb = q.InverseRotate(body.AngularVelocity);
            double vn = Get(vb, Normal), va = Get(vb, AxisA), vbb = Get(vb, AxisB);
            double u = Math.Sqrt(va * va + vbb * vbb), speed = Math.Sqrt(u * u + vn * vn);
            var n = Axis(Normal);
            double da = u > 1e-9 ? va / u : 1, db = u > 1e-9 ? vbb / u : 0;
            var d = Axis(AxisA) * da + Axis(AxisB) * db;   // the chord: along its motion in its plane
            var e = d.Cross(n);                             // the span: across it
            double chord = Math.Max(Math.Min(SideA, SideB), SideA * Math.Abs(da) + SideB * Math.Abs(db));
            double span = Area / chord, aspect = span / chord;
            double we = wb.Dot(e);
            double nu = Nu(rho);
            // the lifting line's AR/(AR + 2) on the translation's lift, the attached flow of a glide; not on the rotation's
            double kl = FiniteSpan ? aspect / (aspect + 2) : 1;
            double cd90 = double.IsNaN(DragBroadside) ? (FiniteSpan ? BroadsideDrag(aspect) : 2.0) : DragBroadside;
            double damping = double.IsNaN(DragDamping) ? cd90 : DragDamping;
            double cd0 = double.IsNaN(DragEdge)
                ? Math.Max(1.1 * Thickness / chord, 2 * 1.328 / Math.Sqrt(Math.Max(1, speed * chord / nu)))
                : DragEdge;

            // lift from the circulation: ρ·Γ·(u·n − v·d) over the span
            double gamma = (speed > 1e-12 ? -LiftTranslation * kl * chord * u * vn / speed : 0) + 0.5 * LiftRotation * chord * chord * we;
            var lift = (n * u - d * vn) * (rho * span * gamma);
            // drag against the motion
            double sin2 = speed > 1e-12 ? vn * vn / (speed * speed) : 0;
            var drag = vb * (-0.5 * rho * Area * (cd0 * (1 - sin2) + cd90 * sin2) * speed);

            // the rotation damped
            var torque = Vec3.Zero;
            double wa = Get(wb, AxisA), wB = Get(wb, AxisB), wn = Get(wb, Normal);
            if (!double.IsNaN(Mu1))
            {
                // 2005b's fitted torque about the span, U = √((ρs/ρf − 1)·g·b), L = a
                double half = chord / 2, mass = body.Mass;
                double rhoS = mass / Math.Max(1e-12, Solid);
                double scale = Math.Sqrt(Math.Max(0, rhoS / rho - 1) * gravity.Length * Thickness / 2) / half;
                torque -= e * (Math.PI * rho * Math.Pow(half, 4) * span * (Mu1 * scale + Mu2 * Math.Abs(we)) * we);
            }
            else
            {
                // each patch of the face pressed by its own normal speed (2005a's (6.11), over the face): the uniform part
                // gives no torque about the centre, a turn's speed across the face does
                for (int i = 0; i < GaussX.Length; i++)
                    for (int j = 0; j < GaussX.Length; j++)
                    {
                        double xa = GaussX[i] * SideA / 2, xb = GaussX[j] * SideB / 2, w = GaussW[i] * GaussW[j] * Area / 4;
                        double vp = vn + wa * xb - wB * xa;
                        double f = -0.5 * rho * damping * Math.Abs(vp) * vp * w;
                        // p × (f·n) with p = xa·A + xb·B: xb·f along A, −xa·f along B
                        torque += Axis(AxisA) * (xb * f) - Axis(AxisB) * (xa * f);
                    }
            }

            // a spin in its own plane rubs its faces
            {
                double r3 = 0;
                for (int i = 0; i < GaussX.Length; i++)
                    for (int j = 0; j < GaussX.Length; j++)
                    {
                        double xa = GaussX[i] * SideA / 2, xb = GaussX[j] * SideB / 2, w = GaussW[i] * GaussW[j] * Area / 4;
                        double r = Math.Sqrt(xa * xa + xb * xb);
                        r3 += r * r * r * w;
                    }

                torque -= n * (0.5 * rho * cd0 * Math.Abs(wn) * wn * r3);
            }

            // the fluid it carries: Ma·(ω × V) − ω × (Ma·V) and the moment (Ma·V) × V that turns it broadside, and the gyroscopic
            // term of its added inertia; its acceleration with that mass added is Inertial's
            var ma = AddedMass(rho);
            var ia = AddedInertia(rho);
            var p = Mul(ma, vb);
            var kirchhoff = Mul(ma, wb.Cross(vb)) - wb.Cross(p);
            torque += p.Cross(vb) * IdealMomentShare - wb.Cross(Mul(ia, wb));

            var force = lift + drag + kirchhoff;
            var world = q.Rotate(force) - gravity * (rho * Solid);   // and what it displaces lifts it
            body.Force += world;
            body.Torque += q.Rotate(torque) + arm.Cross(world);
            double alpha = speed > 1e-12 ? Math.Asin(Math.Min(1, Math.Abs(vn) / speed)) : 0;
            Last = new PlateLoads(q.Rotate(lift), q.Rotate(drag), q.Rotate(torque), alpha, gamma);
        }

        /// <summary>
        /// Its acceleration with the fluid it carries: the force and torque on <paramref name="body"/> (all of them, about to
        /// move it) felt along each body axis with that axis's added mass and inertia, (m + m_a)·a = F.
        /// </summary>
        public void Inertial(RigidBody body, double rho) => Settle(body, rho, 1, false, false, Vec3.Zero, Vec3.Zero);

        /// <summary>
        /// The force and torque on <paramref name="body"/> (all of them, about to move it over <paramref name="dt"/>) as it
        /// really moves: in flight felt with the fluid it carries, (m + m_a)·a = F; near a fixed surface (a point on it and its
        /// normal) with the air film between pressing and shearing its face. Touching something, it carries no fluid (the
        /// contact holds its whole weight) and the film only damps the motion it has.
        /// </summary>
        public void Settle(RigidBody body, double rho, double dt, bool touched, bool near, Vec3 surfacePoint, Vec3 surfaceNormal)
        {
            if (!(rho > 0) || !(dt > 0)) return;
            var q = body.Orientation;
            var f = q.InverseRotate(body.Force);
            var t = q.InverseRotate(body.Torque);
            double m = body.Mass;
            var inertia = body.Inertia;   // a box's principal axes are its own
            var ma = touched ? Vec3.Zero : AddedMass(rho);
            var ia = touched ? Vec3.Zero : AddedInertia(rho);
            int nn = Normal, aa = AxisA, bb = AxisB;
            var v = q.InverseRotate(body.Velocity);
            var w = q.InverseRotate(body.AngularVelocity);

            // the three ways it moves across its face: along its normal, turning about either side
            double[] x = { Get(v, nn), Get(w, aa), Get(w, bb) };
            double[] own = { m + Get(ma, nn), Get(inertia, aa) + Get(ia, aa), Get(inertia, bb) + Get(ia, bb) };
            var film = new double[3, 3];   // its damping
            var held = new double[3, 3];   // the film's air it must push out with it (its added mass, ∝ 1/h)
            double gap = double.NaN;
            if (near)
            {
                double mu = rho * Nu(rho);
                var n = q.Rotate(Axis(nn));
                double facing = n.Dot(surfaceNormal);
                double side = facing >= 0 ? 1 : -1;   // the face toward the surface looks along −side·N
                double reach = Math.Min(SideA, SideB);
                FilmGrid();
                int cells = _fa * _fb;
                double da = SideA / _fa, db = SideB / _fb, cell = da * db;
                for (int i = 0; i < _fa; i++)
                    for (int j = 0; j < _fb; j++)
                    {
                        int k = i * _fb + j;
                        double ra = Get(Centre, aa) - SideA / 2 + (i + 0.5) * da, rb = Get(Centre, bb) - SideB / 2 + (j + 0.5) * db;
                        var local = Make(nn, Get(Centre, nn), aa, ra, bb, rb);
                        double h = Math.Max(0, (body.Position + q.Rotate(local) - surfacePoint).Dot(surfaceNormal) - Thickness / 2 * Math.Abs(facing));
                        gap = double.IsNaN(gap) ? h : Math.Min(gap, h);
                        _gap[k] = h + Waviness;
                        // what each of its three motions moves this cell toward the surface
                        _t0[k] = -side;
                        _t1[k] = -side * rb;
                        _t2[k] = side * ra;
                    }

                // a thin film while the gap is small beside the face: faded out between half and all of its shorter side
                double s = (gap - reach / 2) / (reach / 2);
                double fade = s <= 0 ? 1 : s >= 1 ? 0 : 1 - s * s * (3 - 2 * s);
                if (fade > 0)
                {
                    // Reynolds: −∇·(h³/12μ ∇p) = v toward the surface, p = 0 at the edges where the air leaves; the outflow's
                    // inertia as μ + ρ·v·h/6 (2ρ·v²/h² on an even gap; an inflow's speeds cancel at its middle). Its pressure
                    // for each motion gives the film's damping; −∇·(h/ρ ∇p) = v̇ the air it must push out with it (ρ·v̇/h even).
                    for (int k = 0; k < cells; k++)
                    {
                        double toward = x[0] * _t0[k] + x[1] * _t1[k] + x[2] * _t2[k], h = _gap[k];
                        _cond[k] = h * h * h / (12 * (mu + (toward > 0 ? rho * toward * h / 6 : 0)));
                    }

                    FilmMatrix(film, fade);
                    if (!touched)
                    {
                        for (int k = 0; k < cells; k++) _cond[k] = _gap[k] / rho;
                        FilmMatrix(held, fade);
                    }
                }

                // the face sliding over the surface shears the air between (Couette), μ·u/h on each cell
                var shear = Vec3.Zero;
                var shearTorque = Vec3.Zero;
                double sheared = 0;
                if (fade > 0)
                    for (int i = 0; i < _fa; i++)
                        for (int j = 0; j < _fb; j++)
                        {
                            double ra = Get(Centre, aa) - SideA / 2 + (i + 0.5) * da, rb = Get(Centre, bb) - SideB / 2 + (j + 0.5) * db;
                            var local = Make(nn, Get(Centre, nn), aa, ra, bb, rb);
                            double a = fade * cell * mu / _gap[i * _fb + j];
                            var slide = v + w.Cross(local);
                            var tangential = Make(nn, 0, aa, -Get(slide, aa) * a, bb, -Get(slide, bb) * a);
                            shear += tangential;
                            shearTorque += local.Cross(tangential);
                            sheared += a;
                        }

                // never more than stops its slide within the step
                double limit = m / dt;
                if (sheared > limit)
                {
                    shear *= limit / sheared;
                    shearTorque *= limit / sheared;
                }

                f += shear;
                t += shearTorque;
            }

            // implicit in the film: (M + dt·C)·x' = M·x + dt·G in flight; touching, (M + dt·C)·x' = M·x, its weight the contact's
            double[] force = { Get(f, nn), Get(t, aa), Get(t, bb) };
            var lhs = new double[3, 3];
            var rhs = new double[3];
            for (int r = 0; r < 3; r++)
            {
                for (int cc = 0; cc < 3; cc++)
                {
                    double mass = held[r, cc] + (r == cc ? own[r] : 0);
                    lhs[r, cc] = mass + dt * film[r, cc];
                    rhs[r] += mass * x[cc];
                }

                if (!touched) rhs[r] += dt * force[r];
            }

            var next = Solve(lhs, rhs);
            double[] bare = { m, Get(inertia, aa), Get(inertia, bb) };
            double pressed = 0;   // the film's push along its normal
            for (int r = 0; r < 3; r++)
            {
                // what its own mass and inertia must feel to move that way
                double felt = bare[r] * (next[r] - x[r]) / dt;
                force[r] = touched ? force[r] + felt : felt;
            }

            if (near)
                for (int cc = 0; cc < 3; cc++)
                    pressed -= film[0, cc] * next[cc] + held[0, cc] * (next[cc] - x[cc]) / dt;

            var fo = Make(nn, force[0], aa, Get(f, aa), bb, Get(f, bb));
            var to = Make(nn, Get(t, nn), aa, force[1], bb, force[2]);
            if (!touched)
            {
                // across its plane and its spin in its plane, the fluid it carries as before
                fo = Make(nn, force[0], aa, Get(f, aa) * m / (m + Get(ma, aa)), bb, Get(f, bb) * m / (m + Get(ma, bb)));
                to = Make(nn, Get(t, nn) * Get(inertia, nn) / (Get(inertia, nn) + Get(ia, nn)), aa, force[1], bb, force[2]);
            }

            body.Force = q.Rotate(fo);
            body.Torque = q.Rotate(to);
            if (near)
                Last = new PlateLoads(Last.Lift, Last.Drag, Last.Torque, Last.AngleOfAttack, Last.Circulation, q.Rotate(Axis(nn) * pressed), gap);
        }

        // the film's grid over the face: cells along its longer side, as many across as keep them square
        private const int FilmCells = 24;
        private int _fa, _fb;
        private double[] _gap = Array.Empty<double>(), _cond = Array.Empty<double>(), _t0 = Array.Empty<double>(), _t1 = Array.Empty<double>(), _t2 = Array.Empty<double>();
        private double[] _band = Array.Empty<double>(), _rhs = Array.Empty<double>(), _p = Array.Empty<double>();

        private void FilmGrid()
        {
            if (_fa > 0) return;
            double size = Math.Max(SideA, SideB) / FilmCells;
            _fa = Math.Max(3, (int)Math.Round(SideA / size));
            _fb = Math.Max(3, (int)Math.Round(SideB / size));
            int cells = _fa * _fb;
            _gap = new double[cells];
            _cond = new double[cells];
            _t0 = new double[cells];
            _t1 = new double[cells];
            _t2 = new double[cells];
            _band = new double[cells * (_fb + 1)];
            _rhs = new double[cells];
            _p = new double[cells];
        }

        /// <summary>
        /// −∇·(c ∇p) = t over the face's cells with p = 0 past its edges (finite volumes, the faces' conductance harmonic, an edge
        /// half a cell away), solved for each motion's t; <paramref name="into"/>[q, r] += fade·∫ p_r·t_q.
        /// </summary>
        private void FilmMatrix(double[,] into, double fade)
        {
            int cells = _fa * _fb, w = _fb;
            double da = SideA / _fa, db = SideB / _fb, cell = da * db;
            Array.Clear(_band, 0, _band.Length);
            for (int i = 0; i < _fa; i++)
                for (int j = 0; j < _fb; j++)
                {
                    int k = i * _fb + j;
                    double c = _cond[k], diag = 0;
                    // across A: faces db long, centres da apart; across B: faces da long, centres db apart
                    diag += i > 0 ? Link(k, k - _fb, c, db / da, w) : 2 * c * db / da;
                    diag += i < _fa - 1 ? Harmonic(c, _cond[k + _fb]) * db / da : 2 * c * db / da;
                    diag += j > 0 ? Link(k, k - 1, c, da / db, w) : 2 * c * da / db;
                    diag += j < _fb - 1 ? Harmonic(c, _cond[k + 1]) * da / db : 2 * c * da / db;
                    _band[k * (w + 1)] = diag;
                }

            Cholesky(_band, cells, w);
            for (int r = 0; r < 3; r++)
            {
                var tr = r == 0 ? _t0 : r == 1 ? _t1 : _t2;
                for (int k = 0; k < cells; k++) _rhs[k] = tr[k] * cell;
                Substitute(_band, cells, w, _rhs, _p);
                for (int qq = 0; qq < 3; qq++)
                {
                    var tq = qq == 0 ? _t0 : qq == 1 ? _t1 : _t2;
                    double sum = 0;
                    for (int k = 0; k < cells; k++) sum += _p[k] * tq[k];
                    into[qq, r] += fade * sum * cell;
                }
            }
        }

        private static double Harmonic(double a, double b) => a + b > 0 ? 2 * a * b / (a + b) : 0;

        private double Link(int k, int lower, double c, double ratio, int w)
        {
            double g = Harmonic(c, _cond[lower]) * ratio;
            _band[k * (w + 1) + (k - lower)] = -g;
            return g;
        }

        // a symmetric positive definite band, its lower half stored a[k·(w + 1) + d] = A[k, k − d]: Cholesky in place
        private static void Cholesky(double[] a, int n, int w)
        {
            int s = w + 1;
            for (int k = 0; k < n; k++)
            {
                double d = a[k * s];
                for (int m = Math.Max(0, k - w); m < k; m++)
                {
                    double l = a[k * s + (k - m)];
                    d -= l * l;
                }

                double lkk = Math.Sqrt(Math.Max(d, 1e-300));
                a[k * s] = lkk;
                for (int r = k + 1; r <= Math.Min(n - 1, k + w); r++)
                {
                    double v = a[r * s + (r - k)];
                    for (int m = Math.Max(0, r - w); m < k; m++) v -= a[r * s + (r - m)] * a[k * s + (k - m)];
                    a[r * s + (r - k)] = v / lkk;
                }
            }
        }

        private static void Substitute(double[] a, int n, int w, double[] b, double[] x)
        {
            int s = w + 1;
            for (int k = 0; k < n; k++)
            {
                double v = b[k];
                for (int m = Math.Max(0, k - w); m < k; m++) v -= a[k * s + (k - m)] * x[m];
                x[k] = v / a[k * s];
            }

            for (int k = n - 1; k >= 0; k--)
            {
                double v = x[k];
                for (int r = k + 1; r <= Math.Min(n - 1, k + w); r++) v -= a[r * s + (r - k)] * x[r];
                x[k] = v / a[k * s];
            }
        }

        /// <summary>∫φ over the face (m⁴), ∇²φ = −1 inside and 0 on its edges, on the film's grid: an even gap's film force is (12μ·v/h³ + 2ρ·v²/h² + ρ·v̇/h) times it.</summary>
        public double FilmIntegral
        {
            get
            {
                FilmGrid();
                int cells = _fa * _fb;
                for (int k = 0; k < cells; k++)
                {
                    _cond[k] = 1;
                    _t0[k] = 1;
                    _t1[k] = 0;
                    _t2[k] = 0;
                }

                var m = new double[3, 3];
                FilmMatrix(m, 1);
                return m[0, 0];
            }
        }


        private static double[] Solve(double[,] a, double[] b)
        {
            double det = a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
            var r = new double[3];
            for (int k = 0; k < 3; k++)
            {
                var m = (double[,])a.Clone();
                for (int i = 0; i < 3; i++) m[i, k] = b[i];
                r[k] = (m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0])) / det;
            }

            return r;
        }

        private static Vec3 Mul(Vec3 a, Vec3 b) => new Vec3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);

        // 6-point Gauss–Legendre over [−1, 1]
        private static readonly double[] GaussX = { -0.9324695142, -0.6612093865, -0.2386191861, 0.2386191861, 0.6612093865, 0.9324695142 };
        private static readonly double[] GaussW = { 0.1713244924, 0.3607615730, 0.4679139346, 0.4679139346, 0.3607615730, 0.1713244924 };
    }
}
