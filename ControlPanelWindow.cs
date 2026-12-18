using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

        private static readonly string[] CardFooterTints =
        {
            "#182233", "#2A181E", "#1A2338", "#1C242B", "#2B1924",
            "#16282E", "#211C33", "#1A2B24", "#292018", "#1A2536"
        };

        private enum NavPage
        {
            Library,
            Favorites,
            Monitors,
            Settings
        }

        private readonly AppConfig _config;
        private readonly List<LibraryItem> _library;
        private readonly Action<string> _onVideoSelected;
        private readonly Action _onSettingsChanged;
        private readonly Action _onToggleManualPause;
        private readonly Action<string> _onOptimizeRequested;
        private readonly Action _onUninstallRequested;
        private readonly Action _onExitRequested;

        private readonly Dictionary<string, BitmapSource> _thumbCache =
            new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);

        private NavPage _currentPage = NavPage.Library;
        private LibraryItem _selectedItem;
        private string _searchQuery = "";
        private bool _isUpdatingUi = false;
        private bool _isOptimizeBusy = false;
        private bool _optionsExpanded = false;

        // Top / Status elements
        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusText;
        private readonly Ellipse _railStatusDot;

        // Left Nav buttons
        private readonly Button _navFavoritesBtn;
        private readonly Button _navLibraryBtn;
        private readonly Button _navAddBtn;
        private readonly Button _navMonitorsBtn;
        private readonly Button _navSettingsBtn;
        private readonly Button _railPauseBtn;
        private readonly TextBlock _railPauseIcon;

        // Center page containers
        private readonly Grid _galleryPage;
        private readonly ScrollViewer _monitorsPage;
        private readonly ScrollViewer _settingsPage;

        // Gallery elements
        private readonly TextBlock _galleryTitleText;
        private readonly TextBlock _galleryCountText;
        private readonly TextBox _searchBox;
        private readonly WrapPanel _cardGrid;
        private readonly Border _emptyStateCard;

        // Right Inspector elements
        private readonly Border _inspectorPanel;
        private readonly Border _inspectorImageSurface;
        private readonly TextBlock _inspectorPlaceholderIcon;
        private readonly TextBlock _inspectorTitle;
        private readonly TextBlock _inspectorSubtitle;
        private readonly Button _setWallpaperBtn;
        private readonly TextBlock _setWallpaperLabel;
        private readonly Button _deleteBtn;
        private readonly Button _favBtn;
        private readonly TextBlock _favBtnIcon;
        private readonly Button _optimizeCircleBtn;
        private readonly TextBlock _inspectorDesc;
        private readonly StackPanel _inspectorTagsPanel;
        private readonly TextBlock _metaStatusText;
        private readonly TextBlock _metaSizeText;
        private readonly TextBlock _metaFormatText;
        private readonly TextBlock _metaDateText;
        private readonly StackPanel _quickOptionsBody;
        private readonly TextBlock _quickOptionsChevron;
        private readonly CheckBox _quickMuteCheck;
        private readonly Slider _quickVolumeSlider;
        private readonly TextBlock _quickVolumeLabel;

        // Monitors page elements
        private readonly StackPanel _monitorVisualStrip;
        private readonly ComboBox _monitorModeCombo;
        private readonly TextBlock _monitorHintText;
        private readonly TextBlock[] _monitorLabels = new TextBlock[AppConfig.MaxMonitors];
        private readonly ComboBox[] _monitorOrientCombos = new ComboBox[AppConfig.MaxMonitors];

        // Settings page elements
        private readonly ComboBox _autoPauseCombo;
        private readonly ComboBox _stretchCombo;
        private readonly CheckBox _muteCheck;
        private readonly Slider _volumeSlider;
        private readonly TextBlock _volumeLabel;
        private readonly CheckBox _freeVramCheck;
        private readonly CheckBox _batteryCheck;
        private readonly CheckBox _startupCheck;
        private readonly Button _settingsOptimizeBtn;

        public ControlPanelWindow(
            AppConfig config,
            List<LibraryItem> library,
            Action<string> onVideoSelected,
            Action onSettingsChanged,
            Action onToggleManualPause,
            Action<string> onOptimizeRequested,
            Action onUninstallRequested,
            Action onExitRequested)
        {
            _config = config;
            _library = library ?? new List<LibraryItem>();
            _onVideoSelected = onVideoSelected;
            _onSettingsChanged = onSettingsChanged;
            _onToggleManualPause = onToggleManualPause;
            _onOptimizeRequested = onOptimizeRequested;
            _onUninstallRequested = onUninstallRequested;
            _onExitRequested = onExitRequested;

            Title = "LiteWall — Live Wallpaper Studio";
            Width = Math.Min(1140, Math.Max(920, SystemParameters.WorkArea.Width - 60));
            Height = Math.Min(700, Math.Max(580, SystemParameters.WorkArea.Height - 60));
            MinWidth = 900;
            MinHeight = 560;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BrushFromHex("#141820");
            Foreground = BrushFromHex("#F1F5F9");
            FontFamily = new FontFamily("Segoe UI");
            AllowDrop = true;
            TrySetWindowIcon();

            // Native Windows snap/drag/resize on frameless dark window
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 38,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(12)
            });

            DragOver += OnDragOver;
            Drop += OnDrop;

            // Outer root container
            var outerBorder = new Border
            {
                Background = BrushFromHex("#151921"),
                BorderBrush = BrushFromHex("#252D3B"),
                BorderThickness = new Thickness(1)
            };

            var shellGrid = new Grid();
            shellGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) }); // Custom titlebar
            shellGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body

            // ==================== CUSTOM TITLEBAR ====================
            var titleBar = new Grid
            {
                Background = BrushFromHex("#151921"),
                Margin = new Thickness(14, 0, 8, 0)
            };
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brandStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var brandBadge = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#3B82F6"),
                    (Color)ColorConverter.ConvertFromString("#10B981"),
                    45),
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = "▶",
                    FontSize = 8,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(1, 0, 0, 0)
                }
            };
            brandStack.Children.Add(brandBadge);
            brandStack.Children.Add(new TextBlock
            {
                Text = "LiteWall",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#E2E8F0"),
                VerticalAlignment = VerticalAlignment.Center
            });
            brandStack.Children.Add(new TextBlock
            {
                Text = "v2.2",
                FontSize = 10.5,
                Foreground = BrushFromHex("#64748B"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 1, 0, 0)
            });
            Grid.SetColumn(brandStack, 0);
            titleBar.Children.Add(brandStack);

            // Live status pill in titlebar center-right
            var statusPill = new Border
            {
                Background = BrushFromHex("#1D2432"),
                BorderBrush = BrushFromHex("#2A3447"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 12, 0)
            };
            var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
            _statusDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = BrushFromHex("#64748B"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            _statusText = new TextBlock
            {
                Text = "Siap",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#CBD5E1"),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusRow.Children.Add(_statusDot);
            statusRow.Children.Add(_statusText);
            statusPill.Child = statusRow;
            Grid.SetColumn(statusPill, 1);
            titleBar.Children.Add(statusPill);

            // Window control buttons (Min, Max, Close to Tray)
            var winCtrlStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var minBtn = CreateTitleBarButton("─", "#242C3B", "Minimize");
            minBtn.Click += (s, e) => WindowState = WindowState.Minimized;
            var maxBtn = CreateTitleBarButton("□", "#242C3B", "Maximize / Restore");
            maxBtn.Click += (s, e) =>
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            var closeBtn = CreateTitleBarButton("✕", "#DC2626", "Tutup ke System Tray (Hemat RAM)");
            closeBtn.Click += (s, e) => Close();

            winCtrlStack.Children.Add(minBtn);
            winCtrlStack.Children.Add(maxBtn);
            winCtrlStack.Children.Add(closeBtn);
            Grid.SetColumn(winCtrlStack, 2);
            titleBar.Children.Add(winCtrlStack);

            Grid.SetRow(titleBar, 0);
            shellGrid.Children.Add(titleBar);

            // ==================== 3-COLUMN BODY ====================
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) }); // Left Nav Rail
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Center Canvas
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Right Inspector (collapsible)

            // -------------------- COLUMN 0: LEFT NAV RAIL --------------------
            var railGrid = new Grid
            {
                Background = BrushFromHex("#151921"),
                Margin = new Thickness(8, 4, 8, 12)
            };
            railGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            railGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            railGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var navStack = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };

            _navFavoritesBtn = CreateNavRailButton("★", "Favorites");
            _navFavoritesBtn.Click += (s, e) => SwitchPage(NavPage.Favorites);

            _navLibraryBtn = CreateNavRailButton("▦", "Library");
            _navLibraryBtn.Click += (s, e) => SwitchPage(NavPage.Library);

            _navAddBtn = CreateNavRailButton("＋", "Tambah");
            _navAddBtn.ToolTip = "Tambah 1 atau beberapa video ke Library";
            _navAddBtn.Click += (s, e) => BrowseAndAddVideos();

            _navMonitorsBtn = CreateNavRailButton("▭", "Monitor");
            _navMonitorsBtn.Click += (s, e) => SwitchPage(NavPage.Monitors);

            _navSettingsBtn = CreateNavRailButton("⚙", "Settings");
            _navSettingsBtn.Click += (s, e) => SwitchPage(NavPage.Settings);

            navStack.Children.Add(_navFavoritesBtn);
            navStack.Children.Add(_navLibraryBtn);
            navStack.Children.Add(_navAddBtn);
            navStack.Children.Add(_navMonitorsBtn);
            navStack.Children.Add(_navSettingsBtn);

            Grid.SetRow(navStack, 0);
            railGrid.Children.Add(navStack);

            // Bottom docked action pill (like the reference screenshot)
            var bottomPill = new Border
            {
                Background = BrushFromHex("#10141B"),
                BorderBrush = BrushFromHex("#232B3A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(4, 6, 4, 6),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var bottomStack = new StackPanel();

            _railStatusDot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = BrushFromHex("#22C55E"),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 6),
                ToolTip = "Status Wallpaper"
            };
            bottomStack.Children.Add(_railStatusDot);

            _railPauseBtn = CreateCompactIconButton("⏸", out _railPauseIcon, "Pause / Resume Wallpaper");
            _railPauseBtn.Click += (s, e) => { if (_onToggleManualPause != null) _onToggleManualPause(); };

            TextBlock dummy1;
            var railTrayBtn = CreateCompactIconButton("↓", out dummy1, "Tutup ke Tray (Hemat RAM)");
            railTrayBtn.Click += (s, e) => Close();

            TextBlock dummy2;
            var railExitBtn = CreateCompactIconButton("✕", out dummy2, "Keluar LiteWall");
            railExitBtn.Foreground = BrushFromHex("#FCA5A5");
            railExitBtn.Click += (s, e) => { if (_onExitRequested != null) _onExitRequested(); };

            bottomStack.Children.Add(_railPauseBtn);
            bottomStack.Children.Add(railTrayBtn);
            bottomStack.Children.Add(railExitBtn);
            bottomPill.Child = bottomStack;

            Grid.SetRow(bottomPill, 2);
            railGrid.Children.Add(bottomPill);

            Grid.SetColumn(railGrid, 0);
            bodyGrid.Children.Add(railGrid);

            // -------------------- COLUMN 1: CENTER CONTENT --------------------
            var centerContainer = new Border
            {
                Background = BrushFromHex("#0D1017"),
                BorderBrush = BrushFromHex("#1F2633"),
                BorderThickness = new Thickness(1, 1, 1, 0),
                CornerRadius = new CornerRadius(14, 14, 0, 0),
                ClipToBounds = true
            };
            var centerHost = new Grid();

            // --- PAGE A: GALLERY (Library & Favorites) ---
            _galleryPage = new Grid { Margin = new Thickness(18, 16, 14, 10) };
            _galleryPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _galleryPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var galleryHeader = new Grid { Margin = new Thickness(0, 0, 4, 14) };
            galleryHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            galleryHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            galleryHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var headerTitleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            _galleryTitleText = new TextBlock
            {
                Text = "Library",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            };
            _galleryCountText = new TextBlock
            {
                Text = "0 video",
                FontSize = 12,
                Foreground = BrushFromHex("#64748B"),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(10, 0, 0, 3)
            };
            headerTitleStack.Children.Add(_galleryTitleText);
            headerTitleStack.Children.Add(_galleryCountText);
            Grid.SetColumn(headerTitleStack, 0);
            galleryHeader.Children.Add(headerTitleStack);

            // Search box
            var searchBorder = new Border
            {
                Background = BrushFromHex("#161B25"),
                BorderBrush = BrushFromHex("#252E3F"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Width = 210,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(10, 0, 10, 0),
                Padding = new Thickness(10, 0, 10, 0)
            };
            var searchInner = new Grid();
            searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchInner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchInner.Children.Add(new TextBlock
            {
                Text = "🔍",
                FontSize = 11,
                Foreground = BrushFromHex("#64748B"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = BrushFromHex("#E2E8F0"),
                CaretBrush = BrushFromHex("#93C5FD"),
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += (s, e) =>
            {
                _searchQuery = (_searchBox.Text ?? "").Trim();
                RebuildGalleryCards();
            };
            Grid.SetColumn(_searchBox, 1);
            searchInner.Children.Add(_searchBox);
            searchBorder.Child = searchInner;
            Grid.SetColumn(searchBorder, 1);
            galleryHeader.Children.Add(searchBorder);

            var addVideoPill = CreatePillButton("＋ Tambah Video", "#93C5FD", "#0F172A", "#BFDBFE");
            addVideoPill.Height = 32;
            addVideoPill.Padding = new Thickness(14, 0, 14, 0);
            addVideoPill.Click += (s, e) => BrowseAndAddVideos();
            Grid.SetColumn(addVideoPill, 2);
            galleryHeader.Children.Add(addVideoPill);

            Grid.SetRow(galleryHeader, 0);
            _galleryPage.Children.Add(galleryHeader);

            var galleryBodyGrid = new Grid();
            _cardGrid = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 4, 16)
            };
            var cardScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _cardGrid
            };
            galleryBodyGrid.Children.Add(cardScroll);

            // Empty state dropzone
            _emptyStateCard = new Border
            {
                Background = BrushFromHex("#131823"),
                BorderBrush = BrushFromHex("#263246"),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(28),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            var emptyStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            emptyStack.Children.Add(new TextBlock
            {
                Text = "🎬",
                FontSize = 36,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            });
            emptyStack.Children.Add(new TextBlock
            {
                Text = "Belum ada video wallpaper",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            emptyStack.Children.Add(new TextBlock
            {
                Text = "Tarik & lepas file .mp4 / .wmv / .mov ke jendela ini,\natau klik tombol di bawah untuk menambah ke Library.",
                FontSize = 12,
                Foreground = BrushFromHex("#94A3B8"),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 6, 0, 16)
            });
            var emptyAddBtn = CreatePillButton("＋ Pilih Video dari Komputer", "#93C5FD", "#0F172A", "#BFDBFE");
            emptyAddBtn.Height = 36;
            emptyAddBtn.Padding = new Thickness(18, 0, 18, 0);
            emptyAddBtn.HorizontalAlignment = HorizontalAlignment.Center;
            emptyAddBtn.Click += (s, e) => BrowseAndAddVideos();
            emptyStack.Children.Add(emptyAddBtn);
            _emptyStateCard.Child = emptyStack;
            galleryBodyGrid.Children.Add(_emptyStateCard);

            Grid.SetRow(galleryBodyGrid, 1);
            _galleryPage.Children.Add(galleryBodyGrid);
            centerHost.Children.Add(_galleryPage);

            // --- PAGE B: MONITORS (Multi-Monitor & Portrait/Landscape) ---
            _monitorsPage = BuildMonitorsPage(
                out _monitorVisualStrip,
                out _monitorModeCombo,
                out _monitorHintText);
            _monitorsPage.Visibility = Visibility.Collapsed;
            centerHost.Children.Add(_monitorsPage);

            // --- PAGE C: SETTINGS ---
            _settingsPage = BuildSettingsPage(
                out _autoPauseCombo,
                out _stretchCombo,
                out _muteCheck,
                out _volumeSlider,
                out _volumeLabel,
                out _freeVramCheck,
                out _batteryCheck,
                out _startupCheck,
                out _settingsOptimizeBtn);
            _settingsPage.Visibility = Visibility.Collapsed;
            centerHost.Children.Add(_settingsPage);

            centerContainer.Child = centerHost;
            Grid.SetColumn(centerContainer, 1);
            bodyGrid.Children.Add(centerContainer);

            // -------------------- COLUMN 2: RIGHT INSPECTOR PANEL --------------------
            _inspectorPanel = new Border
            {
                Width = 308,
                Background = BrushFromHex("#151921"),
                Padding = new Thickness(16, 14, 16, 14)
            };
            var inspScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var inspStack = new StackPanel();

            // Large rounded preview
            var previewBorder = new Border
            {
                Height = 205,
                CornerRadius = new CornerRadius(14),
                Background = BrushFromHex("#0E131D"),
                BorderBrush = BrushFromHex("#242E40"),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 14)
            };
            var previewGrid = new Grid();
            _inspectorPlaceholderIcon = new TextBlock
            {
                Text = "🎞",
                FontSize = 34,
                Foreground = BrushFromHex("#3B4A63"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            previewGrid.Children.Add(_inspectorPlaceholderIcon);

            _inspectorImageSurface = new Border
            {
                CornerRadius = new CornerRadius(13),
                Background = Brushes.Transparent
            };
            previewGrid.Children.Add(_inspectorImageSurface);

            // Bottom-right circular "Open file location" button (mirrors magnifying glass in screenshot)
            var openFolderBtn = CreateCircleButton("📂", "#D8E8FA", "#0F172A", "#FFFFFF", 30);
            openFolderBtn.HorizontalAlignment = HorizontalAlignment.Right;
            openFolderBtn.VerticalAlignment = VerticalAlignment.Bottom;
            openFolderBtn.Margin = new Thickness(0, 0, 10, 10);
            openFolderBtn.ToolTip = "Buka lokasi file di Explorer";
            openFolderBtn.Click += (s, e) => OpenSelectedInExplorer();
            previewGrid.Children.Add(openFolderBtn);

            previewBorder.Child = previewGrid;
            inspStack.Children.Add(previewBorder);

            // Title + Subtitle
            _inspectorTitle = new TextBlock
            {
                Text = "Pilih Wallpaper",
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            inspStack.Children.Add(_inspectorTitle);

            _inspectorSubtitle = new TextBlock
            {
                Text = "Belum ada video dipilih",
                FontSize = 11.5,
                Foreground = BrushFromHex("#94A3B8"),
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 14)
            };
            inspStack.Children.Add(_inspectorSubtitle);

            // Action Row: [ Set ] (Delete) (Star) (Optimize)
            var actionRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            };

            _setWallpaperLabel = new TextBlock
            {
                Text = "🖼  Set",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#0F172A"),
                VerticalAlignment = VerticalAlignment.Center
            };
            _setWallpaperBtn = CreatePillButtonContent(_setWallpaperLabel, "#93C5FD", "#BFDBFE");
            _setWallpaperBtn.Width = 134;
            _setWallpaperBtn.Height = 36;
            _setWallpaperBtn.Margin = new Thickness(0, 0, 8, 0);
            _setWallpaperBtn.Click += (s, e) => ApplySelectedWallpaper();

            _deleteBtn = CreateCircleButton("🗑", "#FCA5A5", "#7F1D1D", "#FECACA", 36);
            _deleteBtn.Margin = new Thickness(0, 0, 8, 0);
            _deleteBtn.ToolTip = "Hapus dari Library (file asli tetap aman)";
            _deleteBtn.Click += (s, e) => RemoveSelectedFromLibrary();

            _favBtn = CreateCircleButton("☆", "#93C5FD", "#0F172A", "#BFDBFE", 36, out _favBtnIcon);
            _favBtn.Margin = new Thickness(0, 0, 8, 0);
            _favBtn.ToolTip = "Tandai sebagai Favorit";
            _favBtn.Click += (s, e) => ToggleSelectedFavorite();

            _optimizeCircleBtn = CreateCircleButton("⚡", "#93C5FD", "#0F172A", "#BFDBFE", 36);
            _optimizeCircleBtn.ToolTip = "Optimalkan ke resolusi layar 30fps (hemat GPU/VRAM, butuh FFmpeg)";
            _optimizeCircleBtn.Click += (s, e) => OptimizeSelectedVideo();

            actionRow.Children.Add(_setWallpaperBtn);
            actionRow.Children.Add(_deleteBtn);
            actionRow.Children.Add(_favBtn);
            actionRow.Children.Add(_optimizeCircleBtn);
            inspStack.Children.Add(actionRow);

            // Description line
            _inspectorDesc = new TextBlock
            {
                Text = "Klik Set untuk memasang video ini sebagai live wallpaper desktop.",
                FontSize = 11.5,
                Foreground = BrushFromHex("#94A3B8"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 0, 4, 14)
            };
            inspStack.Children.Add(_inspectorDesc);

            // Metadata Info Card (slate-blue card matching screenshot)
            var metaCard = new Border
            {
                Background = BrushFromHex("#1A2D46"),
                BorderBrush = BrushFromHex("#284366"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var metaStack = new StackPanel();

            _inspectorTagsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 10)
            };
            metaStack.Children.Add(_inspectorTagsPanel);

            metaStack.Children.Add(new Border
            {
                Height = 1,
                Background = BrushFromHex("#2A4466"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            var metaGrid = new Grid();
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _metaStatusText = CreateMetaItem(metaGrid, 0, 0, "★", "Siap");
            _metaSizeText = CreateMetaItem(metaGrid, 0, 1, "💾", "—");
            _metaFormatText = CreateMetaItem(metaGrid, 1, 0, "🎞", "Video");
            _metaDateText = CreateMetaItem(metaGrid, 1, 1, "📅", "—");

            metaStack.Children.Add(metaGrid);
            metaCard.Child = metaStack;
            inspStack.Children.Add(metaCard);

            // Bottom "Options" expandable card (matches screenshot's "Options" bar)
            var optionsCard = new Border
            {
                Background = BrushFromHex("#10141C"),
                BorderBrush = BrushFromHex("#242D3E"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9)
            };
            var optionsRoot = new StackPanel();

            var optionsHeaderGrid = new Grid { Cursor = Cursors.Hand };
            optionsHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            optionsHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            optionsHeaderGrid.Children.Add(new TextBlock
            {
                Text = "Options",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#E2E8F0"),
                VerticalAlignment = VerticalAlignment.Center
            });
            _quickOptionsChevron = new TextBlock
            {
                Text = "⚙",
                FontSize = 13,
                Foreground = BrushFromHex("#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_quickOptionsChevron, 1);
            optionsHeaderGrid.Children.Add(_quickOptionsChevron);
            optionsHeaderGrid.MouseLeftButtonUp += (s, e) =>
            {
                _optionsExpanded = !_optionsExpanded;
                _quickOptionsBody.Visibility = _optionsExpanded ? Visibility.Visible : Visibility.Collapsed;
                _quickOptionsChevron.Text = _optionsExpanded ? "▴" : "⚙";
            };
            optionsRoot.Children.Add(optionsHeaderGrid);

            _quickOptionsBody = new StackPanel
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 10, 0, 2)
            };

            _quickMuteCheck = new CheckBox
            {
                Content = "Mute Audio Wallpaper",
                Foreground = BrushFromHex("#CBD5E1"),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _quickMuteCheck.Checked += OnQuickAudioChanged;
            _quickMuteCheck.Unchecked += OnQuickAudioChanged;
            _quickOptionsBody.Children.Add(_quickMuteCheck);

            var quickVolGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            quickVolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            quickVolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _quickVolumeSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                TickFrequency = 5,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            _quickVolumeSlider.ValueChanged += OnQuickVolumeChanged;
            _quickVolumeLabel = new TextBlock
            {
                Text = "Mute",
                Width = 34,
                FontSize = 11,
                TextAlignment = TextAlignment.Right,
                Foreground = BrushFromHex("#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            Grid.SetColumn(_quickVolumeLabel, 1);
            quickVolGrid.Children.Add(_quickVolumeSlider);
            quickVolGrid.Children.Add(_quickVolumeLabel);
            _quickOptionsBody.Children.Add(quickVolGrid);

            var openMonShortcut = CreatePillButton("▭ Atur Multi-Monitor & Orientasi", "#1D283A", "#CBD5E1", "#26354D");
            openMonShortcut.Height = 30;
            openMonShortcut.Click += (s, e) => SwitchPage(NavPage.Monitors);
            _quickOptionsBody.Children.Add(openMonShortcut);

            optionsRoot.Children.Add(_quickOptionsBody);
            optionsCard.Child = optionsRoot;
            inspStack.Children.Add(optionsCard);

            inspScroll.Content = inspStack;
            _inspectorPanel.Child = inspScroll;
            Grid.SetColumn(_inspectorPanel, 2);
            bodyGrid.Children.Add(_inspectorPanel);

            Grid.SetRow(bodyGrid, 1);
            shellGrid.Children.Add(bodyGrid);

            outerBorder.Child = shellGrid;
            Content = outerBorder;

            // Select active video by default if present in library
            _selectedItem = _library.FirstOrDefault(i =>
                !string.IsNullOrEmpty(_config.VideoPath) &&
                string.Equals(i.FilePath, _config.VideoPath, StringComparison.OrdinalIgnoreCase))
                ?? _library.FirstOrDefault();

            SyncFromConfig();
            SwitchPage(NavPage.Library);
        }

        // ==================== PAGE BUILDERS ====================

        private ScrollViewer BuildMonitorsPage(
            out StackPanel visualStrip,
            out ComboBox modeCombo,
            out TextBlock hintText)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };

            root.Children.Add(new TextBlock
            {
                Text = "Multi-Monitor & Orientasi",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            root.Children.Add(new TextBlock
            {
                Text = "Mendukung hingga 3 monitor — pilih Duplikat atau Nyambung (Span) dengan pengaturan Landscape & Portrait.",
                FontSize = 12,
                Foreground = BrushFromHex("#94A3B8"),
                Margin = new Thickness(0, 4, 0, 16)
            });

            // Visual monitor layout preview card
            var visCard = CreateSectionCard("SUSUNAN MONITOR TERDETEKSI");
            visualStrip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 6)
            };
            ((StackPanel)visCard.Child).Children.Add(visualStrip);
            root.Children.Add(visCard);

            // Mode & Per-Monitor Orientation card
            var cfgCard = CreateSectionCard("PENGATURAN MODE & ORIENTASI (MAKS. 3 LAYAR)");
            var cfgStack = (StackPanel)cfgCard.Child;

            cfgStack.Children.Add(CreateLabel("Mode Tampilan Multi-Monitor:"));
            modeCombo = CreateComboBox(new[]
            {
                "Monitor Utama Saja (1 Layar)",
                "Duplikat ke Semua Monitor (Maks. 3 Monitor)",
                "Nyambung / Span ke Semua Monitor (Maks. 3 Monitor)"
            });
            modeCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.MonitorMode = (MultiMonitorMode)_monitorModeCombo.SelectedIndex;
                UpdateMonitorControlsState();
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            cfgStack.Children.Add(modeCombo);

            hintText = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                Foreground = BrushFromHex("#93C5FD"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 12)
            };
            cfgStack.Children.Add(hintText);

            for (int i = 0; i < AppConfig.MaxMonitors; i++)
            {
                int slotIdx = i;
                var rowBorder = new Border
                {
                    Background = BrushFromHex("#111620"),
                    BorderBrush = BrushFromHex("#222B3B"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(185) });

                var lbl = new TextBlock
                {
                    Text = "Monitor " + (i + 1),
                    FontSize = 12,
                    Foreground = BrushFromHex("#E2E8F0"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                Grid.SetColumn(lbl, 0);
                row.Children.Add(lbl);
                _monitorLabels[i] = lbl;

                var cb = CreateComboBox(new[]
                {
                    "Auto (Sesuai Layar)",
                    "Landscape (0°)",
                    "Portrait (90°)",
                    "Portrait (-90°)"
                });
                cb.Height = 30;
                cb.FontSize = 12;
                cb.SelectionChanged += (s, e) =>
                {
                    if (_isUpdatingUi) return;
                    _config.SetOrientation(slotIdx, (MonitorOrientation)cb.SelectedIndex);
                    UpdateMonitorControlsState();
                    if (_onSettingsChanged != null) _onSettingsChanged();
                };
                Grid.SetColumn(cb, 1);
                row.Children.Add(cb);
                _monitorOrientCombos[i] = cb;

                rowBorder.Child = row;
                cfgStack.Children.Add(rowBorder);
            }

            root.Children.Add(cfgCard);
            scroll.Content = root;
            return scroll;
        }

        private ScrollViewer BuildSettingsPage(
            out ComboBox autoPauseCombo,
            out ComboBox stretchCombo,
            out CheckBox muteCheck,
            out Slider volumeSlider,
            out TextBlock volumeLabel,
            out CheckBox freeVramCheck,
            out CheckBox batteryCheck,
            out CheckBox startupCheck,
            out Button optimizeBtn)
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };

            root.Children.Add(new TextBlock
            {
                Text = "Pengaturan",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            root.Children.Add(new TextBlock
            {
                Text = "Atur performa Auto-Pause, skala tampilan video, audio, dan startup Windows.",
                FontSize = 12,
                Foreground = BrushFromHex("#94A3B8"),
                Margin = new Thickness(0, 4, 0, 16)
            });

            // Performance Card
            var perfCard = CreateSectionCard("AUTO-PAUSE & PERFORMA");
            var perfStack = (StackPanel)perfCard.Child;

            perfStack.Children.Add(CreateLabel("Mode Auto-Pause:"));
            autoPauseCombo = CreateComboBox(new[]
            {
                "Fullscreen & Game (Recommended)",
                "Fullscreen + Window Maximized (Paling Hemat)",
                "Matikan Auto-Pause"
            });
            autoPauseCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.AutoPause = (AutoPauseMode)_autoPauseCombo.SelectedIndex;
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(autoPauseCombo);

            perfStack.Children.Add(CreateLabel("Skala Video:", 12));
            stretchCombo = CreateComboBox(new[]
            {
                "Fill & Crop (Penuh tanpa garis hitam)",
                "Fit (Utuh / Letterbox)",
                "Stretch (Tarik penuh)"
            });
            stretchCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.Stretch = (VideoStretchMode)_stretchCombo.SelectedIndex;
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(stretchCombo);

            freeVramCheck = new CheckBox
            {
                Content = "Lepas VRAM saat Auto-Pause (0% GPU & Hemat VRAM saat Gaming)",
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, 14, 0, 0)
            };
            freeVramCheck.Checked += OnCheckOptionsChanged;
            freeVramCheck.Unchecked += OnCheckOptionsChanged;
            perfStack.Children.Add(freeVramCheck);

            batteryCheck = new CheckBox
            {
                Content = "Auto-pause saat laptop memakai baterai",
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, 8, 0, 0)
            };
            batteryCheck.Checked += OnCheckOptionsChanged;
            batteryCheck.Unchecked += OnCheckOptionsChanged;
            perfStack.Children.Add(batteryCheck);

            startupCheck = new CheckBox
            {
                Content = "Jalankan otomatis saat Windows startup (mode tray senyap)",
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, 8, 0, 0)
            };
            startupCheck.Checked += OnCheckOptionsChanged;
            startupCheck.Unchecked += OnCheckOptionsChanged;
            perfStack.Children.Add(startupCheck);

            root.Children.Add(perfCard);

            // Audio Card
            var audioCard = CreateSectionCard("AUDIO WALLPAPER");
            var audioStack = (StackPanel)audioCard.Child;
            var audioGrid = new Grid();
            audioGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            audioGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            audioGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            muteCheck = new CheckBox
            {
                Content = "Mute Audio",
                Foreground = BrushFromHex("#E2E8F0"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            muteCheck.Checked += OnAudioChanged;
            muteCheck.Unchecked += OnAudioChanged;
            Grid.SetColumn(muteCheck, 0);
            audioGrid.Children.Add(muteCheck);

            volumeSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                TickFrequency = 5,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            volumeSlider.ValueChanged += OnVolumeChanged;
            Grid.SetColumn(volumeSlider, 1);
            audioGrid.Children.Add(volumeSlider);

            volumeLabel = new TextBlock
            {
                Text = "Mute",
                Width = 40,
                TextAlignment = TextAlignment.Right,
                Foreground = BrushFromHex("#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            Grid.SetColumn(volumeLabel, 2);
            audioGrid.Children.Add(volumeLabel);

            audioStack.Children.Add(audioGrid);
            root.Children.Add(audioCard);

            // Tools & System Card
            var sysCard = CreateSectionCard("OPTIMASI & SISTEM");
            var sysStack = (StackPanel)sysCard.Child;
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };

            optimizeBtn = CreatePillButton("⚡ Optimalkan Video Aktif (30fps)", "#065F46", "#D1FAE5", "#047857");
            optimizeBtn.Height = 36;
            optimizeBtn.Padding = new Thickness(16, 0, 16, 0);
            optimizeBtn.Margin = new Thickness(0, 0, 10, 0);
            optimizeBtn.Click += (s, e) => { if (_onOptimizeRequested != null) _onOptimizeRequested(_config.VideoPath); };

            var trayBtn = CreatePillButton("⤓ Tutup ke Tray (Hemat RAM)", "#1E293B", "#E2E8F0", "#334155");
            trayBtn.Height = 36;
            trayBtn.Padding = new Thickness(16, 0, 16, 0);
            trayBtn.Margin = new Thickness(0, 0, 10, 0);
            trayBtn.Click += (s, e) => Close();

            var uninstallBtn = CreatePillButton("Uninstall", "#3F1D2E", "#FDA4AF", "#5B213B");
            uninstallBtn.Height = 36;
            uninstallBtn.Padding = new Thickness(14, 0, 14, 0);
            uninstallBtn.Margin = new Thickness(0, 0, 10, 0);
            uninstallBtn.Click += (s, e) => { if (_onUninstallRequested != null) _onUninstallRequested(); };

            var exitBtn = CreatePillButton("Keluar", "#7F1D1D", "#FECACA", "#991B1B");
            exitBtn.Height = 36;
            exitBtn.Padding = new Thickness(14, 0, 14, 0);
            exitBtn.Click += (s, e) => { if (_onExitRequested != null) _onExitRequested(); };

            btnRow.Children.Add(optimizeBtn);
            btnRow.Children.Add(trayBtn);
            btnRow.Children.Add(uninstallBtn);
            btnRow.Children.Add(exitBtn);
            sysStack.Children.Add(btnRow);
            root.Children.Add(sysCard);

            scroll.Content = root;
            return scroll;
        }

        // ==================== NAVIGATION & GALLERY ====================

        private void SwitchPage(NavPage page)
        {
            _currentPage = page;
            bool isGallery = (page == NavPage.Library || page == NavPage.Favorites);

            _galleryPage.Visibility = isGallery ? Visibility.Visible : Visibility.Collapsed;
            _inspectorPanel.Visibility = isGallery ? Visibility.Visible : Visibility.Collapsed;
            _monitorsPage.Visibility = (page == NavPage.Monitors) ? Visibility.Visible : Visibility.Collapsed;
            _settingsPage.Visibility = (page == NavPage.Settings) ? Visibility.Visible : Visibility.Collapsed;

            SetNavButtonActive(_navFavoritesBtn, page == NavPage.Favorites);
            SetNavButtonActive(_navLibraryBtn, page == NavPage.Library);
            SetNavButtonActive(_navAddBtn, false);
            SetNavButtonActive(_navMonitorsBtn, page == NavPage.Monitors);
            SetNavButtonActive(_navSettingsBtn, page == NavPage.Settings);

            if (isGallery)
            {
                _galleryTitleText.Text = page == NavPage.Favorites ? "Favorites" : "Library";
                RebuildGalleryCards();
                UpdateInspector();
            }
            else if (page == NavPage.Monitors)
            {
                RefreshMonitors();
            }
        }

        private void RebuildGalleryCards()
        {
            _cardGrid.Children.Clear();

            IEnumerable<LibraryItem> items = _library;
            if (_currentPage == NavPage.Favorites)
            {
                items = items.Where(i => i.IsFavorite);
            }
            if (!string.IsNullOrEmpty(_searchQuery))
            {
                items = items.Where(i =>
                    i.DisplayTitle.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    System.IO.Path.GetFileName(i.FilePath).IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var list = items.ToList();
            _galleryCountText.Text = list.Count + " video";
            _emptyStateCard.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (list.Count > 0 && (_selectedItem == null || !list.Contains(_selectedItem)))
            {
                _selectedItem = list.FirstOrDefault(i => IsCurrentlyActive(i.FilePath)) ?? list[0];
            }

            for (int idx = 0; idx < list.Count; idx++)
            {
                var item = list[idx];
                _cardGrid.Children.Add(CreateWallpaperCard(item, idx));
            }
        }

        private UIElement CreateWallpaperCard(LibraryItem item, int colorSeed)
        {
            bool isSelected = _selectedItem != null &&
                              string.Equals(_selectedItem.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase);
            bool isActive = IsCurrentlyActive(item.FilePath);

            string footerHex = CardFooterTints[Math.Abs((item.FilePath ?? "").GetHashCode() + colorSeed) % CardFooterTints.Length];

            var card = new Border
            {
                Width = 176,
                Height = 208,
                CornerRadius = new CornerRadius(12),
                Background = BrushFromHex(footerHex),
                BorderBrush = BrushFromHex(isSelected ? "#7EB8F7" : "#222B3A"),
                BorderThickness = new Thickness(isSelected ? 2 : 1),
                Margin = new Thickness(0, 0, 12, 12),
                ClipToBounds = true,
                Cursor = Cursors.Hand
            };

            var cardGrid = new Grid();
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(152) });
            cardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Thumbnail area
            var thumbHost = new Grid
            {
                Background = BrushFromHex("#111621"),
                ClipToBounds = true
            };
            var placeholder = new TextBlock
            {
                Text = "🎞",
                FontSize = 26,
                Foreground = BrushFromHex("#334155"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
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
                var activeBadge = new Border
                {
                    Background = BrushFromHex("#CC059669"),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(7, 2, 7, 2),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(8, 8, 0, 0),
                    Child = new TextBlock
                    {
                        Text = "● AKTIF",
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = Brushes.White
                    }
                };
                thumbHost.Children.Add(activeBadge);
            }

            if (item.IsFavorite)
            {
                var favBadge = new Border
                {
                    Background = BrushFromHex("#B00F172A"),
                    CornerRadius = new CornerRadius(10),
                    Width = 22,
                    Height = 22,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 7, 7, 0),
                    Child = new TextBlock
                    {
                        Text = "★",
                        FontSize = 11,
                        Foreground = BrushFromHex("#FBBF24"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                thumbHost.Children.Add(favBadge);
            }

            Grid.SetRow(thumbHost, 0);
            cardGrid.Children.Add(thumbHost);

            // Footer title area (like screenshot)
            var footerGrid = new Grid
            {
                Margin = new Thickness(10, 6, 10, 6)
            };
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleTb = new TextBlock
            {
                Text = item.DisplayTitle,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#E2E8F0"),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 34,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            Grid.SetColumn(titleTb, 0);
            footerGrid.Children.Add(titleTb);

            var typeIcon = new TextBlock
            {
                Text = "🎞",
                FontSize = 11.5,
                Foreground = BrushFromHex("#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(typeIcon, 1);
            footerGrid.Children.Add(typeIcon);

            Grid.SetRow(footerGrid, 1);
            cardGrid.Children.Add(footerGrid);

            card.Child = cardGrid;

            card.MouseEnter += (s, e) =>
            {
                if (!isSelected) card.BorderBrush = BrushFromHex("#475569");
            };
            card.MouseLeave += (s, e) =>
            {
                if (!isSelected) card.BorderBrush = BrushFromHex("#222B3A");
            };
            card.MouseLeftButtonDown += (s, e) =>
            {
                _selectedItem = item;
                if (e.ClickCount >= 2)
                {
                    ApplySelectedWallpaper();
                }
                else
                {
                    RebuildGalleryCards();
                    UpdateInspector();
                }
            };

            return card;
        }

        private void UpdateInspector()
        {
            if (_selectedItem == null || !File.Exists(_selectedItem.FilePath))
            {
                _inspectorImageSurface.Background = Brushes.Transparent;
                _inspectorPlaceholderIcon.Visibility = Visibility.Visible;
                _inspectorTitle.Text = "Belum Ada Pilihan";
                _inspectorSubtitle.Text = "Tambahkan video ke Library";
                _inspectorDesc.Text = "Tarik & lepas file video ke jendela LiteWall atau klik tombol Tambah Video.";
                _inspectorTagsPanel.Children.Clear();
                _metaStatusText.Text = "—";
                _metaSizeText.Text = "—";
                _metaFormatText.Text = "—";
                _metaDateText.Text = "—";
                _setWallpaperBtn.IsEnabled = false;
                _deleteBtn.IsEnabled = false;
                _favBtn.IsEnabled = false;
                _optimizeCircleBtn.IsEnabled = false;
                return;
            }

            _setWallpaperBtn.IsEnabled = true;
            _deleteBtn.IsEnabled = true;
            _favBtn.IsEnabled = true;
            _optimizeCircleBtn.IsEnabled = !_isOptimizeBusy;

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

            // Set button style (Active vs Ready)
            if (isActive)
            {
                _setWallpaperLabel.Text = "✓  Aktif";
                _setWallpaperBtn.Background = BrushFromHex("#86EFAC");
            }
            else
            {
                _setWallpaperLabel.Text = "🖼  Set";
                _setWallpaperBtn.Background = BrushFromHex("#93C5FD");
            }

            // Favorite star button
            _favBtnIcon.Text = _selectedItem.IsFavorite ? "★" : "☆";
            _favBtn.Background = BrushFromHex(_selectedItem.IsFavorite ? "#FDE68A" : "#93C5FD");

            // Tags
            _inspectorTagsPanel.Children.Clear();
            if (!string.IsNullOrEmpty(ext)) _inspectorTagsPanel.Children.Add(CreateTagChip("🎞 " + ext));
            _inspectorTagsPanel.Children.Add(CreateTagChip(isActive ? "● Sedang Diputar" : "⚡ Siap Diputar"));
            if (_selectedItem.IsFavorite) _inspectorTagsPanel.Children.Add(CreateTagChip("★ Favorit"));

            // Meta grid
            _metaStatusText.Text = isActive ? "Aktif" : "Siap";
            _metaSizeText.Text = sizeLabel;
            _metaFormatText.Text = string.IsNullOrEmpty(ext) ? "Video" : (ext + " Video");
            _metaDateText.Text = dateLabel;

            // Preview image
            LoadThumbnailAsync(_selectedItem.FilePath, _inspectorImageSurface, _inspectorPlaceholderIcon);
        }

        private void LoadThumbnailAsync(string filePath, Border targetSurface, TextBlock placeholder)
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
                IntPtr hBitmap = Win32Interop.ExtractVideoThumbnailHBitmap(filePath, 320, 320);
                if (hBitmap != IntPtr.Zero)
                {
                    try
                    {
                        bmp = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        bmp.Freeze();
                    }
                    catch
                    {
                        bmp = null;
                    }
                    finally
                    {
                        Win32Interop.DeleteThumbnailHandle(hBitmap);
                    }
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _thumbCache[filePath] = bmp;
                    if (bmp != null)
                    {
                        // Avoid overwriting if inspector switched to another item
                        if (targetSurface == _inspectorImageSurface &&
                            (_selectedItem == null || !string.Equals(_selectedItem.FilePath, filePath, StringComparison.OrdinalIgnoreCase)))
                        {
                            return;
                        }
                        var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                        targetSurface.Background = brush;
                        placeholder.Visibility = Visibility.Collapsed;
                    }
                }));
            });
        }

        // ==================== ACTIONS ====================

        private void ApplySelectedWallpaper()
        {
            if (_selectedItem == null || !File.Exists(_selectedItem.FilePath)) return;
            if (_onVideoSelected != null) _onVideoSelected(_selectedItem.FilePath);
            SyncFromConfig();
        }

        private void RemoveSelectedFromLibrary()
        {
            if (_selectedItem == null) return;
            string removedPath = _selectedItem.FilePath;
            _library.Remove(_selectedItem);
            LibraryManager.Save(_library);
            _thumbCache.Remove(removedPath);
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
            try
            {
                Process.Start("explorer.exe", "/select,\"" + _selectedItem.FilePath + "\"");
            }
            catch { }
        }

        private void BrowseAndAddVideos()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Tambah Video ke Library LiteWall",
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
                    if (_currentPage != NavPage.Library && _currentPage != NavPage.Favorites)
                        SwitchPage(NavPage.Library);
                    else
                    {
                        RebuildGalleryCards();
                        UpdateInspector();
                    }

                    // If user added a single video or no video is playing yet, set it immediately!
                    if (dlg.FileNames.Length == 1 || string.IsNullOrEmpty(_config.VideoPath))
                    {
                        ApplySelectedWallpaper();
                    }
                }
            }
        }

        // ==================== PUBLIC SYNC API ====================

        public void SyncFromConfig()
        {
            _isUpdatingUi = true;
            try
            {
                if (!string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
                {
                    var activeItem = LibraryManager.AddOrGet(_library, _config.VideoPath);
                    if (_selectedItem == null && activeItem != null)
                        _selectedItem = activeItem;
                }

                _autoPauseCombo.SelectedIndex = (int)_config.AutoPause;
                _stretchCombo.SelectedIndex = (int)_config.Stretch;
                _monitorModeCombo.SelectedIndex = (int)_config.MonitorMode;
                UpdateMonitorControlsState();

                _muteCheck.IsChecked = _config.IsMuted;
                _quickMuteCheck.IsChecked = _config.IsMuted;
                double volPct = Math.Round(_config.Volume * 100);
                _volumeSlider.Value = volPct;
                _quickVolumeSlider.Value = volPct;
                _volumeSlider.IsEnabled = !_config.IsMuted;
                _quickVolumeSlider.IsEnabled = !_config.IsMuted;
                string volText = _config.IsMuted ? "Mute" : ((int)volPct + "%");
                _volumeLabel.Text = volText;
                _quickVolumeLabel.Text = volText;

                _freeVramCheck.IsChecked = _config.FreeVramOnPause;
                _batteryCheck.IsChecked = _config.PauseOnBattery;
                _startupCheck.IsChecked = _config.StartWithWindows;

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
            try
            {
                UpdateMonitorControlsState();
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        public void SetOptimizeBusy(bool busy, string label = null)
        {
            _isOptimizeBusy = busy;
            _optimizeCircleBtn.IsEnabled = !busy && _selectedItem != null;
            _settingsOptimizeBtn.IsEnabled = !busy;
            _settingsOptimizeBtn.Content = label ?? (busy ? "⏳ Mengoptimalkan..." : "⚡ Optimalkan Video Aktif (30fps)");
        }

        public void UpdateStatus(string text, bool isPlaying, bool isAutoPaused, bool isManualPaused)
        {
            _statusText.Text = text;
            Brush dotBrush;
            if (isPlaying)
                dotBrush = BrushFromHex("#22C55E");
            else if (isAutoPaused)
                dotBrush = BrushFromHex("#F59E0B");
            else
                dotBrush = BrushFromHex("#64748B");

            _statusDot.Fill = dotBrush;
            _railStatusDot.Fill = dotBrush;
            _railPauseIcon.Text = isManualPaused ? "▶" : "⏸";
            _railPauseBtn.ToolTip = isManualPaused ? "Resume Wallpaper" : "Pause Wallpaper";
        }

        private void UpdateMonitorControlsState()
        {
            var monitors = Win32Interop.GetActiveMonitors(AppConfig.MaxMonitors);
            int count = monitors.Length;

            // Rebuild visual monitor diagram
            _monitorVisualStrip.Children.Clear();
            for (int i = 0; i < count; i++)
            {
                var m = monitors[i];
                var orient = _config.GetOrientation(i);
                bool showVertical = m.IsPortrait || orient == MonitorOrientation.Portrait || orient == MonitorOrientation.PortraitFlipped;
                bool activeInMode = _config.MonitorMode != MultiMonitorMode.PrimaryOnly || m.IsPrimary || count == 1;

                var monBox = new Border
                {
                    Width = showVertical ? 76 : 126,
                    Height = showVertical ? 116 : 78,
                    CornerRadius = new CornerRadius(10),
                    Background = BrushFromHex(activeInMode ? "#1A2E47" : "#131822"),
                    BorderBrush = BrushFromHex(activeInMode ? "#7EB8F7" : "#283244"),
                    BorderThickness = new Thickness(activeInMode ? 1.5 : 1),
                    Margin = new Thickness(6, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var boxStack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                boxStack.Children.Add(new TextBlock
                {
                    Text = "Monitor " + (i + 1),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = BrushFromHex(activeInMode ? "#F8FAFC" : "#64748B"),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                boxStack.Children.Add(new TextBlock
                {
                    Text = m.Bounds.Width + "×" + m.Bounds.Height,
                    FontSize = 10,
                    Foreground = BrushFromHex("#94A3B8"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                boxStack.Children.Add(new TextBlock
                {
                    Text = showVertical ? "Portrait" : "Landscape",
                    FontSize = 9.5,
                    Foreground = BrushFromHex(activeInMode ? "#93C5FD" : "#475569"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                monBox.Child = boxStack;
                _monitorVisualStrip.Children.Add(monBox);
            }

            if (_config.MonitorMode == MultiMonitorMode.Span)
            {
                _monitorHintText.Text = count > 1
                    ? string.Format("Terdeteksi {0} monitor. 1 video membentang nyambung melintasi semua layar (orientasi mengikuti Monitor 1).", count)
                    : "Terdeteksi 1 monitor. Sambungkan monitor ke-2/ke-3 untuk mode Nyambung (Span).";
            }
            else if (_config.MonitorMode == MultiMonitorMode.Duplicate)
            {
                _monitorHintText.Text = count > 1
                    ? string.Format("Terdeteksi {0} monitor. Video diduplikat ke tiap layar — atur Portrait/Landscape masing-masing monitor di bawah.", count)
                    : "Terdeteksi 1 monitor. Sambungkan monitor ke-2/ke-3 untuk mode Duplikat.";
            }
            else
            {
                _monitorHintText.Text = string.Format("Terdeteksi {0} monitor. Hanya Monitor Utama yang menampilkan live wallpaper.", count);
            }

            for (int i = 0; i < AppConfig.MaxMonitors; i++)
            {
                bool exists = i < count;
                if (exists)
                {
                    _monitorLabels[i].Text = monitors[i].DisplaySummary;
                    _monitorLabels[i].Foreground = BrushFromHex("#E2E8F0");
                }
                else
                {
                    _monitorLabels[i].Text = "Monitor " + (i + 1) + " (Tidak terdeteksi)";
                    _monitorLabels[i].Foreground = BrushFromHex("#64748B");
                }

                bool canEditOrient;
                if (!exists)
                    canEditOrient = false;
                else if (_config.MonitorMode == MultiMonitorMode.Duplicate)
                    canEditOrient = true;
                else if (_config.MonitorMode == MultiMonitorMode.Span)
                    canEditOrient = (i == 0);
                else
                    canEditOrient = monitors[i].IsPrimary || (count == 1 && i == 0);

                _monitorOrientCombos[i].IsEnabled = canEditOrient;
                _monitorOrientCombos[i].SelectedIndex = (int)_config.GetOrientation(i);
            }
        }

        // ==================== EVENTS ====================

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
            _config.IsMuted = _muteCheck.IsChecked == true;
            SyncAudioControls();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnQuickAudioChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.IsMuted = _quickMuteCheck.IsChecked == true;
            SyncAudioControls();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi) return;
            _config.Volume = _volumeSlider.Value / 100.0;
            SyncAudioControls();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnQuickVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi) return;
            _config.Volume = _quickVolumeSlider.Value / 100.0;
            SyncAudioControls();
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void SyncAudioControls()
        {
            _isUpdatingUi = true;
            try
            {
                double pct = Math.Round(_config.Volume * 100);
                _muteCheck.IsChecked = _config.IsMuted;
                _quickMuteCheck.IsChecked = _config.IsMuted;
                _volumeSlider.Value = pct;
                _quickVolumeSlider.Value = pct;
                _volumeSlider.IsEnabled = !_config.IsMuted;
                _quickVolumeSlider.IsEnabled = !_config.IsMuted;
                string lbl = _config.IsMuted ? "Mute" : ((int)pct + "%");
                _volumeLabel.Text = lbl;
                _quickVolumeLabel.Text = lbl;
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        private void OnCheckOptionsChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.FreeVramOnPause = _freeVramCheck.IsChecked == true;
            _config.PauseOnBattery = _batteryCheck.IsChecked == true;
            _config.StartWithWindows = _startupCheck.IsChecked == true;
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        // ==================== HELPERS & STYLING ====================

        private bool IsCurrentlyActive(string filePath)
        {
            return !string.IsNullOrEmpty(_config.VideoPath) &&
                   !string.IsNullOrEmpty(filePath) &&
                   string.Equals(_config.VideoPath, filePath, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSupportedVideo(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            return SupportedExts.Contains(ext.ToLowerInvariant());
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
                return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1024L * 1024L)
                return (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            return Math.Max(1, bytes / 1024L) + " KB";
        }

        private static TextBlock CreateMetaItem(Grid grid, int row, int col, string icon, string initialText)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, row == 0 ? 0 : 8, 6, 0)
            };
            sp.Children.Add(new TextBlock
            {
                Text = icon,
                FontSize = 11.5,
                Foreground = BrushFromHex("#93C5FD"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            var tb = new TextBlock
            {
                Text = initialText,
                FontSize = 11.5,
                Foreground = BrushFromHex("#DBEAFE"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(tb);
            Grid.SetRow(sp, row);
            Grid.SetColumn(sp, col);
            grid.Children.Add(sp);
            return tb;
        }

        private static Border CreateTagChip(string text)
        {
            return new Border
            {
                Background = BrushFromHex("#243B59"),
                BorderBrush = BrushFromHex("#33537A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 10.5,
                    Foreground = BrushFromHex("#DBEAFE")
                }
            };
        }

        private static Border CreateSectionCard(string headerTitle)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = headerTitle,
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#64748B"),
                Margin = new Thickness(0, 0, 0, 12)
            });
            return new Border
            {
                Background = BrushFromHex("#151A24"),
                BorderBrush = BrushFromHex("#232C3C"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, 0, 14),
                Child = stack
            };
        }

        private static TextBlock CreateLabel(string text, double topMargin = 0)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, topMargin, 0, 5)
            };
        }

        private static ComboBox CreateComboBox(string[] items)
        {
            var cb = new ComboBox
            {
                Height = 32,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            foreach (var item in items) cb.Items.Add(item);
            return cb;
        }

        private static Button CreateTitleBarButton(string glyph, string hoverHex, string tooltip)
        {
            var btn = new Button
            {
                Content = glyph,
                Width = 34,
                Height = 26,
                FontSize = 11.5,
                Foreground = BrushFromHex("#CBD5E1"),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Margin = new Thickness(2, 0, 0, 0)
            };
            WindowChrome.SetIsHitTestVisibleInChrome(btn, true);
            btn.Template = BuildRoundedButtonTemplate(6, hoverHex);
            return btn;
        }

        private static Button CreateNavRailButton(string icon, string label)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = icon,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 9.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            });

            var btn = new Button
            {
                Content = sp,
                Width = 58,
                Height = 48,
                Background = Brushes.Transparent,
                Foreground = BrushFromHex("#94A3B8"),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 6)
            };
            btn.Template = BuildRoundedButtonTemplate(12, "#1E2635");
            return btn;
        }

        private static void SetNavButtonActive(Button btn, bool active)
        {
            btn.Background = active ? BrushFromHex("#203756") : Brushes.Transparent;
            btn.Foreground = active ? BrushFromHex("#93C5FD") : BrushFromHex("#94A3B8");
        }

        private static Button CreateCompactIconButton(string glyph, out TextBlock glyphText, string tooltip)
        {
            glyphText = new TextBlock
            {
                Text = glyph,
                FontSize = 13.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var btn = new Button
            {
                Content = glyphText,
                Width = 36,
                Height = 32,
                Background = Brushes.Transparent,
                Foreground = BrushFromHex("#CBD5E1"),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Margin = new Thickness(0, 2, 0, 2)
            };
            btn.Template = BuildRoundedButtonTemplate(9, "#1E2636");
            return btn;
        }

        private static Button CreatePillButton(string text, string bgHex, string fgHex, string hoverHex)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex(fgHex),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            return CreatePillButtonContent(tb, bgHex, hoverHex);
        }

        private static Button CreatePillButtonContent(object content, string bgHex, string hoverHex)
        {
            var btn = new Button
            {
                Content = content,
                Background = BrushFromHex(bgHex),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btn.Template = BuildRoundedButtonTemplate(18, hoverHex);
            return btn;
        }

        private static Button CreateCircleButton(string glyph, string bgHex, string fgHex, string hoverHex, double size)
        {
            TextBlock dummy;
            return CreateCircleButton(glyph, bgHex, fgHex, hoverHex, size, out dummy);
        }

        private static Button CreateCircleButton(string glyph, string bgHex, string fgHex, string hoverHex, double size, out TextBlock iconText)
        {
            iconText = new TextBlock
            {
                Text = glyph,
                FontSize = size >= 34 ? 14 : 12,
                Foreground = BrushFromHex(fgHex),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var btn = new Button
            {
                Content = iconText,
                Width = size,
                Height = size,
                Background = BrushFromHex(bgHex),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            btn.Template = BuildRoundedButtonTemplate(size / 2.0, hoverHex);
            return btn;
        }

        private static ControlTemplate BuildRoundedButtonTemplate(double radius, string hoverHex)
        {
            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(presenterFactory);

            template.VisualTree = borderFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, BrushFromHex(hoverHex), "bd"));
            template.Triggers.Add(hoverTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            template.Triggers.Add(disabledTrigger);

            return template;
        }

        private void TrySetWindowIcon()
        {
            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                {
                    if (ico != null)
                    {
                        Icon = Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                    }
                }
            }
            catch { }
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }
    }
}
