// SPDX-License-Identifier: GPL-3.0-or-later
// Cửa sổ chính: khung không viền tiêu đề + WebView2 hiển thị giao diện nhúng sẵn trong exe.
// Ứng dụng không mở cổng mạng nào. Chỉ src/Update.cs được gọi ra Internet, để hỏi bản mới.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HoloClean
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        [STAThread]
        static void Main()
        {
            bool first;
            using (Mutex m = new Mutex(true, @"Local\CleanHoloAI_App", out first))
            {
                if (!first)
                {
                    Process me = Process.GetCurrentProcess();
                    foreach (Process p in Process.GetProcessesByName(me.ProcessName))
                        if (p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero)
                        {
                            if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);
                            SetForegroundWindow(p.MainWindowHandle);
                        }
                    return;
                }
                Application.EnableVisualStyles();
                Application.Run(new MainForm());
            }
            // Khóa đã nhả, cửa sổ đã đóng: giờ mới mở bộ cài để nó thay được file
            if (Bridge.SetupFile != null && !Updater.Launch(Bridge.SetupFile, Bridge.SetupSha))
                MessageBox.Show("Không mở được bộ cài bản mới. HOLO Clean vẫn giữ nguyên bản hiện tại.\nBạn có thể tải ở " + Updater.Page, "HOLO Clean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public class MainForm : Form
    {
        const string Origin = "https://app.holoclean/";
        readonly WebView2 _web = new WebView2();
        Bridge _bridge;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

        public MainForm()
        {
            Text = "HOLO Clean";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode = AutoScaleMode.None;
            float k; using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min((int)(1040 * k), wa.Width), Math.Min((int)(660 * k), wa.Height));
            Size = new Size(Math.Min((int)(1380 * k), (int)(wa.Width * 0.94)), Math.Min((int)(900 * k), (int)(wa.Height * 0.94)));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(238, 245, 255);
            _web.Dock = DockStyle.Fill;
            Controls.Add(_web);
            Load += delegate { Start(); };
        }

        async void Start()
        {
            try
            {
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Store.Dir, "webview"), null);
                await _web.EnsureCoreWebView2Async(env);
            }
            catch (Exception e)
            {
                if (MessageBox.Show(this, "HOLO Clean cần Microsoft Edge WebView2 Runtime để hiện giao diện.\nMở trang tải của Microsoft?\n\n" + e.Message,
                    "HOLO Clean", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/");
                Close();
                return;
            }
            CoreWebView2 c = _web.CoreWebView2;
            c.Settings.AreDefaultContextMenusEnabled = false;
            c.Settings.AreDevToolsEnabled = false;
            c.Settings.IsStatusBarEnabled = false;
            c.Settings.IsZoomControlEnabled = false;
            c.Settings.AreHostObjectsAllowed = false;
            c.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            c.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) { if (!e.Uri.StartsWith(Origin)) e.Cancel = true; };
            c.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs e) { e.State = CoreWebView2PermissionState.Deny; };
            c.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            c.WebResourceRequested += Serve;
            _bridge = new Bridge(this, delegate(string json) { if (_web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json); });
            c.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs e)
            {
                if (e.Source.StartsWith(Origin)) _bridge.Handle(e.WebMessageAsJson);
            };
            c.Navigate(Origin + "index.html");
        }

        // Mọi yêu cầu tài nguyên đều do exe trả lời; địa chỉ lạ nhận 404, không ra mạng
        void Serve(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            string path = e.Request.Uri.StartsWith(Origin) ? new Uri(e.Request.Uri).AbsolutePath.TrimStart('/') : "?";
            Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("web/" + path);
            CoreWebView2Environment env = _web.CoreWebView2.Environment;
            if (s == null) { e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
            string ext = Path.GetExtension(path);
            string type = ext == ".html" ? "text/html; charset=utf-8" : ext == ".css" ? "text/css; charset=utf-8"
                : ext == ".js" ? "text/javascript; charset=utf-8" : ext == ".png" ? "image/png" : "application/octet-stream";
            e.Response = env.CreateWebResourceResponse(s, 200, "OK", "Content-Type: " + type +
                "\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; form-action 'none'");
        }

        public void WindowCommand(string cmd)
        {
            if (cmd == "min") WindowState = FormWindowState.Minimized;
            else if (cmd == "max") WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            else if (cmd == "close") Close();
            else if (cmd == "drag" || cmd == "top")
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, new IntPtr(cmd == "drag" ? 2 : 12), IntPtr.Zero);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_bridge != null && _bridge.Deleting)
            {
                if (MessageBox.Show(this, "Đang dọn dở. Dừng lại và thoát?", "HOLO Clean", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) e.Cancel = true;
            }
            if (!e.Cancel && _bridge != null) _bridge.CancelJob();
            base.OnFormClosing(e);
        }

        // Bỏ thanh tiêu đề nhưng giữ viền co giãn, bóng đổ và hiệu ứng thu phóng của Windows
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x83 && m.WParam != IntPtr.Zero)
            {
                RECT before = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                base.WndProc(ref m);
                RECT r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                r.T = before.T + (IsZoomed(Handle) ? GetSystemMetrics(33) + GetSystemMetrics(92) : 0);
                Marshal.StructureToPtr(r, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
