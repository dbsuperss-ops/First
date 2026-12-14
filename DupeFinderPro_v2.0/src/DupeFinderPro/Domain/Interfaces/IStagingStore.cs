using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Domain.Interfaces;

/// <param name="Folder">이 배치의 보관 폴더.</param>
public sealed record StagedBatch(Guid BatchId, DateTime Started, int Files, long Bytes, string Folder)
{
    internal IReadOnlyList<StagedFile> Entries { get; init; } = [];
}

internal sealed record StagedFile(string OriginalPath, string StagedPath, long SizeBytes, string ContentHash, DateTime StagedAt,
    FileIdentity? Identity = null);

/// <summary>
/// 지울 파일을 바로 지우지 않고 같은 볼륨의 보관함으로 옮긴다. 휴지통은 Windows 설정에 따라 30일 뒤나 용량이 차면
/// 스스로 비워지므로, 앱이 관리하는 보관함을 기본으로 쓴다. 보관함은 사용자가 비울 때만 비운다.
/// </summary>
public interface IStagingStore
{
    /// <summary>
    /// 파일을 이 배치의 보관 폴더로 옮기고 새 경로를 돌려준다(원래 폴더 구조 유지). 파일이 없으면 null.
    /// <paramref name="stagedAt"/>은 시험에서 보존 기간을 흉내 낼 때만 준다.
    /// </summary>
    Task<string?> StageAsync(string filePath, long sizeBytes, string contentHash, Guid batchId,
        DateTime? stagedAt = null, CancellationToken ct = default);

    IReadOnlyList<StagedBatch> ListBatches();

    /// <summary>덮어쓰기가 실패한 경우 이번에 보관한 한 파일만 복구한다.</summary>
    Task<bool> RollbackAsync(Guid batchId, string stagedPath, string originalPath, string hash);

    /// <summary>배치의 파일을 원래 경로로 되돌린다. 원래 경로에 파일이 있으면 그 파일은 건너뛴다(덮어쓰지 않음).</summary>
    Task<(int Restored, int Skipped)> RestoreBatchAsync(StagedBatch batch, CancellationToken ct = default);

    /// <summary>배치 폴더를 휴지통으로 보낸다. 사용자가 고를 때만 부른다. 휴지통에 넣지 못하면 false.</summary>
    Task<bool> PurgeBatchAsync(StagedBatch batch, CancellationToken ct = default);
}
