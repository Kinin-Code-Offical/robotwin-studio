using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>[cfd-sinir] One face of the flow box as the world keeps it: a wall, a pressure (Pa) or a velocity (m/s, three numbers).</summary>
    public sealed class WorldCfdFace
    {
        /// <summary>x_min, x_max, y_min, y_max, z_min or z_max.</summary>
        public string Face { get; set; } = "x_min";

        public string Kind { get; set; } = FlowFace.Wall;
        public double PressurePa { get; set; }
        public double[] VelocityMs { get; set; } = new double[3];

        public WorldCfdFace Clone() => new WorldCfdFace { Face = Face, Kind = Kind, PressurePa = PressurePa, VelocityMs = (double[])VelocityMs.Clone() };
    }

    /// <summary>[cfd-sinir] A box inside the flow (m): solid, or porous with Darcy's resistance μ/K (Pa·s/m²).</summary>
    public sealed class WorldCfdRegion
    {
        public string Name { get; set; } = "";
        public double[] Min { get; set; } = new double[3];
        public double[] Max { get; set; } = new double[3];
        public string Kind { get; set; } = FlowRegion.Solid;
        public double Resistance { get; set; }

        public WorldCfdRegion Clone() => new WorldCfdRegion { Name = Name, Min = (double[])Min.Clone(), Max = (double[])Max.Clone(), Kind = Kind, Resistance = Resistance };
    }

    /// <summary>[cfd-sinir] What a steady flow run gives at one face of the box.</summary>
    public sealed class CfdFaceAnswer
    {
        public string Face { get; set; } = "";
        public string Kind { get; set; } = FlowFace.Wall;

        /// <summary>The flow into the box through the face (m³/s; NaN at a wall) and its mean pressure on the first slice inside (Pa; NaN at a wall).</summary>
        public double FlowM3s { get; set; } = double.NaN;

        public double PressurePa { get; set; } = double.NaN;
    }

    /// <summary>[cfd-sinir] A steady flow run's answer, the same cfd.solve gives.</summary>
    public sealed class CfdAnswer
    {
        public List<CfdFaceAnswer> Faces { get; set; } = new List<CfdFaceAnswer>();

        /// <summary>The highest mean pressure of the open faces less the lowest (Pa; NaN with fewer than two open faces).</summary>
        public double PressureDropPa { get; set; } = double.NaN;

        public int Steps { get; set; }
        public bool Converged { get; set; }
        public double MaxSpeedMs { get; set; }
        public double Reynolds { get; set; }
        public double TimeStepS { get; set; }
        public double CellMm { get; set; }
        public List<string> Notes { get; set; } = new List<string>();

        /// <summary>The flow along x through each slice of cells (m³/s) and its mean pressure there (Pa), x from the box's low side.</summary>
        public double[] SliceFlowX { get; set; } = Array.Empty<double>();

        public double[] SlicePressureX { get; set; } = Array.Empty<double>();

        /// <summary>
        /// An unsteady run's (<see cref="WorldCfd.Seconds"/>): the cross-flow velocity at the probe over time (s, m/s), its
        /// strongest frequency (Hz; NaN: no swing), the Strouhal number f·L/U with the length and speed used, the probe (m), the
        /// pressure drop's mean and half swing (Pa). NaN and empty in a steady run.
        /// </summary>
        public double SheddingHz { get; set; } = double.NaN;

        public double Strouhal { get; set; } = double.NaN;
        public double StrouhalLength { get; set; } = double.NaN;
        public double StrouhalSpeed { get; set; } = double.NaN;
        public double[]? ProbeAt { get; set; }
        public double[] ProbeTimes { get; set; } = Array.Empty<double>();
        public double[] ProbeCross { get; set; } = Array.Empty<double>();
        public double DropMean { get; set; } = double.NaN;
        public double DropSwing { get; set; } = double.NaN;
    }

    /// <summary>
    /// [cfd-sinir] A steady flow set up in a world (<see cref="Sandbox.WorldDocument.Cfd"/>): a box in the world's frame (m),
    /// its cell, the fluid, what each face is, the regions inside, and whether the world's parts are solid in it.
    /// <see cref="Run"/> solves it with the lattice Boltzmann duct solver (<see cref="DuctFlow"/>); cfd.solve answers the same.
    /// </summary>
    public sealed class WorldCfd
    {
        public static readonly string[] FaceNames = { "x_min", "x_max", "y_min", "y_max", "z_min", "z_max" };

        public double[] Min { get; set; } = { 0, 0, 0 };
        public double[] Max { get; set; } = { 0.1, 0.02, 0.02 };

        /// <summary>The cell's size (mm); 0: a sixteenth of the box's narrowest side.</summary>
        public double CellMm { get; set; }

        /// <summary>"air", "water", or "custom" for <see cref="Density"/> (kg/m³) and <see cref="Viscosity"/> (Pa·s).</summary>
        public string Fluid { get; set; } = "air";

        public double Density { get; set; } = 1.204;
        public double Viscosity { get; set; } = 1.825e-5;

        /// <summary>The faces that are not walls (a face not listed is a wall).</summary>
        public List<WorldCfdFace> Faces { get; set; } = new List<WorldCfdFace>();

        public List<WorldCfdRegion> Regions { get; set; } = new List<WorldCfdRegion>();

        /// <summary>The world's parts are solid in the flow.</summary>
        public bool WorldSolids { get; set; } = true;

        public int MaxSteps { get; set; } = 200000;

        /// <summary>
        /// 0: the steady flow. Above 0: the flow followed in time for this long (s) after it has developed: the vortices the
        /// solids shed, read at <see cref="Probe"/> (null: two widths behind them), their frequency and Strouhal number over
        /// <see cref="Length"/> (0: the solids' width across the flow).
        /// </summary>
        public double Seconds { get; set; }

        public double[]? Probe { get; set; }
        public double Length { get; set; }

        private static Vec3 V(double[]? a) => a != null && a.Length == 3 ? new Vec3(a[0], a[1], a[2]) : Vec3.Zero;

        /// <summary>The fluid's density and viscosity.</summary>
        public (double Density, double Viscosity) Properties() => (Fluid ?? "air").ToLowerInvariant() switch
        {
            "water" => (998.2, 1.0016e-3),
            "custom" => (Density, Viscosity),
            _ => (1.204, 1.825e-5),
        };

        /// <summary>The cell (m): the one set, else a sixteenth of the narrowest side.</summary>
        public double Cell()
        {
            var size = V(Max) - V(Min);
            return CellMm > 0 ? CellMm / 1000 : Math.Min(Math.Abs(size.X), Math.Min(Math.Abs(size.Y), Math.Abs(size.Z))) / 16;
        }

        /// <summary>The set-up's faults, as the panel says them (empty: it can run).</summary>
        public static string[] Faults(WorldCfd? c)
        {
            if (c == null) return new[] { "Akış kutusu tanımlı değil." };
            var list = new List<string>();
            var size = V(c.Max) - V(c.Min);
            if ((c.Min?.Length ?? 0) != 3 || (c.Max?.Length ?? 0) != 3 || !(Math.Abs(size.X) > 0 && Math.Abs(size.Y) > 0 && Math.Abs(size.Z) > 0)) list.Add("Akış kutusunun her kenarı sıfırdan büyük olmalı.");
            if (!(c.CellMm >= 0) || !double.IsFinite(c.CellMm)) list.Add("Hücre boyu geçersiz.");
            var (rho, mu) = c.Properties();
            if (!(rho > 0) || !(mu > 0)) list.Add("Akışkanın yoğunluğu ve viskozitesi sıfırdan büyük olmalı.");
            foreach (var f in c.Faces)
            {
                if (Array.IndexOf(FaceNames, f.Face) < 0) { list.Add("Bilinmeyen bir yüz: " + f.Face); break; }
                if (f.Kind != FlowFace.Wall && f.Kind != FlowFace.Pressure && f.Kind != FlowFace.Velocity && f.Kind != FlowFace.Periodic) { list.Add("Bir yüzün türü geçersiz."); break; }
                if (f.Kind == FlowFace.Velocity && (f.VelocityMs?.Length ?? 0) != 3) { list.Add("Hız yüzünün hızı üç sayı olmalı."); break; }
            }

            if (c.Faces.GroupBy(f => f.Face).Any(g => g.Count() > 1)) list.Add("Bir yüz iki kez tanımlı.");
            var wrapped = c.Faces.Where(f => f.Kind == FlowFace.Periodic).Select(f => f.Face).OrderBy(x => x).ToList();
            if (wrapped.Count > 0 && !(wrapped.Count == 2 && wrapped[0] == "z_max" && wrapped[1] == "z_min")) list.Add("Periyodik yüzler yalnız iki z yüzü birlikte olabilir.");
            if (!(c.Seconds >= 0) || !double.IsFinite(c.Seconds)) list.Add("Akışın izleneceği süre geçersiz.");
            if (c.Probe != null && c.Probe.Length != 3) list.Add("Ölçüm noktası üç sayı olmalı.");
            if (!c.Faces.Any(f => f.Kind == FlowFace.Pressure || f.Kind == FlowFace.Velocity)) list.Add("Akış yok: en az bir yüze basınç ya da hız verin.");
            foreach (var r in c.Regions)
            {
                if ((r.Min?.Length ?? 0) != 3 || (r.Max?.Length ?? 0) != 3) { list.Add("Bir bölgenin kutusu geçersiz."); break; }
                if (r.Kind != FlowRegion.Solid && r.Kind != FlowRegion.Porous) { list.Add("Bir bölgenin türü geçersiz."); break; }
                if (r.Kind == FlowRegion.Porous && !(r.Resistance > 0)) { list.Add("Gözenekli bölgenin direnci sıfırdan büyük olmalı."); break; }
            }

            return list.ToArray();
        }

        /// <summary>The set-up in the solver's form; <paramref name="solid"/> says where the world's parts are (null: none).</summary>
        public DuctFlowSpec Spec(Func<Vec3, bool>? solid = null)
        {
            var lo = V(Min);
            var hi = V(Max);
            var (rho, mu) = Properties();
            var spec = new DuctFlowSpec { Min = Vec3.Min(lo, hi), Max = Vec3.Max(lo, hi), Cell = Cell(), Density = rho, Viscosity = mu, MaxSteps = Math.Max(1000, Math.Min(2_000_000, MaxSteps)) };
            foreach (var f in Faces)
            {
                int i = Array.IndexOf(FaceNames, f.Face);
                if (i < 0) continue;
                spec.Faces[i] = new FlowFace { Kind = f.Kind, PressurePa = f.PressurePa, VelocityMs = V(f.VelocityMs) };
            }

            foreach (var r in Regions)
                spec.Regions.Add(new FlowRegion { Min = Vec3.Min(V(r.Min), V(r.Max)), Max = Vec3.Max(V(r.Min), V(r.Max)), Kind = r.Kind, Resistance = r.Resistance });
            if (WorldSolids && solid != null) spec.Solid = solid;
            spec.Seconds = Seconds;
            spec.Probe = Probe != null && Probe.Length == 3 ? V(Probe) : (Vec3?)null;
            spec.Length = Length;
            return spec;
        }

        /// <summary>
        /// The steady flow. <paramref name="solid"/>: where the world's parts are, e.g. a running world's
        /// <c>PhysicsScene.IsInsideSolid</c> (used when <see cref="WorldSolids"/>). Throws ArgumentException for a set-up
        /// with faults or a box too large for its cell.
        /// </summary>
        public CfdAnswer Run(Func<Vec3, bool>? solid = null, CancellationToken cancel = default)
        {
            var faults = Faults(this);
            if (faults.Length > 0) throw new ArgumentException(faults[0]);
            var spec = Spec(solid);
            var r = DuctFlow.Solve(spec, cancel);
            var answer = new CfdAnswer
            {
                Steps = r.Steps, Converged = r.Converged, MaxSpeedMs = r.MaxSpeed, Reynolds = r.Reynolds, TimeStepS = r.TimeStep, CellMm = spec.Cell * 1000,
                Notes = r.Notes.ToList(), SliceFlowX = r.SliceFlowX, SlicePressureX = r.SlicePressureX,
                SheddingHz = r.SheddingHz, Strouhal = r.Strouhal, StrouhalLength = r.StrouhalLength, StrouhalSpeed = r.StrouhalSpeed,
                ProbeAt = Seconds > 0 ? new[] { r.ProbeAt.X, r.ProbeAt.Y, r.ProbeAt.Z } : null, ProbeTimes = r.ProbeTimes, ProbeCross = r.ProbeCross,
                DropMean = r.DropMean, DropSwing = r.DropSwing,
            };
            for (int f = 0; f < 6; f++)
                answer.Faces.Add(new CfdFaceAnswer { Face = FaceNames[f], Kind = spec.Faces[f]?.Kind ?? FlowFace.Wall, FlowM3s = r.Inflow[f], PressurePa = r.MeanPressure[f] });
            var open = answer.Faces.Where(x => !double.IsNaN(x.PressurePa)).ToList();
            if (open.Count >= 2) answer.PressureDropPa = open.Max(x => x.PressurePa) - open.Min(x => x.PressurePa);
            return answer;
        }

        public WorldCfd Clone() => new WorldCfd
        {
            Min = (double[])Min.Clone(), Max = (double[])Max.Clone(), CellMm = CellMm, Fluid = Fluid, Density = Density, Viscosity = Viscosity,
            Faces = Faces.Select(f => f.Clone()).ToList(), Regions = Regions.Select(r => r.Clone()).ToList(), WorldSolids = WorldSolids, MaxSteps = MaxSteps,
            Seconds = Seconds, Probe = (double[]?)Probe?.Clone(), Length = Length,
        };
    }
}
