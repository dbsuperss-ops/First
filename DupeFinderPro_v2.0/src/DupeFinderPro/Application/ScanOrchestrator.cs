using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using System.Diagnostics;

namespace DupeFinderPro.Application;

public sealed class ScanOrchestrator
{
    public const string NoSearchFolderMessage = "검색 폴더가 모두 기준 폴더 안에 있어 정리할 수 있는 파일이 없습니다. 기준 폴더 밖의 검색 폴더를 추가하세요.";

    private readonly IFileScanner _scanner;
    private readonly IDuplicateDetector _detector;

    public ScanOrchestrator(IFileScanner scanner, IDuplicateDetector detector)
    {
        _scanner = scanner;
        _detector = detector;
    }

    public async Task<ScanResult> RunAsync(
        ScanFilter filter,
        IProgress<ScanProgress> progress,
        CancellationToken ct = default)
    {
        if (PathPolicy.AllInsideReference(filter.IncludePaths, filter.ReferencePaths ?? []))
            throw new InvalidOperationException(NoSearchFolderMessage);

        var sw = Stopwatch.StartNew();
        var (files, unreadable, excludedByRule) = await _scanner.ScanAsync(filter, progress, ct);
        var (groups, skipped, aliases) = await _detector.DetectAsync(files, progress, ct);
        sw.Stop();

        var wastedBytes = groups.Sum(g => g.WastedBytes);
        return new ScanResult(groups, files.Count, wastedBytes, sw.Elapsed, skipped, aliases, unreadable, excludedByRule);
    }
}
