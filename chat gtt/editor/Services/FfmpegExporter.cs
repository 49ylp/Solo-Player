using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SoloEditor.Models;

namespace SoloEditor.Services
{
    public class ExportProgress
    {
        public double Percent { get; set; }
        public double CurrentSeconds { get; set; }
        public double TotalSeconds { get; set; }
        public string Speed { get; set; }
        public string StatusText { get; set; }
    }

    public class FfmpegExporter
    {
        private static int MakeEven(int val)
        {
            if (val < 2) return 2;
            return (val % 2 == 0) ? val : val - 1;
        }

        private static string EscapeMeta(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string BuildEnableExpr(List<TimeRange> intervals)
        {
            if (intervals == null || intervals.Count == 0) return "0";
            var parts = new List<string>();
            foreach (var r in intervals)
            {
                parts.Add(string.Format("between(t,{0},{1})", TimeFormat.Invariant(r.Start), TimeFormat.Invariant(r.End)));
            }
            return string.Join("+", parts);
        }

        private static string BuildAtempoChain(double speed)
        {
            if (Math.Abs(speed - 1.0) < 0.001) return "";
            var sb = new StringBuilder();
            double rem = speed;
            while (rem > 2.0)
            {
                sb.Append(",atempo=2.0");
                rem /= 2.0;
            }
            while (rem < 0.5)
            {
                sb.Append(",atempo=0.5");
                rem /= 0.5;
            }
            sb.AppendFormat(",atempo={0}", TimeFormat.Invariant(rem));
            return sb.ToString();
        }

        public static long EstimateOutputBytes(EditorProject project, ExportSettings export)
        {
            double dur = export.OutputDuration(project);
            if (dur <= 0) return 0;

            if (export.Format == "gif")
            {
                return (long)(dur * 1024 * 1024); // rough estimate
            }

            if (export.VideoQualityMode == VideoQualityMode.TargetSizeMB)
            {
                return (long)(export.TargetSizeMB * 1024.0 * 1024.0);
            }

            int vKbps = export.VideoBitrateKbps;
            if (export.VideoQualityMode == VideoQualityMode.CRF)
            {
                int srcKbps = project.Source.VideoBitrateKbps > 0 ? project.Source.VideoBitrateKbps : 5000;
                double factor = Math.Pow(2.0, (21.0 - export.VideoCrf) / 6.0);
                vKbps = Math.Max(250, (int)(srcKbps * factor));
            }

            int aTracksCount = export.AudioExportMode == AudioExportMode.MixdownSingleTrack
                ? 1
                : Math.Max(0, project.Source.AudioTracks.Count(t => t.Included));
            int aKbps = aTracksCount * export.AudioBitrateKbps;

            double totalBits = (vKbps + aKbps) * 1000.0 * dur;
            return (long)(totalBits / 8.0);
        }

        public static int ComputeTargetVideoBitrateKbps(EditorProject project, ExportSettings export)
        {
            double dur = export.OutputDuration(project);
            if (dur <= 0.1) dur = 1.0;

            if (export.VideoQualityMode == VideoQualityMode.TargetSizeMB)
            {
                int aTracksCount = export.AudioExportMode == AudioExportMode.MixdownSingleTrack
                    ? 1
                    : project.Source.AudioTracks.Count(t => t.Included);
                int aKbps = aTracksCount * export.AudioBitrateKbps;
                double totalKbps = (export.TargetSizeMB * 8192.0) / dur;
                return Math.Max(150, (int)Math.Floor(totalKbps - aKbps));
            }

            return Math.Max(100, export.VideoBitrateKbps);
        }

        public async Task ExportAsync(
            EditorProject project,
            ExportSettings export,
            IProgress<ExportProgress> progress,
            CancellationToken ct)
        {
            string ffmpeg = MediaProbeService.FindToolPath("ffmpeg.exe");
            string tempDir = Path.Combine(Path.GetTempPath(), "SoloEditor_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);

            try
            {
                var slices = project.BuildTimelineSlices();
                if (slices.Count == 0)
                    throw new InvalidOperationException("No kept video duration to export (check trim and cuts).");

                double totalOutDur = slices[slices.Count - 1].OutputEnd;
                double end = export.RenderEnd ?? totalOutDur;
                if (export.RenderStart < 0 || end <= export.RenderStart ||
                    double.IsNaN(end) || double.IsInfinity(end) || double.IsNaN(export.RenderStart))
                    throw new InvalidOperationException("Select a render range with an end after its start.");
                totalOutDur = Math.Max(totalOutDur, end);
                bool isAudioOnly = (export.Format == "mp3" || export.Format == "m4a");
                bool isLosslessCopy = !isAudioOnly && !project.RequiresReencode(export);

                if (isLosslessCopy)
                {
                    await RunLosslessCopyAsync(ffmpeg, project, export, tempDir, totalOutDur, progress, ct);
                }
                else
                {
                    await RunFiltergraphExportAsync(ffmpeg, project, export, slices, tempDir, totalOutDur, progress, ct);
                }
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private async Task RunLosslessCopyAsync(
            string ffmpeg,
            EditorProject project,
            ExportSettings export,
            string tempDir,
            double totalOutDur,
            IProgress<ExportProgress> progress,
            CancellationToken ct)
        {
            var kept = project.BuildTimelineSlices();
            var tracks = project.OrderedAudioTracks().Where(t => t.Included).ToList();
            bool isMp4OrMov = (export.Format == "mp4" || export.Format == "mov");

            if (kept.Count == 1)
            {
                var r = kept[0];
                var args = new StringBuilder();
                args.Append("-y -hide_banner -progress pipe:1 -nostats ");
                args.AppendFormat("-ss {0} -i \"{1}\" -t {2} ",
                    TimeFormat.Invariant(r.SourceStart), project.Source.FilePath, TimeFormat.Invariant(r.SourceDuration));

                args.Append("-map 0:v? ");
                foreach (var tr in tracks)
                {
                    args.AppendFormat("-map 0:a:{0} ", tr.AudioOrderIndex);
                }
                if (export.Format == "mkv")
                {
                    args.Append("-map 0:s? ");
                }

                args.Append("-c copy -avoid_negative_ts make_zero -map_metadata 0 ");
                if (isMp4OrMov) args.Append("-movflags use_metadata_tags ");
                AppendAudioTrackMetadata(args, tracks);
                args.AppendFormat("\"{0}\"", export.OutputPath);

                await ExecuteFfmpegWithProgressAsync(ffmpeg, args.ToString(), totalOutDur, "Lossless fast cut...", progress, ct);
            }
            else
            {
                // Multi-segment lossless cut + concat
                string segExt = (export.Format == "mkv") ? "mkv" : "mp4";
                var concatTxt = new StringBuilder();

                for (int i = 0; i < kept.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var r = kept[i];
                    string segPath = Path.Combine(tempDir, string.Format("seg_{0}.{1}", i, segExt));
                    var segArgs = new StringBuilder();
                    segArgs.Append("-y -hide_banner -loglevel error ");
                    segArgs.AppendFormat("-ss {0} -i \"{1}\" -t {2} ",
                        TimeFormat.Invariant(r.SourceStart), project.Source.FilePath, TimeFormat.Invariant(r.SourceDuration));
                    segArgs.Append("-map 0:v? ");
                    foreach (var tr in tracks)
                    {
                        segArgs.AppendFormat("-map 0:a:{0} ", tr.AudioOrderIndex);
                    }
                    segArgs.Append("-c copy -avoid_negative_ts make_zero ");
                    segArgs.AppendFormat("\"{0}\"", segPath);

                    if (progress != null)
                    {
                        progress.Report(new ExportProgress
                        {
                            Percent = (i * 50.0) / kept.Count,
                            StatusText = string.Format("Cutting segment {0}/{1}...", i + 1, kept.Count)
                        });
                    }
                    await ExecuteFfmpegSimpleAsync(ffmpeg, segArgs.ToString(), ct);
                    concatTxt.AppendFormat("file '{0}'\r\n", segPath.Replace("'", "'\\''"));
                }

                string listPath = Path.Combine(tempDir, "concat.txt");
                File.WriteAllText(listPath, concatTxt.ToString(), new UTF8Encoding(false));

                var mergeArgs = new StringBuilder();
                mergeArgs.Append("-y -hide_banner -progress pipe:1 -nostats ");
                mergeArgs.AppendFormat("-f concat -safe 0 -i \"{0}\" ", listPath);
                mergeArgs.Append("-map 0 -c copy -map_metadata 0 ");
                if (isMp4OrMov) mergeArgs.Append("-movflags use_metadata_tags ");
                AppendAudioTrackMetadata(mergeArgs, tracks);
                mergeArgs.AppendFormat("\"{0}\"", export.OutputPath);

                await ExecuteFfmpegWithProgressAsync(ffmpeg, mergeArgs.ToString(), totalOutDur, "Merging segments cleanly...", progress, ct);
            }
        }

        private async Task RunFiltergraphExportAsync(
            string ffmpeg,
            EditorProject project,
            ExportSettings export,
            List<TimelineSlice> slices,
            string tempDir,
            double totalOutDur,
            IProgress<ExportProgress> progress,
            CancellationToken ct)
        {
            bool isGif = (export.Format == "gif");
            bool isAudioOnly = (export.Format == "mp3" || export.Format == "m4a");
            bool isMp4OrMov = (export.Format == "mp4" || export.Format == "mov");

            // Calculate exact output video dimensions
            int srcW = project.Source.Width > 0 ? project.Source.Width : 1920;
            int srcH = project.Source.Height > 0 ? project.Source.Height : 1080;

            int cropX = 0, cropY = 0, cropW = srcW, cropH = srcH;
            if (project.Crop.Enabled)
            {
                cropX = Math.Max(0, Math.Min(srcW - 4, (int)Math.Round(project.Crop.XNorm * srcW)));
                cropY = Math.Max(0, Math.Min(srcH - 4, (int)Math.Round(project.Crop.YNorm * srcH)));
                cropW = MakeEven((int)Math.Round(project.Crop.WidthNorm * srcW));
                cropH = MakeEven((int)Math.Round(project.Crop.HeightNorm * srcH));
                if (cropX + cropW > srcW) cropW = MakeEven(srcW - cropX);
                if (cropY + cropH > srcH) cropH = MakeEven(srcH - cropY);
            }

            int rotatedW = (project.Crop.RotationDeg == 90 || project.Crop.RotationDeg == 270) ? cropH : cropW;
            int rotatedH = (project.Crop.RotationDeg == 90 || project.Crop.RotationDeg == 270) ? cropW : cropH;

            int outW = MakeEven(rotatedW);
            int outH = MakeEven(rotatedH);
            if (export.ScaleHeight > 0 && export.ScaleHeight != rotatedH)
            {
                outH = MakeEven(export.ScaleHeight);
                outW = MakeEven((int)Math.Round(rotatedW * ((double)outH / rotatedH)));
            }
            if (isGif && outW > 720)
            {
                outH = MakeEven((int)Math.Round(outH * (720.0 / outW)));
                outW = 720;
            }

            var mediaInputMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(project.Source.FilePath))
            {
                mediaInputMap[project.Source.FilePath] = 0;
            }

            var args = new StringBuilder();
            args.Append("-y -hide_banner -progress pipe:1 -nostats ");
            bool useHwDecode = !isAudioOnly && !isGif && !string.IsNullOrEmpty(export.Encoder) &&
                (export.Encoder.Contains("nvenc") || export.Encoder.Contains("amf") || export.Encoder.Contains("qsv"));
            if (useHwDecode) args.Append("-hwaccel auto ");
            args.AppendFormat("-i \"{0}\" ", project.Source.FilePath);
            int nextInputIdx = 1;

            bool orderedVisuals = ComposeAllVisuals(project);
            bool compositeTransforms = orderedVisuals || project.Clips.Any(c => (c.Transform != null && c.Transform.HasEffect) ||
                (c.ZoomKeys != null && c.ZoomKeys.Count > 0));

            // Extra media files for multi-video clips and external audio tracks
            foreach (var sl in project.Clips)
            {
                if (!string.IsNullOrEmpty(sl.SourceFilePath) && File.Exists(sl.SourceFilePath) && !mediaInputMap.ContainsKey(sl.SourceFilePath))
                {
                    mediaInputMap[sl.SourceFilePath] = nextInputIdx++;
                    if (useHwDecode) args.Append("-hwaccel auto ");
                    args.AppendFormat("-i \"{0}\" ", sl.SourceFilePath);
                }
            }
            foreach (var tr in project.Source.AudioTracks)
            {
                if (tr.Clips == null) continue;
                foreach (var ac in tr.Clips)
                {
                    if (!string.IsNullOrEmpty(ac.SourceFilePath) && File.Exists(ac.SourceFilePath) && !mediaInputMap.ContainsKey(ac.SourceFilePath))
                    {
                        mediaInputMap[ac.SourceFilePath] = nextInputIdx++;
                        args.AppendFormat("-i \"{0}\" ", ac.SourceFilePath);
                    }
                }
            }

            // Add extra inputs for Images and rendered Text PNGs
            var imageInputIndices = new List<int>();
            var textInputIndices = new List<int>();
            var textSizes = new List<System.Windows.Size>();

            if (!isAudioOnly)
            {
                foreach (var img in project.Images)
                {
                    if (File.Exists(img.FilePath))
                    {
                        bool isAnimGif = img.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                        if (isAnimGif)
                        {
                            args.AppendFormat("-ignore_loop 0 -i \"{0}\" ", img.FilePath);
                        }
                        else
                        {
                            args.AppendFormat("-i \"{0}\" ", img.FilePath);
                        }
                        imageInputIndices.Add(nextInputIdx++);
                    }
                    else
                    {
                        imageInputIndices.Add(-1);
                    }
                }

                for (int ti = 0; ti < project.Texts.Count; ti++)
                {
                    var txt = project.Texts[ti];
                    string pngPath = Path.Combine(tempDir, string.Format("text_{0}.png", ti));
                    var sz = TextRenderer.RenderToPng(txt, orderedVisuals ? srcW : outW, orderedVisuals ? srcH : outH, pngPath);
                    textSizes.Add(sz);
                    args.AppendFormat("-i \"{0}\" ", pngPath);
                    textInputIndices.Add(nextInputIdx++);
                }
            }

            var fc = new StringBuilder();
            string lastV = null;

            // --- VIDEO FILTERGRAPH ---
            if (!isAudioOnly)
            {
                // 1) Timeline slices (trim + speed + per-clip zoom + timeline gaps)
                bool anyClipCustomScale = slices.Any(sl => sl.ScalePercent > 100.5);
                bool hasVideoGap = (slices.Count == 0 || slices[0].OutputStart > 0.02 || slices[slices.Count - 1].OutputEnd < totalOutDur - 0.05);
                for (int k = 1; k < slices.Count && !hasVideoGap; k++)
                {
                    if (slices[k].OutputStart - slices[k - 1].OutputEnd > 0.02) hasVideoGap = true;
                }

                if (compositeTransforms)
                {
                    AppendTransformedVideo(fc, project, mediaInputMap, srcW, srcH, totalOutDur, imageInputIndices, textInputIndices, textSizes);
                }
                else if (slices.Count == 1 && !hasVideoGap && slices[0].SourceStart <= 0.01 &&
                    string.Equals(slices[0].SourceFilePath, project.Source.FilePath, StringComparison.OrdinalIgnoreCase) &&
                    Math.Abs(slices[0].SourceEnd - project.Source.DurationSec) < 0.05 &&
                    Math.Abs(slices[0].Speed - 1.0) < 0.001 && !anyClipCustomScale)
                {
                    fc.Append("[0:v]setpts=PTS-STARTPTS[vcat];");
                }
                else
                {
                    var vConcatIns = new StringBuilder();
                    int vSegCount = 0;
                    double vCursor = 0.0;
                    double vFps = project.Source.Fps > 1.0 ? project.Source.Fps : 30.0;

                    for (int k = 0; k < slices.Count; k++)
                    {
                        var sl = slices[k];
                        if (sl.OutputStart > vCursor + 0.02)
                        {
                            double gapDur = sl.OutputStart - vCursor;
                            fc.AppendFormat("color=c=black:s={0}x{1}:r={2}:d={3},setsar=1[vseg_{4}];",
                                srcW, srcH, TimeFormat.Invariant(vFps), TimeFormat.Invariant(gapDur), vSegCount);
                            vConcatIns.AppendFormat("[vseg_{0}]", vSegCount++);
                        }

                        int vInIdx = 0;
                        if (!string.IsNullOrEmpty(sl.SourceFilePath) && mediaInputMap.ContainsKey(sl.SourceFilePath))
                            vInIdx = mediaInputMap[sl.SourceFilePath];

                        string ptsFactor = TimeFormat.Invariant(1.0 / sl.Speed);
                        string zoomFilter = string.Format(",scale={0}:{1}:force_original_aspect_ratio=decrease,pad={0}:{1}:(ow-iw)/2:(oh-ih)/2,setsar=1", srcW, srcH);
                        if (sl.ScalePercent > 100.5)
                        {
                            double z = sl.ScalePercent / 100.0;
                            int zw = MakeEven((int)Math.Round(srcW * z));
                            int zh = MakeEven((int)Math.Round(srcH * z));
                            zoomFilter = string.Format(",scale={0}:{1}:flags=lanczos,crop={2}:{3},setsar=1", zw, zh, srcW, srcH);
                        }
                        fc.AppendFormat("[{0}:v]trim=start={1}:end={2},setpts=(PTS-STARTPTS)*{3}{4}[vseg_{5}];",
                            vInIdx, TimeFormat.Invariant(sl.SourceStart), TimeFormat.Invariant(sl.SourceEnd), ptsFactor, zoomFilter, vSegCount);
                        vConcatIns.AppendFormat("[vseg_{0}]", vSegCount++);
                        vCursor = sl.OutputEnd;
                    }

                    if (totalOutDur > vCursor + 0.03)
                    {
                        double tailGap = totalOutDur - vCursor;
                        fc.AppendFormat("color=c=black:s={0}x{1}:r={2}:d={3},setsar=1[vseg_{4}];",
                            srcW, srcH, TimeFormat.Invariant(vFps), TimeFormat.Invariant(tailGap), vSegCount);
                        vConcatIns.AppendFormat("[vseg_{0}]", vSegCount++);
                    }

                    fc.AppendFormat("{0}concat=n={1}:v=1:a=0[vcat];", vConcatIns.ToString(), vSegCount);
                }

                lastV = "vcat";

                // 2) Blur boxes (Timeline timestamps)
                for (int bi = 0; bi < project.Blurs.Count; bi++)
                {
                    var blur = project.Blurs[bi];
                    if (blur.EndSec <= blur.StartSec + 0.01) continue;

                    if (blur.Transform != null && blur.Transform.HasEffect)
                    {
                        lastV = AppendTransformedBlur(fc, lastV, blur, bi, srcW, srcH);
                        continue;
                    }

                    int bx = Math.Max(0, Math.Min(srcW - 4, (int)Math.Round(blur.XNorm * srcW)));
                    int by = Math.Max(0, Math.Min(srcH - 4, (int)Math.Round(blur.YNorm * srcH)));
                    int bw = Math.Max(8, (int)Math.Round(blur.WidthNorm * srcW));
                    int bh = Math.Max(8, (int)Math.Round(blur.HeightNorm * srcH));
                    if (bx + bw > srcW) bw = srcW - bx;
                    if (by + bh > srcH) bh = srcH - by;

                    string enable = string.Format("between(t,{0},{1})", TimeFormat.Invariant(blur.StartSec), TimeFormat.Invariant(blur.EndSec));
                    string vMain = "vbm_" + bi;
                    string vCropSrc = "vbc_" + bi;
                    string vBlurred = "vbb_" + bi;
                    string vOut = "vbout_" + bi;
                    int strength = Math.Max(2, Math.Min(50, blur.Strength));

                    fc.AppendFormat("[{0}]split=2[{1}][{2}];", lastV, vMain, vCropSrc);
                    fc.AppendFormat("[{0}]crop={1}:{2}:{3}:{4},boxblur={5}:1[{6}];", vCropSrc, bw, bh, bx, by, strength, vBlurred);
                    fc.AppendFormat("[{0}][{1}]overlay={2}:{3}:enable='{4}'[{5}];", vMain, vBlurred, bx, by, enable, vOut);
                    lastV = vOut;
                }

                // 3) Crop, Rotation, Flip, Scale, FPS, Color, Fade
                var baseTransforms = new List<string>();
                if (project.Crop.Enabled)
                {
                    baseTransforms.Add(string.Format("crop={0}:{1}:{2}:{3}", cropW, cropH, cropX, cropY));
                }
                if (project.Crop.RotationDeg == 90) baseTransforms.Add("transpose=1");
                else if (project.Crop.RotationDeg == 180) baseTransforms.Add("hflip,vflip");
                else if (project.Crop.RotationDeg == 270) baseTransforms.Add("transpose=2");
                if (project.Crop.FlipH) baseTransforms.Add("hflip");
                if (project.Crop.FlipV) baseTransforms.Add("vflip");

                if (outW != rotatedW || outH != rotatedH)
                {
                    baseTransforms.Add(string.Format("scale={0}:{1}:flags=lanczos", outW, outH));
                }
                if (export.TargetFps > 0)
                {
                    baseTransforms.Add(string.Format("fps={0}", export.TargetFps));
                }
                else if (isGif)
                {
                    baseTransforms.Add("fps=15");
                }

                if (Math.Abs(project.Color.Brightness) > 0.001 ||
                    Math.Abs(project.Color.Contrast - 1.0) > 0.001 ||
                    Math.Abs(project.Color.Saturation - 1.0) > 0.001)
                {
                    baseTransforms.Add(string.Format("eq=brightness={0}:contrast={1}:saturation={2}",
                        TimeFormat.Invariant(project.Color.Brightness),
                        TimeFormat.Invariant(project.Color.Contrast),
                        TimeFormat.Invariant(project.Color.Saturation)));
                }

                if (project.Color.FadeInSec > 0.01)
                {
                    baseTransforms.Add(string.Format("fade=t=in:st=0:d={0}", TimeFormat.Invariant(project.Color.FadeInSec)));
                }
                if (project.Color.FadeOutSec > 0.01 && totalOutDur > project.Color.FadeOutSec)
                {
                    double st = Math.Max(0, totalOutDur - project.Color.FadeOutSec);
                    baseTransforms.Add(string.Format("fade=t=out:st={0}:d={1}", TimeFormat.Invariant(st), TimeFormat.Invariant(project.Color.FadeOutSec)));
                }

                if (baseTransforms.Count > 0)
                {
                    fc.AppendFormat("[{0}]{1}[vtrans];", lastV, string.Join(",", baseTransforms));
                    lastV = "vtrans";
                }

                // 4) Image Overlays (Timeline timestamps)
                for (int ii = 0; !orderedVisuals && ii < project.Images.Count; ii++)
                {
                    int inIdx = imageInputIndices[ii];
                    if (inIdx < 0) continue;
                    var img = project.Images[ii];
                    if (img.EndSec <= img.StartSec + 0.01) continue;

                    double nx = project.Crop.Enabled ? (img.XNorm - project.Crop.XNorm) / Math.Max(0.05, project.Crop.WidthNorm) : img.XNorm;
                    double ny = project.Crop.Enabled ? (img.YNorm - project.Crop.YNorm) / Math.Max(0.05, project.Crop.HeightNorm) : img.YNorm;
                    double nw = project.Crop.Enabled ? img.WidthNorm / Math.Max(0.05, project.Crop.WidthNorm) : img.WidthNorm;
                    double nh = project.Crop.Enabled ? img.HeightNorm / Math.Max(0.05, project.Crop.HeightNorm) : img.HeightNorm;

                    int iw = Math.Max(8, (int)Math.Round(nw * outW));
                    int ih = Math.Max(8, (int)Math.Round(nh * outH));
                    int ix = (int)Math.Round(nx * outW);
                    int iy = (int)Math.Round(ny * outH);

                    string imgPad = "img_" + ii;
                    string vOut = "vimg_" + ii;
                    string enable = string.Format("between(t,{0},{1})", TimeFormat.Invariant(img.StartSec), TimeFormat.Invariant(img.EndSec));

                    var transform = img.Transform == null ? new LayerTransform() : img.Transform.Copy();
                    transform.Opacity *= img.Opacity;
                    fc.AppendFormat("[{0}:v]null{1}[{2}];", inIdx, LayerTransformFilter.Shape(transform, iw, ih), imgPad);

                    bool isAnimGif = img.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                    string repeatOpts = isAnimGif ? "shortest=1:" : "repeatlast=1:";
                    fc.AppendFormat("[{0}][{1}]overlay={2}:{3}enable='{4}'[{5}];", lastV, imgPad,
                        LayerTransformFilter.Placement(transform, iw, ih, outW, outH, ix, iy), repeatOpts, enable, vOut);
                    lastV = vOut;
                }

                // 5) Text Overlays (Timeline timestamps)
                for (int ti = 0; !orderedVisuals && ti < project.Texts.Count; ti++)
                {
                    int inIdx = textInputIndices[ti];
                    var txt = project.Texts[ti];
                    if (txt.EndSec <= txt.StartSec + 0.01) continue;

                    double nx = project.Crop.Enabled ? (txt.XNorm - project.Crop.XNorm) / Math.Max(0.05, project.Crop.WidthNorm) : txt.XNorm;
                    double ny = project.Crop.Enabled ? (txt.YNorm - project.Crop.YNorm) / Math.Max(0.05, project.Crop.HeightNorm) : txt.YNorm;

                    int tx = (int)Math.Round(nx * outW);
                    int ty = (int)Math.Round(ny * outH);
                    string enable = string.Format("between(t,{0},{1})", TimeFormat.Invariant(txt.StartSec), TimeFormat.Invariant(txt.EndSec));
                    string vOut = "vtxt_" + ti;

                    if (txt.Transform != null && txt.Transform.HasEffect)
                    {
                        string textShape = "textshape_" + ti;
                        int tw = (int)textSizes[ti].Width, th = (int)textSizes[ti].Height;
                        fc.AppendFormat("[{0}:v]null{1}[{2}];", inIdx, LayerTransformFilter.Shape(txt.Transform, tw, th), textShape);
                        fc.AppendFormat("[{0}][{1}]overlay={2}:repeatlast=1:enable='{3}'[{4}];", lastV, textShape,
                            LayerTransformFilter.Placement(txt.Transform, tw, th, outW, outH, tx, ty), enable, vOut);
                    }
                    else
                    {
                        fc.AppendFormat("[{0}][{1}:v]overlay={2}:{3}:repeatlast=1:enable='{4}'[{5}];", lastV, inIdx, tx, ty, enable, vOut);
                    }
                    lastV = vOut;
                }

                if (export.HasCustomRange(project))
                {
                    double rangeFps = export.TargetFps > 0 ? export.TargetFps : (project.Source.Fps > 1 ? project.Source.Fps : 30);
                    fc.AppendFormat("[{0}]trim=start={1}:end={2},setpts=PTS-STARTPTS,fps={3}[vrange];",
                        lastV, TimeFormat.Invariant(export.RenderStart), TimeFormat.Invariant(export.RenderEnd ?? totalOutDur),
                        TimeFormat.Invariant(rangeFps));
                    lastV = "vrange";
                }

                if (isGif)
                {
                    fc.AppendFormat("[{0}]split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse[vfinal]", lastV);
                }
                else
                {
                    fc.AppendFormat("[{0}]format=yuv420p[vfinal]", lastV);
                }
            }

            // --- AUDIO FILTERGRAPH ---
            var tracks = isGif ? new List<AudioTrackInfo>() : project.OrderedAudioTracks().Where(t => t.Included).ToList();
            var audioPads = new List<string>();

            if (tracks.Count > 0)
            {
                if (!isAudioOnly) fc.Append(";");

                for (int t = 0; t < tracks.Count; t++)
                {
                    var tr = tracks[t];
                    var aClips = (tr.Clips != null) ? tr.Clips.Where(ac => ac.SourceDuration > 0.02).OrderBy(ac => ac.TimelineStart).ToList() : new List<AudioClipItem>();
                    bool fullSingle = (aClips.Count == 1 && aClips[0].GainFilter().Length == 0 && string.IsNullOrEmpty(aClips[0].SourceFilePath) && aClips[0].TimelineStart <= 0.02 &&
                        aClips[0].SourceStart <= 0.01 && aClips[0].SourceEnd >= project.Source.DurationSec - 0.05 &&
                        Math.Abs(aClips[0].Speed - 1.0) < 0.001 && Math.Abs(totalOutDur - project.Source.DurationSec) <= 0.05);

                    if (fullSingle)
                    {
                        fc.AppendFormat("[0:a:{0}]asetpts=PTS-STARTPTS[acat_{1}];", tr.AudioOrderIndex, t);
                    }
                    else if (aClips.Count == 0)
                    {
                        double silDur = Math.Max(0.2, totalOutDur);
                        fc.AppendFormat("anullsrc=r=48000:cl=stereo,atrim=start=0:end={0},asetpts=PTS-STARTPTS[acat_{1}];",
                            TimeFormat.Invariant(silDur), t);
                    }
                    else
                    {
                        var aConcatIns = new StringBuilder();
                        int aSegCount = 0;
                        double aCursor = 0.0;

                        for (int k = 0; k < aClips.Count; k++)
                        {
                            var ac = aClips[k];
                            if (ac.TimelineStart > aCursor + 0.02)
                            {
                                double gapDur = ac.TimelineStart - aCursor;
                                fc.AppendFormat("anullsrc=r=48000:cl=stereo,atrim=start=0:end={0},asetpts=PTS-STARTPTS[aseg_{1}_{2}];",
                                    TimeFormat.Invariant(gapDur), t, aSegCount);
                                aConcatIns.AppendFormat("[aseg_{0}_{1}]", t, aSegCount++);
                            }
                            int aInIdx = 0;
                            if (!string.IsNullOrEmpty(ac.SourceFilePath) && mediaInputMap.ContainsKey(ac.SourceFilePath))
                                aInIdx = mediaInputMap[ac.SourceFilePath];
                            int audioIndex = string.IsNullOrEmpty(ac.SourceFilePath) ? tr.AudioOrderIndex : ac.SourceAudioIndex;
                            string aStreamRef = string.Format("[{0}:a:{1}]", aInIdx, audioIndex);
                            string atempo = BuildAtempoChain(ac.Speed);
                            fc.AppendFormat("{0}atrim=start={1}:end={2},asetpts=PTS-STARTPTS{3},aformat=sample_rates=48000:channel_layouts=stereo[aseg_{4}_{5}];",
                                aStreamRef,
                                TimeFormat.Invariant(ac.SourceStart),
                                TimeFormat.Invariant(ac.SourceEnd),
                                atempo + ac.GainFilter(),
                                t, aSegCount);
                            aConcatIns.AppendFormat("[aseg_{0}_{1}]", t, aSegCount++);
                            aCursor = ac.TimelineEnd;
                        }

                        if (totalOutDur > aCursor + 0.03)
                        {
                            double tailGap = totalOutDur - aCursor;
                            fc.AppendFormat("anullsrc=r=48000:cl=stereo,atrim=start=0:end={0},asetpts=PTS-STARTPTS[aseg_{1}_{2}];",
                                TimeFormat.Invariant(tailGap), t, aSegCount);
                            aConcatIns.AppendFormat("[aseg_{0}_{1}]", t, aSegCount++);
                        }

                        fc.AppendFormat("{0}concat=n={1}:v=0:a=1,atrim=start=0:end={2},asetpts=PTS-STARTPTS[acat_{3}];",
                            aConcatIns.ToString(), aSegCount, TimeFormat.Invariant(Math.Max(0.1, totalOutDur)), t);
                    }

                    string lastA = "acat_" + t;
                    var aEffects = new List<string>();

                    if (Math.Abs(tr.Volume - 1.0) > 0.01)
                    {
                        aEffects.Add(string.Format("volume={0}", TimeFormat.Invariant(tr.Volume)));
                    }

                    foreach (var mute in project.AudioMutes)
                    {
                        if ((mute.TargetTrackIndex == -1 || mute.TargetTrackIndex == tr.AudioOrderIndex) &&
                            mute.EndSec > mute.StartSec + 0.01)
                        {
                            aEffects.Add(string.Format("volume=enable='between(t,{0},{1})':volume=0",
                                TimeFormat.Invariant(mute.StartSec), TimeFormat.Invariant(mute.EndSec)));
                        }
                    }

                    if (project.Color.FadeInSec > 0.01)
                    {
                        aEffects.Add(string.Format("afade=t=in:st=0:d={0}", TimeFormat.Invariant(project.Color.FadeInSec)));
                    }
                    if (project.Color.FadeOutSec > 0.01 && totalOutDur > project.Color.FadeOutSec)
                    {
                        double st = Math.Max(0, totalOutDur - project.Color.FadeOutSec);
                        aEffects.Add(string.Format("afade=t=out:st={0}:d={1}", TimeFormat.Invariant(st), TimeFormat.Invariant(project.Color.FadeOutSec)));
                    }

                    if (export.HasCustomRange(project))
                        aEffects.Add(string.Format("atrim=start={0}:end={1},asetpts=PTS-STARTPTS",
                            TimeFormat.Invariant(export.RenderStart), TimeFormat.Invariant(export.RenderEnd ?? totalOutDur)));

                    string aOutPad = "aout_" + t;
                    if (aEffects.Count > 0)
                    {
                        fc.AppendFormat("[{0}]{1}[{2}];", lastA, string.Join(",", aEffects), aOutPad);
                    }
                    else
                    {
                        fc.AppendFormat("[{0}]acopy[{1}];", lastA, aOutPad);
                    }
                    audioPads.Add(aOutPad);
                }

                if (export.AudioExportMode == AudioExportMode.MixdownSingleTrack && audioPads.Count > 1)
                {
                    var mixIns = new StringBuilder();
                    foreach (var p in audioPads) mixIns.AppendFormat("[{0}]", p);
                    fc.AppendFormat("{0}amix=inputs={1}:duration=longest:normalize=0[amixout]", mixIns.ToString(), audioPads.Count);
                    audioPads.Clear();
                    audioPads.Add("amixout");
                }
                else
                {
                    // Trim trailing semicolon cleanly
                    if (fc.Length > 0 && fc[fc.Length - 1] == ';') fc.Length--;
                }
            }

            string filterGraph = fc.ToString();
            if (filterGraph.Length < 24000)
            {
                args.AppendFormat("-filter_complex \"{0}\" ", filterGraph.Replace("\"", "\\\""));
            }
            else
            {
                string filterScriptPath = Path.Combine(tempDir, "filtergraph.txt");
                File.WriteAllText(filterScriptPath, filterGraph, new UTF8Encoding(false));
                args.AppendFormat("-/filter_complex \"{0}\" ", filterScriptPath);
            }

            // Stream mappings
            if (!isAudioOnly) args.Append("-map \"[vfinal]\" ");
            foreach (var ap in audioPads) args.AppendFormat("-map \"[{0}]\" ", ap);

            // Video Codec & Quality/Bitrate
            if (!isAudioOnly && !isGif)
            {
                string enc = export.Encoder;
                if (string.IsNullOrEmpty(enc) || enc == "auto") enc = "libx264";
                if (export.Format == "webm") enc = "libvpx-vp9";

                args.AppendFormat("-c:v {0} ", enc);

                if (export.VideoQualityMode == VideoQualityMode.CRF)
                {
                    if (enc == "libx264" || enc == "libx265")
                        args.AppendFormat("-crf {0} -preset medium ", export.VideoCrf);
                    else if (enc == "libvpx-vp9")
                        args.AppendFormat("-crf {0} -b:v 0 ", export.VideoCrf);
                    else if (enc.Contains("nvenc"))
                        args.AppendFormat("-cq {0} -preset p4 ", export.VideoCrf);
                    else if (enc.Contains("amf"))
                        args.AppendFormat("-rc cqp -qp_i {0} -qp_p {0} ", export.VideoCrf);
                    else if (enc.Contains("qsv"))
                        args.AppendFormat("-global_quality {0} ", export.VideoCrf);
                }
                else
                {
                    int vKbps = ComputeTargetVideoBitrateKbps(project, export);
                    args.AppendFormat("-b:v {0}k -maxrate {1}k -bufsize {2}k ", vKbps, (int)(vKbps * 1.4), vKbps * 2);
                    if (enc == "libx264" || enc == "libx265") args.Append("-preset medium ");
                    else if (enc.Contains("nvenc")) args.Append("-preset p4 ");
                }
            }

            // Audio Codec & Bitrate
            if (audioPads.Count > 0)
            {
                string aCodec = "aac";
                if (export.Format == "webm") aCodec = "libopus";
                else if (export.Format == "mp3") aCodec = "libmp3lame";
                else if (export.AudioCodecMode == AudioCodecMode.Opus) aCodec = "libopus";
                else if (export.AudioCodecMode == AudioCodecMode.MP3) aCodec = "libmp3lame";
                else if (export.AudioCodecMode == AudioCodecMode.FLAC && export.Format == "mkv") aCodec = "flac";

                args.AppendFormat("-c:a {0} ", aCodec);
                if (aCodec != "flac")
                {
                    args.AppendFormat("-b:a {0}k ", Math.Max(32, export.AudioBitrateKbps));
                }

                if (isMp4OrMov) args.Append("-movflags use_metadata_tags+faststart ");

                if (export.AudioExportMode == AudioExportMode.KeepSeparateTracks)
                {
                    AppendAudioTrackMetadata(args, tracks);
                }
                else
                {
                    args.Append("-metadata:s:a:0 title=\"Mixed Audio\" -metadata:s:a:0 handler_name=\"Mixed Audio\" ");
                }
            }

            args.AppendFormat("\"{0}\"", export.OutputPath);

            await ExecuteFfmpegWithProgressAsync(ffmpeg, args.ToString(), export.OutputDuration(project), "Rendering & exporting...", progress, ct);
        }

        private static bool ComposeAllVisuals(EditorProject project)
        {
            return project.HasCustomVisualOrder() ||
                project.Images.Any(i => i.Transform != null && i.Transform.IsAnimated) ||
                project.Texts.Any(t => t.Transform != null && t.Transform.IsAnimated);
        }

        private static string AppendTransformedBlur(StringBuilder graph, string input, BlurBox blur, int index, int width, int height)
        {
            var transform = blur.Transform;
            double w = blur.WidthNorm * width;
            double h = blur.HeightNorm * height;
            double x = blur.XNorm * width + w * transform.AnchorX + transform.OffsetX * width;
            double y = blur.YNorm * height + h * transform.AnchorY + transform.OffsetY * height;
            double angle = LayerTransformFilter.Radians(transform);
            string dx = "(X-(" + LayerTransformFilter.Number(x) + "))";
            string dy = "(Y-(" + LayerTransformFilter.Number(y) + "))";
            string sin = LayerTransformFilter.Number(Math.Sin(angle));
            string cos = LayerTransformFilter.Number(Math.Cos(angle));
            string alpha = string.Format("255*{0}*between({1}*{2}+{3}*{4},{5},{6})*between({3}*{2}-{1}*{4},{7},{8})",
                LayerTransformFilter.Number(transform.Opacity), dx, cos, dy, sin,
                LayerTransformFilter.Number(-w * transform.AnchorX * transform.UniformScale * transform.ScaleX),
                LayerTransformFilter.Number(w * (1 - transform.AnchorX) * transform.UniformScale * transform.ScaleX),
                LayerTransformFilter.Number(-h * transform.AnchorY * transform.UniformScale * transform.ScaleY),
                LayerTransformFilter.Number(h * (1 - transform.AnchorY) * transform.UniformScale * transform.ScaleY));
            if (transform.IsAnimated)
                alpha = LayerTransformFilter.AnimatedBlurAlpha(transform, Math.Max(1, (int)w), Math.Max(1, (int)h), width, height,
                    blur.XNorm * width, blur.YNorm * height, blur.StartSec);
            string output = "blurtransform" + index;
            graph.AppendFormat("[{0}]split=2[blurbase{1}][blurinput{1}];", input, index);
            graph.AppendFormat("[blurinput{0}]trim=start={1}:end={2},boxblur={3}:1,format=yuva444p,geq=lum='p(X,Y)':cb='p(X,Y)':cr='p(X,Y)':a='{4}'[blurmask{0}];",
                index, LayerTransformFilter.Number(blur.StartSec), LayerTransformFilter.Number(blur.EndSec),
                Math.Max(1, Math.Min(blur.Strength, Math.Min(width, height) / 4)), alpha);
            graph.AppendFormat("[blurbase{0}][blurmask{0}]overlay=eof_action=pass:repeatlast=0[{1}];", index, output);
            return output;
        }

        private static void AppendTransformedVideo(StringBuilder graph, EditorProject project,
            Dictionary<string, int> inputs, int width, int height, double duration,
            List<int> imageInputs, List<int> textInputs, List<System.Windows.Size> textSizes)
        {
            double fps = project.Source.Fps > 1 ? project.Source.Fps : 30;
            graph.AppendFormat("color=c=black:s={0}x{1}:r={2}:d={3},setsar=1[comp0];", width, height,
                LayerTransformFilter.Number(fps), LayerTransformFilter.Number(duration));
            int index = 0;
            foreach (string layer in project.OrderedVisualLayers().AsEnumerable().Reverse())
            {
                if (layer.StartsWith("v:", StringComparison.Ordinal))
                {
                    int group = int.Parse(layer.Substring(2), CultureInfo.InvariantCulture);
                    foreach (var clip in project.Clips.Where(c => c.VideoTrack == group && c.SourceDuration > 0.001))
                    {
                        int input;
                        if (!inputs.TryGetValue(clip.SourceFilePath ?? project.Source.FilePath, out input))
                            throw new FileNotFoundException("A video layer could not be opened.", clip.SourceFilePath);
                        var transform = clip.Transform == null ? new LayerTransform() : clip.Transform.Copy();
                        string zoom = LayerTransformFilter.AnimatedZoom(clip, width, height, fps);
                        bool animated = transform.IsAnimated;
                        string shape;
                        if (animated)
                        {
                            string time = "(" + LayerTransformFilter.Number(clip.SourceStart) + "+" + LayerTransformFilter.Number(clip.Speed) + "*T)";
                            shape = LayerTransformFilter.AnimatedShape(transform, width, height, width, height,
                                0, 0, time, clip.ScalePercent / 100);
                        }
                        else
                        {
                            transform.ScaleX *= clip.ScalePercent / 100;
                            transform.ScaleY *= clip.ScalePercent / 100;
                            shape = LayerTransformFilter.Shape(transform, width, height);
                        }
                        graph.AppendFormat("[{0}:v]trim=start={1}:end={2},setpts=(PTS-STARTPTS)/{3},{4}{5}{6},setpts=PTS-STARTPTS+{7}/TB[shape{8}];",
                            input, LayerTransformFilter.Number(clip.SourceStart), LayerTransformFilter.Number(clip.SourceEnd),
                            LayerTransformFilter.Number(clip.Speed), LayerTransformFilter.Fit(width, height), zoom,
                            shape, LayerTransformFilter.Number(clip.TimelineStart), index);
                        AppendOrderedOverlay(graph, transform, width, height, width, height, 0, 0,
                            clip.TimelineStart, clip.TimelineEnd, false, index++, animated);
                    }
                }
                else if (ComposeAllVisuals(project))
                {
                    if (layer.StartsWith("i:", StringComparison.Ordinal))
                    {
                        int i = project.Images.FindIndex(item => item.Id == layer.Substring(2));
                        var img = project.Images[i];
                        if (imageInputs[i] < 0 || img.EndSec <= img.StartSec) continue;
                        int w = Math.Max(2, (int)Math.Round(img.WidthNorm * width));
                        int h = Math.Max(2, (int)Math.Round(img.HeightNorm * height));
                        var t = img.Transform == null ? new LayerTransform() : img.Transform.Copy();
                        AppendStillLayer(graph, imageInputs[i], t, w, h, width, height, img.XNorm * width,
                            img.YNorm * height, img.StartSec, img.EndSec, img.Opacity, fps, index++,
                            img.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase));
                    }
                    else
                    {
                        int i = project.Texts.FindIndex(item => item.Id == layer.Substring(2));
                        var txt = project.Texts[i];
                        if (txt.EndSec <= txt.StartSec) continue;
                        int w = (int)textSizes[i].Width, h = (int)textSizes[i].Height;
                        var t = txt.Transform ?? new LayerTransform();
                        AppendStillLayer(graph, textInputs[i], t, w, h, width, height, txt.XNorm * width,
                            txt.YNorm * height, txt.StartSec, txt.EndSec, 1, fps, index++, false);
                    }
                }
            }
            graph.AppendFormat("[comp{0}]format=yuv420p[vcat];", index);
        }

        private static void AppendStillLayer(StringBuilder graph, int input, LayerTransform t, int w, int h,
            int width, int height, double x, double y, double start, double end, double opacity, double fps, int index, bool animatedMedia)
        {
            if (t.IsAnimated)
            {
                string shape = LayerTransformFilter.AnimatedShape(t, w, h, width, height, x, y, "T", 1, opacity);
                string repeat = animatedMedia ? "" : "loop=loop=-1:size=1:start=0,";
                graph.AppendFormat("[{0}:v]{1}setpts=N/{2}/TB,trim=duration={3}{4},setpts=PTS+{5}/TB[shape{6}];",
                    input, repeat, LayerTransformFilter.Number(fps), LayerTransformFilter.Number(end - start),
                    shape, LayerTransformFilter.Number(start), index);
                AppendOrderedOverlay(graph, t, w, h, width, height, x, y, start, end, true, index, true);
            }
            else
            {
                t.Opacity *= opacity;
                graph.AppendFormat("[{0}:v]null{1}[shape{2}];", input, LayerTransformFilter.Shape(t, w, h), index);
                AppendOrderedOverlay(graph, t, w, h, width, height, x, y, start, end, true, index);
            }
        }

        private static void AppendOrderedOverlay(StringBuilder graph, LayerTransform transform, int w, int h,
            int frameW, int frameH, double x, double y, double start, double end, bool repeat, int index, bool fullFrame = false)
        {
            graph.AppendFormat("[comp{0}][shape{0}]overlay={1}:{2}:enable='gte(t,{3})*lt(t,{4})'[comp{5}];",
                index, fullFrame ? "x=0:y=0" : LayerTransformFilter.Placement(transform, w, h, frameW, frameH, x, y),
                repeat ? "repeatlast=1" : "eof_action=pass:repeatlast=0",
                LayerTransformFilter.Number(start), LayerTransformFilter.Number(end), index + 1);
        }

        private static void AppendAudioTrackMetadata(StringBuilder args, List<AudioTrackInfo> tracks)
        {
            for (int i = 0; i < tracks.Count; i++)
            {
                var tr = tracks[i];
                if (!string.IsNullOrWhiteSpace(tr.Title))
                {
                    string esc = EscapeMeta(tr.Title.Trim());
                    args.AppendFormat("-metadata:s:a:{0} title=\"{1}\" -metadata:s:a:{0} handler_name=\"{1}\" ", i, esc);
                }
                if (!string.IsNullOrWhiteSpace(tr.Language))
                {
                    args.AppendFormat("-metadata:s:a:{0} language=\"{1}\" ", i, EscapeMeta(tr.Language.Trim()));
                }
            }
        }

        private async Task ExecuteFfmpegSimpleAsync(string ffmpeg, string arguments, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using (var proc = Process.Start(psi))
            using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
            {
                string err = await proc.StandardError.ReadToEndAsync();
                proc.WaitForExit();
                ct.ThrowIfCancellationRequested();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException("FFmpeg error: " + err);
            }
        }

        private async Task ExecuteFfmpegWithProgressAsync(
            string ffmpeg,
            string arguments,
            double totalOutDur,
            string label,
            IProgress<ExportProgress> progress,
            CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            var errLog = new StringBuilder();
            using (var proc = Process.Start(psi))
            using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
            {
                var errTask = Task.Run(async () =>
                {
                    string l;
                    while ((l = await proc.StandardError.ReadLineAsync()) != null)
                    {
                        errLog.AppendLine(l);
                    }
                });

                double curTime = 0;
                string speedStr = "";
                string line;
                while ((line = await proc.StandardOutput.ReadLineAsync()) != null)
                {
                    if (line.StartsWith("out_time_us="))
                    {
                        long us;
                        if (long.TryParse(line.Substring("out_time_us=".Length), out us) && us >= 0)
                        {
                            curTime = us / 1000000.0;
                        }
                    }
                    else if (line.StartsWith("speed="))
                    {
                        speedStr = line.Substring("speed=".Length).Trim();
                    }
                    else if (line.StartsWith("progress="))
                    {
                        string state = line.Substring("progress=".Length).Trim();
                        double pct = totalOutDur > 0 ? Math.Min(99.5, (curTime / totalOutDur) * 100.0) : 0;
                        if (state == "end") pct = 100.0;
                        if (progress != null)
                        {
                            progress.Report(new ExportProgress
                            {
                                Percent = pct,
                                CurrentSeconds = curTime,
                                TotalSeconds = totalOutDur,
                                Speed = speedStr,
                                StatusText = state == "end"
                                    ? "Export completed!"
                                    : string.Format("{0} ({1:0}% | {2})", label, pct, string.IsNullOrEmpty(speedStr) ? "..." : speedStr)
                            });
                        }
                    }
                }

                await errTask;
                proc.WaitForExit();
                ct.ThrowIfCancellationRequested();

                if (proc.ExitCode != 0)
                {
                    string fullErr = errLog.ToString();
                    string tail = fullErr.Length > 800 ? fullErr.Substring(fullErr.Length - 800) : fullErr;
                    throw new InvalidOperationException("FFmpeg export failed:\n" + tail);
                }
            }
        }
    }
}
