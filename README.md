# Codex Multiplet

A small Windows 11 panel for finding Codex CLI tabs across virtual desktops. See which sessions need input and jump back to the Terminal tab, with the rest of its desktop around it. Works with existing Windows Terminal windows, including WSL sessions.

| Desktop | # | Session | State |
| --- | ---: | --- | --- |
| Lab | 1 | Compare spectra | Running |
| Lab | 2 | Check the fit | Input |
| Notes | 1 | Draft a summary | Ready |

## Run

Use the Windows x64 ZIP from Releases. Compare its SHA-256 with the accompanying checksum using `Get-FileHash .\CodexMultiplet-win-x64.zip` in PowerShell. Extract the entire ZIP to its own folder, then launch `CodexMultiplet.exe`. The .NET runtime and desktop helper are included. This is an unsigned community tool. Follow your organization's software policy.

* Click a **desktop** to switch to it. Click a **number, session name or state** to switch, restore the Terminal window and select that tab. Press Enter on a focused cell to do the same.
* **Ctrl+Alt+Page Down** jumps to the next session needing input. **Ctrl+Alt+Page Up** goes back. Both work while Multiplet is running, including when it is in the background. The panel reports shortcut conflicts.
* The panel scans every two seconds. **… → Refresh** requests a scan. New tabs, closed tabs, tab reordering and moves are picked up automatically. Visible sessions are numbered from #1 on each desktop. Numbers adjust as tabs close, move or are filtered.
* The panel fits up to ten rows, then scrolls. Drag the title bar to move it. Open **…** to show column headers or choose **System**, **Light** or **Dark**. Multiplet remembers these two preferences for your Windows account.
* Click the pin for **Always on top**. If automatic pinning fails, use Win+Tab and choose **Show this window on all desktops** on Multiplet's preview.

## Session detection

Windows Terminal must allow application titles. Remove custom tab titles and set `suppressApplicationTitle` to `false` in the Terminal profile. Each tab exposes one title. Separate panes in a split tab cannot be tracked individually.

**No Codex setup is required.** For an idle `name | project` tab, Multiplet checks the console title and Terminal window of a local Codex process. In WSL it also checks that Codex is in the foreground on that terminal. A matching unnamed session appears under its project name.

**Ready\*** means a tab looks idle but its identity is uncertain. Choose **… → Hide unconfirmed tabs** to hide those matches. The star clears when Multiplet finds a matching process, sees Codex activity or sees an action prompt. A bare idle project title requires a current process match. If a process check temporarily fails, a previously matched tab can still show activity or an input prompt.

WSL matching is best effort. Multiplet pairs a Windows WSL host with a Linux relay by their launch times, then checks the foreground process group, including a direct Codex child of the Node.js launcher. It skips close or conflicting launches. Identical titles in a single window, unsupported WSL layouts, remote shells and terminal multiplexers can also prevent a match.

### Optional explicit session IDs

For tabs that are hard to distinguish, Codex can include its state and session ID directly in the title. This layout keeps the session name first. Set `terminal_title` under the existing `[tui]` section in `~/.codex/config.toml` where Codex runs (inside WSL for a WSL tab). Create the section only if missing.

```toml
[tui]
terminal_title = ["activity", "thread-name", "app-name", "status", "session-id"]
```

The setting applies when you start Codex or resume a thread in a new CLI process. Open tabs can keep their previous format. The older `["app-name", "status", "activity", "session-id", "thread-name"]` order still works.

### Reading the table

* **Running** includes thinking and waiting for commands. **Input** follows the CLI action prompt. **Ready** indicates idle. **Unknown** indicates a recognized ID with an unfamiliar state.
* The CLI may shorten names, directories or IDs. For identical titles or IDs in one window, **(tab 3)** means the third Terminal tab, counting ordinary tabs too. Multiplet uses the Windows accessibility runtime ID for each jump. It skips ambiguous matches when Windows cannot distinguish the tabs.
* Multiplet checks the current window and matching tab again before selection. Titles alone cannot prove that the CLI is running. A stale caption can survive a crash. Check the terminal before acting.
* If Terminal accessibility is unavailable, keep both apps at the same privilege level and refresh. Desktop integration depends on the Windows build and the included VirtualDesktopAccessor version.

## Privacy

Discovery reads tab and console titles, window and desktop metadata and process information locally. Multiplet briefly attaches to matching consoles to read their title and owner. For WSL it lists running distributions and reads relay timestamps and process metadata under `/run/WSL` and `/proc` through the local WSL file share. Multiplet does not inspect conversation transcripts, send keystrokes to terminals, install Codex hooks or change your Codex configuration. Tagged builds contact GitHub for updates without sending tab or desktop information. Titles and desktop names may contain private information. Check them before sharing screenshots.

## Development

With the .NET 10 SDK on Linux or WSL, run from the repository root

```bash
dotnet run --project tests/CodexMultiplet.Tests.csproj
./publish.sh
```

The test executable exercises title formats, recognition, tab identity, moves, numbering and attention cycling. Windows accessibility, process discovery, focus and desktop switching require an interactive Windows 11 machine. For a cold-start check, leave a default-title WSL Codex session idle and open a regular shell with the same caption in a separate window. Start Multiplet. Expect **Ready** for Codex and **Ready\*** for the shell. Check that an unnamed Codex tab disappears when the foreground process exits even if Terminal retains the project title. Test two named tabs and an ordinary shell in a single window, another window on a different desktop, a minimized window, identical captions, reordering, tab moves, and both global shortcuts. Confirm the exact selected tab and foreground window after each jump.

The release build downloads the pinned [VirtualDesktopAccessor](https://github.com/Ciantic/VirtualDesktopAccessor) binary and its license. The helper uses Windows desktop interfaces that may change. See [LICENSE](LICENSE) for Multiplet's MIT license. Codex Multiplet is an independent project and is unaffiliated with OpenAI.

For a live smoke test, close any existing Multiplet instance and run the following from Windows PowerShell. This opens a disposable four-tab Terminal window with two identical synthetic Codex tabs, exercises the packaged app and checks the foreground tab. Only in an isolated Windows session with no other Codex work, add `-IsolatedShortcuts` to exercise both shortcut message handlers. Those global shortcuts could otherwise focus a real session. This tests message handling without pressing physical keys.

```powershell
.\tests\windows-smoke.ps1 -Executable .\dist\win-x64\CodexMultiplet.exe
```

## Updates

Tagged builds check their original GitHub repository at startup and daily. **Install vX.Y.Z** downloads that version, checks the GitHub release asset's SHA-256 digest, then starts the new copy in a sibling folder called `CodexMultiplet-vX.Y.Z`. Keep the old copy for rollback. Open the new executable on future launches and update any pinned shortcuts. Existing folders are never overwritten. Local builds and pull-request artifacts have no update source.

## Codex CLI compatibility

From Linux or WSL with Python 3.10+, .NET 10 and Codex CLI installed, run `python3 scripts/check_codex.py`. It starts the CLI in a disposable terminal, renames a test thread locally and passes real terminal titles to the same parser the app uses. The probe uses a temporary home and dummy local provider. It needs no account or model call.

GitHub Actions runs this check against the latest stable npm CLI daily at 08:23 UTC, on demand and before publishing a version tag. A failed check blocks publication. Inspect the captured titles in the Actions log, fix the parser and add a synthetic regression case. This check covers startup and idle titles. Action prompts and tab navigation have separate tests.

## Releases

The build script uses Bash, curl, sha256sum and Python 3. It writes the extracted package under `dist/win-x64` and the ZIP and checksum under `dist`. GitHub Actions runs tests and builds the same package on pull requests and pushes to main. A tag like `v1.2.3` embeds the repository and version. Once the build and CLI check pass, the release job publishes the ZIP and checksum.

Rebuild into a clean destination if the script reports an unexpected file. It leaves the existing file in place. A release retry compares both published files with the current build. Resolve any draft or mismatched assets manually before proceeding. The workflow never replaces published files.
