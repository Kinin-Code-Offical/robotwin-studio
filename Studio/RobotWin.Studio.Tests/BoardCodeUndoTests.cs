using RobotTwin.CoreSim.Formats;
using RobotWin.Studio.Pages;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[ui-geri-al] Uploading another folder's code to a board can be undone: the board's code comes back with its build.</summary>
    public class BoardCodeUndoTests
    {
        private static CodeTarget Board(FirmwareSource fw) =>
            new CodeTarget("p:U1", "Uno", "proje", "arduino:avr:uno", () => fw, () => fw, _ => { }, null);

        [Fact]
        public void ABoardsCodeKeptBeforeAnUploadComesBackWithItsBuild()
        {
            var own = new FirmwareSource { FileName = "led.ino", Source = "void setup() {}\nvoid loop() {}", Hex = ":00000001FF", BuiltFromHash = "built", Toolchain = "arduino-cli" };
            own.Files.Add(new FirmwareFile { Path = "pins.h", Content = "#define LED 13" });
            var board = new BoardCode(Board(own));
            var other = new BoardCode(Board(new FirmwareSource { FileName = "motor.ino", Source = "void setup() { pinMode(9, OUTPUT); }\nvoid loop() {}" }));

            var kept = board.Keep();
            Assert.NotNull(kept);
            board.ReplaceWith(other);
            Assert.Equal("motor.ino", own.FileName);
            Assert.Empty(own.Files);
            Assert.Null(own.Hex);   // the new code is not built yet

            board.Restore(kept!);
            Assert.Equal("led.ino", own.FileName);
            Assert.Equal("void setup() {}\nvoid loop() {}", own.Source);
            Assert.Equal("#define LED 13", Assert.Single(own.Files).Content);
            Assert.Equal(":00000001FF", own.Hex);   // its build comes back too: it runs as it did
            Assert.Equal("built", own.BuiltFromHash);
            Assert.NotSame(kept!.Files[0], own.Files[0]);   // put back as a copy: undoing twice gives the same
        }
    }
}
