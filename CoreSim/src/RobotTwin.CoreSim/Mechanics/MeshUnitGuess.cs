namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [d10-2] The unit of a mesh file that carries none (STL, OBJ, PLY): the format's own (STL millimetres, OBJ/PLY metres)
    /// when it gives a plausible size, else the first unit that does (an OBJ exported in millimetres and read as metres
    /// makes a 50 m part). A size under a millimetre or over 20 m is unusual for a robot workshop and is said.
    /// </summary>
    public static class MeshUnitGuess
    {
        private static readonly MeshUnits[] Order = { MeshUnits.Millimeter, MeshUnits.Meter, MeshUnits.Inch, MeshUnits.Centimeter };   // files are rarely in centimetres

        public static bool Unusual(double largestMetres) => largestMetres < 0.001 || largestMetres > 20;

        /// <param name="largestNumber">The largest extent in the file's own numbers.</param>
        public static MeshUnits Suggest(double largestNumber, MeshUnits formatDefault)
        {
            if (!Unusual(largestNumber * formatDefault.ToMetres())) return formatDefault;
            foreach (var u in Order)
            {
                double m = largestNumber * u.ToMetres();
                if (m >= 0.005 && m <= 5) return u;
            }

            return formatDefault;
        }
    }
}
