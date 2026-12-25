using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [levha-yuk] What a contact gives as a spring. The soft step's spring is one of <see cref="ContactHertz"/> on a mass, and that was the mass a point sees
    /// where it is: under a beam's middle all of it, at its ends a quarter. So a rigid beam on three like posts bore 0.23, 0.54 and 0.23 of its weight on them, one
    /// on four a post at 0.41 for 0.26, where like springs under a rigid part say how it is shared.
    /// <para>
    /// Two parts that touch are one spring of their own (reduced) mass, wherever they touch, shared alike by the points of it that do (a hollow box has a good many a millimetre
    /// over the table its floor stands on). A part that rests on one other lies in it by g/(2πf)², a
    /// ball as a box, and one on several bears on each as on its like.
    /// </para>
    /// <para>
    /// What hangs on joints bears what they put on it as well. Its springs are of what it feels through them (<see cref="MassesThrough"/>, <see cref="SoftMass"/>), but in a machine of
    /// more than <see cref="MostAnswering"/> parts, where that is not known. There each point's stays of the mass it sees: by its own mass alone a wheel is as soft as a light trailer block,
    /// and a car hinged stiffly to twelve of them stood on them by a quarter.
    /// </para>
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private void ShareSprings()
        {
            for (int i = 0; i < _contactCount;)
            {
                int a = _contacts[i].SA, b = _contacts[i].SB, end = i, points = 0;
                for (; end < _contactCount && _contacts[end].SA == a && _contacts[end].SB == b; end++)
                    if (_contacts[end].TreadCount == 0 && _contacts[end].Sep <= Touching) points++;
                double inv = _state[a].InvMass + (b >= 0 ? _state[b].InvMass : 0), each = inv > 0 && !InLongChain(a) && !InLongChain(b) ? 1 / (inv * Math.Max(1, points)) : 0;
                for (; i < end; i++)
                {
                    int sk = _stackCount > 0 ? _stackOf[i] : -1;
                    if (!_contacts[i].Firm) _contacts[i].MassG = sk < 0 ? each : _stackPool[sk].Heaviest / Math.Max(1, points);
                }
            }
        }

        private bool InLongChain(int body) => body >= 0 && Hung(body) && _groupBodies[GroupOf(body)] > MostAnswering;
    }
}
