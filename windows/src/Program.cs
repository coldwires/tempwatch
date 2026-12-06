// tempwatch.exe: the console half. The tray is tempwatch-tray.exe (TrayMain.cs).
using System;
using System.Globalization;
using System.Linq;

namespace Tempwatch
{
    static class Program
    {
        const string Help =
@"tempwatch: warns when the CPU temperature gets dangerous.

    tempwatch install [--danger C] [--log-days N] [--with-pawnio]
                                   copy to Program Files, register and start the watcher (SYSTEM,
                                   at boot) and the tray (each user, at logon). Administrator.
    tempwatch uninstall [--purge]  remove both; --purge also deletes the danger log
    tempwatch now                  one reading, printed. Administrator.
    tempwatch run [--danger C] [--interval S] [--log-days N]
                                   the watcher itself (the scheduled task runs this)

Every --interval seconds (2) it reads the CPU temperature through the PawnIO driver
(https://pawnio.eu, installed separately, or by install --with-pawnio) and writes the reading to
%ProgramData%\tempwatch\now for the tray. At --danger C (5 C under the chip's throttle point:
Intel's own register, or the model's entry in amd-tjmax.txt on AMD) it logs the event to
%ProgramData%\tempwatch\danger-events.csv at once, and once the event has lasted 30 s the tray
shows a warning that stays until dismissed. --log-days N also keeps a daily log (every 10 s, with
the busiest process) for N days, for chasing a machine's hangs. Off by default.";

        static int Main(string[] args)
        {
            try
            {
                string cmd = args.FirstOrDefault() ?? "--help";
                double? danger = Num(args, "--danger");
                int logDays = (int)(Num(args, "--log-days") ?? 0);
                switch (cmd)
                {
                    case "run":
                        return Watcher.Run(danger, Num(args, "--interval") ?? 2, logDays);
                    case "now":
                        using (var s = new Sensor())
                        {
                            var r = s.Read();
                            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:F0} C ({1}{2}), warns at {3} C", r.C, s.Model,
                                s.TjMax.HasValue ? ", throttles at " + s.TjMax + " C" : "", Decode.DefaultDanger(s.Vendor, s.TjMax)));
                        }
                        return 0;
                    case "install":
                        string runArgs = (danger.HasValue ? "--danger " + danger.Value.ToString(CultureInfo.InvariantCulture) + " " : "") +
                                         (logDays > 0 ? "--log-days " + logDays : "");
                        return Install.Run(runArgs, args.Contains("--with-pawnio"));
                    case "uninstall":
                        return Install.Uninstall(args.Contains("--purge"));
                    default:
                        Console.WriteLine(Help);
                        return cmd == "--help" || cmd == "-h" ? 0 : 2;
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("tempwatch: " + e.Message);
                return 1;
            }
        }

        static double? Num(string[] args, string flag)
        {
            int i = Array.IndexOf(args, flag);
            if (i < 0) return null;
            if (i + 1 >= args.Length || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                throw new ArgumentException(flag + " needs a number");
            return v;
        }
    }
}
