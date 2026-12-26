// SPDX-License-Identifier: GPL-3.0-or-later
// Chuyển dữ liệu ứng dụng sang ổ khác: chép, đối chiếu, đổi vị trí, giữ bản cũ tới khi người dùng tự xóa.
// Bộ quy tắc nằm ngay trong mã (Rules), không đọc lệnh hay đường dẫn từ file ngoài.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace HoloClean
{
    /// <summary>env: đổi biến môi trường; folder: thư mục Windows; guide: chỉ hướng dẫn; info: chưa có quy tắc.</summary>
    public class MoveRule
    {
        public string Id, Name, Note, Group, Kind, Default, Env, Folder, Sub, Url, After = "";
        public string[] Busy = new string[0], Steps = new string[0], Apps = new string[0];
        public string[] Extra = new string[0]; // thư mục khác cùng loại, chỉ để cộng dung lượng cho mục hướng dẫn
    }

    /// <summary>Một lần chuyển. State: copying, switching, moved (chờ xóa bản cũ), cleaned, undone, failed.</summary>
    public class MoveJob
    {
        public string Rule, From, To, Backup, OldEnv, State, Error = "";
        public long Bytes, Files, Time;
    }

    /// <summary>Nơi Windows ghi vị trí dữ liệu. Tách riêng để kiểm thử không đụng cài đặt thật.</summary>
    public interface IWhere
    {
        string GetEnv(string name); void SetEnv(string name, string value);
        string GetFolder(string id); void SetFolder(string id, string path);
    }

    public class RealWhere : IWhere
    {
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("shell32.dll")] static extern int SHSetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, [MarshalAs(UnmanagedType.LPWStr)] string path);
        public string GetEnv(string name) { return Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User); }
        public void SetEnv(string name, string value) { Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.User); }
        public string GetFolder(string id)
        {
            IntPtr p; int r = SHGetKnownFolderPath(new Guid(id), 0x4000, IntPtr.Zero, out p); // DONT_VERIFY
            try { return r == 0 ? Marshal.PtrToStringUni(p) : null; } finally { Marshal.FreeCoTaskMem(p); }
        }
        public void SetFolder(string id, string path)
        {
            if (SHSetKnownFolderPath(new Guid(id), 0, IntPtr.Zero, path) != 0) throw new UserError("Windows không cho đổi vị trí thư mục này.");
        }
    }

    public class Mover
    {
        public const string Root = "HOLOData", Old = ".holo-cu";
        readonly Places _p; readonly IWhere _w; readonly ITrash _trash; readonly Action _save;
        public readonly List<MoveJob> Jobs;
        public Func<string, bool> Running = Junk.Runs;
        public Mover(Places p, IWhere w, ITrash trash, List<MoveJob> jobs, Action save) { _p = p; _w = w; _trash = trash; Jobs = jobs; _save = save; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CopyFileW(string from, string to, bool failIfExists);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string from, string to, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string path, IntPtr sec);

        static MoveRule Env(string group, string id, string name, string note, string path, string env, string sub, string after, params string[] busy)
        { return new MoveRule { Kind = "env", Group = group, Id = id, Name = name, Note = note, Default = path, Env = env, Sub = sub, After = after, Busy = busy }; }
        static MoveRule Win(string id, string name, string note, string path, string guid)
        { return new MoveRule { Kind = "folder", Group = "other", Id = id, Name = name, Note = note, Default = path, Folder = guid, Sub = @"Personal\" + path.Substring(path.LastIndexOf('\\') + 1) }; }
        static MoveRule Guide(string group, string id, string name, string note, string path, string url, string app, params string[] steps)
        { return new MoveRule { Kind = "guide", Group = group, Id = id, Name = name, Note = note, Default = path, Url = url, Apps = new string[] { app }, Steps = steps }; }

        public List<MoveRule> Rules()
        {
            string L = _p.Local, R = _p.Roaming, U = _p.Profile;
            List<MoveRule> a = new List<MoveRule>();
            const string shell = "Đóng rồi mở lại cửa sổ lệnh và phần mềm lập trình để nhận vị trí mới.";
            a.Add(Env("dev", "npm", "npm", "Gói đã tải", L + @"\npm-cache", "npm_config_cache", @"Developer\npm-cache", shell));
            a.Add(Env("dev", "composer", "Composer", "Gói PHP đã tải", L + @"\Composer", "COMPOSER_CACHE_DIR", @"Developer\composer-cache", shell, "php"));
            a.Add(Env("dev", "pip", "pip", "Gói Python đã tải", L + @"\pip\cache", "PIP_CACHE_DIR", @"Developer\pip-cache", shell));
            a.Add(Env("dev", "gradle", "Gradle", "Thư viện build Android/Java", U + @"\.gradle", "GRADLE_USER_HOME", @"Developer\gradle", shell, "java", "studio64", "idea64"));
            a.Add(Env("dev", "pub", "Dart / Flutter Pub", "Thư viện Flutter đã tải", L + @"\Pub\Cache", "PUB_CACHE", @"Developer\pub-cache", "Mở lại phần mềm lập trình, rồi chạy flutter pub get trong từng dự án.", "dart", "flutter"));
            a.Add(Env("dev", "nuget", "NuGet", "Gói .NET đã tải", U + @"\.nuget\packages", "NUGET_PACKAGES", @"Developer\nuget-packages", shell, "devenv", "MSBuild"));
            a.Add(Env("ai", "ollama", "Ollama", "Model AI đã tải", U + @"\.ollama\models", "OLLAMA_MODELS", @"AI\Ollama", "Mở lại Ollama để nhận vị trí mới.", "ollama", "ollama app"));
            a.Add(Env("ai", "hf", "Hugging Face", "Model AI đã tải", U + @"\.cache\huggingface", "HF_HOME", @"AI\HuggingFace", shell, "python"));
            a.Add(Win("downloads", "Tải xuống", "Thư mục Windows", U + @"\Downloads", "374DE290-123F-4565-9164-39C4925E467B"));
            a.Add(Win("documents", "Tài liệu", "Thư mục Windows", U + @"\Documents", "FDD39AD0-238F-46AF-ADB4-6C85480369C7"));
            a.Add(Win("pictures", "Ảnh", "Thư mục Windows", U + @"\Pictures", "33E28130-4E1E-4676-835A-98395C3BC3BB"));
            a.Add(Win("videos", "Video", "Thư mục Windows", U + @"\Videos", "18989B1D-99B5-455B-841C-AB7C74E4DDFC"));
            a.Add(Win("music", "Nhạc", "Thư mục Windows", U + @"\Music", "4BD8D571-6D19-48D3-BE97-422220080E43"));

            MoveRule z = Guide("chat", "zalo", "Zalo PC", "Tin nhắn, ảnh, video, tệp đã nhận", R + @"\ZaloData", null, "Zalo",
                "Mở Zalo PC, vào Cài đặt.", "Chọn Quản lý dữ liệu.", "Ở mục Vị trí lưu trữ, bấm Thay đổi.", "Chọn thư mục trên ổ khác rồi xác nhận Di chuyển.", "Chờ Zalo chuyển xong, mở vài cuộc trò chuyện cũ để kiểm tra ảnh và tệp.");
            z.Extra = new string[] { L + @"\ZaloPC", R + @"\ZaloPC" }; a.Add(z);
            a.Add(Guide("chat", "onedrive", "Microsoft OneDrive", "Dữ liệu đồng bộ", U + @"\OneDrive", "https://support.microsoft.com/office/change-the-location-of-your-onedrive-folder-f386fb81-1461-40a7-be2c-712676b2c4ae", "Microsoft OneDrive",
                "Mở Cài đặt OneDrive từ biểu tượng đám mây dưới góc phải.", "Ở thẻ Tài khoản, chọn Hủy liên kết PC này.", "Dùng File Explorer chuyển cả thư mục OneDrive sang ổ khác.", "Đăng nhập lại OneDrive, bấm Thay đổi vị trí và chọn thư mục vừa chuyển.", "Khi được hỏi, chọn dùng thư mục này và chờ đồng bộ xong."));
            MoveRule pr = Guide("media", "premiere", "Adobe Premiere Pro", "Media Cache, Peak Files", R + @"\Adobe\Common\Media Cache Files", "https://helpx.adobe.com/premiere/desktop/troubleshooting/media-issues/manage-media-cache.html", "Adobe Premiere",
                "Mở Premiere Pro, vào Edit, Preferences, Media Cache.", "Ở mục Media Cache Files, bấm Browse và chọn thư mục trên ổ khác.", "Làm tương tự với Media Cache Database.", "Bấm OK, mở lại Premiere và thử một dự án cũ.");
            pr.Extra = new string[] { R + @"\Adobe\Common\Peak Files", R + @"\Adobe\Common\Media Cache" }; a.Add(pr);
            MoveRule dk = Guide("dev", "docker", "Docker Desktop", "Images, Containers, Volumes", L + @"\Docker\wsl", "https://docs.docker.com/desktop/settings/windows/", "Docker Desktop",
                "Sao lưu dữ liệu Docker quan trọng.", "Mở Docker Desktop, vào Settings, Resources, Advanced (bản mới: VM resources).", "Ở Disk image location, bấm Browse và chọn ổ khác.", "Bấm Apply & restart và chờ Docker chuyển xong.");
            dk.Extra = new string[] { L + @"\Docker\vm-data" }; a.Add(dk);
            a.Add(Guide("dev", "androidsdk", "Android SDK", "SDK, Platform, Build Tools", L + @"\Android\Sdk", "https://developer.android.com/studio/intro/studio-config", "Android Studio",
                "Đóng Android Studio và máy ảo.", "Chép cả thư mục Sdk sang ổ khác.", "Mở Android Studio, vào Settings, tìm Android SDK, bấm Edit ở SDK Location và chọn thư mục mới.", "Sửa sdk.dir trong file local.properties của từng dự án cũ.", "Build thử một dự án, chạy tốt rồi mới xóa thư mục cũ."));
            a.Add(Guide("dev", "avd", "Máy ảo Android", "Đĩa của các máy ảo (AVD)", U + @"\.android\avd", "https://developer.android.com/tools/variables", "Android Studio",
                "Đóng Android Studio và máy ảo.", "Chép cả thư mục avd sang ổ khác.", "Trong thư mục mới, mở từng file .ini và sửa dòng path= sang vị trí mới.", "Đặt biến môi trường ANDROID_AVD_HOME là thư mục mới.", "Mở lại Android Studio, chạy thử máy ảo rồi mới xóa thư mục cũ."));
            a.Add(new MoveRule { Kind = "info", Group = "media", Id = "capcut", Name = "CapCut", Note = "Bản nháp và cache", Default = L + @"\CapCut\User Data", Apps = new string[] { "CapCut" } });
            a.Add(new MoveRule { Kind = "info", Group = "chat", Id = "telegram", Name = "Telegram", Note = "Tin nhắn và tệp đã tải", Default = R + @"\Telegram Desktop", Apps = new string[] { "Telegram" } });
            return a;
        }

        public MoveRule Rule(string id)
        {
            MoveRule r = Rules().Find(delegate(MoveRule x) { return x.Id == id; });
            if (r == null) throw new UserError("Không tìm thấy mục này, hãy tải lại danh sách.");
            return r;
        }
        public string PathOf(MoveRule r)
        {
            string p = r.Kind == "env" ? _w.GetEnv(r.Env) : r.Kind == "folder" ? _w.GetFolder(r.Folder) : null;
            return (string.IsNullOrEmpty(p) ? r.Default : Environment.ExpandEnvironmentVariables(p)).Replace('/', '\\').TrimEnd('\\');
        }
        public MoveJob JobOf(string rule) { return Jobs.FindLast(delegate(MoveJob j) { return j.Rule == rule && j.State != "undone" && j.State != "failed"; }); }

        /// <summary>Lý do không tự chuyển được; null = được.</summary>
        public string WhyNot(MoveRule r)
        {
            if (r.Kind != "env" && r.Kind != "folder") return "Mục này chỉ có hướng dẫn, app không tự chuyển.";
            string p = PathOf(r); MoveJob j = JobOf(r.Id);
            if (j != null && (j.State == "copying" || j.State == "switching")) return "Lần chuyển trước bị gián đoạn, hãy bấm Khôi phục.";
            if (j != null) return "Mục này đã được chuyển.";
            // Đang nằm ở chỗ khác mặc định thì có thể do công cụ khác quản lý (vd OneDrive giữ thư mục Tài liệu)
            if (!Guard.Same(p, r.Default)) return "Không nằm ở vị trí mặc định nên app không tự chuyển.";
            if (!Fs.IsDir(p)) return "Không còn tồn tại";
            if (Fs.HasLinkInPath(p)) return "Đang là lối tắt thư mục (junction).";
            if (r.Id == "npm" && NpmRc()) return "File .npmrc đã đặt vị trí cache riêng, hãy đổi trong file đó.";
            return null;
        }
        bool NpmRc()
        {
            string f = _p.Profile + @"\.npmrc";
            try { return File.Exists(f) && File.ReadAllLines(f).Any(l => l.Trim().StartsWith("cache", StringComparison.OrdinalIgnoreCase) && l.Contains("=")); }
            catch (IOException) { return true; }
        }

        class Item { public string Rel; public long Size; public DateTime Write; }
        /// <summary>Liệt kê hết thư mục. Gặp lối tắt hoặc file chỉ có trên đám mây thì báo để không chép thiếu.</summary>
        static void Walk(string root, List<string> dirs, List<Item> files, Job job, bool strict)
        {
            Stack<string> st = new Stack<string>(); st.Push("");
            List<Entry> l = new List<Entry>();
            while (st.Count > 0)
            {
                if (job != null && job.Cancel) return;
                string rel = st.Pop();
                if (!Fs.List(rel.Length == 0 ? root : Fs.Join(root, rel), l)) { if (strict) throw new UserError("Có thư mục không đọc được nên chưa chuyển."); continue; }
                foreach (Entry e in l)
                {
                    string r = rel.Length == 0 ? e.Name : rel + "\\" + e.Name;
                    if (e.IsLink || e.IsCloud) { if (strict) throw new UserError(e.IsLink ? "Bên trong có lối tắt thư mục (junction) nên app không tự chuyển." : "Có tệp chỉ nằm trên đám mây nên app không tự chuyển."); continue; }
                    if (e.IsDir) { dirs.Add(r); st.Push(r); }
                    else files.Add(new Item { Rel = r, Size = e.Size, Write = e.Write });
                }
            }
        }
        /// <summary>Dung lượng thật trên đĩa; hardlink chỉ tính một lần.</summary>
        public static long[] Measure(IEnumerable<string> roots, Job job)
        {
            long size = 0, n = 0; HashSet<ulong> seen = new HashSet<ulong>(); List<Entry> l = new List<Entry>();
            foreach (string root in roots)
            {
                if (!Fs.IsDir(root)) continue;
                Stack<string> st = new Stack<string>(); st.Push(root);
                while (st.Count > 0 && !job.Cancel)
                {
                    string p = st.Pop(); if (!Fs.List(p, l)) continue;
                    foreach (Entry e in l)
                        if (e.IsLink) continue; else if (e.IsDir) st.Push(Fs.Join(p, e.Name)); else { n++; if (e.Id == 0 || seen.Add(e.Id)) size += e.Alloc; }
                }
            }
            return new long[] { size, n };
        }

        public static string TargetIn(string drive, MoveRule r)
        {
            string t = drive.TrimEnd('\\') + "\\" + Root + "\\" + r.Sub, x = t;
            for (int i = 2; Fs.Exists(x); i++) x = t + "-" + i; // không bao giờ ghi vào thư mục đã có sẵn
            return x;
        }

        public MoveJob Move(string id, string drive, Job job)
        {
            MoveRule r = Rule(id); string why = WhyNot(r); if (why != null) throw new UserError(why);
            foreach (string b in r.Busy) if (Running(b)) throw new UserError("Hãy đóng hết phần mềm đang dùng dữ liệu này rồi thử lại.");
            string from = PathOf(r), to = TargetIn(drive, r);
            if (string.Equals(drive.Substring(0, 1), from.Substring(0, 1), StringComparison.OrdinalIgnoreCase)) throw new UserError("Hãy chọn ổ khác với ổ đang chứa dữ liệu.");
            return Run(r, from, to, new DriveInfo(drive.Substring(0, 1)).AvailableFreeSpace, job);
        }

        public MoveJob Run(MoveRule r, string from, string to, long free, Job job)
        {
            List<string> dirs = new List<string>(); List<Item> files = new List<Item>();
            Walk(from, dirs, files, job, true); if (job.Cancel) return null;
            long total = files.Sum(f => f.Size), done = 0, n = 0;
            if (free < total + total / 20 + (1L << 30)) throw new UserError("Ổ đích không đủ chỗ trống.");
            MoveJob j = new MoveJob { Rule = r.Id, From = from, To = to, Backup = r.Kind == "env" ? from + Old : from, OldEnv = r.Kind == "env" ? _w.GetEnv(r.Env) : null, State = "copying", Bytes = total, Files = files.Count, Time = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds };
            if (r.Kind == "env" && Fs.Exists(j.Backup)) throw new UserError("Còn bản cũ của lần chuyển trước, hãy xử lý thư mục đó trước.");
            Jobs.Add(j); _save();
            try
            {
                Action<string, string> tell = delegate(string stage, string at) { job.Report(delegate { return new { stage = stage, files = n, bytes = done, count = files.Count, total = total, path = at }; }); };
                MakeDirs(to); foreach (string d in dirs) MakeDir(Fs.Join(to, d));
                foreach (Item f in files)
                {
                    job.Rest(); if (job.Cancel) throw new OperationCanceledException();
                    string a = Fs.Join(from, f.Rel), b = Fs.Join(to, f.Rel);
                    tell("copy", f.Rel);
                    long[] keep = r.Kind == "folder" ? Fs.Times(a) : null; // giữ lần mở cuối cho màn Tệp lâu không dùng
                    if (!CopyFileW(Fs.Long(a), Fs.Long(b), true)) throw new UserError(Marshal.GetLastWin32Error() == 112 ? "Ổ đích không đủ chỗ trống." : "Có tệp đang được dùng nên không chép được. Hãy đóng ứng dụng liên quan rồi thử lại.");
                    Fs.KeepAccess(a, keep);
                    done += f.Size; n++;
                }
                // Đối chiếu: nguồn không đổi trong lúc chép, bản sao đủ số tệp và đúng dung lượng; thư mục cá nhân thì so cả nội dung
                n = 0; done = 0; Same(from, files, job); Same(to, files, job);
                if (r.Kind == "folder")
                    foreach (Item f in files)
                    {
                        job.Rest(); if (job.Cancel) throw new OperationCanceledException();
                        tell("verify", f.Rel);
                        string a = Fs.Join(from, f.Rel), b = Fs.Join(to, f.Rel); long[] t = Fs.Times(a);
                        bool ok = Hash(a) == Hash(b); Fs.KeepAccess(a, t); Fs.KeepAccess(b, t);
                        if (!ok) throw new UserError("Bản sao không khớp bản gốc nên đã dừng. Dữ liệu cũ vẫn nguyên.");
                        done += f.Size; n++;
                    }
                if (job.Cancel) throw new OperationCanceledException();
                // Từ đây không cho hủy: đổi vị trí rất nhanh, hỏng ở đâu thì trả lại ngay
                j.State = "switching"; _save(); Switch(r, j);
                j.State = "moved"; _save();
                return j;
            }
            catch (Exception e)
            {
                Recover(j); j.Error = e is UserError ? e.Message : e is OperationCanceledException ? "" : "Lỗi khi chép dữ liệu."; _save();
                if (e is OperationCanceledException) return null;
                if (e is UserError) throw;
                throw new UserError("Không chuyển được, dữ liệu cũ vẫn nguyên.");
            }
        }

        void Switch(MoveRule r, MoveJob j)
        {
            if (r.Kind == "folder") { _w.SetFolder(r.Folder, j.To); if (!Guard.Same(_w.GetFolder(r.Folder) ?? "", j.To)) throw new UserError("Windows không cho đổi vị trí thư mục này."); return; }
            // Đổi tên được nghĩa là không còn chương trình nào đang giữ thư mục
            if (!MoveFileExW(Fs.Long(j.From), Fs.Long(j.Backup), 0)) throw new UserError("Thư mục đang được dùng nên chưa đổi được. Hãy đóng ứng dụng liên quan rồi thử lại.");
            _w.SetEnv(r.Env, j.To); if (!Guard.Same(_w.GetEnv(r.Env) ?? "", j.To)) throw new UserError("Windows không lưu được vị trí mới.");
        }

        /// <summary>Đưa về trạng thái trước khi chuyển. Dùng khi lỗi, khi hủy và khi app bị tắt giữa chừng.</summary>
        public void Recover(MoveJob j)
        {
            if (j.State != "copying" && j.State != "switching") return;
            MoveRule r = Rule(j.Rule);
            if (j.State == "switching" && !Back(r, j)) throw new UserError("Chưa trả lại được thư mục cũ vì đang được dùng. Hãy đóng ứng dụng liên quan rồi thử lại.");
            if (Fs.IsDir(j.From) && Ours(j.To, r)) Wipe(j.To); // bản gốc còn nguyên thì mới bỏ bản sao dở
            j.State = "failed"; _save();
        }
        bool Back(MoveRule r, MoveJob j)
        {
            if (r.Kind == "folder") { if (Guard.Same(_w.GetFolder(r.Folder) ?? "", j.To)) _w.SetFolder(r.Folder, j.From); return true; }
            if (Fs.IsDir(j.Backup) && !Fs.Exists(j.From) && !MoveFileExW(Fs.Long(j.Backup), Fs.Long(j.From), 0)) return false;
            if (Guard.Same(_w.GetEnv(r.Env) ?? "", j.To)) _w.SetEnv(r.Env, string.IsNullOrEmpty(j.OldEnv) ? null : j.OldEnv);
            return Fs.IsDir(j.From);
        }

        /// <summary>Quay lại vị trí cũ. Bản trên ổ mới để nguyên vì có thể đã có dữ liệu mới.</summary>
        public void Undo(string id)
        {
            MoveJob j = JobOf(id); if (j == null || j.State != "moved") throw new UserError("Mục này không còn bản cũ để quay lại.");
            MoveRule r = Rule(id);
            foreach (string b in r.Busy) if (Running(b)) throw new UserError("Hãy đóng hết phần mềm đang dùng dữ liệu này rồi thử lại.");
            if (!Fs.IsDir(j.Backup)) throw new UserError("Mục này không còn bản cũ để quay lại.");
            if (r.Kind == "env" && Fs.Exists(j.From)) throw new UserError("Vị trí cũ đã có thư mục mới, hãy kiểm tra thư mục đó trước.");
            if (!Back(r, j)) throw new UserError("Chưa trả lại được thư mục cũ vì đang được dùng. Hãy đóng ứng dụng liên quan rồi thử lại.");
            j.State = "undone"; _save();
        }

        /// <summary>Xóa bản cũ sau khi người dùng đã kiểm tra. Cache xóa hẳn, thư mục cá nhân vào Thùng rác.</summary>
        public CleanResult CleanOld(string id, Job job)
        {
            MoveJob j = JobOf(id); if (j == null || j.State != "moved") throw new UserError("Không có bản cũ nào để xóa.");
            MoveRule r = Rule(id);
            // Đường dẫn trong file lưu có thể bị sửa: tính lại từ quy tắc, không tin file
            if (!Guard.Same(j.From, r.Default) || !Guard.Same(j.Backup, r.Kind == "env" ? r.Default + Old : r.Default) || !Guard.Under(j.Backup, _p.Profile) || Fs.HasLinkInPath(j.Backup)) throw new UserError("Thư mục cũ không đúng vị trí nên không xóa.");
            if (!Guard.Same(PathOf(r), j.To) || !Fs.IsDir(j.To)) throw new UserError("Không thấy dữ liệu ở vị trí mới nên không xóa bản cũ.");
            List<string> dirs = new List<string>(); List<Item> files = new List<Item>();
            Walk(j.Backup, dirs, files, job, true); if (job.Cancel) return new CleanResult();
            if (files.Count != j.Files || files.Sum(f => f.Size) != j.Bytes) throw new UserError("Thư mục cũ đã có tệp mới hoặc thay đổi nên không xóa. Hãy mở ra kiểm tra.");
            CleanResult c = new CleanResult { Bytes = j.Bytes, Files = j.Files };
            if (r.Kind == "env") { if (!Wipe(j.Backup)) throw new UserError("Còn tệp đang được dùng nên chưa xóa hết bản cũ."); }
            else { string why = _trash.Send(j.Backup); if (why != null) throw new UserError(why); }
            j.State = "cleaned"; _save();
            return c;
        }

        static bool Ours(string to, MoveRule r)
        {
            int i = to.IndexOf("\\" + Root + "\\", StringComparison.OrdinalIgnoreCase);
            return i >= 2 && to.IndexOf("..", StringComparison.Ordinal) < 0 && r.Sub != null && to.Substring(i + Root.Length + 2).StartsWith(r.Sub, StringComparison.OrdinalIgnoreCase) && !Fs.HasLinkInPath(to);
        }
        static bool Wipe(string root)
        {
            if (!Fs.IsDir(root)) return true;
            List<string> dirs = new List<string>(); List<Item> files = new List<Item>(); bool ok = true;
            Walk(root, dirs, files, null, false);
            foreach (Item f in files) ok &= Fs.DeleteFile(Fs.Join(root, f.Rel));
            foreach (string d in dirs.OrderByDescending(x => x.Length)) Fs.RemoveDir(Fs.Join(root, d));
            return Fs.RemoveDir(root) && ok;
        }
        static void Same(string root, List<Item> want, Job job)
        {
            List<string> d = new List<string>(); List<Item> now = new List<Item>(); Walk(root, d, now, job, true);
            if (job.Cancel) throw new OperationCanceledException();
            Dictionary<string, Item> m = now.ToDictionary(x => x.Rel, StringComparer.OrdinalIgnoreCase); Item o;
            if (now.Count != want.Count || want.Any(w => !m.TryGetValue(w.Rel, out o) || o.Size != w.Size || Math.Abs((o.Write - w.Write).TotalSeconds) > 2)) throw new UserError("Dữ liệu thay đổi trong lúc chép. Hãy đóng ứng dụng liên quan rồi thử lại.");
        }
        static string Hash(string p) { using (SHA256 h = SHA256.Create()) using (FileStream f = Fs.OpenRead(p)) return Convert.ToBase64String(h.ComputeHash(f)); }
        static void MakeDirs(string p) { if (p.Length <= 3 || Fs.IsDir(p)) return; MakeDirs(Path.GetDirectoryName(p)); MakeDir(p); }
        static void MakeDir(string p) { if (!CreateDirectoryW(Fs.Long(p), IntPtr.Zero) && !Fs.IsDir(p)) throw new UserError("Không tạo được thư mục trên ổ đích."); }
    }
}
