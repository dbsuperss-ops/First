docs/redesign/HANDOFF.md (v2, Werkstatt) 를 읽고 그 내용대로 DupeFinder Pro를 "Filewitch" 재디자인으로 구현해 줘.

- 기준: docs/screen-inventory.md 의 [필수] 안전 규칙은 절대 약하게 만들지 말 것. 인계서와 어긋나면 screen-inventory.md 를 따를 것.
- 시안: docs/redesign/mockups/*.html (브라우저로 열어 볼 것), 캡처: docs/redesign/screens/*.png
- 색: docs/redesign/colors.json → Avalonia ResourceDictionary 하나로. 화면 XAML에 색 값을 직접 쓰지 말 것.
- 마녀 스프라이트: docs/redesign/sprites/witch_*.png 만 사용 (원본 1배 크기, 움직임 줄이기 시 현재 프레임 한 장). filewitch_*.png 와 v1(Hum) 시안은 쓰지 말 것
- 범위: HANDOFF.md 0장과 12장의 순서대로. 11장의 질문은 구현 전에 나에게 먼저 물어볼 것.
- 새 브랜치에서 작업하고, 단계마다 빌드가 되는지 확인할 것.
