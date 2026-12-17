using System;
using System.IO;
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

    public class AppConfig
    {
        public string VideoPath { get; set; }
        public AutoPauseMode AutoPause { get; set; }
        public VideoStretchMode Stretch { get; set; }
        public double Volume { get; set; }
        public bool IsMuted { get; set; }
        public bool PauseOnBattery { get; set; }
        public bool FreeVramOnPause { get; set; }
        public bool StartWithWindows { get; set; }

        public AppConfig()
        {
            VideoPath = "";
            AutoPause = AutoPauseMode.FullscreenOnly;
            Stretch = VideoStretchMode.UniformToFill;
            Volume = 0.0; // Muted by default
            IsMuted = true;
            PauseOnBattery = false;
            FreeVramOnPause = true;
            StartWithWindows = false;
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
                    "Volume=" + cfg.Volume.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                    "IsMuted=" + cfg.IsMuted.ToString(),
                    "PauseOnBattery=" + cfg.PauseOnBattery.ToString(),
                    "FreeVramOnPause=" + cfg.FreeVramOnPause.ToString()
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
}
