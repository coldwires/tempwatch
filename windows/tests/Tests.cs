using System;
using Tempwatch;

static class Tests
{
    static int failed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) failed++;
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;

    static int Main()
    {
        Console.WriteLine("1. Intel");
        Check(Decode.IntelTjMax(0x00640000) == 100, "TjMax 100 from MSR 0x1A2 bits 23:16");
        Check(Decode.IntelTjMax(0x0F5F0000) == 95, "other bits ignored: TjMax 95");
        Check(Decode.IntelTjMax(0) == 100, "a chip that reports 0 is taken as 100");
        Check(Near(Decode.IntelPackageC(0x880A0000, 100), 90), "readout 10 under TjMax 100 is 90 C, status bits ignored");
        Check(Near(Decode.IntelPackageC(0, 100), 100), "readout 0 is at TjMax");

        Console.WriteLine("2. AMD");
        Check(Near(Decode.AmdC(524u << 21), 65.5), "eighths: 524 is 65.5 C");
        Check(Near(Decode.AmdC((312u << 21) | (1u << 19)), -10), "range bit: 39 - 49 is -10 C");
        Check(Near(Decode.AmdC((800u << 21) | 0x7FFFF & ~(1u << 19)), 100), "low bits ignored: 800 is 100 C");

        Console.WriteLine("3. Power");
        double unit = Decode.RaplJoulesPerUnit(0x000A0E03);
        Check(Near(unit, 1.0 / 16384), "energy unit 1/2^14 J from bits 12:8");
        Check(Near(Decode.Watts(1000, 1000 + 16384 * 15, unit, 1), 15), "15 J in 1 s is 15 W");
        Check(Near(Decode.Watts(0xFFFFFF00, 0x00000100, unit, 1), 512.0 / 16384), "the 32-bit counter wraps");
        Check(Decode.Watts(1, 2, unit, 0) == 0, "no time passed: 0 W");

        Console.WriteLine("4. AMD throttle points by model (the real amd-tjmax.txt)");
        string table;
        using (var s = typeof(Tests).Assembly.GetManifestResourceStream("amd-tjmax.txt"))
        using (var r = new System.IO.StreamReader(s)) table = r.ReadToEnd();
        void Tj(string model, int want, double danger)
        {
            int? got = Decode.AmdTjMax(table, model);
            Check(got == want && Near(Decode.DefaultDanger("AMD", got), danger), $"{model}: Tjmax {got}, warns at {Decode.DefaultDanger("AMD", got)}");
        }
        Tj("AMD Ryzen 7 5800H with Radeon Graphics", 105, 100);
        Tj("AMD Ryzen 9 3950X 16-Core Processor", 95, 90);
        Tj("AMD Ryzen 9 5950X 16-Core Processor", 90, 85);
        Tj("AMD Ryzen 7 5800X3D 8-Core Processor", 89, 84);
        Tj("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", 100, 95);
        Tj("AMD Ryzen 7 6800H with Radeon Graphics", 95, 90);
        Tj("AMD Ryzen AI 9 HX 370 w/ Radeon 890M", 100, 95);
        Tj("AMD Ryzen 9 7950X 16-Core Processor", 95, 90);
        Check(Near(Decode.DefaultDanger("Intel", 100), 95), "Intel: 5 under its register's 100, 95 (the same margin as AMD)");
        Check(Near(Decode.DefaultDanger("AMD", null), 90), "throttle point unknown: 90");

        Console.WriteLine("5. Tray tooltip (Windows refuses more than 63 characters)");
        string seen = Tooltip.Build(90, 2991, 100, 90, "12-05 04:47 over");
        Check(seen.Length <= Tooltip.Max, $"the case that crashed the tray: {seen.Length} chars, \"{seen.Replace("\n", " / ")}\"");
        string worst = Tooltip.Build(100, 3999, 100, 100, "12-05 04:47 " + Tooltip.Kind("stopped while over (found at start)"));
        Check(worst.Length <= Tooltip.Max && worst.EndsWith("stopped"), $"worst case fits whole: {worst.Length} chars");
        Check(Tooltip.Build(100, 3999, 100, 100.5, "12-05 04:47 cooled").Length <= Tooltip.Max, "a danger point with a decimal fits");
        Check(Tooltip.Kind("back below") == "cooled" && Tooltip.Kind("over") == "over" &&
              Tooltip.Kind("stopped while over (found at start)") == "stopped", "event names shortened");
        Check(Tooltip.Clip(new string('x', 200)).Length == Tooltip.Max, "anything longer is cut at 63");
        Check(Tooltip.Build(null, 0, 0, 90, "x") == "CPU temperature: watcher not running", "no reading: says so");

        Console.WriteLine("6. Danger events (danger 90)");
        var t = new DangerTracker(90); var at = new DateTime(2026, 12, 4, 12, 0, 0);
        Check(t.Update(80, at) == DangerChange.None, "80: nothing");
        Check(t.Update(91, at.AddSeconds(2)) == DangerChange.Over && t.Start == at.AddSeconds(2), "91: over, start recorded");
        Check(t.Update(97, at.AddSeconds(4)) == DangerChange.None && Near(t.Peak, 97), "97: still over, peak 97");
        Check(t.Update(87, at.AddSeconds(6)) == DangerChange.None && t.IsOver, "87: not back below yet (needs under 85)");
        Check(t.Update(92, at.AddSeconds(8)) == DangerChange.None, "92 again: the same event, not a second one");
        Check(t.Update(84, at.AddSeconds(10)) == DangerChange.BackBelow && !t.IsOver && Near(t.Peak, 97), "84: back below, peak kept");
        Check(t.Update(90, at.AddSeconds(12)) == DangerChange.Over && Near(t.Peak, 90), "90 exactly: a new event, fresh peak");

        Console.WriteLine("7. The warning waits until an event has lasted 30 s");
        var sus = new DangerTracker(95); var t0 = new DateTime(2026, 12, 5, 21, 0, 0);
        sus.Update(96, t0);
        Check(!sus.Sustained(t0.AddSeconds(10)), "10 s over: no warning yet (a boost spike)");
        sus.Update(97, t0.AddSeconds(28));
        Check(!sus.Sustained(t0.AddSeconds(29)), "29 s: still no warning");
        Check(sus.Sustained(t0.AddSeconds(30)), "30 s: warn");
        sus.Update(92, t0.AddSeconds(32));
        Check(sus.Sustained(t0.AddSeconds(33)), "a dip to 92 (inside the 5 C band) is the same event: still sustained");
        sus.Update(89, t0.AddSeconds(40));
        Check(!sus.IsOver && !sus.Sustained(t0.AddSeconds(41)), "back below 90: over, no warning");
        sus.Update(96, t0.AddSeconds(50));
        Check(!sus.Sustained(t0.AddSeconds(60)), "a new event starts its own 30 s");

        Console.WriteLine(failed == 0 ? "ALL PASSED" : "SOME FAILED");
        return failed == 0 ? 0 : 1;
    }
}
