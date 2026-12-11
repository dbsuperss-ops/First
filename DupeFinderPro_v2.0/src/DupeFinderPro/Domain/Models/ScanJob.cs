namespace DupeFinderPro.Domain.Models;

public sealed class ScanJob
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Name { get; }
    public ScanJobStatus Status { get; set; } = ScanJobStatus.Pending;
    public ScanFilter Filter { get; }
    public DateTime CreatedAt { get; } = DateTime.Now;

    /// <summary>저장해 둔 스캔 기록을 되살린다.</summary>
    public ScanJob(Guid id, string name, ScanFilter filter, DateTime createdAt)
    {
        Id = id;
        Name = name;
        Filter = filter;
        CreatedAt = createdAt;
    }
    public ScanResult? Result { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>실패 원인이 된 폴더·파일 경로. 오류 문구에서 경로를 찾지 못하면 null.</summary>
    public string? FailedPath { get; set; }

    /// <summary>예외 문구에서 작은따옴표로 감싼 전체 경로를 찾는다 (예: Access to the path 'D:' is denied.).</summary>
    public static string? PathFromError(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return null;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(message, "'([^']+)'"))
        {
            var candidate = m.Groups[1].Value;
            if (Path.IsPathFullyQualified(candidate))
                return candidate;
        }
        return null;
    }

    public ScanJob(string name, ScanFilter filter)
    {
        Name = name;
        Filter = filter;
    }

    public string PathsSummary => Filter.IncludePaths.Count switch
    {
        0 => "(no paths)",
        1 => Filter.IncludePaths[0],
        _ => $"{Filter.IncludePaths[0]} +{Filter.IncludePaths.Count - 1} more"
    };

    public string FileTypesSummary
    {
        get
        {
            if (Filter.FileTypes.Count == 0)
                return "All types";

            return string.Join(", ", Filter.FileTypes.Select(FileTypeCategoryExtensions.GetLabel));
        }
    }
}

public enum ScanJobStatus
{
    Pending,
    Running,
    Completed,
    Cancelled,
    Failed
}
