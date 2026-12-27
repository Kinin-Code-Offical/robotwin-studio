using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    public partial class ModelPage
    {
        /// <summary>[kesit-gorunus] The technical drawing of what is picked, or of the whole part: a single object keeps its own sheet, several the document's.</summary>
        internal void TechnicalDrawing()
        {
            if (DrawingOf(Owner) is not { } window) return;
            window.ShowDialog();
        }

        internal DrawingWindow? DrawingOf(Window? owner)
        {
            var solids = ExportSet().Where(o => !o.IsReference).ToList();
            if (solids.Count == 0)
            {
                _ed.Status("Çizilecek yüzeyi yok");
                return null;
            }

            var only = solids.Count == 1 ? solids[0] : null;
            string material = solids.Select(o => o.Material).Distinct().Count() == 1 ? solids[0].Material : "-";
            string name = only?.Name ?? _ed.Doc.Title;
            var window = new DrawingWindow(owner, name, ModelOps.ToMeshModel(_ed.Doc, solids, name), material, ModelMeasure.Total(_ed.Doc, solids).MassG / 1000, only?.Drawing ?? (only == null ? _ed.Doc.Drawing : null));
            string? id = only?.Id;
            var was = window.Setup;
            window.Closed += (_, _) =>
            {
                if (window.Setup.Same(was)) return;
                var kept = window.Setup.IsPlain ? null : window.Setup;
                _ed.Do("Teknik resim ayarı değişti", () =>
                {
                    if (id == null) _ed.Doc.Drawing = kept;
                    else if (_ed.Doc.Find(id) is { } o) o.Drawing = kept;
                }, ModelChange.None);
            };
            return window;
        }

        /// <summary>For the snapshot: a drilled, pocketed block's sheet cut and circled by the mouse and by numbers, with its checks in a .txt beside the picture.</summary>
        private void DrawingSnapshot(ModelDocument doc)
        {
            var block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            block.Name = "Yatak bloğu";
            foreach (var (k, v) in new[] { ("x", 80.0), ("y", 50.0), ("z", 20.0) }) block.Primitive!.Set(k, v);
            var tools = new System.Collections.Generic.List<ModelObject>();
            foreach (var (x, y, z, d, h) in new[] { (-28.0, 12.0, 10.0, 6.0, 40.0), (-28.0, -12.0, 10.0, 6.0, 40.0), (0.0, 0.0, 20.0, 22.0, 16.0), (0.0, 0.0, 10.0, 10.0, 40.0), (28.0, 0.0, 20.0, 8.0, 24.0) })
            {
                var drill = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                drill.Primitive!.Set("d", d);
                drill.Primitive.Set("h", h);
                drill.Transform.Position = new Vec3(x, y, z);
                tools.Add(drill);
            }

            ModelOps.Boolean(doc, block, tools, BooleanOp.Difference);
            ShowDemo(doc);
            _ed.Select(block.Id);
            var log = new StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + " — " + detail);
            }

            var window = DrawingOf(Window.GetWindow(this))!;
            if (Unattended.Active) window.ShowActivated = false;
            window.Show();
            SheetCanvas canvas = window.Canvas;
            string Sheet()
            {
                // the drawing is made on another thread: the window's own work goes on until it is there
                var until = DateTime.UtcNow.AddSeconds(30);
                while (window.Drawn == null && DateTime.UtcNow < until) Dispatcher.Invoke(() => System.Threading.Thread.Sleep(5), DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
                Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                return window.Drawn is { } d ? d.SheetName + ": " + string.Join(" ", d.Views.Select(v => v.Name)) : "çizilmedi";
            }

            void Click(SheetTool tool, Point at, Point? to = null)
            {
                if (tool != SheetTool.Select) window.Take(tool);
                canvas.Drag(at);
                canvas.Press(at);
                if (to is { } end) canvas.Drag(end);
                canvas.Release(to ?? at);
            }

            SheetSetup S() => window.Setup;
            string plain = Sheet();
            Check("sade pafta: üç görünüş ve izometrik", plain == "A4: front left top iso", plain);
            Click(SheetTool.Level, canvas.Screen("top", 20, 25) + new Vector(0, 3));
            string one = Sheet();
            Check("üstten görünüşe tıklanınca deliklerin ekseninden y kesiti", S().Sections.Count == 1 && S().Sections[0].Axis == "y" && Math.Abs(S().Sections[0].AtMm - 25) < 1e-6 && window.Drawn!.Views.Any(v => v.Name == "A"), one + " · " + S().Sections.FirstOrDefault()?.AtMm);
            Click(SheetTool.Upright, canvas.Screen("front", 12, 8) + new Vector(2, 0));
            Sheet();
            Check("önden görünüşte dikey: x kesiti, delik eksenine gelir", S().Sections.Count == 2 && S().Sections[1].Axis == "x" && Math.Abs(S().Sections[1].AtMm - 12) < 1e-3, S().Sections.LastOrDefault()?.AtMm.ToString() ?? "yok");
            var hole = canvas.Screen("top", 12, 37);
            Click(SheetTool.Detail, hole + new Vector(3, 2), canvas.Screen("top", 17, 37));
            Sheet();
            var d1 = S().Details.FirstOrDefault();
            Check("sürüklenen daire deliğin ortasından ayrıntı", d1 != null && d1.View == "top" && Math.Abs(d1.XMm - 12) < 1e-3 && Math.Abs(d1.YMm - 37) < 1e-3 && Math.Abs(d1.RadiusMm - 5) < 0.6, d1 == null ? "yok" : d1.XMm + " " + d1.YMm + " " + d1.RadiusMm);
            Check("üç satır", window.Rows == 3, window.Rows.ToString());

            // moved by its line, then by its number, then turned round and back
            Click(SheetTool.Select, canvas.Screen("top", 12, 45) + new Vector(1, 0), canvas.Screen("top", 40, 45));
            Sheet();
            Check("çizgisinden sürüklenince ortaya gelir", Math.Abs(S().Sections[1].AtMm - 40) < 1e-6, S().Sections[1].AtMm.ToString());
            window.Type(1, 0, "62,5");
            Sheet();
            Check("yeri sayıyla", Math.Abs(S().Sections[1].AtMm - 62.5) < 1e-9, S().Sections[1].AtMm.ToString());
            window.Type(1, 0, "80");
            Check("parçanın dışı alınmaz", Math.Abs(S().Sections[1].AtMm - 62.5) < 1e-9, S().Sections[1].AtMm.ToString());
            window.Type(2, 2, "4");
            Sheet();
            Check("yarıçap sayıyla", Math.Abs(S().Details[0].RadiusMm - 4) < 1e-9, S().Details[0].RadiusMm.ToString());
            Click(SheetTool.Select, canvas.Screen("top", 12, 37), canvas.Screen("top", 12, 37) + (canvas.Screen("top", 12, 13) - canvas.Screen("top", 12, 37)));
            Sheet();
            Check("daire içinden tutulup öbür deliğe taşınır", Math.Abs(S().Details[0].YMm - 13) < 1e-3, S().Details[0].YMm.ToString());

            // taken off, and back
            Click(SheetTool.Select, canvas.Screen("top", 62.5, 47));
            window.Press(Key.Delete);
            Sheet();
            Check("seçilen kesit Sil ile gider", S().Sections.Count == 1 && S().Details.Count == 1 && window.Rows == 2, S().Sections.Count + " kesit");
            window.Press(Key.Escape);
            window.Take(SheetTool.Upright);
            window.Press(Key.Enter);
            string two = Sheet();
            Check("araç açıkken Enter ortadan keser", S().Sections.Count == 2 && Math.Abs(S().Sections[1].AtMm - 40) < 1e-6, two);
            byte[] pdf = window.Bytes("a.pdf", 0), svg = window.Bytes("a.svg", 0), dxf = window.Bytes("a.dxf", 0);
            Check("PDF, SVG, DXF", pdf.Length > 2000 && Encoding.UTF8.GetString(svg).Contains("A–A") && Encoding.ASCII.GetString(dxf).Contains("LINE"), pdf.Length + " " + svg.Length + " " + dxf.Length);
            if (App.SnapshotPath?.Contains("kapa") == true)
            {
                window.Close();
                Check("kapanınca parçada kalır, tek adımda geri alınır", _ed.Doc.Find(block.Id)?.Drawing?.Sections.Count == 2, _ed.Doc.Find(block.Id)?.Drawing?.Sections.Count.ToString() ?? "yok");
                _ed.Undo();
                Check("geri al", _ed.Doc.Find(block.Id) is { Drawing: null }, "");
            }
            else App.SnapshotTarget = window.Content as FrameworkElement;

            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            if (App.SnapshotPath != null) File.WriteAllText(Path.ChangeExtension(App.SnapshotPath, ".txt"), log.ToString());
        }
    }
}
