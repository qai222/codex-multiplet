# Codex Multiplet

Find the Codex CLI tab that needs you, even when it's on another Windows virtual desktop. Click a session to switch desktops, restore Windows Terminal and select the right tab.

[**Download for Windows x64**](https://github.com/qai222/codex-multiplet/releases/latest) · [Report a bug](https://github.com/qai222/codex-multiplet/issues/new?template=bug_report.md) · [Build from source](docs/development.md)

<p>
  <img src="docs/light.png" width="380" align="top" alt="Light theme showing six sessions across four desktops, with one waiting for input">
  <img src="docs/dark.png" width="380" align="top" alt="Dark theme with optional desktop, number, session and state headers">
</p>

## Get started

You'll need **Windows 11 x64**, **Windows Terminal** and **Codex CLI** running locally in Windows or WSL. Multiplet discovers existing tabs without project registration or changes to Codex. The .NET runtime is included.

1. Download `CodexMultiplet-win-x64.zip` and its `.sha256` file from [Releases](https://github.com/qai222/codex-multiplet/releases/latest). In PowerShell, compare the output of `Get-FileHash .\CodexMultiplet-win-x64.zip` with the checksum.
2. Extract the entire ZIP into its own folder and run `CodexMultiplet.exe`. Keep the files together. This is an unsigned community build. Follow your organization's software policy.
3. Look for the highlighted **Input** row. Select the session to jump to it, or click the desktop name to switch desktops only.

## Navigate

* Click the **number, name or state** to jump to a session. Press **Enter** on a focused cell for the same action as a click.
* **Ctrl+Alt+Page Down** jumps to the next session needing input. **Ctrl+Alt+Page Up** goes back. Both work while Multiplet is running, including when it is in the background. The panel reports shortcut conflicts.
* The panel scans every two seconds. **… → Refresh** requests a scan. New tabs, closed tabs, tab reordering and moves are picked up automatically. Visible sessions are numbered from #1 on each desktop. Numbers adjust as tabs close, move or are filtered.
* The panel fits up to ten rows, then scrolls. Drag the title bar to move it. Open **…** to show column headers or choose **System**, **Light** or **Dark**. Multiplet remembers these two preferences for your Windows account.
* Use the pin for **Always on top**. Minimize hides the panel while tracking continues. Restore it from the taskbar to bring it back with the same pin setting.

## Session detection

Windows Terminal must allow application titles. Remove custom tab titles and set `suppressApplicationTitle` to `false` in the Terminal profile. Each tab exposes one title. Separate panes in a split tab cannot be tracked individually.

**No Codex setup is required.** For an idle `name | project` tab, Multiplet checks the console title and Terminal window of a local Codex process. In WSL it also checks that Codex is in the foreground on that terminal. A matching unnamed session appears under its project name.

**Ready\*** means a tab looks idle but its identity is uncertain. Choose **… → Hide unconfirmed tabs** to hide those matches. The star clears when Multiplet finds a matching process, sees Codex activity or sees an action prompt. A bare idle project title requires a current process match. If a process check temporarily fails, a previously matched tab can still show activity or an input prompt.

WSL matching is best effort. Multiplet pairs a Windows WSL host with a Linux relay by their launch times, then checks the foreground process group, including a direct Codex child of the Node.js launcher. It skips close or conflicting launches. Identical titles in a single window, unsupported WSL layouts, remote shells and terminal multiplexers can also prevent a match.

<details>
<summary>Optional setup for tabs that are hard to distinguish</summary>


For tabs that are hard to distinguish, Codex can include its state and session ID directly in the title. This layout keeps the session name first. Set `terminal_title` under the existing `[tui]` section in `~/.codex/config.toml` where Codex runs (inside WSL for a WSL tab). Create the section only if missing.

```toml
[tui]
terminal_title = ["activity", "thread-name", "app-name", "status", "session-id"]
```

The setting applies when you start Codex or resume a thread in a new CLI process. Open tabs can keep their previous format. The older `["app-name", "status", "activity", "session-id", "thread-name"]` order still works.

</details>

### Reading the table

* **Running** includes thinking and waiting for commands. **Input** follows the CLI action prompt. **Ready** indicates idle. **Unknown** indicates a recognized ID with an unfamiliar state.
* The CLI may shorten names, directories or IDs. For identical titles or IDs in one window, **(tab 3)** means the third Terminal tab, counting ordinary tabs too. Multiplet uses the Windows accessibility runtime ID for each jump. It skips ambiguous matches when Windows cannot distinguish the tabs.
* Multiplet checks the current window and matching tab again before selection. Titles alone cannot prove that the CLI is running. A stale caption can survive a crash. Check the terminal before acting.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| A session is missing | Turn off **… → Hide unconfirmed tabs**. Check that Terminal allows application titles and both apps run at the same privilege level. Choose **… → Refresh**. |
| An idle tab shows **Ready\*** | Multiplet sees a possible match. When Codex becomes active, check whether the star clears. See the optional title setup above if it persists. |
| The panel stays on one desktop | Press **Win+Tab**, right-click Multiplet and choose **Show this window on all desktops**. The title bar pin controls stacking order separately. |
| A shortcut is unavailable | Check other apps for a conflicting shortcut. Click the highlighted row directly. |
| Windows blocks startup | Verify the download and your device's software policy. On a managed machine, ask IT to review the unsigned build. |
| Desktop integration fails | Extract the whole ZIP again. Check that `VirtualDesktopAccessor.dll` is beside the executable. Include your Windows build in a bug report if it still fails. |

## Privacy

Discovery reads tab and console titles, window and desktop metadata and process information locally. Multiplet briefly attaches to matching consoles to read their title and owner. For WSL it lists running distributions and reads relay timestamps and process metadata under `/run/WSL` and `/proc` through the local WSL file share. Multiplet does not inspect conversation transcripts, send keystrokes to terminals, install Codex hooks or change your Codex configuration. Theme and header preferences are stored under `HKEY_CURRENT_USER\Software\CodexMultiplet`. Tagged builds contact GitHub for updates without sending tab or desktop information. Titles and desktop names may contain private information. Check them before sharing screenshots.

## Updates

Tagged builds check their original GitHub repository at startup and daily. **… → Install vX.Y.Z** downloads that version, checks the GitHub release asset's SHA-256 digest, then starts the new copy in a sibling folder called `CodexMultiplet-vX.Y.Z`. Keep the old copy for rollback. Open the new executable on future launches and update any pinned shortcuts. Existing folders are never overwritten. Local builds and pull-request artifacts have no update source.

The update checker does not use your GitHub credentials. For a private repository, download new releases manually while signed in.

## Project

Codex Multiplet is an independent community project, unaffiliated with OpenAI. It uses [VirtualDesktopAccessor](https://github.com/Ciantic/VirtualDesktopAccessor) for Windows desktop integration. See the [MIT license](LICENSE) and [development guide](docs/development.md).
