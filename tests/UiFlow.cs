using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>开发期 UI 事件链测试：直接驱动窗体私有事件处理方法，不依赖屏幕输入。</summary>
    static class UiFlow
    {
        static int passed, failed;

        static void Check(bool ok, string name)
        {
            if (ok) { passed++; Console.WriteLine("  PASS  " + name); }
            else { failed++; Console.WriteLine("  FAIL  " + name); }
        }

        static object Field(object target, string name)
        {
            FieldInfo fi = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (fi == null) throw new MissingFieldException(target.GetType().Name, name);
            return fi.GetValue(target);
        }

        static void Call(object target, string name, params object[] args)
        {
            MethodInfo mi = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (mi == null) throw new MissingMethodException(target.GetType().Name, name);
            mi.Invoke(target, args);
        }

        [STAThread]
        static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(UiFlow).Assembly.Location));
            string data = Path.Combine(root, "tmp", "uiflow");
            if (Directory.Exists(data)) Directory.Delete(data, true);
            AppPaths.Init(root, data);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var app = new AppContext(false, false, null);
            try
            {
                ContextMenuStrip trayMenu = Field(app, "trayMenu") as ContextMenuStrip;
                bool trayHasExport = false, trayHasDataView = false;
                if (trayMenu != null)
                {
                    foreach (ToolStripItem item in trayMenu.Items)
                    {
                        if ((item.Text ?? "").Contains("导出")) trayHasExport = true;
                        if ((item.Text ?? "").StartsWith("查看数据")) trayHasDataView = true;
                    }
                }
                Check(!trayHasExport, "托盘右键菜单已移除三条导出项");
                Check(trayHasDataView, "托盘右键菜单提供查看数据入口");

                Call(app, "ShowMain");
                Form main = Field(app, "mainForm") as Form;
                Check(main != null && main.Visible, "主界面按需创建并显示");
                app.ToggleTimer("study");
                Check(app.Core.IsRunning && app.Core.ActiveTimerId == "study", "主界面操作启动计时");
                app.PauseActive();
                Check(!app.Core.IsRunning, "托盘暂停当前计时");
                main.Close();
                Application.DoEvents();
                Check(Field(app, "mainForm") == null, "关闭主窗后引用清空（窗体真正销毁）");

                app.ShowSettings();
                Form settings = Field(app, "settingsForm") as Form;
                Check(settings != null && settings.Visible, "设置窗按需创建");
                Call(settings, "BeginNew");
                ((TextBox)Field(settings, "txtName")).Text = "阅读";
                ((NumericUpDown)Field(settings, "numHours")).Value = 1;
                ((NumericUpDown)Field(settings, "numMinutes")).Value = 30;
                Call(settings, "SaveCurrent");
                TimerDef added = null;
                foreach (TimerDef d in app.Core.GetTimers(false)) if (d.Name == "阅读") added = d;
                Check(added != null && added.TargetSec == 5400, "设置页新增计时器 1h30m");
                if (added != null)
                {
                    ((NumericUpDown)Field(settings, "numHours")).Value = 2;
                    ((NumericUpDown)Field(settings, "numMinutes")).Value = 15;
                    Call(settings, "SaveCurrent");
                    Check(app.Core.GetTimer(added.Id).TargetSec == 8100, "设置页修改目标为 2h15m");
                    Call(settings, "ToggleArchive");
                    Check(app.Core.GetTimer(added.Id).Archived, "设置页归档计时器");
                    Call(settings, "ToggleArchive");
                    Check(!app.Core.GetTimer(added.Id).Archived, "设置页恢复计时器");
                    int before = -1, after = -1;
                    List<TimerDef> list = app.Core.GetTimers(false);
                    for (int i = 0; i < list.Count; i++) if (list[i].Id == added.Id) before = i;
                    Call(settings, "MoveCurrent", -1);
                    list = app.Core.GetTimers(false);
                    for (int i = 0; i < list.Count; i++) if (list[i].Id == added.Id) after = i;
                    Check(before > 0 && after == before - 1, "设置页上移计时器");
                }
                ((NumericUpDown)Field(settings, "numDayStart")).Value = 4;
                Check(app.Core.DayStartHour == 4 && app.Settings.DayStartHour == 4, "设置页修改每日重置时间并立即生效");
                Check(SettingsStore.Load(AppPaths.ConfigFile).DayStartHour == 4, "重置时间写入 settings.ini");

                DateTime now = DateTime.UtcNow;
                app.Core.Toggle("study", now.AddSeconds(-30));
                app.Core.Pause(now);
                long beforeClear = app.Core.GetElapsed("study", now);
                Call(settings, "PopulateList", "study");
                Call(settings, "ClearSelectedTimer", false);
                Check(beforeClear >= 29 && app.Core.GetElapsed("study", DateTime.UtcNow) == 0, "设置页清除所选计时器的今日计时");
                Check(app.Core.GetElapsed("exercise", DateTime.UtcNow) == 0, "清除计时不影响其他计时器");
                Check(((SoftButton)Field(settings, "btnClear")).Enabled, "清除后计时器仍可继续使用");
                settings.Close();
                Application.DoEvents();
                Check(Field(app, "settingsForm") == null, "关闭设置窗后引用清空");

                app.ShowNotes();
                Form notes = Field(app, "notesForm") as Form;
                Check(notes != null && notes.Visible, "记录窗按需创建");
                Call(notes, "BeginNew");
                TextBox content = (TextBox)Field(notes, "txtContent");
                content.Text = "UI 流程测试第一行\r\n第二行";
                Call(notes, "SaveCurrent", false);
                string dayKey = app.Core.TodayKey;
                List<NoteEntry> listNotes = NotesStore.ListNotes(dayKey);
                Check(listNotes.Count == 1 && listNotes[0].Content == "UI 流程测试第一行\n第二行", "记录页新增并保存纯文本");
                content.Text = "UI 流程测试第一行\r\n第二行\r\n追加内容";
                Call(notes, "SaveCurrent", false);
                listNotes = NotesStore.ListNotes(dayKey);
                Check(listNotes.Count == 1 && listNotes[0].Content.EndsWith("追加内容"), "记录页编辑同一条记录而不是新建");
                Call(notes, "BeginNew");
                Check(((TextBox)Field(notes, "txtContent")).Text.Length == 0, "记录页新建清空编辑区");
                notes.Close();
                Application.DoEvents();
                Check(Field(app, "notesForm") == null, "关闭记录窗后引用清空");

                DateTime segNow = DateTime.UtcNow;
                app.Core.Toggle("study", segNow.AddSeconds(-30));
                app.Core.Pause(segNow);
                app.Core.Toggle("study", segNow.AddSeconds(-20));
                app.Core.Pause(segNow);
                app.ShowData();
                Form dataView = Field(app, "dataForm") as Form;
                Check(dataView != null && dataView.Visible, "数据查看窗按需创建");
                ListBox segList = Field(dataView, "lstSegments") as ListBox;
                ListBox totalList = Field(dataView, "lstTotals") as ListBox;
                TextBox notePreview = Field(dataView, "txtNotes") as TextBox;
                Label dataHint = Field(dataView, "lblFooterHint") as Label;
                Check(segList != null && segList.Items.Count == 2, "数据查看列出每次暂停保存的独立片段");
                Check(totalList != null && totalList.Items.Count >= 3, "数据查看列出各计时器累计时间");
                Check(notePreview != null && notePreview.Text.Contains("UI 流程测试第一行"), "数据查看只读预览当天学习记录");
                Check(dataHint != null && dataHint.Text.Contains("共 2 段"), "数据查看底部显示片段数量");
                dataView.Close();
                Application.DoEvents();
                Check(Field(app, "dataForm") == null, "关闭数据查看窗后引用清空");

                Call(app, "ShowMain");
                Form mainScrolled = Field(app, "mainForm") as Form;
                mainScrolled.Refresh();
                MethodInfo wheel = typeof(MainForm).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic);
                wheel.Invoke(mainScrolled, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, -120) });
                Check((int)Field(mainScrolled, "scrollRow") == 1, "第 4 个计时器出现后滚轮按整行下移");
                wheel.Invoke(mainScrolled, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, -120) });
                Check((int)Field(mainScrolled, "scrollRow") == 1, "滚动到第 4 行后不会继续越界");
                wheel.Invoke(mainScrolled, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, 120) });
                Check((int)Field(mainScrolled, "scrollRow") == 0, "滚轮上移回到第一行");
                mainScrolled.Close();
                Application.DoEvents();

                if (added != null)
                {
                    app.ShowSettings();
                    Form settingsDelete = Field(app, "settingsForm") as Form;
                    Check(settingsDelete != null && ((SoftButton)Field(settingsDelete, "btnDeleteTimer")).Enabled, "设置页选中计时器时删除按钮可用");
                    Call(settingsDelete, "PopulateList", added.Id);
                    Call(settingsDelete, "DeleteSelectedTimer", false);
                    bool stillListed = false;
                    foreach (TimerDef d in app.Core.GetTimers(true)) if (d.Id == added.Id) stillListed = true;
                    Check(!stillListed && app.Core.GetTimer(added.Id).Deleted, "设置页删除计时器后永久移除并写入墓碑");
                    Check(((ListBox)Field(settingsDelete, "lstTimers")).Items.Count == 3, "删除后设置列表只剩其余三个计时器");
                    settingsDelete.Close();
                    Application.DoEvents();
                    Check(Field(app, "settingsForm") == null, "关闭删除后的设置窗引用清空");
                }

                app.ShowStats();
                Form stats = Field(app, "statsForm") as Form;
                Check(stats != null && stats.Visible, "运行状态窗按需创建");
                Label lblMem = Field(stats, "lblMem") as Label;
                Label lblPid = Field(stats, "lblPid") as Label;
                Check(lblMem != null && lblMem.Text.EndsWith(" MB"), "运行状态窗显示专用内存");
                Check(lblPid != null && lblPid.Text == System.Diagnostics.Process.GetCurrentProcess().Id.ToString(), "运行状态窗显示进程 ID");
                Card statsCard = null;
                SoftButton statsClose = null;
                bool hasMemoryNote = false;
                foreach (Control c in stats.Controls)
                {
                    if (c is Card) statsCard = (Card)c;
                    if (c is SoftButton) statsClose = (SoftButton)c;
                    Label l = c as Label;
                    if (l != null && (l.Text ?? "").Contains("内存口径")) hasMemoryNote = true;
                }
                Check(!hasMemoryNote, "运行状态窗不再显示内存口径说明小字");
                Check(statsCard != null && statsClose != null && statsClose.Top - statsCard.Bottom == statsCard.Left,
                    "运行状态窗卡片向下延伸，与关闭按钮之间保持与外边距一致的留白");
                stats.Close();
                Application.DoEvents();
                Check(Field(app, "statsForm") == null, "关闭运行状态窗后引用清空");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("EXCEPTION: " + ex);
            }
            Console.WriteLine("passed=" + passed + " failed=" + failed);
            Environment.Exit(failed == 0 ? 0 : 1);
            return failed == 0 ? 0 : 1;
        }
    }
}
