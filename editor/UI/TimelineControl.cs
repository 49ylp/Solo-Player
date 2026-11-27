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
        private const double LeftColWidth = 270.0;
        private const double RulerHeight = 24.0;
        private const double RowHeight = 26.0;

        private EditorProject _project;
        private double _currentTime;
        private string _selectedId;

        private readonly Canvas _rulerCanvas;
        private readonly StackPanel _layerStack;
        private readonly Canvas _tracksCanvas;
        private readonly ScrollViewer _scrollViewer;
        private readonly Canvas _playheadOverlay;

        private string _dragKind; // "scrub", "trim_start", "trim_end", "bar_move", "bar_left", "bar_right"
        private object _dragLayer;
        private double _dragStartTime;
        private double _origStartSec, _origEndSec;

        public event Action<double> SeekRequested;
        public event Action TrimChanged;
        public event Action<string> LayerSelected;
        public event Action LayersModified;

        private class LayerRowRef
        {
            public string Id;
            public string Kind; // "text", "image", "blur", "mute"
            public string Label;
            public Brush Color;
            public double StartSec;
            public double EndSec;
            public object Model;
        }

        private readonly List<LayerRowRef> _layerRows = new List<LayerRowRef>();

        public TimelineControl()
        {
            Background = DarkTheme.BgPanel;

            RowDefinitions.Add(new RowDefinition { Height = new GridLength(RulerHeight) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header Row: Left "Layer Name / Switches" + Right Time Ruler
            var headerGrid = new Grid { Background = DarkTheme.BgHeader };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColWidth) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftHdr = new Border
            {
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 1, 1),
                Padding = new Thickness(10, 0, 8, 0),
                Child = new DockPanel
                {
                    Children =
                    {
                        DarkTheme.MakeLabel("Layer Name", true, 10.5, true)
                    }
                }
            };
            Grid.SetColumn(leftHdr, 0);
            headerGrid.Children.Add(leftHdr);

            _rulerCanvas = new Canvas { Background = DarkTheme.BgHeader, ClipToBounds = true, Cursor = Cursors.Hand };
            _rulerCanvas.MouseLeftButtonDown += OnRulerMouseDown;
            _rulerCanvas.MouseMove += OnTimelineMouseMove;
            _rulerCanvas.MouseLeftButtonUp += OnTimelineMouseUp;
            _rulerCanvas.SizeChanged += (s, e) => Redraw();
            var rulerBorder = new Border
            {
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = _rulerCanvas
            };
            Grid.SetColumn(rulerBorder, 1);
            headerGrid.Children.Add(rulerBorder);

            Grid.SetRow(headerGrid, 0);
            Children.Add(headerGrid);

            // Body ScrollViewer containing synced Left Layer Stack & Right Tracks Canvas
            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColWidth) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _layerStack = new StackPanel { Background = DarkTheme.BgPanel };
            var leftStackBorder = new Border
            {
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = _layerStack
            };
            Grid.SetColumn(leftStackBorder, 0);
            bodyGrid.Children.Add(leftStackBorder);

            _tracksCanvas = new Canvas { Background = DarkTheme.BrushFrom("#10131E"), ClipToBounds = true, Cursor = Cursors.Hand };
            _tracksCanvas.MouseLeftButtonDown += OnTracksMouseDown;
            _tracksCanvas.MouseMove += OnTimelineMouseMove;
            _tracksCanvas.MouseLeftButtonUp += OnTimelineMouseUp;
            Grid.SetColumn(_tracksCanvas, 1);
            bodyGrid.Children.Add(_tracksCanvas);

            _scrollViewer.Content = bodyGrid;
            Grid.SetRow(_scrollViewer, 1);
            Children.Add(_scrollViewer);

            // Playhead vertical line across body (right column)
            _playheadOverlay = new Canvas { IsHitTestVisible = false, Margin = new Thickness(LeftColWidth, 0, 0, 0), ClipToBounds = true };
            Grid.SetRow(_playheadOverlay, 1);
            Children.Add(_playheadOverlay);
        }

        public void SetProject(EditorProject project)
        {
            _project = project;
            Redraw();
        }

        public void SetSelectedLayer(string id)
        {
            _selectedId = id;
            Redraw();
        }

        public void UpdateTime(double currentTime)
        {
            _currentTime = currentTime;
            DrawPlayheadOnly();
        }

        private double TimeToX(double sec)
        {
            double w = _rulerCanvas.ActualWidth;
            if (_project == null || _project.Source.DurationSec <= 0 || w <= 20) return 10;
            double usable = w - 20;
            double ratio = Math.Max(0, Math.Min(1, sec / _project.Source.DurationSec));
            return 10 + ratio * usable;
        }

        private double XToTime(double x)
        {
            double w = _rulerCanvas.ActualWidth;
            if (_project == null || _project.Source.DurationSec <= 0 || w <= 20) return 0;
            double usable = w - 20;
            double ratio = Math.Max(0, Math.Min(1, (x - 10) / usable));
            return ratio * _project.Source.DurationSec;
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
            if (w < 40 || _project == null || _project.Source.DurationSec <= 0) return;

            double dur = _project.Source.DurationSec;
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

            // 2. Collect dynamic overlay layers
            CollectLayerRows();
            int totalRows = 2 + Math.Max(1, _layerRows.Count);
            _tracksCanvas.Height = totalRows * RowHeight;

            // Row 0: Master Video & Cuts
            AddLeftRow(0, DarkTheme.Accent, "Master Video & Cuts",
                string.Format("{0} - {1}", TimeFormat.FormatShort(_project.TrimStartSec), TimeFormat.FormatShort(_project.TrimEndSec)),
                null);
            DrawRowBackground(0, w);

            double tStartX = TimeToX(_project.TrimStartSec);
            double tEndX = TimeToX(_project.TrimEndSec);
            AddBand(_tracksCanvas, 10, 4, usableW, RowHeight - 8, DarkTheme.BrushFrom("#2A1620"), DarkTheme.BrushFrom("#4C1D2E"), 3);
            if (tEndX > tStartX)
            {
                AddBand(_tracksCanvas, tStartX, 4, tEndX - tStartX, RowHeight - 8, DarkTheme.BrushFrom("#33255C"), DarkTheme.Accent, 3);
            }
            foreach (var cut in _project.Cuts)
            {
                double cx1 = TimeToX(cut.StartSec);
                double cx2 = TimeToX(cut.EndSec);
                if (cx2 > cx1)
                {
                    AddBand(_tracksCanvas, cx1, 4, cx2 - cx1, RowHeight - 8, DarkTheme.BrushFrom("#881337"), DarkTheme.Danger, 2);
                    if (cx2 - cx1 > 26)
                    {
                        var ct = new TextBlock { Text = "CUT", Foreground = Brushes.White, FontSize = 9, FontWeight = FontWeights.Bold, IsHitTestVisible = false };
                        Canvas.SetLeft(ct, cx1 + 4);
                        Canvas.SetTop(ct, 6);
                        _tracksCanvas.Children.Add(ct);
                    }
                }
            }
            AddTrimHandle(tStartX, 2, RowHeight - 4);
            AddTrimHandle(tEndX, 2, RowHeight - 4);

            // Row 1: Speed Zones
            AddLeftRow(1, DarkTheme.Warning, "Speed Zones", string.Format("{0:0.##}x", _project.GlobalSpeed), null);
            DrawRowBackground(1, w);
            double row1Y = RowHeight;
            AddBand(_tracksCanvas, 10, row1Y + 5, usableW, RowHeight - 10, DarkTheme.BrushFrom("#161A29"), DarkTheme.BorderBrush, 3);
            foreach (var sz in _project.SpeedZones)
            {
                double sx1 = TimeToX(sz.StartSec);
                double sx2 = TimeToX(sz.EndSec);
                if (sx2 > sx1)
                {
                    AddBand(_tracksCanvas, sx1, row1Y + 4, sx2 - sx1, RowHeight - 8, DarkTheme.BrushFrom("#78350F"), DarkTheme.Warning, 3);
                    if (sx2 - sx1 > 22)
                    {
                        var st = new TextBlock { Text = string.Format("{0:0.##}x", sz.Speed), Foreground = Brushes.White, FontSize = 9, IsHitTestVisible = false };
                        Canvas.SetLeft(st, sx1 + 4);
                        Canvas.SetTop(st, row1Y + 6);
                        _tracksCanvas.Children.Add(st);
                    }
                }
            }

            // Row 2+: Individual Overlay & Mute Layers
            if (_layerRows.Count == 0)
            {
                AddLeftRow(2, DarkTheme.TextMuted, "No Text / Image / Blur layers yet", "", null);
                DrawRowBackground(2, w);
            }
            else
            {
                for (int i = 0; i < _layerRows.Count; i++)
                {
                    int rowIdx = i + 2;
                    var layer = _layerRows[i];
                    bool isSel = (_selectedId == layer.Id);
                    AddLeftRow(rowIdx, layer.Color, layer.Label,
                        string.Format("{0}-{1}", TimeFormat.FormatShort(layer.StartSec), TimeFormat.FormatShort(layer.EndSec)),
                        layer, isSel);
                    DrawRowBackground(rowIdx, w);

                    double y = rowIdx * RowHeight;
                    double x1 = TimeToX(layer.StartSec);
                    double x2 = TimeToX(layer.EndSec);
                    double bw = Math.Max(8, x2 - x1);

                    var bar = new Border
                    {
                        Width = bw,
                        Height = RowHeight - 8,
                        CornerRadius = new CornerRadius(3),
                        Background = layer.Color,
                        Opacity = isSel ? 0.95 : 0.72,
                        BorderBrush = isSel ? Brushes.White : Brushes.Transparent,
                        BorderThickness = new Thickness(isSel ? 1.5 : 0),
                        Tag = layer,
                        Cursor = Cursors.SizeAll
                    };
                    Canvas.SetLeft(bar, x1);
                    Canvas.SetTop(bar, y + 4);
                    _tracksCanvas.Children.Add(bar);
                }
            }

            DrawPlayheadOnly();
        }

        private void DrawPlayheadOnly()
        {
            _playheadOverlay.Children.Clear();
            // Also refresh triangle on ruler
            var toRemove = new List<UIElement>();
            foreach (UIElement el in _rulerCanvas.Children)
            {
                if (el is Polygon && ((Polygon)el).Tag as string == "PH_HEAD") toRemove.Add(el);
            }
            foreach (var r in toRemove) _rulerCanvas.Children.Remove(r);

            if (_project == null || _rulerCanvas.ActualWidth < 40) return;

            double px = TimeToX(_currentTime);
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

        private void AddLeftRow(int rowIdx, Brush dotBrush, string title, string timeHint, LayerRowRef layerRef, bool selected = false)
        {
            var rowBg = selected
                ? DarkTheme.BrushFrom("#28244A")
                : (rowIdx % 2 == 0 ? DarkTheme.BgPanel : DarkTheme.BgTrackAlt);

            var border = new Border
            {
                Height = RowHeight,
                Background = rowBg,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 0, 6, 0),
                Cursor = layerRef != null ? Cursors.Hand : Cursors.Arrow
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
                delBtn.Click += (s, e) =>
                {
                    e.Handled = true;
                    RemoveLayer(layerRef);
                };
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
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            dock.Children.Add(nameLbl);

            border.Child = dock;
            if (layerRef != null)
            {
                border.MouseLeftButtonDown += (s, e) =>
                {
                    _selectedId = layerRef.Id;
                    if (LayerSelected != null) LayerSelected(layerRef.Id);
                    Redraw();
                };
            }
            _layerStack.Children.Add(border);
        }

        private void RemoveLayer(LayerRowRef layer)
        {
            if (_project == null || layer == null) return;
            if (layer.Model is TextOverlay) _project.Texts.Remove((TextOverlay)layer.Model);
            else if (layer.Model is ImageOverlay) _project.Images.Remove((ImageOverlay)layer.Model);
            else if (layer.Model is BlurBox) _project.Blurs.Remove((BlurBox)layer.Model);
            else if (layer.Model is AudioMuteRange) _project.AudioMutes.Remove((AudioMuteRange)layer.Model);
            Redraw();
            if (LayersModified != null) LayersModified();
        }

        private void DrawRowBackground(int rowIdx, double width)
        {
            var r = new Rectangle
            {
                Width = width,
                Height = RowHeight,
                Fill = rowIdx % 2 == 0 ? DarkTheme.BrushFrom("#10131E") : DarkTheme.BrushFrom("#131725"),
                Stroke = DarkTheme.BorderBrush,
                StrokeThickness = 0.4,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, 0);
            Canvas.SetTop(r, rowIdx * RowHeight);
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

        private void AddTrimHandle(double x, double y, double h)
        {
            var r = new Rectangle
            {
                Width = 6,
                Height = h,
                Fill = DarkTheme.Success,
                RadiusX = 2,
                RadiusY = 2,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, x - 3);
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

            // Check Trim handles on row 0
            double tStartX = TimeToX(_project.TrimStartSec);
            double tEndX = TimeToX(_project.TrimEndSec);
            if (p.Y <= RowHeight + 2 && Math.Abs(p.X - tStartX) <= 8)
            {
                _dragKind = "trim_start";
                _tracksCanvas.CaptureMouse();
                e.Handled = true;
                return;
            }
            if (p.Y <= RowHeight + 2 && Math.Abs(p.X - tEndX) <= 8)
            {
                _dragKind = "trim_end";
                _tracksCanvas.CaptureMouse();
                e.Handled = true;
                return;
            }

            // Check hit on an overlay layer bar
            var fe = e.OriginalSource as FrameworkElement;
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

                _dragLayer = lr;
                _dragStartTime = XToTime(p.X);
                _origStartSec = lr.StartSec;
                _origEndSec = lr.EndSec;
                _tracksCanvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }

            // Otherwise scrub
            _dragKind = "scrub";
            double t = XToTime(p.X);
            if (SeekRequested != null) SeekRequested(t);
            _tracksCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnTimelineMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragKind == null || _project == null) return;
            double x = _rulerCanvas.IsMouseCaptured
                ? e.GetPosition(_rulerCanvas).X
                : e.GetPosition(_tracksCanvas).X;
            double t = XToTime(x);

            if (_dragKind == "scrub")
            {
                if (SeekRequested != null) SeekRequested(t);
            }
            else if (_dragKind == "trim_start")
            {
                _project.TrimStartSec = Math.Max(0, Math.Min(_project.TrimEndSec - 0.1, t));
                Redraw();
                if (TrimChanged != null) TrimChanged();
            }
            else if (_dragKind == "trim_end")
            {
                _project.TrimEndSec = Math.Min(_project.Source.DurationSec, Math.Max(_project.TrimStartSec + 0.1, t));
                Redraw();
                if (TrimChanged != null) TrimChanged();
            }
            else if (_dragLayer is LayerRowRef)
            {
                var lr = (LayerRowRef)_dragLayer;
                double dur = _project.Source.DurationSec;
                double delta = t - _dragStartTime;
                double newS = _origStartSec;
                double newE = _origEndSec;

                if (_dragKind == "bar_move")
                {
                    double len = _origEndSec - _origStartSec;
                    newS = Math.Max(0, Math.Min(dur - len, _origStartSec + delta));
                    newE = newS + len;
                }
                else if (_dragKind == "bar_left")
                {
                    newS = Math.Max(0, Math.Min(_origEndSec - 0.15, _origStartSec + delta));
                }
                else if (_dragKind == "bar_right")
                {
                    newE = Math.Min(dur, Math.Max(_origStartSec + 0.15, _origEndSec + delta));
                }

                ApplyLayerTiming(lr.Model, newS, newE);
                Redraw();
            }
        }

        private void OnTimelineMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind != null)
            {
                bool wasBar = (_dragKind == "bar_move" || _dragKind == "bar_left" || _dragKind == "bar_right");
                _dragKind = null;
                _dragLayer = null;
                if (_rulerCanvas.IsMouseCaptured) _rulerCanvas.ReleaseMouseCapture();
                if (_tracksCanvas.IsMouseCaptured) _tracksCanvas.ReleaseMouseCapture();
                if (wasBar && LayersModified != null) LayersModified();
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
