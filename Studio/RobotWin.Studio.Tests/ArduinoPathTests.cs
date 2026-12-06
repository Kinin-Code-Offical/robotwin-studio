using System;
using System.IO;
using RobotWin.Studio.Firmware;
using Xunit;

namespace RobotWin.Studio.Tests;

/// <summary>
/// [uzun-yol] avr-gcc reaches its own headers as "bin\..\lib\gcc\avr\&lt;version&gt;\..\..\..\..\avr\…": a data folder deep
/// enough to push that past 258 characters is named as the cause of a failed build, with the most it may have.
/// </summary>
public class ArduinoPathTests
{
    private const string Header = @"avr\include\util\delay_basic.h";

    private static string Toolchain(string data)
    {
        string gcc = Path.Combine(data, "packages", "arduino", "tools", "avr-gcc", "7.3.0-atmel3.6.1-arduino7");
        Directory.CreateDirectory(Path.Combine(gcc, "lib", "gcc", "avr", "7.3.0"));
        string header = Path.Combine(gcc, Header);
        Directory.CreateDirectory(Path.GetDirectoryName(header)!);
        File.WriteAllText(header, "/* */");
        return gcc;
    }

    [Fact]
    public void ADataFolderTooDeepForTheCompilersOwnHeadersIsNamedWithTheMostItMayHave()
    {
        string root = Path.Combine(Path.GetTempPath(), "rw-longpath-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            string shallow = Path.Combine(root, "data");
            string gcc = Toolchain(shallow);
            Assert.Null(ToolchainDepth.TooDeep(shallow));

            // the reach to the header: the data folder, the header's own path under it, and gcc's "bin\..\…\..\..\..\.."
            int tail = Path.Combine(gcc, Header).Length - shallow.Length + @"\bin\..\lib\gcc\avr\7.3.0\..\..\..\..".Length;
            int max = ToolchainDepth.LongestPath - tail;
            string deep = Path.Combine(root, new string('p', max - root.Length - 1 - 4), "data");   // one character too many
            Assert.Equal(max + 1, deep.Length);
            Toolchain(deep);
            var found = ToolchainDepth.TooDeep(deep);
            Assert.NotNull(found);
            Assert.Equal(max + 1, found!.Value.Length);
            Assert.Equal(max, found.Value.Max);

            string fits = Path.Combine(root, new string('q', max - root.Length - 1 - 5), "data");   // exactly the most
            Assert.Equal(max, fits.Length);
            Toolchain(fits);
            Assert.Null(ToolchainDepth.TooDeep(fits));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
