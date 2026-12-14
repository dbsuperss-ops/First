using System.Security.Cryptography;
using DupeFinderPro.Application;
using DupeFinderPro.Domain.Interfaces;
using DupeFinderPro.Domain.Models;
using DupeFinderPro.Domain.Models.Organize;
using DupeFinderPro.Infrastructure.FileSystem;
using DupeFinderPro.Infrastructure.Organize;
using DupeFinderPro.Infrastructure.Tidy;
using DupeFinderPro.ViewModels.Tidy;

internal static class ReviewRegressionChecks
{
    public static async Task RunAsync(string testRoot, Action<string, bool> check)
    {
        var root = Path.Combine(testRoot, "review-regressions");
        Directory.CreateDirectory(root);
        async Task DuplicateCase(string name, bool editKeeper, bool editTarget)
        {
            var folder = Path.Combine(root, name); Directory.CreateDirectory(folder);
            var keeper = Path.Combine(folder, "keeper.txt"); var copy = Path.Combine(folder, "copy.txt");
            File.WriteAllText(keeper, "AAAA"); File.WriteAllText(copy, "AAAA");
            var old = DateTime.Now.AddDays(-120);
            foreach (var p in new[] { keeper, copy }) { File.SetLastWriteTime(p, old); File.SetLastAccessTime(p, old); }
            TidyFile Snapshot(string p) => new(p, 4, new FileInfo(p).LastWriteTime, old, old, false, false);
            var ops = new TempOps();
            using var stage = new StagingStore(ops, _ => Path.Combine(folder, "stage"), Path.Combine(folder, "fallback"), () => []);
            var vm = new TidyViewModel(new NoJudge(), stage, new OperationGate(), fileOp: ops);
            vm.Load(new TidyScanResult([Snapshot(keeper), Snapshot(copy)], 0, false), DateTime.Now);
            var files = new[] { keeper, copy }.Select(p => new FileEntry(p, Path.GetFileName(p), 4, new FileInfo(p).LastWriteTime, old, 0)).ToList();
            vm.ApplyDuplicates([new DuplicateGroup(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(keeper))), files) { SuggestedKeep = files[0] }]);
            vm.Visible.Single(i => i.File.FullPath == copy).IsChecked = true;
            if (editKeeper) { File.WriteAllText(keeper, "BBBB"); File.SetLastWriteTime(keeper, files[0].LastModified); }
            if (editTarget) { File.WriteAllText(copy, "CCCC"); File.SetLastWriteTime(copy, files[1].LastModified); }
            var writeBlocked = false; var deleteBlocked = false;
            ops.BeforeRecycle = _ =>
            {
                try { using var stream = new FileStream(keeper, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); }
                catch (IOException) { writeBlocked = true; }
                try { File.Delete(keeper); } catch (IOException) { deleteBlocked = true; }
            };
            vm.ConfirmDeleteAsync = (_, _) => Task.FromResult(true);
            await vm.DeleteCheckedCommand.ExecuteAsync(null);
            check($"R1 {name}: changed content is held; unchanged duplicates can be recycled",
                File.Exists(keeper) && File.Exists(copy) == (editKeeper || editTarget));
            if (!editKeeper && !editTarget)
            {
                check("R1 keeper write and deletion stay locked throughout removal", writeBlocked && deleteBlocked);
                File.WriteAllText(keeper, "unlocked after removal");
                check("R1 verification handles are released after removal", File.ReadAllText(keeper).StartsWith("unlocked"));
            }
        }
        await DuplicateCase("keeper-same-metadata", true, false);
        await DuplicateCase("target-same-metadata", false, true);
        await DuplicateCase("unchanged", false, false);

        var stagingRoot = Path.Combine(root, "stage");
        var ops2 = new TempOps();
        var batch = Guid.NewGuid(); var source = Path.Combine(root, "manifest-fail.txt"); File.WriteAllText(source, "original");
        Directory.CreateDirectory(Path.Combine(stagingRoot, batch.ToString("N"), "manifest.jsonl"));
        using (var store = new StagingStore(ops2, _ => stagingRoot, stagingRoot, () => []))
        {
            try { await store.StageAsync(source, 8, "", batch); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            check("R2 manifest failure leaves the original in place", File.Exists(source) && ops2.MoveCalls == 0);
        }

        var index = Path.Combine(root, "roots.jsonl");
        var remoteRoot = Path.Combine(root, "non-enumerated-volume");
        var recoverSource = Path.Combine(root, "recover.txt"); File.WriteAllText(recoverSource, "recover me");
        var recoverBatch = Guid.NewGuid(); var ops3 = new TempOps { ThrowAfterMove = true };
        using (var store = new StagingStore(ops3, _ => remoteRoot, stagingRoot, () => [stagingRoot], index))
        {
            try { await store.StageAsync(recoverSource, 10, "", recoverBatch); } catch (IOException) { }
        }
        using (var reopened = new StagingStore(new TempOps(), _ => remoteRoot, stagingRoot, () => [stagingRoot], index))
        {
            check("R2 durable intent finds a file after interruption immediately following its move",
                !File.Exists(recoverSource) && reopened.ListBatches().Any(b => b.BatchId == recoverBatch));
            var restored = await reopened.RestoreBatchAsync(reopened.ListBatches().Single(b => b.BatchId == recoverBatch));
            check("R4 persisted roots allow restoration after restart without drive enumeration",
                restored.Restored == 1 && File.ReadAllText(recoverSource) == "recover me");
        }
        var tailSource = Path.Combine(root, "tail.txt"); File.WriteAllText(tailSource, "tail");
        var tailBatch = Guid.NewGuid();
        var tailManifest = Path.Combine(remoteRoot, tailBatch.ToString("N"), "manifest.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(tailManifest)!);
        File.WriteAllText(tailManifest, "{\"OriginalPath\":");
        File.AppendAllText(index, "\"unfinished-root");
        using (var store = new StagingStore(new TempOps(), _ => remoteRoot, stagingRoot, () => [], index))
            await store.StageAsync(tailSource, 4, "", tailBatch);
        using (var store = new StagingStore(new TempOps(), _ => remoteRoot, stagingRoot, () => [], index))
        {
            var restored = await store.RestoreBatchAsync(store.ListBatches().Single(b => b.BatchId == tailBatch));
            check("R2/R4 interrupted journal tails do not hide later durable records", restored.Restored == 1 && File.Exists(tailSource));
        }
        var badIndex = Path.Combine(root, "bad-index"); Directory.CreateDirectory(badIndex);
        var indexSource = Path.Combine(root, "index-fail.txt"); File.WriteAllText(indexSource, "kept");
        var ops4 = new TempOps();
        using (var store = new StagingStore(ops4, _ => remoteRoot, stagingRoot, () => [], badIndex))
        {
            try { await store.StageAsync(indexSource, 4, "", Guid.NewGuid()); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            check("R4 failed root index persistence prevents moving the source", File.Exists(indexSource) && ops4.MoveCalls == 0);
        }

        var sharedLock = Path.Combine(root, "operations.lock");
        var gate1 = new OperationGate(sharedLock); var gate2 = new OperationGate(sharedLock);
        using (await gate1.EnterAsync())
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            var cancelled = false;
            try { using var denied = await gate2.EnterAsync(cts.Token); } catch (OperationCanceledException) { cancelled = true; }
            check("R3 separate operation gates cannot overlap and waiting can be cancelled", cancelled);
        }
        using (await gate2.EnterAsync()) check("R3 cancelled gate can be acquired after the first job finishes", true);

        var scenario = new Scenario(Guid.NewGuid(), "예약 시나리오", true, root, root, false, true, false,
            ConflictMode.Rename, [], true, "09:00", ["월"], true);
        var repo = new Scenarios([scenario]); var classifier = new ScheduledClassifier();
        var journal = Path.Combine(root, "scheduled.jsonl");
        var runner = new ScheduledScenarioRunner(repo, classifier, new OperationGate(), journal);
        check("R3 scheduled GUID dispatches preview and execution", await runner.RunAsync(scenario.Id.ToString()) == 0 && classifier.Executions == 1 && classifier.Previews == 1);
        check("R3 legacy task names remain supported", await runner.RunAsync(ScheduledScenarioRunner.LegacyKey(scenario.Name)) == 0 && classifier.Executions == 2);
        foreach (var disabled in new[] { scenario with { AllowAutoRun = false }, scenario with { IsActive = false }, scenario with { IsScheduled = false } })
        {
            repo.Items = [disabled]; var before = classifier.Previews;
            check("R3 inactive, unscheduled or unconsented scenarios do not preview or move files",
                await runner.RunAsync(scenario.Id.ToString()) == 0 && classifier.Previews == before);
        }
        repo.Items = [scenario, scenario with { Id = Guid.NewGuid() }];
        var calls = classifier.Executions;
        check("R3 ambiguous legacy names fail closed", await runner.RunAsync(ScheduledScenarioRunner.LegacyKey(scenario.Name)) == 2 && classifier.Executions == calls);
        check("R3 unknown scenario IDs fail closed", await runner.RunAsync(Guid.NewGuid().ToString()) == 2 && classifier.Executions == calls);
        repo.Items = [scenario];
        var queuedGate = new OperationGate();
        var queuedRunner = new ScheduledScenarioRunner(repo, classifier, queuedGate, journal);
        var heldGate = await queuedGate.EnterAsync();
        var queued = queuedRunner.RunAsync(scenario.Id.ToString());
        repo.Items = [scenario with { AllowAutoRun = false }];
        heldGate.Dispose();
        check("R3 permission revoked while queued prevents execution", await queued == 0 && classifier.Executions == calls);
        repo.Items = [scenario];
        classifier.BeforePreview = () => repo.Items = [scenario with { IsActive = false }];
        check("R3 permission revoked during preview prevents execution", await runner.RunAsync(scenario.Id.ToString()) == 0 && classifier.Executions == calls);
        repo.Items = [scenario];
        classifier.BeforePreview = () => repo.Items = [scenario with { TargetFolder = Path.Combine(root, "new-target") }];
        check("R3 editing scenario settings during preview invalidates the old plan", await runner.RunAsync(scenario.Id.ToString()) == 0 && classifier.Executions == calls);
        var commands = new List<string>();
        var scheduler = new WindowsSchedulerService(command => { commands.Add(command); return true; }, () => @"C:\Program Files\Filewitch\DupeFinderPro.exe");
        scheduler.RegisterTask(scenario);
        scheduler.RegisterTask(scenario with { Name = "바꾼 이름" });
        var creates = commands.Where(c => c.StartsWith("/Create")).ToList();
        check("R3 renaming a scenario reuses the same stable task ID", creates.Count == 2 && creates[0] == creates[1] && creates[0].Contains($"--run-scenario {scenario.Id:D}"));
        commands.Clear();
        scheduler.DeleteTask("바꾼 이름", scenario.Id);
        check("R3 disabling or deleting a renamed scenario removes its ID-based task", commands.Any(c => c.Contains($"DupeFinderPro_{scenario.Id:N}")));
    }

    private sealed class NoJudge : ITidyJudge
    {
        public bool IsConfigured => false;
        public void SaveKey(string key) { }
        public Task<IReadOnlyList<TidyJudgement>> JudgeAsync(IReadOnlyList<TidyFile> files, IProgress<int>? progress, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class TempOps : IFileOperationService
    {
        public Action<string>? BeforeRecycle;
        public bool ThrowAfterMove;
        public int MoveCalls;
        public Task<RecycleOutcome> MoveToRecycleBinAsync(string p, CancellationToken ct = default)
        { BeforeRecycle?.Invoke(p); File.Delete(p); return Task.FromResult(RecycleOutcome.Recycled); }
        public Task<string?> TransferAsync(string p, string d, bool q, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> MoveToPathAsync(string p, string d, CancellationToken ct = default)
        {
            MoveCalls++; Directory.CreateDirectory(Path.GetDirectoryName(d)!); File.Move(p, d);
            if (ThrowAfterMove) throw new IOException("simulated interruption after move");
            return Task.FromResult(true);
        }
    }
    private sealed class Scenarios(IReadOnlyList<Scenario> scenarios) : IScenarioRepository
    {
        public IReadOnlyList<Scenario> Items = scenarios;
        public IReadOnlyList<Scenario> GetAll() => Items;
        public IDisposable? TryBeginEdit(Guid id) => throw new NotSupportedException();
        public bool TryChange(Scenario? expected, Scenario? replacement) => throw new NotSupportedException();
        public Scenario? GetById(Guid id) => Items.FirstOrDefault(s => s.Id == id);
    }
    private sealed class ScheduledClassifier : IClassifyService
    {
        public int Executions, Previews;
        public Action? BeforePreview;
        public Task<IReadOnlyList<ClassifyResult>> PreviewAsync(Scenario s, CancellationToken ct = default)
        { Previews++; BeforePreview?.Invoke(); return Task.FromResult<IReadOnlyList<ClassifyResult>>([]); }
        public Task<OrganizeRunResult> ExecuteAsync(IReadOnlyList<ClassifyResult> results, Scenario s, IProgress<int>? progress = null, CancellationToken ct = default, Func<bool>? stillAllowed = null)
        { Executions++; return Task.FromResult(new OrganizeRunResult(0, [])); }
        public bool MatchesRule(FileInfo f, ClassifyRule r) => false;
        public string BuildTargetPath(FileInfo f, ClassifyRule r, string b) => throw new NotSupportedException();
    }
}
