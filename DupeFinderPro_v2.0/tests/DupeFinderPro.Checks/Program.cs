using System.Security.Cryptography;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.ViewModels.Duplicate;
using DupeFinderPro.Infrastructure.Detection;
using DupeFinderPro.Infrastructure.Hashing;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Storage;

if (args.Contains("--scan"))
{
    foreach (var p in args.SkipWhile(a => a != "--scan").Skip(1))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(p, CancellationToken.None);
        Console.WriteLine($"{p}: files={r.Files.Count} excluded={r.ExcludedFolders} truncated={r.Truncated} emptyFolders={r.EmptyFolders?.Count} {sw.ElapsedMilliseconds}ms");
    }
    return 0;
}
// 실제 Windows 환경 검사(subst·매핑 드라이브·UNC·대용량)는 따로 실행한다: dotnet run -- --env
if (args.Contains("--env"))
    return await EnvChecks.RunAsync();
// 탐지 성능 측정: dotnet run -- --perf
// 디스크 읽기 성능 측정(C단계): dotnet run -- --perf-io
if (args.Contains("--perf-io"))
    return await IoPerfChecks.RunAsync(args.SkipWhile(a => a != "--degree").Skip(1).Select(int.Parse).Cast<int?>().FirstOrDefault());
if (args.Contains("--perf"))
    return await PerfChecks.RunAsync();

// 실제 휴지통 대신 임시 폴더의 파일만 지우는 대역(TempDelete)을 쓴다. 이동·격리는 실제 구현을 쓴다.
var dir = Directory.CreateTempSubdirectory("dupe-checks-").FullName;
var otherVolumeDir = OtherVolumeDir(dir);
var log = new MemoryLog();
var failures = 0;
var disposables = new List<IDisposable>();
try
{
    FileEntry Make(string name, int size, byte fill)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, size).ToArray());
        return new FileEntry(path, name, size, DateTime.Now, DateTime.Now, 0);
    }
    string HashOf(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    void Check(string label, bool ok)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {label}");
        if (!ok) failures++;
    }

    // ── 탐지 ───────────────────────────────────────────────────────────
    var files = new[]
    {
        Make("locked-A.bin", 100, 1), Make("other-100.bin", 100, 2),
        Make("locked-B.bin", 200, 3), Make("other-200.bin", 200, 4),
        Make("same-1.bin", 300, 5),   Make("same-2.bin", 300, 5),
    };

    var detector = new DuplicateDetector(new HashingService(), new KeeperRanker());
    using (new FileStream(files[0].FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
    using (new FileStream(files[2].FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        var (groups, skipped, _) = await detector.DetectAsync(files, new Progress<ScanProgress>());
        Check("unreadable files are never grouped", !groups.Any(g => g.Files.Any(f => f.FileName.StartsWith("locked"))));
        Check("identical files are still found", groups.Any(g => g.Files.Select(f => f.FileName).Order().SequenceEqual(["same-1.bin", "same-2.bin"])));
        Check("unreadable files are reported as skipped",
            skipped.Select(f => f.FileName).Order().SequenceEqual(["locked-A.bin", "locked-B.bin"]));
    }

    // 보관함 시험용: 볼륨 루트 대신 이 검사의 임시 폴더 아래에 보관한다.
    StagingStore TestStaging(IFileOperationService ops, string? rootOverride = null)
    {
        var store = new StagingStore(ops,
            _ => rootOverride ?? Path.Combine(dir, "staging-root"), Path.Combine(dir, "staging-fallback"),
            () => [rootOverride ?? Path.Combine(dir, "staging-root"), Path.Combine(dir, "staging-fallback")]);
        disposables.Add(store);
        return store;
    }

    // ── 기준 폴더(S2): 기준 폴더의 파일은 어떤 경로로도 처리하지 않는다 ──────────
    {
        var refCopies = new[] { Make("ref-direct-0.bin", 50, 11), Make("ref-direct-1.bin", 50, 11) with { Class = PathClass.Reference } };
        var direct = await new CleanupOrchestrator(new TempDelete(dir), new FileVerifier(), log, TestStaging(new TempDelete(dir))).ExecuteAsync(new GroupPlan(
            HashOf(refCopies[0].FullPath), refCopies, [new PlannedAction(refCopies[1], FileAction.Delete, "")], Path.Combine(dir, "quarantine")));
        Check($"S2-2 the orchestrator holds a reference file even when asked directly ({direct[0].Outcome}: {direct[0].Message})",
            direct[0].Outcome == ActionOutcome.Held && File.Exists(refCopies[1].FullPath));
    }

    // ── 남길 사본 고르기(S3) ─────────────────────────────────────────────
    {
        FileEntry E(string path, PathClass c, int priority = 0, int ageDays = 0) =>
            new(path, Path.GetFileName(path), 10, new DateTime(2026, 1, 1).AddDays(-ageDays), DateTime.MinValue, priority) { Class = c };
        var ranker = new KeeperRanker();
        var k1 = ranker.SelectKeeper([E(@"F:\scratch\a.bin", PathClass.Disposable), E(@"F:\work\a.bin", PathClass.Normal, priority: 1),
                                      E(@"F:\ref\a.bin", PathClass.Reference, priority: 2)]);
        var k2 = ranker.SelectKeeper([E(@"F:\scratch\a.bin", PathClass.Disposable), E(@"F:\work\a.bin", PathClass.Normal, priority: 1)]);
        Check($"S3-1 keep order is reference, then normal, then temporary folders ({k1.FullPath}, {k2.FullPath})",
            k1.FullPath == @"F:\ref\a.bin" && k2.FullPath == @"F:\work\a.bin");
        var k3 = ranker.SelectKeeper([E(@"F:\b\a.bin", PathClass.Normal, priority: 1), E(@"F:\a\deep\a.bin", PathClass.Normal)]);
        var k4 = ranker.SelectKeeper([E(@"F:\a\deep\a.bin", PathClass.Normal), E(@"F:\b\a.bin", PathClass.Normal)]);
        var k5 = ranker.SelectKeeper([E(@"F:\b\a.bin", PathClass.Normal), E(@"F:\c\a.bin", PathClass.Normal, ageDays: 30)]);
        var k6 = ranker.SelectKeeper([E(@"F:\c\a.bin", PathClass.Normal), E(@"F:\b\a.bin", PathClass.Normal)]);
        Check($"S3-2 within a class: search folder order, shallower path, older file, then name ({k3.FullPath}, {k4.FullPath}, {k5.FullPath}, {k6.FullPath})",
            k3.FullPath == @"F:\a\deep\a.bin" && k4.FullPath == @"F:\b\a.bin" && k5.FullPath == @"F:\c\a.bin" && k6.FullPath == @"F:\b\a.bin");
    }
    // ── 작업 기록 v2(S4) ─────────────────────────────────────────────────
    {
        var journalDir = Path.Combine(dir, "journal");
        var journal = new JsonlCleanupLog(Path.Combine(journalDir, "cleanup-log.jsonl"));
        disposables.Add(journal);
        Directory.CreateDirectory(journalDir);
        File.WriteAllText(Path.Combine(journalDir, "cleanup-log.jsonl"),
            "{\"Time\":\"2026-11-26T17:32:44+09:00\",\"Action\":\"Delete\",\"OriginalPath\":\"C:\\\\old.bin\",\"NewPath\":null,\"ContentHash\":\"AA\",\"Outcome\":\"Succeeded\",\"Message\":\"완료\"}" + Environment.NewLine);
        var unfinishedFiles = new[] { Make("journal-0.bin", 50, 12), Make("journal-1.bin", 50, 12) };
        var batchId = Guid.NewGuid();
        journal.BeginBatch(batchId, [new GroupPlan(HashOf(unfinishedFiles[0].FullPath), unfinishedFiles,
            unfinishedFiles.Select(f => new PlannedAction(f, FileAction.Delete, "")).ToList(), "", batchId)]);
        journal.Record(new CleanupLogEntry(DateTime.Now, "Delete", unfinishedFiles[0].FullPath, null, "AA", "Held", "보류",
            Schema: 2, BatchId: batchId));
        var all = journal.ReadAll();
        Check($"S4-2 old (v1) and new (v2) lines are both read ({string.Join(",", all.Select(e => e.Schema))})",
            all.Count == 2 && all[0].Schema == 1 && all[1].Schema == 2 && all[1].BatchId == batchId);
        var unfinished = journal.FindUnfinished();
        Check($"S4-4 a batch with a saved plan but only some results is found as unfinished ({string.Join(",", unfinished.Select(u => $"{u.Planned}/{u.Recorded}/{u.StillPresent}"))})",
            unfinished.Count == 1 && unfinished[0].BatchId == batchId && unfinished[0].Planned == 2 && unfinished[0].Recorded == 1 && unfinished[0].StillPresent == 1);
    }

    // ── 보관함(S5): 기본 처리는 같은 볼륨 보관함으로 옮기기 ────────────────
    {
        var ops = new TempDelete(dir);
        var staging = TestStaging(ops);
        var batch = Guid.NewGuid();
        var f = Make("stage-a.bin", 50, 13);
        var idBefore = FileIdentityReader.TryGet(f.FullPath);
        var staged = await staging.StageAsync(f.FullPath, f.SizeBytes, HashOf(f.FullPath), batch);
        Check($"S5-1 staging on the same volume is a rename (same file ID, original gone={!File.Exists(f.FullPath)})",
            staged is not null && File.Exists(staged) && !File.Exists(f.FullPath) && FileIdentityReader.TryGet(staged) == idBefore);
        var expected = Path.Combine(dir, "staging-root", batch.ToString("N"),
            Path.GetPathRoot(f.FullPath)!.TrimEnd('\\', ':'), Path.GetRelativePath(Path.GetPathRoot(f.FullPath)!, f.FullPath));
        Check($"S5-2 the staged path keeps the original folder structure ({staged})", string.Equals(staged, expected, StringComparison.OrdinalIgnoreCase));
        var stagedScan = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [Path.Combine(dir, "staging-root")], ExcludeSystemFiles = false, IncludeRiskyFolders = true },
            new Progress<ScanProgress>())).Files;
        Check($"S5-3 the staging area never shows up in a scan (found={stagedScan.Count})", stagedScan.Count == 0);

        var g = Make("stage-b.bin", 50, 14);
        var h = Make("stage-c.bin", 50, 15);
        await staging.StageAsync(g.FullPath, g.SizeBytes, HashOf(g.FullPath), batch);
        await staging.StageAsync(h.FullPath, h.SizeBytes, HashOf(h.FullPath), batch);
        File.WriteAllText(h.FullPath, "someone made a new file here");
        var listed = staging.ListBatches().SingleOrDefault(b => b.BatchId == batch);
        var (restored, skipped) = await staging.RestoreBatchAsync(listed!);
        Check($"S5-4 restoring a batch puts files back and never overwrites (listed files={listed?.Files}, restored={restored}, skipped={skipped})",
            listed?.Files == 3 && restored == 2 && skipped == 1 && File.Exists(f.FullPath) && File.Exists(g.FullPath) &&
            File.ReadAllText(h.FullPath) == "someone made a new file here");
        var partialFolder = Path.Combine(dir, "staging-root", batch.ToString("N"));
        Check($"S5-4b a batch with a file left in it keeps its folder (exists={Directory.Exists(partialFolder)})",
            Directory.Exists(partialFolder) && staging.ListBatches().Any(b => b.BatchId == batch));

        var whole = Guid.NewGuid();
        var w1 = Make("stage-w1.bin", 50, 31);
        var w2 = Make("stage-w2.bin", 50, 32);
        await staging.StageAsync(w1.FullPath, w1.SizeBytes, HashOf(w1.FullPath), whole);
        await staging.StageAsync(w2.FullPath, w2.SizeBytes, HashOf(w2.FullPath), whole);
        var wholeFolder = Path.Combine(dir, "staging-root", whole.ToString("N"));
        var (wRestored, _) = await staging.RestoreBatchAsync(staging.ListBatches().Single(b => b.BatchId == whole));
        Check($"S5-4c restoring every file removes the empty batch folder (restored={wRestored}, folder left={Directory.Exists(wholeFolder)})",
            wRestored == 2 && File.Exists(w1.FullPath) && File.Exists(w2.FullPath) && !Directory.Exists(wholeFolder));

        var stray = Guid.NewGuid();
        var s1 = Make("stage-s1.bin", 50, 33);
        await staging.StageAsync(s1.FullPath, s1.SizeBytes, HashOf(s1.FullPath), stray);
        var strayFolder = Path.Combine(dir, "staging-root", stray.ToString("N"));
        var strayFile = Path.Combine(strayFolder, "not-in-manifest.txt");
        File.WriteAllText(strayFile, "keep me");
        await staging.RestoreBatchAsync(staging.ListBatches().Single(b => b.BatchId == stray));
        Check($"S5-4d a file the manifest does not list is never removed with the batch folder (kept={File.Exists(strayFile)})",
            File.Exists(s1.FullPath) && File.Exists(strayFile));

        var stagingVm = new DupeFinderPro.ViewModels.Duplicate.StagingViewModel(staging) { StatusMessage = "2개를 원래 위치로 되돌렸습니다." };
        stagingVm.Open();
        Check($"S5-4e reopening the archive page clears the previous result message ('{stagingVm.StatusMessage}')",
            stagingVm.StatusMessage == string.Empty);

        var noRoot = new StagingStore(ops, _ => @"Q:\no-such-drive\.DupeFinderPro-Staging", Path.Combine(dir, "staging-fallback"),
            () => [Path.Combine(dir, "staging-fallback")]);
        disposables.Add(noRoot);
        var k = Make("stage-d.bin", 50, 16);
        var fallbackPath = await noRoot.StageAsync(k.FullPath, k.SizeBytes, HashOf(k.FullPath), Guid.NewGuid());
        Check($"S5-5 if the volume root cannot be used, the fallback staging folder is used ({fallbackPath})",
            fallbackPath is not null && fallbackPath.StartsWith(Path.Combine(dir, "staging-fallback")) && File.Exists(fallbackPath));

        var old = Guid.NewGuid();
        var m = Make("stage-e.bin", 50, 17);
        await staging.StageAsync(m.FullPath, m.SizeBytes, HashOf(m.FullPath), old, DateTime.Now.AddDays(-40));
        var expired = staging.ListBatches().Where(b => b.Started < DateTime.Now.AddDays(-30)).ToList();
        Check($"S5-6 batches past the retention period are listed but never emptied automatically (expired={expired.Count})",
            expired.Count == 1 && expired[0].BatchId == old && Directory.EnumerateFiles(expired[0].Folder, "stage-e.bin", SearchOption.AllDirectories).Any());
        var purged = await staging.PurgeBatchAsync(staging.ListBatches().Single(b => b.BatchId == old));
        Check($"S5-6 emptying a batch is a separate, explicit action (purged={purged}, listed after={staging.ListBatches().Any(b => b.BatchId == old)})",
            purged && !staging.ListBatches().Any(b => b.BatchId == old));
    }
    // ── 검색 폴더 겹침 ─────────────────────────────────────────────────
    var root = Path.Combine(dir, "scan");
    var sub = Path.Combine(root, "sub");
    Directory.CreateDirectory(sub);
    File.WriteAllBytes(Path.Combine(sub, "only.bin"), new byte[64]);
    foreach (var (label, paths) in new (string, string[])[]
    {
        ("parent+child", [root, sub]), ("child+parent", [sub, root]), ("same twice", [root, root]),
        ("case + trailing slash", [root, root.ToUpperInvariant() + "\\"]),
        ("slashes + dot segments", [root, root.Replace('\\', '/') + "/sub/../sub"]),
    })
    {
        var found = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = paths, ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
        var (dupes, _, _) = await detector.DetectAsync(found, new Progress<ScanProgress>());
        Check($"overlap {label}: one file is collected once (entries={found.Count}, groups={dupes.Count})", found.Count == 1 && dupes.Count == 0);
        Check($"overlap {label}: highest priority is kept (priority={found[0].SourcePriority})", found[0].SourcePriority == 0);
    }

    // ── 같은 실제 파일(I1) ─────────────────────────────────────────────
    void Mklink(string args)
    {
        using var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink {args} >nul") { UseShellExecute = false })!;
        mk.WaitForExit();
    }

    var link = Path.Combine(dir, "scan-junction");
    Mklink($"/J \"{link}\" \"{root}\"");
    var refReal = Path.Combine(dir, "ref-real");
    var refJunction = Path.Combine(dir, "ref-junction");
    Directory.CreateDirectory(Path.Combine(refReal, "sub"));
    File.WriteAllBytes(Path.Combine(refReal, "sub", "a.bin"), new byte[64]);
    var refOther = Path.Combine(dir, "ref-other");
    Directory.CreateDirectory(refOther);
    File.WriteAllBytes(Path.Combine(refOther, "a.bin"), new byte[64]);
    Mklink($"/J \"{refJunction}\" \"{refReal}\"");
    var refScan = (await new FileScanner().ScanAsync(
        ScanFilter.Empty with { IncludePaths = [refReal, refOther], ReferencePaths = [refJunction], ExcludeSystemFiles = false },
        new Progress<ScanProgress>())).Files;
    // 기준 폴더도 함께 훑으므로 정션 경로의 같은 파일이 한 번 더 나온다(탐지 단계에서 같은 실제 파일로 합쳐진다).
    Check($"S2-3 a reference folder given through a junction marks the real folder ({string.Join(",", refScan.Select(f => $"{Path.GetRelativePath(dir, f.FullPath)}={f.Class}"))})",
        refScan.Where(f => !f.FullPath.StartsWith(refOther)).All(f => f.Class == PathClass.Reference) &&
        refScan.Any(f => f.FullPath.StartsWith(refReal)) &&
        refScan.Single(f => f.FullPath.StartsWith(refOther)).Class != PathClass.Reference);
    if (Directory.Exists(refJunction)) Directory.Delete(refJunction);
    Check("S2-4 a scan whose search folders all sit inside reference folders is refused",
        PathPolicy.AllInsideReference([Path.Combine(refReal, "sub"), refReal], [refReal]) &&
        !PathPolicy.AllInsideReference([refReal, refOther], [refReal]) &&
        !PathPolicy.AllInsideReference([refReal], []));

    var linked = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [root, link], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    var (jGroups, _, jAliases) = await detector.DetectAsync(linked, new Progress<ScanProgress>());
    Check($"I1 junction root: one physical file is not its own duplicate (junction={Directory.Exists(link)}, entries={linked.Count}, groups={jGroups.Count}, merged={jAliases.Count})",
        Directory.Exists(link) && linked.Count == 2 && jGroups.Count == 0 && jAliases.Count == 1);
    Check("I1 junction root: the path from the higher-priority folder is kept", jAliases.Count == 1 && jAliases[0].FullPath.StartsWith(link));
    if (Directory.Exists(link)) Directory.Delete(link);

    var hardDir = Path.Combine(dir, "hard");
    Directory.CreateDirectory(hardDir);
    var hardA = Path.Combine(hardDir, "a.bin");
    var hardB = Path.Combine(hardDir, "b.bin");
    File.WriteAllBytes(hardA, new byte[64]);
    Mklink($"/H \"{hardB}\" \"{hardA}\"");
    var hardFound = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [hardDir], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    var (hGroups, _, hAliases) = await detector.DetectAsync(hardFound, new Progress<ScanProgress>());
    Check($"I1 hard links are merged, not grouped (link={File.Exists(hardB)}, entries={hardFound.Count}, groups={hGroups.Count}, merged={hAliases.Count})",
        File.Exists(hardB) && hardFound.Count == 2 && hGroups.Count == 0 && hAliases.Count == 1);
    // ── 항상 제외하는 폴더(I19)·빈 파일(I7) ────────────────────────────
    var q = Path.Combine(dir, "q-scan");
    var marked = Path.Combine(q, "my-quarantine");
    var recycle = Path.Combine(q, "$RECYCLE.BIN", "S-1");
    Directory.CreateDirectory(Path.Combine(marked, "nested"));
    Directory.CreateDirectory(recycle);
    File.WriteAllText(Path.Combine(marked, QuarantineFolder.MarkerFileName), "");
    foreach (var p in new[] { Path.Combine(q, "orig.bin"), Path.Combine(marked, "nested", "orig.bin"), Path.Combine(recycle, "orig.bin") })
        File.WriteAllBytes(p, Enumerable.Repeat((byte)7, 128).ToArray());
    var qFound = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [q, marked], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    Check($"I19 quarantine and recycle bin folders are never collected (found={string.Join(",", qFound.Select(f => Path.GetRelativePath(q, f.FullPath)))})",
        qFound.Count == 1 && qFound[0].FullPath == Path.Combine(q, "orig.bin"));

    // 저장소(.git 폴더·워크트리의 .git 파일)와 패키지 폴더는 항상, AppData는 시스템 파일 보호가 켜져 있으면 수집하지 않는다.
    var proj = Path.Combine(dir, "proj-scan");
    var repo = Path.Combine(proj, "repo");
    var worktree = Path.Combine(proj, "worktree");
    Directory.CreateDirectory(Path.Combine(repo, ".git"));
    Directory.CreateDirectory(Path.Combine(repo, "src"));
    Directory.CreateDirectory(worktree);
    File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: ../repo/.git/worktrees/w");
    var depDirs = new[] { "node_modules", ".venv", "site-packages" }.Select(d => Path.Combine(proj, "app", d, "pkg")).ToArray();
    foreach (var d in depDirs) Directory.CreateDirectory(d);
    Directory.CreateDirectory(Path.Combine(proj, "plain"));
    foreach (var p in new[] { Path.Combine(repo, "src", "uv.lock"), Path.Combine(worktree, "uv.lock"), Path.Combine(proj, "plain", "uv.lock") }
                 .Concat(depDirs.Select(d => Path.Combine(d, "uv.lock"))))
        File.WriteAllBytes(p, Enumerable.Repeat((byte)8, 128).ToArray());
    var projFound = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [proj, repo], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    Check($"repositories, worktrees and package folders are never collected (found={string.Join(",", projFound.Select(f => Path.GetRelativePath(proj, f.FullPath)))})",
        projFound.Count == 1 && projFound[0].FullPath == Path.Combine(proj, "plain", "uv.lock"));
    var appData = Path.Combine(proj, "AppData", "Local", "tool");
    Directory.CreateDirectory(appData);
    File.WriteAllBytes(Path.Combine(appData, "uv.lock"), Enumerable.Repeat((byte)8, 128).ToArray());
    var appDataOn = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [appData] }, new Progress<ScanProgress>())).Files;
    var appDataOff = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [appData], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    Check($"S1-2 system folders (AppData) are skipped even with system file protection off ({appDataOn.Count}/{appDataOff.Count})",
        appDataOn.Count == 0 && appDataOff.Count == 0);

    // ── 경로 규칙(S1): 11-26에 지워진 위치는 사본이 있어도 수집하지 않는다 ──────
    var risky = Path.Combine(dir, "risky-scan");
    var riskyCopies = new[]
    {
        @"proj\bin\Release\a.dat", @"proj\obj\a.dat", @"web\dist\a.dat", @"home\.rustup\toolchains\a.dat",
        @"home\.claude\plugins\x\a.dat", @"PC-Backup-20261107\docs\a.dat", @"Windows.old\Users\a.dat",
        @"app\node_modules\pkg\a.dat", @"tool\a.dat", @"plain\a.dat", @"Database\a.dat"
    };
    Directory.CreateDirectory(Path.Combine(risky, "tool"));
    File.WriteAllText(Path.Combine(risky, "tool", "tool.exe"), "exe");
    File.WriteAllText(Path.Combine(risky, "tool", "tool.dll"), "dll");
    foreach (var rel in riskyCopies)
    {
        var p = Path.Combine(risky, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, Enumerable.Repeat((byte)9, 128).ToArray());
    }
    var dataDir = Path.Combine(risky, "Data");
    Directory.CreateDirectory(dataDir);
    File.WriteAllBytes(Path.Combine(dataDir, "a.dat"), Enumerable.Repeat((byte)9, 128).ToArray());
    var riskyScan = await new FileScanner().ScanAsync(
        ScanFilter.Empty with { IncludePaths = [risky], ExcludePaths = [dataDir], ExcludeSystemFiles = false, IncludeExtensions = [".dat"] },
        new Progress<ScanProgress>());
    var riskyFound = riskyScan.Files.Select(f => Path.GetRelativePath(risky, f.FullPath)).OrderBy(p => p).ToList();
    Check($"S1-1 build output, dot, backup, Windows.old, package and installed-app folders are not collected (found={string.Join(",", riskyFound)})",
        riskyFound.SequenceEqual([@"Database\a.dat", @"plain\a.dat"]));
    Check($"S1-4 excluding Data does not exclude Database (found Database={riskyFound.Contains(@"Database\a.dat")})",
        riskyFound.Contains(@"Database\a.dat") && !riskyFound.Contains(@"Data\a.dat"));
    var byRule = riskyScan.ExcludedByRule;
    Check($"S1-6 files left out by rule are counted by reason ({string.Join(", ", byRule.Select(r => $"{r.Key}={r.Value}"))})",
        byRule.GetValueOrDefault(PathPolicy.BuildReason) == 3 && byRule.GetValueOrDefault(PathPolicy.DotFolderReason) == 2 &&
        byRule.GetValueOrDefault(PathPolicy.BackupReason) == 1 && byRule.GetValueOrDefault(PathPolicy.SystemReason) == 1 &&
        byRule.GetValueOrDefault(PathPolicy.PackageReason) == 1 && byRule.GetValueOrDefault(PathPolicy.InstalledAppReason) == 3 &&
        byRule.GetValueOrDefault(PathPolicy.UserExcludedReason) == 1);
    var riskyAll = (await new FileScanner().ScanAsync(
        ScanFilter.Empty with { IncludePaths = [risky], ExcludeSystemFiles = false, IncludeRiskyFolders = true, IncludeExtensions = [".dat"] },
        new Progress<ScanProgress>())).Files;
    // Windows.old는 이 설정과 관계없이 빠지고, 제외 폴더를 주지 않았으므로 Data는 들어온다.
    Check($"S1-5 risky folders are collected only when asked ({riskyAll.Count})", riskyAll.Count == riskyCopies.Length - 1 + 1);

    var hiddenRoot = Path.Combine(dir, "hidden-scan");
    var hiddenDir = Path.Combine(hiddenRoot, "secret");
    Directory.CreateDirectory(hiddenDir);
    File.WriteAllBytes(Path.Combine(hiddenDir, "a.dat"), Enumerable.Repeat((byte)10, 128).ToArray());
    File.SetAttributes(hiddenDir, FileAttributes.Directory | FileAttributes.Hidden);
    var hiddenOn = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [hiddenRoot] }, new Progress<ScanProgress>())).Files;
    var hiddenOff = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [hiddenRoot], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    Check($"S1-3 normal files inside a hidden folder are skipped while hidden/system files are excluded ({hiddenOn.Count}/{hiddenOff.Count})",
        hiddenOn.Count == 0 && hiddenOff.Count == 1);

    var empty = Path.Combine(dir, "empty");
    Directory.CreateDirectory(empty);
    File.WriteAllBytes(Path.Combine(empty, ".gitkeep"), []);
    File.WriteAllBytes(Path.Combine(empty, "__init__.py"), []);
    var eDefault = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [empty], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    var eIncluded = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [empty], ExcludeSystemFiles = false, IncludeEmptyFiles = true }, new Progress<ScanProgress>())).Files;
    Check($"I7 empty files are excluded by default and included on request ({eDefault.Count}/{eIncluded.Count})", eDefault.Count == 0 && eIncluded.Count == 2);

    // ── 5단계: 작은 파일 해시 재사용의 경계 ────────────────────────────
    var edge = Path.Combine(dir, "edge");
    Directory.CreateDirectory(edge);
    byte[] Bytes(int n, byte last) { var b = Enumerable.Repeat((byte)1, n).ToArray(); b[^1] = last; return b; }
    File.WriteAllBytes(Path.Combine(edge, "4096-a.bin"), Bytes(4096, 9));
    File.WriteAllBytes(Path.Combine(edge, "4096-b.bin"), Bytes(4096, 9));
    File.WriteAllBytes(Path.Combine(edge, "4097-a.bin"), Bytes(4097, 1)); // 앞 4096바이트는 같고 마지막 1바이트만 다르다
    File.WriteAllBytes(Path.Combine(edge, "4097-b.bin"), Bytes(4097, 2));
    var edgeFiles = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [edge], ExcludeSystemFiles = false }, new Progress<ScanProgress>())).Files;
    var (edgeGroups, _, _) = await detector.DetectAsync(edgeFiles, new Progress<ScanProgress>());
    Check($"5 exactly 4KB duplicates are found and 4KB+1 files differing in the last byte are not ({string.Join(" | ", edgeGroups.Select(g => string.Join(",", g.Files.Select(f => f.FileName))))})",
        edgeGroups.Count == 1 && edgeGroups[0].Files.All(f => f.FileName.StartsWith("4096")) && edgeGroups[0].Hash == HashOf(Path.Combine(edge, "4096-a.bin")));

    // ── 3단계: 제외 경로는 폴더 경계로(I8) ────────────────────────────
    var exRoot = Path.Combine(dir, "exclude");
    foreach (var (folder, name) in new[] { ("data", "a.bin"), ("database", "b.bin") })
    {
        Directory.CreateDirectory(Path.Combine(exRoot, folder));
        File.WriteAllBytes(Path.Combine(exRoot, folder, name), new byte[10]);
    }
    var exFound = (await new FileScanner().ScanAsync(ScanFilter.Empty with
    {
        IncludePaths = [exRoot], ExcludePaths = [Path.Combine(exRoot, "data") + "\\"], ExcludeSystemFiles = false,
    }, new Progress<ScanProgress>())).Files;
    Check($"I8 excluding a folder does not exclude a sibling with a longer name (found={string.Join(",", exFound.Select(f => f.FileName))})",
        exFound.Select(f => f.FileName).SequenceEqual(["b.bin"]));

    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try
    {
        await detector.DetectAsync(files, new Progress<ScanProgress>(), cancelled.Token);
        Check("cancellation propagates", false);
    }
    catch (OperationCanceledException) { Check("cancellation propagates", true); }

    // ── 큰 파일 끝부분 해시(S11-5): 크기·앞부분이 같고 끝만 다른 큰 파일은 전체를 읽지 않고 갈린다 ──
    {
        var tail = Path.Combine(dir, "tail");
        Directory.CreateDirectory(tail);
        var bytes = new byte[2 << 20];
        new Random(5).NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(tail, "a.bin"), bytes);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(Path.Combine(tail, "b.bin"), bytes);
        var tailFiles = (await new FileScanner().ScanAsync(ScanFilter.Empty with { IncludePaths = [tail], ExcludeSystemFiles = false },
            new Progress<ScanProgress>())).Files;
        var counting = new FullHashCounter(new HashingService());
        var (tailGroups, tailSkipped, _) = await new DuplicateDetector(counting, new KeeperRanker(), _ => 4)
            .DetectAsync(tailFiles, new Progress<ScanProgress>());
        Check($"S11-5 large files differing only at the end are told apart without a full read (groups={tailGroups.Count}, full reads={counting.FullCalls})",
            tailGroups.Count == 0 && tailSkipped.Count == 0 && counting.FullCalls == 0);
    }

    // ── 장치 판정(S11-2): 로컬 디스크는 SSD·HDD로, 네트워크 경로는 네트워크로 알아본다 ──
    {
        var localKind = DeviceProfile.KindOf(dir);
        var uncKind = DeviceProfile.KindOf($@"\\localhost\{dir[0]}${dir[2..]}");
        Check($"S11-2 device kinds: local={localKind} ({DeviceProfile.ParallelismFor(dir)} at once), network path={uncKind}",
            localKind is DeviceKind.Ssd or DeviceKind.Hdd && uncKind == DeviceKind.Network);
    }

    // ── 정리 후보(S13): 규칙 → Jev(누를 때만) → 고른 파일만 보관함 ──────────
    {
        var now = new DateTime(2026, 12, 2, 12, 0, 0);
        var old = now.AddDays(-200);
        DupeFinderPro.Application.TidyFile T(string path, bool disposable = false, bool program = false, DateTime? when = null, long size = 1000) =>
            new(path, size, when ?? old, when ?? old, when ?? old, disposable, program);
        string V(DupeFinderPro.Application.TidyFile f) => TidyRules.Judge(f, now).Verdict.ToString();

        var rules = new[]
        {
            V(T(@"C:\Users\u\Downloads\setup.exe", disposable: true, program: true)),   // 프로그램 파일 → Keep
            V(T(@"C:\Users\u\Downloads\movie.crdownload", disposable: true, when: now.AddDays(-2))), // 최근 → Keep
            V(T(@"C:\Users\u\Downloads\movie.crdownload", disposable: true)),          // 오래된 받다 만 파일 → Delete
            V(T(@"C:\Users\u\Pictures\Thumbs.db")),                                    // 썸네일 캐시 → Delete
            V(T(@"C:\Users\u\Documents\~$report.docx", size: 162)),                    // Office 잠금 → Delete
            V(T(@"C:\Users\u\Documents\report.docx")),                                 // 문서 → Keep
            V(T(@"C:\Users\u\Downloads\report.docx", disposable: true)),               // 다운로드의 문서 → Review
            V(T(@"C:\Users\u\Downloads\tool.zip", disposable: true)),                  // → Review
        };
        Check($"S13-1 rules keep program/recent/personal files and mark only leftovers as deletable ({string.Join(",", rules)})",
            rules.SequenceEqual(["Keep", "Keep", "Delete", "Delete", "Delete", "Keep", "Review", "Review"]));

        // 복사하면 수정 시각은 원본 그대로이고 만든 시각만 새로 생긴다. 방금 받은 오래된 파일은 최근 파일이다.
        var copied = new DupeFinderPro.Application.TidyFile(@"C:\Users\u\Downloads\old.crdownload", 1000, old, old, now.AddDays(-1), true, false);
        Check("S13-1b a just-copied old file counts as recent (created yesterday, modified 200 days ago)",
            TidyRules.Judge(copied, now).Verdict == TidyVerdict.Keep);

        Check("S13-2 a Jev answer below 85% stays in review",
            TidyRules.FromJev("delete", 0.9) == TidyVerdict.Delete && TidyRules.FromJev("delete", 0.7) == TidyVerdict.Review
            && TidyRules.FromJev("keep", 0.95) == TidyVerdict.Keep && TidyRules.FromJev("other", 0.99) == TidyVerdict.Review);

        var jevOk = DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.Parse("""
            {"id":"x","answers":{"verdict":{"type":"choice","choice":"delete","confidence":0.8,"probabilities":{"delete":0.93,"keep":0.07}}},"usage":{"input_tokens":300}}
            """);
        var jevLow = DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.Parse("""
            {"answers":{"verdict":{"type":"choice","choice":"keep","probabilities":{"delete":0.4,"keep":0.6}}}}
            """);
        var jevBad = DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.Parse("not json");
        var jevOdd = DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.Parse("""{"answers":{"verdict":{"choice":"maybe","probabilities":{"maybe":1}}}}""");
        Check($"S13-3 Jev replies are read with their probability; broken or unknown answers fail ({jevOk.Verdict}/{jevOk.Probability}, {jevLow.Verdict}, {jevBad.Error}, {jevOdd.Error})",
            jevOk.Verdict == TidyVerdict.Delete && Math.Abs(jevOk.Probability - 0.93) < 1e-9
            && jevLow.Verdict == TidyVerdict.Review && jevBad.Verdict is null && jevBad.Error is not null && jevOdd.Verdict is null);

        // 모양이 어긋난 200 응답: 예외로 새지 않고 실패로 돌려줘야 한다(앱이 꺼지지 않게).
        var jevShapes = new[] { "null", "[]", "\"text\"", """{"answers":null}""", """{"answers":{"verdict":null}}""",
                                """{"answers":{"verdict":{"choice":5}}}""" }
            .Select(s => DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.Parse(s)).ToList();
        Check($"S13-3b Jev replies of the wrong shape fail instead of throwing ({jevShapes.Count(j => j.Verdict is null && j.Error is not null)}/{jevShapes.Count})",
            jevShapes.All(j => j.Verdict is null && j.Error is not null));

        using (var req = System.Text.Json.JsonDocument.Parse(DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.BuildRequest(T(@"C:\Users\u\Downloads\한글 파일.zip", disposable: true), now)))
        {
            var jr = req.RootElement;
            var jq = jr.GetProperty("questions").GetProperty("verdict");
            Check("S13-4 the Jev request sends only path, name, size and dates, with one delete/keep choice",
                jr.GetProperty("model").GetString() == "typesafe/jev-1.13"
                && jr.GetProperty("state").GetProperty("path").GetString() == @"C:\Users\u\Downloads\한글 파일.zip"
                && jr.GetProperty("state").EnumerateObject().All(p => p.Name is "path" or "file_name" or "extension" or "size" or "modified" or "last_opened" or "days_since_modified" or "folder_kind")
                && jq.GetProperty("type").GetString() == "choice"
                && jq.GetProperty("criteria").EnumerateObject().Select(p => p.Name).Order().SequenceEqual(["delete", "keep"]));
        }

        // 화면 흐름: 실제 파일로
        var tdir = Directory.CreateDirectory(Path.Combine(dir, "tidy", "Downloads")).FullName;
        string Mk(string name, int days)
        {
            var p = Path.Combine(tdir, name);
            File.WriteAllText(p, name);
            File.SetLastWriteTime(p, DateTime.Now.AddDays(-days));
            File.SetLastAccessTime(p, DateTime.Now.AddDays(-days));
            File.SetCreationTime(p, DateTime.Now.AddDays(-days));
            return p;
        }
        var partial = Mk("big.crdownload", 100);
        var zip = Mk("tool.zip", 100);
        var notes = Mk("notes.zip", 100);
        var fresh = Mk("today.crdownload", 0);

        var judge = new FakeTidyJudge();
        var tops = new TempDelete(dir);
        var tvm = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(judge, TestStaging(tops), new OperationGate(),
            (folder, ct) => DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(folder, ct), reportDir: Path.Combine(dir, "reports")) { FolderPath = tdir };
        await tvm.ScanCommand.ExecuteAsync(null);
        string VerdictOf(string p) => tvm.Visible.FirstOrDefault(i => i.File.FullPath == p)?.Verdict.ToString() ?? "hidden";
        Check($"S13-5 after a scan nothing is checked and leftovers are deletable (partial={VerdictOf(partial)}, zip={VerdictOf(zip)}, fresh={VerdictOf(fresh)})",
            tvm.CheckedCount == 0 && VerdictOf(partial) == "Delete" && VerdictOf(zip) == "Review" && VerdictOf(fresh) == "hidden");

        await tvm.JudgeCommand.ExecuteAsync(null);
        var askedWithoutConsent = judge.Calls;
        tvm.ConfirmSendAsync = _ => Task.FromResult(true);
        await tvm.JudgeCommand.ExecuteAsync(null);
        Check($"S13-6 Jev is asked only after consent, only about review files, and its verdict checks nothing (calls={askedWithoutConsent}->{judge.Calls}, sent={judge.Sent}, zip={VerdictOf(zip)}, notes={VerdictOf(notes)}, checked={tvm.CheckedCount})",
            askedWithoutConsent == 0 && judge.Calls == 1 && judge.Sent == 2
            && VerdictOf(zip) == "Delete" && VerdictOf(notes) == "Review" && tvm.CheckedCount == 0);

        tvm.CheckAllDeleteCommand.Execute(null);
        await tvm.MoveCheckedCommand.ExecuteAsync(null);
        var stillAll = File.Exists(partial) && File.Exists(zip);
        tvm.ConfirmMoveAsync = (_, _) => Task.FromResult(true);
        File.AppendAllText(zip, "changed after scan");
        await tvm.MoveCheckedCommand.ExecuteAsync(null);
        Check($"S13-7 moving needs confirmation, goes to staging, and skips files changed after the scan (unconfirmed kept={stillAll}, partial gone={!File.Exists(partial)}, zip kept={File.Exists(zip)}, notes kept={File.Exists(notes)})",
            stillAll && !File.Exists(partial) && File.Exists(zip) && File.Exists(notes) && File.Exists(fresh)
            && tvm.Status.Contains("1개를 보관함") && tvm.Status.Contains("바뀌거나"));

        // S13-9..12: 보호 파일만 빼고 모두 Jev로, 확신이 낮으면 agy로, 전체 선택은 보이지 않는 파일까지
        {
            var t2 = new DateTime(2026, 12, 2, 12, 0, 0);
            var o2 = t2.AddDays(-200);
            DupeFinderPro.Application.TidyFile Mk9(string name, DateTime when, bool program = false) =>
                new($@"C:\Users\u\Docs\{name}", 1000, when, when, when, false, program);
            var tfiles = new List<DupeFinderPro.Application.TidyFile>
            {
                Mk9("tool.zip", o2), Mk9("notes.zip", o2), Mk9("report.pdf", o2),   // 오래된 파일: 모두 Jev로
                Mk9("today.pdf", t2.AddDays(-1)),                              // 최근: 보호
                Mk9("setup.exe", o2, program: true),                           // 프로그램 파일: 보호
                Mk9("movie.crdownload", o2),                                    // 규칙이 이미 지워도 됨
            };
            for (var n = 0; n < 600; n++) tfiles.Add(Mk9($"junk{n}.tmp", o2.AddDays(-n % 5)));
            var jev = new FakeTidyJudge();
            var agy = new FakeEscalateJudge();
            var vm2 = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(jev, TestStaging(new TempDelete(dir)), new OperationGate(), escalate: agy, reportDir: Path.Combine(dir, "reports2"));
            vm2.Load(new DupeFinderPro.Infrastructure.Tidy.TidyScanResult(tfiles, 0, false), t2);
            vm2.ConfirmSendAsync = _ => Task.FromResult(true);
            var judgeable = vm2.JudgeableCount;
            await vm2.JudgeCommand.ExecuteAsync(null);
            Check($"S13-9 Jev gets every old unprotected file in one go, with no 500 cap and without protected or rule-deleted ones (judgeable={judgeable}, calls={jev.Calls}, sent={jev.Sent})",
                judgeable == 603 && jev.Calls == 1 && jev.Sent == 603 && vm2.Summary.Contains("남김 3개"));

            var declined = agy.Calls;
            vm2.ConfirmEscalateAsync = _ => Task.FromResult(false);
            await vm2.EscalateCommand.ExecuteAsync(null);
            var declinedCalls = agy.Calls;
            vm2.ConfirmEscalateAsync = _ => Task.FromResult(true);
            await vm2.EscalateCommand.ExecuteAsync(null);
            Check($"S13-10 files Jev was unsure about go to agy only after consent, rule-kept files stay out, capped at {DupeFinderPro.ViewModels.Tidy.TidyViewModel.EscalateLimit} (calls={declined}->{declinedCalls}->{agy.Calls}, sent={agy.Sent})",
                declined == 0 && declinedCalls == 0 && agy.Calls == 1 && agy.Sent == DupeFinderPro.ViewModels.Tidy.TidyViewModel.EscalateLimit);

            // S13-16: 판정 목록 — Jev는 jev 폴더, agy는 agy 폴더에 따로 CSV로 남는다
            var rdir = Path.Combine(dir, "reports2");
            string? First(string sub) => Directory.Exists(Path.Combine(rdir, sub)) ? Directory.GetFiles(Path.Combine(rdir, sub), "*.csv").FirstOrDefault() : null;
            var jevCsvPath = First("jev");
            var agyCsvPath = First("agy");
            var jevCsv = jevCsvPath is null ? string.Empty : File.ReadAllText(jevCsvPath);
            var agyCsv = agyCsvPath is null ? string.Empty : File.ReadAllText(agyCsvPath);
            var jevLines = jevCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var toolLine = jevLines.FirstOrDefault(l => l.Contains("tool.zip")) ?? string.Empty;
            var junkLine = jevLines.FirstOrDefault(l => l.Contains("junk1.tmp")) ?? string.Empty;
            Check($"S13-16 judgements are saved as CSV in separate jev and agy folders; Jev's list has every sent file, agy's only the re-asked ones (jev rows={jevLines.Length - 1}, agy rows={agyCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1})",
                vm2.HasReport && jevCsv.StartsWith("경로,") && File.ReadAllBytes(jevCsvPath!).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF })
                && jevLines.Length - 1 == 603 && toolLine.Contains("지워도 됨,95,충분") && junkLine.Contains("남김,60,낮음(확인 필요)")
                && !jevCsv.Contains("setup.exe") && !jevCsv.Contains("today.pdf") && !jevCsv.Contains("movie.crdownload")
                && agyCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1 == DupeFinderPro.ViewModels.Tidy.TidyViewModel.EscalateLimit
                && agyCsv.Contains("Jev 확신 낮아 재판정"));

            // S13-17: 비교 — Jev가 확신한 파일 일부도 agy에 묻되 화면의 판정은 바꾸지 않고, 비교 파일에 일치·불일치가 남는다
            var cdir = Path.Combine(dir, "reports4");
            var jev4 = new FakeTidyJudge();
            var agy4 = new FakeEscalateJudge();
            var vm4 = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(jev4, TestStaging(new TempDelete(dir)), new OperationGate(), escalate: agy4, reportDir: cdir);
            vm4.Load(new DupeFinderPro.Infrastructure.Tidy.TidyScanResult(tfiles, 0, false), t2);
            vm4.ConfirmSendAsync = _ => Task.FromResult(true);
            vm4.ConfirmEscalateAsync = _ => Task.FromResult(true);
            await vm4.JudgeCommand.ExecuteAsync(null);
            var defaultAgy = agy4.Sent;
            vm4.ConfirmAllAsync = _ => Task.FromResult(true);
            await vm4.JudgeAllCommand.ExecuteAsync(null);
            var cmpFile = Directory.Exists(cdir) ? Directory.GetFiles(cdir, "비교-*.csv").FirstOrDefault() : null;
            var cmp = cmpFile is null ? string.Empty : File.ReadAllText(cmpFile);
            var agreeN = cmp.Split('\n').Count(l => l.StartsWith("일치"));
            Check($"S13-17 the default route sends only Jev's unsure files to agy; the test button then asks both about every file and a comparison file marks agree/disagree (default agy={defaultAgy}, after test={agy4.Sent}, agree={agreeN})",
                defaultAgy == DupeFinderPro.ViewModels.Tidy.TidyViewModel.EscalateLimit
                && agy4.Sent == defaultAgy + 606 && cmp.StartsWith("결과,") && cmp.Contains("불일치")
                && cmp.Split('\n').Any(l => l.StartsWith("일치") && l.Contains("tool.zip")));

            // S13-18: Jev가 전부 실패해도(예: 키 거부 401) 판정 목록에는 실패 사유가 남는다
            var fdir = Path.Combine(dir, "reports5");
            var vm5 = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(new FailTidyJudge(), TestStaging(new TempDelete(dir)), new OperationGate(), escalate: new FakeEscalateJudge(), reportDir: fdir);
            vm5.Load(new DupeFinderPro.Infrastructure.Tidy.TidyScanResult(tfiles, 0, false), t2);
            vm5.ConfirmSendAsync = _ => Task.FromResult(true);
            await vm5.JudgeCommand.ExecuteAsync(null);
            var failCsv = Directory.Exists(Path.Combine(fdir, "jev")) ? Directory.GetFiles(Path.Combine(fdir, "jev"), "*.csv").FirstOrDefault() : null;
            Check($"S13-18 when Jev fails for every file the list is still saved with the failure reason (file={failCsv is not null}, status={vm5.Status})",
                failCsv is not null && File.ReadAllText(failCsv).Contains("Jev 키가 맞지 않습니다."));

            vm2.FilterIndex = 0;
            vm2.CheckAllShownCommand.Execute(null);
            Check($"S13-11 select-all picks every file of the filter, not only the visible ones, and says how many are out of sight ({vm2.CheckedCount}/{vm2.Visible.Count}: {vm2.CheckedText})",
                vm2.CheckedCount == 603 && vm2.Visible.Count == DupeFinderPro.ViewModels.Tidy.TidyViewModel.MaxVisible && vm2.CheckedText.Contains("보이지 않음"));

            vm2.UncheckAllCommand.Execute(null);
            vm2.FilterIndex = 4;
            vm2.CheckAllShownCommand.Execute(null);
            Check($"S13-12 even with the filter on all files, select-all leaves program and recent files alone ({vm2.CheckedCount} of 606)",
                vm2.CheckedCount == 604);
        }

        // S13-19: 키 모양에 따라 주소와 모델 이름이 정해지고, 그 이름이 요청 본문에 그대로 들어간다
        {
            var (orUrl, orModel) = DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.RouteFor("sk-or-v1-abc");
            var (dirUrl, dirModel) = DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.RouteFor("ts_abc123");
            var tf = new DupeFinderPro.Application.TidyFile(@"C:\x\a.zip", 10, DateTime.Now.AddDays(-90), DateTime.Now.AddDays(-90), DateTime.Now.AddDays(-90), false, false);
            string BodyModel(string m) => System.Text.Json.JsonDocument.Parse(DupeFinderPro.Infrastructure.Tidy.JevTidyJudge.BuildRequest(tf, DateTime.Now, m)).RootElement.GetProperty("model").GetString()!;
            Check($"S13-19 sk-or- keys go to OpenRouter and other keys to api.typesafe.ai, and the body carries the matching model ({orUrl} {orModel} / {dirUrl} {dirModel})",
                orUrl.Contains("openrouter.ai") && orModel == "typesafe/jev-1.13" && dirUrl == "https://api.typesafe.ai/v1/systemone" && dirModel == "jev-latest"
                && BodyModel(orModel) == orModel && BodyModel(dirModel) == dirModel);
        }

        // S13-15: 고른 파일 바로 삭제(휴지통) — 확인 전에는 지우지 않고, 살핀 뒤 바뀐 파일은 건드리지 않는다
        {
            var ddir = Directory.CreateDirectory(Path.Combine(dir, "tidy-del", "Downloads")).FullName;
            string Mk2(string name)
            {
                var p = Path.Combine(ddir, name);
                File.WriteAllText(p, name);
                var t = DateTime.Now.AddDays(-100);
                File.SetLastWriteTime(p, t); File.SetLastAccessTime(p, t); File.SetCreationTime(p, t);
                return p;
            }
            var gone = Mk2("a.crdownload"); var edited = Mk2("b.crdownload"); var other = Mk2("c.zip");
            var ops = new TempDelete(dir);
            var dvm = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(new FakeTidyJudge(), TestStaging(ops), new OperationGate(),
                (folder, ct) => DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(folder, ct), fileOp: ops, reportDir: Path.Combine(dir, "reports3")) { FolderPath = ddir };
            await dvm.ScanCommand.ExecuteAsync(null);
            dvm.CheckAllDeleteCommand.Execute(null);
            await dvm.DeleteCheckedCommand.ExecuteAsync(null);
            var untouched = File.Exists(gone) && File.Exists(edited);
            dvm.ConfirmDeleteAsync = (_, _) => Task.FromResult(true);
            File.AppendAllText(edited, "changed after scan");
            await dvm.DeleteCheckedCommand.ExecuteAsync(null);
            Check($"S13-15 direct delete needs confirmation, sends checked files to the recycle bin, and skips files changed after the scan (unconfirmed kept={untouched}, gone={!File.Exists(gone)}, edited kept={File.Exists(edited)}, other kept={File.Exists(other)}, deleted={ops.Deleted})",
                untouched && !File.Exists(gone) && File.Exists(edited) && File.Exists(other) && ops.Deleted == 1
                && dvm.Status.Contains("1개를 휴지통") && dvm.Status.Contains("바뀌거나"));
        }

        var sdir = Directory.CreateDirectory(Path.Combine(dir, "tidy-skip")).FullName;
        Directory.CreateDirectory(Path.Combine(sdir, "repo", ".git"));
        File.WriteAllText(Path.Combine(sdir, "repo", "a.tmp"), "x");
        Directory.CreateDirectory(Path.Combine(sdir, "bin"));
        File.WriteAllText(Path.Combine(sdir, "bin", "b.tmp"), "x");
        File.WriteAllText(Path.Combine(sdir, "c.tmp"), "x");
        var scanned = DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(sdir, CancellationToken.None);
        Check($"S13-8 the scan skips repositories and build folders ({string.Join(",", scanned.Files.Select(f => f.FileName))}, excluded={scanned.ExcludedFolders})",
            scanned.Files.Select(f => f.FileName).SequenceEqual(["c.tmp"]) && scanned.ExcludedFolders == 2);
    }

    // ── 스캔 기록 저장: 껐다 켜도 기록과 결과가 남는다 ──────────────────────
    {
        var hdir = Path.Combine(dir, "scan-history");
        var filter = ScanFilter.Empty with { IncludePaths = [@"D:\a", @"C:\b"], FileTypes = new HashSet<FileTypeCategory> { FileTypeCategory.Images }, MinSizeBytes = 5 };
        var f1 = new FileEntry(@"D:\a\x.jpg", "x.jpg", 10, DateTime.Now, DateTime.Now, 0) { FullHash = "AB" };
        var f2 = new FileEntry(@"D:\a\y.jpg", "y.jpg", 10, DateTime.Now, DateTime.Now, 1) { FullHash = "AB" };
        var repo1 = new JsonScanJobRepository(hdir);
        var done = new ScanJob("저장 시험", filter);
        repo1.Add(done);
        done.Result = new ScanResult([new DuplicateGroup("AB", [f1, f2]) { SuggestedKeep = f1 }], 2, 10, TimeSpan.FromSeconds(3), []);
        done.Status = ScanJobStatus.Completed;
        repo1.Update(done);
        var cutOff = new ScanJob("도중에 꺼짐", filter);
        repo1.Add(cutOff);
        cutOff.Status = ScanJobStatus.Running;
        repo1.Update(cutOff);

        var repo2 = new JsonScanJobRepository(hdir);   // 프로그램을 다시 켠 것과 같다
        var back = repo2.GetById(done.Id);
        Check($"S14-1 a finished scan comes back after a restart (jobs={repo2.GetAll().Count})",
            back is { Status: ScanJobStatus.Completed, Name: "저장 시험" } && back.CreatedAt == done.CreatedAt);
        Check("S14-2 its result and keeper come back with it",
            back?.Result is { } sr && sr.DuplicateGroups.Count == 1 && sr.DuplicateGroups[0].Files.Count == 2
            && sr.DuplicateGroups[0].SuggestedKeep?.FileName == "x.jpg" && sr.FilesScanned == 2 && sr.DuplicateGroups[0].WastedBytes == 10);
        Check("S14-3 the folders and file types it was scanned with come back",
            back?.Filter is { } bf && bf.IncludePaths.SequenceEqual([@"D:\a", @"C:\b"]) && bf.FileTypes.Contains(FileTypeCategory.Images) && bf.MinSizeBytes == 5);
        Check("S14-4 a scan that was cut off by closing the program shows as cancelled",
            repo2.GetById(cutOff.Id)?.Status == ScanJobStatus.Cancelled);
        Check("S14-5 the latest completed scan is found after a restart", repo2.GetLatestCompleted()?.Id == done.Id);

        var many = new JsonScanJobRepository(Path.Combine(dir, "scan-history-many"));
        for (var n = 0; n < JsonScanJobRepository.MaxKept + 5; n++) many.Add(new ScanJob($"n{n}", filter));
        Check($"S14-6 only the newest {JsonScanJobRepository.MaxKept} scans are kept ({new JsonScanJobRepository(Path.Combine(dir, "scan-history-many")).GetAll().Count})",
            new JsonScanJobRepository(Path.Combine(dir, "scan-history-many")).GetAll().Count == JsonScanJobRepository.MaxKept);

        File.WriteAllText(Path.Combine(hdir, "broken.json.gz"), "not gzip");
        Check("S14-7 a broken record does not hide the others", new JsonScanJobRepository(hdir).GetAll().Count == 2);
    }

    // ── 정리 후보에 합친 같은 파일 찾기·빈 폴더(S15) ────────────────────────
    {
        var mroot = Directory.CreateDirectory(Path.Combine(dir, "merge", "Docs")).FullName;
        string MkM(string rel, string text)
        {
            var p = Path.Combine(mroot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text);
            var t = DateTime.Now.AddDays(-100);
            File.SetLastWriteTime(p, t); File.SetLastAccessTime(p, t); File.SetCreationTime(p, t);
            return p;
        }
        var ca = MkM(@"A\report.txt", "same content here");
        var cb = MkM(@"B\report copy.txt", "same content here");
        var cc = MkM(@"C\report (2).txt", "same content here");
        var cu = MkM(@"A\unique.txt", "only one of me");
        MkM(@"N\keep.txt", "not empty folder");
        Directory.CreateDirectory(Path.Combine(mroot, "E1"));
        Directory.CreateDirectory(Path.Combine(mroot, @"E2\sub"));
        Directory.CreateDirectory(Path.Combine(mroot, @"P\q"));
        MkM(@"P\file.txt", "makes P non-empty but not q");
        var emptyE1 = Path.Combine(mroot, "E1");

        var scan = DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(mroot, CancellationToken.None);
        var foundEmpty = (scan.EmptyFolders ?? []).Select(f => Path.GetRelativePath(mroot, f.FullPath)).Order().ToList();
        Check($"S15-1 empty folders are listed outermost only, never a folder that holds a file ({string.Join(",", foundEmpty)})",
            foundEmpty.SequenceEqual(["E1", "E2", @"P\q"]));

        var mops = new TempDelete(dir);
        var mjudge = new FakeTidyJudge();
        var mhist = new JsonScanJobRepository(Path.Combine(dir, "merge-history"));
        var mvm = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(mjudge, TestStaging(mops), new OperationGate(),
            (folder, ct) => DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(folder, ct), fileOp: mops, reportDir: Path.Combine(dir, "reports-merge"),
            detector: new DuplicateDetector(new HashingService(), new KeeperRanker()), history: mhist) { FolderPath = mroot };
        await mvm.ScanCommand.ExecuteAsync(null);
        mvm.FilterIndex = 4;
        DupeFinderPro.ViewModels.Tidy.TidyItemViewModel? Item(string path) => mvm.Visible.FirstOrDefault(i => i.File.FullPath == path);
        var members = new[] { ca, cb, cc }.Select(Item).ToList();
        var keepers = members.Count(i => i is { IsGroupKeeper: true });
        var copies = members.Where(i => i is { IsDuplicateCopy: true }).ToList();
        Check($"S15-2 identical files form one group with exactly one keeper; the others are deletable copies, the unique file is left out (keepers={keepers}, copies={copies.Count}, deletable={copies.Count(i => i!.IsDelete)}, unique grouped={Item(cu)?.InGroup})",
            members.All(i => i is { GroupSize: 3 }) && keepers == 1 && copies.Count == 2 && copies.All(i => i!.IsDelete) && Item(cu) is { InGroup: false });
        Check($"S15-3 empty folders appear as rows without a size ({mvm.Visible.Count(i => i.IsFolder)})",
            mvm.Visible.Count(i => i.IsFolder) == 3 && Item(emptyE1) is { IsFolder: true, SizeText: "—" });
        var saved = mhist.GetAll();
        Check($"S15-4 the scan is saved to the history with its groups and empty-folder count (jobs={saved.Count})",
            saved.Count == 1 && saved[0].Result is { EmptyFolderCount: 3 } sres && sres.DuplicateGroups.Count == 1 && saved[0].Status == ScanJobStatus.Completed);

        mvm.ConfirmSendAsync = _ => Task.FromResult(true);
        await mvm.JudgeCommand.ExecuteAsync(null);
        Check($"S15-5 Jev is never asked about same-file copies or empty folders (sent={mjudge.Sent}, copies judgeable={copies.Any(i => i!.IsJudgeable)}, folder judgeable={Item(emptyE1)!.IsJudgeable})",
            copies.All(i => !i!.IsJudgeable) && !Item(emptyE1)!.IsJudgeable);

        mvm.FilterIndex = 5;
        mvm.CheckAllShownCommand.Execute(null);
        var keeperItem = members.First(i => i!.IsGroupKeeper)!;
        Check($"S15-6 select-all never checks the keeper of a same-file group (checked={mvm.CheckedCount}, keeper checked={keeperItem.IsChecked})",
            !keeperItem.IsChecked && copies.All(i => i!.IsChecked));

        // 묶음을 전부 고르면 경고하고, 옮기지도 지우지도 않는다
        keeperItem.IsChecked = true;
        mvm.ConfirmMoveAsync = (_, _) => Task.FromResult(true);
        mvm.ConfirmDeleteAsync = (_, _) => Task.FromResult(true);
        var warned = mvm.HasCheckedWarning;
        await mvm.MoveCheckedCommand.ExecuteAsync(null);
        await mvm.DeleteCheckedCommand.ExecuteAsync(null);
        Check($"S15-7 choosing every file of a group warns and moves/deletes none of them (warned={warned}, alive={new[] { ca, cb, cc }.Count(File.Exists)}, status={mvm.Status})",
            warned && new[] { ca, cb, cc }.All(File.Exists) && mvm.Status.Contains("하나도 안 남게"));

        // 남길 것을 풀면 사본만 옮겨지고, 남은 하나는 묶음 표시가 사라진다
        keeperItem.IsChecked = false;
        await mvm.MoveCheckedCommand.ExecuteAsync(null);
        var alive = new[] { ca, cb, cc }.Where(File.Exists).ToList();
        Check($"S15-8 with the keeper unchecked only the copies move and the last one stays (alive={alive.Count}, keeper={File.Exists(keeperItem.File.FullPath)}, still grouped={keeperItem.InGroup}, status={mvm.Status})",
            alive.Count == 1 && File.Exists(keeperItem.File.FullPath) && !keeperItem.InGroup && mvm.Status.Contains("2개를 보관함"));
    }
    {
        // 살핀 뒤에 남길 것이 바뀌었으면 사본도 건드리지 않는다
        var rroot = Directory.CreateDirectory(Path.Combine(dir, "merge2", "Docs")).FullName;
        string MkR(string rel)
        {
            var p = Path.Combine(rroot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, "identical body");
            var t = DateTime.Now.AddDays(-100);
            File.SetLastWriteTime(p, t); File.SetLastAccessTime(p, t); File.SetCreationTime(p, t);
            return p;
        }
        var r1 = MkR(@"A\x.txt"); var r2 = MkR(@"B\x.txt");
        Directory.CreateDirectory(Path.Combine(rroot, "Empty"));
        Directory.CreateDirectory(Path.Combine(rroot, "Gets"));
        var rops = new TempDelete(dir);
        var rvm = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(new FakeTidyJudge(), TestStaging(rops), new OperationGate(),
            (folder, ct) => DupeFinderPro.Infrastructure.Tidy.TidyScanner.Scan(folder, ct), fileOp: rops, reportDir: Path.Combine(dir, "reports-merge2"),
            detector: new DuplicateDetector(new HashingService(), new KeeperRanker())) { FolderPath = rroot };
        await rvm.ScanCommand.ExecuteAsync(null);
        rvm.FilterIndex = 4;
        var ritems = rvm.Visible.Where(i => i.InGroup).ToList();
        var rkeeper = ritems.First(i => i.IsGroupKeeper); var rcopy = ritems.First(i => i.IsDuplicateCopy);
        File.AppendAllText(rkeeper.File.FullPath, " edited after scan");
        rcopy.IsChecked = true;
        rvm.ConfirmMoveAsync = (_, _) => Task.FromResult(true);
        await rvm.MoveCheckedCommand.ExecuteAsync(null);
        Check($"S15-9 when the kept file changed after the scan, its copy is left alone too (both alive={File.Exists(r1) && File.Exists(r2)}, status={rvm.Status})",
            File.Exists(r1) && File.Exists(r2) && rvm.Status.Contains("하나도 안 남게"));

        // 빈 폴더: 지우면 사라지고, 살핀 뒤에 파일이 생긴 폴더는 그대로 둔다
        var folders = rvm.Visible.Where(i => i.IsFolder).ToList();
        var gets = folders.First(i => i.FileName == "Gets"); var emptyOne = folders.First(i => i.FileName == "Empty");
        File.WriteAllText(Path.Combine(rroot, "Gets", "new.txt"), "appeared after the scan");
        foreach (var f in folders) f.IsChecked = true;
        await rvm.MoveCheckedCommand.ExecuteAsync(null);
        Check($"S15-10 empty folders are removed, but one that got a file after the scan stays (Empty gone={!Directory.Exists(emptyOne.File.FullPath)}, Gets kept={Directory.Exists(gets.File.FullPath)}, file kept={File.Exists(Path.Combine(rroot, "Gets", "new.txt"))})",
            !Directory.Exists(emptyOne.File.FullPath) && Directory.Exists(gets.File.FullPath) && File.Exists(Path.Combine(rroot, "Gets", "new.txt")));
    }

    {
        var t3 = new DateTime(2026, 12, 2, 12, 0, 0);
        var o3 = t3.AddDays(-200);
        DupeFinderPro.Application.TidyFile Mk3(string name, DateTime when, bool program = false) =>
            new($@"C:\u\Docs\{name}", 1000, when, when, when, false, program);
        var all3 = new List<DupeFinderPro.Application.TidyFile>
            { Mk3("tool.zip", o3), Mk3("today.pdf", t3.AddDays(-1)), Mk3("setup.exe", o3, program: true), Mk3("old.crdownload", o3) };
        var jev3 = new FakeTidyJudge(); var agy3 = new FakeEscalateJudge();
        var vm3 = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(jev3, TestStaging(new TempDelete(dir)), new OperationGate(), escalate: agy3, reportDir: Path.Combine(dir, "reports-all"));
        vm3.Load(new DupeFinderPro.Infrastructure.Tidy.TidyScanResult(all3, 0, false), t3);
        await vm3.JudgeAllCommand.ExecuteAsync(null);
        var noConsent = jev3.Sent;
        vm3.ConfirmAllAsync = _ => Task.FromResult(true);
        await vm3.JudgeAllCommand.ExecuteAsync(null);
        Check($"S15-11 full judgement sends every file (protected and rule-deleted too) once to Jev and once to agy, only after consent (no consent={noConsent}, jev={jev3.Sent}/{jev3.Calls}, agy={agy3.Sent}/{agy3.Calls})",
            noConsent == 0 && jev3.Sent == 4 && jev3.Calls == 1 && agy3.Sent == 4 && agy3.Calls == 1 && vm3.CheckedCount == 0);
    }

    {
        // 드라이브를 여러 개 고르면(모든 드라이브) 루트가 "D:"가 아니라 "D:\"로 훑어야 한다("D:"는 그 드라이브의 현재 폴더)
        var seenRoots = new List<string>();
        var rootA = Path.GetPathRoot(dir)!;
        var otherRoot = Directory.GetLogicalDrives().FirstOrDefault(d => !string.Equals(d, rootA, StringComparison.OrdinalIgnoreCase) && Directory.Exists(d));
        var rvm2 = new DupeFinderPro.ViewModels.Tidy.TidyViewModel(new FakeTidyJudge(), TestStaging(new TempDelete(dir)), new OperationGate(),
            (folder, ct) => { seenRoots.Add(folder); return new DupeFinderPro.Infrastructure.Tidy.TidyScanResult([], 0, false); },
            reportDir: Path.Combine(dir, "reports-roots"))
        { FolderPath = otherRoot is null ? $"{rootA}; {Path.Combine(dir, "x")}" : $"{rootA}; {otherRoot}" };
        await rvm2.ScanCommand.ExecuteAsync(null);
        Check($"S15-12 drive roots are scanned as 'X:\', never as the bare 'X:' that means the drive's current folder ({string.Join(" | ", seenRoots)})",
            seenRoots.Count >= 1 && seenRoots.Where(r => r.Length <= 3).All(r => r.EndsWith(Path.DirectorySeparatorChar)));
    }

    await OrganizeChecks.RunAsync(dir, Check);
    await ReviewRegressionChecks.RunAsync(dir, Check);
    await FileSafetyChecks.RunAsync(dir, Check);
    await FollowUpChecks.RunAsync(dir, Check);
}
finally
{
    foreach (var d in disposables) d.Dispose();
    Directory.Delete(dir, true);
    if (otherVolumeDir is not null && Directory.Exists(otherVolumeDir))
        Directory.Delete(otherVolumeDir, true);
}
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures;

// 검사 폴더와 다른 볼륨의 임시 폴더. 없으면 null.
static string? OtherVolumeDir(string dir)
{
    var root = Path.GetPathRoot(dir);
    foreach (var baseDir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"C:\Windows\Temp" })
    {
        if (string.IsNullOrEmpty(baseDir) || string.Equals(Path.GetPathRoot(baseDir), root, StringComparison.OrdinalIgnoreCase))
            continue;
        var candidate = Path.Combine(baseDir, "Temp", $"dupe-checks-{Guid.NewGuid():N}");
        try { Directory.CreateDirectory(candidate); return candidate; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    return null;
}

/// <summary>전체 해시를 몇 번 계산했는지 센다.</summary>
sealed class FullHashCounter(IHashingService inner) : IHashingService
{
    public int FullCalls;
    public Task<PartialHash> ComputePartialHashAsync(string filePath, CancellationToken ct = default) => inner.ComputePartialHashAsync(filePath, ct);
    public Task<string> ComputeSuffixHashAsync(string filePath, CancellationToken ct = default) => inner.ComputeSuffixHashAsync(filePath, ct);
    public Task<string> ComputeFullHashAsync(string filePath, CancellationToken ct = default)
    {
        Interlocked.Increment(ref FullCalls);
        return inner.ComputeFullHashAsync(filePath, ct);
    }
}

/// <summary>작업 기록을 파일 대신 메모리에 모은다.</summary>
sealed class MemoryLog : ICleanupLog
{
    public List<CleanupLogEntry> Entries { get; } = [];
    public List<(Guid BatchId, int Actions, int EntriesBefore)> Batches { get; } = [];
    public void Record(CleanupLogEntry entry) { lock (Entries) Entries.Add(entry); }
    public void BeginBatch(Guid batchId, IReadOnlyList<GroupPlan> plans)
    {
        lock (Entries) Batches.Add((batchId, plans.Sum(p => p.Actions.Count), Entries.Count));
    }
    public IReadOnlyList<UnfinishedBatch> FindUnfinished() => [];
}

/// <summary>휴지통 대신 임시 폴더의 파일을 바로 지운다. 이동·격리·되돌리기는 실제 구현을 쓴다.</summary>
sealed class TempDelete(string root) : IFileOperationService
{
    private readonly FileOperationService _real = new();

    public TaskCompletionSource? Gate { get; set; }
    public Action<string>? BeforeDelete { get; set; }
    public bool ThrowCancel { get; set; }
    public int Deleted { get; private set; }
    public int Calls { get; private set; }

    public async Task<RecycleOutcome> MoveToRecycleBinAsync(string filePath, CancellationToken ct = default)
    {
        if (!filePath.StartsWith(root)) throw new InvalidOperationException(filePath);
        Calls++;
        if (Gate is not null) await Gate.Task;
        BeforeDelete?.Invoke(filePath);
        if (ThrowCancel) throw new OperationCanceledException(); // 작업이 중단된 경우
        if (Directory.Exists(filePath)) { Directory.Delete(filePath, true); Deleted++; return RecycleOutcome.Recycled; }
        if (!File.Exists(filePath)) return RecycleOutcome.Missing; // 실제 서비스와 같다
        File.Delete(filePath);
        Deleted++;
        return RecycleOutcome.Recycled;
    }

    public Task<string?> TransferAsync(string filePath, string destinationFolder, bool markAsQuarantine, CancellationToken ct = default) =>
        _real.TransferAsync(filePath, destinationFolder, markAsQuarantine, ct);

    public Task<bool> MoveToPathAsync(string currentPath, string destinationPath, CancellationToken ct = default) =>
        _real.MoveToPathAsync(currentPath, destinationPath, ct);

}

/// <summary>Jev 대역: tool.zip은 지워도 됨 95%, 나머지는 남김 60%(확신 낮음).</summary>
sealed class FakeTidyJudge : DupeFinderPro.Application.ITidyJudge
{
    public int Calls;
    public int Sent;
    public bool IsConfigured => true;
    public void SaveKey(string key) { }

    public Task<IReadOnlyList<DupeFinderPro.Application.TidyJudgement>> JudgeAsync(
        IReadOnlyList<DupeFinderPro.Application.TidyFile> files, IProgress<int>? progress, CancellationToken ct)
    {
        Calls++;
        Sent += files.Count;
        IReadOnlyList<DupeFinderPro.Application.TidyJudgement> r = files.Select(f => f.FileName == "tool.zip"
            ? new DupeFinderPro.Application.TidyJudgement(DupeFinderPro.Application.TidyRules.FromJev("delete", 0.95), "delete", 0.95, null)
            : f.FileName.StartsWith("junk") && int.Parse(System.IO.Path.GetFileNameWithoutExtension(f.FileName)[4..]) % 2 == 0
                ? new DupeFinderPro.Application.TidyJudgement(DupeFinderPro.Application.TidyRules.FromJev("delete", 0.6), "delete", 0.6, null)
                : new DupeFinderPro.Application.TidyJudgement(DupeFinderPro.Application.TidyRules.FromJev("keep", 0.6), "keep", 0.6, null)).ToList();
        return Task.FromResult(r);
    }
}

/// <summary>실패만 돌려주는 Jev 대역(키 거부).</summary>
sealed class FailTidyJudge : DupeFinderPro.Application.ITidyJudge
{
    public bool IsConfigured => true;
    public void SaveKey(string key) { }
    public Task<IReadOnlyList<DupeFinderPro.Application.TidyJudgement>> JudgeAsync(
        IReadOnlyList<DupeFinderPro.Application.TidyFile> files, IProgress<int>? progress, CancellationToken ct)
    {
        IReadOnlyList<DupeFinderPro.Application.TidyJudgement> r = files.Select(_ => new DupeFinderPro.Application.TidyJudgement(null, null, 0, "Jev 키가 맞지 않습니다.")).ToList();
        return Task.FromResult(r);
    }
}

/// <summary>agy 대역: 받은 파일을 모두 지워도 됨 95%로 판정한다.</summary>
sealed class FakeEscalateJudge : DupeFinderPro.Application.ITidyJudge
{
    public int Calls;
    public int Sent;
    public bool IsConfigured => true;
    public void SaveKey(string key) { }

    public Task<IReadOnlyList<DupeFinderPro.Application.TidyJudgement>> JudgeAsync(
        IReadOnlyList<DupeFinderPro.Application.TidyFile> files, IProgress<int>? progress, CancellationToken ct)
    {
        Calls++;
        Sent += files.Count;
        IReadOnlyList<DupeFinderPro.Application.TidyJudgement> r = files
            .Select(_ => new DupeFinderPro.Application.TidyJudgement(DupeFinderPro.Application.TidyRules.FromJev("delete", 0.95), "delete", 0.95, null, "시험용"))
            .ToList();
        return Task.FromResult(r);
    }
}
