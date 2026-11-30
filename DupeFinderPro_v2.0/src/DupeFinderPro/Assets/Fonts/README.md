# 내장 글꼴

이 폴더의 글꼴은 앱을 시작할 때 `App.axaml.cs`(`BuildBodyFont`)가 찾아 씁니다. 파일이 없으면 그 글꼴은 빼고 Windows 기본 글꼴(Malgun Gothic)로 이어 갑니다.

| 역할 | 파일 이름 (앞부분만 맞으면 됨) | 받는 곳 | 라이선스 |
|---|---|---|---|
| 라틴 | `Chillax-Medium.otf`, `Chillax-Semibold.otf` | Fontshare (fontshare.com/fonts/chillax) | ITF Free Font License: 앱 내장 허용, **파일 수정(서브셋·형식 변환) 금지**. 받은 파일을 그대로 넣는다. |
| 라틴 (Chillax가 없을 때) | `Fredoka-*.ttf` | Google Fonts | OFL |
| 한글 | `Pretendard-Regular.otf`, `-Medium`, `-SemiBold` | github.com/orioncactus/pretendard | OFL |

- Chillax가 있으면 Fredoka는 쓰지 않습니다.
- Malgun Gothic은 경로의 `\`를 `₩`로 그립니다. Pretendard를 넣으면 `\`로 보입니다.
