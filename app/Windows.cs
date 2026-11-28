// The real Windows implementation.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GamingToolkit
{
    public class WindowsSystem : ISystem
    {
        private const string GameBar = @"Software\Microsoft\GameBar";
        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

        public static string System32(string exe) { return Path.Combine(Environment.SystemDirectory, exe); }

        public static int Run(string file, string args, out string output)
        {
            var info = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            try
            {
                Encoding oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                info.StandardOutputEncoding = oem; info.StandardErrorEncoding = oem;
            }
            catch { }
            using (Process p = Process.Start(info))
            {
                var errors = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) errors.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string text = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                output = (text + errors).Trim();
                return p.ExitCode;
            }
        }

        public Plan GetActivePlan()
        {
            string text;
            Run(System32("powercfg.exe"), "/getactivescheme", out text);
            Match guid = Regex.Match(text, "[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
            if (!guid.Success) throw new InvalidOperationException("Could not read the active power plan.");
            Match name = Regex.Match(text, @"\((.+)\)");
            return new Plan { Guid = guid.Value, Name = name.Success ? name.Groups[1].Value : "Unknown" };
        }

        public bool SetPlan(string guid)
        {
            Guid parsed; string text;
            if (!Guid.TryParse(guid, out parsed)) return false;
            return Run(System32("powercfg.exe"), "/setactive " + parsed, out text) == 0;
        }

        public int? GetGameBarValue(string name)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(GameBar))
            {
                object v = key == null ? null : key.GetValue(name);
                return v is int ? (int?)(int)v : null;
            }
        }

        public void SetGameBarValue(string name, int value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(GameBar)) key.SetValue(name, value, RegistryValueKind.DWord);
        }

        public void DeleteGameBarValue(string name)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(GameBar, true)) if (key != null) key.DeleteValue(name, false);
        }

        public string ServiceStatus(string name)
        {
            try { using (var s = new ServiceController(name)) return s.Status.ToString(); }
            catch (InvalidOperationException) { return null; }
        }

        public List<string> RunningDependents(string name)
        {
            using (var s = new ServiceController(name))
                return s.DependentServices.Where(d => d.Status == ServiceControllerStatus.Running).Select(d => d.ServiceName).ToList();
        }

        public void StopService(string name)
        {
            using (var s = new ServiceController(name)) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, Wait); }
        }

        public void StartService(string name)
        {
            using (var s = new ServiceController(name))
            {
                if (s.Status == ServiceControllerStatus.Running) return;
                if (s.Status == ServiceControllerStatus.StopPending) s.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
                s.Refresh();
                if (s.Status != ServiceControllerStatus.StartPending) s.Start();
                s.WaitForStatus(ServiceControllerStatus.Running, Wait);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);

        // 1 = no confirmation, 2 = no progress window, 4 = no sound. The app confirms first.
        public static int EmptyRecycleBin() { return SHEmptyRecycleBin(IntPtr.Zero, null, 7); }

        private static PingStats PingTarget(IPAddress address, int count, Action tick)
        {
            var stats = new PingStats();
            using (var ping = new Ping())
                for (int i = 0; i < count; i++)
                {
                    stats.Sent++;
                    try
                    {
                        PingReply reply = ping.Send(address, 1000);
                        if (reply.Status == IPStatus.Success) stats.Times.Add(reply.RoundtripTime);
                    }
                    catch (PingException) { }
                    tick();
                    Thread.Sleep(200);
                }
            return stats;
        }

        public static void ConnectionTest(Action<string> line, Action<int, int> progress)
        {
            const int count = 20;
            IPAddress gateway = null;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var found = n.GetIPProperties().GatewayAddresses.Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                if (found == null) continue;
                gateway = found;
                line("Adapter : " + n.Name + (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? " (Wi-Fi)" : ""));
                break;
            }
            string[] servers = { "1.1.1.1", "8.8.8.8" };
            int total = count * (servers.Length + (gateway == null ? 0 : 1)), done = 0;
            Action tick = () => progress(++done, total);
            line("Sending " + count + " pings to each address. This takes about 15 to 60 seconds.");
            line("");
            PingStats router = null;
            if (gateway != null)
            {
                router = PingTarget(gateway, count, tick);
                line("Router (" + gateway + "): " + router.Summary());
            }
            else line("Router: no address found.");
            var internet = new List<PingStats>();
            foreach (string server in servers)
            {
                PingStats result = PingTarget(IPAddress.Parse(server), count, tick);
                internet.Add(result);
                line("Internet (" + server + "): " + result.Summary());
            }
            line("");
            line("Result: " + Connection.Verdict(router, internet));
            line("Game servers can behave differently from these test addresses.");
        }

        private static IEnumerable<ManagementBaseObject> Query(string wql)
        {
            using (var searcher = new ManagementObjectSearcher(wql)) return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }

        public static void Diagnostics(ISystem sys, Action<string> line, Action<int, int> progress)
        {
            var steps = new List<Action>
            {
                () => {
                    foreach (var os in Query("SELECT Caption, BuildNumber, FreePhysicalMemory FROM Win32_OperatingSystem")) {
                        object ver = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", "");
                        line("Windows : " + os["Caption"] + " " + ver + " (build " + os["BuildNumber"] + ")");
                        line("Free RAM: " + (Convert.ToDouble(os["FreePhysicalMemory"]) / 1048576).ToString("N1") + " GB");
                    }
                },
                () => {
                    foreach (var c in Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                        line("CPU     : " + Convert.ToString(c["Name"]).Trim() + " (" + c["NumberOfCores"] + " cores / " + c["NumberOfLogicalProcessors"] + " threads)");
                },
                () => {
                    foreach (var g in Query("SELECT Name, DriverVersion FROM Win32_VideoController"))
                        line("GPU     : " + g["Name"] + " (Windows driver " + g["DriverVersion"] + ")");
                    string smi = System32("nvidia-smi.exe"), text;
                    if (File.Exists(smi) && Run(smi, "--query-gpu=driver_version,memory.total,temperature.gpu --format=csv,noheader", out text) == 0)
                        line("NVIDIA  : driver, video memory, temperature (C): " + text);
                },
                () => {
                    var sticks = Query("SELECT Capacity, ConfiguredClockSpeed FROM Win32_PhysicalMemory").ToList();
                    double total = sticks.Sum(m => Convert.ToDouble(m["Capacity"]));
                    string speeds = string.Join(", ", sticks.Select(m => Convert.ToString(m["ConfiguredClockSpeed"])).Distinct());
                    line("RAM     : " + (total / 1073741824).ToString("N0") + " GB in " + sticks.Count + " module(s), running at " + speeds + " MT/s");
                    line("          (If below your kit's rated speed, check XMP/DOCP in the BIOS.)");
                },
                () => line("Power   : " + sys.GetActivePlan().Name),
                () => {
                    line(""); line("Disk space");
                    foreach (DriveInfo d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                        line("  " + d.Name + "  " + Cleaner.Size(d.AvailableFreeSpace) + " free of " + Cleaner.Size(d.TotalSize));
                },
                () => {
                    Process[] all = Process.GetProcesses();
                    line(""); line("Top 15 applications by memory (" + all.Length + " processes running, totals approximate)");
                    var top = all.GroupBy(p => p.ProcessName)
                        .Select(g => new { g.Key, Count = g.Count(), Bytes = g.Sum(p => p.WorkingSet64) })
                        .OrderByDescending(g => g.Bytes).Take(15);
                    foreach (var g in top) line(string.Format("  {0,-32} x{1,-4} {2,10}", g.Key, g.Count, Cleaner.Size(g.Bytes)));
                }
            };
            for (int i = 0; i < steps.Count; i++)
            {
                progress(i, steps.Count);
                try { steps[i](); } catch (Exception e) { line("Could not read some details: " + e.Message); }
            }
        }
    }
}
