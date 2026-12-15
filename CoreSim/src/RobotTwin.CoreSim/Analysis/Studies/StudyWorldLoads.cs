using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>[fem-yukler] A force the part carried in a simulation (the part's frame).</summary>
    public sealed class StudyWorldForce
    {
        public const string Contact = "temas", Joint = "eklem", Rope = "ip";

        public string Kind { get; set; } = Contact;

        /// <summary>Where it acts (mm).</summary>
        public double[] At { get; set; } = new double[3];

        /// <summary>N.</summary>
        public double[] Force { get; set; } = new double[3];

        /// <summary>A joint's moment, or the couple a face's friction gives (N·m); null: none.</summary>
        public double[]? Moment { get; set; }

        /// <summary>[hf-render] The touch it is a place of: those of one touch press together over the face they bound; null: on its own.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public int? Touch { get; set; }

        /// <summary>[hf-render] The way the touch pushes into the part; null: the surface there says it.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public double[]? Into { get; set; }
    }

    /// <summary>[fem-yukler] What the part carried at one moment of a simulation, and how it moved (the part's frame).</summary>
    public sealed class StudyWorldMoment
    {
        public double Time { get; set; }

        /// <summary>m/s².</summary>
        public double[] Gravity { get; set; } = new double[3];

        public double[] Acceleration { get; set; } = new double[3];

        /// <summary>rad/s, rad/s².</summary>
        public double[] Spin { get; set; } = new double[3];

        public double[] SpinChange { get; set; } = new double[3];

        public List<StudyWorldForce> Forces { get; set; } = new List<StudyWorldForce>();

        /// <summary>The forces' sizes together (N).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double Total => Forces.Sum(f => StudyWorldLoad.V(f.Force).Length);
    }

    /// <summary>
    /// [fem-yukler] A part's loads taken from a simulation: its contact, joint and rope forces at one moment or several, with
    /// its weight and its acceleration as the engine had them. They balance, so the part needs no fixture
    /// (<see cref="PartStudy.Free"/>); several moments are solved one by one and the one with the highest stress is shown.
    /// </summary>
    public sealed class StudyWorldLoad
    {
        /// <summary>The part's object in the world: its id and name.</summary>
        public string ObjectId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string World { get; set; } = string.Empty;

        /// <summary>The mass it moved with (kg); the weight and the inertia are this mass's, whatever the mesh weighs (a print's infill).</summary>
        public double Mass { get; set; }

        /// <summary>It stood fixed in the world, held by nothing the simulation knows: its study needs a fixture.</summary>
        public bool Held { get; set; }

        public List<StudyWorldMoment> Moments { get; set; } = new List<StudyWorldMoment>();

        /// <summary>The one moment studied (its place in <see cref="Moments"/>); null: all of them.</summary>
        public int? Only { get; set; }

        /// <summary>The moments studied.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<StudyWorldMoment> Used => Only is int k && k >= 0 && k < Moments.Count ? new[] { Moments[k] } : (IReadOnlyList<StudyWorldMoment>)Moments;

        public StudyWorldLoad Clone() => new StudyWorldLoad
        {
            ObjectId = ObjectId, Name = Name, World = World, Mass = Mass, Held = Held, Only = Only,
            Moments = Moments.Select(m => new StudyWorldMoment
            {
                Time = m.Time, Gravity = (double[])m.Gravity.Clone(), Acceleration = (double[])m.Acceleration.Clone(), Spin = (double[])m.Spin.Clone(), SpinChange = (double[])m.SpinChange.Clone(),
                Forces = m.Forces.Select(f => new StudyWorldForce { Kind = f.Kind, At = (double[])f.At.Clone(), Force = (double[])f.Force.Clone(), Moment = (double[]?)f.Moment?.Clone(), Touch = f.Touch, Into = (double[]?)f.Into?.Clone() }).ToList()
            }).ToList()
        };

        internal static Vec3 V(double[]? a) => a is { Length: 3 } ? new Vec3(a[0], a[1], a[2]) : Vec3.Zero;

        private static double[] A(Vec3 v) => new[] { v.X, v.Y, v.Z };

        /// <summary>The parts of a run whose loads it recorded (its stress parts): id and name.</summary>
        public static List<(string Id, string Name)> Parts(AnalysisResult run) =>
            run.Loads.Where(l => l.Value.Count > 0).Select(l => (l.Key, run.Stress.FirstOrDefault(s => s.ObjectId == l.Key)?.Name ?? l.Key)).ToList();

        /// <summary>
        /// Where the part's own origin lies in its object's frame (m): the object's shape is the part's, moved, so their bounding
        /// boxes say it. Null when they are not the same size (the part changed since, or is another one).
        /// </summary>
        public static Vec3? Origin(Sandbox.WorldBodyGeometry inWorld, PolyMesh part)
        {
            Vec3 lo = part.Bounds.Min * 0.001, hi = part.Bounds.Max * 0.001, differs = (inWorld.Max - inWorld.Min) - (hi - lo);
            return differs.Length <= 0.01 * (hi - lo).Length ? (inWorld.Min + inWorld.Max - lo - hi) / 2 : (Vec3?)null;
        }

        /// <summary>What <see cref="Of"/> needs of a run and no more (its recorded loads and where each part's body sits in it), to be kept after it.</summary>
        public static AnalysisResult Kept(AnalysisResult run)
        {
            var kept = new AnalysisResult { WorldTitle = run.WorldTitle };
            foreach (var l in run.Loads) kept.Loads[l.Key] = l.Value;
            foreach (var s in run.Stress) kept.Stress.Add(new StressResult { ObjectId = s.ObjectId, Name = s.Name, BodyOffset = s.BodyOffset, BodyTurn = s.BodyTurn });
            return kept;
        }

        /// <summary>Turned from the model's axes, as the world has the part, to the part's own (the Part page studies a part in those, at its own scale).</summary>
        public StudyWorldLoad InOwnAxes(ModelDocument doc, ModelObject o)
        {
            var back = doc.WorldMatrix(o).Inverse();
            Vec3 Scaled(Vec3 v) => new Vec3(v.X * o.Transform.SX, v.Y * o.Transform.SY, v.Z * o.Transform.SZ);
            double[] Place(double[] p) => A(Scaled(back.Apply(V(p))));
            double[] Dir(double[] d) => A(Scaled(back.ApplyVector(V(d))));
            var turned = Clone();
            foreach (var m in turned.Moments)
            {
                (m.Gravity, m.Acceleration, m.Spin, m.SpinChange) = (Dir(m.Gravity), Dir(m.Acceleration), Dir(m.Spin), Dir(m.SpinChange));
                foreach (var f in m.Forces) (f.At, f.Force, f.Moment, f.Into) = (Place(f.At), Dir(f.Force), f.Moment is { } t ? Dir(t) : null, f.Into is { } into ? Dir(into) : null);
            }

            return turned;
        }

        /// <summary>
        /// A part's recorded loads as a load of its study: at the moment nearest <paramref name="time"/>, or (null) at
        /// <paramref name="moments"/> moments between <paramref name="from"/> and <paramref name="to"/>, half of them where the
        /// loads are largest. <paramref name="origin"/>: the part's own origin in the object's frame
        /// (<see cref="Sandbox.WorldObject.ModelOrigin"/>, m). Null when the run recorded nothing on it.
        /// </summary>
        public static StudyLoad? Of(AnalysisResult run, string objectId, Vec3 origin, double? time = null, double from = double.NegativeInfinity, double to = double.PositiveInfinity, int moments = 12)
        {
            if (!run.Loads.TryGetValue(objectId, out var all)) return null;
            // the first sample is before the first step: nothing has pushed or moved yet
            var samples = all.Skip(all.Count > 1 ? 1 : 0).Where(s => s.Time >= from - 1e-9 && s.Time <= to + 1e-9).ToList();
            if (samples.Count == 0) return null;
            if (time is double at) samples = new List<LoadSample> { samples.OrderBy(s => Math.Abs(s.Time - at)).First() };
            else samples = StressJob.ChooseInstants(samples, Math.Max(1, moments)).Select(i => samples[i]).ToList();
            var solved = run.Stress.FirstOrDefault(s => s.ObjectId == objectId);
            var offset = solved?.BodyOffset ?? Vec3.Zero;
            var turn = solved?.BodyTurn ?? Quat.Identity;
            var world = new StudyWorldLoad
            {
                ObjectId = objectId, Name = solved?.Name ?? objectId, World = run.WorldTitle ?? string.Empty,
                Mass = samples[samples.Count - 1].Mass, Held = samples[0].Fixed
            };
            double[] Dir(Vec3 v) => A(turn.Rotate(v));
            double[] Place(Vec3 p) => A((offset + turn.Rotate(p) - origin) * 1000);
            foreach (var s in samples)
            {
                var m = new StudyWorldMoment { Time = s.Time, Gravity = Dir(s.Gravity), Acceleration = Dir(s.Acceleration), Spin = Dir(s.Omega), SpinChange = Dir(s.AngularAcceleration) };
                for (int k = 0; k < s.Loads.Count; k++)
                {
                    var (p, f, kind) = s.Loads[k];
                    var moment = Vec3.Zero;
                    if (kind == LoadSample.KindJoint)
                        while (k + 1 < s.Loads.Count && s.Loads[k + 1].Kind == LoadSample.KindJointTorque)
                        {
                            var (tp, tf, _) = s.Loads[++k];   // the joint's couple, two forces about its anchor
                            moment += (tp - p).Cross(tf);
                        }

                    int of = k < s.TouchOf.Count ? s.TouchOf[k] : 0;
                    if (of > 0)
                        while (k + 1 < s.TouchOf.Count && s.TouchOf[k + 1] == -of)
                        {
                            var (tp, tf, _) = s.Loads[++k];   // [hf-render] the couple of a face's friction, at this place of it
                            moment += (tp - p).Cross(tf);
                        }

                    if (f.LengthSquared == 0 && moment.LengthSquared == 0) continue;
                    m.Forces.Add(new StudyWorldForce
                    {
                        Kind = kind == LoadSample.KindContact ? StudyWorldForce.Contact : kind == LoadSample.KindRope ? StudyWorldForce.Rope : StudyWorldForce.Joint,
                        At = Place(p), Force = Dir(f), Moment = moment.LengthSquared > 0 ? Dir(moment) : null,
                        Touch = of > 0 ? of : (int?)null, Into = of > 0 && of <= s.Touches.Count && s.Touches[of - 1].LengthSquared > 0 ? Dir(s.Touches[of - 1]) : null
                    });
                }

                world.Moments.Add(m);
            }

            return new StudyLoad { Kind = StudyLoad.World, FromWorld = world, Magnitude = world.Moments.Max(m => m.Total) };
        }
    }

    internal static class StudyWorldCase
    {
        /// <summary>
        /// A world load on the mesh at each of its moments: every force over the surface round its place, spread with its exact
        /// total and moment; the part's weight and what its motion asks (its mass times −a, −α × r, −ω × (ω × r)) through its
        /// whole body. Their sum is what the simulation had besides them (the air, a magnet, a liquid), nothing where it had none.
        /// </summary>
        public static FemLoadCase Of(StudyWorldLoad world, ElasticModel model)
        {
            FemLoadCase? first = null;
            double share = world.Mass > 0 && model.Mass > 0 ? world.Mass / model.Mass : 1;
            foreach (var m in world.Used)
            {
                var lc = new FemLoadCase
                {
                    InertiaRelief = false, Time = m.Time, Gravity = (StudyWorldLoad.V(m.Gravity) - StudyWorldLoad.V(m.Acceleration)) * share,
                    AngularAcceleration = StudyWorldLoad.V(m.SpinChange) * share
                };
                var spin = StudyWorldLoad.V(m.Spin);
                if (spin.LengthSquared > 0) lc.Spins.Add(new SpinLoad(spin, model.CenterOfMass, share));
                var f = new double[3 * model.Mesh.Nodes.Count];
                foreach (var w in m.Forces)
                    if (w.Kind == StudyWorldForce.Joint) model.AddJointLoad(f, StudyWorldLoad.V(w.At) * 0.001, StudyWorldLoad.V(w.Force), StudyWorldLoad.V(w.Moment));
                int alone = 0;
                foreach (var touching in m.Forces.Where(w => w.Kind != StudyWorldForce.Joint).GroupBy(w => w.Touch ?? --alone))
                {
                    var touch = new TouchLoad(StudyWorldLoad.V(touching.First().Into));
                    foreach (var w in touching) touch.Places.Add((StudyWorldLoad.V(w.At) * 0.001, StudyWorldLoad.V(w.Force), StudyWorldLoad.V(w.Moment)));
                    ElasticModel.AddTouch(model.Mesh, touch, f);
                }

                for (int n = 0; n < model.Mesh.Nodes.Count; n++)
                {
                    var v = new Vec3(f[3 * n], f[3 * n + 1], f[3 * n + 2]);
                    if (v.X != 0 || v.Y != 0 || v.Z != 0) lc.NodeLoads.Add((n, v));
                }

                first ??= lc;
                first.Moments.Add(lc);
            }

            return first ?? throw new InvalidOperationException("Simülasyondan gelen yükte hiç an yok.");
        }

        /// <summary>How far a moment's loads are from balancing (the share of their sizes): its forces, and its moment over the part's half size.</summary>
        public static double Unbalanced(StudyWorldMoment m, double mass, ElasticModel model, Vec3 force, Vec3 momentAboutOrigin)
        {
            double size = m.Total + mass * (StudyWorldLoad.V(m.Gravity) - StudyWorldLoad.V(m.Acceleration)).Length;
            if (!(size > 0)) return 0;
            Vec3 lo = model.Mesh.Nodes[0], hi = lo;
            foreach (var p in model.Mesh.Nodes)
            {
                lo = Vec3.Min(lo, p);
                hi = Vec3.Max(hi, p);
            }

            var about = momentAboutOrigin - model.CenterOfMass.Cross(force);
            return Math.Max(force.Length / size, about.Length / (size * Math.Max(1e-9, (hi - lo).Length / 2)));
        }

        public static string Moment(StudyWorldMoment m) => m.Time.ToString("0.###", CultureInfo.CurrentCulture) + " s";
    }
}
