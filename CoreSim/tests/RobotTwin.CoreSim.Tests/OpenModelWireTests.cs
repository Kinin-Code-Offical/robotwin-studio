using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [acik-kabuk] [gecit] [uzak-govde] [yumusak-ivme] [siper] Wires in an assembly: a part drawn as an open surface is that
    /// surface for a wire (not the hull bodies meet it as, which fills its hollow); a wire laid across a part passes it there; the
    /// near parts out of a wire's reach are not asked at every step, with the same result; a jolt of one step does not let a
    /// carried wire go; and a part behind a wall of the wire's own body does not keep it stepped.
    /// </summary>
    public class OpenModelWireTests
    {
        private readonly ITestOutputHelper _out;

        public OpenModelWireTests(ITestOutputHelper output) => _out = output;

        /// <summary>60 × 40 × 30 mm tray with 2.5 mm walls, opening up, bottom at z = 0 (metres); <paramref name="open"/>: one triangle left out, so not watertight.</summary>
        private static MeshModel Tray(bool open)
        {
            var m = PrimitiveBuilder.RoundedBox(60, 40, 30, 0, 1, false).Translate(new Vec3(0, 0, 15));
            int top = Enumerable.Range(0, m.Faces.Count).First(f => m.FaceNormal(f).Z > 0.9);
            MeshEdit.DeleteFaces(m, new[] { top });
            MeshCut.Solidify(m, 2.5);
            var mesh = m.ToMeshModel();
            if (!open) return mesh;
            var holed = mesh.Clone();
            holed.Indices.RemoveRange(0, 3);
            return holed;
        }

        private static RopeEnd On(SceneBody body, Vec3 world, Vec3 exit) =>
            new RopeEnd { Body = body, Local = body.Orientation.InverseRotate(world - body.Position), Exit = body.Orientation.InverseRotate(exit) };

        private (CableRope Rope, SceneBody Tray, PhysicsScene Scene, int Rested) InATray(bool open)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var tray = s.AddBody(SceneBody.FromMesh("tray", Tray(open), null, 0.05, "pla", default, 32, concave: true));
            tray.IsStatic = true;
            // both plugs on the tray's floor, 40 mm apart; 70 mm of wire: its arch falls over and leans on a wall
            var rope = new CableRope("w", On(tray, new Vec3(-0.02, 0, 0.004), Vec3.UnitZ), On(tray, new Vec3(0.02, 0, 0.004), Vec3.UnitZ), 0.07, 26)
            {
                InternalTo = new HashSet<SceneBody> { tray },
            };
            int rested = -1;
            for (int i = 0; i < 4000; i++)
            {
                rope.Step(s, 1e-3, true);
                s.Step(1e-3);
                if (rested < 0 && (rope.Asleep || rope.CarriedNow)) rested = i + 1;
            }

            return (rope, tray, s, rested);
        }

        [Fact]
        public void AWireInAnOpenModelsHollowLiesThereAsInTheClosedModels()
        {
            var open = InATray(true);
            var closed = InATray(false);
            Assert.True(open.Tray.HullOfOpenModel, "a model with a triangle left out is an open surface: bodies meet its hull");
            Assert.Null(open.Tray.Pieces);
            Assert.False(closed.Tray.HullOfOpenModel);
            double r = open.Rope.Radius;
            (double Low, double High, double Wide) Box(CableRope rope) => (rope.Points.Min(p => p.Z), rope.Points.Max(p => p.Z), rope.Points.Max(p => Math.Abs(p.Y)));
            var o = Box(open.Rope);
            var c = Box(closed.Rope);
            _out.WriteLine($"open model: z {o.Low * 1000:F2} … {o.High * 1000:F2} mm, |y| ≤ {o.Wide * 1000:F2} mm, at rest from step {open.Rested}; closed: z {c.Low * 1000:F2} … {c.High * 1000:F2} mm, |y| ≤ {c.Wide * 1000:F2} mm, from step {closed.Rested}");
            // inside the hollow: on the floor (2.5 mm), within the walls (17.5 mm inside), under the rim (30 mm): its hull's top is the rim
            Assert.InRange(o.Low, 0.0025 + r - 0.0003, 0.0045);
            Assert.True(o.High < 0.03, $"it stays in the hollow, under the rim ({o.High * 1000:F2} mm)");
            Assert.True(o.Wide < 0.0175 - r + 0.0003, $"it stays within the walls ({o.Wide * 1000:F2} mm)");
            Assert.Empty(open.Rope.Crossings(open.Scene));
            Assert.True(open.Rested > 0, "it comes to rest");
            // and as in the same tray drawn watertight (cut into its floor and walls)
            Assert.InRange(o.Low - c.Low, -0.0005, 0.0005);
            Assert.True(c.High < 0.03 && closed.Rested > 0);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AWireLiesOnAnOpenSheetWhicheverWayItFaces(bool faceUp)
        {
            // one face of a plate: a sheet 80 × 80 mm at z = 20 mm, its normal up or down
            var m = PrimitiveBuilder.RoundedBox(80, 80, 2, 0, 1, false).Translate(new Vec3(0, 0, faceUp ? 19 : 21));
            var others = Enumerable.Range(0, m.Faces.Count).Where(f => faceUp ? !(m.FaceNormal(f).Z > 0.9) : !(m.FaceNormal(f).Z < -0.9)).ToArray();
            MeshEdit.DeleteFaces(m, others);
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var sheet = s.AddBody(SceneBody.FromMesh("sheet", m.ToMeshModel(), null, 0.01, "pla"));
            sheet.IsStatic = true;
            Assert.True(sheet.HullOfOpenModel);
            // hung from two points 30 mm over it, 60 mm apart, 140 mm long: it would sag 50 mm
            var rope = new CableRope("w", new RopeEnd { Local = new Vec3(-0.03, 0, 0.05), Exit = -Vec3.UnitZ }, new RopeEnd { Local = new Vec3(0.03, 0, 0.05), Exit = -Vec3.UnitZ }, 0.14, 26);
            for (int i = 0; i < 3000; i++)
            {
                rope.Step(s, 1e-3, true);
                s.Step(1e-3);
            }

            double low = rope.Points.Min(p => p.Z);
            _out.WriteLine($"sheet facing {(faceUp ? "up" : "down")}: the wire's lowest bit at {low * 1000:F2} mm (the sheet at 20, its radius {rope.Radius * 1000:F2})");
            Assert.InRange(low, 0.02 + rope.Radius - 0.0004, 0.02 + rope.Radius + 0.002);
        }

        [Fact]
        public void AWireLaidAcrossAWallPassesItThereAndRests()
        {
            (CableRope Rope, PhysicsScene Scene, int Rested) Run(bool passages)
            {
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                // a wall with no way round it for a wire this short
                var wall = s.AddBody(SceneBody.Box("wall", new Vec3(0.2, 0.002, 0.2), 1, new Vec3(0, 0, 0.05)));
                wall.IsStatic = true;
                var rope = new CableRope("w", new RopeEnd { Local = new Vec3(0, -0.02, 0.05), Exit = Vec3.UnitY }, new RopeEnd { Local = new Vec3(0, 0.02, 0.05), Exit = -Vec3.UnitY }, 0.06, 26);
                if (passages) rope.OpenPassages(s);
                int rested = -1;
                for (int i = 0; i < 3000; i++)
                {
                    rope.Step(s, 1e-3, true);
                    s.Step(1e-3);
                    if (rested < 0 && rope.Asleep) rested = i + 1;
                }

                return (rope, s, rested);
            }

            var through = Run(true);
            var pushed = Run(false);
            _out.WriteLine($"with its passage: {through.Rope.Passages} bits pass the wall, asleep from step {through.Rested}; without: asleep from step {pushed.Rested}, {pushed.Rope.MaxPenetration * 1000:F2} mm in the wall");
            Assert.InRange(through.Rope.Passages, 2, 4);
            Assert.True(through.Rested > 0, "it hangs through the wall and comes to rest");
            // the bits that do not pass stay on their own side of the wall, a radius clear of it
            var points = through.Rope.Points;
            for (int i = 0; i < points.Count; i++)
            {
                if (Math.Abs(points[i].Y) < 0.001 + through.Rope.Radius) Assert.True(through.Rope.PassesAt(i), $"bit {i} at y = {points[i].Y * 1000:F2} mm is in the wall without a passage");
            }
        }

        /// <summary>
        /// [uzak-govde] A wire sliding over a tube that moves under it, among blocks that are near by their spheres and out of its
        /// reach: left out for the bits they cannot meet, it lies bit for bit where it lies when each is asked at every pass.
        /// </summary>
        [Fact]
        public void AWireAmongPartsOutOfItsReachLiesAlikeLeavingThemOut()
        {
            (Vec3[] Points, int LeftOut, int All) Run(bool keep)
            {
                CableRope.KeepFar = keep;
                try
                {
                    var s = new PhysicsScene();
                    var tube = SceneBody.FromMesh("tube", PrimitiveBuilder.Tube(20, 15, 50, 32).Translate(new Vec3(0, 0, 25)).ToMeshModel(), null, 0.05, "pla", default, 32, concave: true);
                    s.AddBody(tube);
                    tube.Velocity = new Vec3(0.03, 0.01, 0);
                    for (int k = 0; k < 6; k++)
                    {
                        var block = s.AddBody(SceneBody.Box("block" + k, new Vec3(0.02, 0.02, 0.02), 0.01, new Vec3(-0.05 + 0.02 * k, k % 2 == 0 ? 0.045 : -0.04, 0.09)));
                        block.IsStatic = true;
                    }

                    var rope = new CableRope("w", new RopeEnd { Local = new Vec3(-0.06, 0, 0.07), Exit = -Vec3.UnitZ }, new RopeEnd { Local = new Vec3(0.06, 0.01, 0.07), Exit = -Vec3.UnitZ }, 0.2, 24);
                    int left = 0, all = 0;
                    for (int i = 0; i < 1500; i++)
                    {
                        rope.Step(s, 1e-3, true);
                        s.Step(1e-3);
                        left += rope.FarBits.Far;
                        all += rope.FarBits.All;
                    }

                    return (rope.Points.ToArray(), left, all);
                }
                finally
                {
                    CableRope.KeepFar = true;
                }
            }

            var kept = Run(true);
            var asked = Run(false);
            _out.WriteLine($"left out {kept.LeftOut} of {kept.All} meetings of a bit and a near part ({100.0 * kept.LeftOut / Math.Max(1, kept.All):F0} %); lowest bit {kept.Points.Min(p => p.Z) * 1000:F1} mm");
            Assert.Equal(asked.Points, kept.Points);   // bit for bit
            Assert.Equal(0, asked.LeftOut);
            Assert.True(kept.LeftOut > kept.All / 2, $"most meetings are left out ({kept.LeftOut} of {kept.All})");
            Assert.True(kept.Points.Min(p => p.Z) < 0.06, "it lies on the tube");
        }

        /// <summary>
        /// [uzak-govde] On a cart sped up at 12 m/s² to 10 m/s and then braked as hard, with blocks riding beside the wire: the
        /// bits are where the wire's last step left them and the bodies a step on (a centimetre at that speed), so a bit is seen
        /// from the cart, and asked about a block, as both stood then. Seen against where the bodies stand now, a block ahead of
        /// the wire looked a centimetre farther than it was, was called out of reach, and the wire thrown forward by the braking
        /// went through it.
        /// </summary>
        [Fact]
        public void AWireOnACartAtSpeedLiesAlikeLeavingPartsOut()
        {
            (Vec3[] Points, double Speed, int LeftOut, int All, int Across) Run(bool keep)
            {
                CableRope.KeepFar = keep;
                try
                {
                    var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                    var cart = s.AddBody(SceneBody.Box("cart", new Vec3(0.4, 0.2, 0.06), 0.5, new Vec3(0, 0, 0.03)));
                    var riders = new List<SceneBody> { cart };
                    // blocks the wire is thrown against, 6 mm behind and 6 mm ahead of its line, and others farther off
                    foreach (var at in new[] { new Vec3(0.134, 0, 0.07), new Vec3(0.166, 0, 0.07), new Vec3(0.1, 0.05, 0.07), new Vec3(0.1, -0.05, 0.07), new Vec3(0.2, 0.04, 0.075) })
                        riders.Add(s.AddBody(SceneBody.Box("block" + riders.Count, new Vec3(0.02, 0.02, 0.02), 0.01, at)));
                    var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.15, -0.06, 0.03) }, new RopeEnd { Body = cart, Local = new Vec3(0.15, 0.06, 0.03) }, 0.16, 26)
                    {
                        InternalTo = new HashSet<SceneBody> { cart },
                    };
                    int left = 0, all = 0;
                    double fastest = 0;
                    for (int i = 0; i < 1250; i++)
                    {
                        // every rider held against its weight and sped up, then braked, alike: nothing but the wire moves on the cart
                        foreach (var b in riders) b.AddForce((new Vec3(i < 850 ? 12 : -12, 0, 0) - s.Gravity) * b.Mass);
                        fastest = Math.Max(fastest, cart.Velocity.X);
                        s.Step(1e-3);
                        rope.Step(s, 1e-3, true);
                        left += rope.FarBits.Far;
                        all += rope.FarBits.All;
                    }

                    return (rope.Points.Select(p => p - cart.Position).ToArray(), fastest, left, all, rope.Crossings(s).Count);
                }
                finally
                {
                    CableRope.KeepFar = true;
                }
            }

            var kept = Run(true);
            var asked = Run(false);
            _out.WriteLine($"cart up to {kept.Speed:F1} m/s; left out {kept.LeftOut} of {kept.All} meetings ({100.0 * kept.LeftOut / Math.Max(1, kept.All):F0} %); the wire reaches {kept.Points.Min(p => p.X) * 1000:F1} … {kept.Points.Max(p => p.X) * 1000:F1} mm along the cart");
            Assert.True(kept.Speed > 9, $"the cart is at speed ({kept.Speed:F1} m/s)");
            Assert.Equal(asked.Points, kept.Points);   // bit for bit
            Assert.True(kept.LeftOut > 0, "parts are left out");
            // thrown back onto the block behind it and then forward onto the one ahead, it has gone through neither
            Assert.Equal(0, kept.Across);
        }

        /// <summary>
        /// [siki-kanit] A wire on a cart between two open panels 5.5 mm to either side of its line: no bit between them is out of
        /// the panels' reach, so by its ends alone every such piece was asked of both at every pass. Drawn nearly straight and
        /// lying still, its pieces are left out by how far their ends and middles stood from the panels; 40 mm longer and thrown
        /// from one panel to the other by the shaken cart, it lies bit for bit where it lies when each is asked.
        /// </summary>
        [Fact]
        public void AWireBesideOpenPanelsLiesAlikeLeavingItsPiecesOut()
        {
            (Vec3[] Points, int LeftOut, int All, int StillLeftOut, int StillAll, double Swing, int Across) Run(bool keep, double length, double shake)
            {
                CableRope.KeepFar = keep;
                try
                {
                    var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
                    var cart = s.AddBody(SceneBody.Box("cart", new Vec3(0.4, 0.2, 0.06), 0.5, new Vec3(0, 0, 0.03)));
                    var riders = new List<SceneBody> { cart };
                    foreach (double side in new[] { -1.0, 1.0 })
                    {
                        // one face of a plate 100 × 40 mm standing on the cart, turned to the wire
                        var m = PrimitiveBuilder.RoundedBox(2, 100, 40, 0, 1, false).Translate(new Vec3(150 + side * 6.5, 0, 80));
                        var others = Enumerable.Range(0, m.Faces.Count).Where(f => !(m.FaceNormal(f).X * -side > 0.9)).ToArray();
                        MeshEdit.DeleteFaces(m, others);
                        var panel = s.AddBody(SceneBody.FromMesh("panel" + riders.Count, m.ToMeshModel(), null, 0.01, "pla"));
                        Assert.True(panel.HullOfOpenModel);
                        riders.Add(panel);
                    }

                    var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.15, -0.06, 0.03) }, new RopeEnd { Body = cart, Local = new Vec3(0.15, 0.06, 0.03) }, length, 26)
                    {
                        InternalTo = new HashSet<SceneBody> { cart },
                    };
                    int left = 0, all = 0, stillLeft = 0, stillAll = 0;
                    double lo = double.MaxValue, hi = double.MinValue;
                    for (int i = 0; i < 1500; i++)
                    {
                        // every rider held against its weight and, from 0.3 s, shaken alike at 5 Hz: nothing but the wire moves on the cart
                        double a = i < 300 ? 0 : shake * Math.Sin(2 * Math.PI * 5 * (i - 300) * 1e-3);
                        foreach (var b in riders) b.AddForce((new Vec3(a, 0, 0) - s.Gravity) * b.Mass);
                        s.Step(1e-3);
                        rope.Step(s, 1e-3, true);
                        if (i >= 200 && i < 300)
                        {
                            stillLeft += rope.FarPieces.Far;
                            stillAll += rope.FarPieces.All;
                        }

                        if (i < 300) continue;
                        left += rope.FarPieces.Far;
                        all += rope.FarPieces.All;
                        double mid = rope.Points[rope.Points.Count / 2].X - cart.Position.X;
                        lo = Math.Min(lo, mid);
                        hi = Math.Max(hi, mid);
                    }

                    return (rope.Points.Select(p => p - cart.Position).ToArray(), left, all, stillLeft, stillAll, hi - lo, rope.Crossings(s).Count);
                }
                finally
                {
                    CableRope.KeepFar = true;
                }
            }

            var straight = Run(true, 0.1202, 0);
            var kept = Run(true, 0.16, 1.5);
            var asked = Run(false, 0.16, 1.5);
            _out.WriteLine($"nearly straight and still: left out {straight.StillLeftOut} of {straight.StillAll} meetings of a piece and a near part ({100.0 * straight.StillLeftOut / Math.Max(1, straight.StillAll):F0} %); " +
                $"thrown about: {kept.LeftOut} of {kept.All} ({100.0 * kept.LeftOut / Math.Max(1, kept.All):F0} %), its middle goes {kept.Swing * 1000:F1} mm on the cart");
            Assert.Equal(asked.Points, kept.Points);   // bit for bit
            Assert.Equal(0, asked.LeftOut);
            Assert.True(kept.Swing > 0.001, $"the wire moves on the cart ({kept.Swing * 1000:F2} mm)");
            Assert.Equal(0, kept.Across);
            // (three parts near it. The cart it lies on is asked at every pass, and so is the panel its slack bows it towards, where
            // it bows: 44 % are left out. By its ends alone 10 % were, the pieces past the panels' edges)
            Assert.True(straight.StillLeftOut * 10 > straight.StillAll * 3, $"lying still, the panels' pieces are left out ({straight.StillLeftOut} of {straight.StillAll})");
        }

        private static (PhysicsScene Scene, SceneBody Cart, CableRope Rope) OnACart()
        {
            var scene = new PhysicsScene { AirDensity = 0 };
            var cart = scene.AddBody(SceneBody.Box("cart", new Vec3(0.4, 0.2, 0.06), 0.5, new Vec3(0, 0, 0.03)));
            var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.15, -0.06, 0.03) }, new RopeEnd { Body = cart, Local = new Vec3(0.15, 0.06, 0.03) }, 0.125, 26)
            {
                InternalTo = new HashSet<SceneBody> { cart },
            };
            return (scene, cart, rope);
        }

        [Fact]
        public void AJoltOfOneStepDoesNotLetACarriedWireGo()
        {
            var (scene, cart, rope) = OnACart();
            for (int i = 0; i < 600; i++)
            {
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
            }

            Assert.True(rope.CarriedNow, "at rest on its cart a loose wire is carried");
            // 0.4 g for one millisecond and back: 4 mm/s it never has time to follow
            int let = 0;
            for (int i = 0; i < 100; i++)
            {
                if (i == 10) cart.Velocity += new Vec3(0.004, 0, 0);
                if (i == 11) cart.Velocity -= new Vec3(0.004, 0, 0);
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
                if (!rope.CarriedNow) let++;
            }

            // a push that lasts does: 0.4 g for 0.2 s
            int swung = 0;
            for (int i = 0; i < 200; i++)
            {
                cart.AddForce(new Vec3(4.5, 0, 0));
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
                if (!rope.CarriedNow) swung++;
            }

            _out.WriteLine($"a jolt of one step: stepped in {let} of 100 steps; a push of 0.4 g for 0.2 s: stepped in {swung} of 200");
            Assert.Equal(0, let);
            Assert.True(swung > 100, $"a lasting push lets it swing within the smoothing's 20 ms ({swung} of 200 steps)");
        }

        /// <summary>
        /// [kaldirac] A carried wire is let go when the change of the gravity it feels would swing its deepest bit by more than
        /// 3 mm: a loop hanging 75 mm deep at a twentieth of g, a wire hanging 10 mm deep not at a fifth of g.
        /// </summary>
        [Theory]
        [InlineData(0.20, 0.05, true)]    // 200 mm of wire between plugs 120 mm apart: deep; a gentle push
        [InlineData(0.20, 0.02, false)]   // the same loop, a push it would answer by a millimetre
        [InlineData(0.122, 0.20, false)]  // nearly taut: a hard push, 2 mm of swing
        public void ACarriedWireIsLetGoByHowFarItWouldSwing(double length, double gs, bool letGo)
        {
            var scene = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var cart = scene.AddBody(SceneBody.Box("cart", new Vec3(0.4, 0.2, 0.06), 0.5, new Vec3(0, 0, 0.5)));
            // hung under the cart from two plugs 120 mm apart
            var rope = new CableRope("w", new RopeEnd { Body = cart, Local = new Vec3(0.15, -0.06, -0.03), Exit = -Vec3.UnitZ }, new RopeEnd { Body = cart, Local = new Vec3(0.15, 0.06, -0.03), Exit = -Vec3.UnitZ }, length, 26)
            {
                InternalTo = new HashSet<SceneBody> { cart },
            };
            void Step(double ax)
            {
                // the cart held against its weight, and pushed
                cart.AddForce((new Vec3(ax, 0, 0) - scene.Gravity) * cart.Mass);
                scene.Step(1e-3);
                rope.Step(scene, 1e-3, true);
            }

            rope.Relax(scene, 1500);
            for (int i = 0; i < 8000 && !rope.CarriedNow; i++) Step(0);
            Assert.True(rope.CarriedNow, "hanging still under its cart it is carried");
            double depth = rope.Points.Max(p => cart.Position.Z - 0.03 - p.Z);
            int stepped = 0;
            for (int i = 0; i < 300; i++)
            {
                Step(gs * 9.81);
                if (!rope.CarriedNow) stepped++;
            }

            _out.WriteLine($"{length * 1000:F0} mm of wire hanging {depth * 1000:F0} mm deep, pushed at {gs:F2} g (it would swing {depth * gs * 1000:F1} mm): stepped in {stepped} of 300 steps");
            if (letGo) Assert.True(stepped > 200, $"let go to swing ({stepped} of 300 steps)");
            else Assert.Equal(0, stepped);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void APartBehindAWallOfTheWiresOwnBodyDoesNotKeepItStepped(bool walls)
        {
            var (scene, cart, rope) = OnACart();
            cart.IsStatic = true;   // (the posts and walls stand through its top: nothing here is to be pushed about)
            double r = rope.Radius;
            // two posts that are not the cart's, their faces 4.5 mm from the wire's line on either side: within the 5 mm a loose wire may swing
            // (posts and walls reach from 10 mm under the cart's top, where the plugs are, to 60 mm over it)
            foreach (int side in new[] { -1, 1 })
            {
                var post = scene.AddBody(SceneBody.Box("post" + side, new Vec3(0.01, 0.16, 0.08), 1, new Vec3(0.15 + side * (0.0045 + 0.005), 0, 0.09)));
                post.IsStatic = true;
                if (!walls) continue;
                // and, between the wire and each post, a wall of the cart's own: 1 mm thick, its face 1.5 mm from the wire's line
                var wall = scene.AddBody(SceneBody.Box("wall" + side, new Vec3(0.001, 0.16, 0.08), 0.01, new Vec3(0.15 + side * (0.0015 + 0.0005), 0, 0.09)));
                wall.IsStatic = true;
                rope.InternalTo!.Add(wall);
            }

            for (int i = 0; i < 1500; i++)
            {
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
            }

            bool free = rope.OnlyItsBodyInReach(scene);
            double aside = rope.Points.Max(p => Math.Abs(p.X - 0.15));
            _out.WriteLine($"{(walls ? "walls of its own body between it and the posts" : "posts with nothing between")}: nothing else in its reach: {free} (wire radius {r * 1000:F2} mm, at most {aside * 1000:F2} mm off its line)");
            Assert.True(aside < 0.0045 - r, "it has not come to lean on a post");
            Assert.Equal(walls, free);
        }

        /// <summary>
        /// [tel-neden] A wire that is stepped says why. Not known to lie in one body, it says that; asleep on a cart that stands,
        /// it is not stepped and says nothing. (Beside a part that is not its body's it names the part:
        /// HeldJointTests.AWireBesideAHeldDoorIsCarriedWithItsCart.)
        /// </summary>
        [Fact]
        public void AWireSaysWhyItIsStepped()
        {
            var (scene, cart, rope) = OnACart();
            cart.IsStatic = true;
            var loose = new CableRope("t", new RopeEnd { Body = cart, Local = new Vec3(0.05, -0.06, 0.03) }, new RopeEnd { Body = cart, Local = new Vec3(0.05, 0.06, 0.03) }, 0.125, 26);
            for (int i = 0; i < 50; i++)
            {
                loose.Step(scene, 1e-3, true);
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
            }

            Assert.Equal("two-bodies", loose.SteppedBecause);
            Assert.Null(loose.SteppedBy);
            Assert.Equal("moving", rope.SteppedBecause);   // laid a moment ago: it has not lain still yet
            for (int i = 0; i < 1500; i++)
            {
                rope.Step(scene, 1e-3, true);
                scene.Step(1e-3);
            }

            Assert.True(rope.Asleep || rope.CarriedNow);
            Assert.Equal(string.Empty, rope.SteppedBecause);
            Assert.True(double.IsNaN(rope.SteppedGap.Gap));
        }
    }
}
