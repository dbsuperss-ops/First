# Doets (AIChatWidget)

- 설치 파일은 `gradle dist`로 만든다. 결과는 `dist/Doets-<versionName>.apk`이고 파일 이름에 버전이 꼭 들어간다.
- 새로 빌드해 사용자에게 보낼 때는 `app/build.gradle.kts`의 `versionCode`와 `versionName`을 올린다.
- 예전 버전 APK는 `dist/`에 남겨 두지 않고 최신 하나만 둔다.
