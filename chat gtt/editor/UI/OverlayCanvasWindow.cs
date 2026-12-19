using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SoloEditor.Models;
using SoloEditor.Services;

namespace SoloEditor.UI
{
    public class OverlayCanvasWindow : Window
    {
        private readonly Canvas _canvas;
        private readonly Dictionary<string, BitmapImage> _imageCache = new Dictionary<string, BitmapImage>();

        private EditorProject _project;
        private double _currentTime;
        private Rect _videoRect;
        private double _visibleFrom, _visibleUntil;

        public string SelectedItemId { get; set; }
        public event Action<string> ItemSelected;
        public event Action OverlayModified;
        public event Action BeforeOverlayDrag;
        public event Action BackgroundClicked;
        public event Action<string[], Point?> FilesDropped;
        public event Action<string, string> OverlayContextAction; // (itemId, action: "Scale"|"Position"|"Opacity"|"Duplicate"|"Delete")

        // Drag state
        private object _dragTarget;
        private string _dragMode; // "move", "resize_br", "crop_move", "crop_br", "crop_tl"
        private Point _dragStartMouse;
        private double _origX, _origY, _origW, _origH;

        public OverlayCanvasWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            AllowDrop = true;

            _canvas = new Canvas { ClipToBounds = true, AllowDrop = true };
            Content = _canvas;

            _canvas.MouseLeftButtonDown += OnCanvasMouseDown;
            _canvas.MouseRightButtonUp += OnCanvasRightClick;
            _canvas.MouseMove += OnCanvasMouseMove;
            _canvas.MouseLeftButtonUp += OnCanvasMouseUp;

            DragOver += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                }
            };
            Drop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0 && FilesDropped != null)
                    {
                        Point p = e.GetPosition(_canvas);
                        Point? norm = null;
                        if (_videoRect.Width > 10 && _videoRect.Height > 10)
                        {
                            double nx = Clamp((p.X - _videoRect.X) / _videoRect.Width, 0.0, 0.9);
                            double ny = Clamp((p.Y - _videoRect.Y) / _videoRect.Height, 0.0, 0.9);
                            norm = new Point(nx, ny);
                        }
                        FilesDropped(files, norm);
                    }
                    e.Handled = true;
                }
            };
        }

        public void SyncPosition(Point screenTopLeft, double width, double height)
        {
            if (width < 10 || height < 10) return;
            bool resized = Math.Abs(Width - width) > 0.25 || Math.Abs(Height - height) > 0.25;
            Left = screenTopLeft.X;
            Top = screenTopLeft.Y;
            if (!resized) return;
            Width = width;
            Height = height;
            RefreshOverlays(_project, _currentTime);
        }

        private Rect ComputeVideoDisplayRect()
        {
            if (_project == null || _project.Source == null || Width <= 0 || Height <= 0)
                return new Rect(0, 0, Math.Max(1, Width), Math.Max(1, Height));

            double vw = _project.Source.Width > 0 ? _project.Source.Width : 1920;
            double vh = _project.Source.Height > 0 ? _project.Source.Height : 1080;
            double videoAspect = vw / vh;
            double boxAspect = Width / Height;

            double drawW, drawH;
            if (boxAspect > videoAspect)
            {
                drawH = Height;
                drawW = drawH * videoAspect;
            }
            else
            {
                drawW = Width;
                drawH = drawW / videoAspect;
            }

            double x = (Width - drawW) / 2.0;
            double y = (Height - drawH) / 2.0;
            return new Rect(x, y, drawW, drawH);
        }

        public void RefreshOverlays(EditorProject project, double currentTimeSec, bool timingOnly = false)
        {
            _currentTime = currentTimeSec;
            if (timingOnly && project == _project && currentTimeSec >= _visibleFrom && currentTimeSec < _visibleUntil &&
                !HasActiveAnimation(project, currentTimeSec)) return;
            _project = project;
            _visibleFrom = double.NegativeInfinity;
            _visibleUntil = double.PositiveInfinity;
            _canvas.Children.Clear();
            if (_project == null) return;

            foreach (var item in _project.Texts) SetVisibilityBounds(item.StartSec, item.EndSec);
            foreach (var item in _project.Images) SetVisibilityBounds(item.StartSec, item.EndSec);
            foreach (var item in _project.Blurs) SetVisibilityBounds(item.StartSec, item.EndSec);

            _videoRect = ComputeVideoDisplayRect();
            double vw = _videoRect.Width;
            double vh = _videoRect.Height;
            double vx = _videoRect.X;
            double vy = _videoRect.Y;

            var order = _project.OrderedVisualLayers();
            if (_project.HasCustomVisualOrder())
                foreach (var clip in _project.Clips) SetVisibilityBounds(clip.TimelineStart, clip.TimelineEnd);
            var playingVideo = _project.FindClipAtTimelineTime(currentTimeSec);
            int videoIndex = playingVideo == null ? -1 : order.IndexOf("v:" + playingVideo.VideoTrack);
            Func<string, int> overlayRank = id => order.Count - order.IndexOf(id);

            // 1. Blur Boxes
            foreach (var blur in _project.Blurs)
            {
                if (currentTimeSec < blur.StartSec || currentTimeSec >= blur.EndSec) continue;
                bool sel = (SelectedItemId == blur.Id);

                double x = vx + blur.XNorm * vw;
                double y = vy + blur.YNorm * vh;
                double w = Math.Max(16, blur.WidthNorm * vw);
                double h = Math.Max(16, blur.HeightNorm * vh);

                var border = new Border
                {
                    Width = w,
                    Height = h,
                    Background = new SolidColorBrush(Color.FromArgb(145, 43, 43, 43)),
                    BorderBrush = sel ? DarkTheme.AccentLight : Brushes.White,
                    BorderThickness = new Thickness(sel ? 2 : 1),
                    Tag = blur,
                    Cursor = Cursors.SizeAll,
                    Child = new TextBlock
                    {
                        Text = "BLUR",
                        Foreground = Brushes.White,
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Canvas.SetLeft(border, x);
                Canvas.SetTop(border, y);
                _canvas.Children.Add(border);

                ApplyLayerTransform(border, blur.Transform == null ? null : blur.Transform.At(currentTimeSec - blur.StartSec), vw, vh);
                if (sel && (blur.Transform == null || !blur.Transform.HasEffect)) AddResizeHandle(x + w, y + h, blur);
            }

            // 2. Images
            foreach (var img in _project.Images)
            {
                if (videoIndex >= 0 && order.IndexOf("i:" + img.Id) > videoIndex) continue;
                if (currentTimeSec < img.StartSec || currentTimeSec >= img.EndSec) continue;
                bool sel = (SelectedItemId == img.Id);

                double x = vx + img.XNorm * vw;
                double y = vy + img.YNorm * vh;
                double w = Math.Max(16, img.WidthNorm * vw);
                double h = Math.Max(16, img.HeightNorm * vh);

                BitmapImage bmp = LoadBitmapCached(img.FilePath);
                var container = new Border
                {
                    Width = w,
                    Height = h,
                    BorderBrush = sel ? DarkTheme.AccentLight : Brushes.Transparent,
                    BorderThickness = new Thickness(sel ? 2 : 0),
                    Tag = img,
                    Cursor = Cursors.SizeAll
                };

                if (bmp != null)
                {
                    container.Child = new Image
                    {
                        Source = bmp,
                        Stretch = Stretch.Fill,
                        Opacity = img.Opacity
                    };
                }
                else
                {
                    container.Background = new SolidColorBrush(Color.FromArgb(120, 139, 92, 246));
                }

                Canvas.SetLeft(container, x);
                Canvas.SetTop(container, y);
                _canvas.Children.Add(container);

                Panel.SetZIndex(container, overlayRank("i:" + img.Id));
                ApplyLayerTransform(container, img.Transform == null ? null : img.Transform.At(currentTimeSec - img.StartSec), vw, vh);
                if (sel && (img.Transform == null || !img.Transform.HasEffect)) AddResizeHandle(x + w, y + h, img);
            }

            // 3. Texts
            foreach (var txt in _project.Texts)
            {
                if (videoIndex >= 0 && order.IndexOf("t:" + txt.Id) > videoIndex) continue;
                if (currentTimeSec < txt.StartSec || currentTimeSec >= txt.EndSec) continue;
                bool sel = (SelectedItemId == txt.Id);

                double x = vx + txt.XNorm * vw;
                double y = vy + txt.YNorm * vh;
                double w = Math.Max(40, txt.WidthNorm * vw);
                double h = Math.Max(24, txt.HeightNorm * vh);

                double fontScale = vh / 1080.0;
                if (fontScale < 0.25) fontScale = 0.25;

                var tb = new TextBlock
                {
                    Text = txt.Text ?? "",
                    FontFamily = new FontFamily(string.IsNullOrWhiteSpace(txt.FontFamily) ? "Segoe UI" : txt.FontFamily),
                    FontSize = Math.Max(10, txt.FontSize * fontScale),
                    FontWeight = txt.Bold ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = txt.Italic ? FontStyles.Italic : FontStyles.Normal,
                    Foreground = new SolidColorBrush(TextRenderer.ParseHexColor(txt.ColorHex, 1.0)),
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    FlowDirection = TextRenderer.ContainsArabic(txt.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                if (txt.OutlineSize > 0.2)
                {
                    tb.Effect = new DropShadowEffect
                    {
                        Color = TextRenderer.ParseHexColor(txt.OutlineColorHex, 1.0),
                        ShadowDepth = 0,
                        BlurRadius = Math.Max(2, txt.OutlineSize * 1.5),
                        Opacity = 1.0
                    };
                }

                var border = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(6 * fontScale),
                    Background = txt.BgOpacity > 0.01
                        ? new SolidColorBrush(TextRenderer.ParseHexColor(txt.BgColorHex, txt.BgOpacity))
                        : new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                    BorderBrush = sel ? DarkTheme.AccentLight : Brushes.Transparent,
                    BorderThickness = new Thickness(sel ? 1.5 : 0),
                    Tag = txt,
                    Cursor = Cursors.SizeAll,
                    Child = tb
                };

                Canvas.SetLeft(border, x);
                Canvas.SetTop(border, y);
                _canvas.Children.Add(border);

                Panel.SetZIndex(border, overlayRank("t:" + txt.Id));
                ApplyLayerTransform(border, txt.Transform == null ? null : txt.Transform.At(currentTimeSec - txt.StartSec), vw, vh);
                if (sel && (txt.Transform == null || !txt.Transform.HasEffect)) AddResizeHandle(x + w, y + h, txt);
            }

            // 4. Crop Overlay (dim outside crop + handles)
            if (_project.Crop.Enabled)
            {
                double cx = vx + _project.Crop.XNorm * vw;
                double cy = vy + _project.Crop.YNorm * vh;
                double cw = Math.Max(24, _project.Crop.WidthNorm * vw);
                double ch = Math.Max(24, _project.Crop.HeightNorm * vh);

                var dimBrush = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0));
                // Top, Bottom, Left, Right dim bands
                AddDimRect(vx, vy, vw, Math.Max(0, cy - vy), dimBrush);
                AddDimRect(vx, cy + ch, vw, Math.Max(0, (vy + vh) - (cy + ch)), dimBrush);
                AddDimRect(vx, cy, Math.Max(0, cx - vx), ch, dimBrush);
                AddDimRect(cx + cw, cy, Math.Max(0, (vx + vw) - (cx + cw)), ch, dimBrush);

                var cropBorder = new Border
                {
                    Width = cw,
                    Height = ch,
                    BorderBrush = DarkTheme.Warning,
                    BorderThickness = new Thickness(2),
                    Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                    Tag = "CROP_MOVE",
                    Cursor = Cursors.SizeAll
                };
                Canvas.SetLeft(cropBorder, cx);
                Canvas.SetTop(cropBorder, cy);
                _canvas.Children.Add(cropBorder);

                // Top-left & Bottom-right crop handles
                AddCropHandle(cx, cy, "CROP_TL");
                AddCropHandle(cx + cw, cy + ch, "CROP_BR");
            }
        }

        private void AddDimRect(double x, double y, double w, double h, Brush fill)
        {
            if (w <= 0 || h <= 0) return;
            var r = new Rectangle { Width = w, Height = h, Fill = fill, IsHitTestVisible = false };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            _canvas.Children.Add(r);
        }

        private void AddResizeHandle(double rightX, double bottomY, object target)
        {
            var handle = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Background = DarkTheme.AccentLight,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1.5),
                Tag = new ResizeTag { Target = target },
                Cursor = Cursors.SizeNWSE
            };
            Canvas.SetLeft(handle, rightX - 7);
            Canvas.SetTop(handle, bottomY - 7);
            _canvas.Children.Add(handle);
        }

        private void AddCropHandle(double hx, double hy, string tag)
        {
            var handle = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(3),
                Background = DarkTheme.Warning,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(1.5),
                Tag = tag,
                Cursor = Cursors.SizeNWSE
            };
            Canvas.SetLeft(handle, hx - 7);
            Canvas.SetTop(handle, hy - 7);
            _canvas.Children.Add(handle);
        }

        private class ResizeTag { public object Target; }

        private static bool HasActiveAnimation(EditorProject project, double time)
        {
            return project != null && (project.Images.Exists(i => i.Transform != null && i.Transform.IsAnimated && time >= i.StartSec && time < i.EndSec) ||
                project.Texts.Exists(t => t.Transform != null && t.Transform.IsAnimated && time >= t.StartSec && time < t.EndSec) ||
                project.Blurs.Exists(b => b.Transform != null && b.Transform.IsAnimated && time >= b.StartSec && time < b.EndSec));
        }

        private static void ApplyLayerTransform(FrameworkElement element, LayerTransform transform, double width, double height)
        {
            if (transform == null || !transform.HasEffect) return;
            element.RenderTransformOrigin = new Point(transform.AnchorX, transform.AnchorY);
            element.RenderTransform = new TransformGroup
            {
                Children = new TransformCollection
                {
                    new ScaleTransform(transform.UniformScale * transform.ScaleX, transform.UniformScale * transform.ScaleY),
                    new RotateTransform(transform.Rotation),
                    new TranslateTransform(transform.OffsetX * width, transform.OffsetY * height)
                }
            };
            element.Opacity = transform.Opacity;
        }

        private void SetVisibilityBounds(double start, double end)
        {
            if (start <= _currentTime) _visibleFrom = Math.Max(_visibleFrom, start);
            else _visibleUntil = Math.Min(_visibleUntil, start);
            if (end <= _currentTime) _visibleFrom = Math.Max(_visibleFrom, end);
            else _visibleUntil = Math.Min(_visibleUntil, end);
        }

        private BitmapImage LoadBitmapCached(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            BitmapImage bmp;
            if (_imageCache.TryGetValue(path, out bmp)) return bmp;
            try
            {
                bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                _imageCache[path] = bmp;
                return bmp;
            }
            catch { return null; }
        }

        private void OnCanvasRightClick(object sender, MouseButtonEventArgs e)
        {
            var fe = e.OriginalSource as FrameworkElement;
            object tag = null;
            while (fe != null && fe != _canvas)
            {
                if (fe.Tag != null) { tag = fe.Tag; break; }
                fe = VisualTreeHelper.GetParent(fe) as FrameworkElement;
            }
            if (tag == null || tag is string || tag is ResizeTag) return;

            SelectByTarget(tag);
            string id = null;
            if (tag is TextOverlay) id = ((TextOverlay)tag).Id;
            else if (tag is ImageOverlay) id = ((ImageOverlay)tag).Id;
            else if (tag is BlurBox) id = ((BlurBox)tag).Id;
            if (id == null) return;

            var menu = new ContextMenu();
            AddCtxItem(menu, "Scale (S)", () => FireCtx(id, "Scale"));
            AddCtxItem(menu, "Position (P)", () => FireCtx(id, "Position"));
            AddCtxItem(menu, "Opacity / Strength (T)", () => FireCtx(id, "Opacity"));
            menu.Items.Add(new Separator());
            AddCtxItem(menu, "Duplicate Layer (Ctrl+D)", () => FireCtx(id, "Duplicate"));
            AddCtxItem(menu, "Delete Layer (Delete)", () => FireCtx(id, "Delete"));
            menu.IsOpen = true;
            e.Handled = true;
        }

        private static void AddCtxItem(ContextMenu m, string label, Action cb)
        {
            var mi = new MenuItem { Header = label };
            mi.Click += (s, e) => cb();
            m.Items.Add(mi);
        }

        private void FireCtx(string id, string action)
        {
            if (OverlayContextAction != null) OverlayContextAction(id, action);
        }

        private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            var fe = e.OriginalSource as FrameworkElement;
            object tag = null;
            while (fe != null && fe != _canvas)
            {
                if (fe.Tag != null) { tag = fe.Tag; break; }
                fe = VisualTreeHelper.GetParent(fe) as FrameworkElement;
            }

            if (tag == null)
            {
                if (BackgroundClicked != null) BackgroundClicked();
                return;
            }

            _dragStartMouse = e.GetPosition(_canvas);

            if (tag is ResizeTag)
            {
                if (BeforeOverlayDrag != null) BeforeOverlayDrag();
                _dragTarget = ((ResizeTag)tag).Target;
                _dragMode = "resize_br";
                CaptureBounds(_dragTarget);
                _canvas.CaptureMouse();
                e.Handled = true;
                return;
            }

            if (tag is string)
            {
                string sTag = (string)tag;
                if (sTag == "CROP_MOVE" || sTag == "CROP_BR" || sTag == "CROP_TL")
                {
                    if (BeforeOverlayDrag != null) BeforeOverlayDrag();
                    _dragTarget = _project.Crop;
                    _dragMode = sTag.ToLowerInvariant();
                    _origX = _project.Crop.XNorm;
                    _origY = _project.Crop.YNorm;
                    _origW = _project.Crop.WidthNorm;
                    _origH = _project.Crop.HeightNorm;
                    _canvas.CaptureMouse();
                    e.Handled = true;
                    return;
                }
            }

            if (BeforeOverlayDrag != null) BeforeOverlayDrag();
            _dragTarget = tag;
            _dragMode = "move";
            CaptureBounds(tag);
            SelectByTarget(tag);
            _canvas.CaptureMouse();
            e.Handled = true;
        }

        private void SelectByTarget(object target)
        {
            string id = null;
            if (target is TextOverlay) id = ((TextOverlay)target).Id;
            else if (target is ImageOverlay) id = ((ImageOverlay)target).Id;
            else if (target is BlurBox) id = ((BlurBox)target).Id;

            if (id != null)
            {
                SelectedItemId = id;
                RefreshOverlays(_project, _currentTime);
                if (ItemSelected != null) ItemSelected(id);
            }
        }

        private void CaptureBounds(object target)
        {
            if (target is TextOverlay)
            {
                var t = (TextOverlay)target;
                _origX = t.XNorm; _origY = t.YNorm; _origW = t.WidthNorm; _origH = t.HeightNorm;
            }
            else if (target is ImageOverlay)
            {
                var i = (ImageOverlay)target;
                _origX = i.XNorm; _origY = i.YNorm; _origW = i.WidthNorm; _origH = i.HeightNorm;
            }
            else if (target is BlurBox)
            {
                var b = (BlurBox)target;
                _origX = b.XNorm; _origY = b.YNorm; _origW = b.WidthNorm; _origH = b.HeightNorm;
            }
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragTarget == null || !_canvas.IsMouseCaptured || _videoRect.Width <= 1 || _videoRect.Height <= 1) return;

            Point cur = e.GetPosition(_canvas);
            double dx = (cur.X - _dragStartMouse.X) / _videoRect.Width;
            double dy = (cur.Y - _dragStartMouse.Y) / _videoRect.Height;

            if (_dragTarget is CropSettings)
            {
                var c = (CropSettings)_dragTarget;
                if (_dragMode == "crop_move")
                {
                    c.XNorm = Clamp(_origX + dx, 0.0, 1.0 - _origW);
                    c.YNorm = Clamp(_origY + dy, 0.0, 1.0 - _origH);
                }
                else if (_dragMode == "crop_br")
                {
                    c.WidthNorm = Clamp(_origW + dx, 0.05, 1.0 - _origX);
                    c.HeightNorm = Clamp(_origH + dy, 0.05, 1.0 - _origY);
                }
                else if (_dragMode == "crop_tl")
                {
                    double newX = Clamp(_origX + dx, 0.0, _origX + _origW - 0.05);
                    double newY = Clamp(_origY + dy, 0.0, _origY + _origH - 0.05);
                    c.WidthNorm = _origW + (_origX - newX);
                    c.HeightNorm = _origH + (_origY - newY);
                    c.XNorm = newX;
                    c.YNorm = newY;
                }
            }
            else if (_dragMode == "move")
            {
                double nx = Clamp(_origX + dx, -0.3, 0.95);
                double ny = Clamp(_origY + dy, -0.3, 0.95);
                SetPosition(_dragTarget, nx, ny);
            }
            else if (_dragMode == "resize_br")
            {
                double nw = Clamp(_origW + dx, 0.04, 1.0);
                double nh = Clamp(_origH + dy, 0.04, 1.0);
                SetSize(_dragTarget, nw, nh);
            }

            RefreshOverlays(_project, _currentTime);
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragTarget != null)
            {
                _dragTarget = null;
                _canvas.ReleaseMouseCapture();
                if (OverlayModified != null) OverlayModified();
            }
        }

        private void SetPosition(object target, double x, double y)
        {
            if (target is TextOverlay) { ((TextOverlay)target).XNorm = x; ((TextOverlay)target).YNorm = y; }
            else if (target is ImageOverlay) { ((ImageOverlay)target).XNorm = x; ((ImageOverlay)target).YNorm = y; }
            else if (target is BlurBox) { ((BlurBox)target).XNorm = x; ((BlurBox)target).YNorm = y; }
        }

        private void SetSize(object target, double w, double h)
        {
            if (target is TextOverlay) { ((TextOverlay)target).WidthNorm = w; ((TextOverlay)target).HeightNorm = h; }
            else if (target is ImageOverlay) { ((ImageOverlay)target).WidthNorm = w; ((ImageOverlay)target).HeightNorm = h; }
            else if (target is BlurBox) { ((BlurBox)target).WidthNorm = w; ((BlurBox)target).HeightNorm = h; }
        }

        private static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
