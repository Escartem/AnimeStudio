using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace AnimeStudio.GUI.Core
{
    // per second, null when the platform doesn't give them
    public readonly record struct ResourceSample(
        double? CpuTotal, double CpuProcess,
        ulong? RamTotal, ulong? RamUsed, long RamProcess,
        double? IoTotal, double? IoProcess);

    // has its own thread, a busy thread pool would delay it
    public sealed partial class ResourceMonitor : IDisposable
    {
        private readonly Thread thread;
        private readonly ManualResetEventSlim stopping = new();
        private readonly int interval;
        private readonly Process process = Process.GetCurrentProcess();
        private readonly Stopwatch clock = new();

        private TimeSpan lastProcessCpu;
        private ulong lastIdle, lastBusy;
        private ulong? lastProcessIo;
        private ulong? lastDiskBytes;
        private nint diskQuery, diskCounter;

        public event Action<ResourceSample> Sampled;

        public ResourceMonitor(int intervalMs = 500)
        {
            interval = intervalMs;
            thread = new Thread(Run) { IsBackground = true, Name = "Resource monitor", Priority = ThreadPriority.AboveNormal };
        }

        public void Start() => thread.Start();

        public void Dispose()
        {
            stopping.Set();
            if (thread.IsAlive)
                thread.Join(2000);
            if (diskQuery != 0)
                PdhCloseQuery(diskQuery);
            stopping.Dispose();
        }

        private void Run()
        {
            try
            {
                Prime();
            }
            catch (Exception e)
            {
                Logger.Verbose($"Resource monitor: {e.Message}");
            }
            while (!stopping.Wait(interval))
            {
                try
                {
                    Sampled?.Invoke(Sample());
                }
                catch (Exception e)
                {
                    Logger.Verbose($"Resource monitor: {e.Message}");
                }
            }
        }

        private void Prime()
        {
            clock.Start();
            process.Refresh();
            lastProcessCpu = process.TotalProcessorTime;
            if (SystemCpuTimes() is { } times)
                (lastIdle, lastBusy) = times;
            lastProcessIo = ProcessIo();
            if (OperatingSystem.IsWindows())
                OpenDiskCounter();
            else
                lastDiskBytes = LinuxDiskBytes();
        }

        private ResourceSample Sample()
        {
            var seconds = Math.Max(clock.Elapsed.TotalSeconds, 0.001);
            clock.Restart();

            process.Refresh();
            var processCpu = process.TotalProcessorTime;
            var cpuProcess = (processCpu - lastProcessCpu).TotalSeconds / seconds / Environment.ProcessorCount * 100;
            lastProcessCpu = processCpu;

            double? cpuTotal = null;
            if (SystemCpuTimes() is { } times)
            {
                var busy = times.Busy - lastBusy;
                var all = busy + (times.Idle - lastIdle);
                cpuTotal = all > 0 ? busy * 100.0 / all : 0;
                (lastIdle, lastBusy) = times;
            }

            var (ramTotal, ramAvailable) = SystemMemory();
            ulong? ramUsed = ramTotal is { } total && ramAvailable is { } available ? total - available : null;

            double? ioProcess = null;
            var io = ProcessIo();
            if (io is { } now && lastProcessIo is { } before)
                ioProcess = (now - before) / seconds;
            lastProcessIo = io;

            double? ioTotal = null;
            if (OperatingSystem.IsWindows())
            {
                ioTotal = DiskBytesPerSecond();
            }
            else if (LinuxDiskBytes() is { } disk)
            {
                if (lastDiskBytes is { } previous)
                    ioTotal = (disk - previous) / seconds;
                lastDiskBytes = disk;
            }

            return new ResourceSample(cpuTotal, Math.Clamp(cpuProcess, 0, 100), ramTotal, ramUsed, process.WorkingSet64, ioTotal, ioProcess);
        }

        #region Windows
        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
            public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PdhValue
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetProcessIoCounters(nint process, out IoCounters counters);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

        [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint PdhOpenQuery(string source, nint data, out nint query);

        [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint PdhAddEnglishCounter(nint query, string path, nint data, out nint counter);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhCollectQueryData(nint query);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PdhValue value);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhCloseQuery(nint query);

        private const uint PdhFormatDouble = 0x200;

        private void OpenDiskCounter()
        {
            if (PdhOpenQuery(null, 0, out var query) != 0)
                return;
            if (PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\Disk Bytes/sec", 0, out var counter) != 0)
            {
                PdhCloseQuery(query);
                return;
            }
            PdhCollectQueryData(query);
            diskQuery = query;
            diskCounter = counter;
        }

        private double? DiskBytesPerSecond()
        {
            if (diskQuery == 0 || PdhCollectQueryData(diskQuery) != 0)
                return null;
            return PdhGetFormattedCounterValue(diskCounter, PdhFormatDouble, out _, out var value) == 0 ? value.Value : null;
        }
        #endregion

        #region Platform
        private static (ulong Idle, ulong Busy)? SystemCpuTimes()
        {
            if (OperatingSystem.IsWindows())
            {
                // kernel time includes idle time
                return GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user - idle) : null;
            }
            if (OperatingSystem.IsLinux())
            {
                var parts = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(ulong.Parse).ToArray();
                var idle = parts[3] + (parts.Length > 4 ? parts[4] : 0);
                return (idle, parts.Aggregate(0UL, (a, b) => a + b) - idle);
            }
            return null;
        }

        private ulong? ProcessIo()
        {
            if (OperatingSystem.IsWindows())
                return GetProcessIoCounters(process.Handle, out var counters) ? counters.ReadTransferCount + counters.WriteTransferCount : null;
            if (OperatingSystem.IsLinux())
            {
                ulong total = 0;
                foreach (var line in File.ReadLines("/proc/self/io"))
                {
                    if (line.StartsWith("rchar:") || line.StartsWith("wchar:"))
                        total += ulong.Parse(line[6..].Trim());
                }
                return total;
            }
            return null;
        }

        private static (ulong? Total, ulong? Available) SystemMemory()
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                return GlobalMemoryStatusEx(ref status) ? (status.ullTotalPhys, status.ullAvailPhys) : (null, null);
            }
            if (OperatingSystem.IsLinux())
            {
                ulong? Read(string name) => File.ReadLines("/proc/meminfo").Where(x => x.StartsWith(name)).Select(x => (ulong?)ulong.Parse(x[name.Length..].Trim().Split(' ')[0]) * 1024).FirstOrDefault();
                return (Read("MemTotal:"), Read("MemAvailable:"));
            }
            return ((ulong)GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, null);
        }

        // whole disks only, in 512 byte sectors
        private static ulong? LinuxDiskBytes()
        {
            if (!OperatingSystem.IsLinux())
                return null;
            ulong sectors = 0;
            foreach (var line in File.ReadLines("/proc/diskstats"))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 10 || !Directory.Exists($"/sys/block/{parts[2]}") || parts[2].StartsWith("loop"))
                    continue;
                sectors += ulong.Parse(parts[5]) + ulong.Parse(parts[9]);
            }
            return sectors * 512;
        }
        #endregion
    }
}
