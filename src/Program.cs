using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DailyPlan
{
    static class Native
    {
        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }

    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppName = "DailyPlan";

        static string ExePath { get { return Application.ExecutablePath; } }
        static string RunValue { get { return "\"" + ExePath + "\" --autostart"; } }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return false;
                    string v = k.GetValue(AppName) as string;
                    return !string.IsNullOrEmpty(v);
                }
            }
            catch { return false; }
        }

        public static bool PointsToCurrentExe()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return false;
                    string v = k.GetValue(AppName) as string;
                    if (string.IsNullOrEmpty(v)) return false;
                    return v.Trim().StartsWith("\"" + ExePath + "\"", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public static bool Enable()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k == null) return false;
                    k.SetValue(AppName, RunValue, RegistryValueKind.String);
                    return true;
                }
            }
            catch (Exception ex) { ErrorLog.Write("autostart.enable", ex); return false; }
        }

        public static bool Disable()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return true;
                    k.DeleteValue(AppName, false);
                    return true;
                }
            }
            catch (Exception ex) { ErrorLog.Write("autostart.disable", ex); return false; }
        }

        public static void RepairIfNeeded()
        {
            if (IsEnabled() && !PointsToCurrentExe()) Enable();
        }
    }

    static class Program
    {
        public static AppContext App;
        const string MutexName = "DailyPlan_SingleInstance_v1";
        const string ShowEventName = "DailyPlan_ShowWindow_v1";

        [STAThread]
        static int Main(string[] args)
        {
            bool autoStart = false;
            string dataDir = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase)) autoStart = true;
                else if (string.Equals(a, "--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    dataDir = args[++i];
                }
            }

            string exeDir = null;
            try { exeDir = Path.GetDirectoryName(Application.ExecutablePath); } catch { }
            if (string.IsNullOrEmpty(exeDir)) exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (!string.IsNullOrEmpty(dataDir)) dataDir = Path.GetFullPath(dataDir);
            AppPaths.Init(exeDir, dataDir);
            bool allowRegistry = string.IsNullOrEmpty(dataDir);

            bool created = false;
            Mutex mutex = null;
            try
            {
                mutex = new Mutex(true, MutexName, out created);
            }
            catch (AbandonedMutexException)
            {
                created = true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("mutex", ex);
                created = true;
            }

            using (mutex)
            {
                if (!created)
                {
                    try
                    {
                        using (EventWaitHandle existing = EventWaitHandle.OpenExisting(ShowEventName))
                            existing.Set();
                    }
                    catch { }
                    return 0;
                }

                EventWaitHandle showEvent = null;
                try { showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName); }
                catch (Exception ex) { ErrorLog.Write("event.create", ex); }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    ErrorLog.Write("ui.exception", e.Exception);
                    try
                    {
                        MessageBox.Show("程序遇到错误，已记录到 logs/error.log。\n" + e.Exception.Message,
                            "每日安排", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    catch { }
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    ErrorLog.Write("domain.exception", e.ExceptionObject as Exception);
                };

                App = new AppContext(!autoStart, allowRegistry, showEvent);
                Application.Run(App);
                if (showEvent != null) showEvent.Dispose();
            }
            return 0;
        }
    }
}
