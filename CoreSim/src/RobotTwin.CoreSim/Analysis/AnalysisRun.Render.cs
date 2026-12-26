using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// "Render" side of the analysis: what a replay needs frame by frame — the pose and shaft /
    /// horn angle of every object exactly as the world scene draws it — and the flow around the
    /// whole assembly (all moving parts together, as they really sit at that instant).
    /// </summary>
    public static partial class AnalysisRun
    {
        internal sealed class PoseChannels
        {
            public string Id = string.Empty;
            public Channel Px = null!, Py = null!, Pz = null!, Qw = null!, Qx = null!, Qy = null!, Qz = null!, Port = null!, Temp = null!;
            public Channel? Lift, Drag, Deflection, Horn, ServoLoad, RodForce;

            /// <summary>[analiz-katmanlari-kalan] A wing's centre of lift in its own frame: its strips' points weighted by their lift (Cl × area).</summary>
            public Channel? LiftX, LiftY, LiftZ;
            public Channel? PlateLift, PlateDrag, PlateTorque, PlateAlpha, PlateCirculation, PlateCushion;   // [d20-1] a free plate's air
            public Channel? PropThrust;   // [air-disk] a propeller's thrust, which the render's air takes as a disc
            public Channel? GasP, GasT, Thrust, MassFlow, ExitV, Lit, Surface, Grain, Smoke, Hot, Water;   // [gas]
            public Channel? ChuteOpen, ChuteX, ChuteY, ChuteZ;   // [launch]

            // [flex] a flexible body: its readings, and each piece's pose in the body's frame for the replay
            public Channel? FlexTip, FlexMoment, FlexStress, FlexSafety, FlexSet, FlexThermal, FlexOval;
            public Channel? LiquidMass, LiquidEvaporated, LiquidBoiled;   // [shared] a liquid's mass and its vapour
            public Channel? LiquidVapour, LiquidMist, LiquidCondensed;   // [vapour] its vapour in the air, as mist, condensed back
            public Channel? LiquidVapourPeak, LiquidMistPeak;   // [vapour] its densest puff's vapour and mist (what the views show)
            public Channel? Wet;   // [vapour] the condensate on it now (a liquid's steam, the room's dew)
            public Channel[]? FlexPieces;   // 7 per piece: x y z qw qx qy qz
            public Channel[]? FlexPieceStress;   // [render] each piece's stress (MPa), for colouring the body in the replay
            public Channel[]? Hinge;   // [canli-mentese] 4 per living hinge: its fold (°), moment (N·m), outer strain (%), fatigue (Miner)
            public Channel[]? RegionPieces;   // [mesh-bolge] 7 per piece of a model split by its regions: its pose in the model's frame
            public Channel[]? ClothPoints;   // [kumas-zar] 3 per particle of a cloth: its place in the world
            public Channel? ClothNx, ClothNy;   // [kumas-zar] its grid
            public Channel? Heat, Inside;   // [render-isi] what the part's devices turn into heat, and its hottest node inside (a motor's winding)
            public List<(string Part, Channel Heat)>? Parts;   // [render-isi] and a board's parts, each its own
            public Channel? LiquidTemp, LiquidVapourTemp;   // [render] a liquid's temperature and its hottest puff's
        }

        internal static List<PoseChannels> PoseRecorder(WorldDocument world, ChannelStore store, WorldPhysics? heat = null)
        {
            var list = new List<PoseChannels>();
            // [vapour] condensate can gather on the parts where a liquid steams or the room's air is humid
            bool damp = world.Sdk.Atmosphere.Humidity > 0 || world.Objects.Any(WorldPhysics.IsLiquid);
            foreach (var o in world.Objects)
            {
                string id = o.Id;
                const string g = "Sahne/Poz (oynatma)";
                Channel C(string key, string label, string unit) => store.Get("pose/" + id + "/" + key, o.Name + " · " + label, unit, g);
                list.Add(new PoseChannels
                {
                    Id = id,
                    Px = C("px", "x", "m"), Py = C("py", "y", "m"), Pz = C("pz", "z", "m"),
                    Qw = C("qw", "qw", ""), Qx = C("qx", "qx", ""), Qy = C("qy", "qy", ""), Qz = C("qz", "qz", ""),
                    Port = C("port", "mil / kol açısı", "rad"),
                    Temp = store.Get("pose/" + id + "/temp", o.Name + " · sıcaklık", "°C", "Isı/Parça sıcaklıkları"),
                    Lift = WorldPhysics.IsWing(o) ? store.Get("aero/" + id + "/lift", o.Name + " · kaldırma (yüzey normali)", "N", "Uçuş/Kanat kuvvetleri") : null,
                    Drag = WorldPhysics.IsWing(o) ? store.Get("aero/" + id + "/drag", o.Name + " · sürükleme (akış yönü)", "N", "Uçuş/Kanat kuvvetleri") : null,
                    Deflection = WorldPhysics.IsWing(o) ? store.Get("aero/" + id + "/delta", o.Name + " · kumanda yüzeyi açısı", "°", "Uçuş/Kanat kuvvetleri") : null,
                    // [linkage] the pushrod: where the servo horn really is, what the air puts on it
                    Horn = WorldPhysics.HasLinkage(o) ? store.Get("aero/" + id + "/horn", o.Name + " · servo kolu açısı (yük altında)", "°", "Uçuş/İtme çubuğu") : null,
                    ServoLoad = WorldPhysics.HasLinkage(o) ? store.Get("aero/" + id + "/servo-load", o.Name + " · servoya binen menteşe yükü", "N·m", "Uçuş/İtme çubuğu") : null,
                    RodForce = WorldPhysics.HasLinkage(o) ? store.Get("aero/" + id + "/rod", o.Name + " · itme çubuğu kuvveti (+ çekme)", "N", "Uçuş/İtme çubuğu") : null,
                    LiftX = WorldPhysics.IsWing(o) ? store.Get("aero/" + id + "/col-x", o.Name + " · kaldırma merkezi x (kendi ekseninde)", "m", "Uçuş/Kanat kuvvetleri") : null,
                    LiftY = WorldPhysics.IsWing(o) ? store.Get("aero/" + id + "/col-y", o.Name + " · kaldırma merkezi y (kendi ekseninde)", "m", "Uçuş/Kanat kuvvetleri") : null,
                    LiftZ = WorldPhysics.IsWing(o) ? store.Get("aero/" + id + "/col-z", o.Name + " · kaldırma merkezi z (kendi ekseninde)", "m", "Uçuş/Kanat kuvvetleri") : null
                });
                var pc = list[list.Count - 1];
                if (heat != null && heat.HasDevices(id))
                {
                    const string hg = "Isı/Parça ısı güçleri";
                    pc.Heat = store.Get("pose/" + id + "/heat", o.Name + " · ısı gücü", "W", hg);
                    if (heat.HasInside(id)) pc.Inside = store.Get("pose/" + id + "/temp-inside", o.Name + " · en sıcak iç sıcaklık", "°C", "Isı/Parça sıcaklıkları");
                    if (o.Kind == WorldObjectKind.Board)
                        pc.Parts = heat.HeatedParts(id).Select(r => (r, store.Get("pose/" + id + "/heat/" + r, o.Name + " · " + r + " · ısı gücü", "W", hg))).ToList();
                }

                if (damp && !WorldPhysics.IsLiquid(o)) pc.Wet = store.Get("wet/" + id, o.Name + " · üstündeki yoğuşma", "g", "Sıvılar/Yoğuşma");
                if (ReadyParts.Of(o)?.Kind == ReadyPartKind.Propeller)
                    pc.PropThrust = store.Get("prop/" + id + "/thrust", o.Name + " · itki", "N", "Uçuş/Pervaneler");
                if (WorldPhysics.IsFreePlate(world, o))
                {
                    // [d20-1] a sheet, a card falling free: what its air does (Mechanics/PlateAero.cs)
                    Channel P(string key, string label, string unit) => store.Get("aero/" + id + "/plate-" + key, o.Name + " · " + label, unit, "Uçuş/Düşen plaka");
                    pc.PlateLift = P("lift", "plakanın kaldırması", "N");
                    pc.PlateDrag = P("drag", "plakanın sürüklemesi", "N");
                    pc.PlateTorque = P("torque", "havanın torku", "N·m");
                    pc.PlateAlpha = P("alpha", "hücum açısı", "°");
                    pc.PlateCirculation = P("circulation", "dolaşım", "m²/s");
                    pc.PlateCushion = P("cushion", "altındaki hava yastığı", "N");
                }
                if (WorldPhysics.IsVessel(o))
                {
                    // [gas] the chamber and the jet, for graphs and for drawing the plume in the replay
                    Channel Gas(string key, string label, string unit) => store.Get("gas/" + id + "/" + key, o.Name + " · " + label, unit, "Gaz ve roket/" + o.Name);
                    pc.GasP = Gas("p", "oda basıncı (gösterge)", "bar");
                    pc.GasT = Gas("t", "gaz sıcaklığı", "°C");
                    pc.Thrust = Gas("thrust", "itki", "N");
                    pc.MassFlow = Gas("mdot", "kütle akışı", "g/s");
                    pc.ExitV = Gas("ve", "çıkış hızı", "m/s");
                    pc.Smoke = Gas("smoke", "duman (yoğuşmuş ürün) akışı", "g/s");
                    pc.Hot = Gas("hot", "sıcak jet (1 = yanıyor)", "");
                    pc.Water = Gas("water", "kalan su", "L");
                    if (o.Parameters.ContainsKey("grain"))
                    {
                        pc.Lit = Gas("lit", "yanan yüzey", "%");
                        pc.Surface = Gas("surface", "yakıt yüzeyi sıcaklığı", "°C");
                        pc.Grain = Gas("grain", "kalan yakıt", "%");
                    }
                }

                if (WorldPhysics.IsCloth(o) && ClothGridOf(o) is var (cnx, cny))
                {
                    // [kumas-zar] every particle where it is: what the replay draws the sheet with
                    pc.ClothNx = store.Get("cloth/" + id + "/nx", o.Name + " · ızgara u", "", "Sahne/Poz (oynatma)");
                    pc.ClothNy = store.Get("cloth/" + id + "/ny", o.Name + " · ızgara v", "", "Sahne/Poz (oynatma)");
                    pc.ClothPoints = new Channel[cnx * cny * 3];
                    string[] axes = { "x", "y", "z" };
                    for (int k = 0; k < cnx * cny; k++)
                        for (int a = 0; a < 3; a++)
                            pc.ClothPoints[3 * k + a] = store.Get("clothp/" + id + "/" + k + "/" + axes[a], o.Name + " · parçacık " + k + " " + axes[a], "m", "Sahne/Poz (oynatma)");
                }

                if (WorldPhysics.IsFlexible(o))
                {
                    Channel Flex(string key, string label, string unit) => store.Get("flex/" + id + "/" + key, o.Name + " · " + label, unit, "Esnek gövde/" + o.Name);
                    pc.FlexTip = Flex("tip", "uç sehimi", "mm");
                    pc.FlexMoment = Flex("moment", "en büyük eğilme momenti", "N·m");
                    pc.FlexStress = Flex("stress", "en büyük eşdeğer gerilme (von Mises)", "MPa");
                    pc.FlexSafety = Flex("safety", "akmaya göre güvenlik katsayısı", "");
                    pc.FlexSet = Flex("set", "kalıcı uç şekli", "mm");
                    pc.FlexThermal = Flex("thermal", "ısıl gerilme (− basma)", "MPa");
                    pc.FlexOval = Flex("oval", "ovalleşme (ince boru)", "%");
                    // every piece (a plate's lattice too: as a beam's count, a plate's replay found too few and drew it flat)
                    int pieces = WorldPhysics.FlexPieceSizes(o)?.Count ?? WorldPhysics.FlexSegments(o) + 1;
                    pc.FlexPieces = new Channel[pieces * 7];
                    // [render] its stress piece by piece (a plate's cell by cell, in its lattice's order)
                    pc.FlexPieceStress = new Channel[pieces];
                    for (int i = 0; i < pieces; i++)
                        pc.FlexPieceStress[i] = store.Get("flexs/" + id + "/" + i, o.Name + " · parça " + i + " gerilmesi", "MPa", "Sahne/Gerilme (oynatma)");

                    string[] keys = { "px", "py", "pz", "qw", "qx", "qy", "qz" };
                    for (int i = 0; i < pieces; i++)
                        for (int k = 0; k < 7; k++)
                            pc.FlexPieces[i * 7 + k] = store.Get("flexp/" + id + "/" + i + "/" + keys[k], o.Name + " · parça " + i + " " + keys[k], k < 3 ? "m" : "", "Sahne/Poz (oynatma)");
                }
                else if (WorldPhysics.IsHinged(o))
                {
                    // [canli-mentese] its pieces (what the replay folds it with) and each band's state
                    int pieces = WorldPhysics.FlexPieceSizes(o)!.Count;
                    string[] keys = { "px", "py", "pz", "qw", "qx", "qy", "qz" };
                    pc.FlexPieces = new Channel[pieces * 7];
                    for (int i = 0; i < pieces; i++)
                        for (int k = 0; k < 7; k++)
                            pc.FlexPieces[i * 7 + k] = store.Get("flexp/" + id + "/" + i + "/" + keys[k], o.Name + " · parça " + i + " " + keys[k], k < 3 ? "m" : "", "Sahne/Poz (oynatma)");
                    pc.Hinge = new Channel[(pieces - 1) * 4];
                    for (int b = 0; b < pieces - 1; b++)
                    {
                        string band = "hinge/" + id + "/" + (b + 1) + "/", name = o.Name + " · menteşe " + (b + 1) + " ", group = "Canlı menteşe/" + o.Name;
                        pc.Hinge[b * 4] = store.Get(band + "angle", name + "katlanma açısı", "°", group);
                        pc.Hinge[b * 4 + 1] = store.Get(band + "moment", name + "eğilme momenti", "N·m", group);
                        pc.Hinge[b * 4 + 2] = store.Get(band + "strain", name + "dış lif şekil değiştirmesi", "%", group);
                        pc.Hinge[b * 4 + 3] = store.Get(band + "damage", name + "yorulma hasarı (Miner)", "", group);
                    }
                }

                if (WorldPhysics.SplitByRegions(o) is { } split)
                {
                    // [mesh-bolge] a model split by its flexible regions: each piece's pose (what the replay draws its triangles
                    // with, in the layout's order) and each band's state, as a living hinge's
                    string[] keys = { "px", "py", "pz", "qw", "qx", "qy", "qz" };
                    pc.RegionPieces = new Channel[split.Pieces.Count * 7];
                    for (int i = 0; i < split.Pieces.Count; i++)
                        for (int k = 0; k < 7; k++)
                            pc.RegionPieces[i * 7 + k] = store.Get("regp/" + id + "/" + i + "/" + keys[k], o.Name + " · parça " + (i + 1) + " " + keys[k], k < 3 ? "m" : "", "Sahne/Poz (oynatma)");
                    pc.Hinge = new Channel[split.Bands.Count * 4];
                    for (int b = 0; b < split.Bands.Count; b++)
                    {
                        string band = "hinge/" + id + "/" + (b + 1) + "/", name = o.Name + " · menteşe " + (b + 1) + " ", group = "Canlı menteşe/" + o.Name;
                        pc.Hinge[b * 4] = store.Get(band + "angle", name + "katlanma açısı", "°", group);
                        pc.Hinge[b * 4 + 1] = store.Get(band + "moment", name + "eğilme momenti", "N·m", group);
                        pc.Hinge[b * 4 + 2] = store.Get(band + "strain", name + "dış lif şekil değiştirmesi", "%", group);
                        pc.Hinge[b * 4 + 3] = store.Get(band + "damage", name + "yorulma hasarı (Miner)", "", group);
                    }
                }

                if (WorldPhysics.IsLiquid(o))
                {
                    Channel Liquid(string key, string label, string unit) => store.Get("liquid/" + id + "/" + key, o.Name + " · " + label, unit, "Sıvılar/" + o.Name);
                    pc.LiquidMass = Liquid("mass", "sıvı kütlesi", "g");
                    pc.LiquidEvaporated = Liquid("evaporated", "buharlaşan kütle", "g");
                    pc.LiquidBoiled = Liquid("boiled", "kaynayan kütle", "g");
                    pc.LiquidVapour = Liquid("vapour", "havadaki buharı", "g");
                    pc.LiquidMist = Liquid("mist", "havadaki sisi (yoğuşmuş damlacık)", "g");
                    pc.LiquidCondensed = Liquid("condensed", "parçalarda yoğuşan", "g");
                    pc.LiquidVapourPeak = Liquid("vapour_peak", "en yoğun buharı (odanınkinin üstünde)", "g/m³");
                    pc.LiquidMistPeak = Liquid("mist_peak", "en yoğun sisi", "g/m³");
                    pc.LiquidTemp = Liquid("temp", "sıvı sıcaklığı", "°C");
                    pc.LiquidVapourTemp = Liquid("vapour_temp", "en sıcak buharı", "°C");
                }

                if (o.Parameters.ContainsKey("parachute"))
                {
                    Channel Chute(string key, string label, string unit) => store.Get("chute/" + id + "/" + key, o.Name + " · " + label, unit, "Paraşüt/" + o.Name);
                    pc.ChuteOpen = Chute("open", "paraşüt açıklığı", "");
                    pc.ChuteX = Chute("px", "çekme yönü x", "");
                    pc.ChuteY = Chute("py", "çekme yönü y", "");
                    pc.ChuteZ = Chute("pz", "çekme yönü z", "");
                }
            }

            return list;
        }

        /// <summary>
        /// [render-yeni-fizik] The field's work through the run: the magnetic force on each cable carrying a current (N, from
        /// the other currents and the magnets) and the eddy currents' braking force and heat in each conductor moving near a
        /// magnet. A cable's channel starts once a force acts on it; a conductor's once its eddy currents are computed.
        /// </summary>
        internal static void RecordFieldEffects(WorldPhysics? physics, ChannelStore store, WorldDocument world)
        {
            if (physics is not { HasFieldSources: true }) return;
            foreach (var c in world.Cables)
            {
                var f = physics.MagneticForceOnCable(c.Id);
                string key = "cablef/" + c.Id;
                if (f.LengthSquared == 0 && store.Find(key) == null) continue;
                string name = (world.Find(c.A.ObjectId)?.Name ?? c.A.ObjectId) + " → " + (world.Find(c.B.ObjectId)?.Name ?? c.B.ObjectId);
                store.Set(store.Get(key, name + " · manyetik kuvvet", "N", "Elektrik/Kablolara etkiyen kuvvet"), f.Length);
            }

            foreach (var o in world.Objects)
            {
                if (physics.EddyState(o.Id) is not { } e) continue;
                store.Set(store.Get("eddy/" + o.Id + "/force", o.Name + " · girdap akımı frenlemesi", "N", "Elektrik/Girdap akımları"), e.Force);
                store.Set(store.Get("eddy/" + o.Id + "/heat", o.Name + " · girdap akımı ısısı", "W", "Elektrik/Girdap akımları"), e.Heat);
            }
        }

        /// <summary>
        /// [analiz-katmanlari-kalan] Each cable in a circuit: the current the circuit solved through it (A, from end A to end B)
        /// and the voltage it drops (V), for the current density and voltage drop layers. A cable's channels start once the
        /// circuit has it.
        /// </summary>
        internal static void RecordCables(RobotTwin.CoreSim.Automation.SimRunner runner, ChannelStore store, WorldDocument world)
        {
            if (!(runner is RobotTwin.CoreSim.Automation.WorldRunner wr) || wr.Circuit == null) return;
            foreach (var c in world.Cables)
            {
                var st = wr.CableState(c);
                if (st["current_a"] is not { } current) continue;
                string name = (world.Find(c.A.ObjectId)?.Name ?? c.A.ObjectId) + " → " + (world.Find(c.B.ObjectId)?.Name ?? c.B.ObjectId);
                store.Set(store.Get("cable/" + c.Id + "/current", name + " · akım", "A", "Elektrik/Kablolar"), (double)current);
                store.Set(store.Get("cable/" + c.Id + "/drop", name + " · gerilim düşümü", "V", "Elektrik/Kablolar"), (double?)st["drop_v"] ?? 0);
            }
        }

        internal static void RecordPoses(WorldPhysics? physics, ChannelStore store, List<PoseChannels> list, WorldDocument world, double rate = 0)
        {
            var wet = physics?.CondensateByObject();
            foreach (var p in list)
            {
                Vec3 pos;
                Quat q;
                if (physics?.PoseOf(p.Id) is { } pose)
                {
                    pos = pose.Position;
                    q = pose.Orientation;
                }
                else if (world.Find(p.Id) is { } o)
                {
                    pos = new Vec3(o.Pose.X, o.Pose.Y, o.Pose.Z);
                    q = Automation.J.FromRpy(o.Pose.Roll * Math.PI / 180, o.Pose.Pitch * Math.PI / 180, o.Pose.Yaw * Math.PI / 180);
                }
                else continue;

                store.Set(p.Px, pos.X);
                store.Set(p.Py, pos.Y);
                store.Set(p.Pz, pos.Z);
                store.Set(p.Qw, q.W);
                store.Set(p.Qx, q.X);
                store.Set(p.Qy, q.Y);
                store.Set(p.Qz, q.Z);
                store.Set(p.Port, physics?.PortAngle(p.Id) ?? 0);
                store.Set(p.Temp, physics?.TemperatureOf(p.Id) ?? world.Environment.AmbientC);
                if (p.Heat != null) store.Set(p.Heat, physics?.HeatOf(p.Id) ?? 0);
                if (p.Inside != null) store.Set(p.Inside, physics?.HottestOf(p.Id) ?? world.Environment.AmbientC);
                if (p.Parts != null)
                {
                    var lost = physics?.TakeDeviceHeat(p.Id);
                    foreach (var (part, channel) in p.Parts) store.Set(channel, lost != null && lost.TryGetValue(part, out double j) ? j * rate : 0);
                }

                if (p.Wet != null) store.Set(p.Wet, (wet != null && wet.TryGetValue(p.Id, out double kg) ? kg : 0) * 1000);
                if (p.GasP != null)
                {
                    var g = physics?.GasOf(p.Id);
                    store.Set(p.GasP, g != null ? g.GaugePressure / 1e5 : 0);
                    store.Set(p.GasT!, g != null ? g.TemperatureK - 273.15 : world.Environment.AmbientC);
                    store.Set(p.Thrust!, g?.Thrust ?? 0);
                    store.Set(p.MassFlow!, (g?.MassFlow ?? 0) * 1000);
                    store.Set(p.ExitV!, g?.ExitVelocity ?? 0);
                    store.Set(p.Smoke!, (g?.SmokeRate ?? 0) * 1000);
                    store.Set(p.Hot!, g != null && (g.Burning || g.IgniterBurning) ? 1 : 0);
                    store.Set(p.Water!, g?.WaterLitres ?? 0);
                    if (p.Lit != null)
                    {
                        store.Set(p.Lit, (g?.LitFraction ?? 0) * 100);
                        store.Set(p.Surface!, g != null && g.SurfaceK > 0 ? g.SurfaceK - 273.15 : world.Environment.AmbientC);
                        store.Set(p.Grain!, (g?.GrainLeft ?? 1) * 100);
                    }
                }

                if (p.FlexTip != null)
                {
                    // [flex] the readings, and the pieces in the body's frame (what the replay bends the body with)
                    var f = physics?.FlexStateOf(p.Id);
                    store.Set(p.FlexTip, (f?.TipDeflection ?? 0) * 1000);
                    store.Set(p.FlexMoment!, f?.Moment ?? 0);
                    store.Set(p.FlexStress!, (f?.EquivalentStress ?? 0) / 1e6);
                    store.Set(p.FlexSafety!, f is { } fr && !double.IsInfinity(fr.SafetyFactor) ? fr.SafetyFactor : 0);
                    store.Set(p.FlexSet!, (f?.ResidualTip ?? 0) * 1000);
                    store.Set(p.FlexThermal!, (f?.ThermalStress ?? 0) / 1e6);
                    store.Set(p.FlexOval!, (f?.Ovalization ?? 0) * 100);
                    if (p.FlexPieceStress != null)
                    {
                        var stresses = physics?.FlexPieceStresses(p.Id);
                        for (int i = 0; i < p.FlexPieceStress.Length; i++) store.Set(p.FlexPieceStress[i], (stresses != null && i < stresses.Length ? stresses[i] : 0) / 1e6);
                    }
                }

                if (p.FlexPieces != null)
                {
                    // [flex] [canli-mentese] the pieces in the body's frame: what the replay bends or folds the body with
                    var pieces = physics?.FlexPiecesLocal(p.Id);
                    for (int i = 0; i * 7 < p.FlexPieces.Length; i++)
                    {
                        var (pp, pq, _) = pieces != null && i < pieces.Count ? pieces[i] : (Vec3.Zero, Quat.Identity, 0.0);
                        double[] v = { pp.X, pp.Y, pp.Z, pq.W, pq.X, pq.Y, pq.Z };
                        for (int k = 0; k < 7; k++) store.Set(p.FlexPieces[i * 7 + k], v[k]);
                    }
                }

                if (p.ClothPoints != null)
                {
                    // [kumas-zar] the sheet's particles in the world
                    var sheet = physics?.ClothOf(p.Id);
                    var ps = sheet?.Positions;
                    store.Set(p.ClothNx!, sheet?.Nx ?? 0);
                    store.Set(p.ClothNy!, sheet?.Ny ?? 0);
                    for (int k = 0; 3 * k < p.ClothPoints.Length; k++)
                    {
                        var at = ps != null && k < ps.Count ? ps[k] : Vec3.Zero;
                        store.Set(p.ClothPoints[3 * k], at.X);
                        store.Set(p.ClothPoints[3 * k + 1], at.Y);
                        store.Set(p.ClothPoints[3 * k + 2], at.Z);
                    }
                }

                if (p.RegionPieces != null)
                {
                    // [mesh-bolge] the pieces in the model's frame
                    var pieces = physics?.RegionPiecesLocal(p.Id);
                    for (int i = 0; i * 7 < p.RegionPieces.Length; i++)
                    {
                        var (pp, pq) = pieces != null && i < pieces.Length ? pieces[i] : (Vec3.Zero, Quat.Identity);
                        double[] v = { pp.X, pp.Y, pp.Z, pq.W, pq.X, pq.Y, pq.Z };
                        for (int k = 0; k < 7; k++) store.Set(p.RegionPieces[i * 7 + k], v[k]);
                    }
                }

                if (p.Hinge != null)
                {
                    // [canli-mentese] each band's fold, moment, outer strain and fatigue
                    var hinges = physics?.LivingHingesOf(p.Id);
                    for (int b = 0; b * 4 < p.Hinge.Length; b++)
                    {
                        var h = hinges != null && b < hinges.Count ? hinges[b] : null;
                        store.Set(p.Hinge[b * 4], (h?.Angle ?? 0) * 180 / Math.PI);
                        store.Set(p.Hinge[b * 4 + 1], h?.Moment ?? 0);
                        store.Set(p.Hinge[b * 4 + 2], (h?.Strain ?? 0) * 100);
                        store.Set(p.Hinge[b * 4 + 3], h?.Damage ?? 0);
                    }
                }

                if (p.LiquidMass != null)
                {
                    WorldPhysics.LiquidItem? liquid = null;
                    if (physics != null)
                        foreach (var l in physics.Liquids)
                            if (l.Object.Id == p.Id) liquid = l;
                    store.Set(p.LiquidMass, (liquid?.Body.TotalMass ?? 0) * 1000);
                    store.Set(p.LiquidEvaporated!, (liquid?.Evaporated ?? 0) * 1000);
                    store.Set(p.LiquidBoiled!, (liquid?.Boiled ?? 0) * 1000);
                    var vapour = liquid != null && physics != null ? physics.VapourFrom(liquid) : default;
                    store.Set(p.LiquidVapour!, vapour.InAir * 1000);
                    store.Set(p.LiquidMist!, vapour.Mist * 1000);
                    store.Set(p.LiquidCondensed!, vapour.Condensed * 1000);
                    double densest = 0, misty = 0, hottest = world.Environment.AmbientC;
                    if (liquid != null && physics != null)
                        foreach (var v in physics.Vapour)
                        {
                            if (v.Source != liquid) continue;
                            densest = Math.Max(densest, v.VapourDensity);
                            misty = Math.Max(misty, v.MistDensity);
                            hottest = Math.Max(hottest, v.Temperature);
                        }

                    store.Set(p.LiquidVapourPeak!, densest * 1000);
                    store.Set(p.LiquidMistPeak!, misty * 1000);
                    store.Set(p.LiquidTemp!, liquid?.Temperature ?? world.Environment.AmbientC);
                    store.Set(p.LiquidVapourTemp!, hottest);
                }

                if (p.ChuteOpen != null)
                {
                    var c = physics?.ParachuteOf(p.Id);
                    store.Set(p.ChuteOpen, c is { Deployed: true } ? Math.Max(0.05, c.Value.Open) : 0);
                    store.Set(p.ChuteX!, c?.Pull.X ?? 0);
                    store.Set(p.ChuteY!, c?.Pull.Y ?? 0);
                    store.Set(p.ChuteZ!, c?.Pull.Z ?? 1);
                }
                if (p.PropThrust != null && physics?.PropReadout(p.Id) is { } prop) store.Set(p.PropThrust, prop.Thrust);
                if (p.PlateLift != null && physics?.PlateOf(p.Id) is { } plate)
                {
                    var air = plate.Last;
                    store.Set(p.PlateLift, air.Lift.Length);
                    store.Set(p.PlateDrag!, air.Drag.Length);
                    store.Set(p.PlateTorque!, air.Torque.Length);
                    store.Set(p.PlateAlpha!, air.AngleOfAttack * 180 / Math.PI);
                    store.Set(p.PlateCirculation!, air.Circulation);
                    store.Set(p.PlateCushion!, air.Cushion.Length);
                }

                if (p.Lift != null && physics?.WingLoads(p.Id) is { } wl)
                {
                    // Wind axes from the reference angle of attack (sideslip is small for these parts).
                    double a = wl.Alpha;
                    var flow = new Vec3(-Math.Cos(a), 0, Math.Sin(a));
                    double drag = wl.Force.Dot(flow);
                    store.Set(p.Lift, (wl.Force - flow * drag).Length * Math.Sign(wl.Force.Z));
                    store.Set(p.Drag!, drag);
                    store.Set(p.Deflection!, physics.WingDeflection(p.Id));
                    // [analiz-katmanlari-kalan] the centre of lift: the strips' quarter-chord points weighted by their lift
                    double sum = 0;
                    var at = Vec3.Zero;
                    foreach (var (point, cl, _, area) in physics.WingStrips(p.Id))
                    {
                        sum += cl * area;
                        at += point * (cl * area);
                    }

                    if (Math.Abs(sum) > 1e-12 && p.LiftX != null)
                    {
                        at = at * (1 / sum);
                        store.Set(p.LiftX, at.X);
                        store.Set(p.LiftY!, at.Y);
                        store.Set(p.LiftZ!, at.Z);
                    }
                    if (p.Horn != null && physics.LinkageOf(p.Id) is { } lk)
                    {
                        store.Set(p.Horn, lk.Horn * 180 / Math.PI);
                        store.Set(p.ServoLoad!, lk.ServoLoad);
                        store.Set(p.RodForce!, lk.RodForce);
                    }
                }
            }
        }

        /// <summary>Recorded pose of an object at sample <paramref name="i"/> (null when it was not recorded).</summary>
        public static (Vec3 Position, Quat Orientation, double Port)? RecordedPose(ChannelStore store, string objectId, int i)
        {
            var px = store.Find("pose/" + objectId + "/px");
            if (px == null || i < 0 || i >= px.Count) return null;
            double V(string k) => store.Find("pose/" + objectId + "/" + k) is { } c && i < c.Count ? c[i] : 0;
            var q = new Quat(V("qw"), V("qx"), V("qy"), V("qz"));
            return (new Vec3(px[i], V("py"), V("pz")), q, V("port"));
        }

        /// <summary>[flex] A flexible body's recorded pieces in its own frame at sample <paramref name="i"/>, or null when none were recorded.</summary>
        public static List<(Vec3 Position, Quat Orientation, double Length)>? RecordedFlexPieces(ChannelStore store, string objectId, int i)
        {
            var list = new List<(Vec3, Quat, double)>();
            for (int k = 0; ; k++)
            {
                var px = store.Find("flexp/" + objectId + "/" + k + "/px");
                if (px == null || i < 0 || i >= px.Count) break;
                double V(string key) => store.Find("flexp/" + objectId + "/" + k + "/" + key) is { } c && i < c.Count ? c[i] : 0;
                list.Add((new Vec3(px[i], V("py"), V("pz")), new Quat(V("qw"), V("qx"), V("qy"), V("qz")), 0.0));
            }

            return list.Count > 0 ? list : null;
        }

        /// <summary>
        /// [kumas-zar] A cloth's grid as the world lays it out (Sandbox/WorldPhysics.Cloth.cs BuildCloths): its box's two longer
        /// sides, "cloth.cells" (24) along the longer.
        /// </summary>
        internal static (int Nx, int Ny)? ClothGridOf(WorldObject o)
        {
            double[] size = { o.SizeX, o.SizeY, o.SizeZ };
            int thin = size[0] <= size[1] && size[0] <= size[2] ? 0 : size[1] <= size[2] ? 1 : 2;
            int u = (thin + 1) % 3, v = (thin + 2) % 3;
            if (size[u] < size[v]) (u, v) = (v, u);
            if (!(size[u] > 0 && size[v] > 0)) return null;
            double c = o.Parameters.TryGetValue("cloth.cells", out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cv) ? cv : 24;
            int cells = Math.Max(2, Math.Min(80, (int)Math.Round(c)));
            return (cells + 1, Math.Max(2, (int)Math.Round(cells * size[v] / size[u]) + 1));
        }

        /// <summary>[kumas-zar] A cloth's recorded particles (world, x y z each) and grid at sample <paramref name="i"/>, or null.</summary>
        public static (float[] Positions, int Nx, int Ny)? RecordedCloth(ChannelStore store, string objectId, int i)
        {
            if (store.Find("cloth/" + objectId + "/nx") is not { } cx || store.Find("cloth/" + objectId + "/ny") is not { } cy || i < 0 || i >= cx.Count || i >= cy.Count) return null;
            int nx = (int)Math.Round(cx[i]), ny = (int)Math.Round(cy[i]);
            if (nx < 2 || ny < 2) return null;
            var xyz = new float[nx * ny * 3];
            string[] axes = { "x", "y", "z" };
            for (int k = 0; k < nx * ny; k++)
                for (int a = 0; a < 3; a++)
                {
                    if (store.Find("clothp/" + objectId + "/" + k + "/" + axes[a]) is not { } ch || i >= ch.Count) return null;
                    xyz[3 * k + a] = (float)ch[i];
                }

            return (xyz, nx, ny);
        }

        /// <summary>[mesh-bolge] A split model's recorded pieces in its own frame at sample <paramref name="i"/> (the layout's order), or null.</summary>
        public static List<(Vec3 Position, Quat Orientation)>? RecordedRegionPieces(ChannelStore store, string objectId, int i)
        {
            var list = new List<(Vec3, Quat)>();
            for (int k = 0; ; k++)
            {
                var px = store.Find("regp/" + objectId + "/" + k + "/px");
                if (px == null || i < 0 || i >= px.Count) break;
                double V(string key) => store.Find("regp/" + objectId + "/" + k + "/" + key) is { } c && i < c.Count ? c[i] : 0;
                list.Add((new Vec3(px[i], V("py"), V("pz")), new Quat(V("qw"), V("qx"), V("qy"), V("qz"))));
            }

            return list.Count > 0 ? list : null;
        }

        /// <summary>Sample index at (or just before) a time.</summary>
        public static int SampleAt(ChannelStore store, double time)
        {
            int lo = 0, hi = store.Count - 1;
            if (hi < 0) return -1;
            double t0 = store.Time(0);
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (store.Time(mid) - t0 <= time) lo = mid;
                else hi = mid - 1;
            }

            return lo;
        }

        /// <summary>
        /// Wind-tunnel test: 3D lattice-Boltzmann flow around every moving part together, at a few instants of the
        /// recording. The parts are held where they were and air of the test speed is blown at them from the chosen
        /// direction (<see cref="AnalysisSettings.TunnelAir"/>). Result per keyframe: force on the assembly (N, world
        /// frame), its drag coefficient, the grid uncertainty and streamlines. The real air over time is <see cref="AirFlow"/>.
        /// </summary>
        public static List<CfdResult> AeroAssembly(WorldDocument world, PhysicsScene? scene, AnalysisResult r, AnalysisSettings s,
            CancellationToken cancel, Action<double>? progress = null, WorldPhysics? physics = null)
        {
            var frames = new List<CfdResult>();
            var parts = world.Objects
                .Where(o => !o.IsStatic)
                .Select(o => PartOf(world, scene, o.Id, physics))
                .Where(p => p != null && !p.IsStatic)
                .Cast<PartGeometry>()
                .ToList();
            if (parts.Count == 0 || r.Channels.Count == 0) return frames;
            int keys = Math.Max(1, Math.Min(6, (int)Math.Ceiling(r.Channels.Duration * 2)));
            for (int k = 0; k < keys; k++)
            {
                if (cancel.IsCancellationRequested) break;
                double t = keys == 1 ? r.Channels.Duration / 2 : r.Channels.Duration * (k + 0.5) / keys;
                int i = SampleAt(r.Channels, t);
                // The first frame is also solved on a coarser grid for the grid-convergence estimate.
                var cfd = AeroFrame(world, parts, r, s, i, k == 0, cancel, p => progress?.Invoke((k + p) / keys));
                if (cfd != null) frames.Add(cfd);
            }

            return frames;
        }

        private static CfdResult? AeroFrame(WorldDocument world, List<PartGeometry> parts, AnalysisResult r, AnalysisSettings s, int sample,
            bool gridStudy, CancellationToken cancel, Action<double>? progress)
        {
            var store = r.Channels;
            var solids = new List<Solid>();
            var seen = new List<Func<double, Solid>>();   // [kabuk-hava] as a lattice of given cells sees each
            foreach (var p in parts)
            {
                var pose = RecordedPose(store, p.ObjectId, sample);
                var pos = pose?.Position ?? p.Position;
                var q = pose?.Orientation ?? p.Orientation;
                // The part's solid is in its body frame; the body centre is offset from the object origin.
                solids.Add(p.Solid.Transformed(BodyCentre(p, pos, q), q * p.BodyTurn));
                seen.Add(cell => p.On(cell).Transformed(BodyCentre(p, pos, q), q * p.BodyTurn));
            }

            // Wind tunnel: the assembly is held at this instant's pose and the chosen air is blown at it.
            var rel = s.TunnelAir;
            double speed = rel.Length;
            if (speed < 1e-3) return null;
            var dir = rel / speed;

            // Grid frame: x along the relative wind, z as close to world up as possible.
            var up = Math.Abs(dir.Dot(Vec3.UnitZ)) > 0.95 ? Vec3.UnitX : Vec3.UnitZ;
            var gy = up.Cross(dir).Normalized();
            var gz = dir.Cross(gy);
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var so in solids)
            {
                var b = so.Bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = new Vec3((c & 1) != 0 ? b.Max.X : b.Min.X, (c & 2) != 0 ? b.Max.Y : b.Min.Y, (c & 4) != 0 ? b.Max.Z : b.Min.Z);
                    var l = new Vec3(corner.Dot(dir), corner.Dot(gy), corner.Dot(gz));
                    lo = new Vec3(Math.Min(lo.X, l.X), Math.Min(lo.Y, l.Y), Math.Min(lo.Z, l.Z));
                    hi = new Vec3(Math.Max(hi.X, l.X), Math.Max(hi.Y, l.Y), Math.Max(hi.Z, l.Z));
                }
            }

            double width = hi.Y - lo.Y, height = hi.Z - lo.Z;
            double d = Math.Max(Math.Max(width, height), 1e-3);
            int res = Math.Max(10, Math.Min(40, s.AeroResolution));
            double re = speed * d / AirViscosity;
            var thickness = parts.Select(p => p.Thinnest / 2).ToList();
            double share = gridStudy ? 0.7 : 1;
            var flow = SolveAssembly(seen, thickness, dir, gy, gz, lo, hi, d, res, re, s, cancel, p => progress?.Invoke(p * share));
            if (flow == null) return null;
            r.ComputeDevice = flow.Device;
            if (flow.GpuProblem.Length > 0) r.Note($"Hava akışı CPU'da hesaplandı ({flow.GpuProblem}).");
            double gci = double.NaN;
            Numerics.ConvergenceStudy? study = null;
            if (gridStudy)
            {
                // [convergence] two coarser grids (1.5× and 2.25× the cell): a three-grid study of Cd when the coarsest still
                // resolves the body, else Roache's two-grid index (safety factor 3, the lattice-Boltzmann method's order 2)
                int midRes = Math.Max(8, (int)Math.Round(res / 1.5)), lowRes = (int)Math.Round(res / 2.25);
                var coarse = SolveAssembly(seen, thickness, dir, gy, gz, lo, hi, d, midRes, re, s, cancel,
                    p => progress?.Invoke(share + p * (1 - share) * 0.6));
                var coarsest = coarse != null && lowRes >= 8 && lowRes < midRes
                    ? SolveAssembly(seen, thickness, dir, gy, gz, lo, hi, d, lowRes, re, s, cancel, p => progress?.Invoke(share + (1 - share) * (0.6 + 0.4 * p)))
                    : null;
                if (coarse != null && Math.Abs(flow.Cd) > 1e-9)
                {
                    if (coarsest != null && coarsest.Dx > coarse.Dx * 1.05 && coarse.Dx > flow.Dx * 1.05)
                    {
                        study = Numerics.GridConvergence.ThreeGrids(flow.Dx, flow.Cd, coarse.Dx, coarse.Cd, coarsest.Dx, coarsest.Cd);
                        gci = study.Kind is Numerics.ConvergenceKind.Monotonic or Numerics.ConvergenceKind.Oscillatory or Numerics.ConvergenceKind.Converged
                            ? study.GciFine
                            : Numerics.GridConvergence.TwoGrids(flow.Dx, flow.Cd, coarse.Dx, coarse.Cd);
                    }
                    else gci = Numerics.GridConvergence.TwoGrids(flow.Dx, flow.Cd, coarse.Dx, coarse.Cd);
                }
            }

            var lbm = flow.Lbm;
            double dx = flow.Dx, u = flow.U;
            var origin = flow.Origin;
            int nx = lbm.Nx, ny = lbm.Ny, nz = lbm.Nz;
            var fl = flow.Force;
            double rho = world.Environment.AirDensity ?? 1.2;
            double scale = rho * speed * speed * dx * dx / (u * u);   // lattice force → newtons
            var force = (dir * fl.X + gy * fl.Y + gz * fl.Z) * scale;
            double area = flow.Area * dx * dx;
            var speedField = new float[lbm.Ux.Length];
            for (int c = 0; c < speedField.Length; c++)
            {
                speedField[c] = lbm.Solid[c] ? 0f : (float)(Math.Sqrt(lbm.Ux[c] * lbm.Ux[c] + lbm.Uy[c] * lbm.Uy[c] + lbm.Uz[c] * lbm.Uz[c]) / u * speed);
            }

            var result = new CfdResult
            {
                Name = "Montaj (tüm hareketli parçalar)",
                Is3D = true,
                Time = store.Time(sample) - store.Time(0),
                Nx = nx,
                Ny = ny,
                Nz = nz,
                Dx = dx,
                Speed = speed,
                ReferenceLength = d,
                ReferenceArea = area,
                ReynoldsPhysical = re,
                ReynoldsLattice = flow.ReLattice,
                Tau = flow.Tau,
                LatticeSpeed = u,
                AirDensity = rho,
                TimeStep = dx * u / speed,
                MeanCd = flow.Cd,
                MeanCl = flow.Cl,
                BlockageRatio = flow.Area / ((double)ny * nz),
                GridUncertainty = gci,
                Converged = flow.Converged,
                Speed3D = speedField,
                Solid = (bool[])lbm.Solid.Clone(),
                Origin = dir * origin.X + gy * origin.Y + gz * origin.Z,
                AxisX = dir,
                AxisY = gy,
                AxisZ = gz,
                Force = force
            };
            // [render] the whole field (coarsened, world frame) for streamlines and sections through the tunnel's air
            double toPhys = speed / u;
            result.KeepField((x, y, z) =>
            {
                int i = lbm.Index(x, y, z);
                var v = (dir * lbm.Ux[i] + gy * lbm.Uy[i] + gz * lbm.Uz[i]) * toPhys;
                return (v, (lbm.Rho[i] - 1) / 3 * rho * toPhys * toPhys, lbm.Solid[i]);
            });
            result.Notes.Add($"{parts.Count} parça birlikte, bağıl hava {speed:0.##} m/s, Re = {re:0}; hücre {dx * 1000:0.#} mm (boyda {d / dx:0} hücre), ağ {nx}×{ny}×{nz}.");
            result.Notes.Add(flow.CappedRe
                ? $"Gerçek Re'de çözüm kararsız kaldı; ağda Re {flow.ReLattice:0} + Smagorinsky ile çözüldü: sürükleme yaklaşıktır."
                : re > 1500 ? "Gerçek Reynolds sayısıyla çözüldü (düzenlenmiş çarpışma + Smagorinsky LES)." : "Gerçek Reynolds sayısıyla, türbülans modeli olmadan çözüldü.");
            result.Notes.Add($"Eğri duvar: {lbm.CurvedLinks} bağlantıda gerçek yüzey konumu kullanıldı (ikinci derece sınır). Tıkanma oranı %{result.BlockageRatio * 100:0.#}, yanlar açık sınır (ortam basıncı).");
            // Boundary layer against the cell: laminar Blasius below Re 5·10⁵, turbulent 1/7 power law above.
            bool turbulent = re > 5e5;
            double delta = turbulent ? 0.37 * d * Math.Pow(re, -0.2) : 5 * d / Math.Sqrt(Math.Max(re, 1));
            double cf = turbulent ? 0.0576 * Math.Pow(re, -0.2) : 0.664 / Math.Sqrt(Math.Max(re, 1));
            double yPlus = 0.5 * dx * speed * Math.Sqrt(cf / 2) / AirViscosity;
            result.WallYPlus = yPlus;
            result.Notes.Add(delta < 2 * dx
                ? $"Sınır tabaka ≈ {delta * 1000:0.##} mm, hücre {dx * 1000:0.#} mm (y+ ≈ {yPlus:0}): sınır tabaka çözülmüyor; yüzey sürtünmesi eksik, keskin kenarlı küt cisimlerin basınç sürüklemesi geçerlidir."
                : $"Sınır tabaka ≈ {delta * 1000:0.##} mm, en az iki hücre (y+ ≈ {yPlus:0}).");
            result.Notes.Add(flow.Converged ? "Kuvvet oturdu (son pencereler %1 içinde)." : "Kuvvet salınımlı (girdap kopması ya da süre yetmedi): son pencerelerin ortalaması.");
            if (study is { Kind: Numerics.ConvergenceKind.Monotonic } st)
                result.Notes.Add($"Izgara yakınsaması (üç ızgara): Cd {st.F3:0.###} → {st.F2:0.###} → {st.F1:0.###}, gözlenen mertebe {st.Order:0.0}, ızgaradan bağımsız Cd ≈ {st.Extrapolated:0.###}, belirsizlik (GCI) ±%{gci * 100:0.#}.");
            else if (study is { Kind: Numerics.ConvergenceKind.Divergent } sd)
                result.Notes.Add($"Izgara yakınsaması (üç ızgara): Cd {sd.F3:0.###} → {sd.F2:0.###} → {sd.F1:0.###}, fark ızgara inceldikçe büyüyor: henüz yakınsama bölgesinde değil (çözünürlüğü artırın); iki ızgaradan GCI ±%{gci * 100:0.#}.");
            else if (!double.IsNaN(gci)) result.Notes.Add($"Izgara belirsizliği (GCI{(study != null ? ", üç ızgara" : ", iki ızgara")}): Cd ±%{gci * 100:0.#}.");
            if (thickness.Any(t => t < 2 * dx)) result.Notes.Add("Hücreden ince yüzeyler bir hücre kalınlığında temsil edildi (kanat kuvvetleri kanat modelinden gelir).");
            Streamlines(lbm, result, (lo.Y + hi.Y) / 2 - origin.Y, (lo.Z + hi.Z) / 2 - origin.Z, d, u, speed);
            return result;
        }

        private sealed class AssemblyFlow
        {
            public Lbm3D Lbm = null!;
            public string Device = "CPU", GpuProblem = string.Empty;   // [per-gpu]
            public Vec3 Origin, Force;
            public double Dx, U, Tau, ReLattice, Area, Cd, Cl;
            public bool Converged, CappedRe;
        }

        /// <summary>
        /// One 3D flow solution around the assembly: cell-centred grid (x along the wind), solids by their signed distance
        /// (cells whose centre is inside; parts thinner than two cells conservatively), the true surface position on every
        /// fluid–solid link for the curved wall, an open far field 3.2 d across, 1.5 d upstream and 4 d behind, an absorbing
        /// layer along the edges. Runs in windows until the force settles. At the real Reynolds number; if that goes
        /// unstable, once more at Re 1500.
        /// </summary>
        private static AssemblyFlow? SolveAssembly(List<Func<double, Solid>> seen, List<double> thickness, Vec3 dir, Vec3 gy, Vec3 gz, Vec3 lo, Vec3 hi,
            double d, int res, double re, AnalysisSettings s, CancellationToken cancel, Action<double>? progress)
        {
            double length = hi.X - lo.X;
            double dx = d / res;
            const double maxCells = 3.2e6;
            int nx = (int)Math.Ceiling((length + 5.5 * d) / dx), ny = (int)Math.Ceiling(3.2 * d / dx);
            double cells = (double)nx * ny * ny;
            if (cells > maxCells)
            {
                dx *= Math.Pow(cells / maxCells, 1.0 / 3) * 1.01;
                nx = (int)Math.Ceiling((length + 5.5 * d) / dx);
                ny = (int)Math.Ceiling(3.2 * d / dx);
            }

            var seat = new CellSeat(dx, sheets: true, axes: (dir, gy, gz));   // [goz-oturma]
            for (int k = 0; k < seen.Count; k++) seat.Add(seen[k](dx), thickness[k]);
            dx = seat.Fit();
            nx = (int)Math.Ceiling((length + 5.5 * d) / dx);
            ny = (int)Math.Ceiling(3.2 * d / dx);
            int nz = ny, n = nx * ny * nz;
            double u = 0.06;
            var origin = new Vec3(seat.Corner(0, lo.X - 1.5 * d), seat.Corner(1, (lo.Y + hi.Y) / 2 - ny * dx / 2), seat.Corner(2, (lo.Z + hi.Z) / 2 - nz * dx / 2));
            var solids = seen.Select(x => x(dx)).ToList();
            var bounds = solids.Select(so => so.Bounds).ToArray();
            var solid = new bool[n];
            var dist = new float[n];
            Parallel.For(0, nz, z =>
            {
                for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    const double middle = 0.5 + Lbm3D.Aside;   // [yuzey-hucre]
                    var l = origin + new Vec3((x + middle) * dx, (y + middle) * dx, (z + middle) * dx);
                    var w = dir * l.X + gy * l.Y + gz * l.Z;
                    double best = double.MaxValue;
                    bool inside = false;
                    for (int k = 0; k < solids.Count; k++)
                    {
                        // Far from a part's box only "outside" matters: the box distance stands in for the surface distance.
                        var b = bounds[k];
                        double ox = Math.Max(0, Math.Max(b.Min.X - w.X, w.X - b.Max.X));
                        double oy = Math.Max(0, Math.Max(b.Min.Y - w.Y, w.Y - b.Max.Y));
                        double oz = Math.Max(0, Math.Max(b.Min.Z - w.Z, w.Z - b.Max.Z));
                        double boxDist = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                        double dk = boxDist > 2 * dx ? boxDist : solids[k].Distance(w);
                        if (dk < best) best = dk;
                        if (dk < 0 || (thickness[k] < 2 * dx && dk < 0.5 * dx)) inside = true;
                    }

                    int i = (z * ny + y) * nx + x;
                    solid[i] = inside;
                    dist[i] = (float)(best / dx);
                }
            });

            // Frontal area (cells): per column across the wind, the share of the cell the silhouette covers.
            double frontal = 0;
            for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
            {
                double min = double.MaxValue;
                bool any = false;
                for (int x = 0; x < nx; x++)
                {
                    int i = (z * ny + y) * nx + x;
                    min = Math.Min(min, dist[i]);
                    any |= solid[i];
                }

                frontal += any && min >= 0 ? 1 : Math.Max(0, Math.Min(1, 0.5 - min));
            }

            frontal = Math.Max(frontal, 1);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                double reLat = attempt == 0 ? re : Math.Min(re, 1500);
                if (attempt == 1 && reLat >= re) break;
                double tau = 3 * u * (d / dx) / reLat + 0.5;
                var lbm = new Lbm3D(nx, ny, nz, tau, u)
                {
                    Smagorinsky = re > 1500 ? s.AeroSmagorinsky ?? Lbm3D.Eddies : 0,
                    FarField = LbmFarField.Open,
                    // Absorbing layer 0.2 d deep: at high Re the air barely damps pressure waves and eddies by itself.
                    Sponge = Math.Max(4, (int)Math.Round(0.2 * d / dx))
                };
                Array.Copy(solid, lbm.Solid, n);
                lbm.Stir(u);   // [iz-uyanis]
                // [per-gpu] on the GPU when there is one; the fields stay with the CPU's copy when this attempt ends
                using var onGpu = lbm.OnGpu(s.Device, out string gpuProblem);
                string device = lbm.Device;
                lbm.SetWallFractions((x, y, z, q) =>
                {
                    double d0 = dist[(z * ny + y) * nx + x];
                    double d1 = dist[((z + Lbm3D.Cz[q]) * ny + y + Lbm3D.Cy[q]) * nx + x + Lbm3D.Cx[q]];
                    // The signed distance is linear along a link across a flat face: Δ where it crosses zero.
                    return d0 > 0 && d1 < 0 ? d0 / (d0 - d1) : double.NaN;
                });

                int maxSteps = Math.Min(6000, Math.Max(600, (int)(Math.Max(2, s.AeroPasses / 5) * nx / u / 4)));
                int window = Math.Max(60, maxSteps / 10);
                var means = new List<Vec3>();
                Vec3 acc = Vec3.Zero;
                int count = 0;
                bool unstable = false, converged = false;
                for (int step = 0; step < maxSteps; step++)
                {
                    if (cancel.IsCancellationRequested) return null;
                    lbm.Step();
                    acc += new Vec3(lbm.BodyFx, lbm.BodyFy, lbm.BodyFz);
                    if (++count == window)
                    {
                        var m = acc / count;
                        acc = Vec3.Zero;
                        count = 0;
                        if (double.IsNaN(m.X) || double.IsInfinity(m.X) || m.Length > 10 * frontal)
                        {
                            unstable = true;
                            break;
                        }

                        means.Add(m);
                        int c = means.Count;
                        if (c >= 4 && step >= maxSteps / 3)
                        {
                            double tol = 0.01 * Math.Max(Math.Abs(means[c - 1].X), 1e-12);
                            if ((means[c - 1] - means[c - 2]).Length < tol && (means[c - 2] - means[c - 3]).Length < tol)
                            {
                                converged = true;
                                break;
                            }
                        }
                    }

                    if ((step & 63) == 0) progress?.Invoke((double)step / maxSteps);
                }

                if (unstable || means.Count == 0) continue;
                int take = Math.Max(2, means.Count / 3);
                take = Math.Min(take, means.Count);
                var f = Vec3.Zero;
                for (int k = means.Count - take; k < means.Count; k++) f += means[k];
                f /= take;
                return new AssemblyFlow
                {
                    Lbm = lbm,
                    Device = device,
                    GpuProblem = gpuProblem,
                    Origin = origin,
                    Force = f,
                    Dx = dx,
                    U = u,
                    Tau = tau,
                    ReLattice = reLat,
                    Area = frontal,
                    Cd = f.X / (0.5 * u * u * frontal),
                    Cl = f.Z / (0.5 * u * u * frontal),
                    Converged = converged,
                    CappedRe = attempt == 1
                };
            }

            return null;
        }

        /// <summary>
        /// Streamlines through the solved 3D velocity field (RK2, trilinear interpolation), seeded on a
        /// grid across the oncoming flow around the assembly. Stored in world coordinates with the
        /// local speed (m/s): x, y, z, speed, x, y, z, speed, …
        /// </summary>
        private static void Streamlines(Lbm3D lbm, CfdResult r, double cy, double cz, double d, double u, double speed)
        {
            int nx = lbm.Nx, ny = lbm.Ny, nz = lbm.Nz;
            double dx = r.Dx;
            bool Inside(double x, double y, double z) => x >= 0 && y >= 0 && z >= 0 && x < nx - 1 && y < ny - 1 && z < nz - 1;
            Vec3 Vel(double x, double y, double z)
            {
                int i = (int)x, j = (int)y, k = (int)z;
                double fx = x - i, fy = y - j, fz = z - k;
                double vx = 0, vy = 0, vz = 0;
                for (int c = 0; c < 8; c++)
                {
                    int ii = i + (c & 1), jj = j + ((c >> 1) & 1), kk = k + ((c >> 2) & 1);
                    double w = ((c & 1) != 0 ? fx : 1 - fx) * (((c >> 1) & 1) != 0 ? fy : 1 - fy) * (((c >> 2) & 1) != 0 ? fz : 1 - fz);
                    int n = lbm.Index(ii, jj, kk);
                    if (lbm.Solid[n]) continue;
                    vx += w * lbm.Ux[n];
                    vy += w * lbm.Uy[n];
                    vz += w * lbm.Uz[n];
                }

                return new Vec3(vx, vy, vz);
            }

            int seedsY = 9, seedsZ = 7;
            double spanY = 1.4 * d / dx, spanZ = 1.1 * d / dx;
            for (int a = 0; a < seedsY; a++)
            {
                for (int b = 0; b < seedsZ; b++)
                {
                    double y = cy / dx + (a / (seedsY - 1.0) - 0.5) * spanY, z = cz / dx + (b / (seedsZ - 1.0) - 0.5) * spanZ;
                    double x = 1.5;
                    if (!Inside(x, y, z)) continue;
                    var pts = new List<float>();
                    for (int step = 0; step < 6 * nx && Inside(x, y, z); step++)
                    {
                        var v1 = Vel(x, y, z);
                        double m1 = v1.Length;
                        if (m1 < 1e-5 * u) break;
                        if ((step & 1) == 0)
                        {
                            var w = r.Origin + r.AxisX * (x * dx) + r.AxisY * (y * dx) + r.AxisZ * (z * dx);
                            pts.Add((float)w.X);
                            pts.Add((float)w.Y);
                            pts.Add((float)w.Z);
                            pts.Add((float)(m1 / u * speed));
                        }

                        double h = 0.6 / m1;   // ~0.6 cells per step
                        var mid = Vel(x + 0.5 * h * v1.X, y + 0.5 * h * v1.Y, z + 0.5 * h * v1.Z);
                        x += h * mid.X;
                        y += h * mid.Y;
                        z += h * mid.Z;
                        if (Inside(x, y, z) && lbm.Solid[lbm.Index((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(z))]) break;
                    }

                    if (pts.Count >= 16) r.Streamlines.Add(pts.ToArray());
                }
            }
        }

        /// <summary>World position of a part's body centre from the object pose (geometry offset in the object frame).</summary>
        private static Vec3 BodyCentre(PartGeometry p, Vec3 objectPosition, Quat q) => objectPosition + q.Rotate(p.BodyOffset);
    }
}
