# Fonts (Filewitch · Terminal 테마)

모든 글자는 고정폭이다. 라틴은 Martian Mono, 한글은 D2Coding.

| 파일 | 가족 이름 | 굵기 | 원본 |
|---|---|---|---|
| FWMonoText-Regular.ttf | FW Mono Text | 400 | Martian Mono 1.1.0 `NrRg` (좁은 폭) |
| FWMonoText-SemiBold.ttf | FW Mono Text | 600 | Martian Mono 1.1.0 `NrMd` |
| FWMonoDisplay-Regular.ttf | FW Mono Display | 400 | Martian Mono 1.1.0 `sWdRg` (넓은 폭) |
| FWMonoDisplay-Bold.ttf | FW Mono Display | 700 | Martian Mono 1.1.0 `sWdMd` |
| D2Coding-Regular.ttf | D2Coding | 400 | D2Coding 1.3.2, 수정 없음 |
| D2Coding-Bold.ttf | D2Coding | 700 | D2Coding 1.3.2, 수정 없음 |

## 왜 이름을 바꿨나

Avalonia는 굵기마다 가족 이름이 다르면 굵은 글자를 못 찾는다. Martian Mono 정적 파일은 폭·굵기마다 가족 이름이 달라서
(`Martian Mono Nr Rg` 등) 이름표(name 1·2·4·6·16·17)와 OS/2 굵기 값만 고쳐 두 가족으로 묶었다. 글자 모양은 그대로다.
Martian Mono 라이선스에는 Reserved Font Name이 없지만, 원본과 구분하려고 `FW Mono`라는 이름을 붙였다.
D2Coding은 Reserved Font Name이 있으므로 손대지 않았다.

## 라이선스

- Martian Mono: SIL OFL 1.1 — `MartianMono-LICENSE.txt` (https://github.com/evilmartians/mono)
- D2Coding: SIL OFL 1.1 — `D2Coding-LICENSE.txt` (https://github.com/naver/d2codingfont)
