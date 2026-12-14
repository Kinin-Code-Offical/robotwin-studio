namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class SceneJoint
    {
        internal double WarmStep;
    }

    public sealed partial class SceneTether
    {
        internal double WarmStep;
    }

    public sealed partial class SceneCoupling
    {
        internal double WarmStep;
    }

    public sealed partial class SceneHold
    {
        internal double WarmStep;
    }

    /// <summary>
    /// [adim-degisimi] A substep starts from the impulses the last one ended with: the same forces go on. They are forces times that
    /// substep's length, so in a substep of another length (an adaptive step, a linkage at its own finer one) they are brought to this
    /// one's. Taken as they were, half or twice the push went in at every change of length, and a slider crank that kept changing lost a
    /// part in a thousand of its energy in two seconds, one with a rod as long as its crank nearly all of it.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private void FitWarmStarts(double h)
        {
            // what sleeps, or waits for its own rate's turn, keeps its impulses with the substep they are of
            foreach (var j in Joints)
            {
                if (j.WarmStep == h || !j.Enabled || j.Broken || JointAsleep(j)) continue;
                if (j.WarmStep > 0)
                {
                    double s = h / j.WarmStep;
                    j.PointImpulse *= s;
                    j.PointCoupled *= s;
                    for (int i = 0; i < j.Impulse.Length; i++) j.Impulse[i] *= s;
                }

                j.WarmStep = h;
            }

            foreach (var t in Tethers)
            {
                if (t.WarmStep == h) continue;
                int a = TetherSlot(t.A), b = TetherSlot(t.B);
                if (a >= -1 && b >= -1 && (a >= 0 || b >= 0) && TetherAsleep(a, b)) continue;
                if (t.WarmStep > 0)
                {
                    double s = h / t.WarmStep;
                    t.Impulse *= s;
                    for (int i = 0; i < t.RopeImpulse.Length; i++) t.RopeImpulse[i] *= s;
                }

                t.WarmStep = h;
            }

            foreach (var c in Couplings)
            {
                if (c.WarmStep == h || JointAsleep(c.A) && JointAsleep(c.B)) continue;
                if (c.WarmStep > 0)
                {
                    c.Impulse *= h / c.WarmStep;
                    c.ImpulseHi *= h / c.WarmStep;
                }

                c.WarmStep = h;
            }

            foreach (var o in Holds)
            {
                if (o.WarmStep == h || o.Body.Slot >= 0 && Asleep(o.Body.Slot)) continue;
                if (o.WarmStep > 0) o.Impulse *= h / o.WarmStep;
                o.WarmStep = h;
            }
        }
    }
}
