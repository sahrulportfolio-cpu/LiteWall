using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using Microsoft.Win32;

namespace LiteWall
{
    public class ControlPanelWindow : Window
    {
        private static readonly string[] SupportedExts = { ".mp4", ".wmv", ".mov", ".avi", ".mkv", ".m4v" };

        private enum NavPage
        {
            Library,
            Favorites,
            Discover,
            Monitors,
            Performance,
            Settings
        }

        private readonly AppConfig _config;
        private readonly List<LibraryItem> _library;
        private readonly List<WallpaperSiteItem> _customSites;
        private readonly Action<string> _onVideoSelected;
        private readonly Action _onSettingsChanged;
        private readonly Action _onToggleManualPause;
        private readonly Action<string> _onOptimizeRequested;
        private readonly Action _onUninstallRequested;
        private readonly Action _onExitRequested;
        private readonly Func<WallpaperWindow> _getWallpaperHost;

        private readonly Dictionary<string, BitmapSource> _thumbCache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int[]> _videoResCache =
            new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);

        private NavPage _currentPage = NavPage.Library;
        private LibraryItem _selectedItem;
        private string _searchQuery = "";
        private readonly bool _isCompactScreen;
        private bool _isUpdatingUi = false;
        private bool _isOptimizeBusy = false;
        private bool _optionsExpanded = false;

        // Status & sidebar controls
        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusText;
        private readonly Ellipse _sideStatusDot;
        private readonly TextBlock _sideStatusText;
        private readonly Button _navLibraryBtn;
        private readonly Button _navFavoritesBtn;
        private readonly Button _navDiscoverBtn;
        private readonly Button _navMonitorsBtn;
        private readonly Button _navPerformanceBtn;
        private readonly Button _navSettingsBtn;
        private readonly TextBlock _libCountBadgeText;
        private readonly Button _sidePauseBtn;

        // Center pages
        private readonly Grid _galleryPage;
        private readonly Grid _discoverPage;
        private readonly ScrollViewer _monitorsPage;
        private readonly ScrollViewer _performancePage;
        private readonly ScrollViewer _settingsPage;

        // Performance Monitor (Mini Task Manager for LiteWall)
        private LiteWallPerformanceSampler _perfSampler;
        private System.Windows.Threading.DispatcherTimer _perfTimer;
        private bool _perfSamplingBusy = false;
        private readonly Queue<double> _cpuHistory = new Queue<double>();
        private readonly Queue<double> _ramHistory = new Queue<double>();
        private readonly Queue<double> _gpuHistory = new Queue<double>();
        private readonly TextBlock _perfCpuValue;
        private readonly TextBlock _perfCpuSub;
        private readonly Polyline _perfCpuLine;
        private readonly TextBlock _perfRamValue;
        private readonly TextBlock _perfRamSub;
        private readonly Polyline _perfRamLine;
        private readonly TextBlock _perfGpuValue;
        private readonly TextBlock _perfGpuSub;
        private readonly Polyline _perfGpuLine;
        private readonly TextBlock _perfPidValue;
        private readonly TextBlock _perfThreadsValue;
        private readonly TextBlock _perfUptimeValue;
        private readonly TextBlock _perfVramValue;
        private readonly TextBlock _perfEngineValue;
        private readonly TextBlock _perfStatusValue;

        // Gallery elements
        private readonly TextBlock _galleryTitleText;
        private readonly TextBlock _galleryCountText;
        private readonly TextBox _searchBox;
        private readonly TextBlock _searchPlaceholder;
        private readonly WrapPanel _cardGrid;
        private readonly Border _emptyStateCard;

        // Discover page elements
        private readonly WrapPanel _sitesGrid;
        private readonly TextBlock _sitesCountText;

        // Right Inspector elements
        private readonly Border _inspectorPanel;
        private readonly Border _inspectorImageSurface;
        private readonly UIElement _inspectorPlaceholderIcon;
        private readonly TextBlock _inspectorTitle;
        private readonly TextBlock _inspectorSubtitle;
        private readonly Button _setWallpaperBtn;
        private readonly Button _deleteBtn;
        private readonly Button _favBtn;
        private readonly Button _optimizeCircleBtn;
        private readonly TextBlock _optimizeHintText;
        private readonly TextBlock _inspectorDesc;
        private readonly StackPanel _inspectorTagsPanel;
        private readonly TextBlock _metaStatusText;
        private readonly TextBlock _metaSizeText;
        private readonly TextBlock _metaFormatText;
        private readonly TextBlock _metaDateText;
        private readonly StackPanel _quickOptionsBody;
        private readonly ContentControl _quickOptionsIconHost;
        private readonly CheckBox _quickMuteSwitch;
        private readonly Slider _quickVolumeSlider;
        private readonly TextBlock _quickVolumeLabel;

        // Monitors page elements
        private readonly Canvas _monitorTopologyCanvas;
        private readonly TextBlock _topologyDragHint;
        private readonly Button _resetMonitorOrderBtn;
        private readonly Border[] _modeOptionCards = new Border[3];
        private readonly Ellipse[] _modeOptionDots = new Ellipse[3];
        private readonly TextBlock _monitorHintText;
        private readonly TextBlock[] _monitorLabels = new TextBlock[AppConfig.MaxMonitors];
        private readonly ComboBox[] _monitorOrientCombos = new ComboBox[AppConfig.MaxMonitors];
        private readonly List<Window> _identifyOverlays = new List<Window>();
        private System.Windows.Threading.DispatcherTimer _identifyTimer;
        private MonitorSlotInfo[] _lastRenderedMonitors = new MonitorSlotInfo[0];
        private readonly List<Border> _monitorTiles = new List<Border>();
        private readonly List<Rect> _monitorTileRestRects = new List<Rect>();
        private int _draggingMonitorIdx = -1;
        private int _hoverSwapMonitorIdx = -1;
        private bool _hasMovedDuringDrag = false;
        private Point _dragStartMouse;
        private Point _dragStartTilePos;

        // Settings page elements
        private readonly ComboBox _autoPauseCombo;
        private readonly ComboBox _stretchCombo;
        private readonly ComboBox _engineCombo;
        private Border _engineStatusRow;
        private TextBlock _engineStatusText;
        private Button _engineActionBtn;
        private readonly CheckBox _muteSwitch;
        private readonly Slider _volumeSlider;
        private readonly TextBlock _volumeLabel;
        private readonly CheckBox _freeVramSwitch;
        private readonly CheckBox _batterySwitch;
        private readonly CheckBox _startupSwitch;
        private readonly CheckBox _glassSwitch;
        private readonly Button _settingsOptimizeBtn;

        // Glassmorphism chrome & surface references
        private readonly WindowChrome _windowChrome;
        private readonly Border _outerBorder;
        private readonly Border _liveBackdropLayer;
        private readonly System.Windows.Shapes.Rectangle _liveBackdropRect;
        private readonly Border _glassTintLayer;
        private readonly Border _glassNoiseLayer;
        private readonly Border _glassSheenLayer;
        private readonly Border _titleBar;
        private readonly Border _sidebarBorder;
        private readonly Grid _centerHost;
        private readonly Button _glassToggleBtn;
        private BitmapImage _staticWallCache;
        private string _staticWallCachePath;

        public ControlPanelWindow(
            AppConfig config,
            List<LibraryItem> library,
            Action<string> onVideoSelected,
            Action onSettingsChanged,
            Action onToggleManualPause,
            Action<string> onOptimizeRequested,
            Action onUninstallRequested,
            Action onExitRequested,
            Func<WallpaperWindow> getWallpaperHost = null)
        {
            _config = config;
            _library = library ?? new List<LibraryItem>();
            _customSites = SiteManager.LoadCustomSites();
            _onVideoSelected = onVideoSelected;
            _onSettingsChanged = onSettingsChanged;
            _onToggleManualPause = onToggleManualPause;
            _onOptimizeRequested = onOptimizeRequested;
            _onUninstallRequested = onUninstallRequested;
            _onExitRequested = onExitRequested;
            _getWallpaperHost = getWallpaperHost;

            ShadcnUi.ApplyThemeResources(_config.EnableGlassmorphism);

            double workW = SystemParameters.WorkArea.Width;
            double workH = SystemParameters.WorkArea.Height;
            _isCompactScreen = workW < 1060 || workH < 640;

            Title = "LiteWall";
            MinWidth = Math.Min(760, Math.Max(640, workW - 24));
            MinHeight = Math.Min(470, Math.Max(400, workH - 24));
            Width = Math.Min(1180, Math.Max(MinWidth, workW - (_isCompactScreen ? 24 : 60)));
            Height = Math.Min(720, Math.Max(MinHeight, workH - (_isCompactScreen ? 24 : 60)));
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.Transparent;
            Foreground = ShadcnUi.TextPrimary;
            FontFamily = ShadcnUi.GetAppFontFamily();
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            AllowDrop = true;

            var appIconSource = TryLoadPurpleAppIcon();
            if (appIconSource != null) Icon = appIconSource;

            _windowChrome = new WindowChrome
            {
                CaptionHeight = 42,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(12)
            };
            WindowChrome.SetWindowChrome(this, _windowChrome);
            SourceInitialized += (s, e) => ApplyGlassmorphismVisuals(_config.EnableGlassmorphism);

            DragOver += OnDragOver;
            Drop += OnDrop;

            var outerBorder = new Border
            {
                Background = ShadcnUi.Bg,
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true
            };
            _outerBorder = outerBorder;
            StateChanged += (s, e) =>
            {
                bool isMax = WindowState == WindowState.Maximized;
                _outerBorder.CornerRadius = isMax ? new CornerRadius(0) : new CornerRadius(12);
                _outerBorder.BorderThickness = isMax ? new Thickness(0) : new Thickness(1);
                if (_liveBackdropLayer != null)
                    _liveBackdropLayer.CornerRadius = isMax ? new CornerRadius(0) : new CornerRadius(11);
                if (_glassTintLayer != null)
                    _glassTintLayer.CornerRadius = isMax ? new CornerRadius(0) : new CornerRadius(11);
                if (_glassNoiseLayer != null)
                    _glassNoiseLayer.CornerRadius = isMax ? new CornerRadius(0) : new CornerRadius(11);
                if (_glassSheenLayer != null)
                    _glassSheenLayer.CornerRadius = isMax ? new CornerRadius(0) : new CornerRadius(11);
                RefreshDwmGlassRegion();
                RefreshGlassBackdrop();
            };
            SizeChanged += (s, e) =>
            {
                RefreshDwmGlassRegion();
                RefreshGlassBackdrop();
            };
            LocationChanged += (s, e) => RefreshGlassBackdrop();
            Loaded += (s, e) => RefreshGlassBackdrop();
            Activated += (s, e) => RefreshGlassBackdrop();
            Deactivated += (s, e) => RefreshGlassBackdrop();

            var shellGrid = new Grid();
            shellGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
            shellGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ==================== TITLEBAR ====================
            var titleBar = new Border
            {
                Background = ShadcnUi.Sidebar,
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 0, 10, 0)
            };
            _titleBar = titleBar;
            var titleGrid = new Grid();
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Left: Authentic Purple LiteWall Icon + Brand
            var brandStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (appIconSource != null)
            {
                var logoImg = new System.Windows.Controls.Image
                {
                    Source = appIconSource,
                    Width = 20,
                    Height = 20,
                    Margin = new Thickness(0, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(logoImg, BitmapScalingMode.HighQuality);
                brandStack.Children.Add(logoImg);
            }
            brandStack.Children.Add(new TextBlock
            {
                Text = "LiteWall",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            var verBadge = ShadcnUi.CreateBadge("v2.5.9", ShadcnUi.AccentSoft, ShadcnUi.Accent, ShadcnUi.AccentBorder);
            verBadge.Margin = new Thickness(8, 0, 0, 0);
            verBadge.VerticalAlignment = VerticalAlignment.Center;
            brandStack.Children.Add(verBadge);
            Grid.SetColumn(brandStack, 0);
            titleGrid.Children.Add(brandStack);

            // Center-right: Glass quick toggle + Status pill
            var titleRightGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 12, 0)
            };

            _glassToggleBtn = ShadcnUi.CreateButton(
                "Glass", "sparkles", ShadcnUi.AccentSoft, ShadcnUi.Accent, ShadcnUi.MutedBg, ShadcnUi.AccentBorder, 26, 13, 12);
            _glassToggleBtn.Padding = new Thickness(10, 0, 10, 0);
            _glassToggleBtn.Margin = new Thickness(0, 0, 8, 0);
            _glassToggleBtn.ToolTip = "Toggle Glassmorphism UI (Frosted Acrylic / Solid Dark)";
            WindowChrome.SetIsHitTestVisibleInChrome(_glassToggleBtn, true);
            _glassToggleBtn.Click += (s, e) => ToggleGlassmorphismFromTitleBar();
            titleRightGroup.Children.Add(_glassToggleBtn);

            var statusPill = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            ShadcnUi.BindBrush(statusPill, Border.BackgroundProperty, ShadcnUi.Elevated);
            ShadcnUi.BindBrush(statusPill, Border.BorderBrushProperty, ShadcnUi.Border);
            var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
            _statusDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = ShadcnUi.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            _statusText = new TextBlock
            {
                Text = "Ready",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(_statusDot);
            statusRow.Children.Add(_statusText);
            statusPill.Child = statusRow;
            titleRightGroup.Children.Add(statusPill);
            Grid.SetColumn(titleRightGroup, 1);
            titleGrid.Children.Add(titleRightGroup);

            // Right: Crisp Lucide window buttons
            var winCtrl = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var minBtn = CreateTitleBarIconBtn("minus", ShadcnUi.Elevated, "Minimize");
            minBtn.Click += (s, e) => WindowState = WindowState.Minimized;
            var maxBtn = CreateTitleBarIconBtn("square", ShadcnUi.Elevated, "Maximize / Restore");
            maxBtn.Click += (s, e) =>
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            var closeBtn = CreateTitleBarIconBtn("x", ShadcnUi.Destructive, "Hide to System Tray");
            closeBtn.Click += (s, e) => Close();
            winCtrl.Children.Add(minBtn);
            winCtrl.Children.Add(maxBtn);
            winCtrl.Children.Add(closeBtn);
            Grid.SetColumn(winCtrl, 2);
            titleGrid.Children.Add(winCtrl);

            titleBar.Child = titleGrid;
            Grid.SetRow(titleBar, 0);
            shellGrid.Children.Add(titleBar);

            // ==================== MAIN BODY ====================
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_isCompactScreen ? 188 : 216) }); // Adaptive shadcn Sidebar
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Center Content
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Right Inspector (Gallery only)

            // -------------------- SIDEBAR --------------------
            var sidebarBorder = new Border
            {
                Background = ShadcnUi.Sidebar,
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(10, 12, 10, 10)
            };
            _sidebarBorder = sidebarBorder;
            var sideGrid = new Grid();
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var topSide = new StackPanel();
            var addVideoSideBtn = ShadcnUi.CreateButton(
                "Add Video", "plus", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.AccentHover, ShadcnUi.AccentBorder, 36, 8, 15);
            addVideoSideBtn.Margin = new Thickness(0, 0, 0, 12);
            addVideoSideBtn.Click += (s, e) => BrowseAndAddVideos();
            topSide.Children.Add(addVideoSideBtn);

            topSide.Children.Add(CreateMenuDivider(0, 10));
            topSide.Children.Add(CreateSidebarSectionLabel("WORKSPACE"));
            _navLibraryBtn = CreateSidebarNavButton("layout-grid", "Library", out _libCountBadgeText);
            _navLibraryBtn.Click += (s, e) => SwitchPage(NavPage.Library);

            TextBlock dummyB1, dummyB2, dummyB3, dummyB4;
            _navFavoritesBtn = CreateSidebarNavButton("star", "Favorites", out dummyB1);
            _navFavoritesBtn.Click += (s, e) => SwitchPage(NavPage.Favorites);

            _navDiscoverBtn = CreateSidebarNavButton("compass", "Discover 4K", out dummyB2);
            _navDiscoverBtn.Click += (s, e) => SwitchPage(NavPage.Discover);

            topSide.Children.Add(_navLibraryBtn);
            topSide.Children.Add(_navFavoritesBtn);
            topSide.Children.Add(_navDiscoverBtn);

            topSide.Children.Add(CreateMenuDivider(10, 10));
            var sysLabel = CreateSidebarSectionLabel("SYSTEM");
            sysLabel.Margin = new Thickness(8, 0, 0, 6);
            topSide.Children.Add(sysLabel);

            _navMonitorsBtn = CreateSidebarNavButton("monitor", "Monitors", out dummyB3);
            _navMonitorsBtn.Click += (s, e) => SwitchPage(NavPage.Monitors);

            TextBlock dummyB5;
            _navPerformanceBtn = CreateSidebarNavButton("activity", "Performance", out dummyB5);
            _navPerformanceBtn.Click += (s, e) => SwitchPage(NavPage.Performance);

            _navSettingsBtn = CreateSidebarNavButton("settings", "Settings", out dummyB4);
            _navSettingsBtn.Click += (s, e) => SwitchPage(NavPage.Settings);

            topSide.Children.Add(_navMonitorsBtn);
            topSide.Children.Add(_navPerformanceBtn);
            topSide.Children.Add(_navSettingsBtn);

            var topSideScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = topSide,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(topSideScroll, 0);
            sideGrid.Children.Add(topSideScroll);

            // Bottom clear Playback & Power Card (replaces unclear mini pill)
            var bottomCard = ShadcnUi.CreateCard(10, 10);
            var bottomStack = new StackPanel();

            var sideStatRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(2, 0, 0, 9)
            };
            _sideStatusDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = ShadcnUi.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            _sideStatusText = new TextBlock
            {
                Text = "Ready",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            sideStatRow.Children.Add(_sideStatusDot);
            sideStatRow.Children.Add(_sideStatusText);
            bottomStack.Children.Add(sideStatRow);

            _sidePauseBtn = ShadcnUi.CreateButton(
                "Pause Wallpaper", "pause", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 32, 7, 14);
            _sidePauseBtn.Margin = new Thickness(0, 0, 0, 7);
            _sidePauseBtn.Click += (s, e) => { if (_onToggleManualPause != null) _onToggleManualPause(); };
            bottomStack.Children.Add(_sidePauseBtn);

            var quickRow = new Grid();
            quickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            quickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            quickRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var traySideBtn = ShadcnUi.CreateButton(
                "Tray", "minimize-2", ShadcnUi.Elevated, ShadcnUi.TextSecondary, ShadcnUi.MutedBg, ShadcnUi.Border, 30, 7, 13);
            traySideBtn.Padding = new Thickness(6, 0, 6, 0);
            traySideBtn.ToolTip = "Hide to System Tray (Low RAM)";
            traySideBtn.Click += (s, e) => Close();
            Grid.SetColumn(traySideBtn, 0);
            quickRow.Children.Add(traySideBtn);

            var quitSideBtn = ShadcnUi.CreateButton(
                "Quit", "power", ShadcnUi.DestructiveSoft, ShadcnUi.DestructiveText, ShadcnUi.Hex("#55EF4444"), ShadcnUi.Hex("#70F87171"), 30, 7, 13);
            quitSideBtn.Padding = new Thickness(6, 0, 6, 0);
            quitSideBtn.ToolTip = "Exit LiteWall and restore static wallpaper";
            quitSideBtn.Click += (s, e) => { if (_onExitRequested != null) _onExitRequested(); };
            Grid.SetColumn(quitSideBtn, 2);
            quickRow.Children.Add(quitSideBtn);

            bottomStack.Children.Add(quickRow);
            bottomCard.Child = bottomStack;
            Grid.SetRow(bottomCard, 1);
            sideGrid.Children.Add(bottomCard);

            sidebarBorder.Child = sideGrid;
            Grid.SetColumn(sidebarBorder, 0);
            bodyGrid.Children.Add(sidebarBorder);

            // -------------------- CENTER CONTENT HOST --------------------
            var centerHost = new Grid();
            centerHost.SetResourceReference(Grid.BackgroundProperty, "SurfaceCenterBg");
            _centerHost = centerHost;

            // PAGE 1: GALLERY (Library & Favorites)
            _galleryPage = BuildGalleryPage(
                out _galleryTitleText,
                out _galleryCountText,
                out _searchBox,
                out _searchPlaceholder,
                out _cardGrid,
                out _emptyStateCard);
            centerHost.Children.Add(_galleryPage);

            // PAGE 2: DISCOVER (4K Wallpaper Websites + Add Custom URL)
            _discoverPage = BuildDiscoverPage(out _sitesGrid, out _sitesCountText);
            _discoverPage.Visibility = Visibility.Collapsed;
            centerHost.Children.Add(_discoverPage);

            // PAGE 3: MONITORS (Full-width 2-column balanced layout)
            _monitorsPage = BuildMonitorsPage(out _monitorTopologyCanvas, out _topologyDragHint, out _resetMonitorOrderBtn, out _monitorHintText);
            _monitorsPage.Visibility = Visibility.Collapsed;
            centerHost.Children.Add(_monitorsPage);

            // PAGE 4: PERFORMANCE MONITOR (Mini Task Manager for LiteWall only)
            _performancePage = BuildPerformancePage(
                out _perfCpuValue, out _perfCpuSub, out _perfCpuLine,
                out _perfRamValue, out _perfRamSub, out _perfRamLine,
                out _perfGpuValue, out _perfGpuSub, out _perfGpuLine,
                out _perfPidValue, out _perfThreadsValue, out _perfUptimeValue,
                out _perfVramValue, out _perfEngineValue, out _perfStatusValue);
            _performancePage.Visibility = Visibility.Collapsed;
            centerHost.Children.Add(_performancePage);

            // PAGE 5: SETTINGS (Full-width 2-column shadcn bento grid)
            _settingsPage = BuildSettingsPage(
                out _autoPauseCombo,
                out _stretchCombo,
                out _engineCombo,
                out _muteSwitch,
                out _volumeSlider,
                out _volumeLabel,
                out _freeVramSwitch,
                out _batterySwitch,
                out _startupSwitch,
                out _glassSwitch,
                out _settingsOptimizeBtn);
            _settingsPage.Visibility = Visibility.Collapsed;
            centerHost.Children.Add(_settingsPage);

            Grid.SetColumn(centerHost, 1);
            bodyGrid.Children.Add(centerHost);

            // -------------------- RIGHT INSPECTOR (Gallery only) --------------------
            _inspectorPanel = BuildInspectorPanel(
                out _inspectorImageSurface,
                out _inspectorPlaceholderIcon,
                out _inspectorTitle,
                out _inspectorSubtitle,
                out _setWallpaperBtn,
                out _deleteBtn,
                out _favBtn,
                out _optimizeCircleBtn,
                out _optimizeHintText,
                out _inspectorDesc,
                out _inspectorTagsPanel,
                out _metaStatusText,
                out _metaSizeText,
                out _metaFormatText,
                out _metaDateText,
                out _quickOptionsBody,
                out _quickOptionsIconHost,
                out _quickMuteSwitch,
                out _quickVolumeSlider,
                out _quickVolumeLabel);
            Grid.SetColumn(_inspectorPanel, 2);
            bodyGrid.Children.Add(_inspectorPanel);

            Grid.SetRow(bodyGrid, 1);
            shellGrid.Children.Add(bodyGrid);

            var outerLayerGrid = new Grid();

            // Layer 0: High-blur GPU Gaussian live wallpaper backdrop (when over desktop & Windows Transparency is OFF)
            _liveBackdropRect = new System.Windows.Shapes.Rectangle
            {
                Margin = new Thickness(-64),
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.BlurEffect
                {
                    Radius = 64,
                    KernelType = System.Windows.Media.Effects.KernelType.Gaussian,
                    RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                }
            };
            _liveBackdropLayer = new Border
            {
                CornerRadius = new CornerRadius(11),
                ClipToBounds = true,
                IsHitTestVisible = false,
                Opacity = 1.0,
                Visibility = Visibility.Collapsed,
                Child = _liveBackdropRect
            };

            // Layer 1: Subtle Figma-style frosted glass specular highlight sheen (~10% white reflection)
            var sheenGrad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0.85, 0.95)
            };
            sheenGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#1EFFFFFF"), 0.0));
            sheenGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#08FFFFFF"), 0.35));
            sheenGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#00FFFFFF"), 0.72));
            sheenGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#10FFFFFF"), 1.0));
            sheenGrad.Freeze();

            _glassTintLayer = new Border
            {
                CornerRadius = new CornerRadius(11),
                IsHitTestVisible = false
            };
            _glassTintLayer.SetResourceReference(Border.BackgroundProperty, "SurfaceOuterBg");

            _glassNoiseLayer = new Border
            {
                Background = ShadcnUi.GetGlassNoiseBrush(),
                CornerRadius = new CornerRadius(11),
                IsHitTestVisible = false,
                Visibility = _config.EnableGlassmorphism ? Visibility.Visible : Visibility.Collapsed
            };

            _glassSheenLayer = new Border
            {
                Background = sheenGrad,
                IsHitTestVisible = false,
                CornerRadius = new CornerRadius(11),
                Visibility = _config.EnableGlassmorphism ? Visibility.Visible : Visibility.Collapsed
            };
            outerLayerGrid.Children.Add(_liveBackdropLayer);
            outerLayerGrid.Children.Add(_glassTintLayer);
            outerLayerGrid.Children.Add(_glassNoiseLayer);
            outerLayerGrid.Children.Add(_glassSheenLayer);
            outerLayerGrid.Children.Add(shellGrid);
            outerBorder.Child = outerLayerGrid;
            Content = outerBorder;

            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

            _selectedItem = _library.FirstOrDefault(i => IsCurrentlyActive(i.FilePath)) ?? _library.FirstOrDefault();

            SyncFromConfig();
            SwitchPage(NavPage.Library);
            Closed += (s, e) => StopPerformanceMonitor();
        }

        // ==================== PAGE BUILDERS ====================

        private Grid BuildGalleryPage(
            out TextBlock titleText,
            out TextBlock countText,
            out TextBox searchBox,
            out TextBlock searchPlaceholder,
            out WrapPanel cardGrid,
            out Border emptyCard)
        {
            var page = new Grid { Margin = new Thickness(22, 18, 16, 12) };
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new Grid { Margin = new Thickness(0, 0, 6, 16) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleText = new TextBlock
            {
                Text = "Library",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            };
            countText = new TextBlock
            {
                Text = "0 videos",
                FontSize = 12,
                Foreground = ShadcnUi.TextMuted,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(10, 0, 0, 3)
            };
            titleStack.Children.Add(titleText);
            titleStack.Children.Add(countText);
            Grid.SetColumn(titleStack, 0);
            header.Children.Add(titleStack);

            // Glass Search Input (no black container fill)
            var searchBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Width = _isCompactScreen ? 168 : 220,
                Height = 34,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 0, 0, 0),
                Padding = new Thickness(10, 0, 10, 0)
            };
            ShadcnUi.BindBrush(searchBorder, Border.BackgroundProperty, ShadcnUi.Elevated);
            ShadcnUi.BindBrush(searchBorder, Border.BorderBrushProperty, ShadcnUi.Border);
            var sGrid = new Grid();
            sGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var sIcon = (FrameworkElement)LucideIcons.Create("search", 14, ShadcnUi.TextMuted);
            sIcon.Margin = new Thickness(0, 0, 8, 0);
            sGrid.Children.Add(sIcon);

            var tbHost = new Grid();
            var ph = new TextBlock
            {
                Text = "Search wallpapers...",
                FontSize = 12,
                Foreground = ShadcnUi.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            var sb = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = ShadcnUi.TextPrimary,
                CaretBrush = ShadcnUi.Accent,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            sb.TextChanged += (s, e) =>
            {
                _searchQuery = (sb.Text ?? "").Trim();
                ph.Visibility = string.IsNullOrEmpty(sb.Text) ? Visibility.Visible : Visibility.Collapsed;
                RebuildGalleryCards();
            };
            tbHost.Children.Add(ph);
            tbHost.Children.Add(sb);
            Grid.SetColumn(tbHost, 1);
            sGrid.Children.Add(tbHost);
            searchBorder.Child = sGrid;
            Grid.SetColumn(searchBorder, 2);
            header.Children.Add(searchBorder);

            searchBox = sb;
            searchPlaceholder = ph;

            Grid.SetRow(header, 0);
            page.Children.Add(header);

            var body = new Grid();
            cardGrid = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 4, 16) };
            body.Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = cardGrid
            });

            emptyCard = ShadcnUi.CreateCard(28, 14);
            emptyCard.HorizontalAlignment = HorizontalAlignment.Center;
            emptyCard.VerticalAlignment = VerticalAlignment.Center;
            emptyCard.Visibility = Visibility.Collapsed;
            var es = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var eIconWrap = new Border
            {
                Width = 48,
                Height = 48,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 12),
                Child = LucideIcons.Create("film", 22, ShadcnUi.ResolveBrush(ShadcnUi.Accent))
            };
            ShadcnUi.BindBrush(eIconWrap, Border.BackgroundProperty, ShadcnUi.AccentSoft);
            ShadcnUi.BindBrush(eIconWrap, Border.BorderBrushProperty, ShadcnUi.AccentBorder);
            es.Children.Add(eIconWrap);
            es.Children.Add(new TextBlock
            {
                Text = "No video wallpapers yet",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            es.Children.Add(new TextBlock
            {
                Text = "Drag & drop .mp4 / .wmv / .mov files here, or browse from Discover 4K.",
                FontSize = 12,
                Foreground = ShadcnUi.TextSecondary,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 6, 0, 16)
            });
            var eRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var eAdd = ShadcnUi.CreateButton("Add Video", "plus", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.AccentHover, ShadcnUi.AccentBorder, 34, 8, 14);
            eAdd.Margin = new Thickness(0, 0, 8, 0);
            eAdd.Click += (s, e) => BrowseAndAddVideos();
            var eDisc = ShadcnUi.CreateButton("Discover 4K Sites", "compass", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 14);
            eDisc.Click += (s, e) => SwitchPage(NavPage.Discover);
            eRow.Children.Add(eAdd);
            eRow.Children.Add(eDisc);
            es.Children.Add(eRow);
            emptyCard.Child = es;
            body.Children.Add(emptyCard);

            Grid.SetRow(body, 1);
            page.Children.Add(body);
            return page;
        }

        private Grid BuildDiscoverPage(out WrapPanel sitesGrid, out TextBlock sitesCountText)
        {
            var page = new Grid { Margin = new Thickness(24, 20, 24, 16) };
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tStack = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock
            {
                Text = "Discover 4K Wallpapers",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            });
            sitesCountText = new TextBlock
            {
                Text = "4 sites",
                FontSize = 12,
                Foreground = ShadcnUi.TextMuted,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(10, 0, 0, 3)
            };
            titleRow.Children.Add(sitesCountText);
            tStack.Children.Add(titleRow);
            tStack.Children.Add(new TextBlock
            {
                Text = "Curated websites to download high-quality 4K live wallpapers. Click any card to open in your browser.",
                FontSize = 12.5,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(tStack, 0);
            header.Children.Add(tStack);

            var addUrlBtn = ShadcnUi.CreateButton("Add Custom URL", "plus", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.Accent, null, 36, 8, 15);
            addUrlBtn.VerticalAlignment = VerticalAlignment.Center;
            addUrlBtn.Click += (s, e) => PromptAddCustomSite();
            Grid.SetColumn(addUrlBtn, 1);
            header.Children.Add(addUrlBtn);

            Grid.SetRow(header, 0);
            page.Children.Add(header);

            sitesGrid = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 20) };
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = sitesGrid
            };
            Grid.SetRow(scroll, 1);
            page.Children.Add(scroll);
            return page;
        }

        private ScrollViewer BuildMonitorsPage(out Canvas topologyCanvas, out TextBlock dragHintText, out Button resetOrderBtn, out TextBlock hintText)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };

            root.Children.Add(new TextBlock
            {
                Text = "Monitors & Orientation",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            });
            root.Children.Add(new TextBlock
            {
                Text = "Configure up to 4 displays — identify screens, drag to reorder displays, and set Portrait & Landscape orientation.",
                FontSize = 12.5,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, 4, 0, 18)
            });

            // Full-width balanced 2-column grid (zero wasted space)
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            // LEFT COLUMN: Visual Topology + Mode Selector Cards
            var leftCol = new StackPanel();

            var visCard = ShadcnUi.CreateCard(18, 12);
            visCard.Margin = new Thickness(0, 0, 0, 16);
            var visStack = new StackPanel();

            var visHeader = new Grid();
            visHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            visHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            visHeader.Children.Add(CreateCardHeading("Display Topology", "Detected active screens (max 4) — drag tiles to reorder"));

            var visActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var identifyBtn = ShadcnUi.CreateButton("Identify", "monitor", ShadcnUi.AccentSoft, ShadcnUi.Accent, ShadcnUi.MutedBg, ShadcnUi.AccentBorder, 30, 7, 13);
            identifyBtn.Padding = new Thickness(10, 0, 10, 0);
            identifyBtn.ToolTip = "Flash display numbers (1–4) on each connected screen";
            identifyBtn.Click += (s, e) => IdentifyMonitors();
            visActions.Children.Add(identifyBtn);

            resetOrderBtn = ShadcnUi.CreateButton("Reset", null, ShadcnUi.Elevated, ShadcnUi.TextSecondary, ShadcnUi.MutedBg, ShadcnUi.Border, 30, 7, 13);
            resetOrderBtn.Padding = new Thickness(10, 0, 10, 0);
            resetOrderBtn.Margin = new Thickness(6, 0, 0, 0);
            resetOrderBtn.ToolTip = "Reset display order back to default left-to-right layout";
            resetOrderBtn.Click += (s, e) =>
            {
                if (_config.MonitorOrder != null) _config.MonitorOrder.Clear();
                UpdateMonitorControlsState();
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            visActions.Children.Add(resetOrderBtn);

            Grid.SetColumn(visActions, 1);
            visHeader.Children.Add(visActions);
            visStack.Children.Add(visHeader);

            var visCanvasWrap = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 12, 10, 10),
                Margin = new Thickness(0, 12, 0, 0)
            };
            visCanvasWrap.SetResourceReference(Border.BackgroundProperty, "SurfaceWell");
            ShadcnUi.BindBrush(visCanvasWrap, Border.BorderBrushProperty, ShadcnUi.Border);
            var visInner = new StackPanel();
            topologyCanvas = new Canvas
            {
                Height = 148,
                Background = Brushes.Transparent,
                ClipToBounds = true
            };
            topologyCanvas.SizeChanged += (s, e) =>
            {
                if (_draggingMonitorIdx < 0)
                    LayoutMonitorTopologyTiles();
            };
            visInner.Children.Add(topologyCanvas);

            dragHintText = new TextBlock
            {
                Text = "Drag any display tile onto another to swap positions (e.g. 1 ↔ 3 or 4 ↔ 1).",
                FontSize = 10.5,
                Foreground = ShadcnUi.TextMuted,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 6, 4, 0)
            };
            visInner.Children.Add(dragHintText);

            visCanvasWrap.Child = visInner;
            visStack.Children.Add(visCanvasWrap);
            visCard.Child = visStack;
            leftCol.Children.Add(visCard);

            // Display Mode Radio Cards (cleaner & more intuitive than a dropdown)
            var modeCard = ShadcnUi.CreateCard(18, 12);
            var modeStack = new StackPanel();
            modeStack.Children.Add(CreateCardHeading("Multi-Monitor Mode", "Choose how wallpaper is distributed across displays"));

            string[] modeTitles = { "Primary Display Only", "Duplicate Across Monitors", "Span Continuously (Connected)" };
            string[] modeDescs =
            {
                "Render live wallpaper on your primary monitor only.",
                "Play the same video on up to 4 monitors with independent orientation.",
                "Stretch one seamless video across all active monitors (max 4)."
            };
            var modeContainer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var optCard = new Border
                {
                    Background = ShadcnUi.Elevated,
                    BorderBrush = ShadcnUi.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, i < 2 ? 8 : 0),
                    Cursor = Cursors.Hand
                };
                var optGrid = new Grid();
                optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var radioOuter = new Border
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(8),
                    BorderBrush = ShadcnUi.BorderHover,
                    BorderThickness = new Thickness(1.5),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 11, 0)
                };
                var radioDot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Visibility = Visibility.Collapsed
                };
                ShadcnUi.BindBrush(radioDot, Shape.FillProperty, ShadcnUi.Accent);
                radioOuter.Child = radioDot;
                _modeOptionDots[i] = radioDot;
                Grid.SetColumn(radioOuter, 0);
                optGrid.Children.Add(radioOuter);

                var optText = new StackPanel();
                optText.Children.Add(new TextBlock
                {
                    Text = modeTitles[i],
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ShadcnUi.TextPrimary
                });
                optText.Children.Add(new TextBlock
                {
                    Text = modeDescs[i],
                    FontSize = 11,
                    Foreground = ShadcnUi.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                Grid.SetColumn(optText, 1);
                optGrid.Children.Add(optText);

                optCard.Child = optGrid;
                optCard.MouseLeftButtonUp += (s, e) =>
                {
                    if (_isUpdatingUi) return;
                    _config.MonitorMode = (MultiMonitorMode)idx;
                    UpdateMonitorControlsState();
                    if (_onSettingsChanged != null) _onSettingsChanged();
                };
                _modeOptionCards[i] = optCard;
                modeContainer.Children.Add(optCard);
            }
            modeStack.Children.Add(modeContainer);
            modeCard.Child = modeStack;
            leftCol.Children.Add(modeCard);

            Grid.SetColumn(leftCol, 0);
            cols.Children.Add(leftCol);

            // RIGHT COLUMN: Per-Monitor Orientation (Max 3)
            var rightCard = ShadcnUi.CreateCard(18, 12);
            rightCard.VerticalAlignment = VerticalAlignment.Top;
            var rightStack = new StackPanel();
            rightStack.Children.Add(CreateCardHeading("Per-Monitor Orientation", "Set Landscape or Portrait rotation per display"));

            hintText = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 14)
            };
            ShadcnUi.BindBrush(hintText, TextBlock.ForegroundProperty, ShadcnUi.Accent);
            rightStack.Children.Add(hintText);

            for (int i = 0; i < AppConfig.MaxMonitors; i++)
            {
                int slotIdx = i;
                var slotCard = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 11, 12, 11),
                    Margin = new Thickness(0, 0, 0, i < AppConfig.MaxMonitors - 1 ? 10 : 0)
                };
                slotCard.SetResourceReference(Border.BackgroundProperty, "SurfaceWell");
                ShadcnUi.BindBrush(slotCard, Border.BorderBrushProperty, ShadcnUi.Border);
                var sStack = new StackPanel();
                var lbl = new TextBlock
                {
                    Text = "Monitor " + (i + 1),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ShadcnUi.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                _monitorLabels[i] = lbl;
                sStack.Children.Add(lbl);

                var cb = ShadcnUi.CreateSelect(new[]
                {
                    "Auto (Match Display)",
                    "Landscape (0°)",
                    "Portrait (90° CW)",
                    "Portrait (-90° CCW)"
                }, 34);
                cb.SelectionChanged += (s, e) =>
                {
                    if (_isUpdatingUi) return;
                    _config.SetOrientation(slotIdx, (MonitorOrientation)cb.SelectedIndex);
                    UpdateMonitorControlsState();
                    if (_onSettingsChanged != null) _onSettingsChanged();
                };
                _monitorOrientCombos[i] = cb;
                sStack.Children.Add(cb);

                slotCard.Child = sStack;
                rightStack.Children.Add(slotCard);
            }

            rightCard.Child = rightStack;
            Grid.SetColumn(rightCard, 2);
            cols.Children.Add(rightCard);

            root.Children.Add(cols);
            scroll.Content = root;
            return scroll;
        }

        private ScrollViewer BuildPerformancePage(
            out TextBlock cpuVal, out TextBlock cpuSub, out Polyline cpuLine,
            out TextBlock ramVal, out TextBlock ramSub, out Polyline ramLine,
            out TextBlock gpuVal, out TextBlock gpuSub, out Polyline gpuLine,
            out TextBlock pidVal, out TextBlock threadsVal, out TextBlock uptimeVal,
            out TextBlock vramVal, out TextBlock engineVal, out TextBlock statusVal)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };

            var header = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hStack = new StackPanel();
            hStack.Children.Add(new TextBlock
            {
                Text = "Performance Monitor",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            });
            hStack.Children.Add(new TextBlock
            {
                Text = "Real-time CPU, RAM, and GPU/VRAM usage consumed exclusively by LiteWall.exe.",
                FontSize = 12.5,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetColumn(hStack, 0);
            header.Children.Add(hStack);

            var trimBtn = ShadcnUi.CreateButton("Trim RAM Now", "zap", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 14);
            trimBtn.VerticalAlignment = VerticalAlignment.Center;
            trimBtn.Click += (s, e) =>
            {
                Win32Interop.TrimMemory();
                TriggerPerformanceSample();
            };
            Grid.SetColumn(trimBtn, 1);
            header.Children.Add(trimBtn);
            root.Children.Add(header);

            // Top 3 Metric Cards (CPU, RAM, GPU/VGA)
            var cardsGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var cpuCard = CreateMetricCard("CPU Usage", "cpu", ShadcnUi.Accent, out cpuVal, out cpuSub, out cpuLine);
            Grid.SetColumn(cpuCard, 0);
            cardsGrid.Children.Add(cpuCard);

            var ramCard = CreateMetricCard("RAM Usage", "hard-drive", ShadcnUi.Success, out ramVal, out ramSub, out ramLine);
            Grid.SetColumn(ramCard, 2);
            cardsGrid.Children.Add(ramCard);

            var gpuCard = CreateMetricCard("GPU / VGA Usage", "activity", ShadcnUi.Warning, out gpuVal, out gpuSub, out gpuLine);
            Grid.SetColumn(gpuCard, 4);
            cardsGrid.Children.Add(gpuCard);

            root.Children.Add(cardsGrid);

            // Bottom 2-column detail cards
            var detailCols = new Grid();
            detailCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            detailCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            detailCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var procCard = ShadcnUi.CreateCard(18, 12);
            var pStack = new StackPanel();
            pStack.Children.Add(CreateCardHeading("LiteWall Process Details", "Live telemetry for this instance only"));

            var kvGrid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            kvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kvGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int r = 0; r < 6; r++) kvGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            statusVal = AddKvRow(kvGrid, 0, "Playback State", "Ready");
            vramVal = AddKvRow(kvGrid, 1, "GPU Memory (VRAM)", "Sampling...");
            engineVal = AddKvRow(kvGrid, 2, "Desktop Engine", _config.RenderMode.ToString());
            pidVal = AddKvRow(kvGrid, 3, "Process ID (PID)", "—");
            threadsVal = AddKvRow(kvGrid, 4, "Active Threads", "—");
            uptimeVal = AddKvRow(kvGrid, 5, "Session Uptime", "00:00:00");

            pStack.Children.Add(kvGrid);
            procCard.Child = pStack;
            Grid.SetColumn(procCard, 0);
            detailCols.Children.Add(procCard);

            var tipsCard = ShadcnUi.CreateCard(18, 12);
            var tStack = new StackPanel();
            tStack.Children.Add(CreateCardHeading("How LiteWall Stays Ultra-Light", "Why numbers drop even lower in System Tray"));
            tStack.Children.Add(new TextBlock
            {
                Text = "• While this Control Panel window is open, WPF keeps the gallery UI and thumbnails in RAM.\n\n" +
                       "• Clicking 'Tray' (Hide to System Tray) destroys this entire UI window and trims memory down to ~5 MB RAM.\n\n" +
                       "• When you launch a fullscreen game, Auto-Pause + Free VRAM unloads the video decoder for 0% GPU usage.\n\n" +
                       "• This Performance Monitor only polls while you are viewing this tab — zero background overhead.",
                FontSize = 12,
                Foreground = ShadcnUi.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 12, 0, 14)
            });

            var hideNowBtn = ShadcnUi.CreateButton("Hide to Tray (~5 MB RAM)", "minimize-2", ShadcnUi.AccentSoft, ShadcnUi.Accent, ShadcnUi.MutedBg, ShadcnUi.AccentBorder, 34, 8, 14);
            hideNowBtn.Click += (s, e) => Close();
            tStack.Children.Add(hideNowBtn);

            tipsCard.Child = tStack;
            Grid.SetColumn(tipsCard, 2);
            detailCols.Children.Add(tipsCard);

            root.Children.Add(detailCols);
            scroll.Content = root;
            return scroll;
        }

        private static Border CreateMetricCard(
            string title, string lucideIcon, Brush accent,
            out TextBlock valueText, out TextBlock subText, out Polyline sparkline)
        {
            var card = ShadcnUi.CreateCard(16, 12);
            var st = new StackPanel();

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            });
            var iconWrap = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Child = LucideIcons.Create(lucideIcon, 14, ShadcnUi.ResolveBrush(accent))
            };
            ShadcnUi.BindBrush(iconWrap, Border.BackgroundProperty, ShadcnUi.Elevated);
            ShadcnUi.BindBrush(iconWrap, Border.BorderBrushProperty, ShadcnUi.Border);
            Grid.SetColumn(iconWrap, 1);
            top.Children.Add(iconWrap);
            st.Children.Add(top);

            valueText = new TextBlock
            {
                Text = "0.0%",
                FontSize = 26,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary,
                Margin = new Thickness(0, 10, 0, 2)
            };
            st.Children.Add(valueText);

            subText = new TextBlock
            {
                Text = "Sampling...",
                FontSize = 11,
                Foreground = ShadcnUi.TextMuted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 12)
            };
            st.Children.Add(subText);

            var graphHost = new Border
            {
                Height = 52,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 6, 6, 4),
                ClipToBounds = true
            };
            graphHost.SetResourceReference(Border.BackgroundProperty, "SurfaceWell");
            ShadcnUi.BindBrush(graphHost, Border.BorderBrushProperty, ShadcnUi.Border);
            sparkline = new Polyline
            {
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.None
            };
            ShadcnUi.BindBrush(sparkline, Shape.StrokeProperty, accent);
            var canvas = new Canvas { Height = 40, Width = 220 };
            canvas.Children.Add(sparkline);
            graphHost.Child = new Viewbox { Stretch = Stretch.Fill, Child = canvas };
            st.Children.Add(graphHost);

            card.Child = st;
            return card;
        }

        private static TextBlock AddKvRow(Grid grid, int row, string label, string initialValue)
        {
            var lbl = new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, row == 0 ? 0 : 9, 12, 0)
            };
            Grid.SetRow(lbl, row);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            var val = new TextBlock
            {
                Text = initialValue,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary,
                TextAlignment = TextAlignment.Right,
                Margin = new Thickness(0, row == 0 ? 0 : 9, 0, 0)
            };
            Grid.SetRow(val, row);
            Grid.SetColumn(val, 1);
            grid.Children.Add(val);
            return val;
        }

        private void StartPerformanceMonitor()
        {
            if (_perfSampler == null)
                _perfSampler = new LiteWallPerformanceSampler();

            if (_perfTimer == null)
            {
                _perfTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                _perfTimer.Tick += (s, e) => TriggerPerformanceSample();
            }
            _perfTimer.Start();
            TriggerPerformanceSample();
        }

        private void StopPerformanceMonitor()
        {
            if (_perfTimer != null)
                _perfTimer.Stop();

            if (_perfSampler != null)
            {
                _perfSampler.Dispose();
                _perfSampler = null;
            }
            _perfSamplingBusy = false;
        }

        private void TriggerPerformanceSample()
        {
            if (_perfSamplingBusy || _perfSampler == null) return;
            _perfSamplingBusy = true;
            var sampler = _perfSampler;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                ProcessMetricsSnapshot snap = null;
                try { snap = sampler.Sample(); } catch { }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _perfSamplingBusy = false;
                    if (snap == null || _currentPage != NavPage.Performance) return;
                    ApplyPerformanceSnapshot(snap);
                }));
            });
        }

        private void ApplyPerformanceSnapshot(ProcessMetricsSnapshot snap)
        {
            _perfCpuValue.Text = snap.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _perfCpuSub.Text = string.Format("LiteWall.exe ({0} logical cores)", Environment.ProcessorCount);

            _perfRamValue.Text = snap.RamPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _perfRamSub.Text = snap.TotalSystemRamGb > 0
                ? string.Format("{0} MB / {1} GB total (drops to ~5 MB in Tray)",
                    snap.RamWorkingSetMb.ToString("0.0", CultureInfo.InvariantCulture),
                    snap.TotalSystemRamGb.ToString("0.0", CultureInfo.InvariantCulture))
                : string.Format("{0} MB Working Set", snap.RamWorkingSetMb.ToString("0.0", CultureInfo.InvariantCulture));

            if (snap.GpuCountersAvailable)
            {
                _perfGpuValue.Text = snap.GpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                string engLabel = string.IsNullOrEmpty(snap.DominantGpuEngine) ? "" : (" (" + snap.DominantGpuEngine + ")");
                _perfGpuSub.Text = string.Format("VRAM: {0} MB Ded • {1} MB Shared{2}",
                    snap.VramDedicatedMb.ToString("0.0", CultureInfo.InvariantCulture),
                    snap.VramSharedMb.ToString("0.0", CultureInfo.InvariantCulture),
                    engLabel);
                _perfVramValue.Text = string.Format("{0} MB Ded / {1} MB Shared",
                    snap.VramDedicatedMb.ToString("0.0", CultureInfo.InvariantCulture),
                    snap.VramSharedMb.ToString("0.0", CultureInfo.InvariantCulture));
            }
            else
            {
                _perfGpuValue.Text = "0.0%";
                _perfGpuSub.Text = "GPU idle or counter warming up...";
                _perfVramValue.Text = "0.0 MB (Idle / Unloaded)";
            }

            _perfStatusValue.Text = _statusText.Text;
            _perfEngineValue.Text = _config.RenderMode.ToString();
            _perfPidValue.Text = snap.ProcessId.ToString();
            _perfThreadsValue.Text = snap.ThreadCount.ToString();
            _perfUptimeValue.Text = string.Format("{0:D2}:{1:D2}:{2:D2}",
                (int)snap.Uptime.TotalHours, snap.Uptime.Minutes, snap.Uptime.Seconds);

            PushHistory(_cpuHistory, snap.CpuPercent);
            PushHistory(_ramHistory, snap.RamPercent);
            PushHistory(_gpuHistory, snap.GpuPercent);

            UpdateSparkline(_perfCpuLine, _cpuHistory, 100.0);
            UpdateSparkline(_perfRamLine, _ramHistory, Math.Max(10.0, _ramHistory.Max() * 1.5));
            UpdateSparkline(_perfGpuLine, _gpuHistory, 100.0);
        }

        private static void PushHistory(Queue<double> q, double val)
        {
            q.Enqueue(val);
            while (q.Count > 30) q.Dequeue();
        }

        private static void UpdateSparkline(Polyline line, Queue<double> values, double maxVal)
        {
            var pts = new PointCollection();
            int n = values.Count;
            if (n == 0) { line.Points = pts; return; }
            double w = 220.0;
            double h = 38.0;
            int idx = 0;
            foreach (double v in values)
            {
                double x = n == 1 ? w : (idx * (w / Math.Max(1, n - 1)));
                double norm = Math.Max(0.0, Math.Min(1.0, v / Math.Max(1.0, maxVal)));
                double y = h - (norm * (h - 4.0)) - 2.0;
                pts.Add(new System.Windows.Point(x, y));
                idx++;
            }
            line.Points = pts;
        }

        private ScrollViewer BuildSettingsPage(
            out ComboBox autoPauseCombo,
            out ComboBox stretchCombo,
            out ComboBox engineCombo,
            out CheckBox muteSwitch,
            out Slider volumeSlider,
            out TextBlock volumeLabel,
            out CheckBox freeVramSwitch,
            out CheckBox batterySwitch,
            out CheckBox startupSwitch,
            out CheckBox glassSwitch,
            out Button optimizeBtn)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };

            root.Children.Add(new TextBlock
            {
                Text = "Settings",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            });
            root.Children.Add(new TextBlock
            {
                Text = "Tune Auto-Pause rules, video scaling, audio volume, and Windows startup behavior.",
                FontSize = 12.5,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, 4, 0, 18)
            });

            // Full-width balanced 2-column bento grid
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // LEFT COLUMN: Playback & Auto-Pause + Audio
            var leftCol = new StackPanel();

            var perfCard = ShadcnUi.CreateCard(18, 12);
            perfCard.Margin = new Thickness(0, 0, 0, 16);
            var perfStack = new StackPanel();
            perfStack.Children.Add(CreateCardHeading("Playback & Auto-Pause", "Automatically save GPU & VRAM while gaming"));

            perfStack.Children.Add(CreateFieldLabel("Auto-Pause Mode", 14));
            autoPauseCombo = ShadcnUi.CreateSelect(new[]
            {
                "Fullscreen & Games (Recommended)",
                "Fullscreen + Maximized Windows (Eco)",
                "Disabled (Always Play)"
            });
            autoPauseCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.AutoPause = (AutoPauseMode)_autoPauseCombo.SelectedIndex;
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(autoPauseCombo);

            perfStack.Children.Add(CreateFieldLabel("Video Scaling", 12));
            stretchCombo = ShadcnUi.CreateSelect(new[]
            {
                "Fill & Crop (No Black Bars)",
                "Fit Inside Screen (Letterbox)",
                "Stretch to Fill"
            });
            stretchCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.Stretch = (VideoStretchMode)_stretchCombo.SelectedIndex;
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(stretchCombo);

            perfStack.Children.Add(CreateFieldLabel("Video Engine", 12));
            engineCombo = ShadcnUi.CreateSelect(new[]
            {
                "Default (Windows Built-in)",
                "mpv Engine (Recommended for Win11 24H2+)"
            });
            engineCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                var selected = (VideoEngineMode)_engineCombo.SelectedIndex;
                if (selected == VideoEngineMode.Mpv && !MpvEngineManager.IsInstalled)
                {
                    StartMpvDownloadFlow();
                    return;
                }
                _config.VideoEngine = selected;
                ConfigManager.Save(_config);
                UpdateEngineStatusUi();
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(engineCombo);

            _engineStatusRow = new Border
            {
                Background = ShadcnUi.Hex("#14FFFFFF"),
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var engGrid = new Grid();
            engGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            engGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _engineStatusText = new TextBlock
            {
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            _engineActionBtn = ShadcnUi.CreateButton(
                "Download (" + MpvEngineManager.DownloadSizeLabel + ")", "download",
                ShadcnUi.AccentSoft, ShadcnUi.Accent, ShadcnUi.MutedBg, ShadcnUi.AccentBorder, 28, 6, 12);
            _engineActionBtn.Padding = new Thickness(10, 0, 10, 0);
            _engineActionBtn.Margin = new Thickness(8, 0, 0, 0);
            _engineActionBtn.Click += (s, e) =>
            {
                if (MpvEngineManager.IsInstalled)
                {
                    var res = MessageBox.Show(this,
                        "Remove downloaded mpv Engine files (" + MpvEngineManager.EngineDir + ")?\nLiteWall will switch back to the Default built-in engine.",
                        "LiteWall — Remove mpv Engine",
                        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                    if (res == MessageBoxResult.Yes)
                    {
                        _config.VideoEngine = VideoEngineMode.Default;
                        ConfigManager.Save(_config);
                        if (_onSettingsChanged != null) _onSettingsChanged();
                        MpvEngineManager.RemoveEngine();
                        SyncFromConfig();
                    }
                }
                else
                {
                    StartMpvDownloadFlow();
                }
            };
            Grid.SetColumn(_engineStatusText, 0);
            Grid.SetColumn(_engineActionBtn, 1);
            engGrid.Children.Add(_engineStatusText);
            engGrid.Children.Add(_engineActionBtn);
            _engineStatusRow.Child = engGrid;
            perfStack.Children.Add(_engineStatusRow);
            UpdateEngineStatusUi();

            perfStack.Children.Add(CreateDivider(14));

            freeVramSwitch = ShadcnUi.CreateSwitch();
            freeVramSwitch.Checked += OnSwitchOptionsChanged;
            freeVramSwitch.Unchecked += OnSwitchOptionsChanged;
            perfStack.Children.Add(CreateSwitchRow(
                "Free VRAM on Auto-Pause",
                "Unload video memory when paused for 0% GPU usage.",
                freeVramSwitch));

            batterySwitch = ShadcnUi.CreateSwitch();
            batterySwitch.Checked += OnSwitchOptionsChanged;
            batterySwitch.Unchecked += OnSwitchOptionsChanged;
            perfStack.Children.Add(CreateSwitchRow(
                "Pause on Battery Power",
                "Automatically pause wallpaper when unplugged.",
                batterySwitch, 12));

            perfCard.Child = perfStack;
            leftCol.Children.Add(perfCard);

            // Audio Card
            var audioCard = ShadcnUi.CreateCard(18, 12);
            var audioStack = new StackPanel();
            audioStack.Children.Add(CreateCardHeading("Audio", "Control wallpaper sound output"));

            muteSwitch = ShadcnUi.CreateSwitch();
            muteSwitch.Checked += OnAudioChanged;
            muteSwitch.Unchecked += OnAudioChanged;
            audioStack.Children.Add(CreateSwitchRow(
                "Mute Wallpaper Audio",
                "Keep desktop silent by default.",
                muteSwitch, 12));

            var volGrid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var volIcon = (FrameworkElement)LucideIcons.Create("volume-2", 15, ShadcnUi.TextSecondary);
            volIcon.Margin = new Thickness(0, 0, 10, 0);
            volGrid.Children.Add(volIcon);

            volumeSlider = ShadcnUi.CreateSlider(0, 100);
            volumeSlider.ValueChanged += OnVolumeChanged;
            Grid.SetColumn(volumeSlider, 1);
            volGrid.Children.Add(volumeSlider);

            volumeLabel = new TextBlock
            {
                Text = "Muted",
                Width = 44,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                TextAlignment = TextAlignment.Right,
                Foreground = ShadcnUi.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            Grid.SetColumn(volumeLabel, 2);
            volGrid.Children.Add(volumeLabel);

            audioStack.Children.Add(volGrid);
            audioCard.Child = audioStack;
            leftCol.Children.Add(audioCard);

            Grid.SetColumn(leftCol, 0);
            cols.Children.Add(leftCol);

            // RIGHT COLUMN: System & Startup + Optimization & Maintenance
            var rightCol = new StackPanel();

            var sysCard = ShadcnUi.CreateCard(18, 12);
            sysCard.Margin = new Thickness(0, 0, 0, 16);
            var sysStack = new StackPanel();
            sysStack.Children.Add(CreateCardHeading("System & Startup", "Background tray behavior and Windows autostart"));

            startupSwitch = ShadcnUi.CreateSwitch();
            startupSwitch.Checked += OnSwitchOptionsChanged;
            startupSwitch.Unchecked += OnSwitchOptionsChanged;
            sysStack.Children.Add(CreateSwitchRow(
                "Launch on Windows Startup",
                "Start silently in System Tray (~5 MB RAM).",
                startupSwitch, 14));

            glassSwitch = ShadcnUi.CreateSwitch();
            glassSwitch.Checked += OnSwitchOptionsChanged;
            glassSwitch.Unchecked += OnSwitchOptionsChanged;
            sysStack.Children.Add(CreateSwitchRow(
                "Glassmorphism UI (Frosted Acrylic)",
                "Translucent frosted glass backdrop. Turn off for solid dark UI.",
                glassSwitch, 12));

            sysStack.Children.Add(CreateDivider(14));

            var trayBtn = ShadcnUi.CreateButton(
                "Hide to System Tray", "minimize-2", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 36, 8, 15);
            trayBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
            trayBtn.Click += (s, e) => Close();
            sysStack.Children.Add(trayBtn);

            sysCard.Child = sysStack;
            rightCol.Children.Add(sysCard);

            // Tools & Danger Zone Card
            var toolsCard = ShadcnUi.CreateCard(18, 12);
            var toolsStack = new StackPanel();
            toolsStack.Children.Add(CreateCardHeading("Optimization & Maintenance", "Reduce GPU load or manage LiteWall installation"));

            optimizeBtn = ShadcnUi.CreateButton(
                "Optimize Active Video (30fps)", "zap", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.AccentHover, ShadcnUi.AccentBorder, 36, 8, 15);
            optimizeBtn.Margin = new Thickness(0, 14, 0, 8);
            optimizeBtn.Click += (s, e) => { if (_onOptimizeRequested != null) _onOptimizeRequested(_config.VideoPath); };
            toolsStack.Children.Add(optimizeBtn);

            var reportBtn = ShadcnUi.CreateButton(
                "Report Bug (Copy Log & GitHub)", "bug", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 14);
            reportBtn.Margin = new Thickness(0, 0, 0, 8);
            reportBtn.ToolTip = "Copies full system diagnostics, session events & crash.log to clipboard and opens GitHub Issues";
            reportBtn.Click += (s, e) =>
            {
                LiteWallApp.CopyDiagnosticsAndOpenIssue("[Bug] LiteWall issue", "Settings -> Report Bug", null);
                MessageBox.Show(this,
                    "Full diagnostics & session log copied to clipboard!\n\nGitHub Issues has been opened in your browser — press Ctrl+V if needed and submit your report.",
                    "LiteWall — Bug Report Ready",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            };
            toolsStack.Children.Add(reportBtn);

            var diagRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            diagRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            diagRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            diagRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var saveLogBtn = ShadcnUi.CreateButton(
                "Save Log (.txt)", "download", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 14);
            saveLogBtn.ToolTip = "Save diagnostic report & session events as a .txt file to share without a GitHub account";
            saveLogBtn.Click += (s, e) =>
            {
                var dlg = new SaveFileDialog
                {
                    Title = "Save LiteWall Diagnostic Report",
                    Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                    FileName = "LiteWall_Diagnostic_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };
                if (dlg.ShowDialog(this) == true)
                {
                    try
                    {
                        LiteWallApp.SaveDiagnosticReportToFile(dlg.FileName, "Settings -> Save Log (.txt)");
                        MessageBox.Show(this,
                            "Diagnostic log saved to:\n" + dlg.FileName + "\n\nYou can send this file via Discord, WhatsApp, or GitHub.",
                            "LiteWall — Log Saved",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Could not save log file:\n" + ex.Message, "LiteWall",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
            };
            Grid.SetColumn(saveLogBtn, 0);
            diagRow.Children.Add(saveLogBtn);

            var logBtn = ShadcnUi.CreateButton(
                "Log Folder", "folder-open", ShadcnUi.Elevated, ShadcnUi.TextSecondary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 14);
            logBtn.Click += (s, e) => OpenAppDataFolder();
            Grid.SetColumn(logBtn, 2);
            diagRow.Children.Add(logBtn);

            toolsStack.Children.Add(diagRow);

            toolsStack.Children.Add(CreateDivider(2));

            var dangerRow = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            dangerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dangerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            dangerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var uninstallBtn = ShadcnUi.CreateButton(
                "Uninstall", "trash-2", ShadcnUi.DestructiveSoft, ShadcnUi.DestructiveText, ShadcnUi.Hex("#55EF4444"), ShadcnUi.Hex("#70F87171"), 34, 8, 14);
            uninstallBtn.Click += (s, e) => { if (_onUninstallRequested != null) _onUninstallRequested(); };
            Grid.SetColumn(uninstallBtn, 0);
            dangerRow.Children.Add(uninstallBtn);

            var quitBtn = ShadcnUi.CreateButton(
                "Quit LiteWall", "power", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 14);
            quitBtn.Click += (s, e) => { if (_onExitRequested != null) _onExitRequested(); };
            Grid.SetColumn(quitBtn, 2);
            dangerRow.Children.Add(quitBtn);

            toolsStack.Children.Add(dangerRow);
            toolsCard.Child = toolsStack;
            rightCol.Children.Add(toolsCard);

            Grid.SetColumn(rightCol, 2);
            cols.Children.Add(rightCol);

            root.Children.Add(cols);
            scroll.Content = root;
            return scroll;
        }

        private Border BuildInspectorPanel(
            out Border imageSurface,
            out UIElement placeholderIcon,
            out TextBlock titleText,
            out TextBlock subtitleText,
            out Button setBtn,
            out Button delBtn,
            out Button favBtn,
            out Button optBtn,
            out TextBlock optHintText,
            out TextBlock descText,
            out StackPanel tagsPanel,
            out TextBlock metaStatus,
            out TextBlock metaSize,
            out TextBlock metaFormat,
            out TextBlock metaDate,
            out StackPanel quickOptionsBody,
            out ContentControl quickOptionsIconHost,
            out CheckBox quickMuteSwitch,
            out Slider quickVolSlider,
            out TextBlock quickVolLabel)
        {
            var panel = new Border
            {
                Width = _isCompactScreen ? 272 : 312,
                Background = ShadcnUi.Sidebar,
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1, 0, 0, 0),
                Padding = new Thickness(_isCompactScreen ? 12 : 16, 14, _isCompactScreen ? 12 : 16, 14)
            };
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var stack = new StackPanel();

            // Rounded Preview Card
            var previewBorder = new Border
            {
                Height = _isCompactScreen ? 154 : 196,
                CornerRadius = new CornerRadius(12),
                Background = ShadcnUi.Card,
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var pGrid = new Grid();
            placeholderIcon = LucideIcons.Create("film", 32, ShadcnUi.TextMuted);
            pGrid.Children.Add(placeholderIcon);

            imageSurface = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = Brushes.Transparent
            };
            pGrid.Children.Add(imageSurface);

            var openFolderBtn = ShadcnUi.CreateIconOnlyButton(
                "folder-open", ShadcnUi.Hex("#D909090B"), ShadcnUi.TextPrimary, ShadcnUi.Elevated, ShadcnUi.Border, 32, 16, 14);
            openFolderBtn.HorizontalAlignment = HorizontalAlignment.Right;
            openFolderBtn.VerticalAlignment = VerticalAlignment.Bottom;
            openFolderBtn.Margin = new Thickness(0, 0, 10, 10);
            openFolderBtn.ToolTip = "Reveal in File Explorer";
            openFolderBtn.Click += (s, e) => OpenSelectedInExplorer();
            pGrid.Children.Add(openFolderBtn);

            previewBorder.Child = pGrid;
            stack.Children.Add(previewBorder);

            titleText = new TextBlock
            {
                Text = "Select a Wallpaper",
                FontSize = 16.5,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            stack.Children.Add(titleText);

            subtitleText = new TextBlock
            {
                Text = "No video selected",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 14)
            };
            stack.Children.Add(subtitleText);

            // Action row: [ Set Wallpaper ] [ Delete ] [ Favorite ]
            var actionRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            setBtn = ShadcnUi.CreateButton("Set Wallpaper", "image", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.AccentHover, ShadcnUi.AccentBorder, 36, 9, 15);
            setBtn.Margin = new Thickness(0, 0, 6, 0);
            setBtn.Click += (s, e) => ApplySelectedWallpaper();
            Grid.SetColumn(setBtn, 0);
            actionRow.Children.Add(setBtn);

            delBtn = ShadcnUi.CreateIconOnlyButton("trash-2", ShadcnUi.DestructiveSoft, ShadcnUi.DestructiveText, ShadcnUi.Hex("#55EF4444"), ShadcnUi.Hex("#70F87171"), 36, 9, 15);
            delBtn.Margin = new Thickness(0, 0, 6, 0);
            delBtn.ToolTip = "Remove from Library (keeps file on disk)";
            delBtn.Click += (s, e) => RemoveSelectedFromLibrary();
            Grid.SetColumn(delBtn, 1);
            actionRow.Children.Add(delBtn);

            favBtn = ShadcnUi.CreateIconOnlyButton("star", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 36, 9, 15);
            favBtn.ToolTip = "Toggle Favorite";
            favBtn.Click += (s, e) => ToggleSelectedFavorite();
            Grid.SetColumn(favBtn, 2);
            actionRow.Children.Add(favBtn);

            stack.Children.Add(actionRow);

            int monW, monH;
            string monHeightLabel = GetPrimaryResolutionLabel(out monW, out monH);

            optBtn = ShadcnUi.CreateButton(
                "Optimize to " + monHeightLabel,
                "zap",
                ShadcnUi.AccentSoft,
                ShadcnUi.Accent,
                ShadcnUi.MutedBg,
                ShadcnUi.AccentBorder,
                34, 9, 14);
            optBtn.ToolTip = "Your monitor is " + monHeightLabel + " (" + monW + "×" + monH + ") — optimizing downscales the video to reduce GPU & VRAM load.";
            optBtn.Click += (s, e) => OptimizeSelectedVideo();
            stack.Children.Add(optBtn);

            optHintText = new TextBlock
            {
                Text = "Your monitor is " + monHeightLabel + " (" + monW + "×" + monH + ") — optimizing downscales the video to reduce GPU & VRAM load.",
                FontSize = 10.5,
                Foreground = ShadcnUi.TextSecondary,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 15,
                Margin = new Thickness(2, 6, 2, 10)
            };
            stack.Children.Add(optHintText);

            descText = new TextBlock
            {
                Text = "Click Set Wallpaper to apply this video to your desktop.",
                FontSize = 11,
                Foreground = ShadcnUi.TextMuted,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 2, 12)
            };
            stack.Children.Add(descText);

            // Metadata Card (shadcn)
            var metaCard = ShadcnUi.CreateCard(12, 10);
            metaCard.Margin = new Thickness(0, 0, 0, 12);
            var mStack = new StackPanel();

            tagsPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            mStack.Children.Add(tagsPanel);
            mStack.Children.Add(CreateDivider(0));

            var metaGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            metaStatus = CreateMetaCell(metaGrid, 0, 0, "sparkles", "Ready");
            metaSize = CreateMetaCell(metaGrid, 0, 1, "hard-drive", "—");
            metaFormat = CreateMetaCell(metaGrid, 1, 0, "film", "Video");
            metaDate = CreateMetaCell(metaGrid, 1, 1, "calendar", "—");

            mStack.Children.Add(metaGrid);
            metaCard.Child = mStack;
            stack.Children.Add(metaCard);

            // Quick Options Accordion
            var optCard = ShadcnUi.CreateCard(12, 10);
            var optRoot = new StackPanel();
            var optHeader = new Grid { Cursor = Cursors.Hand };
            optHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            optHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var optTitleRow = new StackPanel { Orientation = Orientation.Horizontal };
            var slIcon = (FrameworkElement)LucideIcons.Create("sliders", 14, ShadcnUi.TextSecondary);
            slIcon.Margin = new Thickness(0, 0, 8, 0);
            optTitleRow.Children.Add(slIcon);
            optTitleRow.Children.Add(new TextBlock
            {
                Text = "Quick Options",
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            });
            optHeader.Children.Add(optTitleRow);

            var chevHost = new ContentControl { Content = LucideIcons.Create("chevron-down", 15, ShadcnUi.TextSecondary) };
            Grid.SetColumn(chevHost, 1);
            optHeader.Children.Add(chevHost);
            quickOptionsIconHost = chevHost;

            var qBody = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
            quickOptionsBody = qBody;

            optHeader.MouseLeftButtonUp += (s, e) =>
            {
                _optionsExpanded = !_optionsExpanded;
                qBody.Visibility = _optionsExpanded ? Visibility.Visible : Visibility.Collapsed;
                chevHost.Content = LucideIcons.Create(_optionsExpanded ? "chevron-up" : "chevron-down", 15, ShadcnUi.TextSecondary);
            };
            optRoot.Children.Add(optHeader);

            quickMuteSwitch = ShadcnUi.CreateSwitch();
            quickMuteSwitch.Checked += OnQuickAudioChanged;
            quickMuteSwitch.Unchecked += OnQuickAudioChanged;
            qBody.Children.Add(CreateSwitchRow("Mute Audio", null, quickMuteSwitch));

            var qVolGrid = new Grid { Margin = new Thickness(0, 10, 0, 10) };
            qVolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            qVolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            quickVolSlider = ShadcnUi.CreateSlider(0, 100);
            quickVolSlider.ValueChanged += OnQuickVolumeChanged;
            quickVolLabel = new TextBlock
            {
                Text = "Muted",
                Width = 42,
                FontSize = 11,
                TextAlignment = TextAlignment.Right,
                Foreground = ShadcnUi.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(quickVolLabel, 1);
            qVolGrid.Children.Add(quickVolSlider);
            qVolGrid.Children.Add(quickVolLabel);
            qBody.Children.Add(qVolGrid);

            var monJumpBtn = ShadcnUi.CreateButton(
                "Configure Multi-Monitor", "monitor", ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.MutedBg, ShadcnUi.Border, 32, 7, 14);
            monJumpBtn.Click += (s, e) => SwitchPage(NavPage.Monitors);
            qBody.Children.Add(monJumpBtn);

            optRoot.Children.Add(qBody);
            optCard.Child = optRoot;
            stack.Children.Add(optCard);

            scroll.Content = stack;
            panel.Child = scroll;
            return panel;
        }

        // ==================== NAVIGATION & RENDERING ====================

        private void SwitchPage(NavPage page)
        {
            _currentPage = page;
            bool isGallery = (page == NavPage.Library || page == NavPage.Favorites);

            _galleryPage.Visibility = isGallery ? Visibility.Visible : Visibility.Collapsed;
            _inspectorPanel.Visibility = isGallery ? Visibility.Visible : Visibility.Collapsed;
            _discoverPage.Visibility = (page == NavPage.Discover) ? Visibility.Visible : Visibility.Collapsed;
            _monitorsPage.Visibility = (page == NavPage.Monitors) ? Visibility.Visible : Visibility.Collapsed;
            _performancePage.Visibility = (page == NavPage.Performance) ? Visibility.Visible : Visibility.Collapsed;
            _settingsPage.Visibility = (page == NavPage.Settings) ? Visibility.Visible : Visibility.Collapsed;

            SetSidebarNavActive(_navLibraryBtn, page == NavPage.Library);
            SetSidebarNavActive(_navFavoritesBtn, page == NavPage.Favorites);
            SetSidebarNavActive(_navDiscoverBtn, page == NavPage.Discover);
            SetSidebarNavActive(_navMonitorsBtn, page == NavPage.Monitors);
            SetSidebarNavActive(_navPerformanceBtn, page == NavPage.Performance);
            SetSidebarNavActive(_navSettingsBtn, page == NavPage.Settings);

            if (page == NavPage.Performance)
                StartPerformanceMonitor();
            else
                StopPerformanceMonitor();

            if (isGallery)
            {
                _galleryTitleText.Text = page == NavPage.Favorites ? "Favorites" : "Library";
                RebuildGalleryCards();
                UpdateInspector();
            }
            else if (page == NavPage.Discover)
            {
                RebuildDiscoverCards();
            }
            else if (page == NavPage.Monitors)
            {
                RefreshMonitors();
            }
        }

        private void RebuildGalleryCards()
        {
            _cardGrid.Children.Clear();
            _libCountBadgeText.Text = _library.Count.ToString();

            IEnumerable<LibraryItem> items = _library;
            if (_currentPage == NavPage.Favorites)
                items = items.Where(i => i.IsFavorite);
            if (!string.IsNullOrEmpty(_searchQuery))
            {
                items = items.Where(i =>
                    i.DisplayTitle.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    System.IO.Path.GetFileName(i.FilePath).IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var list = items.ToList();
            _galleryCountText.Text = list.Count == 1 ? "1 video" : (list.Count + " videos");
            _emptyStateCard.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (list.Count > 0 && (_selectedItem == null || !list.Contains(_selectedItem)))
            {
                _selectedItem = list.FirstOrDefault(i => IsCurrentlyActive(i.FilePath)) ?? list[0];
            }

            foreach (var item in list)
            {
                _cardGrid.Children.Add(CreateWallpaperCard(item));
            }
        }

        private UIElement CreateWallpaperCard(LibraryItem item)
        {
            bool isSelected = _selectedItem != null &&
                              string.Equals(_selectedItem.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase);
            bool isActive = IsCurrentlyActive(item.FilePath);

            var card = new Border
            {
                Width = 186,
                Height = 206,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Margin = new Thickness(0, 0, 12, 12),
                Cursor = Cursors.Hand
            };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceCard");
            if (isSelected)
                card.SetResourceReference(Border.BorderBrushProperty, "ThemeAccentBorder");
            else
                card.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorder");

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(148) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var thumbHost = new Grid { Background = ShadcnUi.Elevated };
            var placeholder = (FrameworkElement)LucideIcons.Create("film", 24, ShadcnUi.TextMuted);
            thumbHost.Children.Add(placeholder);

            var imgSurface = new Border
            {
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Background = Brushes.Transparent
            };
            thumbHost.Children.Add(imgSurface);
            LoadThumbnailAsync(item.FilePath, imgSurface, placeholder);

            if (isActive)
            {
                var badge = ShadcnUi.CreateBadge("ACTIVE", ShadcnUi.Hex("#D916A34A"), ShadcnUi.TextPrimary);
                badge.HorizontalAlignment = HorizontalAlignment.Left;
                badge.VerticalAlignment = VerticalAlignment.Top;
                badge.Margin = new Thickness(8, 8, 0, 0);
                thumbHost.Children.Add(badge);
            }

            if (item.IsFavorite)
            {
                var favChip = new Border
                {
                    Width = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(12),
                    Background = ShadcnUi.Hex("#CC09090B"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 7, 7, 0),
                    Child = LucideIcons.Create("star", 12, ShadcnUi.Warning, true)
                };
                thumbHost.Children.Add(favChip);
            }

            Grid.SetRow(thumbHost, 0);
            grid.Children.Add(thumbHost);

            var footer = new Grid { Margin = new Thickness(10, 6, 10, 6) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = item.DisplayTitle,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 34,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(title, 0);
            footer.Children.Add(title);

            var fIcon = LucideIcons.Create("film", 13, ShadcnUi.TextMuted);
            Grid.SetColumn((UIElement)fIcon, 1);
            footer.Children.Add(fIcon);

            Grid.SetRow(footer, 1);
            grid.Children.Add(footer);

            card.Child = grid;
            card.MouseEnter += (s, e) => { if (!isSelected) card.BorderBrush = ShadcnUi.BorderHover; };
            card.MouseLeave += (s, e) => { if (!isSelected) card.BorderBrush = ShadcnUi.Border; };
            card.MouseLeftButtonDown += (s, e) =>
            {
                _selectedItem = item;
                if (e.ClickCount >= 2)
                    ApplySelectedWallpaper();
                else
                {
                    RebuildGalleryCards();
                    UpdateInspector();
                }
            };

            return card;
        }

        private void RebuildDiscoverCards()
        {
            _sitesGrid.Children.Clear();
            var allSites = SiteManager.GetBuiltInSites();
            allSites.AddRange(_customSites);

            _sitesCountText.Text = allSites.Count + " websites";

            foreach (var site in allSites)
            {
                _sitesGrid.Children.Add(CreateSiteCard(site));
            }

            // Final "+ Add Custom URL" card
            var addCard = new Border
            {
                Width = 264,
                Height = 236,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(0, 0, 14, 14),
                Cursor = Cursors.Hand
            };
            ShadcnUi.BindCardSurface(addCard);
            var addStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(18)
            };
            var addPlusBadge = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(22),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 12),
                Child = LucideIcons.Create("plus", 20, ShadcnUi.ResolveBrush(ShadcnUi.Accent))
            };
            ShadcnUi.BindBrush(addPlusBadge, Border.BackgroundProperty, ShadcnUi.AccentSoft);
            ShadcnUi.BindBrush(addPlusBadge, Border.BorderBrushProperty, ShadcnUi.AccentBorder);
            addStack.Children.Add(addPlusBadge);
            addStack.Children.Add(new TextBlock
            {
                Text = "Add Custom Website",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            addStack.Children.Add(new TextBlock
            {
                Text = "Save your own favorite 4K wallpaper site for quick access.",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            addCard.Child = addStack;
            addCard.MouseEnter += (s, e) => addCard.BorderBrush = ShadcnUi.Accent;
            addCard.MouseLeave += (s, e) => addCard.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorder");
            addCard.MouseLeftButtonUp += (s, e) => PromptAddCustomSite();
            _sitesGrid.Children.Add(addCard);
        }

        private UIElement CreateSiteCard(WallpaperSiteItem site)
        {
            var card = new Border
            {
                Width = 264,
                Height = 236,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 14, 14),
                Cursor = Cursors.Hand
            };
            ShadcnUi.BindCardSurface(card);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(148) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Screenshot preview area
            var thumbHost = new Grid { Background = ShadcnUi.Elevated };
            var imgSurface = new Border
            {
                CornerRadius = new CornerRadius(11, 11, 0, 0),
                Background = site.IsCustom
                    ? new LinearGradientBrush(
                        (Color)ColorConverter.ConvertFromString("#1D1633"),
                        (Color)ColorConverter.ConvertFromString("#121216"),
                        45)
                    : (Brush)ShadcnUi.Elevated
            };

            var bmp = !string.IsNullOrEmpty(site.EmbeddedImageName)
                ? ShadcnUi.LoadEmbeddedImage(site.EmbeddedImageName)
                : null;
            if (bmp != null)
            {
                var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                imgSurface.Background = brush;
            }
            else
            {
                var customPlaceholder = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                customPlaceholder.Children.Add(LucideIcons.Create("globe", 28, ShadcnUi.Accent));
                customPlaceholder.Children.Add(new TextBlock
                {
                    Text = SiteManager.GetHostLabel(site.Url),
                    FontSize = 11.5,
                    Foreground = ShadcnUi.TextSecondary,
                    Margin = new Thickness(0, 6, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                imgSurface.Child = customPlaceholder;
            }
            thumbHost.Children.Add(imgSurface);

            // Top-left tag badge
            var tagBadge = ShadcnUi.CreateBadge(
                site.Tag ?? "4K",
                ShadcnUi.Hex("#D909090B"),
                ShadcnUi.TextPrimary,
                ShadcnUi.Border);
            tagBadge.HorizontalAlignment = HorizontalAlignment.Left;
            tagBadge.VerticalAlignment = VerticalAlignment.Top;
            tagBadge.Margin = new Thickness(10, 10, 0, 0);
            thumbHost.Children.Add(tagBadge);

            // Top-right remove button for custom sites
            if (site.IsCustom)
            {
                var rmBtn = ShadcnUi.CreateIconOnlyButton(
                    "trash-2", ShadcnUi.Hex("#D92A1315"), ShadcnUi.DestructiveText, ShadcnUi.Hex("#FF3D1A1E"), ShadcnUi.Hex("#4B1D24"), 26, 13, 12);
                rmBtn.HorizontalAlignment = HorizontalAlignment.Right;
                rmBtn.VerticalAlignment = VerticalAlignment.Top;
                rmBtn.Margin = new Thickness(0, 8, 8, 0);
                rmBtn.ToolTip = "Remove custom website";
                rmBtn.Click += (s, e) =>
                {
                    e.Handled = true;
                    _customSites.Remove(site);
                    SiteManager.SaveCustomSites(_customSites);
                    RebuildDiscoverCards();
                };
                thumbHost.Children.Add(rmBtn);
            }

            Grid.SetRow(thumbHost, 0);
            grid.Children.Add(thumbHost);

            // Footer details
            var footer = new StackPanel { Margin = new Thickness(12, 10, 12, 10) };
            var titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            titleRow.Children.Add(new TextBlock
            {
                Text = site.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var extIcon = LucideIcons.Create("external-link", 13, ShadcnUi.ResolveBrush(ShadcnUi.Accent));
            Grid.SetColumn((UIElement)extIcon, 1);
            titleRow.Children.Add(extIcon);
            footer.Children.Add(titleRow);

            var hostLbl = new TextBlock
            {
                Text = SiteManager.GetHostLabel(site.Url),
                FontSize = 11,
                Margin = new Thickness(0, 1, 0, 4)
            };
            ShadcnUi.BindBrush(hostLbl, TextBlock.ForegroundProperty, ShadcnUi.Accent);
            footer.Children.Add(hostLbl);

            footer.Children.Add(new TextBlock
            {
                Text = site.Description,
                FontSize = 11,
                Foreground = ShadcnUi.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 32
            });

            Grid.SetRow(footer, 1);
            grid.Children.Add(footer);

            card.Child = grid;
            card.MouseEnter += (s, e) => card.BorderBrush = ShadcnUi.Accent;
            card.MouseLeave += (s, e) => card.SetResourceReference(Border.BorderBrushProperty, "SurfaceBorder");
            card.MouseLeftButtonUp += (s, e) => OpenUrl(site.Url);

            return card;
        }

        private void PromptAddCustomSite()
        {
            var dlg = new Window
            {
                Title = "Add Custom Wallpaper Website",
                Width = 430,
                MinHeight = 275,
                SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = ShadcnUi.Card,
                Foreground = ShadcnUi.TextPrimary,
                FontFamily = FontFamily
            };

            var bd = new Border
            {
                Background = ShadcnUi.Card,
                BorderBrush = ShadcnUi.BorderHover,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(22)
            };
            var st = new StackPanel();
            st.Children.Add(new TextBlock
            {
                Text = "Add Custom Website",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            });
            st.Children.Add(new TextBlock
            {
                Text = "Add your favorite 4K wallpaper website to Discover.",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, 3, 0, 14)
            });

            st.Children.Add(CreateFieldLabel("Website Name (optional)", 0));
            var nameBox = CreateDarkTextBox("e.g. MyLiveWalls");
            st.Children.Add(nameBox);

            st.Children.Add(CreateFieldLabel("Website URL", 10));
            var urlBox = CreateDarkTextBox("https://example.com");
            st.Children.Add(urlBox);

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            var cancelBtn = ShadcnUi.CreateButton("Cancel", null, ShadcnUi.Elevated, ShadcnUi.TextSecondary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8);
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelBtn.Click += (s, e) => dlg.DialogResult = false;

            var saveBtn = ShadcnUi.CreateButton("Add Website", "plus", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.Accent, null, 34, 8, 14);
            saveBtn.Click += (s, e) =>
            {
                string norm = SiteManager.NormalizeUrl(urlBox.Text);
                if (string.IsNullOrEmpty(norm))
                {
                    MessageBox.Show(dlg, "Please enter a valid http/https website URL.", "Invalid URL",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string label = string.IsNullOrWhiteSpace(nameBox.Text) ? SiteManager.GetHostLabel(norm) : nameBox.Text.Trim();
                _customSites.Add(new WallpaperSiteItem
                {
                    Name = label,
                    Url = norm,
                    Description = "Custom wallpaper website added by you.",
                    Tag = "Custom",
                    IsCustom = true
                });
                SiteManager.SaveCustomSites(_customSites);
                dlg.DialogResult = true;
            };
            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(saveBtn);
            st.Children.Add(btnRow);

            bd.Child = st;
            dlg.Content = bd;

            if (dlg.ShowDialog() == true)
            {
                RebuildDiscoverCards();
            }
        }

        private void UpdateInspector()
        {
            if (_selectedItem == null || !File.Exists(_selectedItem.FilePath))
            {
                _inspectorImageSurface.Background = Brushes.Transparent;
                _inspectorPlaceholderIcon.Visibility = Visibility.Visible;
                _inspectorTitle.Text = "No Selection";
                _inspectorSubtitle.Text = "Add videos to your Library";
                _inspectorDesc.Text = "Drag & drop video files or browse Discover 4K to download new live wallpapers.";
                _inspectorTagsPanel.Children.Clear();
                _metaStatusText.Text = "—";
                _metaSizeText.Text = "—";
                _metaFormatText.Text = "—";
                _metaDateText.Text = "—";
                _setWallpaperBtn.IsEnabled = false;
                _deleteBtn.IsEnabled = false;
                _favBtn.IsEnabled = false;
                UpdateOptimizeButtonState();
                return;
            }

            _setWallpaperBtn.IsEnabled = true;
            _deleteBtn.IsEnabled = true;
            _favBtn.IsEnabled = true;
            UpdateOptimizeButtonState();

            bool isActive = IsCurrentlyActive(_selectedItem.FilePath);
            _inspectorTitle.Text = _selectedItem.DisplayTitle;

            string folderName = "";
            string ext = "";
            string sizeLabel = "—";
            string dateLabel = "—";
            try
            {
                var fi = new FileInfo(_selectedItem.FilePath);
                folderName = fi.Directory != null ? fi.Directory.Name : "Local";
                ext = (fi.Extension ?? "").TrimStart('.').ToUpperInvariant();
                sizeLabel = FormatFileSize(fi.Length);
                dateLabel = fi.LastWriteTime.ToString("MMM dd, yyyy", CultureInfo.InvariantCulture);
            }
            catch { }

            _inspectorSubtitle.Text = folderName + (string.IsNullOrEmpty(ext) ? "" : (" • " + ext));
            _inspectorDesc.Text = System.IO.Path.GetFileName(_selectedItem.FilePath);

            // Set button appearance
            SetButtonContent(_setWallpaperBtn, isActive ? "Active" : "Set Wallpaper", isActive ? "check" : "image", ShadcnUi.TextPrimary);
            if (isActive)
            {
                _setWallpaperBtn.Background = _config.EnableGlassmorphism ? ShadcnUi.Hex("#E622C55E") : ShadcnUi.Hex("#16A34A");
                _setWallpaperBtn.BorderBrush = _config.EnableGlassmorphism ? ShadcnUi.Hex("#FF86EFAC") : Brushes.Transparent;
            }
            else
            {
                ShadcnUi.BindBrush(_setWallpaperBtn, Control.BackgroundProperty, ShadcnUi.AccentDark);
                ShadcnUi.BindBrush(_setWallpaperBtn, Control.BorderBrushProperty, ShadcnUi.AccentBorder);
            }

            // Favorite button appearance
            _favBtn.Content = LucideIcons.Create("star", 15, _selectedItem.IsFavorite ? ShadcnUi.Hex("#FDE047") : ShadcnUi.TextPrimary, _selectedItem.IsFavorite);
            if (_selectedItem.IsFavorite)
            {
                _favBtn.Background = _config.EnableGlassmorphism ? ShadcnUi.Hex("#38FACC15") : ShadcnUi.Hex("#2B2312");
                _favBtn.BorderBrush = _config.EnableGlassmorphism ? ShadcnUi.Hex("#80FACC15") : ShadcnUi.Hex("#52411B");
            }
            else
            {
                ShadcnUi.BindBrush(_favBtn, Control.BackgroundProperty, ShadcnUi.Elevated);
                ShadcnUi.BindBrush(_favBtn, Control.BorderBrushProperty, ShadcnUi.Border);
            }

            // Tags
            _inspectorTagsPanel.Children.Clear();
            if (!string.IsNullOrEmpty(ext))
            {
                var t1 = ShadcnUi.CreateBadge(ext, ShadcnUi.Elevated, ShadcnUi.TextPrimary, ShadcnUi.Border);
                t1.Margin = new Thickness(0, 0, 6, 0);
                _inspectorTagsPanel.Children.Add(t1);
            }
            var t2 = ShadcnUi.CreateBadge(
                isActive ? "Playing" : "Ready",
                isActive ? ShadcnUi.SuccessSoft : ShadcnUi.AccentSoft,
                isActive ? ShadcnUi.Hex("#4ADE80") : ShadcnUi.Accent,
                isActive ? ShadcnUi.Hex("#884ADE80") : ShadcnUi.AccentBorder);
            t2.Margin = new Thickness(0, 0, 6, 0);
            _inspectorTagsPanel.Children.Add(t2);

            if (_selectedItem.IsFavorite)
            {
                _inspectorTagsPanel.Children.Add(ShadcnUi.CreateBadge(
                    "Favorite",
                    _config.EnableGlassmorphism ? ShadcnUi.Hex("#38FACC15") : ShadcnUi.Hex("#2B2312"),
                    ShadcnUi.Hex("#FDE047"),
                    _config.EnableGlassmorphism ? ShadcnUi.Hex("#80FACC15") : ShadcnUi.Hex("#52411B")));
            }

            _metaStatusText.Text = isActive ? "Active" : "Ready";
            _metaSizeText.Text = sizeLabel;
            _metaFormatText.Text = string.IsNullOrEmpty(ext) ? "Video" : (ext + " Video");
            _metaDateText.Text = dateLabel;

            LoadThumbnailAsync(_selectedItem.FilePath, _inspectorImageSurface, (FrameworkElement)_inspectorPlaceholderIcon);
        }

        private void LoadThumbnailAsync(string filePath, Border targetSurface, FrameworkElement placeholder)
        {
            if (string.IsNullOrEmpty(filePath)) return;

            BitmapSource cached;
            if (_thumbCache.TryGetValue(filePath, out cached))
            {
                if (cached != null)
                {
                    var brush = new ImageBrush(cached) { Stretch = Stretch.UniformToFill };
                    RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                    targetSurface.Background = brush;
                    placeholder.Visibility = Visibility.Collapsed;
                }
                else
                {
                    targetSurface.Background = Brushes.Transparent;
                    placeholder.Visibility = Visibility.Visible;
                }
                return;
            }

            targetSurface.Background = Brushes.Transparent;
            placeholder.Visibility = Visibility.Visible;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                BitmapSource bmp = null;
                string cachePath = Win32Interop.GetThumbnailCachePath(filePath);

                // 1. Load from LiteWall's local disk cache if already extracted before
                if (!string.IsNullOrEmpty(cachePath) && File.Exists(cachePath))
                {
                    bmp = LoadFrozenBitmapFromFile(cachePath);
                }

                // 2. Native Windows Shell thumbnail (SIIGBF_THUMBNAILONLY — never returns file-association icon)
                if (bmp == null)
                {
                    IntPtr hBitmap = Win32Interop.ExtractVideoThumbnailHBitmap(filePath, 320, 320);
                    if (hBitmap != IntPtr.Zero)
                    {
                        try
                        {
                            bmp = Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            bmp.Freeze();
                        }
                        catch { bmp = null; }
                        finally { Win32Interop.DeleteThumbnailHandle(hBitmap); }
                    }
                }

                // 3. Fallback A: FFmpeg single-frame extraction (works for any codec/container if FFmpeg is installed)
                if (bmp == null && !string.IsNullOrEmpty(cachePath))
                {
                    if (Win32Interop.TryExtractThumbnailWithFfmpeg(filePath, cachePath, 320))
                        bmp = LoadFrozenBitmapFromFile(cachePath);
                }

                // 4. Fallback B: WPF MediaPlayer frame capture (zero external tools required; bypasses Explorer icon-only setting & K-Lite/MPC-HC handlers)
                if (bmp == null && !string.IsNullOrEmpty(cachePath))
                {
                    if (Win32Interop.TryExtractThumbnailWithMediaPlayer(filePath, cachePath, 320))
                        bmp = LoadFrozenBitmapFromFile(cachePath);
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _thumbCache[filePath] = bmp;
                    if (bmp != null)
                    {
                        if (targetSurface == _inspectorImageSurface &&
                            (_selectedItem == null || !string.Equals(_selectedItem.FilePath, filePath, StringComparison.OrdinalIgnoreCase)))
                            return;

                        var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                        targetSurface.Background = brush;
                        placeholder.Visibility = Visibility.Collapsed;
                    }
                }));
            });
        }

        private static BitmapSource LoadFrozenBitmapFromFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch
            {
                return null;
            }
        }

        // ==================== SYNC & ACTIONS ====================

        public void UpdateEngineStatusUi()
        {
            if (_engineStatusText == null || _engineActionBtn == null) return;
            if (MpvEngineManager.IsInstalled)
            {
                _engineStatusText.Text = "mpv Engine installed (" + MpvEngineManager.EngineVersion + ")";
                _engineStatusText.Foreground = ShadcnUi.Hex("#4ADE80");
                SetButtonContent(_engineActionBtn, "Remove", "trash", ShadcnUi.TextSecondary);
            }
            else if (_config.VideoEngine == VideoEngineMode.Mpv)
            {
                _engineStatusText.Text = "mpv Engine selected — download required";
                _engineStatusText.Foreground = ShadcnUi.Hex("#FBBF24");
                SetButtonContent(_engineActionBtn, "Download (" + MpvEngineManager.DownloadSizeLabel + ")", "download", ShadcnUi.Accent);
            }
            else
            {
                _engineStatusText.Text = MpvEngineManager.ShouldRecommendMpvEngine()
                    ? "Recommended on this Windows version for best stability"
                    : "Optional: all-codec GPU engine (MP4, MKV, WebM, AV1)";
                _engineStatusText.Foreground = ShadcnUi.TextSecondary;
                SetButtonContent(_engineActionBtn, "Download (" + MpvEngineManager.DownloadSizeLabel + ")", "download", ShadcnUi.Accent);
            }
        }

        private void StartMpvDownloadFlow()
        {
            var dlg = new MpvDownloadProgressDialog(this);
            dlg.Show();
            dlg.StartDownload(
                () =>
                {
                    _config.VideoEngine = VideoEngineMode.Mpv;
                    _config.PromptedMpvEngine = true;
                    ConfigManager.Save(_config);
                    SyncFromConfig();
                    if (_onSettingsChanged != null) _onSettingsChanged();
                    MessageBox.Show(this,
                        "mpv Engine installed and activated!\nLiteWall is now using hardware-accelerated libmpv.",
                        "LiteWall — mpv Engine Ready",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                },
                err =>
                {
                    SyncFromConfig();
                    MessageBox.Show(this,
                        "Failed to download mpv Engine:\n" + err,
                        "LiteWall — Download Failed",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                });
        }

        public void SyncFromConfig()
        {
            _isUpdatingUi = true;
            try
            {
                if (!string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
                {
                    var active = LibraryManager.AddOrGet(_library, _config.VideoPath);
                    if (_selectedItem == null && active != null)
                        _selectedItem = active;
                }

                _autoPauseCombo.SelectedIndex = (int)_config.AutoPause;
                _stretchCombo.SelectedIndex = (int)_config.Stretch;
                _engineCombo.SelectedIndex = (int)_config.VideoEngine;
                UpdateEngineStatusUi();
                UpdateMonitorControlsState();
                SyncAudioControlsInternal();

                _freeVramSwitch.IsChecked = _config.FreeVramOnPause;
                _batterySwitch.IsChecked = _config.PauseOnBattery;
                _startupSwitch.IsChecked = _config.StartWithWindows;
                _glassSwitch.IsChecked = _config.EnableGlassmorphism;
                ApplyGlassmorphismVisuals(_config.EnableGlassmorphism);

                RebuildGalleryCards();
                UpdateInspector();
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        public void RefreshMonitors()
        {
            _isUpdatingUi = true;
            try { UpdateMonitorControlsState(); }
            finally { _isUpdatingUi = false; }
        }

        private static string GetPrimaryResolutionLabel(out int width, out int height)
        {
            width = 1920;
            height = 1080;
            try
            {
                var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    width = bounds.Width;
                    height = bounds.Height;
                }
            }
            catch { }
            return height + "p";
        }

        private bool IsVideoAlreadyOptimized(string filePath, int targetW, int targetH)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return false;

            int[] dims;
            if (!_videoResCache.TryGetValue(filePath, out dims))
            {
                int w, h;
                if (Win32Interop.TryGetVideoResolution(filePath, out w, out h) && w > 0 && h > 0)
                {
                    dims = new[] { w, h };
                    _videoResCache[filePath] = dims;
                }
            }

            if (dims != null && dims.Length == 2 && dims[0] > 0 && dims[1] > 0)
            {
                return dims[0] <= targetW && dims[1] <= targetH;
            }

            string optDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "LiteWall", "optimized");
            if (filePath.StartsWith(optDir, StringComparison.OrdinalIgnoreCase) &&
                filePath.IndexOf("_" + targetW + "x" + targetH + "_", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private void UpdateOptimizeButtonState(string busyLabel = null)
        {
            int monW, monH;
            string monHeightLabel = GetPrimaryResolutionLabel(out monW, out monH);

            if (_selectedItem == null)
            {
                _optimizeCircleBtn.IsEnabled = false;
                _optimizeCircleBtn.Opacity = 0.55;
                SetButtonContent(_optimizeCircleBtn, "Optimize to " + monHeightLabel, "zap", ShadcnUi.Accent);
                _optimizeHintText.Text = "Your monitor is " + monHeightLabel + " (" + monW + "×" + monH + ") — optimizing downscales the video to reduce GPU & VRAM load.";
                return;
            }

            if (_isOptimizeBusy)
            {
                _optimizeCircleBtn.IsEnabled = false;
                _optimizeCircleBtn.Opacity = 0.7;
                SetButtonContent(_optimizeCircleBtn, busyLabel ?? "Optimizing...", "zap", ShadcnUi.Accent);
                return;
            }

            if (IsVideoAlreadyOptimized(_selectedItem.FilePath, monW, monH))
            {
                _optimizeCircleBtn.IsEnabled = false;
                _optimizeCircleBtn.Opacity = 0.55;
                SetButtonContent(_optimizeCircleBtn, "Already Optimized (" + monHeightLabel + ")", "check", ShadcnUi.Success);
                _optimizeCircleBtn.ToolTip = "This video is already " + monHeightLabel + " or lower — no optimization needed.";
                _optimizeHintText.Text = "This video is already " + monHeightLabel + " or lower — already optimal for your " + monHeightLabel + " monitor.";
            }
            else
            {
                _optimizeCircleBtn.IsEnabled = true;
                _optimizeCircleBtn.Opacity = 1.0;
                SetButtonContent(_optimizeCircleBtn, "Optimize to " + monHeightLabel, "zap", ShadcnUi.Accent);
                _optimizeCircleBtn.ToolTip = "Your monitor is " + monHeightLabel + " (" + monW + "×" + monH + ") — optimizing downscales the video to reduce GPU & VRAM load.";
                _optimizeHintText.Text = "Your monitor is " + monHeightLabel + " (" + monW + "×" + monH + ") — optimizing downscales the video to reduce GPU & VRAM load.";
            }
        }

        public void SelectVideoInInspector(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            string full = System.IO.Path.GetFullPath(filePath);
            _videoResCache.Remove(full);
            var match = _library.FirstOrDefault(i => i != null && string.Equals(i.FilePath, full, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                _selectedItem = match;
            }
        }

        public void SetOptimizeBusy(bool busy, string label = null)
        {
            _isOptimizeBusy = busy;
            UpdateOptimizeButtonState(label);
            int monW, monH;
            string monHeightLabel = GetPrimaryResolutionLabel(out monW, out monH);
            _settingsOptimizeBtn.IsEnabled = !busy;
            SetButtonContent(_settingsOptimizeBtn, label ?? (busy ? "Optimizing..." : ("Optimize Active Video (" + monHeightLabel + " 30fps)")), "zap", ShadcnUi.TextPrimary);
        }

        public void UpdateStatus(string text, bool isPlaying, bool isAutoPaused, bool isManualPaused)
        {
            _statusText.Text = text;
            _sideStatusText.Text = text;
            Brush dot = isPlaying ? ShadcnUi.Success : (isAutoPaused ? ShadcnUi.Warning : ShadcnUi.TextMuted);
            _statusDot.Fill = dot;
            _sideStatusDot.Fill = dot;
            SetButtonContent(_sidePauseBtn, isManualPaused ? "Resume Wallpaper" : "Pause Wallpaper", isManualPaused ? "play" : "pause", ShadcnUi.TextPrimary);
        }

        private void UpdateMonitorControlsState()
        {
            var monitors = Win32Interop.GetActiveMonitors(AppConfig.MaxMonitors, _config.MonitorOrder);
            _lastRenderedMonitors = monitors;
            int count = monitors.Length;

            // Update Mode Radio Cards
            for (int i = 0; i < 3; i++)
            {
                bool selected = ((int)_config.MonitorMode == i);
                ShadcnUi.BindBrush(_modeOptionCards[i], Border.BorderBrushProperty, selected ? ShadcnUi.Accent : ShadcnUi.Border);
                ShadcnUi.BindBrush(_modeOptionCards[i], Border.BackgroundProperty, selected ? ShadcnUi.AccentSoft : ShadcnUi.Elevated);
                _modeOptionDots[i].Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            }

            if (_resetMonitorOrderBtn != null)
            {
                bool hasCustomOrder = _config.MonitorOrder != null && _config.MonitorOrder.Count > 0 && count > 1;
                _resetMonitorOrderBtn.IsEnabled = hasCustomOrder;
                _resetMonitorOrderBtn.Opacity = hasCustomOrder ? 1.0 : 0.45;
            }

            // Build interactive draggable monitor tiles on the 2D topology canvas
            _monitorTopologyCanvas.Children.Clear();
            _monitorTiles.Clear();
            _monitorTileRestRects.Clear();
            _draggingMonitorIdx = -1;
            _hoverSwapMonitorIdx = -1;

            for (int i = 0; i < count; i++)
            {
                int slotIdx = i;
                var m = monitors[i];
                var orient = _config.GetOrientation(i);
                bool showVertical = m.IsPortrait || orient == MonitorOrientation.Portrait || orient == MonitorOrientation.PortraitFlipped;
                bool activeInMode = _config.MonitorMode != MultiMonitorMode.PrimaryOnly || m.IsPrimary || count == 1;

                var box = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(activeInMode ? 1.5 : 1),
                    Cursor = count > 1 ? Cursors.SizeAll : Cursors.Arrow,
                    ToolTip = count > 1
                        ? ("Display " + (i + 1) + " (" + m.Bounds.Width + "×" + m.Bounds.Height + ") — drag onto another display to swap order")
                        : ("Display 1 (" + m.Bounds.Width + "×" + m.Bounds.Height + ")"),
                    Tag = slotIdx
                };
                ShadcnUi.BindBrush(box, Border.BackgroundProperty, activeInMode ? ShadcnUi.AccentSoft : ShadcnUi.Elevated);
                ShadcnUi.BindBrush(box, Border.BorderBrushProperty, activeInMode ? ShadcnUi.Accent : ShadcnUi.Border);

                var bs = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                bs.Children.Add(new TextBlock
                {
                    Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    Foreground = activeInMode ? ShadcnUi.TextPrimary : ShadcnUi.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                bs.Children.Add(new TextBlock
                {
                    Text = m.Bounds.Width + "×" + m.Bounds.Height,
                    FontSize = 9.5,
                    Foreground = ShadcnUi.TextSecondary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 0)
                });
                var orientLbl = new TextBlock
                {
                    Text = (showVertical ? "Portrait" : "Landscape") + (m.IsPrimary ? " • Main" : ""),
                    FontSize = 8.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                ShadcnUi.BindBrush(orientLbl, TextBlock.ForegroundProperty, activeInMode ? ShadcnUi.Accent : ShadcnUi.TextMuted);
                bs.Children.Add(orientLbl);
                box.Child = bs;

                if (count > 1)
                {
                    box.MouseLeftButtonDown += OnMonitorTileMouseDown;
                    box.MouseMove += OnMonitorTileMouseMove;
                    box.MouseLeftButtonUp += OnMonitorTileMouseUp;
                }

                _monitorTiles.Add(box);
                _monitorTopologyCanvas.Children.Add(box);
            }

            LayoutMonitorTopologyTiles();

            if (_topologyDragHint != null)
            {
                _topologyDragHint.Foreground = ShadcnUi.TextMuted;
                _topologyDragHint.Text = count > 1
                    ? "Drag any display tile onto another to swap positions (e.g. 1 ↔ 3 or 4 ↔ 1), or click Identify."
                    : "Click Identify to preview your display number. Connect up to 4 monitors to drag & rearrange.";
            }

            if (_config.MonitorMode == MultiMonitorMode.Span)
            {
                _monitorHintText.Text = count > 1
                    ? string.Format("{0} displays detected. One continuous video spans across all screens (orientation follows Display 1).", count)
                    : "1 display detected. Connect up to 4 monitors to use Span mode.";
            }
            else if (_config.MonitorMode == MultiMonitorMode.Duplicate)
            {
                _monitorHintText.Text = count > 1
                    ? string.Format("{0} displays detected. Configure Landscape or Portrait independently for each monitor below.", count)
                    : "1 display detected. Connect up to 4 monitors to use Duplicate mode.";
            }
            else
            {
                _monitorHintText.Text = string.Format("{0} display(s) detected. Live wallpaper runs on your primary monitor only.", count);
            }

            for (int i = 0; i < AppConfig.MaxMonitors; i++)
            {
                bool exists = i < count;
                if (exists)
                {
                    _monitorLabels[i].Text = monitors[i].DisplaySummary;
                    _monitorLabels[i].Foreground = ShadcnUi.TextPrimary;
                }
                else
                {
                    _monitorLabels[i].Text = "Monitor " + (i + 1) + " (Not connected)";
                    _monitorLabels[i].Foreground = ShadcnUi.TextMuted;
                }

                bool canEdit = exists && (
                    _config.MonitorMode == MultiMonitorMode.Duplicate ||
                    (_config.MonitorMode == MultiMonitorMode.Span && i == 0) ||
                    (_config.MonitorMode == MultiMonitorMode.PrimaryOnly && (monitors[i].IsPrimary || (count == 1 && i == 0))));

                _monitorOrientCombos[i].IsEnabled = canEdit;
                _monitorOrientCombos[i].SelectedIndex = (int)_config.GetOrientation(i);
            }
        }

        private void LayoutMonitorTopologyTiles()
        {
            _monitorTileRestRects.Clear();
            int count = _monitorTiles.Count;
            if (count == 0) return;

            double canvasW = _monitorTopologyCanvas.ActualWidth;
            double canvasH = _monitorTopologyCanvas.ActualHeight;
            if (canvasW < 100) canvasW = 420;
            if (canvasH < 80) canvasH = 148;

            double gap = count >= 4 ? 8 : 12;
            var widths = new double[count];
            var heights = new double[count];
            double totalW = 0;

            for (int i = 0; i < count; i++)
            {
                var m = _lastRenderedMonitors[i];
                var orient = _config.GetOrientation(i);
                bool showVertical = m.IsPortrait || orient == MonitorOrientation.Portrait || orient == MonitorOrientation.PortraitFlipped;
                widths[i] = showVertical ? 70 : (count >= 4 ? 96 : 118);
                heights[i] = showVertical ? 114 : (count >= 4 ? 76 : 84);
                totalW += widths[i];
            }
            totalW += gap * (count - 1);

            double scale = totalW > (canvasW - 12) ? ((canvasW - 12) / totalW) : 1.0;
            double scaledTotalW = totalW * scale;
            double x = Math.Max(6, (canvasW - scaledTotalW) / 2.0);

            for (int i = 0; i < count; i++)
            {
                double w = Math.Floor(widths[i] * scale);
                double h = Math.Floor(heights[i] * scale);
                double y = Math.Floor((canvasH - h) / 2.0);

                var tile = _monitorTiles[i];
                tile.Width = w;
                tile.Height = h;
                Canvas.SetLeft(tile, x);
                Canvas.SetTop(tile, y);
                Panel.SetZIndex(tile, 1);

                _monitorTileRestRects.Add(new Rect(x, y, w, h));
                x += w + (gap * scale);
            }
        }

        private void OnMonitorTileMouseDown(object sender, MouseButtonEventArgs e)
        {
            var tile = sender as Border;
            if (tile == null || !(tile.Tag is int)) return;
            int idx = (int)tile.Tag;
            if (idx < 0 || idx >= _monitorTiles.Count) return;

            _draggingMonitorIdx = idx;
            _hoverSwapMonitorIdx = -1;
            _hasMovedDuringDrag = false;
            _dragStartMouse = e.GetPosition(_monitorTopologyCanvas);
            _dragStartTilePos = new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile));

            Panel.SetZIndex(tile, 50);
            tile.Opacity = 0.92;
            tile.CaptureMouse();
            e.Handled = true;
        }

        private void OnMonitorTileMouseMove(object sender, MouseEventArgs e)
        {
            if (_draggingMonitorIdx < 0 || _draggingMonitorIdx >= _monitorTiles.Count) return;
            var tile = _monitorTiles[_draggingMonitorIdx];
            if (!tile.IsMouseCaptured) return;

            Point cur = e.GetPosition(_monitorTopologyCanvas);
            double dx = cur.X - _dragStartMouse.X;
            double dy = cur.Y - _dragStartMouse.Y;
            if (!_hasMovedDuringDrag && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
            {
                _hasMovedDuringDrag = true;
            }
            if (!_hasMovedDuringDrag) return;

            double newX = Math.Max(0, Math.Min(Math.Max(0, _monitorTopologyCanvas.ActualWidth - tile.Width), _dragStartTilePos.X + dx));
            double newY = Math.Max(0, Math.Min(Math.Max(0, _monitorTopologyCanvas.ActualHeight - tile.Height), _dragStartTilePos.Y + dy));
            Canvas.SetLeft(tile, newX);
            Canvas.SetTop(tile, newY);

            double dragCenterX = newX + tile.Width / 2.0;
            double dragCenterY = newY + tile.Height / 2.0;

            int bestIdx = -1;
            double bestDist = double.MaxValue;
            for (int i = 0; i < _monitorTileRestRects.Count; i++)
            {
                if (i == _draggingMonitorIdx) continue;
                var r = _monitorTileRestRects[i];
                double cx = r.Left + r.Width / 2.0;
                double cy = r.Top + r.Height / 2.0;
                double dist = Math.Sqrt((dragCenterX - cx) * (dragCenterX - cx) + (dragCenterY - cy) * (dragCenterY - cy));
                double hitThreshold = Math.Max(r.Width, r.Height) * 0.85;
                if (dist < hitThreshold && dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                }
            }

            if (bestIdx != _hoverSwapMonitorIdx)
            {
                _hoverSwapMonitorIdx = bestIdx;
                for (int i = 0; i < _monitorTiles.Count; i++)
                {
                    if (i == _draggingMonitorIdx) continue;
                    bool isTarget = (i == _hoverSwapMonitorIdx);
                    var m = _lastRenderedMonitors[i];
                    bool activeInMode = _config.MonitorMode != MultiMonitorMode.PrimaryOnly || m.IsPrimary || _lastRenderedMonitors.Length == 1;
                    _monitorTiles[i].BorderBrush = isTarget ? ShadcnUi.Success : (activeInMode ? ShadcnUi.Accent : ShadcnUi.Border);
                    _monitorTiles[i].BorderThickness = new Thickness(isTarget ? 2.5 : (activeInMode ? 1.5 : 1));
                }

                if (_topologyDragHint != null)
                {
                    if (_hoverSwapMonitorIdx >= 0)
                    {
                        _topologyDragHint.Foreground = ShadcnUi.Success;
                        _topologyDragHint.Text = string.Format("Release to swap Display {0} ↔ Display {1}",
                            _draggingMonitorIdx + 1, _hoverSwapMonitorIdx + 1);
                    }
                    else
                    {
                        _topologyDragHint.Foreground = ShadcnUi.TextSecondary;
                        _topologyDragHint.Text = string.Format("Dragging Display {0} — drop onto another display to swap.",
                            _draggingMonitorIdx + 1);
                    }
                }
            }
        }

        private void OnMonitorTileMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_draggingMonitorIdx < 0 || _draggingMonitorIdx >= _monitorTiles.Count) return;
            var tile = _monitorTiles[_draggingMonitorIdx];
            if (tile.IsMouseCaptured) tile.ReleaseMouseCapture();

            int fromIdx = _draggingMonitorIdx;
            int toIdx = _hoverSwapMonitorIdx;
            bool moved = _hasMovedDuringDrag;

            _draggingMonitorIdx = -1;
            _hoverSwapMonitorIdx = -1;
            _hasMovedDuringDrag = false;
            tile.Opacity = 1.0;

            if (moved && toIdx >= 0 && toIdx != fromIdx &&
                fromIdx < _lastRenderedMonitors.Length && toIdx < _lastRenderedMonitors.Length)
            {
                var order = _lastRenderedMonitors.Select(m => m.DeviceName).ToList();
                string tmpDev = order[fromIdx];
                order[fromIdx] = order[toIdx];
                order[toIdx] = tmpDev;
                _config.MonitorOrder = order;

                // Keep each physical display's orientation paired with it after swapping slots
                var oFrom = _config.GetOrientation(fromIdx);
                var oTo = _config.GetOrientation(toIdx);
                _config.SetOrientation(fromIdx, oTo);
                _config.SetOrientation(toIdx, oFrom);

                UpdateMonitorControlsState();
                if (_topologyDragHint != null)
                {
                    _topologyDragHint.Foreground = ShadcnUi.Success;
                    _topologyDragHint.Text = string.Format("Swapped Display {0} ↔ Display {1}. Click Identify to verify on screens.",
                        fromIdx + 1, toIdx + 1);
                }
                if (_onSettingsChanged != null) _onSettingsChanged();
            }
            else
            {
                LayoutMonitorTopologyTiles();
                if (_topologyDragHint != null)
                {
                    _topologyDragHint.Foreground = ShadcnUi.TextMuted;
                    _topologyDragHint.Text = "Drag any display tile onto another to swap positions (e.g. 1 ↔ 3 or 4 ↔ 1), or click Identify.";
                }
            }
            e.Handled = true;
        }

        private void IdentifyMonitors()
        {
            CloseIdentifyOverlays();

            var monitors = Win32Interop.GetActiveMonitors(AppConfig.MaxMonitors, _config.MonitorOrder);
            for (int i = 0; i < monitors.Length; i++)
            {
                var m = monitors[i];
                int displayNum = m.Index + 1;
                var overlay = new Window
                {
                    Title = "LiteWall_Identify_" + displayNum,
                    Width = 220,
                    Height = 152,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Topmost = true,
                    Background = ShadcnUi.Card,
                    Foreground = ShadcnUi.TextPrimary,
                    FontFamily = FontFamily
                };

                var card = new Border
                {
                    Background = ShadcnUi.Hex("#E810121A"),
                    BorderBrush = ShadcnUi.ResolveBrush(ShadcnUi.Accent),
                    BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(16, 12, 16, 12)
                };
                var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                st.Children.Add(new TextBlock
                {
                    Text = displayNum.ToString(CultureInfo.InvariantCulture),
                    FontSize = 64,
                    FontWeight = FontWeights.Bold,
                    Foreground = ShadcnUi.TextPrimary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    LineHeight = 68
                });
                st.Children.Add(new TextBlock
                {
                    Text = "Display " + displayNum + (m.IsPrimary ? " • Primary" : ""),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ShadcnUi.ResolveBrush(ShadcnUi.Accent),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                st.Children.Add(new TextBlock
                {
                    Text = m.Bounds.Width + "×" + m.Bounds.Height,
                    FontSize = 11,
                    Foreground = ShadcnUi.TextSecondary,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                card.Child = st;
                overlay.Content = card;

                var targetBounds = m.Bounds;
                overlay.SourceInitialized += (s, ev) =>
                {
                    IntPtr hwnd = new WindowInteropHelper(overlay).Handle;
                    int pxW = 220;
                    int pxH = 152;
                    int pxX = targetBounds.Left + 44;
                    int pxY = targetBounds.Bottom - pxH - 44;
                    Win32Interop.PositionTopmostOverlay(hwnd, pxX, pxY, pxW, pxH);
                };

                _identifyOverlays.Add(overlay);
                overlay.Show();
            }

            _identifyTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3.0)
            };
            _identifyTimer.Tick += (s, e) => CloseIdentifyOverlays();
            _identifyTimer.Start();
        }

        private void CloseIdentifyOverlays()
        {
            if (_identifyTimer != null)
            {
                _identifyTimer.Stop();
                _identifyTimer = null;
            }
            for (int i = 0; i < _identifyOverlays.Count; i++)
            {
                try { _identifyOverlays[i].Close(); } catch { }
            }
            _identifyOverlays.Clear();
        }

        protected override void OnClosed(EventArgs e)
        {
            try { SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged; } catch { }
            CloseIdentifyOverlays();
            base.OnClosed(e);
        }

        private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() => ApplyGlassmorphismVisuals(_config.EnableGlassmorphism)));
        }

        private void ApplySelectedWallpaper()
        {
            if (_selectedItem == null || !File.Exists(_selectedItem.FilePath)) return;
            if (_onVideoSelected != null) _onVideoSelected(_selectedItem.FilePath);
            SyncFromConfig();
        }

        private void RemoveSelectedFromLibrary()
        {
            if (_selectedItem == null) return;
            string removed = _selectedItem.FilePath;
            _library.Remove(_selectedItem);
            LibraryManager.Save(_library);
            _thumbCache.Remove(removed);
            _selectedItem = _library.FirstOrDefault();
            RebuildGalleryCards();
            UpdateInspector();
        }

        private void ToggleSelectedFavorite()
        {
            if (_selectedItem == null) return;
            _selectedItem.IsFavorite = !_selectedItem.IsFavorite;
            LibraryManager.Save(_library);
            RebuildGalleryCards();
            UpdateInspector();
        }

        private void OptimizeSelectedVideo()
        {
            if (_selectedItem == null || !File.Exists(_selectedItem.FilePath)) return;
            if (_onOptimizeRequested != null) _onOptimizeRequested(_selectedItem.FilePath);
        }

        private void OpenSelectedInExplorer()
        {
            if (_selectedItem == null || !File.Exists(_selectedItem.FilePath)) return;
            try { Process.Start("explorer.exe", "/select,\"" + _selectedItem.FilePath + "\""); } catch { }
        }

        private static void OpenAppDataFolder()
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteWall");
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", dir);
            }
            catch { }
        }

        private static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
        }

        private void BrowseAndAddVideos()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Add Video Wallpapers to LiteWall Library",
                Multiselect = true,
                Filter = "Video Files (*.mp4;*.wmv;*.mov;*.avi;*.mkv;*.m4v)|*.mp4;*.wmv;*.mov;*.avi;*.mkv;*.m4v|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true && dlg.FileNames != null && dlg.FileNames.Length > 0)
            {
                LibraryItem firstAdded = null;
                foreach (var file in dlg.FileNames)
                {
                    if (!IsSupportedVideo(file)) continue;
                    var item = LibraryManager.AddOrGet(_library, file);
                    if (firstAdded == null) firstAdded = item;
                }
                if (firstAdded != null)
                {
                    _selectedItem = firstAdded;
                    SwitchPage(NavPage.Library);
                    if (dlg.FileNames.Length == 1 || string.IsNullOrEmpty(_config.VideoPath))
                        ApplySelectedWallpaper();
                }
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Any(IsSupportedVideo))
                {
                    e.Effects = DragDropEffects.Copy;
                    e.Handled = true;
                    return;
                }
            }
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null)
                {
                    LibraryItem first = null;
                    foreach (var f in files.Where(IsSupportedVideo))
                    {
                        var added = LibraryManager.AddOrGet(_library, f);
                        if (first == null) first = added;
                    }
                    if (first != null)
                    {
                        _selectedItem = first;
                        SwitchPage(NavPage.Library);
                        ApplySelectedWallpaper();
                    }
                }
            }
        }

        private void OnAudioChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.IsMuted = _muteSwitch.IsChecked == true;
            SyncAudioControlsInternal();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnQuickAudioChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.IsMuted = _quickMuteSwitch.IsChecked == true;
            SyncAudioControlsInternal();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi) return;
            _config.Volume = _volumeSlider.Value / 100.0;
            SyncAudioControlsInternal();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnQuickVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi) return;
            _config.Volume = _quickVolumeSlider.Value / 100.0;
            SyncAudioControlsInternal();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void SyncAudioControlsInternal()
        {
            bool prev = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                double pct = Math.Round(_config.Volume * 100);
                _muteSwitch.IsChecked = _config.IsMuted;
                _quickMuteSwitch.IsChecked = _config.IsMuted;
                _volumeSlider.Value = pct;
                _quickVolumeSlider.Value = pct;
                _volumeSlider.IsEnabled = !_config.IsMuted;
                _quickVolumeSlider.IsEnabled = !_config.IsMuted;
                string txt = _config.IsMuted ? "Muted" : ((int)pct + "%");
                _volumeLabel.Text = txt;
                _quickVolumeLabel.Text = txt;
            }
            finally
            {
                _isUpdatingUi = prev;
            }
        }

        private void ToggleGlassmorphismFromTitleBar()
        {
            _config.EnableGlassmorphism = !_config.EnableGlassmorphism;
            _isUpdatingUi = true;
            try
            {
                _glassSwitch.IsChecked = _config.EnableGlassmorphism;
            }
            finally
            {
                _isUpdatingUi = false;
            }
            ApplyGlassmorphismVisuals(_config.EnableGlassmorphism);
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void ApplyGlassmorphismVisuals(bool enable)
        {
            try
            {
                ShadcnUi.ApplyThemeResources(enable);

                // Keep window root transparent so per-pixel alpha & rounded corners render cleanly
                Background = Brushes.Transparent;
                if (_glassNoiseLayer != null)
                {
                    _glassNoiseLayer.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
                }
                if (_glassSheenLayer != null)
                {
                    _glassSheenLayer.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
                }

                _outerBorder.Background = Brushes.Transparent;
                _outerBorder.SetResourceReference(Border.BorderBrushProperty, "SurfaceOuterBorder");
                if (_glassTintLayer != null)
                    _glassTintLayer.SetResourceReference(Border.BackgroundProperty, "SurfaceOuterBg");
                _titleBar.SetResourceReference(Border.BackgroundProperty, "SurfaceTitleBar");
                _titleBar.SetResourceReference(Border.BorderBrushProperty, "SurfaceDivider");
                _titleBar.BorderThickness = new Thickness(0, 0, 0, enable ? 0.75 : 1);
                _sidebarBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceSidebar");
                _sidebarBorder.SetResourceReference(Border.BorderBrushProperty, "SurfaceDivider");
                _sidebarBorder.BorderThickness = new Thickness(0, 0, enable ? 0.75 : 1, 0);
                if (_centerHost != null)
                {
                    _centerHost.SetResourceReference(Grid.BackgroundProperty, "SurfaceCenterBg");
                }
                if (_inspectorPanel != null)
                {
                    _inspectorPanel.SetResourceReference(Border.BackgroundProperty, "SurfaceSidebar");
                    _inspectorPanel.SetResourceReference(Border.BorderBrushProperty, "SurfaceDivider");
                    _inspectorPanel.BorderThickness = new Thickness(enable ? 0.75 : 1, 0, 0, 0);
                }

                if (_glassToggleBtn != null)
                {
                    if (enable)
                    {
                        ShadcnUi.BindBrush(_glassToggleBtn, Control.BackgroundProperty, ShadcnUi.AccentSoft);
                        ShadcnUi.BindBrush(_glassToggleBtn, Control.BorderBrushProperty, ShadcnUi.AccentBorder);
                        SetButtonContent(_glassToggleBtn, "Glass", "sparkles", ShadcnUi.Accent);
                    }
                    else
                    {
                        ShadcnUi.BindBrush(_glassToggleBtn, Control.BackgroundProperty, ShadcnUi.Elevated);
                        ShadcnUi.BindBrush(_glassToggleBtn, Control.BorderBrushProperty, ShadcnUi.Border);
                        SetButtonContent(_glassToggleBtn, "Solid", "sparkles", ShadcnUi.TextSecondary);
                    }
                }

                // Refresh active nav, gallery, monitors & inspector tones so Glass/Solid palette stays cohesive
                SwitchPage(_currentPage);
                RebuildGalleryCards();
                UpdateMonitorControlsState();
                UpdateInspector();
                RefreshDwmGlassRegion();
                RefreshGlassBackdrop();
            }
            catch { }
        }

        public void RefreshGlassBackdrop()
        {
            if (_liveBackdropLayer == null || _liveBackdropRect == null) return;

            if (!_config.EnableGlassmorphism)
            {
                _liveBackdropLayer.Visibility = Visibility.Collapsed;
                _liveBackdropRect.Fill = null;
                return;
            }

            // When Windows Transparency Effects are ON, native DWM Acrylic/BlurBehind blurs EVERYTHING
            // (other windows + live wallpaper) natively on GPU, so no extra VisualBrush layer is needed.
            if (Win32Interop.IsWindowsTransparencyEnabled())
            {
                _liveBackdropLayer.Visibility = Visibility.Collapsed;
                _liveBackdropRect.Fill = null;
                return;
            }

            // When Windows Transparency Effects are OFF, check if another app/tab is directly behind LiteWall.
            // If another app is behind us, hide the wallpaper blur layer so the ACTUAL window behind LiteWall
            // shows through adaptively instead of falsely showing the desktop wallpaper over another app.
            try
            {
                IntPtr selfHwnd = new WindowInteropHelper(this).Handle;
                if (selfHwnd != IntPtr.Zero && Win32Interop.IsAppWindowBehind(selfHwnd))
                {
                    _liveBackdropLayer.Visibility = Visibility.Collapsed;
                    return;
                }

                double scaleX = 1.0, scaleY = 1.0;
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    scaleX = src.CompositionTarget.TransformToDevice.M11;
                    scaleY = src.CompositionTarget.TransformToDevice.M22;
                }

                double winW = ActualWidth > 0 ? ActualWidth : Width;
                double winH = ActualHeight > 0 ? ActualHeight : Height;
                double winL = WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Left : Left;
                double winT = WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Top : Top;

                double bleedPx = 64.0 * scaleX;
                double rectLeftPx = winL * scaleX - bleedPx;
                double rectTopPx = winT * scaleY - bleedPx;
                double rectWidthPx = winW * scaleX + bleedPx * 2.0;
                double rectHeightPx = winH * scaleY + bleedPx * 2.0;

                WallpaperWindow wall = _getWallpaperHost != null ? _getWallpaperHost() : null;
                if (wall != null && wall.VideoVisualRoot != null && wall.TargetBounds.Width > 0 && wall.TargetBounds.Height > 0)
                {
                    var tb = wall.TargetBounds;
                    double u = (rectLeftPx - tb.Left) / tb.Width;
                    double v = (rectTopPx - tb.Top) / tb.Height;
                    double uw = rectWidthPx / tb.Width;
                    double vh = rectHeightPx / tb.Height;

                    var vb = _liveBackdropRect.Fill as VisualBrush;
                    if (vb == null || !ReferenceEquals(vb.Visual, wall.VideoVisualRoot))
                    {
                        vb = new VisualBrush(wall.VideoVisualRoot)
                        {
                            Stretch = Stretch.Fill,
                            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                            TileMode = TileMode.None
                        };
                        RenderOptions.SetCachingHint(vb, CachingHint.Cache);
                        _liveBackdropRect.Fill = vb;
                    }
                    vb.Viewbox = new Rect(u, v, uw, vh);
                    _liveBackdropLayer.Visibility = Visibility.Visible;
                    return;
                }

                // Fallback to static Windows desktop wallpaper blurred with Gaussian BlurEffect
                string wallPath = Win32Interop.GetStaticDesktopWallpaperPath();
                if (!string.IsNullOrEmpty(wallPath))
                {
                    if (_staticWallCache == null || !string.Equals(_staticWallCachePath, wallPath, StringComparison.OrdinalIgnoreCase))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 640;
                        bmp.UriSource = new Uri(wallPath, UriKind.Absolute);
                        bmp.EndInit();
                        bmp.Freeze();
                        _staticWallCache = bmp;
                        _staticWallCachePath = wallPath;
                    }

                    var screen = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                    double u = (rectLeftPx - screen.Left) / Math.Max(1, screen.Width);
                    double v = (rectTopPx - screen.Top) / Math.Max(1, screen.Height);
                    double uw = rectWidthPx / Math.Max(1, screen.Width);
                    double vh = rectHeightPx / Math.Max(1, screen.Height);

                    var ib = _liveBackdropRect.Fill as ImageBrush;
                    if (ib == null || !ReferenceEquals(ib.ImageSource, _staticWallCache))
                    {
                        ib = new ImageBrush(_staticWallCache)
                        {
                            Stretch = Stretch.UniformToFill,
                            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox
                        };
                        _liveBackdropRect.Fill = ib;
                    }
                    ib.Viewbox = new Rect(u, v, uw, vh);
                    _liveBackdropLayer.Visibility = Visibility.Visible;
                    return;
                }

                _liveBackdropLayer.Visibility = Visibility.Collapsed;
            }
            catch
            {
                _liveBackdropLayer.Visibility = Visibility.Collapsed;
            }
        }

        private void RefreshDwmGlassRegion()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                int pxW = 0, pxH = 0, radiusPx = 0;
                if (_config.EnableGlassmorphism && WindowState != WindowState.Maximized && ActualWidth > 0 && ActualHeight > 0)
                {
                    double scaleX = 1.0, scaleY = 1.0;
                    var src = PresentationSource.FromVisual(this);
                    if (src != null && src.CompositionTarget != null)
                    {
                        scaleX = src.CompositionTarget.TransformToDevice.M11;
                        scaleY = src.CompositionTarget.TransformToDevice.M22;
                    }
                    pxW = (int)Math.Round(ActualWidth * scaleX);
                    pxH = (int)Math.Round(ActualHeight * scaleY);
                    radiusPx = (int)Math.Round(12.0 * scaleX);
                }
                Win32Interop.ApplyGlassmorphism(hwnd, _config.EnableGlassmorphism, pxW, pxH, radiusPx);
            }
            catch { }
        }

        private void OnSwitchOptionsChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.FreeVramOnPause = _freeVramSwitch.IsChecked == true;
            _config.PauseOnBattery = _batterySwitch.IsChecked == true;
            _config.StartWithWindows = _startupSwitch.IsChecked == true;
            bool nextGlass = _glassSwitch.IsChecked == true;
            if (nextGlass != _config.EnableGlassmorphism)
            {
                _config.EnableGlassmorphism = nextGlass;
                ApplyGlassmorphismVisuals(nextGlass);
            }
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        // ==================== UI COMPONENT HELPERS ====================

        private bool IsCurrentlyActive(string filePath)
        {
            return !string.IsNullOrEmpty(_config.VideoPath) &&
                   !string.IsNullOrEmpty(filePath) &&
                   string.Equals(_config.VideoPath, filePath, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSupportedVideo(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            return !string.IsNullOrEmpty(ext) && SupportedExts.Contains(ext.ToLowerInvariant());
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
                return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1024L * 1024L)
                return (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            return Math.Max(1, bytes / 1024L) + " KB";
        }

        private static TextBlock CreateSidebarSectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextMuted,
                Margin = new Thickness(8, 2, 0, 6)
            };
        }

        private static Button CreateSidebarNavButton(string lucideIcon, string label, out TextBlock badgeText)
        {
            var g = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ico = (FrameworkElement)LucideIcons.Create(lucideIcon, 16, ShadcnUi.TextSecondary);
            ico.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(ico, 0);
            g.Children.Add(ico);

            var tb = new TextBlock
            {
                Text = label,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

            badgeText = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = ShadcnUi.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(badgeText, 2);
            g.Children.Add(badgeText);

            var btn = new Button
            {
                Content = g,
                Tag = new object[] { lucideIcon, tb },
                Height = 36,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 0, 10, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 3)
            };
            btn.Template = ShadcnUi.BuildButtonTemplate(8, ShadcnUi.Elevated);
            return btn;
        }

        private static void SetSidebarNavActive(Button btn, bool active)
        {
            if (active)
                ShadcnUi.BindBrush(btn, Control.BackgroundProperty, ShadcnUi.AccentSoft);
            else
                btn.Background = Brushes.Transparent;

            var g = btn.Content as Grid;
            var tag = btn.Tag as object[];
            if (g != null && tag != null && tag.Length == 2)
            {
                string iconName = (string)tag[0];
                var tb = (TextBlock)tag[1];
                ShadcnUi.BindBrush(tb, TextBlock.ForegroundProperty, active ? ShadcnUi.TextPrimary : ShadcnUi.TextSecondary);
                tb.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;

                if (g.Children.Count > 0)
                {
                    var iconBrush = ShadcnUi.ResolveBrush(active ? ShadcnUi.Accent : ShadcnUi.TextSecondary);
                    var newIcon = (FrameworkElement)LucideIcons.Create(iconName, 16, iconBrush);
                    newIcon.Margin = new Thickness(0, 0, 10, 0);
                    Grid.SetColumn(newIcon, 0);
                    g.Children.RemoveAt(0);
                    g.Children.Insert(0, newIcon);
                }
            }
        }

        private static Button CreateTitleBarIconBtn(string lucideIcon, Brush hoverBg, string tooltip)
        {
            var btn = new Button
            {
                Content = LucideIcons.Create(lucideIcon, 13, ShadcnUi.TextSecondary, false, 1.8),
                Width = 34,
                Height = 28,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Margin = new Thickness(2, 0, 0, 0)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
            btn.Template = ShadcnUi.BuildButtonTemplate(6, hoverBg);
            return btn;
        }

        private static void SetButtonContent(Button btn, string text, string lucideIcon, Brush fg)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (!string.IsNullOrEmpty(lucideIcon))
            {
                var ico = (FrameworkElement)LucideIcons.Create(lucideIcon, 14.5, ShadcnUi.ResolveBrush(fg));
                ico.Margin = new Thickness(0, 0, 7, 0);
                stack.Children.Add(ico);
            }
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            ShadcnUi.BindBrush(tb, TextBlock.ForegroundProperty, fg);
            stack.Children.Add(tb);
            btn.Content = stack;
        }

        private static StackPanel CreateCardHeading(string title, string subtitle)
        {
            var st = new StackPanel();
            st.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary
            });
            if (!string.IsNullOrEmpty(subtitle))
            {
                st.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11.5,
                    Foreground = ShadcnUi.TextSecondary,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            return st;
        }

        private static TextBlock CreateFieldLabel(string text, double topMargin)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextPrimary,
                Margin = new Thickness(0, topMargin, 0, 6)
            };
        }

        private static Border CreateDivider(double topMargin)
        {
            var d = new Border
            {
                Height = 0.75,
                SnapsToDevicePixels = true,
                Margin = new Thickness(0, topMargin, 0, 0)
            };
            d.SetResourceReference(Border.BackgroundProperty, "SurfaceDivider");
            return d;
        }

        private static Border CreateMenuDivider(double topMargin, double bottomMargin)
        {
            var d = new Border
            {
                Height = 0.75,
                SnapsToDevicePixels = true,
                Margin = new Thickness(6, topMargin, 6, bottomMargin)
            };
            d.SetResourceReference(Border.BackgroundProperty, "SurfaceDivider");
            return d;
        }

        private static Grid CreateSwitchRow(string title, string subtitle, CheckBox sw, double topMargin = 0)
        {
            var g = new Grid { Margin = new Thickness(0, topMargin, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var st = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            st.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = ShadcnUi.TextPrimary
            });
            if (!string.IsNullOrEmpty(subtitle))
            {
                st.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    FontSize = 11,
                    Foreground = ShadcnUi.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }
            Grid.SetColumn(st, 0);
            g.Children.Add(st);

            Grid.SetColumn(sw, 1);
            g.Children.Add(sw);
            return g;
        }

        private static TextBlock CreateMetaCell(Grid grid, int row, int col, string lucideIcon, string text)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, row == 0 ? 0 : 8, 6, 0)
            };
            var ico = (FrameworkElement)LucideIcons.Create(lucideIcon, 13, ShadcnUi.ResolveBrush(ShadcnUi.Accent));
            ico.Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(ico);

            var tb = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(tb);
            Grid.SetRow(sp, row);
            Grid.SetColumn(sp, col);
            grid.Children.Add(sp);
            return tb;
        }

        private static TextBox CreateDarkTextBox(string placeholder)
        {
            return new TextBox
            {
                Height = 34,
                Background = ShadcnUi.Elevated,
                Foreground = ShadcnUi.TextPrimary,
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                CaretBrush = ShadcnUi.Accent,
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 12.5,
                ToolTip = placeholder
            };
        }

        private static BitmapSource TryLoadPurpleAppIcon()
        {
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                {
                    if (ico != null)
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                }
            }
            catch { }
            return null;
        }
    }

    public class OptimizeProgressDialog : Window
    {
        private readonly TextBlock _percentText;
        private readonly TextBlock _statusText;
        private readonly Border _barTrack;
        private readonly Border _barFill;
        private double _currentPercent = 0.0;
        private bool _allowClose = false;

        public OptimizeProgressDialog(Window owner, string fileName, string targetLabel)
        {
            Title = "Optimizing Video";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Background = Brushes.Transparent;
            Foreground = ShadcnUi.TextPrimary;
            FontFamily = ShadcnUi.GetAppFontFamily();

            if (owner != null && owner.IsVisible)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            var outer = new Border
            {
                Background = ShadcnUi.Hex("#DB0B0D14"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(20)
            };
            ShadcnUi.BindBrush(outer, Border.BorderBrushProperty, ShadcnUi.BorderHover);

            var root = new StackPanel();

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBadge = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = LucideIcons.Create("zap", 16, ShadcnUi.ResolveBrush(ShadcnUi.Accent))
            };
            ShadcnUi.BindBrush(iconBadge, Border.BackgroundProperty, ShadcnUi.AccentSoft);
            ShadcnUi.BindBrush(iconBadge, Border.BorderBrushProperty, ShadcnUi.AccentBorder);
            Grid.SetColumn(iconBadge, 0);
            header.Children.Add(iconBadge);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = "Optimizing to " + targetLabel + "...",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = ShadcnUi.TextPrimary
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = fileName ?? "Video",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 10, 0)
            });
            Grid.SetColumn(titleStack, 1);
            header.Children.Add(titleStack);

            _percentText = new TextBlock
            {
                Text = "0%",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            ShadcnUi.BindBrush(_percentText, TextBlock.ForegroundProperty, ShadcnUi.Accent);
            Grid.SetColumn(_percentText, 2);
            header.Children.Add(_percentText);

            root.Children.Add(header);

            _barTrack = new Border
            {
                Height = 10,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 16, 0, 10),
                ClipToBounds = true
            };
            ShadcnUi.BindBrush(_barTrack, Border.BackgroundProperty, ShadcnUi.Elevated);
            ShadcnUi.BindBrush(_barTrack, Border.BorderBrushProperty, ShadcnUi.Border);

            _barFill = new Border
            {
                Width = 0,
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(4)
            };
            ShadcnUi.BindBrush(_barFill, Border.BackgroundProperty, ShadcnUi.Accent);
            _barTrack.Child = _barFill;
            _barTrack.SizeChanged += (s, e) => RefreshBarWidth();
            root.Children.Add(_barTrack);

            _statusText = new TextBlock
            {
                Text = "Preparing FFmpeg encoder...",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            root.Children.Add(_statusText);

            outer.Child = root;
            Content = outer;
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        private void RefreshBarWidth()
        {
            double trackW = Math.Max(0.0, _barTrack.ActualWidth - 2.0);
            _barFill.Width = trackW * (_currentPercent / 100.0);
        }

        public void UpdateProgress(double percent, string statusText = null)
        {
            _currentPercent = Math.Max(0.0, Math.Min(100.0, percent));
            _percentText.Text = ((int)Math.Round(_currentPercent)).ToString(CultureInfo.InvariantCulture) + "%";
            RefreshBarWidth();
            if (!string.IsNullOrEmpty(statusText))
            {
                _statusText.Text = statusText;
            }
        }

        public void CompleteAndAutoClose(string doneMessage = null, int delayMs = 600)
        {
            _currentPercent = 100.0;
            _percentText.Text = "100%";
            _percentText.Foreground = ShadcnUi.Success;
            _barFill.Background = ShadcnUi.Success;
            RefreshBarWidth();
            _statusText.Text = string.IsNullOrEmpty(doneMessage) ? "Optimization complete!" : doneMessage;
            _statusText.Foreground = ShadcnUi.Success;

            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(Math.Max(200, delayMs))
            };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                ForceClose();
            };
            timer.Start();
        }

        public void ForceClose()
        {
            _allowClose = true;
            try { Close(); } catch { }
        }
    }
}
