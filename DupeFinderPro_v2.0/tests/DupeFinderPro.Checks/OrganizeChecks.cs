using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.Infrastructure.FileSystem;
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
            using var watchStaging = Staging(dir, "org-staging-watch");
            var classify = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), watchStaging);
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

        await OverwriteAsync(dir, check);
    }

    /// <summary>B2: 덮어쓰기는 기존 파일을 보관함에 먼저 옮기고, 같은 일괄 안의 이름 충돌은 덮어쓰지 않는다.</summary>
    public static async Task OverwriteAsync(string dir, Action<string, bool> check)
    {
        using var staging = Staging(dir, "org-staging");
        var classify = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), staging);

        var src1 = Path.Combine(dir, "org-ow-src");
        var dst1 = Path.Combine(dir, "org-ow-dst");
        Directory.CreateDirectory(src1);
        Directory.CreateDirectory(dst1);
        File.WriteAllText(Path.Combine(src1, "a.txt"), "new");
        File.WriteAllText(Path.Combine(dst1, "a.txt"), "old");
        var s1 = Scenario("ow", src1, dst1, ConflictMode.Overwrite);
        var moved1 = await classify.ExecuteAsync(await classify.PreviewAsync(s1), s1);
        var stagedOld = staging.ListBatches().SelectMany(b => Directory.EnumerateFiles(b.Folder, "a.txt", SearchOption.AllDirectories))
            .Any(f => File.ReadAllText(f) == "old");
        check($"S8-1 overwrite keeps the replaced file in staging instead of deleting it (moved={moved1}, target={File.ReadAllText(Path.Combine(dst1, "a.txt"))}, old staged={stagedOld})",
            moved1 == 1 && File.ReadAllText(Path.Combine(dst1, "a.txt")) == "new" && stagedOld);

        var src2 = Path.Combine(dir, "org-clash-src");
        var dst2 = Path.Combine(dir, "org-clash-dst");
        Directory.CreateDirectory(Path.Combine(src2, "x"));
        Directory.CreateDirectory(Path.Combine(src2, "y"));
        File.WriteAllText(Path.Combine(src2, "x", "a.txt"), "from x");
        File.WriteAllText(Path.Combine(src2, "y", "a.txt"), "from y");
        var s2 = Scenario("clash", src2, dst2, ConflictMode.Overwrite);
        var preview2 = await classify.PreviewAsync(s2);
        var moved2 = await classify.ExecuteAsync(preview2, s2);
        var landed = Directory.Exists(dst2) ? Directory.GetFiles(dst2).Select(File.ReadAllText).Order().ToList() : [];
        check($"S8-2 two files with the same name going to one place both survive, even in overwrite mode (targets={string.Join(",", preview2.Select(r => Path.GetFileName(r.TargetPath)))}, landed={string.Join("|", landed)})",
            moved2 == 2 && landed.SequenceEqual(["from x", "from y"]));

        using var broken = new StagingStore(new FileOperationService(), _ => @"Q:\no-such-drive\staging", @"Q:\no-such-drive\fallback", () => []);
        var classifyBroken = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), broken);
        var src3 = Path.Combine(dir, "org-nostage-src");
        var dst3 = Path.Combine(dir, "org-nostage-dst");
        Directory.CreateDirectory(src3);
        Directory.CreateDirectory(dst3);
        File.WriteAllText(Path.Combine(src3, "a.txt"), "new");
        File.WriteAllText(Path.Combine(dst3, "a.txt"), "old");
        var s3 = Scenario("nostage", src3, dst3, ConflictMode.Overwrite);
        var moved3 = await classifyBroken.ExecuteAsync(await classifyBroken.PreviewAsync(s3), s3);
        check($"S8-3 if the replaced file cannot be staged, nothing is moved (moved={moved3}, source kept={File.Exists(Path.Combine(src3, "a.txt"))}, target={File.ReadAllText(Path.Combine(dst3, "a.txt"))})",
            moved3 == 0 && File.Exists(Path.Combine(src3, "a.txt")) && File.ReadAllText(Path.Combine(dst3, "a.txt")) == "old");
    }

    public static StagingStore Staging(string dir, string name)
    {
        var root = Path.Combine(dir, name);
        return new StagingStore(new FileOperationService(), _ => root, root, () => [root]);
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
