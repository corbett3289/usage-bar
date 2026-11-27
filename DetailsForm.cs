using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace UsageBar
{
    internal sealed class DetailsForm : Form
    {
        private readonly DataGridView grid;
        private readonly Label status;
        private readonly Button refresh;

        public DetailsForm(Action refreshNow, Action snapshotSaved, Func<bool> showFiveHour)
        {
            Text = "Codex and Claude usage";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(770, 290);
            MinimumSize = Size;
            Font = new Font("Segoe UI", 9f);

            grid = new DataGridView
            {
                AccessibleName = "Usage allowances and reset times",
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                ScrollBars = ScrollBars.Vertical,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle,
                RowTemplate = { Height = 24 }
            };
            AddColumn("Provider", 75);
            AddColumn("Window", 75);
            AddColumn("Remaining", 95);
            AddColumn("Reset (local time)", 230);
            AddColumn("Observed", 100);
            AddColumn("Source", 100);
            grid.Rows.Add(2);

            status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            refresh = MakeButton("Refresh now", refreshNow);
            var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            controls.Controls.Add(refresh);
            controls.Controls.Add(MakeButton("Open Claude Usage", OpenClaudeUsage));
            controls.Controls.Add(MakeButton("Enter Claude usage…", delegate
            {
                using (var dialog = new ManualUsageDialog(showFiveHour()))
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK) snapshotSaved();
                }
            }));

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.Controls.Add(new Label { AutoSize = true, Text = "Included allowance remaining", Margin = new Padding(3, 1, 0, 7) }, 0, 0);
            layout.Controls.Add(grid, 0, 1);
            layout.Controls.Add(status, 0, 2);
            layout.Controls.Add(controls, 0, 3);
            Controls.Add(layout);
            ActiveControl = refresh;
            grid.ClearSelection();
        }

        public void UpdateReadings(UsageReading[] readings, string codexStatus, string claudeStatus, string agentStatus, string meterStatus, bool canRefresh)
        {
            SetRowCount(readings.Length);
            for (int index = 0; index < readings.Length; index++)
            {
                UsageReading reading = readings[index];
                string[] values = { reading.Provider, reading.Period, reading.Remaining, reading.Reset, reading.Observation, reading.Source };
                for (int column = 0; column < values.Length; column++)
                {
                    DataGridViewCell cell = grid.Rows[index].Cells[column];
                    if (!string.Equals(cell.Value as string, values[column], StringComparison.Ordinal)) cell.Value = values[column];
                }
            }
            bool hasStaleValue = Array.Exists(readings, reading => reading.Remaining.StartsWith("~", StringComparison.Ordinal));
            string legend = hasStaleValue ? "~ Last reported value" : null;
            status.Text = string.Join(Environment.NewLine, Array.FindAll(new[] { agentStatus, codexStatus, claudeStatus, meterStatus, legend }, value => !string.IsNullOrEmpty(value)));
            refresh.Enabled = canRefresh;
        }

        // The five-hour rows come and go with the display options. The window grows or shrinks to match.
        private void SetRowCount(int count)
        {
            int current = grid.Rows.Count;
            if (count == current || count <= 0) return;
            int rowHeight = current > 0 ? grid.Rows[0].Height : grid.RowTemplate.Height;
            if (count > current) grid.Rows.Add(count - current);
            else while (grid.Rows.Count > count) grid.Rows.RemoveAt(grid.Rows.Count - 1);
            grid.ClearSelection();

            int change = (count - current) * rowHeight;
            int previousHeight = Height;
            MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height + change);
            if (WindowState == FormWindowState.Normal) Height = Math.Max(MinimumSize.Height, previousHeight + change);
        }

        private void AddColumn(string title, float weight)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = title, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable });
        }

        private static Button MakeButton(string text, Action clicked)
        {
            var button = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 1, 6, 1) };
            button.Click += delegate { clicked(); };
            return button;
        }

        private void OpenClaudeUsage()
        {
            try { Process.Start(new ProcessStartInfo("https://claude.ai/settings/usage") { UseShellExecute = true }); }
            catch (Win32Exception)
            {
                MessageBox.Show(this, "Open claude.ai/settings/usage in your browser.", "Claude Usage", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    internal sealed class ManualUsageDialog : Form
    {
        private readonly TextBox fiveHour;
        private readonly TextBox sevenDay;
        private readonly DateTimePicker fiveHourReset;
        private readonly DateTimePicker sevenDayReset;
        private readonly Label error;

        // The session row appears only while the meter shows the five-hour window.
        public ManualUsageDialog(bool includeSession)
        {
            Text = "Enter Claude usage";
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ClientSize = new Size(502, includeSession ? 213 : 183);
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 3, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            Controls.Add(layout);

            string instructionText = includeSession
                ? "Copy the used percentage from Claude Usage for either window."
                : "Copy the used percentage for Current week (all models) from Claude Usage.";
            var instructions = new Label { Text = instructionText, AutoSize = true, Margin = new Padding(3, 0, 3, 12) };
            layout.Controls.Add(instructions, 0, 0);
            layout.SetColumnSpan(instructions, 3);
            layout.Controls.Add(FieldLabel("% used"), 1, 1);
            layout.Controls.Add(FieldLabel("Reset time (optional)"), 2, 1);
            int weekRow = 2;
            if (includeSession)
            {
                layout.Controls.Add(FieldLabel("Current session"), 0, 2);
                fiveHour = PercentBox("Session percentage used");
                fiveHourReset = ResetPicker("Session reset time");
                layout.Controls.Add(fiveHour, 1, 2);
                layout.Controls.Add(fiveHourReset, 2, 2);
                weekRow = 3;
            }
            layout.Controls.Add(FieldLabel("Week (all models)"), 0, weekRow);
            sevenDay = PercentBox("All-model weekly percentage used");
            sevenDayReset = ResetPicker("All-model weekly reset time");
            layout.Controls.Add(sevenDay, 1, weekRow);
            layout.Controls.Add(sevenDayReset, 2, weekRow);

            error = new Label { Dock = DockStyle.Fill, ForeColor = SystemColors.HotTrack, TextAlign = ContentAlignment.MiddleLeft };
            layout.Controls.Add(error, 0, 4);
            layout.SetColumnSpan(error, 3);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var save = new Button { Text = "Save", AutoSize = true };
            save.Click += delegate { SaveSnapshot(); };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(save);
            layout.Controls.Add(buttons, 0, 5);
            layout.SetColumnSpan(buttons, 3);
            AcceptButton = save;
            CancelButton = cancel;
        }

        private void SaveSnapshot()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            QuotaWindow session = null;
            QuotaWindow week;
            if (fiveHour != null && !TryWindow(fiveHour, fiveHourReset, now, out session)) return;
            if (!TryWindow(sevenDay, sevenDayReset, now, out week)) return;
            if (session == null && week == null)
            {
                error.Text = fiveHour != null ? "Enter the used percentage for at least one window." : "Enter the used percentage for the week.";
                return;
            }
            try { ManualClaude.Save(session, week); }
            catch (IOException) { error.Text = "The local snapshot could not be saved."; return; }
            catch (UnauthorizedAccessException) { error.Text = "The local snapshot could not be saved."; return; }
            DialogResult = DialogResult.OK;
        }

        private bool TryWindow(TextBox used, DateTimePicker reset, DateTimeOffset now, out QuotaWindow window)
        {
            window = null;
            string text = used.Text.Trim();
            if (text.Length == 0 && !reset.Checked) return true;
            double percent;
            if (text.EndsWith("%", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1).TrimEnd();
            if (!ManualClaude.TryPercent(text, CultureInfo.CurrentCulture, out percent))
            {
                error.Text = "Use a percentage from 0 to 100.";
                used.Focus();
                return false;
            }

            DateTimeOffset? resetsAt = null;
            if (reset.Checked)
            {
                DateTime value = DateTime.SpecifyKind(reset.Value, DateTimeKind.Unspecified);
                DateTimeOffset local = new DateTimeOffset(value, TimeZoneInfo.Local.GetUtcOffset(value));
                if (TimeZoneInfo.Local.IsInvalidTime(value) || local <= now)
                {
                    error.Text = "Choose a valid local reset time in the future.";
                    reset.Focus();
                    return false;
                }
                resetsAt = local;
            }

            window = new QuotaWindow { UsedPercent = percent, ObservedAt = now, ResetsAt = resetsAt, Source = "Manual" };
            return true;
        }

        private static Label FieldLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };
        }

        private static TextBox PercentBox(string name)
        {
            return new TextBox { AccessibleName = name, MaxLength = 12, Width = 75 };
        }

        private static DateTimePicker ResetPicker(string name)
        {
            return new DateTimePicker { AccessibleName = name, Format = DateTimePickerFormat.Custom,
                CustomFormat = "MMM d, yyyy  h:mm tt", ShowCheckBox = true, Checked = false, Dock = DockStyle.Fill };
        }
    }
}
