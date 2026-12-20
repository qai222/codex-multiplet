#!/usr/bin/env python3
"""Check the installed Linux Codex CLI's real OSC titles against Multiplet."""

import contextlib
import errno
import fcntl
import json
import os
from pathlib import Path
import pty
import re
import select
import signal
import struct
import subprocess
import tempfile
import termios
import time


ROOT = Path(__file__).resolve().parent.parent
NAME = "Multiplet smoke"
OSC_TITLE = re.compile(rb"\x1b\][02];([^\x1b\x07]*)(?:\x07|\x1b\\)")


def observe(terminal, output, seconds, until=None):
    deadline = time.monotonic() + seconds
    while (remaining := deadline - time.monotonic()) > 0:
        if not select.select([terminal], [], [], remaining)[0]:
            break
        try:
            chunk = os.read(terminal, 65536)
        except OSError as error:
            if error.errno == errno.EIO:  # PTY closed by the child
                break
            raise
        if not chunk:
            break
        # Respond to the TUI's cursor-position query.
        if b"\x1b[6n" in output[-3:] + chunk:
            os.write(terminal, b"\x1b[1;1R")
        output.extend(chunk)
        titles = OSC_TITLE.findall(output)
        if until and until(titles):
            break
    return [title.decode("utf-8") for title in OSC_TITLE.findall(output)]


def check_title(title, name, state, mode):
    print(f"{mode} {state}: {title!r}", flush=True)
    subprocess.run(
        ["dotnet", "run", "--project", "tests", "-c", "Release", "--no-build",
         "--", "--check-title", title, name, state, mode],
        cwd=ROOT, check=True, timeout=30,
    )


def probe(mode, layout=None):
    with tempfile.TemporaryDirectory(prefix="multiplet-codex-") as directory:
        home = Path(directory)
        codex_home = home / "codex"
        project = home / "smoke-project"
        codex_home.mkdir()
        project.mkdir()
        config = f'''
model = "gpt-5.4"
model_provider = "local_test"
approval_policy = "never"
sandbox_mode = "read-only"
check_for_update_on_startup = false
web_search = "disabled"

[model_providers.local_test]
name = "Compatibility test"
base_url = "http://127.0.0.1:9/v1"
env_key = "SMOKE_TEST_KEY"
wire_api = "responses"
requires_openai_auth = false

[projects."{project}"]
trust_level = "trusted"
'''
        if layout:
            config += f'''
[tui]
terminal_title = {json.dumps(layout)}
'''
        (codex_home / "config.toml").write_text(config, encoding="utf-8")
        # No inherited Codex credentials, account, plugins or application config.
        environment = {
            "HOME": directory,
            "CODEX_HOME": str(codex_home),
            "PATH": os.environ["PATH"],
            "TERM": "xterm-256color",
            "LANG": "C.UTF-8",
            "SMOKE_TEST_KEY": "dummy",
        }
        child, terminal = pty.fork()
        if child == 0:
            os.chdir(project)
            os.execvpe("codex", ["codex", "--no-daemon"], environment)

        output = bytearray()
        try:
            fcntl.ioctl(terminal, termios.TIOCSWINSZ, struct.pack("HHHH", 40, 120, 0, 0))
            # Let the title initialize and session startup settle.
            titles = observe(terminal, output, 30, bool)
            if not titles:
                raise RuntimeError("Codex did not emit an OSC title at startup")
            titles = observe(terminal, output, 3)
            if mode == "id":
                check_title(titles[-1], "Unnamed", "Ready", mode)
                starting = next((title for title in titles if "Starting" in title), None)
                if starting:
                    check_title(starting, "Unnamed", "Running", mode)
                else:
                    print("No transient Starting title observed.", flush=True)
            else:
                check_title(titles[-1], project.name, "Ready", "project")

            # /rename is a local operation and never submits a model prompt.
            os.write(terminal, f"/rename {NAME}".encode())
            time.sleep(0.25)
            os.write(terminal, b"\r")
            titles = observe(terminal, output, 30, lambda values: any(NAME.encode() in title for title in values))
            if not any(NAME in title for title in titles):
                raise RuntimeError("Codex did not emit a title after /rename")
            titles = observe(terminal, output, 1)
            check_title(titles[-1], NAME, "Ready", mode)
        except Exception:
            # repr escapes terminal controls and retains the observed title evidence.
            print(f"Observed {mode} titles: {OSC_TITLE.findall(output)!r}", flush=True)
            print(f"Terminal output tail: {output[-1500:]!r}", flush=True)
            raise
        finally:
            with contextlib.suppress(ProcessLookupError):
                os.killpg(child, signal.SIGKILL)
            os.close(terminal)
            os.waitpid(child, 0)


if __name__ == "__main__":
    subprocess.run(["codex", "--version"], check=True, timeout=30)
    subprocess.run(["dotnet", "build", "tests", "-c", "Release"], cwd=ROOT, check=True, timeout=120)
    probe("id", ["activity", "thread-name", "app-name", "status", "session-id"])
    probe("id", ["app-name", "status", "activity", "session-id", "thread-name"])
    probe("caption")
