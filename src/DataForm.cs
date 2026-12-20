using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 数据查看：直接查看每天每个计时器的累计时间、目标与完成度，
    /// 以及每一段在暂停时保存下来的计时片段（起止时刻 + 时长），下方只读预览当天学习记录。
    /// </summary>
    sealed class DataForm : DpiForm
    {
        readonly AppContext app;
        readonly Icon appIcon;
        Font uiFont, titleFont, dateFont, nameFont, bigFont, monoFont, smallFont, sectionFont, smallBoldFont;
        readonly Label lblDate, lblEmptySegments, lblFooterHint;
        readonly ListBox lstTotals, lstSegments;
        readonly TextBox txtNotes;
        readonly SoftButton btnNext;
        readonly Timer refreshTimer;
        List<DayTimerRow> rows = new List<DayTimerRow>();
        List<TimerSegment> segments = new List<TimerSegment>();
        DateTime selectedDate;
        long lastSignature = long.MinValue;
        int lastTodayStamp = -1;
        long lastStateRevision = -1;
        string lastActiveId;
        long lastNotesStamp = long.MinValue;

        public DataForm(AppContext owner)
        {
            app = owner;
            Text = "数据查看 · 每日安排";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(840, 672);
            DoubleBuffered = true;
            appIcon = Theme.LoadAppIcon(32);
            try { Icon = appIcon; } catch { }

            uiFont = Theme.Ui(13.5f, FontStyle.Regular);
            titleFont = Theme.Ui(17f, FontStyle.Bold);
            dateFont = Theme.Ui(15f, FontStyle.Bold);
            nameFont = Theme.Ui(13.5f, FontStyle.Bold);
            bigFont = Theme.Mono(23f, FontStyle.Bold);
            monoFont = Theme.Mono(13f, FontStyle.Bold);
            smallFont = Theme.Ui(11.5f, FontStyle.Regular);
            sectionFont = Theme.Ui(11.5f, FontStyle.Bold);
            smallBoldFont = Theme.Ui(12f, FontStyle.Bold);
            Font = uiFont;

            // 页头
            LogoBox logo = new LogoBox(appIcon, 34);
            logo.Location = new Point(20, 16);
            Controls.Add(logo);
            Controls.Add(MakeLabel("数据查看", 64, 12, 200, 26, titleFont, Theme.Text));
            Controls.Add(MakeLabel("每日计时总览与学习时间段", 65, 37, 360, 18, smallFont, Theme.Muted));

            // 日期导航
            Card navCard = new Card();
            navCard.Location = new Point(16, 72);
            navCard.Size = new Size(808, 60);
            Controls.Add(navCard);

            lblDate = new Label();
            lblDate.AutoSize = false;
            lblDate.Location = new Point(18, 0);
            lblDate.Size = new Size(420, 60);
            lblDate.TextAlign = ContentAlignment.MiddleLeft;
            lblDate.BackColor = Color.Transparent;
            lblDate.ForeColor = Theme.Text;
            lblDate.Font = dateFont;
            navCard.Controls.Add(lblDate);

            SoftButton btnPrev = MakeButton("前一天", 544, 14, 84, 32, false, false);
            SoftButton btnToday = MakeButton("今天", 636, 14, 64, 32, false, false);
            btnNext = MakeButton("后一天", 708, 14, 84, 32, false, false);
            btnPrev.Click += delegate { ChangeDay(-1); };
            btnToday.Click += delegate { ChangeDay(0); };
            btnNext.Click += delegate { ChangeDay(1); };
            navCard.Controls.Add(btnPrev);
            navCard.Controls.Add(btnToday);
            navCard.Controls.Add(btnNext);

            // 左侧：每个计时器的累计时间/目标/完成度
            Card totalsCard = new Card();
            totalsCard.Location = new Point(16, 144);
            totalsCard.Size = new Size(272, 460);
            Controls.Add(totalsCard);
            totalsCard.Controls.Add(MakeLabel("计时总览", 18, 11, 120, 18, sectionFont, Theme.Secondary));
            Label totalsHint = MakeLabel("实际累计时间", 150, 11, 104, 18, smallFont, Theme.Muted);
            totalsHint.TextAlign = ContentAlignment.MiddleRight;
            totalsCard.Controls.Add(totalsHint);

            lstTotals = new ListBox();
            lstTotals.Location = new Point(12, 38);
            lstTotals.Size = new Size(248, 408);
            lstTotals.BackColor = Theme.Card;
            lstTotals.ForeColor = Theme.Text;
            lstTotals.BorderStyle = BorderStyle.None;
            lstTotals.Font = uiFont;
            lstTotals.DrawMode = DrawMode.OwnerDrawFixed;
            lstTotals.ItemHeight = 76;
            lstTotals.IntegralHeight = false;
            lstTotals.SelectionMode = SelectionMode.None;
            lstTotals.TabStop = false;
            lstTotals.DrawItem += DrawTotalItem;
            totalsCard.Controls.Add(lstTotals);

            // 右上：每一段计时片段
            Card segCard = new Card();
            segCard.Location = new Point(300, 144);
            segCard.Size = new Size(524, 300);
            Controls.Add(segCard);
            segCard.Controls.Add(MakeLabel("计时片段", 18, 11, 120, 18, sectionFont, Theme.Secondary));
            Label segHint = MakeLabel("暂停时保存一段", 320, 11, 186, 18, smallFont, Theme.Muted);
            segHint.TextAlign = ContentAlignment.MiddleRight;
            segCard.Controls.Add(segHint);

            lstSegments = new ListBox();
            lstSegments.Location = new Point(12, 38);
            lstSegments.Size = new Size(500, 248);
            lstSegments.BackColor = Theme.Card;
            lstSegments.ForeColor = Theme.Text;
            lstSegments.BorderStyle = BorderStyle.None;
            lstSegments.Font = uiFont;
            lstSegments.DrawMode = DrawMode.OwnerDrawFixed;
            lstSegments.ItemHeight = 40;
            lstSegments.IntegralHeight = false;
            lstSegments.SelectionMode = SelectionMode.None;
            lstSegments.TabStop = false;
            lstSegments.DrawItem += DrawSegmentItem;
            segCard.Controls.Add(lstSegments);

            lblEmptySegments = new Label();
            lblEmptySegments.AutoSize = false;
            lblEmptySegments.Location = new Point(12, 38);
            lblEmptySegments.Size = new Size(500, 248);
            lblEmptySegments.TextAlign = ContentAlignment.MiddleCenter;
            lblEmptySegments.BackColor = Color.Transparent;
            lblEmptySegments.ForeColor = Theme.Muted;
            lblEmptySegments.Font = uiFont;
            lblEmptySegments.Text = "这一天还没有已保存的计时片段。";
            segCard.Controls.Add(lblEmptySegments);

            // 右下：学习记录只读预览
            Card notesCard = new Card();
            notesCard.Location = new Point(300, 456);
            notesCard.Size = new Size(524, 148);
            Controls.Add(notesCard);
            notesCard.Controls.Add(MakeLabel("学习记录", 18, 11, 120, 18, sectionFont, Theme.Secondary));
            Label notesHint = MakeLabel("只读预览", 380, 11, 126, 18, smallFont, Theme.Muted);
            notesHint.TextAlign = ContentAlignment.MiddleRight;
            notesCard.Controls.Add(notesHint);

            FieldBox notesBox = new FieldBox();
            notesBox.Location = new Point(18, 38);
            notesBox.Size = new Size(488, 96);
            notesCard.Controls.Add(notesBox);

            txtNotes = new TextBox();
            txtNotes.Location = new Point(12, 8);
            txtNotes.Size = new Size(464, 80);
            txtNotes.Multiline = true;
            txtNotes.ReadOnly = true;
            txtNotes.ScrollBars = ScrollBars.Vertical;
            txtNotes.WordWrap = true;
            txtNotes.BorderStyle = BorderStyle.None;
            txtNotes.BackColor = Theme.InputBg;
            txtNotes.ForeColor = Theme.Text;
            txtNotes.Font = uiFont;
            txtNotes.TabStop = false;
            notesBox.Controls.Add(txtNotes);

            // 底部
            lblFooterHint = MakeLabel("每次暂停保存一个时间段", 20, 620, 560, 36, smallFont, Theme.Muted);
            Controls.Add(lblFooterHint);
            SoftButton btnClose = MakeButton("关闭", 720, 620, 104, 36, true, false);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            selectedDate = DateTime.Today;
            RefreshData();

            refreshTimer = new Timer();
            refreshTimer.Interval = 1000;
            refreshTimer.Tick += delegate { OnRefreshTick(); };
            refreshTimer.Start();
        }

        protected override void OnDpiScaleApplied(float scale)
        {
            ReplaceFont(ref uiFont, Theme.Ui(13.5f * scale, FontStyle.Regular));
            ReplaceFont(ref titleFont, Theme.Ui(17f * scale, FontStyle.Bold));
            ReplaceFont(ref dateFont, Theme.Ui(15f * scale, FontStyle.Bold));
            ReplaceFont(ref nameFont, Theme.Ui(13.5f * scale, FontStyle.Bold));
            ReplaceFont(ref bigFont, Theme.Mono(23f * scale, FontStyle.Bold));
            ReplaceFont(ref monoFont, Theme.Mono(13f * scale, FontStyle.Bold));
            ReplaceFont(ref smallFont, Theme.Ui(11.5f * scale, FontStyle.Regular));
            ReplaceFont(ref sectionFont, Theme.Ui(11.5f * scale, FontStyle.Bold));
            ReplaceFont(ref smallBoldFont, Theme.Ui(12f * scale, FontStyle.Bold));
            if (lstTotals != null) lstTotals.ItemHeight = Math.Max(1, (int)Math.Round(76f * scale));
            if (lstSegments != null) lstSegments.ItemHeight = Math.Max(1, (int)Math.Round(40f * scale));
        }

        static void ReplaceFont(ref Font field, Font next)
        {
            Font old = field;
            field = next;
            if (old != null) { try { old.Dispose(); } catch { } }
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

        SoftButton MakeButton(string text, int x, int y, int w, int h, bool primary, bool danger)
        {
            var b = new SoftButton();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.Primary = primary;
            b.Danger = danger;
            b.Font = Theme.Ui(13f, FontStyle.Regular);
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Modernize(this);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (IsHandleCreated && Visible) RefreshData();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
        }

        void ChangeDay(int delta)
        {
            DateTime target = delta == 0 ? DateTime.Today : selectedDate.AddDays(delta);
            if (target > DateTime.Today) target = DateTime.Today;
            if (target == selectedDate) return;
            selectedDate = target.Date;
            RefreshData();
        }

        void OnRefreshTick()
        {
            if (!Visible || selectedDate.Date != DateTime.Today) return;
            DateTime now = DateTime.UtcNow;
            long sig = app.Core.GetDisplaySignature(now);
            int stamp = DateTime.Today.DayOfYear + DateTime.Today.Year * 1000;
            if (sig == lastSignature && stamp == lastTodayStamp) return;
            string activeId = app.Core.ActiveTimerId;
            if (stamp != lastTodayStamp || app.Core.StateRevision != lastStateRevision || activeId != lastActiveId)
            {
                RefreshData();
                return;
            }
            UpdateLiveData(now, sig);
        }

        /// <summary>计时运行中的每秒刷新：只更新累计秒数、进行中片段和真正变化的学习记录预览，不重读日志/不重建列表。</summary>
        void UpdateLiveData(DateTime now, long signature)
        {
            string dayKey = selectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            bool liveDay = string.Equals(dayKey, app.Core.TodayKey, StringComparison.Ordinal);
            bool totalsChanged = false;
            if (liveDay)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    DayTimerRow r = rows[i];
                    long elapsed = app.Core.GetElapsed(r.Id, now);
                    if (r.ElapsedSec != elapsed)
                    {
                        r.ElapsedSec = elapsed;
                        totalsChanged = true;
                    }
                }

                for (int i = 0; i < segments.Count; i++)
                {
                    if (!segments[i].Running) continue;
                    app.Core.FillLiveSegment(dayKey, now, segments[i]);
                    break;
                }
            }

            long notesStamp = NotesStore.GetDayStamp(dayKey);
            if (notesStamp != lastNotesStamp) ReloadNotesPreview(dayKey, notesStamp);

            lastSignature = signature;
            if (totalsChanged) lstTotals.Invalidate();
            lstSegments.Invalidate();
        }

        void ReloadNotesPreview(string dayKey, long notesStamp)
        {
            List<NoteEntry> notes = NotesStore.ListNotes(dayKey);
            txtNotes.Text = BuildNotesText(notes);
            txtNotes.ForeColor = notes.Count == 0 ? Theme.Muted : Theme.Text;
            lastNotesStamp = notesStamp;
        }

        void RefreshData()
        {
            DateTime now = DateTime.UtcNow;
            string dayKey = selectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            lblDate.Text = TimeUtil.FormatChineseDate(selectedDate, true);
            btnNext.Enabled = selectedDate.Date < DateTime.Today;

            rows = app.Core.GetDayRows(dayKey, now);
            segments = app.Core.GetDaySegments(dayKey, now);
            lstTotals.BeginUpdate();
            lstTotals.Items.Clear();
            foreach (DayTimerRow r in rows) lstTotals.Items.Add(r);
            lstTotals.EndUpdate();

            lstSegments.BeginUpdate();
            lstSegments.Items.Clear();
            foreach (TimerSegment s in segments) lstSegments.Items.Add(s);
            lstSegments.EndUpdate();
            bool hasSegments = segments.Count > 0;
            lstSegments.Visible = hasSegments;
            lblEmptySegments.Visible = !hasSegments;

            long notesStamp = NotesStore.GetDayStamp(dayKey);
            List<NoteEntry> notes = NotesStore.ListNotes(dayKey);
            txtNotes.Text = BuildNotesText(notes);
            txtNotes.ForeColor = notes.Count == 0 ? Theme.Muted : Theme.Text;
            lastNotesStamp = notesStamp;

            bool running = false;
            foreach (TimerSegment s in segments) if (s.Running) running = true;
            lblFooterHint.Text = hasSegments
                ? "每次暂停保存一个时间段 · 共 " + segments.Count + " 段" + (running ? "（含进行中）" : "")
                : "每次暂停保存一个时间段 · 暂无片段";

            lastSignature = app.Core.GetDisplaySignature(now);
            lastTodayStamp = DateTime.Today.DayOfYear + DateTime.Today.Year * 1000;
            lastStateRevision = app.Core.StateRevision;
            lastActiveId = app.Core.ActiveTimerId;
            lstTotals.Invalidate();
            lstSegments.Invalidate();
        }

        string BuildNotesText(List<NoteEntry> notes)
        {
            if (notes == null || notes.Count == 0) return "这一天还没有学习记录。";
            var sb = new StringBuilder();
            for (int i = 0; i < notes.Count; i++)
            {
                if (i > 0) sb.AppendLine().AppendLine();
                NoteEntry n = notes[i];
                string content = (n.Content ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
                string[] lines = content.Split('\n');
                sb.Append(TimeUtil.FormatLocalTime(n.CreatedUtc, app.Core.TimeZone)).Append("  ");
                for (int li = 0; li < lines.Length; li++)
                {
                    if (li > 0) sb.AppendLine().Append("      ");
                    sb.Append(lines[li]);
                }
            }
            return sb.ToString();
        }

        int DP(float value) { return (int)Math.Round(value * UiScale); }

        void DrawTotalItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstTotals.Items.Count) return;
            DayTimerRow r = lstTotals.Items[e.Index] as DayTimerRow;
            if (r == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle b = e.Bounds;
            using (var bg = new SolidBrush(Theme.Card)) g.FillRectangle(bg, b);

            float k = UiScale;
            int x = b.X + DP(14);
            int right = b.Right - DP(14);
            double pct = r.TargetSec > 0 ? r.ElapsedSec * 100.0 / r.TargetSec : 0;
            string pctText = Math.Round(pct, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

            Rectangle nameRect = new Rectangle(x, b.Y + DP(8), b.Width - DP(110), DP(22));
            TextRenderer.DrawText(g, r.Name, nameFont, nameRect, Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            Rectangle pctRect = new Rectangle(b.Right - DP(92), b.Y + DP(8), DP(78), DP(22));
            TextRenderer.DrawText(g, pctText, smallBoldFont, pctRect, r.Completed ? Theme.CreamInk : Theme.Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Color timeColor = r.Completed ? Theme.CreamInk : (r.ElapsedSec > 0 ? Theme.Accent : Theme.Text);
            Rectangle bigRect = new Rectangle(x, b.Y + DP(30), DP(140), DP(32));
            TextRenderer.DrawText(g, TimeUtil.FormatDuration(r.ElapsedSec), bigFont, bigRect, timeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            Rectangle targetRect = new Rectangle(b.Right - DP(124), b.Y + DP(36), DP(110), DP(22));
            TextRenderer.DrawText(g, "目标 " + TimeUtil.FormatDuration(r.TargetSec), smallFont, targetRect, Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            float tx = x;
            float tw = right - x;
            float ty = b.Y + DP(66);
            float barH = 4f * k;
            float barR = 2f * k;
            using (var tb = new SolidBrush(Theme.Track))
            using (GraphicsPath path = Theme.RoundedRect(new RectangleF(tx, ty, tw, barH), barR))
                g.FillPath(tb, path);
            double ratio = r.TargetSec > 0 ? r.ElapsedSec / (double)r.TargetSec : 0;
            if (ratio < 0) ratio = 0;
            if (ratio > 1.0) ratio = 1.0;
            if (ratio > 0)
            {
                using (var fb = new SolidBrush(r.Completed ? Theme.CreamProgress : Theme.Accent))
                using (GraphicsPath path = Theme.RoundedRect(new RectangleF(tx, ty, (float)(tw * ratio), barH), barR))
                    g.FillPath(fb, path);
            }
            using (var line = new Pen(Theme.Divider, 1f)) g.DrawLine(line, x, b.Bottom - 1, right, b.Bottom - 1);
        }

        void DrawSegmentItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstSegments.Items.Count) return;
            TimerSegment seg = lstSegments.Items[e.Index] as TimerSegment;
            if (seg == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle b = e.Bounds;
            using (var bg = new SolidBrush(Theme.Card)) g.FillRectangle(bg, b);

            int x = b.X + DP(16);
            int right = b.Right - DP(16);
            string range = TimeUtil.FormatLocalClock(seg.StartUtc, app.Core.TimeZone) + " – " + TimeUtil.FormatLocalClock(seg.EndUtc, app.Core.TimeZone);
            Rectangle rangeRect = new Rectangle(x, b.Y, DP(182), b.Height);
            TextRenderer.DrawText(g, range, monoFont, rangeRect, seg.Running ? Theme.Accent : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            float durationRight = right;
            if (seg.Running)
            {
                int pillW = DP(52), pillH = DP(20);
                Rectangle pill = new Rectangle(right - pillW, b.Y + DP(10), pillW, pillH);
                using (GraphicsPath path = Theme.RoundedRect(new RectangleF(pill.X, pill.Y, pill.Width, pill.Height), pillH / 2f))
                using (var pb = new SolidBrush(Theme.Accent))
                    g.FillPath(pb, path);
                TextRenderer.DrawText(g, "进行中", smallBoldFont, pill, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                durationRight = pill.X - DP(8);
            }

            int durW = DP(92);
            Rectangle durRect = new Rectangle((int)durationRight - durW, b.Y, durW, b.Height);
            TextRenderer.DrawText(g, TimeUtil.FormatDuration(seg.DurationSec), monoFont, durRect, Theme.Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            int nameX = x + DP(190);
            Rectangle nameRect = new Rectangle(nameX, b.Y, Math.Max(10, durRect.X - DP(8) - nameX), b.Height);
            TextRenderer.DrawText(g, seg.TimerName, uiFont, nameRect, Theme.Secondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            using (var line = new Pen(Theme.Divider, 1f)) g.DrawLine(line, x, b.Bottom - 1, right, b.Bottom - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (refreshTimer != null) { try { refreshTimer.Stop(); refreshTimer.Dispose(); } catch { } }
                if (uiFont != null) uiFont.Dispose();
                if (titleFont != null) titleFont.Dispose();
                if (dateFont != null) dateFont.Dispose();
                if (nameFont != null) nameFont.Dispose();
                if (bigFont != null) bigFont.Dispose();
                if (monoFont != null) monoFont.Dispose();
                if (smallFont != null) smallFont.Dispose();
                if (sectionFont != null) sectionFont.Dispose();
                if (smallBoldFont != null) smallBoldFont.Dispose();
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }
    }
}
