// What the raw sensor registers mean. No I/O here, so the tests run on any OS.
using System;

namespace Tempwatch
{
    public static class Decode
    {
        // Intel MSR_TEMPERATURE_TARGET (0x1A2), bits 23:16: the temperature the chip throttles at.
        public static int IntelTjMax(ulong temperatureTarget)
        {
            int tj = (int)((temperatureTarget >> 16) & 0xFF);
            return tj > 0 ? tj : 100;          // some chips report 0: 100 is the common value
        }

        // Intel IA32_PACKAGE_THERM_STATUS (0x1B1), bits 22:16: how far below TjMax the package is.
        public static double IntelPackageC(ulong packageThermStatus, int tjMax)
        {
            return tjMax - (double)((packageThermStatus >> 16) & 0x7F);
        }

        // AMD family 17h-1Ah SMN 0x59800 (THM_TCON_CUR_TMP): bits 31:21 are eighths of a degree.
        // Bit 19 set means the -49 C range.
        public static double AmdC(uint smn)
        {
            double c = ((smn >> 21) & 0x7FF) / 8.0;
            if (((smn >> 19) & 1) != 0) c -= 49.0;
            return c;
        }

        // The throttle point for an AMD model name, from amd-tjmax.txt's text: the first pattern
        // that matches wins. AMD has no register that reports it.
        public static int? AmdTjMax(string table, string model)
        {
            foreach (var raw in table.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int cut = line.LastIndexOfAny(new[] { ' ', '\t' });
                if (cut < 0) continue;
                string pattern = line.Substring(0, cut).Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(model ?? "", pattern) &&
                    int.TryParse(line.Substring(cut + 1), out int tj))
                    return tj;
            }
            return null;
        }

        // The margin under the throttle point, the same for both vendors and on Linux: laptop chips of
        // either kind run in the 80s and 90s under load by design (a 5800H, Tjmax 105, crossed 95 on
        // every big build; an i7-8550U, Tjmax 100, reached 90 within a minute with a healthy fan).
        public const int Margin = 5, FallbackDanger = 90;

        public static double DefaultDanger(string vendor, int? tjMax) =>
            tjMax.HasValue ? tjMax.Value - Margin : FallbackDanger;

        // MSR_RAPL_POWER_UNIT (0x606), bits 12:8: energy unit is 1 / 2^n joule.
        public static double RaplJoulesPerUnit(ulong raplPowerUnit)
        {
            return 1.0 / (1UL << (int)((raplPowerUnit >> 8) & 0x1F));
        }

        // Watts between two reads of a 32-bit energy counter that wraps.
        public static double Watts(uint before, uint after, double joulesPerUnit, double seconds)
        {
            if (seconds <= 0) return 0;
            uint delta = unchecked(after - before);
            return delta * joulesPerUnit / seconds;
        }
    }
}
