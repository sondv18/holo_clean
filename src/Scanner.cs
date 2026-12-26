// SPDX-License-Identifier: GPL-3.0-or-later
// Quét ổ đĩa một lần, dùng chung cho: phân tích dung lượng, file lớn, file cũ, file trùng, thư mục rỗng, dự án.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace HoloClean
{
    [Flags]
    public enum Area : byte { None = 0, System = 1, App = 2, Project = 4, Generated = 8, Excluded = 16 }

    public class Node
    {
        public string Name;
        public Node Parent;
        public List<Node> Kids;
        public long Size, Files;       // sau khi cộng dồn: gồm cả thư mục con
        public long OwnSize, OwnFiles;
        public DateTime Newest;        // file sửa gần nhất, không tính phần tự sinh
        public Area Area;
        public bool Unread, HasLink;
        public string Path { get { return Parent == null ? Name : Fs.Join(Parent.Path, Name); } }
    }

    public class FileRec
    {
        public int Id;
        public Node Dir;
        public string Name;
        public long Size;
        public DateTime Write, Used;
        public bool Cloud;
        public string Path { get { return Fs.Join(Dir.Path, Name); } }
    }

    public class DevDir { public int Id; public string Kind; public Node Dir; public Node Project; public string Restore; public bool Measured, Shared; }
    public class DupGroup { public int Id; public long Size; public List<FileRec> Files; }

    public class ScanIndex
    {
        public List<Node> Roots = new List<Node>();
        public List<FileRec> Files = new List<FileRec>(); // file từ 1 MB trở lên
        public List<DevDir> Dev = new List<DevDir>();
        public List<DupGroup> Dups;
        public DateTime Time;
        public long TotalFiles, TotalBytes, Unread;
        public double Seconds;

        public Node Find(string path)
        {
            foreach (Node r in Roots)
            {
                if (Guard.Same(path, r.Name)) return r;
                if (!Guard.Under(path, r.Name)) continue;
                Node n = r;
                foreach (string s in path.Substring(r.Name.TrimEnd('\\').Length + 1).TrimEnd('\\').Split('\\'))
                {
                    n = n.Kids == null ? null : n.Kids.Find(delegate(Node k) { return string.Equals(k.Name, s, StringComparison.OrdinalIgnoreCase); });
                    if (n == null) return null;
                }
                return n;
            }
            return null;
        }
    }

    public class Scanner
    {
        public const long MinFile = 1 << 20;
        readonly Guard _g;
        public Scanner(Guard g) { _g = g; }

        static readonly HashSet<string> Markers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".git", ".svn", ".hg", "package.json", "composer.json", "pubspec.yaml", "Cargo.toml", "pom.xml",
            "build.gradle", "build.gradle.kts", "go.mod", "pyproject.toml", "requirements.txt", "CMakeLists.txt" };

        // thư mục tự sinh -> file phải có bên cạnh thì mới dám coi là tạo lại được
        static readonly string[][] Gen = new string[][] {
            new string[] { "node_modules", "package.json", "npm install" },
            new string[] { ".next", "package.json", "npm run build" },
            new string[] { ".nuxt", "package.json", "npm run build" },
            new string[] { "vendor", "composer.lock", "composer install" },
            new string[] { "build", "pubspec.yaml", "flutter build" },
            new string[] { ".dart_tool", "pubspec.yaml", "flutter pub get" },
            new string[] { "build", "build.gradle", "gradlew build" },
            new string[] { "build", "build.gradle.kts", "gradlew build" },
            new string[] { ".gradle", "settings.gradle", "gradlew build" },
            new string[] { ".gradle", "settings.gradle.kts", "gradlew build" },
            new string[] { "target", "Cargo.toml", "cargo build" } };

        public ScanIndex Scan(IEnumerable<string> roots, Job job)
        {
            DateTime t0 = DateTime.UtcNow;
            ScanIndex ix = new ScanIndex();
            long files = 0, bytes = 0, unread = 0;
            string current = "";
            List<Thread> ts = new List<Thread>();
            foreach (string r in roots)
            {
                Node n = new Node(); n.Name = r;
                if (_g.IsExcluded(r)) n.Area = Area.Excluded;
                ix.Roots.Add(n);
                // Mỗi ổ một hàng đợi riêng để ổ cơ chậm không cản ổ SSD
                Pool pool = new Pool();
                pool.Push(n);
                for (int i = 0; i < Workers; i++)
                    ts.Add(new Thread(delegate()
                    {
                        List<Entry> l = new List<Entry>();
                        List<FileRec> mine = new List<FileRec>();
                        List<DevDir> dev = new List<DevDir>();
                        pool.Run(job, delegate(Node k)
                        {
                            string path = k.Path;
                            if (!Fs.List(path, l)) { k.Unread = true; Interlocked.Increment(ref unread); }
                            Visit(k, path, l, mine, dev, pool);
                            Interlocked.Add(ref files, k.OwnFiles);
                            Interlocked.Add(ref bytes, k.OwnSize);
                            current = path;
                            job.Report(delegate { return new { stage = "scan", files = Interlocked.Read(ref files), bytes = Interlocked.Read(ref bytes), path = current }; });
                        });
                        lock (ix) { ix.Files.AddRange(mine); ix.Dev.AddRange(dev); }
                    }));
            }
            Start(ts);
            if (job.Cancel) return null;
            foreach (Node r in ix.Roots) Sum(r);
            int id = 1;
            foreach (FileRec f in ix.Files) f.Id = id++;
            foreach (DevDir d in ix.Dev) d.Id = id++;
            ix.TotalFiles = files; ix.TotalBytes = bytes; ix.Unread = unread;
            ix.Time = DateTime.UtcNow;
            ix.Seconds = (ix.Time - t0).TotalSeconds;
            return ix;
        }

        static int Workers { get { return Math.Max(2, Math.Min(4, Environment.ProcessorCount - 1)); } }
        static void Start(List<Thread> ts)
        {
            foreach (Thread t in ts) { t.IsBackground = true; t.Priority = ThreadPriority.BelowNormal; t.Start(); }
            foreach (Thread t in ts) t.Join();
        }

        class Pool
        {
            readonly ConcurrentStack<Node> _work = new ConcurrentStack<Node>();
            int _pending;
            public void Push(Node n) { Interlocked.Increment(ref _pending); _work.Push(n); }
            public void Run(Job job, Action<Node> visit)
            {
                SpinWait sw = new SpinWait();
                while (Volatile.Read(ref _pending) > 0 && !job.Cancel)
                {
                    Node n;
                    if (!_work.TryPop(out n)) { sw.SpinOnce(); continue; }
                    try { visit(n); }
                    catch (Exception) { n.Unread = true; }
                    finally { Interlocked.Decrement(ref _pending); }
                }
            }
        }

        /// <summary>Đo node_modules, vendor, build... (rất nhiều file nhỏ nên tách khỏi lần quét chính). Dừng giữa chừng thì lần sau đo tiếp.</summary>
        public static bool MeasureGenerated(ScanIndex ix, Job job)
        {
            long files = 0, bytes = 0;
            List<Thread> ts = new List<Thread>();
            foreach (IGrouping<Node, DevDir> g in ix.Dev.Where(d => !d.Measured).GroupBy(d => Root(d.Dir)))
            {
                ConcurrentQueue<DevDir> q = new ConcurrentQueue<DevDir>(g);
                for (int i = 0; i < Workers; i++)
                    ts.Add(new Thread(delegate()
                    {
                        DevDir d;
                        List<Entry> l = new List<Entry>();
                        while (!job.Cancel && q.TryDequeue(out d))
                        {
                            long size = 0, count = 0;
                            Stack<string> st = new Stack<string>();
                            st.Push(d.Dir.Path);
                            while (st.Count > 0 && !job.Cancel)
                            {
                                string p = st.Pop();
                                Fs.List(p, l);
                                long own = 0, n = 0;
                                foreach (Entry e in l)
                                {
                                    if (e.IsLink) continue;
                                    if (e.IsDir) { if (e.Name == ".pnpm") d.Shared = true; st.Push(Fs.Join(p, e.Name)); }
                                    else { n++; own += e.Size; }
                                }
                                size += own; count += n;
                                Interlocked.Add(ref files, n); Interlocked.Add(ref bytes, own);
                                job.Report(delegate { return new { stage = "scan", files = Interlocked.Read(ref files), bytes = Interlocked.Read(ref bytes), path = p }; });
                            }
                            if (job.Cancel) return;
                            lock (ix)
                            {
                                d.Measured = true;
                                for (Node k = d.Dir; k != null; k = k.Parent) { k.Size += size; k.Files += count; }
                            }
                        }
                    }));
            }
            Start(ts);
            foreach (Node r in ix.Roots) Resort(r);
            return !job.Cancel;
        }
        static Node Root(Node n) { while (n.Parent != null) n = n.Parent; return n; }
        static void Resort(Node n)
        {
            if (n.Kids == null) return;
            n.Kids.Sort(delegate(Node a, Node b) { return b.Size.CompareTo(a.Size); });
            foreach (Node k in n.Kids) Resort(k);
        }

        void Visit(Node n, string path, List<Entry> l, List<FileRec> mine, List<DevDir> dev, Pool pool)
        {
            HashSet<string> names = null;
            if (l.Count < 5000)
            {
                names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Entry e in l)
                {
                    names.Add(e.Name);
                    if (!e.IsDir && Guard.IsDatabaseMarker(e.Name)) n.Area |= Area.App;
                }
                if ((n.Area & (Area.System | Area.App)) == 0)
                    foreach (Entry e in l) if (Markers.Contains(e.Name)) { n.Area |= Area.Project; break; }
            }
            foreach (Entry e in l)
            {
                if (e.IsLink) { n.HasLink = true; continue; }
                if (!e.IsDir)
                {
                    n.OwnFiles++;
                    if (!e.IsCloud) n.OwnSize += e.Size;
                    if (e.Write > n.Newest) n.Newest = e.Write;
                    if (e.Size >= MinFile && !e.IsCloud)
                    {
                        FileRec f = new FileRec();
                        f.Dir = n; f.Name = e.Name; f.Size = e.Size; f.Write = e.Write;
                        f.Used = e.Access > e.Newest ? e.Access : e.Newest;
                        mine.Add(f);
                    }
                    continue;
                }
                Node k = new Node();
                k.Name = e.Name; k.Parent = n; k.Area = n.Area;
                string kp = Fs.Join(path, e.Name);
                if ((k.Area & Area.System) == 0 && _g.IsSystemArea(kp)) k.Area |= Area.System;
                if ((k.Area & (Area.System | Area.App)) == 0 && _g.IsAppArea(kp)) k.Area |= Area.App;
                if ((k.Area & Area.Excluded) == 0 && _g.IsExcluded(kp)) k.Area |= Area.Excluded;
                if (e.IsSystem && n.Parent == null) k.Area |= Area.System;
                if (names != null && k.Area == (k.Area & Area.Project))
                    foreach (string[] g in Gen)
                        if (string.Equals(e.Name, g[0], StringComparison.OrdinalIgnoreCase) && names.Contains(g[1]))
                        {
                            k.Area |= Area.Generated;
                            DevDir d = new DevDir();
                            d.Kind = g[0]; d.Dir = k; d.Project = n; d.Restore = g[2];
                            dev.Add(d);
                            break;
                        }
                if (n.Kids == null) n.Kids = new List<Node>();
                n.Kids.Add(k);
                if ((k.Area & Area.Generated) == 0) pool.Push(k); // phần tự sinh đo sau, khi người dùng cần
            }
        }

        static void Sum(Node n)
        {
            n.Size = n.OwnSize; n.Files = n.OwnFiles;
            if (n.Kids == null) return;
            foreach (Node k in n.Kids)
            {
                Sum(k);
                n.Size += k.Size; n.Files += k.Files;
                if ((k.Area & Area.Generated) == 0 && k.Newest > n.Newest) n.Newest = k.Newest;
                if (k.Unread) n.Unread = true;
                if (k.HasLink) n.HasLink = true;
            }
            n.Kids.Sort(delegate(Node a, Node b) { return b.Size.CompareTo(a.Size); });
        }

        /// <summary>null = được chọn xóa; ngược lại là lý do khóa (để hiện trên giao diện).</summary>
        public static string Lock(FileRec f)
        {
            if ((f.Dir.Area & Area.Excluded) != 0) return "excluded";
            if ((f.Dir.Area & Area.System) != 0) return "system";
            if (f.Dir.Parent == null && f.Name.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)) return "system";
            if ((f.Dir.Area & Area.App) != 0) return "app";
            if (Guard.IsLockedFile(f.Name)) return "data";
            return null;
        }

        public static List<FileRec> Large(ScanIndex ix, long min)
        {
            return ix.Files.Where(f => f.Size >= min && (f.Dir.Area & (Area.Excluded | Area.Generated)) == 0)
                .OrderByDescending(f => f.Size).ToList();
        }

        public static List<FileRec> Old(ScanIndex ix, int months, long min)
        {
            DateTime limit = DateTime.UtcNow.AddMonths(-months);
            return ix.Files.Where(f => f.Dir.Area == Area.None && f.Size >= min && f.Used < limit && Lock(f) == null)
                .OrderByDescending(f => f.Size).ToList();
        }

        public static List<Node> Empty(ScanIndex ix)
        {
            List<Node> r = new List<Node>();
            Stack<Node> st = new Stack<Node>(ix.Roots);
            while (st.Count > 0)
            {
                Node n = st.Pop();
                if (n.Area != Area.None) continue;
                if (n.Parent != null && n.Files == 0 && !n.Unread && !HasGenerated(ix, n) && !n.HasLink) { r.Add(n); continue; }
                if (n.Kids != null) foreach (Node k in n.Kids) st.Push(k);
            }
            return r;
        }

        static bool HasGenerated(ScanIndex ix, Node n)
        {
            return ix.Dev.Any(d => { for (Node k = d.Dir; k != null; k = k.Parent) if (k == n) return true; return false; });
        }

        /// <summary>So nội dung thật bằng SHA-256; chỉ xét file ngoài dự án, ngoài vùng hệ thống và ứng dụng.</summary>
        public static List<DupGroup> Duplicates(ScanIndex ix, long min, Job job)
        {
            List<List<FileRec>> bySize = ix.Files
                .Where(f => f.Dir.Area == Area.None && f.Size >= min && Lock(f) == null)
                .GroupBy(f => f.Size).Where(g => g.Count() > 1)
                .OrderByDescending(g => g.Key).Select(g => g.ToList()).ToList();
            long total = bySize.Sum(g => Math.Min(g[0].Size, 128 << 10) * g.Count), done = 0;
            List<List<FileRec>> second = new List<List<FileRec>>();
            foreach (List<FileRec> g in bySize)
                foreach (List<FileRec> s in Split(g, false, job, ref done, total, "dup1"))
                    second.Add(s);
            total = second.Sum(g => g[0].Size * g.Count); done = 0;
            List<DupGroup> r = new List<DupGroup>();
            foreach (List<FileRec> g in second)
                foreach (List<FileRec> s in Split(g, true, job, ref done, total, "dup2"))
                {
                    // Hai tên cùng một file vật lý (hardlink): xóa một tên chẳng giải phóng gì
                    HashSet<string> seen = new HashSet<string>();
                    List<FileRec> real = s.Where(f => { string id = Fs.FileId(f.Path); return id == null || seen.Add(id); }).ToList();
                    if (real.Count < 2) continue;
                    DupGroup d = new DupGroup();
                    d.Id = r.Count + 1; d.Size = real[0].Size; d.Files = real.OrderBy(f => f.Write).ToList();
                    r.Add(d);
                }
            if (job.Cancel) return null;
            r.Sort(delegate(DupGroup a, DupGroup b) { return (b.Size * (b.Files.Count - 1)).CompareTo(a.Size * (a.Files.Count - 1)); });
            return r;
        }

        static List<List<FileRec>> Split(List<FileRec> g, bool full, Job job, ref long done, long total, string stage)
        {
            Dictionary<string, List<FileRec>> m = new Dictionary<string, List<FileRec>>();
            foreach (FileRec f in g)
            {
                if (job.Cancel) return new List<List<FileRec>>();
                string h = null;
                long before = done;
                string at = f.Path;
                job.Report(delegate { return new { stage = stage, done = before, total = total, path = at }; });
                try { h = Hash(f.Path, f.Size, full, job, ref done, total, stage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                done = before + (full ? f.Size : Math.Min(f.Size, 128 << 10));
                if (h == null) continue;
                List<FileRec> l;
                if (!m.TryGetValue(h, out l)) m[h] = l = new List<FileRec>();
                l.Add(f);
            }
            return m.Values.Where(x => x.Count > 1).ToList();
        }

        static string Hash(string path, long size, bool full, Job job, ref long done, long total, string stage)
        {
            byte[] buf = new byte[1 << 20];
            using (FileStream s = Fs.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                if (s.Length != size) return null; // đã đổi từ lúc quét
                int n;
                if (!full)
                {
                    n = Fill(s, buf, 64 << 10);
                    sha.TransformBlock(buf, 0, n, null, 0);
                    s.Seek(-Math.Min(size, 64 << 10), SeekOrigin.End);
                    n = Fill(s, buf, 64 << 10);
                    sha.TransformBlock(buf, 0, n, null, 0);
                }
                else while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (job.Cancel) return null;
                        sha.TransformBlock(buf, 0, n, null, 0);
                        done += n;
                        long d = done;
                        job.Report(delegate { return new { stage = stage, done = d, total = total, path = path }; });
                    }
                sha.TransformFinalBlock(buf, 0, 0);
                return Convert.ToBase64String(sha.Hash);
            }
        }

        static int Fill(Stream s, byte[] b, int want)
        {
            int got = 0, n;
            while (got < want && (n = s.Read(b, got, want - got)) > 0) got += n;
            return got;
        }
    }

    /// <summary>Đưa file người dùng chọn vào Thùng rác, kiểm tra lại từng cái ngay trước khi làm.</summary>
    public class Remover
    {
        readonly Guard _g;
        readonly ITrash _trash;
        public Remover(Guard g, ITrash t) { _g = g; _trash = t; }

        static string Changed(FileRec f)
        {
            Entry? e = Fs.Stat(f.Path);
            if (e == null) return "Không còn tồn tại";
            if (e.Value.IsDir || e.Value.IsLink || e.Value.Size != f.Size || e.Value.Write != f.Write) return "Đã thay đổi từ lúc quét, hãy quét lại";
            return null;
        }

        public CleanResult Files(ScanIndex ix, ICollection<int> ids, bool dup, Job job)
        {
            CleanResult r = new CleanResult();
            HashSet<int> want = new HashSet<int>(ids);
            List<FileRec> todo = new List<FileRec>();
            if (dup)
            {
                foreach (DupGroup g in ix.Dups ?? new List<DupGroup>())
                {
                    List<FileRec> del = g.Files.Where(f => want.Contains(f.Id)).ToList();
                    if (del.Count == 0) continue;
                    // Luôn phải còn ít nhất một bản nguyên vẹn được giữ lại
                    if (!g.Files.Any(f => !want.Contains(f.Id) && Changed(f) == null))
                    {
                        r.Skipped += del.Count;
                        r.Notes.Add(del[0].Path + ": bỏ qua vì không còn bản nào được giữ lại");
                        continue;
                    }
                    todo.AddRange(del);
                }
            }
            else todo = ix.Files.Where(f => want.Contains(f.Id)).ToList();
            HashSet<int> gone = new HashSet<int>();
            foreach (FileRec f in todo)
            {
                if (job.Cancel) break;
                string path = f.Path;
                string why = Scanner.Lock(f) != null ? "Mục bị khóa" : (_g.WhyNotTrash(path) ?? Changed(f) ?? _trash.Send(path));
                if (why == null)
                {
                    r.Files++; r.Bytes += f.Size; gone.Add(f.Id);
                    for (Node n = f.Dir; n != null; n = n.Parent) { n.Size -= f.Size; n.Files--; }
                    f.Dir.OwnSize -= f.Size; f.Dir.OwnFiles--;
                }
                else { r.Skipped++; r.Notes.Add(path + ": " + why); }
                job.Report(delegate { return new { stage = "trash", files = r.Files, bytes = r.Bytes, path = path }; });
            }
            ix.Files.RemoveAll(delegate(FileRec f) { return gone.Contains(f.Id); });
            if (ix.Dups != null)
            {
                foreach (DupGroup g in ix.Dups) g.Files.RemoveAll(delegate(FileRec f) { return gone.Contains(f.Id); });
                ix.Dups.RemoveAll(delegate(DupGroup g) { return g.Files.Count < 2; });
            }
            return r;
        }

        public CleanResult DevDirs(ScanIndex ix, ICollection<int> ids, Job job)
        {
            CleanResult r = new CleanResult();
            foreach (DevDir d in ix.Dev.Where(x => x.Measured && ids.Contains(x.Id)).ToList())
            {
                if (job.Cancel) break;
                string path = d.Dir.Path;
                job.Report(delegate { return new { stage = "trash", files = r.Files, bytes = r.Bytes, path = path }; });
                string why = _g.WhyNotTrash(path) ?? _trash.Send(path);
                if (why != null) { r.Skipped++; r.Notes.Add(path + ": " + why); continue; }
                r.Files++; r.Bytes += d.Dir.Size;
                Drop(ix, d.Dir);
            }
            return r;
        }

        public CleanResult EmptyDirs(ScanIndex ix, ICollection<string> paths, Job job)
        {
            CleanResult r = new CleanResult();
            foreach (Node n in Scanner.Empty(ix))
            {
                string p = n.Path;
                if (!paths.Contains(p) || job.Cancel) continue;
                string why = _g.WhyNotTrash(p);
                // RemoveDirectory chỉ xóa được thư mục thật sự rỗng, có file mới vào là tự dừng
                if (why == null && !RemoveEmpty(p)) why = "Không còn rỗng hoặc thiếu quyền";
                if (why != null) { r.Skipped++; r.Notes.Add(p + ": " + why); continue; }
                r.Files++;
                Drop(ix, n);
            }
            return r;
        }

        static bool RemoveEmpty(string p)
        {
            List<Entry> l = new List<Entry>();
            if (!Fs.List(p, l)) return false;
            foreach (Entry e in l) if (!e.IsDir || e.IsLink) return false;
            foreach (Entry e in l) if (!RemoveEmpty(Fs.Join(p, e.Name))) return false;
            return Fs.RemoveDir(p);
        }

        static void Drop(ScanIndex ix, Node d)
        {
            for (Node n = d.Parent; n != null; n = n.Parent) { n.Size -= d.Size; n.Files -= d.Files; }
            d.Parent.Kids.Remove(d);
            ix.Dev.RemoveAll(delegate(DevDir x) { return x.Dir == d; });
            ix.Files.RemoveAll(delegate(FileRec f) { for (Node n = f.Dir; n != null; n = n.Parent) if (n == d) return true; return false; });
        }
    }
}
