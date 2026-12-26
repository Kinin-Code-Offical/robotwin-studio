namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[devre-enerjisi] What a part of a run's circuit gave, lost, gave on and holds, since the count began (J).</summary>
    public sealed class PartEnergy
    {
        internal PartEnergy(string part, bool cable) => (Part, Cable) = (part, cable);

        /// <summary>Its designator, or a cable's id.</summary>
        public string Part { get; }

        /// <summary>It is one of a world's cables.</summary>
        public bool Cable { get; }

        /// <summary>What it gave the circuit: a cell's, a supply's.</summary>
        public double Given { get; internal set; }

        /// <summary>What it turned into heat (an LED's light with it).</summary>
        public double Heat { get; internal set; }

        /// <summary>What it gave on as something else: a motor's shaft, a servo's horn, a pump's flow, a fan's air.</summary>
        public double Work { get; internal set; }

        /// <summary>What it holds more than as the count began: a capacitor's charge, a coil's field, a turning rotor.</summary>
        public double Held { get; internal set; }

        /// <summary>What is left in its cells; NaN for a part without any.</summary>
        public double Left { get; internal set; } = double.NaN;
    }
}
