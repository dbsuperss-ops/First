# Filewitch Werkstatt 테마 — Avalonia 적용 안내

이 폴더는 **시안(`../mockups`)을 Avalonia 11.2로 옮긴 실행 가능한 미리보기 프로젝트**다. .NET 8에서 빌드되며, 렌더 결과는 `shots/`에 있다.

```
dotnet run                    # 결과 화면 창을 띄움
dotnet run -- --shots shots   # 결과·스캔 중·처리 중·완료 화면을 PNG로 저장
```

## 들어 있는 것

| 파일 | 역할 | 앱으로 옮길 때 |
|---|---|---|
| `Themes/Tokens.axaml` | 색, 글꼴, 글자 크기, 선 굵기, 간격, 장부 열 폭 | 그대로 복사 |
| `Themes/Controls.axaml` | 버튼(primary·secondary·quiet·sm·link·nav), 입력칸, 체크박스, 처리 방식 선택기, 꼬리표, 텍스트 역할(h1, h2, figure, label, mono) | 그대로 복사 |
| `Controls/WitchProgress.cs` | 마녀 스프라이트 컨트롤: Loop(진행률 모름), Progress(프레임 4~9), Done(마지막 프레임), ReduceMotion | 그대로 복사 |
| `Controls/Ledger.cs` | `FateSelector`(유지·이동·격리·삭제), `Fate` enum | 그대로 복사. 앱의 ViewModel 값과 `Selected`를 바인딩 |
| `Controls/FileRow.cs` | 장부 한 줄(시안 재현용, 정적 속성) | **참고용**. 앱에서는 ItemsControl + DataTemplate으로 다시 짤 것 |
| `Views/*.axaml` | 사이드바, 결과 화면, 진행 화면 | **배치 참고용**. 앱의 기존 View에 구조를 옮길 것 |
| `Assets/Fonts/*.ttf` | Jost Bold, Karla Regular·SemiBold, Noto Sans KR Regular·SemiBold·Bold, JetBrains Mono Regular (모두 OFL) | 복사. 가변 글꼴은 Avalonia에서 가장 얇게 그려지므로 굵기별 고정 파일로 만들어 두었다 |
| `Assets/Sprites/witch_*.png` | 솥 끓이기(112×140×6), 소환 의식(158×176×10) | 복사. **1배 크기로만 쓸 것** |

## 앱에 붙이는 순서

1. `Themes/`, `Controls/`, `Assets/`를 앱 프로젝트에 복사하고 csproj에 `<AvaloniaResource Include="Assets\**" />`를 넣는다.
2. **어셈블리 이름 바꾸기**: `Tokens.axaml`의 글꼴 경로와 `Controls.axaml`의 `ResourceInclude`, `ProgressWindow.axaml.cs`의 스프라이트 경로에 있는 `Filewitch.Theme.Preview`를 앱의 어셈블리 이름으로 바꾼다.
3. `App.axaml`의 `FluentTheme` 바로 아래에 다음 줄을 넣는다.
   `<StyleInclude Source="avares://<앱 어셈블리>/Themes/Controls.axaml" />`
4. 기존 View의 색·모서리·그림자 값을 지우고 토큰과 클래스로 바꾼다. 화면 XAML에 `#` 색 값이 남지 않게 한다.
5. 진행 화면에 `WitchProgress`를 놓는다.
   - 스캔 초반(진행률 모름): `Mode="Loop"`, 솥 시트, `FrameWidth="112"`
   - 진행률을 알 때: `Mode="Progress"`, 의식 시트, `FrameWidth="158"`, `Progress`를 0~1로 바인딩
   - 완료: `Mode="Done"`
   - `ReduceMotion`은 Windows "애니메이션 효과" 설정과 연결한다(꺼져 있으면 true).
6. 900×600, 1440, 1920에서 실행해 `../screens/*.png`와 비교한다.

## 지켜야 할 것

- 장식 금지(그림자, 둥근 모서리, 그라데이션, 질감). 표가 카드보다 먼저다.
- 원색은 뜻이 하나씩이다: 파랑 = 이동·초점, 노랑 = 격리·주의, 빨강 = 삭제·오류, 검정 = 유지·주 버튼.
- 확인 창, 경고, 빈 상태에는 마녀를 넣지 않는다.
- 안전 규칙은 `../../screen-inventory.md`의 [필수]를 그대로 따른다(기본 버튼 = 취소, 기본 처리 = 보관함, 숫자 입력 확인).

## 이 미리보기에 없는 것

- 확인 창, 빈 상태, 스캔 실패 화면은 HTML 시안(`../mockups/Confirm.html` 등)만 있다. 같은 클래스로 만들면 된다.
- 실제 데이터 바인딩, 명령, 상태 전환은 앱의 ViewModel이 맡는다.
- Avalonia 테두리는 점선을 지원하지 않는다. 그래서 기준 폴더 칸은 실선 테두리에 "기준 폴더 (지우지 않음)" 글자로 구분했다.
