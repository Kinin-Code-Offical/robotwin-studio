using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Reports;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-rl-paralel-kalan] A video of the live run while it steps (an episode of a training, say): pictures through one
    /// camera at a rate of simulated time, kept until render.record_stop makes them a GIF.
    /// </summary>
    public sealed partial class ApiSession
    {
        private sealed class LiveVideo
        {
            public JsonObject View = new JsonObject();
            public double Fps, Next, Start;
            public int Width, Height, MaxFrames;
            public readonly List<byte[]> Frames = new List<byte[]>();
            public SimRunner Runner = null!;
            public Action<double> Pump = null!;
            public bool Full;
        }

        private LiveVideo? _video;

        private void AddRecordMethods()
        {
            Add("render.record", "{fps=10, width=320, height=240, eye?[x,y,z], target?[x,y,z] | object?, fov_deg=60, style?: flat|real, samples?, shadows?, max_frames=600} → {recording, fps, width, height} — pictures of the live run while it steps, one each 1/fps of simulated time, until render.record_stop", RecordStart);
            Add("render.record_stop", "{path? (.gif)} → {frames, seconds, bytes, path | data (GIF, base64)} — the pictures since render.record as a GIF", RecordStop);
        }

        private JsonNode RecordStart(JsonObject? p)
        {
            var r = R;
            StopVideo();
            int w = J.Int(p, "width") ?? 320, h = J.Int(p, "height") ?? 240;
            if (w < 8 || h < 8 || w > 1920 || h > 1080) throw ApiException.BadParam("width", "8 … 1920 × 8 … 1080");
            var view = new JsonObject { ["width"] = w, ["height"] = h, ["fov_deg"] = J.N(J.Num(p, "fov_deg", 5, 170) ?? 60) };
            foreach (var key in new[] { "eye", "target", "object", "style", "samples", "shadows" })
                if (J.Get(p, key) is { } v) view[key] = v.DeepClone();
            var video = new LiveVideo
            {
                View = view, Fps = J.Num(p, "fps", 0.1, 60) ?? 10, Width = w, Height = h, MaxFrames = J.Int(p, "max_frames") ?? 600,
                Runner = r, Start = r.Time, Next = r.Time
            };
            RenderFrame(view);   // a view it cannot draw fails here
            video.Pump = t => Capture(video, t);
            _video = video;
            Capture(video, r.Time);
            r.AddPump(video.Pump);
            return new JsonObject { ["recording"] = true, ["fps"] = J.N(video.Fps), ["width"] = w, ["height"] = h };
        }

        private void Capture(LiveVideo video, double time)
        {
            if (time + 1e-12 < video.Next || video.Full) return;
            if (video.Frames.Count >= video.MaxFrames)
            {
                video.Full = true;
                return;
            }

            video.Next = video.Start + (Math.Floor((time - video.Start) * video.Fps + 1e-9) + 1) / video.Fps;
            var reading = (JsonObject)RenderFrame((JsonObject)video.View.DeepClone());
            var rgb = Convert.FromBase64String((string)reading["data"]!);
            int w = video.Width, h = video.Height;
            var bgra = new byte[w * h * 4];
            for (int i = 0, n = w * h; i < n && 3 * i + 2 < rgb.Length; i++)
            {
                bgra[i * 4] = rgb[i * 3 + 2];
                bgra[i * 4 + 1] = rgb[i * 3 + 1];
                bgra[i * 4 + 2] = rgb[i * 3];
                bgra[i * 4 + 3] = 255;
            }

            Stamp(bgra, w, h, "t=" + time.ToString("0.00", CultureInfo.InvariantCulture) + "s");
            video.Frames.Add(bgra);
        }

        private JsonNode RecordStop(JsonObject? p)
        {
            var video = _video ?? throw new ApiException(ApiException.NotFound, "nothing is being recorded: render.record first", "not_recording");
            if (ReferenceEquals(video.Runner, Runner)) Capture(video, video.Runner.Time);   // the run's last instant, when a frame falls on it
            StopVideo();
            using var ms = new MemoryStream();
            if (video.Frames.Count > 0) GifWriter.Write(ms, video.Width, video.Height, video.Frames, (int)Math.Round(1000 / video.Fps));
            var bytes = ms.ToArray();
            var result = new JsonObject
            {
                ["frames"] = video.Frames.Count, ["seconds"] = J.N(video.Frames.Count / video.Fps), ["bytes"] = bytes.Length, ["full"] = video.Full
            };
            if (J.Str(p, "path") is { } path)
            {
                path = SafePath(path, ".gif");
                File.WriteAllBytes(path, bytes);
                result["path"] = path;
            }
            else result["data"] = Convert.ToBase64String(bytes);

            return result;
        }

        private void StopVideo()
        {
            if (_video == null) return;
            _video.Runner.RemovePump(_video.Pump);
            _video = null;
        }
    }
}
