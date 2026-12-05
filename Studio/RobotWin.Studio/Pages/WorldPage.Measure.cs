using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] The ruler (Ölç, M): two picks on the parts (a face, the round side of a shaft or wheel as its axis)
    /// and their distance and angle (CoreSim AssemblyMeasure): two parallel faces their distance, two axes their centre
    /// distance, an axis over a face its height, any two the straight distance and its X, Y, Z parts. The line and its
    /// value are drawn over the view, the values in a card in its corner; a third pick starts again.
    /// </summary>
    public partial class WorldPage
    {
        private MeasurePick? _measureFirst;
        private string _measureFirstName = string.Empty;

        /// <summary>The last measurement (for the snapshot check).</summary>
        private MeasureResult? _measured;

        private void OnMeasurePick(string id, Point3D point, Vector3D normal)
        {
            var world = World;
            var o = world?.Find(id);
            if (world == null || o == null) return;
            var hit = new Vec3(point.X, point.Y, point.Z);
            var pick = PickOf(world, o, hit, new Vec3(normal.X, normal.Y, normal.Z).Normalized());
            if (_measureFirst is not { } first)
            {
                _measureFirst = pick;
                _measureFirstName = o.Name;
                Scene.SetMeasureFirst(point);
                W.Status = Lang.T("Ölç") + ": " + Lang.Name(o.Name) + " · " + Lang.T(PickName(pick));
                return;
            }

            _measureFirst = null;
            ShowMeasure(AssemblyMeasure.Between(first, pick), _measureFirstName, o.Name);
        }

        /// <summary>A pick as the ruler takes it, in the world: a face, or the part's axis when its round side was picked (as a mate takes it).</summary>
        private MeasurePick PickOf(WorldDocument world, WorldObject o, Vec3 hit, Vec3 normal)
        {
            var f = Feature(o, hit, normal);
            var (p, d) = Where(world, f);
            return new MeasurePick(f.Kind, p, d, hit);
        }

        private static string PickName(MeasurePick p) => p.Kind switch
        {
            MateFeatureKind.Axis => "ekseni",
            MateFeatureKind.Point => "noktası",
            _ => "yüzü"
        };

        private static string MeasureMm(double m) => (m * 1000).ToString("0.##", CultureInfo.CurrentCulture) + " mm";

        private void ShowMeasure(MeasureResult r, string a, string b)
        {
            _measured = r;
            var rows = new List<(string, string)>();
            string main = MeasureMm(r.Gap ?? r.Distance);
            if (r.Gap is { } gap)
            {
                rows.Add((Lang.T(r.GapKind switch { "faces" => "Yüzler arası", "axes" => "Eksenler arası", _ => "Eksenle yüz arası" }), MeasureMm(gap)));
                if (Math.Abs(gap - r.Distance) > 1e-6) rows.Add((Lang.T("Mesafe"), MeasureMm(r.Distance)));
            }
            else
            {
                rows.Add((Lang.T("Mesafe"), MeasureMm(r.Distance)));
            }

            if (r.AngleDeg is { } angle) rows.Add((Lang.T("Açı"), angle.ToString("0.##", CultureInfo.CurrentCulture) + "°"));
            rows.Add(("ΔX", MeasureMm(r.Delta.X)));
            rows.Add(("ΔY", MeasureMm(r.Delta.Y)));
            rows.Add(("ΔZ", MeasureMm(r.Delta.Z)));
            Scene.ShowMeasure(new Point3D(r.A.X, r.A.Y, r.A.Z), new Point3D(r.B.X, r.B.Y, r.B.Z), main, rows);
            W.Status = Lang.T("Ölç") + ": " + Lang.Name(a) + " ↔ " + Lang.Name(b) + " · " + main;
        }

        private void ClearMeasure()
        {
            _measureFirst = null;
            _measured = null;
            _massShown = false;   // the card is the mass's too (Pages/WorldPage.PartMenu.cs)
            MassToggle.IsChecked = false;
            Scene.ClearMeasure();
        }

        /// <summary>
        /// --snapshot --page world --fault measure: the ruler used as a user does, its picks found on screen — a block's top
        /// against the plate's (parallel, 30 mm apart), two shafts' round sides (parallel, 60 mm centre to centre), a shaft's
        /// side against the plate (its height over it); the last left on the view for the picture.
        /// </summary>
        private void MeasureSnapshot()
        {
            var w = new WorldDocument { Title = "Ölçü", IsAssembly = true };
            var plate = w.AddBody("box", 0.2, 0.14, 0.01, new WorldPose());   // a body stands on its pose: 0 … 10 mm
            plate.Name = "Plaka";
            plate.IsStatic = true;
            var block = w.AddBody("box", 0.04, 0.04, 0.03, new WorldPose { X = -0.05, Y = 0.02, Z = 0.01 });   // 10 … 40 mm
            block.Name = "Blok";
            var left = w.AddBody("cylinder", 0.008, 0.008, 0.06, new WorldPose { X = 0.02, Y = -0.03, Z = 0.01 });
            left.Name = "Mil 1";
            var right = w.AddBody("cylinder", 0.008, 0.008, 0.06, new WorldPose { X = 0.08, Y = -0.03, Z = 0.01 });
            right.Name = "Mil 2";
            _main.NewWorld(w);
            OnShown();
            Scene.FrameAll();
            Scene.UpdateLayout();
            var world = World!;
            SetTool(WorldTool.Measure);
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail)
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + " — " + detail);
            }

            bool Pick(WorldObject o, Vec3 local)
            {
                var at = o.Pose.ToWorld(local);
                if (Scene.ScreenOf(new Point3D(at.X, at.Y, at.Z)) is not { } screen || Scene.SurfaceAt(screen) is not { } hit || hit.Id != o.Id)
                {
                    log.AppendLine("     " + o.Name + ": ekranda bulunamadı");
                    return false;
                }

                OnMeasurePick(hit.Id, hit.Point, hit.Normal);
                return true;
            }

            string Say(MeasureResult? r) => r == null ? "yok" : string.Format(CultureInfo.InvariantCulture, "aralık {0:0.###} mm, mesafe {1:0.###} mm, açı {2:0.##}°", (r.Gap ?? double.NaN) * 1000, r.Distance * 1000, r.AngleDeg ?? double.NaN);

            ClearMeasure();
            bool picked = Pick(block, new Vec3(0, 0, 0.03)) && Pick(plate, new Vec3(-0.08, -0.055, 0.01));
            Check("bloğun üstü ile plakanın üstü", picked && _measured?.Gap is { } g1 && Math.Abs(g1 - 0.030) < 2e-4 && _measured.GapKind == "faces", Say(_measured));

            ClearMeasure();
            picked = Pick(left, new Vec3(0, -0.004, 0.04)) && Pick(right, new Vec3(0, -0.004, 0.02));
            Check("iki milin eksenleri arası", picked && _measured?.Gap is { } g2 && Math.Abs(g2 - 0.060) < 2e-4 && _measured.GapKind == "axes", Say(_measured));

            ClearMeasure();
            picked = Pick(block, new Vec3(0, -0.02, 0.015)) && Pick(plate, new Vec3(-0.06, -0.05, 0.01));
            Check("bloğun yanı ile plakanın üstü dik", picked && _measured?.AngleDeg is { } a3 && Math.Abs(a3 - 90) < 0.5 && _measured.Gap == null, Say(_measured));

            ClearMeasure();
            picked = Pick(block, new Vec3(0, 0, 0.03)) && Pick(plate, new Vec3(-0.08, -0.055, 0.01));
            Scene.Select(null);
            log.AppendLine(failures == 0 ? "TÜMÜ GEÇTİ" : failures + " HATA");
            if (App.SnapshotPath != null) System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), log.ToString());
        }
    }
}
