using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d12-9] What is running is known and told: the product's one version, the commit, the system, the runtime.</summary>
    public class BuildInfoTests
    {
        private static string Repo()
        {
            var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        [Fact]
        public void TheVersionIsTheProductsOne()
        {
            string props = File.ReadAllText(Path.Combine(Repo(), "Directory.Build.props"));
            string version = Regex.Match(props, "<RobotWinVersion>([^<]+)</RobotWinVersion>").Groups[1].Value;
            Assert.False(string.IsNullOrEmpty(version));
            Assert.Equal(version, BuildInfo.Version);
            Assert.Matches("^[0-9a-f]{0,40}$", BuildInfo.Commit);
            Assert.False(string.IsNullOrWhiteSpace(BuildInfo.Platform));
            Assert.StartsWith(".NET", BuildInfo.Runtime);
            Assert.StartsWith("RobotWin Studio " + version, BuildInfo.Line);
        }

        [Fact]
        public void HelloSaysWhatIsRunning()
        {
            using var s = new ApiSession();
            var hello = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"hello\"}")!)!["result"]!;
            Assert.Equal(BuildInfo.Version, (string)hello["version"]!);
            Assert.Equal(BuildInfo.Commit, (string)hello["commit"]!);
            Assert.Equal(BuildInfo.Platform, (string)hello["platform"]!);
            Assert.Equal(BuildInfo.Runtime, (string)hello["runtime"]!);
        }
    }
}
