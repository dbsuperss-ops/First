"""LMX2595 @ 18.825 GHz : final design numbers + charts.

Run:  python3 design.py   ->  build/results.json and build/*.svg
"""
import json
import os

import numpy as np

from pll_model import (closed_loop_noise, loop_metrics, mash_spurs, open_loop,
                       pll_noise, rms_jitter)

HERE = os.path.dirname(os.path.abspath(__file__))
BUILD = os.path.join(HERE, "build")
os.makedirs(BUILD, exist_ok=True)

# ----------------------------------------------------------------- design inputs
FOUT = 18.825e9
FVCO = FOUT / 2                     # VCO doubler
FOSC = 100e6
FPD = 200e6                         # OSC_2X doubler
N = FVCO / FPD                      # 47.0625 = 47 + 1/16
ICP = 15e-3                         # CPG = 7
# datasheet Table 7 (VCO2: 8600..9800 MHz, 61..121 MHz/V)
KVCO = (61 + (121 - 61) * (FVCO / 1e6 - 8600) / (9800 - 8600)) * 1e6

LF = dict(C1=1.5e-9, R2=62.0, C2=100e-9, R3=47.0, C3=1.5e-9)          # selected
LF_WIDE = dict(C1=0.39e-9, R2=82.0, C2=100e-9, R3=24.0, C3=1.5e-9)     # min-jitter alternative
LF_NARROW = dict(C1=2.7e-9, R2=43.0, C2=100e-9, R3=62.0, C3=1.5e-9)    # spur-optimised alternative
LF_EVM = dict(C1=0.39e-9, R2=68.0, C2=68e-9, R3=18.0, C3=1.8e-9)       # datasheet Fig.62 values

# Assumed 100 MHz reference phase noise (low-noise OCXO/XO class) - an ASSUMPTION
REF_F = [1e2, 1e3, 1e4, 1e5, 1e6, 1e8]
REF_L = [-125.0, -150.0, -162.0, -168.0, -170.0, -170.0]

F = np.logspace(2, 8, 3001)
SPOTS = [1e3, 1e4, 1e5, 1e6, 1e7, 1e8]


def at(f, y, x):
    return float(np.interp(np.log10(x), np.log10(f), y))


def scale_filter(comp, n_from, n_to, a=1.0):
    """Same loop shape for another N and a bandwidth scaled by a."""
    kc = (n_from / n_to) / a ** 2
    kr = a * n_to / n_from
    return dict(C1=comp["C1"] * kc, C2=comp["C2"] * kc, C3=comp["C3"] * kc,
                R2=comp["R2"] * kr, R3=comp["R3"] * kr)


def evaluate(comp, n=N, fpd=FPD, icp=ICP, kv=KVCO, ref=True, cin=None):
    fc, pm = loop_metrics(icp, kv, n, comp)
    o = closed_loop_noise(F, icp, kv, n, comp, FVCO, fpd, FOUT,
                          REF_F if ref else None, REF_L if ref else None, fosc=FOSC)
    G = open_loop(F, icp, kv, n, comp)
    ph = np.degrees(np.unwrap(np.angle(G)))
    i = np.where((ph[:-1] > -180) & (ph[1:] <= -180))[0]
    gm = float(-20 * np.log10(abs(G[i[0]]))) if len(i) else float("nan")

    def h(x):
        g = open_loop(x, icp, kv, n, comp)
        return float(20 * np.log10(abs(g / (1 + g))))
    return dict(
        fc=float(fc), pm=float(pm), gm=gm,
        peaking=float(20 * np.log10(np.abs(o["H"]).max())),
        spots={("%g" % x): at(F, o["total"], x) for x in SPOTS},
        jit_1k_100M=rms_jitter(F, o["total"], FOUT, 1e3, 1e8)[0] * 1e15,
        jit_10k_20M=rms_jitter(F, o["total"], FOUT, 1e4, 2e7)[0] * 1e15,
        jit_100_100M=rms_jitter(F, o["total"], FOUT, 1e2, 1e8)[0] * 1e15,
        H={("%g" % x): h(x) for x in (6.25e6, 12.5e6, 25e6, 100e6, 200e6)},
        _o=o, _G=G,
    )


res = {}
main = evaluate(LF)
res["inputs"] = dict(fout=FOUT, fvco=FVCO, fosc=FOSC, fpd=FPD, N=N, icp=ICP, kvco=KVCO)
res["main"] = {k: v for k, v in main.items() if not k.startswith("_")}
res["main"]["contrib"] = {
    ("%g" % x): {k: at(F, main["_o"][k], x) for k in ("PLL", "VCO", "REF", "LF_R", "FLOOR", "total")}
    for x in SPOTS}
res["main"]["fz"] = 1 / (2 * np.pi * LF["R2"] * LF["C2"])
res["alts"] = {}
for name, comp in (("wide", LF_WIDE), ("narrow", LF_NARROW), ("evm", LF_EVM)):
    e = evaluate(comp)
    res["alts"][name] = dict(comp=comp, **{k: v for k, v in e.items() if not k.startswith("_")})

# tolerance of loop gain (Kvco x Icp)
res["tolerance"] = []
for k in (0.75, 0.85, 1.0, 1.15, 1.25):
    fc, pm = loop_metrics(ICP * k, KVCO, N, LF)
    res["tolerance"].append(dict(k=k, fc=float(fc), pm=float(pm)))

# ----------------------------------------------------------------- PFD options
pfd_rows = []
for fpd, label in ((12.5e6, "int12p5"), (37.5e6, "int37p5"), (100e6, "f100"), (200e6, "f200"),
                   (700e6 / 3, "f233"), (250e6, "f250")):
    flat = pll_noise(1e5, FVCO, fpd)[1] + 20 * np.log10(FOUT / FVCO)
    pfd_rows.append(dict(key=label, fpd=fpd, N=FVCO / fpd, flat=float(flat)))
res["pfd"] = pfd_rows

# same loop shape, other fPD
e100 = evaluate(scale_filter(LF, N, FVCO / 100e6), n=FVCO / 100e6, fpd=100e6)
res["cmp_f100"] = {k: v for k, v in e100.items() if not k.startswith("_")}
# integer mode fPD = 12.5 MHz : sweep bandwidth for its own jitter optimum
best = None
for a in np.linspace(0.2, 1.2, 51):
    comp = scale_filter(LF, N, 753.0, a)
    e = evaluate(comp, n=753.0, fpd=12.5e6)
    if best is None or e["jit_1k_100M"] < best[1]["jit_1k_100M"]:
        best = (comp, e)
eint = best[1]
res["cmp_int"] = dict(comp=best[0], **{k: v for k, v in eint.items() if not k.startswith("_")})
eint_same = evaluate(scale_filter(LF, N, 753.0), n=753.0, fpd=12.5e6)
res["cmp_int_samebw"] = {k: v for k, v in eint_same.items() if not k.startswith("_")}

# ----------------------------------------------------------------- MASH spurs
mash = {}
for order in (1, 2, 3, 4):
    L, lines = mash_spurs(1, 16, order, FPD)
    rows = []
    for fo, lv in lines:
        if fo > 50e6:
            continue
        g = open_loop(fo, ICP, KVCO, N, LF)
        hdb = 20 * np.log10(abs(g / (1 + g)))
        rows.append(dict(f=fo, pre=float(lv), h=float(hdb), out=float(lv + hdb + 6.02)))
    mash[str(order)] = dict(period=L, f_rep=FPD / L, lines=rows,
                            worst=max(rows, key=lambda r: r["out"]))
res["mash"] = mash

# ----------------------------------------------------------------- bandwidth sweep
sweep = []
for a in np.linspace(0.5, 2.0, 61):
    comp = scale_filter(LF, N, N, a)
    e = evaluate(comp)
    sweep.append(dict(fc=e["fc"], jit=e["jit_1k_100M"], h12=e["H"]["1.25e+07"], pn100k=e["spots"]["100000"],
                      pn1M=e["spots"]["1e+06"]))
res["sweep"] = sweep

# reference requirement: PLL noise referred to the 100 MHz input
req = {}
for x in (1e3, 1e4, 1e5, 1e6):
    pll = pll_noise(x, FVCO, FPD)[0] + 20 * np.log10(FOUT / FVCO)
    req["%g" % x] = float(pll - 20 * np.log10(FOUT / FOSC))
res["ref_equiv"] = req
res["ref_assumed"] = dict(f=REF_F, l=REF_L)

with open(os.path.join(BUILD, "results.json"), "w") as fh:
    json.dump(res, fh, indent=1)

# ================================================================= charts
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib import font_manager

for p in ("/usr/share/fonts/truetype/nanum/NanumGothic.ttf",
          "/usr/share/fonts/truetype/nanum/NanumGothicBold.ttf"):
    if os.path.exists(p):
        font_manager.fontManager.addfont(p)
plt.rcParams.update({
    "font.family": "NanumGothic", "font.size": 9, "axes.unicode_minus": False,
    "svg.fonttype": "path",
    "axes.edgecolor": "#c9c9c9", "axes.linewidth": 0.8,
    "axes.labelcolor": "#666666", "xtick.color": "#666666", "ytick.color": "#666666",
    "text.color": "#191919", "axes.titlesize": 10, "axes.titleweight": "bold",
    "axes.titlelocation": "left", "axes.spines.top": False, "axes.spines.right": False,
    "grid.color": "#e6e6e6", "grid.linewidth": 0.6, "grid.linestyle": "-",
    "legend.frameon": False, "legend.fontsize": 8.5,
})
C = dict(blue="#257de0", orange="#f47230", aqua="#00b894", yellow="#f2a600", magenta="#ee7fac")
INK2 = "#666666"


def logx(ax, lo, hi):
    ax.set_xscale("log")
    ax.set_xlim(lo, hi)
    ax.grid(True, which="major")
    ax.grid(True, which="minor", axis="x", color="#f1f1f1", linewidth=0.4)
    ax.tick_params(length=0)


def fmt_hz(x, _=None):
    if x >= 1e6:
        return "%gM" % (x / 1e6)
    if x >= 1e3:
        return "%gk" % (x / 1e3)
    return "%g" % x


def label(ax, x, y, text, dx=0, dy=0, ha="left"):
    ax.annotate(text, (x, y), xytext=(dx, dy), textcoords="offset points", ha=ha, va="center",
                fontsize=8.5, color="#191919",
                bbox=dict(boxstyle="round,pad=0.15", fc="white", ec="none", alpha=0.85))


# ---- chart 1 : phase-noise budget at 18.825 GHz
o = main["_o"]
fig, ax = plt.subplots(figsize=(7.0, 3.25))
logx(ax, 1e2, 1e8)
ax.plot(F, o["REF"], color=C["yellow"], lw=1.6, label="기준 신호 (100 MHz, 가정값)")
ax.plot(F, o["LF_R"], color=C["magenta"], lw=1.6, label="루프필터 저항 열잡음")
ax.plot(F, o["PLL"], color=C["orange"], lw=1.6, label="PLL (PFD · CP · 분주기)")
ax.plot(F, o["VCO"], color=C["aqua"], lw=1.6, label="VCO")
ax.plot(F, o["total"], color=C["blue"], lw=2.6, label="합계", solid_capstyle="round")
ax.set_ylim(-165, -70)
ax.set_yticks(range(-160, -69, 10))
ax.xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(fmt_hz))
ax.set_xlabel("오프셋 주파수 (Hz)")
ax.set_ylabel("위상잡음 (dBc/Hz)")
ax.set_title("18.825 GHz 출력 위상잡음 예측 — 기여 성분별")
label(ax, 2.6e7, at(F, o["total"], 2.6e7), "합계", dy=12, ha="center")
label(ax, 2.6e2, at(F, o["PLL"], 2.6e2), "PLL", dy=12, ha="center")
label(ax, 4.5e2, -106, "기준 신호", ha="right")
label(ax, 3.2e2, at(F, o["VCO"], 3.2e2), "VCO", dy=-12, ha="center")
label(ax, 6e3, at(F, o["LF_R"], 6e3), "루프필터 저항", dx=8, dy=-10)
ax.axvline(main["fc"], color=INK2, lw=1.2, ls=(0, (6, 4)))
ax.text(main["fc"] * 1.12, -75, "루프 대역폭 %.0f kHz" % (main["fc"] / 1e3), fontsize=8.5, color=INK2, va="center")
ax.legend(loc="upper center", bbox_to_anchor=(0.5, -0.17), ncol=5, columnspacing=1.4, handlelength=1.8)
fig.tight_layout()
fig.savefig(os.path.join(BUILD, "chart_pn.svg"))
plt.close(fig)

# ---- chart 2 : fPD comparison
fig, ax = plt.subplots(figsize=(7.0, 2.6))
logx(ax, 1e3, 1e8)
ax.plot(F, main["_o"]["total"], color=C["blue"], lw=2.4, label="fPD 200 MHz · 분수 N=47+1/16 (채택)")
ax.plot(F, e100["_o"]["total"], color=C["orange"], lw=1.8, label="fPD 100 MHz · 분수 N=94+1/8")
ax.plot(F, eint["_o"]["total"], color=C["aqua"], lw=1.8, label="fPD 12.5 MHz · 정수 N=753 (지터 최적 대역폭)")
ax.set_ylim(-155, -85)
ax.set_yticks(range(-150, -84, 10))
ax.xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(fmt_hz))
ax.set_xlabel("오프셋 주파수 (Hz)")
ax.set_ylabel("위상잡음 (dBc/Hz)")
ax.set_title("PFD 주파수별 출력 위상잡음 비교 (18.825 GHz)")
label(ax, 6e4, at(F, main["_o"]["total"], 6e4), "200 MHz 분수", dy=-11, ha="center")
label(ax, 6e4, at(F, eint["_o"]["total"], 6e4), "12.5 MHz 정수", dy=11, ha="center")
ax.legend(loc="lower left")
fig.tight_layout()
fig.savefig(os.path.join(BUILD, "chart_pfd.svg"))
plt.close(fig)

# ---- chart 3 : bandwidth sweep (two panels, one measure each)
sw_fc = np.array([s["fc"] for s in sweep]) / 1e3
sw_j = np.array([s["jit"] for s in sweep])
sw_h = np.array([s["h12"] for s in sweep])
fig, axs = plt.subplots(1, 2, figsize=(7.0, 2.2))
for ax, y, ttl, yl, val, unit in (
        (axs[0], sw_j, "RMS 지터 (1 kHz–100 MHz)", "fs", main["jit_1k_100M"], "%.1f fs"),
        (axs[1], sw_h, "12.5 MHz 스퍼 감쇠량 |H|", "dB", main["H"]["1.25e+07"], "%.1f dB")):
    ax.plot(sw_fc, y, color=C["blue"], lw=2.2)
    ax.grid(True)
    ax.tick_params(length=0)
    ax.set_xlim(140, 580)
    ax.set_xlabel("루프 대역폭 (kHz)")
    ax.set_ylabel(yl)
    ax.set_title(ttl)
    ax.plot([main["fc"] / 1e3], [val], "o", ms=8, color=C["blue"], mec="white", mew=2, zorder=5)
    label(ax, main["fc"] / 1e3, val, ("선정 %.0f kHz · " % (main["fc"] / 1e3)) + unit % val, dx=8, dy=12 if ax is axs[0] else -12)
fig.tight_layout()
fig.savefig(os.path.join(BUILD, "chart_sweep.svg"))
plt.close(fig)

# ---- chart 4 : open-loop Bode (two stacked panels)
fb = np.logspace(3.5, 7.5, 1201)
G = open_loop(fb, ICP, KVCO, N, LF)
fig, axs = plt.subplots(2, 1, figsize=(7.0, 3.3), sharex=True)
logx(axs[0], fb[0], fb[-1])
logx(axs[1], fb[0], fb[-1])
axs[0].plot(fb, 20 * np.log10(np.abs(G)), color=C["blue"], lw=2.2)
axs[0].set_ylabel("이득 (dB)")
axs[0].set_title("개루프 이득 / 위상 (선정 필터)")
axs[0].set_ylim(-80, 60)
axs[1].plot(fb, 180 + np.degrees(np.unwrap(np.angle(G))), color=C["blue"], lw=2.2)
axs[1].set_ylabel("위상 + 180° (도)")
axs[1].set_ylim(-20, 90)
axs[1].set_xlabel("주파수 (Hz)")
axs[1].xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(fmt_hz))
for ax in axs:
    ax.axvline(main["fc"], color=INK2, lw=1.2, ls=(0, (6, 4)))
axs[0].text(main["fc"] * 1.12, 44, "fc = %.0f kHz" % (main["fc"] / 1e3), fontsize=8.5, color=INK2, va="center")
axs[1].text(main["fc"] * 1.12, 74, "위상여유 %.1f°" % main["pm"], fontsize=8.5, color=INK2, va="center")
axs[1].plot([main["fc"]], [main["pm"]], "o", ms=8, color=C["blue"], mec="white", mew=2, zorder=5)
axs[0].plot([main["fc"]], [0], "o", ms=8, color=C["blue"], mec="white", mew=2, zorder=5)
fig.tight_layout()
fig.savefig(os.path.join(BUILD, "chart_bode.svg"))
plt.close(fig)

print(json.dumps({k: res[k] for k in ("inputs", "main", "tolerance", "pfd", "ref_equiv")}, indent=1)[:3500])
print("f100:", res["cmp_f100"]["spots"], res["cmp_f100"]["jit_1k_100M"])
print("int :", res["cmp_int"]["fc"], res["cmp_int"]["pm"], res["cmp_int"]["spots"], res["cmp_int"]["jit_1k_100M"], res["cmp_int"]["comp"])
print("int same bw:", res["cmp_int_samebw"]["spots"], res["cmp_int_samebw"]["jit_1k_100M"])
for k, v in res["alts"].items():
    print(k, "fc=%.1fk pm=%.1f gm=%.1f jit=%.1f" % (v["fc"] / 1e3, v["pm"], v["gm"], v["jit_1k_100M"]), v["spots"], v["H"])
for k, v in mash.items():
    print("MASH", k, "period", v["period"], "rep %.3f MHz" % (v["f_rep"] / 1e6), "worst: %.3f MHz %.1f dBc" % (v["worst"]["f"] / 1e6, v["worst"]["out"]),
          "| " + ", ".join("%.2fM:%.1f" % (r["f"] / 1e6, r["out"]) for r in v["lines"][:5]))
