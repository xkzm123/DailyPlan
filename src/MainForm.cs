using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 亮色主窗：标准浅色标题栏 + 白色卡片列表，排版参考 WallpaperDeskClock。
    /// 头部是图标、标题与日期；中部是今日计时卡片；底部是学习记录/设置入口。
    /// 卡片仍整窗自绘，只在可见且秒数变化时重绘。
    /// </summary>
    sealed class MainForm : Form
    {
        const int VisibleRows = 3;

        sealed class RowHit
        {
            public RectangleF Rect;
            public string TimerId;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int L, T, R, B; }

        readonly AppContext app;
        float scale = 1f;
        int layoutDpi = 96;
        bool initialDpiHandled;
        readonly List<RowHit> rowHits = new List<RowHit>();
        readonly Timer uiTimer;
        Label lblFooterHint;
        SoftButton btnNotes, btnSettings;
        readonly Icon appIcon;

        Font fontTitle, fontName, fontTime, fontMeta, fontBadge, fontEmptyTitle, fontEmptyHint;
        SolidBrush brText, brSecondary, brMuted, brAccent, brAccentPale, brCream, brCreamInk, brTrack, brScrollTrack, brScrollThumb, brWhite;
        Pen penBorder, penAccentPale, penActive, penDone, penCircleIdle, penCircleDone;
        RectangleF viewportRect;
        long lastSignature = long.MinValue;
        int lastDay = -1;
        int scrollRow;
        int rowCount;
        int contentHeight;
        string hoverRowId;

        public MainForm(AppContext owner)
        {
            app = owner;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Text = "每日安排";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            appIcon = Theme.LoadAppIcon(64);
            try { Icon = appIcon; } catch { }

            // 内容区只保留图标 + 日期；窗口尺寸保持 420×444，继续压缩上下留白并把空间让给计时卡片：
            // 3 张卡片（3×110 + 2×8 = 346），更多计时器仍在列表内整行滚动。
            ClientSize = new Size((int)Math.Round(Px(420)), (int)Math.Round(Px(444)));
            // 标准标题栏窗体的 Width/Height 含非客户区，布局与自绘一律使用 ClientSize。
            viewportRect = new RectangleF(0, Px(50), ClientSize.Width, Px(346));

            BuildResources();
            BuildFooter();
            PositionBottomRight();

            uiTimer = new Timer();
            uiTimer.Interval = 250;
            uiTimer.Tick += OnUiTick;
            uiTimer.Start();
            UpdateFooterHint();
        }

        float Px(float value) { return value * scale; }

        void BuildResources()
        {
            fontTitle = Theme.Ui(Px(17f), FontStyle.Bold);
            fontName = Theme.Ui(Px(14.5f), FontStyle.Bold);
            fontTime = Theme.Mono(Px(37f), FontStyle.Bold);
            fontMeta = Theme.Ui(Px(11.5f), FontStyle.Regular);
            fontBadge = Theme.Ui(Px(11f), FontStyle.Bold);
            fontEmptyTitle = Theme.Ui(Px(16f), FontStyle.Bold);
            fontEmptyHint = Theme.Ui(Px(12f), FontStyle.Regular);

            brText = new SolidBrush(Theme.Text);
            brSecondary = new SolidBrush(Theme.Secondary);
            brMuted = new SolidBrush(Theme.Muted);
            brAccent = new SolidBrush(Theme.Accent);
            brAccentPale = new SolidBrush(Theme.AccentPale);
            brCream = new SolidBrush(Theme.Cream);
            brCreamInk = new SolidBrush(Theme.CreamInk);
            brTrack = new SolidBrush(Theme.Track);
            brScrollTrack = new SolidBrush(Theme.Track);
            brScrollThumb = new SolidBrush(Theme.AccentPale);
            brWhite = new SolidBrush(Color.White);

            penBorder = new Pen(Theme.Border, 1f);
            penAccentPale = new Pen(Theme.AccentPale, 1f);
            penActive = new Pen(Theme.Accent, 1.4f);
            penDone = new Pen(Theme.CreamBorder, 1.2f);
            penCircleIdle = new Pen(Theme.AccentBorder, 1.2f);
            penCircleDone = new Pen(Theme.CreamBorder, 1.2f);
        }

        void BuildFooter()
        {
            btnSettings = new SoftButton();
            btnSettings.Text = "设置";
            btnSettings.Primary = true;
            btnSettings.Click += delegate { app.ShowSettings(); };
            Controls.Add(btnSettings);

            btnNotes = new SoftButton();
            btnNotes.Text = "学习记录";
            btnNotes.Click += delegate { app.ShowNotes(); };
            Controls.Add(btnNotes);

            lblFooterHint = new Label();
            lblFooterHint.AutoSize = false;
            lblFooterHint.TextAlign = ContentAlignment.MiddleLeft;
            lblFooterHint.BackColor = Color.Transparent;
            lblFooterHint.ForeColor = Theme.Muted;
            lblFooterHint.UseMnemonic = false;
            Controls.Add(lblFooterHint);
            LayoutFooter();
        }

        void ReplaceControlFont(Control c, Font next)
        {
            if (c == null) return;
            Font old = c.Font;
            c.Font = next;
            if (ReferenceEquals(c.Font, old))
            {
                // WinForms 可能因为新旧字体等价而保留旧实例；此时不能释放仍在使用的旧字体。
                if (!ReferenceEquals(next, old)) { try { next.Dispose(); } catch { } }
                return;
            }
            if (old != null && !ReferenceEquals(old, Font)) { try { old.Dispose(); } catch { } }
        }

        void LayoutFooter()
        {
            if (btnSettings == null || btnNotes == null || lblFooterHint == null) return;
            int footerY = (int)Math.Round(ClientSize.Height - Px(34) - Px(8));
            int rightEdge = ClientSize.Width - (int)Math.Round(Px(16));
            int h = (int)Math.Round(Px(34));
            int wSettings = (int)Math.Round(Px(84));
            int wNotes = (int)Math.Round(Px(100));

            ReplaceControlFont(btnSettings, Theme.Ui(Px(13f), FontStyle.Regular));
            btnSettings.Size = new Size(wSettings, h);
            btnSettings.Location = new Point(rightEdge - wSettings, footerY);

            ReplaceControlFont(btnNotes, Theme.Ui(Px(13f), FontStyle.Regular));
            btnNotes.Size = new Size(wNotes, h);
            btnNotes.Location = new Point(btnSettings.Left - (int)Math.Round(Px(8)) - wNotes, footerY);

            ReplaceControlFont(lblFooterHint, Theme.Ui(Px(11.5f), FontStyle.Regular));
            lblFooterHint.Location = new Point((int)Math.Round(Px(20)), footerY);
            lblFooterHint.Size = new Size(Math.Max(10, btnNotes.Left - (int)Math.Round(Px(28))), h);
        }

        void PositionBottomRight()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - (int)Px(24), wa.Bottom - Height - (int)Px(24));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Modernize(this);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (initialDpiHandled) return;
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            layoutDpi = 96;
            scale = 1f;
            initialDpiHandled = true;
            if (dpi != 96)
            {
                ApplyDpi(dpi);
                PositionBottomRight();
            }
            else layoutDpi = dpi;
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            // 实际缩放由 WndProc 的 WM_DPICHANGED 统一接管，避免 .NET Framework 重复或半套缩放。
            base.OnDpiChanged(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0 && IsHandleCreated)
            {
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                Size before = ClientSize;
                base.WndProc(ref m);
                if (m.LParam != IntPtr.Zero && ClientSize == before)
                {
                    var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                    if (r.R > r.L && r.B > r.T) Location = new Point(r.L, r.T);
                }
                initialDpiHandled = true;
                ApplyDpi(newDpi);
                return;
            }
            base.WndProc(ref m);
        }

        void ApplyDpi(int newDpi)
        {
            if (newDpi <= 0) return;
            int old = layoutDpi > 0 ? layoutDpi : 96;
            float k = newDpi / (float)old;
            layoutDpi = newDpi;
            if (Math.Abs(k - 1f) < 0.02f) return;
            scale = Math.Max(0.5f, Math.Min(3f, newDpi / 96f));
            ApplyScaleForDpi();
        }

        void ApplyScaleForDpi()
        {
            SuspendLayout();
            try
            {
                // 主窗是整窗自绘：DPI 改变后不能只改 scale，必须把字体、画刷、画笔和缓存的可视区全部重建。
                DisposeDrawingResources();
                BuildResources();
                DpiForm.SetExactClientSize(this, new Size((int)Math.Round(Px(420)), (int)Math.Round(Px(444))));
                viewportRect = new RectangleF(0, Px(50), ClientSize.Width, Px(346));
                LayoutFooter();
                int maxRow = MaxScrollRow();
                if (scrollRow < 0) scrollRow = 0;
                if (scrollRow > maxRow) scrollRow = maxRow;
            }
            finally { ResumeLayout(true); }
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            lastSignature = long.MinValue;
            UpdateFooterHint();
            Invalidate();
        }

        void UpdateFooterHint()
        {
            if (lblFooterHint == null || lblFooterHint.IsDisposed) return;
            bool running = app.Core.IsRunning;
            string text = running ? "计时进行中" : "准备开始";
            if (lblFooterHint.Text != text)
            {
                lblFooterHint.Text = text;
                lblFooterHint.ForeColor = running ? Theme.Accent : Theme.Muted;
            }
        }

        void OnUiTick(object sender, EventArgs e)
        {
            if (!Visible) return;
            DateTime now = DateTime.UtcNow;
            long sig = app.Core.GetDisplaySignature(now);
            int day = DateTime.Today.DayOfYear + DateTime.Today.Year * 1000;
            if (sig != lastSignature || day != lastDay)
            {
                lastSignature = sig;
                lastDay = day;
                UpdateFooterHint();
                Invalidate();
            }
        }

        void FillRounded(Graphics g, Brush brush, RectangleF rect, float radius)
        {
            using (GraphicsPath path = Theme.RoundedRect(rect, radius)) g.FillPath(brush, path);
        }

        void DrawRounded(Graphics g, Pen pen, RectangleF rect, float radius)
        {
            using (GraphicsPath path = Theme.RoundedRect(rect, radius)) g.DrawPath(pen, path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            List<TimerDisplay> rows = app.Core.GetDisplay(DateTime.UtcNow);
            DrawHeader(g);

            rowHits.Clear();
            float rowHeight = Px(110);
            float pitch = Px(118);
            rowCount = rows.Count;
            contentHeight = rows.Count == 0 ? 0 : (int)Math.Ceiling(rows.Count * pitch - Px(10));
            int maxRow = MaxScrollRow();
            if (scrollRow < 0) scrollRow = 0;
            if (scrollRow > maxRow) scrollRow = maxRow;

            if (rows.Count == 0)
            {
                DrawEmpty(g);
                return;
            }

            GraphicsState state = g.Save();
            g.SetClip(viewportRect);
            // 按整行滚动：每次只绘制完整落在 3 行可视区内的卡片。
            // TextRenderer 走 GDI，不能可靠服从 GDI+ 的 SetClip；如果绘制半行，文字会越过裁剪区
            // 叠到页头或底栏上。整行步进后上下都不会出现半截卡片。
            float y = viewportRect.Top - scrollRow * pitch;
            foreach (TimerDisplay row in rows)
            {
                RectangleF rect = new RectangleF(Px(16), y, ClientSize.Width - Px(32), rowHeight);
                bool fullyInside = rect.Top >= viewportRect.Top - 0.5f && rect.Bottom <= viewportRect.Bottom + 0.5f;
                if (fullyInside)
                {
                    DrawRow(g, row, rect);
                    rowHits.Add(new RowHit { Rect = rect, TimerId = row.Id });
                }
                y += pitch;
            }
            g.Restore(state);

            if (maxRow > 0)
            {
                float trackX = ClientSize.Width - Px(10);
                float trackTop = viewportRect.Top + Px(4);
                float trackH = viewportRect.Height - Px(8);
                float thumbH = Math.Max(Px(36), trackH * viewportRect.Height / Math.Max(1, contentHeight));
                float t = scrollRow / (float)maxRow;
                float thumbY = trackTop + (trackH - thumbH) * t;
                FillRounded(g, brScrollTrack, new RectangleF(trackX, trackTop, Px(4), trackH), Px(2));
                FillRounded(g, brScrollThumb, new RectangleF(trackX, thumbY, Px(4), thumbH), Px(2));
            }
        }

        void DrawHeader(Graphics g)
        {
            // 与桌面/托盘使用同一张新图标（浅蓝阴影 + 奶油表盘 + 白色高光）。
            Rectangle iconRect = new Rectangle((int)Math.Round(Px(19)), (int)Math.Round(Px(6)), (int)Math.Round(Px(38)), (int)Math.Round(Px(38)));
            if (appIcon != null)
            {
                try { g.DrawIcon(appIcon, iconRect); } catch { }
            }

            // 只保留图标和日期，不再显示“每日安排 / 今日计时 / 共 N 项”等页头文字。
            string date = TimeUtil.FormatChineseDate(DateTime.Today, false);
            Rectangle dateRect = new Rectangle((int)Math.Round(Px(68)), (int)Math.Round(Px(10)), (int)Math.Round(Px(280)), (int)Math.Round(Px(30)));
            TextRenderer.DrawText(g, date, fontTitle, dateRect, Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        void DrawEmpty(Graphics g)
        {
            float cx = ClientSize.Width / 2f;
            float cy = viewportRect.Top + viewportRect.Height * 0.36f;
            float d = Px(92);
            using (var bg = new SolidBrush(Theme.AccentSoft))
                g.FillEllipse(bg, cx - d / 2f, cy - d / 2f, d, d);
            if (appIcon != null)
            {
                try
                {
                    int id = (int)Math.Round(Px(66));
                    g.DrawIcon(appIcon, new Rectangle((int)Math.Round(cx - id / 2f), (int)Math.Round(cy - id / 2f), id, id));
                }
                catch { }
            }

            Rectangle titleRect = new Rectangle(0, (int)Math.Round(cy + Px(64)), ClientSize.Width, (int)Math.Round(Px(28)));
            TextRenderer.DrawText(g, "今天还没有计时器", fontEmptyTitle, titleRect, Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Rectangle hintRect = new Rectangle((int)Math.Round(Px(16)), (int)Math.Round(cy + Px(96)), (int)Math.Round(ClientSize.Width - Px(32)), (int)Math.Round(Px(24)));
            TextRenderer.DrawText(g, "到「设置」添加第一个计时器，或恢复已归档的计时器", fontEmptyHint, hintRect, Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        void DrawRow(Graphics g, TimerDisplay row, RectangleF rect)
        {
            bool active = row.Running;
            bool completed = row.Completed;
            bool hover = hoverRowId == row.Id;

            Color fill, border;
            if (active)
            {
                fill = hover ? Theme.AccentSoftHover : Theme.AccentSoft;
                border = Theme.Accent;
            }
            else if (completed)
            {
                fill = hover ? Theme.CreamHover : Theme.CreamSoft;
                border = Theme.CreamBorder;
            }
            else
            {
                fill = hover ? Theme.CardHover : Theme.Card;
                border = hover ? Theme.AccentPale : Theme.Border;
            }

            float radius = Px(12);
            using (var b = new SolidBrush(fill)) FillRounded(g, b, rect, radius);
            using (var p = new Pen(border, active ? 1.4f : 1f)) DrawRounded(g, p, rect, radius);

            if (active)
            {
                using (var b = new SolidBrush(Theme.Accent))
                    FillRounded(g, b, new RectangleF(rect.X + Px(11), rect.Y + Px(22), Px(3), rect.Height - Px(44)), Px(1.5f));
            }

            float left = rect.X + Px(24);
            float right = rect.Right - Px(18);

            // 右上角状态胶囊：计时中=深蓝，已达标=奶油色。
            string pillText = null;
            bool pillDone = false;
            if (completed) { pillText = "已达标"; pillDone = true; }
            else if (active) { pillText = "计时中"; }

            float metaRight = right;
            if (pillText != null)
            {
                Size ts = TextRenderer.MeasureText(pillText, fontBadge, new Size(400, 200), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                float pillW = ts.Width + Px(18);
                // 胶囊底边与右侧圆形按钮之间保留 4px 空隙，不再相接。
                float pillH = Px(20);
                RectangleF pill = new RectangleF(right - pillW, rect.Y + Px(12), pillW, pillH);
                using (var pb = new SolidBrush(pillDone ? Theme.Cream : Theme.Accent))
                    FillRounded(g, pb, pill, pillH / 2f);
                TextRenderer.DrawText(g, pillText, fontBadge, Rectangle.Round(pill), pillDone ? Theme.CreamInk : Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                metaRight = pill.X - Px(8);
            }

            int metaW = (int)Math.Ceiling(Px(112));
            Rectangle metaRect = new Rectangle((int)Math.Round(metaRight - metaW), (int)Math.Round(rect.Y + Px(14)), metaW, (int)Math.Round(Px(20)));
            TextRenderer.DrawText(g, "目标 " + TimeUtil.FormatDuration(row.TargetSec), fontMeta, metaRect, Theme.Secondary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            int nameW = Math.Max(10, (int)Math.Round(metaRight - Px(10) - left));
            Rectangle nameRect = new Rectangle((int)Math.Round(left), (int)Math.Round(rect.Y + Px(12)), nameW, (int)Math.Round(Px(24)));
            TextRenderer.DrawText(g, row.Name, fontName, nameRect, Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            float d = Px(46);
            float cx = rect.Right - Px(22) - d / 2f;
            float cy = rect.Y + Px(60);
            RectangleF circle = new RectangleF(cx - d / 2f, cy - d / 2f, d, d);

            Rectangle timeRect = new Rectangle((int)Math.Round(left), (int)Math.Round(rect.Y + Px(35)), (int)Math.Round(circle.X - left - Px(8)), (int)Math.Round(Px(50)));
            Color timeColor = active ? Theme.Accent : (completed ? Theme.CreamInk : Theme.Text);
            TextRenderer.DrawText(g, TimeUtil.FormatDuration(row.ElapsedSec), fontTime, timeRect, timeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            if (active)
            {
                using (var b = new SolidBrush(hover ? Theme.AccentHover : Theme.Accent))
                    g.FillEllipse(b, circle);
                float bw = Px(4.5f);
                float bh = Px(15);
                float gap = Px(5);
                using (var b = new SolidBrush(Color.White))
                {
                    FillRounded(g, b, new RectangleF(cx - gap / 2f - bw, cy - bh / 2f, bw, bh), Px(1.5f));
                    FillRounded(g, b, new RectangleF(cx + gap / 2f, cy - bh / 2f, bw, bh), Px(1.5f));
                }
            }
            else
            {
                Color circleFill, triColor;
                Pen circlePen;
                if (completed)
                {
                    circleFill = hover ? Theme.CreamHover : Theme.CreamSoft;
                    triColor = Theme.CreamInk;
                    circlePen = penCircleDone;
                }
                else
                {
                    circleFill = hover ? Theme.AccentSoft : Theme.Card;
                    triColor = Theme.Accent;
                    circlePen = hover ? penActive : penCircleIdle;
                }
                using (var b = new SolidBrush(circleFill)) g.FillEllipse(b, circle);
                g.DrawEllipse(circlePen, circle);
                using (var b = new SolidBrush(triColor))
                {
                    PointF[] tri =
                    {
                        new PointF(cx - Px(4f), cy - Px(7.5f)),
                        new PointF(cx - Px(4f), cy + Px(7.5f)),
                        new PointF(cx + Px(8.5f), cy)
                    };
                    g.FillPolygon(b, tri);
                }
            }

            float tx = left;
            float tw = rect.Right - Px(22) - tx;
            float ty = rect.Y + rect.Height - Px(15);
            Color trackColor = active ? Color.FromArgb(209, 229, 238) : (completed ? Color.FromArgb(244, 232, 201) : Theme.Track);
            using (var b = new SolidBrush(trackColor))
                FillRounded(g, b, new RectangleF(tx, ty, tw, Px(4)), Px(2));
            double ratio = row.TargetSec > 0 ? row.ElapsedSec / (double)row.TargetSec : 0;
            if (ratio < 0) ratio = 0;
            if (ratio > 1.0) ratio = 1.0;
            if (ratio > 0)
            {
                Color barColor = completed ? Theme.CreamProgress : (active ? Theme.Accent : Theme.AccentPale);
                using (var b = new SolidBrush(barColor))
                    FillRounded(g, b, new RectangleF(tx, ty, (float)(tw * ratio), Px(4)), Px(2));
            }
        }

        int MaxScrollRow()
        {
            // 恰好 3 张卡片时 maxRow=0，不产生滚动条；第 4 个及以后按整行滚动。
            return Math.Max(0, rowCount - VisibleRows);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int max = MaxScrollRow();
            if (max > 0 && e.Delta != 0)
            {
                int notches = Math.Max(1, Math.Abs(e.Delta) / 120);
                scrollRow += e.Delta < 0 ? notches : -notches;
                if (scrollRow < 0) scrollRow = 0;
                if (scrollRow > max) scrollRow = max;
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            PointF p = new PointF(e.X, e.Y);
            foreach (RowHit hit in rowHits)
            {
                if (hit.Rect.Contains(p)) { app.ToggleTimer(hit.TimerId); return; }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            PointF p = new PointF(e.X, e.Y);
            string rowId = null;
            foreach (RowHit hit in rowHits) if (hit.Rect.Contains(p)) { rowId = hit.TimerId; break; }
            if (rowId != hoverRowId)
            {
                hoverRowId = rowId;
                Invalidate();
            }
            Cursor = rowId != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverRowId != null)
            {
                hoverRowId = null;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        }

        void DisposeDrawingResources()
        {
            DisposeOne(fontTitle); fontTitle = null;
            DisposeOne(fontName); fontName = null;
            DisposeOne(fontTime); fontTime = null;
            DisposeOne(fontMeta); fontMeta = null;
            DisposeOne(fontBadge); fontBadge = null;
            DisposeOne(fontEmptyTitle); fontEmptyTitle = null;
            DisposeOne(fontEmptyHint); fontEmptyHint = null;
            DisposeOne(brText); brText = null;
            DisposeOne(brSecondary); brSecondary = null;
            DisposeOne(brMuted); brMuted = null;
            DisposeOne(brAccent); brAccent = null;
            DisposeOne(brAccentPale); brAccentPale = null;
            DisposeOne(brCream); brCream = null;
            DisposeOne(brCreamInk); brCreamInk = null;
            DisposeOne(brTrack); brTrack = null;
            DisposeOne(brScrollTrack); brScrollTrack = null;
            DisposeOne(brScrollThumb); brScrollThumb = null;
            DisposeOne(brWhite); brWhite = null;
            DisposeOne(penBorder); penBorder = null;
            DisposeOne(penAccentPale); penAccentPale = null;
            DisposeOne(penActive); penActive = null;
            DisposeOne(penDone); penDone = null;
            DisposeOne(penCircleIdle); penCircleIdle = null;
            DisposeOne(penCircleDone); penCircleDone = null;
        }

        static void DisposeOne(IDisposable d)
        {
            if (d == null) return;
            try { d.Dispose(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (uiTimer != null) { uiTimer.Stop(); uiTimer.Dispose(); }
                DisposeDrawingResources();
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }
    }
}
