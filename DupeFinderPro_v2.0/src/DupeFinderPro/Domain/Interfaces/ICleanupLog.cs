using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Domain.Interfaces;

/// <param name="Action">Delete, MoveToFolder, Quarantine, Restore 중 하나.</param>
/// <param name="NewPath">이동·격리·되돌리기 뒤 파일의 실제 위치. 삭제면 null.</param>
/// <param name="SurvivorPath">삭제·격리할 때 잠가 둔 남는 사본. 나중에 사본이 아직 있는지 기록으로 확인할 수 있다.</param>
/// <param name="Schema">기록 형식. 이 필드가 없는 옛 줄은 1, 배치·크기·남은 사본 ID가 있는 줄은 2.</param>
/// <param name="BatchId">한 번의 동의(확인 창·파일별 버튼)마다 하나. 같은 배치의 계획은 plans 폴더에 먼저 저장된다.</param>
public sealed record CleanupLogEntry(
    DateTime Time,
    string Action,
    string OriginalPath,
    string? NewPath,
    string ContentHash,
    string Outcome,
    string Message,
    string? SurvivorPath = null,
    int Schema = 1,
    Guid? BatchId = null,
    long? SizeBytes = null,
    FileIdentity? SurvivorId = null);

/// <summary>계획은 저장됐지만 결과가 모두 기록되지 않은 배치(실행 중 앱이 꺼진 경우 등).</summary>
/// <param name="StillPresent">결과가 기록되지 않은 작업 중 원래 위치에 파일이 아직 있는 수.</param>
public sealed record UnfinishedBatch(Guid BatchId, DateTime Started, int Planned, int Recorded, int StillPresent);

/// <summary>삭제·이동·격리의 결과를 남긴다. 앱을 닫은 뒤에도 파일이 어디로 갔는지 찾을 수 있게 한다.</summary>
public interface ICleanupLog
{
    void Record(CleanupLogEntry entry);

    /// <summary>실행하기 전에 동의한 계획 전체를 남긴다. 저장하지 못하면 예외를 던지고, 호출부는 실행하지 않는다.</summary>
    void BeginBatch(Guid batchId, IReadOnlyList<GroupPlan> plans);

    /// <summary>계획만 있고 결과가 덜 기록된 배치. 다음 시작 때 사용자에게 알린다.</summary>
    IReadOnlyList<UnfinishedBatch> FindUnfinished();
}
