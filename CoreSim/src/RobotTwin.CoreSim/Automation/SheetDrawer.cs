using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kesit-gorunus] One part's sheet drawn again and again as its setup changes: the views, the holes and the sections already
    /// worked out are kept, so that moving one plane costs one section.
    /// </summary>
    public sealed class SheetDrawer
    {
        private readonly string _name, _material;
        private readonly double _massKg;
        private readonly WorldDrawing.Kept _kept = new WorldDrawing.Kept();

        public SheetDrawer(string name, MeshModel mesh, string material, double massKg) => (_name, Mesh, _material, _massKg) = (name, mesh, material, massKg);

        public MeshModel Mesh { get; }

        /// <summary>From any thread, one at a time.</summary>
        public WorldDrawing.PartDrawing Draw(SheetSetup setup)
        {
            lock (_kept) return WorldDrawing.Part(_name, Mesh, _material, _massKg, setup, _kept);
        }

        /// <summary>The section whose plane is seen edge-on as a line of the front, left or top view: upright at <paramref name="mm"/> from the view's left side, or level at that height.</summary>
        public SheetSection Through(string view, bool upright, double mm)
        {
            var size = Mesh.Bounds.Size * 1000;
            string axis = view == "top" ? upright ? "x" : "y" : view == "left" ? upright ? "y" : "z" : upright ? "x" : "z";
            return new SheetSection { Axis = axis, AtMm = view == "left" && upright ? size.Y - mm : mm };   // the left view has the part's front on its right
        }

        /// <summary>The part's size along a section's axis (mm).</summary>
        public double Along(string axis) => WorldDrawing.Along(Mesh, axis);

        /// <summary>Where a plane is likely wanted along an axis (mm from the part's lower end): through its middle and the holes' own axes.</summary>
        public static IReadOnlyList<double> Places(WorldDrawing.PartDrawing d, string axis)
        {
            double size = axis == "x" ? d.WidthMm : axis == "y" ? d.DepthMm : d.HeightMm;
            var at = new List<double> { size / 2 };
            foreach (var h in d.Holes)
                switch (h.View + axis)
                {
                    case "topx":
                    case "frontx":
                        at.Add(h.XMm);
                        break;
                    case "topy":
                    case "frontz":
                    case "leftz":
                        at.Add(h.YMm);
                        break;
                    case "lefty":
                        at.Add(d.DepthMm - h.XMm);
                        break;
                }

            return at.Where(a => a > 0 && a < size).Distinct().ToList();
        }
    }
}
