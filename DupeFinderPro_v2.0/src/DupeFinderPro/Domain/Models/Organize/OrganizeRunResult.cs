namespace DupeFinderPro.Domain.Models.Organize;

public sealed record OrganizeFailure(string Path, string Reason);

/// <summary>분류 실행 결과. 실패한 파일을 숨기지 않고 이유와 함께 돌려준다.</summary>
public sealed record OrganizeRunResult(int Moved, IReadOnlyList<OrganizeFailure> Failures);

public sealed class OrganizeCanceledException(int moved, int pending, bool historySaved, CancellationToken token)
    : OperationCanceledException(token)
{
    public int Moved { get; } = moved;
    public int Pending { get; } = pending;
    public bool HistorySaved { get; } = historySaved;
}
