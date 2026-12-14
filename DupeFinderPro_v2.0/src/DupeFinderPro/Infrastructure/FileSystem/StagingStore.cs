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
    private readonly FileVerifier _verifier = new();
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
        using var source = _verifier.TryOpenLocked(full, allowDelete: true);
        if (source?.Identity is not { } sourceId)
            throw new IOException("보관할 파일의 ID를 확인할 수 없습니다.");
        var hash = await Task.Run(() => source.ComputeHash(ct), ct).ConfigureAwait(false);
        if (new FileInfo(full).Length != sizeBytes || _verifier.IdentityOf(full) != sourceId ||
            !string.IsNullOrEmpty(contentHash) && !hash.Equals(contentHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("보관할 파일이 변경되었습니다.");
        var sameVolume = _verifier.IdentityOf(batchFolder)?.VolumeSerial == sourceId.VolumeSerial;
        var entry = new StagedFile(full, target, sizeBytes, hash, stagedAt ?? DateTime.Now, sameVolume ? sourceId : null);
        AppendOnlyFile manifest;
        lock (_lock)
        {
            if (!_manifests.TryGetValue(batchFolder, out manifest!))
                _manifests[batchFolder] = manifest = new AppendOnlyFile(Path.Combine(batchFolder, ManifestName));
        }
        // 앞의 기록이 중간에 끊겼어도 이번 의도와 붙어서 망가지지 않게 줄을 분리한다.
        manifest.AppendLine(Environment.NewLine + JsonSerializer.Serialize(entry, JsonOpt));
        if (_verifier.IdentityOf(full) != sourceId) throw new IOException("보관할 파일이 교체되었습니다.");
        if (!await _fileOp.MoveToPathAsync(full, target, ct).ConfigureAwait(false)) return null;
        // 다른 볼륨으로 복사하면 파일 ID가 바뀐다. 갱신 전 중단되어도 해시가 있는 사전 기록은 남는다.
        if (_verifier.IdentityOf(target) is { } targetId && entry.Identity != targetId)
            manifest.AppendLine(Environment.NewLine + JsonSerializer.Serialize(entry with { Identity = targetId }, JsonOpt));
        return target;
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
                batches.Add(new StagedBatch(id, lines.Min(l => l.StagedAt), present.Count, present.Sum(l => new FileInfo(l.StagedPath).Length), folder) { Entries = present });
            }
        }
        return batches.OrderByDescending(b => b.Started).ToList();
    }

    private ILockedFile Verify(StagedFile entry, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(entry.ContentHash))
            throw new IOException("이전 보관 기록에 해시가 없습니다. 보관 폴더에서 직접 확인하세요.");
        var info = new FileInfo(entry.StagedPath);
        for (var dir = info.Directory; dir is not null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("보관 경로에 링크가 있습니다.");
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length != entry.SizeBytes)
            throw new IOException("보관된 파일이 변경되었습니다.");
        var file = _verifier.TryOpenLocked(entry.StagedPath, allowDelete: true);
        try
        {
            if (file?.Identity is not { } id || (entry.Identity.HasValue && id != entry.Identity) ||
                !file.ComputeHash(ct).Equals(entry.ContentHash, StringComparison.OrdinalIgnoreCase) ||
                _verifier.IdentityOf(entry.StagedPath) != id)
                throw new IOException("보관된 파일을 확인할 수 없거나 내용이 바뀌었습니다.");
            return file;
        }
        catch { file?.Dispose(); throw; }
    }

    private async Task<bool> RestoreOneAsync(StagedFile entry, CancellationToken ct)
    {
        if (File.Exists(entry.OriginalPath) || Directory.Exists(entry.OriginalPath)) return false;
        using var file = await Task.Run(() => Verify(entry, ct), ct).ConfigureAwait(false);
        if (_verifier.IdentityOf(entry.StagedPath) != file.Identity) return false;
        return await _fileOp.MoveToPathAsync(entry.StagedPath, entry.OriginalPath, ct).ConfigureAwait(false);
    }

    public async Task<bool> RollbackAsync(Guid batchId, string stagedPath, string originalPath, string hash)
    {
        foreach (var root in AllRoots())
        {
            var folder = Path.Combine(root, batchId.ToString("N"));
            if (!stagedPath.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            var rows = ReadManifest(folder);
            var entry = rows?.SingleOrDefault(e => e.StagedPath == stagedPath &&
                e.OriginalPath.Equals(Path.GetFullPath(originalPath), StringComparison.OrdinalIgnoreCase) && e.ContentHash == hash);
            if (entry is null || !await RestoreOneAsync(entry, CancellationToken.None).ConfigureAwait(false)) return false;
            if (rows!.All(e => !File.Exists(e.StagedPath))) RemoveEmptyBatchFolder(folder);
            return true;
        }
        return false;
    }

    public async Task<(int Restored, int Skipped)> RestoreBatchAsync(StagedBatch batch, CancellationToken ct = default)
    {
        RequireCurrent(batch);
        int restored = 0, skipped = 0;
        foreach (var line in batch.Entries)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await RestoreOneAsync(line, ct).ConfigureAwait(false)) restored++;
                else skipped++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
        }
        if (skipped == 0) RemoveEmptyBatchFolder(batch.Folder);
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

    private static void CheckContents(StagedBatch batch, CancellationToken ct)
    {
        // 폴더 전체를 비우므로 기록에 없는 파일과 링크가 있으면 중단한다.
        var expected = batch.Entries.Select(e => e.StagedPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        expected.Add(Path.Combine(batch.Folder, ManifestName));
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 };
        foreach (var path in Directory.EnumerateFileSystemEntries(batch.Folder, "*", options))
        {
            ct.ThrowIfCancellationRequested();
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
                (!attributes.HasFlag(FileAttributes.Directory) && !expected.Remove(path)))
                throw new IOException("보관 목록에 없는 파일이나 링크가 있어 비우지 않았습니다.");
        }
        if (expected.Count != 0) throw new IOException("보관 내용이 바뀌었습니다. 다시 확인하세요.");
    }

    public async Task<bool> PurgeBatchAsync(StagedBatch batch, CancellationToken ct = default)
    {
        RequireCurrent(batch);
        var handles = new List<ILockedFile>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var entry in batch.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    handles.Add(Verify(entry, ct));
                }
                // 큰 파일의 해시를 계산하는 동안 기록이나 디렉터리가 바뀌었을 수 있다.
                RequireCurrent(batch);
                CheckContents(batch, ct);
            }, ct).ConfigureAwait(false);
            for (int i = 0; i < handles.Count; i++)
                if (_verifier.IdentityOf(batch.Entries[i].StagedPath) != handles[i].Identity)
                    throw new IOException("보관 파일이 교체되었습니다.");
            CloseManifest(batch.Folder);
            return await _fileOp.MoveToRecycleBinAsync(batch.Folder, ct).ConfigureAwait(false) == RecycleOutcome.Recycled;
        }
        finally { foreach (var handle in handles) handle.Dispose(); }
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

    // 여러 볼륨에 걸친 한 작업도 화면에서는 위치마다 한 줄이다.
    private void RequireCurrent(StagedBatch batch)
    {
        if (batch.Entries.Count == 0 || batch.Files != batch.Entries.Count ||
            !AllRoots().Any(root => string.Equals(Path.Combine(root, batch.BatchId.ToString("N")), batch.Folder, StringComparison.OrdinalIgnoreCase)) ||
            File.GetAttributes(batch.Folder).HasFlag(FileAttributes.ReparsePoint) ||
            ReadManifest(batch.Folder) is not { } lines ||
            !lines.Where(e => File.Exists(e.StagedPath)).SequenceEqual(batch.Entries))
            throw new IOException("보관 내용이 바뀌었습니다. 목록을 다시 확인하세요.");
    }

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

    private static List<StagedFile>? ReadManifest(string batchFolder)
    {
        var path = Path.Combine(batchFolder, ManifestName);
        if (!File.Exists(path))
            return null;
        var valid = new List<StagedFile>();
        foreach (var line in AppendOnlyFile.ReadLines(path))
        {
            try
            {
                if (JsonSerializer.Deserialize<StagedFile>(line, JsonOpt) is { } entry &&
                    !string.IsNullOrWhiteSpace(entry.OriginalPath) && !string.IsNullOrWhiteSpace(entry.StagedPath) &&
                    Path.IsPathFullyQualified(entry.OriginalPath) && Path.IsPathFullyQualified(entry.StagedPath) &&
                    Path.GetFullPath(entry.StagedPath).StartsWith(Path.GetFullPath(batchFolder) + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    valid.Add(entry);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException) { } // 이동 전 저장이 끊긴 의도는 건너뛰고, 앞서 보관한 파일은 계속 복원한다.
        }
        return valid
            .GroupBy(l => l.StagedPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .ToList();
    }

    /// <summary>"F:\" → "F", "\\server\share" → "server_share".</summary>
    private static string DriveLabel(string root) =>
        root.TrimEnd('\\', '/').TrimEnd(':').TrimStart('\\').Replace('\\', '_');
}
