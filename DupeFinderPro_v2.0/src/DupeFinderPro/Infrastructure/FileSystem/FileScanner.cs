using System.IO.Enumeration;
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

                // 크기·속성·시각은 폴더 목록에서 받는다. 파일마다 따로 조회하면 네트워크 경로에서 한 번씩 왕복한다.
                var enumerator = new FileSystemEnumerable<Listed>(path,
                    (ref FileSystemEntry e) => new Listed(e.ToFullPath(), e.FileName.ToString(), e.Attributes, e.Length,
                        e.LastWriteTimeUtc.LocalDateTime, e.CreationTimeUtc.LocalDateTime),
                    options)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory
                };

                foreach (var file in enumerator)
                {
                    ct.ThrowIfCancellationRequested();

                    if (!seen.Add(file.Path))
                        continue;

                    var verdict = policy.Classify(file.Path, file.Attributes);
                    if (verdict.Class == PathClass.Excluded)
                    {
                        var reason = verdict.Reason!;
                        excludedByRule[reason] = excludedByRule.GetValueOrDefault(reason) + 1;
                        continue;
                    }

                    if (!PassesFilter(file, filter, allowedExtensions))
                        continue;

                    results.Add(new FileEntry(
                        FullPath: file.Path,
                        FileName: file.Name,
                        SizeBytes: file.Length,
                        LastModified: file.LastWrite,
                        CreatedAt: file.Created,
                        SourcePriority: priority) { Class = verdict.Class });

                    if (results.Count % 100 == 0)
                        progress.Report(new ScanProgress(ScanPhase.Collecting, results.Count, 0, 0, file.Path));
                }
            }

            progress.Report(new ScanProgress(ScanPhase.Collecting, results.Count, results.Count, 0));
        }, ct);

        return new ScanCollection(results, excludedByRule);
    }

    /// <summary>건너뛰어도 되는 파일 접근 오류. 그 밖의 예외는 작업 실패로 드러낸다.</summary>
    public static bool IsFileAccessError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException;

    private readonly record struct Listed(string Path, string Name, FileAttributes Attributes, long Length, DateTime LastWrite, DateTime Created);

    private static bool PassesFilter(Listed info, ScanFilter filter, IReadOnlySet<string> allowedExtensions)
    {
        // Exclude extensions
        var ext = System.IO.Path.GetExtension(info.Name).ToLowerInvariant();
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
        if (filter.CreatedFrom.HasValue && info.Created < filter.CreatedFrom.Value)
            return false;
        if (filter.CreatedTo.HasValue && info.Created > filter.CreatedTo.Value)
            return false;
        if (filter.ModifiedFrom.HasValue && info.LastWrite < filter.ModifiedFrom.Value)
            return false;
        if (filter.ModifiedTo.HasValue && info.LastWrite > filter.ModifiedTo.Value)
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
