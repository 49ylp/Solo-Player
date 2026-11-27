using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;

namespace SoloEditor.Services
{
    public static class WaveformService
    {
        /// <summary>
        /// Extracts accurate normalized amplitude peaks (0..1) for an audio track using ffmpeg.exe.
        /// Decodes at 8000 Hz mono s16le so voices, game audio transients, and clicks are preserved faithfully,
        /// while truly silent tracks stay flat instead of amplifying background hiss.
        /// </summary>
        public static async Task<float[]> ExtractTrackPeaksAsync(string filePath, int audioOrderIndex, int targetBuckets = 4000)
        {
            return await Task.Run(() =>
            {
                try
                {
                    string ffmpeg = MediaProbeService.FindToolPath("ffmpeg.exe");
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        Arguments = string.Format("-hide_banner -loglevel error -i \"{0}\" -map 0:a:{1} -ac 1 -ar 8000 -f s16le pipe:1",
                            filePath, audioOrderIndex),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };

                    byte[] raw;
                    using (var proc = Process.Start(psi))
                    {
                        using (var ms = new MemoryStream())
                        {
                            proc.StandardOutput.BaseStream.CopyTo(ms);
                            proc.WaitForExit(20000);
                            raw = ms.ToArray();
                        }
                    }

                    int totalSamples = raw.Length / 2;
                    if (totalSamples <= 0) return new float[0];

                    int buckets = Math.Min(targetBuckets, Math.Max(60, totalSamples));
                    var peaks = new float[buckets];
                    double step = (double)totalSamples / buckets;

                    float maxGlobal = 0f;
                    for (int b = 0; b < buckets; b++)
                    {
                        int start = (int)(b * step);
                        int end = Math.Min(totalSamples, Math.Max(start + 1, (int)((b + 1) * step)));
                        float maxAbs = 0f;
                        double sumSq = 0.0;
                        int n = 0;

                        for (int k = start; k < end; k++)
                        {
                            int bi = k * 2;
                            short s = (short)(raw[bi] | (raw[bi + 1] << 8));
                            float v = Math.Abs(s == short.MinValue ? 32768f : (float)s) / 32768.0f;
                            if (v > maxAbs) maxAbs = v;
                            sumSq += v * v;
                            n++;
                        }

                        float rms = n > 0 ? (float)Math.Sqrt(sumSq / n) : 0f;
                        // Blend transient peak with RMS energy for authentic CapCut / AE waveform appearance
                        float combined = maxAbs * 0.65f + rms * 0.55f;
                        if (combined > 1.0f) combined = 1.0f;
                        peaks[b] = combined;
                        if (combined > maxGlobal) maxGlobal = combined;
                    }

                    // Only gently normalize when track actually contains real signal (> -30 dB), keep dead-quiet tracks flat
                    if (maxGlobal > 0.03f && maxGlobal < 0.78f)
                    {
                        float gain = Math.Min(3.5f, 0.88f / maxGlobal);
                        for (int b = 0; b < buckets; b++)
                        {
                            peaks[b] = Math.Min(1.0f, peaks[b] * gain);
                        }
                    }
                    else if (maxGlobal <= 0.03f)
                    {
                        // Keep quiet noise floor near zero visually
                        for (int b = 0; b < buckets; b++)
                        {
                            if (peaks[b] < 0.008f) peaks[b] = 0f;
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
