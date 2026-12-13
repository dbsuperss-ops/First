"""LMX2595 PLL loop / phase-noise model (values taken from datasheet SNAS736C).

Everything here is plain numpy so the numbers in the report can be re-derived.
"""
import numpy as np

KB = 1.380649e-23
T0 = 300.0
VCO_CIN = 70e-12          # VCO input capacitance shown in datasheet Fig.63 (PLLatinum Sim)

# ---------------------------------------------------------------- loop filter
def lf_transfer(f, C1, R2, C2, R3, C3, R4=0.0, C4=0.0, cin=VCO_CIN):
    """Passive loop filter. Returns dict of complex transfer functions at f [Hz]:
       Z   : Vtune / Icp                        [ohm]
       HR2 : Vtune / (series noise voltage of R2)
       HR3 : Vtune / (series noise voltage of R3)
       HR4 : Vtune / (series noise voltage of R4)
    Topology: CPout node(1): C1 || (R2+C2) ; R3 -> node(2): C3 ; R4 -> node(3)=Vtune: C4 (+cin)
    If R4 == 0 the filter is 3rd order and Vtune = node(2) with C3 (+cin).
    """
    s = 2j * np.pi * np.asarray(f, float)
    Y1 = s * C1 + 1.0 / (R2 + 1.0 / (s * C2))          # shunt admittance at node 1
    if R4 > 0:
        Y3 = s * (C4 + cin)                            # node 3 shunt
        Zr = R4 + 1.0 / Y3                             # looking right from node 2
        Y2 = s * C3 + 1.0 / Zr
        k32 = (1.0 / Y3) / Zr                          # V3 / V2
    else:
        Y2 = s * (C3 + cin)
        k32 = 1.0
    Z2r = 1.0 / Y2                                     # impedance at node 2 (to gnd), right side
    # current into node 1 -> V1 = I / (Y1 + 1/(R3+Z2r)) ; V2 = V1 * Z2r/(R3+Z2r)
    V1 = 1.0 / (Y1 + 1.0 / (R3 + Z2r))
    V2 = V1 * Z2r / (R3 + Z2r)
    Z = V2 * k32
    # R2 noise: voltage source in series with R2-C2 branch. Thevenin of that branch:
    # source vn through (R2 + 1/sC2) into the rest of the node-1 network.
    Yrest1 = s * C1 + 1.0 / (R3 + Z2r)
    Zb = R2 + 1.0 / (s * C2)
    V1n = (1.0 / Yrest1) / (Zb + 1.0 / Yrest1)
    HR2 = V1n * Z2r / (R3 + Z2r) * k32
    # R3 noise: source in series with R3 between node1 (Z1 = 1/Y1) and node2 (Z2r)
    HR3 = Z2r / (1.0 / Y1 + R3 + Z2r) * k32
    # R4 noise: source in series with R4 between node 2 and node 3
    if R4 > 0:
        Zleft2 = 1.0 / (s * C3 + 1.0 / (R3 + 1.0 / Y1))
        HR4 = (1.0 / Y3) / (Zleft2 + R4 + 1.0 / Y3)
    else:
        HR4 = np.zeros_like(s)
    return dict(Z=Z, HR2=HR2, HR3=HR3, HR4=HR4)


def open_loop(f, icp, kvco, n, comp):
    """G(f) = Icp*Kvco*Z(f)/(j*2*pi*f*N)  (kvco in Hz/V, icp in A)"""
    Z = lf_transfer(f, **comp)["Z"]
    return icp * kvco * Z / (1j * 2 * np.pi * np.asarray(f, float) * n)


def loop_metrics(icp, kvco, n, comp):
    """Return (fc [Hz], phase margin [deg]) of the open loop."""
    f = np.logspace(3, 8, 20001)
    mag = np.abs(open_loop(f, icp, kvco, n, comp))
    idx = np.where((mag[:-1] >= 1) & (mag[1:] < 1))[0]
    if len(idx) == 0:
        return np.nan, np.nan
    i = idx[0]
    lo, hi = f[i], f[i + 1]
    for _ in range(60):
        mid = np.sqrt(lo * hi)
        if abs(open_loop(mid, icp, kvco, n, comp)) >= 1:
            lo = mid
        else:
            hi = mid
    fc = np.sqrt(lo * hi)
    pm = 180.0 + np.degrees(np.angle(open_loop(fc, icp, kvco, n, comp)))
    return fc, pm


def design_3rd_order(fc, pm_deg, icp, kvco, n, t31=0.5, gamma=1.0, cin=VCO_CIN):
    """Banerjee-style passive 3rd-order design (max-C3 solution). Returns ideal values;
    cin is subtracted from C3 so that (C3 + cin) realises the ideal capacitance."""
    wc = 2 * np.pi * fc
    phi = np.radians(pm_deg)

    def pm_err(t1):
        return (np.arctan(gamma / (wc * t1 * (1 + t31))) - np.arctan(wc * t1)
                - np.arctan(wc * t1 * t31) - phi)
    lo, hi = 1e-12, 1.0 / wc
    for _ in range(200):
        mid = 0.5 * (lo + hi)
        if pm_err(mid) > 0:
            lo = mid
        else:
            hi = mid
    t1 = 0.5 * (lo + hi)
    t3 = t31 * t1
    t2 = gamma / (wc ** 2 * (t1 + t3))
    a0 = (icp * kvco * 2 * np.pi / (2 * np.pi * n * wc ** 2)) * np.sqrt(
        (1 + wc ** 2 * t2 ** 2) / ((1 + wc ** 2 * t1 ** 2) * (1 + wc ** 2 * t3 ** 2)))
    a1 = a0 * (t1 + t3)
    a2 = a0 * t1 * t3
    c1 = a2 / t2 ** 2 * (1 + np.sqrt(1 + t2 / a2 * (t2 * a0 - a1)))
    c3 = (-t2 ** 2 * c1 ** 2 + t2 * a1 * c1 - a2 * a0) / (t2 ** 2 * c1 - a2)
    c2 = a0 - c1 - c3
    r2 = t2 / c2
    r3 = a2 / (c1 * c3 * t2)
    return dict(C1=c1, R2=r2, C2=c2, R3=r3, C3=c3 - cin), dict(T1=t1, T2=t2, T3=t3, A0=a0)


# ---------------------------------------------------------------- noise model
PLL_FOM = -236.0          # dBc/Hz  (datasheet PN_PLL_flat)
PLL_FLICKER = -129.0      # dBc/Hz  (datasheet PN_PLL_1/f, 10 kHz offset, 1 GHz carrier)
# VCO2 open-loop phase noise @ 9.2 GHz (datasheet 6.5)
VCO2_F = np.array([1e4, 1e5, 1e6, 1e7, 9e7])
VCO2_L = np.array([-79.0, -105.0, -127.0, -147.0, -157.0])
VCO2_F0 = 9.2e9
DOUBLER_FLOOR = -148.0    # dBc/Hz at 18 GHz output (datasheet L_VCO2X)


def db_interp(f, fx, lx):
    """log-f linear-dB interpolation with slope extrapolation at both ends."""
    lf, lfx = np.log10(np.asarray(f, float)), np.log10(fx)
    y = np.interp(lf, lfx, lx)
    s_lo = (lx[1] - lx[0]) / (lfx[1] - lfx[0])
    s_hi = (lx[-1] - lx[-2]) / (lfx[-1] - lfx[-2])
    y = np.where(lf < lfx[0], lx[0] + s_lo * (lf - lfx[0]), y)
    y = np.where(lf > lfx[-1], lx[-1] + s_hi * (lf - lfx[-1]), y)
    return y


def vco_noise(f, fvco):
    """Open-loop VCO2 noise scaled to fvco [dBc/Hz]. Below 10 kHz a -30 dB/dec (1/f^3) slope."""
    f = np.asarray(f, float)
    l = db_interp(np.maximum(f, 1e4), VCO2_F, VCO2_L)
    l = np.where(f < 1e4, VCO2_L[0] - 30.0 * np.log10(f / 1e4), l)
    return l + 20 * np.log10(fvco / VCO2_F0)


def pll_noise(f, fvco, fpd, fom=PLL_FOM, flicker=PLL_FLICKER):
    """PLL (PFD/CP/divider) noise referred to the VCO, before loop shaping [dBc/Hz]."""
    flat = fom + 20 * np.log10(fvco / fpd) + 10 * np.log10(fpd)
    flick = flicker + 20 * np.log10(fvco / 1e9) - 10 * np.log10(np.asarray(f, float) / 1e4)
    return 10 * np.log10(10 ** (flat / 10) + 10 ** (flick / 10)), flat, flick


def closed_loop_noise(f, icp, kvco, n, comp, fvco, fpd, fout, ref_f=None, ref_l=None,
                      fosc=100e6, fom=PLL_FOM, floor=DOUBLER_FLOOR):
    """All contributors at the RF output [dBc/Hz]. Returns dict of arrays + 'total'."""
    f = np.asarray(f, float)
    G = open_loop(f, icp, kvco, n, comp)
    H = G / (1 + G)                 # low-pass (in-band unity)
    E = 1 / (1 + G)                 # high-pass
    mult = 20 * np.log10(fout / fvco)        # +6.02 dB for the VCO doubler
    out = {}
    pll, _, _ = pll_noise(f, fvco, fpd, fom=fom)
    out["PLL"] = pll + 20 * np.log10(np.abs(H)) + mult
    out["VCO"] = vco_noise(f, fvco) + 20 * np.log10(np.abs(E)) + mult
    if ref_f is not None:
        out["REF"] = (db_interp(f, np.asarray(ref_f, float), np.asarray(ref_l, float))
                      + 20 * np.log10(fout / fosc) + 20 * np.log10(np.abs(H)))
    tf = lf_transfer(f, **comp)
    sv = 0.0
    for key, r in (("HR2", comp["R2"]), ("HR3", comp["R3"]), ("HR4", comp.get("R4", 0.0))):
        if r > 0:
            sv = sv + 4 * KB * T0 * r * np.abs(tf[key]) ** 2
    # L(f) = (Kvco^2 * Sv) / (2 f^2), shaped by the loop
    lr = kvco ** 2 * sv / (2 * f ** 2) * np.abs(E) ** 2
    out["LF_R"] = 10 * np.log10(lr) + mult
    out["FLOOR"] = np.full_like(f, floor)
    tot = sum(10 ** (v / 10) for v in out.values())
    out["total"] = 10 * np.log10(tot)
    out["H"] = H
    return out


def rms_jitter(f, l_dbc, fout, f1, f2):
    """RMS jitter [s] and rms phase [deg] from SSB phase noise integrated f1..f2."""
    m = (f >= f1) & (f <= f2)
    x, y = f[m], 10 ** (l_dbc[m] / 10)
    area = np.sum(0.5 * (y[1:] + y[:-1]) * np.diff(x))
    phi = np.sqrt(2 * area)
    return phi / (2 * np.pi * fout), np.degrees(phi)


# ---------------------------------------------------------------- MASH spur model
def mash_sequence(num, den, order, length, seed=0):
    """Ideal MASH 1-1-..-1 with accumulator modulus = den. Returns y[n] (divider offsets)."""
    acc = [seed] + [0] * (order - 1)
    hist = [[0] * (order + 1) for _ in range(order)]     # carry history per stage
    y = np.zeros(length)
    for nidx in range(length):
        x = num
        carries = []
        for k in range(order):
            acc[k] += x
            c = 1 if acc[k] >= den else 0
            acc[k] -= c * den
            carries.append(c)
            x = acc[k]
        for k in range(order):
            hist[k] = [carries[k]] + hist[k][:-1]
        out = 0
        for k in range(order):
            # (1 - z^-1)^k applied to carry of stage k
            coef = [(-1) ** j * comb(k, j) for j in range(k + 1)]
            out += sum(coef[j] * hist[k][j] for j in range(k + 1))
        y[nidx] = out
    return y


def comb(n, k):
    from math import comb as _c
    return _c(n, k)


def mash_spurs(num, den, order, fpd, seed=0):
    """Spur lines of the divider phase error (in VCO cycles) for an ideal MASH.
    Returns (period, [(f_offset, level_dBc_before_loop)]) for 0 < f <= fpd/2.
    level = 20log10(peak phase [rad] / 2) at the VCO with unity loop transfer."""
    if order == 0:
        return 1, []
    y = mash_sequence(num, den, order, 64 * den + 4096, seed)
    y = y[4096 - (4096 % (8 * den)) - 0:]        # drop start-up
    y = y[len(y) % (64 * den):] if len(y) % (64 * den) else y
    # find period
    L = None
    for cand in [den * m for m in (1, 2, 3, 4, 6, 8, 12, 16, 24, 32)]:
        if cand * 2 <= len(y) and np.allclose(y[:cand], y[cand:2 * cand]) and \
           np.allclose(y[:len(y) - cand], y[cand:]):
            L = cand
            break
    if L is None:
        L = len(y)
    seg = y[:L]
    err = np.cumsum(seg - num / den)           # phase error in VCO cycles
    err = err - err.mean()
    X = np.fft.fft(err) / L
    lines = []
    for k in range(1, L // 2 + 1):
        amp_cycles = 2 * abs(X[k]) if k != L / 2 else abs(X[k])
        if amp_cycles < 1e-9:
            continue
        theta = 2 * np.pi * amp_cycles           # rad peak at the VCO (H = 1)
        lines.append((k * fpd / L, 20 * np.log10(theta / 2)))
    return L, lines
