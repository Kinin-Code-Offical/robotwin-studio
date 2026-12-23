using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [objs] Ready-made parts in the world physics: propellers on motor shafts (thrust
    /// T = k_T·ω² along the hub axis, drag torque Q = k_Q·ω² on the hub that the shaft drive —
    /// and so the motor — has to overcome), omni and mecanum wheels (rollers round their rims that
    /// hold along their own axis alone, in the contact itself), and ball casters.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class PropMount
        {
            public Item It = null!;
            public ReadyPartSpec Spec = null!;
            public Propeller Prop = null!;
            public Item? Motor;
            public double LastSpeed;
            public double Load;
        }

        private readonly List<(Item It, ReadyPartSpec Spec)> _propItems = new List<(Item, ReadyPartSpec)>();
        private readonly List<PropMount> _props = new List<PropMount>();

        /// <summary>
        /// What a free roller takes to turn, of the load it bears: a plastic roller of 7 mm on a steel pin of 1 mm (μ 0.2) 3 %, its rubber's rolling 1 %.
        /// </summary>
        private const double RollerDrag = 0.04;

        /// <summary>Body of a ready part whose contact behaviour differs from a plain solid.</summary>
        private SceneBody ReadyBody(WorldObject o, WorldBodyGeometry g, Vec3 size, double mass, Item it)
        {
            var spec = ReadyParts.Of(o);
            switch (g.Shape)
            {
                case "prop-z":
                {
                    // The swept disc (what the spinning blades occupy), with the blades' own inertia.
                    double r = Math.Max(size.X, size.Y) / 2, h = Math.Max(0.002, size.Z);
                    var b = SceneBody.Cylinder(o.Id, r, h, mass, default, "nylon");
                    double iax = spec?.AxialInertia ?? 0.5 * mass * r * r;
                    b.Inertia = new Vec3(iax * 0.5, iax * 0.5, iax);
                    return b;
                }

                case "caster":
                {
                    // Low-friction contact points on the lower half of the ball, the housing above.
                    var b = SceneBody.Box(o.Id, size, mass, default, "ptfe");
                    double rb = (spec?.Diameter ?? size.Z * 0.75) / 2;
                    var ball = new Vec3(0, 0, rb) - it.Centre;
                    var pts = new List<Vec3> { ball - Vec3.UnitZ * rb };
                    foreach (double th in new[] { 0.5, 1.0 })
                    {
                        for (int k = 0; k < 8; k++)
                        {
                            double ph = k * Math.PI / 4 + th;
                            pts.Add(ball + new Vec3(Math.Sin(th) * Math.Cos(ph), Math.Sin(th) * Math.Sin(ph), -Math.Cos(th)) * rb);
                        }
                    }

                    double hx = size.X / 2, hy = size.Y / 2, top = size.Z / 2;
                    foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) pts.Add(new Vec3(sx * hx, sy * hy, top));
                    b.Shape = CollisionShape.Points(Array.Empty<Vec3>(), pts);
                    return b;
                }

                default:
                {
                    // [rulo-cekisi] Omni / mecanum: rubber rollers round the rim, holding along their own axis (Mechanics/PhysicsScene.Rollers.cs)
                    double r = Math.Max(size.X, size.Z) / 2, w = size.Y;
                    var b = SceneBody.Cylinder(o.Id, r, w, mass, default, "rubber");
                    it.ShapeTurn = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                    double lean = (spec?.RollerAngleDeg ?? 90) * Math.PI / 180;
                    b.Rollers = new RimRollers(spec?.Kind == ReadyPartKind.MecanumWheel && spec.Hand < 0 ? Math.PI - lean : lean, RollerDrag);
                    double iax = spec?.AxialInertia ?? 0.5 * mass * r * r;
                    b.Inertia = new Vec3(iax * 0.55, iax * 0.55, iax);
                    return b;
                }
            }
        }

        private void RegisterReady(WorldObject o, Item it)
        {
            var spec = ReadyParts.Of(o);
            if (spec == null) return;
            if (spec.Kind == ReadyPartKind.Propeller) _propItems.Add((it, spec));
            else if (spec.IsWheel || spec.Kind == ReadyPartKind.BallCaster)
            {
                // Catalogue inertia (tyre mass sits at the rim).
                double iax = spec.AxialInertia;
                if (spec.IsWheel) it.Body.Inertia = new Vec3(iax * 0.55, iax * 0.55, iax);
            }
        }

        /// <summary>After the joints exist: propellers on their shafts, rotors sized to the motor they belong to.</summary>
        private void FinishReady(WorldDocument world)
        {
            foreach (var (it, spec) in _propItems)
            {
                var prop = new Propeller
                {
                    Body = it.Body,
                    Mount = Vec3.Zero,
                    Axis = Vec3.UnitZ,
                    Diameter = spec.Diameter,
                    ThrustCoefficient = PropellerAero.ThrustPerOmega2(spec),
                    TorqueCoefficient = PropellerAero.TorquePerOmega2(spec),
                    SpinDirection = spec.Hand,
                    Pitch = spec.Pitch,   // [aero] thrust falls with the advance ratio in forward flight
                    AreaRatio = spec.AreaRatio,   // [pervane-kavitasyon] a B-series screw in water
                    Blades = spec.Blades
                };
                Scene.Propellers.Add(prop);
                var mount = world.Joints.FirstOrDefault(j => string.Equals(j.ObjectA, it.Object.Id, StringComparison.OrdinalIgnoreCase) && j.ObjectB != null);
                var pm = new PropMount { It = it, Spec = spec, Prop = prop, Motor = mount?.ObjectB != null && _items.TryGetValue(mount.ObjectB, out var m) ? m : null };
                _props.Add(pm);
                // The circuit starts from its DC operating point, where an unloaded motor already runs at
                // full speed; a motor carrying a propeller starts from rest together with its hub instead.
                pm.Motor?.Motor?.Reset();
            }

            // A rotor stands for the motor's own spinning parts: it is part of the motor's catalogue mass.
            var done = new HashSet<Item>();
            foreach (var j in world.Joints)
            {
                if (j.ObjectB == null || string.IsNullOrEmpty(j.PortB)) continue;
                var spec = ReadyParts.Of(world.Find(j.ObjectA));
                if (spec == null || !spec.MountsOnShaft || !_items.TryGetValue(j.ObjectB, out var parent)) continue;
                if (parent.Rotor == null || parent.PortName != j.PortB || !done.Add(parent)) continue;
                var rotor = parent.Rotor;
                if (spec.Kind == ReadyPartKind.Propeller)
                {
                    double light = Math.Max(0.0006, Math.Min(rotor.Mass, 0.2 * parent.Body.Mass));
                    if (light < rotor.Mass) rotor.SetMassProperties(MassProperties.Cylinder(light, 0.006, 0.006));
                }

                if (parent.Body.Mass > 2.5 * rotor.Mass && !parent.Body.IsStatic)
                {
                    double k = Math.Max(0.3, Math.Min(1, (parent.Body.Mass - rotor.Mass) / parent.Body.Mass));
                    parent.Body.Mass *= k;
                    parent.Body.Inertia = parent.Body.Inertia * k;
                }
            }
        }

        /// <summary>Every step: propeller speeds from their hubs.</summary>
        private void DriveReady()
        {
            foreach (var pm in _props)
            {
                var b = pm.It.Body;
                double w = b.AngularVelocity.Dot(b.Orientation.Rotate(Vec3.UnitZ));
                pm.Prop.AngularVelocity = pm.Spec.Hand * w;
                PropBladeDrag(pm);   // [drag] Sandbox/WorldPhysics.Drag.cs
            }
        }

        private HashSet<SceneBody> AssemblyOf(SceneBody b)
        {
            var set = new HashSet<SceneBody> { b };
            foreach (var (x, y) in Scene.NoCollide)
            {
                if (x == b) set.Add(y);
                else if (y == b) set.Add(x);
            }

            if (b.PieceOf != 0)
                foreach (var other in Scene.Bodies)
                    if (other.PieceOf == b.PieceOf) set.Add(other);

            return set;
        }

        // ================================================================ readouts

        /// <summary>Propeller on an object: speed (rpm, signed: + = its working direction), thrust (N), drag torque (N·m), shaft power (W).</summary>
        public (double Rpm, double Thrust, double Torque, double Power)? PropReadout(string objectId)
        {
            foreach (var pm in _props)
            {
                if (!string.Equals(pm.It.Object.Id, objectId, StringComparison.OrdinalIgnoreCase)) continue;
                double w = pm.Prop.AngularVelocity;
                return (w * 60 / (2 * Math.PI), pm.Prop.Thrust, pm.Prop.DragTorque, Math.Abs(pm.Prop.DragTorque * w));
            }

            return null;
        }

        /// <summary>
        /// [air-disk] A propeller's disc: its axis in its own body's frame (its thrust along it, its slipstream against it) and its
        /// diameter (m); null for any other object.
        /// </summary>
        public (Vec3 AxisInBody, double Diameter)? PropDisk(string objectId)
        {
            foreach (var pm in _props)
                if (string.Equals(pm.It.Object.Id, objectId, StringComparison.OrdinalIgnoreCase) && ReferenceEquals(pm.Prop.Body, pm.It.Body))
                    return (pm.Prop.Axis.Normalized(), pm.Prop.Diameter);
            return null;
        }

        /// <summary>Spin of a ready part about its hub axis (rad/s, absolute), or NaN.</summary>
        public double HubSpeed(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it)) return double.NaN;
            var spec = ReadyParts.Of(it.Object);
            if (spec == null) return double.NaN;
            var axis = it.Body.Orientation.Rotate(Vec3.UnitZ);
            return it.Body.AngularVelocity.Dot(axis);
        }

        /// <summary>Omni/mecanum wheel: what its rollers bear (N) and hold along the ones on the floor (N), the mean of the last step.</summary>
        public (double Normal, double Traction, bool Contact)? RollerReadout(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Body.Rollers == null) return null;
            return (it.Body.RollerLoad, it.Body.RollerPull, it.Body.RollerLoad > 0);
        }

        /// <summary>Linear velocity of an object's body (m/s), for Doppler of its sounds.</summary>
        public Vec3 VelocityOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.Body.Velocity : Vec3.Zero;
    }
}
