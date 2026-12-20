using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DailyPlan
{
    sealed class AppSettings
    {
        public int DayStartHour = 0;

        public AppSettings Clone()
        {
            var c = new AppSettings();
            c.DayStartHour = DayStartHour;
            return c;
        }
    }

    static class SettingsStore
    {
        public static AppSettings Load(string path)
        {
            var s = new AppSettings();
            try
            {
                if (!File.Exists(path)) return s;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (string.Equals(key, "day_start_hour", StringComparison.OrdinalIgnoreCase))
                    {
                        int h;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
                            s.DayStartHour = Math.Max(0, Math.Min(23, h));
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("settings.load", ex); }
            return s;
        }

        public static void Save(string path, AppSettings s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 每日安排配置文件（UTF-8）");
            sb.AppendLine("# day_start_hour：每天几点切换日期，0 = 本地午夜，4 = 凌晨 4 点");
            sb.AppendLine("day_start_hour=" + s.DayStartHour.ToString(CultureInfo.InvariantCulture));
            AtomicFile.WriteAllText(path, sb.ToString());
        }
    }

    static class TimeUtil
    {
        public const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        static readonly string[] WeekNames = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        public static DateTime AsUtc(DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Utc) return dt;
            if (dt.Kind == DateTimeKind.Local) return dt.ToUniversalTime();
            return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        }

        public static string FormatUtc(DateTime utc)
        {
            return AsUtc(utc).ToString(UtcFormat, CultureInfo.InvariantCulture);
        }

        public static DateTime ParseUtc(string text, DateTime fallback)
        {
            DateTime dt;
            if (DateTime.TryParseExact(text, UtcFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt))
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                return AsUtc(dt);
            return fallback;
        }

        static DateTime LocalToUtc(DateTime local, TimeZoneInfo tz)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (tz.IsInvalidTime(local)) local = local.AddHours(1);
            if (tz.IsAmbiguousTime(local))
            {
                TimeSpan[] offsets = tz.GetAmbiguousTimeOffsets(local);
                TimeSpan off = offsets[0];
                for (int i = 1; i < offsets.Length; i++) if (offsets[i] > off) off = offsets[i];
                local = local - off;
                return DateTime.SpecifyKind(local, DateTimeKind.Utc);
            }
            return TimeZoneInfo.ConvertTimeToUtc(local, tz);
        }

        public static DateTime LocalDayStartUtc(DateTime localDate, TimeZoneInfo tz, int dayStartHour)
        {
            DateTime local = localDate.Date.AddHours(Math.Max(0, Math.Min(23, dayStartHour)));
            return LocalToUtc(local, tz);
        }

        public static DateTime LocalDayEndUtc(DateTime localDate, TimeZoneInfo tz, int dayStartHour)
        {
            return LocalDayStartUtc(localDate.AddDays(1), tz, dayStartHour);
        }

        public static string DayKey(DateTime utc, TimeZoneInfo tz, int dayStartHour)
        {
            utc = AsUtc(utc);
            DateTime local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
            local = local.AddHours(-Math.Max(0, Math.Min(23, dayStartHour)));
            return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static DateTime ParseDayKey(string dayKey)
        {
            DateTime d;
            if (DateTime.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return DateTime.SpecifyKind(d.Date, DateTimeKind.Unspecified);
            return DateTime.Today;
        }

        public static string FormatLocalIso(DateTime utc, TimeZoneInfo tz)
        {
            utc = AsUtc(utc);
            TimeSpan off = tz.GetUtcOffset(utc);
            return new DateTimeOffset(utc).ToOffset(off).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        public static string FormatLocalTime(DateTime utc, TimeZoneInfo tz)
        {
            utc = AsUtc(utc);
            return TimeZoneInfo.ConvertTimeFromUtc(utc, tz).ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        public static string FormatLocalClock(DateTime utc, TimeZoneInfo tz)
        {
            utc = AsUtc(utc);
            return TimeZoneInfo.ConvertTimeFromUtc(utc, tz).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }

        public static string FormatChineseDate(DateTime localDate, bool withYear)
        {
            string s = withYear
                ? localDate.ToString("yyyy年M月d日", CultureInfo.InvariantCulture)
                : localDate.ToString("M月d日", CultureInfo.InvariantCulture);
            return s + " " + WeekNames[(int)localDate.DayOfWeek];
        }

        public static string FormatDuration(long seconds)
        {
            if (seconds < 0) seconds = 0;
            long hours = seconds / 3600;
            int minutes = (int)((seconds % 3600) / 60);
            int secs = (int)(seconds % 60);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, secs);
        }
    }
}
