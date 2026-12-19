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

    public class LayerTransform
    {
        public double AnchorX { get; set; }
        public double AnchorY { get; set; }
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double UniformScale { get; set; }
        public double ScaleX { get; set; }
        public double ScaleY { get; set; }
        public double Rotation { get; set; }
        public double Opacity { get; set; }

        public LayerTransform()
        {
            AnchorX = AnchorY = 0.5;
            UniformScale = ScaleX = ScaleY = Opacity = 1;
        }

        [System.Web.Script.Serialization.ScriptIgnore]
        public bool HasEffect
        {
            get { return IsAnimated || OffsetX != 0 || OffsetY != 0 || UniformScale != 1 || ScaleX != 1 || ScaleY != 1 || Rotation != 0 || Opacity != 1; }
        }

        public Dictionary<string, List<PropertyKey>> Keys { get; set; }

        [ScriptIgnore]
        public bool IsAnimated { get { return Keys != null && Keys.Count > 0; } }

        public LayerTransform At(double time)
        {
            if (!IsAnimated) return this;
            return new LayerTransform
            {
                AnchorX = KeyframeCurve.At(Keys, "anchorX", time, AnchorX),
                AnchorY = KeyframeCurve.At(Keys, "anchorY", time, AnchorY),
                OffsetX = KeyframeCurve.At(Keys, "positionX", time, OffsetX),
                OffsetY = KeyframeCurve.At(Keys, "positionY", time, OffsetY),
                UniformScale = KeyframeCurve.At(Keys, "scale", time, UniformScale),
                ScaleX = KeyframeCurve.At(Keys, "scaleX", time, ScaleX),
                ScaleY = KeyframeCurve.At(Keys, "scaleY", time, ScaleY),
                Rotation = KeyframeCurve.At(Keys, "rotation", time, Rotation),
                Opacity = KeyframeCurve.At(Keys, "opacity", time, Opacity)
            };
        }

        public LayerTransform Copy()
        {
            var copy = (LayerTransform)MemberwiseClone();
            if (Keys != null)
                copy.Keys = Keys.ToDictionary(pair => pair.Key, pair => pair.Value.Select(k =>
                    new PropertyKey { Time = k.Time, Value = k.Value }).ToList());
            return copy;
        }
    }

    public class ZoomKeyframe
    {
        public double Time { get; set; }
        public double Percent { get; set; }
    }

    public class VideoClipItem
    {
        public List<ZoomKeyframe> ZoomKeys { get; set; }

        public double ZoomAt(double timelineTime)
        {
            if (ZoomKeys == null || ZoomKeys.Count == 0) return 100;
            double time = SourceStart + (timelineTime - TimelineStart) * Speed;
            var left = ZoomKeys[0];
            if (time <= left.Time) return left.Percent;
            foreach (var right in ZoomKeys.Skip(1))
            {
                if (time <= right.Time)
                    return left.Percent + (right.Percent - left.Percent) *
                        (time - left.Time) / Math.Max(0.00001, right.Time - left.Time);
                left = right;
            }
            return left.Percent;
        }

        public LayerTransform Transform { get; set; }
        public string Id { get; set; }
        public string SourceFilePath { get; set; }
        public float[] WaveformPeaks { get; set; }
        public double SourceStart { get; set; }
        public double SourceEnd { get; set; }
        public double Speed { get; set; }
        public double ScalePercent { get; set; }
        public int VideoTrack { get; set; }
        public double MediaDuration { get; set; }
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
        public int SourceAudioIndex { get; set; }
        public double LeftGainDb { get; set; }
        public double RightGainDb { get; set; }
        public bool Muted { get; set; }
        public bool HideWaveform { get; set; }

        public Dictionary<string, List<PropertyKey>> GainKeys { get; set; }

        public Dictionary<string, List<PropertyKey>> CopyGainKeys()
        {
            return GainKeys == null ? null : GainKeys.ToDictionary(pair => pair.Key, pair => pair.Value.Select(k =>
                new PropertyKey { Time = k.Time, Value = k.Value }).ToList());
        }

        public string GainFilter(bool liveInput = false)
        {
            double left = LeftGainDb, right = RightGainDb;
            bool muted = Muted;
            if (GainKeys != null && GainKeys.Count > 0)
            {
                string time = liveInput ? "t" : "(" + TimeFormat.Invariant(SourceStart) + "+" + TimeFormat.Invariant(Speed) + "*t)";
                string l = KeyframeCurve.Expression(GainKeys, "left", time, left);
                string r = KeyframeCurve.Expression(GainKeys, "right", time, right);
                string m = KeyframeCurve.Expression(GainKeys, "mute", time, muted ? 1 : 0, true);
                return ",aformat=channel_layouts=stereo,aeval=exprs='val(0)*pow(10," + l + "/20)*(1-" + m +
                    ")|val(1)*pow(10," + r + "/20)*(1-" + m + ")':channel_layout=stereo";
            }
            if (muted) return ",volume=0";
            if (left == 0 && right == 0) return "";
            return ",aformat=channel_layouts=stereo,pan=stereo|c0=" +
                TimeFormat.Invariant(Math.Pow(10, left / 20)) + "*c0|c1=" +
                TimeFormat.Invariant(Math.Pow(10, right / 20)) + "*c1";
        }
        public double MediaDuration { get; set; }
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
        public LayerTransform Transform { get; set; }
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
        public LayerTransform Transform { get; set; }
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
        public LayerTransform Transform { get; set; }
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
        public AudioClipItem ImportedOriginal { get; set; }
        public string PreviewGainFilter { get; set; }
        public int VideoTrack { get; set; }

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
        public double RenderStart { get; set; }
        public double? RenderEnd { get; set; }

        public double OutputDuration(EditorProject project)
        {
            return Math.Max(0, (RenderEnd ?? project.ComputeTotalOutputDuration()) - RenderStart);
        }

        public bool HasCustomRange(EditorProject project)
        {
            return RenderStart > 0 || (RenderEnd.HasValue &&
                Math.Abs(RenderEnd.Value - project.ComputeTotalOutputDuration()) > 0.000001);
        }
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
        public List<AudioClipItem> ImportedAudioOriginals { get; set; }
        public List<int> AudioVideoTracks { get; set; }
        public List<int> VideoOrdering { get; set; }
        public List<string> VisualOrdering { get; set; }
        public List<int> AudioOrdering { get; set; }
        public double CompositionDuration { get; set; }
        public double RenderStart { get; set; }
        public double? RenderEnd { get; set; }
    }

    public class EditorProject
    {
        public MediaInfo Source { get; set; }
        public double CompositionDuration { get; set; }
        public double RenderStart { get; set; }
        public double? RenderEnd { get; set; }

        private List<int> _videoOrdering = new List<int>();
        private List<string> _visualOrdering = new List<string>();
        private List<int> _audioOrdering = new List<int>();

        public List<string> OrderedVisualLayers()
        {
            var all = Texts.AsEnumerable().Reverse().Select(t => "t:" + t.Id)
                .Concat(Images.AsEnumerable().Reverse().Select(i => "i:" + i.Id));
            var groups = Clips.Select(c => c.VideoTrack).Concat(Source.AudioTracks.Select(t => t.VideoTrack)).Distinct();
            var videos = groups.Except(_videoOrdering).OrderByDescending(id => id).Concat(_videoOrdering.Intersect(groups));
            var defaultOrder = all.Concat(videos.Select(id => "v:" + id)).ToList();
            return defaultOrder.Except(_visualOrdering).Concat(_visualOrdering.Intersect(defaultOrder)).ToList();
        }

        public bool HasCustomVisualOrder()
        {
            return _visualOrdering.Count > 0;
        }

        public bool MoveVisualLayer(string from, string target, bool after)
        {
            var order = OrderedVisualLayers();
            int sourceIndex = order.IndexOf(from), targetIndex = order.IndexOf(target);
            if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex) return false;
            int next = targetIndex + (after ? 1 : 0) - (sourceIndex < targetIndex ? 1 : 0);
            if (next == sourceIndex) return false;
            order.RemoveAt(sourceIndex);
            order.Insert(next, from);
            _visualOrdering = order;
            return true;
        }

        public List<int> OrderedVideoGroups()
        {
            return OrderedVisualLayers().Where(id => id.StartsWith("v:", StringComparison.Ordinal))
                .Select(id => int.Parse(id.Substring(2), CultureInfo.InvariantCulture)).ToList();
        }

        public IEnumerable<AudioTrackInfo> OrderedAudioTracks()
        {
            return Source.AudioTracks.OrderBy(t =>
            {
                int index = _audioOrdering.IndexOf(t.AudioOrderIndex);
                return index < 0 ? _audioOrdering.Count + t.AudioOrderIndex : index;
            });
        }

        public bool MoveTrack(bool audio, int from, int target, bool after)
        {
            if (!audio) return MoveVisualLayer("v:" + from, "v:" + target, after);
            if (from == target) return false;
            var order = audio ? OrderedAudioTracks().Select(t => t.AudioOrderIndex).ToList() : OrderedVideoGroups();
            int old = order.IndexOf(from), destination = order.IndexOf(target);
            if (old < 0 || destination < 0) return false;
            int next = destination + (after ? 1 : 0) - (old < destination ? 1 : 0);
            if (next == old) return false;
            order.RemoveAt(old);
            order.Insert(next, from);
            if (audio) _audioOrdering = order;
            else _videoOrdering = order;
            return true;
        }

        public bool CanMoveAudioTrack(int from, int target)
        {
            var source = Source.AudioTracks.FirstOrDefault(t => t.AudioOrderIndex == from);
            var destination = Source.AudioTracks.FirstOrDefault(t => t.AudioOrderIndex == target);
            return source != null && destination != null && source.VideoTrack == destination.VideoTrack;
        }

        public bool IsVideoAbove(int first, int second)
        {
            if (first == second) return false;
            if (_visualOrdering.Count == 0 && _videoOrdering.Count == 0) return first > second;
            var groups = OrderedVideoGroups();
            return groups.IndexOf(first) < groups.IndexOf(second);
        }

        public double GetRenderEnd()
        {
            return Math.Min(ComputeRulerDuration(), RenderEnd ?? ComputeTotalOutputDuration());
        }

        public double GetRenderStart()
        {
            return Math.Max(0, Math.Min(RenderStart, GetRenderEnd() - 0.01));
        }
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
            var trackEnds = new Dictionary<int, double>();
            foreach (var c in Clips)
            {
                if (c.Speed < 0.25) c.Speed = 0.25;
                if (c.Speed > 4.0) c.Speed = 4.0;
                if (c.ScalePercent < 100.0) c.ScalePercent = 100.0;
                if (c.ScalePercent > 250.0) c.ScalePercent = 250.0;
                if (c.TimelineStart < 0.0) c.TimelineStart = 0.0;
                double prevEnd;
                if (trackEnds.TryGetValue(c.VideoTrack, out prevEnd) && c.TimelineStart < prevEnd - 0.001)
                    c.TimelineStart = prevEnd;
                trackEnds[c.VideoTrack] = c.TimelineEnd;
            }
            if (Source != null)
            {
                foreach (var tr in Source.AudioTracks)
                {
                    if (tr.Clips == null) tr.Clips = new List<AudioClipItem>();
                    RecalculateAudioTrackLayout(tr);
                }
            }
            Clips.Sort((a, b) => a.TimelineStart.CompareTo(b.TimelineStart));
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
            if (Clips.Count > 0) return Clips.Max(c => c.TimelineEnd);
            double maxA = 0;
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
            return Math.Max(Math.Max(1.0, CompositionDuration), Math.Max(srcDur, Math.Max(outDur, maxLayer)));
        }

        public VideoClipItem FindClipAtTimelineTime(double timelineSec)
        {
            VideoClipItem front = null;
            foreach (var clip in Clips)
            {
                if (clip.TimelineStart <= timelineSec && timelineSec < clip.TimelineEnd &&
                    (front == null || IsVideoAbove(clip.VideoTrack, front.VideoTrack)))
                    front = clip;
            }
            return front;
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
        public string SplitClipAtTimelineTime(double timelineSec, string clipId)
        {
            RecalculateClipLayout();
            for (int i = 0; i < Clips.Count; i++)
            {
                var c = Clips[i];
                if (c.Id == clipId && timelineSec > c.TimelineStart + 0.08 && timelineSec < c.TimelineEnd - 0.08)
                {
                    double srcSplit = c.SourceStart + (timelineSec - c.TimelineStart) * c.Speed;
                    if (srcSplit <= c.SourceStart + 0.08 || srcSplit >= c.SourceEnd - 0.08) return null;

                    double splitT = timelineSec;
                    var right = new VideoClipItem
                    {
                        SourceFilePath = c.SourceFilePath,
                        WaveformPeaks = c.WaveformPeaks,
                        MediaDuration = c.MediaDuration,
                        VideoTrack = c.VideoTrack,
                        Transform = c.Transform == null ? null : c.Transform.Copy(),
                        ZoomKeys = c.ZoomKeys == null ? null : c.ZoomKeys.Select(k => new ZoomKeyframe { Time = k.Time, Percent = k.Percent }).ToList(),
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

        public string SplitAudioClipAtTimelineTime(int audioOrderIndex, double timelineSec, string clipId)
        {
            if (Source == null) return null;
            var tr = Source.AudioTracks.FirstOrDefault(t => t.AudioOrderIndex == audioOrderIndex);
            if (tr == null || tr.Clips == null) return null;
            RecalculateAudioTrackLayout(tr);
            for (int i = 0; i < tr.Clips.Count; i++)
            {
                var c = tr.Clips[i];
                if (c.Id == clipId && timelineSec > c.TimelineStart + 0.08 && timelineSec < c.TimelineEnd - 0.08)
                {
                    double srcSplit = c.SourceStart + (timelineSec - c.TimelineStart) * c.Speed;
                    if (srcSplit <= c.SourceStart + 0.08 || srcSplit >= c.SourceEnd - 0.08) return null;

                    var right = new AudioClipItem
                    {
                        AudioOrderIndex = tr.AudioOrderIndex,
                        SourceFilePath = c.SourceFilePath,
                        WaveformPeaks = c.WaveformPeaks,
                        MediaDuration = c.MediaDuration,
                        SourceAudioIndex = c.SourceAudioIndex,
                        LeftGainDb = c.LeftGainDb,
                        GainKeys = c.CopyGainKeys(),
                        RightGainDb = c.RightGainDb,
                        Muted = c.Muted,
                        HideWaveform = c.HideWaveform,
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
            double remStart = rem.TimelineStart;
            double remEnd = rem.TimelineEnd;
            double gapShift = rem.TimelineDuration;
            Clips.RemoveAt(idx);
            for (int i = idx; i < Clips.Count; i++)
                if (Clips[i].VideoTrack == rem.VideoTrack)
                    Clips[i].TimelineStart = Math.Max(0.0, Clips[i].TimelineStart - gapShift);

            // If this was a secondary video track (e.g. rem.VideoTrack != 0) and no video clips remain on it:
            // clean up its audio tracks and ordering references so it doesn't leave an orphan ghost group
            if (rem.VideoTrack != 0 && !Clips.Any(c => c.VideoTrack == rem.VideoTrack))
            {
                if (Source != null && Source.AudioTracks != null)
                {
                    Source.AudioTracks.RemoveAll(t => t.VideoTrack == rem.VideoTrack);
                    for (int i = 0; i < Source.AudioTracks.Count; i++)
                    {
                        Source.AudioTracks[i].AudioOrderIndex = i;
                        if (Source.AudioTracks[i].Clips != null)
                        {
                            foreach (var ac in Source.AudioTracks[i].Clips)
                                ac.AudioOrderIndex = i;
                        }
                    }
                }
                _videoOrdering.Remove(rem.VideoTrack);
                _visualOrdering.Remove("v:" + rem.VideoTrack);
            }
            else if (Source != null && Source.AudioTracks != null)
            {
                foreach (var tr in Source.AudioTracks.Where(t => t.VideoTrack == rem.VideoTrack && t.Clips != null))
                {
                    tr.Clips.RemoveAll(ac => ac.TimelineStart >= remStart - 0.15 && ac.TimelineEnd <= remEnd + 0.15);
                    foreach (var ac in tr.Clips)
                    {
                        if (ac.TimelineStart >= remEnd - 0.15)
                            ac.TimelineStart = Math.Max(0.0, ac.TimelineStart - gapShift);
                    }
                    RecalculateAudioTrackLayout(tr);
                }
            }

            RecalculateClipLayout();
            return true;
        }

        public bool DeleteTrackGroup(int videoTrackKey)
        {
            bool hasOtherClips = Clips.Any(c => c.VideoTrack != videoTrackKey);
            bool hasClipsInTrack = Clips.Any(c => c.VideoTrack == videoTrackKey);
            if (hasClipsInTrack && !hasOtherClips)
            {
                // Cannot delete the only video track in the project
                return false;
            }

            Clips.RemoveAll(c => c.VideoTrack == videoTrackKey);
            if (Source != null && Source.AudioTracks != null)
            {
                Source.AudioTracks.RemoveAll(t => t.VideoTrack == videoTrackKey);
                for (int i = 0; i < Source.AudioTracks.Count; i++)
                {
                    Source.AudioTracks[i].AudioOrderIndex = i;
                    if (Source.AudioTracks[i].Clips != null)
                    {
                        foreach (var ac in Source.AudioTracks[i].Clips)
                            ac.AudioOrderIndex = i;
                    }
                }
            }

            _videoOrdering.Remove(videoTrackKey);
            _visualOrdering.Remove("v:" + videoTrackKey);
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
                if (Clips[i].VideoTrack == orig.VideoTrack) Clips[i].TimelineStart += shift;
            var clone = new VideoClipItem
            {
                SourceFilePath = orig.SourceFilePath,
                WaveformPeaks = orig.WaveformPeaks,
                MediaDuration = orig.MediaDuration,
                VideoTrack = orig.VideoTrack,
                Transform = orig.Transform == null ? null : orig.Transform.Copy(),
                ZoomKeys = orig.ZoomKeys == null ? null : orig.ZoomKeys.Select(k => new ZoomKeyframe { Time = k.Time, Percent = k.Percent }).ToList(),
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
                MediaDuration = orig.MediaDuration,
                SourceAudioIndex = orig.SourceAudioIndex,
                LeftGainDb = orig.LeftGainDb,
                GainKeys = orig.CopyGainKeys(),
                RightGainDb = orig.RightGainDb,
                Muted = orig.Muted,
                HideWaveform = orig.HideWaveform,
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
            var item = Clips.FirstOrDefault(c => c.Id == clipId);
            if (item == null || targetIndex < 0 || targetIndex >= Clips.Count) return false;
            var target = Clips[targetIndex];
            if (target.VideoTrack != item.VideoTrack || target == item) return false;
            var track = Clips.Where(c => c.VideoTrack == item.VideoTrack).ToList();
            double cursor = track[0].TimelineStart;
            int destination = track.IndexOf(target);
            track.Remove(item);
            track.Insert(destination, item);
            foreach (var clip in track)
            {
                clip.TimelineStart = cursor;
                cursor += clip.TimelineDuration;
            }
            RecalculateClipLayout();
            return true;
        }

        public List<TimelineSlice> BuildTimelineSlices()
        {
            RecalculateClipLayout();
            var boundaries = Clips.SelectMany(c => new[] { c.TimelineStart, c.TimelineEnd }).Distinct().OrderBy(t => t).ToList();
            var slices = new List<TimelineSlice>();
            for (int i = 0; i + 1 < boundaries.Count; i++)
            {
                double start = boundaries[i], end = boundaries[i + 1];
                var clip = FindClipAtTimelineTime((start + end) / 2);
                if (clip == null || end - start < 0.000001) continue;
                double sourceEnd = clip.SourceStart + (end - clip.TimelineStart) * clip.Speed;
                var last = slices.LastOrDefault();
                if (last != null && last.ClipId == clip.Id && Math.Abs(last.OutputEnd - start) < 0.000001)
                {
                    last.OutputEnd = end;
                    last.SourceEnd = sourceEnd;
                    continue;
                }
                slices.Add(new TimelineSlice
                {
                    ClipId = clip.Id,
                    SourceFilePath = clip.SourceFilePath ?? (Source != null ? Source.FilePath : null),
                    SourceStart = clip.SourceStart + (start - clip.TimelineStart) * clip.Speed,
                    SourceEnd = sourceEnd,
                    Speed = clip.Speed,
                    ScalePercent = clip.ScalePercent,
                    OutputStart = start,
                    OutputEnd = end
                });
            }
            return slices;
        }

        public bool RequiresReencode(ExportSettings export)
        {
            if (export.Mode == ExportMode.Reencode || HasCustomVisualOrder() || export.HasCustomRange(this) || Clips.Any(c => c.VideoTrack > 0 || (c.ZoomKeys != null && c.ZoomKeys.Count > 0))) return true;
            if (export.Format == "gif" || export.Format == "webm") return true;
            if (Source.AudioTracks.Any(t => t.Clips.Any(c => c.GainFilter().Length > 0))) return true;
            if (Texts.Count > 0 || Images.Count > 0 || Blurs.Count > 0) return true;
            foreach (var c in Clips)
            {
                if (!string.IsNullOrEmpty(c.SourceFilePath) && Source != null &&
                    !string.Equals(c.SourceFilePath, Source.FilePath, StringComparison.OrdinalIgnoreCase))
                    return true;
                if ((c.Transform != null && c.Transform.HasEffect) || Math.Abs(c.Speed - 1.0) > 0.001 || Math.Abs(c.ScalePercent - 100.0) > 0.5) return true;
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
                AudioClipsPerTrack = Source.AudioTracks.Select(t => t.Clips ?? new List<AudioClipItem>()).ToList(),
                ImportedAudioOriginals = Source.AudioTracks.Select(t => t.ImportedOriginal).ToList(),
                AudioVideoTracks = Source.AudioTracks.Select(t => t.VideoTrack).ToList(),
                VideoOrdering = _videoOrdering,
                VisualOrdering = _visualOrdering,
                AudioOrdering = _audioOrdering,
                CompositionDuration = CompositionDuration,
                RenderStart = RenderStart,
                RenderEnd = RenderEnd
            };
            return new JavaScriptSerializer().Serialize(snap);
        }

        public void RestoreSnapshot(string json)
        {
            var snap = new JavaScriptSerializer().Deserialize<ProjectStateSnapshot>(json);
            if (snap == null) return;
            _videoOrdering = snap.VideoOrdering ?? new List<int>();
            _visualOrdering = snap.VisualOrdering ?? new List<string>();
            _audioOrdering = snap.AudioOrdering ?? new List<int>();
            CompositionDuration = snap.CompositionDuration;
            RenderStart = snap.RenderStart;
            RenderEnd = snap.RenderEnd;
            Clips = snap.Clips ?? new List<VideoClipItem>();
            Texts = snap.Texts ?? new List<TextOverlay>();
            Images = snap.Images ?? new List<ImageOverlay>();
            Blurs = snap.Blurs ?? new List<BlurBox>();
            AudioMutes = snap.AudioMutes ?? new List<AudioMuteRange>();
            Crop = snap.Crop ?? new CropSettings();
            Color = snap.Color ?? new ColorSettings();

            if (snap.AudioClipsPerTrack != null)
            {
                int count = snap.AudioClipsPerTrack.Count;
                if (Source.AudioTracks.Count > count)
                    Source.AudioTracks.RemoveRange(count, Source.AudioTracks.Count - count);
                while (Source.AudioTracks.Count < count)
                    Source.AudioTracks.Add(new AudioTrackInfo { AudioOrderIndex = Source.AudioTracks.Count });
            }
            for (int i = 0; i < Source.AudioTracks.Count; i++)
            {
                if (snap.TrackIncluded != null && i < snap.TrackIncluded.Count) Source.AudioTracks[i].Included = snap.TrackIncluded[i];
                if (snap.TrackVolumes != null && i < snap.TrackVolumes.Count) Source.AudioTracks[i].Volume = snap.TrackVolumes[i];
                if (snap.TrackTitles != null && i < snap.TrackTitles.Count) Source.AudioTracks[i].Title = snap.TrackTitles[i];
                if (snap.AudioVideoTracks != null && i < snap.AudioVideoTracks.Count)
                    Source.AudioTracks[i].VideoTrack = snap.AudioVideoTracks[i];
                if (snap.ImportedAudioOriginals != null && i < snap.ImportedAudioOriginals.Count)
                    Source.AudioTracks[i].ImportedOriginal = snap.ImportedAudioOriginals[i];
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
