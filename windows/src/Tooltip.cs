// The tray's hover text. No I/O and no WinForms here, so the tests run it on any OS.
using System.Globalization;

namespace Tempwatch
{
    public static class Tooltip
    {
        // NotifyIcon.Text throws past 63 characters on .NET Framework (127 on newer .NET).
        public const int Max = 63;

        // lastEvent as Tray.LastEvent gives it: "12-05 04:47 over", "... cooled" or "... stopped".
        // The longest it can be: 24 + 1 + 37 = 62 characters.
        public static string Build(int? c, double mhz, double load, double danger, string lastEvent)
        {
            var inv = CultureInfo.InvariantCulture;
            if (c == null) return "CPU temperature: watcher not running";
            string tip = string.Format(inv, "CPU {0} C, {1:0.0} GHz, {2:0}%\nWarns {3} C", c, mhz / 1000, load, danger);
            if (!string.IsNullOrEmpty(lastEvent)) tip += ". Last " + lastEvent;
            return Clip(tip);
        }

        public static string Clip(string tip) => tip.Length > Max ? tip.Substring(0, Max) : tip;

        // An event line's name, shortened to fit.
        public static string Kind(string eventName) =>
            eventName == "back below" ? "cooled" : eventName.StartsWith("stopped") ? "stopped" : eventName;
    }
}
