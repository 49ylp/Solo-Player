using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SoloEditor.Models;

namespace SoloEditor.UI
{
    public class TimelineControl : Grid
    {
        private const double LeftColWidth = 258.0;
        private const double RulerHeight = 45.0;
        private const double ZoomBarHeight = 32.0;
        private const double RowHeight = 38.0;
        private const double AudioRowHeight = 42.0;
        private Slider _activePropertySlider;
        private const double PropertyRowHeight = 29.0;

        private EditorProject _project;
        private double _currentTimelineTime;
        private string _selectedId = "";
        private readonly HashSet<string> _selectedIds = new HashSet<string>();
        public HashSet<string> SelectedIds { get { return _selectedIds; } }
        private string _activeDrawer = ""; // "", "Scale", "Position", "Opacity", "Rotation"
        public bool ShowWaveforms { get; set; }

        public bool IsSelected(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return _selectedIds.Contains(id) || string.Equals(_selectedId, id, StringComparison.Ordinal);
        }

        // Viewport Zoom & Pan (After Effects Style -> all the way down to individual frames)
        private double _zoomNorm = 0.0; // 0 = Fit All, 1 = Max Frame Zoom
        private double _viewStartSec = 0.0;
        private double _viewDurationSec = 0.0;
        private bool _updatingZoomUi;

        private readonly Canvas _rulerCanvas;
        private readonly Canvas _renderRangeCanvas;
        private readonly DispatcherTimer _rangeEdgeTimer;
        private double _rangeDragStartX, _rangeDragStartEnd, _rangeSecondsPerPixel, _rangeAutoExtension;
        private Point _rangePointer;
        private const string TrackDragFormat = "SoloEditor.TrackOrder";
        private readonly HashSet<int> _expandedVideoTracks = new HashSet<int>();
        private readonly HashSet<string> _expandedProperties = new HashSet<string>();
        private readonly HashSet<int> _hiddenAudioGroups = new HashSet<int>();
        private readonly Dictionary<AudioClipItem, double> _linkedAudioStarts = new Dictionary<AudioClipItem, double>();
        private readonly Dictionary<AudioClipItem, double[]> _linkedAudioBounds = new Dictionary<AudioClipItem, double[]>();
        private double _linkedMinDelta, _linkedMaxDelta;
        private readonly StackPanel _layerStack;
        private readonly Canvas _tracksCanvas;
        private readonly ScrollViewer _scrollViewer;
        private readonly Canvas _playheadOverlay;
        private readonly Slider _sldZoom;
        private readonly TextBlock _lblZoomInfo;
        private readonly Canvas _panCanvas;

        private string _dragKind; // "scrub", "pan", "panbar", "clip_left", "clip_right", "clip_move", "bar_move", "bar_left", "bar_right"
        private object _dragTarget;
        private double _dragStartX;
        private double _dragStartTime;
        private double _origStartSec, _origEndSec;
        private double _origTimelineStart;
        private double _origViewStartSec;
        private bool _dragMoved;

        public string SelectedId { get { return _selectedId; } }
        public string ActiveDrawer { get { return _activeDrawer; } }

        public event Action<double> SeekRequested;
        public event Action<double> ScrubRequested;
        private long _lastScrubTick;
        private readonly DispatcherTimer _resizeRedraw;
        private readonly Polygon _playheadHead;
        private readonly Line _playheadLine;
        public event Action<string> LayerSelected;
        public event Action LayerPreviewChanged;
        public event Action LayersModified;
        public event Action AudioMixChanged;
        public event Action BeforeEditMutation;
        public event Action<string> QuickActionRequested;

        private class LayerRowRef
        {
            public string Id;
            public string Kind;
            public string Label;
            public Brush Color;
            public double StartSec;
            public double EndSec;
            public object Model;
        }

        private readonly List<LayerRowRef> _layerRows = new List<LayerRowRef>();

        public TimelineControl()
        {
            ShowWaveforms = true;
            SetResourceReference(Panel.BackgroundProperty, "BgPanelBrush");

            RowDefinitions.Add(new RowDefinition { Height = new GridLength(RulerHeight) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(ZoomBarHeight) });

            // Header Row
            var headerGrid = new Grid();
            headerGrid.SetResourceReference(Panel.BackgroundProperty, "BgHeaderBrush");
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColWidth) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftHdr = new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 1),
                Padding = new Thickness(10, 0, 8, 0),
                Child = new DockPanel
                {
                    Children =
                    {
                        DarkTheme.MakeLabel("Tracks", true, 9.8, true)
                    }
                }
            };
            leftHdr.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            Grid.SetColumn(leftHdr, 0);
            headerGrid.Children.Add(leftHdr);

            _rulerCanvas = new Canvas { ClipToBounds = true, Cursor = Cursors.Hand };
            _rulerCanvas.SetResourceReference(Panel.BackgroundProperty, "BgHeaderBrush");
            _renderRangeCanvas = new Canvas { Height = 17, ClipToBounds = true };
            Canvas.SetTop(_renderRangeCanvas, RulerHeight - 17);
            _rulerCanvas.MouseLeftButtonDown += OnRulerMouseDown;
            _rulerCanvas.MouseMove += OnTimelineMouseMove;
            _rulerCanvas.MouseLeftButtonUp += OnTimelineMouseUp;
            _resizeRedraw = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(45) };
            _resizeRedraw.Tick += (s, e) => { _resizeRedraw.Stop(); Redraw(); };
            _rulerCanvas.SizeChanged += (s, e) => { if (!_resizeRedraw.IsEnabled) _resizeRedraw.Start(); };
            _rangeEdgeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
            _rangeEdgeTimer.Tick += (s, e) =>
            {
                if (_dragKind != "render-end" || !_rulerCanvas.IsMouseCaptured ||
                    Mouse.LeftButton != MouseButtonState.Pressed)
                {
                    _rangeEdgeTimer.Stop();
                    return;
                }
                _rangeAutoExtension += Math.Max(0.1, _rangeSecondsPerPixel * 26);
                UpdateRenderEndDrag(_rangePointer.X);
            };
            Unloaded += (s, e) =>
            {
                _resizeRedraw.Stop();
                _rangeEdgeTimer.Stop();
            };
            _rulerCanvas.LostMouseCapture += (s, e) => _rangeEdgeTimer.Stop();
            var rulerBorder = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = _rulerCanvas
            };
            rulerBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            Grid.SetColumn(rulerBorder, 1);
            headerGrid.Children.Add(rulerBorder);

            Grid.SetRow(headerGrid, 0);
            Children.Add(headerGrid);

            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColWidth) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _layerStack = new StackPanel();
            _layerStack.SetResourceReference(Panel.BackgroundProperty, "BgPanelBrush");
            var leftStackBorder = new Border
            {
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = _layerStack
            };
            leftStackBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            Grid.SetColumn(leftStackBorder, 0);
            bodyGrid.Children.Add(leftStackBorder);

            _tracksCanvas = new Canvas
            {
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Top
            };
            _tracksCanvas.SetResourceReference(Panel.BackgroundProperty, "BgWindowBrush");
            _tracksCanvas.MouseLeftButtonDown += OnTracksMouseDown;
            _tracksCanvas.MouseDown += OnTracksAnyMouseDown;
            _tracksCanvas.MouseRightButtonUp += OnTracksRightClick;
            _tracksCanvas.MouseMove += OnTimelineMouseMove;
            _tracksCanvas.MouseLeftButtonUp += OnTimelineMouseUp;
            _tracksCanvas.MouseUp += OnTimelineAnyMouseUp;
            Grid.SetColumn(_tracksCanvas, 1);
            bodyGrid.Children.Add(_tracksCanvas);

            _scrollViewer.Content = bodyGrid;
            Grid.SetRow(_scrollViewer, 1);
            Children.Add(_scrollViewer);

            _playheadOverlay = new Canvas { IsHitTestVisible = false, Margin = new Thickness(LeftColWidth, 0, 0, 0), ClipToBounds = true };
            Grid.SetRow(_playheadOverlay, 1);
            Children.Add(_playheadOverlay);
            _playheadHead = new Polygon { IsHitTestVisible = false, Fill = DarkTheme.AccentLight };
            _playheadLine = new Line { IsHitTestVisible = false, Stroke = DarkTheme.AccentLight, StrokeThickness = 1.25 };
            _playheadOverlay.Children.Add(_playheadLine);
            _playheadOverlay.SizeChanged += (s, e) => _playheadLine.Y2 = e.NewSize.Height;

            // Row 2: After Effects Bottom Zoom Slider ([▲  ●─────  ▲▲]) + Horizontal Pan Navigator
            var zoomRowGrid = new Grid();
            zoomRowGrid.SetResourceReference(Panel.BackgroundProperty, "BgHeaderBrush");
            zoomRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColWidth) });
            zoomRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftZoomBorder = new Border
            {
                BorderThickness = new Thickness(0, 1, 1, 0),
                Padding = new Thickness(8, 0, 8, 0)
            };
            leftZoomBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            var zoomDock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

            var btnZoomOut = MakeZoomButton("−", "Zoom out (−)");
            btnZoomOut.Click += (s, e) => StepZoom(-0.12);
            DockPanel.SetDock(btnZoomOut, Dock.Left);

            var btnFit = MakeZoomButton("Fit", "Fit the entire timeline");
            btnFit.Margin = new Thickness(5, 0, 0, 0);
            btnFit.Click += (s, e) => FitZoomToView();
            DockPanel.SetDock(btnFit, Dock.Right);

            _lblZoomInfo = DarkTheme.MakeLabel("All", true, 10);
            _lblZoomInfo.Width = 43;
            _lblZoomInfo.TextAlignment = TextAlignment.Center;
            DockPanel.SetDock(_lblZoomInfo, Dock.Right);

            var btnZoomIn = MakeZoomButton("+", "Zoom in (+)");
            btnZoomIn.Click += (s, e) => StepZoom(0.12);
            DockPanel.SetDock(btnZoomIn, Dock.Right);

            _sldZoom = DarkTheme.MakeSlider(0.0, 1.0, 0.0, 0.01);
            _sldZoom.Margin = new Thickness(6, 0, 6, 0);
            _sldZoom.ToolTip = "Timeline Zoom (all the way right = Frame Zoom)";
            _sldZoom.ValueChanged += (s, e) =>
            {
                if (_updatingZoomUi) return;
                SetZoomNormalized(_sldZoom.Value, _currentTimelineTime);
            };

            zoomDock.Children.Add(btnZoomOut);
            zoomDock.Children.Add(btnFit);
            zoomDock.Children.Add(_lblZoomInfo);
            zoomDock.Children.Add(btnZoomIn);
            zoomDock.Children.Add(_sldZoom);
            leftZoomBorder.Child = zoomDock;
            Grid.SetColumn(leftZoomBorder, 0);
            zoomRowGrid.Children.Add(leftZoomBorder);

            _panCanvas = new Canvas { ClipToBounds = true, Cursor = Cursors.SizeWE, ToolTip = "Drag to pan zoomed timeline • Alt+Wheel / Ctrl+Wheel = Zoom" };
            _panCanvas.SetResourceReference(Panel.BackgroundProperty, "BgWindowBrush");
            _panCanvas.MouseLeftButtonDown += OnPanBarMouseDown;
            _panCanvas.MouseMove += OnPanBarMouseMove;
            _panCanvas.MouseLeftButtonUp += OnPanBarMouseUp;
            _panCanvas.SizeChanged += (s, e) => DrawPanBar();
            var rightPanBorder = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = _panCanvas
            };
            rightPanBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            Grid.SetColumn(rightPanBorder, 1);
            zoomRowGrid.Children.Add(rightPanBorder);

            Grid.SetRow(zoomRowGrid, 2);
            Children.Add(zoomRowGrid);

            PreviewMouseWheel += OnTimelinePreviewMouseWheel;
        }

        private static Button MakeZoomButton(string label, string tooltip)
        {
            var button = DarkTheme.MakeButton(label);
            button.MinWidth = 23;
            button.Padding = new Thickness(5, 2, 5, 2);
            button.ToolTip = tooltip;
            return button;
        }

        public void SetProject(EditorProject project)
        {
            _project = project;
            _expandedVideoTracks.Clear();
            _expandedProperties.Clear();
            _hiddenAudioGroups.Clear();
            _zoomNorm = 0.0;
            _viewStartSec = 0.0;
            _viewDurationSec = 0.0;
            _selectedId = "";
            _selectedIds.Clear();
            UpdateZoomSliderAndLabel();
            Redraw();
        }

        public void SetSelectedLayer(string id)
        {
            _selectedId = id ?? "";
            if (string.IsNullOrEmpty(id)) _activeDrawer = "";
            _selectedIds.Clear();
            if (!string.IsNullOrEmpty(id)) _selectedIds.Add(id);
            Redraw();
        }

        private IEnumerable<string> GetLayerIds()
        {
            if (_project == null) return Enumerable.Empty<string>();
            return _project.Clips.Select(c => c.Id)
                .Concat(_project.Source.AudioTracks.SelectMany(t => t.Clips).Select(c => c.Id))
                .Concat(_project.Texts.Select(c => c.Id))
                .Concat(_project.Images.Select(c => c.Id))
                .Concat(_project.Blurs.Select(c => c.Id))
                .Concat(_project.AudioMutes.Select(c => c.Id));
        }

        public void PruneSelection()
        {
            _selectedIds.IntersectWith(GetLayerIds());
            if (!_selectedIds.Contains(_selectedId)) _selectedId = _selectedIds.FirstOrDefault() ?? "";
        }

        public void SelectAllLayers()
        {
            _selectedIds.UnionWith(GetLayerIds());
            _selectedId = _selectedIds.FirstOrDefault() ?? "";
            Redraw();
        }

        public double? GetDropTime(Point point)
        {
            if (point.Y < 0 || point.Y > ActualHeight) return null;
            Point ruler = TranslatePoint(point, _rulerCanvas);
            if (ruler.X < 0 || ruler.X > _rulerCanvas.ActualWidth) return null;
            return XToTime(ruler.X);
        }

        public void TogglePropertyDrawer(string propName)
        {
            if (_project == null) return;
            var clip = GetSelectedClip();
            if (clip == null && string.IsNullOrEmpty(_selectedId))
            {
                clip = _project.Clips.FirstOrDefault();
                if (clip != null) SetSelectedLayer(clip.Id);
            }
            if (clip != null) _expandedVideoTracks.Add(clip.VideoTrack);
            string key = _selectedId + ":transform";
            if (_activeDrawer == propName && _expandedProperties.Contains(key))
            {
                _expandedProperties.Remove(key);
                _activeDrawer = "";
            }
            else
            {
                _expandedProperties.Add(key);
                _activeDrawer = propName;
            }
            Redraw();
        }

        public void UpdateTime(double currentTimelineTime)
        {
            _currentTimelineTime = currentTimelineTime;
            if (_project != null && _dragKind == null)
            {
                double total = GetTotalTimelineDuration();
                EnsureViewportBounds(total);
                if (_viewDurationSec < total - 0.02)
                {
                    if (_currentTimelineTime > _viewStartSec + _viewDurationSec * 0.94 || _currentTimelineTime < _viewStartSec)
                    {
                        _viewStartSec = _currentTimelineTime - _viewDurationSec * 0.15;
                        EnsureViewportBounds(total);
                        Redraw();
                        return;
                    }
                }
            }
            DrawPlayheadOnly();
        }

        private double GetTotalTimelineDuration()
        {
            if (_project == null) return 0;
            double d = _project.ComputeRulerDuration();
            return d > 0.05 ? d : 1.0;
        }

        private double GetFps()
        {
            return (_project != null && _project.Source != null && _project.Source.Fps > 1.0)
                ? _project.Source.Fps : 30.0;
        }

        private double GetMinViewDuration(double totalDur)
        {
            double fps = GetFps();
            // Frame zoom level: ~16 frames fill the entire timeline viewport
            double frameWindow = Math.Max(0.20, 16.0 / fps);
            return Math.Min(totalDur, frameWindow);
        }

        private void EnsureViewportBounds(double totalDur)
        {
            if (totalDur <= 0.01) { _viewStartSec = 0; _viewDurationSec = 1.0; return; }
            double minDur = GetMinViewDuration(totalDur);
            if (_viewDurationSec <= 0.01 || _zoomNorm <= 0.001)
            {
                _viewDurationSec = totalDur;
                _viewStartSec = 0.0;
                return;
            }
            if (_viewDurationSec < minDur) _viewDurationSec = minDur;
            if (_viewDurationSec > totalDur) _viewDurationSec = totalDur;
            if (_viewStartSec < 0) _viewStartSec = 0;
            if (_viewStartSec + _viewDurationSec > totalDur)
                _viewStartSec = Math.Max(0.0, totalDur - _viewDurationSec);
        }

        public void StepZoom(double deltaNorm)
        {
            SetZoomNormalized(_zoomNorm + deltaNorm, _currentTimelineTime);
        }

        public void FitZoomToView()
        {
            SetZoomNormalized(0.0, 0.0);
        }

        public void SetZoomNormalized(double newZoom, double anchorTimelineTime)
        {
            if (_project == null) return;
            double totalDur = GetTotalTimelineDuration();
            double minDur = GetMinViewDuration(totalDur);
            double prevDur = _viewDurationSec > 0.01 ? _viewDurationSec : totalDur;
            double anchorRatio = prevDur > 0.0001
                ? Math.Max(0.0, Math.Min(1.0, (anchorTimelineTime - _viewStartSec) / prevDur))
                : 0.5;

            _zoomNorm = Math.Max(0.0, Math.Min(1.0, newZoom));
            if (_zoomNorm <= 0.005 || minDur >= totalDur - 0.01)
            {
                _zoomNorm = 0.0;
                _viewDurationSec = totalDur;
                _viewStartSec = 0.0;
            }
            else
            {
                _viewDurationSec = totalDur * Math.Pow(minDur / Math.Max(0.01, totalDur), _zoomNorm);
                _viewStartSec = anchorTimelineTime - anchorRatio * _viewDurationSec;
                EnsureViewportBounds(totalDur);
            }
            UpdateZoomSliderAndLabel();
            Redraw();
        }

        private void UpdateZoomSliderAndLabel()
        {
            if (_sldZoom == null || _lblZoomInfo == null) return;
            _updatingZoomUi = true;
            _sldZoom.Value = _zoomNorm;
            _updatingZoomUi = false;

            if (_project == null || _zoomNorm <= 0.005)
            {
                _lblZoomInfo.Text = "All";
            }
            else
            {
                double fps = GetFps();
                double visibleFrames = _viewDurationSec * fps;
                if (visibleFrames <= 120)
                    _lblZoomInfo.Text = string.Format("{0:0}f", Math.Max(1, Math.Round(visibleFrames)));
                else
                    _lblZoomInfo.Text = string.Format("{0:0.#}s", _viewDurationSec);
            }
        }

        private double TimeToX(double sec)
        {
            double w = _rulerCanvas.ActualWidth;
            double totalDur = GetTotalTimelineDuration();
            EnsureViewportBounds(totalDur);
            if (w <= 20) return 10;
            double usable = w - 20;
            double vDur = Math.Max(0.01, _viewDurationSec);
            return 10.0 + ((sec - _viewStartSec) / vDur) * usable;
        }

        private double XToTime(double x)
        {
            double w = _rulerCanvas.ActualWidth;
            double totalDur = GetTotalTimelineDuration();
            EnsureViewportBounds(totalDur);
            if (w <= 20) return _viewStartSec;
            double usable = w - 20;
            double t = _viewStartSec + ((x - 10.0) / usable) * _viewDurationSec;
            return Math.Max(0.0, Math.Min(totalDur, t));
        }

        private VideoClipItem GetSelectedClip()
        {
            if (_project == null) return null;
            foreach (var c in _project.Clips)
                if (IsSelected(c.Id)) return c;
            return null;
        }

        private void CollectLayerRows()
        {
            _layerRows.Clear();
            if (_project == null) return;

            foreach (var t in _project.Texts)
            {
                string preview = string.IsNullOrEmpty(t.Text) ? "Text" : t.Text.Replace("\r", " ").Replace("\n", " ");
                if (preview.Length > 18) preview = preview.Substring(0, 18) + "...";
                _layerRows.Add(new LayerRowRef
                {
                    Id = t.Id, Kind = "text", Label = "T  " + preview,
                    Color = DarkTheme.AccentLight, StartSec = t.StartSec, EndSec = t.EndSec, Model = t
                });
            }
            foreach (var im in _project.Images)
            {
                _layerRows.Add(new LayerRowRef
                {
                    Id = im.Id, Kind = "image", Label = "IMG  " + (im.FileName ?? "Image"),
                    Color = DarkTheme.CyanLayer, StartSec = im.StartSec, EndSec = im.EndSec, Model = im
                });
            }
            foreach (var bl in _project.Blurs)
            {
                _layerRows.Add(new LayerRowRef
                {
                    Id = bl.Id, Kind = "blur", Label = string.Format("BLUR  x{0}", bl.Strength),
                    Color = DarkTheme.Warning, StartSec = bl.StartSec, EndSec = bl.EndSec, Model = bl
                });
            }
            foreach (var mu in _project.AudioMutes)
            {
                _layerRows.Add(new LayerRowRef
                {
                    Id = mu.Id, Kind = "mute", Label = "MUTE  " + mu.TrackLabel,
                    Color = DarkTheme.Danger, StartSec = mu.StartSec, EndSec = mu.EndSec, Model = mu
                });
            }
        }

        public void Redraw()
        {
            if (_activePropertySlider != null && Mouse.LeftButton == MouseButtonState.Pressed) return;
            _activePropertySlider = null;
            _rulerCanvas.Children.Clear();
            _layerStack.Children.Clear();
            _tracksCanvas.Children.Clear();

            double w = _rulerCanvas.ActualWidth;
            if (w < 40 || _project == null) return;

            double dur = GetTotalTimelineDuration();
            EnsureViewportBounds(dur);
            double vStart = _viewStartSec;
            double vEnd = vStart + _viewDurationSec;
            double usableW = w - 20;
            double fps = GetFps();
            double pxPerFrame = usableW / Math.Max(1.0, _viewDurationSec * fps);

            // 1. After Effects Ruler (Frame ticks at deep zoom, clean intervals otherwise)
            if (pxPerFrame >= 8.0)
            {
                double frameDur = 1.0 / fps;
                int startFrame = Math.Max(0, (int)Math.Floor(vStart * fps));
                int endFrame = (int)Math.Ceiling(vEnd * fps);
                int labelEvery = pxPerFrame >= 55 ? 1 : (pxPerFrame >= 28 ? 2 : (pxPerFrame >= 14 ? 5 : 10));

                for (int f = startFrame; f <= endFrame; f++)
                {
                    double ft = f * frameDur;
                    if (ft > dur + frameDur) break;
                    double fx = TimeToX(ft);
                    if (fx < -10 || fx > w + 10) continue;

                    bool isMajor = (f % labelEvery == 0);
                    _rulerCanvas.Children.Add(new Line
                    {
                        X1 = fx, Y1 = isMajor ? 10 : 17, X2 = fx, Y2 = RulerHeight,
                        Stroke = isMajor ? DarkTheme.AccentLight : DarkTheme.BorderBrush,
                        StrokeThickness = isMajor ? 1.2 : 0.8
                    });

                    if (isMajor && fx <= w - 30)
                    {
                        int secWhole = (int)Math.Floor(ft + 1e-6);
                        int remF = f - (int)Math.Round(secWhole * fps);
                        if (remF < 0) remF = 0;
                        string fText = string.Format("{0:00}:{1:00}+{2:00}f", secWhole / 60, secWhole % 60, remF);
                        var lbl = new TextBlock { Text = fText, Foreground = DarkTheme.TextPrimary, FontSize = 9.5, FontFamily = new FontFamily("Consolas") };
                        Canvas.SetLeft(lbl, Math.Max(2, fx + 3));
                        Canvas.SetTop(lbl, 2);
                        _rulerCanvas.Children.Add(lbl);
                    }
                }
            }
            else
            {
                double targetSec = (_viewDurationSec * 90.0) / Math.Max(100.0, usableW);
                double[] niceSteps = new[] { 0.05, 0.1, 0.25, 0.5, 1.0, 2.0, 5.0, 10.0, 15.0, 30.0, 60.0, 120.0, 300.0 };
                double step = niceSteps[niceSteps.Length - 1];
                foreach (double ns in niceSteps)
                {
                    if (ns >= targetSec) { step = ns; break; }
                }
                double firstTick = Math.Floor(vStart / step) * step;
                for (double t = firstTick; t <= vEnd + step * 0.5; t += step)
                {
                    if (t < -0.001 || t > dur + 0.001) continue;
                    double tx = TimeToX(t);
                    _rulerCanvas.Children.Add(new Line
                    {
                        X1 = tx, Y1 = 14, X2 = tx, Y2 = RulerHeight,
                        Stroke = DarkTheme.TextMuted, StrokeThickness = 1
                    });
                    if (tx >= 0 && tx < w - 34)
                    {
                        string tStr = step < 1.0 ? string.Format("{0:0.0}s", t) : TimeFormat.FormatShort(t);
                        var lbl = new TextBlock { Text = tStr, Foreground = DarkTheme.TextMuted, FontSize = 10 };
                        Canvas.SetLeft(lbl, tx + 3);
                        Canvas.SetTop(lbl, 3);
                        _rulerCanvas.Children.Add(lbl);
                    }
                    // Minor sub-ticks
                    double subStep = step / 4.0;
                    for (int s = 1; s < 4; s++)
                    {
                        double st = t + s * subStep;
                        if (st > dur) break;
                        double sx = TimeToX(st);
                        if (sx >= 0 && sx <= w)
                        {
                            _rulerCanvas.Children.Add(new Line
                            {
                                X1 = sx, Y1 = 19, X2 = sx, Y2 = RulerHeight,
                                Stroke = DarkTheme.BorderBrush, StrokeThickness = 0.8
                            });
                        }
                    }
                }
            }

            CollectLayerRows();
            double yCursor = 0;
            int visualIdx = 0;

            var selectedClip = GetSelectedClip();
            var videosByTrack = _project.Clips.ToLookup(c => c.VideoTrack);
            var audioByTrack = _project.OrderedAudioTracks().ToLookup(t => t.VideoTrack);
            Action<int> drawVideo = key =>
            {
                var track = videosByTrack[key];
                var audio = audioByTrack[key];
                Button disclosure = null;
                bool expanded = _expandedVideoTracks.Contains(key);
                if (audio.Any() || track.Any())
                {
                    disclosure = DarkTheme.MakeButton(expanded ? "▾" : "▸");
                    disclosure.Width = 23;
                    disclosure.Padding = new Thickness(0, 1, 0, 1);
                    disclosure.Margin = new Thickness(0, 0, 6, 0);
                    disclosure.VerticalAlignment = VerticalAlignment.Center;
                    disclosure.ToolTip = expanded ? "Collapse video and audio properties" : "Expand video and audio properties";
                    System.Windows.Automation.AutomationProperties.SetName(disclosure, (string)disclosure.ToolTip);
                    disclosure.Click += (sender, args) =>
                    {
                        if (!_expandedVideoTracks.Add(key)) _expandedVideoTracks.Remove(key);
                        Redraw();
                    };
                }
                var firstClip = track.FirstOrDefault();
                string title = firstClip == null ? "Audio group " + (key + 1) :
                    System.IO.Path.GetFileName(firstClip.SourceFilePath ?? _project.Source.FilePath);
                bool isRowSel = track.Any(c => IsSelected(c.Id)) || IsSelected("track:" + key);
                AddLeftRow(visualIdx, DarkTheme.VideoStroke, title, audio.Any() ? audio.Count() + " audio" : null,
                    null, isRowSel, false, disclosure, key);
                DrawRowBackground(yCursor, RowHeight, visualIdx, w);
                foreach (var clip in track)
                {
                    if (clip.TimelineEnd < vStart || clip.TimelineStart > vEnd) continue;

                    double cx1 = TimeToX(clip.TimelineStart);
                    double cx2 = TimeToX(clip.TimelineEnd);
                    double cw = Math.Max(6, cx2 - cx1 - 2);
                    bool isSel = IsSelected(clip.Id);

                    var clipBorder = new Border
                    {
                        Width = cw,
                        Height = RowHeight - 6,
                        CornerRadius = new CornerRadius(6),
                        ToolTip = clip.DisplayLabel,
                        Background = isSel ? DarkTheme.SelectedClipFill : DarkTheme.ClipFill,
                        BorderBrush = isSel ? DarkTheme.AccentLight : DarkTheme.VideoStroke,
                        BorderThickness = new Thickness(isSel ? 1.8 : 1),
                        Tag = clip,
                        Cursor = Cursors.SizeAll
                    };
                    Canvas.SetLeft(clipBorder, cx1);
                    Canvas.SetTop(clipBorder, yCursor + 3);
                    _tracksCanvas.Children.Add(clipBorder);

                    double visLeft = Math.Max(6, cx1 + 6);
                    if (cx2 - visLeft > 32)
                    {
                        string lblTxt = System.IO.Path.GetFileName(clip.SourceFilePath ?? _project.Source.FilePath);
                        if (Math.Abs(clip.Speed - 1) > 0.001) lblTxt += string.Format("  {0:0.##}×", clip.Speed);
                        if (clip.ScalePercent > 101) lblTxt += string.Format(" ({0:0}%)", clip.ScalePercent);
                        var clipLbl = new TextBlock
                        {
                            Text = lblTxt,
                            Width = Math.Max(0, cx2 - visLeft - 5),
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Foreground = Brushes.White,
                            FontSize = 10,
                            FontWeight = FontWeights.SemiBold,
                            IsHitTestVisible = false
                        };
                        Canvas.SetLeft(clipLbl, visLeft);
                        Canvas.SetTop(clipLbl, yCursor + 8);
                        _tracksCanvas.Children.Add(clipLbl);
                    }

                    // Visual edge trim grips on selected clip
                    if (isSel && cw > 14)
                    {
                        AddTrimGrip(cx1 + 1, yCursor + 5, RowHeight - 10);
                        AddTrimGrip(cx1 + cw - 4, yCursor + 5, RowHeight - 10);
                    }
                }

                yCursor += RowHeight;
                visualIdx++;
                if (expanded)
                {
                    var target = selectedClip != null && selectedClip.VideoTrack == key ? selectedClip : firstClip;
                    if (target != null)
                        yCursor += AddTransformSection(target.Id, target, yCursor, w);
                    if (audio.Any())
                    {
                        bool showAudio = !_hiddenAudioGroups.Contains(key);
                        AddPropertySectionHeader("Audio tracks", showAudio, yCursor, w, () =>
                        {
                            if (!_hiddenAudioGroups.Add(key)) _hiddenAudioGroups.Remove(key);
                            Redraw();
                        });
                        yCursor += PropertyRowHeight;
                        if (showAudio)
                        {
                            foreach (var audioTrack in audio)
                            {
                                DrawAudioTrack(audioTrack, yCursor, visualIdx, w, vStart, vEnd);
                                yCursor += AudioRowHeight;
                                visualIdx++;
                                if (_expandedProperties.Contains("audio:" + audioTrack.AudioOrderIndex))
                                    yCursor += AddAudioPropertyRows(audioTrack, yCursor, w);
                            }
                        }
                    }
                }
            };

            Action<LayerRowRef> drawLayer = layer =>
            {
                bool isSel = IsSelected(layer.Id);
                bool transformOpen = _expandedProperties.Contains(layer.Id + ":row") ||
                    _expandedProperties.Contains(layer.Id + ":transform");
                Button overlayArrow = null;
                if (!(layer.Model is AudioMuteRange))
                {
                    overlayArrow = MakePropertyArrow(transformOpen, "layer properties", () =>
                    {
                        if (transformOpen)
                        {
                            _expandedProperties.Remove(layer.Id + ":row");
                            _expandedProperties.Remove(layer.Id + ":transform");
                        }
                        else _expandedProperties.Add(layer.Id + ":row");
                        Redraw();
                    });
                }
                AddLeftRow(visualIdx, layer.Color, layer.Label,
                    string.Format("{0}-{1}", TimeFormat.FormatShort(layer.StartSec), TimeFormat.FormatShort(layer.EndSec)),
                    layer, isSel, false, overlayArrow);
                DrawRowBackground(yCursor, RowHeight, visualIdx, w);

                double x1 = TimeToX(layer.StartSec);
                double x2 = TimeToX(layer.EndSec);
                double bw = Math.Max(10, x2 - x1);

                var bar = new Border
                {
                    Width = bw,
                    Height = RowHeight - 10,
                    CornerRadius = new CornerRadius(5),
                    Background = layer.Color,
                    Opacity = isSel ? 0.95 : 0.72,
                    BorderBrush = isSel ? Brushes.White : Brushes.Transparent,
                    BorderThickness = new Thickness(isSel ? 1.6 : 0),
                    Tag = layer,
                    Cursor = Cursors.SizeAll
                };
                Canvas.SetLeft(bar, x1);
                Canvas.SetTop(bar, yCursor + 5);
                _tracksCanvas.Children.Add(bar);

                yCursor += RowHeight;
                visualIdx++;

                if (transformOpen && !(layer.Model is AudioMuteRange))
                    yCursor += AddTransformSection(layer.Id, layer.Model, yCursor, w);
            };
            var rowsById = _layerRows.ToDictionary(layer => layer.Id);
            foreach (string entry in _project.OrderedVisualLayers())
            {
                if (entry.StartsWith("v:", StringComparison.Ordinal)) drawVideo(int.Parse(entry.Substring(2)));
                else drawLayer(rowsById[entry.Substring(2)]);
            }
            foreach (var extra in _layerRows.Where(layer => layer.Kind == "blur" || layer.Kind == "mute"))
                drawLayer(extra);

            _tracksCanvas.Height = Math.Max(RowHeight * 3, yCursor + 10);

            // Overlay faint vertical Frame Grid lines when zoomed to frame level
            if (pxPerFrame >= 12.0)
            {
                double frameDur = 1.0 / fps;
                int f0 = Math.Max(0, (int)Math.Floor(vStart * fps));
                int f1 = (int)Math.Ceiling(vEnd * fps);
                for (int f = f0; f <= f1; f++)
                {
                    double fx = TimeToX(f * frameDur);
                    if (fx < 0 || fx > w) continue;
                    _tracksCanvas.Children.Add(new Line
                    {
                        X1 = fx, Y1 = 0, X2 = fx, Y2 = _tracksCanvas.Height,
                        Stroke = DarkTheme.BrushFrom("#22FFFFFF"),
                        StrokeThickness = 0.7,
                        IsHitTestVisible = false
                    });
                }
            }

            UpdateZoomSliderAndLabel();
            DrawPanBar();
            DrawRenderRange();
            DrawPlayheadOnly();
        }

        private void DrawPropertyKeys(Dictionary<string, List<PropertyKey>> curves, string name,
            double y, double start, double end, double sourceStart = 0, double speed = 1,
            IEnumerable<double> additionalTimes = null)
        {
            List<PropertyKey> keys;
            var times = curves != null && curves.TryGetValue(name, out keys)
                ? keys.Select(key => key.Time) : Enumerable.Empty<double>();
            if (additionalTimes != null) times = times.Concat(additionalTimes).Distinct();
            foreach (double time in times)
            {
                double position = start + (time - sourceStart) / speed;
                if (position >= start - 0.0001 && position < end)
                    DrawKeyframeMarker(Math.Max(start, position), y + PropertyRowHeight / 2);
            }
        }

        private void DrawKeyframeMarker(double at, double y)
        {
            double x = TimeToX(at);
            if (x < 0 || x > _rulerCanvas.ActualWidth) return;
            var mark = new Polygon
            {
                Points = new PointCollection(new[] { new Point(x, y - 5), new Point(x + 5, y),
                    new Point(x, y + 5), new Point(x - 5, y) }),
                Fill = DarkTheme.AccentLight,
                ToolTip = "Keyframe " + TimeFormat.FormatFull(at),
                Cursor = Cursors.Hand
            };
            mark.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (SeekRequested != null) SeekRequested(at);
                Redraw();
            };
            _tracksCanvas.Children.Add(mark);
        }

        private void DrawRenderRange()
        {
            _renderRangeCanvas.Width = _rulerCanvas.ActualWidth;
            if (!_rulerCanvas.Children.Contains(_renderRangeCanvas)) _rulerCanvas.Children.Add(_renderRangeCanvas);
            _renderRangeCanvas.Children.Clear();
            if (_project == null) return;

            double start = _project.GetRenderStart();
            double end = _project.GetRenderEnd();
            double x1 = TimeToX(start);
            double x2 = TimeToX(end);
            double left = Math.Max(0, x1);
            double right = Math.Min(_renderRangeCanvas.Width, x2);
            if (right <= left) return;

            var band = new Border
            {
                Width = right - left,
                Height = 9,
                CornerRadius = new CornerRadius(3),
                Background = DarkTheme.SelectedClipFill,
                ToolTip = "Render range  " + TimeFormat.FormatFull(start) + " – " + TimeFormat.FormatFull(end)
            };
            Canvas.SetLeft(band, left);
            Canvas.SetTop(band, 4);
            _renderRangeCanvas.Children.Add(band);
            AddRenderHandle(x1, "render-start", "Render start " + TimeFormat.FormatFull(start));
            AddRenderHandle(x2, "render-end", "Render end " + TimeFormat.FormatFull(end) + " · Drag right to extend composition");
        }

        private void AddRenderHandle(double x, string tag, string tooltip)
        {
            if (x < 0 || x > _renderRangeCanvas.Width) return;
            var handle = new Border
            {
                Width = 8, Height = 15, CornerRadius = new CornerRadius(3),
                Background = DarkTheme.AccentLight, Cursor = Cursors.SizeWE, Tag = tag, ToolTip = tooltip
            };
            Canvas.SetLeft(handle, Math.Max(0, Math.Min(_renderRangeCanvas.Width - 8, x - 4)));
            Canvas.SetTop(handle, 1);
            _renderRangeCanvas.Children.Add(handle);
        }

        private void DrawAudioTrack(AudioTrackInfo tr, double yCursor, int visualIdx, double w, double vStart, double vEnd)
        {
            string trTitle = string.IsNullOrWhiteSpace(tr.Title) ? ("Audio " + (tr.AudioOrderIndex + 1)) : tr.Title;
            Brush waveColor = DarkTheme.AudioWave;
            AddAudioWaveformLeftRow(visualIdx, waveColor, trTitle, tr);
            DrawRowBackground(yCursor, AudioRowHeight, visualIdx, w);

            if (tr.Clips == null || tr.Clips.Count == 0)
            {
                var emptyHint = new TextBlock
                {
                    Text = "(No audio clips on track — right-click to restore)",
                    Foreground = DarkTheme.TextMuted,
                    FontSize = 9.5,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(emptyHint, 10);
                Canvas.SetTop(emptyHint, yCursor + 10);
                _tracksCanvas.Children.Add(emptyHint);
            }
            else
            {
                foreach (var ac in tr.Clips)
                {
                    if (ac.TimelineEnd < vStart || ac.TimelineStart > vEnd) continue;
                    double ax1 = TimeToX(ac.TimelineStart);
                    double ax2 = TimeToX(ac.TimelineEnd);
                    double aw = Math.Max(6, ax2 - ax1 - 2);
                    bool aSel = IsSelected(ac.Id);

                    var aBar = new Border
                    {
                        Width = aw,
                        Height = AudioRowHeight - 6,
                        CornerRadius = new CornerRadius(4),
                        Background = aSel ? DarkTheme.AudioSelectedFill : DarkTheme.AudioFill,
                        BorderBrush = aSel ? DarkTheme.AccentLight : DarkTheme.AudioStroke,
                        BorderThickness = new Thickness(aSel ? 1.6 : 0.9),
                        Tag = ac,
                        Cursor = Cursors.SizeAll
                    };
                    Canvas.SetLeft(aBar, ax1);
                    Canvas.SetTop(aBar, yCursor + 3);
                    _tracksCanvas.Children.Add(aBar);

                    float[] aPeaks = ac.WaveformPeaks ?? (string.IsNullOrEmpty(ac.SourceFilePath) ? tr.WaveformPeaks : null);
                    if (ShowWaveforms && !ac.HideWaveform && aPeaks != null && aPeaks.Length > 0)
                    {
                        DrawWaveformSegment(aPeaks, ac, yCursor + 6, AudioRowHeight - 12, waveColor,
                            tr.Included && !ac.Muted ? 0.82 : 0.25, tr.Volume * Math.Pow(10, Math.Max(ac.LeftGainDb, ac.RightGainDb) / 20));
                    }

                    if (aSel && aw > 14)
                    {
                        AddTrimGrip(ax1 + 1, yCursor + 5, AudioRowHeight - 10);
                        AddTrimGrip(ax1 + aw - 4, yCursor + 5, AudioRowHeight - 10);
                    }
                }
            }

            foreach (var mu in _project.AudioMutes)
            {
                if (mu.TargetTrackIndex == -1 || mu.TargetTrackIndex == tr.AudioOrderIndex)
                {
                    double mx1 = TimeToX(mu.StartSec);
                    double mx2 = TimeToX(mu.EndSec);
                    if (mx2 > mx1) AddBand(_tracksCanvas, mx1, yCursor + 3, mx2 - mx1, AudioRowHeight - 6, DarkTheme.BrushFrom("#778A98A8"), DarkTheme.Danger, 2);
                }
            }
        }

        private void DrawWaveformSegment(float[] peaks, AudioClipItem clip, double top, double height,
            Brush color, double opacity, double volume)
        {
            double duration = clip.MediaDuration > 0 ? clip.MediaDuration : _project.Source.DurationSec;
            if (duration <= 0) return;
            double start = Math.Max(clip.TimelineStart, _viewStartSec);
            double end = Math.Min(clip.TimelineEnd, _viewStartSec + _viewDurationSec);
            if (end <= start) return;
            double left = TimeToX(start) + 2;
            double right = TimeToX(end) - 2;
            if (right - left < 2) return;

            int count = Math.Max(2, (int)Math.Ceiling((right - left) / 3));
            var samples = new double[count + 1];
            double center = top + height / 2;
            double gain = Math.Max(0, volume);
            double halfHeight = height / 2 - 2;
            for (int i = 0; i <= count; i++)
            {
                double source = clip.SourceStart + (start + (end - start) * i / count - clip.TimelineStart) * clip.Speed;
                int index = Math.Max(0, Math.Min(peaks.Length - 1, (int)(source * peaks.Length / duration)));
                int radius = Math.Max(1, (int)((end - start) * clip.Speed * peaks.Length / duration / count / 2));
                double peak = 0;
                for (int j = Math.Max(0, index - radius); j <= Math.Min(peaks.Length - 1, index + radius); j++)
                    peak = Math.Max(peak, peaks[j]);
                samples[i] = Math.Max(0.4, Math.Min(1, peak * gain) * halfHeight);
            }

            double step = (right - left) / count;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(left, center - samples[0]), true, true);
                for (int i = 1; i <= count; i++)
                {
                    double x = left + step * i;
                    double mid = x - step / 2;
                    context.BezierTo(new Point(mid, center - samples[i - 1]),
                        new Point(mid, center - samples[i]), new Point(x, center - samples[i]), true, false);
                }
                context.LineTo(new Point(right, center + samples[count]), true, false);
                for (int i = count - 1; i >= 0; i--)
                {
                    double x = left + step * i;
                    double mid = x + step / 2;
                    context.BezierTo(new Point(mid, center + samples[i + 1]),
                        new Point(mid, center + samples[i]), new Point(x, center + samples[i]), true, false);
                }
            }
            geometry.Freeze();
            _tracksCanvas.Children.Add(new Path { Data = geometry, Fill = color, Opacity = opacity, IsHitTestVisible = false });
        }

        private Button MakePropertyArrow(bool expanded, string description, Action toggle)
        {
            var arrow = DarkTheme.MakeButton(expanded ? "▾" : "▸");
            arrow.Width = 23;
            arrow.Padding = new Thickness(0, 1, 0, 1);
            arrow.Margin = new Thickness(0, 0, 6, 0);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.ToolTip = (expanded ? "Hide " : "Show ") + description;
            System.Windows.Automation.AutomationProperties.SetName(arrow, (string)arrow.ToolTip);
            arrow.Click += (s, e) => toggle();
            return arrow;
        }

        private void AddPropertySectionHeader(string name, bool expanded, double y, double width, Action toggle)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(MakePropertyArrow(expanded, name, toggle));
            row.Children.Add(DarkTheme.MakeLabel(name, false, 11, true));
            AddPropertyRow(row, y, width, 22);
        }

        private void AddPropertyRow(UIElement child, double y, double width, double indent)
        {
            DrawRowBackground(y, PropertyRowHeight, 99, width);
            _layerStack.Children.Add(new Border
            {
                Child = child,
                Height = PropertyRowHeight,
                Background = DarkTheme.BgCard,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(indent, 0, 8, 0)
            });
        }

        private double AddTransformSection(string id, object layer, double y, double width)
        {
            string key = id + ":transform";
            bool open = _expandedProperties.Contains(key);
            AddPropertySectionHeader("Transform", open, y, width, () =>
            {
                if (!_expandedProperties.Add(key)) _expandedProperties.Remove(key);
                Redraw();
            });
            if (!open) return PropertyRowHeight;

            Func<LayerTransform> current;
            Action<LayerTransform> save;
            if (layer is VideoClipItem)
            {
                var item = (VideoClipItem)layer;
                current = () => item.Transform;
                save = t => item.Transform = t;
            }
            else if (layer is ImageOverlay)
            {
                var image = (ImageOverlay)layer;
                current = () => image.Transform;
                save = t => image.Transform = t;
            }
            else if (layer is TextOverlay)
            {
                var text = (TextOverlay)layer;
                current = () => text.Transform;
                save = t => text.Transform = t;
            }
            else
            {
                var blur = (BlurBox)layer;
                current = () => blur.Transform;
                save = t => blur.Transform = t;
            }

            var props = current() ?? new LayerTransform();
            var video = layer as VideoClipItem;
            var imgLayer = layer as ImageOverlay;
            double start = video != null ? video.TimelineStart : imgLayer != null ? imgLayer.StartSec :
                layer is TextOverlay ? ((TextOverlay)layer).StartSec : ((BlurBox)layer).StartSec;
            double end = video != null ? video.TimelineEnd : imgLayer != null ? imgLayer.EndSec :
                layer is TextOverlay ? ((TextOverlay)layer).EndSec : ((BlurBox)layer).EndSec;
            Func<double> clock = () =>
            {
                double offset = Math.Max(0, Math.Min(end - start, SnappedPlayhead() - start));
                return video == null ? offset : video.SourceStart + offset * video.Speed;
            };
            int row = 1;
            double scale = video == null ? 100 : video.ScalePercent;
            Action<string, string, double, double, double, double, string, Action<double>> add =
                (label, name, min, max, raw, factor, unit, setter) =>
                {
                    Action<double, bool> update = (value, toggle) =>
                    {
                        if (toggle && (_currentTimelineTime < start || _currentTimelineTime >= end)) return;
                        if (toggle || KeyframeCurve.Has(props.Keys, name))
                        {
                            if (props.Keys == null) props.Keys = new Dictionary<string, List<PropertyKey>>();
                            KeyframeCurve.Set(props.Keys, name, clock(), value / factor, toggle);
                        }
                        else setter(value / factor);
                        save(props);
                        if (LayerPreviewChanged != null) LayerPreviewChanged();
                    };
                    double currentValue = KeyframeCurve.At(props.Keys, name, clock(), raw) * factor;
                    double rowY = y + row++ * PropertyRowHeight;
                    AddPropertySlider(label, min, max, currentValue, unit, rowY, width,
                        v => update(v, false), v => update(v, true), KeyframeCurve.Has(props.Keys, name),
                        HasKeyAt(props.Keys, name, clock()));
                    IEnumerable<double> legacyKeys = name == "scale" && video != null && video.ZoomKeys != null
                        ? video.ZoomKeys.Select(frame => frame.Time) : null;
                    DrawPropertyKeys(props.Keys, name, rowY, start, end, video == null ? 0 : video.SourceStart,
                        video == null ? 1 : video.Speed, legacyKeys);
                };

            add("Anchor X", "anchorX", -100, 200, props.AnchorX, 100, "%", v => props.AnchorX = v);
            add("Anchor Y", "anchorY", -100, 200, props.AnchorY, 100, "%", v => props.AnchorY = v);
            add("Position X", "positionX", -100, 100, props.OffsetX, 100, "%", v => props.OffsetX = v);
            add("Position Y", "positionY", -100, 100, props.OffsetY, 100, "%", v => props.OffsetY = v);
            add("Scale", "scale", 1, 400, props.UniformScale, scale, "%", v => props.UniformScale = v);
            add("Scale X", "scaleX", 1, 400, props.ScaleX, 100, "%", v => props.ScaleX = v);
            add("Scale Y", "scaleY", 1, 400, props.ScaleY, 100, "%", v => props.ScaleY = v);
            add("Rotation", "rotation", -360, 360, props.Rotation, 1, "°", v => props.Rotation = v);
            add("Opacity", "opacity", 0, 100, props.Opacity, 100, "%", v => props.Opacity = v);
            return row * PropertyRowHeight;
        }

        private double SnappedPlayhead()
        {
            return Math.Round(_currentTimelineTime * GetFps()) / GetFps();
        }

        private static bool HasKeyAt(Dictionary<string, List<PropertyKey>> curves, string name, double time)
        {
            List<PropertyKey> keys;
            return curves != null && curves.TryGetValue(name, out keys) &&
                keys.Any(key => Math.Abs(key.Time - time) < 0.0001);
        }

        private void AddPropertySlider(string name, double min, double max, double value, string unit,
            double y, double width, Action<double> apply, Action<double> toggleKey = null, bool animated = false, bool keyAtPlayhead = false)
        {
            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            if (toggleKey != null)
            {
                var key = DarkTheme.MakeButton(keyAtPlayhead ? "◆" : "◇", animated);
                key.Width = 19;
                key.Padding = new Thickness(0, 1, 0, 1);
                key.Margin = new Thickness(0, 0, 4, 0);
                key.ToolTip = "Toggle " + name + " keyframe at the playhead";
                DockPanel.SetDock(key, Dock.Left);
                row.Children.Add(key);
                key.Click += (s, e) =>
                {
                    if (BeforeEditMutation != null) BeforeEditMutation();
                    toggleKey(value);
                    Redraw();
                };
            }
            var nameLabel = DarkTheme.MakeLabel(name, true, 10);
            nameLabel.Width = 60;
            DockPanel.SetDock(nameLabel, Dock.Left);
            row.Children.Add(nameLabel);

            var display = DarkTheme.MakeLabel(value.ToString("0.#") + unit, false, 10);
            display.Width = 36;
            display.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(display, Dock.Right);
            row.Children.Add(display);

            var slider = DarkTheme.MakeSlider(min, max, value, 1);
            slider.ToolTip = name;
            slider.Margin = new Thickness(3, 0, 4, 0);
            slider.IsMoveToPointEnabled = true;
            System.Windows.Automation.AutomationProperties.SetName(slider, name);
            slider.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (BeforeEditMutation != null) BeforeEditMutation();
                _activePropertySlider = slider;
            };
            slider.PreviewMouseLeftButtonUp += (s, e) =>
            {
                _activePropertySlider = null;
                if (animated) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Redraw));
            };
            slider.PreviewKeyDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
            slider.ValueChanged += (s, e) =>
            {
                double updated = Math.Round(slider.Value, 1);
                value = updated;
                display.Text = updated.ToString("0.#") + unit;
                apply(updated);
            };
            row.Children.Add(slider);
            AddPropertyRow(row, y, width, 34);
        }

        private double AddAudioPropertyRows(AudioTrackInfo track, double y, double width)
        {
            var clip = track.Clips.FirstOrDefault(c => c.Id == _selectedId) ??
                track.Clips.FirstOrDefault(c => c.TimelineStart <= _currentTimelineTime && c.TimelineEnd > _currentTimelineTime) ??
                track.Clips.FirstOrDefault();
            if (clip == null) return 0;

            Func<double> clock = () => clip.SourceStart + Math.Max(0, Math.Min(clip.TimelineDuration,
                SnappedPlayhead() - clip.TimelineStart)) * clip.Speed;
            Action<string, string, double, double, Action<double>> add = (label, name, value, offset, assign) =>
            {
                Action<double, bool> update = (v, toggle) =>
                {
                    if (toggle && (_currentTimelineTime < clip.TimelineStart || _currentTimelineTime >= clip.TimelineEnd)) return;
                    if (toggle || KeyframeCurve.Has(clip.GainKeys, name))
                    {
                        if (clip.GainKeys == null) clip.GainKeys = new Dictionary<string, List<PropertyKey>>();
                        KeyframeCurve.Set(clip.GainKeys, name, clock(), v, toggle);
                    }
                    else assign(v);
                    if (LayerPreviewChanged != null) LayerPreviewChanged();
                };
                AddPropertySlider(label, -80, 24, KeyframeCurve.At(clip.GainKeys, name, clock(), value), " dB",
                    y + offset, width, v => update(v, false), v => update(v, true),
                    KeyframeCurve.Has(clip.GainKeys, name), HasKeyAt(clip.GainKeys, name, clock()));
                DrawPropertyKeys(clip.GainKeys, name, y + offset, clip.TimelineStart, clip.TimelineEnd, clip.SourceStart, clip.Speed);
            };
            add("Left gain", "left", clip.LeftGainDb, 0, v => clip.LeftGainDb = v);
            add("Right gain", "right", clip.RightGainDb, PropertyRowHeight, v => clip.RightGainDb = v);
            var muteRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var keyMute = DarkTheme.MakeButton(HasKeyAt(clip.GainKeys, "mute", clock()) ? "◆" : "◇", KeyframeCurve.Has(clip.GainKeys, "mute"));
            keyMute.Padding = new Thickness(3, 1, 3, 1);
            keyMute.Margin = new Thickness(0, 0, 6, 0);
            keyMute.ToolTip = "Toggle mute keyframe";
            var mute = DarkTheme.MakeCheckBox("Mute clip", KeyframeCurve.At(clip.GainKeys, "mute", clock(), clip.Muted ? 1 : 0, true) >= .5);
            Action<bool> changeMute = toggle =>
            {
                if (toggle && (_currentTimelineTime < clip.TimelineStart || _currentTimelineTime >= clip.TimelineEnd)) return;
                if (BeforeEditMutation != null) BeforeEditMutation();
                if (toggle || KeyframeCurve.Has(clip.GainKeys, "mute"))
                {
                    if (clip.GainKeys == null) clip.GainKeys = new Dictionary<string, List<PropertyKey>>();
                    KeyframeCurve.Set(clip.GainKeys, "mute", clock(), mute.IsChecked == true ? 1 : 0, toggle);
                }
                else clip.Muted = mute.IsChecked == true;
                if (LayerPreviewChanged != null) LayerPreviewChanged();
                Redraw();
            };
            keyMute.Click += (s, e) => changeMute(true);
            mute.Click += (s, e) => changeMute(false);
            muteRow.Children.Add(keyMute);
            muteRow.Children.Add(mute);
            double muteY = y + PropertyRowHeight * 2;
            AddPropertyRow(muteRow, muteY, width, 34);
            DrawPropertyKeys(clip.GainKeys, "mute", muteY, clip.TimelineStart, clip.TimelineEnd, clip.SourceStart, clip.Speed);
            var wave = DarkTheme.MakeCheckBox("Waveform", !clip.HideWaveform);
            wave.VerticalAlignment = VerticalAlignment.Center;
            wave.Click += (s, e) =>
            {
                if (BeforeEditMutation != null) BeforeEditMutation();
                clip.HideWaveform = wave.IsChecked != true;
                Redraw();
            };
            AddPropertyRow(wave, y + PropertyRowHeight * 3, width, 34);
            return PropertyRowHeight * 4;
        }

        private void AddAudioWaveformLeftRow(int visualIdx, Brush color, string title, AudioTrackInfo track)
        {
            var border = new Border
            {
                Height = AudioRowHeight,
                Background = visualIdx % 2 == 0 ? DarkTheme.BgPanel : DarkTheme.BgTrackAlt,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(16, 0, 6, 0)
            };
            var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            AddTrackReorderHandle(border, dock, "a:" + track.AudioOrderIndex);

            string key = "audio:" + track.AudioOrderIndex;
            var arrow = MakePropertyArrow(_expandedProperties.Contains(key), title + " properties", () =>
            {
                if (!_expandedProperties.Add(key)) _expandedProperties.Remove(key);
                Redraw();
            });
            DockPanel.SetDock(arrow, Dock.Left);
            dock.Children.Add(arrow);

            const string speaker = "M1,5 L4,5 L8,2 L8,14 L4,11 L1,11 Z";
            const string waves = "M10,5 C13,6 13,10 10,11 L10,9 C11,8 11,8 10,7 Z M12,2 C17,5 17,11 12,14 L12,12 C15,10 15,6 12,4 Z";
            const string cross = "M10,5 L12.5,7 L15,5 L16,6 L14,8 L16,10 L15,11 L12.5,9 L10,11 L9,10 L11,8 L9,6 Z";
            var btnMute = DarkTheme.MakeButton("", track.Included, false, speaker + " " + (track.Included ? waves : cross));
            btnMute.Width = 27;
            btnMute.Height = 24;
            btnMute.Padding = new Thickness(2);
            btnMute.Margin = new Thickness(0, 0, 6, 0);
            btnMute.ToolTip = (track.Included ? "Mute " : "Unmute ") + title;
            System.Windows.Automation.AutomationProperties.SetName(btnMute, (string)btnMute.ToolTip);
            btnMute.Click += (s, e) =>
            {
                e.Handled = true;
                if (BeforeEditMutation != null) BeforeEditMutation();
                track.Included = !track.Included;
                if (AudioMixChanged != null) AudioMixChanged();
                Redraw();
                if (LayersModified != null) LayersModified();
            };
            DockPanel.SetDock(btnMute, Dock.Left);
            dock.Children.Add(btnMute);

            // Right side: % value (double-click resets to 100%) + live Volume Slider (0%..200%)
            var badge = DarkTheme.MakeLabel(string.Format("{0}%", (int)(track.Volume * 100)), !track.Included, 9.5, true);
            badge.Width = 34;
            badge.TextAlignment = TextAlignment.Right;
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.ToolTip = "Double-click to reset track volume to 100%";
            DockPanel.SetDock(badge, Dock.Right);
            dock.Children.Add(badge);

            var sldVol = DarkTheme.MakeSlider(0.0, 2.0, track.Volume, 0.05);
            sldVol.Width = 46;
            sldVol.Margin = new Thickness(4, 0, 2, 0);
            sldVol.VerticalAlignment = VerticalAlignment.Center;
            sldVol.ToolTip = "Drag to adjust track volume (0% - 200%)";
            sldVol.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
            sldVol.ValueChanged += (s, e) =>
            {
                track.Volume = sldVol.Value;
                badge.Text = string.Format("{0}%", (int)(track.Volume * 100));
                if (AudioMixChanged != null) AudioMixChanged();
            };
            sldVol.PreviewMouseLeftButtonUp += (s, e) =>
            {
                Redraw();
                if (LayersModified != null) LayersModified();
            };
            badge.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    if (BeforeEditMutation != null) BeforeEditMutation();
                    sldVol.Value = 1.0;
                    Redraw();
                    if (LayersModified != null) LayersModified();
                    e.Handled = true;
                }
            };
            DockPanel.SetDock(sldVol, Dock.Right);
            dock.Children.Add(sldVol);

            var lbl = new TextBlock
            {
                Text = title,
                ToolTip = title,
                Foreground = track.Included ? DarkTheme.TextPrimary : DarkTheme.TextMuted,
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            lbl.MouseLeftButtonDown += (s, e) =>
            {
                if (track.Clips != null && track.Clips.Count > 0)
                {
                    var clip = track.Clips.FirstOrDefault(c => c.TimelineStart <= _currentTimelineTime && c.TimelineEnd > _currentTimelineTime) ??
                        track.Clips[0];
                    ToggleRowSelection(clip.Id);
                    e.Handled = true;
                }
            };
            dock.Children.Add(lbl);
            border.Child = dock;

            border.MouseRightButtonUp += (s, e) => { ShowAudioContextMenu(track); e.Handled = true; };
            _layerStack.Children.Add(border);
        }

        private void AddTrackReorderHandle(Border row, DockPanel dock, string token)
        {
            var handle = DarkTheme.MakeLabel("⠿", true, 15);
            handle.Width = 19;
            handle.TextAlignment = TextAlignment.Center;
            handle.Cursor = Cursors.SizeNS;
            bool audio = token.StartsWith("a:", StringComparison.Ordinal);
            handle.ToolTip = audio ? "Drag to reorder within this audio group" : "Drag to move this group above or below another group";
            DockPanel.SetDock(handle, Dock.Right);
            dock.Children.Add(handle);

            Point down = new Point();
            bool pressed = false;
            handle.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                down = args.GetPosition(handle);
                pressed = handle.CaptureMouse();
                args.Handled = true;
            };
            handle.PreviewMouseLeftButtonUp += (sender, args) =>
            {
                pressed = false;
                handle.ReleaseMouseCapture();
            };
            handle.PreviewMouseMove += (sender, args) =>
            {
                if (!pressed || args.LeftButton != MouseButtonState.Pressed ||
                    Math.Abs(args.GetPosition(handle).Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = false;
                handle.ReleaseMouseCapture();
                DragDrop.DoDragDrop(handle, new DataObject(TrackDragFormat, token), DragDropEffects.Move);
            };

            row.AllowDrop = true;
            Brush originalBackground = row.Background;
            row.DragLeave += (sender, args) => row.Background = originalBackground;
            row.DragOver += (sender, args) =>
            {
                if (!args.Data.GetDataPresent(TrackDragFormat)) return;
                string from;
                bool valid = TryReadTrackDrag(args, token, out from);
                row.Background = valid ? DarkTheme.SelectedClipFill : originalBackground;
                args.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
                args.Handled = true;
            };
            row.Drop += (sender, args) =>
            {
                if (!args.Data.GetDataPresent(TrackDragFormat)) return;
                args.Handled = true;
                row.Background = originalBackground;
                string from;
                if (!TryReadTrackDrag(args, token, out from)) return;
                bool after = args.GetPosition(row).Y >= row.ActualHeight / 2;
                if (BeforeEditMutation != null) BeforeEditMutation();
                bool moved = audio ? _project.MoveTrack(true, int.Parse(from.Substring(2)), int.Parse(token.Substring(2)), after) :
                    _project.MoveVisualLayer(from, token, after);
                if (!moved) return;
                Redraw();
                if (!audio) FireQuick("video_track_order");
            };
        }

        private bool TryReadTrackDrag(DragEventArgs args, string target, out string from)
        {
            from = args.Data.GetData(TrackDragFormat) as string;
            if (from == null || from == target) return false;
            bool audio = target.StartsWith("a:", StringComparison.Ordinal);
            if (audio != from.StartsWith("a:", StringComparison.Ordinal)) return false;
            int sourceId, targetId;
            return !audio || (int.TryParse(from.Substring(2), out sourceId) && int.TryParse(target.Substring(2), out targetId) &&
                _project.CanMoveAudioTrack(sourceId, targetId));
        }

        private void UpdateRenderEndDrag(double x)
        {
            double target = Math.Round(_rangeDragStartEnd + (x - _rangeDragStartX) * _rangeSecondsPerPixel +
                _rangeAutoExtension, 2);
            target = Math.Max(_project.GetRenderStart() + 0.05, Math.Min(86400, target));
            if (target > GetTotalTimelineDuration())
            {
                _project.CompositionDuration = target;
                if (_zoomNorm > 0.001 && target > _viewStartSec + _viewDurationSec)
                    _viewStartSec = target - _viewDurationSec;
                _project.RenderEnd = target;
                Redraw();
            }
            else
            {
                _project.RenderEnd = target;
                DrawRenderRange();
            }
        }

        private void DrawPlayheadOnly()
        {
            double x = TimeToX(_currentTimelineTime);
            bool visible = _project != null && x >= 0 && x <= _rulerCanvas.ActualWidth;
            _playheadLine.Visibility = _playheadHead.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible) return;
            if (!_rulerCanvas.Children.Contains(_playheadHead)) _rulerCanvas.Children.Add(_playheadHead);
            _playheadHead.Points = new PointCollection(new[] { new Point(x - 5, 2), new Point(x + 5, 2),
                new Point(x + 5, 9), new Point(x, 14), new Point(x - 5, 9) });
            _playheadLine.X1 = _playheadLine.X2 = x;
            _playheadLine.Y2 = _playheadOverlay.ActualHeight;
        }

        private void AddLeftRow(int rowIdx, Brush dotBrush, string title, string timeHint, LayerRowRef layerRef, bool selected, bool isVideoTrack, Button disclosure = null, int? videoGroup = null)
        {
            var rowBg = selected
                ? DarkTheme.BgHover
                : (rowIdx % 2 == 0 ? DarkTheme.BgPanel : DarkTheme.BgTrackAlt);

            var border = new Border
            {
                Height = RowHeight,
                Background = rowBg,
                BorderBrush = selected ? DarkTheme.Accent : DarkTheme.BorderBrush,
                BorderThickness = new Thickness(selected ? 2 : 0, 0, 0, 1),
                Padding = new Thickness(8, 0, 6, 0),
                Cursor = (layerRef != null || isVideoTrack) ? Cursors.Hand : Cursors.Arrow
            };

            var dock = new DockPanel();
            if (videoGroup.HasValue) AddTrackReorderHandle(border, dock, "v:" + videoGroup.Value);
            else if (layerRef != null && (layerRef.Kind == "image" || layerRef.Kind == "text"))
                AddTrackReorderHandle(border, dock, (layerRef.Kind == "image" ? "i:" : "t:") + layerRef.Id);
            if (disclosure != null)
            {
                DockPanel.SetDock(disclosure, Dock.Left);
                dock.Children.Add(disclosure);
            }

            var dot = new Rectangle
            {
                Width = 8,
                Height = 8,
                RadiusX = 2,
                RadiusY = 2,
                Fill = dotBrush,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(dot, Dock.Left);
            dock.Children.Add(dot);

            if (layerRef != null)
            {
                var delBtn = new Button
                {
                    Content = "×",
                    Width = 18,
                    Height = 18,
                    Foreground = DarkTheme.TextMuted,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    FontSize = 12,
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center
                };
                delBtn.Click += (s, e) => { e.Handled = true; RemoveLayer(layerRef); };
                DockPanel.SetDock(delBtn, Dock.Right);
                dock.Children.Add(delBtn);
            }
            else if (videoGroup.HasValue)
            {
                bool canDeleteGroup = (_project.Clips.Count(c => c.VideoTrack == videoGroup.Value) == 0) ||
                                      (_project.Clips.Any(c => c.VideoTrack != videoGroup.Value));
                if (canDeleteGroup)
                {
                    var delBtn = new Button
                    {
                        Content = "×",
                        Width = 18,
                        Height = 18,
                        Foreground = DarkTheme.TextMuted,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        FontSize = 12,
                        Cursor = Cursors.Hand,
                        ToolTip = "Delete Track / Audio Group",
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    delBtn.Click += (s, e) => { e.Handled = true; FireQuick("delete_track:" + videoGroup.Value); };
                    DockPanel.SetDock(delBtn, Dock.Right);
                    dock.Children.Add(delBtn);
                }
            }

            if (!string.IsNullOrEmpty(timeHint))
            {
                var hintLbl = new TextBlock
                {
                    Text = timeHint,
                    Foreground = DarkTheme.TextMuted,
                    FontSize = 9.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 4, 0)
                };
                DockPanel.SetDock(hintLbl, Dock.Right);
                dock.Children.Add(hintLbl);
            }

            var nameLbl = new TextBlock
            {
                Text = title,
                ToolTip = title,
                Foreground = selected ? Brushes.White : DarkTheme.TextPrimary,
                FontSize = 11,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            dock.Children.Add(nameLbl);

            border.Child = dock;
            if (videoGroup.HasValue)
            {
                nameLbl.Cursor = Cursors.Hand;
                nameLbl.MouseLeftButtonDown += (s, e) =>
                {
                    var clips = _project.Clips.Where(c => c.VideoTrack == videoGroup.Value).ToList();
                    var clip = clips.FirstOrDefault(c => c.Id == _selectedId) ??
                        clips.FirstOrDefault(c => c.TimelineStart <= _currentTimelineTime && c.TimelineEnd > _currentTimelineTime) ??
                        clips.FirstOrDefault();
                    if (clip != null) ToggleRowSelection(clip.Id);
                    else ToggleRowSelection("track:" + videoGroup.Value);
                    e.Handled = true;
                };

                bool canDeleteGroup = (_project.Clips.Count(c => c.VideoTrack == videoGroup.Value) == 0) ||
                                      (_project.Clips.Any(c => c.VideoTrack != videoGroup.Value));
                if (canDeleteGroup)
                {
                    border.MouseRightButtonUp += (s, e) =>
                    {
                        e.Handled = true;
                        var menu = new ContextMenu();
                        AddMenuItem(menu, "Delete Track / Audio Group (Delete)", () => FireQuick("delete_track:" + videoGroup.Value));
                        menu.IsOpen = true;
                    };
                }
            }
            else if (layerRef != null)
            {
                nameLbl.Cursor = Cursors.Hand;
                nameLbl.MouseLeftButtonDown += (s, e) => { ToggleRowSelection(layerRef.Id); e.Handled = true; };
                border.MouseRightButtonUp += (s, e) => { ShowLayerContextMenu(layerRef); e.Handled = true; };
            }
            _layerStack.Children.Add(border);
        }

        private void ToggleRowSelection(string id)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                if (!_selectedIds.Add(id)) _selectedIds.Remove(id);
                _selectedId = _selectedIds.Contains(id) ? id : _selectedIds.FirstOrDefault() ?? "";
            }
            else
            {
                string next = IsSelected(id) ? "" : id;
                _selectedIds.Clear();
                _selectedId = next;
                if (!string.IsNullOrEmpty(next)) _selectedIds.Add(next);
            }
            if (LayerSelected != null) LayerSelected(_selectedId);
            Redraw();
        }

        private void RemoveLayer(LayerRowRef layer)
        {
            if (_project == null || layer == null) return;
            if (BeforeEditMutation != null) BeforeEditMutation();
            if (layer.Model is TextOverlay) _project.Texts.Remove((TextOverlay)layer.Model);
            else if (layer.Model is ImageOverlay) _project.Images.Remove((ImageOverlay)layer.Model);
            else if (layer.Model is BlurBox) _project.Blurs.Remove((BlurBox)layer.Model);
            else if (layer.Model is AudioMuteRange) _project.AudioMutes.Remove((AudioMuteRange)layer.Model);
            _activeDrawer = "";
            Redraw();
            if (LayersModified != null) LayersModified();
        }

        private void DrawRowBackground(double y, double height, int rowIdx, double width)
        {
            var r = new Rectangle
            {
                Width = width,
                Height = height,
                Fill = rowIdx % 2 == 0 ? DarkTheme.BgWindow : DarkTheme.BgTrackAlt,
                Stroke = DarkTheme.BorderBrush,
                StrokeThickness = 0.4,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, 0);
            Canvas.SetTop(r, y);
            _tracksCanvas.Children.Add(r);
        }

        private void AddBand(Canvas target, double x, double y, double w, double h, Brush fill, Brush stroke, double radius)
        {
            var r = new Rectangle
            {
                Width = Math.Max(1, w),
                Height = Math.Max(1, h),
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = stroke != null ? 1 : 0,
                RadiusX = radius,
                RadiusY = radius,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            target.Children.Add(r);
        }

        private void AddTrimGrip(double x, double y, double h)
        {
            var r = new Rectangle
            {
                Width = 3,
                Height = h,
                Fill = DarkTheme.Success,
                RadiusX = 1.5,
                RadiusY = 1.5,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            _tracksCanvas.Children.Add(r);
        }

        private void OnRulerMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_project == null) return;
            var target = e.OriginalSource as FrameworkElement;
            string tag = target == null ? null : target.Tag as string;
            if (tag == "render-start" || tag == "render-end")
            {
                _dragKind = tag;
                _dragMoved = false;
                _rangeDragStartX = e.GetPosition(_rulerCanvas).X;
                _rangeDragStartEnd = _project.GetRenderEnd();
                _rangeSecondsPerPixel = _viewDurationSec / Math.Max(1, _rulerCanvas.ActualWidth - 20);
                _rangeAutoExtension = 0;
                _rulerCanvas.CaptureMouse();
                e.Handled = true;
                return;
            }
            _dragKind = "scrub";
            _lastScrubTick = 0;
            double t = XToTime(e.GetPosition(_rulerCanvas).X);
            ScrubTo(t);
            _rulerCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnTracksMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_project == null) return;
            Point p = e.GetPosition(_tracksCanvas);
            var fe = e.OriginalSource as FrameworkElement;
            bool isCtrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

            if (fe != null && fe.Tag is VideoClipItem)
            {
                var clip = (VideoClipItem)fe.Tag;
                if (isCtrl)
                {
                    if (_selectedIds.Contains(clip.Id))
                    {
                        _selectedIds.Remove(clip.Id);
                        _selectedId = _selectedIds.Count > 0 ? System.Linq.Enumerable.First(_selectedIds) : "";
                    }
                    else
                    {
                        _selectedIds.Add(clip.Id);
                        _selectedId = clip.Id;
                    }
                }
                else
                {
                    if (!_selectedIds.Contains(clip.Id))
                    {
                        _selectedIds.Clear();
                        _selectedIds.Add(clip.Id);
                        _selectedId = clip.Id;
                    }
                    else
                    {
                        _selectedId = clip.Id;
                    }
                }
                if (LayerSelected != null) LayerSelected(_selectedId);
                if (isCtrl)
                {
                    Redraw();
                    e.Handled = true;
                    return;
                }

                double cx1 = TimeToX(clip.TimelineStart);
                double cx2 = TimeToX(clip.TimelineEnd);
                if (Math.Abs(p.X - cx1) <= 8) _dragKind = "clip_left";
                else if (Math.Abs(p.X - cx2) <= 8) _dragKind = "clip_right";
                else _dragKind = "clip_move";

                _dragTarget = clip;
                _dragStartX = p.X;
                _dragStartTime = XToTime(p.X);
                _origStartSec = clip.SourceStart;
                _origEndSec = clip.SourceEnd;
                _origTimelineStart = clip.TimelineStart;
                _linkedAudioStarts.Clear();
                _linkedAudioBounds.Clear();
                _linkedMinDelta = double.NegativeInfinity;
                _linkedMaxDelta = double.PositiveInfinity;
                if (!_expandedVideoTracks.Contains(clip.VideoTrack))
                    CaptureLinkedAudio(clip);
                _dragMoved = false;
                _tracksCanvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }

            if (fe != null && fe.Tag is AudioClipItem)
            {
                var aclip = (AudioClipItem)fe.Tag;
                if (isCtrl)
                {
                    if (_selectedIds.Contains(aclip.Id))
                    {
                        _selectedIds.Remove(aclip.Id);
                        _selectedId = _selectedIds.Count > 0 ? System.Linq.Enumerable.First(_selectedIds) : "";
                    }
                    else
                    {
                        _selectedIds.Add(aclip.Id);
                        _selectedId = aclip.Id;
                    }
                }
                else
                {
                    if (!_selectedIds.Contains(aclip.Id))
                    {
                        _selectedIds.Clear();
                        _selectedIds.Add(aclip.Id);
                        _selectedId = aclip.Id;
                    }
                    else
                    {
                        _selectedId = aclip.Id;
                    }
                }
                if (LayerSelected != null) LayerSelected(_selectedId);
                if (isCtrl)
                {
                    Redraw();
                    e.Handled = true;
                    return;
                }

                double ax1 = TimeToX(aclip.TimelineStart);
                double ax2 = TimeToX(aclip.TimelineEnd);
                if (Math.Abs(p.X - ax1) <= 8) _dragKind = "audio_left";
                else if (Math.Abs(p.X - ax2) <= 8) _dragKind = "audio_right";
                else _dragKind = "audio_move";

                _dragTarget = aclip;
                _dragStartX = p.X;
                _dragStartTime = XToTime(p.X);
                _origStartSec = aclip.SourceStart;
                _origEndSec = aclip.SourceEnd;
                _origTimelineStart = aclip.TimelineStart;
                _dragMoved = false;
                _tracksCanvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }

            if (fe != null && fe.Tag is LayerRowRef)
            {
                var lr = (LayerRowRef)fe.Tag;
                if (isCtrl)
                {
                    if (_selectedIds.Contains(lr.Id))
                    {
                        _selectedIds.Remove(lr.Id);
                        _selectedId = _selectedIds.Count > 0 ? System.Linq.Enumerable.First(_selectedIds) : "";
                    }
                    else
                    {
                        _selectedIds.Add(lr.Id);
                        _selectedId = lr.Id;
                    }
                }
                else
                {
                    if (!_selectedIds.Contains(lr.Id))
                    {
                        _selectedIds.Clear();
                        _selectedIds.Add(lr.Id);
                        _selectedId = lr.Id;
                    }
                    else
                    {
                        _selectedId = lr.Id;
                    }
                }
                if (LayerSelected != null) LayerSelected(_selectedId);
                if (isCtrl)
                {
                    Redraw();
                    e.Handled = true;
                    return;
                }

                double x1 = TimeToX(lr.StartSec);
                double x2 = TimeToX(lr.EndSec);
                if (Math.Abs(p.X - x1) <= 7) _dragKind = "bar_left";
                else if (Math.Abs(p.X - x2) <= 7) _dragKind = "bar_right";
                else _dragKind = "bar_move";

                _dragTarget = lr;
                _dragStartX = p.X;
                _dragStartTime = XToTime(p.X);
                _origStartSec = lr.StartSec;
                _origEndSec = lr.EndSec;
                _dragMoved = false;
                _tracksCanvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }

            if (_selectedIds.Count > 0) SetSelectedLayer(null);
            _dragKind = "scrub";
            _lastScrubTick = 0;
            double t = XToTime(p.X);
            ScrubTo(t);
            _tracksCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnTracksRightClick(object sender, MouseButtonEventArgs e)
        {
            if (_project == null) return;
            var fe = e.OriginalSource as FrameworkElement;
            if (fe != null && fe.Tag is VideoClipItem)
            {
                var clip = (VideoClipItem)fe.Tag;
                if (!_selectedIds.Contains(clip.Id))
                {
                    _selectedIds.Clear();
                    _selectedIds.Add(clip.Id);
                    _selectedId = clip.Id;
                }
                else
                {
                    _selectedId = clip.Id;
                }
                if (LayerSelected != null) LayerSelected(_selectedId);
                Redraw();
                ShowClipContextMenu(clip);
                e.Handled = true;
                return;
            }
            if (fe != null && fe.Tag is AudioClipItem)
            {
                var aclip = (AudioClipItem)fe.Tag;
                if (!_selectedIds.Contains(aclip.Id))
                {
                    _selectedIds.Clear();
                    _selectedIds.Add(aclip.Id);
                    _selectedId = aclip.Id;
                }
                else
                {
                    _selectedId = aclip.Id;
                }
                if (LayerSelected != null) LayerSelected(_selectedId);
                Redraw();
                ShowAudioClipContextMenu(aclip);
                e.Handled = true;
                return;
            }
            if (fe != null && fe.Tag is LayerRowRef)
            {
                var lr = (LayerRowRef)fe.Tag;
                if (!_selectedIds.Contains(lr.Id))
                {
                    _selectedIds.Clear();
                    _selectedIds.Add(lr.Id);
                    _selectedId = lr.Id;
                }
                else
                {
                    _selectedId = lr.Id;
                }
                if (LayerSelected != null) LayerSelected(_selectedId);
                Redraw();
                ShowLayerContextMenu(lr);
                e.Handled = true;
                return;
            }

            if (_project.Clips.Count > 0)
            {
                ShowClipContextMenu(GetSelectedClip() ?? _project.Clips[0]);
            }
            e.Handled = true;
        }

        private void ShowClipContextMenu(VideoClipItem clip)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Layer properties", () => FireQuick("layer_properties:" + clip.Id));
            AddMenuItem(menu, "✂ Split Clip at Playhead (C / Ctrl+Shift+D)", () => FireQuick("split"));
            AddMenuItem(menu, "Duplicate This Clip (Ctrl+D)", () => FireQuick("duplicate_clip:" + clip.Id));
            if (_project.Clips.Count > 1)
            {
                AddMenuItem(menu, "Delete This Clip (Delete)", () => FireQuick("delete_clip:" + clip.Id));
            }
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Trim Left Edge to Playhead (B)", () => FireQuick("trim_in"));
            AddMenuItem(menu, "Trim Right Edge to Playhead (N)", () => FireQuick("trim_out"));
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Scale (S)", () => { _selectedId = clip.Id; TogglePropertyDrawer("Scale"); });
            AddMenuItem(menu, "Clip Speed (T)", () => { _selectedId = clip.Id; TogglePropertyDrawer("Opacity"); });
            AddMenuItem(menu, "Video Rotation (R)", () => { _selectedId = clip.Id; TogglePropertyDrawer("Rotation"); });
            AddMenuItem(menu, ShowWaveforms ? "Hide Audio Waveforms (L)" : "Show Audio Waveforms (L)", () => { ShowWaveforms = !ShowWaveforms; Redraw(); });
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "+ Add Text Overlay (Ctrl+T)", () => FireQuick("add_text"));
            AddMenuItem(menu, "+ Add Image Overlay (Ctrl+I)", () => FireQuick("add_img"));
            AddMenuItem(menu, "+ Add Blur Box", () => FireQuick("add_blur"));
            menu.IsOpen = true;
        }

        private void ShowAudioContextMenu(AudioTrackInfo tr)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Mute 3s at Playhead on this Track", () => FireQuick("mute_audio:" + tr.AudioOrderIndex));
            AddMenuItem(menu, "Restore Full Audio Track Clip", () => FireQuick("restore_audio:" + tr.AudioOrderIndex));
            AddMenuItem(menu, tr.Included ? "Exclude Track from Export" : "Include Track in Export", () =>
            {
                if (BeforeEditMutation != null) BeforeEditMutation();
                tr.Included = !tr.Included;
                if (AudioMixChanged != null) AudioMixChanged();
                Redraw();
                if (LayersModified != null) LayersModified();
            });
            menu.IsOpen = true;
        }

        private void ShowAudioClipContextMenu(AudioClipItem ac)
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "Layer properties", () => FireQuick("layer_properties:" + ac.Id));
            AddMenuItem(menu, "✂ Split Audio Clip at Playhead (C)", () => FireQuick("split"));
            AddMenuItem(menu, "Duplicate Audio Clip (Ctrl+D)", () => FireQuick("duplicate"));
            AddMenuItem(menu, "Delete Audio Clip (Delete)", () => FireQuick("delete_selected"));
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Restore Full Audio Track", () => FireQuick("restore_audio:" + ac.AudioOrderIndex));
            AddMenuItem(menu, "Mute 3s at Playhead on this Track", () => FireQuick("mute_audio:" + ac.AudioOrderIndex));
            menu.IsOpen = true;
        }

        private void ShowLayerContextMenu(LayerRowRef lr)
        {
            var menu = new ContextMenu();
            if (!(lr.Model is AudioMuteRange))
            {
                AddMenuItem(menu, "Layer properties", () => FireQuick("layer_properties:" + lr.Id));
            AddMenuItem(menu, "Transform: Scale (S)", () => { _selectedId = lr.Id; TogglePropertyDrawer("Scale"); });
                AddMenuItem(menu, "Transform: Position (P)", () => { _selectedId = lr.Id; TogglePropertyDrawer("Position"); });
                AddMenuItem(menu, lr.Model is BlurBox ? "Blur Strength (T)" : "Transform: Opacity (T)", () => { _selectedId = lr.Id; TogglePropertyDrawer("Opacity"); });
                menu.Items.Add(new Separator());
            }
            AddMenuItem(menu, "Set In Point to Playhead ([)", () =>
            {
                if (BeforeEditMutation != null) BeforeEditMutation();
                ApplyLayerTiming(lr.Model, Math.Min(_currentTimelineTime, lr.EndSec - 0.15), lr.EndSec);
                Redraw();
                if (LayersModified != null) LayersModified();
            });
            AddMenuItem(menu, "Set Out Point to Playhead (])", () =>
            {
                if (BeforeEditMutation != null) BeforeEditMutation();
                ApplyLayerTiming(lr.Model, lr.StartSec, Math.Max(lr.StartSec + 0.15, _currentTimelineTime));
                Redraw();
                if (LayersModified != null) LayersModified();
            });
            AddMenuItem(menu, "Duplicate Layer (Ctrl+D)", () => FireQuick("duplicate"));
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Delete Layer (Delete)", () => RemoveLayer(lr));
            menu.IsOpen = true;
        }

        private static void AddMenuItem(ContextMenu menu, string header, Action onClick)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (s, e) => onClick();
            menu.Items.Add(mi);
        }

        private void FireQuick(string cmd)
        {
            if (QuickActionRequested != null) QuickActionRequested(cmd);
        }

        private void OnTimelineMouseMove(object sender, MouseEventArgs e)
        {
            if (_project == null) return;
            Point p = _rulerCanvas.IsMouseCaptured ? e.GetPosition(_rulerCanvas) : e.GetPosition(_tracksCanvas);

            // Hover edge resize cursor feedback when not dragging
            if (_dragKind == null && !_tracksCanvas.IsMouseCaptured)
            {
                var fe = e.OriginalSource as FrameworkElement;
                if (fe != null && fe.Tag is VideoClipItem)
                {
                    var c = (VideoClipItem)fe.Tag;
                    double x1 = TimeToX(c.TimelineStart), x2 = TimeToX(c.TimelineEnd);
                    _tracksCanvas.Cursor = (Math.Abs(p.X - x1) <= 8 || Math.Abs(p.X - x2) <= 8) ? Cursors.SizeWE : Cursors.SizeAll;
                }
                else if (fe != null && fe.Tag is AudioClipItem)
                {
                    var ac = (AudioClipItem)fe.Tag;
                    double x1 = TimeToX(ac.TimelineStart), x2 = TimeToX(ac.TimelineEnd);
                    _tracksCanvas.Cursor = (Math.Abs(p.X - x1) <= 8 || Math.Abs(p.X - x2) <= 8) ? Cursors.SizeWE : Cursors.SizeAll;
                }
                else if (fe != null && fe.Tag is LayerRowRef)
                {
                    var l = (LayerRowRef)fe.Tag;
                    double x1 = TimeToX(l.StartSec), x2 = TimeToX(l.EndSec);
                    _tracksCanvas.Cursor = (Math.Abs(p.X - x1) <= 7 || Math.Abs(p.X - x2) <= 7) ? Cursors.SizeWE : Cursors.SizeAll;
                }
                else
                {
                    _tracksCanvas.Cursor = Cursors.Hand;
                }
                return;
            }

            if (_dragKind == "pan")
            {
                double usable = Math.Max(10, _tracksCanvas.ActualWidth - 20);
                double totalDur = GetTotalTimelineDuration();
                EnsureViewportBounds(totalDur);
                double dx = p.X - _dragStartX;
                _viewStartSec = _origViewStartSec - (dx / usable) * _viewDurationSec;
                EnsureViewportBounds(totalDur);
                Redraw();
                return;
            }

            double t = XToTime(p.X);

            if (_dragKind == "render-start" || _dragKind == "render-end")
            {
                if (!_dragMoved && BeforeEditMutation != null) BeforeEditMutation();
                _dragMoved = true;
                double at = Math.Round(XToTime(e.GetPosition(_rulerCanvas).X), 2);
                if (_dragKind == "render-start")
                    _project.RenderStart = Math.Min(at, Math.Max(0, _project.GetRenderEnd() - 0.05));
                else
                {
                    _rangePointer = e.GetPosition(_rulerCanvas);
                    UpdateRenderEndDrag(_rangePointer.X);
                    if (_rangePointer.X >= _rulerCanvas.ActualWidth - 7 && _rangePointer.X > _rangeDragStartX + 2)
                    {
                        if (!_rangeEdgeTimer.IsEnabled) _rangeEdgeTimer.Start();
                    }
                    else _rangeEdgeTimer.Stop();
                    return;
                }
                DrawRenderRange();
                return;
            }

            if (_dragKind == "scrub")
            {
                ScrubTo(t);
                return;
            }

            if (!_dragMoved && Math.Abs(p.X - _dragStartX) > 3)
            {
                _dragMoved = true;
                if (BeforeEditMutation != null) BeforeEditMutation();
            }

            if (!_dragMoved) return;

            if (_dragTarget is VideoClipItem)
            {
                var clip = (VideoClipItem)_dragTarget;
                double dur = clip.MediaDuration > 0 ? clip.MediaDuration : _project.Source.DurationSec;
                double deltaTimeline = t - _dragStartTime;
                var track = _project.Clips.Where(c => c.VideoTrack == clip.VideoTrack).ToList();
                int curIdx = track.IndexOf(clip);

                if (_dragKind == "clip_left")
                {
                    double minTlStart = curIdx > 0 ? track[curIdx - 1].TimelineEnd : 0.0;
                    double minDelta = Math.Max(-_origStartSec / clip.Speed, minTlStart - _origTimelineStart);
                    double maxDelta = ((_origEndSec - _origStartSec) - 0.15) / clip.Speed;
                    double clampedDelta = Math.Max(minDelta, Math.Min(maxDelta, deltaTimeline));
                    clip.TimelineStart = _origTimelineStart + clampedDelta;
                    clip.SourceStart = _origStartSec + clampedDelta * clip.Speed;
                    foreach (var kv in _linkedAudioBounds)
                    {
                        var ac = kv.Key;
                        double acOrigTl = kv.Value[0], acOrigSrcS = kv.Value[1], acOrigSrcE = kv.Value[2];
                        if (Math.Abs(acOrigTl - _origTimelineStart) < 0.15)
                        {
                            double aMin = -acOrigSrcS / ac.Speed;
                            double aMax = ((acOrigSrcE - acOrigSrcS) - 0.15) / ac.Speed;
                            double d = Math.Max(aMin, Math.Min(aMax, clampedDelta));
                            ac.TimelineStart = acOrigTl + d;
                            ac.SourceStart = acOrigSrcS + d * ac.Speed;
                        }
                    }
                    _project.RecalculateClipLayout();
                    Redraw();
                }
                else if (_dragKind == "clip_right")
                {
                    double origTlEnd = _origTimelineStart + (_origEndSec - _origStartSec) / clip.Speed;
                    double maxTlEnd = (curIdx >= 0 && curIdx + 1 < track.Count)
                        ? track[curIdx + 1].TimelineStart : double.MaxValue;
                    double minDelta = -((_origEndSec - _origStartSec) - 0.15) / clip.Speed;
                    double maxDelta = Math.Min((dur - _origEndSec) / clip.Speed, maxTlEnd - origTlEnd);
                    double clampedDelta = Math.Max(minDelta, Math.Min(maxDelta, deltaTimeline));
                    clip.SourceEnd = _origEndSec + clampedDelta * clip.Speed;
                    foreach (var kv in _linkedAudioBounds)
                    {
                        var ac = kv.Key;
                        double acOrigTl = kv.Value[0], acOrigSrcS = kv.Value[1], acOrigSrcE = kv.Value[2];
                        double acOrigTlEnd = acOrigTl + (acOrigSrcE - acOrigSrcS) / ac.Speed;
                        double aDur = ac.MediaDuration > 0 ? ac.MediaDuration : dur;
                        if (Math.Abs(acOrigTlEnd - origTlEnd) < 0.15)
                        {
                            double aMin = -((acOrigSrcE - acOrigSrcS) - 0.15) / ac.Speed;
                            double aMax = (aDur - acOrigSrcE) / ac.Speed;
                            double d = Math.Max(aMin, Math.Min(aMax, clampedDelta));
                            ac.SourceEnd = acOrigSrcE + d * ac.Speed;
                        }
                    }
                    _project.RecalculateClipLayout();
                    Redraw();
                }
                else if (_dragKind == "clip_move")
                {
                    double newStart = Math.Max(0.0, _origTimelineStart + deltaTimeline);
                    double minAllowed = (curIdx > 0) ? track[curIdx - 1].TimelineEnd : 0.0;
                    double maxAllowed = (curIdx >= 0 && curIdx + 1 < track.Count)
                        ? (track[curIdx + 1].TimelineStart - clip.TimelineDuration)
                        : Math.Max(0.0, GetTotalTimelineDuration() * 1.5);

                    bool swapped = false;
                    if (_linkedAudioStarts.Count == 0 && track.Count > 1 && curIdx >= 0)
                    {
                        if (curIdx > 0 && newStart < minAllowed - 0.05)
                        {
                            var prev = track[curIdx - 1];
                            if (t < prev.TimelineStart + prev.TimelineDuration * 0.55)
                            {
                                double prevOrig = prev.TimelineStart;
                                clip.TimelineStart = prevOrig;
                                prev.TimelineStart = clip.TimelineEnd;
                                _origTimelineStart = clip.TimelineStart;
                                _dragStartTime = t;
                                swapped = true;
                            }
                        }
                        else if (curIdx + 1 < track.Count && newStart > maxAllowed + 0.05)
                        {
                            var next = track[curIdx + 1];
                            if (t > next.TimelineStart + next.TimelineDuration * 0.45)
                            {
                                double nextOrig = next.TimelineStart;
                                next.TimelineStart = _origTimelineStart;
                                clip.TimelineStart = Math.Max(next.TimelineEnd, nextOrig);
                                _origTimelineStart = clip.TimelineStart;
                                _dragStartTime = t;
                                swapped = true;
                            }
                        }
                    }

                    if (!swapped)
                    {
                        minAllowed = Math.Max(minAllowed, _origTimelineStart + _linkedMinDelta);
                        maxAllowed = Math.Min(maxAllowed, _origTimelineStart + _linkedMaxDelta);
                        clip.TimelineStart = Math.Max(minAllowed, Math.Min(Math.Max(minAllowed, maxAllowed), newStart));
                        foreach (var audio in _linkedAudioStarts)
                            audio.Key.TimelineStart = audio.Value + clip.TimelineStart - _origTimelineStart;
                    }
                    _project.RecalculateClipLayout();
                    Redraw();
                }
            }
            else if (_dragTarget is AudioClipItem)
            {
                var aclip = (AudioClipItem)_dragTarget;
                AudioTrackInfo parentTr = null;
                foreach (var tr in _project.Source.AudioTracks)
                    if (tr.AudioOrderIndex == aclip.AudioOrderIndex) { parentTr = tr; break; }
                if (parentTr != null && parentTr.Clips != null)
                {
                    double dur = aclip.MediaDuration > 0 ? aclip.MediaDuration : _project.Source.DurationSec;
                    double deltaTimeline = t - _dragStartTime;
                    int curIdx = parentTr.Clips.IndexOf(aclip);

                    if (_dragKind == "audio_left")
                    {
                        double minTlStart = curIdx > 0 ? parentTr.Clips[curIdx - 1].TimelineEnd : 0.0;
                        double minDelta = Math.Max(-_origStartSec / aclip.Speed, minTlStart - _origTimelineStart);
                        double maxDelta = ((_origEndSec - _origStartSec) - 0.15) / aclip.Speed;
                        double clampedDelta = Math.Max(minDelta, Math.Min(maxDelta, deltaTimeline));
                        aclip.TimelineStart = _origTimelineStart + clampedDelta;
                        aclip.SourceStart = _origStartSec + clampedDelta * aclip.Speed;
                    }
                    else if (_dragKind == "audio_right")
                    {
                        double origTlEnd = _origTimelineStart + (_origEndSec - _origStartSec) / aclip.Speed;
                        double maxTlEnd = (curIdx >= 0 && curIdx + 1 < parentTr.Clips.Count)
                            ? parentTr.Clips[curIdx + 1].TimelineStart : double.MaxValue;
                        double minDelta = -((_origEndSec - _origStartSec) - 0.15) / aclip.Speed;
                        double maxDelta = Math.Min((dur - _origEndSec) / aclip.Speed, maxTlEnd - origTlEnd);
                        double clampedDelta = Math.Max(minDelta, Math.Min(maxDelta, deltaTimeline));
                        aclip.SourceEnd = _origEndSec + clampedDelta * aclip.Speed;
                    }
                    else if (_dragKind == "audio_move")
                    {
                        double minAllowed = (curIdx > 0) ? parentTr.Clips[curIdx - 1].TimelineEnd : 0.0;
                        double maxAllowed = (curIdx >= 0 && curIdx + 1 < parentTr.Clips.Count)
                            ? (parentTr.Clips[curIdx + 1].TimelineStart - aclip.TimelineDuration)
                            : Math.Max(0.0, GetTotalTimelineDuration() * 1.5);
                        double newStart = _origTimelineStart + deltaTimeline;
                        aclip.TimelineStart = Math.Max(minAllowed, Math.Min(Math.Max(minAllowed, maxAllowed), newStart));
                    }
                    _project.RecalculateAudioTrackLayout(parentTr);
                    Redraw();
                }
            }
            else if (_dragTarget is LayerRowRef)
            {
                var lr = (LayerRowRef)_dragTarget;
                double totalDur = GetTotalTimelineDuration();
                double delta = t - _dragStartTime;
                double newS = _origStartSec;
                double newE = _origEndSec;

                if (_dragKind == "bar_move")
                {
                    double len = _origEndSec - _origStartSec;
                    newS = Math.Max(0, Math.Min(totalDur - len, _origStartSec + delta));
                    newE = newS + len;
                }
                else if (_dragKind == "bar_left")
                {
                    newS = Math.Max(0, Math.Min(_origEndSec - 0.15, _origStartSec + delta));
                }
                else if (_dragKind == "bar_right")
                {
                    newE = Math.Min(totalDur, Math.Max(_origStartSec + 0.15, _origEndSec + delta));
                }

                ApplyLayerTiming(lr.Model, newS, newE);
                Redraw();
            }
        }

        private void ScrubTo(double time)
        {
            UpdateTime(time);
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now - _lastScrubTick < System.Diagnostics.Stopwatch.Frequency / 18) return;
            _lastScrubTick = now;
            if (ScrubRequested != null) ScrubRequested(time);
        }

        private void CaptureLinkedAudio(VideoClipItem video)
        {
            foreach (var track in _project.Source.AudioTracks.Where(t => t.VideoTrack == video.VideoTrack))
            {
                var linked = track.Clips.Where(c => c.TimelineEnd > video.TimelineStart + 0.001 &&
                    c.TimelineStart < video.TimelineEnd - 0.001).ToList();
                foreach (var clip in linked)
                {
                    _linkedAudioStarts.Add(clip, clip.TimelineStart);
                    _linkedAudioBounds[clip] = new[] { clip.TimelineStart, clip.SourceStart, clip.SourceEnd };
                    _linkedMinDelta = Math.Max(_linkedMinDelta, -clip.TimelineStart);
                    foreach (var other in track.Clips.Except(linked))
                    {
                        if (other.TimelineEnd <= clip.TimelineStart + 0.001)
                            _linkedMinDelta = Math.Max(_linkedMinDelta, other.TimelineEnd - clip.TimelineStart);
                        if (other.TimelineStart >= clip.TimelineEnd - 0.001)
                            _linkedMaxDelta = Math.Min(_linkedMaxDelta, other.TimelineStart - clip.TimelineEnd);
                    }
                }
            }
        }

        private void OnTimelineMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind != null)
            {
                _rangeEdgeTimer.Stop();
                bool wasScrub = _dragKind == "scrub";
                if (wasScrub && SeekRequested != null)
                    SeekRequested(XToTime(e.GetPosition(_rulerCanvas).X));
                bool wasEdit = (_dragKind != "scrub" && _dragKind != "pan" && _dragMoved);
                _dragKind = null;
                _dragTarget = null;
                _linkedAudioStarts.Clear();
                _linkedAudioBounds.Clear();
                if (_rulerCanvas.IsMouseCaptured) _rulerCanvas.ReleaseMouseCapture();
                if (_tracksCanvas.IsMouseCaptured) _tracksCanvas.ReleaseMouseCapture();
                if (wasEdit && LayersModified != null) LayersModified();
                else if (wasScrub && _expandedProperties.Count > 0) Redraw();
            }
        }

        private void OnTracksAnyMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_project == null) return;
            bool isAltLeft = (e.ChangedButton == MouseButton.Left && (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt);
            if (e.ChangedButton == MouseButton.Middle || isAltLeft)
            {
                _dragKind = "pan";
                _dragStartX = e.GetPosition(_tracksCanvas).X;
                _origViewStartSec = _viewStartSec;
                _tracksCanvas.CaptureMouse();
                e.Handled = true;
            }
        }

        private void OnTimelineAnyMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind == "pan")
            {
                _dragKind = null;
                if (_tracksCanvas.IsMouseCaptured) _tracksCanvas.ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        private void OnTimelinePreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_project == null) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            double totalDur = GetTotalTimelineDuration();
            EnsureViewportBounds(totalDur);

            if (shift)
            {
                double panStep = (_viewDurationSec * 0.14) * (e.Delta > 0 ? -1 : 1);
                _viewStartSec += panStep;
                EnsureViewportBounds(totalDur);
                Redraw();
                e.Handled = true;
                return;
            }

            Point rulerPos = e.GetPosition(_rulerCanvas);
            bool overRulerOrZoomBar = (rulerPos.Y >= 0 && rulerPos.Y <= RulerHeight) || _panCanvas.IsMouseOver;
            bool noVertOverflow = _scrollViewer.ScrollableHeight <= 1.0;

            if (ctrl || alt || overRulerOrZoomBar || noVertOverflow)
            {
                Point p = e.GetPosition(_tracksCanvas);
                double anchor = (p.X >= 0 && p.X <= _tracksCanvas.ActualWidth) ? XToTime(p.X) : _currentTimelineTime;
                double step = e.Delta > 0 ? 0.08 : -0.08;
                SetZoomNormalized(_zoomNorm + step, anchor);
                e.Handled = true;
            }
        }

        private void DrawPanBar()
        {
            if (_panCanvas == null) return;
            _panCanvas.Children.Clear();
            double pw = _panCanvas.ActualWidth;
            double ph = _panCanvas.ActualHeight;
            if (pw < 20 || ph < 8 || _project == null) return;

            double total = GetTotalTimelineDuration();
            EnsureViewportBounds(total);
            double startRatio = Math.Max(0, Math.Min(1, _viewStartSec / Math.Max(0.01, total)));
            double lenRatio = Math.Max(0.02, Math.Min(1.0 - startRatio, _viewDurationSec / Math.Max(0.01, total)));

            double thumbX = startRatio * pw;
            double thumbW = Math.Max(22.0, lenRatio * pw);
            if (thumbX + thumbW > pw) thumbX = Math.Max(0, pw - thumbW);

            var thumb = new Border
            {
                Width = thumbW,
                Height = Math.Max(8, ph - 10),
                CornerRadius = new CornerRadius(4),
                Background = _zoomNorm > 0.01 ? DarkTheme.Accent : DarkTheme.BorderBrush,
                BorderBrush = _zoomNorm > 0.01 ? DarkTheme.AccentLight : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Opacity = _zoomNorm > 0.01 ? 0.92 : 0.45,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(thumb, thumbX);
            Canvas.SetTop(thumb, 5);
            _panCanvas.Children.Add(thumb);

            // Subtle label inside pan bar when zoomed in
            if (_zoomNorm > 0.01 && pw > 160)
            {
                string span = string.Format("View: {0} - {1}  (Alt+Drag / Shift+Wheel to Pan)",
                    TimeFormat.FormatShort(_viewStartSec), TimeFormat.FormatShort(_viewStartSec + _viewDurationSec));
                var txt = new TextBlock { Text = span, Foreground = DarkTheme.TextMuted, FontSize = 9.5, IsHitTestVisible = false };
                Canvas.SetLeft(txt, 8);
                Canvas.SetTop(txt, 5);
                _panCanvas.Children.Add(txt);
            }
        }

        private void OnPanBarMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_project == null) return;
            _dragKind = "panbar";
            _dragStartX = e.GetPosition(_panCanvas).X;
            _origViewStartSec = _viewStartSec;
            _panCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnPanBarMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragKind != "panbar" || _project == null) return;
            double pw = _panCanvas.ActualWidth;
            if (pw < 20) return;
            double total = GetTotalTimelineDuration();
            EnsureViewportBounds(total);
            double dx = e.GetPosition(_panCanvas).X - _dragStartX;
            _viewStartSec = _origViewStartSec + (dx / pw) * total;
            EnsureViewportBounds(total);
            Redraw();
        }

        private void OnPanBarMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind == "panbar")
            {
                _dragKind = null;
                if (_panCanvas.IsMouseCaptured) _panCanvas.ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        private void ApplyLayerTiming(object model, double s, double e)
        {
            if (model is TextOverlay) { ((TextOverlay)model).StartSec = s; ((TextOverlay)model).EndSec = e; }
            else if (model is ImageOverlay) { ((ImageOverlay)model).StartSec = s; ((ImageOverlay)model).EndSec = e; }
            else if (model is BlurBox) { ((BlurBox)model).StartSec = s; ((BlurBox)model).EndSec = e; }
            else if (model is AudioMuteRange) { ((AudioMuteRange)model).StartSec = s; ((AudioMuteRange)model).EndSec = e; }
        }
    }
}
