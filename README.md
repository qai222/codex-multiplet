# Codex Multiplet

**See which Codex CLI session needs you, even on another Windows virtual desktop.**

You’re reviewing a pull request on *Main* while a database migration waits for approval on *Server*. Click the highlighted **Input** row in Multiplet. It switches desktops, restores Windows Terminal and selects the exact tab.

![Demo with fictional sessions. While you work on Main, a migration on Server needs input. Clicking its row opens the approval prompt. A second click returns to Main.](docs/jump.gif)

[**Download for Windows 11 x64**](https://github.com/qai222/codex-multiplet/releases/latest) · [User guide](docs/guide.md) · [Troubleshooting](docs/guide.md#troubleshooting) · [Report a bug](https://github.com/qai222/codex-multiplet/issues/new?template=bug_report.md)

Extract the entire ZIP and run `CodexMultiplet.exe`. The unsigned build includes the .NET runtime and finds existing Windows and WSL tabs without changing your Codex settings.

Pin the panel to keep it on top, or use **Ctrl+Alt+Page Down / Page Up** to cycle through sessions waiting for input.

[Privacy](docs/guide.md#privacy) · [Build from source](docs/development.md) · [MITNC-1.0 license](LICENSE) · Independent project, unaffiliated with OpenAI.
