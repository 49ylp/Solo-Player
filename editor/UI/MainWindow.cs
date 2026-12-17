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
    public partial class MainWindow : Window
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
        private bool _syncingInspector;

        // Undo / Redo & NLE playback tracking
        private readonly List<string> _undoStack = new List<string>();
        private readonly List<string> _redoStack = new List<string>();
        private Button _btnUndo, _btnRedo;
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

        private const int ClipsTab = 2;
        private const int TextTab = 3;
        private const int ImagesTab = 4;
        private const int EffectsTab = 5;
        private enum ToolsPlacement { Docked, InPreview, Hidden }
        private ToolsPlacement _toolsPlacement;
        private Grid _workspaceGrid;
        private Grid _previewGrid;
        private Border _toolsPane;
        private Button _toolsLayoutButton;
        private double _toolsWidth = 326;

        private TabControl _tabs;
        private RowDefinition _timelineRowDef;
        private Button _btnSave;
        private Button _btnExport;
        private bool _isSaving;
        private double _lastMpvTime;
        private DateTime _ignorePreviewUntil;
        private readonly System.Windows.Threading.DispatcherTimer _overlayResizeTimer;
        private readonly System.Windows.Threading.DispatcherTimer _layerPreviewTimer;
        private double _latestPreviewTime;
        private int _previewUpdatePending;
        private string _currentLoadedMpvFile;
        private readonly SemaphoreSlim _mediaImports = new SemaphoreSlim(1);

        public MainWindow(string filePath, double startSec)
        {
            _inputFilePath = filePath;
            _initialStartSec = startSec;
            _overlayResizeTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(34)
            };
            _overlayResizeTimer.Tick += (s, e) =>
            {
                _overlayResizeTimer.Stop();
                UpdateOverlayPosition();
            };

            _layerPreviewTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(65)
            };
            _layerPreviewTimer.Tick += (s, e) =>
            {
                _layerPreviewTimer.Stop();
                ApplyPreviewVideo(true);
                ApplyPreviewAudio();
                RefreshOverlayNow();
            };

            Title = "Solo Editor";
            Width = 1360;
            Height = 860;
            MinWidth = 1040;
            MinHeight = 680;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            DarkTheme.ApplyBorderlessChrome(this, 58);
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
                        double? dropTime = _timeline.GetDropTime(e.GetPosition(_timeline));
                        await HandleDroppedFilesAsync(files, null, true, dropTime);
                    }
                }
            };

            BuildWorkspace();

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
                _overlayResizeTimer.Stop();
                _layerPreviewTimer.Stop();
                if (_overlayWindow != null) { try { _overlayWindow.Close(); } catch { } }
                if (_mpv != null) { try { _mpv.Dispose(); } catch { } }
            };
            PreviewKeyDown += OnMainKeyDown;
        }

        private Button AddTool(Panel parent, string label, string tooltip, RoutedEventHandler action,
            string icon = null, bool primary = false)
        {
            var button = DarkTheme.MakeButton(label, primary, false, icon);
            button.ToolTip = tooltip;
            System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
            button.Margin = new Thickness(0, 0, 6, 0);
            button.MinHeight = 30;
            button.Click += action;
            parent.Children.Add(button);
            return button;
        }

        private void BuildWorkspace()
        {
            _outerWindowBorder = new Border { BorderThickness = new Thickness(1) };
            _outerWindowBorder.SetResourceReference(Border.BackgroundProperty, "BgWindowBrush");
            _outerWindowBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");

            var root = new Grid { UseLayoutRounding = true };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(58) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 260 });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
            _timelineRowDef = new RowDefinition { Height = new GridLength(260), MinHeight = 176 };
            root.RowDefinitions.Add(_timelineRowDef);
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            root.SizeChanged += (s, e) => _timelineRowDef.MaxHeight = Math.Max(176, e.NewSize.Height - 360);

            root.Children.Add(BuildHeader());

            _workspaceGrid = new Grid { Margin = new Thickness(14, 12, 14, 0) };
            _workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 510 });
            _workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition());
            _workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition());

            _previewGrid = new Grid();
            _previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 510 });
            _previewGrid.ColumnDefinitions.Add(new ColumnDefinition());
            _previewGrid.ColumnDefinitions.Add(new ColumnDefinition());
            _previewGrid.Children.Add(BuildCenterCompositionPanel());
            AddWorkspaceSplitter(_previewGrid, 1, false);

            var previewActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _chkPreviewEdits = DarkTheme.MakeCheckBox("Preview edits", true);
            _chkPreviewEdits.ToolTip = "Preview cuts, speed and video transforms";
            _chkPreviewEdits.Margin = new Thickness(0, 0, 10, 0);
            _chkPreviewEdits.Checked += (s, e) => ApplyPreviewVideo();
            _chkPreviewEdits.Unchecked += (s, e) => ApplyPreviewVideo();
            previewActions.Children.Add(_chkPreviewEdits);
            _toolsLayoutButton = AddTool(previewActions, "Tools ▾", "Tools layout", (s, e) => OpenToolsLayoutMenu());
            _toolsLayoutButton.Margin = new Thickness(0);
            _toolsLayoutButton.MinHeight = 28;
            _workspaceGrid.Children.Add(DarkTheme.MakeWorkspacePanel("Preview", _previewGrid, previewActions));
            AddWorkspaceSplitter(_workspaceGrid, 1, false);

            _tabs = new TabControl { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
            _tabs.SetResourceReference(StyleProperty, "ToolTabsStyle");
            BuildMediaAndAudioTabs();
            _tabs.Items.Add(BuildCutSpeedTab());
            _tabs.Items.Add(BuildTextTab());
            _tabs.Items.Add(BuildImageTab());
            _tabs.Items.Add(BuildEffectsTab());
            _tabs.Items.Add(BuildLayerPropertiesTab());
            _tabs.SelectionChanged += (s, e) => { if (e.Source == _tabs) RefreshLayerProperties(); };
            _tabs.SelectedIndex = ClipsTab;
            var paneActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var hideTools = AddTool(paneActions, "", "Hide tools", (s, e) => SetToolsPlacement(ToolsPlacement.Hidden), DarkTheme.IconClose);
            hideTools.Padding = new Thickness(6, 4, 6, 4);
            hideTools.Margin = new Thickness(0);
            hideTools.MinHeight = 24;
            _toolsPane = DarkTheme.MakeWorkspacePanel("Tools", _tabs, paneActions);
            Grid.SetColumn(_toolsPane, 2);
            SetToolsPlacement(ToolsPlacement.Docked);
            Grid.SetRow(_workspaceGrid, 1);
            root.Children.Add(_workspaceGrid);

            AddWorkspaceSplitter(root, 2, true);
            var timelinePanel = BuildTimelinePanel();
            timelinePanel.Margin = new Thickness(14, 0, 14, 0);
            Grid.SetRow(timelinePanel, 3);
            root.Children.Add(timelinePanel);

            _lblCutStatus = DarkTheme.MakeLabel("Split applies to the selected layers and linked audio, or every layer when nothing is selected.", true, 11);
            _lblCutStatus.Margin = new Thickness(14, 0, 14, 0);
            _lblCutStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(_lblCutStatus, 4);
            root.Children.Add(_lblCutStatus);

            _outerWindowBorder.Child = root;
            Content = _outerWindowBorder;
            UpdateUndoRedoButtons();
        }

        private void OpenToolsLayoutMenu()
        {
            var menu = new ContextMenu
            {
                PlacementTarget = _toolsLayoutButton,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            AddToolsLayoutOption(menu, "Dock on right", ToolsPlacement.Docked);
            AddToolsLayoutOption(menu, "Inside preview", ToolsPlacement.InPreview);
            AddToolsLayoutOption(menu, "Hide tools", ToolsPlacement.Hidden);
            _toolsLayoutButton.ContextMenu = menu;
            menu.IsOpen = true;
        }

        private void AddToolsLayoutOption(ContextMenu menu, string label, ToolsPlacement placement)
        {
            var item = new MenuItem { Header = _toolsPlacement == placement ? "✓  " + label : label };
            item.Click += (s, e) => SetToolsPlacement(placement);
            menu.Items.Add(item);
        }

        private void SetToolsPlacement(ToolsPlacement placement)
        {
            if (_toolsPane.Parent != null && _toolsPlacement == placement) return;
            var parent = _toolsPane.Parent as Grid;
            if (parent != null)
            {
                if (_toolsPane.ActualWidth >= 280) _toolsWidth = _toolsPane.ActualWidth;
                parent.Children.Remove(_toolsPane);
            }

            _toolsPlacement = placement;
            bool docked = placement == ToolsPlacement.Docked;
            bool integrated = placement == ToolsPlacement.InPreview;
            SetToolsColumns(_workspaceGrid, docked, 10);
            SetToolsColumns(_previewGrid, integrated, 5);
            _toolsPane.BorderThickness = integrated ? new Thickness(1, 0, 0, 0) : new Thickness(1);
            _toolsPane.CornerRadius = integrated ? new CornerRadius(0) : new CornerRadius(10);
            if (docked) _workspaceGrid.Children.Add(_toolsPane);
            if (integrated) _previewGrid.Children.Add(_toolsPane);
            _toolsLayoutButton.Content = placement == ToolsPlacement.Hidden ? "Show tools ▾" : "Tools ▾";
            SyncOverlayPosition();
        }

        private void SetToolsColumns(Grid grid, bool visible, double divider)
        {
            grid.ColumnDefinitions[1].Width = new GridLength(visible ? divider : 0);
            ColumnDefinition pane = grid.ColumnDefinitions[2];
            pane.MinWidth = visible ? 286 : 0;
            // Leave space for the preview when restoring a width from a larger window.
            double available = grid.ActualWidth > 0 ? grid.ActualWidth : Width - 30;
            pane.Width = new GridLength(visible ? Math.Max(286, Math.Min(_toolsWidth, available - 530)) : 0);
        }

        private UIElement BuildHeader()
        {
            var header = new Border { Padding = new Thickness(14, 0, 8, 0), BorderThickness = new Thickness(0, 0, 0, 1) };
            header.SetResourceReference(Border.BackgroundProperty, "BgHeaderBrush");
            header.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            var dock = new DockPanel();
            header.Child = dock;

            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            WindowChrome.SetIsHitTestVisibleInChrome(actions, true);
            DockPanel.SetDock(actions, Dock.Right);
            dock.Children.Add(actions);

            AddTool(actions, "Composition", "Set composition duration and render range", (s, e) => OpenCompositionSettings());
            var options = AddTool(actions, "Options ▾", "Editor options", (s, e) =>
            {
                var button = (Button)s;
                button.ContextMenu.PlacementTarget = button;
                button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                button.ContextMenu.IsOpen = true;
            });
            options.ContextMenu = BuildOptionsMenu();
            _btnSave = AddTool(actions, "Save to source", "Replace the original video with your edits (Ctrl+S)",
                async (s, e) => await SaveDirectInPlaceAsync(), DarkTheme.IconSave);
            _btnExport = AddTool(actions, "Export", "Export to a new file (Ctrl+M)",
                (s, e) => OpenExportDialog(), DarkTheme.IconExport, true);
            _btnExport.Margin = new Thickness(0, 0, 16, 0);

            var minimize = DarkTheme.MakeWindowChromeButton("─");
            minimize.Click += (s, e) => WindowState = WindowState.Minimized;
            _btnMaxRestore = DarkTheme.MakeWindowChromeButton("▢");
            _btnMaxRestore.Click += (s, e) =>
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            var close = DarkTheme.MakeWindowChromeButton("✕", true);
            close.Click += (s, e) => Close();
            actions.Children.Add(minimize);
            actions.Children.Add(_btnMaxRestore);
            actions.Children.Add(close);

            var identity = new DockPanel { Margin = new Thickness(0, 0, 16, 0) };
            var mark = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = DarkTheme.MakeIconPath(DarkTheme.IconPlay, Brushes.White, 13)
            };
            mark.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            DockPanel.SetDock(mark, Dock.Left);
            identity.Children.Add(mark);

            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(DarkTheme.MakeLabel("Solo Editor", false, 15, true));
            _lblHeaderInfo = DarkTheme.MakeLabel("Loading media…", true, 11);
            _lblHeaderInfo.TextTrimming = TextTrimming.CharacterEllipsis;
            title.Children.Add(_lblHeaderInfo);
            identity.Children.Add(title);
            dock.Children.Add(identity);
            return header;
        }

        private ContextMenu BuildOptionsMenu()
        {
            var menu = new ContextMenu();
            var shortcuts = new MenuItem { Header = "Keyboard shortcuts" };
            shortcuts.Click += (s, e) => ShowShortcutsHelp();
            menu.Items.Add(shortcuts);
            var reset = new MenuItem { Header = "Reset all edits" };
            reset.Click += (s, e) => ResetAllEdits();
            menu.Items.Add(reset);

            return menu;
        }

        private static void AddWorkspaceSplitter(Grid grid, int index, bool horizontal)
        {
            var splitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                ResizeDirection = horizontal ? GridResizeDirection.Rows : GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                ShowsPreview = true,
                Background = Brushes.Transparent
            };
            if (horizontal) Grid.SetRow(splitter, index);
            else Grid.SetColumn(splitter, index);
            grid.Children.Add(splitter);
        }

        private Border BuildTimelinePanel()
        {
            _timeline = new TimelineControl();
            _timeline.SeekRequested += SeekTimelineTo;
            _timeline.ScrubRequested += t => SeekTimelineTo(t, false);
            _timeline.BeforeEditMutation += PushUndoSnapshot;
            _timeline.LayerSelected += OnOverlayItemSelected;
            _timeline.LayersModified += RefreshAllLists;
            _timeline.LayerPreviewChanged += QueueLayerPreview;
            _timeline.AudioMixChanged += () =>
            {
                if (_mpv != null && _project != null) ApplyPreviewAudio();
            };
            _timeline.QuickActionRequested += HandleTimelineQuickAction;

            var toolbar = new DockPanel();
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var viewTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(viewTools, Dock.Right);
            toolbar.Children.Add(viewTools);
            toolbar.Children.Add(tools);
            _btnUndo = AddTool(tools, "", "Undo (Ctrl+Z)", (s, e) => Undo(), DarkTheme.IconUndo);
            _btnRedo = AddTool(tools, "", "Redo (Ctrl+Y)", (s, e) => Redo(), DarkTheme.IconRedo);
            _btnRedo.Margin = new Thickness(0, 0, 14, 0);
            AddTool(tools, "Trim in", "Trim start to playhead (B)", (s, e) => TrimClipStartAtPlayhead());
            AddTool(tools, "Split", "Split all layers, or only selected layers (C)", (s, e) => SplitClipAtPlayhead(), DarkTheme.IconCut);
            AddTool(tools, "Split All", "Split every layer at the playhead (Shift+C)", (s, e) => SplitAtPlayhead(true));
            AddTool(tools, "Trim out", "Trim end to playhead (N)", (s, e) => TrimClipEndAtPlayhead());
            AddTool(tools, "Duplicate", "Duplicate selection (Ctrl+D)", (s, e) => DuplicateSelectedLayer());
            AddTool(tools, "Delete", "Delete selection (Delete)", (s, e) => DeleteSelectedLayer())
                .Margin = new Thickness(0, 0, 14, 0);

            var add = AddTool(tools, "Add layer ▾", "Add a video, text, image, blur, or crop", (s, e) =>
            {
                var button = (Button)s;
                button.ContextMenu.PlacementTarget = button;
                button.ContextMenu.IsOpen = true;
            });
            add.ContextMenu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
            var addVideo = new MenuItem { Header = "Video file…" };
            addVideo.Click += async (s, e) =>
            {
                var dialog = new OpenFileDialog { Title = "Add video layer", Filter = "Video|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.ts;*.m4v|All files|*.*" };
                if (dialog.ShowDialog(this) == true) await AppendVideoFileToProjectAsync(dialog.FileName, _currentTimelineTime);
            };
            add.ContextMenu.Items.Add(addVideo);
            AddLayerMenuItem(add.ContextMenu, "Text", TextTab, AddNewTextOverlay);
            AddLayerMenuItem(add.ContextMenu, "Image", ImagesTab, AddNewImageOverlay);
            AddLayerMenuItem(add.ContextMenu, "Blur", EffectsTab, AddNewBlurBox);
            AddLayerMenuItem(add.ContextMenu, "Toggle crop", EffectsTab, () => _chkCropEnable.IsChecked = _chkCropEnable.IsChecked != true);

            AddTool(viewTools, "Deselect", "Clear layer selection (Esc)", (s, e) => ClearTimelineSelection());
            AddTool(viewTools, "Waveforms", "Show or hide audio waveforms", (s, e) =>
            {
                _timeline.ShowWaveforms = !_timeline.ShowWaveforms;
                _timeline.Redraw();
            });
            AddTool(viewTools, "Resize", "Expand or restore the timeline", (s, e) =>
            {
                double expandedHeight = Math.Min(420, _timelineRowDef.MaxHeight);
                _timelineRowDef.Height = new GridLength(_timelineRowDef.ActualHeight > 265 ? 260 : expandedHeight);
            });
            return DarkTheme.MakeWorkspacePanel("Timeline", _timeline, toolbar, true);
        }

        private void AddLayerMenuItem(ContextMenu menu, string label, int inspectorTab, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (s, e) =>
            {
                _tabs.SelectedIndex = inspectorTab;
                action();
            };
            menu.Items.Add(item);
        }

        private void BuildMediaAndAudioTabs()
        {
            var binGrid = new Grid { Margin = new Thickness(6) };
            binGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search row
            binGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Column header
            binGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Assets list
            binGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Media actions

            var search = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            search.Children.Add(DarkTheme.MakeLabel("Search media", true, 11));

            _txtProjectSearch = DarkTheme.MakeTextBox("");
            _txtProjectSearch.ToolTip = "Search clips, images & audio assets";
            _txtProjectSearch.Margin = new Thickness(0, 4, 0, 0);
            _txtProjectSearch.TextChanged += (s, e) => RefreshProjectBin();
            search.Children.Add(_txtProjectSearch);
            Grid.SetRow(search, 0);
            binGrid.Children.Add(search);

            var colHdr = new DockPanel { Margin = new Thickness(4, 0, 4, 4) };
            var typeHdr = DarkTheme.MakeLabel("Type", true, 10, true);
            typeHdr.Width = 72;
            typeHdr.TextAlignment = TextAlignment.Right;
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
            _lstProjectBin.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(_lstProjectBin, ScrollBarVisibility.Disabled);
            _lstProjectBin.MouseDoubleClick += (s, e) => AddSelectedBinAssetToTimeline();
            Grid.SetRow(_lstProjectBin, 2);
            binGrid.Children.Add(_lstProjectBin);

            var binFoot = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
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

            var btnDelBin = DarkTheme.MakeButton("Remove");
            btnDelBin.ToolTip = "Remove imported item from Project Bin";
            btnDelBin.Padding = new Thickness(7, 3, 7, 3);
            btnDelBin.Click += (s, e) => DeleteSelectedBinAsset();
            var btnLayer = DarkTheme.MakeButton("+ Layer");
            btnLayer.ToolTip = "Place selected media on a new layer at the playhead";
            btnLayer.Padding = new Thickness(8, 3, 8, 3);
            btnLayer.Margin = new Thickness(0, 0, 4, 0);
            btnLayer.Click += (s, e) => AddSelectedBinAssetToTimeline(true);
            binFoot.Children.Add(btnImport);
            binFoot.Children.Add(btnUse);
            binFoot.Children.Add(btnLayer);
            binFoot.Children.Add(btnDelBin);
            Grid.SetRow(binFoot, 3);
            binGrid.Children.Add(binFoot);

            _tabs.Items.Add(new TabItem { Header = "Media", Content = binGrid });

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

            var tracksHeader = DarkTheme.MakeLabel("Audio tracks", false, 11.5, true);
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
            _tabs.Items.Add(new TabItem { Header = "Audio", Content = scroll });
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
                typeLbl.Width = 72;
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

        private async void AddSelectedBinAssetToTimeline(bool stack = false)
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
                _tabs.SelectedIndex = ImagesTab;
                RefreshAllLists();
                _lstImages.SelectedIndex = _project.Images.Count - 1;
                _lblCutStatus.Text = "Added image '" + asset.Name + "' to Timeline!";
                _lblCutStatus.Foreground = DarkTheme.Success;
            }
            else if ((asset.Kind == "Video" || asset.Kind == "Audio") && !string.IsNullOrEmpty(asset.FilePath) && File.Exists(asset.FilePath))
            {
                await AppendVideoFileToProjectAsync(asset.FilePath, stack ? (double?)_currentTimelineTime : null);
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
            var grid = new Grid { Background = DarkTheme.BrushFrom("#0C0D0F") };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });

            _videoPanel = new WfPanel { BackColor = System.Drawing.Color.Black, Dock = System.Windows.Forms.DockStyle.Fill };
            _wfHost = new WindowsFormsHost { Child = _videoPanel, Margin = new Thickness(16, 12, 16, 12) };
            _wfHost.SizeChanged += (s, e) => SyncOverlayPosition();
            Grid.SetRow(_wfHost, 0);
            grid.Children.Add(_wfHost);

            var footer = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(10, 0, 10, 0)
            };
            footer.SetResourceReference(Border.BackgroundProperty, "BgHeaderBrush");
            footer.SetResourceReference(Border.BorderBrushProperty, "BorderBrushRes");
            var dock = new DockPanel();

            // Timeline position and output duration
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
            sldVol.Width = 50;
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
            foreach (Button transportButton in trans.Children)
            {
                transportButton.Padding = new Thickness(6, 5, 6, 5);
                transportButton.MinWidth = 28;
                System.Windows.Automation.AutomationProperties.SetName(
                    transportButton, (string)transportButton.ToolTip);
            }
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
            clipCard.Children.Add(DarkTheme.MakeLabel("Clips in sequence", false, 12, true));
            _lstClips = new ListBox { Height = 122, Background = DarkTheme.BgInput, Foreground = DarkTheme.TextPrimary, BorderBrush = DarkTheme.BorderBrush, Margin = new Thickness(0, 6, 0, 6) };
            _lstClips.SelectionChanged += (s, e) => LoadSelectedClipToForm();
            clipCard.Children.Add(_lstClips);

            var clipMenu = new ContextMenu();
            var duplicateClip = new MenuItem { Header = "Duplicate clip" };
            duplicateClip.Click += (s, e) => DuplicateSelectedClipFromInspector();
            var deleteClip = new MenuItem { Header = "Delete clip" };
            deleteClip.Click += (s, e) => DeleteSelectedClipFromInspector();
            clipMenu.Items.Add(duplicateClip);
            clipMenu.Items.Add(deleteClip);
            _lstClips.ContextMenu = clipMenu;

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
            spdBox.Children.Add(DarkTheme.MakeLabel("Speed and scale", false, 12, true));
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

            spdBox.Children.Add(DarkTheme.MakeLabel("Clip scale", true, 11));
            var sclRow = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            sclRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sclRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            _sldClipScale = DarkTheme.MakeSlider(10, 400, 100, 1);
            _lblClipScale = DarkTheme.MakeLabel("100%", false, 11.5, true);
            _sldClipScale.PreviewMouseLeftButtonDown += (s, e) => PushUndoSnapshot();
            _sldClipScale.ValueChanged += (s, e) =>
            {
                if (_updatingClipUi || _project == null) return;
                var clip = GetTargetSelectedClip();
                if (clip == null) return;
                clip.ScalePercent = Math.Round(_sldClipScale.Value);
                QueueLayerPreview();
                _lblClipScale.Text = string.Format("{0:0}%", clip.ScalePercent);
                UpdateClipListEntry(clip);
                _timeline.Redraw();
            };
            Grid.SetColumn(_sldClipScale, 0);
            Grid.SetColumn(_lblClipScale, 1);
            sclRow.Children.Add(_sldClipScale);
            sclRow.Children.Add(_lblClipScale);
            spdBox.Children.Add(sclRow);

            var btnResetClipScale = DarkTheme.MakeButton("Reset scale");
            btnResetClipScale.Click += (s, e) => { PushUndoSnapshot(); _sldClipScale.Value = 100; };
            spdBox.Children.Add(btnResetClipScale);

            sp.Children.Add(DarkTheme.MakeCard(spdBox));
            return MakeTab("Clips", sp);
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

            return MakeTab("Effects", sp);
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
                _overlayWindow.ItemSelected += id => { _timeline.SetSelectedLayer(id); OnOverlayItemSelected(id); };
                _overlayWindow.FilesDropped += async (files, normPos) => await HandleDroppedFilesAsync(files, normPos, true);
                _overlayWindow.OverlayContextAction += (id, action) => HandleOverlayContextAction(id, action);
                _overlayWindow.Show();
                SyncOverlayPosition();

                _mpv = new MpvIpcHost();
                _mpv.TimeChanged += QueuePreviewTime;
                _mpv.AudioNamesChanged += (path, names) => Dispatcher.BeginInvoke(new Action(() => RefreshPreviewTrackNames(path, names)));
                _mpv.FileLoaded += () => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_mpv == null) return;
                    _mpv.InvalidateAudioMix();
                    ApplyPreviewAudio();
                    ApplyPreviewVideo();
                }));
                _mpv.PauseChanged += p => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _btnPlayPause.Content = DarkTheme.MakeIconPath(p ? DarkTheme.IconPlay : DarkTheme.IconPause, DarkTheme.TextPrimary, 12);
                }));

                await _mpv.StartAsync(_videoPanel.Handle, _inputFilePath, _initialStartSec);
                _mpv.SetVolume(80);
                _lastMpvTime = _initialStartSec;
                _activePreviewClipId = _project.Clips.Count > 0 ? _project.Clips[0].Id : null;
                _currentTimelineTime = _initialStartSec;
                ApplyPreviewAudio();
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
                chk.Checked += (s, e) => { tr.Included = true; if (_mpv != null) ApplyPreviewAudio(); _timeline.Redraw(); };
                chk.Unchecked += (s, e) => { tr.Included = false; if (_mpv != null) ApplyPreviewAudio(); _timeline.Redraw(); };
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
                    if (_mpv != null) ApplyPreviewAudio();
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
            if (_overlayWindow != null && !_overlayResizeTimer.IsEnabled) _overlayResizeTimer.Start();
        }

        private void UpdateOverlayPosition()
        {
            if (_overlayWindow == null || _wfHost == null || !IsVisible || WindowState == WindowState.Minimized ||
                PresentationSource.FromVisual(_wfHost) == null) return;
            var source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return;
            Point pt = _wfHost.PointToScreen(new Point(0, 0));
            var scale = source.CompositionTarget.TransformToDevice;
            _overlayWindow.SyncPosition(new Point(pt.X / scale.M11, pt.Y / scale.M22),
                _wfHost.ActualWidth, _wfHost.ActualHeight);
        }

        private void RefreshOverlayNow(bool timingOnly = false)
        {
            if (_overlayWindow != null) _overlayWindow.RefreshOverlays(_project, _currentTimelineTime, timingOnly);
        }

        private void QueuePreviewTime(double time)
        {
            Interlocked.Exchange(ref _latestPreviewTime, time);
            if (Interlocked.Exchange(ref _previewUpdatePending, 1) != 0) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                Interlocked.Exchange(ref _previewUpdatePending, 0);
                OnMpvTimeChanged(Interlocked.CompareExchange(ref _latestPreviewTime, 0, 0));
            }));
        }

        private void OnMpvTimeChanged(double sourceSec)
        {
            if (_project == null || DateTime.UtcNow < _ignorePreviewUntil) return;
            var active = FindClipById(_activePreviewClipId);
            if (active == null) return;
            _lastMpvTime = sourceSec;
            double position = active.TimelineStart + Math.Max(0, sourceSec - active.SourceStart) / active.Speed;
            if (_chkPreviewEdits.IsChecked == true && _mpv != null && !_mpv.IsPaused)
            {
                double boundary = active.TimelineEnd;
                foreach (var clip in _project.Clips)
                    if (_project.IsVideoAbove(clip.VideoTrack, active.VideoTrack) && clip.TimelineStart > _currentTimelineTime + 0.001)
                        boundary = Math.Min(boundary, clip.TimelineStart);

                if (position >= boundary - 0.045)
                {
                    var next = _project.FindClipAtTimelineTime(boundary);
                    if (next == null)
                        next = _project.Clips.FirstOrDefault(c => c.TimelineStart >= boundary);
                    if (next == null)
                    {
                        _mpv.Pause();
                        SeekTimelineTo(_project.Clips[0].TimelineStart);
                    }
                    else
                    {
                        SeekTimelineTo(Math.Max(boundary, next.TimelineStart), true, false);
                    }
                    return;
                }
            }
            UpdatePreviewTime(Math.Min(position, active.TimelineEnd));
            if (active.Transform != null && active.Transform.IsAnimated)
            {
                if (CanUseGpuPreview(active, _currentTimelineTime)) ApplyPreviewVideo(false);
                else QueueLayerPreview();
            }
            else if (_mpv != null && active.ZoomKeys != null && active.ZoomKeys.Count > 0)
            {
                ApplyPreviewVideo(false);
            }
        }

        private void UpdatePreviewTime(double timelineSec)
        {
            _currentTimelineTime = timelineSec;
            _timeline.UpdateTime(timelineSec);
            RefreshTimeLabel();
            RefreshOverlayNow(true);
            ApplyPreviewAudio();
        }

        private void SeekTimelineTo(double timelineSec)
        {
            SeekTimelineTo(timelineSec, true);
        }

        private void SeekTimelineTo(double timelineSec, bool exact, bool pauseOnLoad = true)
        {
            if (_project == null || _project.Clips.Count == 0) return;
            double clamped = Math.Max(0, Math.Min(Math.Max(0, _project.ComputeRulerDuration() - 0.001), timelineSec));
            VideoClipItem clip;
            double srcSec = _project.TimelineTimeToSourceTime(clamped, out clip);
            UpdatePreviewTime(clamped);
            _ignorePreviewUntil = DateTime.UtcNow.AddMilliseconds(exact ? 150 : 220);
            if (clip == null || _mpv == null) return;

            string file = clip.SourceFilePath ?? _project.Source.FilePath;
            bool changesFile = !string.Equals(_currentLoadedMpvFile, file, StringComparison.OrdinalIgnoreCase);
            if (changesFile && !exact) return;
            _activePreviewClipId = clip.Id;
            if (changesFile)
            {
                _mpv.LoadFile(file, srcSec, pauseOnLoad && _mpv.IsPaused);
                _currentLoadedMpvFile = file;
            }
            else
            {
                _mpv.SeekAbsolute(srcSec, exact);
            }
            _mpv.SetSpeed(_chkPreviewEdits.IsChecked == true ? clip.Speed : 1);
            ApplyPreviewVideo();
            if (!changesFile) ApplyPreviewAudio();
        }

        private static bool CanUseGpuPreview(VideoClipItem clip, double at)
        {
            if (clip == null) return true;
            var t = clip.Transform == null ? null : clip.Transform.At(clip.SourceStart + (at - clip.TimelineStart) * clip.Speed);
            if (t == null) return true;
            return Math.Abs(t.ScaleX - t.ScaleY) < 0.002 &&
                   Math.Abs(t.Rotation) < 0.01 &&
                   Math.Abs(t.Opacity - 1.0) < 0.002 &&
                   Math.Abs(t.AnchorX - 0.5) < 0.002 &&
                   Math.Abs(t.AnchorY - 0.5) < 0.002;
        }

        private void QueueLayerPreview()
        {
            if (_mpv != null && _project != null)
            {
                var clip = _chkPreviewEdits.IsChecked == true ? FindClipById(_activePreviewClipId) : null;
                if (CanUseGpuPreview(clip, _currentTimelineTime))
                {
                    ApplyPreviewVideo(false);
                    return;
                }
            }
            if (!_layerPreviewTimer.IsEnabled) _layerPreviewTimer.Start();
        }

        private void ApplyPreviewVideo(bool refreshPausedFrame = false)
        {
            if (_mpv == null || _project == null) return;
            var clip = _chkPreviewEdits.IsChecked == true ? FindClipById(_activePreviewClipId) : null;
            if (clip == null)
            {
                _mpv.ApplyVideoFilter("", false);
                _mpv.SetVideoZoomAndPan(1.0, 0, 0);
                return;
            }

            if (CanUseGpuPreview(clip, _currentTimelineTime))
            {
                var t = clip.Transform == null
                    ? new LayerTransform()
                    : clip.Transform.At(clip.SourceStart + (_currentTimelineTime - clip.TimelineStart) * clip.Speed);
                double totalScale = t.UniformScale * t.ScaleX * (clip.ScalePercent / 100.0) * (clip.ZoomAt(_currentTimelineTime) / 100.0);
                _mpv.ApplyVideoFilter("", false);
                _mpv.SetVideoZoomAndPan(totalScale, t.OffsetX, t.OffsetY);
                return;
            }

            _mpv.ApplyVideoFilter(LayerTransformFilter.Preview(clip,
                Math.Max(2, _project.Source.Width), Math.Max(2, _project.Source.Height), _currentTimelineTime), refreshPausedFrame);
            _mpv.SetVideoZoomAndPan(clip.ZoomAt(_currentTimelineTime) / 100.0, 0, 0);
        }

        private void ApplyPreviewAudio()
        {
            if (_mpv == null || _project == null) return;
            bool original = string.Equals(_currentLoadedMpvFile, _project.Source.FilePath, StringComparison.OrdinalIgnoreCase);
            var tracks = new List<AudioTrackInfo>();
            foreach (var track in _project.Source.AudioTracks)
            {
                var clip = track.Clips.FirstOrDefault(c =>
                    string.Equals(c.SourceFilePath ?? _project.Source.FilePath, _currentLoadedMpvFile, StringComparison.OrdinalIgnoreCase) &&
                    _currentTimelineTime >= c.TimelineStart && _currentTimelineTime < c.TimelineEnd);
                if (clip == null) continue;
                tracks.Add(new AudioTrackInfo
                {
                    AudioOrderIndex = original && string.IsNullOrEmpty(clip.SourceFilePath) ? track.AudioOrderIndex : clip.SourceAudioIndex,
                    Included = track.Included,
                    Volume = track.Volume,
                    PreviewGainFilter = clip.GainFilter(true)
                });
            }
            _mpv.ApplyMultiTrackAudio(tracks.GroupBy(t => t.AudioOrderIndex).Select(g => g.First()).ToList());
        }

        private void RefreshPreviewTrackNames(string path, List<string> names)
        {
            if (_project == null || string.IsNullOrEmpty(path) ||
                !string.Equals(path, _currentLoadedMpvFile, StringComparison.OrdinalIgnoreCase)) return;
            bool changed = false;
            foreach (var track in _project.Source.AudioTracks)
            {
                var clip = track.Clips.FirstOrDefault(c =>
                    string.Equals(c.SourceFilePath ?? _project.Source.FilePath, path, StringComparison.OrdinalIgnoreCase));
                if (clip == null) continue;
                int index = string.IsNullOrEmpty(clip.SourceFilePath) ? track.AudioOrderIndex : clip.SourceAudioIndex;
                if (index < 0 || index >= names.Count || string.IsNullOrWhiteSpace(names[index])) continue;
                if (!string.IsNullOrWhiteSpace(track.Title) &&
                    !string.Equals(track.Title, "Audio " + (index + 1), StringComparison.OrdinalIgnoreCase)) continue;
                if (track.Title == names[index]) continue;
                track.Title = names[index];
                changed = true;
            }
            if (!changed) return;
            PopulateAudioTracksUi();
            _timeline.Redraw();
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
                if (_mpv != null) ApplyPreviewAudio();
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
            if (!_syncingInspector) _timeline.SetSelectedLayer(c.Id);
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
            SplitAtPlayhead(false);
        }

        private void SplitAtPlayhead(bool forceAll)
        {
            if (_project == null || _project.Clips.Count == 0) return;

            double at = _currentTimelineTime;
            var selected = forceAll ? null : _timeline.SelectedIds;
            var videos = _project.Clips.Where(c => SplitTarget(selected, c.Id, at, c.TimelineStart, c.TimelineEnd, c.Speed)).ToList();
            var audio = _project.Source.AudioTracks.SelectMany(tr => tr.Clips
                .Where(c =>
                    SplitTarget(selected, c.Id, at, c.TimelineStart, c.TimelineEnd, c.Speed) ||
                    (videos.Any(vc => vc.VideoTrack == tr.VideoTrack &&
                                      c.TimelineEnd > vc.TimelineStart + 0.001 &&
                                      c.TimelineStart < vc.TimelineEnd - 0.001) &&
                     SplitTarget(null, c.Id, at, c.TimelineStart, c.TimelineEnd, c.Speed))))
                .GroupBy(c => c.Id).Select(g => g.First()).ToList();
            var overlays = _project.Texts.Where(t => SplitTarget(selected, t.Id, at, t.StartSec, t.EndSec)).Select(t => t.Id)
                .Concat(_project.Images.Where(t => SplitTarget(selected, t.Id, at, t.StartSec, t.EndSec)).Select(t => t.Id))
                .Concat(_project.Blurs.Where(t => SplitTarget(selected, t.Id, at, t.StartSec, t.EndSec)).Select(t => t.Id))
                .Concat(_project.AudioMutes.Where(t => SplitTarget(selected, t.Id, at, t.StartSec, t.EndSec)).Select(t => t.Id)).ToList();
            int count = videos.Count + audio.Count + overlays.Count;
            if (count == 0)
            {
                _lblCutStatus.Text = selected == null || selected.Count == 0 ? "No layer crosses the playhead." : "No selected layer crosses the playhead.";
                return;
            }

            PushUndoSnapshot();
            foreach (var clip in videos) _project.SplitClipAtTimelineTime(at, clip.Id);
            foreach (var clip in audio) _project.SplitAudioClipAtTimelineTime(clip.AudioOrderIndex, at, clip.Id);
            foreach (var id in overlays) SplitOverlayLayerAtTimelineTime(id, at);
            var visible = _project.FindClipAtTimelineTime(at);
            if (visible != null) _activePreviewClipId = visible.Id;
            RefreshAllLists();
            _lblCutStatus.Foreground = DarkTheme.TextPrimary;
            _lblCutStatus.Text = string.Format("Split {0} {1} at playhead.", count, count == 1 ? "layer" : "layers");
        }

        private static bool SplitTarget(HashSet<string> selected, string id, double at, double start, double end, double speed = 1)
        {
            double margin = Math.Max(0.08, 0.08 / speed);
            return (selected == null || selected.Count == 0 || selected.Contains(id)) && at > start + margin && at < end - margin;
        }

        private void ClearTimelineSelection()
        {
            _timeline.SetSelectedLayer(null);
            if (_overlayWindow != null) _overlayWindow.SelectedItemId = null;
            RefreshOverlayNow();
            _lblCutStatus.Text = "No selection. Split applies to every layer under the playhead.";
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
                    Transform = txt.Transform == null ? null : txt.Transform.Copy(),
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
                    Transform = img.Transform == null ? null : img.Transform.Copy(),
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
                    Transform = bl.Transform == null ? null : bl.Transform.Copy(),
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
            var mute = _project.AudioMutes.FirstOrDefault(m => m.Id == id);
            if (mute != null && SplitTarget(null, mute.Id, timelineSec, mute.StartSec, mute.EndSec))
            {
                _project.AudioMutes.Add(new AudioMuteRange
                {
                    TargetTrackIndex = mute.TargetTrackIndex,
                    TrackLabel = mute.TrackLabel,
                    StartSec = timelineSec,
                    EndSec = mute.EndSec
                });
                mute.EndSec = timelineSec;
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

        private void DeleteTrackGroupById(int trackKey)
        {
            if (_project == null) return;
            PushUndoSnapshot();
            if (!_project.DeleteTrackGroup(trackKey))
            {
                if (_undoStack.Count > 0) _undoStack.RemoveAt(_undoStack.Count - 1);
                UpdateUndoRedoButtons();
                _lblCutStatus.Text = "Cannot delete: need at least 1 video track.";
                _lblCutStatus.Foreground = DarkTheme.Warning;
                return;
            }
            _timeline.SelectedIds.Clear();
            _timeline.SetSelectedLayer(null);
            RefreshAllLists();
            _timeline.SetProject(_project);
            SeekTimelineTo(_currentTimelineTime);
            _lblCutStatus.Text = "Track group deleted! (Ctrl+Z to Undo)";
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
            var track = _project.Clips.Where(c => c.VideoTrack == clip.VideoTrack).ToList();
            int next = track.IndexOf(clip) + delta;
            if (next < 0 || next >= track.Count) return;
            PushUndoSnapshot();
            _project.MoveClipToIndex(clip.Id, _project.Clips.IndexOf(track[next]));
            _timeline.SetSelectedLayer(clip.Id);
            RefreshAllLists();
            SeekTimelineTo(clip.TimelineStart + 0.01);
            _lblCutStatus.Text = "Clip moved to slot #" + (next + 1);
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

            var clip = FindClipById(_timeline.SelectedId) ?? (_project == null ? null : _project.FindClipAtTimelineTime(_currentTimelineTime));
            if (clip == null) return;
            double origStart = clip.TimelineStart;
            double origEnd = clip.TimelineEnd;
            double offset = _currentTimelineTime - clip.TimelineStart;
            if (offset <= 0.05) return;
            double newSrcStart = clip.SourceStart + offset * clip.Speed;
            if (newSrcStart >= clip.SourceEnd - 0.2) newSrcStart = clip.SourceEnd - 0.2;
            PushUndoSnapshot();
            double deltaTl = (newSrcStart - clip.SourceStart) / clip.Speed;
            clip.SourceStart = Math.Max(0, newSrcStart);
            clip.TimelineStart += deltaTl;
            foreach (var tr in _project.Source.AudioTracks.Where(t => t.VideoTrack == clip.VideoTrack))
            {
                foreach (var ac in tr.Clips)
                {
                    if (ac.TimelineEnd > origStart + 0.001 && ac.TimelineStart < origEnd - 0.001 &&
                        _currentTimelineTime > ac.TimelineStart + 0.05 && _currentTimelineTime < ac.TimelineEnd - 0.15)
                    {
                        double aOff = _currentTimelineTime - ac.TimelineStart;
                        double aNewSrc = ac.SourceStart + aOff * ac.Speed;
                        if (aNewSrc >= ac.SourceEnd - 0.15) aNewSrc = ac.SourceEnd - 0.15;
                        double aDeltaTl = (aNewSrc - ac.SourceStart) / ac.Speed;
                        ac.SourceStart = Math.Max(0, aNewSrc);
                        ac.TimelineStart += aDeltaTl;
                    }
                }
                _project.RecalculateAudioTrackLayout(tr);
            }
            _project.RecalculateClipLayout();
            _currentTimelineTime = clip.TimelineStart;
            RefreshAllLists();
            SeekTimelineTo(_currentTimelineTime);
            _lblCutStatus.Text = "Trimmed clip & audio start!";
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

            var clip = FindClipById(_timeline.SelectedId) ?? (_project == null ? null : _project.FindClipAtTimelineTime(_currentTimelineTime));
            if (clip == null) return;
            double origStart = clip.TimelineStart;
            double origEnd = clip.TimelineEnd;
            double offset = _currentTimelineTime - clip.TimelineStart;
            if (offset < 0.2) return;
            double newSrcEnd = clip.SourceStart + offset * clip.Speed;
            if (newSrcEnd <= clip.SourceStart + 0.2) newSrcEnd = clip.SourceStart + 0.2;
            PushUndoSnapshot();
            double clipMaxDur = clip.MediaDuration > 0 ? clip.MediaDuration : _project.Source.DurationSec;
            clip.SourceEnd = Math.Min(clipMaxDur, newSrcEnd);
            foreach (var tr in _project.Source.AudioTracks.Where(t => t.VideoTrack == clip.VideoTrack))
            {
                foreach (var ac in tr.Clips)
                {
                    if (ac.TimelineEnd > origStart + 0.001 && ac.TimelineStart < origEnd - 0.001 &&
                        _currentTimelineTime > ac.TimelineStart + 0.15 && _currentTimelineTime < ac.TimelineEnd - 0.05)
                    {
                        double aOff = _currentTimelineTime - ac.TimelineStart;
                        double aNewEnd = ac.SourceStart + aOff * ac.Speed;
                        if (aNewEnd <= ac.SourceStart + 0.15) aNewEnd = ac.SourceStart + 0.15;
                        double aMaxDur = ac.MediaDuration > 0 ? ac.MediaDuration : clipMaxDur;
                        ac.SourceEnd = Math.Min(aMaxDur, aNewEnd);
                    }
                }
                _project.RecalculateAudioTrackLayout(tr);
            }
            _project.RecalculateClipLayout();
            if (_currentTimelineTime > clip.TimelineEnd) _currentTimelineTime = Math.Max(0, clip.TimelineEnd - 0.05);
            RefreshAllLists();
            _lblCutStatus.Text = "Trimmed clip & audio end!";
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
            if (_project == null) return;
            if (string.IsNullOrEmpty(id))
            {
                if (_overlayWindow != null) _overlayWindow.SelectedItemId = null;
                RefreshLayerProperties();
                RefreshOverlayNow();
                return;
            }
            if (_tabs.SelectedItem == _layerPropertiesTab)
            {
                if (_overlayWindow != null) _overlayWindow.SelectedItemId = id;
                RefreshLayerProperties();
                RefreshOverlayNow();
                return;
            }
            bool wasSyncing = _syncingInspector;
            _syncingInspector = true;
            try
            {
                if (_overlayWindow != null) _overlayWindow.SelectedItemId = id;
                for (int i = 0; i < _project.Clips.Count; i++)
                    if (_project.Clips[i].Id == id)
                    {
                        _tabs.SelectedIndex = ClipsTab;
                        _lstClips.SelectedIndex = i;
                        LoadSelectedClipToForm();
                        return;
                    }
                for (int i = 0; i < _project.Texts.Count; i++)
                    if (_project.Texts[i].Id == id) { _tabs.SelectedIndex = TextTab; _lstTexts.SelectedIndex = i; return; }
                for (int i = 0; i < _project.Images.Count; i++)
                    if (_project.Images[i].Id == id) { _tabs.SelectedIndex = ImagesTab; _lstImages.SelectedIndex = i; return; }
                for (int i = 0; i < _project.Blurs.Count; i++)
                    if (_project.Blurs[i].Id == id) { _tabs.SelectedIndex = EffectsTab; _lstBlurs.SelectedIndex = i; return; }
            }
            finally { _syncingInspector = wasSyncing; }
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
            if (!_syncingInspector) _timeline.SetSelectedLayer(t.Id);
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
            ((ListBoxItem)_lstTexts.Items[idx]).Content = t.DisplayLabel;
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
            if (!_syncingInspector) _timeline.SetSelectedLayer(im.Id);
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
            ((ListBoxItem)_lstImages.Items[idx]).Content = im.DisplayLabel;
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
            if (!_syncingInspector) _timeline.SetSelectedLayer(bl.Id);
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
            ((ListBoxItem)_lstBlurs.Items[idx]).Content = bl.DisplayLabel;
            _timeline.Redraw();
            RefreshOverlayNow();
        }

        private void RefreshAllLists()
        {
            if (_project == null) return;
            _project.RecalculateClipLayout();

            int selC = _lstClips != null ? _lstClips.SelectedIndex : -1;
            _syncingInspector = true;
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
            foreach (var t in _project.Texts) _lstTexts.Items.Add(new ListBoxItem { Content = t.DisplayLabel });
            if (selT >= 0 && selT < _lstTexts.Items.Count) _lstTexts.SelectedIndex = selT;

            _lstImages.Items.Clear();
            foreach (var im in _project.Images) _lstImages.Items.Add(new ListBoxItem { Content = im.DisplayLabel });
            if (selI >= 0 && selI < _lstImages.Items.Count) _lstImages.SelectedIndex = selI;

            _lstBlurs.Items.Clear();
            foreach (var bl in _project.Blurs) _lstBlurs.Items.Add(new ListBoxItem { Content = bl.DisplayLabel });
            if (selB >= 0 && selB < _lstBlurs.Items.Count) _lstBlurs.SelectedIndex = selB;

            _lstMutes.Items.Clear();
            foreach (var mu in _project.AudioMutes) _lstMutes.Items.Add(mu.DisplayLabel);
            _syncingInspector = false;
            _timeline.PruneSelection();
            RefreshLayerProperties();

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
            _project.Source.AudioTracks.RemoveAll(t => t.ImportedOriginal != null);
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
            if (_mpv != null) ApplyPreviewAudio();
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

        private void OpenCompositionSettings()
        {
            if (_project == null || _isSaving) return;
            var dialog = new Window
            {
                Title = "Composition",
                Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 380,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize
            };
            dialog.SetResourceReference(BackgroundProperty, "BgWindowBrush");
            var form = new StackPanel { Margin = new Thickness(16) };
            var duration = AddTimeField(form, "Composition duration", TimeFormat.FormatFull(_project.ComputeRulerDuration()));
            var start = AddTimeField(form, "Render start", TimeFormat.FormatFull(_project.GetRenderStart()));
            var end = AddTimeField(form, "Render end", _project.RenderEnd.HasValue ? TimeFormat.FormatFull(_project.GetRenderEnd()) : "");
            end.ToolTip = "Leave blank to follow the end of the video.";
            var hint = DarkTheme.MakeLabel("Use seconds or mm:ss.ff. Empty render end follows the video.", true, 11);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 3, 0, 12);
            form.Children.Add(hint);

            var apply = DarkTheme.MakeButton("Apply", true);
            apply.IsDefault = true;
            apply.HorizontalAlignment = HorizontalAlignment.Right;
            apply.Click += (sender, args) =>
            {
                double length, renderStart, renderEnd = 0;
                bool explicitEnd = !string.IsNullOrWhiteSpace(end.Text);
                if (!TryReadTime(duration.Text, out length) || length < 1 ||
                    !TryReadTime(start.Text, out renderStart) ||
                    (explicitEnd && !TryReadTime(end.Text, out renderEnd)))
                {
                    hint.Text = "Enter a valid time. Composition must be at least one second.";
                    return;
                }

                double mediaEnd = _project.ComputeTotalOutputDuration();
                double effectiveEnd = explicitEnd ? renderEnd : mediaEnd;
                if ((explicitEnd && renderEnd > Math.Max(length, mediaEnd)) || effectiveEnd <= renderStart + 0.01)
                {
                    hint.Text = "Render end must follow render start and fit inside the composition.";
                    return;
                }
                PushUndoSnapshot();
                _project.CompositionDuration = length;
                _project.RenderStart = renderStart;
                _project.RenderEnd = explicitEnd ? (double?)renderEnd : null;
                _timeline.FitZoomToView();
                RefreshAllLists();
                dialog.DialogResult = true;
            };
            form.Children.Add(apply);
            dialog.Content = form;
            dialog.ShowDialog();
        }

        private static TextBox AddTimeField(StackPanel form, string label, string value)
        {
            form.Children.Add(DarkTheme.MakeLabel(label, true, 11));
            var field = DarkTheme.MakeTextBox(value);
            field.Margin = new Thickness(0, 4, 0, 9);
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            form.Children.Add(field);
            return field;
        }

        private static bool TryReadTime(string value, out double seconds)
        {
            seconds = 0;
            string[] parts = value.Trim().Split(':');
            if (parts.Length > 3) return false;
            foreach (string part in parts)
            {
                double segment;
                if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out segment))
                    return false;
                seconds = seconds * 60 + segment;
            }
            return !double.IsNaN(seconds) && seconds >= 0 && seconds <= 86400;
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
                "Replace the original video with the rendered range?\n" +
                TimeFormat.FormatFull(_project.GetRenderStart()) + " – " + TimeFormat.FormatFull(_project.GetRenderEnd()),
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
                RenderStart = _project.GetRenderStart(),
                RenderEnd = _project.GetRenderEnd(),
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
                        File.Replace(tmpOut, _inputFilePath, null);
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
                    ApplyPreviewAudio();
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
                    if (id.StartsWith("track:"))
                    {
                        int tKey;
                        if (int.TryParse(id.Substring("track:".Length), out tKey))
                        {
                            if (_project.DeleteTrackGroup(tKey)) delCount++;
                        }
                        continue;
                    }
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

            if (_tabs.SelectedIndex == TextTab && _lstTexts.SelectedIndex >= 0 && _lstTexts.SelectedIndex < _project.Texts.Count)
            {
                PushUndoSnapshot();
                _project.Texts.RemoveAt(_lstTexts.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == ImagesTab && _lstImages.SelectedIndex >= 0 && _lstImages.SelectedIndex < _project.Images.Count)
            {
                PushUndoSnapshot();
                _project.Images.RemoveAt(_lstImages.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == EffectsTab && _lstBlurs.SelectedIndex >= 0 && _lstBlurs.SelectedIndex < _project.Blurs.Count)
            {
                PushUndoSnapshot();
                _project.Blurs.RemoveAt(_lstBlurs.SelectedIndex);
                RefreshAllLists();
            }
            else if (_tabs.SelectedIndex == ClipsTab && _lstClips != null && _lstClips.SelectedIndex >= 0 && _lstClips.SelectedIndex < _project.Clips.Count)
            {
                DeleteClipById(_project.Clips[_lstClips.SelectedIndex].Id);
            }
        }

        private void ShowShortcutsHelp()
        {
            string msg =
                "Space / K        Play / Pause\n" +
                "J / L            Seek Back 2s / 2x Speed Play\n" +
                "PageUp / Ctrl+←  Previous Frame\n" +
                "PageDn / Ctrl+→  Next Frame\n" +
                "Left / Right     Seek -5s / +5s\n" +
                "Home / End       Jump to Start / End\n" +
                "C / Ctrl+Shift+D Split selected layers, or all if none selected\n" +
                "Shift+C          Split all layers at playhead\n" +
                "Ctrl+Click / Ctrl+A Add to selection / select all layers\n" +
                "Esc              Clear layer selection\n" +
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
            if (cmd == "video_track_order")
            {
                SeekTimelineTo(_currentTimelineTime);
                RefreshOverlayNow();
                return;
            }
            const string properties = "layer_properties:";
            if (cmd.StartsWith(properties, StringComparison.Ordinal))
            {
                _timeline.SetSelectedLayer(cmd.Substring(properties.Length));
                _tabs.SelectedItem = _layerPropertiesTab;
                RefreshLayerProperties();
                return;
            }
            if (cmd == "split") SplitClipAtPlayhead();
            else if (cmd.StartsWith("duplicate_clip:")) DuplicateClipById(cmd.Substring("duplicate_clip:".Length));
            else if (cmd.StartsWith("delete_clip:")) DeleteClipById(cmd.Substring("delete_clip:".Length));
            else if (cmd.StartsWith("delete_track:"))
            {
                int trackKey;
                if (int.TryParse(cmd.Substring("delete_track:".Length), out trackKey))
                    DeleteTrackGroupById(trackKey);
            }
            else if (cmd == "trim_in") TrimClipStartAtPlayhead();
            else if (cmd == "trim_out") TrimClipEndAtPlayhead();
            else if (cmd == "add_text") { _tabs.SelectedIndex = TextTab; AddNewTextOverlay(); }
            else if (cmd == "add_img") { _tabs.SelectedIndex = ImagesTab; AddNewImageOverlay(); }
            else if (cmd == "add_blur") { _tabs.SelectedIndex = EffectsTab; AddNewBlurBox(); }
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
                            var original = tr.ImportedOriginal;
                            var restored = new AudioClipItem
                            {
                                AudioOrderIndex = tr.AudioOrderIndex,
                                SourceAudioIndex = original == null ? 0 : original.SourceAudioIndex,
                                SourceFilePath = original == null ? null : original.SourceFilePath,
                                MediaDuration = original == null ? _project.Source.DurationSec : original.MediaDuration,
                                SourceEnd = original == null ? _project.Source.DurationSec : original.SourceEnd,
                                TimelineStart = original == null ? 0 : original.TimelineStart
                            };
                            tr.Clips = new List<AudioClipItem> { restored };
                            if (original != null) ExtractImportedWaveformsAsync(_project, original.SourceFilePath, tr.Clips);
                            _timeline.SetSelectedLayer(tr.Clips[0].Id);
                            break;
                        }
                    }
                    if (_mpv != null) ApplyPreviewAudio();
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
            _timeline.SetSelectedLayer(id);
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
                        Transform = txt.Transform == null ? null : txt.Transform.Copy(),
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
                        Transform = im.Transform == null ? null : im.Transform.Copy(),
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
                        Transform = bl.Transform == null ? null : bl.Transform.Copy(),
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

            _timeline.SetSelectedLayer(newSelected.FirstOrDefault());
            _timeline.SelectedIds.UnionWith(newSelected);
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

        private async Task HandleDroppedFilesAsync(string[] files, Point? dropNormPos, bool stackVideo = false, double? dropTime = null)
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
                _tabs.SelectedIndex = ImagesTab;
                RefreshAllLists();
                _lstImages.SelectedIndex = _project.Images.Count - 1;
                _lblCutStatus.Text = string.Format("Added {0} image overlay(s) via Drag & Drop!", droppedImages.Count);
                _lblCutStatus.Foreground = DarkTheme.Success;
            }

            if (droppedMedia.Count > 0)
            {
                int startIdx = 0;
                if (_project == null || _project.Clips.Count == 0)
                {
                    await LoadNewClipAsync(droppedMedia[0]);
                    startIdx = 1;
                }
                double? at = stackVideo ? (dropTime ?? _currentTimelineTime) : (double?)null;
                for (int i = startIdx; i < droppedMedia.Count; i++)
                {
                    await AppendVideoFileToProjectAsync(droppedMedia[i], at);
                }
            }
        }

        private async Task AppendVideoFileToProjectAsync(string newVideoPath, double? overlayStart = null)
        {
            if (string.IsNullOrEmpty(newVideoPath) || !File.Exists(newVideoPath)) return;
            if (_project == null)
            {
                await LoadNewClipAsync(newVideoPath);
                return;
            }

            await _mediaImports.WaitAsync();
            var project = _project;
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

                if (_project != project || project == null) return;
                PushUndoSnapshot();

                double insertStart = overlayStart ?? (_project.Clips.Count > 0 ? _project.Clips.Max(c => c.TimelineEnd) : 0.0);
                int videoTrack = _project.Clips.Select(c => c.VideoTrack)
                    .Concat(_project.Source.AudioTracks.Select(t => t.VideoTrack))
                    .DefaultIfEmpty(-1).Max() + 1;
                var newClip = new VideoClipItem
                {
                    SourceFilePath = newVideoPath,
                    VideoTrack = videoTrack,
                    MediaDuration = info.DurationSec,
                    SourceStart = 0.0,
                    SourceEnd = info.DurationSec,
                    TimelineStart = insertStart,
                    Speed = 1.0,
                    ScalePercent = 100.0
                };
                bool hasVideo = info.HasVideo;
                if (hasVideo) _project.Clips.Add(newClip);

                // Add to Project Bin Assets
                string fn = Path.GetFileName(newVideoPath);
                if (!_project.BinAssets.Any(asset => string.Equals(asset.FilePath, newVideoPath, StringComparison.OrdinalIgnoreCase)))
                    _project.BinAssets.Add(new ProjectBinAsset
                {
                    Name = fn,
                    Kind = hasVideo ? "Video" : "Audio",
                    FilePath = newVideoPath,
                    Details = string.Format("{0}x{1} • {2}", info.Width, info.Height, TimeFormat.FormatShort(info.DurationSec))
                });

                var importedAudio = new List<AudioClipItem>();
                if (info.AudioTracks != null && info.AudioTracks.Count > 0)
                {
                    for (int ti = 0; ti < info.AudioTracks.Count; ti++)
                    {
                        var srcTr = info.AudioTracks[ti];
                        var destTr = new AudioTrackInfo
                        {
                            AudioOrderIndex = _project.Source.AudioTracks.Count,
                            VideoTrack = videoTrack,
                            Title = string.IsNullOrWhiteSpace(srcTr.Title) ? "Audio " + (ti + 1) : srcTr.Title,
                            Included = true,
                            Volume = 1.0
                        };
                        _project.Source.AudioTracks.Add(destTr);
                        var aclip = new AudioClipItem
                        {
                            AudioOrderIndex = destTr.AudioOrderIndex,
                            SourceFilePath = newVideoPath,
                            SourceAudioIndex = ti,
                            MediaDuration = info.DurationSec,
                            SourceStart = 0.0,
                            SourceEnd = info.DurationSec,
                            TimelineStart = insertStart,
                            Speed = 1.0
                        };
                        destTr.ImportedOriginal = new AudioClipItem
                            {
                                AudioOrderIndex = aclip.AudioOrderIndex,
                                SourceAudioIndex = ti,
                                SourceFilePath = newVideoPath,
                                MediaDuration = info.DurationSec,
                                SourceEnd = info.DurationSec,
                                TimelineStart = insertStart
                        };
                        destTr.Clips.Add(aclip);
                        importedAudio.Add(aclip);
                    }
                }

                _project.RecalculateClipLayout();
                _timeline.SetSelectedLayer(hasVideo ? newClip.Id : importedAudio.Select(c => c.Id).FirstOrDefault());
                RefreshAllLists();
                RefreshProjectBin();
                PopulateAudioTracksUi();

                ExtractImportedWaveformsAsync(project, newVideoPath, importedAudio);
                if (overlayStart.HasValue) SeekTimelineTo(insertStart);
                _lblCutStatus.Text = string.Format("Added '{0}' to Timeline ({1} clips total)!", fn, _project.Clips.Count);
                _lblCutStatus.Foreground = DarkTheme.Success;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to add video file:\n" + ex.Message, "Add Video Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _mediaImports.Release(); }
        }

        private async void ExtractImportedWaveformsAsync(EditorProject project, string file, List<AudioClipItem> clips)
        {
            foreach (var clip in clips)
            {
                var peaks = await WaveformService.ExtractTrackPeaksAsync(file, clip.SourceAudioIndex, 4000);
                if (_project != project) return;
                foreach (var part in project.Source.AudioTracks.SelectMany(t => t.Clips))
                    if (part.SourceFilePath == file && part.SourceAudioIndex == clip.SourceAudioIndex)
                        part.WaveformPeaks = peaks;
                _timeline.Redraw();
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
                    ApplyPreviewAudio();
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

            if (e.Key == Key.Escape)
            {
                ClearTimelineSelection();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.A)
            {
                _timeline.SelectAllLayers();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.Z)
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
                SplitAtPlayhead(shift);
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
                _tabs.SelectedIndex = TextTab;
                AddNewTextOverlay();
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.I)
            {
                _tabs.SelectedIndex = ImagesTab;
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
