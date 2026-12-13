"""Builds the design report (HTML -> PDF via the pre-installed Chromium/Playwright).

Run:  python3 design.py && python3 build_report.py
"""
import json
import os
import subprocess

import schematic

HERE = os.path.dirname(os.path.abspath(__file__))
BUILD = os.path.join(HERE, "build")
OUT_PDF = os.path.join(HERE, "LMX2595_18.825GHz_주변회로_설계.pdf")
DATE = "2026-12-13"

R = json.load(open(os.path.join(BUILD, "results.json")))
M = R["main"]
I = R["inputs"]


def n(x, d=1):
    """number with a real minus sign"""
    return (f"{x:.{d}f}").replace("-", "−")


def khz(x, d=0):
    return f"{x / 1e3:.{d}f} kHz"


def reg(addr, data):
    return f"0x{(addr << 16) | data:06X}"


# ------------------------------------------------------------------ register words (datasheet Table 24)
def r0(hpfd=2, lpfd=0, fcal=1, ld=1, mute=0):
    return (1 << 13) | (1 << 10) | (mute << 9) | (hpfd << 7) | (lpfd << 5) | (1 << 4) | (fcal << 3) | (ld << 2)


REGS = [
    (0, r0(), "FCAL_HPFD_ADJ=2, FCAL_LPFD_ADJ=0, FCAL_EN=1, MUXOUT_LD_SEL=1, OUT_MUTE=0",
     "fPD 150–200 MHz 구간 · MUXout = Lock Detect"),
    (1, 0x0808 | 3, "CAL_CLK_DIV=3", "VCO 위상잡음 최적 · 재현성 (권장값)"),
    (7, 0x00B2 | (1 << 14), "OUT_FORCE=1", "OUT_MUTE=0일 때 함께 설정"),
    (9, 0x0604 | (1 << 12), "OSC_2X=1", "100 MHz → 200 MHz (저잡음 더블러)"),
    (10, 0x1058 | (1 << 7), "MULT=1 (bypass)", "MULT는 FOM을 열화시키므로 미사용"),
    (11, 0x0008 | (1 << 4), "PLL_R=1", ""),
    (12, 0x5000 | 1, "PLL_R_PRE=1", ""),
    (14, 0x1E00 | (7 << 4), "CPG=7", "차지펌프 15 mA"),
    (25, 3115, "DBLR_IBIAS_CTRL1=3115", "더블러 권장 바이어스 (15–20 GHz)"),
    (27, 0x0002 | 1, "VCO2X_EN=1", "VCO 더블러 사용"),
    (34, 0, "PLL_N[18:16]=0", ""),
    (36, 47, "PLL_N=47", "N 정수부"),
    (37, 0x0004 | (3 << 8), "PFD_DLY_SEL=3, MASH_SEED_EN=0", "MASH 3차 · fVCO ≤ 10 GHz (Table 2)"),
    (38, 0, "PLL_DEN[31:16]=0", ""),
    (39, 16, "PLL_DEN=16", "분모 16"),
    (42, 0, "PLL_NUM[31:16]=0", ""),
    (43, 1, "PLL_NUM=1", "분자 1 → N = 47 + 1/16"),
    (44, (20 << 8) | (1 << 7) | (1 << 5) | 3, "OUTA_PWR=20, OUTB_PD=1, OUTA_PD=0, MASH_RESET_N=1, MASH_ORDER=3",
     "15–20 GHz 최저 잡음 바닥 설정 (Table 11), 출력 B 파워다운"),
    (45, 0xC0C0 | (2 << 11) | 31, "OUTA_MUX=2 (VCO2X), OUT_ISET=0, OUTB_PWR=31", "출력 A에 더블러 출력"),
    (46, 0x07FC | 1, "OUTB_MUX=1 (VCO)", "채널 분주기를 켜지 않도록 VCO 선택"),
    (58, 0x0001 | (1 << 15), "INPIN_IGNORE=1", "SYNC / SysRefReq 핀 무시"),
    (59, 1, "LD_TYPE=1", "VCO 캘리브레이션 상태 + 간접 Vtune"),
    (60, 1000, "LD_DLY=1000", "Lock Detect 지연(리셋 기본값)"),
]
REG_ROWS = "".join(
    f"<tr><td class='mono'>R{a}</td><td class='mono'>{reg(a, v)}</td><td>{f}</td><td class='dim'>{why}</td></tr>"
    for a, v, f, why in REGS)

# ------------------------------------------------------------------ schematic
sch_svg = schematic.build(dict(
    fosc="100 MHz", fpd="200 MHz", n="47 + 1/16", icp="15 mA", fvco="9412.5 MHz",
    kvco=f"{I['kvco'] / 1e6:.0f} MHz/V", fout="18.825 GHz", fc=khz(M["fc"]), pm=f"{M['pm']:.1f}°",
    gm=f"{M['gm']:.1f} dB", pn100k=f"{n(M['spots']['100000'])} dBc/Hz", pn1M=f"{n(M['spots']['1e+06'])} dBc/Hz",
    jit=f"{M['jit_1k_100M']:.0f} fs", C1="1.5 nF", R2="62 Ω", C2="100 nF", R3="47 Ω", C3="1.5 nF", date=DATE))
open(os.path.join(BUILD, "schematic.svg"), "w").write(sch_svg)

# ------------------------------------------------------------------ tables
PFD = {r["key"]: r for r in R["pfd"]}


def pfd_row(key, path, nstr, mode, verdict, cls="", star=""):
    r = PFD[key]
    return (f"<tr class='{cls}'><td class='num'>{r['fpd'] / 1e6:.4g} MHz</td><td class='nw'>{path}</td><td class='nw'>{nstr}</td>"
            f"<td class='nw'>{mode}</td><td class='num'>{n(r['flat'])}{star}</td><td>{verdict}</td></tr>")


PFD_ROWS = "".join([
    pfd_row("int12p5", "Post-R = 8", "753", "정수", "가능하지만 대역 내 잡음 12 dB 열화"),
    pfd_row("int37p5", "Pre-R 2 · MULT 3 · Post-R 4", "251", "정수",
            "불가 — MULT 출력 150 MHz (규격 180–250 MHz)"),
    pfd_row("f100", "직결 (OSC_2X = 0)", "94 + 1/8", "분수", "가능하지만 200 MHz 대비 3 dB 열화"),
    pfd_row("f200", "OSC_2X 더블러 (×2)", "47 + 1/16", "분수", "<b>채택</b> — FOM 유지, 최저 잡음", cls="pick"),
    pfd_row("f233", "Pre-R 3 · MULT 7", "40 + 19/56", "분수", "MULT로 FOM 열화, 분수 스퍼 4.17 MHz", star="*"),
    pfd_row("f250", "Pre-R 2 · MULT 5", "37 + 13/20", "분수", "MULT로 FOM 열화 — 이론 이득 1 dB 상쇄", star="*"),
])

MASH = R["mash"]


def mash_row(order, dly, note, cls=""):
    m = MASH[str(order)]
    by_f = {round(l["f"] / 1e6, 3): l["out"] for l in m["lines"]}

    def cell(f):
        return n(by_f[f]) if f in by_f else "—"
    w = m["worst"]
    return (f"<tr class='{cls}'><td>{order}차</td><td class='num'>{m['period']}주기 ({m['f_rep'] / 1e6:g} MHz)</td>"
            f"<td class='num'>{cell(3.125)}</td><td class='num'>{cell(6.25)}</td><td class='num'>{cell(12.5)}</td>"
            f"<td class='num'>{cell(25.0)}</td><td class='num'><b>{n(w['out'])}</b> @ {w['f'] / 1e6:g} MHz</td>"
            f"<td class='num'>{dly}</td><td class='nw'>{note}</td></tr>")


MASH_ROWS = "".join([
    mash_row(1, 1, "스퍼 큼"),
    mash_row(2, 2, "—"),
    mash_row(3, 3, "<b>기본 권장</b>", cls="pick"),
    mash_row(4, 5, "이론상 최저"),
])

TOL_ROWS = "".join(
    f"<tr><td class='num'>×{t['k']:.2f}</td><td class='num'>{khz(t['fc'])}</td><td class='num'>{t['pm']:.1f}°</td></tr>"
    for t in R["tolerance"])


def alt_row(name, comp, e, cls=""):
    def c(v):
        return f"{v * 1e9:g} nF" if v >= 1e-9 else f"{v * 1e12:g} pF"
    return (f"<tr class='{cls}'><td>{name}</td><td class='num'>{c(comp['C1'])}</td><td class='num'>{comp['R2']:g} Ω</td>"
            f"<td class='num'>{c(comp['C2'])}</td><td class='num'>{comp['R3']:g} Ω</td><td class='num'>{c(comp['C3'])}</td>"
            f"<td class='num'>{khz(e['fc'])}</td><td class='num'>{e['pm']:.1f}°</td>"
            f"<td class='num'>{e['jit_1k_100M']:.1f} fs</td><td class='num'>{n(e['spots']['100000'])}</td>"
            f"<td class='num'>{n(e['H']['1.25e+07'])} dB</td></tr>")


A = R["alts"]
ALT_ROWS = "".join([
    alt_row("<b>선정 (균형형)</b>", dict(C1=1.5e-9, R2=62, C2=100e-9, R3=47, C3=1.5e-9), M, cls="pick"),
    alt_row("광대역 (최소 지터)", A["wide"]["comp"], A["wide"]),
    alt_row("협대역 (스퍼 억제)", A["narrow"]["comp"], A["narrow"]),
    alt_row("데이터시트 Fig. 62 값", A["evm"]["comp"], A["evm"]),
])

CT = M["contrib"]
PN_ROWS = ""
for key, lab in (("1000", "1 kHz"), ("10000", "10 kHz"), ("100000", "100 kHz"), ("1e+06", "1 MHz"),
                 ("1e+07", "10 MHz"), ("1e+08", "100 MHz")):
    c = CT[key]

    def v(x):
        return n(x) if x > -175 else "—"
    PN_ROWS += (f"<tr><td>{lab}</td><td class='num'><b>{n(c['total'])}</b></td><td class='num'>{v(c['PLL'])}</td>"
                f"<td class='num'>{v(c['VCO'])}</td><td class='num'>{v(c['REF'])}</td><td class='num'>{v(c['LF_R'])}</td></tr>")

RQ = R["ref_equiv"]
REF_ROWS = "".join(
    f"<tr><td class='nw'>{lab}</td><td class='num'>{n(a)}</td><td class='num'>{n(RQ[k])}</td><td class='num'>≤ {n(RQ[k] - 6, 0)}</td></tr>"
    for (lab, k), a in zip((("1 kHz", "1000"), ("10 kHz", "10000"), ("100 kHz", "100000"), ("1 MHz", "1e+06")),
                           (-150, -162, -168, -170)))

CI = R["cmp_int"]
C100 = R["cmp_f100"]
CMP_ROWS = "".join(
    f"<tr class='{cls}'><td>{name}</td><td class='num'>{khz(e['fc'])}</td><td class='num'>{n(e['spots']['10000'])}</td>"
    f"<td class='num'>{n(e['spots']['100000'])}</td><td class='num'>{n(e['spots']['1e+06'])}</td>"
    f"<td class='num'>{e['jit_1k_100M']:.0f} fs</td></tr>"
    for name, e, cls in (("fPD 200 MHz · 분수 N = 47 + 1/16 <b>(채택)</b>", M, "pick"),
                         ("fPD 100 MHz · 분수 N = 94 + 1/8", C100, ""),
                         ("fPD 12.5 MHz · 정수 N = 753 (지터 최적 대역폭)", CI, "")))

HTML = f"""<!DOCTYPE html>
<html lang="ko"><head><meta charset="utf-8">
<title>LMX2595 18.825 GHz 신시사이저 주변회로 설계</title>
<style>
@page {{ size: A4; margin: 17mm 16mm 17mm 16mm;
        @bottom-center {{ content: counter(page); font-family: 'NanumBarunGothic'; font-size: 8pt; color: #8a8a8a; }} }}
@page sheet {{ size: A4 landscape; margin: 7mm; @bottom-center {{ content: none; }} }}
* {{ box-sizing: border-box; }}
html {{ -webkit-print-color-adjust: exact; print-color-adjust: exact; }}
body {{ margin: 0; font-family: 'NanumBarunGothic', 'NanumGothic', sans-serif; font-size: 9.4pt; line-height: 1.58;
       color: #191919; word-break: keep-all; }}
h1, h2, h3, .tile b {{ font-family: 'NanumSquare', 'NanumBarunGothic', sans-serif; }}
h1 {{ font-size: 21pt; line-height: 1.25; margin: 0 0 3mm; letter-spacing: -0.2pt; text-wrap: balance; }}
h2 {{ font-size: 13.5pt; margin: 0 0 3mm; padding-bottom: 1.6mm; border-bottom: 1.2pt solid #191919; break-after: avoid; }}
h2 span {{ color: #1757ac; margin-right: 2mm; }}
h3 {{ font-size: 10.5pt; margin: 5mm 0 1.6mm; break-after: avoid; }}
p {{ margin: 0 0 2.4mm; }}
.lead {{ font-size: 10.2pt; color: #3a3a3a; margin-bottom: 5mm; }}
.meta {{ font-size: 8.4pt; color: #6a6a6a; margin-bottom: 6mm; }}
section {{ margin-top: 8mm; }}
section.first {{ margin-top: 0; }}
.pb {{ break-before: page; margin-top: 0; }}
h3.pb, figure.pb {{ margin-top: 0; }}
.tiles {{ display: grid; grid-template-columns: repeat(4, 1fr); gap: 3mm; margin: 0 0 5mm; }}
.tile {{ border: 0.8pt solid #c9d6e6; background: #f4f7fb; border-radius: 2mm; padding: 3mm 3.2mm; }}
.tile small {{ display: block; font-size: 8pt; color: #5a5a5a; }}
.tile b {{ display: block; font-size: 15pt; line-height: 1.3; margin: 0.6mm 0 0.4mm; }}
.tile span {{ font-size: 8pt; color: #5a5a5a; }}
table {{ border-collapse: collapse; width: 100%; margin: 1mm 0 3.2mm; font-size: 8.6pt; line-height: 1.42; break-inside: avoid; }}
th {{ text-align: left; font-weight: 700; color: #4a4a4a; border-bottom: 0.9pt solid #191919; padding: 1.3mm 1.6mm; vertical-align: bottom; }}
td {{ border-bottom: 0.4pt solid #d6d6d6; padding: 1.25mm 1.6mm; vertical-align: top; }}
td.num, th.num {{ text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }}
td.mono {{ font-family: 'NanumGothicCoding', monospace; white-space: nowrap; }}
td.nw, th.nw {{ white-space: nowrap; }}
table.tight td {{ padding-top: 0.85mm; padding-bottom: 0.85mm; }}
td.dim {{ color: #5a5a5a; }}
tr.pick td {{ background: #fff6dd; }}
.box {{ border-left: 2.4pt solid #1757ac; background: #f4f7fb; padding: 2.6mm 3.6mm; margin: 2mm 0 4mm; break-inside: avoid; }}
.box.warn {{ border-left-color: #b97a00; background: #fff6dd; }}
.box p:last-child {{ margin-bottom: 0; }}
.cols {{ display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 6mm; break-inside: avoid; }}
.cols.w46 {{ grid-template-columns: minmax(0, 5fr) minmax(0, 6fr); }}
.cols h3:first-child {{ margin-top: 3mm; }}
figure {{ margin: 2mm 0 3mm; break-inside: avoid; }}
figure img {{ width: 100%; display: block; }}
figcaption {{ font-size: 8.2pt; color: #5a5a5a; margin-top: 1mm; }}
ul {{ margin: 0 0 2.6mm; padding-left: 4.6mm; }}
li {{ margin-bottom: 0.9mm; }}
.eq {{ font-family: 'NanumGothicCoding', monospace; font-size: 8.6pt; background: #f6f6f6; padding: 1.8mm 2.6mm; margin: 1mm 0 2.6mm;
      border-radius: 1mm; white-space: pre-wrap; line-height: 1.5; }}
.note {{ font-size: 8.2pt; color: #5a5a5a; }}
.sheet {{ page: sheet; break-before: page; break-after: page; height: 195mm; display: flex; align-items: center; justify-content: center; }}
.sheet svg {{ width: 282mm; height: auto; max-height: 195mm; }}
sub {{ font-size: 0.75em; line-height: 0; }}
</style></head><body>

<section class="first">
<h1>LMX2595 18.825 GHz 신시사이저<br>주변회로 설계</h1>
<p class="lead">기준 100 MHz 싱글엔드 입력 · 18.825 GHz 싱글엔드 출력 · 위상잡음 우선</p>
<p class="meta">근거 문서: TI LMX2595 데이터시트 SNAS736C (2017-06 발행, 2019-04 개정) · 작성일 {DATE}</p>

<div class="tiles">
 <div class="tile"><small>PFD 주파수</small><b>200 MHz</b><span>100 MHz × 2 (OSC_2X)</span></div>
 <div class="tile"><small>N 분주비</small><b>47 + 1/16</b><span>분수-N · MASH 3차</span></div>
 <div class="tile"><small>루프 대역폭</small><b>{M['fc'] / 1e3:.0f} kHz</b><span>위상여유 {M['pm']:.1f}° · 3차 수동 · 15 mA</span></div>
 <div class="tile"><small>예상 RMS 지터</small><b>약 {M['jit_1k_100M']:.0f} fs</b><span>1 kHz – 100 MHz 적분</span></div>
</div>

<div class="box warn">
<p><b>정수 모드는 채택하지 않았습니다.</b> 출력 18.825 GHz는 VCO 더블러를 거치므로 VCO는 9412.5 MHz로 동작하고,
9412.5 MHz = 12.5 MHz × 753 입니다. 정수 N이 되려면 PFD가 12.5 MHz(N = 753)여야 하는데, 이 경우 대역 내 잡음이
200 MHz PFD보다 12 dB 나빠지고 지터가 약 {CI['jit_1k_100M']:.0f} fs로 늘어납니다. 요청하신 100–250 MHz 범위에는 정수 해가 없습니다.</p>
<p>대신 <b>N = 47 + 1/16</b> 분수 모드를 씁니다. 분모가 16으로 작아 시그마-델타 변조기 출력이 32 PFD 주기마다 그대로 반복되므로
광대역 SDM 잡음은 생기지 않고, 정수 경계 스퍼는 루프 대역폭의 약 43배인 12.5 MHz 오프셋에 놓여 루프필터에서 약 65 dB 감쇠됩니다.</p>
</div>

<h3>요청 사항별 결과</h3>
<table>
<tr><th style="width:31%">요청</th><th>설계 결과</th></tr>
<tr><td>PFD를 100–250 MHz에서 위상잡음 기준으로 선정</td><td><b>200 MHz</b> — 저잡음 OSC_2X 더블러 사용. 평탄 잡음 {n(PFD['f200']['flat'])} dBc/Hz로 100 MHz 대비 3 dB 유리.
250 MHz는 FOM을 열화시키는 MULT가 필요해 이득이 없음 (1장)</td></tr>
<tr><td>SDM 잡음 · 정수 경계 스퍼를 피하기 위한 정수 모드</td><td>100 MHz 기준으로는 정수 모드가 불리 → 분수 1/16 채택. SDM 잡음 없음, 스퍼는 6.25 MHz 배수에만 존재하고 이론상 {n(MASH['3']['worst']['out'], 0)} dBc 이하 (2장)</td></tr>
<tr><td>루프필터 값 (대역폭 200 kHz 이상)</td><td><b>C1 1.5 nF · R2 62 Ω · C2 100 nF · R3 47 Ω · C3 1.5 nF</b>, 차지펌프 15 mA →
대역폭 {khz(M['fc'])}, 위상여유 {M['pm']:.1f}°, 이득여유 {M['gm']:.1f} dB (3장)</td></tr>
<tr><td>기준 입력 싱글엔드</td><td>OSCinP를 0.1 µF로 AC 결합해 구동하고 50 Ω 종단, OSCinM은 0.1 µF + 50 Ω으로 접지 (회로도)</td></tr>
<tr><td>출력 싱글엔드</td><td>RFoutAP만 사용. RFoutAM도 같은 50 Ω 풀업 · DC 블록 · 50 Ω 종단으로 대칭 부하 (회로도)</td></tr>
</table>

<h3>예상 위상잡음 (18.825 GHz 출력)</h3>
<table>
<tr><th>오프셋</th><th class="num">1 kHz</th><th class="num">10 kHz</th><th class="num">100 kHz</th><th class="num">1 MHz</th><th class="num">10 MHz</th><th class="num">100 MHz</th></tr>
<tr><td>모델 예측 (dBc/Hz)</td>{''.join(f"<td class='num'>{n(M['spots'][k])}</td>" for k in ('1000', '10000', '100000', '1e+06', '1e+07', '1e+08'))}</tr>
<tr><td class="dim">참고: 데이터시트 실측 18 GHz (Fig. 12)</td><td class="num dim">−92.2</td><td class="num dim">−100.9</td><td class="num dim">−104.1</td><td class="num dim">−116.5</td><td class="num dim">−140.5</td><td class="num dim">−147.7</td></tr>
</table>
<p class="note">모델은 데이터시트의 FOM · VCO 잡음 규격으로 계산한 값이며, 같은 조건의 데이터시트 실측과 비교하면 10 kHz–1 MHz에서 1.5–2.5 dB 낙관적입니다.
실제 보드에서는 위 실측 행에 가까운 값(약 −101 / −104 / −116.5 dBc/Hz, 지터 50–55 fs)을 기대하는 것이 안전합니다 (4장).</p>
</section>

<div class="sheet">{sch_svg}</div>

<section>
<h2><span>1</span>PFD 주파수 선정</h2>
<p>PLL의 대역 내 잡음은 데이터시트 6.5절 각주 (5)의 식으로 계산합니다. 평탄 성분은 PFD 주파수가 2배가 될 때마다 3 dB 좋아지고,
1/f 성분은 PFD와 무관합니다. 출력은 VCO 더블러 뒤이므로 6 dB를 더합니다.</p>
<div class="eq">PLL_flat    = −236 + 20·log(fVCO / fPD) + 10·log(fPD)                [dBc/Hz]
PLL_flicker = −129 + 20·log(fVCO / 1 GHz) − 10·log(offset / 10 kHz)  [dBc/Hz]
fPD = fOSC × OSC_2X × MULT / (PLL_R_PRE × PLL_R),   fVCO = 18825 / 2 = 9412.5 MHz</div>

<table>
<tr><th class="num">fPD</th><th>기준 경로 설정</th><th>N</th><th>모드</th><th class="num">평탄 잡음 @18.825 GHz<br>(dBc/Hz)</th><th>판정</th></tr>
{PFD_ROWS}
</table>
<p class="note">* MULT 사용 시의 FOM 열화는 데이터시트에 수치가 없어 반영하지 않은 이상값입니다. 실제로는 이보다 나쁩니다.</p>

<ul>
<li><b>200 MHz가 최적입니다.</b> OSC_2X 더블러는 잡음을 거의 더하지 않고(7.3.2.1) 입력 200 MHz까지 쓸 수 있습니다.
데이터시트의 16–20 GHz 대표 특성(Fig. 10–14)도 모두 fOSC 100 MHz, fPD 200 MHz 조건입니다.</li>
<li><b>233 · 250 MHz</b>는 MULT가 필요한데, MULT는 더블러와 달리 PLL FOM을 열화시키고(7.3.2.3) 더블러와 동시에 쓸 수 없습니다(7.3.2).
이론상 이득이 0.7–1 dB뿐이어서 얻는 것이 없습니다.</li>
<li><b>기준 신호 조건:</b> 더블러는 상승 · 하강 에지를 모두 쓰므로 듀티 50 %의 사인파(또는 구형파)가 필요합니다. 듀티가 어긋나면 100 MHz 오프셋에 스퍼가 생깁니다.</li>
</ul>

<h3>정수 모드 검토</h3>
<p>정수 모드가 되려면 fPD가 fVCO의 약수여야 합니다. 9412.5 MHz = 12.5 MHz × 3 × 251 (251은 소수)이므로,
100 MHz 기준에서 정수 N이 되는 가장 높은 fPD는 37.5 MHz(N = 251), 그다음이 12.5 MHz(N = 753)입니다. 37.5 MHz는 MULT = 3이 필요한데 MULT 출력이 150 MHz가 되어
규격 범위(180–250 MHz)를 벗어납니다. 남는 선택은 12.5 MHz이고, 그 결과는 아래와 같습니다.</p>
<table>
<tr><th>구성</th><th class="num">루프 대역폭</th><th class="num">10 kHz</th><th class="num">100 kHz</th><th class="num">1 MHz</th><th class="num">지터 (1 kHz–100 MHz)</th></tr>
{CMP_ROWS}
</table>
<figure class="pb"><img src="chart_pfd.svg"><figcaption>그림 1. PFD 구성별 출력 위상잡음. 100 MHz · 12.5 MHz 구성은 같은 필터 형태를 해당 N에 맞게 환산했고, 정수 모드는 지터가 최소가 되는 대역폭({khz(CI['fc'])})으로 다시 잡았습니다.</figcaption></figure>
<p>정수 모드는 100 kHz 오프셋에서 약 {abs(CI['spots']['100000'] - M['spots']['100000']):.0f} dB 손해이고, PFD 스퍼가 12.5 MHz 오프셋에 생기므로
스퍼 위치 면에서도 분수 1/16 구성보다 나을 것이 없습니다. 정수 모드가 꼭 필요하다면 기준 주파수를 바꿔야 합니다
(예: 약 100.133 MHz = 9412.5 MHz / 94 → 더블러 후 fPD 200.266 MHz, N = 47).</p>
</section>

<section>
<h2><span>2</span>SDM 잡음 · 정수 경계 스퍼 검토</h2>
<p>분수 모드에서 걱정하신 두 가지를 N = 47 + 1/16 구성에서 각각 확인했습니다.</p>
<div class="cols">
<div>
<h3>SDM 양자화 잡음</h3>
<p>분모가 16이면 MASH 변조기의 상태가 32 PFD 주기(6.25 MHz)마다 정확히 되풀이됩니다. 출력이 주기 신호이므로
큰 분모에서 나타나는 광대역 잡음 언덕은 생기지 않고, 에너지는 6.25 MHz 배수의 이산 스퍼에만 모입니다.</p>
<p>등가 분수(2/32, 1000/16000 등)로 바꿔도 시드가 0이면 시퀀스는 같습니다. 분모는 16 그대로 두는 것이 좋습니다.</p>
</div>
<div>
<h3>정수 경계 스퍼 (IBS)</h3>
<p>IBS 오프셋은 fVCO와 가장 가까운 fPD 정수배의 거리입니다: 9412.5 − 47 × 200 = <b>12.5 MHz</b>.
루프 대역폭 {khz(M['fc'])}의 약 {12.5e6 / M['fc']:.0f}배이며, 선정한 루프필터의 폐루프 감쇠량은
6.25 MHz에서 {n(M['H']['6.25e+06'])} dB, 12.5 MHz에서 {n(M['H']['1.25e+07'])} dB입니다.</p>
<p>기준 100 MHz에 대해서도 9412.5 mod 100 = 12.5 MHz, 출력 기준 18825 mod 100 = 25 MHz로 모두 대역 밖입니다.</p>
</div>
</div>

<h3>MASH 차수별 이론 스퍼 (18.825 GHz 출력, 선정 루프필터 통과 후)</h3>
<table>
<tr><th>MASH</th><th class="num">반복 주기</th><th class="num">3.125 MHz</th><th class="num">6.25 MHz</th><th class="num">12.5 MHz</th><th class="num">25 MHz</th><th class="num">최대 스퍼 (dBc)</th><th class="num">PFD_DLY_SEL</th><th>비고</th></tr>
{MASH_ROWS}
</table>
<p class="note">이상적인 MASH 1-1-1 구조와 선형 PFD/차지펌프를 가정해 분주기 위상 오차의 스펙트럼을 구하고 폐루프 전달함수와 더블러(+6 dB)를 적용한 값입니다.
단위 dBc. PFD_DLY_SEL은 Table 2(fVCO ≤ 10 GHz) 기준.</p>

<div class="box">
<p><b>권장:</b> MASH_ORDER = 3, PFD_DLY_SEL = 3으로 시작합니다. 4차(fPD ≤ 240 MHz, N ≥ 44 조건 충족)는 이론상 스퍼가 약 10 dB 더 낮으므로
보드에서 6.25 · 12.5 MHz 스퍼와 대역 내 잡음을 함께 비교해 고정하십시오. 레지스터만 바꾸면 되고 회로 변경은 없습니다. MASH_SEED도 같은 방법으로 조정할 수 있습니다.</p>
</div>

<h3 class="pb">한계와 실측 포인트</h3>
<ul>
<li>위 값은 변조기에서 생기는 성분만 다룹니다. 실제 정수 경계 스퍼는 VCO–PFD–기준 신호 사이의 결합(전원 · 접지 · 기판)에 좌우되어 이론값보다 클 수 있으므로 실측이 필요합니다.</li>
<li>스퍼가 문제 되면 전원 핀별 페라이트 비드(데이터시트 9장), 기준 신호 레벨과 슬루율 확보(8.1.2), 루프 대역폭 축소(3장의 협대역 대안)를 차례로 적용합니다.</li>
<li>VCO 더블러 출력에는 9.4125 GHz(1/2 고조파)가 약 −16 dBc(Fig. 61, DBLR_IBIAS_CTRL1 = 3115) 남습니다. 위상잡음과는 무관하지만 후단에 영향을 주면 출력 필터 FL1을 실장하십시오.</li>
</ul>
</section>

<section>
<h2><span>3</span>루프필터 설계</h2>
<div class="cols">
<div>
<h3>설계 입력</h3>
<table>
<tr><th>항목</th><th class="num">값</th><th>출처</th></tr>
<tr><td>차지펌프 전류 K<sub>PD</sub></td><td class="num">15 mA</td><td class="dim nw">CPG = 7</td></tr>
<tr><td>VCO 이득 K<sub>VCO</sub></td><td class="num">{I['kvco'] / 1e6:.1f} MHz/V</td><td class="dim">Table 7 보간 (VCO2)</td></tr>
<tr><td>N</td><td class="num">47.0625</td><td class="dim">9412.5 / 200</td></tr>
<tr><td>VCO 입력 용량</td><td class="num">70 pF</td><td class="dim">Fig. 63</td></tr>
<tr><td class="nw">Vtune 핀 캐패시터</td><td class="num">≥ 1.5 nF</td><td class="dim nw">Fig. 63</td></tr>
</table>
</div>
<div>
<h3>선정 값과 결과</h3>
<table>
<tr><th>부품</th><th class="num">값</th><th>비고</th></tr>
<tr class="pick"><td>C1_LF</td><td class="num">1.5 nF</td><td class="dim">C0G, CPout 핀 근접</td></tr>
<tr class="pick"><td>R2_LF</td><td class="num">62 Ω</td><td class="dim">1 %</td></tr>
<tr class="pick"><td>C2_LF</td><td class="num">100 nF</td><td class="dim">C0G (또는 PPS 필름)</td></tr>
<tr class="pick"><td>R3_LF</td><td class="num">47 Ω</td><td class="dim">1 %</td></tr>
<tr class="pick"><td>C3_LF</td><td class="num">1.5 nF</td><td class="dim">C0G, Vtune 핀 최근접</td></tr>
</table>
</div>
</div>
<div class="eq">G(s) = K_PD · K_VCO · Z(s) / (N · s)
Z(s) = (1 + s·R2·C2) / ( s · (A0 + A1·s + A2·s²) )
A0 = C1 + C2 + C3,  A1 = C2·R2·(C1 + C3) + C3·R3·(C1 + C2),  A2 = C1·C2·C3·R2·R3   (C3 = C3_LF + 70 pF)</div>
<table>
<tr><th class="num">루프 대역폭</th><th class="num">위상여유</th><th class="num">이득여유</th><th class="num">폐루프 피킹</th><th class="num">영점 1/(2π·R2·C2)</th><th class="num">|H| @ 6.25 MHz</th><th class="num">|H| @ 12.5 MHz</th><th class="num">|H| @ 200 MHz</th></tr>
<tr><td class="num"><b>{khz(M['fc'], 1)}</b></td><td class="num"><b>{M['pm']:.1f}°</b></td><td class="num">{M['gm']:.1f} dB</td><td class="num">{M['peaking']:.2f} dB</td>
<td class="num">{khz(M['fz'], 1)}</td><td class="num">{n(M['H']['6.25e+06'])} dB</td><td class="num">{n(M['H']['1.25e+07'])} dB</td><td class="num">{n(M['H']['2e+08'])} dB</td></tr>
</table>

<h3>대역폭을 {M['fc'] / 1e3:.0f} kHz로 잡은 이유</h3>
<p>PLL 잡음과 VCO 잡음이 만나는 지점은 350–400 kHz 부근이어서, 지터만 보면 그 근처가 최소입니다. 그러나 대역폭을 넓힐수록
6.25 · 12.5 MHz 분수 스퍼의 감쇠가 줄어듭니다. {M['fc'] / 1e3:.0f} kHz는 최소 지터 대비 약 {M['jit_1k_100M'] - A['wide']['jit_1k_100M']:.0f} fs만 내주고
12.5 MHz 감쇠를 {abs(M['H']['1.25e+07'] - A['wide']['H']['1.25e+07']):.0f} dB 더 얻는 절충점이며, 말씀하신 200 kHz 이상 조건도 만족합니다.</p>
<figure><img src="chart_sweep.svg"><figcaption>그림 2. 선정 필터의 형태를 유지한 채 대역폭만 바꿨을 때의 지터(왼쪽)와 12.5 MHz 감쇠량(오른쪽).</figcaption></figure>

<h3 class="pb">대안 필터 (같은 풋프린트에서 값만 교체)</h3>
<table>
<tr><th>구분</th><th class="num">C1</th><th class="num">R2</th><th class="num">C2</th><th class="num">R3</th><th class="num">C3</th><th class="num">대역폭</th><th class="num">위상여유</th><th class="num">지터</th><th class="num">100 kHz<br>(dBc/Hz)</th><th class="num">|H| @<br>12.5 MHz</th></tr>
{ALT_ROWS}
</table>

<div class="cols">
<div>
<h3>루프 이득 편차에 대한 여유</h3>
<table>
<tr><th class="num">K<sub>VCO</sub>·K<sub>PD</sub> 편차</th><th class="num">대역폭</th><th class="num">위상여유</th></tr>
{TOL_ROWS}
</table>
<p class="note">VCO 이득과 차지펌프 전류가 ±25 % 벗어나도 위상여유 55° 이상을 유지합니다.</p>
</div>
<div>
<h3>모델 검증</h3>
<p>데이터시트 Fig. 63의 조건(8 GHz, N = 40, K<sub>VCO</sub> 91.28 MHz/V, K<sub>PD</sub> 12.5 mA, Fig. 62 부품값)을 같은 계산식에 넣으면
<b>286.76 kHz / 65.0°</b>가 나옵니다. TI PLLatinum Sim 화면의 286.76 kHz / 64.6°와 일치하므로, 이 문서의 대역폭 · 위상여유 계산은 TI 도구와 같은 결과를 낸다고 볼 수 있습니다.</p>
</div>
</div>
<figure><img src="chart_bode.svg"><figcaption>그림 3. 선정 필터의 개루프 이득과 위상.</figcaption></figure>
</section>

<section class="pb">
<h2><span>4</span>위상잡음 예측</h2>
<figure><img src="chart_pn.svg"><figcaption>그림 4. 18.825 GHz 출력의 위상잡음 예측. 대역폭 안쪽은 PLL, 바깥쪽은 VCO가 지배하고 10 MHz 이상은 더블러 잡음 바닥(−148 dBc/Hz)에 수렴합니다.</figcaption></figure>
<table class="tight">
<tr><th>오프셋</th><th class="num">합계 (dBc/Hz)</th><th class="num">PLL</th><th class="num">VCO</th><th class="num">기준 신호</th><th class="num">루프필터 저항</th></tr>
{PN_ROWS}
</table>
<table>
<tr><th>적분 구간</th><th class="num">1 kHz – 100 MHz</th><th class="num">10 kHz – 20 MHz</th><th class="num">100 Hz – 100 MHz</th></tr>
<tr><td>RMS 지터 (모델)</td><td class="num"><b>{M['jit_1k_100M']:.1f} fs</b></td><td class="num">{M['jit_10k_20M']:.1f} fs</td><td class="num">{M['jit_100_100M']:.1f} fs</td></tr>
</table>

<div class="cols w46">
<div>
<h3>기준 신호 조건</h3>
<p>기준 신호 위상잡음은 출력에서 20·log(18825 / 100) = 45.5 dB 커집니다. 결과에 영향을 주지 않으려면 PLL 등가 입력잡음보다 6 dB 이상 낮아야 합니다.</p>
<table>
<tr><th>오프셋</th><th class="num">가정값</th><th class="num">PLL 등가 입력잡음</th><th class="num">기준 신호 요구</th></tr>
{REF_ROWS}
</table>
<p class="note">단위 dBc/Hz @ 100 MHz. 가정값은 저잡음 OCXO급(100 Hz에서 −125)이며, 실제 기준원 값으로 바꿔 확인해야 합니다.</p>
</div>
<div>
<h3>데이터시트 실측과의 대조</h3>
<p>데이터시트 Fig. 12(18 GHz) · Fig. 13(19 GHz)는 같은 조건(fOSC 100 MHz, fPD 200 MHz, 더블러 출력)의 실측입니다.</p>
<table>
<tr><th>출력</th><th class="num">10 kHz</th><th class="num">100 kHz</th><th class="num">1 MHz</th><th class="num">10 MHz</th><th class="num">지터*</th></tr>
<tr><td class="nw">실측 18 GHz</td><td class="num">−100.9</td><td class="num">−104.1</td><td class="num">−116.5</td><td class="num">−140.5</td><td class="num">52.6 fs</td></tr>
<tr><td class="nw">실측 19 GHz</td><td class="num">−101.5</td><td class="num">−104.7</td><td class="num">−115.9</td><td class="num">−140.2</td><td class="num">54.7 fs</td></tr>
<tr><td class="dim nw">모델 18 GHz</td><td class="num dim">−102.8</td><td class="num dim">−105.6</td><td class="num dim">−118.9</td><td class="num dim">−140.3</td><td class="num dim">48.2 fs</td></tr>
</table>
<p class="note">* 100 Hz – 100 MHz. 모델이 1.5–2.5 dB 낙관적이므로, 18.825 GHz에서의 실제 값은 실측 행 수준으로 예상합니다.</p>
</div>
</div>
</section>

<section class="pb">
<h2><span>5</span>레지스터 설정</h2>
<p>이 설계에서 값이 정해지는 필드입니다. 16진 값은 데이터시트 Table 24의 비트 배치(고정 비트 포함)로 계산한 24비트 워드(주소 + 데이터)이며,
나머지 레지스터는 Table 24의 고정값을 그대로 씁니다. TICS Pro로 전체 맵을 만든 뒤 아래 필드를 대조하는 방법을 권합니다.</p>
<table class="tight">
<tr><th>레지스터</th><th>워드</th><th>필드 설정</th><th>근거</th></tr>
{REG_ROWS}
</table>
<div class="cols">
<div>
<h3>VCO 캘리브레이션 시작값</h3>
<table>
<tr><th>필드</th><th>기본 (no assist)</th><th>부분 지원 (옵션)</th></tr>
<tr><td>VCO_SEL</td><td class="mono">7 · {reg(20, 0xC048 | (7 << 11))}</td><td class="mono">2 · {reg(20, 0xC048 | (2 << 11))}</td></tr>
<tr><td>VCO_DACISET_STRT</td><td class="mono">300 · {reg(17, 300)}</td><td class="mono">282 · {reg(17, 282)}</td></tr>
<tr><td>VCO_CAPCTRL_STRT</td><td class="mono">183 · {reg(78, (183 << 1) | 1)}</td><td class="mono">64 · {reg(78, (64 << 1) | 1)}</td></tr>
</table>
<p class="note">워드는 순서대로 R20 · R17 · R78입니다. 부분 지원 값은 Table 6(VCO2: 8600–9800 MHz)에 9412.5 MHz를 넣어 계산했습니다. 단일 주파수 고정 운용이면 기본값으로 충분합니다.</p>
</div>
<div>
<h3>프로그래밍 순서 (7.5.1)</h3>
<ul>
<li>전원 인가 후 기준 신호가 들어온 상태에서 진행합니다. VCO 캘리브레이션이 기준 신호를 클럭으로 씁니다.</li>
<li>RESET = 1 → RESET = 0</li>
<li>R78부터 R0까지 역순으로 기록</li>
<li>10 ms 대기 후 FCAL_EN = 1로 R0를 한 번 더 기록</li>
</ul>
</div>
</div>
</section>

<section class="pb">
<h2><span>6</span>부품표와 실장 확인 사항</h2>
<table>
<tr><th style="width:17%">부품 번호</th><th style="width:19%">값</th><th>사양 · 비고</th></tr>
<tr><td>U1</td><td>LMX2595RHAR</td><td class="dim">VQFN-40, 3.3 V 단일 전원, 약 340 mA</td></tr>
<tr class="pick"><td>C1_LF, C3_LF</td><td>1.5 nF</td><td class="dim">C0G(NP0) 5 %. C1_LF는 CPout, C3_LF는 Vtune 핀 바로 옆</td></tr>
<tr class="pick"><td>C2_LF</td><td>100 nF</td><td class="dim">C0G(NP0) 또는 PPS 필름. X7R은 압전 · 전압 의존성 때문에 피함</td></tr>
<tr class="pick"><td>R2_LF / R3_LF</td><td>62 Ω / 47 Ω</td><td class="dim">박막 1 %</td></tr>
<tr><td>R10, R11</td><td>49.9 Ω</td><td class="dim">기준 입력 종단 (OSCinP 측, OSCinM 측)</td></tr>
<tr><td>C10, C11</td><td>0.1 µF</td><td class="dim">OSCin AC 결합. 핀 바로 앞에 배치</td></tr>
<tr><td>R12</td><td>10 kΩ</td><td class="dim">CE 풀업 (MCU로 제어하면 생략)</td></tr>
<tr><td>R20, R21</td><td>50 Ω</td><td class="dim">출력 풀업, 고주파 박막 (Table 41 예: Vishay FC0402E50R0BST1)</td></tr>
<tr><td>C20, C21</td><td>10 nF</td><td class="dim">광대역 DC 블록 (Table 41 예: ATC 520L103KT16T)</td></tr>
<tr><td>R22</td><td>50 Ω</td><td class="dim">RFoutAM 종단 (Table 41 예: ATC 504L50R0FTNCFT)</td></tr>
<tr><td>L1 / C22</td><td>18 nH / 0.01 µF</td><td class="dim">출력 풀업 전원 필터 (Fig. 62와 동일)</td></tr>
<tr><td>R23, R24</td><td>50 Ω</td><td class="dim">미사용 출력 B 풀업</td></tr>
<tr><td>FL1</td><td>HPF 또는 BPF</td><td class="dim">옵션. 9.4125 GHz 1/2 고조파 제거용</td></tr>
<tr><td>C30–C34 / C35</td><td>1 µF / 0.1 µF</td><td class="dim">Vcc 핀 디커플링 (VccDIG, VccCP, VccMASH, VccVCO, VccVCO2 / VccBUF)</td></tr>
<tr><td>C40, C42, C45</td><td>1 µF</td><td class="dim">VregIN, VbiasVCO2, VregVCO</td></tr>
<tr><td>C41, C43, C44, C46</td><td>10 µF</td><td class="dim">VbiasVCO, VrefVCO, VrefVCO2, VbiasVARAC</td></tr>
<tr><td>FB1–FB3</td><td>600 Ω @100 MHz</td><td class="dim">전원 분리용 페라이트 비드. 옵션 (0 Ω 대체 가능)</td></tr>
<tr><td>C50–C52</td><td>10 µF</td><td class="dim">전원 레일별 벌크 캐패시터</td></tr>
<tr><td>J1 / J2</td><td>SMA / 2.92 mm</td><td class="dim">J2는 18.825 GHz 대응 커넥터</td></tr>
</table>

<div class="cols">
<div>
<h3>레이아웃</h3>
<ul>
<li>DAP는 다수의 비아로 접지하고, GND 핀은 패키지 아래에서 DAP로 연결</li>
<li>OSCinP / OSCinM 배선과 부품 배치를 대칭으로</li>
<li>출력 풀업은 핀에 최대한 가깝게, P · M 양쪽 동일 부품. RFoutAM 쪽은 비아로 뒷면에 내려 같은 부하를 구성해도 됨</li>
<li>Vtune 핀 옆에 C3_LF를 두고, 필요하면 나머지 필터와 떨어뜨려 배치</li>
<li>RF 선로는 RO4003C급 저손실 기판의 50 Ω 선로</li>
</ul>
</div>
<div>
<h3>출력 레벨</h3>
<ul>
<li>싱글엔드 출력은 약 −3 dBm (25 °C, OUTA_PWR = 20, 저항 풀업, Fig. 25). 85 °C에서는 약 −6 dBm</li>
<li>OUTA_PWR = 31은 전력이 조금 높지만 잡음 바닥은 20이 낮음 (Table 11)</li>
<li>더 큰 레벨이 필요하면 FL1 뒤에 증폭기를 추가</li>
</ul>
<h3>이 문서의 가정</h3>
<ul>
<li>기준 신호 위상잡음은 가정값 (4장)</li>
<li>스퍼 수치는 이론값이며 실측으로 확인 필요 (2장)</li>
</ul>
</div>
</div>
</section>
</body></html>
"""

html_path = os.path.join(BUILD, "report.html")
open(html_path, "w", encoding="utf-8").write(HTML)

JS = r"""
const { chromium } = require('playwright');
(async () => {
  const [,, src, out] = process.argv;
  const b = await chromium.launch();
  const p = await b.newPage();
  await p.goto('file://' + src);
  await p.evaluate(() => document.fonts.ready);
  await p.waitForTimeout(400);
  await p.pdf({ path: out, preferCSSPageSize: true, printBackground: true });
  await b.close();
})();
"""
js_path = os.path.join(BUILD, "print.js")
open(js_path, "w").write(JS)
subprocess.run(["node", js_path, html_path, OUT_PDF], check=True)
print("wrote", OUT_PDF)
