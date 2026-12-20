using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 运行状态：排版参考 WallpaperDeskClock 的 StatsForm —— 浅色底、单张白色卡片、标签在左/大号等宽数字在右，
    /// 底部一个通栏主按钮。每秒刷新 PID、CPU、专用工作集、线程数、运行时长。
    /// </summary>
    sealed class StatsForm : DpiForm
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORY_COUNTERS
        {
            public uint cb;
            public uint PageFaultCount;
            public IntPtr PeakWorkingSetSize;
            public IntPtr WorkingSetSize;
            public IntPtr QuotaPeakPagedPoolUsage;
            public IntPtr QuotaPagedPoolUsage;
            public IntPtr QuotaPeakNonPagedPoolUsage;
            public IntPtr QuotaNonPagedPoolUsage;
            public IntPtr PagefileUsage;
            public IntPtr PeakPagefileUsage;
            public IntPtr PrivateUsage;
            public IntPtr PrivateWorkingSetSize;
            public IntPtr SharedWorkingSetSize;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool GetProcessMemoryInfo(IntPtr hProcess, ref MEMORY_COUNTERS counters, int cb);

        readonly Icon appIcon;
        readonly Font uiFont, monoFont, smallFont;
        readonly Label lblPid, lblCpu, lblMem, lblThreads, lblUptime;
        readonly Timer timer;
        readonly Process proc;
        TimeSpan lastCpu;
        DateTime lastSample;

        public StatsForm(AppContext owner)
        {
            Text = "运行状态 · 每日安排";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(340, 356);
            DoubleBuffered = true;
            appIcon = Theme.LoadAppIcon(32);
            try { Icon = appIcon; } catch { }

            uiFont = Theme.Ui(13.5f, FontStyle.Regular);
            monoFont = Theme.Mono(17f, FontStyle.Bold);
            smallFont = Theme.Ui(11.5f, FontStyle.Regular);
            Font = uiFont;

            Card card = new Card();
            card.Location = new Point(16, 16);
            card.Size = new Size(308, 240);
            Controls.Add(card);

            int y = 18;
            lblPid = AddRow(card, "进程 ID", ref y);
            lblCpu = AddRow(card, "CPU 占用", ref y);
            lblMem = AddRow(card, "内存占用", ref y);
            lblThreads = AddRow(card, "线程数", ref y);
            lblUptime = AddRow(card, "运行时长", ref y);

            Label note = MakeLabel("内存口径：任务管理器“内存”列（专用工作集）", 20, 268, 302, 18, smallFont, Theme.Muted);
            Controls.Add(note);

            SoftButton btnClose = new SoftButton();
            btnClose.Text = "关闭";
            btnClose.Primary = true;
            btnClose.Font = Theme.Ui(13f, FontStyle.Regular);
            btnClose.Location = new Point(16, 302);
            btnClose.Size = new Size(308, 38);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            proc = Process.GetCurrentProcess();
            lastCpu = proc.TotalProcessorTime;
            lastSample = DateTime.Now;
            timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate { Sample(); };
            timer.Start();
            Sample();
        }

        Label MakeLabel(string text, int x, int y, int w, int h, Font font, Color color)
        {
            var l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.Size = new Size(w, h);
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.BackColor = Color.Transparent;
            l.ForeColor = color;
            l.Font = font;
            return l;
        }

        Label AddRow(Control parent, string title, ref int y)
        {
            Label name = MakeLabel(title, 18, y, 104, 26, uiFont, Theme.Secondary);
            parent.Controls.Add(name);
            var value = new Label();
            value.AutoSize = false;
            value.Location = new Point(122, y);
            value.Size = new Size(150, 26);
            value.TextAlign = ContentAlignment.MiddleRight;
            value.BackColor = Color.Transparent;
            value.ForeColor = Theme.Text;
            value.Font = monoFont;
            value.Text = "-";
            parent.Controls.Add(value);
            y += 44;
            return value;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Modernize(this);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        }

        void Sample()
        {
            try
            {
                proc.Refresh();
                DateTime now = DateTime.Now;
                TimeSpan cpu = proc.TotalProcessorTime;
                double ms = Math.Max(1, (now - lastSample).TotalMilliseconds);
                double pct = (cpu - lastCpu).TotalMilliseconds / ms / Environment.ProcessorCount * 100.0;
                if (pct < 0) pct = 0;
                lastCpu = cpu;
                lastSample = now;

                lblPid.Text = proc.Id.ToString(CultureInfo.InvariantCulture);
                lblCpu.Text = pct.ToString("0.0", CultureInfo.InvariantCulture) + " %";
                lblMem.Text = PrivateWorkingSetMb().ToString("0.0", CultureInfo.InvariantCulture) + " MB";
                lblThreads.Text = proc.Threads.Count.ToString(CultureInfo.InvariantCulture);
                TimeSpan up = DateTime.Now - AppContext.StartedAt;
                if (up < TimeSpan.Zero) up = TimeSpan.Zero;
                up = TimeSpan.FromTicks(up.Ticks % TimeSpan.TicksPerDay);
                lblUptime.Text = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
                    (int)up.TotalHours, up.Minutes, up.Seconds);
            }
            catch
            {
                lblPid.Text = lblCpu.Text = lblMem.Text = lblThreads.Text = lblUptime.Text = "N/A";
            }
        }

        double PrivateWorkingSetMb()
        {
            try
            {
                var c = new MEMORY_COUNTERS();
                c.cb = (uint)Marshal.SizeOf(typeof(MEMORY_COUNTERS));
                if (GetProcessMemoryInfo(Native.GetCurrentProcess(), ref c, (int)c.cb))
                {
                    long ws = c.PrivateWorkingSetSize.ToInt64();
                    if (ws > 0) return ws / 1048576.0;
                    long pu = c.PrivateUsage.ToInt64();
                    if (pu > 0) return pu / 1048576.0;
                }
            }
            catch { }
            try { return proc.PrivateMemorySize64 / 1048576.0; } catch { return 0; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (timer != null) { timer.Stop(); timer.Dispose(); } } catch { }
                try { if (proc != null) proc.Dispose(); } catch { }
                if (uiFont != null) uiFont.Dispose();
                if (monoFont != null) monoFont.Dispose();
                if (smallFont != null) smallFont.Dispose();
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }
    }
}
