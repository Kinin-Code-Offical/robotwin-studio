using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[per-surec] The world's state by ids (<see cref="IWorldState"/>).</summary>
    public sealed partial class WorldPhysics : IWorldState
    {
        public (double Angle, double Speed)? PortMotion(string objectId) => PortJoint(objectId) is { } joint ? (joint.Angle, joint.Speed) : null;

        /// <summary>An object of the design it was built from; null for one the run made.</summary>
        internal WorldObject? DocumentObject(string objectId) => _world?.Find(objectId);

        public ChainReading ChainOf(IReadOnlyCollection<string> objectIds)
        {
            var bodies = ChainBodies(objectIds);
            var place = new Dictionary<SceneBody, int>();
            for (int i = 0; i < bodies.Count; i++) place[bodies[i].Body] = i;
            var joints = Scene.Joints.Where(j => place.ContainsKey(j.ChildBody) && (j.ParentBody == null || place.ContainsKey(j.ParentBody))).ToList();
            var hung = new HashSet<SceneBody>(joints.Where(j => j.ParentBody != null).Select(j => j.ChildBody));
            string standing = objectIds.FirstOrDefault(id => BodiesOf(id).Any(b => !hung.Contains(b))) ?? objectIds.First();
            return new ChainReading(standing,
                bodies.Select(b => new ChainBody(b.Body.Id, b.ObjectId, _items.TryGetValue(b.ObjectId, out var it) && ReferenceEquals(it.Body, b.Body), b.Body.Position, b.Body.Orientation)).ToList(),
                joints.Select(j => new ChainJoint(j.Id, j.ParentBody == null ? -1 : place[j.ParentBody], place[j.ChildBody], j.AnchorP, j.AxisP, j.Angle)).ToList());
        }

        /// <summary>The bodies of some objects, in the order <see cref="ChainOf"/> gives them.</summary>
        internal List<(SceneBody Body, string ObjectId)> ChainBodies(IReadOnlyCollection<string> objectIds)
        {
            var ids = new HashSet<string>(objectIds, StringComparer.Ordinal);
            var found = new List<(SceneBody, string)>();
            foreach (var b in Scene.Bodies)
                if ((b.Tag as WorldObject ?? _world?.Find(b.Id.Split(':')[0])) is { } o && ids.Contains(o.Id))
                    found.Add((b, o.Id));
            return found;
        }

        public double? JointValue(string jointId) => Scene.Joints.FirstOrDefault(j => j.Id == jointId)?.Angle;
    }
}
