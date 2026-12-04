// Where the watcher writes and the tray reads: %ProgramData%\tempwatch.
using System;
using System.IO;

namespace Tempwatch
{
    public static class Paths
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "tempwatch");
        public static string Now => Path.Combine(Dir, "now");                 // epoch,cpu_c,mhz,load_pct,watts
        public static string Danger => Path.Combine(Dir, "danger");           // the danger point in C
        public static string Events => Path.Combine(Dir, "danger-events.csv");
        public static string Logs => Path.Combine(Dir, "logs");               // only with --log-days
        public static string DayLog(DateTime d) => Path.Combine(Logs, d.ToString("yyyy-MM-dd") + ".csv");
    }
}
