using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>开发期离屏截图：不依赖屏幕录制，直接让窗体绘制到位图，用于检查布局。</summary>
    static class UiShot
    {
        static void Advance(TimerEngine e, DateTime from, DateTime to)
        {
            DateTime t = from;
            while (t < to)
            {
                t = t.AddSeconds(10);
                if (t > to) t = to;
                e.Tick(t);
            }
        }

        [STAThread]
        static int Main()
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(UiShot).Assembly.Location));
            string data = Path.Combine(root, "tmp", "uishot");
            if (Directory.Exists(data)) Directory.Delete(data, true);
            AppPaths.Init(root, data);
            DateTime now = DateTime.UtcNow;

            var seed = new TimerEngine(TimeZoneInfo.Local, 0);
            seed.Load(now.AddHours(-6));
            DateTime t = now.AddHours(-4);
            seed.Toggle("exercise", t);
            // 锻炼目标 1 小时：多计 5 分钟，用于同时展示“已达标”的奶油色卡片。
            Advance(seed, t, t.AddSeconds(3900));
            seed.Pause(t.AddSeconds(3900));
            DateTime s = now.AddSeconds(-8076);
            seed.Toggle("study", s);
            Advance(seed, s, now);
            string dayKey = TimeUtil.DayKey(now, TimeZoneInfo.Local, 0);
            NotesStore.Add(dayKey, "读完所有权章节，仍然不理解 Pin。\n做了两道生命周期练习题，第二题卡住。", now.AddHours(-2));
            NotesStore.Add(dayKey, "把明天的最小任务写成三十分钟以内。", now.AddMinutes(-30));

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var app = new AppContext(false, false, null);
            app.ToggleTimer("study");
            string docs = Path.Combine(root, "docs");
            Directory.CreateDirectory(docs);

            Invoke(app, "ShowMain");
            Application.DoEvents();
            Form main = Field<Form>(app, "mainForm");
            Shot(main, Path.Combine(docs, "main.png"), true);

            Invoke(app, "ShowNotes");
            Application.DoEvents();
            Form notes = Field<Form>(app, "notesForm");
            Shot(notes, Path.Combine(docs, "notes.png"), true);
            notes.Close();
            Application.DoEvents();

            Invoke(app, "ShowSettings");
            Application.DoEvents();
            Form settings = Field<Form>(app, "settingsForm");
            Shot(settings, Path.Combine(docs, "settings.png"), true);
            settings.Close();
            Application.DoEvents();

            app.ShowStats();
            Application.DoEvents();
            Form stats = Field<Form>(app, "statsForm");
            Shot(stats, Path.Combine(docs, "stats.png"), true);
            stats.Close();
            Application.DoEvents();

            app.ShowData();
            Application.DoEvents();
            Form dataFormShot = Field<Form>(app, "dataForm");
            Shot(dataFormShot, Path.Combine(docs, "data.png"), true);
            dataFormShot.Close();
            Application.DoEvents();

            AiExporter.ExportAi(app.Core, 7, false, DateTime.UtcNow);

            // 额外计时器只用于验证“超过 3 个时滚动”，输出到临时目录，不进入正式截图。
            app.Core.AddTimer("阅读", 1800, DateTime.UtcNow);
            app.Core.AddTimer("复盘", 1800, DateTime.UtcNow);
            main.Invalidate();
            Application.DoEvents();
            string tmpDir = Path.Combine(root, "tmp");
            Directory.CreateDirectory(tmpDir);
            Shot(main, Path.Combine(tmpDir, "main-more.png"), true);
            MethodInfo wheel = typeof(MainForm).GetMethod("OnMouseWheel", BindingFlags.Instance | BindingFlags.NonPublic);
            wheel.Invoke(main, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, -120) });
            Application.DoEvents();
            Shot(main, Path.Combine(tmpDir, "main-scroll1.png"), true);
            wheel.Invoke(main, new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, -120) });
            Application.DoEvents();
            Shot(main, Path.Combine(tmpDir, "main-scroll2.png"), true);

            main.Close();
            Application.DoEvents();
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

        static void Shot(Form form, string path, bool clientOnly)
        {
            if (!clientOnly)
            {
                using (var bmp = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb))
                {
                    form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                    bmp.Save(path, ImageFormat.Png);
                }
                Console.WriteLine("shot: " + path + " " + form.Width + "x" + form.Height);
                return;
            }
            // 带标题栏的窗体 DrawToBitmap 会把客户区画在窗口坐标里；先画整窗，再裁出客户区。
            Point origin = form.PointToScreen(Point.Empty);
            origin.Offset(-form.Left, -form.Top);
            using (var full = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb))
            {
                form.DrawToBitmap(full, new Rectangle(0, 0, form.Width, form.Height));
                Rectangle client = new Rectangle(origin.X, origin.Y, form.ClientSize.Width, form.ClientSize.Height);
                client.Intersect(new Rectangle(0, 0, full.Width, full.Height));
                using (var crop = full.Clone(client, full.PixelFormat))
                    crop.Save(path, ImageFormat.Png);
                Console.WriteLine("shot: " + path + " " + client.Width + "x" + client.Height + " origin=" + origin);
            }
        }
    }
}
