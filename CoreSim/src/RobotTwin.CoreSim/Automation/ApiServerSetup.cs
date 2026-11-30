using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-safe] What a server sets on its host before it listens, the same for the headless tool and the app's
    /// <c>--api</c> (H7 of the 0.8.0 review): a token, made when none is given, so no other program on the computer (or
    /// web page) drives the simulation; a workspace folder for the files the API reads and writes; worlds' network
    /// servers kept on this computer unless remote use was asked for; a wall-clock limit on one <c>sim.step</c>.
    /// </summary>
    public static class ApiServerSetup
    {
        /// <summary>The wall-clock limit of one sim.step on a server (s).</summary>
        public const double StepWallSeconds = 300;

        /// <summary>Sets the host up for <paramref name="address"/>; null when it may listen, else why not.</summary>
        public static string? Secure(ApiHostOptions host, IPAddress address, string? workdir, bool allowRemote, bool noToken)
        {
            bool loopback = IPAddress.IsLoopback(address);
            if (!loopback && !allowRemote) return "Yerel olmayan adres için --allow-remote gerekli. / A non-loopback address needs --allow-remote.";
            if (noToken && !loopback) return "--no-token yalnız yerel adreste kullanılabilir. / --no-token works on a loopback address only.";
            if (host.Token == null && !noToken) host.Token = NewToken();
            host.Workspace = Path.GetFullPath(workdir ?? Environment.CurrentDirectory);
            host.AllowRemoteServers = allowRemote;
            if (host.MaxStepWallSeconds <= 0) host.MaxStepWallSeconds = StepWallSeconds;
            return null;
        }

        /// <summary>128 random bits as 32 hex digits.</summary>
        public static string NewToken()
        {
            var bytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }

        /// <summary>The line launchers wait for: port, address, backend, API version, and the token to send in hello.</summary>
        public static string ReadyLine(ApiServer server, ApiHostOptions host) =>
            $"ROBOTWIN_API_READY port={server.Port} host={server.Address} backend={host.Backend} api={ApiSession.ApiVersion}"
            + (host.Token != null ? " token=" + host.Token : string.Empty);
    }
}
