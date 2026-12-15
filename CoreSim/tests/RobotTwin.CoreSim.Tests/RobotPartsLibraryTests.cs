using System;
using System.Linq;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [model-kutuphane] The library's parts: every one builds a closed solid at its defaults, the gear's tip circle is
    /// m·(z + 2), the hex standoff is its across-flats wide, the board plates' feet stand where the boards' holes are.
    /// </summary>
    public class RobotPartsLibraryTests
    {
        private readonly ITestOutputHelper _out;

        public RobotPartsLibraryTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void EveryPartBuildsAClosedSolid()
        {
            Assert.True(RobotParts.All.Count >= 17);
            Assert.Equal(RobotParts.All.Count, RobotParts.All.Select(t => t.Id).Distinct().Count());
            foreach (var t in RobotParts.All)
            {
                var mesh = RobotParts.Build(RobotParts.CreateSpec(t.Id));
                var size = mesh.Bounds.Size;
                _out.WriteLine($"{t.Id,-16} {t.Category,-8} {size.X:0.#} × {size.Y:0.#} × {size.Z:0.#} mm, {mesh.Volume():0} mm³, closed {mesh.IsClosed}");
                Assert.True(mesh.Volume() > 0, t.Id);
                Assert.True(mesh.IsClosed, t.Id + " is not closed");
                Assert.Equal(t.Material, ModelMaterials.Get(t.Material).Name);   // its own material, not the list's first
                Assert.Contains(t.Category, new[] { "chassis", "mount", "fastener", "motion", "power" });
            }
        }

        [Theory]
        [InlineData("Çelik", "ÇELİK")]
        [InlineData("alüminyum", "ALÜMİNYUM")]
        [InlineData("petg", "PETG")]
        [InlineData("no such", "PLA")]
        public void AMaterialIsFoundHoweverItIsWritten(string written, string name) => Assert.Equal(name, ModelMaterials.Get(written).Name);

        [Fact]
        public void TheGearAndTheStandoffHaveTheirMeasures()
        {
            var spec = RobotParts.CreateSpec("spur-gear");
            spec.Values["m"] = 1.5;
            spec.Values["z"] = 24;
            var gear = RobotParts.Build(spec);
            double tip = gear.Vertices.Max(v => Math.Sqrt(v.X * v.X + v.Y * v.Y)) * 2;
            Assert.Equal(1.5 * (24 + 2), tip, 2);   // the tip circle
            double root = RobotParts.GearOutline(1.5, 24).Min(v => Math.Sqrt(v.X * v.X + v.Y * v.Y)) * 2;
            Assert.Equal(1.5 * (24 - 2.5), root, 2);   // the root circle: dedendum 1.25 m
            Assert.Equal(24, RobotParts.GearOutline(1.5, 24).Count(v => Math.Abs(Math.Sqrt(v.X * v.X + v.Y * v.Y) - 1.5 * 13) < 1e-9) / 4);   // four points on each tooth's tip

            var hex = RobotParts.Build(RobotParts.CreateSpec("hex-standoff"));
            var s = hex.Bounds.Size;
            Assert.Equal(5.5, Math.Min(s.X, s.Y), 3);   // across the flats
            Assert.Equal(10, s.Z, 3);
        }

        [Fact]
        public void TheUnoPlatesFeetStandUnderTheBoardsHoles()
        {
            var plate = RobotParts.Build(RobotParts.CreateSpec("uno-plate"));
            // the feet's tops (z = t + h = 8 mm) round the Uno's holes, the board centred: (13.97 − 34.3, 2.54 − 26.65) …
            var tops = plate.Vertices.Where(v => Math.Abs(v.Z - 8) < 1e-6).ToList();
            foreach (var (hx, hy) in new[] { (13.97, 2.54), (15.24, 50.8), (66.04, 7.62), (66.04, 35.56) })
            {
                double cx = hx - 34.3, cy = hy - 26.65;
                Assert.Contains(tops, v => Math.Abs(Math.Sqrt((v.X - cx) * (v.X - cx) + (v.Y - cy) * (v.Y - cy)) - 1.3) < 0.05);   // the 2.6 mm hole's edge
            }
        }
    }
}
