# AI 대화 위젯 (Claude Duet · ChatGPT Dots)

홈 화면 위젯에서 **Claude Duet**과 **ChatGPT Dots**에게 바로 말을 거는 안드로이드 앱입니다.
위젯 위쪽 버튼으로 두 에이전트를 번갈아 고릅니다.

## 화면
| Refract | Midnight |
| --- | --- |
| ![](app/src/test/snapshots/images/com.dbsuperss.aichatwidget_ScreensTest_widget_widget-refract.png) | ![](app/src/test/snapshots/images/com.dbsuperss.aichatwidget_ScreensTest_widget_widget-midnight.png) |

설정 화면에서 테마(Refract, Midnight)를 고르면 위젯, 대화창, 설정 화면이 함께 바뀝니다.
화면 이미지는 `./gradlew recordPaparazziDebug`로 기기 없이 다시 그릴 수 있습니다.

## 동작
- 위젯: `[Claude Duet] [ChatGPT Dots]` 전환 버튼, 최근 대화, 입력창, ↻ 새로고침, ↗ 공식 앱에서 열기
- 위젯의 대화 목록은 위젯 안에서 바로 스크롤됩니다.
- 입력창을 누르면 홈 화면 위에 작은 대화창이 뜹니다. 안드로이드 위젯은 키보드 입력을 직접 받을 수 없어서입니다.
- 보낸 뒤 창을 닫아도, 답장은 백그라운드에서 받아 위젯에 표시됩니다(WorkManager).
- Duet: 위젯 전용 비공개 채널 `home-widget`을 만들어 대화합니다. 메모리, 연결된 앱 같은 Duet 기능을 그대로 씁니다.
- Dots: 계정의 기본(primary) Dot과 대화합니다. 공식 앱에 보이는 Dot 대화와 같은 대화방입니다.
- 첨부: Dots는 파일 보내기(20MB까지)와 내려받기 모두 됩니다. Duet은 받은 파일 내려받기만 실험적으로 지원하고, 보내기는 아직 안 됩니다.
- 대화창은 손끝에 스프링으로 반응합니다: 누르면 눌렸다 튀어나오고, 전환 표시가 미끄러지고, 손잡이를 끌어내리면 닫힙니다. 시스템에서 애니메이션을 끄면 움직임도 꺼집니다.
- 승인 요청, 작업 카드는 위젯에 표시만 하고, 처리는 ↗ 버튼으로 공식 앱에서 합니다.

## 설치
1. `dist/Doets-<버전>.apk`(가장 높은 버전)를 폰에서 받아 설치합니다(출처를 알 수 없는 앱 허용 필요).
2. 앱을 열고 **Claude 로그인**, **ChatGPT 로그인**을 각각 합니다. 이메일 로그인을 쓰세요. 앱 안 웹 화면에서는 Google 로그인 버튼이 막힐 수 있습니다.
3. **위젯 추가**를 누르거나, 홈 화면을 길게 눌러 위젯 목록에서 추가합니다.

## 직접 빌드
```sh
echo "sdk.dir=/path/to/android-sdk" > local.properties
./gradlew assembleDebug   # app/build/outputs/apk/debug/app-debug.apk
```

## 주의
- 공식 API가 없어 **비공식 웹 프로토콜**을 씁니다. 참고한 코드는 다음 두 곳입니다.
  - Duet: [heterodoxin/claude-duet-proxy](https://github.com/heterodoxin/claude-duet-proxy)
  - Dots: [beeper/chatgpt-dots](https://github.com/beeper/chatgpt-dots)
- 서비스가 프로토콜을 바꾸면 예고 없이 동작이 멈출 수 있습니다. 각 서비스 약관상 허용되지 않을 수도 있습니다.
- 로그인 세션 쿠키는 이 폰의 WebView 저장소에만 있고, 이 앱은 그것을 다른 곳으로 보내지 않습니다.
  다만 세션 쿠키는 계정 전체 권한이라서, 폰을 잃어버리면 각 서비스에서 로그아웃(세션 종료)하세요.

## 코드 위치
| 파일 | 역할 |
| --- | --- |
| `ChatWidgetProvider.kt` | 위젯 화면, 전환·새로고침 버튼 |
| `ChatActivity.kt` | 위젯 위에 뜨는 대화 팝업 |
| `ChatWorker.kt` | 보내기와 답장 대기, 위젯 갱신 |
| `DuetClient.kt` / `DotsClient.kt` | 각 서비스 웹 프로토콜 |
| `LoginActivity.kt` / `MainActivity.kt` | 로그인, 설정 |
