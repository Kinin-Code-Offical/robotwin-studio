using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[couple] The world's gears, belts and lead screws as constraints between its joints (Sandbox/WorldCoupling.cs).</summary>
    public sealed partial class WorldPhysics
    {
        private readonly Dictionary<string, SceneCoupling> _couplings = new Dictionary<string, SceneCoupling>(StringComparer.Ordinal);

        private void CoupleJoints(WorldDocument world)
        {
            if (world.Couplings == null) return;
            foreach (var c in world.Couplings)
            {
                // A side is a world joint, or a motor's rotor (the scene joint "object:shaft" the motor turns).
                var a = Scene.Joints.FirstOrDefault(s => s.Id == c.JointA);
                var b = Scene.Joints.FirstOrDefault(s => s.Id == c.JointB);
                if (a == null || b == null || ReferenceEquals(a, b)) continue;
                var wa = world.Joints.FirstOrDefault(j => j.Id == c.JointA) ?? new WorldJoint { Id = a.Id, Kind = a.Kind == JointKind.Slider ? WorldJointKind.Slider : WorldJointKind.Hinge };
                var wb = world.Joints.FirstOrDefault(j => j.Id == c.JointB) ?? new WorldJoint { Id = b.Id, Kind = b.Kind == JointKind.Slider ? WorldJointKind.Slider : WorldJointKind.Hinge };
                if (c.Ratio(wa.Kind, wb.Kind) is not { } ratio) continue;
                var coupling = Scene.AddCoupling(a, b, ratio, c.Id);
                coupling.Efficiency = c.EfficiencyFor(wa.Kind, wb.Kind);
                if (c.Kind == WorldCoupling.Cam)
                {
                    // [cam] the follower stands where it was put at the shaft's present angle: lift is measured from there
                    var cam = c;
                    double rest = b.Angle - cam.CamLift(a.Angle).Value;
                    coupling.Profile = th =>
                    {
                        var (v, s) = cam.CamLift(th);
                        return (v + rest, s);
                    };
                }
                bool hingeB = wb.Kind == WorldJointKind.Hinge;
                coupling.Backlash = Math.Max(0, hingeB ? c.Backlash * Math.PI / 180 : c.Backlash / 1000);
                if (c.Kind == WorldCoupling.Belt && c.BeltStiffness > 0)
                {
                    double k = c.BeltStiffness * 1000, r = c.SizeB / 2000;   // N/m along the span; the driven pulley's radius
                    coupling.Stiffness = hingeB && r > 0 ? k * r * r : k;   // at a pulley, N·m/rad
                }
                _couplings[c.Id] = coupling;
                if (c.Kind == WorldCoupling.Gear && wa.Kind == WorldJointKind.Hinge && wb.Kind == WorldJointKind.Hinge) KeepGearMesh(world, c, wa, wb);
                // The parts in it (a pinion and its rack, which neither joint moves when the rack is fixed) are clear of each other too.
                if (c.PulleyA != null && c.PulleyB != null && _items.TryGetValue(c.PulleyA, out var pa) && _items.TryGetValue(c.PulleyB, out var pb))
                    Scene.NoCollide.Add((pa.Body, pb.Body));
                // The gear blanks overlap where their teeth mesh, a nut surrounds its screw: the coupling is their contact.
                // Everything fixed to one side (the gear on its shaft, the nut on its carriage) is clear of the other.
                foreach (var x in Rigid(a.ChildBody))
                    foreach (var y in Rigid(b.ChildBody))
                        if (!ReferenceEquals(x, y)) Scene.NoCollide.Add((x, y));
            }
        }

        private sealed class GearPair
        {
            public GearMesh Mesh = null!;
            public double EA, NuA, EB, NuB, RadiusB;
            public double TeethB;   // [ses] the driven gear's teeth, for its mesh frequency
            public string GearA = string.Empty, GearB = string.Empty;   // [ses] the two gear parts, where it is heard
        }

        private readonly Dictionary<string, GearPair> _gearPairs = new Dictionary<string, GearPair>(StringComparer.Ordinal);

        /// <summary>[disli-temas] A gear coupling between two gear parts: their module, teeth, face width and materials.</summary>
        private void KeepGearMesh(WorldDocument world, WorldCoupling c, WorldJoint wa, WorldJoint wb)
        {
            // the gear on the joint's own part, or bolted to it (a gear on its shaft), with the coupling's teeth
            static WorldObject? Gear(WorldDocument w, WorldJoint j, double teeth)
            {
                var near = new List<string>();
                foreach (var id in new[] { j.ObjectA, j.ObjectB })
                {
                    if (id == null) continue;
                    near.Add(id);
                    foreach (var f in w.Joints)
                        if (f.Kind == WorldJointKind.Fixed && (f.ObjectA == id || f.ObjectB == id))
                            near.Add(f.ObjectA == id ? f.ObjectB ?? "" : f.ObjectA);
                }

                return near.Select(w.Find).FirstOrDefault(o => o != null && DriveParts.Of(o) is { Kind: DrivePartKind.Gear } s && Math.Abs(s.Teeth - teeth) < 0.5);
            }

            var ga = Gear(world, wa, c.SizeA);
            var gb = Gear(world, wb, c.SizeB);
            if (ga == null || gb == null || DriveParts.Of(ga) is not { } sa || DriveParts.Of(gb) is not { } sb || !(sa.Module > 0)) return;
            var ma = Analysis.Fem.StructuralMaterial.For(ga.Material);
            var mb = Analysis.Fem.StructuralMaterial.For(gb.Material);
            bool aFirst = sa.Teeth <= sb.Teeth;
            _gearPairs[c.Id] = new GearPair
            {
                Mesh = new GearMesh(sa.Module, aFirst ? sa.Teeth : sb.Teeth, aFirst ? sb.Teeth : sa.Teeth, Math.Max(1e-4, Math.Min(sa.Length, sb.Length))),
                EA = ma.E, NuA = ma.Nu, EB = mb.E, NuB = mb.Nu, RadiusB = sb.Module * sb.Teeth / 2,
                TeethB = sb.Teeth, GearA = ga.Id, GearB = gb.Id
            };
            KeepGearLife(c.Id, ga, sa, true);   // [yorulma-omur] each gear's teeth's bending fatigue (Sandbox/WorldPhysics.Life.cs)
            KeepGearLife(c.Id, gb, sb, false);
        }

        /// <summary>
        /// [disli-temas] A gear pair in mesh now: its teeth's nominal contact stress (Pa, ISO 6336-2 at the tangential force
        /// its load gives), that force (N), the share of the power it passes and its contact ratio; null for a coupling that
        /// is not two gear parts on hinges.
        /// </summary>
        public (double ContactStress, double TangentialForce, double Efficiency, double ContactRatio)? GearContact(string couplingId)
        {
            if (!_gearPairs.TryGetValue(couplingId, out var g) || !_couplings.TryGetValue(couplingId, out var c)) return null;
            double ft = Math.Abs(c.Load) / Math.Max(1e-9, g.RadiusB);
            return (g.Mesh.ContactStress(ft, g.EA, g.NuA, g.EB, g.NuB), ft, c.Efficiency, g.Mesh.ContactRatio.Total);
        }

        /// <summary>The gear couplings between two gear parts (their ids), for the world's sound.</summary>
        public IEnumerable<string> GearCouplings => _gearPairs.Keys;

        /// <summary>
        /// [ses] A gear pair's sound now: its tooth-mesh frequency (the driven gear's teeth times its turns a second, Hz), the power
        /// it passes (W) and its two gear parts; null for a coupling that is not two gear parts.
        /// </summary>
        public (double MeshHz, double Power, string GearA, string GearB)? GearNoise(string couplingId)
        {
            if (!_gearPairs.TryGetValue(couplingId, out var g) || !_couplings.TryGetValue(couplingId, out var c)) return null;
            double wb = Math.Abs(c.B.Speed);
            return (g.TeethB * wb / (2 * Math.PI), Math.Abs(c.Load) * wb, g.GearA, g.GearB);
        }

        /// <summary>The bodies fixed to this one, any number of fixed joints away (itself included).</summary>
        private HashSet<SceneBody> Rigid(SceneBody body)
        {
            var group = new HashSet<SceneBody> { body };
            var queue = new Queue<SceneBody>(group);
            while (queue.Count > 0)
            {
                var b = queue.Dequeue();
                foreach (var j in Scene.Joints)
                {
                    if (j.Kind != JointKind.Fixed || j.B == null) continue;
                    var other = ReferenceEquals(j.A, b) ? j.B : ReferenceEquals(j.B, b) ? j.A : null;
                    if (other != null && !other.IsStatic && group.Add(other)) queue.Enqueue(other);
                }
            }

            return group;
        }

        /// <summary>
        /// A coupling's load on its driven joint (N·m or N) and both joints' speeds (rad/s or m/s) while running; null when it
        /// was not built (a joint is missing, or the coupling does not fit them).
        /// </summary>
        public (double Load, double SpeedA, double SpeedB)? CouplingState(string id) =>
            _couplings.TryGetValue(id, out var c) ? (c.Load, c.A.Speed, c.B.Speed) : ((double, double, double)?)null;
    }
}
