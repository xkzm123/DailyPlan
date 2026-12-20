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
    /// 底部一个通栏主按钮。窗体外边距与卡片到按钮的间距收紧到 10px，五行数据紧凑地铺在卡片内。
    /// 每秒刷新 PID、CPU、专用工作集、线程数、运行时长。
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

        [StructLayout(LayoutKind.Sequential)]
        struct FILETIME { public uint Low; public uint High; }

        [StructLayout(LayoutKind.Sequential)]
        struct THREADENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ThreadID;
            public uint th32OwnerProcessID;
            public int tpBasePri;
            public int tpDeltaPri;
            public uint dwFlags;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessTimes(IntPtr hProcess, out FILETIME creation, out FILETIME exit, out FILETIME kernel, out FILETIME user);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentProcessId();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool Thread32First(IntPtr snapshot, ref THREADENTRY32 entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool Thread32Next(IntPtr snapshot, ref THREADENTRY32 entry);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        readonly Icon appIcon;
        readonly Font uiFont, monoFont;
        readonly Label lblPid, lblCpu, lblMem, lblThreads, lblUptime;
        readonly Timer timer;
        readonly int pid;
        readonly string pidText;
        int lastThreads = -1;
        string lastThreadsText;
        long lastCpuTicks;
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
            ClientSize = new Size(320, 302);
            DoubleBuffered = true;
            appIcon = Theme.LoadAppIcon(32);
            try { Icon = appIcon; } catch { }

            uiFont = Theme.Ui(13.5f, FontStyle.Regular);
            monoFont = Theme.Mono(17f, FontStyle.Bold);
            Font = uiFont;

            Card card = new Card();
            card.Location = new Point(10, 10);
            card.Size = new Size(300, 234);
            Controls.Add(card);

            int y = 16;
            lblPid = AddRow(card, "进程 ID", ref y);
            lblCpu = AddRow(card, "CPU 占用", ref y);
            lblMem = AddRow(card, "内存占用", ref y);
            lblThreads = AddRow(card, "线程数", ref y);
            lblUptime = AddRow(card, "运行时长", ref y);

            SoftButton btnClose = new SoftButton();
            btnClose.Text = "关闭";
            btnClose.Primary = true;
            btnClose.Font = Theme.Ui(13f, FontStyle.Regular);
            btnClose.Location = new Point(10, 254);
            btnClose.Size = new Size(300, 38);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            pid = (int)GetCurrentProcessId();
            pidText = pid.ToString(CultureInfo.InvariantCulture);
            lblPid.Text = pidText;
            lastCpuTicks = ReadCpuTicks();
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
            value.Size = new Size(160, 26);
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
                DateTime now = DateTime.Now;
                long cpuTicks = ReadCpuTicks();
                double ms = Math.Max(1, (now - lastSample).TotalMilliseconds);
                double pct = (cpuTicks - lastCpuTicks) / 10000.0 / ms / Environment.ProcessorCount * 100.0;
                if (pct < 0) pct = 0;
                lastCpuTicks = cpuTicks;
                lastSample = now;

                if (lblPid.Text != pidText) lblPid.Text = pidText;
                lblCpu.Text = pct.ToString("0.0", CultureInfo.InvariantCulture) + " %";
                lblMem.Text = PrivateWorkingSetMb().ToString("0.0", CultureInfo.InvariantCulture) + " MB";
                int threads = CountThreads();
                if (threads <= 0) throw new InvalidOperationException("thread count unavailable");
                if (threads != lastThreads)
                {
                    lastThreads = threads;
                    lastThreadsText = threads.ToString(CultureInfo.InvariantCulture);
                }
                if (lblThreads.Text != lastThreadsText) lblThreads.Text = lastThreadsText;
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

        static long ToTicks(FILETIME ft)
        {
            return (long)(((ulong)ft.High << 32) | ft.Low);
        }

        long ReadCpuTicks()
        {
            FILETIME creation, exit, kernel, user;
            if (!GetProcessTimes(Native.GetCurrentProcess(), out creation, out exit, out kernel, out user))
                throw new InvalidOperationException("GetProcessTimes failed");
            return ToTicks(kernel) + ToTicks(user);
        }

        int CountThreads()
        {
            IntPtr snapshot = CreateToolhelp32Snapshot(0x00000004, 0);
            if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return -1;
            try
            {
                var entry = new THREADENTRY32();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(THREADENTRY32));
                int count = 0;
                if (Thread32First(snapshot, ref entry))
                {
                    do
                    {
                        if (entry.th32OwnerProcessID == (uint)pid) count++;
                    } while (Thread32Next(snapshot, ref entry));
                }
                return count;
            }
            finally { CloseHandle(snapshot); }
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
            try
            {
                using (Process p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 / 1048576.0;
            }
            catch { return 0; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (timer != null) { timer.Stop(); timer.Dispose(); } } catch { }
                if (uiFont != null) uiFont.Dispose();
                if (monoFont != null) monoFont.Dispose();
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }
    }
}
