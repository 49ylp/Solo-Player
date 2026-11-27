using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SoloEditor.Services
{
    public static class WaveformService
    {
        /// <summary>
        /// Extracts normalized amplitude peaks (0..1) for a specific audio stream index using ffmpeg.exe.
        /// Runs quickly at 250 Hz mono PCM and downsamples into targetBuckets.
        /// </summary>
        public static async Task<float[]> ExtractTrackPeaksAsync(string filePath, int audioOrderIndex, int targetBuckets = 900)
        {
            return await Task.Run(() =>
            {
                try
                {
                    string ffmpeg = MediaProbeService.FindToolPath("ffmpeg.exe");
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        Arguments = string.Format("-hide_banner -loglevel error -i \"{0}\" -map 0:a:{1} -ac 1 -ar 250 -f s16le pipe:1",
                            filePath, audioOrderIndex),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };

                    var samples = new List<float>(4096);
                    using (var proc = Process.Start(psi))
                    {
                        using (var ms = new MemoryStream())
                        {
                            proc.StandardOutput.BaseStream.CopyTo(ms);
                            proc.WaitForExit(15000);
                            byte[] raw = ms.ToArray();
                            int count = raw.Length / 2;
                            for (int i = 0; i < count; i++)
                            {
                                short s = BitConverter.ToInt16(raw, i * 2);
                                float norm = Math.Abs(s / 32768.0f);
                                samples.Add(norm);
                            }
                        }
                    }

                    if (samples.Count == 0) return new float[0];
                    int buckets = Math.Min(targetBuckets, Math.Max(40, samples.Count));
                    var peaks = new float[buckets];
                    double step = (double)samples.Count / buckets;

                    float maxGlobal = 0.01f;
                    for (int b = 0; b < buckets; b++)
                    {
                        int start = (int)(b * step);
                        int end = Math.Min(samples.Count, (int)((b + 1) * step));
                        float p = 0f;
                        for (int k = start; k < end; k++)
                        {
                            if (samples[k] > p) p = samples[k];
                        }
                        peaks[b] = p;
                        if (p > maxGlobal) maxGlobal = p;
                    }

                    // Normalize cleanly so quiet tracks are still clearly visible
                    if (maxGlobal > 0.02f && maxGlobal < 0.85f)
                    {
                        float gain = 0.9f / maxGlobal;
                        for (int b = 0; b < buckets; b++)
                        {
                            peaks[b] = Math.Min(1.0f, peaks[b] * gain);
                        }
                    }
                    return peaks;
                }
                catch
                {
                    return new float[0];
                }
            });
        }
    }
}
