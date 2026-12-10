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
    bool AllowAutoRun = false)
{
    /// <summary>원본 폴더는 한 칸에 ';'로 여러 개를 적을 수 있다(예: 다운로드; 바탕화면). 이 목록은 그것을 나눈 것이다.</summary>
    public IReadOnlyList<string> SourceFolders => SplitSources(SourceFolder);

    public static IReadOnlyList<string> SplitSources(string? text) =>
        (text ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
