using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kayit-buradan] A recording begun in a running world: the render steps from the run's start to that moment unrecorded
    /// and records from there, the world where the live one was.
    /// </summary>
    public class RecordFromHereTests
    {
        private static WorldDocument Fall()
        {
            var w = new WorldDocument();
            w.Objects.Add(new WorldObject { Id = w.NextId("O"), Name = "Kutu", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.05, SizeY = 0.05, SizeZ = 0.05, MassKg = 0.2, Pose = new WorldPose { Z = 3 } });
            return w;
        }

        private static AnalysisSettings Settings(double startAt, double duration) =>
            new AnalysisSettings { Preset = AnalysisPreset.Custom, Duration = duration, StartAt = startAt, OutputRate = 100, Accuracy = AccuracyPreset.Fast, Firmware = false };

        [Fact]
        public void ARecordFromHereStartsWhereTheWholeRunIsAtThatMoment()
        {
            var whole = AnalysisRun.Run(Fall(), Settings(0, 0.5));
            var fromHere = AnalysisRun.Run(Fall(), Settings(0.3, 0.2));
            var id = Fall().Objects[0].Id;
            var zWhole = whole.Channels.Find("pose/" + id + "/pz")!;
            var zHere = fromHere.Channels.Find("pose/" + id + "/pz")!;

            Assert.Equal(0.3, fromHere.Channels.Time(0), 6);   // the record begins at the moment Record was pressed
            Assert.InRange(fromHere.Channels.Duration, 0.19, 0.21);
            int at = 0;   // the whole run's sample nearest the record's start (its times are sums of steps)
            for (int i = 1; i < whole.Channels.Count; i++)
                if (System.Math.Abs(whole.Channels.Time(i) - 0.3) < System.Math.Abs(whole.Channels.Time(at) - 0.3)) at = i;
            Assert.Equal(0.3, whole.Channels.Time(at), 6);
            Assert.Equal(zWhole[at], zHere[0], 9);   // the same world there, stepped the same way
            Assert.Equal(zWhole[whole.Channels.Count - 1], zHere[fromHere.Channels.Count - 1], 9);
            Assert.True(zHere[0] < 3 - 0.3);   // it had been falling for 0.3 s before the record
        }

        [Fact]
        public void TheStartTravelsWithTheSettings()
        {
            var s = Settings(1.25, 2);
            Assert.Equal(1.25, AnalysisSettings.FromJson(s.ToJson()).StartAt);
            Assert.Equal(0, AnalysisSettings.FromJson(Settings(0, 2).ToJson()).StartAt);
        }
    }
}
