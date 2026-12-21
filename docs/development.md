# Developing Codex Multiplet

Use the exact .NET SDK listed in `global.json` in the repository root on Linux or WSL. Both GitHub workflows use this pin so a different preinstalled SDK cannot silently change the bundled Windows runtime. Run these commands from the repository root.

```bash
dotnet run --project tests/CodexMultiplet.Tests.csproj
./publish.sh
```

The test executable exercises title formats, recognition, tab identity, moves, numbering and attention cycling. Windows accessibility, process discovery, focus and desktop switching require an interactive Windows 11 machine. For a cold-start check, leave a default-title WSL Codex session idle and open a regular shell with the same caption in a separate window. Start Multiplet. Expect **Ready** for Codex and **Ready\*** for the shell. Check that an unnamed Codex tab disappears when the foreground process exits even if Terminal retains the project title. Test two named tabs and an ordinary shell in a single window, another window on a different desktop, a minimized window, identical captions, reordering, tab moves, and both global shortcuts. Confirm the exact selected tab and foreground window after each jump.

The release build downloads the pinned [VirtualDesktopAccessor](https://github.com/Ciantic/VirtualDesktopAccessor) binary and its license. The helper uses Windows desktop interfaces that may change. Codex Multiplet uses [MITNC-1.0](../LICENSE) starting with v0.2.0. [v0.1.0](https://github.com/qai222/codex-multiplet/blob/v0.1.0/LICENSE) remains under MIT. Bundled third-party components retain their own licenses.

For a live smoke test, close any existing Multiplet instance and run the following from Windows PowerShell. This opens a disposable four-tab Terminal window with two identical synthetic Codex tabs, exercises the packaged app and checks the foreground tab. Only in an isolated Windows session with no other Codex work, add `-IsolatedShortcuts` to exercise both shortcut message handlers. Those global shortcuts could otherwise focus a real session. This tests message handling without pressing physical keys.

```powershell
.\tests\windows-smoke.ps1 -Executable .\dist\win-x64\CodexMultiplet.exe
```

## Codex CLI compatibility

From Linux or WSL with Python 3.10+, .NET 10 and Codex CLI installed, run `python3 scripts/check_codex.py`. It starts the CLI in a disposable terminal, renames a test thread locally and passes real terminal titles to the same parser the app uses. The probe uses a temporary home and dummy local provider. It needs no account or model call.

GitHub Actions runs this check against the latest stable npm CLI daily at 08:23 UTC, on demand and before publishing a version tag. A failed check blocks publication. Inspect the captured titles in the Actions log, fix the parser and add a synthetic regression case. This check covers startup and idle titles. Action prompts and tab navigation have separate tests.

## Releases

The build script uses Bash, curl, sha256sum and Python 3. It writes the extracted package under `dist/win-x64` and the ZIP and checksum under `dist`. GitHub Actions runs tests and builds the same package on pull requests and pushes to main. A tag like `v1.2.3` embeds the repository and version. Once the build and CLI check pass, the release job publishes the ZIP and checksum.

Rebuild into a clean destination if the script reports an unexpected file. It leaves the existing file in place. A release retry compares both published files with the current build. Resolve any draft or mismatched assets manually before proceeding. The workflow never replaces published files.

Before tagging, check the Windows package from the main branch workflow. After tagging, verify the release ZIP and checksum, then smoke-test the extracted build. For a private repository, download the assets while signed in. The in-app checker uses anonymous GitHub requests and can only see public releases.
