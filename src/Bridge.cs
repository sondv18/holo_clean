// SPDX-License-Identifier: GPL-3.0-or-later
// Cầu nối giao diện <-> lõi. Giao diện chỉ gửi mã mục (id) do lõi cấp; lõi tự tra ra đường dẫn và kiểm tra lại.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace HoloClean
{
    public class Settings
    {
        public string Name = "", Lang = "vi", Mode = "system", Accent = "blue";
        public int OldMonths = 6, LargeMb = 100, DupMb = 1, MoveGb = 1, TempHours = 72, Accepted = 0, KeepScan = 1, AutoScan = 1, UpdateCheck = 1;
        public List<string> Excluded = new List<string>(), SkipDrives = new List<string>();
    }

    public static class Store
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CleanHoloAI");
        static readonly object Gate = new object();
        public static string P(string f) { Directory.CreateDirectory(Dir); return Path.Combine(Dir, f); }

        public static T Load<T>(string f) where T : class, new()
        {
            try { if (File.Exists(P(f))) return Json().Deserialize<T>(File.ReadAllText(P(f), Encoding.UTF8)) ?? new T(); }
            catch (Exception) { }
            return new T();
        }
        public static void Save(string f, object o)
        {
            lock (Gate)
            {
                string tmp = P(f) + ".tmp";
                File.WriteAllText(tmp, Json().Serialize(o), Encoding.UTF8);
                if (File.Exists(P(f))) File.Replace(tmp, P(f), null); else File.Move(tmp, P(f));
            }
        }
        public static void SaveBytes(string f, Action<Stream> write)
        {
            lock (Gate)
            {
                string tmp = P(f) + ".tmp";
                using (FileStream s = File.Create(tmp)) write(s);
                if (File.Exists(P(f))) File.Replace(tmp, P(f), null); else File.Move(tmp, P(f));
            }
        }
        public static void Delete(params string[] names) { lock (Gate) foreach (string n in names) File.Delete(P(n)); }
        public static JavaScriptSerializer Json() { JavaScriptSerializer j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; return j; }
        public static void Log(object o) { lock (Gate) File.AppendAllText(P("history.jsonl"), Json().Serialize(o) + "\n", Encoding.UTF8); }
        public static List<object> History()
        {
            List<object> l = new List<object>();
            lock (Gate) if (File.Exists(P("history.jsonl")))
                    foreach (string s in File.ReadAllLines(P("history.jsonl"), Encoding.UTF8).Reverse().Take(200))
                        try { l.Add(Json().DeserializeObject(s)); } catch (ArgumentException) { }
            return l;
        }
        public static void ClearHistory() { lock (Gate) File.Delete(P("history.jsonl")); }
    }

    public class Bridge
    {
        const int TermsVersion = 1;
        const int MaxRows = 2000;
        readonly MainForm _form;
        readonly Action<string> _post;
        readonly Places _places = Places.Real();
        readonly Guard _guard;
        readonly Junk _junk;
        readonly ShellTrash _trash = new ShellTrash();
        readonly object _ixGate = new object();
        Settings _set;
        ScanIndex _ix;
        Mover _mover;
        List<AppItem> _apps;
        HashCache _hash;
        Release _ready;
        /// <summary>Bộ cài đã tải và kiểm tra, sẽ được mở sau khi cửa sổ đóng hẳn.</summary>
        public static string SetupFile, SetupSha;
        static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        static string UpdateDir { get { return Path.Combine(Store.Dir, "updates"); } }
        static bool CanInstall { get { return Updater.Installed(AppDomain.CurrentDomain.BaseDirectory); } }
        public class LastCheck { public long Time; public string Latest = ""; }
        // Hai làn việc chạy song song được: "index" (quét, đo, tìm trùng, đưa vào Thùng rác) và "junk" (rác, cache)
        readonly Dictionary<string, Job> _jobs = new Dictionary<string, Job>();
        volatile string _deleting;
        public bool Deleting { get { return _deleting != null; } }

        public Bridge(MainForm form, Action<string> post)
        {
            _form = form; _post = post;
            _set = Store.Load<Settings>("settings.json");
            Normalize(_set);
            _guard = new Guard(_places);
            _junk = new Junk(_places, _guard);
            _trash.Owner = form.Handle;
            List<MoveJob> moves = Store.Load<List<MoveJob>>("moves.json");
            _mover = new Mover(_places, new RealWhere(), _trash, moves, delegate { Store.Save("moves.json", moves); });
            LoadInstallDirs();
            Updater.CleanUp(UpdateDir);
            Apply();
        }

        void LoadInstallDirs()
        {
            _apps = Apps.List();
            List<string> l = new List<string>();
            foreach (AppItem a in _apps)
            {
                string d = a.Location.Replace('/', '\\');
                // Có trình cài đặt ghi bừa "D:\" hay thư mục người dùng: bỏ qua để khỏi khóa nhầm cả ổ
                if (d.Length < 4 || d[1] != ':' || Guard.In(_places.Profile, d)) continue;
                l.Add(d);
            }
            _places.InstallDirs = l;
        }

        static void Normalize(Settings s)
        {
            s.OldMonths = Math.Max(1, Math.Min(120, s.OldMonths));
            s.LargeMb = Math.Max(10, Math.Min(100000, s.LargeMb));
            s.DupMb = Math.Max(1, Math.Min(10000, s.DupMb));
            s.MoveGb = Math.Max(0, Math.Min(1000, s.MoveGb));
            s.TempHours = Math.Max(24, Math.Min(8760, s.TempHours));
            if (s.Excluded == null) s.Excluded = new List<string>();
            s.SkipDrives = (s.SkipDrives ?? new List<string>()).Where(d => d != null && d.Length == 3 && d.EndsWith(@":\")).Distinct().ToList();
            if (s.Lang != "en") s.Lang = "vi";
            s.Name = (s.Name ?? "").Trim();
            if (s.Name.Length > 40) s.Name = s.Name.Substring(0, 40);
        }
        void Apply() { _guard.Excluded = new List<string>(_set.Excluded); _junk.TempHours = _set.TempHours; }

        static long Ms(DateTime t) { return t == DateTime.MinValue ? 0 : (long)(t - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }

        void Post(object o)
        {
            string s = Store.Json().Serialize(o);
            try { if (!_form.IsDisposed) _form.BeginInvoke((MethodInvoker)delegate { _post(s); }); }
            catch (InvalidOperationException) { }
        }

        /// <summary>Dừng việc của một làn; để trống là dừng tất cả.</summary>
        public void CancelJob(string slot = "")
        {
            lock (_jobs) foreach (KeyValuePair<string, Job> p in _jobs) if (slot.Length == 0 || slot == p.Key) p.Value.Cancel = true;
        }

        void PauseJob(string slot, bool on) { lock (_jobs) { Job j; if (_jobs.TryGetValue(slot, out j)) j.Paused = on; } }

        public void Handle(string json)
        {
            Dictionary<string, object> m = Store.Json().DeserializeObject(json) as Dictionary<string, object>;
            if (m == null || !m.ContainsKey("method")) return;
            string method = Convert.ToString(m["method"]);
            object id = m.ContainsKey("id") ? m["id"] : null;
            Dictionary<string, object> a = (m.ContainsKey("args") ? m["args"] as Dictionary<string, object> : null) ?? new Dictionary<string, object>();
            if (method == "window") { _form.WindowCommand(Str(a, "cmd")); return; }
            if (method == "cancel") { CancelJob(Str(a, "slot")); return; }
            if (method == "pause") { PauseJob(Str(a, "slot"), Str(a, "on") == "True"); return; }
            Thread t = new Thread(delegate() // STA vì lệnh Thùng rác của Windows cần
            {
                try { Post(new { id = id, ok = true, data = Run(method, a) }); }
                catch (UserError e) { Post(new { id = id, ok = false, error = e.Message }); }
                catch (Exception e) { Post(new { id = id, ok = false, error = "Có lỗi: " + e.Message }); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        static string Str(Dictionary<string, object> a, string k) { return a.ContainsKey(k) ? Convert.ToString(a[k]) : ""; }
        static List<string> Strs(Dictionary<string, object> a, string k)
        {
            IEnumerable e = a.ContainsKey(k) ? a[k] as IEnumerable : null;
            return e == null ? new List<string>() : e.Cast<object>().Select(x => Convert.ToString(x)).ToList();
        }
        static HashSet<int> Ints(Dictionary<string, object> a, string k) { return new HashSet<int>(Strs(a, k).Select(int.Parse)); }

        T Exclusive<T>(string slot, bool deleting, Func<Job, T> work)
        {
            if (deleting && _set.Accepted < TermsVersion) throw new UserError("Hãy đồng ý điều khoản sử dụng trước khi dọn.");
            Job j = new Job();
            j.Progress = delegate(object o) { Post(new { ev = "progress", slot = slot, data = o }); };
            lock (_jobs)
            {
                if (_jobs.ContainsKey(slot) || (deleting && _deleting != null)) throw new UserError("Đang có việc khác chạy, hãy chờ xong hoặc bấm Dừng.");
                _jobs[slot] = j;
                if (deleting) _deleting = slot;
            }
            try { return work(j); }
            finally { lock (_jobs) { _jobs.Remove(slot); if (deleting) _deleting = null; } }
        }

        ScanIndex Ix() { if (_ix == null) throw new UserError("Chưa quét ổ đĩa."); return _ix; }
        /// <summary>Chỉ mục vừa quét trong phiên này. Kết quả nạp từ lần trước không được dùng để xóa.</summary>
        ScanIndex Fresh()
        {
            if (Ix().Stale) throw new UserError("Đây là kết quả lần trước, hãy quét lại xong rồi mới xóa.");
            return _ix;
        }

        void Keep()
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    MemoryStream m = new MemoryStream();
                    object s;
                    lock (_ixGate)
                    {
                        if (_set.KeepScan == 0 || _ix == null || _ix.Stale) return;
                        s = Summary();
                        IndexFile.Save(_ix, m);
                    }
                    Store.Save("summary.json", s);
                    Store.SaveBytes("scan.bin", delegate(Stream f) { m.WriteTo(f); });
                    if (_set.KeepScan == 0) Forget(); // vừa tắt trong lúc đang ghi
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            });
            t.IsBackground = true;
            t.Start();
        }
        static void Forget() { Store.Delete("scan.bin", "hashes.bin", "summary.json"); }
        HashCache Hashes()
        {
            if (_hash != null) return _hash;
            try { if (_set.KeepScan != 0 && File.Exists(Store.P("hashes.bin"))) using (FileStream f = File.OpenRead(Store.P("hashes.bin"))) return _hash = HashCache.Load(f); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return _hash = new HashCache();
        }

        object Run(string method, Dictionary<string, object> a)
        {
            switch (method)
            {
                case "init":
                    return new { version = Version, user = Environment.UserName, settings = _set, terms = TermsVersion, drives = Drives(), summary = _ix != null ? Summary() : LastSummary() };
                case "drives": return Drives();
                case "updateCheck":
                    {
                        // Tự hỏi nhiều nhất mỗi ngày một lần, và chỉ sau khi người dùng đã đồng ý điều khoản
                        bool force = Str(a, "force") == "True";
                        LastCheck last = Store.Load<LastCheck>("update.json");
                        if (!force && (_set.UpdateCheck == 0 || _set.Accepted < TermsVersion)) return null;
                        long now = Ms(DateTime.UtcNow);
                        if (force || now - last.Time > 86400000L || last.Time > now)
                        {
                            try { last.Latest = Updater.Latest().Version; }
                            catch (UserError) { if (force) throw; return null; } // mất mạng thì im lặng, lần mở sau hỏi lại
                            last.Time = now;
                            Store.Save("update.json", last);
                        }
                        return new { latest = last.Latest, newer = Updater.Newer(last.Latest, Version), canInstall = CanInstall };
                    }
                case "updateStart":
                    return Exclusive<object>("update", false, delegate(Job j)
                    {
                        if (!CanInstall) throw new UserError("Bản đang chạy không tự cập nhật được. Hãy tải bộ cài từ trang phát hành.");
                        Release r = Updater.Latest();
                        if (!r.HasSetup || !Updater.Newer(r.Version, Version)) throw new UserError("Chưa có bộ cài mới để cập nhật.");
                        _ready = Updater.Download(r, UpdateDir, j) == null ? null : r;
                        return _ready != null;
                    });
                case "updateInstall":
                    if (_ready == null) throw new UserError("Bản mới chưa tải xong.");
                    lock (_jobs) if (_deleting != null) throw new UserError("Đang dọn dở, hãy chờ xong rồi mới cập nhật.");
                    SetupSha = _ready.Sha256; SetupFile = Path.Combine(UpdateDir, _ready.Name);
                    _form.BeginInvoke((MethodInvoker)delegate { _form.Close(); });
                    return true;
                case "accept": _set.Accepted = TermsVersion; Store.Save("settings.json", _set); return true;
                case "save": return Save(a);
                case "pickFolder": return PickFolder();
                case "junkScan": return Exclusive<object>("junk", false, delegate(Job j) { return Cats(_junk.Scan(j)); });
                case "junkClean":
                    return Exclusive<object>("junk", true, delegate(Job j) { return Done("junk", string.Join(", ", Strs(a, "ids")), _junk.Clean(Strs(a, "ids"), j)); });
                case "loadIndex":
                    {
                        if (_set.KeepScan == 0 || !File.Exists(Store.P("scan.bin"))) return null;
                        ScanIndex old;
                        using (FileStream f = File.OpenRead(Store.P("scan.bin"))) old = IndexFile.Load(f);
                        lock (_ixGate) { if (_ix == null) _ix = old; return _ix == null ? null : Summary(); }
                    }
                case "forget": Forget(); _hash = null; return true;
                case "scan":
                    return Exclusive<object>("index", false, delegate(Job j)
                    {
                        LoadInstallDirs();
                        List<string> roots = FixedDrives().Select(d => d.Name).Where(d => !_set.SkipDrives.Contains(d)).ToList();
                        if (roots.Count == 0) throw new UserError("Chưa chọn ổ nào để quét, hãy vào Cài đặt.");
                        Scanner sc = new Scanner(_guard); sc.LargeMin = _set.LargeMb * 1048576L; sc.OldMonths = _set.OldMonths;
                        ScanIndex x = sc.Scan(roots, j);
                        if (x == null) return null;
                        object s;
                        lock (_ixGate) { _ix = x; s = Summary(); }
                        Keep();
                        return s;
                    });
                case "dupScan":
                    return Exclusive<object>("index", false, delegate(Job j)
                    {
                        // Mở một file lớn có thể bị phần mềm diệt virus giữ lại lâu. Việc này chỉ đọc nên khi bấm Dừng
                        // thì trả lời ngay, luồng đọc tự kết thúc sau.
                        ScanIndex x = Fresh();
                        HashCache cache = Hashes();
                        List<DupGroup> d = null;
                        Exception err = null;
                        Thread w = new Thread(delegate() { 
                            try { d = Scanner.Duplicates(x, _set.DupMb * 1048576L, j, cache); } catch (Exception e) { err = e; }
                            // Lưu cả khi bấm Dừng giữa chừng, lần sau tìm tiếp chứ không đọc lại từ đầu
                            try { cache.Prune(x); if (_set.KeepScan != 0) Store.SaveBytes("hashes.bin", cache.Save); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                        });
                        w.IsBackground = true;
                        w.Start();
                        while (!w.Join(100)) if (j.Cancel) return null;
                        if (err != null) throw err;
                        if (d == null) return null;
                        lock (_ixGate) _ix.Dups = d;
                        Keep();
                        return true;
                    });
                case "devMeasure":
                    return Exclusive<object>("index", false, delegate(Job j)
                    {
                        Scanner.MeasureGenerated(Fresh(), j, _ixGate);
                        Keep();
                        lock (_ixGate) return Summary();
                    });
                case "folder": lock (_ixGate) return Folder(Str(a, "path"));
                case "list": lock (_ixGate) return ListOf(Str(a, "kind"));
                case "preview":
                    {
                        // Chỉ nhận mã của tệp đã quét và không bị khóa, không nhận đường dẫn từ giao diện
                        int pid = int.Parse(Str(a, "id"));
                        string at;
                        lock (_ixGate)
                        {
                            FileRec f = Ix().Files.FirstOrDefault(x => x.Id == pid);
                            if (f == null || Scanner.Lock(f) != null) return null;
                            at = f.Path;
                        }
                        MediaInfo m = Media.Read(at, Str(a, "big") == "True" ? 420 : 120);
                        return new { img = m.Img, w = m.W, h = m.H, kbps = m.Kbps, secs = m.Secs };
                    }
                case "play":
                    {
                        // Chỉ mở ảnh, video, nhạc đã quét bằng phần mềm mặc định; không mở loại khác vì có thể là chương trình
                        int pid = int.Parse(Str(a, "id"));
                        string at;
                        lock (_ixGate)
                        {
                            FileRec f = Ix().Files.FirstOrDefault(x => x.Id == pid);
                            if (f == null || Scanner.Lock(f) != null || !Media.CanPlay(f.Name)) throw new UserError("Không mở được tệp này.");
                            at = f.Path;
                        }
                        if (!Fs.Exists(at)) throw new UserError("Không còn tồn tại");
                        try { using (Process.Start(new ProcessStartInfo(at) { UseShellExecute = true })) { } }
                        catch (System.ComponentModel.Win32Exception) { throw new UserError("Không mở được tệp này."); }
                        return true;
                    }
                case "trash":
                    return Exclusive<object>("index", true, delegate(Job j)
                    {
                        string kind = Str(a, "kind");
                        lock (_ixGate)
                        {
                            Remover r = new Remover(_guard, _trash);
                            CleanResult c = kind == "dev" ? r.DevDirs(Fresh(), Ints(a, "ids"), j)
                                : kind == "empty" ? r.EmptyDirs(Fresh(), new HashSet<string>(Strs(a, "ids")), j)
                                : r.Files(Fresh(), Ints(a, "ids"), kind == "dup", j);
                            Keep();
                            return Done(kind, "", c);
                        }
                    });
                case "apps": LoadInstallDirs(); return _apps.Select(x => new { id = x.Id, name = x.Name, publisher = x.Publisher, version = x.Version, date = x.Date, guess = x.DateGuess, size = x.Size, system = x.System, keep = x.NoRemove, folder = x.Folder, url = Web(x.Url), used = x.Used == DateTime.MinValue ? 0 : Ms(x.Used) }).ToList();
                case "appIcons": return _apps.Select(x => new { id = x.Id, img = Apps.IconOf(x) }).Where(x => x.img != null).ToList();
                case "appHome":
                    {
                        AppItem w = AppOf(a);
                        if (Web(w.Url).Length == 0) throw new UserError("Ứng dụng này không khai báo trang chủ.");
                        try { using (Process.Start(new ProcessStartInfo(Web(w.Url)) { UseShellExecute = true })) { } }
                        catch (System.ComponentModel.Win32Exception) { throw new UserError("Không mở được trình duyệt."); }
                        return true;
                    }
                case "uninstall":
                    AppItem app = AppOf(a);
                    if (app.System || app.NoRemove) throw new UserError("Mục này được bảo vệ. Nếu chắc chắn, hãy gỡ trong Cài đặt Windows.");
                    try { Apps.Uninstall(app); } catch (System.ComponentModel.Win32Exception) { throw new UserError("Đã hủy hoặc không mở được trình gỡ cài đặt."); }
                    return true;
                case "startup":
                    {
                        List<StartItem> sl = new Startup().List(); Startup.Describe(sl); LoadInstallDirs();
                        Dictionary<string, string> mine = Store.Load<Dictionary<string, string>>("startup-added.json");
                        return sl.Select(s => { AppItem o = OwnerOf(s.Exe); return new { id = s.Id, name = s.Name, command = s.Command, admin = s.Admin, on = s.Enabled, exe = s.Exe, publisher = s.Publisher, about = s.About, kind = s.Kind, advice = s.Advice, gone = s.Gone, mem = s.Memory,
                            icon = s.Gone || s.Exe.Length == 0 ? null : Media.Icon(s.Exe, 0), mine = s.Scope == "user" && mine.ContainsKey(s.Name) && mine[s.Name] == s.Command,
                            app = o == null || Web(o.Url).Length == 0 ? null : new { id = o.Id, name = o.Name, url = Web(o.Url) } }; }).ToList();
                    }
                case "moveList": LoadInstallDirs(); return MoveList();
                case "moveSize":
                    {
                        MoveRule mr = _mover.Rule(Str(a, "id")); List<string> at = new List<string> { _mover.PathOf(mr) }; at.AddRange(mr.Extra);
                        long[] m = Mover.Measure(at.Distinct(StringComparer.OrdinalIgnoreCase), new Job());
                        return new { size = m[0], files = m[1] };
                    }
                case "moveRun":
                    {
                        string to = Str(a, "drive"), src = _mover.PathOf(_mover.Rule(Str(a, "id")));
                        if (!FixedDrives().Any(d => d.Name == to) || to == Path.GetPathRoot(src)) throw new UserError("Hãy chọn ổ khác với ổ đang chứa dữ liệu.");
                        return Exclusive<object>("move", true, delegate(Job j) { MoveJob done = _mover.Move(Str(a, "id"), to, j); return done == null ? null : new { bytes = done.Bytes, files = done.Files, to = done.To }; });
                    }
                case "moveUndo": return Exclusive<object>("move", true, delegate(Job j) { _mover.Undo(Str(a, "id")); return true; });
                case "moveRecover": return Exclusive<object>("move", true, delegate(Job j) { MoveJob bad = _mover.JobOf(Str(a, "id")); if (bad != null) _mover.Recover(bad); return true; });
                case "moveClean": return Exclusive<object>("move", true, delegate(Job j) { return Done("move", Str(a, "id"), _mover.CleanOld(Str(a, "id"), j)); });
                case "moveOpen":
                    {
                        MoveRule mr = _mover.Rule(Str(a, "id")); string file = Str(a, "help") == "True" ? mr.Url : LaunchOf(mr);
                        if (string.IsNullOrEmpty(file)) throw new UserError("Không tìm thấy ứng dụng, hãy tự mở từ menu Start.");
                        try { using (Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })) { } }
                        catch (System.ComponentModel.Win32Exception) { throw new UserError("Không mở được, hãy tự mở từ menu Start."); }
                        return true;
                    }
                case "startupAdd": return AddStartup();
                case "startupRemove":
                    {
                        string sn = Str(a, "name"); Dictionary<string, string> mine = Store.Load<Dictionary<string, string>>("startup-added.json");
                        if (!mine.ContainsKey(sn)) throw new UserError("Chỉ bỏ được mục do HOLO Clean thêm.");
                        new Startup().Remove(sn, mine[sn]); mine.Remove(sn); Store.Save("startup-added.json", mine);
                        return true;
                    }
                case "startupSet": new Startup().Set(Str(a, "id"), Str(a, "on") == "True"); return true;
                case "history": return Store.History();
                case "historyClear": Store.ClearHistory(); return true;
                case "open": Open(Str(a, "path")); return true;
                case "tool": Tool(Str(a, "name")); return true;
            }
            throw new UserError("Lệnh không hợp lệ");
        }

        AppItem AppFor(MoveRule r) { return _apps.Find(x => r.Apps.Any(n => x.Name.StartsWith(n, StringComparison.OrdinalIgnoreCase)) && !x.Publisher.StartsWith("Google\\Chrome")); }
        string LaunchOf(MoveRule r)
        {
            AppItem x = AppFor(r); if (x == null) return null;
            int n; string exe = Apps.IconPath(x.Icon, out n);
            return exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Apps.IsRemover(exe) && File.Exists(exe) ? exe : null;
        }
        object MoveList()
        {
            List<object> l = new List<object>();
            foreach (MoveRule r in _mover.Rules())
            {
                string path = _mover.PathOf(r); MoveJob j = _mover.JobOf(r.Id);
                if (r.Kind != "env" && r.Kind != "folder") foreach (string e in r.Extra) if (!Fs.IsDir(path) && Fs.IsDir(e)) path = e;
                if (j == null && !Fs.IsDir(path)) continue;
                AppItem x = r.Apps.Length > 0 ? AppFor(r) : null;
                l.Add(new { id = r.Id, name = r.Name, note = r.Note, group = r.Group, kind = r.Kind, path = path, why = j == null && (r.Kind == "env" || r.Kind == "folder") ? _mover.WhyNot(r) : null, steps = r.Steps, busy = r.Busy, after = r.After, help = r.Url != null, launch = LaunchOf(r) != null,
                    icon = x == null ? null : Apps.IconOf(x), sub = r.Sub == null ? "" : Mover.Root + "\\" + r.Sub, state = j == null ? "" : j.State, from = j == null ? "" : j.From, to = j == null ? "" : j.To, backup = j == null ? "" : j.Backup, bytes = j == null ? 0 : j.Bytes, time = j == null ? 0 : j.Time });
            }
            return l;
        }
        /// <summary>Có kho mã hoặc file khóa phiên bản thì mới chắc là dự án, không phải ruột của phần mềm đã cài (vd pgAdmin).</summary>
        static bool Sure(DevDir d)
        {
            if (d.Kind != "node_modules" && d.Kind != ".next" && d.Kind != ".nuxt") return true;
            string p = d.Project.Path;
            foreach (string f in new string[] { "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lockb", "bun.lock", ".git" }) if (Fs.Exists(Fs.Join(p, f))) return true;
            return false;
        }
        object AddStartup()
        {
            string pick = null;
            _form.Invoke((MethodInvoker)delegate
            {
                using (OpenFileDialog d = new OpenFileDialog()) { d.Filter = "EXE (*.exe)|*.exe"; if (d.ShowDialog(_form) == DialogResult.OK) pick = d.FileName; }
            });
            if (pick == null) return "";
            string name = new Startup().Add(pick);
            Dictionary<string, string> mine = Store.Load<Dictionary<string, string>>("startup-added.json");
            mine[name] = "\"" + pick + "\""; Store.Save("startup-added.json", mine);
            return "user|" + name;
        }
        /// <summary>Ứng dụng đã cài chứa tệp này, để lấy trang web nhà phát hành.</summary>
        AppItem OwnerOf(string exe)
        {
            AppItem best = null;
            foreach (AppItem x in _apps)
                if (x.Folder.Length > 0 && exe.StartsWith(x.Folder + "\\", StringComparison.OrdinalIgnoreCase) && (best == null || x.Folder.Length > best.Folder.Length)) best = x;
            return best;
        }
        AppItem AppOf(Dictionary<string, object> a)
        {
            AppItem app = _apps.Find(delegate(AppItem x) { return x.Id == int.Parse(Str(a, "id")) && x.Name == Str(a, "name"); });
            if (app == null) throw new UserError("Không tìm thấy ứng dụng, hãy tải lại danh sách.");
            return app;
        }
        /// <summary>Chỉ nhận địa chỉ http/https, vì đây là chữ do trình cài đặt tự ghi.</summary>
        static string Web(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http") && u.Host.Contains(".") ? u.AbsoluteUri : "";
        }
        static IEnumerable<DriveInfo> FixedDrives() { return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady); }
        static object Drives()
        {
            string sys = Path.GetPathRoot(Environment.SystemDirectory);
            return FixedDrives().Select(d => new { name = d.Name, label = d.VolumeLabel, total = d.TotalSize, free = d.TotalFreeSpace, system = d.Name == sys }).ToList();
        }

        static object Cats(List<JunkCat> l)
        {
            return l.Select(c => new { id = c.Id, group = c.Group, name = c.Name, note = c.Note, on = c.Default, size = c.Size, files = c.Files, busy = c.BusyWith, path = c.Roots.FirstOrDefault() }).ToList();
        }

        object Done(string kind, string what, CleanResult c)
        {
            if (c.Files > 0) Store.Log(new { time = Ms(DateTime.UtcNow), kind = kind, what = what, bytes = c.Bytes, files = c.Files, skipped = c.Skipped });
            return new { bytes = c.Bytes, files = c.Files, skipped = c.Skipped, notes = c.Notes.Take(200).ToList() };
        }

        static object LastSummary()
        {
            string f = Store.P("summary.json");
            try { return File.Exists(f) ? Store.Json().DeserializeObject(File.ReadAllText(f, Encoding.UTF8)) : null; } catch (Exception) { return null; }
        }

        object Summary()
        {
            ScanIndex x = _ix;
            List<Node> top = new List<Node>();
            Node me = x.Find(_places.Profile);
            foreach (Node r in x.Roots)
                foreach (Node k in r.Kids ?? new List<Node>())
                    if ((k.Area & Area.System) == 0 && !Guard.Under(_places.Profile, k.Path)) top.Add(k);
            if (me != null && me.Kids != null) top.AddRange(me.Kids);
            List<FileRec> large = Scanner.Large(x, _set.LargeMb * 1048576L).Where(f => Scanner.Lock(f) == null).ToList();
            List<FileRec> old = Scanner.Old(x, _set.OldMonths, 10 << 20);
            return new
            {
                time = Ms(x.Time), seconds = x.Seconds, files = x.TotalFiles, live = true, stale = x.Stale,
                top = top.OrderByDescending(n => n.Size).Take(6).Select(n => new { path = n.Path, size = n.Size }).ToList(),
                dup = x.Dups == null ? -1L : x.Dups.Sum(g => g.Size * (g.Files.Count - 1)),
                large = large.Sum(f => f.Disk), largeCount = large.Count, old = old.Sum(f => f.Disk), oldCount = old.Count,
                dev = x.Dev.Sum(d => d.Dir.Size), devPending = x.Dev.Count(d => !d.Measured)
            };
        }

        object Folder(string path)
        {
            ScanIndex x = Ix();
            HashSet<Node> wait = new HashSet<Node>(); // thư mục còn phần chưa đo bên trong: không được hiện như đã đủ
            foreach (DevDir d in x.Dev) if (!d.Measured) for (Node k = d.Dir; k != null && wait.Add(k); k = k.Parent) { }
            if (path.Length == 0)
                return new { path = "", size = x.Roots.Sum(r => r.Size), kids = x.Roots.Select(r => Row(r, wait)).ToList(), files = new object[0], gaps = x.Roots.Select(r => Gap(x, r, wait)).Where(g => g != null).ToList() };
            Node n = x.Find(path);
            if (n == null) throw new UserError("Không tìm thấy thư mục, hãy quét lại.");
            List<Entry> l = new List<Entry>();
            Fs.List(n.Path, l);
            return new
            {
                path = n.Path, size = n.Size, unread = n.Unread, generated = (n.Area & Area.Generated) != 0,
                kids = (n.Kids ?? new List<Node>()).Take(300).Select(k => Row(k, wait)).ToList(), pending = wait.Contains(n), gaps = new object[] { n.Parent == null ? Gap(x, n, wait) : null }.Where(g => g != null).ToList(),
                files = l.Where(e => !e.IsDir && !e.IsLink).OrderByDescending(e => e.Alloc).Take(100).Select(e => new { name = e.Name, size = e.Alloc }).ToList()
            };
        }
        /// <summary>Phần Windows báo đã dùng mà không đo được: thư mục không có quyền đọc, điểm khôi phục, dữ liệu của hệ thống tập tin.</summary>
        static object Gap(ScanIndex x, Node r, HashSet<Node> wait)
        {
            if (x.Stale || wait.Contains(r)) return null;
            try
            {
                DriveInfo d = new DriveInfo(r.Name);
                long gap = d.TotalSize - d.TotalFreeSpace - r.Size;
                return gap < 512L << 20 ? null : new { name = r.Name, size = gap };
            }
            catch (IOException) { return null; }
        }
        static object Row(Node k, HashSet<Node> wait) { return new { pending = wait.Contains(k), name = k.Name, path = k.Path, size = k.Size, files = k.Files, kids = k.Kids != null, unread = k.Unread }; }

        object ListOf(string kind)
        {
            ScanIndex x = Ix();
            if (kind == "large" || kind == "old")
            {
                List<FileRec> l = kind == "large" ? Scanner.Large(x, _set.LargeMb * 1048576L) : Scanner.Old(x, _set.OldMonths, 10 << 20);
                List<FileRec> open = l.Where(f => Scanner.Lock(f) == null && !f.Linked).ToList();
                return new { total = l.Count, bytes = l.Sum(f => f.Disk), open = open.Count, free = open.Sum(f => f.Disk), scanned = x.Roots.Sum(r => r.Size),
                    drives = l.GroupBy(f => Path.GetPathRoot(f.Path).ToUpperInvariant()).Select(g => new { name = g.Key, size = g.Sum(f => f.Disk) }).OrderBy(g => g.name).ToList(),
                    kinds = l.GroupBy(f => Media.Kind(f.Name)).Select(g => new { kind = g.Key, count = g.Count(), size = g.Sum(f => f.Disk) }).OrderByDescending(g => g.size).ToList(),
                    rows = l.Take(MaxRows).Select(f => new { kind = Media.Kind(f.Name), id = f.Id, path = f.Path, size = f.Disk, linked = f.Linked, time = Ms(kind == "old" ? f.Used : f.Write), locked = Scanner.Lock(f), project = (f.Dir.Area & Area.Project) != 0 }).ToList() };
            }
            if (kind == "dup")
            {
                if (x.Dups == null) return null;
                return new { total = x.Dups.Count, bytes = x.Dups.Sum(g => g.Size * (g.Files.Count - 1)), files = x.Dups.Sum(g => g.Files.Count), keep = x.Dups.Sum(g => g.Size), rows = x.Dups.Take(MaxRows).Select(g => new { id = g.Id, size = g.Size, kind = Media.Kind(g.Files[g.Files.Count - 1].Name), files = g.Files.Select(f => new { id = f.Id, path = f.Path, time = Ms(f.Write) }).ToList() }).ToList() };
            }
            if (kind == "dev")
                return new { total = x.Dev.Count, bytes = x.Dev.Sum(d => d.Dir.Size), rows = x.Dev.OrderByDescending(d => d.Dir.Size).Take(MaxRows).Select(d => new { id = d.Id, path = d.Dir.Path, kind = d.Kind, size = d.Dir.Size, time = Ms(d.Project.Newest), restore = d.Restore, sure = Sure(d), project = d.Project.Path, psize = d.Project.Size, files = d.Dir.Files, measured = d.Measured, shared = d.Shared }).ToList() };
            if (kind == "empty")
            {
                List<Node> l = Scanner.Empty(x);
                return new { total = l.Count, bytes = 0L, rows = l.Take(MaxRows).Select(n => new { id = n.Path, path = n.Path, size = 0L }).ToList() };
            }
            throw new UserError("Lệnh không hợp lệ");
        }

        object Save(Dictionary<string, object> a)
        {
            JavaScriptSerializer j = Store.Json();
            Settings s = j.Deserialize<Settings>(j.Serialize(a["settings"]));
            Normalize(s);
            s.Accepted = _set.Accepted;                 // hai mục này không nhận thẳng từ giao diện
            s.Excluded = _set.Excluded.Where(x => s.Excluded.Contains(x)).ToList();
            bool off = s.KeepScan == 0 && _set.KeepScan != 0, on = s.KeepScan != 0 && _set.KeepScan == 0;
            _set = s; Apply(); Store.Save("settings.json", s);
            if (off) Forget();
            if (on) Keep();
            return s;
        }

        object PickFolder()
        {
            string pick = null;
            _form.Invoke((MethodInvoker)delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog()) if (d.ShowDialog(_form) == DialogResult.OK) pick = d.SelectedPath;
            });
            if (pick != null && !_set.Excluded.Contains(pick)) { _set.Excluded.Add(pick); Apply(); Store.Save("settings.json", _set); }
            return _set;
        }

        static void Open(string path)
        {
            if (path.IndexOf('"') >= 0 || path.Length < 3 || path[1] != ':' || !Fs.Exists(path)) throw new UserError("Không còn tồn tại");
            using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), path.Length <= 3 ? path : "/select,\"" + path + "\"")) { }
        }

        static void Tool(string name)
        {
            string target;
            switch (name)
            {
                case "cleanmgr": target = "cleanmgr.exe"; break;
                case "storage": target = "ms-settings:storagesense"; break;
                case "apps": target = "ms-settings:appsfeatures"; break;
                case "taskmgr": target = "taskmgr.exe"; break;
                case "bin": target = "shell:RecycleBinFolder"; break;
                case "data": target = Store.Dir; break;
                case "release": target = Updater.Page; break;
                case "source": target = "https://github.com/sondv18/holo_clean"; break;
                default: throw new UserError("Lệnh không hợp lệ");
            }
            try { using (Process.Start(target)) { } }
            catch (System.ComponentModel.Win32Exception) { throw new UserError("Không mở được công cụ này."); }
        }
    }
}
