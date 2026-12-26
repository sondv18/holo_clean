// SPDX-License-Identifier: GPL-3.0-or-later
// Loại tệp, ảnh xem trước và kích thước ảnh/video, hỏi thẳng Windows (giống Explorer). Chỉ đọc.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace HoloClean
{
    public class MediaInfo { public string Img; public long W, H, Kbps, Secs; }

    public static class Media
    {
        static readonly Dictionary<string, string> Kinds = Make(
            "image", ".jpg .jpeg .png .gif .bmp .webp .heic .tif .tiff .cr2 .cr3 .nef .arw .dng",
            "video", ".mp4 .mov .avi .mkv .wmv .webm .m4v .mpg .mpeg .3gp .ts .mts",
            "audio", ".mp3 .wav .flac .m4a .aac .ogg .wma",
            "doc", ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .csv .rtf .odt .ods .epub",
            "zip", ".zip .rar .7z .gz .tar .iso .cab");
        static Dictionary<string, string> Make(params string[] p)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < p.Length; i += 2) foreach (string e in p[i + 1].Split(' ')) d[e] = p[i];
            return d;
        }
        /// <summary>image, video, audio, doc, zip hoặc other.</summary>
        public static string Kind(string name)
        {
            int dot = name.LastIndexOf('.');
            string k;
            return dot >= 0 && Kinds.TryGetValue(name.Substring(dot), out k) ? k : "other";
        }

        public static bool CanPlay(string name) { string k = Kind(name); return k == "image" || k == "video" || k == "audio"; }

        /// <summary>Tệp không đọc được hoặc hỏng thì các mục để trống, không báo lỗi.</summary>
        public static MediaInfo Read(string path, int px)
        {
            MediaInfo m = new MediaInfo();
            string kind = Kind(path);
            if (kind != "image" && kind != "video" && kind != "audio") return m;
            long[] t = null;
            try
            {
                // Tệp chỉ nằm trên mây: hỏi Windows là nó sẽ tải về, nên bỏ qua
                if (((int)File.GetAttributes(path) & 0x441000) != 0) return m;
                t = Fs.Times(path);
                Props(path, kind, m);
                if (kind != "audio") m.Img = Thumb(path, px);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (COMException) { }
            catch (ExternalException) { }
            catch (ArgumentException) { }
            catch (InvalidCastException) { }
            catch (NotImplementedException) { }
            finally { Fs.KeepAccess(path, t); }
            return m;
        }

        static void Props(string path, string kind, MediaInfo m)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore s;
            if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out s) != 0 || s == null) return;
            try
            {
                Guid g = new Guid(kind == "image" ? "6444048F-4C8B-11D1-8B70-080036B11A03" : "64440491-4C8B-11D1-8B70-080036B11A03"), a = new Guid("64440490-4C8B-11D1-8B70-080036B11A03");
                if (kind != "audio") { m.W = Num(s, g, 3); m.H = Num(s, g, 4); }
                if (kind != "image") m.Secs = Num(s, a, 3) / 10000000;
                if (kind == "audio") m.Kbps = Num(s, a, 4) / 1000;
            }
            finally { Marshal.ReleaseComObject(s); }
        }
        static long Num(IPropertyStore s, Guid fmt, int pid)
        {
            Key k; k.Fmt = fmt; k.Pid = pid;
            Variant v;
            if (s.GetValue(ref k, out v) != 0) return 0;
            long n = v.Vt == 19 ? (uint)v.Val.ToInt64() : v.Vt == 21 ? v.Val.ToInt64() : 0; // VT_UI4, VT_UI8
            PropVariantClear(ref v);
            return n;
        }

        static string Thumb(string path, int px)
        {
            Guid iid = typeof(IImageFactory).GUID;
            IImageFactory f;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f) != 0 || f == null) return null;
            IntPtr h = IntPtr.Zero;
            try
            {
                Size z = new Size(px, px);
                if (f.GetImage(z, 8, out h) != 0 || h == IntPtr.Zero) return null; // 8: chỉ lấy ảnh thật, không lấy icon
                using (Image i = Image.FromHbitmap(h))
                using (MemoryStream o = new MemoryStream())
                {
                    i.Save(o, ImageFormat.Jpeg);
                    return "data:image/jpeg;base64," + Convert.ToBase64String(o.ToArray());
                }
            }
            finally { if (h != IntPtr.Zero) DeleteObject(h); Marshal.ReleaseComObject(f); }
        }

        /// <summary>Icon trong tệp .ico, .exe hoặc .dll, dạng data URI; null nếu không có.</summary>
        public static string Icon(string path, int index)
        {
            if (path.Length < 4 || path.Length > 259 || path[1] != ':' || !File.Exists(path)) return null;
            IntPtr[] h = new IntPtr[1]; int[] id = new int[1];
            uint got = PrivateExtractIconsW(path, index, 64, 64, h, id, 1, 0);
            if (got == 0 || got == uint.MaxValue || h[0] == IntPtr.Zero) return null;
            try
            {
                using (System.Drawing.Icon i = System.Drawing.Icon.FromHandle(h[0]))
                using (Bitmap b = i.ToBitmap())
                using (MemoryStream o = new MemoryStream()) { b.Save(o, ImageFormat.Png); return "data:image/png;base64," + Convert.ToBase64String(o.ToArray()); }
            }
            catch (ArgumentException) { return null; }
            catch (ExternalException) { return null; }
            finally { DestroyIcon(h[0]); }
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIconsW(string file, int index, int w, int hgt, IntPtr[] icons, int[] ids, uint count, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Key { public Guid Fmt; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] struct Variant { public ushort Vt, R1, R2, R3; public IntPtr Val, Val2; }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint n);
            [PreserveSig] int GetAt(uint i, out Key k);
            [PreserveSig] int GetValue(ref Key k, out Variant v);
        }
        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IImageFactory { [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr ctx, int flags, ref Guid iid, out IPropertyStore s);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IImageFactory f);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant v);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    }
}
