"""Draws the LMX2595 peripheral-circuit schematic as an SVG string (no external deps).

Coordinates: 5 units per mm on an A4-landscape sheet (1485 x 1050 units).
"""

INK = "#1b1b1b"
INK2 = "#5a5a5a"
ACC = "#1757ac"          # net names / key values
PANEL = "#f4f7fb"
PANEL_EDGE = "#c9d6e6"
KEY = "#fff6dd"          # highlight for the loop filter (main deliverable)
KEY_EDGE = "#e3c66a"
FONT = "NanumGothic, 'Nanum Gothic', sans-serif"


class Sch:
    def __init__(self, w=1485, h=1050):
        self.w, self.h = w, h
        self.o = []

    # ------------------------------------------------------------ primitives
    def line(self, x1, y1, x2, y2, sw=1.7, color=INK, dash=None):
        d = f' stroke-dasharray="{dash}"' if dash else ""
        self.o.append(f'<line x1="{x1:.1f}" y1="{y1:.1f}" x2="{x2:.1f}" y2="{y2:.1f}" stroke="{color}" '
                      f'stroke-width="{sw}" stroke-linecap="round"{d}/>')

    def wire(self, *pts):
        p = " ".join(f"{x:.1f},{y:.1f}" for x, y in pts)
        self.o.append(f'<polyline points="{p}" fill="none" stroke="{INK}" stroke-width="1.7" '
                      f'stroke-linecap="round" stroke-linejoin="round"/>')

    def dot(self, x, y):
        self.o.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="3.2" fill="{INK}"/>')

    def text(self, x, y, s, size=11.5, anchor="start", weight="normal", fill=INK, rot=None, style=""):
        tr = f' transform="rotate({rot} {x:.1f} {y:.1f})"' if rot is not None else ""
        self.o.append(f'<text x="{x:.1f}" y="{y:.1f}" font-family="{FONT}" font-size="{size}" '
                      f'text-anchor="{anchor}" font-weight="{weight}" fill="{fill}"{tr} {style}>{s}</text>')

    def rect(self, x, y, w, h, fill="none", stroke=INK, sw=1.7, rx=0, dash=None):
        d = f' stroke-dasharray="{dash}"' if dash else ""
        self.o.append(f'<rect x="{x:.1f}" y="{y:.1f}" width="{w:.1f}" height="{h:.1f}" rx="{rx}" fill="{fill}" '
                      f'stroke="{stroke}" stroke-width="{sw}"{d}/>')

    def panel(self, x, y, w, h, title, key=False):
        self.rect(x, y, w, h, fill=KEY if key else PANEL, stroke=KEY_EDGE if key else PANEL_EDGE, sw=1.2, rx=8)
        if title:
            self.text(x + 10, y + 17, title, size=12, weight="bold", fill="#7a5b00" if key else ACC)

    # ------------------------------------------------------------ symbols
    def gnd(self, x, y):
        """Ground symbol hanging below (x, y)."""
        for i, hw in enumerate((11, 7, 3)):
            self.line(x - hw, y + i * 4.5, x + hw, y + i * 4.5, sw=1.8)

    def vcc(self, x, y, name, side="right"):
        """Supply flag: bar at (x, y) with the wire arriving from below."""
        self.line(x - 10, y, x + 10, y, sw=2.2, color=ACC)
        if side == "right":
            self.text(x + 14, y + 4, name, size=11, weight="bold", fill=ACC)
        elif side == "left":
            self.text(x - 14, y + 4, name, size=11, weight="bold", fill=ACC, anchor="end")
        else:
            self.text(x, y - 6, name, size=11, weight="bold", fill=ACC, anchor="middle")

    def _zig_h(self, x, y, n=6, L=36, a=5.5):
        pts = [(x, y)]
        step = L / n
        for i in range(n):
            pts.append((x + step * (i + 0.5), y + (a if i % 2 else -a)))
        pts.append((x + L, y))
        return pts

    def res_h(self, x1, x2, y, ref="", val="", above=True, dy=0):
        L = 36
        xm = (x1 + x2) / 2
        self.wire((x1, y), (xm - L / 2, y))
        self.wire(*self._zig_h(xm - L / 2, y))
        self.wire((xm + L / 2, y), (x2, y))
        ty = y - 11 + dy if above else y + 20 + dy
        if ref or val:
            self.label(xm, ty, ref, val, anchor="middle")

    def res_v(self, x, y1, y2, ref="", val="", side="right", dx=0):
        L = 36
        ym = (y1 + y2) / 2
        self.wire((x, y1), (x, ym - L / 2))
        pts = [(y, xx) for xx, y in self._zig_h(ym - L / 2, x)]
        self.wire(*pts)
        self.wire((x, ym + L / 2), (x, y2))
        if ref or val:
            if side == "right":
                self.label2(x + 12 + dx, ym, ref, val, anchor="start")
            else:
                self.label2(x - 12 + dx, ym, ref, val, anchor="end")

    def cap_v(self, x, y1, y2, ref="", val="", side="right", dx=0):
        ym = (y1 + y2) / 2
        self.wire((x, y1), (x, ym - 3))
        self.line(x - 10, ym - 3, x + 10, ym - 3, sw=2.2)
        self.line(x - 10, ym + 3, x + 10, ym + 3, sw=2.2)
        self.wire((x, ym + 3), (x, y2))
        if ref or val:
            if side == "right":
                self.label2(x + 15 + dx, ym, ref, val, anchor="start")
            else:
                self.label2(x - 15 + dx, ym, ref, val, anchor="end")

    def cap_h(self, x1, x2, y, ref="", val="", above=True, dy=0):
        xm = (x1 + x2) / 2
        self.wire((x1, y), (xm - 3, y))
        self.line(xm - 3, y - 10, xm - 3, y + 10, sw=2.2)
        self.line(xm + 3, y - 10, xm + 3, y + 10, sw=2.2)
        self.wire((xm + 3, y), (x2, y))
        ty = y - 15 + dy if above else y + 24 + dy
        if ref or val:
            self.label(xm, ty, ref, val, anchor="middle")

    def ind_h(self, x1, x2, y, ref="", val="", above=True):
        n, r = 4, 5
        L = 2 * r * n
        xm = (x1 + x2) / 2
        xs = xm - L / 2
        self.wire((x1, y), (xs, y))
        d = f"M {xs:.1f} {y:.1f} " + " ".join(f"a {r} {r} 0 0 1 {2 * r} 0" for _ in range(n))
        self.o.append(f'<path d="{d}" fill="none" stroke="{INK}" stroke-width="1.8"/>')
        self.wire((xs + L, y), (x2, y))
        if ref or val:
            self.label(xm, y - 11 if above else y + 20, ref, val, anchor="middle")

    def fb_v(self, x, y1, y2, ref="", val="", side="right"):
        ym = (y1 + y2) / 2
        self.wire((x, y1), (x, ym - 15))
        self.rect(x - 6, ym - 15, 12, 30, fill="#d9d9d9", sw=1.5)
        self.wire((x, ym + 15), (x, y2))
        if ref or val:
            self.label2(x + 13 if side == "right" else x - 13, ym, ref, val,
                        anchor="start" if side == "right" else "end")

    def coax(self, x, y, side="left"):
        """Coax connector centred at (x, y); signal pin at centre, shell grounded below."""
        self.o.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="10" fill="white" stroke="{INK}" stroke-width="1.8"/>')
        self.o.append(f'<circle cx="{x:.1f}" cy="{y:.1f}" r="3" fill="{INK}"/>')
        self.wire((x, y + 10), (x, y + 24))
        self.gnd(x, y + 24)

    def label(self, x, y, ref, val, anchor="middle"):
        """Single-line 'REF value' label."""
        if ref and val:
            self.o.append(
                f'<text x="{x:.1f}" y="{y:.1f}" font-family="{FONT}" font-size="11.5" text-anchor="{anchor}">'
                f'<tspan font-weight="bold" fill="{INK}">{ref}</tspan>'
                f'<tspan fill="{INK2}" dx="5">{val}</tspan></text>')
        else:
            self.text(x, y, ref or val, anchor=anchor, weight="bold" if ref else "normal",
                      fill=INK if ref else INK2)

    def label2(self, x, y, ref, val, anchor="start"):
        """Two-line label (ref above value), vertically centred on y."""
        if ref and val:
            self.text(x, y - 2, ref, anchor=anchor, weight="bold")
            self.text(x, y + 11, val, anchor=anchor, fill=INK2)
        else:
            self.text(x, y + 4, ref or val, anchor=anchor, weight="bold" if ref else "normal",
                      fill=INK if ref else INK2)

    def flag(self, x, y, s, side="left", w=None):
        """Off-sheet net flag; the wire attaches at (x, y)."""
        w = w or (len(s) * 6.6 + 18)
        h = 9
        if side == "left":      # flag body extends to the left of (x, y)
            pts = [(x, y), (x - 8, y - h), (x - w, y - h), (x - w, y + h), (x - 8, y + h)]
            tx, anchor = x - 12, "end"
        else:
            pts = [(x, y), (x + 8, y - h), (x + w, y - h), (x + w, y + h), (x + 8, y + h)]
            tx, anchor = x + 12, "start"
        p = " ".join(f"{a:.1f},{b:.1f}" for a, b in pts)
        self.o.append(f'<polygon points="{p}" fill="white" stroke="{ACC}" stroke-width="1.4"/>')
        self.text(tx, y + 4, s, size=10.5, anchor=anchor, fill=ACC, weight="bold")

    def svg(self):
        return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {self.w} {self.h}" '
                f'width="100%" preserveAspectRatio="xMidYMid meet">' + "".join(self.o) + "</svg>")


def build(d):
    """d: dict of display strings for the design values."""
    s = Sch()
    s.rect(14, 14, s.w - 28, s.h - 28, sw=1.4, stroke="#8a8a8a")

    # ================================================================= IC body
    X0, X1, Y0, Y1 = 540, 920, 300, 880
    s.rect(X0, Y0, X1 - X0, Y1 - Y0, fill="#fffdf4", sw=2.2)
    cx = (X0 + X1) / 2
    s.text(cx, 566, "U1", size=20, anchor="middle", weight="bold")
    s.text(cx, 589, "LMX2595RHAR", size=15, anchor="middle", weight="bold")
    s.text(cx, 607, "VQFN-40 (6 × 6 mm)", size=11, anchor="middle", fill=INK2)
    s.text(cx, 633, f"fVCO {d['fvco']} (VCO2 코어)", size=11, anchor="middle", fill=ACC)
    s.text(cx, 648, f"→ VCO 더블러 ×2 → {d['fout']}", size=11, anchor="middle", fill=ACC)

    def pin_l(y, num, name):
        s.wire((X0 - 28, y), (X0, y))
        s.text(X0 - 5, y - 4, str(num), size=9.5, anchor="end", fill=INK2)
        s.text(X0 + 8, y + 4, name, size=11.5)
        return X0 - 28

    def pin_r(y, num, name):
        s.wire((X1, y), (X1 + 28, y))
        s.text(X1 + 5, y - 4, str(num), size=9.5, fill=INK2)
        s.text(X1 - 8, y + 4, name, size=11.5, anchor="end")
        return X1 + 28

    def pin_t(x, num, name):
        s.wire((x, Y0 - 26), (x, Y0))
        s.text(x - 4, Y0 - 6, str(num), size=9.5, anchor="end", fill=INK2)
        s.text(x + 4, Y0 + 8, name, size=11.5, anchor="end", rot=-90)
        return Y0 - 26

    def pin_b(x, num, name):
        s.wire((x, Y1), (x, Y1 + 26))
        if num != "":
            s.text(x - 4, Y1 + 14, str(num), size=9.5, anchor="end", fill=INK2)
        s.text(x + 4, Y1 - 8, name, size=11.5, anchor="start", rot=-90)
        return Y1 + 26

    # ================================================================= power distribution (top-left)
    s.panel(40, 36, 470, 204, "전원 분배  ·  +3.3 V 단일 전원 (3.15–3.45 V, 약 340 mA)")
    yb = 86
    s.wire((70, yb), (420, yb))
    s.line(60, yb, 80, yb, sw=2.2, color=ACC)
    s.text(58, yb - 9, "+3V3 (저잡음)", size=11, weight="bold", fill=ACC)
    for i, (x, fb, cap, net) in enumerate(((150, "FB1", "C50", "VCC_PLL"), (285, "FB2", "C51", "VCC_VCO"),
                                           (420, "FB3", "C52", "VCC_RF"))):
        if i < 2:
            s.dot(x, yb)
        s.fb_v(x, yb, 152, fb, "600 Ω@100 MHz", side="left")
        s.dot(x, 152)
        s.wire((x, 152), (x + 26, 152))
        s.flag(x + 26, 152, net, side="right")
        s.cap_v(x, 152, 198, cap, "10 µF", side="left")
        s.gnd(x, 198)
    s.text(50, 231, "페라이트 비드는 스퍼 저감용 옵션(0 Ω 대체 가능) — 데이터시트 9장", size=10, fill=INK2)

    # ================================================================= top pins: supplies
    tops = [(572, 7, "VccDIG", "C30", "1 µF"), (636, 11, "VccCP", "C31", "1 µF"),
            (700, 15, "VccMASH", "C32", "1 µF"), (764, 37, "VccVCO", "C33", "1 µF"),
            (828, 26, "VccVCO2", "C34", "1 µF"), (892, 21, "VccBUF", "C35", "0.1 µF")]
    yr, yj = 176, 214
    for x, num, name, cref, cval in tops:
        yt = pin_t(x, num, name)
        s.wire((x, yt), (x, yr))
        s.dot(x, yj)
        s.wire((x, yj), (x - 30, yj))
        s.cap_v(x - 30, yj, 256, "", "")
        s.gnd(x - 30, 256)
        s.text(x - 6, yj - 19, cref, size=10.5, anchor="end", weight="bold")
        s.text(x - 6, yj - 7, cval, size=10.5, anchor="end", fill=INK2)
    s.wire((572, yr), (700, yr))
    s.dot(636, yr)
    s.wire((636, yr), (636, yr - 22))
    s.vcc(636, yr - 22, "VCC_PLL", side="top")
    s.wire((764, yr), (828, yr))
    s.wire((796, yr), (796, yr - 22))
    s.dot(796, yr)
    s.vcc(796, yr - 22, "VCC_VCO", side="top")
    s.wire((892, yr), (892, yr - 22))
    s.vcc(892, yr - 22, "VCC_RF", side="top")
    s.text(730, 118, "디커플링 캐패시터는 각 Vcc 핀 바로 옆에 배치", size=10, anchor="middle", fill=INK2)

    # ================================================================= reference input (left-top)
    s.panel(40, 310, 470, 200, "기준 입력  ·  100 MHz 싱글엔드 (OSCinP 구동)")
    yP, yM = 386, 430
    xp = pin_l(yP, 8, "OSCinP")
    pin_l(yM, 9, "OSCinM")
    s.coax(86, yP)
    s.text(66, yP - 34, "J1  REF IN", size=11.5, weight="bold")
    s.text(66, yP - 21, "100 MHz · 50 Ω", size=10.5, fill=INK2)
    s.wire((96, yP), (236, yP))
    s.dot(196, yP)
    s.res_v(196, yP, 456, "R10", "49.9 Ω", side="left")
    s.gnd(196, 456)
    s.cap_h(236, xp, yP, "C10", "0.1 µF", above=True)
    s.cap_h(400, xp, yM, "C11", "0.1 µF", above=False, dy=-2)
    s.wire((400, yM), (300, yM))
    s.res_v(300, yM, 484, "R11", "49.9 Ω", side="left")
    s.gnd(300, 484)
    s.text(338, 482, "사인파 +5…+9 dBm (≤ 2 Vpp)", size=10, fill=INK2)
    s.text(338, 495, "듀티 50 % (OSC_2X 더블러 사용)", size=10, fill=INK2)

    # ================================================================= digital / control (left-mid)
    s.panel(40, 518, 470, 166, "제어 / SPI")
    yCE, yCSB, ySCK, ySDI, yMUX = 544, 574, 604, 634, 664
    for y, num, name in ((yCE, 1, "CE"), (yCSB, 24, "CSB"), (ySCK, 16, "SCK"), (ySDI, 17, "SDI"), (yMUX, 20, "MUXout")):
        pin_l(y, num, name)
    s.res_h(400, 512, yCE, "R12", "10 kΩ", above=True, dy=2)
    s.wire((400, yCE), (372, yCE))
    s.flag(372, yCE, "VCC_PLL", side="left")
    for y, net in ((yCSB, "SPI_CSB"), (ySCK, "SPI_SCK"), (ySDI, "SPI_SDI")):
        s.wire((512, y), (430, y))
        s.flag(430, y, net, side="left")
    s.wire((512, yMUX), (430, yMUX))
    s.flag(430, yMUX, "MUXOUT / LD", side="left")
    s.text(52, yCE + 4, "CE: High = 동작 (GPIO 제어 가능)", size=10.5, fill=INK2)
    s.text(52, yCSB + 4, "MCU SPI · 1.8–3.3 V CMOS", size=10.5, fill=INK2)
    s.text(52, ySCK + 4, "24 bit (R/W + 주소 7 + 데이터 16)", size=10.5, fill=INK2)
    s.text(52, ySDI + 4, "MSB first", size=10.5, fill=INK2)
    s.text(52, yMUX + 4, "Lock Detect / SPI readback", size=10.5, fill=INK2)

    # unused inputs
    s.panel(40, 692, 470, 172, "미사용 입력  ·  GND 처리 (INPIN_IGNORE = 1)")
    ys = (722, 752, 782, 812)
    for y, num, name in zip(ys, (5, 28, 30, 32), ("SYNC", "SysRefReq", "RampClk", "RampDir")):
        pin_l(y, num, name)
        s.wire((512, y), (470, y))
    s.wire((470, ys[0]), (470, 834))
    for y in ys[1:]:
        s.dot(470, y)
    s.gnd(470, 834)
    s.text(52, 756, "위상 동기(SYNC) · SYSREF · 램프 기능을", size=10.5, fill=INK2)
    s.text(52, 771, "쓰지 않으므로 핀을 DAP 접지에 연결", size=10.5, fill=INK2)
    s.text(52, 796, "(데이터시트 10.1 Layout Guidelines)", size=10, fill=INK2)

    # ================================================================= loop filter (right-top)
    s.panel(960, 346, 486, 214, "루프필터  ·  3차 수동", key=True)
    s.text(1110, 363, "C1_LF는 CPout 핀 근접 · 캐패시터는 모두 C0G(NP0)", size=10, fill="#7a5b00")
    yV, yC = 386, 430
    xr = pin_r(yV, 35, "Vtune")
    pin_r(yC, 12, "CPout")
    xa, xb, xc = 1010, 1100, 1300
    s.wire((xr, yC), (xb + 40, yC))
    s.dot(xa, yC)
    s.cap_v(xa, yC, 492, "C1_LF", d["C1"], side="right")
    s.gnd(xa, 492)
    s.dot(xb, yC)
    s.res_v(xb, yC, 480, "R2_LF", d["R2"], side="right")
    s.cap_v(xb, 480, 522, "C2_LF", d["C2"], side="right")
    s.gnd(xb, 522)
    s.res_h(xb + 40, xc, yC, "R3_LF", d["R3"], above=False)
    s.dot(xc, yC)
    s.cap_v(xc, yC, 492, "C3_LF", d["C3"], side="right")
    s.gnd(xc, 492)
    s.wire((xc, yC), (xc, yV), (xr, yV))
    s.text(1315, 496, "Vtune 핀", size=10, fill="#7a5b00")
    s.text(1315, 509, "최근접 배치", size=10, fill="#7a5b00")
    s.text(1160, 549, f"Icp {d['icp']} · 대역폭 {d['fc']} · 위상여유 {d['pm']}", size=11.5, weight="bold", fill="#7a5b00")

    # ================================================================= RF output A (right-mid)
    s.panel(960, 568, 486, 204, "RF 출력 A  ·  싱글엔드 (RFoutAP)")
    yAP, yAM = 612, 734
    ycen = 673
    xr = pin_r(yAP, 23, "RFoutAP")
    pin_r(yAM, 22, "RFoutAM")
    xpu = 1000
    s.wire((xr, yAP), (1176, yAP))
    s.wire((xr, yAM), (1176, yAM))
    s.dot(xpu, yAP)
    s.dot(xpu, yAM)
    s.res_v(xpu, yAP, ycen, "R20", "50 Ω", side="left", dx=2)
    s.res_v(xpu, ycen, yAM, "R21", "50 Ω", side="left", dx=2)
    s.dot(xpu, ycen)
    s.wire((xpu, ycen), (1056, ycen))
    s.dot(1040, ycen)
    s.cap_v(1040, ycen, 712, "", "")
    s.gnd(1040, 712)
    s.text(1055, 698, "C22", size=10.5, weight="bold")
    s.text(1055, 710, "0.01 µF", size=10.5, fill=INK2)
    s.ind_h(1056, 1124, ycen, "L1", "18 nH", above=True)
    s.flag(1124, ycen, "VCC_RF", side="right")
    s.cap_h(1176, 1240, yAP, "C20", "10 nF", above=True)
    s.wire((1240, yAP), (1254, yAP))
    s.rect(1254, yAP - 17, 86, 34, fill="white", sw=1.5, dash="5 3")
    s.text(1297, yAP - 2, "FL1 (옵션)", size=10.5, anchor="middle", weight="bold")
    s.text(1297, yAP + 11, "HPF / BPF", size=10, anchor="middle", fill=INK2)
    s.wire((1340, yAP), (1396, yAP))
    s.coax(1406, yAP)
    s.text(1436, yAP - 32, "J2  RF OUT", size=11.5, weight="bold", anchor="end")
    s.text(1436, yAP - 19, "18.825 GHz · 50 Ω", size=10.5, fill=INK2, anchor="end")
    s.cap_h(1176, 1240, yAM, "C21", "10 nF", above=True)
    s.wire((1240, yAM), (1300, yAM))
    s.res_h(1300, 1376, yAM, "R22", "50 Ω 종단", above=True)
    s.wire((1376, yAM), (1392, yAM), (1392, 744))
    s.gnd(1392, 744)
    s.text(1208, 670, "미사용 측(RFoutAM)도 풀업 · DC 블록 ·", size=10, fill=INK2)
    s.text(1208, 683, "50 Ω 부하를 P측과 대칭으로 구성", size=10, fill=INK2)

    # ================================================================= RF output B (unused)
    s.panel(960, 780, 486, 84, "")
    s.text(1200, 806, "RF 출력 B  ·  미사용", size=12, weight="bold", fill=ACC)
    s.text(1200, 824, "OUTB_PD = 1 로 파워다운, 풀업 저항만 실장", size=10.5, fill=INK2)
    s.text(1200, 839, "(핀 설명: 50 Ω 풀업을 핀 가까이에)", size=10, fill=INK2)
    yBP, yBM = 806, 838
    xr = pin_r(yBP, 19, "RFoutBP")
    pin_r(yBM, 18, "RFoutBM")
    s.res_h(xr, 1076, yBP, "R23", "50 Ω", above=True, dy=2)
    s.res_h(xr, 1076, yBM, "R24", "50 Ω", above=False, dy=-3)
    s.wire((1076, yBP), (1076, yBM))
    s.dot(1076, 822)
    s.wire((1076, 822), (1100, 822))
    s.flag(1100, 822, "VCC_RF", side="right")

    # ================================================================= bottom pins: bypass
    bots = [(562, 10, "VregIN", "C40", "1 µF"), (606, 3, "VbiasVCO", "C41", "10 µF"),
            (650, 27, "VbiasVCO2", "C42", "1 µF"), (694, 36, "VrefVCO", "C43", "10 µF"),
            (738, 29, "VrefVCO2", "C44", "10 µF"), (782, 38, "VregVCO", "C45", "1 µF"),
            (826, 33, "VbiasVARAC", "C46", "10 µF")]
    ybus = 950
    for x, num, name, cref, cval in bots:
        yb_ = pin_b(x, num, name)
        s.cap_v(x, yb_, ybus, "", "")
        s.dot(x, ybus)
        s.text(x, ybus + 15, cref, size=10.5, anchor="middle", weight="bold")
        s.text(x, ybus + 27, cval, size=10.5, anchor="middle", fill=INK2)
    xg = 876
    yg = pin_b(xg, "", "GND")
    s.text(xg - 4, Y1 + 14, "DAP", size=9.5, anchor="end", fill=INK2)
    s.wire((xg, yg), (xg, ybus))
    s.wire((562, ybus), (906, ybus), (906, ybus + 6))
    s.dot(xg, ybus)
    s.gnd(906, ybus + 6)
    s.text(540, ybus + 46, "바이패스 캐패시터는 핀에 최대한 가깝게 두고 VCO 접지로 귀환", size=10, fill=INK2)
    s.text(540, ybus + 59, "GND 핀 2·4·6·13·14·25·31·34·39·40 + DAP(41): 다수 비아로 접지", size=10, fill=INK2)

    # ================================================================= summary box (top-right)
    s.panel(960, 36, 486, 240, "설정 요약")
    rows = [("기준 / PFD", f"{d['fosc']} → OSC_2X(×2) → fPD {d['fpd']}"),
            ("N 분주", f"{d['n']}  (PLL_N=47, NUM=1, DEN=16)"),
            ("모드", "분수-N, MASH 3차 (PFD_DLY_SEL=3)"),
            ("차지펌프", f"{d['icp']} (CPG=7)"),
            ("VCO", f"{d['fvco']} · VCO2 코어 · Kvco ≈ {d['kvco']}"),
            ("출력", f"VCO 더블러(VCO2X_EN=1, OUTA_MUX=2) → {d['fout']}"),
            ("루프", f"대역폭 {d['fc']} · 위상여유 {d['pm']} · 이득여유 {d['gm']}"),
            ("예상 성능", f"{d['pn100k']} @100 kHz · {d['pn1M']} @1 MHz"),
            ("", f"RMS 지터 {d['jit']} (1 kHz–100 MHz)")]
    y = 78
    for k, v in rows:
        s.text(974, y, k, size=11.5, weight="bold", fill=INK2)
        s.text(1052, y, v, size=11.5)
        y += 21.5

    # ================================================================= notes (bottom-left)
    s.panel(40, 872, 470, 150, "실장 메모")
    notes = ["① C10/C11은 OSCin 핀 바로 앞, 종단 R10/R11은 그 뒤(소스 쪽)에 배치",
             "② R20/R21 풀업은 RFout 핀 최근접, P/M 양쪽 동일 부품 · 동일 길이",
             "③ C20/C21은 광대역 DC 블록, R20–R22는 고주파 박막 50 Ω",
             "④ 출력에 9.4125 GHz(1/2 고조파)가 약 −16 dBc 존재 → FL1 권장",
             "⑤ RF 선로 50 Ω, 저손실 기판(RO4003C급), J2는 2.92 mm급",
             "⑥ 루프필터 배선은 짧게, SPI/디지털 배선과 분리"]
    y = 908
    for n in notes:
        s.text(52, y, n, size=10.5)
        y += 19.5

    # ================================================================= title block
    s.rect(960, 944, 486, 78, fill="white", sw=1.4, stroke="#8a8a8a")
    s.line(960, 984, 1446, 984, sw=1.0, color="#8a8a8a")
    s.line(1290, 984, 1290, 1022, sw=1.0, color="#8a8a8a")
    s.text(972, 963, "LMX2595 18.825 GHz 신시사이저 주변회로", size=14, weight="bold")
    s.text(972, 977, "기준 100 MHz 싱글엔드 · 출력 18.825 GHz 싱글엔드 · 위상잡음 우선", size=10.5, fill=INK2)
    s.text(972, 999, "근거: TI LMX2595 데이터시트 SNAS736C (2019-04)", size=10.5, fill=INK2)
    s.text(972, 1014, "회로 참조: Figure 62 Typical Application Schematic", size=10.5, fill=INK2)
    s.text(1302, 999, d["date"], size=10.5, fill=INK2)
    s.text(1302, 1014, "Sheet 1 / 1", size=10.5, fill=INK2)
    return s.svg()


if __name__ == "__main__":
    demo = dict(fosc="100 MHz", fpd="200 MHz", n="47 + 1/16", icp="15 mA", fvco="9412.5 MHz",
                kvco="102 MHz/V", fout="18.825 GHz", fc="287 kHz", pm="59.5°", gm="25.5 dB",
                pn100k="−105.7 dBc/Hz", pn1M="−118.5 dBc/Hz", jit="47 fs",
                C1="1.5 nF", R2="62 Ω", C2="100 nF", R3="47 Ω", C3="1.5 nF", date="2026-12-13")
    import sys
    open(sys.argv[1] if len(sys.argv) > 1 else "schematic.svg", "w").write(build(demo))
