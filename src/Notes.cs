using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DailyPlan
{
    sealed class NoteEntry
    {
        public string Id;
        public string DayKey;
        public string FilePath;
        public DateTime CreatedUtc;
        public DateTime UpdatedUtc;
        public string Content;
    }

    /// <summary>每条学习记录一个纯文本文件，目录按本地日期分组，不依赖数据库。</summary>
    static class NotesStore
    {
        static string DayDir(string dayKey)
        {
            return Path.Combine(AppPaths.NotesDir, dayKey);
        }

        static string Normalize(string content)
        {
            return (content ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }

        public static List<NoteEntry> ListNotes(string dayKey)
        {
            var list = new List<NoteEntry>();
            string dir = DayDir(dayKey);
            if (!Directory.Exists(dir)) return list;
            string[] files = Directory.GetFiles(dir, "*.txt");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                NoteEntry n = ReadNote(file, dayKey);
                if (n != null) list.Add(n);
            }
            list.Sort(delegate(NoteEntry a, NoteEntry b)
            {
                int c = a.CreatedUtc.CompareTo(b.CreatedUtc);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Id, b.Id);
            });
            return list;
        }

        /// <summary>当天记录文件的轻量版本戳：只有文件增删或内容写入变化时才需要重新解析预览。</summary>
        public static long GetDayStamp(string dayKey)
        {
            string dir = DayDir(dayKey);
            if (!Directory.Exists(dir)) return 0;
            try
            {
                string[] files = Directory.GetFiles(dir, "*.txt");
                Array.Sort(files, StringComparer.Ordinal);
                long stamp = files.Length;
                for (int i = 0; i < files.Length; i++)
                {
                    var fi = new FileInfo(files[i]);
                    long len = fi.Exists ? fi.Length : 0;
                    long ticks = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0;
                    stamp = stamp * 31 + len;
                    stamp = stamp * 31 + ticks;
                }
                return stamp;
            }
            catch { return -1; }
        }

        static NoteEntry ReadNote(string path, string dayKey)
        {
            try
            {
                string raw = AtomicFile.ReadAllText(path);
                DateTime created = default(DateTime);
                DateTime updated = default(DateTime);
                string content = raw;
                using (var sr = new StringReader(raw))
                {
                    string l1 = sr.ReadLine();
                    string l2 = sr.ReadLine();
                    string l3 = sr.ReadLine();
                    if (l1 != null && l2 != null && l3 == "---" &&
                        l1.StartsWith("created=", StringComparison.Ordinal) &&
                        l2.StartsWith("updated=", StringComparison.Ordinal))
                    {
                        created = TimeUtil.ParseUtc(l1.Substring(8), DateTime.MinValue);
                        updated = TimeUtil.ParseUtc(l2.Substring(8), created);
                        content = sr.ReadToEnd();
                    }
                }
                if (created == DateTime.MinValue)
                {
                    created = File.GetCreationTimeUtc(path);
                    updated = File.GetLastWriteTimeUtc(path);
                }
                if (updated == DateTime.MinValue) updated = created;
                string name = Path.GetFileNameWithoutExtension(path);
                int us = name.IndexOf('_');
                string id = us >= 0 && us + 1 < name.Length ? name.Substring(us + 1) : name;
                int extra = id.IndexOf('_');
                if (extra > 0) id = id.Substring(0, extra);
                return new NoteEntry
                {
                    Id = id,
                    DayKey = dayKey,
                    FilePath = path,
                    CreatedUtc = DateTime.SpecifyKind(created, DateTimeKind.Utc),
                    UpdatedUtc = DateTime.SpecifyKind(updated, DateTimeKind.Utc),
                    Content = content
                };
            }
            catch (Exception ex)
            {
                ErrorLog.Write("notes.read " + path, ex);
                return null;
            }
        }

        static string BuildFileText(DateTime createdUtc, DateTime updatedUtc, string content)
        {
            var sb = new StringBuilder();
            sb.Append("created=").Append(TimeUtil.FormatUtc(createdUtc)).Append('\n');
            sb.Append("updated=").Append(TimeUtil.FormatUtc(updatedUtc)).Append('\n');
            sb.Append("---\n");
            sb.Append(content ?? "");
            return sb.ToString();
        }

        public static NoteEntry Add(string dayKey, string content, DateTime utcNow)
        {
            string text = Normalize(content);
            if (text.Length == 0) throw new ArgumentException("记录内容不能为空。");
            DateTime now = TimeUtil.AsUtc(utcNow);
            string dir = DayDir(dayKey);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string id = Guid.NewGuid().ToString("N").Substring(0, 6);
            string baseName = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + "_" + id;
            string path = Path.Combine(dir, baseName + ".txt");
            int suffix = 1;
            while (File.Exists(path))
            {
                path = Path.Combine(dir, baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture) + ".txt");
                suffix++;
            }
            AtomicFile.WriteAllText(path, BuildFileText(now, now, text));
            return new NoteEntry
            {
                Id = id,
                DayKey = dayKey,
                FilePath = path,
                CreatedUtc = now,
                UpdatedUtc = now,
                Content = text
            };
        }

        public static NoteEntry Update(NoteEntry note, string content, DateTime utcNow)
        {
            string text = Normalize(content);
            if (text.Length == 0) throw new ArgumentException("记录内容不能为空。");
            DateTime now = TimeUtil.AsUtc(utcNow);
            AtomicFile.WriteAllText(note.FilePath, BuildFileText(note.CreatedUtc, now, text));
            note.UpdatedUtc = now;
            note.Content = text;
            return note;
        }

        public static void Delete(NoteEntry note)
        {
            try
            {
                if (!Directory.Exists(AppPaths.TrashDir)) Directory.CreateDirectory(AppPaths.TrashDir);
                string target = Path.Combine(AppPaths.TrashDir,
                    note.DayKey + "_" + Path.GetFileName(note.FilePath));
                if (File.Exists(target)) target += "." + DateTime.Now.Ticks.ToString(CultureInfo.InvariantCulture);
                File.Move(note.FilePath, target);
            }
            catch (Exception ex) { ErrorLog.Write("notes.delete", ex); throw; }
        }
    }
}
