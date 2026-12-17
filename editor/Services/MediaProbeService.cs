using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SoloEditor.Models;

namespace SoloEditor.Services
{
    public static class MediaProbeService
    {
        private static readonly HashSet<string> GenericHandlers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SoundHandler",
            "Core Media Audio",
            "GPAC ISO Audio Handler",
            "Bento4 Sound Handler",
            "ISO Media file produced by Google Inc.",
            "VideoHandler",
            "Mainconcept MP4 Sound Media Handler"
        };

        public static bool IsGenericAudioHandler(string name)
        {
            return string.IsNullOrWhiteSpace(name) || GenericHandlers.Contains(name.Trim());
        }

        public static string FindToolPath(string exeName)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string local = Path.Combine(baseDir, exeName);
            if (File.Exists(local)) return local;

            string parent = Directory.GetParent(baseDir.TrimEnd('\\')) != null
                ? Directory.GetParent(baseDir.TrimEnd('\\')).FullName
                : baseDir;
            string parentLocal = Path.Combine(parent, exeName);
            if (File.Exists(parentLocal)) return parentLocal;

            return exeName; // fallback to PATH
        }

        public static MediaInfo Probe(string filePath)
        {
            var info = new MediaInfo { FilePath = filePath, HasVideo = false };
            if (File.Exists(filePath))
            {
                info.FileSizeBytes = new FileInfo(filePath).Length;
            }

            string ffmpeg = FindToolPath("ffmpeg.exe");
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = string.Format("-hide_banner -i \"{0}\"", filePath),
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardErrorEncoding = Encoding.UTF8
            };

            string stderr = "";
            using (var proc = Process.Start(psi))
            {
                stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(10000);
            }

            ParseFfmpegProbeOutput(stderr, info);
            return info;
        }

        private static void ParseFfmpegProbeOutput(string stderr, MediaInfo info)
        {
            if (string.IsNullOrEmpty(stderr)) return;

            // Duration: 00:05:12.34, start: 0.000000, bitrate: 12345 kb/s
            var durMatch = Regex.Match(stderr, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)(?:,.*?bitrate:\s*(\d+)\s*kb/s)?");
            if (durMatch.Success)
            {
                int h = int.Parse(durMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                int m = int.Parse(durMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                double s = double.Parse(durMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                info.DurationSec = h * 3600 + m * 60 + s;
                if (durMatch.Groups[4].Success)
                {
                    info.TotalBitrateKbps = int.Parse(durMatch.Groups[4].Value, CultureInfo.InvariantCulture);
                }
            }

            string[] lines = stderr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string currentStreamKind = null;
            AudioTrackInfo currentAudio = null;
            bool inMetadata = false;
            string pendingHandlerName = null;
            int audioOrder = 0;

            foreach (string rawLine in lines)
            {
                string line = rawLine;
                // Stream #0:0[0x1](und): Video: h264 ...
                var streamMatch = Regex.Match(line, @"^\s*Stream\s+#0:(\d+)(?:\[[^\]]*\])?(?:\(([^)]+)\))?:\s*(Video|Audio|Subtitle):\s*(.+)$");
                if (streamMatch.Success)
                {
                    if (currentAudio != null && string.IsNullOrWhiteSpace(currentAudio.Title) && !string.IsNullOrWhiteSpace(pendingHandlerName))
                    {
                        if (!GenericHandlers.Contains(pendingHandlerName.Trim()))
                            currentAudio.Title = pendingHandlerName.Trim();
                    }

                    int globalIdx = int.Parse(streamMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                    string lang = streamMatch.Groups[2].Success ? streamMatch.Groups[2].Value : "";
                    string kind = streamMatch.Groups[3].Value;
                    string details = streamMatch.Groups[4].Value;

                    currentStreamKind = kind;
                    currentAudio = null;
                    pendingHandlerName = null;
                    inMetadata = false;

                    if (kind == "Video")
                    {
                        info.HasVideo = true;
                        var vCodecMatch = Regex.Match(details, @"^([a-zA-Z0-9_]+)");
                        if (vCodecMatch.Success) info.VideoCodec = vCodecMatch.Groups[1].Value;

                        var resMatch = Regex.Match(details, @",\s*(\d{2,5})x(\d{2,5})");
                        if (resMatch.Success)
                        {
                            info.Width = int.Parse(resMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                            info.Height = int.Parse(resMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                        }

                        var fpsMatch = Regex.Match(details, @",\s*(\d+(?:\.\d+)?)\s*fps");
                        if (fpsMatch.Success)
                        {
                            info.Fps = double.Parse(fpsMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                        }

                        var vbrMatch = Regex.Match(details, @",\s*(\d+)\s*kb/s");
                        if (vbrMatch.Success)
                        {
                            info.VideoBitrateKbps = int.Parse(vbrMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                        }
                    }
                    else if (kind == "Audio")
                    {
                        var tr = new AudioTrackInfo
                        {
                            AudioOrderIndex = audioOrder++,
                            GlobalStreamIndex = globalIdx,
                            Language = lang
                        };

                        var aCodecMatch = Regex.Match(details, @"^([a-zA-Z0-9_]+)");
                        if (aCodecMatch.Success) tr.Codec = aCodecMatch.Groups[1].Value;

                        var abrMatch = Regex.Match(details, @",\s*(\d+)\s*kb/s");
                        if (abrMatch.Success) tr.BitrateKbps = int.Parse(abrMatch.Groups[1].Value, CultureInfo.InvariantCulture);

                        if (details.IndexOf("stereo", StringComparison.OrdinalIgnoreCase) >= 0) tr.Channels = 2;
                        else if (details.IndexOf("mono", StringComparison.OrdinalIgnoreCase) >= 0) tr.Channels = 1;
                        else if (details.IndexOf("5.1", StringComparison.OrdinalIgnoreCase) >= 0) tr.Channels = 6;
                        else if (details.IndexOf("7.1", StringComparison.OrdinalIgnoreCase) >= 0) tr.Channels = 8;
                        else tr.Channels = 2;

                        info.AudioTracks.Add(tr);
                        currentAudio = tr;
                    }
                    else if (kind == "Subtitle")
                    {
                        info.SubtitleCount++;
                    }
                    continue;
                }

                if (currentStreamKind == "Audio" && currentAudio != null)
                {
                    if (Regex.IsMatch(line, @"^\s*Metadata:\s*$"))
                    {
                        inMetadata = true;
                        continue;
                    }

                    if (inMetadata)
                    {
                        var metaMatch = Regex.Match(line, @"^\s*([A-Za-z0-9_\-]+)\s*:\s*(.*)$");
                        if (metaMatch.Success)
                        {
                            string key = metaMatch.Groups[1].Value.Trim().ToLowerInvariant();
                            string val = metaMatch.Groups[2].Value.Trim();
                            if (key == "title" && !string.IsNullOrEmpty(val))
                            {
                                currentAudio.Title = val;
                            }
                            else if ((key == "name" || key == "track_name" || key == "trackname") &&
                                !string.IsNullOrEmpty(val) && string.IsNullOrWhiteSpace(currentAudio.Title))
                            {
                                currentAudio.Title = val;
                            }
                            else if (key == "handler_name" && !string.IsNullOrEmpty(val))
                            {
                                pendingHandlerName = val;
                            }
                        }
                        else if (!line.StartsWith("      "))
                        {
                            inMetadata = false;
                        }
                    }
                }
            }

            if (currentAudio != null && string.IsNullOrWhiteSpace(currentAudio.Title) && !string.IsNullOrWhiteSpace(pendingHandlerName))
            {
                if (!GenericHandlers.Contains(pendingHandlerName.Trim()))
                    currentAudio.Title = pendingHandlerName.Trim();
            }

            // Estimate video bitrate if missing
            if (info.VideoBitrateKbps <= 0 && info.DurationSec > 0 && info.FileSizeBytes > 0)
            {
                int totalKbps = info.TotalBitrateKbps > 0
                    ? info.TotalBitrateKbps
                    : (int)((info.FileSizeBytes * 8.0) / 1000.0 / info.DurationSec);
                int sumAudio = 0;
                foreach (var a in info.AudioTracks) sumAudio += (a.BitrateKbps > 0 ? a.BitrateKbps : 160);
                info.VideoBitrateKbps = Math.Max(300, totalKbps - sumAudio);
            }
        }

        public static List<string> DetectAvailableH264Encoders()
        {
            string ffmpeg = FindToolPath("ffmpeg.exe");
            string[] candidates = new[] { "h264_nvenc", "hevc_nvenc", "h264_amf", "hevc_amf", "h264_qsv", "hevc_qsv" };
            var results = new string[candidates.Length];

            System.Threading.Tasks.Parallel.For(0, candidates.Length, i =>
            {
                string enc = candidates[i];
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        Arguments = string.Format("-hide_banner -loglevel error -f lavfi -i color=c=black:s=256x256:d=0.1 -c:v {0} -f null -", enc),
                        UseShellExecute = false,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    using (var p = Process.Start(psi))
                    {
                        if (p.WaitForExit(4000) && p.ExitCode == 0)
                            results[i] = enc;
                    }
                }
                catch { }
            });

            var available = new List<string>();
            foreach (var r in results)
            {
                if (!string.IsNullOrEmpty(r)) available.Add(r);
            }
            available.Add("libx264");
            available.Add("libx265");
            return available;
        }
    }
}
