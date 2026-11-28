using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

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
        public string ClipId { get; set; }
        public string SourceFilePath { get; set; }
        public double SourceStart { get; set; }
        public double SourceEnd { get; set; }
        public double Speed { get; set; }
        public double ScalePercent { get; set; }
        public double OutputStart { get; set; }
        public double OutputEnd { get; set; }
        public double SourceDuration { get { return Math.Max(0.0, SourceEnd - SourceStart); } }
        public double OutputDuration { get { return Math.Max(0.0, OutputEnd - OutputStart); } }
    }

    public class VideoClipItem
    {
        public string Id { get; set; }
        public string SourceFilePath { get; set; }
        public float[] WaveformPeaks { get; set; }
        public double SourceStart { get; set; }
        public double SourceEnd { get; set; }
        public double Speed { get; set; }
        public double ScalePercent { get; set; }
        public double TimelineStart { get; set; }
        public double TimelineEnd
        {
            get { return TimelineStart + TimelineDuration; }
            set { }
        }

        public VideoClipItem()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            Speed = 1.0;
            ScalePercent = 100.0;
        }

        public double SourceDuration { get { return Math.Max(0.0, SourceEnd - SourceStart); } }
        public double TimelineDuration { get { return SourceDuration / Math.Max(0.25, Speed); } }

        public string DisplayLabel
        {
            get
            {
                string fn = !string.IsNullOrEmpty(SourceFilePath) ? System.IO.Path.GetFileName(SourceFilePath) : "Clip";
                return string.Format("{0} [{1}->{2} @ {3}] {4:0.##}x ({5})",
                    fn,
                    TimeFormat.FormatShort(SourceStart),
                    TimeFormat.FormatShort(SourceEnd),
                    TimeFormat.FormatShort(TimelineStart),
                    Speed,
                    TimeFormat.FormatShort(TimelineDuration));
            }
        }
    }

    public class AudioClipItem
    {
        public string Id { get; set; }
        public string SourceFilePath { get; set; }
        public float[] WaveformPeaks { get; set; }
        public int AudioOrderIndex { get; set; }
        public double SourceStart { get; set; }
        public double SourceEnd { get; set; }
        public double Speed { get; set; }
        public double TimelineStart { get; set; }
        public double TimelineEnd
        {
            get { return TimelineStart + TimelineDuration; }
            set { }
        }

        public AudioClipItem()
        {
            Id = "A" + Guid.NewGuid().ToString("N").Substring(0, 7);
            Speed = 1.0;
        }

        public double SourceDuration { get { return Math.Max(0.0, SourceEnd - SourceStart); } }
        public double TimelineDuration { get { return SourceDuration / Math.Max(0.25, Speed); } }
    }

    public class ProjectBinAsset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; } // "Video", "Composition", "Image", "Audio"
        public string FilePath { get; set; }
        public string Details { get; set; }

        public ProjectBinAsset()
        {
            Id = "BIN_" + Guid.NewGuid().ToString("N").Substring(0, 8);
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
        public int AudioOrderIndex { get; set; }
        public int GlobalStreamIndex { get; set; }
        public int MpvTrackId { get; set; }
        public string Title { get; set; }
        public string Language { get; set; }
        public string Codec { get; set; }
        public int BitrateKbps { get; set; }
        public int Channels { get; set; }
        public bool Included { get; set; }
        public double Volume { get; set; }
        public float[] WaveformPeaks { get; set; }
        public List<AudioClipItem> Clips { get; set; }

        public AudioTrackInfo()
        {
            Included = true;
            Volume = 1.0;
            Clips = new List<AudioClipItem>();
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
        public int RotationDeg { get; set; }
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
        public double Brightness { get; set; }
        public double Contrast { get; set; }
        public double Saturation { get; set; }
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
        public string Format { get; set; }
        public ExportMode Mode { get; set; }
        public VideoQualityMode VideoQualityMode { get; set; }
        public int VideoBitrateKbps { get; set; }
        public int VideoCrf { get; set; }
        public double TargetSizeMB { get; set; }
        public string Encoder { get; set; }
        public int ScaleHeight { get; set; }
        public int TargetFps { get; set; }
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

    public class ProjectStateSnapshot
    {
        public List<VideoClipItem> Clips { get; set; }
        public List<TextOverlay> Texts { get; set; }
        public List<ImageOverlay> Images { get; set; }
        public List<BlurBox> Blurs { get; set; }
        public List<AudioMuteRange> AudioMutes { get; set; }
        public CropSettings Crop { get; set; }
        public ColorSettings Color { get; set; }
        public List<bool> TrackIncluded { get; set; }
        public List<double> TrackVolumes { get; set; }
        public List<string> TrackTitles { get; set; }
        public List<List<AudioClipItem>> AudioClipsPerTrack { get; set; }
    }

    public class EditorProject
    {
        public MediaInfo Source { get; set; }
        public List<VideoClipItem> Clips { get; set; }
        public List<ProjectBinAsset> BinAssets { get; set; }
        public List<TextOverlay> Texts { get; set; }
        public List<ImageOverlay> Images { get; set; }
        public List<BlurBox> Blurs { get; set; }
        public List<AudioMuteRange> AudioMutes { get; set; }
        public CropSettings Crop { get; set; }
        public ColorSettings Color { get; set; }

        public EditorProject(MediaInfo source)
        {
            Source = source;
            Clips = new List<VideoClipItem>();
            BinAssets = new List<ProjectBinAsset>();
            if (source != null && source.DurationSec > 0.02)
            {
                Clips.Add(new VideoClipItem
                {
                    SourceStart = 0.0,
                    SourceEnd = source.DurationSec,
                    TimelineStart = 0.0,
                    Speed = 1.0,
                    ScalePercent = 100.0
                });
                foreach (var tr in source.AudioTracks)
                {
                    tr.Clips = new List<AudioClipItem>
                    {
                        new AudioClipItem
                        {
                            AudioOrderIndex = tr.AudioOrderIndex,
                            SourceStart = 0.0,
                            SourceEnd = source.DurationSec,
                            TimelineStart = 0.0,
                            Speed = 1.0
                        }
                    };
                }
                RebuildDefaultBinAssets();
            }
            Texts = new List<TextOverlay>();
            Images = new List<ImageOverlay>();
            Blurs = new List<BlurBox>();
            AudioMutes = new List<AudioMuteRange>();
            Crop = new CropSettings();
            Color = new ColorSettings();
            RecalculateClipLayout();
        }

        public void RebuildDefaultBinAssets()
        {
            BinAssets.Clear();
            if (Source == null) return;
            string fname = !string.IsNullOrEmpty(Source.FilePath)
                ? System.IO.Path.GetFileName(Source.FilePath) : "Source Video";
            BinAssets.Add(new ProjectBinAsset
            {
                Name = fname,
                Kind = "Video",
                FilePath = Source.FilePath,
                Details = string.Format("{0}x{1} • {2}", Source.Width, Source.Height, TimeFormat.FormatShort(Source.DurationSec))
            });
            BinAssets.Add(new ProjectBinAsset
            {
                Name = "Comp 1 (" + fname + ")",
                Kind = "Composition",
                FilePath = Source.FilePath,
                Details = string.Format("{0:0.#} fps", Source.Fps)
            });
            foreach (var tr in Source.AudioTracks)
            {
                BinAssets.Add(new ProjectBinAsset
                {
                    Name = string.IsNullOrWhiteSpace(tr.Title) ? ("Audio " + (tr.AudioOrderIndex + 1)) : tr.Title,
                    Kind = "Audio",
                    FilePath = Source.FilePath,
                    Details = string.Format("{0} {1}k", (tr.Codec ?? "").ToUpperInvariant(), tr.BitrateKbps)
                });
            }
        }

        public void RecalculateClipLayout()
        {
            Clips.Sort((a, b) => a.TimelineStart.CompareTo(b.TimelineStart));
            double prevEnd = 0.0;
            foreach (var c in Clips)
            {
                if (c.Speed < 0.25) c.Speed = 0.25;
                if (c.Speed > 4.0) c.Speed = 4.0;
                if (c.ScalePercent < 100.0) c.ScalePercent = 100.0;
                if (c.ScalePercent > 250.0) c.ScalePercent = 250.0;
                if (c.TimelineStart < 0.0) c.TimelineStart = 0.0;
                if (c.TimelineStart < prevEnd - 0.001) c.TimelineStart = prevEnd;
                prevEnd = c.TimelineEnd;
            }
            if (Source != null)
            {
                foreach (var tr in Source.AudioTracks)
                {
                    if (tr.Clips == null) tr.Clips = new List<AudioClipItem>();
                    RecalculateAudioTrackLayout(tr);
                }
            }
        }

        public void RecalculateAudioTrackLayout(AudioTrackInfo tr)
        {
            if (tr == null || tr.Clips == null) return;
            tr.Clips.Sort((a, b) => a.TimelineStart.CompareTo(b.TimelineStart));
            double prevEnd = 0.0;
            foreach (var ac in tr.Clips)
            {
                if (ac.Speed < 0.25) ac.Speed = 0.25;
                if (ac.Speed > 4.0) ac.Speed = 4.0;
                if (ac.TimelineStart < 0.0) ac.TimelineStart = 0.0;
                if (ac.TimelineStart < prevEnd - 0.001) ac.TimelineStart = prevEnd;
                prevEnd = ac.TimelineEnd;
            }
        }

        public double ComputeTotalOutputDuration()
        {
            RecalculateClipLayout();
            if (Clips.Count > 0) return Clips.Max(c => c.TimelineEnd);
            double maxA = 0.0;
            if (Source != null)
            {
                foreach (var tr in Source.AudioTracks)
                {
                    if (tr.Included && tr.Clips != null && tr.Clips.Count > 0)
                        maxA = Math.Max(maxA, tr.Clips.Max(ac => ac.TimelineEnd));
                }
            }
            return maxA;
        }

        /// <summary>
        /// Full workspace ruler duration: never shrinks below source duration so trimmed edges can always be dragged back out!
        /// </summary>
        public double ComputeRulerDuration()
        {
            double outDur = ComputeTotalOutputDuration();
            double srcDur = Source != null ? Source.DurationSec : 0.0;
            double maxLayer = 0.0;
            foreach (var t in Texts) if (t.EndSec > maxLayer) maxLayer = t.EndSec;
            foreach (var im in Images) if (im.EndSec > maxLayer) maxLayer = im.EndSec;
            foreach (var bl in Blurs) if (bl.EndSec > maxLayer) maxLayer = bl.EndSec;
            foreach (var mu in AudioMutes) if (mu.EndSec > maxLayer) maxLayer = mu.EndSec;
            return Math.Max(1.0, Math.Max(srcDur, Math.Max(outDur, maxLayer)));
        }

        public VideoClipItem FindClipAtTimelineTime(double timelineSec)
        {
            RecalculateClipLayout();
            for (int i = 0; i < Clips.Count; i++)
            {
                var c = Clips[i];
                if (timelineSec >= c.TimelineStart - 0.001 && timelineSec <= c.TimelineEnd + 0.001)
                    return c;
            }
            return null;
        }

        public double TimelineTimeToSourceTime(double timelineSec, out VideoClipItem activeClip)
        {
            activeClip = FindClipAtTimelineTime(timelineSec);
            if (activeClip == null) return 0.0;
            double offset = Math.Max(0.0, Math.Min(activeClip.TimelineDuration, timelineSec - activeClip.TimelineStart));
            return Math.Min(activeClip.SourceEnd, activeClip.SourceStart + offset * activeClip.Speed);
        }

        /// <summary>
        /// Splits the video clip containing timelineSec into two independent clips (CapCut/AE Split).
        /// </summary>
        public string SplitClipAtTimelineTime(double timelineSec)
        {
            RecalculateClipLayout();
            for (int i = 0; i < Clips.Count; i++)
            {
                var c = Clips[i];
                if (timelineSec > c.TimelineStart + 0.08 && timelineSec < c.TimelineEnd - 0.08)
                {
                    double srcSplit = c.SourceStart + (timelineSec - c.TimelineStart) * c.Speed;
                    if (srcSplit <= c.SourceStart + 0.08 || srcSplit >= c.SourceEnd - 0.08) return null;

                    double splitT = timelineSec;
                    var right = new VideoClipItem
                    {
                        SourceFilePath = c.SourceFilePath,
                        WaveformPeaks = c.WaveformPeaks,
                        SourceStart = srcSplit,
                        SourceEnd = c.SourceEnd,
                        TimelineStart = splitT,
                        Speed = c.Speed,
                        ScalePercent = c.ScalePercent
                    };
                    c.SourceEnd = srcSplit;
                    Clips.Insert(i + 1, right);
                    RecalculateClipLayout();
                    return right.Id;
                }
            }
            return null;
        }

        public string SplitAudioClipAtTimelineTime(int audioOrderIndex, double timelineSec)
        {
            if (Source == null) return null;
            var tr = Source.AudioTracks.FirstOrDefault(t => t.AudioOrderIndex == audioOrderIndex);
            if (tr == null || tr.Clips == null) return null;
            RecalculateAudioTrackLayout(tr);
            for (int i = 0; i < tr.Clips.Count; i++)
            {
                var c = tr.Clips[i];
                if (timelineSec > c.TimelineStart + 0.08 && timelineSec < c.TimelineEnd - 0.08)
                {
                    double srcSplit = c.SourceStart + (timelineSec - c.TimelineStart) * c.Speed;
                    if (srcSplit <= c.SourceStart + 0.08 || srcSplit >= c.SourceEnd - 0.08) return null;

                    var right = new AudioClipItem
                    {
                        AudioOrderIndex = tr.AudioOrderIndex,
                        SourceFilePath = c.SourceFilePath,
                        WaveformPeaks = c.WaveformPeaks,
                        SourceStart = srcSplit,
                        SourceEnd = c.SourceEnd,
                        TimelineStart = timelineSec,
                        Speed = c.Speed
                    };
                    c.SourceEnd = srcSplit;
                    tr.Clips.Insert(i + 1, right);
                    RecalculateAudioTrackLayout(tr);
                    return right.Id;
                }
            }
            return null;
        }

        public bool DeleteClip(string clipId)
        {
            if (Clips.Count <= 1) return false;
            int idx = Clips.FindIndex(c => c.Id == clipId);
            if (idx < 0) return false;
            var rem = Clips[idx];
            double gapShift = rem.TimelineDuration;
            Clips.RemoveAt(idx);
            for (int i = idx; i < Clips.Count; i++)
                Clips[i].TimelineStart = Math.Max(0.0, Clips[i].TimelineStart - gapShift);
            RecalculateClipLayout();
            return true;
        }

        public bool DeleteAudioClip(int audioOrderIndex, string clipId)
        {
            if (Source == null) return false;
            var tr = Source.AudioTracks.FirstOrDefault(t => t.AudioOrderIndex == audioOrderIndex);
            if (tr == null || tr.Clips == null) return false;
            int idx = tr.Clips.FindIndex(c => c.Id == clipId);
            if (idx < 0) return false;
            tr.Clips.RemoveAt(idx);
            RecalculateAudioTrackLayout(tr);
            return true;
        }

        public string DuplicateClip(string clipId)
        {
            int idx = Clips.FindIndex(c => c.Id == clipId);
            if (idx < 0) return null;
            var orig = Clips[idx];
            double insertAt = orig.TimelineEnd;
            double shift = orig.TimelineDuration;
            for (int i = idx + 1; i < Clips.Count; i++)
                Clips[i].TimelineStart += shift;
            var clone = new VideoClipItem
            {
                SourceFilePath = orig.SourceFilePath,
                WaveformPeaks = orig.WaveformPeaks,
                SourceStart = orig.SourceStart,
                SourceEnd = orig.SourceEnd,
                TimelineStart = insertAt,
                Speed = orig.Speed,
                ScalePercent = orig.ScalePercent
            };
            Clips.Insert(idx + 1, clone);
            RecalculateClipLayout();
            return clone.Id;
        }

        public string DuplicateAudioClip(int audioOrderIndex, string clipId)
        {
            if (Source == null) return null;
            var tr = Source.AudioTracks.FirstOrDefault(t => t.AudioOrderIndex == audioOrderIndex);
            if (tr == null || tr.Clips == null) return null;
            int idx = tr.Clips.FindIndex(c => c.Id == clipId);
            if (idx < 0) return null;
            var orig = tr.Clips[idx];
            double insertAt = orig.TimelineEnd;
            double shift = orig.TimelineDuration;
            for (int i = idx + 1; i < tr.Clips.Count; i++)
                tr.Clips[i].TimelineStart += shift;
            var clone = new AudioClipItem
            {
                AudioOrderIndex = tr.AudioOrderIndex,
                SourceFilePath = orig.SourceFilePath,
                WaveformPeaks = orig.WaveformPeaks,
                SourceStart = orig.SourceStart,
                SourceEnd = orig.SourceEnd,
                TimelineStart = insertAt,
                Speed = orig.Speed
            };
            tr.Clips.Insert(idx + 1, clone);
            RecalculateAudioTrackLayout(tr);
            return clone.Id;
        }

        public bool MoveClipToIndex(string clipId, int targetIndex)
        {
            int cur = Clips.FindIndex(c => c.Id == clipId);
            if (cur < 0) return false;
            targetIndex = Math.Max(0, Math.Min(Clips.Count - 1, targetIndex));
            if (cur == targetIndex) return false;
            var item = Clips[cur];
            Clips.RemoveAt(cur);
            Clips.Insert(targetIndex, item);
            double cursor = 0.0;
            foreach (var c in Clips)
            {
                c.TimelineStart = cursor;
                cursor += c.TimelineDuration;
            }
            RecalculateClipLayout();
            return true;
        }

        public List<TimelineSlice> BuildTimelineSlices()
        {
            RecalculateClipLayout();
            var slices = new List<TimelineSlice>();
            foreach (var c in Clips)
            {
                if (c.SourceDuration <= 0.02) continue;
                slices.Add(new TimelineSlice
                {
                    ClipId = c.Id,
                    SourceFilePath = !string.IsNullOrEmpty(c.SourceFilePath) ? c.SourceFilePath : (Source != null ? Source.FilePath : null),
                    SourceStart = c.SourceStart,
                    SourceEnd = c.SourceEnd,
                    Speed = c.Speed,
                    ScalePercent = c.ScalePercent,
                    OutputStart = c.TimelineStart,
                    OutputEnd = c.TimelineEnd
                });
            }
            return slices;
        }

        public bool RequiresReencode(ExportSettings export)
        {
            if (export.Mode == ExportMode.Reencode) return true;
            if (export.Format == "gif" || export.Format == "webm") return true;
            if (Texts.Count > 0 || Images.Count > 0 || Blurs.Count > 0) return true;
            foreach (var c in Clips)
            {
                if (!string.IsNullOrEmpty(c.SourceFilePath) && Source != null &&
                    !string.Equals(c.SourceFilePath, Source.FilePath, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (Math.Abs(c.Speed - 1.0) > 0.001 || Math.Abs(c.ScalePercent - 100.0) > 0.5) return true;
            }
            if (Clips.Count > 0 && Clips[0].TimelineStart > 0.04) return true;
            for (int i = 1; i < Clips.Count; i++)
            {
                if (Clips[i].TimelineStart - Clips[i - 1].TimelineEnd > 0.04) return true;
            }
            foreach (var tr in Source.AudioTracks)
            {
                if (tr.Clips == null || tr.Clips.Count != Clips.Count) return true;
                for (int i = 0; i < Clips.Count; i++)
                {
                    if (Math.Abs(tr.Clips[i].SourceStart - Clips[i].SourceStart) > 0.04 ||
                        Math.Abs(tr.Clips[i].SourceEnd - Clips[i].SourceEnd) > 0.04 ||
                        Math.Abs(tr.Clips[i].TimelineStart - Clips[i].TimelineStart) > 0.04 ||
                        Math.Abs(tr.Clips[i].Speed - Clips[i].Speed) > 0.01)
                        return true;
                }
            }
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

        public string SerializeSnapshot()
        {
            var snap = new ProjectStateSnapshot
            {
                Clips = Clips,
                Texts = Texts,
                Images = Images,
                Blurs = Blurs,
                AudioMutes = AudioMutes,
                Crop = Crop,
                Color = Color,
                TrackIncluded = Source.AudioTracks.Select(t => t.Included).ToList(),
                TrackVolumes = Source.AudioTracks.Select(t => t.Volume).ToList(),
                TrackTitles = Source.AudioTracks.Select(t => t.Title).ToList(),
                AudioClipsPerTrack = Source.AudioTracks.Select(t => t.Clips ?? new List<AudioClipItem>()).ToList()
            };
            return new JavaScriptSerializer().Serialize(snap);
        }

        public void RestoreSnapshot(string json)
        {
            var snap = new JavaScriptSerializer().Deserialize<ProjectStateSnapshot>(json);
            if (snap == null) return;
            Clips = snap.Clips ?? new List<VideoClipItem>();
            Texts = snap.Texts ?? new List<TextOverlay>();
            Images = snap.Images ?? new List<ImageOverlay>();
            Blurs = snap.Blurs ?? new List<BlurBox>();
            AudioMutes = snap.AudioMutes ?? new List<AudioMuteRange>();
            Crop = snap.Crop ?? new CropSettings();
            Color = snap.Color ?? new ColorSettings();

            for (int i = 0; i < Source.AudioTracks.Count; i++)
            {
                if (snap.TrackIncluded != null && i < snap.TrackIncluded.Count) Source.AudioTracks[i].Included = snap.TrackIncluded[i];
                if (snap.TrackVolumes != null && i < snap.TrackVolumes.Count) Source.AudioTracks[i].Volume = snap.TrackVolumes[i];
                if (snap.TrackTitles != null && i < snap.TrackTitles.Count) Source.AudioTracks[i].Title = snap.TrackTitles[i];
                if (snap.AudioClipsPerTrack != null && i < snap.AudioClipsPerTrack.Count)
                    Source.AudioTracks[i].Clips = snap.AudioClipsPerTrack[i] ?? new List<AudioClipItem>();
            }
            RecalculateClipLayout();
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
