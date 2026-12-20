using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DailyPlan.Tests
{
    static class TestRunner
    {
        static int passed;
        static int failed;
        static TimeZoneInfo tz;

        static void Check(bool condition, string name)
        {
            if (condition) { passed++; Console.WriteLine("  PASS  " + name); }
            else { failed++; Console.WriteLine("  FAIL  " + name); }
        }

        static DateTime U(int y, int mo, int d, int h, int mi, int s)
        {
            return new DateTime(y, mo, d, h, mi, s, DateTimeKind.Utc);
        }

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

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            string repo = Path.GetDirectoryName(Path.GetDirectoryName(typeof(TestRunner).Assembly.Location));
            string root = Path.Combine(repo, "tmp", "coretests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                AppPaths.Init(root, root);
                tz = TimeZoneInfo.CreateCustomTimeZone("Test/UTC+8", TimeSpan.FromHours(8), "Test UTC+8", "Test UTC+8");
                TestBasicsAndPause();
                TestSwitchAndCompletion();
                TestCrashRecovery();
                TestSleepGap();
                TestDayRollover();
                TestTargetHistoryAndArchive();
                TestNotes();
                TestExport();
                TestSegmentsAndReset();
                TestDeleteTimer();
                TestDayStartHour();
                Console.WriteLine();
                Console.WriteLine("passed=" + passed + " failed=" + failed);
                return failed == 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine("EXCEPTION: " + ex);
                return 2;
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        static void TestBasicsAndPause()
        {
            Console.WriteLine("[basics]");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 20, 1, 0, 0);
            e.Load(t0);
            List<TimerDef> defs = e.GetTimers(true);
            Check(defs.Count == 3, "首次加载生成三个默认计时器");
            Check(e.GetTimer("study").TargetSec == 10800 && e.GetTimer("exercise").TargetSec == 3600 && e.GetTimer("outdoor").TargetSec == 1800, "默认目标 3h / 1h / 0.5h");
            Check(e.Toggle("study", t0), "开始学习计时");
            Check(e.IsRunning && e.ActiveTimerId == "study", "运行状态正确");
            e.Tick(t0.AddSeconds(10));
            e.Tick(t0.AddSeconds(16));
            Advance(e, t0.AddSeconds(16), t0.AddSeconds(300));
            Check(e.GetElapsed("study", t0.AddSeconds(300)) == 300, "运行中按秒累计");
            e.Toggle("study", t0.AddSeconds(300));
            Check(!e.IsRunning, "再次点击暂停");
            Check(e.GetElapsed("study", t0.AddSeconds(500)) == 300, "暂停后不再增长");
            string log = File.ReadAllText(Path.Combine(AppPaths.DaysDir, "2026-12-20.log"), Encoding.UTF8);
            Check((log.StartsWith("P\t") || log.Contains("\nP\t")) && log.Contains("\tstudy\t300"), "暂停写入 P 事件和实际秒数");
        }

        static void TestSwitchAndCompletion()
        {
            Console.WriteLine("[switch/completion]");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 21, 1, 0, 0);
            e.Load(t0);
            string id = e.AddTimer("背单词", 60, t0);
            Check(e.GetTimer(id) != null, "新增计时器");
            e.Toggle("exercise", t0);
            e.Tick(t0.AddSeconds(20));
            Advance(e, t0.AddSeconds(20), t0.AddSeconds(600));
            e.Toggle(id, t0.AddSeconds(600));
            Check(e.ActiveTimerId == id, "切换到新计时器");
            Check(e.GetElapsed("exercise", t0.AddSeconds(600)) == 600, "切换时自动暂停旧计时器");
            Check(e.GetNewCompletion(t0.AddSeconds(600)) == null, "未达标不提示");
            Advance(e, t0.AddSeconds(600), t0.AddSeconds(660));
            Check(e.GetNewCompletion(t0.AddSeconds(660)) == "背单词", "达标提示一次");
            Check(e.GetNewCompletion(t0.AddSeconds(700)) == null, "同一天同一目标不重复提示");
            e.Pause(t0.AddSeconds(700));
            Check(e.GetElapsed(id, t0.AddSeconds(700)) == 100, "新计时器累计 100 秒");
        }

        static void TestCrashRecovery()
        {
            Console.WriteLine("[crash recovery]");
            DateTime t0 = U(2026, 12, 22, 1, 0, 0);
            string log = Path.Combine(AppPaths.DaysDir, "2026-12-22.log");
            AtomicFile.AppendLine(log, "S\t" + TimeUtil.FormatUtc(t0) + "\texercise");
            AtomicFile.AppendLine(log, "H\t" + TimeUtil.FormatUtc(t0.AddSeconds(15)) + "\texercise");
            AtomicFile.AppendLine(log, "H\t" + TimeUtil.FormatUtc(t0.AddSeconds(30)) + "\texercise");
            var e = new TimerEngine(tz, 0);
            e.Load(t0.AddHours(2));
            Check(!e.IsRunning, "崩溃恢复后不自动继续运行");
            Check(e.GetElapsed("exercise", t0.AddHours(2)) == 30, "只结算到最后一次心跳，不计停机时间");
            string text = File.ReadAllText(log, Encoding.UTF8);
            Check(text.Contains("\texercise\t30"), "恢复时补写 P 事件");
        }

        static void TestSleepGap()
        {
            Console.WriteLine("[sleep gap]");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 23, 1, 0, 0);
            e.Load(t0);
            e.Toggle("outdoor", t0);
            e.Tick(t0.AddSeconds(10));
            e.Tick(t0.AddSeconds(25));
            e.Tick(t0.AddSeconds(3600));
            Check(e.IsRunning, "休眠醒来后仍处于运行状态");
            Check(e.GetElapsed("outdoor", t0.AddSeconds(3610)) == 35, "睡眠 1 小时不计入，只保留 25 秒加醒后 10 秒");
            e.Pause(t0.AddSeconds(3610));
            Check(e.GetElapsed("outdoor", t0.AddSeconds(5000)) == 35, "暂停后累计不变");
        }

        static void TestDayRollover()
        {
            Console.WriteLine("[day rollover]");
            var e = new TimerEngine(tz, 0);
            DateTime start = U(2026, 12, 24, 15, 59, 50); // 本地 23:59:50
            e.Load(start);
            e.Toggle("study", start);
            e.Tick(U(2026, 12, 24, 16, 0, 5)); // 本地次日 00:00:05
            Check(e.TodayKey == "2026-12-25", "跨日后 todayKey 切到新的一天");
            Check(e.GetElapsed("study", U(2026, 12, 24, 16, 0, 5)) == 5, "新一天从午夜开始只累计 5 秒");
            Dictionary<string, long> oldTotals = e.GetDayTotals("2026-12-24", U(2026, 12, 24, 16, 0, 5));
            Check(oldTotals.ContainsKey("study") && oldTotals["study"] == 10, "前一天结算到午夜共 10 秒");
            e.Pause(U(2026, 12, 24, 16, 0, 5));
            Dictionary<string, long> newTotals = e.GetDayTotals("2026-12-25", U(2026, 12, 24, 16, 0, 5));
            Check(newTotals.ContainsKey("study") && newTotals["study"] == 5, "新一天累计 5 秒");
        }

        static void TestTargetHistoryAndArchive()
        {
            Console.WriteLine("[target history/archive]");
            var e = new TimerEngine(tz, 0);
            DateTime d1 = U(2026, 12, 26, 2, 0, 0);
            e.Load(d1);
            e.UpdateTimer("study", "学习", 7200, d1);
            TimerDef oldDef = e.GetVersionForDay("study", "2026-12-25");
            TimerDef newDef = e.GetVersionForDay("study", "2026-12-26");
            Check(oldDef != null && oldDef.TargetSec == 10800, "历史日期保留旧目标 3h");
            Check(newDef != null && newDef.TargetSec == 7200, "修改当天起使用新目标 2h");
            string added = e.AddTimer("冥想", 600, d1);
            e.SetArchived(added, true, d1.AddHours(1));
            bool inOld = false, inNew = false;
            foreach (TimerDef x in e.GetTimersForDay("2026-12-26")) if (x.Id == added) inNew = true;
            foreach (TimerDef x in e.GetTimersForDay("2026-12-27")) if (x.Id == added) inOld = true;
            Check(inNew && !inOld, "归档后当天历史仍可还原，之后日期不再出现");
            e.MoveTimer("outdoor", -1, d1.AddHours(2));
            List<TimerDef> active = e.GetTimers(false);
            Check(active[0].Id == "outdoor" || active[1].Id == "outdoor", "排序操作生效");
        }

        static void TestNotes()
        {
            Console.WriteLine("[notes]");
            DateTime t0 = U(2026, 12, 27, 1, 12, 3);
            NoteEntry n = NotesStore.Add("2026-12-27", "第一行\n第二行", t0);
            List<NoteEntry> list = NotesStore.ListNotes("2026-12-27");
            Check(list.Count == 1 && list[0].Content == "第一行\n第二行", "新增并读取纯文本记录");
            Check(list[0].CreatedUtc == t0, "保留创建时间");
            NoteEntry updated = NotesStore.Update(list[0], "改过的内容", t0.AddMinutes(5));
            Check(updated.CreatedUtc == t0 && updated.UpdatedUtc == t0.AddMinutes(5), "编辑保留创建时间并更新修改时间");
            Check(NotesStore.ListNotes("2026-12-27")[0].Content == "改过的内容", "编辑写入文件");
            NotesStore.Delete(updated);
            Check(NotesStore.ListNotes("2026-12-27").Count == 0, "删除后不再出现在当天记录");
            Check(Directory.GetFiles(AppPaths.TrashDir).Length == 1, "删除是移入回收目录");
        }

        static void TestExport()
        {
            Console.WriteLine("[export]");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 28, 1, 0, 0);
            e.Load(t0);
            e.Toggle("study", t0);
            Advance(e, t0, t0.AddSeconds(125));
            e.Pause(t0.AddSeconds(125));
            NotesStore.Add("2026-12-28", "读完所有权章节，\"借用\"仍不理解。", U(2026, 12, 28, 1, 12, 3));
            ExportResult r = AiExporter.ExportAi(e, 7, false, U(2026, 12, 28, 10, 0, 0));
            Check(r.DayCount == 7 && File.Exists(r.MarkdownPath) && File.Exists(r.JsonPath), "生成 Markdown 与 JSON 两个导出文件");
            string md = File.ReadAllText(r.MarkdownPath, Encoding.UTF8);
            Check(md.Contains("# 每日安排导出") && md.Contains("| 学习 | 00:02:05 | 02:00:00 | 2% |"), "Markdown 含时长/目标/完成度，并沿用当天目标版本");
            Check(md.Contains("- 09:12 读完所有权章节"), "Markdown 含本地时间与记录原文");
            Check(md.Contains("### 计时片段（每次暂停保存一段）") && md.Contains("- 学习：09:00:00–09:02:05（00:02:05）"), "Markdown 含每段计时的起止时刻与时长");
            Check(md.Contains("## 分析请求"), "Markdown 带可删改的分析请求");
            string js = File.ReadAllText(r.JsonPath, Encoding.UTF8);
            Check(js.Contains("\"schema\": \"daily-export/v1\"") && js.Contains("\"elapsed_sec\": 125"), "JSON 含固定 schema 与秒数");
            Check(js.Contains("\"segments\": [") && js.Contains("\"timer_id\": \"study\"") && js.Contains("\"duration_sec\": 125") && js.Contains("\"start_at\": \"2026-12-28T09:00:00+08:00\""), "JSON 含计时片段数组与起止时间");
            Check(js.Contains("\\\"借用\\\""), "JSON 正确转义引号");
            Check(!File.Exists(r.MarkdownPath + ".tmp") && !File.Exists(r.JsonPath + ".tmp"), "导出完成后无残留临时文件");
        }

        static void TestSegmentsAndReset()
        {
            Console.WriteLine("[segments/reset]");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 30, 1, 0, 0);
            e.Load(t0);

            e.Toggle("study", t0);
            Advance(e, t0, t0.AddSeconds(120));
            e.Pause(t0.AddSeconds(120));
            DateTime s2 = t0.AddSeconds(300);
            e.Toggle("study", s2);
            Advance(e, s2, s2.AddSeconds(100));
            e.Pause(s2.AddSeconds(100));

            List<TimerSegment> segs = e.GetDaySegments("2026-12-30", t0.AddSeconds(500));
            Check(segs.Count == 2 && segs[0].DurationSec == 120 && segs[1].DurationSec == 100, "两次暂停分别保存两段计时片段");
            Check(segs[0].StartUtc == t0 && segs[0].EndUtc == t0.AddSeconds(120) && segs[1].StartUtc == s2 && !segs[0].Running, "片段保留各自起止时刻");
            Check(segs[0].TimerName == "学习" && segs[1].TimerName == "学习", "片段带当天计时器名称");
            string log = File.ReadAllText(Path.Combine(AppPaths.DaysDir, "2026-12-30.log"), Encoding.UTF8);
            int pCount = 0;
            foreach (string line in log.Split('\n')) if (line.StartsWith("P\t")) pCount++;
            Check(pCount == 2, "每次暂停都追加一条独立 P 片段记录");

            DateTime s3 = t0.AddSeconds(600);
            e.Toggle("study", s3);
            Advance(e, s3, s3.AddSeconds(30));
            segs = e.GetDaySegments("2026-12-30", s3.AddSeconds(30));
            Check(segs.Count == 3 && segs[2].Running && segs[2].DurationSec == 30, "正在计时的片段实时显示为进行中");
            e.Pause(s3.AddSeconds(30));
            Check(e.GetElapsed("study", s3.AddSeconds(30)) == 250, "学习累计为三段之和 120+100+30");

            DateTime ex = s3.AddSeconds(100);
            e.Toggle("exercise", ex);
            Advance(e, ex, ex.AddSeconds(60));
            e.Pause(ex.AddSeconds(60));
            Check(e.GetElapsed("exercise", ex.AddSeconds(60)) == 60, "其他计时器独立累计 60 秒");

            DateTime reset = ex.AddSeconds(120);
            bool ok = e.ResetTimerDay("study", reset);
            Check(ok && e.GetElapsed("study", reset) == 0, "清除学习今日计时后立即归零");
            Check(e.GetElapsed("exercise", reset) == 60, "清除只影响所选计时器");
            segs = e.GetDaySegments("2026-12-30", reset);
            Check(segs.Count == 1 && segs[0].TimerId == "exercise", "清除后学习片段被移除，其他计时器片段保留");
            log = File.ReadAllText(Path.Combine(AppPaths.DaysDir, "2026-12-30.log"), Encoding.UTF8);
            Check(log.Contains("\nR\t") && log.Contains("\tstudy"), "清除写入 R 重置事件而不是篡改旧记录");

            var e2 = new TimerEngine(tz, 0);
            DateTime after = reset.AddMinutes(5);
            e2.Load(after);
            Check(e2.GetElapsed("study", after) == 0 && e2.GetElapsed("exercise", after) == 60, "重启后清除结果仍生效");

            e2.Toggle("study", after);
            Advance(e2, after, after.AddSeconds(40));
            e2.Pause(after.AddSeconds(40));
            Check(e2.GetElapsed("study", after.AddSeconds(40)) == 40, "清除后新计时从零重新累计");
            segs = e2.GetDaySegments("2026-12-30", after.AddSeconds(40));
            int studySegs = 0;
            long studySec = 0;
            foreach (TimerSegment s in segs) if (s.TimerId == "study") { studySegs++; studySec += s.DurationSec; }
            Check(segs.Count == 2 && studySegs == 1 && studySec == 40, "清除后只保留重新产生的学习片段");

            DateTime act = after.AddSeconds(100);
            e2.Toggle("outdoor", act);
            Advance(e2, act, act.AddSeconds(30));
            long beforeReset = e2.GetElapsed("outdoor", act.AddSeconds(30));
            bool ok2 = e2.ResetTimerDay("outdoor", act.AddSeconds(30));
            Check(beforeReset == 30 && ok2 && !e2.IsRunning && e2.GetElapsed("outdoor", act.AddSeconds(30)) == 0, "清除正在运行的计时器会先暂停并归零");
            bool outdoorSeg = false;
            foreach (TimerSegment s in e2.GetDaySegments("2026-12-30", act.AddSeconds(30))) if (s.TimerId == "outdoor") outdoorSeg = true;
            Check(!outdoorSeg, "清除运行中计时器后其片段也不再显示");
        }

        static void TestDeleteTimer()
        {
            Console.WriteLine("[delete timer]");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 31, 1, 0, 0);
            e.Load(t0);
            string id = e.AddTimer("临时任务", 600, t0.AddDays(-1));
            // 前一天已有一段 90 秒历史记录，用于验证删除后历史仍保留。
            AtomicFile.AppendLine(Path.Combine(AppPaths.DaysDir, "2026-12-30.log"),
                "P\t" + TimeUtil.FormatUtc(t0.AddDays(-1).AddSeconds(90)) + "\t" + id + "\t90");
            e.Load(t0);
            e.Toggle(id, t0);
            Advance(e, t0, t0.AddSeconds(70));
            Check(e.GetElapsed(id, t0.AddSeconds(70)) == 70, "临时计时器今天累计 70 秒");
            DateTime ex = t0.AddSeconds(100);
            e.Toggle("exercise", ex);
            Advance(e, ex, ex.AddSeconds(40));
            e.Pause(ex.AddSeconds(40));
            Check(e.GetElapsed("exercise", ex.AddSeconds(40)) == 40, "对照计时器累计 40 秒");

            DateTime del = t0.AddSeconds(200);
            bool ok = e.DeleteTimer(id, del);
            Check(ok, "删除计时器成功");
            TimerDef tomb = e.GetTimer(id);
            Check(tomb != null && tomb.Deleted, "删除写入删除墓碑版本而不是抹掉历史版本");
            bool inActive = false, inAll = false;
            foreach (TimerDef d in e.GetTimers(false)) if (d.Id == id) inActive = true;
            foreach (TimerDef d in e.GetTimers(true)) if (d.Id == id) inAll = true;
            Check(!inActive && !inAll, "删除后主列表和设置列表都不再出现该计时器");
            Check(e.GetElapsed(id, del) == 0, "删除时清除该计时器今天的累计");
            Check(e.GetElapsed("exercise", del) == 40, "删除不影响其他计时器");
            bool todayRow = false;
            foreach (DayTimerRow r in e.GetDayRows("2026-12-31", del)) if (r.Id == id) todayRow = true;
            Check(!todayRow, "删除当天数据总览不再显示已删除计时器");
            bool todaySeg = false;
            foreach (TimerSegment s in e.GetDaySegments("2026-12-31", del)) if (s.TimerId == id) todaySeg = true;
            Check(!todaySeg, "删除时清除该计时器今天已保存的片段");
            bool pastRow = false;
            long pastElapsed = 0;
            foreach (DayTimerRow r in e.GetDayRows("2026-12-30", del))
                if (r.Id == id) { pastRow = true; pastElapsed = r.ElapsedSec; }
            Check(pastRow && pastElapsed == 90, "更早历史日期仍保留已删除计时器的记录");

            var e2 = new TimerEngine(tz, 0);
            DateTime after = del.AddMinutes(5);
            e2.Load(after);
            Check(e2.GetTimer(id) != null && e2.GetTimer(id).Deleted && e2.GetElapsed(id, after) == 0, "重启后删除状态保持且今天仍为 0");
            Check(!e2.Toggle(id, after), "已删除计时器不能再次启动");
            ExportResult er = AiExporter.ExportAi(e2, 0, true, after.AddMinutes(1));
            string md = File.ReadAllText(er.MarkdownPath, Encoding.UTF8);
            Check(md.Contains("| 临时任务 | 00:01:30 | 00:10:00 | 15% |"), "历史日期导出仍包含已删除计时器的记录");

            string id2 = e2.AddTimer("运行中任务", 300, after);
            e2.Toggle(id2, after);
            Advance(e2, after, after.AddSeconds(30));
            bool ok2 = e2.DeleteTimer(id2, after.AddSeconds(30));
            Check(ok2 && !e2.IsRunning && e2.GetElapsed(id2, after.AddSeconds(30)) == 0, "删除正在运行的计时器会先暂停并归零");
        }

        static void TestDayStartHour()
        {
            Console.WriteLine("[day start hour]");
            Check(TimeUtil.DayKey(U(2026, 12, 28, 17, 30, 0), tz, 4) == "2026-12-28", "凌晨 1:30（UTC+8）在 4 点切日下仍属于前一天");
            Check(TimeUtil.DayKey(U(2026, 12, 28, 20, 30, 0), tz, 4) == "2026-12-29", "凌晨 4:30（UTC+8）在 4 点切日下属于新一天");
            var e = new TimerEngine(tz, 0);
            DateTime t0 = U(2026, 12, 29, 1, 0, 0);
            e.Load(t0);
            e.Toggle("study", t0);
            e.SetDayStartHour(4, t0.AddSeconds(30));
            Check(!e.IsRunning && e.DayStartHour == 4, "修改日切时间会先结算当前计时");
        }
    }
}
