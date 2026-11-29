using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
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
        private static readonly TimeSpan AgentInterval = TimeSpan.FromSeconds(5);
        private const int TrayTextLimit = 63;
        private const string KeepMenuOpen = "keep-open";
        private static readonly TimeSpan FiveHourWindow = TimeSpan.FromHours(5);
        private readonly TaskbarOverlay overlay;
        private readonly DisplayOptions options;
        private readonly ToolStripMenuItem codexItem;
        private readonly ToolStripMenuItem claudeItem;
        private readonly ToolStripMenuItem agentsItem;
        private readonly ToolStripMenuItem fiveHourItem;
        private readonly ToolStripMenuItem weeklyItem;
        private readonly ToolStripMenuItem countdownItem;
        private bool showingFiveHour;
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
        private Task<AgentCounts> agentRequest;
        private AgentCounts agents;
        private DateTimeOffset nextAgentRead;

        public UsageBarContext()
        {
            overlay = new TaskbarOverlay();
            options = DisplayOptions.Load();
            trayIcon = CreateTrayIcon();

            // The meter and the tray icon share this menu.
            menu = new ContextMenuStrip();
            menu.Items.Add("Usage details", null, delegate { ShowDetails(); });
            refreshItem = (ToolStripMenuItem)menu.Items.Add("Refresh now", null, delegate { RefreshNow(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Show on the meter") { Enabled = false });
            codexItem = AddToggle("Codex", delegate { options.Codex = !options.Codex; });
            claudeItem = AddToggle("Claude", delegate { options.Claude = !options.Claude; });
            agentsItem = AddToggle("Agents working", delegate { options.Agents = !options.Agents; });
            fiveHourItem = AddToggle("5-hour window", delegate { options.FiveHour = !showingFiveHour; });
            weeklyItem = AddToggle("Weekly allowance", delegate { options.Weekly = !options.Weekly; });
            countdownItem = AddToggle("Reset countdown", delegate { options.Countdown = !options.Countdown; });
            menu.Items.Add(new ToolStripSeparator());
            var showOverlay = new ToolStripMenuItem("Show taskbar meter") { Checked = true, CheckOnClick = true };
            showOverlay.CheckedChanged += delegate { overlay.SetOverlayEnabled(showOverlay.Checked); };
            menu.Items.Add(showOverlay);
            menu.Items.Add("Exit", null, delegate { ExitThread(); });
            menu.Opening += delegate { SyncMenu(); };
            menu.Closing += KeepMenuOpenForToggles;
            tray = new NotifyIcon { Icon = trayIcon, Text = "Codex and Claude usage", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object sender, MouseEventArgs args) { if (args.Button == MouseButtons.Left) ShowDetails(); };
            overlay.MenuRequested += delegate { ShowMenuAtCursor(); };
            overlay.DetailsRequested += delegate { ShowDetails(); };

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

            // Agent counts come from a passive file scan, kept off the UI thread like the Codex request.
            if (agentRequest != null && agentRequest.IsCompleted)
            {
                AgentCounts result = null;
                try { result = agentRequest.GetAwaiter().GetResult(); }
                catch (Exception) { }
                agents = result;
                agentRequest = null;
                nextAgentRead = now + AgentInterval;
            }
            if (agentRequest == null && now >= nextAgentRead) agentRequest = Task.Run(() => AgentActivity.Read());
            string codexAgents = agents != null && agents.CodexAvailable ? agents.Codex.ToString(CultureInfo.InvariantCulture) : UsageReading.NoValue;
            string claudeAgents = agents != null && agents.ClaudeAvailable ? agents.Claude.ToString(CultureInfo.InvariantCulture) : UsageReading.NoValue;

            // The five-hour column follows the display options. On Auto it appears only while a shown tool reports that window.
            bool anyFiveHour = (options.Codex && IsCurrent(codex.FiveHour, now)) || (options.Claude && IsCurrent(claude.FiveHour, now));
            showingFiveHour = options.ShowFiveHour(anyFiveHour);
            var codexWeek = new UsageReading("Codex", "7 days", codex.SevenDay, now, CodexStaleAfter, codexStatus != null);
            var claudeWeek = new UsageReading("Claude", "7 days", claude.SevenDay, now, ClaudeStaleAfter, claudeStatus != null);
            var codexSession = new UsageReading("Codex", "5 hours", codex.FiveHour, now, CodexStaleAfter, codexStatus != null);
            var claudeSession = new UsageReading("Claude", "5 hours", claude.FiveHour, now, ClaudeStaleAfter, claudeStatus != null);
            UsageReading[] readings = showingFiveHour
                ? new[] { codexSession, codexWeek, claudeSession, claudeWeek }
                : new[] { codexWeek, claudeWeek };
            overlay.SetCard(BuildCard(now, codexAgents, codexSession.Remaining, codexWeek.Remaining, claudeAgents, claudeSession.Remaining, claudeWeek.Remaining));
            UpdateTrayText(codexAgents, codexSession.Remaining, codexWeek.Remaining, claudeAgents, claudeSession.Remaining, claudeWeek.Remaining);
            if (details != null && !details.IsDisposed && details.Visible)
            {
                string currentCodexStatus = codexRequest != null ? "Checking Codex usage…" : codexStatus;
                if (currentCodexStatus == null && codex.SevenDay == null && (!showingFiveHour || codex.FiveHour == null))
                    currentCodexStatus = showingFiveHour ? "Codex returned no five-hour or weekly allowance." : "Codex returned no weekly allowance.";
                string currentClaudeStatus = claudeStatus;
                if (currentClaudeStatus == null && claude.SevenDay == null) currentClaudeStatus = "Waiting for Claude Code, the Claude Desktop check, or a manual snapshot.";
                string modelLimits = DescribeModelLimits(now);
                if (modelLimits != null) currentClaudeStatus = currentClaudeStatus == null ? modelLimits : currentClaudeStatus + " " + modelLimits;
                string meterStatus = overlay.HiddenReason == null ? null : "Taskbar meter hidden: " + overlay.HiddenReason + ".";
                details.UpdateReadings(readings, currentCodexStatus, currentClaudeStatus, DescribeAgents(), meterStatus, codexRequest == null);
            }
        }

        // A five-hour window counts until its reset passes, or for five hours when no reset time is known.
        private static bool IsCurrent(QuotaWindow window, DateTimeOffset now)
        {
            if (window == null) return false;
            return window.ResetsAt.HasValue ? !window.HasReset(now) : now - window.ObservedAt < FiveHourWindow;
        }

        private CardModel BuildCard(DateTimeOffset now, string codexAgents, string codexSession, string codexWeek, string claudeAgents, string claudeSession, string claudeWeek)
        {
            var card = new CardModel();
            if (options.Agents) card.Columns.Add(CardColumn.Agents);
            if (showingFiveHour) card.Columns.Add(CardColumn.FiveHour);
            if (options.Weekly) card.Columns.Add(CardColumn.Weekly);
            if (options.Codex)
            {
                card.Rows.Add(new CardRow("Codex", CardRow.CodexColor, CardValues(codexAgents, codexSession, codexWeek))
                {
                    Labels = CardLabels(codex.FiveHour, codex.SevenDay, now)
                });
            }
            if (options.Claude)
            {
                card.Rows.Add(new CardRow("Claude", CardRow.ClaudeColor, CardValues(claudeAgents, claudeSession, claudeWeek))
                {
                    Labels = CardLabels(claude.FiveHour, claude.SevenDay, now)
                });
            }
            return card;
        }

        // With Reset countdown on, the 5h and 7d labels show the time left until each reset.
        // A null label keeps "5h" or "7d", for example when no reset time is known.
        private string[] CardLabels(QuotaWindow session, QuotaWindow week, DateTimeOffset now)
        {
            if (!options.Countdown) return null;
            var labels = new List<string>(3);
            if (options.Agents) labels.Add(null);
            if (showingFiveHour) labels.Add(session == null ? null : session.ResetCountdown(now));
            if (options.Weekly) labels.Add(week == null ? null : week.ResetCountdown(now));
            return labels.ToArray();
        }

        // Values in the same order as the columns in BuildCard.
        private string[] CardValues(string agentCount, string session, string week)
        {
            var values = new List<string>(3);
            if (options.Agents) values.Add(agentCount);
            if (showingFiveHour) values.Add(session);
            if (options.Weekly) values.Add(week);
            return values.ToArray();
        }

        private ToolStripMenuItem AddToggle(string text, Action toggle)
        {
            var item = new ToolStripMenuItem(text) { Tag = KeepMenuOpen };
            item.Click += delegate
            {
                toggle();
                // With agents and weekly off, the five-hour column is the only one left, so it stops following Auto.
                if (!options.Agents && !options.Weekly) options.FiveHour = true;
                try { options.Save(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Update();
                SyncMenu();
            };
            menu.Items.Add(item);
            return item;
        }

        // The last tool and the last column can't be turned off, so the meter is never empty.
        private void SyncMenu()
        {
            codexItem.Checked = options.Codex;
            claudeItem.Checked = options.Claude;
            agentsItem.Checked = options.Agents;
            fiveHourItem.Checked = showingFiveHour;
            weeklyItem.Checked = options.Weekly;
            fiveHourItem.Text = options.FiveHour.HasValue ? "5-hour window" : "5-hour window (auto)";

            codexItem.Enabled = !options.Codex || options.Claude;
            claudeItem.Enabled = !options.Claude || options.Codex;
            int columns = (options.Agents ? 1 : 0) + (showingFiveHour ? 1 : 0) + (options.Weekly ? 1 : 0);
            agentsItem.Enabled = !options.Agents || columns > 1;
            fiveHourItem.Enabled = !showingFiveHour || columns > 1;
            weeklyItem.Enabled = !options.Weekly || columns > 1;
            countdownItem.Checked = options.Countdown;
            countdownItem.Enabled = showingFiveHour || options.Weekly;
        }

        // Toggling what the meter shows keeps the menu open so several items can be changed at once.
        private void KeepMenuOpenForToggles(object sender, ToolStripDropDownClosingEventArgs args)
        {
            if (args.CloseReason != ToolStripDropDownCloseReason.ItemClicked) return;
            foreach (ToolStripItem item in menu.Items)
            {
                if (item.Selected && KeepMenuOpen.Equals(item.Tag))
                {
                    args.Cancel = true;
                    return;
                }
            }
        }

        // Like the tray icon, take the foreground first so a click anywhere else closes the menu.
        private void ShowMenuAtCursor()
        {
            SetForegroundWindow(overlay.Handle);
            menu.Show(Cursor.Position, ToolStripDropDownDirection.AboveRight);
        }

        private string DescribeAgents()
        {
            if (agents == null) return "Counting agents…";
            string codexPart = agents.CodexAvailable ? "Codex " + agents.Codex : "Codex " + UsageReading.NoValue;
            string claudePart = agents.ClaudeAvailable ? "Claude " + agents.ClaudeSessions : "Claude " + UsageReading.NoValue;
            if (agents.ClaudeAvailable && agents.ClaudeSubagents > 0)
                claudePart += " (+" + agents.ClaudeSubagents + (agents.ClaudeSubagents == 1 ? " subagent)" : " subagents)");
            return "Agents working now: " + codexPart + " · " + claudePart + ". Estimated from the agents' own session files.";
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

        private void UpdateTrayText(string codexAgents, string codexSession, string codexWeek, string claudeAgents, string claudeSession, string claudeWeek)
        {
            string session = showingFiveHour ? codexSession : null;
            string text = TrayLine("Codex", session, codexWeek, codexAgents) + "\n" +
                TrayLine("Claude", showingFiveHour ? claudeSession : null, claudeWeek, claudeAgents);
            // Two five-hour lines with agent counts can pass the tooltip limit. The details panel still has the counts.
            if (text.Length > TrayTextLimit)
                text = TrayLine("Codex", session, codexWeek, UsageReading.NoValue) + "\n" +
                    TrayLine("Claude", showingFiveHour ? claudeSession : null, claudeWeek, UsageReading.NoValue);
            const string hiddenNote = "\nTaskbar meter hidden";
            if (overlay.HiddenReason != null && text.Length + hiddenNote.Length <= TrayTextLimit) text += hiddenNote;
            if (text.Length > TrayTextLimit) text = text.Substring(0, TrayTextLimit);
            if (text == trayText) return;
            trayText = text;
            tray.Text = text;
        }

        private static string TrayLine(string provider, string fiveHour, string sevenDay, string agentCount)
        {
            string line = provider + (fiveHour != null ? " 5h " + fiveHour + " · 7d " : " 7d ") + sevenDay;
            if (agentCount != UsageReading.NoValue) line += " · " + agentCount + (agentCount == "1" ? " agent" : " agents");
            return line;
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
                }, () => showingFiveHour);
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

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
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
