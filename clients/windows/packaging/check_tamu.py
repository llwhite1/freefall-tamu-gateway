"""Exercise a freshly built Windows ZIP. No desktop access, credentials or inference."""

from __future__ import annotations

import os
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

MODELS = {"gemma": "google/gemma-4-31B-it", "ornith": "ornith-ai/Ornith-1.5-397B"}


def check_package(folder: Path) -> None:
    # Start from a clean environment even on a machine with an existing Freefall setup.
    env = {
        k: v
        for k, v in os.environ.items()
        if k.upper() in {"SYSTEMROOT", "WINDIR", "PATH", "TEMP", "TMP", "COMSPEC", "SYSTEMDRIVE", "PATHEXT"}
    }
    env.update(HOME=str(folder), USERPROFILE=str(folder))

    def run(*args: str | Path, expected_success: bool = True) -> str:
        result = subprocess.run(
            args,
            cwd=folder,
            env=env,
            stdin=subprocess.DEVNULL,
            capture_output=True,
            timeout=90,
            encoding="utf-8",
            errors="replace",
        )
        if (result.returncode == 0) != expected_success:
            raise RuntimeError(f"{Path(args[0]).name} exited {result.returncode}: {result.stderr[-1500:]}")
        return result.stdout

    run(folder / "Freefall-TAMU.exe", "--self-test")
    run(
        folder / "brain/python/python.exe",
        "-I",
        "-B",
        "-c",
        "import freefall.cli, freefall.providers.tamu, pywintypes, win32api, win32con, win32job, mcp.os.win32.utilities",
    )
    print("Windows launcher self-test and packaged imports passed", flush=True)
    client = folder / "bin/freefall-windows.exe"
    # A missing key or bad selector must fail before connecting. Never pass a task.
    env["FREEFALL_WINDOWS_TAMU_MODEL"] = "gemma"
    run(client, expected_success=False)
    env.update(TAMU_API_KEY="local-smoke-fixture", FREEFALL_WINDOWS_TAMU_MODEL="unknown")
    run(client, expected_success=False)
    env.update(FREEFALL_PROVIDER="openai:unused", FREEFALL_STT="openai:unused", FREEFALL_DECIDER="openai:unused")
    for choice, model in MODELS.items():
        env["FREEFALL_WINDOWS_TAMU_MODEL"] = choice
        output = run(client)
        for required in (
            "brain verified:",
            f"Verified planner: tamu:{model}",
            "gateway.api.tamu.ai",
            "connected, no screen sent",
        ):
            if required not in output:
                raise RuntimeError(f"Missing {required!r} for {choice}: {output[:1000]}")
        print(f"Verified bundled brain with {choice} ({model}), without capture or inference", flush=True)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="Freefall check ") as directory:
        with zipfile.ZipFile(sys.argv[1]) as archive:
            archive.extractall(directory)
        check_package(Path(directory))
