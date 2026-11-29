using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Updates
{
    /// <summary>
    /// [ea] RobotWin Studio is in early access: versions are numbered 0.x (from 0.8.0 on) and always shown with that label.
    /// The releases published before as 1.0–1.7 count as 0.0–0.7 when versions are compared (<see cref="SemVersion.FromTag"/>).
    /// </summary>
    public static class AppVersion
    {
        public const string Channel = "Erken erişim";

        /// <summary>"0.8.0 · Erken erişim" (the label in the interface's language).</summary>
        public static string Text => InstallEnvironment.CurrentVersion + " · " + Lang.T(Channel);
    }
}
