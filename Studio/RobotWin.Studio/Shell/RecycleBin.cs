using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace RobotWin.Studio.Shell
{
    /// <summary>What the user deletes in the app goes to the recycle bin; a command-line run deletes its own scratch files.</summary>
    internal static class RecycleBin
    {
        /// <summary>Sends a file or a folder to the recycle bin, where it can be restored from.</summary>
        public static void Send(string path)
        {
            bool folder = Directory.Exists(path);
            if (Unattended.Active)
            {
                if (folder) Directory.Delete(path, true);   // the user's recycle bin stays the user's
                else File.Delete(path);
            }
            else if (folder)
            {
                FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            else
            {
                FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
        }
    }
}
