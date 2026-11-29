using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SoloEditor.Models;

namespace SoloEditor.UI
{
    public partial class MainWindow
    {
        private StackPanel _layerProperties;
        private TabItem _layerPropertiesTab;

        private TabItem BuildLayerPropertiesTab()
        {
            _layerProperties = new StackPanel();
            _layerPropertiesTab = MakeTab("Layer", _layerProperties);
            return _layerPropertiesTab;
        }

        private void RefreshLayerProperties()
        {
            if (_layerProperties == null || _tabs.SelectedItem != _layerPropertiesTab)
                return;
            _layerProperties.Children.Clear();
            if (_project == null) return;

            string id = _timeline.SelectedId;
            var video = FindClipById(id);
            if (video != null)
            {
                ShowTransformProperties(video.DisplayLabel, video.Transform, 0, 0, 1, 1, t => video.Transform = t,
                    video.ScalePercent / 100);
                return;
            }

            var image = _project.Images.FirstOrDefault(item => item.Id == id);
            if (image != null)
            {
                var display = image.Transform == null ? new LayerTransform() : image.Transform.Copy();
                display.Opacity *= image.Opacity;
                ShowTransformProperties(image.FileName ?? "Image", display, image.XNorm, image.YNorm,
                    image.WidthNorm, image.HeightNorm, t =>
                    {
                        image.Opacity = t == null ? 1 : t.Opacity;
                        if (t != null) t.Opacity = 1;
                        image.Transform = t;
                    });
                return;
            }

            var text = _project.Texts.FirstOrDefault(item => item.Id == id);
            if (text != null)
            {
                ShowTransformProperties("Text", text.Transform, text.XNorm, text.YNorm, text.WidthNorm, text.HeightNorm,
                    t => text.Transform = t);
                return;
            }

            var blur = _project.Blurs.FirstOrDefault(item => item.Id == id);
            if (blur != null)
            {
                ShowTransformProperties("Blur", blur.Transform, blur.XNorm, blur.YNorm, blur.WidthNorm, blur.HeightNorm,
                    t => blur.Transform = t);
                return;
            }

            var audio = FindAudioClipById(id);
            if (audio != null)
            {
                ShowAudioProperties(audio);
                return;
            }

            var hint = DarkTheme.MakeLabel("Select a video, text, image, blur or audio clip.", true, 11);
            hint.TextWrapping = TextWrapping.Wrap;
            _layerProperties.Children.Add(hint);
        }

        private void ShowTransformProperties(string title, LayerTransform original, double x, double y,
            double width, double height, Action<LayerTransform> save, double legacyScale = 1)
        {
            var t = original ?? new LayerTransform();
            double frameW = Math.Max(1, _project.Source.Width), frameH = Math.Max(1, _project.Source.Height);
            width = Math.Max(0.001, width);
            height = Math.Max(0.001, height);

            var form = new StackPanel();
            var heading = DarkTheme.MakeLabel(title, false, 12, true);
            heading.TextTrimming = TextTrimming.CharacterEllipsis;
            heading.ToolTip = title;
            heading.Margin = new Thickness(0, 0, 0, 10);
            form.Children.Add(heading);

            var anchor = AddNumberPair(form, "Anchor X / Y (px)", t.AnchorX * width * frameW, t.AnchorY * height * frameH);
            var position = AddNumberPair(form, "Position X / Y (px)", (x + t.AnchorX * width + t.OffsetX) * frameW,
                (y + t.AnchorY * height + t.OffsetY) * frameH);
            var uniformScale = AddNumberField(form, "Scale (%)", t.UniformScale * legacyScale * 100);
            var scale = AddNumberPair(form, "Scale X / Y (%)", t.ScaleX * 100, t.ScaleY * 100);
            var rotation = AddNumberField(form, "Rotation (°)", t.Rotation);
            var opacity = AddNumberField(form, "Opacity (%)", t.Opacity * 100);

            Func<bool> apply = () =>
            {
                double ax, ay, px, py, overall, sx, sy, angle, alpha;
                if (!ReadProperty(anchor[0], -frameW * 4, frameW * 4, out ax) ||
                    !ReadProperty(anchor[1], -frameH * 4, frameH * 4, out ay) ||
                    !ReadProperty(position[0], -frameW * 4, frameW * 5, out px) ||
                    !ReadProperty(position[1], -frameH * 4, frameH * 5, out py) ||
                    !ReadProperty(uniformScale, 1, 400, out overall) ||
                    !ReadProperty(scale[0], 1, 400, out sx) || !ReadProperty(scale[1], 1, 400, out sy) ||
                    !ReadProperty(rotation, -36000, 36000, out angle) ||
                    !ReadProperty(opacity, 0, 100, out alpha)) return false;
                save(new LayerTransform
                {
                    Keys = t.Keys,
                    AnchorX = ax / (width * frameW),
                    AnchorY = ay / (height * frameH),
                    OffsetX = (px - ax) / frameW - x,
                    OffsetY = (py - ay) / frameH - y,
                    UniformScale = overall / (100 * legacyScale),
                    ScaleX = sx / 100,
                    ScaleY = sy / 100,
                    Rotation = angle % 360,
                    Opacity = alpha / 100
                });
                return true;
            };
            foreach (var field in anchor.Concat(position).Concat(scale).Concat(new[] { uniformScale, rotation, opacity }))
            {
                HookTextUndoSession(field);
                field.TextChanged += (s, e) =>
                {
                    if (apply()) QueueLayerPreview();
                };
            }
            AddPropertyActions(form, apply, () => save(null));

            _layerProperties.Children.Add(DarkTheme.MakeCard(form));
        }

        private void ShowAudioProperties(AudioClipItem audio)
        {
            var form = new StackPanel();
            form.Children.Add(DarkTheme.MakeLabel("Audio clip", false, 12, true));
            var levels = AddNumberPair(form, "Audio Levels L / R (dB)", audio.LeftGainDb, audio.RightGainDb);
            var mute = DarkTheme.MakeCheckBox("Mute clip", audio.Muted);
            mute.Margin = new Thickness(0, 3, 0, 7);
            var waveform = DarkTheme.MakeCheckBox("Show waveform", !audio.HideWaveform);
            waveform.Margin = new Thickness(0, 0, 0, 7);
            form.Children.Add(mute);
            form.Children.Add(waveform);
            AddPropertyActions(form, () =>
            {
                double left, right;
                if (!ReadProperty(levels[0], -80, 24, out left) || !ReadProperty(levels[1], -80, 24, out right))
                    return false;
                audio.LeftGainDb = left;
                audio.RightGainDb = right;
                audio.Muted = mute.IsChecked == true;
                audio.HideWaveform = waveform.IsChecked != true;
                return true;
            }, () =>
            {
                audio.LeftGainDb = audio.RightGainDb = 0;
                audio.Muted = audio.HideWaveform = false;
            });
            _layerProperties.Children.Add(DarkTheme.MakeCard(form));
        }

        private void AddPropertyActions(StackPanel form, Func<bool> applyValues, Action resetValues)
        {
            var status = DarkTheme.MakeLabel("", true, 11);
            status.TextWrapping = TextWrapping.Wrap;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 4) };
            AddTool(actions, "Apply", "Apply layer properties", (s, e) =>
            {
                string previous = _project.SerializeSnapshot();
                if (!applyValues())
                {
                    status.Text = "Check the values and try again.";
                    return;
                }
                CommitLayerProperties(previous);
            }, primary: true);
            AddTool(actions, "Reset", "Reset these layer properties", (s, e) =>
            {
                string previous = _project.SerializeSnapshot();
                resetValues();
                CommitLayerProperties(previous);
            });
            form.Children.Add(actions);
            form.Children.Add(status);
        }

        private void CommitLayerProperties(string previous)
        {
            if (previous != _project.SerializeSnapshot())
            {
                _undoStack.Add(previous);
                if (_undoStack.Count > 50) _undoStack.RemoveAt(0);
                _redoStack.Clear();
                UpdateUndoRedoButtons();
            }
            ApplyPreviewVideo(true);
            ApplyPreviewAudio();
            RefreshAllLists();
        }

        private static TextBox[] AddNumberPair(StackPanel form, string label, double x, double y)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var left = NumberBox(x, label + " first value");
            left.Margin = new Thickness(0, 0, 5, 0);
            var right = NumberBox(y, label + " second value");
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            form.Children.Add(DarkTheme.MakeLabel(label, true, 11));
            form.Children.Add(row);
            return new[] { left, right };
        }

        private static TextBox AddNumberField(StackPanel form, string label, double value)
        {
            var field = NumberBox(value, label);
            field.Margin = new Thickness(0, 4, 0, 8);
            form.Children.Add(DarkTheme.MakeLabel(label, true, 11));
            form.Children.Add(field);
            return field;
        }

        private static TextBox NumberBox(double value, string label)
        {
            var field = DarkTheme.MakeTextBox(value.ToString("0.##", CultureInfo.InvariantCulture));
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            return field;
        }

        private static bool ReadProperty(TextBox field, double min, double max, out double value)
        {
            return double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                value >= min && value <= max;
        }
    }
}
