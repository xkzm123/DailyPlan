using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 亮色学习记录窗：标准浅色标题栏 + 日期导航卡片 + 当天记录列表 + 正文编辑卡片。
    /// 每条记录保存为独立纯文本文件；关闭即销毁。
    /// </summary>
    sealed class NotesForm : DpiForm
    {
        readonly AppContext app;
        readonly Icon appIcon;
        Font uiFont, boldFont, titleFont, dateFont, monoFont, smallFont, sectionFont;
        readonly Label lblDate, lblStatus, lblEmptyNotes;
        readonly ListBox lstNotes;
        readonly TextBox txtContent;
        readonly SoftButton btnNext;
        List<NoteEntry> notes = new List<NoteEntry>();
        DateTime selectedDate;
        NoteEntry current;
        bool dirty;
        bool loading;

        public NotesForm(AppContext owner)
        {
            app = owner;
            Text = "学习记录 · 每日安排";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(660, 686);
            KeyPreview = true;
            DoubleBuffered = true;
            appIcon = Theme.LoadAppIcon(32);
            try { Icon = appIcon; } catch { }

            uiFont = Theme.Ui(13.5f, FontStyle.Regular);
            boldFont = Theme.Ui(14f, FontStyle.Bold);
            titleFont = Theme.Ui(17f, FontStyle.Bold);
            dateFont = Theme.Ui(15f, FontStyle.Bold);
            monoFont = Theme.Mono(13f, FontStyle.Bold);
            smallFont = Theme.Ui(11.5f, FontStyle.Regular);
            sectionFont = Theme.Ui(11.5f, FontStyle.Bold);
            Font = uiFont;

            // 页头：图标 + 标题 + 副标题（与 clock 的设置页同一结构）。
            LogoBox logo = new LogoBox(appIcon, 34);
            logo.Location = new Point(20, 16);
            Controls.Add(logo);
            Controls.Add(MakeLabel("学习记录", 64, 12, 180, 26, titleFont, Theme.Text));
            Controls.Add(MakeLabel("按天保存的纯文本复盘", 65, 37, 280, 18, smallFont, Theme.Muted));

            // 日期导航卡片
            Card navCard = new Card();
            navCard.Location = new Point(16, 72);
            navCard.Size = new Size(628, 60);
            Controls.Add(navCard);

            lblDate = new Label();
            lblDate.AutoSize = false;
            lblDate.Location = new Point(18, 0);
            lblDate.Size = new Size(320, 60);
            lblDate.TextAlign = ContentAlignment.MiddleLeft;
            lblDate.BackColor = Color.Transparent;
            lblDate.ForeColor = Theme.Text;
            lblDate.Font = dateFont;
            navCard.Controls.Add(lblDate);

            SoftButton btnPrev = MakeButton("前一天", 364, 14, 84, 32, false, false);
            SoftButton btnToday = MakeButton("今天", 456, 14, 64, 32, false, false);
            btnNext = MakeButton("后一天", 528, 14, 84, 32, false, false);
            btnPrev.Click += delegate { ChangeDay(-1); };
            btnToday.Click += delegate { ChangeDay(0); };
            btnNext.Click += delegate { ChangeDay(1); };
            navCard.Controls.Add(btnPrev);
            navCard.Controls.Add(btnToday);
            navCard.Controls.Add(btnNext);

            // 当天记录卡片
            Card listCard = new Card();
            listCard.Location = new Point(16, 144);
            listCard.Size = new Size(628, 178);
            Controls.Add(listCard);
            listCard.Controls.Add(MakeLabel("当天记录", 18, 11, 120, 18, sectionFont, Theme.Secondary));
            Label listHint = MakeLabel("点击一条即可编辑", 400, 11, 210, 18, smallFont, Theme.Muted);
            listHint.TextAlign = ContentAlignment.MiddleRight;
            listCard.Controls.Add(listHint);

            lstNotes = new ListBox();
            lstNotes.Location = new Point(12, 38);
            lstNotes.Size = new Size(604, 128);
            lstNotes.BackColor = Theme.Card;
            lstNotes.ForeColor = Theme.Text;
            lstNotes.BorderStyle = BorderStyle.None;
            lstNotes.Font = uiFont;
            lstNotes.DrawMode = DrawMode.OwnerDrawFixed;
            lstNotes.ItemHeight = 42;
            lstNotes.IntegralHeight = false;
            lstNotes.DrawItem += DrawNoteItem;
            lstNotes.SelectedIndexChanged += delegate
            {
                if (loading) return;
                NoteEntry wanted = lstNotes.SelectedItem as NoteEntry;
                if (wanted == null) return;
                if (!ConfirmDirty()) { RestoreSelection(); return; }
                SelectNote(wanted.Id);
            };
            listCard.Controls.Add(lstNotes);

            lblEmptyNotes = new Label();
            lblEmptyNotes.AutoSize = false;
            lblEmptyNotes.Location = new Point(12, 38);
            lblEmptyNotes.Size = new Size(604, 128);
            lblEmptyNotes.TextAlign = ContentAlignment.MiddleCenter;
            lblEmptyNotes.BackColor = Color.Transparent;
            lblEmptyNotes.ForeColor = Theme.Muted;
            lblEmptyNotes.Font = uiFont;
            lblEmptyNotes.Text = "这一天还没有记录，点下方「新建记录」写一条。";
            listCard.Controls.Add(lblEmptyNotes);

            // 正文编辑卡片
            Card editorCard = new Card();
            editorCard.Location = new Point(16, 334);
            editorCard.Size = new Size(628, 282);
            Controls.Add(editorCard);
            editorCard.Controls.Add(MakeLabel("正文", 18, 11, 100, 18, sectionFont, Theme.Secondary));
            Label editHint = MakeLabel("纯文本 · Ctrl+Enter 保存", 340, 11, 270, 18, smallFont, Theme.Muted);
            editHint.TextAlign = ContentAlignment.MiddleRight;
            editorCard.Controls.Add(editHint);

            FieldBox editorBox = new FieldBox();
            editorBox.Location = new Point(18, 40);
            editorBox.Size = new Size(592, 224);
            editorCard.Controls.Add(editorBox);

            txtContent = new TextBox();
            txtContent.Location = new Point(14, 12);
            txtContent.Size = new Size(564, 200);
            txtContent.Multiline = true;
            txtContent.AcceptsReturn = true;
            txtContent.ScrollBars = ScrollBars.Vertical;
            txtContent.WordWrap = true;
            txtContent.BorderStyle = BorderStyle.None;
            txtContent.BackColor = Theme.InputBg;
            txtContent.ForeColor = Theme.Text;
            txtContent.Font = uiFont;
            txtContent.MaxLength = 20000;
            txtContent.TextChanged += delegate
            {
                if (loading) return;
                dirty = true;
                UpdateStatus();
            };
            txtContent.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    SaveCurrent(false);
                }
            };
            editorBox.Controls.Add(txtContent);

            // 底部：左侧状态 + 右侧操作按钮
            lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(20, 632);
            lblStatus.Size = new Size(236, 36);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.BackColor = Color.Transparent;
            lblStatus.ForeColor = Theme.Muted;
            lblStatus.Font = Theme.Ui(12f, FontStyle.Regular);
            Controls.Add(lblStatus);

            SoftButton btnNew = MakeButton("新建记录", 272, 632, 100, 36, false, false);
            SoftButton btnSave = MakeButton("保存", 380, 632, 88, 36, true, false);
            SoftButton btnDelete = MakeButton("删除", 476, 632, 80, 36, false, true);
            SoftButton btnClose = MakeButton("关闭", 564, 632, 80, 36, false, false);
            btnNew.Click += delegate { BeginNew(); };
            btnSave.Click += delegate { SaveCurrent(false); };
            btnDelete.Click += delegate { DeleteCurrent(); };
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnNew);
            Controls.Add(btnSave);
            Controls.Add(btnDelete);
            Controls.Add(btnClose);

            selectedDate = DateTime.Today;
            RefreshDay(null);
        }

        protected override void OnDpiScaleApplied(float scale)
        {
            // 控件树的字体由 DpiForm 统一缩放；这里同步 OwnerDraw 列表和状态绘制使用的缓存字体与行高。
            ReplaceFont(ref uiFont, Theme.Ui(13.5f * scale, FontStyle.Regular));
            ReplaceFont(ref boldFont, Theme.Ui(14f * scale, FontStyle.Bold));
            ReplaceFont(ref titleFont, Theme.Ui(17f * scale, FontStyle.Bold));
            ReplaceFont(ref dateFont, Theme.Ui(15f * scale, FontStyle.Bold));
            ReplaceFont(ref monoFont, Theme.Mono(13f * scale, FontStyle.Bold));
            ReplaceFont(ref smallFont, Theme.Ui(11.5f * scale, FontStyle.Regular));
            ReplaceFont(ref sectionFont, Theme.Ui(11.5f * scale, FontStyle.Bold));
            if (lstNotes != null) lstNotes.ItemHeight = Math.Max(1, (int)Math.Round(42f * scale));
        }

        static void ReplaceFont(ref Font field, Font next)
        {
            Font old = field;
            field = next;
            if (old != null) { try { old.Dispose(); } catch { } }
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

        string DayKey()
        {
            return selectedDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }

        void RefreshDay(string selectId)
        {
            loading = true;
            lblDate.Text = TimeUtil.FormatChineseDate(selectedDate, true);
            btnNext.Enabled = selectedDate.Date < DateTime.Today;
            notes = NotesStore.ListNotes(DayKey());
            lstNotes.BeginUpdate();
            lstNotes.Items.Clear();
            foreach (NoteEntry n in notes) lstNotes.Items.Add(n);
            lstNotes.EndUpdate();
            bool empty = notes.Count == 0;
            lstNotes.Visible = !empty;
            lblEmptyNotes.Visible = empty;
            loading = false;
            if (empty)
            {
                current = null;
                loading = true;
                txtContent.Text = "";
                loading = false;
                dirty = false;
                UpdateStatus();
                return;
            }
            NoteEntry pick = notes[0];
            if (!string.IsNullOrEmpty(selectId))
            {
                foreach (NoteEntry n in notes) if (n.Id == selectId) { pick = n; break; }
            }
            SelectNote(pick.Id);
        }

        void SelectNote(string id)
        {
            int index = -1;
            for (int i = 0; i < notes.Count; i++) if (notes[i].Id == id) { index = i; break; }
            if (index < 0)
            {
                if (notes.Count > 0) index = 0;
                else { current = null; return; }
            }
            current = notes[index];
            loading = true;
            lstNotes.SelectedIndex = index;
            txtContent.Text = current.Content.Replace("\n", Environment.NewLine);
            loading = false;
            dirty = false;
            UpdateStatus();
        }

        void RestoreSelection()
        {
            loading = true;
            if (current != null)
            {
                int idx = -1;
                for (int i = 0; i < notes.Count; i++) if (notes[i].Id == current.Id) { idx = i; break; }
                if (idx >= 0) lstNotes.SelectedIndex = idx;
            }
            else
            {
                lstNotes.ClearSelected();
            }
            loading = false;
        }

        void BeginNew()
        {
            if (!ConfirmDirty()) return;
            current = null;
            dirty = false;
            loading = true;
            lstNotes.ClearSelected();
            txtContent.Text = "";
            loading = false;
            UpdateStatus();
            txtContent.Focus();
        }

        bool SaveCurrent(bool silent)
        {
            string text = txtContent.Text.Trim();
            if (text.Length == 0)
            {
                if (!silent)
                    MessageBox.Show(this, current == null ? "先写一点内容再保存。" : "内容为空；如需删除这条记录，请点“删除”。",
                        "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            try
            {
                DateTime now = DateTime.UtcNow;
                if (current == null) current = NotesStore.Add(DayKey(), text, now);
                else NotesStore.Update(current, text, now);
                dirty = false;
                string id = current.Id;
                RefreshDay(id);
                lblStatus.Text = "● 已保存 " + TimeUtil.FormatLocalTime(DateTime.UtcNow, app.Core.TimeZone);
                lblStatus.ForeColor = Theme.Accent;
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("notes.save", ex);
                if (!silent)
                    MessageBox.Show(this, "保存失败：" + ex.Message, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        bool ConfirmDirty()
        {
            if (!dirty) return true;
            DialogResult r = MessageBox.Show(this, "当前记录有未保存的修改，是否保存？", "每日安排",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return SaveCurrent(true);
            dirty = false;
            return true;
        }

        void DeleteCurrent()
        {
            if (current == null) return;
            if (MessageBox.Show(this, "确定删除这条记录？\n文件会移入 data/trash，不会直接抹掉。", "每日安排",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                NotesStore.Delete(current);
                dirty = false;
                current = null;
                RefreshDay(null);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "删除失败：" + ex.Message, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ChangeDay(int delta)
        {
            DateTime target = delta == 0 ? DateTime.Today : selectedDate.AddDays(delta);
            if (target > DateTime.Today) target = DateTime.Today;
            if (target == selectedDate) return;
            if (!ConfirmDirty()) return;
            selectedDate = target.Date;
            RefreshDay(null);
        }

        void UpdateStatus()
        {
            if (lblStatus == null) return;
            if (dirty) { lblStatus.Text = "● 有未保存的修改"; lblStatus.ForeColor = Theme.Danger; }
            else if (current == null) { lblStatus.Text = notes.Count == 0 ? "● 还没有记录" : "● 新记录"; lblStatus.ForeColor = Theme.Muted; }
            else { lblStatus.Text = "● 已保存"; lblStatus.ForeColor = Theme.Accent; }
        }

        void DrawNoteItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstNotes.Items.Count) return;
            NoteEntry n = lstNotes.Items[e.Index] as NoteEntry;
            if (n == null) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = UiScale;
            using (var bg = new SolidBrush(Theme.Card)) g.FillRectangle(bg, e.Bounds);
            if (selected)
            {
                int ix = (int)Math.Round(4f * s), iy = (int)Math.Round(3f * s);
                RectangleF rr = new RectangleF(e.Bounds.X + ix, e.Bounds.Y + iy, e.Bounds.Width - ix * 2, e.Bounds.Height - iy * 2);
                using (GraphicsPath path = Theme.RoundedRect(rr, 8f * s))
                using (var fill = new SolidBrush(Theme.AccentSoft))
                using (var pen = new Pen(Theme.AccentBorder, 1f))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
            }
            string time = TimeUtil.FormatLocalTime(n.CreatedUtc, app.Core.TimeZone);
            Rectangle timeRect = new Rectangle(e.Bounds.X + (int)Math.Round(18f * s), e.Bounds.Y, (int)Math.Round(54f * s), e.Bounds.Height);
            TextRenderer.DrawText(g, time, monoFont, timeRect, selected ? Theme.Accent : Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            string first = (n.Content ?? "").Replace("\r", " ").Replace("\n", " ");
            if (first.Length > 80) first = first.Substring(0, 80) + "…";
            Rectangle textRect = new Rectangle(e.Bounds.X + (int)Math.Round(82f * s), e.Bounds.Y, e.Bounds.Width - (int)Math.Round(100f * s), e.Bounds.Height);
            TextRenderer.DrawText(g, first, uiFont, textRect, Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!ConfirmDirty()) { e.Cancel = true; return; }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (uiFont != null) uiFont.Dispose();
                if (boldFont != null) boldFont.Dispose();
                if (titleFont != null) titleFont.Dispose();
                if (dateFont != null) dateFont.Dispose();
                if (monoFont != null) monoFont.Dispose();
                if (smallFont != null) smallFont.Dispose();
                if (sectionFont != null) sectionFont.Dispose();
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }
    }
}
