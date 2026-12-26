// SPDX-License-Identifier: GPL-3.0-or-later
// Hàng rào an toàn: mọi thao tác xóa đều phải qua đây. Sửa file này thì phải chạy lại toàn bộ tests.
using System;
using System.Collections.Generic;
using System.IO;

namespace HoloClean
{
    /// <summary>Các thư mục gốc của máy. Tách riêng để kiểm thử bằng thư mục giả.</summary>
    public class Places
    {
        public string Profile, Local, Roaming, Temp, Windows, ProgramFiles, ProgramFilesX86, ProgramData;
        public List<string> Known = new List<string>();      // Desktop, Documents... không được xóa chính nó
        public List<string> InstallDirs = new List<string>(); // nơi cài ứng dụng, lấy từ registry

        public static Places Real()
        {
            Places p = new Places();
            p.Profile = Get(Environment.SpecialFolder.UserProfile);
            p.Local = Get(Environment.SpecialFolder.LocalApplicationData);
            p.Roaming = Get(Environment.SpecialFolder.ApplicationData);
            p.Temp = Expand(Path.GetTempPath());
            p.Windows = Get(Environment.SpecialFolder.Windows);
            p.ProgramFiles = Get(Environment.SpecialFolder.ProgramFiles);
            p.ProgramFilesX86 = Get(Environment.SpecialFolder.ProgramFilesX86);
            p.ProgramData = Get(Environment.SpecialFolder.CommonApplicationData);
            foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] {
                Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
                Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Startup,
                Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.Favorites })
            {
                string s = Get(f);
                if (s.Length > 0) p.Known.Add(s);
            }
            p.Known.Add(Path.Combine(p.Profile, "Downloads"));
            return p;
        }

        static string Get(Environment.SpecialFolder f) { return Environment.GetFolderPath(f).TrimEnd('\\'); }
        // Đổi tên ngắn 8.3 (C:\Users\ABCDEF~1) thành tên đầy đủ
        static string Expand(string p) { return Path.GetFullPath(p).TrimEnd('\\'); }
    }

    public class Guard
    {
        readonly Places _p;
        public List<string> Excluded = new List<string>(); // thư mục người dùng chọn loại trừ

        public Guard(Places p) { _p = p; }

        public static bool Under(string path, string root)
        {
            if (string.IsNullOrEmpty(root)) return false;
            root = root.TrimEnd('\\');
            return path.Length > root.Length && path[root.Length] == '\\'
                && path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        public static bool Same(string a, string b)
        {
            return !string.IsNullOrEmpty(b) && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        public static bool In(string path, string root) { return Same(path, root) || Under(path, root); }

        static bool Clean(string path)
        {
            // Phải là đường dẫn tuyệt đối dạng X:\..., đã chuẩn hóa, không chứa .. hay ký tự đại diện
            if (string.IsNullOrEmpty(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\') return false;
            if (path.IndexOfAny(new char[] { '*', '?', '"', '<', '>', '|', '/', '\0' }) >= 0) return false;
            if (path.IndexOf(':', 2) >= 0) return false;
            foreach (string s in path.Substring(3).Split('\\'))
                if (s.Length == 0 || s == "." || s == ".." || s.EndsWith(" ") || s.EndsWith(".")) return false;
            return true;
        }

        public bool IsExcluded(string path)
        {
            foreach (string x in Excluded) if (In(path, x)) return true;
            return false;
        }

        /// <summary>Vùng của Windows và của ứng dụng đã cài: chỉ xem dung lượng, không cho xóa.</summary>
        public bool IsSystemArea(string path)
        {
            foreach (string s in new string[] { _p.Windows, _p.ProgramFiles, _p.ProgramFilesX86, _p.ProgramData })
                if (In(path, s)) return true;
            if (path.Length > 3)
            {
                string first = path.Substring(3).Split('\\')[0].ToLowerInvariant();
                switch (first)
                {
                    case "$recycle.bin": case "system volume information": case "recovery": case "boot": case "efi":
                    case "$windows.~bt": case "$windows.~ws": case "$winreagent": case "$sysreset": case "windows.old":
                    case "windowsapps": case "wpsystem": case "config.msi": case "msocache": case "documents and settings":
                    case "pagefile.sys": case "hiberfil.sys": case "swapfile.sys": case "bootmgr":
                        return true;
                }
            }
            return false;
        }

        /// <summary>Thư mục web của XAMPP: nằm trong vùng ứng dụng nhưng các mục con là dự án của người dùng. Tương tự với thư mục cá nhân đã chuyển sang HOLOData.</summary>
        public bool IsWebRoot(string path)
        {
            foreach (string s in _p.InstallDirs) if (Same(path, s + @"\htdocs")) return true;
            string[] h = path.TrimEnd('\\').Split('\\');
            return h.Length == 4 && Moved(h) && h[2].Equals("Personal", StringComparison.OrdinalIgnoreCase);
        }

        static bool Moved(string[] h) { return h.Length > 1 && h[1].Equals("HOLOData", StringComparison.OrdinalIgnoreCase); }

        public bool IsAppArea(string path)
        {
            // Dữ liệu ứng dụng đã chuyển sang ổ khác: khóa như lúc còn trong AppData. Riêng nội dung thư mục cá nhân vẫn là của người dùng
            string[] h = path.TrimEnd('\\').Split('\\');
            if (Moved(h) && !(h.Length > 4 && h[2].Equals("Personal", StringComparison.OrdinalIgnoreCase))) return true;
            if (In(path, _p.Local) || In(path, _p.Roaming) || In(path, Path.Combine(_p.Profile, "AppData"))) return true;
            // htdocs nằm trong thư mục cài XAMPP nhưng là dự án của người dùng
            foreach (string s in _p.InstallDirs) if (In(path, s) && !Under(path, s + @"\htdocs")) return true;
            // Thư mục ẩn của công cụ ngay ở gốc ổ đĩa (D:\.pnpm-store...)
            if (path.Length > 3 && path[3] == '.') return true;
            // Dữ liệu ứng dụng để ngoài AppData (Zalo cho chọn ổ khác, thư viện game...)
            foreach (string s in path.Substring(Math.Min(3, path.Length)).Split('\\')) if (AppFolders.Contains(s)) return true;
            // .android, .gradle, .ssh...: thư mục ẩn của công cụ ngay dưới hồ sơ người dùng
            if (Under(path, _p.Profile) && path[_p.Profile.Length + 1] == '.') return true;
            // Hồ sơ của người dùng khác trên cùng máy
            string users = Path.GetDirectoryName(_p.Profile);
            if (Under(path, users) && !In(path, _p.Profile)) return true;
            return false;
        }

        static readonly HashSet<string> AppFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".pnpm-store", ".git", ".svn", ".hg", // xóa một file bên trong là hỏng cả kho mã
            "Zalo Data", "ZaloData", "ZaloPC", "WeChat Files", "xwechat_files", "steamapps", "Epic Games", "Riot Games",
            "XboxGames", "iCloudDrive", "MobileSync", "DockerDesktopWSL", "Virtual Machines" };

        /// <summary>File đánh dấu thư mục dữ liệu của PostgreSQL, MySQL, MongoDB, Redis.</summary>
        public static bool IsDatabaseMarker(string name)
        {
            return name == "PG_VERSION" || name == "ibdata1" || name == "WiredTiger" || name == "mongod.lock" || name == "dump.rdb";
        }

        static readonly HashSet<string> LockedExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".sys", ".dll", ".ibd", ".mdf", ".ldf", ".ndf", ".myd", ".myi", ".frm", ".fdb", ".pst", ".ost",
            ".vhd", ".vhdx", ".vmdk", ".vdi", ".qcow2", ".avhdx" };

        /// <summary>Cơ sở dữ liệu, ổ đĩa ảo, hộp thư: xóa là mất dữ liệu lớn nên khóa lại.</summary>
        public static bool IsLockedFile(string name)
        {
            string n = name.ToLowerInvariant();
            return LockedExt.Contains(Ext(name)) || n.StartsWith("ibdata") || n.StartsWith("ib_logfile");
        }

        public static string Ext(string name)
        {
            int i = name.LastIndexOf('.');
            return i < 0 ? "" : name.Substring(i);
        }

        /// <summary>Lý do KHÔNG được đưa file/thư mục của người dùng vào Thùng rác; null = được phép.</summary>
        public string WhyNotTrash(string path)
        {
            if (!Clean(path)) return "Đường dẫn không hợp lệ";
            if (IsExcluded(path)) return "Nằm trong thư mục bạn đã loại trừ";
            if (IsSystemArea(path)) return "Thuộc Windows hoặc chương trình đã cài";
            if (IsAppArea(path)) return "Dữ liệu do ứng dụng quản lý";
            List<string> must = new List<string>(_p.Known);
            must.AddRange(new string[] { _p.Profile, _p.Windows, _p.ProgramFiles, _p.ProgramFilesX86, _p.ProgramData, _p.Temp, _p.Local });
            must.AddRange(_p.InstallDirs);
            must.AddRange(Excluded);
            foreach (string k in must)
                if (!string.IsNullOrEmpty(k) && (Same(path, k) || Under(k, path))) return "Thư mục quan trọng, không được xóa";
            if (IsLockedFile(Path.GetFileName(path))) return "Cơ sở dữ liệu, ổ đĩa ảo hoặc file hệ thống";
            Entry? e = Fs.Stat(path);
            if (e == null) return "Không còn tồn tại";
            if (e.Value.IsSystem) return "File hệ thống";
            if (Fs.HasLinkInPath(path)) return "Nằm trong lối tắt thư mục (junction)";
            return null;
        }

        /// <summary>Thư mục cache có được dọn thẳng không. Chỉ nhận chỗ nằm sâu trong hồ sơ người dùng.</summary>
        public bool IsJunkRoot(string root)
        {
            if (!Clean(root) || IsExcluded(root)) return false;
            foreach (string x in Excluded) if (Under(x, root)) return false;
            foreach (string k in _p.Known) if (Same(root, k) || Under(k, root)) return false;
            if (Same(root, _p.Temp))
            {
                // Có máy đặt TEMP trỏ vào ổ gốc hay thư mục dữ liệu: chỉ tin khi tên đúng là temp/tmp
                string n = Path.GetFileName(root).ToLowerInvariant();
                if (n != "temp" && n != "tmp") return false;
                if (!Under(root, _p.Local)) return false;
            }
            else
            {
                string baseDir = Under(root, _p.Local) ? _p.Local : Under(root, _p.Roaming) ? _p.Roaming
                    : Under(root, _p.Profile) && root[_p.Profile.Length + 1] == '.' ? _p.Profile : null;
                if (baseDir == null) return false;
                // Ít nhất hai cấp (ví dụ .gradle\caches), trừ vài cache nổi tiếng chỉ có một cấp
                string rel = root.Substring(baseDir.Length + 1);
                if (rel.IndexOf('\\') < 0)
                {
                    string r = rel.ToLowerInvariant();
                    if (baseDir != _p.Local || (r != "crashdumps" && r != "d3dscache" && r != "npm-cache" && r != "pnpm-cache" && r != "composer")) return false;
                }
            }
            return !Fs.HasLinkInPath(root);
        }
    }
}
