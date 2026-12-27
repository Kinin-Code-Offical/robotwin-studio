using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[kesit-gorunus] A part cut across one of its axes on its sheet.</summary>
    public sealed class SheetSection
    {
        /// <summary>x, y or z: the axis the cutting plane is square to. An x section looks as the left view does, a y section as the front, a z section as the top.</summary>
        public string Axis { get; set; } = "y";

        /// <summary>The plane's place along the axis, millimetres from the part's lower end.</summary>
        public double AtMm { get; set; }

        /// <summary>Look from the other side.</summary>
        public bool Flip { get; set; }

        public SheetSection Clone() => (SheetSection)MemberwiseClone();
    }

    /// <summary>[kesit-gorunus] A round piece of a view drawn again, larger.</summary>
    public sealed class SheetDetail
    {
        /// <summary>front, top, left, or a section's letter.</summary>
        public string View { get; set; } = "front";

        /// <summary>The circle's middle, millimetres from the view's lower left corner.</summary>
        public double XMm { get; set; }

        public double YMm { get; set; }

        public double RadiusMm { get; set; } = 5;

        /// <summary>Its scale (5 is 5:1); null for the largest standard one that keeps the circle within 60 mm on the sheet.</summary>
        public double? Scale { get; set; }

        public SheetDetail Clone() => (SheetDetail)MemberwiseClone();
    }

    /// <summary>[kesit-gorunus] What a part's sheet shows beside its three views; kept with the part.</summary>
    public sealed class SheetSetup
    {
        public List<SheetSection> Sections { get; set; } = new List<SheetSection>();

        public List<SheetDetail> Details { get; set; } = new List<SheetDetail>();

        /// <summary>Hidden lines dashed in the three views.</summary>
        public bool Hidden { get; set; } = true;

        /// <summary>As a part no one has set anything of.</summary>
        public bool IsPlain => Hidden && Sections.Count == 0 && Details.Count == 0;

        public SheetSetup Clone() => new SheetSetup { Sections = Sections.Select(s => s.Clone()).ToList(), Details = Details.Select(d => d.Clone()).ToList(), Hidden = Hidden };

        /// <summary>Takes a section off. A detail drawn on it goes with it; those on the sections after it follow their new letters.</summary>
        public void RemoveSection(int k)
        {
            Sections.RemoveAt(k);
            Details.RemoveAll(d => d.View == Letter(k));
            foreach (var d in Details)
                for (int i = k; i < Sections.Count; i++)
                    if (d.View == Letter(i + 1))
                    {
                        d.View = Letter(i);
                        break;
                    }
        }

        /// <summary>Whether two sheets show the same.</summary>
        public bool Same(SheetSetup? o) => o != null && Hidden == o.Hidden && Sections.Count == o.Sections.Count && Details.Count == o.Details.Count
            && Sections.Zip(o.Sections, (a, b) => a.Axis == b.Axis && a.AtMm.Equals(b.AtMm) && a.Flip == b.Flip).All(x => x)
            && Details.Zip(o.Details, (a, b) => a.View == b.View && a.XMm.Equals(b.XMm) && a.YMm.Equals(b.YMm) && a.RadiusMm.Equals(b.RadiusMm) && Nullable.Equals(a.Scale, b.Scale)).All(x => x);

        /// <summary>The letter of the <paramref name="k"/>-th section or detail (sections first): A … Z, AA …</summary>
        public static string Letter(int k) => k < 26 ? ((char)('A' + k)).ToString() : (char)('A' + k / 26 - 1) + ((char)('A' + k % 26)).ToString();
    }
}
