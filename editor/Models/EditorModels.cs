using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SoloEditor.Models
{
    public class TimeRange
    {
        public double Start { get; set; }
        public double End { get; set; }
        public double Duration { get { return Math.Max(0.0, End - Start); } }
    }

    public class TimelineSlice
    {
        public double SourceStart { get; set; }
        public double SourceEnd { get; set; }
        public double Speed { get; set; }
        public double OutputStart { get; set; }
        public double OutputEnd { get; set; }
        public double SourceDuration { get { return Math.Max(0.0, SourceEnd - SourceStart); } }
        public double OutputDuration { get { return Math.Max(0.0, OutputEnd - OutputStart); } }
    }

    public class CutSegment
    {
        public string Id { get; set; }
        public double StartSec { get; set; }
        public double EndSec { get; set; }
        public CutSegment() { Id = Guid.NewGuid().ToString("N").Substring(0, 8); }
        public string DisplayLabel
        {
            get { return string.Format("Cut {0} -> {1}", TimeFormat.FormatShort(StartSec), TimeFormat.FormatShort(EndSec)); }
        }
    }

    public class SpeedSegment
    {
        public string Id { get; set; }
        public double StartSec { get; set; }
        public double EndSec { get; set; }
        public double Speed { get; set; }
        public SpeedSegment() { Id = Guid.NewGuid().ToString("N").Substring(0, 8); Speed = 2.0; }
        public string DisplayLabel
        {
            get { return string.Format("{0:0.##}x ({1} -> {2})", Speed, TimeFormat.FormatShort(StartSec), TimeFormat.FormatShort(EndSec)); }
        }
    }

    public class TextOverlay
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string FontFamily { get; set; }
        public double FontSize { get; set; }
        public string ColorHex { get; set; }
        public string OutlineColorHex { get; set; }
        public double OutlineSize { get; set; }
        public string BgColorHex { get; set; }
        public double BgOpacity { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public double XNorm { get; set; }
        public double YNorm { get; set; }
        public double WidthNorm { get; set; }
        public double HeightNorm { get; set; }
        public double StartSec { get; set; }
        public double EndSec { get; set; }

        public TextOverlay()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            Text = "Sample Text";
            FontFamily = "Segoe UI";
            FontSize = 48;
            ColorHex = "#FFFFFF";
            OutlineColorHex = "#000000";
            OutlineSize = 3;
            BgColorHex = "#000000";
            BgOpacity = 0.0;
            Bold = true;
            XNorm = 0.30;
            YNorm = 0.72;
            WidthNorm = 0.40;
            HeightNorm = 0.14;
        }

        public string DisplayLabel
        {
            get
            {
                string preview = string.IsNullOrEmpty(Text) ? "(Empty)" : Text.Replace("\r", " ").Replace("\n", " ");
                if (preview.Length > 20) preview = preview.Substring(0, 20) + "...";
                return string.Format("\"{0}\" ({1} - {2})", preview, TimeFormat.FormatShort(StartSec), TimeFormat.FormatShort(EndSec));
            }
        }
    }

    public class ImageOverlay
    {
        public string Id { get; set; }
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public double XNorm { get; set; }
        public double YNorm { get; set; }
        public double WidthNorm { get; set; }
        public double HeightNorm { get; set; }
        public double Opacity { get; set; }
        public double StartSec { get; set; }
        public double EndSec { get; set; }

        public ImageOverlay()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            XNorm = 0.05;
            YNorm = 0.05;
            WidthNorm = 0.22;
            HeightNorm = 0.22;
            Opacity = 1.0;
        }

        public string DisplayLabel
        {
            get { return string.Format("{0} ({1} - {2})", FileName ?? "Image", TimeFormat.FormatShort(StartSec), TimeFormat.FormatShort(EndSec)); }
        }
    }

    public class BlurBox
    {
        public string Id { get; set; }
        public double XNorm { get; set; }
        public double YNorm { get; set; }
        public double WidthNorm { get; set; }
        public double HeightNorm { get; set; }
        public int Strength { get; set; }
        public double StartSec { get; set; }
        public double EndSec { get; set; }

        public BlurBox()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            XNorm = 0.35;
            YNorm = 0.35;
            WidthNorm = 0.25;
            HeightNorm = 0.15;
            Strength = 18;
        }

        public string DisplayLabel
        {
            get { return string.Format("Blur x{0} ({1} - {2})", Strength, TimeFormat.FormatShort(StartSec), TimeFormat.FormatShort(EndSec)); }
        }
    }

    public class AudioMuteRange
    {
        public string Id { get; set; }
        public int TargetTrackIndex { get; set; } // -1 = all tracks
        public string TrackLabel { get; set; }
        public double StartSec { get; set; }
        public double EndSec { get; set; }

        public AudioMuteRange()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            TargetTrackIndex = -1;
            TrackLabel = "All Tracks";
        }

        public string DisplayLabel
        {
            get { return string.Format("Mute [{0}] ({1} -> {2})", TrackLabel, TimeFormat.FormatShort(StartSec), TimeFormat.FormatShort(EndSec)); }
        }
    }

    public class AudioTrackInfo
    {
        public int AudioOrderIndex { get; set; } // 0, 1, 2... (for 0:a:index)
        public int GlobalStreamIndex { get; set; }
        public int MpvTrackId { get; set; }
        public string Title { get; set; }
        public string Language { get; set; }
        public string Codec { get; set; }
        public int BitrateKbps { get; set; }
        public int Channels { get; set; }
        public bool Included { get; set; }
        public double Volume { get; set; } // 0.0 .. 2.0
        public float[] WaveformPeaks { get; set; }

        public AudioTrackInfo()
        {
            Included = true;
            Volume = 1.0;
        }

        public string DisplayName
        {
            get
            {
                string name = !string.IsNullOrWhiteSpace(Title) ? Title : string.Format("Track {0}", AudioOrderIndex + 1);
                string codecInfo = string.IsNullOrEmpty(Codec) ? "" : Codec.ToUpperInvariant();
                string br = BitrateKbps > 0 ? string.Format(" {0}k", BitrateKbps) : "";
                return string.Format("#{0}: {1} [{2}{3}]", AudioOrderIndex + 1, name, codecInfo, br);
            }
        }
    }

    public class CropSettings
    {
        public bool Enabled { get; set; }
        public double XNorm { get; set; }
        public double YNorm { get; set; }
        public double WidthNorm { get; set; }
        public double HeightNorm { get; set; }
        public int RotationDeg { get; set; } // 0, 90, 180, 270
        public bool FlipH { get; set; }
        public bool FlipV { get; set; }

        public CropSettings()
        {
            XNorm = 0.1;
            YNorm = 0.1;
            WidthNorm = 0.8;
            HeightNorm = 0.8;
        }
    }

    public class ColorSettings
    {
        public double Brightness { get; set; } // -0.5 .. 0.5 (default 0)
        public double Contrast { get; set; }   // 0.5 .. 2.0 (default 1)
        public double Saturation { get; set; } // 0.0 .. 2.5 (default 1)
        public double FadeInSec { get; set; }
        public double FadeOutSec { get; set; }

        public ColorSettings()
        {
            Brightness = 0.0;
            Contrast = 1.0;
            Saturation = 1.0;
        }
    }

    public class MediaInfo
    {
        public string FilePath { get; set; }
        public double DurationSec { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double Fps { get; set; }
        public string VideoCodec { get; set; }
        public int VideoBitrateKbps { get; set; }
        public int TotalBitrateKbps { get; set; }
        public long FileSizeBytes { get; set; }
        public bool HasVideo { get; set; }
        public int SubtitleCount { get; set; }
        public List<AudioTrackInfo> AudioTracks { get; set; }

        public MediaInfo()
        {
            AudioTracks = new List<AudioTrackInfo>();
            Fps = 30.0;
            Width = 1920;
            Height = 1080;
            HasVideo = true;
        }
    }

    public enum ExportMode
    {
        Auto,
        LosslessCopy,
        Reencode
    }

    public enum VideoQualityMode
    {
        Bitrate,
        CRF,
        TargetSizeMB
    }

    public enum AudioExportMode
    {
        KeepSeparateTracks,
        MixdownSingleTrack
    }

    public enum AudioCodecMode
    {
        AutoCopyOrAac,
        AAC,
        Opus,
        MP3,
        FLAC,
        Copy
    }

    public class ExportSettings
    {
        public string OutputPath { get; set; }
        public string Format { get; set; } // mp4, mkv, mov, webm, gif
        public ExportMode Mode { get; set; }
        public VideoQualityMode VideoQualityMode { get; set; }
        public int VideoBitrateKbps { get; set; }
        public int VideoCrf { get; set; }
        public double TargetSizeMB { get; set; }
        public string Encoder { get; set; } // auto, h264_nvenc, h264_amf, h264_qsv, libx264, libx265
        public int ScaleHeight { get; set; } // 0 = original
        public int TargetFps { get; set; }   // 0 = original
        public AudioExportMode AudioExportMode { get; set; }
        public AudioCodecMode AudioCodecMode { get; set; }
        public int AudioBitrateKbps { get; set; }

        public ExportSettings()
        {
            Format = "mp4";
            Mode = ExportMode.Auto;
            VideoQualityMode = VideoQualityMode.Bitrate;
            VideoBitrateKbps = 6000;
            VideoCrf = 21;
            TargetSizeMB = 25.0;
            Encoder = "auto";
            ScaleHeight = 0;
            TargetFps = 0;
            AudioExportMode = AudioExportMode.KeepSeparateTracks;
            AudioCodecMode = AudioCodecMode.AutoCopyOrAac;
            AudioBitrateKbps = 192;
        }
    }

    public class EditorProject
    {
        public MediaInfo Source { get; set; }
        public double TrimStartSec { get; set; }
        public double TrimEndSec { get; set; }
        public double GlobalSpeed { get; set; }
        public List<CutSegment> Cuts { get; set; }
        public List<SpeedSegment> SpeedZones { get; set; }
        public List<TextOverlay> Texts { get; set; }
        public List<ImageOverlay> Images { get; set; }
        public List<BlurBox> Blurs { get; set; }
        public List<AudioMuteRange> AudioMutes { get; set; }
        public CropSettings Crop { get; set; }
        public ColorSettings Color { get; set; }

        public EditorProject(MediaInfo source)
        {
            Source = source;
            TrimStartSec = 0.0;
            TrimEndSec = source != null ? source.DurationSec : 0.0;
            GlobalSpeed = 1.0;
            Cuts = new List<CutSegment>();
            SpeedZones = new List<SpeedSegment>();
            Texts = new List<TextOverlay>();
            Images = new List<ImageOverlay>();
            Blurs = new List<BlurBox>();
            AudioMutes = new List<AudioMuteRange>();
            Crop = new CropSettings();
            Color = new ColorSettings();
        }

        public List<TimeRange> ComputeKeptRanges()
        {
            double start = Math.Max(0.0, TrimStartSec);
            double end = Math.Min(Source.DurationSec, TrimEndSec);
            if (end <= start + 0.02) return new List<TimeRange>();

            var validCuts = Cuts
                .Select(c => new TimeRange { Start = Math.Max(start, c.StartSec), End = Math.Min(end, c.EndSec) })
                .Where(c => c.End > c.Start + 0.02)
                .OrderBy(c => c.Start)
                .ToList();

            // Merge overlapping cuts
            var merged = new List<TimeRange>();
            foreach (var c in validCuts)
            {
                if (merged.Count == 0 || c.Start > merged[merged.Count - 1].End)
                {
                    merged.Add(new TimeRange { Start = c.Start, End = c.End });
                }
                else
                {
                    merged[merged.Count - 1].End = Math.Max(merged[merged.Count - 1].End, c.End);
                }
            }

            var kept = new List<TimeRange>();
            double cursor = start;
            foreach (var cut in merged)
            {
                if (cut.Start > cursor + 0.02)
                {
                    kept.Add(new TimeRange { Start = cursor, End = cut.Start });
                }
                cursor = Math.Max(cursor, cut.End);
            }
            if (end > cursor + 0.02)
            {
                kept.Add(new TimeRange { Start = cursor, End = end });
            }
            return kept;
        }

        public List<TimelineSlice> BuildTimelineSlices()
        {
            var kept = ComputeKeptRanges();
            var slices = new List<TimelineSlice>();
            double outCursor = 0.0;

            foreach (var range in kept)
            {
                var points = new SortedSet<double>();
                points.Add(range.Start);
                points.Add(range.End);

                foreach (var sz in SpeedZones)
                {
                    if (sz.EndSec > range.Start + 0.01 && sz.StartSec < range.End - 0.01)
                    {
                        points.Add(Math.Max(range.Start, sz.StartSec));
                        points.Add(Math.Min(range.End, sz.EndSec));
                    }
                }

                var ptList = points.ToList();
                for (int i = 0; i < ptList.Count - 1; i++)
                {
                    double a = ptList[i];
                    double b = ptList[i + 1];
                    if (b - a <= 0.02) continue;

                    double mid = (a + b) * 0.5;
                    double spd = GlobalSpeed;
                    foreach (var sz in SpeedZones)
                    {
                        if (mid >= sz.StartSec && mid <= sz.EndSec)
                        {
                            spd = sz.Speed;
                            break;
                        }
                    }
                    if (spd < 0.25) spd = 0.25;
                    if (spd > 4.0) spd = 4.0;

                    double outDur = (b - a) / spd;
                    slices.Add(new TimelineSlice
                    {
                        SourceStart = a,
                        SourceEnd = b,
                        Speed = spd,
                        OutputStart = outCursor,
                        OutputEnd = outCursor + outDur
                    });
                    outCursor += outDur;
                }
            }

            return slices;
        }

        public double ComputeTotalOutputDuration()
        {
            var slices = BuildTimelineSlices();
            return slices.Count > 0 ? slices[slices.Count - 1].OutputEnd : 0.0;
        }

        public static List<TimeRange> MapSourceRangeToOutputIntervals(double srcStart, double srcEnd, List<TimelineSlice> slices)
        {
            var result = new List<TimeRange>();
            if (srcEnd <= srcStart) return result;

            foreach (var sl in slices)
            {
                double a = Math.Max(srcStart, sl.SourceStart);
                double b = Math.Min(srcEnd, sl.SourceEnd);
                if (b > a + 0.01)
                {
                    double outA = sl.OutputStart + (a - sl.SourceStart) / sl.Speed;
                    double outB = sl.OutputStart + (b - sl.SourceStart) / sl.Speed;
                    if (result.Count > 0 && Math.Abs(outA - result[result.Count - 1].End) < 0.02)
                    {
                        result[result.Count - 1].End = outB;
                    }
                    else
                    {
                        result.Add(new TimeRange { Start = outA, End = outB });
                    }
                }
            }
            return result;
        }

        public bool RequiresReencode(ExportSettings export)
        {
            if (export.Mode == ExportMode.Reencode) return true;
            if (export.Format == "gif" || export.Format == "webm") return true;
            if (Texts.Count > 0 || Images.Count > 0 || Blurs.Count > 0) return true;
            if (Math.Abs(GlobalSpeed - 1.0) > 0.001 || SpeedZones.Count > 0) return true;
            if (Crop.Enabled || Crop.RotationDeg != 0 || Crop.FlipH || Crop.FlipV) return true;
            if (Math.Abs(Color.Brightness) > 0.001 || Math.Abs(Color.Contrast - 1.0) > 0.001 ||
                Math.Abs(Color.Saturation - 1.0) > 0.001 || Color.FadeInSec > 0.01 || Color.FadeOutSec > 0.01) return true;
            if (export.ScaleHeight > 0 || export.TargetFps > 0) return true;
            if (export.VideoQualityMode != VideoQualityMode.Bitrate ||
                (Source.VideoBitrateKbps > 0 && Math.Abs(export.VideoBitrateKbps - Source.VideoBitrateKbps) > 100))
            {
                if (export.Mode == ExportMode.Auto && export.VideoQualityMode == VideoQualityMode.TargetSizeMB) return true;
                if (export.Mode == ExportMode.Auto && export.VideoQualityMode == VideoQualityMode.CRF) return true;
                if (export.Mode == ExportMode.Auto && Source.VideoBitrateKbps > 0 && export.VideoBitrateKbps != Source.VideoBitrateKbps) return true;
            }
            if (AudioMutes.Count > 0) return true;
            if (export.AudioExportMode == AudioExportMode.MixdownSingleTrack) return true;
            foreach (var tr in Source.AudioTracks)
            {
                if (tr.Included && Math.Abs(tr.Volume - 1.0) > 0.01) return true;
            }
            return false;
        }
    }

    public static class TimeFormat
    {
        public static string FormatFull(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            TimeSpan ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1)
                return string.Format("{0:00}:{1:00}:{2:00}.{3:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds, ts.Milliseconds / 10);
            return string.Format("{0:00}:{1:00}.{2:00}", ts.Minutes, ts.Seconds, ts.Milliseconds / 10);
        }

        public static string FormatShort(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            TimeSpan ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1)
                return string.Format("{0:0}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            return string.Format("{0:00}:{1:00}", ts.Minutes, ts.Seconds);
        }

        public static string Invariant(double val)
        {
            return val.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
