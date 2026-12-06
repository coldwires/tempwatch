// tempwatch tray: the number in the notification area, and the warning window at the danger point.
// Runs in the user's session and only reads what tempwatch run writes, so it needs no rights.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Tempwatch
{
    public static class Tray
    {
        const int PollMs = 2000;
        const double StaleSeconds = 15;
        const int RealertMinutes = 5;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static int Run()
        {
            using (var single = new System.Threading.Mutex(true, @"Local\tempwatch-tray", out bool first))
            {
                if (!first) return 0;
                Application.EnableVisualStyles();
                var app = new TrayApp();
                Application.Run();
                app.Dispose();
            }
            return 0;
        }

        static string lastText = "";

        // (cpu_c, mhz, load) from the watcher's latest reading, or null when missing or stale.
        public static (int c, double mhz, double load)? Latest()
        {
            // Opened so the watcher can still replace the file while it is open (File.ReadAllText
            // blocks that). If the read fails anyway, the last good text is used: it turns stale,
            // and so grey, only once it is StaleSeconds old, not on one unlucky read.
            try
            {
                using (var fs = new FileStream(Paths.Now, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs))
                    lastText = r.ReadToEnd();
            }
            catch (FileNotFoundException) { lastText = ""; }
            catch (Exception) { }
            string[] p = lastText.Trim().Split(',');
            if (p.Length < 4 || !long.TryParse(p[0], out long at) || !int.TryParse(p[1], out int c)) return null;
            if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at) > StaleSeconds) return null;
            double.TryParse(p[2], NumberStyles.Float, Inv, out double mhz);
            double.TryParse(p[3], NumberStyles.Float, Inv, out double load);
            return (c, mhz, load);
        }

        public static double DangerPoint()
        {
            try { return double.Parse(File.ReadAllText(Paths.Danger).Trim(), Inv); } catch (Exception) { return 90; }
        }

        public static string LastEvent()
        {
            try
            {
                var l = File.ReadAllLines(Paths.Events).LastOrDefault(x => x.StartsWith("20"));
                if (l == null) return "";
                var p = l.Split(',');
                return p[0].Substring(5, 11) + " " + Tooltip.Kind(p[1]);
            }
            catch (Exception) { return ""; }
        }

        sealed class TrayApp : IDisposable
        {
            readonly NotifyIcon icon = new NotifyIcon();
            readonly Timer timer = new Timer { Interval = PollMs };
            Warning warning;
            IntPtr hicon = IntPtr.Zero;
            string shown = "";
            DangerTracker tracker;                    // the danger event, as the tray sees it
            DateTime dismissedAt = DateTime.MinValue;

            public TrayApp()
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add("Open danger log", null, (s, e) => Open(Paths.Events, "No danger events yet."));
                menu.Items.Add("Open today's log", null, (s, e) => Open(Paths.DayLog(DateTime.Now), "No daily log: it is off on this machine."));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Exit", null, (s, e) => { icon.Visible = false; Application.Exit(); });
                icon.ContextMenuStrip = menu;
                icon.Visible = true;
                // A failed update is skipped: an exception here would put a WinForms error dialog on screen
                // every 2 seconds. The next tick tries again.
                timer.Tick += (s, e) => { try { Update(); } catch (Exception) { } };
                try { Update(); } catch (Exception) { }
                timer.Start();
            }

            void Open(string path, string missing)
            {
                if (File.Exists(path)) Process.Start("notepad.exe", "\"" + path + "\"");
                else MessageBox.Show(missing, "tempwatch");
            }

            void Update()
            {
                double danger = DangerPoint(), warm = danger - 10;
                var r = Latest();
                string text; Color bg;
                if (r == null) { text = "--"; bg = Color.Gray; }
                else
                {
                    int c = r.Value.c;
                    text = c.ToString(Inv);
                    bg = c >= danger ? Color.FromArgb(200, 30, 30) : c >= warm ? Color.FromArgb(215, 120, 0) : Color.FromArgb(30, 140, 70);
                }
                if (text + bg.ToArgb() != shown) { SetIcon(text, bg); shown = text + bg.ToArgb(); }

                icon.Text = r == null ? Tooltip.Build(null, 0, 0, danger, "")
                                      : Tooltip.Build(r.Value.c, r.Value.mhz, r.Value.load, danger, LastEvent());

                if (r == null) return;
                int t = r.Value.c;
                var now = DateTime.Now;
                if (tracker == null || tracker.Danger != danger) tracker = new DangerTracker(danger);
                var change = tracker.Update(t, now);
                if (change == DangerChange.Over) dismissedAt = DateTime.MinValue;
                // The icon turns red at once (above). The window waits until the event has lasted.
                if (t >= danger && tracker.Sustained(now))
                {
                    bool open = warning != null && !warning.IsDisposed;
                    if (open) warning.Show(t, danger, tracker.Start);
                    else if ((now - dismissedAt).TotalMinutes >= RealertMinutes)
                    {
                        warning = new Warning(() => dismissedAt = DateTime.Now);
                        warning.Show(t, danger, tracker.Start);
                    }
                }
                else if (change == DangerChange.BackBelow && warning != null && !warning.IsDisposed)
                    warning.Cooled(t);
            }

            void SetIcon(string text, Color bg)
            {
                int size = SystemInformation.SmallIconSize.Width;
                using (var bmp = new Bitmap(size, size))
                using (var g = Graphics.FromImage(bmp))
                using (var brush = new SolidBrush(bg))
                using (var font = new Font("Segoe UI", size * (text.Length >= 3 ? 0.42f : 0.62f), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    g.Clear(Color.Transparent);
                    g.FillRectangle(brush, 0, 0, size, size);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(text, font, Brushes.White, new RectangleF(-1, 0, size + 2, size), fmt);
                    IntPtr h = bmp.GetHicon();
                    icon.Icon = Icon.FromHandle(h);
                    if (hicon != IntPtr.Zero) DestroyIcon(hicon);
                    hicon = h;
                }
            }

            public void Dispose()
            {
                timer.Dispose(); icon.Dispose();
                if (hicon != IntPtr.Zero) DestroyIcon(hicon);
            }

            [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        }

        // The warning: stays on screen, above other windows, until Dismiss. Shown without taking
        // the keyboard focus, so it does not interrupt typing.
        sealed class Warning : Form
        {
            readonly Label title = new Label(), body = new Label();
            readonly Action onDismiss;

            public Warning(Action onDismiss)
            {
                this.onDismiss = onDismiss;
                FormBorderStyle = FormBorderStyle.FixedToolWindow;
                Text = "tempwatch";
                TopMost = true; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
                BackColor = Color.FromArgb(40, 40, 44); ForeColor = Color.White;
                AutoScaleMode = AutoScaleMode.Dpi;
                Font = new Font("Segoe UI", 12f);
                title.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
                title.ForeColor = Color.FromArgb(255, 110, 100);
                foreach (var l in new[] { title, body }) { l.AutoSize = true; l.MaximumSize = new Size(460, 0); }
                var dismiss = new Button { Text = "Dismiss", AutoSize = true, FlatStyle = FlatStyle.System };
                dismiss.Click += (s, e) => Close();
                FormClosed += (s, e) => onDismiss();          // the X counts as Dismiss too
                var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(16), WrapContents = false };
                panel.Controls.AddRange(new Control[] { title, body, dismiss });
                Controls.Add(panel);
                AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            }

            protected override bool ShowWithoutActivation => true;

            public void Show(int c, double danger, DateTime since)
            {
                title.Text = $"CPU hot: {c} C";
                title.ForeColor = Color.FromArgb(255, 110, 100);
                body.Text = $"At or above {danger.ToString(Inv)} C since {since:HH:mm}. " +
                            $"Logged in {Paths.Events}";
                if (!Visible) { base.Show(); Place(); }
            }

            public void Cooled(int c)
            {
                title.Text = $"CPU back to {c} C";
                title.ForeColor = Color.FromArgb(120, 210, 140);
            }

            void Place()
            {
                var area = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
            }
        }
    }
}
