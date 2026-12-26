// SPDX-License-Identifier: GPL-3.0-or-later
// Kiểm thử lõi trên một "máy giả" trong thư mục riêng. Không bao giờ dọn máy thật.
using System;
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
            foreach (Action t in new Action[] { GuardRules, JunkClean, JunkBusyAndExcluded, ScanAndRemove, DupSafety, ListBatch, RealSize, SavedIndex, HashMemory, StartupToggle, SplitCommand, UpdateRules })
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

            Scanner sc = new Scanner(g);
            ScanIndex ix = sc.Scan(new string[] { W }, new Job());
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
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(k, false); }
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
            F(@"Tools\CoNgay\un.exe", 5, 1, 1); string dir = W + @"\Tools\CoNgay"; DateTime day = new DateTime(2025, 3, 4, 12, 0, 0, DateTimeKind.Local);
            Directory.SetCreationTime(dir, day);
            Is(Apps.GuessDate(dir, "") == "20250304" && Apps.GuessDate("", "\"" + dir + "\\un.exe\" /S") == "20250304", "đoán ngày cài từ thư mục");
            Is(Apps.GuessDate("", "MsiExec.exe /X{A}") == "" && Apps.GuessDate(@"D:\", "") == "", "không đoán bừa ngày cài");
        }
    }
}
