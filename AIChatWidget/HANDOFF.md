# Doets 인수인계 (2.9 기준)

다음 사람(또는 다음 Claude 세션)이 이 문서 하나로 바로 이어서 작업할 수 있게 정리했다.
작성 시점: 2026-12-17, 최신 커밋 `e00b0a5` (versionCode 21, versionName 2.9), 브랜치 `claude/festive-planck-idm8jw`.

## 1. 무엇을 하는 앱인가

- 안드로이드 홈 화면 위젯에서 **Claude Duet**(Anthropic의 에이전트 앱)와 **ChatGPT Dots**(ChatGPT 앱 안의 에이전트 탭)에 바로 말을 거는 개인용 앱.
- 이름 Doets = Duet + Dots. 패키지 이름은 예전 그대로 `com.dbsuperss.aichatwidget`, 폴더도 `AIChatWidget`.
- 공식 API가 아니라 **각 사이트의 웹 엔드포인트를 로그인한 브라우저(WebView) 쿠키로** 부른다. 사이트가 바뀌면 깨질 수 있다.
- 플레이 스토어 배포는 하지 않고 APK를 폰에 직접 설치한다(사이드로드).

## 2. 기능

| 기능 | 설명 |
|---|---|
| 위젯 | 탭(Duet / Dots / 토론), 스크롤되는 대화 목록, 입력창. 누르면 그 자리에서 대화창이 펼쳐진다. |
| 대화창 | 스프링 애니메이션, 첨부 파일 올리기·받기, 키보드 위로 입력창 유지 |
| 자동 새로고침 | 15분마다 조용히 두 에이전트를 새로고침(WorkManager 주기 작업) |
| 테마 | Refract(밝음), Midnight(어두움), Glass(배경화면 흐림), Auto(Material You 색) |
| 로고 | 탭에 폰에 깔린 앱 아이콘(Duet은 Anthropic 앱, Dots는 사용자가 준 구름 캐릭터 이미지) |
| 토론 | 주제를 주면 **Claude와 ChatGPT(둘 다 일반 대화)**가 토론하고 **Duet이 사회**. 라운드별 진행 |

### 토론 흐름 (2.7부터)

1. 사용자가 주제 입력 → 1라운드 시작
2. 한 라운드 = **Claude 발언 → ChatGPT 발언 → Duet 사회 정리**(쟁점 정리 + 마지막 줄 `질문: …`)
3. 라운드가 끝나면 멈추고 버튼 3개: **다음 라운드 / 마무리 / 새 주제**
   - 입력창에 쓴 말은 다음 라운드에 "청중(사용자)이 덧붙인 말"로 함께 전달
   - 마무리: 두 토론자가 결론, Duet이 최종 종합 후 토론 종료
   - 새 주제: 지금 토론을 닫음(한쪽이 계속 실패할 때 탈출구)
4. 진행 중에는 보내기 버튼이 멈춤(X)으로 바뀜. 멈추면 그 라운드만 멈추고 토론은 열린 채로 남음

기록이 남는 곳: Claude는 claude.ai에 "Doets 토론: 주제" 대화방, ChatGPT는 임시 채팅(기록 없음), Duet은 위젯의 Duet 채널.

## 3. 코드 구조 (`app/src/main/java/com/dbsuperss/aichatwidget/`)

| 파일 | 역할 |
|---|---|
| `Agent.kt` | `Agent`(DUET, DOTS), `ChatMessage`, `Speaker`(HOST, CLAUDE, GPT), `AgentClient` 인터페이스 |
| `Store.kt` | SharedPreferences 상태(모드, 대화, 상태 문구, 토론 상태). `timeOrNull`/`chronological` 정렬 |
| `Http.kt` / `WebFetch.kt` | 쿠키를 실은 요청. `viaBrowser=true`면 숨은 WebView 안 `fetch()`로 보냄(Cloudflare 통과용) |
| `DuetClient.kt` | Duet 채널 API. 위젯 전용 채널 "home-widget" 자동 생성 |
| `DotsClient.kt` | Dots API(`/backend-api/tbo/primary`, 메시지 방) |
| `ClaudeChat.kt` | claude.ai **일반 대화**(토론자 Claude). 대화방 생성 → completion 스트림 파싱 → 대화 트리로 보정 |
| `GptChat.kt` | ChatGPT **일반 대화**(토론자). 숨은 WebView로 `chatgpt.com/?temporary-chat=true`를 열고 입력·전송·답 읽기를 DOM으로 자동화 |
| `ChatWorker.kt` | 일반 메시지 보내기·답 기다리기·주기 새로고침(WorkManager) |
| `DebateWorker.kt` | 토론 엔진. 한 번 실행에 한 발언, 다음 발언을 이어 붙임(WorkManager 10분 제한 때문) |
| `ChatActivity.kt` | 대화창(팝업). 위젯 자리에서 펼치기, 키보드 처리, 토론 화면 |
| `ChatWidgetProvider.kt` / `WidgetListService.kt` | 홈 위젯. Android 12+는 `RemoteCollectionItems`, 미만은 서비스 |
| `ChatBubbles.kt` | 말풍선. 토론은 Claude 왼쪽, ChatGPT 오른쪽, 사회·주제 가운데 |
| `AppIcons.kt` | 설치된 앱 아이콘 찾기, 발언자 아이콘(없으면 첫 글자), 토론 탭 아이콘(Doets 로고) |
| `MainActivity.kt` | 설정: 로그인/로그아웃, 테마, 위젯 추가, Duet 채널 직접 지정 |
| `LoginActivity.kt` | 사이트 로그인용 WebView |
| `Motion.kt`, `UiTheme.kt`, `Downloads.kt` | 애니메이션, 테마, 첨부 내려받기 |

리소스: 앱 아이콘은 `mipmap-anydpi-v26/ic_doets*.xml`(적응형) + `drawable-v33/ic_doets_monochrome.xml`(테마 아이콘). 원본 디자인 파일은 사용자가 준 `Doets_C.zip`.

### 토론 엔진의 안전장치 (리뷰에서 나온 것)

- `debateGen`: 라운드·토론마다 바뀌는 번호. 멈춘 뒤 늦게 끝난 작업은 아무것도 쓰지 않음
- `debate_sent`: Duet에 이미 보낸 사회 요청 id. 재실행 때 다시 보내지 않고 답만 기다림
- 같은 차례(`debate-<gen>-<turn>-`) 발언이 이미 있으면 저장·다음 차례 잇기를 건너뜀(네트워크 끊김 재실행 대비)
- `isStopped`인 작업은 토론을 끝내거나 저장하지 않음
- 멈추면 다음 라운드는 새 Claude 대화방(겹치는 요청 방지). ChatGPT는 새 질문이 예전 질문을 끝냄
- 사회 진행 중에는 Duet에 일반 메시지 보내기를 막음(사회자 답 식별 위해)
- 답이 시간 안에 안정되지 않으면(쓰다 만 답) 발언으로 남기지 않고 라운드를 멈춤

## 4. 빌드·배포 절차

```bash
export ANDROID_HOME=<Android SDK 경로>     # 이 세션에서는 스크래치 폴더에 설치했음
cd AIChatWidget
# 1) app/build.gradle.kts 의 versionCode, versionName 올리기
# 2) 빌드 + 검사 + 렌더 테스트 + 설치 파일
gradle dist lintDebug recordPaparazziDebug
# → dist/Doets-<versionName>.apk (예전 APK는 지우고 최신 하나만 커밋: git add -f)
```

- 규칙은 `AIChatWidget/CLAUDE.md`에 있음(설치 파일 이름에 버전, 매번 버전 올리기, dist엔 최신 하나).
- 서명: `app/widget-debug.keystore`(디버그 키, 비밀번호 android). 같은 키라 덮어 설치하면 로그인·대화가 유지됨.
- 테스트: `ScreensTest`(Paparazzi 화면 렌더, 이미지는 `app/src/test/snapshots/images`), `OrderTest`(정렬), `DebateTest`(프롬프트·스트림 파싱). 2.9 기준 15개 모두 통과, lint 오류 0.
- 시스템 `gradle` 8.14.3, AGP 8.7.3, Kotlin 2.0.21, compile/target SDK 35, min SDK 26.

## 5. 아직 확인 못 한 것 (실기기·실계정 미검증)

모든 검증은 빌드·lint·단위 테스트·화면 렌더까지다. 아래는 폰에서 처음 확인해야 한다.

1. **ChatGPT 일반 대화(GptChat)**: DOM 자동화라 가장 취약. 셀렉터 `#prompt-textarea`, `[data-testid="send-button"]`, `[data-testid="stop-button"]`, `[data-message-author-role="assistant"]`, 로그인 판별 `[data-testid="login-button"]`. 붙어 있지 않은 WebView에서 페이지가 제대로 돌아가는지도 미확인.
2. **Claude 일반 대화(ClaudeChat)**: `/api/organizations/{org}/chat_conversations`, `/completion`(SSE: `completion` 또는 `content_block_delta`), `parent_message_uuid` 처리.
3. **Duet 시각 형식**: 2.8에서 여러 형식을 읽고 못 읽으면 글자 순서로 비교하게 했음. 실제 형식은 아직 모름.
4. 키보드 처리(2.3, 2.5 수정), Glass 흐림, Auto 테마 색, Duet 아이콘 찾기.

## 6. 남은 일·알려진 문제

- 위 5번의 실기기 확인. 실패하면 상태 문구 스크린샷을 받아서 고치기
- Auto 테마: 다크 모드·배경화면이 바뀌면 위젯 글자색이 다음 새로고침까지 안 바뀔 수 있음. Android 12+에서 `RemoteViews.setColorStateList`로 고칠 것
- Glass 테마 설정 화면에 흐린 런처가 비치는 문제, 시스템 전환 애니메이션이 겹칠 가능성(미확인)
- 아이콘 꾸러미의 글자 로고·시작 화면 이미지는 아직 안 씀(설정 화면 제목 옆, 첫 화면에 쓸 수 있음)
- 보류: 메시지 허브(피클, 에이닷, 카톡, 텔레그램)는 사용자가 무리라고 판단해 접음. Gemini 토론자는 사용자가 빼라고 함

## 7. 작업 방식 메모

- 사용자와는 한국어로 대화. 빌드할 때마다 버전을 올리고 APK를 보냄(필요하면 zip으로).
- 사용자가 스크린샷으로 버그를 알려 줌 → 원인 설명 후 고치고 새 버전.
- 큰 기능 뒤에는 "코드리뷰"를 요청하는 편. 리뷰 지적은 보통 "다 고쳐줘".
- 이 클라우드 세션에서는 사용자의 Windows PC 폴더에 접근할 수 없음. 파일은 채팅 첨부로 받음.
- 작업 기록 노트: Google Drive의 Obsidian 볼트에 "AIChatWidget 작업 정리"가 있으나 1.x 시절 내용이라 갱신 필요.

## 8. 버전 기록

| 버전 | 내용 |
|---|---|
| 1.0–1.4 | 위젯·대화창, 테마, 스프링, 스크롤, 첨부, 위젯 자리에서 펼치기 |
| 1.5–1.9 | 리뷰 수정, 주기 새로고침, Glass·Auto 테마, 로고, 키보드 |
| 2.0 | Duet·Dots 토론 탭, 이름 Doets |
| 2.1 | 라운드별 토론, 리뷰 5건 |
| 2.2–2.5 | 키보드 가림 수정(재계산, 각 부분 높이 측정, 목록 weight), 설치 파일 버전 이름, 새 아이콘 |
| 2.6 | 같은 시각 메시지 순서 |
| 2.7 | 토론을 Duet 사회 + Claude·ChatGPT 일반 대화로 |
| 2.8 | Duet·토론 글 거꾸로 흐름 수정, dist 복사 수정 |
| 2.9 | 리뷰 4건: 위젯 안내, 새 주제 버튼, 겹치는 요청, 중복 차례 |
