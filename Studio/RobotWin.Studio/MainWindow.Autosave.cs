using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using AutoPlacer = RobotTwin.CoreSim.Pcb.AutoPlacer;
using AutoRouter = RobotTwin.CoreSim.Pcb.AutoRouter;
using BoardDocument = RobotTwin.CoreSim.Pcb.BoardDocument;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        // ================================================================ autosave

        private readonly System.Windows.Threading.DispatcherTimer _autosave = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        private DateTime _lastAutosave = DateTime.Now;

        /// <summary>Backup folder for unsaved work (the user's own files are never overwritten).</summary>
        public static string BackupFolder => Backups.Folder;

        /// <summary>[backup] Ayarlar → Şimdi yedekle: the unsaved tabs now, whatever the interval.</summary>
        public void AutosaveNow()
        {
            Autosave(force: true);
            if (!W.Documents.Any(d => d.IsDirty && !d.IsEmbedded && !d.IsMontaj)) W.Status = "Yedeklenecek kaydedilmemiş sekme yok";
        }

        private void Autosave(bool force = false)
        {
            int minutes = AppSettings.Current.AutosaveMinutes;
            if (Unattended.Active || (!force && (minutes <= 0 || (DateTime.Now - _lastAutosave).TotalMinutes < minutes))) return;
            _lastAutosave = DateTime.Now;
            int saved = 0;
            try
            {
                foreach (var doc in W.Documents.Where(d => d.IsDirty && !d.IsEmbedded && !d.IsMontaj && d.Kind != DocumentKind.Part).ToList())
                {
                    if (doc.Kind == DocumentKind.World && doc.World != null)
                    {
                        doc.World.Save(Backups.AutosavePath(doc.BackupKey, WorldDocument.Extension));   // [backup-id]
                    }
                    else
                    {
                        if (doc == W.DesignDocument) W.FlushActiveDesign();
                        doc.Package.Save(Backups.AutosavePath(doc.BackupKey, RobotWinFormats.ProjectExtension));
                    }

                    saved++;
                }

                Backups.Prune();   // [backup] each document's newest copies, the folder under its size
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                W.Status = "Otomatik yedek alınamadı: " + Lang.Of(ex);
                return;
            }

            if (saved > 0) W.Status = $"Otomatik yedek: {saved} sekme → {BackupFolder}";
        }

        private void Bind(Key key, ModifierKeys mods, Action action) => InputBindings.Add(new KeyBinding(new RelayCommand(action), key, mods));

        // [keys] rebindable shortcuts (Ayarlar → Klavye kısayolları)
        private readonly List<InputBinding> _shortcutBindings = new List<InputBinding>();

        private void Command(string id, string group, string title, string defaults, Action action)
        {
            Shortcuts.Register(id, group, title, defaults, action);
            if (_shortcutsWired) ApplyShortcuts();
        }

        private bool _shortcutsWired;

        /// <summary>Binds every registered shortcut to its keys now (again after the user changes one).</summary>
        private void ApplyShortcuts()
        {
            if (!_shortcutsWired)
            {
                _shortcutsWired = true;
                Shortcuts.Changed += ApplyShortcuts;
            }

            foreach (var b in _shortcutBindings) InputBindings.Remove(b);
            _shortcutBindings.Clear();
            foreach (var c in Shortcuts.All)
            {
                if (c.Action == null) continue;   // a page's own key: its page handles it (Shell/PageShortcuts.cs)
                foreach (var (key, mods) in Shortcuts.Gestures(c.Keys))
                {
                    try
                    {
                        var binding = new KeyBinding(new RelayCommand(c.Action), key, mods);
                        InputBindings.Add(binding);
                        _shortcutBindings.Add(binding);
                    }
                    catch (NotSupportedException)
                    {
                        // a plain letter without a modifier is not a window-wide key in WPF
                    }
                }
            }
        }
    }
}
