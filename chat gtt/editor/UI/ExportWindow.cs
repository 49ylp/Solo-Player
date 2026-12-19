using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SoloEditor.Models;
using SoloEditor.Services;

namespace SoloEditor.UI
{
    public class ExportWindow : Window
    {
        private readonly EditorProject _project;
        private readonly ExportSettings _settings;
        private readonly List<string> _availableEncoders;

        private TextBox _txtPath;
        private ComboBox _cmbFormat;
        private ComboBox _cmbMode;
        private ComboBox _cmbQualityMode;
        private Slider _sldVideoBitrate;
        private TextBox _txtVideoBitrate;
        private Slider _sldCrf;
        private TextBox _txtTargetMb;
        private StackPanel _pnlBitrateRow;
        private StackPanel _pnlCrfRow;
        private StackPanel _pnlTargetRow;
        private ComboBox _cmbEncoder;
        private ComboBox _cmbResolution;
        private ComboBox _cmbFps;
        private ComboBox _cmbAudioMode;
        private ComboBox _cmbAudioCodec;
        private ComboBox _cmbAudioBitrate;
        private TextBlock _lblEstimate;
        private ProgressBar _progressBar;
        private TextBlock _lblStatus;
        private Button _btnStart;
        private Button _btnCancel;
        private Button _btnOpenFolder;

        private CancellationTokenSource _exportCts;
        private bool _updating;

        public ExportWindow(EditorProject project, List<string> availableEncoders)
        {
            _project = project;
            _availableEncoders = availableEncoders ?? new List<string> { "libx264", "libx265" };
            _settings = new ExportSettings { RenderStart = project.GetRenderStart(), RenderEnd = project.GetRenderEnd() };

            string origExt = Path.GetExtension(project.Source.FilePath).TrimStart('.').ToLowerInvariant();
            if (origExt == "mp4" || origExt == "mkv" || origExt == "mov" || origExt == "webm")
                _settings.Format = origExt;
            else
                _settings.Format = "mp4";

            string dir = Path.GetDirectoryName(project.Source.FilePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string baseName = Path.GetFileNameWithoutExtension(project.Source.FilePath);
            _settings.OutputPath = Path.Combine(dir, baseName + "_edited." + _settings.Format);

            if (project.Source.VideoBitrateKbps > 0)
            {
                _settings.VideoBitrateKbps = Math.Max(300, Math.Min(35000, project.Source.VideoBitrateKbps));
            }
            if (project.Source.AudioTracks.Count > 0 && project.Source.AudioTracks[0].BitrateKbps > 0)
            {
                _settings.AudioBitrateKbps = Math.Max(64, Math.Min(320, project.Source.AudioTracks[0].BitrateKbps));
            }

            Title = "Export Video — Solo Editor";
            Width = 560;
            Height = 690;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            DarkTheme.ApplyBorderlessChrome(this, 50);
            ResizeMode = ResizeMode.NoResize;

            BuildUi();
            SyncSettingsToUi();
            UpdateEstimate();
        }

        private void BuildUi()
        {
            var outerBorder = new Border
            {
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(1),
                Background = DarkTheme.BgWindow
            };
            var frameGrid = new Grid();
            frameGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(50) });
            frameGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            frameGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Custom Solo Player Top Bar
            var topBar = new Border
            {
                Background = DarkTheme.BgHeader,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 0, 6, 0)
            };
            var topDock = new DockPanel();
            var titleLbl = DarkTheme.MakeLabel("Export video", false, 16, true);

            var closeWin = DarkTheme.MakeWindowChromeButton("✕", true);
            closeWin.Click += (s, e) => Close();
            DockPanel.SetDock(closeWin, Dock.Right);
            topDock.Children.Add(closeWin);
            topDock.Children.Add(titleLbl);
            topBar.Child = topDock;
            Grid.SetRow(topBar, 0);
            frameGrid.Children.Add(topBar);

            var root = new StackPanel { Margin = new Thickness(14, 14, 14, 0) };
            var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(scroll, 1);
            frameGrid.Children.Add(scroll);
            outerBorder.Child = frameGrid;

            // 1. Format & Output Path
            var fileGrid = new Grid();
            fileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            fileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            fileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lFmt = DarkTheme.MakeLabel("Format:", true);
            Grid.SetRow(lFmt, 0); Grid.SetColumn(lFmt, 0);
            _cmbFormat = DarkTheme.MakeComboBox();
            foreach (var f in new[] { "mp4", "mkv", "mov", "webm", "gif", "mp3", "m4a" })
                _cmbFormat.Items.Add(f.ToUpperInvariant());
            _cmbFormat.SelectionChanged += (s, e) => OnFormatChanged();
            Grid.SetRow(_cmbFormat, 0); Grid.SetColumn(_cmbFormat, 1);
            _cmbFormat.Margin = new Thickness(0, 0, 0, 8);

            var lOut = DarkTheme.MakeLabel("Save To:", true);
            Grid.SetRow(lOut, 1); Grid.SetColumn(lOut, 0);
            _txtPath = DarkTheme.MakeTextBox();
            Grid.SetRow(_txtPath, 1); Grid.SetColumn(_txtPath, 1);
            _txtPath.Margin = new Thickness(0, 0, 6, 0);
            var btnBrowse = DarkTheme.MakeButton("Browse...");
            btnBrowse.Click += (s, e) => BrowseSavePath();
            Grid.SetRow(btnBrowse, 1); Grid.SetColumn(btnBrowse, 2);

            fileGrid.Children.Add(lFmt);
            fileGrid.Children.Add(_cmbFormat);
            fileGrid.Children.Add(lOut);
            fileGrid.Children.Add(_txtPath);
            fileGrid.Children.Add(btnBrowse);
            root.Children.Add(DarkTheme.MakeCard(fileGrid));

            // 2. Video Quality & Bitrate
            var vidPanel = new StackPanel();
            vidPanel.Children.Add(DarkTheme.MakeLabel("Video", false, 13, true));

            var modeRow = new Grid { Margin = new Thickness(0, 8, 0, 6) };
            modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modeRow.Children.Add(DarkTheme.MakeLabel("Export Mode:", true));
            _cmbMode = DarkTheme.MakeComboBox();
            _cmbMode.Items.Add("Auto (Fast Copy if no edits, else Re-encode)");
            _cmbMode.Items.Add("Re-encode (Apply Bitrate & All Edits)");
            _cmbMode.Items.Add("Lossless Copy (Cuts Only - Instant)");
            _cmbMode.SelectionChanged += (s, e) => { ReadUiToSettings(); UpdateEstimate(); };
            Grid.SetColumn(_cmbMode, 1);
            modeRow.Children.Add(_cmbMode);
            vidPanel.Children.Add(modeRow);

            var qModeRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            qModeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            qModeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            qModeRow.Children.Add(DarkTheme.MakeLabel("Quality Mode:", true));
            _cmbQualityMode = DarkTheme.MakeComboBox();
            _cmbQualityMode.Items.Add("Custom Bitrate (kbps)");
            _cmbQualityMode.Items.Add("Quality Factor (CRF)");
            _cmbQualityMode.Items.Add("Target File Size (MB)");
            _cmbQualityMode.SelectionChanged += (s, e) => OnQualityModeChanged();
            Grid.SetColumn(_cmbQualityMode, 1);
            qModeRow.Children.Add(_cmbQualityMode);
            vidPanel.Children.Add(qModeRow);

            // Bitrate Slider + Numeric
            _pnlBitrateRow = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
            var brTop = new Grid();
            brTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            brTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            brTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            brTop.Children.Add(DarkTheme.MakeLabel("Video Bitrate:", true));
            _sldVideoBitrate = DarkTheme.MakeSlider(250, 35000, 6000, 100);
            _sldVideoBitrate.ValueChanged += (s, e) =>
            {
                if (_updating) return;
                _updating = true;
                _txtVideoBitrate.Text = ((int)_sldVideoBitrate.Value).ToString();
                _settings.VideoBitrateKbps = (int)_sldVideoBitrate.Value;
                _updating = false;
                UpdateEstimate();
            };
            Grid.SetColumn(_sldVideoBitrate, 1);
            _sldVideoBitrate.Margin = new Thickness(0, 0, 8, 0);
            brTop.Children.Add(_sldVideoBitrate);

            _txtVideoBitrate = DarkTheme.MakeTextBox("6000");
            _txtVideoBitrate.TextChanged += (s, e) =>
            {
                if (_updating) return;
                int v;
                if (int.TryParse(_txtVideoBitrate.Text, out v) && v >= 100)
                {
                    _updating = true;
                    _settings.VideoBitrateKbps = v;
                    if (v <= _sldVideoBitrate.Maximum) _sldVideoBitrate.Value = v;
                    _updating = false;
                    UpdateEstimate();
                }
            };
            Grid.SetColumn(_txtVideoBitrate, 2);
            brTop.Children.Add(_txtVideoBitrate);
            _pnlBitrateRow.Children.Add(brTop);

            // Bitrate presets
            var brPresets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(120, 4, 0, 0) };
            foreach (int preset in new[] { 1000, 2500, 5000, 8000, 15000 })
            {
                int pVal = preset;
                var b = DarkTheme.MakeButton(pVal >= 1000 ? (pVal / 1000.0).ToString("0.#") + "M" : pVal + "k");
                b.Padding = new Thickness(7, 2, 7, 2);
                b.Margin = new Thickness(0, 0, 4, 0);
                b.Click += (s, e) => { _txtVideoBitrate.Text = pVal.ToString(); };
                brPresets.Children.Add(b);
            }
            _pnlBitrateRow.Children.Add(brPresets);
            vidPanel.Children.Add(_pnlBitrateRow);

            // CRF Row
            _pnlCrfRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6), Visibility = Visibility.Collapsed };
            _pnlCrfRow.Children.Add(new TextBlock { Text = "CRF (14=Best, 32=Small):", Foreground = DarkTheme.TextMuted, Width = 160, VerticalAlignment = VerticalAlignment.Center });
            _sldCrf = DarkTheme.MakeSlider(14, 38, 21, 1);
            _sldCrf.Width = 220;
            _sldCrf.IsSnapToTickEnabled = true;
            _sldCrf.TickFrequency = 1;
            var lblCrfVal = DarkTheme.MakeLabel("21", false, 12, true);
            lblCrfVal.Margin = new Thickness(10, 0, 0, 0);
            _sldCrf.ValueChanged += (s, e) =>
            {
                _settings.VideoCrf = (int)_sldCrf.Value;
                lblCrfVal.Text = _settings.VideoCrf.ToString();
                UpdateEstimate();
            };
            _pnlCrfRow.Children.Add(_sldCrf);
            _pnlCrfRow.Children.Add(lblCrfVal);
            vidPanel.Children.Add(_pnlCrfRow);

            // Target MB Row
            _pnlTargetRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6), Visibility = Visibility.Collapsed };
            _pnlTargetRow.Children.Add(new TextBlock { Text = "Target Max Size (MB):", Foreground = DarkTheme.TextMuted, Width = 150, VerticalAlignment = VerticalAlignment.Center });
            _txtTargetMb = DarkTheme.MakeTextBox("25");
            _txtTargetMb.Width = 70;
            _txtTargetMb.TextChanged += (s, e) =>
            {
                double mb;
                if (double.TryParse(_txtTargetMb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out mb) && mb > 0.5)
                {
                    _settings.TargetSizeMB = mb;
                    UpdateEstimate();
                }
            };
            _pnlTargetRow.Children.Add(_txtTargetMb);
            foreach (int mb in new[] { 10, 25, 50, 100 })
            {
                int mbVal = mb;
                var b = DarkTheme.MakeButton(mbVal + " MB");
                b.Padding = new Thickness(6, 2, 6, 2);
                b.Margin = new Thickness(6, 0, 0, 0);
                b.Click += (s, e) => { _txtTargetMb.Text = mbVal.ToString(); };
                _pnlTargetRow.Children.Add(b);
            }
            vidPanel.Children.Add(_pnlTargetRow);

            // Encoder, Resolution, FPS
            var advGrid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            advGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            advGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            advGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var pEnc = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            pEnc.Children.Add(DarkTheme.MakeLabel("Encoder:", true, 11));
            _cmbEncoder = DarkTheme.MakeComboBox();
            foreach (var enc in _availableEncoders) _cmbEncoder.Items.Add(enc);
            _cmbEncoder.SelectionChanged += (s, e) => ReadUiToSettings();
            pEnc.Children.Add(_cmbEncoder);
            Grid.SetColumn(pEnc, 0);

            var pRes = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            pRes.Children.Add(DarkTheme.MakeLabel("Resolution:", true, 11));
            _cmbResolution = DarkTheme.MakeComboBox();
            _cmbResolution.Items.Add("Original");
            _cmbResolution.Items.Add("1080p");
            _cmbResolution.Items.Add("720p");
            _cmbResolution.Items.Add("480p");
            _cmbResolution.SelectionChanged += (s, e) => ReadUiToSettings();
            pRes.Children.Add(_cmbResolution);
            Grid.SetColumn(pRes, 1);

            var pFps = new StackPanel();
            pFps.Children.Add(DarkTheme.MakeLabel("FPS:", true, 11));
            _cmbFps = DarkTheme.MakeComboBox();
            _cmbFps.Items.Add("Original");
            _cmbFps.Items.Add("60");
            _cmbFps.Items.Add("30");
            _cmbFps.Items.Add("24");
            _cmbFps.SelectionChanged += (s, e) => ReadUiToSettings();
            pFps.Children.Add(_cmbFps);
            Grid.SetColumn(pFps, 2);

            advGrid.Children.Add(pEnc);
            advGrid.Children.Add(pRes);
            advGrid.Children.Add(pFps);
            vidPanel.Children.Add(advGrid);

            root.Children.Add(DarkTheme.MakeCard(vidPanel));

            // 3. Audio Tracks & Bitrate
            var audPanel = new StackPanel();
            audPanel.Children.Add(DarkTheme.MakeLabel("Audio", false, 13, true));

            var audGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            audGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            audGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            audGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            audGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            audGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lAudMode = DarkTheme.MakeLabel("Tracks Mode:", true);
            Grid.SetRow(lAudMode, 0); Grid.SetColumn(lAudMode, 0);
            _cmbAudioMode = DarkTheme.MakeComboBox();
            _cmbAudioMode.Items.Add("Keep All Tracks Separately + Names");
            _cmbAudioMode.Items.Add("Mixdown All into 1 Track");
            _cmbAudioMode.SelectionChanged += (s, e) => { ReadUiToSettings(); UpdateEstimate(); };
            _cmbAudioMode.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(_cmbAudioMode, 0); Grid.SetColumn(_cmbAudioMode, 1);

            var lAudCodec = DarkTheme.MakeLabel("Audio Codec:", true);
            Grid.SetRow(lAudCodec, 1); Grid.SetColumn(lAudCodec, 0);
            _cmbAudioCodec = DarkTheme.MakeComboBox();
            _cmbAudioCodec.Items.Add("AAC (Best Compatibility)");
            _cmbAudioCodec.Items.Add("Opus (High Efficiency)");
            _cmbAudioCodec.Items.Add("MP3");
            _cmbAudioCodec.Items.Add("FLAC (Lossless - MKV)");
            _cmbAudioCodec.SelectionChanged += (s, e) => { ReadUiToSettings(); UpdateEstimate(); };
            _cmbAudioCodec.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(_cmbAudioCodec, 1); Grid.SetColumn(_cmbAudioCodec, 1);

            var lAudBr = DarkTheme.MakeLabel("Audio Bitrate (kbps):", true);
            Grid.SetRow(lAudBr, 2); Grid.SetColumn(lAudBr, 0);
            _cmbAudioBitrate = DarkTheme.MakeComboBox();
            _cmbAudioBitrate.IsEditable = true;
            foreach (var b in new[] { "64", "96", "128", "160", "192", "256", "320" })
                _cmbAudioBitrate.Items.Add(b);
            _cmbAudioBitrate.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((s, e) => { ReadUiToSettings(); UpdateEstimate(); }));
            _cmbAudioBitrate.SelectionChanged += (s, e) => { ReadUiToSettings(); UpdateEstimate(); };
            Grid.SetRow(_cmbAudioBitrate, 2); Grid.SetColumn(_cmbAudioBitrate, 1);

            audGrid.Children.Add(lAudMode); audGrid.Children.Add(_cmbAudioMode);
            audGrid.Children.Add(lAudCodec); audGrid.Children.Add(_cmbAudioCodec);
            audGrid.Children.Add(lAudBr); audGrid.Children.Add(_cmbAudioBitrate);
            audPanel.Children.Add(audGrid);

            root.Children.Add(DarkTheme.MakeCard(audPanel));

            var footer = new Border
            {
                Background = DarkTheme.BgHeader,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 8, 14, 12)
            };
            var exportControls = new StackPanel();
            footer.Child = exportControls;
            Grid.SetRow(footer, 2);
            frameGrid.Children.Add(footer);

            var range = DarkTheme.MakeLabel("Render range  " + TimeFormat.FormatFull(_settings.RenderStart) + " – " +
                TimeFormat.FormatFull(_settings.RenderEnd ?? _project.ComputeTotalOutputDuration()), true, 11);
            range.Margin = new Thickness(2, 0, 2, 3);
            exportControls.Children.Add(range);

            // Estimate and progress
            _lblEstimate = DarkTheme.MakeLabel("", false, 12, true);
            _lblEstimate.Foreground = DarkTheme.AccentLight;
            _lblEstimate.Margin = new Thickness(2, 2, 2, 8);
            exportControls.Children.Add(_lblEstimate);

            _progressBar = new ProgressBar
            {
                Height = 14,
                Minimum = 0,
                Maximum = 100,
                Background = DarkTheme.BgInput,
                Foreground = DarkTheme.Accent,
                Margin = new Thickness(0, 0, 0, 6)
            };
            exportControls.Children.Add(_progressBar);

            _lblStatus = DarkTheme.MakeLabel("Ready to export.", true, 11);
            _lblStatus.Margin = new Thickness(0, 0, 0, 12);
            exportControls.Children.Add(_lblStatus);

            var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _btnOpenFolder = DarkTheme.MakeButton("Open Folder");
            _btnOpenFolder.Visibility = Visibility.Collapsed;
            _btnOpenFolder.Margin = new Thickness(0, 0, 8, 0);
            _btnOpenFolder.Click += (s, e) =>
            {
                if (File.Exists(_settings.OutputPath))
                    Process.Start("explorer.exe", string.Format("/select,\"{0}\"", _settings.OutputPath));
            };

            _btnCancel = DarkTheme.MakeButton("Close");
            _btnCancel.Margin = new Thickness(0, 0, 8, 0);
            _btnCancel.Click += (s, e) =>
            {
                if (_exportCts != null) _exportCts.Cancel();
                else Close();
            };

            _btnStart = DarkTheme.MakeButton("Start Export", true);
            _btnStart.Width = 140;
            _btnStart.Click += async (s, e) => await StartExportAsync();

            btnBar.Children.Add(_btnOpenFolder);
            btnBar.Children.Add(_btnCancel);
            btnBar.Children.Add(_btnStart);
            exportControls.Children.Add(btnBar);

            Content = outerBorder;
        }

        private void SyncSettingsToUi()
        {
            _updating = true;
            _txtPath.Text = _settings.OutputPath;
            _cmbFormat.SelectedItem = _settings.Format.ToUpperInvariant();
            _cmbMode.SelectedIndex = _project.RequiresReencode(_settings) ? 1 : 0;
            _cmbQualityMode.SelectedIndex = 0;
            _txtVideoBitrate.Text = _settings.VideoBitrateKbps.ToString();
            _sldVideoBitrate.Value = Math.Min(_sldVideoBitrate.Maximum, Math.Max(_sldVideoBitrate.Minimum, _settings.VideoBitrateKbps));
            _cmbEncoder.SelectedIndex = 0;
            _cmbResolution.SelectedIndex = 0;
            _cmbFps.SelectedIndex = 0;
            _cmbAudioMode.SelectedIndex = 0;
            _cmbAudioCodec.SelectedIndex = 0;
            _cmbAudioBitrate.Text = _settings.AudioBitrateKbps.ToString();
            _updating = false;
        }

        private void OnFormatChanged()
        {
            if (_updating || _cmbFormat.SelectedItem == null) return;
            string fmt = _cmbFormat.SelectedItem.ToString().ToLowerInvariant();
            _settings.Format = fmt;
            string cur = _txtPath.Text.Trim();
            if (!string.IsNullOrEmpty(cur))
            {
                string dir = Path.GetDirectoryName(cur) ?? "";
                string name = Path.GetFileNameWithoutExtension(cur);
                _txtPath.Text = Path.Combine(dir, name + "." + fmt);
            }
            UpdateEstimate();
        }

        private void OnQualityModeChanged()
        {
            if (_updating) return;
            int idx = _cmbQualityMode.SelectedIndex;
            _pnlBitrateRow.Visibility = (idx == 0) ? Visibility.Visible : Visibility.Collapsed;
            _pnlCrfRow.Visibility = (idx == 1) ? Visibility.Visible : Visibility.Collapsed;
            _pnlTargetRow.Visibility = (idx == 2) ? Visibility.Visible : Visibility.Collapsed;
            _settings.VideoQualityMode = (VideoQualityMode)idx;
            UpdateEstimate();
        }

        private void ReadUiToSettings()
        {
            if (_updating) return;
            _settings.OutputPath = _txtPath.Text.Trim();
            if (_cmbFormat.SelectedItem != null) _settings.Format = _cmbFormat.SelectedItem.ToString().ToLowerInvariant();

            if (_cmbMode.SelectedIndex == 0) _settings.Mode = ExportMode.Auto;
            else if (_cmbMode.SelectedIndex == 1) _settings.Mode = ExportMode.Reencode;
            else _settings.Mode = ExportMode.LosslessCopy;

            if (_cmbEncoder.SelectedItem != null) _settings.Encoder = _cmbEncoder.SelectedItem.ToString();

            if (_cmbResolution.SelectedIndex == 1) _settings.ScaleHeight = 1080;
            else if (_cmbResolution.SelectedIndex == 2) _settings.ScaleHeight = 720;
            else if (_cmbResolution.SelectedIndex == 3) _settings.ScaleHeight = 480;
            else _settings.ScaleHeight = 0;

            if (_cmbFps.SelectedIndex == 1) _settings.TargetFps = 60;
            else if (_cmbFps.SelectedIndex == 2) _settings.TargetFps = 30;
            else if (_cmbFps.SelectedIndex == 3) _settings.TargetFps = 24;
            else _settings.TargetFps = 0;

            _settings.AudioExportMode = _cmbAudioMode.SelectedIndex == 1
                ? AudioExportMode.MixdownSingleTrack
                : AudioExportMode.KeepSeparateTracks;

            if (_cmbAudioCodec.SelectedIndex == 1) _settings.AudioCodecMode = AudioCodecMode.Opus;
            else if (_cmbAudioCodec.SelectedIndex == 2) _settings.AudioCodecMode = AudioCodecMode.MP3;
            else if (_cmbAudioCodec.SelectedIndex == 3) _settings.AudioCodecMode = AudioCodecMode.FLAC;
            else _settings.AudioCodecMode = AudioCodecMode.AAC;

            int abr;
            if (int.TryParse(_cmbAudioBitrate.Text, out abr) && abr >= 32)
            {
                _settings.AudioBitrateKbps = abr;
            }
        }

        private void UpdateEstimate()
        {
            if (_lblEstimate == null) return;
            double dur = _settings.OutputDuration(_project);
            long estBytes = FfmpegExporter.EstimateOutputBytes(_project, _settings);
            double estMb = estBytes / (1024.0 * 1024.0);
            int activeTracks = _project.Source.AudioTracks.Count(t => t.Included);
            bool fast = !_project.RequiresReencode(_settings);

            string note = fast ? "Lossless Fast Cut" : "Re-encode";
            _lblEstimate.Text = string.Format("Output: {0} | {1} Audio Track(s) | Est. Size: ~{2:0.1} MB ({3})",
                TimeFormat.FormatShort(dur),
                _settings.AudioExportMode == AudioExportMode.MixdownSingleTrack ? 1 : activeTracks,
                estMb,
                note);
        }

        private void BrowseSavePath()
        {
            string fmt = _settings.Format;
            var dlg = new SaveFileDialog
            {
                Title = "Save Exported Clip",
                FileName = Path.GetFileName(_txtPath.Text),
                InitialDirectory = Path.GetDirectoryName(_txtPath.Text),
                Filter = string.Format("{0} File (*.{1})|*.{1}|All Files (*.*)|*.*", fmt.ToUpperInvariant(), fmt)
            };
            if (dlg.ShowDialog(this) == true)
            {
                _txtPath.Text = dlg.FileName;
                _settings.OutputPath = dlg.FileName;
            }
        }

        private async Task StartExportAsync()
        {
            ReadUiToSettings();
            if (string.IsNullOrWhiteSpace(_settings.OutputPath))
            {
                MessageBox.Show(this, "Please choose an output file path.", "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.Equals(Path.GetFullPath(_settings.OutputPath), Path.GetFullPath(_project.Source.FilePath), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Output file cannot overwrite the source file directly. Please pick a different filename.", "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _btnStart.IsEnabled = false;
            _btnOpenFolder.Visibility = Visibility.Collapsed;
            _btnCancel.Content = "Cancel Export";
            _progressBar.Value = 0;
            _lblStatus.Text = "Starting FFmpeg...";

            _exportCts = new CancellationTokenSource();
            var exporter = new FfmpegExporter();
            var prog = new Progress<ExportProgress>(p =>
            {
                _progressBar.Value = p.Percent;
                _lblStatus.Text = p.StatusText;
            });

            try
            {
                await exporter.ExportAsync(_project, _settings, prog, _exportCts.Token);
                _progressBar.Value = 100;
                double finalMb = File.Exists(_settings.OutputPath) ? new FileInfo(_settings.OutputPath).Length / (1024.0 * 1024.0) : 0;
                _lblStatus.Text = string.Format("Saved successfully! ({0:0.1} MB)", finalMb);
                _lblStatus.Foreground = DarkTheme.Success;
                _btnOpenFolder.Visibility = Visibility.Visible;
            }
            catch (OperationCanceledException)
            {
                _lblStatus.Text = "Export cancelled.";
                _lblStatus.Foreground = DarkTheme.Warning;
                try { if (File.Exists(_settings.OutputPath)) File.Delete(_settings.OutputPath); } catch { }
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Export failed.";
                _lblStatus.Foreground = DarkTheme.Danger;
                MessageBox.Show(this, ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exportCts.Dispose();
                _exportCts = null;
                _btnStart.IsEnabled = true;
                _btnCancel.Content = "Close";
            }
        }
    }
}
