# Codex Multiplet

A small Windows 11 panel for finding Codex CLI tabs across virtual desktops. See which sessions need input and jump back to the Terminal tab, with the rest of its desktop around it. Works with existing Windows Terminal windows, including WSL sessions.

| Desktop | Session # | Codex session name | State |
| --- | ---: | --- | --- |
| Lab | 1 | Compare spectra | Running |
| Lab | 2 | Check the fit | Needs input |
| Notes | 1 | Draft a summary | Ready |

## Run

Use the Windows x64 ZIP from Releases. Compare its SHA-256 with the accompanying checksum using `Get-FileHash .\CodexMultiplet-win-x64.zip` in PowerShell. Extract the entire ZIP to its own folder, then launch `CodexMultiplet.exe`. The .NET runtime and desktop helper are included. This is an unsigned community tool. Follow your organization's software policy.

* Click a **desktop** to switch to it. Click a **session number** to switch, restore the Terminal window and select that tab. Press Enter on either link to use the keyboard.
* **Ctrl+Alt+Page Down** jumps to the next session needing input. **Ctrl+Alt+Page Up** goes back. Both work while Multiplet is running, including when it is in the background. The panel reports shortcut conflicts.
* The panel scans every two seconds. **Refresh** requests a scan. New tabs, closed tabs, tab reordering and moves are picked up automatically. Numbers are local to each desktop. Moving to a new window or desktop can assign a new number. An idle tab with a default title moved into another window needs fresh activity or **Include unverified titles**.
* **Always on top** controls floating above other apps. If automatic pinning fails, use Win+Tab and choose **Show this window on all desktops** on Multiplet's preview.

## Session detection

Windows Terminal must allow application titles. Remove custom tab titles and set `suppressApplicationTitle` to `false` in the Terminal profile. Each tab exposes one title. Separate panes in a split tab cannot be tracked individually.

For reliable recognition of idle, unnamed and renamed sessions, add this key to the existing `[tui]` section of the Codex config (usually `~/.codex/config.toml` in the environment running Codex), or create the section if absent. Start new Codex sessions to apply it.

```toml
[tui]
terminal_title = ["app-name", "status", "activity", "session-id", "thread-name"]
```

The default CLI title also works for named sessions. Multiplet recognizes a spinner or action prompt with a name and folder, and keeps tracking that caption when it becomes idle. A plain `name | folder` could be any application. **Include unverified titles** shows idle candidates that lack activity evidence. A new session displaying only a project name needs a thread name (use `/rename`) or the ID format above.

* **Running** includes thinking and waiting for commands. **Needs input** follows the CLI action prompt. **Ready** indicates idle. **Unknown** indicates a recognized ID with an unfamiliar state.
* The CLI may shorten names, directories or IDs. If two tabs in one window have the same identity, the session jump and attention shortcuts skip them. Use distinct names for default captions or enable session IDs. Two copies of the same ID in one window cannot be distinguished.
* Multiplet checks the current window and matching tab again before selection. Titles alone cannot prove that the CLI is running. A stale caption can survive a crash. Check the terminal before acting.
* If Terminal accessibility is unavailable, keep both apps at the same privilege level and refresh. Desktop integration depends on the Windows build and the included VirtualDesktopAccessor version.

## Privacy

Discovery reads Windows Terminal tab titles and window and desktop metadata locally. Multiplet does not inspect conversation transcripts, send keystrokes to terminals, install Codex hooks, change your configuration or contact a service. Titles and desktop names may contain private information. Check them before sharing screenshots.

## Development

With the .NET 10 SDK on Linux or WSL, run from the repository root

```bash
dotnet run --project tests/CodexMultiplet.Tests.csproj
./publish.sh
```

The test executable exercises title formats, recognition, tab identity, moves, numbering and attention cycling. Windows accessibility, focus and desktop switching require an interactive Windows 11 machine. Test two named tabs and an ordinary shell in a single window, another window on a different desktop, a minimized window, identical captions, reordering, tab moves, and both global shortcuts. Confirm the exact selected tab and foreground window after each jump.

The release build downloads the pinned [VirtualDesktopAccessor](https://github.com/Ciantic/VirtualDesktopAccessor) binary and its license. The helper uses Windows desktop interfaces that may change. See [LICENSE](LICENSE) for Multiplet's MIT license. Codex Multiplet is an independent project and is unaffiliated with OpenAI.

For a live smoke test, close any existing Multiplet instance and run the following from Windows PowerShell. This opens a disposable three-tab Terminal window with synthetic titles, exercises the packaged app and checks the foreground tab. Only in an isolated Windows session with no other Codex work, add `-IsolatedShortcuts` to exercise both shortcut message handlers. Those global shortcuts could otherwise focus a real session. This tests message handling without pressing physical keys.

```powershell
.\tests\windows-smoke.ps1 -Executable .\dist\win-x64\CodexMultiplet.exe
```

## Releases

The build script uses Bash, curl, sha256sum and Python 3. It writes the extracted package under `dist/win-x64` and the ZIP and checksum under `dist`. GitHub Actions runs tests and builds the same package on pull requests and pushes to main. Pushing a release tag in the form `v1.2.3` also creates a GitHub Release with the verified ZIP and checksum.

Rebuild into a clean destination if the script reports an unexpected file. It leaves the existing file in place. A release retry compares both published files with the current build. Resolve any draft or mismatched assets manually before proceeding. The workflow never replaces published files.
