// SPDX-License-Identifier: GPL-3.0-or-later
// Kiểm thử lõi trên một "máy giả" trong thư mục riêng. Không bao giờ dọn máy thật.
using System;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace HoloClean
{
    class FakeTrash : ITrash
    {
        public List<string> Sent = new List<string>();
        public string Send(string p)
        {
            Sent.Add(p);
            if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p);
            return null;
        }
    }

    static class T
    {
        static int ok, bad;
        static string W; // thư mục máy giả
        static void Is(bool c, string what)
        {
            if (c) ok++; else { bad++; Console.WriteLine("  SAI: " + what); }
        }
        static string F(string rel, int size, int daysOld, byte fill)
        {
            string p = Path.Combine(W, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            byte[] b = new byte[size];
            for (int i = 0; i < size; i++) b[i] = fill;
            File.WriteAllBytes(p, b);
            Age(p, daysOld);
            return p;
        }
        static void Age(string p, int d)
        {
            DateTime t = DateTime.UtcNow.AddDays(-d);
            if (Directory.Exists(p)) { Directory.SetCreationTimeUtc(p, t); Directory.SetLastWriteTimeUtc(p, t); }
            else { File.SetCreationTimeUtc(p, t); File.SetLastWriteTimeUtc(p, t); File.SetLastAccessTimeUtc(p, t); }
        }
        static void Junction(string link, string target)
        {
            ProcessStartInfo i = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"");
            i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true;
            using (Process p = Process.Start(i)) p.WaitForExit();
            if (!Directory.Exists(link)) throw new Exception("mklink");
        }
        static Places Fake()
        {
            Places p = new Places();
            p.Profile = W + @"\Users\An"; p.Local = p.Profile + @"\AppData\Local"; p.Roaming = p.Profile + @"\AppData\Roaming";
            p.Temp = p.Local + @"\Temp"; p.Windows = W + @"\Windows"; p.ProgramFiles = W + @"\Program Files";
            p.ProgramFilesX86 = W + @"\Program Files (x86)"; p.ProgramData = W + @"\ProgramData";
            foreach (string s in new string[] { "Desktop", "Documents", "Downloads" }) { p.Known.Add(p.Profile + "\\" + s); Directory.CreateDirectory(p.Profile + "\\" + s); }
            foreach (string s in new string[] { p.Temp, p.Roaming, p.Windows, p.ProgramFiles, p.ProgramFilesX86, p.ProgramData }) Directory.CreateDirectory(s);
            return p;
        }

        static int Main(string[] a)
        {
            // Đặt trên thư mục build, không đặt trong Temp thật
            W = Path.Combine(Path.GetFullPath(a[0]), "may-gia-" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(W);
            foreach (Action t in new Action[] { GuardRules, JunkClean, JunkBusyAndExcluded, ScanAndRemove, WebRoot, MoveData, DupSafety, ListBatch, RealSize, SavedIndex, HashMemory, KeepAccessTime, StartupToggle, SplitCommand, UpdateRules, MediaPreview })
            {
                Console.WriteLine(t.Method.Name);
                try { t(); }
                catch (Exception e) { bad++; Console.WriteLine("  LỖI: " + e); }
            }
            RemoveTree(W);
            Console.WriteLine("Đạt " + ok + ", sai " + bad);
            return bad == 0 ? 0 : 1;
        }
        static void RemoveTree(string d) // chỉ xóa máy giả do chính bài kiểm thử tạo
        {
            List<Entry> l = new List<Entry>(); Fs.List(d, l);
            foreach (Entry e in l) { string p = Fs.Join(d, e.Name); if (e.IsDir && !e.IsLink) RemoveTree(p); else if (e.IsDir) Fs.RemoveDir(p); else Fs.DeleteFile(p); }
            Fs.RemoveDir(d);
        }

        static void GuardRules()
        {
            Places p = Fake(); Guard g = new Guard(p);
            p.InstallDirs.Add(W + @"\Tools\App");
            string doc = F(@"Users\An\Documents\a.zip", 10, 1, 1);
            Is(g.WhyNotTrash(doc) == null, "file tài liệu được phép");
            foreach (string s in new string[] { @"C:\", "C:", "", @"D:\x\..\Windows", @"\\may\chia-se\a", @"C:\a\*", "C:/a/b", @"C:\a:luong", @"C:\a\b.", @"a\b",
                p.Profile, W + @"\Users", W, p.Windows, p.Windows + @"\System32\a.txt", p.ProgramFiles + @"\X\a.exe", p.ProgramData + @"\a",
                p.Known[1], p.Local + @"\X\a.db", p.Profile + @"\.ssh\id_rsa", W + @"\Users\Binh\a.zip", W + @"\Tools\App\data.bin", W + @"\Tools", @"C:\hiberfil.sys", @"D:\$RECYCLE.BIN\a", @"D:\.pnpm-store\v10\index\70", @"D:\.cong-cu\a", W + @"\x\.pnpm-store\a" })
                Is(g.WhyNotTrash(s) != null, "phải chặn: " + s);
            Is(g.IsAppArea(@"D:\.pnpm-store\v10") && g.IsAppArea(W + @"\x\.pnpm-store\a") && !g.IsAppArea(@"D:\web\.next"), "khóa kho pnpm, không khóa nhầm .next");
            string db = F(@"xampp\mysql\data\ibdata1", 10, 1, 1);
            Is(g.WhyNotTrash(db) != null, "chặn ibdata1");
            Is(g.WhyNotTrash(F(@"vm\may.vhdx", 10, 1, 1)) != null, "chặn ổ đĩa ảo");
            g.Excluded.Add(W + @"\Giu");
            Is(g.WhyNotTrash(F(@"Giu\a.zip", 10, 1, 1)) != null, "chặn thư mục loại trừ");
            Is(g.WhyNotTrash(F(@"Giu2\a.zip", 10, 1, 1)) == null, "Giu2 không bị nhầm với Giu");
            Directory.CreateDirectory(W + @"\that"); F(@"that\x.zip", 10, 1, 1); Junction(W + @"\lien", W + @"\that");
            Is(g.WhyNotTrash(W + @"\lien\x.zip") != null, "chặn qua junction");

            Is(g.IsJunkRoot(p.Temp), "Temp chuẩn");
            Is(!g.IsJunkRoot(p.Local), "không nhận cả AppData\\Local");
            Is(!g.IsJunkRoot(p.Local + @"\Zalo"), "không nhận thư mục ứng dụng một cấp");
            Is(!g.IsJunkRoot(p.Known[1]), "không nhận Documents");
            Is(!g.IsJunkRoot(p.Profile + @"\.gradle"), "không nhận cả .gradle");
            string old = p.Temp;
            foreach (string s in new string[] { p.Profile, W, p.Profile + @"\Documents", @"D:\Temp" }) { p.Temp = s; Is(!g.IsJunkRoot(s), "TEMP đặt sai chỗ: " + s); }
            p.Temp = old;
        }

        static void JunkClean()
        {
            Places p = Fake(); Junk j = new Junk(p, new Guard(p)); j.UseBin = false; j.Running = delegate { return false; };
            string t = @"Users\An\AppData\Local\Temp\";
            string old = F(t + "cu.tmp", 1000, 10, 1), fresh = F(t + "moi.tmp", 1000, 0, 1);
            string mixOld = F(t + @"phien\cu.dat", 1000, 30, 1), mixNew = F(t + @"phien\sau\moi.dat", 1000, 0, 1);
            string inst = F(t + @"giai-nen\a.dll", 1000, 0, 1); File.SetLastWriteTimeUtc(inst, DateTime.UtcNow.AddYears(-3));
            string allOld = F(t + @"het\sau\a.dat", 500, 30, 1); Age(W + "\\" + t + @"het\sau", 30); Age(W + "\\" + t + "het", 30);
            string ro = F(t + "chidoc.tmp", 10, 30, 1); File.SetAttributes(ro, FileAttributes.ReadOnly);
            string locked = F(t + "khoa.tmp", 10, 30, 1);

            string cache = @"Users\An\AppData\Local\Google\Chrome\User Data\Default\";
            string c1 = F(cache + @"Cache\Cache_Data\f_1", 2000, 0, 1), login = F(cache + "Login Data", 100, 0, 1), cook = F(cache + @"Network\Cookies", 100, 0, 1);
            string precious = F(@"quy\anh.jpg", 100, 0, 1); Junction(W + "\\" + cache + @"Cache\lien", W + @"\quy");
            string th = F(@"Users\An\AppData\Local\Microsoft\Windows\Explorer\thumbcache_96.db", 100, 0, 1), ex = F(@"Users\An\AppData\Local\Microsoft\Windows\Explorer\khac.db", 100, 0, 1);
            string npm = F(@"Users\An\AppData\Local\npm-cache\_cacache\x", 100, 0, 1);

            List<JunkCat> s = j.Scan(new Job());
            JunkCat temp = s.Find(delegate(JunkCat c) { return c.Id == "temp"; });
            Is(temp.Size == 1520 && temp.Files == 4, "đo Temp, được " + temp.Size + "/" + temp.Files);
            Is(File.Exists(old), "quét không xóa gì");
            Is(!s.Find(delegate(JunkCat c) { return c.Id == "npm"; }).Default, "mục lập trình không tích sẵn");

            CleanResult r;
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                r = j.Clean(new string[] { "temp", "chrome", "thumbs", "khong-co" }, new Job());
            Is(!File.Exists(old) && !File.Exists(allOld) && !File.Exists(ro), "xóa file tạm cũ");
            Is(!Directory.Exists(W + "\\" + t + "het"), "xóa cả thư mục tạm cũ");
            Is(File.Exists(fresh) && File.Exists(mixOld) && File.Exists(mixNew), "giữ mục tạm còn file mới");
            Is(File.Exists(inst), "giữ file vừa giải nén dù ngày sửa cũ");
            Is(File.Exists(locked) && r.Skipped == 1, "bỏ qua file đang khóa");
            Is(!File.Exists(c1) && File.Exists(login) && File.Exists(cook), "chỉ xóa cache Chrome");
            Is(File.Exists(precious), "không đi theo junction ra ngoài");
            Is(!File.Exists(th) && File.Exists(ex), "chỉ xóa thumbcache");
            Is(File.Exists(npm), "mục không chọn thì giữ");
            Is(r.Bytes == 1510 + 2000 + 100, "số byte giải phóng, được " + r.Bytes);
            Is(Directory.Exists(p.Temp), "giữ thư mục Temp");
        }

        static void JunkBusyAndExcluded()
        {
            Places p = Fake(); Guard g = new Guard(p); Junk j = new Junk(p, g); j.UseBin = false;
            string c1 = F(@"Users\An\AppData\Local\Google\Chrome\User Data\Profile 1\Cache\a", 100, 0, 1);
            j.Running = delegate(string n) { return n == "chrome"; };
            CleanResult r = j.Clean(new string[] { "chrome" }, new Job());
            Is(File.Exists(c1) && r.Notes.Count == 1, "Chrome đang chạy thì không dọn");
            j.Running = delegate { return false; };
            g.Excluded.Add(p.Local + @"\Google");
            j.Clean(new string[] { "chrome" }, new Job());
            Is(File.Exists(c1), "thư mục loại trừ thì không dọn");
        }

        static void ScanAndRemove()
        {
            Places p = Fake(); Guard g = new Guard(p);
            int M = 1 << 20;
            string big = F(@"D1\Phim\a.mkv", 3 * M, 400, 1), recent = F(@"D1\Phim\b.mkv", 2 * M, 1, 2);
            string win = F(@"Windows\big.bin", 3 * M, 400, 3), app = F(@"Users\An\AppData\Local\X\big.bin", 3 * M, 400, 4);
            F(@"D1\web\package.json", 10, 200, 1); string nm = F(@"D1\web\node_modules\x\a.js", 2 * M, 1, 5); F(@"D1\web\node_modules\x\node_modules\y.js", 10, 1, 1); F(@"D1\web\package-lock.json", 5, 1, 1);
            string zalo = F(@"Zalo Data\media\anh.jpg", 2 * M, 400, 11), pg = F(@"csdl\base\1\1234", 2 * M, 400, 12); F(@"csdl\PG_VERSION", 3, 400, 1);
            string pack = F(@"D1\web\.git\objects\pack\a.pack", 2 * M, 400, 13);
            string stray = F(@"D1\khac\node_modules\a.js", 10, 1, 1);
            string pvid = F(@"D1\web\public\intro.mp4", 2 * M, 400, 6);
            Directory.CreateDirectory(W + @"\D1\rong\ben-trong"); Directory.CreateDirectory(W + @"\D1\web\storage");
            Junction(W + @"\D1\vong", W + @"\D1");

            Scanner sc = new Scanner(g); sc.LargeMin = M; sc.OldMin = M;
            // Bấm Tạm dừng giữa lúc quét: đứng yên, không mất gì, bấm tiếp thì ra đủ kết quả
            Job hold = new Job(); int reports = 0; bool still = false;
            hold.Progress = delegate { if (Interlocked.Increment(ref reports) == 1) hold.Paused = true; };
            ScanIndex ix = null;
            Thread run = new Thread(delegate() { ix = sc.Scan(new string[] { W }, hold); }); run.Start();
            still = !run.Join(700) && hold.Paused; hold.Paused = false; run.Join();
            Is(still && ix != null, "tạm dừng rồi quét tiếp");
            Job quit = new Job(); quit.Paused = true; ScanIndex none = ix;
            Thread halt = new Thread(delegate() { none = new Scanner(g).Scan(new string[] { W }, quit); }); halt.Start(); Thread.Sleep(150); quit.Cancel = true;
            Is(halt.Join(3000) && none == null, "đang tạm dừng vẫn hủy được");
            Is(sc.Live.Large == Scanner.Large(ix, M).Count && sc.Live.LargeBytes == Scanner.Large(ix, M).Sum(f => f.Disk) && sc.Live.Large > 0, "số tệp lớn đếm dần khớp danh sách cuối");
            Is(sc.Live.Old == Scanner.Old(ix, 6, M).Count && sc.Live.OldBytes == Scanner.Old(ix, 6, M).Sum(f => f.Disk) && sc.Live.Old > 0, "số tệp cũ đếm dần khớp danh sách cuối");
            Is(sc.Live.Dev == ix.Dev.Count && sc.Live.Empty > 0, "đếm dần thư mục dự án và thư mục rỗng");
            long real = Directory.GetFiles(W + @"\D1\Phim").Sum(f => new FileInfo(f).Length);
            Is(ix.Find(W + @"\D1\Phim").Size == real, "dung lượng thư mục");
            Is(ix.Find(W + @"\D1\vong") == null, "không đi vào junction vòng");
            List<string> large = Scanner.Large(ix, M).Select(f => f.Path).ToList();
            Is(large.Contains(big) && large.Contains(win) && !large.Contains(nm), "danh sách file lớn");
            Is(Scanner.Lock(ix.Files.First(f => f.Path == zalo)) == "app" && Scanner.Lock(ix.Files.First(f => f.Path == pg)) == "app" && g.WhyNotTrash(zalo) != null, "khóa dữ liệu Zalo và PostgreSQL ngoài AppData");
            Is(Scanner.Lock(ix.Files.First(f => f.Path == pack)) == "app" && g.WhyNotTrash(pack) != null, "khóa file trong .git");
            Is(Scanner.Lock(ix.Files.First(f => f.Path == win)) == "system" && Scanner.Lock(ix.Files.First(f => f.Path == app)) == "app", "khóa file hệ thống/ứng dụng");
            List<string> oldf = Scanner.Old(ix, 6, M).Select(f => f.Path).ToList();
            Is(oldf.Contains(big) && !oldf.Contains(recent) && !oldf.Contains(win) && !oldf.Contains(app) && !oldf.Contains(pvid), "danh sách file cũ");
            Is(ix.Dev.Count == 1 && ix.Dev[0].Dir.Path == W + @"\D1\web\node_modules", "node_modules chỉ tính khi có package.json, không tính lồng nhau");
            Is(!ix.Dev[0].Measured && ix.Find(W + @"\D1\web\node_modules").Size == 0, "phần tự sinh để đo sau");
            long web = ix.Find(W + @"\D1\web").Size, gen = Alloc(W + @"\D1\web\node_modules"); object gate = new object();
            Job stop = new Job(); stop.Progress = delegate { stop.Cancel = true; };
            Scanner.MeasureGenerated(ix, stop, gate);
            Is(!ix.Dev[0].Measured && ix.Dev[0].Dir.Size == 0, "dừng giữa chừng thì vẫn là chưa đo");
            Is(gen >= 2 * M && Scanner.MeasureGenerated(ix, new Job(), gate) && ix.Dev[0].Dir.Size == gen && ix.Find(W + @"\D1\web").Size == web + gen, "đo tiếp phần tự sinh đủ số và cộng lên cha");
            Is(Scanner.MeasureGenerated(ix, new Job(), gate) && ix.Dev[0].Dir.Size == gen, "đo lại không cộng đôi");
            List<string> empty = Scanner.Empty(ix).Select(n => n.Path).ToList();
            Is(empty.Contains(W + @"\D1\rong") && !empty.Contains(W + @"\D1\web\storage"), "thư mục rỗng, chừa dự án");

            FakeTrash tr = new FakeTrash(); Remover rm = new Remover(g, tr);
            CleanResult r = rm.Files(ix, ix.Files.Where(f => f.Path == win || f.Path == app).Select(f => f.Id).ToList(), false, new Job());
            Is(r.Files == 0 && r.Skipped == 2 && tr.Sent.Count == 0, "không cho xóa mục khóa kể cả khi giao diện gửi lên");
            int bigId = ix.Files.First(f => f.Path == big).Id;
            byte[] keep = File.ReadAllBytes(big); File.WriteAllBytes(big, keep);
            r = rm.Files(ix, new int[] { bigId }, false, new Job());
            Is(r.Files == 0 && File.Exists(big), "file vừa bị sửa thì không xóa");
            int rid = ix.Files.First(f => f.Path == recent).Id; long before = ix.Find(W + @"\D1").Size;
            r = rm.Files(ix, new int[] { rid }, false, new Job());
            Is(r.Files == 1 && !File.Exists(recent) && ix.Find(W + @"\D1").Size == before - 2 * M, "xóa một file và trừ dung lượng");

            File.WriteAllText(W + @"\D1\rong\ben-trong\moi.txt", "x");
            r = rm.EmptyDirs(ix, new string[] { W + @"\D1\rong", W + @"\D1\Phim" }, new Job());
            Is(r.Files == 0 && File.Exists(W + @"\D1\rong\ben-trong\moi.txt") && File.Exists(big), "thư mục hết rỗng thì giữ");
            File.Delete(W + @"\D1\rong\ben-trong\moi.txt");
            r = rm.EmptyDirs(ix, new string[] { W + @"\D1\rong" }, new Job());
            Is(r.Files == 1 && !Directory.Exists(W + @"\D1\rong"), "xóa thư mục rỗng");
            r = rm.DevDirs(ix, new int[] { ix.Dev[0].Id }, new Job());
            Is(r.Files == 1 && !Directory.Exists(W + @"\D1\web\node_modules") && File.Exists(W + @"\D1\web\package.json") && File.Exists(stray), "xóa node_modules");
        }

        class FakeWhere : IWhere
        {
            public Dictionary<string, string> E = new Dictionary<string, string>(), D = new Dictionary<string, string>(); public bool Refuse;
            public string GetEnv(string n) { return E.ContainsKey(n) ? E[n] : null; }
            public void SetEnv(string n, string v) { if (Refuse) return; if (v == null) E.Remove(n); else E[n] = v; }
            public string GetFolder(string id) { return D.ContainsKey(id) ? D[id] : null; }
            public void SetFolder(string id, string p) { D[id] = p; }
        }
        static void MoveData()
        {
            Places p = Fake(); FakeWhere w = new FakeWhere(); FakeTrash tr = new FakeTrash(); List<MoveJob> jobs = new List<MoveJob>(); int saves = 0; bool busy = false;
            Mover m = new Mover(p, w, tr, jobs, delegate { saves++; }); m.Running = delegate { return busy; };
            string npm = p.Local + @"\npm-cache"; F(@"Users\An\AppData\Local\npm-cache\a\1.bin", 3000, 5, 1); F(@"Users\An\AppData\Local\npm-cache\b.bin", 70, 9, 2); Directory.CreateDirectory(npm + @"\rong");
            MoveRule r = m.Rule("npm"); string to = W + @"\OD\HOLOData\Developer\npm-cache"; long big = 1L << 40;
            Is(Mover.TargetIn(W + @"\OD\", r) == to && m.PathOf(r) == npm && m.WhyNot(r) == null, "vị trí mặc định và nơi đến");
            Func<Action, bool> no = delegate(Action a) { try { a(); return false; } catch (UserError) { return true; } };
            Is(no(delegate { m.Run(r, npm, to, 1000, new Job()); }) && !Directory.Exists(to) && jobs.Count == 0, "ổ đích thiếu chỗ thì không chép");
            Job stop = new Job(); stop.Progress = delegate { stop.Cancel = true; };
            Is(m.Run(r, npm, to, big, stop) == null && !Directory.Exists(to) && File.Exists(npm + @"\b.bin") && w.E.Count == 0 && m.JobOf("npm") == null, "hủy giữa chừng thì bỏ bản sao, bản gốc nguyên");
            using (File.Open(npm + @"\b.bin", FileMode.Open, FileAccess.Read, FileShare.Read))
                Is(no(delegate { m.Run(r, npm, to, big, new Job()); }) && File.Exists(npm + @"\a\1.bin") && !Directory.Exists(to) && w.E.Count == 0, "đang bị giữ thì không đổi vị trí");
            w.Refuse = true; Is(no(delegate { m.Run(r, npm, to, big, new Job()); }) && Directory.Exists(npm) && !Directory.Exists(npm + Mover.Old) && !Directory.Exists(to), "không lưu được vị trí mới thì trả lại như cũ"); w.Refuse = false;
            MoveJob j = m.Run(r, npm, to, big, new Job());
            Is(j.State == "moved" && w.E["npm_config_cache"] == to && File.ReadAllBytes(to + @"\a\1.bin").SequenceEqual(File.ReadAllBytes(npm + Mover.Old + @"\a\1.bin")) && Directory.Exists(to + @"\rong") && !Directory.Exists(npm) && m.WhyNot(r) != null, "chuyển cache, giữ bản cũ");
            busy = true; Is(no(delegate { m.Move("gradle", @"Q:\", new Job()); }), "phần mềm đang chạy thì không chuyển"); busy = false;
            m.Undo("npm"); Is(Directory.Exists(npm) && !w.E.ContainsKey("npm_config_cache") && Directory.Exists(to) && m.WhyNot(r) == null && Mover.TargetIn(W + @"\OD", r) == to + "-2", "quay lại vị trí cũ, lần sau không ghi đè");
            to += "-2"; m.Run(r, npm, to, big, new Job()); string extra = npm + Mover.Old + @"\moi.txt"; File.WriteAllText(extra, "x");
            Is(no(delegate { m.CleanOld("npm", new Job()); }) && File.Exists(extra), "bản cũ có tệp mới thì không xóa"); File.Delete(extra);
            string keep = m.JobOf("npm").Backup; m.JobOf("npm").Backup = p.Profile + @"\Documents"; Is(no(delegate { m.CleanOld("npm", new Job()); }) && Directory.Exists(p.Profile + @"\Documents"), "file lưu bị sửa đường dẫn thì không xóa"); m.JobOf("npm").Backup = keep;
            CleanResult cr = m.CleanOld("npm", new Job());
            Is(cr.Bytes == m.JobOf("npm").Bytes && !Directory.Exists(npm + Mover.Old) && File.Exists(to + @"\b.bin") && m.JobOf("npm").State == "cleaned" && no(delegate { m.Undo("npm"); }), "xóa bản cũ, bản mới còn đủ");

            Directory.CreateDirectory(p.Profile + @"\.gradle"); MoveRule d = m.Rule("downloads"); w.D[d.Folder] = d.Default; string f1 = F(@"Users\An\Downloads\phim.mkv", 5000, 300, 3); string dt = W + @"\OD\HOLOData\Personal\Downloads";
            m.Run(d, d.Default, dt, big, new Job()); Is(w.D[d.Folder] == dt && File.Exists(f1) && File.GetLastWriteTimeUtc(dt + @"\phim.mkv") == File.GetLastWriteTimeUtc(f1), "chuyển thư mục Windows, giữ ngày sửa");
            m.CleanOld("downloads", new Job()); Is(tr.Sent.Count == 1 && tr.Sent[0] == d.Default, "bản cũ của thư mục cá nhân vào Thùng rác");
            w.D[m.Rule("documents").Folder] = p.Profile + @"\OneDrive\Documents"; Is(m.WhyNot(m.Rule("documents")) != null && m.WhyNot(m.Rule("zalo")) != null, "thư mục trong OneDrive và mục chỉ hướng dẫn thì không tự chuyển");

            // App bị tắt giữa lúc đổi vị trí: bản gốc đã đổi tên, biến đã đặt
            string pip = m.Rule("pip").Default, pt = W + @"\OD\HOLOData\Developer\pip-cache"; F(@"Users\An\AppData\Local\pip\cache\x", 10, 1, 1); Directory.CreateDirectory(pt); Directory.Move(pip, pip + Mover.Old); w.E["PIP_CACHE_DIR"] = pt;
            jobs.Add(new MoveJob { Rule = "pip", From = pip, To = pt, Backup = pip + Mover.Old, State = "switching" }); m.Recover(m.JobOf("pip"));
            Is(File.Exists(pip + @"\x") && !Directory.Exists(pt) && !w.E.ContainsKey("PIP_CACHE_DIR") && saves > 5, "khôi phục sau khi app bị tắt giữa chừng");
            Guard g = new Guard(p);
            Is(g.IsAppArea(@"D:\HOLOData\Developer\gradle\a") && g.IsAppArea(@"D:\HOLOData\Personal\Downloads") && !g.IsAppArea(@"D:\HOLOData\Personal\Downloads\a.zip") && g.IsWebRoot(@"D:\HOLOData\Personal\Downloads"), "không dọn nhầm dữ liệu đã chuyển");
        }

        static void WebRoot()
        {
            Places p = Fake(); p.InstallDirs.Add(W + @"\Xm"); Guard g = new Guard(p);
            F(@"Xm\htdocs\shop\composer.lock", 10, 1, 1); F(@"Xm\htdocs\shop\vendor\a\b.php", 5000, 1, 1); F(@"Xm\php\composer.lock", 10, 1, 1); F(@"Xm\php\vendor\a.php", 10, 1, 1);
            F(@"Xm\htdocs\Zalo Data\composer.lock", 10, 1, 1); F(@"Xm\htdocs\Zalo Data\vendor\a.php", 10, 1, 1);
            ScanIndex ix = new Scanner(g).Scan(new string[] { W + @"\Xm" }, new Job());
            Is(ix.Dev.Count == 1 && ix.Dev[0].Dir.Path == W + @"\Xm\htdocs\shop\vendor", "dự án trong htdocs của XAMPP được nhận ra, phần còn lại của XAMPP vẫn khóa");
            Is(g.WhyNotTrash(W + @"\Xm\htdocs\shop\vendor") == null && g.WhyNotTrash(W + @"\Xm\php\vendor") != null && g.WhyNotTrash(W + @"\Xm\htdocs") != null, "chỉ mục con của htdocs được phép xóa");
        }

        static void DupSafety()
        {
            Places p = Fake(); Guard g = new Guard(p); int M = 1 << 20;
            string a = F(@"trung\1.bin", M, 9, 7), b = F(@"trung\2.bin", M, 5, 7), c = F(@"trung\sau\3.bin", M, 1, 7);
            string near = F(@"trung\gan.bin", M, 1, 7); // giống đầu và cuối, khác ở giữa
            using (FileStream s = File.OpenWrite(near)) { s.Seek(M / 2, SeekOrigin.Begin); s.WriteByte(9); }
            string h1 = F(@"trung\cung.bin", M + 5, 1, 8);
            Cmd("mklink /H \"" + W + "\\trung\\cung2.bin\" \"" + h1 + "\"");
            ScanIndex ix = new Scanner(g).Scan(new string[] { W + @"\trung" }, new Job());
            ix.Dups = Scanner.Duplicates(ix, M, new Job(), new HashCache());
            Is(ix.Dups.Count == 1 && ix.Dups[0].Files.Count == 3, "một nhóm ba bản, loại file gần giống và hardlink");
            FakeTrash tr = new FakeTrash(); Remover rm = new Remover(g, tr);
            int[] all = ix.Dups[0].Files.Select(f => f.Id).ToArray();
            CleanResult r = rm.Files(ix, all, true, new Job());
            Is(r.Files == 0 && File.Exists(a) && File.Exists(b) && File.Exists(c), "chọn hết thì không xóa bản nào");
            int ida = ix.Dups[0].Files.First(f => f.Path == a).Id, idb = ix.Dups[0].Files.First(f => f.Path == b).Id;
            File.WriteAllText(c, "da doi"); // bản được giữ lại đã bị sửa
            r = rm.Files(ix, new int[] { ida, idb }, true, new Job());
            Is(r.Files == 0 && File.Exists(a), "bản giữ lại đã hỏng thì không xóa");
            r = rm.Files(ix, new int[] { ida }, true, new Job());
            Is(r.Files == 1 && !File.Exists(a) && File.Exists(b), "xóa một bản, giữ bản kia");
        }

        static void Cmd(string c)
        {
            ProcessStartInfo i = new ProcessStartInfo("cmd.exe", "/c " + c); i.UseShellExecute = false; i.CreateNoWindow = true; i.RedirectStandardOutput = true;
            using (Process x = Process.Start(i)) { x.StandardOutput.ReadToEnd(); x.WaitForExit(); if (x.ExitCode != 0) throw new Exception(c); }
        }
        static long Alloc(string dir)
        {
            List<Entry> l = new List<Entry>(); Fs.List(dir, l);
            return l.Sum(e => e.IsDir ? Alloc(Fs.Join(dir, e.Name)) : e.Alloc);
        }

        static void ListBatch()
        {
            // Nhiều file tên dài để tràn qua nhiều lô 64 KB
            string d = W + @"\nhieu"; Directory.CreateDirectory(d + @"\con-trong");
            for (int k = 0; k < 700; k++) File.WriteAllBytes(d + "\\" + new string('x', 90) + "-tệp số " + k, new byte[k % 5]);
            List<Entry> a = new List<Entry>(), b = new List<Entry>();
            Is(Fs.List(d, a) && Fs.ListSlow(d, b) && a.Count == 701, "đọc theo lô đủ mục, được " + a.Count);
            Func<Entry, string> key = delegate(Entry e) { return e.Name + e.IsDir + e.IsLink + e.Size + e.Write.Ticks + e.Create.Ticks; };
            Is(a.Select(key).OrderBy(x => x).SequenceEqual(b.Select(key).OrderBy(x => x)), "đọc theo lô giống cách cũ");
            Is(!Fs.List(W + @"\khong-co", a) && a.Count == 0, "thư mục không tồn tại");
            Is(Fs.List(d + @"\con-trong", a) && a.Count == 0, "thư mục trống");
            Disk disk = Disk.Of(W); Is(disk.Key.StartsWith("disk") && disk.Ntfs, "nhận ra ổ cứng vật lý: " + disk.Key);
        }

        static void RealSize()
        {
            int M = 1 << 20; string d = W + @"\that-su";
            string one = F(@"that-su\a\goc.bin", 4 * M, 400, 3); Directory.CreateDirectory(d + @"\b");
            Cmd("mklink /H \"" + d + "\\b\\ten-hai.bin\" \"" + one + "\"");
            string z = F(@"that-su\nen.bin", 4 * M, 400, 0); Cmd("compact /c \"" + z + "\"");
            Guard g = new Guard(Fake()); ScanIndex ix = new Scanner(g).Scan(new string[] { d }, new Job());
            FileRec zip = ix.Files.First(f => f.Path == z);
            Is(zip.Size == 4 * M && zip.Disk < M, "file nén tính theo phần chiếm trên đĩa, được " + zip.Disk);
            Is(ix.Roots[0].Size == 4 * M + zip.Disk && ix.Roots[0].Files == 3, "hardlink chỉ tính một lần, được " + ix.Roots[0].Size);
            Is(ix.Files.Count(f => f.Linked) == 2 && !zip.Linked, "đánh dấu file có tên khác");
            FileRec link = ix.Files.First(f => f.Linked && f.Disk > 0);
            CleanResult r = new Remover(g, new FakeTrash()).Files(ix, new int[] { link.Id }, false, new Job());
            Is(r.Files == 1 && r.Bytes == 0 && ix.Roots[0].Size == 4 * M + zip.Disk, "xóa một tên của hardlink không báo giải phóng");

            Seen s = new Seen(true); ulong far = 5000000, seq = (7UL << 48) | far;
            Is(s.Add(far) && !s.Add(seq) && s.Add(far + 1) && s.Add(0) && s.Add(0), "bản đồ bit theo số thứ tự MFT"); s.Remove(seq); Is(s.Add(far), "trả lại file đã nhận");
            Seen o = new Seen(false); Is(o.Add(far) && o.Add(seq) && !o.Add(seq), "ổ không phải NTFS dùng đủ mã");
        }

        static void SavedIndex()
        {
            int M = 1 << 20; F(@"luu\Phim ảnh\á.mkv", 2 * M, 400, 1); F(@"luu\web\package.json", 5, 1, 1); F(@"luu\web\node_modules\a.js", 9, 1, 1); Directory.CreateDirectory(W + @"\luu\rong");
            ScanIndex a = new Scanner(new Guard(Fake())).Scan(new string[] { W + @"\luu" }, new Job());
            MemoryStream m = new MemoryStream(); IndexFile.Save(a, m); byte[] raw = m.ToArray();
            ScanIndex b = IndexFile.Load(new MemoryStream(raw));
            Is(b != null && b.Stale && !a.Stale, "nạp lại thì chỉ để xem");
            Is(b.TotalFiles == a.TotalFiles && b.Time == a.Time && b.Roots[0].Size == a.Roots[0].Size && b.Find(W + @"\luu\Phim ảnh").Size == a.Find(W + @"\luu\Phim ảnh").Size, "nạp lại đúng số liệu");
            Is(b.Files.Count == 1 && b.Files[0].Path == a.Files[0].Path && b.Files[0].Write == a.Files[0].Write && b.Files[0].Disk == a.Files[0].Disk, "nạp lại đúng file");
            Is(b.Dev.Count == 1 && !b.Dev[0].Measured && b.Dev[0].Project.Path == W + @"\luu\web", "nạp lại đúng thư mục tự sinh");
            Is(Scanner.Empty(b).Count == 1 && Scanner.Old(b, 6, M).Count == 1, "danh sách dựng được từ bản nạp lại");
            FakeTrash tr = new FakeTrash(); Remover rm = new Remover(new Guard(Fake()), tr); int refused = 0;
            foreach (Action t in new Action[] { delegate { rm.Files(b, new int[] { b.Files[0].Id }, false, new Job()); }, delegate { rm.DevDirs(b, new int[] { b.Dev[0].Id }, new Job()); }, delegate { rm.EmptyDirs(b, new string[] { W + @"\luu\rong" }, new Job()); } })
                try { t(); } catch (UserError) { refused++; }
            Is(refused == 3 && tr.Sent.Count == 0 && Directory.Exists(W + @"\luu\rong"), "không xóa gì dựa vào kết quả lần trước");
            Is(IndexFile.Load(new MemoryStream(raw.Take(raw.Length / 2).ToArray())) == null && IndexFile.Load(new MemoryStream(new byte[50])) == null && IndexFile.Load(new MemoryStream()) == null, "file lưu bị hỏng thì bỏ qua");
        }

        static void KeepAccessTime()
        {
            string a = F(@"giomo\1.bin", 1 << 20, 9, 7), b = F(@"giomo\2.bin", 1 << 20, 9, 7);
            DateTime old = new DateTime(2023, 3, 4, 5, 6, 7, DateTimeKind.Utc);
            foreach (string f in new string[] { a, b }) File.SetLastAccessTimeUtc(f, old);
            long[] before = Fs.Times(a);
            Scanner sc = new Scanner(new Guard(Fake()));
            ScanIndex ix = sc.Scan(new string[] { W + @"\giomo" }, new Job());
            Is(Scanner.Duplicates(ix, 1 << 20, new Job(), new HashCache()).Count == 1 && File.GetLastAccessTimeUtc(a) == old && File.GetLastAccessTimeUtc(b) == old, "so trùng không đổi lần mở cuối");
            File.SetLastAccessTimeUtc(a, DateTime.UtcNow); long[] t = Fs.Times(a); t[0] = before[0]; Fs.KeepAccess(a, t);
            Is(File.GetLastAccessTimeUtc(a) == old && Fs.Times(a)[2] == t[2], "trả lại lần mở cuối, giữ nguyên ChangeTime");
            File.WriteAllText(a, "moi"); DateTime w = File.GetLastAccessTimeUtc(a); Fs.KeepAccess(a, t);
            Is(File.GetLastAccessTimeUtc(a) == w, "tệp vừa bị sửa thì không động vào");
        }

        static void HashMemory()
        {
            int M = 1 << 20; string a = F(@"bam\1.bin", M, 9, 7), b = F(@"bam\2.bin", M, 9, 7), c = F(@"bam\3.bin", M, 9, 7);
            Scanner sc = new Scanner(new Guard(Fake())); HashCache h = new HashCache();
            Func<ScanIndex> scan = delegate { return sc.Scan(new string[] { W + @"\bam" }, new Job()); };
            ScanIndex ix = scan();
            Is(Scanner.Duplicates(ix, M, new Job(), h).Single().Files.Count == 3 && h.BytesRead == 3L * (M + (128 << 10)), "lần đầu đọc đủ, được " + h.BytesRead);
            MemoryStream m = new MemoryStream(); h.Prune(ix); h.Save(m); m.Position = 0; h = HashCache.Load(m);
            Is(Scanner.Duplicates(scan(), M, new Job(), h).Single().Files.Count == 3 && h.BytesRead == 0, "lần sau không đọc lại, đã đọc " + h.BytesRead);
            // Sửa một byte ở giữa rồi đặt lại ngày sửa như cũ
            DateTime t = File.GetLastWriteTimeUtc(c); ix = scan();
            using (FileStream s = File.OpenWrite(c)) { s.Seek(M / 2, SeekOrigin.Begin); s.WriteByte(9); }
            File.SetLastWriteTimeUtc(c, t);
            Is(File.GetLastWriteTimeUtc(c) == t && Scanner.Duplicates(ix, M, new Job(), h).Single().Files.All(f => f.Path != c), "đổi nội dung mà giữ ngày sửa vẫn bị phát hiện");
            Is(Scanner.Duplicates(scan(), M, new Job(), h).Single().Files.Count == 2, "quét lại cũng không lấy mã cũ");
            Is(Scanner.Duplicates(scan(), M, new Job(), HashCache.Load(new MemoryStream(new byte[9]))).Count == 1, "bộ nhớ mã bị hỏng thì tính lại");
        }

        static void StartupToggle()
        {
            string k = @"Software\HoloCleanTest_" + Process.GetCurrentProcess().Id;
            try
            {
                using (RegistryKey r = Registry.CurrentUser.CreateSubKey(k + @"\Run")) r.SetValue("Zalo", "zalo.exe");
                Startup s = new Startup(k, false, null);
                Is(s.List().Count == 1 && s.List()[0].Enabled, "mặc định bật");
                s.Set("user|Zalo", false); Is(!s.List()[0].Enabled, "tắt");
                s.Set("user|Zalo", true); Is(s.List()[0].Enabled, "bật lại");
                bool threw = false; try { s.Set("user|KhongCo", false); } catch (UserError) { threw = true; }
                Is(threw, "mục lạ thì báo lỗi");
                string me = Process.GetCurrentProcess().MainModule.FileName, added = s.Add(me);
                Is(s.List().Count == 2 && Startup.ExeOf(s.List().Find(delegate(StartItem x) { return x.Name == added; }).Command) == me, "thêm chương trình");
                threw = false; try { s.Add(me); } catch (UserError) { threw = true; } Is(threw, "không thêm trùng");
                threw = false; try { s.Remove(added, "lenh khac"); } catch (UserError) { threw = true; } Is(threw && s.List().Count == 2, "lệnh đã đổi thì không bỏ");
                s.Remove(added, "\"" + me + "\""); Is(s.List().Count == 1 && s.List()[0].Name == "Zalo", "bỏ đúng mục đã thêm");
                List<StartItem> d = new List<StartItem> { new StartItem { Name = "A", Command = "\"" + me + "\" /x" }, new StartItem { Name = "SecurityHealth", Command = Environment.SystemDirectory + @"\notepad.exe" }, new StartItem { Name = "Mat", Command = "\"C:\\Khong co\\cap updater.exe\" -a" } };
                Startup.Describe(d);
                Is(d[0].Memory > 0 && d[0].Advice == "off" && d[1].Kind == "system" && d[1].Advice == "keep" && d[2].Gone && d[2].Advice == "gone" && d[2].Kind == "update", "loại, khuyến nghị và bộ nhớ của mục khởi động");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(k, false); }
        }

        static void MediaPreview()
        {
            Is(Media.Kind("A.JPG") == "image" && Media.Kind("a.b.mp4") == "video" && Media.Kind("x.mp3") == "audio" && Media.Kind("x.docx") == "doc" && Media.Kind("x.zip") == "zip" && Media.Kind("khong-duoi") == "other" && Media.Kind("") == "other", "phân loại tệp");
            Is(Media.CanPlay("a.mp4") && Media.CanPlay("a.JPG") && !Media.CanPlay("a.exe") && !Media.CanPlay("a.mp4.exe") && !Media.CanPlay("a.bat") && !Media.CanPlay("a.docx") && !Media.CanPlay("a.lnk"), "nút Phát chỉ mở ảnh, video, nhạc");
            string dir = W + @"\xemtruoc"; Directory.CreateDirectory(dir); string png = Path.Combine(dir, "ảnh thử.png"), bad = Path.Combine(dir, "hong.jpg"), txt = Path.Combine(dir, "a.txt");
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(640, 360)) { using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b)) g.Clear(System.Drawing.Color.Orange); b.Save(png, System.Drawing.Imaging.ImageFormat.Png); }
            File.WriteAllText(bad, "khong phai anh"); File.WriteAllText(txt, "x"); DateTime w = File.GetLastWriteTimeUtc(png);
            MediaInfo ok = null, no = null, no2 = null, no3 = null;
            Thread s = new Thread(delegate() { ok = Media.Read(png, 120); no = Media.Read(bad, 120); no2 = Media.Read(Path.Combine(dir, "mat.jpg"), 120); no3 = Media.Read(txt, 120); });
            s.SetApartmentState(ApartmentState.STA); s.Start(); s.Join();
            Is(ok.W == 640 && ok.H == 360, "kích thước ảnh");
            Is(ok.Img != null && ok.Img.StartsWith("data:image/jpeg;base64,"), "ảnh xem trước");
            Is(no.Img == null && no.W == 0 && no2.Img == null && no3.Img == null, "tệp hỏng, mất hoặc không phải ảnh thì để trống");
            Is(File.GetLastWriteTimeUtc(png) == w, "xem trước không sửa tệp");
        }

        static void UpdateRules()
        {
            Is(Updater.Newer("0.10.0", "0.9.9") && !Updater.Newer("0.3.0", "0.3.0") && !Updater.Newer("0.2.9", "0.3.0") && !Updater.Newer("1.0", "0.3.0") && !Updater.Newer("9.9.9-x", "0.3.0"), "so phiên bản");
            byte[] exe = File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "where.exe")); string sha;
            using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(exe)).Replace("-", "");
            string u = "https://github.com/sondv18/holo_clean/releases/download/v9.1.0/CleanHoloAI-9.1.0-Setup.exe";
            string good = "{\"tag_name\":\"v9.1.0\",\"draft\":false,\"assets\":[{\"name\":\"x.zip\"},{\"name\":\"CleanHoloAI-9.1.0-Setup.exe\",\"size\":" + exe.Length + ",\"digest\":\"sha256:" + sha + "\",\"browser_download_url\":\"" + u + "\"}]}";
            Release o = Updater.Parse(good);
            Is(o != null && o.HasSetup && o.Version == "9.1.0" && o.Url == u && o.Size == exe.Length, "đọc bản phát hành");
            foreach (string s in new string[] { good.Replace("sondv18/holo_clean/releases/download", "nguoi-la/x/releases/download"), good.Replace("https://github.com", "http://github.com"), good.Replace("sha256:", "md5:"), good.Replace("\"size\":" + exe.Length, "\"size\":999999999999") })
                Is(!Updater.Parse(s).HasSetup, "không nhận bộ cài lạ: " + s.Substring(0, 60));
            foreach (string s in new string[] { "", "[]", "<html>", good.Replace("v9.1.0\",\"draft", "v9.1.0/../x\",\"draft"), good.Replace("\"draft\":false", "\"draft\":true") }) Is(Updater.Parse(s) == null, "dữ liệu phát hành không hợp lệ");

            string dir = W + @"\capnhat"; Directory.CreateDirectory(dir); string f = Path.Combine(dir, o.Name);
            Is(Updater.Receive(new MemoryStream(exe), o, f, new Job()) && File.Exists(f), "nhận đúng file");
            Is(Updater.Launch(f, o.Sha256), "mở được bộ cài đúng mã");
            for (int k = 0; k < 40 && File.Exists(f); k++) { try { File.Delete(f); } catch (Exception) { System.Threading.Thread.Sleep(100); } }
            byte[] bad = (byte[])exe.Clone(); bad[bad.Length / 2] ^= 1;
            foreach (byte[] b in new byte[][] { bad, exe.Take(exe.Length - 1).ToArray(), exe.Concat(new byte[200000]).ToArray() })
            {
                bool threw = false; try { Updater.Receive(new MemoryStream(b), o, f, new Job()); } catch (UserError) { threw = true; }
                Is(threw && !File.Exists(f), "file tải sai thì báo lỗi và xóa");
            }
            Job stop = new Job(); stop.Cancel = true; Is(!Updater.Receive(new MemoryStream(exe), o, f, stop) && !File.Exists(f), "bấm Dừng thì xóa phần đã tải");
            File.WriteAllBytes(f, bad); Is(!Updater.Launch(f, o.Sha256), "file bị thay sau khi tải thì không mở");
            string keep = Path.Combine(dir, "khac.txt"); File.WriteAllText(keep, "x"); Updater.CleanUp(dir); Is(!File.Exists(f) && File.Exists(keep), "chỉ dọn bộ cài cũ");
            Is(!Updater.Installed(dir), "bản portable không tự cập nhật");
        }

        static void SplitCommand()
        {
            string e, a; Func<string, bool> ex = delegate(string s) { return s == @"C:\Program Files\My App\un.exe"; };
            Is(Apps.Split("\"C:\\Program Files\\My App\\un.exe\" /S", ex, out e, out a) && a == "/S", "có nháy");
            Is(Apps.Split(@"C:\Program Files\My App\un.exe /x", ex, out e, out a) && e.EndsWith("un.exe") && a == "/x", "thiếu nháy");
            Is(Apps.Split("MsiExec.exe /X{ABC}", ex, out e, out a) && a == "/X{ABC}", "msi");
            Is(!Apps.Split(@"C:\Khong\co.exe", ex, out e, out a), "không tồn tại");
            Is(Apps.IsSystem("Microsoft Visual C++ 2012 Redistributable (x64) - 11.0", "Microsoft Corporation") && Apps.IsSystem("Realtek High Definition Audio Driver", "Realtek Semiconductor Corp.") && Apps.IsSystem("Update for x64-based Windows Systems (KB1)", "Microsoft Corporation")
                && !Apps.IsSystem("Microsoft Edge", "Microsoft Corporation") && !Apps.IsSystem("Microsoft Visual Studio Code (User)", "Microsoft Corporation") && !Apps.IsSystem("Driver Booster", "IObit"), "nhận ra thành phần hệ thống");
            int ii; Is(Apps.IconPath("\"C:\\A b\\x.exe\",-101", out ii) == @"C:\A b\x.exe" && ii == -101 && Apps.IconPath(@"D:\x/y.ico", out ii) == @"D:\x\y.ico" && ii == 0, "tách đường dẫn icon");
            AppItem p1 = new AppItem { Name = "Bo A", Folder = @"C:\P\Hang" }, p2 = new AppItem { Name = "Bo B 2018", Folder = @"C:\P\Hang\B" }, p3 = new AppItem { Name = "Khac", Folder = "" };
            DateTime d1 = new DateTime(2024, 1, 2), d2 = new DateTime(2025, 1, 2); Func<string, DateTime, KeyValuePair<string, DateTime>> kv = delegate(string s, DateTime d) { return new KeyValuePair<string, DateTime>(s, d); };
            Apps.LastUse(new List<AppItem> { p1, p2, p3 }, new List<KeyValuePair<string, DateTime>> { kv(@"C:\P\Hang\B\b.exe", d1), kv(@"C:\P\Hang\B\unins000.exe", d2), kv(@"C:\P\HangKhac\z.exe", d2), kv(@"{X}\Bo A.lnk", d2) });
            AppItem q1 = new AppItem { Name = "Microsoft Visual Studio Code (User)", Folder = "" }, q2 = new AppItem { Name = "Redis on Windows", Folder = "" }, q3 = new AppItem { Name = "Cap", Folder = @"C:\U\Cap" };
            Apps.LastUse(new List<AppItem> { q1, q2, q3 }, new List<KeyValuePair<string, DateTime>> { kv("Microsoft.VisualStudioCode", d1), kv("Microsoft.Windows.ControlPanel", d2), kv("c:.u.cap.8.5.cap.exe", d1) });
            Is(q1.Used == d1 && q2.Used == DateTime.MinValue && q3.Used == d1, "khớp theo tên riêng của ứng dụng");
            Is(p2.Used == d1 && p1.Used == d2 && p3.Used == DateTime.MinValue && Apps.Rot13("Puebzr") == "Chrome", "lần dùng cuối gắn đúng ứng dụng, không tính trình gỡ");
            F(@"Tools\CoNgay\un.exe", 5, 1, 1); string dir = W + @"\Tools\CoNgay"; DateTime day = new DateTime(2025, 3, 4, 12, 0, 0, DateTimeKind.Local);
            Directory.SetCreationTime(dir, day);
            Is(Apps.GuessDate(dir, "") == "20250304" && Apps.GuessDate("", "\"" + dir + "\\un.exe\" /S") == "20250304", "đoán ngày cài từ thư mục");
            Is(Apps.GuessDate("", "MsiExec.exe /X{A}") == "" && Apps.GuessDate(@"D:\", "") == "", "không đoán bừa ngày cài");
        }
    }
}
