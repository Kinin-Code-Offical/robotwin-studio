namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [perf] Wall-clock seconds a world's mechanics spent in each of its parts, summed since it was built: which solver
    /// holds the world back. Read two of them apart to get the cost over that stretch.
    /// </summary>
    public sealed class PhysicsTimes
    {
        /// <summary>Rigid bodies: contacts, joints, wheels, propellers (the physics scene's step; its phases are the scene's own).</summary>
        public double Bodies;

        /// <summary>
        /// [profil] Flexible bodies and living hinges' own work after each step: their stresses, yield, plastic hinges and
        /// bands, and their substep's choice (their pieces' joints are solved with the rigid bodies).
        /// </summary>
        public double Flex;

        /// <summary>Cables as ropes.</summary>
        public double Cables;

        /// <summary>Liquids as particles.</summary>
        public double Liquids;

        /// <summary>Heat in the parts and the air around them.</summary>
        public double Thermal;

        /// <summary>Motors, servos and machines driven by the circuit, and their load fed back to it.</summary>
        public double Drives;

        /// <summary>Wings, gas vessels, launches and parachutes.</summary>
        public double Air;

        /// <summary>User behaviours (scripts) before and after each step.</summary>
        public double Scripts;

        /// <summary>Ultrasonic ranging.</summary>
        public double Sensors;

        /// <summary>Mechanical steps taken.</summary>
        public long Steps;

        /// <summary>
        /// [d13-1] Bytes each part allocated on the managed heap since the world was built (the garbage collector's work it
        /// makes): beside its seconds, which solver churns memory. Read two of them apart for a stretch.
        /// </summary>
        public long BodiesBytes, FlexBytes, CablesBytes, LiquidsBytes, ThermalBytes, DrivesBytes, AirBytes, ScriptsBytes, SensorsBytes;

        public double Total => Bodies + Flex + Cables + Liquids + Thermal + Drives + Air + Scripts + Sensors;

        public PhysicsTimes Copy() => (PhysicsTimes)MemberwiseClone();
    }
}
