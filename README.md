# Usage Bar

Usage Bar is a small Windows 11 utility that shows your remaining Codex and Claude allowance between Weather and Start. `5h` is the session window and `7d` is the weekly window. A dash means the current value is unavailable. A tilde marks a last reported value.

![Usage Bar showing sample five-hour and weekly values for Codex and Claude](docs/usage-bar-demo.png)

## Launch

Clone this repository or download and extract its source ZIP on Windows 11 x64. Double-click `Launch-UsageBar.cmd` in the project folder. The first launch builds the executables with the Windows-provided .NET Framework compiler. After building, you can also open `bin\UsageBar.exe` directly. To rebuild, choose **Exit** from the tray menu and run `Build-UsageBar.cmd`.

Select the two-bar icon in the notification area for reset times, the source of each value, and manual Claude entry. Check the tray overflow if the icon is hidden. The overlay follows the primary taskbar as its layout changes. It hides when the gap is too narrow, auto-hide is enabled, or a full-screen window covers that monitor.

## Codex

The bar looks for `codex.exe` on PATH or in the installed Codex desktop package. It uses the signed-in Codex client's App Server to check allowance at launch and every five minutes. Use **Refresh now** for an immediate check. If the details panel asks you to sign in, sign in to Codex with the ChatGPT account whose allowance you want to see. Some accounts only report one window. [Codex App Server](https://learn.chatgpt.com/docs/app-server)

## Claude Desktop or web

Select **Open Claude Usage** from the details window. Copy the used percentages for **Current session** or **Current week (all models)** with **Enter Claude usage**. Reset times are optional and use Windows local time. Saving one window keeps the other window's earlier snapshot. The bar converts usage to remaining allowance. [Claude Usage](https://claude.ai/settings/usage)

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

The helper receives quota values after a normal response in a supported Claude Code session. Claude Desktop or web activity may take until the next Claude Code observation to appear. A newer manual entry can fill that gap. The details panel shows which source supplied each window. The same quota observation can be reported more than once, so repeated identical values retain their first observation time. [Claude Code statusline](https://code.claude.com/docs/en/statusline#rate-limit-usage)

Local Claude snapshots live under `%LOCALAPPDATA%\UsageBar`. The helper stores usage percentages, observation times, and any reset times. To disable the Claude Code feed, restore your previous `statusLine` setting or remove the one above.
