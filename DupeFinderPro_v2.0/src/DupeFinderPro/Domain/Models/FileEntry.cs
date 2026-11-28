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
}
