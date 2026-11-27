using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SoloEditor.UI
{
    public static class DarkTheme
    {
        public static readonly SolidColorBrush BgWindow = BrushFrom("#0D0F17");
        public static readonly SolidColorBrush BgPanel = BrushFrom("#131624");
        public static readonly SolidColorBrush BgCard = BrushFrom("#1A1E30");
        public static readonly SolidColorBrush BgInput = BrushFrom("#22273D");
        public static readonly SolidColorBrush BorderBrush = BrushFrom("#2A2F4A");
        public static readonly SolidColorBrush Accent = BrushFrom("#8B5CF6");
        public static readonly SolidColorBrush AccentLight = BrushFrom("#A78BFA");
        public static readonly SolidColorBrush AccentDark = BrushFrom("#6D28D9");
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

        public static Button MakeButton(string text, bool accent = false, bool danger = false)
        {
            var btn = new Button
            {
                Content = text,
                Foreground = TextPrimary,
                Background = accent ? Accent : (danger ? BrushFrom("#7F1D1D") : BgInput),
                BorderBrush = accent ? AccentLight : (danger ? Danger : BorderBrush),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 12,
                FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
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

        public static TextBox MakeTextBox(string initial = "", bool multiLine = false)
        {
            var tb = new TextBox
            {
                Text = initial,
                Background = BgInput,
                Foreground = TextPrimary,
                CaretBrush = TextPrimary,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 12,
                AcceptsReturn = multiLine,
                TextWrapping = multiLine ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiLine ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
            };
            return tb;
        }

        public static TextBlock MakeLabel(string text, bool muted = false, double size = 12, bool bold = false)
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
                Foreground = Brushes.Black,
                BorderBrush = BorderBrush,
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 12
            };
        }

        public static CheckBox MakeCheckBox(string text, bool isChecked = false)
        {
            return new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                Foreground = TextPrimary,
                FontSize = 12,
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
