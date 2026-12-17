using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace LiteWall
{
    public class ControlPanelWindow : Window
    {
        private static readonly string[] SupportedExts = { ".mp4", ".wmv", ".mov", ".avi", ".mkv", ".m4v" };

        private readonly AppConfig _config;
        private readonly Action<string> _onVideoSelected;
        private readonly Action _onSettingsChanged;
        private readonly Action _onToggleManualPause;
        private readonly Action _onOptimizeRequested;
        private readonly Action _onUninstallRequested;
        private readonly Action _onExitRequested;

        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusText;
        private readonly TextBlock _videoNameText;
        private readonly Button _pauseBtn;
        private readonly Button _optimizeBtn;
        private readonly ComboBox _autoPauseCombo;
        private readonly ComboBox _stretchCombo;
        private readonly ComboBox _monitorModeCombo;
        private readonly TextBlock _monitorHintText;
        private readonly TextBlock[] _monitorLabels = new TextBlock[AppConfig.MaxMonitors];
        private readonly ComboBox[] _monitorOrientCombos = new ComboBox[AppConfig.MaxMonitors];
        private readonly Slider _volumeSlider;
        private readonly TextBlock _volumeLabel;
        private readonly CheckBox _muteCheck;
        private readonly CheckBox _freeVramCheck;
        private readonly CheckBox _batteryCheck;
        private readonly CheckBox _startupCheck;

        private bool _isUpdatingUi = false;

        public bool AllowRealClose { get; set; }

        public ControlPanelWindow(
            AppConfig config,
            Action<string> onVideoSelected,
            Action onSettingsChanged,
            Action onToggleManualPause,
            Action onOptimizeRequested,
            Action onUninstallRequested,
            Action onExitRequested)
        {
            _config = config;
            _onVideoSelected = onVideoSelected;
            _onSettingsChanged = onSettingsChanged;
            _onToggleManualPause = onToggleManualPause;
            _onOptimizeRequested = onOptimizeRequested;
            _onUninstallRequested = onUninstallRequested;
            _onExitRequested = onExitRequested;

            Title = "LiteWall — Ultra-Light Live Wallpaper";
            Width = 490;
            Height = Math.Min(720, Math.Max(560, SystemParameters.WorkArea.Height - 40));
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BrushFromHex("#0F1218");
            Foreground = BrushFromHex("#F1F5F9");
            FontFamily = new FontFamily("Segoe UI");
            AllowDrop = true;
            TrySetWindowIcon();

            DragOver += OnDragOver;
            Drop += OnDrop;

            var root = new StackPanel { Margin = new Thickness(20) };

            // Header
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = "LiteWall",
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "Live wallpaper super ringan • Auto-pause saat gaming",
                FontSize = 11.5,
                Foreground = BrushFromHex("#94A3B8"),
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            // Status Pill
            var statusBorder = new Border
            {
                Background = BrushFromHex("#1A202C"),
                BorderBrush = BrushFromHex("#2D3748"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusStack = new StackPanel { Orientation = Orientation.Horizontal };
            _statusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = BrushFromHex("#64748B"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            _statusText = new TextBlock
            {
                Text = "Siap",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#E2E8F0"),
                VerticalAlignment = VerticalAlignment.Center
            };
            statusStack.Children.Add(_statusDot);
            statusStack.Children.Add(_statusText);
            statusBorder.Child = statusStack;
            Grid.SetColumn(statusBorder, 1);
            headerGrid.Children.Add(statusBorder);

            root.Children.Add(headerGrid);

            // Video Picker Card (Drag & Drop Zone)
            var videoCard = CreateCard();
            var videoStack = new StackPanel();
            videoStack.Children.Add(new TextBlock
            {
                Text = "VIDEO WALLPAPER",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#64748B"),
                Margin = new Thickness(0, 0, 0, 8)
            });

            _videoNameText = new TextBlock
            {
                Text = "Belum ada video dipilih (Drag & drop .mp4 ke sini)",
                FontSize = 13,
                Foreground = BrushFromHex("#E2E8F0"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 10)
            };
            videoStack.Children.Add(_videoNameText);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
            var browseBtn = CreateButton("Pilih Video (.mp4 / .wmv)", "#2563EB", "#FFFFFF");
            browseBtn.Click += (s, e) => BrowseVideo();
            browseBtn.Margin = new Thickness(0, 0, 8, 0);

            _pauseBtn = CreateButton("Pause", "#1E293B", "#E2E8F0");
            _pauseBtn.Click += (s, e) => { if (_onToggleManualPause != null) _onToggleManualPause(); };
            _pauseBtn.Margin = new Thickness(0, 0, 8, 0);

            _optimizeBtn = CreateButton("Optimalkan (1080p 30fps)", "#065F46", "#D1FAE5");
            _optimizeBtn.ToolTip = "Konversi salinan video ke resolusi layar & 30fps agar GPU/VRAM 4x lebih hemat (file asli tetap aman)";
            _optimizeBtn.Click += (s, e) => { if (_onOptimizeRequested != null) _onOptimizeRequested(); };

            btnRow.Children.Add(browseBtn);
            btnRow.Children.Add(_pauseBtn);
            btnRow.Children.Add(_optimizeBtn);
            videoStack.Children.Add(btnRow);

            videoCard.Child = videoStack;
            root.Children.Add(videoCard);

            // Performance & Auto-Pause Card
            var perfCard = CreateCard();
            var perfStack = new StackPanel();
            perfStack.Children.Add(new TextBlock
            {
                Text = "AUTO-PAUSE & PERFORMA",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#64748B"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            perfStack.Children.Add(CreateLabel("Mode Auto-Pause:"));
            _autoPauseCombo = CreateComboBox(new[]
            {
                "Fullscreen & Game (Recommended)",
                "Fullscreen + Window Maximized (Paling Hemat)",
                "Matikan Auto-Pause"
            });
            _autoPauseCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.AutoPause = (AutoPauseMode)_autoPauseCombo.SelectedIndex;
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(_autoPauseCombo);

            perfStack.Children.Add(CreateLabel("Skala Video:", 10));
            _stretchCombo = CreateComboBox(new[]
            {
                "Fill & Crop (Penuh tanpa garis hitam)",
                "Fit (Utuh / Letterbox)",
                "Stretch (Tarik penuh)"
            });
            _stretchCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.Stretch = (VideoStretchMode)_stretchCombo.SelectedIndex;
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            perfStack.Children.Add(_stretchCombo);

            // Audio Row
            var audioGrid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            audioGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            audioGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            audioGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _muteCheck = new CheckBox
            {
                Content = "Mute Audio",
                Foreground = BrushFromHex("#E2E8F0"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            _muteCheck.Checked += OnAudioChanged;
            _muteCheck.Unchecked += OnAudioChanged;
            Grid.SetColumn(_muteCheck, 0);
            audioGrid.Children.Add(_muteCheck);

            _volumeSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                TickFrequency = 5,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            _volumeSlider.ValueChanged += OnVolumeChanged;
            Grid.SetColumn(_volumeSlider, 1);
            audioGrid.Children.Add(_volumeSlider);

            _volumeLabel = new TextBlock
            {
                Text = "0%",
                Width = 36,
                TextAlignment = TextAlignment.Right,
                Foreground = BrushFromHex("#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(_volumeLabel, 2);
            audioGrid.Children.Add(_volumeLabel);

            perfStack.Children.Add(audioGrid);

            _freeVramCheck = new CheckBox
            {
                Content = "Lepas VRAM saat Auto-Pause (0% GPU & Hemat VRAM saat Gaming)",
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, 12, 0, 0)
            };
            _freeVramCheck.Checked += OnCheckOptionsChanged;
            _freeVramCheck.Unchecked += OnCheckOptionsChanged;
            perfStack.Children.Add(_freeVramCheck);

            _batteryCheck = new CheckBox
            {
                Content = "Auto-pause saat laptop memakai baterai",
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, 8, 0, 0)
            };
            _batteryCheck.Checked += OnCheckOptionsChanged;
            _batteryCheck.Unchecked += OnCheckOptionsChanged;
            perfStack.Children.Add(_batteryCheck);

            _startupCheck = new CheckBox
            {
                Content = "Jalankan otomatis saat Windows startup",
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, 8, 0, 0)
            };
            _startupCheck.Checked += OnCheckOptionsChanged;
            _startupCheck.Unchecked += OnCheckOptionsChanged;
            perfStack.Children.Add(_startupCheck);

            perfCard.Child = perfStack;
            root.Children.Add(perfCard);

            // Multi-Monitor & Orientation Card (Max 3 monitors)
            var monCard = CreateCard();
            var monStack = new StackPanel();
            monStack.Children.Add(new TextBlock
            {
                Text = "MULTI-MONITOR & ORIENTASI (MAKS. 3 LAYAR)",
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#64748B"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            monStack.Children.Add(CreateLabel("Mode Multi-Monitor:"));
            _monitorModeCombo = CreateComboBox(new[]
            {
                "Monitor Utama Saja (1 Layar)",
                "Duplikat ke Semua Monitor (Maks. 3 Monitor)",
                "Nyambung / Span ke Semua Monitor (Maks. 3 Monitor)"
            });
            _monitorModeCombo.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                _config.MonitorMode = (MultiMonitorMode)_monitorModeCombo.SelectedIndex;
                UpdateMonitorControlsState();
                if (_onSettingsChanged != null) _onSettingsChanged();
            };
            monStack.Children.Add(_monitorModeCombo);

            _monitorHintText = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = BrushFromHex("#94A3B8"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 8)
            };
            monStack.Children.Add(_monitorHintText);

            for (int i = 0; i < AppConfig.MaxMonitors; i++)
            {
                int slotIdx = i;
                var row = new Grid { Margin = new Thickness(0, i == 0 ? 2 : 6, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });

                var lbl = new TextBlock
                {
                    Text = "Monitor " + (i + 1),
                    FontSize = 11.5,
                    Foreground = BrushFromHex("#CBD5E1"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 8, 0)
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
                cb.Height = 28;
                cb.FontSize = 11.5;
                cb.SelectionChanged += (s, e) =>
                {
                    if (_isUpdatingUi) return;
                    _config.SetOrientation(slotIdx, (MonitorOrientation)cb.SelectedIndex);
                    if (_onSettingsChanged != null) _onSettingsChanged();
                };
                Grid.SetColumn(cb, 1);
                row.Children.Add(cb);
                _monitorOrientCombos[i] = cb;

                monStack.Children.Add(row);
            }

            monCard.Child = monStack;
            root.Children.Add(monCard);

            // Footer Buttons
            var footerGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var trayBtn = CreateButton("Tutup ke Tray (Hemat RAM)", "#1E293B", "#E2E8F0");
            trayBtn.HorizontalAlignment = HorizontalAlignment.Left;
            trayBtn.Click += (s, e) => Close();
            Grid.SetColumn(trayBtn, 0);
            footerGrid.Children.Add(trayBtn);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
            var uninstallBtn = CreateButton("Uninstall", "#3F1D2E", "#FDA4AF");
            uninstallBtn.ToolTip = "Hapus LiteWall beserta startup, pengaturan, cache, dan shortcut secara bersih";
            uninstallBtn.Margin = new Thickness(0, 0, 8, 0);
            uninstallBtn.Click += (s, e) => { if (_onUninstallRequested != null) _onUninstallRequested(); };

            var exitBtn = CreateButton("Keluar", "#7F1D1D", "#FECACA");
            exitBtn.Click += (s, e) => { if (_onExitRequested != null) _onExitRequested(); };

            rightBtns.Children.Add(uninstallBtn);
            rightBtns.Children.Add(exitBtn);
            Grid.SetColumn(rightBtns, 1);
            footerGrid.Children.Add(rightBtns);

            root.Children.Add(footerGrid);

            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = root
            };
            SyncFromConfig();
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

        private void UpdateMonitorControlsState()
        {
            var monitors = Win32Interop.GetActiveMonitors(AppConfig.MaxMonitors);
            int count = monitors.Length;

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

        public void SyncFromConfig()
        {
            _isUpdatingUi = true;
            try
            {
                if (!string.IsNullOrEmpty(_config.VideoPath) && File.Exists(_config.VideoPath))
                    _videoNameText.Text = System.IO.Path.GetFileName(_config.VideoPath);
                else
                    _videoNameText.Text = "Belum ada video dipilih (Drag & drop .mp4 ke sini)";

                _autoPauseCombo.SelectedIndex = (int)_config.AutoPause;
                _stretchCombo.SelectedIndex = (int)_config.Stretch;
                _monitorModeCombo.SelectedIndex = (int)_config.MonitorMode;
                UpdateMonitorControlsState();
                _muteCheck.IsChecked = _config.IsMuted;
                _volumeSlider.Value = Math.Round(_config.Volume * 100);
                _volumeSlider.IsEnabled = !_config.IsMuted;
                _volumeLabel.Text = _config.IsMuted ? "Mute" : ((int)_volumeSlider.Value + "%");
                _freeVramCheck.IsChecked = _config.FreeVramOnPause;
                _batteryCheck.IsChecked = _config.PauseOnBattery;
                _startupCheck.IsChecked = _config.StartWithWindows;
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        public void SetOptimizeBusy(bool busy, string label = null)
        {
            _optimizeBtn.IsEnabled = !busy;
            _optimizeBtn.Content = label ?? (busy ? "Mengoptimalkan..." : "Optimalkan (1080p 30fps)");
        }

        public void UpdateStatus(string text, bool isPlaying, bool isAutoPaused, bool isManualPaused)
        {
            _statusText.Text = text;
            if (isPlaying)
                _statusDot.Fill = BrushFromHex("#22C55E"); // Green
            else if (isAutoPaused)
                _statusDot.Fill = BrushFromHex("#F59E0B"); // Amber
            else
                _statusDot.Fill = BrushFromHex("#64748B"); // Gray

            _pauseBtn.Content = isManualPaused ? "Resume" : "Pause";
        }

        private void BrowseVideo()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Pilih Video untuk Live Wallpaper",
                Filter = "Video Files (*.mp4;*.wmv;*.mov;*.avi;*.mkv;*.m4v)|*.mp4;*.wmv;*.mov;*.avi;*.mkv;*.m4v|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                if (_onVideoSelected != null) _onVideoSelected(dlg.FileName);
                SyncFromConfig();
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0 && IsSupportedVideo(files[0]))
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
                if (files != null && files.Length > 0 && IsSupportedVideo(files[0]))
                {
                    if (_onVideoSelected != null) _onVideoSelected(files[0]);
                    SyncFromConfig();
                }
            }
        }

        private static bool IsSupportedVideo(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;
            return SupportedExts.Contains(ext.ToLowerInvariant());
        }

        private void OnAudioChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.IsMuted = _muteCheck.IsChecked == true;
            _volumeSlider.IsEnabled = !_config.IsMuted;
            _volumeLabel.Text = _config.IsMuted ? "Mute" : ((int)_volumeSlider.Value + "%");
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi) return;
            _config.Volume = _volumeSlider.Value / 100.0;
            if (!_config.IsMuted)
                _volumeLabel.Text = (int)_volumeSlider.Value + "%";
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private void OnCheckOptionsChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi) return;
            _config.FreeVramOnPause = _freeVramCheck.IsChecked == true;
            _config.PauseOnBattery = _batteryCheck.IsChecked == true;
            _config.StartWithWindows = _startupCheck.IsChecked == true;
            if (_onSettingsChanged != null) _onSettingsChanged();
        }

        private static Border CreateCard()
        {
            return new Border
            {
                Background = BrushFromHex("#171C26"),
                BorderBrush = BrushFromHex("#263042"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 12)
            };
        }

        private static TextBlock CreateLabel(string text, double topMargin = 0)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = BrushFromHex("#CBD5E1"),
                Margin = new Thickness(0, topMargin, 0, 4)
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

        private static Button CreateButton(string text, string bgHex, string fgHex)
        {
            return new Button
            {
                Content = text,
                Background = BrushFromHex(bgHex),
                Foreground = BrushFromHex(fgHex),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(14, 8, 14, 8),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = System.Windows.Input.Cursors.Hand
            };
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
                        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle,
                            Int32Rect.Empty,
                            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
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
