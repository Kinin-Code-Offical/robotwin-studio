using System.IO;
using System.Text;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[k4-k5] The sub-editors' undo history, and the code editor that never writes over a file it cannot read.</summary>
    public class EditorUndoTests
    {
        private sealed class Doc
        {
            public string Value { get; set; } = string.Empty;
        }

        [Fact]
        public void ChangesCloseTogetherAreOneStepAndSavingClearsDirty()
        {
            var doc = new Doc { Value = "a" };
            long clock = 0;
            var history = new SnapshotUndo<Doc>(() => new Doc { Value = doc.Value }, s => doc.Value = s.Value, () => clock);
            Assert.False(history.Dirty);
            doc.Value = "b";
            history.Changed();
            doc.Value = "c";
            history.Changed();   // a drag's or a box's changes, one after the other
            Assert.True(history.Dirty);
            Assert.True(history.Undo());
            Assert.Equal("a", doc.Value);
            Assert.False(history.Undo());
            Assert.True(history.Redo());
            Assert.Equal("c", doc.Value);
            clock += 1000;
            history.MarkSaved();
            Assert.False(history.Dirty);
            Assert.True(history.Undo());
            Assert.True(history.Dirty);
            clock += 1000;
            doc.Value = "d";
            history.Changed();
            clock += 1000;
            doc.Value = "e";
            history.Changed();   // a second step: far enough after the first
            Assert.True(history.Undo());
            Assert.Equal("d", doc.Value);
            Assert.True(history.Undo());
            Assert.Equal("a", doc.Value);
            Assert.True(history.Redo());
            Assert.Equal("d", doc.Value);
            Assert.True(history.Redo());
            Assert.Equal("e", doc.Value);
            Assert.False(history.Redo());   // a new change after an undo dropped the old redo ("c")
        }

        [Fact]
        public void AnotherDocumentStartsUnchangedWithNothingToUndo()
        {
            // [malzeme-sor] the material editor's one history: the next material's fields are not a change of the last one's
            var doc = new Doc { Value = "çelik" };
            var history = new SnapshotUndo<Doc>(() => new Doc { Value = doc.Value }, s => doc.Value = s.Value, () => 0);
            doc.Value = "çelik 2";
            history.Changed();
            Assert.True(history.Dirty);
            doc = new Doc { Value = "bakır" };
            history.Reset();
            Assert.False(history.Dirty);
            Assert.False(history.CanUndo);
            Assert.False(history.Undo());
            Assert.Equal("bakır", doc.Value);
            doc.Value = "bakır 2";
            history.Changed();
            Assert.True(history.Undo());
            Assert.Equal("bakır", doc.Value);
            Assert.False(history.Dirty);
        }

        [Fact]
        public void AFileThatIsNotUtf8TextIsReadOnly()
        {
            string dir = Path.Combine(Path.GetTempPath(), "undo-code-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "ok.ino"), "void setup() { /* ğüşıöç */ }", new UTF8Encoding(false));
                File.WriteAllBytes(Path.Combine(dir, "blob.bin"), new byte[] { 0x7F, 0x45, 0x00, 0x01, 0x02 });
                File.WriteAllBytes(Path.Combine(dir, "eski.ino"), new byte[] { 0x2F, 0x2F, 0x20, 0xF0, 0xFD, 0xFE, 0x0A });   // "// ğış" in Windows-1254
                Assert.Null(TextFiles.Unreadable(Path.Combine(dir, "ok.ino")));
                Assert.NotNull(TextFiles.Unreadable(Path.Combine(dir, "blob.bin")));
                Assert.NotNull(TextFiles.Unreadable(Path.Combine(dir, "eski.ino")));
                Assert.Null(TextFiles.Unreadable(Path.Combine(dir, "yok.ino")));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
