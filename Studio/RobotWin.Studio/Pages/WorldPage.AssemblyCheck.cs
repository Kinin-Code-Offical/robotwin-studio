using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [assembly-check] One assembly report in the Problems panel (the roadmap's "tek montaj doğrulama raporu"): the checks
    /// the Montaj and the World already have, run together with **Denetle**: parts that overlap (SolidWorks' interference
    /// detection, joined parts left out), holes of two parts that run into each other off-axis (the bolt that would not
    /// go through), holes the collision shape closes, parts fixed to each other across the air, cables too short or too tight for where their plugs are, and each board against the box its PCB is
    /// built into (the board and its parts to the walls, the floor and the lid). A row selects the part or the cable; an edit
    /// makes the result out of date until it is checked again.
    /// </summary>
    public partial class WorldPage
    {
        private WorldDocument? _checkedWorld;
        private int _checkedEdits = -1, _worldEdits;
        private List<Problem> _assemblyProblems = new List<Problem>();
        private bool _countingEdits;

        /// <summary>The report of the world on the page now; null without one.</summary>
        public AreaReport? AssemblyProblems()
        {
            if (!_countingEdits)
            {
                W.WorldChanged += (_, _) => _worldEdits++;
                _countingEdits = true;
            }

            if (World is not { } world || world.Objects.Count == 0) return null;
            var r = new AreaReport { Check = RunAssemblyCheck };
            if (!ReferenceEquals(_checkedWorld, world))
            {
                r.NotChecked = "Montaj denetimi bu dünya için çalışmadı: çakışma, delikler, boşluklar, kablo boyları ve kart kutusu";
                return r;
            }

            if (_checkedEdits != _worldEdits) r.NotChecked = "Son değişiklikten önce denetlendi";
            r.Problems.AddRange(_assemblyProblems);
            return r;
        }

        private WorldDocument? _inputsWorld;
        private List<string> _inputIssues = new List<string>();
        private List<ConsistencyIssue> _lockedJoints = new List<ConsistencyIssue>();   // [kilit]

        /// <summary>
        /// [d19-9] What the last run of the world on the page had to replace: a size, mass or place that is not a number or is
        /// absurd, a joint's NaN anchor or axis (the physics lists them, WorldPhysics.InputIssues); a row selects the part.
        /// None when the run replaced nothing.
        /// </summary>
        public AreaReport? RunInputProblems()
        {
            if (World is not { } world || !ReferenceEquals(_inputsWorld, world) || _inputIssues.Count + _lockedJoints.Count == 0) return null;
            var r = new AreaReport();
            // [kilit] hinges holding the same two parts off one line: the mechanism cannot move
            foreach (var locked in _lockedJoints)
                r.Problems.Add(new Problem(ProblemsHub.RunInputs, ProblemLevel.Warning, "Kilitli eklem",
                    Shell.Lang.Current == "tr" ? locked.Message : locked.English ?? Shell.Lang.T(locked.Message), () =>
                {
                    var j = world.Joints.FirstOrDefault(x => x.Id == locked.B || x.Id == locked.A);
                    if (j != null && world.Find(j.ObjectA) != null) Scene.Select(j.ObjectA);
                }));
            foreach (var issue in _inputIssues)
            {
                int colon = issue.IndexOf(':');
                string name = colon > 0 ? issue.Substring(0, colon) : string.Empty;
                var o = world.Objects.FirstOrDefault(x => x.Name == name || x.Id == name);
                r.Problems.Add(new Problem(ProblemsHub.RunInputs, ProblemLevel.Warning, "Geçersiz değer", Shell.Lang.T(issue), () =>
                {
                    if (o != null) Scene.Select(o.Id);
                }));
            }

            return r;
        }

        /// <summary>
        /// [u8] The run's failures, one row each (the area and the object in the title, the reason in the text): a row selects
        /// what failed. None while the run has had none.
        /// </summary>
        public AreaReport? RunFaultProblems()
        {
            if (_session.Faults.Count == 0) return null;
            var r = new AreaReport();
            foreach (var f in _session.Faults.Take(200))
            {
                string id = f.ObjectId;
                r.Problems.Add(new Problem(ProblemsHub.RunFaults, ProblemLevel.Error, Shell.Lang.T(f.AreaName) + " · " + f.Name,
                    f.Time.ToString("0.000", CultureInfo.CurrentCulture) + " s · " + Shell.Lang.T(f.Message), () =>
                {
                    if (id.Length > 0 && World?.Find(id) != null) Scene.Select(id);
                }));
            }

            return r;
        }

        /// <summary>
        /// [k30-k31] The world's PLC programs that do not build (the PLC would start in STOP) and the panel's elements bound to a
        /// variable their PLC's program does not have, checked as they stand: a row selects the PLC. None when all is well.
        /// </summary>
        public AreaReport? PlcHmiProblems()
        {
            if (World is not { } world || !world.Objects.Any(o => o.PartId == RobotTwin.CoreSim.Design.CellParts.PlcId)) return null;
            var r = new AreaReport();
            foreach (var (plc, errors) in HmiCheck.Programs(world))
            {
                string id = plc.Id;
                r.Problems.Add(new Problem(ProblemsHub.PlcHmi, ProblemLevel.Error, "PLC programı derlenmiyor",
                    plc.Name + ": " + (errors.Count > 0 ? Shell.Lang.Of(errors[0]) : string.Empty), () => Scene.Select(id)));
            }

            foreach (var f in HmiCheck.Panel(world))
            {
                string id = f.PlcId;
                r.Problems.Add(new Problem(ProblemsHub.PlcHmi, ProblemLevel.Warning, "HMI değişkeni", f.Element + ": " + f.Message, () =>
                {
                    if (id.Length > 0 && world.Find(id) != null) Scene.Select(id);
                }));
            }

            return r;
        }

        /// <summary>[d19-9] Keeps the run's replaced values for the problems list (called when the world starts).</summary>
        private void NoteRunInputs()
        {
            _inputsWorld = World;
            _inputIssues = _session.Physics?.InputIssues.ToList() ?? new List<string>();
            _lockedJoints = _session.Physics?.LockedJoints().ToList() ?? new List<ConsistencyIssue>();
            ProblemsHub.Notify();
        }

        /// <summary>Runs the checks on the world as it stands and keeps their findings.</summary>
        public void RunAssemblyCheck()
        {
            if (World is not { } world) return;
            var geometry = new SceneGeometry(Scene);
            var found = new List<Problem>();
            string NameOf(string id) => world.Find(id)?.Name is { Length: > 0 } n ? n : id;
            const string area = ProblemsHub.AssemblyCheck;

            foreach (var p in Interference.Find(world, geometry, new InterferenceOptions()))
            {
                string a = p.A, msg = string.Format(CultureInfo.CurrentCulture, "{0} ile {1} iç içe: {2:0.#} mm³ ortak hacim", NameOf(p.A), NameOf(p.B), p.VolumeMm3);
                found.Add(new Problem(area, ProblemLevel.Error, "Çakışma", msg, () => Scene.Select(a)));
            }

            foreach (var h in HoleAlignment.Find(world, geometry))
            {
                string a = h.A, msg = string.Format(CultureInfo.CurrentCulture, "{0} ile {1} delikleri {2:0.##} mm kayık (Ø{3:0.#} / Ø{4:0.#} mm): cıvata geçmez", NameOf(h.A), NameOf(h.B), h.DeviationMm, h.DiameterAMm, h.DiameterBMm);
                found.Add(new Problem(area, ProblemLevel.Warning, "Delik hizası", msg, () => Scene.Select(a)));
            }

            // [carpisma-denetim] a hole the collision shape closes: the pin that fits the model stops at it when the world runs
            foreach (var o in world.Objects)
            {
                string id = o.Id;
                foreach (var d in AuditOf(o)?.Holes.Where(h => h.Blocked).Select(h => Math.Round(h.Diameter * 1000, 1)).Distinct() ?? Enumerable.Empty<double>())
                    found.Add(new Problem(area, ProblemLevel.Warning, "Kapalı delik", string.Format(CultureInfo.CurrentCulture, "{0}: Ø{1:0.#} mm delik çarpışmada kapalı", NameOf(id), d), () => Scene.Select(id)));
            }

            foreach (var g in WorldPhysics.Build(world, Scene.GeometryOf, null).FixedGaps())
            {
                string a = g.A, msg = string.Format(CultureInfo.CurrentCulture, "{0} ile {1} birbirine sabit ama aralarında {2:0.#} mm boşluk var", NameOf(g.A), NameOf(g.B), g.Gap * 1000);
                found.Add(new Problem(area, ProblemLevel.Warning, "Arada boşluk", msg, () => Scene.Select(a)));
            }

            foreach (var c in world.Cables)
            {
                var (_, _, verdict, bad) = CableFit(c);
                if (!bad) continue;
                string id = c.Id, name = c.Name is { Length: > 0 } n ? n : c.Id;
                found.Add(new Problem(area, ProblemLevel.Warning, "Kablo boyu", name + ": " + verdict, () => Scene.SelectCable(id)));
            }

            // [assembly-check] each board design once: its PCB's box (PCB → DRC → Kutu), the board and its parts against it
            var designs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in world.Objects)
            {
                if (o.Kind != WorldObjectKind.Board || o.DesignId == null || !designs.Add(o.DesignId)) continue;
                if (world.FindDesign(o.DesignId)?.Package.Schematic.Board is not { Enclosure: { } box } board) continue;
                string id = o.Id, name = NameOf(o.Id);
                foreach (var v in RobotTwin.CoreSim.Pcb.EnclosureCheck.Check(board, box))
                {
                    found.Add(new Problem(area, v.Severity == RobotTwin.CoreSim.Pcb.DrcSeverity.Error ? ProblemLevel.Error : ProblemLevel.Warning,
                        "Kart kutusu", name + ": " + v.Message, () => Scene.Select(id)));
                }
            }

            _checkedWorld = world;
            _checkedEdits = _worldEdits;
            _assemblyProblems = found;
            W.Status = found.Count == 0 ? "Montaj denetimi: sorun yok" : $"Montaj denetimi: {found.Count} bulgu";
            ProblemsHub.Notify();
        }
    }
}
