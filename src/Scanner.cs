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
        public int No;                 // số thứ tự khi lưu xuống file
        public bool Unread, HasLink;
        public string Path { get { return Parent == null ? Name : Fs.Join(Parent.Path, Name); } }
    }

    public class FileRec
    {
        public int Id;
        public Node Dir;
        public string Name;
        public long Size, Disk;        // Disk: phần thật sự chiếm trên đĩa; 0 nếu là tên thứ hai của một file đã tính
        public ulong Fid;
        public long Change;
        public bool Linked;            // còn tên khác trỏ vào cùng file: xóa một tên không giải phóng gì
        public DateTime Write, Used;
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
        public bool Stale;             // nạp lại từ lần trước: chỉ để xem
        public Dictionary<Node, Seen> Seen = new Dictionary<Node, Seen>();
        public Dictionary<Node, Disk> Disks = new Dictionary<Node, Disk>();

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

        /// <summary>Tiến độ của một ổ. Left về 0 là quét xong ổ đó.</summary>
        public class DriveScan { public Node Root; public Disk Disk; public Seen Seen; public long Files, Bytes; public int Left; public volatile string Path = ""; }
        /// <summary>Đếm dần trong lúc quét, cùng điều kiện với danh sách cuối. Riêng thư mục rỗng là số tạm: chưa gộp các thư mục rỗng lồng nhau.</summary>
        public class LiveCount { public long Large, LargeBytes, Old, OldBytes, Empty, Dev; }
        public readonly LiveCount Live = new LiveCount();
        public long LargeMin = 100 << 20, OldMin = 10 << 20;
        public int OldMonths = 6;
        DateTime _oldLimit;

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
            _oldLimit = DateTime.UtcNow.AddMonths(-OldMonths);
            Dictionary<Node, DriveScan> drives = new Dictionary<Node, DriveScan>(); // chỉ thêm trước khi các luồng chạy
            List<DriveScan> order = new List<DriveScan>();
            Func<string, object> state = delegate(string at)
            {
                return new
                {
                    stage = "scan", files = Interlocked.Read(ref files), bytes = Interlocked.Read(ref bytes), path = at,
                    drives = order.Select(d => new { name = d.Root.Name, kind = !d.Disk.Known ? "" : d.Disk.Hdd ? "HDD" : "SSD", files = Interlocked.Read(ref d.Files), path = d.Path, done = Volatile.Read(ref d.Left) == 0 }).ToList(),
                    large = Interlocked.Read(ref Live.Large), largeBytes = Interlocked.Read(ref Live.LargeBytes), old = Interlocked.Read(ref Live.Old), oldBytes = Interlocked.Read(ref Live.OldBytes),
                    empty = Interlocked.Read(ref Live.Empty), dev = Interlocked.Read(ref Live.Dev)
                };
            };
            List<Thread> ts = new List<Thread>();
            Dictionary<string, Pool> pools = new Dictionary<string, Pool>();
            foreach (string r in roots)
            {
                Node n = new Node(); n.Name = r;
                if (_g.IsExcluded(r)) n.Area = Area.Excluded;
                ix.Roots.Add(n);
                Disk disk = Disk.Of(r);
                ix.Disks[n] = disk;
                ix.Seen[n] = new Seen(disk.Ntfs);
                DriveScan ds = new DriveScan(); ds.Root = n; ds.Disk = disk; ds.Seen = ix.Seen[n]; ds.Left = 1;
                drives[n] = ds; order.Add(ds);
                // Mỗi ổ cứng VẬT LÝ một hàng đợi: ổ cơ chậm không cản SSD, và C, D chung một ổ cứng thì không giành nhau đầu đọc
                Pool pool;
                if (pools.TryGetValue(disk.Key, out pool)) { pool.Push(n); continue; }
                pools[disk.Key] = pool = new Pool();
                pool.Push(n);
                for (int i = 0; i < Workers(disk); i++)
                    ts.Add(new Thread(delegate()
                    {
                        List<Entry> l = new List<Entry>();
                        List<FileRec> mine = new List<FileRec>();
                        List<DevDir> dev = new List<DevDir>();
                        pool.Run(job, delegate(Node k)
                        {
                            DriveScan at = drives[Root(k)];
                            string path = k.Path;
                            try
                            {
                                if (!Fs.List(path, l)) { k.Unread = true; Interlocked.Increment(ref unread); }
                                Visit(k, path, l, mine, dev, pool, at);
                                if (l.Count == 0 && !k.Unread && k.Parent != null && k.Area == Area.None) Interlocked.Increment(ref Live.Empty);
                                Interlocked.Add(ref files, k.OwnFiles); Interlocked.Add(ref at.Files, k.OwnFiles);
                                Interlocked.Add(ref bytes, k.OwnSize); Interlocked.Add(ref at.Bytes, k.OwnSize);
                                at.Path = path;
                            }
                            finally { Interlocked.Decrement(ref at.Left); }
                            job.Report(delegate { return state(path); });
                        });
                        lock (ix) { ix.Files.AddRange(mine); ix.Dev.AddRange(dev); }
                    }));
            }
            Start(ts);
            if (job.Cancel) return null;
            foreach (IGrouping<string, FileRec> g in ix.Files.Where(f => f.Fid != 0).GroupBy(f => Root(f.Dir).Name + f.Fid))
                if (g.Skip(1).Any()) foreach (FileRec f in g) f.Linked = true;
            foreach (Node r in ix.Roots) Sum(r);
            int id = 1;
            foreach (FileRec f in ix.Files) f.Id = id++;
            foreach (DevDir d in ix.Dev) d.Id = id++;
            ix.TotalFiles = files; ix.TotalBytes = bytes; ix.Unread = unread;
            ix.Time = DateTime.UtcNow;
            ix.Seconds = (ix.Time - t0).TotalSeconds;
            return ix;
        }

        public static int SsdWorkers = 8, HddWorkers = 4;
        static int Workers(Disk d) { return Math.Max(2, Math.Min(d.Hdd ? HddWorkers : SsdWorkers, Environment.ProcessorCount - 1)); }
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
                    if (job.Paused) { job.Rest(); continue; }
                    Node n;
                    if (!_work.TryPop(out n)) { sw.SpinOnce(); continue; }
                    try { visit(n); }
                    catch (Exception) { n.Unread = true; }
                    finally { Interlocked.Decrement(ref _pending); }
                }
            }
        }

        /// <summary>Đo node_modules, vendor, build... (rất nhiều file nhỏ nên tách khỏi lần quét chính). Dừng giữa chừng thì lần sau đo tiếp.
        /// Chỉ giữ khóa gate lúc cộng kết quả, nên giao diện vẫn xem được trong khi đo.</summary>
        public static bool MeasureGenerated(ScanIndex ix, Job job, object gate)
        {
            long files = 0, bytes = 0;
            List<Thread> ts = new List<Thread>();
            foreach (IGrouping<string, DevDir> g in ix.Dev.Where(d => !d.Measured).GroupBy(d => ix.Disks[Root(d.Dir)].Key))
            {
                ConcurrentQueue<DevDir> q = new ConcurrentQueue<DevDir>(g);
                for (int i = 0; i < Workers(ix.Disks[Root(g.First().Dir)]); i++)
                    ts.Add(new Thread(delegate()
                    {
                        DevDir d;
                        List<Entry> l = new List<Entry>();
                        while (!job.Cancel && q.TryDequeue(out d))
                        {
                            long size = 0, count = 0;
                            Seen seen = ix.Seen[Root(d.Dir)];
                            List<ulong> claimed = new List<ulong>();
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
                                    else
                                    {
                                        n++;
                                        if (seen.Add(e.Id)) { own += e.Alloc; claimed.Add(e.Id); }
                                    }
                                }
                                size += own; count += n;
                                Interlocked.Add(ref files, n); Interlocked.Add(ref bytes, own);
                                job.Report(delegate { return new { stage = "scan", files = Interlocked.Read(ref files), bytes = Interlocked.Read(ref bytes), path = p }; });
                            }
                            // Bỏ dở thì trả lại các file đã nhận, để lần sau đo lại không bị thiếu
                            if (job.Cancel) { foreach (ulong id in claimed) seen.Remove(id); return; }
                            lock (gate)
                            {
                                d.Measured = true;
                                for (Node k = d.Dir; k != null; k = k.Parent) { k.Size += size; k.Files += count; }
                            }
                        }
                    }));
            }
            Start(ts);
            lock (gate) foreach (Node r in ix.Roots) Resort(r);
            return !job.Cancel;
        }
        static Node Root(Node n) { while (n.Parent != null) n = n.Parent; return n; }
        static void Resort(Node n)
        {
            if (n.Kids == null) return;
            n.Kids.Sort(delegate(Node a, Node b) { return b.Size.CompareTo(a.Size); });
            foreach (Node k in n.Kids) Resort(k);
        }

        void Visit(Node n, string path, List<Entry> l, List<FileRec> mine, List<DevDir> dev, Pool pool, DriveScan at)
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
            bool web = _g.IsWebRoot(path);
            foreach (Entry e in l)
            {
                if (e.IsLink) { n.HasLink = true; continue; }
                if (!e.IsDir)
                {
                    n.OwnFiles++;
                    // Hardlink: chỉ tính ở tên gặp trước. Tổng luôn đúng, còn phần chia giữa hai thư mục có thể đổi theo lần quét
                    long disk = at.Seen.Add(e.Id) ? e.Alloc : 0;
                    n.OwnSize += disk;
                    if (e.Write > n.Newest) n.Newest = e.Write;
                    if (e.Size >= MinFile && !e.IsCloud)
                    {
                        FileRec f = new FileRec();
                        f.Dir = n; f.Name = e.Name; f.Size = e.Size; f.Disk = disk; f.Fid = e.Id; f.Change = e.Change; f.Write = e.Write;
                        f.Used = e.Access > e.Newest ? e.Access : e.Newest;
                        mine.Add(f);
                        if (IsLarge(f, LargeMin)) { Interlocked.Increment(ref Live.Large); Interlocked.Add(ref Live.LargeBytes, disk); }
                        if (IsOld(f, _oldLimit, OldMin)) { Interlocked.Increment(ref Live.Old); Interlocked.Add(ref Live.OldBytes, disk); }
                    }
                    continue;
                }
                Node k = new Node();
                k.Name = e.Name; k.Parent = n; k.Area = n.Area;
                if (web) k.Area &= ~Area.App; // không thừa hưởng khóa của XAMPP; các dòng dưới vẫn xét lại từng mục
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
                            dev.Add(d); Interlocked.Increment(ref Live.Dev);
                            break;
                        }
                if (n.Kids == null) n.Kids = new List<Node>();
                n.Kids.Add(k);
                if ((k.Area & Area.Generated) == 0) { Interlocked.Increment(ref at.Left); pool.Push(k); } // phần tự sinh đo sau, khi người dùng cần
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

        static bool IsLarge(FileRec f, long min) { return f.Disk >= min && (f.Dir.Area & (Area.Excluded | Area.Generated)) == 0; }
        static bool IsOld(FileRec f, DateTime limit, long min) { return f.Dir.Area == Area.None && f.Disk >= min && f.Used < limit && Lock(f) == null; }
        public static List<FileRec> Large(ScanIndex ix, long min)
        {
            return ix.Files.Where(f => IsLarge(f, min))
                .OrderByDescending(f => f.Disk).ToList();
        }

        public static List<FileRec> Old(ScanIndex ix, int months, long min)
        {
            DateTime limit = DateTime.UtcNow.AddMonths(-months);
            return ix.Files.Where(f => IsOld(f, limit, min))
                .OrderByDescending(f => f.Disk).ToList();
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
        public static List<DupGroup> Duplicates(ScanIndex ix, long min, Job job, HashCache cache)
        {
            List<List<FileRec>> bySize = ix.Files
                .Where(f => f.Dir.Area == Area.None && f.Size >= min && Lock(f) == null)
                .GroupBy(f => f.Size).Where(g => g.Skip(1).Any())
                .OrderByDescending(g => g.Key)
                .Select(g => { HashSet<string> ids = new HashSet<string>(); return g.Where(f => f.Fid == 0 || ids.Add(Root(f.Dir).Name + f.Fid)).ToList(); })
                .Where(g => g.Count > 1).ToList();
            long total = bySize.Sum(g => Math.Min(g[0].Size, 128 << 10) * g.Count), done = 0;
            List<List<FileRec>> second = new List<List<FileRec>>();
            foreach (List<FileRec> g in bySize)
                foreach (List<FileRec> s in Split(g, false, cache, job, ref done, total, "dup1"))
                    second.Add(s);
            total = second.Sum(g => g[0].Size * g.Count); done = 0;
            List<DupGroup> r = new List<DupGroup>();
            foreach (List<FileRec> g in second)
                foreach (List<FileRec> s in Split(g, true, cache, job, ref done, total, "dup2"))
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

        static List<List<FileRec>> Split(List<FileRec> g, bool full, HashCache cache, Job job, ref long done, long total, string stage)
        {
            Dictionary<string, List<FileRec>> m = new Dictionary<string, List<FileRec>>();
            foreach (FileRec f in g)
            {
                if (job.Cancel) return new List<List<FileRec>>();
                string h = null;
                long before = done;
                string at = f.Path;
                job.Report(delegate { return new { stage = stage, done = before, total = total, path = at }; });
                try
                {
                    h = cache.Get(f, full);
                    // Bản ghi trong thư mục có thể cũ hơn file thật (hardlink), nên hỏi thẳng file trước khi tin mã đã nhớ
                    if (h != null && full && Fs.ChangeTime(at) != f.Change) h = null;
                    if (h == null)
                    {
                        long change;
                        h = Hash(at, f.Size, full, job, ref done, total, stage, cache, out change);
                        if (h != null && change == f.Change) cache.Put(f, full, h);
                    }
                }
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

        static string Hash(string path, long size, bool full, Job job, ref long done, long total, string stage, HashCache cache, out long change)
        {
            long[] t = Fs.Times(path);
            try { return Read(path, size, full, job, ref done, total, stage, cache, out change); }
            finally { Fs.KeepAccess(path, t); }
        }
        static string Read(string path, long size, bool full, Job job, ref long done, long total, string stage, HashCache cache, out long change)
        {
            change = 0;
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
                Interlocked.Add(ref cache.BytesRead, full ? size : Math.Min(size, 128 << 10));
                change = Fs.ChangeTime(s.SafeFileHandle);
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

        /// <summary>Kết quả nạp từ lần trước có thể đã lỗi thời: không bao giờ xóa dựa vào nó.</summary>
        static void NeedFresh(ScanIndex ix) { if (ix.Stale) throw new UserError("Đây là kết quả lần trước, hãy quét lại xong rồi mới xóa."); }

        static string Changed(FileRec f)
        {
            Entry? e = Fs.Stat(f.Path);
            if (e == null) return "Không còn tồn tại";
            if (e.Value.IsDir || e.Value.IsLink || e.Value.Size != f.Size || e.Value.Write != f.Write) return "Đã thay đổi từ lúc quét, hãy quét lại";
            return null;
        }

        public CleanResult Files(ScanIndex ix, ICollection<int> ids, bool dup, Job job)
        {
            NeedFresh(ix);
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
                    long freed = f.Linked ? 0 : f.Disk;
                    r.Files++; r.Bytes += freed; gone.Add(f.Id);
                    for (Node n = f.Dir; n != null; n = n.Parent) { n.Size -= freed; n.Files--; }
                    f.Dir.OwnSize -= freed; f.Dir.OwnFiles--;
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
            NeedFresh(ix);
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
            NeedFresh(ix);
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
