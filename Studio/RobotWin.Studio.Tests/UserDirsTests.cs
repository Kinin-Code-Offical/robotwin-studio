using System;
using System.IO;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[klasor-dili] The folders the app makes: named in the interface's language, one made under another name used on.</summary>
    public class UserDirsTests
    {
        [Fact]
        public void AFolderIsNamedInTheInterfacesLanguageAndAnOldOneIsUsedOn()
        {
            string parent = Directory.CreateTempSubdirectory("robotwin-dirs-").FullName;
            try
            {
                string Place() => Path.GetFileName(UserDirs.Named(parent, "Yedekler", "Backups"));
                Assert.Equal(Lang.T("Yedekler"), Place());
                foreach (string other in new[] { "Yedekler", "Backups" })
                {
                    string made = Path.Combine(parent, other);
                    Directory.CreateDirectory(made);
                    Assert.Equal(other, Place());   // whichever is there, with neither moved nor a second one made
                    Directory.Delete(made);
                }

                Directory.CreateDirectory(Path.Combine(parent, "Yedekler"));
                Directory.CreateDirectory(Path.Combine(parent, "Backups"));
                Assert.Equal(Lang.T("Yedekler"), Place());
            }
            finally
            {
                Directory.Delete(parent, true);
            }
        }
    }
}
