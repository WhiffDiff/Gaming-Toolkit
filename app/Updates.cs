// Checks GitHub for a newer release. Nothing is downloaded or installed by the app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Web.Script.Serialization;

namespace GamingToolkit
{
    public class UpdateResult
    {
        public bool Newer;
        public string Message;
    }

    public static class Updates
    {
        public const string Current = "1.0.1";          // must match the release tag, e.g. v1.0.1
        public const string DownloadPage = "https://github.com/WhiffDiff/Gaming-Toolkit/releases/latest";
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
            if (latest > mine) return new UpdateResult { Newer = true, Message = "Version " + latest + " is available. You have " + current + "." };
            return new UpdateResult { Message = "You have the latest version (" + current + ")." };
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
