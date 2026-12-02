# Usage Bar changelog

## 2026-12-02

- Fixed Claude showing `—` when the bar runs outside Claude Desktop. Claude Desktop is a packaged app, so the hourly Desktop check's `claude-desktop.json` lands in its private folder. The bar now reads `%LOCALAPPDATA%\Packages\Claude_*\LocalCache\Local\UsageBar` as well as `%LOCALAPPDATA%\UsageBar` and uses the newest copy of each file. Saved display choices are read the same way.

## 2026-11-28

- The five-hour and weekly labels now count down to each tool's reset, such as `5d`, then `47h`, then `59m`, instead of always reading `5h` and `7d`. They fall back to `5h` and `7d` when no reset time is known.
- Added a **Reset countdown** item to the meter menu to switch back to the fixed labels. It's on by default and saved in `display.json`.
- Labels now sit against their values, and the five-hour and weekly labels are wider so a countdown such as `59m` fits.

## 2026-11-27 (display options)

- Right-click the meter or the tray icon to choose what the meter shows: Codex, Claude, agents working, the 5-hour window and the weekly allowance. The menu stays open while you change items, and the last tool and the last column can't be turned off. Choices are saved in `display.json`.
- The 5-hour window is back as an option. On Auto, the default, it appears only while a shown tool reports a five-hour window. The details panel and manual Claude entry add the session rows while it's shown.
- With one tool the meter is a single row. Fewer columns make it narrower.
- Left-click the meter to open the details panel. The meter now takes clicks without taking focus.
- `main` now matches this build, so one build serves weekly-only and five-hour plans.

## 2026-11-27 (`pro-max` branch)

- Removed the five-hour window from the meter, the details panel and manual Claude entry, for plans with only a weekly allowance.
- Added an estimated count of agents working now in the freed column, for Codex and Claude separately. It reads Claude Code's session status files, recent subagent transcripts and recently written Codex rollouts. It uses no hooks.
- Narrowed the full meter so it stays in its full layout on a busier taskbar.

## 2026-11-27

- Added a Claude Desktop source. An hourly Desktop scheduled task copies the plan usage card to `claude-desktop.json`, and the newest Claude Code, Claude Desktop or manual observation wins for each window. Per-model weekly limits appear in the details panel.
- Claude values now become last reported values after 90 minutes instead of one hour, to match the hourly Desktop check.
- The tray tooltip shows the remaining values. The tooltip and details panel explain why the meter is hidden.
- The meter no longer treats the desktop as a full-screen app after Show desktop.
- Added a compact layout that keeps both usage windows visible as new app buttons narrow the gap between Weather and Start.
- Fixed the meter disappearing when Windows raises the taskbar during app switches. The meter restores its position above the taskbar without taking focus.
- Added public setup instructions and a preview rendered with sample values.

## 2026-11-26

- Added a Windows 11 taskbar overlay for five-hour and weekly allowance, with DPI-aware positioning between Weather and Start and a notification-area details panel.
- Added a background Codex allowance check through the installed client and an opt-in Claude Code statusline feed.
- Added manual Claude snapshots from the Usage page, per-window source selection, and reset and stale states.
- Added an inbox .NET Framework build script, launcher, and setup instructions.
