namespace DupeFinderPro.Domain.Models;

public sealed record ScanResult(
    IReadOnlyList<DuplicateGroup> DuplicateGroups,
    int FilesScanned,
    long TotalWastedBytes,
    TimeSpan ElapsedTime,
    IReadOnlyList<FileEntry> SkippedFiles,
    IReadOnlyList<FileEntry>? MergedAliases = null,
    IReadOnlyDictionary<string, int>? ExcludedByRule = null,
    int EmptyFolderCount = 0,
    int TidyCandidateCount = 0);
