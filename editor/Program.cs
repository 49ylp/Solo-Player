using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using SoloEditor.UI;

namespace SoloEditor
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string filePath = null;
            double startAt = 0.0;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--start-at" && i + 1 < args.Length)
                {
                    double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out startAt);
                    i++;
                }
                else if (string.IsNullOrEmpty(filePath) && !args[i].StartsWith("--"))
                {
                    filePath = args[i];
                }
            }

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                var dlg = new OpenFileDialog
                {
                    Title = "Open Video in Solo Editor",
                    Filter = "Media Files (*.mp4;*.mkv;*.avi;*.mov;*.webm;*.ts;*.flv)|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.ts;*.flv|All Files (*.*)|*.*"
                };
                if (dlg.ShowDialog() == true)
                {
                    filePath = dlg.FileName;
                }
                else
                {
                    return;
                }
            }

            var app = new Application();
            ApplyDarkTabStyle(app);
            var win = new MainWindow(filePath, startAt);
            app.Run(win);
        }

        private static void ApplyDarkTabStyle(Application app)
        {
            var tabStyle = new Style(typeof(TabItem));
            tabStyle.Setters.Add(new Setter(Control.ForegroundProperty, DarkTheme.TextMuted));
            tabStyle.Setters.Add(new Setter(Control.BackgroundProperty, DarkTheme.BgPanel));
            tabStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            tabStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));

            var template = new ControlTemplate(typeof(TabItem));
            var borderFactory = new FrameworkElementFactory(typeof(Border), "TabBorder");
            borderFactory.SetValue(Border.BackgroundProperty, DarkTheme.BgPanel);
            borderFactory.SetValue(Border.BorderBrushProperty, DarkTheme.BorderBrush);
            borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 2));
            borderFactory.SetValue(Border.PaddingProperty, new Thickness(10, 6, 10, 6));

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cpFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var selTrigger = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
            selTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, DarkTheme.Accent, "TabBorder"));
            selTrigger.Setters.Add(new Setter(Border.BackgroundProperty, DarkTheme.BgCard, "TabBorder"));
            selTrigger.Setters.Add(new Setter(Control.ForegroundProperty, DarkTheme.TextPrimary));
            selTrigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            template.Triggers.Add(selTrigger);

            tabStyle.Setters.Add(new Setter(Control.TemplateProperty, template));
            app.Resources.Add(typeof(TabItem), tabStyle);
        }
    }
}
