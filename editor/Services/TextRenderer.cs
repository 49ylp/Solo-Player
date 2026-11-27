using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoloEditor.Models;

namespace SoloEditor.Services
{
    public static class TextRenderer
    {
        public static bool ContainsArabic(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return Regex.IsMatch(text, @"[\u0600-\u06FF\u0750-\u077F\u08A0-\u08FF]");
        }

        public static Color ParseHexColor(string hex, double opacity)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(hex)) hex = "#FFFFFF";
                if (!hex.StartsWith("#")) hex = "#" + hex;
                var col = (Color)ColorConverter.ConvertFromString(hex);
                byte alpha = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(opacity * 255.0)));
                return Color.FromArgb(alpha, col.R, col.G, col.B);
            }
            catch
            {
                return Color.FromArgb((byte)Math.Round(opacity * 255.0), 255, 255, 255);
            }
        }

        /// <summary>
        /// Renders a TextOverlay to a transparent PNG sized at the target output video coordinates.
        /// Returns the exact pixel box (width, height) of the generated PNG.
        /// </summary>
        public static Size RenderToPng(TextOverlay item, int videoWidth, int videoHeight, string outputPngPath)
        {
            int boxW = Math.Max(40, (int)Math.Round(item.WidthNorm * videoWidth));
            int boxH = Math.Max(24, (int)Math.Round(item.HeightNorm * videoHeight));

            double scaleFactor = videoHeight / 1080.0;
            if (scaleFactor < 0.4) scaleFactor = 0.4;
            double fontSizePx = Math.Max(12.0, item.FontSize * scaleFactor);
            double outlinePx = Math.Max(0.0, item.OutlineSize * scaleFactor);

            var typeface = new Typeface(
                new FontFamily(string.IsNullOrWhiteSpace(item.FontFamily) ? "Segoe UI" : item.FontFamily),
                item.Italic ? FontStyles.Italic : FontStyles.Normal,
                item.Bold ? FontWeights.Bold : FontWeights.Normal,
                FontStretches.Normal);

            FlowDirection flow = ContainsArabic(item.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

            var ft = new FormattedText(
                item.Text ?? "",
                CultureInfo.CurrentUICulture,
                flow,
                typeface,
                fontSizePx,
                Brushes.White,
                1.0);

            ft.MaxTextWidth = Math.Max(20.0, boxW - 20.0);
            ft.TextAlignment = TextAlignment.Center;

            int finalW = Math.Max(boxW, (int)Math.Ceiling(ft.Width + 28));
            int finalH = Math.Max(boxH, (int)Math.Ceiling(ft.Height + 24));
            // Clamp to video bounds
            if (finalW > videoWidth) finalW = videoWidth;
            if (finalH > videoHeight) finalH = videoHeight;

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                if (item.BgOpacity > 0.01)
                {
                    var bgBrush = new SolidColorBrush(ParseHexColor(item.BgColorHex, item.BgOpacity));
                    dc.DrawRoundedRectangle(bgBrush, null, new Rect(0, 0, finalW, finalH), 10 * scaleFactor, 10 * scaleFactor);
                }

                double textX = (finalW - ft.MaxTextWidth) / 2.0;
                double textY = Math.Max(4.0, (finalH - ft.Height) / 2.0);
                var origin = new Point(textX, textY);

                // Geometry outline gives clean crisp border even on Arabic connected glyphs
                if (outlinePx > 0.2)
                {
                    Geometry geo = ft.BuildGeometry(origin);
                    var outlinePen = new Pen(new SolidColorBrush(ParseHexColor(item.OutlineColorHex, 1.0)), outlinePx * 2.0)
                    {
                        LineJoin = PenLineJoin.Round
                    };
                    dc.DrawGeometry(null, outlinePen, geo);
                }

                ft.SetForegroundBrush(new SolidColorBrush(ParseHexColor(item.ColorHex, 1.0)));
                dc.DrawText(ft, origin);
            }

            var rtb = new RenderTargetBitmap(finalW, finalH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = new FileStream(outputPngPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }

            return new Size(finalW, finalH);
        }
    }
}
