using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LiteWall
{
    public static class MpvEngineManager
    {
        public const string DownloadUrl = "https://github.com/sahrulportfolio-cpu/LiteWall/releases/download/engine-mpv-v1/libmpv-win64.zip";
        public const string ExpectedZipSha256 = "7310D76B5B0FDF2C7C4EB5D718008B9823CB66E3A62D27C900413DF6DA5AF082";
        public const string DownloadSizeLabel = "~46 MB";
        public const string EngineVersion = "v1 (20261210)";

        public static string EngineDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "LiteWall", "engine", "mpv");
            }
        }

        public static string DllPath
        {
            get { return Path.Combine(EngineDir, "libmpv-2.dll"); }
        }

        public static bool IsInstalled
        {
            get
            {
                try
                {
                    if (!File.Exists(DllPath)) return false;
                    return new FileInfo(DllPath).Length > 10 * 1024 * 1024;
                }
                catch { return false; }
            }
        }

        public static int GetWindowsBuildNumber()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        string build = key.GetValue("CurrentBuildNumber") as string;
                        int num;
                        if (int.TryParse(build, out num)) return num;
                    }
                }
            }
            catch { }
            return Environment.OSVersion.Version.Build;
        }

        public static bool ShouldRecommendMpvEngine()
        {
            // Windows 11 24H2 (26100), 25H2 (26200), 26H2 (26300+) use Raised Desktop where WPF MediaElement is unstable
            return GetWindowsBuildNumber() >= 26100 || Win32Interop.IsRaisedDesktopActive();
        }

        public static void RemoveEngine()
        {
            try
            {
                if (Directory.Exists(EngineDir))
                    Directory.Delete(EngineDir, true);
            }
            catch { }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToUpperInvariant();
            }
        }

        /// <summary>
        /// Downloads, verifies SHA256, and extracts libmpv-2.dll into %APPDATA%\LiteWall\engine\mpv.
        /// Reports progress via callbacks on the background thread.
        /// </summary>
        public static void DownloadAndInstall(
            Action<double, string> onProgress,
            Action onCompleted,
            Action<string> onFailed,
            CancellationToken cancelToken)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string tempZip = Path.Combine(Path.GetTempPath(), "LiteWall_libmpv_" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    Directory.CreateDirectory(EngineDir);

                    if (onProgress != null) onProgress(0, "Connecting to LiteWall GitHub Releases...");

                    var req = (HttpWebRequest)WebRequest.Create(DownloadUrl);
                    req.UserAgent = "LiteWall/" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                    req.AllowAutoRedirect = true;
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var dst = File.Create(tempZip))
                    {
                        long total = resp.ContentLength;
                        byte[] buf = new byte[64 * 1024];
                        long received = 0;
                        int read;
                        DateTime lastPush = DateTime.MinValue;

                        while ((read = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (cancelToken.IsCancellationRequested)
                            {
                                throw new OperationCanceledException("Download cancelled by user.");
                            }
                            dst.Write(buf, 0, read);
                            received += read;

                            DateTime now = DateTime.UtcNow;
                            if ((now - lastPush).TotalMilliseconds >= 80.0 || (total > 0 && received == total))
                            {
                                lastPush = now;
                                double pct = total > 0 ? Math.Min(90.0, (received * 90.0) / total) : 50.0;
                                string msg = total > 0
                                    ? string.Format("Downloading mpv Engine... {0:0.0} / {1:0.0} MB",
                                        received / (1024.0 * 1024.0), total / (1024.0 * 1024.0))
                                    : string.Format("Downloading mpv Engine... {0:0.0} MB",
                                        received / (1024.0 * 1024.0));
                                if (onProgress != null) onProgress(pct, msg);
                            }
                        }
                    }

                    if (cancelToken.IsCancellationRequested)
                        throw new OperationCanceledException("Download cancelled by user.");

                    if (onProgress != null) onProgress(92, "Verifying SHA256 integrity...");
                    string actualSha = ComputeSha256(tempZip);
                    if (!string.Equals(actualSha, ExpectedZipSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("SHA256 verification failed. The download may be corrupted or incomplete.");
                    }

                    if (onProgress != null) onProgress(95, "Extracting libmpv-2.dll...");
                    string targetDll = DllPath;
                    string tempExtract = EngineDir + "_tmp";
                    if (Directory.Exists(tempExtract))
                    {
                        try { Directory.Delete(tempExtract, true); } catch { }
                    }
                    ZipFile.ExtractToDirectory(tempZip, tempExtract);

                    string extractedDll = Path.Combine(tempExtract, "libmpv-2.dll");
                    if (!File.Exists(extractedDll))
                    {
                        throw new FileNotFoundException("libmpv-2.dll was not found inside the downloaded package.");
                    }

                    Directory.CreateDirectory(EngineDir);
                    if (File.Exists(targetDll))
                    {
                        try { File.Delete(targetDll); } catch { }
                    }
                    File.Move(extractedDll, targetDll);
                    try { Directory.Delete(tempExtract, true); } catch { }

                    LiteWallApp.LogEvent("MPV", "Installed libmpv-2.dll (" + EngineVersion + ") to " + targetDll);
                    if (onProgress != null) onProgress(100, "mpv Engine installed and ready!");
                    if (onCompleted != null) onCompleted();
                }
                catch (OperationCanceledException)
                {
                    LiteWallApp.LogEvent("MPV", "Engine download cancelled by user");
                    if (onFailed != null) onFailed("CANCELLED");
                }
                catch (Exception ex)
                {
                    LiteWallApp.LogEvent("MPV", "Engine download failed: " + ex.Message);
                    if (onFailed != null) onFailed(ex.Message);
                }
                finally
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                }
            });
        }
    }

    public class MpvRecommendDialog : Window
    {
        public bool AcceptedDownload { get; private set; }

        public MpvRecommendDialog(Window owner, string windowsVersion)
        {
            Title = "Recommended Engine — LiteWall";
            Width = 480;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            if (owner != null) Owner = owner;

            var card = new Border
            {
                Background = ShadcnUi.Hex("#FA10121A"),
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(24)
            };

            var stack = new StackPanel();

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            titleRow.Children.Add(LucideIcons.Create("zap", 20, ShadcnUi.Accent));
            titleRow.Children.Add(new TextBlock
            {
                Text = "Rekomendasi mpv Engine",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            stack.Children.Add(titleRow);

            stack.Children.Add(new TextBlock
            {
                Text = string.Format(
                    "Sistem kamu terdeteksi menggunakan {0}. Pada versi Windows ini, engine bawaan (Windows Media) berisiko mengalami glitch, blank screen, atau flickering.\n\nKami sarankan mengunduh engine tambahan libmpv agar jauh lebih stabil.",
                    windowsVersion),
                FontSize = 12.5,
                Foreground = ShadcnUi.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 14)
            });

            var infoBox = new Border
            {
                Background = ShadcnUi.Hex("#18FFFFFF"),
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 18)
            };
            var infoStack = new StackPanel();
            infoStack.Children.Add(new TextBlock
            {
                Text = "Kelebihan mpv Engine",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.Hex("#4ADE80"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = "• Stabil di Windows 11 24H2 / 25H2 / 26H2+ tanpa flicker\n• Hardware decode GPU (D3D11VA) mulus untuk 4K/8K & Dual GPU\n• Mendukung semua format video (MP4, MKV, WebM, HEVC, AV1)",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                Margin = new Thickness(0, 0, 0, 10)
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = "Kekurangan",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.Hex("#FBBF24"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = "• Perlu unduhan tambahan sekali saja (" + MpvEngineManager.DownloadSizeLabel + ")\n• Pemakaian RAM saat aktif sedikit lebih besar (~25–45 MB)",
                FontSize = 11.5,
                Foreground = ShadcnUi.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17
            });
            infoBox.Child = infoStack;
            stack.Children.Add(infoBox);

            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var keepBtn = ShadcnUi.CreateButton(
                "Tetap pakai engine bawaan", null, ShadcnUi.Elevated, ShadcnUi.TextSecondary, ShadcnUi.MutedBg, ShadcnUi.Border, 38, 8, 12);
            keepBtn.Click += (s, e) => { AcceptedDownload = false; DialogResult = false; Close(); };
            Grid.SetColumn(keepBtn, 0);
            btnRow.Children.Add(keepBtn);

            var dlBtn = ShadcnUi.CreateButton(
                "Download (" + MpvEngineManager.DownloadSizeLabel + ")", "download", ShadcnUi.AccentDark, ShadcnUi.TextPrimary, ShadcnUi.AccentHover, ShadcnUi.AccentBorder, 38, 8, 14);
            dlBtn.Click += (s, e) => { AcceptedDownload = true; DialogResult = true; Close(); };
            Grid.SetColumn(dlBtn, 2);
            btnRow.Children.Add(dlBtn);

            stack.Children.Add(btnRow);
            card.Child = stack;
            Content = card;
        }
    }

    public class MpvDownloadProgressDialog : Window
    {
        private readonly ProgressBar _bar;
        private readonly TextBlock _statusText;
        private readonly TextBlock _pctText;
        private readonly Button _cancelBtn;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private bool _finished = false;

        public MpvDownloadProgressDialog(Window owner)
        {
            Title = "Downloading mpv Engine — LiteWall";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            if (owner != null) Owner = owner;

            var card = new Border
            {
                Background = ShadcnUi.Hex("#FA10121A"),
                BorderBrush = ShadcnUi.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(22)
            };

            var stack = new StackPanel();

            var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock
            {
                Text = "Installing mpv Engine",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.TextPrimary
            });
            _pctText = new TextBlock
            {
                Text = "0%",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = ShadcnUi.Accent
            };
            Grid.SetColumn(_pctText, 1);
            header.Children.Add(_pctText);
            stack.Children.Add(header);

            _bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Height = 8,
                Foreground = ShadcnUi.Accent,
                Background = ShadcnUi.Elevated,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 10)
            };
            stack.Children.Add(_bar);

            _statusText = new TextBlock
            {
                Text = "Preparing download...",
                FontSize = 12,
                Foreground = ShadcnUi.TextSecondary,
                Margin = new Thickness(0, 0, 0, 16)
            };
            stack.Children.Add(_statusText);

            _cancelBtn = ShadcnUi.CreateButton(
                "Cancel", null, ShadcnUi.Elevated, ShadcnUi.TextSecondary, ShadcnUi.MutedBg, ShadcnUi.Border, 34, 8, 12);
            _cancelBtn.Click += (s, e) =>
            {
                if (_finished) { Close(); return; }
                _cancelBtn.IsEnabled = false;
                _statusText.Text = "Cancelling...";
                _cts.Cancel();
            };
            stack.Children.Add(_cancelBtn);

            card.Child = stack;
            Content = card;
        }

        public void StartDownload(Action onSuccess, Action<string> onError)
        {
            MpvEngineManager.DownloadAndInstall(
                (pct, msg) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _bar.Value = pct;
                    _pctText.Text = string.Format("{0:0}%", pct);
                    _statusText.Text = msg;
                })),
                () => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _finished = true;
                    DialogResult = true;
                    Close();
                    if (onSuccess != null) onSuccess();
                })),
                err => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _finished = true;
                    DialogResult = false;
                    Close();
                    if (onError != null && err != "CANCELLED") onError(err);
                })),
                _cts.Token);
        }
    }
}
