// Checks GitHub for a newer release and can download it. Nothing is installed by the app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace GamingToolkit
{
    public class UpdateResult
    {
        public bool Newer;
        public string Message;
        public string Version;                  // the newer version
        public string Url, Sha256;              // the zip on GitHub and its fingerprint
        public long Size;
        public bool CanDownload { get { return Newer && Url != null && Sha256 != null; } }
    }

    public static class Updates
    {
        public const string Current = "1.1.1";          // must match the release tag, e.g. v1.1.1
        public const string DownloadPage = "https://github.com/WhiffDiff/Gaming-Toolkit/releases/latest";
        public const string ProjectPage = "https://github.com/WhiffDiff/Gaming-Toolkit";
        public const string AssetName = "GamingToolkitApp.zip";
        private const string Downloads = "/WhiffDiff/Gaming-Toolkit/releases/download/";
        private const long Largest = 50 * 1024 * 1024;
        private const string Api = "https://api.github.com/repos/WhiffDiff/Gaming-Toolkit/releases/latest";

        // Accepts "v1.2", "1.2.3" and so on. Returns null for anything else.
        public static Version Parse(string tag)
        {
            Version v;
            if (tag == null || !Version.TryParse(tag.Trim().TrimStart('v', 'V'), out v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        public static UpdateResult Compare(string json, string current)
        {
            var data = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            object value = null;
            if (data != null) data.TryGetValue("tag_name", out value);
            Version latest = Parse(value as string), mine = Parse(current);
            if (latest == null) return new UpdateResult { Message = "Could not read the latest version number. Check the releases page on GitHub." };
            if (latest > mine)
            {
                var result = new UpdateResult { Newer = true, Version = latest.ToString(), Message = "Version " + latest + " is available. You have " + current + "." };
                ReadAsset(data, result);
                return result;
            }
            return new UpdateResult { Message = "You have the latest version (" + current + ")." };
        }

        // Finds the zip in the release. It is only used if it is on this project's GitHub page
        // and GitHub gives a SHA-256 fingerprint to check it against.
        private static void ReadAsset(Dictionary<string, object> release, UpdateResult result)
        {
            object list;
            if (!release.TryGetValue("assets", out list) || !(list is object[])) return;
            foreach (object item in (object[])list)
            {
                var asset = item as Dictionary<string, object>;
                if (asset == null || !string.Equals(Text(asset, "name"), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                string url = Text(asset, "browser_download_url"), digest = Text(asset, "digest");
                if (!IsTrusted(url) || digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return;
                string hash = digest.Substring(7);
                if (hash.Length != 64) return;
                object size;
                if (asset.TryGetValue("size", out size) && size != null) try { result.Size = Convert.ToInt64(size); } catch { }
                result.Url = url; result.Sha256 = hash;
                return;
            }
        }

        private static string Text(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) ? value as string : null;
        }

        public static bool IsTrusted(string url)
        {
            Uri uri;
            return url != null && Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
                && uri.Host == "github.com" && uri.AbsolutePath.StartsWith(Downloads, StringComparison.OrdinalIgnoreCase);
        }

        // Downloads the new zip into the folder and returns where it was saved.
        public static string Download(UpdateResult update, string folder, Action<int, int> progress)
        {
            if (!update.CanDownload || !IsTrusted(update.Url)) throw new InvalidOperationException("This release cannot be downloaded by the app.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(update.Url);
            request.UserAgent = "GamingToolkit/" + Current;
            request.Timeout = 15000; request.ReadWriteTimeout = 30000;
            using (var response = request.GetResponse())
            using (var stream = response.GetResponseStream())
                return SaveVerified(stream, folder, "GamingToolkitApp-" + Parse(update.Version) + ".zip", update.Sha256, update.Size, progress);
        }

        // Writes to a temporary file and only keeps it if the fingerprint matches.
        public static string SaveVerified(Stream source, string folder, string fileName, string sha256, long size, Action<int, int> progress)
        {
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part");
            try
            {
                string actual;
                using (var hash = SHA256.Create())
                {
                    using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[16384];
                        long total = 0;
                        int read, shown = -1;
                        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += read;
                            if (total > Largest) throw new InvalidDataException("The download is far larger than expected, so it was stopped.");
                            file.Write(buffer, 0, read);
                            hash.TransformBlock(buffer, 0, read, null, 0);
                            int percent = size > 0 ? (int)Math.Min(100, total * 100 / size) : 0;
                            if (progress != null && size > 0 && percent != shown) { shown = percent; progress(percent, 100); }
                        }
                    }
                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    actual = BitConverter.ToString(hash.Hash).Replace("-", "");
                }
                if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The downloaded file did not match the one on GitHub, so it was deleted. Please try again.");
                string name = Path.GetFileNameWithoutExtension(fileName), extension = Path.GetExtension(fileName);
                string target = Path.Combine(folder, fileName);
                for (int n = 2; File.Exists(target) || Directory.Exists(target); n++) target = Path.Combine(folder, name + " (" + n + ")" + extension);
                File.Move(temp, target);
                return target;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static UpdateResult Check()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var request = (HttpWebRequest)WebRequest.Create(Api);
                request.UserAgent = "GamingToolkit/" + Current;     // GitHub requires one
                request.Accept = "application/vnd.github+json";
                request.Timeout = request.ReadWriteTimeout = 10000;
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                    return Compare(reader.ReadToEnd(), Current);
            }
            catch (WebException e)
            {
                var http = e.Response as HttpWebResponse;
                if (http != null && http.StatusCode == HttpStatusCode.NotFound) return new UpdateResult { Message = "No published release was found yet." };
                if (http != null && (int)http.StatusCode == 403) return new UpdateResult { Message = "GitHub is limiting requests. Try again later." };
                return new UpdateResult { Message = "Could not check for updates: " + e.Message };
            }
            catch (Exception e) { return new UpdateResult { Message = "Could not check for updates: " + e.Message }; }
        }
    }
}
