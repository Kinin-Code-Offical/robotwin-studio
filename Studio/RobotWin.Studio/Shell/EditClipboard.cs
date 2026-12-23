using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b50-kucuk-duzenleyiciler] What the small editors copy, on the system's clipboard under a format of each editor's own
    /// (a rung is not pasted into a sketch), so it goes to another window and to another project. When another program holds
    /// the clipboard, the copy stays here and pasting still works.
    /// </summary>
    internal static class EditClipboard
    {
        /// <summary>--selftest: the user's clipboard is left alone.</summary>
        internal static bool Private { get; set; }

        private static (string Format, string Text)? _here;

        public static void Put(string format, string text)
        {
            _here = (format, text);
            if (Private) return;
            try
            {
                Clipboard.SetDataObject(new DataObject(format, text), true);
                _here = null;
            }
            catch (Exception ex) when (ex is COMException || ex is ThreadStateException)
            {
            }
        }

        public static bool Has(string format) => Get(format) != null;

        public static string? Get(string format)
        {
            if (_here is { } own) return own.Format == format ? own.Text : null;
            if (Private) return null;
            try
            {
                return Clipboard.ContainsData(format) ? Clipboard.GetData(format) as string : null;
            }
            catch (Exception ex) when (ex is COMException || ex is ThreadStateException)
            {
                return null;
            }
        }
    }
}
