using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace GrimsGhost
{
    /// <summary>Builds ffmpeg capture + encoder arguments for every codec / GPU vendor / rate-control combination.</summary>
    static class Encoders
    {
        public static readonly string[] Vendors = { "nvenc", "amf", "qsv", "mf", "sw" };   // mf: Windows' own route to a GPU encoder (Qualcomm and others)

        /// <summary>The frame count in an ffmpeg progress line ("frame=  123 fps=…"), or -1 if it isn't one.</summary>
        public static int FramesIn(string line)
        {
            if (line == null || !line.StartsWith("frame=")) return -1;
            int i = 6, n = 0;
            while (i < line.Length && line[i] == ' ') i++;
            int start = i;
            while (i < line.Length && char.IsDigit(line[i])) n = n * 10 + (line[i++] - '0');
            return i > start ? n : -1;
        }

        public static string Name(VideoCodec c, string vendor)
        {
            if (vendor == "sw") return c == VideoCodec.H264 ? "libx264" : c == VideoCodec.HEVC ? "libx265" : null; // no realtime software AV1
            return (c == VideoCodec.H264 ? "h264" : c == VideoCodec.HEVC ? "hevc" : "av1") + "_" + vendor;
        }

        /// <summary>Attempts in preference order: (codec actually used, vendor). Falls back to H.264 if the codec isn't possible.</summary>
        public static IEnumerable<(VideoCodec Codec, string Vendor)> Attempts(VideoCodec wanted, string preferredVendor)
        {
            var vendors = new List<string>(Vendors);
            if (preferredVendor != null) { vendors.Remove(preferredVendor); vendors.Insert(0, preferredVendor); }
            foreach (var v in vendors) if (Name(wanted, v) != null) yield return (wanted, v);
            if (wanted != VideoCodec.H264) foreach (var v in vendors) yield return (VideoCodec.H264, v);
        }

        /// <summary>
        /// Screen capture. A display on the main graphics card uses the plain ddagrab input; one on another card
        /// (laptops with two GPUs, extra monitors on a second card) needs that card opened by number first.
        /// </summary>
        public static string Input(bool dda, int adapter, int outputIndex, Rectangle outputBounds, Rectangle r, int fps, string vendor)
        {
            if (!dda) return $"-f gdigrab -framerate {fps} -offset_x {r.X} -offset_y {r.Y} -video_size {r.Width}x{r.Height} -draw_mouse 1 -i desktop ";
            string grab = $"ddagrab=output_idx={outputIndex}:framerate={fps}:video_size={r.Width}x{r.Height}:offset_x={r.X - outputBounds.X}:offset_y={r.Y - outputBounds.Y}:draw_mouse=1";
            if (adapter == 0) return $"-f lavfi -i {grab} ";
            string download = Download(vendor);
            return $"-init_hw_device d3d11va=cap:{adapter} -filter_hw_device cap -filter_complex \"{grab}{(download.Length > 0 ? "," + download : "")}[v]\" -map \"[v]\" ";
        }

        /// <summary>NVIDIA and AMD encoders take captured frames straight from the GPU; the others need them copied out.</summary>
        static string Download(string vendor) =>
            vendor == "sw" ? "hwdownload,format=bgra,format=yuv420p" : vendor == "qsv" || vendor == "mf" ? "hwdownload,format=bgra,format=nv12" : "";

        /// <summary>
        /// The encoder's own number for a quality setting. Ours is the familiar 0-51 scale of H.264 / HEVC; AV1 encoders
        /// count differently (NVIDIA 0-63, AMD 0-255), so passing it straight through asked for far more quality than
        /// anyone can see and made AV1 files huge.
        /// </summary>
        public static int NativeQuality(int quality, VideoCodec codec, string vendor)
        {
            if (codec != VideoCodec.AV1) return quality;
            if (vendor == "nvenc") return (int)System.Math.Round(quality * 63 / 51.0);
            if (vendor == "amf") return quality * 5;
            return quality;
        }

        public static string Video(VideoQuality q, VideoCodec codec, string vendor, bool dda, int adapter, int gop)
        {
            var sb = new StringBuilder();
            int b = q.BitrateMbps, s = (int)q.Speed, cq = NativeQuality(q.Quality, codec, vendor);

            // Frame format: GPU encoders take Desktop-Duplication frames directly; others need a download.
            if (!dda) sb.Append(vendor == "qsv" || vendor == "mf" ? "-pix_fmt nv12 " : "-pix_fmt yuv420p ");
            else if (adapter == 0 && Download(vendor).Length > 0) sb.Append("-vf " + Download(vendor) + " ");   // else it's in Input's filter

            sb.Append($"-c:v {Name(codec, vendor)} ");
            switch (vendor)
            {
                case "nvenc":
                    sb.Append(new[] { "-preset p2 ", "-preset p4 ", "-preset p6 " }[s]);
                    if (q.Rate == RateMode.Quality) sb.Append($"-rc vbr -cq {cq} -b:v 0 ");
                    else if (q.Rate == RateMode.VBR) sb.Append($"-rc vbr -b:v {b}M -maxrate {b * 3 / 2}M -bufsize {b * 2}M ");
                    else sb.Append($"-rc cbr -b:v {b}M -maxrate {b}M -bufsize {b * 2}M ");
                    break;
                case "amf":
                    sb.Append(new[] { "-quality speed ", "-quality balanced ", "-quality quality " }[s]);
                    if (q.Rate == RateMode.Quality) sb.Append($"-rc cqp -qp_i {cq} -qp_p {NativeQuality(q.Quality + 2, codec, vendor)} ");
                    else if (q.Rate == RateMode.VBR) sb.Append($"-rc vbr_peak -b:v {b}M -maxrate {b * 3 / 2}M ");
                    else sb.Append($"-rc cbr -b:v {b}M ");
                    break;
                case "qsv":
                    sb.Append(new[] { "-preset veryfast ", "-preset medium ", "-preset slower " }[s]);
                    if (q.Rate == RateMode.Quality) sb.Append($"-global_quality {q.Quality} ");
                    else if (q.Rate == RateMode.VBR) sb.Append($"-b:v {b}M -maxrate {b * 3 / 2}M ");
                    else sb.Append($"-b:v {b}M -maxrate {b}M -bufsize {b * 2}M ");
                    break;
                case "mf":
                    sb.Append("-hw_encoding 1 ");   // only a real GPU encoder; the CPU is better served by x264 below
                    if (q.Rate == RateMode.Quality) sb.Append($"-rate_control quality -quality {System.Math.Max(1, System.Math.Min(100, 120 - 2 * q.Quality))} ");   // 0-100, higher = better
                    else sb.Append($"-rate_control {(q.Rate == RateMode.VBR ? "pc_vbr" : "cbr")} -b:v {b}M ");
                    break;
                default: // libx264 / libx265, kept fast enough for realtime
                    sb.Append(new[] { "-preset ultrafast ", "-preset superfast ", "-preset veryfast " }[s]);
                    if (q.Rate == RateMode.Quality) sb.Append($"-crf {q.Quality} ");
                    else if (q.Rate == RateMode.VBR) sb.Append($"-b:v {b}M -maxrate {b * 3 / 2}M -bufsize {b * 2}M ");
                    else sb.Append($"-b:v {b}M -minrate {b}M -maxrate {b}M -bufsize {b * 2}M ");
                    break;
            }
            sb.Append($"-g {gop} ");
            if (codec == VideoCodec.HEVC) sb.Append("-tag:v hvc1 ");
            return sb.ToString();
        }
    }
}
