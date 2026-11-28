namespace DupeFinderPro.Domain.Models.Organize;

/// <param name="AllowAutoRun">폴더 감시가 사용자 확인 없이 파일을 옮겨도 되는지. 기본은 꺼짐(감시는 기록만 남긴다).</param>
public sealed record Scenario(
    Guid Id,
    string Name,
    bool IsActive,
    string SourceFolder,
    string TargetFolder,
    bool IncludeSubfolders,
    bool ExcludeSystemFiles,
    bool CleanupEmptyFolders,
    ConflictMode ConflictMode,
    IReadOnlyList<ClassifyRule> Rules,
    bool IsScheduled,
    string ScheduleTime,
    IReadOnlyList<string> ScheduleDays,
    bool AllowAutoRun = false);
