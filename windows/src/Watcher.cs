// tempwatch run: reads every --interval seconds, keeps the latest reading for the tray, and logs
// danger events. Runs as SYSTEM (a scheduled task), since PawnIO needs administrator rights.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Tempwatch
{
    // The process that used the most CPU between two calls.
    sealed class TopProcess
    {
        Dictionary<int, double> prev = new Dictionary<int, double>();
        DateTime prevAt = DateTime.UtcNow;

        public (string name, double pct) Take()
        {
            var now = DateTime.UtcNow; double span = (now - prevAt).TotalSeconds;
            var cur = new Dictionary<int, double>(); string best = ""; double bestS = 0;
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id == 0) continue;                       // Idle is the CPU doing nothing
                    double s;
                    try { s = p.TotalProcessorTime.TotalSeconds; } catch (Exception) { continue; }
                    cur[p.Id] = s;
                    if (prev.TryGetValue(p.Id, out double was) && s - was > bestS) { bestS = s - was; best = p.ProcessName; }
                }
            }
            prev = cur; prevAt = now;
            return span > 0 && best != "" ? (best, 100 * bestS / span / Environment.ProcessorCount) : ("", 0);
        }
    }

    public static class Watcher
    {
        const string EventHeader = "time,event,cpu_c,peak_c,seconds_over,mhz,watts,top_process,top_pct";
        const string LogHeader = "time,cpu_c,mhz,load_pct,watts,top_process,top_pct";
        const int LogEverySeconds = 10;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static int Run(double? dangerArg, double interval, int logDays)
        {
            Directory.CreateDirectory(Paths.Dir);
            using (var sensor = new Sensor())
            {
                double danger = dangerArg ?? Decode.DefaultDanger(sensor.Vendor, sensor.TjMax);
                string why = dangerArg.HasValue ? "given" : sensor.TjMax.HasValue ? $"{sensor.Model} throttles at {sensor.TjMax} C" : "throttle point unknown";
                Put(Paths.Danger, danger.ToString(Inv) + "\n");
                string last = LastEvent();
                if (last != null && last.Split(',').ElementAtOrDefault(1) == "over")
                    Append(Paths.Events, EventHeader, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss},stopped while over (found at start),,,,,,,");
                Console.WriteLine($"tempwatch: {sensor.Vendor}, danger at {danger.ToString(Inv)} C ({why}), every {interval.ToString(Inv)} s, " +
                                  $"danger log {Paths.Events}" + (logDays > 0 ? $", daily logs kept {logDays} days" : ""));

                var tracker = new DangerTracker(danger);
                var top = new TopProcess(); top.Take();
                DateTime lastLog = DateTime.MinValue, lastPrune = DateTime.MinValue;
                while (true)
                {
                    Thread.Sleep(TimeSpan.FromSeconds(interval));
                    Reading r;
                    try { r = sensor.Read(); }
                    catch (Exception e) { Console.Error.WriteLine("tempwatch: read failed: " + e.Message); continue; }
                    var now = DateTime.Now;
                    var (tName, tPct) = top.Take();
                    string w = r.Watts.HasValue ? r.Watts.Value.ToString("F1", Inv) : "";
                    string topCols = tName == "" ? "," : $"{tName},{tPct.ToString("F0", Inv)}";
                    Put(Paths.Now, string.Format(Inv, "{0},{1:F0},{2:F0},{3:F0},{4}\n",
                        DateTimeOffset.UtcNow.ToUnixTimeSeconds(), r.C, r.Mhz, r.LoadPct, w));

                    switch (tracker.Update(r.C, now))
                    {
                        case DangerChange.Over:
                            Append(Paths.Events, EventHeader, string.Format(Inv, "{0:yyyy-MM-dd HH:mm:ss},over,{1:F0},,,{2:F0},{3},{4}", now, r.C, r.Mhz, w, topCols));
                            break;
                        case DangerChange.BackBelow:
                            Append(Paths.Events, EventHeader, string.Format(Inv, "{0:yyyy-MM-dd HH:mm:ss},back below,{1:F0},{2:F0},{3:F0},{4:F0},{5},{6}",
                                now, r.C, tracker.Peak, (now - tracker.Start).TotalSeconds, r.Mhz, w, topCols));
                            break;
                    }

                    if (logDays > 0 && (now - lastLog).TotalSeconds >= LogEverySeconds - 0.5)
                    {
                        Directory.CreateDirectory(Paths.Logs);
                        Append(Paths.DayLog(now), LogHeader, string.Format(Inv, "{0:HH:mm:ss},{1:F0},{2:F0},{3:F0},{4},{5}", now, r.C, r.Mhz, r.LoadPct, w, topCols));
                        lastLog = now;
                    }
                    if (logDays > 0 && (now - lastPrune).TotalHours >= 1)
                    {
                        foreach (var f in Directory.GetFiles(Paths.Logs, "????-??-??.csv"))
                            if (File.GetLastWriteTime(f) < now.AddDays(-logDays)) File.Delete(f);
                        lastPrune = now;
                    }
                }
            }
        }

        static string LastEvent()
        {
            if (!File.Exists(Paths.Events)) return null;
            return File.ReadAllLines(Paths.Events).Where(l => l.Length > 0 && !l.StartsWith("time,")).LastOrDefault();
        }

        // Written through to disk: a hang must not take the last line with it.
        static void Append(string path, string header, string line)
        {
            bool fresh = !File.Exists(path);
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough))
            {
                byte[] b = Encoding.UTF8.GetBytes((fresh ? header + "\r\n" : "") + line + "\r\n");
                fs.Write(b, 0, b.Length);
            }
        }

        // Replaced in one step, so the tray never reads half a file. Something else may hold the file
        // open for a moment (an antivirus scan, an older tray, a script): one retry, then the next
        // reading tries again. No extra writes either way.
        static void Put(string path, string text)
        {
            string tmp = path + ".tmp";
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (attempt == 0) File.WriteAllText(tmp, text);
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(50);
            }
        }
    }
}
