using System.Text.Json;
using System.Text.Json.Serialization;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;

namespace DupeFinderPro.Infrastructure.Organize;

public sealed class JsonOrganizeLogRepository(string? dataFolder = null) : IOrganizeLogRepository
{
    private readonly string FilePath = OrganizeJson.DataFile(dataFolder, "organize-logs.json");
    private const int MaxLogCount = 2000;
    private static readonly JsonSerializerOptions JsonOpt = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private List<OrganizeLogEntry> ReadEntries() =>
        !File.Exists(FilePath) ? [] :
            JsonSerializer.Deserialize<List<OrganizeLogEntry>>(File.ReadAllText(FilePath), JsonOpt)
                ?? throw new JsonException("정리 기록을 읽을 수 없습니다.");

    public IReadOnlyList<OrganizeLogEntry> GetAll()
    {
        try { return ReadEntries(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public bool AddRange(IReadOnlyList<OrganizeLogEntry> entries)
    {
        try
        {
            var logs = ReadEntries();
            logs.AddRange(entries);
            // 이번 작업이 2,000건을 넘더라도 되돌리기 기록을 중간에서 자르지 않는다.
            var keep = Math.Max(MaxLogCount, entries.Count);
            if (logs.Count > keep) logs.RemoveRange(0, logs.Count - keep);
            OrganizeJson.Write(FilePath, logs, JsonOpt);
            return true;
        }
        catch { return false; }
    }

    public (int success, int fail) UndoBatch(Guid batchId)
    {
        var logs = ReadEntries();
        var verifier = new FileVerifier();
        var batch = Enumerable.Range(0, logs.Count)
            .Where(i => logs[i].BatchId == batchId && logs[i].Action == "이동").ToArray();
        if (batch.Length == 0) return (0, 0);

        // 충돌로 이름이 바뀔 수 있으므로 이동 전에 실제 복원 예정 경로를 내구성 있게 기록한다.
        // 여기서 쓰기에 실패하면 어떤 파일도 옮기지 않는다.
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var index in batch)
        {
            var entry = logs[index];
            if (entry.TargetIdentity is null || string.IsNullOrEmpty(entry.ContentHash)) continue;
            var path = entry.PendingRestorePath;
            // 보류 중 목적지가 새로 사용된 경우, 원본이 아직 이동 전임을 확인한 뒤 새 이름을 예약한다.
            if (path is null || ((File.Exists(path) || Directory.Exists(path)) &&
                verifier.IdentityOf(entry.TargetPath) == entry.TargetIdentity))
                path = GetNonConflict(entry.SourcePath, reserved);
            reserved.Add(path);
            logs[index] = entry with { PendingRestorePath = path };
        }
        if (reserved.Count == 0) return (0, batch.Length);
        OrganizeJson.Write(FilePath, logs, JsonOpt);

        var restored = new List<int>();
        foreach (var index in batch)
        {
            var entry = logs[index];
            if (entry.PendingRestorePath is not { } destination || entry.TargetIdentity is not { } expected ||
                string.IsNullOrEmpty(entry.ContentHash)) continue;
            try
            {
                // 이동 직후 앱이 중단됐으면 복원 경로의 ID와 내용까지 확인하고 남은 기록만 정리한다.
                bool completed = !File.Exists(entry.TargetPath);
                var path = completed ? destination : entry.TargetPath;
                using var current = verifier.TryOpenLocked(path, allowDelete: !completed);
                if (current?.Identity != expected ||
                    !current.ComputeHash(CancellationToken.None).Equals(entry.ContentHash, StringComparison.OrdinalIgnoreCase) ||
                    verifier.IdentityOf(path) != expected) continue;
                if (!completed)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Move(entry.TargetPath, destination, overwrite: false);
                }
                restored.Add(index);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // 이 항목은 예정 경로와 함께 남겨 두고 다음 파일을 처리한다.
            }
        }
        if (restored.Count != 0)
        {
            for (int i = restored.Count - 1; i >= 0; i--) logs.RemoveAt(restored[i]);
            OrganizeJson.Write(FilePath, logs, JsonOpt);
        }
        return (restored.Count, batch.Length - restored.Count);
    }

    public Guid GetLastBatchId() =>
        GetAll()
            .Where(l => l.BatchId != Guid.Empty && l.Action == "이동")
            .OrderByDescending(l => l.Timestamp)
            .Select(l => l.BatchId)
            .FirstOrDefault();

    public bool ClearIfUnchanged(IReadOnlyList<OrganizeLogEntry> confirmed)
    {
        if (confirmed.Count == 0 || !ReadEntries().SequenceEqual(confirmed)) return false;
        File.Delete(FilePath);
        return true;
    }

    private static string GetNonConflict(string path, HashSet<string> reserved)
    {
        bool Taken(string name) => reserved.Contains(name) || File.Exists(name) || Directory.Exists(name);
        if (!Taken(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        int i = 1;
        string result;
        do { result = Path.Combine(dir, $"{name}_{i++}{ext}"); }
        while (Taken(result));
        return result;
    }
}
