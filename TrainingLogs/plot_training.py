"""Concatenate consecutive training-run CSVs and plot learning curves.

Usage: python3 plot_training.py run1.csv run2.csv [...] [-o out.png] [-w WINDOW]
Files are concatenated in the given order; episode numbers and academy steps
of each later file are offset so they continue from the previous one.
"""
import argparse
import pandas as pd
import matplotlib.pyplot as plt

p = argparse.ArgumentParser()
p.add_argument("csvs", nargs="+")
p.add_argument("-o", "--out", default="training_combined.png")
p.add_argument("-w", "--window", type=int, default=200)
a = p.parse_args()

parts, ep_off, step_off, boundaries = [], 0, 0, []
for path in a.csvs:
    d = pd.read_csv(path)
    d["episode"] += ep_off
    d["academy_step"] += step_off
    d["run"] = path
    parts.append(d)
    ep_off = d["episode"].iloc[-1]
    step_off = d["academy_step"].iloc[-1]
    boundaries.append(ep_off)
df = pd.concat(parts, ignore_index=True)

df["ep_len"] = df["academy_step"].diff().fillna(df["academy_step"].iloc[0])
# Length of the first episode of each later run is unknown (step counter reset); blank it.
for b in boundaries[:-1]:
    df.loc[df["episode"] == b + 1, "ep_len"] = float("nan")
df["win"] = (df["reason"] == "WIN").astype(float)
w = a.window
roll = lambda s: s.rolling(w, min_periods=1).mean()

fig, ax = plt.subplots(3, 1, figsize=(13, 11), sharex=True)
ax[0].scatter(df["episode"], df["reward"], s=1, alpha=0.15, color="tab:blue", label="episode reward")
ax[0].plot(df["episode"], roll(df["reward"]), color="tab:red", lw=1.8, label=f"rolling mean ({w})")
ax[0].set_ylabel("reward"); ax[0].legend(loc="upper left")

ax[1].plot(df["episode"], roll(df["win"]) * 100, color="tab:green", lw=1.5)
ax[1].set_ylabel(f"win rate % (rolling {w})")

ax[2].plot(df["episode"], roll(df["ep_len"]), color="tab:purple", lw=1.5)
ax[2].set_ylabel(f"episode length, steps (rolling {w})")
ax[2].set_xlabel("episode (cumulative across runs)")

for axis in ax:
    axis.grid(alpha=0.3)
    for b in boundaries[:-1]:
        axis.axvline(b, color="gray", ls="--", lw=1)
ax[0].text(boundaries[0], ax[0].get_ylim()[1], " resumed run", va="top", color="gray")

fig.suptitle(f"PenguinSurvival training — {len(df)} episodes, "
             f"{int(df['win'].sum())} wins ({df['win'].mean()*100:.1f}%)")
fig.tight_layout()
fig.savefig(a.out, dpi=130)
print(f"saved {a.out}")
for path, d in zip(a.csvs, parts):
    last = d.tail(1000)
    print(f"{path}: {len(d)} eps, mean reward {d.reward.mean():.3f}, "
          f"last-1000 mean {last.reward.mean():.3f}, last-1000 win rate {(last.reason=='WIN').mean()*100:.1f}%")
