using System.Text.Encodings.Web;
using System.Text.Json;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;

namespace DupeFinderPro.Infrastructure.Storage;

/// <summary>
/// %AppData%\DupeFinderPro\cleanup-log.jsonl에 한 줄씩 덧붙이고, 배치마다 동의한 계획을 plans\plan-{배치ID}.json에 먼저 저장한다.
/// </summary>
public sealed class JsonlCleanupLog : ICleanupLog
{
    private static readonly JsonSerializerOptions JsonOpt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _filePath;
    private readonly string _plansDir;
    private readonly object _lock = new();

    public JsonlCleanupLog() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupeFinderPro", "cleanup-log.jsonl"))
    {
    }

    public JsonlCleanupLog(string filePath)
    {
        _filePath = filePath;
        _plansDir = Path.Combine(Path.GetDirectoryName(filePath)!, "plans");
    }

    public void Record(CleanupLogEntry entry)
    {
        var line = JsonSerializer.Serialize(entry, JsonOpt) + Environment.NewLine;
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            File.AppendAllText(_filePath, line);
        }
    }

    public void BeginBatch(Guid batchId, IReadOnlyList<GroupPlan> plans)
    {
        var saved = new SavedBatch(batchId, DateTime.Now, plans
            .SelectMany(p => p.Actions.Select(a => new SavedAction(a.File.FullPath, a.Action.ToString(), p.ContentHash)))
            .ToList());
        lock (_lock)
        {
            Directory.CreateDirectory(_plansDir);
            File.WriteAllText(PlanPath(batchId), JsonSerializer.Serialize(saved, JsonOpt));
        }
    }

    public IReadOnlyList<UnfinishedBatch> FindUnfinished()
    {
        lock (_lock)
        {
            if (!Directory.Exists(_plansDir))
                return [];

            var recorded = ReadAll()
                .Where(e => e.BatchId is not null)
                .GroupBy(e => e.BatchId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(e => e.OriginalPath).ToHashSet(StringComparer.OrdinalIgnoreCase));

            var unfinished = new List<UnfinishedBatch>();
            foreach (var file in Directory.EnumerateFiles(_plansDir, "plan-*.json"))
            {
                if (JsonSerializer.Deserialize<SavedBatch>(File.ReadAllText(file), JsonOpt) is not { } batch)
                    continue;
                var done = recorded.GetValueOrDefault(batch.BatchId) ?? [];
                var missing = batch.Actions.Where(a => !done.Contains(a.OriginalPath)).ToList();
                if (missing.Count > 0)
                    unfinished.Add(new UnfinishedBatch(batch.BatchId, batch.Started, batch.Actions.Count,
                        batch.Actions.Count - missing.Count, missing.Count(a => File.Exists(a.OriginalPath))));
            }
            return unfinished.OrderBy(b => b.Started).ToList();
        }
    }

    /// <summary>기록 전체. 형식 필드가 없는 옛 줄도 읽는다(Schema=1).</summary>
    public IReadOnlyList<CleanupLogEntry> ReadAll()
    {
        lock (_lock)
        {
            if (!File.Exists(_filePath))
                return [];
            return File.ReadLines(_filePath)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Select(l => JsonSerializer.Deserialize<CleanupLogEntry>(l, JsonOpt))
                .OfType<CleanupLogEntry>()
                .ToList();
        }
    }

    private string PlanPath(Guid batchId) => Path.Combine(_plansDir, $"plan-{batchId:N}.json");

    private sealed record SavedBatch(Guid BatchId, DateTime Started, IReadOnlyList<SavedAction> Actions);
    private sealed record SavedAction(string OriginalPath, string Action, string ContentHash);
}
