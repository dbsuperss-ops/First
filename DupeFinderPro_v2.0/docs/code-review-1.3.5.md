# Filewitch 1.3.5 개선 및 코드 재검토

2026년 12월 14일 · Windows x64 · .NET 10

1.3.4에서 발견한 9건을 수정했다. 보관함 비우기와 복원은 별개의 동작으로 확인해 총 10가지 상황을 다시 실행했다. [자동 검사](../tests/DupeFinderPro.Checks/FollowUpChecks.cs)에는 같은 내용의 교체 파일, 잘못된 실행 시각, 복원 직후 중단 등도 포함했다.

## 재검토 결과

**재검토에서 추가로 발견한 파일 삭제 문제도 수정했다.** [파일 복사 처리](../src/DupeFinderPro/Infrastructure/FileSystem/FileOperationService.cs)는 복사용 임시 파일을 만들지 못했을 때도 같은 이름의 기존 파일을 삭제했다. 이동할 수 없는 테스트 원본과 기존 `.dfp-partial` 파일로 재현했다. 이제 이번 작업에서 생성한 파일의 ID와 일치할 때만 정리하며, 같은 조건에서 원본과 기존 임시 파일이 모두 남았다.

실행 중 변경에 대비해 보관함 해시 계산 직후 폴더 내용을 다시 확인하도록 했다. 복원 재시도 시 예약했던 경로를 새 파일이 차지했다면 기존 파일을 남기고 다른 이름을 선택한다. 검토한 범위에서 추가로 재현된 미해결 P1·P2 문제는 없다.

## 1.3.4 리뷰 후 변경점

| 번호 | 확인한 동작 | 관련 코드 |
|---|---|---|
| 1 | A의 예약 등록 중 별도 프로세스가 B의 자동 실행을 해제했다. A를 저장한 뒤에도 B는 꺼진 채로 남고 B의 예약 실행은 파일을 옮기지 않았다. | [설정 변경](../src/DupeFinderPro/Application/ScenarioChanges.cs), [저장소](../src/DupeFinderPro/Infrastructure/Organize/JsonScenarioRepository.cs) |
| 2 | 감시를 켠 뒤 다른 프로세스에서 허용을 해제했다. 이후 생성한 파일이 원본 위치에 남았다. 저장된 설정을 확인하지 못하는 경우에도 이동을 보류한다. | [감시](../src/DupeFinderPro/Infrastructure/Organize/WatcherService.cs) |
| 3 | 8바이트 보관 파일을 4,000바이트 파일로 바꾸면 비우기와 복원이 모두 중단된다. 같은 내용과 다른 ID, 같은 ID와 다른 내용도 각각 검사했다. | [보관함](../src/DupeFinderPro/Infrastructure/FileSystem/StagingStore.cs) |
| 4 | 20바이트 미만 규칙으로 미리 본 원본이 128바이트로 바뀌면 실행하지 않는다. 파일 ID, 내용 해시, 분류 규칙과 목적지를 재검증한다. | [파일 분류](../src/DupeFinderPro/Infrastructure/Organize/ClassifyService.cs) |
| 5 | 잠긴 원본 때문에 덮어쓰기가 실패해도 기존 대상이 복원됐다. 새 파일과 충돌하거나 확인이 불가능하면 기존 내용을 보관함에 두고 경로를 알린다. | [덮어쓰기](../src/DupeFinderPro/Infrastructure/Organize/ClassifyService.cs) |
| 6 | 8:30 입력은 08:30으로 저장하고 등록한다. 잘못된 시각이나 빈 요일 선택은 저장 전에 알린다. | [예약 등록](../src/DupeFinderPro/Infrastructure/Organize/WindowsSchedulerService.cs) |
| 7 | 기록 삭제 동의 후 새 이동이 추가되면 기존 기록과 새 기록을 모두 유지하고 재확인을 안내한다. | [기록 화면](../src/DupeFinderPro/ViewModels/Organize/OrganizeLogViewModel.cs) |
| 8 | 복원 예정 경로를 먼저 저장한다. 저장이 막히면 파일 이동을 시작하지 않는다. 복원 직후 중단된 경우 다시 실행하면 ID와 해시를 확인해 완료된 기록을 정리한다. | [복원 기록](../src/DupeFinderPro/Infrastructure/Organize/JsonOrganizeLogRepository.cs) |
| 9 | 삭제할 수 없는 기록 파일을 잠그고 삭제를 요청하면 실패를 알리고 기록을 유지한다. | [기록 삭제](../src/DupeFinderPro/ViewModels/Organize/OrganizeLogViewModel.cs) |

## 검증과 사용상 제한

- 기존 150개와 신규 23개를 합친 173개 검사가 모두 통과했다. 별도 프로그램에서 이전 실패 상황 10개를 두 차례 검증했다. 두 검사 사이에는 중복 범위가 있다. 앱 Release 빌드와 검사 프로젝트 빌드는 모두 경고 0건, 오류 0건이었다.
- 파일 잠금, 이동, 폴더 감시와 두 프로세스의 설정 변경에는 실제 Windows 임시 파일을 사용했다. 휴지통은 테스트 폴더만 처리하거나 요청을 기록하는 대역으로 확인했다. 예약은 등록 명령을 검증하고 앱의 예약 실행 코드를 직접 호출했다. 실제 Windows 작업 스케줄러 시각 실행, 휴지통 보내기, 설치·제거, USB·네트워크 장치와 화면 조작은 확인하지 않았다.
- 이전 보관 기록에 해시가 없으면 자동 복원과 비우기를 보류한다. 보관함 화면에 표시된 폴더에서 직접 내용을 확인해야 한다. 기존 정리 기록의 파일 ID 또는 해시가 없을 때도 자동 되돌리기는 보류한다.
- 기존 예약에 실행 요일이 없거나 시각이 잘못 저장된 경우 예약 실행을 건너뛴다. 시각과 실행 요일을 확인하고 다시 저장해야 한다.
- 파일 내용을 읽어 비교하므로 큰 파일이나 느린 저장 장치에서는 미리보기·정리·보관함 처리가 길어질 수 있다. 외부 프로그램이 최종 확인과 Windows 파일 처리 사이에 경로를 바꾸는 경우까지 모두 방지한다고 보장할 수는 없다.
