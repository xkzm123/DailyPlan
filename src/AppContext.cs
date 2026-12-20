using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>托盘常驻上下文：不持有任何窗体；所有窗体按需创建、关闭即销毁。</summary>
    sealed class AppContext : ApplicationContext
    {
        public static readonly DateTime StartedAt = DateTime.Now;
        readonly bool allowRegistry;
        readonly AppSettings settings;
        readonly TimerEngine core;
        readonly SynchronizationContext uiContext;
        readonly EventWaitHandle showEvent;
        RegisteredWaitHandle showWait;

        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        ToolStripMenuItem pauseItem;
        Icon trayIcon;
        bool ownsIcon;
        System.Windows.Forms.Timer heartbeat;

        MainForm mainForm;
        SettingsForm settingsForm;
        NotesForm notesForm;
        StatsForm statsForm;
        DataForm dataForm;
        bool trayHintShown;
        bool exiting;
        bool trimming;

        public AppContext(bool showMainOnStart, bool allowAutostartRegistry, EventWaitHandle showSignal)
        {
            allowRegistry = allowAutostartRegistry;
            showEvent = showSignal;

            bool configExists = System.IO.File.Exists(AppPaths.ConfigFile);
            settings = SettingsStore.Load(AppPaths.ConfigFile);
            if (!configExists)
            {
                try { SettingsStore.Save(AppPaths.ConfigFile, settings); } catch (Exception ex) { ErrorLog.Write("settings.init", ex); }
            }
            if (allowRegistry) Autostart.RepairIfNeeded();

            string dayKey = TimeUtil.DayKey(DateTime.UtcNow, TimeZoneInfo.Local, settings.DayStartHour);
            Backup.BackupIfNeeded(dayKey, 14);

            core = new TimerEngine(TimeZoneInfo.Local, settings.DayStartHour);
            core.Load(DateTime.UtcNow);

            heartbeat = new System.Windows.Forms.Timer();
            heartbeat.Interval = 1000;
            heartbeat.Tick += OnHeartbeatTick;

            uiContext = SynchronizationContext.Current;
            if (uiContext == null)
            {
                uiContext = new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(uiContext);
            }
            if (showEvent != null)
            {
                try
                {
                    showWait = ThreadPool.RegisterWaitForSingleObject(showEvent,
                        delegate { PostShowMain(); }, null, Timeout.Infinite, false);
                }
                catch (Exception ex) { ErrorLog.Write("show.wait", ex); }
            }

            SyncHeartbeatTimer();
            if (showMainOnStart) ShowMain();
            SetupTray();

            TrimMemory();
            var settle = new System.Windows.Forms.Timer();
            settle.Interval = 1200;
            settle.Tick += delegate
            {
                settle.Stop();
                settle.Dispose();
                TrimMemory();
            };
            settle.Start();
        }

        public TimerEngine Core { get { return core; } }
        public AppSettings Settings { get { return settings; } }
        public Icon AppIcon { get { return trayIcon; } }
        public bool AllowAutostartRegistry { get { return allowRegistry; } }

        // ---------- 托盘 ----------

        Icon LoadTrayIcon()
        {
            Icon ic = null;
            try
            {
                // 托盘用专用高对比重绘图标：16/20/24px 下奶油表盘、深色描边和加粗指针仍清晰。
                if (!string.IsNullOrEmpty(AppPaths.TrayIconFile) && System.IO.File.Exists(AppPaths.TrayIconFile))
                {
                    int small = Math.Max(16, SystemInformation.SmallIconSize.Width);
                    ic = new Icon(AppPaths.TrayIconFile, small, small);
                    ownsIcon = true;
                }
            }
            catch { ic = null; }
            try
            {
                if (ic != null) return ic;
                if (System.IO.File.Exists(AppPaths.IconFile))
                {
                    ic = new Icon(AppPaths.IconFile, 32, 32);
                    ownsIcon = true;
                }
            }
            catch { ic = null; }
            if (ic == null)
            {
                try
                {
                    ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    if (ic != null) ownsIcon = true;
                }
                catch { ic = null; }
            }
            if (ic == null) { ic = SystemIcons.Application; ownsIcon = false; }
            return ic;
        }

        void SetupTray()
        {
            trayIcon = LoadTrayIcon();
            tray = new NotifyIcon();
            tray.Icon = trayIcon;
            tray.Text = "每日安排";
            tray.Visible = true;

            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("打开主界面", null, delegate { ShowMain(); });
            pauseItem = new ToolStripMenuItem("暂停当前计时", null, delegate { PauseActive(); });
            trayMenu.Items.Add(pauseItem);
            trayMenu.Items.Add("学习记录…", null, delegate { ShowNotes(); });
            trayMenu.Items.Add("查看数据…", null, delegate { ShowData(); });
            trayMenu.Items.Add("设置…", null, delegate { ShowSettings(); });
            trayMenu.Items.Add("运行状态", null, delegate { ShowStats(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("打开数据目录", null, delegate { OpenDataDir(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出", null, delegate { ExitApp(); });
            trayMenu.Opening += delegate
            {
                bool running = core.IsRunning;
                pauseItem.Enabled = running;
                pauseItem.Text = running ? "暂停当前计时" : "暂停当前计时（未运行）";
            };

            tray.ContextMenuStrip = trayMenu;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowMain();
            };
        }

        // ---------- 计时与状态同步 ----------

        void SyncHeartbeatTimer()
        {
            if (heartbeat == null) return;
            bool run = core.IsRunning;
            if (heartbeat.Enabled != run) heartbeat.Enabled = run;
        }

        void OnHeartbeatTick(object sender, EventArgs e)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                core.Tick(now);
                CheckCompletion(now);
                SyncHeartbeatTimer();
            }
            catch (Exception ex) { ErrorLog.Write("heartbeat", ex); }
        }

        void CheckCompletion(DateTime utcNow)
        {
            try
            {
                string name = core.GetNewCompletion(utcNow);
                if (name != null && tray != null)
                    tray.ShowBalloonTip(3000, "每日安排", name + " 已达到今日目标。", ToolTipIcon.Info);
            }
            catch { }
        }

        public void ToggleTimer(string id)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                if (core.Toggle(id, now))
                {
                    CheckCompletion(now);
                    SyncHeartbeatTimer();
                    RefreshMain();
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("toggle", ex);
                ShowMessage("计时操作失败：" + ex.Message, MessageBoxIcon.Warning);
            }
        }

        public void PauseActive()
        {
            try
            {
                core.Pause(DateTime.UtcNow);
                SyncHeartbeatTimer();
                RefreshMain();
            }
            catch (Exception ex) { ErrorLog.Write("pause", ex); }
        }

        public void OnTimerDefinitionsChanged()
        {
            SyncHeartbeatTimer();
            RefreshMain();
        }

        public void SetDayStartHour(int hour)
        {
            hour = Math.Max(0, Math.Min(23, hour));
            if (hour == settings.DayStartHour) return;
            try
            {
                settings.DayStartHour = hour;
                SettingsStore.Save(AppPaths.ConfigFile, settings);
                core.SetDayStartHour(hour, DateTime.UtcNow);
                SyncHeartbeatTimer();
                RefreshMain();
            }
            catch (Exception ex)
            {
                ErrorLog.Write("daystart", ex);
                ShowMessage("修改重置时间失败：" + ex.Message, MessageBoxIcon.Warning);
            }
        }

        void RefreshMain()
        {
            if (mainForm != null && !mainForm.IsDisposed)
            {
                try { mainForm.Invalidate(); } catch { }
            }
        }

        // ---------- 窗口（全部按需创建、关闭即销毁） ----------

        void ShowMain()
        {
            if (exiting) return;
            if (mainForm == null || mainForm.IsDisposed)
            {
                mainForm = new MainForm(this);
                mainForm.FormClosed += delegate
                {
                    mainForm = null;
                    if (!exiting && !trayHintShown && tray != null)
                    {
                        trayHintShown = true;
                        try { tray.ShowBalloonTip(2500, "每日安排", "已隐藏到系统托盘，计时会继续运行。", ToolTipIcon.Info); } catch { }
                    }
                    TrimAfterUi();
                };
                mainForm.Show();
            }
            else
            {
                if (mainForm.WindowState == FormWindowState.Minimized) mainForm.WindowState = FormWindowState.Normal;
                mainForm.Activate();
            }
        }

        void PostShowMain()
        {
            try
            {
                if (uiContext != null && !exiting)
                    uiContext.Post(delegate { ShowMain(); }, null);
            }
            catch { }
        }

        public void ShowSettings()
        {
            if (exiting) return;
            if (settingsForm == null || settingsForm.IsDisposed)
            {
                settingsForm = new SettingsForm(this);
                settingsForm.FormClosed += delegate
                {
                    settingsForm = null;
                    TrimAfterUi();
                };
                settingsForm.Show();
            }
            else
            {
                if (settingsForm.WindowState == FormWindowState.Minimized) settingsForm.WindowState = FormWindowState.Normal;
                settingsForm.Activate();
            }
        }

        public void ShowNotes()
        {
            if (exiting) return;
            if (notesForm == null || notesForm.IsDisposed)
            {
                notesForm = new NotesForm(this);
                notesForm.FormClosed += delegate
                {
                    notesForm = null;
                    TrimAfterUi();
                };
                notesForm.Show();
            }
            else
            {
                if (notesForm.WindowState == FormWindowState.Minimized) notesForm.WindowState = FormWindowState.Normal;
                notesForm.Activate();
            }
        }

        public void ShowStats()
        {
            if (exiting) return;
            if (statsForm == null || statsForm.IsDisposed)
            {
                statsForm = new StatsForm(this);
                statsForm.FormClosed += delegate
                {
                    statsForm = null;
                    TrimAfterUi();
                };
                statsForm.Show();
            }
            else
            {
                if (statsForm.WindowState == FormWindowState.Minimized) statsForm.WindowState = FormWindowState.Normal;
                statsForm.Activate();
            }
        }

        public void ShowData()
        {
            if (exiting) return;
            if (dataForm == null || dataForm.IsDisposed)
            {
                dataForm = new DataForm(this);
                dataForm.FormClosed += delegate
                {
                    dataForm = null;
                    TrimAfterUi();
                };
                dataForm.Show();
            }
            else
            {
                if (dataForm.WindowState == FormWindowState.Minimized) dataForm.WindowState = FormWindowState.Normal;
                dataForm.Activate();
            }
        }

        // ---------- 导出与目录 ----------

        public void ExportAi(int days, bool all)
        {
            try
            {
                ExportResult r = AiExporter.ExportAi(core, days, all, DateTime.UtcNow);
                string msg = "已导出 " + r.DayCount + " 天：\n\n" + r.MarkdownPath + "\n" + r.JsonPath
                    + "\n\n把 ai-context.md 交给任意 AI 即可，学习记录和逐段计时片段都在其中。";
                Form owner = null;
                if (settingsForm != null && !settingsForm.IsDisposed) owner = settingsForm;
                else if (notesForm != null && !notesForm.IsDisposed) owner = notesForm;
                else if (mainForm != null && !mainForm.IsDisposed) owner = mainForm;
                if (owner != null) MessageBox.Show(owner, msg, "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else MessageBox.Show(msg, "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("export", ex);
                ShowMessage("导出失败：" + ex.Message, MessageBoxIcon.Warning);
            }
            finally { TrimMemory(); }
        }

        public void OpenDataDir()
        {
            try { Process.Start("explorer.exe", AppPaths.RootDir); }
            catch (Exception ex) { ErrorLog.Write("open.dir", ex); }
        }

        void ShowMessage(string text, MessageBoxIcon icon)
        {
            Form owner = null;
            if (settingsForm != null && !settingsForm.IsDisposed) owner = settingsForm;
            else if (notesForm != null && !notesForm.IsDisposed) owner = notesForm;
            else if (mainForm != null && !mainForm.IsDisposed) owner = mainForm;
            if (owner != null) MessageBox.Show(owner, text, "每日安排", MessageBoxButtons.OK, icon);
            else MessageBox.Show(text, "每日安排", MessageBoxButtons.OK, icon);
        }

        // ---------- 内存修剪 ----------

        public void TrimMemory()
        {
            if (trimming) return;
            trimming = true;
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
                // 用伪句柄，避免 Process.Handle 在受限环境里被拒绝访问；同时省掉一个 Process 对象。
                Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
            finally { trimming = false; }
        }

        void TrimAfterUi()
        {
            if (exiting) return;
            TrimMemory();
            var t = new System.Windows.Forms.Timer();
            t.Interval = 180;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                TrimMemory();
            };
            t.Start();
        }

        // ---------- 退出 ----------

        public void ExitApp()
        {
            if (notesForm != null && !notesForm.IsDisposed)
            {
                notesForm.Close();
                if (notesForm != null && !notesForm.IsDisposed) return; // 用户取消
            }
            exiting = true;
            try { if (heartbeat != null) { heartbeat.Stop(); heartbeat.Dispose(); } } catch { }
            try { core.Shutdown(DateTime.UtcNow); } catch (Exception ex) { ErrorLog.Write("exit.shutdown", ex); }
            try { SettingsStore.Save(AppPaths.ConfigFile, settings); } catch { }
            try { if (showWait != null) showWait.Unregister(null); } catch { }
            try
            {
                if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Dispose(); settingsForm = null; }
                if (mainForm != null && !mainForm.IsDisposed) { mainForm.Dispose(); mainForm = null; }
                if (statsForm != null && !statsForm.IsDisposed) { statsForm.Dispose(); statsForm = null; }
                if (dataForm != null && !dataForm.IsDisposed) { dataForm.Dispose(); dataForm = null; }
            }
            catch { }
            try
            {
                if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
                if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
                if (trayIcon != null && ownsIcon) trayIcon.Dispose();
            }
            catch { }
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (heartbeat != null) heartbeat.Dispose(); } catch { }
                try { if (tray != null) tray.Dispose(); } catch { }
                try { if (trayMenu != null) trayMenu.Dispose(); } catch { }
                try { if (trayIcon != null && ownsIcon) trayIcon.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
