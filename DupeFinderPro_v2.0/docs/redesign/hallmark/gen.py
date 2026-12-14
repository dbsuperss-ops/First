"""Filewitch 앱 화면 시안 생성기. 같은 사이드바·글꼴·시안 상태 막대를 화면마다 붙여 정적 HTML을 쓴다.
실행: python gen.py  (이 폴더에 *.html 을 다시 쓴다)"""
import os

HERE = os.path.dirname(os.path.abspath(__file__))

ICON = {
    "home": '<path d="M3 10 12 3l9 7v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1Z"/><path d="M9 21v-8h6v8"/>',
    "list": '<path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01"/>',
    "play": '<path d="M6 3l14 9-14 9Z"/>',
    "history": '<path d="M3 12a9 9 0 1 0 2.6-6.4L3 8"/><path d="M3 3v5h5M12 7v5l4 2"/>',
    "chart": '<path d="M3 3v18h18M7 16v-5M12 16V7M17 16v-3"/>',
    "search": '<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>',
    "copy": '<rect x="9" y="9" width="12" height="12" rx="1"/><path d="M5 15H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v1"/>',
    "clock": '<circle cx="12" cy="12" r="10"/><path d="M12 6v6l4 2"/>',
    "archive": '<rect x="3" y="4" width="18" height="4" rx="1"/><path d="M5 8v12h14V8M10 12h4"/>',
    "check": '<path d="M20 6 9 17l-5-5"/>',
    "arrow": '<path d="M5 12h14M12 5l7 7-7 7"/>',
    "shield": '<path d="M12 2l8 3v7c0 5-3.5 8.5-8 10-4.5-1.5-8-5-8-10V5Z"/>',
    "trash": '<path d="M3 6h18M8 6V4h8v2M19 6l-1 14H6L5 6M10 11v6M14 11v6"/>',
    "folder": '<path d="M3 6a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z"/>',
    "undo": '<path d="M9 14 4 9l5-5"/><path d="M4 9h11a5 5 0 0 1 0 10h-4"/>',
    "x": '<path d="M18 6 6 18M6 6l12 12"/>',
    "alert": '<path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0Z"/><path d="M12 9v4M12 17h.01"/>',
    "info": '<circle cx="12" cy="12" r="10"/><path d="M12 16v-4M12 8h.01"/>',
    "link": '<path d="M10 13a5 5 0 0 0 7.5.5l3-3a5 5 0 0 0-7-7l-1.7 1.7"/><path d="M14 11a5 5 0 0 0-7.5-.5l-3 3a5 5 0 0 0 7 7l1.7-1.7"/>',
    "wand": '<path d="M15 4V2M15 10V8M11 6h2M17 6h2M3 21l10-10"/>',
    "down": '<path d="m6 9 6 6 6-6"/>',
    "right": '<path d="m9 6 6 6-6 6"/>',
    "lock": '<rect x="5" y="11" width="14" height="10" rx="1"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
    "stop": '<rect x="6" y="6" width="12" height="12" rx="1"/>',
    "file": '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8Z"/><path d="M14 2v6h6"/>',
    "eyeoff": '<path d="M2 12c3-6 7-8 10-8s7 2 10 8c-3 6-7 8-10 8s-7-2-10-8Z"/><circle cx="12" cy="12" r="3"/><path d="M3 3l18 18"/>',
    "save": '<path d="M5 3h11l5 5v13H3V3Z"/><path d="M7 3v5h8M7 21v-7h10v7"/>',
    "plus": '<path d="M12 5v14M5 12h14"/>',
    "menu": '<path d="M4 6h16M4 12h16M4 18h16"/>',
    "download": '<path d="M12 3v12M7 10l5 5 5-5M4 21h16"/>',
    "eye": '<path d="M2 12c3-6 7-8 10-8s7 2 10 8c-3 6-7 8-10 8s-7-2-10-8Z"/><circle cx="12" cy="12" r="3"/>',
    "edit": '<path d="M4 20h4L19 9l-4-4L4 16Z"/>',
}


def i(name):
    return ('<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" '
            'stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' + ICON[name] + '</svg>')


NAV = [
    (None, [("home.html", "home", "홈")]),
    ("파일 분류", [("scenarios.html", "list", "시나리오"), ("organize.html", "play", "파일 정리"),
                ("organize-log.html", "history", "정리 기록"), ("organize-stats.html", "chart", "정리 통계")]),
    ("중복 파일 탐지", [("scan.html", "search", "새 스캔"), ("results.html", "copy", "스캔 결과"),
                  ("history.html", "clock", "스캔 기록"), ("staging.html", "archive", "보관함")]),
]


def nav(current):
    out = []
    for n, (label, items) in enumerate(NAV):
        if n == 2:
            out.append("<hr>")
        links = "".join(
            f'<a class="navlink" href="{href}"{" aria-current=\"page\"" if href == current else ""}>{i(ic)}{text}</a>'
            for href, ic, text in items)
        head = f"<p>{label}</p>" if label else ""
        out.append(f'<div class="navgroup">{head}{links}</div>')
    return "".join(out)


def page(file, title, desc, body, states=None, alert=None, foot="", shell=True):
    brand = ('<a class="brand" href="home.html" aria-label="Filewitch 홈">'
             '<img src="../sprites/filewitch_idle_still.png" width="34" height="42" alt="">Filewitch</a>')
    side = (f'<header class="side">{brand}<nav aria-label="주 메뉴">{nav(file)}</nav>'
            f'<details class="menu"><summary>{i("menu")}메뉴</summary><nav aria-label="주 메뉴">{nav(file)}</nav></details></header>')
    proto = ""
    if states:
        pills = "".join(
            f'<input type="radio" name="st" id="st-{k}"{" checked" if n == 0 else ""}><label for="st-{k}">{v}</label>'
            for n, (k, v) in enumerate(states))
        proto = (f'<div class="proto" role="group" aria-label="시안 상태 고르기">'
                 f'<span>시안 상태</span><div class="pills">{pills}</div></div>')
    alert_html = ""
    if alert:
        alert_html = (f'<div class="alert" role="status">{i("alert")}<p>{alert}</p>'
                      f'<button type="button" class="btn btn--quiet btn--sm">닫기</button></div>')
    html = f"""<!doctype html>
<html lang="ko">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{title} | Filewitch</title>
<meta name="description" content="{desc}">
<link rel="preconnect" href="https://api.fontshare.com">
<link rel="stylesheet" href="https://api.fontshare.com/v2/css?f[]=chillax@500,600&display=swap">
<link rel="stylesheet" href="https://cdn.jsdelivr.net/gh/orioncactus/pretendard@v1.3.9/dist/web/variable/pretendardvariable-dynamic-subset.css">
<link rel="stylesheet" href="app.css">
</head>
<body>
<div class="app"{"" if shell else ' style="grid-template-columns: minmax(0, 1fr)"'}>
{side if shell else ""}
<main class="main">
{proto}{alert_html}
{body}
{foot}
</main>
</div>
</body>
</html>
"""
    with open(os.path.join(HERE, file), "w", encoding="utf-8") as f:
        f.write(html)


# ───────────────────────────── 홈 ─────────────────────────────
page("home.html", "홈", "파일 분류 현황과 중복 탐지 요약을 한 화면에서 봅니다.", f"""
<div class="page">
  <div class="head"><div><h1>홈</h1></div></div>

  <section class="notes" aria-label="확인할 일" data-show="full">
    <div class="note note--warn">{i("alert")}<div class="body">
      <p><strong>끝나지 않은 정리 작업이 1건 있습니다.</strong> 실행 중 앱이 꺼져 계획과 기록이 맞지 않습니다.</p>
      <ul class="counts"><li><time datetime="2026-11-29T14:02">11월 29일 14:02</time></li><li>계획 <b>120</b>개 중 기록 <b>87</b>개</li><li>기록 없는 파일 중 원래 자리에 있는 것 <b>33</b>개</li></ul>
    </div><a class="btn btn--sm" href="organize-log.html">정리 기록 열기</a></div>
    <div class="note">{i("archive")}<div class="body">
      <p>보관함에 30일이 지난 작업 <strong>2건</strong>(파일 312개, 4.1 GB)이 있습니다. 필요 없으면 보관함에서 비우세요.</p>
    </div><a class="btn btn--sm" href="staging.html">보관함 열기</a></div>
  </section>

  <div class="split" style="grid-template-columns: minmax(0, 1fr) minmax(0, 1fr)">
    <section class="sheet stack" aria-labelledby="h-org">
      <div class="row"><h2 class="sec grow" id="h-org">파일 분류</h2>
        <a class="btn btn--quiet btn--sm" href="scenarios.html">시나리오 관리</a>
        <a class="btn btn--primary btn--sm" href="organize.html">{i("play")}파일 정리 실행</a></div>
      <dl class="figures figures--quiet figures--two">
        <div><dt>활성 시나리오 (전체 5개)</dt><dd>3</dd></div>
        <div><dt>정리된 파일</dt><dd>1,240</dd></div>
        <div><dt>정리된 용량 (누적)</dt><dd>8.2<small>GB</small></dd></div>
        <div><dt>마지막 정리</dt><dd>11월 29일</dd></div>
      </dl>
    </section>
    <section class="sheet stack" aria-labelledby="h-dup">
      <div class="row"><h2 class="sec grow" id="h-dup">중복 파일 탐지</h2>
        <a class="btn btn--quiet btn--sm" href="results.html">결과 보기</a>
        <a class="btn btn--sm" href="scan.html">{i("search")}새 스캔</a></div>
      <dl class="figures figures--quiet figures--two">
        <div><dt>발견된 중복 (그룹)</dt><dd>1,284</dd></div>
        <div><dt>낭비 공간</dt><dd>18.4<small>GB</small></dd></div>
        <div><dt>총 스캔</dt><dd>12<small>회</small></dd></div>
        <div><dt>마지막 스캔</dt><dd>11월 30일</dd></div>
      </dl>
    </section>
  </div>
</div>""", states=[("full", "확인할 일 있음"), ("empty", "확인할 일 없음")])

# ─────────────────────────── 새 스캔 ───────────────────────────
folders = [
    (r"D:\결산", "inc"), (r"C:\Users\사용자\Downloads", "inc"),
    (r"D:\결산\보관", "ex"), (r"E:\백업\2026", "ref"),
]
rows = ""
for n, (p, role) in enumerate(folders):
    rows += f"""<tr><td class="name"><span class="path" style="color: var(--color-ink); font-size: var(--text-sm)">{p}</span></td>
<td><div class="roles" role="radiogroup" aria-label="{p} 폴더 종류">
<input type="radio" name="r{n}" id="r{n}a"{" checked" if role == "inc" else ""}><label for="r{n}a">검색</label>
<input type="radio" class="ex" name="r{n}" id="r{n}b"{" checked" if role == "ex" else ""}><label for="r{n}b">제외</label>
<input type="radio" class="ref" name="r{n}" id="r{n}c"{" checked" if role == "ref" else ""}><label for="r{n}c">기준</label></div></td>
<td class="act"><button type="button" class="iconbtn" aria-label="{p} 빼기">{i("x")}</button></td></tr>"""
types = ["문서", "이미지", "동영상", "오디오", "압축 파일", "설치 파일", "기타"]
type_pills = "".join(f'<input type="checkbox" id="t{n}"{" checked" if n in (1, 2) else ""}><label for="t{n}">{t}</label>' for n, t in enumerate(types))
page("scan.html", "새 중복 스캔", "검색할 폴더와 스캔 옵션을 정하고 중복 스캔을 시작합니다.", f"""
<div class="page">
  <div class="head"><div><h1>새 중복 스캔</h1><p class="sub">검색할 폴더를 추가하고 스캔 옵션을 설정합니다.</p></div>
    <label class="field" style="min-width: 280px">스캔 이름<input class="input" name="scanName" value="스캔 2026-11-30 10:12" autocomplete="off"><span class="help">그대로 두면 시작한 시각으로 바뀝니다.</span></label></div>

  <div class="split">
    <section class="sheet stack" aria-labelledby="h-folders">
      <h2 class="sec" id="h-folders">폴더</h2>
      <div class="drop">{i("folder")}<span class="grow">폴더를 여기에 끌어 놓거나</span>
        <button type="button" class="btn btn--sm">{i("plus")}폴더 추가…</button>
        <button type="button" class="btn btn--quiet btn--sm">제외 폴더 추가…</button>
        <button type="button" class="btn btn--quiet btn--sm">기준 폴더 추가…</button></div>
      <table class="table" data-show="full error"><thead><tr><th>폴더</th><th>종류</th><th class="num"><span class="visually-hidden">빼기</span></th></tr></thead><tbody>{rows}</tbody></table>
      <p class="muted small" data-show="empty">아직 추가한 폴더가 없습니다. 검색할 폴더를 하나 이상 추가하세요.</p>
      <dl class="meta">
        <dt>검색</dt><dd>중복을 찾을 폴더입니다. 하나 이상 있어야 합니다.</dd>
        <dt>제외</dt><dd>검색 폴더 안에서 건너뛸 폴더입니다.</dd>
        <dt>기준</dt><dd>원본·백업처럼 그대로 둘 폴더입니다. 비교에는 쓰지만 이 폴더의 파일은 삭제·이동·격리하지 않습니다. 폴더 이름만으로 알 수 없는 백업은 여기에 넣으세요.</dd>
      </dl>
    </section>

    <div class="stack">
      <section class="well stack" aria-labelledby="h-types">
        <div class="row"><h2 class="sec grow" id="h-types">파일 형식</h2>
          <button type="button" class="btn btn--quiet btn--sm">전체 선택</button><button type="button" class="btn btn--quiet btn--sm">전체 해제</button></div>
        <div class="pills" role="group" aria-labelledby="h-types">{type_pills}</div>
        <p class="help">아무것도 고르지 않으면 모든 형식을 검사합니다.</p>
      </section>
      <section class="well stack" aria-labelledby="h-opts">
        <h2 class="sec" id="h-opts">스캔 옵션</h2>
        <label class="check"><input type="checkbox" checked><span>하위 폴더 포함</span></label>
        <label class="check"><input type="checkbox" checked><span>숨김·시스템 파일 제외<span class="help">Windows, Program Files, AppData, Git 저장소는 이 설정과 관계없이 항상 검사하지 않습니다.</span></span></label>
        <label class="check"><input type="checkbox"><span>빈 파일(0바이트) 포함<span class="help">관계없는 파일끼리 묶입니다.</span></span></label>
        <label class="check"><input type="checkbox"><span>위험 폴더도 검사<span class="help">빌드 출력, 패키지, 점 폴더, 백업, 설치된 프로그램입니다. 지우면 프로그램이나 백업이 깨질 수 있습니다.</span></span></label>
        <div class="row rule-top">
          <label class="field">최소 크기 (KB)<input class="input" type="number" inputmode="numeric" name="minKb" value="0" style="width: 120px"></label>
          <label class="check" style="align-self: flex-end"><input type="checkbox"><span>최대 크기 지정</span></label>
          <label class="field">최대 크기 (KB)<input class="input" type="number" inputmode="numeric" name="maxKb" disabled style="width: 120px"></label>
        </div>
      </section>
    </div>
  </div>
</div>""", states=[("full", "폴더 있음"), ("empty", "폴더 없음"), ("error", "입력 오류")],
     foot=f"""<div class="footbar"><button type="button" class="btn btn--primary">{i("search")}스캔 시작</button>
<p class="err" role="alert" data-show="error">검색할 폴더를 최소 하나 이상 추가해야 합니다.</p>
<p class="muted small" data-show="full empty">스캔이 시작되면 결과 화면으로 넘어갑니다.</p></div>""")

# ─────────────────────────── 스캔 결과 ───────────────────────────
def fate(name, sel, disabled=False):
    d = " disabled" if disabled else ""
    opts = [("keep", "check", "유지"), ("", "arrow", "이동"), ("", "shield", "격리"), ("del", "trash", "삭제")]
    return '<div class="fate" role="radiogroup" aria-label="처리 방식">' + "".join(
        f'<label class="{c}"><input type="radio" name="{name}"{" checked" if k == sel else ""}{d}>{i(ic)}{t}</label>'
        for k, (c, ic, t) in enumerate(opts)) + "</div>"


def frow(cid, fname, short, size, mod, cell, extra=""):
    return f"""<div class="frow"><input type="checkbox" checked aria-label="{fname} 선택">
<div class="fname"><button type="button">{fname}</button><span class="path" title="전체 경로는 툴팁과 오른쪽 클릭으로 복사합니다">{short}</span>{extra}</div>
<span class="fnum" style="text-align: right">{size}</span><span class="fnum">{mod}</span>{cell}</div>"""


ref_tag = f'<span class="keep-tag">{i("folder")}기준 폴더 (지우지 않음)</span>'
done_cell = f'<div class="fresult"><span class="row" style="gap: var(--space-2xs)">{i("archive")}보관함으로 옮김</span><button type="button" class="btn btn--sm">{i("undo")}되돌리기</button></div>'
fail = f'<span class="fail">{i("x")}실패: 다른 프로그램이 파일을 쓰고 있음</span>'

ledger = f"""
<div class="ledger lockable">
 <article class="group" aria-label="그룹 1">
  <div class="ghead"><input type="checkbox" checked aria-label="그룹 1 전체 선택"><span class="no">#1</span><span class="mono muted">a3f9c2e1…</span>
   <span class="gmeta"><span>파일 3개</span><span>낭비 <b>2.1 GB</b></span></span><span class="grow"></span>
   <button type="button" class="btn btn--quiet btn--sm">{i("wand")}자동 선택</button><button type="button" class="iconbtn" aria-label="그룹 1 접기" aria-expanded="true">{i("down")}</button></div>
  {frow("a", "회의영상_원본.mp4", r"D:\Projects\…\회의영상_원본.mp4", "1.0 GB", "2026-10-14 15:20", fate("g1a", 0))}
  {frow("b", "회의영상_원본 (1).mp4", r"C:\Users\…\회의영상_원본 (1).mp4", "1.0 GB", "2026-10-15 09:02", fate("g1b", 3))}
  {frow("c", "회의영상_원본.mp4", r"E:\백업\…\회의영상_원본.mp4", "1.0 GB", "2026-10-14 15:20", ref_tag)}
 </article>
 <article class="group" aria-label="그룹 2">
  <div class="ghead"><input type="checkbox" checked aria-label="그룹 2 전체 선택"><span class="no">#2</span><span class="mono muted">5e81d0aa…</span>
   <span class="gmeta"><span>파일 4개</span><span>낭비 <b>843 MB</b></span></span><span class="grow"></span>
   <button type="button" class="btn btn--quiet btn--sm">{i("wand")}자동 선택</button><button type="button" class="iconbtn" aria-label="그룹 2 접기" aria-expanded="true">{i("down")}</button></div>
  <p class="gnote">{i("alert")}<span>남길 사본이 임시 폴더에 있어 “중복 삭제”에서 뺐습니다. 남길 파일을 직접 고르세요.</span></p>
  {frow("d", "KSCE_결산_11월.xlsx", r"C:\Users\…\KSCE_결산_11월.xlsx", "281 MB", "2026-11-28 18:44", fate("g2a", 0))}
  {frow("e", "KSCE_결산_11월.xlsx", r"D:\결산\…\KSCE_결산_11월.xlsx", "281 MB", "2026-11-28 18:40", fate("g2b", 1))}
  {frow("f", "KSCE_결산_11월_최종.xlsx", r"D:\.DupeFinderPro-Staging\…\KSCE_결산_11월_최종.xlsx", "281 MB", "2026-11-28 18:40", done_cell)}
  {frow("g", "KSCE_결산_11월 사본.xlsx", r"\\nas\…\KSCE_결산_11월 사본.xlsx", "281 MB", "2026-11-29 08:15", fate("g2d", 2), fail)}
 </article>
 <article class="group" aria-label="그룹 3">
  <div class="ghead"><input type="checkbox" checked aria-label="그룹 3 전체 선택"><span class="no">#3</span><span class="mono muted">c09e4b71…</span>
   <span class="gmeta"><span>파일 2개</span><span>낭비 <b>312 MB</b></span></span><span class="grow"></span>
   <button type="button" class="btn btn--quiet btn--sm">{i("wand")}자동 선택</button><button type="button" class="iconbtn" aria-label="그룹 3 펼치기" aria-expanded="false">{i("right")}</button></div>
 </article>
</div>"""

pane = f"""<aside class="pane" aria-label="미리보기" data-show="full"><div class="pane-in">
 <h2 class="sec">미리보기<button type="button" class="iconbtn" aria-label="미리보기 닫기">{i("x")}</button></h2>
 <div class="thumb">{i("file")}</div>
 <div><p style="font-weight: 600; overflow-wrap: anywhere">회의영상_원본 (1).mp4</p><span class="path">C:\\Users\\사용자\\Downloads\\회의영상_원본 (1).mp4</span></div>
 <dl class="meta"><dt>크기</dt><dd>1.05 GB</dd><dt>수정일</dt><dd>2026-10-15 09:02</dd><dt>생성일</dt><dd>2026-10-15 09:01</dd></dl>
</div></aside>"""

results_body = f"""
<div class="work">
<div class="page">
  <div class="head">
    <div><h1>결과</h1><p class="sub">스캔 2026-11-30 10:12</p></div>
    <div class="toolbar settings lockable" data-show="full processing done" role="group" aria-label="처리 설정">
      <span class="field">격리 폴더<button type="button" class="btn btn--sm" title="C:\\Users\\사용자\\Quarantine">{i("folder")}Quarantine</button></span>
      <span class="field">이동 대상<button type="button" class="btn btn--sm">{i("folder")}미설정</button></span>
      <label class="check" style="align-self: flex-end" title="휴지통은 30일 뒤나 용량이 차면 자동으로 비워집니다"><input type="checkbox"><span>휴지통으로 보내기<span class="help">끄면(기본) 보관함으로 옮깁니다</span></span></label>
    </div>
    <div class="toolbar" data-show="scanning hashing"><button type="button" class="btn">{i("x")}스캔 취소</button></div>
    <div class="toolbar" data-show="processing"><button type="button" class="btn btn--danger" title="남은 파일의 처리를 멈춥니다. 이미 처리한 파일은 그대로입니다">{i("stop")}처리 중단</button></div>
  </div>

  <section class="stage" data-show="scanning" aria-live="polite">
    <div class="sprite brew" role="img" aria-label="솥을 젓는 마녀"></div>
    <div class="words"><h2>파일 모으는 중</h2><p class="line">검색 폴더를 훑으며 파일을 모으고 있습니다.</p><p class="now">C:\\Users\\사용자\\Pictures\\2025\\제주</p></div>
  </section>
  <section class="stage" data-show="hashing" aria-live="polite">
    <div class="sprite ritual ritual--f5" role="progressbar" aria-valuemin="0" aria-valuemax="9412" aria-valuenow="3765" aria-label="해시 계산 진행"></div>
    <div class="words"><h2>해시 계산 중</h2><p class="line">내용을 비교할 파일 <b>9,412</b>개 중 <b>3,765</b>개</p><p class="now">C:\\Users\\사용자\\Pictures\\2025\\제주\\IMG_4471.HEIC</p></div>
  </section>
  <section class="stage" data-show="processing" aria-live="polite">
    <div class="sprite ritual ritual--f5" role="progressbar" aria-valuemin="0" aria-valuemax="1412" aria-valuenow="356" aria-label="보관함으로 옮기기 진행"></div>
    <div class="words"><h2>보관함으로 옮기는 중</h2><p class="line"><b>1,412</b>개 중 <b>356</b>개 처리</p><p class="now">D:\\결산\\2026\\11월\\KSCE_결산_11월.xlsx</p>
      <p class="lockhint">{i("lock")}처리하는 동안 목록과 버튼이 잠깁니다. “처리 중단”은 남은 파일만 멈추고, 이미 처리한 파일은 그대로 둡니다.</p></div>
  </section>
  <section class="stage" data-show="done">
    <div class="sprite ritual ritual--done" role="img" aria-label="폴더를 소환한 마녀"></div>
    <div class="words"><h2>정리를 마쳤습니다</h2><p class="line">파일 <b>1,412</b>개, <b>6.8 GB</b>를 보관함으로 옮겼습니다.</p><p class="now">보관함에서 되돌리거나 직접 비울 수 있습니다.</p></div>
    <div class="toolbar"><a class="btn btn--primary" href="staging.html">{i("archive")}보관함 보기</a><button type="button" class="btn" title="이번 작업에서 보관함으로 옮긴 파일을 원래 위치로 되돌립니다">{i("undo")}모두 되돌리기</button></div>
  </section>

  <section class="notes" data-show="failed">
    <div class="note note--error" role="alert">{i("x")}<div class="body"><p><strong>스캔 실패</strong> 검색 폴더를 읽는 중 오류가 났습니다. 아래 문구를 복사해 확인하세요.</p>
      <pre class="code">Access to the path 'D:\\결산\\2026\\잠금' is denied.</pre></div></div>
  </section>
  <section class="sheet empty" data-show="failed">
    <h2>읽지 못한 폴더가 있어 스캔을 멈췄습니다</h2><p class="mono" style="color: var(--color-ink)">D:\\결산\\2026\\잠금</p>
    <p>이 폴더를 제외 폴더에 넣고 다시 스캔하거나, 폴더 권한을 확인한 뒤 같은 설정으로 다시 스캔하세요.</p>
    <div class="toolbar"><a class="btn btn--primary" href="scan.html">{i("search")}이 폴더를 빼고 다시 스캔</a><button type="button" class="btn">{i("history")}같은 설정으로 다시 스캔</button></div>
  </section>

  <section class="sheet empty" data-show="empty">
    <div class="sprite doze" role="img" aria-label="솥 옆에서 조는 마녀"></div>
    <h2>중복 파일이 없습니다</h2><p>2026년 11월 30일 10:12에 파일 48,210개를 비교했습니다.</p>
    <div class="toolbar"><a class="btn btn--primary" href="scan.html">{i("search")}새 스캔</a><a class="btn" href="history.html">{i("clock")}스캔 기록 보기</a></div>
  </section>

  <section class="notes" aria-label="검사 범위" data-show="full empty processing done">
    <div class="note note--warn">{i("eyeoff")}<div class="body"><p><strong>검사하지 못한 파일 37개</strong> (읽을 수 없거나 클라우드에만 있음). 중복 여부를 알 수 없습니다. 접근 권한이 없는 폴더 안의 파일은 이 목록에도 나오지 않습니다.</p>
      <details><summary>경로 37개 보기</summary><pre class="code">C:\\Users\\사용자\\OneDrive\\사진\\2024\\IMG_0012.HEIC
C:\\Users\\사용자\\OneDrive\\사진\\2024\\IMG_0013.HEIC</pre></details></div></div>
    <div class="note">{i("info")}<div class="body"><p><strong>그 위치에 있어야 하는 파일이라 검사하지 않은 파일 2,914개</strong></p>
      <ul class="counts"><li>Git 저장소 <b>1,206</b></li><li>점(.) 폴더 <b>842</b></li><li>빌드 출력 폴더 <b>611</b></li><li>백업 폴더 <b>198</b></li><li>Windows·프로그램 폴더 <b>57</b></li></ul>
      <p>같은 실제 파일을 가리키는 경로 12개(정션·매핑 드라이브·하드 링크 등)는 한 번만 셌습니다.</p></div></div>
  </section>

  <dl class="figures lockable" data-show="full processing done">
    <div><dt>중복 그룹</dt><dd>1,284</dd></div>
    <div><dt>검색된 파일</dt><dd>48,210</dd></div>
    <div><dt>낭비 공간</dt><dd>18.4<small>GB</small></dd></div>
    <div><dt>소요 시간</dt><dd>3분 12초</dd></div>
  </dl>

  <div data-show="full processing done" class="lockable stack">
    <div class="listhead">
      <label class="field">정렬<select class="select" name="sort"><option>낭비 공간 큰 순</option><option>파일 수</option><option>파일명</option><option>파일 크기</option></select></label>
      <label class="field">확장자<input class="input" name="ext" placeholder="예: jpg" style="width: 96px"></label>
      <label class="field">최소 낭비 (MB)<input class="input" type="number" inputmode="numeric" name="minMb" value="0" style="width: 96px"></label>
      <span class="muted small num" style="align-self: center">그룹 1,284개 중 1,284개 표시</span>
      <span class="grow"></span>
      <div class="toolbar" data-show="full">
        <button type="button" class="btn btn--quiet">전체 선택</button>
        <div class="bulk" role="group" aria-label="체크한 파일 일괄 설정"><span>체크한 파일 일괄 설정</span>
          <button type="button" class="btn btn--quiet btn--sm">{i("trash")}삭제</button>
          <button type="button" class="btn btn--quiet btn--sm">{i("shield")}격리</button>
          <button type="button" class="btn btn--quiet btn--sm">{i("arrow")}이동</button></div>
        <button type="button" class="btn btn--danger">{i("trash")}중복 삭제…</button>
        <button type="button" class="btn btn--primary">{i("check")}전체 적용</button>
      </div>
    </div>
    {ledger}
  </div>

  <div class="skel" data-show="scanning hashing" aria-hidden="true"><div></div><div></div><div></div></div>
</div>
{pane}
</div>"""

page("results.html", "결과", "중복 파일 그룹을 보고, 파일마다 유지·이동·격리·삭제를 고릅니다.", results_body,
     states=[("full", "결과 있음"), ("scanning", "스캔 중"), ("hashing", "해시 계산 중"), ("processing", "일괄 처리 중"),
             ("done", "처리 완료"), ("empty", "중복 없음"), ("failed", "스캔 실패")],
     alert="<strong>자동 실행이 꺼져 있습니다.</strong> 켜져 있는 파일 분류 시나리오의 자동 실행이 꺼져 있습니다. 폴더 감시는 새 파일을 옮기지 않고 기록만 남깁니다. 자동으로 옮기려면 시나리오 편집에서 “자동 실행”을 허용하세요.")

# ─────────────────────────── 스캔 기록 ───────────────────────────
hist = [
    ("스캔 2026-11-30 10:12", r"D:\결산 외 1개", "ok", "완료", "중복 1,284그룹, 18.4 GB", "11월 30일 10:12", "3분 12초", True),
    ("사진 정리", r"C:\Users\사용자\Pictures", "ok", "완료", "중복 211그룹, 2.3 GB", "11월 28일 21:40", "1분 05초", True),
    ("스캔 2026-11-27 09:30", r"D:\결산\2026", "err", "실패", "읽지 못한 폴더가 있어 멈춤", "11월 27일 09:30", "", False),
    ("다운로드", r"C:\Users\사용자\Downloads", "warn", "취소됨", "사용자가 취소", "11월 25일 18:02", "", False),
]
hrows = "".join(f"""<tr><td class="name">{n}<span class="path">{p}</span></td><td><span class="tag tag--{c}">{s}</span></td>
<td>{r}</td><td class="num">{t}</td><td class="num">{d or "기록 없음"}</td>
<td class="act"><a class="btn btn--sm" href="results.html"{"" if ok else " aria-disabled=\"true\" tabindex=\"-1\""}>결과 보기</a></td></tr>""" for n, p, c, s, r, t, d, ok in hist)
page("history.html", "스캔 기록", "이전 중복 스캔과 결과를 찾고 다시 엽니다.", f"""
<div class="page">
  <div class="head"><div><h1>스캔 기록</h1><p class="sub">지난 스캔을 찾아 결과를 다시 엽니다.</p></div>
    <div class="toolbar"><button type="button" class="btn">{i("download")}내보내기 (CSV)</button></div></div>
  <div class="row">
    <label class="field search"><span class="visually-hidden">스캔 검색</span><input class="input" type="search" name="q" placeholder="스캔 검색…"></label>
    <div class="pills" role="radiogroup" aria-label="상태">
      <input type="radio" name="s" id="s0" checked><label for="s0">전체</label><input type="radio" name="s" id="s1"><label for="s1">완료</label>
      <input type="radio" name="s" id="s2"><label for="s2">실행 중</label><input type="radio" name="s" id="s3"><label for="s3">취소됨</label><input type="radio" name="s" id="s4"><label for="s4">실패</label></div>
  </div>
  <table class="table" data-show="full"><thead><tr><th>스캔</th><th>상태</th><th>결과</th><th class="num">만든 시각</th><th class="num">걸린 시간</th><th class="num"><span class="visually-hidden">동작</span></th></tr></thead>
  <tbody>{hrows}</tbody></table>
  <div class="well empty" data-show="empty"><h2>조건에 맞는 스캔이 없습니다</h2><p>검색어나 상태를 바꿔 보세요.</p></div>
</div>""", states=[("full", "기록 있음"), ("empty", "조건에 맞는 스캔 없음")])

# ─────────────────────────── 보관함 ───────────────────────────
batches = [
    ("11월 30일 10:31", "1,412", "6.8 GB", r"D:\.DupeFinderPro-Staging\20261130-103112", False),
    ("11월 21일 16:05", "88", "1.2 GB", r"C:\.DupeFinderPro-Staging\20261121-160511", False),
    ("10월 24일 09:12", "312", "4.1 GB", r"D:\.DupeFinderPro-Staging\20261024-091240", True),
]
brows = "".join(f"""<tr><td class="num" style="text-align: left">{t}{"<span class='tag tag--warn' style='margin-left: var(--space-xs)'>30일 지남</span>" if old else ""}</td>
<td class="num">{n}개</td><td class="num">{s}</td><td><span class="path">{p}</span>{"<span class='xs' style='color: var(--color-warn)'>보관 30일이 지났습니다. 필요 없으면 비우세요.</span>" if old else ""}</td>
<td class="act"><button type="button" class="btn btn--sm">{i("undo")}되돌리기</button> <button type="button" class="btn btn--danger btn--sm">휴지통으로 비우기…</button></td></tr>""" for t, n, s, p, old in batches)
page("staging.html", "보관함", "삭제한 파일을 작업 단위로 되돌리거나 직접 비웁니다.", f"""
<div class="page">
  <div class="head"><div><h1>보관함</h1></div></div>
  <p class="note">{i("info")}<span class="body">“삭제”한 파일은 같은 드라이브의 .DupeFinderPro-Staging 폴더에 원래 폴더 구조 그대로 보관됩니다. 되돌리거나, 직접 비울 때만 휴지통으로 보냅니다. 30일이 지난 작업은 표시만 하고 자동으로 비우지 않습니다.</span></p>
  <p class="small" role="status" data-show="full busy"><strong>88개를 원래 위치로 되돌렸습니다.</strong></p>
  <table class="table lockable" data-show="full busy"><thead><tr><th>작업 시각</th><th class="num">파일</th><th class="num">용량</th><th>보관 폴더</th><th class="num"><span class="visually-hidden">동작</span></th></tr></thead>
  <tbody>{brows}</tbody></table>
  <div class="well empty" data-show="empty"><h2>보관함이 비어 있습니다</h2><p>중복 삭제로 옮긴 파일이 작업 단위로 여기에 쌓입니다.</p></div>
</div>""", states=[("full", "작업 있음"), ("busy", "처리 중 (잠김)"), ("empty", "비어 있음")])

# ─────────────────────────── 시나리오 ───────────────────────────
scen = [
    ("다운로드 정리", ["활성", "감시 중"], r"C:\Users\사용자\Downloads", 4, True),
    ("사진 연도별", ["활성", "예약됨"], r"D:\사진\미분류", 2, False),
    ("결산 문서", ["활성"], r"D:\결산\받은 파일", 3, False),
    ("오래된 설치 파일", [], r"C:\Users\사용자\Desktop", 1, False),
]
tagcls = {"활성": "ok", "감시 중": "run", "예약됨": "warn"}
srows = "".join(f"""<tr><td class="name">{n} {"".join(f"<span class='tag tag--{tagcls[t]}'>{t}</span> " for t in tags)}</td>
<td><span class="path">{p}</span></td><td class="num">규칙 {r}개</td>
<td><button type="button" class="btn btn--sm" aria-pressed="{"true" if w else "false"}">{i("eye")}감시 {"끄기" if w else "켜기"}</button></td>
<td class="act"><a class="btn btn--quiet btn--sm" href="scenario-edit.html">{i("edit")}편집</a> <button type="button" class="btn btn--quiet btn--danger btn--sm">{i("trash")}삭제…</button></td></tr>""" for n, tags, p, r, w in scen)
page("scenarios.html", "시나리오 관리", "파일 분류 규칙 시나리오를 만들고 감시를 켜고 끕니다.", f"""
<div class="page">
  <div class="head"><div><h1>시나리오 관리</h1><p class="sub">파일 분류 규칙 시나리오를 만들고 관리합니다.</p></div>
    <div class="toolbar"><a class="btn" href="organize.html">{i("play")}파일 정리 실행</a><a class="btn btn--primary" href="scenario-edit.html">{i("plus")}새 시나리오</a></div></div>
  <table class="table" data-show="full"><thead><tr><th>시나리오</th><th>원본 폴더</th><th class="num">규칙</th><th>감시</th><th class="num"><span class="visually-hidden">동작</span></th></tr></thead>
  <tbody>{srows}</tbody></table>
  <div class="well empty" data-show="empty"><h2>시나리오가 없습니다</h2><p>새 시나리오를 만들어 보세요.</p><a class="btn" href="scenario-edit.html">{i("plus")}새 시나리오</a></div>
</div>""", states=[("full", "시나리오 있음"), ("empty", "없음")],
     alert="<strong>자동 실행이 꺼져 있습니다.</strong> 켜져 있는 파일 분류 시나리오의 자동 실행이 꺼져 있습니다. 폴더 감시는 새 파일을 옮기지 않고 기록만 남깁니다. 자동으로 옮기려면 시나리오 편집에서 “자동 실행”을 허용하세요.")

# ─────────────────────────── 시나리오 편집 ───────────────────────────
days = "".join(f'<input type="checkbox" id="d{n}"{" checked" if n < 5 else ""}><label for="d{n}">{d}</label>' for n, d in enumerate("월화수목금토일"))
def cond(n, kind, op, val, unit=""):
    u = f'<select class="select" aria-label="단위"><option>{unit}</option></select>' if unit else '<span></span>'
    return f"""<tr><td><select class="select" aria-label="조건 종류"><option>{kind}</option></select></td>
<td><select class="select" aria-label="연산"><option>{op}</option></select></td>
<td><input class="input" aria-label="값" value="{val}" style="width: 100%"></td><td>{u}</td>
<td class="act"><button type="button" class="iconbtn" aria-label="조건 빼기">{i("x")}</button></td></tr>"""
page("scenario-edit.html", "시나리오 편집", "분류 규칙, 충돌 처리와 예약 실행을 정합니다.", f"""
<div class="page">
  <div class="head"><div><h1>시나리오 편집</h1><p class="sub">분류 규칙과 일정을 설정합니다.</p></div>
    <div class="toolbar"><a class="btn btn--quiet" href="scenarios.html">취소</a><button type="button" class="btn btn--primary">{i("save")}저장</button></div></div>
  <div class="note note--error" role="alert" data-show="error">{i("x")}<div class="body"><p><strong>저장하지 못했습니다.</strong> 대상 폴더가 원본 폴더 안에 있습니다. 다른 폴더를 고르세요.</p></div></div>
  <div class="split" style="grid-template-columns: minmax(0, 1fr) minmax(0, 1.3fr)">
    <div class="stack">
      <section class="sheet stack" aria-labelledby="h-basic"><h2 class="sec" id="h-basic">기본 정보</h2>
        <label class="field">이름<input class="input" name="name" value="다운로드 정리" autocomplete="off"></label>
        <label class="field">원본 폴더<span class="row" style="flex-wrap: nowrap"><input class="input grow" name="src" value="C:\\Users\\사용자\\Downloads"><button type="button" class="btn btn--sm">{i("folder")}선택…</button></span></label>
        <label class="field">대상 폴더<span class="row" style="flex-wrap: nowrap"><input class="input grow" name="dst" value="D:\\정리됨"{" aria-invalid=\"true\"" if False else ""}><button type="button" class="btn btn--sm">{i("folder")}선택…</button></span></label>
        <fieldset class="field"><legend class="xs muted" style="font-family: var(--font-body); font-size: var(--text-xs); font-weight: 500; color: var(--color-muted); margin-bottom: var(--space-2xs)">충돌 처리</legend>
          <div class="pills"><input type="radio" name="c" id="c0" checked><label for="c0">이름 바꾸기</label><input type="radio" name="c" id="c1"><label for="c1">건너뛰기</label><input type="radio" name="c" id="c2"><label for="c2">덮어쓰기</label></div>
          <span class="help">덮어쓰기는 기존 파일을 보관함으로 옮긴 뒤에만 진행합니다.</span></fieldset>
        <div class="rule-top stack" style="gap: 0">
          <label class="check"><input type="checkbox" checked><span>활성화</span></label>
          <label class="check"><input type="checkbox" checked><span>하위 폴더 포함</span></label>
          <label class="check"><input type="checkbox" checked><span>시스템 파일 제외</span></label>
          <label class="check"><input type="checkbox"><span>빈 폴더 정리</span></label>
          <label class="check"><input type="checkbox"><span>폴더 감시가 확인 없이 옮기도록 허용 (자동 실행)<span class="help">끄면 감시는 기록만 남깁니다.</span></span></label>
        </div>
      </section>
      <section class="well stack" aria-labelledby="h-sched"><h2 class="sec" id="h-sched">예약 실행</h2>
        <label class="check"><input type="checkbox" checked><span>정기 실행 예약</span></label>
        <div class="row"><label class="field">실행 시각<input class="input" type="time" name="at" value="09:00" style="width: 140px"></label>
          <fieldset class="field"><legend class="visually-hidden">실행 요일</legend><span>실행 요일</span><div class="pills">{days}</div></fieldset></div>
      </section>
    </div>
    <section class="stack" aria-labelledby="h-rules">
      <div class="row"><h2 class="sec grow" id="h-rules">분류 규칙</h2><button type="button" class="btn btn--sm">{i("plus")}규칙 추가</button></div>
      <article class="well stack" aria-label="규칙 1">
        <div class="row"><label class="field grow">규칙 이름<input class="input" value="문서" name="rule0"></label>
          <fieldset class="field"><legend class="visually-hidden">조건 논리</legend><span>조건 논리</span><div class="pills"><input type="radio" name="l0" id="l0a" checked><label for="l0a">하나라도 맞으면</label><input type="radio" name="l0" id="l0b"><label for="l0b">모두 맞으면</label></div></fieldset>
          <button type="button" class="btn btn--quiet btn--danger btn--sm" style="align-self: flex-end">{i("trash")}규칙 삭제</button></div>
        <label class="field">대상 경로<input class="input mono" value="{{ext}}/{{year}}/{{month}}" name="target0"></label>
        <table class="table cond"><thead><tr><th>종류</th><th>연산</th><th>값</th><th>단위</th><th class="num"><span class="visually-hidden">빼기</span></th></tr></thead><tbody>
        {cond(0, "확장자", "같음", "pdf")}{cond(1, "확장자", "같음", "docx")}{cond(2, "크기", "초과", "10", "MB")}</tbody></table>
        <button type="button" class="btn btn--quiet btn--sm" style="align-self: flex-start">{i("plus")}조건 추가</button>
      </article>
      <article class="well stack" aria-label="규칙 2">
        <div class="row"><label class="field grow">규칙 이름<input class="input" value="설치 파일" name="rule1"></label>
          <fieldset class="field"><legend class="visually-hidden">조건 논리</legend><span>조건 논리</span><div class="pills"><input type="radio" name="l1" id="l1a" checked><label for="l1a">하나라도 맞으면</label><input type="radio" name="l1" id="l1b"><label for="l1b">모두 맞으면</label></div></fieldset>
          <button type="button" class="btn btn--quiet btn--danger btn--sm" style="align-self: flex-end">{i("trash")}규칙 삭제</button></div>
        <label class="field">대상 경로<input class="input mono" value="설치 파일/{{year}}" name="target1"></label>
        <table class="table cond"><thead><tr><th>종류</th><th>연산</th><th>값</th><th><span class="visually-hidden">단위</span></th><th class="num"><span class="visually-hidden">빼기</span></th></tr></thead><tbody>
        {cond(3, "확장자", "같음", "msi")}{cond(4, "키워드", "포함", "setup")}</tbody></table>
        <button type="button" class="btn btn--quiet btn--sm" style="align-self: flex-start">{i("plus")}조건 추가</button>
      </article>
    </section>
  </div>
</div>""", states=[("full", "입력 중"), ("error", "입력 오류")])

# ─────────────────────────── 파일 정리 실행 ───────────────────────────
prev = [
    ("견적서_1128.pdf", r"D:\정리됨\pdf\2026\11\견적서_1128.pdf", ""),
    ("회의록.docx", r"D:\정리됨\docx\2026\11\회의록.docx", ""),
    ("setup_v2.msi", r"D:\정리됨\설치 파일\2026\setup_v2.msi", ""),
    ("보고서.pdf", r"D:\정리됨\pdf\2026\11\보고서.pdf", "이름 충돌: 같은 이름의 파일이 있어 “보고서 (2).pdf”로 옮깁니다"),
    ("build.zip", "", "옮기지 않음: Git 저장소 안에 있습니다"),
]
prows = "".join(f"""<tr><td class="name">{n}</td><td><span class="path">{d or "옮기지 않음"}</span></td>
<td>{f"<span class='tag tag--warn'>{w}</span>" if w else ""}</td></tr>""" for n, d, w in prev)
page("organize.html", "파일 정리 실행", "시나리오를 고르고 미리본 뒤 파일을 정리합니다.", f"""
<div class="page">
  <div class="head"><div><h1>파일 정리 실행</h1><p class="sub">시나리오를 선택하고 파일을 정리합니다.</p></div></div>
  <div class="split" style="grid-template-columns: minmax(0, 0.9fr) minmax(0, 1.6fr)">
    <div class="stack lockable">
      <section class="sheet stack" aria-labelledby="h-pick"><h2 class="sec" id="h-pick">시나리오</h2>
        <label class="field">시나리오 선택<select class="select" name="scenario"><option>다운로드 정리 (C:\\Users\\사용자\\Downloads)</option><option>사진 연도별 (D:\\사진\\미분류)</option></select></label>
        <div class="rule-top stack" style="gap: var(--space-xs)"><p class="small" style="font-weight: 600">폴더 오버라이드 (선택)</p>
          <p class="help">이번 한 번만 시나리오의 원본 폴더 대신 이 폴더를 정리합니다.</p>
          <div class="drop">{i("folder")}<span class="grow">폴더를 끌어 놓거나</span><button type="button" class="btn btn--sm">폴더 선택…</button></div></div>
        <div class="row rule-top"><button type="button" class="btn">{i("eye")}미리보기</button>
          <button type="button" class="btn btn--primary" data-show="preview done">{i("play")}실행</button>
          <button type="button" class="btn btn--primary" disabled data-show="full">{i("play")}실행</button></div>
        <p class="help" data-show="full">실행은 미리보기를 거친 뒤에만 켜집니다.</p>
      </section>
    </div>
    <section class="stack" aria-labelledby="h-prev">
      <div class="row"><h2 class="sec grow" id="h-prev">미리보기</h2>
        <button type="button" class="btn btn--danger btn--sm" data-show="running">{i("stop")}중단</button></div>
      <div class="well empty" data-show="full"><p>미리보기를 누르면 옮길 파일과 대상 경로가 여기에 나옵니다. 옮기지 않는 파일은 이유와 함께 표시합니다.</p></div>
      <div class="stack" data-show="running" aria-live="polite"><p class="small"><strong>정리하는 중</strong> 120개 중 48개</p><div class="bar" role="progressbar" aria-valuemin="0" aria-valuemax="120" aria-valuenow="48" aria-label="정리 진행"><i style="transform: scaleX(0.4)"></i></div></div>
      <p class="small" role="status" data-show="done"><strong>완료: 118개를 정리했습니다.</strong> 2개는 옮기지 않았습니다. 이유는 아래 표에 있습니다.</p>
      <table class="table" data-show="preview running done"><thead><tr><th>파일</th><th>대상 경로</th><th>문제</th></tr></thead><tbody>{prows}</tbody></table>
    </section>
  </div>
</div>""", states=[("full", "미리보기 전"), ("preview", "미리보기 후"), ("running", "실행 중"), ("done", "완료")])

# ─────────────────────────── 정리 기록 ───────────────────────────
logs = [
    ("11월 29일 14:02", r"C:\Users\사용자\Downloads\견적서_1128.pdf", r"D:\정리됨\pdf\2026\11\견적서_1128.pdf", "이동"),
    ("11월 29일 14:02", r"C:\Users\사용자\Downloads\회의록.docx", r"D:\정리됨\docx\2026\11\회의록.docx", "이동"),
    ("11월 29일 14:02", r"D:\정리됨\pdf\2026\11\보고서.pdf", r"C:\.DupeFinderPro-Staging\20261129-140210\보고서.pdf", "보관함으로 옮김 (덮어쓰기 전)"),
    ("11월 27일 09:00", r"D:\사진\미분류\IMG_0101.jpg", r"D:\사진\2026\11\IMG_0101.jpg", "이동"),
]
lrows = "".join(f'<tr><td class="num" style="text-align: left">{t}</td><td><span class="path">{a}</span></td><td><span class="path">{b}</span></td><td>{c}</td></tr>' for t, a, b, c in logs)
page("organize-log.html", "정리 기록", "파일 이동 기록을 보고 마지막 작업을 되돌립니다.", f"""
<div class="page">
  <div class="head"><div><h1>정리 기록</h1><p class="sub">파일 이동 기록을 확인하고 되돌릴 수 있습니다.</p></div>
    <div class="toolbar" data-show="full"><button type="button" class="btn">{i("undo")}마지막 작업 되돌리기</button><button type="button" class="btn btn--danger">{i("trash")}기록 삭제…</button></div></div>
  <p class="small" role="status" data-show="full"><strong>되돌리기 완료:</strong> 성공 87개, 실패 0개</p>
  <table class="table" data-show="full"><thead><tr><th>시각</th><th>원본 경로</th><th>대상 경로</th><th>동작</th></tr></thead><tbody>{lrows}</tbody></table>
  <div class="well empty" data-show="empty"><h2>기록이 없습니다</h2><p>파일 정리를 실행하면 옮긴 파일이 여기에 남습니다.</p><a class="btn" href="organize.html">{i("play")}파일 정리 실행</a></div>
</div>""", states=[("full", "기록 있음"), ("empty", "없음")])

# ─────────────────────────── 정리 통계 ───────────────────────────
runs = [("다운로드 정리", "11월 29일 14:02", "120", "1.4 GB"), ("사진 연도별", "11월 27일 09:00", "640", "5.1 GB"),
        ("결산 문서", "11월 20일 17:45", "32", "210 MB"), ("다운로드 정리", "11월 15일 14:00", "448", "1.5 GB")]
rrows = "".join(f'<tr><td class="name">{a}</td><td class="num">{b}</td><td class="num">{c}개</td><td class="num">{d}</td></tr>' for a, b, c, d in runs)
page("organize-stats.html", "정리 통계", "파일 분류 실행 횟수와 옮긴 양을 봅니다.", f"""
<div class="page">
  <div class="head"><div><h1>정리 통계</h1><p class="sub">시나리오별 실행 횟수와 옮긴 양입니다.</p></div>
    <div class="toolbar" data-show="full"><button type="button" class="btn btn--danger">{i("trash")}기록 초기화…</button></div></div>
  <dl class="figures" data-show="full">
    <div><dt>총 실행 횟수</dt><dd>24<small>회</small></dd></div>
    <div><dt>총 이동 파일</dt><dd>1,240</dd></div>
    <div><dt>총 이동 용량</dt><dd>8.2<small>GB</small></dd></div>
    <div><dt>마지막 실행</dt><dd>11월 29일</dd></div>
  </dl>
  <table class="table" data-show="full"><thead><tr><th>시나리오</th><th class="num">실행 시각</th><th class="num">파일 수</th><th class="num">용량</th></tr></thead><tbody>{rrows}</tbody></table>
  <div class="well empty" data-show="empty"><h2>실행 기록이 없습니다</h2><p>시나리오로 파일 정리를 실행하면 횟수와 옮긴 양이 쌓입니다.</p></div>
</div>""", states=[("full", "기록 있음"), ("empty", "없음")])

# ─────────────────────────── 확인 창 ───────────────────────────
folders_c = [(r"C:\Users\사용자\Downloads", "1,204개", "3.1 GB"), (r"D:\결산\2026", "58개", "1.9 GB"),
             (r"D:\Projects\영상", "21개", "1.2 GB"), (r"C:\Users\사용자\Desktop", "17개", "402 MB")]
frows = "".join(f'<tr><td class="name" style="font-weight: 500">{a}</td><td class="num">{b}</td><td class="num">{c}</td></tr>' for a, b, c in folders_c)
confirm = f"""
<div class="scrim">
 <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="dlg-t" data-show="full typed">
  <h1 id="dlg-t">보관함으로 옮기기 확인</h1>
  <p class="lede">같은 드라이브의 보관함(.DupeFinderPro-Staging)으로 옮깁니다. 보관함에서 되돌리거나 직접 비울 수 있습니다.</p>
  <dl class="scale"><div><dt>그룹</dt><dd>214</dd></div><div><dt>파일</dt><dd>1,412</dd></div><div><dt>용량</dt><dd>6.8 GB</dd></div></dl>
  <table class="table"><thead><tr><th>폴더</th><th class="num">파일</th><th class="num">용량</th></tr></thead><tbody>{frows}
  <tr><td class="muted">외 폴더 6개</td><td class="num">112개</td><td class="num">210 MB</td></tr></tbody></table>
  <div class="note note--warn">{i("alert")}<div class="body"><p><strong>한 폴더(C:\\Users\\사용자\\Downloads)에서 1,204개를 처리합니다.</strong> 프로그램이나 백업 폴더가 아닌지 확인하세요.</p></div></div>
  <label class="field" style="color: var(--color-ink); font-size: var(--text-sm)">처리할 파일 수(1,412)를 입력해야 확인 버튼이 켜집니다.
   <input class="input" name="typed" inputmode="numeric" autocomplete="off" style="width: 180px" data-show="full"><input class="input" name="typed2" inputmode="numeric" value="1412" style="width: 180px" data-show="typed"></label>
  <div class="row"><button type="button" class="btn btn--quiet">{i("save")}계획 저장(JSON)…</button><span class="grow"></span>
   <button type="button" class="btn is-default" autofocus>취소</button>
   <button type="button" class="btn btn--primary" disabled data-show="full">{i("archive")}보관함으로 옮기기</button>
   <button type="button" class="btn btn--primary" data-show="typed">{i("archive")}보관함으로 옮기기</button></div>
  <p class="kbd">Enter 키는 “취소”를 누릅니다. 파일 수를 맞게 입력하면 “보관함으로 옮기기”가 켜집니다.</p>
 </section>
 <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="dlg-r" data-show="recycle">
  <h1 id="dlg-r">휴지통으로 보내기 확인</h1>
  <p class="lede">휴지통으로 보냅니다. 휴지통에 넣을 수 없는 위치의 파일은 지우지 않고 남겨 둡니다.</p>
  <dl class="scale"><div><dt>그룹</dt><dd>12</dd></div><div><dt>파일</dt><dd>18</dd></div><div><dt>용량</dt><dd>640 MB</dd></div></dl>
  <table class="table"><thead><tr><th>폴더</th><th class="num">파일</th><th class="num">용량</th></tr></thead><tbody><tr><td class="name" style="font-weight: 500">C:\\Users\\사용자\\Downloads</td><td class="num">18개</td><td class="num">640 MB</td></tr></tbody></table>
  <div class="note note--warn">{i("alert")}<div class="body"><p><strong>휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져 되돌릴 수 없게 됩니다.</strong></p></div></div>
  <div class="row"><button type="button" class="btn btn--quiet">{i("save")}계획 저장(JSON)…</button><span class="grow"></span>
   <button type="button" class="btn is-default">취소</button><button type="button" class="btn btn--primary">{i("trash")}휴지통으로 보내기</button></div>
  <p class="kbd">Enter 키는 “취소”를 누릅니다.</p>
 </section>
 <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="dlg-p" data-show="purge">
  <h1 id="dlg-p">보관함 비우기 확인</h1>
  <p class="lede">2026-10-24 09:12 작업의 파일 312개를 휴지통으로 보냅니다. 휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져, 그 뒤에는 되돌릴 수 없습니다.</p>
  <div class="row"><span class="grow"></span><button type="button" class="btn is-default">취소</button><button type="button" class="btn btn--danger">{i("trash")}휴지통으로 비우기</button></div>
 </section>
</div>"""
html_confirm_states = [("full", "보관함 (입력 전)"), ("typed", "보관함 (입력 맞음)"), ("recycle", "휴지통"), ("purge", "보관함 비우기")]
page("confirm.html", "확인 창", "삭제·비우기 전에 계획을 보여 주고 동의를 받는 창입니다.", confirm, states=html_confirm_states, shell=False)
print("written")
