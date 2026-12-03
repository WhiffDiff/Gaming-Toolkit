// The performance check: screen refresh rate and memory speed. Reads only; changes nothing.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GamingToolkit
{
    public enum CheckLevel { Good, Warn, Unknown, None }

    public class CheckResult
    {
        public CheckLevel State;
        public string Title, Head, Text;
        public bool OffersDisplaySettings;
        public CheckResult(CheckLevel state, string title, string head, string text) { State = state; Title = title; Head = head; Text = text; }
    }

    // One screen: the rate in use, and the highest Windows lists at the same resolution. 0 means unknown.
    public class ScreenInfo { public bool Main; public int Width, Height, Current, Highest; }

    // One memory module. Type is the SMBIOS memory type number.
    public class MemoryStick { public int Speed, Type; }

    public static class PerformanceChecks
    {
        public static CheckResult Screen(ScreenInfo s, string title)
        {
            // 0 and 1 mean "the hardware's default" rather than a real rate.
            if (s.Current <= 1 || s.Highest <= 1)
                return new CheckResult(CheckLevel.Unknown, title, "Couldn't check", "Windows did not report this screen's refresh rate.");
            string size = s.Width + " x " + s.Height;
            // Windows lists some rates twice, 1 Hz apart (such as 59 and 60).
            if (s.Highest - s.Current <= 1)
                return new CheckResult(CheckLevel.Good, title, "Running at " + s.Current + " Hz", "This is the highest Windows lists for this screen at " + size + ".");
            return new CheckResult(CheckLevel.Warn, title, "Running at " + s.Current + " Hz, but " + s.Highest + " Hz is available",
                "In Display settings, open Advanced display and choose " + s.Highest + " Hz for this screen (" + size + "). " +
                "On a laptop using Windows' dynamic refresh rate, a lower figure can be normal.") { OffersDisplaySettings = true };
        }

        public static IEnumerable<CheckResult> Screens(IList<ScreenInfo> screens)
        {
            if (screens.Count == 0) { yield return new CheckResult(CheckLevel.Unknown, "Screen refresh rate", "Couldn't check", "Windows did not report any screens."); yield break; }
            var ordered = screens.OrderByDescending(s => s.Main).ToList();
            for (int i = 0; i < ordered.Count; i++)
                yield return Screen(ordered[i], ordered.Count == 1 ? "Screen refresh rate" : "Screen " + (i + 1) + " refresh rate" + (ordered[i].Main ? " (main screen)" : ""));
        }

        public static CheckResult Memory(IList<MemoryStick> sticks)
        {
            const string title = "Memory speed";
            var known = sticks.Where(s => s.Speed > 0).ToList();
            if (known.Count == 0) return new CheckResult(CheckLevel.Unknown, title, "Couldn't check", "Your PC did not report its memory speed.");
            int speed = known.Min(s => s.Speed);
            int type = known[0].Type;
            string running = "Running at " + speed + " MT/s";
            if (known.Any(s => s.Type != type) || (type != 26 && type != 34))
            {
                bool soldered = known.All(s => s.Type == 30 || s.Type == 35);
                return new CheckResult(CheckLevel.Unknown, title, running,
                    soldered ? "This is low-power memory, usually built into laptops. Its speed is normally set by the manufacturer."
                             : "Couldn't tell whether this is a good speed, as the memory type is not one this check knows (DDR4 or DDR5).");
            }
            string kind = type == 26 ? "DDR4" : "DDR5";
            int[] usual = type == 26 ? new[] { 2133, 2400, 2666 } : new[] { 4800, 5200, 5600 };
            if (speed > usual.Max())
                return new CheckResult(CheckLevel.Good, title, running + " (" + kind + ")", "Above the common default speeds. Check it matches the speed on your RAM's box.");
            return new CheckResult(CheckLevel.Warn, title, running + (usual.Contains(speed) ? ", a common default " + kind + " speed" : ", a low speed for " + kind),
                "If your RAM is rated higher, turn on XMP, DOCP or EXPO in the BIOS. Switch it off again if your PC becomes unstable. Some laptops and prebuilt PCs have no such option.");
        }
    }

    // Names the motherboard from what Windows records, which some PCs leave as placeholder text.
    public static class Boards
    {
        public const string Unknown = "Not reported by this PC";

        static readonly string[] Placeholders = { "to be filled by o.e.m.", "default string", "system product name", "system manufacturer", "not applicable", "not specified", "none", "unknown", "o.e.m.", "oem", "base board", "type1productconfigid" };

        static string Tidy(string text)
        {
            string clean = Regex.Replace(text ?? "", @"\s+", " ").Trim();
            return Placeholders.Contains(clean.ToLowerInvariant()) ? "" : clean;
        }

        // "ASUSTeK COMPUTER INC." with "ROG STRIX B550-F GAMING" gives "ASUSTeK COMPUTER INC. ROG STRIX B550-F GAMING".
        public static string Name(string maker, string model)
        {
            maker = Tidy(maker); model = Tidy(model);
            if (model.Length == 0) return maker.Length == 0 ? Unknown : maker;
            if (maker.Length == 0 || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase)) return model;
            return maker + " " + model;
        }
    }

    public static class Hardware
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }

        // The display form of Windows' DEVMODEW structure (220 bytes).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, Orientation, FixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
            public short LogPixels;
            public int BitsPerPixel, Width, Height, Flags, Frequency;
            public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string device, int index, ref DisplayDevice info, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int index, ref DisplayMode mode);

        static DisplayMode NewMode() { return new DisplayMode { Size = (short)Marshal.SizeOf(typeof(DisplayMode)) }; }

        public static List<ScreenInfo> Screens()
        {
            const int Attached = 1, Primary = 4, CurrentSettings = -1, Interlaced = 2;
            var result = new List<ScreenInfo>();
            for (int i = 0; ; i++)
            {
                var device = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                if (!EnumDisplayDevicesW(null, i, ref device, 0)) break;
                if ((device.Flags & Attached) == 0) continue;
                var now = NewMode();
                if (!EnumDisplaySettingsW(device.Name, CurrentSettings, ref now)) { result.Add(new ScreenInfo { Main = (device.Flags & Primary) != 0 }); continue; }
                var screen = new ScreenInfo { Main = (device.Flags & Primary) != 0, Width = now.Width, Height = now.Height, Current = now.Frequency };
                var mode = NewMode();
                for (int m = 0; EnumDisplaySettingsW(device.Name, m, ref mode); m++)
                    if (mode.Width == now.Width && mode.Height == now.Height && mode.BitsPerPixel == now.BitsPerPixel && (mode.Flags & Interlaced) == 0)
                        screen.Highest = Math.Max(screen.Highest, mode.Frequency);
                result.Add(screen);
            }
            return result;
        }

        public static List<MemoryStick> Memory()
        {
            var result = new List<MemoryStick>();
            using (var search = new ManagementObjectSearcher("SELECT * FROM Win32_PhysicalMemory"))
            using (var found = search.Get())
                foreach (ManagementBaseObject stick in found)
                    result.Add(new MemoryStick { Speed = Number(stick, "ConfiguredClockSpeed"), Type = Number(stick, "SMBIOSMemoryType") });
            return result;
        }

        // 0 if this version of Windows does not report the property.
        static int Number(ManagementBaseObject item, string name)
        {
            try { return Convert.ToInt32(item[name] ?? 0); }
            catch (ManagementException) { return 0; }
        }
    }
}
