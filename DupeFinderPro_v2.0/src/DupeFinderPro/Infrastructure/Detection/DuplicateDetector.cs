using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.FileSystem;

namespace DupeFinderPro.Infrastructure.Detection;

public sealed class DuplicateDetector : IDuplicateDetector
{
    private readonly IHashingService _hasher;
    private readonly IAutoSelectStrategy _autoSelect;
    private readonly Func<string, int> _parallelismFor;

    /// <param name="parallelismFor">볼륨(드라이브 루트·네트워크 공유)마다 동시에 읽을 파일 수. 기본은 장치 종류에 따라 정한다.</param>
    public DuplicateDetector(IHashingService hasher, IAutoSelectStrategy autoSelect, Func<string, int>? parallelismFor = null)
    {
        _hasher = hasher;
        _autoSelect = autoSelect;
        _parallelismFor = parallelismFor ?? DeviceProfile.ParallelismFor;
    }

    public async Task<DetectionResult> DetectAsync(
        IReadOnlyList<FileEntry> files,
        IProgress<ScanProgress> progress,
        CancellationToken ct = default)
    {
        // Step 1: group by size
        var sameSize = SameSizeOnly(files);

        // Step 2: partial hash. 앞부분을 읽는 핸들로 실제 파일 ID도 읽는다(파일을 한 번만 연다).
        // 작은 파일은 읽다가 실제로 끝에 닿았으면 그 해시가 곧 전체 해시다.
        var hashed = await ComputeHashesAsync(
            sameSize,
            async f =>
            {
                var partial = await _hasher.ComputePartialHashAsync(f.FullPath, ct);
                return f with
                {
                    Identity = partial.Identity,
                    PartialHash = partial.Hash,
                    FullHash = partial.CoversWholeFile ? partial.Hash : null
                };
            },
            ScanPhase.PartialHashing,
            progress,
            sameSize.Count,
            ct);

        // 읽지 못했거나 ID를 모르는 파일은 다른 파일과 같은지 알 수 없으므로 비교하지 않는다.
        var skipped = hashed.Where(f => f.PartialHash is null || f.Identity is null).ToList();

        // Step 2b: 경로가 달라도 실제 파일이 같으면(정션·매핑 드라이브·UNC·하드 링크) 한 항목만 남긴다.
        // 둘 다 남기면 하나뿐인 파일이 자기 자신의 중복이 되어 삭제될 수 있다.
        var aliases = new List<FileEntry>();
        var unique = new List<FileEntry>();
        foreach (var byId in hashed.Where(f => f.PartialHash is not null && f.Identity is not null).GroupBy(f => f.Identity))
        {
            // 스캐너가 우선순위 높은 폴더부터 수집하므로, 같은 우선순위 안에서는 먼저 수집한 경로를 남긴다.
            var ordered = byId.OrderBy(f => f.SourcePriority).ToList();
            unique.Add(ordered[0]);
            aliases.AddRange(ordered.Skip(1));
        }

        // 크기와 앞부분이 모두 같은 파일만 전체 비교한다. 앞부분만 같고 크기가 다르면 중복일 수 없다.
        var partialFiltered = unique
            .GroupBy(f => (f.SizeBytes, f.PartialHash!))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .ToList();

        // Step 2c: 큰 파일은 끝부분도 비교한다. 헤더만 같은 동영상·ISO 등을 전체 읽기 전에 거른다(fclones·Czkawka).
        // 끝부분은 거르는 데만 쓰고, 같은 그룹이 된 파일도 최종 판정은 아래 전체 해시다.
        var suffixCandidates = partialFiltered
            .Where(f => f.FullHash is null && f.SizeBytes >= SuffixThreshold(f.FullPath))
            .ToList();
        if (suffixCandidates.Count > 0)
        {
            var suffixed = await ComputeHashesAsync(
                suffixCandidates,
                async f => f with { SuffixHash = await _hasher.ComputeSuffixHashAsync(f.FullPath, ct) },
                ScanPhase.PartialHashing,
                progress,
                suffixCandidates.Count,
                ct);
            skipped.AddRange(suffixed.Where(f => f.SuffixHash is null));
            var byPath = suffixed.Where(f => f.SuffixHash is not null).ToDictionary(f => f.FullPath, StringComparer.OrdinalIgnoreCase);
            partialFiltered = partialFiltered
                .Where(f => !suffixCandidates.Contains(f) || byPath.ContainsKey(f.FullPath))
                .Select(f => byPath.GetValueOrDefault(f.FullPath) ?? f)
                .GroupBy(f => (f.SizeBytes, f.PartialHash!, f.SuffixHash))
                .Where(g => g.Count() > 1)
                .SelectMany(g => g)
                .ToList();
        }

        // Step 3: full hash (이미 전체를 읽은 작은 파일은 다시 읽지 않는다)
        var needFull = partialFiltered.Where(f => f.FullHash is null).ToList();
        var fullyHashed = await ComputeHashesAsync(
            needFull,
            async f => f with { FullHash = await _hasher.ComputeFullHashAsync(f.FullPath, ct) },
            ScanPhase.FullHashing,
            progress,
            needFull.Count,
            ct);
        var withFullHash = partialFiltered.Where(f => f.FullHash is not null).Concat(fullyHashed).ToList();

        skipped.AddRange(withFullHash.Where(f => f.FullHash is null));

        // Step 4: final grouping + auto-select
        var groups = withFullHash
            .Where(f => f.FullHash is not null)
            .GroupBy(f => f.FullHash!)
            .Where(g => g.Count() > 1)
            .Select(g =>
            {
                // 그룹에 든 파일만 프로그램 파일인지 본다(실행 파일만 스트림을 한 번 더 연다).
                var fileList = g.Select(f => f with { IsProgramFile = ProgramFileProbe.IsProgramFile(f.FullPath) }).ToList();
                var keeper = _autoSelect.SelectKeeper(fileList);
                return new DuplicateGroup(g.Key, fileList) { SuggestedKeep = keeper };
            })
            .ToList();

        progress.Report(new ScanProgress(ScanPhase.Completed, files.Count, files.Count, groups.Count));
        return new DetectionResult(groups, skipped, aliases);
    }

    /// <summary>
    /// 이 크기 이상이면 끝부분을 본다. SSD는 1MB, 그 밖(HDD·네트워크·판정 실패)은 탐색 비용 때문에 64MB(fclones 기준값).
    /// </summary>
    private static long SuffixThreshold(string path) =>
        DeviceProfile.KindOf(path) == DeviceKind.Ssd ? 1L << 20 : 64L << 20;

    private static List<FileEntry> SameSizeOnly(IEnumerable<FileEntry> files) =>
        files
            .GroupBy(f => f.SizeBytes)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .ToList();

    /// <summary>해시를 계산해 채운 항목을 돌려준다. 읽지 못한 파일은 그대로 돌려주므로 호출부가 해시 없음으로 걸러낸다.</summary>
    /// <summary>
    /// 볼륨마다 장치에 맞는 병렬도로 처리하고, 서로 다른 볼륨은 함께 처리한다.
    /// 2026-11-28 이전에는 장치와 상관없이 4로 고정이었다(fclones 측정: SSD는 스레드가 많을수록, HDD는 하나일 때 빠르다).
    /// </summary>
    private Task ForEachByVolumeAsync(IReadOnlyList<FileEntry> files, Func<FileEntry, int, ValueTask> body, CancellationToken ct) =>
        Task.WhenAll(files
            .Select((f, i) => (File: f, Index: i))
            .GroupBy(x => DeviceProfile.VolumeKey(x.File.FullPath), StringComparer.OrdinalIgnoreCase)
            .Select(volume => Parallel.ForEachAsync(volume,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _parallelismFor(volume.Key)), CancellationToken = ct },
                (x, _) => body(x.File, x.Index))));

    private async Task<List<FileEntry>> ComputeHashesAsync(
        List<FileEntry> files,
        Func<FileEntry, Task<FileEntry>> hash,
        ScanPhase phase,
        IProgress<ScanProgress> progress,
        int total,
        CancellationToken ct)
    {
        var results = new FileEntry[files.Count];
        var processed = 0;

        await ForEachByVolumeAsync(files, async (f, i) =>
        {
            try
            {
                results[i] = IsCloudOnlyFile(f.FullPath) ? f : await hash(f);
            }
            catch (Exception ex) when (FileScanner.IsFileAccessError(ex))
            {
                // 해시가 없는 항목은 호출부에서 비교 대상에서 빼고 SkippedFiles로 보고한다.
                // 그 밖의 예외는 버그일 수 있으므로 삼키지 않고 스캔 실패로 드러낸다.
                results[i] = f;
            }

            var current = Interlocked.Increment(ref processed);
            if (current % 50 == 0)
                progress.Report(new ScanProgress(phase, current, total, 0, f.FullPath));
        }, ct);

        return results.ToList();
    }

    private static bool IsCloudOnlyFile(string filePath)
    {
        try
        {
            var attrs = File.GetAttributes(filePath);
            const FileAttributes offline = FileAttributes.Offline;
            const int recallOnDataAccess = 0x400000; // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
            return (attrs & offline) != 0 || ((int)attrs & recallOnDataAccess) != 0;
        }
        catch
        {
            return false;
        }
    }
}
