using System;
using System.Linq;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [confirm] Whether a button deletes, removes, resets or writes over something: such a button is never the one Enter
    /// presses in a prompt (U1 of the 0.8.0 review: Enter pressed "Sil" in every delete prompt). Turkish labels and their
    /// English translations both count, as a prompt may be built with either.
    /// </summary>
    internal static class DestructiveLabels
    {
        private static readonly string[] Verbs =
        {
            "Sil", "Hepsini sil", "Kaldır", "Çıkar", "Sıfırla", "Temizle", "Üzerine yaz", "Değiştir", "Geri yükle", "Varsayılanlara dön", "Kaydetme",
            "Delete", "Delete all", "Remove", "Reset", "Clear", "Overwrite", "Replace", "Restore", "Discard", "Don't save", "Do not save"
        };

        public static bool IsDestructive(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return false;
            string text = label!.Trim();
            return Verbs.Any(v => text.Equals(v, StringComparison.CurrentCultureIgnoreCase)
                                  || text.StartsWith(v + " ", StringComparison.CurrentCultureIgnoreCase));
        }
    }
}
