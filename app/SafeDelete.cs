// Deletes a file or empty folder without trusting its path a second time.
// On Windows the item is opened first, Windows is asked where the opened item really is, and
// that same open item is then deleted. Swapping a folder for a junction in between cannot
// redirect the deletion somewhere else.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GamingToolkit
{
    public static class SafeDelete
    {
        private const uint Delete = 0x00010000, ReadAttributes = 0x80, WriteAttributes = 0x100;
        private const uint ShareAll = 7, OpenExisting = 3;
        private const uint OpenTheLinkItself = 0x00200000, AllowFolders = 0x02000000;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicInfo { public long Created, Accessed, Written, Changed; public uint Attributes; }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int type, out BasicInfo info, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int type, ref BasicInfo info, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int type, ref byte delete, int size);

        private static bool OnWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        // Returns false if the item was left alone.
        public static bool File(string path, IEnumerable<string> roots)
        {
            if (OnWindows) return ByHandle(path, roots, false);
            var info = new FileInfo(path);                  // used only when testing away from Windows
            if (info.IsReadOnly) info.IsReadOnly = false;
            info.Delete();
            return true;
        }

        public static bool Folder(string path, IEnumerable<string> roots)
        {
            if (OnWindows) return ByHandle(path, roots, true);
            Directory.Delete(path, false);
            return true;
        }

        private static SafeFileHandle Open(string path, uint access, bool folder)
        {
            // The long-path prefix lets deeply nested cache files be opened.
            string name = path.Length >= 248 && !path.StartsWith(@"\\") ? @"\\?\" + path : path;
            return CreateFileW(name, access, ShareAll, IntPtr.Zero, OpenExisting, OpenTheLinkItself | (folder ? AllowFolders : 0), IntPtr.Zero);
        }

        // Where the opened item really is, with every link along the way already followed.
        private static string RealPath(SafeFileHandle handle)
        {
            var buffer = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
            if (length >= buffer.Capacity)
            {
                buffer = new StringBuilder((int)length + 1);
                length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
            }
            return length == 0 || length >= buffer.Capacity ? null : buffer.ToString();
        }

        private static bool ByHandle(string path, IEnumerable<string> roots, bool folder)
        {
            // Permission to change attributes is only needed for read-only files, so do without it if refused.
            SafeFileHandle opened = Open(path, Delete | ReadAttributes | WriteAttributes, folder);
            if (opened.IsInvalid) { opened.Dispose(); opened = Open(path, Delete | ReadAttributes, folder); }
            using (SafeFileHandle item = opened)
            {
                if (item.IsInvalid) return false;
                BasicInfo info;
                if (!GetFileInformationByHandleEx(item, 0, out info, Marshal.SizeOf(typeof(BasicInfo)))) return false;
                if ((info.Attributes & (uint)FileAttributes.ReparsePoint) != 0) return false;
                string real = RealPath(item);
                if (real == null || !Inside(real, path, roots)) return false;
                if ((info.Attributes & (uint)FileAttributes.ReadOnly) != 0)
                {
                    // Zero times mean "leave unchanged".
                    var writable = new BasicInfo { Attributes = (info.Attributes & ~(uint)FileAttributes.ReadOnly) | (uint)FileAttributes.Normal };
                    if (!SetFileInformationByHandle(item, 0, ref writable, Marshal.SizeOf(typeof(BasicInfo)))) return false;
                }
                byte yes = 1;
                return SetFileInformationByHandle(item, 4, ref yes, 1);     // delete when closed
            }
        }

        // The real location must be the scanned folder's real location plus the same relative path.
        private static bool Inside(string real, string path, IEnumerable<string> roots)
        {
            string full = Path.GetFullPath(path);
            foreach (string r in roots)
            {
                string root = Path.GetFullPath(r).TrimEnd('\\');
                if (!full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                var attributes = System.IO.File.GetAttributes(root);
                if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
                using (SafeFileHandle handle = Open(root, ReadAttributes, true))
                {
                    if (handle.IsInvalid) return false;
                    string realRoot = RealPath(handle);
                    if (realRoot == null) return false;
                    return string.Equals(real, realRoot.TrimEnd('\\') + full.Substring(root.Length), StringComparison.OrdinalIgnoreCase);
                }
            }
            return false;
        }
    }
}
