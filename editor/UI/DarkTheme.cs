using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace SoloEditor.UI
{
    public enum EditorThemeMode
    {
        Violet,
        Gray,
        Black
    }

    public static class DarkTheme
    {
        public static EditorThemeMode CurrentTheme { get; private set; }

        public static SolidColorBrush BgWindow = BrushFrom("#0D0F17");
        public static SolidColorBrush BgHeader = BrushFrom("#090B11");
        public static SolidColorBrush BgPanel = BrushFrom("#121521");
        public static SolidColorBrush BgCard = BrushFrom("#171B2B");
        public static SolidColorBrush BgInput = BrushFrom("#1D2235");
        public static SolidColorBrush BgHover = BrushFrom("#282F4A");
        public static SolidColorBrush BgTrackAlt = BrushFrom("#151927");
        public static SolidColorBrush BorderBrush = BrushFrom("#23263A");
        public static SolidColorBrush BorderGlow = BrushFrom("#3B3F61");
        public static SolidColorBrush Accent = BrushFrom("#8B5CF6");
        public static SolidColorBrush AccentLight = BrushFrom("#A78BFA");
        public static SolidColorBrush AccentDark = BrushFrom("#6D28D9");
        public static SolidColorBrush TextPrimary = BrushFrom("#F1F3F9");
        public static SolidColorBrush TextMuted = BrushFrom("#94A3B8");

        public static readonly SolidColorBrush CyanLayer = BrushFrom("#38BDF8");
        public static readonly SolidColorBrush Danger = BrushFrom("#FB7185");
        public static readonly SolidColorBrush Success = BrushFrom("#22C55E");
        public static readonly SolidColorBrush Warning = BrushFrom("#F59E0B");

        public static Color ColorFrom(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public static SolidColorBrush BrushFrom(string hex)
        {
            var b = new SolidColorBrush(ColorFrom(hex));
            b.Freeze();
            return b;
        }

        public static string GetThemeConfigPath()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            return System.IO.Path.Combine(baseDir, "portable_config", "script-opts", "editor_theme.json");
        }

        public static EditorThemeMode LoadSavedTheme()
        {
            try
            {
                string path = GetThemeConfigPath();
                if (File.Exists(path))
                {
                    string raw = File.ReadAllText(path);
                    var dict = new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
                    if (dict != null && dict.ContainsKey("theme"))
                    {
                        string val = Convert.ToString(dict["theme"]);
                        EditorThemeMode parsed;
                        if (Enum.TryParse(val, true, out parsed)) return parsed;
                    }
                }
            }
            catch { }
            return EditorThemeMode.Violet;
        }

        public static void SaveTheme(EditorThemeMode mode)
        {
            try
            {
                string path = GetThemeConfigPath();
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "theme", mode.ToString() } }));
            }
            catch { }
        }

        public static void ApplyStudioTheme(EditorThemeMode mode, bool save = true)
        {
            CurrentTheme = mode;
            if (mode == EditorThemeMode.Violet)
            {
                BgWindow = BrushFrom("#0D0F17");
                BgHeader = BrushFrom("#090B11");
                BgPanel = BrushFrom("#121521");
                BgCard = BrushFrom("#171B2B");
                BgInput = BrushFrom("#1D2235");
                BgHover = BrushFrom("#282F4A");
                BgTrackAlt = BrushFrom("#151927");
                BorderBrush = BrushFrom("#23263A");
                BorderGlow = BrushFrom("#3B3F61");
                Accent = BrushFrom("#8B5CF6");
                AccentLight = BrushFrom("#A78BFA");
                AccentDark = BrushFrom("#6D28D9");
                TextPrimary = BrushFrom("#F1F3F9");
                TextMuted = BrushFrom("#94A3B8");
            }
            else if (mode == EditorThemeMode.Gray)
            {
                BgWindow = BrushFrom("#18181B");
                BgHeader = BrushFrom("#141417");
                BgPanel = BrushFrom("#212126");
                BgCard = BrushFrom("#28282E");
                BgInput = BrushFrom("#32323A");
                BgHover = BrushFrom("#3F3F49");
                BgTrackAlt = BrushFrom("#24242A");
                BorderBrush = BrushFrom("#363640");
                BorderGlow = BrushFrom("#525260");
                Accent = BrushFrom("#3B82F6");
                AccentLight = BrushFrom("#60A5FA");
                AccentDark = BrushFrom("#2563EB");
                TextPrimary = BrushFrom("#F4F4F5");
                TextMuted = BrushFrom("#A1A1AA");
            }
            else if (mode == EditorThemeMode.Black)
            {
                BgWindow = BrushFrom("#040406");
                BgHeader = BrushFrom("#000000");
                BgPanel = BrushFrom("#0A0A0E");
                BgCard = BrushFrom("#111116");
                BgInput = BrushFrom("#181820");
                BgHover = BrushFrom("#242430");
                BgTrackAlt = BrushFrom("#0D0D12");
                BorderBrush = BrushFrom("#1E1E28");
                BorderGlow = BrushFrom("#38384A");
                Accent = BrushFrom("#8B5CF6");
                AccentLight = BrushFrom("#C4B5FD");
                AccentDark = BrushFrom("#6D28D9");
                TextPrimary = BrushFrom("#FAFAFA");
                TextMuted = BrushFrom("#8E8E9E");
            }

            if (Application.Current != null)
            {
                Application.Current.Resources["BgWindowBrush"] = BgWindow;
                Application.Current.Resources["BgHeaderBrush"] = BgHeader;
                Application.Current.Resources["BgPanelBrush"] = BgPanel;
                Application.Current.Resources["BgCardBrush"] = BgCard;
                Application.Current.Resources["BgInputBrush"] = BgInput;
                Application.Current.Resources["BgHoverBrush"] = BgHover;
                Application.Current.Resources["BgTrackAltBrush"] = BgTrackAlt;
                Application.Current.Resources["BorderBrushRes"] = BorderBrush;
                Application.Current.Resources["BorderGlowBrush"] = BorderGlow;
                Application.Current.Resources["AccentBrush"] = Accent;
                Application.Current.Resources["AccentLightBrush"] = AccentLight;
                Application.Current.Resources["TextPrimaryBrush"] = TextPrimary;
                Application.Current.Resources["TextMutedBrush"] = TextMuted;
            }

            if (save) SaveTheme(mode);
        }

        public static void ApplyBorderlessChrome(Window win, double captionHeight = 40)
        {
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.CanResize;
            win.SetResourceReference(Control.BackgroundProperty, "BgWindowBrush");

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
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI"),
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(3, 0, 0, 0)
            };
            btn.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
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
            if (isClose)
                hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, BrushFrom("#E81123")));
            else
                hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgHoverBrush")));
            hoverTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
            return btn;
        }

        public static System.Windows.Shapes.Path MakeIconPath(string data, Brush fill, double size = 12)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Fill = fill,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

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
        public const string IconUndo = "M7,3 L2,7 L7,11 L7,8.5 C10.5,8.5 12.5,10 13.5,13 C13,9 11,6 7,6 Z";
        public const string IconRedo = "M9,3 L14,7 L9,11 L9,8.5 C5.5,8.5 3.5,10 2.5,13 C3,9 5,6 9,6 Z";
        public const string IconMountainSmall = "M3,12 L8,4 L13,12 Z";
        public const string IconMountainsBig = "M1,13 L5.5,4 L9,10 L11,6.5 L15,13 Z";

        public static Button MakeButton(string text, bool accent = false, bool danger = false, string iconData = null)
        {
            object contentObj = text;
            if (!string.IsNullOrEmpty(iconData))
            {
                var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var icon = MakeIconPath(iconData, TextPrimary, 11.5);
                icon.SetResourceReference(Shape.FillProperty, "TextPrimaryBrush");
                if (!string.IsNullOrEmpty(text)) icon.Margin = new Thickness(0, 0, 6, 0);
                stack.Children.Add(icon);
                if (!string.IsNullOrEmpty(text))
                {
                    var tb = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                    stack.Children.Add(tb);
                }
                contentObj = stack;
            }

            var btn = new Button
            {
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 11.5,
                FontWeight = accent ? FontWeights.SemiBold : FontWeights.Medium,
                Cursor = System.Windows.Input.Cursors.Hand,
                Content = contentObj
            };
            btn.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");

            if (accent)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "AccentBrush");
                btn.SetResourceReference(Control.BorderBrushProperty, "AccentLightBrush");
            }
            else if (danger)
            {
                btn.Background = BrushFrom("#5B1626");
                btn.BorderBrush = Danger;
            }
            else
            {
                btn.SetResourceReference(Control.BackgroundProperty, "BgInputBrush");
                btn.SetResourceReference(Control.BorderBrushProperty, "BorderGlowBrush");
            }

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
            if (accent)
                hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("AccentLightBrush")));
            else if (danger)
                hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, BrushFrom("#7F1D32")));
            else
                hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("BgHoverBrush")));

            hoverTrigger.Setters.Add(new Setter(Control.BorderBrushProperty,
                accent ? (object)Brushes.White : new DynamicResourceExtension("AccentLightBrush")));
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
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(3)
            };
            outer.SetResourceReference(Border.BackgroundProperty, "BgPanelBrush");
            outer.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var headerBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(9, 9, 0, 0),
                Padding = new Thickness(12, 0, 10, 0)
            };
            headerBar.SetResourceReference(Border.BackgroundProperty, "BgHeaderBrush");
            headerBar.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");

            var dock = new DockPanel();
            var titleText = new TextBlock
            {
                Text = panelTitle,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var tabTag = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 2),
                Padding = new Thickness(2, 4, 2, 4),
                Child = titleText
            };
            tabTag.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");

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
            var tb = new TextBox
            {
                Text = initial,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 4, 7, 4),
                FontSize = 11.5,
                AcceptsReturn = multiLine,
                TextWrapping = multiLine ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiLine ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
            };
            tb.SetResourceReference(Control.BackgroundProperty, "BgInputBrush");
            tb.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            tb.SetResourceReference(Control.BorderBrushProperty, "BorderBrushRes");
            return tb;
        }

        public static TextBlock MakeLabel(string text, bool muted = false, double size = 11.5, bool bold = false)
        {
            var lbl = new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, muted ? "TextMutedBrush" : "TextPrimaryBrush");
            return lbl;
        }

        public static Border MakeCard(UIElement child)
        {
            var bd = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
                Child = child
            };
            bd.SetResourceReference(Border.BackgroundProperty, "BgCardBrush");
            bd.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            return bd;
        }

        public static ComboBox MakeComboBox()
        {
            var cb = new ComboBox
            {
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 4, 8, 4),
                FontSize = 11.5
            };
            cb.SetResourceReference(Control.BackgroundProperty, "BgInputBrush");
            cb.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            cb.SetResourceReference(Control.BorderBrushProperty, "BorderBrushRes");
            return cb;
        }

        public static CheckBox MakeCheckBox(string text, bool isChecked = false)
        {
            var chk = new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                FontSize = 11.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            chk.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            return chk;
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
