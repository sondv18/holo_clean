// SPDX-License-Identifier: GPL-3.0-or-later
// Ứng dụng đã cài và chương trình khởi động cùng Windows (đọc registry).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HoloClean
{
    public class AppItem { public int Id; public string Name, Publisher, Version, Date, Command, Location, Folder, Icon, Url; public long Size; public bool DateGuess, System, NoRemove; public DateTime Used; }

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
            for (int i = 0; i < l.Count; i++) { l[i].Id = i + 1; l[i].Folder = FolderOf(l[i]); l[i].System = IsSystem(l[i].Name, l[i].Publisher); }
            LastUse(l, UserAssist());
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
                            a.Icon = S(k, "DisplayIcon"); a.Url = S(k, "URLInfoAbout"); a.NoRemove = S(k, "NoRemove") == "1";
                            m[name + "|" + a.Version] = a;
                        }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
        }

        /// <summary>Thư viện chạy nền, bản vá và driver: gỡ nhầm thì ứng dụng khác hoặc thiết bị ngừng chạy.</summary>
        public static bool IsSystem(string name, string publisher)
        {
            if (publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
                return Regex.IsMatch(name, @"Visual C\+\+.*(Redistributable|Runtime)|WebView2|Update Health|^(Security )?Update for|^Microsoft (\.NET|ASP\.NET|Windows Desktop Runtime)", RegexOptions.IgnoreCase);
            return Regex.IsMatch(publisher, @"^(Intel|Realtek|NVIDIA|Advanced Micro|AMD|Synaptics|Qualcomm|Broadcom|MediaTek)", RegexOptions.IgnoreCase)
                && Regex.IsMatch(name, @"\bdrivers?\b|chipset|PROSet|Management Engine|Serial IO", RegexOptions.IgnoreCase);
        }

        public static bool IsRemover(string exe) { return Regex.IsMatch(Path.GetFileName(exe), @"^(unins|uninst|remove|setup|install)|setup\.exe$|installer\.exe$|uninstaller", RegexOptions.IgnoreCase); }

        /// <summary>Tách "đường dẫn,số" của icon.</summary>
        public static string IconPath(string icon, out int index)
        {
            index = 0;
            Match m = Regex.Match(icon, @"^(.*),\s*(-?\d+)$");
            if (m.Success) { icon = m.Groups[1].Value; int.TryParse(m.Groups[2].Value, out index); }
            return Environment.ExpandEnvironmentVariables(icon.Trim().Trim('"')).Replace('/', '\\');
        }

        /// <summary>Thư mục riêng của ứng dụng; rỗng nếu không biết hoặc là thư mục dùng chung.</summary>
        static string FolderOf(AppItem a)
        {
            int n; string icon = IconPath(a.Icon, out n), dir = a.Location;
            if (!Own(dir)) dir = icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && icon.IndexOf("Package Cache", StringComparison.OrdinalIgnoreCase) < 0 && icon.Length > 3 && icon[1] == ':' ? Path.GetDirectoryName(icon) : "";
            return Own(dir) ? dir.TrimEnd('\\') : "";
        }
        static bool Own(string dir)
        {
            if (dir.Length <= 3 || dir[1] != ':' || !Fs.IsDir(dir) || Guard.In(dir, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return false;
            foreach (Environment.SpecialFolder s in new Environment.SpecialFolder[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles,
                Environment.SpecialFolder.CommonProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData })
                if (Guard.In(Environment.GetFolderPath(s), dir)) return false; // là chính nó hoặc nằm trên nó
            return true;
        }

        /// <summary>Lần mở gần nhất Windows tự ghi (UserAssist): đường dẫn hoặc tên lối tắt, và thời điểm.</summary>
        static List<KeyValuePair<string, DateTime>> UserAssist()
        {
            List<KeyValuePair<string, DateTime>> l = new List<KeyValuePair<string, DateTime>>();
            try
            {
                using (RegistryKey root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist"))
                {
                    if (root == null) return l;
                    foreach (string g in root.GetSubKeyNames())
                        using (RegistryKey c = root.OpenSubKey(g + @"\Count"))
                        {
                            if (c == null) continue;
                            foreach (string v in c.GetValueNames())
                            {
                                byte[] d = c.GetValue(v) as byte[];
                                if (d == null || d.Length < 68) continue;
                                long t = BitConverter.ToInt64(d, 60);
                                if (t > 0 && t < DateTime.MaxValue.ToFileTimeUtc()) l.Add(new KeyValuePair<string, DateTime>(Rot13(v), DateTime.FromFileTimeUtc(t)));
                            }
                        }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            return l;
        }
        public static string Rot13(string s)
        {
            char[] c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
                if (c[i] >= 'a' && c[i] <= 'z') c[i] = (char)('a' + (c[i] - 'a' + 13) % 26);
                else if (c[i] >= 'A' && c[i] <= 'Z') c[i] = (char)('A' + (c[i] - 'A' + 13) % 26);
            return new string(c).Replace("{6D809377-6AF0-444B-8957-A3773F02200E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
                .Replace("{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        }
        /// <summary>Gắn lần mở vào ứng dụng có thư mục khớp sát nhất, hoặc trùng tên lối tắt. Không khớp thì để trống chứ không đoán.</summary>
        public static void LastUse(List<AppItem> apps, List<KeyValuePair<string, DateTime>> used)
        {
            foreach (KeyValuePair<string, DateTime> u in used)
            {
                if (u.Key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    string n = Path.GetFileNameWithoutExtension(u.Key.Substring(u.Key.LastIndexOf('\\') + 1));
                    if (n.Length < 4 || IsRemover(n + ".exe")) continue;
                    foreach (AppItem a in apps)
                        if ((a.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || a.Name.StartsWith(n + " ", StringComparison.OrdinalIgnoreCase)) && a.Used < u.Value && !a.System) a.Used = u.Value;
                    continue;
                }
                if (u.Key.IndexOf('\\') < 0) { AppItem by = ById(apps, u.Key); if (by != null && by.Used < u.Value) by.Used = u.Value; continue; }
                if (!u.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || IsRemover(u.Key.Substring(u.Key.LastIndexOf('\\') + 1))) continue;
                AppItem best = null;
                foreach (AppItem a in apps)
                    if (a.Folder.Length > 0 && u.Key.StartsWith(a.Folder + "\\", StringComparison.OrdinalIgnoreCase) && (best == null || a.Folder.Length > best.Folder.Length)) best = a;
                if (best != null && best.Used < u.Value) best.Used = u.Value;
            }
        }

        /// <summary>Có ứng dụng được Windows ghi bằng tên riêng (vd Microsoft.VisualStudioCode) thay vì đường dẫn. Chỉ nhận khi khớp đúng một ứng dụng.</summary>
        static AppItem ById(List<AppItem> apps, string id)
        {
            if (id.Length > 3 && id[1] == ':' && id[2] == '.') // c:.users.ten.appdata... : đường dẫn đã thay \ bằng dấu chấm
            {
                AppItem best = null;
                foreach (AppItem a in apps)
                    if (a.Folder.Length > 0 && id.StartsWith(a.Folder.Replace('\\', '.') + ".", StringComparison.OrdinalIgnoreCase) && (best == null || a.Folder.Length > best.Folder.Length)) best = a;
                return best;
            }
            if (id.IndexOf('!') >= 0 || id.IndexOf('_') >= 0 || id.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase)) return null;
            if (id == "MSEdge") return apps.Find(delegate(AppItem a) { return a.Name == "Microsoft Edge"; });
            string[] part = id.Split('.');
            for (int i = part.Length > 1 ? 1 : 0; i < part.Length; i++) // phần đầu thường là tên hãng
            {
                string w = Plain(part[i]);
                if (w.Length < 6 || w == "windows" || w == "client" || w == "desktop" || w == "browser") continue;
                List<AppItem> hit = apps.FindAll(delegate(AppItem a) { return !a.System && Plain(a.Name).Contains(w); });
                if (hit.Count == 1) return hit[0];
            }
            return null;
        }

        /// <summary>Icon của ứng dụng dạng data URI; null nếu không có.</summary>
        public static string IconOf(AppItem a)
        {
            int n; string p = IconPath(a.Icon, out n), exe = null;
            if (p.Length > 0 && !IsRemover(p)) { string x = Media.Icon(p, n); if (x != null) return x; }
            if (a.Folder.Length > 0)
                try
                {
                    string name = Plain(a.Name), first = Plain(a.Name.Split(' ')[0]);
                    foreach (string f in Directory.GetFiles(a.Folder, "*.exe"))
                    {
                        string e = Plain(Path.GetFileNameWithoutExtension(f));
                        if (e.Length >= 3 && !IsRemover(f) && (name.Contains(e) || e.Contains(name) || first.Length >= 4 && e.StartsWith(first)) && (exe == null || f.Length < exe.Length)) exe = f;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return (exe != null ? Media.Icon(exe, 0) : null) ?? (p.Length > 0 ? Media.Icon(p, n) : null);
        }
        static string Plain(string s) { return Regex.Replace(s, @"[^\p{L}]|64|32", "").ToLowerInvariant(); }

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

    public class StartItem { public string Id, Name, Command, Scope, Exe = "", Publisher = "", About = "", Kind = "user", Advice = "off"; public bool Enabled, Admin, Gone; public long Memory; }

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

        /// <summary>Thêm chương trình vào danh sách tự chạy của riêng người dùng này.</summary>
        public string Add(string exe)
        {
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.IndexOf('"') >= 0 || !File.Exists(exe)) throw new UserError("Hãy chọn một tệp chương trình (.exe).");
            string name = Path.GetFileNameWithoutExtension(exe);
            foreach (StartItem s in List())
                if (ExeOf(s.Command).Equals(exe, StringComparison.OrdinalIgnoreCase) || s.Id.Equals("user|" + name, StringComparison.OrdinalIgnoreCase)) throw new UserError("Chương trình này đã có trong danh sách.");
            using (RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (RegistryKey k = cu.CreateSubKey(_base + @"\Run")) k.SetValue(name, "\"" + exe + "\"");
            return name;
        }
        /// <summary>Chỉ dùng cho mục do chính app thêm; lệnh phải còn nguyên như lúc thêm.</summary>
        public void Remove(string name, string command)
        {
            using (RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (RegistryKey k = cu.OpenSubKey(_base + @"\Run", true))
            {
                if (k == null || Convert.ToString(k.GetValue(name)) != command) throw new UserError("Mục này đã thay đổi, hãy tải lại danh sách.");
                k.DeleteValue(name);
            }
            using (RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (RegistryKey k = cu.OpenSubKey(_base + @"\Explorer\StartupApproved\Run", true)) if (k != null) k.DeleteValue(name, false);
        }

        /// <summary>Tệp chạy trong lệnh khởi động (kể cả khi tệp không còn); rỗng nếu không tách được.</summary>
        public static string ExeOf(string command)
        {
            string exe, args;
            if (command.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) command = "\"" + Target(command) + "\"";
            if (Apps.Split(command, File.Exists, out exe, out args) || Apps.Split(command, delegate(string s) { return true; }, out exe, out args)) return exe;
            return "";
        }
        static string Target(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
                object s = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                return Convert.ToString(s.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, s, null));
            }
            catch (Exception) { return ""; } // lối tắt hỏng: coi như không biết
        }

        /// <summary>Điền nhà phát hành, loại, khuyến nghị và bộ nhớ đang dùng.</summary>
        public static void Describe(List<StartItem> l)
        {
            Process[] all = Process.GetProcesses();
            try
            {
                foreach (StartItem s in l)
                {
                    s.Exe = ExeOf(s.Command); s.Gone = s.Exe.Length > 3 && s.Exe[1] == ':' && !File.Exists(s.Exe);
                    if (s.Exe.Length > 0 && !s.Gone)
                        try { FileVersionInfo v = FileVersionInfo.GetVersionInfo(s.Exe); s.Publisher = (v.CompanyName ?? "").Trim(); s.About = (v.FileDescription ?? "").Trim(); }
                        catch (IOException) { }
                    Classify(s);
                    if (s.Exe.Length > 0 && !s.Gone) s.Memory = MemoryOf(all, s.Exe);
                }
            }
            finally { foreach (Process p in all) p.Dispose(); }
        }
        public static void Classify(StartItem s)
        {
            string all = s.Name + " " + Path.GetFileName(s.Exe) + " " + s.About;
            bool win = s.Exe.Length > 0 && Guard.In(s.Exe, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            bool guard = Regex.IsMatch(all, @"UniKey|EVKey|OpenKey|GoTiengViet|Kaspersky|Avast|\bAVG|\bESET|Bitdefender|Norton|McAfee|Malwarebytes|\bBkav|Defender", RegexOptions.IgnoreCase);
            s.Kind = win ? "system" : Regex.IsMatch(all, @"updat(e|er)|upgrade", RegexOptions.IgnoreCase) ? "update" : "user";
            s.Advice = s.Gone ? "gone" : win ? "keep" : guard ? "guard" : "off";
        }
        /// <summary>Bộ nhớ riêng của mọi tiến trình cùng tên trong thư mục chương trình (Zalo chạy từ thư mục con theo phiên bản).</summary>
        static long MemoryOf(Process[] all, string exe)
        {
            string n = Path.GetFileNameWithoutExtension(exe); long sure = 0, maybe = 0;
            foreach (Process p in all)
                try
                {
                    if (!p.ProcessName.Equals(n, StringComparison.OrdinalIgnoreCase)) continue;
                    long m = p.PrivateMemorySize64;
                    try { if (Guard.In(p.MainModule.FileName, Path.GetDirectoryName(exe))) sure += m; }
                    catch (System.ComponentModel.Win32Exception) { maybe += m; } // chạy quyền cao hơn nên không xem được đường dẫn
                }
                catch (InvalidOperationException) { } // vừa thoát
            return sure > 0 ? sure : maybe;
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
