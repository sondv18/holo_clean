// SPDX-License-Identifier: GPL-3.0-or-later
// Lớp mỏng gọi Win32: liệt kê thư mục nhanh, xóa file, Thùng rác. Chỉ dành cho x64.
using System;
using System.Collections.Concurrent;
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
        public long Alloc;       // dung lượng thật trên đĩa (file nén, file thưa, OneDrive chưa tải thì nhỏ hơn Size)
        public ulong Id;         // mã file trên ổ; hai tên cùng mã là hardlink. 0 = không biết
        public long Change;      // ChangeTime của NTFS, hệ thống tự ghi mỗi khi file đổi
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

        static DateTime Time(uint hi, uint lo) { return Time(((long)hi << 32) | lo); }
        static DateTime Time(long t)
        {
            try { return t <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(t); }
            catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int cls, IntPtr buf, int size);
        const int BufSize = 1 << 16;
        static readonly ConcurrentBag<IntPtr> Bufs = new ConcurrentBag<IntPtr>();

        /// <summary>Liệt kê một thư mục. Trả về false nếu không đọc được (thiếu quyền...).</summary>
        public static bool List(string dir, List<Entry> into)
        {
            into.Clear();
            IntPtr b;
            if (!Bufs.TryTake(out b)) b = Marshal.AllocHGlobal(BufSize);
            try
            {
                // Một lần gọi trả về cả lô, kèm dung lượng thật trên đĩa và mã file mà không phải mở từng file
                using (SafeFileHandle h = CreateFileW(Long(dir.EndsWith(":") ? dir + "\\" : dir), 1, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
                {
                    if (h.IsInvalid) return false;
                    while (GetFileInformationByHandleEx(h, 10, b, BufSize)) // FileIdBothDirectoryInfo
                        for (int at = 0; ;)
                        {
                            IntPtr p = b + at;
                            string name = Marshal.PtrToStringUni(p + 104, Marshal.ReadInt32(p, 60) / 2);
                            if (name != "." && name != "..")
                            {
                                Entry e = new Entry();
                                e.Name = name;
                                uint attr = (uint)Marshal.ReadInt32(p, 56);
                                Flags(ref e, attr, (attr & A_REPARSE) != 0 ? (uint)Marshal.ReadInt32(p, 64) : 0);
                                e.Create = Time(Marshal.ReadInt64(p, 8)); e.Access = Time(Marshal.ReadInt64(p, 16)); e.Write = Time(Marshal.ReadInt64(p, 24));
                                e.Change = Marshal.ReadInt64(p, 32);
                                if (!e.IsDir) { e.Size = Marshal.ReadInt64(p, 40); e.Alloc = Marshal.ReadInt64(p, 48); }
                                e.Id = (ulong)Marshal.ReadInt64(p, 96);
                                into.Add(e);
                            }
                            int next = Marshal.ReadInt32(p);
                            if (next == 0) break;
                            at += next;
                        }
                    int err = Marshal.GetLastWin32Error();
                    if (err == 18) return true; // ERROR_NO_MORE_FILES
                    // Hệ thống tập tin không hỗ trợ kiểu đọc theo lô: dùng cách cũ
                    if (into.Count == 0 && (err == 1 || err == 50 || err == 87 || err == 124)) return ListSlow(dir, into);
                    return false;
                }
            }
            finally { Bufs.Add(b); }
        }

        static void Flags(ref Entry e, uint attr, uint tag)
        {
            e.IsDir = (attr & A_DIR) != 0;
            // Thẻ 0x9000x01A là thư mục OneDrive bình thường, không phải lối tắt
            e.IsLink = (attr & A_REPARSE) != 0 && (tag & 0xFFFF0FFF) != 0x9000001A;
            e.IsCloud = (attr & (A_OFFLINE | A_RECALL_OPEN | A_RECALL_DATA)) != 0;
            e.IsSystem = (attr & A_SYSTEM) != 0;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetFileInformationByHandle(SafeFileHandle h, int kind, IntPtr buf, int size);

        // Có ổ đĩa mà chỉ cần đọc nội dung là Windows ghi "vừa mở". Không trả lại thì tệp app vừa xem trước hay so trùng
        // sẽ biến mất khỏi danh sách lâu không dùng.
        /// <summary>Lần mở cuối, ngày sửa, ChangeTime trước khi đọc; null nếu không biết.</summary>
        public static long[] Times(string path)
        {
            using (SafeFileHandle h = CreateFileW(Long(path), 0x80, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)) return h.IsInvalid ? null : Times(h);
        }
        static long[] Times(SafeFileHandle h)
        {
            IntPtr b = Marshal.AllocHGlobal(40);
            try { return GetFileInformationByHandleEx(h, 0, b, 40) ? new long[] { Marshal.ReadInt64(b, 8), Marshal.ReadInt64(b, 16), Marshal.ReadInt64(b, 24) } : null; }
            finally { Marshal.FreeHGlobal(b); }
        }
        /// <summary>Trả lại lần mở cuối sau khi app đọc xong. Tệp vừa bị nơi khác sửa thì để nguyên.</summary>
        public static void KeepAccess(string path, long[] old)
        {
            if (old == null) return;
            using (SafeFileHandle h = CreateFileW(Long(path), 0x180, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                long[] now = h.IsInvalid ? null : Times(h);
                if (now == null || now[0] == old[0] || now[1] != old[1] || now[2] != old[2]) return;
                IntPtr b = Marshal.AllocHGlobal(40);
                try
                {
                    for (int i = 0; i < 40; i += 8) Marshal.WriteInt64(b, i, 0); // 0: giữ nguyên mục đó
                    Marshal.WriteInt64(b, 8, old[0]); Marshal.WriteInt64(b, 24, old[2]);
                    SetFileInformationByHandle(h, 0, b, 40);
                }
                finally { Marshal.FreeHGlobal(b); }
            }
        }

        /// <summary>ChangeTime hiện tại của file đang mở; 0 nếu không biết.</summary>
        public static long ChangeTime(SafeFileHandle h)
        {
            IntPtr b = Marshal.AllocHGlobal(40);
            try { return GetFileInformationByHandleEx(h, 0, b, 40) ? Marshal.ReadInt64(b, 24) : 0; } // FileBasicInfo
            finally { Marshal.FreeHGlobal(b); }
        }
        public static long ChangeTime(string path)
        {
            using (SafeFileHandle h = CreateFileW(Long(path), 0x80, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)) return h.IsInvalid ? 0 : ChangeTime(h);
        }

        public static bool ListSlow(string dir, List<Entry> into)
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
                    Flags(ref e, d.Attr, d.Tag);
                    e.Size = e.IsDir ? 0 : ((long)d.SizeHi << 32) | d.SizeLo;
                    e.Alloc = e.IsCloud ? 0 : e.Size;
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
            Flags(ref e, d.Attr, d.Tag);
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

    /// <summary>Ổ cứng vật lý đứng sau một ổ đĩa (C:, D:).</summary>
    public class Disk
    {
        public string Key;   // hai ổ đĩa cùng Key là chung một ổ cứng
        public bool Hdd, Ntfs, Known; // Known: Windows có cho biết là SSD hay HDD

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] i, int il, byte[] o, int ol, out int got, IntPtr ov);

        public static Disk Of(string root)
        {
            Disk d = new Disk();
            d.Key = root.Substring(0, 1).ToUpperInvariant(); // không hỏi được thì coi như ổ riêng
            try { d.Ntfs = new DriveInfo(d.Key).DriveFormat == "NTFS"; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            using (SafeFileHandle h = CreateFileW(@"\\.\" + d.Key + ":", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) // không xin quyền đọc nên không cần quản trị
            {
                if (h.IsInvalid) return d;
                int n;
                byte[] o = new byte[256];
                if (DeviceIoControl(h, 0x560000, null, 0, o, o.Length, out n, IntPtr.Zero) && n >= 12) d.Key = "disk" + BitConverter.ToInt32(o, 8); // VOLUME_GET_VOLUME_DISK_EXTENTS
                byte[] q = new byte[12];
                q[0] = 7; // StorageDeviceSeekPenaltyProperty
                if (DeviceIoControl(h, 0x2D1400, q, q.Length, o, 12, out n, IntPtr.Zero) && n >= 9) { d.Hdd = o[8] != 0; d.Known = true; }
            }
            return d;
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
