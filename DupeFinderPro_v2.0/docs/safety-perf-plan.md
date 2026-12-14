# DupeFinderPro 안전성·성능 개선 설계와 절차 (2026-11-28)

이 문서는 2026-11-28 취약점 점검(11개)과 다른 도구 조사 결과(HANDOFF.md의 두 절)를 구현하기 위한 설계, 작업 순서, 절차를 한곳에 모은 것이다. 아직 아무것도 구현하지 않았다. 숫자로 적은 기준값(건수, 용량, 일수)은 제안값이고 정해진 것이 아니다.

## 목차
1. 원칙
2. 현재 구조와 문제 위치
3. 목표 구조
4. 구성 요소 설계
5. 데이터 구조 변경
6. 작업 순서
7. 작업 절차서
8. 단계별 검사 항목
9. 위험과 확인할 것
10. 하지 않는 것

---

## 1. 원칙

기존 최우선 규칙 "어떤 조작을 해도 마지막 사본은 사라지지 않는다"에 두 가지를 더한다.

| 번호 | 규칙 | 막는 사고 |
|---|---|---|
| R1 | 어떤 조작을 해도 그룹의 마지막 사본은 사라지지 않는다 (기존) | 데이터 소실 |
| R2 | 그 위치에 있어야 하는 파일은 사본이 있어도 지우지 않는다 | 11-26 사고: 프로그램·저장소·백업이 깨짐 |
| R3 | 앱이 한 모든 처리는 앱 안에서 되돌릴 수 있고, 기록으로 확인할 수 있다 | 휴지통 자동 비우기·용량 초과로 인한 영구 소실, 남은 사본 추적 불가 |

판단이 애매하면 지우지 않는 쪽(보류)을 고른다. 안전 확인 창·경고 문구는 장난스럽게 바꾸지 않는다.

---

## 2. 현재 구조와 문제 위치

```mermaid
flowchart LR
  A[DuplicateScanViewModel<br/>검색 폴더·필터] --> B[FileScanner<br/>수집·제외]
  B --> C[DuplicateDetector<br/>크기→ID→앞 4KB→전체 해시]
  C --> D[PriorityAutoSelectStrategy<br/>남길 파일 추천]
  D --> E[ResultsViewModel<br/>중복 삭제·전체 적용]
  E --> F[확인 창<br/>파일 N개]
  F --> G[CleanupOrchestrator<br/>남는 사본 잠금·재해시]
  G --> H[ShellRecycleBin / FileOperationService]
  G --> I[JsonlCleanupLog]
  J[ClassifyService·WatcherService<br/>파일 분류] -.->|별도 경로| K[File.Move / File.Delete]
```

| 취약점 | 위치 | 원인 |
|---|---|---|
| 1 보호 폴더 없음 | `FileScanner.cs:8-21` | 제외 목록이 고정 문자열 몇 개뿐. 백업·`bin`/`obj`·점 폴더가 빠져 있다 |
| 2 휴지통 의존 | `CleanupOrchestrator.cs:171`, `ShellRecycleBin.cs` | 기본 삭제가 휴지통. 저장소 센스 30일 자동 비우기, 용량 11~26GB |
| 3 일괄 확인 한 번 | `ResultsViewModel.cs:301,346`, `ResultsView.axaml.cs:62` | 확인 창이 개수만 보여 준다. 상한 없음 |
| 4 남길 파일 선택 | `PriorityAutoSelectStrategy.cs` | 검색 폴더 순서 → 최신 수정 시각만 본다 |
| 5 남은 사본 기록 없음 | `ICleanupLog.cs`, `CleanupOrchestrator.cs:62` | 기록 항목에 남은 사본 경로가 없다 |
| 6 보호가 체크박스 하나 | `FileScanner.cs:152` | 시스템 폴더 보호가 `ExcludeSystemFiles`에 묶여 있다. 상위 폴더 속성은 보지 않는다 |
| 7 분류 덮어쓰기 | `ClassifyService.cs:154` | `File.Delete`로 영구 삭제. 같은 일괄 안의 이름 충돌도 덮어쓴다 |
| 8 분류 보호 없음 | `ClassifyService.cs:98-106` | 저장소·패키지 폴더 제외 없음, 정션을 따라감 |
| 9 감시 자동 실행 | `WatcherService.cs:75-95` | 사용자 확인 없음, 오류를 모두 숨김, 중복 정리와 동시에 돌 수 있음 |
| 10 목적지 검사 | `ClassifyService.cs:79-83` | 폴더 경계를 보지 않는 `StartsWith`, 절대·사용자 지정 목적지는 검사하지 않음 |
| 11 기타 | `FileOperationService.cs:175`, 패키지 | 빈 폴더 삭제 오류를 삼킴, `Tmds.DBus.Protocol 0.21.2`(NU1903) |
| 성능 | `DuplicateDetector.cs:31,123`, `FileIdentityReader.cs` | 병렬도 4 고정, 후보마다 파일을 열어 ID를 읽음, 끝부분 해시 없음 |

---

## 3. 목표 구조

```mermaid
flowchart LR
  A[검색 설정<br/>+ 기준 폴더] --> P[PathPolicy<br/>경로 분류]
  P --> B[FileScanner<br/>열거 중 FileId 수집]
  B --> V[DeviceProfile<br/>볼륨별 SSD·HDD·네트워크]
  V --> C[DuplicateDetector<br/>장치별 병렬도·끝부분 해시·캐시]
  C --> K[KeeperRanker<br/>경로 등급 우선]
  K --> E[ResultsViewModel]
  E --> R[PlanReview<br/>폴더별 요약·입력 확인]
  R --> G[CleanupOrchestrator]
  G --> Q[StagingStore<br/>볼륨별 격리·보존 기간]
  G --> L[CleanupLog v2<br/>배치·남은 사본]
  Q -.->|보존 기간 뒤 사용자가 비움| H[휴지통]
  O[ClassifyService·WatcherService] --> P
  O --> X[OperationGate<br/>정리·분류 배타 실행]
  G --> X
  O --> Q
```

바뀌는 것은 다음과 같다.

- 경로 판단은 `PathPolicy` 한곳에서 한다. 중복 정리와 파일 분류가 같은 규칙을 쓴다.
- 기본 처리는 휴지통이 아니라 앱이 관리하는 격리 보관소(`StagingStore`)다. 휴지통은 사용자가 보관소를 비울 때만 쓴다.
- 실행 전에 `PlanReview`가 폴더별 요약을 보여 주고, 규모가 크면 숫자를 입력해야 진행한다.
- 작업 기록에 배치 ID와 남은 사본을 남겨, 배치 단위로 되돌릴 수 있다.

---

## 4. 구성 요소 설계

### 4.1 PathPolicy (취약점 1, 6, 8)

새 파일: `Domain/Models/PathClass.cs`, `Application/PathPolicy.cs`. 기존 `FileScanner`의 `ProtectedSegments`·`AlwaysExcludedSegments`·`IsAlwaysExcluded`, `ClassifyService`의 `SystemDirs`·`IsSystemFile`을 이것으로 옮기고 옛 코드는 같은 변경에서 지운다.

```csharp
public enum PathClass
{
    Excluded,     // 수집하지 않음 (설정과 무관)
    Reference,    // 수집해 비교하지만 절대 처리하지 않음. 남는 사본으로만 쓴다
    Normal,       // 일반
    Disposable    // 임시·다운로드·scratch: 남길 파일로 고르지 않는다(경고)
}

public sealed record PathPolicyOptions(
    IReadOnlyList<string> ReferenceFolders,     // 사용자가 지정한 기준 폴더
    IReadOnlyList<string> UserExcludedFolders,  // 사용자가 지정한 제외 폴더
    bool IncludeRiskyFolders);                  // 위험 폴더 목록을 검사에 넣을지 (기본 false)

public sealed class PathPolicy
{
    public PathClass Classify(string fullPath, FileAttributes attrs);
    public PathClass ClassifyFolder(string folder);  // 상위 폴더마다 한 번만 계산해 캐시
    public string? Reason(string fullPath);           // 화면에 보일 이유: "Git 저장소", "백업 폴더" 등
}
```

분류 규칙(위에서 아래로, 먼저 맞는 것):

| 순서 | 분류 | 조건 | 끌 수 있나 |
|---|---|---|---|
| 1 | Excluded | 휴지통, `System Volume Information`, 격리 표식이 있는 폴더, 앱 격리 보관소 | 아니오 |
| 2 | Excluded | `%WINDIR%`, `Program Files`, `Program Files (x86)`, `ProgramData`, `Windows.old`, `AppData` | 아니오 (`ExcludeSystemFiles`에서 분리) |
| 3 | Excluded | 상위 폴더에 `.git`이 있음(저장소·워크트리) | 아니오 |
| 4 | Excluded | 위험 폴더 목록(아래) | `IncludeRiskyFolders`로만 |
| 5 | Excluded | 사용자 제외 폴더 | 사용자 |
| 6 | Reference | 사용자 기준 폴더와 그 하위 | 사용자 |
| 7 | Disposable | `%TEMP%`, `Downloads`, 경로에 `scratch`·`tmp`·`temp` 폴더 | 아니오 (판정만, 수집은 함) |
| 8 | Excluded | 숨김·시스템 속성 파일, 또는 숨김·시스템 속성 폴더 안의 파일 | `ExcludeSystemFiles` |
| 9 | Normal | 나머지 | |

위험 폴더 목록(폴더 이름 기준, 대소문자 무시):

- 패키지·도구: `node_modules`, `.venv`, `venv`, `site-packages`, `__pycache__`, `.next`, `.nuget`, `.cargo`, `.rustup`, `.gradle`, `.m2`, `.npm`, `.pnpm-store`, `.cache`, `vendor`
- 빌드 출력: `bin`, `obj`, `dist`, `build`, `out`, `target`, `Release`, `Debug`
- 점(.)으로 시작하는 모든 폴더(`.claude`, `.vscode` 등)
- 백업: 폴더 이름에 `backup`·`백업`이 들어간 폴더, `FileHistory`. 이름으로 못 찾는 백업은 사용자가 기준 폴더로 지정한다(9장)
- 설치형 앱 표시: 같은 폴더에 `.exe`와 `.dll`이 함께 있는 폴더 (판정 비용이 커서 폴더당 한 번만 본다)

설계 메모:
- 문자열 `Contains` 대신 경로를 폴더 이름 단위로 나눠 비교한다. `C:\Data`를 제외해도 `C:\Database`는 검사하는 기존 경계 규칙을 그대로 지킨다.
- 기준 폴더와 제외 폴더는 경로 문자열 외에 폴더 파일 ID로도 비교한다(정션·매핑 드라이브로 가리킨 같은 폴더).
- 검사 결과 화면에 "규칙으로 빠진 파일 N개(이유별)"를 보여 준다. 사용자가 왜 안 보이는지 알 수 있게 한다.

### 4.2 기준 폴더와 처리 대상 제한 (취약점 1)

- `ScanFilter`에 `ReferencePaths`를 더하고, 검색 설정 화면에 "기준 폴더(지우지 않음)" 목록을 추가한다. dupeGuru처럼 하위 폴더는 부모 분류를 물려받는다.
- `DuplicateGroupViewModel.Plan*`은 `PathClass.Reference` 파일을 작업 대상에서 뺀다. 파일별 버튼도 비활성화한다.
- `CleanupOrchestrator`에도 같은 검사를 둔다(화면 우회 방지). Reference 파일에 대한 작업이 들어오면 "기준 폴더의 파일이라 처리하지 않음"으로 보류한다.
- 모든 검색 폴더가 기준 폴더이면 Czkawka처럼 검사를 시작하지 않는다.

### 4.3 KeeperRanker (취약점 4)

`PriorityAutoSelectStrategy`를 대체한다(같은 인터페이스 `IAutoSelectStrategy`, 옛 클래스는 삭제).

정렬 기준(앞이 우선):
1. 경로 등급: Reference > Normal > Disposable
2. 검색 폴더 순서(`SourcePriority`)
3. 경로 깊이가 얕은 쪽 (fclones `least-nested`, Czkawka "가장 짧은 경로")
4. 수정 시각이 오래된 쪽 (rmlint 기본 `m`; 원본이 먼저 생겼을 가능성)
5. 경로 이름 순 (결과를 항상 같게)

남길 파일이 Disposable이면 그룹에 "남길 사본이 임시 폴더에 있음" 경고를 달고, "중복 삭제"의 일괄 계획에서는 그 그룹을 빼고 보류로 표시한다.

`CleanupOrchestrator.FindSurvivorAsync`도 후보를 같은 순서로 정렬해, 실제로 잠근 남는 사본이 추천 파일과 같아지게 한다.

### 4.4 PlanReview (취약점 3)

`ConfirmDeleteAsync(int count)`를 `ConfirmPlanAsync(PlanSummary summary)`로 바꾼다. 파일별 버튼과 일괄 처리가 모두 이 경로를 지나는 점은 유지한다.

```csharp
public sealed record PlanSummary(
    int Groups, int Files, long Bytes,
    IReadOnlyList<FolderLine> ByFolder,   // 상위 폴더(드라이브 아래 2단계)별 건수·용량, 많은 순
    IReadOnlyList<string> Warnings,       // "남길 사본이 임시 폴더", "같은 폴더에서 1,000개 이상" 등
    CleanupMode Mode);                    // Staging(기본) 또는 RecycleBin
public sealed record FolderLine(string Folder, int Files, long Bytes);
```

확인 창:
- 처리 방식, 그룹 수, 파일 수, 용량, 폴더별 상위 10줄, 경고를 보여 준다.
- "계획 저장(JSON)" 버튼으로 계획 전체를 파일로 남길 수 있다(fclones 보고서, rmlint JSON 참고).
- 제안 기준: 파일 200개 또는 5GB를 넘으면, 확인 버튼을 누르기 전에 파일 수를 직접 입력해야 한다.
- 제안 기준: 한 번에 실행할 수 있는 최대치는 5,000개. 넘으면 나눠서 실행하라고 안내한다.
- 기본 버튼은 "취소"(현재와 같음).

### 4.5 StagingStore: 격리 보관소를 기본 처리로 (취약점 2, 7)

새 파일: `Infrastructure/FileSystem/StagingStore.cs`. 지금의 격리(Quarantine)를 확장한다.

- 위치:
  - 파일이 있는 볼륨마다 `<볼륨 루트>\.DupeFinderPro-Staging\<배치ID>\<원래 경로>`
  - 같은 볼륨 안 이동이라 이름 바꾸기로 끝나고 디스크를 더 쓰지 않는다. 원래 폴더 구조를 유지해 사람이 봐도 알 수 있다.
  - 볼륨 루트에 폴더를 만들 수 없으면(권한, 9장 확인 사항) 그 볼륨은 사용자 프로필 아래 기존 격리 폴더로 옮긴다(다른 볼륨이면 기존의 복사→확인→원본 삭제).
- 표식 파일(`.dupefinderpro-quarantine`)을 두어 검사에서 항상 빠지게 한다(기존 규칙 그대로).
- 보존 기간: 제안 30일.
  - 앱을 시작할 때 기간이 지난 배치를 알려 주고, 사용자가 "비우기"를 누를 때만 휴지통으로 보낸다. 자동으로 비우지 않는다.
  - 저장소 센스는 앱 보관소를 건드리지 않는다. 휴지통과 Temp만 비운다.
- 화면: "보관함" 탭. 배치별 날짜·건수·용량, 배치 되돌리기, 배치 비우기.
- 처리 방식 선택: "보관함으로(기본)" / "휴지통으로". 휴지통을 고르면 확인 창에 "휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면 자동으로 비워져 되돌릴 수 없게 됩니다"를 보여 준다.
- 이동 방식은 fclones `link`처럼 "임시 이름(`.dfp-partial`) → 확인 → 확정" 패턴을 지금처럼 유지한다.

### 4.6 CleanupLog v2와 배치 되돌리기 (취약점 5)

`CleanupLogEntry`에 필드를 더하고 `Schema` 값으로 구분한다. 옛 줄도 읽을 수 있게 한다.

```csharp
public sealed record CleanupLogEntry(
    int Schema,                 // 2
    Guid BatchId,               // 한 번의 확인(동의)마다 하나
    DateTime Time,
    string Action,              // Stage, Delete(휴지통), Move, Restore, Purge
    string OriginalPath,
    string? NewPath,
    string ContentHash,
    long SizeBytes,
    string? SurvivorPath,       // 이 파일을 지울 때 잠가 둔 남는 사본
    FileIdentity? SurvivorId,
    string Outcome,
    string Message);
```

- 배치를 시작할 때 계획 전체(동의한 내용)를 `plan-<배치ID>.json`으로 먼저 저장한다. 앱이 중간에 꺼져도 무엇을 하려 했는지 남는다(ccg2 결론 3번).
- 다음 시작 때 끝나지 않은 배치가 있으면 기록과 디스크를 대조해 화면에 보여 준다.
- "배치 되돌리기"는 보관함으로 옮긴 파일을 원래 경로로 되돌린다. 원래 경로에 파일이 있으면 덮어쓰지 않는 기존 규칙을 유지한다.
- 휴지통으로 보낸 파일은 앱이 되돌리지 않는다. 기록만 보여 준다.

### 4.7 OperationGate: 정리와 분류의 배타 실행 (취약점 9)

- 앱 전체에 하나뿐인 `OperationGate`(SemaphoreSlim 1)를 둔다. 중복 정리 실행, 분류 실행, 감시가 일으킨 분류는 모두 이 문을 지난다.
- 감시가 문을 얻지 못하면 그 파일을 대기열에 넣고, 정리가 끝난 뒤 처리한다.
- 예약 실행(`--run-scenario`)은 앱의 다른 인스턴스와도 겹치지 않게, 이름 있는 Mutex(`Global\DupeFinderPro-Operation`)로 막는다.

### 4.8 파일 분류 안전화 (취약점 7, 8, 10)

`ClassifyService` 변경:
- **덮어쓰기:** 기존 대상 파일을 `File.Delete` 대신 StagingStore로 먼저 옮긴 뒤 이동한다. 보관함 이동이 실패하면 그 파일을 건너뛴다.
- **같은 일괄 안의 충돌:** `Preview`에서 대상 경로가 같은 결과가 둘 이상이면, 덮어쓰기 모드여도 두 번째부터 이름 바꾸기(`_1`)로 바꾸고 미리보기에 표시한다.
- **기본 충돌 처리:** organize처럼 이름 바꾸기(`rename_new`)를 기본으로 한다. 기존 시나리오의 Overwrite 값은 읽을 때 그대로 두되, 실행 전에 경고한다.
- **보호:** 수집 때 `PathPolicy`를 적용한다(Reference·Disposable 구분은 쓰지 않고 Excluded만). `AttributesToSkip`에 `ReparsePoint`를 더한다.
- **목적지 검사:**
  - 경계 비교 `IsUnder(child, parent)`를 하나 만들어 중복 정리와 함께 쓴다.
  - 절대·사용자 지정 목적지도 검사한다: PathPolicy의 Excluded 폴더나 원본 폴더 하위면 거부한다.
- **실패를 숨기지 않기:** `catch { }`를 없애고 파일별 결과(성공·건너뜀·실패와 이유)를 돌려준다. 기록은 OrganizeLog에 남긴다.
- **시뮬레이션 기본:** 실행 화면은 먼저 미리보기를 보여 주고 동의를 받는 지금 흐름을 유지한다. 감시와 예약 실행은 시나리오에 "자동 실행 허용"이 켜져 있을 때만 실제로 옮긴다(기본 꺼짐, 꺼져 있으면 기록만 남김).
- **감시 오류:** 감시 오류를 `organize-errors.jsonl`에 남기고, 앱 상단에 알린다.

### 4.8b 대량 처리 응답성 (A7, 2026-11-28 추가)

측정(`dc3306f`): 화면 스레드를 흉내 낸 한 스레드 위에서 2,000그룹을 일괄 삭제하면 14.2초 중 12.0초(85%) 동안 그 스레드가 묶이고, 가장 긴 한 번은 337ms다. 11-26 실제 작업 기록에서는 파일 사이 간격 중앙값이 95ms에서 1,004ms까지 계속 늘었다(휴지통 증가와 용량 초과 비우기로 추정).

- 그룹 실행(`CleanupOrchestrator.ExecuteAsync`)을 `Task.Run`으로 화면 밖에서 돌리고, 결과는 0.2초마다 모아 화면에 반영한다.
- 요약은 그룹이 끝날 때마다 전체를 다시 세지 않고, 바뀐 그룹만큼 더하고 뺀다.
- 휴지통 모드: 한 STA 스레드에서 IFileOperation 하나에 여러 파일(제안 100개)을 넣어 한 번에 보낸다. 파일마다 내용 확인과 남는 사본 잠금은 지금처럼 하고, 셸이 영구 삭제하려는 파일은 그 파일만 취소한다.
- A5 이후 기본 처리는 같은 볼륨 보관함 이동(이름 바꾸기)이라 휴지통 비용은 휴지통 모드에만 남는다.
- (2026-11-28 구현 중 확인) 작업 기록을 한 줄마다 열고 닫으면 파일이 커질수록 느려진다: 11MB 기록에 한 줄 쓰는 데 평균 519ms, 열어 둔 채로 쓰면 2,000줄에 476ms. 작업 기록과 보관함 목록 파일은 열어 둔 채로 쓴다.
- 휴지통 묶음 처리는 이번 A7에 넣지 않았다(아래 "하지 않은 것").

### 4.9 성능

모두 결과(그룹)를 바꾸지 않는 변경이다. 각 항목은 `--perf` 측정으로 전후를 비교하고, 효과가 없으면 넣지 않는다.

**4.9.1 측정 기준선 (먼저)**
- `PerfChecks`에 파일 여는 횟수, 읽은 바이트, 단계별 시간, 장치 종류를 출력하게 한다.
- 시험 세트: 작은 파일 5만 개, 같은 크기·앞부분만 같은 큰 파일 200개(각 100MB), 섞인 실제 비슷한 구조(사고 재현 세트, 7.4절). 대상은 SSD 한 곳, HDD가 있으면 HDD 한 곳, `\\localhost\F$` 공유 한 곳.

**4.9.2 DeviceProfile: 장치별 병렬도 (1순위)**
- 새 파일: `Infrastructure/FileSystem/DeviceProfile.cs`.
- 볼륨 경로 → 물리 장치 → `IOCTL_STORAGE_QUERY_PROPERTY`(StorageDeviceSeekPenaltyProperty)로 SSD/HDD를 판정한다. UNC·매핑 드라이브는 Network, 실패하면 Unknown이다.
- 병렬도: SSD는 `Environment.ProcessorCount * 2`(제안, fclones는 4배), HDD는 1, Network는 2, Unknown은 2.
- `DuplicateDetector.ComputeHashesAsync`가 파일을 볼륨별로 나눠, 볼륨마다 따로 `Parallel.ForEachAsync`를 돌린다. 볼륨 사이에는 동시에 돈다.

**4.9.3 열거하면서 FileId 받기 (2순위)**
- `FileScanner` 열거를 `GetFileInformationByHandleEx(FileIdBothDirectoryInfo)`(폴더 핸들) 기반으로 바꾼다. 이름, 속성, 크기, 시각, 64비트 FileId를 한 번에 얻는다.
- 볼륨 일련번호는 볼륨마다 한 번 구한다.
- FileId가 0이거나 파일 시스템이 NTFS·ReFS가 아니면, 지금처럼 파일을 열어 `FileIdInfo`(128비트)를 읽는 방식으로 돌아간다.
- `DuplicateDetector` 1b 단계는 받은 ID를 쓰고 다시 열지 않는다.
- 삭제 직전 확인(`TryOpenLocked`의 ID)은 지금처럼 핸들로 다시 읽는다. 열거 때 ID는 후보를 고르는 데만 쓴다.
- reparse point 건너뛰기, 접근 오류 처리, "검사하지 못한 파일" 보고는 그대로 유지한다.

**4.9.4 큰 파일 끝부분 해시 (3순위)**
- `IHashingService`에 `ComputeSuffixHashAsync`를 더한다(마지막 4KB).
- (크기, 앞부분) 그룹 안에서 크기가 기준 이상인 파일만 끝부분을 본다: SSD 1MB 이상, HDD·Network 64MB 이상(fclones 값 참고).
- 끝부분 해시는 걸러내는 데만 쓰고, 최종 판정은 지금처럼 전체 SHA-256이다.

**4.9.5 HDD에서 FileId 순 읽기 (4순위, 시험 후 결정)**
- HDD 볼륨에서 해시할 파일을 FileId(MFT 레코드 번호) 순으로 정렬해 한 스레드로 읽는다.
- 효과가 측정되지 않으면 넣지 않는다.

**4.9.6 해시 캐시 (5순위, 조건부)**
- 키: 볼륨 일련번호 + FileId + 크기 + LastWriteTime + ChangeTime. 값: 앞부분·끝부분·전체 해시.
- 저장: `%AppData%\DupeFinderPro\hash-cache.bin`. 새 NuGet 패키지를 쓰지 않는다(오프라인 빌드, 7.2절). 앱이 쓰는 단순 이진 형식이나 JSONL로 한다.
- 제외: Network, FAT/exFAT, FileId를 열거로 못 받은 파일.
- 캐시는 후보를 고르는 데만 쓴다. 삭제 직전에는 지금처럼 잠근 핸들로 다시 해시한다. 4단계에서 수정 시각·ChangeTime을 일반 권한으로 되돌릴 수 있음을 실측했으므로, 캐시만 믿고 판정하지 않는다.
- 검사 설정에 "이전 해시 재사용" 체크(기본 켜짐)와 "캐시 지우기" 버튼을 둔다.

---

## 5. 데이터 구조 변경

| 대상 | 변경 | 호환 |
|---|---|---|
| `ScanFilter` | `ReferencePaths`, `IncludeRiskyFolders` 추가 | 기본값으로 기존 호출 유지 |
| `FileEntry` | `PathClass Class`, `string? ClassReason`, `string? SuffixHash` 추가 | init 속성 |
| `DuplicateGroup` | `Warnings` 추가 (남길 사본이 Disposable 등) | |
| `GroupPlan` | `Guid BatchId`, `CleanupMode Mode` 추가 | |
| `CleanupLogEntry` | 4.6절 v2 | `Schema` 없는 줄은 v1로 읽음 |
| `ScanResult` | `ExcludedByRule`(이유별 개수) 추가 | |
| `Scenario` (분류) | `AllowAutoRun`(기본 false) 추가, Overwrite 기본값 변경 | JSON 없는 필드는 기본값 |
| 새 파일 | `PathClass`, `PathPolicy`, `KeeperRanker`, `PlanSummary`, `StagingStore`, `OperationGate`, `DeviceProfile`, `HashCache` | |
| 지울 것 | `PriorityAutoSelectStrategy`, `FileScanner`의 경로 상수·`IsAlwaysExcluded`, `ClassifyService`의 `SystemDirs`·`IsSystemFile`, 확인 창의 `int` 버전 | 같은 변경에서 삭제 |

---

## 6. 작업 순서

### 6.1 단계 구성

| 단계 | 내용 | 취약점 | 선행 | 크기 |
|---|---|---|---|---|
| **0** | v1.7을 6단계로 커밋·push, PR(→ master) 만들기 | | 없음 | 작음 |
| **A1** | PathPolicy와 위험 폴더 목록, 시스템 보호 분리, 상위 폴더 속성 | 1, 6 | 0 | 중간 |
| **A2** | 기준 폴더 (설정·계획·오케스트레이터 검사) | 1 | A1 | 중간 |
| **A3** | KeeperRanker, 남는 사본 순서 일치, Disposable 경고 | 4 | A1 | 작음 |
| **A4** | CleanupLog v2, 계획 선저장, 시작 시 대조 | 5 | 0 | 중간 |
| **A5** | StagingStore와 보관함 화면, 기본 처리 변경 | 2 | A4 | 큼 |
| **A6** | PlanReview 확인 창, 입력 확인, 최대치, 계획 저장 | 3 | A3, A5 | 중간 |
| **A7** | 대량 처리 응답성: 처리를 화면 밖 스레드로, 화면 갱신 묶음, 휴지통 묶음 처리, 요약 증분 계산 | 대량 처리 멈춤(2026-11-28 사용자 보고) | A6 | 중간 |
| **B1** | OperationGate, 감시 대기열, 예약 실행 Mutex | 9 | 0 | 작음 |
| **B2** | 분류: 덮어쓰기 → 보관함, 일괄 안 충돌, 기본 이름 바꾸기 | 7 | A5, B1 | 중간 |
| **B3** | 분류: PathPolicy·정션 건너뛰기·목적지 경계 검사·실패 보고 | 8, 10 | A1, B2 | 중간 |
| **B4** | 분류: 자동 실행 허용 옵션, 감시 오류 기록 | 9 | B3 | 작음 |
| **C0** | `--perf` 기준선 확장 | | 0 | 작음 |
| **C1** | DeviceProfile, 장치별 병렬도 | 성능 | C0 | 중간 |
| **C2** | 열거 중 FileId, 버퍼 확대 | 성능 | C0, A1 | 중간 |
| **C3** | 큰 파일 끝부분 해시 | 성능 | C1 | 작음 |
| **C4** | HDD FileId 순 읽기 (시험 후 결정) | 성능 | C1, C2 | 작음 |
| **C5** | 해시 캐시 (조건부) | 성능 | C2, C3 | 중간 |
| **D1** | 빈 폴더 삭제 오류 보고, NU1903 패키지 확인 | 11 | 0 | 작음 |

### 6.2 의존 관계

```mermaid
flowchart TD
  S0[0 v1.7 커밋·PR] --> A1[A1 PathPolicy]
  S0 --> A4[A4 작업 기록 v2]
  S0 --> B1[B1 OperationGate]
  S0 --> C0[C0 perf 기준선]
  S0 --> D1[D1 기타]
  A1 --> A2[A2 기준 폴더]
  A1 --> A3[A3 KeeperRanker]
  A4 --> A5[A5 보관함]
  A3 --> A6[A6 PlanReview]
  A5 --> A6
  A6 --> A7[A7 대량 처리 응답성]
  A5 --> B2[B2 분류 덮어쓰기]
  B1 --> B2
  A1 --> B3[B3 분류 보호·경계]
  B2 --> B3
  B3 --> B4[B4 자동 실행 옵션]
  C0 --> C1[C1 장치별 병렬도]
  C0 --> C2[C2 열거 중 FileId]
  A1 --> C2
  C1 --> C3[C3 끝부분 해시]
  C1 --> C4[C4 HDD 정렬]
  C2 --> C4
  C2 --> C5[C5 해시 캐시]
  C3 --> C5
```

### 6.3 권장 진행 순서와 커밋 단위

한 단계가 커밋 하나다. 같은 브랜치에서 A를 먼저 끝내는 것은, 11-26 같은 사고를 막는 것이 먼저이기 때문이다.

1. **0** — 브랜치 `fix/dupefinder-null-hash`. PR을 먼저 만든다.
2. 새 브랜치 `feat/dupefinder-safety-paths`(master 기준이 아니라 PR 브랜치 기준): **A1 → A2 → A3 → A4 → A5 → A6 → A7**. A7까지 끝나면 PR 하나.
3. 새 브랜치 `fix/organize-safety`: **B1 → B2 → B3 → B4**. PR 하나.
4. 새 브랜치 `perf/dupefinder-io`: **C0 → C1 → C2 → C3 → (C4) → (C5)**. PR 하나. C4·C5는 측정 결과로 넣을지 정한다.
5. **D1**은 아무 브랜치에서나 작은 커밋으로.

B1과 C0은 A와 겹치는 파일이 거의 없어 따로 진행할 수 있다. 다만 B2는 A5(보관함)가 있어야 한다.

### 6.4 단계별 완료 기준

| 단계 | 완료 기준 |
|---|---|
| A1 | 사고 재현 세트(7.4절)에서 11-26에 지운 위치 분류 5종(백업, 빌드 출력, AppData, 점 폴더, scratch 일부)이 모두 "규칙으로 빠진 파일"에 나온다. `ExcludeSystemFiles`를 꺼도 Windows·Program Files·AppData는 빠진다 |
| A2 | 기준 폴더의 파일은 어떤 버튼으로도 처리되지 않고, 오케스트레이터에 직접 넣어도 보류된다 |
| A3 | `F:\work` 사본과 `F:\scratch` 사본이 있으면 `F:\work`를 남긴다. 남길 사본이 Disposable뿐인 그룹은 일괄 계획에서 빠진다 |
| A4 | 기록 한 줄에 배치 ID와 남은 사본 경로가 있다. 실행 중 프로세스를 죽이면 다음 시작 때 끝나지 않은 배치가 보인다 |
| A5 | 기본 처리가 보관함이고, 같은 볼륨은 이름 바꾸기로 끝난다. 배치 되돌리기가 된다. 보관함은 검사에 나오지 않는다 |
| A6 | 확인 창에 폴더별 요약이 나오고, 기준을 넘으면 숫자를 입력해야 버튼이 켜진다. 최대치를 넘는 계획은 실행되지 않는다 |
| A7 | `--perf` 일괄 삭제 2,000그룹에서 화면 스레드가 한 번에 100ms 넘게 묶이지 않고, 묶인 시간 합이 처리 시간의 20% 이하다. 휴지통 모드에서 여러 파일을 한 번의 셸 작업으로 보낸다. 마지막 사본 규칙 검사는 모두 통과한다 |
| B1 | 중복 정리 실행 중 감시가 파일을 옮기지 않는다 |
| B2 | 덮어쓰기에서 기존 파일이 보관함에 남는다. 같은 이름 두 파일이 한 목적지로 가도 둘 다 남는다 |
| B3 | 분류가 저장소·패키지 폴더 파일을 고르지 않고, 정션을 따라가지 않는다. `C:\T` 기준에 `C:\T2` 목적지는 거부된다 |
| B4 | 자동 실행 허용이 꺼진 시나리오는 감시·예약이 파일을 옮기지 않고 기록만 남긴다 |
| C1~C5 | 결과 그룹이 변경 전과 같고(같은 시험 세트에서 그룹 목록 비교), `--perf` 시간이 줄었다. 줄지 않은 항목은 넣지 않는다 |
| D1 | 빈 폴더 삭제 실패가 화면에 보인다. NU1903은 패키지 갱신이 가능한지 결과를 적는다 |

---

## 7. 작업 절차서

### 7.1 단계마다 하는 일 (공통)

1. **시작 전**
   - `git status`로 깨끗한지 본다. 커밋하지 않은 다른 변경이 있으면 멈추고 사용자에게 묻는다.
   - HANDOFF.md "이어서 할 일"에 이번 단계와 시작 시각을 적는다.
2. **같은 역할의 기존 코드부터 찾는다.** 복제본(`_v2`, `_old`)을 만들지 않고, 대체한 옛 코드는 같은 커밋에서 지운다.
3. **검사부터 쓴다.** `tests/DupeFinderPro.Checks/Program.cs`에 8장의 항목을 `Check("S<단계> ...", ok)` 형식으로 먼저 넣고 FAIL을 확인한다.
4. **구현한다.**
5. **빌드한다**(7.2절). 경고 0, 오류 0.
6. **검사를 실행한다**(7.2절). 기본 검사 모두 PASS. 경로·볼륨을 건드린 단계(A1, A2, A5, B3, C1, C2)는 `--env`도, 탐지를 건드린 단계(A1, C*)는 `--perf`도 돌린다.
7. **화면 확인**: 7.4절 시험 세트로 앱을 띄워 그 단계의 흐름을 직접 눌러 본다. 실제 사용자 폴더(`C:\Users`, `F:\work` 전체 등)에서는 하지 않는다.
8. **정리**: 디버그 출력, 주석 처리된 코드, 쓰지 않는 using·변수를 지운다.
9. **README 버전 표**에 한 줄(무엇을, 왜, 측정값)을 더한다.
10. **커밋**: 메시지 첫 줄 `중복 정리: <요약> (<단계>)` 또는 `파일 분류: ...`, `성능: ...`. 끝에 공동 작성자 줄. push는 사용자가 정한 때만 한다. main·master에 직접 push하지 않는다.
11. **HANDOFF.md 갱신**: 결과, 확인한 것, 확인하지 못한 것.

실패하면 우회하지 말고 한 번 다시 시도한다. 다시 실패하면 멈추고 원인과 함께 알린다.

### 7.2 빌드와 검사 명령

NuGet 원격 소스가 없으므로 `env.ps1`로 캐시와 빈 피드를 쓴다. 새 NuGet 패키지는 추가할 수 없다(설계에서 새 패키지를 쓰지 않는 이유).

```powershell
. F:\scratch\dupefinder-repro\env.ps1; dotnet build F:\work\First\DupeFinderPro_v2.0\src\DupeFinderPro\DupeFinderPro.csproj --artifacts-path F:\scratch\dupefinder-repro\app-build-<단계> '--property:RestoreSources=F:\scratch\dupefinder-repro\cache\empty-feed'
```

```powershell
. F:\scratch\dupefinder-repro\env.ps1; dotnet run --project F:\work\First\DupeFinderPro_v2.0\tests\DupeFinderPro.Checks\DupeFinderPro.Checks.csproj '--property:RestoreSources=F:\scratch\dupefinder-repro\cache\empty-feed'
```

```powershell
. F:\scratch\dupefinder-repro\env.ps1; dotnet run --project F:\work\First\DupeFinderPro_v2.0\tests\DupeFinderPro.Checks\DupeFinderPro.Checks.csproj '--property:RestoreSources=F:\scratch\dupefinder-repro\cache\empty-feed' -- --env
```

```powershell
. F:\scratch\dupefinder-repro\env.ps1; dotnet run --project F:\work\First\DupeFinderPro_v2.0\tests\DupeFinderPro.Checks\DupeFinderPro.Checks.csproj '--property:RestoreSources=F:\scratch\dupefinder-repro\cache\empty-feed' -- --perf
```

`F:\scratch`가 지워졌으면 HANDOFF.md "작업 환경"대로 `env.ps1`과 캐시를 다시 만든다. 실행 중인 같은 빌드의 앱이 있으면 exe가 잠겨 빌드가 실패하므로 먼저 닫는다.

### 7.3 안전 수칙 (개발·시험 중)

- 실제 정리(삭제·보관함 이동)는 `F:\dfp-test\` 아래 시험 세트에서만 한다. 11-26 사고는 실제 드라이브 전체에서 실행해 생겼다.
- 시험 전에 시험 세트 목록과 해시를 `manifest.json`으로 남기고, 시험 뒤 대조한다.
- 휴지통 시험은 대역(`TempDelete`)을 쓴다. 실제 휴지통 코드는 UNC 항목처럼 지우지 않는 경우만 실제로 시험한다(기존 방식).
- 볼륨 루트에 보관소 폴더를 만드는 시험은 F:에서만 하고, 끝나면 지운다.
- 예약 작업 등록 시험은 이름이 `DupeFinderPro_test-`로 시작하는 작업만 만들고, 끝나면 지운다.

### 7.4 시험 세트

`F:\dfp-test\`에 만든다. 만드는 스크립트는 `F:\scratch\dupefinder-repro\`에 둔다(저장소 밖). `scratch` 아래는 A3 규칙상 임시 폴더라 모든 그룹이 "중복 삭제"에서 빠지므로, 시험 세트는 scratch 밖에 둔다(2026-11-28 사용자 승인).

| 이름 | 내용 | 쓰는 단계 |
|---|---|---|
| `incident` | 11-26 사고 구조 재현: `PC-Backup\...`, `proj\bin\Release`, `proj\obj`, `.rustup\...`, `.claude\plugins\...\LICENSE`, `AppData\Local\...`, `work\app\static\fonts\*.woff2`와 `scratch\copy\...` 같은 사본, `.git`이 있는 저장소 | A1, A2, A3, A6 |
| `keeper` | 같은 내용의 파일을 `work\`, `scratch\`, `Downloads\`, 깊이가 다른 경로에 둔다 | A3 |
| `ui-many` | 기존 3,000그룹 세트 | A6, 화면 성능 |
| `organize` | 하위 폴더 둘에 같은 이름 `a.jpg`(내용 다름), 대상 폴더에 기존 `a.jpg`, 정션 하나, `.git` 저장소 하나 | B2, B3 |
| `perf-small` | 작은 파일 5만 개 | C* |
| `perf-big` | 100MB 파일 200개, 앞부분 같고 끝만 다른 쌍 포함 | C3 |

---

## 8. 단계별 검사 항목

기존 검사 프로그램(`tests/DupeFinderPro.Checks`)에 넣는다. 화면만 확인할 수 있는 것은 (화면)으로 표시했다.

**A1 PathPolicy**
- S1-1 `bin\Release`, `obj`, `dist`, `.rustup`, `.claude`, `PC-Backup`, `Windows.old`, `node_modules` 안의 사본은 수집되지 않는다
- S1-2 `ExcludeSystemFiles=false`여도 `Windows`·`Program Files`·`AppData` 아래 파일은 수집되지 않는다
- S1-3 숨김 속성 폴더 안의 일반 속성 파일은 `ExcludeSystemFiles=true`일 때 수집되지 않는다
- S1-4 `C:\Data` 제외가 `C:\Database`를 빼지 않는다 (기존 I8 유지)
- S1-5 `IncludeRiskyFolders=true`면 위험 폴더가 수집된다
- S1-6 결과의 `ExcludedByRule`에 이유별 개수가 맞게 나온다
- S1-7 파일 분류도 같은 PathPolicy를 쓴다 (B3에서 확인)

**A2 기준 폴더**
- S2-1 기준 폴더의 파일은 "중복 삭제" 계획에 들어가지 않는다
- S2-2 기준 폴더의 파일에 대한 삭제 계획을 오케스트레이터에 직접 넣으면 보류된다
- S2-3 정션으로 가리킨 기준 폴더도 기준 폴더로 판정된다
- S2-4 모든 검색 폴더가 기준 폴더면 검사가 시작되지 않는다

**A3 KeeperRanker**
- S3-1 Reference > Normal > Disposable 순으로 남긴다
- S3-2 같은 등급에서는 검색 폴더 순서, 경로 깊이, 오래된 수정 시각, 이름 순이다
- S3-3 남길 사본이 Disposable뿐인 그룹은 일괄 계획에서 빠지고 경고가 붙는다
- S3-4 오케스트레이터가 잠근 남는 사본이 추천 파일과 같다

**A4 작업 기록 v2**
- S4-1 기록 줄에 `Schema=2`, 배치 ID, 남은 사본 경로·ID, 크기가 있다
- S4-2 v1 줄이 섞인 기록 파일을 읽을 수 있다
- S4-3 실행 전에 `plan-<배치ID>.json`이 생긴다
- S4-4 계획만 있고 결과가 일부만 있는 배치를 "끝나지 않음"으로 찾는다

**A5 보관함**
- S5-1 같은 볼륨에서 보관함 이동이 이름 바꾸기이고 파일 ID가 같다
- S5-2 보관함 경로가 원래 경로 구조를 유지한다
- S5-3 보관함은 다음 검사에 나오지 않는다
- S5-4 배치 되돌리기가 모든 파일을 원래 경로로 돌리고, 원래 경로에 파일이 있으면 그 파일은 건너뛴다
- S5-5 볼륨 루트에 만들 수 없으면 사용자 프로필 보관소로 옮긴다
- S5-6 보존 기간이 지나도 자동으로 비우지 않는다
- S5-7 마지막 사본 규칙(I20 등 기존 검사)이 보관함 이동에도 그대로 통과한다

**A6 PlanReview**
- S6-1 요약의 폴더별 건수·용량 합이 계획 전체와 같다
- S6-2 기준(200개·5GB)을 넘으면 입력 확인이 필요하다 (화면)
- S6-3 최대치(5,000개)를 넘는 계획은 실행되지 않는다
- S6-4 확인 창이 떠 있는 동안 선택이 바뀌어도 실행 대상은 동의한 계획이다 (기존 규칙 유지)
- S6-5 계획 저장 JSON을 다시 읽으면 같은 작업 목록이다

**A7 대량 처리 응답성**
- S12-1 화면 스레드 흉내 위에서 2,000그룹 일괄 삭제: 가장 긴 한 번 100ms 이하, 묶인 시간 합 20% 이하
- S12-2 묶음 휴지통 처리에서도 파일마다 결과(완료·보류·실패)가 따로 나온다
- S12-3 요약(그룹 수·낭비 공간·확보 공간)이 일괄 처리 뒤 한 번에 다시 센 값과 같다

**B1 OperationGate**
- S7-1 정리 실행 중 감시 이벤트가 생긴 파일은 정리가 끝난 뒤 처리된다
- S7-2 두 번째 인스턴스의 예약 실행은 Mutex 때문에 기다리거나 건너뛴다

**B2 분류 덮어쓰기**
- S8-1 덮어쓰기에서 기존 대상 파일이 보관함에 남는다
- S8-2 같은 이름 두 파일이 한 목적지로 가도 둘 다 남는다 (두 번째는 `_1`)
- S8-3 보관함 이동이 실패하면 그 파일은 옮기지 않는다
- S8-4 새 시나리오의 기본 충돌 처리가 이름 바꾸기다

**B3 분류 보호·경계**
- S9-1 저장소·패키지 폴더 파일을 고르지 않는다
- S9-2 정션 안의 파일을 고르지 않는다
- S9-3 `C:\T` 기준에 `C:\T2\x` 목적지는 거부된다
- S9-4 절대 목적지가 원본 폴더 하위나 Excluded 폴더면 거부된다
- S9-5 실패한 파일이 결과에 이유와 함께 나온다

**B4 자동 실행**
- S10-1 `AllowAutoRun=false`면 감시·예약이 파일을 옮기지 않고 기록만 남긴다
- S10-2 감시 오류가 `organize-errors.jsonl`에 남는다

**C 성능 (모두 결과 동일성 검사를 함께)**
- S11-1 변경 전후 같은 시험 세트에서 그룹 목록(해시·경로)이 같다
- S11-2 장치 판정: F:(내부), `\\localhost\F$`(Network), subst 드라이브(원래 볼륨과 같음)
- S11-3 열거로 받은 FileId가 파일을 열어 읽은 FileId와 같다 (NTFS)
- S11-4 FileId를 못 받는 경우 파일을 열어 읽는 방식으로 돌아간다
- S11-5 끝부분만 다른 큰 파일 쌍이 전체 해시 없이 갈린다 (전체 해시 횟수 0)
- S11-6 캐시가 있는 파일의 수정 시각을 바꾸지 않고 내용만 고치면, 삭제 직전 재해시에서 보류된다
- S11-7 Network·FAT 파일은 캐시에 저장되지 않는다

---

## 9. 위험과 확인할 것

| 항목 | 내용 | 확인 방법 |
|---|---|---|
| 볼륨 루트 쓰기 권한 | 일반 사용자가 `C:\`에 폴더를 만들 수 있는지(기본 ACL은 폴더 생성 허용으로 알려져 있으나 이 PC 정책 미확인) | A5 시작 때 C:·D:·F:에서 실제로 만들어 보고 지운다 |
| 보관함과 디스크 공간 | 보관함은 공간을 비우지 않는다. "확보한 공간"은 보관함을 비울 때만 늘어난다 | 요약 문구를 "보관함으로 옮김 N GB(비우면 확보)"로 바꾼다 |
| 위험 폴더 목록 과잉 | `bin`, `build`, `Release` 같은 이름이 사용자 문서 폴더에도 있을 수 있다 | 규칙으로 빠진 파일 수를 화면에 보여 주고, `IncludeRiskyFolders`로 켤 수 있게 한다 |
| 백업 폴더 판정 | 이름만으로는 백업을 다 못 찾는다(예: 날짜 폴더) | 사용자가 기준 폴더로 지정하도록 안내 문구를 둔다 |
| SSD 판정 권한 | `IOCTL_STORAGE_QUERY_PROPERTY`가 관리자 권한 없이 되는지 확인 못 함 | C1 시작 때 일반 권한으로 시험. 안 되면 Unknown(2) |
| ReFS·네트워크 FileId | 128비트 ID, 0이거나 불안정한 ID | S11-3, S11-4 |
| 저장소 센스 | 앱 보관소를 건드리지 않는다는 가정 | A5에서 보관소를 만든 뒤 저장소 센스 "지금 정리"를 실행해 확인 |
| 휴지통 용량보다 큰 파일 | 지금 동작 미확인(셸이 영구 삭제를 묻는 경우는 보류로 처리되는 설계) | 보관함 기본화 뒤에는 휴지통 모드에서만 문제 |
| 11-26 미복구 263개 | 다른 사본이 남았는지 기록으로 확인 불가 | A4 이후에는 같은 일이 생기지 않는다. 기존 263개는 별도로 사용자와 확인 |
| 분류 시나리오 호환 | Overwrite 기본값 변경과 `AllowAutoRun` 기본 false가 기존 예약 작업을 멈춘다 | 시작 때 "자동 실행이 꺼졌습니다" 안내를 한 번 보여 준다 |

---

## 10. 하지 않는 것

- 하드 링크·심볼릭 링크로 바꾸기 (한쪽 수정이 모두에 퍼짐, 2026-11-26 결정)
- MFT 직접 읽기, USN 저널 (관리자 권한 필요)
- 해시 알고리즘 교체 (디스크 읽기가 병목, 공개 측정 근거)
- 바이트 단위 최종 비교 (SHA-256 충돌 대비로는 불필요, 삭제 직전 재해시가 더 실익)
- 비슷한 사진·이름 모드, 폴더 단위 중복 표시 (범위 밖)
- 보관함 자동 비우기 (R3 위반)
- 새 NuGet 패키지 추가 (오프라인 빌드)

## 참고 자료
- HANDOFF.md "2026-11-28 취약점 점검", "2026-11-28 다른 도구 조사", "추가 검토(ccg2)"
- rmlint: https://rmlint.readthedocs.io/en/latest/rmlint.1.html
- fclones: https://github.com/pkolaczk/fclones, https://pkolaczk.github.io/disk-parallelism, https://pkolaczk.github.io/disk-access-ordering
- Czkawka: https://github.com/qarmin/czkawka/blob/master/instructions/Instruction.md
- dupeGuru: https://dupeguru.voltaicideas.net/help/en/folders.html
- organize: https://organize.readthedocs.io/en/latest/actions/
- Windows `FILE_ID_BOTH_DIR_INFO`: https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_id_both_dir_info
