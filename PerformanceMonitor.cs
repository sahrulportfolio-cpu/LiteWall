using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace LiteWall
{
    public class ProcessMetricsSnapshot
    {
        public double CpuPercent { get; set; }
        public double RamWorkingSetMb { get; set; }
        public double RamPrivateMb { get; set; }
        public double GpuPercent { get; set; }
        public double VramDedicatedMb { get; set; }
        public double VramSharedMb { get; set; }
        public bool GpuCountersAvailable { get; set; }
        public int ThreadCount { get; set; }
        public int ProcessId { get; set; }
        public TimeSpan Uptime { get; set; }
    }

    /// <summary>
    /// Lightweight per-process resource sampler for LiteWall.exe only (CPU, RAM, GPU %, VRAM).
    /// Only instantiated/sampled while the Performance tab is visible; zero background overhead.
    /// </summary>
    public class LiteWallPerformanceSampler : IDisposable
    {
        private readonly int _pid;
        private readonly string _pidPrefix;
        private TimeSpan _lastCpuTime;
        private DateTime _lastSampleUtc;

        private readonly object _gpuLock = new object();
        private readonly List<PerformanceCounter> _gpuEngineCounters = new List<PerformanceCounter>();
        private readonly List<PerformanceCounter> _vramDedicatedCounters = new List<PerformanceCounter>();
        private readonly List<PerformanceCounter> _vramSharedCounters = new List<PerformanceCounter>();
        private DateTime _lastCounterRefreshUtc = DateTime.MinValue;
        private bool _gpuRefreshing = false;
        private bool _gpuSupported = true;
        private bool _disposed = false;

        public LiteWallPerformanceSampler()
        {
            using (var proc = Process.GetCurrentProcess())
            {
                _pid = proc.Id;
                _pidPrefix = "pid_" + _pid + "_";
                _lastCpuTime = proc.TotalProcessorTime;
                _lastSampleUtc = DateTime.UtcNow;
            }
        }

        public ProcessMetricsSnapshot Sample()
        {
            var snap = new ProcessMetricsSnapshot { ProcessId = _pid };

            try
            {
                using (var proc = Process.GetCurrentProcess())
                {
                    proc.Refresh();
                    DateTime now = DateTime.UtcNow;
                    TimeSpan curCpu = proc.TotalProcessorTime;
                    double elapsedMs = (now - _lastSampleUtc).TotalMilliseconds;

                    if (elapsedMs > 50)
                    {
                        double cpuDeltaMs = (curCpu - _lastCpuTime).TotalMilliseconds;
                        double cpuPct = (cpuDeltaMs / (elapsedMs * Environment.ProcessorCount)) * 100.0;
                        snap.CpuPercent = Math.Max(0.0, Math.Min(100.0, cpuPct));
                        _lastCpuTime = curCpu;
                        _lastSampleUtc = now;
                    }

                    snap.RamWorkingSetMb = proc.WorkingSet64 / (1024.0 * 1024.0);
                    snap.RamPrivateMb = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
                    snap.ThreadCount = proc.Threads.Count;
                    try { snap.Uptime = DateTime.Now - proc.StartTime; } catch { }
                }
            }
            catch { }

            if (_gpuSupported)
            {
                SampleGpuCounters(snap);
            }

            return snap;
        }

        private void SampleGpuCounters(ProcessMetricsSnapshot snap)
        {
            try
            {
                // Refresh GPU counter instances asynchronously every 8 seconds so CPU/RAM never wait
                if (!_gpuRefreshing && (DateTime.UtcNow - _lastCounterRefreshUtc).TotalSeconds >= 8.0)
                {
                    _gpuRefreshing = true;
                    System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { RefreshGpuCounterInstances(); }
                        finally
                        {
                            _lastCounterRefreshUtc = DateTime.UtcNow;
                            _gpuRefreshing = false;
                        }
                    });
                }

                lock (_gpuLock)
                {
                    double gpuSum = 0.0;
                    for (int i = 0; i < _gpuEngineCounters.Count; i++)
                    {
                        try { gpuSum += _gpuEngineCounters[i].NextValue(); } catch { }
                    }

                    double dedBytes = 0.0;
                    for (int i = 0; i < _vramDedicatedCounters.Count; i++)
                    {
                        try { dedBytes += _vramDedicatedCounters[i].NextValue(); } catch { }
                    }

                    double shBytes = 0.0;
                    for (int i = 0; i < _vramSharedCounters.Count; i++)
                    {
                        try { shBytes += _vramSharedCounters[i].NextValue(); } catch { }
                    }

                    snap.GpuPercent = Math.Max(0.0, Math.Min(100.0, gpuSum));
                    snap.VramDedicatedMb = Math.Max(0.0, dedBytes / (1024.0 * 1024.0));
                    snap.VramSharedMb = Math.Max(0.0, shBytes / (1024.0 * 1024.0));
                    snap.GpuCountersAvailable = _gpuEngineCounters.Count > 0 || _vramDedicatedCounters.Count > 0;
                }
            }
            catch
            {
                _gpuSupported = false;
                snap.GpuCountersAvailable = false;
            }
        }

        private void RefreshGpuCounterInstances()
        {
            var newEng = new List<PerformanceCounter>();
            var newDed = new List<PerformanceCounter>();
            var newSh = new List<PerformanceCounter>();

            try
            {
                if (PerformanceCounterCategory.Exists("GPU Engine"))
                {
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    var names = cat.GetInstanceNames()
                        .Where(n => n.StartsWith(_pidPrefix, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var name in names)
                    {
                        try
                        {
                            var pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, true);
                            pc.NextValue();
                            newEng.Add(pc);
                        }
                        catch { }
                    }
                }
            }
            catch
            {
                _gpuSupported = false;
            }

            if (_gpuSupported)
            {
                try
                {
                    if (PerformanceCounterCategory.Exists("GPU Process Memory"))
                    {
                        var cat = new PerformanceCounterCategory("GPU Process Memory");
                        var names = cat.GetInstanceNames()
                            .Where(n => n.StartsWith(_pidPrefix, StringComparison.OrdinalIgnoreCase))
                            .ToList();

                        foreach (var name in names)
                        {
                            try
                            {
                                var ded = new PerformanceCounter("GPU Process Memory", "Dedicated Usage", name, true);
                                ded.NextValue();
                                newDed.Add(ded);
                            }
                            catch { }
                            try
                            {
                                var sh = new PerformanceCounter("GPU Process Memory", "Shared Usage", name, true);
                                sh.NextValue();
                                newSh.Add(sh);
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            lock (_gpuLock)
            {
                if (_disposed)
                {
                    foreach (var c in newEng) { try { c.Dispose(); } catch { } }
                    foreach (var c in newDed) { try { c.Dispose(); } catch { } }
                    foreach (var c in newSh) { try { c.Dispose(); } catch { } }
                    return;
                }
                DisposeGpuCountersLocked();
                _gpuEngineCounters.AddRange(newEng);
                _vramDedicatedCounters.AddRange(newDed);
                _vramSharedCounters.AddRange(newSh);
            }
        }

        private void DisposeGpuCountersLocked()
        {
            foreach (var c in _gpuEngineCounters) { try { c.Dispose(); } catch { } }
            foreach (var c in _vramDedicatedCounters) { try { c.Dispose(); } catch { } }
            foreach (var c in _vramSharedCounters) { try { c.Dispose(); } catch { } }
            _gpuEngineCounters.Clear();
            _vramDedicatedCounters.Clear();
            _vramSharedCounters.Clear();
        }

        public void Dispose()
        {
            lock (_gpuLock)
            {
                if (_disposed) return;
                _disposed = true;
                DisposeGpuCountersLocked();
            }
        }
    }
}
