"""
train.py
--------
Launches ML-Agents training against the pre-built Unity environment executable.
The script resolves all paths relative to the project root so it works from
any working directory.

Usage
-----
  # Basic run (auto-increments run-id each time)
  python python/train.py

  # Named run
  python python/train.py --run-id chick_sim_01

  # Resume a previous run
  python python/train.py --run-id chick_sim_01 --resume

  # Run multiple parallel environment instances (faster data collection)
  python python/train.py --run-id chick_sim_02 --num-envs 4

  # Force-overwrite an existing run
  python python/train.py --run-id chick_sim_01 --force

  # Run in inference mode (no training, just watch the trained model)
  python python/train.py --run-id chick_sim_01 --inference

Any extra arguments not listed above are forwarded directly to mlagents-learn.

Requirements
------------
  pip install mlagents  (or: pip install -r python/requirements.txt)
"""

import argparse
import os
import subprocess
import sys
from datetime import datetime


# ── Path resolution ───────────────────────────────────────────────────────────

SCRIPT_DIR   = os.path.dirname(os.path.abspath(__file__))
PROJECT_ROOT = os.path.dirname(SCRIPT_DIR)

BUILD_EXE    = os.path.join(PROJECT_ROOT, "Builds", "Simple_RL_Environment.exe")
CONFIG_FILE  = os.path.join(PROJECT_ROOT, "config", "chick_sim_trainer.yaml")
RESULTS_DIR  = os.path.join(PROJECT_ROOT, "results")


def validate_paths():
    """Abort early with a clear message if required files are missing."""
    missing = []
    if not os.path.isfile(BUILD_EXE):
        missing.append(f"  Build not found : {BUILD_EXE}")
    if not os.path.isfile(CONFIG_FILE):
        missing.append(f"  Config not found: {CONFIG_FILE}")
    if missing:
        print("[ERROR] Required files are missing:\n" + "\n".join(missing))
        sys.exit(1)


def auto_run_id() -> str:
    """Generate a timestamped run-id if none was provided."""
    return "chick_sim_" + datetime.now().strftime("%Y%m%d_%H%M%S")


def find_mlagents_learn() -> str:
    """
    Locate the mlagents-learn executable.
    Priority:
      1. .venv/Scripts/ next to the project root (works even without activation)
      2. Alongside the current Python interpreter (inside an already-active venv)
      3. PATH fallback
    """
    search_dirs = []

    # 1. Project-local .venv (Windows Scripts / Unix bin)
    venv_scripts = os.path.join(PROJECT_ROOT, ".venv", "Scripts")
    venv_bin     = os.path.join(PROJECT_ROOT, ".venv", "bin")
    search_dirs.append(venv_scripts)
    search_dirs.append(venv_bin)

    # 2. Alongside whichever python is running this script
    search_dirs.append(os.path.dirname(sys.executable))

    for d in search_dirs:
        for name in ("mlagents-learn.exe", "mlagents-learn"):
            candidate = os.path.join(d, name)
            if os.path.isfile(candidate):
                return candidate

    # 3. Fall back: hope it's on PATH
    return "mlagents-learn"


def build_command(args: argparse.Namespace, extra: list[str]) -> list[str]:
    """Assemble the mlagents-learn command line."""
    run_id = args.run_id or auto_run_id()

    # Mirror the run id into the process environment so the Unity build can
    # place its CSV log under results/<run-id>/ alongside TensorBoard data.
    os.environ["CHICK_SIM_RUN_ID"] = run_id
    os.environ["CHICK_SIM_RESULTS_DIR"] = RESULTS_DIR

    cmd = [
        find_mlagents_learn(),
        CONFIG_FILE,
        f"--env={BUILD_EXE}",
        f"--run-id={run_id}",
        f"--results-dir={RESULTS_DIR}",
        # Use a fixed port so the Unity build and Python always agree
        "--base-port=5004",
        f"--width={args.width}",
        f"--height={args.height}",
    ]

    if args.num_envs > 1:
        cmd.append(f"--num-envs={args.num_envs}")

    if args.resume:
        cmd.append("--resume")

    if args.force:
        cmd.append("--force")

    if args.inference:
        cmd.append("--inference")

    # Forward any unknown / extra arguments verbatim
    cmd.extend(extra)

    return cmd, run_id


def main():
    parser = argparse.ArgumentParser(
        description="Launch chick simulation training with ML-Agents.",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog=__doc__,
        add_help=True,
    )
    parser.add_argument(
        "--run-id", default=None,
        help="Unique name for this training run. Auto-generated if omitted.",
    )
    parser.add_argument(
        "--num-envs", type=int, default=1, metavar="N",
        help="Number of parallel Unity environment instances to launch (default: 1).",
    )
    parser.add_argument(
        "--resume", action="store_true",
        help="Resume training from the last checkpoint of this run-id.",
    )
    parser.add_argument(
        "--force", action="store_true",
        help="Overwrite any existing results for this run-id.",
    )
    parser.add_argument(
        "--width", type=int, default=1280,
        help="Width of the Unity environment window in pixels (default: 1280).",
    )
    parser.add_argument(
        "--height", type=int, default=720,
        help="Height of the Unity environment window in pixels (default: 720).",
    )
    parser.add_argument(
        "--inference", action="store_true",
        help="Run in inference mode (no training, loads trained model).",
    )

    args, extra = parser.parse_known_args()

    validate_paths()

    cmd, run_id = build_command(args, extra)

    print("=" * 60)
    print(f"  Run ID   : {run_id}")
    print(f"  Config   : {CONFIG_FILE}")
    print(f"  Build    : {BUILD_EXE}")
    print(f"  Num Envs : {args.num_envs}")
    print(f"  Results  : {os.path.join(RESULTS_DIR, run_id)}")
    print("=" * 60)
    print("Command:\n  " + " ".join(cmd))
    print("=" * 60 + "\n")

    # Exec — replace this process with mlagents-learn so Ctrl+C propagates
    try:
        result = subprocess.run(cmd, cwd=PROJECT_ROOT)
        sys.exit(result.returncode)
    except FileNotFoundError:
        print("\n[ERROR] mlagents-learn not found.")
        print("        Install it with:  pip install mlagents")
        sys.exit(1)
    except KeyboardInterrupt:
        print("\nTraining interrupted.")
        sys.exit(0)


if __name__ == "__main__":
    main()
