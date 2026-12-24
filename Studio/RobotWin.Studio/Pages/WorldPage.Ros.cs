using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RobotWin.Studio.Pages
{
    /// <summary>[ros] Ortam → ROS 2 (rosbridge): the address, connect or disconnect, and how the link is doing.</summary>
    public partial class WorldPage
    {
        private string _rosAddress = "ws://localhost:9090";
        private TextBlock? _rosStatus, _rosTrouble;

        private void RosPalette()
        {
            Palette.Children.Add(Caption("ROS 2 (rosbridge)"));
            var ros = _session.Ros;
            bool on = ros != null && ros.Connected;
            if (!on)
            {
                var address = new TextBox
                {
                    Text = _rosAddress,
                    Margin = new Thickness(0, 0, 0, 6),
                    ToolTip = null
                };
                Palette.Children.Add(address);
                Palette.Children.Add(Action("ROS 2'ye bağlan", async () =>
                {
                    _rosAddress = address.Text.Trim();
                    if (!Uri.TryCreate(_rosAddress, UriKind.Absolute, out var uri) || (uri.Scheme != "ws" && uri.Scheme != "wss"))
                    {
                        W.Status = "Adres ws://bilgisayar:9090 biçiminde olmalı.";
                        return;
                    }

                    W.Status = "rosbridge'e bağlanılıyor: " + _rosAddress;
                    string? error = await _session.ConnectRos(uri);
                    W.Status = error == null ? "ROS 2'ye bağlandı: " + _rosAddress : "ROS 2'ye bağlanılamadı: " + error;
                    BuildEnvironmentPalette();
                }, "Çalışan dünya /clock ve /joint_states yayımlar; /joint_command ve /joint_trajectory ile gelen hedefleri eklem motorlarına verir"));
                if (ros?.Failure is { } why) Palette.Children.Add(Tip(Shell.Lang.T("Bağlantı koptu: ") + Shell.Lang.Of(why)));
                return;
            }

            Palette.Children.Add(_rosStatus = Note(string.Empty));
            Palette.Children.Add(_rosTrouble = Note(string.Empty));
            _rosTrouble.SetResourceReference(TextBlock.ForegroundProperty, "B.Warning");
            ShowRos();
            Palette.Children.Add(Action("Bağlantıyı kes", () =>
            {
                _session.DisconnectRos();
                W.Status = "ROS 2 bağlantısı kesildi.";
                BuildEnvironmentPalette();
            }));
        }

        /// <summary>The link as it is now, and under it what does not get through.</summary>
        private void ShowRos()
        {
            if (_rosStatus == null || _rosTrouble == null) return;
            _rosStatus.Text = Shell.Lang.T(RosStatusText());
            string trouble = RosTroubleText();
            _rosTrouble.Text = trouble;
            _rosTrouble.Visibility = trouble.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>[ros-sorun] What ROS asked and the robot did not do, with why; what rosbridge complains of; what the network could not carry.</summary>
        private string RosTroubleText()
        {
            var ros = _session.Ros;
            if (ros == null) return string.Empty;
            var lines = new List<string>();
            var link = _session.RosReading;
            if (link is { Refused: > 0 })
                lines.Add(Shell.Lang.T($"{link.Refused} komut izlenmedi") + (link.Refusal is { } why ? ": " + Shell.Lang.Of(why) : string.Empty));
            if (ros.ServerError is { Length: > 0 } said) lines.Add("rosbridge: " + said);
            if (ros.Dropped > 0) lines.Add(Shell.Lang.T($"{ros.Dropped} mesaj ağa yetişemedi"));
            if (ros.Unreadable > 0) lines.Add(Shell.Lang.T($"{ros.Unreadable} mesaj okunamadı"));
            return string.Join("\n", lines);
        }

        /// <summary>The link at a glance: where, what goes out and in, joints ROS sees.</summary>
        private string RosStatusText()
        {
            var ros = _session.Ros;
            if (ros == null) return string.Empty;
            string state = ros.Connected ? "Bağlı: " + ros.Address : "Koptu: " + (ros.Error ?? ros.Address.ToString());
            string traffic = $"{ros.Sent} mesaj gitti, {ros.Received} geldi";
            var link = _session.RosReading;
            string joints = link == null
                ? "Simülasyon durdu"
                : (link.Joints.Count > 0 ? $"{link.Joints.Count} eklem: {string.Join(", ", link.Joints)}" : "Eklem yok") + (link.UnknownNames.Count > 0 ? $" · bilinmeyen adlar: {string.Join(", ", link.UnknownNames)}" : string.Empty);
            string bases = string.Empty;
            if (link != null)
            {
                foreach (var b in link.Bases)
                {
                    bases += "\n" + $"Gezgin {b.Frame}: {b.OdomTopic}, /tf";
                    if (b.Wheels.Count == 0)
                    {
                        bases += " (sürüş tekerleği yok, /cmd_vel dinlenmiyor)";
                        continue;
                    }

                    bases += $" · {b.CmdVelTopic}: {string.Join(", ", b.Wheels)}" + $" (iz {b.WheelSeparation:0.000} m, yarıçap {b.WheelRadius:0.000} m)";
                    if (b.Twists > 0) bases += $" · son komut {b.Speed:0.00} m/s, {b.TurnRate:0.00} rad/s";
                }
            }

            if (link != null && link.Sensors.Count > 0)
                bases += "\n" + "Algılayıcılar: " + string.Join(" · ", link.Sensors.Select(t => $"{t.Topic} ({(t.Kind == "imu" ? "IMU" : "lazer tarayıcı")}, {t.Sent} mesaj)"));
            return state + " · " + traffic + "\n" + joints + bases;
        }
    }
}
