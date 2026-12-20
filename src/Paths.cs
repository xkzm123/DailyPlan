using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DailyPlan
{
    /// <summary>运行目录约定：exe 同目录便携运行；--data-dir 可把数据隔离到别处。</summary>
    static class AppPaths
    {
        public static string BaseDir;
        public static string RootDir;
        public static string ConfigDir;
        public static string ConfigFile;
        public static string DataDir;
        public static string TimersFile;
        public static string DaysDir;
        public static string NotesDir;
        public static string TrashDir;
        public static string ExportsDir;
        public static string BackupsDir;
        public static string LogsDir;
        public static string ErrorLogFile;
        public static string IconFile;
        public static string TrayIconFile;

        public static void Init(string exeDir, string dataRoot)
        {
            BaseDir = exeDir;
            RootDir = string.IsNullOrEmpty(dataRoot) ? exeDir : dataRoot;
            ConfigDir = Ensure(Path.Combine(RootDir, "config"));
            DataDir = Ensure(Path.Combine(RootDir, "data"));
            DaysDir = Ensure(Path.Combine(DataDir, "days"));
            NotesDir = Ensure(Path.Combine(DataDir, "notes"));
            TrashDir = Ensure(Path.Combine(DataDir, "trash"));
            ExportsDir = Ensure(Path.Combine(RootDir, "exports"));
            BackupsDir = Ensure(Path.Combine(RootDir, "backups"));
            LogsDir = Ensure(Path.Combine(RootDir, "logs"));

            ConfigFile = Path.Combine(ConfigDir, "settings.ini");
            TimersFile = Path.Combine(DataDir, "timers.tsv");
            ErrorLogFile = Path.Combine(LogsDir, "error.log");
            IconFile = Path.Combine(exeDir, "DailyPlan.ico");
            TrayIconFile = Path.Combine(exeDir, "DailyPlan.tray.ico");
        }

        static string Ensure(string dir)
        {
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch { }
            return dir;
        }
    }

    static class AtomicFile
    {
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void WriteAllText(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            byte[] bytes = Utf8NoBom.GetBytes(text ?? "");
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            CommitTemp(tmp, path);
        }

        public static void CommitTemp(string tmp, string path)
        {
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null);
                    return;
                }
                catch
                {
                    try { File.Delete(path); } catch { }
                }
            }
            File.Move(tmp, path);
        }

        public static void AppendLine(string path, string line)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            byte[] bytes = Utf8NoBom.GetBytes((line ?? "") + "\n");
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
        }

        public static string ReadAllText(string path)
        {
            return File.ReadAllText(path, Utf8NoBom);
        }
    }

    static class ErrorLog
    {
        const long MaxBytes = 256 * 1024;

        public static void Write(string where, Exception ex)
        {
            Write(where, ex == null ? "unknown error" : ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace);
        }

        public static void Write(string where, string message)
        {
            try
            {
                if (string.IsNullOrEmpty(AppPaths.ErrorLogFile)) return;
                try
                {
                    var fi = new FileInfo(AppPaths.ErrorLogFile);
                    if (fi.Exists && fi.Length > MaxBytes)
                    {
                        string old = AppPaths.ErrorLogFile + ".old";
                        try { if (File.Exists(old)) File.Delete(old); } catch { }
                        try { File.Move(AppPaths.ErrorLogFile, old); } catch { }
                    }
                }
                catch { }
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                    + " [" + where + "] " + (message ?? "");
                AtomicFile.AppendLine(AppPaths.ErrorLogFile, line);
            }
            catch { }
        }
    }

    static class Backup
    {
        public static void BackupIfNeeded(string dayKey, int keepDays)
        {
            try
            {
                if (string.IsNullOrEmpty(AppPaths.DataDir) || string.IsNullOrEmpty(AppPaths.BackupsDir)) return;
                string target = Path.Combine(AppPaths.BackupsDir, dayKey);
                if (!Directory.Exists(target))
                {
                    string tmp = target + ".tmp";
                    try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                    CopyDirectory(AppPaths.DataDir, tmp);
                    try
                    {
                        Directory.Move(tmp, target);
                    }
                    catch
                    {
                        try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                        throw;
                    }
                }
                Prune(keepDays);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("backup", ex);
            }
        }

        static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
            }
            foreach (string dir in Directory.GetDirectories(source))
            {
                CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
            }
        }

        static void Prune(int keepDays)
        {
            if (keepDays < 1) return;
            var dirs = new List<string>(Directory.GetDirectories(AppPaths.BackupsDir));
            dirs.Sort(StringComparer.Ordinal);
            int removeCount = dirs.Count - keepDays;
            for (int i = 0; i < removeCount; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                DateTime parsed;
                if (!DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) continue;
                try { Directory.Delete(dirs[i], true); } catch { }
            }
        }
    }
}
