using System;
using System.Linq;
using RobotWin.Studio.Shell;
using Xunit;

namespace RobotWin.Studio.Tests
{
    /// <summary>[ui-bildirim] [ui-geri-al] Notices: newest first, the unseen count and its worst kind, an action taken once or not at all.</summary>
    [Collection("Notices")]   // one history for the whole app: these tests do not run beside each other
    public class NoticesTests
    {
        [Fact]
        public void TheHistoryCountsWhatWasNotSeenAndKeepsTheLastTwoHundred()
        {
            Notices.Clear();
            Notice? raised = null;
            void OnRaised(Notice n) => raised = n;
            Notices.Raised += OnRaised;
            try
            {
                Notices.Show("a");
                Notices.Show("b", NoticeKind.Warning);
                Notices.Show("c", NoticeKind.Success);
                Assert.Equal("c", raised!.Text);
                Assert.Equal(new[] { "c", "b", "a" }, Notices.History.Select(n => n.Text));
                Assert.Equal(3, Notices.Unseen);
                Assert.Equal(NoticeKind.Warning, Notices.UnseenWorst);   // the bell's mark: the worst not seen
                Notices.MarkSeen();
                Assert.Equal(0, Notices.Unseen);
                Assert.Null(Notices.UnseenWorst);

                for (int i = 0; i < Notices.Limit + 5; i++) Notices.Show("n" + i);
                Assert.Equal(Notices.Limit, Notices.History.Count);
                Assert.Equal("n" + (Notices.Limit + 4), Notices.History[0].Text);
            }
            finally
            {
                Notices.Raised -= OnRaised;
                Notices.Clear();
            }
        }

        [Fact]
        public void AnActionIsTakenOnceAndSaysWhetherItStillCould()
        {
            Notices.Clear();
            int undone = 0;
            var n = Notices.Show("3 öğe silindi", NoticeKind.Info, "Geri al", () => ++undone > 0);
            Assert.True(n.CanAct);
            Assert.True(Notices.Act(n));
            Assert.False(n.CanAct);
            Assert.False(Notices.Act(n));   // once
            Assert.Equal(1, undone);

            var late = Notices.Show("eski silme", NoticeKind.Info, "Geri al", () => false);   // another change came after it
            Assert.False(Notices.Act(late));
            Assert.False(late.CanAct);

            Assert.Null(Notices.Show("no action", NoticeKind.Info, "Geri al").ActionLabel);   // words without an action are not shown
            Notices.Clear();
        }
    }
}
