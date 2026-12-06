// tempwatch install / uninstall: copies both exes to Program Files and registers two scheduled
// tasks: the watcher as SYSTEM at boot, the tray for every user at logon.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace Tempwatch
{
    public static class Install
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "tempwatch");
        const string WatcherTask = "tempwatch", TrayTask = "tempwatch-tray";
        static readonly string[] Exes = { "tempwatch.exe", "tempwatch-tray.exe" };

        // The PawnIO release this was tested with, from its official releases.
        const string PawnIOSetupUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
        const string PawnIOSetupSha256 = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032";

        public static bool IsAdmin() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        public static int Run(string runArgs, bool withPawnIO)
        {
            if (!IsAdmin()) { Console.Error.WriteLine("tempwatch install: run this as administrator"); return 1; }
            if (!PawnIO.DriverInstalled)
            {
                if (!withPawnIO)
                {
                    Console.Error.WriteLine("tempwatch install: the PawnIO driver is not installed. Install it from https://pawnio.eu,\n" +
                                            "or run again with --with-pawnio to download and install PawnIO 2.2.0 from its GitHub releases.");
                    return 2;
                }
                if (!InstallPawnIO()) return 2;
            }

            Stop();
            Directory.CreateDirectory(Dir);
            string from = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var exe in Exes)
            {
                string src = Path.Combine(from, exe), dst = Path.Combine(Dir, exe);
                if (!File.Exists(src)) { Console.Error.WriteLine($"tempwatch install: {exe} must sit next to tempwatch.exe"); return 1; }
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) File.Copy(src, dst, true);
            }

            string watcher = Task("tempwatch: CPU temperature watcher and danger log",
                "<BootTrigger><Enabled>true</Enabled></BootTrigger>",
                "<UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel>",
                Path.Combine(Dir, "tempwatch.exe"), ("run " + runArgs).Trim());
            string tray = Task("tempwatch: CPU temperature in the tray, and the warning",
                "<LogonTrigger><Enabled>true</Enabled></LogonTrigger>",
                "<GroupId>S-1-5-32-545</GroupId><RunLevel>LeastPrivilege</RunLevel>",
                Path.Combine(Dir, "tempwatch-tray.exe"), "");
            if (!Register(WatcherTask, watcher) || !Register(TrayTask, tray)) return 1;
            Schtasks($"/Run /TN {WatcherTask}");
            Schtasks($"/Run /TN {TrayTask}");
            Console.WriteLine($"tempwatch: installed in {Dir}, tasks {WatcherTask} (SYSTEM, at boot) and {TrayTask} (each user, at logon), both started.");
            Console.WriteLine($"Readings and the danger log: {Paths.Dir}");
            return 0;
        }

        public static int Uninstall(bool purge)
        {
            if (!IsAdmin()) { Console.Error.WriteLine("tempwatch uninstall: run this as administrator"); return 1; }
            Stop();
            Schtasks($"/Delete /TN {WatcherTask} /F");
            Schtasks($"/Delete /TN {TrayTask} /F");
            if (Directory.Exists(Dir))
            {
                // This exe may be running from there: delete the folder once it has exited.
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 >nul & rmdir /s /q \"{Dir}\"")
                    { CreateNoWindow = true, UseShellExecute = false });
            }
            if (purge && Directory.Exists(Paths.Dir)) Directory.Delete(Paths.Dir, true);
            Console.WriteLine("tempwatch: uninstalled" + (purge ? ", readings and danger log deleted." : $". The danger log stays in {Paths.Dir} (--purge removes it)."));
            Console.WriteLine("PawnIO stays installed: other tools may use it. Remove it under Installed apps if nothing else does.");
            return 0;
        }

        // Ends the tasks and the installed exes, by the path they run from, so nothing else is touched.
        static void Stop()
        {
            Schtasks($"/End /TN {WatcherTask}");
            Schtasks($"/End /TN {TrayTask}");
            var ours = Exes.Select(e => Path.Combine(Dir, e)).ToArray();
            int self = Process.GetCurrentProcess().Id;
            foreach (var name in new[] { "tempwatch", "tempwatch-tray" })
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        try
                        {
                            if (p.Id != self && ours.Any(o => string.Equals(p.MainModule.FileName, o, StringComparison.OrdinalIgnoreCase)))
                            { p.Kill(); p.WaitForExit(5000); }
                        }
                        catch (Exception) { }
                    }
        }

        static bool InstallPawnIO()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "PawnIO_setup.exe");
            Console.WriteLine("tempwatch: downloading " + PawnIOSetupUrl);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            using (var wc = new WebClient()) wc.DownloadFile(PawnIOSetupUrl, tmp);
            string hash;
            using (var sha = SHA256.Create()) using (var f = File.OpenRead(tmp))
                hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
            if (hash != PawnIOSetupSha256)
            {
                File.Delete(tmp);
                Console.Error.WriteLine($"tempwatch install: PawnIO_setup.exe has SHA-256 {hash}, expected {PawnIOSetupSha256}. Not run.");
                return false;
            }
            var p = Process.Start(tmp, "-install -silent");
            bool done = p.WaitForExit(120000);
            File.Delete(tmp);
            if (!done || !PawnIO.DriverInstalled) { Console.Error.WriteLine("tempwatch install: PawnIO's installer did not finish"); return false; }
            Console.WriteLine("tempwatch: PawnIO 2.2.0 installed");
            return true;
        }

        static string Task(string description, string trigger, string principal, string command, string args) =>
            "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
            "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
            $"  <RegistrationInfo><Description>{description}</Description></RegistrationInfo>\n" +
            $"  <Triggers>{trigger}</Triggers>\n" +
            $"  <Principals><Principal id=\"Author\">{principal}</Principal></Principals>\n" +
            "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>" +
            "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
            "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><RestartOnFailure><Interval>PT1M</Interval><Count>999</Count></RestartOnFailure>" +
            // Normal priority (4). Task Scheduler's default, 7, is below normal: at 100% CPU the
            // watcher starved and readings stopped for up to 30 s, just when they matter.
            "<Priority>4</Priority></Settings>\n" +
            $"  <Actions Context=\"Author\"><Exec><Command>{command}</Command><Arguments>{args}</Arguments></Exec></Actions>\n" +
            "</Task>\n";

        static bool Register(string name, string xml)
        {
            string file = Path.Combine(Path.GetTempPath(), name + ".xml");
            File.WriteAllText(file, xml, Encoding.Unicode);
            int rc = Schtasks($"/Create /TN {name} /XML \"{file}\" /F", show: true);
            File.Delete(file);
            if (rc != 0) Console.Error.WriteLine($"tempwatch install: could not register the task {name}");
            return rc == 0;
        }

        static int Schtasks(string args, bool show = false)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd(); p.StandardOutput.ReadToEnd(); p.WaitForExit();
                if (show && p.ExitCode != 0) Console.Error.Write(err);
                return p.ExitCode;
            }
        }
    }
}
