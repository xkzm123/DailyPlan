using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DailyPlan
{
    sealed class TimerDef
    {
        public string Id;
        public string Name;
        public int TargetSec;
        public int Sort;
        public bool Archived;
        public bool Deleted;
        public DateTime EffectiveUtc;
        public int Seq;
    }

    sealed class TimerDisplay
    {
        public string Id;
        public string Name;
        public long ElapsedSec;
        public int TargetSec;
        public bool Running;
        public bool Completed;
    }

    sealed class DayTimerRow
    {
        public string Id;
        public string Name;
        public int TargetSec;
        public long ElapsedSec;
        public int Sort;
        public bool Completed { get { return TargetSec > 0 && ElapsedSec >= TargetSec; } }
    }

    /// <summary>一段可展示的计时片段：每次暂停（或切换、退出、睡眠截断）都会落盘为一条。</summary>
    sealed class TimerSegment
    {
        public string TimerId;
        public string TimerName;
        public DateTime StartUtc;
        public DateTime EndUtc;
        public long DurationSec;
        public bool Running;
    }

    /// <summary>
    /// 计时核心：只依赖文件与传入的 UTC 时间，不引用 WinForms，便于独立测试。
    /// 数据源是 data/timers.tsv 的版本化定义和 data/days/YYYY-MM-DD.log 的追加事件。
    /// </summary>
    sealed class TimerEngine
    {
        public const int HeartbeatSeconds = 15;
        public const int SleepGapSeconds = 45;

        sealed class ActiveSegment
        {
            public string TimerId;
            public DateTime StartUtc;
            public DateTime LastHeartbeatUtc;
            public string DayKey;
        }

        sealed class OpenInfo
        {
            public DateTime StartUtc;
            public DateTime LastHeartbeatUtc;
        }

        readonly TimeZoneInfo tz;
        readonly List<TimerDef> versions = new List<TimerDef>();
        readonly Dictionary<string, TimerDef> current = new Dictionary<string, TimerDef>(StringComparer.Ordinal);
        readonly List<TimerDef> activeSorted = new List<TimerDef>();
        readonly HashSet<string> notifiedKeys = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, long> todayTotals = new Dictionary<string, long>(StringComparer.Ordinal);
        readonly Dictionary<string, string> textPool = new Dictionary<string, string>(StringComparer.Ordinal);
        ActiveSegment active;
        string todayKey = "";
        int dayStartHour;
        int nextSeq = 1;
        long stateRevision;

        public TimerEngine(TimeZoneInfo timeZone, int dayStart)
        {
            tz = timeZone ?? TimeZoneInfo.Local;
            dayStartHour = Math.Max(0, Math.Min(23, dayStart));
        }

        public TimeZoneInfo TimeZone { get { return tz; } }
        public int DayStartHour { get { return dayStartHour; } }
        public bool IsRunning { get { return active != null; } }
        public string ActiveTimerId { get { return active == null ? null : active.TimerId; } }
        public string TodayKey { get { return todayKey; } }
        /// <summary>定义、运行段结构、清除/日切等非秒级变化时递增；数据查看据此决定是否全量刷新。</summary>
        public long StateRevision { get { return stateRevision; } }

        string Intern(string text)
        {
            if (text == null) return null;
            string existing;
            if (textPool.TryGetValue(text, out existing)) return existing;
            textPool[text] = text;
            return text;
        }

        // ---------- 加载与恢复 ----------

        public void Load(DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            versions.Clear();
            current.Clear();
            activeSorted.Clear();
            notifiedKeys.Clear();
            textPool.Clear();
            active = null;
            nextSeq = 1;

            if (File.Exists(AppPaths.TimersFile))
            {
                // 版本文件只追加、可能积累很多历史版本；逐行流式读取，避免整文件数组进入大对象堆。
                foreach (string line in File.ReadLines(AppPaths.TimersFile, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split('\t');
                    if (p.Length < 6) continue;
                    DateTime eff;
                    int target, sort, arch;
                    if (!DateTime.TryParseExact(p[0], TimeUtil.UtcFormat, CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out eff)) continue;
                    if (!int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out target) || target <= 0) continue;
                    if (!int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out sort)) sort = 0;
                    if (!int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out arch)) arch = 0;
                    string id = Intern(p[1].Trim());
                    string name = Intern(p[2].Trim());
                    if (id.Length == 0 || name.Length == 0) continue;
                    AddVersionToMemory(new TimerDef
                    {
                        EffectiveUtc = DateTime.SpecifyKind(eff, DateTimeKind.Utc),
                        Id = id,
                        Name = name,
                        TargetSec = target,
                        Sort = sort,
                        Archived = arch == 1,
                        Deleted = arch == 2
                    });
                }
            }

            if (versions.Count == 0) SeedDefaults();
            RebuildCurrent();
            RecoverOpenSegments();
            todayKey = TimeUtil.DayKey(utcNow, tz, dayStartHour);
            todayTotals.Clear();
            foreach (var kv in ReadLogTotals(todayKey)) todayTotals[kv.Key] = kv.Value;
            stateRevision++;
        }

        void SeedDefaults()
        {
            DateTime baseUtc = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            AppendVersionRow("study", "学习", 3 * 3600, 1, false, baseUtc);
            AppendVersionRow("exercise", "锻炼", 1 * 3600, 2, false, baseUtc);
            AppendVersionRow("outdoor", "户外", 30 * 60, 3, false, baseUtc);
        }

        void AppendVersionRow(string id, string name, int targetSec, int sort, bool archived, DateTime effectiveUtc, bool deleted = false)
        {
            var def = new TimerDef
            {
                Id = Intern(id),
                Name = Intern(name),
                TargetSec = targetSec,
                Sort = sort,
                Archived = archived,
                Deleted = deleted,
                EffectiveUtc = TimeUtil.AsUtc(effectiveUtc)
            };
            string line = string.Join("\t", new string[]
            {
                TimeUtil.FormatUtc(def.EffectiveUtc), def.Id, def.Name,
                def.TargetSec.ToString(CultureInfo.InvariantCulture),
                def.Sort.ToString(CultureInfo.InvariantCulture),
                deleted ? "2" : (def.Archived ? "1" : "0")
            });
            AtomicFile.AppendLine(AppPaths.TimersFile, line);
            AddVersionToMemory(def);
            stateRevision++;
        }

        void AddVersionToMemory(TimerDef def)
        {
            def.Seq = nextSeq++;
            versions.Add(def);
        }

        void RebuildCurrent()
        {
            current.Clear();
            foreach (TimerDef d in versions) current[d.Id] = d;
            RebuildActiveSorted();
        }

        void RebuildActiveSorted()
        {
            activeSorted.Clear();
            foreach (TimerDef d in current.Values) if (!d.Archived && !d.Deleted) activeSorted.Add(d);
            activeSorted.Sort(CompareDefs);
        }

        static int CompareDefs(TimerDef a, TimerDef b)
        {
            int c = a.Sort.CompareTo(b.Sort);
            if (c != 0) return c;
            return a.Seq.CompareTo(b.Seq);
        }

        void RecoverOpenSegments()
        {
            try
            {
                if (!Directory.Exists(AppPaths.DaysDir)) return;
                string[] files = Directory.GetFiles(AppPaths.DaysDir, "*.log");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string file in files)
                {
                    var open = new Dictionary<string, OpenInfo>(StringComparer.Ordinal);
                    foreach (string line in File.ReadLines(file, Encoding.UTF8))
                    {
                        string[] p = line.Split('\t');
                        if (p.Length < 3) continue;
                        DateTime t;
                        if (!DateTime.TryParseExact(p[1], TimeUtil.UtcFormat, CultureInfo.InvariantCulture,
                                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t)) continue;
                        t = DateTime.SpecifyKind(t, DateTimeKind.Utc);
                        string kind = p[0];
                        string id = p[2];
                        if (kind == "S")
                        {
                            var oi = new OpenInfo();
                            oi.StartUtc = t;
                            oi.LastHeartbeatUtc = t;
                            open[id] = oi;
                        }
                        else if (kind == "H")
                        {
                            OpenInfo oi;
                            if (open.TryGetValue(id, out oi) && t > oi.LastHeartbeatUtc) oi.LastHeartbeatUtc = t;
                        }
                        else if (kind == "P")
                        {
                            open.Remove(id);
                        }
                        else if (kind == "R")
                        {
                            open.Remove(id);
                        }
                    }
                    if (open.Count == 0) continue;
                    string dayKey = Path.GetFileNameWithoutExtension(file);
                    foreach (var kv in open)
                    {
                        DateTime end = kv.Value.LastHeartbeatUtc;
                        if (end < kv.Value.StartUtc) end = kv.Value.StartUtc;
                        long sec = SecondsBetween(kv.Value.StartUtc, end);
                        AtomicFile.AppendLine(file, PLine(end, kv.Key, sec));
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("recover", ex); }
        }

        static long SecondsBetween(DateTime startUtc, DateTime endUtc)
        {
            double s = (endUtc - startUtc).TotalSeconds;
            if (s <= 0) return 0;
            return (long)Math.Round(s);
        }

        // ---------- 文件事件 ----------

        static string SLine(DateTime utc, string id)
        {
            return "S\t" + TimeUtil.FormatUtc(utc) + "\t" + id;
        }

        static string HLine(DateTime utc, string id)
        {
            return "H\t" + TimeUtil.FormatUtc(utc) + "\t" + id;
        }

        static string PLine(DateTime utc, string id, long seconds)
        {
            return "P\t" + TimeUtil.FormatUtc(utc) + "\t" + id + "\t" + seconds.ToString(CultureInfo.InvariantCulture);
        }

        static string RLine(DateTime utc, string id)
        {
            return "R\t" + TimeUtil.FormatUtc(utc) + "\t" + id;
        }

        static string LogPath(string dayKey)
        {
            return Path.Combine(AppPaths.DaysDir, dayKey + ".log");
        }

        void AppendEvent(string dayKey, string line)
        {
            AtomicFile.AppendLine(LogPath(dayKey), line);
        }

        static Dictionary<string, long> ReadLogTotals(string dayKey)
        {
            var totals = new Dictionary<string, long>(StringComparer.Ordinal);
            string path = LogPath(dayKey);
            if (!File.Exists(path)) return totals;
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length < 3) continue;
                if (p[0] == "R")
                {
                    // 清除事件：从这一刻起该计时器当天累计归零，后续片段继续累加。
                    totals[p[2]] = 0;
                    continue;
                }
                if (p.Length < 4 || p[0] != "P") continue;
                long sec;
                if (!long.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out sec)) continue;
                string id = p[2];
                long old;
                totals.TryGetValue(id, out old);
                totals[id] = old + Math.Max(0, sec);
            }
            return totals;
        }

        // ---------- 计时状态 ----------

        void EnsureToday(string dayKey)
        {
            if (string.Equals(todayKey, dayKey, StringComparison.Ordinal)) return;
            todayKey = dayKey;
            todayTotals.Clear();
            foreach (var kv in ReadLogTotals(dayKey)) todayTotals[kv.Key] = kv.Value;
            notifiedKeys.Clear();
            stateRevision++;
        }

        void StartSegment(string id, DateTime startUtc)
        {
            startUtc = TimeUtil.AsUtc(startUtc);
            string key = TimeUtil.DayKey(startUtc, tz, dayStartHour);
            EnsureToday(key);
            AppendEvent(key, SLine(startUtc, id));
            active = new ActiveSegment
            {
                TimerId = id,
                StartUtc = startUtc,
                LastHeartbeatUtc = startUtc,
                DayKey = key
            };
            stateRevision++;
        }

        void FinalizeActiveAt(DateTime endUtc)
        {
            if (active == null) return;
            endUtc = TimeUtil.AsUtc(endUtc);
            if (endUtc < active.StartUtc) endUtc = active.StartUtc;
            long sec = SecondsBetween(active.StartUtc, endUtc);
            AppendEvent(active.DayKey, PLine(endUtc, active.TimerId, sec));
            if (string.Equals(active.DayKey, todayKey, StringComparison.Ordinal))
            {
                long old;
                todayTotals.TryGetValue(active.TimerId, out old);
                todayTotals[active.TimerId] = old + sec;
            }
            active = null;
            stateRevision++;
        }

        public bool Toggle(string timerId, DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            if (active != null && string.Equals(active.TimerId, timerId, StringComparison.Ordinal))
            {
                Pause(utcNow);
                return true;
            }
            TimerDef def;
            if (string.IsNullOrEmpty(timerId) || !current.TryGetValue(timerId, out def) || def.Archived || def.Deleted) return false;
            if (active != null) Pause(utcNow);
            StartSegment(timerId, utcNow);
            return true;
        }

        public void Pause(DateTime utcNow)
        {
            if (active == null) return;
            utcNow = TimeUtil.AsUtc(utcNow);
            Tick(utcNow); // 先处理休眠截断与跨日拆分
            if (active == null) return;
            FinalizeActiveAt(utcNow);
        }

        public void Tick(DateTime utcNow)
        {
            if (active == null) return;
            utcNow = TimeUtil.AsUtc(utcNow);

            // 1) 休眠/长时间无心跳：只结算到最后一次心跳，醒来后另起一段。
            if ((utcNow - active.LastHeartbeatUtc).TotalSeconds > SleepGapSeconds)
            {
                string id = active.TimerId;
                DateTime end = active.LastHeartbeatUtc;
                FinalizeActiveAt(end);
                StartSegment(id, utcNow);
                return;
            }

            // 2) 跨过日切点：在边界处拆段，旧日写 P，新日写 S。
            string key = TimeUtil.DayKey(utcNow, tz, dayStartHour);
            if (!string.Equals(key, active.DayKey, StringComparison.Ordinal))
            {
                string id = active.TimerId;
                DateTime boundary = TimeUtil.LocalDayStartUtc(TimeUtil.ParseDayKey(key), tz, dayStartHour);
                if (boundary < active.StartUtc) boundary = active.StartUtc;
                FinalizeActiveAt(boundary);
                EnsureToday(key);
                StartSegment(id, boundary);
            }

            // 3) 心跳。
            if ((utcNow - active.LastHeartbeatUtc).TotalSeconds >= HeartbeatSeconds)
            {
                AppendEvent(active.DayKey, HLine(utcNow, active.TimerId));
                active.LastHeartbeatUtc = utcNow;
            }
        }

        public void Shutdown(DateTime utcNow)
        {
            if (active != null) Pause(utcNow);
        }

        /// <summary>
        /// 清除某一个计时器当天的全部计时：若正在运行先暂停；追加 R 事件后，内存累计、重启恢复、
        /// 数据查看与导出都会从 0 重新开始。计时器定义、其他计时器和历史日期不受影响。
        /// </summary>
        public bool ResetTimerDay(string timerId, DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            if (string.IsNullOrEmpty(timerId)) return false;
            TimerDef def;
            if (!current.TryGetValue(timerId, out def)) return false;
            if (active != null) Tick(utcNow);
            if (active != null && string.Equals(active.TimerId, timerId, StringComparison.Ordinal)) Pause(utcNow);
            string key = TimeUtil.DayKey(utcNow, tz, dayStartHour);
            EnsureToday(key);
            AppendEvent(key, RLine(utcNow, timerId));
            if (string.Equals(key, todayKey, StringComparison.Ordinal))
            {
                todayTotals[timerId] = 0;
                string prefix = timerId + "|" + todayKey + "|";
                var stale = new List<string>();
                foreach (string k in notifiedKeys) if (k.StartsWith(prefix, StringComparison.Ordinal)) stale.Add(k);
                foreach (string k in stale) notifiedKeys.Remove(k);
            }
            stateRevision++;
            return true;
        }

        public void SetDayStartHour(int hour, DateTime utcNow)
        {
            hour = Math.Max(0, Math.Min(23, hour));
            utcNow = TimeUtil.AsUtc(utcNow);
            if (active != null) Pause(utcNow);
            dayStartHour = hour;
            todayKey = TimeUtil.DayKey(utcNow, tz, dayStartHour);
            todayTotals.Clear();
            foreach (var kv in ReadLogTotals(todayKey)) todayTotals[kv.Key] = kv.Value;
            notifiedKeys.Clear();
            stateRevision++;
        }

        public long GetElapsed(string timerId, DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            long total;
            todayTotals.TryGetValue(timerId, out total);
            if (active != null && string.Equals(active.TimerId, timerId, StringComparison.Ordinal))
            {
                DateTime effective = utcNow;
                if ((utcNow - active.LastHeartbeatUtc).TotalSeconds > SleepGapSeconds) effective = active.LastHeartbeatUtc;
                if (effective > active.StartUtc) total += SecondsBetween(active.StartUtc, effective);
            }
            return total;
        }

        public List<TimerDisplay> GetDisplay(DateTime utcNow)
        {
            var list = new List<TimerDisplay>(activeSorted.Count);
            FillDisplay(utcNow, list);
            return list;
        }

        /// <summary>把当前显示数据写入调用方复用的列表，避免主窗每次重绘都分配列表和行对象。</summary>
        public void FillDisplay(DateTime utcNow, List<TimerDisplay> list)
        {
            if (list == null) return;
            utcNow = TimeUtil.AsUtc(utcNow);
            int count = activeSorted.Count;
            for (int i = 0; i < count; i++)
            {
                TimerDef d = activeSorted[i];
                long elapsed = GetElapsed(d.Id, utcNow);
                TimerDisplay item;
                if (i < list.Count) item = list[i];
                else
                {
                    item = new TimerDisplay();
                    list.Add(item);
                }
                item.Id = d.Id;
                item.Name = d.Name;
                item.ElapsedSec = elapsed;
                item.TargetSec = d.TargetSec;
                item.Running = active != null && string.Equals(active.TimerId, d.Id, StringComparison.Ordinal);
                item.Completed = elapsed >= d.TargetSec;
            }
            if (list.Count > count) list.RemoveRange(count, list.Count - count);
        }

        /// <summary>用当前活动段填充一个已有 TimerSegment，供数据查看做每秒增量更新。</summary>
        public bool FillLiveSegment(string dayKey, DateTime utcNow, TimerSegment target)
        {
            if (target == null || active == null) return false;
            if (!string.Equals(active.DayKey, dayKey, StringComparison.Ordinal)) return false;
            utcNow = TimeUtil.AsUtc(utcNow);
            DateTime effective = utcNow;
            if ((utcNow - active.LastHeartbeatUtc).TotalSeconds > SleepGapSeconds) effective = active.LastHeartbeatUtc;
            if (effective < active.StartUtc) effective = active.StartUtc;
            target.TimerId = active.TimerId;
            target.StartUtc = active.StartUtc;
            target.EndUtc = effective;
            target.DurationSec = SecondsBetween(active.StartUtc, effective);
            target.Running = true;
            return true;
        }

        /// <summary>每 250ms 比较一次，不分配对象；变化时才重绘。</summary>
        public long GetDisplaySignature(DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            unchecked
            {
                long sig = active == null ? 17 : active.TimerId.GetHashCode() * 31L + 7;
                for (int i = 0; i < activeSorted.Count; i++)
                {
                    TimerDef d = activeSorted[i];
                    sig = sig * 131 + d.Sort;
                    sig = sig * 131 + d.TargetSec;
                    sig = sig * 131 + GetElapsed(d.Id, utcNow);
                    if (active != null && string.Equals(active.TimerId, d.Id, StringComparison.Ordinal)) sig ^= 0x5bd1e995L;
                }
                return sig;
            }
        }

        public string GetNewCompletion(DateTime utcNow)
        {
            if (active == null) return null;
            TimerDef def;
            if (!current.TryGetValue(active.TimerId, out def)) return null;
            long elapsed = GetElapsed(active.TimerId, utcNow);
            if (elapsed < def.TargetSec) return null;
            string key = def.Id + "|" + todayKey + "|" + def.TargetSec.ToString(CultureInfo.InvariantCulture);
            if (notifiedKeys.Contains(key)) return null;
            notifiedKeys.Add(key);
            return def.Name;
        }

        // ---------- 计时器定义 ----------

        public static void ValidateTimer(string name, int targetSec, out string error)
        {
            error = null;
            string n = (name ?? "").Trim();
            if (n.Length == 0) { error = "名称不能为空。"; return; }
            if (n.Length > 40) { error = "名称不能超过 40 个字。"; return; }
            if (n.IndexOf('\t') >= 0 || n.IndexOf('\r') >= 0 || n.IndexOf('\n') >= 0) { error = "名称不能包含制表符或换行。"; return; }
            if (targetSec < 60) { error = "目标时间至少 1 分钟。"; return; }
            if (targetSec > 7 * 24 * 3600) { error = "目标时间不能超过 7 天。"; return; }
        }

        public List<TimerDef> GetTimers(bool includeArchived)
        {
            var list = new List<TimerDef>();
            foreach (TimerDef d in activeSorted) list.Add(d);
            if (includeArchived)
            {
                var archived = new List<TimerDef>();
                foreach (TimerDef d in current.Values) if (d.Archived && !d.Deleted) archived.Add(d);
                archived.Sort(CompareDefs);
                list.AddRange(archived);
            }
            return list;
        }

        public TimerDef GetTimer(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            TimerDef d;
            return current.TryGetValue(id, out d) ? d : null;
        }

        public string AddTimer(string name, int targetSec, DateTime utcNow)
        {
            string err;
            ValidateTimer(name, targetSec, out err);
            if (err != null) throw new ArgumentException(err);
            int maxSort = 0;
            foreach (TimerDef d in activeSorted) if (d.Sort > maxSort) maxSort = d.Sort;
            string id = "t" + Guid.NewGuid().ToString("N").Substring(0, 8);
            AppendVersionRow(id, name.Trim(), targetSec, maxSort + 1, false, utcNow);
            RebuildCurrent();
            return id;
        }

        public void UpdateTimer(string id, string name, int targetSec, DateTime utcNow)
        {
            string err;
            ValidateTimer(name, targetSec, out err);
            if (err != null) throw new ArgumentException(err);
            TimerDef old = GetTimer(id);
            if (old == null) throw new InvalidOperationException("计时器不存在。");
            if (old.Deleted) throw new InvalidOperationException("计时器已删除。");
            AppendVersionRow(id, name.Trim(), targetSec, old.Sort, old.Archived, utcNow);
            RebuildCurrent();
        }

        public void SetArchived(string id, bool archived, DateTime utcNow)
        {
            TimerDef old = GetTimer(id);
            if (old == null) return;
            if (old.Deleted) return;
            if (archived && active != null && string.Equals(active.TimerId, id, StringComparison.Ordinal)) Pause(utcNow);
            if (old.Archived == archived) return;
            AppendVersionRow(id, old.Name, old.TargetSec, old.Sort, archived, utcNow);
            RebuildCurrent();
        }

        /// <summary>
        /// 永久删除计时器：若正在运行先暂停，清除它今天的累计与片段（追加 R），再追加删除墓碑版本（archived=2）。
        /// 主界面与设置列表不再出现且不能恢复；更早历史日期的记录仍保留在日志、数据查看与导出中。
        /// </summary>
        public bool DeleteTimer(string id, DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            TimerDef old = GetTimer(id);
            if (old == null || old.Deleted) return false;
            ResetTimerDay(id, utcNow);
            AppendVersionRow(id, old.Name, old.TargetSec, old.Sort, false, utcNow, true);
            RebuildCurrent();
            return true;
        }

        public void MoveTimer(string id, int delta, DateTime utcNow)
        {
            var activeList = new List<TimerDef>(activeSorted);
            int index = -1;
            for (int i = 0; i < activeList.Count; i++) if (activeList[i].Id == id) { index = i; break; }
            if (index < 0) return;
            int target = index + delta;
            if (target < 0 || target >= activeList.Count) return;
            TimerDef moved = activeList[index];
            activeList.RemoveAt(index);
            activeList.Insert(target, moved);
            for (int i = 0; i < activeList.Count; i++)
            {
                TimerDef d = activeList[i];
                if (d.Sort == i + 1) continue;
                AppendVersionRow(d.Id, d.Name, d.TargetSec, i + 1, false, utcNow);
            }
            RebuildCurrent();
        }

        // ---------- 历史查询（导出用） ----------

        public TimerDef GetVersionForDay(string id, string dayKey)
        {
            DateTime cutoff = TimeUtil.LocalDayEndUtc(TimeUtil.ParseDayKey(dayKey), tz, dayStartHour);
            TimerDef found = null;
            foreach (TimerDef v in versions)
            {
                if (!string.Equals(v.Id, id, StringComparison.Ordinal)) continue;
                if (v.EffectiveUtc <= cutoff) found = v;
            }
            return found;
        }

        public List<TimerDef> GetTimersForDay(string dayKey)
        {
            DateTime dayStart = TimeUtil.LocalDayStartUtc(TimeUtil.ParseDayKey(dayKey), tz, dayStartHour);
            DateTime cutoff = TimeUtil.LocalDayEndUtc(TimeUtil.ParseDayKey(dayKey), tz, dayStartHour);
            var byId = new Dictionary<string, List<TimerDef>>(StringComparer.Ordinal);
            foreach (TimerDef v in versions)
            {
                if (v.EffectiveUtc > cutoff) continue;
                List<TimerDef> bucket;
                if (!byId.TryGetValue(v.Id, out bucket)) { bucket = new List<TimerDef>(); byId[v.Id] = bucket; }
                bucket.Add(v);
            }
            var result = new List<TimerDef>();
            foreach (var kv in byId)
            {
                List<TimerDef> vs = kv.Value;
                vs.Sort(delegate(TimerDef a, TimerDef b)
                {
                    int c = a.EffectiveUtc.CompareTo(b.EffectiveUtc);
                    if (c != 0) return c;
                    return a.Seq.CompareTo(b.Seq);
                });
                bool activeDuringDay = false;
                for (int i = 0; i < vs.Count; i++)
                {
                    TimerDef v = vs[i];
                    if (v.Archived || v.Deleted) continue;
                    DateTime next = DateTime.MaxValue;
                    for (int j = i + 1; j < vs.Count; j++)
                    {
                        if (vs[j].EffectiveUtc > v.EffectiveUtc) { next = vs[j].EffectiveUtc; break; }
                    }
                    // 非归档版本在 [生效, 下一版本生效) 内有效；只要与当天有交集就算当天出现过。
                    if (next > dayStart && v.EffectiveUtc < cutoff) { activeDuringDay = true; break; }
                }
                if (activeDuringDay)
                {
                    TimerDef last = vs[vs.Count - 1];
                    if (!last.Deleted) result.Add(last);
                }
            }
            result.Sort(CompareDefs);
            return result;
        }

        public Dictionary<string, long> GetDayTotals(string dayKey, DateTime utcNow)
        {
            var totals = new Dictionary<string, long>(StringComparer.Ordinal);
            if (string.Equals(dayKey, todayKey, StringComparison.Ordinal))
            {
                foreach (var kv in todayTotals) totals[kv.Key] = kv.Value;
            }
            else
            {
                foreach (var kv in ReadLogTotals(dayKey)) totals[kv.Key] = kv.Value;
            }
            if (active != null && string.Equals(active.DayKey, dayKey, StringComparison.Ordinal))
            {
                long old;
                totals.TryGetValue(active.TimerId, out old);
                DateTime effective = TimeUtil.AsUtc(utcNow);
                if ((effective - active.LastHeartbeatUtc).TotalSeconds > SleepGapSeconds) effective = active.LastHeartbeatUtc;
                long live = 0;
                if (effective > active.StartUtc) live = SecondsBetween(active.StartUtc, effective);
                totals[active.TimerId] = old + live;
            }
            return totals;
        }

        static List<TimerSegment> ReadLogSegments(string dayKey)
        {
            var list = new List<TimerSegment>();
            string path = LogPath(dayKey);
            if (!File.Exists(path)) return list;
            var open = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                string[] p = line.Split('\t');
                if (p.Length < 3) continue;
                DateTime t;
                if (!DateTime.TryParseExact(p[1], TimeUtil.UtcFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t)) continue;
                t = DateTime.SpecifyKind(t, DateTimeKind.Utc);
                string kind = p[0];
                string id = p[2];
                if (kind == "S")
                {
                    open[id] = t;
                }
                else if (kind == "P")
                {
                    long sec = 0;
                    if (p.Length >= 4) long.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out sec);
                    if (sec < 0) sec = 0;
                    DateTime start;
                    if (!open.TryGetValue(id, out start)) start = t.AddSeconds(-sec);
                    open.Remove(id);
                    list.Add(new TimerSegment
                    {
                        TimerId = id,
                        StartUtc = start,
                        EndUtc = t,
                        DurationSec = sec
                    });
                }
                else if (kind == "R")
                {
                    // 清除今日计时时，该计时器在此之前的片段一并从查看/导出中移除。
                    list.RemoveAll(delegate(TimerSegment s) { return string.Equals(s.TimerId, id, StringComparison.Ordinal); });
                    open.Remove(id);
                }
            }
            return list;
        }

        /// <summary>
        /// 某天所有计时片段（按结束顺序）。每个 P 事件就是一段在暂停时保存的片段；
        /// 如果当前有正在运行的计时器，再追加一条 Running=true 的实时片段。
        /// </summary>
        public List<TimerSegment> GetDaySegments(string dayKey, DateTime utcNow)
        {
            utcNow = TimeUtil.AsUtc(utcNow);
            List<TimerSegment> list = ReadLogSegments(dayKey);
            if (active != null && string.Equals(active.DayKey, dayKey, StringComparison.Ordinal))
            {
                DateTime effective = utcNow;
                if ((utcNow - active.LastHeartbeatUtc).TotalSeconds > SleepGapSeconds) effective = active.LastHeartbeatUtc;
                if (effective < active.StartUtc) effective = active.StartUtc;
                list.Add(new TimerSegment
                {
                    TimerId = active.TimerId,
                    StartUtc = active.StartUtc,
                    EndUtc = effective,
                    DurationSec = SecondsBetween(active.StartUtc, effective),
                    Running = true
                });
            }
            foreach (TimerSegment s in list)
            {
                TimerDef d = GetVersionForDay(s.TimerId, dayKey);
                if (d == null) current.TryGetValue(s.TimerId, out d);
                s.TimerName = d != null ? d.Name : s.TimerId;
            }
            return list;
        }

        /// <summary>某天各计时器的累计/目标/完成状态，数据查看与 AI 导出共用同一口径。</summary>
        public List<DayTimerRow> GetDayRows(string dayKey, DateTime utcNow)
        {
            Dictionary<string, long> totals = GetDayTotals(dayKey, utcNow);
            List<TimerDef> defs = GetTimersForDay(dayKey);
            var rows = new List<DayTimerRow>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (TimerDef d in defs)
            {
                long elapsed;
                totals.TryGetValue(d.Id, out elapsed);
                rows.Add(new DayTimerRow { Id = d.Id, Name = d.Name, TargetSec = d.TargetSec, ElapsedSec = elapsed, Sort = d.Sort });
                seen.Add(d.Id);
            }
            foreach (var kv in totals)
            {
                if (seen.Contains(kv.Key) || kv.Value <= 0) continue;
                TimerDef v = GetVersionForDay(kv.Key, dayKey);
                rows.Add(new DayTimerRow
                {
                    Id = kv.Key,
                    Name = v != null ? v.Name : kv.Key,
                    TargetSec = v != null ? v.TargetSec : 0,
                    ElapsedSec = kv.Value,
                    Sort = v != null ? v.Sort : 9999
                });
            }
            rows.Sort(delegate(DayTimerRow a, DayTimerRow b)
            {
                int c = a.Sort.CompareTo(b.Sort);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Name, b.Name);
            });
            return rows;
        }
    }
}
