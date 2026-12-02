"""Build the standalone Windows player or run its headless scene smoke."""

import argparse
from pathlib import Path
import shutil
import subprocess


ROOT = Path(__file__).resolve().parents[1]


def run(command, log, timeout):
    flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
    try:
        result = subprocess.run(command, creationflags=flags, timeout=timeout, check=False)
    except subprocess.TimeoutExpired:
        raise SystemExit(f"Timed out after {timeout} seconds. See {log}.") from None
    except OSError as error:
        raise SystemExit(f"Could not start {command[0]}: {error}") from None
    if result.returncode:
        raise SystemExit(f"Process exited with code {result.returncode}. See {log}.")


def build(args):
    unity = args.unity.resolve(strict=True)
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    stage = out / "project"
    for folder in ("Assets", "Packages", "ProjectSettings"):
        shutil.copytree(ROOT / folder, stage / folder)
    player = out / "player" / "Vale Wardens.exe"
    log = out / "unity-build.log"
    run([str(unity), "-batchmode", "-quit", "-projectPath", str(stage),
         "-buildTarget", "Win64", "-executeMethod", "ValeWardens.ValeBuild.Windows",
         "-valeOutput", str(player), "-logFile", str(log), "-job-worker-count", "3"], log, 600)
    if not player.is_file():
        raise SystemExit(f"Unity returned without producing {player}. See {log}.")
    print(player)


def smoke(args):
    player = args.player.resolve(strict=True)
    log = args.log.resolve()
    log.parent.mkdir(parents=True, exist_ok=True)
    if log.exists():
        raise SystemExit(f"Choose a fresh smoke log path: {log}")
    run([str(player), "-batchmode", "-nographics", "-valeSmoke", "-logFile", str(log)], log, 60)
    lines = log.read_text(encoding="utf-8", errors="replace").splitlines() if log.exists() else []
    receipts = [line for line in lines if line.startswith("VALE_SMOKE ")]
    if len(receipts) != 8 or not receipts[-1].startswith("VALE_SMOKE PASS"):
        raise SystemExit(f"The player did not report the seven expected outcomes. See {log}.")
    print("\n".join(receipts))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(required=True)
    build_command = commands.add_parser("build", help="Build from an isolated copy of the Unity sources.")
    build_command.add_argument("--unity", type=Path, required=True)
    build_command.add_argument("--out", type=Path, required=True, help="A new build output directory.")
    build_command.set_defaults(action=build)
    smoke_command = commands.add_parser("smoke", help="Start the built scene and settle seven outcomes.")
    smoke_command.add_argument("--player", type=Path, required=True)
    smoke_command.add_argument("--log", type=Path, required=True, help="A new smoke log file.")
    smoke_command.set_defaults(action=smoke)
    args = parser.parse_args()
    args.action(args)


if __name__ == "__main__":
    main()
