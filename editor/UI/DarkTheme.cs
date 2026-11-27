using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace SoloEditor.UI
{
    public static class DarkTheme
    {
        // Exact Solo Player (uosc.conf) Midnight Slate + Glassmorphism Violet Palette
        public static readonly SolidColorBrush BgWindow = BrushFrom("#0D0F17");
        public static readonly SolidColorBrush BgHeader = BrushFrom("#090B11");
        public static readonly SolidColorBrush BgPanel = BrushFrom("#121521");
        public static readonly SolidColorBrush BgCard = BrushFrom("#171B2B");
        public static readonly SolidColorBrush BgInput = BrushFrom("#1D2235");
        public static readonly SolidColorBrush BgHover = BrushFrom("#282F4A");
        public static readonly SolidColorBrush BgTrackAlt = BrushFrom("#151927");
        public static readonly SolidColorBrush BorderBrush = BrushFrom("#23263A");
        public static readonly SolidColorBrush BorderGlow = BrushFrom("#3B3F61");
        public static readonly SolidColorBrush Accent = BrushFrom("#8B5CF6");
        public static readonly SolidColorBrush AccentLight = BrushFrom("#A78BFA");
        public static readonly SolidColorBrush AccentDark = BrushFrom("#6D28D9");
        public static readonly SolidColorBrush CyanLayer = BrushFrom("#38BDF8");
        public static readonly SolidColorBrush Danger = BrushFrom("#FB7185");
        public static readonly SolidColorBrush Success = BrushFrom("#22C55E");
        public static readonly SolidColorBrush Warning = BrushFrom("#F59E0B");
        public static readonly SolidColorBrush TextPrimary = BrushFrom("#F1F3F9");
        public static readonly SolidColorBrush TextMuted = BrushFrom("#94A3B8");

        // Crisp Material/Vector Icon Geometries (16x16 viewbox)
        public const string IconPlay = "M5,3 L14,8 L5,13 Z";
        public const string IconPause = "M4,3 L7,3 L7,13 L4,13 Z M9,3 L12,3 L12,13 L9,13 Z";
        public const string IconStepBack = "M3,3 L5,3 L5,13 L3,13 Z M13,3 L6,8 L13,13 Z";
        public const string IconStepFwd = "M11,3 L13,3 L13,13 L11,13 Z M3,3 L10,8 L3,13 Z";
        public const string IconRewind = "M8,3 L2,8 L8,13 Z M14,3 L8,8 L14,13 Z";
        public const string IconForward = "M2,3 L8,8 L2,13 Z M8,3 L14,8 L8,13 Z";
        public const string IconCut = "M4,3 L8,7 L12,3 L13,4 L9,8 L13,12 L12,13 L8,9 L4,13 L3,12 L7,8 L3,4 Z";
        public const string IconText = "M2,3 L14,3 L14,5 L9,5 L9,13 L7,13 L7,5 L2,5 Z";
        public const string IconImage = "M2,3 L14,3 L14,13 L2,13 Z M4,11 L7,7 L9,9 L11,7 L13,11 Z";
        public const string IconBlur = "M8,2 C11.3,2 14,4.7 14,8 C14,11.3 11.3,14 8,14 C4.7,14 2,11.3 2,8 C2,4.7 4.7,2 8,2 Z";
        public const string IconCrop = "M4,1 L4,12 L15,12 L15,14 L12,14 L12,16 L10,16 L10,14 L2,14 L2,4 L0,4 L0,2 L2,2 L2,1 Z M6,4 L12,4 L12,10 L10,10 L10,6 L6,6 Z";
        public const string IconSave = "M2,2 L11,2 L14,5 L14,14 L2,14 Z M4,4 L4,7 L10,7 L10,4 Z M4,9 L4,12 L12,12 L12,9 Z";
        public const string IconExport = "M8,2 L13,7 L10,7 L10,11 L6,11 L6,7 L3,7 Z M2,12 L14,12 L14,14 L2,14 Z";
        public const string IconReset = "M8,2 A6,6 0 1,1 3,5 L1,5 L4,2 L7,5 L5,5 A4,4 0 1,0 8,4 Z";

        public static SolidColorBrush BrushFrom(string hex)
        {
            var col = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(col);
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush MakeVioletGradient(bool hover = false)
        {
            var g = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            g.GradientStops.Add(new GradientStop(Color.FromRgb(hover ? (byte)167 : (byte)139, hover ? (byte)139 : (byte)92, 246), 0.0));
            g.GradientStops.Add(new GradientStop(Color.FromRgb(hover ? (byte)139 : (byte)109, hover ? (byte)92 : (byte)40, hover ? (byte)246 : (byte)217), 1.0));
            g.Freeze();
            return g;
        }

        public static void ApplyBorderlessChrome(Window win, double captionHeight = 40)
        {
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.CanResize;
            win.Background = BgWindow;

            var chrome = new WindowChrome
            {
                CaptionHeight = captionHeight,
                ResizeBorderThickness = new Thickness(5),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10)
            };
            WindowChrome.SetWindowChrome(win, chrome);
        }

        public static Button MakeWindowChromeButton(string symbol, bool isClose = false)
        {
            var btn = new Button
            {
                Content = symbol,
                Width = 34,
                Height = 28,
                Foreground = TextPrimary,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI"),
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(3, 0, 0, 0)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(btn, true);

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty,
                isClose ? BrushFrom("#E81123") : BgHover));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
            return btn;
        }

        public static Path MakeIconPath(string data, Brush fill, double size = 12)
        {
            return new Path
            {
                Data = Geometry.Parse(data),
                Fill = fill,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static Button MakeButton(string text, bool accent = false, bool danger = false, string iconData = null)
        {
            object contentObj = text;
            if (!string.IsNullOrEmpty(iconData))
            {
                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var icon = MakeIconPath(iconData, TextPrimary, 11.5);
                if (!string.IsNullOrEmpty(text)) icon.Margin = new Thickness(0, 0, 6, 0);
                stack.Children.Add(icon);
                if (!string.IsNullOrEmpty(text))
                {
                    stack.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                }
                contentObj = stack;
            }

            Brush bg = accent ? (Brush)MakeVioletGradient(false) : (danger ? BrushFrom("#5B1626") : BgInput);
            Brush border = accent ? AccentLight : (danger ? Danger : BorderGlow);

            var btn = new Button
            {
                Content = contentObj,
                Foreground = TextPrimary,
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 11.5,
                FontWeight = accent ? FontWeights.SemiBold : FontWeights.Medium,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty,
                accent ? (Brush)MakeVioletGradient(true) : (danger ? BrushFrom("#7F1D32") : BgHover)));
            hoverTrigger.Setters.Add(new Setter(Control.BorderBrushProperty, accent ? Brushes.White : AccentLight));
            template.Triggers.Add(hoverTrigger);

            var pressedTrigger = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            pressedTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.82));
            template.Triggers.Add(pressedTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42));
            template.Triggers.Add(disabledTrigger);

            btn.Template = template;
            return btn;
        }

        public static Border MakeAePanelFrame(string panelTitle, UIElement content, UIElement headerRight = null)
        {
            var outer = new Border
            {
                Background = BgPanel,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(3)
            };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var headerBar = new Border
            {
                Background = BgHeader,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(9, 9, 0, 0),
                Padding = new Thickness(12, 0, 10, 0)
            };
            var dock = new DockPanel();
            var tabTag = new Border
            {
                BorderBrush = Accent,
                BorderThickness = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(2, 4, 2, 4),
                Child = new TextBlock
                {
                    Text = panelTitle,
                    Foreground = TextPrimary,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            DockPanel.SetDock(tabTag, Dock.Left);
            dock.Children.Add(tabTag);

            if (headerRight != null)
            {
                DockPanel.SetDock(headerRight, Dock.Right);
                var rightWrap = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                rightWrap.Children.Add(headerRight);
                dock.Children.Add(rightWrap);
            }

            headerBar.Child = dock;
            Grid.SetRow(headerBar, 0);
            grid.Children.Add(headerBar);

            var body = content as FrameworkElement;
            if (body != null) Grid.SetRow(body, 1);
            grid.Children.Add(content);

            outer.Child = grid;
            return outer;
        }

        public static TextBox MakeTextBox(string initial = "", bool multiLine = false)
        {
            return new TextBox
            {
                Text = initial,
                Background = BgInput,
                Foreground = TextPrimary,
                CaretBrush = AccentLight,
                SelectionBrush = Accent,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 4, 7, 4),
                FontSize = 11.5,
                AcceptsReturn = multiLine,
                TextWrapping = multiLine ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiLine ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
            };
        }

        public static TextBlock MakeLabel(string text, bool muted = false, double size = 11.5, bool bold = false)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = muted ? TextMuted : TextPrimary,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static Border MakeCard(UIElement child)
        {
            return new Border
            {
                Background = BgCard,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
                Child = child
            };
        }

        public static ComboBox MakeComboBox()
        {
            return new ComboBox
            {
                Background = BgInput,
                Foreground = TextPrimary,
                BorderBrush = BorderBrush,
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 11.5
            };
        }

        public static CheckBox MakeCheckBox(string text, bool isChecked = false)
        {
            return new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                Foreground = TextPrimary,
                FontSize = 11.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        public static Slider MakeSlider(double min, double max, double val, double tick = 0.01)
        {
            return new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = val,
                SmallChange = tick,
                LargeChange = tick * 10,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
    }
}
