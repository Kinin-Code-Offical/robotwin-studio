using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using static RobotWin.Studio.Pcb.PcbForms;
using Track = RobotTwin.CoreSim.Pcb.Track;
using Path = System.IO.Path;
using Geometry = System.Windows.Media.Geometry;

namespace RobotWin.Studio.Pages
{
    public partial class PcbPage
    {
        // ================================================================ PCB-first design

        /// <summary>
        /// A finished manual route. When it joins pads, the connection is written back to the
        /// schematic as net labels, so the simulation and the PCB always agree.
        /// </summary>
        private void OnRouteFinished(object? sender, BoardCanvas.RouteResult r)
        {
            var board = Board;
            string net = r.Net;
            W.BeginChange();
            bool labelled = false;
            if (r.StartPad != null && r.EndPad != null || r.StartPad != null && net.Length == 0)
            {
                string a = r.StartPad?.Net ?? net, b = r.EndPad?.Net ?? string.Empty;
                var netlist = W.Schematic.BuildNetlist(W.Library);
                bool aAuto = a.Length == 0 || netlist.Nets.FirstOrDefault(n => n.Name == a)?.IsAutoNamed == true;
                bool bAuto = b.Length == 0 || netlist.Nets.FirstOrDefault(n => n.Name == b)?.IsAutoNamed == true;
                if (a.Length > 0 && b.Length > 0 && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase) && !aAuto && !bAuto)
                {
                    W.CancelChange();
                    Dialog.Show(Owner!, "Kısa devre", $"{r.StartPad!.Value.Component.RefDes} pedi '{a}', {r.EndPad!.Value.Component.RefDes} pedi '{b}' hattında. Farklı hatlar yolla birleştirilemez.", "Tamam");
                    return;
                }

                // The surviving name: a named net wins; otherwise make a fresh one.
                net = !aAuto ? a : !bAuto ? b : a.Length > 0 && b.Length == 0 ? a : NewNetName(netlist);
                foreach (var pad in new[] { r.StartPad, r.EndPad })
                {
                    if (pad == null || string.Equals(pad.Value.Net, net, StringComparison.OrdinalIgnoreCase)) continue;
                    labelled |= LabelPin(pad.Value, net);
                    if (pad.Value.Net.Length > 0)
                    {
                        foreach (var t in board.Tracks.Where(t => t.Net == pad.Value.Net)) t.Net = net;
                        foreach (var v in board.Vias.Where(v => v.Net == pad.Value.Net)) v.Net = net;
                    }
                }

                if (labelled) BoardDocument.Synchronize(W.Schematic, W.Library, board);
            }

            var cls = board.ClassFor(net);
            foreach (var seg in r.Segments)
            {
                board.Tracks.Add(new Track { Net = net, Layer = seg.Layer, X1 = seg.X1, Y1 = seg.Y1, X2 = seg.X2, Y2 = seg.Y2, Width = r.Width > 0 ? r.Width : cls.TrackWidth });
            }

            var viaSize = Canvas.ViaFor(board, net);   // [flyout] the options bar's via, or the class's
            foreach (var v in r.Vias)
            {
                board.Vias.Add(new Via { Net = net, X = v.X, Y = v.Y, Diameter = viaSize.Diameter, Drill = viaSize.Drill, StartLayer = v.From, EndLayer = v.To });
            }

            string from = r.StartPad?.Component.RefDes ?? "yol", to = r.EndPad?.Component.RefDes ?? "yol";
            Canvas.Board = board;
            AfterEdit($"{from} → {to} yolu çizildi ({net}{(labelled ? ", şemaya işlendi" : string.Empty)}) · {r.Segments.Count} parça, {r.Vias.Count} via");
        }

        private static string NewNetName(Netlist netlist)
        {
            for (int i = 1; ; i++)
            {
                string n = "N$" + i.ToString(CultureInfo.InvariantCulture);
                if (netlist.Nets.All(x => !string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase))) return n;
            }
        }

        /// <summary>Drops a net label on the schematic pin behind a pad.</summary>
        private bool LabelPin(PlacedPad pad, string net)
        {
            var part = W.Schematic.FindPart(pad.Component.RefDes);
            var def = part != null ? W.Library.Find(part.PartId) : null;
            if (part == null || def == null) return false;
            var parameters = W.Schematic.ResolveParameters(W.Library, part);
            var pin = def.Pins.FirstOrDefault(p => string.Equals(def.ResolvePad(p, parameters), pad.Pad.Name, StringComparison.OrdinalIgnoreCase));
            if (pin == null) return false;
            W.Schematic.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pin.X, pin.Y), Sheet = part.Sheet });   // [sheets] on the part's sheet
            return true;
        }
    }
}
