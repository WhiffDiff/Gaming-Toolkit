// Remembered choices, and rules about which programs may be closed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace GamingToolkit
{
    // Auto means it was remembered because it was ticked while open; unticking forgets it.
    public class CustomApp { public string Name { get; set; } public string Process { get; set; } public bool Auto { get; set; } }

    public class ProcInfo { public int Id; public string Name; public bool HasWindow; public string Path; public string Description; public long Memory; }

    public class OpenApp { public string Name; public string Process; }

    public static class OpenApps
    {
        // Apps with a window that are not already listed. Windows' own programs, and any whose
        // location cannot be checked, are left out.
        public static List<OpenApp> Find(IList<ProcInfo> processes, IEnumerable<string> listedProcesses, IEnumerable<string> listedNames, string windowsFolder, int ownId)
        {
            var claimed = new HashSet<string>(listedProcesses, StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(listedNames, StringComparer.OrdinalIgnoreCase);
            string windows = (windowsFolder ?? "").TrimEnd('\\', '/');
            var found = new List<OpenApp>();
            foreach (ProcInfo p in processes)
            {
                if (!p.HasWindow || p.Id == ownId || ProcessRules.IsProtected(p.Name) || claimed.Contains(p.Name)) continue;
                if (string.IsNullOrEmpty(p.Path)) continue;
                if (windows.Length > 0 && p.Path.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && p.Path.Length > windows.Length && (p.Path[windows.Length] == '\\' || p.Path[windows.Length] == '/')) continue;
                string name = (p.Description ?? "").Trim();
                if (name.Length == 0 || names.Contains(name)) name = p.Name;
                if (names.Contains(name)) continue;
                claimed.Add(p.Name); names.Add(name);
                found.Add(new OpenApp { Name = name, Process = p.Name });
            }
            return found;
        }
    }

    public class Settings
    {
        public bool Dark { get; set; }
        public bool HighPerf { get; set; }
        public bool GameMode { get; set; }
        public List<string> Apps { get; set; }
        public List<string> Services { get; set; }
        public List<string> Cleanup { get; set; }
        public List<CustomApp> Custom { get; set; }

        public Settings()
        {
            HighPerf = true; GameMode = true;
            Apps = new List<string>(); Services = new List<string>(); Cleanup = new List<string>(); Custom = new List<CustomApp>();
        }

        // Unreadable settings fall back to defaults; a copy of the bad file is kept.
        public static Settings Load(string file)
        {
            if (!File.Exists(file)) return new Settings();
            try
            {
                Settings s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(file)) ?? new Settings();
                if (s.Apps == null) s.Apps = new List<string>();
                if (s.Services == null) s.Services = new List<string>();
                if (s.Cleanup == null) s.Cleanup = new List<string>();
                s.Custom = (s.Custom ?? new List<CustomApp>()).Where(c => c != null && !string.IsNullOrEmpty(c.Name) && !ProcessRules.IsProtected(c.Process)).ToList();
                return s;
            }
            catch
            {
                try { File.Copy(file, file + ".bad", true); } catch { }
                return new Settings();
            }
        }

        public void Save(string file)
        {
            string temp = file + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }

        public static void Tick(List<string> list, string key, bool ticked)
        {
            if (!ticked) list.RemoveAll(x => x == key);
            else if (!list.Contains(key)) list.Add(key);
        }
    }

    // Windows, security and graphics processes can never be added to Close apps.
    public static class ProcessRules
    {
        private static readonly HashSet<string> Blocked = new HashSet<string>((
            "system|idle|registry|memory compression|secure system|smss|csrss|wininit|winlogon|logonui|services|lsass|lsaiso|svchost|" +
            "explorer|dwm|fontdrvhost|sihost|taskhostw|ctfmon|conhost|dllhost|runtimebroker|shellexperiencehost|startmenuexperiencehost|" +
            "searchhost|searchapp|searchindexer|textinputhost|applicationframehost|systemsettings|audiodg|spoolsv|wmiprvse|wudfhost|" +
            "msmpeng|nissrv|mpdefendercoreservice|securityhealthservice|securityhealthsystray|smartscreen|trustedinstaller|tiworker|" +
            "nvcontainer|nvdisplay.container|atiesrxx|atieclxx|amdrsserv|radeonsoftware|gamingtoolkit").Split('|'), StringComparer.OrdinalIgnoreCase);

        public static bool IsProtected(string process)
        {
            if (string.IsNullOrWhiteSpace(process)) return true;
            string name = process.Trim();
            return Blocked.Contains(name) || name.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase);
        }
    }
}
