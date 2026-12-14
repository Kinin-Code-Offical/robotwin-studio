using System;
using System.Text.Json.Serialization;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[yuk-tetik] What a timed load can wait for.</summary>
    public enum LoadEvent
    {
        /// <summary>A part meets another.</summary>
        Contact,

        /// <summary>A part comes into a trigger zone.</summary>
        Enter,

        /// <summary>A part leaves a trigger zone.</summary>
        Exit,

        /// <summary>A pin's voltage goes past a level upwards.</summary>
        Above,

        /// <summary>A pin's voltage goes past a level downwards.</summary>
        Below,

        /// <summary>A part or a joint breaks.</summary>
        Break
    }

    /// <summary>
    /// [yuk-tetik] What starts a <see cref="TimedLoad"/> in place of the run's clock: something that happens in the world. The
    /// load's times are counted from it. What holds already when the load is first looked at counts as having happened. The
    /// physics is in Sandbox/WorldPhysics.LoadEvents.cs.
    /// </summary>
    public sealed class LoadTrigger
    {
        public LoadEvent Event { get; set; }

        /// <summary>Contact, break: the part (a break: or the joint); empty: the load's own. Enter, exit: who; empty: any part.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Of { get; set; }

        /// <summary>Contact: what it meets ("world": the ground); empty: anything. Enter, exit: the zone.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? With { get; set; }

        /// <summary>Above, below: "object:pin", or the name of a net.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Pin { get; set; }

        /// <summary>Above, below: the voltage (V). Contact: the least force that counts (N; 0: any touch).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Level { get; set; }

        /// <summary>Every time it happens, once the load's last one is over; else the first time only.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Again { get; set; }

        [JsonIgnore]
        public bool OfPin => Event is LoadEvent.Above or LoadEvent.Below;

        [JsonIgnore]
        public bool OfZone => Event is LoadEvent.Enter or LoadEvent.Exit;

        public LoadTrigger Clone() => (LoadTrigger)MemberwiseClone();

        public static bool Same(LoadTrigger? a, LoadTrigger? b) =>
            ReferenceEquals(a, b) || a != null && b != null && a.Event == b.Event && Text(a.Of) == Text(b.Of) && Text(a.With) == Text(b.With) && Text(a.Pin) == Text(b.Pin) &&
            a.Level == b.Level && a.Again == b.Again;

        private static string Text(string? s) => s ?? string.Empty;

        /// <summary>Its ids put through <paramref name="map"/> (a copy of its parts into another world); an id it does not know stays.</summary>
        public void Rename(Func<string, string?> map)
        {
            if (Of is { Length: > 0 } of) Of = map(of) ?? of;
            if (With is { Length: > 0 } with) With = map(with) ?? with;
            int colon = Pin?.LastIndexOf(':') ?? -1;
            if (colon > 0 && map(Pin!.Substring(0, colon)) is { } id) Pin = id + Pin.Substring(colon);
        }

        public (string Turkish, string English)? Problem()
        {
            if (double.IsNaN(Level) || double.IsInfinity(Level)) return ("bir değeri sayı değil", "one of its values is not a number");
            if (OfPin && string.IsNullOrWhiteSpace(Pin)) return ("beklediği pin seçilmemiş", "the pin it waits for is not given");
            if (OfZone && string.IsNullOrWhiteSpace(With)) return ("beklediği bölge seçilmemiş", "the zone it waits for is not given");
            if (Event == LoadEvent.Contact && Level < 0) return ("temas kuvveti eksi", "its least contact force is negative");
            return null;
        }
    }
}
