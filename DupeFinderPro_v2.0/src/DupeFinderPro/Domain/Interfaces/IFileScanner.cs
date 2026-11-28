using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Domain.Interfaces;

/// <param name="ExcludedByRule">경로 규칙으로 뺀 파일 수(이유별). 사용자가 왜 안 보이는지 알 수 있게 한다.</param>
public sealed record ScanCollection(
    IReadOnlyList<FileEntry> Files,
    IReadOnlyDictionary<string, int> ExcludedByRule);

public interface IFileScanner
{
    Task<ScanCollection> ScanAsync(
        ScanFilter filter,
        IProgress<ScanProgress> progress,
        CancellationToken ct = default);
}
