# Usage Bar changelog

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
