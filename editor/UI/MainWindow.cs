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

        // Clips sequence & Speed UI
        private TextBlock _lblCutStatus;
        private ListBox _lstClips;
        private Slider _sldClipSpeed;
        private TextBlock _lblClipSpeed;
        private Slider _sldClipScale;
        private TextBlock _lblClipScale;
        private bool _updatingClipUi;

        // Undo / Redo & NLE playback tracking
        private readonly List<string> _undoStack = new List<string>();
        private readonly List<string> _redoStack = new List<string>();
        private Button _btnUndo, _btnRedo, _btnTlUndo, _btnTlRedo;
        private bool _isRestoringSnapshot;
        private string _pendingEditSnapshot;
        private double _currentTimelineTime;
        private string _activePreviewClipId;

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

        // Project Bin & Audio UI
        private TextBox _txtProjectSearch;
        private ListBox _lstProjectBin;
        private readonly List<ProjectBinAsset> _filteredBinItems = new List<ProjectBinAsset>();
        private StackPanel _pnlAudioTracks;
        private ComboBox _cmbMuteTrack;
        private TextBox _txtMuteStart, _txtMuteEnd;
        private ListBox _lstMutes;

        private TabControl _tabs;
        private RowDefinition _timelineRowDef;
        private Button _btnSave;
        private Button _btnExport;
        private bool _isSaving;
        private double _lastMpvTime;
        private bool _isSeekingCutSkip;
        private string _currentLoadedMpvFile;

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
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 200 }); // 3-column AE workspace
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });  // Horizontal GridSplitter (drag to resize timeline height)
            _timelineRowDef = new RowDefinition { Height = new GridLength(250), MinHeight = 140 };
            root.RowDefinitions.Add(_timelineRowDef); // AE Multi-Layer Timeline

            // --- 1. CUSTOM BORDERLESS TOP BAR (SOLO PLAYER STYLE + AE TOOLS) ---
            var topBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 0, 6, 0)
            };
            topBar.SetResourceReference(Border.BackgroundProperty, "BgHeaderBrush");
            topBar.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Brand + Composition Name (bounded, ellipsis to prevent any overlap)
            var brandStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), MaxWidth = 270 };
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
            appName.Margin = new Thickness(0, 0, 8, 0);
            _lblHeaderInfo = DarkTheme.MakeLabel("Loading...", true, 11);
            _lblHeaderInfo.MaxWidth = 160;
            _lblHeaderInfo.TextTrimming = TextTrimming.CharacterEllipsis;
            brandStack.Children.Add(logoPill);
            brandStack.Children.Add(appName);
            brandStack.Children.Add(_lblHeaderInfo);
            Grid.SetColumn(brandStack, 0);
            topGrid.Children.Add(brandStack);

            // Right: Theme Selector + Shortcuts + Reset + Save + Export + Window Controls
            var rightWinStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };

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
            Grid.SetColumn(rightWinStack, 2);
            topGrid.Children.Add(rightWinStack);

            // Center: CapCut / AE Quick Tools Bar (bounded safely in Column 1 with clip/scroll)
            var toolStrip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            _btnUndo = MakeTopToolBtn("", "Undo (Ctrl+Z)", false, false, DarkTheme.IconUndo);
            _btnUndo.Click += (s, e) => Undo();
            _btnRedo = MakeTopToolBtn("", "Redo (Ctrl+Y / Ctrl+Shift+Z)", false, false, DarkTheme.IconRedo);
            _btnRedo.Margin = new Thickness(0, 0, 8, 0);
            _btnRedo.Click += (s, e) => Redo();

            var tTrimS = MakeTopToolBtn("In [", "Trim clip start to playhead (Shortcut: B)");
            tTrimS.Click += (s, e) => TrimClipStartAtPlayhead();
            var tSplit = MakeTopToolBtn("Split", "Split clip at playhead into two clips (C or Ctrl+Shift+D)", false, false, DarkTheme.IconCut);
            tSplit.Click += (s, e) => SplitClipAtPlayhead();
            var tDup = MakeTopToolBtn("Duplicate", "Duplicate selected clip or layer (Ctrl+D)");
            tDup.Click += (s, e) => DuplicateSelectedLayer();
            var tDel = MakeTopToolBtn("Delete", "Delete selected clip or layer (Delete)", false, true);
            tDel.Click += (s, e) => DeleteSelectedLayer();
            var tTrimE = MakeTopToolBtn("] Out", "Trim clip end to playhead (Shortcut: N)");
            tTrimE.Margin = new Thickness(0, 0, 10, 0);
            tTrimE.Click += (s, e) => TrimClipEndAtPlayhead();

            var tText = MakeTopToolBtn("Text", "Add Text overlay (Ctrl+T)", false, false, DarkTheme.IconText);
            tText.Click += (s, e) => { _tabs.SelectedIndex = 1; AddNewTextOverlay(); };
            var tImg = MakeTopToolBtn("Image", "Add Image overlay (Ctrl+I)", false, false, DarkTheme.IconImage);
            tImg.Click += (s, e) => { _tabs.SelectedIndex = 2; AddNewImageOverlay(); };
            var tBlur = MakeTopToolBtn("Blur", "Add Blur box", false, false, DarkTheme.IconBlur);
            tBlur.Click += (s, e) => { _tabs.SelectedIndex = 3; AddNewBlurBox(); };
            var tCrop = MakeTopToolBtn("Crop", "Toggle visual crop frame", false, false, DarkTheme.IconCrop);
            tCrop.Click += (s, e) => { _tabs.SelectedIndex = 3; _chkCropEnable.IsChecked = !(_chkCropEnable.IsChecked == true); };

            toolStrip.Children.Add(_btnUndo);
            toolStrip.Children.Add(_btnRedo);
            toolStrip.Children.Add(tTrimS);
            toolStrip.Children.Add(tSplit);
            toolStrip.Children.Add(tDup);
            toolStrip.Children.Add(tDel);
            toolStrip.Children.Add(tTrimE);
            toolStrip.Children.Add(tText);
            toolStrip.Children.Add(tImg);
            toolStrip.Children.Add(tBlur);
            toolStrip.Children.Add(tCrop);

            var toolScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                Content = toolStrip
            };
            Grid.SetColumn(toolScroll, 1);
            topGrid.Children.Add(toolScroll);

            topBar.Child = topGrid;
            Grid.SetRow(topBar, 0);
            root.Children.Add(topBar);

            // --- 2. UPPER 3-COLUMN AFTER EFFECTS WORKSPACE ---
            var upperGrid = new Grid { Margin = new Thickness(2) };
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270), MinWidth = 210 });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 360 });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            upperGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(335), MinWidth = 260 });

            // Left AE Panel: Project Bin & Audio Mixer (AE Style Tabs)
            var leftContent = BuildLeftProjectAudioPanel();
            var leftFrame = DarkTheme.MakeAePanelFrame("Project", leftContent);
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
            var hSplit = new GridSplitter { Height = 6, VerticalAlignment = VerticalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.SizeNS };
            hSplit.SetResourceReference(Control.BackgroundProperty, "BgWindowBrush");
            Grid.SetRow(hSplit, 2);
            root.Children.Add(hSplit);

            // --- 3. BOTTOM FULL-WIDTH AFTER EFFECTS / CAPCUT TIMELINE ---
            _timeline = new TimelineControl();
            _timeline.SeekRequested += t => SeekTimelineTo(t);
            _timeline.BeforeEditMutation += () => PushUndoSnapshot();
            _timeline.LayerSelected += id => OnOverlayItemSelected(id);
            _timeline.LayersModified += () => { RefreshAllLists(); };
            _timeline.AudioMixChanged += () => { if (_mpv != null && _project != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks); };
            _timeline.QuickActionRequested += cmd => HandleTimelineQuickAction(cmd);

            var tlHeaderTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lblCutStatus = DarkTheme.MakeLabel("Click clip • C = Split • Ctrl+Z = Undo • Drag edges to trim", true, 10.5);
            _lblCutStatus.Margin = new Thickness(0, 0, 10, 0);

            _btnTlUndo = DarkTheme.MakeButton("", false, false, DarkTheme.IconUndo);
            _btnTlUndo.ToolTip = "Undo (Ctrl+Z)";
            _btnTlUndo.Padding = new Thickness(6, 2, 6, 2);
            _btnTlUndo.Margin = new Thickness(0, 0, 3, 0);
            _btnTlUndo.Click += (s, e) => Undo();

            _btnTlRedo = DarkTheme.MakeButton("", false, false, DarkTheme.IconRedo);
            _btnTlRedo.ToolTip = "Redo (Ctrl+Y)";
            _btnTlRedo.Padding = new Thickness(6, 2, 6, 2);
            _btnTlRedo.Margin = new Thickness(0, 0, 6, 0);
            _btnTlRedo.Click += (s, e) => Redo();

            var tlTrimS = DarkTheme.MakeButton("In [", false, false);
            tlTrimS.ToolTip = "Trim clip start to playhead (B)";
            tlTrimS.Padding = new Thickness(7, 2, 7, 2);
            tlTrimS.FontSize = 10.5;
            tlTrimS.Margin = new Thickness(0, 0, 4, 0);
            tlTrimS.Click += (s, e) => TrimClipStartAtPlayhead();

            var tlSplit = DarkTheme.MakeButton("Split", false, false, DarkTheme.IconCut);
            tlSplit.ToolTip = "Split clip at playhead (C or Ctrl+Shift+D)";
            tlSplit.Padding = new Thickness(7, 2, 7, 2);
            tlSplit.FontSize = 10.5;
            tlSplit.Margin = new Thickness(0, 0, 4, 0);
            tlSplit.Click += (s, e) => SplitClipAtPlayhead();

            var tlDup = DarkTheme.MakeButton("Duplicate", false, false);
            tlDup.ToolTip = "Duplicate selected clip or layer (Ctrl+D)";
            tlDup.Padding = new Thickness(7, 2, 7, 2);
            tlDup.FontSize = 10.5;
            tlDup.Margin = new Thickness(0, 0, 4, 0);
            tlDup.Click += (s, e) => DuplicateSelectedLayer();

            var tlDel = DarkTheme.MakeButton("Delete", false, true);
            tlDel.ToolTip = "Delete selected clip or layer (Delete)";
            tlDel.Padding = new Thickness(7, 2, 7, 2);
            tlDel.FontSize = 10.5;
            tlDel.Margin = new Thickness(0, 0, 4, 0);
            tlDel.Click += (s, e) => DeleteSelectedLayer();

            var tlTrimE = DarkTheme.MakeButton("] Out", false, false);
            tlTrimE.ToolTip = "Trim clip end to playhead (N)";
            tlTrimE.Padding = new Thickness(7, 2, 7, 2);
            tlTrimE.FontSize = 10.5;
            tlTrimE.Margin = new Thickness(0, 0, 8, 0);
            tlTrimE.Click += (s, e) => TrimClipEndAtPlayhead();

            var tlWave = DarkTheme.MakeButton("Waveforms", false, false);
            tlWave.ToolTip = "Toggle Audio Waveforms in Timeline";
            tlWave.Padding = new Thickness(7, 2, 7, 2);
            tlWave.FontSize = 10.5;
            tlWave.Margin = new Thickness(0, 0, 4, 0);
            tlWave.Click += (s, e) => { _timeline.ShowWaveforms = !_timeline.ShowWaveforms; _timeline.Redraw(); };

            var tlExpand = DarkTheme.MakeButton("⇕ Tall", false, false);
            tlExpand.ToolTip = "Expand / Collapse Timeline Height (or drag top divider)";
            tlExpand.Padding = new Thickness(7, 2, 7, 2);
            tlExpand.FontSize = 10.5;
            tlExpand.Click += (s, e) =>
            {
                if (_timelineRowDef == null) return;
                bool isTall = _timelineRowDef.Height.Value > 330;
                _timelineRowDef.Height = new GridLength(isTall ? 250 : 420);
                tlExpand.Content = isTall ? "⇕ Tall" : "⇕ Normal";
                if (_timeline != null) _timeline.Redraw();
            };

            tlHeaderTools.Children.Add(_lblCutStatus);
            tlHeaderTools.Children.Add(_btnTlUndo);
            tlHeaderTools.Children.Add(_btnTlRedo);
            tlHeaderTools.Children.Add(tlTrimS);
            tlHeaderTools.Children.Add(tlSplit);
            tlHeaderTools.Children.Add(tlDup);
            tlHeaderTools.Children.Add(tlDel);
            tlHeaderTools.Children.Add(tlTrimE);
            tlHeaderTools.Children.Add(tlWave);
            tlHeaderTools.Children.Add(tlExpand);

            var tlFrame = DarkTheme.MakeAePanelFrame("Timeline", _timeline, tlHeaderTools);
            tlFrame.Margin = new Thickness(4, 0, 4, 4);
            Grid.SetRow(tlFrame, 3);
            root.Children.Add(tlFrame);

            _outerWindowBorder.Child = root;
            Content = _outerWindowBorder;
        }

        private UIElement BuildLeftProjectAudioPanel()
        {
            var leftTabs = new TabControl
            {
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2)
            };
            leftTabs.SetResourceReference(Control.BackgroundProperty, "BgPanelBrush");

            // --- TAB 1: AFTER EFFECTS PROJECT BIN (Clips, Images, Audio) ---
            var binGrid = new Grid { Margin = new Thickness(6) };
            binGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search row
            binGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Column header
            binGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Assets list
            binGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Bottom AE bar

            var searchDock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var lblHint = DarkTheme.MakeLabel("8 bpc", true, 10);
            lblHint.VerticalAlignment = VerticalAlignment.Center;
            lblHint.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(lblHint, Dock.Right);
            searchDock.Children.Add(lblHint);

            _txtProjectSearch = DarkTheme.MakeTextBox("");
            _txtProjectSearch.ToolTip = "Search clips, images & audio assets";
            _txtProjectSearch.Tag = "Search";
            _txtProjectSearch.TextChanged += (s, e) => RefreshProjectBin();
            searchDock.Children.Add(_txtProjectSearch);
            Grid.SetRow(searchDock, 0);
            binGrid.Children.Add(searchDock);

            var colHdr = new DockPanel { Margin = new Thickness(4, 0, 4, 4) };
            var typeHdr = DarkTheme.MakeLabel("Type", true, 10, true);
            typeHdr.Width = 64;
            DockPanel.SetDock(typeHdr, Dock.Right);
            colHdr.Children.Add(typeHdr);
            colHdr.Children.Add(DarkTheme.MakeLabel("Name", true, 10, true));
            Grid.SetRow(colHdr, 1);
            binGrid.Children.Add(colHdr);

            _lstProjectBin = new ListBox
            {
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 6)
            };
            _lstProjectBin.SetResourceReference(Control.BackgroundProperty, "BgInputBrush");
            _lstProjectBin.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            _lstProjectBin.SetResourceReference(Control.BorderBrushProperty, "BorderBrushRes");
            _lstProjectBin.MouseDoubleClick += (s, e) => AddSelectedBinAssetToTimeline();
            Grid.SetRow(_lstProjectBin, 2);
            binGrid.Children.Add(_lstProjectBin);

            var binFoot = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var btnImport = DarkTheme.MakeButton("+ Import", true, false);
            btnImport.ToolTip = "Import Images or Video Clips into Project Bin";
            btnImport.Padding = new Thickness(8, 3, 8, 3);
            btnImport.Margin = new Thickness(0, 0, 4, 0);
            btnImport.Click += async (s, e) => await ImportFilesToProjectBinAsync();

            var btnUse = DarkTheme.MakeButton("+ Timeline", false, false);
            btnUse.ToolTip = "Place selected image or media on Timeline at playhead";
            btnUse.Padding = new Thickness(8, 3, 8, 3);
            btnUse.Margin = new Thickness(0, 0, 4, 0);
            btnUse.Click += (s, e) => AddSelectedBinAssetToTimeline();

            var btnDelBin = DarkTheme.MakeButton("Del", false, true);
            btnDelBin.ToolTip = "Remove imported item from Project Bin";
            btnDelBin.Padding = new Thickness(7, 3, 7, 3);
            btnDelBin.Click += (s, e) => DeleteSelectedBinAsset();
            DockPanel.SetDock(btnDelBin, Dock.Right);

            binFoot.Children.Add(btnDelBin);
            binFoot.Children.Add(btnImport);
            binFoot.Children.Add(btnUse);
            Grid.SetRow(binFoot, 3);
            binGrid.Children.Add(binFoot);

            leftTabs.Items.Add(new TabItem { Header = "Project", Content = binGrid });

            // --- TAB 2: AUDIO MIXER & SOURCE INFO ---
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
            bM1.Click += (s, e) => { _txtMuteStart.Text = TimeFormat.Invariant(_currentTimelineTime); };
            var bM2 = DarkTheme.MakeButton("Out");
            bM2.Padding = new Thickness(7, 3, 7, 3);
            bM2.Margin = new Thickness(0, 0, 4, 0);
            bM2.Click += (s, e) => { _txtMuteEnd.Text = TimeFormat.Invariant(_currentTimelineTime); };
            var bAddMute = DarkTheme.MakeButton("+ Mute", true);
            bAddMute.Padding = new Thickness(8, 3, 8, 3);
            bAddMute.Click += (s, e) =>
            {
                double st, en;
                if (double.TryParse(_txtMuteStart.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out st) &&
                    double.TryParse(_txtMuteEnd.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out en) &&
                    en > st + 0.05)
                {
                    PushUndoSnapshot();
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
                if (idx >= 0 && idx < _project.AudioMutes.Count)
                {
                    PushUndoSnapshot();
                    _project.AudioMutes.RemoveAt(idx);
                    RefreshAllLists();
                }
            };
            muteCard.Children.Add(btnDelMute);
            sp.Children.Add(DarkTheme.MakeCard(muteCard));

            scroll.Content = sp;
            leftTabs.Items.Add(new TabItem { Header = "Audio Mixer", Content = scroll });
            return leftTabs;
        }

        private void RefreshProjectBin()
        {
            if (_lstProjectBin == null || _project == null) return;
            string q = (_txtProjectSearch != null ? (_txtProjectSearch.Text ?? "").Trim() : "").ToLowerInvariant();
            _filteredBinItems.Clear();
            _lstProjectBin.Items.Clear();

            foreach (var asset in _project.BinAssets)
            {
                if (!string.IsNullOrEmpty(q) &&
                    !(asset.Name ?? "").ToLowerInvariant().Contains(q) &&
                    !(asset.Kind ?? "").ToLowerInvariant().Contains(q))
                {
                    continue;
                }
                _filteredBinItems.Add(asset);

                var row = new DockPanel { Margin = new Thickness(2, 3, 2, 3), LastChildFill = true };
                Brush badgeColor = DarkTheme.AccentLight;
                string shortKind = asset.Kind ?? "Media";
                if (shortKind == "Composition") badgeColor = DarkTheme.Warning;
                else if (shortKind == "Image") badgeColor = DarkTheme.CyanLayer;
                else if (shortKind == "Audio") badgeColor = DarkTheme.Success;

                var dot = new System.Windows.Shapes.Rectangle
                {
                    Width = 8,
                    Height = 8,
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = badgeColor,
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);

                var typeLbl = DarkTheme.MakeLabel(shortKind, true, 9.5);
                typeLbl.Width = 64;
                typeLbl.TextAlignment = TextAlignment.Right;
                typeLbl.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(typeLbl, Dock.Right);
                row.Children.Add(typeLbl);

                var nameLbl = new TextBlock
                {
                    Text = asset.Name,
                    Foreground = DarkTheme.TextPrimary,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = (asset.Name ?? "") + "\n" + (asset.Details ?? ""),
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(nameLbl);
                _lstProjectBin.Items.Add(row);
            }
        }

        private async Task ImportFilesToProjectBinAsync()
        {
            if (_project == null) return;
            var dlg = new OpenFileDialog
            {
                Title = "Import Media or Images to Project Bin",
                Multiselect = true,
                Filter = "Media & Images (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.mp4;*.mkv;*.mov;*.avi;*.webm;*.mp3;*.wav)|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.mp4;*.mkv;*.mov;*.avi;*.webm;*.mp3;*.wav|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;
            await HandleDroppedFilesAsync(dlg.FileNames, null);
        }

        private async void AddSelectedBinAssetToTimeline()
        {
            if (_project == null || _lstProjectBin == null) return;
            int idx = _lstProjectBin.SelectedIndex;
            if (idx < 0 || idx >= _filteredBinItems.Count) return;
            var asset = _filteredBinItems[idx];

            if (asset.Kind == "Image" && !string.IsNullOrEmpty(asset.FilePath) && File.Exists(asset.FilePath))
            {
                PushUndoSnapshot();
                double total = _project.ComputeTotalOutputDuration();
                double s = _currentTimelineTime;
                double e = Math.Min(Math.Max(total, _project.ComputeRulerDuration()), s + 5.0);
                if (e <= s + 0.2) { s = 0; e = Math.Max(5.0, total); }

                var img = new ImageOverlay
                {
                    FilePath = asset.FilePath,
                    FileName = asset.Name,
                    StartSec = s,
                    EndSec = e
                };
                _project.Images.Add(img);
                if (_overlayWindow != null) _overlayWindow.SelectedItemId = img.Id;
                _timeline.SetSelectedLayer(img.Id);
                _tabs.SelectedIndex = 2;
                RefreshAllLists();
                _lstImages.SelectedIndex = _project.Images.Count - 1;
                _lblCutStatus.Text = "Added image '" + asset.Name + "' to Timeline!";
                _lblCutStatus.Foreground = DarkTheme.Success;
            }
            else if (asset.Kind == "Video" && !string.IsNullOrEmpty(asset.FilePath) && File.Exists(asset.FilePath))
            {
                if (string.Equals(asset.FilePath, _inputFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    PushUndoSnapshot();
                    double nextStart = _project.Clips.Count > 0 ? _project.Clips[_project.Clips.Count - 1].TimelineEnd : 0.0;
                    var clone = new VideoClipItem
                    {
                        SourceStart = 0.0,
                        SourceEnd = _project.Source.DurationSec,
                        TimelineStart = nextStart,
                        Speed = 1.0,
                        ScalePercent = 100.0
                    };
                    _project.Clips.Add(clone);
                    _timeline.SetSelectedLayer(clone.Id);
                    RefreshAllLists();
                    _lblCutStatus.Text = "Inserted video clip copy onto Timeline!";
                    _lblCutStatus.Foreground = DarkTheme.Success;
                }
                else
                {
                    await AppendVideoFileToProjectAsync(asset.FilePath);
                }
            }
        }

        private void DeleteSelectedBinAsset()
        {
            if (_project == null || _lstProjectBin == null) return;
            int idx = _lstProjectBin.SelectedIndex;
            if (idx < 0 || idx >= _filteredBinItems.Count) return;
            var asset = _filteredBinItems[idx];
            if (asset.Kind != "Image")
            {
                _lblCutStatus.Text = "Built-in source items stay in Project Bin.";
                _lblCutStatus.Foreground = DarkTheme.Warning;
                return;
            }
            _project.BinAssets.Remove(asset);
            RefreshProjectBin();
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

            var clipCard = new StackPanel();
            clipCard.Children.Add(DarkTheme.MakeLabel("Timeline Clips (CapCut NLE)", false, 12, true));
            _lstClips = new ListBox { Height = 122, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 6, 0, 6) };
            _lstClips.SelectionChanged += (s, e) => LoadSelectedClipToForm();
            clipCard.Children.Add(_lstClips);

            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var btnSplit = DarkTheme.MakeButton("Split (C)", true, false, DarkTheme.IconCut);
            btnSplit.Margin = new Thickness(0, 0, 4, 0);
            btnSplit.Click += (s, e) => SplitClipAtPlayhead();

            var btnDupClip = DarkTheme.MakeButton("Duplicate");
            btnDupClip.Margin = new Thickness(0, 0, 4, 0);
            btnDupClip.Click += (s, e) => DuplicateSelectedClipFromInspector();

            var btnDelClip = DarkTheme.MakeButton("Delete Clip", false, true);
            btnDelClip.Click += (s, e) => DeleteSelectedClipFromInspector();
            row1.Children.Add(btnSplit);
            row1.Children.Add(btnDupClip);
            row1.Children.Add(btnDelClip);
            clipCard.Children.Add(row1);

            var row2 = new StackPanel { Orientation = Orientation.Horizontal };
            var btnMoveL = DarkTheme.MakeButton("Move Left");
            btnMoveL.Margin = new Thickness(0, 0, 4, 0);
            btnMoveL.Click += (s, e) => MoveSelectedClipOrder(-1);
            var btnMoveR = DarkTheme.MakeButton("Move Right");
            btnMoveR.Click += (s, e) => MoveSelectedClipOrder(1);
            row2.Children.Add(btnMoveL);
            row2.Children.Add(btnMoveR);
            clipCard.Children.Add(row2);
            sp.Children.Add(DarkTheme.MakeCard(clipCard));

            var spdBox = new StackPanel();
            spdBox.Children.Add(DarkTheme.MakeLabel("Selected Clip Speed & Scale", false, 12, true));
            var spdRow = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            spdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            spdRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            _sldClipSpeed = DarkTheme.MakeSlider(0.25, 4.0, 1.0, 0.05);
            _lblClipSpeed = DarkTheme.MakeLabel("1.00x", false, 12, true);
            _sldClipSpeed.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldClipSpeed.ValueChanged += (s, e) =>
            {
                if (_updatingClipUi || _project == null) return;
                var clip = GetTargetSelectedClip();
                if (clip == null) return;
                double v = Math.Round(_sldClipSpeed.Value * 20.0) / 20.0;
                clip.Speed = v;
                _lblClipSpeed.Text = string.Format("{0:0.00}x", v);
                _project.RecalculateClipLayout();
                if (_mpv != null && _chkPreviewEdits.IsChecked == true && _activePreviewClipId == clip.Id)
                    _mpv.SetSpeed(v);
                UpdateClipListEntry(clip);
                RefreshTimeLabel();
                _timeline.Redraw();
            };
            Grid.SetColumn(_sldClipSpeed, 0);
            Grid.SetColumn(_lblClipSpeed, 1);
            spdRow.Children.Add(_sldClipSpeed);
            spdRow.Children.Add(_lblClipSpeed);
            spdBox.Children.Add(spdRow);

            var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            foreach (double pv in new[] { 0.5, 1.0, 1.5, 2.0, 3.0 })
            {
                double val = pv;
                var b = DarkTheme.MakeButton(val + "x");
                b.Margin = new Thickness(0, 0, 4, 0);
                b.Click += (s, e) => { PushUndoSnapshot(); _sldClipSpeed.Value = val; };
                presets.Children.Add(b);
            }
            spdBox.Children.Add(presets);

            spdBox.Children.Add(DarkTheme.MakeLabel("Clip Zoom / Scale (S):", true, 11));
            var sclRow = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            sclRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sclRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            _sldClipScale = DarkTheme.MakeSlider(100, 250, 100, 2);
            _lblClipScale = DarkTheme.MakeLabel("100%", false, 11.5, true);
            _sldClipScale.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldClipScale.ValueChanged += (s, e) =>
            {
                if (_updatingClipUi || _project == null) return;
                var clip = GetTargetSelectedClip();
                if (clip == null) return;
                clip.ScalePercent = Math.Round(_sldClipScale.Value);
                _lblClipScale.Text = string.Format("{0:0}%", clip.ScalePercent);
                UpdateClipListEntry(clip);
                _timeline.Redraw();
            };
            Grid.SetColumn(_sldClipScale, 0);
            Grid.SetColumn(_lblClipScale, 1);
            sclRow.Children.Add(_sldClipScale);
            sclRow.Children.Add(_lblClipScale);
            spdBox.Children.Add(sclRow);

            var btnResetClipScale = DarkTheme.MakeButton("Reset Zoom 100%");
            btnResetClipScale.Click += (s, e) => { PushUndoSnapshot(); _sldClipScale.Value = 100; };
            spdBox.Children.Add(btnResetClipScale);

            sp.Children.Add(DarkTheme.MakeCard(spdBox));
            return MakeTab("Clips / Speed", sp);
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
                if (idx >= 0 && idx < _project.Texts.Count) { PushUndoSnapshot(); _project.Texts.RemoveAt(idx); RefreshAllLists(); }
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
            HookTextUndoSession(_txtOverlayContent);
            _txtOverlayContent.TextChanged += (s, e) => SaveFormToSelectedText();
            form.Children.Add(_txtOverlayContent);

            form.Children.Add(DarkTheme.MakeLabel("Font Family:", true, 11));
            _cmbTextFont = DarkTheme.MakeComboBox();
            foreach (var ff in Fonts.SystemFontFamilies.OrderBy(f => f.Source))
                _cmbTextFont.Items.Add(ff.Source);
            _cmbTextFont.SelectedItem = "Segoe UI";
            _cmbTextFont.DropDownOpened += (s, e) => { if (!_updatingTextUi) PushUndoSnapshot(); };
            _cmbTextFont.SelectionChanged += (s, e) => SaveFormToSelectedText();
            _cmbTextFont.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_cmbTextFont);

            form.Children.Add(DarkTheme.MakeLabel("Font Size:", true, 11));
            _sldTextSize = DarkTheme.MakeSlider(16, 140, 48, 2);
            _sldTextSize.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldTextSize.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldTextSize.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldTextSize);

            var styleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _chkTextBold = DarkTheme.MakeCheckBox("Bold", true);
            _chkTextBold.Margin = new Thickness(0, 0, 10, 0);
            _chkTextBold.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _chkTextBold.Checked += (s, e) => SaveFormToSelectedText();
            _chkTextBold.Unchecked += (s, e) => SaveFormToSelectedText();

            _chkTextItalic = DarkTheme.MakeCheckBox("Italic", false);
            _chkTextItalic.Margin = new Thickness(0, 0, 10, 0);
            _chkTextItalic.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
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
            _sldOutlineSize.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldOutlineSize.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldOutlineSize.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldOutlineSize);

            form.Children.Add(DarkTheme.MakeLabel("Box Opacity:", true, 11));
            _sldBgOpacity = DarkTheme.MakeSlider(0, 1, 0, 0.05);
            _sldBgOpacity.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldBgOpacity.ValueChanged += (s, e) => SaveFormToSelectedText();
            _sldBgOpacity.Margin = new Thickness(0, 2, 0, 6);
            form.Children.Add(_sldBgOpacity);

            var timeRow = new Grid();
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtTextStart = DarkTheme.MakeTextBox("0");
            _txtTextEnd = DarkTheme.MakeTextBox("5");
            HookTextUndoSession(_txtTextStart);
            HookTextUndoSession(_txtTextEnd);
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
            bSt.Click += (s, e) => { PushUndoSnapshot(); _txtTextStart.Text = TimeFormat.Invariant(_currentTimelineTime); };
            var bEn = DarkTheme.MakeButton("Out = Now"); bEn.Margin = new Thickness(0, 0, 4, 0);
            bEn.Click += (s, e) => { PushUndoSnapshot(); _txtTextEnd.Text = TimeFormat.Invariant(_currentTimelineTime); };
            var bFull = DarkTheme.MakeButton("Full Clip");
            bFull.Click += (s, e) => { PushUndoSnapshot(); _txtTextStart.Text = "0"; _txtTextEnd.Text = TimeFormat.Invariant(_project.ComputeTotalOutputDuration()); };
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
                if (idx >= 0 && idx < _project.Images.Count) { PushUndoSnapshot(); _project.Images.RemoveAt(idx); RefreshAllLists(); }
            };
            top.Children.Add(btnAdd); top.Children.Add(btnDel);
            sp.Children.Add(top);

            _lstImages = new ListBox { Height = 82, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 6) };
            _lstImages.SelectionChanged += (s, e) => LoadSelectedImageToForm();
            sp.Children.Add(_lstImages);

            var form = new StackPanel();
            form.Children.Add(DarkTheme.MakeLabel("Opacity:", true, 11));
            _sldImgOpacity = DarkTheme.MakeSlider(0.1, 1.0, 1.0, 0.05);
            _sldImgOpacity.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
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
            HookTextUndoSession(_txtImgStart);
            HookTextUndoSession(_txtImgEnd);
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
            bSt.Click += (s, e) => { PushUndoSnapshot(); _txtImgStart.Text = TimeFormat.Invariant(_currentTimelineTime); };
            var bEn = DarkTheme.MakeButton("Out = Now"); bEn.Margin = new Thickness(0, 0, 4, 0);
            bEn.Click += (s, e) => { PushUndoSnapshot(); _txtImgEnd.Text = TimeFormat.Invariant(_currentTimelineTime); };
            var bFull = DarkTheme.MakeButton("Full Clip");
            bFull.Click += (s, e) => { PushUndoSnapshot(); _txtImgStart.Text = "0"; _txtImgEnd.Text = TimeFormat.Invariant(_project.ComputeTotalOutputDuration()); };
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
                if (idx >= 0 && idx < _project.Blurs.Count) { PushUndoSnapshot(); _project.Blurs.RemoveAt(idx); RefreshAllLists(); }
            };
            bTop.Children.Add(btnAddBlur); bTop.Children.Add(btnDelBlur);
            blurCard.Children.Add(bTop);

            _lstBlurs = new ListBox { Height = 60, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 0, 0, 6) };
            _lstBlurs.SelectionChanged += (s, e) => LoadSelectedBlurToForm();
            blurCard.Children.Add(_lstBlurs);

            blurCard.Children.Add(DarkTheme.MakeLabel("Blurriness:", true, 11));
            _sldBlurStrength = DarkTheme.MakeSlider(4, 45, 18, 1);
            _sldBlurStrength.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldBlurStrength.ValueChanged += (s, e) => SaveFormToSelectedBlur();
            blurCard.Children.Add(_sldBlurStrength);

            var btRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            btRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _txtBlurStart = DarkTheme.MakeTextBox("0");
            _txtBlurEnd = DarkTheme.MakeTextBox("5");
            HookTextUndoSession(_txtBlurStart);
            HookTextUndoSession(_txtBlurEnd);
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
            _chkCropEnable.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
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
            _cmbRotate.DropDownOpened += (s, e) => { if (!_updatingEffectUi) PushUndoSnapshot(); };
            _cmbRotate.SelectionChanged += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Crop.RotationDeg = _cmbRotate.SelectedIndex * 90; };
            _chkFlipH = DarkTheme.MakeCheckBox("Flip H", false); _chkFlipH.Margin = new Thickness(0, 0, 6, 0);
            _chkFlipH.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _chkFlipH.Checked += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Crop.FlipH = true; };
            _chkFlipH.Unchecked += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Crop.FlipH = false; };
            _chkFlipV = DarkTheme.MakeCheckBox("Flip V", false);
            _chkFlipV.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _chkFlipV.Checked += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Crop.FlipV = true; };
            _chkFlipV.Unchecked += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Crop.FlipV = false; };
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

            _sldBright.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldContrast.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldSat.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldFadeIn.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldFadeOut.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();

            _sldBright.ValueChanged += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Color.Brightness = _sldBright.Value; };
            _sldContrast.ValueChanged += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Color.Contrast = _sldContrast.Value; };
            _sldSat.ValueChanged += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Color.Saturation = _sldSat.Value; };
            _sldFadeIn.ValueChanged += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Color.FadeInSec = _sldFadeIn.Value; };
            _sldFadeOut.ValueChanged += (s, e) => { if (!_updatingEffectUi && _project != null) _project.Color.FadeOutSec = _sldFadeOut.Value; };

            colCard.Children.Add(DarkTheme.MakeLabel("Brightness:", true, 11)); colCard.Children.Add(_sldBright);
            colCard.Children.Add(DarkTheme.MakeLabel("Contrast:", true, 11)); colCard.Children.Add(_sldContrast);
            colCard.Children.Add(DarkTheme.MakeLabel("Saturation:", true, 11)); colCard.Children.Add(_sldSat);
            colCard.Children.Add(DarkTheme.MakeLabel("Fade In (s):", true, 11)); colCard.Children.Add(_sldFadeIn);
            colCard.Children.Add(DarkTheme.MakeLabel("Fade Out (s):", true, 11)); colCard.Children.Add(_sldFadeOut);

            var btnResetCol = DarkTheme.MakeButton("Reset Color & Fades");
            btnResetCol.Margin = new Thickness(0, 6, 0, 0);
            btnResetCol.Click += (s, e) =>
            {
                PushUndoSnapshot();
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
                PushUndoSnapshot();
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
                _lblHeaderInfo.ToolTip = _lblHeaderInfo.Text;
                _currentLoadedMpvFile = _inputFilePath;

                _lblSourceMetaCard.Text = string.Format("File: {0}\nResolution: {1}×{2} ({3:0.#} fps)\nVideo Bitrate: ~{4} kbps ({5})\nAudio Tracks: {6}",
                    Path.GetFileName(_inputFilePath),
                    info.Width, info.Height, info.Fps,
                    info.VideoBitrateKbps, (info.VideoCodec ?? "").ToUpperInvariant(),
                    info.AudioTracks.Count);

                PopulateAudioTracksUi();

                _overlayWindow = new OverlayCanvasWindow { Owner = this };
                _overlayWindow.BackgroundClicked += () => { if (_mpv != null) _mpv.TogglePause(); };
                _overlayWindow.BeforeOverlayDrag += () => PushUndoSnapshot();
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
                _activePreviewClipId = _project.Clips.Count > 0 ? _project.Clips[0].Id : null;
                _currentTimelineTime = _initialStartSec;
                UpdateUndoRedoButtons();
                RefreshAllLists();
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
                chk.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
                chk.Checked += (s, e) => { tr.Included = true; if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks); _timeline.Redraw(); };
                chk.Unchecked += (s, e) => { tr.Included = false; if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks); _timeline.Redraw(); };
                Grid.SetColumn(chk, 0);

                var txtName = DarkTheme.MakeTextBox(string.IsNullOrWhiteSpace(tr.Title) ? ("Track " + (tr.AudioOrderIndex + 1)) : tr.Title);
                txtName.ToolTip = "Audio Track Name (preserved in exported file)";
                HookTextUndoSession(txtName);
                txtName.TextChanged += (s, e) => { tr.Title = txtName.Text; _timeline.Redraw(); };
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
                sldVol.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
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
            if (_overlayWindow != null) _overlayWindow.RefreshOverlays(_project, _currentTimelineTime);
        }

        private void OnMpvTimeChanged(double sourceSec)
        {
            _lastMpvTime = sourceSec;
            if (_project == null || _project.Clips.Count == 0) return;

            if (_isSeekingCutSkip) return;

            VideoClipItem activeClip = FindClipById(_activePreviewClipId);
            if (activeClip == null) activeClip = _project.FindClipAtTimelineTime(_currentTimelineTime);
            if (activeClip == null) activeClip = _project.Clips[0];
            _activePreviewClipId = activeClip.Id;

            if (_chkPreviewEdits.IsChecked == true && _mpv != null && !_mpv.IsPaused)
            {
                if (sourceSec < activeClip.SourceStart - 0.08)
                {
                    JumpToClipSource(activeClip, activeClip.SourceStart);
                    return;
                }
                if (sourceSec >= activeClip.SourceEnd - 0.04)
                {
                    int idx = _project.Clips.IndexOf(activeClip);
                    if (idx >= 0 && idx + 1 < _project.Clips.Count)
                    {
                        var nextClip = _project.Clips[idx + 1];
                        _activePreviewClipId = nextClip.Id;
                        JumpToClipSource(nextClip, nextClip.SourceStart);
                        return;
                    }
                    else
                    {
                        _mpv.Pause();
                        var first = _project.Clips[0];
                        _activePreviewClipId = first.Id;
                        JumpToClipSource(first, first.SourceStart);
                        return;
                    }
                }
                _mpv.SetSpeed(activeClip.Speed);
            }

            _currentTimelineTime = ClipSourceToTimelineTime(activeClip, sourceSec);
            _timeline.UpdateTime(_currentTimelineTime);
            RefreshTimeLabel();
            RefreshOverlayNow();
        }

        private static double ClipSourceToTimelineTime(VideoClipItem clip, double sourceSec)
        {
            if (clip == null) return Math.Max(0.0, sourceSec);
            double srcOffset = Math.Max(0.0, Math.Min(clip.SourceDuration, sourceSec - clip.SourceStart));
            return clip.TimelineStart + srcOffset / Math.Max(0.25, clip.Speed);
        }

        private async void JumpToClipSource(VideoClipItem clip, double sourceSec)
        {
            if (clip == null || _mpv == null) return;
            _isSeekingCutSkip = true;
            _currentTimelineTime = ClipSourceToTimelineTime(clip, sourceSec);
            _timeline.UpdateTime(_currentTimelineTime);
            RefreshTimeLabel();
            RefreshOverlayNow();
            _mpv.SetSpeed(clip.Speed);

            string targetFile = (!string.IsNullOrEmpty(clip.SourceFilePath)) ? clip.SourceFilePath : (_project != null && _project.Source != null ? _project.Source.FilePath : null);
            if (!string.IsNullOrEmpty(targetFile) && !string.Equals(_currentLoadedMpvFile, targetFile, StringComparison.OrdinalIgnoreCase))
            {
                _mpv.LoadFile(targetFile, sourceSec);
                _currentLoadedMpvFile = targetFile;
            }
            else
            {
                _mpv.SeekAbsolute(sourceSec);
            }
            await Task.Delay(120);
            _isSeekingCutSkip = false;
        }

        private async void SeekTimelineTo(double timelineSec)
        {
            if (_project == null || _project.Clips.Count == 0) return;
            double total = Math.Max(_project.ComputeTotalOutputDuration(), _project.ComputeRulerDuration());
            double clamped = Math.Max(0, Math.Min(Math.Max(0, total - 0.01), timelineSec));
            _currentTimelineTime = clamped;
            VideoClipItem clip;
            double srcSec = _project.TimelineTimeToSourceTime(clamped, out clip);
            if (clip != null) _activePreviewClipId = clip.Id;
            else if (_project.Clips.Count > 0) srcSec = _project.Clips[0].SourceStart;
            _lastMpvTime = srcSec;
            _timeline.UpdateTime(_currentTimelineTime);
            RefreshTimeLabel();
            RefreshOverlayNow();
            if (_mpv != null)
            {
                _isSeekingCutSkip = true;
                string targetFile = (clip != null && !string.IsNullOrEmpty(clip.SourceFilePath)) ? clip.SourceFilePath : (_project != null && _project.Source != null ? _project.Source.FilePath : null);
                if (!string.IsNullOrEmpty(targetFile) && !string.Equals(_currentLoadedMpvFile, targetFile, StringComparison.OrdinalIgnoreCase))
                {
                    _mpv.LoadFile(targetFile, srcSec);
                    _currentLoadedMpvFile = targetFile;
                }
                else
                {
                    _mpv.SeekAbsolute(srcSec);
                }
                if (clip != null && _chkPreviewEdits.IsChecked == true) _mpv.SetSpeed(clip.Speed);
                await Task.Delay(120);
                _isSeekingCutSkip = false;
            }
        }

        private void RefreshTimeLabel()
        {
            if (_project == null) return;
            double outDur = _project.ComputeTotalOutputDuration();
            _lblTimeDisplay.Text = TimeFormat.FormatFull(_currentTimelineTime);
            _lblOutDuration.Text = string.Format(" / Out: {0} ({1} clip{2})",
                TimeFormat.FormatFull(outDur), _project.Clips.Count, _project.Clips.Count == 1 ? "" : "s");
        }

        private void PushUndoSnapshot()
        {
            if (_project == null || _isRestoringSnapshot) return;
            string snap = _project.SerializeSnapshot();
            if (_undoStack.Count > 0 && _undoStack[_undoStack.Count - 1] == snap) return;
            _undoStack.Add(snap);
            if (_undoStack.Count > 50) _undoStack.RemoveAt(0);
            _redoStack.Clear();
            UpdateUndoRedoButtons();
        }

        private void HookTextUndoSession(TextBox tb)
        {
            if (tb == null) return;
            tb.GotKeyboardFocus += (s, e) =>
            {
                if (_project != null && !_isRestoringSnapshot)
                    _pendingEditSnapshot = _project.SerializeSnapshot();
            };
            tb.LostKeyboardFocus += (s, e) =>
            {
                if (_project == null || _isRestoringSnapshot || string.IsNullOrEmpty(_pendingEditSnapshot)) return;
                string now = _project.SerializeSnapshot();
                if (now != _pendingEditSnapshot)
                {
                    _undoStack.Add(_pendingEditSnapshot);
                    if (_undoStack.Count > 50) _undoStack.RemoveAt(0);
                    _redoStack.Clear();
                    UpdateUndoRedoButtons();
                }
                _pendingEditSnapshot = null;
            };
        }

        private void UpdateUndoRedoButtons()
        {
            if (_btnUndo != null) { _btnUndo.IsEnabled = _undoStack.Count > 0; _btnUndo.Opacity = _undoStack.Count > 0 ? 1.0 : 0.4; }
            if (_btnRedo != null) { _btnRedo.IsEnabled = _redoStack.Count > 0; _btnRedo.Opacity = _redoStack.Count > 0 ? 1.0 : 0.4; }
            if (_btnTlUndo != null) { _btnTlUndo.IsEnabled = _undoStack.Count > 0; _btnTlUndo.Opacity = _undoStack.Count > 0 ? 1.0 : 0.4; }
            if (_btnTlRedo != null) { _btnTlRedo.IsEnabled = _redoStack.Count > 0; _btnTlRedo.Opacity = _redoStack.Count > 0 ? 1.0 : 0.4; }
        }

        private void Undo()
        {
            if (_project == null || _undoStack.Count == 0) return;
            _pendingEditSnapshot = null;
            _redoStack.Add(_project.SerializeSnapshot());
            string prev = _undoStack[_undoStack.Count - 1];
            _undoStack.RemoveAt(_undoStack.Count - 1);
            RestoreFromSnapshotString(prev, "Undid last edit");
        }

        private void Redo()
        {
            if (_project == null || _redoStack.Count == 0) return;
            _pendingEditSnapshot = null;
            _undoStack.Add(_project.SerializeSnapshot());
            string next = _redoStack[_redoStack.Count - 1];
            _redoStack.RemoveAt(_redoStack.Count - 1);
            RestoreFromSnapshotString(next, "Redid edit");
        }

        private void RestoreFromSnapshotString(string snap, string label)
        {
            _isRestoringSnapshot = true;
            _updatingEffectUi = true;
            try
            {
                _project.RestoreSnapshot(snap);
                _chkCropEnable.IsChecked = _project.Crop.Enabled;
                _cmbRotate.SelectedIndex = Math.Max(0, Math.Min(3, _project.Crop.RotationDeg / 90));
                _chkFlipH.IsChecked = _project.Crop.FlipH;
                _chkFlipV.IsChecked = _project.Crop.FlipV;
                _sldBright.Value = _project.Color.Brightness;
                _sldContrast.Value = _project.Color.Contrast;
                _sldSat.Value = _project.Color.Saturation;
                _sldFadeIn.Value = _project.Color.FadeInSec;
                _sldFadeOut.Value = _project.Color.FadeOutSec;

                PopulateAudioTracksUi();
                if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);
                double outDur = _project.ComputeTotalOutputDuration();
                if (_currentTimelineTime > outDur) _currentTimelineTime = Math.Max(0, outDur - 0.05);
                if (FindClipById(_timeline.SelectedId) == null && _project.Clips.Count > 0 && _timeline.SelectedId != null && _timeline.SelectedId.StartsWith("CLIP_"))
                    _timeline.SetSelectedLayer(_project.Clips[0].Id);
            }
            finally
            {
                _updatingEffectUi = false;
                _isRestoringSnapshot = false;
            }
            UpdateUndoRedoButtons();
            RefreshAllLists();
            SeekTimelineTo(_currentTimelineTime);
            _lblCutStatus.Text = label;
            _lblCutStatus.Foreground = DarkTheme.AccentLight;
        }

        private VideoClipItem FindClipById(string id)
        {
            if (_project == null || string.IsNullOrEmpty(id)) return null;
            foreach (var c in _project.Clips)
                if (c.Id == id) return c;
            return null;
        }

        private AudioClipItem FindAudioClipById(string id)
        {
            if (_project == null || string.IsNullOrEmpty(id) || _project.Source == null) return null;
            foreach (var tr in _project.Source.AudioTracks)
            {
                if (tr.Clips == null) continue;
                foreach (var ac in tr.Clips)
                    if (ac.Id == id) return ac;
            }
            return null;
        }

        private void AddImageToProjectBinIfMissing(string filePath)
        {
            if (_project == null || string.IsNullOrEmpty(filePath)) return;
            foreach (var b in _project.BinAssets)
            {
                if (string.Equals(b.FilePath, filePath, StringComparison.OrdinalIgnoreCase)) return;
            }
            _project.BinAssets.Add(new ProjectBinAsset
            {
                Name = Path.GetFileName(filePath),
                Kind = "Image",
                FilePath = filePath,
                Details = "Image Overlay"
            });
        }

        private VideoClipItem GetTargetSelectedClip()
        {
            if (_project == null || _project.Clips.Count == 0) return null;
            var tlClip = FindClipById(_timeline.SelectedId);
            if (tlClip != null) return tlClip;
            if (_lstClips != null && _lstClips.SelectedIndex >= 0 && _lstClips.SelectedIndex < _project.Clips.Count)
                return _project.Clips[_lstClips.SelectedIndex];
            var atPlayhead = _project.FindClipAtTimelineTime(_currentTimelineTime);
            return atPlayhead ?? _project.Clips[0];
        }

        private void LoadSelectedClipToForm()
        {
            if (_project == null || _lstClips == null) return;
            int idx = _lstClips.SelectedIndex;
            if (idx < 0 || idx >= _project.Clips.Count) return;
            _updatingClipUi = true;
            var c = _project.Clips[idx];
            _sldClipSpeed.Value = c.Speed;
            _lblClipSpeed.Text = string.Format("{0:0.00}x", c.Speed);
            _sldClipScale.Value = c.ScalePercent;
            _lblClipScale.Text = string.Format("{0:0}%", c.ScalePercent);
            _timeline.SetSelectedLayer(c.Id);
            _updatingClipUi = false;
        }

        private void UpdateClipListEntry(VideoClipItem clip)
        {
            if (_lstClips == null || _project == null || clip == null) return;
            int idx = _project.Clips.IndexOf(clip);
            if (idx >= 0 && idx < _lstClips.Items.Count)
            {
                bool wasUpdating = _updatingClipUi;
                _updatingClipUi = true;
                int sel = _lstClips.SelectedIndex;
                _lstClips.Items[idx] = string.Format("#{0}: {1}", idx + 1, clip.DisplayLabel);
                _lstClips.SelectedIndex = sel;
                _updatingClipUi = wasUpdating;
            }
        }

        private void SplitClipAtPlayhead()
        {
            if (_project == null || _project.Clips.Count == 0) return;

            var selIds = new List<string>(_timeline.SelectedIds);
            if (selIds.Count == 0 && !string.IsNullOrEmpty(_timeline.SelectedId))
                selIds.Add(_timeline.SelectedId);

            int splitCount = 0;
            PushUndoSnapshot();

            if (selIds.Count > 0)
            {
                foreach (var id in selIds)
                {
                    var aclip = FindAudioClipById(id);
                    if (aclip != null)
                    {
                        string newAId = _project.SplitAudioClipAtTimelineTime(aclip.AudioOrderIndex, _currentTimelineTime);
                        if (newAId != null) splitCount++;
                        continue;
                    }
                    var vclip = FindClipById(id);
                    if (vclip != null)
                    {
                        string newVId = _project.SplitClipAtTimelineTime(_currentTimelineTime);
                        if (newVId != null)
                        {
                            _activePreviewClipId = newVId;
                            splitCount++;
                        }
                        continue;
                    }
                    if (SplitOverlayLayerAtTimelineTime(id, _currentTimelineTime))
                    {
                        splitCount++;
                    }
                }
            }

            if (splitCount == 0)
            {
                string newRightId = _project.SplitClipAtTimelineTime(_currentTimelineTime);
                if (newRightId != null)
                {
                    _activePreviewClipId = newRightId;
                    _timeline.SetSelectedLayer(newRightId);
                    splitCount++;
                }
            }

            if (splitCount == 0)
            {
                if (_undoStack.Count > 0) _undoStack.RemoveAt(_undoStack.Count - 1);
                UpdateUndoRedoButtons();
                _lblCutStatus.Text = "Place playhead inside selected clip(s) to split";
                _lblCutStatus.Foreground = DarkTheme.Warning;
                return;
            }

            RefreshAllLists();
            _lblCutStatus.Text = string.Format("Split {0} track strip(s) at playhead! (Ctrl+Z to Undo)", splitCount);
            _lblCutStatus.Foreground = DarkTheme.Success;
        }

        private bool SplitOverlayLayerAtTimelineTime(string id, double timelineSec)
        {
            if (_project == null) return false;
            var txt = _project.Texts.FirstOrDefault(t => t.Id == id);
            if (txt != null && timelineSec > txt.StartSec + 0.08 && timelineSec < txt.EndSec - 0.08)
            {
                double origEnd = txt.EndSec;
                txt.EndSec = timelineSec;
                var clone = new TextOverlay
                {
                    Text = txt.Text,
                    FontFamily = txt.FontFamily,
                    FontSize = txt.FontSize,
                    ColorHex = txt.ColorHex,
                    OutlineColorHex = txt.OutlineColorHex,
                    OutlineSize = txt.OutlineSize,
                    BgColorHex = txt.BgColorHex,
                    BgOpacity = txt.BgOpacity,
                    Bold = txt.Bold,
                    Italic = txt.Italic,
                    XNorm = txt.XNorm,
                    YNorm = txt.YNorm,
                    WidthNorm = txt.WidthNorm,
                    HeightNorm = txt.HeightNorm,
                    StartSec = timelineSec,
                    EndSec = origEnd
                };
                _project.Texts.Add(clone);
                return true;
            }
            var img = _project.Images.FirstOrDefault(i => i.Id == id);
            if (img != null && timelineSec > img.StartSec + 0.08 && timelineSec < img.EndSec - 0.08)
            {
                double origEnd = img.EndSec;
                img.EndSec = timelineSec;
                var clone = new ImageOverlay
                {
                    FilePath = img.FilePath,
                    FileName = img.FileName,
                    XNorm = img.XNorm,
                    YNorm = img.YNorm,
                    WidthNorm = img.WidthNorm,
                    HeightNorm = img.HeightNorm,
                    StartSec = timelineSec,
                    EndSec = origEnd,
                    Opacity = img.Opacity
                };
                _project.Images.Add(clone);
                return true;
            }
            var bl = _project.Blurs.FirstOrDefault(b => b.Id == id);
            if (bl != null && timelineSec > bl.StartSec + 0.08 && timelineSec < bl.EndSec - 0.08)
            {
                double origEnd = bl.EndSec;
                bl.EndSec = timelineSec;
                var clone = new BlurBox
                {
                    XNorm = bl.XNorm,
                    YNorm = bl.YNorm,
                    WidthNorm = bl.WidthNorm,
                    HeightNorm = bl.HeightNorm,
                    StartSec = timelineSec,
                    EndSec = origEnd,
                    Strength = bl.Strength
                };
                _project.Blurs.Add(clone);
                return true;
            }
            return false;
        }

        private void DuplicateClipById(string clipId)
        {
            if (_project == null) return;
            PushUndoSnapshot();
            string cloneId = _project.DuplicateClip(clipId);
            if (cloneId == null)
            {
                if (_undoStack.Count > 0) _undoStack.RemoveAt(_undoStack.Count - 1);
                UpdateUndoRedoButtons();
                return;
            }
            _timeline.SetSelectedLayer(cloneId);
            RefreshAllLists();
            _lblCutStatus.Text = "Clip duplicated! (Ctrl+Z to Undo)";
            _lblCutStatus.Foreground = DarkTheme.Success;
        }

        private void DeleteClipById(string clipId)
        {
            if (_project == null) return;
            if (_project.Clips.Count <= 1)
            {
                _lblCutStatus.Text = "Need at least 1 clip — use Split or Trim first.";
                _lblCutStatus.Foreground = DarkTheme.Warning;
                return;
            }
            PushUndoSnapshot();
            if (!_project.DeleteClip(clipId))
            {
                if (_undoStack.Count > 0) _undoStack.RemoveAt(_undoStack.Count - 1);
                UpdateUndoRedoButtons();
                return;
            }
            double outDur = _project.ComputeTotalOutputDuration();
            if (_currentTimelineTime > outDur) _currentTimelineTime = Math.Max(0, outDur - 0.05);
            if (_project.Clips.Count > 0) _timeline.SetSelectedLayer(_project.Clips[0].Id);
            RefreshAllLists();
            SeekTimelineTo(_currentTimelineTime);
            _lblCutStatus.Text = "Clip deleted & gap closed! (Ctrl+Z to Undo)";
            _lblCutStatus.Foreground = DarkTheme.Success;
        }

        private void DuplicateSelectedClipFromInspector()
        {
            var clip = GetTargetSelectedClip();
            if (clip != null) DuplicateClipById(clip.Id);
        }

        private void DeleteSelectedClipFromInspector()
        {
            var clip = GetTargetSelectedClip();
            if (clip != null) DeleteClipById(clip.Id);
        }

        private void MoveSelectedClipOrder(int delta)
        {
            var clip = GetTargetSelectedClip();
            if (clip == null || _project == null) return;
            int idx = _project.Clips.IndexOf(clip);
            int target = idx + delta;
            if (target < 0 || target >= _project.Clips.Count) return;
            PushUndoSnapshot();
            _project.MoveClipToIndex(clip.Id, target);
            _timeline.SetSelectedLayer(clip.Id);
            RefreshAllLists();
            SeekTimelineTo(clip.TimelineStart + 0.01);
            _lblCutStatus.Text = "Clip moved to slot #" + (target + 1);
            _lblCutStatus.Foreground = DarkTheme.AccentLight;
        }

        private void TrimClipStartAtPlayhead()
        {
            var selAudio = _timeline != null ? FindAudioClipById(_timeline.SelectedId) : null;
            if (selAudio != null && _project != null)
            {
                double aOff = _currentTimelineTime - selAudio.TimelineStart;
                if (aOff <= 0.05) return;
                double aNewSrc = selAudio.SourceStart + aOff * selAudio.Speed;
                if (aNewSrc >= selAudio.SourceEnd - 0.15) aNewSrc = selAudio.SourceEnd - 0.15;
                PushUndoSnapshot();
                double actualDeltaTl = (aNewSrc - selAudio.SourceStart) / selAudio.Speed;
                selAudio.SourceStart = Math.Max(0, aNewSrc);
                selAudio.TimelineStart += actualDeltaTl;
                _project.RecalculateClipLayout();
                RefreshAllLists();
                _lblCutStatus.Text = "Trimmed audio track start!";
                _lblCutStatus.Foreground = DarkTheme.Success;
                return;
            }

            var clip = _project != null ? _project.FindClipAtTimelineTime(_currentTimelineTime) : null;
            if (clip == null) clip = GetTargetSelectedClip();
            if (clip == null) return;
            double offset = _currentTimelineTime - clip.TimelineStart;
            if (offset <= 0.05) return;
            double newSrcStart = clip.SourceStart + offset * clip.Speed;
            if (newSrcStart >= clip.SourceEnd - 0.2) newSrcStart = clip.SourceEnd - 0.2;
            PushUndoSnapshot();
            double deltaTl = (newSrcStart - clip.SourceStart) / clip.Speed;
            clip.SourceStart = Math.Max(0, newSrcStart);
            clip.TimelineStart += deltaTl;
            _project.RecalculateClipLayout();
            _currentTimelineTime = clip.TimelineStart;
            RefreshAllLists();
            SeekTimelineTo(_currentTimelineTime);
            _lblCutStatus.Text = "Trimmed clip start!";
            _lblCutStatus.Foreground = DarkTheme.Success;
        }

        private void TrimClipEndAtPlayhead()
        {
            var selAudio = _timeline != null ? FindAudioClipById(_timeline.SelectedId) : null;
            if (selAudio != null && _project != null)
            {
                double aOff = _currentTimelineTime - selAudio.TimelineStart;
                if (aOff < 0.15) return;
                double aNewEnd = selAudio.SourceStart + aOff * selAudio.Speed;
                if (aNewEnd <= selAudio.SourceStart + 0.15) aNewEnd = selAudio.SourceStart + 0.15;
                PushUndoSnapshot();
                selAudio.SourceEnd = Math.Min(_project.Source.DurationSec, aNewEnd);
                _project.RecalculateClipLayout();
                RefreshAllLists();
                _lblCutStatus.Text = "Trimmed audio track end!";
                _lblCutStatus.Foreground = DarkTheme.Success;
                return;
            }

            var clip = _project != null ? _project.FindClipAtTimelineTime(_currentTimelineTime) : null;
            if (clip == null) clip = GetTargetSelectedClip();
            if (clip == null) return;
            double offset = _currentTimelineTime - clip.TimelineStart;
            if (offset < 0.2) return;
            double newSrcEnd = clip.SourceStart + offset * clip.Speed;
            if (newSrcEnd <= clip.SourceStart + 0.2) newSrcEnd = clip.SourceStart + 0.2;
            PushUndoSnapshot();
            clip.SourceEnd = Math.Min(_project.Source.DurationSec, newSrcEnd);
            _project.RecalculateClipLayout();
            if (_currentTimelineTime > clip.TimelineEnd) _currentTimelineTime = Math.Max(0, clip.TimelineEnd - 0.05);
            RefreshAllLists();
            _lblCutStatus.Text = "Trimmed clip end!";
            _lblCutStatus.Foreground = DarkTheme.Success;
        }

        private void AddNewTextOverlay()
        {
            if (_project == null) return;
            PushUndoSnapshot();
            double total = _project.ComputeTotalOutputDuration();
            double s = _currentTimelineTime;
            double e = Math.Min(total, s + 4.0);
            if (e <= s + 0.2) { s = 0; e = total; }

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

            PushUndoSnapshot();
            double total = _project.ComputeTotalOutputDuration();
            double s = _currentTimelineTime;
            double e = Math.Min(total, s + 5.0);
            if (e <= s + 0.2) { s = 0; e = total; }

            var img = new ImageOverlay
            {
                FilePath = dlg.FileName,
                FileName = Path.GetFileName(dlg.FileName),
                StartSec = s,
                EndSec = e
            };
            _project.Images.Add(img);
            AddImageToProjectBinIfMissing(dlg.FileName);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = img.Id;
            _timeline.SetSelectedLayer(img.Id);
            RefreshAllLists();
            _lstImages.SelectedIndex = _project.Images.Count - 1;
        }

        private void AddNewBlurBox()
        {
            if (_project == null) return;
            PushUndoSnapshot();
            double total = _project.ComputeTotalOutputDuration();
            double s = _currentTimelineTime;
            double e = Math.Min(total, s + 5.0);
            if (e <= s + 0.2) { s = 0; e = total; }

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
            for (int i = 0; i < _project.Clips.Count; i++)
                if (_project.Clips[i].Id == id)
                {
                    _activePreviewClipId = id;
                    _tabs.SelectedIndex = 0;
                    _lstClips.SelectedIndex = i;
                    LoadSelectedClipToForm();
                    return;
                }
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
                    PushUndoSnapshot();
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
            PushUndoSnapshot();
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
            _project.RecalculateClipLayout();

            int selC = _lstClips != null ? _lstClips.SelectedIndex : -1;
            int selT = _lstTexts.SelectedIndex;
            int selI = _lstImages.SelectedIndex;
            int selB = _lstBlurs.SelectedIndex;

            if (_lstClips != null)
            {
                _updatingClipUi = true;
                _lstClips.Items.Clear();
                for (int i = 0; i < _project.Clips.Count; i++)
                    _lstClips.Items.Add(string.Format("#{0}: {1}", i + 1, _project.Clips[i].DisplayLabel));
                int targetSel = -1;
                for (int i = 0; i < _project.Clips.Count; i++)
                    if (_project.Clips[i].Id == _timeline.SelectedId) { targetSel = i; break; }
                if (targetSel < 0 && selC >= 0 && selC < _lstClips.Items.Count) targetSel = selC;
                if (targetSel < 0 && _lstClips.Items.Count > 0) targetSel = 0;
                if (targetSel >= 0) _lstClips.SelectedIndex = targetSel;
                _updatingClipUi = false;
                if (_lstClips.SelectedIndex >= 0 && _lstClips.SelectedIndex < _project.Clips.Count)
                {
                    _updatingClipUi = true;
                    var sc = _project.Clips[_lstClips.SelectedIndex];
                    _sldClipSpeed.Value = sc.Speed;
                    _lblClipSpeed.Text = string.Format("{0:0.00}x", sc.Speed);
                    _sldClipScale.Value = sc.ScalePercent;
                    _lblClipScale.Text = string.Format("{0:0}%", sc.ScalePercent);
                    _updatingClipUi = false;
                }
            }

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
            RefreshProjectBin();
            RefreshTimeLabel();
            RefreshOverlayNow();
        }

        private void ResetAllEdits()
        {
            if (_project == null) return;
            PushUndoSnapshot();
            _project.Clips.Clear();
            _project.Clips.Add(new VideoClipItem
            {
                SourceStart = 0.0,
                SourceEnd = _project.Source.DurationSec,
                TimelineStart = 0.0,
                Speed = 1.0,
                ScalePercent = 100.0
            });
            foreach (var tr in _project.Source.AudioTracks)
            {
                tr.Included = true;
                tr.Volume = 1.0;
                tr.Clips = new List<AudioClipItem>
                {
                    new AudioClipItem
                    {
                        AudioOrderIndex = tr.AudioOrderIndex,
                        SourceStart = 0.0,
                        SourceEnd = _project.Source.DurationSec,
                        TimelineStart = 0.0,
                        Speed = 1.0
                    }
                };
            }
            _project.Texts.Clear();
            _project.Images.Clear();
            _project.Blurs.Clear();
            _project.AudioMutes.Clear();
            _project.Crop = new CropSettings();
            _project.Color = new ColorSettings();
            _project.RecalculateClipLayout();
            PopulateAudioTracksUi();
            if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);
            _updatingEffectUi = true;
            _chkCropEnable.IsChecked = false;
            _cmbRotate.SelectedIndex = 0;
            _chkFlipH.IsChecked = false;
            _chkFlipV.IsChecked = false;
            _sldBright.Value = 0; _sldContrast.Value = 1.0; _sldSat.Value = 1.0;
            _sldFadeIn.Value = 0; _sldFadeOut.Value = 0;
            _updatingEffectUi = false;
            _currentTimelineTime = 0;
            if (_project.Clips.Count > 0)
            {
                _activePreviewClipId = _project.Clips[0].Id;
                _timeline.SetSelectedLayer(_project.Clips[0].Id);
            }
            _lblCutStatus.Text = "Reset complete. (Ctrl+Z to Undo)";
            RefreshAllLists();
            SeekTimelineTo(0);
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
                _undoStack.Clear();
                _redoStack.Clear();
                UpdateUndoRedoButtons();
                _currentTimelineTime = 0;
                _activePreviewClipId = _project.Clips.Count > 0 ? _project.Clips[0].Id : null;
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
            var selIds = new List<string>(_timeline.SelectedIds);
            if (selIds.Count == 0 && !string.IsNullOrEmpty(_timeline.SelectedId))
                selIds.Add(_timeline.SelectedId);

            if (selIds.Count > 0)
            {
                PushUndoSnapshot();
                int delCount = 0;
                foreach (var id in selIds)
                {
                    var aclip = FindAudioClipById(id);
                    if (aclip != null)
                    {
                        if (_project.DeleteAudioClip(aclip.AudioOrderIndex, aclip.Id)) delCount++;
                        continue;
                    }
                    if (FindClipById(id) != null)
                    {
                        if (_project.Clips.Count > 1)
                        {
                            if (_project.DeleteClip(id)) delCount++;
                        }
                        continue;
                    }
                    int remT = _project.Texts.RemoveAll(t => t.Id == id);
                    int remI = _project.Images.RemoveAll(i => i.Id == id);
                    int remB = _project.Blurs.RemoveAll(b => b.Id == id);
                    int remM = _project.AudioMutes.RemoveAll(m => m.Id == id);
                    if (remT + remI + remB + remM > 0) delCount++;
                }

                if (delCount > 0)
                {
                    _timeline.SelectedIds.Clear();
                    if (_project.Clips.Count > 0) _timeline.SetSelectedLayer(_project.Clips[0].Id);
                    RefreshAllLists();
                    _lblCutStatus.Text = string.Format("Deleted {0} item(s)! (Ctrl+Z to Undo)", delCount);
                    _lblCutStatus.Foreground = DarkTheme.Success;
                    return;
                }
                else
                {
                    if (_undoStack.Count > 0) _undoStack.RemoveAt(_undoStack.Count - 1);
                    UpdateUndoRedoButtons();
                    _lblCutStatus.Text = "Cannot delete: need at least 1 video clip.";
                    _lblCutStatus.Foreground = DarkTheme.Warning;
                    return;
                }
            }

            if (_tabs.SelectedIndex == 1 && _lstTexts.SelectedIndex >= 0 && _lstTexts.SelectedIndex < _project.Texts.Count)
            {
                PushUndoSnapshot();
                _project.Texts.RemoveAt(_lstTexts.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == 2 && _lstImages.SelectedIndex >= 0 && _lstImages.SelectedIndex < _project.Images.Count)
            {
                PushUndoSnapshot();
                _project.Images.RemoveAt(_lstImages.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == 3 && _lstBlurs.SelectedIndex >= 0 && _lstBlurs.SelectedIndex < _project.Blurs.Count)
            {
                PushUndoSnapshot();
                _project.Blurs.RemoveAt(_lstBlurs.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == 0 && _lstClips != null && _lstClips.SelectedIndex >= 0 && _lstClips.SelectedIndex < _project.Clips.Count)
            {
                DeleteClipById(_project.Clips[_lstClips.SelectedIndex].Id);
            }
        }

        private void ShowShortcutsHelp()
        {
            string msg =
                "CapCut / After Effects Style Shortcuts:\n\n" +
                "Space / K        Play / Pause\n" +
                "J / L            Seek Back 2s / 2x Speed Play\n" +
                "PageUp / Ctrl+←  Previous Frame\n" +
                "PageDn / Ctrl+→  Next Frame\n" +
                "Left / Right     Seek -5s / +5s\n" +
                "Home / End       Jump to Start / End\n" +
                "C / Ctrl+Shift+D Split Clip at Playhead\n" +
                "B / N            Trim Active Clip Start / End\n" +
                "Ctrl+D           Duplicate Selected Clip or Layer\n" +
                "Delete           Delete Selected Clip or Layer\n" +
                "Ctrl+Z           Undo\n" +
                "Ctrl+Y / Ctrl+Shift+Z  Redo\n" +
                "S                Toggle Scale / Zoom on Selected Item\n" +
                "P                Toggle Position (X/Y) on Selected Layer\n" +
                "T                Toggle Opacity / Blur Strength on Layer\n" +
                "R                Toggle Rotation / Speed on Selected Item\n" +
                "+ / - / Wheel    Zoom Timeline (to Frame Zoom) / Fit (\\ or Shift+Z)\n" +
                "[ / ]            Set Layer In / Out Point to Playhead\n" +
                "Ctrl+T / Ctrl+I  Add Text / Add Image Layer\n" +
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
                var peaks = await WaveformService.ExtractTrackPeaksAsync(pathSnapshot, track.AudioOrderIndex, 4000);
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
            if (cmd == "split") SplitClipAtPlayhead();
            else if (cmd.StartsWith("duplicate_clip:")) DuplicateClipById(cmd.Substring("duplicate_clip:".Length));
            else if (cmd.StartsWith("delete_clip:")) DeleteClipById(cmd.Substring("delete_clip:".Length));
            else if (cmd == "trim_in") TrimClipStartAtPlayhead();
            else if (cmd == "trim_out") TrimClipEndAtPlayhead();
            else if (cmd == "add_text") { _tabs.SelectedIndex = 1; AddNewTextOverlay(); }
            else if (cmd == "add_img") { _tabs.SelectedIndex = 2; AddNewImageOverlay(); }
            else if (cmd == "add_blur") { _tabs.SelectedIndex = 3; AddNewBlurBox(); }
            else if (cmd == "duplicate") DuplicateSelectedLayer();
            else if (cmd == "delete_selected") DeleteSelectedLayer();
            else if (cmd.StartsWith("restore_audio:"))
            {
                int rIdx;
                if (int.TryParse(cmd.Substring("restore_audio:".Length), out rIdx))
                {
                    PushUndoSnapshot();
                    foreach (var tr in _project.Source.AudioTracks)
                    {
                        if (tr.AudioOrderIndex == rIdx)
                        {
                            tr.Included = true;
                            tr.Clips = new List<AudioClipItem>
                            {
                                new AudioClipItem
                                {
                                    AudioOrderIndex = tr.AudioOrderIndex,
                                    SourceStart = 0.0,
                                    SourceEnd = _project.Source.DurationSec,
                                    TimelineStart = 0.0,
                                    Speed = 1.0
                                }
                            };
                            _timeline.SetSelectedLayer(tr.Clips[0].Id);
                            break;
                        }
                    }
                    if (_mpv != null) _mpv.ApplyMultiTrackAudio(_project.Source.AudioTracks);
                    RefreshAllLists();
                    _lblCutStatus.Text = "Restored audio track to full duration!";
                    _lblCutStatus.Foreground = DarkTheme.Success;
                }
            }
            else if (cmd.StartsWith("mute_audio:"))
            {
                int idx;
                if (int.TryParse(cmd.Substring("mute_audio:".Length), out idx))
                {
                    PushUndoSnapshot();
                    string lbl = "Track " + (idx + 1);
                    foreach (var tr in _project.Source.AudioTracks)
                        if (tr.AudioOrderIndex == idx && !string.IsNullOrWhiteSpace(tr.Title)) lbl = tr.Title;
                    double total = _project.ComputeTotalOutputDuration();
                    _project.AudioMutes.Add(new AudioMuteRange
                    {
                        TargetTrackIndex = idx,
                        TrackLabel = lbl,
                        StartSec = _currentTimelineTime,
                        EndSec = Math.Min(total, _currentTimelineTime + 3.0)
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
            var selIds = new List<string>(_timeline.SelectedIds);
            if (selIds.Count == 0 && !string.IsNullOrEmpty(_timeline.SelectedId))
                selIds.Add(_timeline.SelectedId);

            if (selIds.Count == 0) return;

            PushUndoSnapshot();
            int dupCount = 0;
            var newSelected = new List<string>();

            foreach (var sel in selIds)
            {
                var selClip = FindClipById(sel);
                if (selClip != null)
                {
                    string cloneId = _project.DuplicateClip(selClip.Id);
                    if (cloneId != null) { dupCount++; newSelected.Add(cloneId); }
                    continue;
                }

                var selAudio = FindAudioClipById(sel);
                if (selAudio != null)
                {
                    string aCloneId = _project.DuplicateAudioClip(selAudio.AudioOrderIndex, selAudio.Id);
                    if (aCloneId != null) { dupCount++; newSelected.Add(aCloneId); }
                    continue;
                }

                var txt = _project.Texts.FirstOrDefault(t => t.Id == sel);
                if (txt != null)
                {
                    var copy = new TextOverlay
                    {
                        Text = txt.Text, FontFamily = txt.FontFamily, FontSize = txt.FontSize,
                        ColorHex = txt.ColorHex, OutlineColorHex = txt.OutlineColorHex, OutlineSize = txt.OutlineSize,
                        BgColorHex = txt.BgColorHex, BgOpacity = txt.BgOpacity, Bold = txt.Bold, Italic = txt.Italic,
                        XNorm = Math.Min(0.85, txt.XNorm + 0.04), YNorm = Math.Min(0.85, txt.YNorm + 0.04),
                        WidthNorm = txt.WidthNorm, HeightNorm = txt.HeightNorm, StartSec = txt.StartSec, EndSec = txt.EndSec
                    };
                    _project.Texts.Add(copy);
                    dupCount++;
                    newSelected.Add(copy.Id);
                    continue;
                }

                var im = _project.Images.FirstOrDefault(i => i.Id == sel);
                if (im != null)
                {
                    var copy = new ImageOverlay
                    {
                        FilePath = im.FilePath, FileName = im.FileName,
                        XNorm = Math.Min(0.85, im.XNorm + 0.04), YNorm = Math.Min(0.85, im.YNorm + 0.04),
                        WidthNorm = im.WidthNorm, HeightNorm = im.HeightNorm, Opacity = im.Opacity,
                        StartSec = im.StartSec, EndSec = im.EndSec
                    };
                    _project.Images.Add(copy);
                    dupCount++;
                    newSelected.Add(copy.Id);
                    continue;
                }

                var bl = _project.Blurs.FirstOrDefault(b => b.Id == sel);
                if (bl != null)
                {
                    var copy = new BlurBox
                    {
                        XNorm = Math.Min(0.85, bl.XNorm + 0.04), YNorm = Math.Min(0.85, bl.YNorm + 0.04),
                        WidthNorm = bl.WidthNorm, HeightNorm = bl.HeightNorm, StartSec = bl.StartSec, EndSec = bl.EndSec,
                        Strength = bl.Strength
                    };
                    _project.Blurs.Add(copy);
                    dupCount++;
                    newSelected.Add(copy.Id);
                    continue;
                }
            }

            if (dupCount == 0)
            {
                if (_undoStack.Count > 0) _undoStack.RemoveAt(_undoStack.Count - 1);
                UpdateUndoRedoButtons();
                return;
            }

            _timeline.SelectedIds.Clear();
            foreach (var nid in newSelected) _timeline.SelectedIds.Add(nid);
            if (newSelected.Count > 0) _timeline.SetSelectedLayer(newSelected[0]);
            RefreshAllLists();
            _lblCutStatus.Text = string.Format("Duplicated {0} item(s)! (Ctrl+Z to Undo)", dupCount);
            _lblCutStatus.Foreground = DarkTheme.Success;
        }

        private void DeleteLayerById(string id)
        {
            if (_project == null || string.IsNullOrEmpty(id)) return;
            if (FindClipById(id) != null)
            {
                DeleteClipById(id);
                return;
            }
            var selAudio = FindAudioClipById(id);
            if (selAudio != null)
            {
                PushUndoSnapshot();
                _project.DeleteAudioClip(selAudio.AudioOrderIndex, selAudio.Id);
                if (_project.Clips.Count > 0) _timeline.SetSelectedLayer(_project.Clips[0].Id);
                RefreshAllLists();
                _lblCutStatus.Text = "Audio clip deleted! (Ctrl+Z to Undo)";
                _lblCutStatus.Foreground = DarkTheme.Success;
                return;
            }
            PushUndoSnapshot();
            _project.Texts.RemoveAll(t => t.Id == id);
            _project.Images.RemoveAll(i => i.Id == id);
            _project.Blurs.RemoveAll(b => b.Id == id);
            _project.AudioMutes.RemoveAll(m => m.Id == id);
            if (_project.Clips.Count > 0) _timeline.SetSelectedLayer(_project.Clips[0].Id);
            RefreshAllLists();
        }

        private void SetSelectedLayerInOrOut(bool isIn)
        {
            if (_project == null) return;
            string id = _timeline.SelectedId;
            if (string.IsNullOrEmpty(id) || FindClipById(id) != null || FindAudioClipById(id) != null)
            {
                if (isIn) TrimClipStartAtPlayhead();
                else TrimClipEndAtPlayhead();
                return;
            }
            foreach (var t in _project.Texts)
            {
                if (t.Id == id)
                {
                    PushUndoSnapshot();
                    if (isIn) t.StartSec = Math.Min(_currentTimelineTime, t.EndSec - 0.15);
                    else t.EndSec = Math.Max(t.StartSec + 0.15, _currentTimelineTime);
                    RefreshAllLists();
                    return;
                }
            }
            foreach (var im in _project.Images)
            {
                if (im.Id == id)
                {
                    PushUndoSnapshot();
                    if (isIn) im.StartSec = Math.Min(_currentTimelineTime, im.EndSec - 0.15);
                    else im.EndSec = Math.Max(im.StartSec + 0.15, _currentTimelineTime);
                    RefreshAllLists();
                    return;
                }
            }
            foreach (var bl in _project.Blurs)
            {
                if (bl.Id == id)
                {
                    PushUndoSnapshot();
                    if (isIn) bl.StartSec = Math.Min(_currentTimelineTime, bl.EndSec - 0.15);
                    else bl.EndSec = Math.Max(bl.StartSec + 0.15, _currentTimelineTime);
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

            var droppedMedia = new List<string>();
            var droppedImages = new List<string>();

            foreach (var f in files)
            {
                if (string.IsNullOrWhiteSpace(f) || !File.Exists(f)) continue;
                string ext = Path.GetExtension(f);
                if (imageExts.Contains(ext)) droppedImages.Add(f);
                else if (mediaExts.Contains(ext)) droppedMedia.Add(f);
            }

            if (droppedImages.Count > 0 && _project != null)
            {
                PushUndoSnapshot();
                double total = _project.ComputeTotalOutputDuration();
                foreach (var imgPath in droppedImages)
                {
                    double s = _currentTimelineTime;
                    double e = Math.Min(total, s + 5.0);
                    if (e <= s + 0.2) { s = 0; e = total; }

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
                    AddImageToProjectBinIfMissing(imgPath);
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

            if (droppedMedia.Count > 0)
            {
                int startIdx = 0;
                if (_project == null || _project.Clips.Count == 0)
                {
                    await LoadNewClipAsync(droppedMedia[0]);
                    startIdx = 1;
                }
                for (int i = startIdx; i < droppedMedia.Count; i++)
                {
                    await AppendVideoFileToProjectAsync(droppedMedia[i]);
                }
            }
        }

        private async Task AppendVideoFileToProjectAsync(string newVideoPath)
        {
            if (string.IsNullOrEmpty(newVideoPath) || !File.Exists(newVideoPath)) return;
            if (_project == null)
            {
                await LoadNewClipAsync(newVideoPath);
                return;
            }

            try
            {
                _lblCutStatus.Text = "Probing video: " + Path.GetFileName(newVideoPath) + "...";
                _lblCutStatus.Foreground = DarkTheme.AccentLight;

                MediaInfo info = await Task.Run(() => MediaProbeService.Probe(newVideoPath));
                if (info == null || info.DurationSec <= 0.05)
                {
                    _lblCutStatus.Text = "Could not probe media duration.";
                    _lblCutStatus.Foreground = DarkTheme.Warning;
                    return;
                }

                PushUndoSnapshot();

                double insertStart = _project.Clips.Count > 0 ? _project.Clips[_project.Clips.Count - 1].TimelineEnd : 0.0;
                var newClip = new VideoClipItem
                {
                    SourceFilePath = newVideoPath,
                    SourceStart = 0.0,
                    SourceEnd = info.DurationSec,
                    TimelineStart = insertStart,
                    Speed = 1.0,
                    ScalePercent = 100.0
                };
                _project.Clips.Add(newClip);

                // Add to Project Bin Assets
                string fn = Path.GetFileName(newVideoPath);
                _project.BinAssets.Add(new ProjectBinAsset
                {
                    Name = fn,
                    Kind = "Video",
                    FilePath = newVideoPath,
                    Details = string.Format("{0}x{1} • {2}", info.Width, info.Height, TimeFormat.FormatShort(info.DurationSec))
                });

                // Add audio clips to tracks
                if (info.AudioTracks != null && info.AudioTracks.Count > 0)
                {
                    for (int ti = 0; ti < info.AudioTracks.Count; ti++)
                    {
                        var srcTr = info.AudioTracks[ti];
                        while (_project.Source.AudioTracks.Count <= ti)
                        {
                            _project.Source.AudioTracks.Add(new AudioTrackInfo
                            {
                                AudioOrderIndex = _project.Source.AudioTracks.Count,
                                Title = "Audio " + (_project.Source.AudioTracks.Count + 1),
                                Included = true,
                                Volume = 1.0,
                                Clips = new List<AudioClipItem>()
                            });
                        }
                        var destTr = _project.Source.AudioTracks[ti];
                        if (destTr.Clips == null) destTr.Clips = new List<AudioClipItem>();
                        var aclip = new AudioClipItem
                        {
                            AudioOrderIndex = destTr.AudioOrderIndex,
                            SourceFilePath = newVideoPath,
                            SourceStart = 0.0,
                            SourceEnd = info.DurationSec,
                            TimelineStart = insertStart,
                            Speed = 1.0
                        };
                        destTr.Clips.Add(aclip);
                    }
                }

                _project.RecalculateClipLayout();
                _timeline.SetProject(_project);
                _timeline.SetSelectedLayer(newClip.Id);
                RefreshAllLists();
                RefreshProjectBin();
                PopulateAudioTracksUi();

                // Extract waveform for this new clip in background
                Task.Run(async () =>
                {
                    try
                    {
                        var peaks = await WaveformService.ExtractTrackPeaksAsync(newVideoPath, 0, 4000);
                        if (peaks != null && peaks.Length > 0)
                        {
                            Dispatcher.Invoke(new Action(() =>
                            {
                                newClip.WaveformPeaks = peaks;
                                if (_project.Source.AudioTracks.Count > 0 &&
                                    _project.Source.AudioTracks[0].Clips != null &&
                                    _project.Source.AudioTracks[0].Clips.Count > 0)
                                {
                                    var lastAc = _project.Source.AudioTracks[0].Clips.FirstOrDefault(c => c.SourceFilePath == newVideoPath);
                                    if (lastAc != null) lastAc.WaveformPeaks = peaks;
                                }
                                if (_timeline != null) _timeline.Redraw();
                            }));
                        }
                    }
                    catch { }
                });

                _lblCutStatus.Text = string.Format("Added '{0}' to Timeline ({1} clips total)!", fn, _project.Clips.Count);
                _lblCutStatus.Foreground = DarkTheme.Success;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to add video file:\n" + ex.Message, "Add Video Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
                _undoStack.Clear();
                _redoStack.Clear();
                UpdateUndoRedoButtons();
                _currentTimelineTime = 0;
                _activePreviewClipId = _project.Clips.Count > 0 ? _project.Clips[0].Id : null;
                _timeline.SetProject(_project);

                _lblHeaderInfo.Text = string.Format("{0}  ({1}×{2} @ {3:0.#}fps)",
                    Path.GetFileName(newPath), newInfo.Width, newInfo.Height, newInfo.Fps);
                _lblHeaderInfo.ToolTip = _lblHeaderInfo.Text;
                _lblSourceMetaCard.Text = string.Format("File: {0}\nResolution: {1}×{2} ({3:0.#} fps)\nVideo Bitrate: ~{4} kbps ({5})\nAudio Tracks: {6}",
                    Path.GetFileName(newPath), newInfo.Width, newInfo.Height, newInfo.Fps,
                    newInfo.VideoBitrateKbps, (newInfo.VideoCodec ?? "").ToUpperInvariant(), newInfo.AudioTracks.Count);

                PopulateAudioTracksUi();
                RefreshAllLists();

                if (_mpv != null)
                {
                    _mpv.LoadFile(newPath, 0);
                    _currentLoadedMpvFile = newPath;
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

            if (ctrl && e.Key == Key.Z)
            {
                if (shift) Redo();
                else Undo();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.Y)
            {
                Redo();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.S)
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
                SplitClipAtPlayhead();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.D)
            {
                DuplicateSelectedLayer();
                e.Handled = true;
            }
            else if (!ctrl && e.Key == Key.C)
            {
                SplitClipAtPlayhead();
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
                TrimClipStartAtPlayhead();
                e.Handled = true;
            }
            else if (e.Key == Key.N)
            {
                TrimClipEndAtPlayhead();
                e.Handled = true;
            }
            else if (e.Key == Key.Space || e.Key == Key.K)
            {
                if (_mpv != null) _mpv.TogglePause();
                e.Handled = true;
            }
            else if (e.Key == Key.J)
            {
                SeekTimelineTo(_currentTimelineTime - 2.0);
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
                if (_mpv != null) { if (shift) SeekTimelineTo(_currentTimelineTime + 5.0); else _mpv.FrameStep(); }
                e.Handled = true;
            }
            else if (e.Key == Key.PageUp || (ctrl && e.Key == Key.Left) || e.Key == Key.OemComma)
            {
                if (_mpv != null) { if (shift) SeekTimelineTo(_currentTimelineTime - 5.0); else _mpv.FrameBackStep(); }
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                SeekTimelineTo(_currentTimelineTime - (shift ? 1.0 : 5.0));
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                SeekTimelineTo(_currentTimelineTime + (shift ? 1.0 : 5.0));
                e.Handled = true;
            }
            else if (e.Key == Key.Home)
            {
                SeekTimelineTo(0);
                e.Handled = true;
            }
            else if (e.Key == Key.End && _project != null)
            {
                SeekTimelineTo(Math.Max(0, _project.ComputeTotalOutputDuration() - 0.1));
                e.Handled = true;
            }
            else if (e.Key == Key.OemPlus || e.Key == Key.Add)
            {
                _timeline.StepZoom(0.12);
                e.Handled = true;
            }
            else if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
            {
                _timeline.StepZoom(-0.12);
                e.Handled = true;
            }
            else if (!ctrl && ((shift && e.Key == Key.Z) || e.Key == Key.Oem5))
            {
                _timeline.FitZoomToView();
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
