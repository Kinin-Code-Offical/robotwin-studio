using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [d6-8] How far the rigid-body solver's answer is from what it solves for, in a live run: the deepest a contact has gone
    /// into a body as a substep began (a contact is a stiff, damped spring, so a resting load presses in a little; a fast blow
    /// or too few substeps press in more), and the most a joint's two anchors have come apart (an exact joint keeps them
    /// together; a long chain, a heavy load on a light body or too few iterations let them drift).
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>[d6-8] The deepest contact penetration since the scene was made or <see cref="ResetAccuracy"/> (m).</summary>
        public double DeepestPenetration { get; private set; }

        /// <summary>[d6-8] The bodies that contact was between (ids), or empty.</summary>
        public string DeepestPenetrationBodies { get; private set; } = string.Empty;

        /// <summary>[d6-8] The most a joint's anchors have come apart since then, at a step's start (m).</summary>
        public double WorstJointDrift { get; private set; }

        /// <summary>[d6-8] The joint that drifted most (its id), or empty.</summary>
        public string WorstJointDriftJoint { get; private set; } = string.Empty;

        /// <summary>[d6-8] Starts the accuracy figures afresh.</summary>
        public void ResetAccuracy()
        {
            DeepestPenetration = 0;
            DeepestPenetrationBodies = string.Empty;
            WorstJointDrift = 0;
            WorstJointDriftJoint = string.Empty;
        }

        /// <summary>
        /// [d6-8] How far a joint's anchors are apart now (m): the parent's anchor and the child's, the slide along a slider's
        /// axis left out (that is its motion); 0 for a configurable joint (its locked axes are its own), a broken or disabled one.
        /// </summary>
        public static double JointDrift(SceneJoint j)
        {
            if (!j.Enabled || j.Broken || j.Kind == JointKind.Configurable) return 0;
            var child = j.ChildBody.ToWorld(j.AnchorC);
            var parent = j.ParentBody != null ? j.ParentBody.ToWorld(j.AnchorP) : j.AnchorP;
            var d = child - parent;
            if (j.Kind == JointKind.Slider)
            {
                var axis = j.WorldAxis;
                double len = axis.Length;
                if (len > 1e-12) d -= axis * (d.Dot(axis) / (len * len));
            }

            return d.Length;
        }

        /// <summary>[gecerlilik] The deepest contact of the last substep (m) and its bodies: what a resting load keeps pressed in.</summary>
        public double CurrentPenetration { get; private set; }

        public string CurrentPenetrationBodies { get; private set; } = string.Empty;

        /// <summary>[gecerlilik] The most a joint's anchors were apart as the last step began (m), and that joint.</summary>
        public double CurrentJointDrift { get; private set; }

        public string CurrentJointDriftJoint { get; private set; } = string.Empty;

        private void NoteContactDepths()
        {
            int deepest = -1;
            double depth = 0;
            for (int i = 0; i < _contactCount; i++)
                if (-_contacts[i].Sep > depth)
                {
                    depth = -_contacts[i].Sep;
                    deepest = i;
                }

            CurrentPenetration = depth;
            if (deepest < 0)
            {
                CurrentPenetrationBodies = string.Empty;
                return;
            }

            string Name(int k) => k >= 0 && k < Bodies.Count ? Bodies[k].Id : "floor";
            CurrentPenetrationBodies = Name(_contacts[deepest].A) + " · " + Name(_contacts[deepest].B);
            if (depth <= DeepestPenetration) return;
            DeepestPenetration = depth;
            DeepestPenetrationBodies = CurrentPenetrationBodies;
        }

        private void NoteJointDrift()
        {
            double worst = 0;
            string joint = string.Empty;
            for (int i = 0; i < Joints.Count; i++)
            {
                double d = JointDrift(Joints[i]);
                if (d <= worst) continue;
                worst = d;
                joint = Joints[i].Id;
            }

            CurrentJointDrift = worst;
            CurrentJointDriftJoint = joint;
            if (worst <= WorstJointDrift) return;
            WorstJointDrift = worst;
            WorstJointDriftJoint = joint;
        }
    }
}
