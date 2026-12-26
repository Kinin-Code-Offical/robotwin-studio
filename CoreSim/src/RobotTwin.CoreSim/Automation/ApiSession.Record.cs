using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-rl-paralel-kalan] A video of the live run while it steps (an episode of a training, say): pictures through one
    /// camera at a rate of simulated time, kept until render.record_stop makes them a GIF, or [video-cikti] coded into an MP4 as
    /// they are taken.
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
            public IFilmWriter? Film;   // coded as it runs: no picture is kept
            public string? Path;
            public int Taken;
        }

        private LiveVideo? _video;

        private void AddRecordMethods()
        {
            Add("render.record", "{path? (.mp4 | .webm: coded as it runs), fps=10, width=320, height=240, eye?[x,y,z], target?[x,y,z] | object?: id, fov_deg=60, style?: flat|real (flat unless asked), device=auto|cpu|gpu, samples?: integer, shadows?: bool, layers?[], layer_objects?[], arrow_scale?: number, labels?: bool, quality=70, max_frames=600 (a film: 36000)} → {recording, fps, width, height} — pictures of the live run while it steps, one each 1/fps of simulated time, until render.record_stop", RecordStart);
            Add("render.record_stop", "{path? (.gif | .mp4 | .webm), quality=70} → {frames, seconds, bytes, path | data (GIF, base64)} — the pictures since render.record as a GIF, an MP4 (H.264) or a WebM (VP8); one begun with a film's path is closed", RecordStop);
        }

        private JsonNode RecordStart(JsonObject? p)
        {
            var r = R;
            StopVideo();
            int w = J.Int(p, "width") ?? 320, h = J.Int(p, "height") ?? 240;
            if (w < 8 || h < 8 || w > 1920 || h > 1080) throw ApiException.BadParam("width", "8 … 1920 × 8 … 1080");
            var view = new JsonObject { ["width"] = w, ["height"] = h, ["fov_deg"] = J.N(J.Num(p, "fov_deg", 5, 170) ?? 60) };
            foreach (var key in new[] { "eye", "target", "object", "style", "device", "samples", "shadows", "layers", "layer_objects", "arrow_scale", "labels" })
                if (J.Get(p, key) is { } v) view[key] = v.DeepClone();
            if (!view.ContainsKey("style")) view["style"] = "flat";   // drawn between the run's steps: the quick one unless asked
            QualityOf(p);   // refused here, with a path or without
            string? film = J.Str(p, "path") is { } to ? SafePath(to, ".mp4", ".webm") : null;
            if (film != null && !IsWebm(film)) EvenSize(w, h);
            var video = new LiveVideo
            {
                View = view, Fps = J.Num(p, "fps", 0.1, 60) ?? 10, Width = w, Height = h, MaxFrames = J.Int(p, "max_frames", 1, 10_000_000) ?? (film != null ? 36000 : 600), Path = film,
                Runner = r, Start = r.Time, Next = r.Time
            };
            RenderFrame(view);   // a view it cannot draw fails here
            if (film != null)
            {
                if (Path.GetDirectoryName(film) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                video.Film = IsWebm(film) ? new WebmFile(film, w, h, video.Fps, QualityOf(p)) : new Mp4File(film, w, h, video.Fps, QualityOf(p));
            }

            video.Pump = t => Capture(video, t);
            _video = video;
            Capture(video, r.Time);
            r.AddPump(video.Pump);
            return new JsonObject { ["recording"] = true, ["fps"] = J.N(video.Fps), ["width"] = w, ["height"] = h };
        }

        /// <summary>[video-cikti] A film by its path's ending: a WebM of VP8, or an MP4 of H.264 (its sides even).</summary>
        private static IFilmWriter OpenFilm(Stream stream, string path, int w, int h, double fps, int quality)
        {
            if (IsWebm(path)) return new WebmFile(stream, w, h, fps, quality);
            EvenSize(w, h);
            return new Mp4File(stream, w, h, fps, quality);
        }

        private static bool IsWebm(string path) => path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);

        private static bool IsFilm(string path) => IsWebm(path) || path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

        /// <summary>H.264 codes colour for two pixels by two: a film's sides are even.</summary>
        private static void EvenSize(int w, int h)
        {
            if (w % 2 != 0) throw ApiException.BadParam("width", "even for an .mp4");
            if (h % 2 != 0) throw ApiException.BadParam("height", "even for an .mp4");
        }

        private static int QualityOf(JsonObject? p) => (int)Math.Round(J.Num(p, "quality", 1, 100) ?? 70);

        /// <summary>The pictures' blue, green, red and alpha as an encoder takes them.</summary>
        private static byte[] Rgb(byte[] bgra)
        {
            var rgb = new byte[bgra.Length / 4 * 3];
            for (int i = 0, n = bgra.Length / 4; i < n; i++)
            {
                rgb[i * 3] = bgra[i * 4 + 2];
                rgb[i * 3 + 1] = bgra[i * 4 + 1];
                rgb[i * 3 + 2] = bgra[i * 4];
            }

            return rgb;
        }

        private void Capture(LiveVideo video, double time)
        {
            if (time + 1e-12 < video.Next || video.Full) return;
            if (video.Taken >= video.MaxFrames)
            {
                video.Full = true;
                return;
            }

            video.Next = video.Start + (Math.Floor((time - video.Start) * video.Fps + 1e-9) + 1) / video.Fps;
            var reading = (JsonObject)RenderFrame((JsonObject)video.View.DeepClone());

            // [ai-katman] a film's arrows keep one scale: the first picture's with a force in it, when none was given
            if (!video.View.ContainsKey("arrow_scale") && reading["layers"]?["metres_per_newton"] is JsonValue scale && (double)scale > 0) video.View["arrow_scale"] = (double)scale;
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
            video.Taken++;
            if (video.Film != null) video.Film.Add(Rgb(bgra));
            else video.Frames.Add(bgra);
        }

        private JsonNode RecordStop(JsonObject? p)
        {
            var video = _video ?? throw new ApiException(ApiException.NotFound, "nothing is being recorded: render.record first", "not_recording");
            if (ReferenceEquals(video.Runner, Runner)) Capture(video, video.Runner.Time);   // the run's last instant, when a frame falls on it
            StopVideo();
            if (video.Path != null)
                return new JsonObject
                {
                    ["frames"] = video.Taken, ["seconds"] = J.N(video.Taken / video.Fps), ["bytes"] = new FileInfo(video.Path).Length, ["full"] = video.Full, ["path"] = video.Path
                };
            string? path = J.Str(p, "path") is { } asked ? SafePath(asked, ".gif", ".mp4", ".webm") : null;
            using var ms = new MemoryStream();
            if (path != null && IsFilm(path))
            {
                using var film = OpenFilm(ms, path, video.Width, video.Height, video.Fps, QualityOf(p));
                foreach (var f in video.Frames) film.Add(Rgb(f));
                film.Close();
            }
            else if (video.Frames.Count > 0) GifWriter.Write(ms, video.Width, video.Height, video.Frames, (int)Math.Round(1000 / video.Fps));
            var bytes = ms.ToArray();
            var result = new JsonObject
            {
                ["frames"] = video.Taken, ["seconds"] = J.N(video.Taken / video.Fps), ["bytes"] = bytes.Length, ["full"] = video.Full
            };
            if (path != null)
            {
                File.WriteAllBytes(path, bytes);
                result["path"] = path;
            }
            else result["data"] = Convert.ToBase64String(bytes);

            return result;
        }

        /// <summary>Is the loaded run being filmed?</summary>
        private bool Filming => _video != null && Runner != null && ReferenceEquals(_video.Runner, Runner);

        /// <summary>
        /// [geri-donus-dosya] The film is not the run's: a checkpoint is taken without it (its copy filmed on for nobody, and an
        /// open file kept a run from being copied at all).
        /// </summary>
        private T Unfilmed<T>(Func<T> read)
        {
            if (!Filming || !_video!.Runner.RemovePump(_video.Pump)) return read();
            try
            {
                return read();
            }
            finally
            {
                _video.Runner.AddPump(_video.Pump);
            }
        }

        /// <summary>The run was put back to an earlier moment or to its start: the film goes on with it from there.</summary>
        private void FilmGoesOn()
        {
            if (_video == null) return;
            _video.Runner.RemovePump(_video.Pump);
            _video.Runner = R;
            _video.Start = _video.Next = R.Time;
            R.AddPump(_video.Pump);
        }

        private void StopVideo()
        {
            if (_video == null) return;
            _video.Runner.RemovePump(_video.Pump);
            _video.Film?.Dispose();   // (what was filmed so far is a whole file)
            _video = null;
        }
    }
}
