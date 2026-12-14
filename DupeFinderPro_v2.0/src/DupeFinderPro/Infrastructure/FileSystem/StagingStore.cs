using System.Text.Encodings.Web;
using System.Text.Json;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Infrastructure.Storage;

namespace DupeFinderPro.Infrastructure.FileSystem;

/// <summary>
/// 볼륨마다 <c>&lt;볼륨 루트&gt;\.DupeFinderPro-Staging\&lt;배치ID&gt;\&lt;드라이브&gt;\&lt;원래 경로&gt;</c>에 보관한다.
/// 같은 볼륨 안의 이동이라 이름 바꾸기로 끝나고 디스크를 더 쓰지 않는다. 볼륨 루트를 쓸 수 없으면 사용자 프로필 아래
/// 보관 폴더로 옮긴다(다른 볼륨이면 복사 → 내용 확인 → 원본 삭제). 배치 폴더마다 manifest.jsonl에 보관한 파일을 적는다.
/// </summary>
public sealed class StagingStore : IStagingStore, IDisposable
{
    public const string FolderName = ".DupeFinderPro-Staging";
    private const string ManifestName = "manifest.jsonl";
    private static readonly JsonSerializerOptions JsonOpt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IFileOperationService _fileOp;
    private readonly Func<string, string> _rootFor;
    private readonly string _fallbackRoot;
    private readonly Func<IEnumerable<string>> _roots;
    private readonly string? _rootIndexPath;
    private readonly HashSet<string> _knownRoots = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    // 배치마다 manifest를 열어 둔 채로 쓴다. 되돌리기·비우기 전에는 닫는다.
    private readonly Dictionary<string, AppendOnlyFile> _manifests = new(StringComparer.OrdinalIgnoreCase);

    public StagingStore(IFileOperationService fileOp) : this(fileOp,
        path => Path.Combine(Path.GetPathRoot(Path.GetFullPath(path))!, FolderName),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "DupeFinderPro", "Staging"),
        null)
    {
    }

    /// <param name="rootFor">파일 경로에 맞는 보관함 루트.</param>
    /// <param name="fallbackRoot">보관함 루트를 쓸 수 없을 때의 보관함.</param>
    /// <param name="roots">배치를 찾을 보관함 루트들. 없으면 고정 드라이브의 루트와 <paramref name="fallbackRoot"/>.</param>
    public StagingStore(IFileOperationService fileOp, Func<string, string> rootFor, string fallbackRoot, Func<IEnumerable<string>>? roots,
        string? rootIndexPath = null)
    {
        _fileOp = fileOp;
        _rootFor = rootFor;
        _fallbackRoot = fallbackRoot;
        _roots = roots ?? (() => DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network)
            .Select(d => Path.Combine(d.RootDirectory.FullName, FolderName))
            .Append(fallbackRoot));
        _rootIndexPath = rootIndexPath ?? (roots is null ? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "staging-roots.jsonl") : null);
    }

    public async Task<string?> StageAsync(string filePath, long sizeBytes, string contentHash, Guid batchId,
        DateTime? stagedAt = null, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return null;

        var root = PrepareRoot(_rootFor(filePath)) ?? PrepareRoot(_fallbackRoot)
                   ?? throw new IOException("보관함 폴더를 만들 수 없어 옮기지 않음");
        RememberRoot(root);
        var batchFolder = Path.Combine(root, batchId.ToString("N"));
        var full = Path.GetFullPath(filePath);
        var drive = Path.GetPathRoot(full)!;
        var target = Path.Combine(batchFolder, DriveLabel(drive), Path.GetRelativePath(drive, full));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (File.Exists(target))
            target = Path.Combine(Path.GetDirectoryName(target)!,
                $"{Path.GetFileNameWithoutExtension(target)}_{Guid.NewGuid():N}{Path.GetExtension(target)}");

        // 먼저 의도를 내구성 있게 기록한다. 기록 실패 시 원본을 옮기지 않고,
        // 이동 직후 앱이 꺼져도 보관함 조회·복원에서 대상 파일을 찾을 수 있다.
        var line = JsonSerializer.Serialize(new ManifestLine(full, target, sizeBytes, contentHash, stagedAt ?? DateTime.Now), JsonOpt);
        AppendOnlyFile manifest;
        lock (_lock)
        {
            if (!_manifests.TryGetValue(batchFolder, out manifest!))
                _manifests[batchFolder] = manifest = new AppendOnlyFile(Path.Combine(batchFolder, ManifestName));
        }
        // 앞의 기록이 중간에 끊겼어도 이번 의도와 붙어서 망가지지 않게 줄을 분리한다.
        manifest.AppendLine(Environment.NewLine + line);
        return await _fileOp.MoveToPathAsync(full, target, ct) ? target : null;
    }

    public IReadOnlyList<StagedBatch> ListBatches()
    {
        var batches = new List<StagedBatch>();
        foreach (var root in AllRoots().Where(Directory.Exists))
        {
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out var id) || ReadManifest(folder) is not { Count: > 0 } lines)
                    continue;
                var present = lines.Where(l => File.Exists(l.StagedPath)).ToList();
                if (present.Count == 0)
                    continue;
                batches.Add(new StagedBatch(id, lines.Min(l => l.StagedAt), present.Count, present.Sum(l => l.SizeBytes), folder));
            }
        }
        return batches.OrderByDescending(b => b.Started).ToList();
    }

    public async Task<(int Restored, int Skipped)> RestoreBatchAsync(Guid batchId, CancellationToken ct = default)
    {
        int restored = 0, skipped = 0;
        foreach (var folder in BatchFolders(batchId))
        {
            var lines = ReadManifest(folder) ?? [];
            foreach (var line in lines)
            {
                ct.ThrowIfCancellationRequested();
                if (!File.Exists(line.StagedPath))
                    continue;
                if (File.Exists(line.OriginalPath))
                {
                    skipped++;
                    continue;
                }
                if (await _fileOp.MoveToPathAsync(line.StagedPath, line.OriginalPath, ct))
                    restored++;
            }
            if (lines.Count > 0 && lines.All(l => !File.Exists(l.StagedPath)))
                RemoveEmptyBatchFolder(folder);
        }
        return (restored, skipped);
    }

    /// <summary>
    /// 모두 되돌린 배치 폴더를 치운다. 빈 폴더와 manifest만 지우고 파일은 지우지 않는다.
    /// 다른 파일이 하나라도 남아 있으면 그 폴더(와 배치 폴더)는 그대로 둔다.
    /// </summary>
    private void RemoveEmptyBatchFolder(string batchFolder)
    {
        CloseManifest(batchFolder);
        try
        {
            var dirs = Directory.EnumerateDirectories(batchFolder, "*", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    IgnoreInaccessible = true,
                })
                .OrderByDescending(d => d.Length)
                .ToList();
            foreach (var d in dirs)
            {
                if (!Directory.EnumerateFileSystemEntries(d).Any())
                    Directory.Delete(d);
            }
            var left = Directory.EnumerateFileSystemEntries(batchFolder).ToList();
            if (left.Count == 1 && string.Equals(Path.GetFileName(left[0]), ManifestName, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(left[0]);
                Directory.Delete(batchFolder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 치우지 못해도 되돌리기는 끝났다. 남은 빈 폴더는 목록에 나오지 않는다.
        }
    }

    public async Task<bool> PurgeBatchAsync(Guid batchId, CancellationToken ct = default)
    {
        var ok = true;
        foreach (var folder in BatchFolders(batchId))
        {
            CloseManifest(folder);
            ok &= await _fileOp.MoveToRecycleBinAsync(folder, ct) == RecycleOutcome.Recycled;
        }
        return ok;
    }

    private void CloseManifest(string batchFolder)
    {
        lock (_lock)
        {
            if (_manifests.Remove(batchFolder, out var manifest))
                manifest.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var manifest in _manifests.Values)
                manifest.Dispose();
            _manifests.Clear();
        }
    }

    private IEnumerable<string> BatchFolders(Guid batchId) =>
        AllRoots()
            .Select(r => Path.Combine(r, batchId.ToString("N")))
            .Where(Directory.Exists)
            .ToList();

    private void RememberRoot(string root)
    {
        root = Path.GetFullPath(root);
        lock (_lock)
        {
            if (_knownRoots.Contains(root)) return;
            if (_rootIndexPath is not null)
            {
                using var index = new AppendOnlyFile(_rootIndexPath);
                index.AppendLine(Environment.NewLine + JsonSerializer.Serialize(root));
            }
            _knownRoots.Add(root);
        }
    }

    private IReadOnlyList<string> AllRoots()
    {
        var roots = _roots().ToList();
        lock (_lock) roots.AddRange(_knownRoots);
        if (_rootIndexPath is not null)
        {
            foreach (var line in AppendOnlyFile.ReadLines(_rootIndexPath))
            {
                try
                {
                    if (JsonSerializer.Deserialize<string>(line) is { } root && Path.IsPathFullyQualified(root))
                        roots.Add(root);
                }
                // 앱이 기록 도중 꺼져 남은 마지막 줄은 다른 보관함을 가리지 않는다.
                catch (JsonException) { }
            }
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>보관함 루트를 만들고 격리 표식을 남긴다(검사에서 항상 빠진다). 만들 수 없으면 null.</summary>
    private static string? PrepareRoot(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            var marker = Path.Combine(root, QuarantineFolder.MarkerFileName);
            if (!File.Exists(marker))
            {
                File.WriteAllText(marker, "DupeFinderPro 보관함입니다. 이 폴더는 중복 검사에서 제외됩니다.");
                File.SetAttributes(marker, FileAttributes.Hidden);
            }
            return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static List<ManifestLine>? ReadManifest(string batchFolder)
    {
        var path = Path.Combine(batchFolder, ManifestName);
        if (!File.Exists(path))
            return null;
        var valid = new List<ManifestLine>();
        foreach (var line in AppendOnlyFile.ReadLines(path))
        {
            try
            {
                if (JsonSerializer.Deserialize<ManifestLine>(line, JsonOpt) is { } entry &&
                    !string.IsNullOrWhiteSpace(entry.OriginalPath) && !string.IsNullOrWhiteSpace(entry.StagedPath))
                    valid.Add(entry);
            }
            catch (JsonException) { } // 이동 전 저장이 끊긴 의도는 건너뛰고, 앞서 보관한 파일은 계속 복원한다.
        }
        return valid
            .GroupBy(l => l.StagedPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToList();
    }

    /// <summary>"F:\" → "F", "\\server\share" → "server_share".</summary>
    private static string DriveLabel(string root) =>
        root.TrimEnd('\\', '/').TrimEnd(':').TrimStart('\\').Replace('\\', '_');

    private sealed record ManifestLine(string OriginalPath, string StagedPath, long SizeBytes, string ContentHash, DateTime StagedAt);
}
