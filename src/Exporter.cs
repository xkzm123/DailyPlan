using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DailyPlan
{
    sealed class ExportResult
    {
        public string MarkdownPath;
        public string JsonPath;
        public int DayCount;
    }

    /// <summary>导出给 AI 的 Markdown 摘要和固定结构 JSON；按天流式读写。</summary>
    static class AiExporter
    {
        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static ExportResult ExportAi(TimerEngine core, int days, bool all, DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            TimeZoneInfo tz = core.TimeZone;
            string todayKey = TimeUtil.DayKey(utcNow, tz, core.DayStartHour);
            DateTime today = TimeUtil.ParseDayKey(todayKey);
            DateTime start;
            if (all)
            {
                start = FindEarliestDay(today);
            }
            else
            {
                if (days < 1) days = 7;
                if (days > 3660) days = 3660;
                start = today.AddDays(-(days - 1));
            }
            if (start > today) start = today;
            int dayCount = (today - start).Days + 1;

            string mdPath = Path.Combine(AppPaths.ExportsDir, "ai-context.md");
            string jsonPath = Path.Combine(AppPaths.ExportsDir, "daily-export.json");
            string mdTmp = mdPath + ".tmp";
            string jsonTmp = jsonPath + ".tmp";

            using (var md = NewWriter(mdTmp))
            using (var js = NewWriter(jsonTmp))
            {
                md.WriteLine("# 每日安排导出");
                md.WriteLine("- 导出时间：" + TimeUtil.FormatLocalIso(utcNow, tz));
                md.WriteLine("- 时区：" + TimeZoneLabel(tz));
                md.WriteLine("- 数据版本：daily-export/v1");
                md.WriteLine();

                js.WriteLine("{");
                js.WriteLine("  \"schema\": \"daily-export/v1\",");
                js.WriteLine("  \"generated_at\": " + JsonString(TimeUtil.FormatLocalIso(utcNow, tz)) + ",");
                js.WriteLine("  \"timezone\": " + JsonString(TimeZoneLabel(tz)) + ",");
                js.WriteLine("  \"days\": [");

                bool firstDay = true;
                for (int i = 0; i < dayCount; i++)
                {
                    string dayKey = start.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    List<DayTimerRow> rows = core.GetDayRows(dayKey, utcNow);
                    List<TimerSegment> segments = core.GetDaySegments(dayKey, utcNow);
                    List<NoteEntry> notes = NotesStore.ListNotes(dayKey);

                    md.WriteLine("## " + dayKey);
                    md.WriteLine("| 项目 | 已投入 | 目标 | 完成度 |");
                    md.WriteLine("| --- | ---: | ---: | ---: |");
                    if (rows.Count == 0)
                    {
                        md.WriteLine("| （无计时器） | 00:00:00 | 00:00:00 | 0% |");
                    }
                    else
                    {
                        foreach (DayTimerRow r in rows)
                        {
                            double pct = r.TargetSec > 0 ? r.ElapsedSec * 100.0 / r.TargetSec : 0;
                            md.WriteLine("| " + EscapeMdCell(r.Name) + " | " + TimeUtil.FormatDuration(r.ElapsedSec)
                                + " | " + TimeUtil.FormatDuration(r.TargetSec) + " | "
                                + Math.Round(pct, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "% |");
                        }
                    }
                    md.WriteLine();
                    md.WriteLine("### 计时片段（每次暂停保存一段）");
                    if (segments.Count == 0)
                    {
                        md.WriteLine("（无计时片段）");
                    }
                    else
                    {
                        foreach (TimerSegment seg in segments)
                        {
                            md.WriteLine("- " + EscapeMdCell(seg.TimerName) + "："
                                + TimeUtil.FormatLocalClock(seg.StartUtc, tz) + "–" + TimeUtil.FormatLocalClock(seg.EndUtc, tz)
                                + "（" + TimeUtil.FormatDuration(seg.DurationSec) + (seg.Running ? "，进行中" : "") + "）");
                        }
                    }
                    md.WriteLine();
                    md.WriteLine("### 学习记录");
                    if (notes.Count == 0)
                    {
                        md.WriteLine("（无记录）");
                    }
                    else
                    {
                        foreach (NoteEntry n in notes)
                        {
                            string[] lines = (n.Content ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                            for (int li = 0; li < lines.Length; li++)
                            {
                                if (li == 0) md.WriteLine("- " + TimeUtil.FormatLocalTime(n.CreatedUtc, tz) + " " + lines[li]);
                                else md.WriteLine("  " + lines[li]);
                            }
                        }
                    }
                    md.WriteLine();

                    if (!firstDay) js.WriteLine(",");
                    firstDay = false;
                    js.WriteLine("    {");
                    js.WriteLine("      \"date\": " + JsonString(dayKey) + ",");
                    js.WriteLine("      \"timers\": [");
                    for (int ri = 0; ri < rows.Count; ri++)
                    {
                        DayTimerRow r = rows[ri];
                        js.WriteLine("        {\"id\": " + JsonString(r.Id) + ", \"name\": " + JsonString(r.Name)
                            + ", \"target_sec\": " + r.TargetSec.ToString(CultureInfo.InvariantCulture)
                            + ", \"elapsed_sec\": " + r.ElapsedSec.ToString(CultureInfo.InvariantCulture)
                            + ", \"completed\": " + (r.Completed ? "true" : "false") + "}"
                            + (ri + 1 < rows.Count ? "," : ""));
                    }
                    js.WriteLine("      ],");
                    js.WriteLine("      \"segments\": [");
                    for (int si = 0; si < segments.Count; si++)
                    {
                        TimerSegment seg = segments[si];
                        js.WriteLine("        {\"timer_id\": " + JsonString(seg.TimerId)
                            + ", \"timer_name\": " + JsonString(seg.TimerName)
                            + ", \"start_at\": " + JsonString(TimeUtil.FormatLocalIso(seg.StartUtc, tz))
                            + ", \"end_at\": " + JsonString(TimeUtil.FormatLocalIso(seg.EndUtc, tz))
                            + ", \"duration_sec\": " + seg.DurationSec.ToString(CultureInfo.InvariantCulture)
                            + ", \"running\": " + (seg.Running ? "true" : "false") + "}"
                            + (si + 1 < segments.Count ? "," : ""));
                    }
                    js.WriteLine("      ],");
                    js.WriteLine("      \"notes\": [");
                    for (int ni = 0; ni < notes.Count; ni++)
                    {
                        NoteEntry n = notes[ni];
                        js.WriteLine("        {\"id\": " + JsonString(n.Id)
                            + ", \"created_at\": " + JsonString(TimeUtil.FormatLocalIso(n.CreatedUtc, tz))
                            + ", \"updated_at\": " + JsonString(TimeUtil.FormatLocalIso(n.UpdatedUtc, tz))
                            + ", \"content\": " + JsonString(n.Content) + "}"
                            + (ni + 1 < notes.Count ? "," : ""));
                    }
                    js.WriteLine("      ]");
                    js.WriteLine("    }");
                }

                js.WriteLine();
                js.WriteLine("  ]");
                js.WriteLine("}");

                md.WriteLine("---");
                md.WriteLine("## 分析请求（可删改）");
                md.WriteLine("请基于以上事实：1. 指出 2–3 个模式；2. 给出明天最多 3 项可执行调整，每项不超过 30 分钟；3. 不要泛泛鼓励，先引用数据再下判断。");
            }

            AtomicFile.CommitTemp(jsonTmp, jsonPath);
            AtomicFile.CommitTemp(mdTmp, mdPath);

            return new ExportResult { MarkdownPath = mdPath, JsonPath = jsonPath, DayCount = dayCount };
        }

        static StreamWriter NewWriter(string path)
        {
            var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var sw = new StreamWriter(fs, Utf8NoBom);
            sw.NewLine = "\n";
            return sw;
        }

        static DateTime FindEarliestDay(DateTime today)
        {
            DateTime earliest = today;
            try
            {
                foreach (string file in Directory.GetFiles(AppPaths.DaysDir, "*.log"))
                {
                    DateTime d;
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d <= today && d < earliest)
                        earliest = d;
                }
                foreach (string dir in Directory.GetDirectories(AppPaths.NotesDir))
                {
                    DateTime d;
                    if (DateTime.TryParseExact(Path.GetFileName(dir), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d <= today && d < earliest)
                        earliest = d;
                }
            }
            catch (Exception ex) { ErrorLog.Write("export.earliest", ex); }
            return earliest;
        }

        static string TimeZoneLabel(TimeZoneInfo tz)
        {
            if (tz == null) return "Local";
            if (string.Equals(tz.Id, "China Standard Time", StringComparison.OrdinalIgnoreCase)) return "Asia/Shanghai";
            return tz.Id;
        }

        static string EscapeMdCell(string s)
        {
            return (s ?? "").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }

        static string JsonString(string s)
        {
            var sb = new StringBuilder();
            sb.Append('"');
            if (s != null)
            {
                foreach (char ch in s)
                {
                    switch (ch)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(ch);
                            break;
                    }
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
