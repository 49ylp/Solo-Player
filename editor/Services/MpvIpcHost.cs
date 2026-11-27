using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SoloEditor.Models;

namespace SoloEditor.Services
{
    public class MpvIpcHost : IDisposable
    {
        private Process _mpvProc;
        private NamedPipeClientStream _pipe;
        private StreamWriter _writer;
        private StreamReader _reader;
        private readonly object _writeLock = new object();
        private CancellationTokenSource _cts;
        private readonly string _pipeName;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public double CurrentTime { get; private set; }
        public bool IsPaused { get; private set; }
        public double Duration { get; private set; }

        public event Action<double> TimeChanged;
        public event Action<bool> PauseChanged;

        public MpvIpcHost()
        {
            _pipeName = "soloeditor_" + Process.GetCurrentProcess().Id + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            IsPaused = true;
        }

        public async Task StartAsync(IntPtr widHandle, string filePath, double startTimeSec)
        {
            string mpvExe = MediaProbeService.FindToolPath("mpv.exe");
            if (!File.Exists(mpvExe))
            {
                mpvExe = MediaProbeService.FindToolPath("SoloPlayer.exe");
            }

            string pipePath = @"\\.\pipe\" + _pipeName;
            string args = string.Format(
                "--wid={0} --no-config --osc=no --osd-bar=no --border=no --keep-open=yes --hr-seek=yes " +
                "--vo=gpu-next --gpu-api=d3d11 --hwdec=auto-safe --pause=yes --idle=yes " +
                "--input-ipc-server=\"{1}\" --start={2} \"{3}\"",
                widHandle.ToInt64(),
                pipePath,
                TimeFormat.Invariant(Math.Max(0, startTimeSec)),
                filePath);

            var psi = new ProcessStartInfo
            {
                FileName = mpvExe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            _mpvProc = Process.Start(psi);
            _cts = new CancellationTokenSource();

            // Wait for named pipe to be ready
            Exception lastErr = null;
            for (int attempt = 0; attempt < 40; attempt++)
            {
                bool failed = false;
                try
                {
                    var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    pipe.Connect(250);
                    _pipe = pipe;
                    _writer = new StreamWriter(_pipe, new UTF8Encoding(false)) { AutoFlush = true };
                    _reader = new StreamReader(_pipe, Encoding.UTF8);
                    break;
                }
                catch (Exception ex)
                {
                    lastErr = ex;
                    failed = true;
                }
                if (failed) await Task.Delay(100);
            }

            if (_pipe == null || !_pipe.IsConnected)
            {
                throw new InvalidOperationException("Failed to connect to mpv preview IPC.", lastErr);
            }

            // Start reader loop
            var token = _cts.Token;
            Task.Run(() => ReadLoop(token), token);

            // Observe key properties
            SendCommand("observe_property", 1, "time-pos");
            SendCommand("observe_property", 2, "pause");
            SendCommand("observe_property", 3, "duration");
        }

        private void ReadLoop(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested && _reader != null)
                {
                    string line = _reader.ReadLine();
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    try
                    {
                        var dict = _json.DeserializeObject(line) as Dictionary<string, object>;
                        if (dict == null) continue;
                        object evObj;
                        if (dict.TryGetValue("event", out evObj) && Convert.ToString(evObj) == "property-change")
                        {
                            string name = dict.ContainsKey("name") ? Convert.ToString(dict["name"]) : "";
                            object data = dict.ContainsKey("data") ? dict["data"] : null;
                            if (name == "time-pos" && data != null)
                            {
                                double t = Convert.ToDouble(data, CultureInfo.InvariantCulture);
                                CurrentTime = t;
                                var cb = TimeChanged;
                                if (cb != null) cb(t);
                            }
                            else if (name == "pause" && data != null)
                            {
                                bool p = Convert.ToBoolean(data);
                                IsPaused = p;
                                var cb = PauseChanged;
                                if (cb != null) cb(p);
                            }
                            else if (name == "duration" && data != null)
                            {
                                Duration = Convert.ToDouble(data, CultureInfo.InvariantCulture);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        public void SendCommand(params object[] args)
        {
            if (_writer == null) return;
            try
            {
                string payload = _json.Serialize(new Dictionary<string, object> { { "command", args } });
                lock (_writeLock)
                {
                    if (_writer != null)
                    {
                        _writer.WriteLine(payload);
                    }
                }
            }
            catch { }
        }

        public void Play() { SendCommand("set_property", "pause", false); }
        public void Pause() { SendCommand("set_property", "pause", true); }
        public void TogglePause() { SendCommand("cycle", "pause"); }
        public void StopAndUnload() { SendCommand("stop"); }

        public void LoadFile(string path, double startSec = 0)
        {
            SendCommand("set_property", "start", TimeFormat.Invariant(Math.Max(0, startSec)));
            SendCommand("loadfile", path, "replace");
            SendCommand("set_property", "pause", true);
        }

        public void SeekAbsolute(double seconds)
        {
            SendCommand("seek", seconds, "absolute+exact");
        }

        public void SeekRelative(double deltaSeconds)
        {
            SendCommand("seek", deltaSeconds, "relative+exact");
        }

        public void FrameStep() { SendCommand("frame-step"); }
        public void FrameBackStep() { SendCommand("frame-back-step"); }

        public void SetSpeed(double speed)
        {
            if (speed < 0.25) speed = 0.25;
            if (speed > 4.0) speed = 4.0;
            SendCommand("set_property", "speed", speed);
        }

        public void SetVolume(double vol0To100)
        {
            SendCommand("set_property", "volume", vol0To100);
        }

        public void ApplyMultiTrackAudio(List<AudioTrackInfo> tracks)
        {
            var active = new List<AudioTrackInfo>();
            foreach (var tr in tracks)
            {
                if (tr.Included) active.Add(tr);
            }

            if (active.Count == 0)
            {
                SendCommand("set_property", "lavfi-complex", "");
                SendCommand("set_property", "aid", "no");
                return;
            }

            if (active.Count == 1)
            {
                SendCommand("set_property", "lavfi-complex", "");
                SendCommand("set_property", "aid", active[0].AudioOrderIndex + 1);
                return;
            }

            // Build amix graph matching Solo Player's audio_mixer
            var sb = new StringBuilder();
            var inputs = new StringBuilder();
            for (int i = 0; i < active.Count; i++)
            {
                int aid = active[i].AudioOrderIndex + 1;
                string volStr = TimeFormat.Invariant(active[i].Volume);
                sb.AppendFormat("[aid{0}]volume={1}[a{2}];", aid, volStr, i);
                inputs.AppendFormat("[a{0}]", i);
            }
            sb.AppendFormat("{0}amix=inputs={1}:duration=longest:normalize=0[ao]", inputs.ToString(), active.Count);

            SendCommand("set_property", "aid", "no");
            SendCommand("set_property", "lavfi-complex", sb.ToString());
        }

        public void Dispose()
        {
            try { if (_cts != null) _cts.Cancel(); } catch { }
            try { SendCommand("quit"); } catch { }
            try { if (_writer != null) _writer.Dispose(); } catch { }
            try { if (_reader != null) _reader.Dispose(); } catch { }
            try { if (_pipe != null) _pipe.Dispose(); } catch { }
            _writer = null;
            _reader = null;
            _pipe = null;
            try
            {
                if (_mpvProc != null && !_mpvProc.HasExited)
                {
                    if (!_mpvProc.WaitForExit(500)) _mpvProc.Kill();
                }
            }
            catch { }
        }
    }
}
