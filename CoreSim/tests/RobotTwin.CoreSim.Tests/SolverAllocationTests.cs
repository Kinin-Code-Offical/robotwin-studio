using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [per-takim] The heat and liquid steps keep their buffers from step to step: in the glass-of-water world they made
    /// 22 MB and 15 MB of garbage a simulated second (the liquid's pools found three times a heat step into fresh
    /// dictionaries, its particles reordered into fresh arrays), work the garbage collector stopped the run for.
    /// </summary>
    [Collection("Alone")]   // alone: with another test on the shared work team its passes fall back to Parallel.For, which allocates on this thread
    public class SolverAllocationTests
    {
        private readonly ITestOutputHelper _out;

        public SolverAllocationTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void TheHeatAndLiquidStepsMakeLittleGarbage()
        {
            var w = WorldExamples.GlassPour(PartLibrary.Default);
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
            var a = p.Times.Copy();
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            var b = p.Times;
            double heat = (b.ThermalBytes - a.ThermalBytes) / 1e6, liquid = (b.LiquidsBytes - a.LiquidsBytes) / 1e6;
            _out.WriteLine($"a simulated second of the glass of water: heat {heat:F2} MB, liquid {liquid:F2} MB, bodies {(b.BodiesBytes - a.BodiesBytes) / 1e6:F2} MB allocated");
            Assert.True(heat < 2, "the heat step keeps its buffers");
            Assert.True(liquid < 4, "the liquid step keeps its buffers (what is left: its parallel passes' closures, a few kB a step)");
        }
    }
}
