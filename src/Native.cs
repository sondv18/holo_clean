// SPDX-License-Identifier: GPL-3.0-or-later
// Lớp mỏng gọi Win32: liệt kê thư mục nhanh, xóa file, Thùng rác. Chỉ dành cho x64.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HoloClean
{
    public struct Entry
    {
        public string Name;
        public bool IsDir;
        public bool IsLink;      // junction / symlink: không bao giờ đi vào trong
        public bool IsCloud;     // file chỉ nằm trên đám mây (OneDrive): đọc là sẽ tải về
        public bool IsSystem;
        public long Size;
        public DateTime Write, Create, Access;
        public DateTime Newest { get { return Write > Create ? Write : Create; } }
    }

    public static class Fs
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attr;
            public uint CreateLo, CreateHi, AccessLo, AccessHi, WriteLo, WriteHi;
            public uint SizeHi, SizeLo, Tag, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string name, int level, out FindData data, int op, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool FindNextFileW(IntPtr h, out FindData data);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DeleteFileW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool RemoveDirectoryW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetFileAttributesW(string path, uint attr);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        [StructLayout(LayoutKind.Sequential)]
        struct ByHandle
        {
            public uint Attr, C1, C2, A1, A2, W1, W2, Volume, SizeHi, SizeLo, Links, IndexHi, IndexLo;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandle(SafeFileHandle h, out ByHandle info);

        const uint A_READONLY = 1, A_SYSTEM = 4, A_DIR = 0x10, A_REPARSE = 0x400, A_OFFLINE = 0x1000;
        const uint A_RECALL_OPEN = 0x40000, A_RECALL_DATA = 0x400000, INVALID = 0xFFFFFFFF;

        /// <summary>Thêm tiền tố \\?\ để dùng được đường dẫn dài hơn 260 ký tự.</summary>
        public static string Long(string p)
        {
            if (p.StartsWith(@"\\?\")) return p;
            return p.StartsWith(@"\\") ? @"\\?\UNC\" + p.Substring(2) : @"\\?\" + p;
        }

        public static string Join(string dir, string name)
        {
            return dir.EndsWith("\\") ? dir + name : dir + "\\" + name;
        }

        static DateTime Time(uint hi, uint lo)
        {
            long t = ((long)hi << 32) | lo;
            try { return t <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(t); }
            catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }

        /// <summary>Liệt kê một thư mục. Trả về false nếu không đọc được (thiếu quyền...).</summary>
        public static bool List(string dir, List<Entry> into)
        {
            into.Clear();
            FindData d;
            IntPtr h = FindFirstFileExW(Long(Join(dir, "*")), 1, out d, 0, IntPtr.Zero, 2);
            if (h == new IntPtr(-1)) return Marshal.GetLastWin32Error() == 2; // ổ gốc trống
            try
            {
                do
                {
                    if (d.Name == "." || d.Name == "..") continue;
                    Entry e = new Entry();
                    e.Name = d.Name;
                    e.IsDir = (d.Attr & A_DIR) != 0;
                    // Thẻ 0x9000x01A là thư mục OneDrive bình thường, không phải lối tắt
                    bool cloudTag = (d.Tag & 0xFFFF0FFF) == 0x9000001A;
                    e.IsLink = (d.Attr & A_REPARSE) != 0 && !cloudTag;
                    e.IsCloud = (d.Attr & (A_OFFLINE | A_RECALL_OPEN | A_RECALL_DATA)) != 0;
                    e.IsSystem = (d.Attr & A_SYSTEM) != 0;
                    e.Size = e.IsDir ? 0 : ((long)d.SizeHi << 32) | d.SizeLo;
                    e.Write = Time(d.WriteHi, d.WriteLo);
                    e.Create = Time(d.CreateHi, d.CreateLo);
                    e.Access = Time(d.AccessHi, d.AccessLo);
                    into.Add(e);
                } while (FindNextFileW(h, out d));
                return Marshal.GetLastWin32Error() == 18; // ERROR_NO_MORE_FILES
            }
            finally { FindClose(h); }
        }

        public static bool Exists(string p) { return GetFileAttributesW(Long(p)) != INVALID; }
        public static bool IsDir(string p)
        {
            uint a = GetFileAttributesW(Long(p));
            return a != INVALID && (a & A_DIR) != 0;
        }

        /// <summary>Thông tin hiện tại của đúng một đường dẫn; null nếu không còn.</summary>
        public static Entry? Stat(string path)
        {
            FindData d;
            IntPtr h = FindFirstFileExW(Long(path), 1, out d, 0, IntPtr.Zero, 0);
            if (h == new IntPtr(-1)) return null;
            FindClose(h);
            Entry e = new Entry();
            e.Name = d.Name;
            e.IsDir = (d.Attr & A_DIR) != 0;
            e.IsLink = (d.Attr & A_REPARSE) != 0 && (d.Tag & 0xFFFF0FFF) != 0x9000001A;
            e.IsCloud = (d.Attr & (A_OFFLINE | A_RECALL_OPEN | A_RECALL_DATA)) != 0;
            e.IsSystem = (d.Attr & A_SYSTEM) != 0;
            e.Size = e.IsDir ? 0 : ((long)d.SizeHi << 32) | d.SizeLo;
            e.Write = Time(d.WriteHi, d.WriteLo);
            e.Create = Time(d.CreateHi, d.CreateLo);
            e.Access = Time(d.AccessHi, d.AccessLo);
            return e;
        }

        /// <summary>Có thư mục cha nào (hoặc chính nó) là junction / symlink không.</summary>
        public static bool HasLinkInPath(string path)
        {
            string p = path.TrimEnd('\\');
            while (p.Length > 3)
            {
                Entry? e = Stat(p);
                if (e != null && e.Value.IsLink) return true;
                int i = p.LastIndexOf('\\');
                if (i <= 2) break;
                p = p.Substring(0, i);
            }
            return false;
        }

        public static bool DeleteFile(string path)
        {
            string p = Long(path);
            if (DeleteFileW(p)) return true;
            if (Marshal.GetLastWin32Error() != 5) return false;
            uint a = GetFileAttributesW(p);
            if (a == INVALID || (a & A_READONLY) == 0 || (a & A_DIR) != 0) return false;
            SetFileAttributesW(p, a & ~A_READONLY);
            if (DeleteFileW(p)) return true;
            SetFileAttributesW(p, a);
            return false;
        }

        /// <summary>Chỉ xóa được thư mục RỖNG, hoặc gỡ một junction mà không đụng vào đích.</summary>
        public static bool RemoveDir(string path) { return RemoveDirectoryW(Long(path)); }

        public static FileStream OpenRead(string path)
        {
            // Cho phép tiến trình khác vẫn ghi/xóa, đọc tuần tự
            SafeFileHandle h = CreateFileW(Long(path), 0x80000000, 7, IntPtr.Zero, 3, 0x08000000, IntPtr.Zero);
            if (h.IsInvalid) throw new IOException("Không mở được " + path);
            return new FileStream(h, FileAccess.Read, 1 << 16);
        }

        /// <summary>Mã định danh vật lý, để nhận ra hai tên cùng trỏ vào một file (hardlink).</summary>
        public static string FileId(string path)
        {
            using (SafeFileHandle h = CreateFileW(Long(path), 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                ByHandle i;
                if (h.IsInvalid || !GetFileInformationByHandle(h, out i)) return null;
                return i.Volume + ":" + i.IndexHi + ":" + i.IndexLo;
            }
        }
    }

    public interface ITrash
    {
        /// <summary>null nếu đã vào Thùng rác, ngược lại là lý do.</summary>
        string Send(string path);
    }

    public class ShellTrash : ITrash
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileOp
        {
            public IntPtr Hwnd;
            public uint Func;
            public string From, To;
            public ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
            public IntPtr Map;
            public string Title;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref FileOp op);

        [StructLayout(LayoutKind.Sequential)]
        struct BinInfo { public int Size; public long Bytes; public long Items; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string root, ref BinInfo info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr h, string root, uint flags);

        public IntPtr Owner;

        public string Send(string path)
        {
            if (path.Length > 259) return "Đường dẫn quá dài để đưa vào Thùng rác";
            if (new DriveInfo(path.Substring(0, 1)).DriveType != DriveType.Fixed) return "Ổ này không có Thùng rác";
            FileOp op = new FileOp();
            op.Hwnd = Owner;
            op.Func = 3; // FO_DELETE
            op.From = path + "\0"; // marshaller thêm một \0 nữa, thành danh sách kết thúc kép
            // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | WANTNUKEWARNING:
            // nếu Thùng rác không chứa nổi, Windows phải hỏi trước khi xóa hẳn
            op.Flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000;
            int r = SHFileOperationW(ref op);
            if (op.Aborted) return "Đã bỏ qua";
            if (r != 0 || Fs.Exists(path)) return "Đang được dùng hoặc thiếu quyền";
            return null;
        }

        public static void Query(out long bytes, out long items)
        {
            BinInfo i = new BinInfo();
            i.Size = Marshal.SizeOf(typeof(BinInfo));
            if (SHQueryRecycleBinW(null, ref i) != 0) { bytes = 0; items = 0; return; }
            bytes = i.Bytes; items = i.Items;
        }

        public static bool Empty() { return SHEmptyRecycleBinW(IntPtr.Zero, null, 7) == 0; }
    }
}
