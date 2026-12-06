using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [fem] How well shaped a mesh's elements are (YOL_HARITASI d5-2), by the measures a mesh check gives:
    /// <list type="bullet">
    /// <item>aspect ratio: the longest edge over 2√6 times the inscribed sphere's radius, 1 for a regular tetrahedron,
    /// growing as one flattens into a sliver or stretches into a needle;</item>
    /// <item>scaled Jacobian: at the worst corner, the volume the three edges there span over the product of their lengths,
    /// scaled so a regular tetrahedron reads 1; 0 flat, below 0 inverted;</item>
    /// <item>Jacobian ratio of a curved (T10) element: its smallest det J inside over its largest, 1 straight, 0 folded.</item>
    /// </list>
    /// An element past a limit (<see cref="PoorAspect"/>, <see cref="PoorScaledJacobian"/>, <see cref="PoorJacobianRatio"/>) is
    /// poor: the stress read in it is unreliable.
    /// </summary>
    public sealed class MeshQuality
    {
        /// <summary>Aspect ratio past which an element is poor (a sliver whose height is a twelfth of its longest edge).</summary>
        public const double PoorAspect = 10;

        /// <summary>Scaled Jacobian under which an element is poor (nearly flat at a corner).</summary>
        public const double PoorScaledJacobian = 0.1;

        /// <summary>Jacobian ratio under which a curved element is poor (nearly folded inside).</summary>
        public const double PoorJacobianRatio = 0.1;

        public int Elements { get; internal set; }
        public double MeanAspect { get; internal set; }
        public double WorstAspect { get; internal set; }
        public double WorstScaledJacobian { get; internal set; } = 1;
        public double WorstJacobianRatio { get; internal set; } = 1;

        /// <summary>Elements past one limit or more.</summary>
        public int Poor { get; internal set; }

        /// <summary>
        /// [fem-ag-iyilestirme] Each element's quality: the lower of its scaled Jacobian and (curved) its Jacobian ratio, 1 for
        /// a regular element, under <see cref="PoorScaledJacobian"/> poor, at or under 0 turned over (the quality map's values).
        /// </summary>
        public double[] Element { get; internal set; } = System.Array.Empty<double>();

        /// <summary>[fem-ag-iyilestirme] Each node's quality: its worst element's (see <see cref="Element"/>).</summary>
        public double[] NodeQuality(TetMesh mesh)
        {
            var q = new double[mesh.Nodes.Count];
            for (int i = 0; i < q.Length; i++) q[i] = 1;
            for (int e = 0; e < mesh.Elements.Count && e < Element.Length; e++)
                foreach (int n in mesh.Elements[e])
                    q[n] = System.Math.Min(q[n], Element[e]);
            return q;
        }

        /// <summary>The worst element's centre (mesh frame, m): the one with the lowest scaled Jacobian.</summary>
        public Vec3 WorstAt { get; internal set; }

        public bool Curved { get; internal set; }

        /// <summary>The mesh's quality in a line (Turkish source text, translated where it is shown; numbers in the user's culture).</summary>
        public string Summary => Curved
            ? $"Ağ kalitesi: en-boy oranı ortalama {MeanAspect:0.0}, en kötü {WorstAspect:0.0}; ölçekli Jacobian en az {WorstScaledJacobian:0.00}, eğri elemanlarda Jacobian oranı en az {WorstJacobianRatio:0.00}."
            : $"Ağ kalitesi: en-boy oranı ortalama {MeanAspect:0.0}, en kötü {WorstAspect:0.0}; ölçekli Jacobian en az {WorstScaledJacobian:0.00}.";

        /// <summary>A warning when some elements are poor, with where the worst one is (mm, the part's frame); null when none is.</summary>
        public string? Warning => Poor == 0 ? null :
            $"{Poor} eleman (%{100.0 * Poor / Math.Max(1, Elements):0.#}) kötü biçimli (en-boy oranı 10'un üstünde, ölçekli Jacobian ya da eğri elemanın Jacobian oranı 0,1'in altında); en kötüsü ({WorstAt.X * 1000:0.#}; {WorstAt.Y * 1000:0.#}; {WorstAt.Z * 1000:0.#}) mm'de. Oradaki gerilme güvenilmez: eleman boyunu küçültün.";
    }

    public sealed partial class TetMesh
    {
        /// <summary>Where a curved element's det J is looked at: its corners, its centre and its edges' middles.</summary>
        private static readonly double[][] Probes = MakeProbes();

        private static double[][] MakeProbes()
        {
            var list = new List<double[]>
            {
                new[] { 1.0, 0, 0, 0 }, new[] { 0, 1.0, 0, 0 }, new[] { 0, 0, 1.0, 0 }, new[] { 0, 0, 0, 1.0 },
                new[] { 0.25, 0.25, 0.25, 0.25 }
            };
            for (int k = 0; k < 6; k++)
            {
                var l = new double[4];
                l[Edges[k, 0]] = 0.5;
                l[Edges[k, 1]] = 0.5;
                list.Add(l);
            }

            return list.ToArray();
        }

        /// <summary>[fem] Every element's aspect ratio, scaled Jacobian and (T10) Jacobian ratio, summed up (see <see cref="MeshQuality"/>).</summary>
        public MeshQuality Quality()
        {
            var q = new MeshQuality { Elements = Elements.Count, Curved = Order == 2, WorstAspect = 0, Element = new double[Elements.Count] };
            int index = 0;
            double sumAspect = 0, worstSj = double.MaxValue, worstRatio = 1;
            int poor = 0;
            var corner = new Vec3[4];
            foreach (var el in Elements)
            {
                for (int i = 0; i < 4; i++) corner[i] = Nodes[el[i]];
                // the elements' corner order is not all one way round: each is measured the way round it was built
                double six = 6 * TetVolume(corner[0], corner[1], corner[2], corner[3]), sign = six < 0 ? -1 : 1;
                six *= sign;
                double longest = 0, area = 0, sj = double.MaxValue;
                for (int k = 0; k < 6; k++) longest = Math.Max(longest, (corner[Edges[k, 0]] - corner[Edges[k, 1]]).Length);
                for (int f = 0; f < 4; f++)
                {
                    var a = corner[(f + 1) % 4];
                    var b = corner[(f + 2) % 4];
                    var c = corner[(f + 3) % 4];
                    area += 0.5 * (b - a).Cross(c - a).Length;
                }

                for (int i = 0; i < 4; i++)
                {
                    double lengths = 1;
                    for (int j = 0; j < 4; j++)
                        if (j != i) lengths *= (corner[j] - corner[i]).Length;
                    sj = Math.Min(sj, lengths > 0 ? Math.Sqrt(2) * six / lengths : -1);
                }

                // l_max · A / (6√6 · V) = l_max / (2√6 · r_in), with r_in = 3V/A
                double aspect = six > 0 ? longest * area / (Math.Sqrt(6) * six) : double.PositiveInfinity;
                double ratio = 1;
                if (Order == 2 && six > 0)
                {
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (var l in Probes)
                    {
                        double d = DetJ(el, l) * sign;
                        lo = Math.Min(lo, d);
                        hi = Math.Max(hi, d);
                    }

                    ratio = hi > 0 ? lo / hi : -1;
                }

                q.Element[index++] = Math.Min(sj, ratio);
                sumAspect += double.IsInfinity(aspect) ? 0 : aspect;
                q.WorstAspect = Math.Max(q.WorstAspect, aspect);
                worstRatio = Math.Min(worstRatio, ratio);
                if (sj < worstSj)
                {
                    worstSj = sj;
                    q.WorstAt = (corner[0] + corner[1] + corner[2] + corner[3]) * 0.25;
                }

                if (aspect > MeshQuality.PoorAspect || sj < MeshQuality.PoorScaledJacobian || ratio < MeshQuality.PoorJacobianRatio) poor++;
            }

            q.MeanAspect = Elements.Count > 0 ? sumAspect / Elements.Count : 0;
            q.WorstScaledJacobian = Elements.Count > 0 ? worstSj : 1;
            q.WorstJacobianRatio = worstRatio;
            q.Poor = poor;
            return q;
        }
    }
}
