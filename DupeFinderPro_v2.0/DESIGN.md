---
name: Filewitch
description: 흑연색 바탕에 얇은 선으로 칸을 나누고, 파란 동작 하나와 상태 단어로만 말하는 Windows 파일 정리 콘솔.
colors:
  graphite: "#1C1F24"
  panel: "#23272D"
  raised: "#2B3037"
  hairline: "#323840"
  edge: "#4A525C"
  ink: "#ECEFF3"
  ink-2: "#C9CFD7"
  muted: "#A0A9B5"
  primary: "#6EA8FF"
  primary-hover: "#8DBBFF"
  primary-ink: "#0B1626"
  selected-wash: "#243B5E"
  focus: "#9CC4FF"
  delete-coral: "#FF8F80"
  delete-wash: "#3D2623"
  review-amber: "#F2C260"
  review-wash: "#3A3220"
  keep-mint: "#6EDC8A"
  keep-wash: "#1F3A2B"
  quarantine-yellow: "#E6B04B"
  scrim: "#CC111418"
typography:
  display:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "30px"
    fontWeight: 700
  headline:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "26px"
    fontWeight: 700
  title:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "21px"
    fontWeight: 700
  subtitle:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "18px"
    fontWeight: 700
  body:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "15px"
    fontWeight: 400
    lineHeight: "24px"
  label:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "14px"
    fontWeight: 600
  caption:
    fontFamily: "Pretendard, Malgun Gothic"
    fontSize: "13px"
    fontWeight: 600
  mono:
    fontFamily: "JetBrains Mono, D2Coding, Consolas, Malgun Gothic"
    fontSize: "13px"
    fontWeight: 400
rounded:
  sm: "4px"
  control: "6px"
  card: "8px"
spacing:
  card-padding: "24px"
  panel-padding: "16px 12px"
  control-x: "16px"
  page-margin: "40px"
components:
  button-primary:
    backgroundColor: "{colors.primary}"
    textColor: "{colors.primary-ink}"
    typography: "{typography.label}"
    rounded: "{rounded.control}"
    padding: "0 16px"
    height: "40px"
  button-primary-hover:
    backgroundColor: "{colors.primary-hover}"
  button-secondary:
    backgroundColor: "{colors.graphite}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    height: "40px"
  button-secondary-hover:
    backgroundColor: "{colors.raised}"
  button-danger:
    textColor: "{colors.delete-coral}"
    rounded: "{rounded.control}"
    height: "40px"
  nav-item:
    textColor: "{colors.ink}"
    typography: "{typography.label}"
    rounded: "{rounded.sm}"
    height: "40px"
  nav-item-active:
    backgroundColor: "{colors.selected-wash}"
    textColor: "{colors.ink}"
  card:
    backgroundColor: "{colors.graphite}"
    rounded: "{rounded.card}"
    padding: "24px"
  panel:
    backgroundColor: "{colors.raised}"
    textColor: "{colors.ink}"
    rounded: "{rounded.control}"
    padding: "16px 12px"
  input:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    height: "40px"
  tag-delete:
    backgroundColor: "{colors.delete-wash}"
    textColor: "{colors.delete-coral}"
    typography: "{typography.caption}"
    rounded: "{rounded.sm}"
  tag-review:
    backgroundColor: "{colors.review-wash}"
    textColor: "{colors.review-amber}"
    typography: "{typography.caption}"
    rounded: "{rounded.sm}"
  tag-keep:
    backgroundColor: "{colors.keep-wash}"
    textColor: "{colors.keep-mint}"
    typography: "{typography.caption}"
    rounded: "{rounded.sm}"
  pill-checked:
    backgroundColor: "{colors.selected-wash}"
    textColor: "{colors.primary}"
    rounded: "{rounded.sm}"
    height: "32px"
---

# Design System: Filewitch

## Overview

**Creative North Star: "The Graphite Console"**

흑연색 콘솔에서 파일 목록을 읽는 도구다. 화면은 차분하고 조용하며, 먼저 읽히고 나중에 누른다. 칸은 그림자가 아니라 1px 선으로 나누고, 화면마다 파란 동작은 하나뿐이다. 파일의 상태(지워도 됨, 확인 필요, 남김)만 다른 색을 쓰고, 그 색에는 반드시 글자가 따라붙는다. 색만으로 판정을 말하지 않는다.

이 세계는 "개발자 콘솔을 어둡게 쓴다"는 카탈로그 세계(dark-first developer console)를 요청으로 가져온 것이다. 이전의 네온 초록 터미널 의상은 거부한다. 초록은 파일을 "남김"으로 표시하는 상태 색과 마녀의 점 진행 표시에만 남는다.

**Key Characteristics:**
- 흑연 3단(바탕, 패널, 올림)과 선 2단(머리선, 가장자리)으로 깊이를 만든다.
- 파란 주 동작 하나, 상태 색 셋, 이동·선택용 어두운 파랑 바탕 하나.
- Pretendard 한 가족이 제목과 본문을 모두 맡고, 경로와 오류 원문만 JetBrains Mono.
- 그림자 없음, 모서리는 4/6/8px, 선은 1px.

## Colors

흑연 중립색 위에 차가운 파랑 하나, 그리고 파일 상태에만 쓰는 따뜻한 코랄·호박·민트.

### Primary
- **콘솔 블루** (#6EA8FF): 화면당 하나뿐인 주 버튼 바탕, 진행 막대, 체크된 알약의 글자와 테두리, 끌어 놓기 칸 위에 올린 점선. 마우스를 올리면 밝은 파랑(#8DBBFF).
- **블루 위 잉크** (#0B1626): 파란 바탕 위 글자. 파랑 위에 흰 글자를 올리지 않는다.
- **선택 바탕** (#243B5E): 활성 메뉴, 이동 처리, 체크된 알약의 바탕. 어두운 파랑이라 글자는 늘 밝은 잉크.
- **초점 파랑** (#9CC4FF): 키보드 초점 테두리와 입력칸 초점.

### Neutral
- **흑연 바탕** (#1C1F24): 창과 본문 바탕.
- **패널** (#23272D): 사이드바, 아래 고정 줄, 입력칸 바탕.
- **올림** (#2B3037): 안내 칸, 바탕 칸(well), 마우스 올린 행과 버튼.
- **머리선** (#323840): 표 행 사이와 구분선.
- **가장자리** (#4A525C): 카드, 버튼, 입력칸, 태그의 1px 테두리.
- **잉크** (#ECEFF3), **보조 잉크** (#C9CFD7), **흐린 글자** (#A0A9B5): 제목과 이름, 본문, 라벨과 경로.

### 상태 색 (파일 상태에만)
- **지워도 됨 코랄** (#FF8F80, 바탕 #3D2623): 삭제 판정, 삭제 버튼 글자와 테두리, 오류 안내 테두리.
- **확인 필요 호박** (#F2C260, 바탕 #3A3220): 사람이 봐야 하는 판정, 경고 아이콘.
- **남김 민트** (#6EDC8A, 바탕 #1F3A2B): 남기는 파일, 성공.
- **격리 노랑** (#E6B04B): 격리 처리와 제외 폴더 선택.

### Named Rules
**The One Blue Rule.** 파란 채움은 화면당 주 버튼 하나다. 나머지 동작은 가장자리 테두리 버튼이나 조용한 버튼이다.
**The Word Plus Tint Rule.** 상태는 단어와 색조가 함께 말한다. 태그는 "지워도 됨"·"확인 필요"·"남김"이라는 글자를 달고, 색만 있는 점이나 막대로 상태를 표시하지 않는다.
**The Coral Is Not A Fill Rule.** 삭제 버튼은 코랄 글자와 코랄 테두리이고, 채운 빨강 버튼은 만들지 않는다.

## Typography

**Display Font:** Pretendard (내장, 한글+라틴, 대체 Malgun Gothic)
**Body Font:** Pretendard (같은 가족)
**Label/Mono Font:** JetBrains Mono (대체 D2Coding, Consolas), 경로와 오류 원문에만

**Character:** 한 가족의 굵기만으로 위계를 만든다. 고정폭 글꼴은 "이것은 파일 시스템의 글자"라는 신호로만 쓰고 화면 전체에 입히지 않는다.

### Hierarchy
- **Display** (700, 30px): 화면 제목.
- **Headline** (700, 26px): 숫자 칸(figures)의 큰 숫자, 탭 고정폭 숫자(+tnum).
- **Title** (700, 21px): 2단 제목.
- **Subtitle** (700, 18px): 칸 안의 구역 제목.
- **Body** (400, 15px, 줄 높이 24px): 설명 문장, 보조 잉크.
- **Label** (600, 14px): 버튼, 메뉴, 표 본문, 입력칸. 흐린 글자(muted)로 쓰면 부제.
- **Caption** (600, 13px): 표 머리, 태그, 입력칸 위 라벨, 알약, 도움말. 12px 아래로 내려가지 않는다.
- **Mono** (400, 13px): 경로와 오류 원문 칸.

### Named Rules
**The Mono Is A Material Rule.** 고정폭 글꼴은 경로와 오류 원문에만 쓴다. 제목과 버튼을 고정폭으로 바꾸지 않는다.
**The Tabular Figures Rule.** 크기, 시각, 개수 열은 고정폭 숫자(tnum)로 세운다.

## Layout

본문은 가운데 정렬 틀(최대 1360px, 바깥 여백 40px 위 24px)에 놓는다. 왼쪽 사이드바는 "찾기 / 정리 / 기록" 세 묶음으로 나뉘고, 묶음 이름은 흐린 13px 글자다. 표는 머리 줄 아래 1px, 행 사이 1px 가로선만 있고 바깥 테두리가 없다. 행 안쪽 위아래 12px, 카드 안쪽 24px, 안내 칸 16×12px. 칸 안에 칸을 두지 않는다. 화면 아래 고정 줄(footbar)은 패널 바탕에 위쪽 선 하나.

## Elevation & Depth

그림자는 쓰지 않는다. 깊이는 흑연 3단(바탕, 패널, 올림)의 색 차이와 1px 선으로만 만든다. 상태 변화도 그림자가 아니라 바탕색 한 단계 올림(올림 #2B3037)과 누를 때 1px 내려가는 움직임으로 보인다. 움직임 줄이기 설정에서는 이 1px 이동도 끈다. 그림자 키(ShadowCard 등)는 전부 투명으로 남겨 두었다.

### Named Rules
**The Seam Not Shadow Rule.** 칸의 경계는 1px 선이고, 깊이는 바탕 색 단계다. 그림자, 빛번짐, 스캔라인을 더하지 않는다.

## Shapes

모서리는 세 단계다. 카드·표 칸 8px, 버튼·안내 칸·점선 칸 6px, 입력칸·메뉴·태그·알약·선택기 4px. 모든 테두리는 1px. 점선은 끌어 놓기 칸에만 쓰고, 파일을 올려 놓으면 점선이 파랑으로 바뀐다.

## Components

### Buttons
- **Shape:** 6px 모서리, 최소 높이 40px, 좌우 16px, 글자 14px 600. 작은 버튼은 32px, 4px 모서리, 13px.
- **Primary:** 콘솔 블루 채움에 블루 위 잉크 글자. 화면당 하나. 올리면 밝은 파랑.
- **Secondary:** 투명 바탕에 가장자리 1px 테두리. 올리면 올림(#2B3037) 바탕.
- **Danger:** secondary 모양에 코랄 글자와 코랄 테두리. 휴지통 아이콘이 함께 붙는다. 채운 빨강은 없다.
- **Quiet:** 테두리 없이 보조 잉크 글자, 올릴 때만 테두리가 나타난다.
- **Focus / Pressed / Disabled:** 키보드 초점은 -4 바깥의 초점 파랑 1px 테두리. 누르면 1px 내려간다. 비활성은 머리선 테두리와 흐린 글자.

### Cards / Containers
- **Card, sheet:** 투명 바탕에 가장자리 1px 테두리, 8px 모서리, 안쪽 24px.
- **Well:** 올림 바탕, 테두리 없음, 8px.
- **Panel:** 올림 바탕, 1px 테두리, 6px. 아이콘과 굵은 첫 문장이 늘 함께. 경고는 호박 아이콘, 오류는 코랄 테두리와 코랄 첫 문장.
- **Figures:** 큰 숫자(26px 700 tnum)와 흐린 라벨. quiet 형은 위쪽 선 하나만.

### Inputs / Fields
- **Style:** 패널 바탕, 가장자리 1px 테두리, 4px 모서리, 높이 40px, 글자 14px. 위 라벨은 흐린 13px 600.
- **Focus:** 테두리가 초점 파랑으로 바뀐다. 두께는 그대로 1px.

### Navigation
세로 사이드바, 메뉴 항목 높이 40px, 4px 모서리, 좌우 16px 안쪽, 14px 600. 기본은 투명, 올리면 올림 바탕, 활성은 선택 바탕(#243B5E) 전체를 칠하고 글자는 잉크 그대로다. 옆 막대 표시는 쓰지 않는다. 묶음 이름은 흐린 13px.

### Tags (파일 판정)
- **Style:** 4px 모서리, 8×2px 안쪽, 최소 높이 24px, 13px 600 글자. 판정마다 어두운 바탕과 같은 색 테두리·글자: 지워도 됨(코랄), 확인 필요(호박), 남김(민트). 진행·완료 같은 일반 태그는 단색 채움(민트·노랑·올림).

### Fate selector (처리 방식 선택기)
유지·이동·격리·삭제 4칸이 한 덩어리(올림 바탕, 4px). 선택된 칸이 색을 채운다: 유지 민트, 이동 선택 바탕, 격리 노랑, 삭제 코랄. 글자는 파란 바탕 위처럼 어두운 잉크.

### Pills
알약(RadioButton·ToggleButton·CheckBox)은 높이 32px, 투명 바탕에 머리선 테두리. 체크되면 선택 바탕에 파란 글자와 파란 테두리. 폴더 종류에서 "제외"는 노랑, "기준"은 파랑 채움.

### 점 진행 표시 (마녀의 점, 바뀌지 않음)
디지털 마녀의 점 8단계(Glyph 램프)는 초록으로 남는다. 마녀 자신의 색이기 때문이고, 꺼진 점만 #2A3038. 마녀 스프라이트(Assets/Sprites)도 그대로다. 이 초록은 UI 색 체계의 일부가 아니므로 버튼·태그에 가져다 쓰지 않는다.

## Do's and Don'ts

### Do:
- **Do** 화면마다 콘솔 블루 채움 버튼은 하나만 둔다.
- **Do** 상태는 글자와 색조를 함께 쓴다(지워도 됨 코랄, 확인 필요 호박, 남김 민트).
- **Do** 모든 칸은 1px 선으로 나누고, 색은 `Styles/Tokens.axaml`의 브러시로만 가져온다.
- **Do** 경로와 오류 원문은 JetBrains Mono 13px, 크기·개수 열은 고정폭 숫자.
- **Do** 움직임 줄이기 설정이 켜지면 버튼 이동을 끈다.

### Don't:
- **Don't** 네온 초록 터미널 의상(형광 초록 강조, 전체 고정폭 글꼴, 스캔라인)으로 돌아가지 않는다.
- **Don't** 그림자와 빛번짐으로 깊이를 만들지 않는다.
- **Don't** 채운 빨강 삭제 버튼을 만들지 않는다. 코랄은 글자와 테두리다.
- **Don't** 한 화면에 파란 채움 버튼을 둘 이상 두지 않는다.
- **Don't** 색만으로 상태를 말하지 않는다(점, 막대만 쓰기).
- **Don't** 마녀 스프라이트와 점 진행 표시의 초록을 UI 강조색으로 재사용하지 않는다.
