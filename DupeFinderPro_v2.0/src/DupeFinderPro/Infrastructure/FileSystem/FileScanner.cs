using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.FileSystem;

public sealed class FileScanner : IFileScanner
{
    public async Task<ScanCollection> ScanAsync(
        ScanFilter filter,
        IProgress<ScanProgress> progress,
        CancellationToken ct = default)
    {
        var results = new List<FileEntry>();
        var unreadable = new List<string>();
        var excludedByRule = new Dictionary<string, int>();
        var allowedExtensions = filter.GetAllowedExtensions();
        var policy = new PathPolicy(
            new PathPolicyOptions(filter.ExcludePaths, filter.ExcludeSystemFiles, filter.IncludeRiskyFolders, filter.ReferencePaths),
            FileIdentityReader.TryGet);

        await Task.Run(() =>
        {
            // 기준 폴더도 비교 대상이다. 검색 폴더 안에 있으면 이미 수집되고, 밖에 있으면 여기서 함께 훑는다.
            var paths = filter.IncludePaths.Concat(filter.ReferencePaths ?? [])
                .Select((p, i) => (Path: p, Priority: i))
                .Where(x => Directory.Exists(x.Path))
                .Select(x => (Path: Path.GetFullPath(x.Path), x.Priority))
                .ToList();

            // 검색 폴더가 겹쳐도 파일은 한 번만 수집한다. 두 번 수집하면 하나뿐인 파일이 자기 자신의 중복이 된다.
            // 우선순위가 높은 폴더부터 훑으므로 먼저 수집한 항목이 남는다.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (path, priority) in paths)
            {
                var options = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = filter.Recursive,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };

                var enumerator = Directory.EnumerateFiles(path, "*", options);

                foreach (var filePath in enumerator)
                {
                    ct.ThrowIfCancellationRequested();

                    if (!seen.Add(filePath))
                        continue;

                    try
                    {
                        var info = new FileInfo(filePath);

                        var verdict = policy.Classify(filePath, info.Attributes);
                        if (verdict.Class == PathClass.Excluded)
                        {
                            var reason = verdict.Reason!;
                            excludedByRule[reason] = excludedByRule.GetValueOrDefault(reason) + 1;
                            continue;
                        }

                        if (!PassesFilter(info, filter, allowedExtensions))
                            continue;

                        results.Add(new FileEntry(
                            FullPath: filePath,
                            FileName: info.Name,
                            SizeBytes: info.Length,
                            LastModified: info.LastWriteTime,
                            CreatedAt: info.CreationTime,
                            SourcePriority: priority) { Class = verdict.Class });

                        if (results.Count % 100 == 0)
                            progress.Report(new ScanProgress(ScanPhase.Collecting, results.Count, 0, 0, filePath));
                    }
                    catch (Exception ex) when (IsFileAccessError(ex))
                    {
                        // 정보를 읽지 못한 파일은 비교하지 못했다고 결과에 알린다. 그 밖의 예외는 버그이므로 숨기지 않는다.
                        unreadable.Add(filePath);
                    }
                }
            }

            progress.Report(new ScanProgress(ScanPhase.Collecting, results.Count, results.Count, 0));
        }, ct);

        return new ScanCollection(results, unreadable, excludedByRule);
    }

    /// <summary>건너뛰어도 되는 파일 접근 오류. 그 밖의 예외는 작업 실패로 드러낸다.</summary>
    public static bool IsFileAccessError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException;

    private static bool PassesFilter(FileInfo info, ScanFilter filter, IReadOnlySet<string> allowedExtensions)
    {
        // Exclude extensions
        var ext = info.Extension.ToLowerInvariant();
        if (filter.ExcludeExtensions.Any(e =>
            string.Equals(e.StartsWith('.') ? e : "." + e, ext, StringComparison.OrdinalIgnoreCase)))
            return false;

        // Include extensions / file types filter
        if (filter.HasFileTypeFilter && !allowedExtensions.Contains(ext))
            return false;

        // File size. 빈 파일은 내용이 모두 같아 서로 무관한 표식 파일(.gitkeep 등)이 한 그룹이 되므로 기본 제외한다.
        if (info.Length == 0 && !filter.IncludeEmptyFiles)
            return false;
        if (info.Length < filter.MinSizeBytes)
            return false;
        if (filter.MaxSizeBytes.HasValue && info.Length > filter.MaxSizeBytes.Value)
            return false;

        // Date filters
        if (filter.CreatedFrom.HasValue && info.CreationTime < filter.CreatedFrom.Value)
            return false;
        if (filter.CreatedTo.HasValue && info.CreationTime > filter.CreatedTo.Value)
            return false;
        if (filter.ModifiedFrom.HasValue && info.LastWriteTime < filter.ModifiedFrom.Value)
            return false;
        if (filter.ModifiedTo.HasValue && info.LastWriteTime > filter.ModifiedTo.Value)
            return false;

        // Include keywords (filename must contain at least one)
        if (filter.IncludeKeywords.Count > 0)
        {
            var name = info.Name;
            if (!filter.IncludeKeywords.Any(kw => name.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        // Exclude keywords (filename must not contain any)
        if (filter.ExcludeKeywords.Count > 0)
        {
            var name = info.Name;
            if (filter.ExcludeKeywords.Any(kw => name.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        return true;
    }
}
