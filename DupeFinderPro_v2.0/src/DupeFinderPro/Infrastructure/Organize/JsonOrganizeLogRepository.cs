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
        var restored = new HashSet<OrganizeLogEntry>();
        int fail = 0;
        foreach (var entry in logs.Where(l => l.BatchId == batchId && l.Action == "이동"))
        {
            try
            {
                // 예전 로그에는 ID와 해시가 없다. 경로만으로 현재 파일을 옮기지 않는다.
                using var current = verifier.TryOpenLocked(entry.TargetPath, allowDelete: true);
                if (entry.TargetIdentity is not { } expected || string.IsNullOrEmpty(entry.ContentHash) ||
                    current?.Identity != expected ||
                    !string.Equals(current.ComputeHash(CancellationToken.None), entry.ContentHash, StringComparison.OrdinalIgnoreCase) ||
                    verifier.IdentityOf(entry.TargetPath) != expected)
                {
                    fail++;
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(entry.SourcePath)!);
                File.Move(entry.TargetPath, GetNonConflict(entry.SourcePath));
                restored.Add(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                fail++;
            }
        }

        if (restored.Count != 0)
        {
            logs.RemoveAll(restored.Contains);
            OrganizeJson.Write(FilePath, logs, JsonOpt);
        }
        return (restored.Count, fail);
    }

    public Guid GetLastBatchId() =>
        GetAll()
            .Where(l => l.BatchId != Guid.Empty && l.Action == "이동")
            .OrderByDescending(l => l.Timestamp)
            .Select(l => l.BatchId)
            .FirstOrDefault();

    public void Clear()
    {
        try { File.Delete(FilePath); }
        catch { }
    }

    private static string GetNonConflict(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        int i = 1;
        string result;
        do { result = Path.Combine(dir, $"{name}_{i++}{ext}"); }
        while (File.Exists(result));
        return result;
    }
}
