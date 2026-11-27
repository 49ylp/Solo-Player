using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;
using SoloEditor.Models;
using SoloEditor.Services;
using WfPanel = System.Windows.Forms.Panel;

namespace SoloEditor.UI
{
    public class MainWindow : Window
    {
        private string _inputFilePath;
        private readonly double _initialStartSec;

        private EditorProject _project;
        private List<string> _availableEncoders = new List<string> { "libx264", "libx265" };
        private MpvIpcHost _mpv;
        private WfPanel _videoPanel;
        private WindowsFormsHost _wfHost;
        private OverlayCanvasWindow _overlayWindow;
        private TimelineControl _timeline;

        private Border _outerWindowBorder;
        private Button _btnMaxRestore;
        private TextBlock _lblHeaderInfo;
        private TextBlock _lblSourceMetaCard;
        private TextBlock _lblTimeDisplay;
        private TextBlock _lblOutDuration;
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
        private Button _btnSave;
        private Button _btnExport;
        private bool _isSaving;
        private double _lastMpvTime;
        private bool _isSeekingCutSkip;

        public MainWindow(string filePath, double startSec)
        {
            _inputFilePath = filePath;
            _initialStartSec = startSec;

            Title = "Solo Editor";
            Width = 1360;
            Height = 860;
            MinWidth = 1040;
            MinHeight = 680;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            DarkTheme.ApplyBorderlessChrome(this, 40);
            AllowDrop = true;

            DragOver += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                }
            };
            Drop += async (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0)
                    {
                        e.Handled = true;
                        await HandleDroppedFilesAsync(files, null);
                    }
                }
            };

            BuildAfterEffectsWorkspace();

            Loaded += async (s, e) => await InitializeAsync();
            LocationChanged += (s, e) => SyncOverlayPosition();
            SizeChanged += (s, e) => SyncOverlayPosition();
            StateChanged += (s, e) =>
            {
                if (_outerWindowBorder != null)
                {
                    _outerWindowBorder.Margin = WindowState == WindowState.Maximized
                        ? new Thickness(6)
                        : new Thickness(0);
                }
                if (_btnMaxRestore != null)
                {
                    _btnMaxRestore.Content = WindowState == WindowState.Maximized ? "❐" : "▢";
                }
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

        private Button MakeTopToolBtn(string label, string tooltip, bool accent = false, bool danger = false, string iconData = null)
        {
            var b = DarkTheme.MakeButton(label, accent, danger, iconData);
            b.ToolTip = tooltip;
            b.Margin = new Thickness(0, 0, 5, 0);
            b.Padding = new Thickness(9, 4, 9, 4);
            b.FontSize = 11;
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        private void BuildAfterEffectsWorkspace()
        {
            _outerWindowBorder = new Border
            {
                BorderThickness = new Thickness(1)
            };
            _outerWindowBorder.SetResourceReference(Border.BackgroundProperty, "BgWindowBrush");
            _outerWindowBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) }); // Custom Solo Player Top Bar + AE Toolbar
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 260 }); // 3-column AE workspace
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(4) });  // Horizontal GridSplitter
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(240), MinHeight = 140 }); // AE Multi-Layer Timeline

            // --- 1. CUSTOM BORDERLESS TOP BAR (SOLO PLAYER STYLE + AE TOOLS) ---
            var topBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 0, 6, 0)
            };
            topBar.SetResourceReference(Border.BackgroundProperty, "BgHeaderBrush");
            topBar.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            var topDock = new DockPanel();

            // Left: Brand + Composition Name
            var brandStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var logoPill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = "▶",
                    Foreground = Brushes.White,
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            logoPill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var appName = DarkTheme.MakeLabel("Solo Editor", false, 12.5, true);
            appName.Margin = new Thickness(0, 0, 10, 0);
            _lblHeaderInfo = DarkTheme.MakeLabel("Loading...", true, 11);
            brandStack.Children.Add(logoPill);
            brandStack.Children.Add(appName);
            brandStack.Children.Add(_lblHeaderInfo);
            DockPanel.SetDock(brandStack, Dock.Left);
            topDock.Children.Add(brandStack);

            // Right: Theme Selector + Shortcuts + Reset + Save + Export + Window Controls
            var rightWinStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var cmbTheme = DarkTheme.MakeComboBox();
            cmbTheme.ToolTip = "Switch Studio Theme (Violet / Slate Gray / Pure Black)";
            cmbTheme.Width = 86;
            cmbTheme.Margin = new Thickness(0, 0, 6, 0);
            cmbTheme.Items.Add("Violet");
            cmbTheme.Items.Add("Gray");
            cmbTheme.Items.Add("Black");
            cmbTheme.SelectedIndex = (int)DarkTheme.CurrentTheme;
            WindowChrome.SetIsHitTestVisibleInChrome(cmbTheme, true);
            cmbTheme.SelectionChanged += (s, e) =>
            {
                if (cmbTheme.SelectedIndex >= 0)
                {
                    DarkTheme.ApplyStudioTheme((EditorThemeMode)cmbTheme.SelectedIndex, true);
                    if (_timeline != null) _timeline.Redraw();
                }
            };

            var btnKeys = MakeTopToolBtn("?", "After Effects Shortcuts");
            btnKeys.Padding = new Thickness(8, 4, 8, 4);
            btnKeys.Click += (s, e) => ShowShortcutsHelp();

            var btnReset = MakeTopToolBtn("Reset", "Reset all edits", false, false, DarkTheme.IconReset);
            btnReset.Click += (s, e) => ResetAllEdits();

            _btnSave = MakeTopToolBtn("Save", "Save edits directly onto original clip (Ctrl+S)", false, false, DarkTheme.IconSave);
            _btnSave.Background = DarkTheme.BrushFrom("#173429");
            _btnSave.BorderBrush = DarkTheme.Success;
            _btnSave.Click += async (s, e) => await SaveDirectInPlaceAsync();

            _btnExport = MakeTopToolBtn("Export...", "Choose format, video/audio bitrate & save new file (Ctrl+M)", true, false, DarkTheme.IconExport);
            _btnExport.Margin = new Thickness(0, 0, 10, 0);
            _btnExport.Padding = new Thickness(12, 4, 12, 4);
            _btnExport.Click += (s, e) => OpenExportDialog();

            var btnMin = DarkTheme.MakeWindowChromeButton("─");
            btnMin.Click += (s, e) => WindowState = WindowState.Minimized;
            _btnMaxRestore = DarkTheme.MakeWindowChromeButton("▢");
            _btnMaxRestore.Click += (s, e) =>
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            var btnClose = DarkTheme.MakeWindowChromeButton("✕", true);
            btnClose.Click += (s, e) => Close();

            rightWinStack.Children.Add(cmbTheme);
            rightWinStack.Children.Add(btnKeys);
            rightWinStack.Children.Add(btnReset);
            rightWinStack.Children.Add(_btnSave);
            rightWinStack.Children.Add(_btnExport);
            rightWinStack.Children.Add(btnMin);
            rightWinStack.Children.Add(_btnMaxRestore);
            rightWinStack.Children.Add(btnClose);
            DockPanel.SetDock(rightWinStack, Dock.Right);
            topDock.Children.Add(rightWinStack);

            // Center: AE Quick Tools Bar with Crisp Vector Icons
            var toolStrip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var tTrimS = MakeTopToolBtn("In [", "Set clip start to playhead (Shortcut: B)");
            tTrimS.Click += (s, e) => SetTrimStart(_lastMpvTime);
            var tCutS = MakeTopToolBtn("Cut In", "Mark start of middle section to delete (Ctrl+Shift+D)", false, false, DarkTheme.IconCut);
            tCutS.Click += (s, e) => MarkCutIn(_lastMpvTime);
            var tCutE = MakeTopToolBtn("Cut Out", "Delete marked middle section (Ctrl+Shift+D)", false, true, DarkTheme.IconCut);
            tCutE.Click += (s, e) => MarkCutOutAndAdd(_lastMpvTime);
            var tTrimE = MakeTopToolBtn("] Out", "Set clip end to playhead (Shortcut: N)");
            tTrimE.Margin = new Thickness(0, 0, 10, 0);
            tTrimE.Click += (s, e) => SetTrimEnd(_lastMpvTime);

            var tText = MakeTopToolBtn("Text", "Add Text overlay (Ctrl+T)", false, false, DarkTheme.IconText);
            tText.Click += (s, e) => { _tabs.SelectedIndex = 1; AddNewTextOverlay(); };
            var tImg = MakeTopToolBtn("Image", "Add Image overlay (Ctrl+I)", false, false, DarkTheme.IconImage);
            tImg.Click += (s, e) => { _tabs.SelectedIndex = 2; AddNewImageOverlay(); };
            var tBlur = MakeTopToolBtn("Blur", "Add Blur box", false, false, DarkTheme.IconBlur);
            tBlur.Click += (s, e) => { _tabs.SelectedIndex = 3; AddNewBlurBox(); };
            var tCrop = MakeTopToolBtn("Crop", "Toggle visual crop frame", false, false, DarkTheme.IconCrop);
            tCrop.Click += (s, e) => { _tabs.SelectedIndex = 3; _chkCropEnable.IsChecked = !(_chkCropEnable.IsChecked == true); };

            toolStrip.Children.Add(tTrimS);
            toolStrip.Children.Add(tCutS);
            toolStrip.Children.Add(tCutE);
            toolStrip.Children.Add(tTrimE);
            toolStrip.Children.Add(tText);
            toolStrip.Children.Add(tImg);
            toolStrip.Children.Add(tBlur);
            toolStrip.Children.Add(tCrop);
            topDock.Children.Add(toolStrip);

            topBar.Child = topDock;
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            // --- 2. UPPER 3-COLUMN AFTER EFFECTS WORKSPACE ---
            var upperGrid = new Grid { Margin = new Thickness(2) };
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270), MinWidth = 210 });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(335), MinWidth = 260 });

            // Left AE Panel: Project & Audio Mixer
            var leftContent = BuildLeftProjectAudioPanel();
            var leftFrame = DarkTheme.MakeAePanelFrame("Project & Audio Tracks", leftContent);
            Grid.SetColumn(leftFrame, 0);
            upperGrid.Children.Add(leftFrame);

            var vSplit1 = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.SizeWE };
            vSplit1.SetResourceReference(Control.BackgroundProperty, "BgWindowBrush");
            Grid.SetColumn(vSplit1, 1);
            upperGrid.Children.Add(vSplit1);

            // Center AE Panel: Composition Viewer
            var compContent = BuildCenterCompositionPanel();
            _chkPreviewEdits = DarkTheme.MakeCheckBox("Preview Cuts & Speed", true);
            _chkPreviewEdits.FontSize = 10.5;
            var compFrame = DarkTheme.MakeAePanelFrame("Composition", compContent, _chkPreviewEdits);
            Grid.SetColumn(compFrame, 2);
            upperGrid.Children.Add(compFrame);

            var vSplit2 = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.SizeWE };
            vSplit2.SetResourceReference(Control.BackgroundProperty, "BgWindowBrush");
            Grid.SetColumn(vSplit2, 3);
            upperGrid.Children.Add(vSplit2);

            // Right AE Panel: Effects & Controls Inspector
            _tabs = new TabControl
            {
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4)
            };
            _tabs.SetResourceReference(Control.BackgroundProperty, "BgPanelBrush");
            _tabs.Items.Add(BuildCutSpeedTab());
            _tabs.Items.Add(BuildTextTab());
            _tabs.Items.Add(BuildImageTab());
            _tabs.Items.Add(BuildEffectsTab());
            var rightFrame = DarkTheme.MakeAePanelFrame("Effects & Controls", _tabs);
            Grid.SetColumn(rightFrame, 4);
            upperGrid.Children.Add(rightFrame);

            Grid.SetRow(upperGrid, 1);
            root.Children.Add(upperGrid);

            // Horizontal Splitter
            var hSplit = new GridSplitter { Height = 4, VerticalAlignment = VerticalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.SizeNS };
            hSplit.SetResourceReference(Control.BackgroundProperty, "BgWindowBrush");
            Grid.SetRow(hSplit, 2);
            root.Children.Add(hSplit);

            // --- 3. BOTTOM FULL-WIDTH AFTER EFFECTS TIMELINE ---
            _timeline = new TimelineControl();
            _timeline.SeekRequested += t =>
            {
                if (_mpv != null) _mpv.SeekAbsolute(t);
                _lastMpvTime = t;
                _timeline.UpdateTime(t);
                if (_overlayWindow != null) _overlayWindow.RefreshOverlays(_project, t);
            };
            _timeline.TrimChanged += () => RefreshTimeLabel();
            _timeline.LayerSelected += id => OnOverlayItemSelected(id);
            _timeline.LayersModified += () => RefreshAllLists();
            _timeline.QuickActionRequested += cmd => HandleTimelineQuickAction(cmd);

            var tlHeaderTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lblCutStatus = DarkTheme.MakeLabel("Right-click layers for options • Drag bars to shift", true, 10.5);
            _lblCutStatus.Margin = new Thickness(0, 0, 10, 0);

            var tlTrimS = DarkTheme.MakeButton("In [", false, false);
            tlTrimS.ToolTip = "Set Trim Start at Playhead (B)";
            tlTrimS.Padding = new Thickness(7, 2, 7, 2);
            tlTrimS.FontSize = 10.5;
            tlTrimS.Margin = new Thickness(0, 0, 4, 0);
            tlTrimS.Click += (s, e) => SetTrimStart(_lastMpvTime);

            var tlCutS = DarkTheme.MakeButton("Cut Start", false, false, DarkTheme.IconCut);
            tlCutS.ToolTip = "Mark start of middle section to cut (C or Ctrl+Shift+D)";
            tlCutS.Padding = new Thickness(7, 2, 7, 2);
            tlCutS.FontSize = 10.5;
            tlCutS.Margin = new Thickness(0, 0, 4, 0);
            tlCutS.Click += (s, e) => MarkCutIn(_lastMpvTime);

            var tlCutE = DarkTheme.MakeButton("Cut End", false, true, DarkTheme.IconCut);
            tlCutE.ToolTip = "Delete marked middle section (C or Ctrl+Shift+D)";
            tlCutE.Padding = new Thickness(7, 2, 7, 2);
            tlCutE.FontSize = 10.5;
            tlCutE.Margin = new Thickness(0, 0, 4, 0);
            tlCutE.Click += (s, e) => MarkCutOutAndAdd(_lastMpvTime);

            var tlTrimE = DarkTheme.MakeButton("] Out", false, false);
            tlTrimE.ToolTip = "Set Trim End at Playhead (N)";
            tlTrimE.Padding = new Thickness(7, 2, 7, 2);
            tlTrimE.FontSize = 10.5;
            tlTrimE.Margin = new Thickness(0, 0, 8, 0);
            tlTrimE.Click += (s, e) => SetTrimEnd(_lastMpvTime);

            var tlWave = DarkTheme.MakeButton("Waveforms", false, false);
            tlWave.ToolTip = "Toggle Audio Waveforms in Timeline (L)";
            tlWave.Padding = new Thickness(7, 2, 7, 2);
            tlWave.FontSize = 10.5;
            tlWave.Click += (s, e) => { _timeline.ShowWaveforms = !_timeline.ShowWaveforms; _timeline.Redraw(); };

            tlHeaderTools.Children.Add(_lblCutStatus);
            tlHeaderTools.Children.Add(tlTrimS);
            tlHeaderTools.Children.Add(tlCutS);
            tlHeaderTools.Children.Add(tlCutE);
            tlHeaderTools.Children.Add(tlTrimE);
            tlHeaderTools.Children.Add(tlWave);

            var tlFrame = DarkTheme.MakeAePanelFrame("Timeline", _timeline, tlHeaderTools);
            tlFrame.Margin = new Thickness(4, 0, 4, 4);
            Grid.SetRow(tlFrame, 3);
            root.Children.Add(tlFrame);

            _outerWindowBorder.Child = root;
            Content = _outerWindowBorder;
        }

        private UIElement BuildLeftProjectAudioPanel()
        {
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8) };
            var sp = new StackPanel();

            var infoStack = new StackPanel();
            infoStack.Children.Add(DarkTheme.MakeLabel("Source Media", false, 11.5, true));
            _lblSourceMetaCard = DarkTheme.MakeLabel("Probing...", true, 10.5);
            _lblSourceMetaCard.TextWrapping = TextWrapping.Wrap;
            _lblSourceMetaCard.Margin = new Thickness(0, 4, 0, 0);
            infoStack.Children.Add(_lblSourceMetaCard);
            sp.Children.Add(DarkTheme.MakeCard(infoStack));

            var tracksHeader = DarkTheme.MakeLabel("Audio Tracks (Names Preserved)", false, 11.5, true);
            tracksHeader.Margin = new Thickness(2, 2, 0, 6);
            sp.Children.Add(tracksHeader);

            _pnlAudioTracks = new StackPanel();
            sp.Children.Add(_pnlAudioTracks);

            // Segment Mute card
            var muteCard = new StackPanel();
            muteCard.Children.Add(DarkTheme.MakeLabel("Mute Time Range", false, 11.5, true));
            _cmbMuteTrack = DarkTheme.MakeComboBox();
            _cmbMuteTrack.Margin = new Thickness(0, 5, 0, 5);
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
            var bM1 = DarkTheme.MakeButton("In");
            bM1.Padding = new Thickness(7, 3, 7, 3);
            bM1.Margin = new Thickness(0, 0, 4, 0);
            bM1.Click += (s, e) => { _txtMuteStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bM2 = DarkTheme.MakeButton("Out");
            bM2.Padding = new Thickness(7, 3, 7, 3);
            bM2.Margin = new Thickness(0, 0, 4, 0);
            bM2.Click += (s, e) => { _txtMuteEnd.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bAddMute = DarkTheme.MakeButton("+ Mute", true);
            bAddMute.Padding = new Thickness(8, 3, 8, 3);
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

            _lstMutes = new ListBox { Height = 64, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush };
            muteCard.Children.Add(_lstMutes);
            var btnDelMute = DarkTheme.MakeButton("Remove Selected Mute", false, true);
            btnDelMute.Margin = new Thickness(0, 5, 0, 0);
            btnDelMute.Click += (s, e) =>
            {
                int idx = _lstMutes.SelectedIndex;
                if (idx >= 0 && idx < _project.AudioMutes.Count) { _project.AudioMutes.RemoveAt(idx); RefreshAllLists(); }
            };
            muteCard.Children.Add(btnDelMute);
            sp.Children.Add(DarkTheme.MakeCard(muteCard));

            scroll.Content = sp;
            return scroll;
        }

        private UIElement BuildCenterCompositionPanel()
        {
            var grid = new Grid { Background = DarkTheme.BrushFrom("#08090F") };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });

            _videoPanel = new WfPanel { BackColor = System.Drawing.Color.Black, Dock = System.Windows.Forms.DockStyle.Fill };
            _wfHost = new WindowsFormsHost { Child = _videoPanel, Margin = new Thickness(8) };
            _wfHost.SizeChanged += (s, e) => SyncOverlayPosition();
            Grid.SetRow(_wfHost, 0);
            grid.Children.Add(_wfHost);

            // AE Preview Transport Footer
            var footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 0, 10, 0)
            };
            footer.SetResourceReference(Border.BackgroundProperty, "BgHeaderBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            var dock = new DockPanel();

            // Left: AE Violet Timecode Display
            var tcStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lblTimeDisplay = new TextBlock
            {
                Text = "00:00.00",
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblTimeDisplay.SetResourceReference(TextBlock.ForegroundProperty, "AccentLightBrush");
            _lblOutDuration = new TextBlock
            {
                Text = " / Out: 00:00.00",
                Foreground = DarkTheme.TextMuted,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            tcStack.Children.Add(_lblTimeDisplay);
            tcStack.Children.Add(_lblOutDuration);
            DockPanel.SetDock(tcStack, Dock.Left);
            dock.Children.Add(tcStack);

            // Right: Preview Volume
            var volStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            volStack.Children.Add(DarkTheme.MakeLabel("Vol", true, 10.5));
            var sldVol = DarkTheme.MakeSlider(0, 100, 80, 1);
            sldVol.Width = 75;
            sldVol.Margin = new Thickness(6, 0, 0, 0);
            sldVol.ValueChanged += (s, e) => { if (_mpv != null) _mpv.SetVolume(sldVol.Value); };
            volStack.Children.Add(sldVol);
            DockPanel.SetDock(volStack, Dock.Right);
            dock.Children.Add(volStack);

            // Center: Playback Buttons (Solo Player Icon Style)
            var trans = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var bBack = DarkTheme.MakeButton("", false, false, DarkTheme.IconRewind);
            bBack.ToolTip = "Seek -5s (Left / Shift+PageUp)";
            bBack.Margin = new Thickness(0, 0, 4, 0);
            bBack.Click += (s, e) => { if (_mpv != null) _mpv.SeekRelative(-5); };

            var bFBack = DarkTheme.MakeButton("", false, false, DarkTheme.IconStepBack);
            bFBack.ToolTip = "Previous Frame (PageUp / Ctrl+Left)";
            bFBack.Margin = new Thickness(0, 0, 4, 0);
            bFBack.Click += (s, e) => { if (_mpv != null) _mpv.FrameBackStep(); };

            _btnPlayPause = DarkTheme.MakeButton("", true, false, DarkTheme.IconPlay);
            _btnPlayPause.ToolTip = "Play / Pause (Space)";
            _btnPlayPause.Width = 42;
            _btnPlayPause.Margin = new Thickness(0, 0, 4, 0);
            _btnPlayPause.Click += (s, e) => { if (_mpv != null) _mpv.TogglePause(); };

            var bFFwd = DarkTheme.MakeButton("", false, false, DarkTheme.IconStepFwd);
            bFFwd.ToolTip = "Next Frame (PageDown / Ctrl+Right)";
            bFFwd.Margin = new Thickness(0, 0, 4, 0);
            bFFwd.Click += (s, e) => { if (_mpv != null) _mpv.FrameStep(); };

            var bFwd = DarkTheme.MakeButton("", false, false, DarkTheme.IconForward);
            bFwd.ToolTip = "Seek +5s (Right / Shift+PageDown)";
            bFwd.Click += (s, e) => { if (_mpv != null) _mpv.SeekRelative(5); };

            trans.Children.Add(bBack);
            trans.Children.Add(bFBack);
            trans.Children.Add(_btnPlayPause);
            trans.Children.Add(bFFwd);
            trans.Children.Add(bFwd);
            dock.Children.Add(trans);

            footer.Child = dock;
            Grid.SetRow(footer, 1);
            grid.Children.Add(footer);
            return grid;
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

            var cutBox = new StackPanel();
            cutBox.Children.Add(DarkTheme.MakeLabel("Deleted Middle Segments", false, 12, true));
            _lstCuts = new ListBox { Height = 95, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 6, 0, 6) };
            cutBox.Children.Add(_lstCuts);

            var btnDelCut = DarkTheme.MakeButton("Remove Selected Cut", false, true);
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

            var spdBox = new StackPanel();
            spdBox.Children.Add(DarkTheme.MakeLabel("Global Speed", false, 12, true));
            var spdRow = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            spdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            spdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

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
                _timeline.Redraw();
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

            var szBox = new StackPanel();
            szBox.Children.Add(DarkTheme.MakeLabel("Speed Zones (Partial)", false, 12, true));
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
            var btnUseNowS = DarkTheme.MakeButton("In");
            btnUseNowS.Margin = new Thickness(0, 0, 4, 0);
            btnUseNowS.Click += (s, e) => { _txtSpeedStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var btnUseNowE = DarkTheme.MakeButton("Out");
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

            _lstSpeedZones = new ListBox { Height = 80, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush };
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
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var btnAdd = DarkTheme.MakeButton("+ Add Text", true);
            btnAdd.Margin = new Thickness(0, 0, 6, 0);
            btnAdd.Click += (s, e) => AddNewTextOverlay();
            var btnDel = DarkTheme.MakeButton("Delete", false, true);
            btnDel.Click += (s, e) =>
            {
                int idx = _lstTexts.SelectedIndex;
                if (idx >= 0 && idx < _project.Texts.Count) { _project.Texts.RemoveAt(idx); RefreshAllLists(); }
            };
            top.Children.Add(btnAdd); top.Children.Add(btnDel);
            sp.Children.Add(top);

            _lstTexts = new ListBox { Height = 72, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 6) };
            _lstTexts.SelectionChanged += (s, e) => LoadSelectedTextToForm();
            sp.Children.Add(_lstTexts);

            var form = new StackPanel();
            form.Children.Add(DarkTheme.MakeLabel("Text (Arabic / English / Emoji):", true, 11));
            _txtOverlayContent = DarkTheme.MakeTextBox("", true);
            _txtOverlayContent.Height = 54;
            _txtOverlayContent.Margin = new Thickness(0, 2, 0, 6);
            _txtOverlayContent.TextChanged += (s, e) => SaveFormToSelectedText();
            form.Children.Add(_txtOverlayContent);

            form.Children.Add(DarkTheme.MakeLabel("Font Family:", true, 11));
            _cmbTextFont = DarkTheme.MakeComboBox();
            foreach (var ff in Fonts.SystemFontFamilies.OrderBy(f => f.Source))
                _cmbTextFont.Items.Add(ff.Source);
            _cmbTextFont.SelectedItem = "Segoe UI";
            _cmbTextFont.SelectionChanged += (s, e) => SaveFormToSelectedText();
            _cmbTextFont.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_cmbTextFont);

            form.Children.Add(DarkTheme.MakeLabel("Font Size:", true, 11));
            _sldTextSize = DarkTheme.MakeSlider(16, 140, 48, 2);
            _sldTextSize.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldTextSize.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldTextSize);

            var styleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _chkTextBold = DarkTheme.MakeCheckBox("Bold", true);
            _chkTextBold.Margin = new Thickness(0, 0, 10, 0);
            _chkTextBold.Checked += (s, e) => SaveFormToSelectedText();
            _chkTextBold.Unchecked += (s, e) => SaveFormToSelectedText();

            _chkTextItalic = DarkTheme.MakeCheckBox("Italic", false);
            _chkTextItalic.Margin = new Thickness(0, 0, 10, 0);
            _chkTextItalic.Checked += (s, e) => SaveFormToSelectedText();
            _chkTextItalic.Unchecked += (s, e) => SaveFormToSelectedText();

            _btnTextColor = DarkTheme.MakeButton("Color");
            _btnTextColor.Margin = new Thickness(0, 0, 4, 0);
            _btnTextColor.Click += (s, e) => PickColorForText(false);

            _btnOutlineColor = DarkTheme.MakeButton("Stroke");
            _btnOutlineColor.Click += (s, e) => PickColorForText(true);

            styleRow.Children.Add(_chkTextBold); styleRow.Children.Add(_chkTextItalic);
            styleRow.Children.Add(_btnTextColor); styleRow.Children.Add(_btnOutlineColor);
            form.Children.Add(styleRow);

            form.Children.Add(DarkTheme.MakeLabel("Stroke Width:", true, 11));
            _sldOutlineSize = DarkTheme.MakeSlider(0, 10, 3, 0.5);
            _sldOutlineSize.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldOutlineSize.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldOutlineSize);

            form.Children.Add(DarkTheme.MakeLabel("Box Opacity:", true, 11));
            _sldBgOpacity = DarkTheme.MakeSlider(0, 1, 0, 0.05);
            _sldBgOpacity.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldBgOpacity.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldBgOpacity);

            var timeRow = new Grid();
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtTextStart = DarkTheme.MakeTextBox("0");
            _txtTextEnd = DarkTheme.MakeTextBox("5");
            _txtTextStart.TextChanged += (s, e) => SaveFormToSelectedText();
            _txtTextEnd.TextChanged += (s, e) => SaveFormToSelectedText();

            var tp1 = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            tp1.Children.Add(DarkTheme.MakeLabel("In (s):", true, 10)); tp1.Children.Add(_txtTextStart);
            var tp2 = new StackPanel();
            tp2.Children.Add(DarkTheme.MakeLabel("Out (s):", true, 10)); tp2.Children.Add(_txtTextEnd);
            Grid.SetColumn(tp1, 0); Grid.SetColumn(tp2, 1);
            timeRow.Children.Add(tp1); timeRow.Children.Add(tp2);
            form.Children.Add(timeRow);

            var tBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var bSt = DarkTheme.MakeButton("In = Now"); bSt.Margin = new Thickness(0, 0, 4, 0);
            bSt.Click += (s, e) => { _txtTextStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bEn = DarkTheme.MakeButton("Out = Now"); bEn.Margin = new Thickness(0, 0, 4, 0);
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
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var btnAdd = DarkTheme.MakeButton("+ Add Image...", true);
            btnAdd.Margin = new Thickness(0, 0, 6, 0);
            btnAdd.Click += (s, e) => AddNewImageOverlay();
            var btnDel = DarkTheme.MakeButton("Delete", false, true);
            btnDel.Click += (s, e) =>
            {
                int idx = _lstImages.SelectedIndex;
                if (idx >= 0 && idx < _project.Images.Count) { _project.Images.RemoveAt(idx); RefreshAllLists(); }
            };
            top.Children.Add(btnAdd); top.Children.Add(btnDel);
            sp.Children.Add(top);

            _lstImages = new ListBox { Height = 82, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 6) };
            _lstImages.SelectionChanged += (s, e) => LoadSelectedImageToForm();
            sp.Children.Add(_lstImages);

            var form = new StackPanel();
            form.Children.Add(DarkTheme.MakeLabel("Opacity:", true, 11));
            _sldImgOpacity = DarkTheme.MakeSlider(0.1, 1.0, 1.0, 0.05);
            _sldImgOpacity.ValueChanged += (s, e) => SaveFormToSelectedImage();
            _sldImgOpacity.Margin = new Thickness(0, 2, 0, 8);
            form.Children.Add(_sldImgOpacity);

            var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var btnShrink = DarkTheme.MakeButton("Scale -"); btnShrink.Margin = new Thickness(0, 0, 4, 0);
            btnShrink.Click += (s, e) => ResizeSelectedImage(0.85);
            var btnGrow = DarkTheme.MakeButton("Scale +");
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
            tp1.Children.Add(DarkTheme.MakeLabel("In (s):", true, 10)); tp1.Children.Add(_txtImgStart);
            var tp2 = new StackPanel();
            tp2.Children.Add(DarkTheme.MakeLabel("Out (s):", true, 10)); tp2.Children.Add(_txtImgEnd);
            Grid.SetColumn(tp1, 0); Grid.SetColumn(tp2, 1);
            timeRow.Children.Add(tp1); timeRow.Children.Add(tp2);
            form.Children.Add(timeRow);

            var tBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var bSt = DarkTheme.MakeButton("In = Now"); bSt.Margin = new Thickness(0, 0, 4, 0);
            bSt.Click += (s, e) => { _txtImgStart.Text = TimeFormat.Invariant(_lastMpvTime); };
            var bEn = DarkTheme.MakeButton("Out = Now"); bEn.Margin = new Thickness(0, 0, 4, 0);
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

            var blurCard = new StackPanel();
            blurCard.Children.Add(DarkTheme.MakeLabel("Gaussian Blur / Censor Boxes", false, 12, true));
            var bTop = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
            var btnAddBlur = DarkTheme.MakeButton("+ Add Blur", true); btnAddBlur.Margin = new Thickness(0, 0, 6, 0);
            btnAddBlur.Click += (s, e) => AddNewBlurBox();
            var btnDelBlur = DarkTheme.MakeButton("Delete", false, true);
            btnDelBlur.Click += (s, e) =>
            {
                int idx = _lstBlurs.SelectedIndex;
                if (idx >= 0 && idx < _project.Blurs.Count) { _project.Blurs.RemoveAt(idx); RefreshAllLists(); }
            };
            bTop.Children.Add(btnAddBlur); bTop.Children.Add(btnDelBlur);
            blurCard.Children.Add(bTop);

            _lstBlurs = new ListBox { Height = 60, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 6) };
            _lstBlurs.SelectionChanged += (s, e) => LoadSelectedBlurToForm();
            blurCard.Children.Add(_lstBlurs);

            blurCard.Children.Add(DarkTheme.MakeLabel("Blurriness:", true, 11));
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
            bp1.Children.Add(DarkTheme.MakeLabel("In (s):", true, 10)); bp1.Children.Add(_txtBlurStart);
            var bp2 = new StackPanel();
            bp2.Children.Add(DarkTheme.MakeLabel("Out (s):", true, 10)); bp2.Children.Add(_txtBlurEnd);
            Grid.SetColumn(bp1, 0); Grid.SetColumn(bp2, 1);
            btRow.Children.Add(bp1); btRow.Children.Add(bp2);
            blurCard.Children.Add(btRow);
            sp.Children.Add(DarkTheme.MakeCard(blurCard));

            var cropCard = new StackPanel();
            cropCard.Children.Add(DarkTheme.MakeLabel("Transform & Region of Interest", false, 12, true));
            _chkCropEnable = DarkTheme.MakeCheckBox("Enable Crop Box", false);
            _chkCropEnable.Margin = new Thickness(0, 6, 0, 6);
            _chkCropEnable.Checked += (s, e) => { _project.Crop.Enabled = true; RefreshOverlayNow(); };
            _chkCropEnable.Unchecked += (s, e) => { _project.Crop.Enabled = false; RefreshOverlayNow(); };
            cropCard.Children.Add(_chkCropEnable);

            var cropPresets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            AddAspectButton(cropPresets, "16:9", 16.0 / 9.0);
            AddAspectButton(cropPresets, "9:16", 9.0 / 16.0);
            AddAspectButton(cropPresets, "1:1", 1.0);
            AddAspectButton(cropPresets, "4:3", 4.0 / 3.0);
            cropCard.Children.Add(cropPresets);

            var rotRow = new StackPanel { Orientation = Orientation.Horizontal };
            rotRow.Children.Add(DarkTheme.MakeLabel("Rotate:", true, 11));
            _cmbRotate = DarkTheme.MakeComboBox();
            _cmbRotate.Width = 70; _cmbRotate.Margin = new Thickness(6, 0, 8, 0);
            foreach (var r in new[] { "0°", "90°", "180°", "270°" }) _cmbRotate.Items.Add(r);
            _cmbRotate.SelectedIndex = 0;
            _cmbRotate.SelectionChanged += (s, e) => { _project.Crop.RotationDeg = _cmbRotate.SelectedIndex * 90; };
            _chkFlipH = DarkTheme.MakeCheckBox("Flip H", false); _chkFlipH.Margin = new Thickness(0, 0, 6, 0);
            _chkFlipH.Checked += (s, e) => _project.Crop.FlipH = true;
            _chkFlipH.Unchecked += (s, e) => _project.Crop.FlipH = false;
            _chkFlipV = DarkTheme.MakeCheckBox("Flip V", false);
            _chkFlipV.Checked += (s, e) => _project.Crop.FlipV = true;
            _chkFlipV.Unchecked += (s, e) => _project.Crop.FlipV = false;
            rotRow.Children.Add(_cmbRotate); rotRow.Children.Add(_chkFlipH); rotRow.Children.Add(_chkFlipV);
            cropCard.Children.Add(rotRow);
            sp.Children.Add(DarkTheme.MakeCard(cropCard));

            var colCard = new StackPanel();
            colCard.Children.Add(DarkTheme.MakeLabel("Color & Opacity Fades", false, 12, true));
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
            colCard.Children.Add(DarkTheme.MakeLabel("Fade In (s):", true, 11)); colCard.Children.Add(_sldFadeIn);
            colCard.Children.Add(DarkTheme.MakeLabel("Fade Out (s):", true, 11)); colCard.Children.Add(_sldFadeOut);

            var btnResetCol = DarkTheme.MakeButton("Reset Color & Fades");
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

                _lblHeaderInfo.Text = string.Format("{0}  ({1}×{2} @ {3:0.#}fps)",
                    Path.GetFileName(_inputFilePath), info.Width, info.Height, info.Fps);

                _lblSourceMetaCard.Text = string.Format("File: {0}\nResolution: {1}×{2} ({3:0.#} fps)\nVideo Bitrate: ~{4} kbps ({5})\nAudio Tracks: {6}",
                    Path.GetFileName(_inputFilePath),
                    info.Width, info.Height, info.Fps,
                    info.VideoBitrateKbps, (info.VideoCodec ?? "").ToUpperInvariant(),
                    info.AudioTracks.Count);

                PopulateAudioTracksUi();

                _overlayWindow = new OverlayCanvasWindow { Owner = this };
                _overlayWindow.BackgroundClicked += () => { if (_mpv != null) _mpv.TogglePause(); };
                _overlayWindow.OverlayModified += () => { RefreshAllLists(); };
                _overlayWindow.ItemSelected += id => OnOverlayItemSelected(id);
                _overlayWindow.FilesDropped += async (files, normPos) => await HandleDroppedFilesAsync(files, normPos);
                _overlayWindow.OverlayContextAction += (id, action) => HandleOverlayContextAction(id, action);
                _overlayWindow.Show();
                SyncOverlayPosition();

                _mpv = new MpvIpcHost();
                _mpv.TimeChanged += t => Dispatcher.BeginInvoke(new Action(() => OnMpvTimeChanged(t)));
                _mpv.PauseChanged += p => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _btnPlayPause.Content = DarkTheme.MakeIconPath(p ? DarkTheme.IconPlay : DarkTheme.IconPause, DarkTheme.TextPrimary, 12);
                }));

                await _mpv.StartAsync(_videoPanel.Handle, _inputFilePath, _initialStartSec);
                _mpv.SetVolume(80);
                _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);

                _lastMpvTime = _initialStartSec;
                RefreshTimeLabel();
                ExtractAllWaveformsAsync();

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

                var metaRow = new Grid { Margin = new Thickness(0, 5, 0, 0) };
                metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });

                string codecStr = string.Format("{0} {1}k", (tr.Codec ?? "").ToUpperInvariant(), tr.BitrateKbps);
                metaRow.Children.Add(DarkTheme.MakeLabel(codecStr, true, 10));

                var sldVol = DarkTheme.MakeSlider(0, 2.0, tr.Volume, 0.05);
                var lblPct = DarkTheme.MakeLabel(string.Format("{0}%", (int)(tr.Volume * 100)), false, 10.5);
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
                Point pt = _wfHost.PointToScreen(new Point(0, 0));
                var source = PresentationSource.FromVisual(this);
                double dpiX = source != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
                double dpiY = source != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;
                _overlayWindow.SyncPosition(new Point(pt.X / dpiX, pt.Y / dpiY), _wfHost.ActualWidth, _wfHost.ActualHeight);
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

            if (t < _project.TrimStartSec - 0.05) { JumpPreview(_project.TrimStartSec); return; }
            if (t >= _project.TrimEndSec - 0.05) { _mpv.Pause(); JumpPreview(_project.TrimStartSec); return; }
            foreach (var cut in _project.Cuts)
            {
                if (t >= cut.StartSec && t < cut.EndSec - 0.05) { JumpPreview(cut.EndSec); return; }
            }

            double targetSpd = _project.GlobalSpeed;
            foreach (var sz in _project.SpeedZones)
            {
                if (t >= sz.StartSec && t <= sz.EndSec) { targetSpd = sz.Speed; break; }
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
            _lblTimeDisplay.Text = TimeFormat.FormatFull(_lastMpvTime);
            _lblOutDuration.Text = string.Format(" / Out: {0}", TimeFormat.FormatFull(outDur));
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
            _lblCutStatus.Text = string.Format("Cut Start marked at {0} — move playhead & click Cut End", TimeFormat.FormatFull(sec));
            _lblCutStatus.Foreground = DarkTheme.Warning;
        }

        private void MarkCutOutAndAdd(double sec)
        {
            if (_project == null) return;
            if (_pendingCutIn < 0)
            {
                MessageBox.Show(this, "Click 'Cut Start' first at the beginning of the section you want to remove.", "Cut Segment", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            double a = Math.Min(_pendingCutIn, sec);
            double b = Math.Max(_pendingCutIn, sec);
            if (b - a < 0.05) return;

            _project.Cuts.Add(new CutSegment { StartSec = a, EndSec = b });
            _pendingCutIn = -1;
            _lblCutStatus.Text = "Middle cut added!";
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
            _timeline.SetSelectedLayer(txt.Id);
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
            _timeline.SetSelectedLayer(img.Id);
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
            _timeline.SetSelectedLayer(blur.Id);
            RefreshAllLists();
            _lstBlurs.SelectedIndex = _project.Blurs.Count - 1;
        }

        private void OnOverlayItemSelected(string id)
        {
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = id;
            _timeline.SetSelectedLayer(id);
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
            _timeline.SetSelectedLayer(t.Id);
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
            _timeline.SetSelectedLayer(im.Id);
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
            _timeline.SetSelectedLayer(bl.Id);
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
            _lblCutStatus.Text = "Reset complete.";
            RefreshAllLists();
        }

        private void OpenExportDialog()
        {
            if (_project == null || _isSaving) return;
            if (_mpv != null) _mpv.Pause();
            var win = new ExportWindow(_project, _availableEncoders) { Owner = this };
            win.ShowDialog();
        }

        private async Task SaveDirectInPlaceAsync()
        {
            if (_project == null || _isSaving) return;

            var confirm = MessageBox.Show(
                this,
                "Save changes directly onto the original video file?\n(Original audio tracks and names will be preserved. A safe temporary export runs first before replacing.)",
                "Save to Original Clip",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            _isSaving = true;
            _btnSave.IsEnabled = false;
            _btnExport.IsEnabled = false;
            if (_mpv != null) _mpv.Pause();

            string ext = Path.GetExtension(_inputFilePath).TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrEmpty(ext)) ext = "mp4";
            string dir = Path.GetDirectoryName(_inputFilePath) ?? Path.GetTempPath();
            string tmpOut = Path.Combine(dir, Path.GetFileNameWithoutExtension(_inputFilePath) + ".__solo_saving." + ext);

            var settings = new ExportSettings
            {
                OutputPath = tmpOut,
                Format = ext,
                Mode = ExportMode.Auto,
                VideoQualityMode = VideoQualityMode.Bitrate,
                VideoBitrateKbps = _project.Source.VideoBitrateKbps > 0 ? _project.Source.VideoBitrateKbps : 6000,
                AudioBitrateKbps = (_project.Source.AudioTracks.Count > 0 && _project.Source.AudioTracks[0].BitrateKbps > 0)
                    ? _project.Source.AudioTracks[0].BitrateKbps : 192,
                AudioExportMode = AudioExportMode.KeepSeparateTracks,
                Encoder = _availableEncoders.Count > 0 ? _availableEncoders[0] : "libx264"
            };

            try
            {
                var exporter = new FfmpegExporter();
                var prog = new Progress<ExportProgress>(p =>
                {
                    _lblCutStatus.Text = string.Format("Saving onto clip... {0:0}%", p.Percent);
                    _lblCutStatus.Foreground = DarkTheme.AccentLight;
                });

                await exporter.ExportAsync(_project, settings, prog, CancellationToken.None);

                if (!File.Exists(tmpOut) || new FileInfo(tmpOut).Length < 1024)
                    throw new InvalidOperationException("Temporary saved file was empty or missing.");

                // Release mpv handle from source file before swapping
                if (_mpv != null) _mpv.StopAndUnload();
                await Task.Delay(350);

                Exception swapErr = null;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    bool retrySwap = false;
                    try
                    {
                        if (File.Exists(_inputFilePath)) File.Delete(_inputFilePath);
                        File.Move(tmpOut, _inputFilePath);
                        swapErr = null;
                        break;
                    }
                    catch (Exception ex)
                    {
                        swapErr = ex;
                        retrySwap = true;
                    }
                    if (retrySwap) await Task.Delay(250);
                }
                if (swapErr != null) throw swapErr;

                // Reload saved clip into mpv & refresh project baseline
                MediaInfo newInfo = await Task.Run(() => MediaProbeService.Probe(_inputFilePath));
                _project = new EditorProject(newInfo);
                _timeline.SetProject(_project);
                PopulateAudioTracksUi();
                RefreshAllLists();

                _lblHeaderInfo.Text = string.Format("{0}  ({1}×{2} @ {3:0.#}fps)",
                    Path.GetFileName(_inputFilePath), newInfo.Width, newInfo.Height, newInfo.Fps);
                _lblSourceMetaCard.Text = string.Format("File: {0}\nResolution: {1}×{2} ({3:0.#} fps)\nVideo Bitrate: ~{4} kbps ({5})\nAudio Tracks: {6}",
                    Path.GetFileName(_inputFilePath), newInfo.Width, newInfo.Height, newInfo.Fps,
                    newInfo.VideoBitrateKbps, (newInfo.VideoCodec ?? "").ToUpperInvariant(), newInfo.AudioTracks.Count);

                if (_mpv != null)
                {
                    _mpv.LoadFile(_inputFilePath, 0);
                    _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);
                }
                ExtractAllWaveformsAsync();

                _lblCutStatus.Text = "Saved directly onto clip!";
                _lblCutStatus.Foreground = DarkTheme.Success;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmpOut)) File.Delete(tmpOut); } catch { }
                _lblCutStatus.Text = "Save failed.";
                _lblCutStatus.Foreground = DarkTheme.Danger;
                MessageBox.Show(this, "Could not overwrite clip:\n" + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isSaving = false;
                _btnSave.IsEnabled = true;
                _btnExport.IsEnabled = true;
            }
        }

        private void DeleteSelectedLayer()
        {
            if (_project == null) return;
            if (_tabs.SelectedIndex == 1 && _lstTexts.SelectedIndex >= 0 && _lstTexts.SelectedIndex < _project.Texts.Count)
            {
                _project.Texts.RemoveAt(_lstTexts.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == 2 && _lstImages.SelectedIndex >= 0 && _lstImages.SelectedIndex < _project.Images.Count)
            {
                _project.Images.RemoveAt(_lstImages.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == 3 && _lstBlurs.SelectedIndex >= 0 && _lstBlurs.SelectedIndex < _project.Blurs.Count)
            {
                _project.Blurs.RemoveAt(_lstBlurs.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == 0 && _lstCuts.SelectedIndex >= 0 && _lstCuts.SelectedIndex < _project.Cuts.Count)
            {
                _project.Cuts.RemoveAt(_lstCuts.SelectedIndex);
                RefreshAllLists();
            }
        }

        private void ShowShortcutsHelp()
        {
            string msg =
                "After Effects Style Shortcuts:\n\n" +
                "Space / K        Play / Pause\n" +
                "J / L            Seek Back 2s / Speed Play\n" +
                "PageUp / Ctrl+←  Previous Frame\n" +
                "PageDn / Ctrl+→  Next Frame\n" +
                "Left / Right     Seek -5s / +5s\n" +
                "Home / End       Jump to Start / End\n" +
                "B / N            Set Work Area Trim Start / End\n" +
                "C / Ctrl+Shift+D Mark Cut Start -> Cut End (Delete Middle)\n" +
                "S                Toggle Scale / Zoom on Selected Layer\n" +
                "P                Toggle Position (X/Y) on Selected Layer\n" +
                "T                Toggle Opacity / Blur Strength on Layer\n" +
                "R                Toggle Rotation on Master Video\n" +
                "[ / ]            Set Layer In / Out Point to Playhead\n" +
                "Ctrl+D           Duplicate Selected Layer\n" +
                "Ctrl+T / Ctrl+I  Add Text / Add Image Layer\n" +
                "Delete           Remove Selected Layer / Cut\n" +
                "Ctrl+S           Save Directly onto Same Clip\n" +
                "Ctrl+M / Ctrl+E  Open Export Dialog";
            MessageBox.Show(this, msg, "Solo Editor — Shortcuts", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void ExtractAllWaveformsAsync()
        {
            if (_project == null || _project.Source == null) return;
            var projSnapshot = _project;
            string pathSnapshot = projSnapshot.Source.FilePath;
            foreach (var tr in projSnapshot.Source.AudioTracks)
            {
                var track = tr;
                var peaks = await WaveformService.ExtractTrackPeaksAsync(pathSnapshot, track.AudioOrderIndex, 900);
                if (_project == projSnapshot)
                {
                    track.WaveformPeaks = peaks;
                    _timeline.Redraw();
                }
            }
        }

        private void HandleTimelineQuickAction(string cmd)
        {
            if (_project == null || string.IsNullOrEmpty(cmd)) return;
            if (cmd == "trim_in") SetTrimStart(_lastMpvTime);
            else if (cmd == "trim_out") SetTrimEnd(_lastMpvTime);
            else if (cmd == "cut_toggle")
            {
                if (_pendingCutIn < 0) MarkCutIn(_lastMpvTime);
                else MarkCutOutAndAdd(_lastMpvTime);
            }
            else if (cmd == "add_text") { _tabs.SelectedIndex = 1; AddNewTextOverlay(); }
            else if (cmd == "add_img") { _tabs.SelectedIndex = 2; AddNewImageOverlay(); }
            else if (cmd == "add_blur") { _tabs.SelectedIndex = 3; AddNewBlurBox(); }
            else if (cmd == "duplicate") DuplicateSelectedLayer();
            else if (cmd.StartsWith("mute_audio:"))
            {
                int idx;
                if (int.TryParse(cmd.Substring("mute_audio:".Length), out idx))
                {
                    string lbl = "Track " + (idx + 1);
                    foreach (var tr in _project.Source.AudioTracks)
                        if (tr.AudioOrderIndex == idx && !string.IsNullOrWhiteSpace(tr.Title)) lbl = tr.Title;
                    _project.AudioMutes.Add(new AudioMuteRange
                    {
                        TargetTrackIndex = idx,
                        TrackLabel = lbl,
                        StartSec = _lastMpvTime,
                        EndSec = Math.Min(_project.Source.DurationSec, _lastMpvTime + 3.0)
                    });
                    RefreshAllLists();
                }
            }
        }

        private void HandleOverlayContextAction(string id, string action)
        {
            OnOverlayItemSelected(id);
            if (action == "Scale" || action == "Position" || action == "Opacity")
            {
                _timeline.TogglePropertyDrawer(action);
            }
            else if (action == "Duplicate")
            {
                DuplicateSelectedLayer();
            }
            else if (action == "Delete")
            {
                DeleteLayerById(id);
            }
        }

        private void DuplicateSelectedLayer()
        {
            if (_project == null) return;
            string sel = _timeline.SelectedId;
            if (string.IsNullOrEmpty(sel)) return;

            foreach (var t in _project.Texts)
            {
                if (t.Id == sel)
                {
                    var copy = new TextOverlay
                    {
                        Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize,
                        ColorHex = t.ColorHex, OutlineColorHex = t.OutlineColorHex, OutlineSize = t.OutlineSize,
                        BgColorHex = t.BgColorHex, BgOpacity = t.BgOpacity, Bold = t.Bold, Italic = t.Italic,
                        XNorm = Math.Min(0.85, t.XNorm + 0.04), YNorm = Math.Min(0.85, t.YNorm + 0.04),
                        WidthNorm = t.WidthNorm, HeightNorm = t.HeightNorm, StartSec = t.StartSec, EndSec = t.EndSec
                    };
                    _project.Texts.Add(copy);
                    OnOverlayItemSelected(copy.Id);
                    RefreshAllLists();
                    return;
                }
            }
            foreach (var im in _project.Images)
            {
                if (im.Id == sel)
                {
                    var copy = new ImageOverlay
                    {
                        FilePath = im.FilePath, FileName = im.FileName,
                        XNorm = Math.Min(0.85, im.XNorm + 0.04), YNorm = Math.Min(0.85, im.YNorm + 0.04),
                        WidthNorm = im.WidthNorm, HeightNorm = im.HeightNorm, Opacity = im.Opacity,
                        StartSec = im.StartSec, EndSec = im.EndSec
                    };
                    _project.Images.Add(copy);
                    OnOverlayItemSelected(copy.Id);
                    RefreshAllLists();
                    return;
                }
            }
            foreach (var bl in _project.Blurs)
            {
                if (bl.Id == sel)
                {
                    var copy = new BlurBox
                    {
                        XNorm = Math.Min(0.85, bl.XNorm + 0.04), YNorm = Math.Min(0.85, bl.YNorm + 0.04),
                        WidthNorm = bl.WidthNorm, HeightNorm = bl.HeightNorm, Strength = bl.Strength,
                        StartSec = bl.StartSec, EndSec = bl.EndSec
                    };
                    _project.Blurs.Add(copy);
                    OnOverlayItemSelected(copy.Id);
                    RefreshAllLists();
                    return;
                }
            }
        }

        private void DeleteLayerById(string id)
        {
            if (_project == null || string.IsNullOrEmpty(id)) return;
            _project.Texts.RemoveAll(t => t.Id == id);
            _project.Images.RemoveAll(i => i.Id == id);
            _project.Blurs.RemoveAll(b => b.Id == id);
            _project.AudioMutes.RemoveAll(m => m.Id == id);
            _timeline.SetSelectedLayer("MASTER_VIDEO");
            RefreshAllLists();
        }

        private void SetSelectedLayerInOrOut(bool isIn)
        {
            if (_project == null) return;
            string id = _timeline.SelectedId;
            if (string.IsNullOrEmpty(id) || id == "MASTER_VIDEO")
            {
                if (isIn) SetTrimStart(_lastMpvTime);
                else SetTrimEnd(_lastMpvTime);
                return;
            }
            foreach (var t in _project.Texts)
            {
                if (t.Id == id)
                {
                    if (isIn) t.StartSec = Math.Min(_lastMpvTime, t.EndSec - 0.15);
                    else t.EndSec = Math.Max(t.StartSec + 0.15, _lastMpvTime);
                    RefreshAllLists();
                    return;
                }
            }
            foreach (var im in _project.Images)
            {
                if (im.Id == id)
                {
                    if (isIn) im.StartSec = Math.Min(_lastMpvTime, im.EndSec - 0.15);
                    else im.EndSec = Math.Max(im.StartSec + 0.15, _lastMpvTime);
                    RefreshAllLists();
                    return;
                }
            }
            foreach (var bl in _project.Blurs)
            {
                if (bl.Id == id)
                {
                    if (isIn) bl.StartSec = Math.Min(_lastMpvTime, bl.EndSec - 0.15);
                    else bl.EndSec = Math.Max(bl.StartSec + 0.15, _lastMpvTime);
                    RefreshAllLists();
                    return;
                }
            }
        }

        private async Task HandleDroppedFilesAsync(string[] files, Point? dropNormPos)
        {
            if (files == null || files.Length == 0 || _isSaving) return;

            var imageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp"
            };
            var mediaExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".mp4", ".mkv", ".avi", ".mov", ".webm", ".ts", ".flv", ".wmv", ".m4v", ".mp3", ".wav", ".flac", ".m4a"
            };

            string firstMedia = null;
            var droppedImages = new List<string>();

            foreach (var f in files)
            {
                if (string.IsNullOrWhiteSpace(f) || !File.Exists(f)) continue;
                string ext = Path.GetExtension(f);
                if (imageExts.Contains(ext)) droppedImages.Add(f);
                else if (mediaExts.Contains(ext) && firstMedia == null) firstMedia = f;
            }

            if (droppedImages.Count > 0 && _project != null)
            {
                foreach (var imgPath in droppedImages)
                {
                    double s = _lastMpvTime;
                    double e = Math.Min(_project.Source.DurationSec, s + 5.0);
                    if (e <= s + 0.2) { s = 0; e = _project.Source.DurationSec; }

                    double xNorm = dropNormPos.HasValue ? Math.Max(0.0, Math.Min(0.78, dropNormPos.Value.X - 0.11)) : 0.05;
                    double yNorm = dropNormPos.HasValue ? Math.Max(0.0, Math.Min(0.78, dropNormPos.Value.Y - 0.11)) : 0.05;

                    var img = new ImageOverlay
                    {
                        FilePath = imgPath,
                        FileName = Path.GetFileName(imgPath),
                        XNorm = xNorm,
                        YNorm = yNorm,
                        StartSec = s,
                        EndSec = e
                    };
                    _project.Images.Add(img);
                    if (_overlayWindow != null) _overlayWindow.SelectedItemId = img.Id;
                    _timeline.SetSelectedLayer(img.Id);
                }
                _tabs.SelectedIndex = 2;
                RefreshAllLists();
                _lstImages.SelectedIndex = _project.Images.Count - 1;
                _lblCutStatus.Text = string.Format("Added {0} image overlay(s) via Drag & Drop!", droppedImages.Count);
                _lblCutStatus.Foreground = DarkTheme.Success;
                return;
            }

            if (firstMedia != null)
            {
                await LoadNewClipAsync(firstMedia);
            }
        }

        private async Task LoadNewClipAsync(string newPath)
        {
            try
            {
                if (_mpv != null) _mpv.Pause();
                _lblCutStatus.Text = "Loading dropped media...";
                _lblCutStatus.Foreground = DarkTheme.AccentLight;

                MediaInfo newInfo = await Task.Run(() => MediaProbeService.Probe(newPath));
                _inputFilePath = newPath;
                _project = new EditorProject(newInfo);
                _timeline.SetProject(_project);
                _pendingCutIn = -1;

                _lblHeaderInfo.Text = string.Format("{0}  ({1}×{2} @ {3:0.#}fps)",
                    Path.GetFileName(newPath), newInfo.Width, newInfo.Height, newInfo.Fps);
                _lblSourceMetaCard.Text = string.Format("File: {0}\nResolution: {1}×{2} ({3:0.#} fps)\nVideo Bitrate: ~{4} kbps ({5})\nAudio Tracks: {6}",
                    Path.GetFileName(newPath), newInfo.Width, newInfo.Height, newInfo.Fps,
                    newInfo.VideoBitrateKbps, (newInfo.VideoCodec ?? "").ToUpperInvariant(), newInfo.AudioTracks.Count);

                PopulateAudioTracksUi();
                RefreshAllLists();

                if (_mpv != null)
                {
                    _mpv.LoadFile(newPath, 0);
                    _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);
                }
                _lastMpvTime = 0;
                RefreshTimeLabel();
                ExtractAllWaveformsAsync();
                _lblCutStatus.Text = "Loaded: " + Path.GetFileName(newPath);
                _lblCutStatus.Foreground = DarkTheme.Success;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to load dropped file:\n" + ex.Message, "Drag & Drop Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnMainKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

            if (ctrl && e.Key == Key.S)
            {
                var _ = SaveDirectInPlaceAsync();
                e.Handled = true;
            }
            else if (ctrl && (e.Key == Key.M || e.Key == Key.E))
            {
                OpenExportDialog();
                e.Handled = true;
            }
            else if (ctrl && shift && e.Key == Key.D)
            {
                if (_pendingCutIn < 0) MarkCutIn(_lastMpvTime);
                else MarkCutOutAndAdd(_lastMpvTime);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.D)
            {
                DuplicateSelectedLayer();
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.C)
            {
                if (_pendingCutIn < 0) MarkCutIn(_lastMpvTime);
                else MarkCutOutAndAdd(_lastMpvTime);
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.S)
            {
                _timeline.TogglePropertyDrawer("Scale");
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.P)
            {
                _timeline.TogglePropertyDrawer("Position");
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.T)
            {
                _timeline.TogglePropertyDrawer("Opacity");
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.R)
            {
                _timeline.TogglePropertyDrawer("Rotation");
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.OemOpenBrackets)
            {
                SetSelectedLayerInOrOut(true);
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.OemCloseBrackets)
            {
                SetSelectedLayerInOrOut(false);
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.T)
            {
                _tabs.SelectedIndex = 1;
                AddNewTextOverlay();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.I)
            {
                _tabs.SelectedIndex = 2;
                AddNewImageOverlay();
                e.Handled = true;
            }
            else if (e.Key == Key.B)
            {
                SetTrimStart(_lastMpvTime);
                e.Handled = true;
            }
            else if (e.Key == Key.N)
            {
                SetTrimEnd(_lastMpvTime);
                e.Handled = true;
            }
            else if (e.Key == Key.Space || e.Key == Key.K)
            {
                if (_mpv != null) _mpv.TogglePause();
                e.Handled = true;
            }
            else if (e.Key == Key.J)
            {
                if (_mpv != null) _mpv.SeekRelative(-2);
                e.Handled = true;
            }
            else if (e.Key == Key.L)
            {
                if (_mpv != null)
                {
                    if (_mpv.IsPaused) { _mpv.SetSpeed(1.0); _mpv.Play(); }
                    else _mpv.SetSpeed(2.0);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.PageDown || (ctrl && e.Key == Key.Right) || e.Key == Key.OemPeriod)
            {
                if (_mpv != null) { if (shift) _mpv.SeekRelative(5); else _mpv.FrameStep(); }
                e.Handled = true;
            }
            else if (e.Key == Key.PageUp || (ctrl && e.Key == Key.Left) || e.Key == Key.OemComma)
            {
                if (_mpv != null) { if (shift) _mpv.SeekRelative(-5); else _mpv.FrameBackStep(); }
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                if (_mpv != null) _mpv.SeekRelative(shift ? -1 : -5);
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                if (_mpv != null) _mpv.SeekRelative(shift ? 1 : 5);
                e.Handled = true;
            }
            else if (e.Key == Key.Home)
            {
                if (_mpv != null) _mpv.SeekAbsolute(0);
                e.Handled = true;
            }
            else if (e.Key == Key.End && _project != null)
            {
                if (_mpv != null) _mpv.SeekAbsolute(Math.Max(0, _project.Source.DurationSec - 0.1));
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                DeleteSelectedLayer();
                e.Handled = true;
            }
        }
    }
}
