# Usage Bar

Usage Bar is a small Windows 11 utility that shows your remaining Codex and Claude allowance between Weather and Start. A dash means the current value is unavailable. A tilde marks a last reported value.

By default the meter shows **agents**, how many Codex and Claude agents are working right now, and the weekly allowance remaining. The label in front of the weekly value counts down to that tool's reset: `4d` means at least four days are left. A five-hour column appears when either tool reports a five-hour window. Right-click the meter to choose what it shows.

![Usage Bar showing sample agent counts, reset countdowns and weekly values for Codex and Claude](docs/usage-bar-demo.png)

## Display options

Right-click the meter or the tray icon, then pick items under **Show on the meter**:

- **Codex** and **Claude** choose the rows. With one tool, the meter is a single row.
- **Agents working**, **5-hour window** and **Weekly allowance** choose the columns. Fewer columns make the meter narrower, so it fits a busier taskbar.
- **5-hour window** starts on Auto and reads **5-hour window (auto)**. It appears only while a shown tool reports a five-hour window, so plans with only a weekly allowance, such as ChatGPT Pro and Claude's higher tiers, don't get an empty column. Turning it on or off yourself replaces Auto.
- **Reset countdown** labels the five-hour and weekly values with the time left until each reset. It shows whole days from two days out, then hours (`47h`), then minutes (`59m`). Without a known reset time, the label falls back to `5h` or `7d`. Turn it off to always show `5h` and `7d`. In the compact layout the column labels share one header row, so the header shows a countdown only when every row has the same one.

The menu stays open while you change these items. The last tool and the last column can't be turned off, so the meter is never empty. Choices are saved in `%LOCALAPPDATA%\UsageBar\display.json`. Delete that file to return to the defaults.

Left-click the meter to open the details panel. The details panel and the tray tooltip always cover both tools.

## Agents working now

The count is an estimate that Usage Bar reads from files the agents already write. It installs no hooks and never runs inside Claude Code or Codex, so it can't slow them down. It checks every five seconds.

- **Claude:** Claude Code keeps a status file for each running session in `%USERPROFILE%\.claude\sessions`. Sessions marked busy count, along with their subagents that wrote a transcript in the last 90 seconds. Idle sessions that are waiting for you don't count. This covers both terminal and Claude Desktop sessions.
- **Codex:** Codex appends to a rollout file under `%USERPROFILE%\.codex\sessions` while a thread works. Rollouts written in the last two minutes count. A long command that prints nothing for more than two minutes can drop out of the count until the thread writes again.

The details panel splits Claude sessions from subagents. Hover over the tray icon to see both counts with the weekly values.

## Launch

Clone this repository or download and extract its source ZIP on Windows 11 x64. Double-click `Launch-UsageBar.cmd` in the project folder. The first launch builds the executables with the Windows-provided .NET Framework compiler. After building, you can also open `bin\UsageBar.exe` directly. To rebuild, choose **Exit** from the meter or tray menu and run `Build-UsageBar.cmd`.

Select the meter or the two-bar icon in the notification area for reset times, the source of each value, and manual Claude entry. Check the tray overflow if the icon is hidden. Hover over the icon to see the remaining values. The overlay follows the primary taskbar and uses a compact layout when the gap narrows. It hides when neither layout fits, auto-hide is enabled, or a full-screen window covers that monitor. The details panel and tooltip say when and why the meter is hidden.

## Codex

The bar looks for `codex.exe` on PATH or in the installed Codex desktop package. It uses the signed-in Codex client's App Server to check allowance at launch and every five minutes. Use **Refresh now** for an immediate check. If the details panel asks you to sign in, sign in to Codex with the ChatGPT account whose allowance you want to see. Some accounts only report one window. [Codex App Server](https://learn.chatgpt.com/docs/app-server)

## Claude sources

Claude usage can come from three places. For each window, the bar shows the newest observation and names its source in the details panel. Claude values turn into last reported values (`~`) after 90 minutes without a new observation.

- **Claude Desktop check.** Claude Desktop reports its plan usage card to its Code sessions. A scheduled Desktop task can copy that card to `%LOCALAPPDATA%\UsageBar\claude-desktop.json` every hour. Each run is a short Claude session, so it uses a small part of your allowance.
- **Claude Code statusline.** A terminal Claude Code session reports quota after each response. Claude Desktop's Code tab doesn't run statusline commands.
- **Manual entry.** You can copy values from the Claude Usage page.

### Claude Desktop check

In Claude Desktop, open **Scheduled** in the sidebar and create an hourly task. Give it this prompt and adjust the path to your user profile:

```text
Load the tool mcp__ccd_session_mgmt__get_usage with ToolSearch, call it, and save only the `plan` object from its result, exactly as returned, as JSON to C:\Users\<you>\AppData\Local\UsageBar\claude-desktop.json, overwriting the file. If the file exists, Read it first. If the tool fails, write {"status":"unavailable"} instead. Do nothing else.
```

The bar uses the file's write time as the observation time. It reads the all-models weekly window and any session window. Per-model weekly limits, such as a model-specific weekly cap, appear in the details panel.

Claude Desktop is a packaged Windows app. Files that its tasks write under AppData go into its private folder, `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Local\UsageBar`, and apps started outside Claude can't see them at the usual path. The bar reads that folder too and uses the newest copy, so the check works however you start the bar.

## Claude Desktop or web

Select **Open Claude Usage** from the details window. Copy the used percentage for **Current week (all models)** with **Enter Claude usage**. While the meter shows the 5-hour window, the dialog also takes **Current session**. The reset time is optional and uses Windows local time. The bar converts usage to remaining allowance. [Claude Usage](https://claude.ai/settings/usage)

## Automatic Claude Code updates

Use a recent Claude Code CLI signed into the Claude subscription you want to monitor. The statusline quota feed is available on supported subscription plans. If the CLI is unavailable, follow Anthropic's Windows installation and sign-in instructions. [Claude Code quickstart](https://code.claude.com/docs/en/quickstart)

Add the following top-level `statusLine` setting to `%USERPROFILE%\.claude\settings.json`. Replace `C:/Tools/Usage Bar/bin/ClaudeStatusline.exe` with the full path to your built helper, using forward slashes. Keep your other settings in place and save a copy of any existing `statusLine` command so you can restore it later.

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell.exe -NoProfile -NonInteractive -Command \"& 'C:/Tools/Usage Bar/bin/ClaudeStatusline.exe'\""
  }
}
```

If Claude Code runs your statusline through Git Bash, you can skip the PowerShell startup by quoting the helper path directly: `"command": "\"C:/Tools/Usage Bar/bin/ClaudeStatusline.exe\""`.

The helper receives quota values after a normal response in a terminal Claude Code session on a supported plan. Claude Desktop or web activity may take until the next Claude Code or Claude Desktop observation to appear. A newer manual entry can fill that gap. The details panel shows which source supplied each window. The same quota observation can be reported more than once, so repeated identical values retain their first observation time. [Claude Code statusline](https://code.claude.com/docs/en/statusline#rate-limit-usage)

Local Claude snapshots live under `%LOCALAPPDATA%\UsageBar`. The helper stores usage percentages, observation times, and any reset times. To disable the Claude Code feed, restore your previous `statusLine` setting or remove the one above.
