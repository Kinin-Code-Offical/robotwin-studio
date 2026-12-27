using System;
using System.IO;
using System.Net.Sockets;

namespace RobotTwin.CoreSim.IPC
{
    /// <summary>
    /// [baglanti-kopar] A connection a listener has just taken. It is made ready before anyone else knows of it: a server closed at that moment disposed
    /// the connection under the thread that was about to serve it, and an exception on a thread of its own ends the whole program.
    /// </summary>
    internal static class Accepted
    {
        /// <summary>Whether it can be served; one that has gone again is closed.</summary>
        internal static bool Ready(TcpClient client, out NetworkStream stream, out string from)
        {
            try
            {
                client.NoDelay = true;
                from = client.Client.RemoteEndPoint?.ToString() ?? "?";
                stream = client.GetStream();
                return true;
            }
            catch (Exception ex) when (ex is SocketException || ex is IOException || ex is InvalidOperationException)
            {
                client.Dispose();
                (stream, from) = (null!, "?");
                return false;
            }
        }

        /// <summary>A moment before the next one is taken, after one that could not be: a computer out of sockets is not asked without end.</summary>
        internal static void Rest() => System.Threading.Thread.Sleep(10);
    }
}
