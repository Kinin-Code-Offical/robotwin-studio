using System.Windows.Controls;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Pages
{
    /// <summary>[refgeom] A reference plane, axis or point in the inspector: its drawn size and what it is used for.</summary>
    public partial class ModelPage
    {
        private void ReferenceSection(ModelObject o)
        {
            var r = o.Reference!;
            if (r.Kind == ReferenceKind.Point) return;   // a point has no size of its own
            Section("Referans", "çizim boyu");
            var host = new StackPanel();
            Props.Children.Add(host);
            Num(host, r.Kind == ReferenceKind.Plane ? "Kenar" : "Uzunluk", r.Size, "mm", v => r.Size = v, "Referans boyu", false, 5, 1, 1, 1e5);
        }
    }
}
