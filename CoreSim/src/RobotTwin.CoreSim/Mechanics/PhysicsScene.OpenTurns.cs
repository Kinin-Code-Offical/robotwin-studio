using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [ekli-firil] A joint is asked where its anchors will be at the substep's end, by the arcs they go on (Mechanics/PhysicsScene.ChainAims.cs), and the pushes that keep it closed bend those
    /// arcs in turn. That settles while a substep's arc is short; a radian of it feeds itself: two small parts hinged together and thrown about at 2000 rad/s, a splinter that hangs on a
    /// broken plate, went from a millijoule to no number at all in a tenth of a second, with nothing near them. A part whose middle goes round its joint takes a substep it turns a small part
    /// of a radian in, and the rest of the scene keeps its own (Mechanics/PhysicsScene.MultiRate.cs). What turns about its own middle (a wheel, a rotor, a propeller) has no such arc.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>How far a part may turn round a joint that is not at its middle in a substep (rad): the pair's energy is then good to a thousandth.</summary>
        private const double OpenTurn = 0.2;

        private void LimitOpenTurns()
        {
            foreach (var j in Joints)
            {
                if (!j.Enabled || j.Broken || SameWeldGroup(j.ParentSlot, j.ChildSlot)) continue;
                Limit(j.ChildBody, j);
                if (j.ParentBody != null) Limit(j.ParentBody, j);
            }

            void Limit(SceneBody b, SceneJoint j)
            {
                double turn = b.AngularVelocity.Length;
                if (!(turn * MaxSubstep > OpenTurn) || b.IsStatic || Asleep(b.Slot)) return;
                double limit = MaxSubstep;
                while (limit * turn > OpenTurn && limit > 2 * MinSubstep) limit /= 2;
                if (limit > b.TurnLimit || !OffCentre(SolverIndex(b.Slot), b.AngularVelocity / turn, j.WorldAnchor)) return;
                (b.TurnLimit, b.TurnKept) = (limit, TurnKeep);
            }
        }

        /// <summary>Whether a body's middle is off a line through <paramref name="at"/> by more than what it takes to turn the body about itself lets pass for round.</summary>
        private bool OffCentre(int solver, Vec3 axis, Vec3 at) =>
            MassOf(solver) * Across(CentreOf(solver) - at, axis).LengthSquared > 0.05 * axis.Dot(InertiaOf(solver) * axis);
    }
}
