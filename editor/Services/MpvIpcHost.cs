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
        private readonly System.Collections.Concurrent.BlockingCollection<object[]> _commands =
            new System.Collections.Concurrent.BlockingCollection<object[]>();
        private bool _hasViewportZoom;
        private double _commandedSpeed = 1;
        private string _previewVideoFilter = "";
        private string _previewAudioSignature;
        private CancellationTokenSource _cts;
        private readonly string _pipeName;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();

        public double CurrentTime { get; private set; }
        public bool IsPaused { get; private set; }
        public double Duration { get; private set; }

        private string _observedPath;
        private List<string> _lastAudioNames;
        public event Action<string, List<string>> AudioNamesChanged;

        public event Action<double> TimeChanged;
        public event Action FileLoaded;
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
                "--vo=gpu-next --gpu-api=d3d11 --hwdec=auto-copy --pause=yes --idle=yes " +
                "--input-ipc-server=\"{1}\" --start={2} \"{3}\"",
                widHandle.ToInt64(),
                pipePath,
                TimeFormat.Invariant(Math.Max(0, startTimeSec)),
                filePath);

            string zoomScript = MediaProbeService.FindToolPath(@"portable_config\scripts\video_zoom.lua");
            _hasViewportZoom = File.Exists(zoomScript);
            if (_hasViewportZoom)
                args = "--script=\"" + zoomScript + "\" --script-opts=video_zoom-preview=yes " + args;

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
            Task.Run(() => WriteLoop(_writer, token), token);

            // Observe key properties
            SendCommand("observe_property", 1, "time-pos");
            SendCommand("observe_property", 2, "pause");
            SendCommand("observe_property", 3, "duration");
            SendCommand("observe_property", 4, "path");
            SendCommand("observe_property", 5, "track-list");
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
                        if (dict.TryGetValue("event", out evObj) && Convert.ToString(evObj) == "file-loaded")
                        {
                            var cb = FileLoaded;
                            if (cb != null) cb();
                        }
                        else if (Convert.ToString(evObj) == "property-change")
                        {
                            string name = dict.ContainsKey("name") ? Convert.ToString(dict["name"]) : "";
                            object data = dict.ContainsKey("data") ? dict["data"] : null;
                            if (name == "path")
                            {
                                _observedPath = Convert.ToString(data);
                                _lastAudioNames = null;
                            }
                            else if (name == "track-list" && data is System.Collections.IEnumerable)
                            {
                                PublishAudioNames((System.Collections.IEnumerable)data);
                            }
                            else if (name == "time-pos" && data != null)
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

        private void PublishAudioNames(System.Collections.IEnumerable tracks)
        {
            var names = new List<string>();
            foreach (object value in tracks)
            {
                var track = value as Dictionary<string, object>;
                object type, title, external;
                if (track == null || !track.TryGetValue("type", out type) || Convert.ToString(type) != "audio" ||
                    (track.TryGetValue("external", out external) && external is bool && (bool)external)) continue;
                string name = track.TryGetValue("title", out title) ? Convert.ToString(title) : null;
                names.Add(MediaProbeService.IsGenericAudioHandler(name) ? null : name);
            }
            if (_lastAudioNames != null && System.Linq.Enumerable.SequenceEqual(names, _lastAudioNames)) return;
            _lastAudioNames = names;
            var callback = AudioNamesChanged;
            if (callback != null) callback(_observedPath, names);
        }

        private void WriteLoop(StreamWriter writer, CancellationToken token)
        {
            var serializer = new JavaScriptSerializer();
            try
            {
                foreach (var command in _commands.GetConsumingEnumerable(token))
                    writer.WriteLine(serializer.Serialize(new Dictionary<string, object> { { "command", command } }));
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public void SendCommand(params object[] args)
        {
            if (_writer == null || _commands.IsAddingCompleted) return;
            try { _commands.Add(args); }
            catch (InvalidOperationException) { }
        }

        public void Play() { SendCommand("set_property", "pause", false); }
        public void Pause() { SendCommand("set_property", "pause", true); }
        public void TogglePause() { SendCommand("cycle", "pause"); }
        public void StopAndUnload() { SendCommand("stop"); }

        public void LoadFile(string path, double startSec = 0, bool pause = true)
        {
            SendCommand("set_property", "start", TimeFormat.Invariant(Math.Max(0, startSec)));
            SendCommand("loadfile", path, "replace");
            SendCommand("set_property", "pause", pause);
        }

        public void SeekAbsolute(double seconds, bool exact = true)
        {
            SendCommand("seek", seconds, exact ? "absolute+exact" : "absolute+keyframes");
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
            if (Math.Abs(_commandedSpeed - speed) < 0.001) return;
            _commandedSpeed = speed;
            SendCommand("set_property", "speed", speed);
        }

        public void SetVolume(double vol0To100)
        {
            SendCommand("set_property", "volume", vol0To100);
        }

        private double _previewZoom;
        private double _previewPanX;
        private double _previewPanY;
        public void SetAnimatedZoom(double percent)
        {
            SetVideoZoomAndPan(Math.Max(100, percent) / 100.0, 0, 0);
        }

        public void SetVideoZoomAndPan(double scaleFactor, double offsetXNorm, double offsetYNorm)
        {
            double s = Math.Max(0.05, scaleFactor);
            double value = Math.Log(s, 2.0);
            double px = offsetXNorm / s;
            double py = offsetYNorm / s;
            if (Math.Abs(value - _previewZoom) >= 0.0002)
            {
                _previewZoom = value;
                SendCommand("set_property", _hasViewportZoom ? "user-data/solo-editor-clip-zoom" : "video-zoom", value);
            }
            if (Math.Abs(px - _previewPanX) >= 0.0002 || Math.Abs(py - _previewPanY) >= 0.0002)
            {
                _previewPanX = px;
                _previewPanY = py;
                if (_hasViewportZoom)
                {
                    SendCommand("set_property", "user-data/solo-editor-clip-pan",
                        new Dictionary<string, object> { { "x", px }, { "y", py } });
                }
                else
                {
                    SendCommand("set_property", "video-pan-x", px);
                    SendCommand("set_property", "video-pan-y", py);
                }
            }
        }

        public void ApplyVideoFilter(string graph, bool refreshPausedFrame = false)
        {
            if (graph == _previewVideoFilter) return;
            _previewVideoFilter = graph;
            SendCommand("vf", "set", string.IsNullOrEmpty(graph) ? "" : "lavfi=[" + graph + "]");
            if (refreshPausedFrame && IsPaused) SendCommand("seek", 0, "relative+exact");
        }

        public void InvalidateAudioMix()
        {
            _previewAudioSignature = null;
        }

        public void ApplyMultiTrackAudio(List<AudioTrackInfo> tracks)
        {
            var active = tracks.FindAll(t => t.Included);
            var signature = new StringBuilder();
            foreach (var track in active)
                signature.Append(track.AudioOrderIndex).Append(':').Append(TimeFormat.Invariant(track.Volume)).Append(track.PreviewGainFilter).Append(';');
            if (signature.ToString() == _previewAudioSignature) return;
            _previewAudioSignature = signature.ToString();

            if (active.Count <= 1 && (active.Count == 0 || (active[0].Volume == 1 && string.IsNullOrEmpty(active[0].PreviewGainFilter))))
            {
                SendCommand("set_property", "lavfi-complex", "");
                SendCommand("set_property", "aid", active.Count == 0 ? (object)"no" : active[0].AudioOrderIndex + 1);
                return;
            }

            var graph = new StringBuilder();
            var inputs = new StringBuilder();
            for (int i = 0; i < active.Count; i++)
            {
                int aid = active[i].AudioOrderIndex + 1;
                graph.AppendFormat("[aid{0}]volume={1}{2}[a{3}];", aid,
                    TimeFormat.Invariant(active[i].Volume), active[i].PreviewGainFilter, i);
                inputs.AppendFormat("[a{0}]", i);
            }
            if (active.Count == 1) graph.Append("[a0]anull[ao]");
            else graph.AppendFormat("{0}amix=inputs={1}:duration=longest:normalize=0[ao]", inputs, active.Count);

            SendCommand("set_property", "lavfi-complex", graph.ToString());
        }

        public void Dispose()
        {
            SendCommand("quit");
            _commands.CompleteAdding();
            try { if (_cts != null) _cts.Cancel(); } catch { }
            try { if (_pipe != null) _pipe.Dispose(); } catch { }
            try { if (_writer != null) _writer.Dispose(); } catch { }
            try { if (_reader != null) _reader.Dispose(); } catch { }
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
