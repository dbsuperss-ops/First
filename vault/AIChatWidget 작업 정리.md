---
title: AIChatWidget 작업 정리
date: 2026-12-16
version: 1.6
tags: [android, widget, claude-duet, chatgpt-dots, 프로젝트]
---

# AIChatWidget 작업 정리

홈 화면 위젯에서 **Claude Duet**과 **ChatGPT Dots**에게 바로 말을 거는 안드로이드 앱.
위쪽 버튼으로 두 에이전트를 번갈아 고르고, 입력창을 누르면 위젯 자리에서 대화창이 그대로 펼쳐진다.

> [!warning] 실기기 테스트 전
> 빌드, 린트, 화면 렌더링 테스트(Paparazzi)는 모두 통과했지만 **실제 폰에서 끝까지 확인한 적은 없다.**
> 특히 Glass 테마의 흐림 효과, 파일 첨부, 15분 자동 갱신은 기기에서 확인이 필요하다.

## 위치

- 코드: `AIChatWidget/` (브랜치 `claude/festive-planck-idm8jw`)
- 설치 파일: `AIChatWidget/dist/AIChatWidget.apk`
- 화면 미리보기: `AIChatWidget/app/src/test/snapshots/images/`, `AIChatWidget/docs/`

## 동작 방식

- **공식 API가 없다.** Duet과 Dots 모두 외부 개발자용 API를 공개하지 않았다. 그래서 GitHub의 비공식 구현을 참고해 웹사이트가 쓰는 내부 주소를 그대로 부른다.
  - Duet: heterodoxin/claude-duet-proxy
  - Dots: beeper/chatgpt-dots
  - **두 서비스가 웹을 바꾸면 언제든 깨질 수 있다.**
- **로그인:** 앱 안의 웹 화면에서 claude.ai, chatgpt.com에 직접 로그인한다. API 키는 필요 없다.
- **Cloudflare 통과:** 화면에 보이지 않는 웹뷰에서 요청을 보내 브라우저처럼 보이게 한다(`WebFetch.kt`).
- **보내기와 답장:** 메시지를 보내면 백그라운드 작업(WorkManager)이 2초마다 답장을 확인한다. 최대 4분까지 기다리고, 대화창을 닫아도 답은 위젯에 뜬다.

| 기능 | Duet | Dots |
|---|---|---|
| 텍스트 대화 | ✅ | ✅ |
| 파일 보내기 | ❌ (방식 미확인) | ✅ 20MB까지 |
| 파일 받기 | 실험적 | ✅ |
| "작업 중" 표시 | 서버가 알려줌 | 없음(답이 8초간 안 바뀌면 끝난 것으로 판단) |

## 버전 기록

| 버전 | 내용 |
|---|---|
| 1.0 | 첫 버전: 위젯 + 대화창 + 두 에이전트 전환 |
| 1.1 | 화면 위쪽 잘림 수정(Android 15), ChatGPT 로그인 인식 수정(쿠키가 `.0`, `.1`로 나뉘는 문제) |
| 1.2 | Duet HTTP 400 수정: 조직 선택 방식 변경, Duet 채널 직접 입력 기능 |
| 1.3 | 헐마크로 디자인 정리: Refract·Midnight 테마, 스프링 반응, 위젯 스크롤, 파일 첨부 |
| 1.4 | 대화창이 아래에서 올라오지 않고 위젯 자리에서 펼쳐지게 변경 |
| 1.5 | 코드 리뷰 문제 7개 수정, 15분 자동 갱신, 알림 오면 갱신 |
| 1.5.1 | 알림 갱신 기능 제거(설치 차단 문제, 아래 참고) |
| 1.6 | Glass 테마 추가, 반동 움직임 완화 |

## 코드 리뷰에서 고친 문제 (1.5)

1. ChatGPT 로그아웃해도 로그인이 남던 문제 → 쿠키 삭제 시 `Secure` 속성 추가
2. Android 8~9에서 첨부파일 누르면 앱이 꺼지던 문제 → 앱 전용 다운로드 폴더 사용
3. 답장을 기다리는 동안 대화창이 2초마다 맨 아래로 튀던 문제 → 대화가 바뀔 때만 다시 그림
4. 인터넷이 끊기면 "다시 로그인하세요"라고 잘못 나오던 문제 → "연결이 느리거나 끊겼어요"로 구분
5. 답장 확인이 한 번 실패하면 기다리기를 멈추던 문제 → 계속 재시도
6. 보내기 실패한 메시지가 보낸 것처럼 남던 문제 → 실패한 말풍선 제거
7. 위젯 목록을 누르면 대화창이 엉뚱한 자리에 뜨던 문제 → 위치를 모르면 아래 시트로 열기

## 디자인

### 테마 (설정에서 변경)
- **Refract:** 밝은 바탕, 깊은 물빛 파랑(#006C9C), 둥근 모서리
- **Midnight:** 자정 남색 바탕(#02071D), 하늘색 강조(#6BCBF7), 각진 모서리
- **Glass:** 배경화면이 비치는 연기빛 유리, 민트 강조(#8FE6D1)
  - Android 12 이상: 대화창 뒤 홈 화면, 설정 화면 뒤 배경화면이 실제로 흐려진다
  - 위젯: 안드로이드가 위젯 흐림을 지원하지 않아 반투명 유리판으로 처리
  - 하얀 배경화면 위에서도 글자 대비 4.5:1 이상이 나오도록 유리 농도를 78%로 계산

### 적용한 디자인 기준
- **헐마크(hallmark-ko):** 색과 모서리 값을 테마 토큰으로 관리, 모든 버튼에 누름·포커스 상태, 애니메이션 끄기 설정 존중, 한국어 단어 단위 줄바꿈.
  - 자동 검사 도구(sloplint)는 웹페이지 전용이라 직접 눈으로 점검했다.
- **impeccable:** 이 환경에 설치돼 있지 않아 공개 저장소(pbakaus/impeccable)의 규칙 문서를 읽고 적용했다.
  - 유리 효과는 장식이 아니라 "집중"을 보여줄 때만 쓴다.
  - 글자 대비 4.5:1 이상.
  - 반동은 습관처럼 쓰지 않고, 닫힐 때는 열릴 때보다 빠르게.

## 배운 것과 한계

- **위젯 안에서는 글자를 칠 수 없다.** 안드로이드 위젯은 입력창을 지원하지 않는다. 그래서 위젯 자리에서 대화창을 펼치는 방식을 쓴다. 비슷한 오픈소스(DeepSeekWidget)도 같은 한계가 있었다.
- **실시간 동기화는 안 된다.** 공식 앱처럼 서버와 계속 연결돼 있지 않아서 시간차가 생긴다. 지금 갱신되는 때는 다음과 같다.
  - 메시지를 보낼 때(2초마다 확인)
  - ↻를 누를 때, 대화창을 열 때
  - 15분마다 자동으로
- **알림 접근 권한을 넣으면 설치가 막힌다.** Play 스토어 밖에서 받은 앱이 '알림 접근'을 요청하면 Play 프로텍트가 "기기 보호를 위해 앱 차단됨"으로 설치를 막는다. 우회 버튼도 없다. 그래서 1.5.1에서 뺐다. PC에 연결해 `adb install`로 설치하면 될 수도 있다(미확인).
- **위젯 안의 진짜 흐림도 사실상 어렵다.** 흐린 배경화면을 이미지로 깔려면 배경화면을 읽어야 하는데, 최신 안드로이드는 이를 민감한 권한으로 막는 것으로 안다. 넣으면 설치 차단 위험이 크다.

## 리서치: 유리(Glass) UI

안드로이드에서 유리 효과를 내는 라이브러리. **모두 Compose 전용**이라, 기존 View 방식으로 만든 이 앱에는 바로 못 쓴다. 그래서 1.6에서는 안드로이드 12의 내장 창 흐림 기능(`windowBlurBehindEnabled`)으로 구현했다.

| 이름 | 특징 | 비고 |
|---|---|---|
| [Haze](https://chrisbanes.github.io/haze/) (Chris Banes) | 가장 널리 쓰이는 흐림 라이브러리. 2.0에 리퀴드 글래스 모듈 | 2.0은 아직 알파 |
| [Cloudy](https://github.com/skydoves/cloudy) (skydoves) | 흐림 + 리퀴드 글래스, 오래된 폰은 CPU로 대체 처리 | 안드로이드 12 미만도 지원 |
| [KMP Liquid Glass](https://github.com/Kashif-E/KMPLiquidGlass) | iOS 26 스타일 굴절·반사 하이라이트 | Kyant의 AndroidLiquidGlass 기반 |
| [liquid-glass](https://klibs.io/project/NadeemIqbal/liquid-glass) | 기기 성능에 따라 품질 3단계 자동 조절 | 저사양 폰 메모리 부족 대응 |
| [glassmorphism-compose](https://klibs.io/project/neilyich/glassmorphism-compose) | 가볍게 `BlurEffect`만 사용 | 단순함 |

- 아이폰식 굴절까지 원하면 대화창을 Compose로 다시 만들어야 한다. 작업이 크다.
- 공식 권장값: 창 흐림 반경 80px 정도가 보기 좋고, 150px을 넘기면 성능이 떨어진다([Window blurs](https://source.android.com/docs/core/display/window-blurs)).
- impeccable 기준: **유리는 장식이 아니라 깊이·집중을 보여줄 때만** 쓴다.

## 리서치: 안드로이드 위젯 (GitHub)

### 비슷한 오픈소스
- [DeepSeekWidget](https://github.com/rajit2004/DeepSeekWidget): AI 대화 위젯. Kotlin, minSdk 26으로 우리와 같은 구성이다. 채팅·음성·카메라 버튼만 있고 **위젯 안에서 타이핑은 못 한다**. 위젯 입력 불가라는 한계를 다시 확인했다. ([소개 글](https://dev.to/ranesh_rajit/i-built-a-1-mb-android-widget-for-deepseek-ai-heres-how-it-works-and-why-you-might-want-it-4mbe))
- [glance-appwidget 주제 목록](https://www.github.com/topics/glance-appwidget): 할 일, 달력, 명언 위젯 등 단순한 예제 위주였다. 대화형 위젯을 제대로 만든 사례는 없었다.
- 공식 예제: Glance AppWidgets 샘플, [android/socialite](https://github.com/android/socialite) 코드랩([Glance 샘플 목록](https://Developer.android.com/develop/ui/compose/glance/additional-resources)).

### 이 앱에 쓸 만한 것
| 아이디어 | 효과 | 권한 | 난이도 |
|---|---|---|---|
| **배경화면 색 따라가기** (Material You) | Android 12+에서 위젯·대화창 색이 배경화면 색에 맞춰진다. `?attr/colorPrimaryContainer` 같은 시스템 색을 쓰고, 12 미만은 기본 테마로 대체 ([문서](https://developer.android.com/develop/ui/views/appwidgets/enhance)) | 불필요 | 쉬움 |
| **위젯 미리보기** | 위젯 고르는 화면에 실제 모습이 보인다. Android 15+는 생성 미리보기 가능. 다만 미리보기 갱신은 시간당 약 2회로 제한 ([문서](https://developer.android.com/develop/ui/views/appwidgets/previews), [생성 미리보기](https://developer.android.com/develop/ui/compose/glance/generated-previews)) | 불필요 | 쉬움 |
| **새 목록 방식** (`RemoteCollectionItems`) | 위젯 목록이 늦게 뜨거나 깜빡이는 걸 줄인다. 예전 방식은 점차 지원 중단 예정. Android 12+만 지원 | 불필요 | 보통 |
| 실행 중 색 바꾸기 (`setColorStateList`) | Android 12+에서 위젯 색을 코드로 즉시 바꾼다 | 불필요 | 보통 |

### 추천하지 않는 것
- **위젯 안의 진짜 흐림:** 배경화면을 잘라 흐린 뒤 이미지로 까는 방법이 있다(예: [EtsyBlur](https://github.com/goroshevsky/EtsyBlur), [androidBlur](https://github.com/hustwyz/androidBlur)). iOS에는 같은 일을 하는 라이브러리도 있다([translucent](https://github.com/kasimok/translucent), [Widget-Blur](https://github.com/mzeryck/Widget-Blur)). 하지만 다음 이유로 추천하지 않는다.
  - 최신 안드로이드는 배경화면 읽기를 민감한 권한으로 막는 것으로 안다(미확인). 넣으면 설치 차단 위험이 크다.
  - 사용자가 배경화면을 잘라 쓰면 위치가 어긋나는 문제도 있다.
- **Jetpack Glance로 다시 만들기:** 위젯의 기본 한계가 같아서 이득이 적다.
- **흐림 View 라이브러리**([BlurView](https://github.com/Dimezis/BlurView)): 앱 화면용이라 위젯에는 못 쓴다.

## 다음에 해볼 것

- [ ] 실제 폰에서 전체 흐름 확인: 로그인 → 보내기 → 답장 → 첨부 → Glass 흐림
- [ ] **배경화면 색 따라가기 테마(Material You):** Android 12 이상, 권한 불필요
- [ ] **위젯 고르는 화면에 미리보기 이미지 넣기:** 지금은 아이콘만 보인다
- [ ] 위젯 목록을 새 방식(RemoteCollectionItems)으로 바꿔 깜빡임 줄이기
- [ ] Duet 파일 보내기 방식 확인
- [ ] (선택) 알림 갱신 기능을 넣은 adb 설치용 버전

## 참고 링크

- [heterodoxin/claude-duet-proxy](https://github.com/heterodoxin/claude-duet-proxy)
- [beeper/chatgpt-dots](https://github.com/beeper/chatgpt-dots)
- [pbakaus/impeccable](https://github.com/pbakaus/impeccable)
- [DeepSeekWidget](https://github.com/rajit2004/DeepSeekWidget)
- [위젯 개선(동적 색상 등)](https://developer.android.com/develop/ui/views/appwidgets/enhance)
- [위젯 미리보기](https://developer.android.com/develop/ui/views/appwidgets/previews)
- [Haze (Compose 흐림)](https://chrisbanes.github.io/haze/)
