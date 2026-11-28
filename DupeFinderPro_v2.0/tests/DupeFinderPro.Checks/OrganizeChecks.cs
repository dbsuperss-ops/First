using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.Infrastructure.Organize;

/// <summary>파일 분류(Organize) 안전 검사(B단계). Program.cs의 기본 검사에서 함께 실행한다.</summary>
static class OrganizeChecks
{
    public static async Task RunAsync(string dir, Action<string, bool> check)
    {
        // ── B1: 중복 정리가 실행 중이면 폴더 감시는 기다렸다가 처리한다 ──────────
        {
            var source = Path.Combine(dir, "org-watch-src");
            var target = Path.Combine(dir, "org-watch-dst");
            Directory.CreateDirectory(source);
            var gate = new OperationGate();
            var classify = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords());
            using var watcher = new WatcherService(classify, gate);
            var scenario = Scenario("watch", source, target);
            var held = await gate.EnterAsync();
            watcher.Start(scenario);
            var file = Path.Combine(source, "a.txt");
            File.WriteAllText(file, "watch me");
            await Task.Delay(3000);
            var movedWhileBusy = !File.Exists(file);
            held.Dispose();
            var moved = await WaitUntilAsync(() => !File.Exists(file), TimeSpan.FromSeconds(10));
            check($"S7-1 while a cleanup holds the gate the folder watcher waits, then moves the file (moved while busy={movedWhileBusy}, moved after={moved})",
                !movedWhileBusy && moved && File.Exists(Path.Combine(target, "a.txt")));
        }
    }

    public static Scenario Scenario(string name, string source, string target, ConflictMode conflict = ConflictMode.Rename) => new(
        Id: Guid.NewGuid(), Name: name, IsActive: true, SourceFolder: source, TargetFolder: target,
        IncludeSubfolders: true, ExcludeSystemFiles: true, CleanupEmptyFolders: false, ConflictMode: conflict,
        Rules: [new ClassifyRule("txt", [new FileCondition(ConditionType.Extension, ConditionOperator.Equals, "txt")],
            ConditionLogic.And, "", "", DestinationMode.Default)],
        IsScheduled: false, ScheduleTime: "09:00", ScheduleDays: []);

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var until = DateTime.Now + timeout;
        while (DateTime.Now < until)
        {
            if (condition()) return true;
            await Task.Delay(100);
        }
        return condition();
    }
}

sealed class MemoryOrganizeLog : IOrganizeLogRepository
{
    public List<OrganizeLogEntry> Entries { get; } = [];
    public IReadOnlyList<OrganizeLogEntry> GetAll() { lock (Entries) return [.. Entries]; }
    public bool AddRange(IReadOnlyList<OrganizeLogEntry> entries) { lock (Entries) Entries.AddRange(entries); return true; }
    public (int success, int fail) UndoBatch(Guid batchId) => (0, 0);
    public Guid GetLastBatchId() => Guid.Empty;
    public void Clear() { lock (Entries) Entries.Clear(); }
}

sealed class MemoryClassifyRecords : IClassifyRecordRepository
{
    public List<ClassifyRecord> Records { get; } = [];
    public IReadOnlyList<ClassifyRecord> GetAll() => Records;
    public bool Add(ClassifyRecord record) { Records.Add(record); return true; }
    public void Clear() => Records.Clear();
}
