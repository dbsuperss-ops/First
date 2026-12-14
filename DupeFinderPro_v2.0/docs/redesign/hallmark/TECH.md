# 언어·도구 검토: C# + Avalonia를 계속 쓸 것인가

기준: `feat/filewitch-redesign` (2026-11-30). 결론부터: **C#(.NET)은 그대로 둔다. 화면 도구도 Avalonia를 유지하는 것을 권한다.** 다만 시안을 픽셀 단위로 옮기는 것이 가장 중요하다면 "WPF/WinForms + WebView2(Blazor Hybrid)"가 유일한 진지한 대안이다.

## 1. 바꾸면 안 되는 부분: C# 백엔드

이 앱의 값어치는 화면보다 **안전 장치**에 있다 (2026-11-26 사고 이후 넣은 것들).

- 파일 ID·정션·하드 링크 판별, 마지막 사본 보존, 보관함(작업 단위 되돌리기), 휴지통 셸 호출, 작업 계획 저장 뒤 실행, 5,000개 한도.
- Windows 전용 API를 쓰는 파일이 13개 있다 (`FileIdentityReader`, `ShellRecycleBin`, `StagingStore`, `WindowsSchedulerService` 등).
- 이 동작을 지키는 검사 프로그램(`tests/DupeFinderPro.Checks`, 약 1,700줄)이 C# 소스를 직접 컴파일해 돌린다.

Rust(Tauri)나 Node(Electron)로 옮기면 이 로직과 검사를 처음부터 다시 써야 한다. 얻는 것은 화면뿐이고, 잃을 수 있는 것은 "파일을 잘못 지우지 않는다"는 보증이다. **언어를 바꿀 이유가 없다.**

## 2. 화면 도구 비교

| | Avalonia (지금) | WPF + WebView2 (Blazor Hybrid) | WinUI 3 | Tauri / Electron |
|---|---|---|---|---|
| C# 로직·검사 재사용 | 그대로 | 그대로 (ViewModel은 Razor로 다시 묶음) | 그대로 | 다시 작성 |
| Hallmark 시안(HTML/CSS) 옮기기 | XAML로 다시 그림. 토큰·카드지 버튼·마녀는 이미 옮겼음 | 거의 그대로 (CSS 토큰, 종이 질감, 찢긴 가장자리, 글꼴 대체) | XAML로 다시 그림. Fluent 기본 모양과 싸워야 함 | 그대로 |
| 한글 글꼴 대체(Chillax → Pretendard) | 됨 (글꼴 목록 대체) | 됨 (CSS) | 됨 | 됨 |
| 수천 그룹 가상화 | 됨 (VirtualizingStackPanel, 이미 측정함) | 됨 (Virtualize) | 됨 | 됨 |
| 배포 | 단일 exe, 자체 포함 (지금 설치 프로그램 그대로) | WebView2 런타임 필요 (Windows 11은 기본 포함) | MSIX/Windows App SDK 런타임, 배포가 가장 까다로움 | 런타임 동봉, 용량 큼 |
| 메모리 | 낮음 | WebView2 프로세스만큼 더 씀 (대략 100MB 안팎) | 낮음 | 높음 |
| 바꾸는 비용 | 없음 | 화면 11개와 바인딩을 Razor로 다시 작성 | 화면 전체 다시 작성 | 앱 전체 다시 작성 |

## 3. 권하는 길

1. **Avalonia 유지.** 1차 작업에서 토큰(`Styles/Tokens.axaml`), 카드지 버튼, 처리 방식 선택기, 마녀 스프라이트, 좁은 창 배치가 모두 Avalonia로 옮겨졌고 빌드·검사도 통과했다. 이번 시안의 나머지 화면(표 중심 배치, 폴더 표 + 종류 선택, 상태별 화면)도 같은 부품으로 만들 수 있다.
2. Avalonia로 옮길 때 손이 더 가는 것: 종이 질감(지금처럼 PNG 타일로 대신), 찢긴 가장자리(이번 시안은 쓰지 않음), CSS `:has()`로 만든 시안 상태 막대(앱에는 필요 없음). 막히는 것은 없다.
3. **다시 생각할 시점:** 화면을 시안과 픽셀 단위로 맞추는 일이 반복해서 비용이 되거나, 디자인을 웹(HTML)으로 계속 받기로 정한다면 그때 WPF + WebView2(Blazor Hybrid)로 화면만 옮긴다. C# 로직과 검사는 그대로 쓴다.

## 4. 이 판단에서 확인하지 않은 것

- WebView2 방식의 메모리·시작 시간은 이 앱으로 재 보지 않았다. 위 숫자는 일반적인 값이다.
- Chillax 글꼴 파일은 아직 저장소에 없다 (`src/DupeFinderPro/Assets/Fonts/README.md`).
