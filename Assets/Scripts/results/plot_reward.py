"""Plot learning curves from an episode CSV log.

Usage: python3 plot_reward.py [--csv LOG.csv] [--out DIR] [-w WINDOW]
Plots go to a folder named after the CSV (e.g. episodes_20261207_001652/).
"""
import argparse
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import pandas as pd

HERE = Path(__file__).resolve().parent

p = argparse.ArgumentParser()
p.add_argument("--csv", default=HERE / "training_logs.csv", type=Path)
p.add_argument("--out", type=Path, help="output folder (default: next to this script, named after the CSV)")
p.add_argument("-w", "--window", type=int, default=200, help="rolling-average window (episodes)")
a = p.parse_args()
a.out = a.out or HERE / a.csv.stem
a.out.mkdir(parents=True, exist_ok=True)

df = pd.read_csv(a.csv)
# Older logs used other names for the same outcomes
df["reason"] = df["reason"].replace({"AGENT_HUNGER": "RL_HUNGER", "HUNGER": "RL_HUNGER",
                                     "PARTNER_HUNGER": "BT_HUNGER", "SCRIPTED_HUNGER": "BT_HUNGER"})
df["win"] = (df["reason"] == "WIN").astype(float)
df["ep_len"] = df["academy_step"].diff().fillna(df["academy_step"].iloc[0])
df.loc[df["ep_len"] <= 0, "ep_len"] = float("nan")  # step-counter resets
w = a.window
roll = lambda s: s.rolling(w, min_periods=1).mean()
x = df["episode"]


def decorate(ax, ylabel):
    ax.set_ylabel(ylabel)
    ax.grid(alpha=0.3)


def draw_reward(ax):
    ax.scatter(x, df["reward"], s=1, alpha=0.15, color="tab:blue", label="episode reward")
    ax.plot(x, roll(df["reward"]), color="tab:red", lw=1.8, label=f"rolling mean ({w})")
    ax.legend(loc="upper left")
    decorate(ax, "reward")


def draw_win(ax):
    ax.plot(x, roll(df["win"]) * 100, color="tab:green", lw=1.5)
    decorate(ax, f"win rate % (rolling {w})")


def draw_len(ax):
    ax.plot(x, roll(df["ep_len"]), color="tab:purple", lw=1.5)
    decorate(ax, f"episode length, steps (rolling {w})")


panels = {"reward": draw_reward, "win_rate": draw_win, "episode_length": draw_len}

for name, draw in panels.items():
    fig, ax = plt.subplots(figsize=(12, 5))
    draw(ax)
    ax.set_xlabel("episode")
    fig.tight_layout()
    fig.savefig(a.out / f"{name}.png", dpi=130)
    plt.close(fig)

fig, axes = plt.subplots(3, 1, figsize=(13, 11), sharex=True)
for ax, draw in zip(axes, panels.values()):
    draw(ax)
axes[-1].set_xlabel("episode")
fig.suptitle(f"PenguinSurvival training: {len(df)} episodes, "
             f"{int(df['win'].sum())} wins ({df['win'].mean() * 100:.1f}%)")
fig.tight_layout()
fig.savefig(a.out / "combined.png", dpi=130)
plt.close(fig)

# Episode outcomes (WIN, EGG_EATEN, EGG_FROZEN, RL_HUNGER, BT_HUNGER, PLAYER_HUNGER;
# older logs have EGG for both egg endings, the oldest only GAME OVER)
REASON_COLORS = {"WIN": "tab:green", "EGG_EATEN": "tab:orange", "EGG_FROZEN": "tab:blue",
                 "EGG": "tab:orange", "RL_HUNGER": "tab:red",
                 "BT_HUNGER": "tab:purple", "PLAYER_HUNGER": "tab:brown", "GAME OVER": "tab:gray", "OTHER": "black"}
# Logs with detailed reasons always list every game-over type, even ones that never happened
DETAILED = ["WIN", "EGG", "RL_HUNGER", "BT_HUNGER"] if "EGG" in set(df["reason"]) \
    else ["WIN", "EGG_EATEN", "EGG_FROZEN", "RL_HUNGER", "BT_HUNGER"]
detailed = "GAME OVER" not in set(df["reason"])
reasons = [r for r in REASON_COLORS if r in set(df["reason"]) or (detailed and r in DETAILED)]
reasons += sorted(set(df["reason"]) - set(reasons))
shares = pd.DataFrame({r: roll((df["reason"] == r).astype(float)) * 100 for r in reasons})
fig, ax = plt.subplots(figsize=(12, 5))
ax.stackplot(x, *(shares[r] for r in reasons), labels=reasons,
             colors=[REASON_COLORS.get(r, None) for r in reasons], alpha=0.85)
ax.set_ylim(0, 100)
ax.set_xlim(x.iloc[0], x.iloc[-1])
counts = df["reason"].value_counts()
ax.legend([f"{r} ({counts.get(r, 0)})" for r in reasons], loc="upper left")
decorate(ax, f"episode outcome % (rolling {w})")
ax.set_xlabel("episode")
fig.tight_layout()
fig.savefig(a.out / "outcomes.png", dpi=130)
plt.close(fig)

# Execution time (only for logs that have the timing columns)
saved = list(panels) + ["combined", "outcomes"]
has_time = "real_seconds" in df.columns and df["real_seconds"].notna().any()
if has_time:
    t = df[df["real_seconds"].notna()]
    hours = t["elapsed_seconds"] / 3600
    fig, axes = plt.subplots(3, 1, figsize=(13, 11), sharex=True)
    axes[0].plot(t["episode"], hours, color="tab:blue", lw=1.5)
    decorate(axes[0], "wall-clock time since start (h)")
    for r in reasons:
        m = t["reason"] == r
        axes[1].scatter(t["episode"][m], t["real_seconds"][m], s=1, alpha=0.25,
                        color=REASON_COLORS.get(r), label=r)
    axes[1].plot(t["episode"], t["real_seconds"].rolling(w, min_periods=1).mean(),
                 color="black", lw=1.5, label=f"rolling mean ({w})")
    axes[1].legend(loc="upper left", markerscale=8)
    decorate(axes[1], "real seconds per episode")
    eps_per_hour = 3600 / t["elapsed_seconds"].diff().rolling(w, min_periods=1).mean()
    axes[2].plot(t["episode"], eps_per_hour, color="tab:purple", lw=1.5)
    decorate(axes[2], f"episodes per hour (rolling {w})")
    axes[-1].set_xlabel("episode")
    total_h = t["elapsed_seconds"].iloc[-1] / 3600
    fig.suptitle(f"Execution time: {total_h:.2f} h for {len(t)} episodes "
                 f"({t['timestamp'].iloc[0]} to {t['timestamp'].iloc[-1]})")
    fig.tight_layout()
    fig.savefig(a.out / "execution_time.png", dpi=130)
    plt.close(fig)
    saved.append("execution_time")

last = df.tail(1000)
print(f"saved {', '.join(saved)} to {a.out}")
print("outcome counts:", {r: int(counts.get(r, 0)) for r in reasons})
if has_time:
    timed = df[df["real_seconds"].notna()]
    print(f"total training time: {timed['elapsed_seconds'].iloc[-1] / 3600:.2f} h")
    print(f"real time logged for {len(timed)} episodes: "
          f"{timed['real_seconds'].sum() / 3600:.2f} h inside episodes, "
          f"mean {timed['real_seconds'].mean():.1f} s/episode "
          f"(game time {timed['game_seconds'].mean():.1f} s/episode)")
print(f"last 1000 episodes: mean reward {last['reward'].mean():.3f}, "
      f"win rate {last['win'].mean() * 100:.1f}%")
