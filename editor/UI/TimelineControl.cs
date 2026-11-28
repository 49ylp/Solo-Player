using System;
using System.Collections.Generic;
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
        private const double LeftColWidth = 308.0;
        private const double RulerHeight = 24.0;
        private const double ZoomBarHeight = 26.0;
        private const double RowHeight = 32.0;
        private const double AudioRowHeight = 34.0;
        private const double DrawerRowHeight = 46.0;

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
        public event Action<string> LayerSelected;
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
                        DarkTheme.MakeLabel("Tracks & Layers (C=Split  S/P/T/R=Transform)", true, 9.8, true)
                    }
                }
            };
            leftHdr.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            Grid.SetColumn(leftHdr, 0);
            headerGrid.Children.Add(leftHdr);

            _rulerCanvas = new Canvas { ClipToBounds = true, Cursor = Cursors.Hand };
            _rulerCanvas.SetResourceReference(Panel.BackgroundProperty, "BgHeaderBrush");
            _rulerCanvas.MouseLeftButtonDown += OnRulerMouseDown;
            _rulerCanvas.MouseMove += OnTimelineMouseMove;
            _rulerCanvas.MouseLeftButtonUp += OnTimelineMouseUp;
            _rulerCanvas.SizeChanged += (s, e) => Redraw();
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

            _tracksCanvas = new Canvas { ClipToBounds = true, Cursor = Cursors.Hand };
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

            var btnZoomOut = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 2, 4, 2),
                Cursor = Cursors.Hand,
                ToolTip = "Zoom Out Timeline (-)",
                Content = DarkTheme.MakeIconPath(DarkTheme.IconMountainSmall, DarkTheme.TextMuted, 10.5)
            };
            btnZoomOut.Click += (s, e) => StepZoom(-0.12);
            DockPanel.SetDock(btnZoomOut, Dock.Left);

            _lblZoomInfo = DarkTheme.MakeLabel("Fit", true, 9.5);
            _lblZoomInfo.VerticalAlignment = VerticalAlignment.Center;
            _lblZoomInfo.Width = 52;
            _lblZoomInfo.TextAlignment = TextAlignment.Right;
            _lblZoomInfo.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(_lblZoomInfo, Dock.Right);

            var btnZoomIn = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4, 2, 4, 2),
                Cursor = Cursors.Hand,
                ToolTip = "Zoom In to Frames (+)",
                Content = DarkTheme.MakeIconPath(DarkTheme.IconMountainsBig, DarkTheme.TextMuted, 13.5)
            };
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

        public void SetProject(EditorProject project)
        {
            _project = project;
            _zoomNorm = 0.0;
            _viewStartSec = 0.0;
            _viewDurationSec = 0.0;
            if (_project != null && _project.Clips.Count > 0 && string.IsNullOrEmpty(_selectedId))
            {
                _selectedId = _project.Clips[0].Id;
            }
            UpdateZoomSliderAndLabel();
            Redraw();
        }

        public void SetSelectedLayer(string id)
        {
            _selectedId = id ?? "";
            _selectedIds.Clear();
            if (!string.IsNullOrEmpty(id)) _selectedIds.Add(id);
            Redraw();
        }

        public void TogglePropertyDrawer(string propName)
        {
            if (_project != null && string.IsNullOrEmpty(_selectedId) && _project.Clips.Count > 0)
            {
                _selectedId = _project.Clips[0].Id;
            }
            _activeDrawer = (_activeDrawer == propName) ? "" : propName;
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
                _lblZoomInfo.Text = "Fit";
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
            _rulerCanvas.Children.Clear();
            _layerStack.Children.Clear();
            _tracksCanvas.Children.Clear();

            double w = _rulerCanvas.ActualWidth;
            if (w < 40 || _project == null) return;

            _project.RecalculateClipLayout();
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

            // --- ROW: VIDEO CLIPS SEQUENCE (CapCut / NLE Style) ---
            VideoClipItem selClip = GetSelectedClip();
            bool anyClipSelected = (selClip != null);
            string videoHint = string.Format("{0} clip(s) • {1}", _project.Clips.Count, TimeFormat.FormatShort(dur));
            AddLeftRow(visualIdx, DarkTheme.Accent, "Video Track", videoHint, null, anyClipSelected, true);
            DrawRowBackground(yCursor, RowHeight, visualIdx, w);

            for (int ci = 0; ci < _project.Clips.Count; ci++)
            {
                var clip = _project.Clips[ci];
                if (clip.TimelineEnd < vStart || clip.TimelineStart > vEnd) continue;

                double cx1 = TimeToX(clip.TimelineStart);
                double cx2 = TimeToX(clip.TimelineEnd);
                double cw = Math.Max(6, cx2 - cx1 - 2);
                bool isSel = IsSelected(clip.Id);

                var clipBorder = new Border
                {
                    Width = cw,
                    Height = RowHeight - 6,
                    CornerRadius = new CornerRadius(5),
                    Background = isSel ? DarkTheme.BrushFrom("#38286B") : DarkTheme.BrushFrom("#251E45"),
                    BorderBrush = isSel ? Brushes.White : DarkTheme.Accent,
                    BorderThickness = new Thickness(isSel ? 1.8 : 1),
                    Tag = clip,
                    Cursor = Cursors.SizeAll
                };
                Canvas.SetLeft(clipBorder, cx1);
                Canvas.SetTop(clipBorder, yCursor + 3);
                _tracksCanvas.Children.Add(clipBorder);

                // Draw clipped audio waveform inside this clip block
                float[] cPeaks = clip.WaveformPeaks;
                if (cPeaks == null && _project.Source.AudioTracks.Count > 0)
                    cPeaks = _project.Source.AudioTracks[0].WaveformPeaks;
                if (ShowWaveforms && cPeaks != null && cPeaks.Length > 0)
                {
                    DrawClipWaveformSlice(cPeaks, clip,
                        yCursor + 5, RowHeight - 10, DarkTheme.AccentLight, 0.38);
                }

                double visLeft = Math.Max(6, cx1 + 6);
                if (cx2 - visLeft > 32)
                {
                    string lblTxt = string.Format("#{0} {1:0.##}x", ci + 1, clip.Speed);
                    if (clip.ScalePercent > 101) lblTxt += string.Format(" ({0:0}%)", clip.ScalePercent);
                    var clipLbl = new TextBlock
                    {
                        Text = lblTxt,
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

            // Inline AE Transform Drawer under Video Track if a clip is selected
            if (anyClipSelected && !string.IsNullOrEmpty(_activeDrawer))
            {
                AddInlineDrawerForClip(selClip, yCursor, w);
                yCursor += DrawerRowHeight;
            }

            // --- ROWS: AUDIO TRACK WAVEFORMS (Selectable, Movable, Trimmable Audio Clips + Bottom-Left Volume Slider!) ---
            if (_project.Source.AudioTracks.Count > 0)
            {
                foreach (var tr in _project.Source.AudioTracks)
                {
                    string trTitle = string.IsNullOrWhiteSpace(tr.Title) ? ("Audio " + (tr.AudioOrderIndex + 1)) : tr.Title;
                    Brush waveColor = tr.AudioOrderIndex % 2 == 0 ? DarkTheme.CyanLayer : DarkTheme.AccentLight;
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
                                Background = aSel ? DarkTheme.BrushFrom("#162A44") : DarkTheme.BrushFrom("#0E1525"),
                                BorderBrush = aSel ? Brushes.White : (tr.Included ? waveColor : DarkTheme.Danger),
                                BorderThickness = new Thickness(aSel ? 1.6 : 0.9),
                                Tag = ac,
                                Cursor = Cursors.SizeAll
                            };
                            Canvas.SetLeft(aBar, ax1);
                            Canvas.SetTop(aBar, yCursor + 3);
                            _tracksCanvas.Children.Add(aBar);

                            float[] aPeaks = ac.WaveformPeaks ?? tr.WaveformPeaks;
                            if (ShowWaveforms && aPeaks != null && aPeaks.Length > 0)
                            {
                                DrawWaveformSegment(aPeaks, ac.SourceStart, ac.SourceEnd, ac.TimelineStart, ac.TimelineEnd, ac.Speed,
                                    yCursor + 5, AudioRowHeight - 10, waveColor, tr.Included ? 0.90 : 0.25, tr.Volume);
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
                            if (mx2 > mx1) AddBand(_tracksCanvas, mx1, yCursor + 3, mx2 - mx1, AudioRowHeight - 6, DarkTheme.BrushFrom("#88FB7185"), DarkTheme.Danger, 2);
                        }
                    }

                    yCursor += AudioRowHeight;
                    visualIdx++;
                }
            }

            // --- ROWS: OVERLAY & MUTE LAYERS ---
            for (int i = 0; i < _layerRows.Count; i++)
            {
                var layer = _layerRows[i];
                bool isSel = IsSelected(layer.Id);
                AddLeftRow(visualIdx, layer.Color, layer.Label,
                    string.Format("{0}-{1}", TimeFormat.FormatShort(layer.StartSec), TimeFormat.FormatShort(layer.EndSec)),
                    layer, isSel, false);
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

                if (isSel && !string.IsNullOrEmpty(_activeDrawer) && !(layer.Model is AudioMuteRange))
                {
                    AddInlineDrawerForOverlay(layer, yCursor, w);
                    yCursor += DrawerRowHeight;
                }
            }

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
            DrawPlayheadOnly();
        }

        private void DrawClipWaveformSlice(float[] allPeaks, VideoClipItem clip, double yTop, double height, Brush color, double opacity)
        {
            double vol = (_project != null && _project.Source.AudioTracks.Count > 0) ? _project.Source.AudioTracks[0].Volume : 1.0;
            DrawWaveformSegment(allPeaks, clip.SourceStart, clip.SourceEnd, clip.TimelineStart, clip.TimelineEnd, clip.Speed,
                yTop, height, color, opacity, vol);
        }

        private void DrawWaveformSegment(float[] allPeaks, double srcStart, double srcEnd, double tlStart, double tlEnd, double speed,
            double yTop, double height, Brush color, double opacity, double volumeGain)
        {
            double tlDur = tlEnd - tlStart;
            if (allPeaks == null || allPeaks.Length < 2 || _project == null || _project.Source.DurationSec <= 0 || tlDur <= 0.005)
                return;

            double vStart = _viewStartSec;
            double vEnd = vStart + _viewDurationSec;
            double visStart = Math.Max(tlStart, vStart);
            double visEnd = Math.Min(tlEnd, vEnd);
            if (visEnd <= visStart) return;

            double vx1 = TimeToX(visStart) + 1;
            double vx2 = TimeToX(visEnd) - 1;
            double width = vx2 - vx1;
            if (width < 2) return;

            double srcVisStart = srcStart + (visStart - tlStart) * speed;
            double srcVisEnd = srcStart + (visEnd - tlStart) * speed;
            double dur = _project.Source.DurationSec;

            double midY = yTop + height / 2.0;
            double halfH = Math.Max(1.0, height / 2.0 - 1.0);
            int pxCols = Math.Max(2, (int)Math.Floor(width / 1.5));
            double gain = Math.Max(0.0, Math.Min(2.0, volumeGain));

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                // Center zero-line + sharp pixel-accurate mirrored audio peaks
                ctx.BeginFigure(new Point(vx1, midY), false, false);
                ctx.LineTo(new Point(vx2, midY), true, false);

                for (int col = 0; col < pxCols; col++)
                {
                    double frac0 = col / (double)pxCols;
                    double frac1 = (col + 1) / (double)pxCols;
                    double s0 = srcVisStart + frac0 * (srcVisEnd - srcVisStart);
                    double s1 = srcVisStart + frac1 * (srcVisEnd - srcVisStart);

                    int i0 = Math.Max(0, Math.Min(allPeaks.Length - 1, (int)Math.Floor((s0 / dur) * (allPeaks.Length - 1))));
                    int i1 = Math.Max(i0, Math.Min(allPeaks.Length - 1, (int)Math.Ceiling((s1 / dur) * (allPeaks.Length - 1))));
                    float peak = 0f;
                    for (int k = i0; k <= i1; k++)
                    {
                        if (allPeaks[k] > peak) peak = allPeaks[k];
                    }

                    double amp = Math.Min(1.0, peak * gain) * halfH;
                    if (amp >= 0.7)
                    {
                        double px = vx1 + (col + 0.5) * (width / pxCols);
                        ctx.BeginFigure(new Point(px, midY - amp), false, false);
                        ctx.LineTo(new Point(px, midY + amp), true, false);
                    }
                }
            }
            geo.Freeze();

            _tracksCanvas.Children.Add(new Path
            {
                Data = geo,
                Stroke = color,
                StrokeThickness = 1.25,
                Opacity = opacity,
                IsHitTestVisible = false
            });
        }

        private void AddInlineDrawerForClip(VideoClipItem clip, double yCursor, double width)
        {
            DrawRowBackground(yCursor, DrawerRowHeight, 99, width);
            var box = new Border
            {
                Height = DrawerRowHeight,
                Background = DarkTheme.BgCard,
                BorderBrush = DarkTheme.Accent,
                BorderThickness = new Thickness(2, 0, 0, 1),
                Padding = new Thickness(14, 4, 8, 4)
            };

            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            if (_activeDrawer == "Scale")
            {
                var lblVal = DarkTheme.MakeLabel(string.Format("Clip Zoom: {0:0}%", clip.ScalePercent), false, 10.5, true);
                DockPanel.SetDock(lblVal, Dock.Left);
                row.Children.Add(lblVal);

                var sld = DarkTheme.MakeSlider(100, 250, clip.ScalePercent, 5);
                sld.Margin = new Thickness(8, 0, 0, 0);
                sld.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                sld.ValueChanged += (s, e) =>
                {
                    clip.ScalePercent = sld.Value;
                    lblVal.Text = string.Format("Clip Zoom: {0:0}%", sld.Value);
                    if (LayersModified != null) LayersModified();
                };
                row.Children.Add(sld);
            }
            else if (_activeDrawer == "Rotation")
            {
                var st = new StackPanel { Orientation = Orientation.Horizontal };
                st.Children.Add(DarkTheme.MakeLabel("Rotation:", false, 10.5, true));
                foreach (int deg in new[] { 0, 90, 180, 270 })
                {
                    int d = deg;
                    var b = DarkTheme.MakeButton(d + "°", _project.Crop.RotationDeg == d);
                    b.Padding = new Thickness(6, 2, 6, 2);
                    b.Margin = new Thickness(6, 0, 0, 0);
                    b.Click += (s, e) =>
                    {
                        if (BeforeEditMutation != null) BeforeEditMutation();
                        _project.Crop.RotationDeg = d;
                        Redraw();
                        if (LayersModified != null) LayersModified();
                    };
                    st.Children.Add(b);
                }
                row.Children.Add(st);
            }
            else
            {
                // Speed / Opacity drawer on clip
                var lbl = DarkTheme.MakeLabel(string.Format("Clip Speed: {0:0.00}x", clip.Speed), false, 10.5, true);
                DockPanel.SetDock(lbl, Dock.Left);
                row.Children.Add(lbl);
                var sld = DarkTheme.MakeSlider(0.25, 4.0, clip.Speed, 0.05);
                sld.Margin = new Thickness(8, 0, 0, 0);
                sld.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                sld.ValueChanged += (s, e) =>
                {
                    clip.Speed = Math.Round(sld.Value * 20.0) / 20.0;
                    lbl.Text = string.Format("Clip Speed: {0:0.00}x", clip.Speed);
                    _project.RecalculateClipLayout();
                    if (LayersModified != null) LayersModified();
                };
                row.Children.Add(sld);
            }

            box.Child = row;
            _layerStack.Children.Add(box);
        }

        private void AddInlineDrawerForOverlay(LayerRowRef layer, double yCursor, double width)
        {
            DrawRowBackground(yCursor, DrawerRowHeight, 99, width);
            var box = new Border
            {
                Height = DrawerRowHeight,
                Background = DarkTheme.BgCard,
                BorderBrush = layer.Color,
                BorderThickness = new Thickness(2, 0, 0, 1),
                Padding = new Thickness(14, 4, 8, 4)
            };

            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            if (_activeDrawer == "Scale")
            {
                double wPct = GetScaleWidthPct(layer.Model);
                var lbl = DarkTheme.MakeLabel(string.Format("Scale: {0:0}%", wPct), false, 10.5, true);
                DockPanel.SetDock(lbl, Dock.Left);
                row.Children.Add(lbl);
                var sld = DarkTheme.MakeSlider(5, 95, wPct, 1);
                sld.Margin = new Thickness(8, 0, 0, 0);
                sld.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                sld.ValueChanged += (s, e) =>
                {
                    SetUniformScale(layer.Model, sld.Value / 100.0);
                    lbl.Text = string.Format("Scale: {0:0}%", sld.Value);
                    if (LayersModified != null) LayersModified();
                };
                row.Children.Add(sld);
            }
            else if (_activeDrawer == "Position")
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var sx = DarkTheme.MakeSlider(0, 90, GetPosX(layer.Model) * 100.0, 1);
                sx.ToolTip = "Position X%"; sx.Margin = new Thickness(0, 0, 6, 0);
                sx.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                sx.ValueChanged += (s, e) => { SetPosX(layer.Model, sx.Value / 100.0); if (LayersModified != null) LayersModified(); };

                var sy = DarkTheme.MakeSlider(0, 90, GetPosY(layer.Model) * 100.0, 1);
                sy.ToolTip = "Position Y%";
                sy.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                sy.ValueChanged += (s, e) => { SetPosY(layer.Model, sy.Value / 100.0); if (LayersModified != null) LayersModified(); };

                Grid.SetColumn(sx, 0); Grid.SetColumn(sy, 1);
                grid.Children.Add(sx); grid.Children.Add(sy);
                row.Children.Add(grid);
            }
            else
            {
                if (layer.Model is ImageOverlay)
                {
                    var im = (ImageOverlay)layer.Model;
                    var lbl = DarkTheme.MakeLabel(string.Format("Opacity: {0:0}%", im.Opacity * 100), false, 10.5, true);
                    DockPanel.SetDock(lbl, Dock.Left);
                    row.Children.Add(lbl);
                    var sld = DarkTheme.MakeSlider(0.05, 1.0, im.Opacity, 0.05);
                    sld.Margin = new Thickness(8, 0, 0, 0);
                    sld.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                    sld.ValueChanged += (s, e) => { im.Opacity = sld.Value; lbl.Text = string.Format("Opacity: {0:0}%", im.Opacity * 100); if (LayersModified != null) LayersModified(); };
                    row.Children.Add(sld);
                }
                else if (layer.Model is TextOverlay)
                {
                    var tx = (TextOverlay)layer.Model;
                    var lbl = DarkTheme.MakeLabel(string.Format("Box Bg: {0:0}%", tx.BgOpacity * 100), false, 10.5, true);
                    DockPanel.SetDock(lbl, Dock.Left);
                    row.Children.Add(lbl);
                    var sld = DarkTheme.MakeSlider(0.0, 1.0, tx.BgOpacity, 0.05);
                    sld.Margin = new Thickness(8, 0, 0, 0);
                    sld.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                    sld.ValueChanged += (s, e) => { tx.BgOpacity = sld.Value; lbl.Text = string.Format("Box Bg: {0:0}%", tx.BgOpacity * 100); if (LayersModified != null) LayersModified(); };
                    row.Children.Add(sld);
                }
                else if (layer.Model is BlurBox)
                {
                    var bl = (BlurBox)layer.Model;
                    var lbl = DarkTheme.MakeLabel(string.Format("Blur: x{0}", bl.Strength), false, 10.5, true);
                    DockPanel.SetDock(lbl, Dock.Left);
                    row.Children.Add(lbl);
                    var sld = DarkTheme.MakeSlider(4, 45, bl.Strength, 1);
                    sld.Margin = new Thickness(8, 0, 0, 0);
                    sld.PreviewMouseLeftButtonDown += (s, e) => { if (BeforeEditMutation != null) BeforeEditMutation(); };
                    sld.ValueChanged += (s, e) => { bl.Strength = (int)sld.Value; lbl.Text = string.Format("Blur: x{0}", bl.Strength); if (LayersModified != null) LayersModified(); };
                    row.Children.Add(sld);
                }
            }

            box.Child = row;
            _layerStack.Children.Add(box);
        }

        private double GetScaleWidthPct(object m)
        {
            if (m is ImageOverlay) return ((ImageOverlay)m).WidthNorm * 100.0;
            if (m is TextOverlay) return ((TextOverlay)m).WidthNorm * 100.0;
            if (m is BlurBox) return ((BlurBox)m).WidthNorm * 100.0;
            return 25.0;
        }
        private void SetUniformScale(object m, double wNorm)
        {
            if (m is ImageOverlay)
            {
                var im = (ImageOverlay)m;
                double ratio = im.WidthNorm > 0.01 ? (im.HeightNorm / im.WidthNorm) : 1.0;
                im.WidthNorm = wNorm;
                im.HeightNorm = Math.Min(0.95, Math.Max(0.04, wNorm * ratio));
            }
            else if (m is TextOverlay) { ((TextOverlay)m).WidthNorm = wNorm; }
            else if (m is BlurBox) { ((BlurBox)m).WidthNorm = wNorm; }
        }
        private double GetPosX(object m)
        {
            if (m is ImageOverlay) return ((ImageOverlay)m).XNorm;
            if (m is TextOverlay) return ((TextOverlay)m).XNorm;
            if (m is BlurBox) return ((BlurBox)m).XNorm;
            return 0;
        }
        private double GetPosY(object m)
        {
            if (m is ImageOverlay) return ((ImageOverlay)m).YNorm;
            if (m is TextOverlay) return ((TextOverlay)m).YNorm;
            if (m is BlurBox) return ((BlurBox)m).YNorm;
            return 0;
        }
        private void SetPosX(object m, double v)
        {
            if (m is ImageOverlay) ((ImageOverlay)m).XNorm = v;
            else if (m is TextOverlay) ((TextOverlay)m).XNorm = v;
            else if (m is BlurBox) ((BlurBox)m).XNorm = v;
        }
        private void SetPosY(object m, double v)
        {
            if (m is ImageOverlay) ((ImageOverlay)m).YNorm = v;
            else if (m is TextOverlay) ((TextOverlay)m).YNorm = v;
            else if (m is BlurBox) ((BlurBox)m).YNorm = v;
        }

        private void AddAudioWaveformLeftRow(int visualIdx, Brush color, string title, AudioTrackInfo track)
        {
            var border = new Border
            {
                Height = AudioRowHeight,
                Background = visualIdx % 2 == 0 ? DarkTheme.BgPanel : DarkTheme.BgTrackAlt,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(6, 0, 6, 0)
            };
            var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

            var dot = new Rectangle { Width = 7, Height = 7, RadiusX = 2, RadiusY = 2, Fill = color, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            dock.Children.Add(dot);

            // Clickable Mute / Unmute button right in bottom-left track header
            var btnMute = new Button
            {
                Content = track.Included ? "🔊" : "🔇",
                Width = 22,
                Height = 20,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 4, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = track.Included ? DarkTheme.TextPrimary : DarkTheme.Danger,
                FontSize = 11,
                Cursor = Cursors.Hand,
                ToolTip = "Click to Mute / Unmute this track",
                VerticalAlignment = VerticalAlignment.Center
            };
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
            sldVol.Width = 68;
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
                    _selectedId = track.Clips[0].Id;
                    if (LayerSelected != null) LayerSelected(_selectedId);
                    Redraw();
                }
            };
            dock.Children.Add(lbl);
            border.Child = dock;

            border.MouseRightButtonUp += (s, e) => { ShowAudioContextMenu(track); e.Handled = true; };
            _layerStack.Children.Add(border);
        }

        private void DrawPlayheadOnly()
        {
            _playheadOverlay.Children.Clear();
            var toRemove = new List<UIElement>();
            foreach (UIElement el in _rulerCanvas.Children)
            {
                if (el is Polygon && ((Polygon)el).Tag as string == "PH_HEAD") toRemove.Add(el);
            }
            foreach (var r in toRemove) _rulerCanvas.Children.Remove(r);

            double w = _rulerCanvas.ActualWidth;
            if (_project == null || w < 40) return;

            double px = TimeToX(_currentTimelineTime);
            if (px < 0 || px > w) return;

            var head = new Polygon
            {
                Points = new PointCollection(new[] { new Point(px - 6, 4), new Point(px + 6, 4), new Point(px, 16) }),
                Fill = DarkTheme.AccentLight,
                Tag = "PH_HEAD",
                IsHitTestVisible = false
            };
            _rulerCanvas.Children.Add(head);

            double h = Math.Max(_scrollViewer.ActualHeight, _tracksCanvas.Height);
            _playheadOverlay.Children.Add(new Line
            {
                X1 = px, Y1 = 0, X2 = px, Y2 = h,
                Stroke = DarkTheme.AccentLight,
                StrokeThickness = 1.5,
                IsHitTestVisible = false
            });
        }

        private void AddLeftRow(int rowIdx, Brush dotBrush, string title, string timeHint, LayerRowRef layerRef, bool selected, bool isVideoTrack)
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
                Foreground = selected ? Brushes.White : DarkTheme.TextPrimary,
                FontSize = 11,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            dock.Children.Add(nameLbl);

            border.Child = dock;
            if (isVideoTrack && _project != null && _project.Clips.Count > 0)
            {
                border.MouseLeftButtonDown += (s, e) =>
                {
                    if (GetSelectedClip() == null) _selectedId = _project.Clips[0].Id;
                    if (LayerSelected != null) LayerSelected(_selectedId);
                    Redraw();
                };
                border.MouseRightButtonUp += (s, e) =>
                {
                    var sc = GetSelectedClip() ?? _project.Clips[0];
                    ShowClipContextMenu(sc);
                    e.Handled = true;
                };
            }
            else if (layerRef != null)
            {
                border.MouseLeftButtonDown += (s, e) =>
                {
                    _selectedId = layerRef.Id;
                    if (LayerSelected != null) LayerSelected(layerRef.Id);
                    Redraw();
                };
                border.MouseRightButtonUp += (s, e) => { ShowLayerContextMenu(layerRef); e.Handled = true; };
            }
            _layerStack.Children.Add(border);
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
            _dragKind = "scrub";
            double t = XToTime(e.GetPosition(_rulerCanvas).X);
            if (SeekRequested != null) SeekRequested(t);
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

            _dragKind = "scrub";
            double t = XToTime(p.X);
            if (SeekRequested != null) SeekRequested(t);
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
            AddMenuItem(menu, "Clip Zoom / Scale (S)", () => { _selectedId = clip.Id; TogglePropertyDrawer("Scale"); });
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

            if (_dragKind == "scrub")
            {
                if (SeekRequested != null) SeekRequested(t);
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
                double dur = _project.Source.DurationSec;
                double deltaTimeline = t - _dragStartTime;
                int curIdx = _project.Clips.IndexOf(clip);

                if (_dragKind == "clip_left")
                {
                    double minTlStart = curIdx > 0 ? _project.Clips[curIdx - 1].TimelineEnd : 0.0;
                    double minDelta = Math.Max(-_origStartSec / clip.Speed, minTlStart - _origTimelineStart);
                    double maxDelta = ((_origEndSec - _origStartSec) - 0.15) / clip.Speed;
                    double clampedDelta = Math.Max(minDelta, Math.Min(maxDelta, deltaTimeline));
                    clip.TimelineStart = _origTimelineStart + clampedDelta;
                    clip.SourceStart = _origStartSec + clampedDelta * clip.Speed;
                    _project.RecalculateClipLayout();
                    Redraw();
                    if (LayersModified != null) LayersModified();
                }
                else if (_dragKind == "clip_right")
                {
                    double origTlEnd = _origTimelineStart + (_origEndSec - _origStartSec) / clip.Speed;
                    double maxTlEnd = (curIdx >= 0 && curIdx + 1 < _project.Clips.Count)
                        ? _project.Clips[curIdx + 1].TimelineStart : double.MaxValue;
                    double minDelta = -((_origEndSec - _origStartSec) - 0.15) / clip.Speed;
                    double maxDelta = Math.Min((dur - _origEndSec) / clip.Speed, maxTlEnd - origTlEnd);
                    double clampedDelta = Math.Max(minDelta, Math.Min(maxDelta, deltaTimeline));
                    clip.SourceEnd = _origEndSec + clampedDelta * clip.Speed;
                    _project.RecalculateClipLayout();
                    Redraw();
                    if (LayersModified != null) LayersModified();
                }
                else if (_dragKind == "clip_move")
                {
                    double newStart = Math.Max(0.0, _origTimelineStart + deltaTimeline);
                    double minAllowed = (curIdx > 0) ? _project.Clips[curIdx - 1].TimelineEnd : 0.0;
                    double maxAllowed = (curIdx >= 0 && curIdx + 1 < _project.Clips.Count)
                        ? (_project.Clips[curIdx + 1].TimelineStart - clip.TimelineDuration)
                        : Math.Max(0.0, GetTotalTimelineDuration() * 1.5);

                    bool swapped = false;
                    if (_project.Clips.Count > 1 && curIdx >= 0)
                    {
                        if (curIdx > 0 && newStart < minAllowed - 0.05)
                        {
                            var prev = _project.Clips[curIdx - 1];
                            if (t < prev.TimelineStart + prev.TimelineDuration * 0.55)
                            {
                                double prevOrig = prev.TimelineStart;
                                _project.Clips.RemoveAt(curIdx);
                                _project.Clips.Insert(curIdx - 1, clip);
                                clip.TimelineStart = prevOrig;
                                prev.TimelineStart = clip.TimelineEnd;
                                _origTimelineStart = clip.TimelineStart;
                                _dragStartTime = t;
                                swapped = true;
                            }
                        }
                        else if (curIdx + 1 < _project.Clips.Count && newStart > maxAllowed + 0.05)
                        {
                            var next = _project.Clips[curIdx + 1];
                            if (t > next.TimelineStart + next.TimelineDuration * 0.45)
                            {
                                double nextOrig = next.TimelineStart;
                                _project.Clips.RemoveAt(curIdx);
                                _project.Clips.Insert(curIdx + 1, clip);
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
                        clip.TimelineStart = Math.Max(minAllowed, Math.Min(Math.Max(minAllowed, maxAllowed), newStart));
                    }
                    _project.RecalculateClipLayout();
                    Redraw();
                    if (LayersModified != null) LayersModified();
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
                    double dur = _project.Source.DurationSec;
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
                    if (LayersModified != null) LayersModified();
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

        private void OnTimelineMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind != null)
            {
                bool wasEdit = (_dragKind != "scrub" && _dragKind != "pan" && _dragMoved);
                _dragKind = null;
                _dragTarget = null;
                if (_rulerCanvas.IsMouseCaptured) _rulerCanvas.ReleaseMouseCapture();
                if (_tracksCanvas.IsMouseCaptured) _tracksCanvas.ReleaseMouseCapture();
                if (wasEdit && LayersModified != null) LayersModified();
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
