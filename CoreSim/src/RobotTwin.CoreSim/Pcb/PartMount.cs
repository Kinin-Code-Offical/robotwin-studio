using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Pcb
{
    /// <summary>
    /// [parca-kopma] What holds a part to its board, and the load it comes off at. A surface pad's solder carries 22 MPa over the pad,
    /// pulled or sheared: the one strength that says what SAC305 joints of chip resistors were measured at (0402 14.8 N, 0603 32.2 N, 0805 54.6 N, 1206 86.4 N).
    /// A lead through the board carries the lesser of its solder's 34.7 N + 27 N per millimetre of board (pins pulled out of SAC305,
    /// 78 N at 1.6 mm) and of its own copper at 250 MPa. The body rests on the board, so what tips it is held by the joints on the far
    /// side of the edge it turns over. Solder and copper flow: at the end every joint carries all it can.
    /// <para>All in the board's frame: metres from its middle, its lower face at z = 0.</para>
    /// </summary>
    public sealed class PartMount
    {
        /// <summary>One joint: where it is, how far it reaches (m), what it carries pulled and sheared (N), and the work of parting it (J).</summary>
        public readonly struct Joint
        {
            public Joint(Vec2 at, double reach, double pull, double shear, double work, bool lead) => (At, Reach, Pull, Shear, Work, Lead) = (at, reach, pull, shear, work, lead);

            public Vec2 At { get; }
            public double Reach { get; }
            public double Pull { get; }
            public double Shear { get; }
            public double Work { get; }

            /// <summary>A lead through the board, <see cref="Reach"/> thick; else a pad's solder.</summary>
            public bool Lead { get; }
        }

        private const double SolderStrength = 22e6, LeadStrength = 250e6, LeadShear = 0.6, Barrel = 34.7, BarrelPerMetre = 27e3;

        // how far a pad's solder and a copper lead give before they part (m)
        private const double SolderGives = 5e-5, LeadGives = 3e-4;

        // how much narrower a lead is than its hole (m)
        private const double Play = 2.5e-4;

        /// <summary>How many ways round it is asked to tip.</summary>
        private const int Ways = 24;

        private readonly (Vec2 Out, double Edge, double Holds)[] _tips = new (Vec2, double, double)[Ways];
        private readonly double _twist;
        private readonly Vec2 _middle;   // of what the joints carry sheared

        private PartMount(string refDes, IReadOnlyList<Joint> joints, Vec3 low, Vec3 high, bool under, double mass)
        {
            (RefDes, Joints, Low, High, Under, Mass) = (refDes, joints, low, high, under, mass);
            Middle = (low + high) / 2;
            Foot = new Vec3(Middle.X, Middle.Y, under ? high.Z : low.Z);
            double mx = 0, my = 0;
            foreach (var j in joints)
            {
                Pull += j.Pull;
                Shear += j.Shear;
                Work += j.Work;
                (mx, my) = (mx + j.At.X * j.Shear, my + j.At.Y * j.Shear);
            }

            _middle = new Vec2(mx / Shear, my / Shear);
            foreach (var j in joints) _twist += j.Shear * Math.Max(Away(j.At, _middle), 0.4 * j.Reach);
            double least = double.PositiveInfinity, furthest = 0;
            for (int k = 0; k < Ways; k++)
            {
                var n = new Vec2(Math.Cos(2 * Math.PI * k / Ways), Math.Sin(2 * Math.PI * k / Ways));
                // it turns over whatever of it stands furthest out that way: its body's edge, or a joint beyond it
                double body = Along(new Vec2(Foot.X, Foot.Y), n) + (Math.Abs(n.X) * (high.X - low.X) + Math.Abs(n.Y) * (high.Y - low.Y)) / 2;
                double edge = Math.Max(body, joints.Max(j => Along(j.At, n)));
                double holds = joints.Sum(j => j.Pull * Math.Max(edge - Along(j.At, n), 0.25 * j.Reach));
                _tips[k] = (n, edge, holds);
                least = Math.Min(least, holds);
                furthest = Math.Max(furthest, edge - Along(new Vec2(Foot.X, Foot.Y), n));
            }

            // the most of what holds it a newton anywhere on it may use, whichever way it goes
            double pulled = Math.Max(1 / Pull, (2 * furthest + high.Z - low.Z) / least), slid = 1 / Shear + (furthest + Away(_middle, new Vec2(Foot.X, Foot.Y))) / _twist;
            PerNewton = Math.Sqrt(pulled * pulled + slid * slid);
        }

        public string RefDes { get; }
        public IReadOnlyList<Joint> Joints { get; }

        /// <summary>Its body's box.</summary>
        public Vec3 Low { get; }

        public Vec3 High { get; }

        /// <summary>It hangs under the board.</summary>
        public bool Under { get; }

        public double Mass { get; }

        /// <summary>The middle of its seat on the board, and of its body.</summary>
        public Vec3 Foot { get; }

        public Vec3 Middle { get; }

        /// <summary>What its joints hold together, pulled straight off and pushed along the board (N), and the work of parting them all (J).</summary>
        public double Pull { get; }

        public double Shear { get; }
        public double Work { get; }

        /// <summary>No newton on it uses more of what holds it than this.</summary>
        public double PerNewton { get; }

        private double Up => Under ? -1 : 1;

        private static double Along(Vec2 p, Vec2 n) => p.X * n.X + p.Y * n.Y;

        private static double Away(Vec2 a, Vec2 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>How a part of a board is held; null for one that nothing solders to it.</summary>
        public static PartMount? Of(BoardDocument board, BoardComponent on, double mass)
        {
            if (on.FootprintId.StartsWith("WIRE-", StringComparison.OrdinalIgnoreCase) || FootprintLibrary.Get(on.FootprintId) is not { } fp || !(mass > 0)) return null;
            double thick = (board.Stackup?.Thickness is > 0 and var made ? made : 1.6) * 1e-3;
            Vec2 At(double x, double y)
            {
                var (bx, by) = on.ToBoard(x, y);
                return new Vec2((bx - board.Width / 2) * 1e-3, (board.Height / 2 - by) * 1e-3);
            }

            var joints = new List<Joint>();
            foreach (var pad in fp.Pads)
            {
                if (pad.NonPlated) continue;
                double w = pad.Width * 1e-3, h = pad.Height * 1e-3;
                if (pad.IsThroughHole)
                {
                    double d = Math.Max(3e-4, pad.Drill * 1e-3 - Play), lead = Math.PI * d * d / 4 * LeadStrength, solder = Barrel + BarrelPerMetre * thick, pull = Math.Min(lead, solder);
                    joints.Add(new Joint(At(pad.X, pad.Y), d, pull, Math.Min(lead * LeadShear, solder), pull * (lead < solder ? LeadGives : SolderGives), true));
                }
                else if (w * h * (pad.Shape == PadShape.Circle ? Math.PI / 4 : 1) * SolderStrength is > 0 and var holds) joints.Add(new Joint(At(pad.X, pad.Y), Math.Max(w, h), holds, holds, holds * SolderGives, false));
            }

            var (x0, y0, x1, y1) = BoardMesh.BodyOf(fp);
            if (joints.Count == 0 || !(x1 > x0) || !(y1 > y0)) return null;
            Vec2 a = At(x0, y0), b = At(x1, y1);
            double tall = Math.Max(0.2, fp.Height) * 1e-3;
            bool under = on.Side == CopperLayer.Bottom;
            return new PartMount(on.RefDes, joints, new Vec3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), under ? -tall : thick), new Vec3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), under ? 0 : thick + tall), under, mass);
        }

        /// <summary>
        /// How much of what holds it a load uses, 1 where it comes off: <paramref name="force"/> on it and <paramref name="moment"/> about
        /// <see cref="Foot"/>. Pulled off or tipped over whichever edge gives first, and pushed along or twisted on the board; the two
        /// kinds' squares add up.
        /// </summary>
        public double Used(Vec3 force, Vec3 moment)
        {
            double off = force.Z * Up, pulled = Math.Max(0, off / Pull);
            foreach (var (n, edge, holds) in _tips)
            {
                // what turns it over the edge that way: a push that way at a height, a pull off the board from its foot
                double turns = Up * (moment.Y * n.X - moment.X * n.Y) + off * (edge - Foot.X * n.X - Foot.Y * n.Y);
                pulled = Math.Max(pulled, turns / holds);
            }

            double along = Math.Sqrt(force.X * force.X + force.Y * force.Y) / Shear;
            double about = Math.Abs(moment.Z - (_middle.X - Foot.X) * force.Y + (_middle.Y - Foot.Y) * force.X) / _twist, slid = Math.Max(along, about);
            return Math.Sqrt(pulled * pulled + slid * slid);
        }

        /// <summary>The place in its body nearest to a point.</summary>
        public Vec3 Nearest(Vec3 p) => new Vec3(Math.Max(Low.X, Math.Min(High.X, p.X)), Math.Max(Low.Y, Math.Min(High.Y, p.Y)), Math.Max(Low.Z, Math.Min(High.Z, p.Z)));

        /// <summary>Its body as a closed box.</summary>
        public MeshModel Body()
        {
            var mesh = new MeshModel();
            for (int i = 0; i < 8; i++) mesh.Vertices.Add(new Vec3((i & 1) == 0 ? Low.X : High.X, (i & 2) == 0 ? Low.Y : High.Y, (i & 4) == 0 ? Low.Z : High.Z));
            int[] q = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
            for (int f = 0; f < 24; f += 4) mesh.Indices.AddRange(new[] { q[f], q[f + 1], q[f + 2], q[f], q[f + 2], q[f + 3] });
            return mesh;
        }
    }
}
