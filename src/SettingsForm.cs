using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 亮色设置窗：标准浅色标题栏 + 四张白色卡片（计时器列表、编辑、启动与日切、导出与数据）。
    /// 排版参考 WallpaperDeskClock 的设置页：页头图标标题、分组卡片、主按钮用深一点的图标蓝。
    /// </summary>
    sealed class SettingsForm : DpiForm
    {
        readonly AppContext app;
        readonly Icon appIcon;
        Font uiFont, monoFont, titleFont, boldFont, smallFont, sectionFont;
        ListBox lstTimers;
        TextBox txtName;
        NumericUpDown numHours, numMinutes, numDayStart;
        SoftSwitch chkAutostart;
        SoftButton btnNew, btnSave, btnArchive, btnUp, btnDown;
        SoftButton btnClear;
        SoftButton btnDeleteTimer;
        Label lblTargetTotal;
        Label lblFooterHint;
        bool loading;
        bool creatingNew;
        string editingId;

        public SettingsForm(AppContext owner)
        {
            app = owner;
            Text = "设置 · 每日安排";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(600, 734);
            DoubleBuffered = true;
            appIcon = Theme.LoadAppIcon(32);
            try { Icon = appIcon; } catch { }

            uiFont = Theme.Ui(13.5f, FontStyle.Regular);
            monoFont = Theme.Mono(13f, FontStyle.Bold);
            titleFont = Theme.Ui(17f, FontStyle.Bold);
            boldFont = Theme.Ui(14f, FontStyle.Bold);
            smallFont = Theme.Ui(11.5f, FontStyle.Regular);
            sectionFont = Theme.Ui(11.5f, FontStyle.Bold);
            Font = uiFont;

            // 页头
            LogoBox logo = new LogoBox(appIcon, 34);
            logo.Location = new Point(20, 12);
            Controls.Add(logo);
            Controls.Add(MakeLabel("设置", 64, 8, 160, 26, titleFont, Theme.Text));
            Controls.Add(MakeLabel("计时器、启动与数据", 65, 33, 300, 18, smallFont, Theme.Muted));

            BuildTimerListCard();
            BuildEditCard();
            BuildPrefsCard();
            BuildExportCard();
            BuildFooter();

            loading = true;
            chkAutostart.Checked = Autostart.IsEnabled();
            numDayStart.Value = Math.Max(0, Math.Min(23, app.Settings.DayStartHour));
            loading = false;
            UpdateTargetTotal();
            PopulateList(null);
        }

        protected override void OnDpiScaleApplied(float scale)
        {
            ReplaceFont(ref uiFont, Theme.Ui(13.5f * scale, FontStyle.Regular));
            ReplaceFont(ref monoFont, Theme.Mono(13f * scale, FontStyle.Bold));
            ReplaceFont(ref titleFont, Theme.Ui(17f * scale, FontStyle.Bold));
            ReplaceFont(ref boldFont, Theme.Ui(14f * scale, FontStyle.Bold));
            ReplaceFont(ref smallFont, Theme.Ui(11.5f * scale, FontStyle.Regular));
            ReplaceFont(ref sectionFont, Theme.Ui(11.5f * scale, FontStyle.Bold));
            if (lstTimers != null) lstTimers.ItemHeight = Math.Max(1, (int)Math.Round(39f * scale));
        }

        static void ReplaceFont(ref Font field, Font next)
        {
            Font old = field;
            field = next;
            if (old != null) { try { old.Dispose(); } catch { } }
        }

        void BuildTimerListCard()
        {
            Card card = new Card();
            card.Location = new Point(16, 62);
            card.Size = new Size(568, 168);
            Controls.Add(card);
            card.Controls.Add(MakeLabel("计时器", 18, 11, 120, 18, sectionFont, Theme.Secondary));
            Label hint = MakeLabel("点击选择 · 保存后立即生效", 250, 11, 300, 18, smallFont, Theme.Muted);
            hint.TextAlign = ContentAlignment.MiddleRight;
            card.Controls.Add(hint);

            lstTimers = new ListBox();
            lstTimers.Location = new Point(12, 34);
            lstTimers.Size = new Size(544, 117);
            lstTimers.BackColor = Theme.Card;
            lstTimers.ForeColor = Theme.Text;
            lstTimers.BorderStyle = BorderStyle.None;
            lstTimers.Font = uiFont;
            lstTimers.DrawMode = DrawMode.OwnerDrawFixed;
            lstTimers.ItemHeight = 39;
            lstTimers.IntegralHeight = false;
            lstTimers.DrawItem += DrawTimerItem;
            lstTimers.SelectedIndexChanged += delegate
            {
                if (loading) return;
                creatingNew = false;
                LoadSelected();
            };
            card.Controls.Add(lstTimers);
        }

        void BuildEditCard()
        {
            Card card = new Card();
            card.Location = new Point(16, 239);
            card.Size = new Size(568, 190);
            Controls.Add(card);
            card.Controls.Add(MakeLabel("编辑计时器", 18, 11, 160, 18, sectionFont, Theme.Secondary));

            lblTargetTotal = new Label();
            lblTargetTotal.AutoSize = false;
            lblTargetTotal.Location = new Point(330, 11);
            lblTargetTotal.Size = new Size(220, 18);
            lblTargetTotal.TextAlign = ContentAlignment.MiddleRight;
            lblTargetTotal.BackColor = Color.Transparent;
            lblTargetTotal.ForeColor = Theme.Accent;
            lblTargetTotal.Font = smallFont;
            card.Controls.Add(lblTargetTotal);

            card.Controls.Add(MakeLabel("名称", 18, 42, 56, 32, uiFont, Theme.Secondary));
            FieldBox nameBox = new FieldBox();
            nameBox.Location = new Point(80, 40);
            nameBox.Size = new Size(470, 36);
            card.Controls.Add(nameBox);

            txtName = new TextBox();
            txtName.Location = new Point(12, 7);
            txtName.Size = new Size(444, 22);
            txtName.BorderStyle = BorderStyle.None;
            txtName.BackColor = Theme.InputBg;
            txtName.ForeColor = Theme.Text;
            txtName.Font = uiFont;
            txtName.MaxLength = 40;
            nameBox.Controls.Add(txtName);

            card.Controls.Add(MakeLabel("每日目标", 18, 90, 72, 32, uiFont, Theme.Secondary));
            numHours = MakeNumeric(104, 90, 66, 0, 99);
            numMinutes = MakeNumeric(230, 90, 66, 0, 59);
            card.Controls.Add(numHours);
            card.Controls.Add(numMinutes);
            card.Controls.Add(MakeLabel("小时", 176, 90, 40, 32, uiFont, Theme.Secondary));
            card.Controls.Add(MakeLabel("分钟", 302, 90, 40, 32, uiFont, Theme.Secondary));
            card.Controls.Add(MakeLabel("至少 1 分钟", 350, 90, 150, 32, smallFont, Theme.Muted));

            numHours.ValueChanged += delegate { if (!loading) UpdateTargetTotal(); };
            numMinutes.ValueChanged += delegate { if (!loading) UpdateTargetTotal(); };

            btnNew = MakeButton("新增", 18, 138, 64, 38, false, false);
            btnSave = MakeButton("保存修改", 88, 138, 88, 38, true, false);
            btnArchive = MakeButton("归档", 182, 138, 64, 38, false, false);
            btnUp = MakeButton("上移", 252, 138, 60, 38, false, false);
            btnDown = MakeButton("下移", 318, 138, 60, 38, false, false);
            btnClear = MakeButton("清除计时", 384, 138, 88, 38, false, true);
            btnDeleteTimer = MakeButton("删除计时", 478, 138, 72, 38, false, true);
            btnNew.Click += delegate { BeginNew(); };
            btnSave.Click += delegate { SaveCurrent(); };
            btnArchive.Click += delegate { ToggleArchive(); };
            btnUp.Click += delegate { MoveCurrent(-1); };
            btnDown.Click += delegate { MoveCurrent(1); };
            btnClear.Click += delegate { ClearSelectedTimer(true); };
            btnDeleteTimer.Click += delegate { DeleteSelectedTimer(true); };
            card.Controls.Add(btnNew);
            card.Controls.Add(btnSave);
            card.Controls.Add(btnArchive);
            card.Controls.Add(btnUp);
            card.Controls.Add(btnDown);
            card.Controls.Add(btnClear);
            card.Controls.Add(btnDeleteTimer);
            AcceptButton = btnSave;
        }

        void BuildPrefsCard()
        {
            Card card = new Card();
            card.Location = new Point(16, 438);
            card.Size = new Size(568, 134);
            Controls.Add(card);
            card.Controls.Add(MakeLabel("启动与日切", 18, 11, 160, 18, sectionFont, Theme.Secondary));

            Label lblAuto = MakeLabel("开机自动启动", 18, 40, 130, 28, uiFont, Theme.Text);
            Label lblAutoHint = MakeLabel("登录后静默驻留托盘", 152, 42, 230, 24, smallFont, Theme.Muted);
            card.Controls.Add(lblAuto);
            card.Controls.Add(lblAutoHint);

            chkAutostart = new SoftSwitch();
            chkAutostart.Location = new Point(504, 41);
            chkAutostart.Size = new Size(46, 26);
            chkAutostart.Enabled = app.AllowAutostartRegistry;
            chkAutostart.CheckedChanged += delegate
            {
                if (loading) return;
                bool want = chkAutostart.Checked;
                bool ok = want ? Autostart.Enable() : Autostart.Disable();
                if (!ok)
                {
                    loading = true;
                    chkAutostart.Checked = Autostart.IsEnabled();
                    loading = false;
                    MessageBox.Show(this, "无法写入当前用户的开机启动项，请检查安全软件或注册表权限。", "每日安排",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            card.Controls.Add(chkAutostart);

            EventHandler toggleAuto = delegate
            {
                if (chkAutostart.Enabled) chkAutostart.Checked = !chkAutostart.Checked;
            };
            lblAuto.Cursor = Cursors.Hand;
            lblAutoHint.Cursor = Cursors.Hand;
            lblAuto.Click += toggleAuto;
            lblAutoHint.Click += toggleAuto;

            Panel divider = new Panel();
            divider.Location = new Point(18, 77);
            divider.Size = new Size(532, 1);
            divider.BackColor = Theme.Divider;
            card.Controls.Add(divider);

            card.Controls.Add(MakeLabel("每日重置时间", 18, 88, 132, 30, uiFont, Theme.Text));
            numDayStart = MakeNumeric(166, 88, 64, 0, 23);
            card.Controls.Add(numDayStart);
            card.Controls.Add(MakeLabel("点", 236, 88, 24, 30, uiFont, Theme.Secondary));
            card.Controls.Add(MakeLabel("0 = 午夜，4 = 凌晨 4 点", 270, 90, 260, 26, smallFont, Theme.Muted));
            numDayStart.ValueChanged += delegate
            {
                if (loading) return;
                app.SetDayStartHour((int)numDayStart.Value);
            };
        }

        void BuildExportCard()
        {
            Card card = new Card();
            card.Location = new Point(16, 581);
            card.Size = new Size(568, 97);
            Controls.Add(card);
            card.Controls.Add(MakeLabel("导出与数据", 18, 11, 160, 18, sectionFont, Theme.Secondary));
            Label exportHint = MakeLabel("导出为 Markdown 与 JSON", 300, 11, 250, 18, smallFont, Theme.Muted);
            exportHint.TextAlign = ContentAlignment.MiddleRight;
            card.Controls.Add(exportHint);

            SoftButton btnView = MakeButton("查看数据", 18, 39, 108, 38, true, false);
            SoftButton btn7 = MakeButton("近 7 天", 134, 39, 92, 38, false, false);
            SoftButton btn30 = MakeButton("近 30 天", 234, 39, 100, 38, false, false);
            SoftButton btnAll = MakeButton("全部", 342, 39, 76, 38, false, false);
            SoftButton btnOpen = MakeButton("数据目录", 426, 39, 124, 38, false, false);
            btnView.Click += delegate { app.ShowData(); };
            btn7.Click += delegate { app.ExportAi(7, false); };
            btn30.Click += delegate { app.ExportAi(30, false); };
            btnAll.Click += delegate { app.ExportAi(0, true); };
            btnOpen.Click += delegate { app.OpenDataDir(); };
            card.Controls.Add(btnView);
            card.Controls.Add(btn7);
            card.Controls.Add(btn30);
            card.Controls.Add(btnAll);
            card.Controls.Add(btnOpen);
        }

        void BuildFooter()
        {
            lblFooterHint = MakeLabel("数据保存在本地 · 修改即时生效", 20, 688, 420, 36, smallFont, Theme.Muted);
            Controls.Add(lblFooterHint);

            SoftButton btnClose = MakeButton("关闭", 480, 688, 104, 36, true, false);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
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

        NumericUpDown MakeNumeric(int x, int y, int width, int min, int max)
        {
            var n = new NumericUpDown();
            n.Location = new Point(x, y);
            n.Size = new Size(width, 30);
            n.Minimum = min;
            n.Maximum = max;
            n.BorderStyle = BorderStyle.FixedSingle;
            n.BackColor = Theme.InputBg;
            n.ForeColor = Theme.Text;
            n.Font = uiFont;
            n.TextAlign = HorizontalAlignment.Right;
            return n;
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

        void UpdateTargetTotal()
        {
            if (lblTargetTotal == null) return;
            int total = (int)numHours.Value * 3600 + (int)numMinutes.Value * 60;
            lblTargetTotal.Text = total > 0 ? "合计 " + TimeUtil.FormatDuration(total) : "目标至少 1 分钟";
            lblTargetTotal.ForeColor = total > 0 ? Theme.Accent : Theme.Muted;
        }

        void DrawTimerItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstTimers.Items.Count) return;
            TimerDef d = lstTimers.Items[e.Index] as TimerDef;
            if (d == null) return;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = UiScale;
            using (var bg = new SolidBrush(Theme.Card)) g.FillRectangle(bg, e.Bounds);
            if (selected)
            {
                int ix = (int)Math.Round(4f * s), iy = (int)Math.Round(2f * s);
                RectangleF rr = new RectangleF(e.Bounds.X + ix, e.Bounds.Y + iy, e.Bounds.Width - ix * 2, e.Bounds.Height - iy * 2);
                using (GraphicsPath path = Theme.RoundedRect(rr, 8f * s))
                using (var fill = new SolidBrush(Theme.AccentSoft))
                using (var pen = new Pen(Theme.AccentBorder, 1f))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
            }
            Rectangle nameRect = new Rectangle(e.Bounds.X + (int)Math.Round(18f * s), e.Bounds.Y, e.Bounds.Width - (int)Math.Round(206f * s), e.Bounds.Height);
            TextRenderer.DrawText(g, d.Name, uiFont, nameRect, d.Archived ? Theme.Muted : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            string meta = TimeUtil.FormatDuration(d.TargetSec) + (d.Archived ? " · 已归档" : "");
            Rectangle metaRect = new Rectangle(e.Bounds.Right - (int)Math.Round(184f * s), e.Bounds.Y, (int)Math.Round(168f * s), e.Bounds.Height);
            TextRenderer.DrawText(g, meta, monoFont, metaRect, selected ? Theme.Accent : Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        void PopulateList(string selectId)
        {
            loading = true;
            lstTimers.BeginUpdate();
            lstTimers.Items.Clear();
            TimerDef selected = null;
            foreach (TimerDef d in app.Core.GetTimers(true))
            {
                lstTimers.Items.Add(d);
                if (!string.IsNullOrEmpty(selectId) && d.Id == selectId) selected = d;
            }
            lstTimers.EndUpdate();
            if (selected != null)
            {
                int idx = lstTimers.Items.IndexOf(selected);
                if (idx >= 0) lstTimers.SelectedIndex = idx;
                loading = false;
                creatingNew = false;
                LoadSelected();
            }
            else if (lstTimers.Items.Count > 0)
            {
                lstTimers.SelectedIndex = 0;
                loading = false;
                creatingNew = false;
                LoadSelected();
            }
            else
            {
                loading = false;
                BeginNew();
            }
        }

        void SetTargetFields(int hours, int minutes)
        {
            loading = true;
            numHours.Value = Math.Max(0, Math.Min(99, hours));
            numMinutes.Value = Math.Max(0, Math.Min(59, minutes));
            loading = false;
            UpdateTargetTotal();
        }

        void BeginNew()
        {
            creatingNew = true;
            editingId = null;
            loading = true;
            lstTimers.ClearSelected();
            loading = false;
            txtName.Text = "";
            SetTargetFields(0, 30);
            btnArchive.Text = "归档";
            btnArchive.Enabled = false;
            btnUp.Enabled = false;
            btnDown.Enabled = false;
            btnClear.Enabled = false;
            btnDeleteTimer.Enabled = false;
            btnSave.Text = "新增保存";
            txtName.Focus();
        }

        void LoadSelected()
        {
            TimerDef d = lstTimers.SelectedItem as TimerDef;
            if (d == null) return;
            creatingNew = false;
            editingId = d.Id;
            txtName.Text = d.Name;
            int h = d.TargetSec / 3600;
            if (h > 99) h = 99;
            int m = (d.TargetSec % 3600) / 60;
            SetTargetFields(h, m);
            btnArchive.Text = d.Archived ? "恢复" : "归档";
            btnArchive.Enabled = true;
            int idx = lstTimers.SelectedIndex;
            btnUp.Enabled = idx > 0;
            btnDown.Enabled = idx >= 0 && idx < lstTimers.Items.Count - 1;
            btnClear.Enabled = true;
            btnDeleteTimer.Enabled = true;
            btnSave.Text = "保存修改";
        }

        /// <summary>清除所选计时器当天的累计时间；ask=true 时先弹确认框，默认按钮为“否”。</summary>
        void ClearSelectedTimer(bool ask)
        {
            if (string.IsNullOrEmpty(editingId)) return;
            TimerDef d = app.Core.GetTimer(editingId);
            if (d == null) return;
            long elapsed = app.Core.GetElapsed(d.Id, DateTime.UtcNow);
            if (elapsed <= 0)
            {
                if (ask)
                    MessageBox.Show(this, "「" + d.Name + "」今天还没有可清除的计时。", "清除计时",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (ask)
            {
                string msg = "确定要清除「" + d.Name + "」今天的计时吗？\n\n"
                    + "将清除今天的 " + TimeUtil.FormatDuration(elapsed) + " 计时记录（包括已保存的计时片段）。\n"
                    + "计时器本身、其他计时器和历史日期不受影响；清除后无法撤销。";
                DialogResult r = MessageBox.Show(this, msg, "清除计时",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes) return;
            }
            try
            {
                if (!app.Core.ResetTimerDay(d.Id, DateTime.UtcNow)) return;
                app.OnTimerDefinitionsChanged();
                PopulateList(d.Id);
                if (lblFooterHint != null)
                {
                    lblFooterHint.Text = "已清除「" + d.Name + "」今天的计时";
                    lblFooterHint.ForeColor = Theme.Accent;
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("settings.clear", ex);
                MessageBox.Show(this, "清除失败：" + ex.Message, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>
        /// 永久删除所选计时器；ask=true 时先弹确认框（默认“否”）。
        /// 删除会暂停正在运行的它、清除今天的累计与片段，并从主界面和设置列表移除且不能恢复；更早历史日期保留。
        /// </summary>
        void DeleteSelectedTimer(bool ask)
        {
            if (string.IsNullOrEmpty(editingId)) return;
            TimerDef d = app.Core.GetTimer(editingId);
            if (d == null || d.Deleted) return;
            if (ask)
            {
                long elapsed = app.Core.GetElapsed(d.Id, DateTime.UtcNow);
                string msg = "确定要永久删除计时器「" + d.Name + "」吗？\n\n"
                    + "删除后它会从主界面和设置列表中消失，不能恢复。\n";
                if (elapsed > 0)
                    msg += "今天已记录的 " + TimeUtil.FormatDuration(elapsed) + " 计时也会一并清除。\n";
                else
                    msg += "今天尚未产生计时。\n";
                msg += "其他计时器和更早历史日期的记录不受影响。\n"
                    + "如果它正在运行，会先暂停并结算。";
                DialogResult r = MessageBox.Show(this, msg, "删除计时器",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes) return;
            }
            try
            {
                string name = d.Name;
                if (!app.Core.DeleteTimer(d.Id, DateTime.UtcNow)) return;
                app.OnTimerDefinitionsChanged();
                editingId = null;
                PopulateList(null);
                if (lblFooterHint != null)
                {
                    lblFooterHint.Text = "已删除计时器「" + name + "」";
                    lblFooterHint.ForeColor = Theme.Accent;
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("settings.delete", ex);
                MessageBox.Show(this, "删除失败：" + ex.Message, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void SaveCurrent()
        {
            string name = txtName.Text.Trim();
            int target = (int)numHours.Value * 3600 + (int)numMinutes.Value * 60;
            string err;
            TimerEngine.ValidateTimer(name, target, out err);
            if (err != null)
            {
                MessageBox.Show(this, err, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Information);
                txtName.Focus();
                return;
            }
            try
            {
                DateTime now = DateTime.UtcNow;
                string id;
                if (creatingNew || string.IsNullOrEmpty(editingId))
                {
                    id = app.Core.AddTimer(name, target, now);
                    creatingNew = false;
                }
                else
                {
                    id = editingId;
                    app.Core.UpdateTimer(id, name, target, now);
                }
                app.OnTimerDefinitionsChanged();
                PopulateList(id);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("settings.save", ex);
                MessageBox.Show(this, "保存失败：" + ex.Message, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ToggleArchive()
        {
            if (string.IsNullOrEmpty(editingId)) return;
            TimerDef d = app.Core.GetTimer(editingId);
            if (d == null) return;
            try
            {
                app.Core.SetArchived(d.Id, !d.Archived, DateTime.UtcNow);
                app.OnTimerDefinitionsChanged();
                PopulateList(d.Id);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("settings.archive", ex);
                MessageBox.Show(this, "操作失败：" + ex.Message, "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void MoveCurrent(int delta)
        {
            if (string.IsNullOrEmpty(editingId)) return;
            try
            {
                app.Core.MoveTimer(editingId, delta, DateTime.UtcNow);
                app.OnTimerDefinitionsChanged();
                PopulateList(editingId);
            }
            catch (Exception ex) { ErrorLog.Write("settings.move", ex); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (uiFont != null) uiFont.Dispose();
                if (monoFont != null) monoFont.Dispose();
                if (titleFont != null) titleFont.Dispose();
                if (boldFont != null) boldFont.Dispose();
                if (smallFont != null) smallFont.Dispose();
                if (sectionFont != null) sectionFont.Dispose();
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            base.Dispose(disposing);
        }
    }
}
