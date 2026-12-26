// SPDX-License-Identifier: GPL-3.0-or-later
// Danh mục file rác/cache tạo lại được, và cách dọn chúng (xóa thẳng, không qua Thùng rác).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace HoloClean
{
    public class Job
    {
        public volatile bool Cancel, Paused;
        /// <summary>Đứng chờ khi người dùng bấm Tạm dừng; bấm Hủy thì đi tiếp để thoát.</summary>
        public void Rest() { while (Paused && !Cancel) System.Threading.Thread.Sleep(50); }
        public Action<object> Progress = delegate { };
        DateTime _last;
        public void Report(Func<object> make)
        {
            if (Cancel) return;
            DateTime n = DateTime.UtcNow;
            lock (this) { if ((n - _last).TotalMilliseconds < 150) return; _last = n; }
            Progress(make());
        }
    }

    public class JunkCat
    {
        public string Id, Group, Name, Note;
        public bool Default;            // tích sẵn
        public string[] Busy = new string[0]; // đang chạy thì không dọn
        public List<string> Roots = new List<string>();
        public string Prefix;           // chỉ file có tên bắt đầu thế này, không đi vào thư mục con
        public bool ByAge;              // chỉ mục cấp 1 mà mọi thứ bên trong đều cũ
        public bool Bin;                // Thùng rác
        public long Size;
        public long Files;
        public string BusyWith;
    }

    public class CleanResult
    {
        public long Bytes, Files, Skipped;
        public List<string> Notes = new List<string>();
    }

    public class Junk
    {
        readonly Places _p;
        readonly Guard _g;
        public int TempHours = 72;
        public Func<string, bool> Running = IsRunning;
        public bool UseBin = true; // tắt khi kiểm thử

        public Junk(Places p, Guard g) { _p = p; _g = g; }

        public static bool Runs(string name) { return IsRunning(name); }
        static bool IsRunning(string name)
        {
            Process[] ps = Process.GetProcessesByName(name);
            foreach (Process x in ps) x.Dispose();
            return ps.Length > 0;
        }

        static JunkCat Cat(string group, string id, string name, string note, bool def, string[] busy, params string[] roots)
        {
            JunkCat c = new JunkCat();
            c.Group = group; c.Id = id; c.Name = name; c.Note = note; c.Default = def;
            if (busy != null) c.Busy = busy;
            c.Roots.AddRange(roots);
            return c;
        }

        static IEnumerable<string> Subdirs(string dir)
        {
            List<Entry> l = new List<Entry>();
            Fs.List(dir, l);
            foreach (Entry e in l) if (e.IsDir && !e.IsLink) yield return Fs.Join(dir, e.Name);
        }

        void Chromium(List<JunkCat> all, string id, string name, string exe, string userData)
        {
            JunkCat c = Cat("browser", id, "Cache " + name, "Ảnh và mã trang web lưu tạm. Giữ nguyên mật khẩu, lịch sử, phiên đăng nhập.", true, new string[] { exe });
            foreach (string prof in Subdirs(userData))
            {
                string n = Path.GetFileName(prof);
                if (n != "Default" && n != "Guest Profile" && !n.StartsWith("Profile ")) continue;
                foreach (string s in new string[] { "Cache", "Code Cache", "GPUCache" }) c.Roots.Add(prof + "\\" + s);
            }
            all.Add(c);
        }

        public List<JunkCat> Catalog()
        {
            string L = _p.Local, R = _p.Roaming, U = _p.Profile;
            List<JunkCat> a = new List<JunkCat>();
            JunkCat t = Cat("system", "temp", "File tạm của ứng dụng", "Chỉ xóa mục mà mọi file bên trong đã cũ hơn thời hạn trong Cài đặt.", true, null, _p.Temp);
            t.ByAge = true; a.Add(t);
            a.Add(Cat("system", "crash", "Báo cáo sự cố", "Bản ghi lỗi của ứng dụng và Windows.", true, null,
                L + @"\CrashDumps", L + @"\Microsoft\Windows\WER\ReportArchive", L + @"\Microsoft\Windows\WER\ReportQueue"));
            JunkCat th = Cat("system", "thumbs", "Ảnh thu nhỏ của Explorer", "Windows tự tạo lại khi mở thư mục. File đang dùng sẽ được bỏ qua.", true, null, L + @"\Microsoft\Windows\Explorer");
            th.Prefix = "thumbcache_"; a.Add(th);
            a.Add(Cat("system", "shader", "Cache đồ họa DirectX", "Game và ứng dụng tạo lại trong lần mở sau.", true, null, L + @"\D3DSCache"));
            JunkCat bin = Cat("system", "bin", "Thùng rác", "Dọn xong là không khôi phục được các file trong đó.", false, null);
            bin.Bin = true; a.Add(bin);

            Chromium(a, "chrome", "Google Chrome", "chrome", L + @"\Google\Chrome\User Data");
            Chromium(a, "edge", "Microsoft Edge", "msedge", L + @"\Microsoft\Edge\User Data");
            Chromium(a, "coccoc", "Cốc Cốc", "browser", L + @"\CocCoc\Browser\User Data");
            Chromium(a, "brave", "Brave", "brave", L + @"\BraveSoftware\Brave-Browser\User Data");
            JunkCat ff = Cat("browser", "firefox", "Cache Firefox", "Ảnh và mã trang web lưu tạm. Giữ nguyên mật khẩu, lịch sử, phiên đăng nhập.", true, new string[] { "firefox" });
            foreach (string prof in Subdirs(L + @"\Mozilla\Firefox\Profiles")) ff.Roots.Add(prof + @"\cache2");
            a.Add(ff);

            a.Add(Cat("dev", "gradle", "Gradle", "Thư viện build Android/Java. Lần build sau sẽ tải lại, cần mạng.", false, new string[] { "java", "studio64", "idea64" }, U + @"\.gradle\caches"));
            a.Add(Cat("dev", "npm", "npm", "Gói đã tải. Không ảnh hưởng node_modules trong dự án.", false, new string[] { "npm" }, L + @"\npm-cache\_cacache", L + @"\npm-cache\_logs"));
            a.Add(Cat("dev", "yarn", "Yarn", "Gói đã tải, tự tải lại khi cần.", false, null, L + @"\Yarn\Cache"));
            a.Add(Cat("dev", "pnpm", "pnpm (thông tin gói)", "Chỉ dọn phần thông tin gói, không đụng kho file dùng chung.", false, null, L + @"\pnpm-cache"));
            a.Add(Cat("dev", "composer", "Composer", "Gói PHP đã tải. Không ảnh hưởng thư mục vendor.", false, null, L + @"\Composer"));
            a.Add(Cat("dev", "pip", "pip", "Gói Python đã tải. Không ảnh hưởng gói đã cài.", false, null, L + @"\pip\cache"));
            a.Add(Cat("dev", "pub", "Dart / Flutter Pub", "Dự án Flutter dùng trực tiếp kho này: dọn xong phải chạy flutter pub get.", false, new string[] { "dart", "flutter" }, L + @"\Pub\Cache\hosted"));
            a.Add(Cat("dev", "nuget", "NuGet", "Gói .NET. Dự án sẽ tải lại khi build.", false, new string[] { "devenv", "MSBuild" }, U + @"\.nuget\packages"));
            a.Add(Cat("dev", "vscode", "Cache VS Code", "Giữ nguyên cài đặt, tiện ích và phiên làm việc.", false, new string[] { "Code" },
                R + @"\Code\Cache", R + @"\Code\Code Cache", R + @"\Code\CachedData", R + @"\Code\GPUCache", R + @"\Code\CachedExtensionVSIXs"));

            a.Add(Cat("ai", "hf", "Hugging Face", "Model và bộ dữ liệu đã tải. Tải lại có thể mất nhiều giờ.", false, new string[] { "python" }, U + @"\.cache\huggingface\hub"));
            a.Add(Cat("ai", "whisper", "Whisper", "Model nhận dạng giọng nói.", false, new string[] { "python" }, U + @"\.cache\whisper"));
            a.Add(Cat("ai", "torch", "PyTorch Hub", "Model đã tải qua torch.hub.", false, new string[] { "python" }, U + @"\.cache\torch"));
            a.Add(Cat("ai", "ollama", "Ollama", "TOÀN BỘ model đã tải về, kể cả model bạn tự tạo.", false, new string[] { "ollama", "ollama app" }, U + @"\.ollama\models"));

            foreach (JunkCat c in a)
            {
                List<string> ok = new List<string>();
                foreach (string r in c.Roots) if (Fs.IsDir(r) && _g.IsJunkRoot(r)) ok.Add(r);
                c.Roots = ok;
            }
            return a;
        }

        string BusyWith(JunkCat c)
        {
            foreach (string b in c.Busy) if (Running(b)) return b;
            return null;
        }

        public List<JunkCat> Scan(Job job)
        {
            List<JunkCat> all = Catalog();
            System.Threading.Tasks.Parallel.ForEach(all, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate(JunkCat c)
            {
                if (c.Bin) { if (UseBin) { long b, n; ShellTrash.Query(out b, out n); c.Size = b; c.Files = n; } return; }
                foreach (string root in c.Roots)
                    foreach (string top in Targets(c, root, job)) Measure(top, c, job);
                if (c.Size > 0) c.BusyWith = BusyWith(c);
            });
            all.RemoveAll(delegate(JunkCat c) { return c.Files == 0; });
            return all;
        }

        /// <summary>Các mục cấp 1 được phép xóa của một thư mục cache.</summary>
        List<string> Targets(JunkCat c, string root, Job job)
        {
            List<string> r = new List<string>();
            List<Entry> l = new List<Entry>();
            Fs.List(root, l);
            DateTime limit = DateTime.UtcNow.AddHours(-Math.Max(24, TempHours));
            foreach (Entry e in l)
            {
                if (job.Cancel) break;
                string p = Fs.Join(root, e.Name);
                if (c.Prefix != null && (e.IsDir || !e.Name.StartsWith(c.Prefix, StringComparison.OrdinalIgnoreCase))) continue;
                if (c.ByAge && (e.IsLink || !AllOlder(p, e, limit, job))) continue;
                r.Add(p);
            }
            return r;
        }

        static bool AllOlder(string path, Entry e, DateTime limit, Job job)
        {
            if (e.Newest > limit) return false;
            if (!e.IsDir) return true;
            Stack<string> st = new Stack<string>();
            List<Entry> l = new List<Entry>();
            st.Push(path);
            while (st.Count > 0)
            {
                if (job.Cancel) return false;
                string d = st.Pop();
                if (!Fs.List(d, l)) return false; // không đọc được thì coi như đang dùng
                foreach (Entry x in l)
                {
                    if (x.Newest > limit) return false;
                    if (x.IsDir && !x.IsLink) st.Push(Fs.Join(d, x.Name));
                }
            }
            return true;
        }

        static void Measure(string top, JunkCat c, Job job)
        {
            Entry? e0 = Fs.Stat(top);
            if (e0 == null) return;
            if (!e0.Value.IsDir) { c.Size += e0.Value.Size; c.Files++; return; }
            if (e0.Value.IsLink) return;
            Stack<string> st = new Stack<string>();
            List<Entry> l = new List<Entry>();
            st.Push(top);
            while (st.Count > 0 && !job.Cancel)
            {
                string d = st.Pop();
                Fs.List(d, l);
                foreach (Entry x in l)
                {
                    if (x.IsLink) continue;
                    if (x.IsDir) st.Push(Fs.Join(d, x.Name));
                    else { c.Size += x.Size; c.Files++; }
                }
            }
        }

        public CleanResult Clean(ICollection<string> ids, Job job)
        {
            CleanResult r = new CleanResult();
            foreach (JunkCat c in Catalog()) // dựng lại danh mục, không tin dữ liệu từ giao diện
            {
                if (!ids.Contains(c.Id) || job.Cancel) continue;
                string busy = BusyWith(c);
                if (busy != null) { r.Notes.Add(c.Name + ": bỏ qua vì " + busy + " đang chạy"); continue; }
                if (c.Bin)
                {
                    long b, n;
                    if (!UseBin) continue;
                    ShellTrash.Query(out b, out n);
                    if (n > 0 && ShellTrash.Empty()) { r.Bytes += b; r.Files += n; }
                    continue;
                }
                foreach (string root in c.Roots)
                    foreach (string top in Targets(c, root, job)) Wipe(top, r, job, c.Name);
            }
            return r;
        }

        static void Wipe(string path, CleanResult r, Job job, string label)
        {
            if (job.Cancel) return;
            Entry? s = Fs.Stat(path);
            if (s == null) return;
            Entry e = s.Value;
            if (e.IsDir)
            {
                if (!e.IsLink) // junction: chỉ gỡ lối tắt, không đi vào trong
                {
                    List<Entry> l = new List<Entry>();
                    Fs.List(path, l);
                    foreach (Entry x in l) Wipe(Fs.Join(path, x.Name), r, job, label);
                }
                Fs.RemoveDir(path); // còn file bị khóa bên trong thì tự thất bại, đúng ý
                return;
            }
            if (Fs.DeleteFile(path))
            {
                r.Files++;
                if (!e.IsLink) r.Bytes += e.Size;
                job.Report(delegate { return new { stage = label, files = r.Files, bytes = r.Bytes }; });
            }
            else r.Skipped++;
        }
    }
}
