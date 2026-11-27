using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageBar
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool firstInstance;
            using (var instance = new Mutex(false, @"Local\UsageBar.TaskbarWidget", out firstInstance))
            {
                if (!firstInstance) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new UsageBarContext()) Application.Run(app);
            }
        }
    }

    internal sealed class UsageBarContext : ApplicationContext
    {
        private static readonly TimeSpan CodexInterval = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan CodexStaleAfter = TimeSpan.FromMinutes(10);
        // The Claude Desktop check runs hourly with a few minutes of scheduler jitter.
        private static readonly TimeSpan ClaudeStaleAfter = TimeSpan.FromMinutes(90);
        private const int TrayTextLimit = 63;
        private readonly TaskbarOverlay overlay;
        private readonly NotifyIcon tray;
        private readonly Icon trayIcon;
        private readonly ContextMenuStrip menu;
        private readonly System.Windows.Forms.Timer timer;
        private readonly ToolStripMenuItem refreshItem;
        private DetailsForm details;
        private Task<CodexResult> codexRequest;
        private CodexResult codex = new CodexResult();
        private ClaudeResult claude = new ClaudeResult();
        private ClaudeResult automaticClaude = new ClaudeResult();
        private ClaudeResult manualClaude = new ClaudeResult();
        private DesktopUsage desktopClaude = new DesktopUsage();
        private string trayText;
        private string codexStatus;
        private string claudeStatus;
        private DateTimeOffset nextCodexRead;
        private DateTimeOffset nextClaudeRead;

        public UsageBarContext()
        {
            overlay = new TaskbarOverlay();
            trayIcon = CreateTrayIcon();
            menu = new ContextMenuStrip();
            menu.Items.Add("Usage details", null, delegate { ShowDetails(); });
            refreshItem = (ToolStripMenuItem)menu.Items.Add("Refresh now", null, delegate { RefreshNow(); });
            var showOverlay = new ToolStripMenuItem("Show taskbar meter") { Checked = true, CheckOnClick = true };
            showOverlay.CheckedChanged += delegate { overlay.SetOverlayEnabled(showOverlay.Checked); };
            menu.Items.Add(showOverlay);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitThread(); });
            tray = new NotifyIcon { Icon = trayIcon, Text = "Codex and Claude usage", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object sender, MouseEventArgs args) { if (args.Button == MouseButtons.Left) ShowDetails(); };

            timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += delegate { Update(); };
            timer.Start();
            Update();
        }

        private void Update()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (codexRequest != null && codexRequest.IsCompleted)
            {
                CodexResult result = null;
                try { result = codexRequest.GetAwaiter().GetResult(); }
                catch (Exception) { }
                codexStatus = result == null ? "Codex usage is unavailable." : result.Status;
                if (result != null && result.Status == null) codex = result;
                codexRequest = null;
                nextCodexRead = now + CodexInterval;
            }
            if (codexRequest == null && now >= nextCodexRead) codexRequest = Task.Run(() => CodexProvider.Read());
            refreshItem.Enabled = codexRequest == null;

            if (now >= nextClaudeRead)
            {
                ReloadClaude();
                nextClaudeRead = now.AddSeconds(3);
            }

            var readings = new[]
            {
                new UsageReading("Codex", "5 hours", codex.FiveHour, now, CodexStaleAfter, codexStatus != null),
                new UsageReading("Codex", "7 days", codex.SevenDay, now, CodexStaleAfter, codexStatus != null),
                new UsageReading("Claude", "5 hours", claude.FiveHour, now, ClaudeStaleAfter, claudeStatus != null),
                new UsageReading("Claude", "7 days", claude.SevenDay, now, ClaudeStaleAfter, claudeStatus != null)
            };
            overlay.SetRows(readings[0].Remaining, readings[1].Remaining, readings[2].Remaining, readings[3].Remaining);
            UpdateTrayText(readings);
            if (details != null && !details.IsDisposed && details.Visible)
            {
                string currentCodexStatus = codexRequest != null ? "Checking Codex usage…" : codexStatus;
                if (currentCodexStatus == null && codex.FiveHour == null && codex.SevenDay == null) currentCodexStatus = "Codex returned no five-hour or weekly allowance.";
                string currentClaudeStatus = claudeStatus;
                if (currentClaudeStatus == null && claude.FiveHour == null && claude.SevenDay == null) currentClaudeStatus = "Waiting for Claude Code, the Claude Desktop check, or a manual snapshot.";
                string modelLimits = DescribeModelLimits(now);
                if (modelLimits != null) currentClaudeStatus = currentClaudeStatus == null ? modelLimits : currentClaudeStatus + " " + modelLimits;
                string meterStatus = overlay.HiddenReason == null ? null : "Taskbar meter hidden: " + overlay.HiddenReason + ".";
                details.UpdateReadings(readings, currentCodexStatus, currentClaudeStatus, meterStatus, codexRequest == null);
            }
        }

        private void ReloadClaude()
        {
            claudeStatus = null;
            automaticClaude = ReadSnapshot<ClaudeResult>(ClaudeStatusline.Read) ?? automaticClaude;
            manualClaude = ReadSnapshot<ClaudeResult>(ManualClaude.Read) ?? manualClaude;
            desktopClaude = ReadSnapshot<DesktopUsage>(ClaudeDesktop.Read) ?? desktopClaude;
            claude = new ClaudeResult
            {
                FiveHour = QuotaWindow.Latest(automaticClaude.FiveHour, manualClaude.FiveHour, desktopClaude.FiveHour),
                SevenDay = QuotaWindow.Latest(automaticClaude.SevenDay, manualClaude.SevenDay, desktopClaude.SevenDay)
            };
        }

        private T ReadSnapshot<T>(Func<T> read) where T : class
        {
            try { return read(); }
            catch (IOException) { claudeStatus = "A Claude snapshot could not be read."; return null; }
            catch (UnauthorizedAccessException) { claudeStatus = "A Claude snapshot could not be read."; return null; }
        }

        // Per-model weekly caps (for example a Fable weekly limit) only come from the Claude Desktop check.
        private string DescribeModelLimits(DateTimeOffset now)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, QuotaWindow> model in desktopClaude.Models)
            {
                QuotaWindow quota = model.Value;
                if (quota.HasReset(now)) continue;
                string part = model.Key + " " + quota.Remaining(now, now - quota.ObservedAt >= ClaudeStaleAfter) + " left";
                if (quota.ResetsAt.HasValue) part += " until " + quota.ResetsAt.Value.ToLocalTime().ToString("ddd h:mm tt");
                parts.Add(part);
            }
            return parts.Count == 0 ? null : "Claude Desktop also reports " + string.Join("; ", parts) + ".";
        }

        private void UpdateTrayText(UsageReading[] readings)
        {
            string text = TrayLine("Codex", readings[0].Remaining, readings[1].Remaining) + "\n" +
                TrayLine("Claude", readings[2].Remaining, readings[3].Remaining);
            if (overlay.HiddenReason != null) text += "\nTaskbar meter hidden";
            if (text.Length > TrayTextLimit) text = text.Substring(0, TrayTextLimit);
            if (text == trayText) return;
            trayText = text;
            tray.Text = text;
        }

        private static string TrayLine(string provider, string fiveHour, string sevenDay)
        {
            string line = provider;
            if (fiveHour != UsageReading.NoValue) line += " 5h " + fiveHour;
            if (sevenDay != UsageReading.NoValue) line += " 7d " + sevenDay;
            return line == provider ? provider + " " + UsageReading.NoValue : line;
        }

        private void RefreshNow()
        {
            if (codexRequest == null) nextCodexRead = DateTimeOffset.MinValue;
            nextClaudeRead = DateTimeOffset.MinValue;
            Update();
        }

        private void ShowDetails()
        {
            if (details == null || details.IsDisposed)
            {
                details = new DetailsForm(RefreshNow, delegate
                {
                    nextClaudeRead = DateTimeOffset.MinValue;
                    Update();
                });
            }
            if (details.WindowState == FormWindowState.Minimized) details.WindowState = FormWindowState.Normal;
            details.Show();
            details.Activate();
            Update();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                if (details != null) details.Dispose();
                overlay.Dispose();
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                trayIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        private static Icon CreateTrayIcon()
        {
            using (var bitmap = new Bitmap(32, 32))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.FillRectangle(Brushes.DeepSkyBlue, 3, 7, 26, 6);
                graphics.FillRectangle(Brushes.Orange, 3, 19, 20, 6);
                IntPtr handle = bitmap.GetHicon();
                try { return (Icon)Icon.FromHandle(handle).Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }

    internal sealed class UsageReading
    {
        public const string NoValue = "—";
        public readonly string Provider;
        public readonly string Period;
        public readonly string Remaining;
        public readonly string Reset;
        public readonly string Observation;
        public readonly string Source;

        public UsageReading(string provider, string period, QuotaWindow quota, DateTimeOffset now, TimeSpan staleAfter, bool failed)
        {
            Provider = provider;
            Period = period;
            Remaining = NoValue;
            Reset = NoValue;
            Observation = NoValue;
            Source = NoValue;
            if (quota == null) return;

            TimeSpan age = now - quota.ObservedAt;
            bool stale = failed || age >= staleAfter;
            Remaining = quota.Remaining(now, stale);
            if (quota.ResetsAt.HasValue) Reset = quota.ResetsAt.Value.ToLocalTime().ToString("ddd MMM d, h:mm tt");
            if (quota.HasReset(now)) Reset += " (passed)";
            Observation = FormatAge(age);
            Source = quota.Source;
        }

        private static string FormatAge(TimeSpan age)
        {
            if (age.TotalMinutes < 1) return "Just now";
            if (age.TotalHours < 1) return (int)age.TotalMinutes + " min ago";
            if (age.TotalDays < 1) return (int)age.TotalHours + " hr ago";
            return (int)age.TotalDays + " d ago";
        }
    }
}
