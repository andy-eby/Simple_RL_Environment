"""
analyze_training.py
-------------------
Generates training-curve plots from two data sources:

1.  results/<run_id>/generation_stats.csv
                                                                         — Per-generation evolution data written
                                                                             by GenerationStatsLogger.cs
2.  results/<run_id>/               — TensorBoard event files written by
                                      mlagents-learn (optional, requires
                                      tensorboard to be installed)

Usage
-----
  # Plot only the CSV (no mlagents-learn run needed):
  python python/analyze_training.py

  # Also overlay the ML-Agents TensorBoard reward curve:
  python python/analyze_training.py --run-id chick_sim_01

Outputs
-------
  python/plots/<timestamp>/
      fitness_curves.png
      survival_rate.png
      food_and_mother.png
      reward_curve.png       (only if --run-id supplied)
"""

import argparse
import os
import sys
from datetime import datetime

import matplotlib
matplotlib.use("Agg")  # Headless rendering — no display required
import matplotlib.pyplot as plt
import matplotlib.gridspec as gridspec
import pandas as pd
import numpy as np

# ── Paths ────────────────────────────────────────────────────────────────────
SCRIPT_DIR  = os.path.dirname(os.path.abspath(__file__))
PROJECT_DIR = os.path.dirname(SCRIPT_DIR)
RESULTS_DIR = os.path.join(PROJECT_DIR, "results")


def load_csv(path: str) -> pd.DataFrame:
    if not os.path.exists(path):
        print(f"[ERROR] CSV not found: {path}")
        sys.exit(1)
    # Read CSV and defensively clean repeated header rows or non-numeric generation fields
    raw = pd.read_csv(path, dtype=str, keep_default_na=False)

    # Drop any accidental repeated header rows where 'generation' literal appears
    if 'generation' in raw.columns:
        # Ensure we have a 'generation' column as string then coerce to numeric
        raw_gen = pd.to_numeric(raw['generation'], errors='coerce')
        cleaned = raw.loc[~raw_gen.isna()].copy()
    else:
        cleaned = raw.copy()

    # Convert numeric fields where possible
    df = cleaned.copy()
    for col in df.columns:
        # Try to convert numeric columns to float where it makes sense
        if col != 'generation':
            df[col] = pd.to_numeric(df[col], errors='coerce')
    # Coerce generation to int and drop any rows that failed parsing
    df['generation'] = pd.to_numeric(df['generation'], errors='coerce')
    df = df.dropna(subset=['generation'])
    df['generation'] = df['generation'].astype(int)

    # Merge duplicate generation entries (occurs when running multiple --num-envs processes)
    def merge_duplicate_generations(df_in: pd.DataFrame) -> pd.DataFrame:
        # If generations are unique, nothing to do
        dup_counts = df_in['generation'].value_counts()
        duplicates = dup_counts[dup_counts > 1]
        if duplicates.empty:
            return df_in.sort_values('generation').reset_index(drop=True)

        print(f"[INFO] Detected {duplicates.size} generation(s) with multiple environment entries — merging.")

        # Build aggregation mapping for numeric columns that exist
        numeric_cols = [c for c in df_in.columns if c != 'generation']
        agg_map = {}
        for c in numeric_cols:
            if c in ('population_size',):
                agg_map[c] = 'max'
            elif c in ('max_fitness',):
                agg_map[c] = 'max'
            elif c in ('min_fitness',):
                agg_map[c] = 'min'
            else:
                agg_map[c] = 'mean'

        grouped = df_in.groupby('generation', as_index=False).agg(agg_map)
        return grouped.sort_values('generation').reset_index(drop=True)

    df = merge_duplicate_generations(df)
    print(f"Loaded {len(df)} unique generations from {path}")
    return df


def resolve_csv_path(run_id: str | None, csv_override: str | None) -> str:
    if csv_override:
        return csv_override
    if run_id:
        return os.path.join(RESULTS_DIR, run_id, "generation_stats.csv")
    return os.path.join(RESULTS_DIR, "generation_stats.csv")


def make_output_dir() -> str:
    ts = datetime.now().strftime("%Y%m%d_%H%M%S")
    out = os.path.join(SCRIPT_DIR, "plots", ts)
    os.makedirs(out, exist_ok=True)
    return out


# ── Plot helpers ──────────────────────────────────────────────────────────────

def plot_fitness_curves(df: pd.DataFrame, out_dir: str):
    fig, ax = plt.subplots(figsize=(10, 5))
    gens = df["generation"]
    ax.plot(gens, df["mean_fitness"], label="Mean Fitness", color="steelblue", lw=2)
    ax.fill_between(gens, df["min_fitness"], df["max_fitness"],
                    color="steelblue", alpha=0.2, label="Min–Max range")
    ax.plot(gens, df["max_fitness"], "--", color="green", lw=1, label="Max Fitness")
    ax.plot(gens, df["min_fitness"], "--", color="tomato", lw=1, label="Min Fitness")
    ax.set_xlabel("Generation")
    ax.set_ylabel("Fitness")
    ax.set_title("Fitness per Generation")
    ax.legend()
    ax.grid(True, alpha=0.3)
    fig.tight_layout()
    path = os.path.join(out_dir, "fitness_curves.png")
    fig.savefig(path, dpi=150)
    plt.close(fig)
    print(f"  Saved: {path}")


def plot_survival_rate(df: pd.DataFrame, out_dir: str):
    fig, axes = plt.subplots(1, 2, figsize=(12, 5))

    # Survival rate
    ax = axes[0]
    ax.plot(df["generation"], df["survival_rate"] * 100, color="mediumseagreen", lw=2)
    ax.set_xlabel("Generation")
    ax.set_ylabel("Survival Rate (%)")
    ax.set_title("Survival Rate per Generation")
    ax.set_ylim(0, 105)
    ax.grid(True, alpha=0.3)

    # Mean episode reward
    ax = axes[1]
    ax.plot(df["generation"], df["mean_episode_reward"], color="darkorchid", lw=2)
    ax.set_xlabel("Generation")
    ax.set_ylabel("Mean Episode Reward")
    ax.set_title("Mean Episode Reward per Generation")
    ax.grid(True, alpha=0.3)

    fig.tight_layout()
    path = os.path.join(out_dir, "survival_rate.png")
    fig.savefig(path, dpi=150)
    plt.close(fig)
    print(f"  Saved: {path}")


def plot_observations(df: pd.DataFrame, out_dir: str):
    """Plot mean observation statistics per generation.
    Shows mean mother distance and mean predator distance (world units).
    """
    fig, ax = plt.subplots(figsize=(10, 5))
    gens = df["generation"]
    if "mean_mother_distance" in df.columns:
        ax.plot(gens, df["mean_mother_distance"], label="Mean Mother Dist", color="cornflowerblue", lw=2)
    if "mean_predator_distance" in df.columns:
        ax.plot(gens, df["mean_predator_distance"], label="Mean Predator Dist", color="tomato", lw=2)
    ax.set_xlabel("Generation")
    ax.set_ylabel("Distance (world units)")
    ax.set_title("Mean Observation Distances per Generation")
    ax.legend()
    ax.grid(True, alpha=0.3)
    fig.tight_layout()
    path = os.path.join(out_dir, "observation_distances.png")
    fig.savefig(path, dpi=150)
    plt.close(fig)
    print(f"  Saved: {path}")


def plot_foraging_and_social(df: pd.DataFrame, out_dir: str):
    fig, axes = plt.subplots(1, 2, figsize=(12, 5))

    ax = axes[0]
    ax.plot(df["generation"], df["mean_food_collected"], color="goldenrod", lw=2)
    ax.set_xlabel("Generation")
    ax.set_ylabel("Mean Food Pellets Collected")
    ax.set_title("Foraging Efficiency per Generation")
    ax.grid(True, alpha=0.3)

    ax = axes[1]
    ax.plot(df["generation"], df["mean_time_near_mother"],
            color="cornflowerblue", lw=2, label="Time Near Mother")
    ax.plot(df["generation"], df["mean_time_alone_in_alarm"],
            color="tomato", lw=2, label="Time Alone During Alarm")
    ax.set_xlabel("Generation")
    ax.set_ylabel("Timesteps")
    ax.set_title("Imprinting & Alarm Response")
    ax.legend()
    ax.grid(True, alpha=0.3)

    fig.tight_layout()
    path = os.path.join(out_dir, "food_and_mother.png")
    fig.savefig(path, dpi=150)
    plt.close(fig)
    print(f"  Saved: {path}")


def plot_tensorboard_reward(run_id: str, out_dir: str):
    """Parse TensorBoard event files and plot the cumulative reward curve."""
    try:
        from tensorboard.backend.event_processing.event_accumulator import EventAccumulator
    except ImportError:
        print("[WARN] tensorboard not installed — skipping TensorBoard reward plot.")
        print("       Run: pip install tensorboard")
        return

    run_path = os.path.join(RESULTS_DIR, run_id, "ChickAgent")
    if not os.path.exists(run_path):
        print(f"[WARN] TensorBoard run not found at: {run_path}")
        return

    ea = EventAccumulator(run_path)
    ea.Reload()

    tags = ea.Tags().get("scalars", [])
    # Accept either underscore style 'cumulative_reward' or spaced 'Cumulative Reward'
    reward_tag = next(
        (t for t in tags if ("cumulative_reward" in t.lower()) or ("cumulative" in t.lower() and "reward" in t.lower())),
        None
    )
    if reward_tag is None:
        print(f"[WARN] No cumulative_reward tag found in {run_path}. Available: {tags}")
        return

    events = ea.Scalars(reward_tag)
    steps = [e.step for e in events]
    values = [e.value for e in events]

    fig, ax = plt.subplots(figsize=(10, 5))
    ax.plot(steps, values, color="steelblue", lw=1.5)
    # Rolling mean for clarity
    window = max(1, len(values) // 50)
    rolling = pd.Series(values).rolling(window, min_periods=1).mean()
    ax.plot(steps, rolling, color="tomato", lw=2, label=f"Rolling mean ({window}pts)")
    ax.set_xlabel("Environment Steps")
    ax.set_ylabel("Mean Cumulative Reward")
    ax.set_title(f"ML-Agents Training Curve — {run_id}")
    ax.legend()
    ax.grid(True, alpha=0.3)
    fig.tight_layout()
    path = os.path.join(out_dir, "reward_curve.png")
    fig.savefig(path, dpi=150)
    plt.close(fig)
    print(f"  Saved: {path}")


# ── Entrypoint ────────────────────────────────────────────────────────────────

def main():
    parser = argparse.ArgumentParser(description="Plot chick simulation training curves.")
    parser.add_argument(
        "--csv", default="",
        help="Optional explicit path to the generation_stats.csv file."
    )
    parser.add_argument(
        "--run-id", default=None,
        help="ML-Agents run ID (folder name under results/) for TensorBoard data."
    )
    args = parser.parse_args()

    csv_path = resolve_csv_path(args.run_id, args.csv)
    df = load_csv(csv_path)
    out_dir = make_output_dir()
    print(f"\nSaving plots to: {out_dir}\n")

    plot_fitness_curves(df, out_dir)
    plot_survival_rate(df, out_dir)
    plot_observations(df, out_dir)
    plot_foraging_and_social(df, out_dir)

    if args.run_id:
        plot_tensorboard_reward(args.run_id, out_dir)

    print("\nDone.")


if __name__ == "__main__":
    main()
