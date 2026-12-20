using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 开发期多显示器 DPI 探针：真实窗口从左屏(96 DPI)移到右屏(120 DPI)，读取系统实际客户区/DPI，
    /// 抓取右屏 125% 截图，再移回左屏确认尺寸恢复。只在测试隔离数据目录中运行。
    /// </summary>
    static class DpiProbe
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

        [STAThread]
        static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(DpiProbe).Assembly.Location));
            string data = Path.Combine(root, "tmp", "dpiprobe");
            if (Directory.Exists(data)) Directory.Delete(data, true);
            AppPaths.Init(root, data);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var app = new AppContext(false, false, null);
            string shots = Path.Combine(root, "tmp", "dpi-shots");
            Directory.CreateDirectory(shots);
            try
            {
                Invoke(app, "ShowMain");
                Application.DoEvents();
                Form main = Field<Form>(app, "mainForm");
                Check(main, "main", shots);

                app.ShowSettings(); Application.DoEvents();
                Check(Field<Form>(app, "settingsForm"), "settings", shots);
                app.ShowNotes(); Application.DoEvents();
                Check(Field<Form>(app, "notesForm"), "notes", shots);
                app.ShowData(); Application.DoEvents();
                Check(Field<Form>(app, "dataForm"), "data", shots);
                app.ShowStats(); Application.DoEvents();
                Check(Field<Form>(app, "statsForm"), "stats", shots);
            }
            catch (Exception ex)
            {
                Console.WriteLine("EXCEPTION: " + ex);
                Environment.Exit(2);
            }
            Environment.Exit(0);
            return 0;
        }

        static void Invoke(object target, string method)
        {
            MethodInfo mi = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (mi == null) throw new MissingMethodException(method);
            mi.Invoke(target, null);
        }

        static T Field<T>(object target, string name) where T : class
        {
            FieldInfo fi = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return fi == null ? null : fi.GetValue(target) as T;
        }

        static string Info(IntPtr h)
        {
            RECT r, c;
            GetWindowRect(h, out r);
            GetClientRect(h, out c);
            return "outer=" + (r.R - r.L) + "x" + (r.B - r.T) + " client=" + c.R + "x" + c.B + " dpi=" + GetDpiForWindow(h) + " at=" + r.L + "," + r.T;
        }

        static bool WaitDpi(IntPtr h, uint wanted)
        {
            for (int i = 0; i < 40; i++)
            {
                Application.DoEvents();
                if (GetDpiForWindow(h) == wanted) { System.Threading.Thread.Sleep(120); Application.DoEvents(); return true; }
                System.Threading.Thread.Sleep(50);
            }
            return false;
        }

        static void Check(Form form, string name, string shots)
        {
            if (form == null) throw new InvalidOperationException(name + " not created");
            IntPtr h = form.Handle;
            form.Activate();
            Application.DoEvents();
            string before = Info(h);
            SetWindowPos(h, IntPtr.Zero, 2000, 70, form.Width, form.Height, 0x0004 | 0x0010);
            bool reached = WaitDpi(h, 120);
            string right = Info(h);
            Console.WriteLine(name + " 100%: " + before);
            Console.WriteLine(name + " 125%: " + right + " reached=" + reached);
            Capture(h, Path.Combine(shots, name + "-125.png"));
            // 移回左屏：按当前外框尺寸移动，系统会再次发送 WM_DPICHANGED。
            SetWindowPos(h, IntPtr.Zero, 220, 120, form.Width, form.Height, 0x0004 | 0x0010);
            bool back = WaitDpi(h, 96);
            Console.WriteLine(name + " back: " + Info(h) + " reached=" + back);
            Capture(h, Path.Combine(shots, name + "-back.png"));
            form.Close();
            Application.DoEvents();
        }

        static void Capture(IntPtr h, string path)
        {
            RECT r;
            GetWindowRect(h, out r);
            int w = r.R - r.L, ht = r.B - r.T;
            using (var bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.L, r.T, 0, 0, new Size(w, ht));
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
