using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace SoloEditor.UI
{
    public static class DarkTheme
    {
        // Solo Player Midnight Slate + After Effects Studio Palette
        public static readonly SolidColorBrush BgWindow = BrushFrom("#0D0F17");
        public static readonly SolidColorBrush BgHeader = BrushFrom("#0A0C12");
        public static readonly SolidColorBrush BgPanel = BrushFrom("#141724");
        public static readonly SolidColorBrush BgCard = BrushFrom("#1A1E2E");
        public static readonly SolidColorBrush BgInput = BrushFrom("#21263B");
        public static readonly SolidColorBrush BgTrackAlt = BrushFrom("#171B2A");
        public static readonly SolidColorBrush BorderBrush = BrushFrom("#262B42");
        public static readonly SolidColorBrush Accent = BrushFrom("#8B5CF6");
        public static readonly SolidColorBrush AccentLight = BrushFrom("#A78BFA");
        public static readonly SolidColorBrush AccentDark = BrushFrom("#6D28D9");
        public static readonly SolidColorBrush CyanLayer = BrushFrom("#38BDF8");
        public static readonly SolidColorBrush Danger = BrushFrom("#FB7185");
        public static readonly SolidColorBrush Success = BrushFrom("#22C55E");
        public static readonly SolidColorBrush Warning = BrushFrom("#F59E0B");
        public static readonly SolidColorBrush TextPrimary = BrushFrom("#F1F3F9");
        public static readonly SolidColorBrush TextMuted = BrushFrom("#94A3B8");

        public static SolidColorBrush BrushFrom(string hex)
        {
            var col = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(col);
            b.Freeze();
            return b;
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
                CornerRadius = new CornerRadius(0)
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
                Margin = new Thickness(2, 0, 0, 0)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(btn, true);

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty,
                isClose ? BrushFrom("#E81123") : BrushFrom("#2A2F4A")));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
            return btn;
        }

        public static Button MakeButton(string text, bool accent = false, bool danger = false)
        {
            var btn = new Button
            {
                Content = text,
                Foreground = TextPrimary,
                Background = accent ? Accent : (danger ? BrushFrom("#7F1D1D") : BgInput),
                BorderBrush = accent ? AccentLight : (danger ? Danger : BorderBrush),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11.5,
                FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty,
                accent ? AccentLight : (danger ? BrushFrom("#991B1B") : BrushFrom("#2D3352"))));
            template.Triggers.Add(hoverTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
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
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(2)
            };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var headerBar = new Border
            {
                Background = BgHeader,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 0, 8, 0)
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
                CaretBrush = TextPrimary,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4),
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
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9),
                Margin = new Thickness(0, 0, 0, 7),
                Child = child
            };
        }

        public static ComboBox MakeComboBox()
        {
            return new ComboBox
            {
                Background = BgInput,
                Foreground = Brushes.Black,
                BorderBrush = BorderBrush,
                Padding = new Thickness(6, 3, 6, 3),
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
