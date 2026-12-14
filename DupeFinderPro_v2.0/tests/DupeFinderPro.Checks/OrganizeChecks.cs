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
            var settings = new JsonScenarioRepository(Path.Combine(dir, "org-watch-settings"));
            using var watcher = new WatcherService(classify, gate, settings, Path.Combine(dir, "org-watch-journal.jsonl"));
            var scenario = Scenario("watch", source, target) with { AllowAutoRun = true };
            var held = await gate.EnterAsync();
            settings.Save([scenario]);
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
        await GuardsAsync(dir, check);
        await AutoRunAsync(dir, check);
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
        var moved1 = (await classify.ExecuteAsync(await classify.PreviewAsync(s1), s1)).Moved;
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
        var moved2 = (await classify.ExecuteAsync(preview2, s2)).Moved;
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
        var moved3 = (await classifyBroken.ExecuteAsync(await classifyBroken.PreviewAsync(s3), s3)).Moved;
        check($"S8-3 if the replaced file cannot be staged, nothing is moved (moved={moved3}, source kept={File.Exists(Path.Combine(src3, "a.txt"))}, target={File.ReadAllText(Path.Combine(dst3, "a.txt"))})",
            moved3 == 0 && File.Exists(Path.Combine(src3, "a.txt")) && File.ReadAllText(Path.Combine(dst3, "a.txt")) == "old");
    }

    /// <summary>B3: 저장소·패키지 폴더와 정션은 고르지 않고, 목적지는 폴더 경계로 검사하며, 실패는 숨기지 않는다.</summary>
    public static async Task GuardsAsync(string dir, Action<string, bool> check)
    {
        using var staging = Staging(dir, "org-staging-guard");
        var classify = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), staging);

        var src = Path.Combine(dir, "org-guard-src");
        var dst = Path.Combine(dir, "org-guard-dst");
        foreach (var rel in new[] { @"repo\.git", @"repo\src", @"web\node_modules\pkg", "plain" })
            Directory.CreateDirectory(Path.Combine(src, rel));
        foreach (var rel in new[] { @"repo\src\a.txt", @"web\node_modules\pkg\b.txt", @"plain\c.txt" })
            File.WriteAllText(Path.Combine(src, rel), rel);
        var outside = Path.Combine(dir, "org-guard-outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "d.txt"), "through a junction");
        var junction = Path.Combine(src, "link");
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\" >nul") { UseShellExecute = false })!)
            mk.WaitForExit();
        var preview = await classify.PreviewAsync(Scenario("guard", src, dst));
        var picked = preview.Where(r => r.Problem is null).Select(r => Path.GetRelativePath(src, r.SourcePath)).Order().ToList();
        check($"S9-1 files in repositories and package folders are not picked (picked={string.Join(",", picked)})",
            picked.SequenceEqual([@"plain\c.txt"]));
        check($"S9-2 the organizer does not follow junctions (junction={Directory.Exists(junction)}, picked={string.Join(",", picked)})",
            Directory.Exists(junction) && !picked.Any(p => p.StartsWith("link")));
        if (Directory.Exists(junction)) Directory.Delete(junction);

        var sibling = new FileInfo(Path.Combine(src, "plain", "c.txt"));
        var escape = new ClassifyRule("escape", [], ConditionLogic.And, $@"..\{Path.GetFileName(dst)}2", "", DestinationMode.Default);
        var escaped = classify.BuildTargetPath(sibling, escape, dst);
        check($"S9-3 a target path cannot leave the target folder through a sibling with a longer name ({Path.GetRelativePath(dir, escaped)})",
            escaped.StartsWith(dst + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        var intoSource = Scenario("into-source", src, dst) with
        {
            Rules = [new ClassifyRule("txt", [new FileCondition(ConditionType.Extension, ConditionOperator.Equals, "txt")],
                ConditionLogic.And, "", Path.Combine(src, "plain", "sorted"), DestinationMode.Absolute)]
        };
        var intoRepo = Scenario("into-repo", src, dst) with
        {
            Rules = [new ClassifyRule("txt", [new FileCondition(ConditionType.Extension, ConditionOperator.Equals, "txt")],
                ConditionLogic.And, "", Path.Combine(src, "repo", "src"), DestinationMode.Absolute)]
        };
        var p1 = await classify.PreviewAsync(intoSource);
        var p2 = await classify.PreviewAsync(intoRepo);
        var run1 = await classify.ExecuteAsync(p1, intoSource);
        check($"S9-4 an absolute destination inside the source folder or a repository is refused ({p1.FirstOrDefault()?.Problem} / {p2.FirstOrDefault()?.Problem}, moved={run1.Moved})",
            p1.Count == 1 && p1[0].Problem is not null && p2.Count == 1 && p2[0].Problem is not null &&
            run1.Moved == 0 && File.Exists(Path.Combine(src, "plain", "c.txt")));

        var locked = Path.Combine(src, "plain", "c.txt");
        var normal = Scenario("locked", src, dst);
        var p3 = await classify.PreviewAsync(normal);
        OrganizeRunResult run3;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            run3 = await classify.ExecuteAsync(p3, normal);
        check($"S9-5 a file that fails to move is reported with a reason (moved={run3.Moved}, failures={string.Join(" | ", run3.Failures.Select(f => $"{Path.GetFileName(f.Path)}: {f.Reason}"))})",
            run3.Moved == 0 && run3.Failures.Count == 1 && run3.Failures[0].Path == locked && !string.IsNullOrWhiteSpace(run3.Failures[0].Reason));
    }

    /// <summary>B4: 자동 실행을 허용하지 않은 시나리오는 감시가 파일을 옮기지 않고 기록만 남긴다. 감시 실패도 기록한다.</summary>
    public static async Task AutoRunAsync(string dir, Action<string, bool> check)
    {
        using var staging = Staging(dir, "org-staging-auto");
        var classify = new ClassifyService(new MemoryOrganizeLog(), new MemoryClassifyRecords(), staging);
        var journal = Path.Combine(dir, "org-auto-journal.jsonl");
        var settings = new JsonScenarioRepository(Path.Combine(dir, "org-auto-settings"));
        using var watcher = new WatcherService(classify, new OperationGate(), settings, journal);
        string? alert = null;
        watcher.Problem += m => alert = m;

        var src = Path.Combine(dir, "org-auto-src");
        var dst = Path.Combine(dir, "org-auto-dst");
        Directory.CreateDirectory(src);
        var off = Scenario("auto-off", src, dst);
        settings.Save([off]);
        watcher.Start(off);
        var file = Path.Combine(src, "a.txt");
        File.WriteAllText(file, "stay");
        var noted = await WaitUntilAsync(() => File.Exists(journal) && Lines(journal).Any(l => l.Contains("a.txt")), TimeSpan.FromSeconds(10));
        check($"S10-1 with auto-run off the watcher only records the file (moved={!File.Exists(file)}, noted={noted})",
            File.Exists(file) && noted && Lines(journal).Any(l => l.Contains("auto-off") && l.Contains("자동 실행")));
        watcher.Stop(off.Id);

        var repo = Path.Combine(dir, "org-auto-repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var src2 = Path.Combine(dir, "org-auto-src2");
        Directory.CreateDirectory(src2);
        var bad = Scenario("auto-bad", src2, Path.Combine(repo, "inbox")) with { AllowAutoRun = true };
        settings.Save([bad]);
        watcher.Start(bad);
        var file2 = Path.Combine(src2, "b.txt");
        File.WriteAllText(file2, "refused");
        var failed = await WaitUntilAsync(() => File.Exists(journal) && Lines(journal).Any(l => l.Contains("b.txt")), TimeSpan.FromSeconds(10));
        check($"S10-2 a watcher failure is written to the journal and raised to the app (logged={failed}, alert={alert})",
            failed && File.Exists(file2) && alert is not null && alert.Contains("b.txt"));
        watcher.Stop(bad.Id);
    }

    private static string[] Lines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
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
    public bool ClearIfUnchanged(IReadOnlyList<OrganizeLogEntry> confirmed)
    {
        lock (Entries)
        {
            if (!Entries.SequenceEqual(confirmed)) return false;
            Entries.Clear();
            return true;
        }
    }
}

sealed class MemoryClassifyRecords : IClassifyRecordRepository
{
    public List<ClassifyRecord> Records { get; } = [];
    public IReadOnlyList<ClassifyRecord> GetAll() => Records;
    public bool Add(ClassifyRecord record) { Records.Add(record); return true; }
    public void Clear() => Records.Clear();
}
