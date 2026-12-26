using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kirilma-mekanigi] An element's fields at a point inside it, for what is computed over the elements from outside the
    /// solver (a J-integral, a stress at a chosen point): the shape functions and their gradients, the displacement
    /// gradient, the strain and the stress of a displacement field, and the element's integration rule.
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>
        /// The degree-5 rule on the unit tetrahedron (14 points): barycentric coordinates (L0..L3) and weights summing to 1/6;
        /// times |det J| (<see cref="ElementGradients"/>' return) it integrates over an element.
        /// </summary>
        public static IReadOnlyList<(double[] L, double W)> ElementRule => Degree5;

        /// <summary>
        /// Element <paramref name="element"/>'s shape functions <paramref name="n"/> (one a node) and their gradients
        /// <paramref name="g"/> (3 a node: ∂N/∂x, ∂N/∂y, ∂N/∂z) at the barycentric point <paramref name="l"/>; returns det J.
        /// </summary>
        public double ElementGradients(int element, double[] l, double[] n, double[] g) => Gradients(Mesh.Elements[element], l, n, new double[30], g);

        /// <summary>
        /// The displacement gradient ∂u_i/∂x_j (row-major, 9) of the field <paramref name="u"/> (3 a node), the strain
        /// (xx, yy, zz, xy, yz, zx, tensor shears) and the stress (Pa, the element's material, less its free thermal
        /// strain) at a point of an element; returns det J.
        /// </summary>
        public double ElementFields(int element, double[] l, double[] u, double[] gradU, double[] strain, double[] stress)
        {
            var el = Mesh.Elements[element];
            var n = new double[10];
            var g = new double[30];
            double det = Gradients(el, l, n, new double[30], g);
            Array.Clear(gradU, 0, 9);
            double free = ThermalStrain;
            for (int a = 0; a < _npe; a++)
            {
                int node = el[a];
                for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    gradU[3 * i + j] += u[3 * node + i] * g[3 * a + j];
                if (_nodeTemperature != null) free += n[a] * FreeStrainAt(element, node);
            }

            strain[0] = gradU[0];
            strain[1] = gradU[4];
            strain[2] = gradU[8];
            strain[3] = 0.5 * (gradU[1] + gradU[3]);
            strain[4] = 0.5 * (gradU[5] + gradU[7]);
            strain[5] = 0.5 * (gradU[2] + gradU[6]);
            var way = Elastic(element, out _, out double lam, out double mu);
            double tr = lam * (strain[0] + strain[1] + strain[2]) - (3 * lam + 2 * mu) * free;
            stress[0] = tr + 2 * mu * strain[0];
            stress[1] = tr + 2 * mu * strain[1];
            stress[2] = tr + 2 * mu * strain[2];
            stress[3] = 2 * mu * strain[3];
            stress[4] = 2 * mu * strain[4];
            stress[5] = 2 * mu * strain[5];
            way?.AddStress(strain[0] - free, strain[1] - free, strain[2] - free, 2 * strain[3], 2 * strain[4], 2 * strain[5], stress, 0);
            if (InitialStrain != null)
            {
                // [sunme] less what its initial strain carries
                var s0 = new double[6];
                InitialStress(element, l, way, lam, mu, s0);
                for (int c = 0; c < 6; c++) stress[c] -= s0[c];
            }

            return det;
        }
    }
}
