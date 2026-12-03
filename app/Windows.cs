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
using System.Security.Principal;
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

        public const int CommandLimit = 60000;      // milliseconds

        public static int Run(string file, string args, out string output, int limit = CommandLimit)
        {
            var info = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            try
            {
                Encoding oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                info.StandardOutputEncoding = oem; info.StandardErrorEncoding = oem;
            }
            catch { }
            var text = new StringBuilder();
            var errors = new StringBuilder();
            using (Process p = Process.Start(info))
            {
                var textEnded = new ManualResetEvent(false);
                var errorsEnded = new ManualResetEvent(false);
                p.OutputDataReceived += (s, e) => { if (e.Data == null) textEnded.Set(); else lock (text) text.AppendLine(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data == null) errorsEnded.Set(); else lock (errors) errors.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(limit))
                {
                    try { p.Kill(); } catch { }
                    throw new System.TimeoutException(Path.GetFileName(file) + " did not finish within " + Math.Max(1, limit / 1000) + " seconds, so it was stopped.");
                }
                // Collect the last of the output, without waiting for ever.
                textEnded.WaitOne(5000); errorsEnded.WaitOne(5000);
                lock (text) lock (errors) output = (text.ToString() + errors).Trim();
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

        public bool GameBarValueIsUnusual(string name)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(GameBar))
            {
                object v = key == null ? null : key.GetValue(name);
                return v != null && !(v is int);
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
            catch (InvalidOperationException) { return ServiceExists(name) ? Toolkit.Unreadable : null; }
            catch (System.ComponentModel.Win32Exception) { return Toolkit.Unreadable; }
        }

        // False only if the list of services could be read and this one is not in it.
        private static bool ServiceExists(string name)
        {
            try
            {
                ServiceController[] all = ServiceController.GetServices();
                bool found = all.Any(s => string.Equals(s.ServiceName, name, StringComparison.OrdinalIgnoreCase));
                foreach (ServiceController s in all) s.Dispose();
                return found;
            }
            catch (InvalidOperationException) { return true; }
            catch (System.ComponentModel.Win32Exception) { return true; }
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

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
        private static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int kind, out IntPtr buffer, out int bytes);
        [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr memory);

        private static string SessionText(int kind)
        {
            IntPtr buffer; int bytes;
            if (!WTSQuerySessionInformationW(IntPtr.Zero, -1, kind, out buffer, out bytes)) return null;    // -1 = this session
            try { return Marshal.PtrToStringUni(buffer); }
            finally { WTSFreeMemory(buffer); }
        }

        // The name of the account signed in to this desktop, if the app is running as a different
        // one. Null if they are the same, or if this cannot be worked out.
        public static string OtherAccount()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            try
            {
                string user = SessionText(5), domain = SessionText(7);          // user name, domain name
                if (string.IsNullOrEmpty(user)) return null;
                var account = string.IsNullOrEmpty(domain) ? new NTAccount(user) : new NTAccount(domain, user);
                var signedIn = (SecurityIdentifier)account.Translate(typeof(SecurityIdentifier));
                using (var running = WindowsIdentity.GetCurrent()) return running.User.Equals(signedIn) ? null : user;
            }
            catch { return null; }
        }

        // True when Windows is set to show apps in dark mode.
        public static bool AppsUseDarkTheme()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null);
                return v is int && (int)v == 0;
            }
            catch { return false; }
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        // The Downloads folder, even if it has been moved.
        public static string DownloadsFolder()
        {
            try
            {
                IntPtr pointer;
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out pointer) == 0)
                    try { return Marshal.PtrToStringUni(pointer); }
                    finally { Marshal.FreeCoTaskMem(pointer); }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int id);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

        // The program file behind a process, or null if it cannot be read. Much quicker than
        // asking for the process's module list.
        public static string ProcessPath(Process p)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                try { return p.MainModule.FileName; } catch { return null; }
            IntPtr handle = OpenProcess(0x1000, false, p.Id);           // limited query access only
            if (handle == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                return QueryFullProcessImageName(handle, 0, path, ref size) ? path.ToString() : null;
            }
            finally { CloseHandle(handle); }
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
            using (var searcher = new ManagementObjectSearcher(wql))
            {
                searcher.Options.Timeout = TimeSpan.FromSeconds(30);
                searcher.Options.ReturnImmediately = true;          // needed for the time limit to apply
                searcher.Options.Rewindable = false;
                return searcher.Get().Cast<ManagementBaseObject>().ToList();
            }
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
                    var board = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
                    line("Board   : " + (board == null ? Boards.Unknown : Boards.Name(Convert.ToString(board["Manufacturer"]), Convert.ToString(board["Product"]))));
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
