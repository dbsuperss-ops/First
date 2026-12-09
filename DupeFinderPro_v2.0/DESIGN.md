---
name: Filewitch
description: 초록빛 도는 검은 바탕에 형광 초록 하나, 전부 고정폭 글꼴인 Windows 파일 정리 도구.
colors:
  paper: "#040805"
  paper-2: "#080F0A"
  paper-3: "#101A12"
  rule: "#1D2A1F"
  edge: "#334934"
  muted: "#769676"
  ink-2: "#B2CDAF"
  ink: "#E1F1DE"
  accent: "#7EF473"
  accent-deep: "#62D158"
  accent-ink: "#040B05"
  accent-wash: "#062409"
  caution: "#2E6A2F"
  scrim: "#CC040805"
typography:
  display:
    fontFamily: "FW Mono Display, D2Coding, Consolas, Malgun Gothic"
    fontSize: "33px"
    fontWeight: 700
  headline:
    fontFamily: "FW Mono Display, D2Coding, Consolas, Malgun Gothic"
    fontSize: "23px"
    fontWeight: 700
  title:
    fontFamily: "FW Mono Display, D2Coding, Consolas, Malgun Gothic"
    fontSize: "19px"
    fontWeight: 700
  body:
    fontFamily: "FW Mono Text, D2Coding, Consolas, Malgun Gothic"
    fontSize: "16px"
    fontWeight: 400
    lineHeight: "25px"
  label:
    fontFamily: "FW Mono Text, D2Coding, Consolas, Malgun Gothic"
    fontSize: "14px"
    fontWeight: 600
  caption:
    fontFamily: "FW Mono Text, D2Coding, Consolas, Malgun Gothic"
    fontSize: "12px"
    fontWeight: 600
rounded:
  none: "0px"
spacing:
  xs: "8px"
  sm: "12px"
  md: "16px"
  lg: "24px"
  page-x: "40px"
components:
  button-primary:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.accent-ink}"
    typography: "{typography.label}"
    rounded: "{rounded.none}"
    padding: "0 16px"
    height: "40px"
  button-primary-hover:
    backgroundColor: "{colors.ink}"
  button-secondary:
    backgroundColor: "transparent"
    textColor: "{colors.ink}"
    typography: "{typography.label}"
    rounded: "{rounded.none}"
    padding: "0 16px"
    height: "40px"
  button-secondary-hover:
    backgroundColor: "{colors.paper-3}"
  tag-ok:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.accent-ink}"
    typography: "{typography.caption}"
    rounded: "{rounded.none}"
    padding: "2px 8px"
  panel:
    backgroundColor: "{colors.paper-3}"
    textColor: "{colors.ink}"
    rounded: "{rounded.none}"
    padding: "12px 16px"
  sheet:
    backgroundColor: "transparent"
    rounded: "{rounded.none}"
    padding: "24px"
---

# Design System: Filewitch

## Overview

**Creative North Star: "The Witch's Terminal"**

Filewitch는 어두운 터미널 화면에 마녀가 한 명 사는 도구다. 바탕은 초록빛이 도는 거의 검은색이고, 글자는 연한 형광 잉크이며, 색은 형광 초록 하나뿐이다. 모든 글자가 고정폭이라 경로, 해시, 용량이 줄마다 가지런히 맞는다. 정확하고 신중한 도구이지만 장난기가 있다. 그 장난기는 색이나 장식이 아니라 점으로 그린 마녀 진행 표시와 제품 이름에서 나온다.

화면은 평평하다. 모서리는 모두 직각이고 그림자는 없으며, 깊이는 1px 선과 어두운 초록의 밝기 차이로만 만든다. 하나의 색 안에서 밝기 단계로 위계를 나누기 때문에, 초록이 나타나는 곳은 곧 지금 눌러야 하거나 선택된 곳이다.

사용자가 지우거나 옮기는 파일을 다루는 앱이므로 디자인은 처리를 부추기지 않는다. 처리 방식은 색 대신 글자와 밝기 반전으로 구분하고, 위험한 동작은 늘 확인 창과 보관함을 거친다.

**Key Characteristics:**
- 초록빛 검은 바탕(#040805) 위에 연한 잉크(#E1F1DE)와 형광 초록(#7EF473) 하나
- 모서리 0, 그림자 없음, 1px 선
- 라틴·한글 모두 고정폭 글꼴(FW Mono + D2Coding)
- 한 화면에 눌러야 할 주 버튼은 하나
- 마녀 스프라이트와 점 진행 표시가 이 앱의 유일한 장난기

## Colors

색은 초록 하나의 밝기 단계로 쓴다. 둘째 색상은 없다. 예전 이름(Accent2, Yellow, Accent3)은 코드에 그대로 남아 있지만 모두 이 초록 계열과 연한 잉크로 이어져 있다.

### Primary
- **Phosphor Green** (#7EF473): Primary 버튼 바탕, 선택된 칸·알약·태그, 초점 테두리, 체크 표시. 화면에서 지금 중요한 것 하나에만 쓴다.
- **Deep Phosphor** (#62D158): 보조 초록. 진행 단계와 마녀 점 밝기의 중간 단계에 쓴다.

### Neutral
- **Void Green** (#040805): 창 바탕과 코드 상자 바탕.
- **Console Panel** (#080F0A): 사이드바, 화면 아래 고정 줄, 카드 바탕.
- **Raised Moss** (#101A12): 안내 칸, 마우스를 올린 줄과 버튼, 입력 선택 영역의 바탕.
- **Hairline** (#1D2A1F): 표의 행 사이 선과 구분선.
- **Edge Moss** (#334934): 대부분의 1px 테두리(카드, 버튼, 입력칸, 태그).
- **Dim Sprout** (#769676): 보조 글자, 표 머리, 경로, 도움말.
- **Soft Ink** (#B2CDAF): 본문 글자, 버튼 테두리, 보조 아이콘.
- **Phosphor Ink** (#E1F1DE): 제목과 주요 글자. 삭제 선택·오류 표시의 반전 바탕으로도 쓴다.
- **Ink on Green** (#040B05): 초록 바탕 위의 글자.

### Status
- **Wash Green** (#062409): 이동 선택과 선택된 메뉴·알약의 어두운 초록 바탕.
- **Quarantine Green** (#2E6A2F): 격리와 주의 표시. 초록 중간 밝기로 "멈춤" 느낌을 낸다.
- 오류와 삭제는 새 색을 만들지 않고 Phosphor Ink(#E1F1DE)를 바탕으로 반전시킨다.

**The One Green Rule.** 형광 초록(#7EF473)은 한 화면에서 지금 눌러야 하거나 선택된 것에만 쓴다. 배경, 장식, 일반 글자에는 쓰지 않는다. 드물어서 눈에 띈다.

**The Brightness Ladder Rule.** 새 색이 필요해 보이면 색을 더하지 말고 초록의 밝기 단계(마녀 점 8단계 #18361B → #C4FFB0)에서 고른다. 의미 구분은 색상이 아니라 밝기와 글자로 한다.

## Typography

**Display Font:** FW Mono Display (넓은 폭 Martian Mono 계열, 뒤이어 D2Coding, Consolas)
**Body Font:** FW Mono Text (좁은 폭, 뒤이어 D2Coding, Consolas, Malgun Gothic)
**Mono Font:** FW Mono Text, 해시와 오류 원문용

**Character:** 전부 고정폭이라 한글과 라틴 숫자가 같은 격자에 앉는다. 제목은 넓은 폭 굵은 글꼴, 본문은 좁은 폭으로 구분한다. 한글은 D2Coding이 맡는다.

### Hierarchy
- **Display** (Bold 33px): 화면 제목(`page-title`).
- **Headline** (Bold 23px): 큰 소제목(`h2`).
- **Title** (Bold 19px): 구역 제목(`section-title`).
- **Figure** (Bold 28px, 고정폭 숫자 `tnum`): 스캔 결과의 큰 숫자 칸.
- **Body** (Regular 16px, 줄 높이 25px): 설명 본문, 색은 Soft Ink.
- **Label** (SemiBold 14px): 버튼, 라벨, 메뉴, 표 본문.
- **Caption** (SemiBold 12px): 표 머리, 태그, 입력 라벨, 도움말, 경로.

### Named Rules
**The Tabular Rule.** 크기·시각·개수 같은 숫자 열에는 항상 고정폭 숫자(`+tnum`)를 쓴다. 줄이 바뀌어도 자릿수가 어긋나면 안 된다.

**The Link Rule.** 링크는 초록이 아니라 잉크 글자에 밑줄로 표시한다.

## Layout

페이지는 가운데에 최대 1360px 폭으로 놓고 좌우 40px, 위 24px, 아래 40px 여백을 둔다. 왼쪽에 사이드바(Console Panel 바탕)가 있고 오른쪽에 화면이 열린다. 칸 안의 간격은 8, 12, 16, 24px 단위로 움직이며, 카드 안쪽은 24px, 표 행은 위아래 12px, 안내 칸은 16×12px이다. 화면 아래에는 스캔 시작 같은 고정 줄(`footbar`)이 붙는다. 수천 개 그룹의 결과 목록은 가상화해서 보여 준다.

데스크탑 앱이므로 반응형 중단점은 따로 두지 않는다.

**The No Nested Box Rule.** 칸 안에 칸을 두지 않는다. 구분이 필요하면 1px 선이나 밝기 차이로 한다.

## Elevation & Depth

깊이는 그림자가 아니라 선과 밝기로 만든다. 코드의 그림자 토큰은 모두 `0 0 0 0 #00000000`으로 비어 있고 키만 남아 있다. 마우스를 올리면 Raised Moss 바탕으로 한 단계 밝아지고, 버튼을 누르면 1px 아래로 내려간다. 화면 위를 덮는 확인 창 뒤에는 반투명 Void Green 막(#CC040805)을 깐다.

**The Flat Always Rule.** 그림자, 블러, 스캔라인, 빛번짐, 종이 질감을 쓰지 않는다. 바탕 질감 브러시(`GrainBrush`)는 투명으로 남겨 둔다.

## Shapes

모든 모서리는 직각(0)이다. 카드, 버튼, 입력칸, 태그, 알약, 진행 막대 모두 같다. 선은 대부분 1px Edge Moss이고, 행 사이는 Hairline이며, 끌어 놓기 칸만 점선(3px 선·2px 틈)을 쓴다. 마녀 스프라이트와 점 진행 표시는 도형이 아니라 점으로 그린 그림이다.

## Components

### Buttons
- **Shape:** 직각, 높이 40px(작은 버튼 32px), 좌우 안쪽 16px, SemiBold 14px.
- **Primary:** Phosphor Green 바탕에 Ink on Green 글자, 1px Soft Ink 테두리. 한 화면에 하나만 둔다. 마우스를 올리면 바탕이 Phosphor Ink로 뒤집힌다.
- **Secondary:** 투명 바탕에 잉크 글자와 1px 테두리. 마우스를 올리면 Raised Moss 바탕.
- **Danger:** 모양은 Secondary와 같고 휴지통 아이콘으로만 구분한다.
- **Quiet:** 테두리 없는 보조 버튼. 마우스를 올릴 때만 1px 테두리가 생긴다.
- **Focus:** 키보드 초점일 때 버튼 바깥 4px 밖에 1px 초록 테두리가 나타난다. 확인 창의 기본 버튼(취소)은 늘 이 테두리를 보인다.
- **Pressed / Disabled:** 누르면 1px 내려가고, 비활성은 투명 바탕에 Hairline 테두리와 Dim Sprout 글자. "움직임 줄이기"를 켜면 내려가는 동작이 없어진다.

### 처리 방식 선택기 (Fate Selector)
유지·이동·격리·삭제 4칸이 한 덩어리(1px Edge Moss 테두리, Raised Moss 바탕)로 붙어 있다. 선택된 칸은 색이 아니라 반전으로 구분한다. 유지는 초록 바탕, 이동은 Wash Green 바탕, 격리는 Quarantine Green 바탕, 삭제는 Phosphor Ink 바탕에 어두운 글자다. 비활성이어도 선택 상태는 그대로 보인다.

### Tags
- **Style:** 직각, 1px 테두리, 12px SemiBold 글자, 높이 24px 이상. 점은 쓰지 않고 글자로 말한다.
- **State:** ok = 초록 바탕, run = Raised Moss, warn = Quarantine Green, err = Phosphor Ink 반전.

### Pills
선택 알약(RadioButton·ToggleButton·CheckBox, `pill` 클래스)은 높이 32px 직각 칸이다. 선택되면 Wash Green 바탕에 초록 글자와 초록 테두리가 된다. 폴더 종류는 제외가 Quarantine Green, 기준이 초록 바탕이다.

### Cards / Containers
- **Sheet / Card:** 투명 바탕에 1px Edge Moss 테두리, 안쪽 24px.
- **Well:** Raised Moss 바탕, 테두리 없음.
- **Panel(안내 칸):** Raised Moss 바탕에 1px 테두리, 굵은 첫 문장(`lead`)과 아이콘이 늘 함께 간다. 오류 패널은 테두리만 Phosphor Ink로 바뀐다.
- **Figures:** 큰 숫자(28px Bold) 칸. `quiet` 변형은 위쪽 1px 선만 둔다.

### Inputs / Fields
- **Style:** 직각, 1px Edge Moss 테두리, 최소 높이 40px, 14px 글자. 안쪽 여백은 12×9px.
- **Focus:** 테두리가 초록으로 바뀐다.
- **라벨:** 입력칸 위에 12px SemiBold Dim Sprout 라벨, 아래에 12px 도움말.

### Table
머리 줄은 12px SemiBold Dim Sprout에 아래 1px 선, 몸 줄은 아래 1px Hairline과 위아래 12px 여백이다. 가로 선만 쓰고 바깥 테두리는 없으며, 마우스를 올린 줄은 Raised Moss 바탕이 된다. 파일 이름은 SemiBold 잉크, 경로는 12px Dim Sprout로 줄바꿈한다.

### Navigation
사이드바 항목은 높이 40px, 위쪽 1px 선으로 나뉘고 14px SemiBold 잉크 글자다. 마우스를 올리면 Raised Moss, 현재 화면은 Wash Green 바탕에 초록 글자가 된다. 그룹 제목은 12px Dim Sprout다.

### 마녀 진행 표시 (Signature Component)
점으로 그린 마녀 스프라이트(대기·끓이는 중·소환 중·빈 화면)와 8단계 초록 점 밝기(#18361B → #C4FFB0, 꺼진 점 #0D180F)로 스캔과 처리 진행을 보여 준다. 이 앱에서 가장 장난기 있는 요소이며, 화면 구석에 작게 두고 기능 정보를 가리지 않는다.

### 끌어 놓기 칸
카드 안에서는 점선(1px, 3-2)만 쓴다. 파일을 끌어 올리면 바탕이 Console Panel로 켜지고 점선이 잉크색으로 바뀐다.

## Do's and Don'ts

### Do:
- **Do** 형광 초록(#7EF473)은 한 화면에서 지금 눌러야 하거나 선택된 것 하나에만 쓴다.
- **Do** 의미 구분은 색 대신 글자, 아이콘, 밝기 반전으로 한다.
- **Do** 크기·개수·시각 열에는 고정폭 숫자를 쓴다.
- **Do** 모든 모서리를 직각으로, 모든 선을 1px(행 사이는 Hairline)로 그린다.
- **Do** 글자 크기는 33 / 28 / 23 / 19 / 16 / 14 / 12px 단계만 쓴다.
- **Do** 화면 XAML에는 색 값을 직접 쓰지 않고 `Tokens.axaml`의 브러시만 쓴다.
- **Do** 삭제·격리·이동처럼 파일을 건드리는 동작은 확인 창과 보관함 흐름 안에서만 보여 준다.

### Don't:
- **Don't** 둘째 색상(빨강, 파랑, 노랑 등)을 새로 들이지 않는다. 필요하면 초록 밝기 단계와 반전으로 푼다.
- **Don't** 그림자, 블러, 둥근 모서리, 그라데이션, 종이 질감을 쓰지 않는다.
- **Don't** 칸 안에 칸을 중첩하지 않는다.
- **Don't** 링크나 일반 글자에 초록을 칠하지 않는다. 링크는 잉크 글자와 밑줄이다.
- **Don't** 상태를 점(●)이나 색 점으로만 표시하지 않는다. 늘 글자가 함께 간다.
- **Don't** 삭제를 위험한 빨간 버튼처럼 눈에 띄게 꾸미지 않는다. 휴지통 아이콘과 확인 단계가 경고 역할을 한다.
- **Don't** 라틴 전용 글꼴이나 가변폭 글꼴을 섞지 않는다.
