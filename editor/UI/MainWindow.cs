using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SoloEditor.Models;
using SoloEditor.Services;
using WfPanel = System.Windows.Forms.Panel;

namespace SoloEditor.UI
{
    public class MainWindow : Window
    {
        private readonly string _inputFilePath;
        private readonly double _initialStartSec;

        private EditorProject _project;
        private List<string> _availableEncoders = new List<string> { "libx264", "libx265" };
        private MpvIpcHost _mpv;
        private WfPanel _videoPanel;
        private WindowsFormsHost _wfHost;
        private OverlayCanvasWindow _overlayWindow;
        private TimelineControl _timeline;

        private TextBlock _lblHeaderInfo;
        private TextBlock _lblTimeDisplay;
        private Button _btnPlayPause;
        private CheckBox _chkPreviewEdits;

        // Cut & Speed UI
        private double _pendingCutIn = -1;
        private TextBlock _lblCutStatus;
        private ListBox _lstCuts;
        private Slider _sldGlobalSpeed;
        private TextBlock _lblGlobalSpeed;
        private TextBox _txtSpeedStart, _txtSpeedEnd, _txtSpeedVal;
        private ListBox _lstSpeedZones;

        // Text UI
        private ListBox _lstTexts;
        private TextBox _txtOverlayContent;
        private ComboBox _cmbTextFont;
        private Slider _sldTextSize;
        private CheckBox _chkTextBold, _chkTextItalic;
        private Button _btnTextColor, _btnOutlineColor;
        private Slider _sldOutlineSize, _sldBgOpacity;
        private TextBox _txtTextStart, _txtTextEnd;
        private bool _updatingTextUi;

        // Image UI
        private ListBox _lstImages;
        private Slider _sldImgOpacity;
        private TextBox _txtImgStart, _txtImgEnd;
        private bool _updatingImgUi;

        // Effects UI
        private ListBox _lstBlurs;
        private Slider _sldBlurStrength;
        private TextBox _txtBlurStart, _txtBlurEnd;
        private CheckBox _chkCropEnable, _chkFlipH, _chkFlipV;
        private ComboBox _cmbRotate;
        private Slider _sldBright, _sldContrast, _sldSat, _sldFadeIn, _sldFadeOut;
        private bool _updatingEffectUi;

        // Audio UI
        private StackPanel _pnlAudioTracks;
        private ComboBox _cmbMuteTrack;
        private TextBox _txtMuteStart, _txtMuteEnd;
        private ListBox _lstMutes;

        private TabControl _tabs;
        private double _lastMpvTime;
        private bool _isSeekingCutSkip;

        public MainWindow(string filePath, double startSec)
        {
            _inputFilePath = filePath;
            _initialStartSec = startSec;

            Title = "Solo Editor — Video & Multi-Track Editor";
            Width = 1280;
            Height = 820;
            MinWidth = 1020;
            MinHeight = 660;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = DarkTheme.BgWindow;

            BuildSkeletonUi();

            Loaded += async (s, e) => await InitializeAsync();
            LocationChanged += (s, e) => SyncOverlayPosition();
            SizeChanged += (s, e) => SyncOverlayPosition();
            StateChanged += (s, e) =>
            {
                if (_overlayWindow != null)
                {
                    _overlayWindow.Visibility = WindowState == WindowState.Minimized ? Visibility.Hidden : Visibility.Visible;
                    SyncOverlayPosition();
                }
            };
            Closing += (s, e) =>
            {
                if (_overlayWindow != null) { try { _overlayWindow.Close(); } catch { } }
                if (_mpv != null) { try { _mpv.Dispose(); } catch { } }
            };
            PreviewKeyDown += OnMainKeyDown;
        }

        private void BuildSkeletonUi()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(50) }); // Top bar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Preview + Sidebar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(148) }); // Bottom Timeline

            // --- TOP BAR ---
            var topBorder = new Border
            {
                Background = DarkTheme.BgPanel,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 0, 14, 0)
            };
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var badge = new Border
            {
                Background = DarkTheme.Accent,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = "SOLO EDITOR", Foreground = System.Windows.Media.Brushes.White, FontWeight = FontWeights.Bold, FontSize = 11 }
            };
            _lblHeaderInfo = DarkTheme.MakeLabel("Loading media...", false, 12);
            titleStack.Children.Add(badge);
            titleStack.Children.Add(_lblHeaderInfo);

            var topButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnReset = DarkTheme.MakeButton("Reset Edits");
            btnReset.Margin = new Thickness(0, 0, 8, 0);
            btnReset.Click += (s, e) => ResetAllEdits();

            var btnExport = DarkTheme.MakeButton("Export Video...", true);
            btnExport.Padding = new Thickness(16, 6, 16, 6);
            btnExport.Click += (s, e) => OpenExportDialog();

            topButtons.Children.Add(btnReset);
            topButtons.Children.Add(btnExport);

            Grid.SetColumn(titleStack, 0);
            Grid.SetColumn(topButtons, 1);
            topGrid.Children.Add(titleStack);
            topGrid.Children.Add(topButtons);
            topBorder.Child = topGrid;
            Grid.SetRow(topBorder, 0);
            root.Children.Add(topBorder);

            // --- CENTER AREA ---
            var centerGrid = new Grid();
            centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            centerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });
            Grid.SetRow(centerGrid, 1);

            // Left: Video preview + transport bar
            var previewGrid = new Grid { Background = System.Windows.Media.Brushes.Black };
            previewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            previewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });

            _videoPanel = new WfPanel { BackColor = System.Drawing.Color.Black, Dock = System.Windows.Forms.DockStyle.Fill };
            _wfHost = new WindowsFormsHost { Child = _videoPanel };
            _wfHost.SizeChanged += (s, e) => SyncOverlayPosition();
            Grid.SetRow(_wfHost, 0);
            previewGrid.Children.Add(_wfHost);

            var transportBar = new Border
            {
                Background = DarkTheme.BgPanel,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(10, 4, 10, 4)
            };
            var transStack = new DockPanel();

            var leftTrans = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var btnBack5 = DarkTheme.MakeButton("-5s");
            btnBack5.Margin = new Thickness(0, 0, 4, 0);
            btnBack5.Click += (s, e) => { if (_mpv != null) _mpv.SeekRelative(-5); };

            var btnFrameBack = DarkTheme.MakeButton("<|");
            btnFrameBack.Margin = new Thickness(0, 0, 4, 0);
            btnFrameBack.ToolTip = "Previous Frame";
            btnFrameBack.Click += (s, e) => { if (_mpv != null) _mpv.FrameBackStep(); };

            _btnPlayPause = DarkTheme.MakeButton("Play", true);
            _btnPlayPause.Width = 62;
            _btnPlayPause.Margin = new Thickness(0, 0, 4, 0);
            _btnPlayPause.Click += (s, e) => { if (_mpv != null) _mpv.TogglePause(); };

            var btnFrameFwd = DarkTheme.MakeButton("|>");
            btnFrameFwd.Margin = new Thickness(0, 0, 4, 0);
            btnFrameFwd.ToolTip = "Next Frame";
            btnFrameFwd.Click += (s, e) => { if (_mpv != null) _mpv.FrameStep(); };

            var btnFwd5 = DarkTheme.MakeButton("+5s");
            btnFwd5.Margin = new Thickness(0, 0, 10, 0);
            btnFwd5.Click += (s, e) => { if (_mpv != null) _mpv.SeekRelative(5); };

            _lblTimeDisplay = DarkTheme.MakeLabel("00:00.00 / 00:00.00", false, 12, true);

            leftTrans.Children.Add(btnBack5);
            leftTrans.Children.Add(btnFrameBack);
            leftTrans.Children.Add(_btnPlayPause);
            leftTrans.Children.Add(btnFrameFwd);
            leftTrans.Children.Add(btnFwd5);
            leftTrans.Children.Add(_lblTimeDisplay);

            var rightTrans = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            _chkPreviewEdits = DarkTheme.MakeCheckBox("Preview Cuts & Speed", true);
            _chkPreviewEdits.Margin = new Thickness(0, 0, 12, 0);

            var lblVol = DarkTheme.MakeLabel("Vol:", true, 11);
            lblVol.Margin = new Thickness(0, 0, 4, 0);
            var sldVol = DarkTheme.MakeSlider(0, 100, 80, 1);
            sldVol.Width = 75;
            sldVol.ValueChanged += (s, e) => { if (_mpv != null) _mpv.SetVolume(sldVol.Value); };

            rightTrans.Children.Add(_chkPreviewEdits);
            rightTrans.Children.Add(lblVol);
            rightTrans.Children.Add(sldVol);

            DockPanel.SetDock(leftTrans, Dock.Left);
            DockPanel.SetDock(rightTrans, Dock.Right);
            transStack.Children.Add(leftTrans);
            transStack.Children.Add(rightTrans);
            transportBar.Child = transStack;
            Grid.SetRow(transportBar, 1);
            previewGrid.Children.Add(transportBar);

            Grid.SetColumn(previewGrid, 0);
            centerGrid.Children.Add(previewGrid);

            // Right: Tabbed Tools Sidebar
            var sideBorder = new Border
            {
                Background = DarkTheme.BgPanel,
                BorderBrush = DarkTheme.BorderBrush,
                BorderThickness = new Thickness(1, 0, 0, 1)
            };
            _tabs = new TabControl
            {
                Background = DarkTheme.BgPanel,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(6)
            };
            _tabs.Items.Add(BuildCutSpeedTab());
            _tabs.Items.Add(BuildTextTab());
            _tabs.Items.Add(BuildImageTab());
            _tabs.Items.Add(BuildEffectsTab());
            _tabs.Items.Add(BuildAudioTab());
            sideBorder.Child = _tabs;
            Grid.SetColumn(sideBorder, 1);
            centerGrid.Children.Add(sideBorder);

            root.Children.Add(centerGrid);

            // --- BOTTOM TIMELINE + QUICK BAR ---
            var bottomGrid = new Grid { Background = DarkTheme.BgPanel };
            bottomGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            bottomGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var quickBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 4, 10, 0)
            };

            var qTrimStart = DarkTheme.MakeButton("[ Trim Start");
            qTrimStart.Margin = new Thickness(0, 0, 6, 0);
            qTrimStart.Click += (s, e) => SetTrimStart(_lastMpvTime);

            var qCutIn = DarkTheme.MakeButton("Mark Cut Start");
            qCutIn.Margin = new Thickness(0, 0, 4, 0);
            qCutIn.Click += (s, e) => MarkCutIn(_lastMpvTime);

            var qCutOut = DarkTheme.MakeButton("Cut End (Delete Middle)", false, true);
            qCutOut.Margin = new Thickness(0, 0, 6, 0);
            qCutOut.Click += (s, e) => MarkCutOutAndAdd(_lastMpvTime);

            var qTrimEnd = DarkTheme.MakeButton("Trim End ]");
            qTrimEnd.Margin = new Thickness(0, 0, 12, 0);
            qTrimEnd.Click += (s, e) => SetTrimEnd(_lastMpvTime);

            var qAddText = DarkTheme.MakeButton("+ Text");
            qAddText.Margin = new Thickness(0, 0, 4, 0);
            qAddText.Click += (s, e) => { _tabs.SelectedIndex = 1; AddNewTextOverlay(); };

            var qAddImg = DarkTheme.MakeButton("+ Image");
            qAddImg.Margin = new Thickness(0, 0, 4, 0);
            qAddImg.Click += (s, e) => { _tabs.SelectedIndex = 2; AddNewImageOverlay(); };

            var qAddBlur = DarkTheme.MakeButton("+ Blur");
            qAddBlur.Margin = new Thickness(0, 0, 10, 0);
            qAddBlur.Click += (s, e) => { _tabs.SelectedIndex = 3; AddNewBlurBox(); };

            _lblCutStatus = DarkTheme.MakeLabel("", true, 11);

            quickBar.Children.Add(qTrimStart);
            quickBar.Children.Add(qCutIn);
            quickBar.Children.Add(qCutOut);
            quickBar.Children.Add(qTrimEnd);
            quickBar.Children.Add(qAddText);
            quickBar.Children.Add(qAddImg);
            quickBar.Children.Add(qAddBlur);
            quickBar.Children.Add(_lblCutStatus);
            Grid.SetRow(quickBar, 0);
            bottomGrid.Children.Add(quickBar);

            _timeline = new TimelineControl();
            _timeline.SeekRequested += t =>
            {
                if (_mpv != null) _mpv.SeekAbsolute(t);
                _lastMpvTime = t;
                _timeline.UpdateTime(t);
                if (_overlayWindow != null) _overlayWindow.RefreshOverlays(_project, t);
            };
            _timeline.TrimChanged += () => RefreshTimeLabel();
            Grid.SetRow(_timeline, 1);
            bottomGrid.Children.Add(_timeline);

            Grid.SetRow(bottomGrid, 2);
            root.Children.Add(bottomGrid);

            Content = root;
        }

        private TabItem MakeTab(string header, UIElement content)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(6),
                Content = content
            };
            return new TabItem { Header = header, Content = scroll };
        }

        private TabItem BuildCutSpeedTab()
        {
            var sp = new StackPanel();

            // Cuts section
            var cutBox = new StackPanel();
            cutBox.Children.Add(DarkTheme.MakeLabel("Cut / Delete Segments (Middle, Start, End)", false, 12, true));
            var cutInfo = DarkTheme.MakeLabel("Use 'Mark Cut Start' then 'Cut End' to remove any middle section.", true, 11);
            cutInfo.TextWrapping = TextWrapping.Wrap;
            cutInfo.Margin = new Thickness(0, 3, 0, 6);
            cutBox.Children.Add(cutInfo);

            _lstCuts = new ListBox { Height = 100, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush };
            cutBox.Children.Add(_lstCuts);

            var btnDelCut = DarkTheme.MakeButton("Remove Selected Cut", false, true);
            btnDelCut.Margin = new Thickness(0, 6, 0, 0);
            btnDelCut.Click += (s, e) =>
            {
                int idx = _lstCuts.SelectedIndex;
                if (idx >= 0 && idx < _project.Cuts.Count)
                {
                    _project.Cuts.RemoveAt(idx);
                    RefreshAllLists();
                }
            };
            cutBox.Children.Add(btnDelCut);
            sp.Children.Add(DarkTheme.MakeCard(cutBox));

            // Global Speed
            var spdBox = new StackPanel();
            spdBox.Children.Add(DarkTheme.MakeLabel("Global Clip Speed", false, 12, true));
            var spdRow = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            spdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            spdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });

            _sldGlobalSpeed = DarkTheme.MakeSlider(0.25, 4.0, 1.0, 0.05);
            _lblGlobalSpeed = DarkTheme.MakeLabel("1.00x", false, 12, true);
            _sldGlobalSpeed.ValueChanged += (s, e) =>
            {
                if (_project == null) return;
                double v = Math.Round(_sldGlobalSpeed.Value * 20.0) / 20.0;
                _project.GlobalSpeed = v;
                _lblGlobalSpeed.Text = string.Format("{0:0.00}x", v);
                if (_mpv != null && _chkPreviewEdits.IsChecked == true) _mpv.SetSpeed(v);
                RefreshTimeLabel();
            };
            Grid.SetColumn(_sldGlobalSpeed, 0);
            Grid.SetColumn(_lblGlobalSpeed, 1);
            spdRow.Children.Add(_sldGlobalSpeed);
            spdRow.Children.Add(_lblGlobalSpeed);
            spdBox.Children.Add(spdRow);

            var presets = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (double pv in new[] { 0.5, 1.0, 1.5, 2.0, 3.0 })
            {
                double val = pv;
                var b = DarkTheme.MakeButton(val + "x");
                b.Margin = new Thickness(0, 0, 4, 0);
                b.Click += (s, e) => { _sldGlobalSpeed.Value = val; };
                presets.Children.Add(b);
            }
            spdBox.Children.Add(presets);
            sp.Children.Add(DarkTheme.MakeCard(spdBox));

            // Speed Zones
            var szBox = new StackPanel();
            szBox.Children.Add(DarkTheme.MakeLabel("Speed Zones (Partial Speed-Up / Slow-Mo)", false, 12, true));
            var szGrid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            szGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            szGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            szGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _txtSpeedStart = DarkTheme.MakeTextBox("0");
            _txtSpeedEnd = DarkTheme.MakeTextBox("5");
            _txtSpeedVal = DarkTheme.MakeTextBox("2.0");

            var p1 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            p1.Children.Add(DarkTheme.MakeLabel("Start (s)", true, 10)); p1.Children.Add(_txtSpeedStart);
            var p2 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            p2.Children.Add(DarkTheme.MakeLabel("End (s)", true, 10)); p2.Children.Add(_txtSpeedEnd);
            var p3 = new StackPanel();
            p3.Children.Add(DarkTheme.MakeLabel("Speed (x)", true, 10)); p3.Children.Add(_txtSpeedVal);
            Grid.SetColumn(p1, 0); Grid.SetColumn(p2, 1); Grid.SetColumn(p3, 2);
            szGrid.Children.Add(p1); szGrid.Children.Add(p2); szGrid.Children.Add(p3);
            szBox.Children.Add(szGrid);

            var szBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var btnUseNowS = DarkTheme.MakeButton("From Now");
            btnUseNowS.Margin = new Thickness(0, 0, 4, 0);
            btnUseNowS.Click += (s, e) => { _txtSpeedStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var btnUseNowE = DarkTheme.MakeButton("To Now");
            btnUseNowE.Margin = new Thickness(0, 0, 4, 0);
            btnUseNowE.Click += (s, e) => { _txtSpeedEnd.Text = TimeFormat.Invariant(_lastMpvTime); };
            var btnAddSz = DarkTheme.MakeButton("+ Add Zone", true);
            btnAddSz.Click += (s, e) =>
            {
                double st, en, spv;
                if (double.TryParse(_txtSpeedStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out st) &&
                    double.TryParse(_txtSpeedEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out en) &&
                    double.TryParse(_txtSpeedVal.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out spv) &&
                    en > st + 0.05 && spv >= 0.25 && spv <= 4.0)
                {
                    _project.SpeedZones.Add(new SpeedSegment { StartSec = st, EndSec = en, Speed = spv });
                    RefreshAllLists();
                }
            };
            szBtns.Children.Add(btnUseNowS); szBtns.Children.Add(btnUseNowE); szBtns.Children.Add(btnAddSz);
            szBox.Children.Add(szBtns);

            _lstSpeedZones = new ListBox { Height = 85, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush };
            szBox.Children.Add(_lstSpeedZones);
            var btnDelSz = DarkTheme.MakeButton("Remove Selected Zone", false, true);
            btnDelSz.Margin = new Thickness(0, 6, 0, 0);
            btnDelSz.Click += (s, e) =>
            {
                int idx = _lstSpeedZones.SelectedIndex;
                if (idx >= 0 && idx < _project.SpeedZones.Count) { _project.SpeedZones.RemoveAt(idx); RefreshAllLists(); }
            };
            szBox.Children.Add(btnDelSz);
            sp.Children.Add(DarkTheme.MakeCard(szBox));

            return MakeTab("Cut / Speed", sp);
        }

        private TabItem BuildTextTab()
        {
            var sp = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnAdd = DarkTheme.MakeButton("+ Add Text Overlay", true);
            btnAdd.Margin = new Thickness(0, 0, 6, 0);
            btnAdd.Click += (s, e) => AddNewTextOverlay();
            var btnDel = DarkTheme.MakeButton("Delete", false, true);
            btnDel.Click += (s, e) =>
            {
                int idx = _lstTexts.SelectedIndex;
                if (idx >= 0 && idx < _project.Texts.Count)
                {
                    _project.Texts.RemoveAt(idx);
                    RefreshAllLists();
                }
            };
            top.Children.Add(btnAdd); top.Children.Add(btnDel);
            sp.Children.Add(top);

            _lstTexts = new ListBox { Height = 80, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 8) };
            _lstTexts.SelectionChanged += (s, e) => LoadSelectedTextToForm();
            sp.Children.Add(_lstTexts);

            var form = new StackPanel();
            form.Children.Add(DarkTheme.MakeLabel("Text Content (Arabic / English / Emoji):", true, 11));
            _txtOverlayContent = DarkTheme.MakeTextBox("", true);
            _txtOverlayContent.Height = 58;
            _txtOverlayContent.Margin = new Thickness(0, 2, 0, 8);
            _txtOverlayContent.TextChanged += (s, e) => SaveFormToSelectedText();
            form.Children.Add(_txtOverlayContent);

            form.Children.Add(DarkTheme.MakeLabel("Font:", true, 11));
            _cmbTextFont = DarkTheme.MakeComboBox();
            foreach (var ff in Fonts.SystemFontFamilies.OrderBy(f => f.Source))
                _cmbTextFont.Items.Add(ff.Source);
            _cmbTextFont.SelectedItem = "Segoe UI";
            _cmbTextFont.SelectionChanged += (s, e) => SaveFormToSelectedText();
            _cmbTextFont.Margin = new Thickness(0, 2, 0, 8);
            form.Children.Add(_cmbTextFont);

            form.Children.Add(DarkTheme.MakeLabel("Font Size:", true, 11));
            _sldTextSize = DarkTheme.MakeSlider(16, 140, 48, 2);
            _sldTextSize.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldTextSize.Margin = new Thickness(0, 2, 0, 8);
            form.Children.Add(_sldTextSize);

            var styleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _chkTextBold = DarkTheme.MakeCheckBox("Bold", true);
            _chkTextBold.Margin = new Thickness(0, 0, 12, 0);
            _chkTextBold.Checked += (s, e) => SaveFormToSelectedText();
            _chkTextBold.Unchecked += (s, e) => SaveFormToSelectedText();

            _chkTextItalic = DarkTheme.MakeCheckBox("Italic", false);
            _chkTextItalic.Margin = new Thickness(0, 0, 12, 0);
            _chkTextItalic.Checked += (s, e) => SaveFormToSelectedText();
            _chkTextItalic.Unchecked += (s, e) => SaveFormToSelectedText();

            _btnTextColor = DarkTheme.MakeButton("Text Color");
            _btnTextColor.Margin = new Thickness(0, 0, 6, 0);
            _btnTextColor.Click += (s, e) => PickColorForText(false);

            _btnOutlineColor = DarkTheme.MakeButton("Outline");
            _btnOutlineColor.Click += (s, e) => PickColorForText(true);

            styleRow.Children.Add(_chkTextBold);
            styleRow.Children.Add(_chkTextItalic);
            styleRow.Children.Add(_btnTextColor);
            styleRow.Children.Add(_btnOutlineColor);
            form.Children.Add(styleRow);

            form.Children.Add(DarkTheme.MakeLabel("Outline Width:", true, 11));
            _sldOutlineSize = DarkTheme.MakeSlider(0, 10, 3, 0.5);
            _sldOutlineSize.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldOutlineSize.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldOutlineSize);

            form.Children.Add(DarkTheme.MakeLabel("Background Box Opacity:", true, 11));
            _sldBgOpacity = DarkTheme.MakeSlider(0, 1, 0, 0.05);
            _sldBgOpacity.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldBgOpacity.Margin = new Thickness(0, 2, 0, 8);
            form.Children.Add(_sldBgOpacity);

            // Time range
            var timeRow = new Grid();
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtTextStart = DarkTheme.MakeTextBox("0");
            _txtTextEnd = DarkTheme.MakeTextBox("5");
            _txtTextStart.TextChanged += (s, e) => SaveFormToSelectedText();
            _txtTextEnd.TextChanged += (s, e) => SaveFormToSelectedText();

            var tp1 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            tp1.Children.Add(DarkTheme.MakeLabel("Start (sec):", true, 10)); tp1.Children.Add(_txtTextStart);
            var tp2 = new StackPanel();
            tp2.Children.Add(DarkTheme.MakeLabel("End (sec):", true, 10)); tp2.Children.Add(_txtTextEnd);
            Grid.SetColumn(tp1, 0); Grid.SetColumn(tp2, 1);
            timeRow.Children.Add(tp1); timeRow.Children.Add(tp2);
            form.Children.Add(timeRow);

            var tBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var bSt = DarkTheme.MakeButton("Start = Now");
            bSt.Margin = new Thickness(0, 0, 4, 0);
            bSt.Click += (s, e) => { _txtTextStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bEn = DarkTheme.MakeButton("End = Now");
            bEn.Margin = new Thickness(0, 0, 4, 0);
            bEn.Click += (s, e) => { _txtTextEnd.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bFull = DarkTheme.MakeButton("Full Clip");
            bFull.Click += (s, e) => { _txtTextStart.Text = "0"; _txtTextEnd.Text = TimeFormat.Invariant(_project.Source.DurationSec); };
            tBtns.Children.Add(bSt); tBtns.Children.Add(bEn); tBtns.Children.Add(bFull);
            form.Children.Add(tBtns);

            sp.Children.Add(DarkTheme.MakeCard(form));
            return MakeTab("Text", sp);
        }

        private TabItem BuildImageTab()
        {
            var sp = new StackPanel();
            var info = DarkTheme.MakeLabel("Add PNG/JPG images, drag to position & use corner dot on video to resize!", true, 11);
            info.TextWrapping = TextWrapping.Wrap;
            info.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(info);

            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnAdd = DarkTheme.MakeButton("+ Add Image...", true);
            btnAdd.Margin = new Thickness(0, 0, 6, 0);
            btnAdd.Click += (s, e) => AddNewImageOverlay();
            var btnDel = DarkTheme.MakeButton("Delete", false, true);
            btnDel.Click += (s, e) =>
            {
                int idx = _lstImages.SelectedIndex;
                if (idx >= 0 && idx < _project.Images.Count)
                {
                    _project.Images.RemoveAt(idx);
                    RefreshAllLists();
                }
            };
            top.Children.Add(btnAdd); top.Children.Add(btnDel);
            sp.Children.Add(top);

            _lstImages = new ListBox { Height = 90, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 8) };
            _lstImages.SelectionChanged += (s, e) => LoadSelectedImageToForm();
            sp.Children.Add(_lstImages);

            var form = new StackPanel();
            form.Children.Add(DarkTheme.MakeLabel("Image Opacity:", true, 11));
            _sldImgOpacity = DarkTheme.MakeSlider(0.1, 1.0, 1.0, 0.05);
            _sldImgOpacity.ValueChanged += (s, e) => SaveFormToSelectedImage();
            _sldImgOpacity.Margin = new Thickness(0, 2, 0, 8);
            form.Children.Add(_sldImgOpacity);

            var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnShrink = DarkTheme.MakeButton("Size -");
            btnShrink.Margin = new Thickness(0, 0, 4, 0);
            btnShrink.Click += (s, e) => ResizeSelectedImage(0.85);
            var btnGrow = DarkTheme.MakeButton("Size +");
            btnGrow.Margin = new Thickness(0, 0, 4, 0);
            btnGrow.Click += (s, e) => ResizeSelectedImage(1.15);
            sizeRow.Children.Add(btnShrink); sizeRow.Children.Add(btnGrow);
            form.Children.Add(sizeRow);

            var timeRow = new Grid();
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtImgStart = DarkTheme.MakeTextBox("0");
            _txtImgEnd = DarkTheme.MakeTextBox("5");
            _txtImgStart.TextChanged += (s, e) => SaveFormToSelectedImage();
            _txtImgEnd.TextChanged += (s, e) => SaveFormToSelectedImage();
            var tp1 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            tp1.Children.Add(DarkTheme.MakeLabel("Start (sec):", true, 10)); tp1.Children.Add(_txtImgStart);
            var tp2 = new StackPanel();
            tp2.Children.Add(DarkTheme.MakeLabel("End (sec):", true, 10)); tp2.Children.Add(_txtImgEnd);
            Grid.SetColumn(tp1, 0); Grid.SetColumn(tp2, 1);
            timeRow.Children.Add(tp1); timeRow.Children.Add(tp2);
            form.Children.Add(timeRow);

            var tBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var bSt = DarkTheme.MakeButton("Start = Now");
            bSt.Margin = new Thickness(0, 0, 4, 0);
            bSt.Click += (s, e) => { _txtImgStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bEn = DarkTheme.MakeButton("End = Now");
            bEn.Margin = new Thickness(0, 0, 4, 0);
            bEn.Click += (s, e) => { _txtImgEnd.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bFull = DarkTheme.MakeButton("Full Clip");
            bFull.Click += (s, e) => { _txtImgStart.Text = "0"; _txtImgEnd.Text = TimeFormat.Invariant(_project.Source.DurationSec); };
            tBtns.Children.Add(bSt); tBtns.Children.Add(bEn); tBtns.Children.Add(bFull);
            form.Children.Add(tBtns);

            sp.Children.Add(DarkTheme.MakeCard(form));
            return MakeTab("Images", sp);
        }

        private TabItem BuildEffectsTab()
        {
            var sp = new StackPanel();

            // Blur Boxes
            var blurCard = new StackPanel();
            blurCard.Children.Add(DarkTheme.MakeLabel("Blur / Censor Boxes", false, 12, true));
            var bTop = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            var btnAddBlur = DarkTheme.MakeButton("+ Add Blur Box", true);
            btnAddBlur.Margin = new Thickness(0, 0, 6, 0);
            btnAddBlur.Click += (s, e) => AddNewBlurBox();
            var btnDelBlur = DarkTheme.MakeButton("Delete", false, true);
            btnDelBlur.Click += (s, e) =>
            {
                int idx = _lstBlurs.SelectedIndex;
                if (idx >= 0 && idx < _project.Blurs.Count) { _project.Blurs.RemoveAt(idx); RefreshAllLists(); }
            };
            bTop.Children.Add(btnAddBlur); bTop.Children.Add(btnDelBlur);
            blurCard.Children.Add(bTop);

            _lstBlurs = new ListBox { Height = 65, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 6) };
            _lstBlurs.SelectionChanged += (s, e) => LoadSelectedBlurToForm();
            blurCard.Children.Add(_lstBlurs);

            blurCard.Children.Add(DarkTheme.MakeLabel("Blur Strength:", true, 11));
            _sldBlurStrength = DarkTheme.MakeSlider(4, 45, 18, 1);
            _sldBlurStrength.ValueChanged += (s, e) => SaveFormToSelectedBlur();
            blurCard.Children.Add(_sldBlurStrength);

            var btRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            btRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtBlurStart = DarkTheme.MakeTextBox("0");
            _txtBlurEnd = DarkTheme.MakeTextBox("5");
            _txtBlurStart.TextChanged += (s, e) => SaveFormToSelectedBlur();
            _txtBlurEnd.TextChanged += (s, e) => SaveFormToSelectedBlur();
            var bp1 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            bp1.Children.Add(DarkTheme.MakeLabel("Start (s):", true, 10)); bp1.Children.Add(_txtBlurStart);
            var bp2 = new StackPanel();
            bp2.Children.Add(DarkTheme.MakeLabel("End (s):", true, 10)); bp2.Children.Add(_txtBlurEnd);
            Grid.SetColumn(bp1, 0); Grid.SetColumn(bp2, 1);
            btRow.Children.Add(bp1); btRow.Children.Add(bp2);
            blurCard.Children.Add(btRow);
            sp.Children.Add(DarkTheme.MakeCard(blurCard));

            // Crop & Orientation
            var cropCard = new StackPanel();
            cropCard.Children.Add(DarkTheme.MakeLabel("Crop, Rotate & Flip", false, 12, true));
            _chkCropEnable = DarkTheme.MakeCheckBox("Enable Visual Crop Box", false);
            _chkCropEnable.Margin = new Thickness(0, 6, 0, 6);
            _chkCropEnable.Checked += (s, e) => { _project.Crop.Enabled = true; RefreshOverlayNow(); };
            _chkCropEnable.Unchecked += (s, e) => { _project.Crop.Enabled = false; RefreshOverlayNow(); };
            cropCard.Children.Add(_chkCropEnable);

            var cropPresets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            AddAspectButton(cropPresets, "16:9", 16.0 / 9.0);
            AddAspectButton(cropPresets, "9:16 (Vertical)", 9.0 / 16.0);
            AddAspectButton(cropPresets, "1:1", 1.0);
            AddAspectButton(cropPresets, "4:3", 4.0 / 3.0);
            cropCard.Children.Add(cropPresets);

            var rotRow = new StackPanel { Orientation = Orientation.Horizontal };
            rotRow.Children.Add(DarkTheme.MakeLabel("Rotate:", true, 11));
            _cmbRotate = DarkTheme.MakeComboBox();
            _cmbRotate.Width = 75;
            _cmbRotate.Margin = new Thickness(6, 0, 10, 0);
            foreach (var r in new[] { "0°", "90°", "180°", "270°" }) _cmbRotate.Items.Add(r);
            _cmbRotate.SelectedIndex = 0;
            _cmbRotate.SelectionChanged += (s, e) => { _project.Crop.RotationDeg = _cmbRotate.SelectedIndex * 90; };
            _chkFlipH = DarkTheme.MakeCheckBox("Flip H", false);
            _chkFlipH.Margin = new Thickness(0, 0, 8, 0);
            _chkFlipH.Checked += (s, e) => _project.Crop.FlipH = true;
            _chkFlipH.Unchecked += (s, e) => _project.Crop.FlipH = false;
            _chkFlipV = DarkTheme.MakeCheckBox("Flip V", false);
            _chkFlipV.Checked += (s, e) => _project.Crop.FlipV = true;
            _chkFlipV.Unchecked += (s, e) => _project.Crop.FlipV = false;
            rotRow.Children.Add(_cmbRotate); rotRow.Children.Add(_chkFlipH); rotRow.Children.Add(_chkFlipV);
            cropCard.Children.Add(rotRow);
            sp.Children.Add(DarkTheme.MakeCard(cropCard));

            // Color & Fade
            var colCard = new StackPanel();
            colCard.Children.Add(DarkTheme.MakeLabel("Color & Fade In / Out", false, 12, true));
            _sldBright = DarkTheme.MakeSlider(-0.4, 0.4, 0, 0.02);
            _sldContrast = DarkTheme.MakeSlider(0.5, 2.0, 1.0, 0.05);
            _sldSat = DarkTheme.MakeSlider(0.0, 2.5, 1.0, 0.05);
            _sldFadeIn = DarkTheme.MakeSlider(0, 5, 0, 0.25);
            _sldFadeOut = DarkTheme.MakeSlider(0, 5, 0, 0.25);

            _sldBright.ValueChanged += (s, e) => { _project.Color.Brightness = _sldBright.Value; };
            _sldContrast.ValueChanged += (s, e) => { _project.Color.Contrast = _sldContrast.Value; };
            _sldSat.ValueChanged += (s, e) => { _project.Color.Saturation = _sldSat.Value; };
            _sldFadeIn.ValueChanged += (s, e) => { _project.Color.FadeInSec = _sldFadeIn.Value; };
            _sldFadeOut.ValueChanged += (s, e) => { _project.Color.FadeOutSec = _sldFadeOut.Value; };

            colCard.Children.Add(DarkTheme.MakeLabel("Brightness:", true, 11)); colCard.Children.Add(_sldBright);
            colCard.Children.Add(DarkTheme.MakeLabel("Contrast:", true, 11)); colCard.Children.Add(_sldContrast);
            colCard.Children.Add(DarkTheme.MakeLabel("Saturation:", true, 11)); colCard.Children.Add(_sldSat);
            colCard.Children.Add(DarkTheme.MakeLabel("Fade In (sec):", true, 11)); colCard.Children.Add(_sldFadeIn);
            colCard.Children.Add(DarkTheme.MakeLabel("Fade Out (sec):", true, 11)); colCard.Children.Add(_sldFadeOut);

            var btnResetCol = DarkTheme.MakeButton("Reset Colors & Fades");
            btnResetCol.Margin = new Thickness(0, 6, 0, 0);
            btnResetCol.Click += (s, e) =>
            {
                _sldBright.Value = 0; _sldContrast.Value = 1.0; _sldSat.Value = 1.0;
                _sldFadeIn.Value = 0; _sldFadeOut.Value = 0;
            };
            colCard.Children.Add(btnResetCol);
            sp.Children.Add(DarkTheme.MakeCard(colCard));

            return MakeTab("Effects / Crop", sp);
        }

        private TabItem BuildAudioTab()
        {
            var sp = new StackPanel();
            var info = DarkTheme.MakeLabel("All checked tracks and their exact names are preserved on export:", true, 11);
            info.TextWrapping = TextWrapping.Wrap;
            info.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(info);

            _pnlAudioTracks = new StackPanel();
            sp.Children.Add(_pnlAudioTracks);

            // Segment Mute tool
            var muteCard = new StackPanel();
            muteCard.Children.Add(DarkTheme.MakeLabel("Mute Specific Time Range", false, 12, true));
            _cmbMuteTrack = DarkTheme.MakeComboBox();
            _cmbMuteTrack.Margin = new Thickness(0, 6, 0, 6);
            muteCard.Children.Add(_cmbMuteTrack);

            var mGrid = new Grid();
            mGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtMuteStart = DarkTheme.MakeTextBox("0");
            _txtMuteEnd = DarkTheme.MakeTextBox("5");
            var mp1 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            mp1.Children.Add(DarkTheme.MakeLabel("Start (s):", true, 10)); mp1.Children.Add(_txtMuteStart);
            var mp2 = new StackPanel();
            mp2.Children.Add(DarkTheme.MakeLabel("End (s):", true, 10)); mp2.Children.Add(_txtMuteEnd);
            Grid.SetColumn(mp1, 0); Grid.SetColumn(mp2, 1);
            mGrid.Children.Add(mp1); mGrid.Children.Add(mp2);
            muteCard.Children.Add(mGrid);

            var mBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            var bM1 = DarkTheme.MakeButton("From Now");
            bM1.Margin = new Thickness(0, 0, 4, 0);
            bM1.Click += (s, e) => { _txtMuteStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bM2 = DarkTheme.MakeButton("To Now");
            bM2.Margin = new Thickness(0, 0, 4, 0);
            bM2.Click += (s, e) => { _txtMuteEnd.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bAddMute = DarkTheme.MakeButton("+ Mute Range", true);
            bAddMute.Click += (s, e) =>
            {
                double st, en;
                if (double.TryParse(_txtMuteStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out st) &&
                    double.TryParse(_txtMuteEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out en) &&
                    en > st + 0.05)
                {
                    int selIdx = _cmbMuteTrack.SelectedIndex;
                    int targetTrack = selIdx <= 0 ? -1 : _project.Source.AudioTracks[selIdx - 1].AudioOrderIndex;
                    string label = selIdx <= 0 ? "All Tracks" : (_project.Source.AudioTracks[selIdx - 1].Title ?? ("Track " + selIdx));
                    _project.AudioMutes.Add(new AudioMuteRange
                    {
                        TargetTrackIndex = targetTrack,
                        TrackLabel = label,
                        StartSec = st,
                        EndSec = en
                    });
                    RefreshAllLists();
                }
            };
            mBtns.Children.Add(bM1); mBtns.Children.Add(bM2); mBtns.Children.Add(bAddMute);
            muteCard.Children.Add(mBtns);

            _lstMutes = new ListBox { Height = 75, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush };
            muteCard.Children.Add(_lstMutes);
            var btnDelMute = DarkTheme.MakeButton("Remove Mute Range", false, true);
            btnDelMute.Margin = new Thickness(0, 6, 0, 0);
            btnDelMute.Click += (s, e) =>
            {
                int idx = _lstMutes.SelectedIndex;
                if (idx >= 0 && idx < _project.AudioMutes.Count) { _project.AudioMutes.RemoveAt(idx); RefreshAllLists(); }
            };
            muteCard.Children.Add(btnDelMute);
            sp.Children.Add(DarkTheme.MakeCard(muteCard));

            return MakeTab("Audio Tracks", sp);
        }

        private void AddAspectButton(StackPanel parent, string label, double targetAspect)
        {
            var b = DarkTheme.MakeButton(label);
            b.Padding = new Thickness(6, 2, 6, 2);
            b.Margin = new Thickness(0, 0, 4, 0);
            b.Click += (s, e) =>
            {
                if (_project == null) return;
                _chkCropEnable.IsChecked = true;
                double srcAspect = (double)_project.Source.Width / Math.Max(1, _project.Source.Height);
                double wNorm, hNorm;
                if (targetAspect < srcAspect)
                {
                    hNorm = 0.9;
                    wNorm = hNorm * (targetAspect / srcAspect);
                }
                else
                {
                    wNorm = 0.9;
                    hNorm = wNorm * (srcAspect / targetAspect);
                }
                _project.Crop.WidthNorm = Math.Min(1.0, wNorm);
                _project.Crop.HeightNorm = Math.Min(1.0, hNorm);
                _project.Crop.XNorm = (1.0 - _project.Crop.WidthNorm) / 2.0;
                _project.Crop.YNorm = (1.0 - _project.Crop.HeightNorm) / 2.0;
                RefreshOverlayNow();
            };
            parent.Children.Add(b);
        }

        private async Task InitializeAsync()
        {
            try
            {
                MediaInfo info = await Task.Run(() => MediaProbeService.Probe(_inputFilePath));
                _project = new EditorProject(info);
                _timeline.SetProject(_project);

                _lblHeaderInfo.Text = string.Format("{0}  •  {1}x{2}  •  {3:0.#} fps  •  Video ~{4} kbps  •  {5} Audio Track(s)",
                    Path.GetFileName(_inputFilePath),
                    info.Width, info.Height, info.Fps,
                    info.VideoBitrateKbps,
                    info.AudioTracks.Count);

                PopulateAudioTracksUi();

                // Setup Overlay Window
                _overlayWindow = new OverlayCanvasWindow { Owner = this };
                _overlayWindow.BackgroundClicked += () => { if (_mpv != null) _mpv.TogglePause(); };
                _overlayWindow.OverlayModified += () => { RefreshAllLists(); };
                _overlayWindow.ItemSelected += id => OnOverlayItemSelected(id);
                _overlayWindow.Show();
                SyncOverlayPosition();

                // Start embedded mpv
                _mpv = new MpvIpcHost();
                _mpv.TimeChanged += t => Dispatcher.BeginInvoke(new Action(() => OnMpvTimeChanged(t)));
                _mpv.PauseChanged += p => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _btnPlayPause.Content = p ? "Play" : "Pause";
                }));

                await _mpv.StartAsync(_videoPanel.Handle, _inputFilePath, _initialStartSec);
                _mpv.SetVolume(80);
                _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);

                _lastMpvTime = _initialStartSec;
                RefreshTimeLabel();

                // Detect GPU hardware encoders in background
                Task.Run(() =>
                {
                    var encs = MediaProbeService.DetectAvailableH264Encoders();
                    Dispatcher.BeginInvoke(new Action(() => { _availableEncoders = encs; }));
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to initialize editor:\n" + ex.Message, "Solo Editor Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PopulateAudioTracksUi()
        {
            _pnlAudioTracks.Children.Clear();
            _cmbMuteTrack.Items.Clear();
            _cmbMuteTrack.Items.Add("All Audio Tracks");

            foreach (var track in _project.Source.AudioTracks)
            {
                var tr = track;
                _cmbMuteTrack.Items.Add(tr.DisplayName);

                var card = new StackPanel();
                var topRow = new Grid();
                topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var chk = DarkTheme.MakeCheckBox("", tr.Included);
                chk.Checked += (s, e) => { tr.Included = true; if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks); };
                chk.Unchecked += (s, e) => { tr.Included = false; if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks); };
                Grid.SetColumn(chk, 0);

                var txtName = DarkTheme.MakeTextBox(string.IsNullOrWhiteSpace(tr.Title) ? ("Track " + (tr.AudioOrderIndex + 1)) : tr.Title);
                txtName.ToolTip = "Audio Track Name (preserved in exported file)";
                txtName.TextChanged += (s, e) => { tr.Title = txtName.Text; };
                Grid.SetColumn(txtName, 1);
                topRow.Children.Add(chk); topRow.Children.Add(txtName);
                card.Children.Add(topRow);

                var metaRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
                metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

                string codecStr = string.Format("{0} {1}k", (tr.Codec ?? "").ToUpperInvariant(), tr.BitrateKbps);
                metaRow.Children.Add(DarkTheme.MakeLabel(codecStr, true, 10));

                var sldVol = DarkTheme.MakeSlider(0, 2.0, tr.Volume, 0.05);
                var lblPct = DarkTheme.MakeLabel(string.Format("{0}%", (int)(tr.Volume * 100)), false, 11);
                sldVol.ValueChanged += (s, e) =>
                {
                    tr.Volume = sldVol.Value;
                    lblPct.Text = string.Format("{0}%", (int)(tr.Volume * 100));
                    if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);
                };
                Grid.SetColumn(sldVol, 1);
                Grid.SetColumn(lblPct, 2);
                metaRow.Children.Add(sldVol); metaRow.Children.Add(lblPct);
                card.Children.Add(metaRow);

                _pnlAudioTracks.Children.Add(DarkTheme.MakeCard(card));
            }
            _cmbMuteTrack.SelectedIndex = 0;
        }

        private void SyncOverlayPosition()
        {
            if (_overlayWindow == null || _wfHost == null || PresentationSource.FromVisual(_wfHost) == null) return;
            try
            {
                System.Windows.Point pt = _wfHost.PointToScreen(new System.Windows.Point(0, 0));
                var source = PresentationSource.FromVisual(this);
                double dpiX = source != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
                double dpiY = source != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;
                _overlayWindow.SyncPosition(new System.Windows.Point(pt.X / dpiX, pt.Y / dpiY), _wfHost.ActualWidth, _wfHost.ActualHeight);
            }
            catch { }
        }

        private void RefreshOverlayNow()
        {
            if (_overlayWindow != null) _overlayWindow.RefreshOverlays(_project, _lastMpvTime);
        }

        private void OnMpvTimeChanged(double t)
        {
            _lastMpvTime = t;
            _timeline.UpdateTime(t);
            RefreshTimeLabel();
            RefreshOverlayNow();

            if (_project == null || _mpv == null || _chkPreviewEdits.IsChecked != true || _mpv.IsPaused || _isSeekingCutSkip)
                return;

            // Live skip trimmed bounds and cut segments during preview playback
            if (t < _project.TrimStartSec - 0.05)
            {
                JumpPreview(_project.TrimStartSec);
                return;
            }
            if (t >= _project.TrimEndSec - 0.05)
            {
                _mpv.Pause();
                JumpPreview(_project.TrimStartSec);
                return;
            }
            foreach (var cut in _project.Cuts)
            {
                if (t >= cut.StartSec && t < cut.EndSec - 0.05)
                {
                    JumpPreview(cut.EndSec);
                    return;
                }
            }

            // Live preview speed zone
            double targetSpd = _project.GlobalSpeed;
            foreach (var sz in _project.SpeedZones)
            {
                if (t >= sz.StartSec && t <= sz.EndSec)
                {
                    targetSpd = sz.Speed;
                    break;
                }
            }
            _mpv.SetSpeed(targetSpd);
        }

        private async void JumpPreview(double sec)
        {
            _isSeekingCutSkip = true;
            _mpv.SeekAbsolute(sec);
            await Task.Delay(120);
            _isSeekingCutSkip = false;
        }

        private void RefreshTimeLabel()
        {
            if (_project == null) return;
            double outDur = _project.ComputeTotalOutputDuration();
            _lblTimeDisplay.Text = string.Format("{0}  /  Out: {1}", TimeFormat.FormatFull(_lastMpvTime), TimeFormat.FormatFull(outDur));
        }

        private void SetTrimStart(double sec)
        {
            if (_project == null) return;
            _project.TrimStartSec = Math.Max(0, Math.Min(_project.TrimEndSec - 0.1, sec));
            _timeline.Redraw();
            RefreshTimeLabel();
        }

        private void SetTrimEnd(double sec)
        {
            if (_project == null) return;
            _project.TrimEndSec = Math.Min(_project.Source.DurationSec, Math.Max(_project.TrimStartSec + 0.1, sec));
            _timeline.Redraw();
            RefreshTimeLabel();
        }

        private void MarkCutIn(double sec)
        {
            _pendingCutIn = sec;
            _lblCutStatus.Text = string.Format("Cut Start marked at {0}", TimeFormat.FormatFull(sec));
            _lblCutStatus.Foreground = DarkTheme.Warning;
        }

        private void MarkCutOutAndAdd(double sec)
        {
            if (_project == null) return;
            if (_pendingCutIn < 0)
            {
                MessageBox.Show(this, "Click 'Mark Cut Start' first at the beginning of the section you want to delete.", "Cut Segment", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            double a = Math.Min(_pendingCutIn, sec);
            double b = Math.Max(_pendingCutIn, sec);
            if (b - a < 0.05) return;

            _project.Cuts.Add(new CutSegment { StartSec = a, EndSec = b });
            _pendingCutIn = -1;
            _lblCutStatus.Text = "Cut added!";
            _lblCutStatus.Foreground = DarkTheme.Success;
            RefreshAllLists();
        }

        private void AddNewTextOverlay()
        {
            if (_project == null) return;
            double s = _lastMpvTime;
            double e = Math.Min(_project.Source.DurationSec, s + 4.0);
            if (e <= s + 0.2) { s = 0; e = _project.Source.DurationSec; }

            var txt = new TextOverlay { StartSec = s, EndSec = e };
            _project.Texts.Add(txt);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = txt.Id;
            RefreshAllLists();
            _lstTexts.SelectedIndex = _project.Texts.Count - 1;
        }

        private void AddNewImageOverlay()
        {
            if (_project == null) return;
            var dlg = new OpenFileDialog
            {
                Title = "Select Image Overlay",
                Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;

            double s = _lastMpvTime;
            double e = Math.Min(_project.Source.DurationSec, s + 5.0);
            if (e <= s + 0.2) { s = 0; e = _project.Source.DurationSec; }

            var img = new ImageOverlay
            {
                FilePath = dlg.FileName,
                FileName = Path.GetFileName(dlg.FileName),
                StartSec = s,
                EndSec = e
            };
            _project.Images.Add(img);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = img.Id;
            RefreshAllLists();
            _lstImages.SelectedIndex = _project.Images.Count - 1;
        }

        private void AddNewBlurBox()
        {
            if (_project == null) return;
            double s = _lastMpvTime;
            double e = Math.Min(_project.Source.DurationSec, s + 5.0);
            if (e <= s + 0.2) { s = 0; e = _project.Source.DurationSec; }

            var blur = new BlurBox { StartSec = s, EndSec = e };
            _project.Blurs.Add(blur);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = blur.Id;
            RefreshAllLists();
            _lstBlurs.SelectedIndex = _project.Blurs.Count - 1;
        }

        private void OnOverlayItemSelected(string id)
        {
            for (int i = 0; i < _project.Texts.Count; i++)
                if (_project.Texts[i].Id == id) { _tabs.SelectedIndex = 1; _lstTexts.SelectedIndex = i; return; }
            for (int i = 0; i < _project.Images.Count; i++)
                if (_project.Images[i].Id == id) { _tabs.SelectedIndex = 2; _lstImages.SelectedIndex = i; return; }
            for (int i = 0; i < _project.Blurs.Count; i++)
                if (_project.Blurs[i].Id == id) { _tabs.SelectedIndex = 3; _lstBlurs.SelectedIndex = i; return; }
        }

        private void LoadSelectedTextToForm()
        {
            int idx = _lstTexts.SelectedIndex;
            if (idx < 0 || idx >= _project.Texts.Count) return;
            _updatingTextUi = true;
            var t = _project.Texts[idx];
            _txtOverlayContent.Text = t.Text;
            _cmbTextFont.SelectedItem = t.FontFamily;
            _sldTextSize.Value = t.FontSize;
            _chkTextBold.IsChecked = t.Bold;
            _chkTextItalic.IsChecked = t.Italic;
            _sldOutlineSize.Value = t.OutlineSize;
            _sldBgOpacity.Value = t.BgOpacity;
            _txtTextStart.Text = TimeFormat.Invariant(t.StartSec);
            _txtTextEnd.Text = TimeFormat.Invariant(t.EndSec);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = t.Id;
            _updatingTextUi = false;
            RefreshOverlayNow();
        }

        private void SaveFormToSelectedText()
        {
            if (_updatingTextUi || _project == null) return;
            int idx = _lstTexts.SelectedIndex;
            if (idx < 0 || idx >= _project.Texts.Count) return;
            var t = _project.Texts[idx];
            t.Text = _txtOverlayContent.Text;
            if (_cmbTextFont.SelectedItem != null) t.FontFamily = _cmbTextFont.SelectedItem.ToString();
            t.FontSize = _sldTextSize.Value;
            t.Bold = _chkTextBold.IsChecked == true;
            t.Italic = _chkTextItalic.IsChecked == true;
            t.OutlineSize = _sldOutlineSize.Value;
            t.BgOpacity = _sldBgOpacity.Value;
            double s, e;
            if (double.TryParse(_txtTextStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out s)) t.StartSec = Math.Max(0, s);
            if (double.TryParse(_txtTextEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out e)) t.EndSec = Math.Max(t.StartSec, e);
            _lstTexts.Items[idx] = t.DisplayLabel;
            _timeline.Redraw();
            RefreshOverlayNow();
        }

        private void PickColorForText(bool outline)
        {
            int idx = _lstTexts.SelectedIndex;
            if (idx < 0 || idx >= _project.Texts.Count) return;
            var t = _project.Texts[idx];
            using (var dlg = new System.Windows.Forms.ColorDialog())
            {
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    string hex = string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
                    if (outline) t.OutlineColorHex = hex;
                    else t.ColorHex = hex;
                    RefreshOverlayNow();
                }
            }
        }

        private void LoadSelectedImageToForm()
        {
            int idx = _lstImages.SelectedIndex;
            if (idx < 0 || idx >= _project.Images.Count) return;
            _updatingImgUi = true;
            var im = _project.Images[idx];
            _sldImgOpacity.Value = im.Opacity;
            _txtImgStart.Text = TimeFormat.Invariant(im.StartSec);
            _txtImgEnd.Text = TimeFormat.Invariant(im.EndSec);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = im.Id;
            _updatingImgUi = false;
            RefreshOverlayNow();
        }

        private void SaveFormToSelectedImage()
        {
            if (_updatingImgUi || _project == null) return;
            int idx = _lstImages.SelectedIndex;
            if (idx < 0 || idx >= _project.Images.Count) return;
            var im = _project.Images[idx];
            im.Opacity = _sldImgOpacity.Value;
            double s, e;
            if (double.TryParse(_txtImgStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out s)) im.StartSec = Math.Max(0, s);
            if (double.TryParse(_txtImgEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out e)) im.EndSec = Math.Max(im.StartSec, e);
            _lstImages.Items[idx] = im.DisplayLabel;
            _timeline.Redraw();
            RefreshOverlayNow();
        }

        private void ResizeSelectedImage(double factor)
        {
            int idx = _lstImages.SelectedIndex;
            if (idx < 0 || idx >= _project.Images.Count) return;
            var im = _project.Images[idx];
            im.WidthNorm = Math.Max(0.04, Math.Min(1.0, im.WidthNorm * factor));
            im.HeightNorm = Math.Max(0.04, Math.Min(1.0, im.HeightNorm * factor));
            RefreshOverlayNow();
        }

        private void LoadSelectedBlurToForm()
        {
            int idx = _lstBlurs.SelectedIndex;
            if (idx < 0 || idx >= _project.Blurs.Count) return;
            _updatingEffectUi = true;
            var bl = _project.Blurs[idx];
            _sldBlurStrength.Value = bl.Strength;
            _txtBlurStart.Text = TimeFormat.Invariant(bl.StartSec);
            _txtBlurEnd.Text = TimeFormat.Invariant(bl.EndSec);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = bl.Id;
            _updatingEffectUi = false;
            RefreshOverlayNow();
        }

        private void SaveFormToSelectedBlur()
        {
            if (_updatingEffectUi || _project == null) return;
            int idx = _lstBlurs.SelectedIndex;
            if (idx < 0 || idx >= _project.Blurs.Count) return;
            var bl = _project.Blurs[idx];
            bl.Strength = (int)_sldBlurStrength.Value;
            double s, e;
            if (double.TryParse(_txtBlurStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out s)) bl.StartSec = Math.Max(0, s);
            if (double.TryParse(_txtBlurEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out e)) bl.EndSec = Math.Max(bl.StartSec, e);
            _lstBlurs.Items[idx] = bl.DisplayLabel;
            _timeline.Redraw();
            RefreshOverlayNow();
        }

        private void RefreshAllLists()
        {
            if (_project == null) return;

            int selT = _lstTexts.SelectedIndex;
            int selI = _lstImages.SelectedIndex;
            int selB = _lstBlurs.SelectedIndex;

            _lstCuts.Items.Clear();
            foreach (var c in _project.Cuts) _lstCuts.Items.Add(c.DisplayLabel);

            _lstSpeedZones.Items.Clear();
            foreach (var sz in _project.SpeedZones) _lstSpeedZones.Items.Add(sz.DisplayLabel);

            _lstTexts.Items.Clear();
            foreach (var t in _project.Texts) _lstTexts.Items.Add(t.DisplayLabel);
            if (selT >= 0 && selT < _lstTexts.Items.Count) _lstTexts.SelectedIndex = selT;

            _lstImages.Items.Clear();
            foreach (var im in _project.Images) _lstImages.Items.Add(im.DisplayLabel);
            if (selI >= 0 && selI < _lstImages.Items.Count) _lstImages.SelectedIndex = selI;

            _lstBlurs.Items.Clear();
            foreach (var bl in _project.Blurs) _lstBlurs.Items.Add(bl.DisplayLabel);
            if (selB >= 0 && selB < _lstBlurs.Items.Count) _lstBlurs.SelectedIndex = selB;

            _lstMutes.Items.Clear();
            foreach (var mu in _project.AudioMutes) _lstMutes.Items.Add(mu.DisplayLabel);

            _timeline.Redraw();
            RefreshTimeLabel();
            RefreshOverlayNow();
        }

        private void ResetAllEdits()
        {
            if (_project == null) return;
            _project.TrimStartSec = 0;
            _project.TrimEndSec = _project.Source.DurationSec;
            _project.Cuts.Clear();
            _project.SpeedZones.Clear();
            _project.Texts.Clear();
            _project.Images.Clear();
            _project.Blurs.Clear();
            _project.AudioMutes.Clear();
            _sldGlobalSpeed.Value = 1.0;
            _chkCropEnable.IsChecked = false;
            _cmbRotate.SelectedIndex = 0;
            _chkFlipH.IsChecked = false;
            _chkFlipV.IsChecked = false;
            _sldBright.Value = 0; _sldContrast.Value = 1.0; _sldSat.Value = 1.0;
            _sldFadeIn.Value = 0; _sldFadeOut.Value = 0;
            _pendingCutIn = -1;
            _lblCutStatus.Text = "";
            RefreshAllLists();
        }

        private void OpenExportDialog()
        {
            if (_project == null) return;
            if (_mpv != null) _mpv.Pause();
            var win = new ExportWindow(_project, _availableEncoders) { Owner = this };
            win.ShowDialog();
        }

        private void OnMainKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;
            if (e.Key == Key.Space)
            {
                if (_mpv != null) _mpv.TogglePause();
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                if (_mpv != null) _mpv.SeekRelative(-5);
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                if (_mpv != null) _mpv.SeekRelative(5);
                e.Handled = true;
            }
            else if (e.Key == Key.OemPeriod)
            {
                if (_mpv != null) _mpv.FrameStep();
                e.Handled = true;
            }
            else if (e.Key == Key.OemComma)
            {
                if (_mpv != null) _mpv.FrameBackStep();
                e.Handled = true;
            }
        }
    }
}
