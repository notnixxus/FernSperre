using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace FernSperre
{
    /// System monitor in the service (as SYSTEM): CPU, memory, network, GPU, drives and their health.
    /// Cheap values are sampled every 2 s all the time (the last 2 minutes are kept for the charts and the
    /// network for the sleep timer). The expensive ones (GPU counters, nvidia-smi, disk health) only while
    /// a phone is looking.
    /// Not here on purpose: CPU temperature and fan speeds. Windows has no general interface for them; reading
    /// them takes a kernel driver (WinRing0 and the like), which Microsoft blocks as a known vulnerable driver.
    static class SysMon
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

        const int StepMs = 2000, HistLen = 60, WatchMs = 60000;

        static readonly object l = new object();
        static Timer timer;
        static int busy;
        static long lastAsked;

        static long pIdle, pKernel, pUser;
        static long pRx, pTx, pNetAt;
        static double cpu = -1, gpu = -1;
        static long rxRate = -1, txRate = -1;
        static ulong memTotal, memUsed;
        static readonly Queue<double>[] hist = { new Queue<double>(), new Queue<double>(), new Queue<double>(), new Queue<double>(), new Queue<double>() };
        const int HCpu = 0, HRam = 1, HRx = 2, HTx = 3, HGpu = 4;

        public static void Start()
        {
            if (timer == null) timer = new Timer(_ => Sample(), null, 0, StepMs);
        }

        public static void Stop()
        {
            if (timer != null) timer.Dispose();
            timer = null;
        }

        /// Bytes per second in and out together; -1 = not known yet.
        public static long NetRate()
        {
            lock (l) return rxRate < 0 ? -1 : rxRate + txRate;
        }

        static bool Watched { get { return K.NowMs() - Interlocked.Read(ref lastAsked) < WatchMs; } }

        static void Push(int which, double v)
        {
            var q = hist[which];
            q.Enqueue(Math.Round(v, 1));
            while (q.Count > HistLen) q.Dequeue();
        }

        static void Sample()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0) return;
            try
            {
                long now = K.NowMs();
                long idle, kernel, user;
                double c = -1;
                if (GetSystemTimes(out idle, out kernel, out user))
                {
                    long dI = idle - pIdle, dT = (kernel - pKernel) + (user - pUser); // kernel time includes idle time
                    if (pKernel != 0 && dT > 0) c = Math.Max(0, Math.Min(100, 100.0 * (dT - dI) / dT));
                    pIdle = idle; pKernel = kernel; pUser = user;
                }
                var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                bool memOk = GlobalMemoryStatusEx(ref m);
                long rx, tx;
                bool netOk = NetBytes(out rx, out tx);
                double g = Watched ? GpuLoad() : -1;
                lock (l)
                {
                    if (c >= 0) { cpu = c; Push(HCpu, c); }
                    if (memOk)
                    {
                        memTotal = m.ullTotalPhys;
                        memUsed = m.ullTotalPhys - m.ullAvailPhys;
                        Push(HRam, memTotal == 0 ? 0 : 100.0 * memUsed / memTotal);
                    }
                    if (netOk && pNetAt != 0 && now > pNetAt)
                    {
                        double sec = (now - pNetAt) / 1000.0;
                        rxRate = (long)(Math.Max(0, rx - pRx) / sec);
                        txRate = (long)(Math.Max(0, tx - pTx) / sec);
                        Push(HRx, rxRate / 1024.0);
                        Push(HTx, txRate / 1024.0);
                    }
                    if (netOk) { pRx = rx; pTx = tx; pNetAt = now; }
                    gpu = g;
                    Push(HGpu, g);
                }
                if (Watched)
                {
                    if (now - nvAt > 5000) Nvidia();
                    if (now - physAt > 10 * 60000) Physical();
                }
            }
            catch (Exception ex) { Log.W("Systemmonitor: " + ex.Message); }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        static readonly Regex Virtual = new Regex("virtual|hyper-v|vethernet|vmware|virtualbox|tap-|tailscale|wintun|wireguard|loopback|bluetooth|isatap|teredo",
                                                  RegexOptions.IgnoreCase);

        static bool NetBytes(out long rx, out long tx)
        {
            rx = tx = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    var t = ni.NetworkInterfaceType;
                    if (t == NetworkInterfaceType.Loopback || t == NetworkInterfaceType.Tunnel) continue;
                    if (Virtual.IsMatch(ni.Description + " " + ni.Name)) continue; // tunnels would count every byte twice
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
                return true;
            }
            catch { return false; }
        }

        // ---------------- GPU load from Windows' own counters (as in the task manager), any vendor
        static Dictionary<string, CounterSample> gpuPrev;
        static bool gpuMissing;

        static double GpuLoad()
        {
            if (gpuMissing) return -1;
            try
            {
                if (!PerformanceCounterCategory.Exists("GPU Engine")) { gpuMissing = true; return -1; }
                var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
                var col = data["Utilization Percentage"];
                if (col == null) return -1;
                var cur = new Dictionary<string, CounterSample>();
                foreach (InstanceData d in col.Values) cur[d.InstanceName] = d.Sample;
                double load = -1;
                if (gpuPrev != null)
                {
                    // instance: pid_1234_luid_0x0000_0x0000D1F2_phys_0_eng_0_engtype_3D -> add up per adapter + engine type
                    var sum = new Dictionary<string, double>();
                    foreach (var kv in cur)
                    {
                        CounterSample old;
                        if (!gpuPrev.TryGetValue(kv.Key, out old)) continue;
                        var mm = Regex.Match(kv.Key, @"luid_(\w+?_\w+?)_phys.*engtype_(.+)$");
                        if (!mm.Success) continue;
                        string key = mm.Groups[1].Value + "|" + mm.Groups[2].Value;
                        double v = CounterSample.Calculate(old, kv.Value);
                        if (double.IsNaN(v) || v < 0) continue;
                        double s;
                        sum.TryGetValue(key, out s);
                        sum[key] = s + v;
                    }
                    load = sum.Count == 0 ? 0 : Math.Min(100, sum.Values.Max());
                }
                gpuPrev = cur;
                return load;
            }
            catch { gpuMissing = true; return -1; }
        }

        // ---------------- NVIDIA: temperature, fan, memory, power (nvidia-smi comes with the driver)
        static long nvAt;
        static List<Dictionary<string, object>> nv = new List<Dictionary<string, object>>();

        static string NvidiaSmi()
        {
            foreach (var p in new[]
            {
                Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvidia-smi.exe")
            })
                if (File.Exists(p)) return p;
            return null;
        }

        static double? Num(string s)
        {
            double d;
            return double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? (double?)Math.Round(d, 1) : null;
        }

        static void Nvidia()
        {
            nvAt = K.NowMs();
            string exe = NvidiaSmi();
            if (exe == null) { lock (l) nv = new List<Dictionary<string, object>>(); nvAt = K.NowMs() + 5 * 60000; return; }
            try
            {
                var psi = new ProcessStartInfo(exe, "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,fan.speed,power.draw --format=csv,noheader,nounits")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } return; }
                    var list = new List<Dictionary<string, object>>();
                    foreach (var line in outTask.Result.Split('\n'))
                    {
                        var f = line.Split(',');
                        if (f.Length < 7) continue;
                        list.Add(Json.Obj("name", f[0].Trim(), "temp", Num(f[1]), "load", Num(f[2]), "memUsed", Num(f[3]), "memTotal", Num(f[4]),
                                          "fan", Num(f[5]), "power", Num(f[6])));
                    }
                    lock (l) nv = list;
                }
            }
            catch { }
        }

        // ---------------- names (once)
        static string cpuName, gpuNames;

        static string CpuName()
        {
            if (cpuName != null) return cpuName;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    cpuName = Regex.Replace(((k == null ? null : k.GetValue("ProcessorNameString")) as string ?? "").Trim(), @"\s+", " ");
            }
            catch { cpuName = ""; }
            return cpuName;
        }

        static string GpuNames()
        {
            if (gpuNames != null) return gpuNames;
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                    gpuNames = string.Join(", ", s.Get().Cast<ManagementObject>().Select(o => (o["Name"] as string ?? "").Trim())
                                                  .Where(n => n.Length > 0 && !n.Contains("Basic Display") && !n.Contains("Remote")));
            }
            catch { gpuNames = ""; }
            return gpuNames;
        }

        // ---------------- drives and their health (Windows' storage management, as in "Get-PhysicalDisk")
        static long physAt;
        static List<Dictionary<string, object>> phys = new List<Dictionary<string, object>>();

        static void Physical()
        {
            physAt = K.NowMs();
            var list = new List<Dictionary<string, object>>();
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject d in s.Get())
                    {
                        int health = Convert.ToInt32(d["HealthStatus"] ?? 5);
                        int media = Convert.ToInt32(d["MediaType"] ?? 0);
                        int bus = Convert.ToInt32(d["BusType"] ?? 0);
                        object temp = null, wear = null, hours = null;
                        try
                        {
                            foreach (ManagementObject r in d.GetRelated("MSFT_StorageReliabilityCounter"))
                            {
                                temp = r["Temperature"]; wear = r["Wear"]; hours = r["PowerOnHours"];
                                break;
                            }
                        }
                        catch { }
                        list.Add(Json.Obj("name", (d["FriendlyName"] as string ?? "Laufwerk").Trim(),
                            "type", bus == 17 ? "NVMe" : media == 4 ? "SSD" : media == 3 ? "HDD" : bus == 7 ? "USB" : "",
                            "health", health == 0 ? "ok" : health == 1 ? "warnung" : health == 2 ? "defekt" : "unbekannt",
                            "size", Convert.ToInt64(d["Size"] ?? 0L),
                            "temp", temp == null || Convert.ToInt32(temp) == 0 ? null : (object)Convert.ToInt32(temp),
                            "wear", wear == null ? null : (object)Convert.ToInt32(wear),
                            "hours", hours == null || Convert.ToInt64(hours) == 0 ? null : (object)Convert.ToInt64(hours)));
                    }
            }
            catch (Exception ex) { Log.W("Laufwerkszustand nicht lesbar: " + ex.Message); }
            lock (l) phys = list;
        }

        static List<Dictionary<string, object>> Volumes()
        {
            var list = new List<Dictionary<string, object>>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    list.Add(Json.Obj("name", d.Name.TrimEnd('\\'), "label", d.VolumeLabel, "total", d.TotalSize, "free", d.TotalFreeSpace));
                }
            }
            catch { }
            return list;
        }

        // ---------------- answer for the phone
        public static Dictionary<string, object> Info()
        {
            bool first = !Watched;
            Interlocked.Exchange(ref lastAsked, K.NowMs());
            if (first) ThreadPool.QueueUserWorkItem(_ => Sample()); // starts GPU, NVIDIA and disk health right away
            SYSTEM_POWER_STATUS ps;
            object bat = null;
            if (GetSystemPowerStatus(out ps) && ps.BatteryFlag != 128 && ps.BatteryLifePercent != 255)
                bat = Json.Obj("pct", (int)ps.BatteryLifePercent, "ac", ps.ACLineStatus == 1);
            lock (l)
            {
                return Json.Ok(
                    "cpu", cpu < 0 ? null : (object)Math.Round(cpu, 1), "cpuName", CpuName(), "cores", Environment.ProcessorCount,
                    "ramUsed", memUsed, "ramTotal", memTotal,
                    "rx", rxRate < 0 ? 0 : rxRate, "tx", txRate < 0 ? 0 : txRate,
                    "gpu", gpu < 0 ? null : (object)Math.Round(gpu, 1), "gpuName", GpuNames(), "nvidia", nv,
                    "volumes", Volumes(), "disks", phys, "up", (long)(GetTickCount64() / 1000), "bat", bat,
                    "hist", Json.Obj("cpu", hist[HCpu].ToList(), "ram", hist[HRam].ToList(), "rx", hist[HRx].ToList(),
                                     "tx", hist[HTx].ToList(), "gpu", hist[HGpu].ToList()),
                    "step", StepMs / 1000);
            }
        }
    }
}
