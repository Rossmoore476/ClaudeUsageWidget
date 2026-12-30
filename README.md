# Claude usage widget

Shows your Claude session and weekly usage in the Windows 11 taskbar.

Unofficial. Not made by or connected with Anthropic.

## What you need

- Windows 11 24H2 or later
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0): `winget install Microsoft.DotNet.SDK.10`
- [Claude Code](https://claude.com/claude-code) (CLI, not desktop app), signed in with your Claude plan
## Install

Open `install.cmd`. It builds the app, copies it to `%LOCALAPPDATA%\Programs\ClaudeUsageWidget` and starts it. To update, change the code and open it again.

To try the look with sample numbers, run `install.cmd --demo` in a terminal.

`uninstall.cmd` removes everything.

## Use

- **Click** the widget for every limit and its reset time.
- **Right-click** for options, including refresh, compact size, terracotta bars, start with Windows, and quit.

The widget shows bars on a horizontal taskbar and rings on a vertical one. A vertical taskbar set to show button labels is wide enough for bars, so compact size is grayed out there. It shrinks when the taskbar is crowded. Bars turn amber at 80% and red at the limit, and gray when the numbers are more than 15 minutes old. Note: Tablet mode styles are still experimental, an option has been provided to disable the widget in tablet mode.


## How it works

Every 5 minutes it runs `claude -p /usage` and reads the percentages from the text. It never sees your password, login cookie or tokens; Claude Code CLI handles the sign-in.

[Deskband11Lib](https://github.com/airtaxi/Deskband11Lib) (MIT) puts the window inside the taskbar.

| File | What it does |
| --- | --- |
| `src/UsageParser.cs` | Reads the `/usage` text |
| `src/ClaudeCode.cs` | Finds and runs Claude Code |
| `src/UsageService.cs` | Refresh timing |
| `src/Usage.cs` | The limits, and how their names and reset times are worded |
| `src/UsageStrip.cs` | Draws the widget |
| `src/ThinRings.cs` | The two small rings on a thin tablet taskbar |
| `src/TrayIcon.cs` | The system tray icon |
| `src/FlyoutWindow.cs`, `src/MenuCard.cs` | The card that opens on click, and the right-click menu |
| `src/CardWindow.cs` | How both cards look, open and close |
| `src/Theme.cs` | Colors |
| `src/TaskbarWindow.cs` | The window inside the taskbar |
| `src/TaskbarWatcher.cs` | Follows the taskbar as it opens and closes in tablet mode |
| `src/App.cs` | Startup, restarts, and when the widget or the tray icon shows |
| `src/Settings.cs` | Settings, the log, and start with Windows |
| `src/Native.cs` | Windows calls: taskbar position, tablet mode detection, card placement |

## If something goes wrong

Settings and the log are in `%LOCALAPPDATA%\ClaudeUsageWidget`.

- **"Claude Code not found":** quit the widget, add the full path to `settings.json` as `"ClaudePath": "C:\\path\\to\\claude.exe"`, and start it again. The widget doesn't look inside WSL. Ensure the Claude Code CLI is installed logged in. The widget can't read usage from the desktop app.
- **Numbers stop updating after a Claude Code update:** the `/usage` text probably changed. Run `claude -p /usage` and compare it with `src/UsageParser.cs`.
- **The widget disappears after a Windows update:** check for a newer Deskband11Lib. Windows has no official way to add taskbar widgets, so updates can break this.
