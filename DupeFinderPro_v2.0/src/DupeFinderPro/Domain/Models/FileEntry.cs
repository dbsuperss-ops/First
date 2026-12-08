namespace DupeFinderPro.Domain.Models;

public sealed record FileEntry(
    string FullPath,
    string FileName,
    long SizeBytes,
    DateTime LastModified,
    DateTime CreatedAt,
    int SourcePriority)
{
    public FileIdentity? Identity { get; init; }
    /// <summary>경로 규칙의 분류. 기준 폴더(Reference)의 파일은 어떤 경로로도 처리하지 않는다.</summary>
    public PathClass Class { get; init; }
    public string? PartialHash { get; init; }
    /// <summary>큰 파일의 마지막 4KB 해시. 전체 해시 전에 거르는 데만 쓴다.</summary>
    public string? SuffixHash { get; init; }
    public string? FullHash { get; init; }
    /// <summary>
    /// 프로그램이 직접 쓰는 파일로 보이는지(받은 표시 없는 실행 파일, 해시 이름 캐시). 자동 선택·중복 삭제·일괄 설정이 건드리지 않는다.
    /// 중복 그룹에 든 파일만 판정한다.
    /// </summary>
    public bool IsProgramFile { get; init; }
}
