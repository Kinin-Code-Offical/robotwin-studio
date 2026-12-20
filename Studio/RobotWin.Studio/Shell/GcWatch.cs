using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Linq;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [cop-nedeni] Why the collector's full passes came, for the frame-rate bench: the runtime says of each pass which
    /// generation it was, of what kind (blocking or in the background) and what brought it on (the small or the large objects'
    /// budget, a call for it, low memory). A full pass with every thread stopped is the longest stop of a run, 55 to 62 ms;
    /// its count alone did not say whose doing it was.
    /// </summary>
    internal sealed class GcWatch : EventListener
    {
        private readonly List<string> _full = new List<string>();
        private readonly object _gate = new object();

        /// <summary>The full passes seen since the last <see cref="Take"/>, as "kind: reason", and how many of each.</summary>
        public string Take()
        {
            lock (_gate)
            {
                string said = _full.Count == 0 ? "–" : string.Join(" · ", _full.GroupBy(x => x).Select(g => g.Count() > 1 ? g.Key + " ×" + g.Count().ToString(CultureInfo.InvariantCulture) : g.Key));
                _full.Clear();
                return said;
            }
        }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Informational, (EventKeywords)0x1);   // the collector's events
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventName == null || !e.EventName.StartsWith("GCStart", StringComparison.Ordinal) || e.Payload == null || e.PayloadNames == null) return;
            long Of(string name)
            {
                int i = e.PayloadNames.IndexOf(name);
                return i >= 0 && i < e.Payload.Count && e.Payload[i] is IConvertible c ? c.ToInt64(CultureInfo.InvariantCulture) : -1;
            }

            if (Of("Depth") < 2) return;
            string reason = Of("Reason") switch
            {
                0 => "küçük nesnelerin bütçesi",
                1 => "çağrıldı (GC.Collect)",
                2 => "bellek az",
                3 => "boş",
                4 => "büyük nesnelerin bütçesi",
                5 => "küçük nesnelere yer yok",
                6 => "büyük nesnelere yer yok",
                7 => "çağrıldı (zorlanmadan)",
                8 => "yığın denetimi",
                9 => "çok yer tutuldu",
                10 => "çağrıldı (bellek az)",
                var other => "neden " + other.ToString(CultureInfo.InvariantCulture),
            };
            string kind = Of("Type") switch
            {
                0 => "durdurarak",
                1 => "arka planda",
                2 => "arka plan sırasında öndeki",
                var other => "tür " + other.ToString(CultureInfo.InvariantCulture),
            };
            lock (_gate) _full.Add(kind + ": " + reason);
        }
    }
}
