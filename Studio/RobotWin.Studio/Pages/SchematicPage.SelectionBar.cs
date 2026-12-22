using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>[secim-cubugu] The bar beside what is picked on the sheet, and the view's group on the top bar.</summary>
    public partial class SchematicPage
    {
        private readonly SelectionBar _selectionBar = new SelectionBar();

        internal SelectionBar SelectionTools => _selectionBar;

        private void InitSelectionBar()
        {
            Panel.SetZIndex(_selectionBar, 5);
            ((Panel)Canvas.Parent).Children.Add(_selectionBar);
            _selectionBar.View = Canvas;
            _selectionBar.Obstacles = () => SelectionBar.StripsOver(_overlays, Canvas);
            _selectionBar.Actions = SelectionActions;
            Canvas.Drawn += _selectionBar.Follow;
            Canvas.SelectionChanged += (_, _) => _selectionBar.Refresh();

            ToolFlyout.Attach(ViewButton, new[]
            {
                new ToolChoice("Fit", "Sığdır", "I.ZoomFit", "F"), new ToolChoice("Selection", "Seçime sığdır", "I.FitSelection"),
                new ToolChoice("In", "Yakınlaştır", "I.ZoomIn", "+"), new ToolChoice("Out", "Uzaklaştır", "I.ZoomOut", "−")
            }, below: true);
        }

        private IReadOnlyList<SelectionAction> SelectionActions()
        {
            var picked = Canvas.Selection;
            var actions = new List<SelectionAction>();
            void Add(string icon, string tip, Action run) => actions.Add(new SelectionAction(icon, tip, run));

            bool wires = picked.Count > 0 && picked.All(o => o is SchematicWire);
            if (!wires)
            {
                Add("I.Rotate", "Döndür (R)", () => Canvas.RotateSelection());
                Add("I.Mirror", "Aynala (X)", () => Canvas.MirrorSelection());
            }

            if (picked.Count == 1 && picked.First() is SchematicWire or NetLabel) Add("I.Eye", "Hattı vurgula", Canvas.HighlightSelectedNet);
            if (!wires) Add("I.Copy", "Çoğalt (Ctrl+D)", Canvas.DuplicateSelection);
            Add("I.Delete", "Sil (Del)", Canvas.DeleteSelection);
            Add("I.More", "Diğer işlemler", () => Canvas.OpenSelectionMenu(_selectionBar));
            return actions;
        }

        private void OnView(object sender, RoutedEventArgs e)
        {
            switch (ViewButton.Tag as string)
            {
                case "Selection": Canvas.FitSelection(); break;
                case "In": Canvas.ZoomBy(1.25); break;   // [zoom] about the middle of the view
                case "Out": Canvas.ZoomBy(0.8); break;
                default: OnFit(sender, e); break;
            }
        }
    }
}
