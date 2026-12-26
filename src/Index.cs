// SPDX-License-Identifier: GPL-3.0-or-later
// Lưu kết quả quét và mã SHA-256 xuống máy, để mở lại là thấy ngay và khỏi đọc lại file không đổi.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace HoloClean
{
    /// <summary>Các file đã được tính dung lượng, để hardlink (một file nhiều tên) không bị cộng hai lần.</summary>
    public class Seen
    {
        // Trên NTFS, 48 bit thấp của mã file là số thứ tự trong bảng MFT, dày đặc nên dùng bản đồ bit: vài MB cho hàng triệu file
        readonly bool _ntfs;
        ulong[] _bits = new ulong[1 << 14];
        readonly HashSet<ulong> _other = new HashSet<ulong>();
        public Seen(bool ntfs) { _ntfs = ntfs; }

        /// <summary>true nếu là lần đầu gặp. Mã 0 nghĩa là không biết, luôn tính.</summary>
        public bool Add(ulong id)
        {
            if (id == 0) return true;
            ulong n = id & 0xFFFFFFFFFFFF;
            lock (_other)
            {
                if (!_ntfs || n >= 1UL << 30) return _other.Add(id);
                int i = (int)(n >> 6);
                ulong b = 1UL << (int)(n & 63);
                if (i >= _bits.Length) Array.Resize(ref _bits, Math.Max(i + 1, _bits.Length * 2));
                if ((_bits[i] & b) != 0) return false;
                _bits[i] |= b;
                return true;
            }
        }
        public void Remove(ulong id)
        {
            ulong n = id & 0xFFFFFFFFFFFF;
            lock (_other)
            {
                if (!_ntfs || n >= 1UL << 30) _other.Remove(id);
                else if ((int)(n >> 6) < _bits.Length) _bits[(int)(n >> 6)] &= ~(1UL << (int)(n & 63));
            }
        }
    }

    public static class IndexFile
    {
        const int Magic = 0x31434C48, End = 0x444E4548; // đổi cấu trúc thì phải đổi Magic

        public static void Save(ScanIndex ix, Stream to)
        {
            using (DeflateStream z = new DeflateStream(to, CompressionLevel.Fastest, true))
            using (BufferedStream b = new BufferedStream(z, 1 << 16))
            using (BinaryWriter w = new BinaryWriter(b))
            {
                w.Write(Magic); w.Write(ix.Time.Ticks); w.Write(ix.Seconds);
                w.Write(ix.TotalFiles); w.Write(ix.TotalBytes); w.Write(ix.Unread);
                int no = 0;
                w.Write(ix.Roots.Count);
                foreach (Node r in ix.Roots) Put(w, r, ref no);
                w.Write(ix.Files.Count);
                foreach (FileRec f in ix.Files)
                {
                    w.Write(f.Id); w.Write(f.Dir.No); w.Write(f.Name); w.Write(f.Size); w.Write(f.Disk);
                    w.Write(f.Write.Ticks); w.Write(f.Used.Ticks); w.Write(f.Linked);
                }
                w.Write(ix.Dev.Count);
                foreach (DevDir d in ix.Dev)
                {
                    w.Write(d.Id); w.Write(d.Dir.No); w.Write(d.Project.No); w.Write(d.Kind); w.Write(d.Restore); w.Write(d.Measured); w.Write(d.Shared);
                }
                w.Write(End);
            }
        }

        static void Put(BinaryWriter w, Node n, ref int no)
        {
            n.No = no++;
            w.Write(n.Name); w.Write((byte)n.Area); w.Write((byte)((n.Unread ? 1 : 0) | (n.HasLink ? 2 : 0)));
            w.Write(n.OwnSize); w.Write(n.OwnFiles); w.Write(n.Size); w.Write(n.Files); w.Write(n.Newest.Ticks);
            w.Write(n.Kids == null ? 0 : n.Kids.Count);
            if (n.Kids != null) foreach (Node k in n.Kids) Put(w, k, ref no);
        }

        /// <summary>null nếu file hỏng hoặc của phiên bản khác. Kết quả nạp lại luôn là Stale: chỉ để xem, không được dùng để xóa.</summary>
        public static ScanIndex Load(Stream from)
        {
            try
            {
                using (DeflateStream z = new DeflateStream(from, CompressionMode.Decompress, true))
                using (BufferedStream b = new BufferedStream(z, 1 << 16))
                using (BinaryReader r = new BinaryReader(b))
                {
                    if (r.ReadInt32() != Magic) return null;
                    ScanIndex ix = new ScanIndex();
                    ix.Stale = true;
                    ix.Time = Utc(r.ReadInt64()); ix.Seconds = r.ReadDouble();
                    ix.TotalFiles = r.ReadInt64(); ix.TotalBytes = r.ReadInt64(); ix.Unread = r.ReadInt64();
                    List<Node> all = new List<Node>();
                    for (int i = r.ReadInt32(); i > 0; i--) ix.Roots.Add(Get(r, null, all));
                    for (int i = r.ReadInt32(); i > 0; i--)
                    {
                        FileRec f = new FileRec();
                        f.Id = r.ReadInt32(); f.Dir = all[r.ReadInt32()]; f.Name = r.ReadString(); f.Size = r.ReadInt64(); f.Disk = r.ReadInt64();
                        f.Write = Utc(r.ReadInt64()); f.Used = Utc(r.ReadInt64()); f.Linked = r.ReadBoolean();
                        ix.Files.Add(f);
                    }
                    for (int i = r.ReadInt32(); i > 0; i--)
                    {
                        DevDir d = new DevDir();
                        d.Id = r.ReadInt32(); d.Dir = all[r.ReadInt32()]; d.Project = all[r.ReadInt32()];
                        d.Kind = r.ReadString(); d.Restore = r.ReadString(); d.Measured = r.ReadBoolean(); d.Shared = r.ReadBoolean();
                        ix.Dev.Add(d);
                    }
                    return r.ReadInt32() == End ? ix : null;
                }
            }
            catch (IOException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (ArgumentException) { return null; }
            catch (FormatException) { return null; }
        }
        static DateTime Utc(long t) { return new DateTime(t, DateTimeKind.Utc); }

        static Node Get(BinaryReader r, Node parent, List<Node> all)
        {
            Node n = new Node();
            all.Add(n);
            n.Parent = parent; n.Name = r.ReadString(); n.Area = (Area)r.ReadByte();
            int f = r.ReadByte();
            n.Unread = (f & 1) != 0; n.HasLink = (f & 2) != 0;
            n.OwnSize = r.ReadInt64(); n.OwnFiles = r.ReadInt64(); n.Size = r.ReadInt64(); n.Files = r.ReadInt64(); n.Newest = Utc(r.ReadInt64());
            int c = r.ReadInt32();
            if (c > 0) n.Kids = new List<Node>(Math.Min(c, 4096));
            for (; c > 0; c--) n.Kids.Add(Get(r, n, all));
            return n;
        }
    }

    /// <summary>
    /// Mã SHA-256 đã tính. Khóa là ổ + mã file; chỉ còn giá trị khi dung lượng, ngày sửa và ChangeTime của NTFS đều không đổi.
    /// ChangeTime do hệ thống tập tin tự ghi, nên sửa nội dung rồi đặt lại ngày sửa vẫn bị phát hiện.
    /// </summary>
    public class HashCache
    {
        class Item { public long Size, Write, Change; public string Head, Full; }
        const int Magic = 0x31484C48;
        Dictionary<string, Item> _d = new Dictionary<string, Item>();
        public long BytesRead; // số byte thật sự phải đọc trong lần tìm này

        static string Key(FileRec f) { return char.ToUpperInvariant(f.Path[0]) + f.Fid.ToString("X"); }

        public string Get(FileRec f, bool full)
        {
            Item i;
            if (f.Fid == 0 || f.Change == 0) return null;
            lock (_d) if (!_d.TryGetValue(Key(f), out i)) return null;
            if (i.Size != f.Size || i.Write != f.Write.Ticks || i.Change != f.Change) return null;
            return full ? i.Full : i.Head;
        }
        public void Put(FileRec f, bool full, string hash)
        {
            if (f.Fid == 0 || f.Change == 0) return;
            lock (_d)
            {
                Item i;
                if (!_d.TryGetValue(Key(f), out i) || i.Size != f.Size || i.Write != f.Write.Ticks || i.Change != f.Change)
                {
                    i = new Item(); i.Size = f.Size; i.Write = f.Write.Ticks; i.Change = f.Change;
                    _d[Key(f)] = i;
                }
                if (full) i.Full = hash; else i.Head = hash;
            }
        }

        /// <summary>Bỏ mã của những file không còn trong lần quét này.</summary>
        public void Prune(ScanIndex ix)
        {
            HashSet<string> keep = new HashSet<string>(ix.Files.Where(f => f.Fid != 0).Select(Key));
            lock (_d) _d = _d.Where(p => keep.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        }

        public void Save(Stream s)
        {
            lock (_d)
                using (BinaryWriter w = new BinaryWriter(s, System.Text.Encoding.UTF8, true))
                {
                    w.Write(Magic); w.Write(_d.Count);
                    foreach (KeyValuePair<string, Item> p in _d)
                    {
                        w.Write(p.Key); w.Write(p.Value.Size); w.Write(p.Value.Write); w.Write(p.Value.Change); w.Write(p.Value.Head ?? ""); w.Write(p.Value.Full ?? "");
                    }
                    w.Write(Magic);
                }
        }
        public static HashCache Load(Stream s)
        {
            HashCache c = new HashCache();
            try
            {
                using (BinaryReader r = new BinaryReader(s, System.Text.Encoding.UTF8, true))
                {
                    if (r.ReadInt32() != Magic) return c;
                    for (int n = r.ReadInt32(); n > 0; n--)
                    {
                        string k = r.ReadString();
                        Item i = new Item(); i.Size = r.ReadInt64(); i.Write = r.ReadInt64(); i.Change = r.ReadInt64();
                        i.Head = r.ReadString(); i.Full = r.ReadString();
                        if (i.Head.Length == 0) i.Head = null;
                        if (i.Full.Length == 0) i.Full = null;
                        c._d[k] = i;
                    }
                    return r.ReadInt32() == Magic ? c : new HashCache();
                }
            }
            catch (IOException) { return new HashCache(); }
            catch (FormatException) { return new HashCache(); }
        }
    }
}
