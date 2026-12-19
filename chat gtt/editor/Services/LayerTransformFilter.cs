using System;
using System.Globalization;
using System.Linq;
using SoloEditor.Models;

namespace SoloEditor.Services
{
    internal static class LayerTransformFilter
    {
        internal static string Shape(LayerTransform t, int width, int height)
        {
            return string.Format(CultureInfo.InvariantCulture,
                ",format=rgba,scale={0}:{1},rotate={2}:ow=ceil(rotw({2})):oh=ceil(roth({2})):c=none,colorchannelmixer=aa={3}",
                Math.Max(1, (int)Math.Round(width * t.UniformScale * t.ScaleX)), Math.Max(1, (int)Math.Round(height * t.UniformScale * t.ScaleY)),
                Number(Radians(t)), Number(t.Opacity));
        }

        internal static string Placement(LayerTransform t, int width, int height, int frameWidth, int frameHeight, double x, double y)
        {
            double w = Math.Max(1, Math.Round(width * t.UniformScale * t.ScaleX));
            double h = Math.Max(1, Math.Round(height * t.UniformScale * t.ScaleY));
            double ax = (t.AnchorX - 0.5) * w;
            double ay = (t.AnchorY - 0.5) * h;
            double sin = Math.Sin(Radians(t)), cos = Math.Cos(Radians(t));
            return string.Format(CultureInfo.InvariantCulture, "x={0}-overlay_w/2:y={1}-overlay_h/2",
                Number(x + t.AnchorX * width + t.OffsetX * frameWidth - ax * cos + ay * sin),
                Number(y + t.AnchorY * height + t.OffsetY * frameHeight - ax * sin - ay * cos));
        }

        internal static string Fit(int width, int height)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "scale={0}:{1}:force_original_aspect_ratio=decrease,pad={0}:{1}:(ow-iw)/2:(oh-ih)/2,setsar=1", width, height);
        }

        internal static string Preview(VideoClipItem clip, int width, int height, double at)
        {
            if (clip == null) return "";
            var t = clip.Transform == null ? new LayerTransform() : clip.Transform.At(clip.SourceStart + (at - clip.TimelineStart) * clip.Speed).Copy();
            t.ScaleX *= clip.ScalePercent / 100;
            t.ScaleY *= clip.ScalePercent / 100;
            if (!t.HasEffect) return "";
            // Reduce the preview filter resolution while retaining the composition aspect ratio.
            double factor = Math.Min(1, 1280.0 / Math.Max(width, height));
            int w = Math.Max(2, (int)(width * factor) / 2 * 2);
            int h = Math.Max(2, (int)(height * factor) / 2 * 2);
            return "[in]" + Fit(w, h) + ",split=2[background][layer];" +
                "[background]drawbox=x=0:y=0:w=iw:h=ih:color=black:t=fill[black];" +
                "[layer]null" + Shape(t, w, h) + "[shape];" +
                "[black][shape]overlay=" + Placement(t, w, h, w, h, 0, 0) + ":shortest=1,format=yuv420p[out]";
        }

        internal static string AnimatedShape(LayerTransform t, int w, int h, int frameW, int frameH,
            double x, double y, string time, double zoom = 1, double baseOpacity = 1)
        {
            string coordinates = InverseCoordinates(t, w, h, frameW, frameH, x, y, time, zoom);
            string mask = Mask(w, h);
            string alpha = KeyframeCurve.Expression(t.Keys, "opacity", time, t.Opacity);
            return ",format=rgba,scale=" + w + ":" + h + ",pad=" + Math.Max(w, frameW) + ":" + Math.Max(h, frameH) +
                ":0:0:color=black@0,format=gbrap,geq=r='" + coordinates + "r(ld(0),ld(1))':g='" +
                coordinates + "g(ld(0),ld(1))':b='" + coordinates + "b(ld(0),ld(1))':a='" + coordinates +
                "alpha(ld(0),ld(1))*" + mask + "*" + alpha + "*" + Number(baseOpacity) + "',crop=" + frameW + ":" + frameH + ":0:0";
        }

        internal static string AnimatedBlurAlpha(LayerTransform t, int w, int h, int frameW, int frameH, double x, double y, double start)
        {
            string time = "(T-" + Number(start) + ")";
            return InverseCoordinates(t, w, h, frameW, frameH, x, y, time, 1) + "255*" + Mask(w, h) + "*" +
                KeyframeCurve.Expression(t.Keys, "opacity", time, t.Opacity);
        }

        private static string Mask(int w, int h)
        {
            return "gte(ld(0),0)*lt(ld(0)," + w + ")*gte(ld(1),0)*lt(ld(1)," + h + ")";
        }

        private static string InverseCoordinates(LayerTransform t, int w, int h, int frameW, int frameH,
            double x, double y, string time, double zoom)
        {
            Func<string, double, string> expr = (key, fallback) => "(" + KeyframeCurve.Expression(t.Keys, key, time, fallback) + ")";
            string ax = expr("anchorX", t.AnchorX) + "*" + w;
            string ay = expr("anchorY", t.AnchorY) + "*" + h;
            string dx = "(X-(" + Number(x) + "+" + ax + "+" + expr("positionX", t.OffsetX) + "*" + frameW + "))";
            string dy = "(Y-(" + Number(y) + "+" + ay + "+" + expr("positionY", t.OffsetY) + "*" + frameH + "))";
            string angle = expr("rotation", t.Rotation) + "*PI/180";
            string scale = expr("scale", t.UniformScale) + "*" + Number(zoom);
            string sx = "max(.001," + expr("scaleX", t.ScaleX) + "*" + scale + ")";
            string sy = "max(.001," + expr("scaleY", t.ScaleY) + "*" + scale + ")";
            return "st(0," + ax + "+(" + dx + "*cos(" + angle + ")+" + dy + "*sin(" + angle + "))/" + sx +
                ");st(1," + ay + "+(" + dy + "*cos(" + angle + ")-" + dx + "*sin(" + angle + "))/" + sy + ");";
        }

        internal static string AnimatedZoom(VideoClipItem clip, int width, int height, double fps)
        {
            if (clip.ZoomKeys == null || clip.ZoomKeys.Count == 0) return "";
            var keys = clip.ZoomKeys.OrderBy(k => k.Time).ToList();
            string time = "(" + Number(clip.SourceStart) + "+on*" + Number(clip.Speed / fps) + ")";
            string value = Number(keys[keys.Count - 1].Percent / 100);
            for (int i = keys.Count - 2; i >= 0; i--)
            {
                var a = keys[i];
                var b = keys[i + 1];
                value = "if(lt(" + time + "," + Number(b.Time) + ")," + Number(a.Percent / 100) +
                    "+(" + Number((b.Percent - a.Percent) / 100) + ")*clip((" + time + "-" +
                    Number(a.Time) + ")/" + Number(Math.Max(0.00001, b.Time - a.Time)) + ",0,1)," + value + ")";
            }
            return ",fps=" + Number(fps) + ",zoompan=z='" + value + "':x='iw/2-iw/zoom/2':y='ih/2-ih/zoom/2':d=1:s=" +
                width + "x" + height + ":fps=" + Number(fps);
        }

        internal static double Radians(LayerTransform t)
        {
            return t.Rotation * Math.PI / 180;
        }

        internal static string Number(double value)
        {
            return value.ToString("0.########", CultureInfo.InvariantCulture);
        }
    }
}
