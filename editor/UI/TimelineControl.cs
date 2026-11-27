using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SoloEditor.Models;

namespace SoloEditor.UI
{
    public class TimelineControl : Canvas
    {
        private EditorProject _project;
        private double _currentTime;
        private string _dragKind; // "scrub", "trim_start", "trim_end"

        public event Action<double> SeekRequested;
        public event Action TrimChanged;

        public TimelineControl()
        {
            Background = DarkTheme.BgPanel;
            Height = 108;
            ClipToBounds = true;
            Cursor = Cursors.Hand;

            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            SizeChanged += (s, e) => Redraw();
        }

        public void SetProject(EditorProject project)
        {
            _project = project;
            Redraw();
        }

        public void UpdateTime(double currentTime)
        {
            _currentTime = currentTime;
            Redraw();
        }

        private double TimeToX(double sec)
        {
            if (_project == null || _project.Source.DurationSec <= 0 || ActualWidth <= 20) return 10;
            double usable = ActualWidth - 20;
            double ratio = Math.Max(0, Math.Min(1, sec / _project.Source.DurationSec));
            return 10 + ratio * usable;
        }

        private double XToTime(double x)
        {
            if (_project == null || _project.Source.DurationSec <= 0 || ActualWidth <= 20) return 0;
            double usable = ActualWidth - 20;
            double ratio = Math.Max(0, Math.Min(1, (x - 10) / usable));
            return ratio * _project.Source.DurationSec;
        }

        public void Redraw()
        {
            Children.Clear();
            double w = ActualWidth;
            double h = ActualHeight;
            if (w < 40 || h < 40 || _project == null || _project.Source.DurationSec <= 0) return;

            double dur = _project.Source.DurationSec;
            double usableW = w - 20;

            // 1. Time Ruler (top 20px)
            var rulerBg = new Rectangle { Width = w, Height = 20, Fill = DarkTheme.BrushFrom("#0B0D14") };
            Children.Add(rulerBg);

            int tickCount = Math.Max(4, (int)(usableW / 90));
            double step = dur / tickCount;
            for (int i = 0; i <= tickCount; i++)
            {
                double t = i * step;
                double tx = TimeToX(t);
                var line = new Line { X1 = tx, Y1 = 14, X2 = tx, Y2 = 20, Stroke = DarkTheme.TextMuted, StrokeThickness = 1 };
                Children.Add(line);
                var lbl = new TextBlock
                {
                    Text = TimeFormat.FormatShort(t),
                    Foreground = DarkTheme.TextMuted,
                    FontSize = 10
                };
                SetLeft(lbl, Math.Min(w - 36, tx + 2));
                SetTop(lbl, 2);
                Children.Add(lbl);
            }

            // 2. Main Video Track (y = 24..54)
            double tStartX = TimeToX(_project.TrimStartSec);
            double tEndX = TimeToX(_project.TrimEndSec);

            // Base full track (trimmed-out style)
            AddBand(10, 24, usableW, 28, DarkTheme.BrushFrom("#2A1620"), DarkTheme.BrushFrom("#4C1D2E"), 4);

            // Active Trim window (kept area)
            if (tEndX > tStartX)
            {
                AddBand(tStartX, 24, tEndX - tStartX, 28, DarkTheme.BrushFrom("#2D2250"), DarkTheme.Accent, 4);
            }

            // Middle Cut segments (red)
            foreach (var cut in _project.Cuts)
            {
                double cx1 = TimeToX(cut.StartSec);
                double cx2 = TimeToX(cut.EndSec);
                if (cx2 > cx1)
                {
                    AddBand(cx1, 24, cx2 - cx1, 28, DarkTheme.BrushFrom("#7F1D1D"), DarkTheme.Danger, 2);
                    var txt = new TextBlock { Text = "CUT", Foreground = Brushes.White, FontSize = 9, FontWeight = FontWeights.Bold };
                    SetLeft(txt, cx1 + 4);
                    SetTop(txt, 31);
                    if (cx2 - cx1 > 28) Children.Add(txt);
                }
            }

            // Trim Start / End Handles
            AddHandle(tStartX, 22, 32, DarkTheme.Success);
            AddHandle(tEndX, 22, 32, DarkTheme.Success);

            // 3. Speed Zones Track (y = 56..74)
            AddBand(10, 56, usableW, 18, DarkTheme.BrushFrom("#111420"), DarkTheme.BorderBrush, 3);
            foreach (var sz in _project.SpeedZones)
            {
                double sx1 = TimeToX(sz.StartSec);
                double sx2 = TimeToX(sz.EndSec);
                if (sx2 > sx1)
                {
                    AddBand(sx1, 56, sx2 - sx1, 18, DarkTheme.BrushFrom("#78350F"), DarkTheme.Warning, 3);
                    var lbl = new TextBlock { Text = string.Format("{0:0.##}x", sz.Speed), Foreground = Brushes.White, FontSize = 9 };
                    SetLeft(lbl, sx1 + 3);
                    SetTop(lbl, 58);
                    if (sx2 - sx1 > 24) Children.Add(lbl);
                }
            }

            // 4. Overlays / Audio Mutes Track (y = 78..98)
            AddBand(10, 78, usableW, 20, DarkTheme.BrushFrom("#111420"), DarkTheme.BorderBrush, 3);
            foreach (var t in _project.Texts)
            {
                double x1 = TimeToX(t.StartSec);
                double x2 = TimeToX(t.EndSec);
                if (x2 > x1) AddBand(x1, 79, Math.Max(4, x2 - x1), 8, DarkTheme.AccentLight, null, 2);
            }
            foreach (var im in _project.Images)
            {
                double x1 = TimeToX(im.StartSec);
                double x2 = TimeToX(im.EndSec);
                if (x2 > x1) AddBand(x1, 88, Math.Max(4, x2 - x1), 8, DarkTheme.BrushFrom("#38BDF8"), null, 2);
            }
            foreach (var bl in _project.Blurs)
            {
                double x1 = TimeToX(bl.StartSec);
                double x2 = TimeToX(bl.EndSec);
                if (x2 > x1) AddBand(x1, 84, Math.Max(4, x2 - x1), 6, DarkTheme.Warning, null, 2);
            }
            foreach (var mu in _project.AudioMutes)
            {
                double x1 = TimeToX(mu.StartSec);
                double x2 = TimeToX(mu.EndSec);
                if (x2 > x1) AddBand(x1, 90, Math.Max(4, x2 - x1), 6, DarkTheme.Danger, null, 2);
            }

            // 5. Playhead
            double px = TimeToX(_currentTime);
            var phLine = new Line
            {
                X1 = px, Y1 = 12, X2 = px, Y2 = h - 4,
                Stroke = Brushes.White,
                StrokeThickness = 2,
                IsHitTestVisible = false
            };
            Children.Add(phLine);

            var phHead = new Polygon
            {
                Points = new PointCollection(new[] { new Point(px - 6, 4), new Point(px + 6, 4), new Point(px, 14) }),
                Fill = DarkTheme.AccentLight,
                IsHitTestVisible = false
            };
            Children.Add(phHead);
        }

        private void AddBand(double x, double y, double w, double h, Brush fill, Brush stroke, double radius)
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
            SetLeft(r, x);
            SetTop(r, y);
            Children.Add(r);
        }

        private void AddHandle(double x, double y, double h, Brush fill)
        {
            var r = new Rectangle
            {
                Width = 6,
                Height = h,
                Fill = fill,
                RadiusX = 2,
                RadiusY = 2,
                IsHitTestVisible = false
            };
            SetLeft(r, x - 3);
            SetTop(r, y);
            Children.Add(r);
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_project == null) return;
            Point p = e.GetPosition(this);
            double tStartX = TimeToX(_project.TrimStartSec);
            double tEndX = TimeToX(_project.TrimEndSec);

            if (p.Y >= 20 && p.Y <= 56 && Math.Abs(p.X - tStartX) <= 8)
                _dragKind = "trim_start";
            else if (p.Y >= 20 && p.Y <= 56 && Math.Abs(p.X - tEndX) <= 8)
                _dragKind = "trim_end";
            else
            {
                _dragKind = "scrub";
                double t = XToTime(p.X);
                if (SeekRequested != null) SeekRequested(t);
            }

            CaptureMouse();
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragKind == null || !IsMouseCaptured || _project == null) return;
            double t = XToTime(e.GetPosition(this).X);

            if (_dragKind == "trim_start")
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
            else if (_dragKind == "scrub")
            {
                if (SeekRequested != null) SeekRequested(t);
            }
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind != null)
            {
                _dragKind = null;
                ReleaseMouseCapture();
            }
        }
    }
}
