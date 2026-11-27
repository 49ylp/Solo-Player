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
        private const double LeftColWidth = 285.0;
        private const double RulerHeight = 24.0;
        private const double RowHeight = 32.0;
        private const double AudioRowHeight = 34.0;
        private const double DrawerRowHeight = 46.0;

        private EditorProject _project;
        private double _currentTimelineTime;
        private string _selectedId = "";
        private string _activeDrawer = ""; // "", "Scale", "Position", "Opacity", "Rotation"
        public bool ShowWaveforms { get; set; }

        private readonly Canvas _rulerCanvas;
        private readonly StackPanel _layerStack;
        private readonly Canvas _tracksCanvas;
        private readonly ScrollViewer _scrollViewer;
        private readonly Canvas _playheadOverlay;

        private string _dragKind; // "scrub", "clip_left", "clip_right", "clip_move", "bar_move", "bar_left", "bar_right"
        private object _dragTarget;
        private double _dragStartX;
        private double _dragStartTime;
        private double _origStartSec, _origEndSec;
        private bool _dragMoved;

        public string SelectedId { get { return _selectedId; } }
        public string ActiveDrawer { get { return _activeDrawer; } }

        public event Action<double> SeekRequested;
        public event Action<string> LayerSelected;
        public event Action LayersModified;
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
            _tracksCanvas.MouseRightButtonUp += OnTracksRightClick;
            _tracksCanvas.MouseMove += OnTimelineMouseMove;
            _tracksCanvas.MouseLeftButtonUp += OnTimelineMouseUp;
            Grid.SetColumn(_tracksCanvas, 1);
            bodyGrid.Children.Add(_tracksCanvas);

            _scrollViewer.Content = bodyGrid;
            Grid.SetRow(_scrollViewer, 1);
            Children.Add(_scrollViewer);

            _playheadOverlay = new Canvas { IsHitTestVisible = false, Margin = new Thickness(LeftColWidth, 0, 0, 0), ClipToBounds = true };
            Grid.SetRow(_playheadOverlay, 1);
            Children.Add(_playheadOverlay);
        }

        public void SetProject(EditorProject project)
        {
            _project = project;
            if (_project != null && _project.Clips.Count > 0 && string.IsNullOrEmpty(_selectedId))
            {
                _selectedId = _project.Clips[0].Id;
            }
            Redraw();
        }

        public void SetSelectedLayer(string id)
        {
            _selectedId = id;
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
            DrawPlayheadOnly();
        }

        private double GetTotalTimelineDuration()
        {
            if (_project == null) return 0;
            double d = _project.ComputeTotalOutputDuration();
            return d > 0.05 ? d : 1.0;
        }

        private double TimeToX(double sec)
        {
            double w = _rulerCanvas.ActualWidth;
            double dur = GetTotalTimelineDuration();
            if (w <= 20) return 10;
            double usable = w - 20;
            double ratio = Math.Max(0, Math.Min(1, sec / dur));
            return 10 + ratio * usable;
        }

        private double XToTime(double x)
        {
            double w = _rulerCanvas.ActualWidth;
            double dur = GetTotalTimelineDuration();
            if (w <= 20) return 0;
            double usable = w - 20;
            double ratio = Math.Max(0, Math.Min(1, (x - 10) / usable));
            return ratio * dur;
        }

        private VideoClipItem GetSelectedClip()
        {
            if (_project == null) return null;
            foreach (var c in _project.Clips)
                if (c.Id == _selectedId) return c;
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
            double usableW = w - 20;

            // 1. Time Ruler ticks
            int tickCount = Math.Max(4, (int)(usableW / 95));
            double step = dur / tickCount;
            for (int i = 0; i <= tickCount; i++)
            {
                double t = i * step;
                double tx = TimeToX(t);
                _rulerCanvas.Children.Add(new Line
                {
                    X1 = tx, Y1 = 15, X2 = tx, Y2 = RulerHeight,
                    Stroke = DarkTheme.TextMuted, StrokeThickness = 1
                });
                var lbl = new TextBlock { Text = TimeFormat.FormatShort(t), Foreground = DarkTheme.TextMuted, FontSize = 10 };
                Canvas.SetLeft(lbl, Math.Min(w - 36, tx + 3));
                Canvas.SetTop(lbl, 3);
                _rulerCanvas.Children.Add(lbl);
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
                double cx1 = TimeToX(clip.TimelineStart);
                double cx2 = TimeToX(clip.TimelineEnd);
                double cw = Math.Max(6, cx2 - cx1 - 2);
                bool isSel = (clip.Id == _selectedId);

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
                if (ShowWaveforms && _project.Source.AudioTracks.Count > 0 && _project.Source.AudioTracks[0].WaveformPeaks != null)
                {
                    DrawClipWaveformSlice(_project.Source.AudioTracks[0].WaveformPeaks, clip,
                        cx1 + 2, yCursor + 5, Math.Max(2, cw - 4), RowHeight - 10, DarkTheme.AccentLight, 0.38);
                }

                if (cw > 42)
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
                    Canvas.SetLeft(clipLbl, cx1 + 6);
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

            // --- ROWS: AUDIO TRACK WAVEFORMS (Clipped & Sequenced per VideoClipItem!) ---
            if (ShowWaveforms && _project.Source.AudioTracks.Count > 0)
            {
                foreach (var tr in _project.Source.AudioTracks)
                {
                    string trTitle = "🔊 " + (string.IsNullOrWhiteSpace(tr.Title) ? ("Audio " + (tr.AudioOrderIndex + 1)) : tr.Title);
                    Brush waveColor = tr.AudioOrderIndex % 2 == 0 ? DarkTheme.CyanLayer : DarkTheme.AccentLight;
                    AddAudioWaveformLeftRow(visualIdx, waveColor, trTitle, tr);
                    DrawRowBackground(yCursor, AudioRowHeight, visualIdx, w);

                    foreach (var clip in _project.Clips)
                    {
                        double cx1 = TimeToX(clip.TimelineStart);
                        double cx2 = TimeToX(clip.TimelineEnd);
                        double cw = Math.Max(4, cx2 - cx1 - 2);

                        AddBand(_tracksCanvas, cx1, yCursor + 3, cw, AudioRowHeight - 6,
                            DarkTheme.BrushFrom("#0E1525"), tr.Included ? DarkTheme.BorderBrush : DarkTheme.Danger, 4);

                        if (tr.WaveformPeaks != null && tr.WaveformPeaks.Length > 0)
                        {
                            DrawClipWaveformSlice(tr.WaveformPeaks, clip,
                                cx1 + 1, yCursor + 5, Math.Max(2, cw - 2), AudioRowHeight - 10,
                                waveColor, tr.Included ? 0.85 : 0.25);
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
                bool isSel = (_selectedId == layer.Id);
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
            DrawPlayheadOnly();
        }

        private void DrawClipWaveformSlice(float[] allPeaks, VideoClipItem clip, double xStart, double yTop, double width, double height, Brush color, double opacity)
        {
            if (allPeaks == null || allPeaks.Length < 2 || width < 4 || _project.Source.DurationSec <= 0) return;

            double dur = _project.Source.DurationSec;
            int idxStart = Math.Max(0, Math.Min(allPeaks.Length - 2, (int)Math.Floor((clip.SourceStart / dur) * (allPeaks.Length - 1))));
            int idxEnd = Math.Max(idxStart + 1, Math.Min(allPeaks.Length - 1, (int)Math.Ceiling((clip.SourceEnd / dur) * (allPeaks.Length - 1))));
            int sliceLen = idxEnd - idxStart + 1;
            if (sliceLen < 2) return;

            var geo = new StreamGeometry();
            double midY = yTop + height / 2.0;
            double halfH = height / 2.0;

            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(xStart, midY), true, true);
                for (int i = 0; i < sliceLen; i++)
                {
                    double px = xStart + (i / (double)(sliceLen - 1)) * width;
                    double py = midY - Math.Max(0.5, allPeaks[idxStart + i] * halfH);
                    ctx.LineTo(new Point(px, py), true, false);
                }
                for (int i = sliceLen - 1; i >= 0; i--)
                {
                    double px = xStart + (i / (double)(sliceLen - 1)) * width;
                    double py = midY + Math.Max(0.5, allPeaks[idxStart + i] * halfH);
                    ctx.LineTo(new Point(px, py), true, false);
                }
            }
            geo.Freeze();

            _tracksCanvas.Children.Add(new Path
            {
                Data = geo,
                Fill = color,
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
                Padding = new Thickness(8, 0, 6, 0)
            };
            var dock = new DockPanel();
            var dot = new Rectangle { Width = 8, Height = 8, RadiusX = 2, RadiusY = 2, Fill = color, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            dock.Children.Add(dot);

            var badge = DarkTheme.MakeLabel(string.Format("{0}%", (int)(track.Volume * 100)), true, 9.5);
            badge.Margin = new Thickness(4, 0, 2, 0);
            DockPanel.SetDock(badge, Dock.Right);
            dock.Children.Add(badge);

            var lbl = new TextBlock
            {
                Text = title,
                Foreground = track.Included ? DarkTheme.TextPrimary : DarkTheme.TextMuted,
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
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

            if (_project == null || _rulerCanvas.ActualWidth < 40) return;

            double px = TimeToX(_currentTimelineTime);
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

            if (fe != null && fe.Tag is VideoClipItem)
            {
                var clip = (VideoClipItem)fe.Tag;
                _selectedId = clip.Id;
                if (LayerSelected != null) LayerSelected(clip.Id);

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
                _dragMoved = false;
                _tracksCanvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }

            if (fe != null && fe.Tag is LayerRowRef)
            {
                var lr = (LayerRowRef)fe.Tag;
                _selectedId = lr.Id;
                if (LayerSelected != null) LayerSelected(lr.Id);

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
                _selectedId = clip.Id;
                if (LayerSelected != null) LayerSelected(clip.Id);
                Redraw();
                ShowClipContextMenu(clip);
                e.Handled = true;
                return;
            }
            if (fe != null && fe.Tag is LayerRowRef)
            {
                var lr = (LayerRowRef)fe.Tag;
                _selectedId = lr.Id;
                if (LayerSelected != null) LayerSelected(lr.Id);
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
            AddMenuItem(menu, tr.Included ? "Exclude Track from Export" : "Include Track in Export", () =>
            {
                if (BeforeEditMutation != null) BeforeEditMutation();
                tr.Included = !tr.Included;
                Redraw();
                if (LayersModified != null) LayersModified();
            });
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

                if (_dragKind == "clip_left")
                {
                    double deltaSrc = deltaTimeline * clip.Speed;
                    clip.SourceStart = Math.Max(0.0, Math.Min(_origEndSec - 0.15, _origStartSec + deltaSrc));
                    _project.RecalculateClipLayout();
                    Redraw();
                    if (LayersModified != null) LayersModified();
                }
                else if (_dragKind == "clip_right")
                {
                    double deltaSrc = deltaTimeline * clip.Speed;
                    clip.SourceEnd = Math.Min(dur, Math.Max(_origStartSec + 0.15, _origEndSec + deltaSrc));
                    _project.RecalculateClipLayout();
                    Redraw();
                    if (LayersModified != null) LayersModified();
                }
                else if (_dragKind == "clip_move" && _project.Clips.Count > 1)
                {
                    // Swap clip position cleanly as mouse drags across neighbor clips
                    int curIdx = _project.Clips.IndexOf(clip);
                    for (int idx = 0; idx < _project.Clips.Count; idx++)
                    {
                        if (idx == curIdx) continue;
                        var other = _project.Clips[idx];
                        double mid = (other.TimelineStart + other.TimelineEnd) / 2.0;
                        if ((idx < curIdx && t < mid) || (idx > curIdx && t > mid))
                        {
                            _project.MoveClipToIndex(clip.Id, idx);
                            Redraw();
                            if (LayersModified != null) LayersModified();
                            break;
                        }
                    }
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
                bool wasEdit = (_dragKind != "scrub" && _dragMoved);
                _dragKind = null;
                _dragTarget = null;
                if (_rulerCanvas.IsMouseCaptured) _rulerCanvas.ReleaseMouseCapture();
                if (_tracksCanvas.IsMouseCaptured) _tracksCanvas.ReleaseMouseCapture();
                if (wasEdit && LayersModified != null) LayersModified();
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
