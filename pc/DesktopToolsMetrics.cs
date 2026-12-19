using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

namespace FernSperre
{
    static partial class DesktopTools
    {
        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Total, Available, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
        }

        const double GiB = 1024.0 * 1024 * 1024;

        internal static double? Cpu(long idle, long kernel, long user)
        {
            long all = kernel + user;
            if (idle < 0 || idle > kernel || user < 0 || all <= 0) return null;
            return Math.Round((all - idle) * 100.0 / all, 1);
        }

        internal static double? Rate(long before, long after, double seconds)
        {
            if (seconds <= 0 || before < 0 || after < before) return null;
            return Math.Round((after - before) / (1024.0 * seconds), 1);
        }

        static Dictionary<string, IPInterfaceStatistics> Network()
        {
            var stats = new Dictionary<string, IPInterfaceStatistics>();
            try
            {
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel ||
                        adapter.OperationalStatus != OperationalStatus.Up) continue;
                    try { stats[adapter.Id] = adapter.GetIPStatistics(); }
                    catch (NetworkInformationException) { }
                }
            }
            catch (NetworkInformationException) { }
            return stats;
        }

        static List<Dictionary<string, object>> Disks()
        {
            var disks = new List<Dictionary<string, object>>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                    disks.Add(Json.Obj("drive", drive.Name.TrimEnd('\\'),
                        "total", Math.Round(drive.TotalSize / GiB, 2),
                        "free", Math.Round(drive.AvailableFreeSpace / GiB, 2)));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return disks;
        }

        // A hardware engine can be shared by multiple processes. Report the busiest one.
        internal static void AddEngine(Dictionary<string, double> engines, string instance, double usage)
        {
            int luid = instance == null ? -1 : instance.IndexOf("_luid_", StringComparison.Ordinal);
            if (luid < 0 || usage < 0 || usage > 100) return;
            string key = instance.Substring(luid);
            double sum;
            engines.TryGetValue(key, out sum);
            engines[key] = Math.Min(100, sum + usage);
        }

        static double? Gpu()
        {
            var engines = new Dictionary<string, double>();
            Query(@"root\cimv2", "SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",
                row => AddEngine(engines, (string)Field(row, "Name"), Convert.ToDouble(Field(row, "UtilizationPercentage"))));
            return engines.Count == 0 ? (double?)null : Math.Round(engines.Values.Max(), 1);
        }

        static readonly Probe<double?> gpu = new Probe<double?>(Gpu, 2);

        static Dictionary<string, object> Metrics()
        {
            gpu.Start();
            long idle1, kernel1, user1, idle2, kernel2, user2;
            var before = Network();
            var timer = Stopwatch.StartNew();
            bool valid = GetSystemTimes(out idle1, out kernel1, out user1);
            Thread.Sleep(300);
            double? cpu = null;
            if (GetSystemTimes(out idle2, out kernel2, out user2) && valid)
                cpu = Cpu(idle2 - idle1, kernel2 - kernel1, user2 - user1);
            var after = Network();
            double elapsed = timer.Elapsed.TotalSeconds;
            double? up = null, down = null;
            if (before.Count != 0 && before.Count == after.Count && before.Keys.All(after.ContainsKey))
            {
                down = Rate(before.Values.Sum(n => n.BytesReceived), after.Values.Sum(n => n.BytesReceived), elapsed);
                up = Rate(before.Values.Sum(n => n.BytesSent), after.Values.Sum(n => n.BytesSent), elapsed);
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            double? ram = null, total = null, used = null;
            if (GlobalMemoryStatusEx(ref memory) && memory.Total > 0 && memory.Available <= memory.Total)
            {
                ulong bytes = memory.Total - memory.Available;
                ram = Math.Round(bytes * 100.0 / memory.Total, 1);
                total = Math.Round(memory.Total / GiB, 2);
                used = Math.Round(bytes / GiB, 2);
            }
            return Json.Ok("cpu", cpu, "gpu", gpu.Read(400), "ram", ram, "ramUsed", used, "ramTotal", total,
                "down", down, "up", up, "disks", Disks());
        }
    }
}
