using System;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Ros;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ros] The running world on ROS 2 through rosbridge (CoreSim/Ros): /clock and /joint_states out, /joint_command in.
    /// The connection is the user's (Ortam → ROS 2); the link follows the runs, built when the physics is.
    /// </summary>
    public sealed partial class WorldSession
    {
        private RosBridgeClient? _ros;
        private RosWorldLink? _rosLink;

        /// <summary>The rosbridge connection, when there is one (open or dropped).</summary>
        public RosBridgeClient? Ros => _ros;

        /// <summary>What the running world's link to ROS carries (null: no run, or no connection).</summary>
        public RosLinkReading? RosReading => _rosLink?.Read();

        /// <summary>[ikiz-golge] A core event (the real twin's twin_diverged, twin_back) in the run's events.</summary>
        public void AddRunnerEvent(RobotTwin.CoreSim.Automation.RunnerEvent e) =>
            AddLog(new SimLogEntry(e.Time, e.Source, TextOf(e), e.Kind == RobotTwin.CoreSim.Automation.RunnerEventKind.Warning
                ? RobotTwin.CoreSim.Analog.AnalogEventKind.Warning : RobotTwin.CoreSim.Analog.AnalogEventKind.StateChange));

        /// <summary>Connects to rosbridge at <paramref name="address"/> (ws://host:9090); null on success, else why not.</summary>
        public async Task<string?> ConnectRos(Uri address)
        {
            DisconnectRos();
            var client = new RosBridgeClient(address);
            try
            {
                await client.ConnectAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is System.Net.WebSockets.WebSocketException || ex is OperationCanceledException || ex is System.Net.Http.HttpRequestException || ex is ArgumentException || ex is InvalidOperationException)
            {
                client.Dispose();
                return ex is OperationCanceledException ? "rosbridge 5 saniyede yanıt vermedi." : Shell.Lang.Of(ex);
            }

            using (SimThread.Hold())
            {
                _ros = client;
                AttachRos();
            }

            return null;
        }

        public void DisconnectRos()
        {
            using (SimThread.Hold())
            {
                _rosLink = null;
                _ros?.Dispose();
                _ros = null;
            }
        }

        /// <summary>A run started (or a connection came while one runs): the link to its physics.</summary>
        private void AttachRos()
        {
            _rosLink = _ros != null && _ros.Connected && Physics != null && World != null ? new RosWorldLink(_ros, World, Physics) : null;
            _rosLink?.AttachSensors(_run?.Sensing?.Sensors);   // [ros-sense] the world's LiDARs, IMUs, cameras …
            _rosLink?.AttachRunner(_run);   // [robot-algilayici] the cameras and contact sensors a robot's description brought
        }
    }
}
