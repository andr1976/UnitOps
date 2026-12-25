"""Co-current model against the He/O2/Ar experiment of Shindo et al., J. Chem. Eng. Japan 18(6) (1985) 485-489.
Measured points: data/shindo_cocurrent_measured.csv (digitized). Model: data/shindo_cocurrent_model.csv, written from
the C# core (test CoCurrent_ReproducesShindo1985Experiment) and checked here against an independent RK4 integration."""
import csv, os
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
NAVY, RED, AMBER, SLATE, GREY = "#1F3A5F", "#C0392B", "#D68910", "#7F8C8D", "#34495E"
plt.rcParams.update({"font.family": "Arial", "font.size": 8, "mathtext.default": "regular", "axes.labelsize": 9,
    "xtick.labelsize": 8, "ytick.labelsize": 8, "legend.fontsize": 7, "lines.linewidth": 1.4, "axes.linewidth": .8})
HERE = os.path.dirname(os.path.abspath(__file__))
def load(n):
    rows = csv.DictReader(l for l in open(os.path.join(HERE, "data", n)) if not l.startswith("#"))
    return np.array([[float(v) if v else np.nan for v in r.values()] for r in rows])
meas, mod = load("shindo_cocurrent_measured.csv"), load("shindo_cocurrent_model.csv")
z = np.array([.397, .304, .299]); Q = np.array([28.5e-12, 10.1e-12, 9.20e-12])/1.4e-3; A = 151e-4; pp = 101e3
def rk4(F, ph, n=4000):
    r = F*z; h = A/n
    def f(r):
        v = F*z - r; x = r/r.sum()
        if v.sum() < 1e-14*F:                       # inlet: permeate is the local flux fraction
            y = x.copy()
            for _ in range(500): j = Q*(ph*x-pp*y); y = .5*y + .5*j/j.sum()
        else: y = v/v.sum()
        return -Q*(ph*x - pp*y)
    for _ in range(n):
        k1 = f(r); k2 = f(r+h/2*k1); k3 = f(r+h/2*k2); k4 = f(r+h*k3); r = r + h/6*(k1+2*k2+2*k3+k4)
    v = F*z-r; return np.r_[v.sum()/F, v/v.sum(), r/r.sum()]
worst = np.nanmax([np.abs(rk4(m[1]*1e-6, m[0]*1e3) - m[2:]) for m in mod])
print(f"core against independent RK4: max |dev| = {worst:.1e}"); assert worst < 5e-4
d = mod[:, 2:] - meas[:, 2:]
for n, s in (("stage cut", d[:, :1]), ("permeate", d[:, 1:4]), ("retentate", d[:, 4:])):
    print(n, np.isfinite(s).sum(), f"mean|d| {np.nanmean(abs(s)):.4f} max|d| {np.nanmax(abs(s)):.4f}")
fig, axs = plt.subplots(1, 2, figsize=(7.1, 2.9), sharey=True)
for ax, ph, t in zip(axs, (175, 216), ("a", "b")):
    m, c = meas[meas[:, 0] == ph], mod[mod[:, 0] == ph]
    ax.plot(m[:, 1], m[:, 2], "s", color=GREY, ms=4.5); ax.plot(c[:, 1], c[:, 2], "-", color=GREY)
    for i, col in enumerate((NAVY, RED, AMBER)):
        ax.plot(m[:, 1], m[:, 3+i], "o", color=col, ms=4.5); ax.plot(c[:, 1], c[:, 3+i], "-", color=col)
        ax.plot(m[:, 1], m[:, 6+i], "o", mfc="white", color=col, ms=4.5); ax.plot(c[:, 1], c[:, 6+i], "--", color=col)
    ax.set_xlabel(r"feed flow ($\mu$mol s$^{-1}$)"); ax.set_title(f"({t}) feed at {ph} kPa", fontsize=8); ax.grid(True, color=SLATE, alpha=.25, lw=.5)
axs[0].set_ylabel("mole fraction, stage cut")
from matplotlib.lines import Line2D as L
axs[1].legend(handles=[L([], [], color=c, marker="s", ls="", label=n) for c, n in ((NAVY, "He"), (RED, r"O$_2$"), (AMBER, "Ar"), (GREY, "stage cut"))]
    + [L([], [], color="k", marker="o", ls="-", label="permeate"), L([], [], color="k", marker="o", mfc="white", ls="--", label="retentate")],
    loc="center left", bbox_to_anchor=(1.01, .5), frameon=False)
fig.tight_layout(); fig.savefig(os.path.join(HERE, "val_shindo_cocurrent.png"), dpi=400); fig.savefig(os.path.join(HERE, "_p.png"), dpi=130)
