using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotWin.Studio.Shell
{
    /// <summary>[ui-bildirim] How much a notice matters: its mark's colour, and whether it stays in the bell's count.</summary>
    public enum NoticeKind
    {
        Info,
        Success,
        Warning,
        Error,
    }

    /// <summary>[ui-bildirim] One notice: what happened, when, and what can be done about it (Undo) while it still can.</summary>
    public sealed class Notice
    {
        public int Id { get; internal set; }
        public DateTime Time { get; internal set; }
        public NoticeKind Kind { get; internal set; }
        public string Text { get; internal set; } = string.Empty;

        /// <summary>The action's words ("Geri al"); null when there is nothing to do.</summary>
        public string? ActionLabel { get; internal set; }

        internal Func<bool>? Action { get; set; }

        /// <summary>[b64-hata-iletileri] The system's own words behind an error's text; null when there are none.</summary>
        public string? Detail { get; internal set; }

        /// <summary>The action was taken, or can no longer be (its change is not the last one any more).</summary>
        public bool Spent { get; internal set; }

        public bool CanAct => Action != null && !Spent;
    }

    /// <summary>
    /// [ui-bildirim] The app's notices: a short one in the corner that goes by itself, and the history behind the bell in the
    /// status bar (the last <see cref="Limit"/>). [ui-geri-al] A change that used to ask first (delete …) is made at once and
    /// its notice offers Undo instead; the action says whether it could still be taken.
    /// </summary>
    public static class Notices
    {
        public const int Limit = 200;

        private static readonly List<Notice> All = new List<Notice>();
        private static readonly object Gate = new object();
        private static int _next = 1;

        internal static Func<DateTime> Clock { get; set; } = () => DateTime.Now;

        /// <summary>A new notice, to show in the corner.</summary>
        public static event Action<Notice>? Raised;

        /// <summary>The history or the unseen count changed.</summary>
        public static event Action? Changed;

        /// <summary>Notices since the bell was last opened (warnings and errors are what the count is for).</summary>
        public static int Unseen { get; private set; }

        /// <summary>The worst kind among the unseen ones (the bell's mark), or null.</summary>
        public static NoticeKind? UnseenWorst { get; private set; }

        /// <summary>Newest first.</summary>
        public static IReadOnlyList<Notice> History
        {
            get
            {
                lock (Gate) return All.AsEnumerable().Reverse().ToList();
            }
        }

        public static Notice Show(string text, NoticeKind kind = NoticeKind.Info, string? actionLabel = null, Func<bool>? action = null)
        {
            var n = new Notice { Text = text, Kind = kind, Time = Clock(), ActionLabel = action != null ? actionLabel : null, Action = action };
            lock (Gate)
            {
                n.Id = _next++;
                All.Add(n);
                if (All.Count > Limit) All.RemoveRange(0, All.Count - Limit);
                Unseen++;
                if (UnseenWorst == null || kind > UnseenWorst) UnseenWorst = kind;
            }

            Raised?.Invoke(n);
            Changed?.Invoke();
            return n;
        }

        /// <summary>Takes a notice's action once; false when it had none, was taken, or could no longer be (and is spent now).</summary>
        public static bool Act(Notice n)
        {
            if (!n.CanAct) return false;
            n.Spent = true;
            bool done = n.Action!();
            Changed?.Invoke();
            return done;
        }

        /// <summary>
        /// [montaj-ortami] A notice whose action was done another way (the world's copy brought up to date by Dünyada dene):
        /// spent, so its button goes and its toast with it.
        /// </summary>
        public static void Settle(Notice? n)
        {
            if (n == null || !n.CanAct) return;
            n.Spent = true;
            Changed?.Invoke();
        }

        public static void MarkSeen()
        {
            lock (Gate)
            {
                Unseen = 0;
                UnseenWorst = null;
            }

            Changed?.Invoke();
        }

        public static void Clear()
        {
            lock (Gate)
            {
                All.Clear();
                Unseen = 0;
                UnseenWorst = null;
            }

            Changed?.Invoke();
        }
    }
}
