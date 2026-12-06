using System;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [on-yuk] A screw and nut clamping two parts, as VDI 2230 and Shigley size it. The tightening torque gives the preload
    /// M_A = F_M·(0.16·P + 0.58·d2·μ_G + D_Km/2·μ_K) (VDI 2230, eq. R13/1; D_Km the mean of the nut's bearing face d_w and the
    /// hole d_h), held under the screw's yield (ν = 0.9 of R_p0.2 at the combined tension and thread torsion, VDI 2230's
    /// F_M,zul) and under what the softer part bears under the nut, its yield over (d_w² − d_h²)·π/4. The screw is a spring
    /// k_b = A_s·E/l and the clamped parts a pair of 30° frusta, Shigley's k_m = 0.5774·π·E·d / (2·ln(5·(0.5774·l + 0.5·d) /
    /// (0.5774·l + 2.5·d))); C = k_b/(k_b + k_m) of an outside pull reaches the screw. Warming changes the preload by
    /// (α_parts − α_screw)·ΔT·l·k_b·k_m/(k_b + k_m); the joint opens at a pull of F_V/(1 − C) and slips across once the
    /// shear passes μ_T·F_V, where Junker's vibration loosening starts. Defaults: an M3 8.8 screw (ISO 724: P 0.5 mm, d2
    /// 2.675 mm, d3 2.387 mm, A_s 5.03 mm²; R_p0.2 640 MPa), an ISO 4032 nut (d_w 4.6 mm), a medium hole of 3.4 mm (ISO 273),
    /// oiled steel μ_G = μ_K = 0.12 (VDI 2230's class B), dry faces μ_T = 0.2.
    /// </summary>
    public sealed class BoltedJoint
    {
        public double D { get; init; } = 3e-3;
        public double Pitch { get; init; } = 0.5e-3;
        public double D2 { get; init; } = 2.675e-3;
        public double D3 { get; init; } = 2.387e-3;
        public double StressArea { get; init; } = 5.03e-6;
        public double BearingDiameter { get; init; } = 4.6e-3;
        public double Hole { get; init; } = 3.4e-3;
        public double ProofStress { get; init; } = 640e6;
        public double ScrewModulus { get; init; } = 205e9;
        public double ScrewAlpha { get; init; } = 11.5e-6;
        public double ThreadFriction { get; init; } = 0.12;
        public double HeadFriction { get; init; } = 0.12;
        public double FaceFriction { get; init; } = 0.2;

        /// <summary>Grip length (m): the clamped parts' thickness under the nut.</summary>
        public double Grip { get; init; } = 6e-3;

        /// <summary>The clamped parts' modulus (Pa), yield (Pa) and expansion (1/K).</summary>
        public double PartModulus { get; init; } = 200e9;

        public double PartYield { get; init; } = 235e6;

        public double PartAlpha { get; init; } = 12e-6;

        public double MeanBearing => (BearingDiameter + Hole) / 2;

        /// <summary>The torque (N·m) that gives a preload (N): VDI 2230 R13/1.</summary>
        public double TorqueFor(double preload) => preload * (0.16 * Pitch + 0.58 * D2 * ThreadFriction + MeanBearing / 2 * HeadFriction);

        /// <summary>The largest assembly preload under the screw's yield (ν = 0.9 at tension and thread torsion, VDI 2230 R5/1).</summary>
        public double ScrewLimit
        {
            get
            {
                double d0 = (D2 + D3) / 2;
                double torsion = 1.5 * D2 / d0 * (Pitch / (Math.PI * D2) + 1.155 * ThreadFriction);
                return StressArea * 0.9 * ProofStress / Math.Sqrt(1 + 3 * torsion * torsion);
            }
        }

        /// <summary>What the softer part bears under the nut before it yields (N).</summary>
        public double BearingLimit => PartYield * Math.PI / 4 * (BearingDiameter * BearingDiameter - Hole * Hole);

        /// <summary>The preload (N) a torque (N·m) gives, held under the screw's and the parts' limits.</summary>
        public double PreloadFor(double torque) => Math.Min(torque / TorqueFor(1), Math.Min(ScrewLimit, BearingLimit));

        public double ScrewStiffness => StressArea * ScrewModulus / Grip;

        public double PartStiffness => 0.5774 * Math.PI * PartModulus * D / (2 * Math.Log(5 * (0.5774 * Grip + 0.5 * D) / (0.5774 * Grip + 2.5 * D)));

        /// <summary>C: the share of an outside pull that reaches the screw.</summary>
        public double JointConstant => ScrewStiffness / (ScrewStiffness + PartStiffness);

        /// <summary>The preload's change (N) with the joint ΔT warmer than when it was tightened.</summary>
        public double ThermalChange(double deltaT) => (PartAlpha - ScrewAlpha) * deltaT * Grip * ScrewStiffness * PartStiffness / (ScrewStiffness + PartStiffness);

        /// <summary>The outside pull (N) that opens a joint at a preload: F_V/(1 − C).</summary>
        public double SeparatingLoad(double preload) => Math.Max(0, preload) / (1 - JointConstant);

        /// <summary>The shear (N) the faces hold by friction at a preload: μ_T·F_V.</summary>
        public double SlipLoad(double preload) => FaceFriction * Math.Max(0, preload);
    }
}
