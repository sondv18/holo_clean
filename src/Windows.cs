// SPDX-License-Identifier: GPL-3.0-or-later
// Ứng dụng đã cài và chương trình khởi động cùng Windows (đọc registry).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace HoloClean
{
    public class AppItem { public int Id; public string Name, Publisher, Version, Date, Command, Location; public long Size; public bool DateGuess; }

    public static class Apps
    {
        public static List<AppItem> List()
        {
            Dictionary<string, AppItem> m = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
            Read(m, RegistryHive.LocalMachine, RegistryView.Registry64);
            Read(m, RegistryHive.LocalMachine, RegistryView.Registry32);
            Read(m, RegistryHive.CurrentUser, RegistryView.Registry64);
            List<AppItem> l = new List<AppItem>(m.Values);
            l.Sort(delegate(AppItem a, AppItem b) { return b.Size != a.Size ? b.Size.CompareTo(a.Size) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            for (int i = 0; i < l.Count; i++) l[i].Id = i + 1;
            return l;
        }

        static string S(RegistryKey k, string n) { return Convert.ToString(k.GetValue(n)).Trim(); }

        static void Read(Dictionary<string, AppItem> m, RegistryHive hive, RegistryView view)
        {
            using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey root = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (root == null) return;
                foreach (string n in root.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey k = root.OpenSubKey(n))
                        {
                            string name = S(k, "DisplayName"), cmd = S(k, "UninstallString");
                            if (name.Length == 0 || S(k, "SystemComponent") == "1" || S(k, "ParentKeyName").Length > 0) continue;
                            if (S(k, "WindowsInstaller") == "1" && n.StartsWith("{")) cmd = "msiexec.exe /X" + n;
                            if (cmd.Length == 0) continue;
                            AppItem a = new AppItem();
                            a.Name = name; a.Publisher = S(k, "Publisher"); a.Version = S(k, "DisplayVersion");
                            a.Date = S(k, "InstallDate"); a.Command = cmd; a.Location = S(k, "InstallLocation").Trim('"').TrimEnd('\\');
                            DateTime day;
                            if (!DateTime.TryParseExact(a.Date, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day))
                            {
                                a.Date = GuessDate(a.Location, cmd);
                                a.DateGuess = a.Date.Length > 0;
                            }
                            long kb; long.TryParse(S(k, "EstimatedSize"), out kb);
                            a.Size = kb * 1024;
                            m[name + "|" + a.Version] = a;
                        }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
        }

        /// <summary>Trình cài đặt không ghi ngày: lấy ngày tạo thư mục cài đặt (hoặc thư mục chứa trình gỡ). Rỗng nếu không biết.</summary>
        public static string GuessDate(string location, string command)
        {
            string dir = location.Length > 3 && location[1] == ':' && Fs.IsDir(location) ? location : null;
            string exe, args;
            if (dir == null && Split(command, File.Exists, out exe, out args)) dir = Path.GetDirectoryName(exe);
            if (dir == null || dir.Length <= 3 || Guard.In(dir, Environment.GetFolderPath(Environment.SpecialFolder.Windows))
                || Guard.In(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), dir)) return "";
            Entry? e = Fs.Stat(dir);
            return e == null || e.Value.Create == DateTime.MinValue ? "" : e.Value.Create.ToLocalTime().ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Tách lệnh gỡ thành chương trình và tham số; đường dẫn có thể thiếu dấu nháy.</summary>
        public static bool Split(string cmd, Func<string, bool> exists, out string exe, out string args)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            exe = null; args = "";
            if (cmd.StartsWith("\""))
            {
                int e = cmd.IndexOf('"', 1);
                if (e < 0) return false;
                exe = cmd.Substring(1, e - 1); args = cmd.Substring(e + 1).Trim();
                return exists(exe);
            }
            if (cmd.StartsWith("msiexec", StringComparison.OrdinalIgnoreCase))
            {
                int s = cmd.IndexOf(' ');
                if (s < 0) return false;
                exe = Path.Combine(Environment.SystemDirectory, "msiexec.exe"); args = cmd.Substring(s + 1).Trim();
                return true;
            }
            int i = -1;
            while ((i = cmd.IndexOf(".exe", i + 1, StringComparison.OrdinalIgnoreCase)) > 0)
                if (exists(cmd.Substring(0, i + 4))) { exe = cmd.Substring(0, i + 4); args = cmd.Substring(i + 4).Trim(); return true; }
            return false;
        }

        public static void Uninstall(AppItem a)
        {
            string exe, args;
            if (!Split(a.Command, File.Exists, out exe, out args)) throw new UserError("Không tìm thấy trình gỡ cài đặt của ứng dụng này. Hãy gỡ trong Cài đặt Windows.");
            ProcessStartInfo i = new ProcessStartInfo(exe, args);
            i.UseShellExecute = true;
            using (Process.Start(i)) { }
        }
    }

    public class UserError : Exception { public UserError(string m) : base(m) { } }

    public class StartItem { public string Id, Name, Command, Scope; public bool Enabled, Admin; }

    /// <summary>Bật/tắt theo đúng cách Task Manager làm (khóa StartupApproved), nên luôn bật lại được.</summary>
    public class Startup
    {
        readonly string _base;
        readonly bool _machine;
        readonly string _folder;
        public Startup() : this(@"Software\Microsoft\Windows\CurrentVersion", true, Environment.GetFolderPath(Environment.SpecialFolder.Startup)) { }
        public Startup(string baseKey, bool machine, string folder) { _base = baseKey; _machine = machine; _folder = folder; }

        public List<StartItem> List()
        {
            List<StartItem> l = new List<StartItem>();
            using (RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            {
                Read(l, cu, "Run", "Run", "user", false);
                Folder(l, cu, _folder, false);
            }
            if (_machine)
            {
                using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    Read(l, lm, "Run", "Run", "machine", true);
                    Folder(l, lm, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), true);
                    using (RegistryKey w = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                        ReadFrom(l, w, lm, "Run", "Run32", "machine32", true);
                }
            }
            return l;
        }

        void Read(List<StartItem> l, RegistryKey hive, string run, string approved, string scope, bool admin) { ReadFrom(l, hive, hive, run, approved, scope, admin); }

        void ReadFrom(List<StartItem> l, RegistryKey hive, RegistryKey ahive, string run, string approved, string scope, bool admin)
        {
            using (RegistryKey k = hive.OpenSubKey(_base + "\\" + run))
            {
                if (k == null) return;
                foreach (string n in k.GetValueNames())
                {
                    if (n.Length == 0) continue;
                    StartItem s = new StartItem();
                    s.Id = scope + "|" + n; s.Name = n; s.Command = Convert.ToString(k.GetValue(n)); s.Scope = scope; s.Admin = admin;
                    s.Enabled = IsOn(ahive, approved, n);
                    l.Add(s);
                }
            }
        }

        void Folder(List<StartItem> l, RegistryKey hive, string dir, bool admin)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            foreach (string f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileName(f);
                if (n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                StartItem s = new StartItem();
                s.Id = "folder|" + n; s.Name = Path.GetFileNameWithoutExtension(f); s.Command = f; s.Scope = "folder"; s.Admin = admin;
                s.Enabled = IsOn(hive, "StartupFolder", n);
                l.Add(s);
            }
        }

        bool IsOn(RegistryKey hive, string approved, string name)
        {
            using (RegistryKey k = hive.OpenSubKey(_base + @"\Explorer\StartupApproved\" + approved))
            {
                byte[] v = k == null ? null : k.GetValue(name) as byte[];
                return v == null || v.Length == 0 || (v[0] & 1) == 0;
            }
        }

        public void Set(string id, bool on)
        {
            StartItem it = List().Find(delegate(StartItem s) { return s.Id == id && !s.Admin; });
            if (it == null) throw new UserError("Mục này do quản trị viên đặt, hãy đổi trong Task Manager.");
            string sub = it.Scope == "folder" ? "StartupFolder" : "Run";
            string name = id.Substring(id.IndexOf('|') + 1);
            byte[] v = new byte[12];
            v[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(v, 4);
            using (RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (RegistryKey k = cu.CreateSubKey(_base + @"\Explorer\StartupApproved\" + sub))
                k.SetValue(name, v, RegistryValueKind.Binary);
        }
    }
}
