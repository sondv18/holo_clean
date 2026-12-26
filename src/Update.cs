// SPDX-License-Identifier: GPL-3.0-or-later
// Kiểm tra và tải bản mới từ trang phát hành GitHub. Đây là chỗ DUY NHẤT trong ứng dụng gọi ra Internet.
// Chỉ gửi một yêu cầu GET thông thường, không kèm bất cứ thông tin nào về máy, tệp hay kết quả quét.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace HoloClean
{
    public class Release
    {
        public string Version = "", Name = "", Url = "", Sha256 = "";
        public long Size;
        public bool HasSetup { get { return Sha256.Length == 64; } }
    }

    public static class Updater
    {
        public const string Repo = "sondv18/holo_clean";
        public const string Page = "https://github.com/" + Repo + "/releases/latest";
        const string Agent = "holo-clean-update-check";
        const long MaxSize = 100L << 20;

        static bool IsVersion(string v) { return Regex.IsMatch(v ?? "", @"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z"); }
        public static bool Newer(string latest, string current)
        {
            return IsVersion(latest) && IsVersion(current) && new Version(latest) > new Version(current);
        }

        /// <summary>
        /// Đọc dữ liệu phát hành của GitHub. null nếu không phải một phiên bản hợp lệ.
        /// Bộ cài chỉ được nhận khi đúng tên, đúng địa chỉ của kho mã này và có mã SHA-256.
        /// </summary>
        public static Release Parse(string json)
        {
            Dictionary<string, object> r;
            try { r = new JavaScriptSerializer { MaxJsonLength = 4 << 20 }.DeserializeObject(json) as Dictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            if (r == null || Is(r, "draft") || Is(r, "prerelease")) return null;
            string v = Str(r, "tag_name");
            if (!v.StartsWith("v") || !IsVersion(v.Substring(1))) return null;
            Release o = new Release();
            o.Version = v.Substring(1);
            string name = "CleanHoloAI-" + o.Version + "-Setup.exe", url = "https://github.com/" + Repo + "/releases/download/v" + o.Version + "/" + name;
            IEnumerable assets = r.ContainsKey("assets") ? r["assets"] as object[] : null;
            foreach (object x in assets ?? new object[0])
            {
                Dictionary<string, object> a = x as Dictionary<string, object>;
                if (a == null || Str(a, "name") != name || Str(a, "browser_download_url") != url) continue;
                Match m = Regex.Match(Str(a, "digest"), @"\Asha256:([0-9a-fA-F]{64})\z");
                long size;
                if (!m.Success || !long.TryParse(Str(a, "size"), out size) || size <= 0 || size > MaxSize) continue;
                o.Name = name; o.Url = url; o.Size = size; o.Sha256 = m.Groups[1].Value.ToLowerInvariant();
                break;
            }
            return o;
        }
        static string Str(Dictionary<string, object> d, string k) { return d.ContainsKey(k) ? Convert.ToString(d[k]) : ""; }
        static bool Is(Dictionary<string, object> d, string k) { return d.ContainsKey(k) && d[k] is bool && (bool)d[k]; }

        static HttpWebResponse Get(string url)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = Agent; q.Timeout = 15000; q.ReadWriteTimeout = 60000;
            HttpWebResponse r = (HttpWebResponse)q.GetResponse();
            if (r.ResponseUri.Scheme == "https") return r;
            r.Close();
            throw new WebException("https");
        }

        public static Release Latest()
        {
            try
            {
                using (HttpWebResponse r = Get("https://api.github.com/repos/" + Repo + "/releases/latest"))
                using (StreamReader s = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                {
                    char[] b = new char[2 << 20];
                    int n = s.ReadBlock(b, 0, b.Length);
                    Release o = Parse(new string(b, 0, n));
                    if (o != null) return o;
                }
            }
            catch (WebException) { }
            catch (IOException) { }
            throw new UserError("Không lấy được thông tin bản mới. Hãy kiểm tra kết nối mạng rồi thử lại.");
        }

        public static string Download(Release o, string dir, Job job)
        {
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, o.Name);
            try
            {
                using (HttpWebResponse r = Get(o.Url))
                using (Stream s = r.GetResponseStream())
                    return Receive(s, o, file, job) ? file : null;
            }
            catch (WebException) { }
            catch (IOException) { }
            Drop(file);
            throw new UserError("Không tải được bản mới. Hãy kiểm tra kết nối mạng và dung lượng ổ đĩa rồi thử lại.");
        }

        /// <summary>Ghi xuống đĩa rồi đối chiếu dung lượng và SHA-256; sai là xóa ngay. false nếu người dùng bấm Dừng.</summary>
        public static bool Receive(Stream from, Release o, string file, Job job)
        {
            long got = 0;
            string sha;
            using (SHA256 h = SHA256.Create())
            {
                using (FileStream f = File.Create(file))
                {
                    byte[] b = new byte[1 << 16];
                    int n;
                    while (!job.Cancel && got <= o.Size && (n = from.Read(b, 0, b.Length)) > 0)
                    {
                        f.Write(b, 0, n); h.TransformBlock(b, 0, n, null, 0);
                        got += n;
                        long d = got;
                        job.Report(delegate { return new { done = d, total = o.Size }; });
                    }
                }
                h.TransformFinalBlock(new byte[0], 0, 0);
                sha = Hex(h.Hash);
            }
            if (job.Cancel) { Drop(file); return false; }
            if (got == o.Size && sha == o.Sha256) return true;
            Drop(file);
            throw new UserError("File tải về không đúng với bản phát hành nên đã bị xóa. Hãy thử lại.");
        }
        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        static void Drop(string f) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        /// <summary>Mở bộ cài. Đối chiếu lại mã ngay trước khi chạy, trong lúc giữ file không cho ai sửa hay thay.</summary>
        public static bool Launch(string file, string sha256)
        {
            try
            {
                using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (SHA256 h = SHA256.Create())
                {
                    if (Hex(h.ComputeHash(f)) != sha256) return false;
                    ProcessStartInfo i = new ProcessStartInfo(file);
                    i.UseShellExecute = false;
                    using (Process.Start(i)) return true;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        /// <summary>Bộ cài đã tải ở lần cập nhật trước. Còn đang mở thì để lần khởi động sau.</summary>
        public static void CleanUp(string dir)
        {
            try { if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, "CleanHoloAI-*-Setup.exe")) Drop(f); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Bản đang chạy có phải do bộ cài đặt vào không. Bản portable thì không tự cập nhật.</summary>
        public static bool Installed(string exeDir)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\CleanHoloAI"))
            {
                string at = k == null ? null : k.GetValue("InstallLocation") as string;
                return !string.IsNullOrEmpty(at) && Guard.Same(exeDir, at) && File.Exists(Path.Combine(exeDir, "Uninstall.exe"));
            }
        }
    }
}
