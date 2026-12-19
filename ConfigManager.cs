using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace LiteWall
{
    public enum AutoPauseMode
    {
        FullscreenOnly = 0,
        FullscreenOrMaximized = 1,
        Off = 2
    }

    public enum VideoStretchMode
    {
        UniformToFill = 0, // Fill screen, crop edges (no black bars)
        Uniform = 1,       // Fit inside screen (letterbox)
        Fill = 2           // Stretch to fill
    }

    public enum MultiMonitorMode
    {
        PrimaryOnly = 0, // Single primary monitor
        Duplicate = 1,   // Same video duplicated on up to 4 monitors
        Span = 2         // Single continuous video spanning up to 4 monitors
    }

    public enum MonitorOrientation
    {
        Auto = 0,            // Match monitor aspect (0 deg upright)
        Landscape = 1,       // Force Landscape (0 deg)
        Portrait = 2,        // Rotate 90 deg clockwise (Portrait)
        PortraitFlipped = 3  // Rotate 270 deg / -90 deg (Portrait)
    }

    public enum DesktopRenderMode
    {
        Auto = 0,              // WorkerW (Win10/11 21H2-23H2) or Progman Raised Desktop (Win11 24H2-26H2+)
        SafeLayered = 1,       // Behind icons with SoftwareOnly layered rendering (fixes D3D9 layered black/invisible)
        UniversalOverlay = 2   // Click-through HWND_BOTTOM overlay (guaranteed visible on all Win10/11 builds)
    }

    public enum VideoEngineMode
    {
        Default = 0, // Built-in Windows Media (WPF MediaElement, zero extra download)
        Mpv = 1      // Native libmpv GPU engine (recommended for Win11 24H2+, all codecs)
    }

    public class AppConfig
    {
        public const int MaxMonitors = 4;

        public string VideoPath { get; set; }
        public AutoPauseMode AutoPause { get; set; }
        public VideoStretchMode Stretch { get; set; }
        public MultiMonitorMode MonitorMode { get; set; }
        public MonitorOrientation[] MonitorOrientations { get; set; }
        public List<string> MonitorOrder { get; set; }
        public DesktopRenderMode RenderMode { get; set; }
        public VideoEngineMode VideoEngine { get; set; }
        public bool PromptedMpvEngine { get; set; }
        public double Volume { get; set; }
        public bool IsMuted { get; set; }
        public bool PauseOnBattery { get; set; }
        public bool FreeVramOnPause { get; set; }
        public bool EnableGlassmorphism { get; set; }
        public bool StartWithWindows { get; set; }

        public AppConfig()
        {
            VideoPath = "";
            AutoPause = AutoPauseMode.FullscreenOnly;
            Stretch = VideoStretchMode.UniformToFill;
            MonitorMode = MultiMonitorMode.PrimaryOnly;
            RenderMode = DesktopRenderMode.Auto;
            VideoEngine = VideoEngineMode.Default;
            PromptedMpvEngine = false;
            MonitorOrientations = new[]
            {
                MonitorOrientation.Auto,
                MonitorOrientation.Auto,
                MonitorOrientation.Auto,
                MonitorOrientation.Auto
            };
            MonitorOrder = new List<string>();
            Volume = 0.0; // Muted by default
            IsMuted = true;
            PauseOnBattery = false;
            FreeVramOnPause = true;
            EnableGlassmorphism = true;
            StartWithWindows = false;
        }

        public MonitorOrientation GetOrientation(int index)
        {
            if (MonitorOrientations == null || index < 0 || index >= MonitorOrientations.Length)
                return MonitorOrientation.Auto;
            return MonitorOrientations[index];
        }

        public void SetOrientation(int index, MonitorOrientation value)
        {
            if (MonitorOrientations == null || MonitorOrientations.Length < MaxMonitors)
            {
                var next = new MonitorOrientation[MaxMonitors];
                if (MonitorOrientations != null)
                {
                    for (int i = 0; i < Math.Min(MonitorOrientations.Length, MaxMonitors); i++)
                        next[i] = MonitorOrientations[i];
                }
                MonitorOrientations = next;
            }
            if (index >= 0 && index < MonitorOrientations.Length)
                MonitorOrientations[index] = value;
        }
    }

    public static class ConfigManager
    {
        private const string AppName = "LiteWall";
        private static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
        private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.ini");
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (File.Exists(ConfigPath))
                {
                    foreach (var rawLine in File.ReadAllLines(ConfigPath))
                    {
                        var line = rawLine.Trim();
                        if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();

                        switch (key)
                        {
                            case "VideoPath":
                                cfg.VideoPath = val;
                                break;
                            case "AutoPause":
                                AutoPauseMode ap;
                                if (Enum.TryParse(val, out ap)) cfg.AutoPause = ap;
                                break;
                            case "Stretch":
                                VideoStretchMode sm;
                                if (Enum.TryParse(val, out sm)) cfg.Stretch = sm;
                                break;
                            case "MonitorMode":
                                MultiMonitorMode mm;
                                if (Enum.TryParse(val, out mm)) cfg.MonitorMode = mm;
                                break;
                            case "RenderMode":
                                DesktopRenderMode rm;
                                if (Enum.TryParse(val, out rm)) cfg.RenderMode = rm;
                                break;
                            case "VideoEngine":
                                VideoEngineMode ve;
                                if (Enum.TryParse(val, out ve)) cfg.VideoEngine = ve;
                                break;
                            case "PromptedMpvEngine":
                                bool promptedMpv;
                                if (bool.TryParse(val, out promptedMpv)) cfg.PromptedMpvEngine = promptedMpv;
                                break;
                            case "Monitor1Orientation":
                                MonitorOrientation o1;
                                if (Enum.TryParse(val, out o1)) cfg.SetOrientation(0, o1);
                                break;
                            case "Monitor2Orientation":
                                MonitorOrientation o2;
                                if (Enum.TryParse(val, out o2)) cfg.SetOrientation(1, o2);
                                break;
                            case "Monitor3Orientation":
                                MonitorOrientation o3;
                                if (Enum.TryParse(val, out o3)) cfg.SetOrientation(2, o3);
                                break;
                            case "Monitor4Orientation":
                                MonitorOrientation o4;
                                if (Enum.TryParse(val, out o4)) cfg.SetOrientation(3, o4);
                                break;
                            case "MonitorOrder":
                                cfg.MonitorOrder = val.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(s => s.Trim())
                                    .Where(s => !string.IsNullOrEmpty(s))
                                    .Distinct(StringComparer.OrdinalIgnoreCase)
                                    .Take(AppConfig.MaxMonitors)
                                    .ToList();
                                break;
                            case "Volume":
                                double vol;
                                if (double.TryParse(val, System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out vol))
                                    cfg.Volume = Math.Max(0.0, Math.Min(1.0, vol));
                                break;
                            case "IsMuted":
                                bool muted;
                                if (bool.TryParse(val, out muted)) cfg.IsMuted = muted;
                                break;
                            case "PauseOnBattery":
                                bool bat;
                                if (bool.TryParse(val, out bat)) cfg.PauseOnBattery = bat;
                                break;
                            case "FreeVramOnPause":
                                bool freeVram;
                                if (bool.TryParse(val, out freeVram)) cfg.FreeVramOnPause = freeVram;
                                break;
                            case "EnableGlassmorphism":
                                bool glass;
                                if (bool.TryParse(val, out glass)) cfg.EnableGlassmorphism = glass;
                                break;
                        }
                    }
                }
            }
            catch
            {
                // Fallback to defaults if config is corrupted
            }

            cfg.StartWithWindows = IsStartupEnabled();
            return cfg;
        }

        public static void Save(AppConfig cfg)
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var lines = new[]
                {
                    "# LiteWall Configuration",
                    "VideoPath=" + (cfg.VideoPath ?? ""),
                    "AutoPause=" + cfg.AutoPause.ToString(),
                    "Stretch=" + cfg.Stretch.ToString(),
                    "MonitorMode=" + cfg.MonitorMode.ToString(),
                    "RenderMode=" + cfg.RenderMode.ToString(),
                    "VideoEngine=" + cfg.VideoEngine.ToString(),
                    "PromptedMpvEngine=" + cfg.PromptedMpvEngine.ToString(),
                    "Monitor1Orientation=" + cfg.GetOrientation(0).ToString(),
                    "Monitor2Orientation=" + cfg.GetOrientation(1).ToString(),
                    "Monitor3Orientation=" + cfg.GetOrientation(2).ToString(),
                    "Monitor4Orientation=" + cfg.GetOrientation(3).ToString(),
                    "MonitorOrder=" + (cfg.MonitorOrder != null ? string.Join("|", cfg.MonitorOrder) : ""),
                    "Volume=" + cfg.Volume.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                    "IsMuted=" + cfg.IsMuted.ToString(),
                    "PauseOnBattery=" + cfg.PauseOnBattery.ToString(),
                    "FreeVramOnPause=" + cfg.FreeVramOnPause.ToString(),
                    "EnableGlassmorphism=" + cfg.EnableGlassmorphism.ToString()
                };
                File.WriteAllLines(ConfigPath, lines);
            }
            catch
            {
                // Ignore IO errors
            }

            SetStartup(cfg.StartWithWindows);
        }

        public static bool IsStartupEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    return key.GetValue(AppName) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetStartup(bool enable)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                        key.SetValue(AppName, "\"" + exePath + "\" --minimized");
                    }
                    else
                    {
                        if (key.GetValue(AppName) != null)
                            key.DeleteValue(AppName, false);
                    }
                }
            }
            catch
            {
                // Ignore registry permission errors
            }
        }
    }

    public class LibraryItem
    {
        public string FilePath { get; set; }
        public bool IsFavorite { get; set; }
        public DateTime AddedUtc { get; set; }

        public string DisplayTitle
        {
            get
            {
                try
                {
                    string name = Path.GetFileNameWithoutExtension(FilePath);
                    if (string.IsNullOrWhiteSpace(name)) return FilePath ?? "Video";
                    return name.Replace('-', ' ').Replace('_', ' ');
                }
                catch
                {
                    return FilePath ?? "Video";
                }
            }
        }
    }

    public static class LibraryManager
    {
        private static readonly string LibraryDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteWall");
        private static readonly string LibraryPath = Path.Combine(LibraryDir, "library.tsv");

        public static List<LibraryItem> Load(string seedVideoPath)
        {
            var items = new List<LibraryItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (File.Exists(LibraryPath))
                {
                    foreach (var raw in File.ReadAllLines(LibraryPath))
                    {
                        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("#")) continue;
                        var parts = raw.Split('\t');
                        if (parts.Length < 1) continue;

                        string path = parts[0].Trim();
                        if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                        string full = Path.GetFullPath(path);
                        if (!seen.Add(full)) continue;

                        bool fav = parts.Length >= 2 && parts[1].Trim() == "1";
                        DateTime added = DateTime.UtcNow;
                        if (parts.Length >= 3)
                        {
                            long ticks;
                            if (long.TryParse(parts[2].Trim(), out ticks))
                                added = new DateTime(ticks, DateTimeKind.Utc);
                        }

                        items.Add(new LibraryItem
                        {
                            FilePath = full,
                            IsFavorite = fav,
                            AddedUtc = added
                        });
                    }
                }
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(seedVideoPath) && File.Exists(seedVideoPath))
            {
                string fullSeed = Path.GetFullPath(seedVideoPath);
                if (seen.Add(fullSeed))
                {
                    items.Insert(0, new LibraryItem
                    {
                        FilePath = fullSeed,
                        IsFavorite = false,
                        AddedUtc = DateTime.UtcNow
                    });
                    Save(items);
                }
            }

            return items;
        }

        public static void Save(IEnumerable<LibraryItem> items)
        {
            try
            {
                Directory.CreateDirectory(LibraryDir);
                var lines = new List<string> { "# LiteWall Video Library (Path<TAB>Favorite<TAB>AddedTicks)" };
                foreach (var item in items)
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.FilePath)) continue;
                    lines.Add(string.Format("{0}\t{1}\t{2}",
                        item.FilePath,
                        item.IsFavorite ? "1" : "0",
                        item.AddedUtc.Ticks));
                }
                File.WriteAllLines(LibraryPath, lines);
            }
            catch { }
        }

        public static LibraryItem AddOrGet(List<LibraryItem> items, string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            string full = Path.GetFullPath(filePath);
            var existing = items.FirstOrDefault(i => string.Equals(i.FilePath, full, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            var item = new LibraryItem
            {
                FilePath = full,
                IsFavorite = false,
                AddedUtc = DateTime.UtcNow
            };
            items.Insert(0, item);
            Save(items);
            return item;
        }

        public static LibraryItem ReplacePath(List<LibraryItem> items, string oldPath, string newPath)
        {
            if (items == null || string.IsNullOrWhiteSpace(newPath) || !File.Exists(newPath))
                return null;

            string fullNew = Path.GetFullPath(newPath);
            string fullOld = string.IsNullOrWhiteSpace(oldPath) ? "" : Path.GetFullPath(oldPath);

            int oldIdx = -1;
            int existingNewIdx = -1;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] == null || string.IsNullOrWhiteSpace(items[i].FilePath)) continue;
                if (!string.IsNullOrEmpty(fullOld) &&
                    string.Equals(items[i].FilePath, fullOld, StringComparison.OrdinalIgnoreCase))
                {
                    if (oldIdx < 0) oldIdx = i;
                }
                if (string.Equals(items[i].FilePath, fullNew, StringComparison.OrdinalIgnoreCase))
                {
                    if (existingNewIdx < 0) existingNewIdx = i;
                }
            }

            LibraryItem kept;
            if (oldIdx >= 0)
            {
                kept = items[oldIdx];
                if (existingNewIdx >= 0 && existingNewIdx != oldIdx)
                {
                    kept.IsFavorite = kept.IsFavorite || items[existingNewIdx].IsFavorite;
                }
                kept.FilePath = fullNew;
            }
            else if (existingNewIdx >= 0)
            {
                kept = items[existingNewIdx];
            }
            else
            {
                kept = new LibraryItem
                {
                    FilePath = fullNew,
                    IsFavorite = false,
                    AddedUtc = DateTime.UtcNow
                };
                items.Insert(0, kept);
            }

            // Remove any duplicate entries pointing to oldPath or newPath
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(items[i], kept)) continue;
                if (items[i] == null || string.IsNullOrWhiteSpace(items[i].FilePath)) continue;
                if (string.Equals(items[i].FilePath, fullNew, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(fullOld) &&
                     string.Equals(items[i].FilePath, fullOld, StringComparison.OrdinalIgnoreCase)))
                {
                    items.RemoveAt(i);
                }
            }

            Save(items);
            return kept;
        }
    }

    public class WallpaperSiteItem
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public string Description { get; set; }
        public string Tag { get; set; }
        public string EmbeddedImageName { get; set; }
        public bool IsCustom { get; set; }
    }

    public static class SiteManager
    {
        private static readonly string SitesDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteWall");
        private static readonly string SitesPath = Path.Combine(SitesDir, "custom_sites.tsv");

        public static List<WallpaperSiteItem> GetBuiltInSites()
        {
            return new List<WallpaperSiteItem>
            {
                new WallpaperSiteItem
                {
                    Name = "MotionBGs",
                    Url = "https://motionbgs.com",
                    Description = "Curated 4K animated loops, anime, cyberpunk & minimalist live backgrounds.",
                    Tag = "4K Live",
                    EmbeddedImageName = "site_motionbgs.jpg",
                    IsCustom = false
                },
                new WallpaperSiteItem
                {
                    Name = "MoeWalls",
                    Url = "https://moewalls.com",
                    Description = "Massive collection of free HD & 4K anime, gaming, and aesthetic MP4 wallpapers.",
                    Tag = "Anime & Gaming",
                    EmbeddedImageName = "site_moewalls.jpg",
                    IsCustom = false
                },
                new WallpaperSiteItem
                {
                    Name = "LiveWallpapers4Free",
                    Url = "https://livewallpapers4free.com",
                    Description = "Free desktop live wallpapers across sci-fi, nature, abstract & fantasy genres.",
                    Tag = "Free 4K",
                    EmbeddedImageName = "site_livewallpapers4free.jpg",
                    IsCustom = false
                },
                new WallpaperSiteItem
                {
                    Name = "Backiee",
                    Url = "https://backiee.com",
                    Description = "High-resolution 4K, 5K & ultrawide wallpapers with community collections.",
                    Tag = "4K / Ultrawide",
                    EmbeddedImageName = "site_backiee.jpg",
                    IsCustom = false
                }
            };
        }

        public static List<WallpaperSiteItem> LoadCustomSites()
        {
            var list = new List<WallpaperSiteItem>();
            try
            {
                if (File.Exists(SitesPath))
                {
                    foreach (var raw in File.ReadAllLines(SitesPath))
                    {
                        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("#")) continue;
                        var parts = raw.Split('\t');
                        if (parts.Length < 2) continue;
                        string name = parts[0].Trim();
                        string url = NormalizeUrl(parts[1].Trim());
                        if (string.IsNullOrEmpty(url)) continue;
                        list.Add(new WallpaperSiteItem
                        {
                            Name = string.IsNullOrEmpty(name) ? GetHostLabel(url) : name,
                            Url = url,
                            Description = "Custom wallpaper website added by you.",
                            Tag = "Custom",
                            EmbeddedImageName = null,
                            IsCustom = true
                        });
                    }
                }
            }
            catch { }
            return list;
        }

        public static void SaveCustomSites(IEnumerable<WallpaperSiteItem> customSites)
        {
            try
            {
                Directory.CreateDirectory(SitesDir);
                var lines = new List<string> { "# LiteWall Custom Wallpaper Websites (Name<TAB>Url)" };
                foreach (var s in customSites)
                {
                    if (s == null || !s.IsCustom || string.IsNullOrWhiteSpace(s.Url)) continue;
                    lines.Add((s.Name ?? "").Replace('\t', ' ') + "\t" + s.Url.Trim());
                }
                File.WriteAllLines(SitesPath, lines);
            }
            catch { }
        }

        public static string NormalizeUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                s = "https://" + s;
            }
            Uri uri;
            if (Uri.TryCreate(s, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return uri.AbsoluteUri;
            }
            return null;
        }

        public static string GetHostLabel(string url)
        {
            try
            {
                var uri = new Uri(url);
                return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                    ? uri.Host.Substring(4)
                    : uri.Host;
            }
            catch
            {
                return url;
            }
        }
    }
}
